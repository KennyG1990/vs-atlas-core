using System;
using AtlasCore.Impact;
using AtlasCore.Flight;
using Vintagestory.API.MathTools;
using V=AtlasCore.Flight.Vector;

public sealed partial class FieldChecks
{
    void Materials(KineticImpacts k,int wood,int rock,BlockPos protectedWall)
    {
        int sand=Id("sand-granite"),iron=Id("metalblock-new-plain-iron");
        var face=new Vec3d(-1,0,0);
        Vec3d Edge(BlockPos p)=>new(p.X-.5,p.Y+.5,p.Z+.5);
        var a=P(19,8,8);
        ba.SetBlock(sand,a);
        var fast=new Vec3d(32,0,0);
        var first=k.Resolve(Edge(a).AddCopy(-1,0,0),Edge(a),fast,7850,.5,a,face,null,iron,0);
        Check(first.Exit is {X:>0 and <32} && first.Count==1 && first.Damage>0 && first.Damage<2e6,
            "iron survives sand with finite wear and lower speed");
        Check(Math.Abs(.5*7850*(fast.Dot(fast)-first.Exit.Dot(first.Exit))-first.Work)<.001,
            "loss in kinetic energy equals contact work");
        var b=P(24,8,8);
        ba.SetBlock(wood,b);
        var land=new Terrain(ba){IgnoreTangencies=true};
        var pos=new V(Edge(a).X,Edge(a).Y,Edge(a).Z);
        var next=pos+new V(10,0,0);
        Check(land.Trace(pos,next,.5,out var f)==End.Impact && land.HitCell.Equals(b) && Math.Abs(f-.5)<1e-8,
            "cleared sand permits a swept second contact across a gap");
        var second=k.Resolve(Edge(a),Edge(b),first.Exit,7850,.5,b,face,null,iron,first.Damage);
        Check(second.Count==1 && second.Exit.X<first.Exit.X && second.Damage>first.Damage,
            "second contact carries wear and residual velocity forward");
        var wall=protectedWall;
        var guarded=k.Resolve(Edge(wall).AddCopy(-2,0,0),Edge(wall),second.Exit,7850,.5,wall,face,null,iron,second.Damage);
        Check(guarded.Exit==null && guarded.Count==0 && ba.GetBlock(wall).Id==wood,"claim stops residual travel");
        var hard=P(29,8,8);
        ba.SetBlock(rock,hard);
        long brokenBefore=k.Shattered;
        var weak=k.Resolve(Edge(hard).AddCopy(-1,0,0),Edge(hard),fast,755,.5,hard,face,null,wood,0);
        Check(weak.Exit==null && weak.Damage>0 && k.Shattered==brokenBefore+1 && ba.GetBlock(hard).Id==rock,
            "wood shatters against an intact granite face");
        ba.SetBlock(iron,hard);
        var brittle=k.Resolve(Edge(hard).AddCopy(-1,0,0),Edge(hard),new(40,0,0),1413.717,.5,hard,face,null,rock,0);
        Check(brittle.Exit==null && brittle.Damage>390000 && k.Shattered==brokenBefore+2 && ba.GetBlock(hard).Id==iron,
            "a granite projectile fractures on a solid iron face");
        ba.SetBlock(rock,hard);
        var glance=k.Resolve(Edge(hard).AddCopy(-.2,0,-1),Edge(hard),new(4,0,30),1413.717,.5,hard,face,null,rock,0);
        Check(glance.Exit is {X:<0,Z:>20 and <30} && glance.Work>0 && glance.Damage<brittle.Damage,
            "grazing rock ricochets with forward slip while a normal strike shatters");
        Check(Math.Abs(glance.Work-.5*1413.717*(916-glance.Exit.Dot(glance.Exit)))<.001,"oblique rebound balances translation and dissipation");
        var board=P(36,8,10);
        for(int z=-2;z<=2;z++)ba.SetBlock(wood,board.AddCopy(0,0,z));
        var blast=k.Resolve(Edge(board).AddCopy(-1,0,0),Edge(board),new Vec3d(32,0,4),1413.717,.5,board,face,null,rock,0);
        Check(blast.Count==3 && ba.GetBlock(board.AddCopy(0,0,2)).Id==wood && ba.GetBlock(board.AddCopy(0,0,-2)).Id==wood,
            "a face-connected local breach leaves the outer ring intact");
        Check(blast.Exit is {Z:>0 and <4} && blast.Work<=.5*1413.717*(32*32+16),"friction reduces tangential speed without reversing it");
        var snow=P(42,8,-8);
        ba.SetBlock(rock,snow.DownCopy());
        ba.SetBlock(Snow(3),snow);
        var sky=new V(snow.X+.5,snow.Y+3,snow.Z+.5);
        var low=sky-new V(0,4,0);
        Check(land.Trace(sky,low,.5,out var cut)==End.Impact && land.HitCell.Equals(snow),
            "snow covers the backing rock");
        var c=sky+(low-sky)*cut;
        var centre=new Vec3d(c.X,c.Y,c.Z);
        var through=k.Resolve(centre.AddCopy(0,1,0),centre,new(0,-24,0),1413.717,.5,snow,new(0,1,0),null,rock,0);
        Check(through.Exit is {Y:<0 and >-24} && through.Work>0 &&
            Math.Abs(through.Work-.5*1413.717*(576-through.Exit.Dot(through.Exit)))<.001,
            "crossing snow preserves unspent energy");
        land.CrossSnow();
        Check(land.Trace(c,low,.5,out _)==End.Impact && land.HitCell.Equals(snow.DownCopy()) && ba.GetBlock(snow).Id==Snow(3),
            "compressed snow keeps its mass and exposes the bed");
        ba.SetBlock(wood,snow);
        Check(land.Trace(c,low,.5,out _)==End.Impact && land.HitCell.Equals(snow),
            "a solid replacement closes the path immediately");
        var tangent=P(44,8,10);
        ba.SetBlock(wood,tangent.AddCopy(0,0,1));
        ba.SetBlock(wood,tangent.AddCopy(3,0,0));
        pos=new V(tangent.X-.5,tangent.Y+.5,tangent.Z+.5);
        Check(land.Trace(pos,pos+new V(5,0,0),.5,out f)==End.Impact && Math.Abs(f-.6)<1e-8,
            "exact tangency neither sticks nor skips the next obstruction");
    }
}
