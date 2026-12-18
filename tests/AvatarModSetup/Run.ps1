param([Parameter(Mandatory)][string]$PackageRoot)

# Run against a freshly extracted SteamBoy Windows package; no game files needed.
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PackageRoot 'tools/AvatarMods'
. (Join-Path $tools 'AvatarPython.ps1')
$run = Join-Path ([IO.Path]::GetTempPath()) ('steamboy-avatar-test-' + [Guid]::NewGuid().ToString('N'))
$oldPath = $env:PATH
$oldPythonPath = $env:PYTHONPATH
try {
    [IO.Directory]::CreateDirectory($run) | Out-Null
    # The package must work even without py.exe, python.exe, or pip.exe on PATH.
    $env:PATH = [Environment]::SystemDirectory
    $python = Resolve-SteamBoyAvatarPython $run
    if (!$python.Managed) { throw 'The package did not provide its bundled runtime.' }
    $deps = Get-SteamBoyAvatarPackageDirectory $run
    $prepare = Join-Path $tools 'prepare.py'
    & $python.Exe -I -B $prepare sprites $run $deps --install --bundled
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $deps 'complete') -PathType Leaf)) {
        throw 'Offline avatar package setup failed.'
    }
    $env:PYTHONPATH = $deps
    & $python.Exe -s -B -c 'import numpy, PIL._imaging, UnityPy, ssbh_data_py, zstandard, texture2ddecoder, oead, astc_encoder'
    if ($LASTEXITCODE -ne 0) { throw 'Bundled avatar packages could not be loaded.' }
    $second = Resolve-SteamBoyAvatarPython $run
    if ($second.Exe -ne $python.Exe) { throw 'The second launch did not reuse the runtime.' }
    & $python.Exe -I -B $prepare sprites $run $deps --bundled
    if ($LASTEXITCODE -ne 0) { throw 'Cached avatar packages were not reused.' }
    Write-Output 'Bundled avatar tools passed clean setup and cache reuse checks.'
} finally {
    $env:PATH = $oldPath
    $env:PYTHONPATH = $oldPythonPath
    if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
}
