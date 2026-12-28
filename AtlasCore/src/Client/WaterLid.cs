using System;
using System.Collections.Generic;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>
    /// The sea does not know that a hull lies in it and would be drawn right through the hold. Just before water is drawn, this marks the dry
    /// space of every hull as already covered, without changing a single colour. From above, the opening of the hull is covered; from inside, its walls are.
    /// </summary>
    internal sealed class WaterLid : IRenderer
    {
        readonly ICoreClientAPI capi;
        readonly Dictionary<Guid, (long Version, SubGridBody For, List<(Basin Basin, MeshRef Open, MeshRef Walls)> Lids)> cache = new();
        readonly float[] model = Mat4f.Create(), rot = Mat4f.Create(), mvp = Mat4f.Create();
        int white;

        public WaterLid(ICoreClientAPI capi) => this.capi = capi;
        public double RenderOrder => 0.99;
        public int RenderRange => 256;

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || capi.World?.Player?.Entity == null) return;
            foreach (var id in new List<Guid>(cache.Keys)) if (!reg.Bodies.ContainsKey(id)) { Drop(cache[id].Lids); cache.Remove(id); }
            if (reg.Bodies.IsEmpty) return;
            var render = capi.Render; var cam = capi.World.Player.Entity.CameraPos;
            IShaderProgram prog = null; float[] view = null;
            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0 || !InWater(body) || body.Position.SquareDistanceTo(cam) > 200 * 200) continue;
                if (!cache.TryGetValue(body.Id, out var c) || c.Version != body.MeshVersion || c.For != body)
                {
                    if (c.Lids != null) Drop(c.Lids);
                    cache[body.Id] = c = (body.MeshVersion, body, Build(body));
                }
                if (c.Lids.Count == 0) continue;
                if (prog == null)
                {
                    if (white == 0) white = render.LoadTextureFromRgba(new[] { -1 }, 1, 1, false, 0);
                    prog = capi.Shader.GetProgram(render.UseSSBOs ? (int)EnumShaderProgram.Chunkshadowmap_NoSSBOs : (int)EnumShaderProgram.Chunkshadowmap);
                    prog.Use();
                    prog.Uniform("origin", 0f, 0f, 0f);
                    prog.BindTexture2D("tex2d", white, 0);
                    GL.ColorMask(false, false, false, false);
                    render.GLDepthMask(true);
                    render.GLEnableDepthTest();
                    render.GlDisableCullFace();
                    view = Mat4f.Mul(new float[16], render.CurrentProjectionMatrix, render.CameraMatrixOriginf);
                }
                var com = body.LocalCenterOfMass;
                body.RotationQuat.ToMat4f(rot);
                Mat4f.Identity(model);
                Mat4f.Translate(model, model, (float)(body.Position.X - cam.X), (float)(body.Position.Y - cam.Y), (float)(body.Position.Z - cam.Z));
                Mat4f.Mul(model, model, rot);
                Mat4f.Translate(model, model, (float)-com.X, (float)-com.Y, (float)-com.Z);
                prog.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, view, model));
                var eye = body.WorldToLocal(cam);
                foreach (var (basin, open, walls) in c.Lids)
                {
                    if (basin.Water > basin.Volume * .5) continue;       // flooded: now the sea does belong inside
                    bool inside = body.Map.BasinAt((int)System.Math.Floor(eye.X), (int)System.Math.Floor(eye.Y), (int)System.Math.Floor(eye.Z)) == basin;
                    if (!inside) { if (open != null) render.RenderMesh(open); continue; }
                    GL.DepthRange(0, 0);
                    if (walls != null) render.RenderMesh(walls);
                    if (open != null && Wet(cam)) render.RenderMesh(open);
                    GL.DepthRange(0, 1);
                }
            }
            if (prog == null) return;
            prog.Stop();
            GL.ColorMask(true, true, true, true);
            render.GlEnableCullFace();
        }

        bool Wet(Vec3d p) => capi.World.BlockAccessor.GetBlock(new BlockPos((int)System.Math.Floor(p.X), (int)System.Math.Floor(p.Y), (int)System.Math.Floor(p.Z), 0), BlockLayersAccess.Fluid).IsLiquid();

        bool InWater(SubGridBody b)
        {
            if (!b.TryGetMap(out var map) || map == null) return false;
            foreach (var s in map.Basins)
            {
                var p = b.LocalToWorld(new Vec3d(s.Centre.X, s.Floor + .1, s.Centre.Z));
                if (Wet(p) || Wet(b.LocalToWorld(s.Centre)) || Wet(new Vec3d(p.X, p.Y - 2.0, p.Z))) return true;
            }
            return false;
        }

        List<(Basin, MeshRef, MeshRef)> Build(SubGridBody body)
        {
            var list = new List<(Basin, MeshRef, MeshRef)>();
            foreach (var b in body.Map.Basins)
            {
                MeshData open = new(64, 96, false, true, true, true), walls = new(64, 96, false, true, true, true);
                foreach (var (x, y, z) in b.Cells)
                    foreach (var f in BlockFacing.ALLFACES)
                    {
                        int a = x + f.Normali.X, c = y + f.Normali.Y, d = z + f.Normali.Z;
                        if (body.Map.BasinAt(a, c, d) == b) continue;
                        Quad(body.HasCell(a, c, d) ? walls : open, x, y, z, f);
                    }
                // The hollow of a trough, and what is left open beside a board: just the box that is dry, or there would be holes in the sea along the outside.
                foreach (var p in b.Parts)
                    foreach (var f in BlockFacing.ALLFACES)
                    {
                        var n = f.Normali; bool flush = (n.X + n.Y + n.Z > 0 ? n.X * p.Box.X2 + n.Y * p.Box.Y2 + n.Z * p.Box.Z2 : 1 + n.X * p.Box.X1 + n.Y * p.Box.Y1 + n.Z * p.Box.Z1) > .999f;
                        if (flush && body.Map.BasinAt(p.X + n.X, p.Y + n.Y, p.Z + n.Z) == b) continue; Quad(flush && !body.HasCell(p.X + n.X, p.Y + n.Y, p.Z + n.Z) ? open : walls, p.X, p.Y, p.Z, f, p.Box);
                    }
                list.Add((b, open.VerticesCount > 0 ? capi.Render.UploadMesh(open) : null, walls.VerticesCount > 0 ? capi.Render.UploadMesh(walls) : null));
            }
            return list;
        }

        static readonly Cuboidf whole = new(0, 0, 0, 1, 1, 1);
        static void Quad(MeshData m, int x, int y, int z, BlockFacing f, Cuboidf box = null)
        {
            int at = m.VerticesCount; var n = f.Normali; box ??= whole; float hx = box.XSize / 2, hy = box.YSize / 2, hz = box.ZSize / 2;
            float cx = x + box.MidX + n.X * hx, cy = y + box.MidY + n.Y * hy, cz = z + box.MidZ + n.Z * hz;
            var (u, v) = f.Axis == EnumAxis.X ? (new Vec3f(0, hy, 0), new Vec3f(0, 0, hz)) : f.Axis == EnumAxis.Y ? (new Vec3f(hx, 0, 0), new Vec3f(0, 0, hz)) : (new Vec3f(hx, 0, 0), new Vec3f(0, hy, 0));
            foreach (var (s, t) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) m.AddVertexWithFlags(cx + u.X * s + v.X * t, cy + u.Y * s + v.Y * t, cz + u.Z * s + v.Z * t, .5f, .5f, -1, 0);
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) m.AddIndex(at + i);
        }

        static void Drop(List<(Basin, MeshRef Open, MeshRef Walls)> lids) { foreach (var l in lids) { l.Open?.Dispose(); l.Walls?.Dispose(); } }

        public void Dispose() { foreach (var c in cache.Values) Drop(c.Lids); cache.Clear(); if (white != 0) capi.Render.GLDeleteTexture(white); }
    }
}
