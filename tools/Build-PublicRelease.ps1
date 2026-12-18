param(
    [string]$OutputDirectory,
    [string]$PackageSource
)

$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $project '.build/public-release' }
$output = [IO.Path]::GetFullPath($OutputDirectory)
$app = Join-Path $project 'src/FakeSteam/FakeSteam.csproj'
$version = ([xml](Get-Content -LiteralPath $app -Raw)).Project.PropertyGroup.Version
$archive = Join-Path $output "SteamBoy-$version-win-x64.zip"
$stage = Join-Path $output ("publish-" + [Guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $archive) { throw "A release ZIP already exists at $archive" }

$restore = @('restore', $app, '-r', 'win-x64')
if ($PackageSource) { $restore += @('--source', $PackageSource, '-p:NuGetAudit=false') }
& dotnet @restore
if ($LASTEXITCODE -ne 0) { throw 'Public build restore failed.' }
& dotnet publish $app -c Release -r win-x64 --self-contained false --no-restore -p:DebugType=None -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'Public build publish failed.' }

Copy-Item -LiteralPath (Join-Path $project 'docs/playtest.md') -Destination (Join-Path $stage 'START-HERE.md')
$licenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Path $licenses -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $project 'LICENSE') -Destination (Join-Path $licenses 'SteamBoy-LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $project 'assets/ScreenRecorderLib-LICENSE.txt') -Destination $licenses
Copy-Item -LiteralPath (Join-Path $project 'assets/Adventure/OpenRPG/ReadMe.txt') -Destination (Join-Path $licenses 'OpenRPG-ReadMe.txt')
Copy-Item -LiteralPath (Join-Path $project 'assets/Adventure/OpenRPG/CREDITS.txt') -Destination (Join-Path $licenses 'OpenRPG-Credits.txt')

$downloaderName = 'yt-dlp-2026.10.26.exe'
$downloader = Join-Path $project "library-data/runtime/tools/$downloaderName"
$downloaderHash = 'F5389D3698ECDE4EF06F4E6B1CE0294FE9AC1396228C8990B8D3416D6D177A7D'
$runtimeTools = Join-Path $stage 'library-data/runtime/tools'
New-Item -ItemType Directory -Path $runtimeTools | Out-Null
if (!(Test-Path -LiteralPath $downloader)) {
    $downloader = Join-Path $output $downloaderName
    if (!(Test-Path -LiteralPath $downloader)) {
        Invoke-WebRequest "https://github.com/yt-dlp/yt-dlp/releases/download/2026.10.26/yt-dlp.exe" -OutFile "$downloader.pending"
        Move-Item -LiteralPath "$downloader.pending" -Destination $downloader
    }
}
if ((Get-FileHash -LiteralPath $downloader -Algorithm SHA256).Hash -ne $downloaderHash) {
    throw 'Bundled yt-dlp failed its checksum.'
}
Copy-Item -LiteralPath $downloader -Destination $runtimeTools
@"
yt-dlp $downloaderName is an unmodified upstream Windows release.
Release and corresponding source: https://github.com/yt-dlp/yt-dlp/releases/tag/2026.10.26
License notices: https://github.com/yt-dlp/yt-dlp/blob/2026.10.26/THIRD_PARTY_LICENSES.txt
"@ | Set-Content -LiteralPath (Join-Path $licenses 'yt-dlp-source-and-licenses.txt')

$nativeSymbols = Join-Path $stage 'libSkiaSharp.pdb'
if (Test-Path -LiteralPath $nativeSymbols -PathType Leaf) { Remove-Item -LiteralPath $nativeSymbols }
& (Join-Path $PSScriptRoot 'Publish-AvatarMods.ps1') -Destination $stage -PackageSource $PackageSource
$modFiles = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AvatarMods/package.txt'))
. (Join-Path $PSScriptRoot 'AvatarMods/AvatarPython.ps1')
$modFiles += "tools/AvatarMods/$script:AvatarPythonAsset"
$modFiles += @(Get-ChildItem -LiteralPath (Join-Path $stage 'tools/AvatarMods/wheels') -File -Filter '*.whl' |
    ForEach-Object { "tools/AvatarMods/wheels/$($_.Name)" })
@"
SteamBoy includes the unmodified CPython 3.11 Windows x64 runtime from Astral's
python-build-standalone project. The runtime archive contains its license notices.
Upstream artifact: $script:AvatarPythonUrl
Source and build recipes: https://github.com/astral-sh/python-build-standalone
SHA-256: $script:AvatarPythonSha256
"@ | Set-Content -LiteralPath (Join-Path $licenses 'avatar-python-source-and-licenses.txt')
$allowlist = '^(SteamBoy\.(exe|dll|deps\.json|runtimeconfig\.json|Update\.ps1)|Microsoft\.Web\.WebView2\.(Core|WinForms|Wpf)\.(dll|xml)|ScreenRecorderLib\.(dll|xml|pdb)|(lib)?SkiaSharp\.dll|Microsoft\.Windows\.SDK\.NET\.dll|WinRT\.Runtime\.dll|WebView2Loader\.dll|startup\.wav|library-data\\runtime\\tools\\yt-dlp-2026\.10\.26\.exe|START-HERE\.md|licenses\\[^\\]+\.txt|assets\\(Collection Covers|consoles_wf|no steam logos|Workbench)\\[^\\]+\.png|assets\\(overlays|Adventure)\\.+\.png|assets\\Cartridges\\([^\\]+\.png|layout\.json)|runtimes\\win-x64\\native\\WebView2Loader\.dll)$'
foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File) {
    $relative = $file.FullName.Substring($stage.Length + 1)
    if ($relative -notmatch $allowlist -and $relative.Replace('\','/') -notin $modFiles) { throw "Unexpected public package file: $relative" }
}

$cartridgeDirectory = Join-Path $stage 'assets/Cartridges'
$layout = Get-Content -LiteralPath (Join-Path $cartridgeDirectory 'layout.json') -Raw | ConvertFrom-Json
foreach ($template in $layout.PSObject.Properties) {
    $file = $template.Value.File
    if (!$file -or [IO.Path]::GetFileName($file) -ne $file -or
        !(Test-Path -LiteralPath (Join-Path $cartridgeDirectory $file) -PathType Leaf)) {
        throw "Missing or invalid disc/cartridge file for $($template.Name): $file"
    }
}

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive
Write-Output $archive
