# Making it faster

Where the time goes, and what could be saved. Measured on 26 December 2026 with servers of other tests running beside it, so take the numbers as a rule of thumb. The server has 33 ms for each tick.

| | Costs |
|---|---|
| Airship of 2,255 blocks under way | about 0.7 ms a tick, with three of them in the air |
| of that, for one step: ground contact / forces / collision / machinery | 0.14 / 0.12 / 0.06 / 0.01 ms |
| Balloon on twelve ropes | 0.2 to 0.5 ms a tick |
| Twenty long ropes swinging / lying still | 2.4 / 0.3 ms a tick |
| Working out the shape after a block has changed | 43 ms, beside the game, not in it |
| Anything that lies still | nothing |

**So ropes that swing are the most expensive thing we have,** and ground contact comes next.

## Ideas, best first

| | What | Should save | Risk |
|---|---|---|---|
| 1 | **No ground check for what flies high.** One look at the highest ground below is enough | most of 0.14 of 0.33 ms a step for everything that flies | low |
| 2 | **Ropes with fewer pieces where nobody is near**, and calm ropes fall asleep sooner | half or more of the rope cost | low |
| 3 | **Ships on several processor cores.** Ships that are not near each other have nothing to do with each other | with four ships up to three quarters of their time | medium: the game's own data may only be read there |
| 4 | **Only work out the part of the hull that changed** | 43 ms down to a few, so holes and carving show at once | medium |
| 5 | **Fewer steps for ships far from any player** | half for each of them | low |
| 6 | **Smaller messages**: only what has changed, in fewer digits | network, not time | low |

Before each one: measure without other programs running. After it: the same numbers again, and all checks.

**Not worth it:** moving the sums to the graphics card. A server often has none, and the way there and back takes longer than the sums.
