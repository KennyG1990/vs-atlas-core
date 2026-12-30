using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AtlasCore;
using AtlasCore.Api;
using AtlasCore.Impact;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

public sealed partial class FieldChecks
{
    // Edit the game's real backing chunks directly. A no-op placement on
    // the origin synchronizes all pending edits through the normal API.
    void BerthEdits(bool restored)
    {
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int wood=Id("log-placed-oak-ud"),board=Id("planks-oak-ud");
        string log=api.World.GetBlock(wood).Code.ToString(),plank=api.World.GetBlock(board).Code.ToString();
        ISubGridBody body;
        if(restored)
            body=sim.GetAllBodies().Single(b=>b.Tags.ContainsKey("fieldMirror"));
        else
        {
            var origin=P(-5,12,0);
            ba.SetBlock(wood,origin);
            body=sim.Assemble("berth check",new[]{origin},new Dictionary<string,string>{{"fieldMirror","1"}});
            body.IsAnchored=true;body.SetServerTag("fieldSecret","1 2 3");body.SetServerTag("gone","x");body.SetServerTag("gone",null);
        }
        var packet=AtlasCore.Persistence.AtlasSaveStore.ToSnapshotDto((AtlasCore.Physics.SubGridBody)body);
        Check(body.ServerTags.Count==1 && body.ServerTags["fieldSecret"]=="1 2 3" && !body.Tags.ContainsKey("fieldSecret") && packet.ServerTags==null && packet.Tags.All(t=>t.Key!="fieldSecret"),restored?"what only the server knows about a body is there after a restart, and in no packet":"what only the server knows about a body is in no packet");
        BlockPos Live(int x,int y,int z)=>sim.LivePos(body.Id,x,y,z);
        void Sync()=>body.SetBlock(0,0,0,log);
        if(!restored)
        {
            double mass=body.Mass;
            // Last cell of a negative chunk, end of one page, start of the next.
            ba.SetBlock(wood,Live(-1,-1,-1));
            ba.SetBlock(board,Live(31,0,3));
            ba.SetBlock(wood,Live(0,0,4));
            ba.SetBlock(board,Live(1,0,4));
            Sync();
            Check(body.BlockCount==5 && body.GetBlockCode(-1,-1,-1)==log &&
                body.GetBlockCode(31,0,3)==plank && body.GetBlockCode(0,0,4)==log &&
                body.GetBlockCode(1,0,4)==plank,"direct edits across empty chunks and pages");
            ba.SetBlock(0,Live(31,0,3));
            ba.SetBlock(0,Live(0,0,4));
            ba.SetBlock(0,Live(1,0,4));
            ba.ExchangeBlock(board,Live(-1,-1,-1));
            Sync();
            Check(body.BlockCount==2 && body.Mass>mass && body.GetBlockCode(-1,-1,-1)==plank,
                "removal and exchange update the body");
            api.WorldManager.SaveGame.StoreData("field.mass",BitConverter.GetBytes(body.Mass));
            return;
        }
        double saved=BitConverter.ToDouble(api.WorldManager.SaveGame.GetData("field.mass"));
        Check(body.IsAnchored && body.BlockCount==2 && body.Mass==saved &&
            body.GetBlockCode(0,0,0)==log && body.GetBlockCode(-1,-1,-1)==plank &&
            ba.GetBlock(Live(-1,-1,-1)).Id==board,"body and backing blocks survive restart");
        ba.SetBlock(0,Live(-1,-1,-1));
        Sync();
        Check(body.BlockCount==1 && body.GetBlockCode(0,0,0)==log,"removal after restore");
    }

    // Exercise the actual queue synchronously so setup and scheduling are outside
    // the sample. Leave the last assembly in the simulation for a real landing.
    void Collapse()
    {
        var k=api.ModLoader.GetModSystem<KineticImpacts>();
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        var process=typeof(KineticImpacts).GetMethod("Process",BindingFlags.Instance|BindingFlags.NonPublic)
            .CreateDelegate<Action<float>>(k);
        int wood=Id("log-placed-oak-ud"),board=Id("planks-oak-ud"),stone=Id("rock-granite");
        int leaf=api.World.Blocks.First(b=>b.Code?.Path.StartsWith("leaves-grown-pine")==true).Id;
        var cells=new Dictionary<BlockPos,int>();
        var at=P(5,1,0);
        void Add(int dx,int h,int dz,int id)=>cells[at.AddCopy(dx,h,dz)]=id;
        void Make(bool tree)
        {
            cells.Clear();
            for(int y=1;y<=5;y++)Add(0,y,0,wood);
            if(tree)
            {
                for(int y=4;y<=10;y++)
                {
                    Add(0,y,0,wood);
                    int r=y==4 || y==6?2:1;
                    for(int x=-r;x<=r;x++)for(int z=-r;z<=r;z++)
                        if(Math.Abs(x)+Math.Abs(z)<=r && (x!=0 || z!=0))Add(x,y,z,leaf);
                }
                Add(0,11,0,leaf);
            }
            else for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++)
            {
                Add(x,6,z,board);Add(x,9,z,board);
                if(Math.Abs(x)==2 && Math.Abs(z)==2){Add(x,7,z,wood);Add(x,8,z,wood);}
                if(Math.Abs(z)==2 && x==0 || x==2 && z==0)Add(x,7,z,board);
            }
        }
        void Place()
        {
            ba.SetBlock(wood,at);
            foreach(var p in cells)ba.SetBlock(p.Value,p.Key);
        }
        void Strike()
        {
            var to=new Vec3d(at.X-.5,at.Y+.5,at.Z+.5);
            var result=k.Resolve(to.AddCopy(-1,0,0),to,new(13,0,0),1200,.5,at,new(-1,0,0),null,stone,0);
            if(result.Count!=1 || k.Pending!=1)throw new Exception($"expected one cut and one job, got {result.Count}/{k.Pending}");
        }
        void Clear()
        {
            foreach(var p in cells.Keys)ba.SetBlock(0,p);
        }
        for(int x=-8;x<=20;x++)for(int z=-8;z<=8;z++)ba.SetBlock(stone,P(x,-6,z));
        Make(false);
        Check(cells.Count==66,"66-block tower fixture");
        Add(0,10,0,stone);
        Place();Strike();process(.033f);
        Check(k.Detached==0 && cells.All(e=>ba.GetBlock(e.Key).Id==e.Value),"solid anchor prevents detachment");
        Clear();
        Make(false);
        for(int y=10;y<=16;y++)Add(0,y,0,wood);
        Place();Strike();process(.033f);
        Check(k.Detached==0 && cells.All(e=>ba.GetBlock(e.Key).Id==e.Value),"oversize component remains intact");
        Clear();
        var unclaimed=at;
        at=P(14,1,0);
        Make(false);
        var roof=at.AddCopy(0,9,0);
        api.World.Claims.Add(new LandClaim {OwnedByPlayerUid="field-test",Areas=new List<Cuboidi>{
            new(roof.X-1,roof.Y-1,roof.Z-1,roof.X+1,roof.Y+1,roof.Z+1)}});
        Place();Strike();process(.033f);
        Check(k.Detached==0 && cells.All(e=>ba.GetBlock(e.Key).Id==e.Value),"protected roof vetoes the whole detachment");
        Clear();
        at=unclaimed;
        // Keep the original placed-log fixture with its leafy crown as a
        // negative control. Only a grown trunk should consume a variation.
        const string key="atlasphysics.treefall.v1";
        var play=(System.Func<Vec3d,int,int>)api.ObjectCache[key];
        var calls=new List<int>();
        api.ObjectCache[key]=(System.Func<Vec3d,int,int>)((at,n)=>{
            int id=play(at,n);
            calls.Add(id);
            return id;
        });
        try
        {
            Make(true);Place();Strike();process(.033f);
            var post=sim.GetAllBodies().Single(b=>b.Tags.ContainsKey("atlasImpactOrigin"));
            Check(calls.Count==0 && sim.RemoveBody(post.Id),"placed log post with leaves has no tree sound");
            int grown=Id("log-grown-pine-ud");
            for(int n=0;n<12;n++)
            {
                Make(true);
                for(int y=1;y<=10;y++)Add(0,y,0,grown);
                Place();Strike();process(.033f);
                var fallen=sim.GetAllBodies().Single(b=>b.Tags.ContainsKey("atlasImpactOrigin"));
                if(n==0)
                {
                    var sound=typeof(KineticImpacts).Assembly.GetType("AtlasCore.Impact.TreeLanding",true);
                    var flags=BindingFlags.NonPublic|BindingFlags.Static;
                    bool Armed()=>(bool)sound.GetMethod("Pending",flags).Invoke(null,new object[]{fallen});
                    bool Touch(double height)=>(bool)sound.GetMethod("Strike",flags).Invoke(null,new object[]{
                        fallen,Id("rock-granite"),fallen.LocalToWorld(fallen.LocalCenterOfMass.AddCopy(0,height,0)),5000d,false});
                    Check(Armed() && Touch(-2) && Armed() && Touch(2) && !Armed(),
                        "upright foot strike leaves the crown landing armed");
                }
                if(calls.Count!=n+1 || !sim.RemoveBody(fallen.Id))throw new Exception("expected one sound per tree");
            }
            Check(calls.All(id=>id>=1 && id<=6) && calls.Take(6).Distinct().Count()==6 &&
                calls.Skip(6).Distinct().Count()==6 && Enumerable.Range(0,8).All(i=>calls.Skip(i).Take(5).Distinct().Count()==5),
                "two shuffled sets with five distinct falls across every boundary");
        }
        finally { api.ObjectCache[key]=play; }
        int sample=0;
        var shapes=new string[2];
        ISubGridBody last=null;
        double elapsed=0,initial=0;
        string Vec(Vec3d v)=>$"{v.X:R},{v.Y:R},{v.Z:R}";
        long listener=0;
        listener=api.Event.RegisterGameTickListener(dt=>{
            try
            {
                if(last!=null)
                {
                    elapsed+=Math.Min(.05,dt);
                    if(elapsed<4)return;
                    api.Event.UnregisterGameTickListener(listener);
                    Log($"landing height={last.Position.Y-o.Y:F3} vy={last.LinearVelocity.Y:F3} blocks={last.BlockCount}");
                    Check(last.Position.Y<initial-3 && last.Position.Y>o.Y-6 && Math.Abs(last.LinearVelocity.Y)<2,
                        "released section falls and lands on the platform");
                    BerthEdits(false);Done();return;
                }
                bool tree=sample%2==0;
                Make(tree);Place();Strike();
                long before=k.Detached;
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                process(.033f);
                double us=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                long cost=GC.GetAllocatedBytesForCurrentThread()-bytes;
                var body=sim.GetAllBodies().Single(b=>b.Tags.ContainsKey("atlasImpactOrigin"));
                if(k.Detached-before!=cells.Count || body.BlockCount!=cells.Count || k.Pending!=0 ||
                    cells.Any(e=>ba.GetBlock(e.Key).Id!=0 || body.GetBlockCode(e.Key.X-at.X,e.Key.Y-at.Y-1,e.Key.Z-at.Z)!=api.World.GetBlock(e.Value).Code.ToString()))
                    throw new Exception("changed local coordinates, material, count or terrain");
                string shape=$"n={cells.Count} mass={body.Mass:R} com={Vec(body.LocalCenterOfMass)} inertia={Vec(body.Inertia)} pos={Vec(body.Position)} v={Vec(body.LinearVelocity)} w={Vec(body.AngularVelocity)}";
                if(sample<2)
                {
                    Check(body.Mass>0 && body.LinearVelocity.X>0 && body.LinearVelocity.Y==0 &&
                        body.Tags["atlasImpactOrigin"]=="" && body.Tags["atlasLoose"]=="1","mass, transmitted impulse and ownership");
                    shapes[sample]=shape;
                    Log($"shape {sample} {shape}");
                }
                else if(shape!=shapes[sample%2])throw new Exception("physical state changed on repeat");
                Log($"collapse {sample} {(tree?"tree":"tower")} n={cells.Count} us={us:F3} bytes={cost}");
                if(++sample==64){last=body;initial=body.Position.Y;}
                else if(!sim.RemoveBody(body.Id))throw new Exception("could not reset fixture");
            }
            catch(Exception e){api.Event.UnregisterGameTickListener(listener);Guard(()=>throw e);}
        },33);
    }
}
