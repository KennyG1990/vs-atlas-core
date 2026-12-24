using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    internal sealed class SubGridRenderer : IRenderer
    {
        const string DebugLinesCacheKey = "atlasphysics.debug.lines";
        const string HostWantDebugKey = "vs.debug.want";

        readonly ICoreClientAPI capi;
        readonly Dictionary<Guid, Drawn> meshCache = new();
        readonly List<double[]> debugLines = new();
        readonly float[] modelMat = Mat4f.Create(), rotMat = Mat4f.Create(), partMat = Mat4f.Create(), mvp = Mat4f.Create();
        LoadedTexture farDepth;

        public bool ClientDebugDraw { get; set; }
        public double RenderOrder => 0.45;
        public int RenderRange => 256;

        public SubGridRenderer(ICoreClientAPI capi) => this.capi = capi;

        sealed class Lamp : IPointLight { public Vec3f Color { get; init; } public Vec3d Pos { get; } = new(); public Vec3d Local; }

        sealed class Drawn : IDisposable
        {
            public long MeshVersion;
            public SubGridBody For;
            public MultiTextureMeshRef Mesh;
            public List<GridPart> Parts = new();
            public List<Lamp> Lamps = new();
            public readonly Dictionary<GridPart, Lamp> PartLamps = new();
            public ICoreClientAPI Capi;
            public void Dispose()
            {
                Mesh?.Dispose();
                foreach (var p in Parts) p.Ref?.Dispose();
                foreach (var l in Lamps) Capi.Render.RemovePointLight(l);
                foreach (var l in PartLamps.Values) Capi.Render.RemovePointLight(l);
            }
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (capi?.World?.Player?.Entity == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null) return;
            switch (stage)
            {
                case EnumRenderStage.Before: Prepare(reg, deltaTime); break;
                case EnumRenderStage.ShadowFar: case EnumRenderStage.ShadowNear: DrawShadows(reg); break;
                case EnumRenderStage.Opaque: DrawBodies(reg); break;
                case EnumRenderStage.AfterFinalComposition: PublishAndDrawWireframes(reg); break;
            }
        }

        void Prepare(SideRegistry reg, float dt)
        {
            PruneStaleMeshes(reg);
            foreach (var body in reg.Drawn)
            {
                if (body.BlockCount == 0 || !Near(body)) continue;
                var d = EnsureMesh(body);
                foreach (var l in d.Lamps) l.Pos.Set(body.LocalToWorld(l.Local));
                foreach (var p in d.Parts)
                {
                    p.Update?.Invoke(p, body, dt);
                    if (p.Light == null || p.LightAt == null) continue;
                    if (!d.PartLamps.TryGetValue(p, out var lamp)) { d.PartLamps[p] = lamp = new Lamp { Color = new Vec3f() }; capi.Render.AddPointLight(lamp); }
                    lamp.Color.Set(p.Light.X, p.Light.Y, p.Light.Z);
                    lamp.Pos.Set(body.LocalToWorld(p.LightAt));
                }
            }
        }

        bool Near(SubGridBody b)
        {
            double r = capi.World.Player.WorldData.DesiredViewDistance + b.BoundingRadius;
            return b.Position.SquareDistanceTo(capi.World.Player.Entity.CameraPos) < r * r;
        }

        void Place(SubGridBody body)
        {
            var cam = capi.World.Player.Entity.CameraPos; var com = body.LocalCenterOfMass; var pos = body.Position;
            body.RotationQuat.ToMat4f(rotMat);
            Mat4f.Identity(modelMat);
            Mat4f.Translate(modelMat, modelMat, (float)(pos.X - cam.X), (float)(pos.Y - cam.Y), (float)(pos.Z - cam.Z));
            Mat4f.Mul(modelMat, modelMat, rotMat);
            Mat4f.Translate(modelMat, modelMat, (float)-com.X, (float)-com.Y, (float)-com.Z);
        }

        static bool Ready(MultiTextureMeshRef m) => m is { Disposed: false, Initialized: true };

        void DrawBodies(SideRegistry reg)
        {
            if (reg.Bodies.IsEmpty && reg.Models.IsEmpty) return;
            var render = capi.Render;
            if (farDepth == null)
            {
                farDepth = new LoadedTexture(capi, 0, 1, 1);
                render.LoadOrUpdateTextureFromRgba(new[] { -1 }, false, 0, ref farDepth);      // the simpler LoadTextureFromRgba always answers 0
            }
            render.GlEnableCullFace();
            foreach (var body in reg.Drawn)
            {
                if (!meshCache.TryGetValue(body.Id, out var d) || !Near(body)) continue;
                Place(body);
                // Daylight as it is above the ship: what the ship itself shades is already in the mesh.
                var over = body.LocalToWorld(new Vec3d(body.LocalCenterOfMass.X, body.LocalMax.Y + .5, body.LocalCenterOfMass.Z));
                var prog = render.PreparedStandardShader((int)over.X, (int)System.Math.Clamp(over.Y, 1, capi.World.BlockAccessor.MapSizeY - 1), (int)over.Z);
                prog.ViewMatrix = render.CameraMatrixOriginf;
                prog.ProjectionMatrix = render.CurrentProjectionMatrix;
                prog.AlphaTest = .05f;
                // The game tints whatever lies behind the surface of its water. Inside a hull there is no water to look through.
                if (render.ShaderUniforms.CameraUnderwater < .5f) ((IShaderProgram)prog).BindTexture2D("liquidDepth", farDepth.TextureId, 11);
                if (Ready(d.Mesh))
                {
                    prog.ModelMatrix = modelMat;
                    render.RenderMultiTextureMesh(d.Mesh, "tex");
                }
                foreach (var p in d.Parts)
                {
                    if (p.Hidden || !Ready(p.Ref)) continue;
                    Mat4f.Mul(partMat, modelMat, p.Matrix);
                    prog.ModelMatrix = partMat;
                    prog.ExtraGlow = p.Glow;
                    if (p.TwoSided) render.GlDisableCullFace();
                    render.RenderMultiTextureMesh(p.Ref, "tex");
                    if (p.TwoSided) render.GlEnableCullFace();
                }
                prog.ExtraGlow = 0;
                prog.Stop();
            }
        }

        void DrawShadows(SideRegistry reg)
        {
            if (meshCache.Count == 0) return;
            var render = capi.Render;
            var before = render.CurrentActiveShader;
            before?.Stop();
            var prog = capi.Shader.GetProgram(render.UseSSBOs ? (int)EnumShaderProgram.Chunkshadowmap_NoSSBOs : (int)EnumShaderProgram.Chunkshadowmap);
            prog.Use();
            prog.Uniform("origin", 0f, 0f, 0f);
            render.GlDisableCullFace();
            var lens = (float[])render.CurrentProjectionMatrix.Clone();       // the game hands out both matrices in one and the same array
            var view = Mat4f.Mul(new float[16], lens, render.CurrentModelviewMatrix);
            foreach (var body in reg.Drawn)
            {
                if (!meshCache.TryGetValue(body.Id, out var d) || !Near(body)) continue;
                Place(body);
                if (Ready(d.Mesh))
                {
                    prog.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, view, modelMat));
                    render.RenderMultiTextureMesh(d.Mesh, "tex2d");
                }
                foreach (var p in d.Parts)
                {
                    if (p.Hidden || !Ready(p.Ref)) continue;
                    Mat4f.Mul(partMat, modelMat, p.Matrix);
                    prog.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, view, partMat));
                    render.RenderMultiTextureMesh(p.Ref, "tex2d");
                }
            }
            prog.Stop();
            render.GlEnableCullFace();
            before?.Use();
        }

        Drawn EnsureMesh(SubGridBody body)
        {
            if (meshCache.TryGetValue(body.Id, out var old) && old.MeshVersion == body.MeshVersion && old.For == body) return old;
            body.AttachWorld(capi.World);
            var made = new GridMesher(capi, body);
            var d = new Drawn { MeshVersion = body.MeshVersion, For = body, Capi = capi, Parts = made.Parts };
            if (made.Mesh is { VerticesCount: > 0 }) d.Mesh = capi.Render.UploadMultiTextureMesh(made.Mesh);
            foreach (var p in d.Parts) p.Ref = capi.Render.UploadMultiTextureMesh(p.Mesh);
            foreach (var (at, colour) in made.Lights)
            {
                if (d.Lamps.Count == 12) break;
                var l = new Lamp { Color = colour, Local = at };
                l.Pos.Set(body.LocalToWorld(at));
                d.Lamps.Add(l);
                capi.Render.AddPointLight(l);
            }
            old?.Dispose();
            return meshCache[body.Id] = d;
        }

        void PruneStaleMeshes(SideRegistry reg)
        {
            if (meshCache.Count == 0) return;
            List<Guid> toRemove = null;
            foreach (var kv in meshCache)
            {
                if (!reg.Bodies.ContainsKey(kv.Key) && !reg.Models.ContainsKey(kv.Key))
                {
                    toRemove ??= new List<Guid>();
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove != null)
            {
                foreach (var id in toRemove)
                {
                    if (meshCache.TryGetValue(id, out var cached)) cached.Dispose();
                    meshCache.Remove(id);
                }
            }
        }

        void PublishAndDrawWireframes(SideRegistry reg)
        {
            bool hostWants = capi.ObjectCache != null && capi.ObjectCache.ContainsKey(HostWantDebugKey);
            bool anyWant = ClientDebugDraw || hostWants;
            if (!anyWant || reg.Bodies.IsEmpty)
            {
                debugLines.Clear();
                capi.ObjectCache?.Remove(DebugLinesCacheKey);
                return;
            }

            debugLines.Clear();
            void AddSeg(Vec3d a, Vec3d b, int argb)
            {
                if (debugLines.Count >= 1024) return;
                debugLines.Add(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, (double)unchecked((int)argb) });
            }

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                var corners = body.WorldObbCorners(1.0);
                int col = body.IsAnchored ? unchecked((int)0xFF8899FF) : (body.IsSleeping ? unchecked((int)0xFF55AA99) : unchecked((int)0xFF38E8D8));
                int[][] edges =
                {
                    new[]{0,1}, new[]{1,2}, new[]{2,3}, new[]{3,0},
                    new[]{4,5}, new[]{5,6}, new[]{6,7}, new[]{7,4},
                    new[]{0,4}, new[]{1,5}, new[]{2,6}, new[]{3,7}
                };
                foreach (var e in edges) AddSeg(corners[e[0]], corners[e[1]], col);

                // CoM marker + velocity ray
                AddSeg(body.Position - new Vec3d(0.25, 0, 0), body.Position + new Vec3d(0.25, 0, 0), unchecked((int)0xFFFFD844));
                AddSeg(body.Position - new Vec3d(0, 0.25, 0), body.Position + new Vec3d(0, 0.25, 0), unchecked((int)0xFFFFD844));
                if (body.LinearVelocity.LengthSq() > 1e-4)
                    AddSeg(body.Position, body.Position + body.LinearVelocity * 0.6, unchecked((int)0xFFFFAA22));
            }

            foreach (var jSpec in reg.Joints.SnapshotSpecs())
            {
                if (!reg.Bodies.TryGetValue(jSpec.BodyAId, out var a)) continue;
                var pA = a.LocalToWorld(jSpec.LocalAnchorA);
                Vec3d pB = null;
                if (jSpec.BodyBId != Guid.Empty && reg.Bodies.TryGetValue(jSpec.BodyBId, out var b))
                    pB = b.LocalToWorld(jSpec.LocalAnchorB);
                else if (jSpec.TargetEntityId > 0 && capi.World.GetEntityById(jSpec.TargetEntityId) is { } ent)
                    pB = new Vec3d(ent.Pos.X, ent.Pos.Y + 0.5, ent.Pos.Z);
                else if (jSpec.Type == JointType.WheelSuspension)
                    pB = pA + a.RotationQuat.RotateVector(new Vec3d(0, -jSpec.RestLength, 0));

                if (pB != null)
                {
                    int jCol = jSpec.Type == JointType.WheelSuspension ? unchecked((int)0xFF66FF66) : unchecked((int)0xFFFF7043);
                    AddSeg(pA, pB, jCol);
                }
            }

            if (capi.ObjectCache != null)
                capi.ObjectCache[DebugLinesCacheKey] = debugLines;

            // If user toggled .atlasclient debug on standalone client (without an overlay host), draw lines directly too.
            if (ClientDebugDraw && !hostWants)
            {
                var ep = capi.World.Player.Entity.Pos;
                var origin = new BlockPos((int)System.Math.Floor(ep.X), (int)System.Math.Floor(ep.Y), (int)System.Math.Floor(ep.Z), ep.Dimension);
                foreach (var seg in debugLines)
                {
                    capi.Render.RenderLine(
                        origin,
                        (float)(seg[0] - origin.X), (float)(seg[1] - origin.Y), (float)(seg[2] - origin.Z),
                        (float)(seg[3] - origin.X), (float)(seg[4] - origin.Y), (float)(seg[5] - origin.Z),
                        unchecked((int)(long)seg[6]));
                }
            }
        }

        public void Dispose()
        {
            foreach (var entry in meshCache.Values) entry.Dispose();
            meshCache.Clear();
            debugLines.Clear();
            farDepth?.Dispose();
            capi?.ObjectCache?.Remove(DebugLinesCacheKey);
        }
    }
}
