# 24: Canals and water

**Working on:** water. Canals run through the waterfront quarters, sunk below the streets between concrete
walls, with towpath quays at the water's edge and bridges where the streets cross. The plaza fountains
are filled, and the game has a water material with ripples and screen-space reflections.

![Canals: an Industrial canal with steps, lamps and boats; a weir where two levels meet; along a quay;
from above (offline renders: the water is flat here, in the game it is glossy and rippled)](canals-render.png)

**Where they run:** a canal takes the place of a local street on the street lattice, from node to node.
- Whether a row or column of the lattice can carry canals is a seeded roll (half of them). Along it,
  low-frequency noise marks out waterfront quarters, with a threshold by district: Market and Industrial
  almost everywhere, Residential and the Slag often, Corp Core rarely.
- A canal stays off high ground (nothing over 18 m, no more than 6 m of rise along it) and away from
  arterials. Its ends keep well clear of arterials too, so streets never meet a canal right beside one.
  Like local streets, canals give way to landmarks.
- The result is about 11 to 20 km of canal in 16 km², in every kind of district.

**Cross-section:** water 9 to 15 m wide (narrowest in the Market, widest at the Industrial docks), 1.2 m
deep on a concrete bed. A 2.4 m quay runs along each side, 0.9 m over the water, under a 0.6 m wall whose top
follows the ground, with a parapet. The water lies 4.8 m under the lowest ground along the canal (rounded
down to a meter), so every canal has its own level. Stone promenades with lamps run along the top of the
walls; lots line them like a street.

**Where canals meet:** a node is a straight joint if exactly two canals meet there at the same level and
width, turning 0.45 rad or less: the pieces run on through it. Anywhere else it is a basin, a square of
water at the highest level meeting there, walled except where each canal leaves it. A lower canal joins a
higher basin over a weir.

**Bridges:** a street that crosses a canal keeps its paving but thins to a 1 m slab over it, with a
concrete soffit under it and railings along its edges. The walls under it drop below the slab and their
parapet breaks, so the towpath runs on under the bridge with over 2 m of headroom. Streets meet canals at
lattice nodes, so the rule is simple: a street that runs straight on across a canal is a bridge. Any
other street that reaches one stops short of its wall, cut back further where it meets the canal at a
slant. No junction stands in the water.

**Along them:** steps down the wall to the quay now and then, lamps, outfalls high in the walls, and
boats moored at the quays, some with a lit cabin window.

**Water:** a new block kind, drawn but not solid. Its material is nearly black and glossy, with four
small wave trains drifting across the surface, so the city's lights shimmer in it. The environment now
has screen-space reflections and a little bloom, so neon and lit windows reflect in the canals and glow.
Plaza fountains have water in their basins.

**Fixes along the way:**
- The new checks found a crashed skyliner's shack roof in the plane of a hull deck. That was an old bug;
  canals moved the skyliner and showed it up. Shack roofs now keep out of the deck planes.
- The parapets and walls are draped in tiles. Where a parapet and the wall under it were cut into the same
  tiles round the same middle, their joints lined up and shared faces. Parapets now overhang
  asymmetrically.
- The coverage test for megastructure kinds now looks out 2 km: canals took some Corp Core ground, and no
  truncated pyramid stood within 1 km of the origin in the test seeds.

**Checks:** `CanalTests` check that canals run in most districts, that nothing is built on a canal, that
streets cross on thin bridges and never end in the water, that bridges leave 2 m of headroom over the
quays, that the water lies well under the streets, and that steps reach the quays. 81 tests pass in both
JIT modes. Cold column builds take about 5.5 to 5.8 ms (from 4.6 to 5.2), and the worst main-thread frame
is unchanged at 6.4 ms.

**Next:** walking the canals in the game. Possible follow-ups:
- tunnels where canals pass under hills or megastructures;
- locks with gates at the weirs;
- water under the undercity.
