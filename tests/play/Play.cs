// Atlas Core played in the real game, with keys, by play.py. For testing only, never part of a release.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Runtime;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace AtlasPlay
{
    /// <summary>The server's side of the same game: builds the scenes, sails the ship and measures the bridge.</summary>
    public sealed class Yard : ModSystem
    {
        internal static ICoreServerAPI Api; internal static Guid Ship; internal static Vec3d Speed = new(); internal static double Turn, High; internal static Action Each;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 2;
        internal static IAtlasPhysicsApi Physics => (IAtlasPhysicsApi)Api.ObjectCache["atlasphysics.api"];
        internal static IServerPlayer Player => (IServerPlayer)Api.World.AllOnlinePlayers[0];
        internal static int Id(string code) => Api.World.GetBlock(new AssetLocation(code))?.Id ?? throw new Exception("no block " + code);
        public override void Dispose() { Api = null; Each = null; Ship = Guid.Empty; }

        public override void StartServerSide(ICoreServerAPI api)
        {
            Api = api; Ship = Guid.Empty; Each = null;
            api.Event.RegisterGameTickListener(_ => { Sail(); Each?.Invoke(); }, 10);
            // Nobody has joined yet: in the meantime the ship has gone on.
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                if (api.WorldManager.SaveGame.GetData("atlasplay.ship") is not { Length: 16 } id || Physics.GetBody(new Guid(id)) is not { } b) return;
                b.SetPose(b.Position.AddCopy(25, 4, 10), new AtlasQuatD(0, Math.Sin(.5), 0, Math.Cos(.5))); api.WorldManager.SaveGame.StoreData("atlasplay.ship", new byte[] { 0 }); api.WorldManager.SaveGame.StoreData("atlasplay.gone", new byte[] { 1 });
                api.Logger.Notification("[play] the ship has gone on by 27 blocks while nobody was there");
            });
        }

        /// <summary>Keeps the ship at its height and its speed, as sails and lift would.</summary>
        static void Sail()
        {
            if (Ship == Guid.Empty || Physics.GetBody(Ship) is not { IsAnchored: false } b) return;
            b.LinearVelocity = new Vec3d(Speed.X, GameMath.Clamp((High - b.Position.Y) * 6 + .2, -4, 4), Speed.Z); b.AngularVelocity = new Vec3d(0, Turn, 0);
        }

        internal static void Fill(int x1, int y1, int z1, int x2, int y2, int z2, int block)
        {
            var ba = Api.World.BulkBlockAccessor; for (int x = x1; x <= x2; x++) for (int y = y1; y <= y2; y++) for (int z = z1; z <= z2; z++) ba.SetBlock(block, new BlockPos(x, y, z, 0)); ba.Commit();
        }
    }

    /// <summary>The player: looks around and presses the same keys as a person, through the game's own input.</summary>
    public sealed partial class Hands : ModSystem
    {
        ICoreClientAPI capi; object game; Harmony harmony; static Hands me; IEnumerator<double> run; double wait; readonly HashSet<string> held = new(); readonly Frames frames = new(); static readonly Stopwatch drawing = new(); static int drawn;
        IAtlasPhysicsApi Seen => (IAtlasPhysicsApi)capi.ObjectCache["atlasphysics.api"]; EntityPlayer Me => capi.World.Player.Entity;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        void Log(FormattableString s) => capi.Logger.Notification("[play] " + FormattableString.Invariant(s).Replace("\n", " / "));
        void Check(string name, bool ok, FormattableString what) => capi.Logger.Notification($"[play] {(ok ? "PASS" : "FAIL")} {name}: " + FormattableString.Invariant(what));

        sealed class Frames : IRenderer { public Action<float> Each; public double RenderOrder => 0; public int RenderRange => 1; public void Dispose() { } public void OnRenderFrame(float dt, EnumRenderStage stage) => Each?.Invoke(dt); }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; me = this; game = api.World; api.Event.RegisterRenderer(frames, EnumRenderStage.Before, "atlasplay-frames");
            api.Event.RegisterGameTickListener(dt =>
            {
                if (run == null || (wait -= dt) > 0) return;
                try { if (run.MoveNext()) wait = run.Current; else End(); } catch (Exception e) { capi.Logger.Notification("[play] FAIL exception " + e.ToString().Replace("\n", " / ")); End(); }
            }, 10);
            // A window without a screen never holds the mouse. For the keys it has to look as if it did.
            harmony = new Harmony("atlasplay"); harmony.Patch(AccessTools.PropertyGetter(capi.Input.GetType(), "MouseGrabbed"), postfix: new HarmonyMethod(typeof(Hands), nameof(Holds)));
            var view = AccessTools.Method("AtlasCore.Client.RopeView:OnRenderFrame"); harmony.Patch(view, prefix: new HarmonyMethod(typeof(Hands), nameof(Begins)), postfix: new HarmonyMethod(typeof(Hands), nameof(Ends)));
            api.ChatCommands.Create("atlasplay").WithArgs(api.ChatCommands.Parsers.Word("part")).HandleWith(a =>
            {
                run = ((string)a[0] switch { "ropes" => Ropes(), "ship" => ShipSails(), "back" => Back(), "ride" => Ride(), "cart" => Cart(), "step" => Step(), "hold" => Hold(), "guest" => Guest(), var x => throw new Exception("no part called " + x) }).GetEnumerator(); wait = 0; return TextCommandResult.Success();
            });
        }
        void End() { run = null; frames.Each = null; foreach (var k in held.ToArray()) Key(k, false); Log($"DONE"); }
        public override void Dispose() { harmony?.UnpatchAll("atlasplay"); me = null; }
        static void Holds(ref bool __result) { if (me?.run != null) __result = true; }
        static void Begins() => drawing.Start();
        static void Ends(EnumRenderStage stage) { drawing.Stop(); if (stage == EnumRenderStage.Opaque) drawn++; }

        void Key(string hotkey, bool press)
        {
            if (press == held.Contains(hotkey)) return; if (press) held.Add(hotkey); else held.Remove(hotkey);
            AccessTools.Method(game.GetType(), press ? "OnKeyDown" : "OnKeyUp", new[] { typeof(KeyEvent) }).Invoke(game, new object[] { new KeyEvent { KeyCode = capi.Input.GetHotKeyByCode(hotkey).CurrentMapping.KeyCode } });
        }
        void Look(Vec3d at)
        {
            var eye = Me.Pos.XYZ.Add(0, Me.LocalEyePos.Y, 0); double dx = at.X - eye.X, dy = at.Y - eye.Y, dz = at.Z - eye.Z; float yaw = (float)Math.Atan2(dx, dz), pitch = (float)(Math.PI - Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz)));
            Me.Pos.Yaw = yaw; Me.Pos.Pitch = pitch; capi.Input.MouseYaw = yaw; capi.Input.MousePitch = pitch;
        }
        IEnumerable<double> Go(Vec3d to, double most = 15)
        {
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < most && Math.Sqrt((to.X - Me.Pos.X) * (to.X - Me.Pos.X) + (to.Z - Me.Pos.Z) * (to.Z - Me.Pos.Z)) > .3;) { Look(new Vec3d(to.X, Me.Pos.Y + Me.LocalEyePos.Y - .3, to.Z)); Key("walkforward", true); yield return .02; }
            Key("walkforward", false); yield return .25;
        }
        IEnumerable<double> Shot(string name) { var f = game.GetType().GetField("ShouldRender2DOverlays"); f?.SetValue(game, false); yield return .3; Log($"SHOT {name}"); yield return 1.5; f?.SetValue(game, true); }
        IEnumerable<double> Server(Action what) { bool done = false; Exception why = null; Yard.Api.Event.EnqueueMainThreadTask(() => { try { what(); } catch (Exception e) { why = e; } done = true; }, "atlasplay"); for (int i = 0; i < 600 && !done; i++) yield return .05; if (why != null) throw why; if (!done) throw new Exception("the server does not answer"); }

        // ------------------------------------------------------------ the place, high above the land

        int x0, z0, top;
        Vec3d P(double x, double up, double z) => new(x0 + x, top + up, z0 + z);
        BlockPos B(int x, int up, int z) => new(x0 + x, top + up, z0 + z, 0);

        /// <summary>A stone floor of its own for each part. What is "up 0" is the first block above it.</summary>
        IEnumerable<double> Floor(int row, params (int X1, int Z1, int X2, int Z2)[] parts)
        {
            capi.Settings.Int["viewDistance"] = 160; foreach (var g in capi.Gui.OpenedGuis.ToArray()) if (new[] { "Chat", "Map", "Tutorial", "Help", "Discovery", "FirstLaunch" }.Any(g.GetType().Name.Contains)) g.TryClose();
            var s = Yard.Api.World.DefaultSpawnPosition.XYZInt; (x0, z0) = (s.X + 20, s.Z + row * 48); bool there = false;
            foreach (var w in Server(() => Yard.Api.WorldManager.LoadChunkColumnPriority((x0 - 40) >> 5, (z0 - 40) >> 5, (x0 + 80) >> 5, (z0 + 60) >> 5, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => there = true }))) yield return w;
            for (int i = 0; i < 600 && !there; i++) yield return .1; if (!there) throw new Exception("the land does not load");
            foreach (var w in Server(() =>
            {
                top = Yard.Api.World.BlockAccessor.GetTerrainMapheightAt(new BlockPos(x0 + 5, 0, z0 + 5, 0)) + 26; foreach (var p in parts) Yard.Fill(x0 + p.X1, top - 2, z0 + p.Z1, x0 + p.X2, top - 1, z0 + p.Z2, Yard.Id("game:rock-granite"));
                var c = Yard.Api.World.Calendar; c.Add((float)GameMath.Mod(11 - c.HourOfDay, c.HoursPerDay));
            })) yield return w;
        }
        /// <summary>Puts the player there and holds them until their own game has the ground.</summary>
        IEnumerable<double> Stand(Vec3d at, System.Func<bool> stands)
        {
            for (int turn = 0; turn < 5 && !stands(); turn++)
            {
                foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(at.X, at.Y + .1, at.Z))) yield return w;
                for (int i = 0; i < 60 && !stands(); i++) { if (i < 30) { Me.Pos.Motion.Set(0, 0, 0); if (Me.Pos.Y < at.Y - .5) Me.Pos.SetPos(at.X, at.Y + .3, at.Z); } yield return .1; }
            }
            if (!stands()) throw new Exception($"the player does not get there: {Me.Pos.X - at.X:0.0} {Me.Pos.Y - at.Y:0.0} {Me.Pos.Z - at.Z:0.0} away"); yield return .5;
        }
        IEnumerable<double> OnFloor(double x, double z) => Stand(P(x, 0, z), () => Me.OnGround && Math.Abs(Me.Pos.Y - top) < .1 && Math.Abs(Me.Pos.X - x0 - x) < 1 && Math.Abs(Me.Pos.Z - z0 - z) < 1);

        // ------------------------------------------------------------ ropes over edges: pictures from the side, and what fifty of them cost

        IEnumerable<double> Ropes()
        {
            foreach (var w in Floor(0, (-3, -3, 32, 16))) yield return w; foreach (var w in OnFloor(1.5, 3)) yield return w; Guid deck = default; var many = new List<Guid>();
            foreach (var w in Server(() =>
            {
                int planks = Yard.Id("game:planks-oak-ud"); var ph = Yard.Physics; foreach (int x in new[] { 1, 9, 13 }) Yard.Fill(x0 + x, top, z0 + 6, x0 + x, top + 1, z0 + 6, planks); Yard.Fill(x0 + 4, top, z0 + 6, x0 + 5, top + 1, z0 + 6, planks);
                // From the middle of the top over the edge and down on the side.
                void Over(double knot, double edge, int block, RopeSpec spec)
                {
                    var at = P(knot, 2.06, 6.5); double flat = edge + .06 - knot, down = 1.7; var tied = RopeEnd.ToWorld(at, B(block, 1, 6)); tied.Facing = GameMath.PIHALF;      // as somebody hangs it up who looks along it
                    if (ph.AddRope(spec, tied, RopeEnd.Loose(), flat + down, flat + down, new[] { at, P(edge + .06, 2.06, 6.5), P(edge + .06, 2.06 - down, 6.5) }) == null) throw new Exception("no rope");
                }
                Over(1.5, 2, 1, new RopeSpec()); Over(4.4, 6, 4, new RopeSpec()); Over(9.5, 10, 9, new RopeSpec { Kind = "chain", Chain = true, Texture = "game:block/metal/plate/iron", KgPerBlock = 2.4, Breaks = 98100, Stretch = .02 }); Over(13.5, 14, 13, new RopeSpec { Kind = "ladder", Grip = RopeGrip.Ladder });
                // On the deck of a ship, up over its rail and down outside.
                var b = ph.CreateBody("play rail", P(17, .5, 5)); for (int x = 0; x < 3; x++) for (int z = 0; z < 3; z++) b.SetBlock(x, 0, z, "game:planks-oak-ud"); b.SetBlock(2, 1, 1, "game:planks-oak-ud"); b.IsAnchored = true; b.SetPose(b.Position + (P(17, .5, 5) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); deck = b.Id;
                var from = new Vec3d(.7, 1.06, 1.5); var way = new[] { from, new Vec3d(1.94, 2.06, 1.5), new Vec3d(3.06, 2.06, 1.5), new Vec3d(3.06, .5, 1.5) }.Select(b.LocalToWorld).ToArray(); double l = way.Zip(way.Skip(1), (p, q) => p.DistanceTo(q)).Sum();
                if (ph.AddRope(new RopeSpec(), RopeEnd.ToBody(b.Id, from, new BlockPos(0, 0, 1, 0)), RopeEnd.Loose(), l, l, way) == null) throw new Exception("no rope over the rail");
            })) yield return w;
            yield return 3;
            foreach (var (x, name) in new[] { (2.3, "r1-post"), (5.8, "r2-wall"), (10.3, "r3-chain"), (14.3, "r4-ladder"), (19.3, "r5-ships-rail") }) { foreach (var w in OnFloor(x, 3.6)) yield return w; Look(P(x, 1.6, 6.5)); yield return .6; foreach (var w in Shot(name)) yield return w; }

            // Fifty that move all the time, each over the edge of a wall.
            foreach (var w in Server(() =>
            {
                Yard.Fill(x0 + 1, top, z0 + 12, x0 + 25, top + 1, z0 + 12, Yard.Id("game:planks-oak-ud")); for (int i = 0; i < 50; i++) { var at = P(1.25 + i * .5, 2.06, 12.5); if (Yard.Physics.AddRope(new RopeSpec(), RopeEnd.ToWorld(at, B(1 + i / 2, 1, 12)), RopeEnd.Loose(), 2, 2, new[] { at, P(1.25 + i * .5, 2.06, 11.94), P(1.25 + i * .5, .6, 11.94) }) is { } r) many.Add(r.Id); }
            })) yield return w;
            foreach (var w in OnFloor(13, 1.5)) yield return w; Look(P(13, 1.2, 12)); yield return 2; (double Ms, int Pictures) Cost() { var c = (drawing.Elapsed.TotalMilliseconds / Math.Max(1, drawn), drawn); drawing.Reset(); drawn = 0; return c; }
            Cost(); yield return 4; var still = Cost(); int beat = 0; Yard.Each = () => { beat++; foreach (var id in many) Yard.Physics.SetRopeLength(id, 2 + .06 * Math.Sin(beat * .5), 2.2); }; yield return 1; Cost(); yield return 5; var moving = Cost(); foreach (var w in Shot("r6-fifty")) yield return w; Yard.Each = null;
            Check("fifty moving ropes over an edge cost at most 3 ms a picture", many.Count == 50 && moving.Pictures > 30 && moving.Ms < 3, $"{moving.Ms:0.00} ms in {moving.Pictures} pictures, at rest {still.Ms:0.00} ms, {many.Count} ropes");
            foreach (var w in Server(() => { foreach (var id in many) Yard.Physics.RemoveRope(id); })) yield return w;
        }

        // ------------------------------------------------------------ aboard a ship that sails, sinks in one long picture, and goes on while the player is away

        ISubGridBody Vessel => Seen.GetBody(Yard.Ship); double Above => Vessel is { } v ? v.WorldToLocal(Me.Pos.XYZ).Y - 1 : 99;
        IEnumerable<double> ShipSails()
        {
            foreach (var w in Floor(1, (0, 0, 2, 2))) yield return w;
            foreach (var w in Server(() =>
            {
                var b = Yard.Physics.CreateBody("play ship", P(0, 8, 0)); for (int x = 0; x < 9; x++) for (int z = 0; z < 9; z++) b.SetBlock(x, 0, z, "game:planks-oak-ud"); for (int i = 0; i < 9; i++) foreach (var (x, z) in new[] { (i, 0), (i, 8), (0, i), (8, i) }) b.SetBlock(x, 1, z, "game:planks-oak-ud");
                b.SetPose(b.Position + (P(0, 8, 0) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); Yard.High = b.Position.Y; Yard.Speed = new Vec3d(); Yard.Turn = 0; Yard.Ship = b.Id;
            })) yield return w;
            for (int i = 0; i < 100 && Vessel == null; i++) yield return .1; if (Vessel == null) throw new Exception("no ship on the client"); var spot = new Vec3d(4.5, 1, 4.5);
            foreach (var w in Stand(Vessel.LocalToWorld(spot), () => Math.Abs(Above) < .1)) yield return w; Check("the player stands on the deck", true, $"{Above:0.00} above the planks");

            // Sails and turns while the player stands.
            var at = Vessel.WorldToLocal(Me.Pos.XYZ); double drift = 0, low = 9, high = -9; int pictures = 0, air = 0; var from = Me.Pos.XYZ;
            void Watch(float _) { var l = Vessel.WorldToLocal(Me.Pos.XYZ); drift = Math.Max(drift, Math.Sqrt((l.X - at.X) * (l.X - at.X) + (l.Z - at.Z) * (l.Z - at.Z))); (low, high) = (Math.Min(low, l.Y - 1), Math.Max(high, l.Y - 1)); pictures++; if (!Me.OnGround) air++; }
            foreach (var w in Server(() => { Yard.Speed = new Vec3d(3, 0, 1); Yard.Turn = .15; })) yield return w; frames.Each = Watch; yield return 6; frames.Each = null;
            Check("who stands on a sailing ship goes with it", drift < .4 && low > -.12 && high < .3 && Me.Pos.XYZ.DistanceTo(from) > 12, $"the ship went {Me.Pos.XYZ.DistanceTo(from):0.0} blocks, the player slid {drift:0.00} on deck, feet {low:0.00} to {high:0.00} above it, in the air in {air} of {pictures} pictures"); foreach (var w in Shot("s1-sailing")) yield return w;
            at = Vessel.WorldToLocal(Me.Pos.XYZ); foreach (var w in Go(Vessel.LocalToWorld(new Vec3d(2.5, 1, 4.5)), 2)) yield return w; double walked = Vessel.WorldToLocal(Me.Pos.XYZ).DistanceTo(at); Check("and can walk about on it", walked > .8 && Math.Abs(Above) < .15, $"{walked:0.0} blocks on deck, {Above:0.00} above it");

            // It sinks at four blocks a second, and the picture stands still for a while, as on a slow computer.
            foreach (var w in Server(() => { Yard.Speed = new Vec3d(1, 0, 0); Yard.Turn = 0; Yard.High += 18; })) yield return w; yield return 6; low = 9; double deep = Me.Pos.Y; int slow = 0;
            foreach (var w in Server(() => Yard.High -= 16)) yield return w; frames.Each = _ => { if (slow < 3 && pictures++ % 25 == 0) { slow++; System.Threading.Thread.Sleep(400); } low = Math.Min(low, Above); }; yield return 5; frames.Each = null; yield return 1;
            Check("a deck that drops far in one picture keeps its people", slow == 3 && low > -.2 && Math.Abs(Above) < .1 && deep - Me.Pos.Y > 10, $"{deep - Me.Pos.Y:0.0} blocks down with {slow} pictures of 0.4 s, feet {low:0.00} at the lowest, now {Above:0.00} above the planks");

            // The player leaves the game standing on deck.
            foreach (var w in Server(() =>
            {
                var b = Yard.Physics.GetBody(Yard.Ship); b.IsAnchored = true; b.LinearVelocity = new Vec3d(); b.AngularVelocity = new Vec3d(); Yard.Api.WorldManager.SaveGame.StoreData("atlasplay.ship", Yard.Ship.ToByteArray());
            })) yield return w;
            yield return 1; var last = Vessel.WorldToLocal(Me.Pos.XYZ); var here = Me.Pos.XYZ; string note = string.Join(";", new[] { last.X, last.Y, last.Z, here.X, here.Y, here.Z }.Select(d => d.ToString("R", CultureInfo.InvariantCulture)).Append(Yard.Ship.ToString()));
            foreach (var w in Server(() => Yard.Api.WorldManager.SaveGame.StoreData("atlasplay.spot", System.Text.Encoding.UTF8.GetBytes(note)))) yield return w; Log($"leaves the game at {last.X:0.0} {last.Z:0.0} on deck");
        }

        /// <summary>After the world was closed and opened again. The ship has gone on meanwhile.</summary>
        IEnumerable<double> Back()
        {
            string note = null; bool gone = false; foreach (var w in Server(() => { var s = Yard.Api.WorldManager.SaveGame; note = System.Text.Encoding.UTF8.GetString(s.GetData("atlasplay.spot") ?? Array.Empty<byte>()); gone = s.GetData("atlasplay.gone") != null; })) yield return w;
            var p = note.Split(';'); if (p.Length < 7) throw new Exception("the part ship has to run first"); var v = p.Take(6).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray(); var spot = new Vec3d(v[0], v[1], v[2]); var old = new Vec3d(v[3], v[4], v[5]); Yard.Ship = Guid.Parse(p[6]);
            for (int i = 0; i < 150 && Vessel == null; i++) yield return .1; yield return 2; if (Vessel == null) throw new Exception("no ship on the client"); var now = Vessel.WorldToLocal(Me.Pos.XYZ); double off = now.DistanceTo(spot);
            Check("who left on a ship comes back on its deck", gone && off < .6 && Math.Abs(Above) < .15 && Me.Pos.XYZ.DistanceTo(old) > 20, $"{off:0.00} from where they stood on deck, {Me.Pos.XYZ.DistanceTo(old):0.0} blocks from where the ship was then, {(gone ? "the ship has moved" : "THE SHIP HAS NOT MOVED")}");
            foreach (var w in Shot("b1-back")) yield return w; foreach (var w in Server(() => { var b = Yard.Physics.GetBody(Yard.Ship); Yard.High = b.Position.Y; Yard.Speed = new Vec3d(2, 0, 0); Yard.Turn = 0; b.IsAnchored = false; })) yield return w; var start = Me.Pos.XYZ; yield return 4;
            Check("and sails on with it", Me.Pos.XYZ.DistanceTo(start) > 5 && Math.Abs(Above) < .15 && Vessel.WorldToLocal(Me.Pos.XYZ).DistanceTo(now) < .5, $"{Me.Pos.XYZ.DistanceTo(start):0.0} blocks, {Above:0.00} above the planks"); foreach (var w in Server(() => { Yard.Speed = new Vec3d(); })) yield return w;
        }

        // ------------------------------------------------------------ on an elk over a bridge

        IEnumerable<double> Ride()
        {
            const int gap = 12; const double mid = 5 + gap / 2.0; foreach (var w in Floor(2, (-8, -4, 4, 4), (5 + gap, -4, 16 + gap, 4))) yield return w; foreach (var w in OnFloor(2.5, .5)) yield return w; Guid id = default; double strain = 0; int ticks = 0; bool heard = false; long elk = 0; ISpan Now() => Yard.Physics.Spans.First(s => s.Id == id);
            foreach (var w in Server(() =>
            {
                RopeEnd End(double x, int block, double z) => RopeEnd.ToWorld(P(x, 0, z), B(block, -1, (int)Math.Floor(z)));
                var s = Yard.Physics.AddSpan(new SpanSpec { Width = 3, Cable = new RopeSpec { Kind = "chain", KgPerBlock = 2.4, Breaks = 98100, Stretch = .02 } }, End(4.9, 4, -1), End(4.9, 4, 2), End(5.1 + gap, 5 + gap, -1), End(5.1 + gap, 5 + gap, 2), (gap + .2) * 1.03) ?? throw new Exception("no bridge"); id = s.Id;
            })) yield return w; yield return 3;
            IEnumerable<double> Measure(double seconds) { strain = 0; ticks = 0; Yard.Each = () => { strain += Now().Tension; ticks++; heard |= AtlasGridRegistry.ForSide(EnumAppSide.Server).SpanCarriers.ContainsKey(elk); }; yield return seconds; Yard.Each = null; strain /= Math.Max(1, ticks); }
            foreach (var w in Measure(1.5)) yield return w; double empty = strain; foreach (var w in Go(P(mid, 0, .5))) yield return w; yield return 2; foreach (var w in Measure(1.5)) yield return w; double walker = strain; foreach (var w in OnFloor(1, .5)) yield return w;
            EntityAgent beast = null; foreach (var w in Server(() =>
            {
                var type = Yard.Api.World.GetEntityType(new AssetLocation("game:tameddeer-elk-male-adult")) ?? throw new Exception("no elk"); beast = (EntityAgent)Yard.Api.World.ClassRegistry.CreateEntity(type); beast.Pos.SetPos(P(-3, .1, .5)); beast.Pos.Yaw = GameMath.PIHALF; beast.PositionBeforeFalling.Set(beast.Pos.XYZ); beast.WatchedAttributes.SetInt("generation", 10); Yard.Api.World.SpawnEntity(beast); elk = beast.EntityId;
            })) yield return w; yield return 1.5;
            bool up = false; foreach (var w in Server(() =>
            {
                var gear = beast.SidedProperties.Behaviors.OfType<EntityBehaviorAttachable>().First(); var slots = gear.Inventory; int slot = beast.Properties.Server.BehaviorsAsJsonObj.First(b => b["code"].AsString() == "rideableaccessories")["wearableSlots"].AsArray().ToList().FindIndex(s => s["code"].AsString() == "middleback");
                slots[slot].Itemstack = new ItemStack(Yard.Api.World.GetItem(new AssetLocation("game:hoovedwearables-middleback-saddle1")) ?? throw new Exception("no saddle")); gear.storeInv(); up = Yard.Player.Entity.TryMount(beast.GetInterface<IMountable>().Seats[0]);
            })) yield return w;
            for (int i = 0; i < 50 && Me.MountedOn == null; i++) yield return .1; if (Me.MountedOn == null) { Check("the player sits on the elk", false, $"the server says {up}"); yield break; } yield return 1; Entity Mine() => capi.World.GetEntityById(elk); double low = 9, high = -9; int seen = 0;
            frames.Each = dt => { if (Mine() is { } e && e.Pos.X > x0 + 6 && e.Pos.X < x0 + 4 + gap && Seen.Spans.FirstOrDefault(s => s.Id == id) is { } s && s.SampleSurface((e.Pos.X - x0 - 4.9) / (gap + .2), 0, out var deck, out _, out _)) { seen++; low = Math.Min(low, e.Pos.Y - deck.Y); high = Math.Max(high, e.Pos.Y - deck.Y); } };
            void Steer(double to) { var e = Mine(); Look(new Vec3d(x0 + to, Me.Pos.Y + Me.LocalEyePos.Y - .2, z0 + .5)); if (e != null) { double want = Math.Atan2(x0 + to - e.Pos.X, z0 + .5 - e.Pos.Z), miss = GameMath.AngleRadDistance(e.Pos.Yaw, (float)want); Key("walkleft", miss > .12); Key("walkright", miss < -.12); } }
            IEnumerable<double> RideTo(double x) { for (int i = 0; i < 500 && Mine() is { } e && e.Pos.X < x0 + x; i++) { Steer(x + 8); Key("walkforward", true); yield return .03; } foreach (string k in new[] { "walkforward", "walkleft", "walkright" }) Key(k, false); }
            foreach (var w in RideTo(mid - .6)) yield return w; Key("walkbackward", true); yield return .25; Key("walkbackward", false); yield return 2; double stood = Mine()?.Pos.X - x0 ?? 0; foreach (var w in Measure(1.5)) yield return w; double rider = strain; foreach (var w in Shot("e1-on-the-elk")) yield return w; Key("cyclecamera", true); yield return .2; Key("cyclecamera", false); yield return .5; foreach (var w in Shot("e2-from-outside")) yield return w;
            for (int i = 0; i < 2; i++) { Key("cyclecamera", true); yield return .2; Key("cyclecamera", false); yield return .2; }
            Check("a ridden animal weighs on the bridge", heard && stood > 7 && stood < 3 + gap && rider - empty > 2.5 * (walker - empty), $"the hardest pull is {empty / 1000:0.0} kN empty, {walker / 1000:0.0} with somebody on foot, {rider / 1000:0.0} with the rider at {stood:0.0}, the server {(heard ? "knows" : "DOES NOT KNOW")} that the animal is on it");
            foreach (var w in RideTo(9 + gap)) yield return w; frames.Each = null; var there = Mine(); Check("and gets over it", there != null && there.Pos.X > x0 + 6 + gap && Math.Abs(there.Pos.Y - top) < .2 && seen > 20 && low > -.3 && high < .5, $"it stands at {there?.Pos.X - x0:0.0}, {there?.Pos.Y - top:0.00} above the bank, on the way {low:0.00} to {high:0.00} above the planks in {seen} pictures"); foreach (var w in Shot("e3-over")) yield return w;
            foreach (var w in Server(() => { Yard.Player.Entity.TryUnmount(); beast.Die(EnumDespawnReason.Removed); Yard.Physics.RemoveSpan(id); })) yield return w;
        }
    }
}
