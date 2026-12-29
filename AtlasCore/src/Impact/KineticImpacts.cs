using System;
using AtlasCore.Api;
using AtlasCore.Flight;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using AtlasCore.Snow;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using M=System.Math;

namespace AtlasCore.Impact;

/// <summary>Server-only contact resolution. Clients cannot submit impact reports.</summary>
public sealed partial class KineticImpacts : ModSystem, IForceProvider
{
    public const string Endpoint = "atlasphysics.impact.v1";
    public string ProviderId=>"atlasphysics.kinetic";
    ICoreServerAPI api;
    IAtlasPhysicsApi physics;
    IBlockAccessor blocks;
    SnowSystem snow;
    ModSystemBlockReinforcement reinforcement;
    long listener;
    bool heavy;
    bool ExternalBuildings=>heavy && api.World.Config.GetBool("heavyWorldBuildings");
    const string OwnerTag="atlasImpactOrigin";
    internal static bool MayHarm(ICoreServerAPI server,Entity target,IServerPlayer owner)
    {
        if(target.Pos.Dimension!=0 || server.World.Claims?.Get(target.Pos.AsBlockPos) is {Length:>0})return false;
        if(target is EntityPlayer player)
            return owner!=null && server.Server.Config.AllowPvP && owner.HasPrivilege(Privilege.attackplayers)
                && player.Player?.WorldData.CurrentGameMode==EnumGameMode.Survival;
        return owner==null || owner.HasPrivilege(Privilege.attackcreatures);
    }
    internal static bool CanCrush(ICoreServerAPI server,SubGridBody body,Entity target,out IServerPlayer owner)
    {
        owner=null;
        if(!body.Tags.TryGetValue(OwnerTag,out string uid))return true;
        var system=server.ModLoader.GetModSystem<KineticImpacts>();
        return system?.endpoint!=null && system.Shooter(uid==""?null:uid,out owner) && MayHarm(server,target,owner);
    }
    Func<Vec3d,Vec3d,Vec3d,double,double,BlockPos,Vec3d,string,double> endpoint;

    public override bool ShouldLoad(EnumAppSide side)=>side==EnumAppSide.Server;
    public override void StartServerSide(ICoreServerAPI server)
    {
        if(AtlasPhysicsModSystem.Rests(server)) return;
        api=server;
        api.Event.SaveGameLoaded+=StartWorld;
    }
    void StartWorld()
    {
        // Nothing that stands in an old world breaks because the mod was updated. Whoever runs the server switches it on there.
        var cfg=api.World.Config;
        if(!cfg.HasAttribute("atlasKineticImpacts")) cfg.SetBool("atlasKineticImpacts",api.WorldManager.SaveGame.IsNew);
        if(!cfg.GetAsBool("atlasKineticImpacts")) return;          // set by hand it may be a text
        physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        blocks=api.World.BlockAccessor;
        reinforcement=api.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
        snow=api.ModLoader.GetModSystem<SnowSystem>();
        heavy=api.ModLoader.IsModEnabled("heavyworld");
        api.ObjectCache[Endpoint]=endpoint=Sweep;
        api.ObjectCache[ContactEndpoint]=contact=Resolve;
        probeTerrain=new Terrain(blocks);
        physics.RegisterForceProvider(this);
        listener=api.Event.RegisterGameTickListener(Process,33);
    }
    public override void Dispose()
    {
        if(api==null)return;
        api.Event.SaveGameLoaded-=StartWorld;
        if(endpoint!=null)
        {
            if(api.ObjectCache.TryGetValue(Endpoint,out var e) && ReferenceEquals(e,endpoint))
                api.ObjectCache.Remove(Endpoint);
            if(api.ObjectCache.TryGetValue(ContactEndpoint,out var c) && ReferenceEquals(c,contact))
                api.ObjectCache.Remove(ContactEndpoint);
            contact=null;
            physics.UnregisterForceProvider(ProviderId);
            api.Event.UnregisterGameTickListener(listener);
        }
        queue.Clear();
        fragments.Clear();
        endpoint=null;
        api=null;
    }

    // Diagnostics count completed actions, never predicted contacts.
    public long Broken {get;private set;}
    public long Detached {get;private set;}
    public long Disturbances {get;private set;}
    public long Injuries {get;private set;}
    public long BodyHits {get;private set;}
    public int Pending=>queue.Count;

    static bool Valid(Vec3d v)=>v!=null && double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
    bool Shooter(string uid,out IServerPlayer owner)
    {
        owner=null;
        if(uid==null)return true; // a server-owned physics source
        owner=api.World.PlayerByUid(uid) as IServerPlayer;
        return owner?.ConnectionState==EnumClientState.Playing && owner.Entity?.Pos.Dimension==0;
    }
    bool Open(BlockPos p,IServerPlayer owner)
    {
        if(p==null || p.dimension!=0 || p.Y<=0 || p.Y>=blocks.MapSizeY ||
            p.X<0 || p.X>=blocks.MapSizeX || p.Z<0 || p.Z>=blocks.MapSizeZ ||
            blocks.GetChunkAtBlockPos(p)==null || blocks.GetBlockEntity(p)!=null ||
            blocks.GetBlock(p,BlockLayersAccess.Fluid).Id!=0 ||
            api.World.Claims?.Get(p) is {Length:>0} || reinforcement?.GetReinforcment(p)!=null) return false;
        return owner==null || api.World.Claims.TestAccess(owner,p,EnumBlockAccessFlags.BuildOrBreak)==EnumWorldAccessResponse.Granted;
    }

    /// <summary>Use on the server main thread for a short, terrain-clipped segment.
    /// Supply the owning block and its outward unit normal on terrain contact only.
    /// Returns the fraction of an earlier living hit or -1 to keep the supplied endpoint.</summary>
    public double Sweep(Vec3d from,Vec3d to,Vec3d velocity,double kg,double radius,BlockPos cell,Vec3d normal,string shooterUid)
    {
        var f=First(from,to,velocity,kg,radius,cell,normal,shooterUid,out var owner);
        if(f==-1 && cell!=null)BreakSurface(cell,velocity,kg,normal,owner,false);
        return f>=0?f:-1;
    }

    // Reject invalid sweeps before applying any creature or block response.
    double First(Vec3d from,Vec3d to,Vec3d velocity,double kg,double radius,BlockPos cell,Vec3d normal,
        string shooterUid,out IServerPlayer owner)
    {
        owner=null;
        if(endpoint==null || !Valid(from) || !Valid(to) || !Valid(velocity) ||
            !(kg>0) || !double.IsFinite(kg) || !(radius>=0 && radius<=2) ||
            !double.IsFinite(kg*velocity.Dot(velocity)) || from.SquareDistanceTo(to)>128*128 ||
            !Shooter(shooterUid,out owner)) return -2;
        var d=to-from;
        if(d.Dot(velocity)<0 || (cell!=null && (cell.dimension!=0 || !Valid(normal) ||
           normal.Dot(normal)!=1 || M.Max(M.Abs(normal.X),M.Max(M.Abs(normal.Y),M.Abs(normal.Z)))!=1 ||
           to.SquareDistanceTo(cell.X+.5,cell.Y+.5,cell.Z+.5)>=(radius+2)*(radius+2)))) return -2;
        double reach=d.Length()*.5+radius+4;
        EntityAgent victim=null;
        double nearest=cell==null?double.PositiveInfinity:1;
        var mid=(from+to)*.5;
        api.World.GetEntitiesAround(mid,(float)reach,(float)reach,e=>{
            if(e is not EntityAgent {Alive:true} living || e.Pos.Dimension!=0 || e.CollisionBox is not { } box ||
                e is EntityPlayer player && player.Player?.WorldData.CurrentGameMode==EnumGameMode.Spectator)return false;
            double lo=0,hi=1;
            var p=e.Pos;
            if(Terrain.Clip(from.X-p.X,d.X,box.X1-radius,box.X2+radius,ref lo,ref hi) &&
               Terrain.Clip(from.Y-p.Y,d.Y,box.Y1-radius,box.Y2+radius,ref lo,ref hi) &&
               Terrain.Clip(from.Z-p.Z,d.Z,box.Z1-radius,box.Z2+radius,ref lo,ref hi) && lo<nearest)
            {nearest=lo;victim=living;}
            return false;
        });
        if(victim!=null)
        {
            Strike(victim,from,velocity,kg,owner);
            return nearest;
        }
        return -1;
    }

    void Strike(EntityAgent target,Vec3d start,Vec3d velocity,double mass,IServerPlayer owner)
    {
        bool player=target is EntityPlayer;
        if(!MayHarm(api,target,owner))return;
        double speed=velocity.Length();
        if(speed<=0)return;
        var axis=velocity*(1/speed);
        double closing=M.Min(speed,speed-target.Pos.Motion.Dot(axis)*60);
        double harm=Blows.Damage(closing,mass,player?80:M.Max(5,target.Properties.Weight));
        if(!double.IsFinite(harm) || harm<.25)return;
        if(target.ReceiveDamage(new DamageSource{
            Source=owner==null?EnumDamageSource.Block:EnumDamageSource.Player,SourceEntity=owner?.Entity,
            Type=EnumDamageType.Crushing,SourcePos=start
        },(float)M.Min(harm,float.MaxValue))) Injuries++;
    }
}
