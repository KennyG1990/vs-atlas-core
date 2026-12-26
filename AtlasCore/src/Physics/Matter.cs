using System.Collections.Generic;
using Vintagestory.API.Common;

namespace AtlasCore.Physics
{
    /// <summary>
    /// What a cubic metre of everything weighs, in kilograms. One table for all mods, and the only thing about weight that is written down by hand: how much of it is there, the blocks say themselves (see <see cref="Weights"/>).
    /// Sources and which values are estimates: docs/weights.md.
    /// </summary>
    public static class Matter
    {
        /// <summary>Dry, at about twelve percent moisture.</summary>
        static readonly Dictionary<string, double> woods = new()
        {
            ["kapok"] = 320, ["redwood"] = 450, ["baldcypress"] = 515, ["pine"] = 530, ["larch"] = 575, ["walnut"] = 610, ["birch"] = 650, ["maple"] = 705, ["acacia"] = 800, ["oak"] = 755, ["purpleheart"] = 905, ["ebony"] = 955,
            ["aged"] = 500, ["agedebony"] = 900, ["veryaged"] = 400, ["rotten"] = 350, ["veryagedrotten"] = 300, ["bamboo"] = 600
        };
        static readonly Dictionary<string, double> rocks = new()
        {
            ["andesite"] = 2770, ["basalt"] = 2900, ["bauxite"] = 2400, ["chalk"] = 2350, ["chert"] = 2560, ["claystone"] = 2070, ["conglomerate"] = 2570, ["granite"] = 2700, ["greenmarble"] = 2700, ["redmarble"] = 2700, ["whitemarble"] = 2700, ["halite"] = 2170, ["kimberlite"] = 2470, ["limestone"] = 2650, ["obsidian"] = 2400,
            ["peridotite"] = 3090, ["phyllite"] = 2740, ["sandstone"] = 2250, ["scoria"] = 1250, ["shale"] = 2500, ["slate"] = 2800, ["suevite"] = 2220, ["travertine"] = 2310, ["tuff"] = 2110, ["anthracite"] = 1550, ["quartz"] = 2650
        };
        static readonly Dictionary<string, double> metals = new()
        {
            ["bismuth"] = 9750, ["bismuthbronze"] = 8700, ["blackbronze"] = 9000, ["brass"] = 8500, ["chromium"] = 7190, ["copper"] = 8940, ["cupronickel"] = 8920, ["electrum"] = 13750, ["gold"] = 19320, ["iron"] = 7850, ["meteoriciron"] = 7800, ["lead"] = 11340, ["molybdochalkos"] = 9600, ["nickel"] = 8908, ["platinum"] = 21400, ["silver"] = 10490,
            ["stainlesssteel"] = 7700, ["steel"] = 7850, ["tin"] = 7280, ["tinbronze"] = 8800, ["titanium"] = 4500, ["uranium"] = 18900, ["zinc"] = 7135
        };
        // Blocks that are made of something else than what the game files them under.
        static readonly Dictionary<string, double> named = new()
        {
            ["daub"] = 1700, ["plaster"] = 1700, ["cob"] = 1700, ["mudbrick"] = 1700, ["mudbrickslab"] = 1700, ["rammed"] = 1900, ["packeddirt"] = 1600, ["drypackeddirt"] = 1600, ["rawclay"] = 1760, ["peat"] = 850, ["peatbrick"] = 850, ["peatpile"] = 850, ["charcoalpile"] = 400, ["coalpile"] = 1350, ["hay"] = 120, ["strawbedding"] = 120, ["leather"] = 860, ["glacierice"] = 917, ["packedglacierice"] = 917, ["lakeice"] = 917, ["snowblock"] = 350, ["snowlayer"] = 150
        };

        static double Usual(EnumBlockMaterial m) => m switch
        {
            EnumBlockMaterial.Wood => 600, EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => 2600, EnumBlockMaterial.Ceramic or EnumBlockMaterial.Brick => 1900, EnumBlockMaterial.Metal => 7850, EnumBlockMaterial.Glass => 2500, EnumBlockMaterial.Soil => 1500, EnumBlockMaterial.Sand => 1555, EnumBlockMaterial.Gravel => 1680,
            EnumBlockMaterial.Cloth => 300, EnumBlockMaterial.Leaves => 30, EnumBlockMaterial.Plant => 100, EnumBlockMaterial.Ice => 917, EnumBlockMaterial.Snow => 200, _ => 600
        };

        static readonly Dictionary<int, double> known = new();
        /// <summary>Kilograms in a cubic metre of what this block is made of.</summary>
        public static double Density(Block b)
        {
            if (b == null) return 600; lock (known) if (known.TryGetValue(b.Id, out double was)) return was;
            var table = b.BlockMaterial switch { EnumBlockMaterial.Wood => woods, EnumBlockMaterial.Metal => metals, EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => rocks, _ => null }; double d = 0;
            d = b.Attributes?["atlasDensity"].AsDouble(0) ?? 0;          // a block that is not solid through and through says so itself
            if (d <= 0 && !named.TryGetValue(b.FirstCodePart(), out d) && table != null && b.Variant != null) foreach (var v in b.Variant.Values) if (v != null && table.TryGetValue(v, out d)) break;
            if (d <= 0) d = Usual(b.BlockMaterial); lock (known) known[b.Id] = d; return d;
        }
        /// <summary>What a square metre of it bears when it is bent, in newtons. A block can say it itself, in millions of them.</summary>
        public static double Strength(Block b)
        {
            double own = b?.Attributes?["atlasStrength"].AsDouble(0) ?? 0; if (own > 0) return own * 1e6;
            return b?.BlockMaterial switch { EnumBlockMaterial.Wood => 60e6, EnumBlockMaterial.Metal => 250e6, EnumBlockMaterial.Stone or EnumBlockMaterial.Ore or EnumBlockMaterial.Brick or EnumBlockMaterial.Ceramic => 5e6, EnumBlockMaterial.Ice or EnumBlockMaterial.Glass => 2e6, _ => .5e6 };
        }

        /// <summary>Is it one of the woods, metals or rocks in the table?</summary>
        public static bool Known(string material) => woods.ContainsKey(material) || rocks.ContainsKey(material) || metals.ContainsKey(material);
    }
}
