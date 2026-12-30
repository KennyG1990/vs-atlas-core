// Which spaces under cloth hold hot air (no game required): run with -- bags
using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Physics;

static class BagBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
    internal static HullMap Of(HashSet<(int X, int Y, int Z)> cloth) => HullMap.Build(cloth.Select(c => new HullMap.Cell(c.X, c.Y, c.Z, true, true, true, 1, 1)).ToArray());

    /// <summary>A bag 45 long. Below its straight walls the belly steps in a block with every row, so its rows touch each other only at an edge. One mouth at the bottom. With a second one, in the side at a height of four, its ends are open below the walls too.</summary>
    static HashSet<(int, int, int)> Long(bool second)
    {
        var c = new HashSet<(int, int, int)>(); int In(int y) => y >= 3 ? 0 : 3 - y;
        for (int x = 0; x < 45; x++)
        {
            for (int y = 0; y < 9; y++) { c.Add((x, y, In(y))); c.Add((x, y, 8 - In(y))); }
            for (int z = 0; z <= 8; z++) c.Add((x, 9, z)); c.Add((x, 0, 4));
        }
        foreach (int x in new[] { -1, 45 }) for (int y = second ? 3 : 0; y < 9; y++) for (int z = In(y) + 1; z < 8 - In(y); z++) c.Add((x, y, z));
        c.Remove((5, 0, 4)); if (second) c.Remove((30, 4, 0)); return c;
    }

    public static int All()
    {
        bad = 0;
        var one = Of(Long(false)); var two = Of(Long(true));
        // With one mouth all of it is full of air: six rows of 7 between the walls, 5 and 3 in the belly, and the mouth itself. With the second one there is air only above that: four rows.
        int full = 45 * (7 * 6 + 5 + 3) + 1, half = 45 * 7 * 4;
        Check("with one mouth a balloon is one bag", one.Bags.Count == 1 && one.Bags[0].Cells.Count == full, $"{one.Bags.Count} bag, {one.Bags[0].Cells.Count} blocks of air, counted by hand {full}");
        var air = two.Bags.Where(b => b.Volume > 0).ToList(); var bare = two.Bags.Where(b => b.Volume == 0).ToList();
        Check("with a second mouth higher up it is still one, with less air", air.Count == 1 && air[0].Cells.Count == half, $"{air.Count} bags with {string.Join(", ", air.Select(b => b.Cells.Count + " of " + b.Volume))} blocks of air, counted by hand {half}");
        // Whoever draws the balloon needs all of its cloth, also what has no air behind it.
        foreach (var b in bare) { b.Celsius = 15; b.AddHeat(1e9); b.Vent(.5); }
        Check("cloth with no air behind it is listed, and neither warms up nor lifts", bare.Count == 5 && bare.All(b => b.Cells.Count == 0 && b.Skin == 0 && b.MostLiftKg == 0 && b.LiftKg == 0 && b.LossWatts == 0 && b.JoulesPerDegree == 0 && b.Celsius == 15 && double.IsFinite(b.LocalCentre.X + b.LocalCentre.Y + b.LocalCentre.Z)) && two.Bags.SelectMany(b => b.Cloth).Distinct().Count() == Long(true).Count && two.Bags.Sum(b => b.Cloth.Count) == Long(true).Count, $"{bare.Count} pieces, counted by hand 5, {two.Bags.Sum(b => b.Cloth.Count)} of {Long(true).Count} blocks of cloth");
        var cube = new HashSet<(int, int, int)>(); for (int x = 0; x < 5; x++) for (int y = 0; y < 5; y++) for (int z = 0; z < 5; z++) if (x % 4 == 0 || y % 4 == 0 || z % 4 == 0) cube.Add((x, y, z)); cube.Remove((2, 0, 2));
        var small = Of(cube); Check("a small balloon has the space it had", small.Bags.Count == 1 && small.Bags[0].Volume == 125 && small.Bags[0].Skin == 6 * 25 - 1, $"{small.Bags.Count} bag of {small.Bags[0].Volume}, skin {small.Bags[0].Skin}");
        var sail = new HashSet<(int, int, int)>(); for (int x = 0; x < 6; x++) for (int y = 0; y < 6; y++) sail.Add((x, y, 0)); Check("a sail holds no air", Of(sail).Bags.All(b => b.Volume == 0), $"{Of(sail).Bags.Sum(b => b.Volume)} blocks");
        Console.WriteLine(bad == 0 ? "BAG_BENCH ALL PASS" : $"BAG_BENCH {bad} FAILED"); return bad;
    }
}
