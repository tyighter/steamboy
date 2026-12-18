# Try SteamBoy on Windows

1. Install the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) if needed.
2. Extract the entire ZIP to a folder you can write to.
3. Open desktop Steam and sign in to the account you want to use.
4. Run **SteamBoy.exe** and follow the setup screen.

Press **Menu/Start** or **F3** to search a fullscreen theme. Type a title, then press **Menu/Start** or **Enter** to browse matching covers. Press **A** to open game details, **Down** to return to the keyboard, or **B** to go back. Right-click a game on the home screen or press **L3** to manage it.

To use the windowed library, enable **Desktop mode** under **Settings → System**. Click a collection arrow to expand its sidebar list, or click the collection name to browse its cover grid. Select a game in either view to see its details. Right-click a collection heading to expand or collapse all sections. The top-right gear opens Desktop mode settings.

SteamBoy discovers your Steam libraries, existing shortcuts, collections, and cached artwork. If you switch Steam accounts, refresh the library with F5. To browse additional artwork from SteamGridDB, add your own API key through **Settings → System → Steam and artwork setup**. The shortcut import folder is optional.

Under **Settings → Console collections**, enable **No Steam logos on console covers** to use the alternate artwork where available. Use **Console collection names** to set the labels in SteamBoy. A rename keeps the collection's games and routes future imports to that same collection.

SteamBoy checks GitHub for updates when it starts. When an update is available, use the **Update available** button above **Quit SteamBoy** in Settings. You can also open **Settings → System → Updates and recovery** to check again, install an update, or restore the previous version. SteamBoy asks before installing and restarting.

SteamBoy stores preferences and downloaded artwork beside the app under `library-data`. Keep that folder when upgrading your own installation. Report the steps to reproduce a problem and your SteamBoy version.

## Replace PNG artwork

Next to `SteamBoy.exe`, copy the PNG you want to replace from `assets` to the same relative location under `assets/overrides`. For example, replace `assets/Collection Covers/Gamecube.png` by placing your version at `assets/overrides/Collection Covers/Gamecube.png`. Restart SteamBoy to load it. Remove the override to restore the supplied image.

The same layout works for `no steam logos`, `overlays`, `Cartridges`, `Workbench`, and `Adventure`. Keep the original filename. For cover templates, preserve the transparent areas and the template’s artwork and ESRB placeholder colors so SteamBoy can still crop the cover into the opening. Keep the original canvas size and layout for cartridge templates and sprite sheets. SteamBoy’s in-app updater leaves the `assets/overrides` folder alone.
