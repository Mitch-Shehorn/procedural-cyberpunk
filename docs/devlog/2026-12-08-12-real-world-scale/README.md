# 12: Real-world scale

**Working on:** everything felt tiny compared to a real city.

**Causes:** some of it was the city's sizes, but most of it was how the player sees it.
- The player walked at 7 m/s and sprinted at 14: a fast run as a walk, so streets rushed
  past like a model railway.
- The field of view was 80 degrees vertically, about 112 across a widescreen: close to a
  fisheye, which shrinks everything and pushes it away.
- Gray boxes give the eye nothing to measure by. A 40 m tower and a 10 m shed look alike.
- Streets were narrow for their roles (arterials 14 m, real ones 20 to 25) and sidewalks thin.

**Fix:**
- Player: walk 4 m/s, sprint 7.5, a 1 m jump, and a 60 degree vertical view (about 90 across
  16:9, the usual game default). All are editable on the player in the editor.
- Streets: local streets 7 to 14 m by district, arterials 22 m, highway decks 26 m wide and
  2 m thick, sidewalks 3 m, blocks about 72 m.
- Buildings: a floor line every 4 m and a window in every 3 m bay, about seven in sixteen
  lit, so their size reads at a glance. Roofs stay plain.

| Image | What it shows |
| --- | --- |
| ![](after-downtown-street-render.png) | Offline render at eye height on a downtown street, with the new view and the window pattern |
| ![](after-wider-streets-map.png) | Top-down map: wider arterials, sidewalks and larger blocks |
