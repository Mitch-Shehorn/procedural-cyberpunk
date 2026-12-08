# 08: Performance refactor

**Working on:** wrapping up the night by cleaning the code up and taking the speed-ups that
everything learned so far made possible. The rule was that the city must come out
exactly the same, block for block.

**Where the time went:** profiling showed most of each column's time going to lots:
- Every column re-resolved every lot within 192 m of itself, even though its neighbors had
  just done the same work.
- The undercity entrance search and the terrace ramps each built their own lot indexes on
  top of that.

**Fix, part 1 (generator):**
- Lots are now one shared field, keyed by place, not by column. It holds:
  - candidates per street;
  - candidates and free ground per 64 m block;
  - each lot's win-or-lose verdict, worked out once.
- The caches keep what is near the player instead of being wiped when they fill up.

**Fix, part 2 (game):**
- Chunks are generated and meshed on background threads, a whole column at a time,
  nearest first.
- The main thread only turns finished columns into nodes, a few milliseconds' worth per
  frame.

| Per column | Before | After |
| --- | --- | --- |
| Building the spawn area | 4.9–6.7 ms | 3.0–3.4 ms |
| Walking, average | 2.0–2.2 ms | 1.1–1.3 ms |
| Walking, typical (median) | 1.2 ms | 0.4–0.5 ms |

**Lesson:** a rule that settles a lot's fate from its direct rivals can be cached per lot.
That made the old "look 192 m around every chunk" radius unnecessary, which made it both
simpler and faster. The occasional slow column (entering a new 160 m entrance region) is
still there, but it no longer stalls the frame because it runs on a worker.

No images: nothing looks different, which was the point.
