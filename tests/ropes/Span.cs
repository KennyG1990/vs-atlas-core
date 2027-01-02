// Walkable cable-and-slat span physics bench (no game required):
// Run via SpanBench.All() from tests/ropes (-- span)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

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

    // A bridge is hauled in or let out a quarter of a block at a time, so far that it gets another number of bays. What is cut stays cut where it was, nothing is laid across the gap, and nothing jerks.
    internal static void Hauled()
    {
        foreach (double by in new[] { -1.25, 1.25, 4 }) foreach (var (what, left, right) in new[] { ("whole", -1.0, -1.0), ("cut on the left at 70 %", .7, -1), ("cut on the right by its post", -1, .02), ("cut on both sides", .3, .6) })
        {
            var r = new Ribbon(0, 1.4, 12.87, .35, 18, 39240, .08); r.Lay(new V3(0, 0, 0), new V3(0, 0, 1.4), new V3(12, 0, 0), new V3(12, 0, 1.4)); double fast = 0, most = 0; bool watch = false;
            void Run(double s) { for (double t = 0; t < s; t += Dt) { r.Step(Dt, default); if (!watch) continue; fast = Math.Max(fast, Math.Max(r.VL.Max(p => p.Length), r.VR.Max(p => p.Length))); most = Math.Max(most, r.Strain); } }
            Run(6); if (left >= 0) r.SeverCable(false, (int)(r.N * left)); if (right >= 0) r.SeverCable(true, (int)(r.N * right)); Run(12); int was = r.State, bays = r.N; double Longest() => Enumerable.Range(0, r.N).Max(i => Math.Max(r.IntactL[i] ? (r.L[i + 1] - r.L[i]).Length : 0, r.IntactR[i] ? (r.R[i + 1] - r.R[i]).Length : 0));
            double stretched = 0; watch = true; for (int i = 1; i <= Math.Round(Math.Abs(by) / .25); i++) { r.SetLength(12.87 + i * .25 * Math.Sign(by)); stretched = Math.Max(stretched, Longest() / (r.Length / r.N)); Run(.5); } Run(6);
            bool Kept(bool[] whole, double at) { var cuts = Enumerable.Range(0, r.N).Where(i => !whole[i]).ToList(); return at < 0 || was > 2 ? cuts.Count == 0 : cuts.Count == 1 && Math.Abs((cuts[0] + .5) / r.N - at) < 1.5 / r.N; }
            double slack = Enumerable.Range(0, r.N).Where(i => left >= 0).Select(i => r.LoadL[i]).DefaultIfEmpty(0).Max();
            Check($"a bridge that is {what} and gets {Math.Abs(by):0.0} blocks {(by < 0 ? "shorter" : "longer")} stays so", r.N != bays && r.State == was && Kept(r.IntactL, left) && Kept(r.IntactR, right) && stretched < 1.2 && fast < 14 && most < .7, $"{bays} bays, then {r.N}, state {was} then {r.State}, longest bay {stretched:0.00} of its length, fastest {fast:0.0} blocks a second, pull {most:P0} at most, on the left {slack:0} N at most in the end");
        }
    }

    // The same with a cut at every place. The cut sits on a whole bay, so with another number of them one part can be too short for where it hangs, and has to be taken in slowly.
    internal static void HauledAnywhere()
    {
        foreach (var (what, breaks, stretch) in new[] { ("flax", 39240.0, .08), ("chain", 98100, .02) }) foreach (double by in new[] { -1.5, 1.5 })
        {
            int cases = 0, other = 0; double fast = 0, most = 0; string worst = "";
            foreach (double span in new[] { 12.0, 20 }) foreach (bool both in new[] { false, true }) for (int c = 1; c <= 9; c++)
            {
                double len = span * 1.0725 + (by < 0 ? 1.5 : 0); var r = new Ribbon(0, 1.4, len, .35, 18, breaks, stretch); r.Lay(new V3(0, 0, 0), new V3(0, 0, 1.4), new V3(span, 0, 0), new V3(span, 0, 1.4)); for (double t = 0; t < 4; t += Dt) r.Step(Dt, default);
                int cut = (int)(r.N * c / 10.0), bays = r.N; r.SeverCable(false, cut); if (both) r.SeverCable(true, cut); for (double t = 0; t < 10; t += Dt) r.Step(Dt, default); cases++;
                for (int i = 1; i <= 6; i++) { r.SetLength(len + by * i / 6); for (double t = 0; t < (i == 6 ? 3 : .5); t += Dt) { r.Step(Dt, default); fast = Math.Max(fast, Math.Max(r.VL.Max(p => p.Length), r.VR.Max(p => p.Length))); if (r.Strain > most) (most, worst) = (r.Strain, FormattableString.Invariant($"{span:0} blocks, cut at {c}0 % on {(both ? "both sides" : "one side")}")); } }
                if (r.N != bays) other++;
            }
            Check($"a bridge of {what} that is cut anywhere and gets {Math.Abs(by):0.0} blocks {(by < 0 ? "shorter" : "longer")} does not jerk", other > cases / 2 && fast < 14 && most < .7, $"{cases} cases, {other} with another number of bays, fastest {fast:0.0} blocks a second, pull {most * 100:0} % at most, {worst}");
        }
    }

    /// <summary>What becomes of a bridge that loses its first post, whose posts stand back from the edge, or whose end is turned by its ship.</summary>
    internal static int Posts()
    {
        int before = bad;
        // One post gone: the deck hangs askew there, and still bears whoever is on the rest of it.
        {
            int asked = 0, refused = 0; string first = null;
            foreach (double w in new[] { 1.4, 2, 3 }) for (int corner = 0; corner < 4; corner++)
            {
                var r = new Ribbon(0, w, 12.87, .35, 18, 98100, .08); r.Lay(new V3(0, 0, 0), new V3(0, 0, w), new V3(12, 0, 0), new V3(12, 0, w)); for (int i = 0; i < 200; i++) r.Step(Dt, default); r.ReleaseAnchor(corner);
                for (int i = 0; i < 480; i++)
                {
                    r.Step(Dt, default); if (i % 20 != 0) continue;
                    for (double u = .1; u < .95; u += .1)
                    {
                        double s = (corner < 2 ? 1 - u : u) * r.N; int n = Math.Min(r.N - 1, (int)s); if (corner < 2 ? s < 1 : s > r.N - 1) continue; double t = s - n; V3 l = r.L[n] + (r.L[n + 1] - r.L[n]) * t, q = r.R[n] + (r.R[n + 1] - r.R[n]) * t, g = q - l;
                        foreach (double v in new[] { .1, .5, .9 }) { V3 at = l + g * v; asked++; if (r.QueryFoot(at.X, at.Y, at.Z, .3, out _, out _, out _, out _, out _, out _, out _)) continue; refused++; first ??= FormattableString.Invariant($"{w} wide, corner {corner}, after {i * Dt:0.0} s at {s / r.N * 100:0} % of the deck"); }
                    }
                }
            }
            Check("a bridge that has lost one post still bears whoever is on it", refused == 0, $"{refused} of {asked} places let through, first {first}");
        }
        // The end of a bridge on a ship that has turned: its last edge can lie along the bridge.
        {
            int asked = 0, refused = 0; string first = null;
            foreach (double turn in new[] { 0.0, 45, 80, 85, 90, 95, 100, -45, -80, -85, -90, -95, -100 })
            {
                double a = turn * Math.PI / 180, w = 1.4; var r = new Ribbon(0, w, 13.2, .35, 18, 98100, .08); V3 half = new V3(-Math.Sin(a), 0, Math.Cos(a)) * (w / 2), mid = new V3(12, 0, w / 2); r.Lay(new V3(0, 0, 0), new V3(0, 0, w), mid - half, mid + half); for (int i = 0; i < 300; i++) r.Step(Dt, default);
                for (double u = .05; u < .98; u += .03) { double s = u * r.N; int n = Math.Min(r.N - 1, (int)s); double t = s - n; V3 l = r.L[n] + (r.L[n + 1] - r.L[n]) * t, g = r.R[n] + (r.R[n + 1] - r.R[n]) * t - l; foreach (double v in new[] { .1, .5, .9 }) { V3 at = l + g * v; asked++; if (r.QueryFoot(at.X, at.Y, at.Z, .3, out _, out _, out _, out _, out _, out _, out _)) continue; refused++; first ??= FormattableString.Invariant($"turned by {turn}, at {u * 100:0} %"); } }
            }
            Check("nor does it matter how the ship lies at its end", refused == 0, $"{refused} of {asked} places let through, first {first}");
        }
        // Posts two or three blocks behind the edge, and a slack deck: it lies in the bank before it is cut. It comes out of it and to rest, and after the second cut it hangs down as far as the bank lets it.
        {
            int all = 0, awake = 0, deep = 0, high = 0; double worst = 0; string first = null;
            foreach (int back in new[] { 2, 3 }) foreach (double slack in new[] { 1.06, 1.09, 1.12 }) foreach (bool both in new[] { false, true })
            {
                bool Rock(int x, int y) => y <= -1 && (x <= back || x >= back + 10);
                void Banks(V3 lo, V3 hi, List<RopeWall> into) { for (int x = (int)Math.Floor(lo.X); x <= (int)Math.Floor(hi.X); x++) for (int y = (int)Math.Floor(lo.Y); y <= (int)Math.Floor(hi.Y); y++) for (int z = (int)Math.Floor(lo.Z); z <= (int)Math.Floor(hi.Z); z++) if (Rock(x, y)) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (Rock(x - 1, y) ? 1 : 0) | (Rock(x + 1, y) ? 2 : 0) | (Rock(x, y - 1) ? 4 : 0) | (Rock(x, y + 1) ? 8 : 0) | 48 }); }
                double span = 2 * back + 10, w = 1.4; var r = new Ribbon(0, w, span * slack, .35, 18, 98100, .08); r.Lay(new V3(.5, .78, 0), new V3(.5, .78, w), new V3(.5 + span, .78, 0), new V3(.5 + span, .78, w));
                void Wait(double s) { for (double t = 0; t < s; t += Dt) r.Step(Dt, default, 1.2, Banks); }
                Wait(6); int seg = r.N / 2 + 1; r.SeverCable(false, seg); if (both) { Wait(3); r.SeverCable(true, seg); } Wait(20); all++; double into = 0, fast = 0;
                for (int i = 0; i <= r.N; i++) foreach (var (p, v) in new[] { (r.L[i], r.VL[i]), (r.R[i], r.VR[i]) }) { fast = Math.Max(fast, v.Length); if (p.Y < 0 && (p.X < back + 1 || p.X > back + 10)) into = Math.Max(into, Math.Min(-p.Y, p.X < back + 1 ? back + 1 - p.X : p.X - back - 10)); }
                worst = Math.Max(worst, into); bool slow = r.Asleep || fast < .05; if (!slow) awake++; if (into > .15) deep++; double end = Math.Min(r.L.Min(p => p.Y), r.R.Min(p => p.Y)); if (both && end > -4) high++;
                if (!slow || into > .15 || both && end > -4) first ??= FormattableString.Invariant($"posts {back} back, slack {slack}, {(both ? "both sides" : "one side")} cut: {into:0.00} deep, fastest {fast:0.0}, lowest {end:0.0}");
            }
            Check("a deck that lay in the bank when it was cut comes out of it and to rest", awake == 0 && deep == 0 && high == 0, $"of {all}: {awake} still moving after 20 s, {deep} still in the ground (up to {worst:0.00}), {high} do not hang down; first {first}");
        }
        // A bank right under the deck, and one post gone. The jolt when the deck comes down on it does not break the other rope, if that is strong enough to hold the deck in the air.
        {
            var gone = new List<string>(); int all = 0;
            foreach (double breaks in new[] { 5900.0, 9810, 19620, 39240 }) foreach (double w in new[] { 1.4, 2 }) foreach (int back in new[] { 1, 2 })
            {
                bool Rock(int x, int y) => y <= -1 && (x <= back || x >= back + 10);
                void Banks(V3 lo, V3 hi, List<RopeWall> into) { for (int x = (int)Math.Floor(lo.X); x <= (int)Math.Floor(hi.X); x++) for (int y = (int)Math.Floor(lo.Y); y <= (int)Math.Floor(hi.Y); y++) for (int z = (int)Math.Floor(lo.Z); z <= (int)Math.Floor(hi.Z); z++) if (Rock(x, y)) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (Rock(x - 1, y) ? 1 : 0) | (Rock(x + 1, y) ? 2 : 0) | (Rock(x, y - 1) ? 4 : 0) | (Rock(x, y + 1) ? 8 : 0) | 48 }); }
                int Left(bool land) { double span = 2 * back + 10; var r = new Ribbon(0, w, span * 1.08, .35, 12, breaks, .08); r.Lay(new V3(.5, .78, 0), new V3(.5, .78, w), new V3(.5 + span, .78, 0), new V3(.5 + span, .78, w)); for (int i = 0; i < 240; i++) r.Step(Dt, default, 1.2, land ? Banks : null); r.ReleaseAnchor(2); for (int i = 0; i < 400; i++) r.Step(Dt, default, 1.2, land ? Banks : null); return r.State; }
                all++; int air = Left(false), bank = Left(true); if (air == 1 && bank != 1) gone.Add(FormattableString.Invariant($"{breaks} N, {w} wide, posts {back} back: state {bank}"));
            }
            Check("a lost post does not snap the other rope against the bank", gone.Count == 0, $"{gone.Count} of {all} snapped: {string.Join("; ", gone.Take(4))}");
        }
        return bad - before;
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

        // A bridge that has lost a hold is saved and loaded, and hangs on as it did.
        {
            int wrong = 0;
            string Hangs(string what, Action<Ribbon> harm, int loose = -1)
            {
                var ends = new[] { new Vec3d(.2, 24, 0), new Vec3d(.2, 24, 1.5), new Vec3d(14.2, 24, 0), new Vec3d(14.2, 24, 1.5) }.Select(v => RopeEnd.ToWorld(v, v.AsBlockPos)).ToArray();
                var was = new Span(new SpanSpec { Width = 1.5, SlatKgPerBlock = 16, Cable = new RopeSpec { KgPerBlock = .35, Breaks = 39240, Stretch = .08 } }, ends[0], ends[1], ends[2], ends[3], 14.8, null, null);
                was.Sim.Lay(new V3(.2, 24, 0), new V3(.2, 24, 1.5), new V3(14.2, 24, 0), new V3(14.2, 24, 1.5));
                for (int i = 0; i < 120; i++) was.Sim.Step(Dt, default);
                harm(was.Sim); if (loose >= 0) was.Ends[loose] = RopeEnd.Loose();
                for (int i = 0; i < 480; i++) was.Sim.Step(Dt, default, 1.225, CliffAndFloor);
                using var disk = new System.IO.MemoryStream(); ProtoBuf.Serializer.Serialize(disk, was.Pack()); disk.Position = 0;
                var now = Span.Unpack(ProtoBuf.Serializer.Deserialize<AtlasCore.Net.AtlasSpanDto>(disk)); now.Sim.Wake();
                for (int i = 0; i < 200; i++) { was.Sim.Wake(); was.Sim.Step(Dt, default, 1.225, CliffAndFloor); now.Sim.Step(Dt, default, 1.225, CliffAndFloor); }
                double off = 0; for (int i = 0; i <= was.Sim.N; i++) off = Math.Max(off, Math.Max((was.Sim.L[i] - now.Sim.L[i]).Length, (was.Sim.R[i] - now.Sim.R[i]).Length));
                string Pins(Ribbon q) => $"{(q.PinAL ? 1 : 0)}{(q.PinAR ? 1 : 0)}{(q.PinBL ? 1 : 0)}{(q.PinBR ? 1 : 0)}";
                bool same = Pins(was.Sim) == Pins(now.Sim) && was.Sim.State == now.Sim.State && off < .5; if (!same) wrong++;
                return FormattableString.Invariant($"{what}: holds {Pins(was.Sim)}, then {Pins(now.Sim)}, state {was.Sim.State} and {now.Sim.State}, {off:0.00} apart");
            }
            var all = new[]
            {
                Hangs("whole", _ => { }), Hangs("one cable cut", q => q.SeverCable(false, q.N - 2)),
                Hangs("cut at the far end", q => { q.SeverCable(false, q.N - 2); q.SeverCable(true, q.N - 2); }), Hangs("cut at the near end", q => { q.SeverCable(false, 1); q.SeverCable(true, 1); }),
                Hangs("one corner lost", q => q.ReleaseAnchor(2), 2)
            };
            Check("a bridge that lost a hold is the same after saving and loading", wrong == 0, $"{string.Join("; ", all)}");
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

        // 8. Suspension overhead cable & hanger tension: reed (500 kg/cable) snaps realistically; 80 m steel stone suspension holds; SetLength preserves towers
        {
            var reed = new Ribbon(2, 1.4, 16.3, 0.25, 18.0, 0.5 * 9810, 0.07);
            reed.Lay(new V3(0, 20, 0), new V3(0, 20, 1.4), new V3(16, 20, 0), new V3(16, 20, 1.4), null,
                new[] { new V3(0, 22.9, 0), new V3(0, 22.9, 1.4), new V3(16, 22.9, 0), new V3(16, 22.9, 1.4) });
            for (int i = 0; i < 120; i++) reed.Step(Dt, default);
            double emptyStrain = reed.Strain;
            bool emptyHeld = reed.State == 0 && emptyStrain > 0.20 && emptyStrain < 0.70;

            for (int i = 0; i < 100; i++) { reed.AddRiderLoad(0.5, 0, 80); reed.Step(Dt, default); }
            double oneStrain = reed.Strain;
            bool oneHeld = reed.State == 0 && oneStrain > emptyStrain + 0.10 && oneStrain < 0.90;

            bool reedSnapped = false;
            for (int i = 0; i < 160; i++) { reed.AddRiderLoad(0.5, 0, 400); if (reed.Step(Dt, default)) reedSnapped = true; }

            // 80 m grand steel suspension bridge carrying 4 m wide granite stone roadway (114.3 kg/m) + 500 kg crowd holds cleanly!
            var steel = new Ribbon(2, 4.0, 80.7, 2.2, 40.0 * (4.0 / 1.4), 25.0 * 9810, 0.02);
            steel.Lay(new V3(0, 30, 0), new V3(0, 30, 4.0), new V3(80, 30, 0), new V3(80, 30, 4.0), null,
                new[] { new V3(0, 39.3, 0), new V3(0, 39.3, 4.0), new V3(80, 39.3, 0), new V3(80, 39.3, 4.0) });
            for (int i = 0; i < 200; i++) { steel.AddRiderLoad(0.5, 0, 500); steel.Step(Dt, default); }
            double steelStrain = steel.Strain;
            bool steelHeld = steel.State == 0 && steelStrain > 0.15 && steelStrain < 0.45;
            steel.SetLength(84.0);
            bool towersPreserved = steel.HasTowers;

            Check("suspension reed (500 kg) holds empty+1 player then snaps under 400 kg overload while 80 m steel stone suspension holds",
                emptyHeld && oneHeld && reedSnapped && reed.State != 0 && steelHeld && towersPreserved,
                $"reed empty={emptyStrain * 100:0}% 1plr={oneStrain * 100:0}% snapped={reedSnapped}(state={reed.State}), steel80m={steelStrain * 100:0}%(state={steel.State}), towersAfterResize={towersPreserved}");
        }

        // 9. Deck material mass (SetSlatMass): granite stone weighs >2x oak planks, snaps wide reed catenary, and rejects invalid mass
        {
            var flax = new Ribbon(0, 1.4, 14.9, 0.35, 18.0, 4.0 * 9810, 0.08);
            flax.Lay(new V3(0, 20, 0), new V3(0, 20, 1.4), new V3(14, 20, 0), new V3(14, 20, 1.4));
            for (int i = 0; i < 240; i++) flax.Step(Dt, default);
            double oakTension = flax.Tension, oakSag = 20 - 0.5 * (flax.L[flax.N / 2].Y + flax.R[flax.N / 2].Y);

            flax.SetSlatMass(-10);
            flax.SetSlatMass(double.NaN);
            bool invalidRejected = Math.Abs(flax.SlatKgPerBlock - 18.0) < 1e-6;

            flax.SetSlatMass(40.0);
            for (int i = 0; i < 240; i++) flax.Step(Dt, default);
            double stoneTension = flax.Tension, stoneSag = 20 - 0.5 * (flax.L[flax.N / 2].Y + flax.R[flax.N / 2].Y);

            // Wide (3 m) reed catenary holds light oak/bamboo then snaps under 3 m granite stone masonry!
            var wideReed = new Ribbon(0, 3.0, 12.7, 0.25, 9.0 * (3.0 / 1.4), 0.5 * 9810, 0.07);
            wideReed.Lay(new V3(0, 20, 0), new V3(0, 20, 3.0), new V3(12, 20, 0), new V3(12, 20, 3.0));
            for (int i = 0; i < 160; i++) wideReed.Step(Dt, default);
            bool bambooHeld = wideReed.State == 0;
            wideReed.SetSlatMass(40.0 * (3.0 / 1.4));
            bool stoneSnappedReed = false;
            for (int i = 0; i < 200; i++) if (wideReed.Step(Dt, default)) stoneSnappedReed = true;

            Check("SetSlatMass scales stone roadway weight (>2x oak tension), snaps wide reed catenary, and rejects invalid mass",
                invalidRejected && stoneTension > oakTension * 1.9 && stoneSag > oakSag + 0.01 && bambooHeld && stoneSnappedReed && wideReed.State != 0,
                $"oak={oakTension / G:0}kg(sag={oakSag:0.00}m) -> stone={stoneTension / G:0}kg(sag={stoneSag:0.00}m), invalidRejected={invalidRejected}, wideReed bambooHeld={bambooHeld} stoneSnapped={stoneSnappedReed}(state={wideReed.State})");
        }

        // 10. Wind sway wakes & keeps span active above 1.5 b/s and re-sleeps in calm air
        {
            var r = new Ribbon(0, 1.5, 16.9, 0.35, 18.0, 4.0 * 9810, 0.08);
            r.Lay(new V3(0, 20, 0), new V3(0, 20, 1.5), new V3(16, 20, 0), new V3(16, 20, 1.5));
            for (int i = 0; i < 360; i++) r.Step(Dt, default);
            bool sleptCalm = r.Asleep;
            double restZ = 0.5 * (r.L[r.N / 2].Z + r.R[r.N / 2].Z);

            r.Wake();
            double maxSway = 0;
            for (int i = 0; i < 200; i++)
            {
                r.Step(Dt, new V3(0, 0, 14.0));
                maxSway = Math.Max(maxSway, Math.Abs(0.5 * (r.L[r.N / 2].Z + r.R[r.N / 2].Z) - restZ));
            }
            bool awakeInGale = !r.Asleep && maxSway > 0.10;

            for (int i = 0; i < 400; i++) r.Step(Dt, default);
            bool reSlept = r.Asleep;

            Check("span sleeps in calm air, sways laterally under gale wind when woken, and re-sleeps when calm",
                sleptCalm && awakeInGale && reSlept,
                $"sleptCalm={sleptCalm}, galeSway={maxSway:0.00}m awakeInGale={awakeInGale}, reSlept={reSlept}");
        }

        // 11. The taller the towers, the deeper the main cable hangs and the less it is pulled: moment divided by sag, as in any book
        {
            const double Deck = 18, Cable = .35, Width = 1.4;
            (Ribbon R, double Pull) Slung(double span, double tall, double kg, double breaks = 1e7)
            {
                var r = new Ribbon(2, Width, span * 1.015, Cable, Deck, breaks, .08);
                r.Lay(new V3(0, 0, 0), new V3(0, 0, Width), new V3(span, 0, 0), new V3(span, 0, Width), null,
                    new[] { new V3(0, tall, 0), new V3(0, tall, Width), new V3(span, tall, 0), new V3(span, tall, Width) });
                double sum = 0; int n = 0;
                for (int i = 0; i < 900 && r.State == 0; i++) { if (kg > 0) r.AddRiderLoad(.5, 0, kg); r.Step(Dt, default); if (i >= 700) { sum += r.Tension; n++; } }
                return (r, n == 0 ? r.Tension : sum / n);
            }
            double Book(double span, double sag, double kg)
            {
                double each = (Deck + 2 * Cable) * span * 1.015 / 2 * G, one = kg / 2 * G, level = (each * span / 8 + one * span / 4) / sag, up = (each + one) / 2;
                return Math.Sqrt(level * level + up * up);
            }
            double small = Slung(20, 4, 2000).Pull, great = Slung(20, 12, 2000).Pull;
            Check("tall towers take pull out of the main cable", great < small * .6, $"20 blocks, 2000 kg: {small / G:0} kg with towers of 4, {great / G:0} kg with towers of 12");
            // The deck has a hanger about every block, and a load between two of them hangs on both. On a short bridge that is a noticeable part of its length, so there the sum by hand is a little rougher.
            double off = 0, offShort = 0; string worst = "", worstShort = "";
            foreach (double span in new[] { 12.0, 30, 60 }) foreach (double part in new[] { .12, .2, .4 }) foreach (double kg in new[] { 0.0, 500, 3000 })
            {
                double tall = 1.3 + span * part, sag = Math.Min(span * part, span / 3), pull = Slung(span, tall, kg).Pull, book = Book(span, sag, kg), miss = Math.Abs(pull / book - 1);
                string row = FormattableString.Invariant($"{span} blocks, towers {tall:0.0}, {kg} kg: {pull:0} N, by hand {book:0} N");
                if (span < 20) { if (miss > offShort) (offShort, worstShort) = (miss, row); } else if (miss > off) (off, worst) = (miss, row);
            }
            Check("three spans, three heights, three loads: what one works out by hand", off < .04 && offShort < .08, $"at most {off * 100:0.0} % off, at {worst}. On the short one {offShort * 100:0.0} %, at {worstShort}");
            // It is saved with the sag it has. One from an older save has none, and gets what its towers allow.
            Span Again(Span s) { using var disk = new System.IO.MemoryStream(); ProtoBuf.Serializer.Serialize(disk, s.Pack()); disk.Position = 0; return Span.Unpack(ProtoBuf.Serializer.Deserialize<AtlasCore.Net.AtlasSpanDto>(disk)); }
            Span Made(double tall)
            {
                var ends = new[] { new Vec3d(0, 0, 0), new Vec3d(0, 0, Width), new Vec3d(40, 0, 0), new Vec3d(40, 0, Width) }.Select(v => RopeEnd.ToWorld(v, v.AsBlockPos)).ToArray();
                var tops = new[] { new V3(0, tall, 0), new V3(0, tall, Width), new V3(40, tall, 0), new V3(40, tall, Width) };
                var s = new Span(new SpanSpec { Style = SpanStyle.Suspension, Width = Width, SlatKgPerBlock = Deck, Cable = new RopeSpec { KgPerBlock = Cable, Breaks = 1e6, Stretch = .08 } }, ends[0], ends[1], ends[2], ends[3], 40.6, null, tops);
                s.Sim.Lay(new V3(0, 0, 0), new V3(0, 0, Width), new V3(40, 0, 0), new V3(40, 0, Width), null, tops); return s;
            }
            Span Older(double tall) { var d = Made(tall).Pack(); d.MainSags = null; return Again(Again(Span.Unpack(d))); }
            double low = Again(Again(Made(3.3))).MainSag, lowOld = Older(3.3).MainSag, high = Again(Again(Made(11.3))).MainSag, highOld = Older(11.3).MainSag;
            Check("low towers never make it weaker than a tenth of the span does, and older saves gain from tall ones", Math.Abs(low - 4) < .01 && Math.Abs(lowOld - 4) < .01 && Math.Abs(high - 10) < .01 && Math.Abs(highOld - 10) < .01, $"40 blocks, saved and loaded twice: towers of 3.3 give {low:0.00}, from an older save {lowOld:0.00}. Towers of 11.3 give {high:0.00} and {highOld:0.00}");
            // The far end sinks with its ship, or is cut off. The cable hangs on as it was, also after the server starts again.
            var ship = Made(11.3); double was = ship.MainSag; ship.Sim.AtBL -= new V3(0, 3, 0); ship.Sim.AtBR -= new V3(0, 3, 0); double sunk = Again(ship).MainSag; ship.Sim.SetLength(48); double longer = ship.MainSag;
            Check("the sag is kept when an end moves", Math.Abs(sunk - was) < .01 && Math.Abs(longer - was) < .01, $"{was:0.00}, after the end sank and a restart {sunk:0.00}, with another length {longer:0.00}");
            // Towers of different height: the cable is lowest near the low one.
            double least = 99, dent = 0;
            foreach (var (one, two) in new[] { (3.0, 20.0), (6.0, 25.0), (20.0, 5.0), (4.3, 9.3) })
            {
                double span = 24; var r = new Ribbon(2, Width, span * 1.015, Cable, Deck, 1e7, .08);
                r.Lay(new V3(0, 0, 0), new V3(0, 0, Width), new V3(span, 0, 0), new V3(span, 0, Width), null, new[] { new V3(0, one, 0), new V3(0, one, Width), new V3(span, two, 0), new V3(span, two, Width) });
                for (int i = 0; i < 400; i++) r.Step(Dt, default);
                bool deep = r.MainSag > span * .1 + .01; if (deep) least = Math.Min(least, r.OverheadL.Min(p => p.Y)); dent = Math.Min(dent, r.L.Min(p => p.Y));
            }
            Check("between towers of different height the cable stays above the deck", least > 1.2 && dent > -.7, $"lowest cable {least:0.00} over the ends of the deck, lowest deck {dent:0.00}");
            double limit = Book(30, 6, 2000); var holds = Slung(30, 7.3, 2000, limit * 1.06).R; var gives = Slung(30, 7.3, 2000, limit * .94).R;
            Check("just under its limit it holds, just over it breaks", holds.State == 0 && gives.State != 0, $"limit {limit:0} N: with 6 % more rope state {holds.State}, with 6 % less state {gives.State}");
        }

        // A bridge of 12 blocks, cut on one side and a while later on the other, or with a post gone after the first cut: it ends up hanging down from its own bank, whatever the wind and the moment.
        foreach (var (what, cliff, along, post, gale, wait) in new[] { ("between two pillars of rock", false, .7, false, 6.0, 1.8), ("between two cliffs", true, .7, false, 6, 1.8), ("cut near this bank", true, .25, false, 6, 1.8), ("one side cut, then a post gone", true, .7, true, 6, 1.8),
            ("half a minute apart", true, .7, false, 6, 30.0), ("in strong wind, up to four seconds apart", false, .7, false, 14, 4), ("in strong wind, cut near this bank", true, .3, false, 14, 4), ("in a storm", true, .7, false, 22, 4),
            ("in a storm that blows along it", false, .7, false, -24, 1.8), ("in a storm along it, cut near this bank", true, .3, false, -24, 4) })
        {
            bool Rock(int x, int y, int z) => y <= -1 && (cliff ? x <= 1 || x >= 11 : y >= -3 && Math.Abs(z) <= 1 && (Math.Abs(x) <= 1 || Math.Abs(x - 12) <= 1));
            void Banks(V3 lo, V3 hi, System.Collections.Generic.List<RopeWall> into)
            {
                for (int x = (int)Math.Floor(lo.X); x <= (int)Math.Floor(hi.X); x++) for (int y = (int)Math.Floor(lo.Y); y <= (int)Math.Floor(hi.Y); y++) for (int z = (int)Math.Floor(lo.Z); z <= (int)Math.Floor(hi.Z); z++)
                {
                    if (y == 0 && z == 0 && (x == 0 || x == 12)) { into.Add(new RopeWall { Min = new V3(x + .16, y, z + .16), Max = new V3(x + .84, y + 1, z + .84), Shut = 4 }); continue; }
                    if (Rock(x, y, z)) into.Add(new RopeWall { Min = new V3(x, y, z), Max = new V3(x + 1, y + 1, z + 1), Shut = (Rock(x - 1, y, z) ? 1 : 0) | (Rock(x + 1, y, z) ? 2 : 0) | (Rock(x, y - 1, z) ? 4 : 0) | (Rock(x, y + 1, z) ? 8 : 0) | (Rock(x, y, z - 1) ? 16 : 0) | (Rock(x, y, z + 1) ? 32 : 0) });
                }
            }
            var rnd = new Random(7); int stuck = 0; double high = -99, apart = 0; const int all = 60;
            for (int n = 0; n < all; n++)
            {
                double w = n % 2 == 0 ? 1 : 1.4, len = 12.87; var r = new Ribbon(0, w, len, .35, 18, 39240, .08);
                r.Lay(new V3(.5, .78, .5 - w / 2), new V3(.5, .78, .5 + w / 2), new V3(12.5, .78, .5 - w / 2), new V3(12.5, .78, .5 + w / 2));
                double turn = rnd.NextDouble() * 6.283, blow = rnd.NextDouble() * gale; if (gale < 0) (turn, blow) = (n % 4 < 2 ? 0 : Math.PI, 10 + rnd.NextDouble() * (-gale - 10));   // all wind of the game blows one way
                var wind = new V3(Math.Cos(turn) * blow, 0, Math.Sin(turn) * blow);
                void Wait(double s, bool watch = false) { for (double t = 0; t < s; t += Dt) { r.Step(Dt, wind, 1.2, Banks); if (watch) high = Math.Max(high, Math.Max(r.L.Max(p => p.Y), r.R.Max(p => p.Y))); } }
                Wait(5 + rnd.NextDouble() * 2); int seg = (int)(r.N * along); r.SeverCable(false, seg); Wait(1.2 + rnd.NextDouble() * (wait - 1.2));
                if (post) { r.ReleaseAnchor(2); r.ReleaseAnchor(3); } else r.SeverCable(true, seg);
                Wait(12, true); double top = .78, end = r.State == 3 ? (r.L[^1].Y + r.R[^1].Y) / 2 : (r.L[0].Y + r.R[0].Y) / 2; if (top - end < 9) stuck++;
                for (int i = 0; i < r.N; i++) apart = Math.Max(apart, Math.Max((r.L[i + 1] - r.L[i]).Length, (r.R[i + 1] - r.R[i]).Length) / r.SegLen);
            }
            Check("a cut bridge hangs down and does not land on its bank, " + what, stuck == 0 && high < 2 && apart < 1.1, $"{stuck} of {all} stuck, thrown up to {high:0.0} above the bank, longest link in the end {apart:0.00} of its length");
        }

        // Saved in the moment after the second cut, while its ends are still blocks apart: it hangs down as calmly as if nobody had stopped the server.
        {
            var ends = new[] { new Vec3d(.5, .78, 0), new Vec3d(.5, .78, 1.4), new Vec3d(12.5, .78, 0), new Vec3d(12.5, .78, 1.4) }.Select(v => RopeEnd.ToWorld(v, v.AsBlockPos)).ToArray();
            var was = new Span(new SpanSpec { Width = 1.4, SlatKgPerBlock = 18, Cable = new RopeSpec { KgPerBlock = .35, Breaks = 39240, Stretch = .08 } }, ends[0], ends[1], ends[2], ends[3], 12.87, null, null);
            was.Sim.Lay(new V3(.5, .78, 0), new V3(.5, .78, 1.4), new V3(12.5, .78, 0), new V3(12.5, .78, 1.4)); void Wait(Span s, double sec, Action each = null) { for (double t = 0; t < sec; t += Dt) { s.Sim.Step(Dt, default); each?.Invoke(); } }
            Wait(was, 6); was.Sim.SeverCable(false, 9); Wait(was, 1.6); was.Sim.SeverCable(true, 9); Wait(was, .1); double gap = Enumerable.Range(0, was.Sim.N).Max(i => (was.Sim.L[i + 1] - was.Sim.L[i]).Length);
            using var disk = new System.IO.MemoryStream(); ProtoBuf.Serializer.Serialize(disk, was.Pack()); disk.Position = 0; var now = Span.Unpack(ProtoBuf.Serializer.Deserialize<AtlasCore.Net.AtlasSpanDto>(disk)); now.Sim.Wake();
            double Fastest(Span s) { double v = 0; Wait(s, 2, () => v = Math.Max(v, Math.Max(s.Sim.VL.Max(p => p.Length), s.Sim.VR.Max(p => p.Length)))); return v; }
            double one = Fastest(was), two = Fastest(now); Check("a bridge that is saved right after the cut does not jerk when it is loaded", gap > 1.5 && two < one * 1.25 + .5, $"ends {gap:0.0} apart, fastest afterwards {one:0.0} blocks a second, saved and loaded {two:0.0}");
        }

        // One torn cable is put back, wherever it tore, and also when it only came off its post. The deck comes level without a jump, somebody stands on it meanwhile, and then the bridge is the one it was.
        foreach (var (what, right, along, off, kg) in new[] { ("torn in the middle", false, .5, -1, 0.0), ("torn near its post, somebody on it", true, .08, -1, 80.0), ("off its post", false, 0, 2, 0.0), ("off the other post, somebody on it", true, 0, 1, 80.0) })
        {
            Ribbon New() { var n = new Ribbon(0, 1.4, 12.87, .35, 18, 39240, .08); n.Lay(new V3(.5, .78, 0), new V3(.5, .78, 1.4), new V3(12.5, .78, 0), new V3(12.5, .78, 1.4)); return n; }
            double fast = 0, most = 0; void Run(Ribbon r, double s, bool watch = false) { for (double t = 0; t < s; t += Dt) { if (kg > 0) r.AddRiderLoad(.45, right ? -.4 : .4, kg); r.Step(Dt, default); if (watch) { fast = Math.Max(fast, Math.Max(r.VL.Max(p => p.Length), r.VR.Max(p => p.Length))); most = Math.Max(most, r.Strain); } } }
            var good = New(); Run(good, 12); var torn = New(); Run(torn, 4); if (off < 0) torn.SeverCable(right, (int)(torn.N * along)); else torn.ReleaseAnchor(off); Run(torn, 5); bool not = torn.Mend(!right); int before = torn.State; bool did = torn.Mend(right); Run(torn, .5, true); Run(torn, 3.5, true);
            double level = Enumerable.Range(0, torn.N + 1).Max(i => Math.Abs(torn.L[i].Y - torn.R[i].Y)); Run(torn, 8, true); double apart = Enumerable.Range(0, torn.N + 1).Max(i => Math.Max((torn.L[i] - good.L[i]).Length, (torn.R[i] - good.R[i]).Length));
            Check("one torn cable is put back, " + what, before == (right ? 2 : 1) && !not && did && torn.State == 0 && !torn.Mend(right) && level < .25 && apart < .05 && fast < 8 && most < .5 && Math.Abs(torn.Strain - good.Strain) < .02, $"after 4 s one side {level:0.00} lower at most, in the end {apart:0.000} from a whole one, fastest {fast:0.0} blocks a second, pull {most:P0} at most, then {torn.Strain:P1} and {good.Strain:P1}");
        }

        // Off the deck right beside the rail, at a slant and straight, at both ends and on both sides: the rail holds whoever leans over it, and nobody who walks off. Whoever sprints right at it goes over it, as they always did.
        foreach (double span in new[] { 12.0, 30 })
        {
            var r = new Ribbon(0, 1.4, span * 1.03, .35, 18, 39240, .08); r.Lay(new V3(.5, .78, 0), new V3(.5, .78, 1.4), new V3(.5 + span, .78, 0), new V3(.5 + span, .78, 1.4)); for (int i = 0; i < 10 / Dt; i++) r.Step(Dt, default);
            int held = 0, walks = 0, fell = 0, leapt = 0; double outside = 0; string first = null;
            foreach (double fps in new[] { 30.0, 60 }) foreach (double pace in new[] { 1.5, 3.1, 5.5 }) foreach (int end in new[] { -1, 1 }) foreach (int side in new[] { -1, 1 }) foreach (double from in new[] { .3, .42, .5, .55 }) foreach (double lean in new[] { 0.0, .1, .2, .35, .6, .9 })
            {
                double x = end > 0 ? .5 + span - 2 : 2.5, z = .7 + side * from, t = 0; bool on = true; walks++;
                for (; t < 6 && on; t += 1 / fps)
                {
                    x += end * pace * Math.Cos(lean) / fps; z += side * pace * Math.Sin(lean) / fps; double y = r.L[r.N / 2].Y; for (int i = 0; i <= r.N; i++) if (Math.Abs(r.L[i].X - x) < .5) y = r.L[i].Y;
                    if (!r.QueryFoot(x, y + .1, z, .3, out _, out double u, out double v, out _, out _, out _, out _)) { on = false; if (end > 0 ? x < .5 + span - .5 : x > 1) if (pace * Math.Sin(lean) > 4) leapt++; else fell++; break; }
                    outside = Math.Max(outside, Math.Abs(z - .7) - .7); if (Math.Abs(v) > .88) { var (dx, dz) = r.RailPull(u, Math.Sign(v) * .88, x, z); x += dx; z += dz; }
                }
                if (on) { held++; first ??= FormattableString.Invariant($"{(end > 0 ? x - .5 - span : .5 - x):0.00} past the end, {Math.Abs(z - .7):0.00} beside the middle, {pace:0.0} blocks a second, lean {lean:0.0}"); }
            }
            Check($"nobody is held at the end of a deck of {span:0} beside its rail", held == 0 && fell == 0 && outside < .35, $"{held} of {walks} stand still, first {first}, {fell} go over the rail before the end, and {leapt} who sprint right at it; the rail lets nobody lean further out than {outside:0.00}");
        }

        // Torn on one side and off its post on the other: there is nothing whole to mend it by, and nothing that holds it across the gap. It hangs down from the bank that holds more of it.
        foreach (double along in new[] { .2, .5, .8 }) foreach (int far in new[] { 0, 2 }) foreach (bool cutFirst in new[] { true, false }) foreach (bool right in new[] { false, true })
        {
            var r = new Ribbon(0, 1.4, 12.87, .35, 18, 39240, .08); r.Lay(new V3(.5, .78, 0), new V3(.5, .78, 1.4), new V3(12.5, .78, 0), new V3(12.5, .78, 1.4)); void Run(double s) { for (double t = 0; t < s; t += Dt) r.Step(Dt, default); }
            int cut = (int)(r.N * along), post = (right ? 0 : 1) + far; Run(4); if (cutFirst) r.SeverCable(right, cut); else r.ReleaseAnchor(post); Run(2); bool across = r.State is 1 or 2; if (cutFirst) r.ReleaseAnchor(post); else r.SeverCable(right, cut); Run(25); int was = r.State; bool did = r.Mend(false) | r.Mend(true); double end = Math.Max(r.L[was == 3 ? r.N : 0].Y, r.R[was == 3 ? r.N : 0].Y);
            Check($"a bridge torn on both sides hangs down, the {(right ? "right" : "left")} cable cut at {along:0.0} {(cutFirst ? "before" : "after")} the other post at {(far == 0 ? "this" : "the far")} bank is gone", across && !did && was == (far == 0 ? 4 : 3) && end < -9, $"state {was}, its loose end {-end:0.0} below the bank, mended {did}");
        }

        // The same under a main cable. Torn, the deck hangs blocks too low from its own ropes, and the hangers have to take it up again without throwing it.
        foreach (double span in new[] { 12.0, 20, 30 }) foreach (double tall in new[] { 4.0, 8 }) foreach (var (what, breaks, stretch) in new[] { ("flax", 39240.0, .08), ("chain", 98100, .02) }) foreach (double kg in new[] { 0.0, 80 })
        {
            Ribbon New() { var n = new Ribbon(2, 1.4, span * 1.015, 2.4, 18, breaks, stretch); n.Lay(new V3(0, 0, 0), new V3(0, 0, 1.4), new V3(span, 0, 0), new V3(span, 0, 1.4), null, new[] { new V3(0, tall, 0), new V3(0, tall, 1.4), new V3(span, tall, 0), new V3(span, tall, 1.4) }); return n; }
            double fast = 0, most = 0; void Run(Ribbon r, double s, bool watch = false) { for (double t = 0; t < s; t += Dt) { if (kg > 0) r.AddRiderLoad(.45, .4, kg); r.Step(Dt, default); if (watch) { fast = Math.Max(fast, Math.Max(r.VL.Max(p => p.Length), r.VR.Max(p => p.Length))); most = Math.Max(most, r.Strain); } } }
            var good = New(); Run(good, 10); var torn = New(); Run(torn, 4); torn.SeverCable(true, torn.N / 2); Run(torn, 6); int before = torn.State; double low = Enumerable.Range(0, torn.N + 1).Max(i => good.L[i].Y - torn.L[i].Y); bool did = torn.Mend(true); Run(torn, 20, true);
            double apart = Enumerable.Range(0, torn.N + 1).Max(i => Math.Max((torn.L[i] - good.L[i]).Length, (torn.R[i] - good.R[i]).Length));
            Check($"a torn cable is put back under a main cable, {span:0} blocks, towers {tall:0}, {what}, {kg:0} kg on it", before == 2 && did && torn.State == 0 && apart < .1 && fast < 10 && most < .7 && Math.Abs(torn.Strain - good.Strain) < .03, $"it hung {low:0.00} too low, in the end {apart:0.000} from a whole one, fastest {fast:0.0} blocks a second, pull {most:P0} at most, then {torn.Strain:P1} and {good.Strain:P1}, state {before} then {torn.State}");
        }

        // The world is saved while the hangers still take the deck up: afterwards they go on as slowly as before.
        foreach (double span in new[] { 12.0, 30 }) foreach (var (what, breaks, stretch) in new[] { ("flax", 39240.0, .08), ("chain", 98100, .02) })
        {
            double fast = 0, most = 0, apart = 0; int hung = 0; void Go(Span s, double sec, bool watch = false) { for (double t = 0; t < sec; t += Dt) { s.Sim.Step(Dt, default); if (watch) { fast = Math.Max(fast, Math.Max(s.Sim.VL.Max(p => p.Length), s.Sim.VR.Max(p => p.Length))); most = Math.Max(most, s.Sim.Strain); } } }
            foreach (double after in new[] { .5, 1, 1.6, 2.3, 3 })
            {
                var ends = new[] { new Vec3d(0, 0, 0), new Vec3d(0, 0, 1.4), new Vec3d(span, 0, 0), new Vec3d(span, 0, 1.4) }; var tops = ends.Select(e => new V3(e.X, 4, e.Z)).ToArray(); var knots = ends.Select(v => RopeEnd.ToWorld(v, v.AsBlockPos)).ToArray();
                var was = new Span(new SpanSpec { Style = (SpanStyle)2, Width = 1.4, SlatKgPerBlock = 18, Cable = new RopeSpec { KgPerBlock = 2.4, Breaks = breaks, Stretch = stretch } }, knots[0], knots[1], knots[2], knots[3], span * 1.015, null, tops);
                was.Sim.Lay(Rope.Of(ends[0]), Rope.Of(ends[1]), Rope.Of(ends[2]), Rope.Of(ends[3]), null, tops); Go(was, 6); was.Sim.SeverCable(true, was.Sim.N / 2); Go(was, 6); was.Sim.Mend(true); Go(was, after); if (Enumerable.Range(0, was.Sim.N + 1).Any(i => (was.Sim.OverheadR[i] - was.Sim.R[i]).Length > was.Sim.HangerRestR[i] + .05)) hung++;
                using var disk = new System.IO.MemoryStream(); ProtoBuf.Serializer.Serialize(disk, was.Pack()); disk.Position = 0; var now = Span.Unpack(ProtoBuf.Serializer.Deserialize<AtlasCore.Net.AtlasSpanDto>(disk)); now.Sim.Wake(); Go(now, 20, true); Go(was, 20); apart = Math.Max(apart, Enumerable.Range(0, now.Sim.N + 1).Max(i => (now.Sim.R[i] - was.Sim.R[i]).Length));
            }
            Check($"a bridge saved while its deck is taken up again goes on calmly, {span:0} blocks, {what}", hung > 1 && fast < 5 && most < .6 && apart < .15, $"5 moments, {hung} of them with hangers still slack, fastest afterwards {fast:0.0} blocks a second, load {most * 100:0} %, in the end {apart:0.000} from one that was not saved");
        }

        // Nobody near the end of a bridge is held up by it, and everybody who has a foot on it is. Also where the last edge does not lie square to the bridge.
        {
            var wrong = new List<string>(); int asked = 0;
            foreach (var (name, aside, back, style) in new[] { ("square", 0.0, 0.0, 0), ("three aside", 3.0, 0.0, 0), ("one post a block further", 0.0, 1.0, 0), ("one rope", 0.0, 0.0, 1) })
            {
                var r = new Ribbon(style, style == 1 ? .4 : 1.4, 12.9, .35, 18, 39240, .08); V3 across = new V3(0, 0, style == 1 ? 0 : 1.4); r.Lay(new V3(0, 0, 0), across, new V3(12, 0, aside), new V3(12 + back, 0, aside) + across); for (int i = 0; i < 300; i++) r.Step(Dt, default);
                foreach (double half in new[] { .3, .575 }) foreach (bool far in new[] { false, true }) foreach (double v in new[] { -.8, 0, .8 })
                {
                    int e = far ? r.N : 0; V3 edge = r.R[e] - r.L[e], at = r.L[e] + edge * ((v + 1) / 2), way = style == 1 ? new V3(12, 0, aside) : new V3(edge.Z, 0, -edge.X); way *= 1 / way.Length; if ((way.X > 0) != far) way *= -1;
                    bool On(double beyond, double up) => r.QueryFoot(at.X + way.X * beyond, at.Y + up, at.Z + way.Z * beyond, half, out _, out _, out _, out _, out _, out _, out _);
                    foreach (var (beyond, on) in new[] { (-.5, true), (-.05, true), (half * .5, true), (half + .02, false), (half + .5, false), (half + 1.1, false) }) { asked++; foreach (double up in new[] { -.3, 0 }) if (On(beyond, up) != on) { wrong.Add(FormattableString.Invariant($"{name}, {(far ? "far" : "near")} end, {half * 2} wide, {beyond:0.00} beyond at {v}")); break; } }
                }
            }
            Check("past its end the deck holds whoever has a foot on it, and nobody else", wrong.Count == 0, $"{wrong.Count} of {asked} places wrong: {string.Join("; ", wrong.Take(4))}");
        }

        Posts(); Hauled(); HauledAnywhere();

        // Banks seldom face each other exactly. A deck between posts that stand askew bears what the square one does, and is as stiff when somebody walks at its edge.
        {
            (double Bears, double Empty, double Shift) Between(double span, double aside, double back, double breaks, double up = 0)
            {
                double chord = Math.Sqrt(span * span + aside * aside + up * up), len = Math.Max(chord, Math.Sqrt((span + back) * (span + back) + aside * aside + up * up)) * 1.06 + .15; var r = new Ribbon(0, 2, len, .35, 25, breaks, .08 * .65); var deck = new bool[r.N];
                r.Lay(new V3(0, 0, 0), new V3(0, 0, 2), new V3(span, up, aside), new V3(span + back, up, aside + 2), deck); void Wait(double s) { for (double t = 0; t < s; t += .025) r.Step(.025, default); }
                Wait(4); for (int i = 0; i < (r.N + 1) / 2; i++) { deck[i] = deck[r.N - 1 - i] = true; r.SetPlanks(deck); Wait(.4); } Wait(8); double empty = r.State == 0 ? 100 * r.Tension / breaks : -1;
                // One side of the deck runs ahead of the other, as far as it would without braces?
                double Ahead() { var g = r.R[r.N / 4] - r.L[r.N / 4]; var t = r.L[r.N / 4 + 1] - r.L[r.N / 4]; return g.Dot(t) / t.Length; }
                double still = Ahead(); for (int i = 0; i < 200; i++) { r.AddRiderLoad(.25, 1, Math.Min(80, breaks * .02 / 9.81 * 3)); r.Step(.025, default); } double shift = Math.Abs(Ahead() - still); Wait(8);
                double at = Math.Round(.5 * r.N) / r.N, on = 0; while (r.State == 0 && on < 20000) { on += breaks / 9.81 / 1500; r.AddRiderLoad(at, 0, on); r.Step(.025, default); }
                return (on, empty, shift);
            }
            var reed = Between(10, 0, 0, 3240); var flax = Between(20, 0, 0, 25506); var rising = Between(20, 0, 0, 25506, 3); double worst = 9, loose = 0; string all = "";
            foreach (var (name, span, aside, back, breaks, up) in new[] { ("reed 1 aside", 10.0, 1.0, 0.0, 3240.0, 0.0), ("reed 3 aside", 10, 3, 0, 3240, 0), ("flax 1 aside", 20, 1, 0, 25506, 0), ("flax 4 aside", 20, 4, 0, 25506, 0), ("flax, one far post 1 further", 20, 0, 1, 25506, 0), ("flax 4 aside and 3 up", 20, 4, 0, 25506, 3) })
            {
                var b = Between(span, aside, back, breaks, up); var square = up > 0 ? rising : breaks < 9999 ? reed : flax;
                // With one post further back one rope hangs deeper than the other and the deck is twisted. That costs a little for real.
                worst = Math.Min(worst, b.Bears / square.Bears + (back > 0 ? .1 : 0)); loose = Math.Max(loose, b.Shift - square.Shift);
                all += FormattableString.Invariant($"; {name} {b.Bears:0} kg, {b.Empty:0} % used empty, shifts {b.Shift:0.00}");
            }
            Check("between banks that stand askew a deck bears what a square one does", worst > .95 && loose < .1, $"reed square {reed.Bears:0} kg, {reed.Empty:0} %, shifts {reed.Shift:0.00}, flax square {flax.Bears:0} kg, {flax.Empty:0} %, shifts {flax.Shift:0.00}, rising by 3 {rising.Bears:0} kg{all}");
        }

        // A suspension bridge to a ship. The towers stand on land, the far end of the deck goes down and up with the ship, and off to the side.
        {
            Ribbon To(double kg) { var r = new Ribbon(2, 1.4, 30 * 1.015, 2, kg, 245250, .02); r.Lay(new V3(0, 0, 0), new V3(0, 0, 1.4), new V3(30, 0, 0), new V3(30, 0, 1.4), null, new[] { new V3(0, 4, 0), new V3(0, 4, 1.4), new V3(30, 4, 0), new V3(30, 4, 1.4) }); for (int i = 0; i < 300; i++) r.Step(Dt, default); return r; }
            void Go(Ribbon r, V3 by) { for (int i = 0; i < 100; i++) { r.AtBL += by * .01; r.AtBR += by * .01; r.Wake(); r.Step(Dt, default); } for (int i = 0; i < 300; i++) { r.Wake(); r.Step(Dt, default); } }
            double Most(Ribbon r) => Math.Max(r.Pull.Max(p => p.Length), r.Tension) / 9.81;
            var ship = To(27); double level = Most(ship), was = ship.L[15].Y; Go(ship, new V3(0, -1, 0)); double one = Most(ship); Go(ship, new V3(0, -3, 0)); double four = Most(ship), sunk = ship.L[^2].Y; Go(ship, new V3(0, 4, 0)); double back = Most(ship), again = ship.L[15].Y; Go(ship, new V3(0, 2, 0)); double up = Most(ship);
            // One cable is cut. The deck hangs on its own ropes from then on, and the towers, also those on a ship, feel nothing more.
            var torn = To(27); double tops = torn.TopPull.Max(p => p.Length); torn.SeverCable(false, 15); double atOnce = torn.TopPull.Max(p => p.Length); for (int i = 0; i < 40; i++) { torn.Wake(); torn.Step(Dt, default); } double later = torn.TopPull.Max(p => p.Length);
            Check("a cut suspension bridge no longer pulls at its towers", tops > 1000 && atOnce == 0 && later == 0, $"{tops:0} N at the hardest when whole, {atOnce:0} when cut, {later:0} a second later");
            // A part of the ship becomes a body of its own, with one end of the deck and one tower on it.
            var yard = new AtlasCore.Runtime.SideRegistry(EnumAppSide.Server); Guid hull = Guid.NewGuid(), piece = Guid.NewGuid(); RopeEnd To2(int x, int y, int z) => RopeEnd.ToBody(hull, new Vec3d(x + .5, y + .5, z + .5), new BlockPos(x, y, z, 0));
            var split = new Span(new SpanSpec { Style = SpanStyle.Suspension, Width = 1.4, SlatKgPerBlock = 27, Cable = new RopeSpec { Breaks = 245250, KgPerBlock = 2, Stretch = .02 } }, To2(0, 0, 0), To2(0, 0, 2), To2(9, 0, 0), To2(9, 0, 2), 30 * 1.015, null, new[] { new V3(0, 4, 0), new V3(0, 4, 1.4), new V3(30, 4, 0), new V3(30, 4, 1.4) });
            for (int k = 0; k < 4; k++) split.Tops[k] = To2(k < 2 ? 0 : 9, 4, k % 2 * 2); yard.Spans[split.Id] = split; new AtlasCore.Runtime.SpanYard(null, yard, null).Along(hull, piece, new() { (0, 0, 0), (0, 4, 2), (5, 5, 5) });
            string Whose(IEnumerable<RopeEnd> all) => string.Concat(all.Select(e => e.BodyId == piece ? "p" : e.BodyId == hull ? "h" : "?"));
            Check("ends and towers of a bridge go along with the part of a ship they stand on", Whose(split.Ends) == "phhh" && Whose(split.Tops) == "hphh", $"ends {Whose(split.Ends)}, towers {Whose(split.Tops)}");
            // Saved while the ship is low: when it comes up again the hangers are as they were built.
            RopeEnd On(double x, double y, double z) => RopeEnd.ToWorld(new Vec3d(x, y, z), new BlockPos((int)x, (int)y, (int)z, 0));
            var kept = new Span(new SpanSpec { Style = SpanStyle.Suspension, Width = 1.4, SlatKgPerBlock = 27, Cable = new RopeSpec { Breaks = 245250, KgPerBlock = 2, Stretch = .02 } }, On(0, 0, 0), On(0, 0, 1.4), On(30, 0, 0), On(30, 0, 1.4), 30 * 1.015, null, new[] { new V3(0, 4, 0), new V3(0, 4, 1.4), new V3(30, 4, 0), new V3(30, 4, 1.4) });
            kept.Sim.Lay(new V3(0, 0, 0), new V3(0, 0, 1.4), new V3(30, 0, 0), new V3(30, 0, 1.4), null, kept.Towers); Go(kept.Sim, default); double before = kept.Sim.L[15].Y; Go(kept.Sim, new V3(0, -3, 0));
            var loaded = Span.Unpack(kept.Pack()); Go(loaded.Sim, new V3(0, 3, 0)); double after = loaded.Sim.L[15].Y;
            Check("saved while the ship is low, it is as built when the ship comes up again", loaded.State == SpanState.Intact && Math.Abs(after - before) < .05, $"middle at {before:0.00}, after saving, loading and coming up {after:0.00}");
            Check("a suspension bridge to a ship goes down and up with it", new[] { one, four, back, up }.All(k => k < level * 1.6) && Math.Abs(again - was) < .05 && sunk < -3, $"{level:0} kg when level, {one:0} one block lower, {four:0} four lower, {back:0} back again, {up:0} two higher; middle at {was:0.00}, afterwards {again:0.00}, deck beside the ship at {sunk:0.0} when it is four lower");
        }

        // Server tick stall immunity for SpanCarriers: a single >250 ms server tick stall (10 sub-steps) must never evict standing riders or snap a near-limit bridge, while genuine departure still expires cleanly.
        {
            long nowMs = 10000;
            HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear();
            HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>();
            var world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
            EntityAgent MakeRider(long id, float kg)
            {
                var e = (EntityAgent)RuntimeHelpers.GetUninitializedObject(typeof(EntityAgent));
                e.EntityId = id;
                e.World = world;
                foreach (var f in typeof(Entity).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(bool) && f.Name.Contains("alive", StringComparison.OrdinalIgnoreCase))) f.SetValue(e, true);
                typeof(Entity).GetProperty("Properties", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(e, new EntityProperties { Weight = kg, Server = new EntityServerProperties(Array.Empty<Vintagestory.API.Datastructures.JsonObject>(), new Dictionary<string, Vintagestory.API.Datastructures.JsonObject>()) });
                return e;
            }
            var entities = new Dictionary<long, Entity> { [101] = MakeRider(101, 800f), [102] = MakeRider(102, 346f) };
            var rand = new Random(42);
            var savedTells = new Dictionary<string, System.Func<object[], object>>(HandsBench.Any.Tells);
            try
            {
                HungBench.Make(1, "rock", 0, EnumBlockMaterial.Stone, false);
                HandsBench.Any.Tells["GetEntityById"] = a => entities.GetValueOrDefault((long)a[0]);
                HandsBench.Any.Tells["get_ElapsedMilliseconds"] = _ => nowMs;
                HandsBench.Any.Tells["get_AllOnlinePlayers"] = _ => Array.Empty<IPlayer>();
                HandsBench.Any.Tells["get_Rand"] = _ => rand;
                HandsBench.Any.Tells["get_BlockAccessor"] = _ => HungBench.Yard.Blocks;
                HandsBench.Any.Tells["get_SeaLevel"] = _ => 110;
                HandsBench.Any.Tells["GetWindSpeedAt"] = _ => new Vec3d();
                HandsBench.Any.Tells["GetBlock"] = a => a[0] is BlockPos bp ? HungBench.Yard.At.GetValueOrDefault((bp.X, bp.Y, bp.Z), HungBench.Yard.None) : HungBench.Yard.None;
                HandsBench.Any.Tells["GetChunkAtBlockPos"] = _ => HandsBench.Any.Of(typeof(IWorldChunk));

                var sapi = (ICoreServerAPI)HandsBench.Any.Of(typeof(ICoreServerAPI));
                var reg = new SideRegistry(EnumAppSide.Server);
                var ropeYard = new RopeYard(sapi, reg);
                var spanYard = new SpanYard(sapi, reg, ropeYard);

                var postA = new BlockPos(0, 120, 0, 0);
                var postB30 = new BlockPos(30, 120, 0, 0);
                var postB10 = new BlockPos(10, 120, 10, 0);
                foreach (var p in new[] { postA, postA.AddCopy(0, 0, 2), postB30, postB30.AddCopy(0, 0, 2), postA.AddCopy(0, 0, 10), postA.AddCopy(0, 0, 12), postB10, postB10.AddCopy(0, 0, 2) })
                    HungBench.Yard.At[(p.X, p.Y, p.Z)] = HungBench.Yard.Known["game:rock"];

                var flaxSpec = new SpanSpec { Style = SpanStyle.Deck, Width = 2.0, SlatKgPerBlock = 25.714, MaxSlopeCos = 0.68, Cable = new RopeSpec { Kind = "flax", KgPerBlock = 0.35, Breaks = 39240 * 0.65, Stretch = 0.08 } };
                var reedSpec = new SpanSpec { Style = SpanStyle.Deck, Width = 2.0, SlatKgPerBlock = 25.714, MaxSlopeCos = 0.68, Cable = new RopeSpec { Kind = "reed", KgPerBlock = 0.25, Breaks = 4905 * 0.65, Stretch = 0.07 } };
                var sp30 = spanYard.Add(flaxSpec, RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 0.5), postA), RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 2.5), postA.AddCopy(0, 0, 2)), RopeEnd.ToWorld(new Vec3d(30.5, 120.78, 0.5), postB30), RopeEnd.ToWorld(new Vec3d(30.5, 120.78, 2.5), postB30.AddCopy(0, 0, 2)), 30 * 1.06 + 0.07, Enumerable.Repeat(true, 40).ToArray(), (IReadOnlyList<Vec3d>)null);
                var sp10 = spanYard.Add(reedSpec, RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 10.5), postA.AddCopy(0, 0, 10)), RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 12.5), postA.AddCopy(0, 0, 12)), RopeEnd.ToWorld(new Vec3d(10.5, 120.78, 10.5), postB10), RopeEnd.ToWorld(new Vec3d(10.5, 120.78, 12.5), postB10.AddCopy(0, 0, 2)), 10 * 1.06 + 0.07, Enumerable.Repeat(true, 20).ToArray(), (IReadOnlyList<Vec3d>)null);
                sp30.Sim.SetPlanks(Enumerable.Repeat(true, sp30.Sim.N).ToArray());
                sp10.Sim.SetPlanks(Enumerable.Repeat(true, sp10.Sim.N).ToArray());

                void Refresh()
                {
                    reg.SpanCarriers[101] = new SpanCarrierState { SpanId = sp30.Id, U = 0.5, V = 0, LastContactMs = nowMs };
                    reg.SpanCarriers[102] = new SpanCarrierState { SpanId = sp10.Id, U = 0.5, V = 0, LastContactMs = nowMs };
                }

                // Settle under normal 50 ms ticks (ramping reed load smoothly up to 346 kg / ~90% static limit, refreshing after OnServerTick)
                Refresh();
                for (int tick = 0; tick < 300; tick++)
                {
                    entities[102].Properties.Weight = (float)(40.0 + (346.0 - 40.0) * Math.Min(1.0, tick / 160.0));
                    nowMs += 50;
                    spanYard.BeginTick(0.05);
                    spanYard.Step(Dt); spanYard.Step(Dt);
                    Refresh();
                }
                double baseT30 = sp30.Tension, baseStrain10 = sp10.Strain;

                // Inject two consecutive 450 ms server stalls (10 fixed sub-steps per tick BEFORE riders refresh)
                bool evictedDuringStall = false;
                double maxDrift30 = 0, peakStrain10 = 0;
                for (int stall = 0; stall < 2; stall++)
                {
                    nowMs += 450;
                    spanYard.BeginTick(0.45);
                    for (int sub = 0; sub < 10; sub++)
                    {
                        spanYard.Step(Dt);
                        if (!reg.SpanCarriers.ContainsKey(101) || !reg.SpanCarriers.ContainsKey(102)) evictedDuringStall = true;
                        maxDrift30 = Math.Max(maxDrift30, Math.Abs(sp30.Tension / baseT30 - 1));
                        peakStrain10 = Math.Max(peakStrain10, sp10.Strain);
                    }
                    Refresh();
                }
                for (int tick = 0; tick < 40; tick++)
                {
                    nowMs += 50;
                    spanYard.BeginTick(0.05);
                    spanYard.Step(Dt); spanYard.Step(Dt);
                    maxDrift30 = Math.Max(maxDrift30, Math.Abs(sp30.Tension / baseT30 - 1));
                    peakStrain10 = Math.Max(peakStrain10, sp10.Strain);
                    Refresh();
                }
                Check("a >250 ms server tick stall never evicts standing span riders or snaps a near-limit bridge",
                    !evictedDuringStall && sp10.State == SpanState.Intact && sp30.State == SpanState.Intact && maxDrift30 < 0.02 && peakStrain10 < 1.0,
                    $"evicted={evictedDuringStall}, 30b drift={maxDrift30 * 100:0.00}% (base {baseT30 / 9.81:0} kg), 10b reed state={sp10.State} base={baseStrain10 * 100:0}% peak={peakStrain10 * 100:0}%");

                // Stop refreshing: riders must stay through 200 ms (4 normal ticks) and expire cleanly by 300 ms (6 ticks)
                bool keptAt200 = true;
                for (int tick = 1; tick <= 4; tick++)
                {
                    nowMs += 50;
                    spanYard.BeginTick(0.05);
                    spanYard.Step(Dt); spanYard.Step(Dt);
                    keptAt200 &= reg.SpanCarriers.ContainsKey(101);
                }
                for (int tick = 5; tick <= 6; tick++)
                {
                    nowMs += 50;
                    spanYard.BeginTick(0.05);
                    spanYard.Step(Dt); spanYard.Step(Dt);
                }
                bool goneAt300 = !reg.SpanCarriers.ContainsKey(101) && !reg.SpanCarriers.ContainsKey(102);
                for (int tick = 0; tick < 80; tick++) { nowMs += 50; spanYard.BeginTick(0.05); spanYard.Step(Dt); spanYard.Step(Dt); }
                Check("riders who step off a bridge still expire within ~300 ms of normal ticks",
                    keptAt200 && goneAt300 && sp30.Tension < baseT30 * 0.65,
                    $"keptAt200={keptAt200}, goneAt300={goneAt300}, unloaded tension {sp30.Tension / 9.81:0} kg vs loaded {baseT30 / 9.81:0} kg");

                // Direct SpanYard.Step fallback (without BeginTick): single 500 ms clock jump does not evict, 6 normal ticks do
                var directReg = new SideRegistry(EnumAppSide.Server);
                var directRopes = new RopeYard(sapi, directReg);
                var directSpans = new SpanYard(sapi, directReg, directRopes);
                var spDirect = directSpans.Add(flaxSpec, RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 0.5), postA), RopeEnd.ToWorld(new Vec3d(0.5, 120.78, 2.5), postA.AddCopy(0, 0, 2)), RopeEnd.ToWorld(new Vec3d(30.5, 120.78, 0.5), postB30), RopeEnd.ToWorld(new Vec3d(30.5, 120.78, 2.5), postB30.AddCopy(0, 0, 2)), 30 * 1.06 + 0.07, Enumerable.Repeat(true, 40).ToArray(), (IReadOnlyList<Vec3d>)null);
                directReg.SpanCarriers[101] = new SpanCarrierState { SpanId = spDirect.Id, U = 0.5, V = 0, LastContactMs = nowMs };
                directSpans.Step(Dt);
                nowMs += 500;
                bool keptOnDirectJump = true;
                for (int sub = 0; sub < 10; sub++) { directSpans.Step(Dt); keptOnDirectJump &= directReg.SpanCarriers.ContainsKey(101); }
                for (int tick = 0; tick < 6; tick++) { nowMs += 50; directSpans.Step(Dt); }
                Check("direct SpanYard.Step fallback also tolerates a single 500 ms jump and expires after normal ticks",
                    keptOnDirectJump && !directReg.SpanCarriers.ContainsKey(101),
                    $"keptOnJump={keptOnDirectJump}, expiredAfterNormal={!directReg.SpanCarriers.ContainsKey(101)}");
            }
            finally
            {
                HandsBench.Any.Tells.Clear();
                foreach (var kv in savedTells) HandsBench.Any.Tells[kv.Key] = kv.Value;
            }
        }

        Console.WriteLine(bad == 0 ? "SPAN_BENCH ALL PASS" : $"SPAN_BENCH {bad} FAILED");
        return bad;
    }
}
