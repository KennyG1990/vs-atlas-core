using System;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Impact;

// Transient association with the actual assembled tree. No save tags, world
// searches or timers guessing when a tree should have reached the ground.
internal sealed class TreeLanding
{
    static readonly ConditionalWeakTable<SubGridBody,TreeLanding> trees=new();
    readonly ICoreServerAPI api;
    long until;
    bool landed;
    TreeLanding(ICoreServerAPI server) => api=server;
    internal static bool Arm(ICoreServerAPI api,ISubGridBody grid)
    {
        if(grid is not SubGridBody body)return false;
        trees.GetValue(body,_=>new TreeLanding(api));
        return true;
    }

    internal static bool Pending(SubGridBody body) =>
        trees.TryGetValue(body,out var tree) && !tree.landed;

    // Kinetic terrain contact can already have spent the impulse or broken
    // the surface by the time the resting contact solver runs.
    internal static bool Strike(SubGridBody body,int id,Vec3d point,double work,bool broken=false)
    {
        if(id<=0 || !(work>0) || !trees.TryGetValue(body,out var tree))return false;
        var api=tree.api;
        try
        {
            long now=api.World.ElapsedMilliseconds;
            if(tree.landed)return now<tree.until;
            // A severed trunk can briefly land on its cut end and only
            // then tip over. Keep that impact separate from the crown.
            bool foot=body.Turn.Out(0,1,0).Y>.85 &&
                body.WorldToLocal(point).Y<body.LocalCenterOfMass.Y;
            if(foot && tree.until!=0)return now<tree.until;
            var target=api.World.GetBlock(id);
            if(target==null || target.Id==0 || target.BlockMaterial==EnumBlockMaterial.Leaves)return false;
            tree.landed=!foot;
            tree.until=now+350;
            if(BodyAudioBudget.Allow(api))
                ImpactSound.Select(EnumBlockMaterial.Wood,target.BlockMaterial,broken)
                    .Play(api,point.X,point.Y,point.Z,work);
            return true;
        }
        catch(Exception e)
        {
            api.Logger.Warning("[atlasphysics] Tree landing unavailable. {0}",e.Message);
            return false;
        }
    }
}
