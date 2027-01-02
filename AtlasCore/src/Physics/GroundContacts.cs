using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// What holds a body up, stops it at walls and ceilings and lets it bump others away. Every outer corner that touches something solid
    /// is pushed back just enough not to go in, and rubs with up to half of that push (wood on earth). Bodies therefore come to rest flat,
    /// tip over an edge, slide to a stop, swing round when only their bow hits, and hand their momentum on, all by themselves.
    /// </summary>
    internal static class GroundContacts
    {
        const double Friction = 0.5;
        const double RollFriction = 0.03;
        const double SnowRoll = 0.15;
        const double BrakeFriction = 0.55;
        const double LateralTireGrip = 0.70;
        /// <summary>A tree digs its twigs into the ground, and stays on a slope where a smooth hull would slide.</summary>
        const double Twigs = 0.65;
        internal static System.Action<string> Trace;
        struct Contact { public V3 R, Ro, N; public double Depth, Push, Kn, Kt; public V3 Rub; public SubGridBody On; public int SurfaceId; public byte RollAxis; public byte SurfaceKind; public double SurfaceMu; public V3 Goes; public Span Deck; public double U, Side; }

        /// <summary>Is this place inside a block that is filled up to its top, and not far below that? Then what stands on it matters as well.</summary>
        static bool Covered(Cuboidf[] boxes, double x, double y, double z)
        {
            if (y > .7) foreach (var b in boxes) if (b != null && b.Y2 > .99 && x >= b.X1 && x <= b.X2 && y >= b.Y1 && z >= b.Z1 && z <= b.Z2) return true;
            return false;
        }
        /// <summary>Is the way out of what stands on the ground shorter than that out of the ground itself? Sideways it only counts from the top of the ground on, so what lies below that comes on top. Else a thin wall on a block would lead a corner on through itself, into the block.</summary>
        static bool Shorter(V3 n, double d, double under, double than) => d + (n.Y > .5 ? 0 : under) < than - 1e-6;
        /// <summary>Is it no more than a step up from here to the top of this block?</summary>
        internal static bool Sill(Cuboidf[] boxes, double y, double most) { double top = 0; foreach (var b in boxes) if (b != null) top = System.Math.Max(top, b.Y2); return top - y < most; }

        /// <summary>What a wheel gets over: half a block, and the snow that lies on it.</summary>
        internal const double Kerb = .65;
        /// <summary>From here on a wheel that runs against an edge strikes it, in blocks a second. Below that it rolls up.</summary>
        const double Blow = 3;
        /// <summary>From how far away it begins to go up.</summary>
        const double Ahead = 1;
        [System.ThreadStatic] static (double From, double Up)[] edgesOf;
        /// <summary>How high the land is filled here inside this block, measured from its underside.</summary>
        internal static double Filled(Cuboidf[] boxes, double x, double z) { double top = 0; foreach (var b in boxes) if (b != null && x >= b.X1 && x <= b.X2 && z >= b.Z1 && z <= b.Z2) top = System.Math.Max(top, b.Y2); return top; }

        const byte SurfGround = 0, SurfRoad = 1, SurfSnow = 2, SurfIce = 3;

        /// <summary>Friction scale and terrain class for underfoot contacts: detects ice, snow (including thin snow layers above soil), and paved roads.</summary>
        static void ClassifySurface(Block b, IBlockAccessor ba, BlockPos snowProbe, int wx, int y, int wz, out double mu, out byte kind)
        {
            if (b == null || b.Id == 0) { mu = 1.0; kind = SurfGround; return; }
            if (b.BlockMaterial == EnumBlockMaterial.Ice) { mu = 0.20; kind = SurfIce; return; }
            if (b.BlockMaterial == EnumBlockMaterial.Snow || b.snowLevel > 0.05f) { mu = 0.65; kind = SurfSnow; return; }
            if (y + 1 < ba.MapSizeY)
            {
                snowProbe.Set(wx, y + 1, wz);
                var above = ba.GetBlock(snowProbe, BlockLayersAccess.MostSolid);
                if (above != null && (above.BlockMaterial == EnumBlockMaterial.Snow || above.snowLevel > 0.05f))
                {
                    mu = 0.65; kind = SurfSnow; return;
                }
            }
            if (b.WalkSpeedMultiplier > 1.05f) { mu = 0.55; kind = SurfRoad; return; }
            mu = 1.0; kind = SurfGround;
        }

        /// <summary>A body as the sums need it: how it moves, and how it gives way when it is pushed.</summary>
        sealed class Moving
        {
            public readonly SubGridBody Body; public V3 V, W; readonly double give, up, turns; public double Up => up; public readonly bool Fixed; readonly M3 turn; readonly double[] inv; readonly Axle axle; readonly V3 along, arm; readonly double ease;
            /// <param name="laden">How many times its own weight it stands there with. What lies on it goes up, down and over with it. Sideways it has to be dragged along by friction.</param>
            public Moving(SubGridBody b, double laden = 1) { Body = b; V = Rope.Of(b.LinearVelocity); W = Rope.Of(b.AngularVelocity); Fixed = b.IsAnchored || b.Axle != null; give = 1 / b.Moves; up = give / laden; turns = 1 / laden; turn = b.Turn; inv = b.InverseInertia;
                if ((axle = b.Axle) != null) (along, arm, ease) = (Rope.Of(axle.Along), Rope.Of(b.Position - axle.At), 1 / axle.Inertia(b)); }
            public V3 Spun(V3 t) { t = turn.In(t) * turns; return turn.Out(inv[0] * t.X + inv[3] * t.Y + inv[4] * t.Z, inv[3] * t.X + inv[1] * t.Y + inv[5] * t.Z, inv[4] * t.X + inv[5] * t.Y + inv[2] * t.Z); }
            public V3 At(V3 r) => V + W.Cross(r);
            /// <summary>What hangs on an axle can only turn: a push on it is a push on a lever.</summary>
            double Lever(V3 r, V3 n) => (r + arm).Cross(n).Dot(along);
            public double Gives(V3 r, V3 n) { if (axle == null) return give * (n.X * n.X + n.Z * n.Z) + up * n.Y * n.Y + Spun(r.Cross(n)).Cross(r).Dot(n); double l = Lever(r, n); return l * l * ease; }
            public void Kick(V3 r, V3 j) { if (axle != null) { W = along * (W.Dot(along) + Lever(r, j) * ease); V = W.Cross(arm); return; } V += new V3(j.X * give, j.Y * up, j.Z * give); W += Spun(r.Cross(j)); }
            public void Tell() { Body.LinearVelocity = Rope.Of(V); Body.AngularVelocity = Rope.Of(W); }
        }

        public static bool Solve(SubGridBody body, IWorldAccessor world, Land land, List<SubGridBody> near, double dt) => Solve(body, world, land, near, dt, out _);

        public static bool Solve(SubGridBody body, IWorldAccessor world, Land land, List<SubGridBody> near, double dt, out bool onWorld, List<Span> decks = null)
        {
            onWorld = false; if (decks == null) body.Decks = null;
            // Whatever has fallen over lies on its sides: there every corner can stand on something, and what was its underside is one side among others.
            List<Contact> hits = null; var map = body.Map; var turn = body.Turn; bool over = turn.Out(0, 1, 0).Y < .85, brushes = body.Brushes;
            // What stands on wheels may lean back as far as stairs are steep. To its side it falls over like everything else.
            if (over && map.Wheels != null && turn.Out(0, 1, 0).Y > .65 && System.Math.Abs((map.WheelRoll == 1 ? turn.Out(0, 0, 1) : turn.Out(1, 0, 0)).Y) < .3) over = false;
            var ba = world.BlockAccessor; var bp = new BlockPos(0); var snowProbe = new BlockPos(0); V3 at = Rope.Of(body.Position), com = Rope.Of(body.LocalCenterOfMass), lin = Rope.Of(body.LinearVelocity), ang = Rope.Of(body.AngularVelocity);
            // Keep the actual target cell. A supporting foot is sampled
            // slightly inwards, while a rim uses its predicted position.
            Contact strike = default;
            (int X, int Y, int Z) cell = default;
            double speedIn = 0;
            bool hasLandStrike = false, landWetBand = false, landHung = false;
            double landSpeed = 0;
            V3 landPos = default, landNormal = default;
            (int X, int Y, int Z) landCorner = default;
            EnumBlockMaterial landMat = EnumBlockMaterial.Air;
            void RecordLand(V3 worldPt, (int X, int Y, int Z) corner, V3 normal, double approach, EnumBlockMaterial mat, bool hung = false)
            {
                if (approach < 0.5) return;
                bool wet = body.SubmergedBlocks > 0 && double.IsFinite(body.WaterSurfaceY) && worldPt.Y <= body.WaterSurfaceY + 0.85;
                if (!hasLandStrike || (wet && !landWetBand) || (wet == landWetBand && approach > landSpeed))
                {
                    hasLandStrike = true;
                    landWetBand = wet;
                    landSpeed = approach;
                    landPos = worldPt;
                    landNormal = normal;
                    landCorner = corner;
                    landMat = mat;
                    landHung = hung;
                }
            }
            void MovingContact(Contact hit, int x, int y, int z)
            {
                (hits ??= new()).Add(hit);
                if (hit.On.IsAnchored || hit.On.Axle != null) return;
                var relative = lin + ang.Cross(hit.R) - Rope.Of(hit.On.LinearVelocity) - Rope.Of(hit.On.AngularVelocity).Cross(hit.Ro);
                double approach = -relative.Dot(hit.N);
                if (approach <= speedIn) return;
                speedIn = approach;
                strike = hit;
                cell = (x, y, z);
            }
            // What has pushed it since the last step was reckoned for it alone, and has to move the load as well. Only its own fall is the same for both. How much of the weight of both that holds is what water, gas and ropes bear:
            // all of it on a ship that floats, nothing of a sled that has just lost the ground. What pressed on that was the weight on something that stood, and is no push any more.
            bool laden = body.Pressed(out var load, out var tips); double g = Air.Gravity * dt, fall = body.HeldV.Y - g, drop = g * System.Math.Max(1e-3, (body.Moves - body.AirAlong) / body.Moves), times = laden ? System.Math.Clamp(1 - load.Y / (body.Moves * g), 1, 100) : 1, borne = System.Math.Clamp((lin.Y - (body.HeldV.Y - drop)) / (drop + (times - 1) * g), 0, 1);
            Moving Laden()
            {
                var m = new Moving(body, times); if (!laden) return m;
                m.V = new V3(m.V.X, fall + (m.V.Y - fall) / times, m.V.Z); m.W = body.HeldW + (m.W - body.HeldW) * (1 / times); return m;
            }
            var edges = map.Wheels == null ? null : edgesOf ??= new (double, double)[12];
            bool Nothing()
            {
                if (body.Decks != null) Bear(null); if (laden) { var m = Laden(); m.Kick(default, new V3(load.X, 0, load.Z) * borne); m.W += m.Spun(tips) * borne; m.Tell(); }
                (body.HeldV, body.HeldW) = (Rope.Of(body.LinearVelocity), Rope.Of(body.AngularVelocity)); body.Footing.Afloat = borne > .5; body.Footing.Level = borne > .5 ? 0 : Footing.Far; return false;
            }
            // High in the air one look at the room around the whole of it is enough.
            if (near == null && decks == null) { var mid = turn.Out(map.Mid - com); var room = turn.Room(map.Half); double far = lin.Length * dt + ang.Length * (mid.Length + 2 * map.Half.Length) * dt + .15; if (!land.Any(at + mid - room - new V3(far, far + 1.1, far), at + mid + room + new V3(far, far + 1.1, far))) return Nothing(); }
            foreach (var chunk in map.Chunks)
            {
                // What has neither land nor another ship near it is done with here. In the air that is all of it.
                var mid = turn.Out(chunk.Mid - com); var room = turn.Room(chunk.Half); double far = (lin + ang.Cross(mid)).Length * dt + ang.Length * chunk.Half.Length * dt + .15;
                V3 lo = at + mid - room, hi = at + mid + room; var more = new V3(far, far + 1.1, far); bool ground = land.Any(lo - more, hi + more); List<SubGridBody> by = null;
                if (near != null) foreach (var o in near) if (o.Map.Near(o.Turn.In(at + mid - Rope.Of(o.Position)) + Rope.Of(o.LocalCenterOfMass), o.Turn.RoomIn(room + new V3(far + .7, far + .7, far + .7)))) (by ??= new()).Add(o);
                if (!ground && by == null) continue;
                int footStep = body.Simple && map.Feet.Length > 32 ? System.Math.Max(1, map.Feet.Length / 32) : 1;
                var footRoll = map.FootRoll;
                for (int i = chunk.Feet; i < chunk.FeetEnd && !over; i += footStep)
                {
                    var f = map.Feet[i]; byte fRoll = footRoll != null ? footRoll[i] : (byte)0; var r = turn.Out(f.X - com.X, f.Y - com.Y, f.Z - com.Z); var p = at + r;
                    // Look a little inwards, so that a hull lying along a wall does not stand on the wall.
                    double qx = p.X - System.Math.Sign(r.X) * .1, qz = p.Z - System.Math.Sign(r.Z) * .1;
                    if (ground)
                    {
                        int topId = 0; double top = double.NegativeInfinity, topMu = 1.0; byte topKind = SurfGround; var topMat = EnumBlockMaterial.Air; int y0 = (int)System.Math.Floor(p.Y - .02), wx = (int)System.Math.Floor(qx), wz = (int)System.Math.Floor(qz);
                        for (int y = y0; y <= y0 + 1; y++)
                        {
                            if (!land.Solid(wx, y, wz)) break;
                            bp.Set(wx, y, wz);
                            var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                            double was = top;
                            if (b != null && b.Id != 0 && !b.IsLiquid() && !(brushes && b.BlockMaterial == EnumBlockMaterial.Leaves) && b.GetCollisionBoxes(ba, bp) is { } boxes)
                                foreach (var x in boxes)
                                    if (x != null && qx - bp.X >= x.X1 && qx - bp.X <= x.X2 && qz - bp.Z >= x.Z1 && qz - bp.Z <= x.Z2 && (y == y0 ? y + x.Y1 <= p.Y + .02 : x.Y1 < .01 && top > y - .01))
                                    {
                                        double cand = y + x.Y2;
                                        if (cand > top) { topId = b.Id; top = cand; ClassifySurface(b, ba, snowProbe, wx, y, wz, out topMu, out topKind); topMat = b.BlockMaterial; }
                                    }
                            if (top == was) break;
                        }
                        if (top - p.Y > -.02 && top - p.Y < 1.35)
                        {
                            (hits ??= new()).Add(new Contact { R = r, N = new V3(0, 1, 0), Depth = top - p.Y, RollAxis = fRoll, SurfaceId = topId, SurfaceKind = topKind, SurfaceMu = topMu });
                            double approach = -(lin + ang.Cross(r)).Y;
                            if (approach >= 0.5) RecordLand(p, f, new V3(0, 1, 0), approach, topMat);
                        }
                    }
                    if (ground && fRoll is 1 or 2) Climb(f, r, qx, p.Y, qz, fRoll);
                    if (by == null) continue;
                    foreach (var o in by)
                    {
                        var ro = p - Rope.Of(o.Position); if (ro.Dot(ro) > (o.BoundingRadius + 1) * (o.BoundingRadius + 1)) continue;
                        var l = o.Turn.In(new V3(qx, p.Y, qz) - Rope.Of(o.Position)) + Rope.Of(o.LocalCenterOfMass);
                        int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y - .02), cz = (int)System.Math.Floor(l.Z);
                        if (!o.Map.HasHard(cx, cy, cz) || o.Map.HasHard(cx, cy + 1, cz)) continue;
                        foreach (var x in o.Boxes(cx, cy, cz))
                        {
                            double d = cy + x.Y2 - l.Y;
                            if (l.X - cx < x.X1 || l.X - cx > x.X2 || l.Z - cz < x.Z1 || l.Z - cz > x.Z2 || d < -.02 || d > .6) continue;
                            MovingContact(new Contact { R = r, Ro = ro, N = o.Turn.Out(0, 1, 0), Depth = d, On = o, RollAxis = fRoll }, cx, cy, cz);
                        }
                    }
                }
                // A trunk across a stump, a step or the rim of a pit: there it is an edge of the land that goes into the side of the body, and none of the body's own corners goes into the land.
                if (over && ground && !body.Simple) for (int i = chunk.Outer; i < chunk.OuterEnd; i++)
                {
                    var c0 = map.Outer[i]; var own = body.Boxes(c0.X, c0.Y, c0.Z); if (own.Length == 0) continue; var m = turn.Out(c0.X + .5 - com.X, c0.Y + .5 - com.Y, c0.Z + .5 - com.Z); var v = lin + ang.Cross(m); var wide = turn.Room(new V3(.5, .5, .5)); m += at;
                    double soon = v.Length * dt + .02; int xa = (int)System.Math.Ceiling(m.X - wide.X - soon), xb = (int)System.Math.Floor(m.X + wide.X + soon), ya = (int)System.Math.Ceiling(m.Y - wide.Y - soon), yb = (int)System.Math.Floor(m.Y + wide.Y + soon), za = (int)System.Math.Ceiling(m.Z - wide.Z - soon), zb = (int)System.Math.Floor(m.Z + wide.Z + soon);
                    for (int y = ya - 1; y <= yb; y++) for (int z = za - 1; z <= zb; z++) for (int x = xa - 1; x <= xb; x++)
                    {
                        // The upright edge of a wall or of another trunk.
                        if (x >= xa && z >= za) { int n = 0; for (int k = 0; k < 4; k++) if (land.Solid(x - (k & 1), y, z - (k >> 1))) n++; if (n == 1) Poke(new V3(x, y + .5, z), x, y, z, 3); } if (y < ya) continue;
                        // The four blocks below this corner and the four above it. Nothing there, or level ground, is for the body's own corners.
                        bool a0 = land.Solid(x, y - 1, z), a1 = land.Solid(x - 1, y - 1, z), a2 = land.Solid(x, y - 1, z - 1), a3 = land.Solid(x - 1, y - 1, z - 1); if (!(a0 || a1 || a2 || a3)) continue;
                        bool b0 = land.Solid(x, y, z), b1 = land.Solid(x - 1, y, z), b2 = land.Solid(x, y, z - 1), b3 = land.Solid(x - 1, y, z - 1); if (a0 && a1 && a2 && a3 && !(b0 || b1 || b2 || b3)) continue;
                        if (!(b0 && b1 && b2 && b3) && z >= za && x >= xa) Poke(new V3(x, y, z), x, y, z, 2);
                        if (a0 != a1 && !b0 && !b1) Poke(new V3(x, y, z + .5), x, y, z, 0);          // the edge that runs on from here along z, and the one along x
                        if (a0 != a2 && !b0 && !b2) Poke(new V3(x + .5, y, z), x, y, z, 1);
                    }
                    void Poke(V3 where, int x, int y, int z, int kind)
                    {
                        var r = where - at; var pv = lin + ang.Cross(r); var l = turn.In(r - pv * dt) + com; if ((int)System.Math.Floor(l.X) != c0.X || (int)System.Math.Floor(l.Y) != c0.Y || (int)System.Math.Floor(l.Z) != c0.Z) return;
                        if (brushes)                                                                   // leaves are none
                        {
                            int low = 0, high = 0; if (kind == 3) { for (int k = 0; k < 4; k++) if (Hard(x - (k & 1), y, z - (k >> 1))) high++; if (high != 1) return; } else for (int k = 0; k < 4; k++) { if (kind == 0 && k > 1 || kind == 1 && (k & 1) != 0) continue; if (Hard(x - (k & 1), y - 1, z - (k >> 1))) low++; if (Hard(x - (k & 1), y, z - (k >> 1))) high++; }
                            if (kind != 3 && (low == 0 || (kind == 2 ? high == 4 || low == 4 && high == 0 : low != 1 || high > 0))) return;
                        }
                        if (!WayOut(own, l.X - c0.X, l.Y - c0.Y, l.Z - c0.Z, new Beside(body, c0.X, c0.Y, c0.Z, l), true, out var n, out double d)) return;
                        n = turn.Out(n) * -1; (hits ??= new()).Add(new Contact { R = r, N = n, Depth = d + pv.Dot(n) * dt });
                    }
                }
                bool Hard(int x, int y, int z) { if (!land.Solid(x, y, z)) return false; if (!brushes) return true; bp.Set(x, y, z); return ba.GetBlock(bp, BlockLayersAccess.MostSolid).BlockMaterial != EnumBlockMaterial.Leaves; }
                int rimStep = body.Simple && map.Rim.Length > 32 ? System.Math.Max(1, map.Rim.Length / 32) : 1;
                for (int i = chunk.Rim; i < chunk.RimEnd; i += rimStep)
                {
                    var f = map.Rim[i]; Side(f, turn.Out(f.X - com.X, f.Y - com.Y, f.Z - com.Z), ground, by, false, map.RimRoll != null && !over ? map.RimRoll[i] : (byte)0);
                }
            }
            // A wheel meets the edge of a slab or of a stair as something round does. From a little before the edge it goes up on a curve that is level at its foot and at its top, so nothing of its speed gets lost in a blow:
            // the height costs what it is worth, out of the speed it brings along or out of the pull. Down behind the edge it is the same curve. On level ground that is one look at the land ahead and behind.
            void Climb((int X, int Y, int Z) f, V3 r, double x, double y, double z, byte roll)
            {
                var to = turn.Out(roll == 1 ? 1 : 0, 0, roll == 1 ? 0 : 1); double flat = System.Math.Sqrt(to.X * to.X + to.Z * to.Z); if (flat < .7) return; double dx = to.X / flat, dz = to.Z / flat; int low = (int)System.Math.Floor(y + .04), here = (int)System.Math.Floor(x), there = (int)System.Math.Floor(z);
                double ground = double.NegativeInfinity, need = 0, slope = 0, top = 0; var of = EnumBlockMaterial.Air;
                for (int way = -1; way <= 1; way += 2)
                {
                    double vx = dx * way, vz = dz * way; int x1 = (int)System.Math.Floor(x + vx * Ahead), z1 = (int)System.Math.Floor(z + vz * Ahead), count = 0;
                    for (int cx = System.Math.Min(here, x1); cx <= System.Math.Max(here, x1); cx++) for (int cz = System.Math.Min(there, z1); cz <= System.Math.Max(there, z1); cz++) for (int cy = low; cy <= low + 1; cy++)
                    {
                        if (!land.Solid(cx, cy, cz)) continue;
                        foreach (var s in Boxes(cx, cy, cz))
                        {
                            double up = s == null ? 0 : cy + s.Y2; if (s == null || up < y - Kerb || count == edges.Length) continue;
                            // Where the way enters this box, and whether it does at all.
                            double from = 0, end = Ahead; void Cut(double at, double v, double a, double e) { if (System.Math.Abs(v) < 1e-6) { if (at < a || at > e) end = -1; return; } double p = (a - at) / v, q = (e - at) / v; from = System.Math.Max(from, System.Math.Min(p, q)); end = System.Math.Min(end, System.Math.Max(p, q)); }
                            Cut(x - cx, vx, s.X1, s.X2); Cut(z - cz, vz, s.Z1, s.Z2); if (end <= from || from <= 0) continue;
                            int k = count++; for (; k > 0 && (edges[k - 1].From > from + 1e-6 || edges[k - 1].From > from - 1e-6 && edges[k - 1].Up > up); k--) edges[k] = edges[k - 1]; edges[k] = (from, up);
                        }
                    }
                    if (count == 0) continue;
                    if (double.IsNegativeInfinity(ground)) ground = Floor(x, y, z);
                    if (double.IsNegativeInfinity(ground)) return; if (top < ground) top = ground;
                    // One step after the other. What is too high for one, or stands right behind an edge, is a wall and ends it.
                    double at0 = ground; for (int k = 0; k < count; k++)
                    {
                        double h = edges[k].Up - at0; if (h < .02) continue; bool blocked = h > Kerb; for (int m = k + 1; m < count && edges[m].From < edges[k].From + .05; m++) blocked |= edges[m].Up - at0 > Kerb; if (blocked) break;
                        if (of == EnumBlockMaterial.Air) { bp.Set((int)System.Math.Floor(x + vx * (edges[k].From + .01)), (int)System.Math.Floor(edges[k].Up - .01), (int)System.Math.Floor(z + vz * (edges[k].From + .01))); of = ba.GetBlock(bp, BlockLayersAccess.MostSolid)?.BlockMaterial ?? EnumBlockMaterial.Stone; }
                        at0 = edges[k].Up; double over = System.Math.Min(Ahead, 1.5 * h), u = 1 - edges[k].From / over; if (u <= 0) continue; need += h * u * u * (3 - 2 * u); slope += way * 6 * h / over * u * (1 - u); top = System.Math.Max(top, at0);
                    }
                }
                if (need < .001) return; if (ground + need > top) (need, slope) = (top - ground, 0);
                var arm = new V3(x - at.X, r.Y, z - at.Z); var v = lin + ang.Cross(arm); double along = v.X * dx + v.Z * dz;
                V3 Out(double s) { double size = System.Math.Sqrt(1 + s * s); return new V3(-dx * s / size, 1 / size, -dz * s / size); }
                if (-v.Dot(Out(slope)) is >= Blow and var blow) RecordLand(at + r, f, Out(slope), blow, of);
                // Nobody flies higher than the edge is, however fast they are: what is faster goes into it, and that costs it speed.
                double most = System.Math.Sqrt(2 * Air.Gravity * System.Math.Max(.02, top - ground)), rises = System.Math.Abs(along * slope); if (rises > most) slope *= most / rises;
                var n = Out(slope); double deep = (ground + need - y) * n.Y;
                // It has not rolled in here: somebody has put it down before an edge, or an edge before it. There it stands on the ground, and goes up when it is moved against the edge. Right at the foot of the curve it is held by the ground as well.
                bool put = deep > .02 + 1.5 * v.Length * dt; if ((put || need < .06) && along * System.Math.Sign(slope) < .05) return; if (put) deep = 0;
                if (deep > -.02 - System.Math.Max(0, -v.Dot(n)) * dt) (hits ??= new()).Add(new Contact { R = arm, N = n, Depth = deep, RollAxis = roll, SurfaceMu = 1 });
            }
            // What a wheel stands on or would come down on: at most the block below.
            double Floor(double x, double y, double z)
            {
                int cx = (int)System.Math.Floor(x), cz = (int)System.Math.Floor(z), low = (int)System.Math.Floor(y + .04);
                for (int cy = low; cy >= low - 1; cy--) if (land.Solid(cx, cy, cz) && Filled(Boxes(cx, cy, cz), x - cx, z - cz) is > 0 and var full && cy + full < y + .1) return cy + full;
                return double.NegativeInfinity;
            }
            // How high something is filled at this place, from this block up. Beyond all wheels if there is a hollow in it.
            double Upto(int cx, int cy, int cz, double x, double z)
            {
                for (int up = 0; up < 2; up++) { double full = Filled(Boxes(cx, cy + up, cz), x - cx, z - cz); if (full < .999) return up > 0 || full > 0 && !land.Solid(cx, cy + 1, cz) ? cy + up + full : double.PositiveInfinity; if (!land.Solid(cx, cy + up + 1, cz)) return cy + up + full; }
                return double.PositiveInfinity;
            }
            Cuboidf[] Boxes(int x, int y, int z) { bp.Set(x, y, z); var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid); return b == null || b.Id == 0 || b.IsLiquid() || brushes && b.BlockMaterial == EnumBlockMaterial.Leaves ? System.Array.Empty<Cuboidf>() : b.GetCollisionBoxes(ba, bp) ?? System.Array.Empty<Cuboidf>(); }
            // Has this part of it land or another body near it?
            bool Close(V3 middle, V3 half, out bool ground, out List<SubGridBody> by)
            {
                var mid = turn.Out(middle - com); half = new V3(System.Math.Abs(half.X), System.Math.Abs(half.Y), System.Math.Abs(half.Z)); var room = turn.Room(half); double far = (lin + ang.Cross(mid)).Length * dt + ang.Length * half.Length * dt + .15; var more = new V3(far, far + 1.1, far);
                ground = land.Any(at + mid - room - more, at + mid + room + more); by = null; if (near != null) foreach (var o in near) if (o.Map.Near(o.Turn.In(at + mid - Rope.Of(o.Position)) + Rope.Of(o.LocalCenterOfMass), o.Turn.RoomIn(room + new V3(far + .7, far + .7, far + .7)))) (by ??= new()).Add(o);
                return ground || by != null;
            }
            // A corner that runs into the side of something, or of what has fallen over also into its top. What hangs has no feet of its own on another body, so there it stands with its corners.
            void Side((int X, int Y, int Z) f, V3 r, bool ground, List<SubGridBody> by, bool hangs, byte roll = 0)
            {
                var p = at + r; var v = lin + ang.Cross(r);
                var q = p + v * dt;                                                   // where this corner would be a step from now
                int bx = (int)System.Math.Floor(q.X), by1 = (int)System.Math.Floor(q.Y), bz = (int)System.Math.Floor(q.Z);
                if (ground && land.Solid(bx, by1, bz))
                {
                    bp.Set(bx, by1, bz);
                    var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                    if (b != null && b.Id != 0 && !b.IsLiquid() && !(brushes && b.BlockMaterial == EnumBlockMaterial.Leaves) && b.GetCollisionBoxes(ba, bp) is { } boxes)
                    {
                        // A layer of snow or a sill of a quarter block is a step up for what slides along on the ground, not a wall. From a deck that hangs down onto the bank a little more.
                        // Floating bodies and edges without solid ground right under the approaching corner stay walls so hulls stop at shores (even in shallow water) and flush jetties do not shove sleds off the edge.
                        bool sill = !over && (body.Decks != null || !hangs && f.Y == body.LocalMin.Y && body.Footing.Level == 0 && !body.Footing.Afloat);
                        bool UnderCorner()
                        {
                            if (Floor(p.X, p.Y, p.Z) > p.Y - .25) return true;
                            double hs = System.Math.Sqrt(v.X * v.X + v.Z * v.Z);
                            return hs > 1e-4 && Floor(p.X - v.X / hs * .15, p.Y, p.Z - v.Z / hs * .15) > p.Y - .25;
                        }
                        if (sill && body.Decks != null && Sill(boxes, q.Y - by1, .35) && !land.Solid(bx, by1 + 1, bz)) goto beside;
                        bool met = WayOut(boxes, q.X - bx, q.Y - by1, q.Z - bz, new Around(land, ba, bp, brushes, bx, by1, bz, q), over && !hangs, out var n, out double d, v.Y > .5);
                        if (met && sill && n.Y > -.5 && Sill(boxes, q.Y - by1, .3) && !land.Solid(bx, by1 + 1, bz) && UnderCorner()) goto beside;
                        // What slides along lies a hair deep in its ground. Where something stands on that, the ground has no way up, and its nearest side may be a whole block off. So what stands there is asked as well, and the shorter way counts.
                        if (Covered(boxes, q.X - bx, q.Y - by1, q.Z - bz) && land.Solid(bx, by1 + 1, bz))
                        {
                            bp.Set(bx, by1 + 1, bz); var next = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                            if (next != null && next.Id != 0 && !next.IsLiquid() && !(brushes && next.BlockMaterial == EnumBlockMaterial.Leaves) && next.GetCollisionBoxes(ba, bp) is { } above)
                            {
                                double under = by1 + 1 - q.Y; bool also = WayOut(above, q.X - bx, .001, q.Z - bz, new Around(land, ba, bp, brushes, bx, by1 + 1, bz, new V3(q.X, by1 + 1.001, q.Z)), over && !hangs, out var n2, out double d2, false, under);
                                if (Shorter(n2, d2, under, d))
                                {
                                    if (sill && n2.Y > -.5 && Sill(above, -under, body.Decks != null ? .35 : .3) && !land.Solid(bx, by1 + 2, bz) && (body.Decks != null || UnderCorner())) goto beside;
                                    (met, n, d, b, by1) = (also, n2, d2, next, by1 + 1);
                                }
                            }
                        }
                        if (met)
                        {
                            // Ahead and behind a wheel does not run against a low edge, it goes up on it. At its side it does.
                            if (roll != 0 && n.Y < .5 && System.Math.Abs(n.Dot(turn.Out(roll == 1 ? 1 : 0, 0, roll == 1 ? 0 : 1))) > .7 && Upto(bx, by1, bz, q.X, q.Z) - (body.Decks != null ? q.Y : Floor(p.X + n.X * .1, p.Y, p.Z + n.Z * .1)) < Kerb) goto beside;
                            double rimMu = 1.0; byte rimKind = SurfGround;
                            if (n.Y > .5) ClassifySurface(b, ba, snowProbe, bx, by1, bz, out rimMu, out rimKind);
                            (hits ??= new()).Add(new Contact { R = r, N = n, Depth = d + v.Dot(n) * dt, SurfaceId = b.Id, SurfaceKind = rimKind, SurfaceMu = rimMu });
                            double approach = -v.Dot(n);
                            if (approach >= 0.5) RecordLand(p, f, n, approach, b.BlockMaterial, hangs);
                        }
                    }
                }
                beside:
                if (by == null) return;
                foreach (var o in by)
                {
                    var ro = p - Rope.Of(o.Position); var off = ro + v * dt; if (off.Dot(off) > (o.BoundingRadius + 1) * (o.BoundingRadius + 1)) continue;
                    var rel = v - Rope.Of(o.LinearVelocity) - Rope.Of(o.AngularVelocity).Cross(ro);
                    var l = o.Turn.In(ro + rel * dt) + Rope.Of(o.LocalCenterOfMass);
                    int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y), cz = (int)System.Math.Floor(l.Z);
                    if (!o.Map.HasHard(cx, cy, cz)) continue;
                    var boxes = o.Boxes(cx, cy, cz); if (boxes.Length == 0) continue;
                    bool tips = hangs || over || o.Turn.Out(0, 1, 0).Y < .85, met = WayOut(boxes, l.X - cx, l.Y - cy, l.Z - cz, new Beside(o, cx, cy, cz, l), tips, out var n, out double d, v.Y - o.LinearVelocity.Y > .5);
                    if (Covered(boxes, l.X - cx, l.Y - cy, l.Z - cz) && o.Map.HasHard(cx, cy + 1, cz) && WayOut(o.Boxes(cx, cy + 1, cz), l.X - cx, .001, l.Z - cz, new Beside(o, cx, cy + 1, cz, new V3(l.X, cy + 1.001, l.Z)), tips, out var n2, out double d2, false, cy + 1 - l.Y) is var also && Shorter(n2, d2, cy + 1 - l.Y, d)) (met, n, d, cy) = (also, n2, d2, cy + 1);
                    if (!met) continue;
                    n = o.Turn.Out(n);
                    MovingContact(new Contact { R = r, Ro = ro, N = n, Depth = d + rel.Dot(n) * dt, On = o }, cx, cy, cz);
                }
            }
            // One look at the room around all that hangs, then at that around each: a deck full of lanterns costs nothing where nothing is near it.
            bool hung0 = map.Hung.Length > 0 && Close(map.HungMid, map.HungHalf, out _, out _), landHere = false; List<SubGridBody> here = null;
            for (int i = 0; hung0 && i < map.Hung.Length; i++)
            {
                var mid = (map.Hung[i & ~7] + map.Hung[i | 7]) * .5; if ((i & 7) == 0 && !Close(mid, map.Hung[i | 7] - mid, out landHere, out here)) { i += 7; continue; }
                var r = turn.Out(map.Hung[i] - com); var own = ((int)System.Math.Floor(mid.X), (int)System.Math.Floor(mid.Y), (int)System.Math.Floor(mid.Z)); Side(own, r, landHere, here, true);
                if (!over && (i & 7) > 3) continue;
                // Like the feet it looks a little inwards, here towards its own middle. Else what only touches the side of a ledge would stand on it, and lift its body up there.
                var p = at + r; var inner = turn.Out(mid - map.Hung[i]); double qx = p.X + System.Math.Clamp(inner.X, -.1, .1), qz = p.Z + System.Math.Clamp(inner.Z, -.1, .1); int wx = (int)System.Math.Floor(qx), wz = (int)System.Math.Floor(qz), y0 = (int)System.Math.Floor(p.Y - .02), onY = 0; double top = double.NegativeInfinity; Block on = null;
                for (int y = y0; y <= y0 + 1 && land.Solid(wx, y, wz); y++)
                {
                    bp.Set(wx, y, wz); var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid); double was = top; if (b == null || b.Id == 0 || b.IsLiquid() || brushes && b.BlockMaterial == EnumBlockMaterial.Leaves) break;
                    foreach (var x in b.GetCollisionBoxes(ba, bp) ?? System.Array.Empty<Cuboidf>())
                        if (x != null && qx - wx >= x.X1 && qx - wx <= x.X2 && qz - wz >= x.Z1 && qz - wz <= x.Z2 && (y == y0 ? y + x.Y1 <= p.Y + .02 : x.Y1 < .01 && top > y - .01) && y + x.Y2 > top) (top, on, onY) = (y + x.Y2, b, y);
                    if (top == was) break;
                }
                // Deeper than half a block it is beside a wall, not on the ground.
                if (top - p.Y is <= -.02 or > .5) continue;
                ClassifySurface(on, ba, snowProbe, wx, onY, wz, out double mu, out byte kind); (hits ??= new()).Add(new Contact { R = r, N = new V3(0, 1, 0), Depth = top - p.Y, SurfaceId = on.Id, SurfaceKind = kind, SurfaceMu = mu });
                double falls = -(lin + ang.Cross(r)).Y; if (falls >= .5) RecordLand(p, own, new V3(0, 1, 0), falls, on.BlockMaterial, true);
            }
            if (decks != null) foreach (var s in decks) Deck(s);
            if (hits == null) return Nothing();
            if (hasLandStrike)
            {
                // Map the struck grid corner to the outermost solid cell facing the terrain along -nLocal (never bypassing outer armor/sheathing to an inner backing cell).
                V3 nLocal = turn.In(landNormal);
                V3 outDir = nLocal * -1.0; // points outward from body toward struck terrain
                double ax = System.Math.Abs(outDir.X), ay = System.Math.Abs(outDir.Y), az = System.Math.Abs(outDir.Z);
                int ox = ax >= ay && ax >= az ? System.Math.Sign(outDir.X) : 0;
                int oy = ay > ax && ay >= az ? System.Math.Sign(outDir.Y) : 0;
                int oz = az > ax && az > ay ? System.Math.Sign(outDir.Z) : 0;
                bool horiz = ay < 0.35;
                var hitCell = new BlockPos(landCorner.X, landCorner.Y, landCorner.Z, 0);
                double bestScore = double.NegativeInfinity;
                // What hangs is one block, and that is known. A corner of the hull lies between up to eight of them.
                bool foundCell = landHung;
                for (int dy = landHung ? 1 : -1; dy <= 0; dy++)
                    for (int dx = -1; dx <= 0; dx++)
                        for (int dz = -1; dz <= 0; dz++)
                        {
                            int cx = landCorner.X + dx, cy = landCorner.Y + dy, cz = landCorner.Z + dz;
                            if (!body.HasCell(cx, cy, cz)) continue;
                            bool exposed = (ox != 0 || oy != 0 || oz != 0) && !body.HasCell(cx + ox, cy + oy, cz + oz);
                            double outward = (dx + 0.5) * outDir.X + (dy + 0.5) * outDir.Y + (dz + 0.5) * outDir.Z;
                            // On horizontal impacts, prefer the struck wall belt (dy == 0) over the floor slab below (dy == -1) when both are equally exposed.
                            double beltBias = horiz && dy == 0 ? 0.05 : 0.0;
                            double score = (exposed ? 100.0 : 0.0) + outward + beltBias;
                            if (!foundCell || score > bestScore)
                            {
                                foundCell = true;
                                bestScore = score;
                                hitCell = new BlockPos(cx, cy, cz, 0);
                            }
                        }
                if (foundCell)
                    body.RecordTerrainStrike(new Api.TerrainStrike(hitCell, Rope.Of(landPos), landSpeed, body.Mass, landMat));
            }

            // The deck of a bridge is ground that moves. What lies on its side stands on it with its corners.
            void Deck(Span s)
            {
                var corners = over ? map.Rim : map.Feet; int skip = System.Math.Max(1, corners.Length / 40), sides = map.Hung.Length > 200 ? 0 : map.Hung.Length; var l = body.Decks?.Find(d => d.On == s); bool known = l != null, stands = false; double u0 = 1, u1 = 0, v0 = 1, v1 = -1, low = 0; int near = 0;
                for (int i = 0; i < corners.Length + sides; i += i < corners.Length ? skip : 1)
                {
                    // What hangs on it stands there with its own corners, like on land.
                    int hung = i - corners.Length; V3 f; if (hung >= 0) f = map.Hung[hung]; else { var foot = corners[i]; f = new V3(foot.X, foot.Y, foot.Z); }
                    var r = turn.Out(f - com); var p = at + r; if (!s.Sim.QueryFoot(p.X, p.Y, p.Z, .02, out _, out double u, out double v, out var top, out var n, out var goes, out _)) continue;
                    // At the very edge the nearest plank that still reaches it can be one far ahead. It stands on none but the one below it.
                    if ((top.X - p.X) * (top.X - p.X) + (top.Z - p.Z) * (top.Z - p.Z) > .02) continue;
                    double deep = (top.Y - p.Y) * n.Y, closing = (goes - lin - ang.Cross(r)).Dot(n);
                    // Whoever comes from above or from the bank stands on it. What comes up from far below does not get lifted onto it.
                    if (deep > .6 || !known && (closing < -.001 || (deep > .35 || body.Footing.Afloat) && deep - closing * dt > .1) || deep > .03 && closing < -.1) continue; bool on = deep >= -.02 - System.Math.Max(0, closing) * dt;
                    if (deep > -.2 || on) { near++; low += p.Y; (u0, u1, v0, v1) = (System.Math.Min(u0, u), System.Math.Max(u1, u), System.Math.Min(v0, v), System.Math.Max(v1, v)); }
                    if (!on) continue;
                    stands = true; (hits ??= new()).Add(new Contact { R = r, N = n, Depth = deep, RollAxis = map.FootRoll != null && !over && hung < 0 ? map.FootRoll[i] : (byte)0, SurfaceMu = 1, Goes = goes, Deck = s, U = u, Side = v });
                }
                if (!stands) return; if (l == null) (body.Decks ??= new()).Add(l = new DeckLoad { On = s });
                (l.U0, l.U1, l.V0, l.V1, l.Near) = (u0, u1, v0, v1, near); if (s.Sim.QueryFoot(at.X, low / System.Math.Max(1, near), at.Z, .5, out _, out double um, out double vm, out _, out _, out _, out bool hole) || hole) (l.Um, l.Vm) = (um, vm); else (l.Um, l.Vm) = (System.Math.Clamp(l.Um, u0, u1), System.Math.Clamp(l.Vm, v0, v1));
            }
            // What stands on a bridge presses on it with its weight, spread over the ends of its underside as a lever spreads it. Not with what the contacts push at the moment: the deck is light and gives way, the push would
            // follow it and the deck the push, each a little too late, and in half a minute a sled that stands still would rock itself off the bridge.
            void Bear(Contact[] c)
            {
                // On a deck that sags its ends stand on a slope, and there friction bears a part.
                double all = 0; if (c != null) foreach (var h in c) if (h.N.Y > .3) all += h.Push * h.N.Y + h.Rub.Y; bool touches = all > 0;
                foreach (var l in body.Decks)
                {
                    double mine = 0; if (touches) foreach (var h in c) if (h.Deck == l.On) mine += h.Push * h.N.Y + h.Rub.Y;
                    mine = System.Math.Min(mine, all); if (mine > 0) { l.Off = 0; l.Part += (mine / all - l.Part) * System.Math.Min(1, dt / .2); l.Rests += (all / dt / Air.Gravity / body.Mass - l.Rests) * dt; l.Rests = System.Math.Clamp(l.Rests, 0, (4 * body.Moves + body.Footing.Borne) / body.Mass); }
                    else if ((l.Off += dt) > .15 || touches) l.Part -= l.Part * System.Math.Min(1, dt / .1);
                    // On a rope or in the water it needs less, with somebody aboard or after a fall more. Whatever is close to its own weight is that.
                    double rests = l.Rests < .8 ? l.Rests / .8 : l.Rests < 1.03 ? 1 : l.Rests; l.Own = System.Math.Min(1, 1 / System.Math.Max(rests, 1e-6));
                    double kg = body.Mass * l.Part * rests, front = l.U1 - l.U0 > 1e-6 ? System.Math.Clamp((l.Um - l.U0) / (l.U1 - l.U0), 0, 1) : .5, right = l.V1 - l.V0 > 1e-6 ? System.Math.Clamp((l.Vm - l.V0) / (l.V1 - l.V0), 0, 1) : .5;
                    for (int k = 0; k < 4; k++) (l.U[k], l.Side[k], l.Kg[k]) = ((k & 1) == 0 ? l.U0 : l.U1, k < 2 ? l.V0 : l.V1, kg * ((k & 1) == 0 ? 1 - front : front) * (k < 2 ? 1 - right : right));
                }
                body.Decks.RemoveAll(l => l.Part < .01 && l.Off > .15); if (body.Decks.Count == 0) body.Decks = null;
            }

            int maxHits = body.Simple ? 24 : 128;
            Contact[] c;
            if (hits.Count > maxHits)
            {
                // Cap simultaneous flat-surface contacts to a well-distributed representative set so big slabs never melt Gauss-Seidel.
                c = new Contact[maxHits];
                double step = (double)hits.Count / maxHits;
                for (int i = 0; i < maxHits; i++) c[i] = hits[(int)(i * step)];
            }
            else c = hits.ToArray();
            // A predicted contact can arrest both bodies before there is any overlap.
            // Resolve the fastest closing pair before taking the velocity snapshot.
            if (strike.On != null && body.Moves * speedIn * speedIn >= 4000)
            {
                var centre = default(V3);
                int count = 0;
                for (int i = 0; i < c.Length; i++)
                    if (c[i].On == strike.On && c[i].N.Dot(strike.N) > .9999)
                    { centre += c[i].R; count++; }
                world.Api.ModLoader.GetModSystem<Impact.KineticImpacts>()?.PredictedPair(
                    body, strike.On, strike.R, strike.N, cell, at + (count == 0 ? strike.R : centre * (1.0 / count)));
            }
            var me = Laden(); var others = new Moving[c.Length];
            // What stands on something itself is firm for whoever rests on it, however light it is, and hands the weight on to what is below. Else a stone would push the sled below it out of the way
            // before the ground can hold it, and sink in. A blow is shared as ever, but only in the step in which it comes: after that a light one would give way in every step, and never bear it.
            bool Rests(in Contact h, Moving o) => o is { Fixed: false } && h.N.Y > .5 && o.Body.Footing.Level < Footing.Far && (o.Body.Footing.Level <= body.Footing.Level || !o.Body.Footing.LiesOn(body.Id)) && !o.Body.Sprung && ((o.At(h.Ro) - me.At(h.R)).Dot(h.N) < .6 || body.Footing.LiesOn(o.Body.Id));
            var standing = new bool[c.Length];
            for (int i = 0; i < c.Length; i++)
            {
                ref var h = ref c[i];
                if (h.On != null) { for (int k = 0; k < i && others[i] == null; k++) if (ReferenceEquals(c[k].On, h.On)) others[i] = others[k]; others[i] ??= new Moving(h.On); }
                standing[i] = Rests(h, others[i]);
            }
            if (laden) { me.Kick(default, new V3(load.X, 0, load.Z)); me.W += me.Spun(tips); }
            for (int i = 0; i < c.Length; i++)
            {
                ref var h = ref c[i];
                var side = System.Math.Abs(h.N.X) < .7 ? new V3(1, 0, 0) : new V3(0, 0, 1);
                h.Kn = me.Gives(h.R, h.N); h.Kt = me.Gives(h.R, side);
                if (others[i] is { Fixed: false } o) { if (!standing[i]) h.Kn += o.Gives(h.Ro, h.N); h.Kt += o.Gives(h.Ro, side); }
            }
            if (laden) Spread();
            // What presses from above goes to the feet as a lever spreads it, before the rounds begin. A heavy load on a light body would take many rounds to find its way there, and rock it meanwhile.
            void Spread()
            {
                bool Foot(int i) => c[i].N.Y > .9 && (c[i].On == null || standing[i] || others[i] is { Fixed: true }); double n = 0, x = 0, z = 0, xx = .001, zz = .001, xz = 0, sum = 0; if (load.Y >= 0) return;
                for (int i = 0; i < c.Length; i++) if (Foot(i)) { n++; x += c[i].R.X; z += c[i].R.Z; } if (n == 0) return; x /= n; z /= n;
                for (int i = 0; i < c.Length; i++) if (Foot(i)) { double a = c[i].R.X - x, b = c[i].R.Z - z; xx += a * a; zz += b * b; xz += a * b; }
                double all = -load.Y, tx = -tips.Z - x * all, tz = tips.X - z * all, det = xx * zz - xz * xz, px = (tx * zz - tz * xz) / det, pz = (tz * xx - tx * xz) / det;
                for (int i = 0; i < c.Length; i++) if (Foot(i)) sum += c[i].Push = System.Math.Max(0, all / n + px * (c[i].R.X - x) + pz * (c[i].R.Z - z));
                if (sum > 0) for (int i = 0; i < c.Length; i++) if (Foot(i)) { c[i].Push *= all / sum; me.Kick(c[i].R, c[i].N * c[i].Push); }
            }
            double rough = body.Grip > 0 ? body.Grip : brushes ? Twigs : Friction;
            bool braked = body.IsAnchored || body.GetSignal("brake") > 0.5;
            bool hasRoll = map.FootRoll != null && !over;
            V3 rollX = hasRoll ? turn.Out(1, 0, 0) : default, rollZ = hasRoll ? turn.Out(0, 0, 1) : default;
            int rounds = body.Simple && body.Grip <= 0 ? 4 : 10;
            for (int round = 0; round < rounds; round++)
                for (int i = 0; i < c.Length; i++)
                {
                    ref var h = ref c[i]; var o = others[i];
                    double want = h.Depth > .004 ? System.Math.Min(2.0, (h.Depth - .004) * .2 / dt) : h.Depth < 0 ? h.Depth / dt : 0;
                    var slip = me.At(h.R) - h.Goes; if (o != null) slip -= o.At(h.Ro);
                    double push = System.Math.Max(0, h.Push + (want - slip.Dot(h.N)) / h.Kn);
                    if (push == 0 && h.Push == 0) continue;
                    var j = h.N * (push - h.Push); me.Kick(h.R, j); if (o is { Fixed: false } && !standing[i]) o.Kick(h.Ro, j * -1);
                    h.Push = push;
                    slip = me.At(h.R) - h.Goes; if (o != null) slip -= o.At(h.Ro); var t = slip - h.N * slip.Dot(h.N);
                    var rub = h.Rub - t * (1 / h.Kt);
                    double surfMu = h.SurfaceMu > 0 ? h.SurfaceMu : 1.0;
                    if (hasRoll && h.RollAxis != 0 && body.Grip <= 0)
                    {
                        bool isRunner = h.RollAxis >= 4 && h.RollAxis <= 9;
                        var rawAxis = (isRunner ? ((h.RollAxis & 1) == 0) : h.RollAxis == 1) ? rollX : rollZ;
                        var dir = rawAxis - h.N * rawAxis.Dot(h.N);
                        double dLen = dir.Length;
                        if (dLen > 0.1)
                        {
                            dir *= 1.0 / dLen;
                            double along = rub.Dot(dir);
                            var lat = rub - dir * along;
                            double effAlong, effLat;
                            if (isRunner)
                            {
                                int grade = (h.RollAxis - 4) >> 1; // 0 = wood, 1 = bone, 2 = iron
                                if (braked)
                                {
                                    effAlong = h.SurfaceKind == SurfIce ? 0.35 : 0.78;
                                    effLat = h.SurfaceKind == SurfIce ? 0.28 : 0.90;
                                }
                                else if (h.SurfaceKind == SurfIce)
                                {
                                    effAlong = grade == 2 ? 0.018 : grade == 1 ? 0.024 : 0.032;
                                    effLat = 0.14;
                                }
                                else if (h.SurfaceKind == SurfSnow)
                                {
                                    effAlong = grade == 2 ? 0.038 : grade == 1 ? 0.050 : 0.068;
                                    effLat = 0.82;
                                }
                                else
                                {
                                    effAlong = grade == 2 ? 0.58 : grade == 1 ? 0.62 : 0.68;
                                    effLat = 0.85;
                                }
                            }
                            else
                            {
                                // A narrow wheel sinks into snow. There a runner glides better.
                                effAlong = braked ? (surfMu < 0.3 ? BrakeFriction * 0.5 : BrakeFriction) : h.SurfaceKind == SurfSnow ? SnowRoll : RollFriction * surfMu;
                                effLat = LateralTireGrip * (surfMu < 0.3 ? 0.5 : 1.0);
                            }
                            double maxAlong = effAlong * h.Push;
                            if (System.Math.Abs(along) > maxAlong) along = maxAlong <= 0 ? 0 : System.Math.Sign(along) * maxAlong;
                            double latLen = lat.Length, maxLat = effLat * h.Push;
                            if (latLen > maxLat) lat = maxLat <= 0 ? default : lat * (maxLat / latLen);
                            rub = dir * along + lat;
                        }
                        else
                        {
                            double effRough = braked ? System.Math.Max(rough, BrakeFriction) * (surfMu < 0.3 ? 0.5 : 1.0) : rough * surfMu;
                            double len = rub.Length, most = effRough * h.Push;
                            if (len > most) rub = most <= 0 ? default : rub * (most / len);
                        }
                    }
                    else
                    {
                        double effRough = (body.Grip > 0 || brushes)
                            ? rough
                            : braked ? System.Math.Max(rough, BrakeFriction) * (surfMu < 0.3 ? 0.5 : 1.0) : rough * surfMu;
                        double len = rub.Length, most = effRough * h.Push;
                        if (len > most) rub = most <= 0 ? default : rub * (most / len);
                    }
                    j = rub - h.Rub; me.Kick(h.R, j); if (o is { Fixed: false }) o.Kick(h.Ro, j * -1);
                    h.Rub = rub;
                }
            if (Trace != null) foreach (var h in c) if (h.Push > 0) Trace($"at {h.R.X:0.00} {h.R.Y:0.00} {h.R.Z:0.00} n {h.N.X:0.0} {h.N.Y:0.0} {h.N.Z:0.0} depth {h.Depth:0.000} push {h.Push:0} rub {h.Rub.Length:0}");
            if (body.Decks != null)
            {
                // Planks on ropes swallow rocking. On firm ground a body goes to sleep instead, here it cannot. Gliding and turning are left alone.
                double all = 0; bool rolls = false, firm = true; V3 up = default, goes = default; foreach (var h in c) if (h.Push > 0) { firm &= h.Deck != null; rolls |= h.RollAxis is > 0 and < 4; if (h.Deck != null) { all += h.Push; up += h.N * h.Push; goes += h.Goes * h.Push; } }
                if (all > 0)
                {
                    up *= 1 / up.Length; goes *= 1 / all; me.W -= (me.W - up * me.W.Dot(up)) * System.Math.Min(1, 4 * dt);
                    // What stands holds on by its own weight and goes where the deck goes, until something pulls harder. Else it would creep along by hairs, blocks in an hour.
                    if (firm && !rolls && (me.V - goes).Length < .03 && me.W.Length < .05)
                    {
                        // The rounds leave a hair of its fall. Holding that takes a push like the rest of its weight, or the deck would be told too little.
                        double felt = 0, more = (goes.Y - me.V.Y) / me.Up; foreach (var h in c) felt += h.Push * h.N.Y + h.Rub.Y; if (felt > 0 && more > 0) for (int i = 0; i < c.Length; i++) { c[i].Push *= 1 + more / felt; c[i].Rub *= 1 + more / felt; }
                        (me.V, me.W) = (goes, default);
                    }
                }
            }
            me.Tell(); (body.HeldV, body.HeldW) = (me.V, me.W); if (body.Decks != null) Bear(c); bool held = false; int level = -1; body.Footing.Lift();
            for (int i = 0; i < c.Length; i++)
            {
                bool support = c[i].Push > 0 && c[i].N.Y > .5;
                held |= support;
                double down = c[i].Push > 0 ? c[i].N.Y * c[i].Push + c[i].Rub.Y : 0;
                if (c[i].On is { } its) { if (down > 0) { body.Footing.On(its, down, c[i].Ro); its.Footing.Bears(down); } else if (down < 0) { its.Footing.On(body, -down, c[i].R); body.Footing.Bears(-down); } }
                else if (down > 0) { if (c[i].Deck != null) body.Footing.OnDeck(down); else body.Footing.OnLand(down); }
                if (support && c[i].On == null) onWorld = true;
                if (support)
                {
                    // One end on a ledge and the other on somebody who stands on somebody: then it comes after both. Two who lie on each other do not raise each other for ever.
                    if (c[i].On == null || others[i].Fixed) level = System.Math.Max(level, 0); else if (c[i].On.Footing is { Level: < Footing.Far } below && !c[i].On.Sprung && (standing[i] || !below.LiesOn(body.Id))) level = System.Math.Max(level, below.Level + 1);
                    if (c[i].On == null && c[i].Deck == null) body.Footing.Stands(at + c[i].R);
                }
                if (others[i] is not { Fixed: false } o) continue;
                // A deck that moves by a hair touches the side of what sleeps on it with its own corners. That is far less than what friction holds, and no reason to wake.
                if (o.Body.IsSleeping && System.Math.Abs(c[i].N.Y) < .5 && c[i].Push < .02 * o.Body.Moves * g) continue;
                o.Tell(); if (c[i].Push > 0 && o.Body.IsSleeping) o.Body.Wake(); if (standing[i] && c[i].Push > 0) o.Body.Press(c[i].N * -c[i].Push, c[i].Ro);
            }
            body.Footing.Afloat = level < 0 && borne > .5; body.Footing.Level = level >= 0 ? System.Math.Min(level, Footing.Far) : borne > .5 ? 0 : Footing.Far;
            if (onWorld && Impact.TreeLanding.Pending(body))
            {
                double best = 0;
                int surface = 0;
                V3 point = default;
                foreach (var h in c)
                {
                    if (h.On != null || h.Deck != null || h.N.Y <= .5 || h.Push <= 0) continue;
                    double closing = -(lin + ang.Cross(h.R)).Dot(h.N);
                    double work = .5 * h.Push * closing;
                    if (closing <= 1 || work <= best) continue;
                    // For an inverted edge contact R already lies on the terrain.
                    V3 q = at + h.R;
                    int id = h.SurfaceId;
                    if (id == 0)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            bp.Set((int)System.Math.Floor(q.X - (k & 1) * .001),
                                (int)System.Math.Floor(q.Y - .001), (int)System.Math.Floor(q.Z - (k >> 1) * .001));
                            var edge = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                            if (edge.Id == 0 || edge.IsLiquid() || edge.BlockMaterial == EnumBlockMaterial.Leaves) continue;
                            id = edge.Id;
                            break;
                        }
                    }
                    else q += h.N * h.Depth;
                    if (id <= 0) continue;
                    surface = id;
                    point = q;
                    best = work;
                }
                if (surface > 0) Impact.TreeLanding.Strike(body, surface, Rope.Of(point), best);
            }
            return held;
        }

        /// <summary>Whether there is room next to a block, on the side asked for. These are values and no objects: every corner of every ship asks, every step.</summary>
        interface IRoom { bool Open(int dx, int dy, int dz); }
        readonly struct Beside : IRoom
        {
            readonly SubGridBody body; readonly int x, y, z; readonly V3 l; public Beside(SubGridBody body, int x, int y, int z, V3 l) => (this.body, this.x, this.y, this.z, this.l) = (body, x, y, z, l);
            // A post in the middle of the next block closes nothing for a corner that goes by beside it.
            public bool Open(int dx, int dy, int dz) => !body.Map.HasHard(x + dx, y + dy, z + dz) || !Fills(body.Boxes(x + dx, y + dy, z + dz), l.X - x, l.Y - y, l.Z - z, dx, dy, dz);
        }
        readonly struct Around : IRoom
        {
            readonly Land land; readonly IBlockAccessor ba; readonly BlockPos bp; readonly bool brushes; readonly int bx, by, bz; readonly V3 q;
            public Around(Land land, IBlockAccessor ba, BlockPos bp, bool brushes, int bx, int by, int bz, V3 q) => (this.land, this.ba, this.bp, this.brushes, this.bx, this.by, this.bz, this.q) = (land, ba, bp, brushes, bx, by, bz, q);
            public bool Open(int dx, int dy, int dz)
            {
                if (!land.Solid(bx + dx, by + dy, bz + dz)) return true;
                bp.Set(bx + dx, by + dy, bz + dz);
                var next = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                if (next == null || next.Id == 0 || next.IsLiquid() || brushes && next.BlockMaterial == EnumBlockMaterial.Leaves || next.GetCollisionBoxes(ba, bp) is not { } there) return true;
                return !Fills(there, q.X - bx, q.Y - by, q.Z - bz, dx, dy, dz);
            }
        }
        /// <summary>Is the next block solid right behind the side that a point at this place of the block before it would leave through?</summary>
        static bool Fills(Cuboidf[] there, double x, double y, double z, int dx, int dy, int dz)
        {
            double nx = dx < 0 ? .999 : dx > 0 ? .001 : x, ny = dy < 0 ? .999 : dy > 0 ? .001 : y, nz = dz < 0 ? .999 : dz > 0 ? .001 : z;
            foreach (var t in there) if (t != null && nx >= t.X1 && nx <= t.X2 && ny >= t.Y1 && ny <= t.Y2 && nz >= t.Z1 && nz <= t.Z2) return true;
            return false;
        }

        /// <summary>
        /// The shortest way out of a solid block for a point inside it, sideways or down, through a side with nothing behind it.
        /// False when the point is outside, or when up is shorter: then it stands on the block, which is the feet's business. Unless it lies on its side and has none.
        /// With <paramref name="under"/> the point stands for one that far below the block, in the ground it stands on. For that one there is no way down, and the way up is so much longer.
        /// </summary>
        static bool WayOut<T>(Cuboidf[] boxes, double x, double y, double z, T room, bool up, out V3 normal, out double depth, bool rises = false, double under = 0) where T : struct, IRoom
        {
            normal = default; depth = double.MaxValue;
            foreach (var b in boxes)
            {
                if (b == null || x < b.X1 || x > b.X2 || y < b.Y1 || y > b.Y2 || z < b.Z1 || z > b.Z2) continue;
                void Try(double d, bool edge, int dx, int dy, int dz, ref V3 n, ref double best) { if (d < best && (!edge || room.Open(dx, dy, dz))) { best = d; n = new V3(dx, dy, dz); } }
                Try(b.Y2 - y + under, b.Y2 > .99, 0, 1, 0, ref normal, ref depth);
                Try(x - b.X1, b.X1 < .01, -1, 0, 0, ref normal, ref depth); Try(b.X2 - x, b.X2 > .99, 1, 0, 0, ref normal, ref depth);
                Try(z - b.Z1, b.Z1 < .01, 0, 0, -1, ref normal, ref depth); Try(b.Z2 - z, b.Z2 > .99, 0, 0, 1, ref normal, ref depth);
                // Down only for what has come in from below or is on its way up. A corner a hair under the top of a jetty, with a slab on top of it, would be pulled through the planks.
                if (under == 0 && (up || rises || y - b.Y1 <= b.Y2 - y)) Try(y - b.Y1, b.Y1 < .01, 0, -1, 0, ref normal, ref depth);
            }
            return depth < double.MaxValue && (up || normal.Y < .5);
        }
    }
}
