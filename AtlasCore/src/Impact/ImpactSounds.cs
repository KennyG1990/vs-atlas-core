using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

#if FIELD_STANDALONE
namespace Trebuchet;
#else
namespace AtlasCore.Impact;
#endif

// Shared source. An intact pair has the same timbre from either direction.
// A fracture names the actual failed target, even if its cell is now air.
internal readonly record struct ImpactSound(string Pair,string Clip)
{
    static string Family(EnumBlockMaterial material)=>material switch
    {
        EnumBlockMaterial.Wood => "wood",
        EnumBlockMaterial.Metal => "metal",
        EnumBlockMaterial.Glass or EnumBlockMaterial.Ice => "glass",
        EnumBlockMaterial.Sand => "sand",
        EnumBlockMaterial.Gravel => "gravel",
        EnumBlockMaterial.Snow => "snow",
        EnumBlockMaterial.Soil or EnumBlockMaterial.Leaves or EnumBlockMaterial.Plant
            or EnumBlockMaterial.Cloth => "soil",
        _ => "stone"
    };

    internal static ImpactSound Select(EnumBlockMaterial from,EnumBlockMaterial to,bool broken)
    {
        string a=Family(from), b=Family(to);
        string pair=string.CompareOrdinal(a,b)<=0 ? a+"-"+b : b+"-"+a;
        string clip=broken && b!="metal" && b!="snow" ? a+"-"+b+"-break" : pair;
        return new(pair,clip);
    }

    internal static string Take(ICoreAPI api,string key)
    {
        int n=Variations.Next(api,key);
        return n==1 ? key : key+"-"+n;
    }

    // Gain compression is presentation only. It never spends solver energy.
    internal void Play(ICoreAPI api,double x,double y,double z,double work,float pitch=1)
    {
        if(!(work>0) || !double.IsFinite(work))return;
#if FIELD_STANDALONE
        const string domain="trebuchet";
#else
        const string domain="atlasphysics";
#endif
        float gain=(float)System.Math.Min(1,System.Math.Pow(work/300000,.22));
        api.World.PlaySoundAt(new AssetLocation(domain,"sounds/impact/"+Take(api,Clip)),x,y,z,null,pitch,64,gain);
    }
}

// Both field assemblies use the same API cache and only BCL types. Never
// consume the world RNG or interleave two independent granite sound bags.
internal static class Variations
{
    const string Cache="atlasphysics.sound-order.v1";
    internal static int Next(ICoreAPI api,string key)
    {
        if(!api.ObjectCache.TryGetValue(Cache,out var entry) || entry is not Dictionary<string,int[]> sets)
            api.ObjectCache[Cache]=sets=new(StringComparer.Ordinal);
        if(!sets.TryGetValue(key,out var order))
        {
            sets[key]=order=new[]{0,1,2,3,4,5,6};
            Random.Shared.Shuffle(order.AsSpan(1));
        }
        if(order[0]==6)
        {
            // Pick uniformly from the two eligible entries at each step.
            // A take can advance at most one slot across a boundary, so
            // every rolling group of five is distinct, even across sets.
            for(int i=1;i<6;i++)
                if(Random.Shared.Next(2)!=0)(order[i],order[i+1])=(order[i+1],order[i]);
            order[0]=0;
        }
        return order[++order[0]];
    }
}

// Two distinct pairs in a rolling 90 ms interval. Check both participants
// before recording either so reversing the solver order cannot play twice.
internal struct ImpactWindow
{
    double latestUntil,previousUntil;
    string lastPair;
    internal readonly bool Allows(string pair,double time)=>
        time>=previousUntil && (lastPair!=pair || time>=latestUntil);

    internal void Record(string pair,double time)
    {
        previousUntil=latestUntil;
        latestUntil=time+.09;
        lastPair=pair;
    }
}
