# 15: Tester demo

**Working on:** turning the prototype into something a few recruited testers can download
and play, and report back on.

**What was added:**
- **Start menu:** a world seed of letters and digits, pre-filled with RAINCITY. "Generate
  random" rolls a new one, and "Generate world" starts. The same seed always makes the same
  city, so testers can share where they were.
- **Level start:** new players now start on a level street, downtown if one is near,
  instead of the hilliest spot nearby.
- **Pause menu (Esc):** resume, the seed, mouse sensitivity (remembered between sessions),
  controls, back to the start menu, quit.
- **Version and seed on screen**, bottom right, always: every screenshot says which build
  and city it shows.
- **Report key (F12):** saves a screenshot to "Deniable Reports" on the desktop, named with
  the version, seed and position.
- **Windows build on GitHub:** pushing a version tag builds the Windows zip, with a
  "READ ME FIRST" for testers, and attaches it to a release.
- Every pull request now also compiles the game's scripts against the real Godot SDK, so
  script mistakes show up before they reach the editor.

**Lesson:** a demo for strangers needs a way in (a start screen), a way out (quit), and a
way to tell you exactly what they saw (version, seed, position in every screenshot).
