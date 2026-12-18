# Install an avatar mod

1. Extract the full Windows ZIP into a folder you can write to. Keep the tools folder next to SteamBoy.exe. SteamBoy’s Windows ZIP includes its own Python runtime. No separate Python installation or admin access is needed.
2. Save a 360sona avatar in SteamBoy. In **Select Avatar**, press **X** to set it as Main. A PNG portrait alone has no 3D model.
3. Close the game and back up your saves and existing mods. In **Settings > Avatar > Avatar mods**, select **Install mod** beside the game. Confirm the detected folder or choose **Browse** and select the game folder described below. In the controller picker, **A** opens a folder and **X** uses the current folder. Only select a trusted installation. Some games run their own conversion tools.
4. Choose **Set up SteamBoy’s tools and install the mod**. SteamBoy sets up the bundled runtime and packages offline in its own avatar-tools folder on first use. It does not modify system Python or PATH. TotK can also request wardrobe thumbnails from 360sona using Edge or Chrome.
5. Wait for **Installed** before launching the game. **Update mods** rebuilds installed mods with the Main Avatar and assigned outfits. Saving an avatar also refreshes applicable installed mods. Use **Reinstall** to change folders or repeat setup.

The builders use your own game files and avatar exports. The download includes no ROMs, game dumps, prepared player models, or avatar profiles. Model fit varies by outfit. These mods are experimental.

## Supported Windows installations

| Game | Select this folder | After building |
| --- | --- | --- |
| Pokémon FireRed (FullDex) | Folder containing Pokemon Fulldex.exe and an unmodified English FireRed 1.0 (BPRE) in roms, roms/GBA, or the main folder. | Launch the FireRed shortcut through SteamBoy. See the separate save behaviour below. |
| Super Mario 64 (Ghostship) | Folder with Ghostship.exe and sm64.o2r | Enable SteamBoy Avatar.o2r in Ghostship if needed. |
| Pokémon Diamond (uDPRE) | Folder with uDPRE.exe and udpre/state/config.json. Configure a valid game dump first. | Enable Steamboy - Stock Proportions in uDPRE and convert. The Dechibified option requires its installed files and Luminescent Platinum. Enable only one variant. |
| Tears of the Kingdom Recomp | Recomp root with game/romfs/index.json, game/romfs/romfs.bin and Textures2K_Patcher/txtg.py. Designed for the 1.4.3 game data. | Choose one of Steamboy Link, Steamboy Transmog or Steamboy Link Total. Use the outfit rows in SteamBoy for Link Total. Keep extra disk space for conversion and backups. |
| Super Smash Bros. Ultimate (OpenSmash) | OpenSmash root with build/ssbu.exe, the vanilla archive configuration, the bundled Python environment, fighter SDK and its Windows C++ build tools. | Only the tested 13.0.5 executable with the archive overlay is supported. The installer checks the executable hash. Other builds and live ARCropolis are unsupported. Export other avatar slots to include them. |

## Adventure player

The Adventure theme uses your Main Avatar. Save a 360sona avatar from **Settings > Avatar > Manage** while Adventure is active. SteamBoy exports the model and refreshes your player in the background. Select a different Main Avatar to switch players. Villagers keep their own artwork.

For first-time setup, an older save without a model, or an updated read-only shared avatar, select **Settings > Avatar > Avatar mods > Build sprite**. This builds the selected Main Avatar locally without installing a game mod. SteamBoy unpacks Python, NumPy, and Pillow from the Windows package on first use. A PNG portrait alone cannot supply the model. If the export is missing or invalid, the bundled player remains available.

The exporter writes `horizon-avatar-sprites/adventure.png` next to each exported model. The 64-by-256 RGBA sheet has eight rows clockwise from north. Each row contains four 16-by-32 cells in walking order, with the first cell also used at rest.

## GBA sprites and FireRed

Each saved 360sona model gets walk.png, run.png, front.png and back.png in horizon-avatar-sprites beside its GLB. These are indexed 4-bit PNGs with transparent index zero. The field sheets have eight columns starting south and continuing through southeast, east, northeast, north, northwest, west and southwest. Rows are idle and two steps. The four rear cells are windup, turn, release and idle. The renderer runs locally in the background using Python 3.11 with NumPy and Pillow. Installing FireRed prepares these dependencies and enables model exports for all avatar slots. With no mod installed, enable model export; SteamBoy prepares the sprite packages on the first export.

The Main Avatar controls both player choices. SteamBoy stages a separate copy from the original on save or a change of Main Avatar. On your first FireRed launch from SteamBoy, it places roms/steamboyfr.gba in the selected installation and switches the existing FullDex Steam shortcut from `--game BPRE` to `--rom` with the full path to that copy. The same Steam shortcut and controller layout remain in use. Future launches from Steam also open the modified copy. Launch from SteamBoy after changing avatars to deploy the latest build. To play the original with its original save, select it in FullDex.

FullDex 1.9.3 uses saves/steamboyfr.sav for this copy. SteamBoy seeds it from saves/firered.sav only when the separate save is absent. Progress then stays separate. Never move a save state between versions. Use an in-game save and a fresh boot to see changed sprites. FireRed uses four directions and mirrors side views. Walking, running, trainer portraits and battle throws are replaced. Other actions such as biking, fishing and surfing retain the original poses and share the changed player palette.

## Troubleshooting

If setup fails, check that the selected folder is writable and that the game is closed. Check the SteamBoy log for setup errors and avatar-mod-update.log in the avatar runtime folder for builder output. Windows may prevent downloaded PowerShell scripts from running. Verify the release source and check the ZIP's Windows properties before extraction. Keep your existing backups when updating SteamBoy.
