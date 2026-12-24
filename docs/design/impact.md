# Atlas Core: Impact on the Greater Game

*Moved from [Notion](https://app.notion.com/p/4404618ed15b818dab66ca6008d1acac) on 2026-12-24 with the wording unchanged. Claims about the base game had not been checked against 1.22.7 when this was written.*

| Game Pillar | Systemic Effect |
| --- | --- |
| **Exploration & Logistics** | Makes unrestricted multi-block wagons, ships, ferries, and sky-craft viable cleanly across the entire game ecosystem without seat-lock frustration. |
| **Resource Economy & Progression** | Enables real heavy transport chains—hauling timber rafts, minecart trains, and ore barges rather than abstract teleport shortcuts. |
| **Survival & Nutrition** | Turns any ship cabin, caravan wagon, or mobile rig into a living shelter holding real warm firepits, beds, food crocks, and storage. |
| **Base Building & Architecture** | Breaks architecture free from static world voxels—drawbridges lower, gantry cranes pivot, drydocks launch houses-that-sail, and carriages fold ramps cleanly. |
| **Combat & Danger** | Supports fighting directly across rocking decks, rolling wagons, and suspended dungeon bridges without teleport-snapping off platforms. |
| **Seasons & Climate** | Supports interchangeable bogies/runners (`wheels -> winter sled runners`), seasonal barge ferries, and sleeping/anchored winter docks cleanly in physics. |
| **Multiplayer & Co-op** | Turns multi-crew movement, boarding enemy or friend vessels, and shared caravan convoys into smooth server-wide infrastructure. |
| **Living Villages (`vs-villagers` & Society Sim)** | **Preserves Sim Boundary Cleanly:** `Atlas Core` lives 100% on the host physics/runtime side (`vs-villagers` calls `Atlas Core` to dock ferries, hitch town ox-carts, open drawbridges, or anchor cranes), while **Society Sim** remains strictly integer-deterministic (`cargoCapacity, routeDuration, dockState, vehicleAvailable`), never touching quaternions, joints, or OBBs. |

### Anti-Trivialization & Balance Guardrails

- **Automatic Body Sleeping:** Anchored, parked, or chocked grids settle smoothly into zero-cost Sleep State so megastructures don't melt servers when idle.
- **Anti-Clang Impulse Caps & Configurable Limits:** Server config caps max blocks per grid (`e.g., 1,500`), max coupled joints (`e.g., 12`), and per-step impulse magnitudes so griefers cannot crash servers by welding 10,000 explosive sub-grids together.

### Consumer Mod Integration Map

- **Horizons & Hulls:** Built 100% atop `Atlas Core` (`EntitySubGridBody`, articulated carriage kingpin + elk draft hitch, water/air `IBuoyancyField`, sail/burner `IForceProvider`, nested ferry carriage transport).
- **Iron & Axle:** Consumes `Atlas Core` prismatic sliders (`mine elevators`), rotating jib cranes, and coupled train joint springs cleanly without touching Harmony.
- **Fracture & Foundry:** Consumes `Atlas Core` moving dungeon bridge platforms, rising foundry elevators, and rotating puzzle chambers.
- **Watershed:** Pushes `Atlas Core` floating barges, timber rafts, and lock-chamber elevation lifts via clean hydraulic `IBuoyancyField` flow queries.
