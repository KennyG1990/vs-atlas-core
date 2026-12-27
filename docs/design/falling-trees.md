# Trees fall over

**Wanted:** chop the bottom of a tree and the whole tree falls. It must not burst into blocks: it falls over by physics and stays lying there.

**State, 26 December 2026:** built, in the mod folder [`HeavyWorld`](../../HeavyWorld). All 31 kinds of tree that the game grows from one trunk fall and lie still on a test server. Not looked at in the running game yet.

## What you see

1. The last stroke cuts it loose. The block that the axe went into stays behind as the stump. The rest creaks, leans, and goes over in one to six seconds, slowly at first and hard at the end. Tall trees take longer.
2. It falls away from whoever cut it. A leaning crown and the wind pull it to their side. Where there is a wall or another trunk in the way, it takes the nearest side that has room.
3. What stands underneath is hit by weight and speed: 5 health near the stump of a pine, 24 under its top. A healthy person has 15.
4. **It lies there as it fell**, at its real angle, trunk, branches and leaves. Only leaves that end up inside the ground break off.
5. The axe takes one log at a time. Cut in the middle, it is two trunks, and each goes its own way. Leaves without any wood fall apart.
6. It is heavy like everything else: it rolls, a rope holds on it, a winch drags it, and it floats with half of itself under water.

You get what the game gives: the same logs, about the same sticks and saplings.

## How it works

- The game knows which blocks belong to a tree (`ItemAxe.FindTree`), but it passes over branches that hang low or reach far out. Ours takes them along. Those blocks become a body, as a ship does. Weight follows from the wood: an oak 19 tonnes, a redwood 76.
- It turns about the edge of its stump until it is about 70 degrees over, or hits something. After that it is free.
- Only wood bumps into things. Leaves are a brake in the air, and a falling tree goes through the leaves of others and shakes some off.
- **What lies on its side has no feet.** Ships stand on their underside. A trunk can rest on any corner, and the edge of a stump, a step or a pit can hold it in the middle. Atlas Core had to learn both.
- **A tree lies in its own twigs.** They hold it on a slope where a smooth hull would slide, and take the rocking out of it. A trunk may also hang in the crown of another tree, as real ones do.
- **Out of sight it turns into ordinary logs, lying down.** That happens when nobody has been within 72 blocks for a while, or when more than 40 trunks lie about. What floats stays afloat.

## What it costs

| | Measured |
|---|---|
| Ten trees falling at once, 2,500 blocks | 0.6 to 1.0 ms a tick |
| The same ten, lying still | 0.02 ms |
| The dearest single tree (acacia) | 0.7 ms, on its way and lying |

The very first trees after a server has started cost more, because .NET is still translating the program then.

## Decided

- **A mod of its own on Atlas Core**, working name Heavy World. Buildings, loose ground and water follow in it ([order](physics-for-the-world.md)).
- **It never breaks into somebody else's land claim.** Leaves there stay on.
- **It does not break buildings yet.** It lies on the roof. Breaking comes with [buildings-that-fall.md](buildings-that-fall.md).
- **Felling takes 60 % of the time the game asks for**, because cutting up comes on top. Servers can change that, or switch the trees off, in `ModConfig/heavyworld.json`.
- Bamboo, tree ferns, fruit trees and greenspire cypresses of a single log fall as the game does it.

## Done when

- [x] Each kind of tree in the game falls as one piece (31 of 31).
- [x] Also on a slope, beside a cliff, over the edge of one, in a pit, next to another tree and in a dense wood (three kinds of tree in each).
- [x] Direction is right nine times out of ten in still air (31 of 31).
- [x] As many logs as without the mod: 1,256 from 100 trees, cut up log by log. Sticks and seeds the same but for chance (526 and 55 from 200 trees, the game 438 and 50). The axe loses one stroke more for each tree.
- [x] Ten people felling at once cost less than 1.5 ms a tick.
- [x] A tree that comes down in a lake floats.
- [ ] Seen in the running game.
