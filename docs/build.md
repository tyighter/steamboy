# Build SteamBoy

Use Windows x64 and the .NET 10 SDK. From the repository root, run the following in PowerShell.

```powershell
./tools/Build-PublicRelease.ps1
```

The script restores the project, publishes the launcher, and creates a ZIP in `.build/public-release`. It verifies the bundled yt-dlp executable against a pinned SHA-256 checksum and checks the ZIP input against a file allowlist. See the [playtest guide](playtest.md) for installation and first-run setup.

The `src` directory contains the launcher, `tests` contains the smoke tests, and `assets` contains the resources used by the build. See [architecture](architecture.md) for project structure. Third-party notices ship in the Windows ZIP under `licenses`.
