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
        return Both(a,b,point,normal,ca,x,y,z);
    }

    // Ground samples are shared corners. Bias toward the material side of
    // each face and only accept real adjacent cells at an integer boundary.
    static (int X,int Y,int Z)? Touch(SubGridBody body,V3 r,V3 inward)
    {
        var q=body.Turn.In(r+inward*.001)+Rope.Of(body.LocalCenterOfMass);
        int x=(int)M.Floor(q.X+1e-7),y=(int)M.Floor(q.Y+1e-7),z=(int)M.Floor(q.Z+1e-7);
        for(int i=x;i>=M.Floor(q.X-1e-7);i--)
            for(int j=y;j>=M.Floor(q.Y-1e-7);j--)
                for(int k=z;k>=M.Floor(q.Z-1e-7);k--)
                    if(body.Map.HasHard(i,j,k))return (i,j,k);
        return null;
    }

    internal void PredictedPair(SubGridBody a,SubGridBody b,V3 r,V3 n,(int X,int Y,int Z) cb,V3 centre)
    {
        if(contact==null || a.IsAnchored || a.Axle!=null)return;
        if(Touch(a,r,n) is not { } ca)return;
        Both(a,b,Rope.Of(centre),Rope.Of(n),ca,cb.X,cb.Y,cb.Z);
    }

    bool Both(SubGridBody a,SubGridBody b,Vec3d point,Vec3d normal,(int X,int Y,int Z) ca,int x,int y,int z)
    {
        if((a.Position-b.Position).Dot(normal)<=0)return false;
        var u=a.VelocityAt(point)-b.VelocityAt(point);
        double closing=-u.Dot(normal);
        if(!(closing>0))return false;
        double mass=1/(a.GiveAt(point,normal)+b.GiveAt(point,normal));
        double energy=.5*mass*closing*closing;
        if(!(energy>=2000 && double.IsFinite(energy)))return false;
        var left=api.World.GetBlock(a.BlockIdAt(ca.X,ca.Y,ca.Z));
        var right=api.World.GetBlock(b.BlockIdAt(x,y,z));
        if(left?.Code==null || right?.Code==null || left.Id==0 || right.Id==0)return false;
        double costA=Matter.ImpactEnergy(left,Matter.Density(left)),costB=Matter.ImpactEnergy(right,Matter.Density(right));
        if(!(costA>0 && costB>0))return false;
        double returned=ImpactResponse.Returned(left,right,closing,costA,costB);
        double e=M.Sqrt(returned);
        double impulse=(1+e)*mass*closing;
        var push=normal*impulse;
        a.AddImpulse(push,point);
        b.AddImpulse(push*(-1),point);
        u=a.VelocityAt(point)-b.VelocityAt(point);
        var slip=u-normal*u.Dot(normal);
        if(slip.Length()>1e-8)
        {
            var t=slip*(1/slip.Length());
            double jt=M.Min(ImpactResponse.Friction(left,right)*impulse,slip.Length()/(a.GiveAt(point,t)+b.GiveAt(point,t)));
            a.AddImpulse(t*(-jt),point);
            b.AddImpulse(t*jt,point);
        }
        PairHits++;
        // Both bodies are intact at contact. Wear may queue a later removal.
        double lost=energy*(1-returned);
        BodySound(a,b,left,right.Id,point,lost,false);
        a.Tags.TryGetValue(OwnerTag,out var ownerA);
        b.Tags.TryGetValue(OwnerTag,out var ownerB);
        if(ownerA=="")ownerA=null;
        if(ownerB=="")ownerB=null;
        if(!Shooter(ownerA,out var first) || !Shooter(ownerB,out var second) ||
           !Open(point.AsBlockPos,first) || second!=null && !Open(point.AsBlockPos,second))return true;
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
