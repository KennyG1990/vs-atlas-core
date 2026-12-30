# Field tests on Vintage Story 1.22.8

Run `python tests/field/build.py` with .NET 10. The standalone trebuchet compiles the same flight, air and material sources under its own namespace. The Atlas ZIP goes in `run/field/mods/`. To also build the separate Creative test mod and server checks, pass the path to a vs-trebuchet checkout or put the two checkouts side by side. Set `VINTAGE_STORY` if the game is outside its default Windows location.

- `python tests/field/host.py full` creates an isolated loopback server, tests the mechanism, terrain, prediction and snow, then reopens the same disposable world.
- `python tests/field/host.py impacts` checks [server kinetic impacts](../../docs/impacts.md), including weak and glancing blows, claims, detachment, a moving block, occlusion and a live creature.
- `python tests/field/host.py blows` checks whom a moving body strikes, also when the server hangs.
- `python tests/field/host.py builds` checks what belongs to a build and what is land.
- `python tests/field/host.py towers` checks that the towers of a suspension bridge bear its cables or give way.
- `python tests/field/host.py ashore` checks that nobody who steps off a low deck goes through the ground, and that a deck which drops away takes nobody into the land.
- `python tests/field/host.py lash` checks that a short chain that is tied down on one body and hauled too far with no more than arms can stretch neither tears nor gets stuck, and that a block with `atlasHangs` touches land, walls and other decks with its own box.
- `python tests/field/host.py loads` checks bodies that lie on each other, on the deck of a bridge and on low edges, sleepers whose ground changes, and what each passes on to the ground.
- `python tests/field/host.py away` checks that somebody who left the game on a ship comes back on its deck, or on the ground when the ship is gone.
- `python tests/field/host.py ways` checks that a way over a bridge onto a ship is found on a busy server too.
- `python tests/field/host.py solo` checks that the Creative mod loads alone.
- `python tests/field/host.py snow` measures a larger slide on a 16 by 12 block slope.
- `python tests/field/host.py off` checks that the server can disable avalanche physics.

`python tests/play/play.py ropes,ship,reload,back,ride` plays in the real game with keys, in the VS Live editor without a screen. It needs the vs-live repository (`VSLIVE_ROOT`). It takes pictures of ropes over edges and measures what fifty of them cost, stands on a ship that sails and sinks, leaves the game aboard and comes back, and rides an elk over a bridge.

Only the scratch harness uses the fixture ZIP. The timing loops exercise the game block accessor on a dedicated server. They do not include rendering, player network traffic or entities. Treat the snow budget as a soft time slice because a single game block write, compilation or scheduler pause can take longer.

## Model boundaries

Projectile flight uses the [NASA drag relation](https://www1.grc.nasa.gov/beginners-guide-to-aeronautics/drag-of-a-sphere/), Atlas gravity and its compressed atmospheric scale. Air density varies along the path. Wind and temperature are snapshots at release. The caller supplies a fixed reference drag coefficient. The preview and server call the same midpoint integrator. Sweeps against expanded terrain boxes can stop early near corners. The solver makes no prediction beyond an unloaded cell.

The snow model tracks loose snow volume in eighths of a block with uniform bulk density. It does not change density when layers combine. It applies the [Voellmy resistance law](https://ramms.ch/ramms-avalanche/friction-parameters/) along each cardinal step. The [SLF reference table](https://ramms.ch/wp-content/uploads/RAMMS_MuXi_Table.pdf#page=2) gives μ = 0.33 and ξ = 1,250 m/s² for a tiny, unchannelled flow below 1,000 m in the ten-year column. This single reference case is an approximation for game terrain. The 30° release condition uses a [general slope criterion](https://www.slf.ch/fileadmin/user_upload/WSL/Mitarbeitende/schweizj/Schweizer_etal_Snow_Avalanches_2021.pdf#page=5) as a proxy for instability. There is no simulation of cohesion, slab fracture, airborne powder dynamics or player burial.

A footstep, nearby placement or break wakes the surface. Motion can carry snow across flat ground. A moving layer mixes inelastically with stationary snow. Deposits remain actual world blocks. Restarts retain deposits but discard in-flight momentum. Changes to natural snowfall and melting still belong to the game.

## Watching a slide

Use matching builds on the server and client. In a disposable Creative world, lay three eighths of snow on each step of a 1:1 slope and step onto a layer. Watch for snow rolling over the lip and spreading at the foot. Repeat on level ground. The flat patch should stay still with no spray.

After each server tick, nearby players receive the layer depths, direction, entry speed and travel time of committed transfers within 80 blocks. The client draws temporary snow surfaces and powder. These visual approximations apply no forces and make no terrain changes. Each client displays up to 256 simultaneous transfers and drops excess visuals. The server continues to move and save the snow normally. A released projectile can wake snow through the shared impact service.
