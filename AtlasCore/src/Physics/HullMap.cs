using System;
using System.Collections.Generic;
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
        public double LiftPerDegreeKg => Volume * Air.Density(Celsius, AboveSea) / (Celsius + 273.15);

        (int X, int Y, int Z)[] space;
        public IReadOnlyCollection<(int X, int Y, int Z)> Space { get { if (space == null) { var l = new List<(int, int, int)>(Cells); l.AddRange(Cloth); space = l.ToArray(); } return space; } }
        public double JoulesPerDegree => Air.HeatPerDegree(Volume, double.IsNaN(Celsius) ? 15 : Celsius, AboveSea);
        public double LossWatts => double.IsNaN(Celsius) ? 0 : 9.0 * Skin * (Celsius - Outside);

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
        public double WaterPlane;
        readonly Dictionary<(int, int, int), Basin> dry = new();
        readonly Dictionary<(int, int, int), GasBag> bagOf = new();

        public Basin BasinAt(int x, int y, int z) => dry.TryGetValue((x, y, z), out var b) ? b : null;
        public GasBag BagAt(int x, int y, int z) => bagOf.TryGetValue((x, y, z), out var b) ? b : null;

        internal static HullMap Build(IReadOnlyCollection<VoxelCell> cells, HullMap old)
        {
            var map = new HullMap();
            if (cells.Count == 0) return map;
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

            // Lowest rim (up = +1) or highest lip (up = -1) on the way out of every cell.
            (int[] Level, int[] Gate) Flood(int up)
            {
                var level = new int[n]; var gate = new int[n];
                Array.Fill(level, int.MaxValue); Array.Fill(gate, -1);
                var q = new PriorityQueue<int, int>();
                for (int i = 0; i < n; i++)
                {
                    int x = i % nx, y = i / (nx * nz), z = i / nx % nz;
                    if (x != 0 && y != 0 && z != 0 && x != nx - 1 && y != ny - 1 && z != nz - 1) continue;
                    level[i] = int.MinValue; gate[i] = i;
                    q.Enqueue(i, level[i]);
                }
                while (q.TryDequeue(out int i, out int l))
                {
                    if (l > level[i]) continue;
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
                        q.Enqueue(j, to);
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

            var solid = new HashSet<(int, int, int)>(); var feet = new HashSet<(int, int, int)>();
            foreach (var c in cells) if (c.Boxes.Length > 0) solid.Add((c.X, c.Y, c.Z));
            foreach (var (x, y, z) in solid)
                if (!solid.Contains((x, y - 1, z)))
                    for (int k = 0; k < 4; k++) feet.Add((x + (k & 1), y, z + (k >> 1)));
            map.Feet = new (int, int, int)[feet.Count]; feet.CopyTo(map.Feet);
            var corners = new HashSet<(int, int, int)>();
            foreach (var (x, y, z) in solid)
                for (int k = 0; k < 4; k++)
                {
                    int a = k & 1, b = k >> 1;
                    if (!solid.Contains((x - 1, y, z))) corners.Add((x, y + a, z + b));
                    if (!solid.Contains((x + 1, y, z))) corners.Add((x + 1, y + a, z + b));
                    if (!solid.Contains((x, y, z - 1))) corners.Add((x + a, y + b, z));
                    if (!solid.Contains((x, y, z + 1))) corners.Add((x + a, y + b, z + 1));
                    if (!solid.Contains((x, y + 1, z))) corners.Add((x + a, y + 1, z + b));
                }
            map.Rim = new (int, int, int)[corners.Count]; corners.CopyTo(map.Rim);

            // A bag that was only patched keeps its heat, a hull its water.
            if (old != null)
            {
                foreach (var b in map.Bags) if (Nearest(old.Bags, o => o.LocalCentre, b.LocalCentre) is { } was) b.Celsius = was.Celsius;
                foreach (var b in map.Basins) if (Nearest(old.Basins, o => o.Centre, b.Centre) is { } was) b.Water = System.Math.Min(was.Water, b.Volume);
            }
            return map;
        }

        static T Nearest<T>(List<T> from, Func<T, Vec3d> at, Vec3d to) where T : class
        {
            T best = null; double d = 9;
            foreach (var o in from) { double q = at(o).SquareDistanceTo(to); if (q < d) { d = q; best = o; } }
            return best;
        }
    }
}
