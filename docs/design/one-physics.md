# One physics mod

Direction, 2026-12-24: not a ship physics mod and a snow physics mod, but one physics mod. A ship is a thing made of blocks that obeys the same rules as everything else.

## One set of rules

| Rule | Applies to | State |
|---|---|---|
| Weight comes from what a thing is made of | everything | works |
| A fluid pushes up what sits in it: water, or air around hot gas | boats, airships, later floating logs and ice | works, checked against hand calculation |
| Air and water push against what moves through them, by the angle of every outer face | every free body | works |
| Water runs into a hull over its lowest rim and weighs it down | hulls | works |
| Solid things push back where they touch: ground, walls, ceilings and each other | every free body | works; wheeled and hitched bodies still use their own older code |
| Things tip, heel and roll by where the pushes land | every free body | works |
| Loose material has an amount, runs downhill and levels out | water, snow, sand | not started |
| Loose material and solid things push on each other | a hull in a flood, snow on a roof | not started |

## Two ways of calculating, one world

Solid things are few, so each is calculated 20 times a second. Water and snow fill millions of blocks, so they can only be calculated where something just changed, and must stop once they settle. Both live in Atlas Core, and use the same weights and the same fluids.

## Order of work

1. **Solid things.** Move wheeled and hitched bodies onto the same contact rules.
2. **Things that come loose.** A felled tree, a cut bridge or a roof without supports becomes a solid body and falls. This reuses what ships already use, so it is the cheapest big change. Others are already here: [CollapseStory](https://mods.vintagestory.at/show/mod/44900) (beta, updated 2026-12-03) makes buildings fail under load, and [Salty's Falling Trees](https://mods.vintagestory.at/fallingtrees) fells trees. What looks open is a roof or bridge that falls, tips and floats as one piece. Claude therefore proposes water before this step. This remains an open design decision.
3. **Snow, then sand.** The game already stores snow in layers and lets it pile up. Add three rules: slide off when too steep, drift with the wind and pile up against walls, and weigh on roofs and decks.
4. **Water with an amount.** Our own system, planned in [water.md](water.md). Basins fill and drain, dams hold back, floods push things along. This is the biggest and riskiest part.
5. **Waves.** Drawn on each player's computer, with the same wave height used by the server to lift ships.

[Watershed](https://github.com/KennyG1990/vs-watershed)'s water simulation moves here. Watershed keeps the pumps, sluices and farming.

## Air

Air is real air: 1.2 kg in a block at sea level, less on a warm day and less higher up. It is the same air for lift, drag, propellers, wind and whatever falls. Two scales are drawn together, because a world is small: one block of height thins the air like 25 metres, and a stiff wind of the game is 15 blocks a second. What things weigh is worked out from [density and volume](../weights.md).

## The Minecraft Physics Mod as a reference

Its [feature list](https://minecraftphysicsmod.com/features) has ocean waves, snow that takes footprints, flowing liquid, cloth, smoke, and blocks and mobs that break into pieces. The list does not say whether any of it changes the world or only what you see. Take its look as the goal for waves and snow. Ours has to change the world too: snow that loads a roof, water that lifts a boat.

## How to test physics

**By measuring**, where the right answer is known. Each rule gets a check that runs by itself in the real game:

- A floating thing pushes aside its own weight, and comes to rest.
- A ship stops at a wall and never ends up inside it.
- An airship hangs still when its lift equals its weight, and flies fastest where drag equals thrust.
- An airship stops climbing where thinner, warmer air just carries its weight.
- Water and snow: the total amount is the same before and after. Joined tanks end level. No pile stays steeper than it should.
- Nothing gets worse with size: time per step for 1, 4 and 20 bodies, and zero for whatever has settled.
- Everything is the same after saving and reopening.

**By playing**, where there is no right answer: whether it feels heavy, whether the deck is comfortable to walk on, whether steering is fun, whether snow looks right. Validate these properties during play.

## Version 1.23

The [1.23 preview](https://www.vintagestory.at/blog.html/news/v1230-pre1-the-combat-nature-and-fancy-physics-update-r450/) adds the game's own collisions for moving and rotating objects. When it is stable, Atlas Core should use that for walking on decks in place of its own patches.
