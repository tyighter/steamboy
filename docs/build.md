# Build SteamBoy

Use Windows x64 and the .NET 10 SDK. From the repository root, run the following in PowerShell.

```powershell
./tools/Build-PublicRelease.ps1
```

The script restores the project, publishes the launcher, and creates a ZIP in `.build/public-release`. It verifies the bundled yt-dlp executable against a pinned SHA-256 checksum and checks the ZIP input against a file allowlist. See the [playtest guide](playtest.md) for installation and first-run setup.

The `src` directory contains the launcher, `tests` contains the smoke tests, and `assets` contains the resources used by the build. See [architecture](architecture.md) for project structure. Third-party notices ship in the Windows ZIP under `licenses`.

The public ZIP includes the pinned Windows Python runtime and hash-locked avatar packages, so players do not need to install Python or download dependencies. The first build downloads the runtime into `.build/avatar-python-cache` and the wheels into its `wheels` folder. Later builds can reuse this cache offline. The build verifies the archive and package hashes before bundling them. On Windows, test a freshly extracted package with `./tests/AvatarModSetup/Run.ps1 -PackageRoot <extracted-folder>`.
