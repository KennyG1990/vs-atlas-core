# Field tests on Vintage Story 1.22.8

Run `python tests/field/build.py` with .NET 10. The Atlas ZIP goes in `run/field/mods/`. To also build the separate Creative test mod and server checks, pass the path to a vs-trebuchet checkout or put the two checkouts side by side. Set `VINTAGE_STORY` if the game is outside its default Windows location.

- `python tests/field/host.py full` creates an isolated loopback server, tests the mechanism, terrain, prediction and snow, then reopens the same disposable world.
- `python tests/field/host.py solo` checks that the Creative mod loads alone.
- `python tests/field/host.py snow` measures a larger slide on a 16 by 12 block slope.
- `python tests/field/host.py off` checks that the server can disable avalanche physics.

Only the scratch harness uses the fixture ZIP. The timing loops exercise the game block accessor on a dedicated server. They do not include rendering, player network traffic or entities. Treat the snow budget as a soft time slice because a single game block write, compilation or scheduler pause can take longer.

## Model boundaries

Projectile flight uses the [NASA drag relation](https://www1.grc.nasa.gov/beginners-guide-to-aeronautics/drag-of-a-sphere/), Atlas gravity and its compressed atmospheric scale. Air density varies along the path. Wind and temperature are snapshots at release. The caller supplies a fixed reference drag coefficient. The preview and server call the same midpoint integrator. Sweeps against expanded terrain boxes can stop early near corners. The solver makes no prediction beyond an unloaded cell.

The snow model tracks loose snow volume in eighths of a block with uniform bulk density. It does not change density when layers combine. It applies the [Voellmy resistance law](https://ramms.ch/ramms-avalanche/friction-parameters/) along each cardinal step. The [SLF reference table](https://ramms.ch/wp-content/uploads/RAMMS_MuXi_Table.pdf#page=2) gives μ = 0.33 and ξ = 1,250 m/s² for a tiny, unchannelled flow below 1,000 m in the ten-year column. This single reference case is an approximation for game terrain. The 30° release condition uses a [general slope criterion](https://www.slf.ch/fileadmin/user_upload/WSL/Mitarbeitende/schweizj/Schweizer_etal_Snow_Avalanches_2021.pdf#page=5) as a proxy for instability. There is no simulation of cohesion, slab fracture, powder clouds or player burial.

A footstep, nearby placement or break wakes the surface. Motion can carry snow across flat ground. A moving layer mixes inelastically with stationary snow. Deposits remain actual world blocks. Restarts retain deposits but discard in-flight momentum. Changes to natural snowfall and melting still belong to the game.
