using System.Diagnostics;
using System.Windows.Media;

namespace FakeSteam.Windows;

internal sealed class NavigationSound : IDisposable
{
    private const int SampleRate = 44100;
    private readonly MediaPlayer player = new();
    private readonly TimeSpan cueDuration;
    private bool ready;
    private bool loop;
    private long lastPlay;

    public NavigationSound(bool tink = false, int style = 0)
    {
        style = tink ? 5 : style;
        cueDuration = TimeSpan.FromMilliseconds(Length(style));
        player.Volume = .75;
        player.MediaOpened += (_, _) =>
        {
            ready = true;
            if (loop) player.Play();
        };
        player.MediaEnded += (_, _) =>
        {
            if (!loop) return;
            player.Position = TimeSpan.Zero;
            player.Play();
        };
        player.Open(new Uri(Prepare(style)));
    }

    internal static string Prepare(int style)
    {
        var directory = Path.Combine(PortableStorage.RuntimeDirectory, "audio", "v4");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"tone-{style}.wav");
        if (File.Exists(file)) return file;
        var temporary = file + "." + Guid.NewGuid().ToString("N");
        var samples = SampleRate * Length(style) / 1000;
        try
        {
            using (var writer = new BinaryWriter(File.Create(temporary)))
            {
                writer.Write("RIFF"u8);
                writer.Write(36 + samples * 2);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(SampleRate);
                writer.Write(SampleRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write(samples * 2);
                for (var i = 0; i < samples; i++)
                {
                    var time = (double)i / SampleRate;
                    var value = style == 4 ? AmbientSample(time) : CueSample(time, style, samples / (double)SampleRate);
                    writer.Write((short)(Math.Clamp(value, -1, 1) * short.MaxValue));
                }
            }
            try { File.Move(temporary, file); }
            catch (IOException) when (File.Exists(file)) { }
            return file;
        }
        finally { File.Delete(temporary); }
    }

    private static int Length(int style) => style switch { 4 => 12000, 3 => 96, 5 => 155, _ => 128 };

    private static double CueSample(double time, int style, double duration)
    {
        var (frequency, level) = style switch
        {
            1 => (690d, .105), 2 => (360d, .11), 3 => (165d, .055),
            5 => (975d, .09), _ => (510d, .10)
        };
        var attack = Math.Min(1, time / .009);
        var release = Math.Clamp((duration - time - 1d / SampleRate) / .025, 0, 1);
        var envelope = attack * attack * release * release * Math.Exp(-3.5 * time / duration);
        var phase = 2 * Math.PI * frequency * time;
        return level * envelope * (Math.Sin(phase) + .12 * Math.Sin(2 * phase));
    }

    private static double AmbientSample(double time)
    {
        var sample = .0008 * (Math.Sin(2 * Math.PI * 89 * time) + Math.Sin(2 * Math.PI * 113 * time));
        foreach (var start in new[] { 2d, 7.5 })
        {
            var elapsed = time - start;
            if (elapsed < 0 || elapsed >= .42) continue;
            var fade = Math.Min(1, (.42 - elapsed) / .05);
            sample += .012 * Math.Sin(2 * Math.PI * (1700 * elapsed + 550 * elapsed * elapsed)) *
                (1 - Math.Exp(-elapsed / .02)) * Math.Exp(-elapsed / .1) * fade;
        }
        return sample;
    }

    public void Play()
    {
        if (!ready || (lastPlay != 0 && Stopwatch.GetElapsedTime(lastPlay) < cueDuration)) return;
        lastPlay = Stopwatch.GetTimestamp();
        loop = false;
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    public void PlayLoop()
    {
        if (loop) return;
        loop = true;
        if (!ready) return;
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    public void Stop()
    {
        if (!loop) return;
        loop = false;
        player.Pause();
    }

    public void Dispose() => player.Close();
}
