using System;
using System.Collections.Generic;
using System.Linq;

namespace AtlasCore.Physics
{
    using Math = System.Math;
    /// <summary>
    /// A wing that stands out from a hull, as it was built: strips from the root to the tip, each with its own shape and its own angle. Chapters 6 to 10 of the course.
    /// Everything is measured from the middle of the block it is fixed to: outwards, ahead and up, in blocks.
    /// </summary>
    public sealed class WingShape
    {
        /// <summary>A strip: where its lift acts, how large it is, and its shape as the air meets it from ahead or from behind. The pitch is positive when the leading edge stands higher.</summary>
        public readonly record struct Strip(double Out, double Ahead, double Up, double Area, Section Fore, Section Back);
        public readonly List<Strip> Strips = new();
        /// <summary>From the root to the tip, seen from above, and how slender the whole pair is: twice the span squared by the area, since the hull stands in for the other half.</summary>
        public double Span, Area, Slender, Kg;
        /// <summary>The push at which it breaks, in newtons, and how far out that happens.</summary>
        public double Bears = 1e12, BreaksAt;
        /// <summary>The middle of its lift.</summary>
        public double MidOut, MidAhead, MidUp;

        /// <param name="along">Which way it stands out, as a step on the grid.</param>
        /// <param name="ahead">Where the ship is going.</param>
        /// <param name="up">The side it lifts to.</param>
        public static WingShape Measure(IReadOnlyList<BladeShape.Piece> pieces, (int X, int Y, int Z) along, (int X, int Y, int Z) ahead, (int X, int Y, int Z) up)
        {
            static int Dot((int X, int Y, int Z) a, int x, int y, int z) => a.X * x + a.Y * y + a.Z * z; const int Rows = 4; const double cell = 1 / 16.0;
            var rows = new Dictionary<int, (HashSet<(int T, int A)>[] Cells, double Strength, int N)>(); var wing = new WingShape();
            foreach (var p in pieces) foreach (var b in p.Boxes) for (int x = b[0]; x < b[3]; x++) for (int y = b[1]; y < b[4]; y++) for (int z = b[2]; z < b[5]; z++)
            {
                // twice as fine, so that the middles of the cells are whole numbers
                int wx = (p.X * 16 + x - 8) * 2 + 1, wy = (p.Y * 16 + y - 8) * 2 + 1, wz = (p.Z * 16 + z - 8) * 2 + 1, r = Dot(along, wx, wy, wz); if (r < 0) continue; int row = r / 2; if (!rows.TryGetValue(row / Rows, out var had)) had = (Enumerable.Range(0, Rows).Select(_ => new HashSet<(int, int)>()).ToArray(), 0, 0);
                had.Cells[row % Rows].Add(((Dot(ahead, wx, wy, wz) - 1) / 2, (Dot(up, wx, wy, wz) - 1) / 2)); rows[row / Rows] = (had.Cells, had.Strength + p.Strength, had.N + 1); wing.Kg += p.Density / 4096;
            }
            if (rows.Count == 0) return wing; var all = rows.Values.SelectMany(v => v.Cells).SelectMany(c => c).ToList(); int t0 = all.Min(q => q.T), t1 = all.Max(q => q.T), a0 = all.Min(q => q.A), a1 = all.Max(q => q.A), wide = t1 - t0 + 1, high = a1 - a0 + 1; const double dr = Rows * cell; var stiff = new List<(double R, double Holds)>();
            foreach (var (key, v) in rows.OrderBy(q => q.Key))
            {
                // Four rows make a strip: wood where at least half of them have some.
                var count = new int[wide * high]; int used = 0; foreach (var c in v.Cells) { if (c.Count > 0) used++; foreach (var (t, a) in c) count[(a - a0) * wide + t - t0]++; } int need = Math.Max(1, (used + 1) / 2);
                var fore = Section.Measure((x, y) => count[y * wide + (wide - 1 - x)] >= need, wide, high, cell); var back = Section.Measure((x, y) => count[y * wide + x] >= need, wide, high, cell); if (fore == null || back == null) continue; fore.Pitch = -fore.Pitch; back.Pitch = -back.Pitch;
                double r = (key + .5) * dr; wing.Strips.Add(new(r, (t1 + 1) * cell - fore.MidX, a0 * cell + fore.MidY, fore.Chord * dr * used / Rows, fore, back));
                var solid = all.Count == 0 ? null : v.Cells.SelectMany(c => c).ToList(); double mid = solid.Average(q => (double)q.A), second = solid.Sum(q => (q.A - mid) * (q.A - mid) + 1 / 12.0) / Math.Max(1, used) * cell * cell * cell * cell, edge = (solid.Max(q => Math.Abs(q.A - mid)) + .5) * cell; stiff.Add((r - dr / 2, v.Strength / v.N * second / edge));
            }
            if (wing.Strips.Count == 0) return wing; wing.Span = wing.Strips[^1].Out + dr / 2; wing.Area = wing.Strips.Sum(s => s.Area); wing.Slender = 2 * wing.Span * wing.Span / Math.Max(1e-6, wing.Area);
            wing.MidOut = wing.Strips.Sum(s => s.Out * s.Area) / wing.Area; wing.MidAhead = wing.Strips.Sum(s => s.Ahead * s.Area) / wing.Area; wing.MidUp = wing.Strips.Sum(s => s.Up * s.Area) / wing.Area;
            // It bends at every place under what everything further out pushes.
            foreach (var (r, holds) in stiff) { double lever = wing.Strips.Where(s => s.Out > r).Sum(s => s.Area / wing.Area * (s.Out - r)); if (lever > .02 && holds / lever < wing.Bears) (wing.Bears, wing.BreaksAt) = (holds / lever, r); }
            // Eight strips are enough to fly on.
            const int Most = 8; if (wing.Strips.Count > Most)
            {
                var few = new List<Strip>(); int n = wing.Strips.Count; for (int k = 0; k < Most; k++) { var g = wing.Strips.GetRange(k * n / Most, (k + 1) * n / Most - k * n / Most); double area = g.Sum(s => s.Area); double Of(Func<Strip, double> f) => g.Sum(s => f(s) * s.Area) / area; var like = g[g.Count / 2]; few.Add(new(Of(s => s.Out), Of(s => s.Ahead), Of(s => s.Up), area, like.Fore, like.Back)); }
                wing.Strips.Clear(); wing.Strips.AddRange(few);
            }
            return wing;
        }

        /// <summary>By how much its own wake turns the air down before it, in radians, for the lift it has.</summary>
        public double Downwash(double lift) => lift / (Math.PI * .85 * Math.Max(.3, Slender));

        const double DefaultFlapTau = 0.6408200069873501; // exact (Acos(0.44) + 2*Sqrt(0.2016)) / PI for E = 0.28

        /// <summary>Glauert plain-flap effectiveness tau(E) for trailing-edge chord fraction E in (0, 1].</summary>
        public static double FlapEffectiveness(double flapFrac)
        {
            if (!double.IsFinite(flapFrac) || flapFrac == 0.28) return DefaultFlapTau;
            double e = Math.Clamp(flapFrac, 0.05, 1.0);
            if (e >= 0.999) return 1.0;
            return (Math.Acos(1.0 - 2.0 * e) + 2.0 * Math.Sqrt(e * (1.0 - e))) / Math.PI;
        }

        /// <summary>
        /// What the air does to a strip, in newtons ahead and up, and how much it lifts for its size. The hull has to leave its blocks out of its own drag, or they would count twice.
        /// </summary>
        /// <param name="ahead">How fast the strip moves through the air ahead.</param>
        /// <param name="up">And up.</param>
        /// <param name="wash">See Downwash.</param>
        public static (double Ahead, double Up, double Lift) Push(in Strip s, double ahead, double up, double wash, double density)
            => PushPrepared(in s, ahead, up, wash, density, 0, 0, 0);

        /// <summary>
        /// What the air or water does to a strip with a hinged trailing-edge control surface deflected by <paramref name="deflect"/> radians
        /// (positive = trailing edge deflected opposite to lift direction, increasing positive lift).
        /// </summary>
        public static (double Ahead, double Up, double Lift) Push(in Strip s, double ahead, double up, double wash, double density, double deflect, double flapFrac = 0.28)
        {
            if (deflect == 0 || !double.IsFinite(deflect))
                return PushPrepared(in s, ahead, up, wash, density, 0, 0, 0);
            PrepareDeflection(deflect, flapFrac, out double angleShift, out double clShift, out double extraCd);
            return PushPrepared(in s, ahead, up, wash, density, angleShift, clShift, extraCd);
        }

        /// <summary>Precomputes per-wing Glauert deflection constants once per wing rather than per strip.</summary>
        public static void PrepareDeflection(double deflect, double flapFrac, out double angleShift, out double clShift, out double extraCd)
        {
            if (deflect == 0 || !double.IsFinite(deflect)) { angleShift = clShift = extraCd = 0; return; }
            double d = Math.Clamp(deflect, -0.5236, 0.5236);
            angleShift = FlapEffectiveness(flapFrac) * d;
            clShift = 0.45 * Math.Sin(d);
            double ad = Math.Abs(d);
            extraCd = 0.018 * d * d + (ad > 0.22 ? 0.09 * (ad - 0.22) * (ad - 0.22) : 0);
        }

        /// <summary>Fast inner strip evaluator using constants precomputed once per wing via <see cref="PrepareDeflection"/>.</summary>
        public static (double Ahead, double Up, double Lift) PushPrepared(in Strip s, double ahead, double up, double wash, double density, double angleShift, double clShift, double extraCd)
        {
            double fast = ahead * ahead + up * up; if (fast < .01) return (0, 0, 0);
            bool back = ahead < 0; var shape = back ? s.Back : s.Fore;
            double u = Math.Abs(ahead), flow = Math.Atan2(up, u), angle = shape.Pitch - flow;
            double aShift = back ? -angleShift : angleShift;
            double cShift = back ? -clShift : clShift;
            var (cl, cd) = shape.At(angle - wash + aShift, cShift);
            cd += extraCd;
            // The air comes a little from above, so the lift leans back by as much: that is the drag that lift costs.
            double v = Math.Sqrt(fast), more = Math.Max(0.002, cd + cl * wash), q = .5 * density * v * s.Area;
            double x = q * (-cl * up - more * u), y = q * (cl * u - more * up);
            return (back ? -x : x, y, cl);
        }

        /// <summary>Compact per-wing aerodynamic state for allocation-free mutual interference (tailplane downwash &amp; biplane shading).</summary>
        public readonly record struct WingNode(
            double X, double Y, double Z,
            double AheadX, double AheadY, double AheadZ,
            double UpX, double UpY, double UpZ,
            double OutX, double OutY, double OutZ,
            double Span, double Area, double MeanCl);

        /// <summary>
        /// Computes mutual aerodynamic downwash/interference (radians) between all wings, tailplanes, biplanes, or parallel fins on the same craft.
        /// Downstream surfaces feel horseshoe-vortex wake downwash decaying with vertical offset; vertically stacked biplanes feel Prandtl's mutual interference factor.
        /// Coplanar left/right wing halves are never double-counted.
        /// </summary>
        public static void ComputeMutualWash(ReadOnlySpan<WingNode> nodes, Span<double> extraWash)
        {
            int n = Math.Min(nodes.Length, extraWash.Length);
            for (int i = 0; i < n; i++) extraWash[i] = 0;
            if (n < 2) return;
            for (int i = 0; i < n; i++)
            {
                ref readonly var a = ref nodes[i];
                if (!double.IsFinite(a.MeanCl) || Math.Abs(a.MeanCl) < 1e-4 || a.Span < 0.25 || a.Area < 0.05) continue;
                double arA = Math.Max(0.3, 2.0 * a.Span * a.Span / a.Area);
                double eps0 = a.MeanCl / (Math.PI * 0.85 * arA);
                double chordA = Math.Max(0.5, a.Area / a.Span);
                double halfA = 0.5 * a.Span;
                double wakeH = Math.Max(1.2, 0.28 * a.Span);
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    ref readonly var b = ref nodes[j];
                    if (b.Span < 0.25) continue;
                    double align = a.UpX * b.UpX + a.UpY * b.UpY + a.UpZ * b.UpZ;
                    if (align <= 0.25) continue;
                    double rx = b.X - a.X, ry = b.Y - a.Y, rz = b.Z - a.Z;
                    double dx = -(rx * a.AheadX + ry * a.AheadY + rz * a.AheadZ); // positive when b is aft of a
                    double dy = Math.Abs(rx * a.UpX + ry * a.UpY + rz * a.UpZ);
                    double dz = Math.Abs(rx * a.OutX + ry * a.OutY + rz * a.OutZ);
                    double halfB = 0.5 * b.Span;
                    double overlapLen = Math.Clamp(halfA + halfB - dz, 0, Math.Min(a.Span, b.Span));
                    if (overlapLen <= 0.05) continue;
                    double overlap = overlapLen / Math.Max(0.25, b.Span);
                    if (dx > 0.5)
                    {
                        // Downstream horseshoe-vortex wake (e.g. main wing -> horizontal tailplane or tandem wing).
                        double trefftz = 1.0 + dx / Math.Sqrt(dx * dx + 0.16 * a.Span * a.Span);
                        double vert = Math.Exp(-(dy * dy) / (wakeH * wakeH));
                        double rangeDecay = 1.0 / (1.0 + 0.015 * Math.Max(0, dx - 2.0 * a.Span));
                        extraWash[j] += eps0 * 0.65 * trefftz * vert * rangeDecay * overlap * align;
                    }
                    else if (Math.Abs(dx) <= 1.2 * chordA && dy > 0.25)
                    {
                        // Vertically stacked biplane / multiplane mutual interference (Prandtl sigma factor).
                        double gapRatio = dy / Math.Max(1.0, 2.0 * Math.Max(a.Span, b.Span));
                        double sigma = Math.Clamp((1.0 - 0.66 * gapRatio) / (1.055 + 3.7 * gapRatio), 0.0, 0.65);
                        extraWash[j] += eps0 * sigma * overlap * align;
                    }
                }
            }
            for (int i = 0; i < n; i++) extraWash[i] = Math.Clamp(extraWash[i], -0.35, 0.35);
        }

        /// <summary>What it carries, in newtons, flying level at this speed with its strips as they are set, or with the nose of the ship raised by so much more, in radians.</summary>
        public (double Lift, double Drag) Level(double speed, double density, double nose = 0) => Level(speed, density, nose, 0, 0.28);

        /// <summary>Level lift and drag (newtons) with optional trailing-edge control surface deflection (radians).</summary>
        public (double Lift, double Drag) Level(double speed, double density, double nose, double deflect, double flapFrac = 0.28) { double c = Math.Cos(nose), n = Math.Sin(nose), ahead = speed * c, sinks = -speed * n, lift = 0, wash = 0; for (int i = 0; i < 30; i++) { double cl = 0; foreach (var s in Strips) cl += Push(s, ahead, sinks, wash, density, deflect, flapFrac).Lift * s.Area; lift = cl / Math.Max(1e-6, Area); wash += .5 * (Downwash(lift) - wash); } double up = 0, on = 0; foreach (var s in Strips) { var (a, u, _) = Push(s, ahead, sinks, wash, density, deflect, flapFrac); up += u * c - a * n; on += a * c + u * n; } return (up, -on); }
    }
}
