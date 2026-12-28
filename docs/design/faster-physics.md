# Making it faster

Where the time goes, and what could be saved. The server has 33 ms for each tick.

## Done on 2026-12-26

| | Before | After |
|---|---|---|
| Airship of 2,255 blocks, high in the air, a tick | 1.26 ms | .13 ms |
| of that, for one step: forces / ground / collision | .26 / .17 / .09 ms | .029 / .005 / .004 ms |
| The game's own loading thread while a piece of land waits | a whole core, 352 MB of rubbish a second | a seventh of a core, 1 MB |
| Ropes of a ship that flies along, in the player's game | every rope made anew in every frame | only when its shape changes |
| A block placed aboard a large ship: light worked out anew, in the player's game | 43 ms | 4.7 ms |
| Position of a ship, one message | about 155 bytes, to every player | about 97 bytes, to those who can see it. The others hear of it every two seconds |

How:

- **One look at the room around the whole ship.** If there is neither land nor another ship in it, no block of her is checked. Before, every part of her asked.
- **Neighbouring faces catch the wind together.** 1,632 instead of 3,909 on the practice ship. Pushes differ by .4 percent at most, turns by .1. In the water every face stays by itself, because there it matters which are under.
- **Ships that only seem close.** Two balloons side by side have their middles close together and plenty of air between them. The box of one is held against the parts of the other first.
- **The loading thread rests** when a round got nothing done. See [stutter in flight](https://github.com/KennyG1990/vs-atlas-core/issues/75).

## What costs most now

| | Costs |
|---|---|
| Twenty long ropes swinging / lying still | 2.4 / .3 ms a tick |
| Balloon on twelve ropes | .2 to .5 ms a tick |
| Working out the shape after a block has changed | 17 to 43 ms, beside the game, not in it |
| Anything that lies still | nothing |

## Done on 2026-12-28 (Ideas #2 and #5)

| | Before | After |
|---|---|---|
| Twenty long ropes hanging near a player (38 pieces each) | 2.28 ms | 1.69 ms |
| Twenty long ropes hanging > 48 blocks away (17 coarse pieces) | 2.28 ms | 0.53 ms |
| Twenty long ropes lying still | 0.22 ms | 0.03 ms |
| Balloon on twelve ropes, a tick | 0.35 ms | 0.20 ms |
| Lone high-flying airship > 128 + R from all players (20 Hz vs 40 Hz) | 0.037 ms | 0.027 ms (27% less, exact cruise & altitude) |

How:

- **Faster calm sleep & lower idle wake cost (Idea #2):** `RopeLine.End` sleeps after 0.75 s calm (was 1.5 s) with a turning/winding drum guard and zero-allocation `still` copy; calm segments cache terrain walls for 1.2 s (was 0.5 s); sleeping ropes re-check terrain every 5–7 s for 0.20 s (`Rest = 0.55`, was 0.50 s); `RopeYard.Step` pools work/hull/group buffers instead of allocating LINQ pipelines at 40 Hz.
- **Coarser distant ropes with hysteresis (Idea #2):** unloaded free-hanging or loose ropes (no drum/winch, no hull drape, no climbers or hands) switch to `1.8` blocks/piece (cap 20) beyond `48 + length` blocks from all online playing observers and restore `0.8` blocks/piece (cap 48) within `40 + length` blocks; sleeping coarse ropes wake immediately on approach, and client `RopeView` normalizes incoming ropes to canonical fine piece count so coarse-to-fine transitions never truncate length.
- **20 Hz stepping for lone high-flying distant ships (Idea #5):** unanchored, unridden, unjointed, untethered ships with no queued external force/torque > `128 + BoundingRadius` from all online playing observers, with no nearby bodies and 8 blocks of clear air around their true bounding box (checked against both solid terrain and water), step on alternating physics ticks with exact accumulated `bDt = 0.05 s`, reverting immediately to 40 Hz when any player, body, tether, or terrain approaches.

## Ideas, best first

| | What | Should save | Risk |
|---|---|---|---|
| 1 | No ground check for what flies high | **Done** | |
| 2 | **Ropes with fewer pieces where nobody is near**, and calm ropes fall asleep sooner | **Done** | |
| 3 | **Ships on several processor cores.** Ships that are not near each other have nothing to do with each other | with four ships up to three quarters of their time | medium: the game's own data may only be read there |
| 4 | **Only work out the part of the hull that changed** | 43 ms down to a few, so holes and carving show at once | medium |
| 5 | **Fewer steps for ships far from any player** | **Done** | |
| 6 | Smaller messages, and only to those who can see it | **Done** | |

Before each one: measure without other programs running. After it: the same numbers again, and all checks.

**Not worth it:** moving the sums to the graphics card. A server often has none, and the way there and back takes longer than the sums.
