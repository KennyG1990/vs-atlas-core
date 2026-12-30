using System;
using System.Collections.Concurrent;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace AtlasCore.Runtime
{
    /// <summary>Who hangs on a rope. Their feet are nobody's business but the rope's: the game's own walking and falling waits until they let go.</summary>
    internal static class RopeHands
    {
        /// <summary>Who hangs on a rope, and on which one.</summary>
        public static readonly ConcurrentDictionary<long, Guid> Server = new(), Client = new();
        public static bool Has(EnumAppSide side, long entity) => (side == EnumAppSide.Server ? Server : Client).ContainsKey(entity);
        public static Guid? On(EnumAppSide side, long entity) => (side == EnumAppSide.Server ? Server : Client).TryGetValue(entity, out var rope) ? rope : null;

        public static void Install(Harmony harmony)
        {
            var hang = new HarmonyMethod(typeof(RopeHands), nameof(Hang));
            foreach (var name in new[] { nameof(EntityBehaviorPlayerPhysics.SimPhysics), nameof(EntityBehaviorPlayerPhysics.HandleRemotePhysics) })
                if (AccessTools.Method(typeof(EntityBehaviorPlayerPhysics), name) is { } m) harmony.Patch(m, prefix: hang);
        }

        static bool Hang(EntityBehaviorPlayerPhysics __instance)
        {
            if (__instance.entity is not EntityPlayer e || e.Api == null || !Has(e.Api.Side, e.EntityId)) return true;
            e.Swimming = e.FeetInLiquid = e.OnGround = false; e.CollidedVertically = e.CollidedHorizontally = false;
            e.Controls.IsClimbing = true; e.Controls.Gliding = e.Controls.IsFlying = false;
            e.Pos.Motion.Set(0, 0, 0);
            e.PositionBeforeFalling.Set(e.Pos.X, e.Pos.Y, e.Pos.Z);
            return false;
        }
    }
}
