using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>All ropes on the server: what they are tied to, what they pull on, who hangs on them, and when they break.</summary>
    internal sealed class RopeYard
    {
        readonly ICoreServerAPI sapi;
        readonly SideRegistry reg;
        readonly BlockPos at = new(0), beside = new(0);
        readonly List<string> gone = new();
        readonly Dictionary<long, (Guid Rope, AtlasGripPacket Grip, long Ms)> grips = new();
        /// <summary>Whose rope was cut above their hands a moment ago: which piece they were on, which they are on now, and how much shorter it is above them.</summary>
        readonly Dictionary<(long Entity, Guid From), (Guid To, double Cut, long Ms)> passed = new();
        readonly System.Func<V3, V3> windFn;
        readonly System.Action<V3, V3, List<RopeWall>> solidsFn;
        readonly System.Func<V3, bool> waterFn;
        public event Action<IRope, IRope> Broke;
        public event Action<IRope, bool> CameOff;
        public event Action<AtlasRopesPacket> News;
        internal System.Func<Guid, Guid, double, bool> SpanCut;
        internal System.Action<Guid, Guid> SpanRopeRemoved;
        internal System.Action<Guid, double> SpanSetLength;

        public RopeYard(ICoreServerAPI sapi, SideRegistry reg)
        {
            (this.sapi, this.reg) = (sapi, reg);
            windFn = Wind;
            solidsFn = Solids;
            waterFn = Water;
        }

        // ------------------------------------------------------------ made, tied, cut

        public Rope Add(RopeSpec spec, RopeEnd a, RopeEnd b, double length, double full, IReadOnlyList<Vec3d> points)
        {
            if (spec == null || !(length > 0)) return null;
            length = System.Math.Max(.5, length);
            V3[] p;
            if (points is { Count: > 1 }) p = Rope.Along(points.Select(Rope.Of).ToList(), length, spec.Straight);
            else
            {
                if (Knot(a) is not { } from) { if (Knot(b) is not { } only) return null; from = only; }
                p = Rope.Between(from, Knot(b) ?? from - new V3(0, .1, 0), length, spec.Straight);
            }
            if (p.Any(x => !x.Sound)) return null;
            // The ends are nowhere near each other. A stay is a single piece, however long it is.
            double most = System.Math.Max(RopeLine.Torn, length / (p.Length - 1) * 1.5);
            for (int i = 1; i < p.Length; i++) if ((p[i] - p[i - 1]).Length > most) return null;
            var r = new Rope(spec, length, full, p) { A = a ?? RopeEnd.Loose(), B = b ?? RopeEnd.Loose() };
            reg.Ropes[r.Id] = r;
            TouchCloth(r.A); TouchCloth(r.B);
            return r;
        }

        public void Remove(Guid id)
        {
            if (reg.Ropes.TryRemove(id, out var r))
            {
                gone.Add(id.ToString("N"));
                Rouse(r);
                TouchCloth(r.A); TouchCloth(r.B);
                if (r.A.Tie == RopeTie.Entity) ClearEntityTetherIfUnused(r.A.EntityId);
                if (r.B.Tie == RopeTie.Entity) ClearEntityTetherIfUnused(r.B.EntityId);
                foreach (var child in reg.Ropes.Values)
                {
                    if (child.A.Tie == RopeTie.Hook && child.A.HookRopeId == id) Tie(child.Id, false, RopeEnd.Loose());
                    if (child.B.Tie == RopeTie.Hook && child.B.HookRopeId == id) Tie(child.Id, true, RopeEnd.Loose());
                }
                if (r.SpanId is { } sid) SpanRopeRemoved?.Invoke(sid, id);
            }
        }

        public void Tie(Guid id, bool endB, RopeEnd to)
        {
            if (!reg.Ropes.TryGetValue(id, out var r)) return;
            Rouse(r);
            var prev = endB ? r.B : r.A;
            if (endB) (r.B, r.HandKnownB, r.OverPullB) = (to ?? RopeEnd.Loose(), false, 0); else (r.A, r.HandKnownA, r.OverPullA) = (to ?? RopeEnd.Loose(), false, 0);
            if (prev.Tie == RopeTie.Entity) ClearEntityTetherIfUnused(prev.EntityId);
            TouchCloth(prev); TouchCloth(r.A); TouchCloth(r.B);
            if (r.A.Tie is RopeTie.Loose or RopeTie.Hand || r.B.Tie is RopeTie.Loose or RopeTie.Hand) r.Limp();
            Stir(r);
        }

        public bool AddGuide(Guid id, RopeGuide guide)
        {
            if (guide?.At == null || guide.At.Tie is not (RopeTie.World or RopeTie.Body) || !reg.Ropes.TryGetValue(id, out var r) || r.SpanId != null) return false;
            if (r.Spec.Straight) r.Limp();
            // When reeving outward from a winch (end A in hand, end B fixed on drum), prepend so A -> G0 -> ... -> B matches walk order.
            bool prepend = r.A.Tie == RopeTie.Hand && r.B.Tie is RopeTie.World or RopeTie.Body;
            // Clicking the same capstan post again increments its wrap count (up to 4) instead of duplicating a zero-length span.
            if (r.GuideList.Count > 0)
            {
                var adj = prepend ? r.GuideList[0] : r.GuideList[^1];
                bool same = adj.At.Tie == guide.At.Tie && adj.At.BodyId == guide.At.BodyId && adj.At.Cell != null && guide.At.Cell != null && adj.At.Cell.Equals(guide.At.Cell) && (guide.Turns > 0 || adj.At.At.DistanceTo(guide.At.At) < .1);          // over one block it can bend twice, at one edge and at the other
                if (same)
                {
                    if (guide.Turns > 0 && adj.Turns < 4)
                    {
                        adj.Turns = System.Math.Min(4, adj.Turns + guide.Turns);
                        adj.Friction = guide.Friction;
                        Stir(r);
                        return true;
                    }
                    return false;
                }
            }
            if (r.GuideList.Count >= 8) return false;
            var added = new RopeGuide { At = CloneEnd(guide.At), Friction = guide.Friction, Turns = guide.Turns };
            if (prepend) r.GuideList.Insert(0, added);
            else r.GuideList.Add(added);
            if (r.Line.Pieces < r.GuideList.Count + 1) r.Line.Lay(Rope.Along(r.Line.P, r.GuideList.Count + 1));
            Stir(r);
            return true;
        }

        public bool RemoveGuide(Guid id, int index)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || index < 0 || index >= r.GuideList.Count) return false;
            r.GuideList.RemoveAt(index);
            Stir(r);
            return true;
        }

        public void ClearGuides(Guid id)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || r.GuideList.Count == 0) return;
            r.GuideList.Clear();
            Stir(r);
        }

        public bool SetTurns(Guid id, bool endB, int turns)
        {
            if (!reg.Ropes.TryGetValue(id, out var r)) return false;
            var e = endB ? r.B : r.A;
            if (e.Tie is not (RopeTie.World or RopeTie.Body)) return false;
            int clamped = System.Math.Clamp(turns, 0, 4);
            if (e.Turns == clamped) return false;
            e.Turns = clamped;
            Stir(r);
            return true;
        }

        public bool SetKnotFactor(Guid id, bool endB, double factor)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || !double.IsFinite(factor)) return false;
            var e = endB ? r.B : r.A;
            double clamped = System.Math.Clamp(factor, 0.2, 1.0);
            if (System.Math.Abs(e.KnotFactor - clamped) < 1e-6) return false;
            e.KnotFactor = clamped;
            r.Changed = true;
            return true;
        }

        static RopeEnd CloneEnd(RopeEnd e)
        {
            if (e == null) return RopeEnd.Loose();
            RopeEnd copy = e.Tie switch
            {
                RopeTie.World => RopeEnd.ToWorld(e.At, e.Cell),
                RopeTie.Body => RopeEnd.ToBody(e.BodyId, e.At, e.Cell),
                RopeTie.Hand => RopeEnd.InHand(e.EntityId),
                RopeTie.Cloth => RopeEnd.ToCloth(e.ClothId, e.Corner),
                RopeTie.Hook => RopeEnd.ToHook(e.HookRopeId, e.HookEndB),
                RopeTie.Entity => RopeEnd.ToEntity(e.EntityId, e.At, e.PullOutNewtons),
                _ => RopeEnd.Loose()
            };
            copy.Facing = e.Facing;
            copy.KnotFactor = e.KnotFactor;
            copy.Turns = e.Turns;
            return copy;
        }

        public void SetLength(Guid id, double length, double full)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || !(length > 0) || !(full > 0)) return;
            if (r.SpanId is { } sid && SpanSetLength != null) { SpanSetLength(sid, length); return; }
            if (System.Math.Abs(length - r.Length) > 1e-6) { r.Line.Resize(length, r.Coarse); r.Changed = true; }
            if (System.Math.Abs(full - r.Full) > 1e-6) { r.Full = System.Math.Max(full, r.Length); r.Changed = true; }
        }

        public void Throw(Guid id, Vec3d speed)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || speed == null || !SubGridBody.IsFinite(speed)) return;
            r.Line.Throw(Knot(r.A) ?? r.Line.P[0], r.Line.P[^1], Rope.Of(speed));
            Stir(r);
        }

        public void Turn(Guid id)
        {
            if (!reg.Ropes.TryGetValue(id, out var r)) return;
            var v = (V3[])r.Line.V.Clone(); var p = (V3[])r.Line.P.Clone(); System.Array.Reverse(p); System.Array.Reverse(v);
            r.Line.Lay(p); r.Line.V = v; (r.A, r.B) = (r.B, r.A); (r.HandKnownA, r.HandKnownB) = (false, false); (r.OverPullA, r.OverPullB) = (r.OverPullB, r.OverPullA);
            if (r.GuideList.Count > 1) r.GuideList.Reverse();
            if (!string.IsNullOrEmpty(r.Note))
            {
                var parts = r.Note.Split(';');
                bool swapped = false;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i] == "hookA") { parts[i] = "hookB"; swapped = true; }
                    else if (parts[i] == "hookB") { parts[i] = "hookA"; swapped = true; }
                    else if (parts[i] == "spliceA") { parts[i] = "spliceB"; swapped = true; }
                    else if (parts[i] == "spliceB") { parts[i] = "spliceA"; swapped = true; }
                }
                if (swapped) r.Note = string.Join(";", parts);
            }
            foreach (var child in reg.Ropes.Values)
            {
                if (child.A.Tie == RopeTie.Hook && child.A.HookRopeId == id) Tie(child.Id, false, RopeEnd.ToHook(id, !child.A.HookEndB));
                if (child.B.Tie == RopeTie.Hook && child.B.HookRopeId == id) Tie(child.Id, true, RopeEnd.ToHook(id, !child.B.HookEndB));
            }
            foreach (var (_, g, _) in grips.Values) if (g.RopeId == id.ToString("N")) g.Along = (float)(r.Length - g.Along);
            Stir(r);
        }

        /// <summary>Some blocks of a body have become one of their own: what is tied to them goes along.</summary>
        public void Along(Guid body, Guid to, HashSet<(int, int, int)> cells)
        {
            foreach (var r in reg.Ropes.Values)
            {
                foreach (bool b in new[] { false, true })
                    if ((b ? r.B : r.A) is { Tie: RopeTie.Body, Cell: { } c } e && e.BodyId == body && cells.Contains((c.X, c.Y, c.Z)))
                    {
                        var now = RopeEnd.ToBody(to, e.At, c); now.Facing = e.Facing; now.KnotFactor = e.KnotFactor; now.Turns = e.Turns; Tie(r.Id, b, now);
                    }
                bool movedGuide = false;
                for (int gi = 0; gi < r.GuideList.Count; gi++)
                {
                    var ge = r.GuideList[gi].At;
                    if (ge is { Tie: RopeTie.Body, Cell: { } gc } && ge.BodyId == body && cells.Contains((gc.X, gc.Y, gc.Z)))
                    {
                        var now = RopeEnd.ToBody(to, ge.At, gc); now.Facing = ge.Facing; now.KnotFactor = ge.KnotFactor; now.Turns = ge.Turns;
                        r.GuideList[gi].At = now; movedGuide = true;
                    }
                }
                if (movedGuide) Stir(r);
            }
        }

        public void Ashore(Guid body, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block)
        {
            foreach (var r in reg.Ropes.Values)
            {
                if (r.A.Tie == RopeTie.Body && r.A.BodyId == body)
                {
                    var endA = RopeEnd.ToWorld(knot(r.A.At), r.A.Cell == null ? null : block(r.A.Cell));
                    endA.Facing = r.A.Facing; endA.KnotFactor = r.A.KnotFactor; endA.Turns = r.A.Turns;
                    Tie(r.Id, false, endA);
                }
                if (r.B.Tie == RopeTie.Body && r.B.BodyId == body)
                {
                    var endB = RopeEnd.ToWorld(knot(r.B.At), r.B.Cell == null ? null : block(r.B.Cell));
                    endB.Facing = r.B.Facing; endB.KnotFactor = r.B.KnotFactor; endB.Turns = r.B.Turns;
                    Tie(r.Id, true, endB);
                }
                bool movedGuide = false;
                for (int gi = 0; gi < r.GuideList.Count; gi++)
                {
                    var ge = r.GuideList[gi].At;
                    if (ge.Tie == RopeTie.Body && ge.BodyId == body)
                    {
                        var ng = RopeEnd.ToWorld(knot(ge.At), ge.Cell == null ? null : block(ge.Cell));
                        ng.Facing = ge.Facing; ng.KnotFactor = ge.KnotFactor; ng.Turns = ge.Turns;
                        r.GuideList[gi].At = ng; movedGuide = true;
                    }
                }
                if (movedGuide) Stir(r);
            }
        }

        void Stir(Rope r) { r.Changed = true; r.LookIn = 0; r.Line.Asleep = false; r.Line.Rest = 0; Rouse(r); }
        /// <summary>What hangs on an axle sleeps together with its ropes, so it wakes with them too.</summary>
        void Rouse(Rope r)
        {
            if (Axled(r.A) is { IsSleeping: true } ba) ba.Wake();
            if (Axled(r.B) is { IsSleeping: true } bb) bb.Wake();
            for (int gi = 0; gi < r.GuideList.Count; gi++) if (Axled(r.GuideList[gi].At) is { IsSleeping: true } bg) bg.Wake();
        }
        SubGridBody Axled(RopeEnd e) => e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b) && b.Axle != null ? b : null;
        /// <summary>Every rope on this body has come to rest.</summary>
        public bool Quiet(SubGridBody b)
        {
            foreach (var r in reg.Ropes.Values)
            {
                if (r.Line.Asleep) continue;
                if (r.A.Tie == RopeTie.Body && r.A.BodyId == b.Id || r.B.Tie == RopeTie.Body && r.B.BodyId == b.Id) return false;
                for (int gi = 0; gi < r.GuideList.Count; gi++) if (r.GuideList[gi].At.Tie == RopeTie.Body && r.GuideList[gi].At.BodyId == b.Id) return false;
            }
            return true;
        }

        /// <summary>Where the knot is right now, or nothing for a loose end.</summary>
        public V3? Knot(RopeEnd e) => e?.Tie switch
        {
            RopeTie.World => Rope.Of(e.At),
            RopeTie.Body when reg.Bodies.TryGetValue(e.BodyId, out var b) => Rope.Of(b.LocalToWorld(e.At)),
            RopeTie.Hand when sapi.World.GetEntityById(e.EntityId) is { } who => Hand(who),
            RopeTie.Cloth when reg.Cloths.TryGetValue(e.ClothId, out var c) => c.Net.P[Cloth.Corner(c.Net, System.Math.Clamp(e.Corner, 0, 3))],
            RopeTie.Hook when reg.Ropes.TryGetValue(e.HookRopeId, out var pr) => e.HookEndB ? pr.Line.P[^1] : pr.Line.P[0],
            RopeTie.Entity when sapi.World.GetEntityById(e.EntityId) is { Alive: true } te => EntityPoint(te, e.At),
            _ => null
        };

        /// <summary>World point of a yaw-rotated local offset on a living entity (shared by server RopeYard and client RopeView).</summary>
        public static V3 EntityPoint(Entity e, Vec3d localOffset)
        {
            var p = Berths.Real(e);
            if (localOffset == null) return new V3(p.X, p.Y + 0.8, p.Z);
            double s = System.Math.Sin(p.Yaw), c = System.Math.Cos(p.Yaw);
            return new V3(p.X + s * localOffset.Z - c * localOffset.X, p.Y + localOffset.Y, p.Z + c * localOffset.Z + s * localOffset.X);
        }

        /// <summary>Zero-DLL entity mass lookup: atlasMassKg -> aetherMassKg -> Properties.Weight -> bounding-box density estimate.</summary>
        public static double EntityMass(Entity e)
        {
            if (e == null) return 80.0;
            var wa = e.WatchedAttributes;
            double m = wa?.GetAttribute("atlasMassKg") is Vintagestory.API.Datastructures.DoubleAttribute dm ? dm.value : 0;
            if (!double.IsFinite(m) || m <= 0) m = wa?.GetAttribute("aetherMassKg") is Vintagestory.API.Datastructures.DoubleAttribute am ? am.value : 0;
            if (!double.IsFinite(m) || m <= 0) m = e.Properties?.Weight ?? 0;
            if (!double.IsFinite(m) || m <= 0)
            {
                var cb = e.CollisionBox;
                double vol = cb == null ? 0.5 : System.Math.Max(0.05, cb.XSize * cb.YSize * cb.ZSize);
                m = vol * 280.0;
            }
            return System.Math.Clamp(m, 5.0, 200000.0);
        }

        /// <summary>True when one end is tied to a living cloth and the other is tied to a living load, post, or hand; ClothYard owns the coupled solve.</summary>
        internal bool IsClothTether(Rope r)
        {
            if (r == null) return false;
            bool aCloth = r.A.Tie == RopeTie.Cloth && reg.Cloths.ContainsKey(r.A.ClothId);
            bool bCloth = r.B.Tie == RopeTie.Cloth && reg.Cloths.ContainsKey(r.B.ClothId);
            if (aCloth == bCloth) return false;
            var other = aCloth ? r.B : r.A;
            return other.Tie is RopeTie.World or RopeTie.Body or RopeTie.Hand && There(other);
        }

        internal void CheckBreak(Rope r, double dt) => Break(r, dt);
        internal void WorldSolids(V3 lo, V3 hi, List<RopeWall> into) => Solids(lo, hi, into);
        internal event Action<Guid> ClothTouched;
        void TouchCloth(RopeEnd e) { if (e?.Tie == RopeTie.Cloth) ClothTouched?.Invoke(e.ClothId); }

        public static V3 Hand(Entity e)
        {
            var p = Berths.Real(e); double s = System.Math.Sin(p.Yaw), c = System.Math.Cos(p.Yaw);
            return new V3(p.X + s * .4 - c * .28, p.Y + (e.LocalEyePos?.Y ?? 1.6) * .68, p.Z + c * .4 + s * .28);
        }

        /// <summary>Blocks turned into a ship: what was tied to them now sails.</summary>
        public void Aboard(SubGridBody body, IEnumerable<BlockPos> blocks, System.Func<Vec3d, Vec3d> toLocal, System.Func<BlockPos, BlockPos> toCell)
        {
            if (reg.Ropes.IsEmpty) return;
            var set = new HashSet<BlockPos>(blocks);
            foreach (var r in reg.Ropes.Values)
            {
                if (r.A.Tie == RopeTie.World && r.A.Cell != null && set.Contains(r.A.Cell))
                {
                    var endA = RopeEnd.ToBody(body.Id, toLocal(r.A.At), toCell(r.A.Cell));
                    endA.Facing = r.A.Facing; endA.KnotFactor = r.A.KnotFactor; endA.Turns = r.A.Turns;
                    Tie(r.Id, false, endA);
                }
                if (r.B.Tie == RopeTie.World && r.B.Cell != null && set.Contains(r.B.Cell))
                {
                    var endB = RopeEnd.ToBody(body.Id, toLocal(r.B.At), toCell(r.B.Cell));
                    endB.Facing = r.B.Facing; endB.KnotFactor = r.B.KnotFactor; endB.Turns = r.B.Turns;
                    Tie(r.Id, true, endB);
                }
                bool movedGuide = false;
                for (int gi = 0; gi < r.GuideList.Count; gi++)
                {
                    var ge = r.GuideList[gi].At;
                    if (ge.Tie == RopeTie.World && ge.Cell != null && set.Contains(ge.Cell))
                    {
                        var ng = RopeEnd.ToBody(body.Id, toLocal(ge.At), toCell(ge.Cell));
                        ng.Facing = ge.Facing; ng.KnotFactor = ge.KnotFactor; ng.Turns = ge.Turns;
                        r.GuideList[gi].At = ng; movedGuide = true;
                    }
                }
                if (movedGuide) Stir(r);
            }
        }

        /// <summary>Blocks have become a body here, or a body has become blocks. Every rope that lies on them has to know at once.</summary>
        public void Changed(SubGridBody b)
        {
            double reach = b.BoundingRadius + 2; var middle = Rope.Of(b.Position);
            foreach (var r in reg.Ropes.Values) foreach (var p in r.Line.P) if ((p - middle).Length < reach) { r.Line.Forget(); break; }
        }

        // ------------------------------------------------------------ people on ropes

        public void Grip(long entity, AtlasGripPacket m)
        {
            if (m == null || !Guid.TryParse(m.RopeId ?? "", out var id) || !reg.Ropes.TryGetValue(id, out var r)) { LetGo(entity); return; }
            // Their own game hears of a cut a moment later. Until then it goes on speaking of the piece above.
            for (int k = 0; k < 4 && passed.TryGetValue((entity, id), out var p) && sapi.World.ElapsedMilliseconds - p.Ms < 1500 && reg.Ropes.TryGetValue(p.To, out var below); k++)
                (id, r, m.RopeId, m.Along) = (p.To, below, p.To.ToString("N"), (float)(m.Along - p.Cut));
            if (!float.IsFinite(m.Along + m.X + m.Z + m.SwayX + m.SwayZ) || sapi.World.GetEntityById(entity) is not { } e) return;
            m.Along = System.Math.Clamp(m.Along, 0, (float)r.Length);
            (m.X, m.Z) = (System.Math.Clamp(m.X, -.8f, .8f), System.Math.Clamp(m.Z, -.8f, .8f)); (m.SwayX, m.SwayZ) = (System.Math.Clamp(m.SwayX, -1, 1), System.Math.Clamp(m.SwayZ, -1, 1));
            // Taking hold needs the rope within reach. Climbing on needs only that it is the same rope.
            if ((!grips.TryGetValue(entity, out var was) || was.Rope != id) && (Rope.Of(r.Line.PointAt(m.Along)) - e.Pos.XYZ).Length() > 9) return;
            if (was.Rope != id) LetGo(entity);
            grips[entity] = (id, m, sapi.World.ElapsedMilliseconds);
            RopeHands.Server[entity] = id;
            if (r.Line.Asleep) Stir(r);
        }

        public void LetGo(long entity)
        {
            RopeHands.Server.TryRemove(entity, out _);
            if (passed.Count > 0) foreach (var k in passed.Keys.Where(k => k.Entity == entity).ToArray()) passed.Remove(k);
            if (grips.Remove(entity, out var was) && reg.Ropes.TryGetValue(was.Rope, out var r)) { r.Climbers.Remove(entity); r.Line.Asleep = false; }
        }

        /// <summary>Climbers hang where their rope is, whatever the line to their game is doing.</summary>
        public void CarryClimbers()
        {
            foreach (var r in reg.Ropes.Values) if (r.Climbers.Count > 0) r.Climbers.Clear();
            foreach (var (eid, g) in grips.ToArray())
            {
                if (!reg.Ropes.TryGetValue(g.Rope, out var r) || sapi.World.GetEntityById(eid) is not { Alive: true } e || sapi.World.ElapsedMilliseconds - g.Ms > 15000) { LetGo(eid); continue; }
                var p = r.Line.PointAt(g.Grip.Along);
                e.Pos.SetPos(p.X + g.Grip.X, p.Y - 1.1, p.Z + g.Grip.Z); e.Pos.Motion.Set(0, 0, 0);
                if (e is EntityAgent) e.PositionBeforeFalling.Set(e.Pos.X, e.Pos.Y, e.Pos.Z);
                r.Climbers[eid] = new AtlasClimberDto { EntityId = eid, Along = g.Grip.Along, X = g.Grip.X, Z = g.Grip.Z };
            }
        }

        // ------------------------------------------------------------ one physics step

        readonly Dictionary<Guid, (RopeWeight W, SubGridBody B)> weights = new();
        readonly Dictionary<long, (RopeWeight W, Entity E, V3 StartVel, double MassKg, bool HasPull)> entityWeights = new();
        readonly Dictionary<long, (Entity E, V3 DvSum, double MassKg)> tickEntityTethers = new();
        readonly Dictionary<long, (Entity E, Vintagestory.API.Datastructures.DoubleAttribute Fx, Vintagestory.API.Datastructures.DoubleAttribute Fy, Vintagestory.API.Datastructures.DoubleAttribute Fz, Vintagestory.API.Datastructures.DoubleAttribute N)> entityAttrCache = new();
        double tickEntityDt;
        readonly List<RopeWeight> entityWeightPool = new();
        readonly List<RopeHold> entityHoldPool = new();
        readonly List<List<RopeGuideHold>> guideListPool = new();
        readonly List<RopeGuideHold> guideHoldPool = new();
        HashSet<long> prevTetheredEntities = new(), curTetheredEntities = new();
        readonly List<Rope> workBuf = new();
        readonly Dictionary<Guid, RopeHull> hullsBuf = new();
        readonly Dictionary<RopeWeight, RopeWeight> rootBuf = new();
        readonly Dictionary<object, int> groupIdx = new();
        readonly List<(List<RopeLine> Lines, HashSet<RopeWeight> SeenW, List<RopeWeight> Weights)> groupPool = new();
        readonly Dictionary<(Guid Parent, bool EndB), List<Rope>> hookKidsBuf = new();
        readonly List<List<Rope>> hookListPool = new();
        readonly List<(RopeWeight W, RopeHold Hold)> hookWeightPool = new();
        readonly Dictionary<(Guid Parent, bool EndB), (Rope Parent, RopeWeight W, RopeHold Hold, V3 Start)> hookNodesBuf = new();
        readonly HashSet<Guid> workSetBuf = new();

        static Vintagestory.API.Datastructures.DoubleAttribute EnsureDoubleAttr(Vintagestory.API.Datastructures.SyncedTreeAttribute wa, string key)
        {
            if (wa.GetAttribute(key) is Vintagestory.API.Datastructures.DoubleAttribute da) return da;
            wa.SetDouble(key, 0);
            return wa.GetAttribute(key) as Vintagestory.API.Datastructures.DoubleAttribute;
        }

        void WriteTetherForce(long eid, Entity e, double fx, double fy, double fz, double mag)
        {
            var wa = e?.WatchedAttributes;
            if (wa == null) return;
            if (!entityAttrCache.TryGetValue(eid, out var c) || !ReferenceEquals(c.E, e))
            {
                if (mag <= 1.0 && wa.GetAttribute("atlasTetherN") is not Vintagestory.API.Datastructures.DoubleAttribute { value: not 0 }) return;
                c = (e, EnsureDoubleAttr(wa, "atlasTetherFx"), EnsureDoubleAttr(wa, "atlasTetherFy"), EnsureDoubleAttr(wa, "atlasTetherFz"), EnsureDoubleAttr(wa, "atlasTetherN"));
                if (c.Fx == null || c.Fy == null || c.Fz == null || c.N == null) return;
                entityAttrCache[eid] = c;
            }
            double prev = c.N.value;
            if (mag <= 1.0 && prev == 0) return;
            if (mag <= 1.0) { fx = fy = fz = mag = 0; }
            c.Fx.value = fx;
            c.Fy.value = fy;
            c.Fz.value = fz;
            c.N.value = mag;
            if ((prev == 0 && mag >= 10.0) || (prev >= 10.0 && mag == 0)) wa.MarkPathDirty("atlasTetherN");
        }

        void ClearEntityTetherIfUnused(long entityId)
        {
            if (entityId == 0) return;
            foreach (var kv in reg.Ropes)
            {
                var other = kv.Value;
                if ((other.A.Tie == RopeTie.Entity && other.A.EntityId == entityId) || (other.B.Tie == RopeTie.Entity && other.B.EntityId == entityId))
                    return;
            }
            tickEntityTethers.Remove(entityId);
            if (sapi.World.GetEntityById(entityId) is { } ent)
            {
                WriteTetherForce(entityId, ent, 0, 0, 0, 0);
                if (ent.Attributes != null)
                {
                    ent.Attributes.SetBool("atlasSimValid", false);
                    ent.Attributes.SetDouble("atlasPullFx", 0);
                    ent.Attributes.SetDouble("atlasPullFz", 0);
                }
            }
            entityAttrCache.Remove(entityId);
        }

        /// <summary>Publishes tick-averaged tether forces (Newtons) once per server tick after all physics substeps so custom flight/swim solvers never see substep-2 zeroing flicker.</summary>
        public void FlushEntityTethers()
        {
            if (tickEntityTethers.Count == 0 && prevTetheredEntities.Count == 0) { tickEntityDt = 0; return; }
            curTetheredEntities.Clear();
            double totalDt = tickEntityDt;
            tickEntityDt = 0;
            foreach (var (eid, acc) in tickEntityTethers)
            {
                curTetheredEntities.Add(eid);
                V3 forceN = totalDt > 1e-6 ? acc.DvSum * (acc.MassKg / totalDt) : default;
                WriteTetherForce(eid, acc.E, forceN.X, forceN.Y, forceN.Z, forceN.Length);
            }
            tickEntityTethers.Clear();
            if (prevTetheredEntities.Count > 0)
            {
                foreach (long eid in prevTetheredEntities)
                {
                    if (curTetheredEntities.Contains(eid)) continue;
                    if (sapi.World.GetEntityById(eid) is { } ent)
                        WriteTetherForce(eid, ent, 0, 0, 0, 0);
                    entityAttrCache.Remove(eid);
                }
            }
            (prevTetheredEntities, curTetheredEntities) = (curTetheredEntities, prevTetheredEntities);
            curTetheredEntities.Clear();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Step(double dt, IReadOnlySet<Guid> deferred = null)
        {
            if (!reg.Bodies.IsEmpty) foreach (var kv in reg.Bodies) kv.Value.Slung = false;
            tickEntityDt += dt;
            if (reg.Ropes.IsEmpty) return;
            weights.Clear();
            entityWeights.Clear();
            workBuf.Clear();
            workSetBuf.Clear();
            hookKidsBuf.Clear();
            hookNodesBuf.Clear();
            int usedHookLists = 0, usedHookWeights = 0, usedEntityWeights = 0, usedEntityHolds = 0, usedGuideLists = 0, usedGuideHolds = 0;

            // Collect active hook junctions (child sling ropes clipped to a free end of a parent hoist rope) and mark slung bodies.
            foreach (var kv in reg.Ropes)
            {
                var r = kv.Value;
                if (r.SpanId != null) continue;
                if (r.Lashed) continue;          // it holds something down on its body, it does not hold the body up
                if (r.A.Tie == RopeTie.Body && r.B.Tie != RopeTie.Loose && reg.Bodies.TryGetValue(r.A.BodyId, out var bA) &&
                    (r.Line.P[1].Y > r.Line.P[0].Y + 0.01 || r.Line.P[^1].Y > r.Line.P[0].Y + 0.15) &&
                    (r.Line.Tension > 1.0 || r.B.Tie == RopeTie.Hook)) bA.Slung = true;
                if (r.B.Tie == RopeTie.Body && r.A.Tie != RopeTie.Loose && reg.Bodies.TryGetValue(r.B.BodyId, out var bB) &&
                    (r.Line.P[^2].Y > r.Line.P[^1].Y + 0.01 || r.Line.P[0].Y > r.Line.P[^1].Y + 0.15) &&
                    (r.Line.Tension > 1.0 || r.A.Tie == RopeTie.Hook)) bB.Slung = true;
                if (r.GuideList.Count > 0 && r.Line.Tension > 1.0)
                {
                    for (int gi = 0; gi < r.GuideList.Count; gi++)
                    {
                        var ge = r.GuideList[gi].At;
                        if (ge.Tie == RopeTie.Body && reg.Bodies.TryGetValue(ge.BodyId, out var bG)) bG.Slung = true;
                    }
                }
                if (r.A.Tie == RopeTie.Hook && r.A.HookRopeId != r.Id && reg.Ropes.TryGetValue(r.A.HookRopeId, out var pA) && (r.A.HookEndB ? pA.B.Tie : pA.A.Tie) == RopeTie.Loose)
                {
                    var key = (r.A.HookRopeId, r.A.HookEndB);
                    if (!hookKidsBuf.TryGetValue(key, out var list))
                    {
                        if (usedHookLists == hookListPool.Count) hookListPool.Add(new List<Rope>(4));
                        list = hookListPool[usedHookLists++]; list.Clear();
                        hookKidsBuf[key] = list;
                    }
                    list.Add(r);
                }
                if (r.B.Tie == RopeTie.Hook && r.B.HookRopeId != r.Id && reg.Ropes.TryGetValue(r.B.HookRopeId, out var pB) && (r.B.HookEndB ? pB.B.Tie : pB.A.Tie) == RopeTie.Loose)
                {
                    var key = (r.B.HookRopeId, r.B.HookEndB);
                    if (!hookKidsBuf.TryGetValue(key, out var list))
                    {
                        if (usedHookLists == hookListPool.Count) hookListPool.Add(new List<Rope>(4));
                        list = hookListPool[usedHookLists++]; list.Clear();
                        hookKidsBuf[key] = list;
                    }
                    if (!list.Contains(r)) list.Add(r);
                }
            }

            foreach (var kv in reg.Ropes)
            {
                var r = kv.Value;
                if (r.SpanId != null) continue;          // driven directly by SpanYard in lockstep
                if (deferred != null && ((r.A.Tie == RopeTie.Body && deferred.Contains(r.A.BodyId)) || (r.B.Tie == RopeTie.Body && deferred.Contains(r.B.BodyId))))
                    continue;
                Check(r, dt);
                Hands(r, dt);
                if (r.Lashed = Lashing(r)) continue;
                // Hold entity-tethered ropes still while a tethered entity's chunk is still loading on server restart.
                if ((r.A.Tie == RopeTie.Entity && sapi.World.GetEntityById(r.A.EntityId) == null) ||
                    (r.B.Tie == RopeTie.Entity && sapi.World.GetEntityById(r.B.EntityId) == null)) continue;
                if (IsClothTether(r)) continue;
                foreach (var g in grips.Values)
                    if (g.Rope == r.Id)
                    {
                        const double kg = 80;
                        r.Line.Hang(g.Grip.Along, kg);
                        Sway(r.Line, g.Grip, dt);
                    }
                if (!r.Line.Asleep && Unseen(r, dt)) continue;
                if (r.Line.Asleep && r.Coarse) Unseen(r, dt);
                if (r.Line.Asleep && !Tugged(r))
                {
                    // Now and then it looks whether what it lies on is still there.
                    if ((r.WakeIn -= dt) > 0 || Axled(r.A) != null || Axled(r.B) != null) continue;
                    (r.WakeIn, r.Line.Rest) = (5 + sapi.World.Rand.NextDouble() * 2, .55);
                }
                r.Line.A = Hold(r.A, r.HandA, r.HandKnownA); r.Line.B = Hold(r.B, r.HandB, r.HandKnownB);
                r.Line.Guides = null;
                r.Line.Asleep = r.Measured = false;
                if (!r.Spec.Straight && r.Line.Drum is { } drum) drum.Most = r.Full;
                workBuf.Add(r);
                workSetBuf.Add(r.Id);
            }

            // If any rope in a hook cluster is awake, wake the parent hoist rope and all sibling sling legs together.
            if (hookKidsBuf.Count > 0)
            {
                foreach (var (key, kids) in hookKidsBuf)
                {
                    if (!reg.Ropes.TryGetValue(key.Parent, out var parent)) continue;
                    bool anyAwake = workSetBuf.Contains(parent.Id);
                    for (int k = 0; k < kids.Count && !anyAwake; k++) anyAwake = workSetBuf.Contains(kids[k].Id);
                    if (!anyAwake) continue;

                    void Include(Rope x)
                    {
                        if (!workSetBuf.Add(x.Id)) return;
                        x.Line.A = Hold(x.A, x.HandA, x.HandKnownA);
                        x.Line.B = Hold(x.B, x.HandB, x.HandKnownB);
                        x.Line.Guides = null;
                        x.Line.Asleep = x.Measured = false;
                        if (!x.Spec.Straight && x.Line.Drum is { } dm) dm.Most = x.Full;
                        workBuf.Add(x);
                    }
                    Include(parent);
                    for (int k = 0; k < kids.Count; k++) Include(kids[k]);

                    int pIdx = key.EndB ? parent.Line.P.Length - 1 : 0;
                    V3 hPos = parent.Line.P[pIdx];
                    V3 hVel = parent.Line.V[pIdx];
                    double peakT = parent.Line.Tension;
                    for (int k = 0; k < kids.Count; k++) peakT = System.Math.Max(peakT, kids[k].Line.Tension);
                    // Forged iron lifting hook (25 kg static weight), stabilized dynamically against heavy steel-chain tension.
                    const double realHookKg = 25.0;
                    double mEff = System.Math.Max(realHookKg, 0.015 * peakT / Air.Gravity);
                    if (usedHookWeights == hookWeightPool.Count)
                    {
                        var nw = new RopeWeight { IsJunction = true, Moves = true };
                        hookWeightPool.Add((nw, new RopeHold { On = nw }));
                    }
                    var (hw, hHold) = hookWeightPool[usedHookWeights++];
                    hw.Give = 1.0 / mEff;
                    hw.Moves = true;
                    hw.IsJunction = true;
                    hw.Origin = hPos;
                    hw.V = hVel;
                    hw.W = default;
                    hw.Went = default;
                    hw.Turned = default;
                    hw.PushV = new V3(0, -Air.Gravity * (realHookKg / mEff) * dt, 0);
                    hw.PushW = default;
                    hHold.On = hw;
                    hHold.From = hPos;
                    hHold.Arm = default;
                    hHold.Speed = default;
                    if (key.EndB) parent.Line.B = hHold; else parent.Line.A = hHold;
                    for (int k = 0; k < kids.Count; k++)
                    {
                        var kid = kids[k];
                        if (kid.A.Tie == RopeTie.Hook && kid.A.HookRopeId == key.Parent && kid.A.HookEndB == key.EndB) kid.Line.A = hHold;
                        if (kid.B.Tie == RopeTie.Hook && kid.B.HookRopeId == key.Parent && kid.B.HookEndB == key.EndB) kid.Line.B = hHold;
                    }
                    hookNodesBuf[key] = (parent, hw, hHold, hPos);
                }
            }

            if (workBuf.Count == 0) return;
            hullsBuf.Clear();
            for (int wi = 0; wi < workBuf.Count; wi++)
            {
                var r = workBuf[wi];
                // Bind intermediate pulley/capstan guides AFTER hook junctions assign hHold so hooked crane hoists run through pulleys with zero pooled-list aliasing.
                if (r.GuideList.Count > 0 && r.Line.A != null && r.Line.B != null)
                {
                    if (usedGuideLists == guideListPool.Count) guideListPool.Add(new List<RopeGuideHold>(4));
                    var glist = guideListPool[usedGuideLists++]; glist.Clear();
                    for (int gi = 0; gi < r.GuideList.Count; gi++)
                    {
                        var gSpec = r.GuideList[gi];
                        var gh = Hold(gSpec.At, default, false);
                        if (gh == null) continue;
                        if (usedGuideHolds == guideHoldPool.Count) guideHoldPool.Add(new RopeGuideHold());
                        var gHold = guideHoldPool[usedGuideHolds++];
                        gHold.Hold = gh;
                        gHold.Friction = gSpec.Friction;
                        gHold.Turns = gSpec.Turns;
                        glist.Add(gHold);
                    }
                    r.Line.Guides = glist.Count > 0 ? glist : null;
                }
                else r.Line.Guides = null;
                r.Line.Hulls = r.Spec.Straight ? System.Array.Empty<RopeHull>() : Near(r.Line, hullsBuf, dt);
                if (!r.Spec.Straight)
                {
                    bool allowCoarse = r.Coarse && CanCoarsen(r);
                    int wantPcs = System.Math.Max(r.GuideList.Count + 1, RopeLine.PiecesFor(r.Length, false, allowCoarse));
                    if (wantPcs != r.Line.Pieces)
                    {
                        if (r.GuideList.Count > 0) r.Line.Lay(Rope.Along(r.Line.P, wantPcs));
                        else r.Line.Resize(r.Length, allowCoarse);
                    }
                }
            }
            // Ropes that share a ship, lifting hook, or pulley guide are worked out together, all others by themselves.
            rootBuf.Clear();
            RopeWeight Top(RopeWeight w) { while (rootBuf.TryGetValue(w, out var up) && up != w) w = up; return w; }
            void Together(RopeWeight a, RopeWeight b) { if (a != null && b != null && Top(a) != Top(b)) rootBuf[Top(a)] = Top(b); }
            RopeWeight One(RopeLine l)
            {
                if (l.A?.On != null) return l.A.On;
                if (l.B?.On != null) return l.B.On;
                if (l.Guides != null) for (int gi = 0; gi < l.Guides.Count; gi++) if (l.Guides[gi].Hold?.On != null) return l.Guides[gi].Hold.On;
                return l.Hulls.Count > 0 ? l.Hulls[0].On : null;
            }
            for (int wi = 0; wi < workBuf.Count; wi++)
            {
                var l = workBuf[wi].Line;
                var firstW = One(l);
                Together(l.A?.On, l.B?.On);
                if (l.Guides != null) for (int gi = 0; gi < l.Guides.Count; gi++) Together(firstW, l.Guides[gi].Hold?.On);
                for (int hi = 0; hi < l.Hulls.Count; hi++) Together(firstW, l.Hulls[hi].On);
            }
            groupIdx.Clear();
            int usedGroups = 0;
            for (int wi = 0; wi < workBuf.Count; wi++)
            {
                var l = workBuf[wi].Line;
                object key = One(l) is { } w0 ? (object)Top(w0) : l;
                if (!groupIdx.TryGetValue(key, out int gi))
                {
                    gi = usedGroups++;
                    if (gi == groupPool.Count) groupPool.Add((new List<RopeLine>(4), new HashSet<RopeWeight>(), new List<RopeWeight>(4)));
                    else { groupPool[gi].Lines.Clear(); groupPool[gi].SeenW.Clear(); groupPool[gi].Weights.Clear(); }
                    groupIdx[key] = gi;
                }
                var g = groupPool[gi];
                g.Lines.Add(l);
                if (l.A?.On is { } wa && g.SeenW.Add(wa)) g.Weights.Add(wa);
                if (l.B?.On is { } wb && g.SeenW.Add(wb)) g.Weights.Add(wb);
                if (l.Guides != null) for (int k = 0; k < l.Guides.Count; k++) if (l.Guides[k].Hold?.On is { } wg && g.SeenW.Add(wg)) g.Weights.Add(wg);
                for (int hi = 0; hi < l.Hulls.Count; hi++) if (l.Hulls[hi].On is { } wh && g.SeenW.Add(wh)) g.Weights.Add(wh);
            }
            for (int gi = 0; gi < usedGroups; gi++)
            {
                var g = groupPool[gi];
                RopeLine.Step(g.Lines, g.Weights, dt, windFn, solidsFn, waterFn);
            }
            foreach (var (key, node) in hookNodesBuf)
            {
                if (!node.W.V.Sound || !node.W.Went.Sound) continue;
                V3 nowPos = node.Start + node.W.Went;
                int pIdx = key.EndB ? node.Parent.Line.P.Length - 1 : 0;
                node.Parent.Line.P[pIdx] = nowPos;
                node.Parent.Line.V[pIdx] = node.W.V;
                if (hookKidsBuf.TryGetValue(key, out var kids))
                {
                    for (int k = 0; k < kids.Count; k++)
                    {
                        var kid = kids[k];
                        if (kid.A.Tie == RopeTie.Hook && kid.A.HookRopeId == key.Parent && kid.A.HookEndB == key.EndB) { kid.Line.P[0] = nowPos; kid.Line.V[0] = node.W.V; }
                        if (kid.B.Tie == RopeTie.Hook && kid.B.HookRopeId == key.Parent && kid.B.HookEndB == key.EndB) { kid.Line.P[^1] = nowPos; kid.Line.V[^1] = node.W.V; }
                    }
                }
            }
            foreach (var (w, b) in weights.Values)
            {
                if (!w.Moves || (deferred != null && deferred.Contains(b.Id))) continue;
                if (b.Axle != null) w.V = w.W.Cross(Rope.Of(b.Position - b.Hub));
                V3 v = w.V - Rope.Of(b.LinearVelocity), s = w.W - Rope.Of(b.AngularVelocity);
                if (b.IsSleeping) { if (v.Length + s.Length < .004) continue; b.Wake(); }
                if (!w.V.Sound || !w.W.Sound || w.V.Length > 100) Wild(w, b);
                if (!w.V.Sound || !w.W.Sound) continue;
                b.LinearVelocity = Rope.Of(w.V); b.AngularVelocity = Rope.Of(w.W);
                b.AccumulatedForce.Set(0, 0, 0); b.AccumulatedTorque.Set(0, 0, 0);
            }
            foreach (var (eid, ew) in entityWeights)
            {
                if (!ew.W.V.Sound) continue;
                V3 dv = ew.W.V - ew.StartVel;
                if (!dv.Sound) continue;
                double dvLen = dv.Length;
                // Anti-Clang delta-v clamp (<= 25 b/s per step) so extreme ship-to-mob mass ratios never launch or NaN entities.
                if (dvLen > 25.0) dv *= 25.0 / dvLen;
                if (dvLen > 1e-4)
                {
                    ew.E.ServerPos.Motion.Add(dv.X / 60.0, dv.Y / 60.0, dv.Z / 60.0);
                    ew.E.Pos.Motion.Set(ew.E.ServerPos.Motion);
                }
                if (ew.HasPull && ew.E.Attributes != null)
                {
                    ew.E.Attributes.SetDouble("atlasSimVx", ew.W.V.X);
                    ew.E.Attributes.SetDouble("atlasSimVz", ew.W.V.Z);
                    ew.E.Attributes.SetBool("atlasSimValid", true);
                }
                // Pure rope reaction excludes any self-applied draft hoof impulse so atlasTetherN reports real trace pull.
                V3 dvRope = dv - ew.W.PushV;
                if (tickEntityTethers.TryGetValue(eid, out var acc))
                    tickEntityTethers[eid] = (ew.E, acc.DvSum + dvRope, ew.MassKg);
                else
                    tickEntityTethers[eid] = (ew.E, dvRope, ew.MassKg);
            }
            for (int wi = 0; wi < workBuf.Count; wi++) Break(workBuf[wi], dt);

            RopeHold Hold(RopeEnd e, V3 hand, bool known)
            {
                if (e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b))
                {
                    var w = Weight(b, dt); var p = Rope.Of(b.LocalToWorld(e.At));
                    return new RopeHold { On = w, From = p, Arm = p - Rope.Of(b.Hub) };
                }
                if (e.Tie == RopeTie.Entity && sapi.World.GetEntityById(e.EntityId) is { Alive: true } te)
                {
                    var w = EntityWeight(te, dt, ref usedEntityWeights);
                    var p = EntityPoint(te, e.At);
                    if (usedEntityHolds == entityHoldPool.Count) entityHoldPool.Add(new RopeHold());
                    var h = entityHoldPool[usedEntityHolds++];
                    h.On = w; h.From = p; h.Arm = default; h.Speed = default;
                    return h;
                }
                if (e.Tie == RopeTie.Hook) return null; // bound via shared hookHold above
                if (Knot(e) is not { } at) return null;
                return new RopeHold { From = at, Speed = e.Tie == RopeTie.Hand && known ? hand : new V3() };
            }
        }

        RopeWeight EntityWeight(Entity te, double dt, ref int used)
        {
            if (entityWeights.TryGetValue(te.EntityId, out var known)) return known.W;
            if (used == entityWeightPool.Count) entityWeightPool.Add(new RopeWeight { Moves = true });
            var w = entityWeightPool[used++];
            double mass = EntityMass(te);
            V3 vel = Rope.Of(te.ServerPos.Motion) * 60.0;
            if (!vel.Sound || vel.Length > 80.0) vel = default;
            bool hasPull = false;
            V3 pushV = default;
            if (te.Attributes != null)
            {
                double pfx = te.Attributes.GetDouble("atlasPullFx", 0);
                double pfz = te.Attributes.GetDouble("atlasPullFz", 0);
                if (pfx != 0 || pfz != 0)
                {
                    hasPull = true;
                    te.Attributes.SetDouble("atlasPullFx", 0);
                    te.Attributes.SetDouble("atlasPullFz", 0);
                    if (double.IsFinite(pfx) && double.IsFinite(pfz))
                    {
                        double mag = System.Math.Sqrt(pfx * pfx + pfz * pfz);
                        if (mag > 50000.0) { double s = 50000.0 / mag; pfx *= s; pfz *= s; }
                        pushV = new V3(pfx * dt / mass, 0, pfz * dt / mass);
                    }
                }
            }
            w.Give = 1.0 / mass;
            w.Moves = true;
            w.IsJunction = false;
            w.V = vel;
            w.W = default;
            w.Went = default;
            w.Turned = default;
            w.PushV = pushV;
            w.PushW = default;
            System.Array.Clear(w.Turn);
            entityWeights[te.EntityId] = (w, te, vel, mass, hasPull);
            return w;
        }

        RopeWeight Weight(SubGridBody b, double dt)
        {
            if (weights.TryGetValue(b.Id, out var known)) return known.W;
            var w = new RopeWeight { V = Rope.Of(b.LinearVelocity), W = Rope.Of(b.AngularVelocity), Stands = b.GroundedOnWorld };
            if (!b.IsAnchored && b.Axle is { } axle)
            {
                // It can only turn, and only one way: what a rope does to it is a push on a lever.
                var a = Rope.Of(axle.Along); double g = 1 / axle.Inertia(b); w.Moves = true; w.V = default; w.W = a * a.Dot(w.W); w.Turn = new[] { a.X * a.X * g, a.Y * a.Y * g, a.Z * a.Z * g, a.X * a.Y * g, a.X * a.Z * g, a.Y * a.Z * g };
                if (!b.IsSleeping) w.PushW = a * (axle.Torque(b) * g * dt);
            }
            else if (!b.IsAnchored)
            {
                w.Give = 1 / b.Moves; w.Moves = true;
                Vec3d x = b.Spin(new Vec3d(1, 0, 0)), y = b.Spin(new Vec3d(0, 1, 0)), z = b.Spin(new Vec3d(0, 0, 1));
                w.Turn = new[] { x.X, y.Y, z.Z, (x.Y + y.X) / 2, (x.Z + z.X) / 2, (y.Z + z.Y) / 2 };
                if (!b.IsSleeping) { w.PushV = Rope.Of(b.AccumulatedForce) * (dt / b.Moves); w.PushW = Rope.Of(b.Spin(b.AccumulatedTorque)) * dt; }
            }
            weights[b.Id] = (w, b);
            return w;
        }

        /// <summary>A rope at rest is left alone until something it is tied to moves.</summary>
        /// <summary>
        /// Tied to one body at both ends, led over other places of that body, and tight: whatever it pulls at one end it pulls back at the other.
        /// It can neither move the body nor be moved by it, so there is nothing to work out. It only has to be where the body is.
        /// </summary>
        bool Lashing(Rope r)
        {
            if (r.GuideList.Count == 0 || r.A.Tie != RopeTie.Body || r.B.Tie != RopeTie.Body || r.A.BodyId != r.B.BodyId || r.Line.Drum != null || r.Climbers.Count > 0 || !reg.Bodies.TryGetValue(r.A.BodyId, out var b)) return false;
            double way = 0; var last = r.A.At; for (int i = 0; i <= r.GuideList.Count; i++) { var e = i < r.GuideList.Count ? r.GuideList[i].At : r.B; if (e.Tie != RopeTie.Body || e.BodyId != b.Id) return false; way += last.DistanceTo(e.At); last = e.At; }
            if (r.Length > way * 1.02 + .04) return false;          // with more slack than that it sags where one can see it
            // What is hauled in further than it bears slips back through the knot. Nothing else pulls at it here, so it never has to tear, and whoever has hauled too far can let it out again.
            double least = way / (1 + System.Math.Max(.005, r.Spec.Stretch) * r.EffectiveBreaks / r.Spec.Breaks); if (r.Length < least) { r.Line.Resize(least, r.Coarse); r.Changed = true; }
            // Hauled in shorter than its way it is stretched, and whoever hauls feels that.
            r.Line.Tension = r.Length < way ? r.Spec.Breaks * (way - r.Length) / (r.Length * System.Math.Max(.005, r.Spec.Stretch)) : 0; System.Array.Fill(r.Line.Load, r.Line.Tension);
            var p = r.Line.P; bool still = r.Line.Asleep && (Rope.Of(b.LocalToWorld(r.A.At)) - p[0]).Length < .01 && (Rope.Of(b.LocalToWorld(r.B.At)) - p[^1]).Length < .01; if (still) return true;
            var knots = new V3[r.GuideList.Count + 2]; knots[0] = Rope.Of(b.LocalToWorld(r.A.At)); for (int i = 0; i < r.GuideList.Count; i++) knots[i + 1] = Rope.Of(b.LocalToWorld(r.GuideList[i].At.At)); knots[^1] = Rope.Of(b.LocalToWorld(r.B.At));
            r.Line.P = Rope.Along(knots, r.Line.Pieces); System.Array.Clear(r.Line.V); r.Line.Asleep = true; r.WakeIn = 0; return true;
        }

        bool Tugged(Rope r)
        {
            bool Moved(RopeEnd e, V3 was) => e.Tie != RopeTie.Loose && Knot(e) is { } now && (now - was).Length > .01;
            // What hangs on it only stays up as long as it is reckoned with.
            bool Hangs(RopeEnd e) => e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b) && !b.IsSleeping
                || e.Tie == RopeTie.Hook && reg.Ropes.TryGetValue(e.HookRopeId, out var pr) && !pr.Line.Asleep
                || e.Tie == RopeTie.Entity && sapi.World.GetEntityById(e.EntityId) is { Alive: true } te &&
                    (te.ServerPos.Motion.LengthSq() > 1e-6 || (te.Attributes != null && (System.Math.Abs(te.Attributes.GetDouble("atlasPullFx", 0)) > 1.0 || System.Math.Abs(te.Attributes.GetDouble("atlasPullFz", 0)) > 1.0)));
            if (Hangs(r.A) || Hangs(r.B) || Moved(r.A, r.Line.P[0]) || Moved(r.B, r.Line.P[^1])) return true;
            for (int gi = 0; gi < r.GuideList.Count; gi++) if (Hangs(r.GuideList[gi].At)) return true;
            return Met(r);
        }

        /// <summary>Only unloaded free-hanging or loose ropes without a drum, hook junction, entity tether, pulley guide, or hull drape may switch to coarse pieces at range.</summary>
        bool CanCoarsen(Rope r) =>
            !r.Spec.Straight &&
            r.Line.Drum == null &&
            r.GuideList.Count == 0 &&
            r.Climbers.Count == 0 &&
            r.A.Tie is not (RopeTie.Hand or RopeTie.Hook or RopeTie.Entity) && r.B.Tie is not (RopeTie.Hand or RopeTie.Hook or RopeTie.Entity) &&
            !hookKidsBuf.ContainsKey((r.Id, false)) && !hookKidsBuf.ContainsKey((r.Id, true)) &&
            (r.A.Tie == RopeTie.Loose || r.B.Tie == RopeTie.Loose) &&
            r.Line.Hulls.Count == 0;

        /// <summary>How far away a rope can still be made out, and where distant ropes switch to coarser pieces (with hysteresis).</summary>
        const double Sight = 160, CoarseFar = 48, CoarseNear = 40;
        /// <summary>
        /// Hangs or lies somewhere with nobody near, and nothing that moves on it. It keeps still until somebody comes: a rope that sways in the wind for no one only costs the server.
        /// </summary>
        bool Unseen(Rope r, double dt)
        {
            if ((r.LookIn -= dt) <= 0)
            {
                r.LookIn = 1;
                var at = r.Line.P[r.Line.P.Length / 2];
                double minD2 = double.MaxValue;
                bool hasObservers = false;
                if (AtlasPhysicsModSystem.TestObserverPositions != null)
                {
                    foreach (var op in AtlasPhysicsModSystem.TestObserverPositions())
                    {
                        hasObservers = true;
                        double dx = op.X - at.X, dy = op.Y - at.Y, dz = op.Z - at.Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 < minD2) minD2 = d2;
                    }
                }
                else
                {
                    var players = sapi.World.AllOnlinePlayers;
                    for (int i = 0; i < players.Length; i++)
                    {
                        if (players[i] is not IServerPlayer { ConnectionState: EnumClientState.Playing, Entity: { } e }) continue;
                        hasObservers = true;
                        double dx = e.Pos.X - at.X, dy = e.Pos.Y - at.Y, dz = e.Pos.Z - at.Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 < minD2) minD2 = d2;
                    }
                }
                bool wasCoarse = r.Coarse;
                if (!hasObservers) { r.Seen = true; r.Coarse = false; }
                else
                {
                    double sightR = Sight + r.Length;
                    r.Seen = minD2 < sightR * sightR;
                    if (CanCoarsen(r))
                    {
                        double farR = CoarseFar + r.Length, nearR = CoarseNear + r.Length;
                        if (!r.Coarse && minD2 > farR * farR) r.Coarse = true;
                        else if (r.Coarse && minD2 < nearR * nearR) r.Coarse = false;
                    }
                    else r.Coarse = false;
                }
                // If a sleeping coarse rope is approached, wake it right away so it upgrades cleanly to fine pieces.
                if (wasCoarse && !r.Coarse && r.Line.Asleep) r.WakeIn = 0;
            }
            return !r.Seen && r.Climbers.Count == 0 && !Tugged(r);
        }

        /// <summary>Something that moves touches it or is about to: a load that lies in its loop without being tied to it, or a ship that comes along.</summary>
        bool Met(Rope r)
        {
            if (r.Spec.Straight) return false;
            var p = r.Line.P;
            if (!r.Measured)
            {
                V3 lo = p[0], hi = p[0]; foreach (var q in p) { lo = new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)); hi = new V3(System.Math.Max(hi.X, q.X), System.Math.Max(hi.Y, q.Y), System.Math.Max(hi.Z, q.Z)); }
                (r.Middle, r.Reach, r.Measured) = ((lo + hi) * .5, (hi - lo).Length * .5, true);
            }
            foreach (var b in reg.Bodies.Values)
            {
                if (b.IsSleeping || b.IsAnchored || b.BlockCount == 0) continue;
                double far = b.BoundingRadius + 1; var off = Rope.Of(b.Position) - r.Middle; if (off.Dot(off) > (far + r.Reach) * (far + r.Reach)) continue;
                foreach (var q in p)
                {
                    off = q - Rope.Of(b.Position); if (off.Dot(off) > far * far) continue;
                    var l = b.WorldToLocal(Rope.Of(q)); if (l.X < b.LocalMin.X - 1 || l.Y < b.LocalMin.Y - 1 || l.Z < b.LocalMin.Z - 1 || l.X > b.LocalMax.X + 1 || l.Y > b.LocalMax.Y + 1 || l.Z > b.LocalMax.Z + 1) continue;
                    int x = (int)System.Math.Floor(l.X), y = (int)System.Math.Floor(l.Y), z = (int)System.Math.Floor(l.Z);
                    for (int i = 0; i < 27; i++) if (b.HasCell(x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1)) return true;
                }
            }
            return false;
        }

        void Hands(Rope r, double dt)
        {
            V3 Follow(RopeEnd e, V3 was) => Knot(e) is { } now && (now - was) is var d && d.Length < 3 ? d * (1 / dt * .5) : new V3();
            // Somebody's hand is where their game last said. It is followed, not jumped to. Whoever is suddenly elsewhere has let go.
            if (r.A.Tie == RopeTie.Hand && Knot(r.A) is { } a && (a - r.Line.P[0]).Length > RopeLine.Torn) { Tie(r.Id, false, RopeEnd.Loose()); CameOff?.Invoke(r, false); }
            if (r.B.Tie == RopeTie.Hand && Knot(r.B) is { } b && (b - r.Line.P[^1]).Length > RopeLine.Torn) { Tie(r.Id, true, RopeEnd.Loose()); CameOff?.Invoke(r, true); }
            if (r.A.Tie == RopeTie.Hand) { r.HandA = r.HandKnownA ? Follow(r.A, r.Line.P[0]) : new V3(); r.HandKnownA = true; }
            if (r.B.Tie == RopeTie.Hand) { r.HandB = r.HandKnownB ? Follow(r.B, r.Line.P[^1]) : new V3(); r.HandKnownB = true; }
        }

        static void Sway(RopeLine l, AtlasGripPacket g, double dt)
        {
            if (g.SwayX == 0 && g.SwayZ == 0) return;
            double s = g.Along / l.Length * l.Pieces; int k = System.Math.Clamp((int)System.Math.Round(s), 1, l.Pieces);
            l.V[k] += new V3(g.SwayX, 0, g.SwayZ) * (2.2 * dt);
        }

        /// <summary>Is everything it is tied to still there?</summary>
        void Check(Rope r, double dt)
        {
            if (r.ReloadGrace > 0) r.ReloadGrace = System.Math.Max(0, r.ReloadGrace - dt);
            if ((r.CheckIn -= dt) > 0) return;
            r.CheckIn = .25;
            bool inGrace = r.ReloadGrace > 0;
            if (!There(r.A, r.Line.P[0], inGrace)) { Tie(r.Id, false, RopeEnd.Loose()); CameOff?.Invoke(r, false); }
            if (!There(r.B, r.Line.P[^1], inGrace)) { Tie(r.Id, true, RopeEnd.Loose()); CameOff?.Invoke(r, true); }
            if (r.GuideList.Count > 0)
            {
                bool dropped = false;
                for (int gi = r.GuideList.Count - 1; gi >= 0; gi--)
                {
                    if (!There(r.GuideList[gi].At)) { r.GuideList.RemoveAt(gi); dropped = true; }
                }
                if (dropped) Stir(r);
            }
        }

        /// <summary>Is what this is tied to still there? Land that is not loaded counts as there.</summary>
        internal bool There(RopeEnd e, V3 endPos = default, bool inGrace = false)
        {
            switch (e.Tie)
            {
                case RopeTie.World:
                    if (e.Cell == null || sapi.World.BlockAccessor.GetChunkAtBlockPos(e.Cell) == null) return true;
                    return sapi.World.BlockAccessor.GetBlock(e.Cell, BlockLayersAccess.Solid) is { Id: not 0 };
                case RopeTie.Body: return reg.Bodies.TryGetValue(e.BodyId, out var b) && (e.Cell == null || b.GetBlockCode(e.Cell.X, e.Cell.Y, e.Cell.Z) != null);
                case RopeTie.Hand: return sapi.World.GetEntityById(e.EntityId) is { Alive: true };
                case RopeTie.Entity:
                    var ent = sapi.World.GetEntityById(e.EntityId);
                    if (ent != null) return ent.Alive;
                    if (inGrace) return true;
                    at.Set((int)System.Math.Floor(endPos.X), (int)System.Math.Floor(endPos.Y), (int)System.Math.Floor(endPos.Z));
                    return sapi.World.BlockAccessor.GetChunkAtBlockPos(at) == null;
                case RopeTie.Cloth: return reg.Cloths.ContainsKey(e.ClothId) && e.Corner is >= 0 and <= 3;
                case RopeTie.Hook: return reg.Ropes.TryGetValue(e.HookRopeId, out var pr) && (e.HookEndB ? pr.B.Tie : pr.A.Tie) == RopeTie.Loose;
                default: return true;
            }
        }

        const double Stump = .6;
        bool CheckPullOut(Rope r, bool endB, double dt)
        {
            var e = endB ? r.B : r.A;
            ref double timer = ref (endB ? ref r.OverPullB : ref r.OverPullA);
            if (e.Tie != RopeTie.Entity || e.PullOutNewtons <= 0) { timer = 0; return false; }
            double tEnd = r.Line.Load.Length > 0 ? System.Math.Max(endB ? r.Line.Load[^1] : r.Line.Load[0], r.Line.Tension) : r.Line.Tension;
            timer = tEnd > e.PullOutNewtons ? timer + dt : 0;
            if (timer < .1 && tEnd < e.PullOutNewtons * 1.6) return false;
            timer = 0; r.Torn = .25;
            Tie(r.Id, endB, RopeEnd.Loose());
            CameOff?.Invoke(r, endB);
            return true;
        }

        long wildAt = -60000;
        /// <summary>No rope makes a load as fast as this. When one does, the log says which, once a minute. The speed itself is taken back before the load moves.</summary>
        void Wild(RopeWeight w, SubGridBody b)
        {
            long now = sapi.World.ElapsedMilliseconds; if (now - wildAt < 60000) return; wildAt = now;
            var by = new List<string>();
            foreach (var r in workBuf) if (r.Line.A?.On == w || r.Line.B?.On == w || r.Line.Hulls.Any(h => h.On == w)) by.Add(System.FormattableString.Invariant($"{r.Id} ({r.Length:0.0} blocks, {r.A.Tie} to {r.B.Tie})"));
            sapi.Logger.Warning(System.FormattableString.Invariant($"[atlasphysics] ropes gave body {b.Id} a speed of {w.V.Length:0} blocks a second. Taken back. Ropes at it: {string.Join(", ", by)}"));
        }

        void Break(Rope r, double dt)
        {
            // What has just torn has nothing left that could tear it: it needs a moment to come to rest.
            if (r.Torn > 0) { r.Torn -= dt; r.Over = r.OverPullA = r.OverPullB = 0; return; }
            // Check entity harpoon pull-out threshold before snapping the line itself.
            if (CheckPullOut(r, false, dt) || CheckPullOut(r, true, dt)) return;
            // Evaluate mid-line strength plus weakened knot strength at tied ends A and B (a knot breaks at the knot before the mid-line yields).
            double loadA = r.Line.Load.Length > 0 ? r.Line.Load[0] : r.Line.Tension;
            double loadB = r.Line.Load.Length > 0 ? r.Line.Load[^1] : r.Line.Tension;
            double breakA = r.A.Tie is RopeTie.World or RopeTie.Body ? r.Spec.Breaks * r.A.KnotFactor : r.Spec.Breaks;
            double breakB = r.B.Tie is RopeTie.World or RopeTie.Body ? r.Spec.Breaks * r.B.KnotFactor : r.Spec.Breaks;
            double ratioA = breakA > 1e-6 ? loadA / breakA : 0;
            double ratioB = breakB > 1e-6 ? loadB / breakB : 0;
            double ratioMid = r.Spec.Breaks > 1e-6 ? r.Line.Tension / r.Spec.Breaks : 0;
            double peakRatio = System.Math.Max(ratioMid, System.Math.Max(ratioA, ratioB));
            // A short jerk only makes it groan. A tenth of a second over its strength is the end.
            r.Over = peakRatio > 1.0 ? r.Over + dt : 0;
            if (r.Over < .1 && peakRatio < 1.6) return;
            int snapAt = r.Line.Tightest;
            if (ratioA > 1.0 && ratioA >= ratioMid && ratioA >= ratioB) snapAt = 0;
            else if (ratioB > 1.0 && ratioB >= ratioMid && ratioB > ratioA) snapAt = System.Math.Max(0, r.Line.Pieces - 1);
            double cut = snapAt * r.Line.Piece, spare = r.Full - r.Length;
            var other = Divide(r, r.Line.Snap(snapAt), cut, spare);
            // A stump a hand long is no rope any more. It drops off, and with it all that would still be reckoned for it.
            foreach (var bit in new[] { r, other }) if (bit.Full < Stump && (bit.A.Tie == RopeTie.Loose || bit.B.Tie == RopeTie.Loose)) Remove(bit.Id);
        }

        /// <summary>How the drum at end B is held or turned. Nothing: an ordinary knot, which does not give.</summary>
        public void Drive(Guid id, RopeDrive d)
        {
            if (!reg.Ropes.TryGetValue(id, out var r) || r.Spec.Straight) return;
            if (d == null) { if (r.Line.Drum != null) { r.Line.Drum = null; Stir(r); } return; }
            var was = r.Line.Drum; if (was != null && was.Drag == d.Holds && was.Each == d.HoldsPerBlock && was.Out == d.OutAtMost && was.Pull == d.Pulls && was.Speed == d.InAtMost && was.Power == d.Power) return;
            r.Line.Drum = new RopeDrum { V = was?.V ?? 0, Felt = was?.Felt ?? 0, Drag = System.Math.Max(0, d.Holds), Each = System.Math.Max(0, d.HoldsPerBlock), Out = System.Math.Clamp(d.OutAtMost, 0, 60), Pull = System.Math.Max(0, d.Pulls), Speed = System.Math.Clamp(d.InAtMost, 0, 20), Power = System.Math.Max(1, d.Power), Most = r.Full };
            // A brake put on what sleeps and is held anyway changes nothing.
            if (!(r.Line.Asleep && was == null && d.Pulls <= 0 && d.Holds + d.HoldsPerBlock * r.Length > r.Tension * 1.05)) Stir(r);
        }

        /// <summary>Cuts a rope at a place along it. What still lies coiled at end B stays there. Null when a side would be too short to be a rope.</summary>
        public IRope[] Part(Guid id, double along)
        {
            const double least = .5;
            if (!reg.Ropes.TryGetValue(id, out var r) || !(along >= least) || !(r.Length - along >= least)) return null;
            if (r.SpanId is { } sid && SpanCut?.Invoke(sid, id, along) == true) return new IRope[] { r, r };
            double spare = r.Full - r.Length;
            return new IRope[] { r, Divide(r, r.Line.Cut(along), along, spare) };
        }

        Rope Divide(Rope r, RopeLine other, double cut, double spare)
        {
            Rouse(r); var second = new Rope(Rope.Same(r.Spec), other.Length, other.Length + spare, other.P) { B = r.B };
            // Partition intermediate guides between first and second half by cumulative arc position along the original path.
            if (r.GuideList.Count > 0)
            {
                double acc = 0;
                V3 prev = Knot(r.A) ?? r.Line.P[0];
                var stay = new List<RopeGuide>();
                foreach (var gd in r.GuideList)
                {
                    V3 gp = Knot(gd.At) ?? prev;
                    acc += (gp - prev).Length;
                    prev = gp;
                    if (acc < cut) stay.Add(gd);
                    else second.GuideList.Add(gd);
                }
                r.GuideList.Clear();
                r.GuideList.AddRange(stay);
            }
            // A snapped shroud stump on the load side is no longer an intact parachute shroud.
            if (second.B.Tie == RopeTie.Cloth && r.Note.StartsWith("chute:")) r.Note = "";
            second.Line.V = other.V; (second.Line.Drum, r.Line.Drum) = (r.Line.Drum, null); if (second.Line.Drum != null) second.Line.Drum.Most = second.Full; r.B = RopeEnd.Loose(); second.OverPullB = r.OverPullB; r.OverPullB = 0; r.Limp(); r.Full = r.Length; r.Over = 0; r.Torn = second.Torn = .5; Stir(r);
            reg.Ropes[second.Id] = second;
            // Child sling ropes clipped to end B of a cut parent follow end B onto the new lower piece.
            foreach (var child in reg.Ropes.Values)
            {
                if (child.A.Tie == RopeTie.Hook && child.A.HookRopeId == r.Id && child.A.HookEndB) Tie(child.Id, false, RopeEnd.ToHook(second.Id, true));
                if (child.B.Tie == RopeTie.Hook && child.B.HookRopeId == r.Id && child.B.HookEndB) Tie(child.Id, true, RopeEnd.ToHook(second.Id, true));
            }
            TouchCloth(r.A); TouchCloth(second.B);
            foreach (var (eid, g) in grips.Where(g => g.Value.Rope == r.Id && g.Value.Grip.Along > cut).ToArray())
            {
                g.Grip.RopeId = second.Id.ToString("N"); g.Grip.Along = (float)System.Math.Max(0, g.Grip.Along - cut); grips[eid] = (second.Id, g.Grip, g.Ms); RopeHands.Server[eid] = second.Id; passed[(eid, r.Id)] = (second.Id, cut, sapi.World.ElapsedMilliseconds);
                // Named on the new piece from its first message on: that is how their own game knows that it went with them.
                r.Climbers.Remove(eid); second.Climbers[eid] = new AtlasClimberDto { EntityId = eid, Along = g.Grip.Along, X = g.Grip.X, Z = g.Grip.Z };
            }
            Broke?.Invoke(r, second);
            return second;
        }

        // ------------------------------------------------------------ the world around it

        internal V3 Wind(V3 p) { var w = sapi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(p.X, p.Y, p.Z)); return new V3(w.X * Air.StiffWind, w.Y * Air.StiffWind, w.Z * Air.StiffWind); }

        bool Water(V3 p)
        {
            int ix = (int)System.Math.Floor(p.X), iy = (int)System.Math.Floor(p.Y), iz = (int)System.Math.Floor(p.Z);
            if (Land != null && !Land.Wet(ix, iy, iz)) return false;
            at.Set(ix, iy, iz);
            var b = sapi.World.BlockAccessor.GetBlock(at, BlockLayersAccess.Fluid);
            return b != null && b.Id != 0 && b.IsLiquid() && !CollisionPatches.Dry(reg, p.X, p.Y, p.Z);
        }

        /// <summary>What the physics knows of the land already. In the air it answers at once that there is nothing.</summary>
        public Land Land;
        internal void Solids(V3 lo, V3 hi, List<RopeWall> into)
        {
            if (Land != null && !Land.Any(lo, hi)) return;
            var ba = sapi.World.BlockAccessor;
            for (int x = (int)System.Math.Floor(lo.X); x <= (int)System.Math.Floor(hi.X); x++)
                for (int z = (int)System.Math.Floor(lo.Z); z <= (int)System.Math.Floor(hi.Z); z++)
                    for (int y = (int)System.Math.Floor(lo.Y); y <= (int)System.Math.Floor(hi.Y); y++)
                    {
                        if (Land != null && !Land.Solid(x, y, z)) continue;
                        at.Set(x, y, z);
                        var b = ba.GetBlock(at, BlockLayersAccess.MostSolid);
                        if (b == null || b.Id == 0 || b.IsLiquid() || b.GetCollisionBoxes(ba, at) is not { Length: > 0 } boxes) continue;
                        int shut = 0;
                        foreach (var f in BlockFacing.ALLFACES)
                        {
                            beside.Set(x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z);
                            var n = ba.GetBlock(beside, BlockLayersAccess.MostSolid);
                            if (n != null && n.Id != 0 && n.SideSolid[f.Opposite.Index]) shut |= 1 << Side(f);
                        }
                        foreach (var c in boxes)
                        {
                            if (c == null) continue;
                            int s = shut;
                            if (c.X1 > .01) s &= ~1; if (c.X2 < .99) s &= ~2; if (c.Y1 > .01) s &= ~4; if (c.Y2 < .99) s &= ~8; if (c.Z1 > .01) s &= ~16; if (c.Z2 < .99) s &= ~32;
                            into.Add(new RopeWall { Min = new V3(x + c.X1, y + c.Y1, z + c.Z1), Max = new V3(x + c.X2, y + c.Y2, z + c.Z2), Shut = s });
                        }
                    }
        }
        static int Side(BlockFacing f) => f == BlockFacing.WEST ? 0 : f == BlockFacing.EAST ? 1 : f == BlockFacing.DOWN ? 2 : f == BlockFacing.UP ? 3 : f == BlockFacing.NORTH ? 4 : 5;

        /// <summary>The ships and balloons that a rope can touch during this step. They lie at any angle, so each is asked in its own directions.</summary>
        IReadOnlyList<RopeHull> Near(RopeLine l, Dictionary<Guid, RopeHull> known, double dt)
        {
            if (reg.Bodies.IsEmpty) return System.Array.Empty<RopeHull>();
            var near = new List<RopeHull>();
            foreach (var kv in reg.Bodies)
            {
                var b = kv.Value;
                double reach = b.BoundingRadius + 1; bool any = false; var middle = Rope.Of(b.Position);
                for (int i = 0; i < l.P.Length && !any; i++) { var off = l.P[i] - middle; any = off.Dot(off) < reach * reach; }
                if (!any || b.BlockCount == 0) continue;
                if (!known.TryGetValue(b.Id, out var h))
                {
                    var from = Rope.Of(b.LocalHub);
                    known[b.Id] = h = new RopeHull
                    {
                        Key = b.Id, On = Weight(b, dt), Reach = b.BoundingRadius + (Rope.Of(b.Hub) - middle).Length, Middle = Rope.Of(b.Hub), X = Rope.Of(b.DirectionToWorld(new Vec3d(1, 0, 0))), Y = Rope.Of(b.DirectionToWorld(new Vec3d(0, 1, 0))), Z = Rope.Of(b.DirectionToWorld(new Vec3d(0, 0, 1))),
                        Solids = (lo, hi, into) => Skin(b, from, lo + from, hi + from, into)
                    };
                }
                near.Add(h);
            }
            return near;
        }

        internal static void CollectHulls(SideRegistry reg, V3 lo, V3 hi, List<RopeHull> into, double rewindSec = 0, bool staticPose = false)
        {
            into.Clear();
            if (reg == null || reg.Bodies.IsEmpty) return;
            if (staticPose) rewindSec = 0;
            foreach (var b in reg.Bodies.Values)
            {
                if (b.BlockCount == 0) continue;
                var mid = Rope.Of(b.Position);
                double cx = System.Math.Clamp(mid.X, lo.X, hi.X) - mid.X;
                double cy = System.Math.Clamp(mid.Y, lo.Y, hi.Y) - mid.Y;
                double cz = System.Math.Clamp(mid.Z, lo.Z, hi.Z) - mid.Z;
                double reach = b.BoundingRadius + 2.0;
                if (cx * cx + cy * cy + cz * cz > reach * reach) continue;
                var from = Rope.Of(b.LocalHub);
                var hub = Rope.Of(b.Hub);
                V3 vel, ang;
                if (staticPose) { vel = default; ang = default; }
                else if (b.Axle is { } axle)
                {
                    vel = default;
                    var ax = Rope.Of(axle.Along);
                    ang = ax * ax.Dot(Rope.Of(b.AngularVelocity));
                }
                else
                {
                    vel = Rope.Of(b.LinearVelocity);
                    ang = Rope.Of(b.AngularVelocity);
                }
                var w = new RopeWeight { V = vel, W = ang };
                V3 bx = Rope.Of(b.DirectionToWorld(new Vec3d(1, 0, 0)));
                V3 by = Rope.Of(b.DirectionToWorld(new Vec3d(0, 1, 0)));
                V3 bz = Rope.Of(b.DirectionToWorld(new Vec3d(0, 0, 1)));
                if (rewindSec != 0)
                {
                    hub -= vel * rewindSec;
                    Sheet.RotateBasis(ang, -rewindSec, bx, by, bz, out bx, out by, out bz);
                }
                into.Add(new RopeHull
                {
                    Key = b.Id, On = w, Reach = reach + (hub - mid).Length, Grounded = b.OnGround, Middle = hub,
                    X = bx, Y = by, Z = bz,
                    Solids = (l, h, list) => Skin(b, from, l + from, h + from, list)
                });
            }
        }

        internal static void Skin(SubGridBody b, V3 from, V3 lo, V3 hi, List<RopeWall> into)
        {
            for (int x = (int)System.Math.Floor(lo.X); x <= (int)System.Math.Floor(hi.X); x++)
                for (int z = (int)System.Math.Floor(lo.Z); z <= (int)System.Math.Floor(hi.Z); z++)
                    for (int y = (int)System.Math.Floor(lo.Y); y <= (int)System.Math.Floor(hi.Y); y++)
                    {
                        var boxes = b.Boxes(x, y, z); if (boxes.Length == 0) continue; int shut = 0;
                        foreach (var f in BlockFacing.ALLFACES) if (Covers(b.Boxes(x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z), Side(f))) shut |= 1 << Side(f);
                        foreach (var c in boxes)
                        {
                            if (c == null) continue;
                            int s = shut;
                            if (c.X1 > .01) s &= ~1; if (c.X2 < .99) s &= ~2; if (c.Y1 > .01) s &= ~4; if (c.Y2 < .99) s &= ~8; if (c.Z1 > .01) s &= ~16; if (c.Z2 < .99) s &= ~32;
                            into.Add(new RopeWall { Min = new V3(x + c.X1, y + c.Y1, z + c.Z1) - from, Max = new V3(x + c.X2, y + c.Y2, z + c.Z2) - from, Shut = s });
                        }
                    }
        }

        /// <summary>Does what stands behind this side close it?</summary>
        static bool Covers(Cuboidf[] behind, int side)
        {
            foreach (var c in behind)
            {
                bool x = c.X1 < .05 && c.X2 > .95, y = c.Y1 < .05 && c.Y2 > .95, z = c.Z1 < .05 && c.Z2 > .95;
                if (side switch { 0 => y && z && c.X2 > .99, 1 => y && z && c.X1 < .01, 2 => x && z && c.Y2 > .99, 3 => x && z && c.Y1 < .01, 4 => x && y && c.Z2 > .99, _ => x && y && c.Z1 < .01 }) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ what everybody else needs to know

        public void Tell(double time)
        {
            var pkt = new AtlasRopesPacket { Time = time };
            if (gone.Count > 0) { pkt.Gone = new(gone); gone.Clear(); }
            foreach (var r in reg.Ropes.Values)
            {
                if (r.Changed) { r.Changed = false; (pkt.Ropes ??= new()).Add(r.Pack()); Sent(r); continue; }
                bool moved = r.Sent == null || r.Sent.Length != r.Line.P.Length || r.Climbers.Count > 0;
                // Lashed down it is drawn from knot to knot too.
                if (!moved && !r.Spec.Straight && !r.Lashed) for (int i = 0; i < r.Sent.Length && !moved; i++) moved = (r.Sent[i] - r.Line.P[i]).Length > .004;
                // A stay is drawn from knot to knot. Only how hard it pulls is news, and that can wait.
                if (moved ? false : time - r.SentAt < (r.Line.Asleep ? 5 : r.Spec.Straight ? .5 : 1)) continue;
                (pkt.Shapes ??= new()).Add(r.Shape()); Sent(r);
            }
            if (pkt.Ropes != null || pkt.Gone != null || pkt.Shapes != null) News?.Invoke(pkt);
            void Sent(Rope r) { r.Sent = (V3[])r.Line.P.Clone(); r.SentAt = time; }
        }
    }
}
