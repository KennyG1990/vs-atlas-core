using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

/// <summary>Somebody walks over a bridge and up the bank behind it. The walking is the game's own code, sixty times a second, with the bridges of Atlas Core hung into it as in the game.</summary>
static class StepsBench
{
    static int bad; const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    sealed class Walker
    {
        public readonly EntityAgent Who = new(); public readonly EntityPos At; readonly EntityBehaviorControlledPhysics legs; readonly EntityControls keys = new(); readonly CollisionTester ground; static readonly FieldInfo fell = AccessTools.Field(typeof(EntityBehaviorControlledPhysics), "prevYMotion"); double fast; readonly int way, beat;
        public Walker(bool animal, double x, double y, double speed, int way, bool sprint = false, bool sneak = false, int beat = 60)
        {
            this.way = way; this.beat = beat; fast = speed; Who.EntityId = 7; Who.World = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>(); Who.Api = DispatchProxy.Create<ICoreAPI, HungBench.Yard>(); AccessTools.Field(typeof(EntityAgent), "controls").SetValue(Who, keys);
            AccessTools.Property(typeof(Entity), "Properties").SetValue(Who, new EntityProperties { Habitat = EnumHabitat.Land, Server = new EntityServerProperties(Array.Empty<Vintagestory.API.Datastructures.JsonObject>(), new Dictionary<string, Vintagestory.API.Datastructures.JsonObject>()) }); Who.CollisionBox = new Cuboidf(-.3f, 0, -.3f, .3f, animal ? 1.2f : 1.85f, .3f); Who.OriginCollisionBox = Who.CollisionBox.Clone(); Who.SelectionBox = Who.CollisionBox.Clone(); Who.OnGround = Who.CollidedVertically = true;
            legs = animal ? new EntityBehaviorControlledPhysics(Who) : new EntityBehaviorPlayerPhysics(Who); legs.StepHeight = .6f; At = new EntityPos(x, y, 10); (keys.Forward, keys.Sprint, keys.Sneak) = (true, sprint, sneak);
            var f = AccessTools.Field(legs.GetType(), "collisionTester"); if (f.GetValue(null) == null) f.SetValue(null, Activator.CreateInstance(f.FieldType)); ground = (CollisionTester)f.GetValue(null); AccessTools.Method(f.FieldType, "AssignToEntity").Invoke(ground, new object[] { legs, 0 });
        }
        public bool Rises => keys.IsStepping; public double Aside;
        public void Stop() { fast = 0; keys.Forward = false; }
        public void Tick()
        {
            HungBench.Yard.Clock += 1000 / beat; At.Motion.X = way * fast; At.Motion.Z = Aside; At.Motion.Y -= .37 / beat; keys.WalkVector.Set(way * fast, 0, Aside); fell.SetValue(legs, At.Motion.Y); AccessTools.Method(ground.GetType(), "NewTick")?.Invoke(ground, new object[] { At }); legs.ApplyTests(At, keys, 1f / beat, false);
        }
    }

    /// <summary>Land from there on to both sides, up to a height that need not be a whole one.</summary>
    static void Land(double top, System.Func<int, bool> where)
    {
        int cell = (int)Math.Floor(top - 1e-6); HungBench.Yard.At.Clear(); var part = new Block { BlockId = 1, Code = new AssetLocation("game:rock"), CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, (float)(top - cell), 1) } }; var full = new Block { BlockId = 2, Code = new AssetLocation("game:rock2"), CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, 1, 1) } };
        for (int x = 0; x < 32; x++) for (int z = 4; z < 16; z++) if (where(x)) { HungBench.Yard.At[(x, cell, z)] = part; HungBench.Yard.At[(x, cell - 1, z)] = full; }
    }
    static readonly (string Who, bool Animal, double Speed, bool Sprint, bool Sneak, int Beat)[] people = { ("a player who walks", false, .06, false, false, 60), ("a player who sprints", false, .1, true, false, 60), ("a player who sneaks", false, .025, false, true, 60), ("an animal", true, .05, false, false, 60), ("an animal on a server", true, .05, false, false, 30) };

    public static int All()
    {
        bad = 0; var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); var game = new Harmony("steps"); game.Patch(AccessTools.Method(typeof(CollisionTester), "ApplyTerrainCollision"), postfix: new HarmonyMethod(typeof(CollisionPatches).GetMethod("AfterApplyTerrainCollision", all))); game.Patch(AccessTools.Method(typeof(CollisionTester), "IsColliding", new[] { typeof(IBlockAccessor), typeof(Cuboidf), typeof(Vec3d), typeof(bool) }), postfix: new HarmonyMethod(typeof(CollisionPatches).GetMethod("AfterIsColliding", all))); foreach (var walks in new[] { typeof(EntityBehaviorControlledPhysics), typeof(EntityBehaviorPlayerPhysics) }) game.Patch(AccessTools.DeclaredMethod(walks, "HandleSteppingOnBlocks"), prefix: new HarmonyMethod(typeof(CollisionPatches).GetMethod("BeforeStep", all)), finalizer: new HarmonyMethod(typeof(CollisionPatches).GetMethod("AfterStep", all)));
        DeckBench.Scene s = null; double Deck(double x) => s.Bridge.Sim.QueryFoot(x, 10, 10, .3, out _, out _, out _, out var top, out _, out _, out _) ? top.Y : double.NaN;
        void Bridge(double slack = 1.02, double behind = .2, bool rails = false) { s = new DeckBench.Scene(300, 98100, .02, 2, 10, slack: slack, behind: behind, rails: rails); reg.Bodies.Clear(); reg.EntityCarriers.Clear(); reg.Spans.Clear(); reg.SpanCarriers.Clear(); reg.Spans[s.Bridge.Id] = s.Bridge; }
        // From a deck up the bank behind it. The bank is as much higher as the deck is low where somebody stands who touches the bank.
        foreach (var (deck, slack, behind) in new[] { ("a deck that sags", 1.02, .2), ("a taut deck", 1.0005, .2), ("a deck that ends right at the edge", 1.02, .03), ("a taut deck that ends right at the edge", 1.0005, .03) }) foreach (var (who, animal, speed, sprint, sneak, beat) in people) foreach (int way in new[] { 1, -1 })
        {
            string told = ""; bool ok = true;
            foreach (double higher in new[] { -.3, -.1, -.06, -.04, -.02, -.01, -.005, -.0005, 0, .0005, .005, .01, .02, .04, .05, .06, .1, .15, .21, .3, .4, .45, .52, .58 })
            {
                Bridge(slack, behind); double edge = way > 0 ? 24 : 8, start = way > 0 ? 20 : 12, bank = Deck(edge - way * .3) + higher; Land(bank, x => x < 8 || x >= 24);
                var w = new Walker(animal, start, Deck(start), speed, way, sprint, sneak, beat); int k = 0; double low = 9, hop = 0, fall = 0, last = w.At.Y; for (; k < 400 && (w.At.X - edge) * way < 1.5; k++) { w.Tick(); hop = Math.Max(hop, w.At.Y - last); if ((edge - w.At.X) * way is > .31 and < 1.2) fall = Math.Max(fall, last - w.At.Y); last = w.At.Y; if ((w.At.X - edge) * way < -.35) low = Math.Min(low, w.At.Y - Deck(w.At.X)); }
                int took = k; w.Stop(); for (int i = 0; i < 40; i++) w.Tick(); bool over = (w.At.X - edge) * way >= 1.4 && Math.Abs(w.At.Y - bank) < .02; bool fine = over && low > -.13 && hop < (beat == 60 ? .13 : .18) && fall < .03; ok &= fine; if (!fine) told += FormattableString.Invariant($" {higher}: {(over ? $"over in {(double)took / beat:0.0} s" : $"HELD {(w.At.X - edge) * way:0.00} from the edge, {w.At.Y - bank:0.00} to the bank")}, lowest {low:0.00}, at most {hop:0.00} up and {fall:0.00} down at once;"); else if (higher is .21 or .58) told += FormattableString.Invariant($" {higher}: {(double)took / beat:0.0} s;");
            }
            Check($"{who} gets from {deck} onto the bank, {(way > 0 ? "at the far end" : "at the near end")}", ok, $"{told}");
        }
        // The other way: from the bank onto a deck that begins higher or lower.
        foreach (var (who, animal, speed, sprint, sneak, beat) in people)
        {
            string told = ""; bool ok = true;
            foreach (double higher in new[] { -.5, -.35, -.2, -.1, -.05, 0, .05, .1, .3, .5 })
            {
                Bridge(); double bank = Deck(8.3) + higher; Land(bank, x => x < 8 || x >= 24); var w = new Walker(animal, 7, bank + .01, speed, 1, sprint, sneak, beat); int k = 0; double low = 9, hop = 0, last = bank; for (; k < 400 && w.At.X < 11; k++) { w.Tick(); hop = Math.Max(hop, w.At.Y - last); last = w.At.Y; if (w.At.X > 8.7) low = Math.Min(low, w.At.Y - Deck(w.At.X)); }
                bool on = w.At.X >= 11 && Math.Abs(w.At.Y - Deck(w.At.X)) < .06; bool fine = on && low > -.13 && hop < (beat == 60 ? .13 : .25); ok &= fine; if (!fine) told += FormattableString.Invariant($" bank {higher}: {(on ? "on it" : $"NOT ON IT at {w.At.X:0.00}, {w.At.Y - Deck(w.At.X):0.00} off")}, lowest {low:0.00}, at most {hop:0.00} at once;");
            }
            Check($"{who} gets from the bank onto the deck, 0.5 lower to 0.5 higher", ok, $"{told}");
        }
        {
            // The key is let go half way up: back onto the deck, and there they stand still.
            string told = ""; bool ok = true; foreach (int after in new[] { 1, 3, 5, 7 })
            {
                Bridge(); double bank = Deck(23.7) + .5; Land(bank, x => x < 8 || x >= 24); var w = new Walker(false, 23.2, Deck(23.2), .06, 1); double from = w.At.Y; int k = 0; while (k < 60 && !w.Rises) { w.Tick(); k++; } for (k = 0; k < after; k++) w.Tick(); double up = w.At.Y - Deck(w.At.X); w.Stop(); for (k = 0; k < 60; k++) w.Tick(); double off = w.At.Y - Deck(w.At.X); ok &= up > .02 && Math.Abs(off) < .02 && w.Who.OnGround; told += FormattableString.Invariant($" {up:0.00} up, then {off:0.00};");
            }
            Check("whoever stops half way up a step comes back down onto the deck", ok, $"{told}");
        }
        {
            // Standing on a deck that goes down and up under them, nobody is left in the air or under it.
            Bridge(); Land(30, x => false); var w = new Walker(false, 16, Deck(16), 0, 1); w.Stop(); double most = 0; for (int k = 0; k < 600; k++) { if (k % 3 == 0) { if (k % 120 < 60) s.Bridge.Sim.AddRiderLoad(.5, 0, 300); s.Bridge.Sim.Step(.025, default); } w.Tick(); most = Math.Max(most, Math.Abs(w.At.Y - Deck(w.At.X))); }
            Check("whoever stands on a deck that sways stays on it", most < .15, $"at most {most:0.00} off");
        }
        {
            // They come down close to the rim, a hair above or below its top, while they still belong to the bridge. Nobody ends up in the bank or falls through it.
            string told = ""; bool ok = true; foreach (double falls in new[] { 0, -.004, -.02 }) for (int n = -5; n <= 10; n++)
            {
                Bridge(); double bank = Deck(23.7) + .2; Land(bank, x => x < 8 || x >= 24); var w = new Walker(false, 23.5, Deck(23.5), 0, 1); w.Tick(); w = new Walker(false, 23.69, bank + n * .002, .03, 1); w.Who.OnGround = w.Who.CollidedVertically = false; w.At.Motion.Y = falls; double low = 9; for (int k = 0; k < 90; k++) { w.Tick(); if (w.At.X > 23.71) low = Math.Min(low, w.At.Y - bank); }
                bool fine = w.At.X > 24.2 && Math.Abs(w.At.Y - bank) < .02 && low > -.0005; ok &= fine; if (!fine) told += FormattableString.Invariant($" {n * .002:0.000} above, falling {falls}: at {w.At.X:0.00}, {w.At.Y - bank:0.000} to the bank, lowest {low:0.000};");
            }
            Check("whoever comes down at the rim of the bank is on it, not in it", ok, $"{told}");
            // For everybody but the step a deck is a wall from a hundredth on: for a climber on a rope below it, for whoever wants to stand up under it.
            Bridge(); var ground = new CollisionTester(); var body = new Cuboidf(-.3f, 0, -.3f, .3f, 1.85f, .3f); var stands = new Cuboidf(-.3f, 1, -.3f, .3f, 1.85f, .3f); bool Hits(double below, bool up = false) => ground.IsColliding(HungBench.Yard.Blocks, up ? stands : body, new Vec3d(16, Deck(16) - below, 10), false); bool Seen() { AtlasGridRegistry.ServerBlockAccessor = HungBench.Yard.Blocks; return Hits(.3) && Hits(.6) && Hits(1.4, true) && !Hits(0) && !Hits(-.1); } Check("a deck stays a wall for a climber below it", Seen(), $"0.3 below {Hits(.3)}, 0.6 {Hits(.6)}, standing up 1.4 below {Hits(1.4, true)}, on it {Hits(0)}");
        }
        {
            // Up the bank at a slant: the handrail holds on the way up too, or they step past the end of a narrow bank.
            string told = ""; bool ok = true; foreach (double higher in new[] { .3, .5 }) foreach (int side in new[] { 1, -1 })
            {
                Bridge(rails: true); double bank = Deck(23.7) + higher; Land(bank, x => x < 8 || x >= 24); foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item3 is < 9 or > 10).ToList()) HungBench.Yard.At.Remove(at); var w = new Walker(false, 22.5, Deck(22.5), .03, 1) { Aside = side * .05 }; double far = 0; for (int k = 0; k < 400 && w.At.X < 23.75; k++) { w.Tick(); if (w.At.X < 23.71) far = Math.Max(far, Math.Abs(w.At.Z - 10)); } bool fine = far < 1.2 && Math.Abs(w.At.Y - bank) < .05; ok &= fine; told += FormattableString.Invariant($" {higher} {(side > 0 ? "right" : "left")}: {far:0.00} from the middle, {w.At.Y - bank:0.00} to the bank;");
            }
            Check("the handrail holds whoever goes up the bank at a slant", ok, $"{told}");
        }
        {
            // A ship that heaves beside a quay, while somebody walks against it: they are on the deck or on the quay, never between. And one that goes down with somebody walking on it.
            string told = ""; bool ok = true;
            foreach (var (who, animal, speed, sprint, sneak, beat) in people) foreach (double way in new[] { .3, .6 })
            {
                Bridge(); reg.Spans.Clear(); var ship = s.Sled; reg.Bodies[ship.Id] = ship; double rest = ship.Position.Y, top = ship.LocalToWorld(new Vec3d(0, 1, 0)).Y, end = ship.LocalToWorld(new Vec3d(4, 1, 0)).X; Land(top + .4, x => x >= (int)Math.Round(end)); var w = new Walker(animal, end - 1.5, top, speed, 1, sprint, sneak, beat); double edge = Math.Round(end), off = 0, under = 0; int k = 0;
                for (; k < 900 && w.At.X < edge + 1; k++) { ship.SetPose(new Vec3d(ship.Position.X, rest + way * Math.Sin(k / (double)beat * 1.6), ship.Position.Z), ship.Rotation); w.Tick(); double deck = ship.LocalToWorld(new Vec3d(0, 1, 0)).Y; if (w.At.X < edge - 1.3) off = Math.Max(off, Math.Abs(w.At.Y - deck)); else under = Math.Min(under, w.At.Y - Math.Min(deck, top + .4)); } bool fine = w.At.X >= edge + 1 && off < .13 && under > -.1; ok &= fine; if (!fine) told += FormattableString.Invariant($" {who}, {way}: {w.At.X - edge:0.00} from the edge, {off:0.00} off the deck, {under:0.00} under;");
            }
            foreach (var (who, animal, speed, sprint, sneak, beat) in people)
            {
                Bridge(); reg.Spans.Clear(); Land(-30, x => false); var ship = s.Sled; reg.Bodies[ship.Id] = ship; double from = ship.Position.Y, end = ship.LocalToWorld(new Vec3d(4, 1, 0)).X; var w = new Walker(animal, end - 3.8, ship.LocalToWorld(new Vec3d(0, 1, 0)).Y, speed, 1, sprint, sneak, beat); double off = 0; for (int k = 0; k < 90 && w.At.X < end - .2; k++) { ship.SetPose(new Vec3d(ship.Position.X, from - k / (double)beat * 2, ship.Position.Z), ship.Rotation); w.Tick(); off = Math.Max(off, Math.Abs(w.At.Y - ship.LocalToWorld(new Vec3d(0, 1, 0)).Y)); } ok &= off < .13; if (off >= .13) told += FormattableString.Invariant($" {who} on a deck that goes down: {off:0.00} off;");
            }
            Check("on a ship that heaves beside a quay, and on one that goes down, everybody stays on deck until they are on the quay", ok, $"{told}");
        }
        {
            // The same step from the deck of a ship onto a quay.
            string told = ""; bool ok = true;
            foreach (var (who, animal, speed, sprint, sneak, beat) in people) foreach (double higher in new[] { -.02, -.005, 0, .005, .01, .05, .1, .21, .4, .55 })
            {
                Bridge(); reg.Spans.Clear(); var ship = s.Sled; ship.SetPose(ship.Position.AddCopy(0, 0, 0), ship.Rotation); reg.Bodies[ship.Id] = ship; double top = ship.LocalToWorld(new Vec3d(0, 1, 0)).Y, end = ship.LocalToWorld(new Vec3d(4, 1, 0)).X; Land(top + higher, x => x >= (int)Math.Round(end)); double edge = Math.Round(end);
                var w = new Walker(animal, end - 1.5, top, speed, 1, sprint, sneak, beat); int k = 0; for (; k < 400 && w.At.X < edge + 1; k++) w.Tick(); bool over = w.At.X >= edge + 1 && Math.Abs(w.At.Y - top - higher) < .08; ok &= over; if (!over) told += FormattableString.Invariant($" {who}, {higher}: {w.At.X - edge:0.00} from the edge, {w.At.Y - top:0.00} above the deck;");
            }
            Check("everybody gets from the deck of a ship onto a higher quay", ok, $"{told}");
        }
        game.UnpatchAll("steps"); reg.Bodies.Clear(); reg.EntityCarriers.Clear(); reg.Spans.Clear(); reg.SpanCarriers.Clear(); return bad;
    }
}
