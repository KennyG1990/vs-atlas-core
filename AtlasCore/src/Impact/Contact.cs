using System;
using AtlasCore.Physics;
using AtlasCore.Flight;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    public const string ContactEndpoint="atlasphysics.impact.v2";
    Func<Vec3d,Vec3d,Vec3d,double,double,BlockPos,Vec3d,string,int,double,
        (double Fraction,Vec3d Exit,double Damage,int Target,int Count,double Work)> contact;
    public long Rebounds {get;private set;}

    public long Breaches {get;private set;}
    public long Shattered {get;private set;}

    // The projectile carries accumulated internal work in joules. A non-null
    // exit is permission to sweep again from this contact, never to skip a cell.
    public (double Fraction,Vec3d Exit,double Damage,int Target,int Count,double Work) Resolve(
        Vec3d from,Vec3d to,Vec3d velocity,double kg,double radius,BlockPos cell,Vec3d normal,
        string shooterUid,int materialId,double damage)
    {
        if(contact==null || !(kg>0 && radius>0 && damage>=0) || !double.IsFinite(damage+kg) ||
           materialId<=0 || materialId>=api.World.Blocks.Count)return (-2,null,damage,0,0,0);
        var source=api.World.GetBlock(materialId);
        if(source?.Code==null || source.Id!=materialId)return (-2,null,damage,0,0,0);
        double density=Matter.Density(source);
        double strength=Matter.ImpactEnergy(source,density);
        double capacity=strength*(kg/density);
        if(!(capacity>damage && double.IsFinite(capacity)))return (-2,null,damage,0,0,0);
        double fraction=First(from,to,velocity,kg,radius,cell,normal,shooterUid,out var owner);
        if(fraction!=-1 || cell==null || changes>=48 || !Open(cell,owner))
            return (fraction,null,damage,0,0,0);
        double closing=-velocity.Dot(normal);
        if(!(closing>0))return (-1,null,damage,0,0,0);
        var result=Surface(cell,to,velocity,kg,radius,normal,owner,damage,strength,capacity,closing,source);
        if(result.Exit is Vec3d exit)
        {
            // A free solid sphere spins up with inverse mass (1 + 5/2) / m.
            // A captured contact slides against the bed until its slip runs out.
            double outward=exit.Dot(normal);
            var slip=exit-normal*outward;
            double speed=slip.Length(),change=closing+outward;
            if(speed>0 && change>0)
            {
                double limit=outward==0 ? 1 : 2d/7;
                double loss=ImpactResponse.Friction(source,api.World.GetBlock(result.Target))*change/speed;
                result.Exit=loss>=1 && limit==1 ? null : exit-slip*M.Min(limit,loss);
            }
        }
        // Work in the v2 projectile contract is all translation removed, including
        // spin, captured slip and shattering. Bodies apply slip separately.
        if(result.Target>0)
        {
            var v=result.Exit;
            result.Work=.5*kg*M.Max(0,velocity.Dot(velocity)-(v==null?0:v.Dot(v)));
        }
        return result;
    }

    (double Fraction,Vec3d Exit,double Damage,int Target,int Count,double Work) Surface(BlockPos cell,
        Vec3d to,Vec3d velocity,double kg,double radius,Vec3d normal,IServerPlayer owner,double damage,
        double strength,double capacity,double closing,Block source)
    {
        var block=blocks.GetBlock(cell,BlockLayersAccess.Solid);
        var boxes=block.GetCollisionBoxes(blocks,cell);
        if(boxes is not {Length:>0})return (-1,null,damage,0,0,0);
        Vec3d Tangent()
        {
            double x=velocity.X+normal.X*closing,y=velocity.Y+normal.Y*closing,z=velocity.Z+normal.Z*closing;
            return x==0 && y==0 && z==0 ? null : new(x,y,z);
        }
        double normalEnergy=.5*kg*closing*closing;
        double targetMass=Weights.Of(block,boxes);
        double cost=Matter.ImpactEnergy(block,targetMass);
        if(!(cost>0 && targetMass>0))return (-1,null,damage,0,0,0);
        if(block.BlockMaterial==EnumBlockMaterial.Snow)
        {
            if(normalEnergy>=cost && snow?.Flow!=null)
            {
                snow.Flow.Disturb(cell);
                changes++;
                Disturbances++;
                // The wave owns the snow mass. Charge the work of crossing
                // this layer once, then sweep for the bed underneath it.
                double through=M.Sqrt(2*M.Max(0,normalEnergy-cost)/kg);
                Vec3d residual=through>0 ? velocity+normal*(closing-through) : null;
                return (-1,residual,damage,block.Id,0,cost);
            }
            return (-1,null,damage,0,0,0);
        }
        bool yielding=CanFracture(block);
        if(!yielding && block.BlockMaterial!=EnumBlockMaterial.Metal)return (-1,null,damage,0,0,0);

        // Game approximation: split crushing work in inverse proportion to
        // resistance. Stop charging the source when the contacting cell yields.
        double internalWork=M.Min(capacity-damage,M.Min(normalEnergy*cost/(strength+cost),cost*cost/strength));
        double returned=ImpactResponse.Returned(source,block,closing,strength,cost);
        if(!yielding || normalEnergy-internalWork<cost)
        {
            // For an intact collision the loss, including internal wear,
            // cannot exceed the non-recovered portion of the normal energy.
            if(internalWork<capacity-damage)internalWork=M.Min(internalWork,(1-returned)*normalEnergy);
        }
        damage+=internalWork;
        bool shattered=damage>=capacity-1e-8;
        if(shattered)Shattered++;
        double available=normalEnergy-internalWork;
        if(!yielding || available<cost || !BreakCell(cell))
        {
            if(shattered)return (-1,null,damage,block.Id,0,normalEnergy);
            // An intact surface can return some normal motion. The rebound
            // cannot consume work already charged to permanent deformation.
            double intact=M.Clamp(1-damage/capacity,0,1);
            double recovered=M.Min(normalEnergy*returned*intact,available);
            if(recovered<=kg*Air.Gravity*.004)
            {
                // No resolvable lift. A grazing contact can still slide.
                return (-1,Tangent(),damage,block.Id,0,normalEnergy);
            }
            Rebounds++;
            double rebound=M.Sqrt(2*recovered/kg);
            return (-1,velocity+normal*(closing+rebound),damage,block.Id,0,normalEnergy-recovered);
        }
        double work=cost;
        bool loose=SurfaceMotion.Loose(block.BlockMaterial);
        if(loose)
        {
            // The fracture cost and empirical drag both describe displacement.
            // Charge the larger requirement once, before spending on neighbours.
            double depth=0;
            foreach(var box in boxes)
            {
                if(box==null)continue;
                depth=M.Max(depth,normal.X!=0 ? box.X2-box.X1 :
                    normal.Y!=0 ? box.Y2-box.Y1 : box.Z2-box.Z1);
            }
            work=M.Max(cost,ImpactResponse.BedLoss(source,block,kg,radius,depth,available));
        }
        int count=1;
        var high=cell;
        // The pressure footprint is confined to the four face neighbours in
        // the struck plane. Use one shared, distance-attenuated allowance.
        double diameter2=4*radius*radius;
        double spread=M.Min(available-work,available*diameter2/(1+diameter2));
        if(spread>=2000)
        {
            Span<int> order=stackalloc int[4];
            Span<double> distance=stackalloc double[4];
            int n=0;
            for(int i=0;i<BlockFacing.ALLFACES.Length;i++)
            {
                var dir=BlockFacing.ALLFACES[i].Normali;
                if(dir.X*normal.X+dir.Y*normal.Y+dir.Z*normal.Z!=0)continue;
                double x=to.X-cell.X-.5-dir.X,y=to.Y-cell.Y-.5-dir.Y,z=to.Z-cell.Z-.5-dir.Z;
                double score=x*x+y*y+z*z;
                int j=n++;
                while(j>0 && distance[j-1]>score)
                {
                    order[j]=order[j-1];distance[j]=distance[j-1];j--;
                }
                order[j]=i;distance[j]=score;
            }
            for(int i=0;i<n && spread>=2000 && changes<48;i++)
            {
                var q=cell.AddCopy(BlockFacing.ALLFACES[order[i]]);
                if(!Open(q,owner))continue;
                var side=blocks.GetBlock(q,BlockLayersAccess.Solid);
                if(!CanFracture(side))continue;
                var shape=side.GetCollisionBoxes(blocks,q);
                if(shape is not {Length:>0})continue;
                double price=Matter.ImpactEnergy(side,Weights.Of(side,shape));
                if(!(price>0 && price<=spread) || !BreakCell(q))continue;
                spread-=price;
                work+=price;
                count++;
                if(q.Y>high.Y)high=q;
            }
        }
        // Estimate the momentum lost in fracture. Reserve its kinetic cost for
        // the target before solving the projectile's final normal velocity.
        double remaining=M.Max(0,available-work);
        double impulse=kg*(closing-M.Sqrt(2*remaining/kg));
        double kick=loose?0:M.Min(remaining*(kg/(kg+targetMass)),impulse*impulse/(2*targetMass));
        remaining-=kick;
        if(Structural(block))QueueSection(high.UpCopy(),owner,normal*(-impulse),kick);
        Vec3d exit=null;
        if(!shattered && (remaining>0 || loose) && blocks.GetBlock(cell,BlockLayersAccess.Solid).Id==0)
        {
            // Bed drag uses the normal budget only. Let the caller apply the
            // friction impulse to surviving slip even if a whole cell yielded.
            if(remaining==0)exit=Tangent();
            else
            {
                exit=velocity+normal*(closing-M.Sqrt(2*remaining/kg));
                Breaches++;
            }
        }
        return (-1,exit,damage,block.Id,count,work+kick+internalWork);
    }

    bool BreakCell(BlockPos p)
    {
        changes++;
        blocks.BreakBlock(p.Copy(),null,0);
        if(blocks.GetBlock(p,BlockLayersAccess.Solid).Id!=0)return false;
        Broken++;
        snow?.Flow?.Disturb(p);
        return true;
    }

    void QueueSection(BlockPos p,IServerPlayer owner,Vec3d impulse,double kick)
    {
        if(ExternalBuildings || queue.Count>=QueueLimit || !Open(p,owner))return;
        var b=blocks.GetBlock(p);
        if(!Structural(b) || (heavy && api.World.Config.GetBool("heavyWorldTrees") && Timber(b)))return;
        foreach(var job in queue)if(job.Seed.Equals(p))return;
        queue.Enqueue(new(p,b.Id,owner?.PlayerUID,0,impulse,kick));
    }
}
