// What came after 0.3.0-rc.12, played: a cart over slabs and stairs, the first step onto a bridge, a hull raised from the bottom, a passenger in a foreign harbour.
using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AtlasPlay
{
    public sealed partial class Hands
    {
        static void Weighs(string code, int kg, bool rolls = false) => Yard.Api.World.GetBlock(new AssetLocation(code)).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasMass\":" + kg + (rolls ? ",\"atlasRoll\":true,\"atlasRollAxis\":\"x\"}" : "}")));
        /// <summary>Puts a body down so that the corner of its first block is there.</summary>
        static void Down(ISubGridBody b, Vec3d at) => b.SetPose(b.Position + (at - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1));
        IEnumerable<double> Until(System.Func<bool> so, double most) { for (double t = 0; t < most && !so(); t += .05) yield return .05; }
        IEnumerable<double> Click(Vec3d at) { var mouse = AccessTools.Method(game.GetType(), "UpdateMouseButtonState", new[] { typeof(EnumMouseButton), typeof(bool) }); Look(at); yield return .4; mouse.Invoke(game, new object[] { EnumMouseButton.Right, true }); yield return .15; mouse.Invoke(game, new object[] { EnumMouseButton.Right, false }); yield return 1; }

        // ------------------------------------------------------------ a cart on four wheels is hauled over a slab and up a flight of stairs

        IEnumerable<double> Cart()
        {
            foreach (var w in Floor(3, (-10, -4, 30, 14))) yield return w; Guid id = default; double most = -9; ISubGridBody Mine() => Seen.GetBody(id); double Front() => Mine().LocalToWorld(new Vec3d(4, 0, 1.5)).X - x0; double Tread() => Mine().LocalToWorld(new Vec3d(2, -1, 1.5)).Y - top;
            foreach (var w in Server(() =>
            {
                var all = Yard.Api.World.Blocks; Block slab = all.First(b => b?.Code?.Path.StartsWith("plankslab-oak-down") == true), stairs = all.First(b => b?.Code?.Path.StartsWith("plankstairs-oak-up") == true && b.CollisionBoxes?.Any(c => c.Y2 > .9f && c.X1 > .4f) == true); int rock = Yard.Id("game:rock-granite");
                Yard.Fill(x0 + 4, top, z0 - 1, x0 + 9, top, z0 + 3, slab.Id); Yard.Fill(x0 + 10, top, z0 - 1, x0 + 10, top, z0 + 3, stairs.Id); Yard.Fill(x0 + 11, top, z0 - 1, x0 + 24, top, z0 + 3, rock); Yard.Fill(x0 + 11, top + 1, z0 - 1, x0 + 11, top + 1, z0 + 3, stairs.Id); Yard.Fill(x0 + 12, top + 1, z0 - 1, x0 + 24, top + 1, z0 + 3, rock);
                Weighs("game:planks-oak-ud", 38); Weighs("game:log-placed-oak-ud", 60, true); var b = Yard.Physics.CreateBody("play cart", P(-7, 1, 0)); for (int x = 0; x < 4; x++) for (int z = 0; z < 3; z++) b.SetBlock(x, 0, z, "game:planks-oak-ud"); foreach (int x in new[] { 0, 3 }) foreach (int z in new[] { 0, 2 }) b.SetBlock(x, -1, z, "game:log-placed-oak-ud"); Down(b, P(-7, 1.01, 0)); id = b.Id;
            })) yield return w;
            foreach (var w in OnFloor(6, 9.5)) yield return w; foreach (var w in Until(() => Mine() != null, 10)) yield return w; Look(P(6, 1, 1)); yield return 1.5; foreach (var w in Shot("c1-before-the-slab")) yield return w;
            var names = new Queue<(double At, string Name)>(new[] { (4.6, "c2-on-the-slab"), (6.5, "c3-both-axles-up"), (11.2, "c4-on-the-stairs"), (16.5, "c5-on-top") }); double pull = 0;
            Yard.Each = () => { if (Yard.Physics.GetBody(id) is { } b) { b.Wake(); var v = b.LinearVelocity; b.LinearVelocity = new Vec3d(pull > 0 ? v.X + Math.Clamp(pull - v.X, 0, .3) : v.X, v.Y, v.Z); } };
            while (names.Count > 0)
            {
                var (at, name) = names.Dequeue(); pull = 2.5; frames.Each = _ => most = Math.Max(most, Tread() - Math.Min(2, Math.Max(0, Front() - 3))); foreach (var w in Until(() => Front() > at, 12)) yield return w; pull = 0; Look(P(Math.Clamp(at - 1, 4, 14), 1.5, 1));
                // Held for the picture, as by somebody at the pole.
                foreach (var w in Server(() => { var b = Yard.Physics.GetBody(id); b.IsAnchored = true; b.LinearVelocity = new Vec3d(); b.AngularVelocity = new Vec3d(); })) yield return w; yield return .3; foreach (var w in Shot(name)) yield return w; foreach (var w in Server(() => Yard.Physics.GetBody(id).IsAnchored = false)) yield return w;
            }
            frames.Each = null; Yard.Each = null; yield return 1.5; Check("a cart is hauled over a slab and up a flight of stairs", Front() > 16 && Math.Abs(Tread() - 2) < .12, $"its front is at {Front():0.0}, its wheels {Tread():0.00} above the ground, two blocks is the top");
            foreach (var w in Server(() => Yard.Physics.RemoveBody(id))) yield return w;
        }

        // ------------------------------------------------------------ from the ground onto a deck that begins a bit higher

        IEnumerable<double> Step()
        {
            const int gap = 12; foreach (var w in Floor(4, (-8, -4, 4, 4), (5 + gap, -4, 14 + gap, 4))) yield return w; foreach (var w in OnFloor(0, .5)) yield return w; Guid id = default;
            foreach (var w in Server(() =>
            {
                RopeEnd End(double x, int block, double z) => RopeEnd.ToWorld(P(x, .36, z), B(block, -1, (int)Math.Floor(z)));
                id = (Yard.Physics.AddSpan(new SpanSpec { Width = 3, Cable = new RopeSpec { Kind = "chain", KgPerBlock = 2.4, Breaks = 98100, Stretch = .02 } }, End(4.9, 4, -1), End(4.9, 4, 2), End(5.1 + gap, 5 + gap, -1), End(5.1 + gap, 5 + gap, 2), (gap + .2) * 1.03) ?? throw new Exception("no bridge")).Id;
            })) yield return w; yield return 3; Look(P(8, .3, .5)); foreach (var w in Shot("b1-the-end-of-the-bridge")) yield return w;
            double last = Me.Pos.Y, most = 0, whole = 0; int pictures = 0; frames.Each = dt => { double up = Me.Pos.Y - last; last = Me.Pos.Y; pictures++; whole = Math.Max(whole, up); most = Math.Max(most, up / Math.Max(1, Math.Round(dt * 60))); };
            foreach (var w in Go(P(11, 0, .5))) yield return w; frames.Each = null; yield return .5; bool on = false; foreach (var w in Server(() => on = AtlasCore.Runtime.AtlasGridRegistry.ForSide(EnumAppSide.Server).SpanCarriers.ContainsKey(Yard.Player.Entity.EntityId))) yield return w;
            Check("whoever walks onto a bridge is lifted a little at a time", on && most < .16 && pictures > 30 && Me.Pos.X > x0 + 10, $"at most {most:0.00} in a sixtieth of a second, {whole:0.00} from one picture to the next in {pictures} of them, {(on ? "on the bridge" : "NOT on the bridge")}"); foreach (var w in Shot("b2-on-the-bridge")) yield return w;
            foreach (var w in Go(P(1, 0, .5))) yield return w; yield return .3; Check("and walks off it again", Math.Abs(Me.Pos.Y - top) < .1 && Me.OnGround, $"feet {Me.Pos.Y - top:0.00} above the ground");
            // A run and a jump onto the deck from the ground.
            Key("sprint", true); Look(P(12, 1, .5)); Key("walkforward", true); foreach (var w in Until(() => Me.Pos.X > x0 + 3, 4)) yield return w; Key("jump", true); yield return .15; Key("jump", false); foreach (var w in Until(() => Me.Pos.X > x0 + 8, 3)) yield return w; Key("walkforward", false); Key("sprint", false); yield return .6;
            double deck = Seen.Spans.FirstOrDefault(s => s.Id == id) is { } span && span.SampleSurface((Me.Pos.X - x0 - 4.9) / (gap + .2), 0, out var under, out _, out _) ? under.Y : -99; Check("a jump onto it ends on it", Math.Abs(Me.Pos.Y - deck) < .2, $"feet {Me.Pos.Y - deck:0.00} above the deck at {Me.Pos.X - x0:0.0}");
            // The far bank half a block higher than the ground: from the low end of the deck up onto it, walking, and back.
            foreach (var w in Server(() => Yard.Fill(x0 + 5 + gap, top, z0 - 4, x0 + 14 + gap, top, z0 + 4, Yard.Id("game:plankslab-oak-down-free")))) yield return w; yield return .5; double lowest = 9; frames.Each = _ => { if (Me.Pos.X > x0 + 4 + gap && Me.Pos.X < x0 + 5 + gap) lowest = Math.Min(lowest, Me.Pos.Y - top); };
            var walk = System.Diagnostics.Stopwatch.StartNew(); foreach (var w in Go(P(8 + gap, 0, .5), 8)) yield return w; frames.Each = null; yield return .3; Check("whoever walks gets from a low deck up onto the bank", Me.Pos.X > x0 + 7 + gap && Math.Abs(Me.Pos.Y - top - .5) < .1 && lowest < .4, $"feet {Me.Pos.Y - top:0.00} above the ground at {Me.Pos.X - x0:0.0} after {walk.Elapsed.TotalSeconds:0.0} s, {.5 - lowest:0.00} of that on the last step"); foreach (var w in Shot("b3-up-the-bank")) yield return w;
            foreach (var w in Go(P(1, 0, .5), 12)) yield return w; yield return .3; Check("and back over the whole bridge", Math.Abs(Me.Pos.X - x0 - 1) < .6 && Math.Abs(Me.Pos.Y - top) < .1, $"at {Me.Pos.X - x0:0.0}, feet {Me.Pos.Y - top:0.00} above the ground"); foreach (var w in Server(() => Yard.Physics.RemoveSpan(id))) yield return w;
        }

        // ------------------------------------------------------------ a hull on the bottom of a basin: its last hole is closed, it is pumped out, and it rises

        IEnumerable<double> Hold()
        {
            foreach (var w in Floor(5, (-3, -3, 18, 34))) yield return w; Guid id = default; ISubGridBody Mine() => Seen.GetBody(id); double Lies() => Mine().LocalToWorld(new Vec3d()).Y - top; double water = 0, kg = 0; double room = 0; void Ask() { var b = Yard.Physics.GetBody(id); water = b.Cavities.Sum(c => c.Water); room = b.Cavities.Sum(c => c.Volume); kg = b.Mass; }
            foreach (var w in Server(() =>
            {
                int rock = Yard.Id("game:rock-granite"), glass = Yard.Id("game:glass-plain"), sea = Yard.Id("game:water-still-7"); var ba = Yard.Api.World.BlockAccessor; Yard.Fill(x0 - 1, top, z0 - 1, x0 + 15, top + 9, z0 - 1, rock); Yard.Fill(x0 - 1, top, z0, x0 - 1, top + 9, z0 + 16, rock); Yard.Fill(x0 + 15, top, z0, x0 + 15, top + 9, z0 + 16, rock); Yard.Fill(x0 - 1, top, z0 + 17, x0 + 15, top + 9, z0 + 17, glass);
                for (int x = 0; x < 15; x++) for (int y = 0; y < 9; y++) for (int z = 0; z < 17; z++) ba.SetBlock(sea, B(x, y, z), BlockLayersAccess.Fluid);
                Weighs("game:planks-oak-ud", 700); Weighs("game:rock-granite", 2650); var b = Yard.Physics.CreateBody("play wreck", P(5, 0, 4)); for (int x = 0; x < 5; x++) for (int y = 0; y < 4; y++) for (int z = 0; z < 9; z++) if ((y is 0 or 3 || x is 0 or 4 || z is 0 or 8) && (x, y, z) != (2, 1, 8)) b.SetBlock(x, y, z, y == 0 && z % 3 != 1 ? "game:rock-granite" : "game:planks-oak-ud"); Down(b, P(5, .02, 4)); id = b.Id;
            })) yield return w;
            foreach (var w in OnFloor(7.5, 28)) yield return w; foreach (var w in Until(() => Mine() != null, 10)) yield return w; yield return 3; Look(P(7.5, 4, 17)); double before = Lies(); foreach (var w in Shot("h1-a-hole-in-her-side")) yield return w;
            foreach (var w in Server(() => Yard.Physics.GetBody(id).SetBlock(2, 1, 8, "game:planks-oak-ud"))) yield return w; yield return 4; foreach (var w in Server(Ask)) yield return w; Check("a hold that is closed under water is full, and the hull stays down", room > 40 && water > room - .5 && Math.Abs(Lies() - before) < .3, $"{water:0.0} of {room:0} cubic metres, {kg / 1000:0} tonnes, went up by {Lies() - before:0.00}"); foreach (var w in Shot("h2-closed-and-full")) yield return w;
            Yard.Each = () => { if (Yard.Physics.GetBody(id) is { } b) foreach (var c in b.Cavities) c.Water = Math.Max(0, c.Water - .1); }; double fastest = 0, last = Lies(); frames.Each = dt => { double now = Lies(); if (dt > .001) fastest = Math.Max(fastest, (now - last) / dt); last = now; };
            foreach (var w in Until(() => Lies() > 1.5, 40)) yield return w; foreach (var w in Server(Ask)) yield return w; double lifted = water; foreach (var w in Shot("h3-on-her-way-up")) yield return w; foreach (var w in Until(() => false, 14)) yield return w; frames.Each = null; Yard.Each = null; foreach (var w in Server(Ask)) yield return w;
            Check("pumped out, she rises and floats", Lies() > 4 && Lies() < 9 && water < 1, $"her keel is {Lies():0.0} above the bottom, the sea stands at 9; she left it with {lifted:0.0} cubic metres in her, never faster than {fastest:0.0} blocks a second"); foreach (var w in Shot("h4-afloat")) yield return w; foreach (var w in Server(() => Yard.Physics.RemoveBody(id))) yield return w;
        }

        // ------------------------------------------------------------ whoever came with a ship gets out of her cabin in a foreign harbour, and at nothing else

        IEnumerable<double> Guest()
        {
            foreach (var w in Floor(6, (-3, -3, 2, 2))) yield return w; Vec3d inside = null, outside = null, door = null, chest = null; BlockPos doorAt = null; LandClaim harbour = null;
            foreach (var w in Server(() =>
            {
                var ba = Yard.Api.World.BlockAccessor; var all = new List<BlockPos>(); void Put(int x, int up, int z, Block b) { var p = B(x, 8 + up, z); ba.SetBlock(b.Id, p, new ItemStack(b)); all.Add(p); } Block Of(string code) => Yard.Api.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code); var planks = Of("game:planks-oak-ud");
                for (int x = 0; x < 9; x++) for (int z = 0; z < 9; z++) { Put(x, 0, z, planks); bool wall = x is >= 2 and <= 6 && z is >= 2 and <= 6; if (!wall) continue; Put(x, 3, z, planks); if (x is 2 or 6 || z is 2 or 6) for (int y = 1; y < 3; y++) if ((x, z) != (4, 2)) Put(x, y, z, y == 2 && (x is 4 || z is 4) ? Of("game:glass-plain") : planks); }
                Put(4, 1, 2, Yard.Api.World.Blocks.First(b => b?.Code != null && b.Code.Path.StartsWith("door-solid-") && b.Attributes?["height"].AsInt(0) is 0 or 2)); Put(4, 2, 2, Of("game:multiblock-monolithic-0-p1-0")); Put(3, 1, 5, Of("game:chest-east"));
                var b = Yard.Physics.Assemble("play ferry", all, new Dictionary<string, string> { ["atlasClaimOwners"] = "somebody" }) ?? throw new Exception("no ship"); Yard.High = b.Position.Y; Yard.Speed = new Vec3d(); Yard.Turn = 0; Yard.Ship = b.Id;
                inside = b.WorldToLocal(P(4.6, 9, 4.4)); outside = b.WorldToLocal(P(4.5, 9, .9)); door = b.WorldToLocal(P(4.5, 10, 2.5)); chest = b.WorldToLocal(P(3.5, 9.4, 5.5)); doorAt = door.AsBlockPos;
            })) yield return w;
            foreach (var w in Until(() => Vessel != null, 10)) yield return w; if (Vessel == null) throw new Exception("no ship on the client"); Vec3d At(Vec3d l) => Vessel.LocalToWorld(l);
            IEnumerable<double> Aboard(Vec3d l) => Stand(At(l), () => Math.Abs(Me.Pos.Y - At(l).Y) < .15 && Me.Pos.XYZ.DistanceTo(At(l)) < 1.2);
            bool? Open(IAtlasPhysicsApi on, IWorldAccessor world) => on.LivePos(Yard.Ship, doorAt.X, doorAt.Y, doorAt.Z) is { } p ? world.BlockAccessor.GetBlockEntity(p)?.GetBehavior<BEBehaviorDoor>()?.Opened : null; bool? there = null; IEnumerable<double> Look2() { foreach (var w in Server(() => there = Open(Yard.Physics, Yard.Api.World))) yield return w; }
            bool Chest() => capi.Gui.OpenedGuis.Any(g => g is GuiDialogBlockEntity); void Shut() { foreach (var g in capi.Gui.OpenedGuis.Where(g => g is GuiDialogBlockEntity).ToArray()) g.TryClose(); }
            // At sea nobody minds: the click itself works, on the chest as well.
            foreach (var w in Aboard(inside)) yield return w; yield return 2.5; foreach (var w in Click(At(chest))) yield return w; bool opens = Chest(); Shut(); yield return .3; Check("at sea a passenger gets at the chest", opens, $"it {(opens ? "opens" : "stays shut")}"); foreach (var w in Shot("g1-in-the-cabin")) yield return w;

            // Into a harbour that belongs to somebody else.
            foreach (var w in Server(() => { harbour = LandClaim.CreateClaim("Harbour", 1); harbour.OwnedByPlayerUid = "harbour"; harbour.Areas.Add(new Cuboidi(x0 + 16, top - 20, z0 - 20, x0 + 70, top + 40, z0 + 30)); Yard.Api.World.Claims.Add(harbour); Yard.Speed = new Vec3d(3, 0, 0); })) yield return w;
            foreach (var w in Until(() => At(new Vec3d()).X > x0 + 26, 20)) yield return w; foreach (var w in Server(() => Yard.Speed = new Vec3d())) yield return w; yield return 2; Shut(); foreach (var w in Click(At(chest))) yield return w; opens = Chest(); Shut();
            Check("in the harbour the chest stays shut for a passenger", !opens, $"it {(opens ? "OPENS" : "stays shut")}"); foreach (var w in Click(At(door))) yield return w; foreach (var w in Look2()) yield return w; var mine = Open(Seen, capi.World); Check("and the cabin door opens", there == true && mine == true, $"on the server {there}, on the screen {mine}"); foreach (var w in Shot("g2-the-door-opens")) yield return w;
            foreach (var w in Go(At(outside), 4)) yield return w; double left = Vessel.WorldToLocal(Me.Pos.XYZ).DistanceTo(outside); Check("they get out on deck", left < .8, $"{left:0.0} from where they wanted to go"); foreach (var w in Click(At(door))) yield return w; foreach (var w in Look2()) yield return w; if (there == true) { foreach (var w in Click(At(door).Add(-.4, 0, .4))) yield return w; foreach (var w in Look2()) yield return w; } Check("and shut it behind them", there == false, $"on the server {(there == true ? "open" : "shut")}");

            // Off the ship and on again in that harbour: now they did not come with her.
            foreach (var w in OnFloor(0, 0)) yield return w; yield return 3; foreach (var w in Aboard(outside)) yield return w; yield return 2.5; foreach (var w in Click(At(door))) yield return w; foreach (var w in Look2()) yield return w; mine = Open(Seen, capi.World);
            Check("whoever steps aboard in the harbour cannot open it", there == false && mine == false, $"on the server {there}, on the screen {mine}"); foreach (var w in Shot("g3-shut-for-a-stranger")) yield return w; foreach (var w in Server(() => { Yard.Api.World.Claims.Remove(harbour); Yard.Physics.RemoveBody(Yard.Ship); Yard.Ship = Guid.Empty; })) yield return w;
        }
    }
}
