using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>On paper: a body that is tied to a hull, such as a balloon above it or a crate below. Places are in its own space.</summary>
    public sealed class RigPart
    {
        public readonly ISubGridBody Body;
        /// <summary>Kilograms, and where: what it weighs and what it lifts.</summary>
        public double Weighs, Lifts; public Vec3d WeightAt = new(), LiftAt = new();
        internal V3 At; internal QuaternionD Turn = QuaternionD.Identity;       // where it is, seen from the hull

        /// <summary>The way it lies right now.</summary>
        public RigPart(ISubGridBody body, ISubGridBody hull)
        {
            Body = body; WeightAt = body.WeightAt; Weighs = body.Mass; At = Rope.Of(hull.WorldToLocal(body.LocalToWorld(new Vec3d())));
            Turn = QuaternionD.Multiply(((SubGridBody)hull).RotationQuat.Conjugate(), ((SubGridBody)body).RotationQuat).Normalized();
        }
        /// <summary>Not turned, and its own place 0 0 0 is there in the hull's space: blocks that are not launched yet.</summary>
        public RigPart(ISubGridBody body, Vec3d origin) { Body = body; WeightAt = body.WeightAt; Weighs = body.Mass; At = Rope.Of(origin); }

        internal V3 Out(V3 own) => new M3(Turn).Out(own);
        /// <summary>From its own space into the hull's.</summary>
        public Vec3d Into(Vec3d own) => Rope.Of(At + Out(Rope.Of(own)));
    }

    /// <summary>A rope between two of them. -1 is the hull.</summary>
    public sealed class RigRope
    {
        public int A = -1, B = -1; public Vec3d AtA = new(), AtB = new(); public double Length; public RopeSpec Spec = new();
        internal double Stiff => Spec.Breaks / (System.Math.Max(.005, Spec.Stretch) * System.Math.Max(.25, Length));
    }

    /// <summary>
    /// How a hull and everything tied to it by ropes come to rest in still air, worked out on paper. A balloon on ropes does not stand still over its hull, it sways, and on ropes that run side by side the hull hangs like the seat of a swing: it leans more than one that is nailed on.
    /// So neither where the balloon happens to be right now nor its height tells how she will lie. This does.
    /// </summary>
    public static class Rig
    {
        /// <summary>Puts every part where it comes to rest, as seen from the hull, and says which way up is there.</summary>
        /// <param name="hull">All that pulls on the hull itself, in kilograms and in its own space. Less than nothing pulls up.</param>
        /// <param name="lift">How hard each lift pulls, as a share of what is written there: in the air all of them together carry exactly what everything weighs.</param>
        /// <returns>Up, and false when it cannot hang like that because its lift is not above its weight.</returns>
        public static (Vec3d Up, bool Hangs) Rest(IReadOnlyList<(double Kg, Vec3d At)> hull, IReadOnlyList<RigPart> parts, IReadOnlyList<RigRope> ropes, double lift)
        {
            var u = new V3(0, 1, 0); bool hangs = true; var own = new List<(RigRope Rope, bool EndB)>[parts.Count]; for (int i = 0; i < own.Length; i++) own[i] = new(); foreach (var r in ropes) { if (r.A >= 0) own[r.A].Add((r, false)); if (r.B >= 0) own[r.B].Add((r, true)); }
            for (int round = 0; round < 200; round++)
            {
                var m = new V3(); foreach (var (kg, at) in hull) m -= Rope.Of(at) * kg; foreach (var p in parts) m += (p.At + p.Out(Rope.Of(p.LiftAt))) * (p.Lifts * lift) - (p.At + p.Out(Rope.Of(p.WeightAt))) * p.Weighs;
                double len = m.Length; hangs = len > 1e-6 && m.Y > .1 * len; if (!hangs) break; var up = m * (1 / len); double turned = (up - u).Length, moved = 0; u = up; if (parts.Count == 0) break;
                for (int i = 0; i < parts.Count; i++) moved = System.Math.Max(moved, Pull(parts[i], own[i], parts, u, lift, round == 0 ? 60 : 12));
                if (round > 1 && turned < 1e-7 && moved < 1e-6) break;
            }
            return (Rope.Of(u), hangs);
        }

        /// <summary>Moves one part to where its ropes, its weight and its lift hold it, everything else standing still. Says how far it went.</summary>
        static double Pull(RigPart p, List<(RigRope Rope, bool EndB)> on, IReadOnlyList<RigPart> all, V3 u, double lift, int most)
        {
            if (on.Count == 0) return 0; var begin = p.At; double soft = 1, last = double.NaN; var h = new double[6, 7];
            V3 Far(RigRope r, bool endB) { int o = endB ? r.A : r.B; var at = Rope.Of(endB ? r.AtA : r.AtB); return o < 0 ? at : all[o].At + all[o].Out(at); }
            double Energy() { double e = 0; foreach (var (r, endB) in on) { double over = (Far(r, endB) - (p.At + p.Out(Rope.Of(endB ? r.AtB : r.AtA)))).Length - r.Length; if (over > 0) e += .5 * r.Stiff * over * over; } return e + Air.Gravity * (p.Weighs * u.Dot(p.At + p.Out(Rope.Of(p.WeightAt))) - p.Lifts * lift * u.Dot(p.At + p.Out(Rope.Of(p.LiftAt)))); }
            for (int k = 0; k < most; k++)
            {
                if (double.IsNaN(last)) last = Energy(); System.Array.Clear(h); double scale = 0;
                // Every force: how hard, where, and how it changes when the part moves or turns a little.
                void Force(V3 r, V3 f) { var t = r.Cross(f); h[0, 6] += f.X; h[1, 6] += f.Y; h[2, 6] += f.Z; h[3, 6] += t.X; h[4, 6] += t.Y; h[5, 6] += t.Z; for (int c = 0; c < 3; c++) { var e = new V3(c == 0 ? 1 : 0, c == 1 ? 1 : 0, c == 2 ? 1 : 0); var d = e.Cross(r).Cross(f); h[3, 3 + c] -= d.X; h[4, 3 + c] -= d.Y; h[5, 3 + c] -= d.Z; } }
                Force(p.Out(Rope.Of(p.WeightAt)), u * (-p.Weighs * Air.Gravity)); Force(p.Out(Rope.Of(p.LiftAt)), u * (p.Lifts * lift * Air.Gravity));
                foreach (var (rope, endB) in on)
                {
                    var r = p.Out(Rope.Of(endB ? rope.AtB : rope.AtA)); var way = Far(rope, endB) - (p.At + r); double len = way.Length, over = len - rope.Length; if (over <= 0 || len < 1e-9) continue; double pull = rope.Stiff * over, side = pull / len; var n = way * (1 / len); Force(r, n * pull); scale = System.Math.Max(scale, rope.Stiff);
                    V3 Give(V3 d) => n * ((rope.Stiff - side) * n.Dot(d)) + d * side;
                    for (int c = 0; c < 3; c++)
                    {
                        var e = new V3(c == 0 ? 1 : 0, c == 1 ? 1 : 0, c == 2 ? 1 : 0); var f = Give(e); var t = r.Cross(f); h[0, c] += f.X; h[1, c] += f.Y; h[2, c] += f.Z; h[3, c] += t.X; h[4, c] += t.Y; h[5, c] += t.Z;
                        f = Give(e.Cross(r)); t = r.Cross(f); h[0, 3 + c] += f.X; h[1, 3 + c] += f.Y; h[2, 3 + c] += f.Z; h[3, 3 + c] += t.X; h[4, 3 + c] += t.Y; h[5, 3 + c] += t.Z;
                    }
                }
                double least = System.Math.Max(1, System.Math.Abs(p.Lifts * lift - p.Weighs) * Air.Gravity * .02); bool better = false; var (at0, turn0) = (p.At, p.Turn);
                for (int tries = 0; tries < 12 && !better; tries++)
                {
                    var a = (double[,])h.Clone(); for (int c = 0; c < 6; c++) a[c, c] += soft * least * (c < 3 ? 1 : 9);
                    if (Solve(a) is { } d)
                    {
                        var move = new V3(d[0], d[1], d[2]); var turn = new V3(d[3], d[4], d[5]); double far = System.Math.Max(move.Length / 1.5, turn.Length / .3); if (far > 1) { move *= 1 / far; turn *= 1 / far; }
                        p.At = at0 + move; p.Turn = QuaternionD.Multiply(QuaternionD.FromAxisAngle(Rope.Of(turn), turn.Length), turn0).Normalized(); double now = Energy(); better = now <= last + 1e-9 * System.Math.Abs(last);
                        if (better) { last = now; soft = System.Math.Max(1e-6, soft * .2); if (move.Length < 1e-8 && turn.Length < 1e-9) return (p.At - begin).Length; }
                    }
                    if (!better) { (p.At, p.Turn) = (at0, turn0); soft = System.Math.Max(1e-4, soft) * 8; }
                }
                if (!better) break;
            }
            return (p.At - begin).Length;
        }

        /// <summary>Six equations with the right side in the seventh column.</summary>
        static double[] Solve(double[,] a)
        {
            for (int c = 0; c < 6; c++)
            {
                int best = c; for (int r = c + 1; r < 6; r++) if (System.Math.Abs(a[r, c]) > System.Math.Abs(a[best, c])) best = r; if (System.Math.Abs(a[best, c]) < 1e-12) return null;
                if (best != c) for (int k = c; k < 7; k++) (a[c, k], a[best, k]) = (a[best, k], a[c, k]);
                for (int r = 0; r < 6; r++) { if (r == c) continue; double f = a[r, c] / a[c, c]; if (f != 0) for (int k = c; k < 7; k++) a[r, k] -= f * a[c, k]; }
            }
            var x = new double[6]; for (int i = 0; i < 6; i++) { x[i] = a[i, 6] / a[i, i]; if (!double.IsFinite(x[i])) return null; } return x;
        }
    }
}
