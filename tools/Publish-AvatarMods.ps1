param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$PackageSource
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = [IO.Path]::GetFullPath($Destination)
$modRoot = Join-Path $PSScriptRoot 'AvatarMods'
$converter = Join-Path $destination 'tools/AvatarMods/TotK/runtime'
$restore = @()
if ($PackageSource) { $restore = @('--source', $PackageSource, '-p:NuGetAudit=false') }
foreach ($name in 'Converter', 'FaceAnimation') {
    & dotnet publish (Join-Path $modRoot "TotK/$name") -c Release -m:1 -p:DebugType=None -p:UseAppHost=false "-p:ConverterDirectory=$converter" -o $converter @restore
    if ($LASTEXITCODE) { throw "Could not publish $name." }
}
foreach ($file in Get-Content -LiteralPath (Join-Path $modRoot 'package.txt')) {
    if ($file.StartsWith('tools/AvatarMods/TotK/runtime/')) {
        if (!(Test-Path -LiteralPath (Join-Path $destination $file) -PathType Leaf)) { throw "Missing $file" }
        continue
    }
    $target = Join-Path $destination $file
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $project $file) -Destination $target -Force
}

# Ship a pinned, relocatable interpreter with the launcher; no Python install or
# elevation on the player's PC. Ship the pinned wheels for offline first use.
. (Join-Path $modRoot 'AvatarPython.ps1')
$cache = Join-Path $project '.build/avatar-python-cache'
[IO.Directory]::CreateDirectory($cache) | Out-Null
$cached = Join-Path $cache $script:AvatarPythonAsset
if (!(Test-Path -LiteralPath $cached -PathType Leaf)) {
    $pending = "$cached.$([Guid]::NewGuid().ToString('N')).pending"
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $script:AvatarPythonUrl -OutFile $pending
        if ((Get-FileHash -LiteralPath $pending -Algorithm SHA256).Hash -ne $script:AvatarPythonSha256) {
            throw 'Downloaded avatar runtime failed its checksum.'
        }
        if (!(Test-Path -LiteralPath $cached -PathType Leaf)) {
            try { Move-Item -LiteralPath $pending -Destination $cached -ErrorAction Stop }
            catch { if (!(Test-Path -LiteralPath $cached -PathType Leaf)) { throw } }
        }
    } finally {
        if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending -Force }
    }
}
if ((Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash -ne $script:AvatarPythonSha256) {
    throw 'Cached avatar runtime failed its checksum. Remove the cache file and try again.'
}
Copy-Item -LiteralPath $cached -Destination (Join-Path $destination "tools/AvatarMods/$script:AvatarPythonAsset") -Force

$wheelhouse = Join-Path $destination 'tools/AvatarMods/wheels'
$wheelStage = Join-Path $cache ('wheels-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($wheelStage) | Out-Null
try {
    $python = Resolve-SteamBoyAvatarPython $cache $cached
    $lock = Join-Path $modRoot 'requirements-win311.lock'
    # Reuse a complete wheel cache offline. Pip still checks compatibility,
    # dependencies and every lockfile hash before anything enters the package.
    $wheelCache = Join-Path $cache 'wheels'
    [IO.Directory]::CreateDirectory($wheelCache) | Out-Null
    $hashes = @{}
    foreach ($wheel in Get-ChildItem -LiteralPath $wheelCache -Filter '*.whl' -File) {
        $hashes[(Get-FileHash -LiteralPath $wheel.FullName -Algorithm SHA256).Hash] = $true
    }
    $missing = @(Get-Content -LiteralPath $lock | Where-Object {
        $_ -match '--hash=sha256:([0-9a-f]{64})' -and !$hashes.ContainsKey($Matches[1])
    })
    $source = @()
    if (!$missing.Count) { $source = @('--no-index', '--find-links', $wheelCache) }
    & $python.Exe -I -B -m pip --isolated download --disable-pip-version-check --only-binary=:all: --require-hashes @source --dest $wheelStage -r $lock
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the offline avatar packages.' }
    if ($missing.Count) {
        Get-ChildItem -LiteralPath $wheelStage -Filter '*.whl' -File |
            Copy-Item -Destination $wheelCache -Force
    }
    if (Test-Path -LiteralPath $wheelhouse) {
        Remove-Item -LiteralPath $wheelhouse -Recurse -Force
    }
    Move-Item -LiteralPath $wheelStage -Destination $wheelhouse
} finally {
    if (Test-Path -LiteralPath $wheelStage) { Remove-Item -LiteralPath $wheelStage -Recurse -Force }
}
