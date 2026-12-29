using System;
using System.Collections.Generic;
using System.Diagnostics;
using AtlasCore.Physics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Snow;

public sealed class SnowOptions
{
    // Preserve existing worlds unless their server explicitly opts in.
    public bool? Enabled;
    public double TickBudgetMs = .5;
}

public sealed class SnowSystem : ModSystem
{
    IServerNetworkChannel channel;
    SnowView view;
    public override void StartClientSide(ICoreClientAPI api)
    {
        if (AtlasPhysicsModSystem.Rests(api)) return;
        view=new SnowView(api);
        api.Network.RegisterChannel(SnowBatch.Channel).RegisterMessageType<SnowBatch>()
            .SetMessageHandler<SnowBatch>(packet=>view?.Receive(packet));
    }

    public Avalanche Flow { get; private set; }
    ICoreServerAPI server;
    long tick;
    public override void StartServerSide(ICoreServerAPI api)
    {
        if (AtlasPhysicsModSystem.Rests(api)) return;
        server=api;
        channel=api.Network.RegisterChannel(SnowBatch.Channel).RegisterMessageType<SnowBatch>();
        api.Event.SaveGameLoaded += Load;
        api.Event.DidBreakBlock += Broken;
        api.Event.DidPlaceBlock += Placed;
    }
    void Broken(IServerPlayer player,int oldId,BlockSelection selection) => Flow?.Disturb(selection?.Position);
    void Placed(IServerPlayer player,int oldId,BlockSelection selection,ItemStack stack) => Flow?.Disturb(selection?.Position);
    void Load()
    {
        const string key="atlasLooseSnow";
        SnowOptions opt;
        try
        {
            opt=server.LoadModConfig<SnowOptions>("atlas-snow.json");
            if (opt==null) server.StoreModConfig(opt=new SnowOptions(),"atlas-snow.json");
        }
        catch (Exception e) { server.Logger.Warning("[atlasphysics] Snow disabled. "+e.Message); return; }
        var cfg=server.World.Config;
        if (!cfg.HasAttribute(key)) cfg.SetBool(key,server.WorldManager.SaveGame.IsNew);
        if (!(opt.Enabled ?? cfg.GetBool(key)) || !cfg.GetBool("allowFallingBlocks",true)) return;
        Flow=new Avalanche(server.World,opt.TickBudgetMs);
        tick=server.Event.RegisterGameTickListener(dt=>{
            Flow.Tick(dt);
            SnowBatch.Send(channel,server.World,Flow.Travel);
        },33);
    }
    public override void Dispose()
    {
        if (Flow!=null) server.Event.UnregisterGameTickListener(tick);
        if (server!=null)
        {
            server.Event.SaveGameLoaded-=Load;
            server.Event.DidPlaceBlock-=Placed;
            server.Event.DidBreakBlock-=Broken;
        }
        Flow=null;
        view?.Dispose();
        view=null;
    }
}

/// <summary>Discrete loose-snow flow. Snow always lives in the terrain, never in a transient
/// entity. Losing the scheduling queue at shutdown only loses momentum, never snow.</summary>
public sealed class Avalanche
{
    readonly record struct Cell(int X,int Y,int Z);
    readonly record struct Wave(Cell At,int Dx,int Dz,double Speed,int Depth);
    readonly PriorityQueue<Wave,double> active=new();
    readonly HashSet<Cell> resting=new();
    readonly Dictionary<Cell,Wave> moving=new();
    readonly Dictionary<long,Cell> feet=new();
    readonly IWorldAccessor world;
    readonly IBlockAccessor ba;
    readonly int[] snow=new int[9];
    readonly BlockPos p=new(0);
    readonly double budget;
    double clock,footClock;
    static readonly (int x,int z)[] dirs={(1,0),(-1,0),(0,1),(0,-1)};
    internal readonly List<SnowTravel> Travel=new(SnowBatch.Limit);
    public int Pending => active.Count;
    public int Transfers { get; private set; }
    public Avalanche(IWorldAccessor world,double budgetMs)
    {
        this.world=world;
        ba=world.BlockAccessor;
        budget=double.IsFinite(budgetMs)?M.Clamp(budgetMs,.05,3):.5;
        for(int i=1;i<=8;i++)
        {
            snow[i]=world.GetBlock(new AssetLocation("game",i==8?"snowblock":"snowlayer-"+i))?.Id ?? 0;
            if(snow[i]==0) throw new InvalidOperationException("Missing vanilla snow variant "+i);
        }
    }

    // SLF Voellmy-Salm resistance, 2011 table, tiny unchannelled flow, below 1000m,
    // 10-year column. Representative reference parameters, not a site calibration.
    // For constant slope integrate d(v²)/ds = 2g(sin θ − μcos θ − v²/(ξ h)).
    public static double SpeedSquared(double initial,double fall,double depth)
    {
        const double mu=.33, xi=1250;
        double ds=M.Sqrt(1+fall*fall);
        double terminal=xi*depth*(fall-mu)/ds;
        return terminal+(initial*initial-terminal)*M.Exp(-2*Air.Gravity*ds/(xi*depth));
    }

    public void Disturb(BlockPos pos)
    {
        if (pos==null || pos.dimension!=0) return;
        Wake(new(pos.X,pos.Y,pos.Z));
        Wake(new(pos.X,pos.Y+1,pos.Z));
        Neighbours(new(pos.X,pos.Y,pos.Z));
    }
    void Neighbours(Cell c,double? at=null)
    {
        foreach(var (dx,dz) in dirs)
            for(int dy=-1;dy<=2;dy++) Wake(new(c.X+dx,c.Y+dy,c.Z+dz),at);
    }
    void Wake(Cell c,double? at=null)
    {
        if (active.Count>=8192 || resting.Contains(c) || moving.ContainsKey(c) || Read(c,snowOnly:true)<=0) return;
        resting.Add(c);
        active.Enqueue(new(c,0,0,0,0),at ?? clock);
    }
    // -3 no supporting face, -2 protected/unavailable, -1 solid top, 0 air, 1..8 snow eighths.
    int Read(Cell c,bool snowOnly=false)
    {
        if(c.Y<=0 || c.Y>=ba.MapSizeY || c.X<0 || c.Z<0 || c.X>=ba.MapSizeX || c.Z>=ba.MapSizeZ) return -2;
        p.Set(c.X,c.Y,c.Z);
        if (ba.GetChunkAtBlockPos(p)==null) return -2;
        var b=ba.GetBlock(p,BlockLayersAccess.Solid);
        // Most wake candidates are rock or air. Only actual snow can enter the queue.
        if (snowOnly && (b.Id==0 || b.BlockMaterial!=EnumBlockMaterial.Snow)) return -2;
        if (ba.GetBlock(p,BlockLayersAccess.Fluid).Id!=0) return -2;
        if (b.Id==0 || b.BlockMaterial==EnumBlockMaterial.Snow)
        {
            if (world.Claims?.Get(p) is {Length:>0} || ba.GetBlockEntity(p)!=null) return -2;
            int n=Array.IndexOf(snow,b.Id);
            if (n>=0) return n;
        }
        // Unknown snow variants also require a solid upper face to support a deposit.
        return b.SideSolid[BlockFacing.UP.Index] ? -1 : -3;
    }
    bool Supported(Cell c) => Read(c with { Y=c.Y-1 }) is 8 or -1;

    bool Find(Cell from,int dx,int dz,out Cell to,out int n)
    {
        to=new(from.X+dx,from.Y,from.Z+dz);
        n=Read(to);
        if(n<0) return false;
        if(n==8) { to=to with { Y=to.Y+1 }; n=Read(to); return n is >=0 and <8; }
        // Within this search only, the cell below is the next candidate. Reuse its
        // classification, including the supporting face. Never cache across a write.
        for(int drop=0;drop<=24;drop++)
        {
            var below=to with {Y=to.Y-1};
            int b=Read(below);
            if(b is 8 or -1) return true;
            if(b<0 || n>0) return false;
            to=below;
            n=b;
        }
        return false;
    }
    public void Tick(float dt)
    {
        Travel.Clear();
        clock+=dt;
        // Only watch changed foot cells. No scan of mountain chunks or idle snow fields.
        if ((footClock-=dt)<=0)
        {
            footClock=.2;
            var players=world.AllOnlinePlayers;
            if (feet.Count>players.Length+16) feet.Clear();
            foreach(var player in players)
            {
                if(player.Entity?.Pos is not {Dimension:0} pos || player.WorldData.CurrentGameMode==EnumGameMode.Spectator) continue;
                var cell=new Cell((int)M.Floor(pos.X),(int)M.Floor(pos.Y),(int)M.Floor(pos.Z));
                long id=player.Entity.EntityId;
                if(feet.TryGetValue(id,out var old) && old==cell) continue;
                feet[id]=cell;
                Wake(cell); Wake(cell with {Y=cell.Y-1});
            }
        }
        if (active.Count==0) return;
        long start=Stopwatch.GetTimestamp();
        for(int i=0;i<SnowBatch.Limit && active.TryPeek(out _,out double due) && due<=clock;i++)
        {
            var w=active.Dequeue();
            if(w.Speed==0)
            {
                if(!resting.Remove(w.At) || moving.ContainsKey(w.At)) continue;
            }
            else if(!moving.TryGetValue(w.At,out var latest) || latest!=w) continue;
            else moving.Remove(w.At);
            // Run this event at its physical due time even if the previous tick
            // exhausted the server budget. A time slice must not reorder a slide.
            Move(w,due);
            if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>=budget) break;
        }
    }
    void Move(Wave wave,double due)
    {
        var src=wave.At;
        int depth=Read(src);
        if(depth<=0 || Read(src with {Y=src.Y+1})!=0 || !Supported(src)) return;
        double best=0,drop=0,initial=0;
        int x=0,z=0,baseDepth=0,amount=0;
        Cell dest=default;
        foreach(var (dx,dz) in dirs)
        {
            if(!Find(src,dx,dz,out Cell to,out int n)) continue;
            int take=M.Min(depth,8-n);
            // Change of centre of mass of the transferred layer. A flat empty
            // neighbour gives no energy. Only an existing wave can run out onto it.
            double fall=src.Y-to.Y+(depth-take-n)/8d;
            double v=wave.Depth==depth && wave.Dx==dx && wave.Dz==dz ? wave.Speed : 0;
            if(v==0 && fall<=M.Tan(M.PI/6)) continue;
            double v2=SpeedSquared(v,fall,take/8d);
            if(v2<=best) continue;
            (best,drop,x,z,baseDepth,amount,dest,initial)=(v2,fall,dx,dz,n,take,to,v);
        }
        if(best<=0) return;
        var from=new BlockPos(src.X,src.Y,src.Z,0);
        var toPos=new BlockPos(dest.X,dest.Y,dest.Z,0);
        if(Read(src)!=depth || Read(dest)!=baseDepth || !Supported(dest)) return;
        ba.SetBlock(snow[depth-amount],from,BlockLayersAccess.Solid);
        ba.SetBlock(snow[baseDepth+amount],toPos,BlockLayersAccess.Solid);
        Transfers++;
        // Inelastic entrainment of stationary snow. Momentum, not speed, is conserved.
        double speed=M.Sqrt(best)*amount/(amount+baseDepth);
        double time=2*M.Sqrt(1+drop*drop)/(M.Sqrt(best)+initial);
        var waveOut=new Wave(dest,x,z,speed,baseDepth+amount);
        moving[dest]=waveOut;
        active.Enqueue(waveOut,due+time);
        Neighbours(src,due);
        if(depth>amount) Wake(src,due);
        Travel.Add(new SnowTravel {
            X=src.X, Y=src.Y, Z=src.Z, Dx=x, Dy=dest.Y-src.Y, Dz=z,
            Amount=amount, Depth=depth, Bed=baseDepth, Seconds=(float)time, EntrySpeed=(float)initial
        });
    }
}
