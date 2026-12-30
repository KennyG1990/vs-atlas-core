using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // From a quay over a bridge that is a body of its own onto a ship. Whoever asks for the way gets the same answer whether or not the processor has other things to do.
    void Ways()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;int rock=Id("rock-granite");
        for(int x=-9;x<=-1;x++)for(int z=-4;z<=4;z++)ba.SetBlock(rock,P(x,24,z));
        ISubGridBody Deck(string name,double x,int z,int along,int across)
        {
            var at=new Vec3d(o.X+x,o.Y+24,o.Z+z);var body=physics.CreateBody(name,at);for(int i=0;i<along;i++)for(int k=0;k<across;k++)body.SetBlock(i,0,k,"game:planks-oak-ud");
            body.IsAnchored=true;body.SetPose(body.Position+(at-body.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));return body;
        }
        Deck("bridge",0,-1,4,3);var ship=Deck("ship",4.05,-2,7,5);
        // Two rocks beside the ship, from which one could step aboard, if there were a way to them.
        foreach(int z in new[]{-4,3})for(int x=6;x<8;x++)for(int k=0;k<2;k++)ba.SetBlock(rock,P(x,24,z+k));
        var who=(EntityAgent)api.World.ClassRegistry.CreateEntity(api.World.GetEntityType(new AssetLocation("game:wolf-eurasian-adult-male")));who.Pos.SetPos(P(-6,25,0).ToVec3d().Add(.5,0,.5));api.World.SpawnEntity(who);
        var goal=ship.LocalToWorld(new Vec3d(4.5,1,2.5));var none=new Vec3d(o.X+30.5,o.Y+25,o.Z+.5);
        api.Event.RegisterCallback(_=>Guard(()=>{
            (int Found,double Mean,double Most) Ask(Vec3d to,int times)
            {
                int found=0;double all=0,most=0;
                for(int i=0;i<times;i++){who.Pos.SetPos(P(-6,25,0).ToVec3d().Add(.5,0,.5));long t=Stopwatch.GetTimestamp();if(physics.FindWay(who,to)!=null)found++;double ms=Stopwatch.GetElapsedTime(t).TotalMilliseconds;all+=ms;most=Math.Max(most,ms);}
                return (found,all/times,most);
            }
            var first=physics.FindWay(who,goal);Log($"the first time: {first?.Count ?? -1} steps");Ask(none,3);
            var calm=Ask(goal,40);var lost=Ask(none,40);
            // Three times as many threads as the processor has room for, for about a second.
            bool on=true;var others=Enumerable.Range(0,Environment.ProcessorCount*3).Select(_=>new Thread(()=>{while(Volatile.Read(ref on))Thread.SpinWait(200);}){IsBackground=true}).ToArray();
            (int Found,double Mean,double Most) busy;try{foreach(var t in others)t.Start();busy=Ask(goal,40);}finally{Volatile.Write(ref on,false);}foreach(var t in others)t.Join(2000);
            Log($"a way over a bridge onto a ship: found {calm.Found} of 40, {calm.Mean:F2} ms, at most {calm.Most:F2}. On a busy processor {busy.Found} of 40, {busy.Mean:F2} ms, at most {busy.Most:F2}. Where there is none: {lost.Found} of 40, {lost.Mean:F2} ms, at most {lost.Most:F2}");
            Check(first!=null && calm.Found==40,"a way over a bridge onto a ship is found, the first time too");
            Check(busy.Found==40,$"it is found on a busy server too ({busy.Found} of 40)");
            Check(lost.Found==0,"no way is found where there is none");
            Done();
        }),1500);
    }
}
