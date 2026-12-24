using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>Turns a body into one mesh, lit the way the game lights its world: hidden faces left out, corners darkened, daylight fading under decks and awnings.</summary>
    internal sealed class GridMesher : IGridView
    {
        readonly ICoreClientAPI capi;
        readonly SubGridBody body;
        readonly Dictionary<(int, int, int), Block> blocks = new();
        readonly HashSet<(int, int, int)> dark = new();
        float[] sun; int x0, y0, z0, nx, ny, nz;

        public ISubGridBody Body => body;
        public MeshData Mesh;
        public readonly List<GridPart> Parts = new();
        public readonly List<(Vec3d At, Vec3f Colour)> Lights = new();

        public Block GetBlock(int x, int y, int z) => blocks.TryGetValue((x, y, z), out var b) ? b : capi.World.Blocks[0];

        public GridMesher(ICoreClientAPI capi, SubGridBody body)
        {
            (this.capi, this.body) = (capi, body);
            var cells = body.SnapshotCells();
            foreach (var c in cells)
            {
                if (c.ResolvedBlockId <= 0) continue;
                blocks[(c.X, c.Y, c.Z)] = capi.World.Blocks[c.ResolvedBlockId];
                if (c.Tight) dark.Add((c.X, c.Y, c.Z));
            }
            Daylight();
            foreach (var c in cells)
            {
                if (!blocks.TryGetValue((c.X, c.Y, c.Z), out var block)) continue;
                try { One(c, block); }
                catch (Exception e) { capi.Logger.Warning($"[atlasphysics] could not draw {block.Code} aboard: {e.Message}"); }
            }
        }

        void One(VoxelCell c, Block block)
        {
            var maker = GridLooks.Of(block);
            if (maker != null)
                foreach (var p in maker.CreateParts(capi, this, c.X, c.Y, c.Z))
                {
                    if (p.Mesh == null || p.Mesh.VerticesCount == 0) continue;
                    Shade(p.Mesh, false, p.OpenAir);
                    Parts.Add(p);
                }
            if (maker?.ReplacesBlock == true) return;
            var mesh = Own(c, block) ?? capi.TesselatorManager.GetDefaultBlockMesh(block);
            mesh = mesh?.Clone() ?? new MeshData(true);
            if (block is IGridMeshed shaped) shaped.OnGridMesh(this, c.X, c.Y, c.Z, ref mesh);
            var hsv = block.LightHsv;
            if (hsv[2] > 0)
            {
                int rgb = ColorUtil.HsvToRgb(hsv[0] * 4, hsv[1] * 32 > 255 ? 255 : hsv[1] * 32, 255);
                float k = hsv[2] / 1.6f / 255f;
                Lights.Add((new Vec3d(c.X + .5, c.Y + .5, c.Z + .5), new Vec3f((rgb >> 16 & 255) * k, (rgb >> 8 & 255) * k, (rgb & 255) * k)));
            }
            if (mesh == null || mesh.VerticesCount == 0) return;

            bool Hidden(int quad)
            {
                int f = quad < mesh.XyzFacesCount ? mesh.XyzFaces[quad] : 0;
                if (f == 0) return false;
                var face = BlockFacing.ALLFACES[f - 1];
                var by = GetBlock(c.X + face.Normali.X, c.Y + face.Normali.Y, c.Z + face.Normali.Z);
                if (by.Id == 0 || !by.SideOpaque[face.Opposite.Index]) return false;
                int axis = face.Axis == EnumAxis.X ? 0 : face.Axis == EnumAxis.Y ? 1 : 2;
                float edge = face.Normali.X + face.Normali.Y + face.Normali.Z > 0 ? 1 : 0;
                for (int v = quad * 4; v < quad * 4 + 4; v++)
                    if (System.Math.Abs(mesh.xyz[v * 3 + axis] - edge) > .002f) return false;
                return true;
            }
            var keep = new bool[mesh.VerticesCount / 4 + 1];
            for (int q = 0; q < keep.Length - 1; q++) keep[q] = !Hidden(q);
            mesh.Translate(c.X, c.Y, c.Z);
            Shade(mesh, true);
            Mesh ??= mesh.EmptyClone();
            Mesh.AddMeshData(mesh, q => q >= keep.Length || keep[q]);
        }

        /// <summary>Blocks that keep their looks in their own data (chiselled blocks, chests, signs) are asked to draw themselves.</summary>
        MeshData Own(VoxelCell c, Block block)
        {
            if (c.BlockEntityNbt == null || block.EntityClass == null) return null;
            var got = new Collector();
            try
            {
                var be = capi.ClassRegistry.CreateBlockEntity(block.EntityClass);
                be.Pos = new BlockPos((int)body.Position.X, (int)System.Math.Clamp(body.Position.Y, 1, 200), (int)body.Position.Z, 0);
                be.Block = block;
                be.CreateBehaviors(block, capi.World);
                be.Api = capi;
                foreach (var b in be.Behaviors) b.Api = capi;
                var tree = new TreeAttribute();
                tree.FromBytes(c.BlockEntityNbt);
                be.FromTreeAttributes(tree, capi.World);
                bool instead = be.OnTesselation(got, capi.Tesselator);
                if (got.Mesh == null) return null;
                if (!instead && capi.TesselatorManager.GetDefaultBlockMesh(block) is { VerticesCount: > 0 } usual) got.AddMeshData(usual, 1);
            }
            catch { }
            return got.Mesh;
        }

        sealed class Collector : ITerrainMeshPool
        {
            public MeshData Mesh;
            public void AddMeshData(MeshData data, int lodLevel = 1)
            {
                if (data == null || data.VerticesCount == 0) return;
                Mesh ??= data.EmptyClone();
                Mesh.AddMeshData(data);
            }
            public void AddMeshData(MeshData data, float[] m, int lodLevel = 1) { if (data == null) return; var d = data.Clone(); if (m != null) d.MatrixTransform(m); AddMeshData(d, lodLevel); }
            public void AddMeshData(MeshData data, ColorMapData colorMapData, int lodLevel = 1) => AddMeshData(data, lodLevel);
        }

        // ------------------------------------------------------------ light

        void Daylight()
        {
            var lo = body.LocalMin; var hi = body.LocalMax;
            (x0, y0, z0) = ((int)lo.X - 2, (int)lo.Y - 2, (int)lo.Z - 2);
            (nx, ny, nz) = ((int)hi.X - x0 + 2, (int)hi.Y - y0 + 2, (int)hi.Z - z0 + 2);
            sun = new float[nx * ny * nz];
            var q = new Queue<int>();
            for (int x = 0; x < nx; x++)
                for (int z = 0; z < nz; z++)
                {
                    bool open = true;
                    for (int y = ny - 1; y >= 0; y--)
                    {
                        if (dark.Contains((x + x0, y + y0, z + z0))) { open = false; continue; }
                        if (!open && x > 0 && z > 0 && x < nx - 1 && z < nz - 1) continue;
                        int i = (y * nz + z) * nx + x;
                        sun[i] = 1;
                        q.Enqueue(i);
                    }
                }
            while (q.TryDequeue(out int i))
            {
                float s = sun[i] - .055f;
                if (s <= 0) continue;
                int x = i % nx, y = i / (nx * nz), z = i / nx % nz;
                foreach (var f in BlockFacing.ALLFACES)
                {
                    int a = x + f.Normali.X, b = y + f.Normali.Y, c = z + f.Normali.Z;
                    if (a < 0 || b < 0 || c < 0 || a >= nx || b >= ny || c >= nz || dark.Contains((a + x0, b + y0, c + z0))) continue;
                    int j = (b * nz + c) * nx + a;
                    if (sun[j] >= s) continue;
                    sun[j] = s;
                    q.Enqueue(j);
                }
            }
        }

        float Sun(double x, double y, double z)
        {
            int a = (int)System.Math.Floor(x) - x0, b = (int)System.Math.Floor(y) - y0, c = (int)System.Math.Floor(z) - z0;
            return a < 0 || b < 0 || c < 0 || a >= nx || b >= ny || c >= nz ? 1 : sun[(b * nz + c) * nx + a];
        }

        void Shade(MeshData m, bool corners, bool openAir = false)
        {
            // Leaves and cloth that sway in the wind do so by their place in the world, which on a moving ship makes them tremble.
            if (m.Flags != null) for (int v = 0; v < m.VerticesCount; v++) m.Flags[v] &= ~VertexFlags.WindBitsMask;
            if (openAir) return;
            var n = new float[4];
            for (int v = 0; v < m.VerticesCount; v++)
            {
                double x = m.xyz[v * 3], y = m.xyz[v * 3 + 1], z = m.xyz[v * 3 + 2];
                VertexFlags.UnpackNormal(m.Flags?[v] ?? 0, n);
                double len = System.Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
                if (len < .1) { n[0] = 0; n[1] = 1; n[2] = 0; len = 1; }
                double a = n[0] / len, b = n[1] / len, c = n[2] / len;
                // Two directions along the surface.
                double ux, uy, uz;
                if (System.Math.Abs(b) > .7) { ux = 1; uy = 0; uz = 0; } else { ux = 0; uy = 1; uz = 0; }
                double wx = b * uz - c * uy, wy = c * ux - a * uz, wz = a * uy - b * ux;
                double light = 0; int open = 0, shut = 0;
                for (int k = 0; k < 4; k++)
                {
                    double s = (k & 1) * .5 - .25, t = (k >> 1) * .5 - .25;
                    double px = x + a * .3 + ux * s + wx * t, py = y + b * .3 + uy * s + wy * t, pz = z + c * .3 + uz * s + wz * t;
                    if (dark.Contains(((int)System.Math.Floor(px), (int)System.Math.Floor(py), (int)System.Math.Floor(pz)))) shut++; else { open++; light += Sun(px, py, pz); }
                }
                double lit = open == 0 ? .5 : .28 + .72 * System.Math.Pow(light / open, 1.3);
                if (corners) lit *= 1 - .42 * shut / 4.0;
                for (int k = 0; k < 3; k++) m.Rgba[v * 4 + k] = (byte)(m.Rgba[v * 4 + k] * lit);
            }
        }
    }
}
