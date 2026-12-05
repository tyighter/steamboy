# Wallpaper controls checks

Run from the project root on Windows with the .NET 10 Desktop SDK:

```powershell
dotnet run --project tests/SteamBoy.WallpaperSmoke -c Release
```

Uses a synthetic Wallpaper Engine project under `.build`; does not launch Wallpaper Engine or record anything. Checks controller color presets, hue/saturation/brightness adjustments, apply/cancel, hex validation, locale-independent RGB export, toggle defaults, slider steps, numeric choices, and removal of generated XMB waves. Saves `.build/wallpaper-color-picker.png` for visual review.

Checks that Workshop copies, backups and bundled editions appear once while distinct projects with the same title remain available.

To check live capture, run the project with `-- --capture "<path to wallpaper64.exe>" "<path to an animated scene's project.json>"`. Wallpaper Engine must be running on an interactive desktop. The test opens a temporary covered window, checks that the scene supplies changing frames, and closes that window.

Also checks conditional visibility expressions and literal JSON command formatting for Wallpaper Engine's RAW property interface.

Checks custom-background mode selection, saved wallpaper preferences, preconfigured recording projects, asset copying, source preservation, and separate renderer identities for different colors.
