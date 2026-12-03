using System.Text.Json;
namespace FakeSteam.Presentation;
internal sealed partial class GameMedia
{
    private sealed record Failure(string Reason,string? Source,DateTimeOffset When);
    private readonly object failureGate=new();private Dictionary<string,Failure>? failures;
    private string FailurePath=>Path.Combine(settings.BaseDirectory,"media-failures.json");
    private Dictionary<string,Failure> Failures {get{if(failures is not null)return failures;try{return failures=File.Exists(FailurePath)?JsonSerializer.Deserialize<Dictionary<string,Failure>>(File.ReadAllText(FailurePath))??[]:[];}catch(Exception ex)when(ex is IOException or JsonException){return failures=[];}}}
    internal string? MediaFailure(string key){lock(failureGate)return Failures.GetValueOrDefault(key)?.Reason;}
    internal void RecordMediaFailure(string key,string reason,Uri? source=null){lock(failureGate){Failures[key]=new(reason[..Math.Min(180,reason.Length)],source?.ToString(),DateTimeOffset.UtcNow);SaveFailures();}}
    internal void ClearMediaFailure(string key){lock(failureGate)if(Failures.Remove(key))SaveFailures();}
    private void SaveFailures(){try{Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(FailurePath,JsonSerializer.Serialize(Failures));}catch(IOException ex){log.Write(ex.Message);}}
    internal bool HasInvalidTrailer(IEnumerable<MediaItem> items)=>items.Where(i=>i.IsTrailer).Select(i=>i.Source.IsFile?i.Source.LocalPath:TrailerCachePath(i)).Any(file=>File.Exists(file)&&Path.GetExtension(file).Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&!IsMp4(file));
    private void RetryFailedCache(string key){lock(failureGate){if(Failures.GetValueOrDefault(key)?.Source is {} source&&Uri.TryCreate(source,UriKind.Absolute,out var uri)&&uri.IsFile){var file=Path.GetFullPath(uri.LocalPath);if(file.StartsWith(Path.GetFullPath(cache).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(file).Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&File.Exists(file))File.Delete(file);}ClearMediaFailure(key);}}
}
