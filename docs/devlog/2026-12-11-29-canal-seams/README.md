# 29: Canal seams: mitered bends, towpaths round corners

**Working on:** a fifth round of canal play-testing (seed RAINCITY): a drain pipe standing in a flight of steps, parapets
crossing, and stepped seams where canals meet in basins.

![Before (left) and after (right): a bend that also changes width, and a four-way basin, from above (offline renders)](before-after.png)

**What was wrong, and the fixes:**
- **A cube in the steps.** It was a drain pipe on the wall, placed without looking at the flight of steps there. Pipes
  now keep clear of flights and their landings.
- **Two canals meeting.** Last round's corner fill had each canal's channel run past the node by a set distance. That
  suits three canals or more, where each channel's end lies inside another channel, but not two meeting at an angle.
  There the channel ends came out slanted to the basin, and the outside of the bend was left stepped. Two canals now
  meet like a mitered pipe: each runs to the line halving the angle between them, and their walls meet on that line. On
  the outside of the bend, each band reaches just past the line so the two meet without a gap. Where the two differ in
  width, a short wall on the line closes the step. This covers sharp bends, mild bends and near-straight changes of
  width or level alike, so the "inside of the bend only" special case is gone.
- **Towpaths.** Quays stopped at the edge of the basin's square in small steps. They now run on into the basin at its
  level and round each corner to meet the next canal's: one continuous walkway.
- **Crossing parapets.** The square's own parapet crossed a canal's parapet where the canal passes through its side. It
  now stops at the canal's wall.
- The strip of water and bed across each opening in the square now reaches 5 cm out of the square, off the plane of the
  quays' ends there. (A side's local +Y points inward, which the first try at this got backwards.)

**Second round** (more screenshots):
- **Flicker under bridges.** The soffit and the bridge slab shared the slab's sides over an 8 cm band. The general
  surface test leaves paving's sides out (elsewhere they are tile joints), so it never saw them. The soffit is now 3 cm
  wider and longer than the slab and reaches only a centimeter up into it. A new test checks the soffit's outer sides
  against the slabs, comparing heights where the faces actually meet.
- **A trench at a dead end.** Two streets meeting at a dead end's node formed an L, and one of them pointed down the
  canal. Crossings were judged by extending each street 40 m past its end, so the canal's walls dropped under a bridge
  that was not there. A crossing now counts only where the street's own segment reaches over the canal.
- **Spiky walls.** Three canals fanned out on one side of a node, two of them 49° apart, leaving a thin spit between
  tall walls. Of two canals meeting at under 55°, the weaker (by its own roll) is now left out. This is decided from the
  candidates alone, so there is no cycle.

**Checks:** two new canal tests check that nothing stands in the canal steps and that soffits keep off the bridge slabs' sides; both fail on the old generator. 89 tests pass
in both JIT modes. Two big scans find no ground over canal water. The game scripts compile.

**Next:** play-test. Locks at the weirs and canal tunnels are still on the list.
