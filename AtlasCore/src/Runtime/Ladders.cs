using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    /// <summary>The game looks for a ladder where somebody stands in the world, and there a ship is nothing but air. This looks aboard as well, by the same rule.</summary>
    internal static class Ladders
    {
        const double Down = .07, Up = .035;      // the game's own

        public static void Install(Harmony harmony)
        {
            var move = AccessTools.Method(typeof(CollisionTester), nameof(CollisionTester.ApplyTerrainCollision), new[] { typeof(Entity), typeof(EntityPos), typeof(float), typeof(Vec3d).MakeByRefType(), typeof(float), typeof(float) });
            if (move != null) harmony.Patch(move, prefix: new HarmonyMethod(typeof(Ladders), nameof(BeforeMove)));
            var tests = AccessTools.Method(typeof(Vintagestory.GameContent.EntityBehaviorControlledPhysics), "ApplyTests");
            if (tests != null) harmony.Patch(tests, postfix: new HarmonyMethod(typeof(Ladders), nameof(AfterTests)));
        }

        static bool Beside(Entity e, EntityPos pos) => Beside(e, pos, out _);
        /// <param name="below">How far under the feet a rung still counts: whoever climbs out at the top has their hands on the edge already.</param>
        static bool Beside(Entity e, EntityPos pos, out SubGridBody on, double below = 0)
        {
            on = null;
            var reg = AtlasGridRegistry.ForSide(e.Api?.Side);
            if (reg == null || reg.Bodies.IsEmpty || pos.Dimension != 0 || e.Properties?.CanClimb != true || e.CollisionBox is not { } box) return false;
            double near = e.Properties.ClimbTouchDistance, half = (box.X2 - box.X1) / 2 + near, high = box.Y2;
            foreach (var body in reg.Bodies.Values)
            {
                double dx = pos.X - body.Position.X, dy = pos.Y - body.Position.Y, dz = pos.Z - body.Position.Z, r = body.BoundingRadius + 2;
                if (body.BlockCount == 0 || dx * dx + dy * dy + dz * dz > r * r) continue;
                var l = body.WorldToLocal(new Vec3d(pos.X, pos.Y, pos.Z));
                for (int x = (int)System.Math.Floor(l.X - half); x <= (int)System.Math.Floor(l.X + half); x++)
                    for (int z = (int)System.Math.Floor(l.Z - half); z <= (int)System.Math.Floor(l.Z + half); z++)
                        for (int y = (int)System.Math.Floor(l.Y - below); y <= (int)System.Math.Floor(l.Y + high); y++)
                        {
                            if (!body.TryGetCell(x, y, z, out var cell) || e.World.GetBlock(cell.ResolvedBlockId) is not { Climbable: true }) continue;
                            foreach (var b in cell.Boxes)
                            {
                                double ax = Gap(l.X + box.X1, l.X + box.X2, x + b.X1, x + b.X2), ay = Gap(l.Y + box.Y1 - below, l.Y + box.Y2, y + b.Y1, y + b.Y2), az = Gap(l.Z + box.Z1, l.Z + box.Z2, z + b.Z1, z + b.Z2);
                                if (ax * ax + ay * ay + az * az < near * near) { on = body; return true; }
                            }
                        }
            }
            return false;
        }
        static double Gap(double a1, double a2, double b1, double b2) => System.Math.Max(0, System.Math.Max(b1 - a2, a1 - b2));

        static void BeforeMove(Entity entity, EntityPos entityPos, float dtFactor)
        {
            if (entity is not EntityAgent { Controls: { IsClimbing: false, IsFlying: false } c } || entityPos == null || !Beside(entity, entityPos, out var on, entity is not EntityPlayer && c.WalkVector.Y != 0 ? 1.1 : 0)) return;
            c.IsClimbing = true;
            // Whoever holds on to a ship is taken along, however long they stay up there.
            if (entity.Api is Vintagestory.API.Client.ICoreClientAPI mine && mine.World.Player?.Entity == entity)
            {
                var carriers = AtlasGridRegistry.ForSide(EnumAppSide.Client).EntityCarriers; long now = entity.World.ElapsedMilliseconds;
                if (carriers.TryGetValue(entity.EntityId, out var stood) && stood.BodyId == on.Id) stood.LastContactMs = now;
                else carriers[entity.EntityId] = new CarrierState { BodyId = on.Id, LastLocalPos = on.WorldToLocal(entityPos.XYZ), LastContactMs = now };
            }
            if (entity is not EntityPlayer && entity.Api.Side == EnumAppSide.Server)
            {
                // The ship takes them along, although nothing is underfoot. What walks by itself says up or down with its walk vector.
                if (AtlasGridRegistry.ForSide(EnumAppSide.Server).EntityCarriers.TryGetValue(entity.EntityId, out var ride) && ride.BodyId == on.Id) ride.LastContactMs = entity.World.ElapsedMilliseconds;
                if (c.WalkVector.Y != 0) entityPos.Motion.Y = c.WalkVector.Y;
            }
            if (c.WalkVector.Y != 0) return;
            if (c.Sneak) entityPos.Motion.Y = System.Math.Max(-Down, entityPos.Motion.Y - Down);
            if (c.Jump) entityPos.Motion.Y = Up * dtFactor;
        }

        /// <summary>What another player's game has moved is only looked at here: they climb, they do not fall.</summary>
        static void AfterTests(Entity ___entity, EntityPos pos, EntityControls controls, bool remote)
        {
            if (!remote || controls == null || controls.IsClimbing || pos == null || !Beside(___entity, pos)) return;
            controls.IsClimbing = true;
            ___entity.PositionBeforeFalling.Set(pos.X, pos.Y, pos.Z);
        }
    }
}
