# Kinetic impacts on the server

The field build enables impacts when Atlas physics is active. A server can set the world configuration flag `atlasKineticImpacts` to false and restart to disable the new projectile and terrain response. Ordinary Atlas crushing still works. Disabling effects cannot restore damage that has already occurred.

## What breaks

A hit spends the normal component of kinetic energy, ½ m (v · n)², where the surface normal points outwards and the source must be moving into the surface. A glancing blow keeps most of its energy parallel to the face. Each broken block costs the [material table](../AtlasCore/src/Physics/Matter.cs) value for its type and mass. These are estimated fracture costs for the game. The solver does not calculate peak force, stress waves or crack growth.

A projectile cuts along the first face normal through up to 12 contiguous game blocks. An air gap, unknown material, inadequate energy or protected cell stops the cut. There is no explosive radius or harvested loot from the cut. A snow hit wakes the existing avalanche solver if enabled. The slope and snow supply determine whether anything moves.

One connected section directly above a severed support may detach. Atlas checks for a remaining connection, aborts at unloaded boundaries and leaves sections over 72 blocks in place. A free section receives the remaining normal momentum using an inelastic capture approximation. Enabled Heavy World building physics takes precedence over this local collapse and moving-body model. Heavy World tree handling takes precedence for logs.

Moving, unanchored Atlas bodies without an axle probe up to 32 cells each and 256 overall per work window. The probe uses the first collision box in a sampled cell, with an inscribed radius. Empty foliage boxes cannot fracture a wall. The normal translation energy limits the work, even at a rotating tip. A contact can break one cell and reduces the normal speed. Ticks with heavy demand can miss contacts. Every 33 ms callback renews a budget of 48 edits or snow contacts and checks one queued section. The queue can hold 32 sections. These limits do not bound the engine cost of a block callback.

## Integration

Use the server main thread in dimension zero. A trusted mod can retrieve `atlasphysics.impact.v1` from the server API object cache as a `Func<Vec3d,Vec3d,Vec3d,double,double,BlockPos,Vec3d,string,double>`. Supply the following arguments in order.

1. Previous centre and terrain-clipped end centre, in blocks, at most 128 blocks apart.
2. Velocity in blocks per second, mass in kg and collision radius in blocks from zero to two.
3. On a terrain hit, the owning cell and outward axis unit normal returned by [Terrain.Trace](../AtlasCore/src/Flight/Flight.cs). Otherwise pass a null cell.
4. The responsible player's UID. Null is reserved for server-owned sources.

Call once per actual swept segment. Never accept coordinates or energy reports from clients. The caller owns the terrain sweep. A result from zero to one ends the shot at the earlier living contact. A negative result retains the caller's terrain result. A protected target still stops the shot. Chart and preview trajectories must never invoke this service.

Land claims, reinforced blocks, fluids and block entities block edits. A player source must be online and have access. Living impacts use the existing [crushing model](../AtlasCore/src/Runtime/Blows.cs) and the game's damage call. Player hits require PvP, a permitted attacker and a survival target. Detached debris keeps the same attribution. Ordinary game projectiles and third-party entities need their own server adapter to supply mass, velocity and a clipped segment.
