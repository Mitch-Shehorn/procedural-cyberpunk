# Deniable: notes for AI assistants

First-person procedural cyberpunk city in Godot 4 (.NET, C#). The current goal is a
gray-box prototype: an endless, dense, multi-level city that is fun to walk through.
See README.md for setup and docs/design.md for the design direction.

## Layout and boundaries

- `src/Deniable.Generation/`: the city generator. **No Godot types here, ever.** It must
  build and test without the Godot SDK, and may later run on a headless co-op server.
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
- Cross-border decisions (two lots competing for the same ground) are recomputed by
  every column that cares, from inputs that depend only on the competitors (cached per
  street, never per column). The lot-conflict rule runs `ConflictRounds` (odd) rounds;
  raising it means widening `InfluenceRadius` to match (see the comments there).
- Caches (columns, road edges, lots per street) must never change results. Tests check
  this by generating in different orders.
- `HashIsStableAcrossRuns` holds a golden value. If it fails, the hash changed and
  every seed now makes a different city: treat that as save-breaking.

## Conventions

- Units are meters. Y is up. Ground never drops below y = 0 (the lowlands); hills rise
  to 64 m. The undercity will live at fixed depths below 0.
- Chunk = 64 m square (X, Z); band = 32 m tall (Y). `ChunkCoord.Y` is the band index.
- Terrain: `Heightfield` is the natural ground (pure noise); `TerrainMap` is the built
  ground of 4 m cells, each flat at a 4 m terrace level, computed a chunk-sized block at a
  time. Street height is a function of position alone (`RoadNetwork.StreetHeight`, the
  smooth unterraced ground), so crossing and meeting streets always agree. Cells under a
  street or its sidewalks become paved verges, draped just under the sidewalk
  (`TerrainMap.VergeDrop`), so the ground slopes with the street instead of stepping;
  terrain yields to streets, never the other way round. Highways have their own height surface
  (`RoadNetwork.HighwayHeight`: 30 m above the ground averaged over a wide cross).
- Sloped surfaces are `Block.Rise` shapes: wedges (terrace ramps, flat underneath), sloped
  slabs (`Thickness` > 0: unused for now), and draped slabs (`RampRise.PerCorner`: each top
  corner at its own height). `Block.TopAt` / `BottomAt` give every corner's heights; the
  mesh builder uses them, splitting tops into triangles (0, 1, 2) and (0, 2, 3). Sloped
  shapes are never cut at band boundaries; they belong to the band holding their base.
- Every paved surface (roads, sidewalks, junction pads, highway decks and their junction
  pads) is draped over its height surface in tiles of at most 8 m, so overlapping pavement
  meets flush wherever roads cross or meet. Sidewalks sit 3 cm below roads, so a sidewalk
  crossing another street stays hidden under its pavement.
- Intersections get one 16-sided pad each (eight strips, see `AddRoundPad`), deduplicated
  per junction point; streets meeting there computed that point identically.
- Generation runs in stages, connections first: infrastructure, massing, connectors,
  then (planned) module fill, dressing, validation. Keep new work inside that order.
- Gray-box output is a list of `Block`s: boxes (plus wedge ramps) turned by `Yaw`
  around their center. `Obb2` is the matching 2D footprint; `Block.Footprint` and
  `Obb2.Corners()` are the single source of truth for rotation, and the mesh builder
  uses them rather than redoing the math. New block kinds need a color in
  `ChunkMeshBuilder.ColorFor` (unknown kinds render magenta).
- Enum values in `BlockKind` and salts in `DeterministicHash.Salt` are append-only.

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
- Planned next: vertical access (stair towers, doors, shafts) together with the undercity;
  then highway interchanges with on-ramps.
- Buildings are solid: catwalks and rooftops are only reachable in noclip. Next:
  external stair towers and doors (vertical cores), then the validation pass.
- Chunk building runs on the main thread; move `BuildChunk` to worker threads
  (one `CityGenerator` per thread) when it starts to hitch.
- Large worlds will need floating-origin shifting to avoid float precision jitter.
- Deep undercity (subway, band -2 and below) is not generated yet.
