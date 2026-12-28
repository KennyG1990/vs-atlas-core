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
        readonly Dictionary<Guid, GridMesher> meshCache = new();
        readonly List<double[]> debugLines = new();
        readonly float[] modelMat = Mat4f.Create(), rotMat = Mat4f.Create(), partMat = Mat4f.Create(), mvp = Mat4f.Create();
        readonly Dictionary<Guid, long> drawnVersions = new();
        LoadedTexture farDepth;

        public bool ClientDebugDraw { get; set; }
        /// <summary>Worst single-frame Prepare() time in milliseconds, for launch-stall telemetry (#38).</summary>
        public static double WorstPrepareMs { get; private set; }
        public static void ResetMetrics() => WorstPrepareMs = 0;
        public double RenderOrder => 0.45;
        public int RenderRange => 256;

        public SubGridRenderer(ICoreClientAPI capi)
        {
            this.capi = capi;
            BerthView.Shade = (body, at) => meshCache.TryGetValue(body.Id, out var d) ? d.ShadeAt(at) : 1;
            Picture.Drawn = id => meshCache.TryGetValue(id, out var d) ? d : null;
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
            BerthView.Follow(reg, (body, cells) => { if (meshCache.TryGetValue(body.Id, out var d)) d.Redraw(cells); });
            BerthView.MoveSounds(reg);
            bool changed = false, builtAny = false;
            var frameBudget = System.Diagnostics.Stopwatch.StartNew();
            const double MaxMeshMsPerFrame = 14.0;
            foreach (var body in reg.Drawn)
            {
                if (body.BlockCount == 0 || !Near(body)) { if (body.Berth != 0) BerthView.Drawn(body.Berth); continue; }
                changed |= drawnVersions.TryGetValue(body.Id, out long v) && v != body.MeshVersion;
                drawnVersions[body.Id] = body.MeshVersion;
                double left = System.Math.Max(0, MaxMeshMsPerFrame - frameBudget.Elapsed.TotalMilliseconds);
                GridMesher d;
                if (builtAny && left <= 0)
                {
                    if (!meshCache.TryGetValue(body.Id, out d) || d.Of != body) continue;
                }
                else
                {
                    d = EnsureMesh(body, dt, left, builtAny, out bool did);
                    builtAny |= did;
                }
                if (body.Berth != 0 && d.UpToDate) BerthView.Drawn(body.Berth);
                foreach (var l in d.Lamps) l.Pos.Set(body.LocalToWorld(l.Local));
                foreach (var p in d.Parts)
                {
                    d.Renew(p); p.Update?.Invoke(p, body, dt);
                    if (p.Light == null || p.LightAt == null) continue;
                    if (!d.PartLamps.TryGetValue(p, out var lamp)) { d.PartLamps[p] = lamp = new GridMesher.Lamp { Color = new Vec3f() }; capi.Render.AddPointLight(lamp); }
                    lamp.Color.Set(p.Light.X, p.Light.Y, p.Light.Z);
                    lamp.Pos.Set(body.LocalToWorld(p.LightAt));
                }
            }
            BerthView.FindTickers(reg, changed);
            double elapsed = frameBudget.Elapsed.TotalMilliseconds;
            if (elapsed > WorstPrepareMs) WorstPrepareMs = elapsed;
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

        static readonly Vec4f noGlow = new(0, 0, 0, 0);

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
                var over = BerthView.Above(body);
                var prog = render.PreparedStandardShader((int)over.X, (int)System.Math.Clamp(over.Y, 1, capi.World.BlockAccessor.MapSizeY - 1), (int)over.Z);
                prog.ViewMatrix = render.CameraMatrixOriginf;
                prog.ProjectionMatrix = render.CurrentProjectionMatrix;
                prog.AlphaTest = .05f;
                // What the game doesn't set back by itself. A forge leaves its own way of glowing behind, and flames would come out black.
                prog.TempGlowMode = 0;
                prog.RgbaGlowIn = noGlow;
                prog.SsaoAttn = 0;
                // The game tints whatever lies behind the surface of its water. Inside a hull there is no water to look through.
                if (render.ShaderUniforms.CameraUnderwater < .5f) ((IShaderProgram)prog).BindTexture2D("liquidDepth", farDepth.TextureId, 11);
                prog.ModelMatrix = modelMat;
                foreach (var m in d.Meshes) if (Ready(m)) render.RenderMultiTextureMesh(m, "tex");
                bool culledOff = false;
                foreach (var m in d.NoCullMeshes)
                {
                    if (!Ready(m)) continue;
                    if (!culledOff) { render.GlDisableCullFace(); culledOff = true; }
                    render.RenderMultiTextureMesh(m, "tex");
                }
                if (culledOff) render.GlEnableCullFace();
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
                prog.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, view, modelMat));
                foreach (var m in d.Meshes) if (Ready(m)) render.RenderMultiTextureMesh(m, "tex2d");
                foreach (var m in d.NoCullMeshes) if (Ready(m)) render.RenderMultiTextureMesh(m, "tex2d");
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

        GridMesher EnsureMesh(SubGridBody body, float dt, double budgetMs, bool allowZero, out bool didWork)
        {
            if (!meshCache.TryGetValue(body.Id, out var d) || d.Of != body)
            {
                d?.Dispose();
                body.AttachWorld(capi.World);
                meshCache[body.Id] = d = new GridMesher(capi, body);
            }
            didWork = d.Refresh(dt, budgetMs, allowZero);
            return d;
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
                    if (meshCache.TryGetValue(id, out var cached)) { BerthView.ClearPending(cached.Of.Berth); cached.Dispose(); }
                    meshCache.Remove(id);
                    drawnVersions.Remove(id);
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
