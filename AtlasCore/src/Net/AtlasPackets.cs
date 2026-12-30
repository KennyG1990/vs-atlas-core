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
        [ProtoMember(20)] public double[] BagCelsius;
        [ProtoMember(21)] public double[] BasinWater;
        [ProtoMember(22)] public Dictionary<string, float> Signals;
        /// <summary>Where its blocks stand while it moves, counted from 1.</summary>
        [ProtoMember(23)] public int Berth;
        /// <summary>The blocks that hold nothing, which is nearly all of a ship: each kind is named once, and the places follow one another in a few bytes each. Blocks that hold something are in Voxels.</summary>
        [ProtoMember(24)] public string[] Codes;
        [ProtoMember(25)] public byte[] Plain;
        /// <summary>The place given is that of the corner of block 0,0,0. Older saves give the middle of the weight, which moves whenever something about the ship is counted differently.</summary>
        [ProtoMember(26)] public bool Corner;
        /// <summary>Breathable cabin air fraction [0..1] for each hull basin.</summary>
        [ProtoMember(27)] public double[] BasinAir;
        /// <summary>True when the body was supported by water or terrain when saved, so reload holds it safely until chunks load.</summary>
        [ProtoMember(28)] public bool Supported;
        /// <summary>Packed dynamic orifice leaks across hull basins: repeating 5-tuples [basinIndex, localX, localY, localZ, areaSqM].</summary>
        [ProtoMember(29)] public double[] BasinLeaks;
        /// <summary>Only ever in the save, never in a packet.</summary>
        [ProtoMember(30)] public List<AtlasTagDto> ServerTags;

        /// <summary>Puts plain blocks away. A place is told by its distance from the one before.</summary>
        public void Pack(IEnumerable<(int X, int Y, int Z, string Code)> blocks)
        {
            var known = new Dictionary<string, int>(); var into = new List<byte>(); int x = 0, y = 0, z = 0, kind = 0;
            void Put(int v) { uint u = (uint)(v << 1 ^ v >> 31); while (u > 127) { into.Add((byte)(u | 128)); u >>= 7; } into.Add((byte)u); }
            foreach (var b in blocks)
            {
                if (!known.TryGetValue(b.Code, out int k)) known[b.Code] = k = known.Count;
                Put(b.X - x); Put(b.Y - y); Put(b.Z - z); Put(k - kind); (x, y, z, kind) = (b.X, b.Y, b.Z, k);
            }
            if (into.Count == 0) return;
            Codes = new string[known.Count]; foreach (var (code, k) in known) Codes[k] = code; Plain = into.ToArray();
        }

        /// <summary>All its blocks, the plain ones and those that hold something.</summary>
        public IEnumerable<(int X, int Y, int Z, string Code, byte[] Nbt)> Blocks()
        {
            foreach (var v in Voxels) yield return (v.X, v.Y, v.Z, v.BlockCode, v.BlockEntityNbt);
            if (Plain == null || Codes == null) yield break;
            int at = 0, x = 0, y = 0, z = 0, kind = 0;
            int Get() { uint u = 0; for (int shift = 0; at < Plain.Length; shift += 7) { byte b = Plain[at++]; u |= (uint)(b & 127) << shift; if (b < 128) break; } return (int)(u >> 1) ^ -(int)(u & 1); }
            while (at < Plain.Length) { x += Get(); y += Get(); z += Get(); kind += Get(); if (kind >= 0 && kind < Codes.Length) yield return (x, y, z, Codes[kind], null); }
        }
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
        [ProtoMember(1)] public byte[] Id;
        [ProtoMember(2)] public double Px;
        [ProtoMember(3)] public double Py;
        [ProtoMember(4)] public double Pz;
        [ProtoMember(5)] public float Rx;
        [ProtoMember(6)] public float Ry;
        [ProtoMember(7)] public float Rz;
        [ProtoMember(8)] public float Rw;
        [ProtoMember(9)] public float Vx;
        [ProtoMember(10)] public float Vy;
        [ProtoMember(11)] public float Vz;
        [ProtoMember(12)] public float Ax;
        [ProtoMember(13)] public float Ay;
        [ProtoMember(14)] public float Az;
        [ProtoMember(15)] public bool Anchored;
        [ProtoMember(16)] public bool Sleeping;
        /// <summary>Numbers that changed since the last packet: shaft speeds, rudder angles, heat.</summary>
        [ProtoMember(18)] public Dictionary<string, float> Signals;
        [ProtoMember(19)] public List<AtlasRiderDto> Riders;
        /// <summary>Present only when hull basin flood water changed by >= 0.05 m^3 so client WaterLid &amp; swimming stay live.</summary>
        [ProtoMember(20)] public float[] BasinWater;
        /// <summary>Present only when hull basin breathable air changed by >= 0.05 or crossed 0.01 so client breathing stays in sync.</summary>
        [ProtoMember(21)] public float[] BasinAir;
    }

    /// <summary>Someone aboard, and where they are on the deck.</summary>
    [ProtoContract]
    public sealed class AtlasRiderDto
    {
        [ProtoMember(1)] public long EntityId;
        [ProtoMember(2)] public float X;
        [ProtoMember(3)] public float Y;
        [ProtoMember(4)] public float Z;
    }

    /// <summary>A player's own game says where on the deck they stand: it alone knows exactly. Without a body: they have left it.</summary>
    [ProtoContract]
    public sealed class AtlasAboardPacket
    {
        [ProtoMember(1)] public string BodyId;
        [ProtoMember(2)] public float X;
        [ProtoMember(3)] public float Y;
        [ProtoMember(4)] public float Z;
    }

    [ProtoContract]
    public sealed class AtlasRopeEndDto
    {
        [ProtoMember(1)] public int Tie;
        [ProtoMember(2)] public string BodyId;
        [ProtoMember(3)] public long EntityId;
        [ProtoMember(4)] public double X;
        [ProtoMember(5)] public double Y;
        [ProtoMember(6)] public double Z;
        [ProtoMember(7)] public int[] Cell;
        [ProtoMember(8)] public float Facing;
        [ProtoMember(9)] public string ClothId;
        [ProtoMember(10)] public int Corner;
        [ProtoMember(11)] public string HookRopeId;
        [ProtoMember(12)] public bool HookEndB;
        [ProtoMember(13)] public double PullOutNewtons;
        [ProtoMember(14)] public double KnotFactor;
        [ProtoMember(15)] public int Turns;
    }

    [ProtoContract]
    public sealed class AtlasRopeGuideDto
    {
        [ProtoMember(1)] public AtlasRopeEndDto At;
        [ProtoMember(2)] public double Friction;
        [ProtoMember(3)] public int Turns;
    }

    [ProtoContract]
    public sealed class AtlasRopeDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public string Kind;
        [ProtoMember(3)] public string Texture;
        [ProtoMember(4)] public double Thickness;
        [ProtoMember(5)] public double KgPerBlock;
        [ProtoMember(6)] public double Breaks;
        [ProtoMember(7)] public double Stretch;
        [ProtoMember(8)] public int Grip;
        [ProtoMember(9)] public bool Straight;
        [ProtoMember(10)] public double Length;
        [ProtoMember(11)] public double Full;
        [ProtoMember(12)] public AtlasRopeEndDto A;
        [ProtoMember(13)] public AtlasRopeEndDto B;
        [ProtoMember(14)] public AtlasRopeShapeDto Shape;
        [ProtoMember(15)] public string Note;
        [ProtoMember(16)] public bool Chain;
        [ProtoMember(17)] public List<AtlasRopeGuideDto> Guides;
    }

    /// <summary>Where a rope runs right now, as steps from its first point, in 1/200 of a block.</summary>
    [ProtoContract]
    public sealed class AtlasRopeShapeDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Y;
        [ProtoMember(4)] public double Z;
        [ProtoMember(5, IsPacked = true, DataFormat = DataFormat.ZigZag)] public int[] Steps;
        [ProtoMember(6)] public float Tension;
        [ProtoMember(7)] public List<AtlasClimberDto> Climbers;
        /// <summary>How much of it is out, while a drum turns.</summary>
        [ProtoMember(8)] public float Length;
    }

    /// <summary>Somebody on a rope: how far down it, and on which side of it they hang.</summary>
    [ProtoContract]
    public sealed class AtlasClimberDto
    {
        [ProtoMember(1)] public long EntityId;
        [ProtoMember(2)] public float Along;
        [ProtoMember(3)] public float X;
        [ProtoMember(4)] public float Z;
    }

    [ProtoContract]
    public sealed class AtlasRopesPacket
    {
        /// <summary>New ropes, or old ones that are tied differently now.</summary>
        [ProtoMember(1)] public List<AtlasRopeDto> Ropes;
        [ProtoMember(2)] public List<string> Gone;
        [ProtoMember(3)] public List<AtlasRopeShapeDto> Shapes;
        [ProtoMember(4)] public double Time;
    }

    /// <summary>A player's own game says where on a rope they are and which way they swing. Without a rope: they have let go.</summary>
    [ProtoContract]
    public sealed class AtlasGripPacket
    {
        [ProtoMember(1)] public string RopeId;
        [ProtoMember(2)] public float Along;
        [ProtoMember(3)] public float X;
        [ProtoMember(4)] public float Z;
        [ProtoMember(5)] public float SwayX;
        [ProtoMember(6)] public float SwayZ;
    }

    [ProtoContract]
    public sealed class AtlasClothDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public string Kind;
        [ProtoMember(3)] public string Texture;
        [ProtoMember(4)] public double KgPerArea;
        [ProtoMember(5)] public double Breaks;
        [ProtoMember(6)] public double Stretch;
        [ProtoMember(7)] public double Leaks;
        [ProtoMember(8)] public double Slack;
        /// <summary>Its corners as it was cut, counted from the first one.</summary>
        [ProtoMember(9)] public double[] Cut;
        [ProtoMember(10)] public List<AtlasRopeEndDto> Ends;
        /// <summary>Which cells of the coarse net are torn.</summary>
        [ProtoMember(11)] public int[] Holes;
        [ProtoMember(12)] public string Note;
    }

    /// <summary>Cloth that is new or hangs differently now, and cloth that is gone. How it moves nobody is told: every game works that out for itself.</summary>
    [ProtoContract]
    public sealed class AtlasClothsPacket
    {
        [ProtoMember(1)] public List<AtlasClothDto> Cloths;
        [ProtoMember(2)] public List<string> Gone;
    }

    [ProtoContract]
    public sealed class AtlasSpanShapeDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public int State;
        [ProtoMember(3)] public float Tension;
        [ProtoMember(4)] public float Strain;
        [ProtoMember(5)] public double Lx;
        [ProtoMember(6)] public double Ly;
        [ProtoMember(7)] public double Lz;
        [ProtoMember(8, IsPacked = true, DataFormat = DataFormat.ZigZag)] public int[] StepsL;
        [ProtoMember(9)] public double Rx;
        [ProtoMember(10)] public double Ry;
        [ProtoMember(11)] public double Rz;
        [ProtoMember(12, IsPacked = true, DataFormat = DataFormat.ZigZag)] public int[] StepsR;
        [ProtoMember(13)] public byte[] Planks;
        [ProtoMember(14)] public byte[] IntactL;
        [ProtoMember(15)] public byte[] IntactR;
        /// <summary>For each of the four tower tops: how much of its strength is used, and the pull it feels.</summary>
        [ProtoMember(16, IsPacked = true)] public float[] TowerUse;
        [ProtoMember(17, IsPacked = true)] public float[] TowerPull;
        /// <summary>Where the four tower tops are, if one of them is on a ship.</summary>
        [ProtoMember(18)] public double[] TowerTops;
    }

    [ProtoContract]
    public sealed class AtlasSpanDto
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public string Kind;
        [ProtoMember(3)] public int Style;
        [ProtoMember(4)] public double Width;
        [ProtoMember(5)] public double SlatKgPerBlock;
        [ProtoMember(6)] public double MaxSlopeCos;
        [ProtoMember(7)] public bool HasHandrails;
        [ProtoMember(8)] public double HandrailHeight;
        [ProtoMember(9)] public double Length;
        [ProtoMember(10)] public string CableKind;
        [ProtoMember(11)] public string CableTexture;
        [ProtoMember(12)] public double CableThickness;
        [ProtoMember(13)] public double CableKgPerBlock;
        [ProtoMember(14)] public double CableBreaks;
        [ProtoMember(15)] public double CableStretch;
        [ProtoMember(16)] public bool CableChain;
        [ProtoMember(17)] public List<AtlasRopeEndDto> Ends;
        [ProtoMember(18)] public double[] Towers;
        [ProtoMember(19)] public string LeftRopeId;
        [ProtoMember(20)] public string RightRopeId;
        [ProtoMember(21)] public AtlasSpanShapeDto Shape;
        [ProtoMember(22)] public string Note;
        /// <summary>How deep the two main cables hang. Bridges saved before the towers counted do not say, and get what their towers allow.</summary>
        [ProtoMember(23)] public double[] MainSags;
        /// <summary>Tower tops that no longer hold, a bit for each.</summary>
        [ProtoMember(24)] public int TopsGone;
        /// <summary>Its towers have to bear what hangs on them. Bridges saved before that do not say so.</summary>
        [ProtoMember(25)] public bool TowersBear;
        /// <summary>How high each tower was over its end of the deck when the bridge was built, and the block each cable lies on.</summary>
        [ProtoMember(26)] public double[] TopsOver;
        [ProtoMember(27)] public List<AtlasRopeEndDto> TopEnds;
    }

    [ProtoContract]
    public sealed class AtlasSpansPacket
    {
        [ProtoMember(1)] public List<AtlasSpanDto> Spans;
        [ProtoMember(2)] public List<string> Gone;
        [ProtoMember(3)] public List<AtlasSpanShapeDto> Shapes;
        [ProtoMember(4)] public double Time;
    }

    /// <summary>Client tells server where on a walkable span the player stands so the server injects their real weight.</summary>
    [ProtoContract]
    public sealed class AtlasSpanRidePacket
    {
        [ProtoMember(1)] public string SpanId;
        [ProtoMember(2)] public float U;
        [ProtoMember(3)] public float V;
        /// <summary>The animal under this player, when that is what stands there. Nothing: they stand there themselves.</summary>
        [ProtoMember(4)] public long Rides;
    }

    [ProtoContract]
    public sealed class AtlasFullSyncPacket
    {
        [ProtoMember(1)] public List<AtlasBodySnapshotDto> Bodies = new();
        [ProtoMember(2)] public List<AtlasJointDto> Joints = new();
        [ProtoMember(3)] public List<AtlasRopeDto> Ropes = new();
        [ProtoMember(4)] public List<AtlasClothDto> Cloths = new();
        [ProtoMember(5)] public List<AtlasSpanDto> Spans = new();
    }

    [ProtoContract]
    public sealed class AtlasPoseBatchPacket
    {
        [ProtoMember(1)] public List<AtlasPoseDto> Poses = new();
        /// <summary>The physics time these poses belong to, in seconds.</summary>
        [ProtoMember(2)] public double Time;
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

    /// <summary>Blocks that came, went or turned into others on a body that is known already. A cell without a code is empty now.</summary>
    [ProtoContract]
    public sealed class AtlasCellsPacket
    {
        [ProtoMember(1)] public string BodyId;
        [ProtoMember(2)] public int Berth;
        [ProtoMember(3)] public List<AtlasVoxelDto> Cells = new();
        [ProtoMember(4)] public List<AtlasTagDto> Tags = new();
    }

    /// <summary>Server broadcasts synchronized physics clock and sea-wave state so every client draws the exact same swell without per-tick traffic.</summary>
    [ProtoContract]
    public sealed class AtlasSeaPacket
    {
        [ProtoMember(1)] public double Time;
        [ProtoMember(2)] public float WindX;
        [ProtoMember(3)] public float WindZ;
        [ProtoMember(4)] public float Scale;
        [ProtoMember(5)] public bool OverrideActive;
    }

    /// <summary>To one player: the ships near them whose crew they are, and those they came with, by their ids. The game asks on their side as well before it opens anything.</summary>
    [ProtoContract]
    public sealed class AtlasRightsPacket
    {
        [ProtoMember(1)] public string[] Crew;
        [ProtoMember(2)] public string[] Came;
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
            ch.RegisterMessageType<AtlasCellsPacket>();
            ch.RegisterMessageType<AtlasAboardPacket>();
            ch.RegisterMessageType<AtlasRopesPacket>();
            ch.RegisterMessageType<AtlasGripPacket>();
            ch.RegisterMessageType<AtlasClothsPacket>();
            ch.RegisterMessageType<AtlasSpansPacket>();
            ch.RegisterMessageType<AtlasSpanRidePacket>();
            ch.RegisterMessageType<AtlasSeaPacket>();
            ch.RegisterMessageType<AtlasRightsPacket>();
        }
    }
}
