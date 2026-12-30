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
    public sealed class Basin : IHullCavity
    {
        public readonly List<(int X, int Y, int Z)> Cells = new();
        public (int X, int Y, int Z)? Rim;                   // null: closed on all sides
        public bool Sealed => Rim == null;
        public bool IsTank { get; set; }
        public double Water;                                 // cubic metres that have come in
        internal double Counted, CountedY;                   // how much of it the body has taken along, and how high its middle was then
        double air = 1.0;
        /// <summary>Breathable cabin oxygen fraction in [0..1] (1 = fresh air, 0 = depleted).</summary>
        public double Air { get => air; set => air = double.IsFinite(value) ? System.Math.Clamp(value, 0, 1) : 1.0; }
        /// <summary>Hydrostatic depth (blocks below surface) at which the weakest enclosing hull block gives way.</summary>
        public double CrushDepth { get; internal set; } = double.PositiveInfinity;
        /// <summary>Local coordinates of the weakest enclosing hull block for this sealed cavity.</summary>
        public (int X, int Y, int Z) WeakestCell { get; internal set; }
        public Vec3d Centre = new();
        public Vec3d LocalCentre => Centre;
        public int Floor;
        public int Ceiling;
        internal HashSet<(int X, int Y, int Z)> CellSet;
        internal HashSet<(int X, int Y, int Z)> WallSet;
        internal int Number;                                 // its place in the list of its map
        /// <summary>Every place in it where water can stand, and how much of it: whole cells, and each dry part of a worked block by a name of its own. That name stays the same for as long as the block does.</summary>
        internal IEnumerable<((int X, int Y, int Z, int Pool) At, double Room)> Spots()
        {
            foreach (var c in Cells) yield return ((c.X, c.Y, c.Z, HullMap.Whole), Brim.GetValueOrDefault(c, 1) * (1 - Stands.GetValueOrDefault(c)));
            foreach (var p in Parts) yield return ((p.X, p.Y, p.Z, HullMap.Name(p.Box)), p.Share);
        }
        double IHullCavity.Water { get => Water; set => Water = double.IsFinite(value) ? System.Math.Clamp(value, 0, Volume) : 0; }
        int IHullCavity.Floor => Floor;
        int IHullCavity.Ceiling => Ceiling;
        public bool Contains(int x, int y, int z) => CellSet != null && CellSet.Contains((x, y, z));
        public bool Borders(int x, int y, int z) => WallSet != null && WallSet.Contains((x, y, z));
        /// <summary>The dry part of blocks that were worked down, how much of the block it is and the box it fills. Boards, troughs, slopes.</summary>
        internal readonly List<(int X, int Y, int Z, double Share, Cuboidf Box)> Parts = new();
        /// <summary>Holes too small to drown it at once: where, and how many square metres. Water comes in through them as long as it stands higher outside, and runs out again when it does not.</summary>
        internal readonly List<(V3 At, double Area)> Leaks = new();
        /// <summary>Runtime dynamic orifice leaks (e.g. hull breaches) simulated via Torricelli orifice flow and preserved across HullMap rebuilds and restarts.</summary>
        internal readonly List<(V3 At, double Area)> DynamicLeaks = new();
        public const int MaxDynamicLeaks = 16;
        public const double MinLeakArea = 0.002;
        public const double MaxLeakArea = 0.25;

        IReadOnlyList<(Vec3d LocalPos, double Area)> IHullCavity.Leaks
        {
            get
            {
                if (DynamicLeaks.Count == 0) return Array.Empty<(Vec3d, double)>();
                var arr = new (Vec3d, double)[DynamicLeaks.Count];
                for (int i = 0; i < DynamicLeaks.Count; i++) arr[i] = (Rope.Of(DynamicLeaks[i].At), DynamicLeaks[i].Area);
                return arr;
            }
        }

        public double LeakArea
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < DynamicLeaks.Count; i++) sum += DynamicLeaks[i].Area;
                return sum;
            }
        }

        public bool AddLeak(Vec3d localPos, double areaSqM)
        {
            if (localPos == null || !double.IsFinite(localPos.X) || !double.IsFinite(localPos.Y) || !double.IsFinite(localPos.Z) || !double.IsFinite(areaSqM) || areaSqM <= 0)
                return false;
            double a = System.Math.Clamp(areaSqM, MinLeakArea, MaxLeakArea);
            var v = Rope.Of(localPos);
            for (int i = 0; i < DynamicLeaks.Count; i++)
            {
                var d = DynamicLeaks[i].At - v;
                if (d.Dot(d) <= 0.6 * 0.6)
                {
                    double next = System.Math.Min(MaxLeakArea, DynamicLeaks[i].Area + a * 0.5);
                    if (next <= DynamicLeaks[i].Area + 1e-6) return false;
                    DynamicLeaks[i] = (DynamicLeaks[i].At, next);
                    return true;
                }
            }
            if (DynamicLeaks.Count >= MaxDynamicLeaks) return false;
            DynamicLeaks.Add((v, a));
            return true;
        }

        public bool PatchLeak(Vec3d localPos, double radius = 2.0)
        {
            if (DynamicLeaks.Count == 0) return false;
            if (localPos == null)
            {
                int best = 0;
                for (int i = 1; i < DynamicLeaks.Count; i++)
                    if (DynamicLeaks[i].Area > DynamicLeaks[best].Area) best = i;
                DynamicLeaks.RemoveAt(best);
                return true;
            }
            if (!double.IsFinite(localPos.X) || !double.IsFinite(localPos.Y) || !double.IsFinite(localPos.Z) || !double.IsFinite(radius) || radius < 0)
                return false;
            var v = Rope.Of(localPos);
            double bestD2 = radius * radius;
            int idx = -1;
            for (int i = 0; i < DynamicLeaks.Count; i++)
            {
                double d2 = (DynamicLeaks[i].At - v).Dot(DynamicLeaks[i].At - v);
                if (d2 <= bestD2) { bestD2 = d2; idx = i; }
            }
            if (idx < 0) return false;
            DynamicLeaks.RemoveAt(idx);
            return true;
        }

        public void ClearLeaks() => DynamicLeaks.Clear();
        /// <summary>How much of a cell the water would leave dry that comes over the rim: those right at the rim, where that is not all of it.</summary>
        internal readonly Dictionary<(int, int, int), double> Brim = new();
        /// <summary>How far above the bottom of its cell the lowest point of the rim is.</summary>
        public double Rise;
        /// <summary>Cached extreme open-top rim points for wave overtopping across bow, stern, port, and starboard gunwales.</summary>
        internal V3[] WaveRim;
        double volume = -1;
        /// <summary>What stands in the dry, by its cell: how much of a block it is. So much less water has room there. Never all of it, so that there is always a place for the water to stand.</summary>
        internal readonly Dictionary<(int, int, int), double> Stands = new();
        internal void Stand((int, int, int) cell, double fill) { Stands[cell] = System.Math.Min(.95, fill); volume = -1; }
        public double Volume { get { if (volume >= 0) return volume; double v = Cells.Count; foreach (var p in Parts) v += p.Share; foreach (double b in Brim.Values) v += b - 1; foreach (var (c, w) in Stands) v -= w * Brim.GetValueOrDefault(c, 1); return volume = v; } }
        /// <summary>Local height of the water that stands inside.</summary>
        public double Level { get { double left = Water; int y = Floor; for (; left > 1e-9; y++) { double n = 0, low = 0; foreach (var c in Cells) if (c.Y == y) n += Stands.Count > 0 ? 1 - Stands.GetValueOrDefault(c) : 1; if (n == 0) low = 1; foreach (var p in Parts) if (p.Y == y) { n += p.Share; low = System.Math.Min(low, p.Box.Y1); } if (n <= 0) break; if (left < n) return y + low + (1 - low) * left / n; left -= n; } return y; } }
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
        /// <summary>Pressure and vapour around it. It is open below, so the air inside has the same.</summary>
        internal AirHere Here;
        public double MaxCelsius => 120;
        public double LiftKg => double.IsNaN(Celsius) ? 0 : Volume * Air.LiftPerCube(Celsius, Outside, AboveSea, Here);
        public double MostLiftKg => Volume * Air.LiftPerCube(MaxCelsius, Outside, AboveSea, Here);
        /// <summary>How its space is spread around its middle (xx yy zz xy xz yz, a block each), for the air that moves along.</summary>
        internal readonly double[] Spread = new double[6];
        public double LiftPerDegreeKg { get { double c = double.IsNaN(Celsius) ? Outside : Celsius; return Volume * Air.Density(c, AboveSea, Here) / (c + 273.15); } }

        (int X, int Y, int Z)[] space;
        public IReadOnlyCollection<(int X, int Y, int Z)> Space { get { if (space == null) { var l = new List<(int, int, int)>(Cells); l.AddRange(Cloth); space = l.ToArray(); } return space; } }
        public double JoulesPerDegree => Air.HeatPerDegree(Volume, double.IsNaN(Celsius) ? 15 : Celsius, AboveSea, Here);
        public double LossPerDegree => 9.0 * Skin / Steps;
        public double LossWatts => double.IsNaN(Celsius) ? 0 : LossPerDegree * (Celsius - Outside);
        /// <summary>Counted in the faces of blocks a round balloon has half as much cloth again as it really has.</summary>
        const double Steps = 1.5;

        public void AddHeat(double joules)
        {
            if (Volume <= 0 || double.IsNaN(Celsius) || !double.IsFinite(joules)) return;
            Celsius = System.Math.Clamp(Celsius + joules / Air.HeatPerDegree(Volume, Celsius, AboveSea, Here), Outside, System.Math.Max(MaxCelsius, Outside));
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
        /// <summary>Hull-wide bottom shape surface shared by buoyancy, drag panels, and client hull meshing.</summary>
        public HullShape Hull { get; private set; }
        public Panel[] Panels = Array.Empty<Panel>();
        public (int X, int Y, int Z)[] Feet = Array.Empty<(int, int, int)>();     // lower corners of the underside
        /// <summary>Optional per-foot anisotropic gear/runner axis (0 = normal, 1..2 = wheel X/Z, 4..9 = runner grade 0..2 X/Z); null when body has none.</summary>
        internal byte[] FootRoll;
        /// <summary>For every corner of the outside which way it rolls: only where a wheel stands on it. And the blocks that are wheels.</summary>
        internal byte[] RimRoll;
        internal HashSet<(int X, int Y, int Z)> Wheels;
        /// <summary>The way they roll: 1 along x, 2 along z.</summary>
        internal byte WheelRoll;
        public (int X, int Y, int Z)[] Rim = Array.Empty<(int, int, int)>();      // corners of every open side and top: what bumps into walls and ceilings
        /// <summary>What hangs on a block of the body stands on the ground with the corners of its own box: eight for each, the four lower ones first.</summary>
        internal V3[] Hung = Array.Empty<V3>();
        /// <summary>The middle and half the size of the box around all of it.</summary>
        internal V3 HungMid, HungHalf;
        /// <summary>The box of each of them within its place. Nothing where nothing hangs.</summary>
        internal Dictionary<(int X, int Y, int Z), Vintagestory.API.MathTools.Cuboidd> HungAt;
        /// <summary>Whether this spot of the body is taken. What hangs takes up its box, everything else its whole place.</summary>
        internal bool Fills(V3 l)
        {
            int x = (int)System.Math.Floor(l.X), y = (int)System.Math.Floor(l.Y), z = (int)System.Math.Floor(l.Z);
            return HasHard(x, y, z) && (HungAt == null || !HungAt.TryGetValue((x, y, z), out var h) || l.X - x >= h.X1 && l.X - x <= h.X2 && l.Y - y >= h.Y1 && l.Y - y <= h.Y2 && l.Z - z >= h.Z1 && l.Z - z <= h.Z2);
        }
        /// <summary>The same, sorted into chunks of 8 x 8 x 8: what has nothing near it is passed over as a whole.</summary>
        internal Chunk[] Chunks = Array.Empty<Chunk>();
        internal (int X, int Y, int Z)[] Outer = Array.Empty<(int, int, int)>();  // blocks with an open side or underside: what can touch land or another body first
        /// <summary>Everything that pushes water aside, solid blocks and the dry cells of basins, in chunks of 4 x 4 x 4.</summary>
        internal Bulk[] Bulks = Array.Empty<Bulk>(); internal Wetted[] Wets = Array.Empty<Wetted>();
        /// <summary>The panels again, and masts, ropes and rails that stand in the open, each number in a row of its own: so the processor can work on several at once.</summary>
        internal double[][] Sides = Array.Empty<double[]>(), Slim = Array.Empty<double[]>();
        readonly Dictionary<(int, int, int), Basin> dry = new();
        readonly Dictionary<(int, int, int), GasBag> bagOf = new();
        bool[] hardGrid; byte[] shutGrid; int gx0, gy0, gz0, gnx, gny, gnz;

        /// <summary>How much of a place is in a room: all of it, none, or what lies below the rim.</summary>
        double Dry((int X, int Y, int Z, int Pool) p)
        {
            if (p.Pool != Whole) return parts?.GetValueOrDefault(p).Dry ?? 0; return Of(p) is not { } b ? 0 : b.Brim.Count == 0 ? 1 : b.Brim.GetValueOrDefault((p.X, p.Y, p.Z), 1);
        }

        internal bool HasHard(int x, int y, int z)
        {
            if (hardGrid == null) return false;
            int lx = x - gx0, ly = y - gy0, lz = z - gz0;
            return (uint)lx < (uint)gnx && (uint)ly < (uint)gny && (uint)lz < (uint)gnz && hardGrid[(ly * gnz + lz) * gnx + lx];
        }
        const byte Sealed = 1, Cut = 2;
        /// <summary>The name of a place that is a whole cell. The dry parts of worked blocks have names above it.</summary>
        internal const int Whole = 0;
        static int Name(int x0, int bed, int z0, int x1, int z1) => 1 + (x0 | bed << 4 | z0 << 8 | x1 << 12 | z1 << 16);
        internal static int Name(Cuboidf box) { static int At(float v) => (int)(v * Carved.N); return Name(At(box.X1), At(box.Y1), At(box.Z1), At(box.X2) - 1, At(box.Z2) - 1); }
        Dictionary<(int, int, int), Carved> worked; Dictionary<(int, int, int, int), (Basin In, double Dry)> parts;
        Dictionary<(int, int, int), double> loose;
        /// <summary>How much water has room in a place, if all of it is open: what a chest or a cask takes up is left out.</summary>
        double Full((int X, int Y, int Z, int Pool) p)
        {
            var c = (p.X, p.Y, p.Z); if (p.Pool == Whole) return 1 - (loose?.GetValueOrDefault(c) ?? 0); foreach (var (at, room) in Places(c)) if (at == p) return room; return 0;
        }
        /// <summary>All places of a cell where water can stand, in a room or not.</summary>
        IEnumerable<((int X, int Y, int Z, int Pool) At, double Room)> Places((int X, int Y, int Z) c)
        {
            if (Shut(c) == Sealed) yield break; if (worked?.GetValueOrDefault(c) is not { } cut) { yield return ((c.X, c.Y, c.Z, Whole), 1 - (loose?.GetValueOrDefault(c) ?? 0)); yield break; }
            foreach (var p in cut.Pools) yield return ((c.X, c.Y, c.Z, Name(p.X0, p.Base, p.Z0, p.X1, p.Z1)), p.Bits / 4096.0);
        }
        /// <summary>Is the same block there as in the other map, as far as water is concerned?</summary>
        bool Same(HullMap old, (int X, int Y, int Z) c) => ReferenceEquals(worked?.GetValueOrDefault(c), old.worked?.GetValueOrDefault(c));
        /// <summary>The room that this very place is in.</summary>
        Basin Of((int X, int Y, int Z, int Pool) p) => p.Pool == Whole ? dry.TryGetValue((p.X, p.Y, p.Z), out var b) && b.CellSet != null ? b : null : parts?.GetValueOrDefault(p).In;
        /// <summary>What keeps water out there: a whole block, or a worked one such as a slab, which has a dry part of its own. A chest or a ladder does not, however hard it is.</summary>
        byte Shut((int X, int Y, int Z) c)
        {
            int lx = c.X - gx0, ly = c.Y - gy0, lz = c.Z - gz0;
            return shutGrid != null && (uint)lx < (uint)gnx && (uint)ly < (uint)gny && (uint)lz < (uint)gnz ? shutGrid[(ly * gnz + lz) * gnx + lx] : (byte)0;
        }

        internal void Keep((int, int, int) cell, Basin b) => dry[cell] = b;
        public Basin BasinAt(int x, int y, int z) => dry.TryGetValue((x, y, z), out var b) ? b : null;
        public GasBag BagAt(int x, int y, int z) => bagOf.TryGetValue((x, y, z), out var b) ? b : null;

        /// <summary>A piece of the hull: which feet, corners and outer blocks are in it, and the box that they fill, in the hull's own space.</summary>
        /// <summary>A box around all chunks: middle and half its size.</summary>
        internal V3 Mid, Half;
        internal struct Chunk { public int Feet, FeetEnd, Rim, RimEnd, Outer, OuterEnd; public V3 Mid, Half; }
        /// <summary>Something that pushes water aside: how much of a block it is, where in its cell its middle lies, and how far it reaches up and down from there. For a whole block that is half way, and half a block.</summary>
        internal readonly record struct Wetted(int X, int Y, int Z, double Fill, double Mid = .5, double Half = .5, double East = .5, double South = .5) { public double AtX => X + East; public double AtY => Y + Mid; public double AtZ => Z + South; }
        internal struct Bulk { public int From, End; public V3 Mid, Half, Centre; public double Fill; }

        internal static readonly (int Dx, int Dy, int Dz)[] FaceDirs = { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) };

        /// <summary>Of a cell, all that the shape needs to know.</summary>
        internal readonly record struct Cell(int X, int Y, int Z, bool Tight, bool Cloth, bool Hard, double Fill, double Wet, Carved Carved = null, bool OwnWind = false, bool Leafy = false, HullProfile Hull = HullProfile.None, byte RollAxis = 0, double CrushDepth = double.PositiveInfinity, Vintagestory.API.MathTools.Cuboidd Hung = null);

        /// <summary>
        /// For the wind: panels that lie within four blocks of each other and look nearly the same way, taken as one. The wind does not differ between them, and a balloon has thousands.
        /// In the water every panel stays by itself, because there it matters which of them are under.
        /// </summary>
        static List<Panel> Merged(Panel[] all)
        {
            var sums = new Dictionary<(int, int, int, int), (double X, double Y, double Z, double Nx, double Ny, double Nz, double A)>(all.Length / 2);
            foreach (var p in all)
            {
                int way = ((int)System.Math.Round(p.Nx * 6) + 6) * 169 + ((int)System.Math.Round(p.Ny * 6) + 6) * 13 + (int)System.Math.Round(p.Nz * 6) + 6; var key = ((int)System.Math.Floor(p.X) >> 2, (int)System.Math.Floor(p.Y) >> 2, (int)System.Math.Floor(p.Z) >> 2, way);
                sums.TryGetValue(key, out var s); sums[key] = (s.X + p.X * p.Area, s.Y + p.Y * p.Area, s.Z + p.Z * p.Area, s.Nx + p.Nx * p.Area, s.Ny + p.Ny * p.Area, s.Nz + p.Nz * p.Area, s.A + p.Area);
            }
            var made = new List<Panel>(sums.Count); foreach (var s in sums.Values) { double n = System.Math.Sqrt(s.Nx * s.Nx + s.Ny * s.Ny + s.Nz * s.Nz); made.Add(new Panel { X = s.X / s.A, Y = s.Y / s.A, Z = s.Z / s.A, Nx = s.Nx / n, Ny = s.Ny / n, Nz = s.Nz / n, Area = s.A }); } return made;
        }

        internal static HullMap Build(IReadOnlyCollection<VoxelCell> cells, HullMap old)
        {
            var all = new Cell[cells.Count]; int k = 0; foreach (var c in cells) all[k++] = new Cell(c.X, c.Y, c.Z, c.Tight, c.Cloth, c.Boxes.Length > 0, c.Fill, c.Wet, c.Carved, false, c.Leafy, c.Hull, c.RollAxis, c.CrushDepth, c.Hung);
            var map = Build(all); map.Inherit(old); return map;
        }

        /// <summary>Touches nothing but what it is given, so a large ship can have it done beside the game.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]          // called too seldom for the runtime to find out that it is worth its while
        internal static HullMap Build(Cell[] cells, bool simple = false)
        {
            var map = new HullMap();
            if (cells.Length == 0) return map;
            int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
            bool anyCloth = false;
            foreach (var c in cells)
            {
                x0 = System.Math.Min(x0, c.X); y0 = System.Math.Min(y0, c.Y); z0 = System.Math.Min(z0, c.Z);
                x1 = System.Math.Max(x1, c.X); y1 = System.Math.Max(y1, c.Y); z1 = System.Math.Max(z1, c.Z);
                if (c.Cloth) anyCloth = true;
            }
            const int M = 3;                                 // room around the body, wide enough for smoothing the normals
            x0 -= M; y0 -= M; z0 -= M;
            int nx = x1 - x0 + 1 + M, ny = y1 - y0 + 1 + M, nz = z1 - z0 + 1 + M, n = nx * ny * nz;
            int I(int x, int y, int z) => (y * nz + z) * nx + x;
            var tight = new bool[n]; var cloth = new bool[n]; bool[] apart = null;
            foreach (var c in cells)
            {
                int i = I(c.X - x0, c.Y - y0, c.Z - z0);
                tight[i] = c.Tight; cloth[i] = c.Cloth; if (c.OwnWind) (apart ??= new bool[n])[i] = true; if (c.Carved != null) (map.worked ??= new())[(c.X, c.Y, c.Z)] = c.Carved;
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

            // Hulls with worked blocks in them take the long way round, through every pool of theirs. All others stay with the short one.
            var seen = new bool[n]; var inBag = new bool[n]; var todo = new Stack<int>();
            Pools fine = null; int unit = 1; int[] rim = null, rimAt = null;
            bool Worked(int i) => fine != null && fine.First[i] > 0;
            bool Bowl(int i) => rim != null && !tight[i] && !Worked(i) && rim[i] > i / (nx * nz) * unit;
            if (!simple || anyCloth)
            {
                if (!simple) foreach (var c in cells) if (c.Carved != null) { fine = new Pools(cells, tight, step, I, nx, ny, nz, x0, y0, z0); break; }
                unit = fine == null ? 1 : Carved.N;
                if (!simple) (rim, rimAt) = fine == null ? Flood(1) : fine.Flood(1);
                var lip = anyCloth ? (fine == null ? Flood(-1).Level : fine.Flood(-1).Level) : null;
                bool Dome(int i) => lip != null && !tight[i] && !Worked(i) && lip[i] > -(i / (nx * nz)) * unit;

                // Bags first: a closed bag is a dome and a bowl at once, and it is a bag.
                if (anyCloth)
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
                    // Cloth with no air behind it is only cloth: it weighs something and stands in the wind. Below the highest mouth of a balloon there can be dozens of such pieces. They are listed, so that
                    // whoever draws the balloon finds all of it, but they have no volume and take no heat.
                    if (bag.Cells.Count == 0)
                    {
                        bag.LocalCentre = new Vec3d(sx / bag.Cloth.Count, sy / bag.Cloth.Count, sz / bag.Cloth.Count); map.Bags.Add(bag); foreach (var c in bag.Cloth) map.bagOf[c] = bag; continue;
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

                if (!simple)
                {
                    Array.Clear(seen); fine?.Basins(map, rim, rimAt, inBag);
                    for (int s = 0; s < n && fine == null; s++)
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
                }
            }

            if (map.Basins.Count > 0)
            {
                Dictionary<(int, int, int), double> crushByCell = null;
                HashSet<(int, int, int)> solidOrSealed = null; int number = 0;
                foreach (var b in map.Basins)
                {
                    var cs = new HashSet<(int, int, int)>(b.Cells.Count + b.Parts.Count);
                    int maxY = b.Floor;
                    foreach (var c in b.Cells) { cs.Add(c); if (c.Y > maxY) maxY = c.Y; }
                    foreach (var p in b.Parts) { cs.Add((p.X, p.Y, p.Z)); var at = (p.X, p.Y, p.Z, Name(p.Box)); double all = p.Share; foreach (var (q, room) in map.Places((p.X, p.Y, p.Z))) if (q == at) all = room; (map.parts ??= new())[at] = (b, p.Share / all); if (p.Y > maxY) maxY = p.Y; }
                    b.CellSet = cs; b.Number = number++;
                    b.Ceiling = maxY + 1;
                }
                foreach (var b in map.Basins)
                {
                    var cs = b.CellSet;
                    var ws = new HashSet<(int, int, int)>();
                    if (b.Sealed && crushByCell == null)
                    {
                        crushByCell = new Dictionary<(int, int, int), double>(cells.Length);
                        solidOrSealed = new HashSet<(int, int, int)>(cells.Length * 2);
                        foreach (var c in cells)
                        {
                            if (c.Tight || c.Carved is { Wall: true })
                            {
                                crushByCell[(c.X, c.Y, c.Z)] = c.CrushDepth;
                                solidOrSealed.Add((c.X, c.Y, c.Z));
                            }
                        }
                        foreach (var sb in map.Basins)
                            if (sb.Sealed)
                                foreach (var sc in sb.CellSet) solidOrSealed.Add(sc);
                    }
                    bool TouchesSea((int X, int Y, int Z) cell)
                    {
                        if (solidOrSealed == null) return true;
                        for (int d = 0; d < 6; d++)
                        {
                            var o = (cell.X + FaceDirs[d].Dx, cell.Y + FaceDirs[d].Dy, cell.Z + FaceDirs[d].Dz);
                            if (!solidOrSealed.Contains(o)) return true;
                        }
                        return false;
                    }
                    double minCrush = double.PositiveInfinity;
                    (int X, int Y, int Z) weakest = default;
                    // Exterior walls touching open sea bear raw hydrostatic pressure; double-walled / backed inner walls get a modest 1.25x backing margin (never infinite) so single walls fail straight to the sea first and double hulls still fail progressively.
                    void ConsiderWall((int X, int Y, int Z) wc)
                    {
                        if (!b.Sealed || crushByCell == null || !crushByCell.TryGetValue(wc, out double cd)) return;
                        double eff = TouchesSea(wc) ? cd : cd * 1.25;
                        if (eff < minCrush)
                        {
                            minCrush = eff;
                            weakest = wc;
                        }
                    }
                    foreach (var p in b.Parts)
                    {
                        var pc = (p.X, p.Y, p.Z);
                        ws.Add(pc);
                        ConsiderWall(pc);
                    }
                    foreach (var (cx, cy, cz) in cs)
                    {
                        for (int d = 0; d < 6; d++)
                        {
                            var nb = (cx + FaceDirs[d].Dx, cy + FaceDirs[d].Dy, cz + FaceDirs[d].Dz);
                            if (cs.Contains(nb)) continue;
                            if (!ws.Add(nb)) continue;
                            ConsiderWall(nb);
                        }
                    }
                    b.WallSet = ws;
                    if (b.Sealed && double.IsFinite(minCrush))
                    {
                        b.CrushDepth = minCrush;
                        b.WeakestCell = weakest;
                    }
                }
            }

            // Build selectable hull-wide bottom surface when planking blocks are present.
            bool[] isHull = null;
            if (!simple)
            {
                List<(int X, int Y, int Z, HullProfile Profile)> hullCells = null;
                foreach (var c in cells)
                {
                    if (c.Hull == HullProfile.None) continue;
                    (hullCells ??= new()).Add((c.X, c.Y, c.Z, c.Hull));
                    (isHull ??= new bool[n])[I(c.X - x0, c.Y - y0, c.Z - z0)] = true;
                }
                if (hullCells != null && hullCells.Count >= 4) map.Hull = HullShape.Build(hullCells);
            }
            var hull = map.Hull;

            // Sides that meet the open air or water, with their slope.
            var panels = new List<Panel>();
            var bottomDone = hull != null ? new HashSet<(int X, int Z)>() : null;
            bool Full(int i) => tight[i] || inBag[i] || fine != null && fine.Wall[i];
            for (int i = 0; i < n; i++)
            {
                if (!Full(i) || apart != null && apart[i]) continue;
                int x = i % nx, y = i / (nx * nz), z = i / nx % nz;
                int wx = x + x0, wy = y + y0, wz = z + z0;
                bool hullCell = hull != null && isHull != null && isHull[i] && hull.HasColumn(wx, wz);
                bool emittedBottom = false;
                if (hullCell)
                {
                    // Emit one exact sloped bottom panel per exposed hull column (even if the lowest block itself was carved above y+1),
                    // skipping when a non-planking solid block directly underlies it so solid junctions are never double-counted.
                    if (wy == hull.ColumnMinY(wx, wz) && !Full(i + step[3]) && bottomDone.Add((wx, wz))
                        && hull.BottomPanel(wx, wz, out double cx, out double cy, out double cz, out double pnx, out double pny, out double pnz, out double pArea))
                    {
                        panels.Add(new Panel { X = cx, Y = cy, Z = cz, Nx = pnx, Ny = pny, Nz = pnz, Area = pArea });
                        emittedBottom = true;
                    }
                    if (hull.IsCarvedAway(wx, wy, wz)) continue;
                }
                for (int d = 0; d < 6; d++)
                {
                    int j = i + step[d];
                    if (Full(j) || Bowl(j)) continue;
                    int ox = d == 0 ? 1 : d == 1 ? -1 : 0, oy = d == 2 ? 1 : d == 3 ? -1 : 0, oz = d == 4 ? 1 : d == 5 ? -1 : 0;
                    if (oy == -1 && emittedBottom) continue; // already represented by exact HullShape.BottomPanel
                    double sideScale = 1.0, sideMidY = 0.5;
                    if (hullCell && oy == 0 && hull.TouchesBottom(wx, wy, wz))
                    {
                        hull.CellVolume(wx, wy, wz, out double cFill, out double cMid, out _);
                        sideScale = cFill;
                        sideMidY = cMid;
                        if (sideScale < 0.05) continue;
                    }
                    double py = wy + (oy == 0 ? sideMidY : 0.5 + oy * 0.5);
                    if (simple) { panels.Add(new Panel { X = wx + .5 + ox * .5, Y = py, Z = wz + .5 + oz * .5, Nx = ox, Ny = oy, Nz = oz, Area = sideScale }); continue; }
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
                    double area = (gx * ox + gy * oy + gz * oz) / len * sideScale;
                    if (area < .05) continue;
                    panels.Add(new Panel { X = wx + .5 + ox * .5, Y = py, Z = wz + .5 + oz * .5, Nx = gx / len, Ny = gy / len, Nz = gz / len, Area = area });
                }
            }
            map.Panels = panels.ToArray();

            // What can touch something: feet, corners and outer blocks. All of it lies within the grid, so plain marks do instead of sets.
            var hard = new bool[n]; var shut = new byte[n]; foreach (var c in cells) { int i = I(c.X - x0, c.Y - y0, c.Z - z0); hard[i] |= c.Hard; if (c.Tight || c.Carved is { Pools.Length: 0 }) shut[i] = Sealed; else if (c.Carved is { Wall: true }) shut[i] = Cut; }
            map.shutGrid = shut;
            (map.hardGrid, map.gx0, map.gy0, map.gz0, map.gnx, map.gny, map.gnz) = (hard, x0, y0, z0, nx, ny, nz);
            foreach (var c in cells) if (c.Hung is { } h)
            {
                if (ReferenceEquals(hard, map.hardGrid)) hard = (bool[])hard.Clone(); hard[I(c.X - x0, c.Y - y0, c.Z - z0)] = false; int m = map.Hung.Length; Array.Resize(ref map.Hung, m + 8); (map.HungAt ??= new())[(c.X, c.Y, c.Z)] = h;
                for (int k = 0; k < 8; k++) map.Hung[m + k] = new V3(c.X + ((k & 1) == 0 ? h.X1 : h.X2), c.Y + (k < 4 ? h.Y1 : h.Y2), c.Z + ((k & 2) == 0 ? h.Z1 : h.Z2));
            }
            if (map.Hung.Length > 0)
            {
                V3 lo = map.Hung[0], hi = lo; foreach (var h in map.Hung) { lo = new V3(System.Math.Min(lo.X, h.X), System.Math.Min(lo.Y, h.Y), System.Math.Min(lo.Z, h.Z)); hi = new V3(System.Math.Max(hi.X, h.X), System.Math.Max(hi.Y, h.Y), System.Math.Max(hi.Z, h.Z)); }
                (map.HungMid, map.HungHalf) = ((lo + hi) * .5, (hi - lo) * .5);
            }
            var there = new bool[n]; bool anyRoll = false; foreach (var c in cells) { if (!c.Leafy) there[I(c.X - x0, c.Y - y0, c.Z - z0)] = true; if (c.RollAxis != 0 && c.Hard) anyRoll = true; }
            var foot = new bool[n]; var corner = new bool[n]; var cornerRoll = anyRoll ? new byte[n] : null; var feet = new List<(int X, int Y, int Z)>(); var corners = new List<(int X, int Y, int Z)>(); var outer = new List<(int X, int Y, int Z)>(); int up1 = nx * nz;
            void Mark(bool[] on, List<(int X, int Y, int Z)> to, int i) { if (on[i]) return; on[i] = true; to.Add(At(i)); }
            foreach (var c in cells)
            {
                int i = I(c.X - x0, c.Y - y0, c.Z - z0);
                if (c.Leafy) continue;
                if (!there[i + 1] || !there[i - 1] || !there[i + nx] || !there[i - nx] || !there[i - up1]) outer.Add((c.X, c.Y, c.Z));
                if (!c.Hard || c.Hung != null) continue;
                for (int k = 0; k < 4; k++)
                {
                    int a = k & 1, b = k >> 1;
                    if (!hard[i - up1])
                    {
                        int fi0 = i + a + b * nx;
                        Mark(foot, feet, fi0);
                        if (cornerRoll != null)
                        {
                            byte prev = cornerRoll[fi0];
                            if (c.RollAxis == 0) cornerRoll[fi0] = 255;
                            else if (prev == 0) cornerRoll[fi0] = c.RollAxis;
                            else if (prev != c.RollAxis) cornerRoll[fi0] = 255;
                        }
                    }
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
            if (cornerRoll != null && map.Feet.Length > 0)
            {
                var fr = new byte[map.Feet.Length];
                for (int k = 0; k < map.Feet.Length; k++)
                {
                    var fp = map.Feet[k];
                    byte r = cornerRoll[I(fp.X - x0, fp.Y - y0, fp.Z - z0)];
                    fr[k] = r < 255 ? r : (byte)0;
                }
                map.FootRoll = fr;
                // Runners slide, and are no wheels.
                foreach (var c in cells) if (c.RollAxis is 1 or 2 && c.Hard && !hard[I(c.X - x0, c.Y - y0, c.Z - z0) - up1]) { (map.Wheels ??= new()).Add((c.X, c.Y, c.Z)); if (map.WheelRoll == 0) map.WheelRoll = c.RollAxis; }
                if (map.Wheels != null) { map.RimRoll = new byte[map.Rim.Length]; for (int k = 0; k < map.Rim.Length; k++) { int at = I(map.Rim[k].X - x0, map.Rim[k].Y - y0, map.Rim[k].Z - z0); if (foot[at] && cornerRoll[at] is 1 or 2) map.RimRoll[k] = cornerRoll[at]; } }
            }
            var chunks = new List<Chunk>(); int fi = 0, ri = 0, oi = 0;
            while (fi < map.Feet.Length || ri < map.Rim.Length || oi < map.Outer.Length)
            {
                int own = int.MaxValue; if (fi < map.Feet.Length) own = System.Math.Min(own, Of(map.Feet[fi], 3)); if (ri < map.Rim.Length) own = System.Math.Min(own, Of(map.Rim[ri], 3)); if (oi < map.Outer.Length) own = System.Math.Min(own, Of(map.Outer[oi], 3));
                var c = new Chunk { Feet = fi, Rim = ri, Outer = oi }; V3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9);
                void Grow((int X, int Y, int Z) q, int more) { lo = new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)); hi = new V3(System.Math.Max(hi.X, q.X + more), System.Math.Max(hi.Y, q.Y + more), System.Math.Max(hi.Z, q.Z + more)); }
                for (; fi < map.Feet.Length && Of(map.Feet[fi], 3) == own; fi++) Grow(map.Feet[fi], 0); for (; ri < map.Rim.Length && Of(map.Rim[ri], 3) == own; ri++) Grow(map.Rim[ri], 0); for (; oi < map.Outer.Length && Of(map.Outer[oi], 3) == own; oi++) Grow(map.Outer[oi], 1);
                (c.FeetEnd, c.RimEnd, c.OuterEnd, c.Mid, c.Half) = (fi, ri, oi, (lo + hi) * .5, (hi - lo) * .5); chunks.Add(c);
            }
            map.Chunks = chunks.ToArray(); { V3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9); foreach (var c in map.Chunks) { V3 a = c.Mid - c.Half, b = c.Mid + c.Half; lo = new V3(System.Math.Min(lo.X, a.X), System.Math.Min(lo.Y, a.Y), System.Math.Min(lo.Z, a.Z)); hi = new V3(System.Math.Max(hi.X, b.X), System.Math.Max(hi.Y, b.Y), System.Math.Max(hi.Z, b.Z)); } if (map.Chunks.Length > 0) (map.Mid, map.Half) = ((lo + hi) * .5, (hi - lo) * .5); }

            var wets = new List<Wetted>(cells.Length); bool narrow = x1 - x0 < 6 + 4 || z1 - z0 < 6 + 4;          // a narrow hull is held upright by what is within its blocks: that takes four places in each
            void Lies(int x, int y, int z, double fill, double mid, double half) { if (!narrow) { wets.Add(new(x, y, z, fill, mid, half)); return; } for (int q = 0; q < 4; q++) wets.Add(new(x, y, z, fill / 4, mid, half, (q & 1) == 0 ? .2113 : .7887, q < 2 ? .2113 : .7887)); }
            // What stands in a dry cell pushes no water aside of its own: the cell does that. It leaves less room for water that comes in.
            void Block(in Cell c, double fill, double mid, double half)
            {
                if (fill > 0 && !c.Tight) (map.loose ??= new())[(c.X, c.Y, c.Z)] = System.Math.Min(.95, fill);
                if (fill <= 0 || map.BasinAt(c.X, c.Y, c.Z) is not { } room) { Lies(c.X, c.Y, c.Z, fill, mid, half); return; }
                room.Stand((c.X, c.Y, c.Z), fill); double dry = room.Brim.GetValueOrDefault((c.X, c.Y, c.Z), 1); if (dry < 1) Lies(c.X, c.Y, c.Z, fill * (1 - dry), (1 + dry) / 2, (1 - dry) / 2);
            }
            foreach (var c in cells)
            {
                if (c.Carved is { } k && fine != null) k.Columns(fine.DryIn(c.X - x0, c.Y - y0, c.Z - z0), narrow, (ex, mid, so, fill, half) => wets.Add(new(c.X, c.Y, c.Z, fill, mid, half, ex, so)));
                else if (hull != null && c.Hull != HullProfile.None && hull.HasColumn(c.X, c.Z))
                {
                    hull.CellVolume(c.X, c.Y, c.Z, out double cFill, out double cMid, out double cHalf);
                    if (cFill > 0.005) Block(c, c.Wet * cFill, cMid, cHalf);
                }
                else Block(c, c.Wet, .5, .5);
            }
            foreach (var b in map.Basins) foreach (var c in b.Cells) { double dry = b.Brim.GetValueOrDefault(c, 1); Lies(c.X, c.Y, c.Z, dry, dry / 2, dry / 2); }
            wets.Sort((a, b) => Of((a.X, a.Y, a.Z), 2) - Of((b.X, b.Y, b.Z), 2)); map.Wets = wets.ToArray(); var bulks = new List<Bulk>();
            for (int i = 0; i < map.Wets.Length;)
            {
                int own = Of((map.Wets[i].X, map.Wets[i].Y, map.Wets[i].Z), 2); var b = new Bulk { From = i }; V3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9), sum = default;
                for (; i < map.Wets.Length && Of((map.Wets[i].X, map.Wets[i].Y, map.Wets[i].Z), 2) == own; i++)
                {
                    var q = map.Wets[i]; lo = new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)); hi = new V3(System.Math.Max(hi.X, q.X + 1), System.Math.Max(hi.Y, q.Y + 1), System.Math.Max(hi.Z, q.Z + 1));
                    b.Fill += q.Fill; sum += new V3(q.AtX, q.AtY, q.AtZ) * q.Fill;
                }
                (b.End, b.Mid, b.Half, b.Centre) = (i, (lo + hi) * .5, (hi - lo) * .5, sum * (1 / b.Fill)); bulks.Add(b);
            }
            map.Bulks = bulks.ToArray();

            // Whole rows for the processor, the last one filled up with panels that have no area.
            double[][] Rows(int count, int wide) { int full = (count + Vector<double>.Count - 1) / Vector<double>.Count * Vector<double>.Count; var rows = new double[wide][]; for (int r = 0; r < wide; r++) rows[r] = new double[full]; return rows; }
            var sides = Merged(map.Panels); map.Sides = Rows(sides.Count, 7); for (int i = 0; i < sides.Count; i++) { var q = sides[i]; (map.Sides[0][i], map.Sides[1][i], map.Sides[2][i], map.Sides[3][i], map.Sides[4][i], map.Sides[5][i], map.Sides[6][i]) = (q.X, q.Y, q.Z, q.Nx, q.Ny, q.Nz, q.Area); }
            var slim = new List<Cell>(); foreach (var c in cells) if (!c.Tight && !c.OwnWind && !map.dry.ContainsKey((c.X, c.Y, c.Z)) && c.Carved is not { Wall: true }) slim.Add(c);          // what stands down in the hull is out of the wind
            map.SlimCount = slim.Count; map.Slim = Rows(slim.Count, 4); for (int i = 0; i < slim.Count; i++) { var q = slim[i]; (map.Slim[0][i], map.Slim[1][i], map.Slim[2][i], map.Slim[3][i]) = (q.X + .5, q.Y + .5, q.Z + .5, System.Math.Pow(q.Fill, 2.0 / 3.0)); }
            return map;
        }
        internal int SlimCount;

        /// <summary>A bag that was only patched keeps its heat, a hull its water and localized dynamic leaks (never duplicated or dropped across bulkhead splits).</summary>
        /// <param name="deep">How far under the sea the middle of a cell lies now. Null or not a number: there is no sea.</param>
        internal void Inherit(HullMap old, System.Func<(int X, int Y, int Z), double> deep = null)
        {
            if (old == null) return;
            var full = old.Bags.FindAll(b => b.Volume > 0); foreach (var b in Bags) if (b.Volume > 0 && Nearest(full, o => o.LocalCentre, b.LocalCentre) is { } was) (b.Celsius, b.Outside, b.AboveSea, b.Here) = (was.Celsius, was.Outside, was.AboveSea, was.Here);
            var best = new (double Weight, double Air, bool Tank)[Basins.Count]; var opened = Opened(old, deep, best);

            // 1. The water of each old room goes where its places are now, so that a new bulkhead divides it and none is lost or made. A block that was changed says nothing: it may be the very wall between two rooms.
            var overlaps = new double[Basins.Count]; double over = 0;
            static double Fill(Holed hole, double water) { double more = System.Math.Clamp(water, 0, System.Math.Max(0, hole.Size - hole.Water)); hole.Water += more; return water - more; }
            foreach (var was in old.Basins)
            {
                double total = 0; Array.Clear(overlaps);
                foreach (var (at, room) in was.Spots()) if (Same(old, (at.X, at.Y, at.Z)) && Of(at) is { } b) { overlaps[b.Number] += room; total += room; }
                if (total == 0 && opened?.ContainsKey(was) != true) foreach (var (at, room) in was.Spots()) if (!Same(old, (at.X, at.Y, at.Z)) && Basins.Find(o => o.Contains(at.X, at.Y, at.Z)) is { } b) { overlaps[b.Number] += room; total += room; }          // a room of a block or two
                double left = was.Water;
                for (int ni = 0; ni < Basins.Count; ni++)
                {
                    if (overlaps[ni] <= 0) continue; var nb = Basins[ni]; if (overlaps[ni] > best[ni].Weight) best[ni] = (overlaps[ni], was.Air, was.IsTank);
                    double had = nb.Water; nb.Water = System.Math.Min(nb.Volume, had + was.Water * (overlaps[ni] / total)); left -= nb.Water - had;
                }
                // What the rooms that are left cannot hold stands in the part that is open now, or runs out there. How much of it can stay is told by the sea when it is shut.
                over += left > 1e-9 && opened != null && opened.TryGetValue(was, out var hole) ? Fill(hole, left) : left;
            }
            if (over > 1e-9 && opened != null) foreach (var hole in opened.Values) over = Fill(hole, over);
            if (deep != null) foreach (var b in Basins)
            {
                double sea = 0; foreach (var (at, _) in b.Spots()) if (Known(old, at) is < 1 and var known && Dry(at) is var now && now > known) sea += Wet(deep, (at.X, at.Y, at.Z), known, now) * Full(at);
                if (sea > 0) b.Water = System.Math.Min(b.Volume, b.Water + sea);
            }
            foreach (var b in Basins) if (best[b.Number] is { Weight: > 0 } was) (b.Air, b.IsTank) = (was.Air, was.Tank);

            // 2. Re-home each dynamic leak individually to AT MOST ONE new basin by spatial containment/adjacency (never duplicated on split, never wiped on centroid shift).
            foreach (var was in old.Basins)
            {
                for (int li = 0; li < was.DynamicLeaks.Count; li++)
                {
                    var (at, area) = was.DynamicLeaks[li];
                    int lx = (int)System.Math.Floor(at.X), ly = (int)System.Math.Floor(at.Y), lz = (int)System.Math.Floor(at.Z);
                    var atVec = Rope.Of(at);
                    Basin target = null;
                    double bestD2 = double.MaxValue;

                    // Pass A: exact cell containment or direct 6-neighbor wall adjacency.
                    for (int ni = 0; ni < Basins.Count; ni++)
                    {
                        var nb = Basins[ni];
                        if (!nb.Contains(lx, ly, lz) && !nb.Borders(lx, ly, lz)) continue;
                        double d2 = nb.Centre.SquareDistanceTo(atVec);
                        if (d2 < bestD2) { bestD2 = d2; target = nb; }
                    }
                    // Pass B: 26-neighbor wall adjacency (for outer-corner / bottom-slab breaches).
                    if (target == null)
                    {
                        for (int ni = 0; ni < Basins.Count; ni++)
                        {
                            var nb = Basins[ni];
                            bool adj = false;
                            for (int dx = -1; dx <= 1 && !adj; dx++)
                                for (int dy = -1; dy <= 1 && !adj; dy++)
                                    for (int dz = -1; dz <= 1 && !adj; dz++)
                                        if (nb.Borders(lx + dx, ly + dy, lz + dz)) adj = true;
                            if (!adj) continue;
                            double d2 = nb.Centre.SquareDistanceTo(atVec);
                            if (d2 < bestD2) { bestD2 = d2; target = nb; }
                        }
                    }
                    // Pass C: single nearest basin within 6 blocks.
                    if (target == null)
                    {
                        double maxD2 = 36.0;
                        for (int ni = 0; ni < Basins.Count; ni++)
                        {
                            double d2 = Basins[ni].Centre.SquareDistanceTo(atVec);
                            if (d2 < maxD2) { maxD2 = d2; target = Basins[ni]; }
                        }
                    }
                    if (target != null && target.DynamicLeaks.Count < Basin.MaxDynamicLeaks)
                        target.DynamicLeaks.Add((at, area));
                }
            }
        }

        /// <summary>
        /// A room that was dry and stands open since then: its places, each from how far up to how far up, and the water in it. While it lies in the sea, more runs in through a hole of one block.
        /// Walls that were taken out since then are in it as well, the sea gets to them through the same hole. They are not its own: when nothing else is left, it is forgotten.
        /// </summary>
        internal sealed class Holed
        {
            public readonly Dictionary<(int X, int Y, int Z, int Pool), (double From, double To, bool Own)> Places = new(); public double Water, Size; public (int X, int Y, int Z) Low; public bool IsTank;
            /// <param name="head">How high the sea stands above the bottom of its lowest place.</param>
            /// <returns>Whether more of it came in.</returns>
            public bool Runs(double head, double dt) { if (!(head > 0) || Water >= Size) return false; Water = System.Math.Min(Size, Water + .6 * System.Math.Sqrt(2 * Air.Gravity * head) * dt); return true; }
        }
        /// <summary>One for each room, so that the water of a flooded one does not go over into a dry one.</summary>
        internal List<Holed> Open;
        /// <summary>How much of a cell between these two heights lies under the sea.</summary>
        static double Wet(System.Func<(int X, int Y, int Z), double> deep, (int X, int Y, int Z) c, double from, double to) { if (deep == null) return 0; double d = deep(c) + .5; return double.IsNaN(d) ? 0 : System.Math.Max(0, System.Math.Min(to, d) - from); }

        /// <summary>How much of the water in a room that stands open would stay there: no more than the sea leaves in it.</summary>
        internal double Inside(Holed open, System.Func<(int X, int Y, int Z), double> deep)
        {
            double most = 0; foreach (var (at, (from, to, _)) in open.Places) most += Wet(deep, (at.X, at.Y, at.Z), from, to) * Full(at); return System.Math.Min(most, open.Water);
        }

        /// <summary>Keeps in mind which places of a room the sea can now get at, and says which old room that was. A room that was closed again takes along the water that stood in its places.</summary>
        Dictionary<Basin, Holed> Opened(HullMap old, System.Func<(int X, int Y, int Z), double> deep, (double Weight, double Air, bool Tank)[] best)
        {
            Dictionary<Basin, Holed> of = null; HashSet<(int, int, int, int)> told = null; HashSet<(int, int, int)> left = null; var turned = new List<(int, int, int, int)>();
            // Of a block that was changed, the places that it has now stand for those that it had.
            void Follow((int X, int Y, int Z, int Pool) p, double from, double to, bool own, Holed into, Action<(int X, int Y, int Z, int Pool), double, double> closed)
            {
                var c = (p.X, p.Y, p.Z);
                if (Same(old, c))
                {
                    if (Shut(c) == Sealed) return; double now = Dry(p); if (closed != null && now > from) closed(p, from, System.Math.Min(to, now));          // at the rim only what lies above it stands open
                    if (System.Math.Max(from, now) is var low && low < to) into.Places[p] = (low, to, own); return;
                }
                foreach (var (q, _) in Places(c)) if ((told ??= new()).Add(q))
                {
                    double now = Dry(q); if (now < 1) { into.Places[q] = (now, 1, false); if (own) turned.Add(q); } if (now > 0 && closed != null && !old.Basins.Exists(o => o.Contains(c.X, c.Y, c.Z))) closed(q, 0, now);
                }
            }
            bool Stays(Holed open)
            {
                bool any = false; foreach (var (_, _, own) in open.Places.Values) if (own) { any = true; break; }
                if (any) { foreach (var q in turned) open.Places[q] = open.Places[q] with { Own = true }; (Open ??= new()).Add(open); } else { told?.ExceptWith(turned); foreach (var p in open.Places.Keys) (left ??= new()).Add((p.X, p.Y, p.Z)); }
                turned.Clear(); return any;
            }
            if (old.Open != null) foreach (var had in old.Open)
            {
                var kept = new Holed { IsTank = had.IsTank }; double shut = 0; double[] held = null, most = null;
                void Closed((int X, int Y, int Z, int Pool) p, double from, double to)
                {
                    held ??= new double[Basins.Count]; most ??= new double[Basins.Count]; int k = Of(p).Number; double full = Full(p), room = (to - from) * full; shut += room; held[k] += room; most[k] += Wet(deep, (p.X, p.Y, p.Z), from, to) * full;
                }
                foreach (var (at, (from, to, own)) in had.Places) Follow(at, from, to, own, kept, Closed); double all = shut; foreach (var (at, (from, to, _)) in kept.Places) all += (to - from) * Full(at);
                if (held != null)
                {
                    double inside = old.Inside(had, deep); foreach (var b in Basins) if (held[b.Number] is > 0 and var part)
                    {
                        b.Water = System.Math.Min(b.Volume, b.Water + System.Math.Min(most[b.Number], inside * part / all)); if (part > best[b.Number].Weight) best[b.Number] = (part, 1, had.IsTank && part > b.Volume / 2);          // a small tank that was torn down makes no tank of the hold around it
                    }
                }
                if (all > 0) kept.Water = had.Water * (1 - shut / all); Stays(kept);
            }
            foreach (var was in old.Basins)
            {
                var open = new Holed { IsTank = was.IsTank }; foreach (var (at, _) in was.Spots()) Follow(at, 0, old.Dry(at), true, open, null); if (Stays(open)) (of ??= new())[was] = open;
            }
            if (Open != null) foreach (var open in Open)
            {
                // Walls beside it that are gone since the last map, and those behind them. The same for what was left of a room that is forgotten.
                var todo = new Stack<(int X, int Y, int Z)>(); foreach (var p in open.Places.Keys) todo.Push((p.X, p.Y, p.Z));
                while (todo.TryPop(out var c)) foreach (var (dx, dy, dz) in FaceDirs)
                {
                    var o = (c.X + dx, c.Y + dy, c.Z + dz); if (Shut(o) == Sealed || old.Shut(o) != Sealed && left?.Contains(o) != true) continue; bool any = false;
                    foreach (var (q, _) in Places(o)) if (Dry(q) is < 1 and var now && !Open.Exists(e => e.Places.ContainsKey(q))) { open.Places[q] = (now, 1, false); any = true; } if (any) todo.Push(o);
                }
                // A block that was set there has pushed out what it is large.
                open.Size = 0; open.Low = (0, int.MaxValue, 0); foreach (var (at, (from, to, own)) in open.Places) { open.Size += (to - from) * Full(at); if (own && at.Y < open.Low.Y) open.Low = (at.X, at.Y, at.Z); } open.Water = System.Math.Min(open.Water, open.Size);
            }
            return of;
        }

        /// <summary>How far up in this place is it known what was there before: a room, one that stood open, or a wall? Everything above is the sea.</summary>
        double Known(HullMap old, (int X, int Y, int Z, int Pool) p)
        {
            var c = (p.X, p.Y, p.Z); if (old.Shut(c) == Sealed) return 1; if (Same(old, c)) { double up = old.Dry(p); if (old.Open != null) foreach (var o in old.Open) if (o.Places.TryGetValue(p, out var part)) up = System.Math.Max(up, part.To); return up; }
            if (old.Basins.Exists(b => b.Contains(p.X, p.Y, p.Z))) return 1; foreach (var (q, _) in old.Places(c)) if (old.Open != null && old.Open.Exists(o => o.Places.ContainsKey(q))) return 1; return 0;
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

    /// <summary>The search for dry rooms once more, for hulls with worked blocks in them. Heights are counted in sixteenths of a block, and every pool in a worked block is a place of its own.</summary>
    sealed class Pools
    {
        readonly int nx, ny, nz, n, x0, y0, z0; readonly int[] step; readonly bool[] tight; readonly List<(int Cell, Carved.Pool Pool)> more = new();
        /// <summary>Of a worked block, one more than the number of its first pool. Nothing for all others.</summary>
        public readonly int[] First; readonly Carved[] carved; public readonly bool[] Wall;
        int[] to = new int[64], high = new int[64]; int found; readonly List<(int To, int Wide, V3 At)> gaps = new();
        /// <summary>A way narrower than this, in bits of a block's side, is a leak and not an opening.</summary>
        const int Narrow = 64;
        readonly Dictionary<int, int[]> dryIn = new();
        /// <summary>How far up each pool of a worked block is dry, in rows. Nothing: none of it is.</summary>
        public int[] DryIn(int x, int y, int z) => dryIn.GetValueOrDefault((y * nz + z) * nx + x);

        public Pools(HullMap.Cell[] cells, bool[] tight, int[] step, Func<int, int, int, int> at, int nx, int ny, int nz, int x0, int y0, int z0)
        {
            (this.tight, this.step, this.nx, this.ny, this.nz, this.x0, this.y0, this.z0, n) = (tight, step, nx, ny, nz, x0, y0, z0, nx * ny * nz); First = new int[n]; carved = new Carved[n]; Wall = new bool[n];
            foreach (var c in cells) if (c.Carved != null) { int i = at(c.X - x0, c.Y - y0, c.Z - z0); carved[i] = c.Carved; Wall[i] = c.Carved.Wall; First[i] = more.Count + 1; foreach (var p in c.Carved.Pools) more.Add((i, p)); if (c.Carved.Pools.Length == 0) tight[i] = true; }
        }

        int CellOf(int node) => node < n ? node : more[node - n].Cell;
        int Y(int i) => i / (nx * nz);
        /// <summary>The lowest that a place reaches, in sixteenths.</summary>
        int Bed(int node) => node < n ? Y(node) * Carved.N : Y(more[node - n].Cell) * Carved.N + more[node - n].Pool.Base;

        void Add(int node, int height) { if (found == to.Length) { Array.Resize(ref to, found * 2); Array.Resize(ref high, found * 2); } to[found] = node; high[found++] = height; }

        /// <summary>Where one gets from here, and how high the water has to stand for it. Turned round for hot air, which only counts whole blocks.</summary>
        void Look(int node, int up)
        {
            found = 0; gaps.Clear(); int i = CellOf(node), x = i % nx, y = Y(i), z = i / nx % nz; var own = node < n ? null : more[node - n].Pool;
            for (int d = 0; d < 6; d++)
            {
                int xx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), yy = y + (d == 2 ? 1 : d == 3 ? -1 : 0), zz = z + (d == 4 ? 1 : d == 5 ? -1 : 0); if (xx < 0 || yy < 0 || zz < 0 || xx >= nx || yy >= ny || zz >= nz) continue;
                int j = i + step[d]; if (tight[j]) continue; var gate = own?.Gate[d]; if (own != null && gate == null) continue; bool side = d is not (2 or 3); int foot = yy * Carved.N;
                bool Leaks(int k, ushort[] a, ushort[] b)
                {
                    int wide = a == null ? Carved.Wide(b, null) : Carved.Wide(a, b); if (wide >= Narrow) return false; if (up < 0) return true; double r = 0, s = 0; int bits = 0; for (int row = 0; row < Carved.N; row++) for (int bit = 0; bit < Carved.N; bit++) if ((((a?[row] ?? 0xffff) & (b?[row] ?? 0xffff)) >> bit & 1) != 0) { r += row + .5; s += bit + .5; bits++; } if (bits == 0) return true; r /= bits * 16; s /= bits * 16;
                    gaps.Add((k, wide, new V3(x + x0, y + y0, z + z0) + (d switch { 0 => new V3(1, r, s), 1 => new V3(0, r, s), 2 => new V3(s, 1, r), 3 => new V3(s, 0, r), 4 => new V3(s, r, 1), _ => new V3(s, r, 0) }))); return true;
                }
                if (carved[j] == null) { if (gate != null && Leaks(j, gate, null)) continue; Add(j, up > 0 ? foot + (side && own != null ? own.Sill[d] : 0) : -foot); continue; }
                var pools = carved[j].Pools; for (int k = 0; k < pools.Length; k++)
                {
                    if (pools[k].Gate[d ^ 1] is not { } other) continue; int row = gate == null ? pools[k].Sill[d ^ 1] : Carved.Meet(gate, other); if (row < 0 || Leaks(n + First[j] - 1 + k, gate, other)) continue;
                    Add(n + First[j] - 1 + k, up > 0 ? foot + (side ? row : 0) : -foot);
                }
            }
            if (own != null) foreach (var (k, ridge) in own.Next) Add(n + First[i] - 1 + k, up > 0 ? y * Carved.N + ridge : -y * Carved.N);
        }

        public (int[] Level, int[] Gate) Flood(int up)
        {
            int all = n + more.Count, low = up > 0 ? 0 : -(ny - 1) * Carved.N; var level = new int[all]; var gate = new int[all]; Array.Fill(level, int.MaxValue); Array.Fill(gate, -1); var stacks = new Stack<int>[ny * Carved.N + 2]; (stacks[0] = new Stack<int>()).EnsureCapacity(1024);
            for (int i = 0; i < n; i++) { int x = i % nx, y = Y(i), z = i / nx % nz; if (x != 0 && y != 0 && z != 0 && x != nx - 1 && y != ny - 1 && z != nz - 1) continue; level[i] = int.MinValue; gate[i] = i; stacks[0].Push(i); }
            for (int at = 0; at < stacks.Length; at++)
            {
                if (stacks[at] == null) continue;
                while (stacks[at].TryPop(out int i))
                {
                    int l = at == 0 ? int.MinValue : at - 1 + low; if (l > level[i]) continue; Look(i, up);
                    for (int k = 0; k < found; k++)
                    {
                        int j = to[k], h = System.Math.Max(l, high[k]); if (h >= level[j]) continue;
                        level[j] = h; gate[j] = high[k] > l ? j : gate[i]; (stacks[h - low + 1] ??= new Stack<int>()).Push(j);
                    }
                }
            }
            return (level, gate);
        }

        public void Basins(HullMap map, int[] rim, int[] rimAt, bool[] inBag)
        {
            int all = n + more.Count; var seen = new bool[all]; var todo = new Stack<int>(); bool Bowl(int node) => node < n ? !tight[node] && carved[node] == null && !inBag[node] && rim[node] > Bed(node) : rim[node] > Bed(node);
            for (int s = 0; s < all; s++)
            {
                if (seen[s] || !Bowl(s)) continue; var b = new Basin { Floor = int.MaxValue }; double sx = 0, sy = 0, sz = 0;
                if (rim[s] != int.MaxValue) { int g = CellOf(rimAt[s]); b.Rim = (g % nx + x0, Y(g) + y0, g / nx % nz + z0); b.Rise = rim[s] / (double)Carved.N - Y(g); }
                seen[s] = true; todo.Push(s);
                while (todo.TryPop(out int i))
                {
                    int cell = CellOf(i), y = Y(cell), dry = rim[i] == int.MaxValue ? Carved.N : System.Math.Min(Carved.N, rim[i] - y * Carved.N); var c = (X: cell % nx + x0, Y: y + y0, Z: cell / nx % nz + z0); double share, mx = .5, my, mz = .5;
                    if (i < n) { b.Cells.Add(c); share = dry / (double)Carved.N; my = share / 2; if (dry < Carved.N) b.Brim[c] = share; map.Keep(c, b); }
                    else
                    {
                        var p = more[i - n].Pool; share = p.Below(dry); var box = new Cuboidf(p.X0 / 16f, p.Base / 16f, p.Z0 / 16f, (p.X1 + 1) / 16f, System.Math.Min(dry, p.Top + 1) / 16f, (p.Z1 + 1) / 16f); b.Parts.Add((c.X, c.Y, c.Z, share, box)); (mx, my, mz) = (box.MidX, box.MidY, box.MidZ);
                        if (!dryIn.TryGetValue(cell, out var rows)) dryIn[cell] = rows = new int[carved[cell].Pools.Length]; rows[i - n - First[cell] + 1] = dry; int open = 0; foreach (var q in carved[cell].Pools) open += q.Bits; if (p.Bits * 2 >= open) map.Keep(c, b);
                    }
                    b.Floor = System.Math.Min(b.Floor, c.Y); sx += (c.X + mx) * share; sy += (c.Y + my) * share; sz += (c.Z + mz) * share;
                    Look(i, 1); foreach (var g in gaps) if (!Bowl(g.To)) b.Leaks.Add((g.At, g.Wide / 256.0));
                    for (int k = 0; k < found; k++) { int j = to[k]; if (!seen[j] && Bowl(j)) { seen[j] = true; todo.Push(j); } }
                }
                if (b.Volume < .002) continue; b.Centre = new Vec3d(sx / b.Volume, sy / b.Volume, sz / b.Volume); map.Basins.Add(b);
            }
        }
    }
}
