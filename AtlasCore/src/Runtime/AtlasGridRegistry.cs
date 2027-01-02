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

    public sealed class SpanCarrierState
    {
        public Guid SpanId { get; set; }
        public double U { get; set; }
        public double V { get; set; }
        public Vec3d LastSurfacePos { get; set; } = new();
        public long LastContactMs { get; set; }
        internal long SeenContactMs = long.MinValue;
        internal double StaleSec;
    }

    /// <summary>
    /// Strict EnumAppSide-isolated storage so integrated single-player client and server threads never race.
    /// </summary>
    public sealed class SideRegistry
    {
        public EnumAppSide Side { get; }
        public AtlasConfig Config { get; } = new();
        public ConcurrentDictionary<Guid, SubGridBody> Bodies { get; } = new();
        /// <summary>Blocks of the world that are only drawn as a body. Physics never sees them.</summary>
        internal ConcurrentDictionary<Guid, SubGridBody> Models { get; } = new();
        internal IEnumerable<SubGridBody> Drawn { get { foreach (var b in Bodies.Values) yield return b; foreach (var m in Models.Values) yield return m; } }
        /// <summary>Which body lies in which berth.</summary>
        internal ConcurrentDictionary<int, Guid> Berthed { get; } = new();
        public ConcurrentDictionary<long, CarrierState> EntityCarriers { get; } = new();
        public ConcurrentDictionary<long, SpanCarrierState> SpanCarriers { get; } = new();
        internal ConcurrentDictionary<long, Guid> CrossingOnto { get; } = new();
        /// <summary>Who left the game aboard, and comes back there.</summary>
        internal Away Away { get; } = new();
        internal Guests Guests { get; } = new();
        internal ConcurrentDictionary<long, Guid> CrossingOff { get; } = new();
        internal JointSolver Joints { get; }
        internal ConcurrentDictionary<Guid, Rope> Ropes { get; } = new();
        internal ConcurrentDictionary<Guid, Cloth> Cloths { get; } = new();
        internal ConcurrentDictionary<Guid, Span> Spans { get; } = new();

        public SideRegistry(EnumAppSide side)
        {
            Side = side;
            Joints = new JointSolver(Config);
        }

        public void ClearAll()
        {
            Bodies.Clear();
            Berthed.Clear();
            EntityCarriers.Clear();
            SpanCarriers.Clear();
            CrossingOnto.Clear(); Away.Clear(); Guests.Clear();
            CrossingOff.Clear();
            Joints.Clear();
            Ropes.Clear(); Cloths.Clear(); Spans.Clear();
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
