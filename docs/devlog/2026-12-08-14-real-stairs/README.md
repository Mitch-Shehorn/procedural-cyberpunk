# 14: Real stairs

**Working on:** the bright orange wedges standing in for every ramp and staircase.

**What changed:**
- **Terrace stairs:** each orange wedge between terraces is now a concrete staircase,
  twenty 20 cm steps up the 4 m terrace, with a solid wall on each side.
- **Stairwell entrances:** proper steps down into the pit.
- **Garage ramps:** still smooth, since cars use them, but plain concrete like the decks,
  with low walls along both sides.

**How it works:** the player cannot climb steps (there is no step-up in the controller), so
each staircase keeps a smooth slope that you actually walk on. It is solid but never drawn;
the steps are drawn over it but are not solid. The slope runs through the middle of every
riser, so your feet are never more than 10 cm off the drawn steps.

| Image | What it shows |
| --- | --- |
| ![](after-terrace-stairs-render.png) | Offline render: terrace stairs from the foot |
| ![](after-terrace-stairs-side-render.png) | Several terrace stairs from the side |
| ![](after-stairwell-render.png) | A stairwell entrance beside a street |
| ![](after-garage-ramp-render.png) | A garage's ground floor, upper floors cut away: the first ramp in plain concrete with side walls |
