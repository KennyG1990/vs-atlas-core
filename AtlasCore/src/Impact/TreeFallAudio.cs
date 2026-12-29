using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Impact;

// A server-local callback lets an axe fall use the same bank without a
// compile-time dependency on a newer Atlas DLL or the kinetic impact switch.
public sealed class TreeFallAudio : ModSystem
{
    internal const string Key="atlasphysics.treefall.v1";
    readonly int[] order={1,2,3,4,5,6};
    readonly Random random=new();
    int cursor=6,previous;
    ICoreServerAPI api;
    System.Func<Vec3d,int,int> play;

    public override bool ShouldLoad(EnumAppSide side)=>side==EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI server)
    {
        if(AtlasPhysicsModSystem.Rests(server))return;
        api=server;
        api.ObjectCache[Key]=play=Play;
    }

    public override void Dispose()
    {
        if(api!=null && api.ObjectCache.TryGetValue(Key,out var current) && ReferenceEquals(current,play))
            api.ObjectCache.Remove(Key);
        api=null;
    }

    int Next()
    {
        if(cursor==order.Length)
        {
            random.Shuffle(order);
            if(order[0]==previous)
            {
                int i=random.Next(1,order.Length);
                (order[0],order[i])=(order[i],order[0]);
            }
            cursor=0;
        }
        return previous=order[cursor++];
    }

    // Return the variation actually requested, or zero for the caller's fallback.
    int Play(Vec3d at,int blocks)
    {
        if(api==null || at==null || blocks<=0)return 0;
        try
        {
            int variant=Next();
            float gain=(float)System.Math.Clamp(blocks/100.0,.4,1);
            api.World.PlaySoundAt(new AssetLocation("atlasphysics","sounds/treefall/fall"+variant),
                at.X,at.Y,at.Z,null,1f,48,gain);
            return variant;
        }
        catch(Exception e)
        {
            api.Logger.Warning("[atlasphysics] Tree fall sound unavailable. {0}",e.Message);
            return 0;
        }
    }
}
