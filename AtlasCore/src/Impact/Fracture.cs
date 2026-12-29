using System;
using System.Collections.Generic;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using M=System.Math;

namespace AtlasCore.Impact;

public sealed partial class KineticImpacts
{
    // These are limits on terrain operations, not multipliers on the available work.
    const int ChannelLimit=12, QueueLimit=32, ComponentLimit=72;
    readonly record struct Debris(BlockPos Seed,int Id,string Owner,double Mass,Vec3d Drift,double Kick=0);
    readonly Queue<Debris> queue=new();
    int changes,probes;

    static bool Structural(Block b)=>b.BlockMaterial is EnumBlockMaterial.Wood or EnumBlockMaterial.Brick or
        EnumBlockMaterial.Glass or EnumBlockMaterial.Ceramic ||
        b.BlockMaterial==EnumBlockMaterial.Stone && b.FirstCodePart() is "cobblestone" or "stonebrick" or "ashlar";
    static bool Timber(Block b)=>b.FirstCodePart()=="log" && b.BlockMaterial==EnumBlockMaterial.Wood;
    static bool CanFracture(Block b)=>b?.Code?.Domain=="game" && b.Resistance>0 && b.EntityClass==null &&
        (Structural(b) || b.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or
            EnumBlockMaterial.Sand or EnumBlockMaterial.Ice or EnumBlockMaterial.Leaves ||
            b.FirstCodePart() is "rock" or "crackedrock" or "ore");

    // Charge work for each solid cell. Energy parallel to the surface cannot drill into it.
    // A gap ends the channel. Residual energy does not jump to a second building.
    double BreakSurface(BlockPos hit,Vec3d v,double kg,Vec3d outward,IServerPlayer owner,bool body)
    {
        double closing=-v.Dot(outward);
        if(!(closing>0))return 0;
        double work=.5*kg*closing*closing, spent=0;
        if(!double.IsFinite(work) || work<2000)return 0;
        var p=hit.Copy();
        int dx=-(int)outward.X,dy=-(int)outward.Y,dz=-(int)outward.Z;
        bool detached=false;
        for(int i=0;i<(body?1:ChannelLimit) && changes<48;i++)
        {
            if(!Open(p,owner))break;
            var block=blocks.GetBlock(p,BlockLayersAccess.Solid);
            if(block.Id==0)break;
            var boxes=block.GetCollisionBoxes(blocks,p);
            if(boxes is not {Length:>0})break;
            double resistance=Matter.ImpactEnergy(block,Weights.Of(block,boxes));
            if(!(resistance>0 && work-spent>=resistance))break;
            if(block.BlockMaterial==EnumBlockMaterial.Snow)
            {
                if(snow?.Flow!=null)
                {
                    snow.Flow.Disturb(p);
                    Disturbances++;
                    spent+=resistance;
                    changes++;
                }
                break;
            }
            if(!CanFracture(block))break;
            changes++;
            blocks.BreakBlock(p.Copy(),null,0);
            if(blocks.GetBlock(p,BlockLayersAccess.Solid).Id!=0)break;
            spent+=resistance;
            Broken++;
            snow?.Flow?.Disturb(p);
            detached|=Structural(block);
            p.Add(dx,dy,dz);
        }
        // Queue at most one free assembly per blow and transfer the unused normal
        // momentum only once. Live bodies keep their remaining momentum themselves.
        if(detached && !ExternalBuildings && queue.Count<QueueLimit)
        {
            var seed=hit.UpCopy();
            if(Open(seed,owner) && !(heavy && api.World.Config.GetBool("heavyWorldTrees") && Timber(blocks.GetBlock(seed))))
            {
                var above=blocks.GetBlock(seed);
                if(Structural(above))
                {
                    double speed=body?0:M.Sqrt(2*M.Max(0,work-spent)/kg);
                    queue.Enqueue(new(seed,above.Id,owner?.PlayerUID,kg,outward*(-speed)));
                }
            }
        }
        return spent;
    }

    void Process(float dt)
    {
        // Rotate the first eligible body if the probe budget was exhausted.
        skip=eligible>0 && probes>=256?(skip+served)%eligible:0;
        eligible=served=changes=probes=0;
        if(fragments.Count>0)FlushFragments();
        if(queue.TryDequeue(out var job)) Detach(job);
    }
    readonly List<BlockPos> section=new(ComponentLimit);
    readonly HashSet<(int X,int Y,int Z)> visited=new();
    readonly Queue<BlockPos> frontier=new();
    void Detach(Debris job)
    {
        if(!Shooter(job.Owner,out var owner) || !Open(job.Seed,owner))return;
        var first=blocks.GetBlock(job.Seed);
        if(first.Id!=job.Id)return;
        bool tree=Timber(first);
        // Structural traversal also handles player-placed log posts. Only
        // a grown trunk with more wood above the cut gets a fall sound.
        bool grown=tree && first.Attributes?["treeFellingGroupCode"].Exists==true;
        bool trunk=false;
        // Reserve the bounded scratch collections once, even on repeated impacts.
        var component=section;
        component.Clear();
        visited.Clear();
        frontier.Clear();
        // Open requires dimension zero. Only queued positions need to outlive
        // one probe. Keep the visited keys independent of the mutable cursor.
        var seen=visited; seen.Add((job.Seed.X,job.Seed.Y,job.Seed.Z));
        var q=new BlockPos(0);
        var todo=frontier;
        todo.Enqueue(job.Seed);
        while(todo.TryDequeue(out var p))
        {
            if(component.Count>=ComponentLimit)return;
            var b=blocks.GetBlock(p);
            if(!CanFracture(b))return;
            component.Add(p);
            if(grown && !trunk && p.Y>job.Seed.Y && Timber(b) &&
                b.Attributes?["treeFellingGroupCode"].Exists==true)trunk=true;
            bool leaf=b.BlockMaterial==EnumBlockMaterial.Leaves;
            foreach(var face in BlockFacing.ALLFACES)
            {
                q.Set(p.X+face.Normali.X,p.Y+face.Normali.Y,p.Z+face.Normali.Z);
                var key=(q.X,q.Y,q.Z);
                if(!seen.Add(key))continue;
                if(q.Y<=0 || q.Y>=blocks.MapSizeY || blocks.GetChunkAtBlockPos(q)==null)return;
                var other=blocks.GetBlock(q,BlockLayersAccess.Solid);
                if(other.Id==0 || other.BlockMaterial==EnumBlockMaterial.Snow)continue;
                if(tree && other.BlockMaterial==EnumBlockMaterial.Leaves){todo.Enqueue(q.Copy());continue;}
                if(leaf) { if(Timber(other))return; seen.Remove(key); continue; }
                if(Structural(other)) { todo.Enqueue(q.Copy());continue; }
                if(other.GetCollisionBoxes(blocks,q.Copy()) is {Length:>0})return;
            }
        }
        // Most supported structures fail the cheap connectivity test. Reserve
        // claim, reinforcement and entity lookups for real detachment candidates.
        foreach(var p in component)if(!Open(p,owner))return;
        var fragment=physics.Assemble("impact debris",component,new Dictionary<string,string>{{"atlasLoose","1"},{OwnerTag,job.Owner??""}});
        if(fragment==null)return;
        Detached+=component.Count;
        if(trunk)TreeLanding.Arm(api,fragment);
        if(trunk && api.ObjectCache.TryGetValue(TreeFallAudio.Key,out var value) &&
           value is System.Func<Vec3d,int,int> play)
        {
            try { play(new Vec3d(job.Seed.X+.5,job.Seed.Y,job.Seed.Z+.5),component.Count); }
            catch(Exception e) { api.Logger.Warning("[atlasphysics] Tree sound callback failed. {0}",e.Message); }
        }
        if(job.Kick>0)
        {
            // A transmitted impulse is limited by both the lost momentum and the
            // work already reserved for debris. Never reuse outgoing shot energy.
            var impulse=job.Drift;
            double length=impulse.Length();
            if(length>0)fragment.AddImpulse(impulse*M.Min(1,M.Sqrt(2*fragment.Mass*job.Kick)/length));
            return;
        }
        // Completely inelastic capture at the new centre of mass (v1 only).
        fragment.AddImpulse(job.Drift*(job.Mass*fragment.Mass/(job.Mass+fragment.Mass)));
    }
}
