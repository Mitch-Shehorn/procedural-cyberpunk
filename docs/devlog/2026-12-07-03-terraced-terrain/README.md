# 03: Terraced terrain

**Working on:** the ground was perfectly flat. We wanted hills like real terrain, and chose
terraced hills (flat levels with retaining walls between them) over smooth slopes.

**Fix:**
- Seeded noise hills stepped into 4 m terraces, never below street level (y = 0), up to 64 m.
- Roads take their height from the ground, and the ground is cut away where they pass.
- Buildings stand on the high side of a slope with their foundations showing downhill.
- Ramps connect terraces in open ground.
- Highways ride above the hills, and they no longer dead-end (a highway that came to a
  sudden end was spotted in-game in entry 02).

**Problem along the way:** the first hill settings were too broad. Around the spawn point
for some seeds the city was completely flat, so a new player wouldn't see any hills.

**Fix for that:** tighter, more frequent hills (600 m instead of 1,100 m), and the spawn
point now picks the hilliest spot within 1.5 km.

| Image | What it shows |
| --- | --- |
| ![](before-flat-spawn-area-map.png) | First settings, seed 2026: the area around the origin is flat lowland (dark), almost no visible terrain |
| ![](after-hilly-spawn-area-map.png) | Final settings, around the new spawn point for seed 1337: a hill up to 64 m (greener is higher), terrace ramps (amber), a three-way highway junction |
