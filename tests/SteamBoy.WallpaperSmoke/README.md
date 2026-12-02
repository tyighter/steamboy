# Wallpaper controls checks

Run from the project root on Windows with the .NET 10 Desktop SDK:

```powershell
dotnet run --project tests/SteamBoy.WallpaperSmoke -c Release
```

Uses a synthetic Wallpaper Engine project under `.build`; does not launch Wallpaper Engine or record anything. Checks controller color presets, hue/saturation/brightness adjustments, apply/cancel, hex validation, locale-independent RGB export, toggle defaults, slider steps, numeric choices, and removal of generated XMB waves. Saves `.build/wallpaper-color-picker.png` for visual review.

Also checks conditional visibility expressions and literal JSON command formatting for Wallpaper Engine's RAW property interface.

Checks custom-background mode selection, saved wallpaper preferences, preconfigured recording projects, asset copying, source preservation, and separate renderer identities for different colors.
