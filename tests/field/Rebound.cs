using System;
using System.Diagnostics;
using System.Reflection;
using AtlasCore;
using AtlasCore.Flight;
using AtlasCore.Impact;
using AtlasCore.Physics;
using Vintagestory.API.MathTools;

public sealed partial class FieldChecks
{
    void Rebound()
    {
        Audio();
        var k=api.ModLoader.GetModSystem<KineticImpacts>();
        int granite=Id("rock-granite"),sand=Id("sand-granite"),gravel=Id("gravel-granite"),
            dirt=Id("soil-medium-none"),oak=Id("planks-oak-ud"),iron=Id("metalblock-new-plain-iron");
        var p=P(10,10,12);
        var up=new Vec3d(0,1,0);
        var hit=new Vec3d(p.X+.5,p.Y+1.5,p.Z+.5);
        const double kg=1413.717;
        (Vec3d v,double work,double damage,int count) Strike(int src,int bed,double speed,double slide=0,double prior=0)
        {
            ba.SetBlock(bed,p);
            var v=new Vec3d(slide,-speed,0);
            var r=k.Resolve(hit-v*.01,hit,v,kg,.5,p,up,null,src,prior);
            if(r.Target!=bed || r.Fraction!=-1)throw new Exception("contact rejected");
            double remaining=r.Exit==null ? 0 : .5*kg*r.Exit.Dot(r.Exit);
            double lost=.5*kg*v.Dot(v)-remaining;
            if(!double.IsFinite(lost+r.Work+r.Damage) || Math.Abs(lost-r.Work)>.0001 ||
                lost<0 || r.Damage<prior || r.Damage-prior>lost+.0001)
                throw new Exception("translation or source work does not balance");
            Log($"strike {api.World.GetBlock(src).Code.Path} on {api.World.GetBlock(bed).Code.Path} speed={speed} slide={slide} normal={r.Exit?.Y??0:F4} along={r.Exit?.X??0:F4} work={r.Work:F3} wear={r.Damage:F3} broken={r.Count}");
            return (r.Exit,r.Work,r.Damage,r.Count);
        }

        ba.SetBlock(granite,p.DownCopy());
        var slow=Strike(granite,granite,1);
        var fast=Strike(granite,granite,20.5);
        var grazing=Strike(granite,granite,1,20);
        var timber=Strike(oak,oak,4);
        var slab=Strike(granite,iron,5);
        var loose=Strike(granite,sand,20.5);
        var soil=Strike(granite,dirt,20.5);
        var stones=Strike(granite,gravel,20.5);
        var soft=Strike(granite,sand,2,5);
        var reverse=Strike(sand,granite,5);
        var cut=Strike(granite,sand,20.5,20);
        var arrested=Strike(granite,sand,20.5,3);
        Check(cut.count==1 && cut.v!=null && cut.v.Y==0 && Math.Abs(cut.v.X-(20-20.5*2/3))<1e-8 &&
            arrested.count==1 && arrested.v==null,"a broken sand cell arrests only the slip within its friction impulse");
        var through=Strike(granite,sand,32);
        var worn=Strike(granite,granite,4,0,100000);
        var fresh=Strike(granite,granite,4);
        Check(slow.v?.Y is >.82 and <.84 && fast.v?.Y is >0 and <10 &&
            fast.v.Y/20.5<slow.v.Y,"granite returns less energy at high speed");
        Check(grazing.v!=null && grazing.v.Y==slow.v.Y && grazing.v.X is >0 and <20,
            "only the closing speed drives rebound");
        Check(timber.v?.Y is >1.5 and <1.8 && slab.v?.Y is >0 and <5,
            "wood and mixed solid contacts use limited recovery");
        Check(loose.v==null && soil.v==null && stones.v==null && loose.count==1 &&
            ba.GetBlock(p.DownCopy()).Id==granite,"deep loose contacts arrest the stone");
        Check(reverse.v==null,"reversing the loose partner cannot create a bounce");
        Check(worn.v?.Y<fresh.v?.Y && worn.v.Y>0,"accumulated wear limits return");
        Check(soft.v!=null && soft.v.Y==0 && soft.v.X is >0 and <5,"slip survives a grazing hit");
        Check(through.v?.Y is <0 and >-10 && through.count==1,
            "a faster stone crosses a finite sand layer with residual motion");
        var second=Strike(granite,sand,-through.v.Y,0,through.damage);
        var back=Strike(granite,granite,-through.v.Y,0,through.damage);
        Check(second.v==null && second.count==0 && back.v?.Y>0 && back.v.Y< -through.v.Y,
            "another sand layer captures motion while an exposed hard bed can return energy");
        var terminal=Strike(granite,sand,2,.25);
        Check(terminal.v==null && terminal.work>kg*2,"captured lateral energy is accounted for");
        var model=typeof(KineticImpacts).Assembly.GetType("AtlasCore.Impact.ImpactResponse");
        var residual=model.GetMethod("Residual",BindingFlags.Static|BindingFlags.NonPublic)
            .CreateDelegate<Func<double,double,double,double,double,double>>();
        // With E0=4, m=2, b=1, k=4 the exact solution is E=4(1-z) until rest.
        Check(Math.Abs(residual(4,2,1,4,.5)-2)<1e-10 && residual(4,2,1,4,1.2)==0 &&
            Math.Abs(residual(4,2,0,4,1)-2)<1e-10 && residual(4,2,1,4,0)==4,
            "granular work matches analytic depths and zero drag");
        Slide(sand,granite,soft.v.X);
        var velocity=new Vec3d(0,-4,0);
        var start=hit.AddCopy(0,.04,0);
        foreach(int id in new[]{granite,sand})
        {
            ba.SetBlock(id,p);
            const int n=2000;
            var samples=new double[5];
            long bytes=0;
            for(int pass=-1;pass<samples.Length;pass++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread(),t=Stopwatch.GetTimestamp();
                for(int i=0;i<n;i++)
                {
                    var r=k.Resolve(start,hit,velocity,kg,.5,p,up,null,granite,0);
                    if(r.Target!=id || r.Count!=0)throw new Exception("benchmark changed the surface");
                }
                if(pass<0)continue;
                samples[pass]=Stopwatch.GetElapsedTime(t).TotalMicroseconds/n;
                bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            Array.Sort(samples);
            Log($"timing {api.World.GetBlock(id).Code.Path} median_us={samples[2]:F3} bytes={bytes/(n*samples.Length)}");
        }
        var sim=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        double Drop(int x,int bed)
        {
            var floor=P(x,10,24);
            ba.SetBlock(bed,floor);
            ba.SetBlock(granite,floor.UpCopy());
            var body=sim.Assemble("ground contact",new[]{floor.UpCopy()});
            body.LinearVelocity=new Vec3d(0,-5,0);
            long hits=k.BodyHits;
            k.ApplyForces(body,1d/30,api);
            double y=body.LinearVelocity.Y;
            if(k.BodyHits!=hits+1 || !sim.RemoveBody(body.Id))throw new Exception("missing live body contact");
            return y;
        }
        double stoneUp=Drop(10,granite),sandUp=Drop(16,sand);
        Check(stoneUp is >0 and <5 && Math.Abs(sandUp)<1e-8,"an assembled stone rebounds on granite and stops on sand");
        // Hit each pair at its centre line, with no spin or surface slip.
        // The relative speed ratio must be independent of which body is first.
        var both=typeof(KineticImpacts).GetMethod("Both",BindingFlags.Instance|BindingFlags.NonPublic)
            .CreateDelegate<Func<SubGridBody,SubGridBody,Vec3d,Vec3d,(int,int,int),int,int,int,bool>>(k);
        double Pair(int top,int bottom)
        {
            var floor=P(24,10,24);
            ba.SetBlock(bottom,floor);
            ba.SetBlock(top,floor.UpCopy());
            var a=(SubGridBody)sim.Assemble("upper",new[]{floor.UpCopy()});
            var b=(SubGridBody)sim.Assemble("lower",new[]{floor});
            var point=(a.Position+b.Position)*.5;
            a.LinearVelocity=new(0,-3,0);
            b.LinearVelocity=new(0,2,0);
            double momentum=2*b.Moves-3*a.Moves;
            if(!both(a,b,point,up,(0,0,0),0,0,0) ||
               Math.Abs(momentum-a.Moves*a.LinearVelocity.Y-b.Moves*b.LinearVelocity.Y)>1e-6)
                throw new Exception("pair impulse does not balance");
            double ratio=(a.LinearVelocity.Y-b.LinearVelocity.Y)/5;
            if(!sim.RemoveBody(a.Id) || !sim.RemoveBody(b.Id))throw new Exception("pair reset");
            return ratio;
        }
        double metal=Pair(iron,granite);
        Check(metal is >0 and <1 && Math.Abs(metal-Pair(granite,iron))<1e-8,
            "solid pair rebound is symmetric and conserves momentum");
        Check(Math.Abs(Pair(granite,sand))<1e-8 && Math.Abs(Pair(sand,granite))<1e-8,
            "loose pair does not separate with elastic energy in either order");
        Done();
    }

    void Slide(int sand,int rock,double speed)
    {
        var ball=new Projectile(1413.717,.5,0);
        var air=new Atmosphere(default,15,0);
        var terrain=new Terrain(ba){IgnoreTangencies=true};
        var origin=P(10,10,-10);
        for(int i=-1;i<=7;i++)ba.SetBlock(sand,origin.AddCopy(i,0,0));
        var initial=new State(new(origin.X+.5,origin.Y+1.5,origin.Z+.5),new(speed,0,0));
        var s=initial;
        bool advanced=true;
        for(int i=0;i<60 && s.Velocity.X>0;i++)
        {
            var old=s;
            if(ball.Step(ref s,air,terrain)!=End.Flying || s.Time<=old.Time ||
                s.Velocity.X>=old.Velocity.X || s.Position.Y!=initial.Position.Y)advanced=false;
        }
        Check(advanced && s.Velocity.Length==0 &&
            Math.Abs(s.Position.X-initial.Position.X-speed*speed/(2*9.81*2/3))<1e-6,
            "surface skid advances to the friction stopping distance without another bounce");
        var wall=origin.AddCopy(2,1,0);
        ba.SetBlock(rock,wall);
        s=initial;
        End end=End.Flying;
        for(int i=0;i<40 && end==End.Flying;i++)end=ball.Step(ref s,air,terrain);
        Check(end==End.Impact && terrain.HitCell.Equals(wall) && s.Velocity.X>0 &&
            Math.Abs(s.Position.X-wall.X+.5)<1e-7,"a sliding stone still hits the next obstacle");
        var display=new Terrain(ba){IgnoreTangencies=true};
        typeof(Terrain).GetProperty("SupportOnly",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(display,true);
        var replay=initial with {Position=s.Position,Velocity=new(speed,0,0)};
        Check(ball.Step(ref replay,air,display)==End.Flying && replay.Position.X>s.Position.X &&
            replay.Position.Y==s.Position.Y && replay.Velocity.X<speed,
            "visual support follows the floor through a stale client wall");
        ba.SetBlock(0,wall);
        for(int i=-1;i<=7;i++)ba.SetBlock(0,origin.AddCopy(i,0,0));
        s=initial;
        Check(ball.Step(ref s,air,terrain)==End.Flying && s.Velocity.Y<0,
            "removed support immediately restores free fall");
    }
}
