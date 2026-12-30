using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>Ropes on a player's screen: played back in step with the ships, tied to them exactly, drawn round and in the light they hang in. And the player who climbs one.</summary>
    internal sealed class RopeView : IRenderer
    {
        sealed class Track
        {
            public readonly List<(double T, V3[] P, float Pull, List<AtlasClimberDto> On, double Out)> Shapes = new();
            public MeshRef Mesh; public int Room; public V3 From; public V3[] Drawn; public int Fine; public int TurnsKey; public double Lit = -9, Full; public string Note; public float[] Bright; public Vec4f Light; public V3 LitAt; public int RoomI, RungRoom, RungRoomI; public MeshRef Rungs, Iron; public int IronRoom, IronRoomI; public Hook HookA, HookB;
            public void Drop() { Mesh?.Dispose(); Rungs?.Dispose(); Iron?.Dispose(); }
        }

        readonly ICoreClientAPI capi;
        readonly IClientNetworkChannel net;
        readonly Dictionary<Guid, Track> tracks = new();
        readonly CollisionTester feel = new();
        readonly float[] model = Mat4f.Create(), mvp = Mat4f.Create();
        readonly MeshData mesh = new(4096, 6144, false, true, true, true);
        readonly Dictionary<string, TextureAtlasPosition> skins = new();
        ILoadedSound creak;
        double time;
        /// <summary>Ropes keep the same clock as ships, also when there is no ship.</summary>
        public Action<double> Heard;

        public double RenderOrder => .46;
        public int RenderRange => 256;

        public RopeView(ICoreClientAPI capi, IClientNetworkChannel net)
        {
            (this.capi, this.net) = (capi, net);
            foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.RegisterRenderer(this, s, "atlasphysics-ropes");
        }

        static SideRegistry Reg => AtlasGridRegistry.ForSide(EnumAppSide.Client);

        // ------------------------------------------------------------ what the server says

        public void StartOver(List<AtlasRopeDto> all)
        {
            foreach (var t in tracks.Values) t.Drop();
            tracks.Clear();
            if (all != null) foreach (var d in all) Take(d, 0);
            if (Held != null && !Reg.Ropes.ContainsKey(Held.Id)) LetGo(false);
        }

        /// <summary>A rope lashed down over something bends sharply at every edge, so between two edges it is drawn with more points than its length alone would ask for.</summary>
        static int PiecesOf(Rope r, double length) => System.Math.Max((r.GuideList.Count + 1) * (r.GuideList.Count > 0 && r.A.Tie == RopeTie.Body && r.B.Tie == RopeTie.Body && r.A.BodyId == r.B.BodyId ? 4 : 1), RopeLine.PiecesFor(length, r.Spec.Straight));

        void Take(AtlasRopeDto d, double at)
        {
            if (Rope.Unpack(d) is not { } r) return;
            // Normalize client rope to canonical fine piece count (with at least GuideList.Count + 1 spans) so reeved and previously coarse ropes render every sheave.
            int wantN = PiecesOf(r, r.Length);
            if (r.Line.Pieces != wantN) r.Line.Lay(Rope.Along(r.Line.P, wantN));
            if (!tracks.TryGetValue(r.Id, out var t)) tracks[r.Id] = t = new Track();
            // Tied differently or longer now, but still the same rope on screen: it carries on from where it is drawn.
            if (Reg.Ropes.TryGetValue(r.Id, out var old)) { r.Line.P = old.Line.P.Length == r.Line.P.Length ? old.Line.P : Rope.Along(old.Line.P, wantN); if (Held == old) Held = r; }
            else if (at > 0) Follow(r, d.Shape);
            Reg.Ropes[r.Id] = r;
            Add(t, at, Rope.Points(d.Shape), d.Shape);
        }

        /// <summary>A new rope with this player on it, who holds another one: that one was cut above their hands, and they go down with the piece they hold.</summary>
        void Follow(Rope r, AtlasRopeShapeDto d)
        {
            if (Held == null || d?.Climbers == null || capi.World.Player?.Entity is not { } me || d.Climbers.Find(c => c.EntityId == me.EntityId) is not { } on) return;
            (Held, along, tellIn) = (r, on.Along, 0); RopeHands.Client[me.EntityId] = r.Id;
        }

        static void Add(Track t, double at, V3[] p, AtlasRopeShapeDto d)
        {
            if (p == null || t.Shapes.Count > 0 && t.Shapes[^1].T >= at) return;
            t.Shapes.Add((at, p, d.Tension, d.Climbers, d.Length));
            if (t.Shapes.Count > 20) t.Shapes.RemoveAt(0);
        }

        public void Receive(AtlasRopesPacket m)
        {
            if (m == null || Reg == null) return;
            Heard?.Invoke(m.Time);
            if (m.Ropes != null) foreach (var d in m.Ropes) Take(d, m.Time);
            if (m.Shapes != null) foreach (var s in m.Shapes) if (Guid.TryParse(s.Id, out var id) && tracks.TryGetValue(id, out var t)) Add(t, m.Time, Rope.Points(s), s);
            if (m.Gone == null) return;
            foreach (var g in m.Gone)
            {
                if (!Guid.TryParse(g, out var id)) continue;
                if (Held?.Id == id) LetGo(false);
                Reg.Ropes.TryRemove(id, out _);
                if (tracks.Remove(id, out var t)) t.Drop();
            }
        }

        // ------------------------------------------------------------ once per frame, right after the ships

        V3? Knot(RopeEnd e) => e.Tie switch
        {
            RopeTie.World => Rope.Of(e.At),
            RopeTie.Body when Reg.Bodies.TryGetValue(e.BodyId, out var b) => Rope.Of(b.LocalToWorld(e.At)),
            RopeTie.Hand when capi.World.GetEntityById(e.EntityId) is { } who => RopeYard.Hand(who),
            RopeTie.Cloth when Reg.Cloths.TryGetValue(e.ClothId, out var c) && c.Seen is { } seen => seen.P[Cloth.Corner(seen, System.Math.Clamp(e.Corner, 0, 3))],
            RopeTie.Hook when Reg.Ropes.TryGetValue(e.HookRopeId, out var pr) => e.HookEndB ? pr.Line.P[^1] : pr.Line.P[0],
            RopeTie.Entity when capi.World.GetEntityById(e.EntityId) is { Alive: true } te => RopeYard.EntityPoint(te, e.At),
            _ => null
        };

        public void Place(double play, float dt, Action<Vec3d> moveSelf)
        {
            var reg = Reg; time = play;
            foreach (var r in reg.Ropes.Values)
            {
                if (!tracks.TryGetValue(r.Id, out var t) || t.Shapes.Count == 0) continue;
                var l = t.Shapes; while (l.Count > 2 && l[1].T <= play) l.RemoveAt(0);
                if (l[0].Out > 0 && !r.Spec.Straight)
                {
                    // It runs off a drum: longer with every moment.
                    double q = l.Count > 1 && l[1].Out > 0 ? l[0].Out + (l[1].Out - l[0].Out) * System.Math.Clamp((play - l[0].T) / (l[1].T - l[0].T), 0, 1) : l[0].Out;
                    r.Line.Length = q;
                }
                if (!r.Spec.Straight)
                {
                    int wantN = PiecesOf(r, r.Line.Length);
                    if (wantN != r.Line.Pieces) r.Line.Lay(Rope.Along(r.Line.P, wantN));
                }
                int n = r.Line.Pieces;
                V3[] Fit(V3[] p) => p.Length == n + 1 ? p : Rope.Along(p, n);
                V3[] a = Fit(l[0].P), b = l.Count > 1 ? Fit(l[1].P) : a; double s = l.Count > 1 ? System.Math.Clamp((play - l[0].T) / (l[1].T - l[0].T), 0, 1) : 1;
                var p = r.Line.P;
                for (int i = 0; i <= n; i++) p[i] = a[i] + (b[i] - a[i]) * s;
                r.Line.Tension = l.Count > 1 ? l[0].Pull + (l[1].Pull - l[0].Pull) * s : l[0].Pull;
                // The ends sit on what they are tied to as it is drawn, and what is wrong with that is shared out along the rope.
                if (r.GuideList.Count > 0)
                {
                    // For reeved ropes (including hooked hoists where one end is RopeTie.Loose), smoothly place spans through every moving/fixed sheave with zero frame lag.
                    V3 kaG = Knot(r.A) ?? p[0];
                    V3 kbG = Knot(r.B) ?? p[n];
                    int m = r.GuideList.Count;
                    int spans = m + 1;
                    var pts = new V3[spans + 1];
                    pts[0] = kaG;
                    for (int gi = 0; gi < m; gi++) pts[gi + 1] = Knot(r.GuideList[gi].At) ?? p[System.Math.Min(n, (gi + 1) * n / spans)];
                    pts[spans] = kbG;
                    double tot = 0;
                    var slen = new double[spans];
                    for (int j = 0; j < spans; j++) { slen[j] = (pts[j + 1] - pts[j]).Length; tot += slen[j]; }
                    double slackAll = System.Math.Max(0, r.Line.Length - tot);
                    int vi = 0;
                    for (int j = 0; j < spans; j++)
                    {
                        int rem = spans - j;
                        int cnt = j == spans - 1 ? System.Math.Max(0, n - vi) : System.Math.Clamp((int)System.Math.Round((tot > 1e-4 ? slen[j] / tot : 1.0 / spans) * n), 1, System.Math.Max(1, (n - vi) - (rem - 1)));
                        double spanSlack = tot > 1e-4 ? slackAll * (slen[j] / tot) : slackAll / spans;
                        double sag = spanSlack > 0.01 ? System.Math.Min(spanSlack * 0.5, System.Math.Sqrt(0.375 * System.Math.Max(0.2, slen[j]) * spanSlack)) : 0;
                        for (int k = 0; k < cnt && vi + k < n; k++)
                        {
                            double u = (double)k / System.Math.Max(1, cnt);
                            p[vi + k] = pts[j] + (pts[j + 1] - pts[j]) * u - new V3(0, 4.0 * u * (1.0 - u) * sag, 0);
                        }
                        vi += cnt;
                    }
                    p[n] = kbG;
                }
                else
                {
                    V3 da = Knot(r.A) is { } ka ? ka - p[0] : new V3(), db = Knot(r.B) is { } kb ? kb - p[n] : new V3();
                    for (int i = 0; i <= n; i++) { double q = (double)i / n; p[i] += da * (1 - q) + db * q; }
                }
            }
            // Second pass: snap child sling ropes onto their parent hoist rope's interpolated hook point with zero frame lag.
            foreach (var r in reg.Ropes.Values)
            {
                if (r.A.Tie != RopeTie.Hook && r.B.Tie != RopeTie.Hook) continue;
                var p = r.Line.P; int n = r.Line.Pieces;
                V3 da = r.A.Tie == RopeTie.Hook && Knot(r.A) is { } ka ? ka - p[0] : new V3();
                V3 db = r.B.Tie == RopeTie.Hook && Knot(r.B) is { } kb ? kb - p[n] : new V3();
                if (da.Dot(da) > 1e-10 || db.Dot(db) > 1e-10)
                    for (int i = 0; i <= n; i++) { double q = (double)i / n; p[i] += da * (1 - q) + db * q; }
            }
            Climb(dt, moveSelf);
            Creak();
        }

        public void PlaceClimbers(double play)
        {
            long me = capi.World.Player?.Entity?.EntityId ?? 0;
            var now = new HashSet<long>();
            foreach (var (id, t) in tracks)
            {
                if (t.Shapes.Count == 0 || !Reg.Ropes.TryGetValue(id, out var r)) continue;
                var (_, _, _, on, _) = t.Shapes[0]; var next = t.Shapes.Count > 1 ? t.Shapes[1] : t.Shapes[0]; if (next.On == null) continue;
                double s = t.Shapes.Count > 1 ? System.Math.Clamp((play - t.Shapes[0].T) / (next.T - t.Shapes[0].T), 0, 1) : 1;
                foreach (var c in next.On)
                {
                    if (c.EntityId == me || capi.World.GetEntityById(c.EntityId) is not { } e) continue;
                    now.Add(c.EntityId);
                    var was = on?.Find(o => o.EntityId == c.EntityId) ?? c;
                    var p = r.Line.PointAt(was.Along + (c.Along - was.Along) * s);
                    e.Pos.SetPos(p.X + was.X + (c.X - was.X) * s, p.Y - Grip, p.Z + was.Z + (c.Z - was.Z) * s);
                    RopeHands.Client[c.EntityId] = id;
                }
            }
            foreach (var e in RopeHands.Client.Keys) if (e != me && !now.Contains(e)) RopeHands.Client.TryRemove(e, out _);
        }

        // ------------------------------------------------------------ this player on a rope

        const double Grip = 1.1, Arms = .36;
        public Rope Held { get; private set; }
        RopeTraverse traverseMode = RopeTraverse.Climb;
        double along, speed; V3 side, pulled; float tellIn; bool jumpWas;

        bool Fits(V3 at) => !feel.IsColliding(capi.World.BlockAccessor, capi.World.Player.Entity.CollisionBox, new Vec3d(at.X, at.Y, at.Z), false);

        /// <summary>How far up from here there is ground to stand on, or null. A post is none, ground goes on to at least three sides. Neither is a ship: against her side one hangs, and swings.</summary>
        double? Floor(V3 feet)
        {
            for (double h = .05; h <= Grip + .2; h += .05)
            {
                var p = feet + new V3(0, h, 0); if (!Fits(p)) continue;
                int sides = 0; foreach (var (x, z) in new[] { (.7, 0.0), (-.7, 0.0), (0.0, .7), (0.0, -.7) }) if (Land(p + new V3(x, -.1, z))) sides++;
                return sides >= 3 ? h : null;
            }
            return null;
        }

        bool Land(V3 at)
        {
            var pos = new BlockPos((int)System.Math.Floor(at.X), (int)System.Math.Floor(at.Y), (int)System.Math.Floor(at.Z), 0); var ba = capi.World.BlockAccessor;
            foreach (var k in ba.GetBlock(pos).GetCollisionBoxes(ba, pos) ?? System.Array.Empty<Cuboidf>())
                if (at.X >= pos.X + k.X1 && at.X <= pos.X + k.X2 && at.Y >= pos.Y + k.Y1 && at.Y <= pos.Y + k.Y2 && at.Z >= pos.Z + k.Z1 && at.Z <= pos.Z + k.Z2) return true;
            return false;
        }

        /// <summary>Where there is room to hang at this point of the rope: in front of the climber if possible, on another side of it if not.</summary>
        V3? Room(double s, V3 want)
        {
            var p = Held.Line.PointAt(s) - new V3(0, Grip, 0);
            if (Fits(p + side)) { var turn = side + (want - side) * .08; return Fits(p + turn) ? turn : side; }
            return Beside(d => Fits(p + d), want);
        }

        /// <summary>The nearest free side to the wanted one. Along a ship's side the rope lies close to the planks, and the box that is a person does not turn with her: where its corners are in the way, the arms are stretched out further.</summary>
        internal static V3? Beside(System.Func<V3, bool> fits, V3 want)
        {
            foreach (double reach in new[] { 1, 1.4, 1.8, 2.2 })
                for (int k = 0; k < 16; k++)
                {
                    double a = (k + 1) / 2 * (k % 2 == 0 ? 1 : -1) * System.Math.PI / 8, c = System.Math.Cos(a) * reach, q = System.Math.Sin(a) * reach;
                    var d = new V3(want.X * c - want.Z * q, 0, want.X * q + want.Z * c);
                    if (fits(d)) return d;
                }
            return null;
        }

        V3 Back() { double y = capi.Input.MouseYaw; return new V3(-System.Math.Sin(y) * Arms, 0, -System.Math.Cos(y) * Arms); }

        public bool Grab(Guid id, double at, RopeTraverse mode = RopeTraverse.Climb)
        {
            var me = capi.World.Player?.Entity;
            if (me == null || !me.Alive || me.MountedOn != null || !Reg.Ropes.TryGetValue(id, out var r) || r.Spec.Grip == RopeGrip.None || r.Spec.Straight) return false;
            var old = Held; Held = r; side = Back();
            // Whoever stands on the deck it is tied to takes hold a little further down, where there is room to hang.
            for (double off = 0; off <= 3.2; off += .1)
                foreach (double s in new[] { at + off, at - off })
                {
                    if (s < .1 || s > r.Length - .1 || Room(s, Back()) is not { } d) continue;
                    (along, side, speed, traverseMode) = (s, d, 0, mode);
                    (lastAt, swing) = (r.Line.PointAt(s), default);
                    pulled = Rope.Of(me.Pos.XYZ) - (lastAt - new V3(0, Grip, 0) + d);
                    if (pulled.Length > 6) continue;
                    RopeHands.Client[me.EntityId] = id; Reg.EntityCarriers.TryRemove(me.EntityId, out _);
                    (tellIn, jumpWas) = (0, true);
                    return true;
                }
            Held = old;
            return false;
        }

        /// <summary>Computes release velocity in blocks/sec from pure rope motion (<paramref name="ropeSwing"/>) plus zipline tangent velocity without double-counting.</summary>
        internal static V3 ReleaseVelocity(V3 ropeSwing, V3 tangent, double curSpeed, RopeTraverse mode)
        {
            V3 totalV = ropeSwing.Sound ? ropeSwing : default;
            if (mode != RopeTraverse.Climb && double.IsFinite(curSpeed))
            {
                double tl = tangent.Length;
                if (tl > 1e-5 && tangent.Sound) totalV += tangent * (curSpeed / tl);
            }
            double tvLen = totalV.Length;
            if (tvLen > 22.0) totalV *= 22.0 / tvLen;
            return totalV;
        }

        public void LetGo(bool push)
        {
            if (Held == null) return;
            var me = capi.World.Player?.Entity; var r = Held; var mode = traverseMode; double curSpeed = speed, curAlong = along;
            Held = null; traverseMode = RopeTraverse.Climb;
            net.SendPacket(new AtlasGripPacket());
            if (me == null) return;
            RopeHands.Client.TryRemove(me.EntityId, out _);
            me.Controls.IsClimbing = false;
            me.PositionBeforeFalling.Set(me.Pos.X, me.Pos.Y, me.Pos.Z);
            V3 tan = r.Line.PointAt(System.Math.Min(r.Length, curAlong + .5)) - r.Line.PointAt(System.Math.Max(0, curAlong - .5));
            V3 totalV = ReleaseVelocity(swing, tan, curSpeed, mode);
            var v = totalV * (1 / 60.0);
            if (push) { double y = capi.Input.MouseYaw; v += new V3(System.Math.Sin(y) * .06, .09, System.Math.Cos(y) * .06); }
            me.Pos.Motion.Set(v.X, v.Y, v.Z);
        }

        /// <summary>Deterministic zipline tangent acceleration (gravity along slope, rolling friction, level-line pulley kick, and brake).</summary>
        internal static double StepZiplineSpeed(double curSpeed, double slopeSinY, double dt, RopeTraverse mode, bool forward, bool backward, bool brake, double lookSign)
        {
            bool fast = mode == RopeTraverse.FastZipline;
            double mu = fast ? 0.012 : 0.030;
            double maxSpd = fast ? 18.0 : 14.0;
            double kickSpd = fast ? 5.5 : 4.2;
            double cosSlope = System.Math.Sqrt(System.Math.Max(0, 1.0 - slopeSinY * slopeSinY));
            double aGrav = -Air.Gravity * slopeSinY;
            double aFric = mu * Air.Gravity * cosSlope;
            double v = curSpeed + aGrav * dt;
            if (forward && !brake)
            {
                double kickDir = lookSign >= 0 ? 1.0 : -1.0;
                if (v * kickDir < kickSpd) v += kickDir * System.Math.Min(3.8 * dt, kickSpd - v * kickDir);
            }
            double drag = (brake || backward ? 16.0 : aFric) * dt;
            if (System.Math.Abs(v) <= drag) v = 0;
            else v -= System.Math.Sign(v) * drag;
            return System.Math.Clamp(v, -maxSpd, maxSpd);
        }

        V3 swing, lastAt;

        void Climb(float dt, Action<Vec3d> moveSelf)
        {
            if (Held == null) return;
            var me = capi.World.Player.Entity; var c = me.Controls; var r = Held;
            if (!me.Alive || me.MountedOn != null || !Reg.Ropes.ContainsKey(r.Id)) { LetGo(false); return; }
            if (capi.World.Player.WorldData.CurrentGameMode == EnumGameMode.Spectator) { LetGo(false); return; }
            if (c.Jump && !jumpWas) { LetGo(true); return; }
            jumpWas = c.Jump;
            double len = r.Length; along = System.Math.Clamp(along, .05, System.Math.Max(.05, len - .05));
            // Measure pure rope motion at the previous arc coordinate (excluding along progression so LetGo never double-counts zipline speed).
            V3 ropeAtPrev = r.Line.PointAt(along);
            if (dt > 0)
            {
                swing += ((ropeAtPrev - lastAt) * (1 / dt) - swing) * System.Math.Min(1, dt * 8);
                if (!swing.Sound || swing.Length > 25) swing = new V3();
            }
            // Which way is up? Judged over an arm's length each way, because behind its knot a rope makes a hump before it hangs down over the edge.
            // Where it hangs level, forwards is where the climber looks.
            V3 d = r.Line.PointAt(System.Math.Min(len, along + 1.5)) - r.Line.PointAt(System.Math.Max(0, along - 1.5)); d *= 1 / System.Math.Max(1e-6, d.Length);
            var look = Back() * (-1 / Arms); double up = System.Math.Abs(d.Y) > .35 ? System.Math.Sign(d.Y) : d.Dot(look) >= 0 ? 1 : -1;
            bool zip = traverseMode != RopeTraverse.Climb;
            double want = 0;
            if (zip)
            {
                speed = StepZiplineSpeed(speed, d.Y, dt, traverseMode, c.Forward, c.Backward, c.Sneak, d.Dot(look) >= 0 ? 1 : -1);
                want = speed;
            }
            else
            {
                bool ladder = r.Spec.Grip == RopeGrip.Ladder;
                want = c.Sneak ? -up * (ladder ? 3 : 4.5) : ((c.Forward ? 1 : 0) - (c.Backward ? 1 : 0)) * up * (ladder ? 2.2 : c.Backward ? 1.8 : 1.3);
                speed += System.Math.Clamp(want - speed, -dt * 12, dt * 12);
            }
            double next = System.Math.Clamp(along + speed * dt, .05, len - .05);
            bool rising = speed * up > 0;
            // Zipline arrival at an anchor end: board Body/World cleanly, or vault with full momentum off a moving Entity tether!
            if (zip && ((next <= .12 && speed < -0.2) || (next >= len - .12 && speed > 0.2)))
            {
                bool atA = next <= .12;
                var endE = atA ? r.A : r.B;
                if (endE.Tie is RopeTie.Body or RopeTie.World && StepOff(moveSelf, atA)) return;
                if (endE.Tie == RopeTie.Entity) { LetGo(true); return; }
                speed = 0;
            }
            // The last of the rope, and ground to stand on: that was it.
            if (speed != 0 && !rising && (next < .06 || next > len - .06) && Fits(r.Line.PointAt(next) - new V3(0, Grip, 0) + side) && !Fits(r.Line.PointAt(next) - new V3(0, Grip + .6, 0) + side)) { LetGo(false); return; }
            if (Room(next, Back()) is { } room) (along, side) = (next, room);
            else
            {
                // Ziplining into a ship hull or cliff face near an anchor end boards the deck/ledge instead of stalling short.
                if (zip && speed != 0 && StepOff(moveSelf, speed < 0)) return;
                // At the top it is off the rope and onto the deck, if there is a deck.
                if (rising && c.Forward && StepOff(moveSelf, want < 0)) return;
                // A rail or a ledge in the way: the climber pushes off with the feet and goes round it, as long as the rope goes on behind it.
                bool past = false; int way = System.Math.Sign(speed);
                for (double off = .1; way != 0 && !past && off <= 3.2; off += .1)
                {
                    double s = along + way * off; if (s < .05 || s > len - .05) break;
                    if (Room(s, Back()) is not { } beyond) continue;
                    var from = r.Line.PointAt(along) + side; (along, side, past) = (s, beyond, true); pulled += from - (r.Line.PointAt(s) + beyond);
                }
                if (!past)
                {
                    if (Room(along, Back()) is { } still) side = still;
                    // Off the rope at the bottom, but only where there is something to stand on.
                    var feet = r.Line.PointAt(along) - new V3(0, Grip, 0) + side;
                    if (speed != 0 && !rising && Fits(feet) && !Fits(feet - new V3(0, .6, 0))) { LetGo(false); return; }
                    speed = 0;
                }
            }
            bool end = rising && (next <= .06 || next >= len - .06 || speed == 0);
            if (c.Forward && (end || speed == 0) && StepOff(moveSelf, want < 0)) return;
            if (end) speed = 0;
            var at = r.Line.PointAt(along);
            lastAt = at;
            pulled *= System.Math.Exp(-dt * 9);
            var to = at - new V3(0, Grip, 0) + side + pulled;
            if (!to.Sound || (to - Rope.Of(me.Pos.XYZ)).Length > 60) { LetGo(false); return; }
            // A rope gives under a climber's weight. Where that would draw the feet into the ground, they stand on it: down here, only climbing keeps anyone on the rope.
            if (pulled.Length < .1 && !Fits(to) && Floor(to) is { } lift)
            {
                to += new V3(0, lift, 0);
                if (!c.Forward && !rising) { moveSelf(new Vec3d(to.X, to.Y, to.Z)); me.PositionBeforeFalling.Set(to.X, to.Y, to.Z); LetGo(false); return; }
            }
            moveSelf(new Vec3d(to.X, to.Y, to.Z));
            me.PositionBeforeFalling.Set(to.X, to.Y, to.Z);
            if ((tellIn -= dt) > 0) return;
            tellIn = .05f;
            double sway = (c.Right ? 1 : 0) - (c.Left ? 1 : 0); var right = new V3(-look.Z, 0, look.X);
            net.SendPacket(new AtlasGripPacket { RopeId = r.Id.ToString("N"), Along = (float)along, X = (float)side.X, Z = (float)side.Z, SwayX = (float)(right.X * sway), SwayZ = (float)(right.Z * sway) });
        }

        /// <summary>At the top: up onto whatever it is tied to, or beside it, wherever there is a floor and room to stand. The top is the end the climber is on the way to.</summary>
        bool StepOff(Action<Vec3d> moveSelf, bool atA)
        {
            var r = Held; var e = atA ? r.A : r.B;
            if (e.Tie is not (RopeTie.World or RopeTie.Body) || Knot(e) is not { } knot || (atA ? along : r.Length - along) > 3) return false;
            var me = capi.World.Player.Entity; var ahead = Back() * (-1 / Arms); double best = double.MaxValue; V3 to = default;
            for (int k = 0; k < 8; k++)
                for (double far = 0; far < 1.5; far += .35)
                {
                    if (far == 0 && k > 0) continue;
                    double a = k * System.Math.PI / 4, c = System.Math.Cos(a), q = System.Math.Sin(a);
                    var o = knot + new V3(ahead.X * c - ahead.Z * q, 0, ahead.X * q + ahead.Z * c) * far;
                    for (double h = -.6; h <= 1.6; h += .1)
                    {
                        var p = o + new V3(0, h, 0); double cost = far * .5 + System.Math.Abs(h) + (1 - c) * (far > 0 ? .6 : 0);
                        if (cost >= best || !Fits(p) || Fits(p - new V3(0, .16, 0))) continue;
                        (best, to) = (cost, p);
                    }
                }
            if (best == double.MaxValue) return false;
            swing = new V3();
            LetGo(false);
            moveSelf(new Vec3d(to.X, to.Y, to.Z)); me.PositionBeforeFalling.Set(to.X, to.Y, to.Z);
            if (e.Tie == RopeTie.Body && Reg.Bodies.TryGetValue(e.BodyId, out var b)) CollisionPatches.Board(Reg, b, me);
            return true;
        }

        void Creak()
        {
            Rope worst = null; double most = .55; var me = capi.World.Player.Entity.Pos;
            foreach (var r in Reg.Ropes.Values) if (r.Strain > most && (r.Line.PointAt(r.Length / 2) - Rope.Of(me.XYZ)).Length < 24) (worst, most) = (r, r.Strain);
            if (worst == null) { if (creak?.IsPlaying == true) creak.Stop(); return; }
            creak ??= capi.World.LoadSound(new SoundParams { Location = new AssetLocation("sounds/effect/ropestretch"), ShouldLoop = true, DisposeOnFinish = false, Volume = .5f, ReferenceDistance = 5, Range = 24 });
            if (creak == null) return;
            if (!creak.IsPlaying) creak.Start();
            var at = worst.Line.PointAt(worst.Length / 2);
            creak.SetPosition((float)at.X, (float)at.Y, (float)at.Z); creak.SetVolume((float)System.Math.Clamp((most - .5) * 2, .1, 1)); creak.SetPitch((float)System.Math.Clamp(.6 + most * .6, .7, 1.3));
        }

        // ------------------------------------------------------------ drawing

        TextureAtlasPosition Skin(string path)
        {
            if (skins.TryGetValue(path ?? "", out var known)) return known;
            capi.BlockTextureAtlas.GetOrInsertTexture(new AssetLocation(path ?? "game:block/cloth/reedrope"), out _, out var pos);
            return skins[path ?? ""] = pos ?? capi.BlockTextureAtlas.UnknownTexturePosition;
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (capi.World?.Player?.Entity is not { } me || Reg == null || Reg.Ropes.IsEmpty) return;
            var cam = me.CameraPos; double view = capi.World.Player.WorldData.DesiredViewDistance;
            bool shadow = stage != EnumRenderStage.Opaque; var render = capi.Render; IShaderProgram before = null, dark = null; IStandardShaderProgram prog = null; int sheet = -1; float[] both = null;
            render.GlDisableCullFace();
            foreach (var r in Reg.Ropes.Values)
            {
                if (!tracks.TryGetValue(r.Id, out var t)) continue;
                var p = r.Line.P;
                // ClothView (RenderOrder 0.455) just stepped cloth corners; re-snap cloth-tethered shroud endpoints before building rope meshes so there is zero frame lag.
                if (!shadow && (r.A.Tie == RopeTie.Cloth || r.B.Tie == RopeTie.Cloth))
                {
                    int n = r.Line.Pieces;
                    V3 da = Knot(r.A) is { } ka ? ka - p[0] : default;
                    V3 db = Knot(r.B) is { } kb ? kb - p[n] : default;
                    if (da.Dot(da) > 1e-10 || db.Dot(db) > 1e-10)
                        for (int i = 0; i <= n; i++) { double q = (double)i / n; p[i] += da * (1 - q) + db * q; }
                }
                double near = System.Math.Min((p[0] - Rope.Of(cam)).Length, System.Math.Min((p[^1] - Rope.Of(cam)).Length, (r.Line.PointAt(r.Length / 2) - Rope.Of(cam)).Length));
                if (near - r.Length > view) continue;
                if (!shadow) Build(r, t, near);
                if (t.Mesh == null || t.Mesh.Disposed) continue;
                bool rungs = t.Rungs is { Disposed: false };
                Mat4f.Identity(model); Mat4f.Translate(model, model, (float)(t.From.X - cam.X), (float)(t.From.Y - cam.Y), (float)(t.From.Z - cam.Z));
                if (shadow)
                {
                    if (dark == null)
                    {
                        before = render.CurrentActiveShader; before?.Stop();
                        dark = capi.Shader.GetProgram(render.UseSSBOs ? (int)EnumShaderProgram.Chunkshadowmap_NoSSBOs : (int)EnumShaderProgram.Chunkshadowmap);
                        dark.Use(); dark.Uniform("origin", 0f, 0f, 0f);
                        both = Mat4f.Mul(new float[16], (float[])render.CurrentProjectionMatrix.Clone(), render.CurrentModelviewMatrix);
                        dark.BindTexture2D("tex2d", Skin(r.Spec.Texture).atlasTextureId, 0);
                    }
                    dark.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, both, model));
                    render.RenderMesh(t.Mesh);
                    if (rungs) { dark.BindTexture2D("tex2d", Skin(Wood).atlasTextureId, 0); render.RenderMesh(t.Rungs); dark.BindTexture2D("tex2d", Skin(r.Spec.Texture).atlasTextureId, 0); }
                    if (t.Iron is { Disposed: false }) { dark.BindTexture2D("tex2d", Skin(Iron).atlasTextureId, 0); render.RenderMesh(t.Iron); dark.BindTexture2D("tex2d", Skin(r.Spec.Texture).atlasTextureId, 0); }
                    continue;
                }
                // One start for all of them. From rope to rope only the place, the light and the texture change.
                if (prog == null)
                {
                    prog = render.PreparedStandardShader((int)t.LitAt.X, (int)t.LitAt.Y, (int)t.LitAt.Z);
                    prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix; prog.AlphaTest = .05f; prog.TempGlowMode = 0; prog.RgbaGlowIn = new Vec4f(); prog.SsaoAttn = 0;
                }
                if (t.Light != null) prog.RgbaLightIn = t.Light; prog.ModelMatrix = model; int skin = Skin(r.Spec.Texture).atlasTextureId; if (skin != sheet) prog.Tex2D = sheet = skin;
                render.RenderMesh(t.Mesh);
                // Wood and rope may lie on different sheets of the game's textures, and one shape can only be drawn from one.
                if (rungs) { int wood = Skin(Wood).atlasTextureId; if (wood != sheet) prog.Tex2D = sheet = wood; render.RenderMesh(t.Rungs); }
                if (t.Iron is { Disposed: false }) { int iron = Skin(Iron).atlasTextureId; if (iron != sheet) prog.Tex2D = sheet = iron; render.RenderMesh(t.Iron); }
            }
            prog?.Stop();
            if (dark != null) { dark.Stop(); before?.Use(); }
            render.GlEnableCullFace();
        }

        readonly List<(V3 At, double W)> way = new();

        // ------------------------------------------------------------ over edges

        RopeWay.Bend?[] bends = System.Array.Empty<RopeWay.Bend?>();
        readonly List<RopeWall> beside = new(); readonly List<SubGridBody> hulls = new(); readonly BlockPos landAt = new(0), landBy = new(0);

        /// <summary>Where the rope goes round the edge of a block, or over the rail of a ship, between two of its points. Asked only when its shape has changed, and only about what the rope itself touches.</summary>
        void Bends(V3[] p)
        {
            if (bends.Length < p.Length) bends = new RopeWay.Bend?[p.Length]; System.Array.Clear(bends); var ba = capi.World.BlockAccessor; const double thick = RopeLine.Thick;
            V3 lo = p[0], hi = p[0]; foreach (var q in p) (lo, hi) = (new V3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z)), new V3(System.Math.Max(hi.X, q.X), System.Math.Max(hi.Y, q.Y), System.Math.Max(hi.Z, q.Z)));
            hulls.Clear(); var mid = (lo + hi) * .5; double reach = (hi - lo).Length * .5 + 1;
            foreach (var b in Reg.Bodies.Values) if (b.BlockCount > 0 && Rope.Of(b.Position) - mid is var off && off.Dot(off) < (b.BoundingRadius + reach) * (b.BoundingRadius + reach)) hulls.Add(b);
            for (int i = 0; i < p.Length - 1; i++)
            {
                V3 a = p[i], c = p[i + 1]; if ((c - a).Length > 3) continue;
                (V3, V3) Around(V3 u, V3 v) => (new V3(System.Math.Min(u.X, v.X) - thick, System.Math.Min(u.Y, v.Y) - thick, System.Math.Min(u.Z, v.Z) - thick), new V3(System.Math.Max(u.X, v.X) + thick, System.Math.Max(u.Y, v.Y) + thick, System.Math.Max(u.Z, v.Z) + thick));
                var (from, to) = Around(a, c); beside.Clear();
                // High above everything there is nothing to ask about. A fence lets the rain through, so a little below still counts.
                int over = System.Math.Max(ba.GetRainMapHeightAt((int)System.Math.Floor(a.X), (int)System.Math.Floor(a.Z)), ba.GetRainMapHeightAt((int)System.Math.Floor(c.X), (int)System.Math.Floor(c.Z)));
                if (over >= from.Y - 3) ClothView.Solids(ba, landAt, landBy, from, to, beside);
                if (RopeLine.Round(a, c, beside, out var bend)) { bends[i] = bend; continue; }
                foreach (var b in hulls)
                {
                    V3 In(V3 v) => Rope.Of(b.WorldToLocal(new Vec3d(v.X, v.Y, v.Z))); V3 Out(V3 v) => Rope.Of(b.LocalToWorld(new Vec3d(v.X, v.Y, v.Z)));
                    V3 la = In(a), lc = In(c); (from, to) = Around(la, lc); beside.Clear(); RopeYard.Skin(b, default, from, to, beside);
                    if (RopeLine.Round(la, lc, beside, out bend)) { bends[i] = new RopeWay.Bend(Out(bend.Edge), Out(bend.Last)); break; }
                }
            }
        }

        void Build(Rope r, Track t, double near)
        {
            var p = r.Line.P; int fine = near < 14 ? 3 : near < 45 ? 2 : 1;
            int turnsKey = r.A.Turns | (r.B.Turns << 4) | (r.GuideList.Count << 8);
            for (int gi = 0; gi < r.GuideList.Count; gi++) turnsKey = (turnsKey * 31) ^ r.GuideList[gi].Turns;
            bool same = t.Drawn != null && t.Drawn.Length == p.Length && t.Fine == fine && t.Full == r.Full && t.Note == r.Note && t.TurnsKey == turnsKey;
            // It is drawn from its own beginning. So a rope on a ship that only flies along stays as it is, and just a change of its shape has it drawn anew. From afar a small one does not show.
            double off = near < 14 ? .001 : near < 45 ? .004 : .012; off *= off; for (int i = 1; same && i < p.Length; i++) { var d = p[i] - p[0] - (t.Drawn[i] - t.Drawn[0]); same = d.Dot(d) < off; }
            double now = capi.ElapsedMilliseconds / 1000.0;
            bool relit = now - t.Lit > .7;
            if (same && !relit) { t.From = p[0]; return; }
            if (relit) { t.Lit = now + (r.Id.GetHashCode() & 15) * .01; Shine(t, p); t.Light = capi.World.BlockAccessor.GetLightRGBs((int)t.LitAt.X, (int)t.LitAt.Y, (int)t.LitAt.Z); }
            t.Drawn = (V3[])p.Clone(); t.Fine = fine; t.TurnsKey = turnsKey; t.From = p[0]; t.Full = r.Full; t.Note = r.Note;
            mesh.Clear();
            if (relit || t.HookA?.Of != r.A || t.HookB?.Of != r.B) (t.HookA, t.HookB) = (HookFor(r.A, t.HookA), HookFor(r.B, t.HookB));
            var skin = Skin(r.Spec.Texture); int sides = fine == 3 ? 6 : fine == 2 ? 4 : 3; double w = r.Spec.Thickness / 2;
            // Far away nobody sees the corner of a block, and over pulleys a rope has a point at each of them.
            bool bent = fine > 1 && !r.Spec.Straight && r.GuideList.Count == 0; if (bent) Bends(p); RopeWay.Draw(p, bent ? bends : null, r.Spec.Straight ? 1 : fine, way);
            if (r.Spec.Straight && r.Length > (p[^1] - p[0]).Length + .02 && fine > 1)
            {
                // Slack: it hangs down as far as it is too long.
                double d = (p[^1] - p[0]).Length, sag = System.Math.Sqrt(.375 * System.Math.Max(d, .3) * (r.Length - d)); way.Clear();
                for (int k = 0; k <= 8; k++) { double s = k / 8.0; way.Add((p[0] + (p[^1] - p[0]) * s - new V3(0, 4 * sag * s * (1 - s), 0), s * (p.Length - 1))); }
            }
            // Close by, whatever is tied to something solid hangs in a small iron hook.
            bool ladder = r.Spec.Grip == RopeGrip.Ladder, hooked = fine > 1 && r.Length > .7; var iron = Skin(Iron); bool apart = iron.atlasTextureId != skin.atlasTextureId;
            var (ha, hb) = hooked ? (Hang(t.HookA, r, way, true, w), Hang(t.HookB, r, way, false, w)) : (null, null);
            bool hookEndA = HasHookTag(r.Note, false), hookEndB = HasHookTag(r.Note, true);
            bool needIron = apart || t.Iron != null || hookEndA || hookEndB;
            if (!apart) Irons();
            if (ladder) Ladder(r, t, skin, w, sides);
            else if (r.Spec.Chain) Links(t, way, skin, w);
            else Tube(t, way, skin, w, sides, new V3());
            if (fine > 1 && !r.Spec.Chain && r.Spec.Grip != RopeGrip.Ladder)
            {
                // Knots, capstan wraps, and what is left of it, coiled up where it ends.
                if (ha is { } a) Eye(t, skin, a, 0, w); else if (r.A.Tie is RopeTie.World or RopeTie.Body) Knob(t, skin, p[0], p[1], w, 0);
                if (hb is { } b) Eye(t, skin, b, p.Length - 1, w); else if (r.B.Tie is RopeTie.World or RopeTie.Body) Knob(t, skin, p[^1], p[^2], w, p.Length - 1);
                if (r.A.Turns > 0) Coil(t, skin, p[0], w, r.A.Turns, true);
                if (r.B.Turns > 0) Coil(t, skin, p[^1], w, r.B.Turns, true);
                for (int gi = 0; gi < r.GuideList.Count; gi++)
                    if (r.GuideList[gi].Turns > 0 && Knot(r.GuideList[gi].At) is { } gp)
                        Coil(t, skin, gp, w, r.GuideList[gi].Turns, true);
                if (r.Full - r.Length > .7 && r.B.Tie != RopeTie.Hand) Coil(t, skin, p[^1], w, System.Math.Min(6, 1 + (int)((r.Full - r.Length) / 4)), r.B.Tie != RopeTie.Loose);
            }
            if (ladder) Upload(ref t.Rungs, ref t.RungRoom, ref t.RungRoomI); else Upload(ref t.Mesh, ref t.Room, ref t.RoomI);
            if (needIron) { mesh.Clear(); if (apart) Irons(); if (hookEndA) HangingHook(t, iron, p[0], p.Length > 1 ? p[1] - p[0] : new V3(0, 1, 0), 0, w); if (hookEndB) HangingHook(t, iron, p[^1], p.Length > 1 ? p[^2] - p[^1] : new V3(0, 1, 0), p.Length - 1, w); Upload(ref t.Iron, ref t.IronRoom, ref t.IronRoomI); }

            void Irons()
            {
                foreach (var (h, e) in new[] { (ha, 0.0), (hb, p.Length - 1.0) })
                {
                    if (h is not { } k) continue;
                    if (!ladder) { Fitting(t, iron, k, new V3(), e, w); continue; }
                    var side = Across(r); side -= k.Out * side.Dot(k.Out); if (side.Length < .2) continue; side *= .21 / side.Length; Fitting(t, iron, k, side, e, w); Fitting(t, iron, k, side * -1, e, w);
                }
            }
        }
        const string Wood = "game:block/wood/debarked/oak", Iron = "game:block/metal/plate/iron";

        // ------------------------------------------------------------ hooks

        /// <summary>The spot on a block a rope is tied to, in the space its knot is measured in: on which face, and which way that looks. Without a face there is no hook.</summary>
        internal sealed class Hook { public RopeEnd Of; public bool There; public Vec3d Foot, Out; public bool? Bend; }
        /// <summary>The same as it stands in the world right now. Under is where the eye of the rope lies in it, Pull the way the rope leaves.</summary>
        readonly record struct Hung(V3 Foot, V3 Out, V3 Along, V3 Under, V3 Pull, bool Bend, V3 Down);
        /// <summary>How far from the wood a knot lies, as the mods tie it.</summary>
        const double Off = .08;

        static double Wire(double w) => System.Math.Clamp(w * .5, .014, .024);
        static double Round(double w) => Wire(w) * 1.1 + w * .7 + .022;

        Hook HookFor(RopeEnd e, Hook before)
        {
            var none = new Hook { Of = e, Bend = before?.Of == e ? before.Bend : null }; if (e.Tie is not (RopeTie.World or RopeTie.Body) || e.Cell == null) return none;
            var ba = capi.World.BlockAccessor; var pos = e.Cell; Block block;
            if (e.Tie == RopeTie.World) block = ba.GetBlock(pos);
            else
            {
                if (!Reg.Bodies.TryGetValue(e.BodyId, out var body)) return none;
                pos = body.Berth == 0 ? null : Berths.Pos(body.Berth, e.Cell.X, e.Cell.Y, e.Cell.Z); block = pos == null ? null : ba.GetBlock(pos);
                if (block == null || block.Id == 0) { pos = null; block = body.GetBlockCode(e.Cell.X, e.Cell.Y, e.Cell.Z) is { } code ? capi.World.GetBlock(new AssetLocation(code)) : null; }
            }
            // Cloth is knotted, and a drum has its own way of holding a rope.
            if (block == null || block.Id == 0 || block.Attributes is { } a && (a["atlasCloth"].AsBool() || !a["atlasHook"].AsBool(true))) return none;
            var at = new[] { e.At.X - e.Cell.X, e.At.Y - e.Cell.Y, e.At.Z - e.Cell.Z }; double best = .06;
            foreach (var box in (pos == null ? block.SelectionBoxes : block.GetSelectionBoxes(ba, pos)) ?? System.Array.Empty<Cuboidf>())
            {
                double[] low = { box.X1, box.Y1, box.Z1 }, high = { box.X2, box.Y2, box.Z2 };
                for (int i = 0; i < 3; i++)
                {
                    int j = (i + 1) % 3, k = (i + 2) % 3; if (at[j] < low[j] - .02 || at[j] > high[j] + .02 || at[k] < low[k] - .02 || at[k] > high[k] + .02) continue;
                    foreach (int sign in new[] { 1, -1 })
                    {
                        double gap = sign > 0 ? at[i] - high[i] : low[i] - at[i], wrong = System.Math.Abs(gap - Off / 2); if (wrong >= best) continue;
                        best = wrong; var n = new double[3]; n[i] = sign; (none.There, none.Out, none.Foot) = (true, new Vec3d(n[0], n[1], n[2]), new Vec3d(e.At.X - n[0] * gap, e.At.Y - n[1] * gap, e.At.Z - n[2] * gap));
                    }
                }
            }
            return none;
        }

        /// <summary>Hangs an end of the line into its hook: it then begins behind its eye.</summary>
        Hung? Hang(Hook h, Rope r, List<(V3 At, double W)> line, bool first, double w)
        {
            if (h is not { There: true }) return null;
            V3 foot = Rope.Of(h.Foot), up = Rope.Of(h.Out), one = System.Math.Abs(h.Out.Y) > .5 ? new V3(1, 0, 0) : new V3(-h.Out.Z, 0, h.Out.X), two = System.Math.Abs(h.Out.Y) > .5 ? new V3(0, 0, 1) : new V3(0, 1, 0);
            if (h.Of.Tie == RopeTie.Body) { if (!Reg.Bodies.TryGetValue(h.Of.BodyId, out var b)) return null; V3 Turned(V3 v) => Rope.Of(b.DirectionToWorld(Rope.Of(v))); (foot, up, one, two) = (Rope.Of(b.LocalToWorld(h.Foot)), Turned(up), Turned(one), Turned(two)); }
            var under = foot + up * (Off - w * .7); int at = first ? 0 : line.Count - 1, step = first ? 1 : -1; double back = 2 * Loop(w) + .03;
            var pull = default(V3); for (int i = at; i >= 0 && i < line.Count; i += step) { pull = line[i].At - under; if (pull.Length > .3) break; }
            if (pull.Length < .1) return null; pull *= 1 / pull.Length;
            double low = pull.Dot(up); bool bend = h.Bend switch { null => low < .55, true => low < .7, _ => low < .4 }; h.Bend = bend; var down = pull - up * low; var along = one;
            if (down.Length > .05) down *= 1 / down.Length; else down = two;
            // Over an edge it first lies along the wood.
            void Lift(double least) { double q = pull.Dot(up); if (q < least) { pull += up * (least - q); pull *= 1 / System.Math.Max(1e-6, pull.Length); } }
            if (bend) { under = foot + up * System.Math.Max(Off, Round(w) + Wire(w)) + down * (Round(w) - Wire(w) - w * .7); along = up; Lift(0); }
            else { Lift(.1); along = System.Math.Abs(pull.Dot(one)) > .8 ? two : one; }
            if (!r.Spec.Chain && r.Spec.Grip != RopeGrip.Ladder)
            {
                double weight = line[at].W; while (line.Count > 2 && (line[first ? 0 : line.Count - 1].At - under).Length < back + .04) line.RemoveAt(first ? 0 : line.Count - 1);
                if (first) line.Insert(0, (under + pull * back, weight)); else line.Add((under + pull * back, weight));
            }
            return new Hung(foot, up, along, under, pull, bend, down);
        }
        static double Loop(double w) => .03 + w * .8;

        /// <summary>A plate on the wood and an open hook on it.</summary>
        void Fitting(Track t, TextureAtlasPosition iron, Hung h, V3 shift, double e, double w)
        {
            double wire = Wire(w), round = Round(w), high = Off + wire - round; var foot = h.Foot + shift; int arc = t.Fine == 3 ? 6 : 3;
            var length = h.Bend ? h.Down : h.Along; Plate(t, iron, foot + h.Out * .006, length * (round + wire * 2.2), h.Out.Cross(length) * (wire * 3), h.Out * .008, e);
            if (h.Bend)
            {
                // Out of the wood, down round the bend, and up again to the tip.
                var mid = foot + h.Out * System.Math.Max(Off, round + wire); bit.Clear(); bit.Add((foot, e));
                for (int i = 0; i <= arc; i++) { double a = System.Math.PI * i / arc; bit.Add((mid - h.Out * (round * System.Math.Cos(a)) + h.Down * (round * System.Math.Sin(a)), e)); }
                bit.Add((mid + h.Out * (round * 1.2) - h.Down * (round * .9), e)); Tube(t, bit, iron, wire, t.Fine == 3 ? 5 : 3, new V3()); return;
            }
            bit.Clear(); bit.Add((foot - h.Along * round, e));
            for (int i = 0; i <= arc; i++) { double a = System.Math.PI * i / arc; bit.Add((foot + h.Along * (-round * System.Math.Cos(a)) + h.Out * (high + round * System.Math.Sin(a)), e)); }
            bit.Add((foot + h.Along * (round * 1.25) + h.Out * (high * .35), e));                      // the tip stands off a little, or no rope would go in
            Tube(t, bit, iron, wire, t.Fine == 3 ? 5 : 3, new V3());
        }

        /// <summary>The end of a rope: laid round the iron, and bound to itself.</summary>
        void Eye(Track t, TextureAtlasPosition skin, Hung h, double e, double w)
        {
            double round = Loop(w); var flat = h.Along - h.Pull * h.Along.Dot(h.Pull); flat *= 1 / System.Math.Max(1e-6, flat.Length); var side = flat.Cross(h.Pull); var mid = h.Under + h.Pull * round;
            if (t.Fine == 3) { bit.Clear(); for (int i = 0; i <= 8; i++) { double a = System.Math.PI * i / 4; bit.Add((mid + h.Pull * (round * System.Math.Cos(a)) + side * (round * .8 * System.Math.Sin(a)), e)); } Tube(t, bit, skin, w * .7, 4, new V3()); }
            var end = h.Under + h.Pull * (2 * round); bit.Clear(); foreach (var s in new[] { -.02, .03, .08, .11 }) bit.Add((end + h.Pull * s, e)); Tube(t, bit, skin, w * 1.4, 6, new V3());
        }

        static bool HasHookTag(string note, bool endB)
        {
            if (string.IsNullOrEmpty(note)) return false;
            string tok = endB ? "hookB" : "hookA";
            int idx = note.IndexOf(tok, StringComparison.Ordinal);
            if (idx < 0) return false;
            bool leftOk = idx == 0 || note[idx - 1] == ';';
            int after = idx + tok.Length;
            bool rightOk = after == note.Length || note[after] == ';';
            return leftOk && rightOk;
        }

        /// <summary>A forged iron cargo J-hook hanging from the free end of a hoist rope.</summary>
        void HangingHook(Track t, TextureAtlasPosition iron, V3 at, V3 towardRope, double e, double w)
        {
            var up = towardRope.Length > 1e-4 ? towardRope * (1.0 / towardRope.Length) : new V3(0, 1, 0);
            var side = System.Math.Abs(up.Y) < 0.9 ? up.Cross(new V3(0, 1, 0)) : new V3(1, 0, 0);
            side *= 1.0 / System.Math.Max(1e-6, side.Length);
            double wire = System.Math.Max(0.022, w * 0.75);
            double rad = 0.085;
            // Shank from rope eye down into the curved J-hook bowl so sling legs nest cleanly at `at`.
            bit.Clear();
            bit.Add((at + up * 0.14, e));
            bit.Add((at + up * 0.04, e));
            int arc = t.Fine == 3 ? 6 : 4;
            var center = at - up * 0.03 + side * rad;
            for (int i = 0; i <= arc; i++)
            {
                double a = System.Math.PI * (1.0 + (double)i / arc * 1.15);
                bit.Add((center + side * (rad * System.Math.Cos(a)) + up * (rad * System.Math.Sin(a)), e));
            }
            Tube(t, bit, iron, wire, t.Fine == 3 ? 5 : 3, new V3());
        }

        void Plate(Track t, TextureAtlasPosition skin, V3 mid, V3 a, V3 b, V3 c, double e)
        {
            byte light = Light(t, e); int rgba = light | light << 8 | light << 16 | 255 << 24;
            void Side(V3 at, V3 u, V3 v)
            {
                var n = at * (1 / System.Math.Max(1e-9, at.Length)); int flags = VertexFlags.PackNormal(n.X, n.Y, n.Z), i = mesh.VerticesCount;
                for (int k = 0; k < 4; k++) { double x = k is 1 or 2 ? 1 : -1, y = k > 1 ? 1 : -1; var q = mid + at + u * x + v * y - t.From; mesh.AddVertexWithFlags((float)q.X, (float)q.Y, (float)q.Z, x < 0 ? skin.x1 : (skin.x1 + skin.x2) / 2, y < 0 ? skin.y1 : (skin.y1 * 3 + skin.y2) / 4, rgba, flags); }
                mesh.AddIndices(i, i + 1, i + 2, i, i + 2, i + 3);
            }
            Side(c, a, b); Side(a, b, c); Side(a * -1, b, c); Side(b, a, c); Side(b * -1, a, c);
        }

        V3 Across(Rope r)
        {
            // It keeps facing the way it was hung up, and leans with the rope.
            double yaw = r.A.Tie is RopeTie.World or RopeTie.Body ? r.A.Facing : r.B.Facing; var across = new V3(System.Math.Cos(yaw), 0, -System.Math.Sin(yaw)); var e = r.A.Tie == RopeTie.Body ? r.A : r.B;
            return e.Tie == RopeTie.Body && Reg.Bodies.TryGetValue(e.BodyId, out var b) ? Rope.Of(b.DirectionToWorld(Rope.Of(across))) : across;
        }

        void Shine(Track t, V3[] p)
        {
            var ba = capi.World.BlockAccessor; float day = capi.World.Calendar.GetDayLightStrength(p[0].X, p[0].Z), best = -1;
            t.Bright = new float[p.Length]; int top = ba.MapSizeY - 1;
            for (int i = 0; i < p.Length; i++)
            {
                int x = (int)System.Math.Floor(p[i].X), y = System.Math.Clamp((int)System.Math.Floor(p[i].Y), 1, top), z = (int)System.Math.Floor(p[i].Z);
                float b = 0; V3 lit = default;
                // The end of it sits in the block it is tied to, and in there it is dark.
                foreach (var (dx, dy, dz) in around) { var l = ba.GetLightRGBs(x + dx, System.Math.Min(top, y + dy), z + dz); float v = System.Math.Max(l.A * day, System.Math.Max(l.R, System.Math.Max(l.G, l.B))); if (v > b) (b, lit) = (v, new V3(x + dx, System.Math.Min(top, y + dy), z + dz)); }
                t.Bright[i] = b; if (b > best) (best, t.LitAt) = (b, lit);
            }
            for (int i = 0; i < p.Length; i++) t.Bright[i] = best > .001f ? t.Bright[i] / best : 1;
        }
        static readonly (int, int, int)[] around = { (0, 0, 0), (0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1) };

        static byte Light(Track t, double w) { int i = System.Math.Clamp((int)w, 0, t.Bright.Length - 1), j = System.Math.Min(i + 1, t.Bright.Length - 1); return (byte)(255 * (t.Bright[i] + (t.Bright[j] - t.Bright[i]) * (float)(w - i))); }

        /// <summary>A round line through these points. Its cross-section is carried along without twisting.</summary>
        void Tube(Track t, List<(V3 At, double W)> line, TextureAtlasPosition skin, double w, int sides, V3 shift, V3[] shifts = null)
        {
            if (line.Count < 2) return;
            V3 u = default; float du = skin.x2 - skin.x1, dv = skin.y2 - skin.y1;
            for (int i = 0; i < line.Count; i++)
            {
                V3 At(int k) => line[k].At + (shifts == null ? shift : shifts[k]);
                var here = At(i); var d = At(System.Math.Min(line.Count - 1, i + 1)) - At(System.Math.Max(0, i - 1)); d *= 1 / System.Math.Max(1e-9, d.Length);
                if (i == 0) u = System.Math.Abs(d.Y) < .9 ? d.Cross(new V3(0, 1, 0)) : d.Cross(new V3(1, 0, 0));
                u -= d * u.Dot(d); u *= 1 / System.Math.Max(1e-9, u.Length); var v = d.Cross(u);
                byte light = Light(t, line[i].W);
                // Two rings where they meet, so that each stretch shows its own piece of the texture.
                for (int copy = i == 0 ? 1 : 0; copy < (i == line.Count - 1 ? 1 : 2); copy++)
                {
                    int part = (i - 1 + copy) & 3; double q = (part + (copy == 0 ? 1 : 0)) / 4.0;
                    for (int k = 0; k <= sides; k++)
                    {
                        double a = 2 * System.Math.PI * k / sides; var n = u * System.Math.Cos(a) + v * System.Math.Sin(a); var at = here + n * w - t.From;
                        int flags = VertexFlags.PackNormal(n.X, n.Y, n.Z);
                        mesh.AddVertexWithFlags((float)at.X, (float)at.Y, (float)at.Z, skin.x1 + du * (float)(k / (double)sides), skin.y1 + dv * (float)q, light | light << 8 | light << 16 | 255 << 24, flags);
                    }
                }
            }
            int first = mesh.VerticesCount - (line.Count - 1) * 2 * (sides + 1);
            for (int i = 0; i < line.Count - 1; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = first + i * 2 * (sides + 1) + k, b = a + sides + 1;
                    mesh.AddIndices(a, b, a + 1, a + 1, b, b + 1);
                }
        }

        /// <summary>Two flat strips of links, crossed, one half a link further on.</summary>
        void Links(Track t, List<(V3 At, double W)> line, TextureAtlasPosition skin, double w)
        {
            V3 u = default; int n = line.Count - 1; float du = skin.x2 - skin.x1, dv = skin.y2 - skin.y1;
            for (int i = 0; i <= n; i++)
            {
                var here = line[i].At; var d = line[System.Math.Min(n, i + 1)].At - line[System.Math.Max(0, i - 1)].At; d *= 1 / System.Math.Max(1e-9, d.Length);
                if (i == 0) u = System.Math.Abs(d.Y) < .9 ? d.Cross(new V3(0, 1, 0)) : d.Cross(new V3(1, 0, 0));
                u -= d * u.Dot(d); u *= 1 / System.Math.Max(1e-9, u.Length); var v = d.Cross(u); byte light = Light(t, line[i].W);
                for (int copy = i == 0 ? 1 : 0; copy < (i == n ? 1 : 2); copy++)
                    for (int strip = 0; strip < 2; strip++)
                    {
                        var side = strip == 0 ? u : v; var along = strip == 0 ? new V3() : d * .06; int flags = VertexFlags.PackNormal((strip == 0 ? v : u).X, (strip == 0 ? v : u).Y, (strip == 0 ? v : u).Z);
                        for (int k = -1; k <= 1; k += 2)
                        {
                            var at = here + along + side * (w * k) - t.From;
                            mesh.AddVertexWithFlags((float)at.X, (float)at.Y, (float)at.Z, k < 0 ? skin.x1 : skin.x1 + du, copy == 0 ? skin.y1 + dv : skin.y1, light | light << 8 | light << 16 | 255 << 24, flags);
                        }
                    }
            }
            int first = mesh.VerticesCount - n * 8;
            for (int i = 0; i < n; i++) for (int strip = 0; strip < 2; strip++) { int a = first + i * 8 + strip * 2, b = a + 4; mesh.AddIndices(a, a + 1, b, a + 1, b + 1, b); }
        }

        readonly List<(V3, double)> bit = new();

        void Knob(Track t, TextureAtlasPosition skin, V3 at, V3 to, double w, double e)
        {
            var d = to - at; double l = d.Length; if (l < 1e-6) return; d *= 1 / l;
            bit.Clear(); foreach (var s in new[] { -.05, .01, .07, .13 }) bit.Add((at + d * s, e));
            Tube(t, bit, skin, w * 1.9, 6, new V3());
        }

        void Coil(Track t, TextureAtlasPosition skin, V3 at, double w, int rings, bool hangs)
        {
            bit.Clear(); double e = t.Bright.Length - 1;
            for (int i = 0; i <= rings * 8; i++)
            {
                double a = i * System.Math.PI / 4, up = (double)i / 8 * w * 1.7;
                bit.Add(hangs ? (at + new V3(System.Math.Cos(a) * .07 + up - rings * w * .8, -.2 + System.Math.Sin(a) * .2, System.Math.Cos(a) * .14), e) : (at + new V3(System.Math.Cos(a) * .24, up, System.Math.Sin(a) * .24), e));
            }
            Tube(t, bit, skin, w, 5, new V3());
        }

        readonly List<(int I, double F)> rungs = new();
        void Ladder(Rope r, Track t, TextureAtlasPosition skin, double w, int sides)
        {
            var across = Across(r); var left = new V3[way.Count]; var right = new V3[way.Count];
            for (int i = 0; i < way.Count; i++)
            {
                var d = way[System.Math.Min(way.Count - 1, i + 1)].At - way[System.Math.Max(0, i - 1)].At; d *= 1 / System.Math.Max(1e-9, d.Length);
                var s = across - d * across.Dot(d); if (s.Length < .2) s = d.Cross(new V3(0, 1, 0)); s *= .21 / System.Math.Max(1e-9, s.Length); left[i] = s; right[i] = s * -1;
            }
            Tube(t, way, skin, w, sides, default, left); Tube(t, way, skin, w, sides, default, right);
            Upload(ref t.Mesh, ref t.Room, ref t.RoomI); mesh.Clear();
            var wood = Skin(Wood); double each = .32, len = r.Length;
            if (t.Fine == 1) each = .64;
            RopeWay.Even(way, len, each * .7, each, rungs);
            foreach (var (i, f) in rungs)
            {
                var c = way[i].At + (way[i + 1].At - way[i].At) * f; var l = left[i] + (left[i + 1] - left[i]) * f; double at = way[i].W + (way[i + 1].W - way[i].W) * f;
                bit.Clear(); bit.Add((c + l * 1.18, at)); bit.Add((c - l * 1.18, at));
                Tube(t, bit, wood, .024, t.Fine == 1 ? 3 : 4, new V3());
            }
        }

        void Upload(ref MeshRef on, ref int room, ref int roomI)
        {
            if (mesh.VerticesCount == 0) { on?.Dispose(); on = null; return; }
            if (on == null || on.Disposed || mesh.VerticesCount > room || mesh.IndicesCount > roomI)
            {
                on?.Dispose();
                room = mesh.VerticesCount * 5 / 4 + 32; roomI = mesh.IndicesCount * 5 / 4 + 96;
                // Not AllocateEmptyMesh: where the game draws the land from SSBOs, that makes a piece of land, which no other shader can draw.
                on = capi.Render.UploadMesh(new MeshData(room, roomI, false, true, true, true) { VerticesCount = room, IndicesCount = roomI, XyzStatic = false, UvStatic = false, RgbaStatic = false, FlagsStatic = false, IndicesStatic = false });
            }
            capi.Render.UpdateMesh(on, mesh);
        }

        public void Dispose()
        {
            foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.UnregisterRenderer(this, s);
            foreach (var t in tracks.Values) t.Drop();
            tracks.Clear(); creak?.Dispose(); RopeHands.Client.Clear();
        }
    }
}
