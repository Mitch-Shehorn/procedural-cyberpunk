# 06: Highway junctions

**Working on:** highway decks met at junctions with a visible seam and step.

**Cause:** each highway still climbed at its own steady grade between junctions, so decks
meeting at a junction fanned out at different angles.

**Fix:** the same approach as the streets in entry 05:
- One height surface for highways: 30 m above the ground averaged over a wide area, so
  ridges don't make highways bounce.
- Decks draped over that surface in 8 m tiles.
- A round deck pad at every junction.

Decks now meet flush, and a test checks this.

| Image | What it shows |
| --- | --- |
| ![](before-highway-seam-ingame.png) | In-game: two highway decks meeting at a junction with a seam and step |
| ![](after-highway-junction-render.png) | Offline render after the fix: a four-way junction as one continuous deck |
