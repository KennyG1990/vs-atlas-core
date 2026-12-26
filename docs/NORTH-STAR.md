# Atlas Core (`atlasphysics`): North Star

## What We Are Building

**Atlas Core** is a standalone Layer-0 reusable physics foundation mod (`modid: atlasphysics`) for Vintage Story `1.22.7+`. It provides unrestricted, walkable, mutable, articulated multi-grid physics (`EntitySubGridBody`, `XPBD` multi-body constraints, local-space entity walkability & carry, in-motion block editing/containers, network replication, and save persistence) so players, dedicated servers, and downstream gameplay mods can build sailing ships, airships, steerable horse carriages, coupled trains, drawbridges, cranes, and nested vehicles carried inside other moving vehicles.

- **Design** (moved from [Notion](https://app.notion.com/p/4404618ed15b818dab66ca6008d1acac) on 2026-12-24):
  - [Five Ws](design/five-ws.md): who it is for, what it adds, when, where and why
  - [Gameplay](design/gameplay.md): what playing it feels like
  - [Outcomes](design/outcomes.md): targets, benchmarks and when to stop
  - [Technical](design/technical.md): engine work and unproven assumptions
  - [Impact](design/impact.md): effects on the rest of the game, balance limits and links to other mods
  - **[One physics mod](design/one-physics.md): the shared rules, the order of work and how to test them**
  - [Ropes you can climb, also from a moving ship](design/ropes.md), as a small mod of its own
  - [Finding the way aboard](design/paths-aboard.md): how people and animals get about a ship
  - [What a server can carry](design/what-a-server-carries.md): wings, waves, breaking and flowing water, measured, with a limit for each
- **All seven mods:** [mod portfolio](mod-portfolio.md)
- **[Three mods instead of seven](three-mods.md): a proposal for which mods to build**
- **GitHub Project Board:** [Project 70 (`vs-atlas-core`)](https://github.com/users/KennyG1990/projects/70)

## Non-Negotiable Principles

1. **Physics Never Dictates Gameplay:** `atlasphysics` owns zero survival recipes, sails, engines, coal/fuel consumption, damage balance, or lore. Creative/dev rig tools and blocks are cleanly isolated behind Creative/Dev usage, while all survival craft belongs strictly to consumer mods (`Horizons & Hulls`, `Iron & Axle`, `Fracture & Foundry`, `Watershed`).
2. **100% Standalone & Private-Server Transferable:** The built archive (`atlasphysics_0.1.0.zip`) depends solely on stock Vintage Story `1.22.7` (`VintagestoryAPI.dll`, `VSEssentials.dll`, `VSSurvivalMod.dll`, bundled `Lib/0Harmony.dll`) with **zero** `.cs` source files and **zero** references to Vintage Story Editor (`VsLive`, `LiveCore`, localhost ports, or dev paths). Dropping the ZIP into any dedicated server's `Mods/` folder and players' clients works identically to single-player or live editor runs.
3. **Strict Server/Client Side Isolation & Clean Teardown:** Server and client sub-grid registries stay strictly separated by `EnumAppSide` so integrated hosts/editors never race threads. `ModSystem.Dispose()` unpatches all Harmony hooks, disposes GPU mesh references cleanly, and supports live hot-reloading without leaking state.
4. **Unrestricted Walkability & Articulation Without Clang:** Entities walk freely across decks, step smoothly, sneak safely at moving edges, interact with chests/blocks in motion, hitch live animals to pivoting front axles via `EntityDraftHitch` + `RevoluteHinge`, roll over terrain or moving ferry decks via `WheelSuspension` (`grid-on-grid`), and enforce strict impulse/speed/cycle limits (`WeldDock` DAG check + anti-Clang caps) plus idle sleeping (`< 0.02 ms/tick` idle).
5. **Real where it makes play, faked where nobody can tell** (Ken, 2026-12-25). No difficulty for its own sake. Before something is simulated it has to answer yes to one of these: does a player do something with it, does it surprise in a good way, would a fake be noticed? If not, it is a number and a picture. The server's budget in [what a server can carry](design/what-a-server-carries.md) comes before a new idea. Kept real: ropes against ships, ground and people. Faked: rope wound on a drum, waves, spray, anything at rest or far from everybody.

## Phases & Layers

| Layer / Phase | Scope |
|---|---|
| **P00 Spikes -> P01 Core Sub-Grids** | Sparse `SubGridBody` voxels + NBT, walkable Harmony `CollisionTester` + `CarryStep`, client `SubGridRenderer`, `/atlas` commands & `/atlas selftest` |
| **P02 Articulated Joints** | 6-constraint `XPBD` solver (`RevoluteHinge`, `EntityDraftHitch`, `PrismaticSlider`, `WheelSuspension`, `RopeTether`, `WeldDock` w/ cycle rejection) & nested grid-on-grid support |
| **P03 Multiplayer & Ecosystem** | `ProtoBuf` channel sync (`atlasphysics`), `.vcdbs` SaveGame persistence, public `IAtlasPhysicsApi` + `IForceProvider` / `IBuoyancyField`, clean ZIP verified on stock `VintagestoryServer.exe` |
