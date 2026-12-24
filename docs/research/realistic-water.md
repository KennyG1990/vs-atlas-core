# Realistic Water: what it does and what we can learn

Studied 2026-12-24 by reading the decompiled 0.4.0 DLL, its asset files, the mod page with its comments, and our decompiled 1.22.7 engine. Nothing was run in the game. "Unconfirmed" marks anything the code did not settle.

**In short:** it is a much smarter version of the game's own spreading water, not water with an amount. Springs still give endless water, nothing fills up, and flowing water is never more than one block deep. It cannot float a ship higher, fill a lock or flood a hull. We need our own system, and we may borrow ideas but no code.

## What it is

- Realistic Water 0.4.0 by theblondie, released 2026-10-08 for game 1.22.0-rc.8 to 1.22.7. About 36,700 downloads. [Mod page](https://mods.vintagestory.at/show/mod/47649).
- **Licence: none.** The page, the zip and the DLL contain no licence text, and no source link is given. The site's [terms](https://mods.vintagestory.at/terms) say a mod without a licence has all rights reserved. Players may install and use it. We may not copy its code or assets, or reupload it, without the author's permission. Asked for the source in the comments, the author said maybe later.
- Small: one 1,200-line class does the work (`BlockBehaviorRealisticSpreadingLiquid`), plus a copy of the game's spring generator and a compatibility reader for the Watersheds mod.

## What it does

- Water looks up to 20 blocks away for a drop (setting: 5 to 50) and flows towards it. The game looks 3 blocks away.
- One spring can run about 120 blocks on the flat. In the game it is 6.
- Rivers dry up and find a new way when you dam or dig. Slabs, doors and trapdoors steer water.
- Digging a channel two or more blocks wide from a lake extends the lake (can be switched off).
- Settings: mountain springs on/off, lake extension on/off, search distance.

## How it works

- **Storage.** Ordinary blocks in the game's fluid layer, with no extra data. Fresh flowing water becomes a new block, `realisticwater`, with 10 directions x 6 heights x 21 fine steps = 1,260 block types. The fine steps are what make water run 120 blocks. Players see only the 6 heights. Salt water gets the new rules but no fine steps, so it still runs 6 blocks.
- **Update rule** (`SpreadAndUpdateLiquidLevels`). A changed block wakes itself and its neighbours, 75 ms later (125 ms for salt). Each waking block then: starts drying if nothing higher feeds it; otherwise falls if it can; otherwise searches for drops (`FindDownwardPaths`) and flows that way; otherwise spreads in all four directions, one step weaker. It *copies* water. The giver loses nothing.
- **Drying.** A block that lost its feed is first marked step 0, which can't feed anyone, then sinks one height per update. This stops two leftover puddles from feeding each other.
- **Settling.** Blocks sleep when nothing changes. There is no limit on updates per tick. The work runs on the server's main thread.
- **Search cost.** On flat ground with no drop, each update reads at least 2,520 blocks at distance 20, and 15,300 at distance 50 (72 in the game). Block variants are also parsed from text each time.
- **Sources.** A flowing block turns into a full source next to 2 sources, or next to 1 source that has another beside it (`ShouldTurnIntoSource`). The game needs 3, or 2 plus 3 diagonal.
- **Currents.** Only water on its way to a drop has a direction and pushes things. The push is the game's fixed value, whatever the slope or amount.
- **Hooks.** No Harmony patches. A JSON patch replaces the first behaviour of `water` and `saltwater`. `GenRivulets` removes the game's spring generator and puts in a near-identical copy.
- **Saving, network, looks.** Blocks save with the chunk, but pending updates are lost on shutdown, as in the game. Most changes go out in one batch every 100 ms; direction changes go one by one. It uses the game's water model and textures.

## What it doesn't do

- **No amount, no pressure.** Water never rises, so no filling basins, U-tubes or floods that lift things. The author confirms that filling a lock is not possible.
- No rain, evaporation or soaking into soil. The game's farmland still finds the water, because it keeps the liquid code `water`.
- No tides, waves or lake level changes. A drained lake never drops.
- Rapids are untouched, and only fast water turns a waterwheel. The separate addon Realistic Rapids changes that (not studied).
- Buckets and freezing are the game's own. Only full, still source blocks freeze.

**Weak spots in the code**
1. *Phantom drops.* Unloaded chunks read as air, so the search sees a drop there. The game has the same flaw at 3 blocks; here it reaches 20 to 50. I found nothing that corrects it when the chunk loads.
2. *Stale targets.* Found drops are remembered (`pathTargetCache`) and not checked again. The memory is cleared only after 5 seconds without any water update in the world, so on a busy server it keeps growing and water can head for a plugged hole.
3. *Ignored drops.* With one drop 4 blocks straight ahead and another at 3 + 2, the filter discards both and water fans out. Confirmed in my own small model of the rule, not in the game.
4. *Detours.* A path may only move towards the drop, so water can't go around a U-shaped wall.
5. *Sources despite the setting.* `TrySpreadDownwards` can still create sources when lake extension is off.

**Complaints on the page** (298 comments, read by keyword rather than all in full):
- One spring floods a whole area, and new sources keep appearing while players try to wall it in.
- Rivers rise after winters. The code fits this: ice counts as floor, so water spreads over it, and lake extension can turn that spread into sources. One player still sees it with lake extension off, so the full cause is unconfirmed.
- Slow ticks during big spills. An early version was blamed for 1-second ticks.
- Errors with Vintage Engineering.
- Unknown "?" blocks left behind after removing the mod.

## What we can use

Ideas only:
- Wake on change, sleep when settled, at most one pending update per block.
- The two-step drying marker, if we keep any fed-from-a-source water.
- Searching ahead for a drop, so streams form instead of sheets.
- Swapping the behaviour by JSON, and keeping the game's water classes and liquid code. Farmland, buckets, sounds and swimming then keep working.
- The engine's own `GetLiquidBarrierHeightOnSide` for slabs and doors. This belongs to the game, so we can use it directly.

## What we can do better

- **Move water instead of copying it.** Keep an amount per block; the total before and after must match.
- **Treat lakes and seas as one body with one level,** so a big lake costs almost nothing and joined tanks end level. Let the sea be endless.
- **Set a budget per tick,** and save the waiting list with the chunk.
- **Stop at unloaded chunks** and continue when they load.
- **Make push depend on slope and amount,** so floods carry things and wheels feel the river.
- **Show water with the game's own blocks** and keep exact amounts in chunk data. Removing our mod then leaves normal water, not "?" blocks.

## Risks for us

- **Ships and thin sheets.** Atlas Core 0.1.0 counts any fluid block as full water, so a hull over a 1/8-deep sheet floats as if in a lake. From 0.1.1-dev.2 (`FluidHeight`, height / 8) this mod's levels are handled correctly.
- **Its rivers won't carry ships.** Flowing water is at most 6/8 of a block deep. Only source water (lakes, sea, Watersheds rivers) has depth.
- **Running both together.** Both would write the same fluid blocks and patch the same behaviour slot. The engine also keeps only one `RegisterCallbackUnique` per position, so the last mod to register wins. Mark them incompatible once ours exists.
- **Building on it.** We would depend on closed code without a licence, and still lack volume, pressure and filling.
- **Hull flooding** needs water in moving cells. This mod knows only world blocks, so it offers nothing there.
- **Cost.** Water with an amount is harder than this. The author calls tracking water levels too slow for real time, and asks what should happen in unloaded parts of the world. The one-level-per-lake idea is our answer to that, and it is untested.
