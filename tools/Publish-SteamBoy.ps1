$ErrorActionPreference='Stop'
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location -LiteralPath $project
try{
 & (Join-Path $PSScriptRoot 'Verify-Visuals.ps1')
 dotnet restore src/FakeSteam/FakeSteam.csproj -r win-x64 --source .build/nuget-packages -p:NuGetAudit=false --ignore-failed-sources
 if($LASTEXITCODE -ne 0){throw 'Release restore failed'}
 dotnet publish src/FakeSteam/FakeSteam.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:DebugType=None -p:NuGetAudit=false --no-restore -o .build/portable-release --nologo
 if($LASTEXITCODE -ne 0){throw 'Release publish failed'}
 & (Join-Path $PSScriptRoot 'Publish-AvatarMods.ps1') -Destination "$project/.build/portable-release" -PackageSource $env:NUGET_PACKAGES
 & (Join-Path $PSScriptRoot 'Update-SteamBoy.ps1') -Source .build/portable-release -Destination dist
}finally{Pop-Location}
