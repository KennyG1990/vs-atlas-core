using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>A walkable cable-and-slat span as mods, savegames, and clients know it. Physics lives in <see cref="Ribbon"/>.</summary>
    internal sealed class Span : ISpan
    {
        internal AirHere Here; internal double AirIn;
        public Guid Id { get; init; } = Guid.NewGuid();
        public SpanSpec Spec { get; }
        public Ribbon Sim { get; }

        /// <summary>Anchors: 0=ALeft, 1=ARight, 2=BLeft, 3=BRight.</summary>
        public RopeEnd[] Ends { get; }
        public RopeEnd ALeft => Ends[0];
        public RopeEnd ARight => Ends[1];
        public RopeEnd BLeft => Ends[2];
        public RopeEnd BRight => Ends[3];

        /// <summary>Optional overhead tower saddle anchors for suspension bridges (AL, AR, BL, BR).</summary>
        public V3[] Towers { get; set; }

        /// <summary>Backing IRope IDs registered in RopeYard (so RopeWerks cutting, strain HUD, and ladder climbing work natively).</summary>
        public Guid LeftRopeId { get; set; }
        public Guid RightRopeId { get; set; }

        public SpanState State => (SpanState)Sim.State;
        public double Length => Sim.Length;
        public double MainSag => Sim.MainSag;
        /// <summary>For each tower top: the block the cable lies on, in the world or aboard a ship. Nothing until it has been found.</summary>
        public readonly RopeEnd[] Tops = new RopeEnd[4];
        /// <summary>For each tower top: what is under it, and how much of its strength is used. The mark is what the pillar looked like when a bridge from an older save was first seen.</summary>
        public readonly Pillar[] Pillars = new Pillar[4]; public readonly double[] Used = new double[4], Asked = new double[4]; public readonly long[] FirstMark = new long[4]; public readonly int[] TooWeak = new int[4];
        /// <summary>A bridge from before towers had to bear anything. It stays up as it is until somebody changes one of its towers.</summary>
        public bool Trusted; public double TowersIn;
        public IReadOnlyList<double> TowerUse => Sim.HasTowers ? Used : Array.Empty<double>();
        public IReadOnlyList<Vec3d> TowerTops => Sim.HasTowers ? Array.ConvertAll(Sim.Tops, Rope.Of) : Array.Empty<Vec3d>();
        public IReadOnlyList<Vec3d> TowerPulls => Sim.HasTowers ? Array.ConvertAll(Sim.TopPull, Rope.Of) : Array.Empty<Vec3d>();
        public bool TowerHolds(int top) => Sim.HasTowers && top is >= 0 and < 4 && (Sim.TopsGone & (1 << top)) == 0;
        public int Stations => Sim.N;
        public double Tension => Sim.Tension;
        public double Strain => Sim.Strain;
        public bool[] Planks => Sim.Planks;

        string note = "";
        public string Note { get => note; set { note = value ?? ""; Changed = true; } }

        public bool Changed = true;
        public double CheckIn, LookIn, WindCheckIn;
        public bool Seen = true;
        public V3[] SentL, SentR;
        public double SentAt = -9;

        public IReadOnlyList<Vec3d> LeftPoints => Sim.L.Select(Rope.Of).ToArray();
        public IReadOnlyList<Vec3d> RightPoints => Sim.R.Select(Rope.Of).ToArray();

        public Span(SpanSpec spec, RopeEnd aL, RopeEnd aR, RopeEnd bL, RopeEnd bR, double length, bool[] planks = null, V3[] towers = null)
        {
            Spec = spec ?? new SpanSpec();
            var c = Spec.Cable ?? new RopeSpec();
            Ends = new[] { aL ?? RopeEnd.Loose(), aR ?? RopeEnd.Loose(), bL ?? RopeEnd.Loose(), bR ?? RopeEnd.Loose() };
            Towers = towers;
            Sim = new Ribbon((int)Spec.Style, Spec.Width, length, c.KgPerBlock, Spec.SlatKgPerBlock, c.Breaks, c.Stretch, Spec.MaxSlopeCos);
            if (planks != null) Sim.SetPlanks(planks);
        }

        public bool Nearest(Vec3d eye, Vec3d look, double reach, out int slatIndex, out double along, out double away) =>
            Sim.Nearest(Rope.Of(eye), Rope.Of(look), reach, out slatIndex, out along, out away);

        public bool SampleSurface(double u, double v, out Vec3d pos, out Vec3d normal, out Vec3d vel)
        {
            bool ok = Sim.SampleSurface(u, v, out var p, out var n, out var w);
            pos = Rope.Of(p); normal = Rope.Of(n); vel = Rope.Of(w);
            return ok;
        }

        // ------------------------------------------------------------ Compact ProtoBuf encoding (matches AtlasRopeShapeDto)

        static int[] EncodeSteps(V3[] pts, out double ox, out double oy, out double oz)
        {
            ox = pts[0].X; oy = pts[0].Y; oz = pts[0].Z;
            var s = new int[(pts.Length - 1) * 3];
            double x = 0, y = 0, z = 0;
            for (int i = 1; i < pts.Length; i++)
            {
                int a = (int)System.Math.Round((pts[i].X - ox - x) * 200);
                int b = (int)System.Math.Round((pts[i].Y - oy - y) * 200);
                int c = (int)System.Math.Round((pts[i].Z - oz - z) * 200);
                s[i * 3 - 3] = a; s[i * 3 - 2] = b; s[i * 3 - 1] = c;
                x += a / 200.0; y += b / 200.0; z += c / 200.0;
            }
            return s;
        }

        static V3[] DecodeSteps(double ox, double oy, double oz, int[] steps)
        {
            int n = steps == null ? 0 : steps.Length / 3;
            if (n == 0) return null;
            var p = new V3[n + 1];
            p[0] = new V3(ox, oy, oz);
            for (int i = 1; i <= n; i++)
                p[i] = p[i - 1] + new V3(steps[i * 3 - 3], steps[i * 3 - 2], steps[i * 3 - 1]) * (1.0 / 200.0);
            return p;
        }

        public AtlasSpanShapeDto Shape()
        {
            var d = new AtlasSpanShapeDto
            {
                Id = Id.ToString("N"),
                State = Sim.State,
                Tension = (float)Sim.Tension,
                Strain = (float)Sim.Strain,
                StepsL = EncodeSteps(Sim.L, out double lx, out double ly, out double lz),
                Lx = lx, Ly = ly, Lz = lz,
                Planks = PackBits(Sim.Planks),
                IntactL = PackBits(Sim.IntactL),
                IntactR = Sim.SingleCable ? null : PackBits(Sim.IntactR),
                TowerUse = Sim.HasTowers ? Array.ConvertAll(Used, u => (float)System.Math.Min(u, 99)) : null,
                TowerPull = Sim.HasTowers ? Sim.TopPull.SelectMany(p => new[] { (float)p.X, (float)p.Y, (float)p.Z }).ToArray() : null,
                TowerTops = Sim.HasTowers && Tops.Any(t => t?.Tie == RopeTie.Body) ? Sim.Tops.SelectMany(t => new[] { t.X, t.Y, t.Z }).ToArray() : null
            };
            if (!Sim.SingleCable)
            {
                d.StepsR = EncodeSteps(Sim.R, out double rx, out double ry, out double rz);
                d.Rx = rx; d.Ry = ry; d.Rz = rz;
            }
            return d;
        }

        public void ApplyShape(AtlasSpanShapeDto s)
        {
            if (s == null) return;
            if (DecodeSteps(s.Lx, s.Ly, s.Lz, s.StepsL) is { } lPts && lPts.Length == Sim.L.Length)
            {
                for (int i = 0; i < lPts.Length; i++) { Sim.VL[i] = default; Sim.L[i] = lPts[i]; }
                Sim.AtAL = Sim.L[0]; Sim.AtBL = Sim.L[^1];
            }
            if (!Sim.SingleCable && DecodeSteps(s.Rx, s.Ry, s.Rz, s.StepsR) is { } rPts && rPts.Length == Sim.R.Length)
            {
                for (int i = 0; i < rPts.Length; i++) { Sim.VR[i] = default; Sim.R[i] = rPts[i]; }
                Sim.AtAR = Sim.R[0]; Sim.AtBR = Sim.R[^1];
            }
            else if (Sim.SingleCable)
            {
                Array.Copy(Sim.L, Sim.R, Sim.L.Length);
                Sim.AtAR = Sim.AtAL; Sim.AtBR = Sim.AtBL;
            }
            Sim.State = s.State;
            Sim.Tension = s.Tension;
            Sim.Strain = s.Strain;
            if (s.Planks != null) UnpackBits(s.Planks, Sim.Planks);
            if (s.IntactL != null) UnpackBits(s.IntactL, Sim.IntactL);
            if (!Sim.SingleCable && s.IntactR != null) UnpackBits(s.IntactR, Sim.IntactR);
            if (s.TowerUse is { Length: 4 }) for (int k = 0; k < 4; k++) Used[k] = s.TowerUse[k];
            if (Sim.HasTowers && s.TowerTops is { Length: 12 } && s.TowerTops.All(double.IsFinite)) for (int k = 0; k < 4; k++) Sim.Tops[k] = new V3(s.TowerTops[k * 3], s.TowerTops[k * 3 + 1], s.TowerTops[k * 3 + 2]);
            if (Sim.State == 0 && s.TowerPull is { Length: 12 }) for (int k = 0; k < 4; k++) Sim.TopPull[k] = new V3(s.TowerPull[k * 3], s.TowerPull[k * 3 + 1], s.TowerPull[k * 3 + 2]);
            Sim.UpdateBounds();
        }

        public AtlasSpanDto Pack()
        {
            var c = Spec.Cable ?? new RopeSpec();
            return new AtlasSpanDto
            {
                Id = Id.ToString("N"),
                Kind = Spec.Kind ?? "",
                Style = (int)Spec.Style,
                Width = Spec.Width,
                SlatKgPerBlock = Spec.SlatKgPerBlock,
                MaxSlopeCos = Spec.MaxSlopeCos,
                HasHandrails = Spec.HasHandrails,
                HandrailHeight = Spec.HandrailHeight,
                Length = Sim.Length,
                CableKind = c.Kind ?? "",
                CableTexture = c.Texture ?? "game:block/cloth/reedrope",
                CableThickness = c.Thickness,
                CableKgPerBlock = c.KgPerBlock,
                CableBreaks = c.Breaks,
                CableStretch = c.Stretch,
                CableChain = c.Chain,
                Ends = Ends.Select(Rope.Pack).ToList(),
                Towers = Towers == null ? null : (Sim.HasTowers ? Sim.Tops : Towers).SelectMany(t => new[] { t.X, t.Y, t.Z }).ToArray(),
                LeftRopeId = LeftRopeId == Guid.Empty ? null : LeftRopeId.ToString("N"),
                RightRopeId = RightRopeId == Guid.Empty ? null : RightRopeId.ToString("N"),
                Shape = Shape(),
                MainSags = Sim.MainSags,
                TopsGone = Sim.TopsGone,
                TopsOver = Sim.TopsOver,
                TopEnds = Tops.Any(t => t != null) ? Tops.Select(t => Rope.Pack(t ?? RopeEnd.Loose())).ToList() : null,
                TowersBear = !Trusted,
                Note = note
            };
        }

        public static Span Unpack(AtlasSpanDto d)
        {
            if (d == null || !Guid.TryParse(d.Id, out var id) || d.Ends == null || d.Ends.Count < 4) return null;
            var cable = new RopeSpec
            {
                Kind = d.CableKind ?? "",
                Texture = d.CableTexture ?? "game:block/cloth/reedrope",
                Thickness = d.CableThickness > 0 ? d.CableThickness : 0.07,
                KgPerBlock = d.CableKgPerBlock > 0 ? d.CableKgPerBlock : 0.35,
                Breaks = d.CableBreaks > 0 ? d.CableBreaks : 39240,
                Stretch = d.CableStretch > 0 ? d.CableStretch : 0.08,
                Chain = d.CableChain,
                Grip = RopeGrip.None
            };
            var spec = new SpanSpec
            {
                Kind = d.Kind ?? "",
                Style = (SpanStyle)d.Style,
                Width = d.Width,
                SlatKgPerBlock = d.SlatKgPerBlock,
                MaxSlopeCos = d.MaxSlopeCos > 0 ? d.MaxSlopeCos : 0.68,
                HasHandrails = d.HasHandrails,
                HandrailHeight = d.HandrailHeight > 0 ? d.HandrailHeight : 1.05,
                Cable = cable
            };
            V3[] towers = null;
            if (d.Towers is { Length: >= 12 } && d.Towers.All(double.IsFinite))
            {
                int cnt = d.Towers.Length / 3;
                towers = new V3[cnt];
                for (int i = 0; i < cnt; i++) towers[i] = new V3(d.Towers[i * 3], d.Towers[i * 3 + 1], d.Towers[i * 3 + 2]);
            }
            var ends = d.Ends.Select(Rope.Unpack).ToArray();
            var span = new Span(spec, ends[0], ends[1], ends[2], ends[3], d.Length, null, towers) { Id = id, note = d.Note ?? "" };
            if (Guid.TryParse(d.LeftRopeId ?? "", out var lrid)) span.LeftRopeId = lrid;
            if (Guid.TryParse(d.RightRopeId ?? "", out var rrid)) span.RightRopeId = rrid;
            if (d.Shape != null) span.ApplyShape(d.Shape);
            span.LetGo();
            span.Trusted = !d.TowersBear; span.Sim.TopsGone = d.TopsGone & 15;
            if (d.TopEnds is { Count: 4 }) for (int k = 0; k < 4; k++) if (Rope.Unpack(d.TopEnds[k]) is { Tie: RopeTie.World or RopeTie.Body } t) span.Tops[k] = t;
            if (towers != null) span.Sim.SetupTowers(towers, d.MainSags, d.TopsOver);
            span.Sim.Reopen();
            span.Sim.RebuildMasses();
            return span;
        }

        /// <summary>
        /// Which corners hold is not saved by itself: a corner whose anchor went has a loose end, and a bridge that hangs down from one side has let go of the other, though its knots are still there.
        /// Without this a bridge that was cut would be drawn across to the far side again after a restart.
        /// </summary>
        void LetGo()
        {
            bool Held(int k) => Ends[k].Tie != RopeTie.Loose && Sim.State != 5 && Sim.State != (k < 2 ? 4 : 3);
            Sim.PinAL = Held(0); Sim.PinBL = Held(2);
            Sim.PinAR = Sim.SingleCable ? Sim.PinAL : Held(1); Sim.PinBR = Sim.SingleCable ? Sim.PinBL : Held(3);
        }

        static byte[] PackBits(bool[] bits)
        {
            var res = new byte[(bits.Length + 7) / 8];
            for (int i = 0; i < bits.Length; i++) if (bits[i]) res[i >> 3] |= (byte)(1 << (i & 7));
            return res;
        }

        static void UnpackBits(byte[] bytes, bool[] into)
        {
            for (int i = 0; i < into.Length; i++)
                into[i] = (i >> 3) < bytes.Length && (bytes[i >> 3] & (1 << (i & 7))) != 0;
        }
    }
}
