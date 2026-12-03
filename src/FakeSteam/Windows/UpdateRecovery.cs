using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace FakeSteam.Windows;
internal static class UpdateRecovery
{
    private sealed record Snapshot(string Version,Dictionary<string,string> Files);
    private static string Root(string executable)=>Path.GetDirectoryName(Path.GetFullPath(executable))!;
    private static string Store(string executable,string name)=>Path.Combine(Root(executable),"recovery",name);
    internal static string Previous(string executable){var snapshot=Path.Combine(Store(executable,"previous"),"SteamBoy.exe");return File.Exists(snapshot)?snapshot:Path.Combine(Root(executable),"SteamBoy.previous");}
    internal static string? VersionOf(string file){try{if(!File.Exists(file))return null;var dll=Path.Combine(Path.GetDirectoryName(file)!,"SteamBoy.dll");return FileVersionInfo.GetVersionInfo(File.Exists(dll)?dll:file).FileVersion;}catch(Exception ex)when(ex is IOException or ArgumentException){return null;}}
    private static string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file));}
    private static string Resolve(string root,string relative){var path=Path.GetFullPath(Path.Combine(root,relative));if(Path.IsPathRooted(relative)||!path.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid recovery file path.");return path;}
    private static IEnumerable<string> Payload(string executable){var root=Root(executable);foreach(var file in Directory.EnumerateFiles(root)){var name=Path.GetFileName(file);if(name.Equals("SteamBoy.exe",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||name is "SteamBoy.deps.json" or "SteamBoy.runtimeconfig.json" or "SteamBoy.Update.ps1")yield return name;}
        var native=Path.Combine(root,"runtimes");if(Directory.Exists(native))foreach(var file in Directory.EnumerateFiles(native,"*",SearchOption.AllDirectories))yield return Path.GetRelativePath(root,file);}
    private static Snapshot? Read(string directory){var file=Path.Combine(directory,"manifest.json");return File.Exists(file)?JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file)):null;}
    internal static bool VerifySnapshot(string directory){try{var snapshot=Read(directory);return snapshot is not null&&snapshot.Files.ContainsKey("SteamBoy.exe")&&snapshot.Files.All(p=>File.Exists(Resolve(directory,p.Key))&&Hash(Resolve(directory,p.Key))==p.Value);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){return false;}}
    internal static void MarkWorking(string executable){
        executable=Path.GetFullPath(executable);if(!Path.GetFileName(executable).Equals("SteamBoy.exe",StringComparison.OrdinalIgnoreCase))return;
        var root=Root(executable);var files=Payload(executable).ToDictionary(p=>p,p=>Hash(Resolve(root,p)),StringComparer.OrdinalIgnoreCase);
        if(files.ContainsKey("SteamBoy.dll")&&new[]{"SteamBoy.deps.json","SteamBoy.runtimeconfig.json"}.Any(p=>!files.ContainsKey(p)))throw new IOException("Launcher runtime files are incomplete.");
        var working=Store(executable,"working");var old=Read(working);
        if(old is not null&&old.Files.Count==files.Count&&files.All(p=>old.Files.GetValueOrDefault(p.Key)==p.Value)&&VerifySnapshot(working))return;
        var stage=Store(executable,"stage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        foreach(var pair in files){var target=Resolve(stage,pair.Key);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Resolve(root,pair.Key),target);}
        File.WriteAllText(Path.Combine(stage,"manifest.json"),JsonSerializer.Serialize(new Snapshot(VersionOf(executable)??"unknown",files)));
        if(!VerifySnapshot(stage))throw new IOException("Recovery snapshot failed verification.");
        var prior=Store(executable,"previous");
        if(VerifySnapshot(working)){var retired=Store(executable,"retired-"+Guid.NewGuid().ToString("N"));if(Directory.Exists(prior))Directory.Move(prior,retired);Directory.Move(working,prior);File.Copy(Path.Combine(prior,"SteamBoy.exe"),Path.Combine(root,"SteamBoy.previous"),true);}
        else if(Directory.Exists(working))Directory.Move(working,Store(executable,"invalid-"+Guid.NewGuid().ToString("N")));
        Directory.Move(stage,working);
        var store=Path.GetDirectoryName(working)!;
        foreach(var retired in Directory.EnumerateDirectories(store,"retired-*")){var resolved=Path.GetFullPath(retired);if(resolved.StartsWith(store+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))try{Directory.Delete(resolved,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        File.Copy(executable,Path.Combine(root,"SteamBoy.working"),true);
    }
    internal static string RollbackScript(string executable,int pid,string config){
        executable=Path.GetFullPath(executable);var previous=Previous(executable);var snapshot=Path.GetDirectoryName(previous)!;
        if(File.Exists(Path.Combine(snapshot,"manifest.json"))&&!VerifySnapshot(snapshot))throw new IOException("The recovery build failed verification.");
        if(File.Exists(Path.Combine(Root(executable),"SteamBoy.dll"))&&!File.Exists(Path.Combine(snapshot,"manifest.json")))throw new IOException("No complete portable recovery build is available yet.");
        string Q(string value)=>"'"+value.Replace("'","''")+"'";
        var script="""
$ErrorActionPreference='Stop'
$env:PSModuleAnalysisCachePath=[IO.Path]::Combine(ROOT_VALUE,'recovery','powershell-analysis.cache')
if($PSVersionTable.PSEdition -eq 'Desktop'){$env:PSModulePath=[IO.Path]::Combine([Environment]::GetFolderPath('System'),'WindowsPowerShell','v1.0','Modules')}
Wait-Process -Id PID_VALUE -Timeout 30 -ErrorAction SilentlyContinue
if(Get-Process -Id PID_VALUE -ErrorAction SilentlyContinue){exit 1}
$src=SOURCE_VALUE
$dst=TARGET_VALUE
$root=[IO.Path]::GetDirectoryName($dst)
$snapshot=[IO.Path]::GetDirectoryName($src)
$manifest=Join-Path $snapshot 'manifest.json'
$files=@{'SteamBoy.exe'=(Get-FileHash -LiteralPath $src).Hash}
if(Test-Path -LiteralPath $manifest){$files=@{};(Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json).Files.psobject.Properties|ForEach-Object{$files[$_.Name]=$_.Value}}
function SafePath($base,$relative){$path=[IO.Path]::GetFullPath((Join-Path $base $relative));if([IO.Path]::IsPathRooted($relative) -or !$path.StartsWith($base+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid recovery path'};return $path}
foreach($name in $files.Keys){$file=SafePath $snapshot $name;if((Get-FileHash -LiteralPath $file).Hash -ne $files[$name]){throw 'Recovery hash verification failed'}}
$failed=Join-Path $root ('recovery\failed-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($failed)|Out-Null
$changed=New-Object System.Collections.Generic.List[string]
try{foreach($name in $files.Keys){$source=SafePath $snapshot $name;$target=SafePath $root $name;$backup=SafePath $failed $name;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($backup))|Out-Null
Copy-Item -LiteralPath $source -Destination ($target+'.rollback') -Force
if((Get-FileHash -LiteralPath ($target+'.rollback')).Hash -ne $files[$name]){throw 'Rollback copy did not verify'}
if(Test-Path -LiteralPath $target){Move-Item -LiteralPath $target -Destination $backup}
$changed.Add($name)
Move-Item -LiteralPath ($target+'.rollback') -Destination $target
};foreach($name in $files.Keys){if((Get-FileHash -LiteralPath (SafePath $root $name)).Hash -ne $files[$name]){throw 'Restored build did not verify'}}}
catch{foreach($name in $changed){$target=SafePath $root $name;$backup=SafePath $failed $name;if(Test-Path -LiteralPath $backup){if(Test-Path -LiteralPath $target){Move-Item -LiteralPath $target -Destination ($target+'.rollback-failed') -Force};Move-Item -LiteralPath $backup -Destination $target}};throw}
if(Test-Path -LiteralPath (Join-Path $failed 'SteamBoy.exe')){Copy-Item -LiteralPath (Join-Path $failed 'SteamBoy.exe') -Destination ($dst+'.failed') -Force}
""".Replace("ROOT_VALUE",Q(Root(executable))).Replace("PID_VALUE",pid.ToString()).Replace("SOURCE_VALUE",Q(previous)).Replace("TARGET_VALUE",Q(executable));
        return script+"; Start-Process -FilePath "+Q(executable)+" -ArgumentList ('--config '+[char]34+"+Q(config)+"+[char]34) -WindowStyle Hidden";
    }
    internal static bool RecoverInterrupted(string executable,string config){
        var root=Root(executable);if(!File.Exists(Path.Combine(root,"SteamBoy.update.json")))return false;
        var helper=Path.Combine(root,"SteamBoy.Update.ps1");if(!File.Exists(helper))throw new IOException("An interrupted update needs tools/Update-SteamBoy.ps1 -RecoverOnly.");
        var info=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        foreach(var arg in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-WindowStyle","Hidden","-File",helper,"-Destination",root,"-RecoverOnly","-WaitForPid",Environment.ProcessId.ToString(),"-RestartConfig",config})info.ArgumentList.Add(arg);
        Process.Start(info)?.Dispose();return true;
    }
    internal static void StartRollback(string executable,string config){if(VersionOf(Previous(executable)) is null)throw new IOException("No previous build is available.");var script=RollbackScript(executable,Environment.ProcessId,config);var info=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};foreach(var arg in new[]{"-NoProfile","-NonInteractive","-WindowStyle","Hidden","-EncodedCommand",Convert.ToBase64String(Encoding.Unicode.GetBytes(script))})info.ArgumentList.Add(arg);Process.Start(info)?.Dispose();}
}
