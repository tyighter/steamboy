# Rendering checks

Run from the project root on Windows with the .NET 10 Desktop SDK:

```powershell
dotnet run --project tests/FakeSteam.RenderingSmoke -c Release
```

The default check runs offscreen. It verifies real cartridge/disc depth, cartridge protection masks, selector stroke inclusion, stable disc centres, and open disc holes using the embedded artwork.

The optional GPU checks briefly show a 400×400 test window and capture that window from the desktop. They verify that the surrounding scene changes while cartridge/disc artwork and selector pixels remain unchanged, including faint selector strokes:

```powershell
dotnet run --project tests/FakeSteam.RenderingSmoke -c Release -- --gpu
dotnet run --project tests/FakeSteam.RenderingSmoke -c Release -- --gpu --disc
dotnet run --project tests/FakeSteam.RenderingSmoke -c Release -- --gpu --overflow
```

Images are saved under `.build/rendering-smoke`. GPU checks use desktop capture because WPF's offscreen bitmap renderer does not execute the shader-model-3 effect.
