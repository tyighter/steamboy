# Keep this release asset and digest together when updating the private runtime.
$script:AvatarPythonAsset = 'cpython-3.11.18+20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz'
$script:AvatarPythonSha256 = '6D08094757F2F7A0DC7BD6F64BDBD4CAB2210C4BA203344CD496B1D506C0379E'
$script:AvatarPythonUrl = 'https://github.com/astral-sh/python-build-standalone/releases/download/20261215/' + [Uri]::EscapeDataString($script:AvatarPythonAsset)
$script:AvatarPythonBundle = Join-Path $PSScriptRoot $script:AvatarPythonAsset

function Resolve-SteamBoyAvatarPython([string]$RuntimeRoot, [string]$Bundle = $script:AvatarPythonBundle) {
    if ($RuntimeRoot -and (Test-Path -LiteralPath $Bundle -PathType Leaf)) {
        $root = Join-Path $RuntimeRoot 'avatar-tools/python'
        $install = Join-Path $root $script:AvatarPythonSha256.Substring(0, 16)
        $exe = Join-Path $install 'python/python.exe'
        $mutex = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarPython')
        $held = $false
        try {
            try { $held = $mutex.WaitOne(120000) } catch [Threading.AbandonedMutexException] { $held = $true }
            if (!$held) { throw 'Timed out waiting for the SteamBoy avatar runtime.' }
            if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
                if ((Get-FileHash -LiteralPath $Bundle -Algorithm SHA256).Hash -ne $script:AvatarPythonSha256) {
                    throw 'The bundled avatar runtime did not pass its checksum. Extract a fresh SteamBoy release.'
                }
                Write-Host 'Preparing avatar tools.'
                # Keep the staging path as short as the installed path. Windows
                # loads native modules from deeper paths when Python starts.
                $stage = Join-Path $root ('tmp-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
                [IO.Directory]::CreateDirectory($stage) | Out-Null
                try {
                    $tar = Join-Path ([Environment]::SystemDirectory) 'tar.exe'
                    & $tar -xzf $Bundle -C $stage | Out-Host
                    if ($LASTEXITCODE -ne 0) { throw 'Could not unpack the bundled avatar runtime.' }
                    $stagedExe = Join-Path $stage 'python/python.exe'
                    if (!(Test-Path -LiteralPath $stagedExe -PathType Leaf)) { throw 'Avatar runtime is incomplete.' }
                    & $stagedExe -I -B -c 'import pip,ssl,sys; assert sys.version_info[:2] == (3,11) and sys.maxsize > 2**32'
                    if ($LASTEXITCODE -ne 0) { throw "Could not start the bundled avatar runtime (exit $LASTEXITCODE). Try a shorter installation path." }
                    if (Test-Path -LiteralPath $install) {
                        Remove-Item -LiteralPath $install -Recurse -Force
                    }
                    Move-Item -LiteralPath $stage -Destination $install
                } finally {
                    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
                }
            }
        } finally {
            if ($held) { $mutex.ReleaseMutex() }
            $mutex.Dispose()
        }
        # Do not inherit a system Python install or user site packages.
        Remove-Item Env:PYTHONHOME -ErrorAction SilentlyContinue
        # A nested builder (e.g. Smash) may resolve Python again after setup.
        $packages = Get-SteamBoyAvatarPackageDirectory $RuntimeRoot
        if (Test-Path -LiteralPath (Join-Path $packages 'complete') -PathType Leaf) {
            $env:PYTHONPATH = $packages
        } else {
            Remove-Item Env:PYTHONPATH -ErrorAction SilentlyContinue
        }
        $env:PYTHONNOUSERSITE = '1'
        return @{ Exe = $exe; Arguments = @(); Managed = $true }
    }

    # Keep existing source checkouts with their own Python working.
    $launcher = Get-Command py.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($launcher) { return @{ Exe = $launcher.Source; Arguments = @('-3.11'); Managed = $false } }
    $python = Get-Command python.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($python) { return @{ Exe = $python.Source; Arguments = @(); Managed = $false } }
    throw 'Avatar tools are unavailable. Extract the full SteamBoy Windows ZIP.'
}

function Get-SteamBoyAvatarPackageDirectory([string]$RuntimeRoot) {
    $lock = Join-Path (Split-Path -Parent $script:AvatarPythonBundle) 'requirements-win311.lock'
    $hash = (Get-FileHash -LiteralPath $lock -Algorithm SHA256).Hash.Substring(0, 16)
    # Native wheels load DLLs below this directory. Keep the path short even
    # when the portable installation lives under a deeply nested user folder.
    return (Join-Path $RuntimeRoot "avatar-tools/p$hash")
}
