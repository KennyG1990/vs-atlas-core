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
        struct Contact { public Vec3d R, Ro, N; public double Depth, Push, Kn, Kt; public Vec3d Rub; public SubGridBody On; }

        public static bool Solve(SubGridBody body, IWorldAccessor world, List<SubGridBody> near, double dt)
        {
            var hits = new List<Contact>();
            var ba = world.BlockAccessor; var bp = new BlockPos(0);
            var com = body.LocalCenterOfMass;
            foreach (var (fx, fy, fz) in body.Map.Feet)
            {
                var r = body.RotationQuat.RotateVector(new Vec3d(fx - com.X, fy - com.Y, fz - com.Z));
                var p = body.Position + r;
                // Look a little inwards, so that a hull lying along a wall does not stand on the wall.
                double qx = p.X - System.Math.Sign(r.X) * .1, qz = p.Z - System.Math.Sign(r.Z) * .1;
                double top = double.NegativeInfinity;
                int y0 = (int)System.Math.Floor(p.Y - .02);
                for (int y = y0; y <= y0 + 1; y++)
                {
                    bp.Set((int)System.Math.Floor(qx), y, (int)System.Math.Floor(qz));
                    var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                    double was = top;
                    if (b != null && b.Id != 0 && !b.IsLiquid() && b.GetCollisionBoxes(ba, bp) is { } boxes)
                        foreach (var x in boxes)
                            if (x != null && qx - bp.X >= x.X1 && qx - bp.X <= x.X2 && qz - bp.Z >= x.Z1 && qz - bp.Z <= x.Z2 && (y == y0 ? y + x.Y1 <= p.Y + .02 : x.Y1 < .01 && top > y - .01))
                                top = System.Math.Max(top, y + x.Y2);
                    if (top == was) break;
                }
                if (top - p.Y > -.02 && top - p.Y < 1.35) hits.Add(new Contact { R = r, N = new Vec3d(0, 1, 0), Depth = top - p.Y });
                if (near == null) continue;
                foreach (var o in near)
                {
                    if (p.SquareDistanceTo(o.Position) > (o.BoundingRadius + 1) * (o.BoundingRadius + 1)) continue;
                    var l = o.WorldToLocal(new Vec3d(qx, p.Y, qz));
                    int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y - .02), cz = (int)System.Math.Floor(l.Z);
                    foreach (var x in o.Boxes(cx, cy, cz))
                    {
                        double d = cy + x.Y2 - l.Y;
                        if (l.X - cx < x.X1 || l.X - cx > x.X2 || l.Z - cz < x.Z1 || l.Z - cz > x.Z2 || d < -.02 || d > .6 || o.HasCell(cx, cy + 1, cz)) continue;
                        hits.Add(new Contact { R = r, Ro = p - o.Position, N = o.RotationQuat.RotateVector(new Vec3d(0, 1, 0)), Depth = d, On = o });
                    }
                }
            }
            foreach (var (fx, fy, fz) in body.Map.Rim)
            {
                var r = body.RotationQuat.RotateVector(new Vec3d(fx - com.X, fy - com.Y, fz - com.Z));
                var p = body.Position + r;
                var v = body.LinearVelocity + SubGridBody.Cross(body.AngularVelocity, r);
                var q = p + v * dt;                                                   // where this corner would be a step from now
                int bx = (int)System.Math.Floor(q.X), by = (int)System.Math.Floor(q.Y), bz = (int)System.Math.Floor(q.Z);
                bp.Set(bx, by, bz);
                var b = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                if (b != null && b.Id != 0 && !b.IsLiquid() && b.GetCollisionBoxes(ba, bp) is { } boxes)
                {
                    bool Open(int dx, int dy, int dz)
                    {
                        bp.Set(bx + dx, by + dy, bz + dz);
                        var next = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                        if (next == null || next.Id == 0 || next.IsLiquid() || next.GetCollisionBoxes(ba, bp) is not { } there) return true;
                        double nx = dx < 0 ? .999 : dx > 0 ? .001 : q.X - bx, ny = dy < 0 ? .999 : dy > 0 ? .001 : q.Y - by, nz = dz < 0 ? .999 : dz > 0 ? .001 : q.Z - bz;
                        foreach (var t in there) if (t != null && nx >= t.X1 && nx <= t.X2 && ny >= t.Y1 && ny <= t.Y2 && nz >= t.Z1 && nz <= t.Z2) return false;
                        return true;
                    }
                    if (WayOut(boxes, q.X - bx, q.Y - by, q.Z - bz, Open, out var n, out double d)) hits.Add(new Contact { R = r, N = n, Depth = d + v.Dot(n) * dt });
                }
                if (near == null) continue;
                foreach (var o in near)
                {
                    if (q.SquareDistanceTo(o.Position) > (o.BoundingRadius + 1) * (o.BoundingRadius + 1)) continue;
                    var ro = p - o.Position;
                    var rel = v - o.LinearVelocity - SubGridBody.Cross(o.AngularVelocity, ro);
                    var l = o.WorldToLocal(p + rel * dt);
                    int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y), cz = (int)System.Math.Floor(l.Z);
                    if (!WayOut(o.Boxes(cx, cy, cz), l.X - cx, l.Y - cy, l.Z - cz, (dx, dy, dz) => !o.HasCell(cx + dx, cy + dy, cz + dz), out var n, out double d)) continue;
                    n = o.RotationQuat.RotateVector(n);
                    hits.Add(new Contact { R = r, Ro = ro, N = n, Depth = d + rel.Dot(n) * dt, On = o });
                }
            }
            if (hits.Count == 0) return false;

            static double Give(SubGridBody b, Vec3d r, Vec3d n) => 1 / b.Mass + SubGridBody.Cross(b.Spin(SubGridBody.Cross(r, n)), r).Dot(n);
            var c = hits.ToArray();
            for (int i = 0; i < c.Length; i++)
            {
                ref var h = ref c[i];
                var side = System.Math.Abs(h.N.X) < .7 ? new Vec3d(1, 0, 0) : new Vec3d(0, 0, 1);
                h.Kn = Give(body, h.R, h.N); h.Kt = Give(body, h.R, side);
                if (h.On is { IsAnchored: false } o) { h.Kn += Give(o, h.Ro, h.N); h.Kt += Give(o, h.Ro, side); }
                h.Rub = new Vec3d();
            }
            void Kick(ref Contact h, Vec3d j)
            {
                body.LinearVelocity = body.LinearVelocity + j * (1 / body.Mass);
                body.AngularVelocity = body.AngularVelocity + body.Spin(SubGridBody.Cross(h.R, j));
                if (h.On is not { IsAnchored: false } o) return;
                o.LinearVelocity = o.LinearVelocity - j * (1 / o.Mass);
                o.AngularVelocity = o.AngularVelocity - o.Spin(SubGridBody.Cross(h.Ro, j));
            }
            for (int round = 0; round < 10; round++)
                for (int i = 0; i < c.Length; i++)
                {
                    ref var h = ref c[i];
                    Vec3d Slip(ref Contact k) => body.LinearVelocity + SubGridBody.Cross(body.AngularVelocity, k.R) - (k.On == null ? new Vec3d() : k.On.LinearVelocity + SubGridBody.Cross(k.On.AngularVelocity, k.Ro));
                    double want = h.Depth > .004 ? System.Math.Min(2.0, (h.Depth - .004) * .2 / dt) : h.Depth < 0 ? h.Depth / dt : 0;
                    double push = System.Math.Max(0, h.Push + (want - Slip(ref h).Dot(h.N)) / h.Kn);
                    Kick(ref h, h.N * (push - h.Push));
                    h.Push = push;
                    var v = Slip(ref h); var t = v - h.N * v.Dot(h.N);
                    var rub = h.Rub - t * (1 / h.Kt);
                    double len = rub.Length(), most = Friction * h.Push;
                    if (len > most) rub = most <= 0 ? new Vec3d() : rub * (most / len);
                    Kick(ref h, rub - h.Rub);
                    h.Rub = rub;
                }
            bool held = false;
            foreach (var h in c) { held |= h.Push > 0 && h.N.Y > .5; if (h.Push > 0 && h.On is { IsAnchored: false } o && o.IsSleeping) o.Wake(); }
            return held;
        }

        /// <summary>
        /// The shortest way out of a solid block for a point inside it, sideways or down, through a side with nothing behind it.
        /// False when the point is outside, or when up is shorter: then it stands on the block, which is the feet's business.
        /// </summary>
        static bool WayOut(Cuboidf[] boxes, double x, double y, double z, System.Func<int, int, int, bool> open, out Vec3d normal, out double depth)
        {
            normal = null; depth = double.MaxValue;
            foreach (var b in boxes)
            {
                if (b == null || x < b.X1 || x > b.X2 || y < b.Y1 || y > b.Y2 || z < b.Z1 || z > b.Z2) continue;
                void Try(double d, bool edge, int dx, int dy, int dz, ref Vec3d n, ref double best) { if (d < best && (!edge || open(dx, dy, dz))) { best = d; n = new Vec3d(dx, dy, dz); } }
                Try(b.Y2 - y, b.Y2 > .99, 0, 1, 0, ref normal, ref depth);
                Try(x - b.X1, b.X1 < .01, -1, 0, 0, ref normal, ref depth); Try(b.X2 - x, b.X2 > .99, 1, 0, 0, ref normal, ref depth);
                Try(z - b.Z1, b.Z1 < .01, 0, 0, -1, ref normal, ref depth); Try(b.Z2 - z, b.Z2 > .99, 0, 0, 1, ref normal, ref depth);
                Try(y - b.Y1, b.Y1 < .01, 0, -1, 0, ref normal, ref depth);
            }
            return normal != null && normal.Y < .5;
        }
    }
}
