# Atlas Core: Expected Outcome & Success Criteria

*Moved from [Notion](https://app.notion.com/p/4404618ed15b818dab66ca6008d1acac) on 2026-12-24 with the wording unchanged. Claims about the base game had not been checked against 1.22.7 when this was written.*

| Engine Dimension | Vanilla VS 1.22 Today | Expected Experience With Atlas Core |
| --- | --- | --- |
| **Vehicle Movement & Walkability** | Seat-locked entities only (`EntityBoat`, `Elk`) using static AABB / yaw-only boxes (`pos.Roll = 0f`) | Walkable arbitrary voxel sub-grids supporting movement, stairs, combat, and multi-crew deck circulation |
| **Non-Rigid / Articulated Assemblies** | Impossible natively (`no joints, hinges, bogies, springs, or tow lines`) | First-class XPBD multi-body joints (`Hinge, Ball-Socket Hitch, Slider, Spring Wheel, Rope, Weld`) |
| **Living Animal & Entity Hitching** | Animals only rideable (`EntityBehaviorRideable`), cannot pull articulated wheeled carriages | Ball-socket & draft harness constraints couple live VS animals smoothly to pivoting multi-axle carts |
| **Grid-on-Grid Transport** | Zero container hierarchy; static mounts only | Unrestricted transfer: drive an articulated wagon onto a moving ferry or walk deck-to-deck between ships |
| **In-Motion Building & Containers** | No moving block entities; blocks must sit on integer static world coordinates | Full `SubGridBlockAccessor` supporting live containers, doors, firepits, lights, & mid-voyage edits |
| **Modder Leverage & Compatibility** | Every mod writes conflicting Harmony hacks or gives up on physics | Single clean community dependency (`atlasphysics`) unifying vehicles, cranes, vaults & locks |

- **Core Benchmarks:** Zero entity deck fall-throughs across 1,000+ moving-deck player steps; `< 1.2 ms/tick` server CPU across `10` active sub-grids + `20` live XPBD joint constraints (`sleeping parked grids < 0.02 ms/tick`); `< 0.08m` client-server deck walk error at `100ms` simulated latency.
- **Automated & Live Verification Proof:** Automated Phase 0–3 harness executing: (a) walkable `5×5` platform cruising + chest open/save/reopen, (b) articulated 2-axle carriage hitched to a live entity rounding sharp S-curves across undulating terrain, (c) driving carriage onto a moving ferry across unloaded chunk boundaries (`x: 0 -> 1024`), and (d) multi-mod dependency verification (`Atlas Core` + mock force mod compiled & packaged together onto standalone stock `VintagestoryServer.exe` + client).
- **Vintage Story Editor Capabilities Proven:** Real-time sub-grid OBB collision wireframe renderer, joint constraint & force vector visualizers in `Eject` mode, simulated latency injection for prediction validation, and **true two-mod live-reload proof** (`updating a consumer IForceProvider mod live without breaking running Atlas Core bodies`).
- **Kill / Pivot Criteria:** If unrestricted arbitrary **Pitch + Roll** local-space player capsule sweeps destabilize VS's camera/animation orientation or trigger insurmountable multiplayer desync (`> 0.25m` slip at `120ms` ping) after Phase 0 Spike 0.1, lock player-walkable grids cleanly to **4-DOF Physics (`X, Y, Z, Yaw` + vertical heave) + Damped Visual Pitch/Roll Cosmetic Tilt** while retaining **100% full articulated 3D joints (`pivoting axles, drawbridges, swings, slopes, cranes, hitches, grid-on-grid`)** cleanly!
