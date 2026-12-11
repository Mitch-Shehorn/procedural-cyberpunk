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
- Raised on legs over the streets: two rows of blade piers about every 6.5 m, a beam along each row,
  and a deeper girder where the legs stand apart to let a street through. Its underside is at least
  9.5 m over the ground and lit between the rows. (The first version had much thinner support;
  see the play test below.)
- A railed gallery along both faces of every floor; on one face, fins every 6 m make them balconies.
  The roof has parapets, water tanks, plant rooms, masts and a lit sign on posts; the gable ends have
  billboards and pipes.
- Where it fits clear of the streets, a separate stair tower 5 m off one face (after Balfron Tower).
  It has switchback flights to every level, the same stair core the construction sites use, and
  bridges to the galleries every third floor and to the roof, with steps up from the ground.
  You can walk from the street onto the roof.

![Under a hive: the colonnade of legs, beams and lights](hive-underside-render.png)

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

**What the play test found:**

![Too few legs for a building that size](before-hive-legs-ingame.png)

- **Not enough structure.** The legs were 1.6 m posts about 9 m apart, and any leg that would have
  stood on a street was simply left out. A hive at a random angle often ran along a street, so one
  row lost most of its legs, and slabs 60 to 90 m tall stood on a handful of posts. Now:
  - The legs are blade piers (1.8 by 2.4 m) about every 6.5 m, with a beam along each row under the
    body.
  - A leg that would stand on a street or its sidewalk slides along its row, up to 6 m, until it is
    clear, so legs gather at both edges of every street the hive crosses.
  - A deeper girder (2.4 m) carries the beam over the street between them.
  - Hives are laid along the nearest local street or square to it, so their rows run between the
    streets and cross them.
  - Where a row would still span more than 34 m (the widest arterial with its sidewalks), or an end
    reaches more than 10 m past its last leg, the hive is cut back to the longest stretch the legs
    carry (at least 90 m), or that try is dropped.
  - Underside clearance rose from 7.5 to 9.5 m so the girders still clear the street by 7 m.

![After: legs gathered at the street edges with a girder over the street, and a hive from above](after-hive-legs-render.png)

![A sloping court](before-sloped-court-ingame.png)

- **Sloping basketball courts.** The court paint followed the ground like every other place. A cage's
  court is now level at the highest ground under it, on a concrete base walled where the ground falls
  away. Where the base stands above the ground at the gate there are steps up and a railing along its
  front. Cages go only where the ground falls 1.2 m or less across the lot.

![After: a level court on its base, steps up from the gate](after-level-court-render.png)

**How often:** across three seeds, 5 to 10 hives in 4.2 km² (more where Residential is large), about
half with a stair tower.

**Tests:** `MegastructureTests` check that hives are semi-common and stand mostly over Residential,
that along each row no span is over 34 m and no end overhangs more than 10 m,
that nothing of a hive over a street is lower than 7 m and no leg stands on one, that no building,
parking or place is under one, and that every tower can be climbed: a flight between each pair of
levels with headroom and somewhere to stand at both ends, and no holes along each bridge. With legs
let onto the streets or bridges cut short, the tests fail. `SportsCourtsAreLevel` checks every court
is flat and above the ground under it, with steps where it is raised; with the old court, it fails.

**Cost:** about 2% more triangles per column. Planning hives (up to 16 tries per 256 m region) adds
about 1 ms per column to a cold start, on the worker threads; steady build times and the worst frame
are unchanged.

**Next:** the corporate megastructures for Corp Core (an OCP-style HQ, a truncated pyramid, tower
bundles, blocks straddling a road), then ruined megablocks in the Slag: done in
[22](../2026-12-10-22-corporate-megastructures/).
