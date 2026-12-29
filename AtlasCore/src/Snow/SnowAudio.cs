using System;
using System.Collections.Generic;
using AtlasCore.Impact;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Snow;

// Aggregate only committed transfers. One nearby moving front has a single
// voice, even when dozens of cells change in the same physics step.
internal sealed class SnowAudio
{
    internal struct Front
    {
        public double X,Y,Z,Work;
        public int Transfers;
        public long Last,Next;
    }

    readonly Front[] fronts=new Front[8];
    internal int Track(long now,SnowTravel step)
    {
        double x=step.X+.5+step.Dx*.5, y=(step.Top+step.Landing)*.5, z=step.Z+.5+step.Dz*.5;
        double nearest=24*24;
        int found=-1,empty=-1;
        for(int i=0;i<fronts.Length;i++)
        {
            ref var f=ref fronts[i];
            if((f.Transfers==0 && f.Next==0) || (now-f.Last>1500 && now>=f.Next))
            {
                empty=i;
                continue;
            }
            double dx=f.X-x,dy=f.Y-y,dz=f.Z-z,d=dx*dx+dy*dy+dz*dz;
            if(d<nearest){found=i;nearest=d;}
        }
        if(found<0)
        {
            if(empty<0)return -1;
            found=empty;
            fronts[found]=new Front { X=x,Y=y,Z=z };
        }
        ref var v=ref fronts[found];
        if(now>v.Last)
        {
            // Let the rumble die down as the front thins. A single late
            // transfer cannot revive the full volume of a past surge.
            v.Work*=M.Exp((v.Last-now)/350.0);
            if(now-v.Last>750)v.Transfers=0;
        }
        v.Last=now;
        v.X+=(x-v.X)*.15; v.Y+=(y-v.Y)*.15; v.Z+=(z-v.Z)*.15;
        v.Transfers++;
        // Volume times squared speed is proportional to kinetic energy
        // for a common snow density. No change to the flow budget or state.
        v.Work+=step.Amount*.125*step.ExitSpeed*step.ExitSpeed;
        return found;
    }

    internal bool Take(int i,long now,out Front voice)
    {
        ref var v=ref fronts[i];
        voice=v;
        if(now!=v.Last || now<v.Next || v.Transfers<2 || !(v.Work>0))return false;
        v.Next=now+3800;
        v.Transfers=0;
        v.Work=0;
        return true;
    }

    internal void Play(ICoreServerAPI api,List<SnowTravel> steps)
    {
        if(steps.Count==0)return;
        try
        {
            long now=api.World.ElapsedMilliseconds;
            foreach(var step in steps)Track(now,step);
            for(int i=0;i<fronts.Length;i++)
            {
                if(!Take(i,now,out var slide))continue;
                int variant=Variations.Next(api,"avalanche");
                float gain=(float)M.Min(1,M.Pow(slide.Work/180,.32));
                api.World.PlaySoundAt(new AssetLocation("atlasphysics","sounds/avalanche/slide"+variant),
                    slide.X,slide.Y,slide.Z,null,1f,SnowBatch.Range,gain);
            }
        }
        catch(Exception e){api.Logger.Warning("[atlasphysics] Snow sound unavailable. {0}",e.Message);}
    }
}
