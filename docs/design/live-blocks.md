# Blocks that keep working on a moving body

A chest, a fire or a door aboard a moving ship is the game's own block, run by the game's own code. Nothing is imitated, so blocks from other mods work the same way.

## Where the blocks are

The game has a hidden dimension for moving blocks. Every body gets a **berth** there: a place of its own, south of the map's edge, where its blocks stand as ordinary blocks. The body moves, the berth doesn't.

| | Holds | Does |
|---|---|---|
| **Berth** | Blocks and their contents | Chests, fires, doors, growing, anything that ticks |
| **Body** | Weight, shape, place, speed | Flight, floating, collisions, drawing |

A block placed or broken in the berth changes the body in the same tick: its weight, its balance, its outline and its picture.

## How the ship's place and the berth meet

- **Clicks:** a look that meets the ship becomes a look at the block in the berth. For the length of that one call the player stands in the berth, at the same spot on the deck. Reach, facing and access rights are checked as ashore.
- **What the block does to the world:** things dropped, sounds, light, weather and searches for nearby creatures are carried over to where the ship is.
- **What is seen:** lids, contents and fires are drawn by the game, turned and moved with the ship. Flames, sparks and splinters move with it. Smoke stays behind in the air.

## Saving

The berth itself isn't saved. The ship is saved with what its blocks hold at that moment, and gets a new berth when the world is loaded.

## Not yet

- A block's contents weigh nothing.
- Axles and mills of the base game don't turn aboard. Ship shafts are Horizons & Hulls' own.
- A ship cut in two stays one body.
- Cracks while breaking a block aren't drawn.

Code: `Berths` (where), `BerthYard` (server), `BerthPatches` (both sides), `BerthView` and `BerthParticles` (player's side).
