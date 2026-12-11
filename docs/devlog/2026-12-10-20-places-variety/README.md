# 20: Places, more variety

**Working on:** a second pass over phase 2 after the first play test. The places worked ("it
leaves me wanting more"), so: more versions of each place, and new kinds of place in every
district. Plus three things the play test found.

![The new kinds of place (offline renders, seed 2026)](new-places-render.png)

**New kinds of place:**
- **Sports cages** (Residential): a basketball court in a 4 m cage, painted and lined, a hoop at
  each end, floodlights in the corners.
- **Community gardens** (Residential): raised beds in rows, some with trellises, a shed, a water
  tank, a compost heap, a tree by the gate.
- **Night markets** (Market): food stalls down both sides, tables and stools down the middle,
  strings of lights across, a red gate with a lit banner.
- **Substations** (Industrial): rows of transformers on pads under steel gantries, insulators
  hanging to them, a control hut, warning signs.
- **Truck depots** (Industrial): trucks parked at the back (containers, box trailers, bare
  chassis), a fuel canopy over pump islands, an office.
- **Camps** (Slag): tents, lean-to tarps on poles, burning barrels, shacks, heaps.

![New versions of older places](versions-render.png)

**More versions of the older places:**
- **Plazas:** a dry fountain basin (it fills in phase 4, water), a grove of trees along a path,
  and in Corp Core a giant screen with rows of benches facing it, as well as the monuments.
- **Market halls:** sawtooth and lantern roofs as well as pitched; some rows of stalls are tables
  and stools; in the Slag the roof is rusted and tarps hang down the back.
- **Construction sites:** an earlier stage, the pit dug for the foundations, with an excavator,
  spoil heaps and stairs down.
- **Shrines:** a three-tiered pagoda or a seated statue instead of the house; in the Slag, scrap
  shrines (a shack, candles on crates, lanterns strung across).
- **Courtyards:** a hoop over a painted patch of court, or a noodle stand with stools; vending
  machines, lanterns instead of washing.
- **Junkyards:** tire stacks and bus wrecks; **container yards:** a truck waiting by the gate.

**What the play test found:**

![The seam down a median](before-median-seam-ingame.png)

- **Seams down the medians.** Median strips ended exactly at their joints like the road pieces,
  but unlike the road they had no bevel piece on the outside of each bend, so every bend left a
  thin wedge. The bends are tiny (under half a degree) but the gap showed. They now get the
  road's bevel piece, and a test checks a point just inside the outer edge of every bend.

![The crane's magnet, seen from below](before-magnet-ingame.png)

- **The crane's load had no bottom.** The magnet was made as a car wreck, a kind the renderer
  draws without an underside because wrecks always rest on something. The market hall's roof had
  the same problem from inside. The list of such kinds now lives in the generator
  (`BlockKinds.RestsOnGround`), and a test checks that every block of those kinds stands on the
  ground or on another block.

![The floating cyan bar](before-floating-light-ingame.png)

- **A cyan bar floating in the air.** The light under a passage's ceiling, where the building in
  front was a shanty: nothing to cut a passage through, so no ceiling, but the light went in
  anyway. A new test checks that nothing floats (every block touches the ground or another block);
  it also found the market halls' light bars and signs hanging free under the roof, now on rods.

**Cost:** about 1% more triangles than phase 2, the same chunk build time.

**Next:** phase 3, landmarks: rare, big places you navigate by. Then phase 4, water: canals,
and the dry fountains filled. (What came next was megastructures, starting with
[hive blocks](../2026-12-10-21-hive-blocks/).)
