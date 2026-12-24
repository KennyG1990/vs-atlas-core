using System;
using System.Collections.Generic;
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
        bool IsAnchored { get; set; }
        int BlockCount { get; }
        IReadOnlyDictionary<string, string> Tags { get; }

        void SetTag(string key, string value);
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
        IReadOnlyList<ISubGridBody> GetAllBodies();
        ISubGridBody CreateBody(string name, Vec3d worldOrigin);
        ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8);
        bool RemoveBody(Guid id);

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
