# Deniable: notes for AI assistants

First-person procedural cyberpunk city in Godot 4 (.NET, C#). The current goal is a
gray-box prototype: an endless, dense, multi-level city that is fun to walk through.
See README.md for setup and docs/design.md for the design direction.

## Layout and boundaries

- `src/Deniable.Generation/`: the city generator. **No Godot types here, ever.** It must
  build and test without the Godot SDK, and may later run on a headless co-op server.
  `CityGenerator` is split by stage: `CityGenerator.cs` (column planning, band clipping),
  `.Infrastructure.cs` (terrain, streets, highways), `.Lots.cs` (lot field, conflict rule,
  buildings), `.Parking.cs` (surface lots, garages), `.Connectors.cs` (catwalks, terrace
  ramps) and `Entrances.cs`.
- `game/`: the Godot project. Scripts turn generator output into nodes, meshes and
  collision; they hold no generation rules.
- `tests/Deniable.Generation.Tests/`: a dependency-free test runner. Add a public
  static method marked `[Test]` and it is picked up automatically.

## Determinism rules (co-op depends on these)

- Every world decision derives from `WorldSeed` and coordinates through
  `DeterministicHash` and `Rng`. Never use `System.Random`, `System.HashCode`,
  `Guid`, time, or iteration order of hash-based collections to shape the world.
- Give each independent decision its own salt in `DeterministicHash.Salt`. Append new
  salts; never renumber existing ones.
- A generation stage must not read neighboring chunks' generated output. Features that
  span chunks (roads, highways, future megastructures) are decided from coordinates
  alone, so each chunk can build its own slice.
- Ownership: a column builds the road pieces whose midpoints and the buildings whose
  centers fall inside it (half-open `Rect2.Contains`). Owned geometry may hang over
  into neighbors; it is never built twice.
- Cross-border decisions (two lots competing for the same ground) are worked out from
  inputs that depend only on the competitors, never on which column asks. The lot field
  (`CityGenerator.Lots.cs`) is keyed by world position, not by column: lot candidates per
  street, candidates and free terrain cells per chunk-sized block, and each lot's conflict
  verdict per lot id. The conflict rule runs `ConflictRounds` (odd) rounds over direct
  rivals; raising it costs time but needs no other change.
- Caches must never change results: everything cached is a pure function of its key.
  They are `BoundedCache`s (two generations, so whatever is near the player stays cached).
  Tests check this by generating in different orders and with differently warmed caches.
- `HashIsStableAcrossRuns` holds a golden value. If it fails, the hash changed and
  every seed now makes a different city: treat that as save-breaking.

## Conventions

- Units are meters. Y is up. Ground never drops below y = 0 (the lowlands); hills rise
  to 64 m. The undercity will live at fixed depths below 0.
- Chunk = 64 m square (X, Z); band = 32 m tall (Y). `ChunkCoord.Y` is the band index.
- Real-world scale is the reference: a floor is 4 m, window bays 3 m (`Facade`), local
  streets 7 to 14 m curb to curb by district, arterials 22 m, highway decks 26 m, sidewalks
  3 m, local blocks about 72 m. The player walks at 4 m/s, sprints at 7.5, sees 60 degrees
  vertically (about 90 across 16:9). Faster movement or a wider view makes the city look
  like a model, so check scale with these settings before changing dimensions.
- Terrain: `Heightfield` is the natural ground (pure noise, eased into 0..64 m by
  `SoftClamp` so it has no creases: paving cannot follow a crease); `TerrainMap` is the built
  ground of 4 m cells, each flat at a 4 m terrace level, computed a chunk-sized block at a
  time. Street height is a function of position alone (`RoadNetwork.StreetHeight`, the
  smooth unterraced ground), so crossing and meeting streets always agree. Cells under a
  street or its sidewalks become paved verges, draped just under the sidewalk
  (`TerrainMap.VergeDrop`), so the ground slopes with the street instead of stepping;
  terrain yields to streets, never the other way round. Verge cells wholly under one piece of a street's own paving,
  with paved cells all round, are `Hidden` and not built; flat ground cells of one height are
  merged into larger boxes (`AddTerrain`). A ground cell squeezed between
  paving and higher ground, or boxed in by paving, is paved too (`TerrainMap.CloseGaps`,
  worked out with a margin around each block so blocks agree); otherwise it showed as a
  square pit beside the street.
- Stairs (`AddStairs`): about 20 cm risers drawn as solid steps (`Stairs`, drawn but not
  solid) with side walls (`StairWall`), over a smooth slope people actually walk on (`Ramp`
  for terrace stairs, `EntranceStairs` for stairwells: solid but never drawn), since the
  player cannot climb steps. The slope is shifted half a tread toward the foot so the steps
  stay within half a riser of it. Garage ramps (`GarageRamp`) stay smooth and drawn, for cars,
  with low side walls.
- Terrace stairs go only in the middle of straight terrace walls (the cells either side face
  the same wall), with level open ground two cells deep at both ends and no highway pillar
  spot near the stairs or their ends; along each wall only the best-scoring spot within 5
  cells either way gets one (`AddTerraceRamps`, `RampScore`). Highways have their own height surface
  (`RoadNetwork.HighwayHeight`: 30 m above the ground averaged over a wide cross).
- Sloped surfaces are `Block.Rise` shapes: wedges (terrace ramps and stairs, flat
  underneath) and draped slabs (`RampRise.PerCorner`: each top corner at its own height,
  the underside `Thickness` below). `Block.TopAt` / `BottomAt` give every corner's heights; the
  mesh builder uses them, splitting tops into triangles (0, 1, 2) and (0, 2, 3). Sloped
  shapes are never cut at band boundaries; they belong to the band holding their base.
- Every paved surface (roads, sidewalks, verges, junction pads, highway decks and their
  junction pads) is draped over its height surface in tiles of at most 8 m, split further
  where the surface curves until each tile is within 4 mm of it (`AddDraped`). Overlapping
  paving therefore agrees within about a centimeter, and the layers stay apart: roads 2 cm
  above the surface, sidewalks 3 cm below, verges 6 cm below. `PavingTests` checks this.
- Road pieces end exactly at their joints (no end extension); the outside of each bend is
  filled by a bevel piece (`Obb2.Joint`), so nothing overlaps or pokes out along a curve.
- Local streets never stop beside an arterial (`RoadNetwork.MeetArterial`): a dead end
  (judged from which lattice streets exist, never from their adjusted shapes) is cut back to
  an arterial it crossed within 40 m, or runs on straight into one ahead (met at 35° or
  more), or turns to meet one beside it; either way it ends on the arterial's centerline,
  a T junction. Remaining dead ends are deliberate cul-de-sacs.
- Parking (`CityGenerator.Parking.cs`): a surviving lot may become a surface lot or a
  walkable garage instead of a building (own salt, decided per lot; district profiles set
  the chances, garages mostly on arterial frontage). Garages stand only on garage-sized
  frontage slots (30 to 38 m wide, laid out in `AddLots` on their own random stream). They
  are decks 3.2 m apart joined by switchback ramps (`GarageRamp`), with a 7 m turning bay at
  each end and the two ramp lanes a car's turning circle (6 m radius) apart, each deck holed
  and railed over the ramp arriving from below; `ParkingTests` checks every garage can be climbed. Parking stands on lots spanning
  at most one terrace and clears the street paving under its front edge by at most 10 cm.
- Intersections get one 16-sided pad each (eight strips, see `AddRoundPad`), deduplicated
  per junction point; streets meeting there computed that point identically.
- Generation runs in stages, connections first: infrastructure, massing, connectors,
  then (planned) module fill, dressing, validation. Keep new work inside that order.
- Gray-box output is a list of `Block`s: boxes (plus wedge ramps) turned by `Yaw`
  around their center. `Obb2` is the matching 2D footprint; `Block.Footprint` and
  `Obb2.Corners()` are the single source of truth for rotation, and the mesh builder
  uses them rather than redoing the math. New block kinds need a color in
  `ChunkMeshBuilder.ColorFor` (unknown kinds render magenta). Kinds that always rest on the ground or on
  paving (`ChunkMeshBuilder.RestsOnGround`) get no underside, drawn or solid; a new kind that
  can be seen from below must stay out of that list.
- Enum values in `BlockKind` and salts in `DeterministicHash.Salt` are append-only.

## Game shell

- `Main` shows `StartMenu` (seed text, `WorldSeeds.FromText`: letters and digits, case
  ignored), then builds a session (player, streamer, HUD, `PauseMenu`, `Reporter`) and frees
  it on the way back. `FindSpawnPoint` starts players on level ground, downtown if possible.
- The version comes from `application/config/version` in `project.godot` ("dev" locally);
  `.github/workflows/release.yml` stamps the tag there and exports the Windows zip with
  `docs/testing/READ ME FIRST.txt`. `tests.yml` also compiles the game scripts against the
  real Godot SDK.

## Commands

- Tests: `dotnet run --project tests/Deniable.Generation.Tests`
- The Godot project builds from the editor (or `dotnet build game/Deniable.sln`
  with the Godot .NET SDK available).

## Known gaps / next steps

- Undercity entrances exist (`Entrances.cs`) but lead nowhere yet: sealed doors. Each
  160 m region picks its best street-side spot: a hillside portal (a door in a terrace
  wall reachable on the level from the street; rare, since frontage buildings cover most
  such walls) or a stairwell (a pit dug one terrace into open ground beside a verge).
  Their cells are reserved: no buildings, terrace ramps or pillars. The undercity proper
  (tunnels at fixed depth below y = 0) should start behind these doors.
- Planned next for roads: arterial tunnels through steep hills (keep a gentle grade, bore
  through, portals at both ends); streets passing under buildings; later megastructures
  with roads through them. Catwalks could link to garage decks (they avoid garages now).
- Planned next: vertical access (stair towers, doors, shafts) together with the undercity;
  then highway interchanges with on-ramps.
- Buildings are solid (garages aside): catwalks and rooftops are only reachable in noclip. Next:
  external stair towers and doors (vertical cores), then the validation pass.
- Chunks are built on worker threads (`WorldStreamer`): each worker owns a `CityGenerator`
  (they are not thread-safe) and builds a whole column's wanted bands into plain mesh
  arrays (`ChunkMeshBuilder.Prepare`); the main thread only makes nodes
  (`ChunkMeshBuilder.Instantiate`) within a per-frame budget. Keep engine calls out of
  `Prepare`. Workers duplicate each other's caches; share read-only road and lot data
  between them if memory or cold-start time becomes a problem.
- Large worlds will need floating-origin shifting to avoid float precision jitter.
- Deep undercity (subway, band -2 and below) is not generated yet.
