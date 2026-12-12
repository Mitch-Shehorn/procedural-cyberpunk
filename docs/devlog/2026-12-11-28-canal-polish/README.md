# 28: Canal polish: bridges, joints, corners and steps

**Working on:** a fourth round of canal play-testing (seed RAINCITY): bridges you could see through from below, railings
still missing on bends, harsh corners where canals meet, and steps with nowhere to arrive.

![Before (left) and after (right): a four-way basin from above, and a bent street crossing a basin (offline renders)](before-after.png)

**What was wrong, and the fixes:**
- **Seeing through bridges.** Street slabs are drawn without an underside, so a soffit closes each bridge from below. It
  ran piece by piece along the street, leaving a wedge open on the outside of every bend, and nothing under junction
  pads. Bends now get a bevel soffit like the road's bevel piece, and every pad over the water gets a round soffit.
- **Missing railings.** Railings stopped at each street piece's end, leaving the outside of every bend open (all along a
  curved bridge). And "inside a street" was measured from its centerline, which makes a round cap at each street end.
  That cap took in the whole junction pad, so the pad's rim was never railed on the outside of a sharp bend. The outside
  of each bend now gets a railing across, and streets are judged square-ended, as they are laid.
- **Straight joints.** Two canals running on through a node overlapped past it, so their walls stepped and their
  parapets crossed in an X. The pieces now end on the node. Walls and parapets on the inside of the bend stop where
  they meet, and the outside is filled with a wedge for each band (water, quay, wall), each a box from chord to chord.
- **Basin corners.** Canals meet a basin's square at a slant, and their walls and parapets ran on into it, crossing the
  square's own. Out in the square they now stop where they leave it, and the quays step finely at a slanted end. The
  square is bigger than the canals, so each corner was a walled notch. Now each canal's walls run on into the basin
  while there is water beside them, until they meet the next canal's in a corner, and the corners behind are filled
  solid to the ground. A T junction reads as the through canal with a branch, and a cross as two canals crossing. Where
  only two canals meet (a sharp bend, or a change of width or level), only the inside of the bend is filled: the
  outside stays the square's own clean corner.
- **Steps.** Steps up the canal wall ended on a narrow tread with a drop to the quay ahead. They now arrive on a landing
  level with the wall's top, with the parapet open beside it, railings on its open sides and a handrail up the flight.
  The flight's height is now measured where it actually arrives.
- Drain pipes keep to the walls where they now run. A helper that measures how far a ray runs inside a box now returns
  0 for a point outside it; it had cut one wall back and left a gap.

**Checks:** two new canal tests. Every point of a bridge deck or pad over the water has a soffit under it, and bridge
railings now cover bends and junction rims too. Both fail on the old generator. 87 tests pass in both JIT modes, two
big scans find no ground over canal water, and there are no real holes at the screenshot spots.

**Next:** play-test. Locks at the weirs and canal tunnels are still on the list.
