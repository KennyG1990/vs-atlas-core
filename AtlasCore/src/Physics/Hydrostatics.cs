using System;
using System.Collections.Generic;
using AtlasCore.Api;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>How a body comes to rest on still water. Every place and direction is in its own space.</summary>
    public sealed class FloatState
    {
        /// <summary>It can push aside more water than it weighs, and none runs in over a rim.</summary>
        public bool Floats { get; internal set; }
        /// <summary>A small push to any side is answered by a push back.</summary>
        public bool Stands { get; internal set; }
        /// <summary>Water stands higher than a rim, so it fills up.</summary>
        public bool Fills { get; internal set; }
        /// <summary>Which way up is, once it has come to rest. Straight up (0, 1, 0) when it lies level.</summary>
        public Vec3d Up { get; internal set; } = new(0, 1, 0);
        /// <summary>The water's surface is where Up · place is this. For one that lies level: how high the water stands on it.</summary>
        public double Line { get; internal set; }
        /// <summary>All that pulls down, less what lifts it, in kilograms, and the middle of it.</summary>
        public double Kg { get; internal set; }
        public Vec3d Weight { get; internal set; } = new();
        /// <summary>Where the water pushes up.</summary>
        public Vec3d Buoyancy { get; internal set; } = new();
        /// <summary>The middle of what cuts the surface. Another weight right there sinks it without tipping it.</summary>
        public Vec3d Flotation { get; internal set; } = new();
        /// <summary>From its lowest corner up to the water, and from the water up to the lowest rim it would run in over. A raft has no rim: up to its deck.</summary>
        public double Draught { get; internal set; }
        public double Freeboard { get; internal set; }
        /// <summary>Kilograms it still carries before the water stands a quarter of a block below that rim, or right at the deck of a raft.</summary>
        public double Room { get; internal set; }
        /// <summary>How far it leans for a kilogram one block beside that middle, as the tangent of the angle: along x, along z, and one for the other.</summary>
        public double[] Gives { get; internal set; } = new double[3];
    }

    /// <summary>
    /// Where a body comes to rest on still water, worked out on paper instead of waiting for it. It asks every cell what <see cref="Forces"/> asks it, so the answer is the one the simulation arrives at, also when it leans a lot.
    /// </summary>
    public static class Hydrostatics
    {
        /// <summary>What it would still carry has to leave this much between the water and the rim.</summary>
        public const double Spare = .25;

        /// <param name="loads">What weighs on it besides its own blocks and the water in it. Less than nothing: it lifts, like warm air in a bag.</param>
        /// <param name="from">Which way up is now, in its own space. It settles from there. Null: from level.</param>
        public static FloatState Settle(ISubGridBody of, IReadOnlyList<(double Kg, Vec3d At)> loads = null, Vec3d from = null)
        {
            var body = (SubGridBody)of; var map = body.Map; var wets = map.Wets; int n = wets.Length; var said = new FloatState(); if (n == 0) return said;
            double kg = body.Mass; var sum = Rope.Of(body.WeightAt) * kg;
            void Add(double more, V3 at) { kg += more; sum += at * more; }
            if (loads != null) foreach (var (more, at) in loads) Add(more, Rope.Of(at));
            foreach (var b in map.Basins) if (b.Water > 0) Add(Air.Water * b.Water, new V3(b.Centre.X, (b.Floor + b.Level) * .5, b.Centre.Z));
            var g = kg > 1 ? sum * (1 / kg) : Rope.Of(body.WeightAt); double need = kg / Air.Water, all = 0; foreach (var c in wets) all += c.Fill;
            (said.Kg, said.Weight) = (kg, Rope.Of(g)); if (kg <= 1) return said;          // it does not lie on the water at all, it hangs in the air

            var high = new double[n]; V3 u = from == null || from.Y < .7 ? new V3(0, 1, 0) : Rope.Of(from) * (1 / from.Length()), e1 = default, e2 = default, lift = default, cut = default; double line = double.NaN, a11 = 0, a22 = 0, a12 = 0, t1 = 0, t2 = 0, area = 0;
            double Under(double at) { double v = 0; for (int i = 0; i < n; i++) v += wets[i].Fill * System.Math.Clamp((at - high[i]) / (2 * wets[i].Half) + .5, 0, 1); return v; }

            // For one way of lying: how deep, where the water pushes, and how much that would change if it leaned a little more.
            void Look()
            {
                e1 = new V3(1, 0, 0) - u * u.X; e1 *= 1 / e1.Length; e2 = e1.Cross(u); double lo = double.MaxValue, hi = double.MinValue;          // e1 is as near to x, e2 as near to z as the lean allows
                for (int i = 0; i < n; i++) { high[i] = u.X * wets[i].AtX + u.Y * wets[i].AtY + u.Z * wets[i].AtZ; lo = System.Math.Min(lo, high[i] - wets[i].Half); hi = System.Math.Max(hi, high[i] + wets[i].Half); }
                if (double.IsNaN(line)) line = (lo + hi) * .5; line = System.Math.Clamp(line, lo, hi);
                for (int k = 0; k < 60; k++)
                {
                    double v = 0, cuts = 0; for (int i = 0; i < n; i++) { double p = (line - high[i]) / (2 * wets[i].Half) + .5; if (p <= 0) continue; if (p >= 1) v += wets[i].Fill; else { v += wets[i].Fill * p; cuts += wets[i].Fill / (2 * wets[i].Half); } }
                    double off = need - v; if (System.Math.Abs(off) < 1e-7 * need) break; if (off > 0) lo = line; else hi = line;
                    double to = cuts > 1e-9 ? line + off / cuts : double.NaN; line = to > lo && to < hi ? to : (lo + hi) * .5; if (hi - lo < 1e-9) break;
                }
                double under = 0; lift = cut = default; area = 0; double s11 = 0, s22 = 0, s12 = 0, m1 = 0, m2 = 0;
                for (int i = 0; i < n; i++)
                {
                    double p = (line - high[i]) / (2 * wets[i].Half) + .5; if (p <= 0) continue; double f = wets[i].Fill * System.Math.Min(p, 1); var c = new V3(wets[i].AtX, wets[i].AtY, wets[i].AtZ); under += f; lift += c * f;
                    if (p >= 1) continue; double q = wets[i].Fill / (2 * wets[i].Half), x = c.Dot(e1), z = c.Dot(e2); area += q; cut += c * q; m1 += q * x; m2 += q * z; s11 += q * x * x; s22 += q * z * z; s12 += q * x * z;
                }
                lift *= 1 / System.Math.Max(under, 1e-9); if (area > 1e-9) { cut *= 1 / area; s11 -= m1 * m1 / area; s22 -= m2 * m2 / area; s12 -= m1 * m2 / area; }
                // What cuts the surface rights it: the wider it stands, the harder. A weight high up works against that.
                double up = under * (lift - g).Dot(u); (a11, a22, a12) = (s11 + up, s22 + up, s12); (t1, t2) = ((g - lift).Dot(e1) * under, (g - lift).Dot(e2) * under);
            }

            bool sinks = need >= all * .999;
            if (sinks) { for (int i = 0; i < n; i++) { high[i] = wets[i].AtY; }  line = double.MinValue; for (int i = 0; i < n; i++) line = System.Math.Max(line, high[i] + wets[i].Half); lift = cut = g; }
            else
            {
                Look(); double off = System.Math.Sqrt(t1 * t1 + t2 * t2), most = .25;
                for (int k = 0; k < 40 && off > 1e-5 * need; k++)
                {
                    double det = a11 * a22 - a12 * a12, d1, d2; bool firm = a11 > 0 && a22 > 0 && det > 1e-9 * a11 * a22;
                    if (firm) (d1, d2) = ((a22 * t1 - a12 * t2) / det, (a11 * t2 - a12 * t1) / det); else (d1, d2) = (t1 / off * most, t2 / off * most);        // it falls over, towards its weight
                    double d = System.Math.Sqrt(d1 * d1 + d2 * d2); if (d > most) (d1, d2) = (d1 * most / d, d2 * most / d);
                    var was = (u, line); double before = off, part = 1;
                    // The side its weight is on goes down, so up leans the other way.
                    while (true) { u = was.u - (e1 * d1 + e2 * d2) * part; u *= 1 / u.Length; line = was.line; var (b1, b2) = (e1, e2); Look(); off = System.Math.Sqrt(t1 * t1 + t2 * t2); if (off < before || !firm || part < .05) break; part *= .5; (e1, e2) = (b1, b2); }
                    if (off >= before) most *= .6; if (u.Y < .3 || most < 1e-4) break;
                }
            }

            // It fills up at the lowest rim of its large dry spaces. A raft has none: it carries until its deck is awash.
            double dry = 0, rim = double.MaxValue; foreach (var b in map.Basins) if (b.Rim != null) dry += b.Volume;
            foreach (var b in map.Basins) if (b.Rim is { } r && b.Volume > .2 * dry) rim = System.Math.Min(rim, u.X * (r.X + .5) + u.Y * (r.Y + b.Rise) + u.Z * (r.Z + .5));
            bool raft = rim == double.MaxValue; if (raft) rim = Deck(body); double full = raft ? rim : rim - Spare;
            double low = double.MaxValue, reach = .5 * (System.Math.Abs(u.X) + System.Math.Abs(u.Y) + System.Math.Abs(u.Z)); for (int i = 0; i < n; i++) low = System.Math.Min(low, high[i] - reach * 2 * wets[i].Half);
            double k11 = a11, k22 = a22, k12 = a12, whole = k11 * k22 - k12 * k12; bool stands = !sinks && k11 > 0 && k22 > 0 && whole > 0 && u.Y > .7;
            (said.Up, said.Line, said.Buoyancy, said.Flotation) = (Rope.Of(u), line, Rope.Of(lift), Rope.Of(area > 1e-9 ? cut : g)); (said.Draught, said.Freeboard, said.Room) = (line - low, rim - line, (Under(full) - need) * Air.Water);
            said.Fills = !sinks && !raft && rim < line; said.Stands = stands; said.Floats = !sinks && !said.Fills; if (stands) said.Gives = new[] { k22 / whole / Air.Water, k11 / whole / Air.Water, k12 / whole / Air.Water };
            return said;
        }

        /// <summary>
        /// How much more it carries at this height, stowed so that it stays level: until the water stands a quarter of a block below the lowest rim, or until it is top-heavy and falls over, whichever comes first.
        /// </summary>
        public static double Carries(ISubGridBody of, FloatState now, double height)
        {
            var body = (SubGridBody)of; var wets = body.Map.Wets; if (wets.Length == 0 || !now.Floats || !now.Stands || now.Room <= 0) return System.Math.Max(0, now.Floats && now.Stands ? now.Room : 0); int y0 = int.MaxValue, y1 = int.MinValue; foreach (var c in wets) { y0 = System.Math.Min(y0, c.Y); y1 = System.Math.Max(y1, c.Y); }
            var s = new double[y1 - y0 + 1, 6]; foreach (var c in wets) { int k = c.Y - y0; double x = c.AtX, z = c.AtZ, f = c.Fill; s[k, 0] += f; s[k, 1] += f * x; s[k, 2] += f * z; s[k, 3] += f * x * x; s[k, 4] += f * z * z; s[k, 5] += f * x * z; }
            bool Stands(double more)
            {
                double need = (now.Kg + more) / Air.Water, up = (now.Kg * now.Weight.Y + more * height) / (now.Kg + more), v = 0, lift = 0; int k = 0; for (; k < s.GetLength(0) && v + s[k, 0] < need; k++) { v += s[k, 0]; lift += s[k, 0] * (k + y0 + .5); }
                if (k == s.GetLength(0) || s[k, 0] <= 0) return false; lift += (need - v) * (k + y0 + .5); double a = s[k, 0], right = lift - need * up, xx = s[k, 3] - s[k, 1] * s[k, 1] / a + right, zz = s[k, 4] - s[k, 2] * s[k, 2] / a + right, xz = s[k, 5] - s[k, 1] * s[k, 2] / a; return xx > 0 && zz > 0 && xx * zz > xz * xz;
            }
            const int steps = 48; for (int i = 1; i <= steps; i++) { if (Stands(now.Room * i / steps)) continue; double lo = now.Room * (i - 1) / steps, hi = now.Room * i / steps; for (int j = 0; j < 12; j++) { double at = (lo + hi) * .5; if (Stands(at)) lo = at; else hi = at; } return lo; }
            return now.Room;
        }

        /// <summary>How high the deck of a raft is: the top of its widest layer, and of those right above that are nearly as wide. A balloon is no deck.</summary>
        static double Deck(SubGridBody body)
        {
            var layer = new SortedDictionary<int, double>(); var tops = new Dictionary<int, double>(); foreach (var c in body.LiveCells()) if (!c.Cloth) { layer[c.Y] = layer.GetValueOrDefault(c.Y) + c.Fill; tops[c.Y] = tops.GetValueOrDefault(c.Y) + c.Fill * (c.Carved?.High ?? 1); }
            double wide = 0; foreach (double v in layer.Values) wide = System.Math.Max(wide, v); double top = 0; bool on = false;
            foreach (var (y, v) in layer) if (v > .9 * wide) (top, on) = (y + tops[y] / v, true); else if (on) break;
            return top;
        }
    }
}
