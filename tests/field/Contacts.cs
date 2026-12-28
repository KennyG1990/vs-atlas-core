using System;
using System.Collections.Generic;
using AtlasCore;
using AtlasCore.Api;
using AtlasCore.Impact;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    void Contacts()
    {
        var k=api.ModLoader.GetModSystem<KineticImpacts>();
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int wood=Id("planks-oak-ud");
        ISubGridBody Hull(int x,int z,int facing,string owner=null)
        {
            var cells=new List<BlockPos>();
            for(int i=-6;i<=1;i++)for(int j=-2;j<=2;j++)for(int h=0;h<3;h++)
            {
                int w=i==1?0:i==0 || i==-6?1:2;
                if(Math.Abs(j)>w || h>0 && Math.Abs(j)<w && i!=-6 && i<1)continue;
                var p=P(x+i*facing,23+h,z+j);
                ba.SetBlock(wood,p);
                cells.Add(p);
            }
            var tags=new Dictionary<string,string>();
            if(owner!=null)tags.Add("atlasImpactOrigin",owner);
            var body=physics.Assemble("Collision fixture",cells,tags);
            body.LinearVelocity=new Vec3d(13*facing,0,0);
            return body;
        }
        var left=Hull(0,0,1);
        var right=Hull(13,0,-1);
        var closed=Hull(0,20,1,"disconnected");
        var target=Hull(13,20,-1);
        ISubGridBody Column(int y,double speed)
        {
            var blocks=new List<BlockPos>();
            for(int i=0;i<3;i++)
            {
                var p=P(4,y+i,-16);
                ba.SetBlock(wood,p);
                blocks.Add(p);
            }
            var body=physics.Assemble("Vertical contact",blocks,new Dictionary<string,string>());
            body.LinearVelocity=new Vec3d(0,speed,0);
            return body;
        }
        var lower=Column(23,13);
        var upper=Column(35,-13);
        Log($"initial hull mass={left.Mass:F2} kg cells={left.BlockCount}");
        long id=0;double elapsed=0;
        id=api.Event.RegisterGameTickListener(dt=>{
            if((elapsed+=dt)<.95)return;
            api.Event.UnregisterGameTickListener(id);
            Guard(()=>{
                Log($"pair={k.PairHits} removed={k.LostCells} blocks={left.BlockCount}/{right.BlockCount} protected={closed.BlockCount}/{target.BlockCount} speeds={left.LinearVelocity.X:F3}/{right.LinearVelocity.X:F3}");
                Log($"vertical={lower.BlockCount}/{upper.BlockCount} speeds={lower.LinearVelocity.Y:F3}/{upper.LinearVelocity.Y:F3}");
                Check(lower.BlockCount<3 && upper.BlockCount<3 && lower.LinearVelocity.Y<upper.LinearVelocity.Y,
                    "a purely vertical collision transfers impulse and damages both ends");
                Check(k.PairHits>=3,"head-on body contacts reach the material solver");
                Check(left.BlockCount<64 && right.BlockCount<64,"both hulls lose planking before landing");
                Check(closed.BlockCount==64 && target.BlockCount==64 && closed.LinearVelocity.X<5,
                    "offline-owned body still collides without damaging either hull");
                Check(left.LinearVelocity.X<right.LinearVelocity.X && Math.Abs(left.LinearVelocity.X+right.LinearVelocity.X)<2,
                    "hulls separate with opposing impulses");
                Done();
            });
        },33);
    }
}
