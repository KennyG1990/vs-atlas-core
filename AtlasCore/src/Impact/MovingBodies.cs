using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Flight;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    sealed class Offset
    {
        public ImpactWindow Sounds;
        public uint Next;
        public bool Pending;
        public (int X,int Y,int Z,int Id) Cell;
        public double Damage;
        public string CausedBy;
    }
    readonly Queue<SubGridBody> fragments=new();
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<SubGridBody,Offset> offsets=new();
    Terrain probeTerrain;
    int eligible,served,skip;
    public long LostCells {get;private set;}

    // Only plain structural cells can be removed. Preserve containers, machinery,
    // ownership metadata and the last block of a registered vehicle.
    static bool Plain(Block b)=>b?.EntityClass==null && b?.Code!=null &&
        (b.Code.Domain=="game" && b.FirstCodePart() is "log" or "planks" or "rock" or "metalblock" or "stonebrick" or "cobblestone" ||
         b.Code.Domain=="horizonshulls" && b.FirstCodePart()=="planking");
    static bool Removable(SubGridBody body)=>!body.IsAnchored && body.Axle==null &&
        !body.Tags.ContainsKey("atlasClaimOwners") &&
        (body.BlockCount>1 || body.Tags.ContainsKey(OwnerTag) && body.Tags.ContainsKey("atlasLoose"));

    // Shape changes must happen outside the solver iteration. Recheck the
    // original cell, claim and ownership in case something changed since impact.
    void FlushFragments()
    {
        for(int i=0;i<4 && fragments.TryDequeue(out var body);i++)
        {
            var state=offsets.GetOrCreateValue(body);
            state.Pending=false;
            var c=state.Cell;
            state.Damage=0;
            body.Tags.TryGetValue(OwnerTag,out var uid);
            var position=body.LocalToWorld(new Vec3d(c.X+.5,c.Y+.5,c.Z+.5)).AsBlockPos;
            if(physics.GetBody(body.Id)!=body || !Removable(body) ||
               body.BlockIdAt(c.X,c.Y,c.Z)!=c.Id || !Shooter(uid==""?null:uid,out var owner) ||
               body.GetBlockEntityData(c.X,c.Y,c.Z)!=null ||
               !Open(position,owner) || !Shooter(state.CausedBy,out var cause) ||
               cause!=null && !Open(position,cause))continue;
            if(body.BlockCount==1?physics.RemoveBody(body.Id):body.SetBlock(c.X,c.Y,c.Z,"game:air"))LostCells++;
        }
    }

    void Fractured(SubGridBody body,Offset state,Block source,string cause=null)
    {
        if(state.Pending || !Removable(body) || !Plain(source) || fragments.Count>=QueueLimit)return;
        state.CausedBy=cause;
        state.Pending=true;
        fragments.Enqueue(body);
    }

    // An exposed cell at a rotating bow does not have the whole ship's mass.
    // GiveAt includes rotational inertia and the lever arm at the point of contact.
    public void ApplyForces(ISubGridBody grid,double dt,ICoreServerAPI server)
    {
        if(grid is not SubGridBody body || body.IsSleeping || body.IsAnchored ||
           body.Axle!=null || !(dt>0) || ExternalBuildings)return;
        double maxSpeed=body.LinearVelocity.Length()+body.AngularVelocity.Length()*body.BoundingRadius;
        if(.5*body.Moves*maxSpeed*maxSpeed<2000)return;
        if(eligible++<skip || changes>=48 || probes>=256)return;
        body.Tags.TryGetValue(OwnerTag,out var uid);
        if(!Shooter(uid==""?null:uid,out var owner))return;
        var state=offsets.GetOrCreateValue(body);
        if(state.Pending)return;
        served++;
        var cells=body.Map.Outer;
        int n=M.Min(256-probes,M.Min(32,cells.Length));
        if(n<=0)return;
        int start=(int)(state.Next++%(uint)cells.Length);
        var land=probeTerrain;
        land.IgnoreTangencies=true;
        double first=double.PositiveInfinity,radius=0;
        int selected=-1;
        BlockPos hit=null;
        Vec3d centre=null,normal=null,point=null;
        for(int i=0;i<n;i++)
        {
            int index=(start+(int)((long)i*cells.Length/n))%cells.Length;
            var c=cells[index];
            probes++;
            var boxes=body.Boxes(c.X,c.Y,c.Z);
            if(boxes.Length==0 || boxes[0] is not { } box)continue;
            var from=body.LocalToWorld(new Vec3d(c.X+(box.X1+box.X2)*.5,c.Y+(box.Y1+box.Y2)*.5,c.Z+(box.Z1+box.Z2)*.5));
            var velocity=body.VelocityAt(from);
            if(!(velocity.Dot(velocity)*body.Moves>=4000))continue;
            double r=.5*M.Min(1,M.Min(box.X2-box.X1,M.Min(box.Y2-box.Y1,box.Z2-box.Z1)));
            var a=new Vector(from.X,from.Y,from.Z);
            if(land.Trace(a,a+new Vector(velocity.X,velocity.Y,velocity.Z)*dt,r,out double f)!=End.Impact || f>=first)continue;
            var axis=new Vec3d(land.Normal.X,land.Normal.Y,land.Normal.Z);
            double speed=-velocity.Dot(axis);
            if(!(speed>0 && body.Moves*speed*speed>=4000))continue;
            first=f;selected=index;normal=axis;radius=r;
            hit=land.HitCell;centre=from+velocity*(dt*f);point=from-axis*r;
        }
        if(selected<0 || !Open(hit,owner))return;
        var cell=cells[selected];
        int id=body.BlockIdAt(cell.X,cell.Y,cell.Z);
        var source=server.World.GetBlock(id);
        if(source?.Code==null || id==0)return;
        var v=body.VelocityAt(point);
        double closing=-v.Dot(normal);
        double mass=1/body.GiveAt(point,normal);
        if(!(mass>0 && double.IsFinite(mass) && closing>0 && mass*closing*closing>=4000))return;
        double strength=Matter.ImpactEnergy(source,Matter.Density(source));
        double capacity=strength*M.Min(1,Weights.Of(source,body.Boxes(cell.X,cell.Y,cell.Z))/Matter.Density(source));
        if(!(capacity>0))return;
        var key=(cell.X,cell.Y,cell.Z,id);
        if(state.Cell!=key || state.Damage>=capacity){state.Cell=key;state.Damage=0;}
        var result=Surface(hit,centre,v,mass,radius,normal,owner,state.Damage,strength,capacity,closing,source);
        if(!(result.Work>0))return;
        state.Damage=result.Damage;
        if(state.Damage>=capacity-1e-8)Fractured(body,state,source);
        BodyHits++;
        var at=centre-normal*radius;
        if(!(normal.Y>.5 && closing>1 && TreeLanding.Strike(body,result.Target,at,result.Work,result.Count>0)))
            BodySound(body,null,source,result.Target,at,result.Work,result.Count>0);
        double after=result.Exit?.Dot(normal)??-M.Sqrt(M.Max(0,closing*closing-2*result.Work/mass));
        double impulse=mass*(closing+after);
        if(!(impulse>0))return;
        body.AddImpulse(normal*impulse,point);
        var slide=body.VelocityAt(point);
        var slip=slide-normal*slide.Dot(normal);
        double length=slip.Length();
        if(length<=1e-8)return;
        var tangent=slip*(1/length);
        double friction=ImpactResponse.Friction(source,server.World.GetBlock(result.Target));
        double rub=M.Min(friction*impulse,length/body.GiveAt(point,tangent));
        body.AddImpulse(tangent*(-rub),point);
    }
}
