# 22: Corporate megastructures and Slag ruins

**Working on:** more megastructures after the hive blocks. Mitch asked for Corp Core to be littered with
corporate-owned structures, where many missions will take place. From his references
([docs/design.md](../../design.md#megastructures-references)) there are now four corporate kinds and,
for the Slag, ruined towers in a wood.

![Corporate megastructures: a tower bundle beside a dark-glass headquarters, a gateway over its street, a
stepped pyramid, and a plaza with its lobby and the company's pylon (offline renders)](corporate-render.png)

**Corp Core:**
- **Headquarters, after the OCP tower:** a lobby of dark glass between columns, then a stem that widens
  upward in three to five tiers, each overhanging the one below. A plant room and masts on top, and the
  company's name lit across the top tier. 36 to 64 floors.
- **A truncated pyramid, after FIESP:** a lobby under the first floor, then 14 to 22 floors whose front
  and back step in 0.5 to 1.5 m each, so those faces read as slopes. A lit cornice with the name on top.
- **A tower bundle, after the Sears Tower:** a three-floor podium with a lobby front, then a 2 or 3 by
  2 or 3 grid of square tubes ending at different heights, the middle one tallest (up to about 290 m).
  Masts on the two tallest.
- **A gateway, after the Moscow building that straddles a road:** two towers either side of a street,
  clear of its sidewalks, joined by three to six floors of offices bridging at least 12 m over it. The
  name is lit on both faces down the street, with lights under the bridge and lit doors at street level.

Every kind but the gateway stands on a **plaza**. The plaza is level at the highest ground of its site,
on a concrete base walled where the ground falls away and railed where it drops 0.3 m or more. Broad
steps run across its front. It has stone paving, trees in planters and lamps down its sides, and a lit
pylon with the company's name at a front corner.

**Finishes:** in gray box the corporate structures blended into Corp Core's ordinary towers. They now
come in finishes of their own: dark glass (half of them), bronze or pale stone. These are building
styles 4 to 6, which the renderer colors its own way, keeping the district's window lights.

**The Slag:** one or two **ruined towers**, each a 3 by 3 grid of shafts broken off at different heights,
one side fallen much further. Bare columns stick up from the highest shafts, and on some a floor slab
still hangs on them. Rubble sits on the ledges with trees rooted in it. Heaps of rubble and a wood of
trees fill the ground around.

![Ruined towers in the Slag](ruins-render.png)

**How sites are found:** a region (256 m) now holds several megastructures, planned in turn, each clear
of those before it. A hive first where the region's middle is Residential, then up to four tries at a
corporate one, then ruins.
- Each corporate try picks a spot over Corp Core ground and measures the room to the streets on all four
  sides (2 m steps, keeping clear of the sidewalks).
- It moves to the middle of that room and takes as big a site as the room allows. The site's deep side
  runs the way there is more room, and its front faces the nearest street.
- A gateway instead picks a Corp Core street and checks that both towers clear every street and highway.

At first no corporate site was ever found:
- Corp Core is only 5 to 10% of the city, so most random tries missed it.
- The tries that landed in it started on a street, or never fit a fixed size between the streets.
- Streets are stored as short pieces, so no gateway candidate was ever long enough.
- Measuring the room and fitting to it fixed all three.

**How often:** across three seeds, 4 to 9 corporate megastructures per seed within a kilometer of the
origin: 11 to 31 per km² of Corp Core. Ruins: 11 to 17 in the same area, where the Slag is large.

**Tests:** the surface, floating and hanging tests cover only the area round the origin, and most
megastructures stand farther out. `MegastructureTests` now checks a couple of every kind wherever they
stand:
- No two materials share a face. This found a hive's girder tops level with its legs' tops, now 2 cm
  apart.
- Nothing floats and nothing resting hangs in the air.
- Nothing hangs lower than 7 m over a street, and the gateway's bridge is 12 m up over a street.
- Raised plazas have steps.
- Nothing is built in their ground.
- Every kind appears, and Corp Core has at least 8 per km².

With the plaza's paving flush with its base, or a canopy light dropped clear of its canopy, these tests
fail.

**Cost:** planning adds about 0.3 ms per column on a cold start (worker threads); steady build times,
triangles per column and the worst frame are unchanged.

**Next:** walkable corporate structures (stairs up to podium roofs and terraces), and megastructures
with roads running through them. What came next was [landmarks](../2026-12-10-23-landmarks/).
