// What a body passes on to the ground with everything on it (no game required): run with -- stack
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

static class StackBench
{
    const double Dt = .025;
    static IWorldAccessor world; static Land land; static readonly List<SubGridBody> all = new(), order = new(); static readonly Dictionary<SubGridBody, double> riders = new(), pulls = new(), floats = new(); static readonly HashSet<Guid> paused = new(); static double dozed;
    static double Aboard(SubGridBody b) => riders.GetValueOrDefault(b); static double Ground(SubGridBody b) => Footing.OnGround(b, all, Aboard);

    static void Start()
    {
        all.Clear(); riders.Clear(); pulls.Clear(); floats.Clear(); paused.Clear(); HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
        void Weighs(string code, int id, double kg) => HungBench.Make(id, code, 0, EnumBlockMaterial.Wood, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(FormattableString.Invariant($"{{\"atlasMass\":{kg}}}"))); Weighs("sled", 2, 200 / 9.0); Weighs("stone", 3, 2600); Weighs("crate", 4, 300); Weighs("hull", 5, 60); Weighs("wheel", 6, 40);
        land = HungBench.Ground(world, HungBench.Make(1, "rock", 0, EnumBlockMaterial.Stone, false), (_, y, _) => y == 9);
    }
    static SubGridBody Put(string code, double x, double y, double z, int wide = 1, int deep = 1)
    {
        var b = new SubGridBody(Guid.NewGuid(), code, new Vec3d(), world); for (int i = 0; i < wide; i++) for (int k = 0; k < deep; k++) b.SetBlock(i, 0, k, "game:" + code); _ = b.Map; b.TakeAir(); b.SetPose(b.Position + (new Vec3d(x, y, z) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); all.Add(b); return b;
    }
    static SubGridBody Shape(string code, double x, double y, double z, params (int X, int Y)[] cells)
    {
        var b = new SubGridBody(Guid.NewGuid(), code, new Vec3d(), world); foreach (var c in cells) b.SetBlock(c.X, c.Y, 0, "game:" + code); _ = b.Map; b.TakeAir(); b.SetPose(b.Position + (new Vec3d(x, y, z) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); all.Add(b); return b;
    }
    /// <summary>
    /// A cart meets a slab, stairs, or a full block. What it gains in height it has to bring along as speed, or somebody has to pull: half a block is worth 3.1 blocks a second, and with what gets lost at the edge it takes about 4.5. The same thing on runners is stopped.
    /// </summary>
    static void Wheels(Action<string, bool, FormattableString> Check)
    {
        double Energy(SubGridBody b) { var w = b.AngularVelocity; var i = b.Spin(new Vec3d(0, 0, 1)); return b.Mass * (.5 * b.LinearVelocity.LengthSq() + Air.Gravity * b.Position.Y) + .5 * w.Z * w.Z / i.Z; }
        SubGridBody Cart(bool rolls, double x)
        {
            HungBench.Make(8, "roller", 0, EnumBlockMaterial.Wood, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(rolls ? "{\"atlasMass\":40,\"atlasRoll\":true,\"atlasRollAxis\":\"x\"}" : "{\"atlasMass\":40,\"atlasRunner\":\"iron\",\"atlasRollAxis\":\"x\"}"));
            var b = new SubGridBody(Guid.NewGuid(), "cart", new Vec3d(), world); foreach (int i in new[] { 0, 3 }) foreach (int k in new[] { 0, 2 }) b.SetBlock(i, 0, k, "game:roller"); for (int i = 0; i < 4; i++) for (int k = 0; k < 3; k++) b.SetBlock(i, 1, k, "game:sled");
            _ = b.Map; b.TakeAir(); b.SetPose(b.Position + (new Vec3d(x, 10, 10) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); all.Add(b); return b;
        }
        // Blocks from x = 12 on: how far each one is filled, and stairs with their upper half behind the lower one.
        void Edge(string what)
        {
            Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || y == 10 && x >= 12); var slab = HungBench.Make(7, "slab", 0, EnumBlockMaterial.Stone, false); slab.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .5f, 1) }; if (what == "snow") slab.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .25f, 1) }; var stair = HungBench.Make(9, "stair", 0, EnumBlockMaterial.Stone, false); stair.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .5f, 1), new Cuboidf(.5f, .5f, 0, 1, 1, 1) };
            foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = what is "slab" or "snow" ? slab : what == "stairs" && at.Item1 == 12 ? stair : HungBench.Yard.Known["game:rock"];
        }
        (double Got, double High, double Speed, double Tips, double Least) Roll(string what, bool rolls, double fast, double pull)
        {
            Edge(what); var cart = Cart(rolls, 6); Run(.3); cart.LinearVelocity.X = fast; double tips = 0, least = 1e9; for (int k = 0; k < Math.Max(6, 14 / fast) / Dt; k++) { cart.LinearVelocity.X += pull * Dt * Air.Gravity; if (pull > 0 && cart.LinearVelocity.X > fast) cart.LinearVelocity.X = fast; Run(Dt); tips = Math.Max(tips, 1 - cart.DirectionToWorld(new Vec3d(0, 1, 0)).Y); if (cart.LocalToWorld(new Vec3d(4, 0, 0)).X > 11.4) least = Math.Min(least, cart.LinearVelocity.X); if (cart.LocalToWorld(new Vec3d()).X > (pull > 0 ? 18 : 12.2)) break; }
            var low = cart.LocalToWorld(new Vec3d()); return (cart.LocalToWorld(new Vec3d(4, 0, 0)).X, low.Y - 10, cart.LinearVelocity.X, tips, least);
        }
        string Said((double Got, double High, double Speed, double Tips, double Least) r) => FormattableString.Invariant($"to {r.Got:0.0}, {r.High:0.00} up, {r.Speed:0.0} b/s, {r.Least:0.0} at the least, leant {r.Tips:0.00}");
        foreach (var (what, high) in new[] { ("slab", .5), ("stairs", 1.0) })
        {
            var told = new List<string>(); bool ok = true; foreach (double fast in new[] { 1.0, 3, 5 }) { var r = Roll(what, true, fast, 1); ok &= r.Got > 17 && Math.Abs(r.High - high) < .05 && r.Tips < .2; told.Add($"{fast:0}: {Said(r)}"); }
            Check($"a cart that is pulled as hard as it weighs gets up a {what}", ok, $"{string.Join("; ", told)}");
        }
        { var slow = Roll("slab", true, 2.5, 0); var quick = Roll("slab", true, 7, 0); double left = quick.Speed * quick.Speed, brought = 49 - 2 * Air.Gravity * .5, takes = 2.5; while (takes < 9 && Roll("slab", true, takes, 0).Got < 16) takes += .1; Check("one that nobody pulls pays for the height with its speed", slow.Got < 13.5 && slow.High < .3 && quick.Got > 16 && left < brought && quick.Speed > 1, $"2.5: {Said(slow)}; 7: {Said(quick)}, without any loss it would be {Math.Sqrt(brought):0.0}; it takes {takes:0.0} to get up"); }
        // Two wolves before a laden cart: a quarter of its weight. There the run-up counts. Close to the least speed little things decide, so it is looked at from where it is sure.
        foreach (var (what, sure) in new[] { ("slab", 2.0), ("stairs", 4.0) })
        {
            var told = new List<string>(); foreach (double fast in new[] { 1.0, 3, 5 }) told.Add(FormattableString.Invariant($"{fast:0}: {Said(Roll(what, true, fast, .25))}")); double least = .5; while (least < 9 && Roll(what, true, least, .25).Got < 17) least += .1; string stops = ""; for (int k = 0; k < 31; k++) if (Roll(what, true, sure + k * .1, .25).Got < 17) stops += FormattableString.Invariant($" {sure + k * .1:0.0}");
            Check($"with a quarter of its weight a cart gets up a {what} from {sure:0} blocks a second on", least > 1 && stops == "", $"{string.Join("; ", told)}; the least is {least:0.0}, stopped at:{(stops == "" ? " none" : stops)}");
        }
        { var r = Roll("block", true, 3, 1); var s = Roll("slab", false, 3, 1); Check("a full block stops a cart, and half of one stops runners", r.Got < 12.6 && r.High < .3 && s.Got < 12.6 && s.High < .3, $"block: {Said(r)}; runners: {Said(s)}"); }
        { var r = Roll("snow", true, 1.5, .2); Check("deep snow is no more to a cart than a low edge", r.Got > 17 && Math.Abs(r.High - .25) < .05, $"{Said(r)}"); }
        // Down again it goes on the same curve and does not drop. On level ground a wheel costs hardly more than any other foot.
        foreach (var (what, high) in new[] { ("slab", .5), ("stairs", 1.0) })
        {
            Edge(what); var cart = Cart(true, 14); cart.SetPose(cart.Position.AddCopy(0, high, 0), cart.Rotation); Run(.3); cart.LinearVelocity.X = -3; double tips = 0, falls = 0; for (int k = 0; k < 4 / Dt; k++) { Run(Dt); tips = Math.Max(tips, 1 - cart.DirectionToWorld(new Vec3d(0, 1, 0)).Y); falls = Math.Min(falls, cart.LinearVelocity.Y); }
            var low = cart.LocalToWorld(new Vec3d()); Check($"a cart rolls down a {what}", low.X < 7.5 && Math.Abs(low.Y - 10) < .03 && tips < .15 && falls > -4, $"to {low.X:0.0}, {low.Y - 10:0.00} up, leant {tips:0.00}, down with {-falls:0.0} at most");
        }
        {
            double Costs(bool rolls) { Edge("slab"); var cart = Cart(rolls, 2); Run(.3); var none = new List<SubGridBody>(); double best = 1e9; for (int n = 0; n < 30; n++) { var clock = Stopwatch.StartNew(); for (int k = 0; k < 200; k++) { cart.LinearVelocity.Y -= Air.Gravity * Dt; GroundContacts.Solve(cart, world, land, none, Dt); } best = Math.Min(best, clock.Elapsed.TotalMilliseconds * 5); } return best; }
            double plain = Costs(false), wheels = Costs(true); Check("wheels on level ground cost next to nothing", wheels - plain < 5, $"{wheels:0.0} microseconds a step for a cart of four wheels, {plain:0.0} on runners");
        }
        // Wherever a wheel stands before an edge, on it or behind it, there it stays: nothing pushes it away and nothing lifts it. For the first second it is held, until it stands.
        {
            double most = 0, up = 0, worst = 0; for (double x = 7; x < 9.4; x += .1) { Edge("slab"); var cart = Cart(true, x); double front = Math.Max(0, x + 3.9 - 12) > 0 ? .5 : 0, lean = Math.Asin(front / 3.8) / 2; cart.SetPose(cart.Position.AddCopy(0, front / 2 + .02, 0), new AtlasQuatD(0, 0, Math.Sin(lean), Math.Cos(lean))); for (int k = 0; k < 1 / Dt; k++) { Run(Dt); cart.LinearVelocity.X = 0; } double was = cart.Position.X, high = cart.Position.Y; Run(4); if (Math.Abs(cart.Position.X - was) > most) (most, worst) = (Math.Abs(cart.Position.X - was), x + 4 - 12); up = Math.Max(up, cart.Position.Y - high); }
            Check("a cart that is put down close to an edge or half over it stays there", most < .12 && up < .05, $"moved by {most:0.00} at the most, with its front {worst:0.0} behind the edge, and up by {up:0.00}");
        }
        // Over a gap there is nothing to go up on: the far side is a wall as high as it is from the ground in the gap.
        {
            string gaps = ""; bool ok = true; foreach (double fast in new[] { 1.0, 2.5 }) { Edge("slab"); foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = HungBench.Yard.Known["game:rock"]; land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || y == 10 && x != 14); foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10 && k.Item1 < 14).ToList()) HungBench.Yard.At[at] = HungBench.Yard.Known["game:slab"];
                var cart = Cart(true, 7); cart.SetPose(cart.Position.AddCopy(0, .5, 0), cart.Rotation); Run(.3); cart.LinearVelocity.X = fast; double e0 = Energy(cart), most = 0, high = 0; for (int k = 0; k < 8 / Dt; k++) { Run(Dt); most = Math.Max(most, (Energy(cart) - e0) / cart.Mass); high = Math.Max(high, cart.LocalToWorld(new Vec3d()).Y - 10); } ok &= most < .3 && high < .75; gaps += FormattableString.Invariant($" {fast}: {high:0.00} high, gained {most:0.0} J/kg;"); }
            Check("nothing lifts a cart over a gap for nothing", ok, $"{gaps}");
        }
        // A flight of four, as steep as stairs are. It is hauled up with a rope.
        {
            Start(); var rock = HungBench.Make(11, "rock", 0, EnumBlockMaterial.Stone, false); var step = HungBench.Make(9, "stair", 0, EnumBlockMaterial.Stone, false); step.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .5f, 1), new Cuboidf(.5f, .5f, 0, 1, 1, 1) }; land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || y is > 9 and < 14 && x >= y + 2);
            foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 > 9 && k.Item1 == k.Item2 + 2).ToList()) HungBench.Yard.At[at] = step;
            var cart = Cart(true, 6); Run(.3); double lean = 0; for (int k = 0; k < 14 / Dt && cart.LocalToWorld(new Vec3d()).X < 17; k++) { var way = cart.DirectionToWorld(new Vec3d(1, 0, 0)); if (cart.LinearVelocity.Dot(way) < 1.5) cart.LinearVelocity.Add(way * (1.3 * Air.Gravity * Dt)); Run(Dt); lean = Math.Max(lean, Math.Acos(Math.Min(1, cart.DirectionToWorld(new Vec3d(0, 1, 0)).Y)) * 57.3); }
            var low = cart.LocalToWorld(new Vec3d()); Check("a cart is hauled up a whole flight of stairs", low.X > 16.9 && Math.Abs(low.Y - 14) < .1, $"to {low.X:0.0}, {low.Y - 10:0.00} up, leant {lean:0} degrees");
        }
        // As fast as an aircraft touches down. From half a block it hops by one at the most, and whoever listens hears of the blow.
        {
            string all = ""; bool ok = true; foreach (double fast in new[] { 3.0, 10, 15 }) { Edge("slab"); var cart = Cart(true, 6); Run(.3); cart.PopTerrainStrikes(); cart.LinearVelocity.X = fast; double e0 = Energy(cart), high = 0, lean = 0, gain = 0, rest = cart.Position.Y; for (int k = 0; k < 3 / Dt; k++) { Run(Dt); high = Math.Max(high, cart.Position.Y); lean = Math.Max(lean, Math.Acos(Math.Min(1, cart.DirectionToWorld(new Vec3d(0, 1, 0)).Y)) * 57.3); gain = Math.Max(gain, (Energy(cart) - e0) / cart.Mass); } double hit = cart.PopTerrainStrikes().Select(s => s.Speed).DefaultIfEmpty(0).Max(); high -= rest; ok &= high < 1.6 && lean < 35 && gain < .1 && (fast < 5 ? hit < 3 : hit > 3); all += FormattableString.Invariant($" {fast}: up to {high:0.0}, leant {lean:0}, blow {hit:0.0}, left {cart.LinearVelocity.X:0.0};"); }
            Check("a fast wheel is not thrown up by a slab, and strikes it", ok, $"{all}");
        }
        // Snow: a wheel sinks in, and has fifteen hundredths of its load against it.
        {
            double Way(bool snow) { Start(); var under = HungBench.Yard.Known["game:rock"]; if (snow) { under = HungBench.Make(12, "snowblock", 0, EnumBlockMaterial.Snow, false); } land = HungBench.Ground(world, under, (_, y, _) => y == 9); var cart = Cart(true, 4); Run(.3); double from = cart.Position.X; cart.LinearVelocity.X = 3; Run(6); return cart.Position.X - from; }
            double soft = Way(true), hard = Way(false), want = 9 / (2 * .15 * Air.Gravity); Check("snow brakes a wheel", Math.Abs(soft - want) < .3 && hard > 2 * want, $"rolls on for {soft:0.0} in snow, should be {want:0.0}, and for {hard:0.0} on rock");
        }
    }
    static void Sleep(SubGridBody b) { b.IsSleeping = true; b.LinearVelocity = new Vec3d(); b.AngularVelocity = new Vec3d(); b.Footing.Rest(b, all.ToDictionary(o => o.Id), world.BlockAccessor); }
    static readonly Dictionary<Guid, SubGridBody> known = new(); static void Doze() => Footing.Relieve(all, known);
    /// <summary>Water, as far as it matters here: every corner is lifted by how deep it is in, and that swings out within a second or two.</summary>
    static void Float(SubGridBody b, double level)
    {
        double x1 = b.LocalMax.X + 1, z1 = b.LocalMax.Z + 1; Vec3d lift = new(), turn = new(); foreach (double x in new[] { 0, x1 }) foreach (double z in new[] { 0, z1 }) { var p = b.LocalToWorld(new Vec3d(x, 0, z)); double f = Math.Max(0, level - p.Y) * x1 * z1 / 4 * 1000 * Air.Gravity - b.VelocityAt(p).Y * x1 * z1 / 4 * 400; lift.Y += f; var r = p - b.Position; turn.Add(new Vec3d(-r.Z * f, 0, r.X * f)); }
        b.LinearVelocity = b.LinearVelocity + lift * (Dt / b.Moves); b.AngularVelocity = b.AngularVelocity + b.Spin(turn) * Dt;
    }
    /// <summary>The same order as on the server: weight, contacts, a step on, and what it has pressed with.</summary>
    static void Run(double seconds, SideRegistry joined = null)
    {
        for (int k = 0; k < seconds / Dt; k++)
        {
            joined?.Joints.SolveStep(Dt, world, id => all.Find(b => b.Id == id), all, new HashSet<Guid>()); Footing.FromBelow(all, order);
            if ((dozed += Dt) >= .2) { dozed = 0; Doze(); }
            foreach (var b in order)
            {
                if (paused.Contains(b.Id)) continue;
                if (b.IsAnchored) { b.Footing.Clear(); continue; } if (b.IsSleeping) { if (!b.Footing.Lies(b, all.ToDictionary(o => o.Id), Dt, paused)) b.Wake(); continue; } b.LinearVelocity = b.LinearVelocity + b.AccumulatedForce * (Dt / b.Moves); b.AngularVelocity = b.AngularVelocity + b.Spin(b.AccumulatedTorque) * Dt; b.AccumulatedForce.Set(0, 0, 0); b.AccumulatedTorque.Set(0, 0, 0);
                b.LinearVelocity.Y += (pulls.GetValueOrDefault(b) - (b.Mass + Aboard(b)) * Air.Gravity) * Dt / b.Moves; var near = all.Where(o => o != b).ToList(); if (floats.TryGetValue(b, out double level)) Float(b, level);
                if (joined == null && !b.Sprung) b.Grounded = GroundContacts.Solve(b, world, land, near, Dt); else { b.Pressed(out _, out _); b.Footing.Level = Footing.Far; } var (from, turned) = (b.Position.Clone(), b.RotationQuat); HungBench.Move(b, Dt); if (joined == null) BodyContacts.Resolve(b, from, turned, world, land, near); if (joined != null) AtlasCore.AtlasPhysicsModSystem.ApplyBodyTerrainFloor(b, world, joined, out _); b.Footing.Step(Dt);
            }
        }
    }

    public static int All()
    {
        int bad = 0; void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); } bool Near(double is_, double should) => Math.Abs(is_ - should) < Math.Max(3, .02 * should);
        Start(); var sled = Put("sled", 10, 10, 10, 3, 3); Run(1); double bare = Ground(sled); var stone = Put("stone", 11, 11, 11); Run(1); double loaded = Ground(sled); Check("a sled of 200 kg with a stone of 2600 kg on it", Near(bare, 200) && Near(loaded, 2800) && Near(Ground(stone), 0), $"{bare:0} kg without, {loaded:0} with the stone, the stone itself {Ground(stone):0}");
        stone.IsSleeping = true; double least = 1e9, most = 0; for (int k = 0; k < 40; k++) { Run(.05); least = Math.Min(least, Ground(sled)); most = Math.Max(most, Ground(sled)); } Check("also while the stone sleeps and the sled does not", Near(least, 2800) && Near(most, 2800), $"{least:0} to {most:0} kg over two seconds");
        sled.IsSleeping = true; Run(1); Check("and when both sleep", Near(Ground(sled), 2800), $"{Ground(sled):0} kg"); all.Remove(stone); double gone = Ground(sled); sled.IsSleeping = false; Run(1); Check("200 kg again when the stone is lifted off", Near(gone, 200) && Near(Ground(sled), 200), $"{gone:0} kg at once, {Ground(sled):0} later");
        riders[sled] = 160; Run(1.5); double two = Ground(sled); riders.Clear(); pulls[sled] = 50 * Air.Gravity; Run(1.5); double held = Ground(sled); pulls[sled] = 400 * Air.Gravity; Run(1); Check("people aboard count, what a rope bears does not", Near(two, 360) && Near(held, 150) && Near(Ground(sled), 0), $"{two:0} kg with two people, {held:0} with 50 kg borne from above, {Ground(sled):0} in the air");

        Start(); sled = Put("sled", 10, 10, 10, 3, 3); Put("stone", 11, 11, 11); var crate = Put("crate", 11, 12, 11); Run(1.5); double pile = Ground(sled); crate.IsAnchored = true; Check("a pile of three", Near(pile, 3100), $"{pile:0} kg, should be 3100"); crate.IsAnchored = false;
        // A heavy body on a light one, which was pushed out of its way before: the stone sank in by a fifth of a block.
        foreach (var (kg, under) in new[] { ("stone", "sled"), ("crate", "stone") }) { Start(); var low = Put(under, 10, 10, 10, under == "sled" ? 3 : 1, under == "sled" ? 3 : 1); var top = Put(kg, under == "sled" ? 11 : 10, 11, under == "sled" ? 11 : 10); double deep = 0, quick = 0; for (int k = 0; k < 80; k++) { Run(Dt); deep = Math.Max(deep, 11 - top.LocalToWorld(new Vec3d()).Y); quick = Math.Max(quick, low.LinearVelocity.Length() + top.LinearVelocity.Length()); } Check($"a {kg} rests on a {under}", deep < .01 && quick < .02, $"sinks in by {deep:0.0000}, moves with {quick:0.0000} at most"); }
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 12, 11, 12); double turns = 0; for (int k = 0; k < 80; k++) { Run(Dt); turns = Math.Max(turns, sled.AngularVelocity.Length()); } Check("nor does one in its corner rock it", turns < .05 && sled.AngularVelocity.Length() < .005 && stone.LocalToWorld(new Vec3d()).Y > 10.98, $"turns with {turns:0.000} at most and {sled.AngularVelocity.Length():0.0000} in the end, the stone at {stone.LocalToWorld(new Vec3d()).Y - 10:0.000}");
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 13, 11); Run(3); Check("a stone that falls two blocks comes to rest on it", Math.Abs(stone.LocalToWorld(new Vec3d()).Y - 11) < .05 && Math.Abs(sled.LocalToWorld(new Vec3d()).Y - 10) < .05 && Near(Ground(sled), 2800), $"the stone at {stone.LocalToWorld(new Vec3d()).Y - 10:0.000}, the sled at {sled.LocalToWorld(new Vec3d()).Y - 10:0.000}, {Ground(sled):0} kg");
        Start(); sled = Put("sled", 5, 10, 10, 3, 3); stone = Put("stone", 6, 11, 11); Run(.5); double sat = stone.Position.X - sled.Position.X, wild = 0; for (int k = 0; k < 80; k++) { sled.LinearVelocity.X += Math.Clamp((1.5 - sled.LinearVelocity.X) * 14000, 0, 2800 * 14) * Dt / sled.Moves; Run(Dt); wild = Math.Max(wild, Math.Abs(sled.LinearVelocity.Z) + Math.Abs(sled.LinearVelocity.Y)); } Check("a stone rides along on a sled that is pulled", Math.Abs(stone.Position.X - sled.Position.X - sat) < .6 && sled.Position.X > 7.4 && wild < .1, $"the sled went {sled.Position.X - 6.5:0.0} blocks, the stone slid {stone.Position.X - sled.Position.X - sat:0.00} on it, sideways and up {wild:0.00}");
        Start(); SubGridBody left = Put("sled", 8, 10, 10, 3, 3), right = Put("sled", 13, 10, 10, 3, 3); var across = Put("crate", 10, 11, 11, 4); Run(1.5); double a = Ground(left), b2 = Ground(right); Check("a beam that lies on two sleds is shared", Near(a + b2, 400 + across.Mass) && Math.Abs(a - b2) < .05 * (a + b2), $"{a:0} and {b2:0} kg, together they should be {400 + across.Mass:0}");
        Start(); var ship = Put("hull", 10, 10, 10, 5, 5); ship.IsAnchored = true; riders[ship] = 80; Put("crate", 12, 11, 12); Run(1); Check("what is anchored passes on everything", Near(Ground(ship), ship.Mass + 380), $"{Ground(ship):0} kg, should be {ship.Mass + 380:0}");
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); double fresh = Ground(sled); Check("before it has been weighed it is its own weight", Near(fresh, 200), $"{fresh:0} kg");

        // Cargo that has fallen asleep belongs to what it lies on: it presses on, and goes along.
        foreach (bool first in new[] { false, true })
        {
            Start(); sled = Put("sled", 5, 10, 10, 3, 3); stone = Put("stone", 6, 11, 11); if (first) all.Reverse(); Run(1); Sleep(stone); double seat = stone.Position.X - sled.Position.X, from = sled.Position.X, light = 1e9; Run(1); light = Math.Min(light, Ground(sled)); for (int k = 0; k < 80; k++) { sled.LinearVelocity.X += Math.Clamp((1.5 - sled.LinearVelocity.X) * 14000, 0, 2800 * 14) * Dt / sled.Moves; Run(Dt); }
            Check("a stone that sleeps on a sled goes along when it is pulled, " + (first ? "the stone worked out first" : "the sled worked out first"), !stone.IsSleeping && Math.Abs(stone.Position.X - sled.Position.X - seat) < .6 && Math.Abs(stone.LocalToWorld(new Vec3d()).Y - 11) < .05 && sled.Position.X - from is > .8 and < 3.2 && Near(light, 2800), $"the sled went {sled.Position.X - from:0.0} blocks, the stone slid {stone.Position.X - sled.Position.X - seat:0.00} on it, asleep {stone.IsSleeping}, {light:0} kg while it slept");
        }
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 11, 11); Run(1); Sleep(stone); all.Remove(sled); Run(1); Check("and wakes when that is gone", !stone.IsSleeping && stone.LocalToWorld(new Vec3d()).Y < 10.1, $"asleep {stone.IsSleeping}, at {stone.LocalToWorld(new Vec3d()).Y - 10:0.00}");
        // Two hooks that lie in each other, high in the air. Neither may take the other for the ground.
        Start(); var hook = Shape("crate", 10, 20, 10, (1, 0), (2, 0), (3, 0), (4, 0), (4, 1), (4, 2), (4, 3), (3, 3), (2, 3), (1, 3)); var eye = Shape("crate", 10, 21, 10, (0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1)); hook.Footing.Level = eye.Footing.Level = 0; hook.Grounded = eye.Grounded = true; Run(1); Check("two bodies that hold on to each other in the air fall", hook.LinearVelocity.Y < -9.7 && eye.LinearVelocity.Y < -9.7, $"{hook.LinearVelocity.Y:0.0} and {eye.LinearVelocity.Y:0.0} blocks a second after one second, should be {-Air.Gravity:0.0}");
        // Over the edge with a stone on it: from there both fall, and the stone does not shoot the sled down.
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 11, 11); Run(1); double hard = 0; HungBench.Yard.At.Clear(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (_, _, _) => false); for (int k = 0; k < 6; k++) { double before = sled.LinearVelocity.Y; Run(Dt); hard = Math.Max(hard, before - sled.LinearVelocity.Y); } Check("a sled that loses the ground falls no faster than anything else", hard < Air.Gravity * Dt * 1.5, $"at most {hard:0.00} blocks a second faster in one step, free fall is {Air.Gravity * Dt:0.00}");
        // Released after a long time at anchor it knows its weight at once.
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 11, 11); sled.IsAnchored = true; Run(6); sled.IsAnchored = false; double soon = 1e9; Run(.5); for (int k = 0; k < 10; k++) { Run(.1); soon = Math.Min(soon, Ground(sled)); } Check("weighed right half a second after its anchor is up", Math.Abs(soon - 2800) < 90, $"{soon:0} kg at the least");
        // Crates piled like cannon balls: each rests on up to four, so there are a quarter of a million ways down.
        Start(); for (int h = 0; h < 9; h++) for (int x = 0; x < 9 - h; x++) for (int z = 0; z < 9 - h; z++) Put("crate", 2 + x * 1.02 + h * .51, 10 + h * 1.001, 2 + z * 1.02 + h * .51); foreach (var b in all) foreach (var o in all) if (Math.Abs(b.Position.Y - o.Position.Y - 1.001) < .01 && Math.Abs(b.Position.X - o.Position.X) < .6 && Math.Abs(b.Position.Z - o.Position.Z) < .6) b.Footing.On(o, 1); foreach (var b in all) { if (b.Position.Y < 10.8) b.Footing.OnLand(1); b.Footing.Step(Dt); } var pileClock = Stopwatch.StartNew(); double corner = Ground(all[40]); Check("a big pile is no work", pileClock.Elapsed.TotalMilliseconds < 20, $"{pileClock.Elapsed.TotalMilliseconds:0.0} ms for {all.Count} crates, {corner:0} kg below the middle");

        // The ground under a sleeper: dug away, or snow that has fallen on it.
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); Run(1); Sleep(sled); bool still = sled.Footing.Same(world.BlockAccessor); var taken = HungBench.Yard.At[(10, 9, 10)]; HungBench.Yard.At.Remove((10, 9, 10)); bool dug = sled.Footing.Same(world.BlockAccessor); HungBench.Yard.At[(10, 9, 10)] = taken; HungBench.Yard.At[(12, 10, 12)] = HungBench.Make(7, "snow", 0, EnumBlockMaterial.Snow, false); bool snowed = sled.Footing.Same(world.BlockAccessor); Check("a sleeper notices when the ground at its feet changes", still && !dug && !snowed, $"unchanged {still}, after digging {dug}, after snow {snowed}");
        // From bare ground onto something low, drawn along at a walk, a trot and a gallop. Where the ground is one block thick, and where it is solid.
        foreach (var (high, passes) in new[] { (.125f, true), (.25f, true), (.5f, false) }) foreach (bool thick in new[] { false, true })
        {
            string told = ""; bool ok = true;
            foreach (double fast in new[] { 1.0, 2, 3.5, 5 })
            {
                Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || thick && y < 9 || y == 10 && x >= 12); var layer = HungBench.Make(7, "layer", 0, EnumBlockMaterial.Snow, false); layer.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, high, 1) }; foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = layer;
                sled = Put("sled", 8, 10, 10, 3, 3); Run(.3); double slowest = 1e9, tips = 0; for (int k = 0; k < Math.Max(2, 4 / fast) / Dt; k++) { sled.LinearVelocity.X += Math.Clamp(fast - sled.LinearVelocity.X, 0, 10 * Dt); Run(Dt); if (k > 20 || fast < 3) if (sled.LocalToWorld(new Vec3d(3, 0, 0)).X > 11.7) slowest = Math.Min(slowest, sled.LinearVelocity.X); tips = Math.Max(tips, sled.AngularVelocity.Length()); }
                double got = sled.LocalToWorld(new Vec3d(3, 0, 0)).X; ok &= passes ? got > 13 && slowest > fast * .4 : got < 12.2; told += FormattableString.Invariant($"{(told == "" ? "" : ", ")}at {fast:0.0} it got to {got:0.0}, {slowest:0.0} at the slowest, turned with {tips:0.0}");
            }
            Check($"an edge of {high.ToString(System.Globalization.CultureInfo.InvariantCulture)} at 12 " + (passes ? "lets a sled pass" : "stops a sled") + (thick ? ", on solid ground" : ", on a jetty"), ok, $"{told}");
        }
        // The same with the side of the jetty one block beside the sled, left or right. It is drawn straight ahead, so it stays on its line, and against what stops it as well.
        foreach (bool deck in new[] { false, true }) foreach (float high in new[] { .125f, .25f, .5f, 1f }) foreach (bool port in new[] { true, false })
        {
            string told = ""; bool ok = true;
            foreach (double fast in new[] { 1.0, 3, 5 })
            {
                Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, z) => (port ? z >= 9 : z < 14) && !deck && (y == 9 || y == 10 && x >= 12)); var layer = HungBench.Make(7, "layer", 0, EnumBlockMaterial.Ceramic, false); layer.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, high, 1) }; foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = layer;
                if (deck) { layer.Attributes = HungBench.Make(8, "deck", 0, EnumBlockMaterial.Wood, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasMass\":4000}")); var raft = new SubGridBody(Guid.NewGuid(), "deck", new Vec3d(), world); for (int x = 0; x < 20; x++) for (int z = port ? 9 : 4; z < (port ? 20 : 14); z++) { raft.SetBlock(x, 0, z, "game:deck"); if (x >= 12) raft.SetBlock(x, 1, z, "game:layer"); } _ = raft.Map; raft.TakeAir(); raft.SetPose(raft.Position + (new Vec3d(0, 9, 0) - raft.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); raft.IsAnchored = true; all.Add(raft); }
                sled = Put("sled", 8, 10, 10, 4, 3); Run(.3); double aside = 0, turned = 0, low = 0; for (int k = 0; k < 3 / Dt; k++) { sled.LinearVelocity.X += Math.Clamp(fast - sled.LinearVelocity.X, 0, 10 * Dt); Run(Dt); if (sled.LocalToWorld(new Vec3d(4, 0, 0)).X > 19) break; aside = Math.Max(aside, Math.Abs(sled.LocalToWorld(new Vec3d(2, 0, 1.5)).Z - 11.5)); turned = Math.Max(turned, Math.Abs(sled.DirectionToWorld(new Vec3d(1, 0, 0)).Z) * 57.3); low = Math.Min(low, sled.LocalToWorld(new Vec3d(4, 0, 1.5)).Y - 10); }
                double got = sled.LocalToWorld(new Vec3d(4, 0, 1.5)).X; ok &= aside < .1 && turned < 5 && low > -.05 && (high > .3 ? got < 12.2 : deck || got > 13); told += FormattableString.Invariant($"{(told == "" ? "" : ", ")}at {fast:0.0} it got to {got:0.0}, {aside:0.00} aside, turned by {turned:0}, {-low:0.00} deep");
            }
            Check(FormattableString.Invariant($"an edge of {high} on a narrow ") + (deck ? "deck" : "jetty") + (port ? ", its side on the left" : ", its side on the right"), ok, $"{told}");
        }
        // Along a row of posts at the side of a jetty and of a deck: they stand in the middle of their blocks and touch nothing.
        foreach (bool deck in new[] { false, true })
        {
            Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, z) => !deck && z >= 9 && (y == 9 || y == 10 && z == 9)); var post = HungBench.Make(7, "layer", 0, EnumBlockMaterial.Wood, false); post.CollisionBoxes = new[] { new Cuboidf(.4f, 0, .4f, .6f, 1, .6f) }; foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = post;
            if (deck) { HungBench.Make(8, "deck", 0, EnumBlockMaterial.Wood, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasMass\":4000}")); var raft = new SubGridBody(Guid.NewGuid(), "deck", new Vec3d(), world); for (int x = 0; x < 20; x++) for (int z = 9; z < 20; z++) { raft.SetBlock(x, 0, z, "game:deck"); if (z == 9) raft.SetBlock(x, 1, z, "game:layer"); } _ = raft.Map; raft.TakeAir(); raft.SetPose(raft.Position + (new Vec3d(0, 9, 0) - raft.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); raft.IsAnchored = true; all.Add(raft); }
            sled = Put("sled", 5, 10, 9.95, 4, 3); Run(.3); double aside = 0, turned = 0; for (int k = 0; k < 3 / Dt; k++) { sled.LinearVelocity.X += Math.Clamp(2 - sled.LinearVelocity.X, 0, 10 * Dt); Run(Dt); aside = Math.Max(aside, Math.Abs(sled.LocalToWorld(new Vec3d(2, 0, 1.5)).Z - 11.45)); turned = Math.Max(turned, Math.Abs(sled.DirectionToWorld(new Vec3d(1, 0, 0)).Z) * 57.3); }
            Check("a sled goes along beside posts on a " + (deck ? "deck" : "jetty"), aside < .1 && turned < 5 && sled.LocalToWorld(new Vec3d(4, 0, 0)).X > 13, $"it got to {sled.LocalToWorld(new Vec3d(4, 0, 0)).X:0.0}, {aside:0.00} aside, turned by {turned:0}");
        }
        // The ground here is three quarters of a block high, and what stands before the sled begins a quarter higher or less, with something on it. All of it together is a wall, however thin the parts are. At a thin panel it may hop a little: a corner that is past its middle in one step comes out behind it.
        foreach (var (base0, on, thin) in new[] { (1f, .125f, 1f), (1f, .25f, 1f), (.875f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, .125f) })
        {
            string told = ""; bool ok = true; double far0 = 0, up0 = 0;
            foreach (double fast in new[] { 2.0, 4, 6, 10, 14 }) for (double from = 3; from < 3.1; from += .013)
            {
                Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || y == 10 && x >= 20); Block Of(int id, string code, float to) { var b = HungBench.Make(id, code, 0, EnumBlockMaterial.Stone, false); b.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, to, 1) }; return b; } Block floor = Of(7, "floor", .75f), low = Of(8, "low", base0), top0 = Of(9, "top0", on); top0.CollisionBoxes[0].X2 = thin; foreach (var at in HungBench.Yard.At.Keys.ToList()) HungBench.Yard.At[at] = at.Item2 == 10 ? top0 : at.Item1 >= 20 ? low : floor;
                sled = Put("sled", from, 9.75, 10, 4, 3); Run(.3); double rose = 0; for (int k = 0; k < Math.Max(2, 16 / fast) / Dt; k++) { sled.LinearVelocity.X += Math.Clamp(fast - sled.LinearVelocity.X, 0, 10 * Dt); if (k == 0) sled.LinearVelocity.X = fast; Run(Dt); rose = Math.Max(rose, sled.LocalToWorld(new Vec3d(4, 0, 1.5)).Y - 9.75); }
                double got = sled.LocalToWorld(new Vec3d(4, 0, 1.5)).X; ok &= got is > 19.7 and < 20.05 && rose < (thin < 1 ? .2 : .1); far0 = Math.Max(far0, got); up0 = Math.Max(up0, rose); if (got is > 19.7 and < 20.05 && rose < (thin < 1 ? .2 : .1)) continue; told += FormattableString.Invariant($", at {fast:0.0} from {from:0.000} to {got:0.00} and up {rose:0.00}");
            }
            Check(FormattableString.Invariant($"{base0} with {on} on it{(thin < 1 ? ", a thin panel," : "")} is a wall for what stands at .75"), ok, $"it got to {far0:0.00} at the most and rose by {up0:0.00}{told}");
        }
        // Under a ceiling, with something thin beside it in the same block: it rises until it touches.
        {
            Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y is 9 or 12 || y == 11 && x is 10 or 11); Block Bar(int id, string code, float from, float to) { var b = HungBench.Make(id, code, 0, EnumBlockMaterial.Wood, false); b.CollisionBoxes = new[] { new Cuboidf(from, 0, 0, to, 1, 1) }; return b; } Block bar0 = Bar(7, "one", 0, .1f), bar1 = Bar(8, "other", .9f, 1); foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 11).ToList()) HungBench.Yard.At[at] = at.Item1 == 10 ? bar0 : bar1;
            var lifted = Put("crate", 10.5, 10.2, 10.3); pulls[lifted] = lifted.Mass * 1.05 * Air.Gravity; Run(4); double top = lifted.LocalToWorld(new Vec3d(0, 1, 0)).Y; Check("a crate that rises slowly gets up to the ceiling", top is > 11.95 and < 12.02, $"its top is at {top - 12:0.00} from it, {lifted.LocalToWorld(new Vec3d()).X - 10.5:0.00} aside");
        }
        // A sled on a bridge never sleeps, the stone on it does. When their land is not loaded for five minutes the sled is left alone, and the stone may not go on pressing.
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 11, 11); Run(1); Sleep(stone); paused.Add(sled.Id); Run(300); paused.Clear(); double jolt = 0; for (int k = 0; k < 40; k++) { Run(Dt); jolt = Math.Max(jolt, sled.LinearVelocity.Length() + sled.AngularVelocity.Length() + stone.LinearVelocity.Length()); } Check("what sleeps on a body that is left alone does not pile up weight on it", jolt < .1 && Near(Ground(sled), 2800), $"after five minutes it moves with {jolt:0.00} at most, {Ground(sled):0} kg on the ground");
        // Aboard a ship that floats: a stone on a sled, and one that sleeps on the deck.
        Start(); ship = Put("hull", 10, 20, 10, 7, 7); floats[ship] = 20.1; sled = Put("sled", 12, 21, 12, 3, 3); stone = Put("stone", 13, 22, 13); Run(4); double sinks = 0; for (int k = 0; k < 80; k++) { Run(Dt); sinks = Math.Max(sinks, 1 - (stone.LocalToWorld(new Vec3d()).Y - sled.LocalToWorld(new Vec3d()).Y)); } double into = 1 - (sled.LocalToWorld(new Vec3d(1.5, 0, 1.5)).Y - ship.LocalToWorld(new Vec3d(3.5, 0, 3.5)).Y);
        Check("on a ship a heavy stone stands on a light sled, too", sinks < .01 && into < .04, $"it is {sinks:0.000} deep in the sled at most, the sled {into:0.000} in the deck, the ship at {ship.LocalToWorld(new Vec3d()).Y - 20:0.00}");
        Start(); ship = Put("hull", 10, 20, 10, 7, 7); floats[ship] = 20.1; stone = Put("stone", 13, 21, 13); Run(5); double swims = ship.LocalToWorld(new Vec3d()).Y, up = 0; int woke = 0; double since = 0; Sleep(stone); for (int k = 0; k < 30 / Dt; k++) { Run(Dt); up = Math.Max(up, Math.Abs(ship.LocalToWorld(new Vec3d()).Y - swims)); if (stone.IsSleeping) continue; if (since == 0) woke++; if ((since += Dt) > 2) { Sleep(stone); since = 0; } }
        Check("cargo that sleeps on a ship weighs on it as before", woke == 0 && up < .01, $"it woke {woke} times in half a minute, the ship moved by {up:0.000}");
        // On wheels it is the springs that bear it. Here they are the water, and the carrier says that it is sprung.
        Start(); ship = Put("hull", 10, 20, 10, 7, 7); floats[ship] = 20.1; ship.Sprung = true; stone = Put("stone", 13, 21, 13); Run(5); swims = ship.LocalToWorld(new Vec3d()).Y; Sleep(stone); up = 0; bool slept = true; for (int k = 0; k < 10 / Dt; k++) { Run(Dt); up = Math.Max(up, Math.Abs(ship.LocalToWorld(new Vec3d()).Y - swims)); slept &= stone.IsSleeping; } Check("and on a carrier with springs", slept && up < .01, $"asleep all the time {slept}, the carrier moved by {up:0.000}");
        // A hull afloat stops at a shore whose top lies just above its keel, and backs off cleanly.
        Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 2 || x >= 13 && y is > 2 and <= 10);
        ship = Put("hull", 6, 10.75, 10, 5, 5); floats[ship] = 10.85; Run(1); double keel0 = ship.LocalToWorld(new Vec3d()).Y, past = 0, shoreRise = 0;
        for (int k = 0; k < 4 / Dt; k++) { ship.LinearVelocity.X += Math.Clamp(3 - ship.LinearVelocity.X, 0, 10 * Dt); Run(Dt); past = Math.Max(past, ship.LocalToWorld(new Vec3d(5, 0, 2.5)).X - 13); shoreRise = Math.Max(shoreRise, ship.LocalToWorld(new Vec3d()).Y - keel0); }
        bool shoreAfloat = ship.Footing.Afloat; for (int k = 0; k < 2 / Dt; k++) { ship.LinearVelocity.X += Math.Clamp(-3 - ship.LinearVelocity.X, -10 * Dt, 0); Run(Dt); }
        double backed = 13 - ship.LocalToWorld(new Vec3d(5, 0, 2.5)).X; Check("a hull afloat stops at the shore instead of climbing it", shoreAfloat && past < .25 && shoreRise < .25 && backed > 2, $"afloat {shoreAfloat}, past shore {past:0.00}, rose {shoreRise:0.00}, backed off {backed:0.00}");
        // Even with its stern grounded on a shoal (Level == 0, !Afloat), a hull over 1-block-deep shallow water still stops at the shore.
        Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, _) => y == 9 || (x <= 9 || x >= 13) && y == 10);
        var shoal = HungBench.Make(14, "shoal", 0, EnumBlockMaterial.Stone, false); shoal.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .75f, 1) };
        foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10 && k.Item1 <= 9).ToList()) HungBench.Yard.At[at] = shoal;
        ship = Put("hull", 7.5, 10.75, 10, 5, 5); floats[ship] = 10.77; Run(.5); double shoalKeel0 = ship.LocalToWorld(new Vec3d()).Y, shoalPast = 0, shoalRise = 0; bool sawGrounded = false;
        for (int k = 0; k < 4 / Dt; k++) { ship.LinearVelocity.X += Math.Clamp(3 - ship.LinearVelocity.X, 0, 10 * Dt); Run(Dt); double bowX = ship.LocalToWorld(new Vec3d(5, 0, 2.5)).X; if (bowX > 12.7 && ship.Footing.Level == 0 && !ship.Footing.Afloat) sawGrounded = true; shoalPast = Math.Max(shoalPast, bowX - 13); shoalRise = Math.Max(shoalRise, ship.LocalToWorld(new Vec3d()).Y - shoalKeel0); }
        Check("a hull whose stern brushes a shoal over 1-block-deep water still stops at the shore", sawGrounded && shoalPast < .25 && shoalRise < .25, $"sawGrounded {sawGrounded}, past shore {shoalPast:0.00}, rose {shoalRise:0.00}");
        // A sled flush with the edge of a narrow jetty passes low snow/slab layers cleanly without being shoved sideways off the jetty.
        foreach (float flushH in new[] { .125f, .25f })
        {
            string flushTold = ""; bool flushOk = true;
            foreach (double fast in new[] { 1.0, 3, 5 })
            {
                Start(); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, z) => z >= 10 && (y == 9 || y == 10 && x >= 12));
                var layer = HungBench.Make(7, "layer", 0, EnumBlockMaterial.Ceramic, false); layer.CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, flushH, 1) };
                foreach (var at in HungBench.Yard.At.Keys.Where(k => k.Item2 == 10).ToList()) HungBench.Yard.At[at] = layer;
                sled = Put("sled", 8, 10, 10.05, 4, 2); Run(.3); double aside = 0, turned = 0;
                for (int k = 0; k < 3 / Dt; k++) { sled.LinearVelocity.X += Math.Clamp(fast - sled.LinearVelocity.X, 0, 10 * Dt); Run(Dt); if (sled.LocalToWorld(new Vec3d(4, 0, 0)).X > 19) break; aside = Math.Max(aside, Math.Abs(sled.LocalToWorld(new Vec3d(2, 0, 1)).Z - 11.05)); turned = Math.Max(turned, Math.Abs(sled.DirectionToWorld(new Vec3d(1, 0, 0)).Z) * 57.3); }
                double got = sled.LocalToWorld(new Vec3d(4, 0, 1)).X; flushOk &= got > 13 && aside < .1 && turned < 5;
                flushTold += FormattableString.Invariant($"{(flushTold == "" ? "" : ", ")}at {fast:0.0} to {got:0.0}, {aside:0.00} aside, turned {turned:0}");
            }
            Check(FormattableString.Invariant($"an edge of {flushH} flush with a narrow jetty does not shove a sled off"), flushOk, $"{flushTold}");
        }
        // A balloon carries cold air in its inertia without extra weight: falling cold it is not afloat, hovering with cargo it is and does not drift up.
        Start(); var cloth = HungBench.Make(13, "cloth", 0, EnumBlockMaterial.Cloth, false); cloth.Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasCloth\":true,\"atlasMass\":2}"));
        var flyer = new SubGridBody(Guid.NewGuid(), "airship", new Vec3d(), world); for (int x = 0; x < 5; x++) for (int z = 0; z < 5; z++) flyer.SetBlock(x, 0, z, "game:hull"); for (int x = -1; x < 6; x++) for (int y = 4; y < 11; y++) for (int z = -1; z < 6; z++) if (x is -1 or 5 || y is 4 or 10 || z is -1 or 5) flyer.SetBlock(x, y, z, "game:cloth");
        _ = flyer.Map; flyer.TakeAir(); flyer.SetPose(flyer.Position + (new Vec3d(10, 40, 10) - flyer.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); all.Add(flyer);
        Run(.5); bool coldAfloat = flyer.Footing.Afloat; int coldLevel = flyer.Footing.Level;
        flyer.LinearVelocity.Set(0, 0, 0); flyer.AngularVelocity.Set(0, 0, 0); flyer.SetPose(flyer.Position + (new Vec3d(10, 40, 10) - flyer.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1));
        crate = Put("crate", 12, 41, 12); pulls[flyer] = (flyer.Mass + crate.Mass) * Air.Gravity; Run(1); double hoverVy0 = flyer.LinearVelocity.Y; Run(2); double hoverDv = flyer.LinearVelocity.Y - hoverVy0;
        Check("a balloon in free fall is not afloat, and hovering with cargo holds speed", !coldAfloat && coldLevel == Footing.Far && flyer.Footing.Afloat && Math.Abs(hoverDv) < .01, $"cold afloat {coldAfloat} level {coldLevel}, hover afloat {flyer.Footing.Afloat} dv {hoverDv:0.0000}");
        // Three on top of each other on a sled that is awake. The one at the top is taken away.
        Start(); sled = Put("sled", 10, 10, 10, 3, 3); stone = Put("stone", 11, 11, 11); crate = Put("stone", 11, 12, 11); Run(1.5); Sleep(stone); Sleep(crate); Run(1); double three = Ground(sled); all.Remove(crate); Run(3); double felt = sled.Footing.Borne; Check("a sleeper in the middle of a pile does not press with what has gone", Near(three, 5400) && Near(felt, 2600), $"{three:0} kg with both, afterwards it presses with {felt:0} instead of 2600");
        // One end on a ledge of two blocks, the other on two light crates. The end on the ledge touches first.
        Start(); foreach (int z in Enumerable.Range(8, 6)) for (int y = 10; y < 12; y++) HungBench.Yard.At[(13, y, z)] = HungBench.Yard.Known["game:rock"]; land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, z) => y == 9 || x == 13 && y is 10 or 11 && z is >= 8 and < 14); var foot = Put("crate", 10, 10, 10); var mid = Put("crate", 10, 11, 10); var beam = Put("stone", 10, 12.02, 10, 4); beam.SetPose(beam.Position, new AtlasQuatD(0, 0, -.003, 1)); double sank = 0, away = 0; for (int k = 0; k < 160; k++) { Run(Dt); sank = Math.Max(sank, 12 - beam.LocalToWorld(new Vec3d()).Y); away = Math.Max(away, Math.Max(mid.LocalToWorld(new Vec3d()).DistanceTo(new Vec3d(10, 11, 10)), foot.LocalToWorld(new Vec3d()).DistanceTo(new Vec3d(10, 10, 10)))); }
        Check("a heavy beam on a ledge and on two light crates", sank < .03 && away < .03, $"it sinks in by {sank:0.000}, a crate is pushed away by {away:0.000}");
        // A board of a fifth of a block below the rock of a ceiling. A crate comes up from below.
        string through = ""; bool stopped = true; foreach (double fast in new[] { 3.0, 4, 5, 6 }) { Start(); var board = HungBench.Make(7, "board", .8f, EnumBlockMaterial.Wood, false); land = HungBench.Ground(world, HungBench.Yard.Known["game:rock"], (x, y, z) => y is 9 or 15 or 16); foreach (var c in HungBench.Yard.At.Keys.Where(k => k.Item2 == 15).ToList()) HungBench.Yard.At[c] = board; crate = Put("crate", 10, 12, 10, 2, 2); double high = 0; for (int k = 0; k < 80; k++) { crate.LinearVelocity.Y = Math.Max(crate.LinearVelocity.Y, k < 60 ? fast + Air.Gravity * Dt : -9); Run(Dt); high = Math.Max(high, crate.LocalToWorld(new Vec3d(0, 1, 0)).Y); } stopped &= high < 15.9; through += FormattableString.Invariant($"{(through == "" ? "" : ", ")}{high - 15.8:0.00} at {fast:0}"); } Check("a thin board under a ceiling stops what comes up", stopped, $"it goes in by {through} blocks a second");
        Wheels(Check);
        // A joint to somebody who is not there.
        Start(); var lone = new SideRegistry(EnumAppSide.Server); var alone = Put("crate", 10, 10, 10); lone.Joints.TryAdd(new JointSpec { Type = JointType.RevoluteHinge, BodyAId = alone.Id, BodyBId = Guid.NewGuid(), LocalAnchorA = new Vec3d(.5, .5, .5), LocalAnchorB = new Vec3d(), Stiffness = 1 }, id => all.Find(b => b.Id == id), out _, out _); var stood = alone.Position.Clone(); Run(1, lone); Check("a joint to a body that is not there holds on to nothing", alone.Position.DistanceTo(stood) < .1, $"moved by {alone.Position.DistanceTo(stood):0.0} blocks");

        // A hull that is joined to four wheels, which stand on the ground.
        Start(); var reg = new SideRegistry(EnumAppSide.Server); var hull = Put("hull", 10, 11.5, 10, 5, 5); var wheels = new[] { (0, 0), (4, 0), (0, 4), (4, 4) }.Select(w => Put("wheel", 10 + w.Item1, 10, 10 + w.Item2)).ToArray(); string why = null;
        foreach (var w in wheels) if (!reg.Joints.TryAdd(new JointSpec { Type = JointType.WeldDock, BodyAId = w.Id, BodyBId = hull.Id, LocalAnchorA = new Vec3d(.5, 1.5, .5), LocalAnchorB = hull.WorldToLocal(w.LocalToWorld(new Vec3d(.5, 1.5, .5))), LocalAxisA = new Vec3d(1, 0, 0), LocalAxisB = new Vec3d(1, 0, 0), Stiffness = 1 }, id => all.Find(b => b.Id == id), out _, out string no)) why = no;
Run(4, reg); double sum = wheels.Sum(Ground) + Ground(hull), whole = hull.Mass + 160; Check("of a hull that is joined to four wheel bodies nothing gets lost", why == null && Math.Abs(sum - whole) < .03 * whole, $"{string.Join(", ", wheels.Select(w => FormattableString.Invariant($"{Ground(w):0}")))} kg and the hull itself {Ground(hull):0}, together {sum:0}, should be {whole:0} {why}");
        Start(); reg = new SideRegistry(EnumAppSide.Server); hull = Put("hull", 10, 10.8, 10, 5, 5); foreach (var (x, z) in new[] { (.5, .5), (4.5, .5), (.5, 4.5), (4.5, 4.5) }) reg.Joints.TryAdd(new JointSpec { Type = JointType.WheelSuspension, BodyAId = hull.Id, LocalAnchorA = new Vec3d(x, .2, z), RestLength = 1.2, Stiffness = .85, Damping = .25 }, id => all.Find(b => b.Id == id), out _, out why);
        riders[hull] = 80; Run(5, reg); Check("a hull on four sprung wheels, with somebody aboard", Math.Abs(Ground(hull) - hull.Mass - 80) < .03 * hull.Mass, $"{Ground(hull):0} kg, should be {hull.Mass + 80:0}");

        Start(); for (int k = 0; k < 400; k++) { Put("sled", 2 + k % 7 * 4, 10, 2 + k / 7 % 7 * 4, 3, 3); } var one = all[0]; one.Footing.OnLand(1); one.Footing.Step(Dt); var clock = Stopwatch.StartNew(); double said = 0; for (int k = 0; k < 2000; k++) said += Ground(one); double asked = clock.Elapsed.TotalMicroseconds / 2000; clock.Restart(); for (int k = 0; k < 100000; k++) { one.Footing.OnLand(1); one.Footing.Step(Dt); } double step = clock.Elapsed.TotalMicroseconds / 100000;
        Check("it costs next to nothing", asked < 50 && step < .5, $"{asked:0.0} us for one question among 400 bodies, {1000 * step:0} ns a step for each body that is awake"); Console.WriteLine(bad == 0 ? "STACK_BENCH ALL PASS" : $"STACK_BENCH {bad} FAILED"); return bad;
    }
}
