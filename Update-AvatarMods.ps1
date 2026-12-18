param(
    [string]$GlbPath,
    [string]$GameDirectory,
    [switch]$Install,
    [string]$GamesRoot = 'D:/Games/recomps',
    [switch]$Check,
    [switch]$Force,
    [switch]$TotkOnly,
    [switch]$Sm64Only,
    [ValidateSet('totk','diamond','sm64','smash','sprites','firered')][string]$OnlyGame,
    [string]$AvatarRuntime,
    [switch]$InstallSmash,
    [switch]$RemoveSmash
)

$ErrorActionPreference = 'Stop'
if ($InstallSmash -or $RemoveSmash) {
    if ($OnlyGame -and $OnlyGame -ne 'smash') { throw 'Select Smash when installing or removing its avatar mod.' }
    $OnlyGame = 'smash'
}
$deps = $null
$runtimePython = $null
. (Join-Path $PSScriptRoot 'tools/AvatarMods/AvatarPython.ps1')
$env:PYTHONDONTWRITEBYTECODE = '1'
if ($OnlyGame -in 'sprites','firered') {
    if (!$GlbPath -or !$AvatarRuntime) { throw 'Select a saved model and avatar runtime.' }
    if ($OnlyGame -eq 'firered' -and !$GameDirectory) { throw 'Select the FullDex folder.' }
    $deps = Join-Path $AvatarRuntime 'avatar-tools/v1/sprites'
    $runtimePython = Resolve-SteamBoyAvatarPython $AvatarRuntime
    $python = $runtimePython.Exe
    $args311 = $runtimePython.Arguments
    $lock = New-Object System.Threading.Mutex($false, 'Local\SteamBoy.AvatarMods.firered')
    $held = $false
    try {
        try { $held = $lock.WaitOne(120000) } catch [Threading.AbandonedMutexException] { $held = $true }
        if (!$held) { throw 'Timed out waiting for the avatar sprite exporter.' }
        $packages = $null
        if ($runtimePython.Managed) {
            $deps = Get-SteamBoyAvatarPackageDirectory $AvatarRuntime
            if (Test-Path -LiteralPath (Join-Path $deps 'complete') -PathType Leaf) { $packages = $deps }
        } else {
            foreach ($key in 'sprites','sm64','diamond','totk','smash') {
                $candidate = Join-Path $AvatarRuntime "avatar-tools/v1/$key"
                if (Test-Path -LiteralPath (Join-Path $candidate 'complete') -PathType Leaf) {
                    $packages = $candidate
                    break
                }
            }
        }
        if (!$Check -and ($Install -or (!$packages -and $runtimePython.Managed))) {
            Write-Output 'Preparing avatar tools.'
            $setup = @((Join-Path $PSScriptRoot 'tools/AvatarMods/prepare.py'), 'sprites', $AvatarRuntime, $deps, '--install')
            if ($runtimePython.Managed) { $setup += '--bundled' }
            & $python @args311 @setup
            if ($LASTEXITCODE) { throw 'Could not prepare the sprite exporter.' }
            $packages = $deps
        }
        if ($packages) { $env:PYTHONPATH = $packages }
        $arguments = @('-u', (Join-Path $PSScriptRoot 'tools/AvatarMods/GBA/export.py'), $GlbPath, $AvatarRuntime)
        if ($OnlyGame -eq 'firered') { $arguments += @('--fulldex', $GameDirectory) }
        if ($Force) { $arguments += '--force' }
        if ($Check) {
            & $python @args311 -c "import numpy,PIL"
        } else {
            & $python @args311 @arguments
        }
        if ($LASTEXITCODE) { throw 'Avatar sprite export failed. See the SteamBoy log for details.' }
    } finally {
        if ($held) { $lock.ReleaseMutex() }
        $lock.Dispose()
    }
    exit 0
}
if ($GameDirectory) {
    if (!$OnlyGame -or !$AvatarRuntime) { throw 'Select a game and avatar runtime.' }
    $GameDirectory = (Resolve-Path -LiteralPath $GameDirectory).Path
    if (!$Check) { $runtimePython = Resolve-SteamBoyAvatarPython $AvatarRuntime }
    $managed = $runtimePython -and $runtimePython.Managed
    $deps = if ($managed) { Get-SteamBoyAvatarPackageDirectory $AvatarRuntime }
        else { Join-Path $AvatarRuntime "avatar-tools/v1/$OnlyGame" }
    # An existing local installation may already have the pre-portable Python kits.
    if (!$managed -and !$Install -and !$Check -and !(Test-Path -LiteralPath (Join-Path $deps 'complete'))) {
        $legacyRoot = if ($OnlyGame -eq 'smash') { Split-Path -Parent (Split-Path -Parent $GameDirectory) } else { Split-Path -Parent $GameDirectory }
        $oldTotk = Join-Path $legacyRoot 'The Legend of Zelda - Tears of the Kingdom [2023]/tools/steamboy-mods/deps'
        $oldDiamond = Join-Path $legacyRoot "Pok$([char]0xE9)mon Diamond (Luminescent Platinum) [2006]/udpre/steamboy/deps"
        $legacy = switch ($OnlyGame) {
            'diamond' { $oldDiamond }
            'sm64' { $oldTotk }
            'totk' { $oldTotk; $oldDiamond }
            'smash' { Join-Path $legacyRoot '.staging/steamboy/deps' }
        }
        if ($legacy -and !($legacy | Where-Object { !(Test-Path -LiteralPath (Join-Path $_ 'numpy')) })) {
            $env:STEAMBOY_EXISTING_PACKAGES = '1'
            $env:PYTHONPATH = $legacy -join ';'
        }
    }
    if (!$Check) {
        $arguments = @($runtimePython.Arguments)
        $arguments += @('-u', (Join-Path $PSScriptRoot 'tools/AvatarMods/prepare.py'), $OnlyGame, $GameDirectory, $deps)
        if ($Install -or $managed) { $arguments += '--install' }
        if ($managed) { $arguments += '--bundled' }
        Write-Output 'Preparing avatar tools.'
        & $runtimePython.Exe @arguments
        if ($LASTEXITCODE) { throw 'Avatar tools setup failed. Check the SteamBoy log for the missing package or game file.' }
        if (!$managed -and $env:STEAMBOY_EXISTING_PACKAGES) { $deps = $env:PYTHONPATH } else { $env:PYTHONPATH = $deps }
    }
}
if ($OnlyGame -eq 'smash') {
    if (!$AvatarRuntime) { $AvatarRuntime = Join-Path $PSScriptRoot 'library-data/runtime' }
    & (Join-Path $PSScriptRoot 'tools/AvatarMods/Smash/Update-Baseline.ps1') -AvatarRuntime $AvatarRuntime `
        -GamesRoot $GamesRoot -GameDirectory $GameDirectory -Check:$Check -Force:$Force -Install:($InstallSmash -or $Install) -Remove:$RemoveSmash
    exit $LASTEXITCODE
}
if (!$GlbPath) {
    $runtime = Join-Path $PSScriptRoot 'library-data/runtime'
    $indexPath = Join-Path $runtime 'horizon-avatar-profiles.json'
    if (Test-Path -LiteralPath $indexPath) {
        $profiles = Get-Content -LiteralPath $indexPath -Raw | ConvertFrom-Json
        $main = @($profiles.Slots | Where-Object Id -eq $profiles.Main)
        $id = [Guid]::Empty
        if ($main.Count -ne 1 -or ![Guid]::TryParse($main[0].Id, [ref]$id) -or $id -eq [Guid]::Empty) {
            throw 'The Main Avatar profile could not be resolved.'
        }
        if (!$main[0].Legacy) { $runtime = Join-Path $runtime ('horizon-avatars/' + $id.ToString('N')) }
    }
    $GlbPath = Join-Path $runtime 'horizon-avatar.glb'
}
$GlbPath = (Resolve-Path -LiteralPath $GlbPath).Path
$runtime = Split-Path -Parent $GlbPath
$log = Join-Path $runtime 'avatar-mod-update.log'
if (!$runtimePython) { $runtimePython = Resolve-SteamBoyAvatarPython $AvatarRuntime }
$python = $runtimePython.Exe
$pythonArgs = $runtimePython.Arguments
$version = & $python @pythonArgs -c 'import sys; print(sys.version_info.major,sys.version_info.minor)'
if ($LASTEXITCODE -ne 0 -or $version -ne '3 11') { throw 'Avatar mod builders need Python 3.11.' }

$totk = Join-Path $GamesRoot 'The Legend of Zelda - Tears of the Kingdom [2023]'
if ($GameDirectory -and $OnlyGame -eq 'totk') {
    $totk = $GameDirectory
    $totkKit = Join-Path $totk 'tools/steamboy-avatar-v1'
} else { $totkKit = Join-Path $totk 'tools/steamboy-mods' }
$pokemon = "Pok$([char]0xE9)mon"
$diamond = Join-Path $GamesRoot "$pokemon Diamond (Luminescent Platinum) [2006]"
if ($GameDirectory -and $OnlyGame -eq 'diamond') { $diamond = $GameDirectory }
$diamondKit = Join-Path $diamond 'udpre/steamboy'
$sm64 = Join-Path $GamesRoot 'Super Mario 64 [1996]'
if ($GameDirectory -and $OnlyGame -eq 'sm64') { $sm64 = $GameDirectory }
$sm64Archive = Join-Path $sm64 'sm64.o2r'
$sm64Mod = Join-Path $sm64 'mods/SteamBoy Avatar.o2r'
$targets = @(
    [pscustomobject]@{
        Key = 'totk'; Name = 'Tears of the Kingdom (Link, Transmog and Link Total)'; Processes = @('totk')
        Script = Join-Path $PSScriptRoot 'tools/AvatarMods/TotK/update.py'; PythonPath = $null
        Outputs = @((Join-Path $totk 'game/mods/Steamboy Link/RomFS'), (Join-Path $totk 'game/mods/Steamboy Transmog/RomFS'),
            (Join-Path $totk 'game/mods/Steamboy Link Total/RomFS'))
    },
    [pscustomobject]@{
        Key = 'diamond'; Name = "$pokemon Diamond (Stock Proportions and Dechibified)"; Processes = @('Dpr')
        Script = Join-Path $PSScriptRoot 'tools/AvatarMods/Diamond/build.py'; PythonPath = Join-Path $diamondKit 'deps'
        Outputs = @((Join-Path $diamond 'mods/Steamboy - Stock Proportions'), (Join-Path $diamond 'mods/Steamboy - Dechibified'))
    }
)
if ($Sm64Only -or (Test-Path -LiteralPath $sm64Archive -PathType Leaf)) {
    $targets += [pscustomobject]@{
        Key = 'sm64'; Name = 'Super Mario 64 (Ghostship)'; Processes = @('Ghostship')
        Script = Join-Path $PSScriptRoot 'tools/AvatarMods/SM64/build.py'
        PythonPath = Join-Path $totkKit 'deps'; Outputs = @($sm64Mod)
    }
}
if (!(Test-Path -LiteralPath (Join-Path $diamond 'mods/Dechibified/files/StreamingAssets/AssetAssistant/Characters/persons'))) {
    $targets[1].Outputs = @($targets[1].Outputs[0])
}
if ($deps) { foreach ($target in $targets) { $target.PythonPath = $deps } }
if ($TotkOnly) { $targets = @($targets | Where-Object Key -eq 'totk') }
if ($Sm64Only) { $targets = @($targets | Where-Object Key -eq 'sm64') }
if ($OnlyGame) { $targets = @($targets | Where-Object Key -eq $OnlyGame) }
$outfitSlots = @('totk_starter', 'totk_climb', 'totk_cold', 'totk_mid', 'totk_hot', 'totk_wet')

function Write-UpdateLog([string]$Message) {
    $line = "[$([DateTimeOffset]::Now.ToString('o'))] $Message"
    $logMutex = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarMods.Log')
    try {
        try { $null = $logMutex.WaitOne() } catch [Threading.AbandonedMutexException] { }
        try { Add-Content -LiteralPath $log -Value $line -Encoding utf8 }
        finally { $logMutex.ReleaseMutex() }
    } finally { $logMutex.Dispose() }
    Write-Host $line
}

function Update-Mods($target) {
    $mutex = [Threading.Mutex]::new($false, "Local\SteamBoy.AvatarMods.$($target.Key)")
    try {
        try { $null = $mutex.WaitOne() } catch [Threading.AbandonedMutexException] { }
        try {
            if (Get-Process -Name $target.Processes -ErrorAction SilentlyContinue) { return $false }
            $state = Join-Path $runtime "avatar-mod-$($target.Key).sha256"
            $snapshot = Join-Path $runtime ("avatar-mod-input-$([Guid]::NewGuid().ToString('N')).glb")
            $outfitSnapshot = "$snapshot.outfits"
            $previousPythonPath = $env:PYTHONPATH
            try {
                $exports = [Threading.Mutex]::new($false, 'Local\SteamBoy.AvatarExports')
                try {
                    try { $null = $exports.WaitOne() } catch [Threading.AbandonedMutexException] { }
                    try {
                        [IO.File]::Copy($GlbPath, $snapshot)
                        if ($target.Key -eq 'totk') {
                            $null = [IO.Directory]::CreateDirectory($outfitSnapshot)
                            foreach ($slot in $outfitSlots) {
                                $file = Join-Path $runtime "$slot.glb"
                                if ([IO.File]::Exists($file)) {
                                    [IO.File]::Copy($file, (Join-Path $outfitSnapshot "$slot.glb"))
                                }
                            }
                        }
                    } finally { $exports.ReleaseMutex() }
                } finally { $exports.Dispose() }
                $hash = (Get-FileHash -LiteralPath $snapshot).Hash
                $inputs = @($snapshot)
                if ($target.Key -eq 'totk') {
                    $inputs += @('--kit', $totkKit, '--outfit-dir', $outfitSnapshot)
                    $builders = Split-Path -Parent $target.Script
                    foreach ($dll in 'converter.dll','BfresLibrary.dll') {
                        $hash += "|$((Get-FileHash -LiteralPath (Join-Path $totkKit "converter/$dll")).Hash)"
                    }
                    foreach ($builder in @('update.py', 'clothing_display.py', 'fetch_thumbs.py', 'transmog.py', 'build_avatar.py', 'outfits.py', 'face_presets.py')) {
                        $builderHash = (Get-FileHash -LiteralPath (Join-Path $builders $builder)).Hash
                        $hash += "|${builder}:$builderHash"
                    }
                    foreach ($slot in $outfitSlots) {
                        $outfit = Join-Path $outfitSnapshot "$slot.glb"
                        if (Test-Path -LiteralPath $outfit -PathType Leaf) {
                            $outfitHash = (Get-FileHash -LiteralPath $outfit).Hash
                            $hash += "|${slot}:$outfitHash"
                        }
                    }
                } elseif ($target.Key -eq 'sm64') {
                    $inputs += @($sm64Archive, $sm64Mod)
                    $skin = Join-Path (Split-Path -Parent $target.Script) 'skin.c'
                    $hash += "|$((Get-FileHash -LiteralPath $target.Script).Hash)|$((Get-FileHash -LiteralPath $skin).Hash)|$((Get-FileHash -LiteralPath $sm64Archive).Hash)"
                } elseif ($target.Key -eq 'diamond') {
                    $inputs += @('--game', $diamond)
                    $hash += "|$((Get-FileHash -LiteralPath $target.Script).Hash)|udpre-convert"
                }
                $outputType = if ($target.Key -eq 'sm64') { 'Leaf' } else { 'Container' }
                $missing = @($target.Outputs | Where-Object { !(Test-Path -LiteralPath $_ -PathType $outputType) })
                if (!$Force -and $missing.Count -eq 0 -and (Test-Path -LiteralPath $state) -and
                    (Get-Content -LiteralPath $state -Raw).Trim() -eq $hash) {
                    Write-UpdateLog "$($target.Name) already uses this avatar."
                    return $true
                }
                Write-UpdateLog "Updating $($target.Name)."
                if ($target.PythonPath) { $env:PYTHONPATH = $target.PythonPath }
                $onError = $ErrorActionPreference
                try {
                    $ErrorActionPreference = 'Continue'
                    & $python @pythonArgs -u $target.Script @inputs 2>&1 |
                        ForEach-Object { Write-UpdateLog ([string]$_) }
                    $result = $LASTEXITCODE
                } finally { $ErrorActionPreference = $onError }
                if ($result -ne 0) {
                    if (Get-Process -Name $target.Processes -ErrorAction SilentlyContinue) { return $false }
                    throw "The updater exited with code $result."
                }
                if ($target.Key -eq 'diamond') {
                    $converter = Join-Path $diamond 'uDPRE.exe'
                    $configFile = Join-Path $diamond 'udpre/state/config.json'
                    $config = Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
                    if (@($config.mods) -match '^steamboy_(stock|dechib)$') {
                        if (Get-Process -Name $target.Processes -ErrorAction SilentlyContinue) { return $false }
                        Write-UpdateLog 'Applying avatar mods in uDPRE.'
                        Push-Location -LiteralPath $diamond
                        try {
                            $onError = $ErrorActionPreference
                            $ErrorActionPreference = 'Continue'
                            & $converter convert $config.dump --mods ($config.mods -join ',') 2>&1 |
                                ForEach-Object { Write-UpdateLog ([string]$_) }
                            $result = $LASTEXITCODE
                        } finally {
                            $ErrorActionPreference = $onError
                            Pop-Location
                        }
                        if ($result -ne 0) { throw "uDPRE conversion exited with code $result." }
                    }
                }
                Set-Content -LiteralPath $state -Value $hash -Encoding ascii
                Write-UpdateLog "Updated $($target.Name)."
                return $true
            } finally {
                $env:PYTHONPATH = $previousPythonPath
                [IO.File]::Delete($snapshot)
                if ([IO.Directory]::Exists($outfitSnapshot)) {
                    foreach ($slot in $outfitSlots) { [IO.File]::Delete((Join-Path $outfitSnapshot "$slot.glb")) }
                    [IO.Directory]::Delete($outfitSnapshot)
                }
            }
        } finally { $mutex.ReleaseMutex() }
    } finally { $mutex.Dispose() }
}

$pending = @()
$failures = 0
foreach ($target in $targets) {
    if ($target.Key -eq 'totk' -and !$Check -and !(Test-Path -LiteralPath (Join-Path $totkKit 'donor') -PathType Container)) {
        Write-UpdateLog "Missing game assets for $($target.Name) at $totkKit."
        $failures++
    } elseif ($target.Key -eq 'sm64' -and !(Test-Path -LiteralPath $sm64Archive -PathType Leaf)) {
        Write-UpdateLog "Missing game archive for $($target.Name) at $sm64Archive."
        $failures++
    } elseif (!(Test-Path -LiteralPath $target.Script -PathType Leaf)) {
        Write-UpdateLog "Missing updater for $($target.Name) at $($target.Script)."
        $failures++
    } elseif ($Check) {
        Write-UpdateLog "Found updater for $($target.Name)."
    } else { $pending += $target }
}

$waiting = @{}
while ($pending.Count) {
    $retry = @()
    foreach ($target in $pending) {
        try {
            if (!(Update-Mods $target)) {
                if (!$waiting[$target.Key]) { Write-UpdateLog "Waiting for $($target.Name) to close." }
                $waiting[$target.Key] = $true
                $retry += $target
            }
        } catch {
            Write-UpdateLog "Update failed for $($target.Name). $($_.Exception.Message)"
            $failures++
        }
    }
    $pending = $retry
    if ($pending.Count) { Start-Sleep -Seconds 10 }
}
if ($failures) { exit 1 }
