using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Cloth on the server. It works out only what matters to more than the eye: what a sheet pulls on a ship or a load, and whether the wind tears it. What hangs on land costs a sum now and then.
    /// </summary>
    internal sealed class ClothYard
    {
        readonly ICoreServerAPI sapi; readonly SideRegistry reg; readonly RopeYard ropes; readonly List<string> gone = new();
        public event Action<AtlasClothsPacket> News; public event Action<Cloth> Tore; public event Action<Cloth, int> CameOff;
        public ClothYard(ICoreServerAPI sapi, SideRegistry reg, RopeYard ropes)
        {
            (this.sapi, this.reg, this.ropes) = (sapi, reg, ropes);
            ropes.ClothTouched += id => { if (reg.Cloths.TryGetValue(id, out var c)) c.CheckIn = 0; };
        }

        public Cloth Add(ClothSpec spec, IReadOnlyList<RopeEnd> corners, double slack, IReadOnlyList<Vec3d> cut)
        {
            if (spec == null || corners == null || corners.Count is < 3 or > 4) return null;
            var at = new V3[4]; for (int k = 0; k < 4; k++) { int i = System.Math.Min(k, corners.Count - 1); if (cut != null) at[k] = Rope.Of(cut[System.Math.Min(i, cut.Count - 1)]); else if (ropes.Knot(corners[i]) is { } p) at[k] = p; else return null; if (!at[k].Sound) return null; }
            var c = new Cloth(spec, corners, at, System.Math.Clamp(slack, 0, 1)); if (c.Area < .05) return null; reg.Cloths[c.Id] = c; return c;
        }

        public void Remove(Guid id) { if (reg.Cloths.TryRemove(id, out _)) gone.Add(id.ToString("N")); }

        public void Tie(Guid id, int corner, RopeEnd to)
        {
            if (to == null || corner is < 0 or > 3 || !reg.Cloths.TryGetValue(id, out var c)) return;
            bool point = corner >= 2 && (c.Cut[2] - c.Cut[3]).Length < .01; if (point) c.Ends[2] = c.Ends[3] = to; else c.Ends[corner] = to; c.Were = null; c.CheckIn = 0; c.Changed = true;
            AnchorNet(c, null);
        }

        void Retie(System.Func<RopeEnd, RopeEnd> to, bool spread = false)
        {
            foreach (var c in reg.Cloths.Values)
            {
                bool touched = false;
                for (int k = 0; k < 4; k++) if (to(c.Ends[k]) is { } e) { c.Ends[k] = e; c.Were = null; c.CheckIn = 0; c.Changed = true; touched = true; }
                if (spread && touched) AnchorNet(c, null);
            }
        }
        /// <summary>Blocks turned into a ship: what was tied to them now sails.</summary>
        public void Aboard(SubGridBody body, IEnumerable<BlockPos> blocks, System.Func<Vec3d, Vec3d> toLocal, System.Func<BlockPos, BlockPos> toCell) { if (reg.Cloths.IsEmpty) return; var set = new HashSet<BlockPos>(blocks); Retie(e => e.Tie == RopeTie.World && e.Cell != null && set.Contains(e.Cell) ? RopeEnd.ToBody(body.Id, toLocal(e.At), toCell(e.Cell)) : null); }
        public void Ashore(Guid body, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block) => Retie(e => e.Tie == RopeTie.Body && e.BodyId == body ? RopeEnd.ToWorld(knot(e.At), e.Cell == null ? null : block(e.Cell)) : null, spread: true);

        /// <summary>Spreads restored sleeping cloths to their true world/body/shroud positions right after save-game load so CornerAt never returns (0,0,0).</summary>
        public void SpreadAll()
        {
            if (reg.Cloths.IsEmpty) return;
            CollectShrouds();
            foreach (var c in reg.Cloths.Values)
            {
                var cShrouds = shrouds.TryGetValue(c.Id, out var list) && list.Count > 0 ? list : null;
                if (cShrouds != null) c.HadShrouds = true;
                AnchorNet(c, cShrouds);
            }
        }

        void AnchorNet(Cloth c, List<Shroud> cShrouds)
        {
            bool anyEnd = false;
            for (int k = 0; k < 4; k++) { nowBuf[k] = ropes.Knot(c.Ends[k]); if (nowBuf[k] != null) anyEnd = true; }
            if (anyEnd)
            {
                c.Were ??= new V3[4];
                for (int k = 0; k < 4; k++) c.Were[k] = c.First(k, nowBuf);
                c.Net.Spread(c.Were[0], c.Were[1], c.Were[2], c.Were[3], c.Slack);
            }
            else if (cShrouds is { Count: > 0 })
            {
                c.Were ??= new V3[4];
                InitParachuteCorners(c, cShrouds);
                c.Net.Spread(c.Were[0], c.Were[1], c.Were[2], c.Were[3], c.Slack);
            }
        }

        readonly record struct Shroud(Rope Rope, int Corner, RopeEnd Other, bool ClothAtB);
        readonly Dictionary<Guid, List<Shroud>> shrouds = new();
        readonly List<Sheet.Tether> tethers = new(4);
        readonly List<Sheet.TetherBody> tbodies = new(2);
        readonly Dictionary<Guid, int> bodyGroups = new(2);
        readonly List<(Shroud S, V3 Anchor, double HalfKg)> activeShrouds = new(4);
        readonly Dictionary<SubGridBody, (V3 Sum, V3 TorqueSum, List<(V3 F, V3 At)> Forces)> bodyTotals = new(2);
        readonly List<List<(V3 F, V3 At)>> forcePool = new(4);
        readonly List<RopeHull> nearHulls = new(2);
        readonly V3?[] nowBuf = new V3?[4];

        void CollectShrouds()
        {
            foreach (var list in shrouds.Values) list.Clear();
            if (reg.Ropes.IsEmpty) return;
            foreach (var r in reg.Ropes.Values)
            {
                bool aCloth = r.A.Tie == RopeTie.Cloth && reg.Cloths.ContainsKey(r.A.ClothId);
                bool bCloth = r.B.Tie == RopeTie.Cloth && reg.Cloths.ContainsKey(r.B.ClothId);
                if (aCloth == bCloth) continue;
                var ce = bCloth ? r.B : r.A; var other = bCloth ? r.A : r.B;
                if (other.Tie is not (RopeTie.World or RopeTie.Body or RopeTie.Hand) || !ropes.There(other)) continue;
                if (!shrouds.TryGetValue(ce.ClothId, out var list)) shrouds[ce.ClothId] = list = new List<Shroud>(4);
                list.Add(new Shroud(r, System.Math.Clamp(ce.Corner, 0, 3), other, bCloth));
            }
        }

        /// <summary>One step, before the ropes: what it pulls belongs to what pushes a ship or slows a falling load during this step.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Step(double dt)
        {
            if (reg.Cloths.IsEmpty) return;
            CollectShrouds();
            foreach (var c in reg.Cloths.Values)
            {
                bool hasShrouds = shrouds.TryGetValue(c.Id, out var cShrouds) && cShrouds.Count > 0;
                if (hasShrouds) c.HadShrouds = true;
                if ((c.CheckIn -= dt) <= 0) { c.CheckIn = .5 + sapi.World.Rand.NextDouble() * .1; Look(c, hasShrouds ? cShrouds : null); if (!reg.Cloths.ContainsKey(c.Id)) continue; }
                else if (!c.Awake && hasShrouds && ShroudNeedsWake(c, cShrouds))
                {
                    c.Awake = true; c.Net.Rest = 0;
                    for (int m = 0; m < cShrouds.Count; m++) { cShrouds[m].Rope.Line.Asleep = false; cShrouds[m].Rope.Line.Rest = 0; }
                }
                if (!c.Awake) continue;
                bool anyEnd = false;
                for (int k = 0; k < 4; k++) { nowBuf[k] = ropes.Knot(c.Ends[k]); if (nowBuf[k] != null) anyEnd = true; }
                if (c.Were == null)
                {
                    c.Were = new V3[4]; c.WindIn = 0;
                    if (hasShrouds && !anyEnd) InitParachuteCorners(c, cShrouds);
                    else for (int k = 0; k < 4; k++) c.Were[k] = c.First(k, nowBuf);
                    c.Net.Spread(c.Were[0], c.Were[1], c.Were[2], c.Were[3], c.Slack);
                }
                bool jumped = false;
                for (int k = 0; k < 4; k++) if (nowBuf[k] is { } p && (p - c.Were[k]).Length > 12) { jumped = true; break; }
                if (jumped) { c.Were = null; c.AnchorMid = null; continue; }      // set down somewhere else altogether
                tethers.Clear(); tbodies.Clear(); bodyGroups.Clear(); activeShrouds.Clear();
                if (hasShrouds)
                {
                    V3 anchorSum = default;
                    for (int m = 0; m < cShrouds.Count; m++)
                    {
                        var sh = cShrouds[m];
                        if (ropes.Knot(sh.Other) is not { } anchor) continue;
                        anchorSum += anchor;
                        int bg = -1; V3 vel = default;
                        if (sh.Other.Tie == RopeTie.Body && reg.Bodies.TryGetValue(sh.Other.BodyId, out var b))
                        {
                            if (!bodyGroups.TryGetValue(b.Id, out bg))
                            {
                                bg = tbodies.Count; bodyGroups[b.Id] = bg;
                                tbodies.Add(new Sheet.TetherBody
                                {
                                    Vel = Rope.Of(b.LinearVelocity),
                                    InvMass = b.IsAnchored ? 0 : 1.0 / System.Math.Max(1.0, b.Moves),
                                    Gravity = !b.IsAnchored && !b.OnGround && b.SubmergedBlocks <= 0
                                });
                            }
                        }
                        else if (sh.Other.Tie == RopeTie.Hand) vel = sh.ClothAtB ? sh.Rope.HandA : sh.Rope.HandB;
                        double soft = sh.Rope.Length / System.Math.Max(1.0, sh.Rope.Spec.Breaks / System.Math.Max(1e-4, sh.Rope.Spec.Stretch));
                        double halfKg = .5 * sh.Rope.Length * sh.Rope.Spec.KgPerBlock;
                        tethers.Add(new Sheet.Tether { Point = Cloth.Corner(c.Net, sh.Corner), Anchor = anchor, Vel = vel, Length = sh.Rope.Length, Soft = soft, RopeHalfKg = halfKg, BodyGroup = bg });
                        activeShrouds.Add((sh, anchor, halfKg));
                    }
                    if (!anyEnd && activeShrouds.Count > 0)
                    {
                        var aMid = anchorSum * (1.0 / activeShrouds.Count);
                        if (c.AnchorMid is { } prevMid && (aMid - prevMid).Length > 12)
                        {
                            c.AnchorMid = aMid; c.Were = new V3[4];
                            InitParachuteCorners(c, cShrouds);
                            c.Net.Spread(c.Were[0], c.Were[1], c.Were[2], c.Were[3], c.Slack);
                            continue;
                        }
                        c.AnchorMid = aMid;
                    }
                }
                else c.AnchorMid = null;
                c.Hold(c.Net, k => nowBuf[k], c.Were, dt);
                c.Net.SetTethers(tethers, tbodies);
                var mid = c.Net.P[c.Net.At(c.Net.U / 2, c.Net.V / 2)];
                int holes = 0; if (c.Net.Torn) { var wh = c.Net.Whole; for (int hi = 0; hi < wh.Length; hi++) if (!wh[hi]) holes++; }
                System.Action<V3, V3, List<RopeWall>> groundSolids = null;
                IReadOnlyList<RopeHull> shipHulls = null;
                bool allPinned = true;
                for (int k = 0; k < 4; k++) if (c.Ends[k].Tie == RopeTie.Loose) { allPinned = false; break; }
                // Taut sails pinned at all corners only need coarse aerodynamic pull on the server; colliding them against their own masts/yards
                // violates Newton's 3rd law and quadruples server cost. Draping tarps (Slack >= 0.15), loose/flag cloths, and parachutes collide with ship decks.
                bool draping = activeShrouds.Count > 0 || !allPinned || c.Slack >= 0.15;
                bool needGround = activeShrouds.Count > 0 || !anyEnd;
                bool needHulls = draping && !reg.Bodies.IsEmpty;
                if (needGround || needHulls)
                {
                    var pts = c.Net.P; V3 lo = pts[0], hi = pts[0];
                    for (int pi = 1; pi < pts.Length; pi++)
                    {
                        var p = pts[pi];
                        lo = new V3(System.Math.Min(lo.X, p.X), System.Math.Min(lo.Y, p.Y), System.Math.Min(lo.Z, p.Z));
                        hi = new V3(System.Math.Max(hi.X, p.X), System.Math.Max(hi.Y, p.Y), System.Math.Max(hi.Z, p.Z));
                    }
                    if (needGround)
                    {
                        bool nearGround = ropes.Land != null ? ropes.Land.Any(lo - new V3(2, 2, 2), hi + new V3(2, 2, 2)) : NearTerrain(lo, hi);
                        if (nearGround) groundSolids = ropes.WorldSolids;
                    }
                    if (needHulls)
                    {
                        bool anyBody = false; for (int k = 0; k < 4; k++) if (c.Ends[k].Tie == RopeTie.Body) { anyBody = true; break; }
                        RopeYard.CollectHulls(reg, lo, hi, nearHulls, rewindSec: anyBody ? dt : 0);
                        if (nearHulls.Count > 0) shipHulls = nearHulls;
                    }
                }
                if ((c.WindIn -= dt) <= 0) { c.Wind = ropes.Wind(mid); c.WindIn = .5; c.Here = AtlasCore.Api.AtlasAir.At(sapi.World, new Vec3d(mid.X, mid.Y, mid.Z)); }
                c.Net.Step(dt, c.Wind, Air.Density(15, mid.Y - sapi.World.SeaLevel, c.Here), groundSolids, shipHulls);
                bool allSound = true; { var pts = c.Net.P; for (int pi = 0; pi < pts.Length; pi++) if (!pts[pi].Sound) { allSound = false; break; } }
                if (!allSound) { c.Were = null; continue; }
                if (c.Net.Torn)
                {
                    int holesNow = 0; var wh = c.Net.Whole; for (int hi = 0; hi < wh.Length; hi++) if (!wh[hi]) holesNow++;
                    if (holesNow != holes) { c.Changed = true; Tore?.Invoke(c); }
                }
                System.Array.Clear(c.Pulls); int i = 0; bool point = (c.Cut[2] - c.Cut[3]).Length < .01;
                for (int k = 0; k < 4; k++) if (nowBuf[k] is { } p) { c.Were[k] = p; if (i < c.Net.Pull.Length) c.Pulls[k] = c.Net.Pull[i++]; }
                if (point) for (; i < c.Net.Pull.Length; i++) c.Pulls[3] += c.Net.Pull[i];
                int poolIdx = 0; bodyTotals.Clear();
                void QueueForce(SubGridBody b, V3 f, V3 at)
                {
                    double most = b.Mass * 40; if (f.Length > most) f *= most / f.Length;
                    if (!bodyTotals.TryGetValue(b, out var acc))
                    {
                        List<(V3 F, V3 At)> fl;
                        if (poolIdx < forcePool.Count) { fl = forcePool[poolIdx++]; fl.Clear(); }
                        else { fl = new List<(V3, V3)>(4); forcePool.Add(fl); poolIdx++; }
                        fl.Add((f, at));
                        bodyTotals[b] = (f, default, fl);
                    }
                    else { acc.Forces.Add((f, at)); bodyTotals[b] = (acc.Sum + f, acc.TorqueSum, acc.Forces); }
                }
                void QueueTorque(SubGridBody b, V3 tq)
                {
                    double maxT = b.Mass * 40.0 * System.Math.Max(1.0, b.BoundingRadius);
                    if (tq.Length > maxT) tq *= maxT / tq.Length;
                    if (!bodyTotals.TryGetValue(b, out var acc))
                    {
                        List<(V3 F, V3 At)> fl;
                        if (poolIdx < forcePool.Count) { fl = forcePool[poolIdx++]; fl.Clear(); }
                        else { fl = new List<(V3, V3)>(4); forcePool.Add(fl); poolIdx++; }
                        bodyTotals[b] = (default, tq, fl);
                    }
                    else bodyTotals[b] = (acc.Sum, acc.TorqueSum + tq, acc.Forces);
                }
                for (int k = 0; k < 4; k++)
                {
                    if (c.Ends[k].Tie != RopeTie.Body || !reg.Bodies.TryGetValue(c.Ends[k].BodyId, out var b) || b.IsAnchored || nowBuf[k] is not { } at) continue;
                    QueueForce(b, c.Pulls[k], at);
                }
                // Apply equal-and-opposite hull contact reaction forces & torques so ship-pinned draping cloths obey Newton's 3rd law.
                for (int ri = 0; ri < c.Net.HullReactionCount; ri++)
                {
                    var (key, rf, rt) = c.Net.GetHullReaction(ri);
                    if (key is not Guid bid || !reg.Bodies.TryGetValue(bid, out var b) || b.IsAnchored) continue;
                    if (rf.Dot(rf) > 1e-8) QueueForce(b, rf, Rope.Of(b.Hub));
                    if (rt.Dot(rt) > 1e-8) QueueTorque(b, rt);
                }
                for (int m = 0; m < activeShrouds.Count; m++)
                {
                    var (sh, anchor, halfKg) = activeShrouds[m];
                    var pull = c.Net.TetherPull[m]; double tension = c.Net.TetherTension[m];
                    c.Pulls[sh.Corner] += pull;
                    if (sh.Other.Tie == RopeTie.Body && reg.Bodies.TryGetValue(sh.Other.BodyId, out var b) && !b.IsAnchored)
                    {
                        var ropeW = !b.OnGround || tension > 5 ? new V3(0, -Air.Gravity * halfKg, 0) : default;
                        var netF = pull + ropeW;
                        if (netF.Length > 1e-4) QueueForce(b, netF, anchor);
                    }
                    var tip = c.Net.P[Cloth.Corner(c.Net, sh.Corner)];
                    var pArr = sh.Rope.Line.P; int np = sh.Rope.Line.Pieces;
                    V3 p0 = sh.ClothAtB ? anchor : tip, p1 = sh.ClothAtB ? tip : anchor;
                    for (int s = 0; s <= np; s++) pArr[s] = p0 + (p1 - p0) * ((double)s / np);
                    sh.Rope.Line.Tension = tension; sh.Rope.Line.Tightest = np / 2;
                    sh.Rope.Line.Asleep = false; sh.Rope.Line.Rest = 0; sh.Rope.Measured = false;
                    ropes.CheckBreak(sh.Rope, dt);
                }
                foreach (var (b, acc) in bodyTotals)
                {
                    if (b.IsSleeping)
                    {
                        double wakeThreshold = b.OnGround ? System.Math.Max(25.0, b.Mass * .25) : System.Math.Min(b.Mass * .005, 25.0);
                        // On ground, downward gravity from a resting cloth cannot move a supported body; only horizontal pull or upward lift wakes it.
                        double wakeForce = b.OnGround ? System.Math.Sqrt(acc.Sum.X * acc.Sum.X + acc.Sum.Z * acc.Sum.Z) + System.Math.Max(0, acc.Sum.Y) : acc.Sum.Length;
                        if (wakeForce < wakeThreshold) continue;
                        b.Wake();
                    }
                    var fl = acc.Forces;
                    for (int fi = 0; fi < fl.Count; fi++) b.AddAmbientForce(Rope.Of(fl[fi].F), Rope.Of(fl[fi].At));
                    if (acc.TorqueSum.Dot(acc.TorqueSum) > 1e-8) b.AccumulatedTorque.Add(Rope.Of(acc.TorqueSum));
                }
            }
        }

        bool NearTerrain(V3 lo, V3 hi)
        {
            var ba = sapi.World.BlockAccessor;
            int x0 = (int)System.Math.Floor(lo.X - 1), x1 = (int)System.Math.Floor(hi.X + 1);
            int z0 = (int)System.Math.Floor(lo.Z - 1), z1 = (int)System.Math.Floor(hi.Z + 1);
            int mx = (x0 + x1) >> 1, mz = (z0 + z1) >> 1;
            int floorY = (int)System.Math.Floor(lo.Y) - 2;
            if (ba.GetRainMapHeightAt(mx, mz) >= floorY) return true;
            if (ba.GetRainMapHeightAt(x0, z0) >= floorY || ba.GetRainMapHeightAt(x1, z0) >= floorY || ba.GetRainMapHeightAt(x0, z1) >= floorY || ba.GetRainMapHeightAt(x1, z1) >= floorY) return true;
            return false;
        }

        void InitParachuteCorners(Cloth c, List<Shroud> cShrouds)
        {
            V3 anchorSum = default; int anchorN = 0; double minLen = double.MaxValue;
            var saved = new V3?[4];
            foreach (var sh in cShrouds)
            {
                if (ropes.Knot(sh.Other) is not { } a) continue;
                anchorSum += a; anchorN++; minLen = System.Math.Min(minLen, sh.Rope.Length);
                var p = sh.Rope.Line.P;
                if (p is { Length: > 1 })
                {
                    var tip = sh.ClothAtB ? p[^1] : p[0];
                    if (tip.Sound && (tip - a).Length <= sh.Rope.Length + 2.5 && (tip - a).Length > .2) saved[sh.Corner] = tip;
                }
            }
            bool allSaved = true; for (int k = 0; k < 4; k++) if (saved[k] == null) { allSaved = false; break; }
            if (allSaved) { for (int k = 0; k < 4; k++) c.Were[k] = saved[k].Value; return; }
            var mid = anchorN > 0 ? anchorSum * (1.0 / anchorN) : default;
            var cutMid = (c.Cut[0] + c.Cut[1] + c.Cut[2] + c.Cut[3]) * .25;
            double lift = System.Math.Clamp((minLen < 1e8 ? minLen : 4.0) * .75, 1.2, 6.0);
            for (int k = 0; k < 4; k++)
            {
                if (saved[k] is { } sp) { c.Were[k] = sp; continue; }
                var off = c.Cut[k] - cutMid;
                c.Were[k] = new V3(mid.X + off.X, mid.Y + lift + off.Y * .1, mid.Z + off.Z);
            }
        }

        bool ShroudNeedsWake(Cloth c, List<Shroud> cShrouds)
        {
            for (int m = 0; m < cShrouds.Count; m++)
            {
                var sh = cShrouds[m];
                if (sh.Other.Tie == RopeTie.Hand) return true;
                if (sh.Other.Tie == RopeTie.Body && reg.Bodies.TryGetValue(sh.Other.BodyId, out var b) && !b.IsAnchored && !b.IsSleeping)
                {
                    if ((b.OnGround || b.SubmergedBlocks > 0) && b.LinearVelocity.LengthSq() < .09 && c.Net.Rest >= 2.5) continue;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Is everything still there that it is tied to, and is there anything to work out?</summary>
        void Look(Cloth c, List<Shroud> cShrouds)
        {
            for (int k = 0; k < 4; k++) if (!ropes.There(c.Ends[k])) { c.Ends[k] = RopeEnd.Loose(); c.Were = null; c.Changed = true; CameOff?.Invoke(c, k); if (!reg.Cloths.ContainsKey(c.Id)) return; }
            bool anyEnd = false;
            for (int k = 0; k < 4; k++) if (c.Ends[k].Tie != RopeTie.Loose) { anyEnd = true; break; }
            if (!anyEnd && cShrouds is not { Count: > 0 })
            {
                if (c.HadShrouds)
                {
                    c.HadShrouds = false; c.Changed = true;
                    CameOff?.Invoke(c, 0);
                    if (!reg.Cloths.ContainsKey(c.Id)) return;
                }
                // Still alive after losing all supports (e.g. non-CanvasSystem mod cloth): keep awake while falling until grounded, never freeze midair.
                bool falling = c.Net.Rest < 2.5;
                if (c.Awake != falling) { c.Awake = falling; if (!falling) System.Array.Clear(c.Pulls); }
                return;
            }
            if (c.Were == null) AnchorNet(c, cShrouds);
            bool moves = false;
            SubGridBody sleepBody = null;
            for (int k = 0; k < 4; k++)
            {
                if (c.Ends[k].Tie == RopeTie.Body && reg.Bodies.TryGetValue(c.Ends[k].BodyId, out var b) && !b.IsAnchored)
                {
                    if (!b.IsSleeping) { moves = true; break; }
                    sleepBody ??= b;
                }
            }
            if (!moves && cShrouds is { Count: > 0 })
            {
                moves = ShroudNeedsWake(c, cShrouds) || c.Net.Rest < 2.5;
            }
            if (!moves)
            {
                // Tied to land (or resting on world/grounded/sleeping bodies). Wake only if wind could tear the cloth or push a sleeping unanchored body past its wake threshold.
                V3? at = null;
                for (int k = 0; k < 4; k++) if (ropes.Knot(c.Ends[k]) is { } kp) { at = kp; break; }
                if (at == null && cShrouds is { Count: > 0 })
                    for (int m = 0; m < cShrouds.Count; m++) if (ropes.Knot(cShrouds[m].Other) is { } ap) { at = ap; break; }
                if (at is not { } p) { c.Awake = false; return; }
                double blows = ropes.Wind(p).Length, wide = System.Math.Max((c.Cut[1] - c.Cut[0]).Length, (c.Cut[3] - c.Cut[0]).Length);
                moves = .6 * 1.225 * blows * blows * wide > .5 * c.Spec.Breaks;
                if (!moves && sleepBody != null)
                {
                    double wakeThreshold = sleepBody.OnGround ? System.Math.Max(25.0, sleepBody.Mass * .25) : System.Math.Min(sleepBody.Mass * .005, 25.0);
                    moves = .6 * 1.225 * blows * blows * c.Area > wakeThreshold;
                }
            }
            if (c.Awake != moves)
            {
                c.Awake = moves;
                if (moves && cShrouds is not { Count: > 0 }) c.Were = null;
                if (!moves) System.Array.Clear(c.Pulls);
            }
            if (!moves && cShrouds is { Count: > 0 })
                for (int m = 0; m < cShrouds.Count; m++) cShrouds[m].Rope.Line.Asleep = true;
        }

        public void Tell(double time)
        {
            AtlasClothsPacket pkt = null; if (gone.Count > 0) { pkt = new() { Gone = new(gone) }; gone.Clear(); }
            foreach (var c in reg.Cloths.Values) if (c.Changed) { c.Changed = false; ((pkt ??= new()).Cloths ??= new()).Add(c.Pack()); }
            if (pkt != null) News?.Invoke(pkt);
        }
    }
}
