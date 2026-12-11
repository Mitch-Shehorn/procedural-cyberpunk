# 19: Places to find

**Working on:** phase 2 of making the ground level worth exploring. Phase 1 gave each district its
own buildings; the streets were still unbroken walls of them. Goal: places worth walking into,
scattered through every district, drawn from our touchstones (Blade Runner's markets, Akira's
construction-site Neo Tokyo, Dredd's brutalist plazas, Ghost in the Shell's back alleys).

![Six of the new places (offline renders, seeds 1337 and 2026)](places-render.png)

**What changed:** some lots now become a place instead of a building.
- **Plazas** (Corp Core, Residential): paved squares around a monument (an obelisk, a twisting
  stack of bronze slabs, a giant statue raising a torch, or a corporate monolith with its logo
  lit on both faces), benches facing it, trees in planters, lamp posts; lit pylons at the way
  into a corporate plaza.
- **Market halls** (Market, and ramshackle ones in the Slag): an open-sided pitched roof on
  columns over aisles of stalls, each with a counter, shelves, a canopy and a lantern; light bars
  over the aisles and a lit sign over the way in.
- **Construction sites** (Corp Core, Residential, Industrial): a concrete frame going up behind
  hoardings with lit ads, floors on columns, switchback stairs all the way to the top floor, column
  stubs waiting for the next one, a tower crane behind, a container site office. The first
  buildings you can climb.
- **Container yards** (Industrial): rows of container stacks with aisles between, a gantry crane
  straddling one row, light masts, a two-high container office.
- **Junkyards** (Industrial, Slag): stacks of crushed cars along the fences, wrecks and scrap
  heaps, in big yards a crane with a magnet and a car crusher.
- **Shrines** (Market, Residential, Slag): a red gate on the street, a stone path past lanterns
  and an incense burner, a shrine house on a platform, trees.
- **Hidden courtyards** (Residential, Market, Slag): yards behind the street, reached only through
  a passage cut under the building in front; a tree or a small altar, benches, washing hung across.

![Looking through a passage into a courtyard](passage-render.png)

Big places stand on frontage slots laid out big for them, like garage slots; small ones (shrines,
small plazas, scrap yards) take lots that were left empty. Roughly: a shrine or a courtyard every
150 to 200 m, a market hall every few Market blocks, plazas through Corp Core.

![Inside a market hall](market-hall-render.png)

**What went wrong:**
- Big places hardly appeared at first: a third of their slots lost a corner to a crossing
  street's lots, and many were cut shallow to clear the street behind, too shallow for a hall or
  a frame. A slot laid out for a place now wins a tie against other lots of its rank, and halls,
  frames and yards were made to fit shallower lots (a one-row container yard keeps an aisle
  behind its row for the gantry).
- A courtyard and the building in front of it each need to know about the other (is there a
  courtyard? then cut a passage). Asked naively, each question asks the other one forever. The
  courtyard now asks only cheap questions about the front lot (does it survive, is it parking or
  open ground), never what it became.
- The no-shared-faces test from the garage fix caught washing hung flush with its post (random
  sizes landing within 2 mm), and its own quick bounds check skipped turned blocks: both fixed.
- Some tree crowns reached over the sidewalk at 2.3 m: trees now stand far enough in to keep their crowns on the lot.

**Cost:** about 4% more triangles per chunk (5273 and 4878 on seeds 1337 and 2026, against 5067
and 4735), the same time to build a new chunk.

**Next:** phase 3, landmarks: rare, big places you navigate by. (A play test and a second
pass for more variety came first: see [20](../2026-12-10-20-places-variety/).)
