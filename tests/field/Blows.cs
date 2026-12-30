using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

public sealed partial class FieldChecks
{
    // A sled that runs up on its own team must not kill it. Everybody else in its way is still struck.
    void TeamBlows()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int wood=Id("planks-oak-ud"),stone=Id("rock-granite");
        var lanes=new List<(string who,bool hurt,Entity wolf,ISubGridBody sled,float before)>();
        var wolves=new List<Entity>();
        float Health(Entity e)=>e.GetBehavior<EntityBehaviorHealth>().Health;
        for(int lane=0;lane<4;lane++)
        {
            for(int x=-4;x<=12;x++)for(int z=-1;z<=1;z++)ba.SetBlock(stone,P(x,23,lane*8+z));
            var wolf=api.World.ClassRegistry.CreateEntity(api.World.GetEntityType(new AssetLocation("game:wolf-eurasian-adult-male")));
            wolf.Pos.SetPos(P(3,24,lane*8).ToVec3d().Add(.5,.01,.5));
            api.World.SpawnEntity(wolf);
            wolves.Add(wolf);
        }
        ISubGridBody Block(int x,int z)
        {
            var p=P(x,24,z);
            ba.SetBlock(wood,p);
            return physics.Assemble("Sled",new[]{p},new Dictionary<string,string>());
        }
        var rope=new RopeSpec{Kind="fieldtrace",Breaks=1e6};
        void Tie(Entity wolf,ISubGridBody body,bool harness)
        {
            if(harness)wolf.WatchedAttributes.SetBool("atlasHarnessed",true);
            if(physics.AddRope(rope,RopeEnd.ToEntity(wolf.EntityId,new Vec3d(0,.6,0),0),RopeEnd.ToBody(body.Id,new Vec3d(.5,.5,.5),null),8,8)==null)throw new Exception("no rope");
        }
        double time=0;bool under=false;long id=0;
        id=api.Event.RegisterGameTickListener(dt=>Guard(()=>{
            time+=Math.Min(.05,dt);
            if(!under)
            {
                if(time<.5)return;
                under=true;time=0;
                for(int lane=0;lane<4;lane++)
                {
                    var wolf=wolves[lane];
                    wolf.Pos.SetPos(P(3,24,lane*8).ToVec3d().Add(.5,.01,.5));wolf.Pos.Motion.Set(0,0,0);
                    var sled=Block(0,lane*8);
                    if(lane==1)Tie(wolf,sled,true);
                    if(lane==2)Tie(wolf,sled,false);
                    if(lane==3)Tie(wolf,Block(-3,lane*8),true);
                    sled.LinearVelocity=new Vec3d(9,0,0);
                    lanes.Add((new[]{"a stranger","its own team","an animal that is only tied to it","the team of another sled"}[lane],lane!=1,wolf,sled,Health(wolf)));
                }
                return;
            }
            if(time<1)return;
            api.Event.UnregisterGameTickListener(id);
            foreach(var (who,hurt,wolf,sled,before) in lanes)Log($"{who}: {before:F1} -> {Health(wolf):F1} health, alive={wolf.Alive}, sled {sled.Mass:F0} kg at {sled.Position.X-o.X:F1}");
            foreach(var (who,hurt,wolf,_,before) in lanes)Check(Health(wolf)<before-1==hurt,$"a sled that runs into {who} {(hurt?"hurts it":"leaves it whole")}");
            Stall();
        }),33);
    }

    // The server hangs for a moment. The sled moves on by a quarter of a second at most, and must not strike whom it has not reached.
    void Stall()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        var wolf=api.World.ClassRegistry.CreateEntity(api.World.GetEntityType(new AssetLocation("game:wolf-eurasian-adult-male")));
        int z=32,step=0;
        for(int x=-4;x<=16;x++)for(int w=-1;w<=1;w++)ba.SetBlock(Id("rock-granite"),P(x,23,z+w));
        void Put(){wolf.Pos.SetPos(P(8,24,z).ToVec3d().Add(.5,.01,.5));wolf.Pos.Motion.Set(0,0,0);}
        Put();api.World.SpawnEntity(wolf);
        ISubGridBody sled=null;float before=0;long id=0;
        id=api.Event.RegisterGameTickListener(dt=>Guard(()=>{
            if(++step<15)return;
            var health=wolf.GetBehavior<EntityBehaviorHealth>();
            if(step==15)
            {
                Put();before=health.Health;
                ba.SetBlock(Id("planks-oak-ud"),P(0,24,z));
                sled=physics.Assemble("Sled",new[]{P(0,24,z)},new Dictionary<string,string>());
                sled.LinearVelocity=new Vec3d(9,0,0);
                System.Threading.Thread.Sleep(1400);
                return;
            }
            // The long tick is the one before this. A few more, as long as the two are well apart.
            double gap=wolf.Pos.X-sled.Position.X;
            if(gap>4.5 && health.Health>=before && step<60)return;
            api.Event.UnregisterGameTickListener(id);
            Log($"after a hang of 1.4 s: {before:F1} -> {health.Health:F1} health, {gap:F1} blocks apart");
            Check(step<60 && health.Health>=before,"a long server tick strikes nobody the sled has not reached");
            Done();
        }),33);
    }
}
