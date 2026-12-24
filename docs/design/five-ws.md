# Atlas Core: The Five W's

*Moved from [Notion](https://app.notion.com/p/4404618ed15b818dab66ca6008d1acac) on 2026-12-24 with the wording unchanged. Claims about the base game had not been checked against 1.22.7 when this was written.*

### Who

- **Gameplay Mod Authors & System Designers:** Teams building **Horizons & Hulls**, **Iron & Axle**, **Fracture & Foundry**, **Watershed**, and future community mods who currently face writing brittle, mutually incompatible Harmony physics hacks from scratch just to move a chest or platform.
- **Players Seeking Seamless Physical Worlds:** Builders, nomads, merchants, and engineers who hate being glued to static vehicle seats, prevented from placing chests/lanterns/gates on a moving wagon, or stopped from driving a horse-drawn carriage onto a river ferry or crossing a hinged drawbridge.
- **Co-op Crews:** Teams walking onto, building on, fighting across, and hopping smoothly *between* multiple moving grids (boarding a moving ship from a dinghy, transferring cargo crates via swinging crane straight into a coupled railcar).
- **Village Infrastructure Engineers (`vs-villagers`):** Host-side villagers and livestock boarding ferries, drawing cargo carts along village roads, and operating movable portcullis gates cleanly while keeping **Society Sim** 100% free of 3D physics math.
- **Cost & Responsibility Allocation:** `Atlas Core` absorbs the full complexity of Harmony player collision injection, XPBD multi-body joint constraints, network transform smoothing, chunk-edge safety, and world-serialization invariants once cleanly—so content mods pay near-zero boilerplate cost and focus purely on fun mechanics, craft, and aesthetics.

### What

**Atlas Core** delivers five foundational runtime subsystems cleanly packaged as a pure dependency mod (`atlasphysics`):

- **1. Unrestricted Sub-Grid Containers (`EntitySubGridBody` + `SubGridBlockAccessor`):**
  - Captures any connected cluster of standard VS blocks into a lightweight sparse local voxel grid (`BlockId, Light, BlockEntity NBT, LocalMass/InertiaTensor`) that **remains live and mutable while moving**—players can place torches, open/sort chests, cook at firepits, flip switches, chisel planks, repair hulls, or connect chutes *in transit* rather than locking builds behind a "freeze to ride" menu.
  - Exposes `SubGridBlockAccessor : IWorldAccessor` so existing VS blocks, `BlockEntities`, and third-party modded blocks resolve neighbor lookups, raycasts, and `InRangeOfBlock` server checks transparently relative to their moving local grid!
- **2. Rigid + Non-Rigid / Articulated Multi-Body Joint Solver:**
  - Rather than forcing everything into one frozen static cube, `Atlas Core` connects multiple independent sub-grids and live VS entities through an `XPBD` (Extended Position-Based Dynamics) constraint solver running at `PhysicsFrameTime` (`1/60s` sub-stepped):
    - *`Revolute / Hinge Joint`:* Pivoting front steerable horse-carriage axles (`bogies`), drawbridges, swinging ship rudders, cargo davit booms, clockwork dungeon pendulums.
    - *`Ball-Socket & Draft Hitch Constraint`:* Couples a pivoting wagon front axle directly to live **VS entities** (domesticated elk, horses, donkeys, or ox harnesses) with realistic turning radius and backing-up jackknife limits!
    - *`Prismatic / Linear Slider`:* Heavy vertical portcullises, mine-shaft elevators, sliding watertight bulkheads, foundry piston platforms.
    - *`Wheel-Suspension Spring-Damper`:* Ground-tracing sprung wheel contacts allowing carts/carriages to roll smoothly over terrain slopes, cobblestones, and slab ramps without dragging a solid rectangular box across bump edges!
    - *`Rope / Tow Cable Constraint`:* Flexible multi-segment tensile tether tying barges to tugboats, anchors to moorings, or timber rafts down rapids.
    - *`Weld / Dock Latch`:* Rigidly locks two sub-grids together (or docks a ship/elevator flush into static world terrain alignments) with zero runtime jitter until unlatched.
- **3. Nested Grid-on-Grid Transfer (No Hierarchy Walls):**
  - Supports **dynamic carrying between independent grids**: drive an articulated horse-drawn carriage up a sloped hinged ramp straight onto a moving river ferry, chock its wheels (switching wheel friction high or latching temporary dock blocks), sail across the river while the carriage rocks naturally on deck with its elk standing beside the harness, and roll smoothly off onto the far jetty—plus seamless player walk transition across deck seams!
- **4. Walkable Local-Space Entity Physics & Raycast Redirection:**
  - Harmony patches around `EntityBehaviorControlledPhysics`, `CollisionTester`, and client cursor `RayTraceForSelection` intercept any entity near or inside one or more `SubGrid` OBBs: sweeps movement in local grid coordinates (supporting stairs, slabs, railings, tight cabins, slopes), injects linear + tangential angular carry velocity, and redirects block selection/placement/break rays cleanly onto moving blocks!
- **5. Public Authoring API & Dev Test Rig:**
  - Clean public interfaces: `IForceProvider`, `IBuoyancyField`, `IAerodynamicSurface`, `IJointConstraint`, `IGridMassRegistry`, `IGridAssemblyPolicy`.
  - Ships ONLY minimal Creative/Dev-gated test blocks (`atlasphysics:dev-anchor`, `dev-hinge`, `dev-wheel`, `dev-thruster`, `dev-hitch`) for isolated Phase 0 testing and third-party harness validation.
- **Explicit Out-of-Scope Guardrails:**
  - **Zero Survival Gameplay Opinions Inside Physics Core:** `Atlas Core` contains zero recipes, sails, oak planks, coal boilers, fuel consumption rules, repair costs, lore items, or balance loops—all survival craft and economy belong strictly to consumer mods (`Horizons & Hulls`, `Iron & Axle`, etc.).
  - **Zero Soft-Body Squishy Deformable Cloth/Jello Meshes:** "Non-rigid" in `Atlas Core` means **articulated multi-body sub-grids, flexing rope tethers, and spring-suspended wheels/axles** built from crisp VS voxel geometry—not unstable finite-element soft-body jelly that shatters VS lighting and textures.

### When

- **Engine Lifecycle:** Loads first (`priority: Early`) ahead of every vehicle/industrial/world mod; registers `EntitySubGridBody`, `JointConstraintSystem`, `SubGridBlockAccessor`, and Harmony hooks cleanly before world chunks initialize.
- **Runtime Lifecycle (`Zero-Cost Idle Rule`):** When zero moving grids are awake (all ships moored at docks, all carriages parked with brakes engaged), `Atlas Core` puts bodies into **Sleep State**, consuming near-zero (`< 0.02 ms/tick`) CPU until nudged, hitched, fueled, or unlatched.
- **Build Sequence Role:** `Atlas Core` **Phase 0 (`Walkable Moving Platform + Articulated Carriage/Hitch + Chest Sync`)** executes first as the hardened technical prerequisite before `Horizons & Hulls`, `Iron & Axle`, or `Watershed` locks ship moving-grid mechanics!

### Where

- **World & Dimensions:** Operates seamlessly across water surfaces, rough terrain slopes, underground shafts, stepped canal locks, and cross-dimension pockets cleanly via shared `IWorldAccessor` world abstractions.
- **VS 1.22 Verified Engine Baseline:** Decompilation of `VintagestoryAPI.dll`, `VSEssentials.dll`, and `VSSurvivalMod.dll` confirms stock VS 1.22 provides **zero** moving sub-grid physics, **zero** articulated joints, and **zero** walkable deck support: `EntityBoat` uses yaw-only `EntityBehaviorPassivePhysicsMultiBox.AdjustCollisionBoxesToYaw` (`pos.Roll = 0f` in physics, cosmetic rock via `mountAngle` only) and `EntityBehaviorSeatable` snaps players/crates rigidly to fixed seat coordinates (`CollectibleBehaviorBoatableCrate`). `Atlas Core` fills that exact engine hole cleanly!

### Why

- **The Modding Bottleneck:** Every ambitious spatial mod in Vintage Story—walkable airships, horse-drawn caravans, articulated cranes, moving dungeon elevators, dynamic canal barges—hits the exact same brick wall: VS assumes blocks live strictly on integer `(X, Y, Z)` world grids and entities cannot stand/interact on rotating oriented voxel geometry.
- **Why Separating Physics From Content Changes Everything:** If `Horizons & Hulls` baked physics privately inside its ship code, then `Iron & Axle` cranes and `Fracture & Foundry` moving vault rooms would either copy-paste colliding Harmony patches (crashing together) or settle for dead seat-locked hacks. Building `Atlas Core` once makes **every** movable grid in the game share one hardened raycaster, one lag-compensated walkability handler, one persistence format, and one multi-mod live debugging toolchain inside **Vintage Story Editor** (`vs-live`).
