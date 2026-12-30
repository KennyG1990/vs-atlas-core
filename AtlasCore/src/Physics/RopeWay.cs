using System.Collections.Generic;

namespace AtlasCore.Physics
{
    /// <summary>
    /// The line along which a rope is drawn. Its points are up to 0.8 blocks apart, and the edge it goes round mostly lies between two of them: a curve from one to the next would run through the corner of the block.
    /// </summary>
    internal static class RopeWay
    {
        /// <summary>Where a piece bends. Round something thin it bends twice.</summary>
        internal readonly record struct Bend(V3 Edge, V3 Last);

        /// <summary>Puts the way together, each place with where along the points it is. Between the points it is a smooth curve, and over an edge it is straight on both sides.</summary>
        internal static void Draw(V3[] p, Bend?[] bends, int steps, List<(V3 At, double W)> way)
        {
            way.Clear(); int n = p.Length - 1;
            for (int i = 0; i < n; i++)
            {
                V3 b = p[i], c = p[i + 1];
                if (bends?[i] is { } e)
                {
                    double l1 = (e.Edge - b).Length, l2 = (e.Last - e.Edge).Length, all = l1 + l2 + (c - e.Last).Length;
                    Leg(b, e.Edge, 0, l1); if (l2 > .01) Leg(e.Edge, e.Last, l1, l2); Leg(e.Last, c, l1 + l2, all - l1 - l2); continue;
                    // As finely divided as the rest: a chain has links of one length.
                    void Leg(V3 from, V3 to, double at, double l) { int parts = System.Math.Max(1, (int)System.Math.Round(l * steps / all)); for (int k = 0; k < parts; k++) { double f = (double)k / parts; way.Add((from + (to - from) * f, i + (at + l * f) / all)); } }
                }
                // Towards an edge it already runs the way the edge lies, not the way the next point does.
                V3 a = i == 0 ? b : bends?[i - 1] is { } was ? was.Last : p[i - 1], d = i + 1 == n ? c : bends?[i + 1] is { } next ? next.Edge : p[i + 2];
                for (int k = 0; k < steps; k++)
                {
                    double s = (double)k / steps, s2 = s * s, s3 = s2 * s;
                    way.Add((b * (1.5 * s3 - 2.5 * s2 + 1) + a * (-.5 * s3 + s2 - .5 * s) + c * (-1.5 * s3 + 2 * s2 + .5 * s) + d * (.5 * s3 - .5 * s2), i + s));
                }
            }
            way.Add((p[n], n));
        }

        /// <summary>Places along the drawn way that are equally far apart, for the rungs of a ladder: between which two places of the way each lies, and how far on. The way is told for how long a rope, so that a rung does not come and go while it stretches.</summary>
        internal static void Even(List<(V3 At, double W)> way, double length, double first, double each, List<(int I, double F)> places)
        {
            places.Clear(); double all = 0; for (int i = 0; i + 1 < way.Count; i++) all += (way[i + 1].At - way[i].At).Length;
            double part = all / System.Math.Max(1e-9, length), gone = 0, next = first * part; int count = (int)System.Math.Ceiling((length - first) / each - 1e-9);
            for (int i = 0; i + 1 < way.Count && places.Count < count; i++)
            {
                double l = (way[i + 1].At - way[i].At).Length; while (places.Count < count && next <= gone + l) { places.Add((i, l < 1e-9 ? 0 : (next - gone) / l)); next += each * part; }
                gone += l;
            }
        }
    }
}
