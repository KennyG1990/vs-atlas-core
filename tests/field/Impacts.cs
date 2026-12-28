using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Flight;
using AtlasCore.Impact;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using V=AtlasCore.Flight.Vector;

public sealed partial class FieldChecks
{
    void Impacts()
    {
        var k=api.ModLoader.GetModSystem<KineticImpacts>();
        var sys=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>();
        int wood=Id("planks-oak-ud"),stone=Id("rock-granite"),soil=Id("gravel-granite");
        var wall=P(0,4,0);
        Vec3d Left(BlockPos p)=>new(p.X-2,p.Y+.5,p.Z+.5);
        Vec3d Edge(BlockPos p)=>new(p.X-.5,p.Y+.5,p.Z+.5);
        void Hit(BlockPos q,double speed=40,double kg=1400,string uid=null)=>
            k.Sweep(Left(q),Edge(q),new(speed,0,0),kg,.5,q,new(-1,0,0),uid);
        ba.SetBlock(wood,wall);
        Hit(wall,1);Hit(wall,40,double.NaN);Hit(wall,-40);Hit(wall,40,1400,"disconnected");
        Check(k.Broken==0 && ba.GetBlock(wall).Id==wood,"stationary, invalid, retreating and disconnected sources do no harm");
        k.Sweep(Edge(wall).AddCopy(-.01,0,-1),Edge(wall),new(1,0,40),1400,.5,wall,new(-1,0,0),null);
        Check(k.Broken==0,"glancing contact cannot spend tangential motion on the wall");
        var t=new Terrain(ba);
        Check(t.Trace(new V(wall.X-2,wall.Y+.5,wall.Z+.5),new V(wall.X+2,wall.Y+.5,wall.Z+.5),.5,out _)==End.Impact
              && t.HitCell.Equals(wall) && t.Normal.X==-1 && k.Broken==0,"trace identifies owner and normal without breaking it");
        ba.SetBlock(stone,wall.EastCopy());
        Hit(wall,20,1000);
        Check(k.Broken==1 && ba.GetBlock(wall).Id==0 && ba.GetBlock(wall.EastCopy()).Id==stone,"material work spent before next solid");
        var claimAt=P(20,5,22);
        api.World.Claims.Add(new LandClaim {OwnedByPlayerUid="field-test",Areas=new List<Cuboidi>{
            new(claimAt.X-1,claimAt.Y-1,claimAt.Z-1,claimAt.X+1,claimAt.Y+1,claimAt.Z+1)}});
        ba.SetBlock(wood,claimAt);
        Hit(claimAt);
        Check(ba.GetBlock(claimAt).Id==wood,"land claim prevents impact damage");
        var seat=P(5,4,12);
        ba.SetBlock(wood,seat);
        ba.SetBlock(wood,seat.UpCopy());
        Hit(seat,12,1200);
        Check(k.Pending==1,"free section queued once");
        var loose=P(12,12,0);
        ba.SetBlock(stone,loose);
        ba.SetBlock(wood,P(12,8,0));
        var body=sys.Api.Assemble("impact test",new[]{loose});
        body.LinearVelocity=new Vec3d(0,-12,0);
        var blocked=P(-9,12,0);
        ba.SetBlock(stone,blocked);
        ba.SetBlock(wood,P(-9,8,0));
        var owned=sys.Api.Assemble("offline debris",new[]{blocked},
            new Dictionary<string,string>{{"atlasImpactOrigin","disconnected"}});
        owned.LinearVelocity=new Vec3d(0,-12,0);
        var splinter=P(-18,12,0);
        ba.SetBlock(wood,splinter);
        ba.SetBlock(stone,P(-18,8,0));
        var falling=sys.Api.Assemble("loose wood",new[]{splinter},
            new Dictionary<string,string>{{"atlasLoose","1"},{"atlasImpactOrigin",""}});
        falling.LinearVelocity=new Vec3d(0,-24,0);
        var target=P(12,6,12);
        for(int x=8;x<16;x++)for(int z=10;z<=14;z++)ba.SetBlock(stone,P(x,5,z));
        var creature=api.World.ClassRegistry.CreateEntity(api.World.GetEntityType(new AssetLocation("game:drifter-normal")));
        creature.Pos.SetPos(target.ToVec3d().Add(.5,.01,.5));
        api.World.SpawnEntity(creature);
        long id=0;double time=0;
        id=api.Event.RegisterGameTickListener(dt=>{
            if((time+=dt)<1.2)return;
            api.Event.UnregisterGameTickListener(id);
            Guard(()=>{
                Check(k.Detached==1 && ba.GetBlock(seat.UpCopy()).Id==0,"unsupported section becomes a moving body");
                Check(k.BodyHits>0 && ba.GetBlock(P(12,8,0)).Id==0,"a moving Atlas block breaks the platform");
                Check(ba.GetBlock(P(-9,8,0)).Id==wood,"offline debris cannot break the second platform");
                Check(sys.Api.GetAllBodies().Any(b=>b.Tags.ContainsKey("atlasLoose") && b.Tags.ContainsKey("atlasImpactOrigin")),
                    "impact origin survives assembly");
                var pos=creature.Pos.XYZ.AddCopy(0,.5,0);
                var stop=pos.AddCopy(-2,0,0);
                var shield=stop.AsBlockPos;
                ba.SetBlock(wood,shield);
                Hit(shield);
                Check(creature.Alive && k.Injuries==0,"terrain-clipped segment cannot hit a creature behind a wall");
                k.Sweep(pos.AddCopy(-3,0,0),pos.AddCopy(3,0,0),new(-38,0,0),1400,.5,null,null,null);
                k.Sweep(pos.AddCopy(-3,0,0),pos.AddCopy(3,0,0),new(38,0,0),1400,.5,pos.AsBlockPos,new(double.NaN,0,0),null);
                Check(creature.Alive && k.Injuries==0,"malformed contacts cannot injure an intervening creature");
                var f=k.Sweep(pos.AddCopy(-3,0,0),pos.AddCopy(3,0,0),new(38,0,0),1400,.5,null,null,null);
                Check(f>0 && f<.5 && k.Injuries==1 && !creature.Alive,"swept contact reaches a live creature before the endpoint");
                Check(sys.Api.GetBody(falling.Id)==null && ba.GetBlock(P(-18,8,0)).Id==stone,
                    "loose wood shatters against intact stone after the force pass");
                Materials(k,wood,stone,claimAt);
                Done();
            });
        },33);
    }
}
