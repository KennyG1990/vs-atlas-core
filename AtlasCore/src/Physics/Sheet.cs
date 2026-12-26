using System;
using System.Collections.Generic;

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

        struct Link { public int A, B, Cell, Other; public double Rest, Soft, Wide, Load; }
        Link[] links = System.Array.Empty<Link>(); int count;
        double[] kg, give; V3[] push, before; int[] hold; double[] area;
        readonly List<(int Point, V3 At, V3 Moves)> holds = new();
        /// <summary>What it pulls at each point where it is held, in newtons, in the order they were given.</summary>
        public V3[] Pull = System.Array.Empty<V3>();
        /// <summary>What the wind pushed during the last step, all of it together.</summary>
        public V3 Blown { get; private set; }
        /// <summary>The strongest pull in it as a share of what tears it.</summary>
        public double Strain { get; private set; }
        /// <summary>For how long nothing in it has moved worth speaking of.</summary>
        public double Rest { get; private set; }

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
            System.Array.Clear(Speed); Rest = 0;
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

        void Net(int u, int v) { (U, V) = (u, v); int n = Points; P = new V3[n]; Speed = new V3[n]; push = new V3[n]; before = new V3[n]; kg = new double[n]; give = new double[n]; hold = new int[n]; area = new double[U * V]; Whole = new bool[U * V]; System.Array.Fill(Whole, true); }

        /// <summary>The way it lies now is how it was cut, so many times larger.</summary>
        void Cut(double larger)
        {
            links = new Link[U * (V + 1) + V * (U + 1) + 2 * U * V]; count = 0; Area = 0; double firm = Breaks / Stretch;
            void Tie(int a, int b, int cell, int other, double wide, double share)
            {
                double rest = (P[a] - P[b]).Length * larger; if (rest < .01 || wide < .001) return;
                links[count++] = new Link { A = a, B = b, Cell = cell, Other = other, Rest = rest, Wide = wide, Soft = rest / (firm * wide * share) };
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
            System.Array.Clear(Speed); System.Array.Clear(push); age = 9; Rest = 0;
        }

        /// <summary>Held at these points, which are there when the step begins and move so fast.</summary>
        public void Hold(IReadOnlyList<(int Point, V3 At, V3 Moves)> at)
        {
            holds.Clear(); System.Array.Clear(hold); foreach (var h in at) { if (hold[h.Point] != 0) continue; holds.Add(h); hold[h.Point] = holds.Count; }
            if (Pull.Length != holds.Count) Pull = new V3[holds.Count]; Rest = 0;
        }

        // ------------------------------------------------------------ solid things near it

        /// <summary>The boxes near it, sorted by the block they are in, so that each point only asks its own.</summary>
        readonly List<RopeWall> walls = new(); int[] first, next = System.Array.Empty<int>(), box = System.Array.Empty<int>(); int ox, oy, oz, nx, ny, nz; double age = 9; int entries;

        void Look(Action<V3, V3, List<RopeWall>> solids, double dt)
        {
            if (solids == null) { nx = 0; return; }
            V3 lo = P[0], hi = P[0]; foreach (var p in P) { lo = new V3(System.Math.Min(lo.X, p.X), System.Math.Min(lo.Y, p.Y), System.Math.Min(lo.Z, p.Z)); hi = new V3(System.Math.Max(hi.X, p.X), System.Math.Max(hi.Y, p.Y), System.Math.Max(hi.Z, p.Z)); }
            if ((age += dt) < .5 && nx > 0 && lo.X >= ox + .3 && lo.Y >= oy + .3 && lo.Z >= oz + .3 && hi.X <= ox + nx - .3 && hi.Y <= oy + ny - .3 && hi.Z <= oz + nz - .3) return;
            age = 0; (ox, oy, oz) = ((int)System.Math.Floor(lo.X - 1), (int)System.Math.Floor(lo.Y - 1), (int)System.Math.Floor(lo.Z - 1)); (nx, ny, nz) = ((int)System.Math.Floor(hi.X + 1) - ox + 1, (int)System.Math.Floor(hi.Y + 1) - oy + 1, (int)System.Math.Floor(hi.Z + 1) - oz + 1);
            if ((long)nx * ny * nz > 60000) { nx = 0; return; }
            walls.Clear(); solids(new V3(ox, oy, oz), new V3(ox + nx - .01, oy + ny - .01, oz + nz - .01), walls);
            if (first == null || first.Length < nx * ny * nz) first = new int[nx * ny * nz]; System.Array.Fill(first, -1, 0, nx * ny * nz); entries = 0;
            for (int i = 0; i < walls.Count; i++)
            {
                var w = walls[i]; int C(double v, int o, int n) => System.Math.Clamp((int)System.Math.Floor(v) - o, 0, n - 1);
                for (int x = C(w.Min.X - Thick, ox, nx); x <= C(w.Max.X + Thick, ox, nx); x++) for (int y = C(w.Min.Y - Thick, oy, ny); y <= C(w.Max.Y + Thick, oy, ny); y++) for (int z = C(w.Min.Z - Thick, oz, nz); z <= C(w.Max.Z + Thick, oz, nz); z++)
                {
                    if (entries == next.Length) { System.Array.Resize(ref next, System.Math.Max(64, entries * 2)); System.Array.Resize(ref box, next.Length); }
                    int c = (y * nz + z) * nx + x; box[entries] = i; next[entries] = first[c]; first[c] = entries++;
                }
            }
        }

        /// <summary>Out of whatever it has got into, by the nearest side that is open. What presses on it also holds it back.</summary>
        void Rests(int i)
        {
            for (int again = 0; again < 2; again++)
            {
                var p = P[i]; int x = (int)System.Math.Floor(p.X) - ox, y = (int)System.Math.Floor(p.Y) - oy, z = (int)System.Math.Floor(p.Z) - oz; if (x < 0 || y < 0 || z < 0 || x >= nx || y >= ny || z >= nz) return;
                bool hit = false;
                for (int e = first[(y * nz + z) * nx + x]; e >= 0; e = next[e])
                {
                    var w = walls[box[e]]; if (p.X <= w.Min.X - Thick || p.X >= w.Max.X + Thick || p.Y <= w.Min.Y - Thick || p.Y >= w.Max.Y + Thick || p.Z <= w.Min.Z - Thick || p.Z >= w.Max.Z + Thick) continue;
                    double least = double.MaxValue; int side = -1;
                    for (int s = 0; s < 6; s++) { if ((w.Shut >> s & 1) != 0) continue; int a = s >> 1; double deep = (s & 1) == 0 ? p[a] - w.Min[a] + Thick : w.Max[a] + Thick - p[a]; if (deep < least) (least, side) = (deep, s); }
                    if (led > .02 && least > .25) continue;          // caught under a deck or a rail while it rises: the crew pulls it free
                    if (side < 0) { least = w.Max.Y + Thick - p.Y; side = 3; }
                    // Deep inside something it is led out bit by bit, and not thrown.
                    int axis = side >> 1; bool deepIn = least > Thick * 2; if (deepIn) least = .02; p[axis] += (side & 1) == 0 ? -least : least; if (deepIn) before[i][axis] += (side & 1) == 0 ? -least : least;
                    V3 slid = p - before[i]; slid[axis] = 0; double far = slid.Length, stays = .5 * least; p = far <= stays ? p - slid : p - slid * (stays / far); hit = true;
                }
                P[i] = p; if (!hit) return;
            }
        }

        // ------------------------------------------------------------ a step

        /// <summary>One step of the physics in this wind (blocks a second) and air (kg a block).</summary>
        public void Step(double dt, V3 wind, double density = 1.225, Action<V3, V3, List<RopeWall>> solids = null)
        {
            Look(solids, dt); double h = dt / Parts, hh = h * h; int n = Points; System.Array.Clear(Pull); Blown = default;
            for (int k = 0; k < count; k++) links[k].Load = 0;
            for (int part = 0; part < Parts; part++)
            {
                if (part % 2 == 0) Blow(wind, density);
                for (int i = 0; i < n; i++)
                {
                    before[i] = P[i];
                    if (hold[i] != 0) { var o = holds[hold[i] - 1]; P[i] = o.At + o.Moves * (h * (part + 1)); Pull[hold[i] - 1] += push[i] + new V3(0, -Air.Gravity * kg[i], 0); continue; }
                    Speed[i] += (push[i] + new V3(0, -Air.Gravity * kg[i], 0)) * (give[i] * h); if (led > 0) Speed[i] += ((due[i] - P[i]) * led - Speed[i] * (led * .5)) * h;      // people with ropes in their hands lead it to where it is to stand
                    P[i] += Speed[i] * h;
                }
                for (int k = 0; k < count; k++)
                {
                    ref var l = ref links[k]; if (!Holds(l)) continue;
                    double wa = hold[l.A] != 0 ? 0 : give[l.A], wb = hold[l.B] != 0 ? 0 : give[l.B]; if (wa + wb == 0) continue;
                    var d = P[l.B] - P[l.A]; double far = d.Length, over = far - l.Rest; if (over <= 0) continue;      // cloth pulls, it does not push
                    double q = over / (wa + wb + l.Soft / hh); d *= q / far; if (wa > 0) P[l.A] += d * wa; if (wb > 0) P[l.B] -= d * wb;
                    double f = q / hh; l.Load += f; if (wa == 0) Pull[hold[l.A] - 1] += d * (1 / hh); if (wb == 0) Pull[hold[l.B] - 1] -= d * (1 / hh);
                }
                if (nx > 0 && led < 1.2) for (int i = 0; i < n; i++)      /* a third full it hangs free of the deck, and a fold still caught there is pulled clear */ if (hold[i] == 0) Rests(i);
                for (int i = 0; i < n; i++) if (hold[i] == 0) Speed[i] = (P[i] - before[i]) * (1 / h); else Speed[i] = holds[hold[i] - 1].Moves;
                // The threads rub on each other: what moves together keeps moving, what works against its neighbour gets tired.
                double rubs = System.Math.Min(.5, Rubs * h);
                for (int k = 0; k < count; k++)
                {
                    ref var l = ref links[k]; if (!Holds(l)) continue; double wa = hold[l.A] != 0 ? 0 : give[l.A], wb = hold[l.B] != 0 ? 0 : give[l.B]; if (wa + wb == 0) continue;
                    var d = (Speed[l.B] - Speed[l.A]) * (rubs / (wa + wb)); Speed[l.A] += d * wa; Speed[l.B] -= d * wb;
                }
            }
            for (int i = 0; i < Pull.Length; i++) Pull[i] *= 1.0 / Parts;
            Blown *= 1.0 / (Parts / 2); Wear(dt);
            double fast = 0; foreach (var v in Speed) fast = System.Math.Max(fast, v.Dot(v)); Rest = fast < .0025 ? Rest + dt : 0;
        }

        bool Holds(in Link l) => l.Cell >= 0 && Whole[l.Cell] || l.Other >= 0 && Whole[l.Other];

        /// <summary>
        /// The air that meets each half of a cell pushes square to it. How hard goes by the angle: a flat board edge-on feels nothing, at small angles it feels three times what it would by its width alone, and broadside on 1.2 times the pressure of the wind.
        /// </summary>
        void Blow(V3 wind, double density)
        {
            System.Array.Clear(push);
            for (int v = 0; v < V; v++) for (int u = 0; u < U; u++)
            {
                if (!Whole[v * U + u]) continue; int a = At(u, v), b = At(u + 1, v), d = At(u, v + 1), c = At(u + 1, v + 1);
                Half(a, b, c); Half(a, c, d);
            }
            void Half(int a, int b, int c)
            {
                var n = (P[b] - P[a]).Cross(P[c] - P[a]); double twice = n.Length; if (twice < 1e-9) return; n *= 1 / twice;
                var air = wind - (Speed[a] + Speed[b] + Speed[c]) * (1 / 3.0); double fast = air.Length; if (fast < 1e-6) return;
                double s = air.Dot(n) / fast, steep = System.Math.Abs(s); var f = n * (.5 * density * fast * fast * (1 - Leaks) * s / (1 / 3.0 + .5 * steep) * twice / 2); Blown += f; if (Inside != null) f -= n * (Inside((P[a] + P[b] + P[c]) * (1 / 3.0)) * twice / 2); f *= 1 / 3.0;
                push[a] += f; push[b] += f; push[c] += f;
            }
        }

        double[] worn = System.Array.Empty<double>();
        /// <summary>Pulled for a moment harder than it bears, it goes there. Where it is held there is a hem, and the hem is three times as strong.</summary>
        void Wear(double dt)
        {
            if (worn.Length != count) worn = new double[count]; double most = 0, k = System.Math.Min(1, dt * 7); int worst = -1;
            for (int i = 0; i < count; i++)
            {
                ref var l = ref links[i]; l.Load /= Parts; if (!Holds(l)) { worn[i] = 0; continue; }
                worn[i] += (l.Load - worn[i]) * k; double share = worn[i] / (Breaks * l.Wide * (hold[l.A] != 0 || hold[l.B] != 0 ? 3 : 1)); if (share > most) (most, worst) = (share, i);
            }
            Strain = most; if (most < 1) return;
            var w = links[worst]; foreach (int c in new[] { w.Cell, w.Other }) if (c >= 0) Whole[c] = false; Torn = true;
        }

        public void Tear(int cell) { Whole[cell] = false; Torn = true; }
    }
}
