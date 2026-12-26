// What richer physics would cost a server, one kind at a time and on one thread: dotnet run --project tests/limits -c Release
// These are trial versions, there to be timed and to be checked against a known answer. A server tick is 50 ms.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AtlasCore.Physics;

static class Limits
{
    static int bad; static double sink;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
    static void Cost(string what, FormattableString how) => Console.WriteLine($"COST {what}: {FormattableString.Invariant(how)}");
    /// <summary>The middle one of nine goes, after warming up. In milliseconds for one call.</summary>
    static double Ms(int calls, Action go)
    {
        for (int i = 0; i < Math.Max(3, calls / 4); i++) go();
        var t = new double[9];
        for (int k = 0; k < 9; k++) { var sw = Stopwatch.StartNew(); for (int i = 0; i < calls; i++) go(); t[k] = sw.Elapsed.TotalMilliseconds / calls; }
        Array.Sort(t); return t[4];
    }

    static void Main() { Wings(); Lattice(); Waves(); Shallow(); Lakes(); Air3(); Breaking(); Console.WriteLine($"failures {bad}{(sink == 1.5 ? " " : "")}"); }

    // ------------------------------------------------------------ wings: every block of span is a strip with its own angle, speed and stall

    struct Strip { public V3 At, Chord, Up; public double Area, Ratio, Flap; }

    /// <summary>Lift and drag of one strip by its angle: straight up to the stall, a flat plate after it, and blended in between.</summary>
    static (double Lift, double Drag) Curve(double angle, double ratio, double flap)
    {
        double slope = 2 * Math.PI * ratio / (ratio + 2), a = angle + flap * .5, stall = .27;
        double tight = slope * a, loose = 2 * Math.Sin(a) * Math.Cos(a), k = Math.Clamp((Math.Abs(a) - stall) / .12, 0, 1); k = k * k * (3 - 2 * k);
        double lift = tight * (1 - k) + loose * k, drag = .012 + lift * lift / (Math.PI * .85 * ratio) * (1 - k) + 2 * Math.Sin(a) * Math.Sin(a) * k;
        return (lift, drag);
    }
    static (V3 Force, V3 Turn) Push(Strip[] wing, V3 v, V3 w, double rho)
    {
        V3 f = new(), m = new();
        foreach (var s in wing)
        {
            var u = v + w.Cross(s.At); double fwd = u.Dot(s.Chord), up = u.Dot(s.Up), speed2 = fwd * fwd + up * up; if (speed2 < 1e-6) continue;
            var (cl, cd) = Curve(Math.Atan2(-up, fwd), s.Ratio, s.Flap); double q = .5 * rho * s.Area * Math.Sqrt(speed2);
            var push = (s.Up * fwd - s.Chord * up) * (q * cl) - (s.Chord * fwd + s.Up * up) * (q * cd);
            f += push; m += s.At.Cross(push);
        }
        return (f, m);
    }
    static void Wings()
    {
        var plane = new List<Strip>();
        for (int i = -8; i < 8; i++) plane.Add(new Strip { At = new V3(i + .5, 0, .3), Chord = new V3(0, 0, 1), Up = new V3(0, 1, 0), Area = 2, Ratio = 8 });
        for (int i = -3; i < 3; i++) plane.Add(new Strip { At = new V3(i + .5, 0, -7), Chord = new V3(0, 0, 1), Up = new V3(0, 1, 0), Area = 1, Ratio = 6 });
        for (int i = 0; i < 3; i++) plane.Add(new Strip { At = new V3(0, i + .5, -7), Chord = new V3(0, 0, 1), Up = new V3(1, 0, 0), Area = 1, Ratio = 3 });
        var p = plane.ToArray();
        // Books: lift slope of a wing 8 times as long as wide is 2 pi * 8/10 a radian; it stalls at about 15 degrees.
        double Lift(double deg) { double a = deg * Math.PI / 180; var one = p.Take(16).ToArray(); var v = new V3(0, -Math.Sin(a), Math.Cos(a)) * 20; var f = Push(one, v, new V3(), 1.2).Force; return new V3(0, Math.Cos(a), Math.Sin(a)).Dot(f) / (.5 * 1.2 * 400 * 32); }
        double top = 0, at = 0; for (double d = 0; d < 40; d += .5) if (Lift(d) is var l && l > top) (top, at) = (l, d);
        Check("a wing lifts as the books say, then stalls", Math.Abs(Lift(5) / (2 * Math.PI * .8 * 5 * Math.PI / 180) - 1) < .02 && at is > 12 and < 20 && Lift(at + 10) < .8 * top, $"at 5 degrees {Lift(5):0.00}, most {top:0.00} at {at:0.0} degrees, ten further {Lift(at + 10):0.00}");
        double ms = Ms(2000, () => sink += Push(p, new V3(1, -1, 20), new V3(.1, .2, .1), 1.2).Force.Y);
        Cost("a plane with wings, tail and rudder", $"{ms * 1000:0.0} microseconds a step for {p.Length} strips, so 100 planes cost {ms * 200:0.00} ms a tick at two steps");
    }

    // ------------------------------------------------------------ how wings, sails and hull bend the air for each other: a vortex lattice

    static V3 Thread(V3 at, V3 a, V3 b)
    {
        V3 r1 = at - a, r2 = at - b, c = r1.Cross(r2); double l1 = r1.Length, l2 = r2.Length, k = c.Dot(c); if (k < 1e-9 || l1 < 1e-6 || l2 < 1e-6) return new V3();
        return c * ((r1 * (1 / l1) - r2 * (1 / l2)).Dot(b - a) / (4 * Math.PI * k));
    }
    static void Lattice()
    {
        foreach (var (span, chord) in new[] { (16, 3), (32, 4), (48, 6) })
        {
            // A flat wing of span by chord blocks, one ring for each block, and a wake that streams off behind it.
            int n = span * chord; var mid = new V3[n]; var legs = new (V3 A, V3 B)[n];
            for (int i = 0; i < span; i++) for (int j = 0; j < chord; j++) { int k = i * chord + j; mid[k] = new V3(i + .5, 0, -(j + .75)); legs[k] = (new V3(i, 0, -(j + .25)), new V3(i + 1, 0, -(j + .25))); }
            double Down(int at, int of) { var (a, b) = legs[of]; var far = new V3(0, 0, -1000); return (Thread(mid[at], a + far, a) + Thread(mid[at], a, b) + Thread(mid[at], b, b + far)).Y; }
            var m = new double[n, 2 * n]; for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) m[i, j] = Down(i, j); m[i, n + i] = 1; }
            var build = Stopwatch.StartNew();
            for (int c = 0; c < n; c++)
            {
                int best = c; for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[best, c])) best = r;
                if (best != c) for (int k = 0; k < 2 * n; k++) (m[c, k], m[best, k]) = (m[best, k], m[c, k]);
                double d = 1 / m[c, c]; for (int k = 0; k < 2 * n; k++) m[c, k] *= d;
                for (int r = 0; r < n; r++) if (r != c && m[r, c] is var f && f != 0) for (int k = c; k < 2 * n; k++) m[r, k] -= f * m[c, k];
            }
            double solve = build.Elapsed.TotalMilliseconds; var inv = new float[n * n]; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) inv[i * n + j] = (float)m[i, n + j];
            var want = new float[n]; var ring = new float[n]; const double tilt = 5 * Math.PI / 180;
            void Go() { for (int i = 0; i < n; i++) want[i] = (float)-Math.Sin(tilt); for (int i = 0; i < n; i++) { var row = new ReadOnlySpan<float>(inv, i * n, n); ring[i] = Dot(row, want); } sink += ring[0]; }
            double ms = Ms(400, Go); double cl = Math.Abs(ring.Sum(x => (double)x)) * 2 / (span * chord), ar = (double)span / chord, book = 2 * Math.PI * ar / (2 + Math.Sqrt(4 + ar * ar)) * tilt;
            Check($"air round a wing of {span} by {chord}", Math.Abs(cl / book - 1) < .08, $"lift {cl:0.000}, books {book:0.000}");
            Cost($"air round {n} blocks of wing or sail, each feeling all others", $"{ms * 1000:0} microseconds a step, and {solve:0} ms once when the shape changes");
        }
    }
    static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var s = Vector<float>.Zero; int i = 0, w = Vector<float>.Count;
        for (; i <= a.Length - w; i += w) s += new Vector<float>(a.Slice(i)) * new Vector<float>(b.Slice(i));
        float t = Vector.Sum(s); for (; i < a.Length; i++) t += a[i] * b[i]; return t;
    }

    // ------------------------------------------------------------ waves at sea: the same sum of swells on the server and on every screen

    static readonly (double X, double Z, double High, double K, double Beat, double Off)[] swell = Enumerable.Range(0, 8).Select(i => { double k = 2 * Math.PI / (6 + i * 5), a = i * .7; return (Math.Cos(a), Math.Sin(a), .12 + .05 * i, k, Math.Sqrt(9.81 * k), i * 1.3); }).ToArray();
    static double Sea(double x, double z, double t) { double y = 0; foreach (var s in swell) y += s.High * Math.Sin(s.K * (s.X * x + s.Z * z) - s.Beat * t + s.Off); return y; }
    static void Waves()
    {
        double far = 0; for (double x = 0; x < 200; x += .7) far = Math.Max(far, Math.Abs(Sea(x, x * .3, 5)));
        double ms = Ms(50, () => { for (int i = 0; i < 1000; i++) sink += Sea(i * .37, i * .11, 3.3); }) / 1000;
        Cost("height of the waves at one place", $"{ms * 1e6:0} nanoseconds for {swell.Length} swells up to {far:0.0} high; a hull over 200 columns {ms * 200 * 2:0.000} ms a tick, twenty such ships {ms * 200 * 2 * 20:0.00} ms");
    }

    // ------------------------------------------------------------ water that flows: shallow water in columns, with an amount that never changes by itself

    sealed class Flood
    {
        public readonly int N; public readonly float[] Bed, Deep, East, South; readonly float[] level, goE, goS, newE, newS;
        public Flood(int n) { N = n; float[] A() => new float[n * n]; (Bed, Deep, East, South, level, goE, goS, newE, newS) = (A(), A(), A(), A(), A(), A(), A(), A(), A()); }
        /// <summary>One step of the shallow water equations (after Stelling and Duinmeijer): a slope speeds the water up, water in motion carries its push along, and no column gives more than it has.</summary>
        public void Step(float h)
        {
            int n = N; float g = 9.81f * h, calm = 1 - .02f * h, most = .5f / h; float[] d = Deep, b = Bed, e = East, s = South;
            for (int i = 0; i < level.Length; i++) level[i] = b[i] + d[i];
            Amounts();
            for (int z = 0; z < n; z++) for (int x = 0; x < n - 1; x++)
            {
                int i = z * n + x; float mid = (d[i] + d[i + 1]) * .5f; if (mid < .001f || Math.Max(level[i], level[i + 1]) <= Math.Max(b[i], b[i + 1])) { newE[i] = 0; continue; }
                float right = (goE[i] + goE[i + 1]) * .5f, left = x > 0 ? (goE[i - 1] + goE[i]) * .5f : 0, u = e[i], ur = right >= 0 ? u : e[i + 1], ul = left >= 0 ? (x > 0 ? e[i - 1] : 0) : u;
                float low = z < n - 1 ? (goS[i] + goS[i + 1]) * .5f : 0, high = z > 0 ? (goS[i - n] + goS[i - n + 1]) * .5f : 0, us = low >= 0 || z == n - 1 ? u : e[i + n], un = high >= 0 && z > 0 ? e[i - n] : u;
                float carry = mid < .05f ? 0 : h * (right * (ur - u) - left * (ul - u) + low * (us - u) - high * (un - u)) / mid;           // a film of water carries nothing along
                newE[i] = Math.Clamp((u - carry - g * (level[i + 1] - level[i])) * calm, -most, most);
            }
            for (int z = 0; z < n - 1; z++) for (int x = 0; x < n; x++)
            {
                int i = z * n + x; float mid = (d[i] + d[i + n]) * .5f; if (mid < .001f || Math.Max(level[i], level[i + n]) <= Math.Max(b[i], b[i + n])) { newS[i] = 0; continue; }
                float low = (goS[i] + goS[i + n]) * .5f, high = z > 0 ? (goS[i - n] + goS[i]) * .5f : 0, u = s[i], us = low >= 0 ? u : s[i + n], un = high >= 0 ? (z > 0 ? s[i - n] : 0) : u;
                float right = x < n - 1 ? (goE[i] + goE[i + n]) * .5f : 0, left = x > 0 ? (goE[i - 1] + goE[i - 1 + n]) * .5f : 0, ur = right >= 0 || x == n - 1 ? u : s[i + 1], ul = left >= 0 && x > 0 ? s[i - 1] : u;
                float carry = mid < .05f ? 0 : h * (low * (us - u) - high * (un - u) + right * (ur - u) - left * (ul - u)) / mid;           // a film of water carries nothing along
                newS[i] = Math.Clamp((u - carry - g * (level[i + n] - level[i])) * calm, -most, most);
            }
            Array.Copy(newE, e, e.Length); Array.Copy(newS, s, s.Length); Amounts();
            // Never more out of a column than is in it.
            for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
            {
                int i = z * n + x; float o = Math.Max(0, goE[i]) + Math.Max(0, goS[i]) + (x > 0 ? Math.Max(0, -goE[i - 1]) : 0) + (z > 0 ? Math.Max(0, -goS[i - n]) : 0);
                if (o * h <= d[i] || o <= 0) continue;
                float k = d[i] / (o * h); if (goE[i] > 0) goE[i] *= k; if (goS[i] > 0) goS[i] *= k; if (x > 0 && goE[i - 1] < 0) goE[i - 1] *= k; if (z > 0 && goS[i - n] < 0) goS[i - n] *= k;
            }
            for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) { int i = z * n + x; d[i] = Math.Max(0, d[i] + h * ((x > 0 ? goE[i - 1] : 0) - goE[i] + (z > 0 ? goS[i - n] : 0) - goS[i])); }

            void Amounts()
            {
                for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
                {
                    int i = z * n + x; float u = e[i], v = s[i];
                    goE[i] = x == n - 1 || u == 0 ? 0 : u * Math.Max(0, (u > 0 ? level[i] : level[i + 1]) - Math.Max(b[i], b[i + 1]));
                    goS[i] = z == n - 1 || v == 0 ? 0 : v * Math.Max(0, (v > 0 ? level[i] : level[i + n]) - Math.Max(b[i], b[i + n]));
                }
            }
        }
        public double All() { double s = 0; foreach (float d in Deep) s += d; return s; }
    }
    static void Shallow()
    {
        // A dam breaks: four blocks of water stand on the left, one on the right. The front runs at a speed the books give.
        var f = new Flood(256); for (int i = 0; i < f.Deep.Length; i++) f.Deep[i] = i % 256 < 100 ? 4 : 1; double before = f.All();
        const float h = .05f; int k = 0; for (; k < 8 / h; k++) f.Step(h);
        int front = 0; for (int x = 0; x < 256; x++) if (f.Deep[128 * 256 + x] > 1.3) front = x; double fast = (front - 100) / (k * h);
        // Stoker's solution for 4 and 1 deep: the wave runs at 6.6 blocks a second or so.
        double c = 0; { double lo = 1.0001, hi = 3.9999; for (int i = 0; i < 60; i++) { double m = (lo + hi) / 2, u = 2 * (Math.Sqrt(9.81 * 4) - Math.Sqrt(9.81 * m)), s = Math.Sqrt(9.81 * m * (m + 1) / 2), v = s * (1 - 1 / m); if (v < u) lo = m; else hi = m; } c = Math.Sqrt(9.81 * lo * (lo + 1) / 2); }
        Check("a dam breaks and the wave runs as the books say", Math.Abs(fast / c - 1) < .12, $"{fast:0.0} blocks a second, books {c:0.0}");
        Check("and no water is lost", Math.Abs(f.All() / before - 1) < 1e-4, $"{before:0.0} before, {f.All():0.0} after");
        {   // a lake in a bowl with an island in it, filled from one side, ends level and still
            var l = new Flood(64); for (int z = 0; z < 64; z++) for (int x = 0; x < 64; x++) { double r = Math.Sqrt((x - 32) * (x - 32) + (z - 32) * (z - 32)); l.Bed[z * 64 + x] = (float)(r > 28 ? 6 : r < 5 ? 5 : r / 8); l.Deep[z * 64 + x] = r < 28 && r >= 5 && x < 32 ? 4 : 0; }
            double all = l.All(); for (int i = 0; i < 400 / h; i++) l.Step(h); double lo = 9, hi = 0; for (int i = 0; i < 64 * 64; i++) if (l.Deep[i] > .01) { double y = l.Bed[i] + l.Deep[i]; lo = Math.Min(lo, y); hi = Math.Max(hi, y); }
            Check("water let into a bowl with an island ends level", hi - lo < .03 && Math.Abs(l.All() / all - 1) < 1e-3, $"levels {lo:0.000} to {hi:0.000}, amount {all:0.0} and {l.All():0.0}");
        }
        foreach (int n in new[] { 64, 128, 256 })
        {
            var g = new Flood(n); for (int i = 0; i < g.Deep.Length; i++) g.Deep[i] = 1 + (i * 7919 % 100) * .01f; double ms = Ms(n == 256 ? 30 : 100, () => g.Step(h));
            Cost($"flowing water on {n} by {n} columns", $"{ms:0.00} ms a step at 20 steps a second, {ms * 1e6 / (n * n):0.0} nanoseconds a column");
        }
    }

    // ------------------------------------------------------------ still water: a lake is one number

    static void Lakes()
    {
        // How long it takes to find out which columns belong to a lake, for when somebody digs into its bank.
        const int n = 400; var wet = new bool[n * n]; for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) wet[z * n + x] = (x - 200) * (x - 200) + (z - 200) * (z - 200) < 180 * 180;
        var seen = new int[n * n]; var todo = new int[n * n]; int mark = 0, size = 0;
        double ms = Ms(10, () => { mark++; int head = 0, tail = 0; todo[tail++] = 200 * n + 200; seen[200 * n + 200] = mark; while (head < tail) { int i = todo[head++]; foreach (int d in new[] { 1, -1, n, -n }) { int j = i + d; if (wet[j] && seen[j] != mark) { seen[j] = mark; todo[tail++] = j; } } } size = head; });
        Cost("looking a lake over once", $"{ms:0.0} ms for {size} columns, and at rest nothing");
    }

    // ------------------------------------------------------------ all the air round a ship, cell by cell (lattice Boltzmann, 19 directions)

    static void Air3()
    {
        const int X = 48, Y = 40, Z = 80, Q = 19, N = X * Y * Z; int[] cx = new int[Q], cy = new int[Q], cz = new int[Q]; var wt = new float[Q]; int q = 0;
        for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) for (int c = -1; c <= 1; c++) { int s = a * a + b * b + c * c; if (s > 2) continue; (cx[q], cy[q], cz[q]) = (a, b, c); wt[q++] = s == 0 ? 1 / 3f : s == 1 ? 1 / 18f : 1 / 36f; }
        var f = new float[Q][]; var g = new float[Q][]; for (int i = 0; i < Q; i++) { f[i] = new float[N]; g[i] = new float[N]; Array.Fill(f[i], wt[i]); }
        var hop = new int[Q]; for (int i = 0; i < Q; i++) hop[i] = (cz[i] * Y + cy[i]) * X + cx[i];
        void Go()
        {
            var r = new float[Q];
            for (int z = 1; z < Z - 1; z++) for (int y = 1; y < Y - 1; y++) for (int x = 1; x < X - 1; x++)
            {
                int at = (z * Y + y) * X + x; float rho = 0, u = 0, v = 0, w = 0;
                for (int i = 0; i < Q; i++) { float p = f[i][at - hop[i]]; r[i] = p; rho += p; u += p * cx[i]; v += p * cy[i]; w += p * cz[i]; }
                float d = 1 / rho; u *= d; v *= d; w *= d; float uu = 1 - 1.5f * (u * u + v * v + w * w);
                for (int i = 0; i < Q; i++) { float e = 3 * (cx[i] * u + cy[i] * v + cz[i] * w); g[i][at] = r[i] + (wt[i] * rho * (uu + e + .5f * e * e) - r[i]) * 1.8f; }
            }
            (f, g) = (g, f); sink += f[0][N / 2];
        }
        double ms = Ms(2, Go);
        Cost("all the air round one ship, cell by cell", $"{ms:0} ms a step for {N} blocks of air, and it takes several steps a tick to keep up with 20 blocks a second");
    }

    // ------------------------------------------------------------ breaking: what still stands on something, and what is overloaded

    static void Breaking()
    {
        foreach (var (x, y, z) in new[] { (20, 10, 15), (40, 20, 40) })
        {
            // A building of rooms. Every block passes its load to what carries it, sideways joints bear less; what gets no way down falls.
            int n = x * y * z; var solid = new bool[n]; int count = 0; int At(int a, int b, int c) => (b * z + c) * x + a;
            for (int b = 0; b < y; b++) for (int c = 0; c < z; c++) for (int a = 0; a < x; a++) if (b % 5 == 4 || a % 6 == 0 || c % 6 == 0) { solid[At(a, b, c)] = true; count++; }
            var way = new int[n]; var todo = new int[n]; var from = new int[n]; var load = new float[n]; int over = 0, falls = 0; int[] step = { x * z, 1, -1, x, -x, -x * z };
            void Go()
            {
                Array.Fill(way, int.MaxValue); Array.Clear(load); int head = 0, tail = 0; for (int i = 0; i < x * z; i++) if (solid[i]) { way[i] = 0; from[i] = -1; todo[tail++] = i; }
                while (head < tail)
                {
                    int i = todo[head++], a = i % x, c = i / x % z;
                    for (int k = 0; k < 6; k++) { if (k == 1 && a == x - 1 || k == 2 && a == 0 || k == 3 && c == z - 1 || k == 4 && c == 0) continue; int j = i + step[k]; if (j < 0 || j >= n || !solid[j] || way[j] != int.MaxValue) continue; way[j] = way[i] + 1; from[j] = i; todo[tail++] = j; }
                }
                for (int k = tail - 1; k >= 0; k--) { int i = todo[k]; load[i] += 600; if (from[i] >= 0) load[from[i]] += load[i]; }
                over = 0; for (int i = 0; i < n; i++) if (load[i] > 60000) over++; falls = count - tail;
            }
            double ms = Ms(20, Go); Cost($"does a building of {count} blocks still stand", $"{ms:0.00} ms each time a block is lost, {over} blocks bear too much, {falls} hang on nothing");
        }
    }
}
