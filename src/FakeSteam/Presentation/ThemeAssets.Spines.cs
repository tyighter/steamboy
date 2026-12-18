using System.Text.Json;
using System.Text.RegularExpressions;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public sealed partial class ThemeAssets
{
    private sealed record SpineEntry(string Folder,string? Imported,double? Depth,int Rotation,bool Logo,bool Generated);
    private readonly Dictionary<string,SpineEntry> organized = new(StringComparer.Ordinal);
    private string spineLibrary = "";
    private LauncherLog? spineLog;
    internal Func<Game, string?>? MatchedSpine { get; set; }
    internal string SpineFolder(Game game){var entry=organized.GetValueOrDefault(game.Key)??organized.GetValueOrDefault("artwork:"+game.ArtworkId);var folder=entry is null?spineLibrary:Path.GetFullPath(Path.Combine(spineLibrary,entry.Folder));return Directory.Exists(folder)?folder:Directory.Exists(spineLibrary)?spineLibrary:ImageFilePicker.FindProjectDirectory(settings);}
    internal string EditableSpineFolder(Game game){var entry=organized.GetValueOrDefault(game.Key)??organized.GetValueOrDefault("artwork:"+game.ArtworkId);var relative=entry?.Folder??Path.Combine(SpinePlatform(CasePlatform(game)),SpineName(game.Name));var root=Path.GetFullPath(spineLibrary);var folder=Path.GetFullPath(Path.Combine(root,relative));if(!folder.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Spine folder leaves the project spine library.");return folder;}
    private void LoadSpineLibrary(string themeRoot,LauncherLog log)
    {
        spineLibrary=settings.SpineLibrary is { } folder ? settings.Resolve(folder) : Path.GetFullPath(Path.Combine(themeRoot,"..","Spines"));
        spineLog=log;
        try
        {
            var index=Path.Combine(spineLibrary,"index.json");
            if(!File.Exists(index))return;
            using var json=JsonDocument.Parse(File.ReadAllText(index));
            foreach(var item in json.RootElement.EnumerateArray())
            {
                var key=Value(item,"key");var relative=Value(item,"folder");
                if(key is null || relative is null)continue;
                organized[key]=new SpineEntry(relative,Value(item,"imported"),
                    item.TryGetProperty("depth",out var depth) && depth.TryGetDouble(out var d) ? Math.Clamp(d,.12,.48) : null,
                    item.TryGetProperty("rotation",out var angle) && angle.TryGetInt32(out var a) ? a : 0,
                    item.TryGetProperty("logo",out var logo) && logo.ValueKind==JsonValueKind.True,
                    item.TryGetProperty("generatedPokemon",out var generated) && generated.ValueKind==JsonValueKind.True);
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { log.Write($"Could not read organized spine library: {ex.Message}"); }
    }
    private (string? Left,string? Right,string? Top,double Depth,int Rotation,bool Logo,bool Manual,SpineAlignment Alignment,int RightRotation,CaseSideEdits SideEdits) OrganizedSpine(Game game,double importedDepth,int rotation,bool logo)
    {
        organized.TryGetValue(game.Key,out var entry);
        entry ??= organized.GetValueOrDefault("artwork:"+game.ArtworkId);
        var platform = CasePlatform(game);
        var depth = GameCase.PlatformDepth(platform);
        var relative=entry?.Folder ?? Path.Combine(SpinePlatform(platform),SpineName(game.Name));
        var folder=Path.GetFullPath(Path.Combine(spineLibrary,relative));
        if(!folder.StartsWith(spineLibrary.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            return (null,null,null,depth,rotation,logo,false,default,0,default);
        var manual=Image("left") ?? Image("spine");
        var imported=entry is {Imported:not null} && Path.GetFileName(entry.Imported)==entry.Imported
            ? Path.Combine(folder,entry.Imported) : null;
        if(imported is not null && !File.Exists(imported))imported=null;
        var useSteamLogo=false;
        var explicitRotation = false;
        var explicitLogo = false;
        SpineAlignment alignment = default;
        var rightRotation = 0;
        CaseSideEdits sideEdits = default;
        rotation=manual is not null ? 0 : entry?.Rotation ?? rotation;
        logo=manual is null && (entry?.Logo ?? logo);
        try
        {
            var options=Path.Combine(folder,"spine.json");
            if(File.Exists(options))
            {
                using var json=JsonDocument.Parse(File.ReadAllText(options));var item=json.RootElement;
                // Older workbench saves copied the current CSS/index depth (or
                // the old .22 default) even when only editing the artwork.
                if (item.TryGetProperty("depth", out var raw) && raw.TryGetDouble(out var d) && double.IsFinite(d))
                {
                    var copied = item.TryGetProperty("steamLogo", out _) && !item.TryGetProperty("depthOverride", out _) &&
                        (d == .22 || d == (entry?.Depth ?? importedDepth));
                    if (!copied) depth = Math.Clamp(d, .12, .48);
                }
                if(item.TryGetProperty("rotation",out raw) && raw.TryGetInt32(out var angle))
                {
                    rotation = angle;
                    explicitRotation = true;
                }
                if(item.TryGetProperty("rightRotation",out raw) && raw.TryGetInt32(out var rightAngle) && rightAngle % 90 == 0)
                    rightRotation = (rightAngle % 360 + 360) % 360;
                if(item.TryGetProperty("logo",out raw))logo=explicitLogo=raw.ValueKind==JsonValueKind.True;
                if(item.TryGetProperty("steamLogo",out raw))useSteamLogo=raw.ValueKind==JsonValueKind.True;
                var legacyZoom = ReadOffset("zoomDelta", -.75, 3);
                alignment = new(ReadOffset("scaleXDelta", -.75, 3, legacyZoom),
                    ReadOffset("scaleYDelta", -.75, 3, legacyZoom), ReadOffset("panX", -1, 1), ReadOffset("panY", -1, 1));
                sideEdits = new(ReadAlignment("right"), ReadAlignment("top"),
                    item.TryGetProperty("topRotation", out var top) && top.TryGetInt32(out var topAngle) && topAngle % 90 == 0
                        ? (topAngle % 360 + 360) % 360 : 0);
                SpineAlignment ReadAlignment(string face) => new(ReadOffset(face + "ScaleXDelta", -.75, 3),
                    ReadOffset(face + "ScaleYDelta", -.75, 3), ReadOffset(face + "PanX", -1, 1), ReadOffset(face + "PanY", -1, 1));
                double ReadOffset(string name, double min, double max, double fallback = 0) =>
                    item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
                    value.TryGetDouble(out var number) && double.IsFinite(number) ? Math.Clamp(number, min, max) : fallback;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { spineLog?.Write($"Could not read spine options for {game.Name}: {ex.Message}"); }
        if (manual is null && !useSteamLogo && !explicitLogo && MatchedSpine?.Invoke(game) is { } matched)
        {
            imported = matched;
            logo = false;
            if (!explicitRotation) rotation = 0;
        }
        return (useSteamLogo?SteamArt(game,SteamArtworkSlot.Logo):manual??imported,Image("right"),Image("top"),depth,rotation,useSteamLogo||logo,!useSteamLogo&&manual is not null,alignment,rightRotation,sideEdits);

        string? Image(string name) => new[]{".png",".jpg",".jpeg",".webp",".bmp"}
            .Select(extension=>Path.Combine(folder,name+extension)).FirstOrDefault(File.Exists);
    }
    internal bool PokemonCollectionMember(Game game) => collectionArtwork.PokemonMembers.Contains(game.Key);
    private static string SpinePlatform(string key) => key switch {
        "gba"=>"GBA","gbc"=>"GBC","gb"=>"Game Boy","ds"=>"DS","3ds"=>"3DS","snes"=>"SNES","nes"=>"NES","n64"=>"N64",
        "gamecube"=>"GameCube","switch"=>"Switch","switch2"=>"Switch 2","wii"=>"Wii","wiiu"=>"Wii U","xbox"=>"Xbox","xbox360"=>"Xbox 360",
        "windows" or "pc" or "steam"=>"PC",_=>"Other"};
    private static string SpineName(string name)
    {
        var invalid=Path.GetInvalidFileNameChars();
        var safe=string.Concat(name.Normalize().Replace("™","").Replace("®","").Select(c=>invalid.Contains(c)?" - ":c.ToString()));
        return Regex.Replace(safe,@"\s+"," ").Trim(' ','.');
    }
}
