# Ropes you can climb, also from a moving ship

Asked for by Ken on 2026-12-24: stop the ship over a spot and rappel down. A plan, nothing here is built yet. All numbers are first guesses.

**A mod of its own.** Ropes are as useful in a cave or on a cliff as below an airship. The rope's physics belong in Atlas Core, the ropes and hooks in their own small mod, and ships simply use them.

## What there is already

| | Does | Does not |
|---|---|---|
| **The game's rope** | Hangs, swings, ties animals and blocks together. You set its length half a block at a time. | Carry a climbing player |
| **The game's rope ladder** | Rolled down from above, block by block, and climbed | Hang from anything that moves |
| [Grappling Hooks](https://mods.vintagestory.at/grapplinghooks) | Hook and climbing rope for 1.22 | Say anything about moving ships |
| [Wanda's Gadgets](https://mods.vintagestory.at/wgmt) | Climb, rappel and swing, up to 1.20 | Say anything about moving ships |
| [VSA - Replica](https://mods.vintagestory.at/show/mod/52674) | Ropes and pulleys between moving ships | Mention climbing them |

A rope that hangs from a flying ship and that people climb is the part nobody describes.

**Atlas Core** has a rope joint between two bodies, or a body and a fixed point. It pulls only when tight. It has no shape in between, and it doesn't carry players.

## Parts

| Part | What it does |
|---|---|
| **Rope drum** | On a rail, a deck or a cliff edge. Right-click lets rope down until it touches the ground. Sneak and right-click hauls it in. |
| **Rope ladder drum** | The same with a ladder. Slower to let down, easier to climb. |
| **Harness** | Lets you slide down fast without hurting your hands, and stop where you like |
| **Cargo hook** | Goes on the end of a rope and lifts a crate, an animal or a smaller body |

## On the rope

- Right-click takes hold. **W** climbs, **S** climbs down, **Shift** slides, **Space** lets go with a jump.
- You swing with the rope. The ship's motion, the wind and your own weight move it.
- Slide too fast without a harness and it burns your hands.
- Your weight hangs from the ship. A small ship feels it.
- If the ship flies off, you go with it. A rope that catches on something goes tight and holds the ship, or breaks.

## How

- The server works out the rope as a short chain of points: weight, wind, blocks in the way, and both ends. One point per 2 blocks.
- Each player's game draws it as a smooth curve and moves its own player along it at once, so climbing doesn't lag.
- A climber's place is kept as *so far along this rope*, the way a place on deck is kept today. That is what stops people from being shaken off on a slow line.

## Order

1. Ordinary ladders aboard a flying ship. They probably can't be climbed today.
2. A rope ladder that hangs below a moving hull.
3. A free rope: climb, slide, swing.
4. The cargo hook.
5. Ropes that hold [balloons](https://github.com/KennyG1990/vs-horizons-hulls/blob/ship-parts/docs/design/balloons-and-fans.md).

## Done when

- A robot player slides 30 blocks down from a ship that [holds its place](https://github.com/KennyG1990/vs-horizons-hulls/blob/ship-parts/docs/design/flight-controls.md) in the wind, and climbs back up.
- The same while the ship flies at 3 blocks a second, at 100 ms and on a stalling line, without being thrown off once.
- Two players on one rope.
- A rope in a cave works with no ship and no ship mod installed.
- A crate of 500 kg is lifted from the ground to the deck, and the ship heels for it.
- 20 ropes in use cost less than 1 ms a tick.
