using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Datastructures;
using AtlasCore.Flight;
using AtlasCore.Snow;
using Trebuchet;
using V=AtlasCore.Flight.Vector;

public sealed partial class FieldChecks : ModSystem
{
    ICoreServerAPI api;
    IBlockAccessor ba;
    BlockPos o;
    string part;
    int checks;
    public override void StartServerSide(ICoreServerAPI a)
    {
        if (Environment.GetEnvironmentVariable("ATLAS_SCRATCH_FIELD")!="1") return;
        api=a;
        api.ChatCommands.Create("fieldcheck").WithDescription("Disposable server only").RequiresPrivilege(Privilege.controlserver)
            .WithArgs(api.ChatCommands.Parsers.Word("mode")).HandleWith(args=>{
                part=args[0].ToString();
                ba=a.World.BlockAccessor;
                var s=a.World.DefaultSpawnPosition.AsBlockPos;
                a.WorldManager.LoadChunkColumnPriority((s.X-40)/32,(s.Z-42)/32,(s.X+110)/32,(s.Z+42)/32,
                    new ChunkLoadOptions {KeepLoaded=true,OnLoaded=()=>Guard(()=>{
                        var savedY=api.WorldManager.SaveGame.GetData("field.y");
                        int y=savedY==null?ba.GetTerrainMapheightAt(s)+15:BitConverter.ToInt32(savedY);
                        o=new BlockPos(s.X,y,s.Z,0);
                        api.WorldManager.SaveGame.StoreData("field.y",BitConverter.GetBytes(y));
                        Run();
                    })});
                return TextCommandResult.Success("Loading field.");
            });
    }
    void Log(string text)=>api.Logger.Notification("[field] {0}",text);
    readonly System.Collections.Generic.HashSet<string> missed=new();
    void Check(bool pass,string name)
    {
        // What does not hold is told, once, and the scene goes on: one run is to say everything it can.
        if(!pass){if(missed.Add(name))Log("FAIL "+name);return;}
        checks++; Log("PASS "+name);
    }
    void Guard(Action action) {try{action();}catch(Exception e){Log("FAIL "+e);Done();}}
    void Done()=>Log("DONE "+part+" checks="+checks);
    BlockPos P(int x,int dy,int z)=>o.AddCopy(x,dy,z);
    int Id(string code)=>api.World.GetBlock(new AssetLocation(code))?.Id ?? throw new Exception(code);
    int Snow(int n)=>n==0?0:Id(n==8?"snowblock":"snowlayer-"+n);
    int Units(int x,int y,int z)
    {
        var b=ba.GetBlock(P(x,y,z));
        if(b.Code.Path=="snowblock") return 8;
        return b.Code.Path.StartsWith("snowlayer-")?int.Parse(b.LastCodePart()):0;
    }
    int CountSnow()
    {
        int sum=0;
        for(int x=-2;x<=22;x++)
        for(int y=0;y<=10;y++)
        for(int z=10;z<=14;z++) sum+=Units(x,y,z);
        return sum;
    }
    void Run()
    {
        Log("origin "+o);
        var flow=api.ModLoader.GetModSystem<SnowSystem>()?.Flow;
        if(part=="rebound"){Rebound();return;}
        if(part=="collapse"){Collapse();return;}
        if(part=="restored"){BerthEdits(true);Done();return;}
        if(part=="blows"){TeamBlows();return;}
        if(part=="builds"){Builds();return;}
        if(part=="towers"){Towers();return;}
        if(part=="ashore"){Ashore();return;}
        if(part=="ways"){Ways();return;}
        if(part=="lash"){Lash();return;}
        if(part=="loads"){Loads();return;}
        if(part=="away"){AwayAboard();return;}
        if(part=="contacts"){Contacts();return;}
        if(part=="impacts"){Impacts();return;}
        if(part=="off"){Check(flow==null,"snow disabled"); Done();return;}
        Check(flow!=null,"Atlas snow ready");
        if(part=="reload")
        {
            var saved=(Machine)ba.GetBlockEntity(P(0,5,0));
            Check(saved.Assembly==new Rig(5,2,8,5),"saved assembly");
            Check(CountSnow()==21 && Units(0,8,12)==0,"snow deposits survive restart");
            Done(); return;
        }
        int plank=Id("planks-oak-ud");
        for(int x=-3;x<=30;x++)
        for(int z=9;z<=15;z++)
        {
            int bed=Math.Max(0,7-x);
            for(int y=-1;y<=bed;y++) ba.SetBlock(plank,P(x,y,z));
            if(x>=0 && x<7 && z==12) ba.SetBlock(Snow(3),P(x,bed+1,z));
        }
        Check(CountSnow()==21,"natural 3/8 layers at rest");
        var probe=new Avalanche(api.World,.5);
        Check(Avalanche.SpeedSquared(0,1,.375)>0 && Avalanche.SpeedSquared(0,0,.375)<0,"gravity and arrest");
        Check(Avalanche.SpeedSquared(5,0,.375)<25 && Avalanche.SpeedSquared(5,0,.375)>0,"flat runout loses energy");
        // Check the real transfer journal without making the rendering protocol a public API.
        var travel=typeof(Avalanche).GetField("Travel",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        var records=(System.Collections.IList)travel.GetValue(probe);
        int seen=0;
        bool traceOK=true;
        probe.Disturb(P(0,8,12));
        double worst=0, total=0;
        int count=0;
        for(;probe.Pending>0 && count<900;count++)
        {
            long t=Stopwatch.GetTimestamp(); probe.Tick(1f/30);
            var ms=Stopwatch.GetElapsedTime(t).TotalMilliseconds; worst=Math.Max(worst,ms); total+=ms;
            if (records.Count>64) traceOK=false;
            foreach(var step in records)
            {
                var type=step.GetType();
                int ReadInt(string key)=>(int)type.GetField(key).GetValue(step);
                double Progress(double u)=>(double)type.GetMethod("Progress").Invoke(step,new object[]{u});
                bool VisibleAt(double x)=>(bool)type.GetMethod("Near").Invoke(step,new object[]{x,(double)o.Y,(double)o.Z});
                traceOK &= (bool)type.GetProperty("Valid").GetValue(step) && VisibleAt(o.X) && !VisibleAt(o.X+150)
                    && Progress(0)==0 && Progress(1)==1 && Progress(.25)<Progress(.75);
                if(seen++==0)
                    traceOK &= ReadInt("X")==o.X && ReadInt("Y")==o.Y+8 && ReadInt("Z")==o.Z+12
                        && ReadInt("Dx")==1 && ReadInt("Dy")==-1 && ReadInt("Dz")==0
                        && ReadInt("Amount")==3 && ReadInt("Depth")==3 && ReadInt("Bed")==3;
            }
        }
        Log($"snow transfers={probe.Transfers}, ticks={count}, mean={total/Math.Max(count,1):F4} ms, max={worst:F4} ms, units={CountSnow()}");
        Check(probe.Pending==0 && probe.Transfers>=7 && Units(0,8,12)==0 && CountSnow()==21,"cascade and conservation");
        Check(traceOK && seen==probe.Transfers,"one bounded visual step per transfer with physical timing and distance culling");
        probe.Tick(1f/30);
        Check(records.Count==0,"idle tick clears the visual batch");
        Check(Enumerable.Range(8,15).Any(x=>Units(x,1,12)>0),"deposited beyond slope");
        for(int x=0;x<3;x++) for(int z=20;z<=22;z++) ba.SetBlock(plank,P(x,0,z));
        ba.SetBlock(Snow(3),P(1,1,21));
        probe.Disturb(P(1,1,21));
        int stillTransfers=probe.Transfers;
        for(int i=0;i<40;i++) probe.Tick(.033f);
        Check(stillTransfers==probe.Transfers && records.Count==0,"stable slope emits no motion");
        Check(Units(1,1,21)==3,"stable snow stays put");
        var claimAt=P(20,5,22);
        var claim=new LandClaim {OwnedByPlayerUid="field-test", Areas=new List<Cuboidi>{new Cuboidi(claimAt.X-1,claimAt.Y-1,claimAt.Z-1,claimAt.X+1,claimAt.Y+1,claimAt.Z+1)}};
        api.World.Claims.Add(claim);
        ba.SetBlock(plank,claimAt.DownCopy()); ba.SetBlock(Snow(2),claimAt);
        probe.Disturb(claimAt); probe.Tick(.1f);
        Check(api.World.Claims.Get(claimAt).Length>0 && Units(20,5,22)==2,"claimed slope untouched");
        ba.SetBlock(plank,P(23,5,22)); ba.SetBlock(Snow(3),P(23,6,22));
        var other=P(23,6,22); other.dimension=1; probe.Disturb(other); probe.Tick(.1f);
        Check(Units(23,6,22)==3,"secondary dimension ignored");
        // Put a barrier behind and to the sides, leaving one exit into protected or wet terrain.
        foreach(int x in new[]{18,29})
        {
            ba.SetBlock(plank,P(x,5,22));
            ba.SetBlock(plank,P(x-1,6,22)); ba.SetBlock(plank,P(x,6,21)); ba.SetBlock(plank,P(x,6,23));
            var entry=P(x,6,22);
            ba.SetBlock(Snow(2),entry);
            if(x==29) ba.SetBlock(Id("water-still-7"),P(x+1,5,22),BlockLayersAccess.Fluid);
            probe.Disturb(entry);
            for(int i=0;i<10;i++)probe.Tick(.033f);
            Check(Units(x,6,22)==2 && (x!=29 || ba.GetBlock(P(x+1,5,22),BlockLayersAccess.Fluid).Id!=0),
                x==18?"claim boundary":"water boundary");
        }
        var unloaded=new Avalanche(api.World,.5);
        unloaded.Disturb(new BlockPos(1,20,1,0)); Check(unloaded.Pending==0,"unloaded snow ignored");
        if(part=="snow")
        {
            SnowSounds();
            // Emulate a third-party, non-load-bearing snow variant by excluding a
            // thin layer from just this probe's table. Leave all game assets alone.
            var otherSnow=new Avalanche(api.World,.5);
            var ids=(int[])typeof(Avalanche).GetField("snow",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(otherSnow);
            ids[1]=-1;
            ba.SetBlock(plank,P(37,3,22));
            ba.SetBlock(Snow(1),P(37,4,22));
            ba.SetBlock(Snow(2),P(37,5,22));
            ba.SetBlock(plank,P(38,2,22));
            otherSnow.Disturb(P(37,5,22));
            for(int k=0;k<12;k++) otherSnow.Tick(.033f);
            Check(!ba.GetBlock(P(37,4,22)).SideSolid[BlockFacing.UP.Index] &&
                otherSnow.Transfers==0 && Units(37,5,22)==2,"unknown thin snow cannot support a wave");
            // Independent active fronts across the same hill. Measure warm queue time
            // including terrain writes without permanently changing the reload fixture.
            List<int> prior=null;
            List<object> priorSteps=null;
            int? transfers=null;
            foreach(double budget in new[]{.5,.05,2.0})
            {
                probe=new Avalanche(api.World,budget);
                if(prior!=null)
                    for(int x=0;x<=28;x++)
                    for(int z=-29;z<=-14;z++)
                    for(int y=14;y>0;y--)
                        if(Units(x,y,z)>0) ba.SetBlock(0,P(x,y,z));
                for(int x=0;x<=28;x++)
                for(int z=-29;z<=-14;z++)
                {
                    int h=Math.Max(0,12-x);
                    ba.SetBlock(plank,P(x,h,z));
                    if(x<12) ba.SetBlock(Snow(3),P(x,h+1,z));
                }
                // Side and rear barriers give the moving snow only the downhill exit.
                for(int x=-1;x<=28;x++)
                {
                    int h=Math.Max(0,12-x);
                    ba.SetBlock(plank,P(x,h+1,-30));ba.SetBlock(plank,P(x,h+1,-13));
                }
                for(int z=-29;z<=-14;z++)
                {
                    ba.SetBlock(plank,P(-1,13,z));ba.SetBlock(plank,P(28,1,z));
                    probe.Disturb(P(0,13,z));
                }
                var journal=new SnowLedger(o);
                records=(System.Collections.IList)travel.GetValue(probe);
                List<double> ticks=new();
                for(int k=0;k<2000 && probe.Pending>0;k++)
                {
                    int gc=GC.CollectionCount(0);
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    long t=Stopwatch.GetTimestamp();
                    probe.Tick(.03333f);
                    double ms=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                    ticks.Add(ms);
                    if(ms>3) Log($"snow slow step {k} ms={ms:F4} collections={GC.CollectionCount(0)-gc} allocated={GC.GetAllocatedBytesForCurrentThread()-before}");
                    foreach(var step in records) journal.Record(step);
                }
                var cells=new List<int>();
                for(int x=0;x<=28;x++)
                for(int z=-29;z<=-14;z++)
                for(int y=1;y<=14;y++) cells.Add(Units(x,y,z));
                int units=cells.Sum();
                ticks.Sort();
                Log($"large snow budget={budget} cells=192 ticks={ticks.Count} transfers={probe.Transfers} avg={ticks.Average():F4} p95={ticks[(int)(ticks.Count*.95)]:F4} max={ticks[^1]:F4} ms units={units}");
                Check(probe.Pending==0 && units==576 && probe.Transfers>190,"large slide settles with all snow");
                journal.Verify(this);
                if(prior!=null) Check(cells.SequenceEqual(prior) && transfers==probe.Transfers
                    && journal.Steps.SequenceEqual(priorSteps),
                    "identical snow distribution and moves across server budgets");
                prior=cells; transfers=probe.Transfers; priorSteps=journal.Steps;
            }
            Done();return;
        }
        for(int x=-14;x<88;x++)for(int z=-12;z<8;z++)ba.SetBlock(plank,P(x,0,z));
        ba.SetBlock(plank,P(6,6,4));
        FlightChecks();
        RigChecks();
        var at=P(0,5,0);
        ba.SetBlock(Id("trebuchet:axle-east"),at);
        var machine=ba.GetBlockEntity(at) as Machine;
        Check(machine!=null && machine.Block.PlacedPriorityInteract,"axle creates machine with shift priority");
        var tree=new TreeAttribute();
        machine.ToTreeAttributes(tree);
        tree.SetInt("arm",5); tree.SetInt("tail",2); tree.SetInt("stones",8); tree.SetInt("cord",5);
        machine.FromTreeAttributes(tree,api.World); machine.MarkDirty(true);
        Check(machine.Begin().Contains("support"),"reject unsupported axle");
        ba.SetBlock(plank,P(0,5,-1)); ba.SetBlock(plank,P(0,5,1));
        ba.SetBlock(plank,P(-3,5,0));
        Check(machine.Begin().Contains("blocked"),"reject obstructed arm");
        ba.SetBlock(0,P(-3,5,0));
        string start=machine.Begin();
        Check(machine.Active,"server starts throw "+start);
        Check(machine.Begin()=="Unavailable.","no double throw");
        double waited=0; long id=0;
        id=api.Event.RegisterGameTickListener(dt=>{
            waited+=dt;
            if(machine.Active && waited<15) return;
            api.Event.UnregisterGameTickListener(id);
            Guard(()=>{
                Check(machine.LastEnd==Trebuchet.Flight.End.Impact && machine.Stone.Position.X>o.X,
                    $"throw reaches terrain {machine.LastEnd} delta={machine.Stone.Position.X-o.X:F3}");
                Check(CountSnow()==21,"snow after real server ticks");
                Done();
            });
        },50);
    }

    void SnowSounds()
    {
        var assembly=typeof(Avalanche).Assembly;
        var type=assembly.GetType("AtlasCore.Snow.SnowEnvelope",true);
        var step=assembly.GetType("AtlasCore.Snow.SnowTravel",true);
        var binding=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var sound=Activator.CreateInstance(type);
        var track=type.GetMethod("Track",binding);
        var advance=type.GetMethod("Advance",binding);
        bool Active()=>(bool)type.GetProperty("Active",binding).GetValue(sound);
        float Gain()=>(float)type.GetField("Gain",binding).GetValue(sound);
        void Tick(long now)=>advance.Invoke(sound,new object[]{now});
        void Move(long at,int x)
        {
            var s=Activator.CreateInstance(step);
            foreach(var field in new[]{"Amount","Depth","Dx"})step.GetField(field).SetValue(s,1);
            step.GetField("Seconds").SetValue(s,.25f);
            step.GetField("X").SetValue(s,x);
            track.Invoke(sound,new object[]{at,s});
        }
        Move(100,0); Tick(130);
        Check(!Active() && Gain()==0,"one isolated snow transfer is quiet");
        Move(2000,0); Tick(2030);
        Check(!Active(),"isolated transfers separated by silence stay quiet");
        Move(2040,1); Tick(2100);
        Check(Active() && Gain()>0 && Gain()<1,"moving snow fades in");
        for(int k=0;k<64;k++)Move(2120,2);
        Tick(2150);
        Check(Active() && Gain()<=1,"a full packet cannot exceed unity gain");
        bool sustained=true;
        for(long t=2200;t<=48200;t+=100)
        {
            if(t%300==0) Move(t,(int)(t/1000));
            Tick(t);
            sustained &= Active() && Gain()>0;
        }
        Check(sustained && (double)type.GetField("X",binding).GetValue(sound)>45,
            "one moving envelope survives two longest loop periods");
        float steady=Gain();
        Tick(49300);
        Check(Active() && Gain()>0 && Gain()<steady,"sparse arrivals fade without a hard cut");
        Tick(50600);
        Check(!Active() && Gain()==0,"rest ends the voice");
        Move(51000,3); Move(51010,4); Tick(51100);
        Check(Active() && Gain()>0,"a new slide can start after rest");
        type.GetMethod("Clear",binding).Invoke(sound,null);
        Check(!Active() && Gain()==0,"leaving the dimension clears the envelope");
    }

    void RigChecks()
    {
        var frames=new List<Rig.Motion>();
        foreach(var rig in new[]{new Rig(3,1,6,3),new Rig(5,2,8,5),new Rig(12,4,24,9),new Rig(64,24,60,32)})
        {
            long t=Stopwatch.GetTimestamp();
            bool ok=rig.Swing(frames,out _);
            double solve=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            var pivot=P(34,rig.Long>30?65:15,0);
            t=Stopwatch.GetTimestamp();
            var free=rig.Clear(frames,new Trebuchet.Flight.Terrain(ba),pivot,new(pivot.X+.5,pivot.Y+.5,pivot.Z+.5),new(1,0,0));
            double clear=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Check(ok && free,$"arm={rig.Long} solve={solve:F4} clearance={clear:F4} ms");
            double err=frames.Max(f=>Math.Abs(rig.Energy(f)-rig.Energy(frames[0])))/(rig.Weight*9.81*rig.Short);
            Check(err<.0002,$"energy tolerance {err:E3}, release {rig.Speed(frames[^1],new(1,0,0)).Length:F3} m/s");
        }
        Check(!new Rig(0,1,2,2).Swing(frames,out _) && !new Rig(10,1,1,3).Swing(frames,out _),"incomplete and underweight rigs");
    }
    void FlightChecks()
    {
        var terrain=new Terrain(ba);
        var origin=new V(o.X+.5,o.Y+6.5,o.Z+4.5);
        var air=new Atmosphere(default,15,api.World.SeaLevel);
        State fast=new(origin,new V(240,0,0));
        var body=new Projectile(12,.125,.47);
        Check(body.Step(ref fast,air,terrain)==End.Impact && Math.Abs(fast.Position.X-o.X-5.875)<1e-6,"sweep above 35 blocks/s");
        ba.SetBlock(Id("fencebamboo-brown-empty-free"),P(4,5,-2));
        V high=new(o.X+.5,o.Y+6.20,o.Z-1.5);
        Check(terrain.Trace(high,high+new V(8,0,0),.125,out var f)==End.Impact && f<.5,"projecting thin fence caught");
        State test=new(origin,new V(10,3,2));
        for(int i=0;i<30;i++) new Projectile(1,.1,0).Step(ref test,air);
        Check(Math.Abs(test.Position.Y-origin.Y-3+4.905)<1e-8,"analytic vacuum solution");
        var wind=air with {Wind=new V(0,0,15)};
        State start=new(origin+new V(0,0,-9),new V(16,9,0));
        var result=body.Predict(start,wind,terrain,null,out var expected);
        var live=start;
        End hit;
        do{hit=body.Step(ref live,wind,terrain);}while(hit==End.Flying);
        Check(expected==live && hit==result && hit==End.Impact && live.Position.Z>start.Position.Z,"wind and prediction agreement");
        Check(terrain.Trace(new V(1,10,1),new V(2,10,1),.1,out _)==End.Boundary,"unloaded boundary");
        Check(new Projectile(0,1,1).Step(ref live,air)==End.Invalid,"invalid mass rejected");
        foreach(int n in new[]{1,16,64,128})
        {
            var samples=new List<double>();
            var states=new State[n];
            for(int i=0;i<n;i++)states[i]=start with{Position=start.Position+new V(0,0,(i%10)*.15)};
            for(int loop=0;loop<140;loop++)
            {
                long now=Stopwatch.GetTimestamp();
                for(int i=0;i<n;i++) if(body.Step(ref states[i],wind,terrain)!=End.Flying) states[i]=start;
                double ms=Stopwatch.GetElapsedTime(now).TotalMilliseconds;
                if(loop>=20)samples.Add(ms);
            }
            samples.Sort();Log($"terrain n={n} avg={samples.Average():F5} p95={samples[113]:F5} ms per 1/30s");
        }
        foreach(var land in new Terrain[]{null,terrain})
        {
            long now=Stopwatch.GetTimestamp();
            const int repeats=20;
            int steps=(int)Math.Ceiling(live.Time*30-1e-7);
            for(int i=0;i<repeats;i++)
            {
                if(land!=null) body.Predict(start,wind,land,null,out _);
                else
                {
                    var free=start;
                    for(int j=0;j<steps;j++)body.Step(ref free,wind);
                }
            }
            Log($"prediction terrain={land!=null} mean={Stopwatch.GetElapsedTime(now).TotalMilliseconds/repeats:F5} ms, steps={steps}");
        }
    }
}
