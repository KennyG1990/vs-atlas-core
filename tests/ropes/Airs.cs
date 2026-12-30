// The air of a place: density, lift, rising and sinking air (no game required): run with -- airs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Flight;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

static class AirBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    /// <summary>A world that answers only what the weather asks it: how the wind blows and how high it is.</summary>
    public class Sky : DispatchProxy
    {
        public Vec3d Wind = new(); public IBlockAccessor Blocks;
        protected override object Invoke(MethodInfo asked, object[] with) => asked.Name switch
        {
            "get_BlockAccessor" => Blocks, "GetWindSpeedAt" => Wind.Clone(), "get_MapSizeY" => 256, "get_SeaLevel" => 110, "get_Side" => EnumAppSide.Server,
            _ => asked.ReturnType.IsValueType && asked.ReturnType != typeof(void) ? Activator.CreateInstance(asked.ReturnType) : null
        };
    }
    static IWorldAccessor World(Vec3d wind)
    {
        var blocks = DispatchProxy.Create<IBlockAccessor, Sky>(); ((Sky)(object)blocks).Wind = wind; var world = DispatchProxy.Create<IWorldAccessor, Sky>(); ((Sky)(object)world).Blocks = blocks; return world;
    }

    /// <summary>The air of the place: pressure and vapour that a weather mod hands in. With nothing handed in all is as it was, to the last digit.</summary>
    static void Local()
    {
        bool same = true; int asked = 0; for (double c = -40; c <= 130; c += 3.7) for (double y = -120; y <= 260; y += 7.3) { double old = 101325.0 * Math.Exp(-y * 25.0 / 8400.0) / (287.05 * (c + 273.15)); asked++; same &= Air.Density(c, y) == old && Air.Density(c, y, default) == old; }
        AtlasAir.Local = null; same &= AtlasAir.At(null, new Vec3d()) == default; Check("without a weather mod the air is what it was", same, $"{asked} pairs of temperature and height, equal to the last digit");
        AirHere Told(double p, double e) { AtlasAir.Local = (_, _) => (p, e); var got = AtlasAir.At(null, new Vec3d()); AtlasAir.Local = null; return got; }
        foreach (var (what, c, hpa, damp, rho, lift) in new[] { ("a standard day", 15.0, 1013.25, 0.0, 1.225, .279), ("a cold high", 0, 1035, 0, 1.320, .354), ("a warm damp low", 25, 985, 30, 1.138, .229) })
        {
            var here = Told(hpa * 100, damp * 100); double d = Air.Density(c, 0, here), l = Air.LiftPerCube(100, c, 0, here); Check(what, Math.Abs(d - rho) < .001 && Math.Abs(l - lift) < .001, $"{d:0.0000} kg a cubic metre, at 100 degrees one of them lifts {l:0.0000} kg");
        }
        // Trimmed to hover, then a low moves over it, just as warm.
        var cube = new HashSet<(int, int, int)>(); for (int x = 0; x < 9; x++) for (int y = 0; y < 9; y++) for (int z = 0; z < 9; z++) if (x % 8 == 0 || y % 8 == 0 || z % 8 == 0) cube.Add((x, y, z)); cube.Remove((4, 0, 4));
        var bag = BagBench.Of(cube).Bags[0]; bag.Outside = 15; bag.Celsius = 80; double kg = bag.LiftKg, step = 0, last = kg; var low = Told(98500, 0); for (int k = 0; k < 20 / .025; k++) { bag.Here = bag.Here.Towards(low, .025); step = Math.Max(step, last - bag.LiftKg); last = bag.LiftKg; }
        double falls = kg - bag.LiftKg, hold = bag.Celsius; while (bag.LiftKg < kg && hold < 119) bag.Celsius = hold += .01;
        Check("a balloon in trim sinks when a low comes, and needs more heat to hold", falls > .02 * kg && falls < .035 * kg && step < .001 * kg && hold > 81 && hold < 84, $"{kg:0} kg of lift at 80 degrees, {falls:0.0} kg less in the low, never more than {step / kg * 100:0.000} % at once, holds at {hold:0.0} degrees");
        var wild = Told(3, 1e9); var none = Told(double.NaN, 0); AtlasAir.Local = (_, _) => throw new InvalidOperationException("no weather"); var threw = AtlasAir.At(null, new Vec3d()); AtlasAir.Local = null;
        Check("nonsense does no harm", Math.Abs(wild.Over + 16325) < 1e-6 && wild.Vapour == 6000 && none == default && threw == default, $"3 and a thousand million are taken as {wild.Over + 101325:0} and {wild.Vapour:0}, no number and an error as a standard day");
    }

    /// <summary>A body, a shot and a bag ask for the air where they are, and get all of it.</summary>
    static void Asked()
    {
        var world = World(new Vec3d(.2, 2 / Air.StiffWind, -.4)); var at = new Vec3d(5, 150, 7); Vec3d where = null; AtlasAir.Local = (_, p) => { where = p; return (98500, 3000); };
        var body = new SubGridBody(Guid.NewGuid(), "air", at, world); for (int k = 0; k < 80; k++) Forces.Weather(body, world, .025); var asked = where; var shot = Atmosphere.Sample(world, new BlockPos(5, 150, 7, 0)); AtlasAir.Local = null;
        double want = (98500 * Math.Exp(-40 * 25.0 / 8400) - .378 * 3000) / (287.05 * 288.15);
        Check("a body takes pressure, vapour and all of the wind", Math.Abs(body.AirDensity - want) < 1e-9 && Math.Abs(body.Wind.Y - 2) < 1e-9 && Math.Abs(body.Wind.X - 3) < 1e-9 && Math.Abs(body.Wind.Z + 6) < 1e-9 && asked != null && asked.SquareDistanceTo(at) < 1e-9, $"{body.AirDensity:0.00000} kg a cubic metre, by hand {want:0.00000}, wind {body.Wind.X:0.0} {body.Wind.Y:0.0} {body.Wind.Z:0.0}");
        Check("so does a shot", Math.Abs(shot.Density(150) - want) < 1e-9 && Math.Abs(shot.Wind.Y - 2) < 1e-9, $"{shot.Density(150):0.00000} kg a cubic metre, {shot.Wind.Y:0.0} upwards");
    }

    /// <summary>A balloon that hovers in still air goes up with air that rises, and down with air that sinks, close to as fast as the air itself.</summary>
    static void Rising()
    {
        var cube = new HashSet<(int, int, int)>(); for (int x = 0; x < 9; x++) for (int y = 0; y < 9; y++) for (int z = 0; z < 9; z++) if (x % 8 == 0 || y % 8 == 0 || z % 8 == 0) cube.Add((x, y, z)); cube.Remove((4, 0, 4));
        var map = BagBench.Of(cube); double moves = map.Bags[0].LiftKg + 164 + map.Bags[0].Volume * Air.Along;
        foreach (double up in new[] { 0.0, 2, -3 })
        {
            double v = 0, most = 0; for (int k = 0; k < 120 / .025; k++) { V3 f = default, t = default; Forces.Airflow(map, new V3(0, v - up, 0), default, new V3(4.5, 4.5, 4.5), 1.225, ref f, ref t); v += f.Y / moves * .025; most = Math.Max(most, Math.Abs(v)); }
            Check($"a balloon in air that goes up at {up:0} m/s", up == 0 ? v == 0 : v / up > .85 && most <= Math.Abs(up), $"{v:0.00} m/s after two minutes");
        }
    }

    /// <summary>A real body: rising air pushes it as much as falling through still air does.</summary>
    static void Pushed()
    {
        HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); var world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>(); HungBench.Make(2, "planks", 0, EnumBlockMaterial.Wood, false); var drag = typeof(Forces).GetMethod("Drag", BindingFlags.NonPublic | BindingFlags.Static);
        double Push(double rises, double goes)
        {
            var b = new SubGridBody(Guid.NewGuid(), "raft", new Vec3d(), world); for (int x = 0; x < 5; x++) for (int z = 0; z < 5; z++) b.SetBlock(x, 0, z, "game:planks"); _ = b.Map; b.AirDensity = 1.225; b.Wind = new Vec3d(0, rises, 0); b.LinearVelocity = new Vec3d(0, goes, 0);
            drag.Invoke(null, new object[] { b, null, .025 }); return b.AccumulatedForce.Y + (b.LinearVelocity.Y - goes) * b.Moves / .025;
        }
        double still = Push(0, 0), up = Push(6, 0), falls = Push(0, -6), along = Push(6, 6); Check("air that rises pushes a raft up like a fall does", up > 100 && Math.Abs(up - falls) < .01 * falls && Math.Abs(still) < 1 && Math.Abs(along) < 1, $"{up:0} N in air that rises with 6 m/s, {falls:0} N falling with 6 m/s, {along:0} N going up with it");
    }

    /// <summary>The game as a mod sees it: its world and the drawer where mods leave things for each other.</summary>
    public class Core : DispatchProxy
    {
        public IWorldAccessor Of; public Dictionary<string, object> Drawer = new();
        protected override object Invoke(MethodInfo asked, object[] with) => asked.Name switch { "get_World" => Of, "get_ObjectCache" => Drawer, _ => asked.ReturnType.IsValueType && asked.ReturnType != typeof(void) ? Activator.CreateInstance(asked.ReturnType) : null };
    }

    /// <summary>What makes the waves: the wind over open water if a mod knows it, else the wind of the game.</summary>
    static void Sea()
    {
        var api = DispatchProxy.Create<ICoreAPI, Core>(); var core = (Core)(object)api; core.Of = World(new Vec3d(.8, 0, -.2)); var got = new double[2]; var at = new Vec3d(100, 111, 200);
        string Blows() { got[0] = got[1] = 77; AtlasAir.SeaWind(api, at, got); return FormattableString.Invariant($"{got[0]:0.0} {got[1]:0.0}"); }
        string game = Blows(); core.Drawer["weatherwerks.openwind"] = (System.Func<double, double, double[], bool>)((x, z, into) => { into[0] = x / 10; into[1] = z / -10; return true; }); string open = Blows();
        core.Drawer["weatherwerks.openwind"] = "something else"; string other = Blows(); core.Drawer["weatherwerks.openwind"] = (System.Func<double, double, double[], bool>)((_, _, _) => throw new Exception("broken")); string broken = Blows();
        core.Drawer["weatherwerks.openwind"] = (System.Func<double, double, double[], bool>)((_, _, into) => { into[0] = double.NaN; return true; }); string none = Blows();
        Check("the waves follow the wind over open water, and the wind of the game when nobody knows that", game == "12.0 -3.0" && open == "10.0 -20.0" && other == game && broken == game && none == game, $"of the game {game}, over open water {open}, something else there {other}, broken {broken}, no number {none}");
    }

    public static int All()
    {
        bad = 0; Local(); Asked(); Rising(); Pushed(); Sea(); Console.WriteLine(bad == 0 ? "AIR_BENCH ALL PASS" : $"AIR_BENCH {bad} FAILED"); return bad;
    }
}
