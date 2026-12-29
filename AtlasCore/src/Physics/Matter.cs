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
            ["andesite"] = 2770, ["basalt"] = 2900, ["bauxite"] = 2400, ["chalk"] = 2350, ["chert"] = 2560, ["claystone"] = 2070, ["conglomerate"] = 2570, ["flint"] = 2600, ["granite"] = 2700, ["greenmarble"] = 2700, ["redmarble"] = 2700, ["whitemarble"] = 2700, ["halite"] = 2170, ["kimberlite"] = 2470, ["limestone"] = 2650, ["obsidian"] = 2400,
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
        static readonly Dictionary<int, double> knownItems = new();
        /// <summary>Kilograms in a cubic metre of what this block is made of.</summary>
        public static double Density(Block b)
        {
            if (b == null) return 600; lock (known) if (known.TryGetValue(b.Id, out double was)) return was;
            var table = b.BlockMaterial switch { EnumBlockMaterial.Wood => woods, EnumBlockMaterial.Metal => metals, EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => rocks, _ => null }; double d = 0;
            d = b.Attributes?["atlasDensity"].AsDouble(0) ?? 0;          // a block that is not solid through and through says so itself
            if (d <= 0 && !named.TryGetValue(b.FirstCodePart(), out d) && table != null && b.Variant != null) foreach (var v in b.Variant.Values) if (v != null && table.TryGetValue(v, out d)) break;
            if (d <= 0) d = Usual(b.BlockMaterial); lock (known) known[b.Id] = d; return d;
        }

        static bool LookupVariant(IDictionary<string, string> variant, Dictionary<string, double> table, out double d)
        {
            d = 0;
            if (variant == null) return false;
            foreach (var v in variant.Values)
            {
                if (string.IsNullOrEmpty(v)) continue;
                if (table.TryGetValue(v, out d)) return true;
                if (v.StartsWith("native", System.StringComparison.Ordinal) && table.TryGetValue(v.Substring(6), out d)) return true;
            }
            return false;
        }

        /// <summary>Kilograms in a cubic metre of the material an item or block collectible is made of.</summary>
        public static double Density(CollectibleObject item)
        {
            if (item == null) return 600;
            if (item is Block b) return Density(b);
            if (item.Id > 0) lock (knownItems) if (knownItems.TryGetValue(item.Id, out double was)) return was;
            double d = item.Attributes?["atlasDensity"].AsDouble(0) ?? 0;
            string part = item.FirstCodePart() ?? "";
            if (d <= 0 && named.TryGetValue(part, out double nd)) d = nd;
            if (d <= 0)
            {
                if (part is "ingot" or "plate" or "metalrod" or "metalchain" or "metalnailsandstrips" or "metalbit" or "nugget" or "anvil" or "anvilpart" or "pickaxe" or "axe" or "shovel" or "sword" or "blade" or "falx" or "armor" or "gear" or "chisel" or "hammer" or "saw" or "scythe" or "shears" or "spear" or "cleaver" or "knife" or "wrench" or "prospectingpick" or "adze" or "helvehammer" or "metalplate" or "metalscale" or "chain")
                    d = LookupVariant(item.Variant, metals, out double md) ? md : LookupVariant(item.Variant, rocks, out double rd) ? rd : 7850;
                else if (part is "stone" or "ore" or "crushed" or "flint" or "clearquartz" or "gem" or "salt" or "lime" or "quicklime" or "slakedlime" or "borax" or "alum" or "sulfur" or "potash" or "cinnabar" or "lapis" or "sylvite" or "halite" or "powdered" or "mortar")
                    d = LookupVariant(item.Variant, rocks, out double rd) ? rd : LookupVariant(item.Variant, metals, out double md) ? System.Math.Min(md, 4500) : 2600;
                else if (part is "clay" or "fireclay" or "redclay" or "blueclay" or "brick" or "rawclay" or "compost" or "rot" or "ash" or "bonemeal")
                    d = part.Contains("clay") ? 1760 : 1600;
                else if (part is "charcoal") d = 400;
                else if (part is "coal" or "coke" or "lignite" or "bituminous") d = 1350;
                else if (part is "anthracite") d = 1550;
                else if (part is "peat" or "peatbrick") d = 850;
                else if (part is "plank" or "firewood" or "stick" or "bark" or "board" or "beam" or "handle" or "haft" or "axle" or "hoop")
                    d = LookupVariant(item.Variant, woods, out double wd) ? wd : 600;
                else if (part is "leather" or "hide" or "pelt" or "fat" or "beeswax" or "resin" or "tallow" or "candle")
                    d = 860;
                else if (part is "linen" or "cloth" or "flax" or "flaxfibers" or "flaxtwine" or "twine" or "rope" or "coil" or "canvas" or "wool" or "feather" or "paper" or "parchment" or "drygrass" or "cattailtops" or "cattailroot" or "papyrus" or "hay" or "straw" or "reed")
                    d = 300;
                else if (item.NutritionProps != null || part is "grain" or "flour" or "dough" or "bread" or "vegetable" or "fruit" or "legume" or "redmeat" or "poultry" or "bushmeat" or "cheese" or "egg" or "honeycomb" or "berry" or "mushroom" or "seeds" or "pie" or "stew" or "porridge" or "soup" or "jam")
                    d = 500;
                else if (LookupVariant(item.Variant, metals, out double md2)) d = md2;
                else if (LookupVariant(item.Variant, rocks, out double rd2)) d = rd2;
                else if (LookupVariant(item.Variant, woods, out double wd2)) d = wd2;
                else if (item.MaterialDensity > 0) d = System.Math.Clamp(item.MaterialDensity, 150, 3000);
                else d = 600;
            }
            if (item.Id > 0) lock (knownItems) knownItems[item.Id] = d;
            return d;
        }
        /// <summary>Bending strength (modulus of rupture) of dry woods, in MPa (N/mm²).</summary>
        static readonly Dictionary<string, double> woodStrength = new()
        {
            ["kapok"] = 35, ["redwood"] = 52, ["baldcypress"] = 66, ["pine"] = 60, ["larch"] = 75, ["walnut"] = 90, ["birch"] = 86, ["maple"] = 95, ["acacia"] = 105, ["oak"] = 90, ["purpleheart"] = 125, ["ebony"] = 130,
            ["aged"] = 50, ["agedebony"] = 115, ["veryaged"] = 35, ["rotten"] = 20, ["veryagedrotten"] = 12, ["bamboo"] = 80
        };
        static readonly Dictionary<string, double> metalStrength = new()
        {
            ["bismuth"] = 15, ["bismuthbronze"] = 260, ["blackbronze"] = 280, ["brass"] = 240, ["chromium"] = 250, ["copper"] = 220, ["cupronickel"] = 260, ["electrum"] = 160, ["gold"] = 130, ["iron"] = 250, ["meteoriciron"] = 300, ["lead"] = 18, ["molybdochalkos"] = 200, ["nickel"] = 310, ["platinum"] = 180, ["silver"] = 140,
            ["stainlesssteel"] = 450, ["steel"] = 400, ["tin"] = 25, ["tinbronze"] = 280, ["titanium"] = 430, ["uranium"] = 300, ["zinc"] = 110
        };

        /// <summary>What a square metre of it bears when it is bent, in newtons. A block can say it itself, in millions of them.</summary>
        public static double Strength(Block b)
        {
            double own = b?.Attributes?["atlasStrength"].AsDouble(0) ?? 0; if (own > 0) return own * 1e6;
            if (b?.Variant != null)
            {
                var table = b.BlockMaterial switch { EnumBlockMaterial.Wood => woodStrength, EnumBlockMaterial.Metal => metalStrength, _ => null };
                if (table != null) foreach (var v in b.Variant.Values) if (v != null && table.TryGetValue(v, out double mpa)) return mpa * 1e6;
            }
            return b?.BlockMaterial switch { EnumBlockMaterial.Wood => 60e6, EnumBlockMaterial.Metal => 250e6, EnumBlockMaterial.Stone or EnumBlockMaterial.Ore or EnumBlockMaterial.Brick or EnumBlockMaterial.Ceramic => 5e6, EnumBlockMaterial.Ice or EnumBlockMaterial.Glass => 2e6, _ => .5e6 };
        }

        /// <summary>
        /// Bending moment a single 1 m × 1 m block-to-block joint carries before snapping, in N·m.
        /// Derived from real bending/mortar strengths: timber carpentry joints carry ~0.004 m³ of wood MOR (oak ~360 kN·m, ~10 blocks),
        /// lime-mortar brickwork ~0.35 MPa across the full masonry face (~58 kN·m, ~2.5 blocks), natural jointed rock ~1.0 MPa (~167 kN·m, ~3.5 blocks).
        /// </summary>
        public static double JointMoment(Block b)
        {
            if (b == null || b.Id == 0) return 0;
            string code = b.FirstCodePart();
            if (code.StartsWith("slantedroofing")) return 35e3;
            if (code.StartsWith("rock") || code.StartsWith("ore")) return 1.0e6 / 6.0;
            if (code.StartsWith("crackedrock")) return .35e6 / 6.0;
            if (code is "mudbrick" or "mudbrickslab" or "rammed" or "packeddirt" or "drypackeddirt" or "daub" or "cob" or "plaster") return .22e6 / 6.0;
            if (code is "drystone" or "drystonefence") return .30e6 / 6.0;
            if (code is "hay" or "strawbedding") return .04e6 / 6.0;
            return b.BlockMaterial switch
            {
                EnumBlockMaterial.Wood => Strength(b) * .004,
                EnumBlockMaterial.Metal => Strength(b) * .004,
                EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => .42e6 / 6.0,
                EnumBlockMaterial.Brick or EnumBlockMaterial.Ceramic => .35e6 / 6.0,
                EnumBlockMaterial.Glass => .25e6 / 6.0,
                EnumBlockMaterial.Ice => .30e6 / 6.0,
                EnumBlockMaterial.Soil or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel => .08e6 / 6.0,
                _ => .15e6 / 6.0
            };
        }

        /// <summary>
        /// Kinetic energy required to smash through a single world block on impact, in Joules.
        /// A falling tree (~40–450 kJ) smashes through thatch (~5 kJ) and glass (~2 kJ) but stays on stone (~750 kJ).
        /// </summary>
        public static double ImpactEnergy(Block b, double kg)
        {
            if (b == null || b.Id == 0) return 0;
            string path = b.Code?.Path ?? "";
            if (path.StartsWith("slantedroofing-thatch") || path.StartsWith("slantedroofing-agedthatch") || path.StartsWith("slantedroofing-bamboo") || path.StartsWith("slantedroofing-sod")) return 5e3;
            if (path.StartsWith("slantedroofing-slate")) return 750e3;
            if (path.StartsWith("slantedroofing-copper")) return 150e3;
            if (path.StartsWith("slantedroofing-")) return b.BlockMaterial == EnumBlockMaterial.Ceramic ? 40e3 : 25e3;
            return b.BlockMaterial switch
            {
                EnumBlockMaterial.Glass => 2e3,
                EnumBlockMaterial.Plant or EnumBlockMaterial.Cloth or EnumBlockMaterial.Snow or EnumBlockMaterial.Leaves => 5e3,
                EnumBlockMaterial.Ice => 15e3,
                EnumBlockMaterial.Wood => kg < 250 ? 25e3 : 80e3,
                EnumBlockMaterial.Ceramic => kg < 300 ? 40e3 : 200e3,
                EnumBlockMaterial.Soil or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel => 120e3,
                EnumBlockMaterial.Brick => 300e3,
                EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => 750e3,
                EnumBlockMaterial.Metal => kg < 500 ? 150e3 : 2000e3,
                _ => 30e3
            };
        }

        /// <summary>
        /// Safe hydrostatic water depth (blocks/metres below surface) this block's hull shell carries before structural collapse.
        /// Derived from material strength (glass: 22-45 m, wood: 14-42 m, stone: 40 m, copper/iron/steel: 78-143 m); overridable via <c>atlasCrushDepth</c>.
        /// </summary>
        public static double CrushDepth(Block b)
        {
            if (b == null || b.Id == 0) return 15.0;
            double own = b.Attributes?["atlasCrushDepth"].AsDouble(0) ?? 0;
            if (own > 0) return own;
            string path = b.Code?.Path ?? "";
            if (b.BlockMaterial == EnumBlockMaterial.Glass)
            {
                if (path.Contains("quartz", System.StringComparison.OrdinalIgnoreCase)) return 45.0;
                if (path.Contains("leaded", System.StringComparison.OrdinalIgnoreCase)) return 35.0;
                return 22.0;
            }
            return b.BlockMaterial switch
            {
                EnumBlockMaterial.Wood => System.Math.Clamp(Strength(b) / 3.0e6, 14.0, 42.0),
                EnumBlockMaterial.Metal => System.Math.Clamp(Strength(b) / 2.8e6, 20.0, 160.0),
                EnumBlockMaterial.Stone or EnumBlockMaterial.Ore => 40.0,
                EnumBlockMaterial.Brick or EnumBlockMaterial.Ceramic => 28.0,
                EnumBlockMaterial.Ice => 12.0,
                _ => 15.0
            };
        }

        /// <summary>Is it one of the woods, metals or rocks in the table?</summary>
        public static bool Known(string material) => woods.ContainsKey(material) || rocks.ContainsKey(material) || metals.ContainsKey(material);
    }
}
