# Startup checks

Run from the project root on Windows with the .NET 10 Desktop SDK and the local Steam library:

```powershell
dotnet run --project tests/SteamBoy.StartupSmoke -c Release
```

Uses isolated preferences under `.build/startup-runtime` and the project's cached metadata. Checks XMB startup without hidden 3D shelves, lazy Standard shelf creation, resident home reset, and an independent startup-animation dispatcher that continues ticking while the home UI is blocked. The animation-thread check uses a hidden window.
