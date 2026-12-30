using System;
using System.Collections.Generic;
using System.Reflection;
using AtlasCore.Math;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AtlasCore.Client
{
    /// <summary>
    /// Where every body is on screen. The server sends poses about 20 times a second; this plays them back a tenth of a second later as one smooth curve,
    /// once per frame, before the camera is placed. Whoever stands on a deck is moved in the same instant, so ship, player and camera never disagree.
    /// </summary>
    internal sealed class Motion : IDisposable
    {
        const double Behind = 0.1, Ahead = 0.5, Mend = 0.6;      // seconds: played back late, guessed on when messages stay out, taken to correct a wrong guess

        struct Pose { public double T; public Vec3d At, V, W; public QuaternionD Rot; }

        sealed class Track
        {
            public readonly List<Pose> Poses = new();
            public readonly Dictionary<string, (float From, float To, double T0, double T1)> Signals = new();
            public readonly Dictionary<long, List<(double T, Vec3d L)>> Riders = new();
            public readonly Dictionary<long, Vec3d> Shown = new();
            /// <summary>The last guess, and how far the ship is still drawn from where the server has it.</summary>
            public Pose? Guess; public Vec3d OffAt = new(); public QuaternionD OffRot = QuaternionD.Identity; public double OffSince = double.NegativeInfinity;
        }

        readonly ICoreClientAPI capi;
        readonly IClientNetworkChannel net;
        readonly Dictionary<Guid, Track> tracks = new();
        double play = double.NaN, newest = double.NegativeInfinity, newestAt, drift;
        /// <summary>Synchronized client playback clock (matches server simTime - Behind) shared with ropes and ocean waves.</summary>
        public double PlayTime => !double.IsNaN(play) ? play : (newest > double.NegativeInfinity ? newest + System.Math.Min(now - newestAt, Ahead) - Behind : 0.0);
        /// <summary>Feeds a fresh server simTime timestamp into the playback clock even when no ships are moving.</summary>
        public void HearTime(double t) { if (t > newest) { newest = t; newestAt = now; } }
        /// <summary>Real time. Adding up frame times would take messages that waited out a frozen frame for fresh ones, and run ahead of them.</summary>
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double now => clock.Elapsed.TotalSeconds;
        FieldInfo cameraFrom, physicsFrom;
        object camera;
        double sendIn, sinceContact; long lastContact, saidRides; bool saidAboard, saidSpan;

        readonly RopeView ropes;

        public Motion(ICoreClientAPI capi, IClientNetworkChannel net, RopeView ropes)
        {
            (this.capi, this.net, this.ropes) = (capi, net, ropes);
            ropes.Heard = t => { if (t > newest) { newest = t; newestAt = now; } };
            capi.Event.RegisterRenderer(new Early(this), EnumRenderStage.Before, "atlasphysics-motion");
            capi.Event.RegisterRenderer(new Late(this), EnumRenderStage.Before, "atlasphysics-riders");
        }

        sealed class Early : IRenderer { readonly Motion m; public Early(Motion m) => this.m = m; public double RenderOrder => -0.5; public int RenderRange => 9999; public void OnRenderFrame(float dt, EnumRenderStage s) => m.Frame(dt); public void Dispose() { } }
        sealed class Late : IRenderer { readonly Motion m; public Late(Motion m) => this.m = m; public double RenderOrder => 0.9; public int RenderRange => 9999; public void OnRenderFrame(float dt, EnumRenderStage s) => m.PlaceRiders(dt); public void Dispose() { } }

        static Vec3d OriginOf(SubGridBody b) => b.LocalToWorld(new Vec3d());

        // ------------------------------------------------------------ what the server says

        public void Receive(AtlasPoseBatchPacket pkt, SideRegistry reg)
        {
            if (pkt.Time > newest) { newest = pkt.Time; newestAt = now; }
            foreach (var p in pkt.Poses)
            {
                if (p.Id is not { Length: 16 }) continue; var id = new Guid(p.Id); if (!reg.Bodies.TryGetValue(id, out var body)) continue;
                if (!tracks.TryGetValue(id, out var t)) tracks[id] = t = new Track();
                if (t.Poses.Count == 0 || pkt.Time > t.Poses[^1].T)
                    t.Poses.Add(new Pose { T = pkt.Time, At = new Vec3d(p.Px, p.Py, p.Pz), Rot = new QuaternionD(p.Rx, p.Ry, p.Rz, p.Rw).Normalized(), V = new Vec3d(p.Vx, p.Vy, p.Vz), W = new Vec3d(p.Ax, p.Ay, p.Az) });
                body.IsAnchored = p.Anchored;
                body.IsSleeping = p.Sleeping;
                if (p.BasinWater != null)
                {
                    if (body.TryGetMap(out var map) && map != null)
                    {
                        int nb = System.Math.Min(p.BasinWater.Length, map.Basins.Count);
                        for (int bi = 0; bi < nb; bi++)
                            map.Basins[bi].Water = System.Math.Clamp(p.BasinWater[bi], 0, map.Basins[bi].Volume);
                    }
                    else
                    {
                        var arr = new double[p.BasinWater.Length];
                        for (int bi = 0; bi < arr.Length; bi++) arr[bi] = p.BasinWater[bi];
                        body.BasinWater = arr;
                    }
                }
                if (p.BasinAir != null)
                {
                    if (body.TryGetMap(out var map) && map != null)
                    {
                        int nb = System.Math.Min(p.BasinAir.Length, map.Basins.Count);
                        for (int bi = 0; bi < nb; bi++)
                            map.Basins[bi].Air = System.Math.Clamp(p.BasinAir[bi], 0, 1);
                    }
                    else
                    {
                        var arr = new double[p.BasinAir.Length];
                        for (int bi = 0; bi < arr.Length; bi++) arr[bi] = System.Math.Clamp(p.BasinAir[bi], 0, 1);
                        body.BasinAir = arr;
                    }
                }
                if (p.Signals != null)
                    foreach (var (k, v) in p.Signals)
                        t.Signals[k] = ((float)body.GetSignal(k), v, double.IsNaN(play) ? pkt.Time : play, pkt.Time);
                var aboard = new HashSet<long>();
                if (p.Riders != null)
                    foreach (var r in p.Riders)
                    {
                        aboard.Add(r.EntityId);
                        if (!t.Riders.TryGetValue(r.EntityId, out var list)) t.Riders[r.EntityId] = list = new();
                        list.Add((pkt.Time, new Vec3d(r.X, r.Y, r.Z)));
                        if (list.Count > 12) list.RemoveAt(0);
                    }
                foreach (var gone in new List<long>(t.Riders.Keys)) if (!aboard.Contains(gone)) { t.Riders.Remove(gone); t.Shown.Remove(gone); }
            }
        }

        // ------------------------------------------------------------ once per frame, before the camera

        void Frame(float dt)
        {
            sinceContact += System.Math.Min(dt, 1 / 30f);              // a frame that hangs for half a second must not throw anyone overboard
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || capi.World?.Player?.Entity == null) return;
            foreach (var gone in new List<Guid>(tracks.Keys)) if (!reg.Bodies.ContainsKey(gone)) tracks.Remove(gone);
            if (newest > double.NegativeInfinity)
            {
                double want = newest + System.Math.Min(now - newestAt, Ahead) - Behind;
                if (double.IsNaN(play) || System.Math.Abs(want - play) > 0.6) { play = want; drift = 0; foreach (var t in tracks.Values) (t.Guess, t.OffSince) = (null, double.NegativeInfinity); }
                else
                {
                    // Messages arrive unevenly. Follow their average, by running at most a few percent fast or slow.
                    play += dt;
                    drift += (want - play - drift) * System.Math.Min(1, dt * 1.5);
                    play += dt * System.Math.Clamp(drift * 0.8, -0.06, 0.06);
                }
            }
            foreach (var body in reg.Bodies.Values)
            {
                if (!tracks.TryGetValue(body.Id, out var t) || t.Poses.Count == 0) continue;
                var was = (body.Position, body.RotationQuat);
                Place(body, t);
                foreach (var (k, s) in t.Signals)
                    body.SetSignal(k, s.T1 <= s.T0 ? s.To : s.From + (s.To - s.From) * System.Math.Clamp((play - s.T0) / (s.T1 - s.T0), 0, 1));
                CarrySelf(reg, body, was.Position, was.RotationQuat);
                (body.PrevPosition, body.PrevRotationQuat) = (body.Position, body.RotationQuat);
            }
            if (!double.IsNaN(play)) ropes.Place(play, dt, MoveSelf);
            CarrySelfSpan(reg);
            TellServer(reg, dt);
        }

        /// <summary>Whose feet are on the deck for this player: their own, or those of the animal they steer.</summary>
        static Entity Feet(EntityPlayer me) => me.MountedOn?.MountSupplier is { Controller: { } steers, OnEntity: { } mount } && steers.EntityId == me.EntityId ? mount : me;

        void CarrySelfSpan(SideRegistry reg)
        {
            var self = capi.World.Player.Entity; var me = Feet(self);
            if (!reg.SpanCarriers.TryGetValue(me.EntityId, out var sc) || !reg.Spans.TryGetValue(sc.SpanId, out var span)) return;
            if (capi.World.ElapsedMilliseconds - sc.LastContactMs > 250 || span.Sim.State is 3 or 4 or 5) { reg.SpanCarriers.TryRemove(me.EntityId, out _); return; }
            if (!span.Sim.SampleSurface(sc.U, sc.V, out var nowSurf, out _, out _)) return;
            var nowW = Rope.Of(nowSurf);
            var delta = nowW - sc.LastSurfacePos;
            sc.LastSurfacePos = nowW;
            if (delta.LengthSq() > 1e-10 && delta.LengthSq() < 4.0) { var to = me.Pos.XYZ + delta; to.Y += CollisionPatches.KeptUp(me, me.Pos.XYZ, to, () => CollisionPatches.Under(span, me, to)); if (me == self) MoveSelf(to); else MoveMount(me, to); }
        }

        /// <summary>Puts this player exactly there, in all three places at once.</summary>
        void MoveSelf(Vec3d to)
        {
            var me = capi.World.Player.Entity; var by = to - me.Pos.XYZ;
            Find();
            if (physicsFrom != null && me.GetBehavior<EntityBehaviorPlayerPhysics>() is { } phys && physicsFrom.GetValue(phys) is Vec3d p1) p1.Set(to);
            if (cameraFrom?.GetValue(camera) is Vec3d p2) p2.Add(by);
            me.Pos.SetPos(to.X, to.Y, to.Z);
        }

        /// <summary>The same for the animal under this player, and the player goes along.</summary>
        void MoveMount(Entity mount, Vec3d to)
        {
            var by = to - mount.Pos.XYZ; Find();
            if (physicsFrom != null && mount.GetBehavior<EntityBehaviorControlledPhysics>() is { } phys && physicsFrom.GetValue(phys) is Vec3d p1) p1.Add(by);
            mount.Pos.SetPos(to.X, to.Y, to.Z); MoveSelf(capi.World.Player.Entity.Pos.XYZ + by);
        }

        void Place(SubGridBody body, Track t)
        {
            var l = t.Poses;
            while (l.Count > 2 && l[1].T <= play) l.RemoveAt(0);
            var a = l[0]; Vec3d at, v; QuaternionD rot; Vec3d w; Pose? guess = null;
            if (l.Count == 1 || play <= a.T)
            {
                (at, v, w, rot) = On(a, play);
                if (play > a.T) guess = a;
            }
            else
            {
                var b = l[1]; double h = b.T - a.T, s = (play - a.T) / h;
                if (s > 1) { (at, v, w, rot) = On(b, play); guess = b; }          // the next message is late: carry on as it was going, for a while
                else if (a.At.SquareDistanceTo(b.At) > 64) (at, v, w, rot) = (b.At, b.V, b.W, b.Rot);
                else
                {
                    if (a.V.LengthSq() < 1e-8 && b.V.LengthSq() < 1e-8)
                    {
                        at = SubGridBody.Lerp(a.At, b.At, s);
                    }
                    else
                    {
                        double s2 = s * s, s3 = s2 * s;
                        at = a.At * (2 * s3 - 3 * s2 + 1) + a.V * ((s3 - 2 * s2 + s) * h) + b.At * (3 * s2 - 2 * s3) + b.V * ((s3 - s2) * h);
                    }
                    v = SubGridBody.Lerp(a.V, b.V, s); w = SubGridBody.Lerp(a.W, b.W, s);
                    rot = QuaternionD.Slerp(a.Rot, b.Rot, s);
                }
            }
            // The late message is here and the ship went another way than guessed: bring it over gently.
            if (t.Guess is { } old && old.T != guess?.T)
            {
                var (thought, _, _, facing) = On(old, play); var (offAt, offRot) = Off(t);
                if (thought.SquareDistanceTo(at) < 64) (t.OffAt, t.OffRot, t.OffSince) = (offAt + thought - at, QuaternionD.Multiply(offRot, QuaternionD.Multiply(facing, rot.Conjugate())), now);
            }
            t.Guess = guess;
            if (now - t.OffSince < Mend) { var (offAt, offRot) = Off(t); at += offAt; rot = QuaternionD.Multiply(offRot, rot).Normalized(); }
            body.RotationQuat = rot;
            body.Position = at + rot.RotateVector(body.LocalCenterOfMass);      // poses give the corner of block 0,0,0: that never moves when blocks are added
            body.AngularVelocity = w;
            body.LinearVelocity = v + SubGridBody.Cross(w, body.Position - at);
        }

        static (Vec3d At, Vec3d V, Vec3d W, QuaternionD Rot) On(Pose p, double play)
        {
            double ahead = System.Math.Clamp(play - p.T, 0, Ahead);
            return (p.At + p.V * ahead, p.V, p.W, p.Rot.IntegrateAngularVelocity(p.W, ahead));
        }

        (Vec3d, QuaternionD) Off(Track t)
        {
            double s = System.Math.Clamp((now - t.OffSince) / Mend, 0, 1), left = 1 - s * s * (3 - 2 * s);
            return (t.OffAt * left, QuaternionD.Slerp(QuaternionD.Identity, t.OffRot, left));
        }

        /// <summary>The player's position is kept in three places: the entity, its physics and the camera. All three move with the deck.</summary>
        void CarrySelf(SideRegistry reg, SubGridBody body, Vec3d wasAt, QuaternionD wasRot)
        {
            var me = capi.World.Player.Entity;
            if (!reg.EntityCarriers.TryGetValue(me.EntityId, out var c) || c.BodyId != body.Id) return;
            if (c.LastContactMs != lastContact) (lastContact, sinceContact) = (c.LastContactMs, 0);
            if (!StillAboard(body, me, sinceContact)) { reg.EntityCarriers.TryRemove(me.EntityId, out _); return; }
            var inv = QuaternionD.Multiply(body.RotationQuat, wasRot.Conjugate());
            Vec3d Move(Vec3d p) => body.Position + inv.RotateVector(p - wasAt);
            var from = me.Pos.XYZ; var to = Move(from);
            if (from.SquareDistanceTo(to) > 100 * 100) return;        // a game that froze for seconds finds its ship far ahead: whoever stood on it is still aboard
            double up = CollisionPatches.KeptUp(me, from, to, () => CollisionPatches.Under(body, me, to)); to.Y += up;
            Find();
            if (physicsFrom != null && me.GetBehavior<EntityBehaviorPlayerPhysics>() is { } phys && physicsFrom.GetValue(phys) is Vec3d p1) p1.Set(Move(p1).AddCopy(0, up, 0));
            if (cameraFrom?.GetValue(camera) is Vec3d p2) p2.Set(Move(p2).AddCopy(0, up, 0));
            me.Pos.SetPos(to.X, to.Y, to.Z);
            float turn = (float)TurnOf(inv);
            if (System.Math.Abs(turn) < 1e-9) return;
            me.Pos.Yaw += turn; me.BodyYaw += turn; me.Pos.HeadYaw += turn;
            capi.Input.MouseYaw += turn;
        }

        /// <summary>We are back in the game and left it on this deck. The land around us was loaded for where it was then.</summary>
        internal void PutAboard(AtlasAboardPacket m)
        {
            if (capi.World.Player?.Entity is not { } me || AtlasGridRegistry.ForSide(EnumAppSide.Client) is not { } reg || !Guid.TryParse(m?.BodyId, out var id) || !reg.Bodies.TryGetValue(id, out var body)) return;
            var l = new Vec3d(m.X, m.Y, m.Z); if (!SubGridBody.IsFinite(l)) return; var to = body.LocalToWorld(l).Add(0, .02, 0); Find();
            if (physicsFrom != null && me.GetBehavior<EntityBehaviorPlayerPhysics>() is { } phys && physicsFrom.GetValue(phys) is Vec3d p1) p1.Set(to);
            if (cameraFrom?.GetValue(camera) is Vec3d p2) p2.Set(to);
            me.Pos.SetPos(to.X, to.Y, to.Z); me.Pos.Motion.Set(0, 0, 0); me.PositionBeforeFalling.Set(to.X, to.Y, to.Z);
            reg.EntityCarriers[me.EntityId] = new CarrierState { BodyId = id, LastLocalPos = l, LastContactMs = capi.World.ElapsedMilliseconds }; saidAboard = true;
        }

        static double TurnOf(QuaternionD d) { var x = d.RotateVector(new Vec3d(1, 0, 0)); return System.Math.Atan2(-x.Z, x.X); }

        /// <summary>A jump does not end the ride: whoever is in the air over a deck keeps the speed they jumped with.</summary>
        static bool StillAboard(SubGridBody body, Entity e, double s)
        {
            if (s < .25) return true;
            var l = body.WorldToLocal(e.Pos.XYZ);
            return s < 2.5 && !e.OnGround && l.X > body.LocalMin.X - .5 && l.X < body.LocalMax.X + .5 && l.Z > body.LocalMin.Z - .5 && l.Z < body.LocalMax.Z + .5 && l.Y > body.LocalMin.Y && l.Y < body.LocalMax.Y + 4;
        }

        void Find()
        {
            if (camera != null) return;
            camera = AccessTools.Field(capi.World.GetType(), "MainCamera")?.GetValue(capi.World) ?? new object();
            cameraFrom = AccessTools.Field(camera.GetType(), "prevPos");
            physicsFrom = AccessTools.Field(typeof(EntityBehaviorPlayerPhysics), "prevPos");
            if (cameraFrom == null || physicsFrom == null) capi.Logger.Warning("[atlasphysics] this game version keeps the camera elsewhere, moving decks may look less smooth");
        }

        void TellServer(SideRegistry reg, float dt)
        {
            if ((sendIn -= dt) > 0) return;
            sendIn = 0.05;
            var me = capi.World.Player.Entity;
            if (!reg.EntityCarriers.TryGetValue(me.EntityId, out var c) || !reg.Bodies.TryGetValue(c.BodyId, out var body))
            {
                if (saidAboard) net.SendPacket(new AtlasAboardPacket());
                saidAboard = false;
            }
            else
            {
                saidAboard = true;
                var l = body.WorldToLocal(me.Pos.XYZ);
                net.SendPacket(new AtlasAboardPacket { BodyId = body.Id.ToString("N"), X = (float)l.X, Y = (float)l.Y, Z = (float)l.Z });
            }

            // Who rides stands on nothing themselves. The animal speaks for both, and when they get off the server sees it again by itself.
            var feet = Feet(me); long rides = feet == me ? 0 : feet.EntityId; if (saidSpan && saidRides != rides) { if (saidRides == 0) net.SendPacket(new AtlasSpanRidePacket()); saidSpan = false; }
            if (!reg.SpanCarriers.TryGetValue(feet.EntityId, out var sc) || !reg.Spans.ContainsKey(sc.SpanId) || capi.World.ElapsedMilliseconds - sc.LastContactMs > 250)
            {
                if (saidSpan) net.SendPacket(new AtlasSpanRidePacket { Rides = rides });
                saidSpan = false;
            }
            else
            {
                saidSpan = true; saidRides = rides;
                net.SendPacket(new AtlasSpanRidePacket { SpanId = sc.SpanId.ToString("N"), U = (float)sc.U, V = (float)sc.V, Rides = rides });
            }
        }

        // ------------------------------------------------------------ after the game has placed everyone else

        void PlaceRiders(float dt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || double.IsNaN(play)) return;
            long me = capi.World.Player?.Entity?.EntityId ?? 0;
            foreach (var (id, t) in tracks)
            {
                if (t.Riders.Count == 0 || !reg.Bodies.TryGetValue(id, out var body)) continue;
                foreach (var (eid, l) in t.Riders)
                {
                    if (eid == me || capi.World.GetEntityById(eid) is not { } e) continue;
                    int i = l.Count - 1;
                    while (i > 0 && l[i - 1].T > play) i--;
                    var at = i == 0 ? l[0].L : SubGridBody.Lerp(l[i - 1].L, l[i].L, System.Math.Clamp((play - l[i - 1].T) / (l[i].T - l[i - 1].T), 0, 1));
                    // Late news makes somebody hop across the deck. Let them hurry there instead, faster than anyone walks.
                    if (t.Shown.TryGetValue(eid, out var shown) && System.Math.Sqrt(shown.SquareDistanceTo(at)) is var gap && gap < 4 && gap > dt * (10 + 5 * gap)) at = SubGridBody.Lerp(shown, at, dt * (10 + 5 * gap) / gap);
                    t.Shown[eid] = at;
                    var w = body.LocalToWorld(at);
                    e.Pos.SetPos(w.X, w.Y, w.Z);
                }
            }
            ropes.PlaceClimbers(play);
        }

        public void Dispose() => tracks.Clear();
    }
}
