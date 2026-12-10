# 18: District identity

**Working on:** phase 1 of making the ground level worth exploring. The five districts only
differed in numbers (heights, how much streets wander, lot sizes), so every district built the
same box towers and read as one city at different heights. Goal: each district gets its own
building forms, ground, light and streets, drawn from our touchstones (Blade Runner, Dredd,
Akira, Ghost in the Shell, Shadowrun).

![One street in each district (offline renders, seed RAINCITY)](districts-render.png)

**What changed:**
- **Corp Core:** setback towers (podium, slimmer shaft, crown, sometimes a mast or a
  billboard) and stepped ziggurats, standing back behind concrete forecourts. Windows burn
  cold and bright. Streets get planted medians.
- **Residential:** brutalist slabs raised on concrete columns (you can walk under them), and
  gallery blocks with solid balcony bands. Grass worn through to dirt between them.
- **Market:** narrow shophouses with awnings over the sidewalk, a lit fascia and neon blade
  signs; the streets are 6 m paved lanes for people; windows glow warm, pink and green.
- **Industrial:** sawtooth sheds at the back of fenced yards full of shipping containers or
  storage tanks, chimney stacks, gravel ground, a few sodium lights.
- **Slag:** half-collapsed ruins with broken walls and rubble heaps, shanties of shacks with
  lanes between them, mostly dark windows.
- **Arterials** everywhere get medians, broken at every junction.
- **Lots** now keep clear of crossing streets' sidewalks. Before, about one building in ten
  pushed a corner up to 2 m into a side street's sidewalk. A blocked lot now gets shallower,
  then narrower, staying flush with its neighbor; the city keeps 85 to 90% of its buildings.

![Market street](market-render.png)

**What went wrong:**
- The first slabs on pilotis measured their height from the ground under their stair core
  only; on a slope the rest of the slab could sit in the hill. They now clear the highest
  ground anywhere under them, and a test checks 3.9 m of headroom everywhere underneath.
- Awnings were 3 m above the sidewalk at the middle of the shop, but streets climb along shop
  fronts, so one end hung at 2.1 m. They are now 3 m above the highest sidewalk under them.
- A new test found the sidewalk overlap above: it had been there all along.

**Cost:** about 9 to 11% more triangles per chunk (4508 and 4092 on seeds 1337 and 2026,
against 4155 and 3682), the same time to build a new chunk on the worker threads.

**After the first play test:**
- Mitch saw flat patches with saw-tooth edges on market streets: the new lanes lay at exactly
  the height of road junction pads, and two different colors on one plane flicker. Lanes now
  lie 1.5 cm under roads, so a road junction simply covers a lane running into it.
- In a garage, a sloped surface seemed to cut through a slab: beside each ramp a 0.6 m strip of
  deck ran along the outside, so the climbing ramp wall and the flat strip crossed 40 cm apart.
  Now a ramp's outer wall is the garage's outer wall where it runs, like a real garage, and the
  deck edges stop for it.
- A garage pillar flickered from every angle: it stood flush with the parapet, the deck edge and
  the ramp wall beside it, so each pair drew in one plane and the winner changed with the view.
  Ramps also ran flush with their own walls. Pillars now stand 5 cm in and ramps stop at their
  walls; sheds stand 0.3 m off the back fence. A new test looks for any two materials sharing a
  face anywhere in the city: it found over 700 such pairs on the old code and finds none now.
- Warehouses were too small: industrial lots are now 30 to 56 m along the street and sheds 9
  to 15 m to the eaves (a median shed is about 30 by 15 m, up to 50 m long).

**Lesson:** tests that look for whole classes of problems (anything on a road, anything too
low over a sidewalk, two materials in one plane) find old bugs as well as new ones. And
measure geometry where it is: 400 m from the origin, float rounding of a few hundred-
thousandths of a radian moved faces by centimeters, which first hid most of the garage pairs.

**Next:** phase 2, things to find: plazas and monuments, market halls, junkyards, construction
sites, container yards, shrines, hidden courtyards.
