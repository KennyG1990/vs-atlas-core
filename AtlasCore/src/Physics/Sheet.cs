using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AtlasCore.Physics
{
    /// <summary>
    /// A piece of cloth: a net of points that hold each other along the threads and across them, and give way slantwise. It hangs, billows, flaps, drapes over things and tears,
    /// and tells what it pulls on whatever holds it. It does not notice itself: cloth against cloth is not worked out.
    /// </summary>
    internal sealed class Sheet
    {
        public const double Thick = .05;
        /// <summary>Cloth takes the air next to it along when it moves. That is heavier than the cloth, and it is what keeps a sail from trembling like a leaf.</summary>
        const double Along = .6;
        const int Parts = 10;            // into so many small steps a step is cut
        /// <summary>How fast a movement within the cloth dies away, a second.</summary>
        const double Rubs = 4;

        /// <summary>So many cells along the threads and across them.</summary>
        public int U { get; private set; }
        public int V { get; private set; }
        public double KgPerArea { get; }
        /// <summary>What a strip one block wide bears, in newtons, and how much longer it is by then.</summary>
        public double Breaks { get; }
        public double Stretch { get; }
        /// <summary>What part of the wind goes straight through.</summary>
        public double Leaks = .05;
        public double Area { get; private set; }

        public V3[] P, Speed;
        /// <summary>False where it has torn. A cell for each square of the net.</summary>
        public bool[] Whole;
        public bool Torn { get; private set; }

        internal struct Tether
        {
            public int Point;
            public V3 Anchor, Vel;
            public double Length, Soft, RopeHalfKg;
            public int BodyGroup;
        }
        internal struct TetherBody
        {
            public V3 Off, Prev, Vel;
            public double InvMass;
            public bool Gravity;
        }

        struct Link { public int A, B, Cell, Other; public double Rest, RestSq, Soft, Wide, Load, InvD, RubA, RubB; }
        Link[] links = System.Array.Empty<Link>(); int count;
        double[] kg, give, extraKg, stepGive, effW; V3[] push, before, still = System.Array.Empty<V3>(); int[] hold; double[] area;
        readonly List<(int Point, V3 At, V3 Moves)> holds = new();
        readonly List<Tether> tethers = new();
        TetherBody[] tetherBodies = System.Array.Empty<TetherBody>();
        /// <summary>What it pulls at each point where it is held, in newtons, in the order they were given.</summary>
        public V3[] Pull = System.Array.Empty<V3>();
        /// <summary>What each tethered shroud rope pulls on its anchor (load/post), in newtons, and scalar rope tension.</summary>
        public V3[] TetherPull = System.Array.Empty<V3>();
        public double[] TetherTension = System.Array.Empty<double>();
        /// <summary>What the wind pushed during the last step, all of it together.</summary>
        public V3 Blown { get; private set; }
        /// <summary>The strongest pull in it as a share of what tears it.</summary>
        public double Strain { get; private set; }
        /// <summary>For how long nothing in it has moved worth speaking of.</summary>
        public double Rest { get; internal set; }

        /// <summary>Sewn together along its two sides, like a sleeve or a bag: the last point of a row is the first one again.</summary>
        public bool Closed { get; private set; }
        int Row => Closed ? U : U + 1;
        public int Points => Row * (V + 1);
        public int At(int u, int v) => v * Row + (Closed && u == U ? 0 : u);
        /// <summary>How much harder the air presses on the inside than on the outside, at each height, in newtons for a block by a block. Only for what is sewn together.</summary>
        public Func<V3, double> Inside;

        public Sheet(double kgPerArea, double breaks, double stretch) { KgPerArea = kgPerArea; Breaks = breaks; Stretch = stretch; }

        /// <summary>Cut to fit between four corners, going round, with so much to spare. For a triangle the last two are the same point.</summary>
        public static Sheet Between(V3 a, V3 b, V3 c, V3 d, double spare, double each, int most, double kgPerArea = .35, double breaks = 20000, double stretch = .08)
        {
            int Cells(double far) => System.Math.Clamp((int)System.Math.Ceiling(far / each - 1e-6), 1, most);
            var s = new Sheet(kgPerArea, breaks, stretch); s.Net(Cells(System.Math.Max((b - a).Length, (c - d).Length)), Cells(System.Math.Max((d - a).Length, (c - b).Length)));
            for (int v = 0; v <= s.V; v++) for (int u = 0; u <= s.U; u++) { double x = (double)u / s.U, y = (double)v / s.V; s.P[s.At(u, v)] = (a * (1 - x) + b * x) * (1 - y) + (d * (1 - x) + c * x) * y; }
            s.Cut(1 + spare); return s;
        }

        /// <summary>A bag, sewn from rings one above the other: how high each is, and how wide along and across. It is cut to this shape, and lies wherever its points are put afterwards.</summary>
        public static Sheet Bag(V3 middle, int around, IReadOnlyList<(double Y, double Long, double Wide)> rings, double kgPerArea = .1, double breaks = 20000, double stretch = .08)
        {
            var s = new Sheet(kgPerArea, breaks, stretch) { Closed = true, Leaks = 0 }; s.Net(around, rings.Count - 1);
            for (int v = 0; v <= s.V; v++) for (int u = 0; u < around; u++) { double a = u * 2 * System.Math.PI / around; s.P[s.At(u, v)] = middle + new V3(rings[v].Long * System.Math.Cos(a), rings[v].Y, rings[v].Wide * System.Math.Sin(a)); }
            s.Cut(1); return s;
        }

        V3 mouth; double full; V3[] due; double led;
        /// <summary>Lays a bag down in a heap to one side of its mouth, so that the mouth can be got at: every ring drawn in, one in folds on the other.</summary>
        public void Heap(V3 at, int seed, V3 aside)
        {
            Stands(at); var rnd = new System.Random(seed); double far = 0; foreach (var p in P) far = System.Math.Max(far, (p - at).Length); double wide = System.Math.Clamp(far * .1, 1, 2.6);
            for (int v = 1; v <= V; v++) for (int u = 0; u < U; u++) { double a = u * 2 * System.Math.PI / U, off = System.Math.Min(1, v / 4.0), r = .4 + wide * (.35 + .65 * System.Math.Abs(System.Math.Sin(v * 1.3 + 1))) * System.Math.Max(0, (v - 3) / System.Math.Max(1.0, System.Math.Abs(v - 3))) * (.85 + .3 * rnd.NextDouble()); P[At(u, v)] = at + aside * ((wide + 1.3) * off) + new V3(r * System.Math.Cos(a), .15 + v * .04 - off * .5 + rnd.NextDouble() * .1, r * System.Math.Sin(a)); }
            System.Array.Clear(Speed); still = System.Array.Empty<V3>(); Rest = 0;
        }
        /// <summary>It stands already, full.</summary>
        public void Stands(V3 at) => (mouth, full, due) = (at, System.Math.Max(1, Room()), (V3[])P.Clone());

        /// <summary>Warm air in it, so much of what goes in, from 0 to 1. It presses from inside, the harder the higher up, and that is what lifts it.</summary>
        public void Fill(double share)
        {
            if (share < .02) { (Inside, led) = (null, 0); return; } led = 45 * share * share * share;
            // At first all of it lies on the little air there is, and that has to be blown in hard enough to lift it. Once it has spread out, a breath is enough.
            double x0 = 1e9, x1 = -1e9, z0 = 1e9, z1 = -1e9; foreach (var p in P) { x0 = System.Math.Min(x0, p.X); x1 = System.Math.Max(x1, p.X); z0 = System.Math.Min(z0, p.Z); z1 = System.Math.Max(z1, p.Z); }
            double most = System.Math.Max(9, 1.6 * Area * KgPerArea * Air.Gravity / System.Math.Max(4, (x1 - x0) * (z1 - z0) * .75)), press = System.Math.Clamp((share - Room() / full) * 1500, -25, most); Inside = p => System.Math.Max(-1, press + 2.8 * System.Math.Max(0, p.Y - mouth.Y) * share);
        }

        /// <summary>How much room there is in it, reckoned from its middle, with lids on both ends.</summary>
        public double Room()
        {
            var o = new V3(); foreach (var p in P) o += p; o *= 1.0 / Points; double six = 0;
            for (int v = 0; v < V; v++) for (int u = 0; u < U; u++) { V3 a = P[At(u, v)] - o, b = P[At(u + 1, v)] - o, c = P[At(u + 1, v + 1)] - o, d = P[At(u, v + 1)] - o; six += a.Dot(c.Cross(b)) + a.Dot(d.Cross(c)); }
            foreach (int v in new[] { 0, V }) { var m = new V3(); for (int u = 0; u < U; u++) m += P[At(u, v)] - o; m *= 1.0 / U; for (int u = 0; u < U; u++) { V3 a = P[At(u, v)] - o, b = P[At(u + 1, v)] - o; six += v == 0 ? m.Dot(a.Cross(b)) : m.Dot(b.Cross(a)); } }
            return six / 6;
        }

        void Net(int u, int v) { (U, V) = (u, v); int n = Points; P = new V3[n]; Speed = new V3[n]; push = new V3[n]; before = new V3[n]; kg = new double[n]; give = new double[n]; extraKg = new double[n]; stepGive = new double[n]; effW = new double[n]; hold = new int[n]; area = new double[U * V]; Whole = new bool[U * V]; System.Array.Fill(Whole, true); }

        /// <summary>The way it lies now is how it was cut, so many times larger.</summary>
        void Cut(double larger)
        {
            links = new Link[U * (V + 1) + V * (U + 1) + 2 * U * V]; count = 0; Area = 0; double firm = Breaks / Stretch;
            void Tie(int a, int b, int cell, int other, double wide, double share)
            {
                double rest = (P[a] - P[b]).Length * larger; if (rest < .01 || wide < .001) return;
                links[count++] = new Link { A = a, B = b, Cell = cell, Other = other, Rest = rest, RestSq = rest * rest, Wide = wide, Soft = rest / (firm * wide * share) };
            }
            for (int v = 0; v < V; v++) for (int u = 0; u < U; u++)
            {
                V3 a = P[At(u, v)], b = P[At(u + 1, v)], c = P[At(u + 1, v + 1)], d = P[At(u, v + 1)]; double s = ((b - a).Cross(c - a).Length + (c - a).Cross(d - a).Length) / 2 * larger * larger; area[v * U + u] = s; Area += s;
                foreach (int p in new[] { At(u, v), At(u + 1, v), At(u + 1, v + 1), At(u, v + 1) }) kg[p] += s * KgPerArea / 4;
            }
            double Tall(int u, int v) => ((P[At(u, v)] - P[At(u, v + 1)]).Length + (P[At(u + 1, v)] - P[At(u + 1, v + 1)]).Length) / 4 * larger;
            double Broad(int u, int v) => ((P[At(u, v)] - P[At(u + 1, v)]).Length + (P[At(u, v + 1)] - P[At(u + 1, v + 1)]).Length) / 4 * larger;
            for (int v = 0; v <= V; v++) for (int u = 0; u < U; u++) Tie(At(u, v), At(u + 1, v), v < V ? v * U + u : -1, v > 0 ? (v - 1) * U + u : -1, (v < V ? Tall(u, v) : 0) + (v > 0 ? Tall(u, v - 1) : 0), 1);
            for (int v = 0; v < V; v++) for (int u = 0; u <= (Closed ? U - 1 : U); u++) { int left = u > 0 ? u - 1 : Closed ? U - 1 : -1; Tie(At(u, v), At(u, v + 1), u < U ? v * U + u : -1, left >= 0 ? v * U + left : -1, (u < U ? Broad(u, v) : 0) + (left >= 0 ? Broad(left, v) : 0), 1); }
            // Slantwise the weave gives: a twentieth as firm.
            for (int v = 0; v < V; v++) for (int u = 0; u < U; u++) { double w = System.Math.Min(Tall(u, v), Broad(u, v)) * 2; Tie(At(u, v), At(u + 1, v + 1), v * U + u, -1, w, .05); Tie(At(u + 1, v), At(u, v + 1), v * U + u, -1, w, .05); }
            for (int i = 0; i < Points; i++) { double air = KgPerArea > 0 ? kg[i] / KgPerArea * Along : 0; give[i] = 1 / System.Math.Max(Closed ? .8 : 1e-6, kg[i] + air); }       // the hem of a bag is a rope: without it a few grams there would be flung about by the kilograms above
        }

        /// <summary>Spread out between these corners, at rest. One with a lot to spare is held up in the middle, so that it comes down over whatever stands between its corners.</summary>
        public void Spread(V3 a, V3 b, V3 c, V3 d, double spare = 0)
        {
            double lift = spare < .1 ? 0 : .7 * System.Math.Sqrt(spare) * System.Math.Min((b - a).Length + (c - d).Length, (d - a).Length + (c - b).Length) / 2;
            for (int v = 0; v <= V; v++) for (int u = 0; u <= U; u++) { double x = (double)u / U, y = (double)v / V; P[At(u, v)] = (a * (1 - x) + b * x) * (1 - y) + (d * (1 - x) + c * x) * y + new V3(0, lift * System.Math.Pow(System.Math.Sin(System.Math.PI * x) * System.Math.Sin(System.Math.PI * y), .5), 0); }
            System.Array.Clear(Speed); System.Array.Clear(push); age = 9; for (int hi = 0; hi < hullGrids.Count; hi++) hullGrids[hi].Age = 9; still = System.Array.Empty<V3>(); Rest = 0;
        }

        /// <summary>Held at these points, which are there when the step begins and move so fast.</summary>
        public void Hold(IReadOnlyList<(int Point, V3 At, V3 Moves)> at)
        {
            bool same = at.Count == holds.Count;
            if (same)
            {
                for (int i = 0; i < at.Count; i++)
                {
                    var a = at[i]; var b = holds[i];
                    if (a.Point != b.Point || (a.At - b.At).Length > 1e-4 || a.Moves.Length > 1e-3) { same = false; break; }
                }
            }
            holds.Clear(); System.Array.Clear(hold); foreach (var h in at) { if (hold[h.Point] != 0) continue; holds.Add(h); hold[h.Point] = holds.Count; }
            if (Pull.Length != holds.Count) Pull = new V3[holds.Count];
            if (!same) { still = System.Array.Empty<V3>(); Rest = 0; }
        }

        /// <summary>Unilateral shroud-rope tethers from cloth corners to moving bodies or fixed anchors. Solved jointly via XPBD inside each substep.</summary>
        internal void SetTethers(IReadOnlyList<Tether> list, IReadOnlyList<TetherBody> bodies)
        {
            tethers.Clear();
            if (list != null) for (int i = 0; i < list.Count; i++) tethers.Add(list[i]);
            if (bodies == null || bodies.Count == 0) tetherBodies = System.Array.Empty<TetherBody>();
            else
            {
                if (tetherBodies.Length != bodies.Count) tetherBodies = new TetherBody[bodies.Count];
                for (int i = 0; i < bodies.Count; i++) tetherBodies[i] = bodies[i];
            }
            if (TetherPull.Length != tethers.Count) TetherPull = new V3[tethers.Count];
            if (TetherTension.Length != tethers.Count) TetherTension = new double[tethers.Count];
        }

        // ------------------------------------------------------------ solid things near it

        /// <summary>The boxes near it, sorted by the block they are in, so that each point only asks its own.</summary>
        readonly List<RopeWall> walls = new(); int[] first, next = System.Array.Empty<int>(), box = System.Array.Empty<int>(); int ox, oy, oz, nx, ny, nz; double age = 9; int entries; bool emptyWalls;

        sealed class HullGrid
        {
            public object Key; public RopeHull Hull;
            public readonly List<RopeWall> Walls = new();
            public int[] First, Next = System.Array.Empty<int>(), Box = System.Array.Empty<int>();
            public int Ox, Oy, Oz, Nx, Ny, Nz, Entries;
            public double Age = 9; public bool EmptyWalls;
            public V3 ReactForce, ReactTorque;
        }
        readonly List<HullGrid> hullGrids = new(); int activeHulls;

        /// <summary>Number of hulls that were checked during the last step, and the equal-and-opposite contact reaction force &amp; torque (about Hull.Middle) exerted by the cloth on each hull.</summary>
        public int HullReactionCount => activeHulls;
        public (object Key, V3 Force, V3 Torque) GetHullReaction(int index)
        {
            var hg = hullGrids[index];
            return (hg.Key, hg.ReactForce, hg.ReactTorque);
        }

        static void IndexWalls(List<RopeWall> wList, int ox, int oy, int oz, int nx, int ny, int nz, ref int[] fArr, ref int[] nArr, ref int[] bArr, out int countOut)
        {
            if (fArr == null || fArr.Length < nx * ny * nz) fArr = new int[nx * ny * nz];
            System.Array.Fill(fArr, -1, 0, nx * ny * nz);
            countOut = 0;
            for (int i = 0; i < wList.Count; i++)
            {
                var w = wList[i];
                int C(double v, int o, int n) => System.Math.Clamp((int)System.Math.Floor(v) - o, 0, n - 1);
                for (int x = C(w.Min.X - Thick, ox, nx); x <= C(w.Max.X + Thick, ox, nx); x++)
                    for (int y = C(w.Min.Y - Thick, oy, ny); y <= C(w.Max.Y + Thick, oy, ny); y++)
                        for (int z = C(w.Min.Z - Thick, oz, nz); z <= C(w.Max.Z + Thick, oz, nz); z++)
                        {
                            if (countOut == nArr.Length) { System.Array.Resize(ref nArr, System.Math.Max(64, countOut * 2)); System.Array.Resize(ref bArr, nArr.Length); }
                            int c = (y * nz + z) * nx + x; bArr[countOut] = i; nArr[countOut] = fArr[c]; fArr[c] = countOut++;
                        }
            }
        }

        void Look(Action<V3, V3, List<RopeWall>> solids, double dt)
        {
            if (solids == null) { nx = 0; emptyWalls = false; return; }
            V3 lo = P[0], hi = P[0]; foreach (var p in P) { lo = new V3(System.Math.Min(lo.X, p.X), System.Math.Min(lo.Y, p.Y), System.Math.Min(lo.Z, p.Z)); hi = new V3(System.Math.Max(hi.X, p.X), System.Math.Max(hi.Y, p.Y), System.Math.Max(hi.Z, p.Z)); }
            if ((age += dt) < .5 && nx > 0 && lo.X >= ox + .3 && lo.Y >= oy + .3 && lo.Z >= oz + .3 && hi.X <= ox + nx - .3 && hi.Y <= oy + ny - .3 && hi.Z <= oz + nz - .3) return;
            age = 0; (ox, oy, oz) = ((int)System.Math.Floor(lo.X - 1), (int)System.Math.Floor(lo.Y - 1), (int)System.Math.Floor(lo.Z - 1)); (nx, ny, nz) = ((int)System.Math.Floor(hi.X + 1) - ox + 1, (int)System.Math.Floor(hi.Y + 1) - oy + 1, (int)System.Math.Floor(hi.Z + 1) - oz + 1);
            if ((long)nx * ny * nz > 60000) { nx = 0; emptyWalls = false; return; }
            walls.Clear(); solids(new V3(ox, oy, oz), new V3(ox + nx - .01, oy + ny - .01, oz + nz - .01), walls);
            if (walls.Count == 0) { emptyWalls = true; return; }
            emptyWalls = false;
            IndexWalls(walls, ox, oy, oz, nx, ny, nz, ref first, ref next, ref box, out entries);
        }

        static V3 Rod(V3 v, V3 k, double c, double s) => v * c + k.Cross(v) * s + k * (k.Dot(v) * (1.0 - c));

        /// <summary>Exact orthonormal Rodrigues rotation of a basis by angular velocity <paramref name="w"/> over <paramref name="dt"/>.</summary>
        internal static void RotateBasis(V3 w, double dt, V3 x, V3 y, V3 z, out V3 rx, out V3 ry, out V3 rz)
        {
            double wSq = w.Dot(w);
            if (dt == 0 || wSq <= 1e-18) { rx = x; ry = y; rz = z; return; }
            double wLen = System.Math.Sqrt(wSq);
            double a = wLen * dt;
            if (System.Math.Abs(a) <= 1e-12) { rx = x; ry = y; rz = z; return; }
            var k = w * (1.0 / wLen);
            double c = System.Math.Cos(a), s = System.Math.Sin(a);
            rx = Rod(x, k, c, s); ry = Rod(y, k, c, s); rz = Rod(z, k, c, s);
        }

        /// <summary>Advances a collected hull's position and orthonormal basis in-place over <paramref name="dt"/> without allocating.</summary>
        internal static void AdvanceHull(RopeHull h, double dt)
        {
            if (h?.On == null || dt == 0) return;
            h.Middle += h.On.V * dt;
            RotateBasis(h.On.W, dt, h.X, h.Y, h.Z, out h.X, out h.Y, out h.Z);
        }

        static V3 ToHullLocal(RopeHull h, V3 wp, double t)
        {
            var rel = wp - h.Middle - h.On.V * t;
            RotateBasis(h.On.W, t, h.X, h.Y, h.Z, out var hx, out var hy, out var hz);
            return new V3(rel.Dot(hx), rel.Dot(hy), rel.Dot(hz));
        }

        static V3 ToHullWorld(RopeHull h, V3 lp, double t)
        {
            RotateBasis(h.On.W, t, h.X, h.Y, h.Z, out var hx, out var hy, out var hz);
            return h.Middle + h.On.V * t + hx * lp.X + hy * lp.Y + hz * lp.Z;
        }

        void LookHulls(IReadOnlyList<RopeHull> hulls, double dt)
        {
            activeHulls = 0;
            if (hulls == null || hulls.Count == 0) return;
            for (int hiIdx = 0; hiIdx < hulls.Count; hiIdx++)
            {
                var hull = hulls[hiIdx];
                if (hull?.Solids == null) continue;
                int found = -1;
                for (int j = activeHulls; j < hullGrids.Count; j++) if (Equals(hullGrids[j].Key, hull.Key)) { found = j; break; }
                HullGrid hg;
                if (found >= 0) { hg = hullGrids[found]; hullGrids[found] = hullGrids[activeHulls]; hullGrids[activeHulls] = hg; }
                else { hg = new HullGrid { Key = hull.Key }; hullGrids.Insert(activeHulls, hg); }
                hg.Hull = hull;
                activeHulls++;

                V3 lo = ToHullLocal(hull, P[0], 0), hi = lo;
                for (int pi = 1; pi < P.Length; pi++)
                {
                    var lp = ToHullLocal(hull, P[pi], 0);
                    lo = new V3(System.Math.Min(lo.X, lp.X), System.Math.Min(lo.Y, lp.Y), System.Math.Min(lo.Z, lp.Z));
                    hi = new V3(System.Math.Max(hi.X, lp.X), System.Math.Max(hi.Y, lp.Y), System.Math.Max(hi.Z, lp.Z));
                }
                if ((hg.Age += dt) < .35 && hg.Nx > 0 && lo.X >= hg.Ox + .3 && lo.Y >= hg.Oy + .3 && lo.Z >= hg.Oz + .3 && hi.X <= hg.Ox + hg.Nx - .3 && hi.Y <= hg.Oy + hg.Ny - .3 && hi.Z <= hg.Oz + hg.Nz - .3) continue;
                hg.Age = 0;
                (hg.Ox, hg.Oy, hg.Oz) = ((int)System.Math.Floor(lo.X - 1), (int)System.Math.Floor(lo.Y - 1), (int)System.Math.Floor(lo.Z - 1));
                (hg.Nx, hg.Ny, hg.Nz) = ((int)System.Math.Floor(hi.X + 1) - hg.Ox + 1, (int)System.Math.Floor(hi.Y + 1) - hg.Oy + 1, (int)System.Math.Floor(hi.Z + 1) - hg.Oz + 1);
                if ((long)hg.Nx * hg.Ny * hg.Nz > 60000) { hg.Nx = 0; hg.EmptyWalls = false; continue; }
                hg.Walls.Clear();
                hull.Solids(new V3(hg.Ox, hg.Oy, hg.Oz), new V3(hg.Ox + hg.Nx - .01, hg.Oy + hg.Ny - .01, hg.Oz + hg.Nz - .01), hg.Walls);
                if (hg.Walls.Count == 0) { hg.EmptyWalls = true; continue; }
                hg.EmptyWalls = false;
                IndexWalls(hg.Walls, hg.Ox, hg.Oy, hg.Oz, hg.Nx, hg.Ny, hg.Nz, ref hg.First, ref hg.Next, ref hg.Box, out hg.Entries);
            }
            if (hullGrids.Count > activeHulls + 4) hullGrids.RemoveRange(activeHulls + 4, hullGrids.Count - (activeHulls + 4));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        bool PushOut(ref V3 p, ref V3 prev, List<RopeWall> wList, int[] fArr, int[] nArr, int[] bArr, int x0, int y0, int z0, int sx, int sy, int sz, bool noBottom = false)
        {
            int x = (int)System.Math.Floor(p.X) - x0, y = (int)System.Math.Floor(p.Y) - y0, z = (int)System.Math.Floor(p.Z) - z0;
            if (x < 0 || y < 0 || z < 0 || x >= sx || y >= sy || z >= sz) return false;
            bool hit = false;
            for (int e = fArr[(y * sz + z) * sx + x]; e >= 0; e = nArr[e])
            {
                var w = wList[bArr[e]];
                if (p.X <= w.Min.X - Thick || p.X >= w.Max.X + Thick || p.Y <= w.Min.Y - Thick || p.Y >= w.Max.Y + Thick || p.Z <= w.Min.Z - Thick || p.Z >= w.Max.Z + Thick) continue;
                double least = double.MaxValue; int side = -1;
                for (int s = 0; s < 6; s++) { if ((w.Shut >> s & 1) != 0 || (noBottom && s == 2)) continue; int a = s >> 1; double deep = (s & 1) == 0 ? p[a] - w.Min[a] + Thick : w.Max[a] + Thick - p[a]; if (deep < least) (least, side) = (deep, s); }
                if (led > .02 && least > .25) continue;          // caught under a deck or a rail while it rises: the crew pulls it free
                if (side < 0) { least = w.Max.Y + Thick - p.Y; side = 3; }
                // Deep inside something it is led out bit by bit, and not thrown.
                int axis = side >> 1; bool deepIn = least > Thick * 2; if (deepIn) least = .02; p[axis] += (side & 1) == 0 ? -least : least; if (deepIn) prev[axis] += (side & 1) == 0 ? -least : least;
                V3 slid = p - prev; slid[axis] = 0; double far = slid.Length, stays = .5 * least; p = far <= stays ? p - slid : p - slid * (stays / far); hit = true;
            }
            return hit;
        }

        /// <summary>Out of whatever it has got into, by the nearest side that is open. What presses on it also holds it back.</summary>
        void Rests(int i)
        {
            if (nx == 0 || emptyWalls) return;
            var p = P[i]; var prev = before[i];
            for (int again = 0; again < 2; again++)
            {
                bool hit = PushOut(ref p, ref prev, walls, first, next, box, ox, oy, oz, nx, ny, nz);
                P[i] = p; before[i] = prev;
                if (!hit) return;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void RestsOnHulls(double stepH, double invHH, int part, int n, double[] wArr, bool hasWorldWalls)
        {
            double tNow = stepH * (part + 1), tPrev = stepH * part;
            for (int hiIdx = 0; hiIdx < activeHulls; hiIdx++)
            {
                var hg = hullGrids[hiIdx];
                if (hg.Nx == 0 || hg.EmptyWalls) continue;
                var h = hg.Hull;
                bool noBottom = hasWorldWalls && h.Grounded;
                V3 midNow = h.Middle + h.On.V * tNow, midPrev = h.Middle + h.On.V * tPrev;
                RotateBasis(h.On.W, tNow, h.X, h.Y, h.Z, out var hxN, out var hyN, out var hzN);
                RotateBasis(h.On.W, tPrev, h.X, h.Y, h.Z, out var hxP, out var hyP, out var hzP);
                int ox = hg.Ox, oy = hg.Oy, oz = hg.Oz, nx = hg.Nx, ny = hg.Ny, nz = hg.Nz;
                var fArr = hg.First; var nArr = hg.Next; var bArr = hg.Box; var wList = hg.Walls;
                for (int i = 0; i < n; i++)
                {
                    if (hold[i] != 0) continue;
                    var pOld = P[i];
                    var r0 = pOld - midNow;
                    var lp = new V3(r0.Dot(hxN), r0.Dot(hyN), r0.Dot(hzN));
                    int gx = (int)System.Math.Floor(lp.X) - ox, gy = (int)System.Math.Floor(lp.Y) - oy, gz = (int)System.Math.Floor(lp.Z) - oz;
                    if (gx < 0 || gy < 0 || gz < 0 || gx >= nx || gy >= ny || gz >= nz || fArr[(gy * nz + gz) * nx + gx] < 0) continue;
                    var bOld = before[i];
                    var rP = bOld - midPrev;
                    var lpPrev = new V3(rP.Dot(hxP), rP.Dot(hyP), rP.Dot(hzP));
                    bool any = false;
                    for (int again = 0; again < 2; again++)
                    {
                        if (!PushOut(ref lp, ref lpPrev, wList, fArr, nArr, bArr, ox, oy, oz, nx, ny, nz, noBottom)) break;
                        any = true;
                    }
                    if (any)
                    {
                        var pNew = midNow + hxN * lp.X + hyN * lp.Y + hzN * lp.Z;
                        var bNew = midPrev + hxP * lpPrev.X + hyP * lpPrev.Y + hzP * lpPrev.Z;
                        P[i] = pNew;
                        before[i] = bNew;
                        // Newton's 3rd law: equal-and-opposite contact force & torque exerted by cloth on hull.
                        // Using effective solver mass (1 / wArr[i]) cancels both gravity and pinned-corner link tensions exactly.
                        double wi = wArr[i];
                        if (wi > 0)
                        {
                            var fOnHull = ((pOld - bOld) - (pNew - bNew)) * (invHH / wi);
                            hg.ReactForce += fOnHull;
                            hg.ReactTorque += (pNew - midNow).Cross(fOnHull);
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------ a step

        /// <summary>One step of the physics in this wind (blocks a second) and air (kg a block).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Step(double dt, V3 wind, double density = 1.225, Action<V3, V3, List<RopeWall>> solids = null, IReadOnlyList<RopeHull> hulls = null)
        {
            if (solids != null) Look(solids, dt); else { nx = 0; emptyWalls = false; }
            if (hulls != null && hulls.Count > 0) LookHulls(hulls, dt); else activeHulls = 0;
            for (int hiIdx = 0; hiIdx < activeHulls; hiIdx++) { hullGrids[hiIdx].ReactForce = default; hullGrids[hiIdx].ReactTorque = default; }
            double h = dt / Parts, hh = h * h, invH = 1.0 / h, invHH = 1.0 / hh; int n = Points; System.Array.Clear(Pull); Blown = default;
            bool hasTethers = tethers.Count > 0, torn = Torn, hasLed = led > 0, hasInside = Inside != null;
            bool checkWalls = nx > 0 && !emptyWalls && led < 1.2;
            bool checkHulls = activeHulls > 0 && led < 1.2;
            int blowStride = hasTethers || hasInside || Closed ? 2 : Parts;
            if (hasTethers)
            {
                System.Array.Clear(TetherPull); System.Array.Clear(TetherTension);
                System.Array.Clear(extraKg);
                for (int m = 0; m < tethers.Count; m++) extraKg[tethers[m].Point] += tethers[m].RopeHalfKg;
                for (int i = 0; i < n; i++) stepGive[i] = extraKg[i] > 0 ? 1 / (1 / give[i] + extraKg[i]) : give[i];
            }
            var wArr = hasTethers ? stepGive : give;
            var pArr = P; var sArr = Speed; var bArr = before; var hArr = hold; var lArr = links; var eW = effW;
            for (int i = 0; i < n; i++) eW[i] = hArr[i] != 0 ? 0 : wArr[i];
            double rubs = System.Math.Min(.5, Rubs * h * 2.0);
            for (int k = 0; k < count; k++)
            {
                ref var l = ref lArr[k];
                l.Load = 0;
                if (torn && !Holds(l)) { l.RubA = 0; l.RubB = 0; l.InvD = 0; continue; }
                double wa = eW[l.A], wb = eW[l.B], wsum = wa + wb;
                if (wsum > 0)
                {
                    double q = rubs / wsum; l.RubA = q * wa; l.RubB = q * wb;
                    l.InvD = 1.0 / (wsum + l.Soft * invHH);
                }
                else { l.RubA = 0; l.RubB = 0; l.InvD = 0; }
            }
            int blownCount = 0;
            for (int part = 0; part < Parts; part++)
            {
                if (part % blowStride == 0) { Blow(wind, density); blownCount++; }
                for (int i = 0; i < n; i++)
                {
                    bArr[i] = pArr[i];
                    double mass = hasTethers ? kg[i] + extraKg[i] : kg[i];
                    if (hArr[i] != 0) { var o = holds[hArr[i] - 1]; pArr[i] = o.At + o.Moves * (h * (part + 1)); Pull[hArr[i] - 1] += push[i] + new V3(0, -Air.Gravity * mass, 0); continue; }
                    sArr[i] += (push[i] + new V3(0, -Air.Gravity * mass, 0)) * (wArr[i] * h); if (hasLed) sArr[i] += ((due[i] - pArr[i]) * led - sArr[i] * (led * .5)) * h;      // people with ropes in their hands lead it to where it is to stand
                    pArr[i] += sArr[i] * h;
                }
                if (hasTethers)
                {
                    for (int g = 0; g < tetherBodies.Length; g++)
                    {
                        ref var b = ref tetherBodies[g];
                        b.Prev = b.Off;
                        if (b.Gravity && b.InvMass > 0) b.Vel = new V3(b.Vel.X, b.Vel.Y - Air.Gravity * h, b.Vel.Z);
                        b.Off += b.Vel * h;
                    }
                }
                for (int k = 0; k < count; k++)
                {
                    ref var l = ref lArr[k];
                    double invD = l.InvD; if (invD == 0) continue;
                    var d = pArr[l.B] - pArr[l.A]; double farSq = d.Dot(d); if (farSq <= l.RestSq) continue;      // cloth pulls, it does not push
                    double far = System.Math.Sqrt(farSq);
                    double q = (far - l.Rest) * invD;
                    d *= q / far;
                    double wa = eW[l.A], wb = eW[l.B];
                    if (wa > 0) pArr[l.A] += d * wa; else Pull[hArr[l.A] - 1] += d * invHH;
                    if (wb > 0) pArr[l.B] -= d * wb; else Pull[hArr[l.B] - 1] -= d * invHH;
                    l.Load += q * invHH;
                }
                if (hasTethers)
                {
                    for (int m = 0; m < tethers.Count; m++)
                    {
                        var t = tethers[m]; if (hArr[t.Point] != 0) continue;
                        V3 anchor = t.BodyGroup >= 0 ? t.Anchor + tetherBodies[t.BodyGroup].Off : t.Anchor + t.Vel * (h * (part + 1));
                        var d = pArr[t.Point] - anchor; double far = d.Length, over = far - t.Length; if (over <= 0 || far < 1e-9) continue;
                        double wc = wArr[t.Point], wb = t.BodyGroup >= 0 ? tetherBodies[t.BodyGroup].InvMass : 0;
                        double q = over / (wc + wb + t.Soft * invHH);
                        var dir = d * (1 / far);
                        pArr[t.Point] -= dir * (q * wc);
                        if (t.BodyGroup >= 0 && wb > 0) tetherBodies[t.BodyGroup].Off += dir * (q * wb);
                        double f = q * invHH;
                        TetherPull[m] += dir * f;
                        TetherTension[m] += f;
                    }
                }
                if (checkWalls) for (int i = 0; i < n; i++) if (hArr[i] == 0) Rests(i);
                if (checkHulls) RestsOnHulls(h, invHH, part, n, wArr, checkWalls);
                for (int i = 0; i < n; i++) if (hArr[i] == 0) sArr[i] = (pArr[i] - bArr[i]) * invH; else sArr[i] = holds[hArr[i] - 1].Moves;
                if (hasTethers)
                {
                    for (int g = 0; g < tetherBodies.Length; g++)
                    {
                        ref var b = ref tetherBodies[g];
                        b.Vel = (b.Off - b.Prev) * invH;
                    }
                }
                // The threads rub on each other: what moves together keeps moving, what works against its neighbour gets tired.
                // Applied every other substep with 2x dt (Rubs * 2h <= 0.02 << 0.5) for identical decay at half the loop cost.
                if ((part & 1) == 1)
                {
                    for (int k = 0; k < count; k++)
                    {
                        ref var l = ref lArr[k];
                        double qa = l.RubA, qb = l.RubB; if (qa + qb == 0) continue;
                        var dv = sArr[l.B] - sArr[l.A]; sArr[l.A] += dv * qa; sArr[l.B] -= dv * qb;
                    }
                }
            }
            const double invParts = 1.0 / Parts;
            for (int i = 0; i < Pull.Length; i++) Pull[i] *= invParts;
            for (int hiIdx = 0; hiIdx < activeHulls; hiIdx++) { hullGrids[hiIdx].ReactForce *= invParts; hullGrids[hiIdx].ReactTorque *= invParts; }
            if (hasTethers) for (int m = 0; m < tethers.Count; m++) { TetherPull[m] *= invParts; TetherTension[m] *= invParts; }
            Blown *= 1.0 / System.Math.Max(1, blownCount); Wear(dt);
            double fast = 0; for (int i = 0; i < n; i++) fast = System.Math.Max(fast, sArr[i].Dot(sArr[i]));
            // At rest is what has not got anywhere for a while. Single-tick contact micro-tremors (< 0.20 b/s, < 0.04 b drift) do not wipe out Rest.
            bool moved = fast > .04 || still.Length != n;
            for (int i = 0; i < n && !moved; i++) { var d = pArr[i] - still[i]; if (d.Dot(d) > .0016) moved = true; }
            if (moved) { if (still.Length != n) still = new V3[n]; System.Array.Copy(pArr, still, n); Rest = 0; } else Rest += dt;
        }

        bool Holds(in Link l) => l.Cell >= 0 && Whole[l.Cell] || l.Other >= 0 && Whole[l.Other];

        /// <summary>
        /// The air that meets each half of a cell pushes square to it. How hard goes by the angle: a flat board edge-on feels nothing, at small angles it feels three times what it would by its width alone, and broadside on 1.2 times the pressure of the wind.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Blow(V3 wind, double density)
        {
            System.Array.Clear(push);
            // For a canopy held by 3+ shroud lines (e.g. a parachute), air entering the mouth stagnates inside the bell
            // and pushes the skirt walls radially outward against the inward pull of the shrouds (strictly perpendicular to the inflow axis, adding zero fake vertical lift).
            double pRam = 0; V3 ramAxis = default, ramOrigin = default;
            if (tethers.Count >= 3)
            {
                V3 cMid = default, vMid = default, aMid = default, rimMid = default;
                int np = Points;
                for (int i = 0; i < np; i++) { cMid += P[i]; vMid += Speed[i]; }
                cMid *= 1.0 / np; vMid *= 1.0 / np;
                for (int m = 0; m < tethers.Count; m++)
                {
                    var t = tethers[m];
                    aMid += t.BodyGroup >= 0 ? t.Anchor + tetherBodies[t.BodyGroup].Off : t.Anchor;
                    rimMid += P[t.Point];
                }
                aMid *= 1.0 / tethers.Count; rimMid *= 1.0 / tethers.Count;
                var axis = cMid - aMid; double axLen = axis.Length;
                if (axLen > .3)
                {
                    ramAxis = axis * (1.0 / axLen);
                    // Place cavity origin inside the bell mouth (near the rim centroid, slightly below) so outward normals of steep/tucked skirt panels never flip inward.
                    ramOrigin = rimMid * .8 + aMid * .2;
                    double vIn = (wind - vMid).Dot(ramAxis);
                    if (vIn > .3)
                    {
                        int wholeCells = 0; for (int ci = 0; ci < Whole.Length; ci++) if (Whole[ci]) wholeCells++;
                        pRam = 1.0 * .5 * density * vIn * vIn * (1 - Leaks) * (wholeCells / (double)Whole.Length);
                    }
                }
            }
            double qDrag = .25 * density * (1 - Leaks);
            const double third = 1.0 / 3.0;
            bool torn = Torn, hasInside = Inside != null, hasRam = pRam > 0;
            int stride = Closed ? U : U + 1;
            for (int v = 0; v < V; v++)
            {
                int row = v * stride, nextRow = row + stride, cellRow = v * U;
                for (int u = 0; u < U; u++)
                {
                    if (torn && !Whole[cellRow + u]) continue;
                    int a = row + u, b = Closed && u + 1 == U ? row : a + 1, d = nextRow + u, c = Closed && u + 1 == U ? nextRow : d + 1;
                    Half(a, b, c); Half(a, c, d);
                }
            }
            void Half(int a, int b, int c)
            {
                var n = (P[b] - P[a]).Cross(P[c] - P[a]); double twice = n.Length; if (twice < 1e-9) return; n *= 1 / twice;
                var air = wind - (Speed[a] + Speed[b] + Speed[c]) * third; double fast = air.Length; if (fast < 1e-6) return;
                double s = air.Dot(n) / fast, steep = System.Math.Abs(s); var f = n * (qDrag * fast * fast * s / (third + .5 * steep) * twice); Blown += f;
                if (hasInside) f -= n * (Inside((P[a] + P[b] + P[c]) * third) * twice * .5);
                if (hasRam)
                {
                    var triMid = (P[a] + P[b] + P[c]) * third;
                    var nOut = n.Dot(triMid - ramOrigin) >= 0 ? n : n * -1;
                    var nRad = nOut - ramAxis * nOut.Dot(ramAxis);
                    var ramF = nRad * (pRam * twice * .5);
                    f += ramF; Blown += ramF;
                }
                f *= third;
                push[a] += f; push[b] += f; push[c] += f;
            }
        }

        double[] worn = System.Array.Empty<double>();
        bool IsReinforced(int pt)
        {
            if (hold[pt] != 0) return true;
            for (int m = 0; m < tethers.Count; m++) if (tethers[m].Point == pt) return true;
            return false;
        }
        /// <summary>Pulled for a moment harder than it bears, it goes there. Where it is held or tethered there is a hem, and the hem is three times as strong.</summary>
        void Wear(double dt)
        {
            if (worn.Length != count) worn = new double[count]; double most = 0, k = System.Math.Min(1, dt * 7); int worst = -1;
            bool torn = Torn, hasTethers = tethers.Count > 0;
            const double invParts = 1.0 / Parts;
            for (int i = 0; i < count; i++)
            {
                ref var l = ref links[i]; l.Load *= invParts; if (torn && !Holds(l)) { worn[i] = 0; continue; }
                worn[i] += (l.Load - worn[i]) * k;
                bool hem = hold[l.A] != 0 || hold[l.B] != 0 || (hasTethers && (IsReinforced(l.A) || IsReinforced(l.B)));
                double share = worn[i] / (Breaks * l.Wide * (hem ? 3 : 1)); if (share > most) (most, worst) = (share, i);
            }
            Strain = most; if (most < 1) return;
            var w = links[worst]; foreach (int c in new[] { w.Cell, w.Other }) if (c >= 0) Whole[c] = false; Torn = true;
        }

        public void Tear(int cell) { Whole[cell] = false; Torn = true; }
    }
}
