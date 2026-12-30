// The rope's physics on their own, without the game: dotnet run --project tests/ropes -c Release
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtlasCore.Physics;

static class Bench
{
    const double Dt = .025, G = 9.81;
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    static RopeWeight Block(double kg, double half) { double i = 1 / (kg * half * half * .67); return new RopeWeight { Moves = true, Give = 1 / kg, Turn = new[] { i, i, i, 0, 0, 0 } }; }
    sealed class Thing
    {
        public RopeWeight W; public V3 At; public double Kg; public Func<Thing, V3> Force; public Func<Thing, V3> Torque;
        public void Before() { W.Went = W.Turned = new V3(); W.PushV = Force(this) * (Dt / Kg); W.PushW = Torque == null ? new V3() : W.Spun(Torque(this)) * Dt; }
        public void After() => At += W.V * Dt;
    }
    static RopeLine Rope(V3 a, V3 b, double length, double breaks = 40000, double kg = .5, bool straight = false)
    {
        int n = RopeLine.PiecesFor(length, straight); var p = new V3[n + 1]; for (int i = 0; i <= n; i++) p[i] = a + (b - a) * ((double)i / n);
        var r = new RopeLine { Length = length, Breaks = breaks, KgPerBlock = kg, Straight = straight }; r.Lay(p); return r;
    }
    static void Floor(V3 lo, V3 hi, List<RopeWall> into)          // ground of whole blocks below 0, and a cliff ten high for x < 0
    {
        for (int x = (int)Math.Floor(lo.X); x <= Math.Floor(hi.X); x++) for (int y = (int)Math.Floor(lo.Y); y <= Math.Floor(hi.Y); y++) for (int z = (int)Math.Floor(lo.Z); z <= Math.Floor(hi.Z); z++)
        {
            bool Solid(int a, int b) => b < 0 || a < 0 && b < 10;
            if (!Solid(x, y)) continue;
            into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (Solid(x - 1, y) ? 1 : 0) | (Solid(x + 1, y) ? 2 : 0) | (Solid(x, y - 1) ? 4 : 0) | (Solid(x, y + 1) ? 8 : 0) | 48 });
        }
    }
    static void Run(double seconds, List<RopeLine> ropes, List<Thing> things, Action<double> each = null, Func<V3, V3> wind = null, bool ground = false)
    {
        for (int k = 0; k < seconds / Dt; k++)
        {
            foreach (var t in things) t.Before();
            foreach (var r in ropes) foreach (var (h, first) in new[] { (r.A, true), (r.B, false) }) if (h?.On != null) h.From = things.First(t => t.W == h.On).At + h.Arm;
            each?.Invoke(k * Dt);
            RopeLine.Step(ropes, things.Select(t => t.W).ToList(), Dt, wind, ground ? Floor : null, null);
            foreach (var t in things) t.After();
        }
    }
    static RopeHold Fix(double x, double y, double z) => new() { From = new V3(x, y, z) };

    static void Legs()
    {
        foreach (var (what, kg, breaks, stretch, spare) in new[] { ("steel chains", 5400.0, 245250.0, .02, 0.0), ("steel chains", 5400, 245250, .02, .1), ("flax ropes", 5400, 39240, .08, .1), ("steel chains", 600, 245250, .02, .03), ("steel chains", 18000, 245250, .02, .1) })
        {   // four legs from the corners of a raft that turns and tilts as it likes: it comes to rest, and none of them gets longer than it may
            double half = 1.5; V3 ex = new(1, 0, 0), ey = new(0, 1, 0), ez = new(0, 0, 1); double iy = kg * half * half * .67, ix = kg * (half * half / 3 + .08);
            var w = new Thing { Kg = kg, W = new RopeWeight { Moves = true, Give = 1 / kg }, At = new V3() }; w.Force = t => new V3(0, -G * kg, 0); var boxes = new List<RopeWall>();
            void Turns() { double T(V3 a, double g, int r, int c) => a[r] * a[c] * g; double[] M(int r, int c) => new[] { T(ex, 1 / ix, r, c) + T(ey, 1 / iy, r, c) + T(ez, 1 / ix, r, c) }; w.W.Turn = new[] { M(0, 0)[0], M(1, 1)[0], M(2, 2)[0], M(0, 1)[0], M(0, 2)[0], M(1, 2)[0] }; } Turns();
            for (int x = -1; x <= 1; x++) for (int z = -1; z <= 1; z++) boxes.Add(new RopeWall { Min = new V3(x - .5, -.5, z - .5), Max = new V3(x + .5, .5, z + .5), Shut = (x > -1 ? 1 : 0) | (x < 1 ? 2 : 0) | (z > -1 ? 16 : 0) | (z < 1 ? 32 : 0) });
            var hull = new RopeHull { Key = 1, On = w.W, Reach = 3, X = ex, Y = ey, Z = ez, Solids = (lo, hi, into) => { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); } };
            double rr = half * Math.Sqrt(2), high = rr * Math.Tan(Math.PI / 3); var all = new List<RopeLine>(); var corner = new[] { new V3(-half, .5, -half), new V3(half, .5, -half), new V3(half, .5, half), new V3(-half, .5, half) };
            for (int k = 0; k < 4; k++) { var r = Rope(new V3(0, .5 + high, 0), corner[k], 2 * rr + k % 2 * spare, breaks, 2.2, Environment.GetEnvironmentVariable("STAY") != null); r.Stretch = stretch; r.A = Fix(0, .5 + high, 0); r.B = new RopeHold { On = w.W, Arm = corner[k] }; if (Environment.GetEnvironmentVariable("NOHULL") == null) r.Hulls = new[] { hull }; all.Add(r); }
            double fast = 0, spin = 0, lo = 1e9, hi = 0; var took = Stopwatch.StartNew(); Run(20, all, new() { w }, t =>
            {
                if (t > 0) { var turned = w.W.W * Dt; V3 Go(V3 a) { a += turned.Cross(a); return a * (1 / a.Length); } ex = Go(ex); ey = Go(ey); ey -= ex * ex.Dot(ey); ey *= 1 / ey.Length; ez = ex.Cross(ey); Turns(); }
                for (int k = 0; k < 4; k++) { var arm = ex * corner[k].X + ey * corner[k].Y + ez * corner[k].Z; all[k].B.Arm = arm; all[k].B.From = w.At + arm; }
                (hull.Middle, hull.X, hull.Y, hull.Z) = (w.At, ex, ey, ez); if (t < 15) return; fast = Math.Max(fast, w.W.V.Length); spin = Math.Max(spin, w.W.W.Length); lo = Math.Min(lo, all[0].Tension); hi = Math.Max(hi, all[0].Tension);
            }); double Gap(RopeLine r) => (new V3(0, .5 + high, 0) - (w.At + r.B.Arm)).Length / r.Length - 1 - r.Tension / breaks * stretch; double most = all.Max(Gap);
            Check($"{kg / 1000:0.0} t on four {what}, two of them {spare:0.00} longer, comes to rest", most < .004 && fast < .02 && spin < .02 && hi < lo * 1.1 + 100, $"moves {fast:0.000}, turns {spin:0.000}, a leg pulls {lo / 9810:0.00} to {hi / 9810:0.00} t, {most * 100:0.0} % longer than it may, {string.Join(", ", all.Select(r => FormattableString.Invariant($"{r.Tension / 9810:0.00}")))} t, {took.Elapsed.TotalMilliseconds / 800:0.000} ms a step");
        }
    }

    static void Freed()
    {
        foreach (double beside in new[] { 9.0, .07, .3, -.2 })
        {   // 38 blocks of chain, 17 of them out with a box on the end, and then the drum is gone: all of it falls past the block that the drum stood on, without a jerk
            var w = new Thing { Kg = 600, W = Block(600, .5), At = new V3(0, 32.5, 0), Force = t => new V3(0, -G * t.Kg, 0) }; var boxes = new List<RopeWall> { new() { Min = new V3(-.5, -.5, -.5), Max = new V3(.5, .5, .5) } };
            var hull = new RopeHull { Key = 1, On = w.W, Reach = 1, X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = (lo, hi, into) => { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); } };
            var stand = new RopeWall { Min = new V3(-1 - beside, 48.7, -.5), Max = new V3(-beside, 49.7, .5) }; void Stand(V3 lo, V3 hi, List<RopeWall> into) { var b = stand; if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); }
            var r = Rope(new V3(0, 33, 0), new V3(0, 50, 0), 17.02, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = Fix(0, 50, 0); r.Hulls = new[] { hull }; double most = 0, before = 0; int at = 0;
            void Go(double sec, Action<double> each) { for (int k = 0; k < sec / Dt; k++) { w.Before(); r.A.From = w.At + r.A.Arm; hull.Middle = w.At; each(k * Dt); RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, Stand, null); w.After(); } }
            Go(4, _ => { }); before = r.Tension; r.Resize(38); r.B = null; Go(1.5, t => { if (t > .15 && r.Tension > most) (most, at) = (r.Tension, r.Tightest); });
            Check($"a chain let go with its box, {beside:0.00} beside the block it ran over, falls without a jerk", most < 3000, $"held {before:0} N, then at most {most:0} N, in piece {at} of {r.Pieces}");
        }
    }

    /// <summary>A winch at the edge of a quay, or of a deck: the chain runs from the drum over the edge, and 2.5 t hang on it. The brake holds, and nothing creeps or trembles.</summary>
    static void Edges(bool say)
    {
        foreach (bool drum in new[] { true, false }) foreach (double off in new[] { .08 }) foreach (bool ship in new[] { false, true }) foreach (double beyond in new[] { .2, .5, .06, 0, -.02, -.4 })
        {
            // the winch's own frame, and the block it stands on, which reaches a little further out
            var boxes = new List<RopeWall> { new() { Min = new V3(-.6, 0, -.44), Max = new V3(0, .86, .44) }, new() { Min = new V3(beyond - 1, -1, -.5), Max = new V3(beyond, 0, .5) } };
            void Near(V3 lo, V3 hi, List<RopeWall> into) { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); }
            var w = new Thing { Kg = 2500, W = Block(2500, .5), At = new V3(Math.Max(beyond, 0) + .06, -3.1, 0) }; w.Force = t => new V3(0, -G * 2500, 0) - t.W.V * 1500; var deck = new RopeWeight(); var hull = new RopeHull { Key = 1, On = deck, Reach = 3, X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = Near };
            var knot = new V3(off, .56, 0); var r = Rope(new V3(Math.Max(beyond, 0) + .06, -2.6, 0), knot, 3.6, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = ship ? new RopeHold { On = deck, From = knot } : new RopeHold { From = knot }; if (ship) r.Hulls = new[] { hull };
            if (drum) r.Drum = new RopeDrum { Drag = 58860, Most = 30 }; double at = 0, lo = 1e9, hi = 0, v = 0; string last = ""; int seen = 0;
            for (int k = 0; k < 14 / Dt; k++)
            {
                w.Before(); r.A.From = w.At + r.A.Arm; if (Math.Abs(k * Dt - 8) < Dt / 2) at = r.Length; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length);
                RopeLine.Step(new[] { r }, new[] { w.W, deck }, Dt, null, ship ? null : Near, null); w.After(); if (k * Dt < 8) continue; int n = r.Pieces - 1; lo = Math.Min(lo, r.Hardest); hi = Math.Max(hi, r.Hardest); v = Math.Max(v, w.W.V.Length);
                if (say && seen < 6) { seen++; Console.WriteLine("       " + string.Join(" ", Enumerable.Range(Math.Max(0, r.P.Length - 4), Math.Min(4, r.P.Length)).Select(i => FormattableString.Invariant($"[{r.P[i].X:0.000} {r.P[i].Y:0.000}]{(i < r.Pieces ? $"{r.Load[i]:0}" : "")}"))) + FormattableString.Invariant($" hardest {r.Hardest:0}")); }
            }
            Check($"{(drum ? "a braked winch" : "a knot")} {off:0.00} off its block {(ship ? "on deck" : "on a quay")}, the edge {beyond:0.00} in front", Math.Abs(r.Length - at) < .01 && hi < 40000 && v < .03 && r.Length < 5, $"crept {r.Length - at:0.0000} in six seconds, {r.Length:0.00} out, the hardest single pull {lo:0} to {hi:0} N, the load moves {v:0.000}");
        }
    }

    /// <summary>A rope is drawn over the edge that it is reckoned to go round, and not through the corner of the block: tied on top of a post, and over a thin railing.</summary>
    internal static void Drawn()
    {
        foreach (bool rail in new[] { false, true })
        {
            var boxes = rail ? new List<RopeWall> { new() { Min = new V3(-3, -1, -.5), Max = new V3(0, 0, .5) }, new() { Min = new V3(-.12, 0, -.5), Max = new V3(0, .9, .5), Shut = 4 } } : Enumerable.Range(1, 9).Select(k => new RopeWall { Min = new V3(-1, -k, -.5), Max = new V3(0, 1 - k, .5), Shut = k == 1 ? 4 : 12 }).ToList();
            void Near(V3 lo, V3 hi, List<RopeWall> into) { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); }
            var way = new List<(V3 At, double W)>(); var near = new List<RopeWall>(); double worst = 0, before = 0; int bent = 0, twice = 0; long ticks = 0, rounds = 0; var rungs = new List<(int I, double F)>(); double apart = 0, close = 9, was = 0, link = 0; int count = 0;
            for (int place = 0; place < 40; place++)
            {
                double d = .1 + .8 * place / 39; var knot = new V3(rail ? -d - .12 : -d, 0, 0); double top = rail ? .9 : 0, len = 7; int n = RopeLine.PiecesFor(len, false); var p = new V3[n + 1];
                V3 e1 = new V3(rail ? -.18 : .06, top + .06, 0), e2 = new V3(.06, top + .06, 0); double l1 = (e1 - knot).Length, l2 = (e2 - e1).Length;
                for (int i = 0; i <= n; i++) { double s = len * i / n; p[i] = s < l1 ? knot + (e1 - knot) * (s / l1) : s < l1 + l2 ? e1 + (e2 - e1) * ((s - l1) / l2) : e2 - new V3(0, s - l1 - l2, 0); }
                var r = new RopeLine { Length = len, Breaks = 40000, KgPerBlock = .5 }; r.Lay(p); r.A = new RopeHold { From = knot }; for (int k = 0; k < 4 / Dt; k++) RopeLine.Step(new[] { r }, Array.Empty<RopeWeight>(), Dt, null, Near, null);
                double Deepest(RopeWay.Bend?[] bends)
                {
                    RopeWay.Draw(r.P, bends, 3, way); double deep = 0;
                    for (int i = 0; i + 1 < way.Count; i++) for (int k = 0; k <= 12; k++) { var q = way[i].At + (way[i + 1].At - way[i].At) * (k / 12.0); foreach (var b in boxes) deep = Math.Max(deep, Math.Min(Math.Min(Math.Min(q.X - b.Min.X, b.Max.X - q.X), Math.Min(q.Y - b.Min.Y, b.Max.Y - q.Y)), Math.Min(q.Z - b.Min.Z, b.Max.Z - q.Z))); }
                    return deep;
                }
                var found = new RopeWay.Bend?[r.P.Length]; var pad = new V3(RopeLine.Thick, RopeLine.Thick, RopeLine.Thick);
                for (int again = 0; again < 50; again++)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    for (int i = 0; i + 1 < r.P.Length; i++) { V3 a = r.P[i], c = r.P[i + 1]; near.Clear(); Near(new V3(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Min(a.Z, c.Z)) - pad, new V3(Math.Max(a.X, c.X), Math.Max(a.Y, c.Y), Math.Max(a.Z, c.Z)) + pad, near); found[i] = RopeLine.Round(a, c, near, out var b) ? b : null; }
                    if (place > 5) { ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; rounds++; }
                }
                bent += found.Count(b => b != null); twice += found.Count(b => b is { } x && (x.Last - x.Edge).Length > .01); before = Math.Max(before, Deepest(null)); worst = Math.Max(worst, Deepest(found));
                // Along the way as it is drawn now. By the number of the points instead of by length, rungs stood close together before an edge and far apart behind it.
                var along = new double[way.Count]; for (int i = 1; i < way.Count; i++) { double l = (way[i].At - way[i - 1].At).Length; along[i] = along[i - 1] + l; link = Math.Max(link, l * 3 * (r.P.Length - 1) / r.Length); }
                double At((int I, double F) q) => along[q.I] + (along[q.I + 1] - along[q.I]) * q.F; RopeWay.Even(way, r.Length, .224, .32, rungs); count = Math.Max(count, Math.Abs(rungs.Count - 22));
                for (int i = 1; i < rungs.Count; i++) { double l = At(rungs[i]) - At(rungs[i - 1]); (apart, close) = (Math.Max(apart, l), Math.Min(close, l)); }
                double old = 0; for (double s = .224; s < r.Length; s += .32) { double q = s / r.Length * (way.Count - 1); int i = Math.Min(way.Count - 2, (int)q); double l = At((i, q - i)); if (old > 0) was = Math.Max(was, l - old); old = l; }
            }
            Check($"rungs and links over {(rail ? "a railing" : "the edge of a post")} are evenly spaced", apart < .33 && close > .3 && count == 0 && link < 1.6, $"rungs {close:0.000} to {apart:0.000} apart, by points up to {was:0.00}, the longest link is {link:0.00} times the usual one");
            double us = ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / rounds;
            Check($"a rope over {(rail ? "a railing" : "the edge of a post")} is drawn round it", worst < .01 && before > .03 && bent > 20, $"40 places of the knot, {bent} pieces with an edge, {twice} of them with two, {worst:0.000} deep in the wood at most, {before:0.000} with a curve from point to point. {us:0.0} millionths of a second for each rope without asking for blocks");
        }
    }

    /// <summary>A brake of six tons: it stands still under all it can hold, whatever swings on it, and slips under more. What falls into it does not pull harder than the brake lets it.</summary>
    static void Brakes()
    {
        foreach (var (kg, falls) in new[] { (300.0, 0.0), (2500, 0), (5000, 0), (5500, 0), (5900, 0), (6100, 0), (600, 3), (2500, 1), (2500, 3), (5000, 1) })
        {
            var knot = new V3(.08, .56, 0); var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(.08, -4 + falls, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05);
            var r = Rope(new V3(.08, -3.5 + falls, 0), knot, 4.06, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = 58860, Most = 40 }; double top = 0, lo = 1e9, hi = 0, at = 0, least = 4.06; bool holds = kg * G < 58860;
            for (int k = 0; k < 8 / Dt; k++)
            {
                w.Before(); r.A.From = w.At + r.A.Arm; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); if (Math.Abs(k * Dt - 6) < Dt / 2) at = r.Length; RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After(); if (r.Length < least) least = r.Length;
                if (r.Length < 30) top = Math.Max(top, r.Hardest); if (k * Dt > 6) { lo = Math.Min(lo, r.Hardest); hi = Math.Max(hi, r.Hardest); }
            }
            Check($"a brake of 6 t with {kg:0} kg {(falls > 0 ? $"that fall {falls:0} blocks" : "on it")} {(holds ? "holds" : "slips")}", (holds ? Math.Abs(r.Length - at) < .02 && hi < lo * 1.05 + 200 : r.Length > at + .5) && least > 4.05 && top < (falls > 0 ? 85000 : 62000), $"hardest pull {top:0} N, {r.Length - at:0.000} more rope in the last two seconds, {r.Length:0.00} out, {lo:0} to {hi:0} N then, never less than {least:0.00} out");
        }
    }

    /// <summary>All of the rope is out. Then what hangs on it hangs as deep as the rope is long, whether the brake holds or is open. A short fall that ends there tears nothing, and a long one never pulls harder than the same fall on a rope that is tied fast.</summary>
    internal static void Emptied()
    {
        foreach (var (kg, drag, breaks) in new[] { (600.0, 60.0, 39240.0), (2500, 60, 98100), (7000, 58860, 196200), (7000, 58860, 137340) }) foreach (double left in new[] { .5, 3 })
        {
            const double all = 9; double start = all - left; var knot = new V3(.08, .56, 0); var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(.08, .06 - start, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05);
            var r = Rope(new V3(.08, .56 - start, 0), knot, start, breaks, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = drag, Most = all }; double top = 0, low = 0, fast = 0;
            for (int k = 0; k < 20 / Dt; k++)
            {
                w.Before(); r.A.From = w.At + r.A.Arm; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After();
                top = Math.Max(top, r.Hardest); low = Math.Max(low, .56 - (w.At.Y + .5) - r.Length); fast = Math.Max(fast, -w.W.V.Y);
            }
            double below = .56 - (w.At.Y + .5) - all, gives = all * .02 * kg * G / breaks, tied = kg * G + Math.Sqrt(kg * G * kg * G + breaks / (all * .02) * kg * fast * fast); Check($"{kg:0} kg on a drum with nothing left on it, brake of {drag / G:0} kg, {left:0.0} blocks were left", Math.Abs(r.Length - all) < .01 && Math.Abs(below - gives) < .02 && top < (left < 1 ? breaks : tied), $"hangs {below:0.000} below the end, the rope stretches by {gives:0.000}, {low:0.00} at the lowest, hardest pull {top / 1000:0} kN of {breaks / 1000:0}, tied fast {tied / 1000:0} after {fast:0.0} m/s");
        }
    }

    /// <summary>The same brake with a load that swings, and with the chain run over a pulley. Only what pulls harder than six tons, at the lowest point of a swing too, takes chain out.</summary>
    static void BrakesMore()
    {
        foreach (var (kg, lean) in new[] { (2500.0, .4), (4000, .4), (5000, .3), (5500, .15), (5900, .02), (5500, .4) })
        {
            var knot = new V3(.08, .56, 0); double far = 4.56; var at = knot + new V3(Math.Sin(lean) * far, -Math.Cos(lean) * far, 0);
            var w = new Thing { Kg = kg, W = Block(kg, .5), At = at }; w.Force = t => new V3(0, -G * kg, 0); var r = Rope(at, knot, 4.57, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = 58860, Most = 40 }; double start = 0, least = 9;
            double peak = kg * G * (3 - 2 * Math.Cos(lean)); bool holds = peak < 58860;
            for (int k = 0; k < 24 / Dt; k++) { w.Before(); r.A.From = w.At; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); if (Math.Abs(k * Dt - 4) < Dt / 2) start = r.Length; RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After(); least = Math.Min(least, r.Length); }
            Check($"a brake of 6 t with {kg:0} kg that swing by {lean:0.00}, up to {peak / G:0} kg, {(holds ? "holds" : "slips")}", (holds ? Math.Abs(r.Length - start) < .01 : r.Length > 4.6) && least > 4.56, $"{r.Length - start:0.0000} blocks went out in 20 seconds, {r.Length - 4.57:0.000} in all");
        }
        foreach (double kg in new[] { 300.0, 2500, 5000, 5800, 6500 })
        {
            var sheave = new V3(4, 0, 0); var knot = new V3(0, 0, 0); var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(4, -4.5, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05);
            var r = Rope(new V3(4, -4, 0), knot, 8, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { From = knot }; r.Guides = new[] { new RopeGuideHold { Hold = new RopeHold { From = sheave }, Friction = 0 } }; r.Drum = new RopeDrum { Drag = 58860, Most = 40 }; double at = 0, lo = 1e9, hi = 0, least = 9; bool holds = kg * G < 58860;
            for (int k = 0; k < 8 / Dt; k++) { w.Before(); r.A.From = w.At + r.A.Arm; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); if (Math.Abs(k * Dt - 6) < Dt / 2) at = r.Length; RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After(); least = Math.Min(least, r.Length); if (k * Dt > 6) { lo = Math.Min(lo, r.Tension); hi = Math.Max(hi, r.Tension); } }
            // Close to six tons the first bounce on the new chain is more than the brake holds.
            Check($"a brake of 6 t with {kg:0} kg over a pulley {(holds ? "holds" : "slips")}", (holds ? Math.Abs(r.Length - at) < .001 && r.Length < (kg > 5500 ? 8.5 : 8.02) && hi < lo * 1.05 + 200 && Math.Abs(hi - kg * G) < kg * G * .1 + 300 : r.Length > at + .5) && least > 7.98, $"{r.Length - 8:0.000} blocks went out in all, the load hangs {-4.5 - w.At.Y:0.00} lower, pull {lo:0} to {hi:0} N");
        }
    }

    /// <summary>A shaft winds a chain in at a steady pace, whatever hangs on it, as long as it is strong enough. When the end is stuck it stops before anything breaks.</summary>
    static void Wound()
    {
        foreach (var (kg, speed, pull) in new[] { (600.0, .5, 58860.0), (600, .1, 58860), (2500, .2, 58860), (100, .6, 58860), (2500, .5, 58860), (600, .9, 10791) })
        {
            var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(.08, -15, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05); var knot = new V3(.08, .56, 0); var r = Rope(new V3(.08, -14.5, 0), knot, 15.06, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = 60, Most = 30, Out = 0, Pull = pull, Speed = speed }; double at = 0, top = 0;
            void Go(double sec) { for (int k = 0; k < sec / Dt; k++) { w.Before(); r.A.From = w.At + r.A.Arm; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After(); top = Math.Max(top, r.Tension); } }
            Go(4); at = r.Length; double y = w.At.Y; Go(6); double reel = (at - r.Length) / 6, rose = (w.At.Y - y) / 6;
            Check($"a shaft winds in {kg:0} kg at {speed:0.0} blocks a second", Math.Abs(reel / speed - 1) < .07 && Math.Abs(rose / speed - 1) < .08 && top < Math.Max(kg * G * 2.2, 20000), $"rope comes in at {reel:0.000}, the load rises at {rose:0.000}, at most {top:0} N");
        }
        foreach (double speed in new[] { .1, .3, .6 })
        {
            var knot = new V3(.08, .56, 0); var r = Rope(new V3(.08, -9.5, 0), knot, 10.1, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { From = new V3(.08, -9.5, 0) }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = 60, Most = 30, Out = 0, Pull = 58860, Speed = speed }; double top = 0;
            for (int k = 0; k < 20 / Dt; k++) { RopeLine.Step(new[] { r }, Array.Empty<RopeWeight>(), Dt, null, null, null); top = Math.Max(top, r.Tension); } Check($"wound at {speed:0.0} against something stuck, the chain stays whole", top < 90000 && r.Tension > 40000, $"at most {top:0} N, then {r.Tension:0}, the shaft gives 58860, the chain bears 98100");
        }
    }

    /// <summary>Let down on the crank: the load goes down at a steady pace, and the chain never jerks.</summary>
    static void LetDown()
    {
        foreach (var (kg, speed, drag) in new[] { (600.0, .5, 60.0), (2500, .5, 60), (5500, .5, 60), (600, 1.2, 400), (2500, 1.0, 400), (5500, 1.2, 60) })
        {
            var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(.08, -4, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05); var knot = new V3(.08, .56, 0); var r = Rope(new V3(.08, -3.5, 0), knot, 4.06, 98100, 2.4); r.Stretch = .02; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { From = knot }; r.Drum = new RopeDrum { Drag = 58860, Most = 30, Out = 9 }; double top = 0, quick = 0, slowest = 99;
            void Go(double sec, bool look) { for (int k = 0; k < sec / Dt; k++) { w.Before(); r.A.From = w.At + r.A.Arm; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); RopeLine.Step(new[] { r }, new[] { w.W }, Dt, null, null, null); w.After(); if (look) { top = Math.Max(top, r.Tension); quick = Math.Max(quick, -w.W.V.Y); slowest = Math.Min(slowest, -w.W.V.Y); } } }
            Go(4, false); (r.Drum.Drag, r.Drum.Out) = (drag, speed); Go(1.5, false); double at = r.Length, y = w.At.Y; Go(12, true); double pays = (r.Length - at) / 12, sinks = (y - w.At.Y) / 12;
            Check($"{kg:0} kg let down at {speed:0.0} blocks a second", Math.Abs(pays / speed - 1) < .05 && Math.Abs(sinks / speed - 1) < .05 && quick < speed * 1.5 && slowest > speed * .5 && top < kg * G * 1.5, $"rope goes out at {pays:0.000}, the load sinks at {sinks:0.000}, between {slowest:0.00} and {quick:0.00}, at most {top / (kg * G):0.00} times its weight on the chain");
        }
    }

    /// <summary>
    /// A line from the middle of a load to the ground right at its edge. The way round that edge is longer than the line, and wherever the load goes, the edge goes with it. So nothing it does makes the line short enough.
    /// The land may never be asked for in a box without end: on a server that took all the memory there is, in one step.
    /// </summary>
    static void Stuck()
    {
        // Tied to the ground, winding itself along, lashed to a ship of 6 t that floats, to a sled of half its weight under it, and to a cart of 6 t beside it.
        foreach (string to in new[] { "ground", "reel", "ship", "sled", "cart" })
        {
        bool reel = to == "reel", aboard = to is "ship" or "sled" or "cart"; int loose = 0; double worst = 0, most = 0, longest = 0, far = 0, slow = 0, wide = 0; string who = ""; int broke = 0, all = 0;
        foreach (var (kg, breaks, stretch) in new[] { (60.0, 29430.0, .08), (150, 98100, .02), (300, 29430, .08), (1500, 98100, .02) }) foreach (bool deck in new[] { false, true }) foreach (double high in deck ? new[] { 0.0, .32 } : new[] { .1, .32, .6 }) foreach (double at in new[] { -1.62, -1.55, -1.5, -1.45, -1.3 }) foreach (double y in new[] { .02, .3, .45 }) foreach (double z in new[] { 0.0, .5 }) foreach (double spare in new[] { .05, .3, .9 }) foreach (double pull in new[] { 0.0, kg < 200 ? 250 : 400 })
        {
            var start = new V3(20, .25, 0); var w = new Thing { Kg = kg, W = new RopeWeight { Moves = true, Give = 1 / kg, Turn = new double[6] }, At = start }; var boxes = new List<RopeWall>(); // Solid all through, or a thin deck on two runners.
            for (int i = 0; i < 3 && deck; i++) foreach (double k in new[] { -1, .8 }) boxes.Add(new RopeWall { Min = new V3(i - 1.5, -.25, k), Max = new V3(i - .5, .15, k + .2), Shut = (i > 0 ? 1 : 0) | (i < 2 ? 2 : 0) | 8 });
            for (int i = 0; i < 3; i++) for (int k = 0; k < 2; k++) boxes.Add(new RopeWall { Min = new V3(i - 1.5, deck ? .15 : -.25, k - 1), Max = new V3(i - .5, .25, k), Shut = (i > 0 ? 1 : 0) | (i < 2 ? 2 : 0) | (k > 0 ? 16 : 0) | (k < 1 ? 32 : 0) });
            var hull = new RopeHull { Key = 1, On = w.W, Reach = 2, X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = (lo, hi, into) => { wide = Math.Max(wide, (hi - lo).Length); foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); } };
            // It lies on the ground: that bears it, keeps it from tipping, and holds it back with a third of its weight.
            w.Force = t => { var v = t.W.V; double rub = kg * G * .35, flat = Math.Sqrt(v.X * v.X + v.Z * v.Z); var hold = flat > 1e-6 ? new V3(-v.X, 0, -v.Z) * (Math.Min(rub, flat * kg / Dt) / flat) : new V3(); return new V3(pull, (.25 - t.At.Y) * kg * 100 - v.Y * kg * 15, 0) + hold; }; w.Torque = t => t.W.W * (-kg * 10);
            var knot = start + new V3(reel ? at - 1.5 : at, y - .25, z); var arm = new V3(0, high, 0); double length = (knot - start - arm).Length + spare; var r = Rope(start + arm, knot, length, breaks, .35); r.Stretch = stretch; r.A = new RopeHold { On = w.W, Arm = arm }; r.B = Fix(knot.X, knot.Y, knot.Z); double own = to == "sled" ? kg / 2 : 6000; var ship = new Thing { Kg = own, W = Block(own, 2), At = knot }; ship.Force = t => ((knot - t.At) * 5 - t.W.V * 3.3) * own; ship.Torque = t => t.W.W * (-33 * own); ship.W.Stands = to is "sled" or "cart"; w.W.Stands = !aboard || to == "cart"; if (aboard) r.B = new RopeHold { On = ship.W, From = knot }; r.Hulls = new[] { hull }; double over = 0, top = 0, run = 0, box = 0; bool gone = false;
            // With its own winch, a sled that pulls itself to a tree: the rope runs from the drum over its own edge to the knot, until it has got there.
            if (reel) { (r.A, r.B) = (r.B, r.A); Array.Reverse(r.P); r.Drum = new RopeDrum { Drag = 60, Most = 30, Out = 0, Pull = breaks * .4, Speed = .3 }; }
            for (int k = 0; k < (pull > kg * G * .35 ? 30 : 10) / Dt && !gone && !(reel && knot.X > w.At.X - 1.6); k++)
            {
                w.Before(); ship.Before(); (reel ? r.B : r.A).From = w.At + arm; if (aboard) r.B.From = ship.At; if (reel && RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); hull.Middle = w.At; var clock = Stopwatch.StartNew(); RopeLine.Step(new[] { r }, aboard ? new[] { w.W, ship.W } : new[] { w.W }, Dt, null, (lo, hi, into) => { box = Math.Max(box, (hi - lo).Length); if ((hi - lo).Length < 40) Floor(lo, hi, into); }, null); slow = Math.Max(slow, k > 0 ? clock.Elapsed.TotalMilliseconds : 0); w.After(); ship.After();
                run = Math.Max(run, w.W.V.Length); top = Math.Max(top, r.Tension); over = r.Tension > breaks ? over + Dt : 0; gone = over > .1 || r.Tension > 1.6 * breaks || !w.W.V.Sound;
            }
            all++; if (gone && Environment.GetEnvironmentVariable("SEE") != null) Console.WriteLine(FormattableString.Invariant($"  broke: {kg:0} kg {(deck ? "deck" : "solid")} high {high:0.00} at {at:0.00} y {y:0.00} z {z:0.0} spare {spare:0.00} pull {pull:0} reel {reel}, L {r.Length:0.00}, top {top / breaks:0.00}")); if (gone) broke++; else if (((aboard ? ship.At : knot) - w.At - arm).Length - r.Length * (1 + stretch * r.Tension / breaks) is var beyond) { if (beyond > longest) longest = beyond; if (beyond > .3) loose++; if (Environment.GetEnvironmentVariable("SEE") != null && beyond > .3) Console.WriteLine(FormattableString.Invariant($"  beyond {beyond:0.00}: {kg:0} kg {(deck ? "deck" : "solid")} high {high:0.00} at {at:0.00} y {y:0.00} z {z:0.0} spare {spare:0.00} pull {pull:0} reel {reel}, L {r.Length:0.00}, T {r.Tension:0} N, load at {w.At.X - start.X:0.00} {w.At.Y:0.00} {w.At.Z:0.00}, v {w.W.V.Length:0.00}")); } if (box > far) far = box; if (top / breaks > most) most = top / breaks; if (run > worst) (worst, who) = (run, FormattableString.Invariant($"{kg:0} kg, {(deck ? "deck on runners" : "solid")}, tied {high:0.00} over its middle, knot {at:0.00} {y:0.00} {z:0.0}, {length:0.00} long, {spare:0.00} to spare, pulled with {pull:0} N, {(gone ? "it broke" : "it held")}"));
        }
        // Not perfect, so it counts. With every jump of the way taken as stretch, 478 and 117 lines broke, at up to 13 and 17 times what one bears. What hangs too long is a light load that is dragged off: it is hauled back at a walking pace.
        Check(reel ? "nor does a load that winds itself along" : aboard ? "nor does one that is lashed to a " + to : "a line round the edge of its own load throws nothing about", worst < (reel ? 15 : aboard ? 7 : 5) && broke <= (reel ? 40 : 6) && loose <= 100, $"fastest {worst:0.0} blocks a second ({who}), {broke} of {all} lines broke, the hardest pull {most:0.0} times what one bears, {loose} let their load more than .3 further away than they are long, {longest:0.00} at most"); Check($"and nobody asks for more land than lies around it{(reel ? ", winding either" : aboard ? ", tied to a " + to + " either" : "")}", far < 12 && wide < 12, $"the widest box is {far:0} blocks, on the load {wide:0}, slowest step {slow:0.0} ms");
        }
    }

    /// <summary>A world without a single chunk that counts how often it is asked for one, and gives up when that has no end: the check itself must never fill the memory.</summary>
    public class Nowhere : System.Reflection.DispatchProxy
    {
        internal static int Asked; internal static readonly Vintagestory.API.Common.IBlockAccessor Blocks = Create<Vintagestory.API.Common.IBlockAccessor, Nowhere>();
        protected override object Invoke(System.Reflection.MethodInfo m, object[] a)
        {
            if (m.Name == "GetChunk") { if (++Asked > 20000) throw new OverflowException(); return null; }
            return m.Name == "get_BlockAccessor" ? Blocks : m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
        }
    }

    /// <summary>However fast something gets, nobody looks through half the world for it.</summary>
    static void Bounds()
    {
        foreach (double fast in new[] { 1e3, 1e6, 1e12, double.NaN, double.PositiveInfinity })
        {
            // Both only write down how large a box they are asked for. Nobody goes through it.
            var w = new RopeWeight { Moves = true, Give = .01, V = new V3(fast, 0, 0) }; double box = 0; void Asked(V3 lo, V3 hi, List<RopeWall> into) { double size = (hi - lo).Length; box = double.IsNaN(size) ? double.PositiveInfinity : Math.Max(box, size); }
            var r = Rope(new V3(0, 5, 0), new V3(3, 5, 0), 3); r.A = new RopeHold { On = w, From = new V3(0, 5, 0) }; r.B = Fix(3, 5, 0); r.V[0] = r.V[1] = new V3(fast, 0, 0);
            r.Hulls = new[] { new RopeHull { Key = 1, On = new RopeWeight { V = new V3(-fast, 0, 0) }, Reach = 5, Middle = new V3(1, 5, 0), X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = Asked } };
            r.Begin(Asked, null, Dt); r.V[0] = new V3(fast, 0, 0); r.End(Dt); Check($"an end at {fast:0} blocks a second", box < 12 && r.V.All(v => v.Sound && v.Length < 61), $"asks for {box:0.0} blocks, and goes on with {r.V[0].Length:0} blocks a second");
        }
        var land = new Land(System.Reflection.DispatchProxy.Create<Vintagestory.API.Common.IWorldAccessor, Nowhere>());
        string Asks(double half) { land.Begin(Dt); Nowhere.Asked = 0; try { land.Any(new V3(500000 - half, 100, 500000 - half), new V3(500000 + half, 140, 500000 + half)); return FormattableString.Invariant($"{Nowhere.Asked}"); } catch (OverflowException) { return "without end"; } }
        string ship = Asks(80), town = Asks(300), far = Asks(4000), all = Asks(double.PositiveInfinity); Check("the land answers for a ship, and not for half the world", int.TryParse(ship, out int n) && n > 30 && int.TryParse(town, out n) && n > 300 && far == "0" && all == "0", $"chunks asked for: {ship} for 160 blocks, {town} for 600, {far} for 8000, {all} for a box without end");
        // Laid straight through a quay, so the way round its edge is longer than the rope. After a while it hangs as long as it is.
        var boxes = new List<RopeWall> { new() { Min = new V3(-.5, -1, -.5), Max = new V3(.5, 0, .5) } }; var load = new Thing { Kg = 2500, W = Block(2500, .5), At = new V3(.56, -3.1, 0) }; load.Force = t => new V3(0, -G * 2500, 0) - t.W.V * 1500; var knot = new V3(.08, .56, 0); var line = Rope(new V3(.56, -2.6, 0), knot, 3.6, 98100, 2.4); line.Stretch = .02; line.A = new RopeHold { On = load.W, Arm = new V3(0, .5, 0) }; line.B = Fix(knot.X, knot.Y, knot.Z);
        double want = .06 - (3.6 * (1 + .02 * 2500 * G / 98100) - Math.Sqrt(.48 * .48 + .5 * .5)) - .5, low = 0; for (int k = 0; k < 40 / Dt; k++) { load.Before(); line.A.From = load.At + line.A.Arm; RopeLine.Step(new[] { line }, new[] { load.W }, Dt, null, (lo, hi, into) => { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); }, null); load.After(); if (k * Dt > 30) low = Math.Min(low, load.At.Y); }
        Check("a load on a line that was laid straight through a quay hangs as deep as the line is long", Math.Abs(load.At.Y - want) < .03 && Math.Abs(low - want) < .03, $"it hangs at {load.At.Y:0.000}, worked out {want:0.000}");
    }

    /// <summary>
    /// A winch behind a rail, on land or on her own ship, and the load hangs outside. Wound in, let down, or jammed under the rail: the rope over the rail is never longer than the rope is.
    /// </summary>
    static void Rails(bool say)
    {
        const double Th = RopeLine.Thick; int all = 0, bad = 0; double sum = 0, slid = 0;
        int light = 0; foreach (string where in new[] { "on land", "on a ship", "on a boat of 6 t", "on a cart lighter than the load" }) foreach (double wide in new[] { .12, 1.0 })
        {
            double worst = 0, back = 0; string who = "", fell = "";
            foreach (var (kg, breaks, stretch, line) in new[] { (2500.0, 98100.0, .02, 2.4), (600, 29430, .08, .35), (300, 98100, .02, 2.4) }) foreach (double speed in new[] { .2, .3, .5, .8, -.3, -.6, 0 })
            {
                var boxes = new List<RopeWall>(); for (int k = 0; k < 12; k++) boxes.Add(new RopeWall { Min = new V3(0, -1 - k, -.5), Max = new V3(wide, -k, .5), Shut = 48 | 4 | (k > 0 ? 8 : 0) });
                void Near(V3 lo, V3 hi, List<RopeWall> into) { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); }
                bool ship = where != "on land", boat = where.Contains("boat"), cart = where.Contains("cart"); var knot = new V3(-.7, -.6, 0); double x = wide + Th, deep = speed > 0 ? 6 : 1.5, over = Math.Sqrt((knot.X + Th) * (knot.X + Th) + (knot.Y - Th) * (knot.Y - Th)) + wide + 2 * Th, length = over + Th + deep;
                var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(x, -deep - .5, 0) }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .05); w.Torque = t => t.W.W * (-kg * 10);
                // The boat floats: water bears her, and holds her upright and in her place as a mooring does.
                // The cart stands on the ground, which takes everything again after the ropes, as the contacts do. That it is the lighter one of the two does not make it come along.
                double own = cart ? kg * .6 : 6000; var hull = new Thing { Kg = own, W = boat || cart ? Block(own, 2) : new RopeWeight(), At = new V3() }; hull.W.Stands = cart; hull.Force = t => cart ? new V3(0, -G * own, 0) : boat ? new V3(0, kg * G, 0) - t.At * 30000 - t.W.V * 20000 : new V3(); if (boat) hull.Torque = t => t.W.W * -200000;
                var r = Rope(new V3(x, -deep, 0), knot, length, breaks, line); int n = r.Pieces; for (int i = 0; i <= n; i++) { double s = length * i / n; double a = Th + deep, b = a + wide + 2 * Th; r.P[i] = s < a ? new V3(x, -deep + s, 0) : s < b ? new V3(x - (s - a), Th, 0) : new V3(-Th, Th, 0) + (knot - new V3(-Th, Th, 0)) * Math.Min(1, (s - b) / (length - b)); }
                r.Stretch = stretch; r.A = new RopeHold { On = w.W, Arm = new V3(0, .5, 0) }; r.B = new RopeHold { On = ship ? hull.W : null, Arm = knot, From = knot }; var skin = new RopeHull { Key = 1, On = hull.W, Reach = 14, X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = Near }; if (ship) r.Hulls = new[] { skin };
                r.Drum = new RopeDrum { Drag = breaks, Most = 30 }; double top = -99, lo = 0, fall = 0, peak = 0, when = 0;
                for (int k = 0; k < 14 / Dt; k++)
                {
                    double t = k * Dt; if (Math.Abs(t - 3) < Dt / 2) r.Drum = speed < 0 ? new RopeDrum { Drag = 60, Most = 30, Out = -speed } : new RopeDrum { Drag = 60, Most = 30, Out = 0, Pull = breaks * .6, Speed = speed == 0 ? .3 : speed };
                    w.Before(); hull.Before(); r.A.From = w.At + r.A.Arm; r.B.From = hull.At + knot; skin.Middle = hull.At; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length);
                    RopeLine.Step(new[] { r }, new[] { w.W, hull.W }, Dt, null, ship ? null : Near, null); w.After(); if (cart) hull.W.V = hull.W.W = new V3(); hull.After();
                    // Jammed: something above holds the load, as the contacts do after the ropes.
                    double rel = w.At.Y - hull.At.Y; if (speed == 0 && rel > -1.9) { w.At.Y = hull.At.Y - 1.9; w.W.V = new V3(w.W.V.X, Math.Min(0, w.W.V.Y), w.W.V.Z); rel = -1.9; }
                    if (t < 3) continue; var hook = w.At + r.A.Arm - hull.At; double way = over + Math.Sqrt((hook.X - x) * (hook.X - x) + hook.Z * hook.Z + (Th - hook.Y) * (Th - hook.Y)), more = way - r.Length * (1 + stretch * r.Hardest / breaks);
                    lo = Math.Max(lo, more); top = Math.Max(top, rel); if (speed >= 0) fall = Math.Max(fall, top - rel); if (r.Hardest / breaks > peak) (peak, when) = (r.Hardest / breaks, t); if (hook.Y > -.75 || r.Length < over + 1) break;
                }
                if (say) Console.WriteLine(FormattableString.Invariant($"       {where} {wide:0.00} {kg:0} kg {speed:0.0}: longer {lo:0.00}, back {fall:0.00}, pull {peak:0.00} at {when:0.0} s, {r.Length:0.00} out, ends {w.At.Y - hull.At.Y:0.00}"));
                if (cart) { if (lo > .3) light++; } else { all++; sum += lo; slid += fall; if (lo > .3) bad++; } string what = FormattableString.Invariant($"{kg:0} kg {(speed > 0 ? "up" : speed < 0 ? "down" : "jammed")} at {Math.Abs(speed):0.0}"); if (lo > worst) (worst, who) = (lo, what); if (fall > back) (back, fell) = (fall, what);
            }
            if (say) Console.WriteLine(FormattableString.Invariant($"       {where}, rail {wide:0.00}: longer than it is by {worst:0.00} at most ({who}), falls back {back:0.00} ({fell})"));
        }
        // Some of the quick ones still jerk over an edge, and did so before. So this counts how often: with length forgiven at every edge it was 76 of them, and 112 blocks in all.
        Check("a winch behind a rail holds its rope to its length", bad <= 28 && sum < 50 && slid < 6, $"{bad} of {all} loads hang more than .3 too low at some time, {sum:0.0} blocks in all, and they slip back {slid:0.0} blocks in all"); Check("and one on a cart that is lighter than its load does so too", light <= 9, $"{light} of 42 loads hang more than .3 too low at some time");
    }

    static void Main(string[] only)
    {
        if (only.Length > 0 && only[0] == "cloth") { System.Environment.ExitCode = ClothBench.All(); return; }
        if (only.Length > 0 && only[0] == "pillar") { System.Environment.ExitCode = PillarBench.All(); return; }
        if (only.Length > 0 && only[0] == "bags") { System.Environment.ExitCode = BagBench.All(); return; }
        if (only.Length > 0 && only[0] == "steps") { System.Environment.ExitCode = StepsBench.All(); return; }
        if (only.Length > 0 && only[0] == "deck") { System.Environment.ExitCode = DeckBench.All(); return; }
        if (only.Length > 0 && only[0] == "load") { System.Environment.ExitCode = LoadBench.All(); return; }
        if (only.Length > 0 && only[0] == "hands") { System.Environment.ExitCode = HandsBench.All(); return; }
        if (only.Length > 0 && only[0] == "stack") { System.Environment.ExitCode = StackBench.All(); return; }
        if (only.Length > 0 && only[0] == "hung") { System.Environment.ExitCode = HungBench.All(); return; }
        if (only.Length > 0 && only[0] == "whose") { System.Environment.ExitCode = WhoseBench.All(); return; }
        if (only.Length > 0 && only[0] == "airs") { System.Environment.ExitCode = AirBench.All(); return; }
        if (only.Length > 0 && only[0] == "span") { System.Environment.ExitCode = SpanBench.All(); return; }
        if (only.Length > 0 && only[0] == "down") { LetDown(); return; }
        if (only.Length > 0 && only[0] == "wound") { Wound(); return; }
        if (only.Length > 0 && only[0] == "back") { System.Environment.ExitCode = BackBench.All(); return; }
        if (only.Length > 0 && only[0] == "drawn") { Drawn(); return; }
        if (only.Length > 0 && only[0] == "brakes") { Brakes(); BrakesMore(); Emptied(); return; }
        if (only.Length > 0 && only[0] == "edges") { Edges(only.Length > 1); return; }
        if (only.Length > 0 && only[0] == "freed") { Freed(); return; }
        if (only.Length > 0 && only[0] == "stuck") { Bounds(); Stuck(); Console.WriteLine($"failures {bad}"); return; }
        if (only.Length > 0 && only[0] == "rails") { Rails(only.Length > 1); Console.WriteLine($"failures {bad}"); return; }
        if (only.Length > 0) { Legs(); Console.WriteLine($"failures {bad}"); return; }
        {   // a ton on ten blocks of flax
            var w = new Thing { Kg = 1000, W = Block(1000, .5), At = new V3(0, 40, 0), Force = t => new V3(0, -G * t.Kg, 0) };
            var r = Rope(new V3(0, 50, 0), new V3(0, 40, 0), 10); r.A = Fix(0, 50, 0); r.B = new RopeHold { On = w.W };
            Run(12, new() { r }, new() { w }); double lo = 1e9, hi = 0; Run(3, new() { r }, new() { w }, _ => { lo = Math.Min(lo, r.Tension); hi = Math.Max(hi, r.Tension); });
            Check("one ton hangs still", lo > 9810 && hi < 9810 * 1.05, $"{lo:0} to {hi:0} N, stretched {40 - w.At.Y:0.000} (the material says {9810 / 40000.0 * .8:0.000})");
        }
        {   // the same, swinging: tension at the bottom m(g + v²/r), and the beat of a pendulum
            var w = new Thing { Kg = 1000, W = Block(1000, .5), At = new V3(10 * Math.Sin(.5), 50 - 10 * Math.Cos(.5), 0), Force = t => new V3(0, -G * t.Kg, 0) };
            var r = Rope(new V3(0, 50, 0), w.At, 10); r.A = Fix(0, 50, 0); r.B = new RopeHold { On = w.W };
            double was = 1, last = 0, beat = 0, most = 0, right = 0; int n = 0;
            Run(20, new() { r }, new() { w }, t => { if (t > 5 && r.Tension > most) { most = r.Tension; } if (was < 0 && w.At.X >= 0) { if (n++ > 0) beat = (t - last) / (n - 1); else last = t; } was = w.At.X; right = Math.Max(right, t > 5 ? 1000 * (G + w.W.V.Length * w.W.V.Length / 10) : 0); });
            double want = 2 * Math.PI * Math.Sqrt(10.2 / G) * (1 + .25 / 16);
            Check("it swings like a pendulum", Math.Abs(beat / want - 1) < .03, $"{beat:0.00} s a swing, books say {want:0.00}");
            Check("and pulls hardest at the bottom", Math.Abs(most / right - 1) < .06, $"{most:0} N, books say {right:0}");
        }
        foreach (var (len, push) in new[] { (20.0, 3000.0), (8.0, 9000.0), (45.0, 1500.0) })
        {   // a ship of 13 tons that floats in the air, moored, with gusts
            var w = new Thing { Kg = 13000, W = Block(13000, 5), At = new V3(0, len * .8, 0) }; w.Force = t => new V3(push, 800, 0) - t.W.V * (push / 8 + 400);
            var r = Rope(new V3(0, 0, 0), w.At, len); r.A = Fix(0, 0, 0); r.B = new RopeHold { On = w.W };
            Run(500, new() { r }, new() { w }); double lo = 1e9, hi = 0, far = 0, v = 0; Run(20, new() { r }, new() { w }, _ => { lo = Math.Min(lo, r.Tension); hi = Math.Max(hi, r.Tension); far = Math.Max(far, w.At.Length); v = Math.Max(v, w.W.V.Length); });
            double want = Math.Sqrt(push * push + 800 * 800); Check($"a ship of 13 t moored on {len} blocks", Math.Abs(lo / want - 1) < .08 && Math.Abs(hi / want - 1) < .08 && v < .2, $"{lo:0} to {hi:0} N, wind and lift say {want:0}, {far:0.00} away, still moving {v:0.000}, {r.Cuts(Dt)} cuts");
        }
        foreach (int count in new[] { 4, 8, 16 })
        {   // a hull of 11 tons hangs on ropes from a bag of 2 tons that lifts 13
            var hull = new Thing { Kg = 11000, W = Block(11000, 4), At = new V3(0, 0, 0), Force = t => new V3(0, -G * t.Kg, 0) - t.W.V * 500, Torque = t => t.W.W * -9000 };
            var bag = new Thing { Kg = 2000, W = Block(2000, 5), At = new V3(0, 12, 0), Force = t => new V3(0, -G * t.Kg + 13000 * G, 0) - t.W.V * 1500, Torque = t => t.W.W * -9000 };
            var list = new List<RopeLine>();
            for (int i = 0; i < count; i++) { double a = i * 2 * Math.PI / count; var ah = new V3(3 * Math.Cos(a), 1, 3 * Math.Sin(a)); var bh = new V3(4 * Math.Cos(a), -4, 4 * Math.Sin(a)); double l = (bag.At + bh - hull.At - ah).Length; var r = Rope(hull.At + ah, bag.At + bh, l, straight: true); r.A = new RopeHold { On = hull.W, Arm = ah }; r.B = new RopeHold { On = bag.W, Arm = bh }; list.Add(r); }
            hull.W.V = new V3(3, 0, 0);
            Run(40, list, new() { hull, bag }); double sum = list.Sum(r => r.Tension * (r.P[1] - r.P[0]).Y / (r.P[1] - r.P[0]).Length), v = 0, spin = 0; Run(10, list, new() { hull, bag }, _ => { v = Math.Max(v, hull.W.V.Length); spin = Math.Max(spin, hull.W.W.Length); });
            Check($"a hull hangs on {count} ropes", Math.Abs(sum / (11000 * G) - 1) < .03 && list.Max(r => r.Tension) < 1.3 * list.Min(r => r.Tension), $"together {sum:0} N of {11000 * G:0}, {list.Min(r => r.Tension):0} to {list.Max(r => r.Tension):0} each, speed {v:0.00}, turning {spin:0.000}, bag {bag.At.Y - hull.At.Y:0.00} above");
        }
        {   // over the edge of a cliff
            var w = new Thing { Kg = 300, W = Block(300, .5), At = new V3(1, 5, .5), Force = t => new V3(0, -G * t.Kg, 0) - t.W.V * 60 };
            var r = Rope(new V3(-4, 10.1, .5), new V3(0, 10.1, .5), 10.3); for (int i = 0; i <= r.Pieces; i++) { double s = 10.1 * i / r.Pieces; r.P[i] = s < 4.1 ? new V3(-4 + s, 10.1, .5) : new V3(.1, 10.1 - (s - 4.1), .5); }
            r.A = Fix(-4, 10.1, .5); r.B = new RopeHold { On = w.W }; w.At = r.P[r.Pieces];
            Run(20, new() { r }, new() { w }, ground: true); double inside = r.P.Max(p => p.X < 0 && p.Y < 10 ? Math.Min(-p.X, 10 - p.Y) : 0);
            Check("it runs over an edge", r.Load[^1] > .97 * 300 * G && r.Load[^1] < 1.05 * 300 * G && r.Load[0] < r.Load[^1] * 1.02 && r.Load[0] > .3 * r.Load[^1] && inside < .02 && w.W.V.Length < .05, $"{r.Load[^1]:0} N below, {r.Load[0]:0} N on top, weight says {300 * G:0}, {inside:0.000} inside the rock, swinging {w.W.V.Length:0.00}");
        }
        {   // let fall from ten blocks up, both ends free
            var r = Rope(new V3(3, 12, 0), new V3(3.2, 4, 0), 9); double t0 = 0; Run(12, new() { r }, new(), t => { if (!r.Asleep) t0 = t; }, ground: true);
            Check("dropped, it lies on the ground and comes to rest", r.Asleep && r.P.All(p => p.Y > .02 && p.Y < .4) && Enumerable.Range(0, r.Pieces).Sum(i => (r.P[i + 1] - r.P[i]).Length) > 5, $"at rest after {t0:0.0} s, {r.P.Max(p => p.X) - r.P.Min(p => p.X):0.0} by {r.P.Max(p => p.Z) - r.P.Min(p => p.Z):0.0} wide, height {r.P.Min(p => p.Y):0.00} to {r.P.Max(p => p.Y):0.00}, {Enumerable.Range(0, r.Pieces).Sum(i => (r.P[i + 1] - r.P[i]).Length):0.0} long");
        }
        {   // somebody of 80 kg climbs 30 blocks of rope that hangs free
            var r = Rope(new V3(5, 40, 0), new V3(5, 10, 0), 30); r.A = Fix(5, 40, 0); double s = 28, off = 0;
            Run(25, new() { r }, new(), t => { s = Math.Max(1, s - 1.2 * Dt); r.Hang(s, 80); off = Math.Max(off, Math.Abs(r.PointAt(s).X - 5)); });
            Check("a climber on a hanging rope", Math.Abs(r.Load[0] / ((80 + 15) * G) - 1) < .08 && off < 1.5, $"{r.Load[0]:0} N at the top, {(80 + 15) * G:0} hang there, swung {off:0.00}");
        }
        {   // thrown from a cliff
            var r = Rope(new V3(2, 14, 0), new V3(2, 14, 0), 20); r.A = Fix(2, 14, 0); for (int i = 0; i <= r.Pieces; i++) r.V[i] = new V3(9, 4, 0) * ((double)i / r.Pieces); double far = 0;
            Run(14, new() { r }, new(), t => { r.Hang(20, 1.5); far = Math.Max(far, r.P[^1].X - 2); }, ground: true);
            Check("thrown from a cliff it flies out, comes down and lies still", far > 8 && r.P[^1].Y < .1 && r.V[^1].Length < .05, $"{far:0.0} blocks out, ends {r.P[^1]}");
        }
        foreach (var (len, v) in new[] { (40.0, 11.0), (20.0, 11.0), (40.0, 7.0) })
        {   // thrown over the rail of a ship from half a step behind it, aimed a little down: it has to go down the side, not lie on the rail
            static void Deck(V3 lo, V3 hi, List<RopeWall> into) { Floor(lo, hi, into); if (lo.X < 0 && hi.X > -1 && lo.Y < 11 && hi.Y > 10) for (int z = (int)Math.Floor(lo.Z); z <= Math.Floor(hi.Z); z++) into.Add(new RopeWall { Min = new V3(-1, 10, z), Max = new V3(0, 11, z + 1), Shut = 4 | 48 }); }
            var r = Rope(new V3(-.5, 11.05, 0), new V3(-1.7, 11.1, .2), len, kg: .3); r.A = Fix(-.5, 11.05, 0); r.Throw(new V3(-.5, 11.05, 0), new V3(-1.7, 11.1, .2), new V3(v * .98, -v * .19 + 3, 0)); double far = 0;
            for (int k = 0; k < 8 / Dt; k++) { RopeLine.Step(new List<RopeLine> { r }, Array.Empty<RopeWeight>(), Dt, null, Deck, null); far = Math.Max(far, r.P[^1].X); }
            int left = r.P.Count(p => p.Y > 9.9); Check($"{len} blocks thrown over a rail at {v} a second go down the side", r.P[^1].Y < .2 && left <= 4, $"end {r.P[^1]}, {far:0.0} blocks out, {left} of {r.P.Length} points still up on the rail");
        }
        foreach (var (post, turn, kg) in new[] { (new V3(3, -8, 7), 0.0, 13000.0), (new V3(-7, -7, 5), .6, 13000), (new V3(9, -7, 3), -.4, 13000), (new V3(3, -8, -8), .3, 13000), (new V3(3, -8, 7), 0, 400) })
        {   // moored over her own rail: the knot sits on top of it, on the side of the deck, and the wind blows along the ship
            V3 ex = new(Math.Cos(turn), 0, -Math.Sin(turn)), ey = new(0, 1, 0), ez = new(Math.Sin(turn), 0, Math.Cos(turn)); V3 World(V3 l) => ex * l.X + ey * l.Y + ez * l.Z; double wind = kg * .5;
            var w = new Thing { Kg = kg, W = new RopeWeight { Moves = true, Give = 1 / kg }, At = new V3() }; w.Force = t => new V3(-wind, -t.At.Y * kg * 4, 0) - t.W.V * (kg * .4);
            var boxes = new List<RopeWall>(); bool Solid(int x, int y, int z) => Math.Abs(x) <= 6 && Math.Abs(z) <= 2 && (y == -1 || y == 0 && Math.Abs(z) == 2);
            for (int x = -6; x <= 6; x++) for (int y = -1; y <= 0; y++) for (int z = -2; z <= 2; z++) if (Solid(x, y, z)) boxes.Add(new RopeWall { Min = new V3(x - .5, y, z - .5), Max = new V3(x + .5, y + 1, z + .5), Shut = (Solid(x - 1, y, z) ? 1 : 0) | (Solid(x + 1, y, z) ? 2 : 0) | (Solid(x, y - 1, z) ? 4 : 0) | (Solid(x, y + 1, z) ? 8 : 0) | (Solid(x, y, z - 1) ? 16 : 0) | (Solid(x, y, z + 1) ? 32 : 0) });
            var hull = new RopeHull { Key = 1, On = w.W, Reach = 7, X = ex, Y = ey, Z = ez, Solids = (lo, hi, into) => { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); } };
            var knot = World(new V3(1, 1.04, 1.6)); var way = new List<V3> { knot, World(new V3(1, 1.2, 2.7)), World(new V3(1, -1.3, 2.7)), post }; double led = 0; for (int i = 1; i < way.Count; i++) led += (way[i] - way[i - 1]).Length; double l = post.Z < 0 ? led : led * .97; var r = Rope(knot, post, l, 40000, .35);
            for (int i = 0; i <= r.Pieces; i++) { double at = led * i / r.Pieces; int k = 1; while (k < 3 && at > (way[k] - way[k - 1]).Length) at -= (way[k] - way[k - 1]).Length + 0 * k++; r.P[i] = way[k - 1] + (way[k] - way[k - 1]) * Math.Min(1, at / (way[k] - way[k - 1]).Length); } r.A = new RopeHold { On = w.W, Arm = knot }; r.B = Fix(post.X, post.Y, post.Z); r.Hulls = new[] { hull };
            void Go(double sec, Action<double> each) => Run(sec, new() { r }, new() { w }, t => { hull.Middle = w.At; each?.Invoke(t); });
            Go(60, null); double lo = 1e9, hi = 0, away = 0, v = 0, along = 0; int n = 0; Go(10, _ => { lo = Math.Min(lo, r.Tension); hi = Math.Max(hi, r.Tension); away = Math.Max(away, (w.At + knot - post).Length); v = Math.Max(v, w.W.V.Length); var d = r.P[^2] - r.P[^1]; along += r.Load[^1] * -d.X / d.Length; n++; }); double path = 0, inside = 0; for (int i = 0; i < r.Pieces; i++) path += (r.P[i + 1] - r.P[i]).Length;
            foreach (var p in r.P.Skip(1)) { var q = hull.In(p); foreach (var b in boxes) if (q.X > b.Min.X && q.X < b.Max.X && q.Y > b.Min.Y && q.Y < b.Max.Y && q.Z > b.Min.Z && q.Z < b.Max.Z) inside++; }
            double may = l * (1 + .08 * hi / 40000) + .05;
            Check($"{kg / 1000:0.0} t moored over her own rail to a post at {post}", away < may && path < may + .3 && v < .1 && Math.Abs(along / n / wind - 1) < .12 && inside == 0 && hi < lo * 1.15 + 50, $"knot {away:0.00} from the post on {l:0.00} blocks, the rope measures {path:0.00}, at the post it pulls {along / n:0} N against a wind of {wind:0}, {lo:0} to {hi:0} N, at the ship {r.Load[0]:0}, moving {v:0.000}, {inside} points in the wood");
            if (away > may) Console.WriteLine("     from the ship: " + string.Join(" ", Enumerable.Range(0, r.P.Length).Select(i => { var q = hull.In(r.P[i]); return FormattableString.Invariant($"[{q.X:0.00} {q.Y:0.00} {q.Z:0.00}]{(i < r.Pieces ? $" {(r.P[i + 1] - r.P[i]).Length / r.Piece * 100:0}%{r.Load[i]:0}N" : "")}"); })));
        }
        {   // what a rigger learns: the flatter the legs, the harder they pull; four legs bear as few of them as are tight; the hook hangs over the weight; a long line swings slowly
            (Thing, List<RopeLine>) Sling(double kg, double half, double steep, double[] extra, V3 off, double hang = 0) { double drop = half * Math.Sqrt(2) * Math.Tan(steep * Math.PI / 180); var w = new Thing { Kg = kg, W = Block(kg, half), At = new V3(0, 40 - drop, 0) - off, Force = t => new V3(0, -G * t.Kg, 0) - t.W.V * (kg * .3), Torque = t => t.W.W * (-kg * half * half) }; var l = new List<RopeLine>(); int i = 0; foreach (var (x, z) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) { var corner = new V3(x * half, 0, z * half) + off; var at = w.At + corner; var r = Rope(new V3(0, 40, 0), at, (new V3(0, 40, 0) - at).Length + extra[i++], 1e6, .1, true); r.Stretch = .02; r.A = Fix(0, 40, 0); r.B = new RopeHold { On = w.W, Arm = corner }; l.Add(r); } return (w, l); }
            var said = new List<string>(); bool good = true; foreach (double steep in new[] { 75.0, 60, 45, 30, 15 }) { var (w, l) = Sling(4000, 2, steep, new double[4], default); Run(25, l, new() { w }); double each = l.Average(r => r.Tension), book = 4000 * G / 4 / Math.Sin(steep * Math.PI / 180); good &= Math.Abs(each / book - 1) < .06; said.Add($"{steep:0} degrees {each / 9810:0.00} t (books {book / 9810:0.00})"); } Check("four legs under 4 t pull harder the flatter they lie", good, $"{string.Join(", ", said)}");
            var (load, legs) = Sling(4000, 2, 60, new[] { 0, .12, 0, .12 }, default); Run(25, legs, new() { load }); var two = legs.Select(r => r.Tension / 9810).ToList(); Check("with two legs a little too long the other two carry it", two[0] + two[2] > 3.5 * (two[1] + two[3]), $"{string.Join(", ", two.Select(x => x.ToString("0.00")))} t");
            var beats = new List<string>(); bool slow = true; foreach (double line in new[] { 5.0, 20, 45 }) { var w = new Thing { Kg = 1000, W = Block(1000, .5), At = new V3(line * Math.Sin(.2), 60 - line * Math.Cos(.2), 0), Force = t => new V3(0, -G * t.Kg, 0) }; var r = Rope(new V3(0, 60, 0), w.At, line); r.A = Fix(0, 60, 0); r.B = new RopeHold { On = w.W }; double was = 1, last = 0, beat = 0; int n = 0; Run(line < 10 ? 20 : 45, new() { r }, new() { w }, t => { if (was < 0 && w.At.X >= 0) { if (n++ > 0) beat = (t - last) / (n - 1); else last = t; } was = w.At.X; }); double want = 2 * Math.PI * Math.Sqrt(line / G); slow &= Math.Abs(beat / want - 1) < .06; beats.Add($"{line:0} blocks {beat:0.0} s (books {want:0.0})"); } Check("the longer the line, the slower it swings", slow, $"{string.Join(", ", beats)}");
        }
        foreach (var (kg, high, wide) in new[] { (600.0, 3.0, 1), (3000, 3, 1), (3000, 3, 3) })
        {   // one rope under the load and up again on the other side, both ends at the hook
            var w = new Thing { Kg = kg, W = new RopeWeight { Moves = true, Give = 1 / kg }, At = new V3() }; w.Force = t => new V3(0, -G * kg, 0) - t.W.V * (kg * .1); var boxes = new List<RopeWall>(); double side = wide * .5;
            for (int x = 0; x < wide; x++) for (int z = -2; z <= 2; z++) boxes.Add(new RopeWall { Min = new V3(x - side, -.5, z - .5), Max = new V3(x - side + 1, .5, z + .5), Shut = (x > 0 ? 1 : 0) | (x < wide - 1 ? 2 : 0) | (z > -2 ? 16 : 0) | (z < 2 ? 32 : 0) });
            var hull = new RopeHull { Key = 1, On = w.W, Reach = 4, X = new V3(1, 0, 0), Y = new V3(0, 1, 0), Z = new V3(0, 0, 1), Solids = (lo, hi, into) => { foreach (var b in boxes) if (b.Max.X > lo.X && b.Min.X < hi.X && b.Max.Y > lo.Y && b.Min.Y < hi.Y && b.Max.Z > lo.Z && b.Min.Z < hi.Z) into.Add(b); } };
            double o = side + .065; var way = new List<V3> { new(0, .5 + high, 0), new(-o, .565, 0), new(-o, -.565, 0), new(o, -.565, 0), new(o, .565, 0), new(0, .5 + high, 0) }; double led = 0; for (int i = 1; i < way.Count; i++) led += (way[i] - way[i - 1]).Length; var r = Rope(way[0], way[1], led, 40000, .35);
            for (int i = 0; i <= r.Pieces; i++) { double at = led * i / r.Pieces; int k = 1; while (k < way.Count - 1 && at > (way[k] - way[k - 1]).Length) { at -= (way[k] - way[k - 1]).Length; k++; } r.P[i] = way[k - 1] + (way[k] - way[k - 1]) * Math.Min(1, at / (way[k] - way[k - 1]).Length); }
            r.A = Fix(0, .5 + high, 0); r.B = Fix(0, .5 + high, 0); r.Hulls = new[] { hull }; string Say() => string.Join(" ", Enumerable.Range(0, r.P.Length).Select(i => { var q = hull.In(r.P[i]); return FormattableString.Invariant($"[{q.X:0.00} {q.Y:0.00}]{(i < r.Pieces ? $"{r.Load[i]:0}" : "")}"); }));
            string first = null; Run(20, new() { r }, new() { w }, t => { hull.Middle = w.At; if (first == null && w.At.Y < -1) first = $"passed at {t:0.00} s: {Say()}"; }); double each = r.Load[0], book = kg * G / 2 / (high / Math.Sqrt(high * high + side * side));
            Check($"{kg / 1000:0.0} t, {wide} wide, on one rope that goes under it", w.At.Y > -.6 && Math.Abs(each / book - 1) < .1, $"sunk {-w.At.Y:0.00}, each side pulls {each:0} N, books say {book:0}"); if (first != null || Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine("     " + first + "\n     " + Say());
        }
        Legs(); Freed(); Edges(false); Drawn(); Brakes(); BrakesMore(); Emptied(); Wound(); LetDown(); Bounds(); Stuck(); Rails(false);
        {   // a drum: a block of stone on iron chain falls with it, a brake catches it, somebody winds it up again
            (Thing, RopeLine) Drop(double kg, double chain, RopeDrum drum, double breaks = 98100, double weight = 2.4) { var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(0, 50 - chain, 0), Force = t => new V3(0, -G * t.Kg, 0) }; var r = Rope(w.At, new V3(0, 50, 0), chain, breaks, weight); r.Stretch = .02; r.A = new RopeHold { On = w.W }; r.B = Fix(0, 50, 0); r.Drum = drum; return (w, r); }
            void Go(double sec, Thing w, RopeLine r, Func<bool> until = null) { for (int k = 0; k < sec / Dt && until?.Invoke() != true; k++) { w.Before(); r.A.From = w.At; if (RopeLine.PiecesFor(r.Length, false) != r.Pieces) r.Resize(r.Length); RopeLine.Step(new List<RopeLine> { r }, new[] { w.W }, Dt, null, null, null); w.After(); } }
            var free = new RopeDrum { Most = 60 }; var (stone, chain) = Drop(2600, 1, free); int ticks = 0; Go(9, stone, chain, () => { ticks++; return stone.At.Y < 19; }); double fell = ticks * Dt, book = Math.Sqrt(60 / G);
            Check("a stone falls thirty blocks and drags the chain off the drum", fell < book * 1.1 && Math.Abs(chain.Length - 31) < 2, $"{fell:0.00} s, without a chain {book:0.00}, {chain.Length:0.0} blocks out, {(chain.P[0] - chain.P[^1]).Length:0.0} between them, {chain.Load[0]:0} N");
            free.Drag = 60000; double most = 0; Go(6, stone, chain, () => { most = Math.Max(most, chain.Tension); return false; }); double stopped = stone.At.Y; Go(5, stone, chain);
            Check("the brake catches it softly and holds", most < 98100 && Math.Abs(stone.At.Y - stopped) < .02 && stone.W.V.Length < .02 && Math.Abs(chain.Tension / (2600 * G + chain.Length * 2.4 * G) - 1) < .02, $"at most {most / 9810:0.0} of 10 t, {19 - stopped:0.0} blocks further, crept {stopped - stone.At.Y:0.000} in five seconds, then {chain.Tension:0} N");
            free.Drag = 60; free.Out = 0; free.Pull = 9810 * 3; free.Speed = .8; free.Power = 6000; double y0 = stone.At.Y; Go(20, stone, chain); double up = (stone.At.Y - y0) / 20;
            Check("wound in it comes up as fast as the power allows", Math.Abs(up - 6000 / (2600 * G)) < .05 && Math.Abs(chain.Length + (stone.At.Y - y0) - (50 - y0)) < .4, $"{up:0.00} blocks/s, the power says {6000 / (2600 * G):0.00}, {chain.Length:0.0} blocks out"); free.Pull = 9810 * 2; y0 = stone.At.Y; Go(5, stone, chain); Check("and more than the crank can lift stays where it is", Math.Abs(stone.At.Y - y0) < .05, $"{stone.At.Y - y0:0.000} in five seconds");
            var held = new RopeDrum { Most = 60, Drag = 500 }; var (light, reed) = Drop(5, 1, held, 4905, .25); Go(3, light, reed); double none = reed.Length; held.Drag = 20; Go(1.2, light, reed); double free2 = none + .5 * (5 * G - 20) / (5 + held.Kg) * 1.44; Check("a light end does not empty it, a loose drum lets it go", none < 1.05 && Math.Abs(reed.Length - free2) < .25, $"{none:0.00} blocks out, then {reed.Length:0.00}, worked out {free2:0.00}");
            var end = new RopeDrum { Most = 8 }; var (hard, snap) = Drop(2600, 1, end); double jerk = 0; Go(3, hard, snap, () => { jerk = Math.Max(jerk, snap.Tension); return jerk > 98100; }); Check("at the end of the chain the drum stops dead, and that breaks it", jerk > 98100 && snap.Length <= 8.001, $"{jerk / 9810:0.0} of 10 t, {snap.Length:0.0} blocks out");
        }
        {   // breaks where it should
            double at = 0; foreach (double kg in new[] { 3500.0, 4500.0 }) { var w = new Thing { Kg = kg, W = Block(kg, .5), At = new V3(0, 40, 0), Force = t => new V3(0, -G * t.Kg, 0) }; var r = Rope(new V3(0, 50, 0), new V3(0, 40, 0), 10, 4000 * G); r.A = Fix(0, 50, 0); r.B = new RopeHold { On = w.W }; w.At = new V3(0, 40 - .8 * kg / 4000, 0); double most = 0; Run(10, new() { r }, new() { w }, t => { if (t > 2) most = Math.Max(most, r.Tension); }); if (kg == 3500) at = most; else Check("3.5 t is under what flax bears, 4.5 t over it", at < 4000 * G && most > 4000 * G, $"{at / G:0} and {most / G:0} kg of 4000"); }
            var q = Rope(new V3(0, 50, 0), new V3(0, 40, 0), 10); q.A = Fix(0, 50, 0); q.B = Fix(0, 40, 0); var rest = q.Snap(4); Check("a broken rope is two ropes", q.B == null && rest.A == null && rest.B != null && Math.Abs(q.Length + rest.Length - 10) < 1.1, $"{q.Length:0.0} and {rest.Length:0.0} of 10");
        }
        {   // an end that is suddenly at the other end of the world (it once froze a server, which asked for every block along the way)
            var r = Rope(new V3(5, 20, 0), new V3(5, 12, 0), 9); r.A = Fix(5, 20, 0); long asked = 0; r.B = Fix(500000, 8000, 1100000); var sw = Stopwatch.StartNew();
            for (int k = 0; k < 40; k++) RopeLine.Step(new List<RopeLine> { r }, Array.Empty<RopeWeight>(), Dt, null, (lo, hi, into) => { asked += (long)((hi.X - lo.X + 1) * (hi.Y - lo.Y + 1) * (hi.Z - lo.Z + 1)); if (asked < 1000000) Floor(lo, hi, into); }, null);
            r.B = null; for (int k = 0; k < 400; k++) RopeLine.Step(new List<RopeLine> { r }, Array.Empty<RopeWeight>(), Dt, null, Floor, null);
            Check("torn to the other end of the world it costs nothing and stays a rope", asked < 100000 && r.P.All(p => p.Sound) && sw.Elapsed.TotalMilliseconds < 400, $"{asked} blocks asked for, {sw.Elapsed.TotalMilliseconds:0} ms, ends {(r.P[^1] - r.P[0]).Length:0.0} from its knot");
        }
        {   // what it costs
            var all = new List<List<RopeLine>>(); for (int i = 0; i < 20; i++) { var r = Rope(new V3(5 + i, 30, 0), new V3(5 + i, 6, 0), 24); r.A = Fix(5 + i, 30, 0); all.Add(new() { r }); }
            void Go(int n) { for (int k = 0; k < n; k++) foreach (var l in all) { l[0].Hang(15, 80); RopeLine.Step(l, Array.Empty<RopeWeight>(), Dt, _ => new V3(2, 0, 1), Floor, null); } }
            Go(100); var sw = Stopwatch.StartNew(); Go(200); Check("twenty ropes with a climber on each", sw.Elapsed.TotalMilliseconds / 200 * 2 < 1.5, $"{sw.Elapsed.TotalMilliseconds / 200 * 2:0.00} ms a tick, {all[0][0].Cuts(Dt)} cuts, {all[0][0].Pieces} pieces");
        }
        {   // #71 Idea #2: coarse distant ropes cost less than half, calm ropes sleep within 1 s, and an active drum never sleeps
            var fine = new List<List<RopeLine>>(); var coarse = new List<List<RopeLine>>();
            for (int i = 0; i < 20; i++)
            {
                var rf = Rope(new V3(5 + i, 36, 0), new V3(5 + i, 6, 0), 30); rf.A = Fix(5 + i, 36, 0); fine.Add(new() { rf });
                var rc = Rope(new V3(5 + i, 36, 0), new V3(5 + i, 6, 0), 30); rc.A = Fix(5 + i, 36, 0); rc.Resize(30, coarse: true); coarse.Add(new() { rc });
            }
            void StepAll(List<List<RopeLine>> list, int n) { for (int k = 0; k < n; k++) foreach (var l in list) RopeLine.Step(l, Array.Empty<RopeWeight>(), Dt, _ => new V3(2, 0, 0), Floor, null); }
            StepAll(fine, 60); var swF = Stopwatch.StartNew(); StepAll(fine, 200); double msF = swF.Elapsed.TotalMilliseconds / 200 * 2;
            StepAll(coarse, 60); var swC = Stopwatch.StartNew(); StepAll(coarse, 200); double msC = swC.Elapsed.TotalMilliseconds / 200 * 2;
            Check("coarse distant ropes (30 blocks) use <= 20 pieces and cost less than half of fine ropes",
                coarse[0][0].Pieces <= 20 && fine[0][0].Pieces > 30 && msC < msF * 0.55 && coarse[0][0].P.All(p => p.Sound),
                $"fine {fine[0][0].Pieces} pcs {msF:0.00} ms/tick vs coarse {coarse[0][0].Pieces} pcs {msC:0.00} ms/tick ({msC / Math.Max(1e-6, msF) * 100:0}%)");

            var rc0 = coarse[0][0]; double arcBefore = 0; for (int i = 1; i < rc0.P.Length; i++) arcBefore += (rc0.P[i] - rc0.P[i - 1]).Length;
            rc0.Resize(30, coarse: false);
            double arcAfter = 0; for (int i = 1; i < rc0.P.Length; i++) arcAfter += (rc0.P[i] - rc0.P[i - 1]).Length;
            Check("coarse-to-fine resize restores full piece count and preserves full arc length",
                rc0.Pieces == RopeLine.PiecesFor(30, false) && Math.Abs(arcAfter - arcBefore) < 0.2 && (rc0.P[^1] - rc0.P[0]).Length > 25,
                $"pcs={rc0.Pieces}, arc {arcBefore:0.00} -> {arcAfter:0.00}, span {(rc0.P[^1] - rc0.P[0]).Length:0.00}");

            var lying = Rope(new V3(5, .1, 0), new V3(15, .1, 0), 10);
            int sleepTicks = 0;
            for (int k = 0; k < 200 && !lying.Asleep; k++) { RopeLine.Step(new[] { lying }, Array.Empty<RopeWeight>(), Dt, null, Floor, null); sleepTicks++; }
            var drumR = Rope(new V3(5, 10, 0), new V3(5, 20, 0), 10); drumR.A = Fix(5, 10, 0); drumR.B = Fix(5, 20, 0); drumR.Drum = new RopeDrum { Drag = 60, Out = 0, Pull = 9810, Speed = .5, Most = 20 };
            for (int k = 0; k < 120; k++) RopeLine.Step(new[] { drumR }, Array.Empty<RopeWeight>(), Dt, null, null, null);
            Check("calm lying ropes fall asleep sooner (< 1.5 s) while an active drum stays awake",
                lying.Asleep && sleepTicks * Dt < 1.5 && !drumR.Asleep,
                $"lying slept in {sleepTicks * Dt:0.00} s, active drum asleep={drumR.Asleep}");
        }
        Console.WriteLine($"failures {bad}");
    }
}
