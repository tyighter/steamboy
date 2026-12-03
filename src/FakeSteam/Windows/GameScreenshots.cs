using System.Drawing;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

namespace FakeSteam.Windows;

internal sealed class GameScreenshots(string directory, TimeSpan interval, LauncherLog log)
{
    private IntPtr window;
    private readonly List<string> screenshots = [];

    public void Follow(IntPtr handle) => Interlocked.Exchange(ref window, handle);

    public async Task<string[]> Capture(CancellationToken token)
    {
        using var timer = new PeriodicTimer(interval);
        var useWindowCapture = true;
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var handle = Interlocked.CompareExchange(ref window, IntPtr.Zero, IntPtr.Zero);
                if (!Desktop.IsForegroundGameWindow(handle)) continue;
                var file = Path.Combine(directory, $"Screenshot {DateTime.Now:yyyy-MM-dd HH.mm.ss.fff}.png");
                var partial = Path.ChangeExtension(file, ".pending.png");
                try
                {
                    Directory.CreateDirectory(directory);
                    var captured = false;
                    if (useWindowCapture)
                    {
                        try
                        {
                            await Snapshot(handle, partial, token).ConfigureAwait(false);
                            using var frame = new Bitmap(partial);
                            captured = HasVisiblePixels(frame);
                        }
                        catch (Exception ex) when (CaptureFailed(ex))
                        {
                            log.Write($"Direct window capture failed. Retrying the game window with PrintWindow: {ex.Message}");
                            useWindowCapture = false;
                        }
                    }
                    if (!captured)
                    {
                        File.Delete(partial);
                        if (!CaptureForeground(handle, partial, token)) continue;
                    }
                    File.Move(partial, file);
                    screenshots.Add(file);
                }
                catch (Exception ex) when (CaptureFailed(ex))
                { log.Write($"Could not capture the game window: {ex.Message}"); }
                finally
                {
                    try { File.Delete(partial); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { log.Write($"Could not remove an incomplete screenshot: {ex.Message}"); }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        return screenshots.ToArray();
    }

    private static bool CaptureFailed(Exception ex) => ex is IOException or UnauthorizedAccessException or TimeoutException or
        InvalidOperationException or ExternalException or TypeInitializationException or DllNotFoundException or NotSupportedException
        or ArgumentException;

    private static bool HasVisiblePixels(Bitmap frame)
    {
        // Some drivers report success before the first frame arrives and produce a blank PNG.
        for (var y = 1; y <= 12; y++)
        for (var x = 1; x <= 12; x++)
        {
            var pixel = frame.GetPixel(frame.Width * x / 13, frame.Height * y / 13);
            if (pixel.A > 0 && (pixel.R > 5 || pixel.G > 5 || pixel.B > 5)) return true;
        }
        return false;
    }

    private static bool CaptureForeground(IntPtr handle, string file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var size = Desktop.ForegroundGameSize(handle);
        if (size.IsEmpty) return false;
        using var bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        bool printed;
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var target = graphics.GetHdc();
            try { printed = PrintWindow(handle, target, 3); } // Client area with the full compositor content.
            finally { graphics.ReleaseHdc(target); }
        }
        if (!printed || Desktop.ForegroundGameSize(handle) != size || !HasVisiblePixels(bitmap)) return false;
        bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        return true;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);

    internal static async Task Snapshot(IntPtr handle, string path, CancellationToken token)
    {
        using var recorder = Recorder.CreateRecorder(new RecorderOptions {
            SourceOptions = new SourceOptions {
                RecordingSources = [new WindowRecordingSource(handle) {
                    IsCursorCaptureEnabled = false, IsBorderRequired = false
                }]
            },
            OutputOptions = new OutputOptions { RecorderMode = RecorderMode.Screenshot },
            SnapshotOptions = new SnapshotOptions { SnapshotFormat = ImageFormat.PNG }
        });
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.OnRecordingComplete += (_, _) => done.TrySetResult();
        recorder.OnRecordingFailed += (_, args) => done.TrySetException(new IOException(args.Error));
        recorder.Record(path);
        try
        {
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        }
        finally
        {
            if (!done.Task.IsCompleted) recorder.Stop();
        }
    }

    internal static void CompleteReview(string[] files, HashSet<string> selected, string gallery, bool deleteUnused)
    {
        var imports = new List<(string Source, string Destination)>();
        if (selected.Count > 0)
        {
            Directory.CreateDirectory(gallery);
            try
            {
                foreach (var file in files.Where(selected.Contains))
                {
                    if (!File.Exists(file)) continue;
                    var destination = Path.Combine(gallery, Path.GetFileName(file));
                    File.Move(file, destination);
                    imports.Add((file, destination));
                }
            }
            catch
            {
                foreach (var (source, destination) in imports) File.Move(destination, source);
                throw;
            }
        }
        if (deleteUnused)
        {
            foreach (var file in files.Where(file => !selected.Contains(file))) File.Delete(file);
            if (files.FirstOrDefault() is { } first && Path.GetDirectoryName(first) is { } folder &&
                Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
    }
}
