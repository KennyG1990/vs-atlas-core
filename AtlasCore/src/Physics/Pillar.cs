using System;
using System.Collections.Generic;

namespace AtlasCore.Physics
{
    /// <summary>One block of a pillar: the bending moment the joint of a full block bears, the pressure in newtons on a square metre, what it weighs, whether it is the ground, how much of its square metre it fills, and whether it is earth. A fence post fills a sixteenth.</summary>
    internal readonly record struct PillarBlock(double Joint, double Press, double Kg, bool Ground, double Area = 1, bool Earth = false);

    /// <summary>A pull somewhere on a pillar, in newtons, with where it takes hold. A stay only holds against others: up to as much, and only the way it points.</summary>
    internal readonly record struct PillarPull(V3 At, V3 Force, bool Stay = false);

    /// <summary>
    /// What stands under a block, down to the ground, and what it bears. A pillar is a beam that is held at its foot: the pull at its top, times the height, bends every joint on the way down, and the
    /// weight on it presses the joints together. A foot twice as wide bears four times the moment. A stay to the ground takes the sideways pull away, then only the weight is left.
    /// </summary>
    internal sealed class Pillar
    {
        /// <summary>How far a pillar may spread from the block at its top, and how deep it is followed down.</summary>
        internal const int Wide = 4, Deep = 96;
        /// <summary>Solid as far as a pillar may spread, so many heights in a row: that is a hill or a great building, and no pillar any more. A floor is thinner.</summary>
        const int Massive = 3;

        readonly struct Cell { public readonly int X, Z; public readonly PillarBlock B; public Cell(int x, int z, PillarBlock b) => (X, Z, B) = (x, z, b); }
        readonly List<(int Y, List<Cell> Cells)> levels = new();
        readonly HashSet<(int, int, int)> all = new();
        public int TopX { get; private set; } public int TopY { get; private set; } public int TopZ { get; private set; }
        /// <summary>It reaches the ground. One that ends in the air bears nothing.</summary>
        public bool Stands { get; private set; }
        public int Height => levels.Count;
        public bool Has(int x, int y, int z) => all.Contains((x, y, z));
        /// <summary>Changes when a block of it does that bears something. What lies beside it does not count.</summary>
        public long Mark { get; private set; }

        /// <param name="block">What is at a place. Nothing, if nothing solid is there.</param>
        /// <param name="wide">How far it may spread to the sides.</param>
        public static Pillar Under(int x, int y, int z, Func<int, int, int, PillarBlock?> block, int wide = Wide)
        {
            var land = new Dictionary<(int, int, int), bool>(); PillarBlock? At(int bx, int by, int bz) => block(bx, by, bz) is not { } b ? null : b.Earth && Land(block, land, bx, by, bz) ? b with { Ground = true } : b;
            var p = new Pillar { TopX = x, TopY = y, TopZ = z }; if (At(x, y, z) is not { } top) return p;
            if (top.Ground) { p.Stands = true; return p; }
            var seeds = new List<(int X, int Z)> { (x, z) }; long mark = 17; int massive = 0;
            for (int h = y; h > y - Deep && seeds.Count > 0; h--)
            {
                var cells = new List<Cell>(); var seen = new HashSet<(int, int)>(); var queue = new Queue<(int X, int Z)>(); bool ground = false;
                foreach (var s in seeds) if (seen.Add(s)) queue.Enqueue(s);
                int first = queue.Count;
                while (queue.Count > 0)
                {
                    var (cx, cz) = queue.Dequeue(); bool seed = first-- > 0;
                    if (At(cx, h, cz) is not { } b) continue;
                    if (b.Ground) { ground |= seed; continue; }
                    cells.Add(new Cell(cx, cz, b)); p.all.Add((cx, h, cz));
                    foreach (var (dx, dz) in Beside) { int nx = cx + dx, nz = cz + dz; if (System.Math.Abs(nx - x) <= wide && System.Math.Abs(nz - z) <= wide && seen.Add((nx, nz))) queue.Enqueue((nx, nz)); }
                }
                if (ground) { p.Stands = true; break; }
                if (cells.Count == 0) break;
                p.levels.Add((h, cells)); seeds.Clear(); double least = Least(cells); foreach (var c in cells) { seeds.Add((c.X, c.Z)); if (Strong(c) >= least) mark = unchecked(mark + (((c.X * 1000003L + c.Z) * 1000003 + h) * 1000003 + (long)c.B.Joint + (long)(c.B.Area * 4096) * 7919) * 6364136223846793005L); }
                massive = cells.Count == (2 * Wide + 1) * (2 * Wide + 1) ? massive + 1 : 0; if (massive >= Massive) { p.Stands = true; break; }
            }
            p.Mark = mark; return p;
        }

        static readonly (int X, int Z)[] Beside = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        /// <summary>From three by three on nobody can tell a heap from the tip of a spit, and it is as strong as oak. Of a layer on top of something built it takes five by five.</summary>
        const int Broad = 9, Meadow = 25, Roof = 12;

        /// <summary>
        /// Does this block of earth belong to the land, or did somebody pile it up? Land bears whatever stands on it and is no part of that: there is much of it beside each other, or rock on all its sides, or it is a step on
        /// something wider: the lowest block on rock, the top of a hill, a ridge. So is what stands on land and leans on rock. A post of earth is as wide above as below, and only its lowest block is land. The roof of a cave is told by how much hangs there.
        /// </summary>
        static bool Land(Func<int, int, int, PillarBlock?> block, Dictionary<(int, int, int), bool> known, int x, int y, int z)
        {
            if (known.TryGetValue((x, y, z), out bool was)) return was;
            var (soil, rock) = Size(block, x, y, z); var below = block(x, y - 1, z); bool land;
            if (soil + rock >= Meadow || rock >= 4) land = true;
            else if (below is { Ground: true }) land = true;
            else if (below is { Earth: true }) land = soil + rock >= Broad || (rock > 0 || Size(block, x, y - 1, z) is var (more, stone) && more + stone > soil + rock) && Land(block, known, x, y - 1, z);
            else if (below != null) { int shut = 0; foreach (var (dx, dz) in Beside) if (block(x + dx, y - 1, z + dz) is { } b && (b.Ground || b.Earth)) shut++; land = shut == 4; }          // on something built, unless that lies in the ground itself
            else land = soil + rock >= Broad;
            if (!land && Hangs(block, x, y, z)) land = true;
            known[(x, y, z)] = land; return land;
        }

        /// <summary>How much earth lies beside each other here, at most five by five, and how much rock right at its sides.</summary>
        static (int Soil, int Rock) Size(Func<int, int, int, PillarBlock?> block, int x, int y, int z)
        {
            var seen = new HashSet<(int, int)> { (x, z) }; var queue = new Queue<(int X, int Z)>(); queue.Enqueue((x, z)); int soil = 0, rock = 0;
            while (soil + rock < Meadow && queue.TryDequeue(out var c))
            {
                if (block(c.X, y, c.Z) is not { } b) continue; if (b.Ground) { rock++; continue; } if (!b.Earth) continue; soil++;
                foreach (var (dx, dz) in Beside) { int nx = c.X + dx, nz = c.Z + dz; if (System.Math.Abs(nx - x) <= Wide && System.Math.Abs(nz - z) <= Wide && seen.Add((nx, nz))) queue.Enqueue((nx, nz)); }
            }
            return (soil, rock);
        }

        /// <summary>Is there air below this earth, and more of it than somebody hangs up? On a steep slope a thin roof holds together by the edges of its blocks.</summary>
        static bool Hangs(Func<int, int, int, PillarBlock?> block, int x, int y, int z)
        {
            int down = y; while (down > y - Roof && block(x, down, z) is { Earth: true }) down--; if (block(x, down, z) != null) return false;
            var seen = new HashSet<(int, int, int)> { (x, y, z) }; var queue = new Queue<(int X, int Y, int Z)>(); queue.Enqueue((x, y, z)); int all = 0;
            while (queue.TryDequeue(out var c))
            {
                if (block(c.X, c.Y, c.Z) is not { } b || !b.Earth && !b.Ground) continue; if (++all >= Roof) return true; if (b.Ground) continue;
                for (int up = -1; up <= 1; up++) { if (up != 0 && seen.Add((c.X, c.Y + up, c.Z))) queue.Enqueue((c.X, c.Y + up, c.Z)); foreach (var (dx, dz) in Beside) if (seen.Add((c.X + dx, c.Y + up, c.Z + dz))) queue.Enqueue((c.X + dx, c.Y + up, c.Z + dz)); }
            }
            return false;
        }

        /// <summary>From here on a block of this height counts as part of the pillar: half as strong as the strongest there. The rest lies or stands beside it.</summary>
        static double Least(List<Cell> cells) { double most = 0; foreach (var c in cells) most = System.Math.Max(most, Strong(c)); return most / 2; }
        /// <summary>What bends this block by itself: a thin post is far weaker than a full block of the same wood.</summary>
        static double Strong(Cell c) => c.B.Joint * c.B.Area * System.Math.Sqrt(c.B.Area);
        /// <summary>A height without what is weak beside the rest. Nothing, when all of it is needed.</summary>
        static List<Cell> Core(List<Cell> cells) { double least = Least(cells); return cells.Exists(c => Strong(c) < least) ? cells.FindAll(c => Strong(c) >= least) : null; }

        /// <summary>How much of its strength these pulls use: at 1 it gives way. With where: the height of the weakest joint, the one under the blocks of that height.</summary>
        public double Used(IReadOnlyList<PillarPull> pulls, out int weakest)
        {
            weakest = TopY; if (Height == 0) return Stands ? 0 : double.PositiveInfinity; if (!Stands) { weakest = levels[^1].Y; return double.PositiveInfinity; }
            var held = Stayed(pulls); double worst = 0, weight = 0;
            foreach (var (y, cells) in levels)
            {
                foreach (var c in cells) weight += c.B.Kg * 9.81;
                // Snow on a beam or a bale beside the foot moves the middle and breaks early, and still the pillar stands: what breaks off was not needed. So it is reckoned with and without what is weak, and the better one counts.
                double used = Bent(y, cells); if (used > 0 && Core(cells) is { } core) used = System.Math.Min(used, Bent(y, core));
                if (used > worst) (worst, weakest) = (used, y);
            }
            return worst;

            double Bent(int y, List<Cell> cells)
            {
                var (area, mx, mz) = Middle(cells);
                // Everything over this joint: the sideways pull times its height over it, and a pull down beside the middle.
                double bendX = 0, bendZ = 0, down = weight;
                foreach (var f in held) { double up = f.At.Y - y; if (up < 0) continue; bendX += f.Force.X * up - f.Force.Y * (f.At.X - mx); bendZ += f.Force.Z * up - f.Force.Y * (f.At.Z - mz); down -= f.Force.Y; }
                double bend = System.Math.Sqrt(bendX * bendX + bendZ * bendZ), ux = bend > 1e-9 ? bendX / bend : 1, uz = bend > 1e-9 ? bendZ / bend : 0, stiff = Stiff(cells, mx, mz, ux, uz);
                double press = System.Math.Max(0, down) / area; double used = 0;
                foreach (var c in cells)
                {
                    double d = Out(c, mx, mz, ux, uz), bent = bend * d / stiff, bears = c.B.Joint * 6;                 // newtons on a square metre
                    used = System.Math.Max(used, System.Math.Max((bent - press) / System.Math.Max(1, bears), (bent + press) / System.Math.Max(1, c.B.Press)));
                }
                return used;
            }
        }

        /// <summary>How many newtons may press straight down on the middle of its top block before the weakest joint gives way. Without end when that block is the ground itself, nought when it ends in the air or cannot even bear itself.</summary>
        public double Bears()
        {
            if (!Stands) return 0; double most = double.PositiveInfinity, weight = 0;
            foreach (var (_, cells) in levels)
            {
                foreach (var c in cells) weight += c.B.Kg * 9.81;
                double bears = Pressed(cells); if (Core(cells) is { } core) bears = System.Math.Max(bears, Pressed(core)); most = System.Math.Min(most, bears);
            }
            return System.Math.Max(0, most);

            double Pressed(List<Cell> cells)
            {
                // Beside the middle of what is below it, the load bends that too: so much for every newton.
                var (area, mx, mz) = Middle(cells); double least = double.PositiveInfinity, ox = TopX + .5 - mx, oz = TopZ + .5 - mz, off = System.Math.Sqrt(ox * ox + oz * oz), ux = off > 1e-9 ? ox / off : 1, uz = off > 1e-9 ? oz / off : 0, stiff = Stiff(cells, mx, mz, ux, uz);
                foreach (var c in cells)
                {
                    double bent = off * Out(c, mx, mz, ux, uz) / stiff, lies = weight / area;
                    least = System.Math.Min(least, (System.Math.Max(1, c.B.Press) - lies) / (bent + 1 / area)); if (bent > 1 / area) least = System.Math.Min(least, (System.Math.Max(1, c.B.Joint * 6) + lies) / (bent - 1 / area));
                }
                return least;
            }
        }

        static (double Area, double X, double Z) Middle(List<Cell> cells) { double a = 0, x = 0, z = 0; foreach (var c in cells) { a += c.B.Area; x += c.B.Area * (c.X + .5); z += c.B.Area * (c.Z + .5); } return (a, x / a, z / a); }
        /// <summary>How hard a joint is to bend: each block as a square post in the middle of its place.</summary>
        static double Stiff(List<Cell> cells, double mx, double mz, double ux, double uz) { double s = 0; foreach (var c in cells) { double d = (c.X + .5 - mx) * ux + (c.Z + .5 - mz) * uz; s += c.B.Area * (c.B.Area / 12 + d * d); } return s; }
        /// <summary>How far the outside of this block is from the middle of the joint.</summary>
        static double Out(Cell c, double mx, double mz, double ux, double uz) => System.Math.Abs((c.X + .5 - mx) * ux + (c.Z + .5 - mz) * uz) + System.Math.Sqrt(c.B.Area) / 2;

        /// <summary>Each stay takes as much of the sideways pull as it can and as is there. It is far stiffer than the pillar, so it takes that first. What it pulls down with rests on the pillar.</summary>
        static List<PillarPull> Stayed(IReadOnlyList<PillarPull> pulls)
        {
            var held = new List<PillarPull>(); foreach (var p in pulls) if (!p.Stay) held.Add(p);
            foreach (var s in pulls)
            {
                if (!s.Stay) continue; double strong = s.Force.Length; if (strong < 1) continue;
                var way = s.Force * (1 / strong); double flat = System.Math.Sqrt(way.X * way.X + way.Z * way.Z), against = 0; if (flat < .1) continue;
                foreach (var h in held) against -= (h.Force.X * way.X + h.Force.Z * way.Z) / flat;
                if (against > 0) held.Add(new PillarPull(s.At, way * System.Math.Min(against / flat, strong)));
            }
            return held;
        }
    }
}
