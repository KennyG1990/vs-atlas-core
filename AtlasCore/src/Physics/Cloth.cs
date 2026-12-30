using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>A piece of cloth as mods, savegames and other players know it. How it moves is in <see cref="Sheet"/>.</summary>
    internal sealed class Cloth : ICloth
    {
        /// <summary>The server's net is this coarse. What tears is counted in its cells, so that everybody has the same holes.</summary>
        public const double Each = 1; public const int Most = 6;

        public Guid Id { get; init; } = Guid.NewGuid();
        public ClothSpec Spec { get; }
        public RopeEnd[] Ends { get; }
        IReadOnlyList<RopeEnd> ICloth.Corners => Ends;
        /// <summary>Its four corners as it was cut, laid out flat or not: only how far they are apart counts.</summary>
        public V3[] Cut { get; }
        public double Slack { get; }
        /// <summary>The net everybody counts holes in. On the server it is also the one that is worked out.</summary>
        public Sheet Net { get; }
        public double Area => Net.Area;
        public double Whole => Net.Whole.Count(w => w) / (double)Net.Whole.Length;
        public double Strain => Net.Strain;
        string note = ""; public string Note { get => note; set { note = value ?? ""; Changed = true; } }

        public bool Changed = true, Awake, HadShrouds; public double CheckIn, WindIn; public V3 Wind; public AirHere Here; public V3[] Were; public V3? AnchorMid;
        readonly List<(int, V3, V3)> holdBuf = new(4);
        /// <summary>What it pulls at each corner right now, in newtons. Nothing while it sleeps.</summary>
        public V3[] Pulls = new V3[4];
        public Vec3d PullAt(int corner) => Rope.Of(Pulls[System.Math.Clamp(corner, 0, 3)]);
        public Vec3d CornerAt(int corner) { var s = Seen ?? Net; return Rope.Of(s.P[Corner(s, System.Math.Clamp(corner, 0, 3))]); }
        /// <summary>Client only: the fine net that is on screen.</summary>
        public Sheet Seen;

        public Cloth(ClothSpec spec, IReadOnlyList<RopeEnd> ends, V3[] cut, double slack)
        {
            (Spec, Cut, Slack) = (spec, cut, slack); Ends = Enumerable.Range(0, 4).Select(i => ends[System.Math.Min(i, ends.Count - 1)]).ToArray(); Net = Weave(Each, Most);
        }

        public Sheet Weave(double each, int most) { var s = Sheet.Between(Cut[0], Cut[1], Cut[2], Cut[3], Slack, each, most, Spec.KgPerArea, Spec.Breaks, Spec.Stretch); s.Leaks = Spec.Leaks; return s; }

        public static int Corner(Sheet s, int k) => k switch { 0 => s.At(0, 0), 1 => s.At(s.U, 0), 2 => s.At(s.U, s.V), _ => s.At(0, s.V) };

        /// <summary>Where a corner is to begin with: where it is tied, or as far from one that is tied as it was cut.</summary>
        public V3 First(int k, V3?[] now) { if (now[k] is { } p) return p; for (int i = 0; i < 4; i++) if (now[i] is { } q) return q + (Cut[k] - Cut[i]); return Cut[k]; }

        /// <summary>A corner is held, and with a triangle the whole side that is only a point.</summary>
        public void Hold(Sheet s, Func<int, V3?> now, V3[] were, double dt)
        {
            holdBuf.Clear();
            double invDt = 1.0 / dt;
            for (int k = 0; k < 4; k++) if (now(k) is { } p) holdBuf.Add((Corner(s, k), were[k], (p - were[k]) * invDt));
            if ((Cut[2] - Cut[3]).Length < .01 && holdBuf.Count > 0 && now(3) is { } tip) for (int u = 1; u < s.U; u++) holdBuf.Add((s.At(u, s.V), were[3], (tip - were[3]) * invDt));
            s.Hold(holdBuf);
        }

        public bool Nearest(Vec3d eye, Vec3d look, double reach, out double away)
        {
            // Through which half of which cell does this line of sight go first?
            var s = Seen ?? Net; var o = Rope.Of(eye); var d = Rope.Of(look); d *= 1 / System.Math.Max(1e-9, d.Length); away = double.MaxValue;
            for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++)
            {
                if (!s.Whole[v * s.U + u]) continue; V3 a = s.P[s.At(u, v)], b = s.P[s.At(u + 1, v)], c = s.P[s.At(u + 1, v + 1)], e = s.P[s.At(u, v + 1)];
                foreach (double t in new[] { Meets(a, b, c), Meets(a, c, e) }) if (t < away && t <= reach) away = t;
            }
            return away < double.MaxValue;
            double Meets(V3 a, V3 b, V3 c)
            {
                V3 x = b - a, y = c - a, p = d.Cross(y); double det = x.Dot(p); if (System.Math.Abs(det) < 1e-12) return double.MaxValue;
                var q = o - a; double i = q.Dot(p) / det; if (i < 0 || i > 1) return double.MaxValue; var r = q.Cross(x); double j = d.Dot(r) / det; if (j < 0 || i + j > 1) return double.MaxValue;
                double t = y.Dot(r) / det; return t > 0 ? t : double.MaxValue;
            }
        }

        // ------------------------------------------------------------ for the savegame and for other players

        public AtlasClothDto Pack() => new()
        {
            Id = Id.ToString("N"), Kind = Spec.Kind, Texture = Spec.Texture, KgPerArea = Spec.KgPerArea, Breaks = Spec.Breaks, Stretch = Spec.Stretch, Leaks = Spec.Leaks, Slack = Slack, Note = note,
            Cut = Cut.SelectMany(p => new[] { p.X - Cut[0].X, p.Y - Cut[0].Y, p.Z - Cut[0].Z }).ToArray(), Ends = Ends.Select(Rope.Pack).ToList(), Holes = Enumerable.Range(0, Net.Whole.Length).Where(i => !Net.Whole[i]).ToArray()
        };

        public static Cloth Unpack(AtlasClothDto d)
        {
            if (d == null || !Guid.TryParse(d.Id, out var id) || d.Cut?.Length != 12 || d.Ends?.Count != 4 || !d.Cut.All(double.IsFinite)) return null;
            var spec = new ClothSpec { Kind = d.Kind ?? "", Texture = d.Texture, KgPerArea = d.KgPerArea, Breaks = d.Breaks, Stretch = d.Stretch, Leaks = d.Leaks };
            var c = new Cloth(spec, d.Ends.Select(Rope.Unpack).ToList(), Enumerable.Range(0, 4).Select(i => new V3(d.Cut[i * 3], d.Cut[i * 3 + 1], d.Cut[i * 3 + 2])).ToArray(), d.Slack) { Id = id, note = d.Note ?? "" };
            foreach (int h in d.Holes ?? System.Array.Empty<int>()) if (h >= 0 && h < c.Net.Whole.Length) c.Net.Tear(h); return c;
        }
    }
}
