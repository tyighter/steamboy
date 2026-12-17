param(
    [Parameter(Mandatory)][string]$AvatarRuntime,
    [Parameter(Mandatory)][string]$GamesRoot,
    [string]$GameDirectory,
    [switch]$Check,
    [switch]$Force,
    [switch]$Install,
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
if ($Install -and $Remove) { throw 'Choose either installation or removal.' }
$game = Join-Path $GamesRoot 'Super Smash Bros. Ultimate [2018]/OpenSmash'
if ($GameDirectory) { $game = $GameDirectory }
$builder = Join-Path $PSScriptRoot 'Baseline/update.py'
$profilesName = 'horizon-avatar-profiles.json'
$resolvedRuntime = (Resolve-Path -LiteralPath $AvatarRuntime).Path
$log = Join-Path $resolvedRuntime 'avatar-mod-update.log'

function Write-UpdateLog([string]$Message) {
    $line = "[$([DateTimeOffset]::Now.ToString('o'))] $Message"
    $mutex = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarMods.Log')
    try {
        try { $null = $mutex.WaitOne() } catch [Threading.AbandonedMutexException] { }
        try { Add-Content -LiteralPath $log -Value $line -Encoding utf8 }
        finally { $mutex.ReleaseMutex() }
    } finally { $mutex.Dispose() }
    Write-Host $line
}

$update = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarMods.smash')
try {
    try { $null = $update.WaitOne() } catch [Threading.AbandonedMutexException] { }
    try {
        $python = Get-Command py.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $pythonArgs = @('-3.11')
        if (!$python) {
            $python = Get-Command python.exe -CommandType Application | Select-Object -First 1
            $pythonArgs = @()
        }
        $pythonVersion = & $python.Source @pythonArgs -c 'import sys; print(sys.version_info.major,sys.version_info.minor)'
        if ($LASTEXITCODE -ne 0 -or $pythonVersion -ne '3 11') { throw 'The Smash avatar builder needs Python 3.11.' }

        $argsForBuilder = @($game, '--state', (Join-Path $resolvedRuntime 'avatar-mod-smash.sha256'))
        if ($Force) { $argsForBuilder += '--force' }
        if ($Install) { $argsForBuilder += '--install' }
        if ($Remove) { $argsForBuilder += '--remove' }
        if ($Check) {
            & $python.Source @pythonArgs -u $builder @argsForBuilder --check
            exit $LASTEXITCODE
        }
        $waiting = $false
        do {
            if ($waiting -or (Get-Process -Name ssbu -ErrorAction SilentlyContinue)) {
                Write-UpdateLog 'Waiting for Super Smash Bros. Ultimate to close.'
                while (Get-Process -Name ssbu -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 5 }
            }
            if ($Remove) {
                & $python.Source @pythonArgs -u $builder @argsForBuilder
                $result = $LASTEXITCODE
                $waiting = $result -eq 3
                if (!$waiting -and $result -ne 0) { throw "The Smash avatar removal exited with code $result." }
                continue
            }
            $snapshot = Join-Path ([IO.Path]::GetTempPath()) ('steamboy-smash-avatar-' + [Guid]::NewGuid().ToString('N'))
            $null = [IO.Directory]::CreateDirectory($snapshot)
            try {
                $exports = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarExports')
                try {
                    try { $null = $exports.WaitOne() } catch [Threading.AbandonedMutexException] { }
                    try {
                        $index = Join-Path $resolvedRuntime $profilesName
                        Copy-Item -LiteralPath $index -Destination $snapshot
                        $profiles = Get-Content -LiteralPath (Join-Path $snapshot $profilesName) -Raw | ConvertFrom-Json
                        foreach ($profile in $profiles.Slots) {
                            $id = [Guid]::Parse($profile.Id).ToString('N')
                            $source = $resolvedRuntime
                            $destination = $snapshot
                            if (!$profile.Legacy) {
                                $relative = "horizon-avatars/$id"
                                $source = Join-Path $source $relative
                                $destination = Join-Path $destination $relative
                            }
                            $model = Join-Path $source 'horizon-avatar.glb'
                            if (!(Test-Path -LiteralPath $model -PathType Leaf)) { continue }
                            $null = [IO.Directory]::CreateDirectory($destination)
                            Copy-Item -LiteralPath $model -Destination $destination
                            $manifest = Join-Path $source 'horizon-avatar.json'
                            if (Test-Path -LiteralPath $manifest -PathType Leaf) {
                                $avatar = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
                                $profile = @{ Name = $avatar.Name; Portrait = $avatar.Portrait }
                                if (!$avatar.Portrait) { $profile.Png = $avatar.Png }
                                $profile | ConvertTo-Json -Compress |
                                    Set-Content -LiteralPath (Join-Path $destination 'horizon-avatar.json') -Encoding utf8
                            }
                        }
                    } finally { $exports.ReleaseMutex() }
                } finally { $exports.Dispose() }
                Write-UpdateLog 'Updating Super Smash Bros. Ultimate avatar heads and headgear.'
                $onError = $ErrorActionPreference
                $oldPythonPath = $env:PYTHONPATH
                try {
                    $ErrorActionPreference = 'Continue'
                    if (!$GameDirectory) { $env:PYTHONPATH = Join-Path $GamesRoot '.staging/steamboy/deps' }
                    & $python.Source @pythonArgs -u $builder @argsForBuilder --runtime $snapshot 2>&1 |
                        ForEach-Object { Write-UpdateLog ([string]$_) }
                    $result = $LASTEXITCODE
                } finally {
                    $env:PYTHONPATH = $oldPythonPath
                    $ErrorActionPreference = $onError
                }
                $waiting = $result -eq 3
                if (!$waiting -and $result -ne 0) { throw "The Smash avatar updater exited with code $result." }
            } finally {
                $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
                $snapshot = [IO.Path]::GetFullPath($snapshot)
                if ([IO.Path]::GetDirectoryName($snapshot) -eq $temp -and
                    [IO.Path]::GetFileName($snapshot) -match '^steamboy-smash-avatar-[0-9a-f]{32}$') {
                    Remove-Item -LiteralPath $snapshot -Recurse -Force
                }
            }
        } while ($waiting)
    } finally { $update.ReleaseMutex() }
    exit 0
} catch {
    Write-UpdateLog "Update failed for Super Smash Bros. Ultimate. $($_.Exception.Message)"
    exit 1
} finally { $update.Dispose() }
