using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // What bodies do that lie on each other, on the deck of a bridge and on low edges, and what each passes on to the ground.
    void Loads()
    {
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int rock=Id("rock-granite");double floor=o.Y+20;
        // A small sled of 300 kg, and a stone of 2600.
        void Weighs(string code,double kg)=>api.World.GetBlock(Id(code)).Attributes=new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(FormattableString.Invariant($"{{\"atlasMass\":{kg}}}")));
        Weighs("planks-birch-ud",38);Weighs("rock-basalt",650);
        void Slab(int x0,int x1,int z0,int z1,int y=19){for(int x=x0;x<=x1;x++)for(int z=z0;z<=z1;z++)ba.SetBlock(rock,P(x,y,z));}
        ISubGridBody Put(string name,string code,int lx,int ly,int lz,double x,double y,double z)
        {
            var b=sim.CreateBody("loads "+name,new Vec3d(o.X+x,y,o.Z+z));for(int i=0;i<lx;i++)for(int j=0;j<ly;j++)for(int k=0;k<lz;k++)b.SetBlock(i,j,k,"game:"+code);
            b.SetPose(b.Position+(new Vec3d(o.X+x,y,o.Z+z)-b.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));return b;
        }
        ISubGridBody Sled(string name,double x,double z,double y=-1)=>Put(name,"planks-birch-ud",4,1,2,x,y<0?floor+.01:y,z);
        ISubGridBody Stone(string name,double x,double z)=>Put(name,"rock-basalt",2,1,2,x,floor+1.02,z);
        double Foot(ISubGridBody b)=>b.LocalToWorld(new Vec3d()).Y-floor;
        // Pushed with once its weight at the most. The end of a bridge that sags is a ramp of twenty degrees and more: up there it takes twice that.
        void Drive(ISubGridBody b,double fast,double most=.33){b.Wake();var v=b.LinearVelocity;b.LinearVelocity=new Vec3d(v.X+Math.Clamp(fast-v.X,0,most),v.Y,v.Z);}

        // A stone that is far heavier than the sled below it: standing, the sled driven off under it, the sled taken away.
        Slab(-20,20,-36,-22);
        ISubGridBody under=Sled("under",-14,-35),top=Stone("top",-13,-35),goes=Sled("goes",-14,-31),rides=Stone("rides",-13,-31),gone=Sled("gone",-14,-27),stays=Stone("stays",-13,-27);
        // Two sleepers whose ground changes.
        ISubGridBody dug=Sled("dug",10,-35),still=Sled("still",10,-27);
        // Bridges of sixteen blocks: one sled stands on the first, one falls on the second, one is drawn over the third from bank to bank.
        ISpan Bridge(int z)
        {
            Slab(-9,-1,z-1,z+4);Slab(16,26,z-1,z+4);
            RopeEnd At(double x,int bx,double side)=>RopeEnd.ToWorld(new Vec3d(o.X+x,floor,o.Z+z+side),P(bx,19,z+(int)side));
            var spec=new SpanSpec{Kind="field",Width=2.4,SlatKgPerBlock=18,Cable=new RopeSpec{Kind="rope",KgPerBlock=2.4,Breaks=98100,Stretch=.02}};
            return sim.AddSpan(spec,At(-.2,-1,-.2),At(-.2,-1,2.2),At(16.2,16,-.2),At(16.2,16,2.2),16.4*1.02,Enumerable.Repeat(true,16).ToArray()) ?? throw new Exception("no bridge");
        }
        ISpan first=Bridge(-16),second=Bridge(-8),third=Bridge(0);double empty=0;
        ISubGridBody stands=null,falls=null,over=Sled("over",-7,0);
        double Above(ISpan s,ISubGridBody b){double least=9;for(int i=0;i<=4;i+=4)for(int k=0;k<=2;k+=2){var p=b.LocalToWorld(new Vec3d(i,0,k));double u=Math.Clamp((p.X-o.X+.2)/16.4,0,1);if(s.SampleSurface(u,k==0?-.8:.8,out var at,out _,out _))least=Math.Min(least,p.Y-at.Y);}return least;}
        // Something low in the way of a sled that is drawn along, on ground one block thick.
        Block Low(double from,double to)=>api.World.Blocks.First(b=>b.Code!=null && b.Id>0 && b.EntityClass==null && b.BlockMaterial is EnumBlockMaterial.Stone or EnumBlockMaterial.Wood or EnumBlockMaterial.Ceramic or EnumBlockMaterial.Snow && b.CollisionBoxes is {Length:1} c && c[0].X1<.01 && c[0].Z1<.01 && c[0].X2>.99 && c[0].Z2>.99 && c[0].Y1<.01 && c[0].Y2>=from && c[0].Y2<=to);
        var edges=new List<(double High,Block Block,ISubGridBody Body,int Lane)>();int lane=8;
        foreach(var (from,to) in new[]{(.1,.15),(.2,.26),(.45,.55)})
        {
            Slab(-20,10,lane-1,lane+3);var low=Low(from,to);for(int x=0;x<=10;x++)for(int z=lane-1;z<=lane+3;z++)ba.SetBlock(low.Id,P(x,20,z));
            edges.Add((low.CollisionBoxes[0].Y2,low,Sled("edge",-7,lane),lane));lane+=7;
        }
        // The same half block for a cart on four wheels, and a flight of two.
        api.World.GetBlock(Id("log-placed-birch-ud")).Attributes=new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasMass\":60,\"atlasRoll\":true,\"atlasRollAxis\":\"x\"}"));
        ISubGridBody Cart(double x,double z){var b=Put("cart","planks-birch-ud",4,1,3,x,floor+1.01,z);foreach(var (i,k) in new[]{(0,0),(3,0),(0,2),(3,2)})b.SetBlock(i,-1,k,"game:log-placed-birch-ud");b.SetPose(b.Position+(new Vec3d(o.X+x,floor+1.01,o.Z+z)-b.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));return b;}
        double Tread(ISubGridBody b)=>Foot(b)-1;var half=edges[2].Block;double step=edges[2].High;var carts=new List<ISubGridBody>();
        foreach(int stairs in new[]{1,2}){Slab(-20,40,lane-1,lane+4);for(int x=0;x<=40;x++)for(int z=lane-1;z<=lane+4;z++)if(stairs==2 && x>0){ba.SetBlock(rock,P(x,20,z));}else ba.SetBlock(half.Id,P(x,20,z));carts.Add(Cart(-7,lane));lane+=8;}
        // A hull on the bottom of a basin with a hole beside its floor: a floor of stone, the rest of planks, a hold of 42 cubic metres. The hole is closed after some seconds.
        int sea=Id("water-still-7");for(int x=28;x<=42;x++)for(int z=-36;z<=-18;z++)for(int y=19;y<=33;y++){if(y==19 || x is 28 or 42 || z is -36 or -18)ba.SetBlock(rock,P(x,y,z));else if(y<33)ba.SetBlock(sea,P(x,y,z),BlockLayersAccess.Fluid);}
        var hulk=sim.CreateBody("loads hulk",new Vec3d(o.X+33,floor+.02,o.Z-31));for(int x=0;x<5;x++)for(int y=0;y<4;y++)for(int z=0;z<9;z++)if((y is 0 or 3 || x is 0 or 4 || z is 0 or 8) && !(x==0 && y==1 && z==4))hulk.SetBlock(x,y,z,y==0?"game:rock-granite":"game:planks-oak-ud");
        hulk.SetPose(hulk.Position+(new Vec3d(o.X+33,floor+.02,o.Z-31)-hulk.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));int rooms=-1;double holds=0,lay=0,rose=0;
        // A joint to somebody who is not there.
        bool joined=sim.TryCreateJoint(new JointSpec{Type=JointType.RevoluteHinge,BodyAId=still.Id,BodyBId=Guid.NewGuid(),LocalAnchorA=new Vec3d(1,1,1),LocalAnchorB=new Vec3d(),Stiffness=1},out _,out string whyNot);

        double time=0,apart=0,ground=0,topGround=0,deepest=9,overLow=9,overTop=-9,dugFrom=0;int act=0;long id=0;bool slept=false,wokeStill=false;
        id=api.Event.RegisterGameTickListener(dt=>Guard(()=>{
            time+=Math.Min(.05,dt);
            if(act==0 && time>4){act=1;empty=first.Tension;stands=Sled("stands",6,-16,Middle(first)+.05);falls=Sled("falls",6,-8,Middle(second)+3);}
            // Drawn until it is across and not for so many seconds: a server that stalls catches up, and how far it gets in a given time depends on that.
            if(time>1 && time<12 && over.LocalToWorld(new Vec3d()).X-o.X<16.5){Drive(over,3,.66);double x=over.LocalToWorld(new Vec3d(2,0,1)).X-o.X;if(x is >2 and <14){double a=Above(third,over);overLow=Math.Min(overLow,a);overTop=Math.Max(overTop,a);}}
            if(time>1 && time<4)foreach(var e in edges)Drive(e.Body,3);
            if(time>1 && time<5)foreach(var c in carts)Drive(c,3);
            if(rooms<0 && time>9){rooms=hulk.Cavities.Count;lay=Foot(hulk);hulk.SetBlock(0,1,4,"game:planks-oak-ud");}
            if(rooms>=0 && time<20){holds=hulk.Cavities.Sum(c=>c.Water);rose=Math.Max(rose,Foot(hulk)-lay);}
            if(act>0 && time>7)deepest=Math.Min(deepest,Math.Min(Above(first,stands),Above(second,falls)));
            // Everything on the first floor is asleep by now, or it says that it is not.
            if(act==1 && (time>12 && new[]{top,rides,stays,dug,still}.All(b=>b.IsSleeping) || time>20))
            {
                act=2;slept=new[]{top,rides,stays,dug,still}.All(b=>b.IsSleeping);
                apart=Foot(top)-Foot(under)-1;ground=sim.WeightOnGround(under.Id);topGround=sim.WeightOnGround(top.Id);dugFrom=Foot(dug);
                sim.RemoveBody(gone.Id);for(int x=9;x<=14;x++)for(int z=-36;z<=-33;z++)ba.SetBlock(0,P(x,19,z));time=30;
            }
            if(act==2 && time<34)Drive(goes,4);
            if(act==2 && !still.IsSleeping)wokeStill=true;
            if(act<2 || time<36)return;
            api.Event.UnregisterGameTickListener(id);
            double both=under.Mass+top.Mass;
            Log($"a stone of {top.Mass:F0} kg on a sled of {under.Mass:F0}: {apart:F3} above its deck, the sled passes on {ground:F0} kg and the stone {topGround:F0}; all asleep: {slept}");
            var r=rides.LocalToWorld(new Vec3d(1,0,1));var g=goes.LocalToWorld(new Vec3d(2,0,1));
            Log($"the sled that was driven off is at {g.X-o.X:F1}, its stone at {r.X-o.X:F1} and {Foot(rides):F2} high; the stone whose sled was taken away is {Foot(stays):F2} high");
            Log($"dug from {dugFrom:F2} to {Foot(dug):F2}, the other one woke: {wokeStill}");
            Log($"on a bridge: a sled of {stands.Mass:F0} kg, the pull went from {empty:F0} to {first.Tension:F0} N, never deeper than {deepest:F2} in the deck; drawn over {overLow:F2} to {overTop:F2} above it, came to {over.LocalToWorld(new Vec3d()).X-o.X:F1} and {Foot(over):F2} high; bridges {first.State} {second.State} {third.State}");
            // The side of the lane is one block beside the sled: whoever is pushed aside by the edge falls off there.
            double Aside(ISubGridBody b,int z)=>b.LocalToWorld(new Vec3d(2,0,1)).Z-o.Z-z-1;
            foreach(var e in edges)Log($"an edge of {e.High:F3} ({e.Block.Code}): the sled got to {e.Body.LocalToWorld(new Vec3d(4,0,1)).X-o.X:F1}, {Foot(e.Body):F2} high, {Aside(e.Body,e.Lane):F2} aside");
            foreach(var c in carts)Log($"a cart on four wheels and an edge of {step:F3}: got to {c.LocalToWorld(new Vec3d(4,0,1)).X-o.X:F1}, {Tread(c):F2} high");
            Log($"a hull of {hulk.Mass:F0} kg on the bottom at {lay:F2}: {rooms} rooms while it was open, {holds:F1} cubic metres of water in it after it was closed, rose by {rose:F2}");
            Log($"a joint to nobody: {joined}, {whyNot}");
            Check(top.Mass>under.Mass*8 && under.Mass<320,"the stone weighs eight times as much as the sled");
            Check(slept,"what lies on something falls asleep");
            Check(Math.Abs(apart)<.03,"a heavy body stands on a light one and not in it");
            Check(Math.Abs(ground-both)<both*.03 && topGround<1,"the lower one passes both on to the ground");
            Check(Foot(rides)<.1 || Foot(rides)>.9 && Math.Abs(r.X-g.X)<2.5,"a sleeping stone goes along with the sled below it, or falls off");
            Check(Math.Abs(Foot(stays))<.05,"a sleeping stone falls when the sled below it is gone");
            Check(Foot(dug)<dugFrom-.8 && !wokeStill,"a sleeper falls when its ground is dug away, and its neighbour sleeps on");
            Check(new[]{first,second,third}.All(s=>s.State==SpanState.Intact) && deepest>-.12,"sleds stand on the deck of a bridge, also when they fall on it");
            Check(first.Tension>empty*1.2,"the bridge bears the sled");
            Check(overLow>-.12 && over.LocalToWorld(new Vec3d()).X-o.X>16 && Math.Abs(Foot(over))<.1,"a sled is drawn over a bridge from bank to bank");
            Check(edges.All(e=>e.High<.3?e.Body.LocalToWorld(new Vec3d(4,0,1)).X-o.X>1:e.Body.LocalToWorld(new Vec3d(4,0,1)).X-o.X<.3),"a sled passes an edge of a quarter block and stops at half a block");
            Check(carts[0].LocalToWorld(new Vec3d(4,0,1)).X-o.X>3 && Math.Abs(Tread(carts[0])-step)<.1,"a cart on wheels gets over half a block");
            Check(carts[1].LocalToWorld(new Vec3d(4,0,1)).X-o.X>3 && Math.Abs(Tread(carts[1])-1)<.1,"and up two of them one after the other");
            Check(rooms==0 && holds>40 && rose<.3,"a hold that is closed on the bottom is full, and the hull stays down");
            Check(edges.All(e=>Math.Abs(Aside(e.Body,e.Lane))<.5),"an edge pushes nobody aside");
            Check(edges.All(e=>Foot(e.Body)>-.05),"nothing is pulled through ground that is one block thick, or off it");
            Check(!joined && whyNot!=null,"a joint to a body that is not there is refused");
            Done();
        }),33);
        double Middle(ISpan s)=>(s.LeftPoints[s.Stations/2].Y+s.RightPoints[s.Stations/2].Y)/2;
    }
}
