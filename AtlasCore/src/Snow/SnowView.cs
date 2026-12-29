using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using M=System.Math;

namespace AtlasCore.Snow;

/// <summary>Short-lived surfaces between the server's discrete deposits. Never edits a block.</summary>
internal sealed class SnowView : IRenderer
{
    const int MaxSheets=256;
    const int Rows=8, Columns=6;
    const int Vertices=(Rows+1)*(Columns+1), Indices=6*Rows*Columns;
    readonly record struct Sheet(SnowTravel Step, long Born, float Phase);
    readonly ICoreClientAPI api;
    readonly SnowAudio audio;
    readonly List<Sheet> active=new(MaxSheets);
    readonly float[] model=Mat4f.Create();
    readonly bool[] normalMask=new bool[4], positionMask=new bool[4];
    MeshData mesh;
    MeshRef buffer;
    TextureAtlasPosition snow;
    long lastSpray;
    double available;
    bool disposed;
    public double RenderOrder => .52;
    public int RenderRange => SnowBatch.Range;

    public SnowView(ICoreClientAPI api)
    {
        this.api=api;
        audio=new SnowAudio(api);
        api.Event.RegisterRenderer(this,EnumRenderStage.Opaque,"atlas-loose-snow");
        api.Event.RegisterRenderer(this,EnumRenderStage.AfterOIT,"atlas-powder");
    }

    public void Receive(SnowBatch packet)
    {
        if (disposed || packet?.Steps is not {Count:>0 and <=SnowBatch.Limit} ||
            api.World.Player?.Entity?.Pos is not {Dimension:0} p) return;
        long now=api.ElapsedMilliseconds;
        // A burst can add at most 48 particles, refilling at 480 per second per client.
        available=M.Min(48,available+M.Max(0,now-lastSpray)*.48);
        lastSpray=now;
        foreach (var step in packet.Steps)
        {
            if (!step.Valid || !step.Near(p.X,p.Y,p.Z)) continue;
            audio.Track(now,step);
            if (active.Count==MaxSheets) continue;
            float phase=(float)((step.X*17L+step.Z*37L+step.Y*7L)%101*.0622);
            active.Add(new Sheet(step,now,phase));
            if (available>=2) Spray(step);
        }
    }

    void Spray(SnowTravel s)
    {
        // Rendering only. Fine grains are ejected at the lip and drift with local wind.
        double height=s.Amount/8d;
        float speed=(float)M.Min(12,s.ExitSpeed);
        int count=(int)M.Min(available,M.Ceiling(2+height*speed*3));
        available-=count;
        double x=s.X+.5+s.Dx*.48, z=s.Z+.5+s.Dz*.48;
        double rx=s.Dx==0?.46:.12, rz=s.Dz==0?.46:.12;
        float vx=.30f*speed*s.Dx, vz=.30f*speed*s.Dz;
        var particles=new SimpleParticleProperties(count,count,ColorUtil.ToRgba(212,230,241,255),
            new Vec3d(x-rx,s.Top-height*.35,z-rz),new Vec3d(x+rx,s.Top+.08,z+rz),
            new Vec3f(vx-.65f,-.45f,vz-.65f),new Vec3f(vx+.65f,.45f+.18f*speed,vz+.65f),
            .8f,.39f,.55f,1.25f,EnumParticleModel.Quad) {
                OpacityEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,-240),
                SizeEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,.9f),
                WindAffectednes=.16f, ShouldDieInLiquid=true
            };
        api.World.SpawnParticles(particles);
    }

    static double Smooth(double x)
    {
        x=M.Clamp(x,0,1);
        return x*x*(3-2*x);
    }

    // The top recedes across the source, bends over the lip and spreads onto the new bed.
    // An irregular free edge and ripples move with the material rather than the world grid.
    void Build(Sheet sheet, double time, Vec3d eye)
    {
        var s=sheet.Step;
        double progress=s.Progress(time);
        double crest=M.Sin(M.PI*time);
        double depth=s.Amount/8d;
        double settled=Smooth((time-.70)/.30);
        double width=.53+.20*crest;
        double ox=s.X+.5-eye.X, oy=s.Top-eye.Y, oz=s.Z+.5-eye.Z;
        int first=mesh.VerticesCount;
        for (int row=0;row<=Rows;row++)
        {
            double a=(double)row/Rows;
            double longitudinal=Smooth(4*a)*Smooth(4*(1-a));
            for (int col=0;col<=Columns;col++)
            {
                double b=(double)col/Columns;
                double cross=2*b-1;
                double edge=longitudinal*(1-cross*cross*cross*cross);
                double wave=M.Sin(11*b+sheet.Phase+3*a)*M.Cos(6*a+sheet.Phase-time*5);
                double along=progress+(a-.5)*(1.07+.32*crest)+(.12*wave+.09*M.Sin(sheet.Phase))*crest;
                double lateral=cross*(width+.05*wave)+.045*wave*crest;
                double q=M.Clamp((along-.46)/.63,0,1);
                double down=Smooth(q);
                double y=oy-s.Fall*down;
                // Close the rim against the underlying snow.
                y+=depth*(edge-1)+edge*crest*(.09+.17*wave)+.018;
                if (s.Dy< -2)
                {
                    // On a cliff the sheet leaves the edge as a compact falling clump.
                    along=.5+.5*progress+(a-.5)*.55;
                    y=oy-s.Fall*progress+depth*(edge-1)+(.5-a)*crest*.45;
                }
                double slope=s.Dy< -2 ? crest*.8 : s.Fall*6*q*(1-q)/.63;
                double across=depth*4*cross*cross*cross/width;
                // Bring the trailing edge over the lip, then sink the entire surface
                // just inside the deposit. Leaving the rear at source height pops on expiry.
                along+=settled*(1+.84*(a-.5)-along);
                lateral+=settled*(.46*cross-lateral);
                y+=settled*(oy-s.Fall-.012-y);
                slope*=1-settled;
                across*=1-settled;
                double inv=1/M.Sqrt(1+slope*slope+across*across);
                int normal=VertexFlags.PackNormal(inv*(s.Dx*slope+s.Dz*across),inv,inv*(s.Dz*slope-s.Dx*across));
                mesh.AddVertexWithFlags((float)(ox+s.Dx*along+s.Dz*lateral),(float)y,
                    (float)(oz+s.Dz*along-s.Dx*lateral),
                    snow.x1+(snow.x2-snow.x1)*(.04f+.92f*(float)a),
                    snow.y1+(snow.y2-snow.y1)*(.04f+.92f*(float)b),-1,normal);
                if (col==0 || row==0) continue;
                int d=first+row*(Columns+1)+col;
                int c=d-1, b0=d-Columns-1, a0=b0-1;
                mesh.AddIndex(a0); mesh.AddIndex(c); mesh.AddIndex(d);
                mesh.AddIndex(a0); mesh.AddIndex(d); mesh.AddIndex(b0);
            }
        }
    }

    // A small, soft-edged fan in the camera plane. Transparency stays out of the
    // opaque terrain pass. A little suspended powder outlives the faster core.
    const double Trail=.50;
    void Powder(Sheet sheet, double age, Vec3d eye, float[] view)
    {
        var s=sheet.Step;
        double u=age/(s.Seconds+Trail);
        double lift=M.Sin(M.PI*u);
        double drive=M.Min(1,s.ExitSpeed/6);
        double density=M.Min(1,s.Amount/4d)*(.4+.6*drive);
        double t=M.Min(1,age/s.Seconds);
        double path=s.Progress(t);
        double along=.43+.73*path+.17*u;
        double across=.34*M.Sin(sheet.Phase+u);
        double down=s.Dy< -2 ? path : Smooth((along-.46)/.68);
        double x=s.X+.5-eye.X+s.Dx*along+s.Dz*across;
        double y=s.Top-eye.Y-s.Fall*down+.12+lift*(.33+.42*drive);
        double z=s.Z+.5-eye.Z+s.Dz*along-s.Dx*across;
        double size=(.40+.60*lift+.24*u)*(.84+.24*drive+.10*M.Cos(sheet.Phase));
        // Dissolve before the eye enters the cloud, including in first person.
        double opacity=lift*density*Smooth((x*x+y*y+z*z-.5)/3);
        if (opacity<.01) return;
        int start=mesh.VerticesCount;
        const int sides=10;
        for (int ring=0;ring<=3;ring++)
        {
            double radius=ring/3d;
            double alpha=opacity*(ring switch {0=>142,1=>93,2=>34,_=>0});
            for (int k=0;k<(ring==0 ? 1 : sides);k++)
            {
                double angle=k*(2*M.PI/sides);
                double r=radius*(1+.10*M.Sin(sheet.Phase+angle*3+u*4));
                double h=r*M.Cos(angle), v=r*M.Sin(angle);
                mesh.AddVertexWithFlags((float)(x+size*(h*view[0]+v*view[1])),
                    (float)(y+size*(h*view[4]+v*view[5])),
                    (float)(z+size*(h*view[8]+v*view[9])),
                    (float)(snow.x1+(snow.x2-snow.x1)*(.5+h*.4)),
                    (float)(snow.y1+(snow.y2-snow.y1)*(.5+v*.4)),
                    ColorUtil.ToRgba((int)alpha,246,250,255),VertexFlags.PackNormal(0,1,0));
                if (ring==0) continue;
                int a=start+1+(ring-1)*sides+k;
                int b=k==sides-1 ? a-sides+1 : a+1;
                mesh.AddIndex(ring==1 ? start : a-sides); mesh.AddIndex(a); mesh.AddIndex(b);
                if (ring>1)
                {
                    mesh.AddIndex(a-sides); mesh.AddIndex(b); mesh.AddIndex(b-sides);
                }
            }
        }
    }

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        if (disposed || active.Count==0) return;
        var entity=api.World.Player?.Entity;
        if (entity?.Pos is not {Dimension:0}) { active.Clear(); return; }
        var eye=entity.CameraPos;
        long now=api.ElapsedMilliseconds;
        if (snow==null)
            api.BlockTextureAtlas.GetOrInsertTexture(new AssetLocation("game:block/liquid/snow/normal1"),out _,out snow);
        bool powder=stage==EnumRenderStage.AfterOIT;
        var view=api.Render.CameraMatrixOriginf;
        if (snow==null) { active.Clear(); return; }
        mesh??=new MeshData(MaxSheets*Vertices,MaxSheets*Indices,false,true,true,true) {
            XyzStatic=false,UvStatic=false,RgbaStatic=false,FlagsStatic=false,IndicesStatic=false
        };
        mesh.Clear();
        for (int i=active.Count-1;i>=0;i--)
        {
            var item=active[i];
            var s=item.Step;
            double age=(now-item.Born)/1000d;
            if (age<0 || age>=s.Seconds+Trail || !s.Near(eye.X,eye.Y,eye.Z))
            {
                active[i]=active[^1];
                active.RemoveAt(active.Count-1);
                continue;
            }
            if (powder) Powder(item,age,eye,view);
            else if (age<s.Seconds) Build(item,age/s.Seconds,eye);
        }
        if (mesh.VerticesCount==0) return;
        var render=api.Render;
        if (buffer==null || buffer.Disposed)
        {
            // Reserve the worst case once. UpdateMesh sets the live index count on each draw.
            int nv=mesh.VerticesCount, ni=mesh.IndicesCount;
            mesh.VerticesCount=MaxSheets*Vertices; mesh.IndicesCount=MaxSheets*Indices;
            buffer=render.UploadMesh(mesh);
            mesh.VerticesCount=nv; mesh.IndicesCount=ni;
        }
        render.UpdateMesh(buffer,mesh);
        var at=active[0].Step;
        bool wasCulling=GL.IsEnabled(EnableCap.CullFace);
        bool wasWriting=powder && GL.GetBoolean(GetPName.DepthWritemask);
        bool wasBlending=powder && GL.IsEnabled(EnableCap.Blend);
        if (powder)
        {
            GL.GetBoolean(GetIndexedPName.ColorWritemask,2,normalMask);
            GL.GetBoolean(GetIndexedPName.ColorWritemask,3,positionMask);
        }
        var shader=render.PreparedStandardShader(at.X,at.Y+1,at.Z);
        if (wasCulling) render.GlDisableCullFace();
        try
        {
            if (powder)
            {
                // Standard writes normals and positions for ambient occlusion even at
                // nearly zero alpha. Leave the solid terrain's samples underneath.
                GL.ColorMask(2,false,false,false,false);
                GL.ColorMask(3,false,false,false,false);
                if (wasWriting) render.GLDepthMask(false);
                if (!wasBlending) render.GlToggleBlend(true);
            }
            shader.Tex2D=snow.atlasTextureId;
            shader.ViewMatrix=render.CameraMatrixOriginf;
            shader.ProjectionMatrix=render.CurrentProjectionMatrix;
            shader.ModelMatrix=model;
            render.RenderMesh(buffer);
        }
        finally
        {
            shader.Stop();
            if (powder)
            {
                GL.ColorMask(2,normalMask[0],normalMask[1],normalMask[2],normalMask[3]);
                GL.ColorMask(3,positionMask[0],positionMask[1],positionMask[2],positionMask[3]);
                if (wasWriting) render.GLDepthMask(true);
                if (!wasBlending) render.GlToggleBlend(false);
            }
            if (wasCulling) render.GlEnableCullFace();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        api.Event.UnregisterRenderer(this,EnumRenderStage.Opaque);
        api.Event.UnregisterRenderer(this,EnumRenderStage.AfterOIT);
        audio.Dispose();
        buffer?.Dispose();
        active.Clear();
    }
}
