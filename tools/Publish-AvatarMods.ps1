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
