using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// A body that turns about a line fixed in the world and can do nothing else: a drawbridge, a hatch, the jib of a crane. One angle says how it lies.
    /// So it cannot come off its axle, sag or shake, ropes and contacts feel exactly how hard it is to turn, and it costs less than a free body.
    /// </summary>
    internal sealed class Axle
    {
        /// <summary>Wood turning in wood: how much of its weight resists, as a lever in blocks. Little enough that a deck in balance still comes down when it is let go upright.</summary>
        const double Rub = .002;
        /// <summary>What is this near to the axle never hits anything. There a deck and the sill it turns at would only catch on each other.</summary>
        const double Hub = .75;
        const double Quarter = System.Math.PI / 2, Inset = .004, Room = .05;

        public readonly JointHandle Handle;
        /// <summary>A point of the axle and its direction, in the world and in the body.</summary>
        public readonly Vec3d At, Along, Local, LocalAlong;
        readonly QuaternionD zero; readonly double least, most;
        /// <summary>How far it is turned from how it was built, in radians, and how fast it turns.</summary>
        public double Angle, Speed;
        /// <summary>Which way something is in its way: 1, -1, or 0 for free.</summary>
        public int Stopped { get; private set; }

        public Axle(JointSpec s, JointHandle handle, SubGridBody b)
        {
            Handle = handle; At = s.LocalAnchorB.Clone(); Along = s.LocalAxisB.Clone().Normalize(); Local = s.LocalAnchorA.Clone(); LocalAlong = s.LocalAxisA.Clone().Normalize();
            (least, most) = s.MaxLimit > s.MinLimit ? (s.MinLimit, s.MaxLimit) : (double.MinValue, double.MaxValue);
            // The shortest turn that lays the body's axle along the world's. For a deck built where it hangs that is none at all.
            var c = SubGridBody.Cross(LocalAlong, Along); double d = LocalAlong.Dot(Along);
            zero = d < -.999999 ? QuaternionD.FromAxisAngle(System.Math.Abs(Along.X) < .7 ? SubGridBody.Cross(Along, new Vec3d(1, 0, 0)) : SubGridBody.Cross(Along, new Vec3d(0, 0, 1)), System.Math.PI) : new QuaternionD(c.X, c.Y, c.Z, 1 + d).Normalized();
            var q = QuaternionD.Multiply(b.RotationQuat, zero.Conjugate());
            Angle = 2 * System.Math.Atan2(q.X * Along.X + q.Y * Along.Y + q.Z * Along.Z, q.W); if (Angle > System.Math.PI) Angle -= 2 * System.Math.PI; else if (Angle < -System.Math.PI) Angle += 2 * System.Math.PI;
            rest = Angle; Pose(b, Angle);
        }

        double inertia; long weighed = -1;
        /// <summary>How sluggish it is about the axle.</summary>
        public double Inertia(SubGridBody b) { long v = b.MeshVersion + b.MassVersion; if (weighed != v) (inertia, weighed) = (b.InertiaAbout(LocalAlong, Local), v); return inertia; }

        /// <summary>What a push at a spot of the world turns it with.</summary>
        double Lever(Vec3d p, Vec3d push) => SubGridBody.Cross(p - At, push).Dot(Along);
        public double Give(SubGridBody b, Vec3d p, Vec3d n) { double l = Lever(p, n); return l * l / Inertia(b); }
        public void Kick(SubGridBody b, Vec3d p, Vec3d j) { Speed = b.AngularVelocity.Dot(Along) + Lever(p, j) / Inertia(b); Go(b); }
        /// <summary>What the forces of this step come to about the axle, in newton metres.</summary>
        public double Torque(SubGridBody b) => (b.AccumulatedTorque + SubGridBody.Cross(b.Position - At, b.AccumulatedForce)).Dot(Along);

        /// <summary>Its speed as everybody else reads it.</summary>
        void Go(SubGridBody b) { b.AngularVelocity = Along * Speed; b.LinearVelocity = SubGridBody.Cross(b.AngularVelocity, b.Position - At); }
        void Pose(SubGridBody b, double angle)
        {
            Angle = Handle.CurrentAngleRad = angle; b.RotationQuat = QuaternionD.Multiply(QuaternionD.FromAxisAngle(Along, angle), zero).Normalized();
            b.Position = At + b.RotationQuat.RotateVector(b.LocalCenterOfMass - Local); Go(b);
        }

        // ------------------------------------------------------------------ one step

        double rest, still, look; long posed = -1;

        public void Step(SubGridBody b, IWorldAccessor world, List<SubGridBody> near, double fastest, double dt)
        {
            felt = true; brushes = b.Brushes; Speed = b.AngularVelocity.Dot(Along) + Torque(b) / Inertia(b) * dt;
            double rub = Rub * b.Mass * Air.Gravity / Inertia(b) * dt;
            Speed = System.Math.Abs(Speed) <= rub ? 0 : Speed - System.Math.Sign(Speed) * rub;
            Speed = double.IsFinite(Speed) ? System.Math.Clamp(Speed, -fastest, fastest) : 0;
            double to = Angle + Speed * dt;
            if (to < least || to > most) { to = System.Math.Clamp(to, System.Math.Min(least, Angle), System.Math.Max(most, Angle)); Halt(b, Speed > 0 ? 1 : -1); }
            else if (to == Angle) { }
            // Leaning on something that was there a moment ago, or still is: nothing to work out.
            else if (Stopped != 0 && System.Math.Sign(Speed) == Stopped && leans.Count > 0 && ((look -= dt) > 0 || Held(b, world, near))) { to = Angle; Speed = 0; if (look <= 0) look = .25; }
            else to = Free(b, world, near, to);
            long ver = b.MeshVersion + b.MassVersion;
            if (to != Angle || Speed != 0 || posed != ver) { posed = ver; Pose(b, to); }
            else Go(b);                                                       // ropes have given it a speed that the ground took away again
            if (System.Math.Abs(Angle - rest) * b.BoundingRadius > .01) (rest, still) = (Angle, 0); else still += dt;
        }

        /// <summary>It has not got anywhere for so many seconds.</summary>
        public double Still => still;
        public void Stir() => still = 0;

        void Halt(SubGridBody b, int way)
        {
            double hit = System.Math.Abs(Speed) * Reach(b); if (hit > .5) Handle.Struck = System.Math.Max(Handle.Struck, hit);
            Stopped = way; look = .25; Speed = hit > 1.5 ? -Speed * .1 : 0;
        }

        /// <summary>Turns as far as nothing is in the way.</summary>
        double Free(SubGridBody b, IWorldAccessor world, List<SubGridBody> near, double to)
        {
            var spots = Spots(b); double from = Angle; int parts = System.Math.Clamp((int)System.Math.Ceiling(System.Math.Abs(to - from) * Reach(b) / .3), 1, 8); leans.Clear();
            for (int k = 1; k <= parts; k++)
            {
                double a0 = from + (to - from) * (k - 1) / parts, a1 = from + (to - from) * k / parts;
                foreach (var s in spots)
                    // What was in something already does not count: it was built like that, and has to get out somehow.
                    if (Solid(world, near, Spot(s, a1), out var on) && !Solid(world, near, Spot(s, a0), out _)) leans.Add((s, on));
                if (leans.Count == 0) continue;
                double lo = 0, hi = 1;
                for (int i = 0; i < 8; i++)
                {
                    double mid = (lo + hi) / 2, a = a0 + (a1 - a0) * mid; bool hit = false;
                    foreach (var (s, _) in leans) if (Solid(world, near, Spot(s, a), out _)) { hit = true; break; }
                    if (hit) hi = mid; else lo = mid;
                }
                // A leaning tree can meet a hillside before its hinge releases.
                // Use the first blocked angle, never a joint limit or another body.
                if (Impact.TreeLanding.Pending(b))
                {
                    foreach (var (s, _) in leans)
                    {
                        var point = Spot(s, a0 + (a1 - a0) * hi);
                        double closing = -Speed * SubGridBody.Cross(Along, point - At).Y;
                        if (closing <= 1 || !Solid(world, null, point, out _)) continue;
                        var ground = world.BlockAccessor.GetBlock(point.AsBlockPos, BlockLayersAccess.MostSolid);
                        if (Impact.TreeLanding.Strike(b, ground.Id, point, .5 * Inertia(b) * Speed * Speed)) break;
                    }
                }
                double stop = a0 + (a1 - a0) * lo; Shove(b, stop);
                // Flat on the ledge or upright against the wall it is exactly that, flush with what it was built to fit.
                double square = System.Math.Round(stop / Quarter) * Quarter; return Stopped != 0 && System.Math.Abs(square - stop) * Reach(b) < .03 ? square : stop;
            }
            Stopped = 0; return to;
        }

        /// <summary>It has run into something. Land takes all of its speed, another body only what it does not carry off.</summary>
        void Shove(SubGridBody b, double at)
        {
            SubGridBody other = null; (double, double, double) where = default; foreach (var (s, on) in leans) { if (on == null) { other = null; break; } (other, where) = (on, s); }
            if (other == null || other.IsAnchored) { Halt(b, System.Math.Sign(Speed)); return; }
            var p = Spot(where, at); var n = SubGridBody.Cross(Along, p - At); double arm = n.Length(); if (arm < 1e-6) return; n = n * (System.Math.Sign(Speed) / arm);
            double closing = System.Math.Abs(Speed) * arm - other.VelocityAt(p).Dot(n); if (closing <= 0) return;
            double j = closing / (Give(b, p, n) + other.GiveAt(p, n)); other.Wake(); other.KickAt(p, n * j); Speed += Lever(p, n * -j) / Inertia(b); Stopped = 0;
        }

        bool felt;
        /// <summary>Is what it leans on still there? Asked now and then while it sleeps.</summary>
        public bool Held(SubGridBody b, IWorldAccessor world, List<SubGridBody> near)
        {
            if (!felt)
            {
                // Asleep since before the server started: what was it that it lay on?
                felt = true; var spots = Spots(b); int way = -System.Math.Sign(SubGridBody.Cross(b.Position - At, new Vec3d(0, 1, 0)).Dot(Along));
                foreach (var s in spots) if (Solid(world, near, Spot(s, Angle + way * .03 / System.Math.Max(1, Far(s))), out var on) && !Solid(world, near, Spot(s, Angle), out _)) { leans.Add((s, on)); Stopped = way; }
                // Resting on a hinge limit stop (e.g. a level-stopped air drawbridge with open sky underneath).
                if (Stopped == 0)
                {
                    if (Angle <= least + 1e-4 && way < 0) Stopped = -1;
                    else if (Angle >= most - 1e-4 && way > 0) Stopped = 1;
                }
            }
            if (Stopped == 0 || leans.Count == 0) return true;
            foreach (var (s, _) in leans) if (Solid(world, near, Spot(s, Angle + Stopped * .03 / System.Math.Max(1, Far(s))), out _)) return true;
            return false;
        }

        // ------------------------------------------------------------------ what of it can bump into something

        readonly List<((double X, double Y, double Z) Spot, SubGridBody On)> leans = new();
        (double X, double Y, double Z)[] spots; long shaped = -1; double reach;
        double Reach(SubGridBody b) { Spots(b); return reach; }
        double Far((double X, double Y, double Z) s) { var d = new Vec3d(s.X - Local.X, s.Y - Local.Y, s.Z - Local.Z); return (d - LocalAlong * d.Dot(LocalAlong)).Length(); }

        /// <summary>Corners and middles of its blocks, a little inside of them, so that a deck fits into the gap it was built for.</summary>
        (double X, double Y, double Z)[] Spots(SubGridBody b)
        {
            if (spots != null && shaped == b.ShapeVersion) return spots;
            var all = new Dictionary<(int, int, int), (double, double, double)>(); reach = 1;
            foreach (var c in b.LiveCells())
                foreach (var x in c.Boxes)
                {
                    if (x == null) continue;
                    void Add(double px, double py, double pz)
                    {
                        double mx = (x.X1 + x.X2) / 2, my = (x.Y1 + x.Y2) / 2, mz = (x.Z1 + x.Z2) / 2; var p = new Vec3d(c.X + px, c.Y + py, c.Z + pz);
                        var d = p - Local; d -= LocalAlong * d.Dot(LocalAlong); double far = d.Length(); if (far < Hub) return; if (far > reach) reach = far;
                        d *= Room / far; all.TryAdd(((int)System.Math.Round(p.X * 64), (int)System.Math.Round(p.Y * 64), (int)System.Math.Round(p.Z * 64)),
                            (p.X - d.X - System.Math.Sign(px - mx) * Inset, p.Y - d.Y - System.Math.Sign(py - my) * Inset, p.Z - d.Z - System.Math.Sign(pz - mz) * Inset));
                    }
                    for (int k = 0; k < 8; k++) Add((k & 1) == 0 ? x.X1 : x.X2, (k & 2) == 0 ? x.Y1 : x.Y2, (k & 4) == 0 ? x.Z1 : x.Z2);
                    Add((x.X1 + x.X2) / 2, x.Y1, (x.Z1 + x.Z2) / 2); Add((x.X1 + x.X2) / 2, x.Y2, (x.Z1 + x.Z2) / 2);
                }
            spots = new (double, double, double)[all.Count]; all.Values.CopyTo(spots, 0); shaped = b.ShapeVersion; leans.Clear(); Stopped = 0;
            return spots;
        }

        QuaternionD turned; double turnedTo = double.NaN;
        Vec3d Spot((double X, double Y, double Z) s, double angle)
        {
            if (turnedTo != angle) (turned, turnedTo) = (QuaternionD.Multiply(QuaternionD.FromAxisAngle(Along, angle), zero), angle);
            return At + turned.RotateVector(new Vec3d(s.X - Local.X, s.Y - Local.Y, s.Z - Local.Z));
        }

        readonly BlockPos bp = new(0); bool brushes;
        bool Solid(IWorldAccessor world, List<SubGridBody> near, Vec3d p, out SubGridBody on)
        {
            on = null; bp.Set((int)System.Math.Floor(p.X), (int)System.Math.Floor(p.Y), (int)System.Math.Floor(p.Z));
            var ba = world.BlockAccessor; var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
            if (b != null && b.Id != 0 && !b.IsLiquid() && !(brushes && b.BlockMaterial == EnumBlockMaterial.Leaves) && In(b.GetCollisionBoxes(ba, bp), p.X - bp.X, p.Y - bp.Y, p.Z - bp.Z)) return true;
            if (near == null) return false;
            foreach (var o in near)
            {
                if (p.SquareDistanceTo(o.Position) > (o.BoundingRadius + 1) * (o.BoundingRadius + 1)) continue;
                var l = o.WorldToLocal(p); int x = (int)System.Math.Floor(l.X), y = (int)System.Math.Floor(l.Y), z = (int)System.Math.Floor(l.Z);
                if (In(o.Boxes(x, y, z), l.X - x, l.Y - y, l.Z - z)) { on = o; return true; }
            }
            return false;
        }
        static bool In(Cuboidf[] boxes, double x, double y, double z)
        {
            if (boxes != null) foreach (var b in boxes) if (b != null && x >= b.X1 && x <= b.X2 && y >= b.Y1 && y <= b.Y2 && z >= b.Z1 && z <= b.Z2) return true;
            return false;
        }

        /// <summary>Everything it reaches is there. In a part of the world that is not loaded there is nothing to lie on.</summary>
        public bool Loaded(SubGridBody b, IWorldAccessor world)
        {
            double r = Reach(b); var ba = world.BlockAccessor;
            for (int x = (int)System.Math.Floor(At.X - r) >> 5; x <= (int)System.Math.Floor(At.X + r) >> 5; x++) for (int z = (int)System.Math.Floor(At.Z - r) >> 5; z <= (int)System.Math.Floor(At.Z + r) >> 5; z++)
            { bp.Set((x << 5) + 1, (int)At.Y, (z << 5) + 1); if (ba.GetChunkAtBlockPos(bp) == null) return false; }
            return true;
        }
    }
}
