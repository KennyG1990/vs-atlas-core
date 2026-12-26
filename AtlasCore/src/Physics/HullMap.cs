using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>One side of a body that water or wind can press on. Its normal is smoothed over the blocks around it, so a stepped bow counts as a slope.</summary>
    public struct Panel { public double X, Y, Z, Nx, Ny, Nz, Area; }

    /// <summary>A dry space in a hull. Water stays out until it stands higher than the lowest point of the rim.</summary>
    public sealed class Basin
    {
        public readonly List<(int X, int Y, int Z)> Cells = new();
        public (int X, int Y, int Z)? Rim;                   // null: closed on all sides
        public double Water;                                 // cubic metres that have come in
        public Vec3d Centre = new();
        public int Floor;
        public double Volume => Cells.Count;
        /// <summary>Local height of the water that stands inside.</summary>
        public double Level { get { double left = Water; int y = Floor; for (; left > 1e-9; y++) { int n = 0; foreach (var c in Cells) if (c.Y == y) n++; if (n == 0) break; if (left < n) return y + left / n; left -= n; } return y; } }
    }

    /// <summary>A bag that holds hot air: cloth, plus every cell the cloth keeps hot air from rising out of.</summary>
    public sealed class GasBag : IGasBag
    {
        public readonly List<(int X, int Y, int Z)> Cells = new(), Cloth = new();
        public double Volume { get; internal set; }
        public double Skin { get; internal set; }            // square metres of cloth that lose heat
        public Vec3d LocalCentre { get; internal set; } = new();
        public double Celsius { get; internal set; } = double.NaN;
        public double Outside { get; internal set; } = 15;
        public double AboveSea { get; internal set; }
        public double MaxCelsius => 120;
        public double LiftKg => double.IsNaN(Celsius) ? 0 : Volume * Air.LiftPerCube(Celsius, Outside, AboveSea);
        public double MostLiftKg => Volume * Air.LiftPerCube(MaxCelsius, Outside, AboveSea);
        /// <summary>How its space is spread around its middle (xx yy zz xy xz yz, a block each), for the air that moves along.</summary>
        internal readonly double[] Spread = new double[6];
        public double LiftPerDegreeKg { get { double c = double.IsNaN(Celsius) ? Outside : Celsius; return Volume * Air.Density(c, AboveSea) / (c + 273.15); } }

        (int X, int Y, int Z)[] space;
        public IReadOnlyCollection<(int X, int Y, int Z)> Space { get { if (space == null) { var l = new List<(int, int, int)>(Cells); l.AddRange(Cloth); space = l.ToArray(); } return space; } }
        public double JoulesPerDegree => Air.HeatPerDegree(Volume, double.IsNaN(Celsius) ? 15 : Celsius, AboveSea);
        public double LossPerDegree => 9.0 * Skin / Steps;
        public double LossWatts => double.IsNaN(Celsius) ? 0 : LossPerDegree * (Celsius - Outside);
        /// <summary>Counted in the faces of blocks a round balloon has half as much cloth again as it really has.</summary>
        const double Steps = 1.5;

        public void AddHeat(double joules)
        {
            if (Volume <= 0 || double.IsNaN(Celsius) || !double.IsFinite(joules)) return;
            Celsius = System.Math.Clamp(Celsius + joules / Air.HeatPerDegree(Volume, Celsius, AboveSea), Outside, System.Math.Max(MaxCelsius, Outside));
        }

        /// <summary>Lets this share of the hot air out at the top; as much cold air comes in from below.</summary>
        public void Vent(double share)
        {
            if (!double.IsNaN(Celsius)) Celsius += (Outside - Celsius) * System.Math.Clamp(share, 0, 1);
        }

        /// <summary>Heat goes out through the cloth: about 9 watts per square metre for each degree of difference.</summary>
        internal void Cool(double dt) => AddHeat(-LossWatts * dt);
    }

    /// <summary>
    /// What the shape of a body means for air and water. Worked out once whenever a block changes:
    /// which cells a hull keeps dry, which cells hot air cannot rise out of, and which sides meet the wind.
    /// Both come from one search. Rain fills a bowl up to the lowest point of its rim; hot air fills an upside-down bowl down to it.
    /// </summary>
    public sealed class HullMap
    {
        public readonly List<Basin> Basins = new();
        public readonly List<GasBag> Bags = new();
        public Panel[] Panels = Array.Empty<Panel>();
        public (int X, int Y, int Z)[] Feet = Array.Empty<(int, int, int)>();     // lower corners of the underside
        public (int X, int Y, int Z)[] Rim = Array.Empty<(int, int, int)>();      // corners of every open side and top: what bumps into walls and ceilings
        /// <summary>The same, sorted into chunks of 8 x 8 x 8: what has nothing near it is passed over as a whole.</summary>
        internal Chunk[] Chunks = Array.Empty<Chunk>();
        internal (int X, int Y, int Z)[] Outer = Array.Empty<(int, int, int)>();  // blocks with an open side or underside: what can touch land or another body first
        /// <summary>Everything that pushes water aside, solid blocks and the dry cells of basins, in chunks of 4 x 4 x 4.</summary>
        internal Bulk[] Bulks = Array.Empty<Bulk>(); internal (int X, int Y, int Z, double Fill)[] Wets = Array.Empty<(int, int, int, double)>();
        /// <summary>The panels again, and masts, ropes and rails that stand in the open, each number in a row of its own: so the processor can work on several at once.</summary>
        internal double[][] Sides = Array.Empty<double[]>(), Slim = Array.Empty<double[]>();
        readonly Dictionary<(int, int, int), Basin> dry = new();
        readonly Dictionary<(int, int, int), GasBag> bagOf = new();

        public Basin BasinAt(int x, int y, int z) => dry.TryGetValue((x, y, z), out var b) ? b : null;
        public GasBag BagAt(int x, int y, int z) => bagOf.TryGetValue((x, y, z), out var b) ? b : null;

        /// <summary>A piece of the hull: which feet, corners and outer blocks are in it, and the box that they fill, in the hull's own space.</summary>
        internal struct Chunk { public int Feet, FeetEnd, Rim, RimEnd, Outer, OuterEnd; public V3 Mid, Half; }
        internal struct Bulk { public int From, End; public V3 Mid, Half, Centre; public double Fill; }

        /// <summary>Of a cell, all that the shape needs to know.</summary>
        internal readonly record struct Cell(int X, int Y, int Z, bool Tight, bool Cloth, bool Hard, double Fill, double Wet);

        internal static HullMap Build(IReadOnlyCollection<VoxelCell> cells, HullMap old)
        {
            var all = new Cell[cells.Count]; int k = 0; foreach (var c in cells) all[k++] = new Cell(c.X, c.Y, c.Z, c.Tight, c.Cloth, c.Boxes.Length > 0, c.Fill, c.Wet);
            var map = Build(all); map.Inherit(old); return map;
        }

        /// <summary>Touches nothing but what it is given, so a large ship can have it done beside the game.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]          // called too seldom for the runtime to find out that it is worth its while
        internal static HullMap Build(Cell[] cells)
        {
            var map = new HullMap();
            if (cells.Length == 0) return map;
            int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
            foreach (var c in cells)
            {
                x0 = System.Math.Min(x0, c.X); y0 = System.Math.Min(y0, c.Y); z0 = System.Math.Min(z0, c.Z);
                x1 = System.Math.Max(x1, c.X); y1 = System.Math.Max(y1, c.Y); z1 = System.Math.Max(z1, c.Z);
            }
            const int M = 3;                                 // room around the body, wide enough for smoothing the normals
            x0 -= M; y0 -= M; z0 -= M;
            int nx = x1 - x0 + 1 + M, ny = y1 - y0 + 1 + M, nz = z1 - z0 + 1 + M, n = nx * ny * nz;
            int I(int x, int y, int z) => (y * nz + z) * nx + x;
            var tight = new bool[n]; var cloth = new bool[n];
            foreach (var c in cells)
            {
                int i = I(c.X - x0, c.Y - y0, c.Z - z0);
                tight[i] = c.Tight; cloth[i] = c.Cloth;
            }
            int[] step = { 1, -1, nz * nx, -nz * nx, nx, -nx };
            (int X, int Y, int Z) At(int i) => (i % nx + x0, i / (nx * nz) + y0, i / nx % nz + z0);

            // Lowest rim (up = +1) or highest lip (up = -1) on the way out of every cell. The heights are few and only ever go up, so a stack for each does for a queue.
            var stacks = new Stack<int>[ny + 1]; for (int i = 0; i < stacks.Length; i++) stacks[i] = new Stack<int>();
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            (int[] Level, int[] Gate) Flood(int up)
            {
                var level = new int[n]; var gate = new int[n]; int low = up > 0 ? 0 : -(ny - 1);
                Array.Fill(level, int.MaxValue); Array.Fill(gate, -1);
                for (int y = 0, i = 0; y < ny; y++) for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++, i++)
                {
                    if (x != 0 && y != 0 && z != 0 && x != nx - 1 && y != ny - 1 && z != nz - 1) continue;
                    level[i] = int.MinValue; gate[i] = i; stacks[0].Push(i);
                }
                for (int at = 0; at <= ny; at++)
                    while (stacks[at].TryPop(out int i))
                    {
                        int l = at == 0 ? int.MinValue : at - 1 + low; if (l > level[i]) continue;
                        int x = i % nx, y = i / (nx * nz), z = i / nx % nz;
                        for (int d = 0; d < 6; d++)
                        {
                            int xx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), yy = y + (d == 2 ? 1 : d == 3 ? -1 : 0), zz = z + (d == 4 ? 1 : d == 5 ? -1 : 0);
                            if (xx < 0 || yy < 0 || zz < 0 || xx >= nx || yy >= ny || zz >= nz) continue;
                            int j = i + step[d];
                            if (tight[j]) continue;
                            int own = up * yy, to = System.Math.Max(l, own);
                            if (to >= level[j]) continue;
                            level[j] = to; gate[j] = own > l ? j : gate[i];
                            stacks[to - low + 1].Push(j);
                        }
                    }
                return (level, gate);
            }

            var (rim, rimAt) = Flood(1);
            var (lip, _) = Flood(-1);
            bool Bowl(int i) => !tight[i] && rim[i] > i / (nx * nz);
            bool Dome(int i) => !tight[i] && lip[i] > -(i / (nx * nz));

            // Bags first: a closed bag is a dome and a bowl at once, and it is a bag.
            var seen = new bool[n]; var inBag = new bool[n]; var todo = new Stack<int>();
            for (int s = 0; s < n; s++)
            {
                if (seen[s] || !cloth[s]) continue;
                var bag = new GasBag(); double sx = 0, sy = 0, sz = 0;
                seen[s] = true; todo.Push(s);
                while (todo.TryPop(out int i))
                {
                    inBag[i] = true;
                    var c = At(i);
                    (cloth[i] ? bag.Cloth : bag.Cells).Add(c);
                    sx += c.X + .5; sy += c.Y + .5; sz += c.Z + .5;
                    for (int d = 0; d < 6; d++)
                    {
                        int j = i + step[d];
                        if (seen[j] || !(cloth[j] || Dome(j))) continue;
                        seen[j] = true; todo.Push(j);
                    }
                }
                bag.Volume = bag.Cells.Count + bag.Cloth.Count;
                bag.LocalCentre = new Vec3d(sx / bag.Volume, sy / bag.Volume, sz / bag.Volume);
                foreach (var part in new[] { bag.Cells, bag.Cloth }) foreach (var c in part)
                {
                    double x = c.X + .5 - bag.LocalCentre.X, y = c.Y + .5 - bag.LocalCentre.Y, z = c.Z + .5 - bag.LocalCentre.Z; var o = bag.Spread;
                    o[0] += y * y + z * z + 1 / 6.0; o[1] += x * x + z * z + 1 / 6.0; o[2] += x * x + y * y + 1 / 6.0; o[3] -= x * y; o[4] -= x * z; o[5] -= y * z;
                }
                map.Bags.Add(bag);
                foreach (var c in bag.Cells) map.bagOf[c] = bag;
                foreach (var c in bag.Cloth)
                {
                    map.bagOf[c] = bag;
                    int i = I(c.X - x0, c.Y - y0, c.Z - z0);
                    for (int d = 0; d < 6; d++) if (!inBag[i + step[d]]) bag.Skin++;
                }
            }

            Array.Clear(seen);
            for (int s = 0; s < n; s++)
            {
                if (seen[s] || inBag[s] || !Bowl(s)) continue;
                var b = new Basin { Floor = int.MaxValue }; double sx = 0, sy = 0, sz = 0;
                if (rim[s] != int.MaxValue) b.Rim = At(rimAt[s]);
                seen[s] = true; todo.Push(s);
                while (todo.TryPop(out int i))
                {
                    var c = At(i);
                    b.Cells.Add(c); map.dry[c] = b;
                    b.Floor = System.Math.Min(b.Floor, c.Y);
                    sx += c.X + .5; sy += c.Y + .5; sz += c.Z + .5;
                    for (int d = 0; d < 6; d++)
                    {
                        int j = i + step[d];
                        if (seen[j] || inBag[j] || !Bowl(j)) continue;
                        seen[j] = true; todo.Push(j);
                    }
                }
                b.Centre = new Vec3d(sx / b.Volume, sy / b.Volume, sz / b.Volume);
                map.Basins.Add(b);
            }

            // Sides that meet the open air or water, with their slope.
            var panels = new List<Panel>();
            bool Full(int i) => tight[i] || inBag[i];
            for (int i = 0; i < n; i++)
            {
                if (!Full(i)) continue;
                int x = i % nx, y = i / (nx * nz), z = i / nx % nz;
                for (int d = 0; d < 6; d++)
                {
                    int j = i + step[d];
                    if (Full(j) || Bowl(j)) continue;
                    int ox = d == 0 ? 1 : d == 1 ? -1 : 0, oy = d == 2 ? 1 : d == 3 ? -1 : 0, oz = d == 4 ? 1 : d == 5 ? -1 : 0;
                    double gx = 0, gy = 0, gz = 0;
                    for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++) for (int c = -2; c <= 2; c++)
                    {
                        double rx = a - ox * .5, ry = b - oy * .5, rz = c - oz * .5, r2 = rx * rx + ry * ry + rz * rz;
                        if (r2 > 6.5) continue;
                        double w = (Full(I(x + a, y + b, z + c)) ? -1 : 1) / r2;
                        gx += rx * w; gy += ry * w; gz += rz * w;
                    }
                    double len = System.Math.Sqrt(gx * gx + gy * gy + gz * gz);
                    if (len < 1e-6) { gx = ox; gy = oy; gz = oz; len = 1; }
                    double area = (gx * ox + gy * oy + gz * oz) / len;
                    if (area < .05) continue;
                    panels.Add(new Panel { X = x + x0 + .5 + ox * .5, Y = y + y0 + .5 + oy * .5, Z = z + z0 + .5 + oz * .5, Nx = gx / len, Ny = gy / len, Nz = gz / len, Area = area });
                }
            }
            map.Panels = panels.ToArray();

            // What can touch something: feet, corners and outer blocks. All of it lies within the grid, so plain marks do instead of sets.
            var hard = new bool[n]; foreach (var c in cells) if (c.Hard) hard[I(c.X - x0, c.Y - y0, c.Z - z0)] = true;
            var there = new bool[n]; foreach (var c in cells) there[I(c.X - x0, c.Y - y0, c.Z - z0)] = true;
            var foot = new bool[n]; var corner = new bool[n]; var feet = new List<(int X, int Y, int Z)>(); var corners = new List<(int X, int Y, int Z)>(); var outer = new List<(int X, int Y, int Z)>(); int up1 = nx * nz;
            void Mark(bool[] on, List<(int X, int Y, int Z)> to, int i) { if (on[i]) return; on[i] = true; to.Add(At(i)); }
            foreach (var c in cells)
            {
                int i = I(c.X - x0, c.Y - y0, c.Z - z0);
                if (!there[i + 1] || !there[i - 1] || !there[i + nx] || !there[i - nx] || !there[i - up1]) outer.Add((c.X, c.Y, c.Z));
                if (!c.Hard) continue;
                for (int k = 0; k < 4; k++)
                {
                    int a = k & 1, b = k >> 1;
                    if (!hard[i - up1]) Mark(foot, feet, i + a + b * nx);
                    if (!hard[i - 1]) Mark(corner, corners, i + a * up1 + b * nx);
                    if (!hard[i + 1]) Mark(corner, corners, i + 1 + a * up1 + b * nx);
                    if (!hard[i - nx]) Mark(corner, corners, i + a + b * up1);
                    if (!hard[i + nx]) Mark(corner, corners, i + a + b * up1 + nx);
                    if (!hard[i + up1]) Mark(corner, corners, i + a + up1 + b * nx);
                }
            }
            // A corner belongs to the chunk of the block below it to the west and north, near enough: the boxes are measured from what is in them.
            int Of((int X, int Y, int Z) c, int bits) => (((c.Y - y0) >> bits) * ((nz >> bits) + 1) + ((c.Z - z0) >> bits)) * ((nx >> bits) + 1) + ((c.X - x0) >> bits);
            int Compare((int X, int Y, int Z) a, (int X, int Y, int Z) b) { int d = Of(a, 3) - Of(b, 3); return d != 0 ? d : I(a.X - x0, a.Y - y0, a.Z - z0) - I(b.X - x0, b.Y - y0, b.Z - z0); }
            feet.Sort(Compare); corners.Sort(Compare); outer.Sort(Compare); (map.Feet, map.Rim, map.Outer) = (feet.ToArray(), corners.ToArray(), outer.ToArray());
            var chunks = new List<Chunk>(); int fi = 0, ri = 0, oi = 0;
            while (fi < map.Feet.Length || ri < map.Rim.Length || oi < map.Outer.Length)
            {
                int own = int.MaxValue; if (fi < map.Feet.Length) own = System.Math.Min(own, Of(map.Feet[fi], 3)); if (ri < map.Rim.Length) own = System.Math.Min(own, Of(map.Rim[ri], 3)); if (oi < map.Outer.Length) own = System.Math.Min(own, Of(map.Outer[oi], 3));
                var c = new Chunk { Feet = fi, Rim = ri, Outer = oi }; V3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9);
                void Grow((int X, int Y, int Z) q, int more) { lo = new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)); hi = new V3(System.Math.Max(hi.X, q.X + more), System.Math.Max(hi.Y, q.Y + more), System.Math.Max(hi.Z, q.Z + more)); }
                for (; fi < map.Feet.Length && Of(map.Feet[fi], 3) == own; fi++) Grow(map.Feet[fi], 0); for (; ri < map.Rim.Length && Of(map.Rim[ri], 3) == own; ri++) Grow(map.Rim[ri], 0); for (; oi < map.Outer.Length && Of(map.Outer[oi], 3) == own; oi++) Grow(map.Outer[oi], 1);
                (c.FeetEnd, c.RimEnd, c.OuterEnd, c.Mid, c.Half) = (fi, ri, oi, (lo + hi) * .5, (hi - lo) * .5); chunks.Add(c);
            }
            map.Chunks = chunks.ToArray();

            var wets = new List<(int X, int Y, int Z, double Fill)>(cells.Length); foreach (var c in cells) wets.Add((c.X, c.Y, c.Z, c.Wet)); foreach (var b in map.Basins) foreach (var c in b.Cells) wets.Add((c.X, c.Y, c.Z, 1));
            wets.Sort((a, b) => Of((a.X, a.Y, a.Z), 2) - Of((b.X, b.Y, b.Z), 2)); map.Wets = wets.ToArray(); var bulks = new List<Bulk>();
            for (int i = 0; i < map.Wets.Length;)
            {
                int own = Of((map.Wets[i].X, map.Wets[i].Y, map.Wets[i].Z), 2); var b = new Bulk { From = i }; V3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9), sum = default;
                for (; i < map.Wets.Length && Of((map.Wets[i].X, map.Wets[i].Y, map.Wets[i].Z), 2) == own; i++)
                {
                    var q = map.Wets[i]; lo = new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)); hi = new V3(System.Math.Max(hi.X, q.X + 1), System.Math.Max(hi.Y, q.Y + 1), System.Math.Max(hi.Z, q.Z + 1));
                    b.Fill += q.Fill; sum += new V3(q.X + .5, q.Y + .5, q.Z + .5) * q.Fill;
                }
                (b.End, b.Mid, b.Half, b.Centre) = (i, (lo + hi) * .5, (hi - lo) * .5, sum * (1 / b.Fill)); bulks.Add(b);
            }
            map.Bulks = bulks.ToArray();

            // Whole rows for the processor, the last one filled up with panels that have no area.
            double[][] Rows(int count, int wide) { int full = (count + Vector<double>.Count - 1) / Vector<double>.Count * Vector<double>.Count; var rows = new double[wide][]; for (int r = 0; r < wide; r++) rows[r] = new double[full]; return rows; }
            map.Sides = Rows(map.Panels.Length, 7); for (int i = 0; i < map.Panels.Length; i++) { var q = map.Panels[i]; (map.Sides[0][i], map.Sides[1][i], map.Sides[2][i], map.Sides[3][i], map.Sides[4][i], map.Sides[5][i], map.Sides[6][i]) = (q.X, q.Y, q.Z, q.Nx, q.Ny, q.Nz, q.Area); }
            var slim = new List<Cell>(); foreach (var c in cells) if (!c.Tight && !map.dry.ContainsKey((c.X, c.Y, c.Z))) slim.Add(c);          // what stands down in the hull is out of the wind
            map.SlimCount = slim.Count; map.Slim = Rows(slim.Count, 4); for (int i = 0; i < slim.Count; i++) { var q = slim[i]; (map.Slim[0][i], map.Slim[1][i], map.Slim[2][i], map.Slim[3][i]) = (q.X + .5, q.Y + .5, q.Z + .5, System.Math.Pow(q.Fill, 2.0 / 3.0)); }
            return map;
        }
        internal int SlimCount;

        /// <summary>A bag that was only patched keeps its heat, a hull its water.</summary>
        internal void Inherit(HullMap old)
        {
            if (old == null) return;
            foreach (var b in Bags) if (Nearest(old.Bags, o => o.LocalCentre, b.LocalCentre) is { } was) (b.Celsius, b.Outside, b.AboveSea) = (was.Celsius, was.Outside, was.AboveSea);
            foreach (var b in Basins) if (Nearest(old.Basins, o => o.Centre, b.Centre) is { } was) b.Water = System.Math.Min(was.Water, b.Volume);
        }

        /// <summary>Does any piece of the hull reach into this box in its own space?</summary>
        internal bool Near(V3 p, V3 half)
        {
            foreach (var c in Chunks)
            {
                if (System.Math.Abs(p.X - c.Mid.X) < c.Half.X + half.X && System.Math.Abs(p.Y - c.Mid.Y) < c.Half.Y + half.Y && System.Math.Abs(p.Z - c.Mid.Z) < c.Half.Z + half.Z) return true;
            }
            return false;
        }

        static T Nearest<T>(List<T> from, Func<T, Vec3d> at, Vec3d to) where T : class
        {
            T best = null; double d = 9;
            foreach (var o in from) { double q = at(o).SquareDistanceTo(to); if (q < d) { d = q; best = o; } }
            return best;
        }
    }
}
