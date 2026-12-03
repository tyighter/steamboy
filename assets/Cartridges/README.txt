Cartridge templates
===================

Put cartridge PNGs here. SteamBoy reads these project files before its bundled copies; refresh or restart after adding a template.

3DS collections (also Nintendo 3DS) use 3ds.png.
GBC collections (also Game Boy Color) use gbc.png when available. Until then, games keep their ordinary boxes.

Game labels always use the horizontal artwork configured in Steam.

The 3DS label opening is already fitted in layout.json. The GBC entry automatically finds a green placeholder opening like the one in 3ds.png. If your GBC image uses a different layout, set its Bounds in layout.json to [left / image width, top / image height, label width / image width, label height / image height]. Points optionally describes the label outline within those bounds, from 0 to 1. Leave the outside of the cartridge transparent.
PS5 collections (also PlayStation 5 / Sony PlayStation 5) use PS5.png. Its fitted green printable area uses Steam horizontal artwork. Add assets/Collection Covers/ps5.png for a custom collection image; Steam poster collages are used while it is absent.

PS1 / PlayStation / Sony PlayStation 1 / PSX collections use ps1.png.
PS2 / PlayStation 2 / Sony PlayStation 2 collections use ps2.png.
Place disc templates in assets/Cartridges and collection images in assets/Collection Covers using those filenames. Disc centers, rims and holes follow the PNG; green printable regions use Steam horizontal artwork while template logos remain visible. Both disc templates are also available in the asset workbench. A missing collection cover falls back to Steam poster artwork.
