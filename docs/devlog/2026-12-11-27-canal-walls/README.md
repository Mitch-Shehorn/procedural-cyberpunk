# 27: Canal walls, weirs and bridge railings

**Working on:** a third round of canal fixes from play-testing (seed RAINCITY): bridges with hardly any railing, water
standing at odd heights where canals meet, and a spot where the player could walk off a quay into the void.

![Before (left) and after (right): an arterial bridge over a canal, and the dead end of a canal (offline renders)](before-after.png)

**What was wrong, and the fixes:**
- **The void.** A dead-end canal stops short of the streets at its end and finishes in a wall. When it stopped back
  further than one segment (about 14 m), the whole end segment had no piece, and the end wall was only ever built on
  the end segment's piece. So there was no wall: the ground just stopped at the open canal, and under the ground mesh
  there is nothing. The end wall (and the parapet stopping short of it) now goes on whichever piece really is the first
  or last.
- **Bridge railings.** At a junction over a canal, the railings along the street were left off within the junction's
  whole pad radius (14 m for an arterial), which on a straight crossing is the entire bridge; the pad's rim kept one
  5.6 m piece each side. Railings now run along each edge of the deck wherever it is over canal ground, stopping only
  where another street or a pad carries on from it; the pad's rim is railed where it is the edge (sampled every 25 cm,
  not by whole sides). Which streets a railing runs into is now read from streets well beyond the column, so
  neighboring columns always agree.
- **Water heights.** A basin stood at the highest level of the canals meeting it, and a lower canal stepped down out of
  it over a weir. That left the lower canal's quays 10 cm under the basin's water beside them, which looked wrong. A
  basin now stands at the lowest level meeting it, and a higher canal ends in a weir across its own mouth, so its water
  spills over into the basin, and no walkway is ever below the water next to it.

**Checks:** three new canal tests: water is held in on every side (by more water, a quay, a wall, a weir or an end
wall, never bare earth), higher canals step down into basins over weirs with no basin water over any quay, and bridge
edges over the water are railed. Each fails on the old generator. 86 tests pass in both JIT modes; no ground over
canal water in two big scans, no holes at the void spot.

**Next:** play-test the canals again; locks at the weirs and canal tunnels are still on the list.
