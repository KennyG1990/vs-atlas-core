using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    // Tied down over a bend on one body: one tug of a hand takes in more of a short chain than it bears. It holds what it can, tears nowhere and can be let out again.
    void Lash()
    {
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        var body=sim.CreateBody("lash",new Vec3d(o.X,o.Y+20,o.Z));
        for(int x=0;x<8;x++)for(int z=0;z<9;z++)body.SetBlock(x,0,z,"game:planks-oak-ud");
        body.IsAnchored=true;
        var lines=new List<(IRope Rope,double Way,string Name)>();int lane=0;
        foreach(double way in new[]{1.0,2,3,4})foreach(double knot in new[]{1.0,.5})
        {
            double z=lane+++.5;RopeEnd At(double x)=>RopeEnd.ToBody(body.Id,new Vec3d(x,1.05,z),new BlockPos((int)x,0,(int)z,0));
            var rope=sim.AddRope(new RopeSpec{Kind="game:rope",Thickness=.07,KgPerBlock=2.4,Breaks=98100,Stretch=.02,Chain=true},At(.5),At(.5+way),way,way+2);
            Check(sim.AddRopeGuide(rope.Id,new RopeGuide{At=At(.5+way/2)}) && sim.SetRopeKnotFactor(rope.Id,false,knot),$"a chain of {way} blocks with a bend, tied with a knot of {knot}");
            lines.Add((rope,way,$"a chain of {way} blocks, knot {knot}"));
        }
        int step=0;long id=0;
        id=api.Event.RegisterGameTickListener(_=>Guard(()=>{
            step++;
            if(step==20)foreach(var l in lines)sim.SetRopeLength(l.Rope.Id,Math.Max(.5,l.Way-.085),l.Rope.Full);
            if(step==60)
            {
                foreach(var l in lines)Log($"{l.Name}: {l.Rope.Length:F4} out after one tug, pulls {l.Rope.Tension:F0} N of {l.Rope.EffectiveBreaks:F0}");
                Check(lines.All(l=>sim.GetRope(l.Rope.Id)!=null && l.Rope.A.Tie==RopeTie.Body && l.Rope.B.Tie==RopeTie.Body && l.Rope.Guides.Count==1),"one tug tears no chain that is tied down");
                Check(lines.All(l=>l.Rope.Tension>1000 && l.Rope.Tension<=l.Rope.EffectiveBreaks*1.0001),"none is reported to pull harder than it bears");
                foreach(var l in lines)sim.SetRopeLength(l.Rope.Id,l.Way+.01,l.Rope.Full);
            }
            if(step<100)return;
            api.Event.UnregisterGameTickListener(id);
            Check(lines.All(l=>l.Rope.Tension<1 && Math.Abs(l.Rope.Length-l.Way-.01)<1e-6),"all can be let out again");
            Done();
        }),33);
    }
}
