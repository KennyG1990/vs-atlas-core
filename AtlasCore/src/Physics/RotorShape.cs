using System;
using System.Collections.Generic;
using System.Linq;

namespace AtlasCore.Physics
{
    using Math = System.Math;
    /// <summary>One blade on its hub, as it was built: slices from the root to the tip, what it weighs and where.</summary>
    public sealed class BladeShape
    {
        /// <summary>
        /// A slice: how far from the axle, how much of the blade it stands for, both in blocks, and its shape as the air meets it when the blade turns one way (Fore) or the other (Back).
        /// Fore is with the thumb of the right hand towards where the rotor pushes. The pitch counts from the plane it turns in, positive when the front edge is raised towards that side.
        /// </summary>
        public readonly List<(double R, double Dr, Section Fore, Section Back)> Slices = new();
        /// <summary>The push at which it breaks at its weakest place, in newtons, and the turning speed at which it is torn off its root, in radians a second.</summary>
        public double Bears = 1e12, Holds = 1e12;
        /// <summary>How much of what it stands it is loaded with. From 1 on it breaks.</summary>
        public double Load(double push, double w) => Math.Abs(push) / Bears + w * w / (Holds * Holds);
        public double Kg, Moment, Inertia;             // weight, weight times distance from the axle, and that times distance again
        public double Tip => Slices.Count == 0 ? 0 : Slices.Max(s => s.R + s.Dr / 2);
        /// <summary>Which way it stands, in quarter turns.</summary>
        public int Arm;

        /// <summary>A piece of a blade: the block it was, seen from the hub, the boxes that are left of it in sixteenths of a block, what a cubic metre of it weighs and what a square metre of it bears.</summary>
        public readonly record struct Piece(int X, int Y, int Z, int[][] Boxes, double Density, double Strength);

        /// <summary>Measures a blade out of the blocks it is made of.</summary>
        /// <param name="push">Where the rotor pushes, as a step on the grid.</param>
        /// <param name="along">Which way the blade stands out from the hub.</param>
        public static BladeShape Measure(IReadOnlyList<Piece> pieces, (int X, int Y, int Z) push, (int X, int Y, int Z) along, int arm)
        {
            var blade = new BladeShape { Arm = arm }; (int X, int Y, int Z) turn = (push.Y * along.Z - push.Z * along.Y, push.Z * along.X - push.X * along.Z, push.X * along.Y - push.Y * along.X);
            static int Dot((int X, int Y, int Z) a, int x, int y, int z) => a.X * x + a.Y * y + a.Z * z;
            // All its wood, bit by bit, twice as fine so that the middles are whole numbers: outwards, the way it turns, and towards the push.
            var bits = new List<(int R, int T, int A)>(); var strong = new Dictionary<int, (double Kg, double Strength, int N)>(); const int Rows = 4; const double bit = 1 / 4096.0;
            foreach (var p in pieces) foreach (var b in p.Boxes) for (int x = b[0]; x < b[3]; x++) for (int y = b[1]; y < b[4]; y++) for (int z = b[2]; z < b[5]; z++)
            {
                int wx = (p.X * 16 + x - 8) * 2 + 1, wy = (p.Y * 16 + y - 8) * 2 + 1, wz = (p.Z * 16 + z - 8) * 2 + 1, r = Dot(along, wx, wy, wz); if (r < 0) continue; int row = r / 2; bits.Add((row, (Dot(turn, wx, wy, wz) - 1) / 2, (Dot(push, wx, wy, wz) - 1) / 2));
                double far = r / 32.0, kg = p.Density * bit; blade.Kg += kg; blade.Moment += kg * far; blade.Inertia += kg * far * far; strong.TryGetValue(row / Rows, out var had); strong[row / Rows] = (had.Kg + kg, had.Strength + p.Strength, had.N + 1);
            }
            if (bits.Count == 0) return blade; int t0 = bits.Min(q => q.T), t1 = bits.Max(q => q.T), a0 = bits.Min(q => q.A), a1 = bits.Max(q => q.A), wide = t1 - t0 + 1, high = a1 - a0 + 1; double tip = (bits.Max(q => q.R) + 1) / 16.0; var outside = new List<(double R, double Kg, double Area, double Stiff, double Strength)>();
            foreach (var g in bits.GroupBy(q => q.R / Rows).OrderBy(q => q.Key))
            {
                // Four rows make a slice: wood where at least half of them have some.
                var count = new int[wide * high]; foreach (var q in g) count[(q.A - a0) * wide + q.T - t0]++; int rows = g.Select(q => q.R).Distinct().Count(), need = Math.Max(1, (rows + 1) / 2);
                var fore = Section.Measure((x, y) => count[y * wide + (wide - 1 - x)] >= need, wide, high, 1 / 16.0); var back = Section.Measure((x, y) => count[y * wide + x] >= need, wide, high, 1 / 16.0); if (fore == null || back == null) continue;
                fore.Pitch = -fore.Pitch; back.Pitch = -back.Pitch; double r = (g.Key + .5) * Rows / 16.0; blade.Slices.Add((r, Rows / 16.0, fore, back));
                double mid = g.Average(q => (double)q.A), area = g.Count() / (double)Rows / 256, second = g.Sum(q => (q.A - mid) * (q.A - mid) + 1 / 12.0) / Rows / 65536, edge = (g.Max(q => Math.Abs(q.A - mid)) + .5) / 16; var m = strong[g.Key]; outside.Add((r - Rows / 32.0, m.Kg, area, second / edge, m.Strength / m.N));
            }
            // What bends and what pulls at each place is everything further out. The push of a turning blade grows with the square of the way from the axle.
            double pull = 0; for (int i = outside.Count - 1; i >= 0; i--)
            {
                var (r, kg, area, stiff, strength) = outside[i]; pull += kg * (r + Rows / 32.0); double q = Math.Max(0, r), lever = 3 / (tip * tip * tip) * ((tip * tip * tip * tip - q * q * q * q) / 4 - q * (tip * tip * tip - q * q * q) / 3); if (lever > .02) blade.Bears = Math.Min(blade.Bears, strength * stiff / lever); blade.Holds = Math.Min(blade.Holds, Math.Sqrt(strength * area / Math.Max(1e-6, pull)));
            }
            return blade;
        }
    }

    /// <summary>
    /// What a hub with its blades does in the air. Blade elements and momentum, as in chapters 12 and 13 of the course, worked out once for all speeds and kept as a table:
    /// thrust and torque depend only on how fast the air comes through and across, measured against the speed of the tips.
    /// </summary>
    public sealed class RotorShape
    {
        public readonly IReadOnlyList<BladeShape> Blades; public readonly double Radius, Kg, Inertia, Area;
        /// <summary>By how much the blades pull the hub to one side, in kilograms times blocks, and which way in the hub's own plane. Times the square of the turning speed that is a force.</summary>
        public readonly double OffX, OffY; public double Off => Math.Sqrt(OffX * OffX + OffY * OffY);
        const int Through = 25, Across = 5; const double MostThrough = 1, MostAcross = .6;
        readonly float[,,] push = new float[2, Through, Across], drag = new float[2, Through, Across];

        /// <summary>A ring close round the tips keeps the stream behind the disc from drawing together: this wide it leaves, as a share of the disc. Without a ring it draws together to half.</summary>
        public const double Leaves = .9;
        /// <summary>It turns in a ring that stands close round its tips.</summary>
        public readonly bool Ringed;

        public RotorShape(IReadOnlyList<BladeShape> blades, bool ringed = false)
        {
            Ringed = ringed; Blades = blades; Radius = blades.Count == 0 ? 0 : blades.Max(b => b.Tip); Kg = blades.Sum(b => b.Kg); Inertia = blades.Sum(b => b.Inertia); Area = Math.PI * Radius * Radius;
            foreach (var b in blades) { double a = b.Arm * Math.PI / 2; OffX += b.Moment * Math.Cos(a); OffY += b.Moment * Math.Sin(a); }
            if (Radius <= 0) return;
            for (int way = 0; way < 2; way++) for (int i = 0; i < Through; i++) for (int j = 0; j < Across; j++) { var (t, q) = Work(way == 0 ? 1 : -1, (2.0 * i / (Through - 1) - 1) * MostThrough, MostAcross * j / (Across - 1), blades); (push[way, i, j], drag[way, i, j]) = ((float)t, (float)q); }
        }

        /// <summary>
        /// Thrust in newtons, towards where the hub points, and the torque it takes to turn, in newton metres.
        /// </summary>
        /// <param name="w">Turning speed in radians a second. Positive: the front edges lead.</param>
        /// <param name="through">How fast the hub moves through the air towards where it points.</param>
        /// <param name="across">How fast it moves sideways to that.</param>
        public (double Thrust, double Torque) At(double w, double through, double across, double density)
        {
            double tip = Math.Abs(w) * Radius; if (Radius <= 0 || tip < .5) return (0, 0);
            double i = Math.Clamp((through / tip / MostThrough + 1) / 2, 0, 1) * (Through - 1), j = Math.Clamp(Math.Abs(across) / tip / MostAcross, 0, 1) * (Across - 1); int a = Math.Min(Through - 2, (int)i), b = Math.Min(Across - 2, (int)j); double x = i - a, y = j - b; int way = w >= 0 ? 0 : 1;
            double Of(float[,,] t) => (t[way, a, b] * (1 - x) + t[way, a + 1, b] * x) * (1 - y) + (t[way, a, b + 1] * (1 - x) + t[way, a + 1, b + 1] * x) * y;
            double all = density * Area * tip * tip; return (Of(push) * all, Of(drag) * all * Radius * Math.Sign(w));
        }

        // The same for blades that the hub turns in their roots. It is worked out where somebody asks for it, a corner of the table at a time, and kept.
        const int SetThrough = 21, SetAcross = 7, Sets = 13; const double SetMostThrough = .4, SetMostAcross = .6, SetLeast = -.1, SetStep = .05; float[] setPush, setDrag;

        /// <summary>
        /// Thrust and torque with every blade turned in its root, so that its chord three quarters of the way out stands at this angle, whatever angle it was carved at.
        /// Its twist, its curve, its thickness and its width stay what they are.
        /// </summary>
        /// <param name="set">The angle in radians, positive when the front edges are raised towards where the hub points.</param>
        public (double Thrust, double Torque) At(double w, double through, double across, double density, double set)
        {
            double tip = Math.Abs(w) * Radius; if (Radius <= 0 || tip < .5) return (0, 0);
            if (setPush == null) { int n = 2 * Sets * SetThrough * SetAcross; var fresh = new float[n]; Array.Fill(fresh, float.NaN); setDrag = new float[n]; setPush = fresh; }
            int way = w >= 0 ? 0 : 1; double i = Math.Clamp((through / tip / SetMostThrough + 1) / 2, 0, 1) * (SetThrough - 1), j = Math.Clamp(Math.Abs(across) / tip / SetMostAcross, 0, 1) * (SetAcross - 1), k = Math.Clamp((set - SetLeast) / SetStep, 0, Sets - 1);
            int a = Math.Min(SetThrough - 2, (int)i), b = Math.Min(SetAcross - 2, (int)j), c = Math.Min(Sets - 2, (int)k); double x = i - a, y = j - b, z = k - c, push = 0, drag = 0;
            for (int e = 0; e < 8; e++)
            {
                int ia = a + (e & 1), jb = b + (e >> 1 & 1), kc = c + (e >> 2); double share = ((e & 1) == 1 ? x : 1 - x) * ((e >> 1 & 1) == 1 ? y : 1 - y) * (e >> 2 == 1 ? z : 1 - z); if (share < 1e-9) continue;
                int at = ((way * Sets + kc) * SetThrough + ia) * SetAcross + jb;
                if (float.IsNaN(setPush[at])) { var (t, q) = Work(way == 0 ? 1 : -1, (2.0 * ia / (SetThrough - 1) - 1) * SetMostThrough, SetMostAcross * jb / (SetAcross - 1), Blades, SetLeast + kc * SetStep); setDrag[at] = (float)q; setPush[at] = (float)t; }
                push += share * setPush[at]; drag += share * setDrag[at];
            }
            double all = density * Area * tip * tip; return (push * all, drag * all * Radius * Math.Sign(w));
        }

        /// <summary>How far a blade has to be turned so that its chord three quarters of the way out stands at that angle.</summary>
        static double Turned(BladeShape b, int way, double set)
        {
            double at = b.Tip * .75, off = double.MaxValue, pitch = 0; foreach (var (r, _, fore, back) in b.Slices) if (Math.Abs(r - at) < off) { off = Math.Abs(r - at); pitch = (way > 0 ? fore : back).Pitch; }
            return set - pitch;
        }

        /// <summary>What one blade alone would push at the turns of the whole hub, at a standstill: to compare them.</summary>
        public double Alone(BladeShape b, double w, double density) { var (t, _) = Work(w >= 0 ? 1 : -1, 0, 0, Enumerable.Repeat(b, Blades.Count).ToList()); double tip = w * Radius; return t * density * Area * tip * tip / Blades.Count; }

        /// <summary>Thrust and torque for one speed of the tips, one density and one disc. The air that is drawn through the disc is found by going back and forth between what the blades push and what that takes.</summary>
        (double, double) Work(int way, double through, double across, IReadOnlyList<BladeShape> blades, double set = double.NaN)
        {
            // Rings of the disc, each with the slices of all blades that pass there.
            const int Rings = 12; double thrust = 0, torque = 0, R = Radius, edge = across * across; var here = new List<(double Solid, Section S, double Pitch)>(); var turned = double.IsNaN(set) ? null : blades.Select(b => Turned(b, way, set)).ToArray();
            for (int k = 0; k < Rings; k++)
            {
                double x = (k + .5) / Rings, area = 2 * x / Rings, all = 0; here.Clear();
                for (int n = 0; n < blades.Count; n++) foreach (var (r, dr, fore, back) in blades[n].Slices) { var s = way > 0 ? fore : back; double lo = Math.Max(k / (double)Rings, (r - dr / 2) / R), hi = Math.Min((k + 1.0) / Rings, (r + dr / 2) / R); if (hi > lo) { double solid = (hi - lo) * Rings * s.Chord / R / (2 * Math.PI * x); here.Add((solid, s, s.Pitch + (turned?[n] ?? 0))); all += solid; } }
                if (here.Count == 0) continue; double room = Math.Min(1, 1 / all);            // blades that stand closer than they are wide hide behind each other
                // Air slips round the tips: the outermost ring of a rotor with few blades carries less.
                double loss = Ringed ? 1 : 2 / Math.PI * Math.Acos(Math.Exp(-Math.Max(1, blades.Count) / 2.0 * (1 - x) / (x * Math.Max(.05, Math.Abs(through) + .06))));
                (double T, double Q) Blades(double v)
                {
                    double inflow = through + v, fast = x * x + edge / 2 + inflow * inflow, at = Math.Atan2(inflow, x), c = Math.Cos(at), n = Math.Sin(at), t = 0, q = 0;
                    foreach (var (solid, s, pitch) in here)
                    {
                        var (cl, cd) = s.At(pitch - at); double f = .5 * fast * solid * room; t += f * (cl * c - cd * n); q += f * (cl * n + cd * c) * x;
                    }
                    return (t, q);
                }
                // How fast the air has to be moved to be pushed that hard. Sinking slowly into its own stream a rotor has to move it faster than momentum says (measured, Leishman); sinking fast the air drives it.
                double Needs(double t)
                {
                    // In a ring the stream leaves as wide as the ring lets it. So more air goes through for the same push, and the rim of the ring, where the air is drawn in, pushes along.
                    if (Ringed && through * t >= 0) return Math.Sign(t) * Leaves * Math.Sqrt(through * through + 2 * Math.Abs(t)) - through;
                    double hang = Ringed ? Leaves * Math.Sqrt(2 * Math.Abs(t)) : Math.Sqrt(Math.Abs(t) / (2 * loss)), way1 = Math.Sign(t); if (hang < 1e-9) return 0; double u = through * way1 / hang, e = edge / (hang * hang);
                    if (u >= 0 || e > 1) { double v = 1; for (int i = 0; i < 12; i++) v = .5 * v + .5 / Math.Sqrt((u + v) * (u + v) + e); return way1 * hang * v; }
                    double still = u > -2 ? 1 + u * (-1.125 + u * (-1.372 + u * (-1.718 - .655 * u))) : -u / 2 - Math.Sqrt(u * u / 4 - 1), past = 1; for (int i = 0; i < 12; i++) past = .5 * past + .5 / Math.Sqrt(Math.Max(.04, (u + past) * (u + past)) + e); return way1 * hang * (still + (past - still) * e);
                }
                double a = -1.2, z = 1.2; for (int i = 0; i < 20; i++) { double m = (a + z) / 2; if (Needs(Blades(m).T) > m) a = m; else z = m; } var (tr, qr) = Blades((a + z) / 2); thrust += tr * area * (Ringed ? 2 * Leaves / (1 + Math.Abs(through) / Math.Sqrt(through * through + 2 * Math.Abs(tr) + 1e-12)) : 1); torque += qr * area;
            }
            return (thrust, torque);
        }
    }
}
