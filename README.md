# SteamBoy

[Introducing SteamBoy](docs/introduction.md) · [Windows setup](docs/playtest.md) · [Build from source](docs/build.md)

A Windows fullscreen launcher for installed Steam games and existing non-Steam shortcuts. The home screen uses the existing 3D Game Boxes theme's monochrome treatment, Steam cover art, spine textures, reflections, and selected Waves wallpaper. Each case has mesh geometry and physical depth. The selected game opens a full-screen page with launch and media controls and any available metadata. Store functions stay in Steam, which the launcher can open from the footer.

## Open the launcher

Extract the Windows x64 playtest ZIP, open desktop Steam, and run `SteamBoy.exe`. SteamBoy requires the x64 .NET 10 Desktop Runtime. It reads your Steam account's games, collections, and cached artwork. First-run setup lets you configure an optional SteamGridDB API key and shortcut import folder. See the [playtest guide](docs/playtest.md).

**Settings → Console collections** lets you rename collections in SteamBoy and use the alternate console covers under `assets/no steam logos`. The alternate set falls back to the regular covers wherever an alternate is unavailable. Renaming preserves the collection's existing members and keeps future imports in the same collection.

## Build a GitHub playtest

Run `./tools/Build-PublicRelease.ps1` from PowerShell on Windows with the .NET 10 SDK. It builds a ZIP under `.build/public-release` from a clean publish directory and checks its contents. The **Build Windows playtest** GitHub Actions workflow runs the same build and produces a downloadable artifact. The Windows ZIP can be attached to a GitHub release for testers.

The package includes console collection covers, alternate covers, and overlay assets. The repository ignore rules exclude the local Steam library, preferences, SteamGridDB key, shortcuts, and personal game artwork. Review the project license and redistribution terms for bundled artwork before making a public release.

## Themes and project content

**Settings → Theme** offers **Standard** and **Adventure**. Press A/Enter to open the dropdown, choose with Up/Down, then A/Enter to apply or B/Escape to cancel. Existing Adventure Mode preferences are imported automatically; the selected theme is saved in `theme.json`.

Recents and collection games share box size, spacing, title/description placement, and a bottom-anchored baseline. Selected boxes grow upward from their floor.

The Standard theme uses a shared upper-left light, soft fill and rim lights, bevelled edges, material-specific highlights, contact shadows, case seams, and cartridge label lips. Cartridges use extruded meshes; discs use annular meshes with physical rims and open centre holes. Their existing insertion, placement, spin, artwork, and selection timing are retained. Ripple shading follows wave slopes under the same light, with highlights, troughs, and a grazing-angle reflection response. Artwork and selector outlines remain protected from refraction.

Collection artwork is loaded at native resolution and becomes an extruded 3D silhouette. Solid square images receive rounded corners; non-square images retain their proportions and corners. The artwork's edge colours continue around the sides without generated spine text. Pokémon uses a clean circular object and selector. Resident Evil retains the artwork's visible sections, with a single rounded octagon selector around the perimeter.

- `assets/SteamTheme`: imported CSS theme source, cartridge sources, original spine files, fonts and wallpapers; collection covers now live in `assets/Collection Covers`.

- `assets/Spines`: editable spines organized by platform and readable game title, including folders for games without available spine art.

- `assets/Adventure`, `assets/Cartridges`, `assets/Prompts`, and `assets/Effects`: native launcher artwork and effects.

- `assets/Steam/startup-movies`: the silent Big Picture startup-video override.

- `library-data/runtime`: preferences, LaunchBox catalog and metadata, match fixes, saved media, trailer downloads, screenshots, wallpaper imports, and helper tools.

- `library-data/steam-artwork`: custom Steam artwork, stock library art, and resolved project-local artwork copies.

- `library-data/steam-catalog`: Steam app metadata and shortcut definitions.

- `library-data/asset-manifest.json`: imported-file inventory with SHA-256 checksums. Browser profiles and disposable web caches are excluded from the import.

SteamBoy prefers artwork you've chosen in the launcher, followed by its saved artwork. Steam supplies artwork for slots without a local selection. **Settings → Library → Sync artwork to Steam** copies SteamBoy artwork to the active Steam account. `SteamArtworkCache` in the project configuration chooses the local artwork folder. `tools/collect_library_assets.py` imports existing local content while retaining newer project files.

## Creating or replacing a spine

Open `assets/Spines/<platform>/<game title>/`. Save a tall vertical image as **left.png** (JPG, JPEG, WEBP and BMP also work), then press **F5** in SteamBoy or restart it. The game is matched automatically. You do not need to edit Steam IDs or CSS. Existing artwork is preserved as `imported.*` or `reference.*`; your `left.png` takes priority. `spine-info.json` identifies the game and its current source.

Optional **right.png** and **top.png** replace those surfaces. A local **spine.json** can set advanced printing options, for example `{"depth":0.22,"rotation":0,"logo":false}`. Rotation is in degrees; `logo:true` fits the image instead of stretching it. The editable SVG in `assets/Spines/_templates/left.svg` can be exported as a PNG to start a new design. `index.json` maps the human-readable folders; `tools/organize_spines.py` rebuilds that index from the saved library and legacy spine report without overwriting custom left/right/top artwork.

Generated Pokémon sides apply only to members of the Pokémon Steam collection, never merely because a title contains that word. Pokémon collection rules take priority over every console's generated side rules, including Switch and Switch 2. A manually supplied `left.png` overrides generated spine artwork.

## Adding games to Steam

In **Settings**, choose **Shortcut import folder**. Press **A** to open the highlighted folder and **X** to use the folder you are in. SteamBoy creates these shortcut folders as needed: `360`, `3ds`, `ds`, `gamecube`, `gba`, `gbc`, `n64`, `nonsteam`, `ps1`, `ps2`, `ps5`, `snes`, `switch`, `switch 2`, and `xbox`. Put Windows `.lnk` game shortcuts in those folders. SteamBoy scans on startup and adds missing games to Steam and their matching collections. Use **Scan shortcut folder now** to scan again.

**Add a game to Steam** opens a controller-friendly picker for an individual shortcut or executable. New entries keep their existing arguments and get `--play` and `--fullscreen` when those flags are missing. Edit them under **Manage game → Launch arguments**. The controller icon next to Play opens that game's Steam Input settings in Big Picture. Back out of the controller page to return to the same game in SteamBoy.

**Settings → Recomp Launcher** lists installed recomp games with raw poster thumbnails and filters for **Ready to Play**, **Not installed**, and **Needs setup**. It matches SteamBoy shortcuts by their executable targets and Recomp install folders, including games that share an executable. Select **Install** to save a shortcut under its console and add the game to Steam. Recomp installs, manual adds, and shortcut folder scans match new games against LaunchBox, save the metadata in SteamBoy, and send the matched title and available artwork to Steam.


**Settings → Library → Installed Epic games** lists complete local Epic installs. Select a title to save a shortcut in the `epic` import folder, add or reuse its Steam shortcut, and file it in **Epic Games** on the console shelf. The normal LaunchBox matching and Steam artwork sync run as part of the import. Epic launches go through Epic Games Launcher. SteamBoy uses the Epic disc template and, when automatic cover overlays are enabled, the Epic cover overlay.

The console shelf also includes **Steam**, which updates from Steam's installed games on each library scan. SteamBoy builds this collection from Steam installation records.

## Build from source

Requires Windows 10 version 2004 or later and the .NET 10 SDK. The launcher uses the .NET desktop runtime and uses the Microsoft Edge WebView2 Runtime when playing YouTube videos. Wallpaper Engine recording uses [ScreenRecorderLib](assets/ScreenRecorderLib-LICENSE.txt).

```powershell

dotnet build .\src\FakeSteam\FakeSteam.csproj

& .\src\FakeSteam\bin\Debug\net10.0-windows10.0.19041.0\SteamBoy.exe

```

Start with desktop Steam signed in and an XInput-compatible controller. Left and right browse a row, and up and down move between rows. **A** or Enter opens a collection or a game page. On a game page, move right from Play to the thumbnails, or down to the description. **A** enlarges the selected screenshot or trailer. Left and Right browse media in the expanded viewer, and **B** returns to the game page. Videos play when selected. The footer shows **A** to launch when Play is selected and **X** to launch from the other selections. Up and down scroll the focused description, and Up at the top returns to Play. **RB** or F1 toggles the game page. From the library, **X** launches the selected game, F5 rescans, **Y** or F8 opens Steam, and **View** or F2 opens Settings. **B** or Esc goes back from subpages. To exit completely, open Settings and choose **Quit SteamBoy completely**. **Close launcher** keeps the resident launcher in the background. Leave a game selected for five seconds to start a muted trailer when one is available. The mouse pointer hides during controller or keyboard navigation and reappears when moved.

Recently played fills the opening screen. It starts with ten titles from Steam's play history, newest first. Change the count in Settings. The leftmost title uses its cartridge or disc when it belongs to a supported console collection. Press Down or scroll to reach Steam's saved collections, with console names grouped first and both groups alphabetized. Members in an open collection appear in their own row. Uninstalled titles with cached Steam metadata can be opened in Steam.

Open **Settings → Wallpaper → Browse** to choose an image or MP4 file. **Wallpaper Engine** opens a fullscreen thumbnail browser of installed wallpapers across your Steam libraries. Browse with the D-pad or left stick, press **Y** to filter videos or live wallpapers, **X** to change the recording length, **A** to import, or **B** to go back. Search also accepts keyboard input. The browser copies MP4s into the launcher, converts other videos that Windows can decode to H.264 MP4, and records 10-, 20-, or 30-second silent clips of live scenes and web wallpapers. **Reset** returns to the configured theme wallpaper. [Wallpaper Engine’s windowed playback guide](https://help.wallpaperengine.io/en/functionality/export.html)

FakeSteam reuses an open Steam Big Picture session, including when minimized, or opens Big Picture before launching. The launcher shows a spinner until the game window is ready and takes focus again when that window closes. Once the game starts, press Home to open the overlay. Steam’s **Enable the Steam Overlay while in-game** setting must be enabled for the game.

The project build uses `library-data/runtime/launcher.json` automatically when launched from `dist/SteamBoy.exe`. Preferences, cached metadata, screenshots, trailers, tools, and imported wallpapers are stored beside that file. If the data folder is absent, it is created locally. Standalone copies use `library-data/runtime` beside the executable; there is no AppData fallback. Start the executable with `--config .\launcher.json` to read a project-local copy of [launcher.example.json](launcher.example.json). `launcher.log` is written alongside that settings file. The launcher discovers Steam through Windows and uses the running Steam client to import shortcuts, update collections, and save custom artwork. It uses the registered Steam handler unless `SteamPath` selects a client explicitly. The example contains placeholder overrides you can replace or remove.

- `SteamAccount` accepts a numeric Steam userdata folder or SteamID64. Discovery otherwise uses Steam's most recent account. Rescan with F5 after Steam has written changes to disk.

- Use the exact `steam:<appid>` or `shortcut:<64-bit game ID>` key to customize an imported game. For an entry that discovery misses, add a title and an `AppId` or `ShortcutGameId` number. The shortcut ID is the full decimal number after `steam://rungameid/`. Preserve all digits.

- The home and details pages use descriptions, release dates, genres, and credits from the LaunchBox Games Database for both Steam titles and shortcuts. Matches are cached locally in `launchbox-metadata.json`. The launcher checks for a newer catalog weekly and uses the saved entries offline. `LaunchBoxId` in a game’s settings can pin its catalog record. [LaunchBox Games Database](https://gamesdb.launchbox-app.com/)

- Screenshots and trailers are available from Steam and LaunchBox. Use **Manage game → Choose trailer** to search YouTube by the game's title and release year and save a trailer for the game. The launcher saves available trailers as MP4s for offline playback. YouTube downloads use yt-dlp with public videos. The `Screenshots` and `Trailers` settings also accept local paths. A `MediaAppId` can point a shortcut at its Steam listing.

- `TrackPaths` accepts precise executable paths or directories. FakeSteam also follows the process IDs Steam associates with each launch, so a shortcut can start the game in a separate executable. The launcher restores focus when the game window closes. An empty `TrackPaths` array skips path matching.

- Portraits, wide art, heroes, and logos come from Steam's artwork slots. Game cases use portraits, cartridges and discs use wide art, and the details backdrop uses the hero. Native games can use the artwork in Steam's library cache. Games without a portrait use a title plate.

- The project configuration sets `ThemePath` to `assets/SteamTheme`, which includes the copied spines, fonts, wallpapers, and matching hints. Without an explicit `ThemePath`, the legacy CSS Loader directory remains the fallback. The launcher uses the theme's spine artwork, wallpaper selection, and catalog matching hints. Specify local spine and metadata overrides in `Games`, or provide another `Wallpaper` image/MP4. `AnimateWallpaper: false` uses the theme's poster.

- The copied CSS Loader cartridge assets are in [assets/Cartridges](assets/Cartridges). The PNG shells and native label geometry are bundled into the EXE. Collection covers load from `assets/Collection Covers` by collection name, with `collections.json` providing legacy ID mappings.
- Open **Manage game → Set cartridge / disc** to preview and choose a shell for one game. Choose **Automatic** to return to the shell selected by its console collection.

- The recent limit defaults to `RecentCount` from `launcher.json`, or ten when it is missing. Menu changes are stored next to it in `home-preferences.json`.
- In Standard and XMB, opening a game animates its cover from the library slot into Details. Back returns it to the same slot. With **3D angled covers** enabled, the detail cover turns 20° left-edge forward, including when **3D boxes** are enabled.

- `Monitor` takes a Windows display device name such as `\\.\DISPLAY2`. Omit it to use the monitor Windows chooses for the window.

- `Input: "gamepad"` suppresses overlapping keyboard navigation while XInput is connected. For a device that exposes only Steam-mapped keystrokes, try `"keyboard"`. Use `"both"` if you need keyboard navigation with a connected pad and the Steam Desktop Layout has no overlapping bindings.

## Verification

```powershell

dotnet run --project .\tests\FakeSteam.Probe

dotnet run --project .\tests\FakeSteam.Probe -- --scan

dotnet run --project .\tests\FakeSteam.Probe -- --ui-smoke .\preview.png

```

The probe exercises native and shortcut URI construction, unsigned ID encoding and Windows process start and exit observation. `--scan` lists counts and a sample of locally discovered entries and artwork without launching games. `--config <path>` runs discovery against an explicit settings file. `--ui-smoke` opens a test window, exercises selection and the Info panel, and writes a still preview to the specified file.

For the live compatibility check, launch a known native game and an existing shortcut from desktop Steam first and establish that game's normal controller mapping and overlay. Repeat from the launcher with the same Steam and game settings. Check Guide and the configured overlay keyboard shortcut inside each game, adjust a recognizable binding in the baseline if desired, close the game normally, and check that the carousel returns to the same case. Repeat with the user's wrapper or emulator, a controller disconnect/reconnect, and an unrelated window active during game exit. [Full acceptance criteria and assessment](docs/architecture.md).

| Status | Result |

| --- | --- |

| Verified | Clean .NET build, borderless fullscreen initialization, Waves video opening, real 3D cases and reflections, keyboard navigation and the native Info panel. Read-only discovery found 47 native entries and 70 shortcuts across three Steam library roots, with 116 portrait covers, 82 spines, and 68 descriptions. URI construction and process start/exit detection passed using test inputs and a short-lived test process. |

| Requires a live gamepad test | Native and non-Steam Steam dispatch on the signed-in desktop, the selected profile and actual controller mappings, overlay and Guide behavior, focus handoff and selection restoration, disconnect/reconnect, and display changes. |

| Experimental | Utility or wrapper processes that outlive the game or forward to an already running executable, and using the launcher itself as a Steam shortcut. |

| Later scope | Richer game pages, continuous library updates, the full set of Steam dynamic collection filters, SQLite-backed edits, and broader controller support. |

This milestone redraws the home screen with a theme-derived WPF UI. It uses Segoe UI when Inter is unavailable to WPF, and has a static poster fallback if the Waves video cannot play.

## SteamBoy 0.8 controls and library tools

Press the controller **Menu/Start** button or **F3** for Library Tools from any theme. View/Back still opens Settings. LB/RB switch between Search, Maintenance, Backup and recovery, and Performance and diagnostics. X opens a controller keyboard; Y cycles search filters; View toggles a favourite; Menu retries media for the selected result. Search ignores accents and spacing differences.

Maintenance can scan for missing posters/descriptions/trailers, refresh metadata, queue trailer downloads, pause downloads and set the trailer cache limit. Selected trailers take priority over the background queue. Newly discovered games are queued after startup; the first scan establishes the Recently added baseline. Cache cleanup affects automatic downloads, preserving imported media and artwork.

Backups are saved in the project **backups** folder. They include settings, matches, favourites, manual media, project assets/spines, the app logo, custom Steam artwork and a collection membership snapshot. Games, credentials, tools and the automatic trailer cache are excluded. Restore validates paths and stages the archive before writing, and keeps a rollback backup. Existing editable Steam collection memberships can be restored from the Backup page while Steam is open; missing and dynamic collections are left unchanged. Restart SteamBoy after restoring preferences.

During a slow launch, B/Esc returns to SteamBoy without closing the game. On timeout, keep looking or choose the game window manually; recovery never dispatches a second launch. Performance reports record startup, rendering, collection loading and game handoff timings, plus active-window frame intervals. Reports stay local unless you choose to share them.

Adventure towns are arranged in compact quarters. RB opens the town map for travel to a front door; A uses the map sign near the square. Settings includes separate theme-sound and Adventure-ambience switches.

The standard theme uses **assets/Cartridges/default.png** when no other template is assigned. Members of the **Non Steam** collection use **Non-steam.png**, labelled only with the game name in black handwriting-style text. Artwork on other cartridges/discs remains sourced from Steam's horizontal cover.

### DirectInput controllers (0.8.1)

DirectInput USB/Bluetooth gamepads now work alongside XInput, including D-pad hats, left-stick navigation and eight-direction Adventure movement. Controllers are detected automatically, including reconnection. PlayStation-style pads use Cross/Circle/Square/Triangle for A/B/X/Y actions; generic pads use buttons 1/2/3/4. Shoulders are buttons 5/6 and Select/Start are buttons 9/10 (7/8 on eight-button retro pads). Button numbering on unusual devices can differ. Xbox button prompts remain in use. Controller access is non-exclusive and does not change game or Steam mappings.

### Controller and theme improvements (0.9.0)

Settings now includes **Controllers / Mapping and input test**. Choose a connected device to test raw buttons and stick movement, adjust its dead zone, map A/B/X/Y/LB/RB/View/Menu with a guided sequence, or restore defaults. Profiles are saved per DirectInput device; Xbox profiles use their XInput player slot. The mapping sequence waits for button release between steps and saves only after all eight buttons are assigned. Hold both shoulder buttons for 1.5 seconds, or press Escape, to cancel without changing the saved mapping.

Trailer transfers and catalog processing yield while a tracked game is running. An active trailer transfer is cancelled and queued work waits, then retries after the game closes. This automatic pause does not change the user's download-pause setting. Wallpaper playback and Adventure rendering also pause while minimized or playing.

Details show installation state, last played and Steam playtime when available. For entries without Steam playtime, SteamBoy records time observed in its own tracked game sessions and labels it accordingly. The selected media item is remembered when closing and reopening details.

In XMB, hold Up/Down to accelerate through large collections; Y jumps to the next alphabetical initial (F5 goes to the previous initial). Blades content eases with blade changes and casts a soft shadow between layers. Adventure has a pixel-aligned following camera, roof fading near entrances and small illuminated doorway markers.

Library Tools / Maintenance scans for missing Steam artwork, missing metadata matches, invalid MP4 files and recorded playback failures. Artwork replacement offers current/replacement previews, and Fix Match previews a synopsis before applying a candidate. Retrying a failed downloaded trailer removes that automatic cached copy; imported media is preserved.

**Updates / Restore previous version** in settings restarts with the retained working executable while keeping settings and assets. Successful application startup retains working/recovery copies beside the executable (`SteamBoy.working` and `SteamBoy.previous`), without creating release folders. A replaced executable is retained as `SteamBoy.exe.failed` after rollback. If startup fails before settings can open, manual recovery is still required.

### Adventure town access (0.9.1)

The town map is a physical stone pedestal on the main road, with clear approaches. Walk close and press A to warp to Recenthaven or any collection town, or choose a game within the current town. RB remains a town-map shortcut. The map and west-road markers remain visible, but their text labels appear only nearby. Town cameras stop at the town boundary so walking off the left edge enters the overworld. The old south-road exit and wandering hero lookalikes have been removed.

### Artwork, launch presentation and collection responsiveness (0.10.0)

Collection covers now live in `assets/Collection Covers`. Name a PNG after its Steam collection (for example `3DS.png`); names match regardless of letter case or accents. Exact names take priority over the legacy ID manifest, so newly added collections do not require editing `collections.json`. The complete old folder has been moved, including original editing files.

Blades Home shows at most two rows of recent posters beneath the featured game. Open details keep the game's identity when recents reorder after a session. Standard collection opening responds immediately, prepares frozen case models off the UI thread and reuses a bounded model cache on later visits; navigation remains available while preparation runs.

Starting a game crossfades its box/poster to its native cartridge/disc, holds for half a second, then uses the same selection motion and liquid effect as the home screen. Steam starts loading concurrently, and the launcher remains visible until both the introduction and game window are ready. Returning settles/stops the cartridge or disc, pauses, and fades the cover back in. As of 0.10.1, the current page stays visible: the actual selected artwork fades out and the media appears in that same position, including details posters and Blades/XMB artwork. Returning restores that artwork in place. Non Steam disc titles wrap across multiple lines and fit within the lower printable area, including explicit line breaks.

### Smooth launch and immediate return (0.10.2)

The cover crossfade uses a composited artwork image so 3D cases fade continuously. Returning from a game immediately restores the normal page and controller polling, without a reverse media animation. SteamBoy remains behind the game window; Big Picture is minimized at handoff and closed after SteamBoy regains focus.

### Persistent launch media and verified handoff (0.10.3)

The disc keeps spinning or cartridge stays out until the game session ends. SteamBoy is explicitly placed behind the game, after minimizing Big Picture, and briefly verifies foreground stability. Resume uses the same handoff. Game exit restores the normal page immediately.

### Cohesive details return (0.10.4)

Returning from a game preserves the loaded details page and refreshes the library behind a backdrop, then fades the whole page in as one cached layer. The selection remains in place. Down from Play selects Fix match in the lower left with one press; fresh directions are accepted after releasing confirm, and duplicate Steam keyboard/controller directions are ignored.

### Cover-only return and lighter opening (0.10.5)

The details page stays visible when returning. Only the cover fades back over the spinning disc or cartridge, then the media is released. Library scanning runs after that fade and preserves the loaded page. Detail posters reuse their image directly during the launch fade, and a bounded per-theme cache reuses immutable physical artwork.

### Buffered controller input and live recents (0.10.6)

Controller transitions are sampled off the rendering thread, preserving brief taps during a drawing stall. Resets suppress only held controls, and input during a short library refresh is replayed on the same page. Successful home-screen launches move to the first recent slot while the game is running; returning uses that slot’s native disc/cartridge and skips restoring the old box. Local launch timestamps survive Steam rescans.

### Launch-only motion (0.10.7)

The featured recent disc/cartridge remains still when selected, with its selection outline intact. Launch starts its movement after the cover fade and half-second pause. Game handoff waits for the cartridge animation to settle, or the disc to seat and reach its full spinning effect, then holds for at least one additional second.

### Game input ownership and a single recent-slot visual (0.10.8)

SteamBoy releases DirectInput devices before game startup and while the game owns focus, then reacquires them when returning. Home launches transfer their live disc/cartridge visual into the first recent slot while the game is in front, removing the old overlay immediately. Game exit replaces that visual with idle media in the same slot.

The vortex on details pages samples the clipped hero background, with coordinates taken from the visible disc, rather than the overflowing content grid. Hidden outlines no longer enlarge the protected radius. Running games show physical media; stopped games show covers.

### Idle most-recent media (0.10.9)

Standard home and XMB Recents display the most recent game as a disc or cartridge. With **3D angled covers** enabled, the featured disc or cartridge turns 20° left-edge forward while selected and faces straight on when deselected. Disc spin and cartridge insertion start on launch.

### Portable storage and hidden startup cursor (0.10.10)

Settings, logs, browser profiles, navigation audio and temporary files stay in library-data/runtime (or beside an explicitly chosen config). Supporting libraries ship beside SteamBoy.exe to avoid bundle extraction into Windows Temp. The startup cursor stays hidden until actual screen-coordinate mouse movement; opening or activating the launcher does not count as movement.

### Grouped settings (0.10.11)

Settings group appearance, wallpaper, trailers, effects, sound, screenshots, and library/system controls in controller navigation order. A single Quit button opens Close launcher / Quit completely / Cancel. It stays at the top right except in Blades, where it remains in the system section.

### PS5 media and collection fallbacks (0.10.12)

PS5 / PlayStation 5 collections select assets/Cartridges/PS5.png, even when also in Non Steam. Add assets/Collection Covers/ps5.png for its custom collection cover. Missing collection covers use locally cached collages of member Steam posters; custom covers always win, including files supplied after startup.

### Blades navigation (0.10.13)

Left/right at the edges of Home game rows switch blades, including partial rows. Blades settings use A to edit adjustable values, A/B to finish, and Left to return Home while browsing. Up/down leaves adjustment mode and selects the next setting.

### Touch navigation (0.10.15)

Touch and left-button drags navigate the existing interface without changing its layout. Swipe across Standard shelves or XMB columns, swipe vertically through items, and swipe horizontally to change Blades. Covers activate on release only if the contact did not become a drag. Native scroll viewers support finger panning, including settings, descriptions, and modal lists; main-window scroll areas also support mouse-style drags from Moonlight. Sliders and buttons keep their normal interaction. Adventure supports drag-to-walk and tap-to-interact; lifting a finger or losing focus stops movement.

### Imported Adventure scenery (0.10.16)

Personal Emerald town artwork is read from assets/Adventure/Imported only in the Pokémon collection town and its interiors. Other towns use imported Chrono Trigger ground and trees, with original artwork as a fallback. Tree canopies are checked against main roads and building entrances; lower decoration rows are moved away from the southern road. tools/extract_adventure_classics.py reproduces the local extraction without changing game installations; provenance.json records source hashes. Imported artwork is local, excluded from the executable and version control.

### Cleaner Adventure shading and lots (0.10.17)

General towns use a quieter three-colour pixel grass pattern, native-scale material repeats, and stepped contact shadows. Dense high-contrast ground clutter is removed. Left-hand lots are set back from the central path, with building/shadow bounds checked against main roads. Pokémon town uses one Center and one Mart; all remaining game buildings use house variants.

### Transparent tree edges (0.10.18)

Emerald trees have their edge-connected grass palette removed. Chrono trees are exported separately with edge-connected ground removed while retaining the foliage and central trunk. Corners are verified transparent during extraction, so overlapping trees no longer paint rectangular ground patches over other scenery.

### Zelda town (0.10.19)

The Zelda collection town uses locally extracted Link to the Past Kakariko grass, paving, transparent trees, and three house variants. Other towns retain their own styles. tools/extract_adventure_zelda.py reads the installed Zelda3 asset pack without modifying it; source hashes are recorded with the imported files. Imported assets remain project-local and outside the executable.

### Zelda screen camera (0.10.20)

Zelda town holds its camera on a fixed playfield-sized page, clear of the title and button panels. Reaching a screen edge scrolls one page in that direction, briefly holding walking input during the transition. Resizing, warping, and returning from an interior re-establish the correct page. Other towns retain their following camera.

### Complete, town-specific interiors (0.10.21)

Interior furnishings use assembled sprites and complete source rectangles, preserving their aspect ratios. Rugs include their bottom edges, stoves include their full height, and the photo album includes both pages. Pokémon rooms use Emerald house objects; Zelda rooms use Link’s House graphics from the local Zelda3 pack. The album table and left furniture have matching collision footprints, and the exit remains clear.

### Adventure characters and stable rendering (0.10.22)

The hero has a new eight-direction walk sheet with registered, sharp pixel frames. Gamesmasters change outfit and portrait together in Pokémon and Zelda towns. The map pedestal is directly north of the starting position, off the main road; map dialogs wait for the opening button to be released and pause walking while open. Fountains and cobblestone roads are reserved for standard towns with ten or more games. Ground and road brush origins stay fixed while the camera moves. Adventure resolution now has two options: 1/4 Screen Size (default) and Screen Size, persisted in `adventure-resolution.json`. Native poster and media rendering is unchanged. Character prompts and source art are documented in `assets/Adventure/CHARACTERS.md`.

### Native pixel landmarks (0.10.23)

The drawn map stand and fountain are replaced by locally extracted native artwork: Minish Cap Hyrule Town's stone water monument and noticeboard, with Emerald's Petalburg sign for Pokémon town. Positions and town-size rules remain the same. Pixel shadows replace smooth ellipse shadows, and the fountain's collision footprint follows its wider basin. `tools/extract_adventure_landmarks.py` reads local game packs without modifying them and records source hashes and crop coordinates in `assets/Adventure/Imported/landmarks-provenance.json`.

### Cohesive Adventure towns (0.10.24)

Fountains and their collision obstacles are removed; built-up standard towns retain cobblestone roads. Roofs remain fully opaque. Trees are culled by their complete canopy and shadow bounds instead of their row's road position, so upper canopies no longer pop in at row thresholds. Town scenery is normalized and cached on a 2.5-world-unit art grid: 480×270 at 1080p, with four physical pixels per art pixel in either resolution mode. Imported trees and buildings keep their aspect ratios; game posters and screenshot/video overlays remain native. Standard town architecture grows from compact cottages (up to five games), through village homes (six to nine), to masonry shops (ten to nineteen) and extra-storey façades (twenty or more). Special towns retain their game-specific building assets.

Roads now use a joined, irregular silhouette with dirt shoulders, grass intrusion and restrained wear, cached in world space. Larger towns use outdoor Chrono Trigger cobbles instead of the indoor brick texture. Doorways and intersections retain clear walking space. Bitmap normalization copies source pixels directly and explicit nearest-neighbour drawing prevents WPF from smoothing the shared art grid.

Screen Snip / Snipping Tool can appear above SteamBoy. The foreground guard yields for the capture shortcut and recognised Windows capture processes, temporarily releases topmost status (including owned dialogs), and restores it after capture focus ends.

### HD-2D trial and restored detail (0.10.25)

Adventure adds a persisted **HD-2D lighting and depth** switch, visible only in that theme. It controls warm door lighting, contact shadows and a restrained atmospheric vignette. Character frames retain a finer 96×96 registration and render separately from the low-resolution background; scenery uses a finer 1.25-unit art pitch. Space maps to A in Adventure. Screen Size is the detailed default, while the quarter-screen option remains available. Emerald furniture is extracted without surrounding floor strips; Zelda trim is warmed for contrast, added horizontal shadow bars and unrelated props are removed, and Zelda roads use actual Kakariko paving. The Ready to Play collection receives a castle as its first game building, plus a castle settlement on the overworld. Checkbox templates throughout the themes and Wallpaper Engine options now use toggle switches.

### Matched characters, town exits and stronger depth (0.10.26)

The Gamesmaster now shares the hero's sprite anatomy and square pixel grid, with portrait-matching swept-back hair and the three town-specific outfits. Both town edges lead to the overworld, landing on the corresponding side of the settlement. General-town wood, stone, roofs, map marker and foliage use one shared material palette; Pokémon and Zelda imports keep their separate palettes. The HD-2D switch now enables a stronger directional daylight treatment, window bloom, cast/contact shadows and scenery-only depth-of-field. Characters, posters, media and interface are composited sharply after the depth pass. Character art and prompts are recorded in `assets/Adventure/CHARACTERS.md`.

The HD-2D town pass separates a foreshortened perspective ground plane from depth-sorted upright buildings, trees, signs, posters and characters. Near scenery scales larger than distant scenery; depth-of-field leaves characters and interface sharp. The background texture is sampled on the authored art grid to limit render cost. Pokémon's grass-square road decorations are disabled only in Pokémon town; other town verges remain. Emerald exteriors use transparent cutouts, and the Mart includes its complete roof with neighbouring hedge pixels removed. Flower placement excludes every street and doorway connector, not only the main road.


### Smoother Adventure walking (0.10.27)

Pokémon and Zelda towns and interiors automatically bypass HD-2D, preserving the global preference for other towns. The town width is reduced from 44 to 40 tiles so both exits are visible in the initial widescreen view. Perspective terrain is cached in world space and sampled directly by compositor brushes instead of rebuilding, cropping and rasterizing the entire perspective image every frame. Dynamic characters and their contact shadows remain separate from the terrain cache. The walking render-preparation benchmark improved from 33.59 ms average / 38.03 ms p95 to 6.57 ms / 7.38 ms on this machine; these are render-preparation timings, not end-to-end frame rates.


### Overworld movement (0.10.29)

The overworld rasterizes its static atlas once and reuses the frozen texture while walking, instead of replaying thousands of terrain and settlement drawing commands each frame. It skips the full-screen depth blur while retaining atmosphere. Movement accounts for up to 150 ms of elapsed time using collision-safe 1/60-second steps, avoiding the previous slow-motion effect when frames exceeded the 50 ms timer cap. Longer stalls remain capped to prevent large jumps.


### Standard collection directions (0.10.30)

Standard opens non-console collections above Recents with Up, and console collections below with Down. Console detection uses the existing normalized platform-name rules; alphabetical ordering is preserved within each group. LB/RB pages within the active group. Opening an upper collection docks its covers at the bottom, leaving games above; opening a console collection retains the top dock. Moving back toward the collection row closes its game shelf.

Collection covers now keep fixed artwork dimensions and animate scale and translation rather than animating layout height. Static page extents prevent scroll-target changes during docking. Visible game artwork is prepared and its row constructed before the opening timelines start. Newly required collection visuals are constructed before existing tiles begin their transitions.


### Standard title scrolling (0.10.31)

The title/info block follows the active game page's vertical scroll offset, so it enters with the game boxes when returning from either collection view. Its final resting height remains unchanged.


### Navigation, warming and recovery pass (0.10.32)

Standard cover pose, selector, row movement and fade durations now share one 380 ms easing policy; interrupted transforms resume from their current displayed values. Collection entry timings are coordinated with that policy. Standard keeps separate console/non-console selections and remembers the last game in each opened collection. Back cancels pending collection preparation. Blades remembers page and collection positions, and its content fade matches blade travel. XMB recycled edge posters no longer traverse the selected poster, and title fades match vertical motion. Cardboard has a softer matte response; plastic fronts have a more restrained clearcoat. Adventure artwork and special-town palettes remain unchanged.

After 240 ms of navigation idle time, a cancellable serialized worker warms neighboring games and collection artwork. It uses each theme's actual poster decode sizes, prepares 3D models only for Standard, and pauses with the existing gameplay work budget. Game models use a 48-entry LRU; decoded artwork uses a 96-entry / 128 MiB LRU. Live controls and model references can retain additional textures. Diagnostics report cache usage and the tracked game/window/PID.

GameSession now owns an immutable synchronized snapshot of the game identity, original window owner, window handle and running/background/minimized state. Resumed games follow the same replacement-window and exit-grace logic as newly launched games. An original PID check rejects reused handles, and a running game is associated only with its own game key. Game close still restores controller polling and SteamBoy focus through the existing return path.

Library Health adds spine fallback reporting, poster previews, direct access to each game's editable spine directory and refreshed issues after a media retry. Existing Steam artwork previews and metadata candidate previews remain the confirmation points before replacement.

Recovery preserves complete portable builds, including SteamBoy.dll, runtime/dependency JSON files and native runtime files, with SHA-256 manifests. `tools/Update-SteamBoy.ps1 -Source <publish folder> -Destination <dist folder>` installs and verifies a transaction, retains the previous build and rolls back on failure. `-RecoverOnly` restores an interrupted transaction and rejects damaged backups before modifying the build. The published `SteamBoy.Update.ps1` helper can finish recovery and restart after SteamBoy exits; startup detects pending transactions when the CLR can still start. If the app cannot start at all, run that helper with `-Destination <dist folder> -RecoverOnly`. All recovery data remains beside the executable. Legacy EXE-only backups are refused for portable DLL builds.

Validation includes bounded/LRU cache behavior, complete managed/native rollback, corrupted-backup rejection, interrupted-update recovery, original-PID/game identity checks, minimized games, controller input, Standard group navigation and rapid animation reversal, launch/return effects, Library Health and all theme integration fixtures. These fixtures use test windows; actual external games and physical controller handoffs still require normal gameplay verification.


### Directional collection opening (0.10.33)

In Standard, continuing outward from Recents opens the selected collection without A: Down enters consoles, then Down opens the selected console; Up enters other collections, then Up opens the selected collection. Navigating back toward the collection covers closes the game shelf. A/Enter continues to work.


### Measured disc templates (0.10.34)

PS5, default and non-Steam discs enable `AutoDiscGeometry` in `assets/Cartridges/layout.json`. These templates load at native PNG resolution. The app finds the largest opaque connected component and fits a circle to its outer edge, rejecting small disconnected specks and trimming edge noise. Meshes, spin pivots, selectors, bounds and vortex origins all use the measured center/radius. The center-hole radius uses opposing measurements rather than the largest offset sample. Added transparent export margins do not change the physical alignment. PS5/default green artwork openings are measured from the template, and non-Steam handwriting is anchored to its measured lower disc area. Xbox, Xbox 360 and GameCube retain their explicit geometry and existing hole sizing.

Non-Steam base handwriting increases from 60 to 90 (50%), retaining black handwritten text, line breaks and fit-to-area sizing for long titles. Cartridge smoke checks cover all three PNGs, asymmetric export padding, unchanged Xbox configuration, PS5 assignment priority, cached geometry and long/multiline title bounds. PNG source assets are unchanged.


Collection selectors also remove near-zero-width inward/outward excursions left by WPF's widened-geometry union at the closing Bezier seam, plus duplicate closing vertices. The reproduced DS/GBA bottom-corner tick is removed from the stroked selector only; collection mesh silhouettes and artwork are unchanged. Rendering checks reject seam backtracking and zero-length edges for collection outlines.


### Game-return disc braking (0.10.35)

After a game closes, the displayed disc keeps its existing angle and brakes from 360 degrees/second to rest over two seconds, with its vortex fading alongside the rotation. It no longer snaps to a rebuilt idle visual or forces a final upright angle. The home row preserves that media instance, and details wait for braking before fading the cover back. Controller/focus restoration remains immediate; only artwork return and library refresh wait for the coast. Navigating away can cancel the presentation.

### Asset workbench, collection roles and visual checks (0.10.36)

Open **Asset workbench** from a game's Details > Manage menu, or Settings > Library tools > Maintenance. It previews edits on the actual 3D box or disc/cartridge. Adjust spine thickness and rotation, select left/right/top images, or use the live Steam logo. The media editor adjusts template centering, diameter and label placement and can test its motion. Drafts stay in memory until Save; Back discards them. Save applies to the current editor. Media template edits affect every game using that template. Replaced files retain a `.previous` backup. Replacing a logo writes through Steam so subsequent Steam logo changes continue to carry through here.

**Collection roles**, in the same Maintenance menu, assigns Automatic, General, or a specific console. Automatic preserves name-based detection. Explicit roles are saved by Steam collection ID, survive renaming, and control Standard grouping, platform materials and cartridge/disc assignment without changing Steam membership.

`tools/Verify-Visuals.ps1` compares 18 deterministic native-component images: all four themes at 1080p, 1440p and ultrawide, plus disc and collection-selector cases. It writes a local report to `.build/visual-regression/report.html`; Performance also links to that report. Both overall differences and small local artifacts are checked. Use `-AcceptBaselines` only after reviewing an intentional appearance change. These snapshots complement the controller and backend fixtures; they do not capture arbitrary Steam libraries, live wallpapers or GPU liquid effects.

`tools/Publish-SteamBoy.ps1` runs visual verification before publishing and replacing the existing portable build in `dist`. All test output, runtime data and recovery files stay in the project.

### Launcher-to-engine handoff (0.10.37)

SteamBoy now checks for Steam-tracked game-engine windows while the original launcher window is still open. For an executable shortcut such as AstroHybrid, a playable window from a different Steam-tracked executable takes priority over the configured launcher. Once that engine has been identified, its launcher is excluded from later handoffs and Resume detection, including after the engine exits. Replacement-window checks continue during gameplay at a limited frequency; untracked windows cannot win this transition. Existing same-process fullscreen-window replacement and exit grace remain supported.

The handoff fixture reproduces a persistent launcher with a separately named tracked engine, verifies switching before the launcher closes, and checks that engine exit ends the session without returning focus or Resume to the launcher. External game behavior still needs normal gameplay verification.

### Big Picture readiness after quick relaunch (0.10.38)

Every game launch explicitly re-enters Big Picture and waits for stable Steam gamepad UI mode. A hidden or lingering Big Picture window no longer counts as proof that Steam is in that mode. The local Steam bridge reads the installed client's `SteamClient.UI.GetUIMode`; if unavailable, a visible gamepad window is required after a settling interval. A previously observed desktop mode cannot be overridden merely by losing the bridge. Launch preparation also clears the previous game's focus-return grace so it cannot close Big Picture during the next startup. Mode changes are logged for diagnosis.

Readiness checks cover queued close/open transitions, a lingering window in desktop mode, hidden/minimized active gamepad mode, bridge unavailability and cancellation. Normal gameplay verification is still needed for each game's actual overlay.

### PS1 and PS2 media (0.10.39)

PS1 and PS2 collections now assign `assets/Cartridges/ps1.png` and `ps2.png`, including full PlayStation names and PSX for PS1. Their native PNG silhouettes determine disc geometry; green printable regions show Steam horizontal art without painting over template logos. Both templates are available in the asset workbench and take priority over the generic Non Steam disc. Collection covers use the corresponding filenames in `assets/Collection Covers`, with the existing Steam-art fallback when absent. The console/general collection split and explicit role editor support both platforms.

### Standard carousel polish (0.10.40)

Standard rows hold the selection at the third visible position while travelling through the middle of a list in either direction. Once the last item is visible, selection moves across the remaining items; at the beginning it can reach the first two. Minimized collection rows distribute spare horizontal space dynamically using the current viewport width and collection count, retaining scrolling when the collection count needs more room.

Collection presentation changes now apply the new selection state together with the size/position target, preserve animated movement during layout updates, and keep the current vertical offset until a replacement animation clock starts. This removes the one-frame destination flash and upward hop during upper collection minimization. Focused carousel tests cover both navigation directions, ends, dynamic spacing, resizing and monotonic minimization through a layout retarget.

Liquid lighting has stronger specular highlights and moving glints while retaining the existing distortion amplitude and artwork/selector protection.

### Centered XMB metadata (0.10.41)

The XMB title/info block and its frosted panel now share the selected poster's vertical center. Their position updates when metadata height changes, including wrapped titles and newly loaded descriptions. The blur samples the panel's new position.

### Transparent Blades panes (0.10.42)

Blades Settings > Appearance adds a theme-specific Pane opacity slider from 0 to 100%, initially 80%. It changes the coloured pane backgrounds immediately while retaining opaque posters, text and metallic rails. The opaque silver sheet behind opened panes and the full-screen grey backing are removed so the live wallpaper remains visible. The inline settings background follows the same opacity. Controller navigation uses the existing A-to-edit behaviour and five-percent left/right adjustments. Preferences are stored in the project's runtime effect-strength.json and restored at startup.

UI checks cover immediate brush changes, opaque content, 100% opacity, project-local saving, controller adjustment, and hiding the setting outside Blades. Reviewed Blades visual baselines are updated for the transparent background.

### Blades side geometry and text options (0.10.43)

Blades Appearance adds Opaque sides (default on) and White text (default off). Opaque sides fills only the area outside the coloured pane; its clipped opening follows the selected blade. The blade's metallic geometry itself subtracts the pane opening so its side strips cannot extend underneath a translucent colour surface. Disabling Opaque sides reveals wallpaper outside the blades too. Pane opacity continues to affect the coloured region independently.

White text switches Blades content, collection labels, settings, detail text and guide captions between white and black. Engraved tab labels and glyph artwork remain unchanged. Both toggles save alongside pane opacity in project-local preferences and support controller selection. The obsolete settings placeholder and Open settings button are removed, leaving no extra controls behind the translucent inline panel.

UI checks cover side masks, transparent metal pixels inside the pane, live text changes, unchanged tab labels, saved switches, controller toggles and the absence of settings placeholders. Blades visual baselines are reviewed for the default opaque sides.

### Blades contrast and brushed metal (0.10.44)

White-text mode uses dark settings controls, dropdowns, fields, hover/focus surfaces and a charcoal panel. Text-box carets follow the selected ink colour. Blades home cards and action buttons also darken in white-text mode. Black-text mode retains its light controls. Automated checks require at least 7:1 white-text contrast against the configured dropdown, wallpaper field, button and panel colours; rendered settings are reviewed too.

Metal rails use a more neutral aluminium palette with an asymmetric broad face, narrow rolled-edge highlights, subtle brushed grain, inner seams and recessed-tab shading. Blade movement, tab positions and transparent-pane cutouts stay intact. Reviewed Blades baselines are updated for the finish.

### Staged large-collection opening (0.10.45)

Standard prepares the visible shelf around its remembered selection, including the offscreen buffer, rather than always preparing the first games. Frozen case models are prepared away from the UI thread. The visible game and compact collection visuals are then constructed individually with dispatcher/render opportunities between them. Near-invisible staging lets WPF initialise their textures before the reveal. Inactive items use a high-resolution WPF bitmap cache during movement; the selected item's live vector outline stays uncached. Predictive artwork does not start during collection opening, and collection preparation shares its background worker gate.

Closing a collection retains its bounded visible shelf for quick reopening. A collection ID/game-order/theme identity invalidates reuse when its content changes. Pending staging checks cancellation and row versions, so backing out does not reveal a stale collection. Idle liquid bounds updates are skipped when that liquid effect is not attached, and hidden live-window case selectors stop updating.

The dedicated `tests/SteamBoy.CollectionPerformance` fixture uses the actual **Ready to play** collection (129 games in this library), testing first entry, reopening, remembered item 81 and cancellation. Only 13–15 game visuals are constructed in these tests, with zero case models built on the UI thread during opening. The measured warm reopen fell from about 730 ms to 75 ms. The worst observed whole-open frame gap fell from roughly 807 ms to 126 ms; first/new-range preparation still takes time, and this does not claim a locked 60 fps on every machine. Timing logs are in `.build/collection45-before.log` and `.build/collection45-verified.log`.

The benchmark reports timings and asserts bounded visual counts, background model preparation and cancellation; it does not impose hardware-specific frame-time thresholds. Standard baselines are reviewed for the cached inactive items' minor antialiasing differences; native selected outlines remain unchanged.

### Immediate collection entry and dashboard gems (0.10.46)

Standard starts the collection transition immediately rather than awaiting the whole visible shelf. Existing collection covers dock at once. Missing game covers are prepared and revealed individually, prioritising the selected game and its neighbours; late covers fade/slide in without restarting the existing transition. Progressive rows never synchronously construct missing cases during navigation. Back cancels the pipeline and prevents delayed reopening.

The Ready to play benchmark (129 games) measured 1.5–5.7 ms initial response for cold, warm and remembered-position entry. Complete visible-shelf staging still took about 0.6–1.2 seconds in the background. The final run recorded zero UI-thread case builds, 13–15 game visuals, and 95th-percentile frame intervals of 17–30 ms, with occasional larger spikes. See `.build/collection46-final.log`; response and complete-staging times are reported separately.

Right-side Blades tabs now attach to the left edge of their blade, following its bow. Left-side tabs retain their prior placement. Blades Appearance adds a saved Gradients and gem shading toggle, initially on: coloured panels use richer gradients, header/footer glass bands and recessed active-tab lighting. Turning it off gives flat coloured panels/cards while preserving the metallic blade finish. Pane opacity applies to the decorative bands too.
