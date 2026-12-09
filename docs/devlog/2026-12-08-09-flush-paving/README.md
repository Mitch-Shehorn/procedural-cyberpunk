# 09: Flush paving

**Working on:** after the performance pass, roads still poked out of each other here and
there: far less often than at first, but still visible.

**Cause:** every paved surface is laid in flat tiles over a smooth ground surface, but the
ground was not smooth everywhere. At the foot of every hill the height was cut off hard at
0 (and at 64 m on hilltops), which leaves a crease. A flat tile crossing a crease missed the
ground by up to half a meter, so sidewalks rose through roads and crossing roads disagreed
by up to 22 cm. That is why it only happened in some places: at the foot of hills.

**Fix:**
- The ground now eases into the lowlands and hilltops instead of being cut off.
- Paving tiles split wherever the ground curves, until each is within 4 mm of it.
- Road pieces end exactly at bends, with a small bevel piece filling the outside of each
  bend, instead of overlapping.

Measured over 64 chunks: no paving layer pokes through another anymore, and overlapping
roads agree within 7 mm (was 22 cm). Generation speed is unchanged.

**Lesson:** a gap of a few centimeters between layers only works if every tile stays
within a few millimeters of the surface. That needs the surface itself to be smooth: a
single crease defeats any tile size.

| Image | What it shows |
| --- | --- |
| ![](before-sidewalk-through-road-render.png) | Offline render of the worst spot before: sidewalk shards breaking through a junction at the foot of a hill |
| ![](after-smooth-ground-render.png) | The same spot after: clean road and sidewalk |
