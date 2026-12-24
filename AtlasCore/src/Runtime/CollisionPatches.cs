using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Math;
using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Surgical Harmony patches for moving-deck entity collision, safe sneaking at deck edges, carry stepping, and raycasts.
    /// </summary>
    internal static class CollisionPatches
    {
        public const string HarmonyId = "atlasphysics.runtime";
        static Harmony harmony;
        static readonly object patchGate = new();
        static int refCount;
        sealed class SideBox { public EnumAppSide Side; }
        static readonly ConditionalWeakTable<IBlockAccessor, SideBox> accessorSides = new();
        static readonly ConcurrentDictionary<Type, FieldInfo> worldAccessorFields = new();

        static SideRegistry ResolveRegistry(IBlockAccessor blockAccessor)
        {
            if (blockAccessor == null) return null;
            if (ReferenceEquals(blockAccessor, AtlasGridRegistry.ServerBlockAccessor))
                return AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (ReferenceEquals(blockAccessor, AtlasGridRegistry.ClientBlockAccessor))
                return AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (accessorSides.TryGetValue(blockAccessor, out var cached))
                return AtlasGridRegistry.ForSide(cached.Side);

            var t = blockAccessor.GetType();
            var fi = worldAccessorFields.GetOrAdd(t, tp =>
                tp.GetField("worldAccessor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));
            if (fi?.GetValue(blockAccessor) is IWorldAccessor wa)
            {
                accessorSides.AddOrUpdate(blockAccessor, new SideBox { Side = wa.Side });
                return AtlasGridRegistry.ForSide(wa.Side);
            }
            return null;
        }

        public static void Install()
        {
            lock (patchGate)
            {
                refCount++;
                if (harmony != null) return;
                harmony = new Harmony(HarmonyId);

                var applyTerrain = AccessTools.Method(typeof(CollisionTester), nameof(CollisionTester.ApplyTerrainCollision),
                    new[] { typeof(Entity), typeof(EntityPos), typeof(float), typeof(Vec3d).MakeByRefType(), typeof(float), typeof(float) });
                if (applyTerrain != null)
                    harmony.Patch(applyTerrain, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterApplyTerrainCollision)));

                var isColliding = AccessTools.Method(typeof(CollisionTester), nameof(CollisionTester.IsColliding),
                    new[] { typeof(IBlockAccessor), typeof(Cuboidf), typeof(Vec3d), typeof(bool) });
                if (isColliding != null)
                    harmony.Patch(isColliding, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterIsColliding)));
            }
        }

        public static void Uninstall()
        {
            lock (patchGate)
            {
                refCount = System.Math.Max(0, refCount - 1);
                if (refCount == 0 && harmony != null)
                {
                    harmony.UnpatchAll(HarmonyId);
                    harmony = null;
                }
            }
        }

        static void AfterApplyTerrainCollision(Entity entity, EntityPos entityPos, float dtFactor, ref Vec3d newPosition, float stepHeight, float yExtra)
        {
            if (entity?.World == null || entityPos == null || newPosition == null || entityPos.Dimension != 0) return;
            var reg = AtlasGridRegistry.ForSide(entity.Api?.Side);
            if (reg == null || reg.Bodies.IsEmpty) return;

            var box = entity.CollisionBox;
            if (box == null) return;

            double hw = System.Math.Max(System.Math.Abs(box.X1), System.Math.Abs(box.X2));
            double hd = System.Math.Max(System.Math.Abs(box.Z1), System.Math.Abs(box.Z2));
            double footBias = System.Math.Max(0.28, hw * 0.85);
            double footBiasZ = System.Math.Max(0.28, hd * 0.85);
            double entHeight = System.Math.Max(0.5, box.Y2 - box.Y1);

            var startW = new Vec3d(entityPos.X, entityPos.Y, entityPos.Z);
            var endW = new Vec3d(newPosition.X, newPosition.Y, newPosition.Z);
            double stepLimit = System.Math.Max(0.55, stepHeight);

            SubGridBody bestBody = null;
            Vec3d bestEndL = null;
            double bestTopW = double.MinValue;

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                double maxDist = body.BoundingRadius + 3.0;
                if (endW.SquareDistanceTo(body.Position) > maxDist * maxDist) continue;

                var sL = body.WorldToLocal(startW);
                var eL = body.WorldToLocal(endW);

                // Resolve horizontal wall collision against blocks waist-to-head high before deck support check.
                bool wallMoved = ResolveHorizontalWalls(body, ref eL, hw, hd, entHeight);

                int lx0 = (int)System.Math.Floor(eL.X - footBias);
                int lx1 = (int)System.Math.Floor(eL.X + footBias);
                int lz0 = (int)System.Math.Floor(eL.Z - footBiasZ);
                int lz1 = (int)System.Math.Floor(eL.Z + footBiasZ);
                int lyMin = (int)System.Math.Floor(eL.Y - 0.5);
                int lyMax = (int)System.Math.Floor(System.Math.Max(sL.Y, eL.Y) + stepLimit);

                double localDeckTop = double.MinValue;
                for (int lx = lx0; lx <= lx1; lx++)
                {
                    for (int lz = lz0; lz <= lz1; lz++)
                    {
                        for (int ly = lyMin; ly <= lyMax; ly++)
                        {
                            if (!body.TryGetCell(lx, ly, lz, out _)) continue;
                            double blockTop = ly + 1.0;
                            if (sL.Y + 0.08 >= blockTop - stepLimit && eL.Y <= blockTop + 0.06 && entityPos.Motion.Y <= 0.12)
                            {
                                if (blockTop > localDeckTop) localDeckTop = blockTop;
                            }
                        }
                    }
                }

                if (localDeckTop > double.MinValue)
                {
                    var candL = new Vec3d(eL.X, localDeckTop, eL.Z);
                    var candW = body.LocalToWorld(candL);
                    if (candW.Y > bestTopW)
                    {
                        bestTopW = candW.Y;
                        bestBody = body;
                        bestEndL = candL;
                    }
                }
                else if (wallMoved)
                {
                    endW = body.LocalToWorld(eL);
                }
            }

            if (bestBody != null)
            {
                var snappedW = bestBody.LocalToWorld(bestEndL);
                newPosition.X = snappedW.X;
                newPosition.Y = snappedW.Y;
                newPosition.Z = snappedW.Z;
                if (entityPos.Motion.Y < 0.0) entityPos.Motion.Y = 0.0;
                entity.OnGround = true;
                entity.CollidedVertically = true;
                reg.EntityCarriers[entity.EntityId] = new CarrierState
                {
                    BodyId = bestBody.Id,
                    LastLocalPos = bestEndL.Clone(),
                    LastContactMs = entity.World.ElapsedMilliseconds
                };
            }
            else
            {
                newPosition.X = endW.X;
                newPosition.Y = endW.Y;
                newPosition.Z = endW.Z;
                if (reg.EntityCarriers.TryGetValue(entity.EntityId, out var prev) &&
                    entity.World.ElapsedMilliseconds - prev.LastContactMs > 250)
                {
                    reg.EntityCarriers.TryRemove(entity.EntityId, out _);
                }
            }
        }

        static bool ResolveHorizontalWalls(SubGridBody body, ref Vec3d eL, double hw, double hd, double entHeight)
        {
            bool moved = false;
            int wy0 = (int)System.Math.Floor(eL.Y + 0.35);
            int wy1 = (int)System.Math.Floor(eL.Y + entHeight - 0.08);
            int wx0 = (int)System.Math.Floor(eL.X - hw);
            int wx1 = (int)System.Math.Floor(eL.X + hw);
            int wz0 = (int)System.Math.Floor(eL.Z - hd);
            int wz1 = (int)System.Math.Floor(eL.Z + hd);

            for (int lx = wx0; lx <= wx1; lx++)
            {
                for (int lz = wz0; lz <= wz1; lz++)
                {
                    for (int ly = wy0; ly <= wy1; ly++)
                    {
                        if (!body.TryGetCell(lx, ly, lz, out _)) continue;
                        double overlapX1 = (lx + 1.0) - (eL.X - hw);
                        double overlapX2 = (eL.X + hw) - lx;
                        double overlapZ1 = (lz + 1.0) - (eL.Z - hd);
                        double overlapZ2 = (eL.Z + hd) - lz;
                        double minX = overlapX1 < overlapX2 ? overlapX1 : -overlapX2;
                        double minZ = overlapZ1 < overlapZ2 ? overlapZ1 : -overlapZ2;
                        if (System.Math.Abs(minX) < System.Math.Abs(minZ))
                            eL.X += minX;
                        else
                            eL.Z += minZ;
                        moved = true;
                    }
                }
            }
            return moved;
        }

        static void AfterIsColliding(IBlockAccessor blockAccessor, Cuboidf entityBoxRel, Vec3d pos, bool alsoCheckTouch, ref bool __result)
        {
            if (__result || blockAccessor == null || entityBoxRel == null || pos == null) return;
            if (pos.Y < -512 || pos.Y > 4096) return;
            var reg = ResolveRegistry(blockAccessor);
            if (reg == null || reg.Bodies.IsEmpty) return;

            var centerW = new Vec3d(
                pos.X + (entityBoxRel.X1 + entityBoxRel.X2) * 0.5,
                pos.Y + (entityBoxRel.Y1 + entityBoxRel.Y2) * 0.5,
                pos.Z + (entityBoxRel.Z1 + entityBoxRel.Z2) * 0.5);

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                double maxDist = body.BoundingRadius + 2.5;
                if (centerW.SquareDistanceTo(body.Position) > maxDist * maxDist) continue;

                var loc = body.WorldToLocal(pos);
                int x0 = (int)System.Math.Floor(loc.X + entityBoxRel.X1);
                int x1 = (int)System.Math.Floor(loc.X + entityBoxRel.X2);
                int y0 = (int)System.Math.Floor(loc.Y + entityBoxRel.Y1);
                int y1 = (int)System.Math.Floor(loc.Y + entityBoxRel.Y2);
                int z0 = (int)System.Math.Floor(loc.Z + entityBoxRel.Z1);
                int z1 = (int)System.Math.Floor(loc.Z + entityBoxRel.Z2);

                for (int lx = x0; lx <= x1; lx++)
                    for (int ly = y0; ly <= y1; ly++)
                        for (int lz = z0; lz <= z1; lz++)
                            if (body.TryGetCell(lx, ly, lz, out _)) { __result = true; return; }
            }
        }

        public static void ApplyEntityCarry(SideRegistry reg, IWorldAccessor world)
        {
            if (reg == null || world == null || reg.EntityCarriers.IsEmpty) return;
            long nowMs = world.ElapsedMilliseconds;
            foreach (var kv in reg.EntityCarriers)
            {
                if (!reg.Bodies.TryGetValue(kv.Value.BodyId, out var body) || body.BlockCount == 0)
                {
                    reg.EntityCarriers.TryRemove(kv.Key, out _);
                    continue;
                }
                var ent = world.GetEntityById(kv.Key);
                if (ent == null || ent.State != EnumEntityState.Active)
                {
                    reg.EntityCarriers.TryRemove(kv.Key, out _);
                    continue;
                }
                // On integrated clients, only carry the local player directly; server sync moves remote entities.
                if (world.Side == EnumAppSide.Client && ent is not EntityPlayer) continue;

                var state = kv.Value;
                var prevW = body.PrevCarryLocalToWorld(state.LastLocalPos);
                var currW = body.LocalToWorld(state.LastLocalPos);
                var delta = currW - prevW;

                if (delta.LengthSq() > 1e-12 && delta.LengthSq() < 25.0)
                {
                    ent.Pos.X += delta.X;
                    ent.Pos.Y += delta.Y;
                    ent.Pos.Z += delta.Z;
                    if (System.Math.Abs(body.LastStepDeltaYaw) > 1e-6)
                        ent.Pos.Yaw += (float)body.LastStepDeltaYaw;
                }
                state.LastLocalPos = body.WorldToLocal(ent.Pos.XYZ);
                state.LastContactMs = nowMs;
            }
        }

        public static SubGridRaycastHit Raycast(SideRegistry reg, Vec3d rayOrigin, Vec3d rayDir, double maxRange)
        {
            if (reg == null || reg.Bodies.IsEmpty || rayOrigin == null || rayDir == null) return null;
            var dir = rayDir.Clone().Normalize();
            if (!SubGridBody.IsFinite(dir) || dir.LengthSq() < 0.5) return null;

            SubGridRaycastHit best = null;
            double bestDist = maxRange;

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                // Coarse bounding sphere filter
                var toCenter = body.Position - rayOrigin;
                double proj = toCenter.Dot(dir);
                double perpSq = toCenter.LengthSq() - proj * proj;
                double rad = body.BoundingRadius + 1.0;
                if (proj + rad < 0 || proj - rad > bestDist || perpSq > rad * rad) continue;

                // Fine ray march in local space (step 0.08m gives crisp exact voxel face hits).
                var locOrig = body.WorldToLocal(rayOrigin);
                var locDir = body.RotationQuat.UnrotateVector(dir).Normalize();
                int prevX = (int)System.Math.Floor(locOrig.X);
                int prevY = (int)System.Math.Floor(locOrig.Y);
                int prevZ = (int)System.Math.Floor(locOrig.Z);

                const double step = 0.06;
                for (double t = 0.06; t <= bestDist; t += step)
                {
                    double px = locOrig.X + locDir.X * t;
                    double py = locOrig.Y + locDir.Y * t;
                    double pz = locOrig.Z + locDir.Z * t;
                    int lx = (int)System.Math.Floor(px);
                    int ly = (int)System.Math.Floor(py);
                    int lz = (int)System.Math.Floor(pz);

                    if (body.TryGetCell(lx, ly, lz, out _))
                    {
                        BlockFacing face = BlockFacing.UP;
                        int dx = prevX - lx, dy = prevY - ly, dz = prevZ - lz;
                        if (dx > 0) face = BlockFacing.EAST;
                        else if (dx < 0) face = BlockFacing.WEST;
                        else if (dy > 0) face = BlockFacing.UP;
                        else if (dy < 0) face = BlockFacing.DOWN;
                        else if (dz > 0) face = BlockFacing.SOUTH;
                        else if (dz < 0) face = BlockFacing.NORTH;

                        bestDist = t;
                        best = new SubGridRaycastHit
                        {
                            Body = body,
                            LocalPos = new BlockPos(lx, ly, lz, 0),
                            Face = face,
                            WorldHitPos = rayOrigin + dir * t,
                            Distance = t
                        };
                        break;
                    }
                    prevX = lx; prevY = ly; prevZ = lz;
                }
            }
            return best;
        }
    }
}
