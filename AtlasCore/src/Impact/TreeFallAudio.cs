using System;
using AtlasCore.Api;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Impact;

// A server-local callback lets an axe fall use the same bank without a
// compile-time dependency on a newer Atlas DLL or the kinetic impact switch.
public sealed class TreeFallAudio : ModSystem
{
    internal const string Key="atlasphysics.treefall.v1";
    ICoreServerAPI api;
    System.Func<Vec3d,int,int> play;

    const string CutKey="atlasphysics.treecut.v1",BreakKey="atlasphysics.bodybreak.v1";
    System.Func<ISubGridBody,Vec3d,Item,IPlayer,bool> cut;
    System.Func<int,int,Vec3d,double,bool> fracture;
    Harmony hooks;
    public override void StartClientSide(ICoreClientAPI client)
    {
        if(AtlasPhysicsModSystem.Rests(client))return;
        hooks=new Harmony("atlasphysics.axe-sounds");
        AxeAudio.Install(hooks);
    }

    public override void StartServerSide(ICoreServerAPI server)
    {
        if(AtlasPhysicsModSystem.Rests(server))return;
        api=server;
        api.ObjectCache[Key]=play=Play;
        api.ObjectCache[CutKey]=cut=Cut;
        api.ObjectCache[BreakKey]=fracture=Break;
    }

    bool Cut(ISubGridBody body,Vec3d at,Item tool,IPlayer actor)
    {
        // The chopping client already hears the game's local swing.
        if(AxeAudio.Clip(api,tool) is { } sound)
            api.World.PlaySoundAt(sound,at.X,at.Y,at.Z,actor,1f,32,.85f);
        return TreeLanding.Arm(api,body);
    }

    bool Break(int source,int target,Vec3d at,double work)
    {
        if(source<=0 || target<=0 || !(work>0))return false;
        if(BodyAudioBudget.Allow(api))
            ImpactSound.Select(api.World.GetBlock(source).BlockMaterial,api.World.GetBlock(target).BlockMaterial,true)
                .Play(api,at.X,at.Y,at.Z,work);
        return true;
    }

    public override void Dispose()
    {
        if(api!=null && api.ObjectCache.TryGetValue(Key,out var current) && ReferenceEquals(current,play))
            api.ObjectCache.Remove(Key);
        if(api!=null && api.ObjectCache.TryGetValue(CutKey,out current) && ReferenceEquals(current,cut))
            api.ObjectCache.Remove(CutKey);
        if(api!=null && api.ObjectCache.TryGetValue(BreakKey,out current) && ReferenceEquals(current,fracture))
            api.ObjectCache.Remove(BreakKey);
        hooks?.UnpatchAll(hooks.Id);
        api=null;
    }

    // Return the variation actually requested, or zero for the caller's fallback.
    int Play(Vec3d at,int blocks)
    {
        if(api==null || at==null || blocks<=0)return 0;
        try
        {
            int variant=Variations.Next(api,"treefall");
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
