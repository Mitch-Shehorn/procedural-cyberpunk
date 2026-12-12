# 30: Canals rebuilt from their outline, round pools

**Working on:** making canals as clean as the streets. Five rounds of fixes had each patched one kind of junction, and
the seams kept coming back at the next one. This round replaces the junction code instead of patching it again.

![Before (left) and after (right): a junction where a higher canal steps down, from above and at eye level, and a four-way junction from above (offline renders)](before-after.png)

**The idea:** streets look clean because every piece is built the same way from simple shapes, with a round pad at each
junction. Canals now work the same way:
- **Shapes.** Each canal is one straight strip from node to node. Wherever two or more meet there is a round pool (a
  32-sided polygon made of strips, like a junction pad), at the lowest level meeting it.
- **One outline.** The edge of all those shapes taken together is worked out exactly: each shape's edges, minus the parts
  inside any other shape. Walls, towpaths and parapets are then built along that edge, the same way everywhere. Bends,
  four-way junctions, width changes and dead ends need no code of their own. Where the edge turns, the bands get bevel
  pieces like a road's bends, and the parapets are mitered.
- **Weirs on the rim.** A pool where a canal steps down is made wide enough for the higher canal's water to start clear
  of every other canal. Its weir sits on the pool's rim, and the towpath steps down there. Before, the higher water could
  reach the middle of the junction. Streets that dead-end at a pool now stop clear of it, whatever its size.
- **Promenade.** The paving along the top follows the outline too, with bevel pieces round the curves.

**What went:** the square basins with their channel maps, corner fills, mitered splits, straight-joint wedges and
basin-only parapet rules: about 1,100 lines (bridges aside), replaced by about 820. The bridge code moved unchanged into its own file.

**Small fixes found on the way:**
- **Bridge slabs.** Street tiles are now thinned wherever they touch canal ground at all. Before, they had to overlap it
  by 20 cm, so a pool's curved rim grazing a sidewalk got a soffit under a full-depth tile.
- **Faces in one plane.** Walls, towpaths and parapets are cut into 4 m cells measured from each shape's center, so both
  banks of a canal share one grid. Water and bed are cut half a cell off it, and parapets on cells half a cell off the
  walls', so their ends never meet in one plane. Pools are 25 cm wider than their widest canal, so a canal's side never
  runs along a pool's side.

**Tests:** all existing canal tests pass unchanged, apart from renaming basins to pools.
