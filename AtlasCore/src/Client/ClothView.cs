using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    /// <summary>Cloth on a player's screen. Its folds are worked out here and nowhere else: from the server it only knows where the corners are tied and what has torn.</summary>
    internal sealed class ClothView : IRenderer
    {
        const double Step = .025, Far = 160;
        sealed class Track { public double Owed; public V3[] Were; public MeshRef Mesh; public int Room, RoomI; public V3 From; public Vec4f Light = new(1, 1, 1, 1); public double Lit = -9; public bool Fresh, Drawn; public void Drop() => Mesh?.Dispose(); }

        readonly ICoreClientAPI capi; readonly Dictionary<Guid, Track> tracks = new(); readonly float[] model = Mat4f.Create(), mvp = Mat4f.Create(); readonly MeshData mesh = new(1024, 1536, false, true, true, true); readonly Dictionary<string, TextureAtlasPosition> skins = new();
        Cloth trial; readonly Track trialOn = new();
        /// <summary>For tests only: 1 casts no shadow, 2 lights every cell by itself.</summary>
        internal static int Shade;

        public double RenderOrder => .461; public int RenderRange => 256;
        public ClothView(ICoreClientAPI capi) { this.capi = capi; foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.RegisterRenderer(this, s, "atlasphysics-cloth"); }
        static SideRegistry Reg => AtlasGridRegistry.ForSide(EnumAppSide.Client);

        public void StartOver(List<AtlasClothDto> all) { foreach (var t in tracks.Values) t.Drop(); tracks.Clear(); if (all != null) foreach (var d in all) Take(d); }

        void Take(AtlasClothDto d)
        {
            if (Cloth.Unpack(d) is not { } c) return;
            // Tied differently or torn, but still the same cloth on screen: it moves on from where it is.
            if (Reg.Cloths.TryGetValue(c.Id, out var old) && old.Seen is { } seen) { c.Seen = seen; Rip(c); } else if (tracks.TryGetValue(c.Id, out var t)) t.Were = null;
            Reg.Cloths[c.Id] = c;
        }

        public void Receive(AtlasClothsPacket m)
        {
            if (m == null || Reg == null) return; if (m.Cloths != null) foreach (var d in m.Cloths) Take(d);
            if (m.Gone != null) foreach (var g in m.Gone) if (Guid.TryParse(g, out var id)) { Reg.Cloths.TryRemove(id, out _); if (tracks.Remove(id, out var t)) t.Drop(); }
        }

        /// <summary>The same holes in the fine net as in the coarse one.</summary>
        static void Rip(Cloth c) { var (s, n) = (c.Seen, c.Net); if (!n.Torn) return; for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++) if (!n.Whole[(int)((v + .5) / s.V * n.V) * n.U + (int)((u + .5) / s.U * n.U)] && s.Whole[v * s.U + u]) s.Tear(v * s.U + u); }

        /// <summary>Shows how a piece would hang between these corners and a last one that is still being chosen. Null takes it away.</summary>
        public ICloth Try(ClothSpec spec, IReadOnlyList<RopeEnd> corners, Vec3d last, double slack)
        {
            if (spec == null || corners == null || corners.Count + (last != null ? 1 : 0) is < 3 or > 4) { trial = null; return null; }
            var ends = corners.ToList(); if (last != null) ends.Add(RopeEnd.ToWorld(last, null)); var at = new V3[4]; for (int k = 0; k < 4; k++) { if (Knot(ends[System.Math.Min(k, ends.Count - 1)]) is not { } p) { trial = null; return null; } at[k] = p; }
            if (trial == null || trial.Ends.Distinct().Count() != ends.Count || Enumerable.Range(0, 4).Any(k => (trial.Cut[k] - at[k]).Length > .12)) { trial = new Cloth(spec, ends, at, slack); (trialOn.Were, trialOn.Owed) = (null, .5); }
            return trial;
        }

        // ------------------------------------------------------------ bags that fill

        sealed class Bag : IDisposable
        {
            public ClothSpec Spec; public Sheet S; public V3 Mouth; public double Room, High, Was; public System.Func<double> Share; public List<(int, V3, V3)> Foot; public readonly Track T = new(); public List<Bag> From;
            public void Dispose() { From.Remove(this); T.Drop(); }
        }
        readonly List<Bag> bags = new();

        public IDisposable Show(ClothSpec spec, Vec3d mouth, IReadOnlyList<Vec3d> rings, double turn, System.Func<double> share, bool full)
        {
            if (spec == null || rings == null || rings.Count < 3) return null; var m = Rope.Of(mouth); double far = rings.Max(r => System.Math.Max(r.X, r.Z)); int around = System.Math.Clamp((int)(far * 2), 16, 36);
            var s = Sheet.Bag(m, around, rings.Select(r => (r.Y, r.X, r.Z)).ToList(), spec.KgPerArea, spec.Breaks, spec.Stretch); double c = System.Math.Cos(turn), q = System.Math.Sin(turn); if (turn != 0) for (int i = 0; i < s.Points; i++) { var d = s.P[i] - m; s.P[i] = m + new V3(d.X * c - d.Z * q, d.Y, d.X * q + d.Z * c); }
            var b = new Bag { Spec = spec, S = s, Mouth = m, Room = System.Math.Max(1, s.Room()), High = rings[^1].Y, Share = share, From = bags, Was = full ? 1 : 0 }; b.Foot = Enumerable.Range(0, around).Select(u => (s.At(u, 0), s.P[s.At(u, 0)], new V3())).ToList(); s.Hold(b.Foot);
            if (full) s.Stands(m); else { s.Heap(m, (int)(m.X * 31 + m.Z), new V3(-c, 0, -q)); b.T.Owed = 2; b.T.Fresh = true; }
            bags.Add(b); return b;
        }

        void Move(Bag b, double dt)
        {
            var t = b.T; var s = b.S; t.Owed = System.Math.Min(t.Owed + dt, t.Fresh ? 2 : .1); int steps = (int)(t.Owed / Step); if (steps == 0) return; t.Owed -= steps * Step; t.Fresh = false;
            double share = System.Math.Clamp(b.Share?.Invoke() ?? 0, 0, 1); var w = capi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(b.Mouth.X, b.Mouth.Y + 4, b.Mouth.Z)); var wind = new V3(w.X, 0, w.Z) * Air.StiffWind; if (wind.Length > 7) wind *= 7 / wind.Length;      // a crew holds it by its ropes, and does not try in a storm
            if (share < .02 && s.Rest > 3 && wind.Length < 2) { t.Owed = 0; return; } s.Fill(share);
            for (int i = 0; i < steps; i++) s.Step(Step, wind, 1.2, Solids); if (!s.P.All(p => p.Sound)) { b.Dispose(); return; } t.Drawn = false;
        }

        V3? Knot(RopeEnd e) => e.Tie switch
        {
            RopeTie.World => Rope.Of(e.At),
            RopeTie.Body when Reg.Bodies.TryGetValue(e.BodyId, out var b) => Rope.Of(b.LocalToWorld(e.At)),
            RopeTie.Hand when capi.World.GetEntityById(e.EntityId) is { } who => RopeYard.Hand(who),
            _ => null
        };

        // ------------------------------------------------------------ how it moves

        void Move(Cloth c, Track t, double dt, double away)
        {
            var now = new V3?[4]; for (int k = 0; k < 4; k++) now[k] = Knot(c.Ends[k]);
            if (c.Seen == null) { c.Seen = c.Weave(.6, 16); Rip(c); t.Were = null; }
            if (t.Were != null && Enumerable.Range(0, 4).Any(k => now[k] is { } p && (p - t.Were[k]).Length > 12)) t.Were = null;
            if (t.Were == null)
            {
                // It comes into sight hanging, not falling: a second and a half of its life goes by at once.
                t.Were = new V3[4]; for (int k = 0; k < 4; k++) t.Were[k] = c.First(k, now); if (now.Any(p => p != null)) c.Seen.Spread(t.Were[0], t.Were[1], t.Were[2], t.Were[3], c.Slack); t.Owed = 1.5; t.Fresh = true;
            }
            bool moved = Enumerable.Range(0, 4).Any(k => now[k] is { } p && (p - t.Were[k]).Length > .001);
            t.Owed = System.Math.Min(t.Owed + dt, t.Fresh ? 1.5 : .1); double wait = away > 60 ? .1 : Step; if (t.Owed < wait) return;
            int steps = (int)(t.Owed / Step); t.Owed -= steps * Step; t.Fresh = false; var mid = c.Seen.P[c.Seen.At(c.Seen.U / 2, c.Seen.V / 2)]; var w = capi.World.BlockAccessor.GetWindSpeedAt(new Vec3d(mid.X, mid.Y, mid.Z)); double clock = capi.ElapsedMilliseconds / 1000.0;
            // What the game calls wind is even. Real wind comes in puffs, and those are what cloth shows.
            double puff = 1 + .18 * System.Math.Sin(clock * 2.1 + mid.X * .3) + .1 * System.Math.Sin(clock * 5.3 + mid.Z * .5), turn = .12 * System.Math.Sin(clock * 1.3 + mid.X * .2); var wind = new V3((w.X - w.Z * turn) * Air.StiffWind * puff, 0, (w.Z + w.X * turn) * Air.StiffWind * puff);
            if (!moved && c.Seen.Rest > 2 && wind.Length < 1) { t.Owed = 0; return; }
            double density = Air.Density(15, mid.Y - capi.World.SeaLevel); V3 At(int k, int i) => now[k] is { } p ? t.Were[k] + (p - t.Were[k]) * ((double)i / steps) : c.Seen.P[Cloth.Corner(c.Seen, k)];
            for (int i = 0; i < steps; i++) { int j = i; var from = Enumerable.Range(0, 4).Select(k => At(k, j)).ToArray(); c.Hold(c.Seen, k => now[k] == null ? null : At(k, j + 1), from, Step); c.Seen.Step(Step, wind, density, Solids); }
            for (int k = 0; k < 4; k++) if (now[k] is { } p) t.Were[k] = p; if (!c.Seen.P.All(p => p.Sound)) t.Were = null; t.Drawn = false;
        }

        readonly BlockPos at = new(0), beside = new(0);
        void Solids(V3 lo, V3 hi, List<RopeWall> into)
        {
            var ba = capi.World.BlockAccessor;
            for (int x = (int)System.Math.Floor(lo.X); x <= hi.X; x++) for (int z = (int)System.Math.Floor(lo.Z); z <= hi.Z; z++) for (int y = (int)System.Math.Floor(lo.Y); y <= hi.Y; y++)
            {
                at.Set(x, y, z); var b = ba.GetBlock(at, BlockLayersAccess.MostSolid); if (b == null || b.Id == 0 || b.IsLiquid() || b.GetCollisionBoxes(ba, at) is not { Length: > 0 } boxes) continue; int shut = 0;
                for (int s = 0; s < 6; s++) { var f = sides[s]; beside.Set(x + f.Normali.X, y + f.Normali.Y, z + f.Normali.Z); if (ba.GetBlock(beside, BlockLayersAccess.MostSolid) is { Id: not 0 } n && n.SideSolid[f.Opposite.Index]) shut |= 1 << s; }
                foreach (var c in boxes)
                {
                    if (c == null) continue; int s = shut; if (c.X1 > .01) s &= ~1; if (c.X2 < .99) s &= ~2; if (c.Y1 > .01) s &= ~4; if (c.Y2 < .99) s &= ~8; if (c.Z1 > .01) s &= ~16; if (c.Z2 < .99) s &= ~32;
                    into.Add(new RopeWall { Min = new V3(x + c.X1, y + c.Y1, z + c.Z1), Max = new V3(x + c.X2, y + c.Y2, z + c.Z2), Shut = s });
                }
            }
        }
        static readonly BlockFacing[] sides = { BlockFacing.WEST, BlockFacing.EAST, BlockFacing.DOWN, BlockFacing.UP, BlockFacing.NORTH, BlockFacing.SOUTH };

        // ------------------------------------------------------------ how it looks

        TextureAtlasPosition Skin(string path)
        {
            if (skins.TryGetValue(path ?? "", out var known)) return known;
            capi.BlockTextureAtlas.GetOrInsertTexture(new AssetLocation(path ?? "game:block/cloth/linen/plain"), out _, out var pos); return skins[path ?? ""] = pos ?? capi.BlockTextureAtlas.UnknownTexturePosition;
        }

        void Build(Cloth c, Track t, V3 eye) => Build(c.Seen, c.Spec.Texture, (c.Cut[1] - c.Cut[0]).Length / c.Seen.U, System.Math.Max((c.Cut[3] - c.Cut[0]).Length, (c.Cut[2] - c.Cut[1]).Length) / c.Seen.V, t, eye);
        void Build(Sheet s, string texture, double wide, double tall, Track t, V3 eye)
        {
            (wide, tall) = (System.Math.Min(1, wide), System.Math.Min(1, tall)); var skin = Skin(texture); mesh.Clear(); t.From = s.P[0]; float du = skin.x2 - skin.x1, dv = skin.y2 - skin.y1; const float Edge = .04f; var normal = new V3[s.Points];
            for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++)
            {
                int a = s.At(u, v), b = s.At(u + 1, v), d = s.At(u, v + 1), e = s.At(u + 1, v + 1); var n = (s.P[e] - s.P[a]).Cross(s.P[d] - s.P[b]); normal[a] += n; normal[b] += n; normal[d] += n; normal[e] += n;
            }
            for (int v = 0; v < s.V; v++) for (int u = 0; u < s.U; u++)
            {
                if (!s.Whole[v * s.U + u]) continue; int first = mesh.VerticesCount; var face = (s.P[s.At(u + 1, v + 1)] - s.P[s.At(u, v)]).Cross(s.P[s.At(u, v + 1)] - s.P[s.At(u + 1, v)]);
                for (int k = 0; k < 4; k++)
                {
                    // Every other cell shows the weave the other way round, so that it goes on without a seam.
                    int x = k is 1 or 2 ? 1 : 0, y = k >= 2 ? 1 : 0, i = s.At(u + x, v + y); var p = s.P[i] - t.From; var n = Shade == 2 ? face : normal[i]; if (n.Dot(eye - s.P[i]) < 0) n *= -1; n *= 1 / System.Math.Max(1e-9, n.Length);
                    mesh.AddVertexWithFlags((float)p.X, (float)p.Y, (float)p.Z, skin.x1 + du * (Edge + (float)wide * (1 - 2 * Edge) * ((u + x) % 2)), skin.y1 + dv * (Edge + (float)tall * (1 - 2 * Edge) * ((v + y) % 2)), -1, VertexFlags.PackNormal(n.X, n.Y, n.Z));
                }
                foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.AddIndex(first + i);
            }
            double now = capi.ElapsedMilliseconds / 1000.0; if (now - t.Lit > .7) { t.Lit = now; var ba = capi.World.BlockAccessor; float best = -1; foreach (var p in new[] { s.P[s.At(s.U / 2, s.V / 2)], s.P[0], s.P[s.Points - 1] }) { var l = ba.GetLightRGBs((int)System.Math.Floor(p.X), System.Math.Clamp((int)System.Math.Floor(p.Y), 1, ba.MapSizeY - 1), (int)System.Math.Floor(p.Z)); float f = System.Math.Max(l.A, System.Math.Max(l.R, System.Math.Max(l.G, l.B))); if (f > best) (best, t.Light) = (f, l); } }
            Upload(t); t.Drawn = true;
        }

        void Upload(Track t)
        {
            if (mesh.VerticesCount == 0) { t.Mesh?.Dispose(); t.Mesh = null; return; }
            if (t.Mesh == null || t.Mesh.Disposed || mesh.VerticesCount > t.Room || mesh.IndicesCount > t.RoomI)
            {
                t.Mesh?.Dispose(); t.Room = mesh.VerticesCount; t.RoomI = mesh.IndicesCount;
                t.Mesh = capi.Render.UploadMesh(new MeshData(t.Room, t.RoomI, false, true, true, true) { VerticesCount = t.Room, IndicesCount = t.RoomI, XyzStatic = false, UvStatic = false, RgbaStatic = false, FlagsStatic = false, IndicesStatic = false });
            }
            capi.Render.UpdateMesh(t.Mesh, mesh);
        }

        long last;
        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (capi.World?.Player?.Entity is not { } me || Reg == null || Reg.Cloths.IsEmpty && trial == null && bags.Count == 0) return;
            var cam = me.CameraPos; var eye = new V3(cam.X, cam.Y, cam.Z); double view = System.Math.Min(Far, capi.World.Player.WorldData.DesiredViewDistance);
            var all = Reg.Cloths.Values.Select(c => (C: c, T: tracks.TryGetValue(c.Id, out var t) ? t : tracks[c.Id] = new Track())).ToList(); if (trial != null) all.Add((trial, trialOn));
            // The first stage of a frame moves it, whichever that is.
            long frame = capi.ElapsedMilliseconds; bool first = frame != last && !capi.IsGamePaused; double passed = last == 0 ? 0 : System.Math.Min(.1, (frame - last) / 1000.0); last = frame;
            bool shadow = stage != EnumRenderStage.Opaque; var render = capi.Render; IShaderProgram before = null, dark = null; IStandardShaderProgram prog = null; float[] both = null;
            var draw = new List<(Track T, string Texture, V3 At)>();
            foreach (var (c, t) in all)
            {
                var at = Knot(c.Ends[0]) ?? Knot(c.Ends[1]) ?? c.Seen?.P[0] ?? c.Cut[0]; double away = (at - eye).Length; if (away > view + 20) continue;
                if (first) Move(c, t, passed, away); if (c.Seen == null) continue; if (!t.Drawn) Build(c, t, eye); if (t.Mesh != null) draw.Add((t, c.Spec.Texture, at));
            }
            foreach (var b in bags.ToArray()) { if ((b.Mouth - eye).Length > view + 40) continue; if (first) Move(b, passed); if (!bags.Contains(b)) continue; if (!b.T.Drawn) Build(b.S, b.Spec.Texture, 1, 1, b.T, eye); if (b.T.Mesh != null) draw.Add((b.T, b.Spec.Texture, b.Mouth)); }
            foreach (var (t, texture, at) in draw)
            {
                if (shadow && Shade == 1) continue;
                Mat4f.Identity(model); Mat4f.Translate(model, model, (float)(t.From.X - cam.X), (float)(t.From.Y - cam.Y), (float)(t.From.Z - cam.Z));
                if (shadow)
                {
                    if (dark == null)
                    {
                        before = render.CurrentActiveShader; before?.Stop(); dark = capi.Shader.GetProgram(render.UseSSBOs ? (int)EnumShaderProgram.Chunkshadowmap_NoSSBOs : (int)EnumShaderProgram.Chunkshadowmap); dark.Use(); dark.Uniform("origin", 0f, 0f, 0f); render.GlDisableCullFace();
                        both = Mat4f.Mul(new float[16], (float[])render.CurrentProjectionMatrix.Clone(), render.CurrentModelviewMatrix);
                    }
                    dark.BindTexture2D("tex2d", Skin(texture).atlasTextureId, 0); dark.UniformMatrix("mvpMatrix", Mat4f.Mul(mvp, both, model)); render.RenderMesh(t.Mesh); continue;
                }
                if (prog == null)
                {
                    render.GlDisableCullFace(); prog = render.PreparedStandardShader((int)at.X, (int)at.Y, (int)at.Z); prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix; prog.AlphaTest = .05f; prog.TempGlowMode = 0; prog.RgbaGlowIn = new Vec4f(); prog.SsaoAttn = 0;
                }
                prog.RgbaLightIn = t.Light; prog.ModelMatrix = model; prog.Tex2D = Skin(texture).atlasTextureId; render.RenderMesh(t.Mesh);
            }
            prog?.Stop(); if (dark != null) { dark.Stop(); before?.Use(); } if (prog != null || dark != null) render.GlEnableCullFace();
        }

        public void Dispose() { foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.UnregisterRenderer(this, s); foreach (var t in tracks.Values) t.Drop(); trialOn.Drop(); foreach (var b in bags.ToArray()) b.Dispose(); tracks.Clear(); }
    }
}
