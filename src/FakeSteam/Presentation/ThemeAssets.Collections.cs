using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;

public sealed partial class ThemeAssets
{
    private readonly Dictionary<string, string> xmbConsoleIcons = new(StringComparer.Ordinal);
    private readonly object collectionCoverIndexLock = new();

    private void IndexXmbConsoleIcons(string projectAssets, string packagedAssets, LauncherLog log)
    {
        foreach (var root in new[] { PackagedArtwork.Overrides, projectAssets, packagedAssets }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.Combine(root, "consoles_wf");
            if (!Directory.Exists(folder)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase))
                    xmbConsoleIcons.TryAdd(ConsoleCollections.Key(Path.GetFileNameWithoutExtension(file)), file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"Could not read XMB console icons: {ex.Message}");
            }
        }
    }

    internal BitmapSource? XmbWireframe(SteamCollection collection)
    {
        var platform = Roles.Platform(collection) ?? ConsoleCollections.Key(collection.SteamName ?? collection.Name);
        return BoxImage(xmbConsoleIcons.GetValueOrDefault(platform), 288);
    }

    internal BitmapSource? XmbConsoleImage(SteamCollection collection) =>
        XmbWireframe(collection) ?? BoxImage(CollectionCover(collection), 288);

    private (DateTime Default, DateTime Overrides)? collectionCoverIndexStamp;
    private IReadOnlyDictionary<string, string> collectionCoverIndex = new Dictionary<string, string>();

    private IReadOnlyDictionary<string, string> CollectionCoverFiles()
    {
        lock (collectionCoverIndexLock)
        {
            try
            {
                var overrides = Path.Combine(PackagedArtwork.Overrides, "Collection Covers");
                var stamp = (Directory.GetLastWriteTimeUtc(collectionCoverDirectory), Directory.GetLastWriteTimeUtc(overrides));
                if (stamp == collectionCoverIndexStamp) return collectionCoverIndex;
                collectionCoverIndex = new[] { overrides, collectionCoverDirectory }.Where(Directory.Exists)
                    .SelectMany(folder => Directory.EnumerateFiles(folder)
                        .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
                        .OrderBy(path => !Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(path => path, StringComparer.OrdinalIgnoreCase))
                    .DistinctBy(path => CollectionFileKey(Path.GetFileNameWithoutExtension(path)))
                    .ToDictionary(path => CollectionFileKey(Path.GetFileNameWithoutExtension(path)));
                collectionCoverIndexStamp = stamp;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return collectionCoverIndex;
        }
    }

    public string? CollectionCover(SteamCollection collection)
    {
        if (collectionImageOverrides.GetValueOrDefault(collection.Id) is { } custom && File.Exists(custom))
            return custom;

        var key=CollectionFileKey(collection.Name);
        var platform = Roles.Platform(collection);
        if (NoSteamLogos && platform is not null && noSteamLogoCovers.GetValueOrDefault(platform) is { } logoFree && File.Exists(logoFree))
            return PackagedArtwork.FindOverride(Path.Combine("no steam logos", Path.GetFileName(logoFree))) ?? logoFree;
        var consoleKey=CollectionFileKey((platform ?? ConsoleCollections.Key(collection.Name)) switch
        {
            "gb" => "gameboy",
            "psvita" => "vita",
            var console => console
        });
        var steamKey = CollectionFileKey(collection.SteamName ?? collection.Name);
        var collectionCoverNames = CollectionCoverFiles();
        if (collectionCoverNames.GetValueOrDefault(key) is { } named && File.Exists(named)) return named;
        if (collectionCovers.GetValueOrDefault(collection.Id) is { } mapped && File.Exists(mapped)) return mapped;
        if (collectionCoverNames.GetValueOrDefault(steamKey) is { } original && File.Exists(original)) return original;
        if (collectionCoverNames.GetValueOrDefault(consoleKey) is { } consoleCover && File.Exists(consoleCover)) return consoleCover;
        var images=collection.Games.Select(game=>SteamArt(game,SteamArtworkSlot.Poster)).Where(p=>p is not null&&File.Exists(p)).Take(4).Cast<string>().ToArray();
        if(images.Length==0)return null;
        var identity=collection.Id+"|"+string.Join("|",images.Select(p=>p+"|"+new FileInfo(p).Length+"|"+File.GetLastWriteTimeUtc(p).Ticks));
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
        var directory=Path.Combine(settings.BaseDirectory,"collection-covers");
        var file=Path.Combine(directory,digest+".png");
        if(File.Exists(file))return file;
        try{
            const int size=512;var drawing=new DrawingVisual();var loaded=images.Select(p=>BoxImage(p,600)).Where(b=>b is not null).Cast<BitmapSource>().ToArray();
            if(loaded.Length==0)return null;
            using(var dc=drawing.RenderOpen()){
                dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,size,size));
                for(var i=0;i<loaded.Length;i++){
                    var tile=loaded.Length==1?new Rect(0,0,size,size):loaded.Length==4?new Rect(i%2*256,i/2*256,256,256):new Rect(i*size/(double)loaded.Length,0,size/(double)loaded.Length,size);
                    dc.PushClip(new RectangleGeometry(tile));var bitmap=loaded[i];var scale=Math.Max(tile.Width/bitmap.PixelWidth,tile.Height/bitmap.PixelHeight);
                    var w=bitmap.PixelWidth*scale;var h=bitmap.PixelHeight*scale;
                    dc.DrawImage(bitmap,new Rect(tile.X+(tile.Width-w)/2,tile.Y+(tile.Height-h)/2,w,h));dc.Pop();
                }
            }
            var rendered=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);rendered.Render(drawing);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(rendered));Directory.CreateDirectory(directory);
            var temporary=file+"."+Guid.NewGuid().ToString("N")+".pending";
            try{using(var output=File.Create(temporary))encoder.Save(output);File.Move(temporary,file,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
            return file;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or NotSupportedException){return null;}
    }
}
