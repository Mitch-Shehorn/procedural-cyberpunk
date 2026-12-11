# 21: Megastructures: hive blocks

**Working on:** megastructures, to break up the monotony of a city made of one building per lot.
Mitch shared a dozen references (listed in [docs/design.md](../../design.md#megastructures-references)):
the OCP tower, Balfron Tower, Regent International's curved housing block, Kowloon-style balcony
facades, FIESP, a road-straddling block in Moscow. The plan he chose: corporate megastructures
littering Corp Core later, and hive blocks, semi-common in Residential, first. Walkable about as much
as the rest of the city: no interiors, but stairs, balconies, hand rails and signs.

![Hive blocks: a bent hive from above, a curved one stepping up a hill, a stair tower from the
street, and a tower's bridges (offline renders)](hive-blocks-render.png)

**Hive blocks:**
- A slab 14 to 18 m deep and 110 to 180 m long, 12 to 22 floors high: straight, curved (after
  Regent International) or bent once. Each segment's floors step with the ground under it, so a
  hive on a hill steps up it.
- Raised on legs over the streets, its underside at least 7.5 m over the ground and lit along its
  length. Legs stand only where they clear the streets, so a hive spans whole streets.
- A railed gallery along both faces of every floor; on one face, fins every 6 m make them balconies.
  The roof has parapets, water tanks, plant rooms, masts and a lit sign on posts; the gable ends have
  billboards and pipes.
- Where it fits clear of the streets, a separate stair tower 5 m off one face (after Balfron Tower).
  It has switchback flights to every level, the same stair core the construction sites use, and
  bridges to the galleries every third floor and to the roof, with steps up from the ground.
  You can walk from the street onto the roof.

![Under a hive: legs, lights, and the street running on](hive-underside-render.png)

**How it fits the generator:** a megastructure is planned for each 256 m region from the region
alone, so every column that asks gets the same plan. Its ground is kept clear: lots reaching under
it are never laid out, no undercity entrances or catwalks go there. Its blocks are built once and
handed out by ownership; long ones are cut into pieces of at most 24 m, so the part over a column
streams in with that column.

**What went wrong on the way:**
- **Gallery bevels at near-straight bends.** A bent hive's straight run is several segments in a
  line. Between them the bevel pieces shrank to slivers a few millimeters wide, and two slivers of
  different materials lay in one plane: they would flicker. Bends that open by less than a few
  centimeters now get no bevel, and the gallery's bevel starts just inside the body's.
- **Balcony fins inside a bend** reached into the next segment's body, their tops level with its
  roof. They now stop where the railings do.
- **Roof tanks "hanging in the air".** The body was one 180 m block, owned by the column at its
  middle, so the test found no roof under tanks three columns away. Cutting long blocks into pieces
  fixed that, and also means a hive no longer appears only once the column at its middle streams in.

**How often:** across three seeds, 6 to 15 hives in 4.2 km² (more where Residential is large), about
half with a stair tower.

**Tests:** `MegastructureTests` check that hives are semi-common and stand mostly over Residential,
that nothing of a hive over a street is lower than 7 m and no leg stands on one, that no building,
parking or place is under one, and that every tower can be climbed: a flight between each pair of
levels with headroom and somewhere to stand at both ends, and no holes along each bridge. With legs
let onto the streets or bridges cut short, the tests fail.

**Cost:** about 2% more triangles per column, the same build time per column, no change to the
worst frame.

**Next:** the corporate megastructures for Corp Core (an OCP-style HQ, a truncated pyramid, tower
bundles, blocks straddling a road), then ruined megablocks in the Slag.
