using AtlasCore.Api;
using AtlasCore.Flight;
using AtlasCore.Physics;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    sealed class Offset { public uint Next; }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<SubGridBody,Offset> offsets=new();
    int eligible,served,skip;

    // The existing solver supplies the rebound and Blows owns living contacts for
    // moving assemblies. Test a bounded sample of solids before the ground solve.
    public void ApplyForces(ISubGridBody grid,double dt,ICoreServerAPI server)
    {
        if(grid is not SubGridBody body || body.IsSleeping || body.IsAnchored ||
           body.Axle!=null || !(dt>0) || ExternalBuildings)return;
        double maxSpeed=body.LinearVelocity.Length()+body.AngularVelocity.Length()*body.BoundingRadius;
        if(.5*body.Mass*maxSpeed*maxSpeed<2000)return;
        if(eligible++<skip || changes>=48 || probes>=256)return;
        body.Tags.TryGetValue(OwnerTag,out var uid);
        if(!Shooter(uid==""?null:uid,out var owner))return;
        served++;
        var cells=body.Solids();
        int n=M.Min(256-probes,M.Min(32,cells.Length));
        if(n<=0)return;
        var land=new Terrain(blocks);
        int start=(int)(offsets.GetOrCreateValue(body).Next++%(uint)cells.Length);
        for(int i=0;i<n;i++)
        {
            var c=cells[(start+(int)((long)i*cells.Length/n))%cells.Length];
            probes++;
            var boxes=body.Boxes(c.X,c.Y,c.Z);
            if(boxes.Length==0)continue;
            var box=boxes[0];
            if(box==null)continue;
            var from=body.LocalToWorld(new Vec3d(c.X+(box.X1+box.X2)*.5,c.Y+(box.Y1+box.Y2)*.5,c.Z+(box.Z1+box.Z2)*.5));
            var velocity=body.VelocityAt(from);
            double speed2=velocity.Dot(velocity);
            if(!(speed2>0))continue;
            double r=.5*M.Min(1,M.Min(box.X2-box.X1,M.Min(box.Y2-box.Y1,box.Z2-box.Z1)));
            var a=new Vector(from.X,from.Y,from.Z);
            if(land.Trace(a,a+new Vector(velocity.X,velocity.Y,velocity.Z)*dt,r,out _)!=End.Impact)continue;
            var normal=new Vec3d(land.Normal.X,land.Normal.Y,land.Normal.Z);
            // The linear contribution bounds how much work can be taken without
            // treating a long rotating arm as its whole mass at the tip.
            double along=-body.LinearVelocity.Dot(normal);
            double closing=-velocity.Dot(normal);
            if(!(along>0 && closing>0))continue;
            double m=body.Mass*M.Min(1,along*along/(closing*closing));
            double work=BreakSurface(land.HitCell,velocity,m,normal,owner,true);
            if(work<=0)continue;
            BodyHits++;
            double remaining=M.Sqrt(M.Max(0,along*along-2*work/body.Mass));
            body.LinearVelocity+=normal*(along-remaining);
            return;
        }
    }
}
