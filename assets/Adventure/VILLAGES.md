# Adventure towns

Each game has one front door. The game order determines which lot it occupies.
The collection ID determines the scenery, even when the collections are reordered.
Recenthaven always uses the orchard. The special collection buildings, rooms and
Gamesmasters still take precedence over the regional defaults.

| Games | Plan |
| --- | --- |
| 0-5 | Cottages on a narrow dirt road with a short branch for the fourth and fifth homes |
| 6-9 | Staggered streets, with the lot spacing and plazas chosen for the region |
| 10-19 | A cobbled high street with a market square and side streets |
| 20+ | Paved commercial blocks with two adjoining shopfronts per block, shorter distances between streets and more blocks across as the collection grows |

The same door and street coordinates drive game entry, fast travel, decoration
placement and road rendering. Block depth is measured in 30-unit tiles. Keep
the town map above the first junction and the east and west exits clear.

## Art

Run `node tools/AdventureArt.mjs` from the project root to rebuild the six
`village-*.png` sheets. The compiler uses integer pixel coordinates, seeded
variation and Node's built-in zlib. It runs only when authoring the sheets.
SteamBoy loads the bundled assets directly. Portraits use the existing
`gamesmaster-towns-v3.png` with three additional mantle palettes. The
standing sprites use `village-keepers.png`. The player avatar is independent.

## Regression checks

Run `dotnet run --project tests/SteamBoy.VisualRegression -- --adventure-towns`
from the project root. This exercises door entry, street and bridge clearance
and growth thresholds across all five regions. It saves views under
`.build/visual-regression/town-*.png` using the fixture library.
