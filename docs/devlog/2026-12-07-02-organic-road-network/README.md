# 02: Organic road network

**Working on:** the city looked repetitive: roads and highways ran in straight lines forever,
and every block was the same square.

**Fix:**
- Roads now come from three jittered lattices: local streets (56 m), arterials (224 m)
  and highways (768 m). Intersections wander, some streets are missing, some run
  diagonally, and streets bow between intersections.
- Districts set the style: corp cores get rough grids, the Slag a tangle.
- Buildings face their street and turn with it.

**Problem along the way:** the first pass lined streets with a single row of lots, leaving
block interiors empty (about 2 buildings per chunk).

**Fix for that:** a second row of lots behind the frontage, lots that shrink to clear
roads, and a better rule for settling overlapping lots across chunk borders. That brought
density back to about 7 buildings per chunk.

| Image | What it shows |
| --- | --- |
| ![](before-sparse-lots-map.png) | First pass: organic streets, but only one row of buildings per street; block interiors empty |
| ![](after-two-row-lots-map.png) | Same area with two rows of lots: blocks filled, with courtyards and back alleys |
| ![](after-city-overview-map.png) | About 1.8 km of seed 1337: curved highways (orange), sweeping arterials, catwalks (teal); brighter buildings are taller |
