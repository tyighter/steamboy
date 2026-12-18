param(
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$OverlayTree,
    [Parameter(Mandatory)][string]$Plugin
)

$ErrorActionPreference = 'Stop'
$Game = (Get-Item -LiteralPath $Game).FullName
$OverlayTree = (Get-Item -LiteralPath $OverlayTree).FullName
$Plugin = (Get-Item -LiteralPath $Plugin).FullName
$name = 'SteamBoy Mii Heads'
$expectedGameHash = 'CB80443F48DED42631FA036AE4DA572661121EB2F2C345858E842B0510E5CDBB'
if (Get-Process -Name ssbu,OpenSmash -ErrorAction SilentlyContinue) {
    throw 'Close OpenSmash before installing the avatar heads.'
}
if ((Get-FileHash -LiteralPath (Join-Path $Game 'build/ssbu.exe')).Hash -ne $expectedGameHash) {
    throw 'This avatar-head build requires the tested December 15 OpenSmash executable.'
}

$config = Join-Path $Game 'dump/modules/romfs.cfg'
$stateFile = Join-Path $Game 'mods/mods.json'
$mod = Join-Path $Game "mods/$name"
$assets = Join-Path $Game 'dump/steamboy-heads'
if (Test-Path -LiteralPath $assets) {
    throw 'An avatar-head overlay is already installed.'
}
$state = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json -AsHashtable
if ($state.mods.Keys | Where-Object { $_ -ne $name -and $state.mods[$_].enabled }) {
    throw 'An enabled file mod would conflict with this overlay.'
}
$vanilla = Get-Content -LiteralPath $config
$layers = Join-Path $OverlayTree 'dump/modules/romfs_mods.layers'
$overlay = Join-Path $OverlayTree 'dump/mods/overlay.bin'
$pluginConfigFiles = 'plugins.txt','plugins_first.txt','plugins_all.txt','patches.txt'
$skyline = Join-Path $Game 'dump/skyline'
$testSkyline = Join-Path $OverlayTree 'dump/skyline'
$stageConfig = Get-Content -LiteralPath (Join-Path $OverlayTree 'dump/modules/romfs.cfg')
if ($vanilla.Count -ne 4 -or $stageConfig.Count -ne 5 -or
    $vanilla[0] -ne 'layered' -or $stageConfig[0] -ne 'layered' -or
    $stageConfig[2] -ne $vanilla[2] -or $stageConfig[3] -ne $vanilla[3] -or
    !(Test-Path -LiteralPath $layers -PathType Leaf) -or !(Test-Path -LiteralPath $overlay -PathType Leaf)) {
    throw 'The prepared overlay targets a different game data layout.'
}

$backup = Join-Path $Game ('recovery/steamboy-heads-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
[IO.Directory]::CreateDirectory($backup) | Out-Null
Copy-Item -LiteralPath $config -Destination (Join-Path $backup 'romfs.cfg')
Copy-Item -LiteralPath $stateFile -Destination (Join-Path $backup 'mods.json')
$skylineBackup = Join-Path $backup 'skyline'
[IO.Directory]::CreateDirectory($skylineBackup) | Out-Null
foreach ($file in $pluginConfigFiles) {
    Copy-Item -LiteralPath (Join-Path $skyline $file) -Destination $skylineBackup
}
$installedConfig = Join-Path $assets 'romfs.cfg'
$savedMod = Join-Path $backup 'previous-mod'
$newModCreated = $false
try {
    [IO.Directory]::CreateDirectory($assets) | Out-Null
    Copy-Item -LiteralPath $layers,$overlay -Destination $assets
    @(
        '081ac041622f42659c4bd239a04ae057 bear'
        '685fd9d4833c46d1af63e036d1b830c6 cat'
    ) | Set-Content -LiteralPath (Join-Path $assets 'heads.txt') -Encoding ascii
    @(
        'layered'
        (Join-Path $assets 'romfs_mods.layers')
        $vanilla[2]
        $vanilla[3]
        (Join-Path $assets 'overlay.bin')
    ) | Set-Content -LiteralPath $installedConfig -Encoding utf8NoBOM

    if (Test-Path -LiteralPath $mod) {
        $resolvedMod = (Get-Item -LiteralPath $mod).FullName
        $modRoot = (Get-Item -LiteralPath (Join-Path $Game 'mods')).FullName + '\'
        if (!$resolvedMod.StartsWith($modRoot,[StringComparison]::OrdinalIgnoreCase)) {
            throw 'The old mod is outside the OpenSmash mods folder.'
        }
        Move-Item -LiteralPath $resolvedMod -Destination $savedMod
    }
    $native = Join-Path $mod 'native'
    [IO.Directory]::CreateDirectory($native) | Out-Null
    $newModCreated = $true
    $installedPlugin = Join-Path $native 'AvatarHeads.dll'
    Copy-Item -LiteralPath $Plugin -Destination $installedPlugin
    foreach ($file in @($layers,$overlay,$Plugin)) {
        $installed = if ($file -eq $Plugin) { $installedPlugin } else { Join-Path $assets (Split-Path $file -Leaf) }
        if ((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $installed).Hash) {
            throw 'An installed avatar-head file failed verification.'
        }
    }
    $state.mods[$name] = @{enabled = $true}
    if ($name -notin $state.order) { $state.order = @($state.order) + $name }
    $state | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath ($stateFile + '.steamboy-pending') -Encoding utf8NoBOM
    Copy-Item -LiteralPath $installedConfig -Destination ($config + '.steamboy-pending')
    [IO.File]::Replace($stateFile + '.steamboy-pending', $stateFile, (Join-Path $backup 'mods.atomic.json'))
    [IO.File]::Replace($config + '.steamboy-pending', $config, (Join-Path $backup 'romfs.atomic.cfg'))
    foreach ($file in $pluginConfigFiles) {
        Copy-Item -LiteralPath (Join-Path $testSkyline $file) -Destination $skyline -Force
    }
    if ((Get-FileHash -LiteralPath $config).Hash -ne (Get-FileHash -LiteralPath $installedConfig).Hash) {
        throw 'The active overlay configuration failed verification.'
    }
} catch {
    Copy-Item -LiteralPath (Join-Path $backup 'romfs.cfg') -Destination $config -Force
    Copy-Item -LiteralPath (Join-Path $backup 'mods.json') -Destination $stateFile -Force
    foreach ($file in $pluginConfigFiles) {
        Copy-Item -LiteralPath (Join-Path $skylineBackup $file) -Destination $skyline -Force
    }
    if ($newModCreated) { Move-Item -LiteralPath $mod -Destination (Join-Path $backup 'failed-mod') }
    if (Test-Path -LiteralPath $savedMod) { Move-Item -LiteralPath $savedMod -Destination $mod }
    throw
}
'Installed and verified SteamBoy Mii Heads.'
Write-Output $backup
