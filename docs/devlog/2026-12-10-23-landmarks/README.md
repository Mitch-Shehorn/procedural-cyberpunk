# 23: Landmarks

**Working on:** phase 3 of the places roadmap: landmarks, rare and big places to navigate by. Each claims a
superblock of its own, and the game draws it from up to 1.5 km away, past the chunks it has loaded and
through the fog.

![Landmarks: a broadcast tower, the colossus, a power station; an arena from above and from its field; a
crashed skyliner (offline renders)](landmarks-render.png)

**Five kinds, by district:**
- **Broadcast tower** (Corp Core, sometimes Residential): about 300 m tall. Eight stepped buttresses
  stand round a glass lobby, and a star-shaped shaft narrows in four sections. Two thirds up is a pod: a
  glass ring with a lit band, between concrete decks. A mast with red beacons climbs to the top. A plaza
  of trees and lamps surrounds it.
- **Arena** (Residential, Market): an oval concrete wall and ten rings of stands stepping down to the
  field. Four gates cut through the stands, with lintels over them in the wall, and you can walk onto
  the field. The field is paved as a court and lined. Floodlight masts stand outside on the diagonals, and
  a screen stands on the wall.
- **Power station** (Industrial): two or three cooling towers, each a ring of columns you can walk under,
  then concrete bands narrowing to a waist and flaring again, with red lights on the rims. A striped
  chimney carries beacons. A turbine hall with a lit name, transformers, and a fence with a gate.
- **Colossus** (Market): a robed guardian about 50 m tall on a stepped pedestal with a flight up its front
  (the pedestal is notched for it). The visor is lit. Lights sit at the pedestal's corners, with lanterns,
  trees and incense burners round the square.
- **Crashed skyliner** (the Slag): a 150 m hull of rusted decks broken in three and lying across its
  ground. Rows of portholes run along it, some lit, with neon here and there. Ribs stick out of the
  breaks. A tail fin carries a red light, and there are stabilizers. Squatters' shacks are built against
  its flanks, with rubble and wreckage around.

**How they are planned:** one landmark at most per 768 m region, chance 0.85, kept inside it.
- The first try that lands in a district with landmarks settles the kind: tower, arena, power station,
  colossus or skyliner, as the district allows. Later tries stay within 150 m of it, and the kind may stand
  in any district that suits it.
- Each try is turned square to the nearest arterial and moved to the middle of the room between the
  arterials and highways.
- The site must fit that room with 18 m to spare, stand mostly on suitable districts, not be too steep,
  and keep clear of arterials and highways.
- The plan reads only districts, the heightfield, arterials and highways.

**Superblocks:** a landmark's local streets are left out. The road network asks, while planning each
local street, whether its line from node to node crosses a landmark's site (with 18 m for the street's
bow), and drops it if so. Arterials don't read local streets, so there is no loop. Landmarks are also
megastructures, so lots, undercity entrances, catwalks, hives and corporate structures all keep out of
their ground.

Getting the frequency right took a few rounds:
- At first almost every landmark was a broadcast tower, the easiest site to fit. Settling the kind on the
  first try fixed that.
- There were then very few landmarks, because later tries mostly landed in other districts or at an
  angle to the arterials. Keeping tries near the first one, letting kinds use several districts, and
  squaring sites to the arterials fixed that.
- Smaller regions (768 m rather than 1024 m) gave the final spread: 11 to 20 landmarks within 4 km of
  the origin across five seeds, usually one to three in view at a time.

**Seen from far off:** the game's new landmark layer looks for landmarks within 1.5 km once a second. A
background task does that search with its own generator and builds each new landmark's arrays, taking
tens of milliseconds each. The main thread only makes the mesh.
- The landmark's big blocks are drawn as dark silhouettes, a little darker than the fog, and its high
  lights in their own colors. Neither is fogged, since the fog hides anything past about a kilometer.
- Silhouettes are shrunk up to 25 cm, so where real chunks have loaded they hide inside them. A
  landmark wholly inside the loaded radius isn't drawn by the layer at all.

**What the tests found:**
- **Pedestal steps:** some of the colossus's step tops were level with its pedestal's tiers (a flicker).
  The pedestal is now notched around the flight.
- **Arena gates:** the lintels' tops were level with the wall's top in another material. The wall is now
  the same kind as the lintels.
- **Skyliner fin:** its ends lay in the same planes as a hull slice's. The fin is now shorter.

Landmarks are rare, so the megastructure checks now sample them within 3 km, not only 1 km. A new test
checks that no street or sidewalk crosses a landmark's site, and it fails with the road hook switched off.

**Cost:**
- Columns skip building megastructures whose ground doesn't come near them.
- Landmark planning coarsened its room and slope sampling.
- Cold starts take about 4.6 to 5.2 ms per column, on worker threads (4.3 before); steady times and the
  worst frame are unchanged.
- The landmark layer takes under a millisecond of main-thread time per refresh, plus about 13 ms once
  when a session starts.

**Not checked here:** the far layer's look, since Godot can't run in the build environment. Its
materials are unshaded with the fog switched off; how dark the silhouettes should be against the haze
needs a play test.

**Next:** phase 4, water (canals, and the dry fountains filled). Then landmarks people can climb (the
tower's pod, the arena's stands).
