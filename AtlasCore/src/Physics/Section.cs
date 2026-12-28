using System;
using System.Collections.Generic;
using System.Linq;

namespace AtlasCore.Physics
{
    using Math = System.Math;
    /// <summary>
    /// One slice through a blade or a wing, and what the air does to it. Measured from the wood that is there, cell by cell: chord line, thickness, the curve of the middle line and how round its front is.
    /// The rest is thin airfoil theory with the drag and stall of real sections, as in chapters 6 to 8 of the course.
    /// </summary>
    public sealed class Section
    {
        public double Chord, Thick, Curve, CurveAt, Nose, Tail, Area;      // chord in blocks, everything else in shares of it. Curve is positive towards +y
        public double Pitch;                    // which way the chord line points, in radians from +x towards +y
        public double MidX, MidY;               // a quarter of the chord from the front: lift acts here
        public double Zero, Slope = 2 * Math.PI, Most, Least, Smooth, Twists;      // angle without lift, lift for each radian, where it stalls either way, drag at its best, pitching moment

        /// <param name="solid">Is there wood in this cell? x runs from the front edge to the back.</param>
        public static Section Measure(Func<int, int, bool> solid, int wide, int high, double cell)
        {
            var cells = new List<(double X, double Y)>(); for (int x = 0; x < wide; x++) for (int y = 0; y < high; y++) if (solid(x, y)) cells.Add((x + .5, y + .5)); if (cells.Count == 0) return null;
            // The chord line runs from the foremost to the rearmost wood. The ends are the middles of the first and the last columns, or a thick blunt end would tilt it.
            int x0 = (int)cells.Min(c => c.X), x1 = (int)cells.Max(c => c.X); int ends = Math.Max(1, (x1 - x0 + 1) / 24); double Mid(int from, int to) { var e = cells.Where(c => c.X >= from && c.X < to).ToList(); return e.Average(c => c.Y); }
            double ya = Mid(x0, x0 + ends), yb = Mid(x1 + 1 - ends, x1 + 1), xa = x0 + ends / 2.0, xb = x1 + 1 - ends / 2.0; double pitch = xb > xa ? Math.Atan2(yb - ya, xb - xa) : 0, c = Math.Cos(pitch), s = Math.Sin(pitch);
            var turned = cells.Select(q => (X: (q.X - x0) * c + (q.Y - ya) * s, Y: -(q.X - x0) * s + (q.Y - ya) * c)).ToList(); double from0 = Math.Min(0, turned.Min(q => q.X) - .5), length = turned.Max(q => q.X) + .5 - from0;
            // columns along the chord: how much wood, and where its middle is. As many as there are steps, or the stairs of the cells would show
            int n = Math.Clamp((int)(length / 2), 5, 24); var t = new double[n]; var m = new double[n]; double wideCol = length / n;
            foreach (var q in turned) { double a = (q.X - .5 - from0) / wideCol, b = (q.X + .5 - from0) / wideCol; for (int k = Math.Max(0, (int)a); k <= Math.Min(n - 1, (int)b); k++) { double part = Math.Max(0, Math.Min(b, k + 1) - Math.Max(a, k)) * wideCol; t[k] += part; m[k] += part * q.Y; } }
            for (int k = 0; k < n; k++) { m[k] = t[k] > 1e-9 ? m[k] / t[k] : double.NaN; t[k] /= wideCol; }
            for (int i = 0; i < n; i++) if (double.IsNaN(m[i])) { int a = i, b = i; while (a >= 0 && double.IsNaN(m[a])) a--; while (b < n && double.IsNaN(m[b])) b++; m[i] = a < 0 ? m[b] : b >= n ? m[a] : m[a] + (m[b] - m[a]) * (i - a) / (b - a); }
            // A straight line and a smooth curve through the middles at once, by least squares, the thicker columns counting more: the line is the chord line, the curve what is left. Taken from the two ends alone it would hang on single cells.
            const int Terms = 2; var amp = new double[Terms]; double tilt = 0;
            {
                const int M = 2 + Terms; var g = new double[M, M + 1]; for (int k = 0; k < n; k++) { double x = (k + .5) / n, w = Math.Sqrt(t[k] + 1e-6); var f = new[] { 1, x, Math.Sin(Math.PI * x), Math.Sin(2 * Math.PI * x) }; for (int a = 0; a < M; a++) { for (int b = 0; b < M; b++) g[a, b] += w * f[a] * f[b]; g[a, M] += w * f[a] * m[k]; } }
                // On a narrow blade a few steps could be read as almost any curve. There the straight line counts, and a curve has to be plain to see.
                double doubt = length >= 28 ? 1e-4 : length >= 14 ? .04 : .3; g[2, 2] *= 1 + doubt; g[3, 3] *= 1 + (length >= 28 ? 1e-4 : 50); for (int a = 0; a < M; a++) g[a, a] *= 1 + 1e-6; for (int a = 0; a < M; a++) for (int b = a + 1; b < M; b++) { double q = g[b, a] / g[a, a]; for (int k = a; k <= M; k++) g[b, k] -= q * g[a, k]; }
                var v = new double[M]; for (int a = M - 1; a >= 0; a--) { v[a] = g[a, M]; for (int b = a + 1; b < M; b++) v[a] -= g[a, b] * v[b]; v[a] /= g[a, a]; } (tilt, amp[0], amp[1]) = (v[1] / length, v[2], v[3]); pitch += Math.Atan(tilt);
            }
            double Line(double x) { double v = 0; for (int k = 0; k < Terms; k++) v += amp[k] * Math.Sin((k + 1) * Math.PI * x); return v / length; }
            double Lean(double x) { double v = 0; for (int k = 0; k < Terms; k++) v += amp[k] * (k + 1) * Math.PI * Math.Cos((k + 1) * Math.PI * x); return v / length; }
            var r = new Section { Chord = length * cell, Pitch = pitch, Area = cells.Count * cell * cell, Thick = t.Max() / length }; for (double x = .02; x < 1; x += .02) if (Math.Abs(Line(x)) > Math.Abs(r.Curve)) (r.Curve, r.CurveAt) = (Line(x), x);
            // how full the front is, against a round one of that thickness; and how blunt the back
            int tenth = Math.Max(1, n / 10); double front = t.Take(tenth).Average() / length, back = t.Skip(n - tenth).Average() / length; r.Nose = r.Thick <= 0 ? 0 : Math.Clamp(front / r.Thick / .5, 0, 1); r.Tail = back;
            r.MidX = (x0 + (from0 + length * .25) * c) * cell; r.MidY = (ya + (from0 + length * .25) * s) * cell;
            // thin airfoil theory: x = (1 - cos a) / 2
            double z = 0, a1 = 0, a2 = 0; const int steps = 60; for (int i = 0; i < steps; i++) { double a = Math.PI * (i + .5) / steps, d = Lean((1 - Math.Cos(a)) / 2), w = Math.PI / steps; z += d * (Math.Cos(a) - 1) * w; a1 += 2 / Math.PI * d * Math.Cos(a) * w; a2 += 2 / Math.PI * d * Math.Cos(2 * a) * w; }
            r.Zero = -z / Math.PI; r.Twists = -Math.PI / 4 * (a1 - a2); r.Slope = 2 * Math.PI * .96;
            // When it lets go: a plate early, a round front of an eighth of the chord late, a curve later on its own side.
            double body = r.Thick <= .12 ? r.Thick : Math.Max(0, .12 - (r.Thick - .12) * .4), slim = r.Thick <= 0 ? 0 : Math.Clamp((1 - r.Tail / r.Thick) * 1.6, 0, 1), good = .8 + 5.8 * body * r.Nose * slim, bow = Math.Min(.08, Math.Abs(r.Curve)); double with = good + 4.5 * bow, against = Math.Max(.4, good - 6 * bow);
            (r.Most, r.Least) = r.Curve >= 0 ? (with, -against) : (against, -with);
            double skin = .0045; r.Smooth = 2 * skin * (1 + 2 * r.Thick + 60 * Math.Pow(r.Thick, 4)) + .15 * Math.Max(0, r.Tail - .01); if (r.Thick > .5) r.Smooth = Math.Max(r.Smooth, 1.1 * Math.Min(1, r.Thick)); return r;
        }

        /// <summary>Lift and drag at an angle to the chord line, in radians. Past the stall it is a board in the wind.</summary>
        public (double Lift, double Drag) At(double angle) => At(angle, 0);

        /// <summary>Lift and drag at an angle to the chord line (radians), with optional stall-ceiling shift from a deflected trailing-edge surface.</summary>
        public (double Lift, double Drag) At(double angle, double clShift)
        {
            if (angle < -Math.PI || angle > Math.PI) angle = Math.IEEERemainder(angle, 2 * Math.PI);
            double lift = Slope * (angle - Zero);
            double most = Most + (clShift > 0 ? clShift : 0), least = Least + (clShift < 0 ? clShift : 0);
            double over = Math.Max(lift - most, least - lift);
            double drag = Smooth + .0062 * lift * lift;
            if (over <= 0) return (lift, drag);
            var (sinA, cosA) = Math.SinCos(angle);
            double board = 2 * sinA * cosA, flat = Smooth + 1.95 * sinA * sinA;
            double much = Math.Min(1, over / .9); much = much * much * (3 - 2 * much); double top = lift > 0 ? most : least;
            double topDrag = Smooth + .0062 * top * top;
            return (top + (board - top) * much, topDrag + (Math.Max(flat, .02) - topDrag) * Math.Max(much, Math.Min(1, over / 1.4)));
        }
    }
}
