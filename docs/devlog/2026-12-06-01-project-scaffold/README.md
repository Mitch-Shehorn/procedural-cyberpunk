# 01: Project scaffold

**Working on:** getting a Godot 4 (.NET) project running with a first gray-box city to walk
through.

**What we built:**
- A city generator kept outside the Godot project (`src/Deniable.Generation`), so it can be
  tested without the editor and later run on a co-op server.
- 64 m chunks split into 32 m vertical bands (the Minecraft-style z-depth). Every chunk
  column was laid out the same way: roads on every chunk edge, buildings on a grid of
  lots, catwalks, straight highways and edge tunnels.
- Chunk streaming, a first-person walker with noclip, and a debug overlay.
- Determinism tests, so the same seed always builds the same city (needed for co-op).

**Outcome:** it ran first time at over 2,000 FPS, but every street was a straight line on a
fixed grid. That led to the road network rework in entry 02.

No images for this entry.
