# 10: Street ends

**Working on:** with the paving flush, the next oddity was how streets end. Some stopped
in a round cul-de-sac a few meters short of the road next to them, and some cut across a
road and stopped just past it.

**Cause:**
- Small streets that would run alongside an arterial (a big road) are left out, since the
  arterial already serves those lots. That left the streets next to them pointing at the
  arterial as dead ends.
- Small streets and arterials are laid out on separate grids, so a small street crossing
  an arterial often reached its last grid point just past it and stopped there.

Over a 3 km square, 510 of 568 dead ends sat inside or within 24 m of an arterial, and 65
streets crossed one and stopped within 40 m.

**Fix:** a small street that dead-ends now finishes on the arterial's centerline, a T
junction. It is cut back to an arterial it just crossed, or runs on straight into one
ahead (at 35° or more, so no thin slivers of ground), or turns to meet one beside it. Now
there are 515 T junctions, no dead ends at arterials and no stubs; the 50 dead ends left
are ordinary cul-de-sacs.

**Lesson:** "is this a dead end?" is decided from which streets exist, never from their
final shapes, so no street's shape depends on another street's adjustments. That keeps
every chunk agreeing without reading its neighbors.

| Image | What it shows |
| --- | --- |
| ![](before-dead-end-beside-road-1-ingame.png) | In-game: a street ending in a round pad right beside the road it could have joined |
| ![](before-dead-end-beside-road-2-ingame.png) | In-game: another street stopping just short of a road |
| ![](before-stub-past-crossing-ingame.png) | In-game: a street cutting across a road and stopping just past it |
| ![](before-dead-end-render.png) | Offline render before: a cul-de-sac stopping beside an arterial |
| ![](after-t-junction-render.png) | The same spot after: the street runs on and meets the arterial in a T |
