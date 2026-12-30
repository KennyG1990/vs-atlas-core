using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>Cloth on a player's screen. Its folds are worked out here and nowhere else: from the server it only knows where the corners are tied and what has torn.</summary>
    internal sealed class ClothView : IRenderer
    {
        const double Step = .025, Far = 160;
        sealed class Track { public AirHere Here; public double AirAt = -9; public double Owed; public V3[] Were; public readonly Dictionary<Guid, V3> PrevAnchors = new(); public MeshRef Mesh; public int Room, RoomI; public V3 From; public Vec4f Light = new(1, 1, 1, 1); public double Lit = -9; public bool Fresh, Drawn; public void Drop() { Mesh?.Dispose(); Mesh = null; } }

        readonly ICoreClientAPI capi; readonly Dictionary<Guid, Track> tracks = new(); readonly float[] model = Mat4f.Create(), mvp = Mat4f.Create(); readonly MeshData mesh = new(1024, 1536, false, true, true, true); readonly Dictionary<string, TextureAtlasPosition> skins = new();
        readonly List<RopeHull> nearHulls = new(2);
        readonly V3[] fromBuf = new V3[4];
        Cloth trial; readonly Track trialOn = new();
        /// <summary>For tests only: 1 casts no shadow, 2 lights every cell by itself.</summary>
        internal static int Shade;

        public double RenderOrder => .455; public int RenderRange => 256;
        public ClothView(ICoreClientAPI capi) { this.capi = capi; foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.RegisterRenderer(this, s, "atlasphysics-cloth"); }
        static SideRegistry Reg => AtlasGridRegistry.ForSide(EnumAppSide.Client);

        public void StartOver(List<AtlasClothDto> all) { foreach (var t in tracks.Values) t.Drop(); tracks.Clear(); if (all != null) foreach (var d in all) Take(d); }

        void Take(AtlasClothDto d)
        {
            if (Cloth.Unpack(d) is not { } c) return;
            // Tied differently or torn, but still the same cloth on screen: it moves on from where it is.
            if (Reg.Cloths.TryGetValue(c.Id, out var old) && old.Seen is { } seen) { c.Seen = seen; Rip(c); } else if (tracks.TryGetValue(c.Id, out var t)) t.Were = null;
            Reg.Cloths[c.Id] = c;
        }

        public void Receive(AtlasClothsPacket m)
        {
            if (m == null || Reg == null) return; if (m.Cloths != null) foreach (var d in m.Cloths) Take(d);
            if (m.Gone != null) foreach (var g in m.Gone) if (Guid.TryParse(g, out var id)) { Reg.Cloths.TryRemove(id, out _); if (tracks.Remove(id, out var t)) t.Drop(); }
        }

        /// <summary>The same holes in the fine net as in the coarse one.</summary>
        static void Rip(Cloth c) { var (s, n) = (c.Seen, c.Net); if (!n.Torn) return; for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++) if (!n.Whole[(int)((v + .5) / s.V * n.V) * n.U + (int)((u + .5) / s.U * n.U)] && s.Whole[v * s.U + u]) s.Tear(v * s.U + u); }

        /// <summary>Shows how a piece would hang between these corners and a last one that is still being chosen. Null takes it away.</summary>
        public ICloth Try(ClothSpec spec, IReadOnlyList<RopeEnd> corners, Vec3d last, double slack)
        {
            if (spec == null || corners == null || corners.Count + (last != null ? 1 : 0) is < 3 or > 4) { trial = null; return null; }
            var ends = corners.ToList(); if (last != null) ends.Add(RopeEnd.ToWorld(last, null)); var at = new V3[4]; for (int k = 0; k < 4; k++) { if (Knot(ends[System.Math.Min(k, ends.Count - 1)]) is not { } p) { trial = null; return null; } at[k] = p; }
            if (trial == null || trial.Ends.Distinct().Count() != ends.Count || Enumerable.Range(0, 4).Any(k => (trial.Cut[k] - at[k]).Length > .12)) { trial = new Cloth(spec, ends, at, slack); (trialOn.Were, trialOn.Owed) = (null, .5); }
            return trial;
        }

        // ------------------------------------------------------------ bags that fill

        sealed class Bag : IDisposable
        {
            public ClothSpec Spec; public Sheet S; public V3 Mouth; public double Room, High, Was, ThroatLift, CurLift; public System.Func<double> Share; public V3[] FootFull, FootLow; public List<(int, V3, V3)> Foot; public readonly Track T = new(); public List<Bag> From;
            public void Dispose() { From.Remove(this); T.Drop(); }
        }
        readonly List<Bag> bags = new();

        static double Smoothstep(double t) { t = System.Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

        public IDisposable Show(ClothSpec spec, Vec3d mouth, IReadOnlyList<Vec3d> rings, double turn, System.Func<double> share, bool full)
        {
            if (spec == null || rings == null || rings.Count < 3) return null; var m = Rope.Of(mouth); double far = rings.Max(r => System.Math.Max(r.X, r.Z)); int around = System.Math.Clamp((int)(far * 2), 16, 36);
            var s = Sheet.Bag(m, around, rings.Select(r => (r.Y, r.X, r.Z)).ToList(), spec.KgPerArea, spec.Breaks, spec.Stretch); double c = System.Math.Cos(turn), q = System.Math.Sin(turn); if (turn != 0) for (int i = 0; i < s.Points; i++) { var d = s.P[i] - m; s.P[i] = m + new V3(d.X * c - d.Z * q, d.Y, d.X * q + d.Z * c); }
            double throatLift = rings[0].Y;
            var footFull = new V3[around]; var footLow = new V3[around];
            for (int u = 0; u < around; u++)
            {
                var fp = s.P[s.At(u, 0)];
                footFull[u] = fp;
                double shrink = throatLift > .5 ? .35 : 1.0;
                footLow[u] = new V3(m.X + (fp.X - m.X) * shrink, m.Y + (throatLift > .5 ? .10 : fp.Y - m.Y), m.Z + (fp.Z - m.Z) * shrink);
            }
            double startLift = full || throatLift <= .5 ? 1.0 : 0.0;
            var b = new Bag { Spec = spec, S = s, Mouth = m, Room = System.Math.Max(1, s.Room()), High = rings[^1].Y, ThroatLift = throatLift, CurLift = startLift, Share = share, FootFull = footFull, FootLow = footLow, From = bags, Was = full ? 1 : 0 };
            b.Foot = Enumerable.Range(0, around).Select(u => (s.At(u, 0), startLift >= .99 ? footFull[u] : footLow[u], new V3())).ToList();
            if (full) { s.Hold(b.Foot); s.Stands(m); }
            else
            {
                s.Heap(m, (int)(m.X * 31 + m.Z), new V3(-c, 0, -q));
                if (throatLift > .5) for (int u = 0; u < around; u++) s.P[s.At(u, 0)] = footLow[u];
                s.Hold(b.Foot);
                b.T.Owed = 2; b.T.Fresh = true;
            }
            bags.Add(b); return b;
        }

        void Move(Bag b, double dt)
        {
            var t = b.T; var s = b.S; t.Owed = System.Math.Min(t.Owed + dt, t.Fresh ? 2 : .1); int steps = (int)(t.Owed / Step); if (steps == 0) return; t.Owed -= steps * Step; t.Fresh = false;
            double share = System.Math.Clamp(b.Share?.Invoke() ?? 0, 0, 1); var w = capi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(b.Mouth.X, b.Mouth.Y + 4, b.Mouth.Z)); var wind = new V3(w.X, 0, w.Z) * Air.StiffWind; if (wind.Length > 7) wind *= 7 / wind.Length;      // a crew holds it by its ropes, and does not try in a storm
            double targetLift = b.ThroatLift > .5 ? Smoothstep(share / .35) : 1.0;
            bool lifting = System.Math.Abs(targetLift - b.CurLift) > 1e-4;
            if (!lifting && share < .02 && s.Rest > 3 && wind.Length < 2) { t.Owed = 0; return; }
            s.Fill(share);
            V3 bLo = s.P[0], bHi = s.P[0];
            for (int pi = 1; pi < s.P.Length; pi++) { var p = s.P[pi]; bLo = new V3(System.Math.Min(bLo.X, p.X), System.Math.Min(bLo.Y, p.Y), System.Math.Min(bLo.Z, p.Z)); bHi = new V3(System.Math.Max(bHi.X, p.X), System.Math.Max(bHi.Y, p.Y), System.Math.Max(bHi.Z, p.Z)); }
            RopeYard.CollectHulls(Reg, bLo, bHi, nearHulls);
            var bagHulls = nearHulls.Count > 0 ? nearHulls : null;
            double startLift = b.CurLift, stepSpan = (targetLift - startLift) / steps;
            for (int i = 0; i < steps; i++)
            {
                if (lifting)
                {
                    double l0 = startLift + stepSpan * i, l1 = startLift + stepSpan * (i + 1);
                    for (int u = 0; u < b.Foot.Count; u++)
                    {
                        var p0 = b.FootLow[u] + (b.FootFull[u] - b.FootLow[u]) * l0;
                        var p1 = b.FootLow[u] + (b.FootFull[u] - b.FootLow[u]) * l1;
                        b.Foot[u] = (b.Foot[u].Item1, p0, (p1 - p0) * (1.0 / Step));
                    }
                    s.Hold(b.Foot);
                }
                else if (i == 0 && b.Foot.Count > 0 && b.Foot[0].Item3.Length > 1e-5)
                {
                    for (int u = 0; u < b.Foot.Count; u++)
                        b.Foot[u] = (b.Foot[u].Item1, b.FootLow[u] + (b.FootFull[u] - b.FootLow[u]) * targetLift, new V3());
                    s.Hold(b.Foot);
                }
                s.Step(Step, wind, 1.2, Solids, bagHulls);
            }
            b.CurLift = targetLift;
            if (!s.P.All(p => p.Sound)) { b.Dispose(); return; } t.Drawn = false;
        }

        V3? Knot(RopeEnd e) => e.Tie switch
        {
            RopeTie.World => Rope.Of(e.At),
            RopeTie.Body when Reg.Bodies.TryGetValue(e.BodyId, out var b) => Rope.Of(b.LocalToWorld(e.At)),
            RopeTie.Hand when capi.World.GetEntityById(e.EntityId) is { } who => RopeYard.Hand(who),
            _ => null
        };

        V3? TetherCentroid(Cloth c)
        {
            if (Reg == null || Reg.Ropes.IsEmpty) return null;
            V3 sum = default; int n = 0;
            foreach (var r in Reg.Ropes.Values)
            {
                RopeEnd other = null;
                if (r.A.Tie == RopeTie.Cloth && r.A.ClothId == c.Id) other = r.B;
                else if (r.B.Tie == RopeTie.Cloth && r.B.ClothId == c.Id) other = r.A;
                if (other != null && Knot(other) is { } a) { sum += a; n++; }
            }
            return n > 0 ? sum * (1.0 / n) : null;
        }

        // ------------------------------------------------------------ how it moves

        void Move(Cloth c, Track t, double dt, double away)
        {
            var now = new V3?[4]; for (int k = 0; k < 4; k++) now[k] = Knot(c.Ends[k]);
            List<(Rope R, int Corner, V3 Anchor, bool ClothAtB)> shrouds = null;
            if (Reg != null && !Reg.Ropes.IsEmpty)
            {
                foreach (var r in Reg.Ropes.Values)
                {
                    bool aC = r.A.Tie == RopeTie.Cloth && r.A.ClothId == c.Id;
                    bool bC = r.B.Tie == RopeTie.Cloth && r.B.ClothId == c.Id;
                    if (aC == bC) continue;
                    var ce = bC ? r.B : r.A; var other = bC ? r.A : r.B;
                    if (Knot(other) is not { } anchor) continue;
                    (shrouds ??= new List<(Rope, int, V3, bool)>(4)).Add((r, System.Math.Clamp(ce.Corner, 0, 3), anchor, bC));
                }
            }
            bool hasShrouds = shrouds is { Count: > 0 };
            if (c.Seen == null) { c.Seen = c.Weave(.6, 16); Rip(c); t.Were = null; }
            if (t.Were != null && Enumerable.Range(0, 4).Any(k => now[k] is { } p && (p - t.Were[k]).Length > 12)) t.Were = null;
            if (t.Were != null && hasShrouds && !now.Any(p => p != null))
            {
                for (int m = 0; m < shrouds.Count; m++)
                    if (t.PrevAnchors.TryGetValue(shrouds[m].R.Id, out var pa) && (shrouds[m].Anchor - pa).Length > 12) { t.Were = null; break; }
            }
            if (t.Were == null)
            {
                // It comes into sight hanging, not falling: a second and a half of its life goes by at once.
                t.Were = new V3[4];
                if (hasShrouds && !now.Any(p => p != null))
                {
                    V3 anchorSum = default; double minLen = double.MaxValue; var saved = new V3?[4];
                    foreach (var (r, corner, anchor, clothAtB) in shrouds)
                    {
                        anchorSum += anchor; minLen = System.Math.Min(minLen, r.Length);
                        if (r.Line.P is { Length: > 1 })
                        {
                            var tip = clothAtB ? r.Line.P[^1] : r.Line.P[0];
                            if (tip.Sound && (tip - anchor).Length <= r.Length + 2.5 && (tip - anchor).Length > .2) saved[corner] = tip;
                        }
                    }
                    var midA = anchorSum * (1.0 / shrouds.Count);
                    var cutMid = (c.Cut[0] + c.Cut[1] + c.Cut[2] + c.Cut[3]) * .25;
                    double lift = System.Math.Clamp(minLen * .75, 1.2, 6.0);
                    for (int k = 0; k < 4; k++) t.Were[k] = saved[k] ?? new V3(midA.X + (c.Cut[k].X - cutMid.X), midA.Y + lift + (c.Cut[k].Y - cutMid.Y) * .1, midA.Z + (c.Cut[k].Z - cutMid.Z));
                    c.Seen.Spread(t.Were[0], t.Were[1], t.Were[2], t.Were[3], c.Slack);
                    t.Owed = Step; t.Fresh = false;
                }
                else
                {
                    for (int k = 0; k < 4; k++) t.Were[k] = c.First(k, now);
                    if (now.Any(p => p != null)) c.Seen.Spread(t.Were[0], t.Were[1], t.Were[2], t.Were[3], c.Slack);
                    t.Owed = 1.5; t.Fresh = true;
                }
                t.PrevAnchors.Clear();
                if (hasShrouds) for (int m = 0; m < shrouds.Count; m++) t.PrevAnchors[shrouds[m].R.Id] = shrouds[m].Anchor;
            }
            bool moved = Enumerable.Range(0, 4).Any(k => now[k] is { } p && (p - t.Were[k]).Length > .001);
            if (!moved && hasShrouds)
            {
                if (t.PrevAnchors.Count != shrouds.Count) moved = true;
                else for (int m = 0; m < shrouds.Count && !moved; m++)
                    if (!t.PrevAnchors.TryGetValue(shrouds[m].R.Id, out var pa) || (shrouds[m].Anchor - pa).Length > .001) moved = true;
            }
            t.Owed = System.Math.Min(t.Owed + dt, t.Fresh ? 1.5 : .1); double wait = away > 60 ? .1 : Step; if (t.Owed < wait) return;
            bool wasFresh = t.Fresh;
            int steps = (int)(t.Owed / Step); t.Owed -= steps * Step; t.Fresh = false; var mid = c.Seen.P[c.Seen.At(c.Seen.U / 2, c.Seen.V / 2)]; var w = capi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(mid.X, mid.Y, mid.Z)); double clock = capi.ElapsedMilliseconds / 1000.0;
            // What the game calls wind is even. Real wind comes in puffs, and those are what cloth shows.
            double puff = 1 + .18 * System.Math.Sin(clock * 2.1 + mid.X * .3) + .1 * System.Math.Sin(clock * 5.3 + mid.Z * .5), turn = .12 * System.Math.Sin(clock * 1.3 + mid.X * .2); var wind = new V3((w.X - w.Z * turn) * Air.StiffWind * puff, w.Y * Air.StiffWind, (w.Z + w.X * turn) * Air.StiffWind * puff);
            if (!moved && c.Seen.Rest > 2 && wind.Length < 1) { t.Owed = 0; return; }
            if (clock - t.AirAt > 1) (t.Here, t.AirAt) = (AtlasCore.Api.AtlasAir.At(capi.World, new Vec3d(mid.X, mid.Y, mid.Z)), clock);
            double density = Air.Density(15, mid.Y - capi.World.SeaLevel, t.Here); V3 At(int k, int i) => now[k] is { } p ? t.Were[k] + (p - t.Were[k]) * ((double)i / steps) : c.Seen.P[Cloth.Corner(c.Seen, k)];
            var tList = hasShrouds ? new List<Sheet.Tether>(shrouds.Count) : null;
            V3 lo = c.Seen.P[0], hi = c.Seen.P[0];
            for (int pi = 1; pi < c.Seen.P.Length; pi++)
            {
                var p = c.Seen.P[pi];
                lo = new V3(System.Math.Min(lo.X, p.X), System.Math.Min(lo.Y, p.Y), System.Math.Min(lo.Z, p.Z));
                hi = new V3(System.Math.Max(hi.X, p.X), System.Math.Max(hi.Y, p.Y), System.Math.Max(hi.Z, p.Z));
            }
            for (int k = 0; k < 4; k++) if (now[k] is { } np)
            {
                lo = new V3(System.Math.Min(lo.X, np.X), System.Math.Min(lo.Y, np.Y), System.Math.Min(lo.Z, np.Z));
                hi = new V3(System.Math.Max(hi.X, np.X), System.Math.Max(hi.Y, np.Y), System.Math.Max(hi.Z, np.Z));
            }
            System.Action<V3, V3, List<RopeWall>> stepSolids = NearTerrain(lo, hi) ? Solids : null;
            bool anyBody = false; for (int k = 0; k < 4; k++) if (c.Ends[k].Tie == RopeTie.Body) { anyBody = true; break; }
            // Collect nearby hulls once per frame: static current pose during fresh warm-up (no 1.5 s rewind sweep), exact quaternion rewind otherwise.
            IReadOnlyList<RopeHull> stepHulls = null;
            if (Reg != null && !Reg.Bodies.IsEmpty)
            {
                RopeYard.CollectHulls(Reg, lo, hi, nearHulls, rewindSec: wasFresh ? 0 : (anyBody ? steps * Step : 0), staticPose: wasFresh);
                if (nearHulls.Count > 0) stepHulls = nearHulls;
            }
            for (int i = 0; i < steps; i++)
            {
                int j = i;
                for (int k = 0; k < 4; k++) fromBuf[k] = At(k, j);
                c.Hold(c.Seen, k => now[k] == null ? null : At(k, j + 1), fromBuf, Step);
                if (hasShrouds)
                {
                    tList.Clear();
                    for (int m = 0; m < shrouds.Count; m++)
                    {
                        var (r, corner, curA, _) = shrouds[m];
                        var pa = t.PrevAnchors.TryGetValue(r.Id, out var prevV) ? prevV : curA;
                        var a0 = pa + (curA - pa) * ((double)j / steps);
                        var a1 = pa + (curA - pa) * ((double)(j + 1) / steps);
                        double soft = r.Length / System.Math.Max(1.0, r.Spec.Breaks / System.Math.Max(1e-4, r.Spec.Stretch));
                        tList.Add(new Sheet.Tether { Point = Cloth.Corner(c.Seen, corner), Anchor = a0, Vel = (a1 - a0) * (1 / Step), Length = r.Length, Soft = soft, RopeHalfKg = .5 * r.Length * r.Spec.KgPerBlock, BodyGroup = -1 });
                    }
                    c.Seen.SetTethers(tList, null);
                }
                else c.Seen.SetTethers(null, null);
                c.Seen.Step(Step, wind, density, stepSolids, stepHulls);
                if (!wasFresh && stepHulls != null && i + 1 < steps)
                    for (int hiIdx = 0; hiIdx < nearHulls.Count; hiIdx++) Sheet.AdvanceHull(nearHulls[hiIdx], Step);
            }
            for (int k = 0; k < 4; k++) if (now[k] is { } p) t.Were[k] = p;
            t.PrevAnchors.Clear();
            if (hasShrouds) for (int m = 0; m < shrouds.Count; m++) t.PrevAnchors[shrouds[m].R.Id] = shrouds[m].Anchor;
            if (!c.Seen.P.All(p => p.Sound)) t.Were = null; t.Drawn = false;
        }

        bool NearTerrain(V3 lo, V3 hi)
        {
            var ba = capi.World.BlockAccessor;
            int x0 = (int)System.Math.Floor(lo.X - 1), x1 = (int)System.Math.Floor(hi.X + 1);
            int z0 = (int)System.Math.Floor(lo.Z - 1), z1 = (int)System.Math.Floor(hi.Z + 1);
            int mx = (x0 + x1) >> 1, mz = (z0 + z1) >> 1;
            int floorY = (int)System.Math.Floor(lo.Y) - 2;
            if (ba.GetRainMapHeightAt(mx, mz) >= floorY) return true;
            if (ba.GetRainMapHeightAt(x0, z0) >= floorY || ba.GetRainMapHeightAt(x1, z0) >= floorY || ba.GetRainMapHeightAt(x0, z1) >= floorY || ba.GetRainMapHeightAt(x1, z1) >= floorY) return true;
            return false;
        }

        readonly BlockPos at = new(0), beside = new(0);
        void Solids(V3 lo, V3 hi, List<RopeWall> into) => Solids(capi.World.BlockAccessor, at, beside, lo, hi, into);
        internal static void Solids(IBlockAccessor ba, BlockPos at, BlockPos beside, V3 lo, V3 hi, List<RopeWall> into)
        {
            for (int x = (int)System.Math.Floor(lo.X); x <= hi.X; x++) for (int z = (int)System.Math.Floor(lo.Z); z <= hi.Z; z++) for (int y = (int)System.Math.Floor(lo.Y); y <= hi.Y; y++)
            {
                at.Set(x, y, z); var b = ba.GetBlock(at, BlockLayersAccess.MostSolid); if (b == null || b.Id == 0 || b.IsLiquid() || b.GetCollisionBoxes(ba, at) is not { Length: > 0 } boxes) continue; int shut = 0;
                for (int s = 0; s < 6; s++) { var f = sides[s]; beside.Set(x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z); if (ba.GetBlock(beside, BlockLayersAccess.MostSolid) is { Id: not 0 } n && n.SideSolid[f.Opposite.Index]) shut |= 1 << s; }
                foreach (var c in boxes)
                {
                    if (c == null) continue; int s = shut; if (c.X1 > .01) s &= ~1; if (c.X2 < .99) s &= ~2; if (c.Y1 > .01) s &= ~4; if (c.Y2 < .99) s &= ~8; if (c.Z1 > .01) s &= ~16; if (c.Z2 < .99) s &= ~32;
                    into.Add(new RopeWall { Min = new V3(x + c.X1, y + c.Y1, z + c.Z1), Max = new V3(x + c.X2, y + c.Y2, z + c.Z2), Shut = s });
                }
            }
        }
        static readonly BlockFacing[] sides = { BlockFacing.WEST, BlockFacing.EAST, BlockFacing.DOWN, BlockFacing.UP, BlockFacing.NORTH, BlockFacing.SOUTH };

        // ------------------------------------------------------------ how it looks

        TextureAtlasPosition Skin(string path)
        {
            if (skins.TryGetValue(path ?? "", out var known)) return known;
            capi.BlockTextureAtlas.GetOrInsertTexture(new AssetLocation(path ?? "game:block/cloth/linen/plain"), out _, out var pos); return skins[path ?? ""] = pos ?? capi.BlockTextureAtlas.UnknownTexturePosition;
        }

        void Build(Cloth c, Track t, V3 eye) => Build(c.Seen, c.Spec.Texture, (c.Cut[1] - c.Cut[0]).Length / c.Seen.U, System.Math.Max((c.Cut[3] - c.Cut[0]).Length, (c.Cut[2] - c.Cut[1]).Length) / c.Seen.V, t, eye);
        void Build(Sheet s, string texture, double wide, double tall, Track t, V3 eye)
        {
            (wide, tall) = (System.Math.Min(1, wide), System.Math.Min(1, tall)); var skin = Skin(texture); mesh.Clear(); t.From = s.P[0]; float du = skin.x2 - skin.x1, dv = skin.y2 - skin.y1; const float Edge = .04f; var normal = new V3[s.Points];
            for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++)
            {
                int a = s.At(u, v), b = s.At(u + 1, v), d = s.At(u, v + 1), e = s.At(u + 1, v + 1); var n = (s.P[e] - s.P[a]).Cross(s.P[d] - s.P[b]); normal[a] += n; normal[b] += n; normal[d] += n; normal[e] += n;
            }
            for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++)
            {
                if (!s.Whole[v * s.U + u]) continue; int first = mesh.VerticesCount; var face = (s.P[s.At(u + 1, v + 1)] - s.P[s.At(u, v)]).Cross(s.P[s.At(u, v + 1)] - s.P[s.At(u + 1, v)]);
                for (int k = 0; k < 4; k++)
                {
                    // Every other cell shows the weave the other way round, so that it goes on without a seam.
                    int x = k is 1 or 2 ? 1 : 0, y = k >= 2 ? 1 : 0, i = s.At(u + x, v + y); var p = s.P[i] - t.From; var n = Shade == 2 ? face : normal[i]; if (n.Dot(eye - s.P[i]) < 0) n *= -1; n *= 1 / System.Math.Max(1e-9, n.Length);
                    mesh.AddVertexWithFlags((float)p.X, (float)p.Y, (float)p.Z, skin.x1 + du * (Edge + (float)wide * (1 - 2 * Edge) * ((u + x) % 2)), skin.y1 + dv * (Edge + (float)tall * (1 - 2 * Edge) * ((v + y) % 2)), -1, VertexFlags.PackNormal(n.X, n.Y, n.Z));
                }
                foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.AddIndex(first + i);
            }
            double now = capi.ElapsedMilliseconds / 1000.0; if (now - t.Lit > .7) { t.Lit = now; var ba = capi.World.BlockAccessor; float best = -1; foreach (var p in new[] { s.P[s.At(s.U / 2, s.V / 2)], s.P[0], s.P[s.Points - 1] }) { var l = ba.GetLightRGBs((int)System.Math.Floor(p.X), System.Math.Clamp((int)System.Math.Floor(p.Y), 1, ba.MapSizeY - 1), (int)System.Math.Floor(p.Z)); float f = System.Math.Max(l.A, System.Math.Max(l.R, System.Math.Max(l.G, l.B))); if (f > best) (best, t.Light) = (f, l); } }
            Upload(t); t.Drawn = true;
        }

        void Upload(Track t)
        {
            if (mesh.VerticesCount == 0) { t.Mesh?.Dispose(); t.Mesh = null; return; }
            if (t.Mesh == null || t.Mesh.Disposed || mesh.VerticesCount > t.Room || mesh.IndicesCount > t.RoomI)
            {
                t.Mesh?.Dispose(); t.Room = mesh.VerticesCount; t.RoomI = mesh.IndicesCount;
                t.Mesh = capi.Render.UploadMesh(new MeshData(t.Room, t.RoomI, false, true, true, true) { VerticesCount = t.Room, IndicesCount = t.RoomI, XyzStatic = false, UvStatic = false, RgbaStatic = false, FlagsStatic = false, IndicesStatic = false });
            }
            capi.Render.UpdateMesh(t.Mesh, mesh);
        }

        long last;
        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (capi.World?.Player?.Entity is not { } me || Reg == null || Reg.Cloths.IsEmpty && trial == null && bags.Count == 0) return;
            var cam = me.CameraPos; var eye = new V3(cam.X, cam.Y, cam.Z); double view = System.Math.Min(Far, capi.World.Player.WorldData.DesiredViewDistance);
            var all = Reg.Cloths.Values.Select(c => (C: c, T: tracks.TryGetValue(c.Id, out var t) ? t : tracks[c.Id] = new Track())).ToList(); if (trial != null) all.Add((trial, trialOn));
            // The first stage of a frame moves it, whichever that is.
            long frame = capi.ElapsedMilliseconds; bool first = frame != last && !capi.IsGamePaused; double passed = last == 0 ? 0 : System.Math.Min(.1, (frame - last) / 1000.0); last = frame;
            bool shadow = stage != EnumRenderStage.Opaque; var render = capi.Render; IShaderProgram before = null, dark = null; IStandardShaderProgram prog = null; float[] both = null;
            var draw = new List<(Track T, string Texture, V3 At)>();
            foreach (var (c, t) in all)
            {
                var atOpt = Knot(c.Ends[0]) ?? Knot(c.Ends[1]) ?? c.Seen?.P[0] ?? TetherCentroid(c);
                if (atOpt is not { } at) continue;
                double away = (at - eye).Length; if (away > view + 20) continue;
                if (first) Move(c, t, passed, away); if (c.Seen == null) continue; if (!t.Drawn) Build(c, t, eye); if (t.Mesh != null && !t.Mesh.Disposed) draw.Add((t, c.Spec.Texture, at));
            }
            foreach (var b in bags.ToArray())
            {
                if ((b.Mouth - eye).Length > view + 40) continue;
                if (first) Move(b, passed);
                if (!bags.Contains(b)) continue;
                if (!b.T.Drawn) Build(b.S, b.Spec.Texture, 1, 1, b.T, eye);
                if (b.T.Mesh != null && !b.T.Mesh.Disposed) draw.Add((b.T, b.Spec.Texture, b.Mouth));
            }
            foreach (var (t, texture, at) in draw)
            {
                if (shadow && Shade == 1) continue;
                Mat4f.Identity(model); Mat4f.Translate(model, model, (float)(t.From.X - cam.X), (float)(t.From.Y - cam.Y), (float)(t.From.Z - cam.Z));
                if (shadow)
                {
                    if (dark == null)
                    {
                        before = render.CurrentActiveShader; before?.Stop(); dark = capi.Shader.GetProgram(render.UseSSBOs ? (int)EnumShaderProgram.Chunkshadowmap_NoSSBOs : (int)EnumShaderProgram.Chunkshadowmap); dark.Use(); dark.Uniform("origin", 0f, 0f, 0f); render.GlDisableCullFace();
                        both = Mat4f.Mul(new float[16], (float[])render.CurrentProjectionMatrix.Clone(), render.CurrentModelviewMatrix);
                    }
                    dark.BindTexture2D("tex2d", Skin(texture).atlasTextureId, 0); dark.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, both, model)); render.RenderMesh(t.Mesh); continue;
                }
                if (prog == null)
                {
                    render.GlDisableCullFace(); prog = render.PreparedStandardShader((int)at.X, (int)at.Y, (int)at.Z); prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix; prog.AlphaTest = .05f; prog.TempGlowMode = 0; prog.RgbaGlowIn = new Vec4f(); prog.SsaoAttn = 0;
                }
                prog.RgbaLightIn = t.Light; prog.ModelMatrix = model; prog.Tex2D = Skin(texture).atlasTextureId; render.RenderMesh(t.Mesh);
            }
            prog?.Stop(); if (dark != null) { dark.Stop(); before?.Use(); } if (prog != null || dark != null) render.GlEnableCullFace();
        }

        public void Dispose() { foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.UnregisterRenderer(this, s); foreach (var t in tracks.Values) t.Drop(); trialOn.Drop(); foreach (var b in bags.ToArray()) b.Dispose(); tracks.Clear(); }
    }
}
