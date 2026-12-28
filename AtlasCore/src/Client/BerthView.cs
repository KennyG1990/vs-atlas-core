using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace AtlasCore.Client
{
    /// <summary>
    /// The player's side of a berth: the game loads its blocks like any others, and here they are kept out of the world's own drawing and drawn, lit, heard and used where the ship is.
    /// </summary>
    internal static class BerthView
    {
        static ICoreClientAPI capi;
        static ClientMain game;
        static readonly object gate = new();
        static readonly HashSet<(int Cx, int Cy, int Cz)> stirred = new(), arrived = new();
        static readonly HashSet<(int Berth, int X, int Y, int Z)> redraw = new();
        static readonly List<(int Berth, Action Then)> whenDrawn = new();

        public static void Install(Harmony h, ICoreClientAPI api)
        {
            capi = api;
            game = (ClientMain)api.World;
            lock (gate) { stirred.Clear(); arrived.Clear(); redraw.Clear(); whenDrawn.Clear(); }
            sounds.Clear();
            inside = null; depth = 0; now = null;
            api.Event.BlockChanged += (pos, _) => Touch(pos);
            api.Event.RegisterAsyncParticleSpawner(Smoke);

            void Hook(Type t, string name, Type[] args, string prefix = null, string postfix = null, string finalizer = null) =>
                BerthPatches.Hook(h, t == null ? null : AccessTools.Method(t, name, args), t?.Name + "." + name, typeof(BerthView), prefix, postfix, finalizer);

            // Blocks that came or changed.
            Hook(typeof(ClientWorldMap), "MarkChunkDirty", null, nameof(InsteadOfTesselation));
            Hook(typeof(ClientEventManager), "TriggerChunkLoaded", null, nameof(ChunkCame));
            Hook(typeof(BlockAccessorMovable), "ReceiveClientChunk", null, nameof(OutsideBerths));
            Hook(typeof(SystemClientTickingBlocks), "OnBlockChanged", null, nameof(NotAboard));

            // Using them.
            var mouse = AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions");
            Hook(mouse, "OnGameTick", null, nameof(StepIn), finalizer: nameof(StepOut));
            Hook(mouse, "HandleMouseInteractionsBlockSelected", null, nameof(StepIn), finalizer: nameof(StepOut));
            Hook(mouse, "UpdateCurrentSelection", null, nameof(LookFromOutside), finalizer: nameof(BackInside));

            // Seeing them.
            Hook(typeof(ClientEventManager), "RegisterRenderer", new[] { typeof(IRenderer), typeof(EnumRenderStage), typeof(string) }, nameof(WrapNew));
            Hook(typeof(ClientEventManager), "UnregisterRenderer", null, nameof(WrapOld));
            Hook(typeof(RenderOrderReservation), "Conflicts", null, nameof(Unwrap));
            Hook(typeof(ShaderProgramBase), "UniformMatrix", new[] { typeof(string), typeof(float[]) }, nameof(Turned));
            Hook(typeof(FrustumCulling), "SphereInFrustum", null, nameof(RealSphere));
            Hook(typeof(MatrixToolsd), "Project", null, nameof(RealProject));
            Hook(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemSelectedBlockOutline"), "OnRenderFrame3DPost", null, nameof(BeforeOutline), finalizer: nameof(AfterOutline));
            Hook(typeof(WorldMap), "GetLightRGBSVec4f", null, nameof(RealLight));
            Hook(typeof(WorldMap), "GetLightRGBsAsInt", null, nameof(RealLightInt));

            Hook(typeof(NetworkAPI), "SendPlayerPositionPacket", null, nameof(LookFromOutside), finalizer: nameof(BackInside));        // a click sends it along: the server must hear where they really are
            Hook(typeof(Entity), "FromBytes", new[] { typeof(System.IO.BinaryReader), typeof(bool) }, nameof(BeforeRefresh), nameof(AfterRefresh));

            // Hearing them, and the smoke.
            Hook(typeof(ClientMain), "PlaySoundAtInternal", null, nameof(RealSound));
            Hook(typeof(ClientMain), "LoadSound", null, nameof(BeforeSound), nameof(AfterSound));
            BerthParticles.Install(h);
            foreach (string what in BerthPatches.Missing) api.Logger.Error($"[atlasphysics] {what} is not where it was in this version of the game. Something aboard moving ships will not work.");
        }

        // ------------------------------------------------------------ what the ship is made of

        static void Touch(BlockPos pos)
        {
            if (pos == null || pos.dimension != Berths.Dim || !Berths.South(pos.Z)) return;
            int n = Berths.NumberAt(pos.X, pos.Z);
            lock (gate) redraw.Add((n, pos.X - Berths.X0(n), pos.Y - Berths.Mid, pos.Z - Berths.Z0(n)));
        }

        static bool InsteadOfTesselation(int cx, int cy, int cz, Action OnRetesselated)
        {
            if (cy / 1024 != Berths.Dim || !Berths.South(cz * 32.0)) return true;
            lock (gate)
            {
                stirred.Add((cx, cy, cz));
                if (OnRetesselated != null) whenDrawn.Add((Berths.NumberAt(cx * 32, cz * 32), OnRetesselated));
            }
            return false;
        }

        static void ChunkCame(Vec3i chunkpos)
        {
            if (chunkpos.Y / 1024 == Berths.Dim && Berths.South(chunkpos.Z * 32.0)) lock (gate) arrived.Add((chunkpos.X, chunkpos.Y, chunkpos.Z));
        }

        static bool OutsideBerths(BlockAccessorMovable __instance) => __instance.subDimensionId / 4096 < Berths.FirstRow;
        static bool NotAboard(BlockPos pos) => pos == null || pos.dimension != Berths.Dim || !Berths.South(pos.Z);

        /// <summary>Whether the blocks around this one have arrived here.</summary>
        public static bool Here(SubGridBody body, int x, int y, int z) => body.Berth != 0 && capi.World.BlockAccessor.GetChunkAtBlockPos(Berths.Pos(body.Berth, x, y, z)) != null;

        /// <summary>A body has got its berth. Some of the berth's chunks may have come before the news of it.</summary>
        public static void Moored(SubGridBody body)
        {
            var a = Berths.Pos(body.Berth, (int)body.LocalMin.X, (int)body.LocalMin.Y, (int)body.LocalMin.Z); var b = Berths.Pos(body.Berth, (int)body.LocalMax.X, (int)body.LocalMax.Y, (int)body.LocalMax.Z);
            lock (gate)
                for (int cx = a.X / 32; cx <= b.X / 32; cx++)
                    for (int cy = a.InternalY / 32; cy <= b.InternalY / 32; cy++)
                        for (int cz = a.Z / 32; cz <= b.Z / 32; cz++) arrived.Add((cx, cy, cz));
        }

        static readonly int[] ids = new int[32 * 32 * 32];

        /// <summary>
        /// Once a frame: what changed in the berths becomes part of the ships. Tells the renderer which cells have to be drawn anew although their block is the same,
        /// and whom to tell when that is done.
        /// </summary>
        public static void Follow(SideRegistry reg, Action<SubGridBody, HashSet<(int, int, int)>> dirty)
        {
            List<(int Cx, int Cy, int Cz)> chunks = null; List<(int Berth, int X, int Y, int Z)> cells = null; HashSet<(int, int, int)> fresh = null;
            lock (gate)
            {
                if (stirred.Count + arrived.Count + redraw.Count == 0) return;
                fresh = new(arrived);
                stirred.UnionWith(arrived);
                chunks = stirred.ToList(); cells = redraw.ToList();
                stirred.Clear(); arrived.Clear(); redraw.Clear();
            }
            var anew = new Dictionary<SubGridBody, HashSet<(int, int, int)>>();
            HashSet<(int, int, int)> Of(SubGridBody b) => anew.TryGetValue(b, out var s) ? s : anew[b] = new();
            foreach (var c in chunks)
            {
                if (Berths.At(EnumAppSide.Client, c.Cx * 32, c.Cz * 32) is not { } body) continue;       // when the body comes, Moored asks for this chunk again
                if (game.WorldMap.GetChunk(c.Cx, c.Cy, c.Cz) is not WorldChunk chunk) continue;
                var set = Of(body);
                int x0 = c.Cx * 32 - Berths.X0(body.Berth), y0 = c.Cy * 32 - Berths.InternalY - Berths.Mid, z0 = c.Cz * 32 - Berths.Z0(body.Berth);
                Array.Clear(ids);
                foreach (var (x, y, z, id, own) in body.Looks())
                {
                    int dx = x - x0, dy = y - y0, dz = z - z0;
                    if ((dx | dy | dz) < 0 || dx > 31 || dy > 31 || dz > 31) continue;
                    ids[(dy * 32 + dz) * 32 + dx] = id;
                    if (own && fresh.Contains((c.Cx, c.Cy, c.Cz))) set.Add((x, y, z));                     // it draws itself, and until now only from what it was
                }
                chunk.Unpack();
                List<(int, int, int, string)> changes = null;
                var data = (ChunkData)chunk.Data;
                for (int i = 0; i < ids.Length; i++)
                {
                    int id = data.GetSolidBlock(i);
                    if (id != ids[i]) (changes ??= new()).Add((x0 + (i & 31), y0 + (i >> 10), z0 + (i >> 5 & 31), id == 0 ? null : game.Blocks[id].Code.ToString()));
                }
                if (changes != null) { body.Adopt(changes); body.News.Clear(); }
            }
            foreach (var (n, x, y, z) in cells)
                if (reg.Berthed.TryGetValue(n, out var id) && reg.Bodies.TryGetValue(id, out var body)) Of(body).Add((x, y, z));
            foreach (var (body, set) in anew)
            {
                body.Reshape((x, y, z) =>
                {
                    var pos = Berths.Pos(body.Berth, x, y, z);
                    var block = capi.World.BlockAccessor.GetBlock(pos);
                    if (block.Id == 0) return null;                                                      // not here yet
                    try { return block.GetCollisionBoxes(capi.World.BlockAccessor, pos) ?? Array.Empty<Cuboidf>(); } catch { return block.CollisionBoxes; }
                });
                dirty(body, set);
            }
        }

        /// <summary>The ship in this berth is drawn as it is now. A chest waits for that before its lid stops being drawn apart.</summary>
        public static void Drawn(int berth)
        {
            List<Action> then = null;
            lock (gate)
            {
                if (whenDrawn.Count == 0) return;
                then = whenDrawn.Where(w => w.Berth == berth).Select(w => w.Then).ToList();
                whenDrawn.RemoveAll(w => w.Berth == berth);
            }
            foreach (var t in then) t();
        }

        /// <summary>Clears any pending draw callbacks for a berth whose body was removed or replaced before finishing draw.</summary>
        public static void ClearPending(int berth)
        {
            if (berth == 0) return;
            lock (gate) whenDrawn.RemoveAll(w => w.Berth == berth);
        }

        // ------------------------------------------------------------ using

        static Berths.Stay inside; static int depth;

        static SubGridBody Aimed()
        {
            var e = game.EntityPlayer;
            if (e == null) return null;
            if (e.Controls.HandUse != EnumHandInteract.None && Berths.At(EnumAppSide.Client, e.Controls.HandUsingBlockSel?.Position) is { } used) return used;
            return Berths.At(EnumAppSide.Client, e.BlockSelection?.Position);
        }

        static void StepIn() { if (depth++ == 0) inside = Berths.Enter(game.EntityPlayer, Aimed()); }
        static void StepOut() { if (--depth > 0) return; depth = 0; Berths.Leave(inside); inside = null; }
        static void LookFromOutside() { Berths.Leave(inside); inside = null; }
        static void BackInside() { if (depth > 0) inside = Berths.Enter(game.EntityPlayer, Aimed()); }

        /// <summary>
        /// Now and then, after using something for example, the server sends a whole new copy of the player, with the place and the speed
        /// it last knew. That place lies behind on a moving deck. Where this player stands is for this game to say.
        /// </summary>
        static void BeforeRefresh(Entity __instance, bool isSync, out EntityPos __state) =>
            __state = isSync && __instance == game?.EntityPlayer && AtlasGridRegistry.ForSide(EnumAppSide.Client)?.EntityCarriers.ContainsKey(__instance.EntityId) == true ? __instance.Pos.Copy() : null;

        static void AfterRefresh(Entity __instance, EntityPos __state)
        {
            if (__state != null && __instance.Pos.SquareDistanceTo(__state) < 16 * 16) __instance.Pos.SetFrom(__state);          // farther than that, they have been taken somewhere else
        }

        // ------------------------------------------------------------ seeing

        /// <summary>While something of a berth is drawn: how the ship lies, seen from the camera.</summary>
        sealed class Sight { public float[] Turn, View, ViewBack, Lens, LensBack; public bool Shadow; public Aboard Who; public double X, Y, Z; }
        static Sight now;

        static Sight Begin(SubGridBody body, bool internalY, bool shadow, Aboard who)
        {
            var cam = game.EntityPlayer.CameraPos; var r = capi.Render; var l = body.WorldToLocal(cam);
            var s = new Sight { X = cam.X, Y = cam.Y, Z = cam.Z, Shadow = shadow, Who = who, Turn = Mat4f.Create() };
            body.RotationQuat.ToMat4f(s.Turn);
            s.View = (float[])(shadow ? r.CurrentModelviewMatrix : r.CameraMatrixOriginf).Clone();
            s.ViewBack = Mat4f.Invert(new float[16], s.View);
            if (shadow)
            {
                s.Lens = Mat4f.Mul(new float[16], (float[])r.CurrentProjectionMatrix.Clone(), s.View);
                s.LensBack = Mat4f.Invert(new float[16], s.Lens);
            }
            cam.Set(Berths.X0(body.Berth) + l.X, Berths.Mid + l.Y + (internalY ? Berths.InternalY : 0), Berths.Z0(body.Berth) + l.Z);
            return now = s;
        }

        static void End(Sight s)
        {
            now = null;
            if (s != null) game.EntityPlayer.CameraPos.Set(s.X, s.Y, s.Z);
        }

        /// <summary>What was placed as if the ship lay level and still is turned the way the ship lies.</summary>
        static void Turned(string uniformName, ref float[] matrix)
        {
            if (now is not { } s || matrix is not { Length: 16 }) return;
            float[] to, back;
            switch (uniformName)
            {
                case "modelMatrix": to = back = null; break;
                case "modelViewMatrix": (to, back) = (s.View, s.ViewBack); break;
                case "mvpMatrix": if (s.Lens == null) return; (to, back) = (s.Lens, s.LensBack); break;
                default: return;
            }
            var m = back == null ? (float[])matrix.Clone() : Mat4f.Mul(new float[16], back, matrix);
            // Some things measure their height within the dimension, some with the dimension counted in. The first look at one tells which.
            if (System.Math.Abs(m[13]) > 16384) { if (s.Who != null) s.Who.InternalY = m[13] > 0; m[13] -= System.Math.Sign(m[13]) * Berths.InternalY; }
            m = Mat4f.Mul(new float[16], s.Turn, m);
            matrix = to == null ? m : Mat4f.Mul(new float[16], to, m);
        }

        /// <summary>Lids, flames, the work on an anvil: whatever draws itself at a place in a berth is drawn at that place on the ship.</summary>
        sealed class Aboard : IRenderer
        {
            public readonly IRenderer Inner; readonly double x, z; public bool InternalY; int failed;
            public Aboard(IRenderer inner, Vec3d at) { Inner = inner; (x, z) = (at.X, at.Z); InternalY = at.Y >= Berths.InternalY; }
            public double RenderOrder => Inner.RenderOrder;
            public int RenderRange => Inner.RenderRange;
            public void OnRenderFrame(float dt, EnumRenderStage stage)
            {
                if (failed > 5 || Berths.At(EnumAppSide.Client, x, z) is not { } body) return;
                var was = now; var s = Begin(body, InternalY, stage is EnumRenderStage.ShadowFar or EnumRenderStage.ShadowNear, this);
                try { Inner.OnRenderFrame(dt, stage); }
                catch (Exception e) { if (++failed == 1) capi.Logger.Error($"[atlasphysics] {Inner.GetType().Name} cannot be drawn aboard: {e}"); }
                finally { End(s); now = was; }
            }
            public void Dispose() => Inner.Dispose();
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IRenderer, Aboard> wrapped = new();
        static readonly Dictionary<Type, System.Reflection.FieldInfo[]> placeFields = new();

        static Vec3d PlaceOf(IRenderer r)
        {
            var t = r.GetType();
            if (!placeFields.TryGetValue(t, out var fields))
            {
                var all = new List<System.Reflection.FieldInfo>();
                for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                    all.AddRange(c.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
                        .Where(f => f.FieldType == typeof(BlockPos) || f.FieldType == typeof(Vec3d) || typeof(BlockEntity).IsAssignableFrom(f.FieldType)));
                placeFields[t] = fields = all.ToArray();
            }
            foreach (var f in fields)
            {
                var v = f.GetValue(r);
                if ((v as BlockPos ?? (v as BlockEntity)?.Pos) is { } p) { if (p.dimension == Berths.Dim && Berths.South(p.Z)) return new Vec3d(p.X, p.Y, p.Z); }
                else if (v is Vec3d d && Berths.South(d.Z)) return d;
            }
            return null;
        }

        static void WrapNew(ref IRenderer handler, EnumRenderStage stage)
        {
            if (handler == null || handler is Aboard || stage == EnumRenderStage.Ortho) return;
            if (!wrapped.TryGetValue(handler, out var a))
            {
                if (PlaceOf(handler) is not { } at) return;
                wrapped.Add(handler, a = new Aboard(handler, at));
            }
            handler = a;
        }

        static void WrapOld(ref IRenderer handler, EnumRenderStage stage)
        {
            if (handler != null && stage != EnumRenderStage.Ortho && wrapped.TryGetValue(handler, out var a)) handler = a;
        }

        /// <summary>Some helpers, those for signs among them, have a place in the drawing order that only their own kind may use.</summary>
        static void Unwrap(ref IRenderer handler) { if (handler is Aboard a) handler = a.Inner; }

        static void BeforeOutline(out Sight __state) => __state = Berths.At(EnumAppSide.Client, game.BlockSelection?.Position) is { } body ? Begin(body, true, false, null) : null;
        static void AfterOutline(Sight __state) { if (__state != null) End(__state); }

        static void RealSphere(ref double x, ref double y, ref double z)
        {
            if (Berths.South(z) && Berths.Real(EnumAppSide.Client, x, y, z, out _, out var w)) (x, y, z) = (w.X, w.Y, w.Z);
        }

        static void RealProject(ref Vec3d pos)
        {
            if (pos != null && Berths.South(pos.Z) && Berths.Real(EnumAppSide.Client, pos.X, pos.Y, pos.Z, out _, out var w)) pos = w;
        }

        /// <summary>How much daylight falls on a place aboard, as the ship itself is drawn. Set by the renderer.</summary>
        public static System.Func<SubGridBody, Vec3d, float> Shade;

        static bool RealLight(WorldMap __instance, int posX, int posY, int posZ, ref Vec4f __result)
        {
            if (!Berths.South(posZ) || Berths.At(EnumAppSide.Client, posX, posZ) is not { } body) return true;
            var l = Berths.ToLocal(body, posX + .5, posY + .5, posZ + .5); var w = Above(body);
            var v = __instance.GetLightRGBSVec4f((int)w.X, (int)System.Math.Clamp(w.Y, 1, __instance.MapSizeY - 1), (int)w.Z); float k = Shade?.Invoke(body, l) ?? 1;
            __result = new Vec4f(v.R * k, v.G * k, v.B * k, v.A * k);
            return false;
        }

        static bool RealLightInt(WorldMap __instance, int posX, int posY, int posZ, ref int __result)
        {
            if (!Berths.South(posZ) || Berths.At(EnumAppSide.Client, posX, posZ) is not { } body) return true;
            var w = body.LocalToWorld(Berths.ToLocal(body, posX + .5, posY + .5, posZ + .5));
            __result = __instance.GetLightRGBsAsInt((int)w.X, (int)System.Math.Clamp(w.Y, 1, __instance.MapSizeY - 1), (int)w.Z);
            return false;
        }

        /// <summary>The ship is lit by the daylight just above it. What it shades itself is in its own drawing.</summary>
        public static Vec3d Above(SubGridBody body) => body.LocalToWorld(new Vec3d(body.LocalCenterOfMass.X, body.LocalMax.Y + .5, body.LocalCenterOfMass.Z));

        // ------------------------------------------------------------ hearing

        static readonly List<(ILoadedSound Sound, Guid Body, Vec3d Local)> sounds = new();

        static void RealSound(ref double x, ref double y, ref double z)
        {
            if (Berths.South(z) && Berths.Real(EnumAppSide.Client, x, y, z, out _, out var w)) (x, y, z) = (w.X, w.Y, w.Z);
        }

        static void BeforeSound(SoundParams sound, out (Guid, Vec3d)? __state)
        {
            __state = null;
            if (sound?.Position is not { } p || !Berths.South(p.Z) || Berths.At(EnumAppSide.Client, p.X, p.Z) is not { } body) return;
            var l = Berths.ToLocal(body, p.X, p.Y, p.Z); var w = body.LocalToWorld(l);
            __state = (body.Id, l);
            sound.Position = new Vec3f((float)w.X, (float)w.Y, (float)w.Z);
        }

        static void AfterSound(ILoadedSound __result, (Guid Body, Vec3d Local)? __state)
        {
            if (__result != null && __state is { } s) sounds.Add((__result, s.Body, s.Local));
        }

        /// <summary>A fire crackles where it burns, also while the ship flies past.</summary>
        public static void MoveSounds(SideRegistry reg)
        {
            for (int i = sounds.Count - 1; i >= 0; i--)
            {
                var (sound, id, local) = sounds[i];
                if (sound.IsDisposed || !reg.Bodies.TryGetValue(id, out var body)) { sounds.RemoveAt(i); continue; }
                var w = body.LocalToWorld(local);
                sound.SetPosition((float)w.X, (float)w.Y, (float)w.Z);
            }
        }

        // ------------------------------------------------------------ smoke, flames and sparks

        sealed record Ticker(Block Block, BlockPos Pos, long Since);
        static volatile Ticker[] tickers = Array.Empty<Ticker>();
        static long tickersAt;

        /// <summary>Which blocks aboard give off smoke or sparks of themselves. The game looks for such blocks only around the player's place in the world.</summary>
        public static void FindTickers(SideRegistry reg, bool changed)
        {
            long ms = capi.ElapsedMilliseconds;
            if (!changed && ms - tickersAt < 2000) return;
            tickersAt = ms;
            var eye = game.EntityPlayer.CameraPos; var old = tickers.ToDictionary(t => t.Pos, t => t); var list = new List<Ticker>();
            foreach (var body in reg.Bodies.Values)
            {
                if (body.Berth == 0 || body.Position.DistanceTo(eye) > body.BoundingRadius + 40) continue;
                foreach (var (x, y, z, id, _) in body.Looks())
                {
                    var block = id > 0 ? game.Blocks[id] : null; var pos = Berths.Pos(body.Berth, x, y, z);
                    try { if (block == null || !block.ShouldReceiveClientParticleTicks(game, game.player, pos, out _)) continue; } catch { continue; }
                    if (capi.World.BlockAccessor.GetChunkAtBlockPos(pos) != null) list.Add(old.TryGetValue(pos, out var t) && t.Block == block ? t : new Ticker(block, pos, ms));
                }
            }
            tickers = list.ToArray();
        }

        static bool Smoke(float dt, IAsyncParticleManager manager)
        {
            var list = tickers;
            if (list.Length == 0) return true;
            long ms = capi.ElapsedMilliseconds;
            foreach (var t in list)
                try { t.Block.OnAsyncClientParticleTick(manager, t.Pos, 1, (ms - t.Since) / 1000f); } catch { }
            return true;
        }
    }
}
