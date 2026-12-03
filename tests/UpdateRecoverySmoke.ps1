$ErrorActionPreference='Stop'
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$root=Join-Path $project ('.build/update-smoke-'+[Guid]::NewGuid().ToString('N'))
$source=Join-Path $root 'source';$target=Join-Path $root "target's files"
[IO.Directory]::CreateDirectory($source)|Out-Null;[IO.Directory]::CreateDirectory($target)|Out-Null
function Assert($value,$message){if(!$value){throw $message};Write-Output ('PASS '+$message)}
foreach($name in @('SteamBoy.exe','SteamBoy.dll','SteamBoy.deps.json','SteamBoy.runtimeconfig.json')){[IO.File]::WriteAllText((Join-Path $source $name),'release-b-'+$name);[IO.File]::WriteAllText((Join-Path $target $name),'release-a-'+$name)}
$helper=Join-Path $project 'tools/Update-SteamBoy.ps1'
& $helper -Source $source -Destination $target
foreach($file in Get-ChildItem -LiteralPath $source -File){Assert ((Get-FileHash -LiteralPath $file.FullName).Hash -eq (Get-FileHash -LiteralPath (Join-Path $target $file.Name)).Hash) ('Installed '+$file.Name+' matches the release')}
Assert ([IO.File]::ReadAllText((Join-Path $target 'recovery/previous/SteamBoy.dll')) -eq 'release-a-SteamBoy.dll') 'Update preserves the matching previous DLL'
Assert (!(Test-Path -LiteralPath (Join-Path $target 'SteamBoy.update.json'))) 'Successful update clears its transaction marker'
$backup=Join-Path $target 'recovery/transaction-test';[IO.Directory]::CreateDirectory($backup)|Out-Null
[IO.File]::WriteAllText((Join-Path $backup 'SteamBoy.dll'),'original-dll');$before=(Get-FileHash -LiteralPath (Join-Path $backup 'SteamBoy.dll')).Hash
[IO.File]::WriteAllText((Join-Path $target 'SteamBoy.dll'),'incomplete-update');[IO.File]::WriteAllText((Join-Path $target 'new.dll'),'new-file')
$marker=Join-Path $target 'SteamBoy.update.json'
@{Backup='transaction-test';Files=@(@{Name='SteamBoy.dll';Existed=$true;Before=$before;Started=$true},@{Name='new.dll';Existed=$false;Started=$true})}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $marker -Encoding UTF8
& $helper -Destination $target -RecoverOnly
Assert ([IO.File]::ReadAllText((Join-Path $target 'SteamBoy.dll')) -eq 'original-dll') 'Interrupted update restores the original DLL'
Assert (!(Test-Path -LiteralPath (Join-Path $target 'new.dll'))) 'Interrupted update removes newly introduced payload files'
[IO.Directory]::CreateDirectory($backup)|Out-Null;[IO.File]::WriteAllText((Join-Path $backup 'SteamBoy.dll'),'corrupt-backup')
@{Backup='transaction-test';Files=@(@{Name='SteamBoy.dll';Existed=$true;Before=$before;Started=$true})}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $marker -Encoding UTF8
$refused=$false;try{& $helper -Destination $target -RecoverOnly}catch{$refused=$true}
Assert $refused 'Corrupt recovery data is rejected before restoring anything'
Assert ([IO.File]::ReadAllText((Join-Path $target 'SteamBoy.dll')) -eq 'original-dll') 'Rejected recovery leaves the installed build intact'

$appTarget = Join-Path $root 'in-app install'
$stage = Join-Path $appTarget ('recovery/download-' + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $stage 'payload'
[IO.Directory]::CreateDirectory($payload) | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $payload
$userData = Join-Path $appTarget 'library-data/runtime'
[IO.Directory]::CreateDirectory($userData) | Out-Null
[IO.File]::WriteAllText((Join-Path $userData 'launcher.json'), 'existing settings')
& $helper -Source $payload -Destination $appTarget -InApp
Assert (!(Test-Path -LiteralPath $stage)) 'In-app update clears its download staging directory'
Assert ([IO.File]::ReadAllText((Join-Path $userData 'launcher.json')) -eq 'existing settings') 'In-app update preserves settings'
Assert ([IO.File]::ReadAllText((Join-Path $appTarget 'SteamBoy.dll')) -eq 'release-b-SteamBoy.dll') 'In-app update installs the payload'
