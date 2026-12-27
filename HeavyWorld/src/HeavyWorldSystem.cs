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
    }

    /// <summary>Leaves that have been knocked off, for the eye.</summary>
    [ProtoContract]
    public sealed class Shaken { [ProtoMember(1)] public int[] Blocks; [ProtoMember(2)] public float[] At; [ProtoMember(3)] public double X; [ProtoMember(4)] public double Y; [ProtoMember(5)] public double Z; }

    public sealed class HeavyWorldSystem : ModSystem
    {
        const string Rule = "heavyWorldTrees", Time = "heavyWorldFellingTime";
        /// <summary>The server's trees.</summary>
        public static Timber Woods { get; private set; }
        ICoreClientAPI capi; Harmony harmony; static int patched;

        internal static IAtlasPhysicsApi Atlas(ICoreAPI api) => api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
        internal static bool Trees(IWorldAccessor w) => w.Config.GetBool(Rule);
        internal static double FellingTime(IWorldAccessor w) => Math.Clamp(w.Config.GetDouble(Time, .6), .05, 1);
        public override double ExecuteOrder() => .6;

        public override void Start(ICoreAPI api)
        {
            api.Network.RegisterChannel("heavyworld").RegisterMessageType<Shaken>();
            if (System.Threading.Interlocked.Increment(ref patched) != 1) return;
            harmony = new Harmony("heavyworld");
            harmony.Patch(AccessTools.Method(typeof(ItemAxe), nameof(ItemAxe.OnBlockBrokenWith)), prefix: new HarmonyMethod(typeof(Felling), nameof(Felling.Cut)));
            harmony.Patch(AccessTools.Method(typeof(ItemAxe), nameof(ItemAxe.OnBlockBreaking)), postfix: new HarmonyMethod(typeof(Felling), nameof(Felling.Chop)));
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            Settings s = null; try { s = api.LoadModConfig<Settings>("heavyworld.json"); } catch (Exception e) { api.Logger.Warning($"[heavyworld] heavyworld.json cannot be read, so the usual settings count: {e.Message}"); }
            if (s == null) { s = new Settings(); api.StoreModConfig(s, "heavyworld.json"); }
            // A setting of the world, so that every player's game knows it and does the same as the server.
            api.Event.SaveGameLoaded += () => { api.World.Config.SetBool(Rule, s.Trees); api.World.Config.SetDouble(Time, s.FellingTime); };
            if (Atlas(api) is { } atlas) Woods = new Timber(api, atlas, s); else api.Logger.Error("[heavyworld] Atlas Core is not there, so nothing falls.");
        }

        public override void StartClientSide(ICoreClientAPI api) { capi = api; api.Network.GetChannel("heavyworld").SetMessageHandler<Shaken>(Fly); }

        public override void Dispose() { if (capi == null) Woods = null; if (System.Threading.Interlocked.Decrement(ref patched) == 0) new Harmony("heavyworld").UnpatchAll("heavyworld"); }

        static readonly SimpleParticleProperties leaf = new()
        {
            AddPos = new Vec3d(1, 1, 1), MinQuantity = 2, AddQuantity = 5, LifeLength = 3.5f, MinSize = .2f, MaxSize = .5f, MinVelocity = new Vec3f(-1.2f, -.2f, -1.2f), AddVelocity = new Vec3f(2.4f, 2.4f, 2.4f),
            GravityEffect = .08f, ParticleModel = EnumParticleModel.Quad, WithTerrainCollision = true, DieOnRainHeightmap = false, WindAffected = true, WindAffectednes = .5f
        };
        void Fly(Shaken m)
        {
            if (m?.Blocks == null || m.At == null || m.At.Length < m.Blocks.Length * 3) return;
            for (int i = 0; i < m.Blocks.Length; i++)
            {
                if (capi.World.GetBlock(m.Blocks[i]) is not { Id: not 0 } b) continue; double x = m.X + m.At[i * 3], y = m.Y + m.At[i * 3 + 1], z = m.Z + m.At[i * 3 + 2];
                leaf.Color = b.GetRandomColor(capi, new BlockPos((int)x, (int)y, (int)z, 0), BlockFacing.UP) | unchecked((int)0xff000000); leaf.MinPos.Set(x - .5, y - .5, z - .5); capi.World.SpawnParticles(leaf);
            }
        }
    }
}
