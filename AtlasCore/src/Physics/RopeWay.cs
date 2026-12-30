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
                    way.Add((b, i)); way.Add((e.Edge, i + l1 / all)); if (l2 > .01) way.Add((e.Last, i + (l1 + l2) / all)); continue;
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
    }
}
