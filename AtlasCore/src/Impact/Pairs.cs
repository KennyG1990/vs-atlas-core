using AtlasCore.Math;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using M=System.Math;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    public long PairHits {get;private set;}

    // Reuse the overlap already found by BodyContacts. The normal points from
    // the contacted voxel of b towards a. No new all-pairs search is needed.
    internal bool Pair(SubGridBody a,SubGridBody b,V3 at,V3 local,(int X,int Y,int Z) ca)
    {
        if(contact==null || b.IsAnchored || b.Axle!=null || a.IsAnchored || a.Axle!=null)return false;
        int x=(int)M.Floor(local.X),y=(int)M.Floor(local.Y),z=(int)M.Floor(local.Z);
        var point=new Vec3d(at.X,at.Y,at.Z);
        var u=a.VelocityAt(point)-b.VelocityAt(point);
        // Retrace the point along relative motion to its entry face. The
        // nearest face may be the side of a plank parallel to both vessels.
        var relative=b.DirectionToLocal(u);
        static double Entry(double f,double v)=>v>1e-8?f/v:v< -1e-8?(f-1)/v:double.PositiveInfinity;
        double dx=Entry(local.X-x,relative.X),dy=Entry(local.Y-y,relative.Y),dz=Entry(local.Z-z,relative.Z);
        if(!double.IsFinite(M.Min(dx,M.Min(dy,dz))))return false;
        var normal=b.DirectionToWorld(dx<=dy && dx<=dz?new Vec3d(-M.Sign(relative.X),0,0):
            dy<=dz?new Vec3d(0,-M.Sign(relative.Y),0):new Vec3d(0,0,-M.Sign(relative.Z)));
        if((a.Position-b.Position).Dot(normal)<=0)return false;
        double closing=-u.Dot(normal);
        if(!(closing>0))return false;
        double mass=1/(a.GiveAt(point,normal)+b.GiveAt(point,normal));
        double energy=.5*mass*closing*closing;
        if(!(energy>=2000 && double.IsFinite(energy)))return false;
        var left=api.World.GetBlock(a.BlockIdAt(ca.X,ca.Y,ca.Z));
        var right=api.World.GetBlock(b.BlockIdAt(x,y,z));
        if(left?.Code==null || right?.Code==null || left.Id==0 || right.Id==0)return false;
        double e=M.Min(Restitution(left,right,closing),Restitution(right,left,closing));
        double impulse=(1+e)*mass*closing;
        var push=normal*impulse;
        a.AddImpulse(push,point);
        b.AddImpulse(push*(-1),point);
        u=a.VelocityAt(point)-b.VelocityAt(point);
        var slip=u-normal*u.Dot(normal);
        if(slip.Length()>1e-8)
        {
            var t=slip*(1/slip.Length());
            double jt=M.Min(Friction(left,right)*impulse,slip.Length()/(a.GiveAt(point,t)+b.GiveAt(point,t)));
            a.AddImpulse(t*(-jt),point);
            b.AddImpulse(t*jt,point);
        }
        PairHits++;
        a.Tags.TryGetValue(OwnerTag,out var ownerA);
        b.Tags.TryGetValue(OwnerTag,out var ownerB);
        if(ownerA=="")ownerA=null;
        if(ownerB=="")ownerB=null;
        if(!Shooter(ownerA,out var first) || !Shooter(ownerB,out var second) ||
           !Open(point.AsBlockPos,first) || second!=null && !Open(point.AsBlockPos,second))return true;
        double costA=Matter.ImpactEnergy(left,Matter.Density(left)),costB=Matter.ImpactEnergy(right,Matter.Density(right));
        double lost=energy*(1-e*e);
        if(!(costA>0 && costB>0))return true;
        Wear(a,ca,left,costA,lost*costB/(costA+costB),ownerB);
        Wear(b,(x,y,z),right,costB,lost*costA/(costA+costB),ownerA);
        return true;
    }

    void Wear(SubGridBody body,(int X,int Y,int Z) c,Block material,double strength,double work,string causedBy)
    {
        if(!Plain(material) || !Removable(body))return;
        body.Tags.TryGetValue(OwnerTag,out var uid);
        if(!Shooter(uid==""?null:uid,out _))return;
        var state=offsets.GetOrCreateValue(body);
        if(state.Pending)return;
        var key=(c.X,c.Y,c.Z,material.Id);
        if(state.Cell!=key){state.Cell=key;state.Damage=0;}
        state.Damage+=work;
        double volume=Weights.Of(material,body.Boxes(c.X,c.Y,c.Z))/Matter.Density(material);
        if(state.Damage>=strength*M.Min(1,volume))Fractured(body,state,material,causedBy);
    }
}
