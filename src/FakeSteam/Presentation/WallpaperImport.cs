using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FakeSteam.Windows;
using ScreenRecorderLib;
using global::Windows.Media.MediaProperties;
using global::Windows.Media.Transcoding;

namespace FakeSteam.Presentation;

internal sealed class WallpaperImport(Settings settings, LauncherLog log)
{
    public async Task<string> Run(InstalledWallpaper item, string? renderer, int seconds, IProgress<string> status,
        CancellationToken token, Dictionary<string, object>? properties = null)
    {
        var source = item.Video ?? item.Project;
        var directory = Path.Combine(settings.BaseDirectory, "imported-wallpapers");
        Directory.CreateDirectory(directory);
        // Use a new rendition if the original file or selected recording length changes.
        var identity = $"{source}|{File.GetLastWriteTimeUtc(source).Ticks}|{(item.Video is null ? seconds : 0)}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..20];
        var destination = Path.Combine(directory, hash + ".mp4");
        if (item.Video is not null && File.Exists(destination)) return destination;
        var partial = Path.Combine(directory, $"{hash}.{Guid.NewGuid():N}.mp4");
        try
        {
            if (item.Video is { } video)
            {
                if (Path.GetExtension(video).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                {
                    status.Report("Importing MP4…");
                    await using var input = File.OpenRead(video);
                    await using var output = File.Create(partial);
                    await input.CopyToAsync(output, token).ConfigureAwait(false);
                }
                else
                {
                    status.Report("Converting to H.264 MP4…");
                    await Transcode(video, partial, status, token).ConfigureAwait(false);
                }
            }
            else
            {
                if (renderer is null) throw new IOException("Wallpaper Engine must be installed to record this wallpaper.");
                await RecordWallpaper(renderer, item.Project, partial, seconds, status, token, properties).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            if (new FileInfo(partial).Length == 0) throw new IOException("Wallpaper conversion produced an empty file.");
            // A scene can be recorded again with different live settings. Keep the previous file playing during capture.
            if (item.Video is null)
                destination = Path.Combine(directory, $"{hash}-{Guid.NewGuid():N}.mp4");
            File.Move(partial, destination, overwrite: item.Video is not null);
            return destination;
        }
        finally
        {
            try { File.Delete(partial); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log.Write($"Could not remove incomplete wallpaper output: {ex.Message}"); }
        }
    }

    private static async Task Transcode(string source, string target, IProgress<string> status, CancellationToken token)
    {
        using var input = File.OpenRead(source).AsRandomAccessStream();
        using var output = File.Create(target).AsRandomAccessStream();
        var original = await MediaEncodingProfile.CreateFromStreamAsync(input).AsTask(token).ConfigureAwait(false);
        if (original.Video is not { Width: > 0, Height: > 0 } video)
            throw new IOException("Windows could not read the source video.");
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = (video.Width + 1) & ~1u;
        profile.Video.Height = (video.Height + 1) & ~1u;
        profile.Video.Bitrate = (uint)Math.Clamp((long)video.Width * video.Height * 4, 2_000_000, 36_000_000);
        if (video.FrameRate.Numerator > 0 && video.FrameRate.Denominator > 0)
        {
            profile.Video.FrameRate.Numerator = video.FrameRate.Numerator;
            profile.Video.FrameRate.Denominator = video.FrameRate.Denominator;
        }
        if (original.Audio is null) profile.Audio = null;
        var reason = TranscodeFailureReason.Unknown;
        foreach (var hardware in new[] { true, false })
        {
            input.Seek(0);
            output.Size = 0;
            output.Seek(0);
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = hardware, AlwaysReencode = true };
            var prepared = await transcoder.PrepareStreamTranscodeAsync(input, output, profile).AsTask(token).ConfigureAwait(false);
            if (!prepared.CanTranscode) { reason = prepared.FailureReason; continue; }
            try
            {
                await prepared.TranscodeAsync().AsTask(token, new Progress<double>(value =>
                    status.Report($"Converting to H.264 MP4… {value:0}%"))).ConfigureAwait(false);
                return;
            }
            catch (COMException) when (hardware && !token.IsCancellationRequested) { }
        }
        throw new IOException($"Windows could not convert this video ({reason}).");
    }

    private async Task RecordWallpaper(string executable, string project, string target, int seconds,
        IProgress<string> status, CancellationToken token, Dictionary<string, object>? properties)
    {
        status.Report("Opening the wallpaper in Wallpaper Engine…");
        if(properties is { Count: >0 }){
            project=await Task.Run(()=>PrepareProject(project,Path.Combine(settings.BaseDirectory,"wallpaper-engine-projects"),properties,token),token).ConfigureAwait(false);
        }
        await EnsureRendererRunning(executable, token).ConfigureAwait(false);

        var title = "SteamBoy wallpaper " + Guid.NewGuid().ToString("N")[..10];
        Command(executable, "-control", "openWallpaper", "-file", project, "-playInWindow", title,
            "-width", "1920", "-height", "1080", "-borderless", "true", "-activate", "false");
        try
        {
            var window = await FindRendererWindow(title, token).ConfigureAwait(false);
            await Task.Run(() => Desktop.BlockWallpaperInput(window), token)
                .WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            await Task.Delay(2000, token).ConfigureAwait(false);
            if (properties is { Count: > 0 }) {
                status.Report("Applying wallpaper options…");
                await ApplyProperties(executable, title, properties, token).ConfigureAwait(false);
                log.Write($"Sent {properties.Count} wallpaper options to {title}.");
                await Task.Delay(1500,token).ConfigureAwait(false);
            }
            await Task.Run(() => RecordWindow(window, target, seconds, status, token), token).ConfigureAwait(false);
        }
        finally { CloseRendererWindow(executable, title, log); }
    }

    internal static async Task EnsureRendererRunning(string executable, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Running("wallpaper32") && !Running("wallpaper64"))
        {
            Command(executable);
            await Task.Delay(2000, token).ConfigureAwait(false);
        }
    }

    internal static async Task<IntPtr> FindRendererWindow(string title, CancellationToken token)
    {
        var deadline = Environment.TickCount64 + 15000;
        while (Environment.TickCount64 < deadline)
        {
            token.ThrowIfCancellationRequested();
            if (FindWindow(null, title) is var window && window != IntPtr.Zero) return window;
            await Task.Delay(100, token).ConfigureAwait(false);
        }
        throw new IOException("Wallpaper Engine did not open the wallpaper. Start Wallpaper Engine and try again.");
    }

    internal static async Task ApplyProperties(string executable, string title, Dictionary<string, object> properties,
        CancellationToken token)
    {
        // Wallpaper Engine reads RAW~(...)~END from the raw command line.
        using var apply = Process.Start(PropertyCommand(executable, title, properties))
            ?? throw new IOException("Wallpaper Engine could not receive the selected options.");
        await apply.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
        if (apply.ExitCode != 0) throw new IOException("Wallpaper Engine rejected the selected options.");
    }

    internal static void CloseRendererWindow(string executable, string title, LauncherLog log)
    {
        try { Command(executable, "-control", "closeWallpaper", "-location", title); }
        catch (Win32Exception ex) { log.Write($"Could not close Wallpaper Engine window: {ex.Message}"); }
    }

    internal static string PrepareProject(string project,string cache,IReadOnlyDictionary<string,object> properties,CancellationToken token)
    {
        var source=Path.GetFullPath(project);var root=Path.GetDirectoryName(source)!;
        // A different setting combination gets a distinct project identity so the renderer
        // cannot restore settings cached for a previous recording of the same scene.
        var identity=source.ToUpperInvariant()+"|"+File.GetLastWriteTimeUtc(source).Ticks+"|"+
            System.Text.Json.JsonSerializer.Serialize(properties.OrderBy(p=>p.Key,StringComparer.Ordinal).ToDictionary(p=>p.Key,p=>p.Value));
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..20];
        var directory=Path.GetFullPath(Path.Combine(cache,key));
        if(directory.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The recording cache must be outside the wallpaper's source folder.");
        Directory.CreateDirectory(directory);
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        foreach(var file in Directory.EnumerateFiles(root,"*",options)){
            token.ThrowIfCancellationRequested();
            if(file.Equals(source,StringComparison.OrdinalIgnoreCase))continue;
            var target=Path.Combine(directory,Path.GetRelativePath(root,file));
            var original=new FileInfo(file);var copy=new FileInfo(target);
            if(copy.Exists&&copy.Length==original.Length&&copy.LastWriteTimeUtc==original.LastWriteTimeUtc)continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,true);File.SetLastWriteTimeUtc(target,original.LastWriteTimeUtc);
        }
        var document=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(source))
            ?? throw new IOException("The wallpaper project is empty.");
        if(document["general"]?["properties"] is System.Text.Json.Nodes.JsonObject definitions)
            foreach(var property in properties)if(definitions[property.Key] is System.Text.Json.Nodes.JsonObject definition)
                definition["value"]=System.Text.Json.JsonSerializer.SerializeToNode(property.Value);
        var prepared=Path.Combine(directory,Path.GetFileName(source));
        File.WriteAllText(prepared+".pending",document.ToJsonString());File.Move(prepared+".pending",prepared,true);
        return prepared;
    }

    internal static ProcessStartInfo PropertyCommand(string executable,string title,Dictionary<string,object> properties)
    {
        if(title.Contains('"'))throw new ArgumentException("Invalid wallpaper window name.",nameof(title));
        var json=System.Text.Json.JsonSerializer.Serialize(properties);
        return new ProcessStartInfo(executable){WorkingDirectory=Path.GetDirectoryName(executable)!,UseShellExecute=false,CreateNoWindow=true,
            Arguments=$"-control applyProperties -location \"{title}\" -properties RAW~({json})~END"};
    }

    private static async Task RecordWindow(IntPtr window, string file, int seconds, IProgress<string> status,
        CancellationToken token)
    {
        using var recorder = Recorder.CreateRecorder(new RecorderOptions {
            SourceOptions = new SourceOptions {
                RecordingSources = [new WindowRecordingSource(window) { IsCursorCaptureEnabled = false }]
            },
            VideoEncoderOptions = new VideoEncoderOptions {
                Framerate = 30, IsFixedFramerate = true, IsHardwareEncodingEnabled = true, Bitrate = 10_000_000
            }
        });
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.OnStatusChanged += (_, args) =>
        {
            if (args.Status == RecorderStatus.Recording) started.TrySetResult();
        };
        recorder.OnRecordingComplete += (_, _) => complete.TrySetResult();
        recorder.OnRecordingFailed += (_, args) => complete.TrySetException(new IOException(args.Error));
        recorder.Record(file);
        try
        {
            var ready = await Task.WhenAny(started.Task, complete.Task).WaitAsync(TimeSpan.FromSeconds(12), token)
                .ConfigureAwait(false);
            await ready.ConfigureAwait(false);
            for (var left = seconds; left > 0; left--)
            {
                status.Report($"Recording wallpaper… {left}s");
                var wait = Task.Delay(1000, token);
                if (await Task.WhenAny(wait, complete.Task).ConfigureAwait(false) == complete.Task)
                {
                    await complete.Task.ConfigureAwait(false);
                    throw new IOException("The wallpaper window closed before the recording finished.");
                }
                await wait.ConfigureAwait(false);
            }
        }
        finally { if (!complete.Task.IsCompleted) recorder.Stop(); }
        await complete.Task.WaitAsync(TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
    }

    internal static void Command(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(executable) {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
    }

    private static bool Running(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var match in matches) match.Dispose();
        return matches.Length > 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string title);
}
