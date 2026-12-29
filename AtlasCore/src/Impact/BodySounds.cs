using System;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Impact;

internal sealed class BodyAudioBudget
{
    // Backstop for simultaneous impacts from many fragments. This only
    // bounds outgoing sounds. No extra probes or deferred physics work.
    long soundPeriod;
    int soundsSent;

    internal static bool Allow(ICoreAPI api)
    {
        const string key="atlasphysics.contact-budget.v1";
        if(!api.ObjectCache.TryGetValue(key,out var value) || value is not BodyAudioBudget budget)
            api.ObjectCache[key]=budget=new BodyAudioBudget();
        long ms=api.World.ElapsedMilliseconds;
        if(ms>=budget.soundPeriod){budget.soundPeriod=ms+33;budget.soundsSent=0;}
        if(budget.soundsSent>=16)return false;
        budget.soundsSent++;
        return true;
    }
}

public sealed partial class KineticImpacts
{
    void BodySound(SubGridBody a,SubGridBody b,Block source,int target,Vec3d at,double work,bool broken)
    {
        if(!(work>0) || !double.IsFinite(work) || target<=0)return;
        try
        {
            long ms=api.World.ElapsedMilliseconds;
            var cue=ImpactSound.Select(source.BlockMaterial,api.World.GetBlock(target).BlockMaterial,broken);
            var first=offsets.GetOrCreateValue(a);
            var second=b==null ? null : offsets.GetOrCreateValue(b);
            double time=ms*.001;
            if(!first.Sounds.Allows(cue.Pair,time) ||
                second!=null && !second.Sounds.Allows(cue.Pair,time))return;
            if(!BodyAudioBudget.Allow(api))return;
            first.Sounds.Record(cue.Pair,time);
            if(second!=null)second.Sounds.Record(cue.Pair,time);
            cue.Play(api,at.X,at.Y,at.Z,work);
        }
        catch(Exception e)
        {
            api.Logger.Warning("[atlasphysics] Impact sound unavailable. {0}",e.Message);
        }
    }
}
