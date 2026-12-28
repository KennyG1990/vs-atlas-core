using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace AtlasCore.Snow;

// A trace of a committed movement, never an instruction to change terrain.
[ProtoContract]
internal struct SnowTravel
{
    [ProtoMember(1)] public int X;
    [ProtoMember(2)] public int Y;
    [ProtoMember(3)] public int Z;
    [ProtoMember(4, DataFormat=DataFormat.ZigZag)] public int Dx;
    [ProtoMember(5, DataFormat=DataFormat.ZigZag)] public int Dy;
    [ProtoMember(6, DataFormat=DataFormat.ZigZag)] public int Dz;
    [ProtoMember(7)] public int Depth;
    [ProtoMember(8)] public int Amount;
    [ProtoMember(9)] public int Bed;
    [ProtoMember(10)] public float Seconds;
    [ProtoMember(11)] public float EntrySpeed;

    public double Top => Y + Depth / 8d;
    public double Landing => Y + Dy + (Bed + Amount) / 8d;
    public double Fall => Top - Landing;
    public double Length => System.Math.Sqrt(1 + Fall * Fall);
    public double ExitSpeed => 2 * Length / Seconds - EntrySpeed;

    // Interpolate distance using the same mean velocity as the server's travel time.
    public double Progress(double t) => t * (t + (1 - t) * EntrySpeed * Seconds / Length);

    public bool Near(double x, double y, double z)
    {
        double dx=X+.5-x, dy=Y-y, dz=Z+.5-z;
        return dx*dx + dy*dy + dz*dz <= SnowBatch.Range * SnowBatch.Range;
    }

    public bool Valid =>
        Dx is >=-1 and <=1 && Dz is >=-1 and <=1 && Dx*Dx + Dz*Dz==1 && Dy is >=-24 and <=1 &&
        Amount is >=1 and <=8 && Depth>=Amount && Depth<=8 && Bed>=0 && Bed<=8-Amount &&
        Seconds is >0 and <=60 && EntrySpeed is >=0 and <=1000 && ExitSpeed>=0;
}

[ProtoContract]
internal sealed class SnowBatch
{
    public const string Channel = "atlasphysics-snow-v1";
    public const int Limit = 64;
    public const int Range = 80;
    [ProtoMember(1)] public List<SnowTravel> Steps = new();

    public static void Send(IServerNetworkChannel channel, IWorldAccessor world, List<SnowTravel> steps)
    {
        if (steps.Count==0) return;
        foreach (var player in world.AllOnlinePlayers)
        {
            if (player is not IServerPlayer peer || peer.Entity?.Pos is not {Dimension:0} pos ||
                peer.ConnectionState!=EnumClientState.Playing) continue;
            SnowBatch packet=null;
            foreach (var step in steps)
                if (step.Near(pos.X,pos.Y,pos.Z)) (packet??=new()).Steps.Add(step);
            if (packet!=null) channel.SendPacket(packet,peer);
        }
    }
}
