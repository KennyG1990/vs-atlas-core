using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>A rope as mods, savegames and other players know it. How it moves is in <see cref="RopeLine"/>.</summary>
    internal sealed class Rope : IRope
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public RopeSpec Spec { get; private set; }
        public RopeEnd A { get; set; } = RopeEnd.Loose();
        public RopeEnd B { get; set; } = RopeEnd.Loose();
        internal readonly List<RopeGuide> GuideList = new();
        public IReadOnlyList<RopeGuide> Guides => GuideList;
        public double Length => Line.Length;
        public double Full { get; set; }
        /// <summary>Tied down over something on one body: it lies still there and goes along.</summary>
        internal bool Lashed;
        public double Tension => Line.Tension;
        static double EndFactor(RopeEnd e) => e != null && e.Tie is RopeTie.World or RopeTie.Body ? e.KnotFactor : 1.0;
        public double EffectiveBreaks => Spec.Breaks * System.Math.Min(EndFactor(A), EndFactor(B));
        public double Strain => EffectiveBreaks > 1e-6 ? Line.Tension / EffectiveBreaks : 0;
        public double Running => Line.Drum?.V ?? 0;
        string note = "";
        public string Note { get => note; set { note = value ?? ""; Changed = true; } }

        public RopeLine Line { get; } = new();
        /// <summary>When non-null, this rope is a structural backing cable driven by the owning walkable Span.</summary>
        public Guid? SpanId;
        /// <summary>While it sleeps: how much room it takes up, so that whatever moves near it is noticed cheaply.</summary>
        public V3 Middle; public double Reach; public bool Measured;
        /// <summary>Tied differently, cut or paid out: everybody has to hear all about it again.</summary>
        public bool Changed = true;
        public V3 HandA, HandB; public bool HandKnownA, HandKnownB;
        public double CheckIn, WakeIn, Over, Torn, LookIn, OverPullA, OverPullB, ReloadGrace; public bool Seen = true, Coarse;
        public V3[] Sent; public double SentAt = -9;
        public Dictionary<long, AtlasClimberDto> Climbers { get; } = new();

        public Rope() { }
        public Rope(RopeSpec spec, double length, double full, V3[] points)
        {
            Spec = spec; Full = System.Math.Max(length, full);
            (Line.Length, Line.KgPerBlock, Line.Breaks, Line.Stretch, Line.Straight) = (length, spec.KgPerBlock, spec.Breaks, spec.Stretch, spec.Straight);
            Line.Lay(points);
        }

        /// <summary>A stay is only straight as long as both its ends are tied. Cut or let go, it is a rope like any other.</summary>
        public void Limp()
        {
            if (!Spec.Straight) return;
            Spec = Same(Spec); Changed = true;
            if (Line.Straight) { Line.Straight = false; Line.Resize(Length); }
        }

        /// <summary>The same rope, free to bend.</summary>
        public static RopeSpec Same(RopeSpec s) => new() { Kind = s.Kind, Texture = s.Texture, Thickness = s.Thickness, KgPerBlock = s.KgPerBlock, Breaks = s.Breaks, Stretch = s.Stretch, Grip = s.Grip, Chain = s.Chain };

        public static V3[] Between(V3 a, V3 b, double length, bool straight)
        {
            int n = RopeLine.PiecesFor(length, straight); var p = new V3[n + 1];
            for (int i = 0; i <= n; i++) p[i] = a + (b - a) * ((double)i / n);
            return p;
        }

        /// <summary>The same way through space with as many points as this length needs.</summary>
        public static V3[] Along(IReadOnlyList<V3> way, double length, bool straight) =>
            Along(way, RopeLine.PiecesFor(length, straight));

        /// <summary>The same way through space resampled to an exact piece count.</summary>
        public static V3[] Along(IReadOnlyList<V3> way, int pieces)
        {
            int n = System.Math.Max(1, pieces); var far = new double[way.Count];
            for (int i = 1; i < way.Count; i++) far[i] = far[i - 1] + (way[i] - way[i - 1]).Length;
            var p = new V3[n + 1];
            for (int i = 0, k = 0; i <= n; i++)
            {
                double s = far[^1] * i / n; while (k < way.Count - 2 && far[k + 1] < s) k++;
                double d = far[k + 1] - far[k]; p[i] = way[k] + (way[k + 1] - way[k]) * (d > 1e-9 ? System.Math.Clamp((s - far[k]) / d, 0, 1) : 0);
            }
            return p;
        }

        public Vec3d PointAt(double along) => Of(Line.PointAt(along));
        public static Vec3d Of(V3 v) => new(v.X, v.Y, v.Z);
        public static V3 Of(Vec3d v) => new(v.X, v.Y, v.Z);

        public bool Nearest(Vec3d eye, Vec3d look, double reach, out double along, out double away, out double beside)
        {
            var o = Of(eye); var d = Of(look); d *= 1 / System.Math.Max(1e-9, d.Length);
            (along, away, beside) = (0, 0, double.MaxValue);
            for (int i = 0; i < Line.Pieces; i++)
            {
                // Two straight lines, and where they pass closest.
                V3 p = Line.P[i], u = Line.P[i + 1] - p, w = p - o; double uu = u.Dot(u), ud = u.Dot(d), uw = u.Dot(w), dw = d.Dot(w), den = uu - ud * ud;
                double s = den > 1e-9 ? System.Math.Clamp((ud * dw - uw) / den, 0, 1) : 0, t = System.Math.Clamp(dw + s * ud, 0, reach);
                double gap = (p + u * s - (o + d * t)).Length;
                if (gap < beside) (along, away, beside) = ((i + s) * Line.Piece, t, gap);
            }
            return beside < double.MaxValue;
        }

        // ------------------------------------------------------------ for the savegame and for other players

        internal static AtlasRopeEndDto Pack(RopeEnd e) => new() { Tie = (int)e.Tie, BodyId = e.Tie == RopeTie.Body ? e.BodyId.ToString("N") : null, EntityId = e.EntityId, X = e.At.X, Y = e.At.Y, Z = e.At.Z, Cell = e.Cell == null ? null : new[] { e.Cell.X, e.Cell.Y, e.Cell.Z }, Facing = e.Facing, ClothId = e.Tie == RopeTie.Cloth ? e.ClothId.ToString("N") : null, Corner = e.Corner, HookRopeId = e.Tie == RopeTie.Hook ? e.HookRopeId.ToString("N") : null, HookEndB = e.HookEndB, PullOutNewtons = e.Tie == RopeTie.Entity ? e.PullOutNewtons : 0, KnotFactor = e.KnotFactor, Turns = e.Turns };
        internal static RopeEnd Unpack(AtlasRopeEndDto d)
        {
            var e = Read(d);
            if (d != null)
            {
                e.Facing = d.Facing;
                e.KnotFactor = d.KnotFactor > 0 ? d.KnotFactor : 1.0;
                e.Turns = d.Turns;
            }
            return e;
        }
        static RopeEnd Read(AtlasRopeEndDto d)
        {
            if (d == null) return RopeEnd.Loose();
            var at = new Vec3d(d.X, d.Y, d.Z); var cell = d.Cell is { Length: 3 } c ? new BlockPos(c[0], c[1], c[2], 0) : null;
            return (RopeTie)d.Tie switch { RopeTie.World => RopeEnd.ToWorld(at, cell), RopeTie.Body when Guid.TryParse(d.BodyId, out var id) => RopeEnd.ToBody(id, at, cell), RopeTie.Hand => RopeEnd.InHand(d.EntityId), RopeTie.Cloth when Guid.TryParse(d.ClothId, out var cid) => RopeEnd.ToCloth(cid, d.Corner), RopeTie.Hook when Guid.TryParse(d.HookRopeId, out var hid) => RopeEnd.ToHook(hid, d.HookEndB), RopeTie.Entity => RopeEnd.ToEntity(d.EntityId, at, d.PullOutNewtons), _ => RopeEnd.Loose() };
        }

        public AtlasRopeShapeDto Shape()
        {
            var p = Line.P; var s = new int[(p.Length - 1) * 3]; double x = 0, y = 0, z = 0;
            for (int i = 1; i < p.Length; i++)
            {
                // Each step is counted from where the last one, rounded, ended, so that nothing adds up.
                int a = (int)System.Math.Round((p[i].X - p[0].X - x) * 200), b = (int)System.Math.Round((p[i].Y - p[0].Y - y) * 200), c = (int)System.Math.Round((p[i].Z - p[0].Z - z) * 200);
                (s[i * 3 - 3], s[i * 3 - 2], s[i * 3 - 1]) = (a, b, c); x += a / 200.0; y += b / 200.0; z += c / 200.0;
            }
            return new AtlasRopeShapeDto { Id = Id.ToString("N"), X = p[0].X, Y = p[0].Y, Z = p[0].Z, Steps = s, Tension = (float)Tension, Climbers = Climbers.Count > 0 ? Climbers.Values.ToList() : null, Length = Line.Drum != null ? (float)Length : 0 };
        }

        public static V3[] Points(AtlasRopeShapeDto d)
        {
            int n = d?.Steps == null ? 0 : d.Steps.Length / 3; if (n == 0) return null;
            var p = new V3[n + 1]; p[0] = new V3(d.X, d.Y, d.Z);
            for (int i = 1; i <= n; i++) p[i] = p[i - 1] + new V3(d.Steps[i * 3 - 3], d.Steps[i * 3 - 2], d.Steps[i * 3 - 1]) * (1 / 200.0);
            return p;
        }

        public AtlasRopeDto Pack() => new()
        {
            Id = Id.ToString("N"), Kind = Spec.Kind, Texture = Spec.Texture, Thickness = Spec.Thickness, KgPerBlock = Spec.KgPerBlock, Breaks = Spec.Breaks, Stretch = Spec.Stretch, Grip = (int)Spec.Grip, Straight = Spec.Straight,
            Length = Length, Full = Full, A = Pack(A), B = Pack(B), Shape = Shape(), Note = note, Chain = Spec.Chain,
            Guides = GuideList.Count > 0 ? GuideList.Select(g => new AtlasRopeGuideDto { At = Pack(g.At), Friction = g.Friction, Turns = g.Turns }).ToList() : null
        };

        public static Rope Unpack(AtlasRopeDto d)
        {
            if (d == null || !Guid.TryParse(d.Id, out var id) || Points(d.Shape) is not { } p) return null;
            var spec = new RopeSpec { Kind = d.Kind ?? "", Texture = d.Texture, Thickness = d.Thickness, KgPerBlock = d.KgPerBlock, Breaks = d.Breaks, Stretch = d.Stretch, Grip = (RopeGrip)d.Grip, Straight = d.Straight, Chain = d.Chain };
            var r = new Rope(spec, d.Length, d.Full, p) { Id = id, A = Unpack(d.A), B = Unpack(d.B), note = d.Note ?? "", Line = { Tension = d.Shape.Tension } };
            if (d.Guides != null)
            {
                foreach (var gd in d.Guides)
                {
                    if (gd?.At == null || r.GuideList.Count >= 8) continue;
                    r.GuideList.Add(new RopeGuide { At = Unpack(gd.At), Friction = gd.Friction, Turns = gd.Turns });
                }
            }
            return r;
        }
    }
}
