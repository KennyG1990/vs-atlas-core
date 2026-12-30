using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Where the game asks about a place in a berth, it gets the answer for where the ship is: its weather, its sounds, who stands near, where things fall.
    /// What a player does there is measured among the blocks of the ship. Both sides share these; the client has more of its own.
    /// </summary>
    internal static class BerthPatches
    {
        /// <summary>What could not be hooked, after an update of the game perhaps. Empty when all is well.</summary>
        public static readonly List<string> Missing = new();

        internal static void Hook(Harmony h, MethodBase target, string what, Type from, string prefix = null, string postfix = null, string finalizer = null)
        {
            if (target == null) { Missing.Add(what); return; }
            HarmonyMethod M(string n) => n == null ? null : new HarmonyMethod(from, n);
            h.Patch(target, M(prefix), M(postfix), null, M(finalizer));
        }

        static void BlocksChanged(ChunkData __instance) => Land.Touched(__instance);
        static void BlockChanged(ChunkData __instance, int index3d) => Land.Touched(__instance, index3d);

        static void Hook(Harmony h, Type t, string name, Type[] args, string prefix = null, string postfix = null, string finalizer = null) =>
            Hook(h, t == null ? null : AccessTools.Method(t, name, args), t?.Name + "." + name, typeof(BerthPatches), prefix, postfix, finalizer);

        internal static void HookAll(Harmony h, Type t, string name, System.Func<MethodInfo, bool> which, Type from, string prefix = null, string postfix = null)
        {
            var all = t == null ? new List<MethodInfo>() : AccessTools.GetDeclaredMethods(t).Where(m => m.Name == name && !m.IsAbstract && which(m)).ToList();
            if (all.Count == 0) Missing.Add(t?.Name + "." + name);
            foreach (var m in all) Hook(h, m, name, from, prefix, postfix);
        }

        static bool First(MethodInfo m, Type t) => m.GetParameters() is { Length: > 0 } p && p[0].ParameterType == t;

        public static void Install(Harmony h)
        {
            Missing.Clear();
            Type S(string n) => AccessTools.TypeByName("Vintagestory.Server." + n);

            // Looking and reaching.
            Hook(h, typeof(GameMain), "RayTraceForSelection", new[] { typeof(IWorldIntersectionSupplier), typeof(Ray), typeof(BlockSelection).MakeByRefType(), typeof(EntitySelection).MakeByRefType(), typeof(BlockFilter), typeof(EntityFilter) }, postfix: nameof(AfterRay));
            Hook(h, typeof(ServerPlayer), "isInInteractionRangeOf", new[] { typeof(IPlayer), typeof(IBlockAccessor), typeof(BlockPos), typeof(float) }, nameof(EnterReach), finalizer: nameof(LeaveAny));

            // What players do there.
            var sim = S("ServerSystemBlockSimulation"); var inv = S("ServerSystemInventory");
            Hook(h, sim, "HandleBlockPlaceOrBreak", null, nameof(EnterPacket), finalizer: nameof(LeaveAny));
            Hook(h, sim, "HandleBlockInteract", null, nameof(EnterPacket), finalizer: nameof(LeaveAny));
            Hook(h, sim, "HandleBlockEntityPacket", null, nameof(EnterPacket), finalizer: nameof(LeaveAny));
            Hook(h, sim, "IsAnyPlayerInBlock", null, postfix: nameof(AfterPlayerInBlock));
            Hook(h, inv, "HandleHandInteraction", null, nameof(EnterPacket), finalizer: nameof(LeaveAny));
            Hook(h, inv, "callOnUsing", null, nameof(EnterUsing), finalizer: nameof(LeaveAny));
            Hook(h, AccessTools.TypeByName("Vintagestory.GameContent.EntityBehaviorBodyTemperature"), "OnGameTick", null, nameof(EnterAboard), finalizer: nameof(LeaveAny));

            // Who and what is near.
            Hook(h, typeof(GameMain), "GetEntitiesAround", null, nameof(RealPosition));
            Hook(h, typeof(GameMain), "GetIntersectingEntities", null, nameof(InsteadOfIntersecting));
            foreach (var game in new[] { typeof(ServerMain), typeof(Vintagestory.Client.NoObf.ClientMain) })
            {
                Hook(h, game, "GetNearestEntity", null, nameof(RealPosition));
                Hook(h, game, "GetPlayersAround", null, nameof(RealPosition));
                Hook(h, game, "NearestPlayer", null, nameof(RealXyz));
            }

            // Who left aboard comes back aboard.
            Hook(h, AccessTools.Method(typeof(ServerMain), "GetJoinPosition"), "ServerMain.GetJoinPosition", typeof(Away), postfix: nameof(Away.AfterJoinPosition));

            // Things and sounds that leave the berth.
            Hook(h, typeof(ServerMain), "SpawnEntity_internal", null, nameof(BeforeSpawn));
            Hook(h, typeof(ServerMain), "PlaySoundAtExceptPlayer", null, nameof(RealSound));
            foreach (var t in new[] { typeof(Entity), typeof(EntityAgent), typeof(EntityPlayer) })
                Hook(h, AccessTools.DeclaredMethod(t, "TeleportToDouble"), t.Name + ".TeleportToDouble", typeof(BerthPatches), nameof(RealTeleport));
            Hook(h, AccessTools.PropertyGetter(typeof(BlockEntityBed), "Position"), "BlockEntityBed.Position", typeof(BerthPatches), postfix: nameof(AfterBed));

            // Weather.
            foreach (var map in new[] { typeof(ServerWorldMap), typeof(Vintagestory.Client.NoObf.ClientWorldMap) })
            {
                HookAll(h, map, "GetClimateAt", m => First(m, typeof(BlockPos)), typeof(BerthPatches), nameof(RealBlock));
                HookAll(h, map, "GetWindSpeedAt", m => First(m, typeof(BlockPos)), typeof(BerthPatches), nameof(RealBlock));
                HookAll(h, map, "GetWindSpeedAt", m => First(m, typeof(Vec3d)), typeof(BerthPatches), nameof(RealVec));
            }
            HookAll(h, typeof(WeatherSystemBase), "GetPrecipitation", m => First(m, typeof(double)), typeof(BerthPatches), nameof(RealRain));
            HookAll(h, typeof(WeatherSystemBase), "GetPrecipitation", m => First(m, typeof(BlockPos)), typeof(BerthPatches), nameof(RealRainBlock));
            Hook(h, typeof(BlockAccessorBase), "GetRainMapHeightAt", new[] { typeof(int), typeof(int) }, nameof(InsteadOfRainHeight));
            Hook(h, typeof(BlockAccessorBase), "GetRainMapHeightAt", new[] { typeof(BlockPos) }, nameof(InsteadOfRainHeightAt));

            // Nothing flows in a berth, and none of it goes into the savegame: ships are saved with what they hold.
            Hook(h, typeof(BlockAccessorBase), "SetFluidBlockInternal", null, nameof(NoFluid));
            // Whatever way a block changes, it ends up in one of these. The physics keeps a light map of the land near the ships and has to hear of it.
            int before = Missing.Count; Hook(h, AccessTools.PropertySetter(typeof(ChunkData), "Item"), "ChunkData.Item", typeof(BerthPatches), postfix: nameof(BlockChanged));
            foreach (string name in new[] { "SetFluid", "SetBlockUnsafe", "SetBlockBulk", "SetBlockAir" }) Hook(h, AccessTools.Method(typeof(ChunkData), name), "ChunkData." + name, typeof(BerthPatches), postfix: name == "SetBlockBulk" ? nameof(BlocksChanged) : nameof(BlockChanged));
            Land.Hears = Missing.Count == before;
            Hook(h, S("ServerSystemLoadAndSaveGame"), "PopulateChunksCopy", null, postfix: nameof(AfterChunksToSave));
            Hook(h, typeof(Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor), "CheckWindSpeed", null, postfix: nameof(WindAboard));
        }

        static readonly AccessTools.FieldRef<Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor, double> windOf = AccessTools.FieldRefAccess<Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor, double>("windSpeed");
        /// <summary>
        /// A windmill on deck turns in the wind that blows past the ship: at anchor all of it, adrift next to none, and under way her own speed as well. It stands fast on the deck,
        /// so it takes only what comes along its axle, from the front or from behind.
        /// </summary>
        static void WindAboard(Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor __instance)
        {
            if (__instance.Api is not { Side: EnumAppSide.Server } api) return;
            var pos = __instance.Blockentity.Pos; var axle = BlockFacing.FromCode(__instance.Block.Variant["side"])?.Normali; if (axle == null) return;
            if (Berths.At(EnumAppSide.Server, pos) is { } body) windOf(__instance) = api.World.BlockAccessor.GetLightLevel(pos, EnumLightLevelType.OnlySunLight) < 5 ? 0 : System.Math.Abs(Past(body, pos).Dot(body.RotationQuat.RotateVector(new Vec3d(axle.X, axle.Y, axle.Z)))) / Air.StiffWind;
            Shred(api, __instance, pos, axle);
        }

        static readonly AccessTools.FieldRef<Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor, int> sailsOf = AccessTools.FieldRefAccess<Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor, int>("sailLength");
        /// <summary>The game looks after the sails of a mill on land by itself. It knows nothing of ships that come too near, nor of the cliff that a mill aboard is carried into: what the sails strike tears them off, from the tips inward.</summary>
        static void Shred(ICoreAPI api, Vintagestory.GameContent.Mechanics.BEBehaviorWindmillRotor mill, BlockPos pos, Vec3i axle)
        {
            int sails = mill.SailLength; var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); if (sails <= 0 || reg == null || reg.Bodies.IsEmpty || windOf(mill) < .03) return;
            if (Berths.At(EnumAppSide.Server, pos) == null && !Array.Exists(System.Linq.Enumerable.ToArray(reg.Bodies.Values), b => b.Position.DistanceTo(pos.ToVec3d()) < b.BoundingRadius + sails + 2)) return;
            double room = Sweep.Room(reg, api.World.BlockAccessor, pos, new Vec3d(.5, .5, .5), new Vec3d(axle.X, axle.Y, axle.Z), Sweep.Reach(sails)); if (room >= Sweep.Reach(sails)) return;
            int left = Sweep.Left(room); sailsOf(mill) = left; Torn(api, pos, sails - left); mill.Blockentity.MarkDirty(true);
        }

        /// <summary>So many lengths of sail have been torn off. Half of the cloth is still good for something.</summary>
        internal static void Torn(ICoreAPI api, BlockPos pos, int lengths)
        {
            var at = pos.ToVec3d().Add(.5, .5, .5); if (Berths.At(api.Side, pos) is { } b) { var c = Berths.ToCell(b, pos); at = b.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5)); }
            api.World.PlaySoundAt(new AssetLocation("game:sounds/effect/toolbreak"), at.X, at.Y, at.Z, null, false, 24); if (api.World.GetItem(new AssetLocation("game:sail")) is not { } sail) return;
            api.World.SpawnCubeParticles(at, new ItemStack(sail), 1.5f, 40, .6f); api.World.SpawnItemEntity(new ItemStack(sail, lengths * 2), at);
        }

        /// <summary>The wind that somebody feels who stands on this block of a ship, in blocks a second.</summary>
        internal static Vec3d Past(SubGridBody body, BlockPos pos)
        {
            var cell = Berths.ToCell(body, pos); return body.Wind - body.VelocityAt(body.LocalToWorld(new Vec3d(cell.X + .5, cell.Y + .5, cell.Z + .5)));
        }

        static EnumAppSide Side(GameMain g) => ((IWorldAccessor)g).Side;
        static EnumAppSide Side(WorldMap m) => m is ServerWorldMap ? EnumAppSide.Server : EnumAppSide.Client;
        static readonly AccessTools.FieldRef<BlockAccessorBase, WorldMap> mapOf = AccessTools.FieldRefAccess<BlockAccessorBase, WorldMap>("worldmap");

        // ------------------------------------------------------------ looking

        [ThreadStatic] static AABBIntersectionTest test;

        /// <summary>Whoever looks at a ship looks at its blocks, with their real shapes: a chest has a lid, a door stands open. It hides whatever lies behind.</summary>
        static void AfterRay(GameMain __instance, IWorldIntersectionSupplier supplier, Ray ray, ref BlockSelection blockSelection, ref EntitySelection entitySelection, BlockFilter bfilter)
        {
            var reg = AtlasGridRegistry.ForSide(Side(__instance));
            if (reg == null || reg.Bodies.IsEmpty || !ReferenceEquals(supplier, __instance) || Berths.South(ray.origin.Z) || !(ray.Length > 0)) return;
            double best = ray.Length;
            // A ship that has come down in a meadow has flowers standing up through her deck. It hides nothing aboard: whoever reaches for the capstan gets the capstan.
            if (blockSelection != null && !Pokes(reg, supplier, blockSelection.Position)) best = System.Math.Min(best, Far(ray, blockSelection.Position.X + blockSelection.HitPosition.X, blockSelection.Position.InternalY + blockSelection.HitPosition.Y, blockSelection.Position.Z + blockSelection.HitPosition.Z));
            if (entitySelection?.HitPosition != null) best = System.Math.Min(best, Far(ray, entitySelection.Position.X + entitySelection.HitPosition.X, entitySelection.Position.Y + entitySelection.HitPosition.Y, entitySelection.Position.Z + entitySelection.HitPosition.Z));
            var dir = ray.dir.Clone(); double length = dir.Length();
            foreach (var body in reg.Bodies.Values)
            {
                double dx = body.Position.X - ray.origin.X, dy = body.Position.Y - ray.origin.Y, dz = body.Position.Z - ray.origin.Z, r = body.BoundingRadius + 1 + best;
                if (body.BlockCount == 0 || dx * dx + dy * dy + dz * dz > r * r) continue;
                bool there = body.Berth != 0;
                if (there)
                {
                    var from = body.WorldToLocal(ray.origin); var to = body.RotationQuat.UnrotateVector(dir);
                    test ??= new AABBIntersectionTest(supplier);
                    test.bsTester = supplier;
                    test.LoadRayAndPos(new Ray(new Vec3d(Berths.X0(body.Berth) + from.X, Berths.InternalY + Berths.Mid + from.Y, Berths.Z0(body.Berth) + from.Z), to));
                    if (test.GetSelectedBlock((float)best, bfilter) is { } hit)
                    {
                        best = System.Math.Min(best, test.hitPosition.DistanceTo(test.ray.origin));
                        blockSelection = hit;
                        entitySelection = null;
                        continue;
                    }
                }
                // Its blocks have not all arrived here yet: then it is at least something one cannot see through.
                if (CollisionPatches.Raycast(body, ray.origin, dir, best) is { } wall && (!there || supplier.blockAccessor.GetChunkAtBlockPos(Berths.Pos(body.Berth, wall.LocalPos.X, wall.LocalPos.Y, wall.LocalPos.Z)) == null))
                {
                    best = wall.Distance;
                    blockSelection = null;
                    entitySelection = null;
                }
            }
        }

        /// <summary>A plant of the ground below that stands up through a ship: she has a block where it is, or just under it.</summary>
        static bool Pokes(SideRegistry reg, IWorldIntersectionSupplier supplier, BlockPos at)
        {
            if (supplier.blockAccessor.GetBlock(at) is not { Id: not 0 } b || b.IsLiquid() || b.Replaceable < 6000 && b.CollisionBoxes is { Length: > 0 }) return false;
            var mid = new Vec3d(at.X + .5, at.InternalY + .5, at.Z + .5);
            foreach (var body in reg.Bodies.Values)
            {
                double r = body.BoundingRadius + 1; if (body.BlockCount == 0 || body.Position.SquareDistanceTo(mid) > r * r) continue;
                var l = body.WorldToLocal(mid); int x = (int)System.Math.Floor(l.X), y = (int)System.Math.Floor(l.Y), z = (int)System.Math.Floor(l.Z);
                for (int down = 0; down < 3; down++) if (body.TryGetCell(x, y - down, z, out _)) return true;
            }
            return false;
        }

        static double Far(Ray ray, double x, double y, double z) => System.Math.Sqrt((x - ray.origin.X) * (x - ray.origin.X) + (y - ray.origin.Y) * (y - ray.origin.Y) + (z - ray.origin.Z) * (z - ray.origin.Z));

        // ------------------------------------------------------------ doing something aboard

        /// <summary>Server: which body somebody is aboard, and where on it, as their own game says. Their place in the world lags behind when the ship is fast and the line slow.</summary>
        internal static System.Func<long, (Guid Body, Vec3d Local)?> ServerAboard;

        internal static Berths.Stay Enter(Entity e, SubGridBody body)
        {
            if (e == null || body == null) return null;
            return Berths.Enter(e, body, e.Api?.Side == EnumAppSide.Server && ServerAboard?.Invoke(e.EntityId) is { } at && at.Body == body.Id ? at.Local : null);
        }

        internal static void LeaveAny(Berths.Stay __state) => Berths.Leave(__state);

        static void EnterReach(IPlayer player, BlockPos blockPos, out Berths.Stay __state) =>
            __state = player?.Entity?.Api == null ? null : Enter(player.Entity, Berths.At(player.Entity.Api.Side, blockPos));

        static void EnterPacket(Packet_Client packet, ConnectedClient client, out Berths.Stay __state)
        {
            __state = null;
            var (x, z) = packet.BlockPlaceOrBreak is { } a ? (a.X, a.Z) : packet.HandInteraction is { } b ? (b.X, b.Z) : packet.BlockEntityPacket is { } c ? (c.X, c.Z) : (0, 0);
            if (Berths.South(z)) __state = Enter(client?.Player?.Entity, Berths.At(EnumAppSide.Server, x, z));
        }

        static void EnterUsing(ServerPlayer player, BlockSelection blockSel, out Berths.Stay __state) =>
            __state = blockSel?.Position == null ? null : Enter(player?.Entity, Berths.At(EnumAppSide.Server, blockSel.Position));

        /// <summary>Warm by the stove, dry under the deck, in a room below: the ship's blocks are what is around whoever is aboard.</summary>
        static void EnterAboard(EntityBehavior __instance, out Berths.Stay __state)
        {
            __state = null;
            var e = __instance?.entity;
            if (e is not EntityPlayer || e.Api == null || AtlasGridRegistry.ForSide(e.Api.Side) is not { } reg || reg.Bodies.IsEmpty) return;
            Guid? on = e.Api.Side == EnumAppSide.Server ? ServerAboard?.Invoke(e.EntityId)?.Body : null;
            if (on == null && reg.EntityCarriers.TryGetValue(e.EntityId, out var c)) on = c.BodyId;
            if (on is { } id && reg.Bodies.TryGetValue(id, out var body)) __state = Enter(e, body);
        }

        // ------------------------------------------------------------ who is near

        static void RealPosition(GameMain __instance, ref Vec3d position)
        {
            if (position != null && Berths.South(position.Z) && Berths.Real(Side(__instance), position.X, position.Y, position.Z, out _, out var w)) position = w;
        }

        static void RealXyz(GameMain __instance, ref double x, ref double y, ref double z)
        {
            if (Berths.South(z) && Berths.Real(Side(__instance), x, y, z, out _, out var w)) (x, y, z) = (w.X, w.Y, w.Z);
        }

        static bool InsteadOfIntersecting(GameMain __instance, BlockPos basePos, Cuboidf[] collisionBoxes, ActionConsumable<Entity> matches, ref Entity[] __result)
        {
            if (basePos == null || !Berths.South(basePos.Z) || Berths.At(Side(__instance), basePos) is not { } body) return true;
            __result = Intersecting((IWorldAccessor)__instance, body, basePos, collisionBoxes, matches);
            return false;
        }

        /// <summary>Who stands where a block of the ship would be.</summary>
        static Entity[] Intersecting(IWorldAccessor world, SubGridBody body, BlockPos pos, Cuboidf[] boxes, ActionConsumable<Entity> matches)
        {
            if (boxes == null || boxes.Length == 0) return Array.Empty<Entity>();
            var cell = Berths.ToCell(body, pos); var middle = body.LocalToWorld(new Vec3d(cell.X + .5, cell.Y + .5, cell.Z + .5));
            bool In(Entity e)
            {
                if (e?.SelectionBox == null || matches != null && !matches(e)) return false;
                var l = Berths.South(e.Pos.Z) ? Berths.ToLocal(body, e.Pos.X, e.Pos.Y, e.Pos.Z) : body.WorldToLocal(e.Pos.XYZ);
                return boxes.Any(b => b != null && CollisionTester.AabbIntersect(b, cell.X, cell.Y, cell.Z, e.SelectionBox, l));
            }
            // Someone whose click is being handled stands in the berth just now, and is not found around the real place.
            return world.GetEntitiesAround(middle, 5, 5, In).Concat(world.AllOnlinePlayers.Select(p => (Entity)p.Entity).Where(e => e != null && Berths.South(e.Pos.Z) && In(e))).Distinct().ToArray();
        }

        static void AfterPlayerInBlock(BlockPos pos, Block block, IPlayer ignorePlayer, ref bool __result)
        {
            if (__result || !Berths.South(pos.Z) || Berths.At(EnumAppSide.Server, pos) is not { } body || AtlasGridRegistry.ServerBlockAccessor is not { } ba) return;
            var world = ignorePlayer?.Entity?.World;
            if (world == null) return;
            __result = Intersecting(world, body, pos, block.GetCollisionBoxes(ba, pos), e => e is EntityPlayer p && p != ignorePlayer.Entity && p.Player?.WorldData?.CurrentGameMode != EnumGameMode.Spectator).Length > 0;
        }

        // ------------------------------------------------------------ things and sounds

        /// <summary>What drops out of a broken block lies on the deck, and flies on with the ship.</summary>
        static void BeforeSpawn(Entity entity)
        {
            if (entity == null || !Berths.South(entity.Pos.Z) || !Berths.Real(EnumAppSide.Server, entity.Pos.X, entity.Pos.Y, entity.Pos.Z, out var body, out var w)) return;
            entity.Pos.SetPos(w.X, w.Y, w.Z);
            entity.Pos.Dimension = 0;
            entity.Pos.Yaw += (float)body.RotationQuat.ExtractYawRad();
            var m = body.DirectionToWorld(entity.Pos.Motion.Clone()) + body.VelocityAt(w) * (1 / 60.0);
            entity.Pos.Motion.Set(m.X, m.Y, m.Z);
            entity.PositionBeforeFalling?.Set(w.X, w.Y, w.Z);
        }

        static void RealSound(ref double posx, ref double posy, ref double posz)
        {
            if (Berths.South(posz) && Berths.Real(EnumAppSide.Server, posx, posy, posz, out _, out var w)) (posx, posy, posz) = (w.X, w.Y, w.Z);
        }

        static void RealTeleport(Entity __instance, ref double x, ref double y, ref double z)
        {
            if (Berths.South(z) && __instance.Api != null && Berths.Real(__instance.Api.Side, x, y, z, out _, out var w)) (x, y, z) = (w.X, w.Y, w.Z);
        }

        static void AfterBed(BlockEntityBed __instance, EntityPos __result)
        {
            if (__result == null || !Berths.South(__result.Z) || __instance.Api == null || !Berths.Real(__instance.Api.Side, __result.X, __result.Y, __result.Z, out var body, out var w)) return;
            __result.SetPos(w.X, w.Y, w.Z);
            __result.Dimension = 0;
            __result.Yaw += (float)body.RotationQuat.ExtractYawRad();
        }

        // ------------------------------------------------------------ weather

        static void RealBlock(WorldMap __instance, ref BlockPos pos)
        {
            if (pos != null && Berths.South(pos.Z)) pos = Berths.Real(Side(__instance), pos) ?? pos;
        }

        static void RealVec(WorldMap __instance, ref Vec3d pos)
        {
            if (pos != null && Berths.South(pos.Z) && Berths.Real(Side(__instance), pos.X, pos.Y, pos.Z, out _, out var w)) pos = w;
        }

        static void RealRain(WeatherSystemBase __instance, ref double posX, ref double posY, ref double posZ)
        {
            if (Berths.South(posZ) && Berths.Real(__instance.api.Side, posX, posY, posZ, out _, out var w)) (posX, posY, posZ) = (w.X, w.Y, w.Z);
        }

        static void RealRainBlock(WeatherSystemBase __instance, ref BlockPos pos)
        {
            if (pos != null && Berths.South(pos.Z)) pos = Berths.Real(__instance.api.Side, pos) ?? pos;
        }

        static bool InsteadOfRainHeight(BlockAccessorBase __instance, int posX, int posZ, ref int __result) => RainHeight(__instance, posX, posZ, ref __result);
        static bool InsteadOfRainHeightAt(BlockAccessorBase __instance, BlockPos pos, ref int __result) => pos == null || RainHeight(__instance, pos.X, pos.Z, ref __result);

        /// <summary>The highest block of the ship that keeps rain out of this column, or far above if the ship itself lies under a roof.</summary>
        static bool RainHeight(BlockAccessorBase ba, int x, int z, ref int result)
        {
            if (!Berths.South(z) || Berths.At(Side(mapOf(ba)), x, z) is not { } body) return true;
            int cx = x - Berths.X0(body.Berth), cz = z - Berths.Z0(body.Berth);
            int? top = body.RainTop(cx, cz);
            var w = body.LocalToWorld(new Vec3d(cx + .5, (top ?? (int)body.LocalMin.Y) + 1, cz + .5));
            result = ba.GetRainMapHeightAt((int)w.X, (int)w.Z) > w.Y + 1 ? Berths.Size - 1 : top is { } t ? Berths.Mid + t : 0;
            return false;
        }

        // ------------------------------------------------------------ what stays out

        static bool NoFluid(int fluidBlockid, BlockPos pos) => fluidBlockid == 0 || pos == null || !Berths.South(pos.Z);

        static void AfterChunksToSave(ServerSystem __instance, Dictionary<long, ServerChunk> ___chunksCopy, ServerMain ___server)
        {
            if (AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Berthed.IsEmpty != false) return;
            foreach (long index in ___chunksCopy.Keys.ToList())
                if (Berths.South(___server.WorldMap.ChunkPosFromChunkIndex3D(index).Z * 32.0)) ___chunksCopy.Remove(index);
        }
    }
}
