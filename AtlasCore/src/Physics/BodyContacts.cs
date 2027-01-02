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
        static readonly V3[] Samples =
        {
            new(0.15, 0.2, 0.15), new(0.85, 0.2, 0.15), new(0.15, 0.2, 0.85), new(0.85, 0.2, 0.85), new(0.5, 0.8, 0.5)
        };
        static readonly V3[] SimpleSamples = { new(0.5, 0.5, 0.5) };

        struct Hits
        {
            public int Land, Bodies;
            public SubGridBody Other;
            public double Nx, Nz;
            public V3 Point, Local;
            public (int X,int Y,int Z) Cell;
            public V3 LandPoint;
            public (int X, int Y, int Z) LandCell;
            public EnumBlockMaterial LandMaterial;
            public double LandLead;
            public bool LandWetBand;
            public readonly int Total => Land + Bodies;
        }

        public static void Resolve(SubGridBody body, Vec3d fromPos, QuaternionD fromRot, IWorldAccessor world, Land land, List<SubGridBody> near)
        {
            var toPos = body.Position;
            var toRot = body.RotationQuat;
            var wanted = Count(body, toPos, toRot, world, land, near);
            if (wanted.Total == 0) return;
            var before = Count(body, fromPos, fromRot, world, land, near);

            if (wanted.Total > before.Total)
            {
                bool pair = wanted.Other != null && wanted.Bodies > before.Bodies &&
                    world.Api.ModLoader.GetModSystem<Impact.KineticImpacts>()?.Pair(body, wanted.Other, wanted.Point, wanted.Local, wanted.Cell) == true;
                double dx = toPos.X - fromPos.X, dz = toPos.Z - fromPos.Z;
                bool xFirst = System.Math.Abs(dx) >= System.Math.Abs(dz);
                bool keepX = false, keepZ = false, keepRot = false, blockedY = false;
                // Only the rise or fall may be what is blocked: then everything else goes on.
                if (System.Math.Abs(toPos.Y - fromPos.Y) > 1e-9)
                {
                    bool level = Count(body, new Vec3d(toPos.X, fromPos.Y, toPos.Z), toRot, world, land, near).Total <= before.Total;
                    bool upright = !level && Count(body, new Vec3d(fromPos.X, toPos.Y, fromPos.Z), fromRot, world, land, near).Total <= before.Total;
                    if (!upright)
                    {
                        blockedY = true;
                        double vyBefore = body.LinearVelocity.Y;
                        toPos = new Vec3d(toPos.X, fromPos.Y, toPos.Z);
                        if (!pair) body.LinearVelocity = new Vec3d(body.LinearVelocity.X, 0.0, body.LinearVelocity.Z);
                        if (level)
                        {
                            if (wanted.Land > before.Land && System.Math.Abs(vyBefore) >= 0.5)
                                body.RecordTerrainStrike(new Api.TerrainStrike(new BlockPos(wanted.LandCell.X, wanted.LandCell.Y, wanted.LandCell.Z, 0), Rope.Of(wanted.LandPoint), System.Math.Abs(vyBefore), body.Mass, wanted.LandMaterial));
                            body.Position = toPos;
                            if (before.Total > 0) EaseOut(body, world, land, near);
                            return;
                        }
                    }
                }
                var vBeforeHit = wanted.Land > before.Land ? body.VelocityAt(Rope.Of(wanted.LandPoint)) : null;
                foreach (var (x, z, rot) in new[] { (xFirst, !xFirst, true), (!xFirst, xFirst, true), (true, true, false), (xFirst, !xFirst, false), (!xFirst, xFirst, false), (false, false, true) })
                {
                    var p = new Vec3d(x ? toPos.X : fromPos.X, toPos.Y, z ? toPos.Z : fromPos.Z);
                    if (Count(body, p, rot ? toRot : fromRot, world, land, near).Total > before.Total) continue;
                    (keepX, keepZ, keepRot) = (x, z, rot);
                    break;
                }
                // A body lying against something pivots around the point it touches: turning needs a little room to step back.
                var stepBack = new Vec3d(0, 0, 0);
                double away = System.Math.Sqrt(wanted.Nx * wanted.Nx + wanted.Nz * wanted.Nz);
                if (!keepRot && !body.Simple && away > 1e-6)
                    foreach (double d in new[] { 0.02, 0.06 })
                    {
                        var p = new Vec3d(fromPos.X + wanted.Nx / away * d, toPos.Y, fromPos.Z + wanted.Nz / away * d);
                        if (Count(body, p, toRot, world, land, near).Total > before.Total) continue;
                        (keepX, keepZ, keepRot) = (false, false, true);
                        stepBack = new Vec3d(p.X - fromPos.X, 0, p.Z - fromPos.Z);
                        break;
                    }
                body.Position = new Vec3d((keepX ? toPos.X : fromPos.X) + stepBack.X, toPos.Y, (keepZ ? toPos.Z : fromPos.Z) + stepBack.Z);
                if (!keepRot)
                {
                    body.RotationQuat = fromRot;
                    if (!pair) body.AngularVelocity = new Vec3d(body.AngularVelocity.X, -0.1 * body.AngularVelocity.Y, body.AngularVelocity.Z);
                }
                var v = body.LinearVelocity;
                if (wanted.Land > before.Land && vBeforeHit != null)
                {
                    double bx = keepX ? 0.0 : vBeforeHit.X;
                    double by = blockedY ? vBeforeHit.Y : 0.0;
                    double bz = keepZ ? 0.0 : vBeforeHit.Z;
                    double impactSpeed = System.Math.Sqrt(bx * bx + by * by + bz * bz);
                    if (impactSpeed >= 0.5)
                        body.RecordTerrainStrike(new Api.TerrainStrike(new BlockPos(wanted.LandCell.X, wanted.LandCell.Y, wanted.LandCell.Z, 0), Rope.Of(wanted.LandPoint), impactSpeed, body.Mass, wanted.LandMaterial));
                }
                if (pair) return;
                if (wanted.Other != null && wanted.Bodies > before.Bodies) Bump(body, wanted.Other, wanted.Nx, wanted.Nz);
                else body.LinearVelocity = new Vec3d(keepX ? v.X : -0.1 * v.X, v.Y, keepZ ? v.Z : -0.1 * v.Z);
            }

            if (before.Total > 0 && !body.Simple) EaseOut(body, world, land, near);
        }

        /// <summary>A body that starts inside something (built touching a wall, say) is eased out sideways.</summary>
        static void EaseOut(SubGridBody body, IWorldAccessor world, Land land, List<SubGridBody> near)
        {
            var now = Count(body, body.Position, body.RotationQuat, world, land, near);
            double len = System.Math.Sqrt(now.Nx * now.Nx + now.Nz * now.Nz);
            if (now.Total == 0 || len < 1e-4) return;
            var p = new Vec3d(body.Position.X + now.Nx / len * 0.04, body.Position.Y, body.Position.Z + now.Nz / len * 0.04);
            if (Count(body, p, body.RotationQuat, world, land, near).Total <= now.Total) body.Position = p;
        }

        static void Bump(SubGridBody a, SubGridBody b, double nx, double nz)
        {
            double len = System.Math.Sqrt(nx * nx + nz * nz);
            if (len < 1e-6) return;
            nx /= len; nz /= len;                                   // from b towards a
            double closing = (a.LinearVelocity.X - b.LinearVelocity.X) * nx + (a.LinearVelocity.Z - b.LinearVelocity.Z) * nz;
            if (closing >= 0) return;
            bool fixedB = b.IsAnchored || b.Axle != null;
            double ia = 1.0 / a.Moves, ib = fixedB ? 0.0 : 1.0 / b.Moves;
            double j = -1.1 * closing / (ia + ib);
            a.LinearVelocity = new Vec3d(a.LinearVelocity.X + j * ia * nx, a.LinearVelocity.Y, a.LinearVelocity.Z + j * ia * nz);
            if (fixedB) return;
            b.LinearVelocity = new Vec3d(b.LinearVelocity.X - j * ib * nx, b.LinearVelocity.Y, b.LinearVelocity.Z - j * ib * nz);
            b.Wake();
        }

        static Hits Count(SubGridBody body, Vec3d pos, QuaternionD rot, IWorldAccessor world, Land land, List<SubGridBody> near)
        {
            var hits = new Hits(); var map = body.Map; var turn = new M3(rot); V3 at = Rope.Of(pos), com = Rope.Of(body.LocalCenterOfMass);
            var bp = new BlockPos(0);
            var ba = world.BlockAccessor;
            if (near == null) { var mid = turn.Out(map.Mid - com); var room = turn.Room(map.Half); if (!land.Any(at + mid - room, at + mid + room)) return hits; }
            foreach (var chunk in map.Chunks)
            {
                if (chunk.Outer == chunk.OuterEnd) continue;
                var mid = turn.Out(chunk.Mid - com); var room = turn.Room(chunk.Half); bool ground = land.Any(at + mid - room, at + mid + room); List<SubGridBody> by = null;
                if (near != null) foreach (var o in near) if (o.Map.Near(o.Turn.In(at + mid - Rope.Of(o.Position)) + Rope.Of(o.LocalCenterOfMass), o.Turn.RoomIn(room + new V3(.1, .1, .1)))) (by ??= new()).Add(o);
                if (!ground && by == null) continue;
                var samples = body.Simple ? SimpleSamples : Samples;
                int outerStep = body.Simple && map.Outer.Length > 48 ? System.Math.Max(1, map.Outer.Length / 48) : 1;
                for (int i = chunk.Outer; i < chunk.OuterEnd; i += outerStep)
                {
                    var c = map.Outer[i]; Cuboidd hung = null; map.HungAt?.TryGetValue(c, out hung);
                    foreach (var spot in samples)
                    {
                        var s = hung == null ? spot : new V3(hung.X1 + (hung.X2 - hung.X1) * spot.X, hung.Y1 + (hung.Y2 - hung.Y1) * spot.Y, hung.Z1 + (hung.Z2 - hung.Z1) * spot.Z);
                        var r = turn.Out(c.X + s.X - com.X, c.Y + s.Y - com.Y, c.Z + s.Z - com.Z); var w = at + r;
                        if (ground)
                        {
                            int bx = (int)System.Math.Floor(w.X), y = (int)System.Math.Floor(w.Y), bz = (int)System.Math.Floor(w.Z);
                            if (land.Solid(bx, y, bz))
                            {
                                bp.Set(bx, y, bz);
                                var blk = ba.GetBlock(bp, BlockLayersAccess.MostSolid);
                                if (blk != null && blk.Id != 0 && !blk.IsLiquid() && !(body.Brushes && blk.BlockMaterial == EnumBlockMaterial.Leaves) && blk.GetCollisionBoxes(ba, bp) is var boxes && Inside(boxes, w.X - bx, w.Y - y, w.Z - bz) && !((body.Decks != null || body.Footing.Level == 0 && !body.Footing.Afloat) && (map.Wheels != null && map.Wheels.Contains(c) ? GroundContacts.Filled(boxes, w.X - bx, w.Z - bz) - (w.Y - y) < GroundContacts.Kerb - .2 : GroundContacts.Sill(boxes, w.Y - y, body.Decks != null ? .35 : .08)) && !land.Solid(bx, y + 1, bz)))
                                {
                                    hits.Land++; hits.Nx -= r.X; hits.Nz -= r.Z;
                                    // For floating/submerged bodies, prioritize underwater/waterline contacts over upper-rail contacts; otherwise pick forward-most along velocity.
                                    bool wetBand = body.SubmergedBlocks > 0 && double.IsFinite(body.WaterSurfaceY) && w.Y <= body.WaterSurfaceY + 0.85;
                                    double lead = r.X * body.LinearVelocity.X + r.Y * body.LinearVelocity.Y + r.Z * body.LinearVelocity.Z - r.Y * 0.02;
                                    if (hits.Land == 1 || (wetBand && !hits.LandWetBand) || (wetBand == hits.LandWetBand && lead > hits.LandLead))
                                    {
                                        hits.LandWetBand = wetBand;
                                        hits.LandLead = lead;
                                        hits.LandPoint = w;
                                        hits.LandCell = (c.X, c.Y, c.Z);
                                        hits.LandMaterial = blk.BlockMaterial;
                                    }
                                }
                            }
                        }
                        if (by == null) continue;
                        foreach (var other in by)
                        {
                            double reach = other.BoundingRadius + 1.0; var o = w - Rope.Of(other.Position);
                            if (o.Dot(o) > reach * reach) continue;
                            var l = other.Turn.In(o) + Rope.Of(other.LocalCenterOfMass);
                            if (!other.Map.Fills(l)) continue;
                            hits.Bodies++;
                            hits.Other = other;
                            hits.Point = w;
                            hits.Local = l;
                            hits.Cell = (c.X,c.Y,c.Z);
                            hits.Nx -= r.X; hits.Nz -= r.Z;
                        }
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
