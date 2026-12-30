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
    // Tied down over a bend on one body: one tug of a hand takes in more of a short chain than it bears. It holds what it can, tears nowhere, and is loose again when it is let out.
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
            Check(sim.AddRopeGuide(rope.Id,new RopeGuide{At=At(.5+way/2)}) && (knot>=1 || sim.SetRopeKnotFactor(rope.Id,false,knot)),$"a chain of {way} blocks with a bend, tied with a knot of {knot}");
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
            Check(lines.All(l=>l.Rope.Tension<1 && Math.Abs(l.Rope.Length-l.Way-.01)<1e-6),"all hang loose once a centimetre more is out");
            Hang();
        }),33);
    }

    // Something that hangs at the side of a body and fills only the upper half of its place. The body tips over to that side until the box itself lies on the ground or on a deck, and stops at a wall with the box.
    void Hang()
    {
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int rock=Id("rock-granite");
        var bag=api.World.Blocks.First(b=>b.Code!=null && b.Id>0 && b.BlockMaterial==EnumBlockMaterial.Wood && b.CollisionBoxes is {Length:1} c && c[0].X1<.01 && c[0].Z1<.01 && c[0].X2>.99 && c[0].Z2>.99 && c[0].Y1 is >.4f and <.6f && c[0].Y2>.99);
        var was=bag.Attributes;bag.Attributes=new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasHangs\":true}"));double low=bag.CollisionBoxes[0].Y1,floor=o.Y+30;
        Log($"what hangs is {bag.Code}, from {low:F2} up");
        for(int x=-4;x<=12;x++)for(int z=-26;z<=-14;z++)ba.SetBlock(rock,P(x,29,z));
        for(int x=-4;x<=12;x++)for(int z=14;z<=26;z++)ba.SetBlock(rock,P(x,29,z));
        for(int z=14;z<=26;z++)for(int y=30;y<=32;y++)ba.SetBlock(rock,P(6,y,z));
        void Put(ISubGridBody b,double x,double y,double z)=>b.SetPose(b.Position+(new Vec3d(x,y,z)-b.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));
        ISubGridBody Load(double z)
        {
            var b=sim.CreateBody("hang",new Vec3d(o.X,floor,z));
            for(int i=0;i<3;i++){b.SetBlock(0,0,i,"game:planks-oak-ud");b.SetBlock(1,0,i,bag.Code.ToString());b.SetBlock(1,1,i,"game:planks-oak-ud");}
            Put(b,o.X,floor+.01,z);return b;
        }
        var deck=sim.CreateBody("hang deck",new Vec3d(o.X,floor-1,o.Z));for(int x=0;x<10;x++)for(int z=0;z<9;z++)deck.SetBlock(x,0,z,"game:planks-oak-ud");deck.IsAnchored=true;Put(deck,o.X-4,floor-1,o.Z-3);
        ISubGridBody land=Load(o.Z-20),aboard=Load(o.Z);
        var slides=sim.CreateBody("hang slides",new Vec3d(o.X,floor,o.Z+20));for(int i=0;i<3;i++){for(int x=0;x<3;x++)slides.SetBlock(x,0,i,"game:planks-oak-ud");slides.SetBlock(3,0,i,bag.Code.ToString());}
        Put(slides,o.X+1.4,floor+.01,o.Z+20);slides.LinearVelocity=new Vec3d(3,0,0);
        int step=0;long id=0;double deepest=-9;
        id=api.Event.RegisterGameTickListener(_=>Guard(()=>{
            deepest=Math.Max(deepest,slides.LocalToWorld(new Vec3d(4,low,1.5)).X-(o.X+6));
            if(++step<150)return;
            api.Event.UnregisterGameTickListener(id);bag.Attributes=was;
            foreach(var (what,b) in new[]{("on land",land),("on a deck",aboard)})
            {
                double lean=Math.Acos(Math.Clamp(b.LocalToWorld(new Vec3d(0,1,0)).Y-b.LocalToWorld(new Vec3d()).Y,-1,1))*180/Math.PI,above=b.LocalToWorld(new Vec3d(2,low,1.5)).Y-floor;
                Log($"{what}: leans {lean:F1} degrees, the lower edge of what hangs is {above:F3} above it");
                Check(lean is >15 and <35 && Math.Abs(above)<.04,$"a body that is loaded on one side lies on what hangs there, {what}");
            }
            Log($"the box went {deepest:F3} into the wall");
            Check(deepest>-.3 && deepest<.03,"what hangs in front stops its body at a wall");
            Done();
        }),33);
    }
}
