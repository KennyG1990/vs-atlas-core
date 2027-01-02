// Water in a hull and loads that change aboard: they have to be set going too (no game required): run with -- load
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

static class LoadBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
    // By name, so that this also compiles without it and fails.
    static readonly MethodInfo carry = typeof(ISubGridBody).GetMethod("Carry");
    static bool Carry(SubGridBody b, int x, int y, int z, double kg) => carry != null && (bool)carry.Invoke(b, new object[] { x, y, z, kg });

    static readonly System.Func<ISubGridBody, int, int, int, double, bool> quick = carry?.CreateDelegate<System.Func<ISubGridBody, int, int, int, double, bool>>();
    static bool Quick(ISubGridBody b, int x, int y, int z, double kg) => quick(b, x, y, z, kg);

    static IWorldAccessor World()
    {
        HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>();
        HungBench.Make(2, "planks", 0, EnumBlockMaterial.Wood, false); HungBench.Make(4, "stone", 0, EnumBlockMaterial.Stone, false); var cloth = HungBench.Make(5, "cloth", 0, EnumBlockMaterial.Cloth, false); cloth.Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasCloth\":true,\"atlasMass\":2}"));
        return DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
    }
    /// <summary>An open hull, five wide, three high and nine long, room for 42 cubic metres. With a balloon above it if wanted.</summary>
    static SubGridBody Hull(IWorldAccessor world, bool balloon = false)
    {
        var all = new List<(int, int, int, string, byte[])>(); for (int x = 0; x < 5; x++) for (int y = 0; y < 3; y++) for (int z = 0; z < 9; z++) if (y == 0 || x is 0 or 4 || z is 0 or 8) all.Add((x, y, z, x == 4 && y == 0 ? "game:stone" : "game:planks", null));
        if (balloon) for (int x = -1; x < 6; x++) for (int y = 6; y < 13; y++) for (int z = 0; z < 9; z++) if (x is -1 or 5 || y is 6 or 12 || z is 0 or 8) all.Add((x, y, z, "game:cloth", null));
        var b = new SubGridBody(Guid.NewGuid(), "hull", new Vec3d(), world); b.SetBlocks(all); _ = b.Map; b.SetPose(new Vec3d(100, 60, 100), new AtlasQuatD(.1, .2, .05, 1)); b.TakeAir(); return b;
    }

    /// <summary>Everything aboard, block by block, as it was always reckoned: weight, middle of what moves, and how hard it is to turn.</summary>
    static (double Kg, double Moves, Vec3d At, double[] I) Sum(SubGridBody b, params (double Kg, double X, double Y, double Z, bool Weighs, double Own)[] more)
    {
        var all = b.LiveCells().Select(c => (Kg: c.CellMassKg, X: c.X + .5, Y: c.Y + .5, Z: c.Z + .5, Weighs: true, Own: 1 / 6.0)).Concat(more).ToList(); double kg = all.Where(a => a.Weighs).Sum(a => a.Kg), along = 0, sx = all.Sum(a => a.Kg * a.X), sy = all.Sum(a => a.Kg * a.Y), sz = all.Sum(a => a.Kg * a.Z);
        foreach (var g in b.Map.Bags) { double m = g.Volume * Air.Along; along += m; sx += m * g.LocalCentre.X; sy += m * g.LocalCentre.Y; sz += m * g.LocalCentre.Z; }
        along += all.Where(a => !a.Weighs).Sum(a => a.Kg); double whole = kg + along; var c = new Vec3d(sx / whole, sy / whole, sz / whole); var I = new double[3];
        void Add(double m, double x, double y, double z, double own) { double dx = x - c.X, dy = y - c.Y, dz = z - c.Z; I[0] += m * (dy * dy + dz * dz + own); I[1] += m * (dx * dx + dz * dz + own); I[2] += m * (dx * dx + dy * dy + own); }
        foreach (var a in all) Add(a.Kg, a.X, a.Y, a.Z, a.Own); foreach (var g in b.Map.Bags) { Add(g.Volume * Air.Along, g.LocalCentre.X, g.LocalCentre.Y, g.LocalCentre.Z, 0); for (int k = 0; k < 3; k++) I[k] += Air.Along * g.Spread[k]; }
        return (kg, whole, c, I);
    }
    static double Off(SubGridBody b, (double Kg, double Moves, Vec3d At, double[] I) s) => new[] { b.Mass / s.Kg - 1, b.Moves / s.Moves - 1, b.LocalCenterOfMass.DistanceTo(s.At), b.Inertia.X / s.I[0] - 1, b.Inertia.Y / s.I[1] - 1, b.Inertia.Z / s.I[2] - 1 }.Max(Math.Abs);
    static double Pushed(SubGridBody b) { b.LinearVelocity = new Vec3d(); b.AngularVelocity = new Vec3d(); for (int k = 0; k < 40; k++) b.KickAt(b.Position, new Vec3d(5000 * .025, 0, 0)); return b.LinearVelocity.X; }
    static readonly (int X, int Z)[] tanks = { (1, 1), (2, 1), (3, 1), (1, 7), (2, 7), (3, 7), (2, 3), (2, 5) };

    /// <summary>What stands in a hold lies in the dry: it weighs and lifts nothing. And a hold that is closed under water has the water in it that stood there.</summary>
    static void Holds(IWorldAccessor world)
    {
        HungBench.Make(6, "cask", 0, EnumBlockMaterial.Wood, false).CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .5f, 1) };
        double Pushes(SubGridBody b) => b.Map.Wets.Sum(w => w.Fill); double Holds(SubGridBody b) => b.Map.Basins.Sum(c => c.Volume);
        SubGridBody Made(bool deck, bool bare = false, params (int X, int Y, int Z)[] casks)
        {
            var all = new List<(int, int, int, string, byte[])>(); for (int x = 0; x < 5; x++) for (int y = 0; y < (deck ? 4 : 3); y++) for (int z = 0; z < 9; z++) if ((y is 0 or 3 || x is 0 or 4 || z is 0 or 8) && !(bare && x == 2 && y == 0 && z is 4 or 5)) all.Add((x, y, z, "game:planks", null)); foreach (var c in casks) all.Add((c.X, c.Y, c.Z, "game:cask", null));
            var b = new SubGridBody(Guid.NewGuid(), "hull", new Vec3d(), world); b.SetBlocks(all); _ = b.Map; b.SetPose(new Vec3d(100, 60, 100), new AtlasQuatD(0, 0, 0, 1)); b.TakeAir(); return b;
        }
        foreach (bool deck in new[] { true, false })
        {
            var empty = Made(deck); var laden = Made(deck, false, (1, 1, 1), (2, 1, 4), (3, 2, 6), (2, 1, 5)); double more = Pushes(laden) - Pushes(empty), room = Holds(empty) - Holds(laden);
            Check($"casks in {(deck ? "a decked hull" : "an open boat")} lift nothing", empty.Map.Basins.Count == 1 && laden.Map.Basins.Count == 1 && Math.Abs(more) < 1e-9, $"four of them push {more:0.00} cubic metres more water aside");
            Check("and flooded they lift what they are large, no more and no less", Math.Abs(room - 2) < 1e-9 && Math.Abs(Pushes(laden) - Holds(laden) - (Pushes(empty) - Holds(empty)) - 2) < 1e-9, $"room for {room:0.00} cubic metres less water");
            var basin = laden.Map.Basins[0]; basin.Water = Holds(laden) * .999; double top = basin.Level; basin.Water = 5; double low = basin.Level; basin.Water = 0; Check("the water stands as high as it should between them", Math.Abs(top - 3) < .01 && Math.Abs(low - (1 + 5 / (21 - 1.5))) < 1e-6, $"full {top:0.00}, five cubic metres {low:0.000}");
        }
        var bare = Made(true); var above = Made(true, false, (2, 4, 4)); Check("on deck a cask counts for itself", Math.Abs(Pushes(above) - Pushes(bare) - .5) < 1e-9, $"{Pushes(above) - Pushes(bare):0.00}");
        // The last hole. How high the water stands is told by the step on the server, here by hand.
        void Sea(SubGridBody b, double y, double dock = -1e9) { typeof(SubGridBody).GetProperty("WaterSurfaceY").SetValue(b, y); HungBench.Yard.Wet = (wx, wy, wz) => wy < y && wx > dock; } double Floor(SubGridBody b) => b.LocalToWorld(new Vec3d(2.5, 1, 4.5)).Y;
        SubGridBody Holed(double surface) { var b = Made(true, bare: true); if (surface > -99) Sea(b, Floor(b) + surface); return b; }
        double Closed(SubGridBody b) { foreach (var h in new[] { (2, 0, 4), (2, 0, 5) }) b.SetBlock(h.Item1, h.Item2, h.Item3, "game:planks"); return b.Map.Basins.Sum(c => c.Water); }
        var sunk = Holed(20); int open = sunk.Map.Basins.Count; double all0 = Closed(sunk), full = Holds(sunk), dock = Closed(Holed(-100)), high = Closed(Holed(-2)); var mid = Holed(.75); double was0 = Floor(mid), half = Closed(mid);
        Check("a hold that is closed under water is full", open == 0 && full > 41 && Math.Abs(all0 - full) < .01, $"{open} rooms while it was open, then {all0:0.0} of {full:0} cubic metres"); Check("in a dry dock it is dry, and half out of the water filled as high as the water stands", dock == 0 && high == 0 && Math.Abs(half - (.75 + was0 - Floor(mid)) * 21) < .01, $"dock {dock:0.0}, above the water {high:0.0}, three quarters of a block deep {half:0.0}");
        // One plank changed at sea: what was dry before takes in what runs through the hole in that time, and not the whole sea at once.
        var ship = Made(true); Sea(ship, Floor(ship) + 1.5); double was = ship.Map.Basins[0].Water; ship.SetBlock(2, 0, 4, (string)null); _ = ship.Map; ship.SetBlock(2, 0, 4, "game:planks"); double quick = ship.Map.Basins.Sum(c => c.Water); ship.SetBlock(2, 3, 4, (string)null); _ = ship.Map; ship.SetBlock(2, 3, 4, "game:planks"); double after = ship.Map.Basins.Sum(c => c.Water);
        var slow = Made(true); Sea(slow, Floor(slow) + 1.5); _ = slow.Map; slow.SetBlock(2, 0, 4, (string)null); void Later(SubGridBody of, int ms) { of.Floods(ms / 1000.0); } Later(slow, 2000); slow.SetBlock(1, 3, 1, (string)null); _ = slow.Map; slow.SetBlock(1, 3, 1, "game:planks"); Later(slow, 1000); slow.SetBlock(2, 0, 4, "game:planks"); double some = slow.Map.Basins.Sum(c => c.Water), want = 3 * .6 * Math.Sqrt(2 * Air.Gravity * 1.5);
        Check("the longer it is open, the more comes in, and other work aboard changes nothing", Math.Abs(some - want) < .3 && slow.Map.Open == null, $"{some:0.0} cubic metres after three seconds, should be {want:0.0}");
        slow.SetBlock(1, 1, 1, "game:planks"); double before = slow.Map.Basins.Sum(c => c.Water); slow.SetBlock(1, 1, 1, (string)null); Check("a block put into the hold and taken out again brings no water", Math.Abs(slow.Map.Basins.Sum(c => c.Water) - before) < 1e-9, $"{slow.Map.Basins.Sum(c => c.Water) - before:0.00}");
        // The same below a cargo: what stands in the hold does not call in the sea.
        var cargo = Made(true, false, Enumerable.Range(0, 14).Select(i => (1 + i % 2 * 2, 1, 1 + i / 2)).ToArray()); Sea(cargo, Floor(cargo) + 1.5); _ = cargo.Map; cargo.SetBlock(2, 0, 4, (string)null); _ = cargo.Map; cargo.SetBlock(2, 0, 4, "game:planks"); double below = cargo.Map.Basins.Sum(c => c.Water);
        Check("nor does it below fourteen casks", below < 1, $"{below:0.00} cubic metres"); cargo.SetBlock(1, 1, 1, (string)null); cargo.SetBlock(1, 1, 1, "game:planks"); _ = cargo.Map; cargo.SetBlock(1, 1, 1, "game:cask"); Check("a cask in the place of a wall brings none along", Math.Abs(cargo.Map.Basins.Sum(c => c.Water) - below) < .01, $"{cargo.Map.Basins.Sum(c => c.Water) - below:0.00}");
        // A dock that is pumped dry, right beside the sea.
        var docked = Made(true); Sea(docked, Floor(docked) + 1.5, 1e6); _ = docked.Map; docked.SetBlock(2, 0, 4, (string)null); Later(docked, 60000); docked.SetBlock(2, 0, 4, "game:planks"); var built = Made(true, bare: true); Sea(built, Floor(built) + 20, 1e6); double inDock = docked.Map.Basins.Sum(c => c.Water), fresh = Closed(built);
        Check("in a dock that is pumped dry nothing comes in, however high the sea stands behind its wall", inDock == 0 && fresh == 0, $"a plank changed {inDock:0.0}, a hull closed {fresh:0.0} cubic metres");
        // A hull whose bottom is half slabs, one of them changed at sea; and a plank changed into a slab and back.
        HungBench.Make(7, "slab", 0, EnumBlockMaterial.Wood, false).CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, .5f, 1) }; HungBench.Yard.Known["game:slab"].Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasHull\":true}"));
        var low0 = Made(true); for (int x = 1; x < 4; x++) for (int z = 1; z < 8; z++) low0.SetBlock(x, 0, z, "game:slab"); Sea(low0, Floor(low0) + 1.5); double rooms0 = Holds(low0); low0.SetBlock(2, 0, 4, (string)null); int during = low0.Map.Basins.Count; low0.SetBlock(2, 0, 4, "game:slab"); double through = low0.Map.Basins.Sum(c => c.Water);
        Check("nor does a hull with a bottom of slabs take in the sea when one is changed", rooms0 > 51 && during == 0 && through < 1, $"{through:0.00} of {rooms0:0.0} cubic metres"); low0.SetBlock(0, 1, 4, "game:slab"); _ = low0.Map; low0.SetBlock(0, 1, 4, "game:planks"); _ = low0.Map; low0.SetBlock(1, 1, 1, "game:slab"); _ = low0.Map; low0.SetBlock(1, 1, 1, (string)null); double again = low0.Map.Basins.Sum(c => c.Water); Check("nor when a plank becomes a slab for a moment, or a slab is laid in the hold", Math.Abs(again - through) < 1, $"{again - through:0.00}");
        // Boats of worked boards, a sixteenth thick and two, afloat. What their blocks look like is known only a moment after they are there, and somebody works on them at sea.
        HungBench.Make(13, "worked", 0, EnumBlockMaterial.Wood, false).EntityClass = "Chisel"; HungBench.Yard.Known["game:worked"].Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse("{\"atlasCarved\":true}")); var whole = new[] { new Cuboidf(0, 0, 0, 1, 1, 1) };
        SubGridBody Skiff(double deep) { var all = new List<(int, int, int, string, byte[])>(); for (int x = 0; x < 7; x++) for (int y = 0; y < 2; y++) for (int z = 0; z < 3; z++) if (y == 0 || x is 0 or 6 || z is 0 or 2) all.Add((x, y, z, "game:worked", null)); var b = new SubGridBody(Guid.NewGuid(), "skiff", new Vec3d(), world); b.SetBlocks(all); b.SetPose(new Vec3d(100, 60, 100), new AtlasQuatD(0, 0, 0, 1)); Sea(b, b.LocalToWorld(new Vec3d()).Y + deep); return b; }
        Cuboidf[] Boards(int x, int y, int z, int thick) { float t = thick / 16f; var l = new List<Cuboidf>(); if (y == 0) l.Add(new(0, 0, 0, 1, t, 1)); float from = y == 0 ? t : 0; if (x == 0) l.Add(new(0, from, 0, t, 1, 1)); if (x == 6) l.Add(new(1 - t, from, 0, 1, 1, 1)); float a = x == 0 ? t : 0, e = x == 6 ? 1 - t : 1; if (z == 0) l.Add(new(a, from, 0, e, 1, t)); if (z == 2) l.Add(new(a, from, 1 - t, e, 1, 1)); return l.ToArray(); }
        foreach (int thick in new[] { 1, 2 }) foreach (var (how, looks) in new (string, Cuboidf[][])[] { ("whole blocks at first", new[] { whole }), ("no shape at all at first", new[] { Array.Empty<Cuboidf>() }), ("whole, then no shape", new[] { whole, Array.Empty<Cuboidf>() }), ("known, then lost for a moment", new[] { null, Array.Empty<Cuboidf>() }) })
        {
            var b = Skiff(1.2); foreach (var s in looks) { b.Reshape((x, y, z) => s ?? Boards(x, y, z, thick)); _ = b.Map; } b.Reshape((x, y, z) => Boards(x, y, z, thick)); double got = b.Map.Basins.Sum(c => c.Water), dry = Holds(b), should = (7 - thick / 8.0) * (3 - thick / 8.0) * (2 - thick / 16.0);
            Check($"a boat of boards {thick * 6} cm thick stays dry when it is shaped afloat: {how}", got == 0 && Math.Abs(dry - should) < .01, $"{got:0.00} of {dry:0.00} cubic metres, {should:0.00} by hand");
        }
        foreach (bool lost in new[] { false, true }) { var b = Skiff(1.2); b.Reshape((x, y, z) => Boards(x, y, z, 2)); foreach (var c in b.Map.Basins) c.Water = 3; if (lost) { b.Reshape((x, y, z) => Array.Empty<Cuboidf>()); _ = b.Map; } b.Reshape((x, y, z) => Boards(x, y, z, 1)); double kept = b.Map.Basins.Sum(c => c.Water); Check("planed thinner afloat it takes in no sea" + (lost ? ", nor when its shape is lost in between" : " and keeps its bilge water"), kept < 3.01 && (lost || kept > 2.9), $"3.00 before, {kept:0.00} cubic metres after"); }
        // A flooded hold opened at the side, above its floor, deep down.
        var boat = Made(true); Sea(boat, Floor(boat) + 20); foreach (var c in boat.Map.Basins) c.Water = c.Volume; double all = boat.Map.Basins.Sum(c => c.Water); boat.SetBlock(0, 2, 4, (string)null); int left = boat.Map.Basins.Count; boat.SetBlock(0, 2, 4, "game:planks"); Check("a flooded hold opened above its floor and shut again is still flooded", all > 41 && Math.Abs(boat.Map.Basins.Sum(c => c.Water) - all) < .5, $"{boat.Map.Basins.Sum(c => c.Water):0.0} of {all:0.0} cubic metres, {left} room while it was open");
        // Two rooms of a flooded hull, opened together and shut one after the other: together they hold what they held.
        var twin = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) twin.SetBlock(x, y, 4, "game:planks"); Sea(twin, Floor(twin) + 1.5); foreach (var c in twin.Map.Basins) c.Water = 2; int rooms = twin.Map.Basins.Count; twin.SetBlock(2, 0, 2, (string)null); twin.SetBlock(2, 0, 6, (string)null); int none = twin.Map.Basins.Count; twin.SetBlock(2, 0, 2, "game:planks"); _ = twin.Map; twin.SetBlock(2, 0, 6, "game:planks"); double both = twin.Map.Basins.Sum(c => c.Water);
        Check("two rooms opened together and shut one after the other hold what they held", rooms == 2 && none == 0 && Math.Abs(both - 4) < .6, $"{both:0.0} of 4 cubic metres");
        // One room is holed and full, and in the dry one beside it a plank is changed: what stands in the first stays there.
        var next = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) next.SetBlock(x, y, 4, "game:planks"); Sea(next, Floor(next) + 1.9); foreach (var c in next.Map.Basins) if (c.Centre.Z < 4) c.Water = c.Volume; double fore = next.Map.Basins.Sum(c => c.Water); next.SetBlock(2, 0, 2, (string)null); _ = next.Map; next.SetBlock(2, 0, 6, (string)null); _ = next.Map; next.SetBlock(2, 0, 6, "game:planks"); double aft = next.Map.Basins.Sum(c => c.Water); next.SetBlock(2, 0, 2, "game:planks"); double back = next.Map.Basins.Where(c => c.Centre.Z < 4).Sum(c => c.Water);
        Check("water in one open room does not go over into another", fore > 17 && aft < 1 && Math.Abs(back - fore) < 1.2, $"the dry one took in {aft:0.0}, the full one has {back:0.0} of {fore:0.0} cubic metres");
        // Two rooms with a pane between them that stands in the middle of its cell, so both reach into it.
        HungBench.Make(8, "pane", 0, EnumBlockMaterial.Glass, false).CollisionBoxes = new[] { new Cuboidf(0, 0, .4f, 1, 1, .6f) }; HungBench.Make(11, "slab2", 0, EnumBlockMaterial.Glass, false).CollisionBoxes = new[] { new Cuboidf(0, 0, .3f, 1, 1, .7f) }; SubGridBody Paned(int most) { var b = Made(true); for (int x = 1; x < most; x++) for (int y = 1; y < 3; y++) b.SetBlock(x, y, 4, "game:pane"); return b; }
        var glazed = Paned(4); Sea(glazed, Floor(glazed) + 1.9); int panes = glazed.Map.Basins.Count; Basin Side(SubGridBody b, bool front) => b.Map.Basins.Find(c => c.Centre.Z < 4.5 == front); Side(glazed, true).Water = 12; for (int k = 0; k < 6; k++) { glazed.SetBlock(2, 4, 4, "game:planks"); _ = glazed.Map; glazed.SetBlock(2, 4, 4, (string)null); _ = glazed.Map; } double kept0 = Side(glazed, true).Water, seeps = Side(glazed, false).Water; glazed.SetBlock(2, 0, 2, (string)null); double drains = glazed.Map.Basins.Sum(c => c.Water);
        Check("water does not go through a pane between two rooms when something is built aboard", panes == 2 && Math.Abs(kept0 - 12) < 1e-6 && seeps < 1e-6 && drains < 1e-6, $"{kept0:0.0} of 12 cubic metres are left, {seeps:0.0} went over, {drains:0.0} when the full room was holed");
        // The wall between two rooms is taken out while one of them is holed.
        var gutted = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) gutted.SetBlock(x, y, 4, "game:planks"); Sea(gutted, Floor(gutted) + 1.9); _ = gutted.Map; gutted.SetBlock(2, 0, 2, (string)null); _ = gutted.Map; for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) { gutted.SetBlock(x, y, 4, (string)null); _ = gutted.Map; } gutted.SetBlock(2, 0, 2, "game:planks"); double wall = gutted.Map.Basins.Sum(c => c.Water); Check("a wall taken out of a holed hull brings no water of its own", wall < 1.5, $"{wall:0.0} cubic metres");
        // Panes that stand within one room: each cell of them has a dry part on both sides.
        var halls = Paned(3); Sea(halls, Floor(halls) + 1.9); int one0 = halls.Map.Basins.Count; halls.Map.Basins[0].Water = 20; halls.SetBlock(2, 0, 2, (string)null); _ = halls.Map; halls.SetBlock(2, 0, 2, "game:planks"); double same = halls.Map.Basins.Sum(c => c.Water); Check("nor do panes within one room", one0 == 1 && Math.Abs(same - 20) < .5, $"{same:0.0} of 20 cubic metres");
        // A hull that was never dry, with a small dry box in it that is broken open: closed, all of it is full.
        var boxed = Made(true, bare: true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) for (int z = 1; z < 4; z++) if ((x, y, z) != (2, 1, 2)) boxed.SetBlock(x, y, z, "game:planks"); Sea(boxed, Floor(boxed) + 20); int dryBox = boxed.Map.Basins.Count; boxed.SetBlock(2, 1, 3, (string)null); _ = boxed.Map; double soaked = Closed(boxed), roomy = Holds(boxed);
        Check("a flooded hull with a dry box in it that was broken open is full when it is closed", dryBox == 1 && roomy > 25 && roomy - soaked < 2.1, $"{soaked:0.0} of {roomy:0.0} cubic metres");
        // The wall between a holed room and a dry one is taken out, and the hole stays open for ten minutes.
        var long0 = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) long0.SetBlock(x, y, 4, "game:planks"); Sea(long0, Floor(long0) + 20); _ = long0.Map; long0.SetBlock(2, 0, 2, (string)null); _ = long0.Map; for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) { long0.SetBlock(x, y, 4, (string)null); _ = long0.Map; } Later(long0, 600000); long0.SetBlock(2, 0, 2, "game:planks"); double filled = long0.Map.Basins.Sum(c => c.Water); Check("a holed hull whose inner wall was taken out fills up all the same", filled > 41.9, $"{filled:0.0} of 42 cubic metres");
        // Three rooms one behind the other with panes between them. The middle one has nothing but the cells of the panes.
        var narrow = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) { narrow.SetBlock(x, y, 4, "game:pane"); narrow.SetBlock(x, y, 5, "game:pane"); } Sea(narrow, Floor(narrow) + 1.9); int three = narrow.Map.Basins.Count; Basin Mid() => narrow.Map.Basins.Find(c => Math.Abs(c.Centre.Z - 5) < .2); Mid().Water = 3; Mid().IsTank = true; Mid().Air = .5; narrow.SetBlock(2, 4, 4, "game:planks"); _ = narrow.Map; var slit = Mid(); double others = narrow.Map.Basins.Sum(c => c.Water) - slit.Water;
        Check("a room between two panes keeps its water, its air and what it is for", three == 3 && Math.Abs(slit.Water - 3) < 1e-9 && others < 1e-9 && slit.IsTank && slit.Air == .5, $"{slit.Water:0.0} of 3 cubic metres, {others:0.0} elsewhere, {(slit.IsTank ? "a tank" : "no tank any more")}");
        // Both rooms beside a pane are holed, the dry one first, and the dry one is closed at once.
        var pair = Paned(4); Sea(pair, Floor(pair) + 1.9); Side(pair, false).Water = 12; pair.SetBlock(2, 0, 2, (string)null); _ = pair.Map; pair.SetBlock(2, 0, 6, (string)null); _ = pair.Map; pair.SetBlock(2, 0, 2, "game:planks"); double stolen = pair.Map.Basins.Sum(c => c.Water); pair.SetBlock(2, 0, 6, "game:planks"); double rest = Side(pair, false).Water; Check("nor does it go through one when both rooms are holed", stolen < .3 && Math.Abs(rest - 12) < .3, $"the dry one has {stolen:0.0}, the other {rest:0.0} of 12 cubic metres");
        // A holed hull is closed in two parts: together they have what came in.
        void Bulkhead(SubGridBody b, int z, int but = -1) { int k = 0; for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) if (k++ != but) b.SetBlock(x, y, z, "game:planks"); }
        var parted = Made(true); Bulkhead(parted, 4, 5); Sea(parted, Floor(parted) + 2); _ = parted.Map; parted.SetBlock(2, 0, 2, (string)null); Later(parted, 4000); double came = 4 * .6 * Math.Sqrt(2 * Air.Gravity * 2); parted.SetBlock(3, 2, 4, "game:planks"); double behind = parted.Map.Basins.Sum(c => c.Water); parted.SetBlock(2, 0, 2, "game:planks"); double shared = parted.Map.Basins.Sum(c => c.Water); Check("a holed hull that is closed in two parts has what came in, and no more", Math.Abs(shared - came) < 1 && behind > 3 && behind < 10, $"{shared:0.0} cubic metres, {came:0.0} came in, {behind:0.0} of them behind the wall");
        // Fourteen casks are taken out while the hull stands open.
        var cleared = Made(true, false, Enumerable.Range(0, 14).Select(i => (1 + i % 2 * 2, 1, 1 + i / 2)).ToArray()); Sea(cleared, Floor(cleared) + 20); _ = cleared.Map; cleared.SetBlock(2, 0, 4, (string)null); _ = cleared.Map; for (int i = 0; i < 14; i++) cleared.SetBlock(1 + i % 2 * 2, 1, 1 + i / 2, (string)null); Later(cleared, 3600000); cleared.SetBlock(2, 0, 4, "game:planks"); double brim = cleared.Map.Basins.Sum(c => c.Water); Check("where cargo was taken out of a holed hull there is water in the end", brim > 41.9, $"{brim:0.0} of 42 cubic metres");
        // A boat without a deck, afloat: one block of her side is a slab for a while.
        double Swapped(bool first) { var b = Made(false); if (first) { b.SetBlock(0, 2, 4, "game:slab"); b.Map.Open = null; } Sea(b, Floor(b) + 1.4); _ = b.Map; if (!first) { b.SetBlock(0, 2, 4, "game:slab"); Later(b, 3000); } b.SetBlock(0, 2, 4, "game:planks"); return b.Map.Basins.Sum(c => c.Water); } double higher = Swapped(true), again0 = Swapped(false); Check("a boat takes in nothing while her side stays above the water", higher < 1e-9 && again0 < 1e-9, $"side raised by half a block {higher:0.0}, lowered and raised {again0:0.0} cubic metres");
        // A plank of a ballast tank is changed.
        var ballast = Made(true); Bulkhead(ballast, 4); Sea(ballast, Floor(ballast) + 1.9); Side(ballast, true).IsTank = true; ballast.SetBlock(2, 0, 2, (string)null); _ = ballast.Map; ballast.SetBlock(2, 0, 2, "game:planks"); Check("a tank whose plank was changed is a tank still, and the hold beside it is none", Side(ballast, true).IsTank && !Side(ballast, false).IsTank, $"{(Side(ballast, true).IsTank ? "a tank" : "NO tank")}, beside it {(Side(ballast, false).IsTank ? "A TANK" : "a hold")}");
        // A small tank in the hold is torn down while a hole is in the hull, and later that is closed: the whole hold is no tank.
        var torn = Made(true); for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) for (int z = 1; z < 4; z++) if ((x, y, z) != (2, 1, 2)) torn.SetBlock(x, y, z, "game:planks"); Sea(torn, Floor(torn) + 1.9); torn.Map.Basins.Find(c => c.Volume < 2).IsTank = true; torn.SetBlock(2, 0, 6, (string)null); _ = torn.Map; torn.SetBlock(2, 1, 3, (string)null); _ = torn.Map; for (int x = 1; x < 4; x++) for (int y = 1; y < 3; y++) for (int z = 1; z < 4; z++) { torn.SetBlock(x, y, z, (string)null); _ = torn.Map; } torn.Map.Open.RemoveAll(o => !o.IsTank); torn.SetBlock(2, 0, 6, "game:planks"); Check("a hold with a torn down tank in it is no tank", torn.Map.Basins.Count == 1 && !torn.Map.Basins[0].IsTank, $"{torn.Map.Basins.Count} rooms, {(torn.Map.Basins.Exists(c => c.IsTank) ? "A TANK" : "no tank")}");
        // Two blocks changed before the ship is looked at again: a plank of the full room, and a pane between it and the dry one.
        var both0 = Paned(4); Sea(both0, Floor(both0) + 1.9); Side(both0, true).Water = 12; both0.SetBlock(2, 0, 2, (string)null); both0.SetBlock(2, 1, 4, "game:slab2"); double wrong = both0.Map.Basins.Sum(c => c.Water); Check("nor when a hole is made and the pane is worked on at once", both0.Map.Basins.Count == 1 && wrong < 1e-9, $"{wrong:0.0} cubic metres in the dry room");
        // An hour in a dry dock with a plank out, then she is launched and closed after a second.
        var launched = Made(true); Sea(launched, Floor(launched) + 1.5, 1e6); _ = launched.Map; launched.SetBlock(2, 0, 4, (string)null); Later(launched, 3600000); Sea(launched, Floor(launched) + 1.5); Later(launched, 1000); launched.SetBlock(2, 0, 4, "game:planks"); double splash = launched.Map.Basins.Sum(c => c.Water); Check("only the time in the water counts", Math.Abs(splash - want / 3) < .3, $"{splash:0.0} cubic metres after a second, should be {want / 3:0.0}");
        Check("a plank changed at sea lets in little", was == 0 && quick < 3 && Math.Abs(after - quick) < 3, $"{quick:0.00} cubic metres, and after a hatch was changed as well {after:0.00}");
    }

    /// <summary>A hull that is built on at random, thousands of times: walls, panes, slabs, casks and holes. Water never appears from nowhere, never goes through a wall, and a room at which nobody worked keeps to the litre what it had.</summary>
    static void Rebuilt(IWorldAccessor world)
    {
        const int lx = 7, ly = 6, lz = 11; string[] inner = { null, null, "game:planks", "game:planks", "game:pane", "game:pane2", "game:slab", "game:lid", "game:cask" };
        HungBench.Make(9, "pane2", 0, EnumBlockMaterial.Glass, false).CollisionBoxes = new[] { new Cuboidf(.4f, 0, 0, .6f, 1, 1) }; HungBench.Make(10, "lid", 0, EnumBlockMaterial.Glass, false).CollisionBoxes = new[] { new Cuboidf(0, .4f, 0, 1, .6f, 1) };
        foreach (int mode in new[] { 0, 1, 2, 3 })
        {
            // 0: in the air. 1: deep down, holes only in one place of the shell and closed with planks. 2: deep down, and every wall of the shell may be changed. 3: a boat without a deck, afloat, whose sides are worked on above the water.
            double worstMade = 1e-6, worstLost = 1e-6, worstRoom = 1e-6; string where = ""; int steps = 0, holes = 0, divided = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var rnd = new Random(seed * 3 + mode); var all = new List<(int, int, int, string, byte[])>(); bool Shell(int x, int y, int z) => x is 0 or lx - 1 || y is 0 or ly - 1 || z is 0 or lz - 1;
                for (int x = 0; x < lx; x++) for (int y = 0; y < ly; y++) for (int z = 0; z < lz; z++) if (!(mode == 3 && y == ly - 1) && (Shell(x, y, z) || z == 5 || y == 3 && z < 5)) all.Add((x, y, z, z == 5 && !Shell(x, y, z) ? "game:pane" : "game:planks", null));
                var b = new SubGridBody(Guid.NewGuid(), "hull", new Vec3d(), world); b.SetBlocks(all); _ = b.Map; b.SetPose(new Vec3d(100, 60, 100), new AtlasQuatD(0, 0, 0, 1)); b.TakeAir();
                double y0 = b.LocalToWorld(new Vec3d(0, 0, 0)).Y + (mode == 0 ? -500 : mode == 3 ? 3.4 : 40); typeof(SubGridBody).GetProperty("WaterSurfaceY").SetValue(b, y0); HungBench.Yard.Wet = (_, wy, _) => wy < y0; System.Func<(int, int, int), double> deep = mode == 0 ? null : mode == 3 ? b.Deep : _ => 30;
                foreach (var c in b.Map.Basins) c.Water = c.Volume * rnd.NextDouble();
                double All() => b.Map.Basins.Sum(c => c.Water) + (b.Map.Open?.Sum(o => mode == 3 ? o.Water : b.Map.Inside(o, deep)) ?? 0); string Sign(Basin c) => string.Join(";", c.Spots().Select(s => s.At + s.Room.ToString("0.000")).OrderBy(s => s, StringComparer.Ordinal));
                for (int k = 0; k < 250; k++)
                {
                    (int x, int y, int z) = (rnd.Next(lx), rnd.Next(ly), rnd.Next(lz)); string code = inner[rnd.Next(inner.Length)];
                    if (mode == 3 && rnd.Next(4) == 0) { y = ly - 2; if (rnd.Next(2) == 0) x = rnd.Next(2) * (lx - 1); else z = rnd.Next(2) * (lz - 1); }
                    else if (mode == 3) { if (Shell(x, y, z)) continue; }
                    else if (rnd.Next(4) == 0) { (x, y, z) = (3, 0, rnd.Next(2) == 0 ? 2 : 8); code = b.Map.Open == null || rnd.Next(3) == 0 ? null : "game:planks"; }
                    else if (Shell(x, y, z)) { int edges = (x is 0 or lx - 1 ? 1 : 0) + (y is 0 or ly - 1 ? 1 : 0) + (z is 0 or lz - 1 ? 1 : 0); if (mode != 2 || edges > 1) continue; }
                    if (rnd.Next(3) == 0) foreach (var o in b.Map.Open ?? new()) o.Runs(mode == 0 ? double.NaN : mode == 3 ? b.Deep(o.Low) + .5 : 3, .5);          // time goes by
                    double before = All(); var rooms = b.Map.Basins.Select(c => (Sign(c), c.Water, c.Air)).ToList(); var open0 = b.Map.Open; b.SetBlock(x, y, z, code); double made = All() - before; steps++; if (open0 == null && b.Map.Open != null) holes++; divided = Math.Max(divided, b.Map.Basins.Count); bool shell = Shell(x, y, z);
                    // A place of the shell that stood open was the sea, as long as no holed room lies behind it. In the air a room that is holed runs out.
                    double most = mode == 2 ? 1 : 0, least = mode == 3 || mode == 0 && b.Map.Open != null ? 1e9 : 2; if (made - most > worstMade) { worstMade = made - most; where = $"seed {seed} step {k}: {code ?? "nothing"} at {x} {y} {z}"; } if (-made - least > worstLost) { worstLost = -made - least; where = $"seed {seed} step {k}: {code ?? "nothing"} at {x} {y} {z}"; }
                    foreach (var c in b.Map.Basins) { string s = Sign(c); foreach (var (sign, water, air) in rooms) if (sign == s && Math.Abs(c.Water - water) > worstRoom) { worstRoom = Math.Abs(c.Water - water); where = $"seed {seed} step {k}: {code ?? "nothing"} at {x} {y} {z}"; } }
                    if (rnd.Next(20) == 0) foreach (var c in b.Map.Basins) c.Water = c.Volume * rnd.NextDouble();
                }
            }
            Check($"built on at random {(mode == 0 ? "in the air" : mode == 1 ? "deep down" : mode == 2 ? "deep down, the shell as well" : "in a boat without a deck")}, water stays where it is", steps > 1500 && holes > (mode == 3 ? 5 : 20) && divided > 3 && where == "", $"{steps} changes, {holes} times holed, up to {divided} rooms; at worst {worstMade:0.00} cubic metres too many, {worstLost:0.00} too few, {worstRoom:0.00} gone from a room at which nobody worked {where}");
        }
    }

    public static int All()
    {
        bad = 0; var world = World(); SubGridBody dry = Hull(world), wet = Hull(world), full = Hull(world), up = Hull(world, true); double kg = dry.Mass;
        Check("the hull holds water and the balloon air", dry.Map.Basins.Count == 1 && dry.Map.Basins[0].Volume >= 21 && up.Map.Bags.Count == 1 && up.Along > 50, $"{dry.Map.Basins.Count} hull of {dry.Map.Basins.FirstOrDefault()?.Volume:0} cubic metres, {kg:0} kg, {up.Map.Bags.Count} balloon with {up.Along:0} kg of air");
        Check("a hull without water weighs and turns as before", Off(dry, Sum(dry)) < 1e-9, $"off by {Off(dry, Sum(dry)):0.0e0}"); Check("and so does one under a balloon", Off(up, Sum(up)) < 1e-9, $"off by {Off(up, Sum(up)):0.0e0}");
        double exactReach = up.LiveCells().Max(c => new Vec3d(c.X + .5, c.Y + .5, c.Z + .5).DistanceTo(up.LocalCenterOfMass)) + .9;
        Check("a balloon keeps a tight bounding radius around its shifted middle", Math.Abs(up.BoundingRadius - exactReach) < .05, $"reaches {up.BoundingRadius:0.00}, exact {exactReach:0.00}");

        // The same push on an empty hull, on one with eight tonnes of water in it, and on one with eight tonnes in tanks.
        ((IHullCavity)wet.Map.Basins[0]).Water = 8; foreach (var (x, z) in tanks) Carry(full, x, 0, z, 1000); wet.TakeAir(); full.TakeAir(); double a = Pushed(dry), b = Pushed(wet), c = Pushed(full), want = kg / (kg + 8000);
        Check("water in the hull has to be set going too", Math.Abs(b / a - want) < .001, $"{b / a:0.000} of the speed of an empty one, should be {want:0.000}"); Check("and so has water in tanks", Math.Abs(c / a - want) < .001, $"{c / a:0.000} of the speed");
        double high = 1 + 8 / 21.0 / 2; Check("the water sits where it is", Off(wet, Sum(wet, (8000, 2.5, high, 4.5, false, 0))) < 1e-6, $"middle at {wet.LocalCenterOfMass.X:0.000} {wet.LocalCenterOfMass.Y:0.000} {wet.LocalCenterOfMass.Z:0.000}, off by {Off(wet, Sum(wet, (8000, 2.5, high, 4.5, false, 0))):0.0e0}");
        var load = tanks.Select(t => (1000.0, t.X + .5, .5, t.Z + .5, true, 1 / 6.0)).ToArray(); Check("the tanks sit where they are", Off(full, Sum(full, load)) < 1e-9, $"off by {Off(full, Sum(full, load)):0.0e0}");
        Check("what blocks weigh is told without the water in the hull, as before", Math.Abs(wet.Mass - kg) < 1e-6 && Math.Abs(full.Mass - kg - 8000) < 1e-6, $"{wet.Mass:0} and {full.Mass:0} kg");

        // The weight pulls once, and in the middle of what moves: it turns nothing.
        foreach (var (s, name, of) in new[] { (dry, "an empty hull", kg), (wet, "water in the hull", kg + 8000), (full, "water in tanks", kg + 8000) })
        {
            s.AccumulatedForce.Set(0, 0, 0); s.AccumulatedTorque.Set(0, 0, 0); s.LinearVelocity = new Vec3d(); s.AngularVelocity = new Vec3d(); Forces.Apply(s, world, new Land(world), Array.Empty<IBuoyancyField>(), default, .025); var f = s.AccumulatedForce; var t = s.AccumulatedTorque;
            Check($"{name} pulls down once and turns nothing", Math.Abs(-f.Y / of / Air.Gravity - 1) < 1e-3 && t.Length() < 1e-3 * of * Air.Gravity, $"{-f.Y / Air.Gravity:0} kg, should be {of:0}, turned by {t.Length():0.0} Nm");
        }

        // The hull stays where it is and moves as it did when water comes and goes.
        foreach (var (s, name) in new[] { (wet, "in the hull"), (full, "in tanks") })
        {
            s.LinearVelocity = new Vec3d(2, .5, 1); s.AngularVelocity = new Vec3d(.2, .5, -.1); var corner = new Vec3d(0, 0, 9); var at = s.LocalToWorld(corner); var speed = s.VelocityAt(at); var mid = s.LocalCenterOfMass.Clone(); s.IsSleeping = true;
            if (s == wet) { s.Map.Basins[0].Water = 1; s.Wake(); } else Carry(s, 1, 0, 1, 0); bool woke = !s.IsSleeping; long told = s.MassVersion; s.TakeAir(); woke &= told == s.MassVersion; double moved = s.LocalToWorld(corner).DistanceTo(at), faster = s.VelocityAt(at).DistanceTo(speed), middle = s.LocalCenterOfMass.DistanceTo(mid);
            Check($"when the water {name} changes, the hull stays and moves on as it did", moved < 1e-9 && faster < 1e-9 && middle > .01 && woke, $"moved {moved:0.0e0}, speed off by {faster:0.0e0}, its middle went {middle:0.000}, {(woke ? "awake" : "ASLEEP")}");
        }

        // What a tank bears goes with the tank.
        full = Hull(world); bool none = Carry(full, 2, 1, 4, 500), nan = Carry(full, 1, 0, 1, double.NaN), less = Carry(full, 1, 0, 1, -5); full.TakeAir(); Check("nothing can lie where there is no block, and no nonsense either", carry != null && !none && !nan && !less && Math.Abs(full.Mass - kg) < 1e-6, $"{none} {nan} {less}, {full.Mass:0} kg");
        Carry(full, 1, 0, 1, 700); Carry(full, 2, 0, 1, 300); full.TakeAir(); double with = full.Mass; full.SetBlock(4, 2, 4, null); full.TakeAir(); double after = full.Mass; full.SetBlock(4, 2, 4, "game:planks"); full.SetBlock(1, 0, 1, null); full.TakeAir(); double lost = full.Mass; double tank = full.LiveCells().First(q => (q.X, q.Y, q.Z) == (2, 0, 1)).CellMassKg;
        Check("it stays when other blocks go, and goes with its own", Math.Abs(with - kg - 1000) < 1e-6 && Math.Abs(after - with + tank) < 1e-6 && Math.Abs(lost - (kg - tank + 300)) < 1e-6, $"{with - kg:0} kg on board, {after - kg + tank:0} with a plank less, {lost - kg + tank:0} with the tank gone");
        full.SetBlock(1, 0, 1, "game:planks"); Carry(full, 2, 0, 1, 0); full.TakeAir(); Check("all gone, it is as before", Off(full, Sum(full)) < 1e-9 && full.BoundingRadius - dry.BoundingRadius is > -1e-9 and < .1, $"off by {Off(full, Sum(full)):0.0e0}, reaches {full.BoundingRadius:0.000}, before {dry.BoundingRadius:0.000}");

        Holds(world); Rebuilt(world); HungBench.Yard.Wet = null;
        // Nothing for a body where nothing changes, next to nothing where a pump runs.
        var big = new List<(int, int, int, string, byte[])>(); for (int x = 0; x < 21; x++) for (int y = 0; y < 8; y++) for (int z = 0; z < 61; z++) if (y == 0 || x is 0 or 20 || z is 0 or 60 || y < 7 && (x % 5 == 0 || z % 10 == 0)) big.Add((x, y, z, "game:planks", null));
        var ship = new SubGridBody(Guid.NewGuid(), "big", new Vec3d(), world); ship.SetBlocks(big); _ = ship.Map; ship.TakeAir(); double Took(Action<int> what, int often) { for (int k = 0; k < often; k++) what(k); var w = Stopwatch.StartNew(); for (int k = 0; k < often; k++) what(k); return w.Elapsed.TotalMicroseconds / often; }
        double still = Took(_ => ship.TakeAir(), 20000), pumps = carry == null ? 0 : Took(k => { for (int i = 1; i < 11; i++) Quick(ship, i, 0, i, 500 + k % 100); ship.TakeAir(); }, 2000), floods = Took(k => { ship.Map.Basins[0].Water = 5 + k % 100 * .01; ship.TakeAir(); }, 2000), blockwise = Took(_ => ship.SetBlock(3, 0, 3, "game:planks"), 30);
        Check("nothing to pay when nothing changes, and little when it does", still < 1 && pumps < 30 && floods < 60, $"{big.Count} blocks, {ship.Map.Basins.Count} rooms: {still:0.00} us a step at rest, {pumps:0.0} with ten pumps, {floods:0.0} with water coming in; asking every block takes {blockwise:0}");
        Console.WriteLine(bad == 0 ? "LOAD_BENCH ALL PASS" : $"LOAD_BENCH {bad} FAILED"); return bad;
    }
}
