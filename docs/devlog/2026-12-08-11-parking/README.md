# 11: Parking

**Working on:** with the roads in good shape, other ways a city uses its roads: parking lots
and multi-level parking garages. (Tunnels through steep hills and through megastructures
come later.)

**What was added:**
- **Surface lots:** paved, with painted bays in one or two rows facing an aisle. Mostly in
  industrial districts.
- **Garages:** open-sided decks 3.2 m apart, joined by ramps that switch back from side to
  side. Each deck has a railed opening where the ramp from below arrives, a parapet around
  its edge and pillars holding it up. They are the first buildings you can walk into: from
  the street, up every ramp, to the roof deck. Mostly on main roads downtown, 2 to 6 levels.

Both are sparse: about one garage every few blocks near main roads, and a scattering of
lots.

**Lesson:** sidewalks slope with the street but lots are flat, so near a sloping street the
sidewalk can rise above a lot's ground by a few tens of centimeters. A building hides that;
a parking deck does not. Parking now lifts its deck just clear of the paving, and gives the
lot back to a building if that would leave more than a 10 cm step.

| Image | What it shows |
| --- | --- |
| ![](after-garage-roof-render.png) | Offline render: a six-level garage; bays on the roof deck, the railed opening over the last ramp, ramps (orange) on every level |
| ![](after-garage-side-render.png) | Offline render: a garage from the side, ramps switching back between levels |
| ![](after-surface-lot-render.png) | Offline render: a surface lot beside a street, two rows of bays |

**Follow-up (with the scale pass, #13):** in game, the ramps started 2 m from the end wall
and the two ramp lanes were a few meters apart: no car could have turned onto them. Garages
now stand on garage-sized lots (30 to 38 m along the street) laid out for them, with a 7 m
turning bay at each end and the ramp lanes a full turning circle (6 m radius) apart. Ramps
are a little gentler too (23%, about 13 degrees).

| Image | What it shows |
| --- | --- |
| ![](before-ramp-at-end-wall-ingame.png) | In-game before: a ramp starting right at the end wall |
| ![](after-garage-turning-bays-render.png) | Offline render, upper floors cut away: the ground deck, its turning bays, the first ramp and the bays between the lanes |
| ![](after-garage-turning-bays-full-render.png) | The same garage whole: four levels on a 31 m lot |
