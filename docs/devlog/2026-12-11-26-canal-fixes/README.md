# 26: Canal fixes

**Working on:** odd things play-testing turned up along the canals (seed RAINCITY): thin planks of ground floating over
the water, black slabs of water hanging over the quays, walls standing in the canals, and bridge railings wandering
off a curving street.

![A basin before (left) and after (right): from above, and from the lower canal's quay (offline renders)](basin-before-after.png)

**What was wrong, and the fixes:**
- **Ground slivers.** A basin is a square, and canals meet it at a slant (the street lattice is jittered). Each canal was
  cut off square to its own direction, which left a wedge of undug ground between its end and the basin's edge,
  hanging over the water at street level. Canals now run on into the basin to where their edges leave it, and basins
  are sized so every canal passes out through the side it faces. Each basin is turned to whichever canal, or halfway
  between two, needs the smallest square. A trim longer than a canal's end segment now carries on into the next
  segment (one segment was being dropped and left a 7 cm strip). The holes of neighboring pieces overlap by a
  centimeter, so no seams of ground are left either.
- **Hanging water.** Where a basin stood higher than a canal leaving it, the basin's water ran out over that canal's
  quays, and its edge showed as a black wall. A weir now closes the opening, from the lower canal's floor to just
  over the basin's water. The lower canal's quays end against it.
- **Walls in canals.** A basin's openings were cut as if every canal met it square on. Each opening is now cut where
  its canal actually crosses the side, kept off the corners.
- **Planks over the water.** Near a basin or a joint, a canal's promenade paving ran out over the next canal's quay and
  water. Promenade tiles and lamps now skip anywhere a canal is.
- **Bridges.** Railings and soffits ran straight along the street's direction at the crossing, about 12 m either
  way, and drifted off a curving street. They now follow the street piece by piece, over just the stretch that
  reaches canal ground, and a street crossing two canals or a basin gets one bridge.
- Boats and steps keep out of basins.

**Checks:** two new canal tests. One checks that no ground is left in a canal; it caught the wedges with the old canal
ends put back. The other checks that no basin water runs out over a lower canal's quays. A sweep over about 1.1
million ground triangles in three seeds finds none left in a canal. 83 tests pass in both JIT modes.
