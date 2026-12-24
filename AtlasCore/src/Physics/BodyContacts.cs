using System.Collections.Generic;
using AtlasCore.Math;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// Keeps any body from moving through solid land and through other bodies. A step that would push more of the
    /// body into something solid is reduced to the part of the step that does not (stop rising or falling, slide along
    /// X or Z, turn only, or stay), so it stops at a wall or a ceiling, slides along it and bumps other bodies away.
    /// </summary>
    internal static class BodyContacts
    {
        // Low corners feel ground that is only just higher than the underside; the high centre feels overhangs.
        static readonly Vec3d[] Samples =
        {
            new(0.15, 0.2, 0.15), new(0.85, 0.2, 0.15), new(0.15, 0.2, 0.85), new(0.85, 0.2, 0.85), new(0.5, 0.8, 0.5)
        };

        struct Hits
        {
            public int Land, Bodies;
            public SubGridBody Other;
            public double Nx, Nz;
            public readonly int Total => Land + Bodies;
        }

        public static void Resolve(SubGridBody body, Vec3d fromPos, QuaternionD fromRot, IWorldAccessor world, List<SubGridBody> near)
        {
            var toPos = body.Position;
            var toRot = body.RotationQuat;
            var wanted = Count(body, toPos, toRot, world, near);
            if (wanted.Total == 0) return;
            var before = Count(body, fromPos, fromRot, world, near);

            if (wanted.Total > before.Total)
            {
                double dx = toPos.X - fromPos.X, dz = toPos.Z - fromPos.Z;
                bool xFirst = System.Math.Abs(dx) >= System.Math.Abs(dz);
                bool keepX = false, keepZ = false, keepRot = false;
                // Only the rise or fall may be what is blocked: then everything else goes on.
                if (System.Math.Abs(toPos.Y - fromPos.Y) > 1e-9)
                {
                    bool level = Count(body, new Vec3d(toPos.X, fromPos.Y, toPos.Z), toRot, world, near).Total <= before.Total;
                    bool upright = !level && Count(body, new Vec3d(fromPos.X, toPos.Y, fromPos.Z), fromRot, world, near).Total <= before.Total;
                    if (!upright)
                    {
                        toPos = new Vec3d(toPos.X, fromPos.Y, toPos.Z);
                        body.LinearVelocity = new Vec3d(body.LinearVelocity.X, 0.0, body.LinearVelocity.Z);
                        if (level) { body.Position = toPos; if (before.Total > 0) EaseOut(body, world, near); return; }
                    }
                }
                foreach (var (x, z, rot) in new[] { (xFirst, !xFirst, true), (!xFirst, xFirst, true), (true, true, false), (xFirst, !xFirst, false), (!xFirst, xFirst, false), (false, false, true) })
                {
                    var p = new Vec3d(x ? toPos.X : fromPos.X, toPos.Y, z ? toPos.Z : fromPos.Z);
                    if (Count(body, p, rot ? toRot : fromRot, world, near).Total > before.Total) continue;
                    (keepX, keepZ, keepRot) = (x, z, rot);
                    break;
                }
                // A body lying against something pivots around the point it touches: turning needs a little room to step back.
                var stepBack = new Vec3d(0, 0, 0);
                double away = System.Math.Sqrt(wanted.Nx * wanted.Nx + wanted.Nz * wanted.Nz);
                if (!keepRot && away > 1e-6)
                    foreach (double d in new[] { 0.02, 0.06 })
                    {
                        var p = new Vec3d(fromPos.X + wanted.Nx / away * d, toPos.Y, fromPos.Z + wanted.Nz / away * d);
                        if (Count(body, p, toRot, world, near).Total > before.Total) continue;
                        (keepX, keepZ, keepRot) = (false, false, true);
                        stepBack = new Vec3d(p.X - fromPos.X, 0, p.Z - fromPos.Z);
                        break;
                    }
                body.Position = new Vec3d((keepX ? toPos.X : fromPos.X) + stepBack.X, toPos.Y, (keepZ ? toPos.Z : fromPos.Z) + stepBack.Z);
                if (!keepRot)
                {
                    body.RotationQuat = fromRot;
                    body.AngularVelocity = new Vec3d(body.AngularVelocity.X, -0.1 * body.AngularVelocity.Y, body.AngularVelocity.Z);
                }
                var v = body.LinearVelocity;
                if (wanted.Other != null && wanted.Bodies > before.Bodies) Bump(body, wanted.Other, wanted.Nx, wanted.Nz);
                else body.LinearVelocity = new Vec3d(keepX ? v.X : -0.1 * v.X, v.Y, keepZ ? v.Z : -0.1 * v.Z);
            }

            if (before.Total > 0) EaseOut(body, world, near);
        }

        /// <summary>A body that starts inside something (built touching a wall, say) is eased out sideways.</summary>
        static void EaseOut(SubGridBody body, IWorldAccessor world, List<SubGridBody> near)
        {
            var now = Count(body, body.Position, body.RotationQuat, world, near);
            double len = System.Math.Sqrt(now.Nx * now.Nx + now.Nz * now.Nz);
            if (now.Total == 0 || len < 1e-4) return;
            var p = new Vec3d(body.Position.X + now.Nx / len * 0.04, body.Position.Y, body.Position.Z + now.Nz / len * 0.04);
            if (Count(body, p, body.RotationQuat, world, near).Total <= now.Total) body.Position = p;
        }

        static void Bump(SubGridBody a, SubGridBody b, double nx, double nz)
        {
            double len = System.Math.Sqrt(nx * nx + nz * nz);
            if (len < 1e-6) return;
            nx /= len; nz /= len;                                   // from b towards a
            double closing = (a.LinearVelocity.X - b.LinearVelocity.X) * nx + (a.LinearVelocity.Z - b.LinearVelocity.Z) * nz;
            if (closing >= 0) return;
            double ia = 1.0 / a.Mass, ib = b.IsAnchored ? 0.0 : 1.0 / b.Mass;
            double j = -1.1 * closing / (ia + ib);
            a.LinearVelocity = new Vec3d(a.LinearVelocity.X + j * ia * nx, a.LinearVelocity.Y, a.LinearVelocity.Z + j * ia * nz);
            if (b.IsAnchored) return;
            b.LinearVelocity = new Vec3d(b.LinearVelocity.X - j * ib * nx, b.LinearVelocity.Y, b.LinearVelocity.Z - j * ib * nz);
            b.Wake();
        }

        static Hits Count(SubGridBody body, Vec3d pos, QuaternionD rot, IWorldAccessor world, List<SubGridBody> near)
        {
            var hits = new Hits();
            var com = body.LocalCenterOfMass;
            var bp = new BlockPos(0);
            var ba = world.BlockAccessor;
            foreach (var (cx, cy, cz) in body.OuterCells())
            {
                foreach (var s in Samples)
                {
                    var r = rot.RotateVector(new Vec3d(cx + s.X - com.X, cy + s.Y - com.Y, cz + s.Z - com.Z));
                    double wx = pos.X + r.X, wy = pos.Y + r.Y, wz = pos.Z + r.Z;
                    bp.Set((int)System.Math.Floor(wx), (int)System.Math.Floor(wy), (int)System.Math.Floor(wz));
                    var blk = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                    if (blk != null && blk.Id != 0 && !blk.IsLiquid() && Inside(blk.GetCollisionBoxes(ba, bp), wx - bp.X, wy - bp.Y, wz - bp.Z))
                    {
                        hits.Land++;
                        hits.Nx -= r.X; hits.Nz -= r.Z;
                    }
                    if (near == null) continue;
                    foreach (var other in near)
                    {
                        double reach = other.BoundingRadius + 1.0, ox = wx - other.Position.X, oy = wy - other.Position.Y, oz = wz - other.Position.Z;
                        if (ox * ox + oy * oy + oz * oz > reach * reach) continue;
                        var l = other.WorldToLocal(new Vec3d(wx, wy, wz));
                        if (!other.HasCell((int)System.Math.Floor(l.X), (int)System.Math.Floor(l.Y), (int)System.Math.Floor(l.Z))) continue;
                        hits.Bodies++;
                        hits.Other = other;
                        hits.Nx -= r.X; hits.Nz -= r.Z;
                    }
                }
            }
            return hits;
        }

        static bool Inside(Cuboidf[] boxes, double x, double y, double z)
        {
            if (boxes == null) return false;
            foreach (var b in boxes)
                if (b != null && x >= b.X1 && x <= b.X2 && y >= b.Y1 && y <= b.Y2 && z >= b.Z1 && z <= b.Z2) return true;
            return false;
        }
    }
}
