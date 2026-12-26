# Cloth that behaves like cloth

Requested on 2026-12-26. A plan, nothing of it is built yet.

**Goal:** a sheet of cloth hangs, billows, flaps, drapes over things and tears, and what the wind does to it pulls on whatever it is tied to. Atlas Core does the physics. Other mods decide what it is: a sail, an awning, a parachute, a balloon.

## What a sheet is

- A net of points, about one for each block, held together along the weave and across it. Along the threads it hardly stretches, slantwise it gives.
- It is held at its corners, or anywhere along its edge, by the same ends a rope has: a block, a ship, a hand, or nothing.
- It has a weight for each square block, a strength, and lets some air through.

## Who works out what

| | Server | Each player's game |
|---|---|---|
| Tied to land only | Nothing each tick. A sum now and then: does this wind tear it? | The whole sheet, if it is near enough to see |
| Tied to a ship or a load | A coarse net, 6 by 6 points at most: what it pulls at each corner | The fine sheet, hung from the same corners in the same wind |
| Nobody near, nothing moves | Asleep | Not there |

So two players can see different ripples in the same sail. Its corners, its pull and its holes are the same for everybody.

## Rules

- Wind pushes on each piece by the air that meets it, at real density. No special force for sails.
- It lies on ground, blocks and decks, and does not pass through them. Cloth against cloth is not worked out.
- Pulled harder than it bears it tears at the worst place, and the tear stays.
- People walk through hanging cloth. It is no floor.

## What it may cost

- Server: one sail on a ship under .05 ms a tick, an awning on land nothing measurable.
- A player's game: ten sheets in view under 1 ms a frame.

## Done when

- A sheet hung by two corners hangs in the curve the sum says, within 5 percent.
- In a steady wind the pull on its corners together is the wind's push on it, within 5 percent.
- It drapes over a post and over a ship's rail without passing through.
- Too much wind tears it, and after a restart it is still torn.
- The costs above are measured on a busy computer.
- Seen in the real game: awning, flag and sail in calm air, breeze and storm.
