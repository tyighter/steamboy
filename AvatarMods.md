# Install an avatar mod

1. Extract the full Windows ZIP into a folder you can write to. Keep the tools folder next to SteamBoy.exe. Install 64-bit Python 3.11 with pip and the Windows Python launcher.
2. Save a 360sona avatar in SteamBoy. In **Select Avatar**, press **X** to set it as Main. A PNG portrait alone has no 3D model.
3. Close the game and back up your saves and existing mods. In **Settings > Avatar mods**, select **Install mod** beside the game. Confirm the detected folder or browse to the folder described below. Only select a trusted installation. Some games run their own conversion tools.
4. Choose **Download Python packages and install the mod**. First setup needs internet access. SteamBoy uses pip to install the required packages in its own library-data/runtime/avatar-tools folder. TotK can also request wardrobe thumbnails from 360sona using Edge or Chrome.
5. Wait for **Installed** before launching the game. **Update mods** rebuilds installed mods with the Main Avatar and assigned outfits. Saving an avatar also refreshes applicable installed mods. Use **Reinstall** to change folders or repeat setup.

The builders use your own game files and avatar exports. The download includes no ROMs, game dumps, prepared player models, or avatar profiles. Model fit varies by outfit. These mods are experimental.

## Supported Windows installations

| Game | Select this folder | After building |
| --- | --- | --- |
| Super Mario 64 (Ghostship) | Folder with Ghostship.exe and sm64.o2r | Enable SteamBoy Avatar.o2r in Ghostship if needed. |
| Pokémon Diamond (uDPRE) | Folder with uDPRE.exe and udpre/state/config.json. Configure a valid game dump first. | Enable Steamboy - Stock Proportions in uDPRE and convert. The Dechibified option requires its installed files and Luminescent Platinum. Enable only one variant. |
| Tears of the Kingdom Recomp | Recomp root with game/romfs/index.json, game/romfs/romfs.bin and Textures2K_Patcher/txtg.py. Designed for the 1.4.3 game data. | Choose one of Steamboy Link, Steamboy Transmog or Steamboy Link Total. Use the outfit rows in SteamBoy for Link Total. Keep extra disk space for conversion and backups. |
| Super Smash Bros. Ultimate (OpenSmash) | OpenSmash root with build/ssbu.exe, the vanilla archive configuration, the bundled Python environment, fighter SDK and its Windows C++ build tools. | Only the tested 13.0.5 executable with the archive overlay is supported. The installer checks the executable hash. Other builds and live ARCropolis are unsupported. Export other avatar slots to include them. |

## Troubleshooting

If setup fails, check that the selected folder is writable and that the game is closed. Check the SteamBoy log for setup errors and avatar-mod-update.log in the avatar runtime folder for builder output. Windows may prevent downloaded PowerShell scripts from running. Verify the release source and check the ZIP's Windows properties before extraction. Keep your existing backups when updating SteamBoy.
