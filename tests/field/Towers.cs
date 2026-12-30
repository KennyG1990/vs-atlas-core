using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // The towers of a suspension bridge bear its main cables, or give way. Twenty blocks across, towers of ten, two tons of deck.
    void Towers()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int rock=Id("rock-granite"),oak=Id("log-placed-oak-ud"),hay=Id("hay-normal-ud"),brick=Id("cobblestone-granite");
        var lost=new List<(ISpan Span,int Top,BlockPos Where)>();
        physics.SpanTowerGaveWay+=(s,k,where)=>lost.Add((s,k,where));
        ISpan Bridge(int z,int tower,double kg,int thick=1,bool stays=false)
        {
            var ends=new List<RopeEnd>();var tops=new List<Vec3d>();
            foreach(int x in new[]{0,20})foreach(int side in new[]{0,2})
            {
                for(int i=0;i<thick;i++){int at=x==0?x-i:x+i;ba.SetBlock(rock,P(at,19,z+side));for(int h=0;h<10;h++)ba.SetBlock(tower,P(at,20+h,z+side));}
                var foot=P(x,20,z+side);ends.Add(RopeEnd.ToWorld(foot.ToVec3d().Add(.5,.5,.5),foot));
                var top=P(x,29,z+side);tops.Add(top.ToVec3d().Add(.5,.9,.5));
                if(!stays)continue;
                int back=x==0?-8:28;var peg=P(back,20,z+side);ba.SetBlock(rock,peg);
                var a=top.ToVec3d().Add(.5,.9,.5);var b=peg.ToVec3d().Add(.5,.5,.5);double far=a.DistanceTo(b);
                if(physics.AddRope(new RopeSpec{Kind="stay",Breaks=98100,Stretch=.02},RopeEnd.ToWorld(a,top),RopeEnd.ToWorld(b,peg),far*1.005,far*1.005)==null)throw new Exception("no stay");
            }
            var spec=new SpanSpec{Kind="field",Style=SpanStyle.Suspension,Width=2,SlatKgPerBlock=kg,Cable=new RopeSpec{Kind="chain",Breaks=245250,KgPerBlock=2,Stretch=.02}};
            return physics.AddSpan(spec,ends[0],ends[1],ends[2],ends[3],20.3,Enumerable.Repeat(true,20).ToArray(),tops) ?? throw new Exception("no bridge");
        }
        // One tower and one saddle on each bank, and both cables on it, 1.4 or 2 apart: they hang beside its block. The mod says which block that is, or it is looked for. Or there is nothing under them at all.
        ISpan Shared(int z,int tower,bool named,double lift=0,double wide=.7)
        {
            var ends=new List<RopeEnd>();var tops=new List<RopeEnd>();
            foreach(int x in new[]{0,20})
            {
                ba.SetBlock(rock,P(x,19,z));for(int h=0;h<10;h++)ba.SetBlock(tower,P(x,20+h,z));
                foreach(double side in new[]{-wide,wide}){ends.Add(RopeEnd.ToWorld(P(x,20,z).ToVec3d().Add(.5,.5,.5+side),P(x,20,z)));tops.Add(RopeEnd.ToWorld(P(x,29,z).ToVec3d().Add(.5,.9+lift,.5+side),P(x,29,z)));}
            }
            var spec=new SpanSpec{Kind="field",Style=SpanStyle.Suspension,Width=2*wide,SlatKgPerBlock=100,Cable=new RopeSpec{Kind="chain",Breaks=245250,KgPerBlock=2,Stretch=.02}};var planks=Enumerable.Repeat(true,20).ToArray();
            return (named?physics.AddSpan(spec,ends[0],ends[1],ends[2],ends[3],20.3,planks,tops):physics.AddSpan(spec,ends[0],ends[1],ends[2],ends[3],20.3,planks,tops.Select(t=>t.At).ToList())) ?? throw new Exception("no bridge");
        }
        var shared=new[]{Shared(18,oak,true),Shared(23,hay,true),Shared(28,oak,false),Shared(33,hay,false),Shared(38,oak,false,3),Shared(43,oak,false,0,1)};
        var names=new[]{"oak","hay","hay with stays","cobble","cobble two thick","oak, a top taken away","oak, a block out of the middle","oak, hay and snow beside it"};
        var all=new[]{Bridge(-36,oak,100),Bridge(-28,hay,100),Bridge(-20,hay,100,stays:true),Bridge(-12,brick,400),Bridge(-4,brick,400,2),Bridge(4,oak,100),Bridge(12,oak,100),Bridge(49,oak,100)};
        // A bale beside each foot, and snow against the post.
        int snow=Id("snowblock");foreach(int x in new[]{-1,21})foreach(int z in new[]{49,51}){ba.SetBlock(rock,P(x,19,z));ba.SetBlock(hay,P(x,20,z));ba.SetBlock(snow,P(x,21,z));}
        // A bridge to a ship: at the far end the towers and the ends of the deck stand on a raft of 3 by 5.
        for(int x=20;x<23;x++)for(int z=-45;z<-40;z++)ba.SetBlock(oak,P(x,19,z));
        var afloat=Bridge(-44,oak,100);
        foreach(int side in new[]{0,2})ba.SetBlock(oak,P(20,19,-44+side));
        if(!physics.TryScanBuild(P(21,19,-43),12,out var raft,out string whyNot))throw new Exception("no raft: "+whyNot);
        var ship=physics.Assemble("Raft",raft,new Dictionary<string,string>());ship.IsAnchored=true;
        var berth=ship.Position.Clone();double calm=0,low=0;
        // The same question without a bridge: posts of three blocks that somebody presses on from above.
        var fence=api.World.GetBlock(Id("woodenfence-oak-empty-free"));
        double Bears(int x,int block,System.Func<BlockPos,Block> at=null){ba.SetBlock(rock,P(x,19,-44));for(int h=20;h<23;h++)ba.SetBlock(block,P(x,h,-44));return physics.PillarBears(P(x,22,-44),at)/9810;}
        double bOak=Bears(30,oak),bHay=Bears(34,hay),bFence=Bears(38,fence.Id),bGone=Bears(42,oak,p=>p.Y==P(0,21,0).Y?api.World.GetBlock(0):null),bRock=physics.PillarBears(P(30,19,-44)),bAir=physics.PillarBears(P(46,22,-44));
        Log($"a post of oak bears {bOak:F0} t from above, hay {bHay:F1}, {fence.Code} {bFence:F0}, oak without its middle {bGone:F0}, grown rock {bRock}, air {bAir}");
        Check(bOak is >1500 and <4000 && bHay is >8 and <11 && bFence<bOak/8 && bFence>10 && bGone==0 && double.IsPositiveInfinity(bRock) && bAir==0,"what a post bears from above depends on what it is made of and how thick it is");
        double Middle(ISpan s)=>s.LeftPoints[s.Stations/2].Y-o.Y;
        double time=0,before=0;bool cut=false;long id=0;var use=new double[all.Length];
        id=api.Event.RegisterGameTickListener(dt=>Guard(()=>{
            time+=Math.Min(.05,dt);
            // From the third second on it sinks two blocks and moves half a block to the side.
            double way=Math.Clamp((time-3)/3,0,1);if(way==0)calm=afloat.Tension;
            ship.SetPose(berth.AddCopy(0,-2*way,.5*way),ship.Rotation);if(way==1)low=Math.Max(low,afloat.Tension);
            if(!cut)
            {
                if(time<6)return;
                cut=true;before=Middle(all[5]);for(int i=0;i<all.Length;i++)use[i]=all[i].TowerUse.Max();
                ba.SetBlock(0,P(0,29,4));ba.SetBlock(0,P(20,24,12));
                return;
            }
            if(time<14)return;
            api.Event.UnregisterGameTickListener(id);
            string Holds(ISpan s)=>string.Concat(Enumerable.Range(0,4).Select(k=>s.TowerHolds(k)?"1":"0"));
            for(int i=0;i<all.Length;i++)Log($"{names[i]}: used {use[i]:F2}, holds {Holds(all[i])}, state {all[i].State}, middle {Middle(all[i]):F2}, pull on a top {all[i].TowerPulls[0].Length()/9.81:F0} kg, gave way at {string.Join(" ",lost.Where(l=>l.Span.Id==all[i].Id).Select(l=>l.Top+":"+(l.Where==null?"gone":""+(l.Where.Y-o.Y))))}");
            Log($"to a ship of {ship.BlockCount} blocks: tension {calm:F0} N, two blocks lower {low:F0}, holds {Holds(afloat)}, state {afloat.State}, tower tops at {string.Join(" ",afloat.TowerTops.Select(t=>$"{t.Y-o.Y:F1}"))}");
            Check(Holds(afloat)=="1111" && afloat.State==SpanState.Intact && low<245250*.1 && Math.Abs(afloat.TowerTops[2].Y-afloat.TowerTops[0].Y+2)<.05 && Math.Abs(afloat.RightPoints[^1].Y-afloat.RightPoints[0].Y+2)<.05,"towers on a ship go down with it, and the bridge holds");
            for(int i=0;i<shared.Length;i++)Log($"one tower a bank, {new[]{"oak, named","hay, named","oak, looked for","hay, looked for","nothing under the tops","oak, two blocks apart, looked for"}[i]}: used {shared[i].TowerUse.Max():F2}, holds {Holds(shared[i])}, state {shared[i].State}, gave way at {string.Join(" ",lost.Where(l=>l.Span.Id==shared[i].Id).Select(l=>l.Top+":"+(l.Where==null?"gone":""+(l.Where.Y-o.Y))))}");
            Check(Holds(shared[0])=="1111" && Holds(shared[2])=="1111" && shared[0].TowerUse.All(u=>u>.05) && Math.Abs(shared[0].TowerUse[0]-shared[2].TowerUse[0])<.05,"two cables on one saddle are borne by its tower, whether the mod names it or not");
            Check(Holds(shared[1]).Count(c=>c=='0')>=2 && Holds(shared[1])==Holds(shared[3]) && shared[1].TowerHolds(0)==shared[1].TowerHolds(1) && shared[1].TowerHolds(2)==shared[1].TowerHolds(3),"when that one tower gives way both cables come off");
            Check(Holds(shared[4])=="0000","a top with nothing under it is no tower");
            Check(Holds(shared[5])=="1111" && shared[5].TowerUse.All(u=>u>.05),"cables half a block outside their saddle on both sides are borne by it");
            Check(Holds(all[0])=="1111" && use[0]>.05 && use[0]<1,"towers of oak bear two tons of deck");
            Check(!(all[1].TowerHolds(0) && all[1].TowerHolds(2)) && !(all[1].TowerHolds(1) && all[1].TowerHolds(3)) && Middle(all[1])<before-.5,"towers of hay do not, and the deck comes down");
            Check(Holds(all[2])=="1111","towers of hay with a stay to the ground do");
            Check(!(all[3].TowerHolds(0) && all[3].TowerHolds(2)) && Holds(all[4])=="1111" && use[4]>0,"under eight tons one block of cobble is too thin, two hold");
            Check(!all[5].TowerHolds(0) && all[5].TowerHolds(1) && Middle(all[5])<before-.05,"a cable whose top is taken away lets go, and the deck comes down on that side");
            Check(Holds(all[7])=="1111" && Math.Abs(use[7]-use[0])<.05,"a hay bale and snow beside a tower take nothing away from it");
            Check(!all[6].TowerHolds(2) && all[6].TowerHolds(3),"a tower with a gap in it holds nothing");
            Done();
        }),33);
    }
}
