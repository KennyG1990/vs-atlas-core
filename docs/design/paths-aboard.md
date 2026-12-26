# Finding the way aboard

People and animals walk about a ship as they do on land: over decks, up stairs and ladders, through doors and hatches, also while it flies, sails or turns.

## Why a ship needs its own path map

The game looks for a way in the blocks of the world. A ship is not among them: its blocks are kept elsewhere and only appear where the ship is. To the game's search a ship is air, so nobody aboard ever found a way anywhere, and nobody even tried.

## What it does

- **Map.** For each body and each size of walker: where there is a floor with room to stand, and which places lead to which. In the body's own measure, so it stays true while the body moves and tilts. Worked out as it is asked for, and anew when a block changes or a door swings. (`DeckMap`)
- **Walker.** Whatever uses the game's own path finder needs no change. It asks for a place in the world. If it stands on a body, the way is looked for on that body's map. (`DeckWalk`)
- **Doors, hatches and gates** are opened by people and shut behind them, unless somebody stands in them. Animals open nothing. Locked doors, and doors that may break when used, are left alone. A creature's `opensDoors` attribute overrides this.
- **Ladders** are climbed by whoever can climb on land, out through a hatch at the top too.
- **Never overboard.** A place that is not aboard cannot be reached, so nobody sets out for it. Edges are avoided. Fleeing ends at the farthest place aboard.
- **Wandering.** Animals and people pick places aboard. Those that return to where they first appeared, traders for one, have their home aboard once they are aboard.
- **Asleep.** With no player near, the game stops moving creatures. The ship still takes them along.
- **Steps.** Anybody aboard, players too, walks up a step as high as they can on land. Before, everything over a third of a block had to be jumped.

## For other mods

`IAtlasPhysicsApi.Aboard(entity)` tells which body somebody stands on. `FindWayAboard(who, place)` gives the way without walking it.

## Cost

One search over a ship of 3,000 blocks and four decks: about 9 ms the first time after a change, about 1 ms after that. Following a way costs next to nothing.

## Not yet

- Boarding and leaving: the way from the quay to a floating ship and back.
- Work aboard: mods that ask the world for beds, chests or doors near somebody have to ask the ship as well.
- Swimming in a flooded hold.

## Proof

`tests/paths` checks the map without the game. Robot parts `na` (lying still) and `nb` (under way and turning) send a villager and a wolf about a barge.
