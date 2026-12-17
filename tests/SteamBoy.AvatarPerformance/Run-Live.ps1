# Run on an interactive Windows desktop with SteamBoy closed, Wallpaper Engine installed,
# and a working 360sona connection. No profile saves or mod jobs go to the live runtime.
param([ValidateRange(1,100)][int]$Cycles = 6)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$source = Join-Path $project 'library-data/runtime'
$installed = Join-Path $project 'dist/SteamBoy.dll'
if (Get-Process -Name SteamBoy -ErrorAction SilentlyContinue) { throw 'Close SteamBoy before starting the live test.' }
$base = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$id = 'SteamBoy-AvatarTest-' + [guid]::NewGuid().ToString('N')
$work = Join-Path $base $id
$bin = Join-Path $work 'bin'
$data = Join-Path $work 'runtime'
$oldCycles = $env:STEAMBOY_STRESS_CYCLES
New-Item -ItemType Directory -Path $work | Out-Null
try {
    New-Item -ItemType Directory -Path $data | Out-Null
    $config = Get-Content (Join-Path $source 'launcher.json') -Raw | ConvertFrom-Json
    $config | Add-Member NoteProperty ShortcutFolder $null -Force
    foreach ($name in 'ThemePath','SteamArtworkCache','SpineLibrary','SteamPath','Wallpaper') {
        if ($config.$name -and ![IO.Path]::IsPathRooted($config.$name)) {
            $config.$name = [IO.Path]::GetFullPath((Join-Path $source $config.$name))
        }
    }
    $config | ConvertTo-Json -Depth 50 | Set-Content (Join-Path $data 'launcher.json') -Encoding UTF8
    Get-ChildItem $source -File -Filter '*.json' |
        Where-Object Name -NotMatch '^(launcher|shortcut.*|network-locations)\.json$' |
        Copy-Item -Destination $data
    foreach ($name in 'horizon-avatars','collection-covers','console-names','media','matched-spines',
            'steam-cache','store-media','wallpaper-options','image-cache','steam-artwork','launchbox-catalog.zip') {
        $item = Join-Path $source $name
        if (Test-Path -LiteralPath $item) { Copy-Item -LiteralPath $item -Destination $data -Recurse }
    }
    Get-ChildItem $source -File -Filter '*.glb' |
        Where-Object Name -Match '^(horizon-avatar|totk_.*)\.glb$' | Copy-Item -Destination $data
    'true' | Set-Content (Join-Path $data 'horizon-avatar-export.json') -Encoding UTF8
    New-Item -ItemType File (Join-Path $data '.stress-copy') | Out-Null
    dotnet build $PSScriptRoot -c Release -o $bin -p:NuGetAudit=false --nologo
    if ($LASTEXITCODE) { throw 'Live test build failed.' }
    Copy-Item -LiteralPath $installed -Destination $bin -Force
    $env:STEAMBOY_STRESS_CYCLES = [string]$Cycles
    & (Join-Path $bin 'SteamBoy.AvatarPerformance.exe') --config (Join-Path $data 'launcher.json')
    if ($LASTEXITCODE) {
        Get-Content (Join-Path $data 'launcher.log') -Tail 20 -ErrorAction SilentlyContinue
        throw 'Live test did not complete.'
    }
} finally {
    $env:STEAMBOY_STRESS_CYCLES = $oldCycles
    $actual = (Resolve-Path -LiteralPath $work).Path
    if ($actual -eq [IO.Path]::GetFullPath((Join-Path $base $id)) -and
        !((Get-Item -LiteralPath $actual -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
