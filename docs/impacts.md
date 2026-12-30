# Kinetic impacts on the server

New worlds have impacts. A world that was made before Atlas Core had them does not, so that nothing standing in it breaks because of an update. The world configuration flag `atlasKineticImpacts` says which, and a server can set it to true or false and restart. It covers projectiles and the response of the terrain. Ordinary Atlas crushing still works. Disabling effects cannot restore damage that has already occurred.

## What breaks

A hit spends the normal component of kinetic energy, ½ m (v · n)², where the surface normal points outwards and the source must be moving into the surface. A glancing blow keeps most of its energy parallel to the face. Each broken block costs the [material table](../AtlasCore/src/Physics/Matter.cs) value for its type and mass. These are estimated fracture costs for the game. The solver does not calculate peak force, stress waves or crack growth.

A block that breaks this way drops nothing. Its fracture cost is the work of crushing it, and what is left is rubble that nobody builds with. A bombardment would otherwise also leave a heap of items on the ground, each of which the server has to move. Pieces that only lose their support are not broken. They fall as one structure and keep their blocks.

## Failure, travel and rebound

A projectile carries accumulated crushing work. The game estimates the work to break it from its solid volume (mass divided by material density) and the material table's full-block cost. The target uses its own shape and mass. The estimate splits normal work in inverse proportion to the two resistances and caps further damage to the projectile when the target yields. The strength table is a game approximation, not an experimental law.

On penetration, the remaining budget can fracture up to four immediate neighbours in the struck plane. They must each be present, eligible and individually affordable. The local share is capped by D² / (1 + D²), using projectile diameter D in blocks and one block of lateral separation. This is a footprint approximation. It never pays for a distant hit across an air gap. The surviving projectile has to fly there. Nearby pieces may detach, with an impulse limited by the momentum lost in the normal direction and by the work reserved for moving fragments.

An intact solid may return normal motion. The [material model](contact-physics.md) uses both partners, their normal closing speed and the remaining integrity of the projectile. Loose sand, gravel and soil can capture, slow or admit the projectile. A grazing impact can retain sideways motion. Bedrock can return energy only if the stone actually reaches it. Snow uses its existing disturbance cost and transport solver. The caller uses `Terrain.CrossSnow()` to continue toward the bed without paying twice for the same layer.

## Moving structures

Free Atlas bodies sweep a rotating selection of exposed cells against the terrain. Each hit uses the local surface speed and inverse effective mass at the contact. The impulse changes both translation and rotation. A collision can trigger snow motion even if nothing fractures. Snow still needs an active solver and a downhill path. Free body pairs use the existing overlap test, estimate the entry face of a full voxel from relative motion, and apply opposing impulses. Off-centre hits can turn both bodies. Grazing or multiple simultaneous contacts on shaped blocks remain approximate. Ordinary resting contacts remain with the ground solver.

Atlas may remove plain wood, rock or metal at a failed contact. On a moving body it tracks damage at the current contact cell only. It rechecks before removal outside the solver step. Containers, machinery, tagged claim ownership, anchored bodies and the last block of a vehicle are protected. A loose impact fragment may break completely. The cell-removal queue processes at most four candidates per callback. When Heavy World building physics is enabled its handler takes precedence for body impacts against terrain. Its tree option takes precedence for log detachment.

Atlas checks for a free section directly above a severed support, aborts at unloaded boundaries and leaves sections over 72 blocks in place. The solver probes the first collision box of up to 32 exterior cells per moving body, with 256 probes shared across bodies. Every 33 ms callback renews 48 terrain changes or snow contacts and checks one queued section. These limits can miss contacts and do not bound the cost of an engine callback. One unsupported connected structure becomes one moving body.

## Projectile integration

For the material-aware service, use `atlasphysics.impact.v2`. Append the projectile material block ID and cumulative internal work in joules to the v1 inputs below. The return type is `(double Fraction, Vec3d Exit, double Damage, int Target, int Count, double Work)`. Keep Damage between contacts. Fraction −2 rejects a malformed or unavailable source. A nonnegative value terminates at a living hit. With −1 and a terrain hit, a non-null Exit is the new velocity. Resume sweeps from that point, ignoring separating tangencies. Null ends a terrain contact. A free flight step with no terrain continues normally. Count is the number of broken cells. For a resolved terrain hit with Target > 0, Work measures the loss of translational energy, including any internal damage already counted. Never spend it again.

A tangent Exit can mean a skid even when a loose block was broken. The bed absorbs normal motion while friction limits slip. The [shared flight step](../AtlasCore/src/Flight/Flight.cs) advances along a supporting top face and sweeps for new obstacles. A consumer that always subtracts gravity and restarts from the contact can hit the same surface at zero elapsed time. Rebuild standalone consumers that compile this flight source to pick up the skid step. The v2 tuple and the v1 stop-on-contact contract are unchanged.

The original endpoint still supports callers that stop at the first impact and use a single straight fracture channel.

Use the server main thread in dimension zero. A trusted mod can retrieve `atlasphysics.impact.v1` from the server API object cache as a `Func<Vec3d,Vec3d,Vec3d,double,double,BlockPos,Vec3d,string,double>`. Supply the following arguments in order.

1. Previous centre and terrain-clipped end centre, in blocks, at most 128 blocks apart.
2. Velocity in blocks per second, mass in kg and collision radius in blocks from zero to two.
3. On a terrain hit, the owning cell and outward axis unit normal returned by [Terrain.Trace](../AtlasCore/src/Flight/Flight.cs). Otherwise pass a null cell.
4. The responsible player's UID. Null is reserved for server-owned sources.

Call once per actual swept segment. Never accept coordinates or energy reports from clients. The caller owns the terrain sweep. A result from zero to one ends the shot at the earlier living contact. A negative result retains the caller's terrain result. A protected target still stops the shot. Chart and preview trajectories must never invoke this service.

Land claims, reinforced blocks, fluids and block entities block edits. A player source must be online and have access. Living impacts use the existing [crushing model](../AtlasCore/src/Runtime/Blows.cs) and the game's damage call. Player hits require PvP, a permitted attacker and a survival target. A moving body never strikes the animals that pull it: those with the watched attribute `atlasHarnessed` that a rope ties to that same body. Detached debris keeps the same attribution. Ordinary game projectiles and third-party entities need their own server adapter to supply mass, velocity and a clipped segment.
