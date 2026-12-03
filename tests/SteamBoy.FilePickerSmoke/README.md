# File picker and wallpaper playback checks

Run from the project root on Windows with the .NET 10 Desktop SDK:

```powershell
dotnet run --project tests/SteamBoy.FilePickerSmoke -c Release
```

Uses generated fixtures and isolated preferences under `.build/file-picker-runtime`. Checks controller navigation, persisted default folders, the project shortcut, image preview dimensions, supported file filtering, wallpaper MP4 selection, folder selection, wallpaper playback preferences, stable per-session video choice, random start bounds, audio opt-in, and silent Wallpaper Engine recordings. Saves `.build/file-picker.png` for review. Does not change real Steam artwork or wallpaper preferences.
