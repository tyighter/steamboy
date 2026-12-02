# Details controls checks

Run from the project root on Windows with the .NET 10 Desktop SDK and the local Steam library/cache:

```powershell
dotnet run --project tests/SteamBoy.DetailsSmoke -c Release
node tests/SteamBoy.DetailsSmoke/check-commands.cjs
```

Uses isolated preferences under `.build/details-buttons-runtime`. Checks the unchanged total tile footprint, square utility buttons, controller navigation, management submenus, Fix Match, and pending membership changes. Saves `.build/details-buttons.png` and `.build/details-management.png`. The Node check executes generated commands against mocked Steam objects; no Steam collections, artwork, or installations are changed.
