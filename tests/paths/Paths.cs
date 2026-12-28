// The way about a ship, without the game: what the path map makes of decks, doors, stairs, ladders and rails, and what it costs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.MathTools;

static class Paths
{
    static int failures;
    static void Check(string what, bool ok, string saw) { if (!ok) failures++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}: {saw}"); }

    sealed class Hull
    {
        public readonly Dictionary<(int, int, int), Cuboidf[]> Boxes = new(); public readonly HashSet<(int, int, int)> Rungs = new(), Doors = new(), Hot = new();
        public void Set(int x, int y, int z, params Cuboidf[] b) => Boxes[(x, y, z)] = b.Length > 0 ? b : new[] { new Cuboidf(0, 0, 0, 1, 1, 1) };
        public void Floor(int x1, int x2, int y, int z1, int z2) { for (int x = x1; x <= x2; x++) for (int z = z1; z <= z2; z++) Set(x, y, z); }
        public void Clear(int x, int y, int z) => Boxes.Remove((x, y, z));
        public void Ladder(int x, int y1, int y2, int z) { for (int y = y1; y <= y2; y++) { Set(x, y, z, new Cuboidf(0, 0, 0, 1, 1, .08f)); Rungs.Add((x, y, z)); } }
        public DeckMap Map(Walker w) => new(new DeckMap.Grid(Boxes), w, (x, y, z) => Rungs.Contains((x, y, z)), (x, y, z) => Doors.Contains((x, y, z)), (x, y, z, on) => Hot.Contains((x, y, z)) ? double.PositiveInfinity : 0);
    }
    static readonly Walker man = new(.6, 1.85, .6, 3, true, true), wolf = new(.9, .9, 1.13, 3, false, false), elk = new(1.4, 1.9, 1.2, 3, false, false);
    static string Say(List<DeckMap.Leg> w) => w == null ? "no way" : w.Count > 14 ? $"{w.Count} steps" : string.Join(" ", w.Select(l => $"{Math.Floor(l.At.X)},{l.At.Y:0.#},{Math.Floor(l.At.Z)}{(l.Climb ? "^" : "")}{(l.Door != null ? "|" : "")}"));

    /// <summary>A hull 13 long and 7 wide with a rail, a cabin with a door and a stair, and an upper deck that a ladder leads to as well.</summary>
    static Hull Ship()
    {
        var h = new Hull(); h.Floor(0, 12, 0, 0, 6);
        for (int x = 0; x <= 12; x++) for (int z = 0; z <= 6; z++) if (x is 0 or 12 || z is 0 or 6) h.Set(x, 1, z);                     // the rail
        for (int z = 1; z <= 5; z++) for (int y = 1; y <= 3; y++) h.Set(5, y, z);                                                     // the cabin wall
        foreach (int y in new[] { 1, 2 }) { h.Set(5, y, 3, new Cuboidf(0, 0, 0, .12f, 1, 1)); h.Doors.Add((5, y, 3)); }
        for (int x = 0; x <= 5; x++) for (int z = 0; z <= 6; z++) { h.Set(x, 4, z); if (x == 0 || z is 0 or 6) for (int y = 1; y <= 3; y++) h.Set(x, y, z); }
        h.Ladder(6, 1, 4, 1);                                                                                                         // outside, up to the cabin roof
        return h;
    }

    static void Main()
    {
        V3 P(double x, double y, double z) => new(x + .5, y, z + .5);
        {
            var h = Ship(); var m = h.Map(man); var way = m.Find(P(10, 1, 5), P(8, 1, 1));
            Check("straight over the deck", way is { Count: 4 or 5 } && way.All(l => l.At.Y == 1 && !l.Climb && l.Door == null), Say(way));
            way = m.Find(P(10, 1, 5), P(2, 1, 2));
            Check("into the cabin, through its door", way != null && way.Count(l => l.Door != null) == 1 && way[^1].At.X == 2.5, Say(way));
            var tall = man with { Step = 1.01 }; way = h.Map(tall).Find(P(10, 1, 5), P(2, 1, 2)); Check("also for somebody with long legs", way != null && way.Count(l => l.Door != null) == 1 && way.All(l => !l.Climb), Say(way));
            Check("a wolf opens no door", h.Map(wolf).Find(P(10, 1, 5), P(2, 1, 2)) == null, "no way");
            way = m.Find(P(2, 1, 2), P(3, 5, 3));
            Check("up the ladder onto the roof", way != null && way.Count(l => l.Climb) >= 4 && way[^1].At.Y == 5, Say(way));
            way = m.Find(P(3, 5, 3), P(10, 1, 3));
            Check("and down: over a rail-less edge nobody falls further than need be", way != null && way[^1].At.Y == 1, Say(way));
            Check("a wolf does not climb", h.Map(wolf).Find(P(10, 1, 5), P(3, 5, 3)) == null, "no way");
            Check("nobody is sent overboard", m.Find(P(10, 1, 5), P(10, 0, 10)) == null && m.Find(P(10, 1, 5), P(10, -6, 5)) == null, "no way to a place outside, nor below the hull");
        }
        {
            var h = new Hull(); h.Floor(0, 12, 0, 0, 4); h.Floor(6, 12, 3, 0, 4);
            for (int i = 0; i < 3; i++) h.Set(3 + i, 1 + i, 2, new Cuboidf(0, 0, 0, 1, .5f, 1), new Cuboidf(.5f, .5f, 0, 1, 1, 1));       // three stairs up to the upper deck
            for (int i = 1; i < 3; i++) for (int j = 1; j <= i; j++) h.Set(3 + i, j, 2);
            var way = h.Map(man).Find(P(1, 1, 2), P(9, 4, 2));
            Check("up a flight of stairs", way != null && way[^1].At.Y == 4 && way.All(l => !l.Climb), Say(way));
            way = h.Map(man).Find(P(9, 4, 2), P(1, 1, 2));
            Check("and down again, by the stairs", way != null && way[^1].At.Y == 1 && way.Zip(way.Skip(1)).All(p => p.First.At.Y - p.Second.At.Y < 1.1), Say(way));
            var side = h.Map(man).Find(P(4, 1, 0), P(9, 4, 0));
            Check("not up its side: round to the first step", side != null && side.Any(l => l.At.X < 4 && l.At.Z > 1.9), Say(side));
        }
        {
            var h = new Hull(); h.Floor(0, 6, 0, 0, 4); h.Floor(0, 6, 4, 0, 4); h.Clear(3, 4, 2); h.Ladder(3, 1, 4, 2);
            var way = h.Map(man).Find(P(1, 1, 2), P(5, 5, 2));
            Check("up a ladder through a hole in the deck", way != null && way[^1].At.Y == 5, Say(way));
            h.Boxes[(3, 5, 2)] = new[] { new Cuboidf(0, 0, 0, 1, .1f, 1) }; h.Doors.Add((3, 5, 2));
            way = h.Map(man).Find(P(1, 1, 2), P(5, 5, 2));
            Check("with a hatch on it: opens it", way != null && way.Any(l => l.Door == (3, 5, 2)), Say(way));
            way = h.Map(man).Find(P(5, 5, 2), P(1, 1, 2));
            Check("and down through the hatch", way != null && way.Any(l => l.Door == (3, 5, 2)) && way.Count(l => l.Climb) >= 4 && way[^1].At.Y == 1, Say(way));
        }
        {
            var h = new Hull(); h.Floor(0, 8, 0, 0, 6); for (int z = 0; z <= 6; z++) if (z != 3) h.Set(4, 1, z);
            Check("a gap one block wide lets a man through", h.Map(man).Find(P(1, 1, 3), P(7, 1, 3)) != null, "through");
            h.Clear(4, 1, 5); h.Clear(4, 1, 4);
            var way = h.Map(elk).Find(P(1, 1, 3), P(7, 1, 3)); Check("an elk takes the wide one", way != null, Say(way));
            for (int z = 0; z <= 6; z++) for (int y = 1; y < 3; y++) if (z != 3) h.Set(4, y, z);
            Check("and is stopped by the narrow one", h.Map(elk).Find(P(1, 1, 3), P(7, 1, 3)) == null, "no way");
        }
        {
            var h = new Hull(); h.Floor(0, 8, 0, 0, 2); for (int z = 0; z <= 1; z++) h.Hot.Add((4, 1, z));
            var way = h.Map(man).Find(P(1, 1, 0), P(7, 1, 0)); Check("round the fire, not through it", way != null && way.All(l => !(Math.Floor(l.At.X) == 4 && l.At.Z < 2)), Say(way));
            for (int z = 0; z <= 2; z++) h.Set(4, 1, z, new Cuboidf(.3f, 0, 0, .7f, 1.5f, 1));
            Check("not over a fence", h.Map(man).Find(P(1, 1, 0), P(7, 1, 0)) == null, "no way");
        }
        {
            var h = new Hull(); h.Floor(0, 5, 0, 0, 5); var way = h.Map(wolf).Flee(P(2, 1, 2), P(1, 1, 1), 4);
            Check("fleeing, to the far corner and no further", way != null && (way[^1].At - P(1, 1, 1)).Length >= 4 && way[^1].At.X < 6 && way[^1].At.Z < 6, Say(way));
            way = h.Map(wolf).Flee(P(2, 1, 2), P(1, 1, 1), 40); Check("not over the edge, however great the fear", way != null && way[^1].At.X < 6 && way[^1].At.Z < 6, Say(way));
        }
        {
            // 3,000 blocks: four decks of 45 by 15, with ladders
            var h = new Hull(); for (int d = 0; d < 4; d++) { h.Floor(0, 44, d * 4, 0, 14); for (int k = 5; k < 40; k += 6) for (int z = 0; z <= 14; z++) if (z != 3 + d * 2) h.Set(k, d * 4 + 1, z); if (d > 0) h.Clear(d % 2 == 0 ? 2 : 42, d * 4, 7); }
            for (int d = 0; d < 3; d++) h.Ladder(d % 2 == 0 ? 42 : 2, d * 4 + 1, d * 4 + 4, 7);
            for (int i = 0; i < 60; i++) h.Map(man).Find(P(1, 1, 1), P(40, 13, 12));        // warm
            var m = h.Map(man); var t = Stopwatch.StartNew(); var way = m.Find(P(1, 1, 1), P(40, 13, 12)); double first = t.Elapsed.TotalMilliseconds; t.Restart(); const int n = 200;
            for (int i = 0; i < n; i++) m.Find(P(1, 1, 1), P(40, 13, 12)); double again = t.Elapsed.TotalMilliseconds / n;
            Check($"through a ship of {h.Boxes.Count} blocks and four decks", way != null && first < 20 && again < 2, $"{way?.Count} steps, {m.Looked} places looked at; {first:0.0} ms the first time after a change, {again:0.00} ms after that");
        }
        {
            // #74 unit checks: flared-hull Perimeter() for 1.20-wide wolf (M4), HasSupportAt hazard rejection (M1), HasHeadroomAt walls & doors.
            var wideWolf = new Walker(1.20, .9, 1.13, 3, false, false);
            var h = new Hull();
            h.Floor(0, 4, 3, 0, 4); // deck at y=3 (feet y=4)
            // Flared lower hull / rub-rail sticking out at x=-1, y=1 (2 blocks below deck)
            for (int z = 0; z <= 4; z++) h.Set(-1, 1, z);
            var m = h.Map(wideWolf);
            var per = m.Perimeter();
            Check("flared lower hull does not hide deck gangway edge for 1.20-wide wolf", per.Any(e => e.Spot.X == 0 && e.Spot.Z == 2 && e.Dx == -1 && e.Dz == 0), $"edges={per.Count}");
            h.Hot.Add((2, 3, 2));
            var m2 = h.Map(man);
            Check("HasSupportAt rejects hazardous floor block", !m2.HasSupportAt(new V3(2.5, 4.0, 2.5), .2, 3.5, 4.1) && m2.HasSupportAt(new V3(1.5, 4.0, 2.5), .2, 3.5, 4.1), "hot rejected, clean accepted");
            h.Set(0, 4, 2); // solid rail at x=0, z=2
            h.Set(0, 4, 3, new Cuboidf(0, 0, 0, .12f, 1, 1)); h.Doors.Add((0, 4, 3));
            var m3 = h.Map(man);
            (int, int, int)? hd = null;
            Check("HasHeadroomAt rejects rail and reports door", !m3.HasHeadroomAt(new V3(.5, 4.1, 2.5), .25, 4.1, 5.8, out _) && m3.HasHeadroomAt(new V3(.2, 4.1, 3.5), .25, 4.1, 5.8, out hd) && hd == (0, 4, 3), $"door={hd}");
            // C-R2 regression: solid fence/barrier block whose trouble(..., true) == Infinity must still block Room, Perimeter, and HasHeadroomAt.
            var fh = new Hull(); fh.Floor(0, 4, 0, 0, 4);
            for (int z = 0; z <= 4; z++) { fh.Set(0, 1, z, new Cuboidf(.3f, 0, 0, .7f, 1.5f, 1)); fh.Hot.Add((0, 1, z)); }
            for (int z = 0; z <= 4; z++) { fh.Set(2, 1, z, new Cuboidf(.3f, 0, 0, .7f, 1.5f, 1)); fh.Hot.Add((2, 1, z)); }
            var fm = fh.Map(man);
            Check("unsteppable fence railing (trouble=Inf) blocks Find, Perimeter, and HasHeadroomAt",
                fm.Find(P(1, 1, 2), P(3, 1, 2)) == null
                && !fm.Perimeter().Any(e => e.Spot.X == 0 && e.Dx == -1)
                && !fm.HasHeadroomAt(new V3(.5, 1.1, 2.5), .25, 1.1, 2.8, out _),
                $"way={fm.Find(P(1, 1, 2), P(3, 1, 2))?.Count}, edgeX0={fm.Perimeter().Count(e => e.Spot.X == 0 && e.Dx == -1)}");
        }
        Console.WriteLine($"failures {failures}");
        Environment.Exit(failures == 0 ? 0 : 1);
    }
}
