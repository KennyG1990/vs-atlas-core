using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using HarmonyLib;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace HeavyWorld
{
    /// <summary>What a server can choose. It lies in ModConfig/heavyworld.json.</summary>
    public sealed class Settings
    {
        /// <summary>Trees fall over instead of vanishing.</summary>
        public bool Trees = true;
        /// <summary>How long it takes to cut one through, next to what the game asks for the whole tree. The rest of the work is cutting up what lies there.</summary>
        public double FellingTime = .6;
        /// <summary>So many trunks lie about at once. With more, those that have lain longest become ordinary blocks.</summary>
        public int LyingAtMost = 40;
        /// <summary>Buildings fall when they lose support. Null: on in new worlds, off in old ones until switched on; true or false forces it.</summary>
        public bool? Buildings;
        /// <summary>Most blocks in one falling building piece. Larger collapses break into several pieces.</summary>
        public int MaxPieceBlocks = 3000;
        /// <summary>Most milliseconds a server tick spends searching building support; the rest waits for the next tick.</summary>
        public double BuildingBudgetMs = 1.5;
        /// <summary>So many fallen building pieces lie about at once before the oldest turn back into ordinary blocks.</summary>
        public int FallingAtMost = 40;
        /// <summary>Loose ground (sand, gravel, soil, mud) slides to its angle of repose. Null: on in new worlds, off in old ones until switched on; true or false forces it.</summary>
        public bool? Slides;
        /// <summary>Most milliseconds a server tick spends sliding loose ground; the rest waits for the next tick.</summary>
        public double SlideBudgetMs = 0.20;
        /// <summary>Most blocks moved in one loose-ground slide tick.</summary>
        public int MaxSlideBlocks = 400;
        /// <summary>Water has an amount and lakes have one level. Null: on in new worlds, off in old ones until switched on; true or false forces it.</summary>
        public bool? Water;
        /// <summary>Most milliseconds a server tick spends moving water and syncing lake surfaces; the rest waits for the next tick.</summary>
        public double WaterBudgetMs = 0.80;
    }

    /// <summary>Leaves or debris that have been knocked off, for the eye.</summary>
    [ProtoContract]
    public sealed class Shaken { [ProtoMember(1)] public int[] Blocks; [ProtoMember(2)] public float[] At; [ProtoMember(3)] public double X; [ProtoMember(4)] public double Y; [ProtoMember(5)] public double Z; }

    public sealed class HeavyWorldSystem : ModSystem
    {
        const string Rule = "heavyWorldTrees", Time = "heavyWorldFellingTime", BuildingsRule = "heavyWorldBuildings", SlidesRule = "heavyWorldSlides", WaterRule = "heavyWorldWater";
        /// <summary>The server's trees.</summary>
        public static Timber Woods { get; private set; }
        /// <summary>The server's buildings.</summary>
        public static Buildings Structures { get; private set; }
        /// <summary>The server's loose ground slides.</summary>
        public static Slides Ground { get; private set; }
        /// <summary>The server's exact-volume water and one-level lakes.</summary>
        public static Lakes Water { get; private set; }
        ICoreClientAPI capi; ICoreServerAPI sapi; Harmony harmony; static int patched; bool resting, didPatch;

        public static bool Rests(ICoreAPI api) => api?.ObjectCache != null && api.ObjectCache.TryGetValue("villagers.off", out var off) && off is string[] mods && Array.IndexOf(mods, "heavyworld") >= 0;
        internal static IAtlasPhysicsApi Atlas(ICoreAPI api) => api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
        internal static bool Trees(IWorldAccessor w) => w.Config.GetBool(Rule);
        internal static double FellingTime(IWorldAccessor w) => Math.Clamp(w.Config.GetDouble(Time, .6), .05, 1);
        internal static bool BuildingsOn(IWorldAccessor w) => w.Config.GetBool(BuildingsRule);
        internal static bool SlidesOn(IWorldAccessor w) => w.Config.GetBool(SlidesRule);
        internal static bool WaterOn(IWorldAccessor w) => w.Config.GetBool(WaterRule);
        public override double ExecuteOrder() => .6;

        public override void Start(ICoreAPI api)
        {
            api.Network.RegisterChannel("heavyworld").RegisterMessageType<Shaken>();
            resting = Rests(api);
            if (resting) return;
            didPatch = true;
            if (System.Threading.Interlocked.Increment(ref patched) != 1) return;
            harmony = new Harmony("heavyworld");
            harmony.Patch(AccessTools.Method(typeof(ItemAxe), nameof(ItemAxe.OnBlockBrokenWith)), prefix: new HarmonyMethod(typeof(Felling), nameof(Felling.Cut)));
            harmony.Patch(AccessTools.Method(typeof(ItemAxe), nameof(ItemAxe.OnBlockBreaking)), postfix: new HarmonyMethod(typeof(Felling), nameof(Felling.Chop)));
            if (AccessTools.TypeByName("Vintagestory.Common.BlockAccessorBase") is { } bab && AccessTools.Method(bab, "BreakBlock", new[] { typeof(BlockPos), typeof(IPlayer), typeof(float) }) is { } bb)
                harmony.Patch(bb, prefix: new HarmonyMethod(typeof(HeavyWorldSystem), nameof(BeforeBreak)), postfix: new HarmonyMethod(typeof(HeavyWorldSystem), nameof(AfterBreak)));
            if (AccessTools.Method(typeof(BlockBehaviorUnstableFalling), "TryFalling") is { } tf)
                harmony.Patch(tf, prefix: new HarmonyMethod(typeof(Slides), nameof(Slides.SuppressVanillaFall)));
            else
                api.Logger.Warning("[heavyworld] BlockBehaviorUnstableFalling.TryFalling not found; vanilla falling blocks could not be intercepted.");
            if (AccessTools.Method(typeof(BlockBehaviorFiniteSpreadingLiquid), nameof(BlockBehaviorFiniteSpreadingLiquid.OnNeighbourBlockChange)) is { } wn)
                harmony.Patch(wn, prefix: new HarmonyMethod(typeof(Lakes), nameof(Lakes.SuppressVanillaNeighbour)));
            else
                api.Logger.Warning("[heavyworld] BlockBehaviorFiniteSpreadingLiquid.OnNeighbourBlockChange not found.");
            if (AccessTools.Method(typeof(BlockBehaviorFiniteSpreadingLiquid), "OnDelayedWaterUpdateCheck") is { } wd)
                harmony.Patch(wd, prefix: new HarmonyMethod(typeof(Lakes), nameof(Lakes.SuppressVanillaTick)));
            else
                api.Logger.Warning("[heavyworld] BlockBehaviorFiniteSpreadingLiquid.OnDelayedWaterUpdateCheck not found.");
            if (AccessTools.Method(typeof(BlockBehaviorFiniteSpreadingLiquid), "SpreadAndUpdateLiquidLevels") is { } ws)
                harmony.Patch(ws, prefix: new HarmonyMethod(typeof(Lakes), nameof(Lakes.SuppressVanillaTick)));
            else
                api.Logger.Warning("[heavyworld] BlockBehaviorFiniteSpreadingLiquid.SpreadAndUpdateLiquidLevels not found.");
        }

        static void BeforeBreak(IBlockAccessor __instance, BlockPos pos, IPlayer byPlayer, out int __state)
        {
            __state = 0;
            if (byPlayer != null || Buildings.SuppressHooks || Slides.SuppressHooks || Lakes.SuppressHooks || pos == null || pos.dimension != 0) return;
            var ba = Structures?.ServerAccessor ?? Ground?.ServerAccessor ?? Water?.ServerAccessor;
            if (ba == null || !ReferenceEquals(__instance, ba)) return;
            __state = __instance.GetBlock(pos, BlockLayersAccess.Solid).Id;
        }
        static void AfterBreak(IBlockAccessor __instance, BlockPos pos, IPlayer byPlayer, int __state)
        {
            if (byPlayer != null || Buildings.SuppressHooks || Slides.SuppressHooks || Lakes.SuppressHooks || __state == 0 || pos == null || pos.dimension != 0) return;
            var ba = Structures?.ServerAccessor ?? Ground?.ServerAccessor ?? Water?.ServerAccessor;
            if (ba == null || !ReferenceEquals(__instance, ba)) return;
            Structures?.OnRemoved(pos, __state, null);
            Ground?.OnRemoved(pos, __state, null);
            Water?.OnBlockRemoved(pos, null);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            if (resting || Rests(api)) { resting = true; api.Logger.Notification("[heavyworld] resting (switched off by Kin & Craft)."); return; }
            Settings s = null; try { s = api.LoadModConfig<Settings>("heavyworld.json"); } catch (Exception e) { api.Logger.Warning($"[heavyworld] heavyworld.json cannot be read, so the usual settings count: {e.Message}"); }
            if (s == null) { s = new Settings(); api.StoreModConfig(s, "heavyworld.json"); }
            // A setting of the world, so that every player's game knows it and does the same as the server.
            api.Event.SaveGameLoaded += () =>
            {
                api.World.Config.SetBool(Rule, s.Trees);
                api.World.Config.SetDouble(Time, s.FellingTime);
                if (s.Buildings.HasValue) api.World.Config.SetBool(BuildingsRule, s.Buildings.Value);
                else if (!api.World.Config.HasAttribute(BuildingsRule)) api.World.Config.SetBool(BuildingsRule, api.WorldManager.SaveGame?.IsNew == true);
                if (s.Slides.HasValue) api.World.Config.SetBool(SlidesRule, s.Slides.Value);
                else if (!api.World.Config.HasAttribute(SlidesRule)) api.World.Config.SetBool(SlidesRule, api.WorldManager.SaveGame?.IsNew == true);
                if (s.Water.HasValue) api.World.Config.SetBool(WaterRule, s.Water.Value);
                else if (!api.World.Config.HasAttribute(WaterRule)) api.World.Config.SetBool(WaterRule, api.WorldManager.SaveGame?.IsNew == true);
                Ground?.Load();
                Water?.Load();
            };
            api.Event.GameWorldSave += () => { Ground?.Save(); Water?.Save(); };
            if (Atlas(api) is { } atlas)
            {
                Woods = new Timber(api, atlas, s);
                Structures = new Buildings(api, atlas, s);
                Ground = new Slides(api, atlas, s);
                Water = new Lakes(api, s);
                if (s.Water != false)
                    foreach (var conflict in new[] { "realisticwater", "finitewater", "waterphysics" })
                        if (api.ModLoader.IsModEnabled(conflict))
                            api.Logger.Warning($"[heavyworld] Competing water mod '{conflict}' is enabled alongside Heavy World water. Disable '{conflict}' or set \"Water\": false in ModConfig/heavyworld.json.");
                atlas.RegisterForceProvider(new Impact(api, Structures));
                api.Event.DidBreakBlock += (by, oldId, sel) => { if (sel?.Position != null) { Structures?.OnRemoved(sel.Position, oldId, by); Ground?.OnRemoved(sel.Position, oldId, by); Water?.OnBlockRemoved(sel.Position, by); } };
                api.Event.DidPlaceBlock += (by, _, sel, _) => { if (sel?.Position != null) { Structures?.OnPlaced(sel.Position, by); Ground?.OnPlaced(sel.Position, by); Water?.OnBlockPlaced(sel.Position, by); } };
            }
            else api.Logger.Error("[heavyworld] Atlas Core is not there, so nothing falls.");
        }

        public override void StartClientSide(ICoreClientAPI api) { if (resting || Rests(api)) { resting = true; return; } capi = api; api.Network.GetChannel("heavyworld").SetMessageHandler<Shaken>(Fly); }

        public override void Dispose()
        {
            if (sapi != null)
            {
                try { Ground?.Save(); } catch (Exception e) { sapi.Logger.Error($"[heavyworld] failed saving slides state on shutdown: {e}"); }
                try { Water?.Save(); } catch (Exception e) { sapi.Logger.Error($"[heavyworld] failed saving water state on shutdown: {e}"); }
                Water?.Dispose();
                Atlas(sapi)?.UnregisterForceProvider("heavyworld.impact");
                Woods = null; Structures = null; Ground = null; Water = null;
            }
            if (didPatch) { didPatch = false; if (System.Threading.Interlocked.Decrement(ref patched) == 0) new Harmony("heavyworld").UnpatchAll("heavyworld"); }
        }

        internal static void ShowParticles(ICoreServerAPI api, List<(Block Block, Vec3d At)> broken)
        {
            if (broken.Count == 0) return; int step = Math.Max(1, broken.Count / 60); var some = broken.Where((_, i) => i % step == 0).ToList(); var o = some[0].At;
            var m = new Shaken { X = o.X, Y = o.Y, Z = o.Z, Blocks = some.Select(k => k.Block.Id).ToArray(), At = some.SelectMany(k => new[] { (float)(k.At.X - o.X), (float)(k.At.Y - o.Y), (float)(k.At.Z - o.Z) }).ToArray() };
            var near = api.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(p => p.ConnectionState == EnumClientState.Playing && p.Entity != null && p.Entity.Pos.SquareDistanceTo(o) < 96 * 96).ToArray();
            if (near.Length > 0) api.Network.GetChannel("heavyworld").SendPacket(m, near);
        }

        static readonly SimpleParticleProperties leaf = new()
        {
            MinPos = new Vec3d(), AddPos = new Vec3d(1, 1, 1), MinQuantity = 2, AddQuantity = 5, LifeLength = 3.5f, MinSize = .2f, MaxSize = .5f, MinVelocity = new Vec3f(-1.2f, -.2f, -1.2f), AddVelocity = new Vec3f(2.4f, 2.4f, 2.4f),
            GravityEffect = .08f, ParticleModel = EnumParticleModel.Quad, WithTerrainCollision = true, DieOnRainHeightmap = false, WindAffected = true, WindAffectednes = .5f
        };
        void Fly(Shaken m)
        {
            if (capi?.World == null || m?.Blocks == null || m.At == null || m.At.Length < m.Blocks.Length * 3) return;
            for (int i = 0; i < m.Blocks.Length; i++)
            {
                if (capi.World.GetBlock(m.Blocks[i]) is not { Id: not 0 } b) continue; double x = m.X + m.At[i * 3], y = m.Y + m.At[i * 3 + 1], z = m.Z + m.At[i * 3 + 2];
                leaf.Color = b.GetRandomColor(capi, new BlockPos((int)x, (int)y, (int)z, 0), BlockFacing.UP) | unchecked((int)0xff000000); leaf.MinPos.Set(x - .5, y - .5, z - .5); capi.World.SpawnParticles(leaf);
            }
        }
    }
}
