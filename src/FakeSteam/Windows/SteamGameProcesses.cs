using System.Globalization;
using System.Text.RegularExpressions;

namespace FakeSteam.Windows;

internal sealed class SteamGameProcesses
{
    private static readonly Regex ProcessChange = new(
        @"^\[(?<time>[^\]]+)\] AppID (?<app>\d+) (?:adding PID (?<added>\d+) as a tracked process|no longer tracking PID (?<removed>\d+))\b",
        RegexOptions.CultureInvariant);
    private readonly string path;
    private readonly ulong appId;
    private readonly DateTime since;
    private readonly bool includeExisting;
    private readonly Dictionary<int,DateTime> tracked = [];
    private long offset;
    private string partial = "";

    public SteamGameProcesses(string steamRoot, ulong appId,bool includeExisting=false)
    {
        path = Path.Combine(steamRoot, "logs", "gameprocess_log.txt");
        this.appId = appId;
        this.includeExisting=includeExisting;since=includeExisting?DateTime.MinValue:DateTime.Now.AddSeconds(-1);
        try { if (!includeExisting&&File.Exists(path)) offset = new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Include(HashSet<int> processes)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < offset)
            {
                offset = 0;
                partial = "";
                tracked.Clear();
            }
            if (stream.Length > offset)
            {
                stream.Position = offset;
                using var reader = new StreamReader(stream);
                var lines = (partial + reader.ReadToEnd()).Split('\n');
                offset = stream.Position;
                partial = lines[^1];
                foreach (var line in lines.AsSpan(0, lines.Length - 1))
                {
                    var match = ProcessChange.Match(line);
                    if (!match.Success || !ulong.TryParse(match.Groups["app"].Value, out var id) || id != appId ||
                        !DateTime.TryParseExact(match.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || time < since) continue;
                    if (int.TryParse(match.Groups["added"].Value, out var added)) tracked[added]=time;
                    if (int.TryParse(match.Groups["removed"].Value, out var removed)) tracked.Remove(removed);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach(var (id,added) in tracked){
            if(!includeExisting){processes.Add(id);continue;}
            try{using var process=System.Diagnostics.Process.GetProcessById(id);
                if(!process.HasExited&&process.StartTime<=added.AddSeconds(2))processes.Add(id);
            }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
    }
}
