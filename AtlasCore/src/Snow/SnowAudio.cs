using System;
using AtlasCore.Impact;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using M=System.Math;

namespace AtlasCore.Snow;

// One continuous soundscape for the moving snow audible to this listener.
// The client only receives committed transfers within SnowBatch.Range.
internal sealed class SnowEnvelope
{
    long last,updated,until;
    bool primed;
    double work,cx,cy,cz;
    internal bool Active { get; private set; }
    internal double X,Y,Z;
    internal float Gain;

    internal void Track(long now,SnowTravel step)
    {
        double e=step.Amount*.125*step.ExitSpeed*step.ExitSpeed;
        if (!(e>0) || !double.IsFinite(e)) return;
        if (!Active && (!primed || now-last>750))
        {
            work=0;
            until=now;
            updated=now;
            primed=true;
        }
        else Active=true;

        // Volume times speed squared is proportional to kinetic energy at
        // constant density. Smooth the centre over packets, even at low FPS.
        if (now>last) work*=M.Exp((last-now)/650d);
        work+=e;
        double share=e/work;
        cx+=(step.X+.5+step.Dx*.5-cx)*share;
        cy+=((step.Top+step.Landing)*.5-cy)*share;
        cz+=(step.Z+.5+step.Dz*.5-cz)*share;
        if (!Active) { X=cx; Y=cy; Z=cz; }
        last=now;
        until=M.Max(until,now+(long)(1000*step.Seconds));
    }

    internal void Advance(long now)
    {
        if (!Active) return;
        double dt=M.Clamp(now-updated,0,150);
        updated=now;
        long tail=now-until;
        if (tail>=2000) { Clear(); return; }
        double follow=1-M.Exp(-dt/250);
        X+=(cx-X)*follow; Y+=(cy-Y)*follow; Z+=(cz-Z)*follow;
        // Hold through sparse arrivals and in-flight sheets, then roll off
        // continuously. No scheduled re-attack at a sample boundary.
        double level=1-M.Exp(-M.Sqrt(work/230));
        double fade=M.Clamp(1-tail/1750d,0,1);
        double target=level*fade*fade;
        Gain+=(float)((target-Gain)*(1-M.Exp(-dt/(target>Gain?130:310))));
    }

    internal void Clear()
    {
        primed=Active=false;
        Gain=0;
        work=0;
    }
}

internal sealed class SnowAudio : IDisposable
{
    readonly ICoreClientAPI api;
    readonly SnowEnvelope envelope=new();
    readonly long tick;
    ILoadedSound loop;
    bool attempted;

    internal SnowAudio(ICoreClientAPI api)
    {
        this.api=api;
        tick=api.Event.RegisterGameTickListener(Update,33);
    }

    internal void Track(long now,SnowTravel step) => envelope.Track(now,step);

    void Update(float dt)
    {
        if (api.World.Player?.Entity?.Pos is not {Dimension:0}) envelope.Clear();
        envelope.Advance(api.ElapsedMilliseconds);
        if (!envelope.Active)
        {
            Stop();
            attempted=false;
            return;
        }

        float x=(float)envelope.X,y=(float)envelope.Y,z=(float)envelope.Z;
        try
        {
            if (!attempted)
            {
                attempted=true;
                int variant=Variations.Next(api,"avalanche");
                loop=api.World.LoadSound(new SoundParams {
                    Location=new AssetLocation("atlasphysics","sounds/avalanche/slide"+variant),
                    Position=new Vec3f(x,y,z),Range=SnowBatch.Range,
                    ShouldLoop=true,DisposeOnFinish=false,Volume=envelope.Gain
                });
                loop?.Start();
            }
            if (loop==null || loop.IsDisposed) return;
            loop.SetPosition(x,y,z);
            loop.SetVolume(envelope.Gain);
        }
        catch(Exception e)
        {
            Stop();
            api.Logger.Warning("[atlasphysics] Snow sound unavailable. {0}",e.Message);
        }
    }

    void Stop()
    {
        var sound=loop;
        loop=null;
        if (sound==null || sound.IsDisposed) return;
        try { sound.Stop(); }
        finally { sound.Dispose(); }
    }

    public void Dispose()
    {
        api.Event.UnregisterGameTickListener(tick);
        Stop();
    }
}
