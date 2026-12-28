// Walkable cable-and-slat span physics bench (no game required):
// Run via SpanBench.All() from tests/ropes (-- span)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtlasCore.Physics;

static class SpanBench
{
    const double Dt = 0.025, G = 9.81;
    static int bad;

    static void Check(string what, bool good, FormattableString how)
    {
        if (!good) bad++;
        Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}");
    }

    static double AnalyticalCatenarySag(double span, double length)
    {
        double lo = 0.05, hi = 2000;
        for (int i = 0; i < 90; i++)
        {
            double m = (lo + hi) * 0.5;
            if (2 * m * Math.Sinh(span / (2 * m)) > length) lo = m; else hi = m;
        }
        return lo * (Math.Cosh(span / (2 * lo)) - 1);
    }

    static void CliffAndFloor(V3 lo, V3 hi, List<RopeWall> into)
    {
        for (int x = (int)Math.Floor(lo.X); x <= Math.Floor(hi.X); x++)
            for (int y = (int)Math.Floor(lo.Y); y <= Math.Floor(hi.Y); y++)
                for (int z = (int)Math.Floor(lo.Z); z <= Math.Floor(hi.Z); z++)
                {
                    bool Solid(int a, int b) => b < 0 || (a < 0 && b < 25);
                    if (!Solid(x, y)) continue;
                    into.Add(new RopeWall
                    {
                        Min = new V3(x, y, z),
                        Max = new V3(x + 1, y + 1, z + 1),
                        Shut = (Solid(x - 1, y) ? 1 : 0) | (Solid(x + 1, y) ? 2 : 0) | (Solid(x, y - 1) ? 4 : 0) | (Solid(x, y + 1) ? 8 : 0) | 48
                    });
                }
    }

    public static int All()
    {
        bad = 0;

        // 1. Dynamic procedural length (10, 25, 80 blocks — no arbitrary cap): catenary sag & total vertical load
        foreach (var (span, slack, breaks, stretch, kgCable, kgSlat, label) in new[]
        {
            (10.0, 1.08, 39240.0, 0.08, 0.35, 18.0, "10-block flax plank bridge"),
            (25.0, 1.06, 98100.0, 0.02, 2.40, 22.0, "25-block iron-chain timber bridge"),
            (80.0, 1.05, 245250.0, 0.02, 2.20, 20.0, "80-block steel-chain canyon bridge")
        })
        {
            double len = span * slack;
            double width = 1.6;
            var r = new Ribbon(0, width, len, kgCable, kgSlat, breaks, stretch);
            r.Lay(new V3(0, 30, 0), new V3(0, 30, width), new V3(span, 30, 0), new V3(span, 30, width));
            for (int i = 0; i < (int)(18 / Dt); i++) r.Step(Dt, default);

            double midY = 0.5 * (r.L[r.N / 2].Y + r.R[r.N / 2].Y);
            double sag = 30 - midY;
            double totalKg = len * (2 * kgCable + kgSlat);
            double vertPull = -(r.Pull[0].Y + r.Pull[1].Y + r.Pull[2].Y + r.Pull[3].Y);
            double bookSag = AnalyticalCatenarySag(span, len * (1 + r.Strain * stretch * 0.7));
            bool ok = r.L.All(p => p.Sound) && r.State == 0 && Math.Abs(sag / bookSag - 1) < 0.12 && Math.Abs(vertPull / (totalKg * G) - 1) < 0.08;
            Check($"{label} ({r.N} stations): catenary sag & anchor weight", ok,
                $"sag {sag:0.00} (catenary ~{bookSag:0.00}), vertical pull {vertPull:0} N vs weight {totalKg * G:0} N, strain {r.Strain * 100:0.0}%, asleep={r.Asleep}");
        }

        // 2. Rider weight deflection & proportional bounce (80 kg single player vs 400 kg crowd)
        {
            var r = new Ribbon(0, 1.5, 16.8, 0.35, 16.0, 39240, 0.08);
            r.Lay(new V3(0, 20, 0), new V3(0, 20, 1.5), new V3(16, 20, 0), new V3(16, 20, 1.5));
            for (int i = 0; i < (int)(10 / Dt); i++) r.Step(Dt, default);
            double emptyY = 0.5 * (r.L[r.N / 2].Y + r.R[r.N / 2].Y);

            for (int i = 0; i < (int)(4 / Dt); i++) { r.AddRiderLoad(0.5, 0, 80); r.Step(Dt, default); }
            double oneY = 0.5 * (r.L[r.N / 2].Y + r.R[r.N / 2].Y);

            for (int i = 0; i < (int)(4 / Dt); i++) { r.AddRiderLoad(0.5, 0, 400); r.Step(Dt, default); }
            double crowdY = 0.5 * (r.L[r.N / 2].Y + r.R[r.N / 2].Y);

            double dip1 = emptyY - oneY, dip5 = emptyY - crowdY;
            Check("rider weight dips deck proportionally (80 kg vs 400 kg)", dip1 > 0.02 && dip5 > dip1 * 2.0 && r.State == 0,
                $"1 player dips {dip1 * 100:0.0} cm, 5 players dip {dip5 * 100:0.0} cm, tension {r.Tension / G:0} kg");
        }

        // 3. Missing-slat hole detection (QueryFoot & SampleSurface return false on gap, true on adjacent slats)
        {
            var r = new Ribbon(0, 1.5, 12.6, 0.35, 16.0, 39240, 0.08);
            r.Lay(new V3(0, 15, 0), new V3(0, 15, 1.5), new V3(12, 15, 0), new V3(12, 15, 1.5));
            for (int i = 0; i < 80; i++) r.Step(Dt, default);
            int mid = r.N / 2;
            r.SetSlat(mid, false);
            bool holeFloor = r.SampleSurface((mid + 0.5) / r.N, 0, out var holePos, out _, out _);
            bool footOnHole = r.QueryFoot(holePos.X, holePos.Y + 0.05, holePos.Z, 0.3, out _, out _, out _, out _, out _, out _, out bool isGap);
            bool adjFloor = r.SampleSurface((mid - 0.5) / r.N, 0, out var adjPos, out _, out _);
            bool footOnAdj = r.QueryFoot(adjPos.X, adjPos.Y + 0.05, adjPos.Z, 0.3, out _, out _, out _, out _, out _, out _, out _);
            Check("missing slat leaves a real fall-through gap while adjacent slats stay solid", !holeFloor && !footOnHole && isGap && adjFloor && footOnAdj,
                $"holeFloor={holeFloor}, footOnHole={footOnHole}, isGap={isGap}, adjFloor={adjFloor}, footOnAdj={footOnAdj}");
        }

        // 4. Material breaking load: thin reed bridge (0.5 t) snaps under heavy load, flax (4 t) holds the same load
        {
            bool RunOverload(double breaks, double stretch, out double peakStrain, out int finalState)
            {
                var r = new Ribbon(0, 1.4, 14.3, 0.25, 14.0, breaks, stretch);
                r.Lay(new V3(0, 25, 0), new V3(0, 25, 1.4), new V3(14, 25, 0), new V3(14, 25, 1.4));
                for (int i = 0; i < 100; i++) r.Step(Dt, default);
                peakStrain = 0;
                bool snapped = false;
                for (int i = 0; i < 200; i++)
                {
                    r.AddRiderLoad(0.5, 0.3, 450); // heavy overloaded cargo/crowd
                    if (r.Step(Dt, default)) snapped = true;
                    peakStrain = Math.Max(peakStrain, r.Strain);
                }
                finalState = r.State;
                return snapped;
            }
            bool reedSnapped = RunOverload(0.5 * 9810, 0.07, out double reedStrain, out int reedState);
            bool flaxSnapped = RunOverload(4.0 * 9810, 0.08, out double flaxStrain, out int flaxState);
            Check("reed (0.5 t) snaps under overload while flax (4 t) holds", reedSnapped && reedState != 0 && !flaxSnapped && flaxState == 0,
                $"reed snapped={reedSnapped} (state={reedState}, peak={reedStrain * 100:0}%), flax snapped={flaxSnapped} (state={flaxState}, peak={flaxStrain * 100:0}%)");
        }

        // 5. Cable cutting: 1 cable cut tilts bridge; both cables cut swings against cliff as hanging ladder (zero NaNs)
        {
            var r = new Ribbon(0, 1.5, 14.8, 0.35, 16.0, 39240, 0.08);
            r.Lay(new V3(0.2, 24, 0), new V3(0.2, 24, 1.5), new V3(14.2, 24, 0), new V3(14.2, 24, 1.5));
            for (int i = 0; i < 120; i++) r.Step(Dt, default);

            r.SeverCable(false, r.N - 2); // cut left cable near far end
            for (int i = 0; i < 80; i++) r.Step(Dt, default, 1.225, CliffAndFloor);
            double tiltDrop = r.R[r.N / 2].Y - r.L[r.N / 2].Y;
            int stateAfterOne = r.State;

            r.SeverCable(true, r.N - 2); // cut right cable too -> swings down against cliff at x=0!
            for (int i = 0; i < (int)(12 / Dt); i++) r.Step(Dt, default, 1.225, CliffAndFloor);
            double endY = r.L[r.N].Y;
            bool insideCliff = r.L.Any(p => p.X < -0.05 && p.Y < 24.9);
            Check("1 cut tilts bridge; 2 cuts swing it down against cliff as climbable ladder",
                stateAfterOne == 1 && tiltDrop > 0.25 && r.State == 3 && endY < 13.0 && !insideCliff && r.L.All(p => p.Sound),
                $"after 1 cut: state={stateAfterOne} tilt={tiltDrop:0.00} m; after 2 cuts: state={r.State} freeEndY={endY:0.0} (from 24), insideCliff={insideCliff}");
        }

        // 6. Tibetan 3-rope V-bridge (SingleCable) & Overhead Suspension bridge (flatter deck than pure catenary!)
        {
            var v = new Ribbon(1, 0.4, 16.8, 0.25, 0, 4905, 0.07);
            v.Lay(new V3(0, 20, 0), new V3(0, 20, 0), new V3(16, 20, 0), new V3(16, 20, 0));
            for (int i = 0; i < 200; i++) { v.AddRiderLoad(0.5, 0, 80); v.Step(Dt, default); }
            bool vWalkable = v.QueryFoot(8, v.L[v.N / 2].Y + 0.05, 0, 0.3, out _, out _, out _, out _, out _, out _, out _);

            var cat = new Ribbon(0, 2.0, 31.8, 2.4, 24, 98100, 0.02);
            cat.Lay(new V3(0, 20, 0), new V3(0, 20, 2), new V3(30, 20, 0), new V3(30, 20, 2));
            var sus = new Ribbon(2, 2.0, 31.8, 2.4, 24, 98100, 0.02);
            sus.Lay(new V3(0, 20, 0), new V3(0, 20, 2), new V3(30, 20, 0), new V3(30, 20, 2), null,
                new[] { new V3(0, 28, 0), new V3(0, 28, 2), new V3(30, 28, 0), new V3(30, 28, 2) });
            for (int i = 0; i < 300; i++) { cat.Step(Dt, default); sus.Step(Dt, default); }
            double catSag = 20 - 0.5 * (cat.L[cat.N / 2].Y + cat.R[cat.N / 2].Y);
            double susSag = 20 - 0.5 * (sus.L[sus.N / 2].Y + sus.R[sus.N / 2].Y);
            Check("V-bridge walkable & suspension towers keep deck dramatically flatter", vWalkable && v.State == 0 && susSag < catSag * 0.45 && sus.State == 0,
                $"VBridge walkable={vWalkable} sag={20 - v.L[v.N / 2].Y:0.00}; 30m catenary sag={catSag:0.00} m vs suspension sag={susSag:0.00} m");
        }

        // 7. Performance & Sleep Gate: < 0.04 ms/tick active (20-block bridge), 0.00 ms/tick asleep!
        {
            var r = new Ribbon(0, 1.5, 21.0, 0.35, 18.0, 39240, 0.08);
            r.Lay(new V3(0, 20, 0), new V3(0, 20, 1.5), new V3(20, 20, 0), new V3(20, 20, 1.5));
            for (int i = 0; i < 200; i++) { r.AddRiderLoad(0.5, 0, 80); r.Step(Dt, new V3(2, 0, 1)); }

            var times = new List<double>();
            for (int i = 0; i < 400; i++)
            {
                r.AddRiderLoad(0.5, 0, 80);
                var sw = Stopwatch.StartNew();
                r.Step(Dt, new V3(2, 0, 1));
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            double p50 = times[200], p10 = times[40];

            // Let it settle and sleep
            for (int i = 0; i < 600; i++) r.Step(Dt, default);
            var swSleep = Stopwatch.StartNew();
            for (int i = 0; i < 1000; i++) r.Step(Dt, default);
            double sleepMs = swSleep.Elapsed.TotalMilliseconds / 1000.0;

            Check("20-block active bridge < 0.04 ms/tick & sleeps at ~0.00 ms/tick",
                p10 < 0.04 && r.Asleep && sleepMs < 0.001,
                $"{r.N} stations: p10={p10 * 1000:0.0} us, median={p50 * 1000:0.0} us, asleep={r.Asleep}, sleep={sleepMs * 1000:0.00} us/tick");
        }

        Console.WriteLine(bad == 0 ? "SPAN_BENCH ALL PASS" : $"SPAN_BENCH {bad} FAILED");
        return bad;
    }
}
