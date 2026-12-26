# Atlas Core

Real physics for things built from blocks in Vintage Story. Other mods build on it; by itself it does nothing a player sees.

**Status: release candidate 0.3.0-rc.3**, for Vintage Story 1.22.7. [North star](docs/NORTH-STAR.md)

- **Ships and machines** are groups of blocks that move, turn, collide, and carry people, animals and working blocks.
- **Weight** is density times volume, measured from each block's own model. [Where the numbers come from](docs/weights.md)
- **Real air:** one density for lift, drag, propellers and everything that falls. It gets thinner with height.
- **Water** carries what pushes enough of it aside, and gets into a hull with a hole.
- **Ropes, axles and winches** with tension, wear on edges and breaking loads.
- **Light on the server:** an airship of 2,255 blocks costs about 1.5 of 33 milliseconds a tick, and what lies still sleeps.

**Mods that use it:** [RopeWerks](https://github.com/KennyG1990/vs-ropewerks) and [Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls).

## About version 0.2.0

0.3.0 comes from another line of work than the published 0.2.0. The inspector window and the hitching commands of 0.2.0 are not in it.

## In this folder

- `AtlasCore` is the mod, `docs` says how it works and why, `tests` holds the bench for ropes and paths.
- The checks with ships run from [Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls/tree/holds-and-gauges/tests).

## Licence

Copyright (c) 2026 Moshine. All rights reserved. Free to use, to run on servers and to build on. Not to be uploaded again or copied from without my agreement. The whole text: [LICENSE](LICENSE).
