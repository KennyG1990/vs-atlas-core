using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    public sealed class AtlasConfig
    {
        public int MaxBodiesTotal { get; set; } = 64;
        public int MaxBlocksPerGrid { get; set; } = 1500;
        public int MaxJointsPerBody { get; set; } = 12;
        public double MaxInteractRange { get; set; } = 7.0;
        public double MaxLinearSpeed { get; set; } = 35.0;
        public double MaxAngularSpeed { get; set; } = 6.0;
        public double MaxImpulsePerStep { get; set; } = 25000.0;
        public double SleepLinearThreshold { get; set; } = 0.02;
        public double SleepAngularThreshold { get; set; } = 0.02;
        public double SleepDelaySec { get; set; } = 2.0;

        public void Clamp()
        {
            MaxBodiesTotal = System.Math.Clamp(MaxBodiesTotal, 1, 512);
            MaxBlocksPerGrid = System.Math.Clamp(MaxBlocksPerGrid, 1, 8192);
            MaxJointsPerBody = System.Math.Clamp(MaxJointsPerBody, 1, 64);
            MaxInteractRange = double.IsFinite(MaxInteractRange) ? System.Math.Clamp(MaxInteractRange, 3.0, 32.0) : 7.0;
            MaxLinearSpeed = double.IsFinite(MaxLinearSpeed) ? System.Math.Clamp(MaxLinearSpeed, 1.0, 120.0) : 35.0;
            MaxAngularSpeed = double.IsFinite(MaxAngularSpeed) ? System.Math.Clamp(MaxAngularSpeed, 0.5, 30.0) : 6.0;
            MaxImpulsePerStep = double.IsFinite(MaxImpulsePerStep) ? System.Math.Clamp(MaxImpulsePerStep, 100.0, 250000.0) : 25000.0;
            SleepLinearThreshold = double.IsFinite(SleepLinearThreshold) ? System.Math.Clamp(SleepLinearThreshold, 0.001, 1.0) : 0.02;
            SleepAngularThreshold = double.IsFinite(SleepAngularThreshold) ? System.Math.Clamp(SleepAngularThreshold, 0.001, 1.0) : 0.02;
            SleepDelaySec = double.IsFinite(SleepDelaySec) ? System.Math.Clamp(SleepDelaySec, 0.25, 30.0) : 2.0;
        }
    }

    public sealed class VoxelCell
    {
        public int X { get; init; }
        public int Y { get; init; }
        public int Z { get; init; }
        public string BlockCode { get; set; }
        public int ResolvedBlockId { get; set; }
        public byte[] BlockEntityNbt { get; set; }
        public double CellMassKg { get; set; } = 600.0;
    }

    public sealed class SubGridBody : ISubGridBody
    {
        readonly object gate = new();
        readonly Dictionary<(int X, int Y, int Z), VoxelCell> voxels = new();
        readonly Dictionary<string, string> tags = new(StringComparer.OrdinalIgnoreCase);

        IWorldAccessor world;

        public Guid Id { get; }
        public string Name { get; set; }
        public Vec3d Position { get; internal set; } = new();
        public Vec3d PrevPosition { get; internal set; } = new();
        public QuaternionD RotationQuat { get; internal set; } = QuaternionD.Identity;
        public QuaternionD PrevRotationQuat { get; internal set; } = QuaternionD.Identity;

        // Separated client render-interpolation snapshot vs entity carry step poses (Spike 0.1 / Art & UX).
        public Vec3d RenderPrevPos { get; internal set; } = new();
        public QuaternionD RenderPrevQuat { get; internal set; } = QuaternionD.Identity;
        public Vec3d RenderTargetPos { get; internal set; } = new();
        public QuaternionD RenderTargetQuat { get; internal set; } = QuaternionD.Identity;
        public long LastPoseUpdateMs { get; internal set; }
        public double PoseIntervalMs { get; internal set; } = 50.0;
        public Vec3d CarryPrevPos { get; internal set; } = new();
        public QuaternionD CarryPrevQuat { get; internal set; } = QuaternionD.Identity;

        public AtlasQuatD Rotation => RotationQuat.ToApi();

        public Vec3d LinearVelocity { get; set; } = new();
        public Vec3d AngularVelocity { get; set; } = new();
        public double Mass { get; private set; } = 1000.0;
        public Vec3d LocalCenterOfMass { get; private set; } = new(0.5, 0.5, 0.5);
        public Vec3d InertiaDiag { get; private set; } = new(2000.0, 2000.0, 2000.0);
        public Vec3d LocalMin { get; private set; } = new();
        public Vec3d LocalMax { get; private set; } = new(1, 1, 1);
        public double BoundingRadius { get; private set; } = 1.5;

        public bool IsSleeping { get; internal set; }
        public bool IsAnchored { get; set; }
        public double LowMotionTimer { get; internal set; }
        public long Version { get; internal set; } = 1;
        public long MeshVersion { get; internal set; } = 1;
        public double LastStepDeltaYaw { get; internal set; }
        public Guid? CarrierBodyId { get; internal set; }

        public Vec3d AccumulatedForce { get; } = new();
        public Vec3d AccumulatedTorque { get; } = new();
        public IReadOnlyDictionary<string, string> Tags => tags;

        public int BlockCount { get { lock (gate) return voxels.Count; } }

        public SubGridBody(Guid id, string name, Vec3d worldPos, IWorldAccessor worldAccessor = null)
        {
            Id = id;
            Name = string.IsNullOrWhiteSpace(name) ? "subgrid" : name;
            Position = worldPos.Clone();
            PrevPosition = worldPos.Clone();
            RenderPrevPos = worldPos.Clone();
            RenderTargetPos = worldPos.Clone();
            CarryPrevPos = worldPos.Clone();
            world = worldAccessor;
        }

        internal void AttachWorld(IWorldAccessor worldAccessor)
        {
            if (worldAccessor == null) return;
            world = worldAccessor;
            bool changed = false;
            lock (gate)
            {
                foreach (var cell in voxels.Values)
                {
                    if (ResolveCell(cell)) changed = true;
                }
                if (changed) RecomputeMassPropertiesLocked();
            }
            if (changed) MeshVersion++;
        }

        bool ResolveCell(VoxelCell cell)
        {
            if (world == null || string.IsNullOrEmpty(cell.BlockCode)) return false;
            var b = world.GetBlock(new AssetLocation(cell.BlockCode));
            if (b == null || b.Id == 0) return false;
            bool idChanged = cell.ResolvedBlockId != b.Id;
            cell.ResolvedBlockId = b.Id;
            cell.CellMassKg = System.Math.Clamp(System.Math.Max(b.MaterialDensity, 250), 250, 8000);
            return idChanged;
        }

        public void SetTag(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            lock (gate)
            {
                if (value == null) tags.Remove(key);
                else tags[key] = value;
            }
            Version++;
        }

        public string GetBlockCode(int lx, int ly, int lz)
        {
            lock (gate) return voxels.TryGetValue((lx, ly, lz), out var cell) ? cell.BlockCode : null;
        }

        public bool TryGetCell(int lx, int ly, int lz, out VoxelCell copy)
        {
            lock (gate)
            {
                if (!voxels.TryGetValue((lx, ly, lz), out var c)) { copy = null; return false; }
                copy = new VoxelCell
                {
                    X = c.X, Y = c.Y, Z = c.Z,
                    BlockCode = c.BlockCode,
                    ResolvedBlockId = c.ResolvedBlockId,
                    BlockEntityNbt = c.BlockEntityNbt?.Clone() as byte[],
                    CellMassKg = c.CellMassKg
                };
                return true;
            }
        }

        public List<VoxelCell> SnapshotCells()
        {
            lock (gate)
            {
                var list = new List<VoxelCell>(voxels.Count);
                foreach (var c in voxels.Values)
                {
                    list.Add(new VoxelCell
                    {
                        X = c.X, Y = c.Y, Z = c.Z,
                        BlockCode = c.BlockCode,
                        ResolvedBlockId = c.ResolvedBlockId,
                        BlockEntityNbt = c.BlockEntityNbt?.Clone() as byte[],
                        CellMassKg = c.CellMassKg
                    });
                }
                return list;
            }
        }

        public bool SetBlock(int lx, int ly, int lz, string blockCode, byte[] blockEntityNbt = null)
        {
            bool remove = string.IsNullOrWhiteSpace(blockCode) || blockCode == "game:air" || blockCode == "air";
            lock (gate)
            {
                if (remove)
                {
                    if (!voxels.Remove((lx, ly, lz))) return false;
                }
                else
                {
                    var cell = new VoxelCell
                    {
                        X = lx, Y = ly, Z = lz,
                        BlockCode = blockCode,
                        BlockEntityNbt = blockEntityNbt?.Clone() as byte[]
                    };
                    ResolveCell(cell);
                    voxels[(lx, ly, lz)] = cell;
                }
                RecomputeMassPropertiesLocked();
            }
            Version++;
            MeshVersion++;
            Wake();
            return true;
        }

        public byte[] GetBlockEntityData(int lx, int ly, int lz)
        {
            lock (gate) return voxels.TryGetValue((lx, ly, lz), out var cell) ? cell.BlockEntityNbt?.Clone() as byte[] : null;
        }

        public bool SetBlockEntityData(int lx, int ly, int lz, byte[] nbt)
        {
            lock (gate)
            {
                if (!voxels.TryGetValue((lx, ly, lz), out var cell)) return false;
                cell.BlockEntityNbt = nbt?.Clone() as byte[];
            }
            Version++;
            Wake();
            return true;
        }

        void RecomputeMassPropertiesLocked()
        {
            if (voxels.Count == 0)
            {
                Mass = 500.0;
                LocalCenterOfMass = new Vec3d(0.5, 0.5, 0.5);
                InertiaDiag = new Vec3d(500.0, 500.0, 500.0);
                LocalMin = new Vec3d(0, 0, 0);
                LocalMax = new Vec3d(1, 1, 1);
                BoundingRadius = 1.5;
                return;
            }

            double totalM = 0.0;
            double sx = 0.0, sy = 0.0, sz = 0.0;
            int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;

            foreach (var c in voxels.Values)
            {
                double m = c.CellMassKg;
                totalM += m;
                sx += (c.X + 0.5) * m;
                sy += (c.Y + 0.5) * m;
                sz += (c.Z + 0.5) * m;
                if (c.X < minX) minX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Z < minZ) minZ = c.Z;
                if (c.X + 1 > maxX) maxX = c.X + 1;
                if (c.Y + 1 > maxY) maxY = c.Y + 1;
                if (c.Z + 1 > maxZ) maxZ = c.Z + 1;
            }

            Mass = System.Math.Max(totalM, 200.0);
            var com = new Vec3d(sx / Mass, sy / Mass, sz / Mass);
            LocalCenterOfMass = com;
            LocalMin = new Vec3d(minX, minY, minZ);
            LocalMax = new Vec3d(maxX, maxY, maxZ);

            double ix = 0.0, iy = 0.0, iz = 0.0;
            double maxR = 1.0;
            foreach (var c in voxels.Values)
            {
                double dx = (c.X + 0.5) - com.X;
                double dy = (c.Y + 0.5) - com.Y;
                double dz = (c.Z + 0.5) - com.Z;
                double m = c.CellMassKg;
                ix += m * (dy * dy + dz * dz + 1.0 / 6.0);
                iy += m * (dx * dx + dz * dz + 1.0 / 6.0);
                iz += m * (dx * dx + dy * dy + 1.0 / 6.0);
                double r = System.Math.Sqrt(dx * dx + dy * dy + dz * dz) + 0.9;
                if (r > maxR) maxR = r;
            }
            InertiaDiag = new Vec3d(System.Math.Max(ix, Mass * 0.4), System.Math.Max(iy, Mass * 0.4), System.Math.Max(iz, Mass * 0.4));
            BoundingRadius = maxR;
        }

        public void AddForce(Vec3d worldForce, Vec3d worldPoint = null)
        {
            if (IsAnchored || worldForce == null || !IsFinite(worldForce)) return;
            Wake();
            AccumulatedForce.Add(worldForce);
            if (worldPoint != null && IsFinite(worldPoint))
            {
                var r = worldPoint - Position;
                AccumulatedTorque.Add(Cross(r, worldForce));
            }
        }

        public void AddImpulse(Vec3d worldImpulse, Vec3d worldPoint = null)
        {
            if (IsAnchored || worldImpulse == null || !IsFinite(worldImpulse)) return;
            Wake();
            LinearVelocity.Add(worldImpulse.X / Mass, worldImpulse.Y / Mass, worldImpulse.Z / Mass);
            if (worldPoint != null && IsFinite(worldPoint))
            {
                var r = worldPoint - Position;
                var torq = Cross(r, worldImpulse);
                var localT = RotationQuat.UnrotateVector(torq);
                var localAngImp = new Vec3d(localT.X / InertiaDiag.X, localT.Y / InertiaDiag.Y, localT.Z / InertiaDiag.Z);
                AngularVelocity.Add(RotationQuat.RotateVector(localAngImp));
            }
        }

        public void AddTorque(Vec3d worldTorque)
        {
            if (IsAnchored || worldTorque == null || !IsFinite(worldTorque)) return;
            Wake();
            AccumulatedTorque.Add(worldTorque);
        }

        public void Wake()
        {
            IsSleeping = false;
            LowMotionTimer = 0.0;
        }

        public Vec3d LocalToWorld(Vec3d localPos)
        {
            var rel = localPos - LocalCenterOfMass;
            return Position + RotationQuat.RotateVector(rel);
        }

        public Vec3d PrevLocalToWorld(Vec3d localPos)
        {
            var rel = localPos - LocalCenterOfMass;
            return PrevPosition + PrevRotationQuat.RotateVector(rel);
        }

        public Vec3d PrevCarryLocalToWorld(Vec3d localPos)
        {
            var rel = localPos - LocalCenterOfMass;
            return CarryPrevPos + CarryPrevQuat.RotateVector(rel);
        }

        public void CurrentInterpolatedPose(long nowMs, out Vec3d pos, out QuaternionD rot)
        {
            if (LastPoseUpdateMs <= 0)
            {
                pos = Position;
                rot = RotationQuat;
                return;
            }
            double span = System.Math.Clamp(PoseIntervalMs, 25.0, 150.0);
            double alpha = System.Math.Clamp((nowMs - LastPoseUpdateMs) / span, 0.0, 1.0);
            pos = Lerp(RenderPrevPos, RenderTargetPos, alpha);
            rot = QuaternionD.Slerp(RenderPrevQuat, RenderTargetQuat, alpha);
        }

        public Vec3d WorldToLocal(Vec3d worldPos)
        {
            var rel = worldPos - Position;
            return RotationQuat.UnrotateVector(rel) + LocalCenterOfMass;
        }

        public Vec3d[] WorldObbCorners(double alpha = 1.0)
        {
            var pos = Lerp(PrevPosition, Position, alpha);
            var rot = QuaternionD.Slerp(PrevRotationQuat, RotationQuat, alpha);
            return WorldObbCornersAt(pos, rot);
        }

        public Vec3d[] WorldObbCornersAt(Vec3d pos, QuaternionD rot)
        {
            Vec3d ToW(double lx, double ly, double lz) => pos + rot.RotateVector(new Vec3d(lx, ly, lz) - LocalCenterOfMass);
            double x0 = LocalMin.X, y0 = LocalMin.Y, z0 = LocalMin.Z;
            double x1 = LocalMax.X, y1 = LocalMax.Y, z1 = LocalMax.Z;
            return new[]
            {
                ToW(x0, y0, z0), ToW(x1, y0, z0), ToW(x1, y0, z1), ToW(x0, y0, z1),
                ToW(x0, y1, z0), ToW(x1, y1, z0), ToW(x1, y1, z1), ToW(x0, y1, z1)
            };
        }

        internal static bool IsFinite(Vec3d v) =>
            double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

        internal static Vec3d Cross(Vec3d a, Vec3d b) => new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        internal static Vec3d Lerp(Vec3d a, Vec3d b, double t) => new(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t);
    }
}
