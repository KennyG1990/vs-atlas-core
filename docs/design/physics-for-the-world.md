# Physics for things we did not build

The world follows the same rules as our ships: trees, buildings, the ground and the water. The rule for all of it: calculate what somebody can play with, fake the rest, and look at the server's time first.

It comes as a mod of its own on Atlas Core, with the working name **Heavy World**. Atlas Core does nothing by itself, and whoever wants a heavy world may not want ships. A server can switch each part on and off.

## In this order

| | What | What it is good for | Cost | Where |
|---|---|---|---|---|
| 1 | **Trees fall over** and stay lying | Felling becomes something to watch out for. Trunks can be floated and hauled | 0.1 ms a tick for each tree on its way, nothing at rest | [falling-trees.md](falling-trees.md), built |
| 2 | **Buildings** need something to stand on | Building and mining have consequences | at most 1.5 ms | [buildings-that-fall.md](buildings-that-fall.md) |
| 3 | **Loose ground** slides | Digging, embankments, landslides | at most 0.3 ms | [loose-ground.md](loose-ground.md) |
| 4 | **Water** has an amount and a level | Dams, locks, floods, drained mines | open, the first test decides | [water.md](water.md) |

**Why this order.** Buildings use what trees already need: cut loose, fall, lie there, turn back into blocks. The ground needs only sums. Water is the largest piece of work and the only one of which nobody knows yet whether a server can carry it.

## Small ones, whenever they fit in

| What | What it is good for | Cost | Needs |
|---|---|---|---|
| **Round things roll**: barrels, boulders, logs on a slope | Traps, moving heavy things on rollers | small | round contact shapes, new |
| **Wind moves things**: doors slam, cloth on a line swings, a fire leans | The weather can be felt | none, only on the screen | our wind at any place |
| **Ice bears so much and no more** | Winter roads with sledges | small | weight per area, we have it |
| **Things thrown fly by real air**: stones, spears, whatever a trebuchet throws | Range follows from weight and shape | small | our drag |

**Not worth it:** every dropped item as a body. Thousands of them, and nobody would notice.
