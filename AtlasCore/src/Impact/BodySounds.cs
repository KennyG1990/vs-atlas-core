using System;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    // Backstop for simultaneous impacts from many fragments. This only
    // bounds outgoing sounds. No extra probes or deferred physics work.
    long soundPeriod;
    int soundsSent;

    void BodySound(SubGridBody a,SubGridBody b,Block source,int target,Vec3d at,double work,bool broken)
    {
        if(!(work>0) || !double.IsFinite(work) || target<=0)return;
        try
        {
            long ms=api.World.ElapsedMilliseconds;
            if(ms>=soundPeriod){soundPeriod=ms+33;soundsSent=0;}
            if(soundsSent>=16)return;
            var cue=ImpactSound.Select(source.BlockMaterial,api.World.GetBlock(target).BlockMaterial,broken);
            var first=offsets.GetOrCreateValue(a);
            var second=b==null ? null : offsets.GetOrCreateValue(b);
            double time=ms*.001;
            if(!first.Sounds.Allows(cue.Pair,time) ||
                second!=null && !second.Sounds.Allows(cue.Pair,time))return;
            first.Sounds.Record(cue.Pair,time);
            if(second!=null)second.Sounds.Record(cue.Pair,time);
            soundsSent++;
            cue.Play(api,at.X,at.Y,at.Z,work);
        }
        catch(Exception e)
        {
            api.Logger.Warning("[atlasphysics] Impact sound unavailable. {0}",e.Message);
        }
    }
}
