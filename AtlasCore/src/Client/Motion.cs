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
        const double Behind = 0.1;

        struct Pose { public double T; public Vec3d At, V, W; public QuaternionD Rot; }

        sealed class Track
        {
            public readonly List<Pose> Poses = new();
            public readonly Dictionary<string, (float From, float To, double T0, double T1)> Signals = new();
            public readonly Dictionary<long, List<(double T, Vec3d L)>> Riders = new();
        }

        readonly ICoreClientAPI capi;
        readonly IClientNetworkChannel net;
        readonly Dictionary<Guid, Track> tracks = new();
        double now, play = double.NaN, newest = double.NegativeInfinity, newestAt, drift;
        FieldInfo cameraFrom, physicsFrom;
        object camera;
        double sendIn, sinceContact; long lastContact;

        public Motion(ICoreClientAPI capi, IClientNetworkChannel net)
        {
            (this.capi, this.net) = (capi, net);
            capi.Event.RegisterRenderer(new Early(this), EnumRenderStage.Before, "atlasphysics-motion");
            capi.Event.RegisterRenderer(new Late(this), EnumRenderStage.Before, "atlasphysics-riders");
        }

        sealed class Early : IRenderer { readonly Motion m; public Early(Motion m) => this.m = m; public double RenderOrder => -0.5; public int RenderRange => 9999; public void OnRenderFrame(float dt, EnumRenderStage s) => m.Frame(dt); public void Dispose() { } }
        sealed class Late : IRenderer { readonly Motion m; public Late(Motion m) => this.m = m; public double RenderOrder => 0.9; public int RenderRange => 9999; public void OnRenderFrame(float dt, EnumRenderStage s) => m.PlaceRiders(); public void Dispose() { } }

        static Vec3d OriginOf(SubGridBody b) => b.LocalToWorld(new Vec3d());

        // ------------------------------------------------------------ what the server says

        public void Receive(AtlasPoseBatchPacket pkt, SideRegistry reg)
        {
            if (pkt.Time > newest) { newest = pkt.Time; newestAt = now; }
            foreach (var p in pkt.Poses)
            {
                if (!Guid.TryParse(p.Id, out var id) || !reg.Bodies.TryGetValue(id, out var body)) continue;
                if (!tracks.TryGetValue(id, out var t)) tracks[id] = t = new Track();
                if (t.Poses.Count == 0 || pkt.Time > t.Poses[^1].T)
                    t.Poses.Add(new Pose { T = pkt.Time, At = new Vec3d(p.Px, p.Py, p.Pz), Rot = new QuaternionD(p.Rx, p.Ry, p.Rz, p.Rw).Normalized(), V = new Vec3d(p.Vx, p.Vy, p.Vz), W = new Vec3d(p.Ax, p.Ay, p.Az) });
                body.IsAnchored = p.Anchored;
                body.IsSleeping = p.Sleeping;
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
                foreach (var gone in new List<long>(t.Riders.Keys)) if (!aboard.Contains(gone)) t.Riders.Remove(gone);
            }
        }

        // ------------------------------------------------------------ once per frame, before the camera

        void Frame(float dt)
        {
            now += dt;
            sinceContact += System.Math.Min(dt, 1 / 30f);              // a frame that hangs for half a second must not throw anyone overboard
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || capi.World?.Player?.Entity == null) return;
            foreach (var gone in new List<Guid>(tracks.Keys)) if (!reg.Bodies.ContainsKey(gone)) tracks.Remove(gone);
            if (newest > double.NegativeInfinity)
            {
                double want = newest + System.Math.Min(now - newestAt, 0.25) - Behind;
                if (double.IsNaN(play) || System.Math.Abs(want - play) > 0.6) { play = want; drift = 0; }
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
            TellServer(reg, dt);
        }

        void Place(SubGridBody body, Track t)
        {
            var l = t.Poses;
            while (l.Count > 2 && l[1].T <= play) l.RemoveAt(0);
            var a = l[0]; Vec3d at, v; QuaternionD rot; Vec3d w;
            if (l.Count == 1 || play <= a.T)
            {
                double ahead = System.Math.Clamp(play - a.T, 0, 0.25);
                (at, v, w, rot) = (a.At + a.V * ahead, a.V, a.W, a.Rot.IntegrateAngularVelocity(a.W, ahead));
            }
            else
            {
                var b = l[1]; double h = b.T - a.T, s = (play - a.T) / h;
                if (s > 1)                                    // the next message is late: carry on as it was going, a quarter of a second at most
                {
                    double ahead = System.Math.Min(play - b.T, 0.25);
                    (at, v, w, rot) = (b.At + b.V * ahead, b.V, b.W, b.Rot.IntegrateAngularVelocity(b.W, ahead));
                }
                else if (a.At.SquareDistanceTo(b.At) > 64) (at, v, w, rot) = (b.At, b.V, b.W, b.Rot);
                else
                {
                    double s2 = s * s, s3 = s2 * s;
                    at = a.At * (2 * s3 - 3 * s2 + 1) + a.V * ((s3 - 2 * s2 + s) * h) + b.At * (3 * s2 - 2 * s3) + b.V * ((s3 - s2) * h);
                    v = SubGridBody.Lerp(a.V, b.V, s); w = SubGridBody.Lerp(a.W, b.W, s);
                    rot = QuaternionD.Slerp(a.Rot, b.Rot, s);
                }
            }
            body.RotationQuat = rot;
            body.Position = at + rot.RotateVector(body.LocalCenterOfMass);      // poses give the corner of block 0,0,0: that never moves when blocks are added
            body.AngularVelocity = w;
            body.LinearVelocity = v + SubGridBody.Cross(w, body.Position - at);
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
            if (from.SquareDistanceTo(to) > 25) return;
            Find();
            if (physicsFrom != null && me.GetBehavior<EntityBehaviorPlayerPhysics>() is { } phys && physicsFrom.GetValue(phys) is Vec3d p1) p1.Set(Move(p1));
            if (cameraFrom?.GetValue(camera) is Vec3d p2) p2.Set(Move(p2));
            me.Pos.SetPos(to.X, to.Y, to.Z);
            float turn = (float)TurnOf(inv);
            if (System.Math.Abs(turn) < 1e-9) return;
            me.Pos.Yaw += turn; me.BodyYaw += turn; me.Pos.HeadYaw += turn;
            capi.Input.MouseYaw += turn;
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
            if (!reg.EntityCarriers.TryGetValue(me.EntityId, out var c) || !reg.Bodies.TryGetValue(c.BodyId, out var body)) return;
            var l = body.WorldToLocal(me.Pos.XYZ);
            net.SendPacket(new AtlasAboardPacket { BodyId = body.Id.ToString("N"), X = (float)l.X, Y = (float)l.Y, Z = (float)l.Z });
        }

        // ------------------------------------------------------------ after the game has placed everyone else

        void PlaceRiders()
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
                    var w = body.LocalToWorld(at);
                    e.Pos.SetPos(w.X, w.Y, w.Z);
                }
            }
        }

        public void Dispose() => tracks.Clear();
    }
}
