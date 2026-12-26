# Physics for things we did not build

What else in the world could follow the same rules as our ships, best first. Gain is what a player does with it, cost is what it takes from the server.

| | What | What it is good for | Cost | Needs |
|---|---|---|---|---|
| 1 | **Trees fall** | Felling becomes something to watch out for | small, for seconds | [falling-trees.md](falling-trees.md) |
| 2 | **What hangs on nothing falls**: cut bridges, roofs without a wall, a mine without props | Building and mining have consequences | 0.06 ms for each block lost in a house of 1,500 | [ATLAS 55](https://github.com/KennyG1990/vs-atlas-core/issues/55) |
| 3 | **Logs and planks float** where they fall into water, and drift with the stream | Felling upstream and catching the wood below | small, they sleep when they lie still | 1, and the game's own currents |
| 4 | **Round things roll**: barrels, boulders, logs on a slope | Traps, moving heavy things on rollers | small | round contact shapes, new |
| 5 | **Falling weight hurts and breaks** by weight and speed | Loads, trees and bridges count | next to nothing | [ATLAS 66](https://github.com/KennyG1990/vs-atlas-core/issues/66) |
| 6 | **Wind moves things**: doors slam, cloth on a line swings, a fire leans | The weather can be felt | none, only on the screen | our wind at any place |
| 7 | **Ice bears so much and no more** | Winter roads with sledges | small | weight per area, we have it |
| 8 | **Things thrown fly by real air**: stones, spears, whatever a trebuchet throws | Range follows from weight and shape | small | our drag |

**Not worth it now**

- **All water as a real fluid.** It would cost more than everything else together. An own system for part of it is [ATLAS 33](https://github.com/KennyG1990/vs-atlas-core/issues/33).
- **Soil and snow that slide.** The game has its own rules for loose ground.
- **Every dropped item as a body.** Thousands of them, and nobody would notice.

**Order:** settling as blocks again (60), then trees, then floating wood. The three of them share most of the work.
