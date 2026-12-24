using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    public sealed class CarrierState
    {
        public Guid BodyId { get; set; }
        public Vec3d LastLocalPos { get; set; } = new();
        public long LastContactMs { get; set; }
    }

    /// <summary>
    /// Strict EnumAppSide-isolated storage so integrated single-player client and server threads never race.
    /// </summary>
    public sealed class SideRegistry
    {
        public EnumAppSide Side { get; }
        public AtlasConfig Config { get; internal set; } = new();
        public ConcurrentDictionary<Guid, SubGridBody> Bodies { get; } = new();
        public ConcurrentDictionary<long, CarrierState> EntityCarriers { get; } = new();
        internal JointSolver Joints { get; private set; }

        public SideRegistry(EnumAppSide side)
        {
            Side = side;
            Config.Clamp();
            Joints = new JointSolver(Config);
        }

        public void ApplyConfig(AtlasConfig cfg)
        {
            Config = cfg ?? new AtlasConfig();
            Config.Clamp();
            Joints = new JointSolver(Config);
        }

        public void ClearAll()
        {
            Bodies.Clear();
            EntityCarriers.Clear();
            Joints.Clear();
        }
    }

    public static class AtlasGridRegistry
    {
        static readonly object gate = new();
        static SideRegistry serverRegistry = new(EnumAppSide.Server);
        static SideRegistry clientRegistry = new(EnumAppSide.Client);

        internal static IBlockAccessor ServerBlockAccessor;
        internal static IBlockAccessor ClientBlockAccessor;

        public static SideRegistry ForSide(EnumAppSide? side) => side switch
        {
            EnumAppSide.Server => serverRegistry,
            EnumAppSide.Client => clientRegistry,
            _ => null
        };

        public static void ResetSide(EnumAppSide side)
        {
            lock (gate)
            {
                if (side == EnumAppSide.Server) { serverRegistry.ClearAll(); serverRegistry = new(EnumAppSide.Server); ServerBlockAccessor = null; }
                else { clientRegistry.ClearAll(); clientRegistry = new(EnumAppSide.Client); ClientBlockAccessor = null; }
            }
        }
    }
}
