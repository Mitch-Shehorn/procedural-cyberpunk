# Deniable: notes for AI assistants

First-person procedural cyberpunk city in Godot 4 (.NET, C#). The current goal is a
gray-box prototype: an endless, dense, multi-level city that is fun to walk through.
See README.md for setup and docs/design.md for the design direction.

## Layout and boundaries

- `src/Deniable.Generation/`: the city generator. **No Godot types here, ever.** It must
  build and test without the Godot SDK, and may later run on a headless co-op server.
  One folder per area; `CityGenerator` is a partial class spread over them, one file per feature:
  - `Core/`: blocks and block kinds, geometry (`Obb2`, `Rect2`, `GeometryMath`), hashing and salts, `Rng`,
    noise, caches, spatial index, config, seeds.
  - `World/`: what the city is planned on, from coordinates alone: districts, the heightfield and terrain
    map, the ground mesh builder, the road network (`Roads.cs`) and canals (`Roads.Canals.cs`).
  - `City/`: the column pipeline. `CityGenerator.cs` (column planning, band clipping), `.Infrastructure.cs`
    (ground, streets, highways), `.Canals.cs` (canal geometry, basins, bridges), `.Lots.cs` (lot field,
    conflict rule), `.Buildings.cs` (building forms), `.Parking.cs`, `.Walls.cs` (retaining walls),
    `.Connectors.cs` (catwalks), `Entrances.cs`, `ColumnPlan.cs` (the plan records). Shared helpers:
    `.Shapes.cs` (boxes in a frame, `Add`, `Stand`, draped slabs, paving, shared styles) and `.Furniture.cs`
    (lamps, benches, planters, trees, railings with a gap, stairs and stair cores).
  - `Places/`: `CityGenerator.Places.cs` (planning, passages, the builder switch), then a file per family:
    `.Plazas`, `.Markets`, `.Yards`, `.Construction`, `.Shrines`, `.Courtyards`, `.Recreation`, `.Camps`.
  - `Megastructures/`: `Megastructures.cs` (regions, caching, building in pieces), `.Hive.cs`, `.Corp.cs`,
    `.Ruins.cs`, `Landmarks.cs` (planning) and `Landmarks.Kinds.cs`.
  A new feature gets its own file in the folder it belongs to; a helper used by more than one feature goes
  in `.Shapes.cs` or `.Furniture.cs`.
- `game/`: the Godot project. Scripts turn generator output into nodes, meshes and
  collision; they hold no generation rules.
- `tests/Deniable.Generation.Tests/`: a dependency-free test runner, one file per test class. Add a public
  static method marked `[Test]` and it is picked up automatically.

## Determinism rules (co-op depends on these)

- Every world decision derives from `WorldSeed` and coordinates through
  `DeterministicHash` and `Rng`. Never use `System.Random`, `System.HashCode`,
  `Guid`, time, or iteration order of hash-based collections to shape the world.
- `Rng` is a struct: pass it on as `ref Rng` (a copy replays the same numbers, so helpers called in a loop
  would all come out alike). A local function that draws takes it as a `ref` parameter too.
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
- Ground: `Heightfield` is the natural surface (pure noise, eased into 0..64 m by `SoftClamp` so
  it has no creases; at most about 20° steep, so all of it is walkable). Streets are draped over
  it exactly (`RoadNetwork.StreetHeight` is the heightfield), so crossing and meeting streets
  always agree. The ground runs `TerrainMap.GroundDrop` (8 cm) under it, 5 cm under the
  sidewalks: a curb the player walks up. It is not blocks but a mesh per column
  (`GroundBuilder`, `ColumnPlan.Ground`): a point every `GroundGridSpacing` (2 m), within a
  centimeter of the surface, smooth normals from the surface, dead-flat cells merged. Each
  triangle belongs to the band holding its lowest point, never below band 0.
  - Holes: whatever is dug in (parking lots, stairwell pits) is cut out of every column's ground
    it reaches, exactly (triangles clipped, pieces kept in their triangle's plane), and ringed
    by a `RetainingWall` (`AddRetainingWall`) whose top follows the ground outside, with a
    parapet where the ground outside stands 0.3 m or more above or below the floor inside.
  - Covers: cells wholly inside a building's footprint are left out; buildings reach
    `FoundationDepth` below the lowest ground along their edges, so no gap shows.
  - Holes and covers come from the lot field (`UseOf`: what each lot became, decided from the
    lot alone and cached with its verdict) and the entrances, never from a neighbor's output.
  - Areas and turns are measured from a nearby point, never from products of world coordinates: thousands
    of meters out, rounding swallowed a small piece's whole area and dropped it, leaving holes in the ground.
  - Written without value tuples of vectors or tuple swaps: the optimizing .NET 8 JIT corrupted
    a `Vector3` swapped inside a tuple there, at random (only with full optimization). Tests
    and tools that compare runs should also run with `DOTNET_TieredCompilation=0`.
  - `TerrainMap` also keeps the 4 m site cells (`TerrainCellSize`) that undercity entrances
    are laid out on, and which of them street paving touches (`IsPaved`).
- Stairs (`AddStairs`): about 20 cm risers drawn as solid steps (`Stairs`, drawn but not
  solid) over a smooth slope people actually walk on (`EntranceStairs`: solid but never
  drawn), since the player cannot climb steps; optional side walls (`StairWall`). The slope is
  shifted half a tread toward the foot so the steps stay within half a riser of it. Garage ramps
  (`GarageRamp`) stay smooth and drawn, for cars, with low side walls. (Terrace stairs and their
  `Ramp` kind are gone with the terraces.) Highways have their own height surface
  (`RoadNetwork.HighwayHeight`: 30 m above the ground averaged over a wide cross).
- Sloped surfaces are `Block.Rise` shapes: wedges (stairs and ramps, flat
  underneath) and draped slabs (`RampRise.PerCorner`: each top corner at its own height,
  the underside `Thickness` below). `Block.TopAt` / `BottomAt` give every corner's heights; the
  mesh builder uses them, splitting tops into triangles (0, 1, 2) and (0, 2, 3). Sloped
  shapes are never cut at band boundaries; they belong to the band holding their base.
- Every paved surface (roads, sidewalks, junction pads, highway decks and their
  junction pads) is draped over its height surface in tiles of at most 8 m, split further
  where the surface curves until each tile is within 4 mm of it (`AddDraped`). Overlapping
  paving therefore agrees within about a centimeter, and the layers stay apart: roads 2 cm
  above the surface, sidewalks 3 cm below, the ground 8 cm below. `PavingTests` checks this.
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
  and railed over the ramp arriving from below, out to the edge: a ramp's outer wall is the
  garage's edge where it runs (no deck strip beside it), and the deck parapets break for it;
  the ramp stops at its walls' inner faces, and pillars (0.5 m) stand 5 cm in from every outer
  face and off the parapet breaks; `ParkingTests` checks every garage can be climbed.
  The ground deck is level with the sidewalk at the middle of the lot's front (the driveway), so
  the street may climb at most 5% along the front; behind it the lot is dug up to 8 m into the
  hill or raised up to 5 m on a foundation. The whole lot is cut out of the ground and walled.
- Districts look different (`CityGenerator.Buildings.cs`): each builds its own `BuildingForm`s.
  Corp Core: setback towers (podium, shaft, crown, masts, billboards) and ziggurats behind
  concrete forecourts. Residential: slabs on pilotis (open underneath, a stair core at one
  end) and gallery blocks with balcony bands. Market: shophouses with an awning (3 m over the
  highest sidewalk under it), a lit fascia and blade signs. Industrial: sawtooth sheds at the
  back of fenced yards with containers or tanks, chimney stacks. Slag: ruins (broken walls,
  rubble) and shanties (shacks with lanes between). `PlanBuilding` decides a lot's building
  from the lot alone (cached with its verdict, like parking), including `BuildingMass.Base`,
  the part solid at ground level: the ground is left out only under that. Catwalks attach only
  below `SolidTop` (podiums, not the shafts above), never out of a street face hung with
  galleries, awnings or signs, which only frontage buildings get, and never over a place other
  than a courtyard or a shrine; nothing a form adds stands
  on a road, and over a sidewalk only awnings, signs and galleries reach, 2.5 m up or more.
  Heights still come from the old stream (`Salt.Buildings`); shapes from `Salt.BuildingForm`.
- Places (`Places/`): a surviving lot may become a place to find instead of a
  building (`LotUse.Place`, a `PlaceSite` planned from the lot alone on `Salt.Places` and cached with
  its verdict; `ColumnPlan.Places`). Big places stand on frontage slots laid out big for them in
  `AddLots` (`PlaceSlot`, their own random stream; `DistrictProfile.PlaceChance` and sizes); a place
  slot wins a tie against any other lot of its rank. Small ones take lots the open-lot roll left
  empty. Corp Core: plazas, construction sites. Residential: construction sites, plazas, shrines,
  sports cages, community gardens. Market: market halls, night markets, shrines. Industrial:
  container yards with a gantry crane, junkyards, truck depots, substations, construction sites.
  Slag: junkyards, camps, market halls, shrines. A place that does not fit (too small, too steep)
  falls back to another, or the lot gets a building. Everything a place adds stays on its lot
  (`PlaceTests`).
  - Variants (`PlaceSite.Variant`, its own roll on `Salt.Places`; `EveryVariantAppears`): plazas
    have a monument (obelisk, twisted slab stack, giant statue or corporate monolith), a
    fountain basin with water, a grove, or (Corp Core) a giant screen; market halls a
    pitched, sawtooth or lantern roof; construction sites are a frame or a pit (`PlaceSite.Hole`,
    dug out of the ground and walled like a parking lot, open toward the street, with stairs
    down); shrines a gate and house, a pagoda, a statue, or (the Slag) scrap; courtyards a tree, an
    altar, a hoop or a noodle stand. Kinds with one version have variant 0.
  - Courtyards: back lots in Residential, Market and the Slag (`IsCourtyard`), reached through a
    3.2 m passage through the ground floor of the frontage building in front (`BuildingMass.Passage`,
    `CutPassage`: its walls split either side and bridged at 3.6 m, anything else in the way taken
    out, paved and lit). Front and back lots know each other (`LotCandidate.Partner`, `PartnerOf`)
    and decide without a cycle: a courtyard asks only whether its frontage lot survives and is not
    parking, a place slot or open ground; the frontage building asks whether its partner is a courtyard.
  - Sports cages stand only where the ground falls 1.2 m or less (`SportsCageRelief`): the court is level
    at the highest ground, on a `RetainingWall` base, with steps up from the gate where it stands above
    the ground there (`SportsCourtsAreLevel`).
  - Construction sites: a ground floor slab with steps up from the gate, floors every 4 m on columns,
    switchback stairs at one end (each slab holed and railed over the flight arriving from below;
    20 cm risers on 25 cm treads), column stubs on top, a tower crane behind, hoardings with lit ads.
    With the hive blocks' stair towers, the only buildings people can climb so far (`ConstructionSitesCanBeClimbed`).
  - Paving lies 1 cm under the natural surface (`PavingLift`): over the ground, under every street layer.
  - Anything hung over a walkway is at least 2 m up (the player is 1.8 m tall); tree crowns start
    2.1 m over the ground and stay on their lot.
- Megastructures (`Megastructures/`): structures bigger than a lot, planned per 256 m region
  (`MegaRegionSize`) from the region alone on `Salt.Megastructures`, so every column asking gets the
  same plan (`MegastructuresNear`, cached by region; their blocks cached by id). A column adds the
  blocks centered in it (`AddMegastructures`); long blocks are built in pieces of at most 24 m so
  each column owns the part over it. A region holds several, planned in turn, each clear of the zones of
  those before it (`MegastructuresIn`: a hive, then corporate ones, then ruins). The first kind is the
  **hive block** (Residential, chance 0.8 per region whose middle is Residential): a slab 14 to 18 m deep and 110 to 180 m long, straight,
  curved or bent, 12 to 22 floors of 4 m, floors stepping with the ground per segment, laid along the
  nearest local street or square to it (`StreetHeadingNear`). It stands on two rows of blade piers
  (`LayHiveLegs`, planned with the hive: about every 6.5 m, a leg that would stand on a street or its
  sidewalk slides up to 6 m along its row, else is left out), a beam along each row and a deeper girder
  where legs stand more than 12 m apart (beams and girders are `Ledge`, drawn from below; `Column` is
  not). `BestHiveWindow` keeps the longest run of segments, at least 90 m, that no row spans more
  than `HiveMaxSpan` (34 m) or overhangs more than 10 m; up to 16 tries per region. Underside at least
  `HiveClearance` (9.5 m) over the highest ground under each segment, so girders clear streets by 7 m. Galleries (1.6 m, railed) on both faces of
  every floor, balcony fins on one; roof parapets, tanks, plant rooms, masts, a lit sign; billboards
  and pipes on the gable ends. Bends get bevel pieces like the roads (none where the bend would
  open less than a few centimeters). Where it fits clear of the streets, a separate stair tower
  stands 5 m off one face (`AddStairCore`, shared with construction sites), joined by bridges every
  third floor and at the roof (`IsBridgeLevel`), with steps up from the ground.
  `Megastructure.Zones` (the slab, its galleries and an 8 m margin, per segment) are kept clear:
  lots there are never laid out (`LotsAlong`; a lot whose partner went stands alone), site cells there
  are not free (no undercity entrances) and catwalks do not cross them. `MegastructureTests` check
  frequency, street clearance, leg spans, nothing built underneath, and that every tower can be climbed.
  - Corporate megastructures (`Megastructures.Corp.cs`, `Salt.Corporate`): up to four tries per region, each
    a kind: an OCP-style headquarters (`CorpTower`: lobby, then tiers widening upward), a FIESP-style
    truncated pyramid (`CorpPyramid`: floors stepping in 0.5 to 1.5 m front and back), a Sears-style
    `TowerBundle` (podium, grid of tubes ending at different heights) on a site found by `PlanSite`: a
    spot over the district's ground, moved to the middle of the room between the streets either way
    (measured in 2 m steps), as big as that room allows, deep side where there is more room, faced toward
    the nearest street (`Site`'s local +Y). They stand on a plaza (`AddCorpPlaza`): level at the highest
    ground (`Level`), a `RetainingWall` base, steps across the front, stone paving, planters, lamps, a lit
    pylon. The `Gateway` takes a Corp Core street instead: two towers clear of its sidewalks (`Parts`
    0 and 1, roofs in `Tops`) and a bridge block between them (`Parts[2]`, `SpanBottom` at least 12 m over
    the street). Corporate buildings use finishes (`GlassFinish`, `BronzeFinish`, `StoneFinish`: building
    styles 4 to 6, which the renderer colors its own way).
  - Ruins (`Megastructures.Ruins.cs`, `Salt.Ruins`, the Slag, chance 0.6 per region): one or two
    `RuinedTowers`, each 3 × 3 shafts broken at different heights, one side fallen further; bare columns,
    hanging slabs, rubble and trees on the ledges, rubble and a wood on the ground.
  - `MegastructureTests` also check a couple of every kind wherever they stand for shared faces, floating
    and hanging blocks, street clearance and steps up to raised plazas (the general tests cover only the
    ground round the origin), and that Corp Core has at least 8 per km².
  - Landmarks (`Landmarks.cs`, `.Kinds.cs`, `Salt.Landmarks`): at most one per 768 m region
    (`LandmarkRegionSize`, chance 0.85, kept inside it), returned by `LandmarksNear` and also by
    `MegastructuresNear`, so lots, entrances, catwalks and other megastructures keep out of their ground
    (megastructures are planned clear of them). The first try landing in a district with landmarks settles
    the kind (`LandmarkKinds`); later tries stay within 150 m of it, in any district that suits the kind
    (`LandmarkFits`). Each is squared to the nearest arterial (`ArterialHeadingNear`), centered in the room
    between arterials and highways (`Room`), and must fit it with `StreetClaimMargin` to spare, mostly over
    suitable ground, not too steep (`HeightRange`: the heightfield, since the terrain map reads streets).
    Kinds: `BroadcastTower` (Corp Core, Residential), `Arena` (Residential, Market; walk in through its
    gates), `PowerStation` (Industrial), `Colossus` (Market), `Skyliner` (Slag). **Superblocks:** local
    streets whose straight node-to-node line passes within `StreetClaimMargin` of a landmark's site are
    left out (`RoadNetwork.LocalBlocked`, asked while planning each local street). A landmark's plan
    reads only districts, the heightfield, arterials and highways, never local streets or canals (which
    give way to landmarks the same way), so there is no cycle; keep it that way. `LandmarksKeepTheStreetsOut` checks no paving crosses a site.
  - A column builds only the megastructures whose zones come within 16 m of it (`AddMegastructures`);
    `MegastructureBlocks` hands out a megastructure's blocks (the game's landmark layer uses it).
- Canals (`RoadNetwork.Canal`, `CanalsNear`: `RoadClass.Canal` edges planned from coordinates on
  `Salt.Canals`; geometry in `CityGenerator.Canals.cs`): a canal takes a local street's lattice edge (the
  street there is left out) where its line's roll (`CanalLineChance`) and the waterfront noise
  (threshold by district) allow, off high ground, away from arterials (its ends well away) and landmarks.
  Two candidates meeting at a node at less than 55° would leave a thin spit between tall walls: the weaker (by its own
  roll) is left out (`TooSharp`, decided from candidates only, `CanalCandidate`, so there is no cycle).
  Water 9 to 15 m wide (`CanalWaterHalf`), `CanalDepth` deep, at a level `CanalDrop` under the lowest
  ground along it (floored to a meter); a 2.4 m quay each side `CanalQuayRise` (0.9 m) over the water,
  then a 0.6 m wall whose top follows the ground, railed; promenade paving and lamps along the top.
  A node only one canal reaches is its terminus: the canal stops short of the streets there
  (`TerminusRetreat`) and ends in a wall, and the streets meet as usual (`RoadNetwork.IsCanalNode` counts
  two canals or more). Other nodes are straight joints (exactly two canals, same level and width, turn
  0.45 rad or less: the pieces end on the node, their walls and parapets on the inside of the bend stop where they meet
  the other canal's, and the outside is filled by a wedge per band, `JointBand`/`AddCanalJoint`; they share their
  crossings) or basins: walled squares at the lowest level meeting (so no quay is lower than their water), turned to
  whichever canal (or halfway between two) needs the smallest square, and big enough that every canal,
  however slanted, passes out through the side it faces (`BasinYaws`, `BasinHalf`). Canals run on into
  a basin to where their edges leave it (`ExitDistance`), so no ground is left between (a trim longer
  than a segment carries on into the next); each opening is cut where its canal crosses the side, and
  a higher canal holds its water back with a weir across its own end (`AddCanalWeirs`), from the basin's floor to
  just over the canal's water. Which piece is a canal's first or last is asked of the shape (`IsFirst`, `IsLast`),
  never assumed to be on the end segments: a trim may take a whole segment. Out of the square a piece's quays (in four
  strips, so a slanted end steps finely), walls and parapets stop where their lines leave it (`PieceEnds`/`CanalEnds`).
  Inside, `BasinChannels` says where each canal's channel runs. Where three canals or more meet, each runs on past the
  node as far as the widest other canal reaches, and each canal's walls run on into the square while there is water
  beside them and until they reach another channel, meeting the next canal's in a corner. Where two meet, like a
  mitered pipe, each runs to the line halving the angle between them (`Split`, `ToMiter`): walls meet on it (on the
  outside of the bend each band reaches just past it), and a short wall on it closes the step where the widths differ.
  Quays run on round the corners at the basin's level. The corners behind are filled solid to the ground in half-meter
  cells (`AddBasinCorners`). The square's own parapets stand only where there is water inside them and stop at the
  canals' wall bands; its opening strips reach 5 cm out of it (a side's local +Y is inward). Boats and steps keep out of basins; promenades and lamps out of any canal ground. Steps up a canal wall end on a
  landing level with the wall's top (`CanalLanding`, the parapet open beside it), railed on its open sides, with a
  handrail up the flight; drain pipes keep off the flights.
  Streets meet canals at nodes: one that runs straight on across (`RunsOnAcross`) is a bridge
  (`ThinStreetsOverCanals`: paving over canal ground 1 m thick; `AddBridges`: a soffit and railings
  following the street piece by piece wherever its slab reaches canal ground; the railings run along each edge of
  the deck over canal ground except where another street or a junction's pad carries on from it (streets as laid,
  square-ended: a round end would take in the pad), across the outside of each bend, and round a pad's rim where no
  street leaves it, judged from streets queried well beyond the column; street slabs have no underside, so soffits
  also close the outside of bends and every pad over the water (3 cm wider and longer than the slab, a centimeter up
  into it, `SoffitLift`, so the slab's sides never lie in theirs: `BridgeSoffitsKeepOffTheSlabsSides`); a crossing
  counts only where its street's own segment reaches over the canal piece (`CanalCrossing.From`/`To`), so streets meeting
  at a dead end's node lower no walls; the walls under it drop below the slab
  and their parapets break); any other is cut back until clear (`StopShortOfCanals`). Tests judge "in a
  canal" by `CanalGroundNear` (the ground actually dug), not by the canal's centerline. Canal ends keep well clear of arterials, so no street
  ever meets an arterial over a canal. Canal ground is cut out of the ground mesh and kept clear by lots, entrances, highway pillars,
  hives and corporate sites. `Water` is drawn, not solid, and rests on its bed. `CanalTests`.
- Lots keep clear of every street's sidewalks, crossing streets included (`ClearOfRoads`:
  half width plus setback); a blocked lot first gets shallower, then narrower, keeping one end
  flush with its neighbor.
- Ground cover (`GroundCoverAt`, `GroundMesh.Covers`): concrete in Corp Core, grass worn to dirt
  in Residential, pavers and dirt in Market, gravel in Industrial, rubble and dirt in the Slag;
  Industrial lots are big (30 to 56 m along the street, 22 to 26 deep, meeting back to back
  across a block) for warehouse-sized sheds (9 to 15 m to the eaves);
  the renderer blends their colors between ground points.
- Streets by district: Market streets are 6 m lanes paved for people (`Lane`, 1.5 cm under roads,
  so a road junction covers a lane running into it instead of fighting it for the same plane:
  two kinds never share a surface height); arterials and
  Corp Core streets get planted medians (`AddMedians`), broken around every junction, including
  streets ending on them in a T. Like road pieces, median strips end at their joints, with a bevel
  piece on the outside of each bend (`MediansBendWithoutGaps`).
- `Block.Style` picks a variant: a shade for buildings (or a corporate finish, 4 to 6), a color for signs, awnings, shacks,
  containers, wrecks, stalls and machines; paving (concrete, stone, tile, brick, dirt, court),
  monuments (concrete, bronze, red lacquer, dark roof), trees (trunk, two greens), cranes (yellow,
  orange) and roofs (metal, rusted) have a few each. The mesh builder keys materials by kind, district (buildings) and style; buildings
  light their windows per district (`Facade`: cold and bright in Corp Core, neon in Market,
  sodium in Industrial, mostly dark in the Slag).
- Intersections get one 16-sided pad each (eight strips, see `AddRoundPad`), deduplicated
  per junction point; streets meeting there computed that point identically.
- Generation runs in stages, connections first: infrastructure, massing, connectors,
  then (planned) module fill, dressing, validation. Keep new work inside that order.
- Nothing floats: every block touches the ground or another block (`NothingFloats`); hang lights
  and signs on rods. Kinds drawn without an underside (`BlockKinds.RestsOnGround`, in the
  generator so tests can see it) must stand on the ground or on another block
  (`NothingRestingHangsInTheAir`): anything that can hang or be seen from below needs another kind.
- Gray-box output is a list of `Block`s: boxes (plus wedge ramps) turned by `Yaw`
  around their center. `Obb2` is the matching 2D footprint; `Block.Footprint` and
  `Obb2.Corners()` are the single source of truth for rotation, and the mesh builder
  uses them rather than redoing the math. New block kinds need a color in
  `ChunkMeshBuilder.ColorFor` (unknown kinds render magenta). Kinds that always rest on the ground or on
  paving (`BlockKinds.RestsOnGround`) get no underside, drawn or solid; a new kind that
  can be seen from below must stay out of that list.
- No two materials share a face: faces of different kinds or styles that face the same way
  never lie in one plane where they overlap, or they flicker (z-fighting). Set a detail a few
  centimeters in or out instead of flush. `SurfaceTests` checks this (paving is layered on
  purpose and checked by `PavingTests`, and its sides are tile joints); measure such distances
  between the faces, not from the world origin, where float error is centimeters.
- Enum values in `BlockKind` and salts in `DeterministicHash.Salt` are append-only.

## Game shell

- `Main` shows `StartMenu` (seed text, `WorldSeeds.FromText`: letters and digits, case
  ignored), then builds a session (player, streamer, `LandmarkLayer`, HUD, `PauseMenu`, `Reporter`)
  and frees it on the way back.
- Collision is the drawn triangles, except the sides of draped paving tiles (`ChunkMeshBuilder.IsPavingTile`:
  roads, sidewalks, lanes, paving, highway decks), which are only joints and curbs of a few centimeters and,
  collidable from both sides, could catch the player; only their tops collide.
- Water uses its own shader (`ChunkMeshBuilder.WaterShader`: near black, glossy, rippled in world space);
  the environment (`Main.BuildEnvironment`) has screen-space reflections and a little glow for it.
- `LandmarkLayer` draws landmarks within 1.5 km past the loaded chunks: their big blocks as
  unshaded, fog-free silhouettes (darker than the fog, shrunk up to 25 cm so they hide inside the
  real chunks once loaded) and their high lights in their colors. Planning and building arrays run
  on a background task with the layer's own `CityGenerator`; the main thread only makes meshes. A
  landmark wholly inside the loaded radius is hidden. `FindSpawnPoint` starts players on level ground, downtown if possible.
- The version comes from `application/config/version` in `project.godot` ("dev" locally);
  `.github/workflows/release.yml` stamps the tag there and exports the Windows zip with
  `docs/testing/READ ME FIRST.txt`. `tests.yml` also compiles the game scripts against the
  real Godot SDK.

## Commands

- Tests: `dotnet run --project tests/Deniable.Generation.Tests` (optionally `-- "Name|Other"`:
  only tests whose class or method name contains one of those)
- The Godot project builds from the editor (or `dotnet build game/Deniable.sln`
  with the Godot .NET SDK available).

## Known gaps / next steps

- Undercity entrances exist (`Entrances.cs`) but lead nowhere yet: sealed doors. Each
  160 m region picks its best street-side spot for a stairwell: a concrete pit dug 4 m into
  open ground beside a sidewalk (`PitHole`), walled with a parapet on three sides. Their cells
  are reserved: no buildings or pillars. The undercity proper (tunnels at fixed depth below
  y = 0) should start behind these doors. Hillside portals (doors in terrace walls) went with
  the terraces; doors in tall retaining walls could bring them back.
- More vertical interest, planned: streets that climb more gently than the hills, running
  through concrete cuttings and over embankments (retaining walls along them); terraced
  plazas with stairs on steep open ground.
- Planned next for roads: arterial tunnels through steep hills (keep a gentle grade, bore
  through, portals at both ends); streets passing under buildings; later megastructures
  with roads through them. Catwalks could link to garage decks (they avoid garages now).
- Megastructures, planned next: walkable corporate ones (stairs to podium roofs and terraces), roads
  running through megastructures, more kinds from the references in docs/design.md.
- Planned next: vertical access (stair towers, doors, shafts) together with the undercity;
  then highway interchanges with on-ramps.
- Places are gray boxes too: dressing (props, real signs, lights) will replace them. Next phase:
  canal tunnels under hills and megastructures, locks at the weirs. Landmarks could become climbable (the tower's pod, the
  arena's stands); local streets end at a landmark's superblock (no ring road round it yet).
- Buildings are solid (garages, construction sites and hive towers aside): most catwalks and rooftops are only reachable in noclip. Next:
  external stair towers and doors (vertical cores), then the validation pass.
- Chunks are built on worker threads (`WorldStreamer`): each worker owns a `CityGenerator`
  (they are not thread-safe) and builds a whole column's wanted bands into plain mesh
  arrays (`ChunkMeshBuilder.Prepare`); the main thread only makes nodes
  (`ChunkMeshBuilder.Instantiate`) within a per-frame budget. Keep engine calls out of
  `Prepare`. Workers duplicate each other's caches; share read-only road and lot data
  between them if memory or cold-start time becomes a problem.
- Large worlds will need floating-origin shifting to avoid float precision jitter.
- Deep undercity (subway, band -2 and below) is not generated yet.
