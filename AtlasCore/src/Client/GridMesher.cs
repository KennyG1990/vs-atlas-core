using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace AtlasCore.Client
{
    /// <summary>
    /// What a body looks like, lit the way the game lights its world: hidden faces left out, corners darkened, daylight fading under decks and awnings.
    /// It is kept in pieces of eight blocks a side, so that a chest or a plank that changes costs only the drawing around it.
    /// </summary>
    internal sealed class GridMesher : IGridView, IDisposable
    {
        const int Side = 8, MostLamps = 12;
        const double Budget = 5;                                    // milliseconds a frame, for what can wait a frame

        public sealed class Lamp : IPointLight { public Vec3f Color { get; init; } public Vec3d Pos { get; } = new(); public Vec3d Local; }
        sealed class Section { public MultiTextureMeshRef Mesh, NoCull; public List<(Vec3d At, Vec3f Colour)> Lights = new(); }

        readonly ICoreClientAPI capi;
        readonly SubGridBody body;
        readonly Dictionary<(int X, int Y, int Z), Section> sections = new();
        readonly HashSet<(int, int, int)> urgent = new(), later = new(), pendingPartSet = new();
        readonly Queue<(int X, int Y, int Z)> pendingPartQ = new();
        readonly Dictionary<(int X, int Y, int Z), List<GridPart>> parts = new();
        Dictionary<(int, int, int), Block> blocks = new();
        Dictionary<(int, int, int), VoxelCell> cells = new();
        HashSet<(int, int, int)> dark = new();
        Daylight day;
        long seen = -1; double wholeIn = -1; bool firstBuild; ulong drawnHullHash; bool hasDrawnHull; bool mapReady;
        ((int X, int Y, int Z) Key, Block Block, IEnumerator<GridPart> Enum, List<GridPart> Built)? activeWhole;

        public SubGridBody Of => body;
        public ISubGridBody Body => body;
        public readonly List<Lamp> Lamps = new();
        public readonly Dictionary<GridPart, Lamp> PartLamps = new();
        public IEnumerable<GridPart> Parts => parts.Values.SelectMany(p => p);
        public IEnumerable<MultiTextureMeshRef> Meshes => sections.Values.Select(s => s.Mesh);
        public IEnumerable<MultiTextureMeshRef> NoCullMeshes => sections.Values.Select(s => s.NoCull);

        public Block GetBlock(int x, int y, int z) => blocks.TryGetValue((x, y, z), out var b) ? b : capi.World.Blocks[0];

        public GridMesher(ICoreClientAPI capi, SubGridBody body) => (this.capi, this.body) = (capi, body);

        static (int, int, int) Key(int x, int y, int z) => (x >> 3, y >> 3, z >> 3);

        static void Around(HashSet<(int, int, int)> set, int x, int y, int z)
        {
            for (int i = 0; i < 8; i++) set.Add(Key(x + (i & 1) * 2 - 1, y + (i >> 1 & 1) * 2 - 1, z + (i >> 2) * 2 - 1));
        }

        /// <summary>These cells look different although their blocks are the same: a lid opened, a fire burned down.</summary>
        public void Redraw(IEnumerable<(int X, int Y, int Z)> changed) { foreach (var (x, y, z) in changed) urgent.Add(Key(x, y, z)); }

        void EnqueuePart((int X, int Y, int Z) k) { if (pendingPartSet.Add(k)) pendingPartQ.Enqueue(k); }

        void CancelActiveWhole()
        {
            if (activeWhole is not { } aw) return;
            aw.Enum.Dispose();
            foreach (var p in aw.Built) { p.Ref?.Dispose(); if (PartLamps.Remove(p, out var l)) capi.Render.RemovePointLight(l); }
            activeWhole = null;
        }

        /// <summary>Once a frame. Spreads both initial builds and later edits across frames within a tight frame-time budget so opening an overview or launching a large ship never stalls.</summary>
        public bool Refresh(float dt, double budgetMs = -1, bool allowZero = false)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool isFirst = firstBuild || seen < 0;
            double cap = budgetMs >= 0 ? budgetMs : (isFirst ? 8.0 : Budget);
            if (allowZero && (cap <= 0 || (seen != body.MeshVersion && cap < 4.0))) return false;
            bool compared = false;
            if (seen != body.MeshVersion) { Compare(); compared = true; }
            mapReady = body.TryGetMap(out var curMap);
            var curHull = curMap?.Hull;
            bool curHasHull = curHull != null;
            ulong curHash = curHasHull ? curHull.FootprintHash : 0UL;
            if (curHasHull != hasDrawnHull || (curHasHull && curHash != drawnHullHash))
            {
                hasDrawnHull = curHasHull;
                drawnHullHash = curHash;
                foreach (var c in cells.Values)
                    if (c.Hull != HullProfile.None) urgent.Add(Key(c.X, c.Y, c.Z));
            }
            if (pendingPartSet.Count == 0 && activeWhole == null && wholeIn >= 0 && (wholeIn -= dt) < 0)
            {
                foreach (var k in parts.Keys.Where(k => GridLooks.Of(GetBlock(k.X, k.Y, k.Z)) is not { WholeBody: false }).ToList()) Drop(k);
                foreach (var (k, b) in blocks) if (GridLooks.Of(b) is { WholeBody: true }) EnqueuePart(k);
            }
            if (urgent.Count + later.Count + pendingPartSet.Count == 0 && activeWhole == null) { firstBuild = false; return compared; }
            if (compared && clock.Elapsed.TotalMilliseconds >= cap) return true;
            bool lamps = false;
            int did = 0;
            bool Over() => (did > 0 || compared || allowZero) && clock.Elapsed.TotalMilliseconds >= cap;
            foreach (var set in new[] { urgent, later })
            {
                if (Over()) break;
                foreach (var key in set.ToList())
                {
                    if (Over()) break;
                    set.Remove(key);
                    later.Remove(key);
                    lamps |= Build(key);
                    did++;
                }
            }
            if (!Over() && activeWhole is { } aw)
            {
                try
                {
                    bool finished = false;
                    while (!Over())
                    {
                        if (!aw.Enum.MoveNext()) { finished = true; break; }
                        var p = aw.Enum.Current;
                        did++;
                        if (p == null) continue;
                        if (p.Mesh == null || p.Mesh.VerticesCount == 0) { if (p.Renew != null) aw.Built.Add(p); }
                        else { Paint(p.Mesh); Shade(p.Mesh, false, p.OpenAir); p.Ref = capi.Render.UploadMultiTextureMesh(p.Mesh); aw.Built.Add(p); }
                    }
                    if (finished)
                    {
                        Drop(aw.Key);
                        if (aw.Built.Count > 0) parts[aw.Key] = aw.Built;
                        aw.Enum.Dispose();
                        activeWhole = null;
                    }
                }
                catch (Exception e)
                {
                    capi.Logger.Warning($"[atlasphysics] could not draw the moving parts of {aw.Block.Code} aboard: {e.Message}");
                    CancelActiveWhole();
                }
            }
            if (!Over() && activeWhole == null && pendingPartQ.Count > 0)
            {
                while (!Over() && pendingPartQ.Count > 0)
                {
                    var k = pendingPartQ.Peek();
                    if (!pendingPartSet.Contains(k)) { pendingPartQ.Dequeue(); continue; }
                    if (!blocks.TryGetValue(k, out var b) || GridLooks.Of(b) is not { } maker) { pendingPartQ.Dequeue(); pendingPartSet.Remove(k); continue; }
                    if (maker.WholeBody)
                    {
                        if (!mapReady) break;
                        if (did > 0 || (allowZero && clock.Elapsed.TotalMilliseconds > 1.0)) break;
                        pendingPartQ.Dequeue(); pendingPartSet.Remove(k);
                        IEnumerator<GridPart> en = null;
                        List<GridPart> built = null;
                        try
                        {
                            en = maker.CreateParts(capi, this, k.X, k.Y, k.Z).GetEnumerator();
                            if (!en.MoveNext()) { en.Dispose(); continue; }
                            built = new List<GridPart>();
                            var first = en.Current;
                            if (first != null)
                            {
                                if (first.Mesh == null || first.Mesh.VerticesCount == 0) { if (first.Renew != null) built.Add(first); }
                                else { Paint(first.Mesh); Shade(first.Mesh, false, first.OpenAir); first.Ref = capi.Render.UploadMultiTextureMesh(first.Mesh); built.Add(first); }
                            }
                            did++;
                            bool finished = false;
                            while (!Over())
                            {
                                if (!en.MoveNext()) { finished = true; break; }
                                var p = en.Current;
                                did++;
                                if (p == null) continue;
                                if (p.Mesh == null || p.Mesh.VerticesCount == 0) { if (p.Renew != null) built.Add(p); }
                                else { Paint(p.Mesh); Shade(p.Mesh, false, p.OpenAir); p.Ref = capi.Render.UploadMultiTextureMesh(p.Mesh); built.Add(p); }
                            }
                            if (!finished) { activeWhole = (k, b, en, built); break; }
                            Drop(k);
                            if (built.Count > 0) parts[k] = built;
                            en.Dispose();
                        }
                        catch (Exception e)
                        {
                            capi.Logger.Warning($"[atlasphysics] could not draw the moving parts of {b.Code} aboard: {e.Message}");
                            en?.Dispose();
                            if (built != null) foreach (var p in built) { p.Ref?.Dispose(); if (PartLamps.Remove(p, out var l)) capi.Render.RemovePointLight(l); }
                        }
                        continue;
                    }
                    pendingPartQ.Dequeue(); pendingPartSet.Remove(k);
                    Make(k, b, maker);
                    did++;
                }
            }
            if (urgent.Count == 0 && later.Count == 0 && pendingPartSet.Count == 0 && activeWhole == null && mapReady) firstBuild = false;
            if (lamps) Light();
            return compared || did > 0;
        }

        /// <summary>Nothing that changed is still waiting to be drawn.</summary>
        public bool UpToDate => urgent.Count == 0 && later.Count == 0 && pendingPartSet.Count == 0 && activeWhole == null && wholeIn < 0 && seen == body.MeshVersion && mapReady;

        void Compare()
        {
            CancelActiveWhole();
            bool first = seen < 0;
            seen = body.MeshVersion;
            var (wasBlocks, wasDark, wasDay) = (blocks, dark, day);
            (blocks, dark, cells) = (new(), new(), new());
            foreach (var c in body.LiveCells())
            {
                if (c.ResolvedBlockId <= 0) continue;
                var k = (c.X, c.Y, c.Z);
                blocks[k] = capi.World.Blocks[c.ResolvedBlockId];
                cells[k] = c;
                if (c.Tight) dark.Add(k);
            }
            if (first)
            {
                firstBuild = true;
                day = new Daylight(dark, body.LocalMin, body.LocalMax);
                foreach (var ((x, y, z), b) in blocks)
                {
                    urgent.Add(Key(x, y, z));
                    if (GridLooks.Of(b) != null) EnqueuePart((x, y, z));
                }
                return;
            }
            var changed = new HashSet<(int X, int Y, int Z)>();
            foreach (var (k, b) in blocks) if (!wasBlocks.TryGetValue(k, out var old) || old != b) changed.Add(k);
            foreach (var k in wasBlocks.Keys) if (!blocks.ContainsKey(k)) changed.Add(k);
            var shade = new HashSet<(int X, int Y, int Z)>(dark); shade.SymmetricExceptWith(wasDark);
            foreach (var (x, y, z) in changed.Union(shade)) Around(urgent, x, y, z);
            if (shade.Count > 0)
            {
                day = new Daylight(dark, body.LocalMin, body.LocalMax);
                day.Compare(wasDay, (x, y, z) => Around(later, x, y, z));
            }
            if (changed.Count == 0) return;
            var near = new HashSet<(int X, int Y, int Z)>(changed);
            foreach (var (x, y, z) in changed) foreach (var f in BlockFacing.ALLFACES) near.Add((x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z));
            foreach (var k in near)
            {
                bool there = blocks.TryGetValue(k, out var b); var maker = there ? GridLooks.Of(b) : null;
                if (maker is { WholeBody: true }) continue;
                if (parts.ContainsKey(k) && !(wasBlocks.TryGetValue(k, out var old) && GridLooks.Of(old) is { WholeBody: true })) Drop(k);
                if (maker != null) EnqueuePart(k); else pendingPartSet.Remove(k);
            }
            if (blocks.Values.Any(b => GridLooks.Of(b) is { WholeBody: true }) || parts.Keys.Any(k => GridLooks.Of(GetBlock(k.X, k.Y, k.Z)) is not { WholeBody: false }))
                wholeIn = .3;                                       // a balloon with all its ropes takes a while to draw. Not again for every single plank
        }

        /// <summary>Chiselled blocks leave their colour out, for in the landscape the game paints it in later. Without one they would be there and nobody could see them.</summary>
        static void Paint(MeshData mesh) { if (mesh.Rgba != null) for (int v = 0; v < mesh.VerticesCount * 4; v += 4) if (mesh.Rgba[v + 3] == 0) mesh.Rgba[v] = mesh.Rgba[v + 1] = mesh.Rgba[v + 2] = mesh.Rgba[v + 3] = 255; }

        /// <summary>Takes over what a part looks like now, if that has changed.</summary>
        public void Renew(GridPart p)
        {
            if (p.Renew?.Invoke() is not { } mesh) return; p.Ref?.Dispose(); p.Ref = null; if (mesh.VerticesCount == 0) return; Paint(mesh); Shade(mesh, false, p.OpenAir); p.Ref = capi.Render.UploadMultiTextureMesh(p.Mesh = mesh);
        }

        void Drop((int, int, int) k)
        {
            if (!parts.Remove(k, out var list)) return;
            foreach (var p in list)
            {
                p.Ref?.Dispose();
                if (PartLamps.Remove(p, out var lamp)) capi.Render.RemovePointLight(lamp);
            }
        }

        void Make((int X, int Y, int Z) k, Block block, IGridParts maker)
        {
            Drop(k);
            var list = new List<GridPart>();
            try
            {
                foreach (var p in maker.CreateParts(capi, this, k.X, k.Y, k.Z))
                {
                    if (p.Mesh == null || p.Mesh.VerticesCount == 0) { if (p.Renew != null) list.Add(p); continue; }
                    Paint(p.Mesh); Shade(p.Mesh, false, p.OpenAir);
                    p.Ref = capi.Render.UploadMultiTextureMesh(p.Mesh);
                    list.Add(p);
                }
            }
            catch (Exception e) { capi.Logger.Warning($"[atlasphysics] could not draw the moving parts of {block.Code} aboard: {e.Message}"); }
            if (list.Count > 0) parts[k] = list;
        }

        bool Build((int X, int Y, int Z) key)
        {
            MeshData whole = null, noCull = null; var made = new Section();
            for (int y = key.Y * Side; y < key.Y * Side + Side; y++)
                for (int z = key.Z * Side; z < key.Z * Side + Side; z++)
                    for (int x = key.X * Side; x < key.X * Side + Side; x++)
                    {
                        if (!cells.TryGetValue((x, y, z), out var c)) continue;
                        var block = blocks[(x, y, z)];
                        try { if (block.RenderPass == EnumChunkRenderPass.OpaqueNoCull) One(c, block, ref noCull, made.Lights); else One(c, block, ref whole, made.Lights); }
                        catch (Exception e) { capi.Logger.Warning($"[atlasphysics] could not draw {block.Code} aboard: {e.Message}"); }
                    }
            if (whole is { VerticesCount: > 0 }) made.Mesh = capi.Render.UploadMultiTextureMesh(whole);
            if (noCull is { VerticesCount: > 0 }) made.NoCull = capi.Render.UploadMultiTextureMesh(noCull);
            sections.Remove(key, out var old);
            old?.Mesh?.Dispose();
            old?.NoCull?.Dispose();
            if (made.Mesh != null || made.NoCull != null || made.Lights.Count > 0) sections[key] = made;
            return made.Lights.Count > 0 || old?.Lights.Count > 0;
        }

        void Light()
        {
            foreach (var l in Lamps) capi.Render.RemovePointLight(l);
            Lamps.Clear();
            foreach (var (at, colour) in sections.Values.SelectMany(s => s.Lights).Take(MostLamps))
            {
                var l = new Lamp { Color = colour, Local = at };
                l.Pos.Set(body.LocalToWorld(at));
                Lamps.Add(l);
                capi.Render.AddPointLight(l);
            }
        }

        public void Dispose()
        {
            CancelActiveWhole();
            foreach (var s in sections.Values) { s.Mesh?.Dispose(); s.NoCull?.Dispose(); }
            foreach (var k in parts.Keys.ToList()) Drop(k);
            foreach (var l in Lamps) capi.Render.RemovePointLight(l);
            sections.Clear(); Lamps.Clear(); urgent.Clear(); later.Clear(); pendingPartSet.Clear(); pendingPartQ.Clear();
        }

        // ------------------------------------------------------------ one block

        void One(VoxelCell c, Block block, ref MeshData whole, List<(Vec3d, Vec3f)> lights)
        {
            if (GridLooks.Of(block)?.ReplacesBlock == true) return;
            var pos = body.Berth == 0 ? null : Berths.Pos(body.Berth, c.X, c.Y, c.Z);
            var live = pos == null || block.EntityClass == null ? null : capi.World.BlockAccessor.GetBlockEntity(pos);
            if (!Own(c, block, live, out var mesh)) mesh = Usual(c, block);
            mesh = mesh?.Clone() ?? new MeshData(true);
            if (block is IGridMeshed shaped) shaped.OnGridMesh(this, c.X, c.Y, c.Z, ref mesh);
            byte[] hsv = block.LightHsv;
            if (live != null) try { hsv = block.GetLightHsv(capi.World.BlockAccessor, pos) ?? hsv; } catch { }
            if (hsv[2] > 0)
            {
                int rgb = ColorUtil.HsvToRgb(hsv[0] * 4, hsv[1] * 32 > 255 ? 255 : hsv[1] * 32, 255);
                float k = hsv[2] / 1.6f / 255f;
                lights.Add((new Vec3d(c.X + .5, c.Y + .5, c.Z + .5), new Vec3f((rgb >> 16 & 255) * k, (rgb >> 8 & 255) * k, (rgb & 255) * k)));
            }
            if (mesh == null || mesh.VerticesCount == 0) return;
            Paint(mesh); Tint(mesh, c, block);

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
            whole ??= mesh.EmptyClone();
            whole.AddMeshData(mesh, q => q >= keep.Length || keep[q]);
        }

        /// <summary>
        /// Leaves come in several shapes, and the game picks one by where the block stands. Whatever was taken out of the landscape keeps the shapes it had there, if it says where that was (the tag atlasStood, x y z of its cell 0 0 0).
        /// Close by, the game draws both the fine Lod0 mesh and the usual crossed leaf mesh together.
        /// </summary>
        MeshData Usual(VoxelCell c, Block block)
        {
            if (block.BlockMaterial != EnumBlockMaterial.Leaves || capi.TesselatorManager is not Vintagestory.Client.NoObf.ShapeTesselatorManager t) return capi.TesselatorManager.GetDefaultBlockMesh(block);
            if (stood == null) { stood = new Vec3i(); if (body.Tags.TryGetValue("atlasStood", out var s) && s.Split(' ') is { Length: 3 } p && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b) && int.TryParse(p[2], out int d)) stood = new Vec3i(a, b, d); }
            int sx = stood.X + c.X, sy = block.RandomizeAxes == EnumRandomizeAxes.XYZ ? stood.Y + c.Y : 0, sz = stood.Z + c.Z;
            MeshData Pick(MeshData[][] alts, MeshData fallback) => alts?[block.Id] is { Length: > 0 } arr ? arr[GameMath.MurmurHash3Mod(sx, sy, sz, arr.Length)] : fallback;
            var lod1 = Pick(t.altblockModelDatasLod1, t.GetDefaultBlockMesh(block));
            if (block.Lod0Shape == null && block.Lod0Mesh == null) return lod1;
            var lod0 = Pick(t.altblockModelDatasLod0, block.Lod0Mesh);
            if (lod0 == null) return lod1;
            if (lod1 == null) return lod0;
            var combined = lod0.Clone();
            combined.AddMeshData(lod1);
            return combined;
        }
        Vec3i stood;

        /// <summary>Leaves and grass get their green from where they grow and from the season. In the landscape the game sees to that while it draws; here each tinted quad is painted once using its own color map IDs.</summary>
        void Tint(MeshData mesh, VoxelCell c, Block block)
        {
            if (mesh.Rgba == null || mesh.ColorMapIdsCount == 0 || (mesh.ClimateColorMapIds == null && mesh.SeasonColorMapIds == null)) return;
            var maps = (capi.World as Vintagestory.Client.NoObf.ClientMain)?.ColorMaps;
            var at = body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5));
            int ax = (int)at.X, ay = (int)System.Math.Clamp(at.Y, 1, capi.World.BlockAccessor.MapSizeY - 1), az = (int)at.Z;
            int lastKey = -1, lastRgb = -1;
            for (int q = 0; q < mesh.VerticesCount / 4; q++)
            {
                byte cid = mesh.ClimateColorMapIds != null && q < mesh.ColorMapIdsCount ? mesh.ClimateColorMapIds[q] : (byte)0;
                byte sid = mesh.SeasonColorMapIds != null && q < mesh.ColorMapIdsCount ? mesh.SeasonColorMapIds[q] : (byte)0;
                if (cid == 0 && sid == 0) continue;
                int key = cid | (sid << 8);
                if (key != lastKey)
                {
                    var cm = cid > 0 && maps != null && cid <= maps.Count ? maps.GetValueAtIndex(cid - 1) : block.ClimateColorMapResolved;
                    var sm = sid > 0 && maps != null && sid <= maps.Count ? maps.GetValueAtIndex(sid - 1) : block.SeasonColorMapResolved;
                    lastRgb = capi.World.ApplyColorMapOnRgba(cm, sm, ColorUtil.WhiteArgb, ax, ay, az, false);
                    lastKey = key;
                }
                for (int v = q * 16; v < q * 16 + 16; v += 4) for (int k = 0; k < 3; k++) mesh.Rgba[v + k] = (byte)(mesh.Rgba[v + k] * (lastRgb >> 8 * k & 255) / 255);
            }
        }

        /// <summary>
        /// Blocks that keep their looks in their own data (chiselled blocks, chests, signs) are asked to draw themselves: the one standing in the berth, or before it has arrived here,
        /// one made from what is known of it. False when the block looks like any other of its kind.
        /// </summary>
        bool Own(VoxelCell c, Block block, BlockEntity be, out MeshData mesh)
        {
            mesh = null;
            if (block.EntityClass == null || be == null && c.BlockEntityNbt == null) return false;
            var got = new Collector();
            try
            {
                if (be == null)
                {
                    be = capi.ClassRegistry.CreateBlockEntity(block.EntityClass);
                    be.Pos = new BlockPos((int)body.Position.X, (int)System.Math.Clamp(body.Position.Y, 1, 200), (int)body.Position.Z, 0);
                    be.Block = block;
                    be.CreateBehaviors(block, capi.World);
                    be.Api = capi;
                    foreach (var b in be.Behaviors) b.Api = capi;
                    var tree = new TreeAttribute();
                    tree.FromBytes(c.BlockEntityNbt);
                    be.FromTreeAttributes(tree, capi.World);
                }
                else c.BlockEntityNbt = null;                       // from here on the block itself knows better
                bool instead = be.OnTesselation(got, capi.Tesselator);
                mesh = got.Mesh;
                // The game draws its axles and gears apart, all at once, but not here. A chest that draws nothing is drawing its lid.
                if (instead && mesh == null && be.GetBehavior<BEBehaviorMPBase>() != null) return false;
                if (instead) return mesh != null || be.Pos.dimension == Berths.Dim;
                if (mesh == null) return false;
                if (capi.TesselatorManager.GetDefaultBlockMesh(block) is { VerticesCount: > 0 } usual) got.AddMeshData(usual, 1);
                mesh = got.Mesh;
                return true;
            }
            catch { return mesh != null; }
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

        sealed class Daylight
        {
            readonly float[] sun; readonly int x0, y0, z0, nx, ny, nz;

            public Daylight(HashSet<(int, int, int)> dark, Vec3d lo, Vec3d hi)
            {
                (x0, y0, z0) = ((int)lo.X - 2, (int)lo.Y - 2, (int)lo.Z - 2);
                (nx, ny, nz) = ((int)hi.X - x0 + 2, (int)hi.Y - y0 + 2, (int)hi.Z - z0 + 2);
                // Every block that is placed aboard has this done again, for the whole ship, in the middle of a frame. So it runs on plain tables, and only from where light meets shade.
                sun = new float[nx * ny * nz]; var shut = new bool[sun.Length]; int row = nx, floor = nx * nz;
                foreach (var (x, y, z) in dark) { int a = x - x0, b = y - y0, c = z - z0; if (a >= 0 && b >= 0 && c >= 0 && a < nx && b < ny && c < nz) shut[b * floor + c * row + a] = true; }
                for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
                {
                    bool rim = x == 0 || z == 0 || x == nx - 1 || z == nz - 1, open = true;
                    for (int i = (ny - 1) * floor + z * row + x; i >= 0; i -= floor) { if (shut[i]) { open = false; continue; } if (open || rim) sun[i] = 1; }
                }
                var q = new int[sun.Length]; var waits = new bool[sun.Length]; int head = 0, tail = 0, held = 0; void Put(int i) { if (waits[i]) return; waits[i] = true; q[tail] = i; if (++tail == q.Length) tail = 0; held++; }
                for (int y = 0, i = 0; y < ny; y++) for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++, i++)
                    if (sun[i] == 1 && (x > 0 && Dim(i - 1) || x < nx - 1 && Dim(i + 1) || z > 0 && Dim(i - row) || z < nz - 1 && Dim(i + row) || y > 0 && Dim(i - floor) || y < ny - 1 && Dim(i + floor))) Put(i);
                bool Dim(int k) => !shut[k] && sun[k] < 1;
                while (held > 0)
                {
                    int i = q[head]; if (++head == q.Length) head = 0; held--; waits[i] = false; float s = sun[i] - .055f; if (s <= 0) continue; int x = i % nx, z = i / nx % nz, y = i / floor;
                    if (x > 0) Reach(i - 1); if (x < nx - 1) Reach(i + 1); if (z > 0) Reach(i - row); if (z < nz - 1) Reach(i + row); if (y > 0) Reach(i - floor); if (y < ny - 1) Reach(i + floor);
                    void Reach(int k) { if (shut[k] || sun[k] >= s) return; sun[k] = s; Put(k); }
                }
            }

            public float At(int x, int y, int z)
            {
                int a = x - x0, b = y - y0, c = z - z0;
                return a < 0 || b < 0 || c < 0 || a >= nx || b >= ny || c >= nz ? 1 : sun[(b * nz + c) * nx + a];
            }

            public void Compare(Daylight was, Action<int, int, int> differs)
            {
                for (int i = 0; i < sun.Length; i++)
                {
                    int x = i % nx + x0, y = i / (nx * nz) + y0, z = i / nx % nz + z0;
                    if (System.Math.Abs(sun[i] - was.At(x, y, z)) > .01f) differs(x, y, z);
                }
            }
        }

        static double Lit(double sun) => .28 + .72 * System.Math.Pow(sun, 1.3);

        /// <summary>How bright it is at a place aboard, for things that draw themselves there.</summary>
        public float ShadeAt(Vec3d at)
        {
            if (day == null) return 1;
            int x = (int)System.Math.Floor(at.X), y = (int)System.Math.Floor(at.Y), z = (int)System.Math.Floor(at.Z);
            float sun = day.At(x, y, z);
            if (dark.Contains((x, y, z))) foreach (var f in BlockFacing.ALLFACES) sun = System.Math.Max(sun, day.At(x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z));
            return (float)Lit(sun);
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
                    int px = (int)System.Math.Floor(x + a * .3 + ux * s + wx * t), py = (int)System.Math.Floor(y + b * .3 + uy * s + wy * t), pz = (int)System.Math.Floor(z + c * .3 + uz * s + wz * t);
                    if (dark.Contains((px, py, pz))) shut++; else { open++; light += day.At(px, py, pz); }
                }
                double lit = open == 0 ? .5 : Lit(light / open);
                if (corners) lit *= 1 - .42 * shut / 4.0;
                for (int k = 0; k < 3; k++) m.Rgba[v * 4 + k] = (byte)(m.Rgba[v * 4 + k] * lit);
            }
        }
    }
}
