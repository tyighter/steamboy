# Game action checks

Run from the project root on Windows with the .NET 10 Desktop SDK:

```powershell
dotnet run --project tests/SteamBoy.GameActionsSmoke -c Release
```

Uses synthetic Steam manifests and process logs under `.build/game-actions-test`, plus a temporary test window. Does not launch games or start any Steam installation. Checks missing/partial/completed installs, download progress, paused state, shortcut handling, installation URI, pre-existing processes, process exit and PID reuse, exact shortcut identity, Resume labels, and resuming an existing window while a session is already tracked.

Also checks live-progress snapshot changes, indeterminate fallback, and install handoff transitions for destination selection, licenses, completion, errors, cancellation, and unavailable live data.
