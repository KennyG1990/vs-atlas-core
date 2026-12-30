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
        [ProtoMember(3)] public List<AtlasRopeDto> Ropes = new();
        [ProtoMember(4)] public List<AtlasClothDto> Cloths = new();
        [ProtoMember(5)] public List<AtlasSpanDto> Spans = new();
        [ProtoMember(6)] public List<AtlasAwayDto> Away;
    }

    public static class AtlasSaveStore
    {
        public const string SaveKey = "atlasphysics.state.v1";

        public static AtlasBodySnapshotDto ToSnapshotDto(SubGridBody body)
        {
            var at = body.LocalToWorld(new Vec3d()); var going = body.VelocityAt(at);
            var dto = new AtlasBodySnapshotDto
            {
                Id = body.Id.ToString("N"),
                Name = body.Name,
                Corner = true, Px = at.X, Py = at.Y, Pz = at.Z,
                Rx = body.RotationQuat.X,
                Ry = body.RotationQuat.Y,
                Rz = body.RotationQuat.Z,
                Rw = body.RotationQuat.W,
                Vx = going.X,
                Vy = going.Y,
                Vz = going.Z,
                Ax = body.AngularVelocity.X,
                Ay = body.AngularVelocity.Y,
                Az = body.AngularVelocity.Z,
                Anchored = body.IsAnchored,
                Sleeping = body.IsSleeping,
                Berth = body.Berth,
                Supported = body.SupportedByWorld || body.SubmergedBlocks > 0 || body.GroundedOnWorld
            };
            var cells = body.SnapshotCells(); var plain = new List<(int, int, int, string)>(cells.Count);
            foreach (var c in cells)
                if (c.BlockEntityNbt == null && c.BlockCode != null) plain.Add((c.X, c.Y, c.Z, c.BlockCode));
                else dto.Voxels.Add(new AtlasVoxelDto { X = c.X, Y = c.Y, Z = c.Z, BlockCode = c.BlockCode, BlockEntityNbt = c.BlockEntityNbt });
            dto.Pack(plain);
            foreach (var kv in body.Tags)
                dto.Tags.Add(new AtlasTagDto { Key = kv.Key, Value = kv.Value });
            // A ship that has only just come into being has neither heat in its bag nor water in its hull. Everybody can work out its shape for themselves.
            if (body.Drawn) { dto.BagCelsius = body.BagCelsius; dto.BasinWater = body.Map.Basins.ConvertAll(b => b.Water).ToArray(); dto.BasinAir = body.Map.Basins.ConvertAll(b => b.Air).ToArray(); }
            dto.BasinLeaks = body.BasinLeaks;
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
                IsSleeping = dto.Sleeping,
                SupportedByWorld = dto.Supported
            };
            body.SetBlocks(dto.Blocks());
            foreach (var t in dto.Tags)
                body.SetTag(t.Key, t.Value);
            if (dto.ServerTags != null) foreach (var t in dto.ServerTags) body.SetServerTag(t.Key, t.Value);
            if (dto.Signals != null) foreach (var (k, v) in dto.Signals) body.SetSignal(k, v);
            if (dto.BagCelsius != null) body.BagCelsius = dto.BagCelsius;
            if (dto.BasinWater != null) body.BasinWater = dto.BasinWater;
            if (dto.BasinAir != null) body.BasinAir = dto.BasinAir;
            if (dto.BasinLeaks != null) body.BasinLeaks = dto.BasinLeaks;
            if (world?.Side == EnumAppSide.Client && body.BlockCount > 400) body.Draw();
            // The centre of mass is only known once every block is in, and it is what Position stands for.
            if (dto.Corner)
            {
                if (world?.Side == EnumAppSide.Server) body.TakeAir();
                body.Position = new Vec3d(dto.Px, dto.Py, dto.Pz); body.Position = body.LocalToWorld(body.LocalCenterOfMass + body.LocalCenterOfMass);          // the corner is there now, so this is the middle
                body.LinearVelocity = body.LinearVelocity + SubGridBody.Cross(body.AngularVelocity, body.Position - new Vec3d(dto.Px, dto.Py, dto.Pz));
            }
            else body.Position = new Vec3d(dto.Px, dto.Py, dto.Pz);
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
            {
                var dto = ToSnapshotDto(b); payload.Bodies.Add(dto);
                if (b.ServerTags.Count > 0) { dto.ServerTags = new(); foreach (var (k, v) in b.ServerTags) dto.ServerTags.Add(new AtlasTagDto { Key = k, Value = v }); }
            }
            foreach (var j in reg.Joints.SnapshotSpecs())
                payload.Joints.Add(ToJointDto(j));
            foreach (var r in reg.Ropes.Values) payload.Ropes.Add(r.Pack());
            foreach (var c in reg.Cloths.Values) payload.Cloths.Add(c.Pack());
            foreach (var s in reg.Spans.Values) payload.Spans.Add(s.Pack());
            payload.Away = reg.Away.Pack();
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
            // Putting a body together wakes it. What slept on an axle, held by ropes or by a ledge, sleeps on.
            foreach (var bDto in payload.Bodies) if (bDto.Sleeping && Guid.TryParse(bDto.Id, out var bid) && reg.Bodies.TryGetValue(bid, out var slept) && slept.Axle != null) slept.IsSleeping = true;
            foreach (var cDto in payload.Cloths ?? new()) if (Cloth.Unpack(cDto) is { } cloth) reg.Cloths[cloth.Id] = cloth;
            foreach (var rDto in payload.Ropes)
            {
                if (Rope.Unpack(rDto) is not { } r) continue;
                // Nobody is there yet to hold on to anything.
                if (r.A.Tie == RopeTie.Hand) r.A = RopeEnd.Loose();
                if (r.B.Tie == RopeTie.Hand) r.B = RopeEnd.Loose();
                // Entity chunks can finish loading slightly after save restore: protect entity traces from premature detach during reload.
                if (r.A.Tie == RopeTie.Entity || r.B.Tie == RopeTie.Entity) r.ReloadGrace = 5.0;
                // What hung there asleep goes on sleeping, and its ropes with it. Woken, they would jerk a little and let it sink with every restart.
                bool Sleeps(RopeEnd e) => e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b) && b.Axle != null && b.IsSleeping;
                r.Line.Asleep = Sleeps(r.A) || Sleeps(r.B);
                reg.Ropes[r.Id] = r;
            }
            foreach (var sDto in payload.Spans ?? new())
                if (Span.Unpack(sDto) is { } span) reg.Spans[span.Id] = span;
            reg.Away.Unpack(payload.Away);
        }
    }
}
