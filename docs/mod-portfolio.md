# Gameplay mod portfolio

**Checked on 2026-12-24.** Each repo now has a `docs/scope-check.md` that compares the pitch with the game and other mods. The outcome is [three mods instead of seven](three-mods.md), which awaits a decision.

| Mod | In one line | Board |
|---|---|---|
| [Atlas Core](https://github.com/KennyG1990/vs-atlas-core) | Moving, walkable, jointed block structures for the other mods to use. | [Project 70](https://github.com/users/KennyG1990/projects/70) |
| [Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls) | Airships you build from blocks, walk around on and fly yourself. | [Project 71](https://github.com/users/KennyG1990/projects/71) |
| [Iron & Axle](https://github.com/KennyG1990/vs-iron-axle) | Bigger mechanical industry: belts, sawmills, crushers, steam and minecart rails. | [Project 73](https://github.com/users/KennyG1990/projects/73) |
| [Fracture & Foundry](https://github.com/KennyG1990/vs-fracture-foundry) | Temporal rifts you can enter and clockwork Jonas vaults to solve. | [Project 75](https://github.com/users/KennyG1990/projects/75) |
| [Fang & Forge](https://github.com/KennyG1990/FangAndForge) | Monster hunting, directional melee, timed parries, injuries, field medicine, carving & trophy forging. | [Project 79](https://github.com/users/KennyG1990/projects/79) |
| [Wild Pulse](https://github.com/KennyG1990/vs-wild-pulse) | Lasting animal herds, seasonal migration and predators that hunt for a reason. | [Project 74](https://github.com/users/KennyG1990/projects/74) |
| [Watershed](https://github.com/KennyG1990/vs-watershed) | Water that has volume: rivers, dams, sluices, irrigation and floods. | [Project 72](https://github.com/users/KennyG1990/projects/72) |

Each repo has its design in `docs/design/` and one issue per build card.

---

*The rest of this page was moved from [Notion](https://app.notion.com/p/4404618ed15b81c5b91dcf56c73e3ac7) on 2026-12-24 with the wording unchanged. Its claims about the base game had not been checked against 1.22.7.*

> ⚒️ Proposed Gameplay Mod Portfolio created on 2026-12-23 — linked context: [Vintage Story Modding — Discovery Hub](https://app.notion.com/p/4334618ed15b810c99fbce382b481e4d). Every entry below is a **Proposed Concept** (unimplemented, with Phase 0 engine spikes explicitly flagged) architected around **Vintage Story Editor** (`vs-live` live C#, Harmony, 3D model/animation, shader, and headless client/server verification) and built to interlock with **Living Villages (`vs-villagers` + Society Sim)**.

## Why These Six Mods Change the Whole Game

Vanilla Vintage Story already nails primitive-to-steel craft, geology, pottery, smithing, and seasonal survival—yet six structural ceilings still flatten a 100-hour world once a homestead stabilizes:

1. **Logistics stop at backpacks and single-seat boats:** Massive multi-biome continents feel tedious rather than navigable.
2. **Mechanical power stops at windmills, helve hammers, and querns:** There is no physical mid-to-late-game industrial revolution grounded in wood, stone, water, and steam.
3. **Temporal storms reward sitting in a dirt box:** Vintage Story's richest cosmic/clockwork lore lacks playable rift encounters and deep Jonas vaults.
4. **Melee and ranged combat rely on stats and kites rather than tactical timing:** Survival intensity drops once steel armor trivializes hits.
5. **Wildlife spawns and ambushes out of thin air:** The biosphere lacks persistent herds, seasonal migration, and true predator-prey ecology.
6. **Water is decorative static blocks:** Terrain engineering never shapes irrigation, dams, floodplains, or hydropower siting.

Live C# + Harmony + 3D/shader iteration in **Vintage Story Editor** unlocks physics-heavy, feel-sensitive, AI-driven systems that normally collapse under 60-second restart loops.

## How to Navigate This Portfolio

- **Master Portfolio Table & Board:** Open any row in the **Groundbreaking Mods — Master Portfolio** database below for the complete design & technical spec (The Five W's, Moment-to-Moment Player UX, Expected Outcomes vs. Vanilla, Technical Intricacies & Unverified Engine Assumptions, and Greater Game Impact).
- **Individual Mod Boards:** Scroll to the bottom of each mod's specification page for its own dedicated **Design & Build Board** (pre-loaded with Phase 0 Engine Spikes, Core Mechanics, Art/UX, Balance, Editor Capabilities, Ecosystem Synergies, Perf/Persistence, and Verification cards).

## Cross-Mod Ecosystem Architecture

| Mod Concept | Core Shift | Physical Anchor in VS World | Multiplies With | Synergizes With `vs-villagers` |
| --- | --- | --- | --- | --- |
| **Atlas Core (Layer 0)** | Unrestricted rigid, non-rigid & articulated moving sub-grid physics | SubGrid bodies, hinges, bogies, springs, entity hitches, ropes | Required physics substrate for Hulls, Axle, Foundry & Watershed | Host-side ferries, wagons, cranes & drawbridges cleanly isolated from Sim |
| **Horizons & Hulls** | Walkable multi-block ships, cargo wagons, clockwork airships | Shipwright cradle, helm, capstan, cargo deck, ballast | Atlas Core physics, Watershed rivers, Iron & Axle shipyard cranes | Coastal harbors, inter-village maritime trade & migration |
| **Iron & Axle** | Physical waterwheels, steam boilers, belts, minecart rails | Aqueduct flumes, clutches, gears, minecart switches, blast kilns | Watershed river head pressure, Horizons & Hulls freight | Village sawmill, smithy automation & regional resource supply |
| **Fracture & Foundry** | Enterable Rust-World rift pockets & mechanical Jonas vaults | Rift anchors, clockwork tumblers, temporal condensers | Fang & Forge combat, Iron & Axle heavy extraction | Village rift-ward alarms, salvage expeditions & relic trade |
| **Fang & Forge** | Monster hit-zones/carving, directional parry/stagger, weapon reach, trauma & field medicine | Buckler posture, halberd spacing, trophy anvil, splints, tourniquets, poultices | Fracture & Foundry bosses, Wild Pulse pack predators, Aetherkin hunts | Trained town militia, guild hunters & surgeon clinic treatment of injuries |
| **Wild Pulse** | Persistent migrating herds, wolf pack ecology & land pressure | Salt licks, scarecrows, hounds, migratory trails, grazing turf | Fang & Forge hunts, Watershed river crossings | Livestock predation pressure, shepherd patrols & winter pelts |
| **Watershed** | Flowing catchment hydrology, dams, irrigation & floodplains | Sluice gates, stone weirs, clay canals, snowmelt gauges | Iron & Axle millraces, Wild Pulse watering holes | Town canal engineering, drought crop resilience & flood dikes |
