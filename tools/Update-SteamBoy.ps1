param([string]$Source,[Parameter(Mandatory=$true)][string]$Destination,[switch]$RecoverOnly,[int]$WaitForPid=0,[string]$RestartConfig,[switch]$InApp)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition -eq 'Desktop'){$env:PSModulePath=[IO.Path]::Combine([Environment]::GetFolderPath('System'),'WindowsPowerShell','v1.0','Modules')}
$Destination=[IO.Path]::GetFullPath($Destination).TrimEnd('\')
$store=[IO.Path]::Combine($Destination,'recovery')
$env:PSModuleAnalysisCachePath=[IO.Path]::Combine($store,'powershell-analysis.cache')
$pending=Join-Path $Destination 'SteamBoy.update.json'
function SafePath([string]$base,[string]$relative){$base=[IO.Path]::GetFullPath($base).TrimEnd('\');$path=[IO.Path]::GetFullPath((Join-Path $base $relative));if([IO.Path]::IsPathRooted($relative) -or !$path.StartsWith($base+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Update path leaves its expected directory'};return $path}
function RemoveGenerated([string]$path){$resolved=[IO.Path]::GetFullPath($path);if(!$resolved.StartsWith($store+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid generated directory'};if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse -Force}}
function SaveMarker($state){$temp=$pending+'.pending';$state|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $temp -Encoding UTF8;Move-Item -LiteralPath $temp -Destination $pending -Force}
function RecoverPending {
 if(!(Test-Path -LiteralPath $pending)){return}
 $state=Get-Content -LiteralPath $pending -Raw|ConvertFrom-Json
 $backup=SafePath $store $state.Backup
 foreach($entry in $state.Files){if($entry.Existed){$saved=SafePath $backup $entry.Name;if(!(Test-Path -LiteralPath $saved) -or (Get-FileHash -LiteralPath $saved).Hash -ne $entry.Before){throw 'Interrupted-update backup failed verification'}}}
 foreach($entry in $state.Files){$target=SafePath $Destination $entry.Name
 if($entry.Existed){$saved=SafePath $backup $entry.Name;$temp=$target+'.recover';[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null;Copy-Item -LiteralPath $saved -Destination $temp -Force;if(Test-Path -LiteralPath $target){Move-Item -LiteralPath $target -Destination ($target+'.interrupted') -Force};Move-Item -LiteralPath $temp -Destination $target}
 elseif($entry.Started -and (Test-Path -LiteralPath $target)){Remove-Item -LiteralPath $target -Force}}
 foreach($entry in $state.Files){if($entry.Existed -and (Get-FileHash -LiteralPath (SafePath $Destination $entry.Name)).Hash -ne $entry.Before){throw 'Interrupted update did not restore cleanly'}}
 Remove-Item -LiteralPath $pending -Force
 RemoveGenerated $backup
 Write-Output 'Recovered interrupted update.'
}
$downloadStage = $null
$launcherLock = $null
$claimed = $false
if ($InApp) {
    $downloadStage = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Source))
    if ([IO.Path]::GetDirectoryName($downloadStage) -ne $store -or
        [IO.Path]::GetFileName($downloadStage) -notmatch '^download-[0-9a-f]{32}$' -or
        [IO.Path]::GetFileName($Source) -ne 'payload') { throw 'Invalid update staging path' }
}

try {
if($WaitForPid -gt 0){Wait-Process -Id $WaitForPid -Timeout 30 -ErrorAction SilentlyContinue;if(Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue){throw 'Launcher is still running'}}
if ($InApp) {
    $launcherLock = [Threading.Mutex]::new($false, 'Local\SteamBoy.Main', [ref]$claimed)
    if (!$claimed) { throw 'SteamBoy is still running' }
}
RecoverPending
if(!$RecoverOnly){
 if(!$Source){throw 'Source is required for an update'}
 $Source=(Resolve-Path -LiteralPath $Source).Path.TrimEnd('\')
 if($Source -eq $Destination){throw 'Source and destination must differ'}
 foreach($name in @('SteamBoy.exe','SteamBoy.dll','SteamBoy.deps.json','SteamBoy.runtimeconfig.json')){if(!(Test-Path -LiteralPath (Join-Path $Source $name))){throw "Missing release file: $name"}}
 [IO.Directory]::CreateDirectory($store)|Out-Null
 $files=@(Get-ChildItem -LiteralPath $Source -File -Recurse|ForEach-Object{$relative=$_.FullName.Substring($Source.Length+1);[pscustomobject]@{Name=$relative;Hash=(Get-FileHash -LiteralPath $_.FullName).Hash}})
 $backupName='transaction-'+[Guid]::NewGuid().ToString('N');$backup=SafePath $store $backupName;[IO.Directory]::CreateDirectory($backup)|Out-Null
 $entries=@($files|ForEach-Object{$target=SafePath $Destination $_.Name;$exists=Test-Path -LiteralPath $target;if($exists){$saved=SafePath $backup $_.Name;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved))|Out-Null;Copy-Item -LiteralPath $target -Destination $saved};[pscustomobject]@{Name=$_.Name;Hash=$_.Hash;Existed=$exists;Before=$(if($exists){(Get-FileHash -LiteralPath $target).Hash}else{''});Started=$false}})
 # Preserve the complete currently installed launcher, including native runtime dependencies.
 $snapshotStage=SafePath $store ('previous-stage-'+[Guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($snapshotStage)|Out-Null
 $snapshotFiles=@{};$oldPayload=@(Get-ChildItem -LiteralPath $Destination -File|Where-Object{$_.Name -eq 'SteamBoy.exe' -or $_.Extension -eq '.dll' -or $_.Name -in @('SteamBoy.deps.json','SteamBoy.runtimeconfig.json','SteamBoy.Update.ps1')})
 $native=Join-Path $Destination 'runtimes';if(Test-Path -LiteralPath $native){$oldPayload+=@(Get-ChildItem -LiteralPath $native -File -Recurse)}
 foreach($file in $oldPayload){$relative=$file.FullName.Substring($Destination.Length+1);$copy=SafePath $snapshotStage $relative;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy))|Out-Null;Copy-Item -LiteralPath $file.FullName -Destination $copy;$snapshotFiles[$relative]=(Get-FileHash -LiteralPath $copy).Hash}
 @{Version=$(if(Test-Path -LiteralPath (Join-Path $Destination 'SteamBoy.dll')){(Get-Item -LiteralPath (Join-Path $Destination 'SteamBoy.dll')).VersionInfo.FileVersion}else{'unknown'});Files=$snapshotFiles}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $snapshotStage 'manifest.json') -Encoding UTF8
 $prior=SafePath $store 'previous';$retired=SafePath $store 'retired-update';if(Test-Path -LiteralPath $prior){RemoveGenerated $retired;Move-Item -LiteralPath $prior -Destination $retired};Move-Item -LiteralPath $snapshotStage -Destination $prior
 $working=SafePath $store 'working';RemoveGenerated $working;Copy-Item -LiteralPath $prior -Destination $working -Recurse
 $loaded=SafePath $store ('retired-loaded-'+[Guid]::NewGuid().ToString('N'));
 $state=[pscustomobject]@{Backup=$backupName;Files=$entries};SaveMarker $state
 try{foreach($entry in $entries){$target=SafePath $Destination $entry.Name;$sourceFile=SafePath $Source $entry.Name;if($entry.Existed -and $entry.Before -eq $entry.Hash){continue}
 $entry.Started=$true;SaveMarker $state
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
 $temp=$target+'.pending';Copy-Item -LiteralPath $sourceFile -Destination $temp -Force
 if((Get-FileHash -LiteralPath $temp).Hash -ne $entry.Hash){throw 'Staged update hash mismatch'}
 if(Test-Path -LiteralPath $target){$moved=SafePath $loaded $entry.Name;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($moved))|Out-Null;Move-Item -LiteralPath $target -Destination $moved}
 Move-Item -LiteralPath $temp -Destination $target
 }
 foreach($entry in $entries){if((Get-FileHash -LiteralPath (SafePath $Destination $entry.Name)).Hash -ne $entry.Hash){throw 'Installed release hash mismatch'}}
 Remove-Item -LiteralPath $pending -Force
 RemoveGenerated $backup;RemoveGenerated $retired;try{RemoveGenerated $loaded}catch{Write-Output 'Previous loaded files will be cleaned up after the launcher exits.'}
 Write-Output 'Updated and verified the complete portable build.'
 }catch{RecoverPending;throw}
}
} catch {
    if (!$InApp) { throw }
    $message = "SteamBoy could not install the update.`r`n$($_.Exception.Message)"
    if (!$claimed -or (Test-Path -LiteralPath $pending)) { $RestartConfig = $null }
} finally {
    if ($downloadStage) { try { RemoveGenerated $downloadStage } catch { Write-Warning $_.Exception.Message } }
    if ($launcherLock) { $launcherLock.Dispose() }
}
if($RestartConfig){Start-Process -FilePath (Join-Path $Destination 'SteamBoy.exe') -ArgumentList ('--config '+[char]34+$RestartConfig+[char]34) -WindowStyle Hidden}
if ($message) {
    Add-Type -AssemblyName System.Windows.Forms
    [void][Windows.Forms.MessageBox]::Show($message, 'SteamBoy update')
    exit 1
}
