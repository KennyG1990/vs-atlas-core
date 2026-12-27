# Water: our own, inside Atlas Core

Direction, 2026-12-24: realistic water becomes part of the physics mod. Asked for again on 2026-12-26, together with trees, buildings and the ground ([order](physics-for-the-world.md)). The airship flies, so this can start.

## What comes first

**One test before anything else is built:** a lake of 100,000 blocks, treated as one thing with one level, drains through a hole. It has to cost nothing at rest and under 1 ms a tick while it drains. A few hundred lines show it, without waves and without looks.

- **It passes:** the plan below is built step by step.
- **It fails:** only water near players, dams and locks gets real amounts, and a lake far away stays what it is.

## Why not build on Realistic Water

[Realistic Water](https://mods.vintagestory.at/show/mod/47649) 0.4.0 was read, not run ([full study](../research/realistic-water.md)). It is a smarter version of the game's spreading water:

- Water is **copied, not moved**. A spring never empties and a basin never fills, so it can't work a lock, flood a hull or lift a ship.
- It has **no licence**, so all rights are the author's. We take ideas and no code.
- It would clash with ours. Both change the same water blocks.

## The rules

1. **Water has an amount.** What leaves one block arrives in another. The total before and after is the same.
2. **A lake is one thing with one level.** Its blocks are not calculated one by one. Take water out and the whole lake sinks a little. Two lakes joined by a pipe end level.
3. **The sea has no end.** It takes and gives without changing.
4. **Only moving water costs time.** It wakes when something next to it changes and sleeps when it is level. Each tick has a fixed budget, and what is left waits its turn. The waiting list is saved with the world.
5. **Water stops at the edge of what is loaded** and goes on when the next part loads. The game treats unloaded land as air.
6. **Springs, rain and drying are amounts too.** A spring gives so much a minute. Rain fills, sun and soil take.
7. **Moving water pushes** by how much there is and how fast it runs. The same push works on ships, floating things, animals and waterwheels.

## How it fits what exists

- The world still shows the game's own water blocks, in eight heights. The exact amounts sit in the chunk's own data. Remove the mod and normal water is left.
- Buckets, farmland, swimming, sounds and freezing keep working, because they still see the game's water.
- Hulls already hold water by amount: it runs in over the lowest rim, weighs the ship down and gets bailed out. The world gets the same rule.
- Ships already read the height of the water under each block, so a rising flood lifts them without new code.

## Ideas taken from Realistic Water

- Look ahead for a drop, so water runs in streams and not in sheets.
- Wake on change, then sleep.
- Mark drying water in two steps, so two puddles can't keep feeding each other.
- Use the game's own check for slabs, doors and other half blocks.

## Order of work

| Step | What you can do then | Done when |
|---|---|---|
| 1. Amounts | Empty a pool through a hole and see the level drop | Total the same to the litre after 10,000 moves. Joined pools end level |
| 2. Lakes | Drain a pond, fill a lock, lift a ship with it | A lake of 100,000 blocks costs nothing at rest and under 1 ms a tick while it drains |
| 3. Springs and rivers | Dam a river and the valley fills | A river reaches the sea and stays steady for a year of game time |
| 4. Rain, sun and soil | Ponds after rain, dry creeks in summer | A year of weather neither drowns nor empties the land |
| 5. Push | A burst dam carries off boats and logs | Push matches slope and amount within 10% |
| 6. Looks | Waves that match the height ships float at | The flotation depth matches the design target |

## What could go wrong

- **Cost.** The author of Realistic Water calls tracking water levels too slow for real time. One level per lake is our answer, and it is untested. Step 2 decides. If it fails, only water near players and dams gets amounts.
- **Old worlds.** Rivers made by the game have endless springs. Taking those away could dry up land that people live on. New rules should start in new worlds, or by choice.
- **Other mods.** Anything that also changes water blocks will clash. Name those mods as incompatible.
