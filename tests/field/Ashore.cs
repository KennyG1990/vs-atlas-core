using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // Off a low deck to all four sides, onto snow and onto whole blocks. Nobody ends up below the top of the land, also when the computer hitches in the middle of the step.
    void Ashore()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int rock=Id("rock-granite"),snow=api.World.Blocks.First(b=>b.Code!=null && b.Id>0 && b.BlockMaterial==EnumBlockMaterial.Snow && b.CollisionBoxes is {Length:1} c && c[0].Y2 is >.8f and <.95f).Id,oak=Id("planks-oak-ud");
        var low=api.World.Blocks.First(b=>b.Code!=null && b.Id>0 && b.BlockMaterial==EnumBlockMaterial.Wood && b.CollisionBoxes is {Length:1} c && c[0].X1<.01 && c[0].Z1<.01 && c[0].X2>.99 && c[0].Z2>.99 && c[0].Y1<.01 && c[0].Y2 is >.1f and <.3f);
        double deck=low.CollisionBoxes[0].Y2;
        Log($"deck {low.Code} is {deck:F3} high, {api.World.GetBlock(snow).Code} {api.World.GetBlock(snow).CollisionBoxes[0].Y2:F3}");
        var rnd=new Random(11);
        var lanes=new List<(ISubGridBody Body,double Land,Vec3d At)>();
        for(int lane=0;lane<2;lane++)
        {
            int cz=lane*30;
            for(int x=-12;x<=14;x++)for(int z=-12;z<=14;z++){ba.SetBlock(rock,P(x,23,cz+z));ba.SetBlock(lane==0?snow:rock,P(x,24,cz+z));}
            double land=o.Y+24+(lane==0?api.World.GetBlock(snow).CollisionBoxes[0].Y2:1);
            var body=physics.CreateBody("low",new Vec3d(o.X,land,o.Z+cz));
            for(int x=0;x<3;x++)for(int z=0;z<3;z++)body.SetBlock(x,0,z,low.Code.ToString());
            body.IsAnchored=true;body.SetPose(body.Position+(new Vec3d(o.X,land,o.Z+cz)-body.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));lanes.Add((body,land,body.Position.Clone()));
        }
        var test=new CollisionTester();
        var people=new List<(EntityAgent Who,int Lane,double Angle,double Speed)>();
        for(int i=0;i<96;i++)
        {
            var e=(EntityAgent)api.World.ClassRegistry.CreateEntity(api.World.GetEntityType(new AssetLocation("game:strawdummy")));
            e.Pos.SetPos(P(0,30,-40).ToVec3d());api.World.SpawnEntity(e);people.Add((e,i%2,0,0));
        }
        foreach(var l in lanes)Log($"the deck of lane {lanes.IndexOf(l)} is {l.Body.LocalToWorld(new Vec3d(1,deck,1)).Y-l.Land:F3} above the land");
        // A player's own game goes on moving them with the deck for a quarter of a second after their last step on it, and counts a frame that hangs as one of the usual length.
        var riders=AtlasGridRegistry.ForSide(EnumAppSide.Server).EntityCarriers;
        var ride=new Dictionary<long,(CarrierState State,long Contact,double Since)>();
        int step=0,round=0,walks=0;long id=0;double worst=0;var fell=new int[4];var where=new List<string>();var out_=new Vec3d();
        id=api.Event.RegisterGameTickListener(_=>Guard(()=>{
            // Rounds 0 and 1 run smoothly, in 2 and 3 the computer hitches for a third of a second now and then. In 1 and 3 the body also settles by a hair all the time, and takes them down with it.
            if(step==0)ride.Clear();
            if(step==0)for(int i=0;i<people.Count;i++)
            {
                var p=people[i];double angle=rnd.Next(4)*Math.PI/2+(rnd.NextDouble()-.5)*.8;
                var at=lanes[p.Lane].Body.LocalToWorld(new Vec3d(1.5+(rnd.NextDouble()-.5),deck,1.5+(rnd.NextDouble()-.5)));
                p.Who.Pos.SetPos(at);p.Who.Pos.Motion.Set(0,0,0);people[i]=(p.Who,p.Lane,angle,.02+.05*rnd.NextDouble());
            }
            if((round&1)==1)for(int l=0;l<2;l++)
            {
                double roll=.003*Math.Sin(step*.7+l);
                lanes[l].Body.SetPose(lanes[l].At.AddCopy(0,.002*Math.Sin(step*1.3),0),new AtlasQuatD(Math.Sin(roll/2),0,0,Math.Cos(roll/2)));
            }
            float f=60/30f;
            foreach(var (who,_,_,_) in people)
            {
                long key=who.EntityId;
                if(riders.TryGetValue(key,out var now) && (!ride.TryGetValue(key,out var had) || had.Contact!=now.LastContactMs))ride[key]=(now,now.LastContactMs,0);
                else if(ride.TryGetValue(key,out had))ride[key]=had=(had.State,had.Contact,had.Since+1/30.0);
                if(!ride.TryGetValue(key,out had) || had.Since<=0)continue;
                if(had.Since>=.25){ride.Remove(key);riders.TryRemove(key,out var _);continue;}
                riders[key]=had.State;
                if((round&1)==1)who.Pos.Y-=.003*rnd.NextDouble();
            }
            foreach(var (who,lane,angle,speed) in people)
            {
                var pos=who.Pos;pos.Motion.X=Math.Cos(angle)*speed;pos.Motion.Z=Math.Sin(angle)*speed;pos.Motion.Y-=GlobalConstants.GravityPerSecond/60*f;
                who.Controls.Forward=true;
                out_.Set(pos.X,pos.Y,pos.Z);test.ApplyTerrainCollision(who,pos,f,ref out_,.6f);
                pos.SetPos(out_);if(who.CollidedVertically)pos.Motion.Y=0;
                double under=lanes[lane].Land-pos.Y;
                if(under>worst){worst=under;if(under>.03 && where.Count<6){var l=lanes[lane].Body.WorldToLocal(pos.XYZ);where.Add($"round {round} lane {lane} step {step} at {l.X:F2} {l.Y:F2} {l.Z:F2}");}}
            }
            if(round>=2 && step%11==5)System.Threading.Thread.Sleep(330);
            if(++step<70)return;
            step=0;walks+=people.Count;foreach(var p in people)if(lanes[p.Lane].Land-p.Who.Pos.Y>.03)fell[round]++;
            if(++round<4)return;
            api.Event.UnregisterGameTickListener(id);
            Log($"{walks} walks off the deck, through the ground: {fell[0]} smooth, {fell[1]} on a body that settles, {fell[2]} with hitches, {fell[3]} with both. Deepest {worst:F3}. {string.Join("; ",where)}");
            Check(people.All(p=>{var l=lanes[p.Lane].Body.WorldToLocal(p.Who.Pos.XYZ);return l.X<-.3||l.X>3.3||l.Z<-.3||l.Z>3.3;}),"everybody has left the deck");
            Check(fell.Sum()==0,"nobody who steps off a low deck goes through the ground");
            // The game moves the box of a dead animal to where its death throes put it, up to a block beside its middle. Beside an edge it falls past it, as it does where no body is near.
            for(int x=6;x<=9;x++)for(int z=-1;z<=3;z++)for(int y=23;y<=24;y++)ba.SetBlock(0,P(x,y,30+z));
            var carcass=people[0].Who;var usual=carcass.CollisionBox;carcass.CollisionBox=new Cuboidf(.4f,0,-.3f,1.6f,.5f,.3f);
            foreach(double from in new[]{0,.31,.77})
            {
                riders.TryRemove(carcass.EntityId,out var _);var at=carcass.Pos;at.SetPos(o.X+5.8,lanes[1].Land+from,lanes[1].At.Z);at.Motion.Set(0,0,0);
                for(int i=0;i<40;i++){at.Motion.Y-=GlobalConstants.GravityPerSecond/60*2;out_.Set(at.X,at.Y,at.Z);test.ApplyTerrainCollision(carcass,at,2,ref out_,.6f);at.SetPos(out_);if(carcass.CollidedVertically)at.Motion.Y=0;}
                Log($"a carcass beside an edge, let go {from} above it, is {lanes[1].Land-at.Y:F2} below it after 1.3 s");
                Check(at.Y<lanes[1].Land-1.5,$"a carcass beside an edge falls, from {from}");
            }
            carcass.CollisionBox=usual;
            Drop();
        }),25);

        // A deck that is level with the quay drops away in one long tick, with people who stand on both, or who have just stepped over. They stay on the quay. Whoever stands on the deck alone goes down with it,
        // also where the quay touches the edge of their feet.
        void Drop()
        {
            var body=lanes[1].Body;double land=lanes[1].Land;
            foreach(var l in lanes)foreach(var p in people)riders.TryRemove(p.Who.EntityId,out var _);
            for(int x=-3;x<=5;x++)for(int z=-3;z<=5;z++)if(x>=0 && x<3 && z>=0 && z<3)for(int y=22;y<=24;y++)ba.SetBlock(0,P(x,y,30+z));
            var level=lanes[1].At.AddCopy(0,-deck,0);var wrong=new List<string>();int asked=0;
            foreach(var (what,x,above,by,stays) in new[]{("stands on both",0.0,0.0,.3,true),("has just stepped over",-.2,0.0,.3,true),("has just stepped over, a long way down",-.2,0.0,1.5,true),("stands on the deck alone",1.5,0.0,.3,false),("stands on a deck above the quay, its edge at their feet",.2,.2,.3,false)})
            {
                asked++;body.SetPose(level.AddCopy(0,above,0),new AtlasQuatD(0,0,0,1));
                var who=people[0].Who;who.Pos.SetPos(body.LocalToWorld(new Vec3d(x,deck,1.5)));who.Pos.Motion.Set(0,0,0);double was=who.Pos.Y;var local=body.WorldToLocal(who.Pos.XYZ);
                typeof(ISubGridBody).Assembly.GetType("AtlasCore.Physics.SubGridBody").GetProperty("PrevPosition").SetValue(body,body.Position.Clone());
                riders[who.EntityId]=new CarrierState{BodyId=body.Id,LastLocalPos=local,LastContactMs=api.World.ElapsedMilliseconds};
                body.SetPose(level.AddCopy(0,above-by,0),new AtlasQuatD(0,0,0,1));
                typeof(ISubGridBody).Assembly.GetType("AtlasCore.Runtime.CollisionPatches").GetMethod("ApplyEntityCarry",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static).Invoke(null,new object[]{AtlasGridRegistry.ForSide(EnumAppSide.Server),api.World});
                double now=who.Pos.Y,want=stays?land:was-by;Log($"{what}: {was-land:F2} above the quay, the deck goes down by {by}, then {now-land:F2}");
                if(Math.Abs(now-want)>.01)wrong.Add(what);riders.TryRemove(who.EntityId,out var _);
            }
            Check(wrong.Count==0,$"a deck that drops away takes nobody into the land, and leaves nobody behind who stands on it ({wrong.Count} of {asked} wrong)");
            Done();
        }
    }
}
