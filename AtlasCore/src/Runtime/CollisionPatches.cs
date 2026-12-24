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
                var tests = AccessTools.Method(typeof(Vintagestory.GameContent.EntityBehaviorControlledPhysics), "ApplyTests");
                if (tests != null) harmony.Patch(tests, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterPhysics)));
            }
        }

        static Vintagestory.API.Client.ICoreClientAPI clientApi;

        /// <summary>A body blocks the view of what lies behind it, so nobody can look at, break or build on the ground through a ship.</summary>
        public static void InstallClient(Vintagestory.API.Client.ICoreClientAPI capi)
        {
            lock (patchGate)
            {
                clientApi = capi;
                var aim = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions"), "UpdateCurrentSelection");
                if (aim != null && harmony != null)
                    harmony.Patch(aim, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterAim)));
                var game = capi.World.GetType();
                if (harmony != null && AccessTools.Method(game, "EyesInWaterDepth") is { } depth) harmony.Patch(depth, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterEyes)));
                if (harmony != null && AccessTools.Method(game, "GetEyesInWaterColorShift") is { } shift) harmony.Patch(shift, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterEyesShift)));
            }
        }

        static void AfterAim()
        {
            var me = clientApi?.World?.Player?.Entity;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (me?.BlockSelection == null || reg == null || reg.Bodies.IsEmpty) return;
            var eye = me.Pos.XYZ.Add(0, me.LocalEyePos.Y, 0);
            var look = me.Pos.GetViewVector();
            if (Raycast(reg, eye, new Vec3d(look.X, look.Y, look.Z), me.BlockSelection.FullPosition.DistanceTo(eye)) != null)
                me.BlockSelection = null;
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
                    clientApi = null;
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
            double entHeight = System.Math.Max(0.5, box.Y2 - box.Y1);

            var startW = new Vec3d(entityPos.X, entityPos.Y, entityPos.Z);
            var endW = new Vec3d(newPosition.X, newPosition.Y, newPosition.Z);
            double stepLimit = System.Math.Max(0.55, stepHeight);

            SubGridBody bestBody = null;
            double bestTop = double.MinValue;

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                double maxDist = body.BoundingRadius + 3.0;
                if (endW.SquareDistanceTo(body.Position) > maxDist * maxDist) continue;

                var sL = body.WorldToLocal(startW);
                var eL = body.WorldToLocal(endW);

                // Walls and ceilings first, then what there is to stand on.
                if (ResolveWalls(body, ref eL, hw, hd, entHeight, stepLimit)) endW = body.LocalToWorld(eL);
                if (entityPos.Motion.Y > 0 && Ceiling(body, sL, eL, hw, hd, entHeight) is { } under)
                {
                    eL.Y = under;
                    endW = body.LocalToWorld(eL);
                    entityPos.Motion.Y = 0;
                    entity.CollidedVertically = true;
                }

                double deck = double.MinValue;
                if (entityPos.Motion.Y <= 0.12)
                    EachBox(body, eL.X - hw * .9, eL.Y - .5, eL.Z - hd * .9, eL.X + hw * .9, System.Math.Max(sL.Y, eL.Y) + stepLimit, eL.Z + hd * .9, b =>
                    {
                        double top = b.Y2;
                        if (sL.Y + 0.08 >= top - stepLimit && eL.Y <= top + 0.03 && top > deck) deck = top;
                    });
                if (deck > double.MinValue)
                {
                    // Straight down onto a deck that may be tilted: gravity then never makes anyone creep downhill.
                    var n = body.RotationQuat.RotateVector(new Vec3d(0, 1, 0));
                    var on = body.LocalToWorld(new Vec3d(eL.X, deck, eL.Z));
                    double y = n.Y < .3 ? on.Y : on.Y + ((on.X - endW.X) * n.X + (on.Z - endW.Z) * n.Z) / n.Y;
                    if (y > bestTop) (bestTop, bestBody) = (y, body);
                }
            }

            newPosition.X = endW.X;
            newPosition.Y = endW.Y;
            newPosition.Z = endW.Z;
            if (bestBody != null)
            {
                newPosition.Y = bestTop;
                if (entityPos.Motion.Y < 0.0) entityPos.Motion.Y = 0.0;
                entity.OnGround = true;
                entity.CollidedVertically = true;
                reg.EntityCarriers[entity.EntityId] = new CarrierState
                {
                    BodyId = bestBody.Id,
                    LastLocalPos = bestBody.WorldToLocal(newPosition),
                    LastContactMs = entity.World.ElapsedMilliseconds
                };
            }
            else if (entity.World.Side == EnumAppSide.Server && reg.EntityCarriers.TryGetValue(entity.EntityId, out var prev) && entity.World.ElapsedMilliseconds - prev.LastContactMs > 250)
                reg.EntityCarriers.TryRemove(entity.EntityId, out _);
        }

        /// <summary>Blocks have just become a body under someone's feet: they are aboard from the first moment, before the body has moved at all.</summary>
        internal static void Board(SideRegistry reg, SubGridBody body, Entity e)
        {
            if (e?.CollisionBox is not { } box) return;
            var l = body.WorldToLocal(e.Pos.XYZ); double hw = (box.X2 - box.X1) / 2, hd = (box.Z2 - box.Z1) / 2; bool on = false;
            EachBox(body, l.X - hw, l.Y - .2, l.Z - hd, l.X + hw, l.Y + .05, l.Z + hd, b => on |= System.Math.Abs(b.Y2 - l.Y) < .15);
            if (on) reg.EntityCarriers[e.EntityId] = new CarrierState { BodyId = body.Id, LastLocalPos = l, LastContactMs = e.World.ElapsedMilliseconds };
        }

        /// <summary>Every collision box of a body that touches this local space.</summary>
        static void EachBox(SubGridBody body, double x1, double y1, double z1, double x2, double y2, double z2, Action<Cuboidd> with)
        {
            for (int lx = (int)System.Math.Floor(x1); lx <= (int)System.Math.Floor(x2); lx++)
                for (int ly = (int)System.Math.Floor(y1) - 1; ly <= (int)System.Math.Floor(y2); ly++)          // fences reach into the cell above
                    for (int lz = (int)System.Math.Floor(z1); lz <= (int)System.Math.Floor(z2); lz++)
                        foreach (var b in body.Boxes(lx, ly, lz))
                            if (b != null && lx + b.X2 > x1 && lx + b.X1 < x2 && ly + b.Y2 > y1 && ly + b.Y1 < y2 && lz + b.Z2 > z1 && lz + b.Z1 < z2)
                                with(new Cuboidd(lx + b.X1, ly + b.Y1, lz + b.Z1, lx + b.X2, ly + b.Y2, lz + b.Z2));
        }

        static bool ResolveWalls(SubGridBody body, ref Vec3d eL, double hw, double hd, double height, double step)
        {
            bool moved = false;
            for (int round = 0; round < 3; round++)
            {
                double best = 0, dx = 0, dz = 0; var e = eL;
                EachBox(body, e.X - hw, e.Y + System.Math.Min(.35, step), e.Z - hd, e.X + hw, e.Y + height - .08, e.Z + hd, b =>
                {
                    double px = b.X2 - (e.X - hw) < e.X + hw - b.X1 ? b.X2 - (e.X - hw) : -(e.X + hw - b.X1);
                    double pz = b.Z2 - (e.Z - hd) < e.Z + hd - b.Z1 ? b.Z2 - (e.Z - hd) : -(e.Z + hd - b.Z1);
                    double least = System.Math.Min(System.Math.Abs(px), System.Math.Abs(pz));
                    if (least <= best || least < 1e-6) return;
                    best = least;
                    (dx, dz) = System.Math.Abs(px) < System.Math.Abs(pz) ? (px, 0.0) : (0.0, pz);
                });
                if (best <= 0) break;
                eL = new Vec3d(e.X + dx, e.Y, e.Z + dz);
                moved = true;
            }
            return moved;
        }

        static double? Ceiling(SubGridBody body, Vec3d from, Vec3d to, double hw, double hd, double height)
        {
            double low = double.MaxValue;
            EachBox(body, to.X - hw * .9, from.Y + height - .1, to.Z - hd * .9, to.X + hw * .9, to.Y + height, to.Z + hd * .9, b => { if (b.Y1 >= from.Y + height - .1) low = System.Math.Min(low, b.Y1); });
            return low == double.MaxValue ? null : System.Math.Min(to.Y, low - height - 1e-4);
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
                bool hit = false;
                EachBox(body, loc.X + entityBoxRel.X1, loc.Y + entityBoxRel.Y1, loc.Z + entityBoxRel.Z1, loc.X + entityBoxRel.X2, loc.Y + entityBoxRel.Y2, loc.Z + entityBoxRel.Z2, _ => hit = true);
                if (hit) { __result = true; return; }
            }
        }

        // ------------------------------------------------------------ dry inside a hull

        /// <summary>The world still has its water where a hull lies. Inside the hull there is none, unless it has flooded.</summary>
        internal static bool Dry(SideRegistry reg, double x, double y, double z)
        {
            if (reg == null || reg.Bodies.IsEmpty) return false;
            foreach (var body in reg.Bodies.Values)
            {
                double dx = x - body.Position.X, dy = y - body.Position.Y, dz = z - body.Position.Z, r = body.BoundingRadius + 2;
                if (body.BlockCount == 0 || dx * dx + dy * dy + dz * dz > r * r) continue;
                var l = body.WorldToLocal(new Vec3d(x, y, z));
                int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y), cz = (int)System.Math.Floor(l.Z);
                if (body.Map.BasinAt(cx, cy, cz) is { } b && (b.Water <= 0 || l.Y > b.Level)) return true;
                if (body.Map.BagAt(cx, cy, cz) != null || body.HasCell(cx, cy, cz)) return true;
            }
            return false;
        }

        static void AfterPhysics(Entity ___entity, EntityPos pos)
        {
            if (___entity == null || !___entity.Swimming && !___entity.FeetInLiquid) return;
            if (!Dry(AtlasGridRegistry.ForSide(___entity.Api?.Side), pos.X, pos.Y + .05, pos.Z)) return;
            ___entity.Swimming = false;
            ___entity.FeetInLiquid = false;
        }

        static bool EyesDry() => clientApi?.World?.Player?.Entity is { } me && me.CameraPos is { } c && Dry(AtlasGridRegistry.ForSide(EnumAppSide.Client), c.X, c.Y, c.Z);
        static void AfterEyes(ref float __result) { if (__result > 0 && EyesDry()) __result = 0; }
        static void AfterEyesShift(ref int __result) { if (__result > 0 && EyesDry()) __result = 0; }

        /// <summary>Animals, items and everything else the server moves. Players' own games move the players.</summary>
        public static void ApplyEntityCarry(SideRegistry reg, IWorldAccessor world)
        {
            if (reg == null || world == null || reg.EntityCarriers.IsEmpty) return;
            foreach (var kv in reg.EntityCarriers)
            {
                var ent = world.GetEntityById(kv.Key);
                if (!reg.Bodies.TryGetValue(kv.Value.BodyId, out var body) || body.BlockCount == 0 || ent == null || ent.State != EnumEntityState.Active)
                {
                    reg.EntityCarriers.TryRemove(kv.Key, out _);
                    continue;
                }
                if (ent is EntityPlayer) continue;
                var state = kv.Value;
                var delta = body.LocalToWorld(state.LastLocalPos) - body.PrevLocalToWorld(state.LastLocalPos);
                if (delta.LengthSq() > 1e-12 && delta.LengthSq() < 25.0)
                {
                    ent.Pos.X += delta.X;
                    ent.Pos.Y += delta.Y;
                    ent.Pos.Z += delta.Z;
                    ent.Pos.Yaw += (float)body.LastStepDeltaYaw;
                }
                state.LastLocalPos = body.WorldToLocal(ent.Pos.XYZ);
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
