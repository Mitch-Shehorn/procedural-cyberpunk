# 25: Refactor and cleanup

**Working on:** a pass over the whole codebase before the next feature. The goals were to remove stale code,
fix code that only worked by accident, find anything slow, and make features easy to find, add and remove.

![A market hall before (every stall alike) and after the random stream fix (offline renders)](market-hall-before-after.png)

**How it was checked:** an offline tool fingerprints everything generated over 109 columns in three seeds:
every block's exact bits, in order, and every ground triangle. Every step of the reorganization left that
fingerprint unchanged, bit for bit. Only the random stream fix (below) changes the world, and only in its
details: a second fingerprint of the layout alone (buildings, places and their variants, megastructures,
streets) is unchanged by it too.

**Layout:** the generator's 37 files sat in one folder. They are now grouped by area:
- `Core/` holds blocks, geometry, hashing, random streams, noise and config.
- `World/` holds what the city is planned on: districts, terrain, the ground mesh, roads and canals.
- `City/` holds the column pipeline: streets, canals, lots, buildings, parking, catwalks and entrances.
- `Places/` holds places to find, a file per family: plazas, markets, yards, construction sites, shrines,
  courtyards, recreation and camps.
- `Megastructures/` holds hive blocks, corporate megastructures, ruins and landmarks.

Helpers that every builder uses had ended up wherever they were first needed. Boxes in a frame lived in the
parking code, `Add` in the buildings code, draped slabs in the street code, and lamps and trees in the
plazas. They now have homes of their own: `CityGenerator.Shapes.cs` (frames, boxes, draped slabs, paving,
shared styles) and `CityGenerator.Furniture.cs` (lamps, benches, planters, trees, railings, stairs). Two
railing-with-a-gap helpers turned out to be the same, and are now one. The hive block has its own file,
and so does canal planning. The 1,900-line test file is now one file per test class. No file is over
about 700 lines, and the largest are each a single feature.

**Stale code removed:**
- The hillside-portal entrance kind (not built since the terraces went).
- The renderer's handling of three retired block kinds (their enum values stay, so later ones keep their
  numbers).
- Two unused helpers, a parameter that was always zero, and a duplicated integer division.
- A street rule that never fired: it dropped a street meeting an arterial over a canal, after its neighbors
  had already counted it. Canal ends already keep clear of arterials, so the case can't happen.
- Stale comments: the dry fountains, tunnel ramps, and the quay's height.

**The bug that only worked by accident:** `Rng` (the random stream) is a struct, and 44 helpers took it by
value. Called once, that's harmless. Called in a loop, each call replays the same numbers:
- every stall in a market hall had the same colors;
- every tree in a grove had the same shape;
- every segment of a hive block had the same rooftop;
- a shophouse with two blade signs put the second exactly on the first.

They all take `ref Rng` now, and CLAUDE.md says so. With the repeats gone, two hidden overlaps showed up
(the face checks caught both): blade signs now keep to their own share of a front, and stools at
back-to-back tables no longer touch.

**The canal code** (written quickly in the last phase) is now in named steps: walls and parapets, promenade,
outfalls, boats and steps, with one record for the cross-section's measures instead of a dozen loose
numbers.

**Speed:** stage timing showed the generator already in good shape. About 1.4 ms per column when walking
through the city: ground mesh 30%, megastructure planning 15% (once per region, cached), street paving
14%. The one easy win, caching the ground cover noise like the heightfield's, is worth about 1%. The game
side, where workers build mesh arrays and the main thread makes nodes on a time budget, had nothing wasteful.

**Checks:** 81 tests pass in both JIT modes, and the game scripts build.
