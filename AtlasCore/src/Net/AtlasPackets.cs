using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AtlasCore.Net
{
    [ProtoContract]
    public sealed class AtlasVoxelDto
    {
        [ProtoMember(1)] public int X;
        [ProtoMember(2)] public int Y;
        [ProtoMember(3)] public int Z;
        [ProtoMember(4)] public string BlockCode;
        [ProtoMember(5)] public byte[] BlockEntityNbt;
    }

    [ProtoContract]
    public sealed class AtlasTagDto
    {
        [ProtoMember(1)] public string Key;
        [ProtoMember(2)] public string Value;
    }

    [ProtoContract]
    public sealed class AtlasBodySnapshotDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public string Name;
        [ProtoMember(3)] public double Px;
        [ProtoMember(4)] public double Py;
        [ProtoMember(5)] public double Pz;
        [ProtoMember(6)] public double Rx;
        [ProtoMember(7)] public double Ry;
        [ProtoMember(8)] public double Rz;
        [ProtoMember(9)] public double Rw;
        [ProtoMember(10)] public double Vx;
        [ProtoMember(11)] public double Vy;
        [ProtoMember(12)] public double Vz;
        [ProtoMember(13)] public double Ax;
        [ProtoMember(14)] public double Ay;
        [ProtoMember(15)] public double Az;
        [ProtoMember(16)] public bool Anchored;
        [ProtoMember(17)] public bool Sleeping;
        [ProtoMember(18)] public List<AtlasVoxelDto> Voxels = new();
        [ProtoMember(19)] public List<AtlasTagDto> Tags = new();
    }

    [ProtoContract]
    public sealed class AtlasJointDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public int Type;
        [ProtoMember(3)] public string BodyAId;
        [ProtoMember(4)] public string BodyBId;
        [ProtoMember(5)] public long TargetEntityId;
        [ProtoMember(6)] public double AnchorAx;
        [ProtoMember(7)] public double AnchorAy;
        [ProtoMember(8)] public double AnchorAz;
        [ProtoMember(9)] public double AnchorBx;
        [ProtoMember(10)] public double AnchorBy;
        [ProtoMember(11)] public double AnchorBz;
        [ProtoMember(12)] public double AxisAx;
        [ProtoMember(13)] public double AxisAy;
        [ProtoMember(14)] public double AxisAz;
        [ProtoMember(15)] public double AxisBx;
        [ProtoMember(16)] public double AxisBy;
        [ProtoMember(17)] public double AxisBz;
        [ProtoMember(18)] public double MinLimit;
        [ProtoMember(19)] public double MaxLimit;
        [ProtoMember(20)] public double Stiffness;
        [ProtoMember(21)] public double Damping;
        [ProtoMember(22)] public double RestLength;
        [ProtoMember(23)] public double SteerAngleRad;
        [ProtoMember(24)] public double MotorTarget;
    }

    [ProtoContract]
    public sealed class AtlasPoseDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public double Px;
        [ProtoMember(3)] public double Py;
        [ProtoMember(4)] public double Pz;
        [ProtoMember(5)] public double Rx;
        [ProtoMember(6)] public double Ry;
        [ProtoMember(7)] public double Rz;
        [ProtoMember(8)] public double Rw;
        [ProtoMember(9)] public double Vx;
        [ProtoMember(10)] public double Vy;
        [ProtoMember(11)] public double Vz;
        [ProtoMember(12)] public double Ax;
        [ProtoMember(13)] public double Ay;
        [ProtoMember(14)] public double Az;
        [ProtoMember(15)] public bool Anchored;
        [ProtoMember(16)] public bool Sleeping;
        [ProtoMember(17)] public double LastStepDeltaYaw;
    }

    [ProtoContract]
    public sealed class AtlasFullSyncPacket
    {
        [ProtoMember(1)] public List<AtlasBodySnapshotDto> Bodies = new();
        [ProtoMember(2)] public List<AtlasJointDto> Joints = new();
    }

    [ProtoContract]
    public sealed class AtlasPoseBatchPacket
    {
        [ProtoMember(1)] public List<AtlasPoseDto> Poses = new();
    }

    [ProtoContract]
    public sealed class AtlasBodyDeltaPacket
    {
        [ProtoMember(1)] public AtlasBodySnapshotDto Body;
        [ProtoMember(2)] public List<AtlasJointDto> Joints = new();
    }

    [ProtoContract]
    public sealed class AtlasBodyRemovePacket
    {
        [ProtoMember(1)] public string BodyId;
    }

    [ProtoContract]
    public sealed class AtlasClientActionPacket
    {
        [ProtoMember(1)] public string Action;
        [ProtoMember(2)] public string BodyId;
        [ProtoMember(3)] public int Lx;
        [ProtoMember(4)] public int Ly;
        [ProtoMember(5)] public int Lz;
        [ProtoMember(6)] public string BlockCode;
    }

    public static class AtlasPackets
    {
        public const string ChannelName = "atlasphysics";

        public static void Register(INetworkChannel ch)
        {
            ch.RegisterMessageType<AtlasFullSyncPacket>();
            ch.RegisterMessageType<AtlasPoseBatchPacket>();
            ch.RegisterMessageType<AtlasBodyDeltaPacket>();
            ch.RegisterMessageType<AtlasBodyRemovePacket>();
            ch.RegisterMessageType<AtlasClientActionPacket>();
        }
    }
}
