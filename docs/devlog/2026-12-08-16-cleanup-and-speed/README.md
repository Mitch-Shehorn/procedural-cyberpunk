# 16: Cleanup and speed

**Working on:** a tidy-up before the first testers play: remove code nothing uses, and make
the city cheaper to build and to draw without changing what it looks like.

**Where the time and triangles went:** paving was about 97% of all triangles (sidewalks 58%,
ground cells 20%, roads 19%). On the generator side, the undercity entrance search took
almost half the time of a freshly visited column, mostly looking up terrain cells and lots
one at a time.

**What changed:**
- Terrain cells and the lot field remember the last chunk-sized block they looked up, and the
  entrance search skips street pieces too far away to matter. A freshly visited column builds
  in about 2.5-2.9 ms instead of 3.4-3.9 ms.
- Flat ground cells of the same height are merged into larger boxes, and verges wholly hidden
  under a street are no longer built.
- Ground, roads, sidewalks, surface parking and stair steps no longer get undersides: they
  always rest on something, so nobody can see or touch them.
- Together: about 42% fewer triangles per column (seed 1337: 7071 to 4092; seed 2026: 6218
  to 3537), and the same cut in collision faces.
- Removed unused helpers, and gave the never-drawn stair slope a plain color instead of
  the old orange.

**How we checked nothing moved:** the block list stayed hash-identical for the lookup
changes. For the merging, the highest drawn surface was sampled every 0.5 m over a 384 m
square on three seeds (590,000 points each) before and after: identical everywhere. The
first try showed differences, all within 12 m of the sampled area's edge, where a street
owned by a column outside the sample covered the cell; building a ring of extra columns
around the sample removed them.

**Lesson:** when a comparison flags differences, check where they sit before trusting them;
these were all at the border of what was built.

**Next, if drawing gets heavy again:** sidewalks are now about two thirds of all triangles,
and most of each sidewalk strip lies hidden under its road. Drawing only the two side
strips would roughly halve that, but it touches the curb edge, so it deserves its own
careful pass.
