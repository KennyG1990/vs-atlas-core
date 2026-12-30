// Sleds and other bodies on the deck of a bridge (no game required): run with -- deck
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

static class DeckBench
{
    static int bad; const double Dt = .025;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    /// <summary>A ravine of 16 blocks between two banks, a bridge over it, and a sled four long and two wide.</summary>
    internal sealed class Scene
    {
        public readonly SubGridBody Sled; public readonly Span Bridge; readonly IWorldAccessor world; readonly Land land; readonly List<Span> decks; public double Work, Aboard; public int Steps;
        public Scene(double kg, double breaks, double stretch, double x, double y, double wide = 2.4, bool runners = false, double slack = 1.02, double behind = .2, bool rails = false)
        {
            HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
            var rock = HungBench.Make(1, "rock", 0, EnumBlockMaterial.Stone, false); var wood = HungBench.Make(2, "planks", 0, EnumBlockMaterial.Wood, false); wood.Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(FormattableString.Invariant($"{{\"atlasMass\":{kg / 8}}}")));
            land = HungBench.Ground(world, rock, (px, py, pz) => py == 9 && (px < 8 || px >= 24)); double l = 10 - wide / 2, r = 10 + wide / 2;
            var ends = new[] { new Vec3d(8 - behind, 10, l), new Vec3d(8 - behind, 10, r), new Vec3d(24 + behind, 10, l), new Vec3d(24 + behind, 10, r) }.Select(v => RopeEnd.ToWorld(v, v.AsBlockPos)).ToArray();
            Bridge = new Span(new SpanSpec { HasHandrails = rails, Width = wide, SlatKgPerBlock = 18, Cable = new RopeSpec { KgPerBlock = 2.4, Breaks = breaks, Stretch = stretch } }, ends[0], ends[1], ends[2], ends[3], (16 + 2 * behind) * slack, null, null);
            Bridge.Sim.Lay(new V3(8 - behind, 10, l), new V3(8 - behind, 10, r), new V3(24 + behind, 10, l), new V3(24 + behind, 10, r)); for (int i = 0; i < 400; i++) Bridge.Sim.Step(Dt, default); decks = new() { Bridge };
            Sled = new SubGridBody(Guid.NewGuid(), "sled", new Vec3d(), world); for (int i = 0; i < 4; i++) for (int z = 0; z < 2; z++) Sled.SetBlock(i, 0, z, "game:planks"); _ = Sled.Map; Sled.SetPose(Sled.Position + (new Vec3d(x, y, 9) - Sled.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1));
        }
        public SubGridBody Cargo;
        /// <summary>A stone two blocks long and two wide on top of it.</summary>
        public Scene With(double kg)
        {
            HungBench.Make(3, "stone", 0, EnumBlockMaterial.Stone, false).Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(FormattableString.Invariant($"{{\"atlasMass\":{kg / 4}}}"))); Cargo = new SubGridBody(Guid.NewGuid(), "stone", new Vec3d(), world);
            for (int i = 0; i < 2; i++) for (int z = 0; z < 2; z++) Cargo.SetBlock(i, 0, z, "game:stone"); _ = Cargo.Map; Cargo.SetPose(Cargo.Position + (Sled.LocalToWorld(new Vec3d(1, 1.001, 0)) - Cargo.LocalToWorld(new Vec3d())), Sled.Rotation); return this;
        }
        /// <summary>One step in the order of the server: first the bridge with what stands on it, then the body.</summary>
        public void Step(double pull)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); if (Sled.Decks is { } on) foreach (var l in on) for (int k = 0; k < 4; k++) if (l.Kg[k] > 0) l.On.Sim.AddBodyLoad(l.U[k], l.Side[k], l.Kg[k], l.Kg[k] * l.Own); Bridge.Sim.Step(Dt, default);
            Sled.LinearVelocity.Y -= Air.Gravity * Dt * (1 + Aboard / Sled.Mass); if (pull > 0) Pull(pull); Sled.Grounded = GroundContacts.Solve(Sled, world, land, null, Dt, out _, Bridge.Sim.State < 3 ? decks : null); Work += clock.Elapsed.TotalMilliseconds; Steps++;
            var (from, was) = (Sled.Position, Sled.RotationQuat); HungBench.Move(Sled, Dt); BodyContacts.Resolve(Sled, from, was, world, land, null); Sled.Footing.Step(Dt); if (Cargo == null) return;
            var below = new List<SubGridBody> { Sled }; Cargo.LinearVelocity.Y -= Air.Gravity * Dt; Cargo.Grounded = GroundContacts.Solve(Cargo, world, land, below, Dt, out _, Bridge.Sim.State < 3 ? decks : null); (from, was) = (Cargo.Position, Cargo.RotationQuat); HungBench.Move(Cargo, Dt); BodyContacts.Resolve(Cargo, from, was, world, land, below); Cargo.Footing.Step(Dt);
        }
        /// <summary>A step with nobody near: the bridge is left as it is, the sled is not.</summary>
        public void Unseen() { Bridge.Sim.Skip(); Sled.LinearVelocity.Y -= Air.Gravity * Dt; Sled.Grounded = GroundContacts.Solve(Sled, world, land, null, Dt, out _, decks); HungBench.Move(Sled, Dt); Sled.Footing.Step(Dt); }
        /// <summary>A team five blocks ahead in the middle of the way pulls at the front of the sled, until it is fast enough. Pushed in the middle a sled turns across the bridge. The last bay before the bank is a ramp of up to 37 degrees under a heavy sled, and on dry planks that takes twice its weight.</summary>
        void Pull(double fast)
        {
            var front = Sled.LocalToWorld(new Vec3d(4, .3, 1)); var team = new Vec3d(front.X + 5, 10.3, 10); if (Bridge.Sim.QueryFoot(team.X, front.Y, team.Z, .3, out _, out _, out _, out var top, out _, out _, out _)) team.Y = top.Y + .3;
            var way = (team - front).Normalize(); double now = Sled.LinearVelocity.Dot(way); if (now >= fast) return; var jolt = way * Math.Min((fast - now) * Sled.Mass, 26 * Dt * (Sled.Mass + (Cargo?.Mass ?? 0)));
            Sled.LinearVelocity += jolt * (1 / Sled.Mass); Sled.AngularVelocity += Sled.Spin(SubGridBody.Cross(front - Sled.Position, jolt));
        }
        /// <summary>With a bag below each of its corners. They fill their place from a fifth up.</summary>
        public Scene Bagged() { HungBench.Make(4, "bag", .2f, EnumBlockMaterial.Wood, true); foreach (int i in new[] { 0, 3 }) for (int z = 0; z < 2; z++) Sled.SetBlock(i, -1, z, "game:bag"); _ = Sled.Map; return this; }
        /// <summary>Set down in the open air, a hundred blocks from the bridge.</summary>
        public void Away() { Sled.SetPose(Sled.Position.AddCopy(0, 100, 0), Sled.Rotation); GroundContacts.Solve(Sled, world, land, null, Dt, out _, null); }
        public double Kg => Sled.Decks?.Sum(l => l.Kg.Sum()) ?? 0;
        public Vec3d Low(double x) => Sled.LocalToWorld(new Vec3d(x, 0, 1));
        /// <summary>How far its underside is from the deck, in the middle and at both ends.</summary>
        public double Off() { double most = 0; foreach (double x in new[] { .1, 2, 3.9 }) { var p = Low(x); if (Bridge.Sim.QueryFoot(p.X, p.Y, p.Z, .02, out _, out _, out _, out var top, out _, out _, out _) && Math.Abs(p.Y - top.Y) > Math.Abs(most)) most = p.Y - top.Y; } return most; }
        public double Lean => Math.Asin(Math.Clamp(Sled.DirectionToWorld(new Vec3d(1, 0, 0)).Y, -1, 1)) * 180 / Math.PI;
    }

    /// <summary>Somebody walks from the ground onto a deck that begins a bit higher, and somebody comes down on it from above. The part of the game that holds feet on a bridge is asked itself, sixty times a second.</summary>
    static void Feet()
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public; var ask = typeof(CollisionPatches).GetMethod("ApplySpanCollision", all); var s = new Scene(300, 98100, .02, 2, 10.02); HungBench.Yard.At.Clear(); /* the ground is told as a height below */ var reg = new SideRegistry(EnumAppSide.Server); reg.Spans[s.Bridge.Id] = s.Bridge;
        Vintagestory.API.Common.Entities.EntityPos Pos(double x, double y) => new(x, y, 10);
        Vintagestory.API.Common.EntityAgent Who(long id) { var e = (Vintagestory.API.Common.EntityAgent)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Vintagestory.API.Common.EntityPlayer)); e.EntityId = id; e.World = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>(); return e; }
        // How high the deck is at its beginning is the height the ground lies lower.
        double Deck(double x) => s.Bridge.Sim.QueryFoot(x, 10, 10, .3, out _, out _, out _, out var top, out _, out _, out _) ? top.Y : double.NaN;
        double Moves(Vintagestory.API.Common.EntityAgent e, Vintagestory.API.Common.Entities.EntityPos at, double vx, double floor) { var to = new Vec3d(at.X + vx, Math.Max(at.Y + at.Motion.Y, floor), at.Z); var args = new object[] { reg, e, at, 1f, to, .6f, .3, .3, to.Y <= floor + 1e-9 ? to.Y : double.MinValue, 0.0, 0.0, .3, .3 }; ask.Invoke(null, args); to = (Vec3d)args[4]; double up = to.Y - at.Y; at.SetPos(to.X, to.Y, to.Z); return up; }
        string told = ""; bool ok = true; foreach (double lower in new[] { .24, .36, .6 })
        {
            double ground = Deck(8.3) - lower; var e = Who(5); e.OnGround = true; var at = Pos(7, ground); double most = 0; int k = 0; for (; k < 120 && at.X < 11; k++) most = Math.Max(most, Moves(e, at, .05, at.X < 8 ? ground : -99)); reg.SpanCarriers.TryRemove(5, out _); double off = Math.Abs(at.Y - Deck(at.X)); ok &= most < .15 && off < .02 && at.X > 10.9; told += FormattableString.Invariant($" {lower}: {most:0.00} in one go, then {off:0.00} off the deck;");
        }
        Check("whoever walks from the ground onto a bridge is lifted a little at a time", ok, $"{told}");
        { double deck = Deck(12); var e = Who(6); var at = Pos(12, deck + .5); at.Motion.Y = -.2; double low = 9; for (int k = 0; k < 20; k++) { Moves(e, at, 0, -99); low = Math.Min(low, at.Y - deck); if (e.OnGround) at.Motion.Y = 0; } Check("whoever comes down on it is held at once", e.OnGround && low > -.13 && Math.Abs(at.Y - deck) < .01, $"never deeper than {-low:0.00}, now {at.Y - deck:0.00} above it"); }
    }

    public static int All()
    {
        bad = 0;
        foreach (var (kg, breaks, stretch, what) in new[] { (300.0, 98100.0, .02, "chain"), (1200, 98100, .02, "chain"), (300, 39240, .08, "flax") })
        {
            var s = new Scene(kg, breaks, stretch, 2, 10.02); double most = 0, off = 0, deep = 0, lean = 0, strain = 0; for (int k = 0; k < 14 / Dt; k++) { s.Step(2); if (s.Low(0).X > 8.5 && s.Low(4).X < 23.5) { most = Math.Max(most, s.Kg); off = Math.Abs(s.Off()) > Math.Abs(off) ? s.Off() : off; deep = Math.Max(deep, 10 - s.Low(2).Y); lean = Math.Max(lean, Math.Abs(s.Lean)); } strain = Math.Max(strain, s.Bridge.Sim.Strain); }
            Check($"a sled of {kg:0} kg is pulled over a bridge of {what}", s.Low(0).X > 24 && Math.Abs(s.Low(2).Y - 10) < .1 && s.Bridge.Sim.State == 0 && most > kg * .8 && most < kg * 1.5 && Math.Abs(off) < .3, $"now at {s.Low(0).X:0.0}, {s.Low(2).Y - 10:0.00} above the bank, it pressed with {most:0} kg at most, went {deep:0.00} down in the middle, {off:0.00} off the deck at most, leaned by {lean:0} degrees, the bridge bore {strain * 100:0} %");
        }
        {
            foreach (var (kg, x, wide) in new[] { (300.0, 14.0, 2.4), (600, 14, 2.4), (1200, 14, 2.4), (600, 9, 3) })
            {
                var t = new Scene(kg, 98100, .02, x, 10, wide); for (int k = 0; k < 8 / Dt; k++) t.Step(0); double low = 9e9, high = -9e9, l = 9e9, r = -9e9, lean = 0; for (int k = 0; k < 60 / Dt; k++) { t.Step(0); var p = t.Low(2); (low, high, l, r) = (Math.Min(low, p.Y), Math.Max(high, p.Y), Math.Min(l, p.X), Math.Max(r, p.X)); lean = Math.Max(lean, Math.Abs(t.Lean)); }
                Check($"{kg:0} kg stand on a bridge for a minute, {x:0} blocks along", high - low < .05 && r - l < .15 && t.Kg > 0, $"up and down by {high - low:0.000}, along by {r - l:0.000}");
            }
            var full = new Scene(600, 98100, .02, 14, 10) { Aboard = 300 }; for (int k = 0; k < 15 / Dt; k++) full.Step(0); Check("whoever rides on it weighs on the bridge too", Math.Abs(full.Kg - 900) < 60, $"{full.Kg:0} kg of 900");
            var s = new Scene(600, 98100, .02, 14, 10); for (int k = 0; k < 8 / Dt; k++) s.Step(0); double lo = 9e9, hi = -9e9, a = 9e9, b = 0; for (int k = 0; k < 8 / Dt; k++) { s.Step(0); double y = s.Low(2).Y; (lo, hi) = (Math.Min(lo, y), Math.Max(hi, y)); (a, b) = (Math.Min(a, s.Kg), Math.Max(b, s.Kg)); }
            Check("a sled that stands on a bridge stands still", hi - lo < .02 && Math.Abs((a + b) / 2 - 600) < 30 && b - a < 60, $"moves by {hi - lo:0.000} in eight seconds, presses with {a:0} to {b:0} kg of 600");
            Check("and costs little", s.Work / s.Steps < .1, $"{s.Work / s.Steps * 1000:0} millionths of a second for each step, bridge and sled together");
            // What a light sled carries can be many times its own weight.
            var laden = new Scene(300, 98100, .02, 14, 10); for (int k = 0; k < 6 / Dt; k++) laden.Step(0); laden.With(2600); for (int k = 0; k < 15 / Dt; k++) laden.Step(0); double lies = Math.Abs(laden.Cargo.LocalToWorld(new Vec3d()).DistanceTo(laden.Sled.LocalToWorld(new Vec3d(1, 1, 0)))); Check("a stone of 2.6 t on a sled of 300 kg weighs on the bridge", Math.Abs(laden.Kg - 2900) < 150 && lies < .15 && laden.Bridge.Sim.State == 0, $"{laden.Kg:0} kg of 2900, the stone has moved {lies:0.00} on the sled");
            // Only on the level: where the sled tips over the edge of the bank onto a bridge that sags, a stone that is not tied down slides off.
            // Let fall from any height, not from one alone: fast enough, no corner is near the deck yet while one stands on it already.
            string thrown = ""; int fell = 0, lost = 0; double at = 0; for (double h = 12.5; h < 18; h += .1) { at = h; var drop = new Scene(300, 1e7, .02, 14, h); try { for (int k = 0; k < 2.5 / Dt; k++) drop.Step(0); if (drop.Bridge.Sim.State == 0 && drop.Low(2).Y < 6) lost++; } catch (Exception e) { fell++; thrown = e.GetType().Name; } } Check("let fall from 2.5 to 8 blocks it is caught every time", fell == 0 && lost == 0, $"{fell} of 55 falls ended in {(thrown == "" ? "no fault" : thrown)}, {lost} went through");
            var left = new Scene(300, 98100, .02, 14, 10); for (int k = 0; k < 5 / Dt; k++) left.Step(0); double had = left.Kg; left.Away(); Check("a body that is taken away leaves no weight on the bridge", had > 250 && left.Kg == 0, $"{had:0} kg before, {left.Kg:0} after");
            var slow = new Scene(300, 98100, .02, 14, 6.5); double top = 0; for (int k = 0; k < 12 / Dt; k++) { slow.Sled.LinearVelocity.Y = .3 + Air.Gravity * Dt; slow.Step(0); slow.Sled.AngularVelocity = new Vec3d(); top = Math.Max(top, slow.Sled.LinearVelocity.Y); } Check("what comes up slowly from below is not lifted onto the deck", top < .5, $"rose with up to {top:0.00} blocks a second, pushed with 0.30");
            var tide = new Scene(300, 98100, .02, 14, 8.2); double pushed = 0, came = 0; for (int k = 0; k < 40 / Dt; k++) { tide.Sled.LinearVelocity.Y = .05 + Air.Gravity * Dt; tide.Step(0); tide.Sled.AngularVelocity = new Vec3d(); pushed = Math.Max(pushed, tide.Sled.LinearVelocity.Y); came = tide.Low(2).Y; } Check("nor is what comes up as slowly as a tide", pushed < .06 && came > 10, $"rose with up to {pushed:0.00} blocks a second, pushed with 0.05, to {came:0.0}");
            var alone = new Scene(300, 98100, .02, 14, 10); for (int k = 0; k < 5 / Dt; k++) alone.Step(0); var sat = alone.Low(2); for (int i = 0; i <= alone.Bridge.Sim.N; i++) { alone.Bridge.Sim.VL[i] += new V3(0, 0, .02); alone.Bridge.Sim.VR[i] += new V3(0, 0, .02); } for (int k = 0; k < 60 / Dt; k++) alone.Unseen(); Check("on a bridge that nobody sees a sled stays where it is", alone.Low(2).DistanceTo(sat) < .02, $"moved by {alone.Low(2).DistanceTo(sat):0.00} blocks in a minute");
            var hangs = new Scene(300, 98100, .02, 14, 12).Bagged(); for (int k = 0; k < 12 / Dt; k++) hangs.Step(0); double gap = 9; foreach (double x in new[] { .5, 3.5 }) { var p = hangs.Sled.LocalToWorld(new Vec3d(x, -.8, 1)); if (hangs.Bridge.Sim.QueryFoot(p.X, p.Y, p.Z, .02, out _, out _, out _, out var deck, out _, out _, out _)) gap = Math.Min(gap, p.Y - deck.Y); else gap = -9; } Check("bags that hang below the planks stand on the deck", Math.Abs(gap) < .1 && Math.Abs(hangs.Kg - hangs.Sled.Mass) < .06 * hangs.Sled.Mass, $"they are {gap:0.00} above it, {hangs.Kg:0} of {hangs.Sled.Mass:0} kg");
            // Ten minutes with nobody near: what is asked in every step and never used must be gone when somebody comes.
            double Jerk(bool skip) { var far = new Scene(300, 98100, .02, 14, 10); for (int k = 0; k < 5 / Dt; k++) far.Step(0); double rest = far.Bridge.Sim.Strain; for (int k = 0; k < 24000; k++) { foreach (var l in far.Sled.Decks) for (int q = 0; q < 4; q++) l.On.Sim.AddBodyLoad(l.U[q], l.Side[q], l.Kg[q] * 3, l.Kg[q]); if (skip) far.Bridge.Sim.Skip(); } double worst = 0; for (int k = 0; k < 40; k++) { far.Step(0); worst = Math.Max(worst, far.Bridge.Sim.Strain); } return worst / rest; }
            double left0 = Jerk(true), piled = Jerk(false); Check("what was asked while nobody was near does not press later", left0 < 1.3 && piled > 1.4, $"the strain is {left0:0.0} times what it was, {piled:0.0} times if it is not forgotten");
            var goes = new Scene(300, 98100, .02, 1, 10.02).With(1200); double fast = 0; for (int k = 0; k < 7.5 / Dt; k++) { goes.Step(Math.Min(1.4, .4 * k * Dt)); fast = Math.Max(fast, goes.Sled.LinearVelocity.X); } double slid = goes.Cargo.LocalToWorld(new Vec3d()).DistanceTo(goes.Sled.LocalToWorld(new Vec3d(1, 1, 0))); Check("a stone of 1.2 t is drawn along on it", goes.Low(0).X > 3.5 && slid < .15 && fast is > .5 and < 1.5, $"now at {goes.Low(0).X:0.0}, {fast:0.00} blocks a second, the stone has moved {slid:0.00} on the sled");
        }
        {
            // By hand: a load P in the middle of 16.4 blocks that hang 1.8 down pulls each of the two ropes with P * 16.4 / (8 * 1.8). That is 22 kN for 2 t and 89 kN for 8 t, and flax bears 39.
            // Its last bay is a ramp of 45 degrees, so at 2 m/s it goes up with about as much. A sled that is thrown up is faster.
            var two = new Scene(2000, 39240, .08, 2, 10.02); double when = 0, bore = 0, up = 0; for (int k = 0; k < 14 / Dt; k++) { two.Step(2); bore = Math.Max(bore, two.Bridge.Sim.Strain); up = Math.Max(up, two.Sled.LinearVelocity.Y); if (when == 0 && two.Bridge.Sim.State != 0) when = two.Low(2).X; } Check("a sled of two tons gets over a bridge of flax", two.Bridge.Sim.State == 0 && two.Low(0).X > 24 && Math.Abs(two.Low(2).Y - 10) < .1 && bore < .85 && up < 3, $"now at {two.Low(0).X:0.0}, state {two.Bridge.Sim.State}, broke with the sled at {when:0.0}, bore {bore * 100:0} %, rose with {up:0.0} m/s at most");
            var s = new Scene(8000, 39240, .08, 2, 10.02); double at = 0; for (int k = 0; k < 12 / Dt; k++) { s.Step(2); if (at == 0 && s.Bridge.Sim.State != 0) at = s.Low(2).X; } Check("a sled of eight tons breaks it and falls", s.Bridge.Sim.State != 0 && s.Low(2).Y < 0, $"the bridge gave way with the sled at {at:0.0}, state {s.Bridge.Sim.State}, it bears {s.Bridge.Sim.Strain * 100:0} %, the sled at {s.Low(2).X:0.0} is {10 - s.Low(2).Y:0} blocks down, {s.Off():0.00} off the deck, presses with {s.Kg:0} of {s.Sled.Mass:0} kg");
        }
        {
            var s = new Scene(300, 98100, .02, 2, 10.02); for (int i = 0; i < s.Bridge.Sim.N; i++) if (i * s.Bridge.Sim.SegLen is > 5 and < 11) s.Bridge.Sim.Planks[i] = false; for (int k = 0; k < 12 / Dt; k++) s.Step(2); Check("through a hole longer than itself it falls", s.Low(2).Y < 5, $"{10 - s.Low(2).Y:0} blocks down");
        }
        {
            var s = new Scene(300, 98100, .02, 14, 13); double low = 99; for (int k = 0; k < 10 / Dt; k++) { s.Step(0); low = Math.Min(low, s.Low(2).Y); } Check("let fall from three blocks it is caught", Math.Abs(s.Off()) < .1 && s.Low(2).Y > 8 && s.Bridge.Sim.State == 0, $"{10 - low:0.00} down at the lowest, {10 - s.Low(2).Y:0.00} in the end, {s.Off():0.00} off the deck");
            var u = new Scene(300, 98100, .02, 14, 5); u.Sled.LinearVelocity = new Vec3d(0, 6, 0); double high = 0; bool caught = false; for (int k = 0; k < 60; k++) { u.Sled.LinearVelocity.Y = 3 + Air.Gravity * Dt; u.Step(0); high = Math.Max(high, u.Low(2).Y); caught |= u.Kg > 0; } Check("what is lifted from below does not hang on the deck", !caught && high > 9, $"went up to {high:0.0}");
        }
        Feet(); Console.WriteLine(bad == 0 ? "DECK_BENCH ALL PASS" : $"DECK_BENCH {bad} FAILED"); return bad;
    }
}
