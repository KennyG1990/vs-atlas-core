# What things weigh

Everything on a moving body weighs **density times volume**. Atlas Core works it out by itself, for every block of the game and of any mod. Only the density of each material is written down ([Matter.cs](../AtlasCore/src/Physics/Matter.cs)). A block is one cubic metre.

## How much is there

| Block | Volume |
|---|---|
| Cubes, slabs, stairs | their boxes |
| Chiselled blocks | every bit that is left, each for its own material |
| Everything else | its 3D model, measured. Where two boxes of the model overlap it counts once |

Two corrections, because models are drawings and not the thing itself:

- **Made things are drawn too thick.** The smallest line in a model is six centimetres. Parts of made things thinner than a quarter of a block count for a third of their thickness. Not for stone and soil, and not for cast metal.
- **Containers are drawn solid.** They count by their walls: wood 2 cm, clay 7 mm, sheet metal 1 mm, stone 8 cm, glass 5 mm. Roofs count as a layer of tiles, shingles, sheet or thatch.

A mod can say it better for its own block: `atlasBoard` is how many cubic metres of its material are in it, `atlasMass` what else it weighs in kilograms. `atlasHangs: true` is for a block that hangs on its neighbour and takes up only part of its place: its weight is in the middle of its collision box, and it touches the ground with the underside of that box. For now it still props its body up a little earlier than that when it tips to its side, and it does not touch the decks of other bodies. Ship planking has `atlasBoard: 0.06`, five centimetres of wood and its ribs.

What lies inside a container (`IBlockEntityContainer`: chests, trunks, crates, barrels, baskets, storage vessels) counts with a bounded stowage scale so cargo matters without absurdly making a single wooden chest of stone weigh thousands of tonnes:

- **Liquids** (barrels, buckets, jugs with `waterTightContainerProps`): `1 kg` per litre (`50 L` barrel = `50 kg`).
- **Solids & items**: each full slot represents `0.0125 m³` of packed cargo (`0.20 m³` for a 16-slot chest), multiplied by an effective density from `Matter.Density` (capped smoothly above `3,000 kg/m³` up to `5,000 kg/m³` for dense metals, and never exceeding a placed block's own mass). A full 16-slot chest weighs roughly `60 kg` of cloth, `100 kg` of grain/food, `150 kg` of oak, `520–540 kg` of stone/ore, and `840–1,000 kg` of metal ingots (hard-capped at `2,500 kg` cargo per container cell). Empty containers add `0 kg`.

## Density, in kilograms per cubic metre

**Wood, dry:** kapok 320 [1], redwood 450 [2], bald cypress 515 [3], pine 530 [2][4], larch 575 [5], walnut 610 [6], birch 650 [2], maple 705 [7], acacia 800 [25], oak 755 [8], purpleheart 905 [9], ebony 955 [10]. Old and rotten wood is an estimate. One tree differs from the next by about a tenth.

**Rock:** granite 2700, andesite 2770, basalt 2900, limestone 2650, chalk 2350, sandstone 2250, slate 2800, marble 2700, rock salt 2170 [11][12], shale 2500, phyllite 2740, bauxite 2400 [13]. Chert 2560, claystone 2070, conglomerate 2570, peridotite 3090, tuff 2110: the mean of many samples [19]. Suevite 2220, the middle of what was drilled at Chicxulub [20]. Travertine 2310, what building stone has to have at least [21]. Kimberlite 2470 [22]. Obsidian 2400 [24]. Scoria 1250 is worked out: a little over half of it is pores [23].

**Metal:** iron and steel 7850, copper 8940, tin bronze 8800, brass 8500, zinc 7135, tin 7280, lead 11340, silver 10490, gold 19320, electrum 13750, nickel 8908, cupronickel 8920, chromium 7190, titanium 4500, bismuth 9750, platinum 21400 [14]. Bismuth bronze 8700 [15]. From the game itself: black bronze 9000, meteoric iron 7800, molybdochalkos 9600, stainless steel 7700, uranium 18900.

**The rest:** wet clay 1760, sand 1555, gravel 1680 [16], packed earth 1600, peat 850, ice 917, glass 2500, leather 860, charcoal 400 [11], sun-dried brick and daub 1700 [17], fired clay and brick 1900 [11], straw and hay 120 [18], soil 1500, snow 350 packed and 150 fresh (estimates).

## Does it make sense?

The robot part `kg` weighs fifty things everybody knows and compares them with real ones, from a torch (1.5 kg) to a block of gold (19.3 t). It fails when one of them is out of range. Run it after every change here.

## Sources

[1] [CIRAD, Ceiba](https://tropix.cirad.fr/FichiersComplementaires/EN/Africa/CEIBA%202023.pdf) · [2] [Engineering ToolBox, wood](https://www.engineeringtoolbox.com/wood-density-d_40.html) · The Wood Database: [3] [cypress](https://www.wood-database.com/cypress/), [4] [Scots pine](https://www.wood-database.com/scots-pine/), [5] [larch](https://www.wood-database.com/european-larch/), [6] [walnut](https://www.wood-database.com/black-walnut/), [7] [maple](https://www.wood-database.com/hard-maple/), [8] [oak](https://www.wood-database.com/white-oak/), [9] [purpleheart](https://www.wood-database.com/purpleheart/), [10] [ebony](https://www.wood-database.com/gaboon-ebony/) · Engineering ToolBox: [11] [solids](https://www.engineeringtoolbox.com/density-solids-d_1265.html), [12] [minerals](https://www.engineeringtoolbox.com/mineral-density-d_1555.html), [14] [metals](https://www.engineeringtoolbox.com/metal-alloys-densities-d_50.html), [16] [earth](https://www.engineeringtoolbox.com/dirt-mud-densities-d_1727.html) · [13] [GeoSci Developers, rocks](https://gpg.geosci.xyz/content/physical_properties/physical_properties_density.html) · Wikipedia: [15] [bismuth bronze](https://en.wikipedia.org/wiki/Bismuth_bronze), [17] [adobe](https://en.wikipedia.org/wiki/Adobe), [18] [straw bales](https://en.wikipedia.org/wiki/Straw-bale_construction) · [19] [Rocscience, rock density tables](https://www.rocscience.com/help/rocfall/documentation/slope/materials/reference-tables/rock-density-tables) · [20] [Christeson and others 2018, Chicxulub peak ring](https://hal.archives-ouvertes.fr/hal-01803718) · [21] [ASTM C1527, travertine](https://cdn.standards.iteh.ai/samples/17453/8f32b60dec0847faa8d94bb858123b9d/ASTM-C1527-02.pdf) · [22] [University of British Columbia thesis, Anuri kimberlite](https://circle.ubc.ca/handle/2429/32686) · [23] [Red Crater, Tongariro](https://researchcommons.waikato.ac.nz/bitstreams/537f0f73-1f92-4016-b23d-cec313a58327/download) · [24] [obsidian](https://en.wikipedia.org/wiki/Obsidian) · [25] [acacia timbers](https://en.wikipedia.org/wiki/List_of_Acacia_species_used_for_timber_production)
