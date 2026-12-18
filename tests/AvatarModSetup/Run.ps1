param([Parameter(Mandatory)][string]$PackageRoot)

# Run against a freshly extracted SteamBoy Windows package; no game files needed.
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PackageRoot 'tools/AvatarMods'
. (Join-Path $tools 'AvatarPython.ps1')
$run = Join-Path ([IO.Path]::GetTempPath()) ('steamboy-avatar-test-' + [Guid]::NewGuid().ToString('N'))
$oldPath = $env:PATH
$oldPythonPath = $env:PYTHONPATH
$oldPythonHome = $env:PYTHONHOME
$oldNoUserSite = $env:PYTHONNOUSERSITE
try {
    [IO.Directory]::CreateDirectory($run) | Out-Null
    # The package must work even without py.exe, python.exe, or pip.exe on PATH.
    $env:PATH = [Environment]::SystemDirectory
    $env:PYTHONHOME = Join-Path $run 'missing-python'
    $env:PYTHONPATH = Join-Path $run 'missing-packages'
    if (Get-Command py.exe,python.exe,pip.exe -CommandType Application -ErrorAction SilentlyContinue) {
        throw 'System Python must be hidden during the offline setup test.'
    }
    $python = Resolve-SteamBoyAvatarPython $run
    if (!$python.Managed) { throw 'The package did not provide its bundled runtime.' }
    $deps = Get-SteamBoyAvatarPackageDirectory $run
    $prepare = Join-Path $tools 'prepare.py'
    & $python.Exe -I -B $prepare sprites $run $deps --install --bundled
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $deps 'complete') -PathType Leaf)) {
        throw 'Offline avatar package setup failed.'
    }
    $second = Resolve-SteamBoyAvatarPython $run
    if ($second.Exe -ne $python.Exe) { throw 'The second launch did not reuse the runtime.' }
    if ($env:PYTHONPATH -ne $deps) { throw 'The builder did not select the bundled packages.' }
    $check = @'
import sys, site
from pathlib import Path
import numpy, PIL._imaging, UnityPy, ssbh_data_py, zstandard, texture2ddecoder, oead, astc_encoder
assert not site.ENABLE_USER_SITE
assert Path(sys.prefix).resolve().is_relative_to(Path(sys.argv[1]).resolve())
for module in (numpy, PIL._imaging, UnityPy, ssbh_data_py, zstandard, texture2ddecoder, oead, astc_encoder):
    assert Path(module.__file__).resolve().is_relative_to(Path(sys.argv[2]).resolve()), module.__file__
'@
    & $second.Exe -B -c $check $run $deps
    if ($LASTEXITCODE -ne 0) { throw 'Bundled avatar packages could not be loaded.' }
    & $python.Exe -I -B $prepare sprites $run $deps --bundled
    if ($LASTEXITCODE -ne 0) { throw 'Cached avatar packages were not reused.' }
    Write-Output 'Bundled avatar tools passed clean setup and cache reuse checks.'
} finally {
    $env:PATH = $oldPath
    $env:PYTHONPATH = $oldPythonPath
    $env:PYTHONHOME = $oldPythonHome
    $env:PYTHONNOUSERSITE = $oldNoUserSite
    if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
}
