using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Server runtime for walkable cable-and-slat spans. Owns backing IRopes in RopeYard so RopeWerks knife/chisel cutting,
    /// strain HUD hints, overload snapping, and hanging-ladder climbing work directly with zero drift or solver fighting.
    /// </summary>
    internal sealed class SpanYard
    {
        readonly ICoreServerAPI sapi;
        readonly SideRegistry reg;
        readonly RopeYard ropes;
        readonly List<string> gone = new();
        bool syncingLength;
        bool tickDriven;
        long lastDirectMs = long.MinValue;

        public event Action<AtlasSpansPacket> News;
        public event Action<ISpan> Broke;
        public event Action<ISpan, bool> CableCut;
        public event Action<ISpan, int> EndCameOff;
        public event Action<ISpan, int, BlockPos> TowerGaveWay;

        public SpanYard(ICoreServerAPI sapi, SideRegistry reg, RopeYard ropes) => (this.sapi, this.reg, this.ropes) = (sapi, reg, ropes);

        // ------------------------------------------------------------ Create / Mutate / Remove

        public Span Add(SpanSpec spec, RopeEnd aL, RopeEnd aR, RopeEnd bL, RopeEnd bR, double length, bool[] planks, IReadOnlyList<RopeEnd> towers)
        {
            if (towers is not { Count: >= 4 }) return Add(spec, aL, aR, bL, bR, length, planks, (IReadOnlyList<Vec3d>)null);
            var at = new List<Vec3d>(); for (int k = 0; k < 4; k++) { if (towers[k] is not { Tie: RopeTie.World or RopeTie.Body } t || ropes.Knot(t) is not { Sound: true } p) return null; at.Add(Rope.Of(p)); }
            return Add(spec, aL, aR, bL, bR, length, planks, at, towers);
        }

        /// <param name="named">For each tower top the block its cable lies on. Where the mod did not say, it is looked for.</param>
        public Span Add(SpanSpec spec, RopeEnd aL, RopeEnd aR, RopeEnd bL, RopeEnd bR, double length, bool[] planks, IReadOnlyList<Vec3d> towers, IReadOnlyList<RopeEnd> named = null)
        {
            if (spec == null || !(length > 0.5)) return null;
            if (ropes.Knot(aL) is not { } pAL || ropes.Knot(bL) is not { } pBL) return null;
            bool single = spec.Style == SpanStyle.VBridge;
            V3 pAR = single ? pAL : ropes.Knot(aR) ?? pAL;
            V3 pBR = single ? pBL : ropes.Knot(bR) ?? pBL;
            if (!pAL.Sound || !pAR.Sound || !pBL.Sound || !pBR.Sound) return null;

            double chord = ((pBL - pAL).Length + (pBR - pAR).Length) * 0.5;
            length = System.Math.Max(length, chord * 1.002 + 0.05);

            V3[] tw = towers is { Count: >= 4 } ? towers.Select(Rope.Of).ToArray() : null;
            var span = new Span(spec, aL, single ? aL : aR, bL, single ? bL : bR, length, planks, tw);
            span.Sim.Lay(pAL, pAR, pBL, pBR, planks, tw);
            if (span.Sim.HasTowers) for (int k = 0; k < 4; k++) span.Tops[k] = named?[k] is { Cell: not null } top ? top : Top(span.Sim.Tops[k], out _);

            // Spawn unified backing IRopes so RopeWerks cutting, tension readout, and rope rendering stay synced natively
            AttachBackingRopes(span);
            reg.Spans[span.Id] = span;
            span.Changed = true;
            return span;
        }

        void AttachBackingRopes(Span span)
        {
            var baseSpec = span.Spec.Cable ?? new RopeSpec();
            RopeSpec MakeCableSpec() => new()
            {
                Kind = baseSpec.Kind,
                Texture = baseSpec.Texture,
                Thickness = baseSpec.Thickness,
                KgPerBlock = baseSpec.KgPerBlock,
                Breaks = baseSpec.Breaks,
                Stretch = baseSpec.Stretch,
                Chain = baseSpec.Chain,
                Grip = span.Sim.State is 3 or 4 ? RopeGrip.Ladder : RopeGrip.None
            };

            if (span.LeftRopeId == Guid.Empty || !reg.Ropes.ContainsKey(span.LeftRopeId))
            {
                if (ropes.Add(MakeCableSpec(), span.ALeft, span.BLeft, span.Length, span.Length, span.Sim.L.Select(Rope.Of).ToArray()) is { } rl)
                {
                    rl.SpanId = span.Id;
                    span.LeftRopeId = rl.Id;
                }
            }
            if (!span.Sim.SingleCable && (span.RightRopeId == Guid.Empty || !reg.Ropes.ContainsKey(span.RightRopeId)))
            {
                if (ropes.Add(MakeCableSpec(), span.ARight, span.BRight, span.Length, span.Length, span.Sim.R.Select(Rope.Of).ToArray()) is { } rr)
                {
                    rr.SpanId = span.Id;
                    span.RightRopeId = rr.Id;
                }
            }
        }

        /// <summary>Re-links backing ropes after deserializing a SaveGame.</summary>
        public void RebindAfterLoad()
        {
            foreach (var span in reg.Spans.Values)
            {
                if (span.LeftRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.LeftRopeId, out var rl)) rl.SpanId = span.Id;
                if (span.RightRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.RightRopeId, out var rr)) rr.SpanId = span.Id;
                AttachBackingRopes(span);
                SyncBackingRopes(span);
            }
        }

        public void Remove(Guid id)
        {
            if (!reg.Spans.TryRemove(id, out var span)) return;
            gone.Add(id.ToString("N"));
            if (span.LeftRopeId != Guid.Empty) { UnlinkRope(span.LeftRopeId); ropes.Remove(span.LeftRopeId); }
            if (span.RightRopeId != Guid.Empty) { UnlinkRope(span.RightRopeId); ropes.Remove(span.RightRopeId); }
        }

        void UnlinkRope(Guid ropeId)
        {
            if (reg.Ropes.TryGetValue(ropeId, out var r)) r.SpanId = null;
        }

        public void SetLength(Guid id, double length)
        {
            if (!reg.Spans.TryGetValue(id, out var span)) return;
            span.Sim.SetLength(length);
            syncingLength = true;
            try
            {
                if (span.LeftRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.LeftRopeId, out var rl)) { rl.Line.Resize(span.Length); rl.Full = System.Math.Max(rl.Full, span.Length); rl.Changed = true; }
                if (span.RightRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.RightRopeId, out var rr)) { rr.Line.Resize(span.Length); rr.Full = System.Math.Max(rr.Full, span.Length); rr.Changed = true; }
            }
            finally { syncingLength = false; }
            SyncBackingRopes(span);
            span.Changed = true;
        }

        internal void OnBackingRopeLength(Guid spanId, double length)
        {
            if (syncingLength) return;
            SetLength(spanId, length);
        }

        public void SetPlanks(Guid id, bool[] planks)
        {
            if (!reg.Spans.TryGetValue(id, out var span)) return;
            span.Sim.SetPlanks(planks);
            span.Changed = true;
        }

        public void SetSlat(Guid id, int index, bool present)
        {
            if (!reg.Spans.TryGetValue(id, out var span)) return;
            span.Sim.SetSlat(index, present);
            span.Changed = true;
        }

        public void SetSlatMass(Guid id, double slatKgPerBlock)
        {
            if (!double.IsFinite(slatKgPerBlock) || slatKgPerBlock < 0) return;
            if (!reg.Spans.TryGetValue(id, out var span)) return;
            double clamped = System.Math.Min(slatKgPerBlock, 5000.0);
            if (System.Math.Abs(span.Spec.SlatKgPerBlock - clamped) < 1e-6 && System.Math.Abs(span.Sim.SlatKgPerBlock - clamped) < 1e-6) return;
            span.Spec.SlatKgPerBlock = clamped;
            span.Sim.SetSlatMass(clamped);
            span.Changed = true;
        }

        public void CutCable(Guid id, bool rightSide, double along)
        {
            if (!reg.Spans.TryGetValue(id, out var span)) return;
            int seg = System.Math.Clamp((int)(along / System.Math.Max(0.1, span.Sim.SegLen)), 0, span.Sim.N - 1);
            int wasState = span.Sim.State;
            if (!span.Sim.SeverCable(rightSide, seg)) return;
            HandleStateChange(span, wasState, rightSide, fromOverload: false);
        }

        /// <summary>A new cable on the torn side of a bridge, as long as the other one.</summary>
        public bool MendCable(Guid id, bool rightSide, RopeEnd a, RopeEnd b)
        {
            if (!reg.Spans.TryGetValue(id, out var span) || !span.Sim.CanMend(rightSide)) return false;
            if (a is not { Tie: RopeTie.World or RopeTie.Body } || b is not { Tie: RopeTie.World or RopeTie.Body } || ropes.Knot(a) is not { Sound: true } pA || ropes.Knot(b) is not { Sound: true } pB || !ropes.There(a) || !ropes.There(b)) return false;
            if ((pB - pA).Length > span.Length) return false;
            int side = rightSide ? 1 : 0; (span.Ends[side], span.Ends[side + 2]) = (a, b);
            if (rightSide) (span.Sim.AtAR, span.Sim.AtBR, span.Sim.VelAR, span.Sim.VelBR) = (pA, pB, default, default); else (span.Sim.AtAL, span.Sim.AtBL, span.Sim.VelAL, span.Sim.VelBL) = (pA, pB, default, default);
            if (!span.Sim.Mend(rightSide)) return false;
            var old = rightSide ? span.RightRopeId : span.LeftRopeId; if (old != Guid.Empty) { UnlinkRope(old); ropes.Remove(old); }
            if (rightSide) span.RightRopeId = Guid.Empty; else span.LeftRopeId = Guid.Empty;
            AttachBackingRopes(span); SyncBackingRopes(span); span.Changed = true; return true;
        }

        /// <summary>Called by RopeYard when a player cuts a span's backing IRope with a RopeWerks knife or chisel+hammer.</summary>
        internal bool OnBackingRopeCut(Guid spanId, Guid ropeId, double along)
        {
            if (!reg.Spans.TryGetValue(spanId, out var span)) return false;
            bool right = ropeId == span.RightRopeId;
            CutCable(spanId, right, along);
            return true;
        }

        /// <summary>Called by RopeYard if a backing rope is forcibly removed externally.</summary>
        internal void OnBackingRopeRemoved(Guid spanId, Guid ropeId)
        {
            if (!reg.Spans.TryGetValue(spanId, out var span)) return;
            bool right = ropeId == span.RightRopeId;
            if (right) span.RightRopeId = Guid.Empty; else span.LeftRopeId = Guid.Empty;
            CutCable(spanId, right, span.Length * 0.5);
        }

        void HandleStateChange(Span span, int wasState, bool rightSide, bool fromOverload)
        {
            span.Changed = true;
            if (span.Sim.State is 3 or 4 && wasState is not (3 or 4))
            {
                // Bridge dropped into hanging ladder mode! Enable native Atlas Core ladder climbing on the hanging spine rope!
                PromoteToClimbableLadder(span);
            }
            SyncBackingRopes(span);
            if (fromOverload) Broke?.Invoke(span);
            else CableCut?.Invoke(span, rightSide);
        }

        void PromoteToClimbableLadder(Span span)
        {
            bool hangA = span.Sim.State == 3;
            if (span.LeftRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.LeftRopeId, out var rl))
            {
                rl.Spec.Grip = RopeGrip.Ladder;
                if (hangA) rl.B = RopeEnd.Loose(); else rl.A = RopeEnd.Loose();
                rl.Changed = true;
            }
            if (span.RightRopeId != Guid.Empty && reg.Ropes.TryGetValue(span.RightRopeId, out var rr))
            {
                rr.Spec.Grip = RopeGrip.None;
                if (hangA) rr.B = RopeEnd.Loose(); else rr.A = RopeEnd.Loose();
                rr.Changed = true;
            }
        }

        // ------------------------------------------------------------ Moving bodies Aboard / Ashore

        public void Aboard(SubGridBody body, IEnumerable<BlockPos> blocks, System.Func<Vec3d, Vec3d> toLocal, System.Func<BlockPos, BlockPos> toCell)
        {
            if (reg.Spans.IsEmpty) return;
            var set = new HashSet<BlockPos>(blocks);
            foreach (var s in reg.Spans.Values)
            {
                for (int k = 0; k < 4; k++)
                {
                    var e = s.Ends[k];
                    if (e.Tie == RopeTie.World && e.Cell != null && set.Contains(e.Cell))
                    {
                        s.Ends[k] = RopeEnd.ToBody(body.Id, toLocal(e.At), toCell(e.Cell));
                        s.Changed = true;
                        s.Sim.Wake();
                    }
                    if (s.Sim.HasTowers && s.Tops[k] is { Tie: RopeTie.World, Cell: { } under } top && set.Contains(under)) { s.Tops[k] = RopeEnd.ToBody(body.Id, toLocal(top.At), toCell(under)); s.Pillars[k] = null; s.Changed = true; s.Sim.Wake(); }
                }
            }
        }

        /// <summary>These cells of a body are one of their own from now on, and what is tied to them goes along.</summary>
        public void Along(Guid body, Guid to, HashSet<(int, int, int)> cells)
        {
            foreach (var s in reg.Spans.Values)
            {
                bool any = false;
                for (int k = 0; k < 4; k++)
                {
                    if (Goes(s.Ends[k]) is { } end) { s.Ends[k] = end; any = true; }
                    if (Goes(s.Tops[k]) is { } top) { s.Tops[k] = top; any = true; }
                }
                if (any) { s.Changed = true; s.Sim.Wake(); }
            }
            RopeEnd Goes(RopeEnd e)
            {
                if (e is not { Tie: RopeTie.Body, Cell: { } c } || e.BodyId != body || !cells.Contains((c.X, c.Y, c.Z))) return null;
                var now = RopeEnd.ToBody(to, e.At, c); (now.Facing, now.KnotFactor, now.Turns) = (e.Facing, e.KnotFactor, e.Turns); return now;
            }
        }

        public void Ashore(Guid bodyId, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block)
        {
            foreach (var s in reg.Spans.Values)
            {
                for (int k = 0; k < 4; k++)
                {
                    var e = s.Ends[k];
                    if (e.Tie == RopeTie.Body && e.BodyId == bodyId)
                    {
                        s.Ends[k] = RopeEnd.ToWorld(knot(e.At), e.Cell == null ? null : block(e.Cell));
                        s.Changed = true;
                        s.Sim.Wake();
                    }
                    if (s.Tops[k] is { Tie: RopeTie.Body } top && top.BodyId == bodyId) { var at = knot(top.At); s.Tops[k] = RopeEnd.ToWorld(at, top.Cell == null ? null : block(top.Cell)); s.Sim.Tops[k] = Rope.Of(at); s.FirstMark[k] = 0; s.Changed = true; s.Sim.Wake(); }
                }
            }
        }

        // ------------------------------------------------------------ Server Simulation Step

        const double Sight = 160;

        readonly List<Span> decks = new();
        /// <summary>The bridges whose deck a body can touch. Nothing for all that are away from one, after comparing two boxes. A ship does not stand on the bridge that is tied to it.</summary>
        internal List<Span> Near(SubGridBody b)
        {
            if (reg.Spans.IsEmpty) return null; decks.Clear(); double far = b.BoundingRadius + 1; var p = b.Position;
            foreach (var s in reg.Spans.Values) { var (lo, hi) = (s.Sim.Min, s.Sim.Max); if (s.Sim.State < 3 && p.X > lo.X - far && p.X < hi.X + far && p.Y > lo.Y - far && p.Y < hi.Y + far && p.Z > lo.Z - far && p.Z < hi.Z + far && !Array.Exists(s.Ends, e => e.Tie == RopeTie.Body && e.BodyId == b.Id)) decks.Add(s); }
            return decks.Count == 0 ? null : decks;
        }

        /// <summary>Advances span-carrier staleness once per server tick, capped to a normal 50 ms tick so a single server stall never drops standing riders mid-substep.</summary>
        public void BeginTick(double tickDt)
        {
            tickDriven = true;
            if (reg.SpanCarriers.IsEmpty) return;
            long nowMs = sapi.World.ElapsedMilliseconds;
            double step = System.Math.Clamp(tickDt, 0, 0.05);
            AgeCarriers(nowMs, step);
        }

        void AgeCarriers(long nowMs, double step)
        {
            foreach (var kv in reg.SpanCarriers)
            {
                var sc = kv.Value;
                if (sc.LastContactMs != sc.SeenContactMs)
                {
                    sc.SeenContactMs = sc.LastContactMs;
                    sc.StaleSec = 0;
                }
                if (nowMs > sc.LastContactMs) sc.StaleSec += step;
            }
        }

        public void Step(double dt)
        {
            if (reg.Spans.IsEmpty) return;
            long nowMs = sapi.World.ElapsedMilliseconds;

            // Inject active riders' weights into their spans before stepping
            if (!reg.SpanCarriers.IsEmpty)
            {
                if (!tickDriven && nowMs != lastDirectMs)
                {
                    double step = lastDirectMs == long.MinValue ? 0 : System.Math.Clamp((nowMs - lastDirectMs) / 1000.0, 0, 0.05);
                    lastDirectMs = nowMs;
                    AgeCarriers(nowMs, step);
                }
                foreach (var kv in reg.SpanCarriers.ToArray())
                {
                    if ((kv.Value.StaleSec > 0.25 && nowMs - kv.Value.LastContactMs > 250) || !reg.Spans.TryGetValue(kv.Value.SpanId, out var sp) || sapi.World.GetEntityById(kv.Key) is not { Alive: true } e)
                    {
                        reg.SpanCarriers.TryRemove(kv.Key, out _);
                        continue;
                    }
                    sp.Sim.AddRiderLoad(kv.Value.U, kv.Value.V, WithRiders(e));
                }
            }
            foreach (var b in reg.Bodies.Values) if (!b.IsAnchored && b.Decks is { } on) foreach (var l in on) for (int k = 0; k < 4; k++) if (l.Kg[k] > 0) l.On.Sim.AddBodyLoad(l.U[k], l.Side[k], l.Kg[k], l.Kg[k] * l.Own);

            foreach (var span in reg.Spans.Values)
            {
                // Periodic anchor integrity check
                if ((span.CheckIn -= dt) <= 0)
                {
                    span.CheckIn = 0.35 + sapi.World.Rand.NextDouble() * 0.1;
                    CheckAnchors(span);
                    if (span.Sim.HasTowers) { if (span.Sim.State == 0) CheckTowers(span); else { System.Array.Clear(span.Used); System.Array.Clear(span.Asked); } }
                }

                // Update anchor positions & velocities from world / moving SubGridBodies
                bool anchorMoved = UpdateAnchors(span, dt);
                if (anchorMoved) span.Sim.Wake();
                if (span.Sim.HasTowers) MoveTowers(span);

                if (span.Sim.Asleep)
                {
                    if ((span.WindCheckIn -= dt) > 0) { span.Sim.Skip(); continue; }
                    span.WindCheckIn = 2.0 + sapi.World.Rand.NextDouble() * 0.5;
                    if (Unseen(span, 2.0)) { span.Sim.Skip(); continue; }
                    if (ropes.Wind(span.Sim.L[span.Sim.N / 2]).Length < 1.5) continue;
                    span.Sim.Wake();
                }
                if (Unseen(span, dt) && !anchorMoved) { span.Sim.Skip(); continue; }

                var mid = span.Sim.L[span.Sim.N / 2];
                var wind = ropes.Wind(mid);
                if ((span.AirIn -= dt) <= 0) (span.Here, span.AirIn) = (AtlasCore.Api.AtlasAir.At(sapi.World, new Vec3d(mid.X, mid.Y, mid.Z)), 1);
                double density = Air.Density(15, mid.Y - sapi.World.SeaLevel, span.Here);

                int wasState = span.Sim.State;
                bool snapped = span.Sim.Step(dt, wind, density, ropes.Solids);

                // Push reaction pulls back onto moving SubGridBody anchors (matches ClothYard safety cap)
                ApplyBodyPulls(span);

                // Push updated cable geometry & tension into the unified backing IRopes
                SyncBackingRopes(span);

                if (snapped) HandleStateChange(span, wasState, span.Sim.WorstRight, fromOverload: true);
            }
        }

        /// <summary>What somebody presses on the deck with, and everybody who sits on them.</summary>
        internal static double WithRiders(Entity e)
        {
            double kg = Own(e); if (e.GetInterface<IMountable>()?.Seats is { } seats) foreach (var s in seats) if (s?.Passenger is { } p && p != e) kg += Own(p);
            return kg;
            static double Own(Entity e) => e is EntityHumanoid ? 80.0 : System.Math.Max(5.0, e.Properties?.Weight ?? 25.0);
        }

        void CheckAnchors(Span span)
        {
            int limit = span.Sim.SingleCable ? 4 : 4;
            for (int k = 0; k < limit; k++)
            {
                if (span.Sim.SingleCable && k is 1 or 3) continue;
                if (span.Ends[k].Tie == RopeTie.Loose) continue;
                if (ropes.There(span.Ends[k])) continue;
                span.Ends[k] = RopeEnd.Loose();
                int wasState = span.Sim.State;
                span.Sim.ReleaseAnchor(k);
                span.Changed = true;
                if (span.Sim.State is 3 or 4 && wasState is not (3 or 4)) PromoteToClimbableLadder(span);
                SyncBackingRopes(span);
                EndCameOff?.Invoke(span, k);
            }
        }

        // ------------------------------------------------------------ Towers of a suspension bridge

        /// <summary>How often a tower is looked at anew when nothing has changed that shows, in seconds. Somebody may have taken a block out of it.</summary>
        const double LookAgain = 3;

        /// <summary>
        /// Is the block still there that each main cable lies on, and does what is under it bear the pull? The first is asked at every check, the second when the pull has changed by a tenth, or now and then.
        /// </summary>
        void CheckTowers(Span span)
        {
            var ba = sapi.World.BlockAccessor; bool look = (span.TowersIn -= .4) <= 0; if (look) span.TowersIn = LookAgain;
            for (int k = 0; k < 4; k++)
            {
                if (!span.TowerHolds(k) || span.Sim.SingleCable && k is 1 or 3) continue;
                // A bridge from before towers counted may have nothing there at all. That is looked for now and then, not at every check.
                if (span.Tops[k] == null && span.Trusted && !look) continue;
                bool seen = true; if ((span.Tops[k] ??= Top(span.Sim.Tops[k], out seen)) is not { } top)
                {
                    // Nothing is under it: that is no tower. A bridge from before towers counted stays up all the same.
                    if (!seen || span.Trusted) { span.TooWeak[k] = 0; continue; }
                    if (++span.TooWeak[k] < 2) continue;
                    sapi.Logger.Warning("[atlasphysics] Nothing solid is under tower top {0} of the bridge {1} at {2:0.0} {3:0.0} {4:0.0}, so its main cable comes off.", k, span.Spec.Kind, span.Sim.Tops[k].X, span.Sim.Tops[k].Y, span.Sim.Tops[k].Z);
                    Lose(span, k, null); continue;
                }
                if (!ropes.There(top)) { Lose(span, k, null); continue; }
                // A mast on a ship is held by the ship. What that bears is not asked here.
                if (top.Tie == RopeTie.Body) { span.Used[k] = 0; continue; }
                var cell = top.Cell; if (ba.GetChunkAtBlockPos(cell) == null) continue;
                double pull = span.Sim.TopPull[k].Length; var p = span.Pillars[k];
                if (p != null && !look && System.Math.Abs(pull - span.Asked[k]) < System.Math.Max(200, span.Asked[k] * .1) && span.TooWeak[k] == 0) continue;
                // What is not loaded reads as air, and half a tower bears less than half. Then it stays as it was.
                if ((p == null || look) && !Read(ba, cell, Pillar.Wide)) continue;
                if (p == null || look) { p = span.Pillars[k] = Pillar.Under(cell.X, cell.Y, cell.Z, (x, y, z) => Part(ba, probe.Set(x, y, z))); if (span.FirstMark[k] == 0) span.FirstMark[k] = p.Mark; else if (p.Mark != span.FirstMark[k]) span.Trusted = false; }
                span.Asked[k] = pull; span.Used[k] = p.Used(PullsOn(p), out int weakest); if (!double.IsFinite(span.Used[k])) span.Used[k] = pull > 1 ? 99 : 0;
                // Twice in a row, so that one hard step on the deck does not bring a tower down.
                if (span.Used[k] < 1 || span.Trusted) { span.TooWeak[k] = 0; continue; }
                if (++span.TooWeak[k] >= 2) Topple(span, k, p, new BlockPos(cell.X, weakest, cell.Z, 0));
            }
        }

        readonly BlockPos probe = new(0);

        /// <summary>Is the land loaded as far as a tower may reach from here?</summary>
        internal static bool Read(IBlockAccessor ba, BlockPos at, int wide)
        {
            foreach (int x in new[] { -wide, wide }) foreach (int z in new[] { -wide, wide }) if (ba.GetChunkAtBlockPos(at.AddCopy(x, 0, z)) == null) return false;
            return true;
        }

        /// <summary>
        /// The block a main cable lies on: the one the point is in, or the one it is right on top of, on land or aboard. If there is none, the nearest at most half a block beside that: two cables that share
        /// one saddle hang over its sides. Nothing if nothing is there, or if that land is not loaded, and then nobody has seen it.
        /// </summary>
        RopeEnd Top(V3 at, out bool seen)
        {
            var ba = sapi.World.BlockAccessor; var point = Rope.Of(at); seen = false;
            foreach (double wide in new[] { 0, .5001 })          // a hair more than half, or a cable just that far out is found on one side of its saddle and not on the other
                 foreach (double down in new[] { 0, .5, 1 })
            {
                BlockPos best = null; double least = 9;
                foreach (var (x, y, z, far) in Around(at.X, at.Y - down, at.Z, wide)) { var cell = new BlockPos(x, y, z, 0); if (ba.GetChunkAtBlockPos(cell) == null) return null; if (far < least && Part(ba, cell) != null) (best, least) = (cell, far); }
                if (best != null) { seen = true; return RopeEnd.ToWorld(point, best); }
                foreach (var b in reg.Bodies.Values)
                {
                    if (b.Position.SquareDistanceTo(point) > (b.BoundingRadius + 3) * (b.BoundingRadius + 3)) continue; var l = b.WorldToLocal(new Vec3d(at.X, at.Y - down, at.Z));
                    foreach (var (x, y, z, far) in Around(l.X, l.Y, l.Z, wide)) if (far < least && b.GetBlockCode(x, y, z) != null) (best, least) = (new BlockPos(x, y, z, 0), far);
                    if (best != null) { seen = true; return RopeEnd.ToBody(b.Id, b.WorldToLocal(point), best); }
                }
            }
            seen = true; return null;

            static IEnumerable<(int X, int Y, int Z, double Far)> Around(double x, double y, double z, double wide)
            {
                for (int cx = (int)System.Math.Floor(x - wide); cx <= (int)System.Math.Floor(x + wide); cx++) for (int cz = (int)System.Math.Floor(z - wide); cz <= (int)System.Math.Floor(z + wide); cz++)
                {
                    double dx = System.Math.Max(0, System.Math.Max(cx - x, x - cx - 1)), dz = System.Math.Max(0, System.Math.Max(cz - z, z - cz - 1)); yield return (cx, (int)System.Math.Floor(y), cz, dx * dx + dz * dz);
                }
            }
        }

        /// <summary>A tower has given way. Every cable that lies on it above that joint comes off, also those of the next bridge.</summary>
        void Topple(Span span, int k, Pillar p, BlockPos weakest)
        {
            Lose(span, k, weakest);
            foreach (var s in reg.Spans.Values) if (s.Sim.HasTowers) for (int i = 0; i < 4; i++) if (s.TowerHolds(i) && s.Tops[i] is { Tie: RopeTie.World, Cell: { } c } && c.Y >= weakest.Y && p.Has(c.X, c.Y, c.Z)) Lose(s, i, weakest);
        }

        /// <summary>The towers that stand on a ship go where it goes, and pull at it.</summary>
        void MoveTowers(Span span)
        {
            for (int k = 0; k < 4; k++)
            {
                if (span.Tops[k] is not { Tie: RopeTie.Body } top || !span.TowerHolds(k) || !reg.Bodies.TryGetValue(top.BodyId, out var b)) continue;
                var now = Rope.Of(b.LocalToWorld(top.At)); if (!now.Sound) continue; if ((now - span.Sim.Tops[k]).Length > .002) span.Sim.Wake(); span.Sim.Tops[k] = now;
            }
        }

        void Lose(Span span, int k, BlockPos weakest)
        {
            span.Sim.LoseTop(k); span.Changed = true; SyncBackingRopes(span); TowerGaveWay?.Invoke(span, k, weakest);
        }

        PillarBlock? Part(IBlockAccessor ba, BlockPos at)
        {
            var b = ba.GetBlock(at, BlockLayersAccess.Solid); if (b?.BlockMaterial is EnumBlockMaterial.Snow or EnumBlockMaterial.Leaves) return null;          // both lie on things and hold no tower up
            // Earth is piled up as easily as anything. Whether it is a hill is told by how much of it there is (Pillar.Massive), so nobody has to know who put it there.
            // In the tower of a bridge every block counts as a full one. It stands over the post of its bridge, half a block thick, and one stands there already that has borne its cables like that.
            return Part(ba, at, b, b?.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand) is { } part ? part with { Area = 1 } : null;
        }

        static PillarBlock? Part(IBlockAccessor ba, BlockPos at, Block b, bool piled = false)
        {
            if (b == null || b.Id == 0) return null;
            var boxes = b.GetCollisionBoxes(ba, at); if (boxes is not { Length: > 0 }) return null;
            if (!piled && Ground(b)) return new PillarBlock(0, 0, 0, true);
            double joint = Matter.JointMoment(b); string code = b.FirstCodePart();
            return new PillarBlock(joint, code is "hay" or "strawbedding" ? .1e6 : joint * 6 * 12, Weights.Of(b, boxes), false, Weights.Bears(boxes), piled);
        }

        /// <summary>What may press down on this block from above, in newtons. With at: what somebody says is there, in place of the world.</summary>
        public double Bears(BlockPos top, System.Func<BlockPos, Block> at, int wide)
        {
            var ba = sapi.World.BlockAccessor; wide = System.Math.Clamp(wide, 0, Pillar.Wide); if (!Read(ba, top, wide)) return double.PositiveInfinity; var p = new BlockPos(0);
            return Pillar.Under(top.X, top.Y, top.Z, (x, y, z) => { p.Set(x, y, z); return Part(ba, p, at?.Invoke(p) ?? ba.GetBlock(p, BlockLayersAccess.Solid)); }, wide).Bears();
        }

        /// <summary>What nobody built: it stands by itself, however hard one pulls. A trunk or a hay bale is not ground.</summary>
        static bool Ground(Block b)
        {
            string path = b.Code?.Path ?? "";
            return b.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Mantle || path.StartsWith("rock-") || path.StartsWith("ore-") || path.StartsWith("crackedrock-");
        }

        /// <summary>Everything that pulls on this pillar: the cables on its top, also those of the next bridge, the deck ropes and all other ropes tied to it. A tight rope that leads away from it is a stay.</summary>
        List<PillarPull> PullsOn(Pillar p)
        {
            var pulls = new List<PillarPull>();
            foreach (var s in reg.Spans.Values)
            {
                if (s.Sim.HasTowers) for (int k = 0; k < 4; k++) if (s.Tops[k] is { Tie: RopeTie.World, Cell: { } c } && p.Has(c.X, c.Y, c.Z)) pulls.Add(new PillarPull(s.Sim.Tops[k], s.Sim.TopPull[k]));
                for (int k = 0; k < 4; k++) if (s.Ends[k] is { Tie: RopeTie.World, Cell: { } e } && p.Has(e.X, e.Y, e.Z) && s.Sim.Pull[k].Sound) pulls.Add(new PillarPull(Rope.Of(s.Ends[k].At), s.Sim.Pull[k]));
            }
            foreach (var r in reg.Ropes.Values)
            {
                if (r.SpanId != null) continue; bool a = Tied(r.A), b = Tied(r.B); if (a == b) continue;
                var here = a ? r.Line.P[0] : r.Line.P[^1]; var there = a ? r.Line.P[^1] : r.Line.P[0]; var next = a ? r.Line.P[1] : r.Line.P[^2]; double far = (there - here).Length, load = r.Line.Load.Length == 0 ? 0 : a ? r.Line.Load[0] : r.Line.Load[^1];
                var other = a ? r.B : r.A; var way = next - here; if (way.Length > 1e-6 && load > 1) pulls.Add(new PillarPull(here, way * (load / way.Length)));
                if (other.Tie == RopeTie.World && far > .5 && r.Line.Length <= far * 1.02 + .1) pulls.Add(new PillarPull(here, (there - here) * (r.Spec.Breaks * .9 / far), true));
            }
            return pulls;
            bool Tied(RopeEnd e) => e is { Tie: RopeTie.World, Cell: { } c } && p.Has(c.X, c.Y, c.Z);
        }

        bool UpdateAnchors(Span span, double dt)
        {
            bool moved = false;
            void UpdateOne(int k, bool pinned, ref V3 at, ref V3 vel)
            {
                if (!pinned) { vel = default; return; }
                if (ropes.Knot(span.Ends[k]) is not { } now) return;
                V3 bodyVel = span.Ends[k].Tie == RopeTie.Body && reg.Bodies.TryGetValue(span.Ends[k].BodyId, out var b)
                    ? Rope.Of(b.VelocityAt(Rope.Of(now)))
                    : default;
                if ((now - at).Length > 0.002 || bodyVel.Length > 0.005) moved = true;
                at = now;
                vel = bodyVel;
            }
            UpdateOne(0, span.Sim.PinAL, ref span.Sim.AtAL, ref span.Sim.VelAL);
            UpdateOne(1, span.Sim.PinAR, ref span.Sim.AtAR, ref span.Sim.VelAR);
            UpdateOne(2, span.Sim.PinBL, ref span.Sim.AtBL, ref span.Sim.VelBL);
            UpdateOne(3, span.Sim.PinBR, ref span.Sim.AtBR, ref span.Sim.VelBR);
            return moved;
        }

        void ApplyBodyPulls(Span span)
        {
            if (span.Sim.HasTowers) for (int k = 0; k < 4; k++) if (span.TowerHolds(k) && span.Tops[k] is { Tie: RopeTie.Body } top && reg.Bodies.TryGetValue(top.BodyId, out var ship) && !ship.IsAnchored) Tug(ship, span.Sim.TopPull[k], ship.LocalToWorld(top.At));
            for (int k = 0; k < 4; k++)
            {
                if (span.Sim.SingleCable && k is 1 or 3) continue;
                var e = span.Ends[k];
                if (e.Tie != RopeTie.Body || !reg.Bodies.TryGetValue(e.BodyId, out var b) || b.IsAnchored) continue;
                Tug(b, span.Sim.Pull[k], b.LocalToWorld(e.At));
            }

            static void Tug(SubGridBody b, V3 f, Vec3d at)
            {
                if (!f.Sound || f.Length < 1.0) return;
                double most = b.Mass * 30;
                if (f.Length > most) f *= most / f.Length;
                if (b.IsSleeping && f.Length >= b.Mass * 0.05) b.Wake();
                if (!b.IsSleeping) b.AddAmbientForce(Rope.Of(f), at);
            }
        }

        void SyncBackingRopes(Span span)
        {
            SyncOne(span.LeftRopeId, span.Sim.L, span.Sim.VL, span.Sim.LoadL, span.Sim.Tension, span.Sim.Asleep);
            if (!span.Sim.SingleCable)
                SyncOne(span.RightRopeId, span.Sim.R, span.Sim.VR, span.Sim.LoadR, span.Sim.Tension, span.Sim.Asleep);
        }

        void SyncOne(Guid ropeId, V3[] pts, V3[] vels, double[] loads, double tension, bool asleep)
        {
            if (ropeId == Guid.Empty || !reg.Ropes.TryGetValue(ropeId, out var r)) return;
            int n = r.Line.P.Length;
            if (n != pts.Length)
            {
                // Resample span stations onto the backing rope's exact polyline point count
                for (int i = 0; i < n; i++)
                {
                    double f = (double)i / (n - 1) * (pts.Length - 1);
                    int k = System.Math.Min((int)f, pts.Length - 2);
                    double t = f - k;
                    r.Line.P[i] = pts[k] + (pts[k + 1] - pts[k]) * t;
                    r.Line.V[i] = vels[k] + (vels[k + 1] - vels[k]) * t;
                }
            }
            else
            {
                Array.Copy(pts, r.Line.P, n);
                Array.Copy(vels, r.Line.V, n);
            }
            for (int i = 0; i < r.Line.Load.Length; i++)
                r.Line.Load[i] = loads[System.Math.Min(loads.Length - 1, i * loads.Length / r.Line.Load.Length)];
            r.Line.Tension = tension;
            r.Line.Asleep = asleep;
        }

        bool Unseen(Span s, double dt)
        {
            if ((s.LookIn -= dt) <= 0)
            {
                s.LookIn = 1.0;
                var players = sapi.World.AllOnlinePlayers;
                s.Seen = players.Length == 0;
                var mid = s.Sim.L[s.Sim.N / 2];
                double far = Sight + s.Length;
                foreach (var p in players)
                    if (p.Entity is { } e)
                    {
                        double dx = e.Pos.X - mid.X, dy = e.Pos.Y - mid.Y, dz = e.Pos.Z - mid.Z;
                        if (dx * dx + dy * dy + dz * dz < far * far) { s.Seen = true; break; }
                    }
            }
            return !s.Seen;
        }

        // ------------------------------------------------------------ Network Delta Broadcast

        public void Tell(double time)
        {
            AtlasSpansPacket pkt = null;
            if (gone.Count > 0) { pkt = new AtlasSpansPacket { Time = time, Gone = new(gone) }; gone.Clear(); }
            foreach (var s in reg.Spans.Values)
            {
                if (s.Changed)
                {
                    s.Changed = false;
                    ((pkt ??= new() { Time = time }).Spans ??= new()).Add(s.Pack());
                    MarkSent(s, time);
                    continue;
                }
                bool moved = s.SentL == null || s.SentL.Length != s.Sim.L.Length;
                if (!moved)
                {
                    for (int i = 0; i < s.SentL.Length && !moved; i++)
                    {
                        if ((s.SentL[i] - s.Sim.L[i]).Length > 0.005) moved = true;
                        else if (!s.Sim.SingleCable && s.SentR != null && (s.SentR[i] - s.Sim.R[i]).Length > 0.005) moved = true;
                    }
                }
                if (!moved && time - s.SentAt < (s.Sim.Asleep ? 5.0 : 1.0)) continue;
                ((pkt ??= new() { Time = time }).Shapes ??= new()).Add(s.Shape());
                MarkSent(s, time);
            }
            if (pkt != null) News?.Invoke(pkt);

            static void MarkSent(Span s, double time)
            {
                s.SentL = (V3[])s.Sim.L.Clone();
                s.SentR = s.Sim.SingleCable ? null : (V3[])s.Sim.R.Clone();
                s.SentAt = time;
            }
        }
    }
}
