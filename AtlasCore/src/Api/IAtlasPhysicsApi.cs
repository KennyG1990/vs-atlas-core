using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Api
{
    public enum JointType
    {
        RevoluteHinge = 0,
        EntityDraftHitch = 1,
        PrismaticSlider = 2,
        WheelSuspension = 3,
        RopeTether = 4,
        WeldDock = 5
    }

    public readonly record struct AtlasQuatD(double X, double Y, double Z, double W);

    public sealed class JointSpec
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public JointType Type { get; set; }
        public Guid BodyAId { get; set; }
        public Guid BodyBId { get; set; }
        public long TargetEntityId { get; set; }
        public Vec3d LocalAnchorA { get; set; } = new();
        public Vec3d LocalAnchorB { get; set; } = new();
        public Vec3d LocalAxisA { get; set; } = new(0, 1, 0);
        public Vec3d LocalAxisB { get; set; } = new(0, 1, 0);
        public double MinLimit { get; set; }
        public double MaxLimit { get; set; }
        public double Stiffness { get; set; } = 0.85;
        public double Damping { get; set; } = 0.25;
        public double RestLength { get; set; } = 1.0;
        public double SteerAngleRad { get; set; }
        public double MotorTarget { get; set; }
    }

    public sealed class JointHandle
    {
        public Guid Id { get; init; }
        public JointType Type { get; init; }
        public Guid BodyAId { get; init; }
        public Guid BodyBId { get; init; }
        public long TargetEntityId { get; init; }
        public double CurrentAngleRad { get; set; }
        public double LastStrain { get; set; }
    }

    public sealed class SubGridRaycastHit
    {
        public ISubGridBody Body { get; init; }
        public BlockPos LocalPos { get; init; }
        public BlockFacing Face { get; init; }
        public Vec3d WorldHitPos { get; init; }
        public double Distance { get; init; }
    }

    public interface ISubGridBody
    {
        Guid Id { get; }
        string Name { get; set; }
        Vec3d Position { get; }
        AtlasQuatD Rotation { get; }
        Vec3d LinearVelocity { get; set; }
        Vec3d AngularVelocity { get; set; }
        double Mass { get; }
        Vec3d LocalCenterOfMass { get; }
        bool IsSleeping { get; }
        /// <summary>How many of its blocks' worth of space is under water right now.</summary>
        double SubmergedBlocks { get; }
        /// <summary>The cloth bags aboard that can hold hot air.</summary>
        IReadOnlyList<IGasBag> Bags { get; }
        /// <summary>How hard the air around it pushes, in kg per block (see Air.Thickness), how warm it is and where it is going.</summary>
        double AirDensity { get; }
        double OutsideCelsius { get; }
        Vec3d Wind { get; }
        /// <summary>What water and wind hold it back with right now, in newtons.</summary>
        Vec3d Drag { get; }
        /// <summary>Goes up whenever a block is added, changed or taken away.</summary>
        long BlocksVersion { get; }
        /// <summary>It lies on the ground or on another body.</summary>
        bool OnGround { get; }
        bool IsAnchored { get; set; }
        int BlockCount { get; }
        IReadOnlyDictionary<string, string> Tags { get; }

        void SetTag(string key, string value);
        /// <summary>Local positions of all blocks of this body.</summary>
        IReadOnlyList<BlockPos> GetBlockPositions();
        string GetBlockCode(int lx, int ly, int lz);
        bool SetBlock(int lx, int ly, int lz, string blockCode, byte[] blockEntityNbt = null);
        byte[] GetBlockEntityData(int lx, int ly, int lz);
        bool SetBlockEntityData(int lx, int ly, int lz, byte[] nbt);
        void AddForce(Vec3d worldForce, Vec3d worldPoint = null);
        void AddImpulse(Vec3d worldImpulse, Vec3d worldPoint = null);
        void AddTorque(Vec3d worldTorque);
        void Wake();
        Vec3d LocalToWorld(Vec3d localPos);
        Vec3d WorldToLocal(Vec3d worldPos);
        /// <summary>Velocity of the point of this body that is at a world position, turning included.</summary>
        Vec3d VelocityAt(Vec3d worldPoint);
        /// <summary>A direction of the body, turned the way it lies in the world, and back.</summary>
        Vec3d DirectionToWorld(Vec3d local);
        Vec3d DirectionToLocal(Vec3d world);
        /// <summary>Numbers that change all the time (a shaft's speed, a rudder's angle). Set on the server, they reach every player's game smoothly, in step with the movement.</summary>
        void SetSignal(string key, double value);
        double GetSignal(string key);
    }

    /// <summary>Cloth that keeps hot air from rising away. What it carries follows from its size and from how hot it is, nothing else.</summary>
    public interface IGasBag
    {
        double Volume { get; }
        double Celsius { get; }
        double Outside { get; }
        double MaxCelsius { get; }
        double LiftKg { get; }
        double MostLiftKg { get; }
        double LiftPerDegreeKg { get; }
        Vec3d LocalCentre { get; }
        /// <summary>Every cell it takes up, cloth and hot air alike, in local coordinates.</summary>
        IReadOnlyCollection<(int X, int Y, int Z)> Space { get; }
        double JoulesPerDegree { get; }
        /// <summary>What goes out through the cloth.</summary>
        double LossWatts { get; }
        void AddHeat(double joules);
        void Vent(double share);
    }

    /// <summary>The blocks around a block, whether it stands in the world or sails on a body.</summary>
    public interface IGridView
    {
        Block GetBlock(int x, int y, int z);
        /// <summary>The body it is part of, or null in the world.</summary>
        ISubGridBody Body { get; }
    }

    /// <summary>A block whose shape depends on its neighbours. Implement it on the Block class; Atlas Core then draws it the same way aboard as in the world.</summary>
    public interface IGridMeshed { void OnGridMesh(IGridView grid, int x, int y, int z, ref MeshData mesh); }

    /// <summary>A block with parts that move on a body: wheels, propellers, rudders, ropes. Atlas Core draws them, with shadows.</summary>
    public interface IGridParts
    {
        IEnumerable<GridPart> CreateParts(ICoreClientAPI capi, IGridView grid, int x, int y, int z);
        /// <summary>True when the parts are all there is to see of the block.</summary>
        bool ReplacesBlock => false;
        /// <summary>True when the parts depend on more of the body than the blocks right next to this one, like a balloon with ropes down to the hull.</summary>
        bool WholeBody => false;
    }

    /// <summary>Moving parts for blocks of the game itself, such as its axles and gears.</summary>
    public static class GridLooks
    {
        public static readonly List<(System.Func<Block, bool> Which, IGridParts Parts)> Extra = new();
        internal static IGridParts Of(Block b)
        {
            if (b is IGridParts own) return own;
            foreach (var (which, parts) in Extra) if (which(b)) return parts;
            return null;
        }
    }

    public sealed class GridPart
    {
        /// <summary>In local coordinates of the body.</summary>
        public MeshData Mesh;
        /// <summary>Applied to the mesh before it is placed on the body. Update it in <see cref="Update"/>.</summary>
        public float[] Matrix = Mat4f.Create();
        public System.Action<GridPart, ISubGridBody, float> Update;
        public int Glow;
        public bool Hidden, TwoSided;
        /// <summary>Hangs out in the open, like a balloon: nothing aboard shades it.</summary>
        public bool OpenAir;
        /// <summary>Light it gives off, and where. May change every frame.</summary>
        public Vec3f Light;
        public Vec3d LightAt;
        internal MultiTextureMeshRef Ref;
    }

    public interface IForceProvider
    {
        string ProviderId { get; }
        void ApplyForces(ISubGridBody body, double dt, ICoreServerAPI sapi);
    }

    public interface IBuoyancyField
    {
        string FieldId { get; }
        bool TrySampleBuoyancy(Vec3d worldPos, out double fluidDensity, out Vec3d flowVelocity);
    }

    public interface IAtlasPhysicsApi
    {
        ISubGridBody GetBody(Guid id);
        /// <summary>
        /// Where on a body somebody stands, in the body's own space, or null when they are not aboard. Ask this instead of turning their world position
        /// into a place on deck: on a slow line, or while their game hangs, that position trails behind a body that moves.
        /// </summary>
        Vec3d WhereAboard(long entityId, Guid bodyId);
        /// <summary>
        /// While a body moves, its blocks stand in the game's hidden dimension, where the game runs them like any others. A click on one, or a block entity's own position, is a place there.
        /// This says which body that is and which of its cells.
        /// </summary>
        bool TryFindAboard(BlockPos pos, out ISubGridBody body, out BlockPos cell);
        /// <summary>The other way round: where the block of this cell stands, to ask the game's block accessor about it. Null while the body has no such place yet.</summary>
        BlockPos LivePos(Guid bodyId, int x, int y, int z);
        IReadOnlyList<ISubGridBody> GetAllBodies();
        ISubGridBody CreateBody(string name, Vec3d worldOrigin);
        ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8);
        /// <summary>Lists the connected build at a position without changing anything.</summary>
        bool TryScanBuild(BlockPos seedPos, int maxRadius, out List<BlockPos> blocks, out string error);
        /// <summary>Assembles the whole connected build, or takes nothing and explains why.</summary>
        bool TryAssembleFromWorld(string name, BlockPos seedPos, int maxRadius, out ISubGridBody body, out string error);
        bool RemoveBody(Guid id);

        /// <summary>Client only. Works out what these blocks, which still stand in the world, would be as a body: its bags, its weight. Nothing is shown and nothing changes.</summary>
        ISubGridBody Model(IReadOnlyList<(BlockPos At, Block Block)> blocks);
        /// <summary>Client only. Draws a model where its blocks stand, the way they would look aboard, until it is taken away again.</summary>
        void ShowModel(ISubGridBody model, bool show);

        bool TryCreateJoint(JointSpec spec, out JointHandle handle, out string error);
        bool RemoveJoint(Guid jointId);
        IReadOnlyList<JointHandle> GetAllJoints();
        JointHandle GetJoint(Guid jointId);

        void RegisterForceProvider(IForceProvider provider);
        void UnregisterForceProvider(string providerId);
        void RegisterBuoyancyField(IBuoyancyField field);
        void UnregisterBuoyancyField(string fieldId);

        SubGridRaycastHit RaycastSubGrids(Vec3d rayOrigin, Vec3d rayDir, double maxRange = 6.0);
    }
}
