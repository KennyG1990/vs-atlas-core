# Trees fall as a whole

**Expected behavior:** chop the bottom of a tree and the whole tree falls.

**Today:** the game takes the entire tree away at the last stroke of the axe and drops the logs.

## What you see then

1. The last stroke cuts it loose. It creaks, leans, and goes over in two to four seconds, slowly at first and hard at the end.
2. It falls away from whoever cut it, unless it leans or a strong wind pushes it somewhere else.
3. What stands underneath is hit: people and animals by weight and speed, the way falling loads do it already.
4. On the ground its leaves and twigs break off. The trunk stays there as logs lying on their side, ready to be cut up.

You get exactly what the game gives now: the same logs, sticks and saplings, for the same wear on the axe.

## How it works

- The game already knows which blocks belong to the tree (`ItemAxe.FindTree`). Those blocks become a body, as a ship does. Its weight follows from wood and size: ten logs of oak weigh 7.5 tonnes.
- For the first part of the fall it turns about the edge of its stump. After that it is free.
- Only the trunk and thick branches bump into things. Leaves count as a brake in the air and as looks.
- At rest it turns back into blocks on the grid. That is spec [ATLAS 60](https://github.com/KennyG1990/vs-atlas-core/issues/60), and it comes first.

## What it may cost

A tree of 300 blocks is an eighth of our airship, which costs under a millisecond a tick. So less than 0.1 ms, for the few seconds that it falls. At most eight trees fall at once, more wait for their turn.

## Decided

- **A small mod of its own on Atlas Core.** Atlas Core does nothing by itself, and whoever wants falling trees may not want ships.
- **It never breaks into somebody else's land claim.** A tree that would fall there falls the other way, or as the game does it.
- **It does not break buildings at first.** It lies on the roof. Breaking comes with [ATLAS 55](https://github.com/KennyG1990/vs-atlas-core/issues/55), and servers can turn it off.

## Done when

- [ ] Each kind of tree in the game falls as one piece, also on a slope, beside a cliff and next to another tree.
- [ ] Direction is right nine times out of ten in still air.
- [ ] Logs, sticks, saplings and wear are the same as without the mod, counted over 100 trees.
- [ ] Ten people felling at once cost less than 1.5 ms a tick.
- [ ] A tree that comes down in a lake floats.
- [ ] Seen in the running game.
