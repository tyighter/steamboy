using System.Globalization;

namespace FakeSteam.Steam;

internal sealed record SteamInstallation(bool Installed,bool Installing,bool Paused,double? Progress,string? Directory)
{
    internal bool UpdateAvailable { get; init; }

    public static SteamInstallation Read(Game game,IReadOnlyList<string> libraries)
    {
        if(game.IsShortcut)return new(true,false,false,null,game.InstallDirectory);
        foreach(var library in libraries){
            var path=Path.Combine(library,"steamapps",$"appmanifest_{game.LaunchId}.acf");
            try{
                if(!File.Exists(path))continue;
                var state=KeyValues.ReadText(path).Get<Dictionary<string,object>>("AppState");if(state is null)continue;
                ulong Number(string name)=>ulong.TryParse(state.Get<string>(name),NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)?n:0;
                var folder=state.Get<string>("installdir");
                var directory=!string.IsNullOrWhiteSpace(folder)&&folder!="."&&folder!=".."&&Path.GetFileName(folder)==folder?Path.Combine(library,"steamapps","common",folder):null;
                var flags=Number("StateFlags");var installed=(flags&4)!=0&&directory is not null&&System.IO.Directory.Exists(directory);
                var total=Number("BytesToDownload");var done=Number("BytesDownloaded");
                if(total==0){total=Number("BytesToStage");done=Number("BytesStaged");}
                const ulong transferFlags=2|256|512|1024|131072|262144|524288|1048576|2097152|4194304|8388608;
                var installing=!installed&&((flags&transferFlags)!=0||total>0&&done<total);
                var updateAvailable = (flags & 2) != 0 && (installed ||
                    Number("buildid") > 0 && directory is not null && System.IO.Directory.Exists(directory));
                return new(installed,installing,(flags&512)!=0,total>0?Math.Clamp(done/(double)total,0,1):null,directory)
                    { UpdateAvailable = updateAvailable };
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException){}
        }
        return new(false,false,false,null,null);
    }
}
