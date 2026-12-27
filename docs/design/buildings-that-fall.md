# Buildings stand on something, or they fall

**Wanted:** buildings follow the same physics as everything else. Requested on 26 December 2026.

**Today:** take away every wall of a house and the roof stays in the air.

## What you see then

1. Knock out the last post under a roof. It creaks for a moment, tips to the side where nothing holds it, and comes down in one piece with its real weight.
2. What it lands on takes the blow. People and animals are hurt the way falling loads hurt them already. Weak blocks underneath give way.
3. The pieces stay where they fall, at the angle they fall. You can walk on them, tie ropes to them, lift them with a winch, or cut them up.
4. A chest that comes down with the floor still holds what was in it.

The same goes for a bridge with one end cut, a mine without props, a tower that is hit by a ship.

## How it works

- **Natural ground holds.** Rock and grown soil are the anchor. Everything that somebody put there has to be connected to it.
- **When a block goes, we look at its neighbours only.** From each of them a search runs until it reaches the ground. If it can't, everything it found becomes a body, as a ship does, and gravity does the rest.
- **How far something may stick out follows from its material.** Every joint carries the weight behind it, times how far away that weight is. Oak takes about 90 newtons on each square millimetre in bending, brickwork less than 1. So a beam of oak reaches far, and a shelf of brick snaps. The numbers are the real strengths of wood, stone, brick and iron, from the same table as our densities.
- **A blow breaks what is weaker than the blow**, by weight and speed ([impact.md](impact.md)). A trunk through a thatched roof goes through. The same trunk on a stone roof lies there.
- **At rest and out of sight it turns back into blocks**, which costs nothing. Trees do this already.

## What it may cost

Measured with our own search: 0.06 ms for each block lost in a house of 1,500 blocks, 0.5 ms in a castle of 15,000. The limit is 1.5 ms a tick. What goes over waits for the next tick, so a big collapse takes a moment longer and never stops the server.

A piece is at most 3,000 blocks. Something larger comes down in several.

## Decided

- **Nothing that stands today falls by itself.** Only when somebody changes a building is that building looked at.
- **In new worlds it is on, in old worlds off**, until the owner of the server switches it on. There are castles in the air out there.
- **Land claims hold.** Nobody can bring down a claimed house from outside it.
- **Written from scratch**, from the strengths of real materials. No code and no numbers from other mods.

## Order

| Step | What you can do then |
|---|---|
| 1. What hangs on nothing falls | Cut a bridge, take the walls from under a roof |
| 2. What reaches too far snaps | Beams and props mean something when you build |
| 3. What is hit too hard breaks | A tree goes through a roof, a ship through a jetty |

## Done when

- [ ] A roof, a bridge, a balcony and a mine each fall when their last support goes, and not before.
- [ ] 50 ordinary houses, built from the game's own ruins and villages, lose none of their blocks while people live in them.
- [ ] Chests, barrels and doors come down whole, with what they hold.
- [ ] A castle of 15,000 blocks collapses and no tick takes longer than 50 ms.
- [ ] Seen in the running game.
