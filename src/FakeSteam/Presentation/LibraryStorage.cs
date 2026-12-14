using System.IO.Compression;
using System.Text.Json;
namespace FakeSteam.Presentation;
internal static class LibraryStorage
{
    internal static IEnumerable<string> Files(string root){if(!Directory.Exists(root))yield break;var pending=new Stack<string>();pending.Push(root);while(pending.Count>0){var dir=pending.Pop();foreach(var file in Directory.EnumerateFiles(dir))if((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)yield return file;foreach(var child in Directory.EnumerateDirectories(dir))if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)pending.Push(child);}}
    internal static string Backup(Settings settings,string project,string? steamGrid=null){
        var directory=Path.Combine(project,"backups");Directory.CreateDirectory(directory);var file=Path.Combine(directory,$"SteamBoy-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.zip");
        using var zip=ZipFile.Open(file,ZipArchiveMode.Create);
        foreach(var path in Files(settings.BaseDirectory).Where(p=>Path.GetDirectoryName(p)==Path.GetFullPath(settings.BaseDirectory)&&Path.GetExtension(p).Equals(".json",StringComparison.OrdinalIgnoreCase)))zip.CreateEntryFromFile(path,"runtime/"+Path.GetFileName(path),CompressionLevel.Fastest);
        foreach(var folder in new[]{"media","steam-artwork","wallpaper-options","store-media","collection-images"})foreach(var path in Files(Path.Combine(settings.BaseDirectory,folder)))if(Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".json" or ".bmp" || folder=="media"&&Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".wmv")zip.CreateEntryFromFile(path,"runtime/"+Path.GetRelativePath(settings.BaseDirectory,path).Replace('\\','/'),CompressionLevel.Fastest);
        foreach(var folder in new[]{"assets","library-data/steam-artwork","library-data/extra-assets"})foreach(var path in Files(Path.Combine(project,folder)))if(Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".json" or ".txt" or ".ico")zip.CreateEntryFromFile(path,"project/"+Path.GetRelativePath(project,path).Replace('\\','/'),CompressionLevel.Fastest);
        if(File.Exists(Path.Combine(project,"logo.png")))zip.CreateEntryFromFile(Path.Combine(project,"logo.png"),"project/logo.png",CompressionLevel.Fastest);
        if(steamGrid is not null)foreach(var path in Files(steamGrid))if(Path.GetDirectoryName(path)==Path.GetFullPath(steamGrid)&&Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")zip.CreateEntryFromFile(path,"steam-grid/"+Path.GetFileName(path),CompressionLevel.Fastest);
        var entry=zip.CreateEntry("manifest.json");using(var writer=new StreamWriter(entry.Open()))writer.Write(JsonSerializer.Serialize(new{Format=1,Created=DateTimeOffset.Now,Product="SteamBoy",Includes="Preferences, matches, manual media, Steam custom artwork, assets, spines and app logo; excludes games, credentials, tools and automatic trailer downloads."}));
        return file;
    }
    internal static void Restore(string archive,Settings settings,string project,string? steamGrid=null){
        using var zip=ZipFile.OpenRead(archive);if(zip.GetEntry("manifest.json") is not {} manifest)throw new InvalidDataException("Not a SteamBoy backup.");using(var doc=JsonDocument.Parse(manifest.Open()))if(doc.RootElement.GetProperty("Format").GetInt32()!=1||doc.RootElement.GetProperty("Product").GetString()!="SteamBoy")throw new InvalidDataException("Unsupported backup.");
        long total=0;var plan=new List<(ZipArchiveEntry Entry,string Target)>();
        foreach(var entry in zip.Entries){if(entry.FullName=="manifest.json"||entry.FullName.EndsWith('/'))continue;var name=entry.FullName.Replace('\\','/');string root,relative;
            if(name.StartsWith("runtime/",StringComparison.Ordinal)){root=Path.GetFullPath(settings.BaseDirectory);relative=name[8..];var first=relative.Split('/')[0];if(relative.Contains('/')&&!new[]{"media","steam-artwork","wallpaper-options","store-media","collection-images"}.Contains(first))throw new InvalidDataException("Unexpected backup directory.");}
            else if(name.StartsWith("project/",StringComparison.Ordinal)){root=Path.GetFullPath(project);relative=name[8..];if(relative!="logo.png"&&!relative.StartsWith("assets/",StringComparison.Ordinal)&&!relative.StartsWith("library-data/steam-artwork/",StringComparison.Ordinal)&&!relative.StartsWith("library-data/extra-assets/",StringComparison.Ordinal))throw new InvalidDataException("Unexpected backup directory.");}
            else if(name.StartsWith("steam-grid/",StringComparison.Ordinal)){if(steamGrid is null)throw new InvalidDataException("This backup includes Steam custom artwork, but no Steam account was found.");root=Path.GetFullPath(steamGrid);relative=name[11..];if(relative.Contains('/')||Path.GetExtension(relative).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp"))throw new InvalidDataException("Unexpected Steam artwork entry.");}
            else throw new InvalidDataException("Unexpected backup entry.");
            if(relative.Split('/').Any(p=>p is ".." or "."||p.Contains(':'))||Path.IsPathFullyQualified(relative)||Path.GetExtension(relative).ToLowerInvariant() is not (".json" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".txt" or ".ico")&&!(name.StartsWith("runtime/media/",StringComparison.Ordinal)&&Path.GetExtension(relative).ToLowerInvariant() is ".mp4" or ".m4v" or ".wmv"))throw new InvalidDataException("Unsafe backup entry.");
            var target=Path.GetFullPath(Path.Combine(root,relative));if(!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Backup path escaped its folder.");
            for(var parent=Path.GetDirectoryName(target);parent is not null&&parent.Length>=root.Length;parent=Path.GetDirectoryName(parent))if(Directory.Exists(parent)&&(File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Restore cannot write through linked folders.");
            if(File.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Restore cannot replace linked files.");
            total+=entry.Length;if(total>4L*1024*1024*1024||entry.Length>512L*1024*1024)throw new InvalidDataException("Backup is too large.");plan.Add((entry,target));
        }
        var staging=Path.GetFullPath(Path.Combine(project,".restore-"+Guid.NewGuid().ToString("N")));var projectRoot=Path.GetFullPath(project).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!staging.StartsWith(projectRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsafe staging folder.");Directory.CreateDirectory(staging);
        try{
            // Validate/decompress the whole archive before replacing any existing file.
            for(var i=0;i<plan.Count;i++){
                using var input=plan[i].Entry.Open();using var output=File.Create(Path.Combine(staging,i.ToString()));var buffer=new byte[65536];int count;
                while((count=input.Read(buffer,0,buffer.Length))>0){if(output.Length+count>plan[i].Entry.Length)throw new InvalidDataException("Backup entry size does not match its manifest.");output.Write(buffer,0,count);}
                if(output.Length!=plan[i].Entry.Length)throw new InvalidDataException("Incomplete backup entry.");
            }
            Backup(settings,project,steamGrid);
            for(var i=0;i<plan.Count;i++){var target=plan[i].Target;Directory.CreateDirectory(Path.GetDirectoryName(target)!);var temp=target+".restore-"+Guid.NewGuid().ToString("N");try{File.Copy(Path.Combine(staging,i.ToString()),temp);File.Move(temp,target,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
        }finally{if(Directory.Exists(staging)&&staging.StartsWith(projectRoot,StringComparison.OrdinalIgnoreCase))Directory.Delete(staging,true);}
    }
}
