# 17: Smooth terrain

**Working on:** the ground. It was built from 4 m squares, each flat at a 4 m terrace level,
which looked like Minecraft and left small pits you could get stuck in. The goal: ground as
real as we can make it while staying cheap to draw, keeping hard concrete edges where
something is built into the hill.

**Before and after** (offline renders of the same spot, seed RAINCITY):

![Hillside before and after](before-after-hillside-render.png)

**What changed:**
- **The ground is the natural hill surface**, as one smooth mesh per chunk with a point every
  2 m and smooth shading. Streets already followed that surface exactly, so the ground simply
  runs 8 cm under it: 5 cm under the sidewalks, a curb you walk up. The hills are never
  steeper than about 20°, so all of it is walkable and there are no pits.
- **Parking is dug into the hills.** A parking lot or garage is level with the sidewalk at the
  middle of its front (the driveway), so the street may climb gently along it. Behind that it
  is cut up to 8 m into the hill or stands up to 5 m above falling ground. The whole lot is cut
  out of the ground and ringed by a concrete retaining wall that follows the ground outside,
  with a parapet wherever the ground stands well above or below the deck.
- **Undercity stairwells** are now concrete pits with walls and parapets, cut out of the
  ground the same way.
- **Gone with the terraces:** terrace stairs, the gap-filling beside streets, and the rare
  hillside doors (there are no terrace walls left to put them in).

![Parking before and after](before-after-parking-render.png)

![A garage dug into the hillside, buildings hidden](after-garage-dug-in-render.png)

**Cost:** about the same as before. Dead-flat ground (the lowlands) is merged into large
rectangles, and cells under buildings are left out, so a column has 4155 triangles (seed 1337)
and 3682 (seed 2026), against 4092 and 3537 with the old blocky ground. Generation time per
column is unchanged.

**What went wrong:** the first version gave random results: now and then a ground point came
out with a garbage X coordinate, a different one every run. Only with full optimization, so
only in long runs. The cause was the .NET 8 JIT mishandling a swap of two value tuples
holding `Vector3`s. Rewritten with plain arrays and explicit writes, the output is identical
however the code is compiled; tools that compare runs now also check with
`DOTNET_TieredCompilation=0`.

**Lesson:** when a test fails differently every run with no threads involved, suspect the
compiler before the logic: find the one value that goes wrong and look at what touched it.

**Next for vertical interest:** streets that climb more gently than the hills, through
concrete cuttings and over embankments, and terraced plazas with stairs on steep open ground.
