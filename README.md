# Deniable — procedural cyberpunk city

A first-person game set in Kaivon, an endless, procedurally generated cyberpunk city that
stacks from a deep undercity up to skyscraper crowns. This repo currently holds the
**gray-box prototype**: walk or fly through a generated city of roads, tunnels, highways,
buildings and catwalks to see whether the generator makes a place worth exploring.

## Getting started

1. Install **Godot 4.7 or newer, .NET edition** (the plain build cannot run C#).
2. Install the **.NET 8 SDK** (or newer).
3. Install Git LFS once per machine: `git lfs install`.
4. Open `game/project.godot` in Godot and press **F5**.

If your Godot version is not 4.7.2, change the version in the first line of
`game/Deniable.csproj` (`Godot.NET.Sdk/4.7.2`) to match your editor.

### Controls

| Key | Action |
| --- | --- |
| WASD | Move |
| Mouse | Look |
| Shift | Sprint (3× speed when flying) |
| Space | Jump, or fly up in noclip |
| Ctrl | Fly down in noclip |
| N | Toggle noclip |
| Esc | Pause menu (resume, mouse sensitivity, start menu, quit) |
| F3 | Toggle the debug readout |
| F12 | Save a report screenshot to `Desktop/Deniable Reports` |

The game opens on a start menu with a world seed (letters and digits; the same seed always
makes the same city). To skip the menu while developing, set **Skip Menu With Seed** on the
`Main` node in the editor.

## Making a tester build

Push a version tag and GitHub builds the Windows zip and attaches it to a release:

```
git tag v0.1
git push origin v0.1
```

A few minutes later the zip is on the repository's **Releases** page (a pre-release), with
`READ ME FIRST.txt` (from `docs/testing/`) inside. Download it and share it with testers.
To try a build without making a release, run **Actions > Tester build > Run workflow**;
the zip is attached to that run instead.

To export by hand instead: in Godot, **Editor > Manage Export Templates > Download and
Install** once, then **Project > Export > Windows Desktop > Export Project**.

## Layout

```
game/                          Godot project: scenes, scripts, assets
  scripts/WorldStreamer.cs     loads and frees chunks around the player
  scripts/ChunkMeshBuilder.cs  gray-box blocks -> meshes + collision
  scripts/PlayerController.cs  first-person walk + noclip
  scripts/ui/                  start menu, pause menu, report key, settings
  export_presets.cfg           Windows export (used by .github/workflows/release.yml)
src/Deniable.Generation/       engine-free city generator (no Godot types)
  Core/                        blocks, geometry, hashing, random streams, noise, config
  World/                       districts, terrain, ground mesh, roads and canals
  City/                        the column pipeline: streets, canals, lots, buildings, parking,
                               catwalks, entrances, and shared shapes and street furniture
  Places/                      places to find: plazas, markets, yards, construction sites, ...
  Megastructures/              hive blocks, corporate megastructures, ruins, landmarks
tests/Deniable.Generation.Tests/  determinism, layout and feature tests (one file per area)
docs/                          design notes
```

The generator lives outside the Godot project on purpose: it can be tested in
milliseconds without the editor, and it can later run on a headless co-op server.

## Running the tests

```
dotnet run --project tests/Deniable.Generation.Tests
```

The runner has no package dependencies and exits non-zero on failure. GitHub Actions
runs it on every push and pull request.

## How the city is generated

The world is split into 64 m chunks, and each chunk into 32 m vertical **bands**
(band -1 is the undercity, band 0 starts at street level). Each chunk column is planned
connections first, then cut into bands:

1. **Infrastructure:** the ground first: smooth hills from seeded noise, never below street
   level (y = 0), as a mesh with a point every 2 m. Then a road network built from three
   jittered lattices:
   - **local streets** (72 m spacing): district rules decide how far intersections
     wander, how often streets are missing or diagonal, and how much they bow, so corp
     cores come out as rough grids and the Slag as a tangle; the whole grid also bends
     gently over long distances
   - **arterials** (288 m): wide, sweeping roads that cut across districts
   - **highways** (768 m): long elevated curves on pillars, riding about 30 m above the
     ground and never dead-ending

   Streets follow the smooth shape of the hills (so crossing streets always meet at the
   same height), as slabs with sidewalks and a round pad at every intersection, with the
   ground just under the sidewalks.
2. **Massing:** lots line both sides of every street, facing it, with a second row
   behind the frontage that fills block interiors. Lots shrink to clear roads; where
   lots compete for ground, arterial frontage beats side streets, which beat back lots.
   Each lot gets a building whose height and shape come from its district: setback
   towers and ziggurats in Corp Core, slabs on pilotis and gallery blocks in Residential,
   shophouses with awnings and neon in Market, sawtooth sheds in fenced yards in
   Industrial, ruins and shanties in the Slag. On a slope a building stands on the highest
   ground under it, with its foundation exposed on the downhill side. Some lots become
   parking: surface lots and walkable garages, level with the sidewalk at the front, dug
   into the hill behind or raised on a foundation, inside concrete retaining walls.
   Others become places to find: plazas with monuments or fountains, market halls and
   night markets, construction sites you can climb, container yards, junkyards, truck
   depots, substations, sports cages, gardens, shrines, camps, and hidden courtyards
   behind the street reached through passages under the buildings in front. Bigger than
   any lot, megastructures span several blocks: hive blocks in Residential, slabs 12 to 22
   floors high and up to 180 m long, straight, curved or bent, raised on rows of piers and
   girders over the streets, with railed galleries on every floor and a separate stair tower
   bridged to them. Corp Core is littered with corporate ones on their own plazas: stepped
   headquarters, truncated pyramids, bundles of towers, and gateways bridging a street. The
   Slag has ruined towers in a wood. Rarer still, landmarks to navigate by take whole
   superblocks (the local streets there are left out): broadcast towers, arenas, power
   stations, a colossus, crashed skyliners. The game draws them from 1.5 km away as
   silhouettes with their lights, past the loaded chunks and the fog. Canals run through
   the waterfront quarters in place of some streets, sunk between concrete walls with
   towpath quays, steps, lamps and moored boats, under thin bridges where streets cross;
   their dark water ripples and reflects the city's lights.
3. **Connectors:** catwalks and skybridges between nearby buildings, and undercity
   entrances (sealed for now): concrete stairwell pits dug into open ground beside
   sidewalks, one at the best spot in each 160 m region
4. Vertical access, the undercity itself, module fill, dressing and reachability
   validation come next

Every decision is derived from the world seed and coordinates, so any machine builds
the same city without talking to its neighbors.
