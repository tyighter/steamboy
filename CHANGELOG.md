# Changelog

## 0.1.14

### Search and game controls

- Press **Menu/Start** or **F3** in any fullscreen theme to search. Matching covers appear above the keyboard as you type. Search uses the same console assignments as game cases, including for recompilations.
- Press **Up** from the number row or **Menu/Start** to browse results. Use **LB/RB** to change pages, **A** to open a game, and **Down** to resume typing.
- Right-click a home screen game or press **L3** to open Manage Game. Library maintenance and backups are in **Settings > Library**.

### Themes and artwork

- Game details, menus, and controls now follow the active theme. All six home screens show when a SteamBoy update is available.
- Standard fills the screen as you scroll through covers and resizes the title panel for short and long names. Returning from another theme restores the recent games shelf.
- 3D cases use platform-specific depths. The manual spine width setting still works in pixels.

### Avatars and Adventure

- Browse the 360sona wardrobe by collection and take a portrait with framing and pose controls. You can use the portrait in SteamBoy without changing your Steam account picture.
- Adventure can use a walking sprite built from your main avatar. Towns have new artwork and street layouts that vary with the size of each collection.
- The Windows ZIP includes Python and the packages needed to build avatar sprites and mods. No separate Python installation is required. See **AvatarMods.md** for game-specific requirements.

### Live wallpapers

- Wallpaper Engine scene windows stay out of the way during capture and are cleaned up when the scene closes.

## 0.1.13

### Avatar settings

- Open **Settings > Avatar** to manage avatars, sharing, home screen display and GLB export. Available controls depend on the theme.
- Open **Avatar mods** in the Avatar tab to install or update mods and assign outfits. Press **B** or **Esc** to return to the Avatar tab.

### Avatar sharing

- Connect two PCs to the same trusted folder under **Settings > Avatar > Avatar sharing**. SteamBoy publishes all saved local avatars to that folder. Linked avatars stay read-only, and you can set one as your main avatar.
- Choose **Delete avatar** in the editor’s **Appearance** tab to free a local slot and remove its shared file. SteamBoy retries when an offline folder reconnects.

### Pokémon FireRed

- Use your main 360sona avatar in Pokémon FireRed through FullDex. SteamBoy builds the sprites locally from your avatar and your own English FireRed 1.0 game file.
- After installation, launching FireRed from SteamBoy redirects its Steam shortcut to a separate game copy. FullDex uses a separate save for that copy. Read **AvatarMods.md** in the Windows ZIP before installing.

## 0.1.12

### Avatars

- Save up to eight named avatars. Open **Select Avatar** and press **X** on a saved profile to make it your main avatar.
- Display your main avatar on the Standard and XMB home screens as well as Horizon.
- Return to the launcher while optional model exports finish in the background. The Windows ZIP includes the avatar mod builders.

### Avatar mods

- Open **Settings > Avatar mods** to install a mod for Ghostship, uDPRE, TotK Recomp, or a supported OpenSmash build. Confirm the detected game folder or choose another location.
- SteamBoy builds the mod on your computer from your saved 360sona avatar and game files. Install 64-bit Python 3.11 with pip first. See **AvatarMods.md** in the ZIP for game-specific requirements.

### Artwork and controls

- Turn on **Use square art** in the Asset Workbench to search for square cartridge artwork. SteamBoy remembers the choice for each game. Horizontal artwork remains the default.
- On the on-screen keyboard, press **X** to backspace, **Start/Menu** to finish, or **B** to close it.

### Performance and game return

- Improved collection browsing, animated cover rendering, and responsiveness when opening menus and saving avatars.
- Fixed a focus issue that could leave you on the Windows desktop with a Wallpaper Engine window open after closing a game.

## 0.1.11

### Horizon and avatars

- Turn on **Export avatar GLB on save** in **Settings → Appearance** when Horizon is active. Export is off by default. Turning it off keeps avatar saves quick and preserves the last exported GLB.
- Open the 360sona editor with **X** on the Horizon profile card. **Start** saves and **X** opens the search keyboard in the editor.
- Browse separate Appearance, Body, and Wardrobe tabs with primary-item categories. Avatar GLB exports use plain-colour textures and retain the rig and animation clips.
- Horizon recents show individual games, and the home avatar uses display-sized live rendering with a frame-skipping fallback.

### Switch

- The Switch theme has controller-friendly category navigation, light and dark modes, and selectable square and portrait cover layouts.

### Startup and wallpaper

- Startup moves wallpaper and catalog preparation off the UI thread. A crash or prolonged UI stall writes a report to `crash.log` beside the launcher.
- Live Wallpaper Engine scenes run in off-screen, input-disabled windows for capture.

## 0.1.9

### Startup

- The startup animation fits inside the launcher’s window on the same display, including when SteamBoy reopens from the tray. The logo scales down to fit smaller windows.

### XMB

- Choose **Expansive** from **Settings → Wallpaper & trailers → Wallpaper mode** to pan the wallpaper horizontally as you switch columns. The wallpaper stays vertically centered while you browse.
- The **Recents**, **Collections**, and **Settings** columns use transparent white outline icons and the same selection glow as console icons.

### Cover overlays

- The N64 **Only For** badge uses releases from the original Nintendo 64 era. Modern re-releases no longer remove the badge, and titles with contemporary ports still skip it.

## 0.1.8

### Desktop library

- Click the arrow beside a collection to expand or collapse its sidebar list. Click the collection name to browse its games as cover tiles in the right pane. The grid can open while the sidebar section is collapsed.
- Select a game tile to reveal and select that game in its collection and open the same inline details as a sidebar click.
- Open desktop settings from the gear in the top-right corner. The compact panel has a category sidebar, smaller controls, and a Close button that returns you to the current library view.
- Press **F5** to refresh the library while a game's details are open in Desktop mode.
- Settings uses consistent **Open** button sizing and alignment across all themes.
- The Desktop mode title bar uses SteamBoy’s dark palette and keeps the Windows minimize, maximize, and close controls.
- Right-click a game to open its **Manage game** actions. Right-click a collection to **Edit collection**, **Collapse all**, or **Expand all**. Context menus use theme colors with readable text.
- The collection editor opens after its context menu closes, so the popup releases focus before the editor takes over.

### Collection and library management

- Choose **New collection** when adding a game, or **Delete collection** in the collection editor for Steam user collections.
- Use **Hide from SteamBoy** in **Manage game** or the Desktop sidebar context menu. The dialog uses the same icon grid as **Manage game**.
- Hidden games stay out of SteamBoy’s library, recents, and collections even if Steam still lists them or a shortcut is recreated. When available, the Hide dialog can also delete the Steam shortcut, request a Steam uninstall, or open the Epic Games Launcher for uninstalling.
- Go to **Settings → Library → Hidden games** to restore an individual game or every hidden game.

### XMB

- Console columns use transparent wireframe PNGs where available, with a glow on the selected console. Consoles without a matching PNG still show their usual covers.

### Game icons

- Save a **Game icon** through **Set images** to update the desktop sidebar immediately, including every visible collection entry for that game.
- SteamBoy sets a non-Steam shortcut's icon through Steam. For native Steam games, it also saves a copy to the active account's Steam grid folder. The Steam client may continue to display the publisher's icon for those games.

### Discord Rich Presence

- Use the **Discord Rich Presence** switch under **Settings → System**. It starts off and uses SteamBoy’s built-in application ID when switched on.
- Existing custom IDs stay active until Rich Presence is turned off. Enabling it again uses SteamBoy's built-in ID.

## 0.1.7

### Desktop library

- Enable Desktop mode under **Settings → System**. It starts off and remembers your choice.
- SteamBoy switches to a resizable window in Desktop mode. Turning Desktop mode off restores your previous fullscreen preference.
- Select a game in the sidebar to see its artwork, description, playtime, screenshots, trailers, and launch or management actions in the right pane.
- Console groups appear first, followed by other collections and an **Uncategorized** section. Games can appear in each collection they belong to.
- Click a collection heading to expand or collapse it. Right-click a heading for **Collapse all** and **Expand all**.
- Search reveals matching games in collapsed sections. Clearing the search restores the collection layout you had before searching.
- Game rows show their Steam or custom icons when available, with cover thumbnails as a fallback.

### Launcher and settings

- Use SteamBoy’s updated buttons, focus indicators, and dialog styling in Standard and XMB.
- Open **Settings → System → Discord Rich Presence** and enter your Discord application ID to show the game you are playing. The feature starts off.
- Return to the selected game after a play session with improved launch and return transitions.

### Release notes

- The first time you open a new version, SteamBoy shows its release notes. Dismiss the panel with the button, Escape, or your controller to hide it for that version.

## 0.1.6

- Play Wallpaper Engine scene and web wallpapers live inside SteamBoy. Press **A** on **Use live scene** or **Use live wallpaper** in the picker.
- Choose **Top**, **Center**, or **Bottom** under **Settings → Wallpaper & trailers → Wallpaper alignment**. The setting applies to images, videos, and live wallpapers and is saved across restarts.
- Show one picker entry for duplicate Steam Workshop downloads, backups, and bundled copies. Distinct wallpapers with the same title remain available.
