# 13: Terrain cutouts and terrace ramps

**Working on:** square holes and trenches in the ground beside streets, and orange terrace
ramps piling up around them.

**Causes:**
- **Cutouts:** streets and their verges follow the smooth ground, but the ground beside
  them is cut into flat 4 m terraces. A ground cell squeezed between the paving and a
  higher terrace, or boxed in by paving, was left up to a terrace below both: a square pit
  or a one-cell trench. A sample of about 0.25 km² had 16 pits, 322 trenches and about 200
  boxed-in cells, every one of them beside a street.
- **Ramps:** every open cell at the foot of a terrace step had a 75% chance of a ramp, so
  ramps crowded every wall, wrapped around small blocks and met at corners. About 94% sat
  within 12 m of another ramp.

**Fix:**
- A ground cell squeezed between paving and higher ground, or boxed in by paving, is paved
  too, following the same surface as the street beside it, so it meets that paving flush.
  The same sample now has no pits and no trenches.
- Terrace ramps go only in the middle of straight terrace walls at least 12 m long, never at
  corners or around small blocks, and along each wall only the best spot within 20 m either
  way gets one.

**Lesson:** a check that looks at neighboring cells has to be worked out with a margin
around each chunk-sized block, so that two blocks agree on the cells along their shared
edge.

| Image | What it shows |
| --- | --- |
| ![](before-square-cutout-1-ingame.png) | In-game: square pits beside a street |
| ![](before-square-cutout-2-ingame.png) | In-game: stepped trenches between the street and the terraces |
| ![](before-square-cutout-3-ingame.png) | In-game: a single square hole in the paving |
| ![](before-ramp-clutter-1-ingame.png) | In-game: ramps crowding around a small block |
| ![](before-ramp-clutter-2-ingame.png) | In-game: ramps meeting at a corner |
| ![](before-ramp-clutter-render.png) | Offline render of the worst cluster before |
| ![](after-spaced-ramps-render.png) | The same spot after: a few ramps spaced along straight walls |
