# Try SteamBoy on Windows

1. Install the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) if needed.
2. Extract the entire ZIP to a folder you can write to.
3. Open desktop Steam and sign in to the account you want to use.
4. Run **SteamBoy.exe** and follow the setup screen.

SteamBoy discovers your Steam libraries, existing shortcuts, collections, and cached artwork. If you switch Steam accounts, refresh the library with F5. To browse additional artwork from SteamGridDB, add your own API key through **Settings → System → Steam and artwork setup**. The shortcut import folder is optional.

Under **Settings → Console collections**, enable **No Steam logos on console covers** to use the alternate artwork where available. Use **Console collection names** to set the labels in SteamBoy. A rename keeps the collection's games and routes future imports to that same collection.

SteamBoy checks GitHub for updates when it starts. When an update is available, use the **Update available** button above **Quit SteamBoy** in Settings. You can also open **Settings → System → Updates and recovery** to check again, install an update, or restore the previous version. SteamBoy asks before installing and restarting.

SteamBoy stores preferences and downloaded artwork beside the app under `library-data`. Keep that folder when upgrading your own installation. Report the steps to reproduce a problem and your SteamBoy version.
