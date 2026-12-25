using System;
using System.Collections.Generic;
using System.IO;
using AtlasCore.Api;
using AtlasCore.Math;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Persistence
{
    [ProtoContract]
    public sealed class AtlasSavedWorldDto
    {
        [ProtoMember(1)] public List<AtlasBodySnapshotDto> Bodies = new();
        [ProtoMember(2)] public List<AtlasJointDto> Joints = new();
    }

    public static class AtlasSaveStore
    {
        public const string SaveKey = "atlasphysics.state.v1";

        public static AtlasBodySnapshotDto ToSnapshotDto(SubGridBody body)
        {
            var dto = new AtlasBodySnapshotDto
            {
                Id = body.Id.ToString("N"),
                Name = body.Name,
                Px = body.Position.X,
                Py = body.Position.Y,
                Pz = body.Position.Z,
                Rx = body.RotationQuat.X,
                Ry = body.RotationQuat.Y,
                Rz = body.RotationQuat.Z,
                Rw = body.RotationQuat.W,
                Vx = body.LinearVelocity.X,
                Vy = body.LinearVelocity.Y,
                Vz = body.LinearVelocity.Z,
                Ax = body.AngularVelocity.X,
                Ay = body.AngularVelocity.Y,
                Az = body.AngularVelocity.Z,
                Anchored = body.IsAnchored,
                Sleeping = body.IsSleeping,
                Berth = body.Berth
            };
            foreach (var c in body.SnapshotCells())
            {
                dto.Voxels.Add(new AtlasVoxelDto
                {
                    X = c.X, Y = c.Y, Z = c.Z,
                    BlockCode = c.BlockCode,
                    BlockEntityNbt = c.BlockEntityNbt
                });
            }
            foreach (var kv in body.Tags)
                dto.Tags.Add(new AtlasTagDto { Key = kv.Key, Value = kv.Value });
            dto.BagCelsius = body.BagCelsius;
            dto.BasinWater = body.Map.Basins.ConvertAll(b => b.Water).ToArray();
            dto.Signals = body.CopySignals();
            return dto;
        }

        public static SubGridBody FromSnapshotDto(AtlasBodySnapshotDto dto, IWorldAccessor world)
        {
            if (dto == null || !Guid.TryParse(dto.Id, out var id)) id = Guid.NewGuid();
            var body = new SubGridBody(id, dto.Name, new Vec3d(dto.Px, dto.Py, dto.Pz), world)
            {
                RotationQuat = new QuaternionD(dto.Rx, dto.Ry, dto.Rz, dto.Rw).Normalized(),
                PrevRotationQuat = new QuaternionD(dto.Rx, dto.Ry, dto.Rz, dto.Rw).Normalized(),
                LinearVelocity = new Vec3d(dto.Vx, dto.Vy, dto.Vz),
                AngularVelocity = new Vec3d(dto.Ax, dto.Ay, dto.Az),
                IsAnchored = dto.Anchored,
                IsSleeping = dto.Sleeping
            };
            foreach (var v in dto.Voxels)
                body.SetBlock(v.X, v.Y, v.Z, v.BlockCode, v.BlockEntityNbt);
            foreach (var t in dto.Tags)
                body.SetTag(t.Key, t.Value);
            if (dto.Signals != null) foreach (var (k, v) in dto.Signals) body.SetSignal(k, v);
            if (dto.BagCelsius != null) body.BagCelsius = dto.BagCelsius;
            if (dto.BasinWater != null)
                for (int i = 0; i < System.Math.Min(dto.BasinWater.Length, body.Map.Basins.Count); i++) body.Map.Basins[i].Water = dto.BasinWater[i];
            // The centre of mass is only known once every block is in, and it is what Position stands for.
            body.Position = new Vec3d(dto.Px, dto.Py, dto.Pz);
            body.PrevPosition = body.Position.Clone();
            return body;
        }

        public static AtlasJointDto ToJointDto(JointSpec s) => new()
        {
            Id = s.Id.ToString("N"),
            Type = (int)s.Type,
            BodyAId = s.BodyAId.ToString("N"),
            BodyBId = s.BodyBId.ToString("N"),
            TargetEntityId = s.TargetEntityId,
            AnchorAx = s.LocalAnchorA.X, AnchorAy = s.LocalAnchorA.Y, AnchorAz = s.LocalAnchorA.Z,
            AnchorBx = s.LocalAnchorB.X, AnchorBy = s.LocalAnchorB.Y, AnchorBz = s.LocalAnchorB.Z,
            AxisAx = s.LocalAxisA.X, AxisAy = s.LocalAxisA.Y, AxisAz = s.LocalAxisA.Z,
            AxisBx = s.LocalAxisB.X, AxisBy = s.LocalAxisB.Y, AxisBz = s.LocalAxisB.Z,
            MinLimit = s.MinLimit, MaxLimit = s.MaxLimit,
            Stiffness = s.Stiffness, Damping = s.Damping,
            RestLength = s.RestLength, SteerAngleRad = s.SteerAngleRad, MotorTarget = s.MotorTarget
        };

        public static JointSpec FromJointDto(AtlasJointDto d)
        {
            Guid.TryParse(d.Id, out var jid);
            Guid.TryParse(d.BodyAId, out var aid);
            Guid.TryParse(d.BodyBId, out var bid);
            return new JointSpec
            {
                Id = jid == Guid.Empty ? Guid.NewGuid() : jid,
                Type = (JointType)d.Type,
                BodyAId = aid,
                BodyBId = bid,
                TargetEntityId = d.TargetEntityId,
                LocalAnchorA = new Vec3d(d.AnchorAx, d.AnchorAy, d.AnchorAz),
                LocalAnchorB = new Vec3d(d.AnchorBx, d.AnchorBy, d.AnchorBz),
                LocalAxisA = new Vec3d(d.AxisAx, d.AxisAy, d.AxisAz),
                LocalAxisB = new Vec3d(d.AxisBx, d.AxisBy, d.AxisBz),
                MinLimit = d.MinLimit, MaxLimit = d.MaxLimit,
                Stiffness = d.Stiffness, Damping = d.Damping,
                RestLength = d.RestLength, SteerAngleRad = d.SteerAngleRad, MotorTarget = d.MotorTarget
            };
        }

        public static byte[] Serialize(SideRegistry reg)
        {
            var payload = new AtlasSavedWorldDto();
            foreach (var b in reg.Bodies.Values)
                payload.Bodies.Add(ToSnapshotDto(b));
            foreach (var j in reg.Joints.SnapshotSpecs())
                payload.Joints.Add(ToJointDto(j));
            using var ms = new MemoryStream();
            Serializer.Serialize(ms, payload);
            return ms.ToArray();
        }

        public static void DeserializeInto(byte[] bytes, SideRegistry reg, IWorldAccessor world)
        {
            if (bytes == null || bytes.Length == 0) return;
            AtlasSavedWorldDto payload;
            using (var ms = new MemoryStream(bytes))
                payload = Serializer.Deserialize<AtlasSavedWorldDto>(ms);
            if (payload == null) return;

            reg.ClearAll();
            foreach (var bDto in payload.Bodies)
            {
                var body = FromSnapshotDto(bDto, world);
                reg.Bodies[body.Id] = body;
            }
            foreach (var jDto in payload.Joints)
            {
                var spec = FromJointDto(jDto);
                reg.Joints.TryAdd(spec, id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out _, out _);
            }
        }
    }
}
