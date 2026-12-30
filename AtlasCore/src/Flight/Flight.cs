using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using M = System.Math;
#if FIELD_STANDALONE
using Trebuchet.Physics;
namespace Trebuchet.Flight;
#else
using AtlasCore.Physics;
namespace AtlasCore.Flight;
#endif

public readonly record struct Vector(double X, double Y, double Z)
{
    public static Vector operator +(Vector a, Vector b) => new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static Vector operator -(Vector a, Vector b) => new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static Vector operator *(Vector a, double t) => new(a.X*t,a.Y*t,a.Z*t);
    public double Length => M.Sqrt(X*X + Y*Y + Z*Z);
    public bool Finite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
}

public readonly record struct Atmosphere(Vector Wind, double Celsius, double SeaLevel)
{
#if FIELD_STANDALONE
    internal double Density(double y) => Air.Density(Celsius, y - SeaLevel);
#else
    internal AirHere Here { get; init; }
    internal double Density(double y) => Air.Density(Celsius, y - SeaLevel, Here);
#endif
    public static Atmosphere Sample(IWorldAccessor world, BlockPos at)
    {
        var w = world.BlockAccessor.GetWindSpeedAt(new Vec3d(at.X+.5,at.Y+.5,at.Z+.5));
        double t = world.BlockAccessor.GetClimateAt(at, EnumGetClimateMode.NowValues)?.Temperature ?? 15;
        return new(new(w.X*Air.StiffWind,w.Y*Air.StiffWind,w.Z*Air.StiffWind),t,world.SeaLevel)
#if !FIELD_STANDALONE
            { Here = AtlasCore.Api.AtlasAir.At(world, new Vec3d(at.X+.5,at.Y+.5,at.Z+.5)) }
#endif
            ;
    }
}

public enum End { Flying, Impact, Boundary, Timeout, Invalid }
public readonly record struct State(Vector Position, Vector Velocity, double Time = 0);
public readonly record struct Projectile(double Mass, double Radius, double Cd)
{
    public const double Dt = 1.0 / 30;
    public const int MaxSteps = 30 * 60;

    // Midpoint integration. Horizontal wind and temperature are a launch snapshot.
    // NASA Glenn, Drag of a Sphere. Cd is a material/flow approximation, not a speed setting.
    Vector Acc(Vector p, Vector v, Atmosphere air)
    {
        Vector relative = v - air.Wind;
        double rho = air.Density(p.Y);
        return relative * (-.5*rho*Cd*M.PI*Radius*Radius*relative.Length/Mass) + new Vector(0,-Air.Gravity,0);
    }

    public End Step(ref State s, Atmosphere air, Terrain terrain = null)
    {
        if (!(Mass > 0 && Radius > 0 && Radius <= 2 && Cd >= 0) ||
            !double.IsFinite(Mass+Radius+Cd+s.Time) || !s.Position.Finite || !s.Velocity.Finite) return End.Invalid;
        if (s.Time >= MaxSteps*Dt - 1e-8) return End.Timeout;
        var mid = s.Velocity + Acc(s.Position,s.Velocity,air)*(Dt*.5);
        var a = Acc(s.Position + s.Velocity*(Dt*.5),mid,air);
        Vector next = s.Position + mid*Dt;
        if (!next.Finite || !a.Finite) return End.Invalid;
        double f = 1;
        End stop = terrain == null ? End.Flying : terrain.Trace(s.Position,next,Radius,out f);
        // When a released shot has shed its normal motion, gravity attempts
        // to hit the same supporting face again at zero time. Advance at most
        // one supported step and sweep horizontally for other obstacles.
        if(stop==End.Impact && f<=1e-9 && terrain.IgnoreTangencies && terrain.Normal.Y==1 &&
           s.Velocity.Y==0 && s.Velocity.Length>0)
        {
            double speed=s.Velocity.Length;
            double decel=terrain.SkidFriction*Air.Gravity;
            double duration=M.Min(Dt,speed/decel);
            double distance=duration*(speed-.5*decel*duration);
            Vector direction=s.Velocity*(1/speed);
            stop=terrain.Trace(s.Position,s.Position+direction*distance,Radius,out f);
            double travel=distance*f;
            double exit=M.Sqrt(M.Max(0,speed*speed-2*decel*travel));
            if(f==1 && duration<Dt)exit=0;
            s=new(s.Position+direction*travel,direction*exit,s.Time+2*travel/(speed+exit));
            return stop;
        }
        s = new(s.Position + (next-s.Position)*f,s.Velocity + a*(Dt*f),s.Time + Dt*f);
        return stop;
    }

    public End Predict(State start, Atmosphere air, Terrain terrain, Action<State> sample, out State last)
    {
        last=start;
        sample?.Invoke(start);
        for (int i=0;i<MaxSteps;i++)
        {
            End end=Step(ref last,air,terrain);
            sample?.Invoke(last);
            if (end!=End.Flying) return end;
        }
        return End.Timeout;
    }
}

/// <summary>Sweep the centre through expanded block collision boxes. Conservative at corners.
/// Stops at unloaded map cells. Use one instance per simulation thread.</summary>
public sealed class Terrain(IBlockAccessor blocks)
{
    readonly BlockPos at = new(0);
    // Conservative broad phase for a planar sweep. Any occupied or unavailable cell
    // defers to the exact collision-box test. Never reuse across ticks or world edits.
    public bool EmptyPlane(BlockPos atPivot,int dx,int dz,int first,int last,int bottom,int top)
    {
        if(M.Abs((long)dx)+M.Abs((long)dz)!=1 || first>last || bottom>top ||
           first< -256 || last>256 || bottom< -256 || top>256 ||
           atPivot.dimension!=0 || atPivot.Y+bottom<=0 || atPivot.Y+top>=blocks.MapSizeY) return false;
        for(int i=first;i<=last;i++)
        {
            int x=atPivot.X+dx*i,z=atPivot.Z+dz*i;
            if (x<0 || x>=blocks.MapSizeX || z<0 || z>=blocks.MapSizeZ) return false;
            int y0=atPivot.Y+bottom-1; // fences extend above their own cell
            for(int y=y0;y<=atPivot.Y+top;y++)
            {
                at.Set(x,y,z);
                if((y==y0 || y%Vintagestory.API.Config.GlobalConstants.ChunkSize==0) && blocks.GetChunkAtBlockPos(at)==null) return false;
                if((i!=0 || y!=atPivot.Y) && blocks.GetBlock(at,BlockLayersAccess.Solid).Id!=0) return false;
            }
        }
        return true;
    }

    public static bool Clip(double origin,double delta,double low,double high,ref double lo,ref double hi)
    {
        if (M.Abs(delta)<1e-12) return origin >= low && origin <= high;
        double a=(low-origin)/delta, b=(high-origin)/delta;
        lo=M.Max(lo,M.Min(a,b)); hi=M.Min(hi,M.Max(a,b));
        return lo<=hi;
    }
    // The owner cell can be different from the projectile centre (snow and tall fences).
    // Only valid on Impact. Clearance and prediction never apply the result to the world.
    public BlockPos HitCell { get; private set; }
    public Vector Normal { get; private set; }
    internal double SkidFriction=>SurfaceMotion.Friction(blocks.GetBlock(HitCell,BlockLayersAccess.Solid).BlockMaterial);
    // A penetrating shot must be able to slide past an exactly tangent side
    // without registering the same zero-time hit in the adjacent row.
    public bool IgnoreTangencies { get; set; }
    // An authoritative breach may reach a renderer before the block update.
    // The renderer needs the floor only. The server still sweeps every face.
    internal bool SupportOnly { get; set; }
    // Released shots can compact a snow cell without deleting its mass.
    // Only ignore snow during this crossing. A rock or wall replacing the
    // cell still blocks the very next step, as does re-entry after leaving.
    System.Collections.Generic.List<BlockPos> packed;
    public void CrossSnow()
    {
        if(HitCell==null)return;
        packed??=new();
        if(packed.Count<48 && !packed.Contains(HitCell))packed.Add(HitCell.Copy());
    }
    static bool Grazes(double x,double v,double lo,double hi)=>
        (x<=lo+1e-9 && v<=0) || (x>=hi-1e-9 && v>=0);
    public End Trace(Vector start,Vector finish,double radius,out double fraction,BlockPos ignore=null)
    {
        fraction=1;
        HitCell=null;
        Normal=default;
        double bestDistance=double.PositiveInfinity;
        var d=finish-start;
        if (!start.Finite || !finish.Finite || !(radius>=0 && radius<=2) || d.Length>128 ||
            start.Length>100000000 || finish.Length>100000000)
        { fraction=0; return End.Invalid; }
        if(packed is {Count:>0})
        {
            for(int i=packed.Count-1;i>=0;i--)
            {
                var p=packed[i];
                if(M.Abs(start.X-p.X-.5)>.5+radius+1e-8 ||
                   M.Abs(start.Y-p.Y-.5)>.5+radius+1e-8 ||
                   M.Abs(start.Z-p.Z-.5)>.5+radius+1e-8)packed.RemoveAt(i);
            }
        }
        // Split long diagonal spans, so work grows with distance rather than bounding volume.
        if (d.Length>2)
        {
            Vector mid=start+d*.5;
            var a=Trace(start,mid,radius,out double f,ignore);
            if (a!=End.Flying) { fraction=f*.5; return a; }
            var b=Trace(mid,finish,radius,out f,ignore);
            fraction=.5+f*.5; return b;
        }
        End end=End.Flying;
        int xmax=(int)M.Floor(M.Max(start.X,finish.X)+radius);
        int ymax=(int)M.Floor(M.Max(start.Y,finish.Y)+radius);
        int zmax=(int)M.Floor(M.Max(start.Z,finish.Z)+radius);
        for(int x=(int)M.Floor(M.Min(start.X,finish.X)-radius);x<=xmax;++x)
        // Fence collision boxes can project above their owner cell.
        for(int y=(int)M.Floor(M.Min(start.Y,finish.Y)-radius)-1;y<=ymax;++y)
        for(int z=(int)M.Floor(M.Min(start.Z,finish.Z)-radius);z<=zmax;++z)
        {
            if (ignore!=null && ignore.X==x && ignore.Y==y && ignore.Z==z) continue;
            at.Set(x,y,z);
            bool outside=y<0 || y>=blocks.MapSizeY || x<0 || x>=blocks.MapSizeX || z<0 || z>=blocks.MapSizeZ ||
                         blocks.GetChunkAtBlockPos(at)==null;
            if (outside)
            {
                double low=0, high=fraction;
                if (Clip(start.X-x,d.X,-radius,1+radius,ref low,ref high) &&
                    Clip(start.Y-y,d.Y,-radius,1+radius,ref low,ref high) &&
                    Clip(start.Z-z,d.Z,-radius,1+radius,ref low,ref high))
                { end=End.Boundary; fraction=low; }
                continue;
            }
            var block=blocks.GetBlock(at,BlockLayersAccess.Solid);
            if (packed is {Count:>0} && block.BlockMaterial==EnumBlockMaterial.Snow && packed.Contains(at))continue;
            if (block.Id==0 || block.GetCollisionBoxes(blocks,at) is not { } boxes) continue;
            foreach(var box in boxes)
            {
                if(SupportOnly && M.Abs(start.Y-y-box.Y2-radius)>1e-9)continue;
                if(IgnoreTangencies && (Grazes(start.X-x,d.X,box.X1-radius,box.X2+radius) ||
                    Grazes(start.Y-y,d.Y,box.Y1-radius,box.Y2+radius) ||
                    Grazes(start.Z-z,d.Z,box.Z1-radius,box.Z2+radius))) continue;
                double low=0, high=fraction;
                if (Clip(start.X-x,d.X,box.X1-radius,box.X2+radius,ref low,ref high) &&
                    Clip(start.Y-y,d.Y,box.Y1-radius,box.Y2+radius,ref low,ref high) &&
                    Clip(start.Z-z,d.Z,box.Z1-radius,box.Z2+radius,ref low,ref high))
                {
                    if (end==End.Boundary && low>=fraction) continue;
                    var q=start+d*low;
                    double dx=q.X-x-(box.X1+box.X2)*.5,dy=q.Y-y-(box.Y1+box.Y2)*.5,dz=q.Z-z-(box.Z1+box.Z2)*.5;
                    double distance=dx*dx+dy*dy+dz*dz;
                    if (low==fraction && distance>=bestDistance) continue;
                    bestDistance=distance;
                    double sx=M.Abs(dx)-(box.X2-box.X1)*.5;
                    double sy=M.Abs(dy)-(box.Y2-box.Y1)*.5;
                    double sz=M.Abs(dz)-(box.Z2-box.Z1)*.5;
                    Normal=sy>=sx && sy>=sz ? new(0,M.Sign(dy),0) :
                        sx>=sz ? new(M.Sign(dx),0,0) : new(0,0,M.Sign(dz));
                    HitCell=at.Copy();
                    end=End.Impact; fraction=low;
                }
            }
        }
        return end;
    }
}
