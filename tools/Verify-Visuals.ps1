param([switch]$AcceptBaselines)
$ErrorActionPreference='Stop'
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$env:DOTNET_CLI_HOME=Join-Path $project '.build'
$env:NUGET_PACKAGES=Join-Path $project '.build/nuget-packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $project '.build/nuget-http'
$env:PSModuleAnalysisCachePath=Join-Path $project '.build/powershell-analysis.cache'
Push-Location -LiteralPath $project
try{
 dotnet restore tests/SteamBoy.VisualRegression --source .build/nuget-packages -p:NuGetAudit=false --ignore-failed-sources
 if($LASTEXITCODE -ne 0){throw 'Visual test restore failed'}
 dotnet build tests/SteamBoy.VisualRegression --no-restore --nologo -p:NuGetAudit=false
 if($LASTEXITCODE -ne 0){throw 'Visual test build failed'}
 dotnet run --project tests/SteamBoy.VisualRegression --no-build --no-restore -- --self-test
 if($LASTEXITCODE -ne 0){throw 'Visual comparator self-test failed'}
 if($AcceptBaselines){dotnet run --project tests/SteamBoy.VisualRegression --no-build --no-restore -- --accept}
 else{dotnet run --project tests/SteamBoy.VisualRegression --no-build --no-restore}
 if($LASTEXITCODE -ne 0){throw 'Visual differences need review. See .build/visual-regression/report.html; accept intentional changes explicitly.'}
}finally{Pop-Location}
