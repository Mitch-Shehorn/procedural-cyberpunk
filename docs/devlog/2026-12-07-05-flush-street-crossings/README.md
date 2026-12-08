# 05: Flush street crossings

**Working on:** streets were smooth along their length, but there were steep edges where
streets crossed each other.

**Cause:** each street slab was level from side to side. On a hillside, a street running
across the slope stayed flat across its width while the crossing street kept climbing,
leaving steps of up to a couple of meters. Sidewalk strips also ran across the other
street's pavement as ridges.

**Fix:** instead of blending crossings with extra geometry, every paved surface (roads,
sidewalks, junction pads) is draped over one shared height surface at each of its corners,
in tiles of at most 8 m. Overlapping pavement now meets within 10 cm, and a test checks
this. Sidewalks sit 3 cm below the road, so a sidewalk crossing another street hides under
its pavement. Side effect: streets tilt slightly with steep hillsides, like real hill
streets.

| Image | What it shows |
| --- | --- |
| ![](before-crossing-step-1-ingame.png) | In-game: a street crossing another at a different height, leaving a steep edge |
| ![](before-crossing-step-2-ingame.png) | In-game: sidewalk strip running across the other street's pavement as a ridge |
| ![](before-crossing-step-3-ingame.png) | In-game: crossing streets meeting at a step |
| ![](after-flush-crossings-render.png) | Offline render after the fix: streets merging and crossing with no step (top center) |
