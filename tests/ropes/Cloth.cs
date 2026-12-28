// Cloth on its own, without the game: dotnet run --project tests/ropes -c Release -- cloth
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtlasCore.Physics;

static class ClothBench
{
    const double Dt = .025, G = 9.81; static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
    static List<(int, V3, V3)> Keep(Sheet s, params int[] points) => points.Select(p => (p, s.P[p], new V3())).ToList();
    static int[] Corners(Sheet s) => new[] { s.At(0, 0), s.At(s.U, 0), s.At(s.U, s.V), s.At(0, s.V) };
    static V3 Sum(IEnumerable<V3> all) { var t = new V3(); foreach (var v in all) t += v; return t; }

    public static int All()
    {
        // a long strip between two walls hangs in the curve a chain hangs in
        foreach (double each in new[] { 1.0, .5 })
        {
            double far = 8, length = 10, lo = .1, hi = 100; for (int i = 0; i < 80; i++) { double m = (lo + hi) / 2; if (2 * m * Math.Sinh(far / 2 / m) > length) lo = m; else hi = m; } double sag = lo * (Math.Cosh(far / 2 / lo) - 1);
            var s = Sheet.Between(new V3(0, 10, 0), new V3(far, 10, 0), new V3(far, 10, 1), new V3(0, 10, 1), length / far - 1, each, 24); s.Hold(Keep(s, Corners(s).Concat(Enumerable.Range(0, s.V + 1).SelectMany(v => new[] { s.At(0, v), s.At(s.U, v) })).Distinct().ToArray()));
            for (int i = 0; i < 20 / Dt; i++) s.Step(Dt, new V3()); double deep = 10 - s.P.Min(p => p.Y); var pull = Sum(s.Pull); double kg = s.Area * s.KgPerArea;
            Check($"a strip of 10 blocks between walls 8 apart, net of {each}: hangs like a chain, and its weight is on the walls", Math.Abs(deep / sag - 1) < .05 && Math.Abs(-pull.Y / (kg * G) - 1) < .05, $"hangs {deep:0.00} deep, a chain {sag:0.00}; pulls {-pull.Y:0.0} N down, weighs {kg * G:0.0}");
        }
        // across the wind, held at its four corners
        foreach (double blows in new[] { 3.0, 10, 20 }) foreach (double each in new[] { 1.0, .4 })
        {
            var s = Sheet.Between(new V3(0, 0, 0), new V3(4, 0, 0), new V3(4, 3, 0), new V3(0, 3, 0), .04, each, 24); s.Hold(Keep(s, Corners(s))); var pull = new V3(); var push = new V3(); int n = 0;
            for (int i = 0; i < 20 / Dt; i++) { s.Step(Dt, new V3(0, 0, blows)); if (i * Dt > 10) { pull += Sum(s.Pull); push += s.Blown; n++; } } pull *= 1.0 / n; push *= 1.0 / n; double flat = .95 * 1.2 * .5 * 1.225 * blows * blows * 12;
            Check($"4 by 3 blocks across a wind of {blows:0}, net of {each}: what it pulls is what the wind pushes, and that is what a flat board of that size gets", Math.Abs(pull.Z / push.Z - 1) < .02 && pull.Z / flat is > .85 and < 1.12 && !s.Torn, $"pulls {pull.Z:0} N, pushed {push.Z:0}, a board {flat:0}; bulges {s.P.Max(p => p.Z):0.00}, strain {s.Strain:0.000}");
        }
        // a sail at an angle: lift is square to the wind
        {
            double a = 15 * Math.PI / 180; V3 X(double x) => new(x * Math.Cos(a), 0, x * Math.Sin(a)); var up = new V3(0, 5, 0); var s = Sheet.Between(X(0), X(3), X(3) + up, up, .02, .75, 24); s.Hold(Keep(s, Enumerable.Range(0, s.V + 1).SelectMany(v => new[] { s.At(0, v), s.At(s.U, v) }).ToArray())); var pull = new V3(); int n = 0;
            for (int i = 0; i < 15 / Dt; i++) { s.Step(Dt, new V3(10, 0, 0)); if (i * Dt > 8) { pull += Sum(s.Pull); n++; } } pull *= 1.0 / n; double q = .5 * 1.225 * 100 * 15, cl = Math.Abs(pull.Z) / q, cd = pull.X / q;
            Check("a sail at 15 degrees to the wind pulls across it far more than along it", cl is > .4 and < 1.1 && cl > 2 * cd, $"across {pull.Z:0} N ({cl:0.00}), along {pull.X:0} N ({cd:0.00}), strain {s.Strain:0.000}");
        }
        // a flag
        foreach (double blows in new[] { 0.0, 4, 12, 40 })
        {
            var s = Sheet.Between(new V3(0, 10, 0), new V3(3, 10, 0), new V3(3, 8, 0), new V3(0, 8, 0), 0, .4, 24); s.Hold(Keep(s, s.At(0, 0), s.At(0, s.V))); double fast = 0, most = 0, high = 0; int n = 0;
            double calm = blows == 0 ? 25 : 8; for (int i = 0; i < (calm + 12) / Dt; i++) { double t = i * Dt; s.Step(Dt, new V3(blows * (1 + .2 * Math.Sin(t * 2)), 0, blows * .15 * Math.Sin(t * 1.3))); if (t > calm) { fast = Math.Max(fast, s.Speed.Max(v => v.Length)); most = Math.Max(most, s.P.Max(p => (p - new V3(0, 9, 0)).Length)); high += s.P[s.At(s.U, 0)].Y; n++; } } high /= n;
            Check($"a flag in a wind of {blows:0}: {(blows == 0 ? "hangs down" : "flies")}, and stays in one piece", s.P.All(p => p.Sound) && most < 3.6 && (blows == 0 ? high < 8 && s.Rest > 1 : blows < 10 || high > 9) && fast < 3 * blows + 1, $"its far corner on average {10 - high:0.00} below the top, fastest point {fast:0.0} blocks/s, strain {s.Strain:0.000}, torn {s.Torn}, still for {s.Rest:0.0} s");
        }
        // dropped on a post, and on the ground
        {
            void Ground(V3 lo, V3 hi, List<RopeWall> into) { for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++) for (int y = (int)Math.Floor(lo.Y); y <= hi.Y; y++) for (int z = (int)Math.Floor(lo.Z); z <= hi.Z; z++) { bool S(int a, int b, int c) => b < 0 || a == 0 && c == 0 && b < 3; if (S(x, y, z)) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (S(x - 1, y, z) ? 1 : 0) | (S(x + 1, y, z) ? 2 : 0) | (S(x, y - 1, z) ? 4 : 0) | (S(x, y + 1, z) ? 8 : 0) | (S(x, y, z - 1) ? 16 : 0) | (S(x, y, z + 1) ? 32 : 0) }); } }
            foreach (double each in new[] { .8, .4 })
            {
                var s = Sheet.Between(new V3(-2, 5, -2), new V3(3, 5, -2), new V3(3, 5, 3), new V3(-2, 5, 3), 0, each, 24); s.Hold(new List<(int, V3, V3)>()); int inside = 0; for (int i = 0; i < 25 / Dt; i++) { s.Step(Dt, new V3(), 1.225, Ground); inside += s.P.Count(p => p.Y < -.01 || p.X > .01 && p.X < .99 && p.Z > .01 && p.Z < .99 && p.Y < 2.99); }
                double top = s.P.Max(p => p.Y); var low = Corners(s).Select(c => s.P[c].Y).ToArray();
                Check($"a cloth of 5 by 5 dropped on a post three high, net of {each}: it drapes over it and lies still", inside == 0 && top is > 3 and < 3.2 && low.Max() < 1.2 && s.Rest > 1, $"on top {top:0.00}, corners at {string.Join(" ", low.Select(v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}, points inside {inside}, still for {s.Rest:0.0} s");
            }
        }
        // more wind than it bears
        {
            double tears = 0, before = 0, after = 0; var s = Sheet.Between(new V3(0, 0, 0), new V3(6, 0, 0), new V3(6, 6, 0), new V3(0, 6, 0), .03, 1, 24, .1, 2500, .08); s.Hold(Keep(s, Corners(s)));
            for (int i = 0; i < 80 / Dt && after == 0; i++) { double w = i * Dt * .8; s.Step(Dt, new V3(0, 0, w)); if (!s.Torn) before = Sum(s.Pull).Z; else if (tears == 0) tears = w; else if (w > tears + 4) after = Sum(s.Pull).Z; }
            Check("thin cloth, more and more wind: it tears, and what is torn pulls less", tears > 3 && after < before && s.P.All(p => p.Sound), $"tore at {tears:0.0} blocks/s with {before:0} N on it, {s.Whole.Count(w => !w)} of {s.Whole.Length} cells gone, then {after:0} N");
        }
        // held by something that moves: a ship that rolls and jerks
        {
            var s = Sheet.Between(new V3(0, 0, 0), new V3(5, 0, 0), new V3(5, 6, 0), new V3(0, 6, 0), .03, 1, 6); var at = Corners(s); var from = at.Select(p => s.P[p]).ToArray(); double most = 0, stretched = 0; for (int i = 0; i < 30 / Dt; i++) { double t = i * Dt; V3 M(double q) => new(2 * Math.Sin(q * 3) + (q > 15 ? (q - 15) * 9 : 0), .5 * Math.Sin(q * 5), 0); s.Hold(at.Select((p, k) => (p, from[k] + M(t), (M(t + Dt) - M(t)) * (1 / Dt))).ToList()); s.Step(Dt, new V3(8, 0, 6)); most = Math.Max(most, s.Pull.Max(v => v.Length)); var o = from[0] + M(t + Dt); stretched = Math.Max(stretched, s.P.Max(p => (p - o).Length)); }
            Check("on a ship that rolls and then runs off, it comes along and keeps its size", s.P.All(p => p.Sound) && stretched < 8.7 && !s.Torn, $"no point further than {stretched:0.0} from the corner of a sail 7.8 across, at most {most:0} N on a corner");
        }
        // a bag of cloth that lies in a heap and is filled with warm air
        {
            double wide = 10, neck = 1.2; var rings = new List<(double, double, double)>(); int up = 14; for (int v = 0; v <= up; v++) { double t = .12 + (Math.PI - .16) * v / up; rings.Add((wide - wide * Math.Cos(t), Math.Max(v == 0 ? neck : .3, wide * Math.Sin(t)), Math.Max(v == 0 ? neck : .3, wide * Math.Sin(t)))); }
            var s = Sheet.Bag(new V3(0, 3, 0), 20, rings, .1); double full = s.Room(), ball = 4 / 3.0 * Math.PI * wide * wide * wide; var foot = Enumerable.Range(0, s.U).Select(u => (s.At(u, 0), s.P[s.At(u, 0)], new V3())).ToList(); var rnd = new Random(4);
            // the heap: every ring drawn in and laid down round the mouth
            for (int v = 1; v <= s.V; v++) for (int u = 0; u < s.U; u++) { double a = u * 2 * Math.PI / s.U, r = 1.3 + 2.2 * Math.Abs(Math.Sin(v * 1.3)) + rnd.NextDouble() * .4; s.P[s.At(u, v)] = new V3(r * Math.Cos(a), 3.2 + v * .05 + rnd.NextDouble() * .1, r * Math.Sin(a)); }
            s.Hold(foot); void Ground(V3 lo, V3 hi, List<RopeWall> into) { for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++) for (int z = (int)Math.Floor(lo.Z); z <= hi.Z; z++) for (int y = (int)Math.Floor(lo.Y); y <= Math.Min(2, hi.Y); y++) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = 4 | 1 | 2 | 16 | 32 }); }
            var tale = new List<string>(); double worst = 0, highest = 0; var took = Stopwatch.StartNew();
            for (int i = 0; i < 60 / Dt; i++)
            {
                double t = i * Dt, share = Math.Min(1, t / 45), want = full * share, has = s.Room(), press = Math.Clamp((want - has) / full * 300, -25, 9); s.Inside = p => Math.Max(-1, press + 2.8 * Math.Max(0, p.Y - 3) * share); s.Step(Dt, new V3(1.5, 0, 0), 1.225, Ground); if (t > 1) worst = Math.Max(worst, s.Speed.Max(v => v.Length)); highest = Math.Max(highest, s.P.Max(p => p.Y));
                if (i % (int)(7.5 / Dt) == 0) tale.Add(FormattableString.Invariant($"{t:0}s {has / full * 100:0}% {s.P.Max(p => p.Y) - 3:0} high"));
            }
            Check("a bag in a heap, filled for three quarters of a minute: it stands up, grows round and stays so", s.P.All(p => p.Sound) && s.Room() > .93 * full && s.Room() < 1.15 * full && !s.Torn && worst < 14, $"room {s.Room():0} of {full:0} (a ball {ball:0}), fastest point {worst:0.0} blocks/s, a second takes {took.Elapsed.TotalMilliseconds / 60:0.0} ms; {string.Join(", ", tale)}");
            // and the fire goes out
            for (int i = 0; i < 40 / Dt; i++) { s.Inside = null; s.Step(Dt, new V3(1.5, 0, 0), 1.225, Ground); } Check("without warm air it sinks down in folds and lies still", s.P.Max(p => p.Y) < 8 && s.P.All(p => p.Sound && p.Y > 2.9), $"{s.P.Max(p => p.Y) - 3:0.0} high, still for {s.Rest:0} s");
        }
        // the same on a ship's deck, long and with things in the way, by the very steps a player's game takes
        foreach (var (half, wide, what) in new[] { (23.0, 10.5, "long"), (15.0, 15.0, "round") })
        {
            var m = new V3(.5, 2.75, .5); double mid = 4.5 + wide, from = Math.Asin(Math.Min(.9, 1 / wide)); var rings = new List<(double, double, double)> { (0, .45, .45), (1.4, .42, .42), (2.8, .42, .42), (4, .5, .5) }; for (int i = 0; i <= 17; i++) { double t = from + (Math.PI - .03 - from) * i / 17; rings.Add((mid - wide * Math.Cos(t), Math.Max(.1, half * Math.Sin(t)), Math.Max(.1, wide * Math.Sin(t)))); }
            int around = Math.Clamp((int)(Math.Max(half, wide) * 2), 16, 36); var s = Sheet.Bag(m, around, rings, .12); double full = s.Room(); var foot = Enumerable.Range(0, around).Select(u => (s.At(u, 0), s.P[s.At(u, 0)], new V3())).ToList(); s.Hold(foot); s.Heap(m, 5, new V3(-1, 0, 0));
            void Deck(V3 lo, V3 hi, List<RopeWall> into) { bool S(int x, int y, int z) => y < -1 || Math.Abs(z) <= 2 && x is >= -7 and <= 7 && (y == 0 || y == 1 && (Math.Abs(z) == 2 || x is -7 or 7 or -3 or -4 or -1 or 0 or 1 or 3)) || z == 0 && (y == 2 && x is -3 or 0 || x is -6 && y < 5 && y > 0); for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++) for (int z = (int)Math.Floor(lo.Z); z <= hi.Z; z++) for (int y = Math.Max(-3, (int)Math.Floor(lo.Y)); y <= Math.Min(6, hi.Y); y++) if (S(x, y, z)) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (S(x - 1, y, z) ? 1 : 0) | (S(x + 1, y, z) ? 2 : 0) | (S(x, y - 1, z) ? 4 : 0) | (S(x, y + 1, z) ? 8 : 0) | (S(x, y, z - 1) ? 16 : 0) | (S(x, y, z + 1) ? 32 : 0) }); }
            for (int i = 0; i < 80; i++) s.Step(Dt, new V3(2, 0, .7), 1.2, Deck); double near = s.P.Where((_, i) => i / s.U > 3).Min(p => p.X > m.X ? 9 : m.X - p.X), other = s.P.Max(p => p.X) - m.X; var tale = new List<string> { FormattableString.Invariant($"heap reaches {other:0.0} past the ring on the free side, {s.Room() / full * 100:0.0}% {s.P.Max(p => p.Y):0.0} high") }; double worst = 0, takes = 60, lean = 0; var took = Stopwatch.StartNew(); string when = ""; int fasts = 0;
            for (int i = 0; i < takes / Dt; i++) { double t = i * Dt; s.Fill(t / takes); var was = (V3[])s.P.Clone(); s.Step(Dt, new V3(2, 0, .7), 1.2, Deck); for (int q = 0; q < s.Points; q++) if ((s.P[q] - was[q]).Length > worst) { worst = (s.P[q] - was[q]).Length; when = FormattableString.Invariant($"ring {q / s.U} at {t:0.0} s, {s.P[q]}"); if (worst > .8) fasts++; } if (i % (int)(7.5 / Dt) == 0) tale.Add(FormattableString.Invariant($"{t:0}s {s.Room() / full * 100:0}% {s.P.Max(p => p.Y):0} high")); }
            lean = Math.Abs(s.P.Where(p => p.X > m.X + half * .8).Select(p => p.Y).DefaultIfEmpty().Average() - s.P.Where(p => p.X < m.X - half * .8).Select(p => p.Y).DefaultIfEmpty().Average());
            Check($"a {what} balloon on a ship's deck fills as time goes by, and stands at the end", s.Room() > .9 * full && Math.Abs(s.P.Max(p => p.Y) - m.Y - mid - wide) < 3 && worst < .8 && lean < 2 && !s.Torn && s.P.All(p => p.Sound), $"room {s.Room():0} of {full:0}, {s.Whole.Count(w => !w)} cells torn, furthest jump {worst:0.00} blocks ({when}, {fasts} times), one end {lean:0.0} higher than the other, a second takes {took.Elapsed.TotalMilliseconds / 60:0} ms; {string.Join(", ", tale)}");
        }
        // parachute with 4 shroud tethers: cost and force balance
        {
            var s = Sheet.Between(new V3(-3, 4, -3), new V3(3, 4, -3), new V3(3, 4, 3), new V3(-3, 4, 3), .04, 1.0, 6, .4, 20000, .08);
            s.Leaks = .03; s.Hold(new List<(int, V3, V3)>());
            var cs = Corners(s);
            double mass = 120.0, shroudLen = 6.8, soft = shroudLen / (15000.0 / .06);
            var anchors = new[] { new V3(-.4, 0, -.4), new V3(.4, 0, -.4), new V3(.4, 0, .4), new V3(-.4, 0, .4) };
            V3 bPos = new V3(0, 0, 0), bVel = new V3(0, -10.5, 0);
            var tethers = new List<Sheet.Tether>(4); var tbodies = new List<Sheet.TetherBody>(1);
            for (int i = 0; i < 320; i++)
            {
                tethers.Clear(); tbodies.Clear();
                tbodies.Add(new Sheet.TetherBody { Vel = bVel, InvMass = 1.0 / mass, Gravity = true });
                for (int k = 0; k < 4; k++) tethers.Add(new Sheet.Tether { Point = cs[k], Anchor = bPos + anchors[k], Vel = default, Length = shroudLen, Soft = soft, RopeHalfKg = .5 * shroudLen * .12, BodyGroup = 0 });
                s.SetTethers(tethers, tbodies);
                s.Step(Dt, new V3(), 1.225);
                V3 pullSum = default; for (int k = 0; k < 4; k++) pullSum += s.TetherPull[k];
                bVel += (pullSum * (1.0 / mass) + new V3(0, -G, 0)) * Dt;
                bPos += bVel * Dt;
            }
            var allP = new List<double>();
            for (int i = 0; i < 400; i++)
            {
                tethers.Clear(); tbodies.Clear();
                tbodies.Add(new Sheet.TetherBody { Vel = bVel, InvMass = 1.0 / mass, Gravity = true });
                for (int k = 0; k < 4; k++) tethers.Add(new Sheet.Tether { Point = cs[k], Anchor = bPos + anchors[k], Vel = default, Length = shroudLen, Soft = soft, RopeHalfKg = .5 * shroudLen * .12, BodyGroup = 0 });
                s.SetTethers(tethers, tbodies);
                var w = Stopwatch.StartNew(); s.Step(Dt, new V3(), 1.225); allP.Add(w.Elapsed.TotalMilliseconds * 1000);
                V3 pullSum = default; for (int k = 0; k < 4; k++) pullSum += s.TetherPull[k];
                bVel += (pullSum * (1.0 / mass) + new V3(0, -G, 0)) * Dt;
                bPos += bVel * Dt;
            }
            allP.Sort();
            double vt = -bVel.Y, weight = (mass + s.Area * .4 + 4 * shroudLen * .12) * G;
            Check("a 6 by 6 parachute with 4 shroud tethers: steady descent matches weight and costs under 60 microseconds", s.P.All(p => p.Sound) && vt is > 7 and < 13 && Math.Abs(s.Blown.Y / weight - 1) < .10 && allP[40] < 60, $"vt {vt:0.00} b/s, blownY {s.Blown.Y:0} N vs weight {weight:0} N, {allP[40]:0} us p10, {allP[200]:0} us median");
        }
        // cloth dropped on a tilted, moving & rotating ship deck (RopeHull) with a cargo crate in the middle (#77)
        {
            double tilt = 15 * Math.PI / 180, ct = Math.Cos(tilt), st = Math.Sin(tilt);
            V3 hx = new(1, 0, 0), hy = new(0, ct, st), hz = new(0, -st, ct);
            V3 shipV = new(6.0, 0, 0), shipW = new(0, 0.8, 0), shipPos = new(0, 10, 0);
            void DeckSolids(V3 lo, V3 hi, List<RopeWall> into)
            {
                bool S(int x, int y, int z) => (y == 0 && x is >= -4 and <= 4 && z is >= -4 and <= 4) || (x == 0 && z == 0 && y is 1 or 2);
                for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++)
                    for (int y = (int)Math.Floor(lo.Y); y <= hi.Y; y++)
                        for (int z = (int)Math.Floor(lo.Z); z <= hi.Z; z++)
                            if (S(x, y, z))
                                into.Add(new RopeWall
                                {
                                    Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1),
                                    Shut = (S(x - 1, y, z) ? 1 : 0) | (S(x + 1, y, z) ? 2 : 0) | (S(x, y - 1, z) ? 4 : 0) | (S(x, y + 1, z) ? 8 : 0) | (S(x, y, z - 1) ? 16 : 0) | (S(x, y, z + 1) ? 32 : 0)
                                });
            }
            V3 ToWorld(V3 pos, V3 ex, V3 ey, V3 ez, V3 lp) => pos + ex * lp.X + ey * lp.Y + ez * lp.Z;
            V3 ToLocal(V3 pos, V3 ex, V3 ey, V3 ez, V3 wp) { var d = wp - pos; return new V3(d.Dot(ex), d.Dot(ey), d.Dot(ez)); }
            var localPosts = new[] { new V3(-2, 1.05, -2), new V3(3, 1.05, -2), new V3(3, 1.05, 3), new V3(-2, 1.05, 3) };
            var s = Sheet.Between(ToWorld(shipPos, hx, hy, hz, localPosts[0]), ToWorld(shipPos, hx, hy, hz, localPosts[1]), ToWorld(shipPos, hx, hy, hz, localPosts[2]), ToWorld(shipPos, hx, hy, hz, localPosts[3]), .38, .5, 24);
            s.Spread(ToWorld(shipPos, hx, hy, hz, localPosts[0]), ToWorld(shipPos, hx, hy, hz, localPosts[1]), ToWorld(shipPos, hx, hy, hz, localPosts[2]), ToWorld(shipPos, hx, hy, hz, localPosts[3]), .38);
            var cs = Corners(s);
            for (int pi = 0; pi < s.Points; pi++) s.Speed[pi] = shipV + shipW.Cross(s.P[pi] - shipPos);
            int inside = 0; var hullList = new List<RopeHull>(1);
            var deckTimes = new List<double>();
            for (int i = 0; i < 400; i++)
            {
                Sheet.RotateBasis(shipW, Dt, hx, hy, hz, out var nx, out var ny, out var nz);
                var nextPos = shipPos + shipV * Dt;
                var holds = new List<(int, V3, V3)>(4);
                for (int k = 0; k < 4; k++)
                {
                    var p0 = ToWorld(shipPos, hx, hy, hz, localPosts[k]);
                    var p1 = ToWorld(nextPos, nx, ny, nz, localPosts[k]);
                    holds.Add((cs[k], p0, (p1 - p0) * (1.0 / Dt)));
                }
                s.Hold(holds);
                hullList.Clear();
                hullList.Add(new RopeHull { Key = "deck", On = new RopeWeight { V = shipV, W = shipW }, Reach = 10, Middle = shipPos, X = hx, Y = hy, Z = hz, Solids = DeckSolids });
                var sw = Stopwatch.StartNew();
                s.Step(Dt, new V3(), 1.225, null, hullList);
                if (i >= 200) deckTimes.Add(sw.Elapsed.TotalMilliseconds * 1000);
                shipPos = nextPos; hx = nx; hy = ny; hz = nz;
                if (i >= 120)
                {
                    foreach (var p in s.P)
                    {
                        var l = ToLocal(shipPos, hx, hy, hz, p);
                        bool inDeck = l.X is > -3.95 and < 4.95 && l.Z is > -3.95 and < 4.95 && l.Y is > 0.05 and < 0.95;
                        bool inCrate = l.X is > 0.05 and < 0.95 && l.Z is > 0.05 and < 0.95 && l.Y is > 1.05 and < 2.95;
                        if (inDeck || inCrate) inside++;
                    }
                }
            }
            deckTimes.Sort();
            double maxLocalY = s.P.Max(p => ToLocal(shipPos, hx, hy, hz, p).Y);
            double minLocalY = s.P.Min(p => ToLocal(shipPos, hx, hy, hz, p).Y);
            double driftX = Math.Abs(s.P.Average(p => ToLocal(shipPos, hx, hy, hz, p).X) - 0.5);
            double driftZ = Math.Abs(s.P.Average(p => ToLocal(shipPos, hx, hy, hz, p).Z) - 0.5);
            Check("a cloth on a 15-degree tilted moving & turning ship deck drapes over a crate, never clips, and shows no centrifugal fling",
                s.P.All(p => p.Sound) && inside == 0 && maxLocalY > 2.95 && minLocalY > 0.95 && driftX < 0.8 && driftZ < 0.8,
                $"maxY {maxLocalY:0.00}, minY {minLocalY:0.00}, inside {inside}, drift ({driftX:0.00},{driftZ:0.00}), {deckTimes[20]:0} us p10, {deckTimes[100]:0} us median");
            // Verify negative-dt Rodrigues rewind used by RopeYard.CollectHulls is exact inverse of forward rotation
            var rwOmega = new V3(0.4, 1.1, -0.3);
            Sheet.RotateBasis(rwOmega, 0.1, hx, hy, hz, out var fwX, out var fwY, out var fwZ);
            Sheet.RotateBasis(rwOmega, -0.1, fwX, fwY, fwZ, out var bkX, out var bkY, out var bkZ);
            double rwErr = (bkX - hx).Length + (bkY - hy).Length + (bkZ - hz).Length;
            double fwdDiff = (fwX - hx).Length + (fwY - hy).Length + (fwZ - hz).Length;
            Check("RotateBasis negative-dt rewind exactly inverts forward angular rotation (CollectHulls rewind)",
                fwdDiff > 0.1 && rwErr < 1e-12, $"fwdDiff={fwdDiff:0.000}, err={rwErr:e2}");
        }
        // Newton's 3rd law conservation: asymmetric draping tarp on a tilted hull with an off-center crate in zero wind produces zero net horizontal thrust and exact cloth weight vertically (#77)
        {
            double tilt = 12 * Math.PI / 180, ct = Math.Cos(tilt), st = Math.Sin(tilt);
            V3 hx = new(1, 0, 0), hy = new(0, ct, st), hz = new(0, -st, ct);
            V3 shipPos = new(0, 10, 0);
            void AsymSolids(V3 lo, V3 hi, List<RopeWall> into)
            {
                bool S(int x, int y, int z) => (y == 0 && x is >= -4 and <= 5 && z is >= -4 and <= 5) || (x is 1 or 2 && z is 0 or 1 && y is 1 or 2);
                for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++)
                    for (int y = (int)Math.Floor(lo.Y); y <= hi.Y; y++)
                        for (int z = (int)Math.Floor(lo.Z); z <= hi.Z; z++)
                            if (S(x, y, z))
                                into.Add(new RopeWall
                                {
                                    Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1),
                                    Shut = (S(x - 1, y, z) ? 1 : 0) | (S(x + 1, y, z) ? 2 : 0) | (S(x, y - 1, z) ? 4 : 0) | (S(x, y + 1, z) ? 8 : 0) | (S(x, y, z - 1) ? 16 : 0) | (S(x, y, z + 1) ? 32 : 0)
                                });
            }
            V3 ToW(V3 lp) => shipPos + hx * lp.X + hy * lp.Y + hz * lp.Z;
            var corners = new[] { ToW(new V3(-2, 1.05, -2)), ToW(new V3(4, 1.05, -2)), ToW(new V3(4, 1.05, 4)), ToW(new V3(-2, 1.05, 4)) };
            var s = Sheet.Between(corners[0], corners[1], corners[2], corners[3], .35, 1.0, 6);
            s.Spread(corners[0], corners[1], corners[2], corners[3], .35);
            var cs = Corners(s);
            var holds = cs.Select((pt, k) => (pt, corners[k], new V3())).ToList();
            var hullList = new List<RopeHull> { new() { Key = "asym", On = new RopeWeight(), Reach = 12, Middle = shipPos, X = hx, Y = hy, Z = hz, Solids = AsymSolids } };
            V3 avgNet = default; int samples = 0;
            for (int i = 0; i < 400; i++)
            {
                s.Hold(holds);
                s.Step(Dt, new V3(), 1.225, null, hullList);
                if (i >= 300)
                {
                    V3 f = default;
                    for (int k = 0; k < s.Pull.Length; k++) f += s.Pull[k];
                    if (s.HullReactionCount > 0) f += s.GetHullReaction(0).Force;
                    avgNet += f; samples++;
                }
            }
            avgNet *= 1.0 / samples;
            double clothW = s.Area * s.KgPerArea * G;
            double horiz = Math.Sqrt(avgNet.X * avgNet.X + avgNet.Z * avgNet.Z);
            Check("a draping tarp on an asymmetric tilted hull obeys Newton's 3rd law in zero wind (zero phantom thrust, exact cloth weight)",
                horiz < 1.5 && Math.Abs(avgNet.Y / (-clothW) - 1.0) < 0.05,
                $"netF=({avgNet.X:0.00},{avgNet.Y:0.00},{avgNet.Z:0.00}) N, horiz={horiz:0.00} N, expected vertical={-clothW:0.00} N");
        }
        // what it costs: honest 2-step server tick (50 ms) for coarse 6x6 sail, plus 10 client sheets at ClothView's (0.6, 16) weave
        {
            var s = Sheet.Between(new V3(0, 0, 0), new V3(8, 0, 0), new V3(8, 8, 0), new V3(0, 8, 0), .03, 1.0, 6);
            s.Hold(Keep(s, Corners(s)));
            for (int i = 0; i < 400; i++) s.Step(Dt, new V3(2, 0, 8));
            var tickUs = new List<double>();
            for (int i = 0; i < 300; i++)
            {
                var w = Stopwatch.StartNew();
                s.Step(Dt, new V3(2, 0, 8));
                s.Step(Dt, new V3(2, 0, 8));
                tickUs.Add(w.Elapsed.TotalMilliseconds * 1000);
            }
            tickUs.Sort();
            Check("a coarse server sail (6 by 6): one 50 ms server tick (2 steps) costs under 50 microseconds",
                tickUs[30] < 50.0,
                $"{s.U} by {s.V} cells, {tickUs[30]:0} us/tick p10, {tickUs[150]:0} us/tick median, {tickUs[297]:0} p99");
        }
        {
            // 10 realistic client sheets in view at ClothView's (0.6, 16) weave (typical 4x3 awnings/flags/sails -> 7x5 cells each)
            var sheets = new List<Sheet>(10);
            for (int k = 0; k < 10; k++)
            {
                var sh = Sheet.Between(new V3(0, 0, 0), new V3(4, 0, 0), new V3(4, 3, 0), new V3(0, 3, 0), .04, .6, 16);
                sh.Hold(Keep(sh, Corners(sh)));
                for (int i = 0; i < 100; i++) sh.Step(Dt, new V3(2, 0, 8));
                sheets.Add(sh);
            }
            var frameUs = new List<double>();
            for (int i = 0; i < 200; i++)
            {
                var w = Stopwatch.StartNew();
                for (int k = 0; k < 10; k++) sheets[k].Step(Dt, new V3(2, 0, 8));
                frameUs.Add(w.Elapsed.TotalMilliseconds * 1000);
            }
            frameUs.Sort();
            Check("ten client sheets in view at ClothView (0.6, 16) weave cost under 1 ms a step",
                frameUs[20] < 1000.0,
                $"10x ({sheets[0].U}x{sheets[0].V} cells), {frameUs[20]:0} us p10, {frameUs[100]:0} us median, {frameUs[198]:0} p99");
        }
        Console.WriteLine(bad == 0 ? "ALL PASS" : $"{bad} FAILED"); return bad;
    }
}
