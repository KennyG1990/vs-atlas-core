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
    static IWorldAccessor world; static Land land; static readonly List<SubGridBody> all = new(); static readonly Dictionary<SubGridBody, double> riders = new(), pulls = new();
    static double Aboard(SubGridBody b) => riders.GetValueOrDefault(b); static double Ground(SubGridBody b) => Footing.OnGround(b, all, Aboard);

    static void Start()
    {
        all.Clear(); riders.Clear(); pulls.Clear(); HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
        void Weighs(string code, int id, double kg) => HungBench.Make(id, code, 0, EnumBlockMaterial.Wood, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(FormattableString.Invariant($"{{\"atlasMass\":{kg}}}"))); Weighs("sled", 2, 200 / 9.0); Weighs("stone", 3, 2600); Weighs("crate", 4, 300); Weighs("hull", 5, 60); Weighs("wheel", 6, 40);
        land = HungBench.Ground(world, HungBench.Make(1, "rock", 0, EnumBlockMaterial.Stone, false), (_, y, _) => y == 9);
    }
    static SubGridBody Put(string code, double x, double y, double z, int wide = 1, int deep = 1)
    {
        var b = new SubGridBody(Guid.NewGuid(), code, new Vec3d(), world); for (int i = 0; i < wide; i++) for (int k = 0; k < deep; k++) b.SetBlock(i, 0, k, "game:" + code); _ = b.Map; b.TakeAir(); b.SetPose(b.Position + (new Vec3d(x, y, z) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); all.Add(b); return b;
    }
    /// <summary>The same order as on the server: weight, contacts, a step on, and what it has pressed with.</summary>
    static void Run(double seconds, SideRegistry joined = null)
    {
        for (int k = 0; k < seconds / Dt; k++)
        {
            joined?.Joints.SolveStep(Dt, world, id => all.Find(b => b.Id == id), all, new HashSet<Guid>());
            foreach (var b in all)
            {
                if (b.IsSleeping || b.IsAnchored) continue; b.LinearVelocity = b.LinearVelocity + b.AccumulatedForce * (Dt / b.Moves); b.AngularVelocity = b.AngularVelocity + b.Spin(b.AccumulatedTorque) * Dt; b.AccumulatedForce.Set(0, 0, 0); b.AccumulatedTorque.Set(0, 0, 0);
                b.LinearVelocity.Y += (pulls.GetValueOrDefault(b) - (b.Mass + Aboard(b)) * Air.Gravity) * Dt / b.Moves; var near = all.Where(o => o != b).ToList();
                if (joined == null) b.Grounded = GroundContacts.Solve(b, world, land, near, Dt); else b.TakePressed(); var (from, turned) = (b.Position.Clone(), b.RotationQuat); HungBench.Move(b, Dt); if (joined == null) BodyContacts.Resolve(b, from, turned, world, land, near); if (joined != null) AtlasCore.AtlasPhysicsModSystem.ApplyBodyTerrainFloor(b, world, joined, out _); b.Footing.Step(Dt);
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
