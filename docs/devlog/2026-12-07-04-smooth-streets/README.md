# 04: Smooth streets

**Working on:** after terrain went in, roads and ground looked choppy in-game.

**Causes:**
- Each street dropped its own square pad at an intersection, turned to its own angle, so
  junctions looked like jagged stars.
- Sloped road pieces sat on flat-bottomed blocks, so climbing streets looked like
  staircases from the side.
- A side street crossing an arterial mid-block took its height from different
  intersections, so the two met at different heights.
- The ground under roads was cut in 8 m squares, leaving pits and ledges.

**Fix:**
- Street height became a function of position (one smooth surface), so streets always
  agree where they meet.
- Roads became tilted slabs of even thickness, with sidewalks.
- Each intersection got one round (16-sided) pad.
- Ground cells shrank to 4 m and meet the street, and terrace ramps were lengthened to
  stay walkable.

**Problem along the way:** the first round pads were built from overlapping rotated squares,
which stick out like gear teeth.

**Fix for that:** eight thin strips, which cover exactly a 16-sided polygon.

| Image | What it shows |
| --- | --- |
| ![](before-choppy-roads-ingame.png) | In-game: jagged star-shaped junction, stair-stepped road edges, pits beside the road |
| ![](during-gear-shaped-pads-render.png) | Offline render mid-fix: streets smooth, but junction pads shaped like gears |
| ![](after-smooth-streets-render.png) | Offline render after the fix: smooth streets with sidewalks, round junctions and cul-de-sacs, 8 m terrace ramps (amber) |
