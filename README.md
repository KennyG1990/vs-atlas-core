<div align="center">

# ATLAS CORE

### The bit of Vintage Story that remembers gravity.

![An airship of 2,255 blocks passing a mountain](docs/media/flyby.gif)

**[What do I get?](#what-do-i-get)** · **[Install it](#install-it)** · **[Build on it](#build-a-mod-on-it)**

</div>

Vintage Story is a world of blocks, and blocks stay where you put them. **Atlas Core takes that back.** It is a real physics engine for things made of blocks: they have weight, they fall, they float, they swing, they fly, they sink. You can walk around on them while they do it.

**Snow slides.** In new worlds loose snow breaks away on a steep slope, runs downhill and piles up at the foot. Worlds from before keep their snow still unless the server sets `Enabled` to `true` in `ModConfig/atlas-snow.json`. [How it works](tests/field/README.md).

**Hard hits do damage.** What flies fast enough cracks, breaks and brings down what it strikes. New worlds have it, older worlds stay as they are unless the world setting `atlasKineticImpacts` is switched on. [How it works](docs/impacts.md).

Companion mods use the same physics.

| | |
|---|---|
| **[Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls)**<br>Airships and boats that you build from blocks and fly yourself. [In the air in ten minutes](https://github.com/KennyG1990/vs-horizons-hulls#fly-in-ten-minutes), even if you have never played before. | ![Airship at sunset](docs/media/dusk.gif) |
| **[RopeWerks](https://github.com/KennyG1990/vs-ropewerks)**<br>Ropes, chains, winches and drawbridges with real tension. [Drop a drawbridge in ten minutes](https://github.com/KennyG1990/vs-ropewerks#drop-a-drawbridge-in-ten-minutes). | ![A load on a sling](docs/media/sling.gif) |
| **[BridgeWerks](https://github.com/KennyG1990/vs-bridgewerks)**<br>Flexible catenary rope bridges, Tibetan 3-rope V-bridges, and overhead suspension spans with live weight, sway and cutting. [Build a bridge in five minutes](https://github.com/KennyG1990/vs-bridgewerks#build-a-bridge-in-five-minutes). | |

## Which mod does what

| | What it is for | What it leaves to the others |
|---|---|---|
| **Atlas Core** (this one) | The physics: weight, air, water, collisions, how a rope pulls and how a blade lifts. Everything else stands on it | It adds no ships and no ropes to build |
| **[RopeWerks](https://github.com/KennyG1990/vs-ropewerks)** | The ropes you build with: coils, chains, winches, hooks, pulleys, ladders, drawbridges | It adds no ships. Ships work without it |
| **[Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls)** | The ships: hulls, balloons, engines, rotors, wings, helm, gauges, berths | It adds no ropes or winches. It works without RopeWerks |

Atlas Core is always required. The other two are your choice: one of them, or both.

## What do I get?

- **Weight that is true.** Density times volume, measured from each block's own shape. A slab weighs half. A chiselled block weighs what is left of it. [Every number has its source](https://github.com/KennyG1990/vs-atlas-core/blob/v0.3.0-rc.13/docs/weights.md).
- **Air that is true.** One real density for everything: lift, drag, propellers, and whatever you drop. It gets thinner with altitude.
- **Water that is true.** A thing floats when it pushes enough water aside. Leave a hole in the hull and the water finds it.
- **Wings and rotors of any shape.** Carve one out of a block. It is measured strip by strip and does what a blade of that shape does.
- **Waves** that lift and roll what floats on them.
- **The sums behind ropes, bridges and axles**: tension, sag, and the moment they break. The ropes and bridges themselves come with [RopeWerks](https://github.com/KennyG1990/vs-ropewerks) and [BridgeWerks](https://github.com/KennyG1990/vs-bridgewerks).
- **Life aboard.** People, animals, chests, fires, forges and doors all keep working on something that moves.
- **A server that stays alive.** An airship of 2,255 blocks in flight costs **about .2 of the 33 milliseconds** a server has for each step. What lies still sleeps, and costs next to nothing. Players only hear about what they can see.
- **A game that stops stuttering.** When you fly fast in single player, the game's own loading thread throws away 350 megabytes a second and stops everything to clean up. Atlas Core talks it out of that. The longest hitch in our test flight went from 1.4 seconds to a tenth of one. Yes, that helps without any ship too.

If something does not fly, we do not cheat. We build a bigger balloon.

## Install it

1. Get **Vintage Story 1.22.8** from [vintagestory.at](https://www.vintagestory.at).
2. Download [Atlas Core 0.3.0-rc.13](https://github.com/KennyG1990/vs-atlas-core/releases/tag/v0.3.0-rc.13) (and optionally [Heavy World 0.1.0-rc.3](https://github.com/KennyG1990/vs-atlas-core/releases/tag/v0.3.0-rc.10) for falling trees, buildings, sliding ground and water), plus any of the companion mods above. **Do not unpack them.**
3. In the game's main menu: **Mod Manager**, **Open Mods Folder**. Drop the zip files in. Start the game again.
4. Follow the ten-minute guide of [the airships](https://github.com/KennyG1990/vs-horizons-hulls#fly-in-ten-minutes) or [the ropes](https://github.com/KennyG1990/vs-ropewerks#drop-a-drawbridge-in-ten-minutes).

On a server it goes into the server's `Mods` folder, and every player needs it too.

This is a **release candidate**: tested hard, on plain servers and in the running game, but not yet by crowds. Coming from version 0.2.0? 0.3.0 comes from another line of work. The inspector window and the hitching commands of 0.2.0 are not in it.

Heavy World requires Atlas Core. Its source has moved to the separate `KennyG1990/vs-heavy-world` repository. Its file is linked in step 2 above.

## Build a mod on it

Add `atlasphysics` to your dependencies and ask for `IAtlasPhysicsApi`. It makes bodies out of blocks, joins them with axles, hangs them on ropes, builds walkable cable-deck spans (`ISpan`), drives winches and tells you every force on them. The whole interface with comments: [IAtlasPhysicsApi.cs](https://github.com/KennyG1990/vs-atlas-core/blob/v0.3.0-rc.13/AtlasCore/src/Api/IAtlasPhysicsApi.cs). [Where it is going](https://github.com/KennyG1990/vs-atlas-core/blob/v0.3.0-rc.13/docs/NORTH-STAR.md).

A mod that knows the weather can tell it the pressure and the humidity of the air at every place, through [AtlasAir](AtlasCore/src/Api/AtlasAir.cs). Balloons, sails and shots then feel them. It takes rising and sinking air from the wind of the game.

You may build on it freely, also for mods of your own. That is what it is for.

## Sounds

Sound effects by [ElevenLabs](https://elevenlabs.io), cut and layered for this mod. Every source is listed: [impacts](docs/impact-audio.md), [avalanches](docs/avalanche-sounds.md), [falling trees](docs/tree-sounds.md).

## Licence

Copyright (c) 2026 Moshine. All rights reserved. Free to use, to run on servers, to film and to build on. Not to be uploaded again or copied from without my agreement. The whole text: [LICENSE](LICENSE).
