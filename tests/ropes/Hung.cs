// What hangs at the side of a body, on land (no game required): run with -- hung
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

static class HungBench
{
    static int bad;
    static void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }

    /// <summary>A world of a few blocks that answers which one is where.</summary>
    public class Yard : DispatchProxy
    {
        public static readonly Dictionary<string, Block> Known = new(); public static readonly Dictionary<(int, int, int), Block> At = new(); public static readonly Block None = new() { BlockId = 0, Code = new AssetLocation("game:air"), CollisionBoxes = null }; public static IBlockAccessor Blocks;
        /// <summary>Where there is water. Nowhere, if nothing is told.</summary>
        public static System.Func<int, int, int, bool> Wet; static readonly Block sea = new() { BlockId = 99, Code = new AssetLocation("game:water-still-7"), BlockMaterial = EnumBlockMaterial.Water, MatterState = EnumMatterState.Liquid, LiquidCode = "water", LiquidLevel = 7 };
        public static long Clock;
        static object Walk(BlockPos from, BlockPos to, Action<Block, int, int, int> each) { for (int x = from.X; x <= to.X; x++) for (int y = from.Y; y <= to.Y; y++) for (int z = from.Z; z <= to.Z; z++) each(At.GetValueOrDefault((x, y, z), None), x, y, z); return null; }
        protected override object Invoke(MethodInfo asked, object[] with) => asked.Name switch
        {
            "get_BlockAccessor" => Blocks, "get_Api" => HandsBench.Any.Of(typeof(ICoreAPI)), "GetWindSpeedAt" => new Vec3d(), "GetChunkAtBlockPos" => HandsBench.Any.Of(typeof(IWorldChunk)), "get_MapSizeY" => 256, "get_Side" => EnumAppSide.Server, "get_Blocks" => Known.Values.ToList(),
            "GetBlockRaw" => None, "get_ElapsedMilliseconds" => Clock, "WalkBlocks" => Walk((BlockPos)with[0], (BlockPos)with[1], (Action<Block, int, int, int>)with[2]), "GetMostSolidBlock" when with[0] is BlockPos s => At.GetValueOrDefault((s.X, s.Y, s.Z), None), "GetMostSolidBlock" => At.GetValueOrDefault(((int)with[0], (int)with[1], (int)with[2]), None),
            "GetBlock" when with.Length > 1 && with[1] is BlockLayersAccess.Fluid => with[0] is BlockPos w && Wet?.Invoke(w.X, w.Y, w.Z) == true ? sea : None,
            "GetBlock" => with[0] switch { AssetLocation code => Known.GetValueOrDefault(code.ToString(), None), int id => Known.Values.FirstOrDefault(b => b.BlockId == id) ?? None, BlockPos p => At.GetValueOrDefault((p.X, p.Y, p.Z), None), _ => None },
            _ => asked.ReturnType.IsValueType && asked.ReturnType != typeof(void) ? Activator.CreateInstance(asked.ReturnType) : null
        };
    }
    internal static Block Make(int id, string code, float from, EnumBlockMaterial of, bool hangs) => Yard.Known["game:" + code] = new Block
    {
        BlockId = id, Code = new AssetLocation("game", code), CollisionBoxes = new[] { new Cuboidf(0, from, 0, 1, 1, 1) }, BlockMaterial = of, Attributes = new JsonObject(Newtonsoft.Json.Linq.JObject.Parse(hangs ? "{\"atlasHangs\":true}" : "{}"))
    };

    /// <summary>The land as it is once a chunk has been read: 32 blocks each way.</summary>
    internal static Land Ground(IWorldAccessor world, Block rock, System.Func<int, int, int, bool> solid)
    {
        const BindingFlags inside = BindingFlags.NonPublic | BindingFlags.Instance; var land = new Land(world); var part = typeof(Land).GetNestedType("Section", BindingFlags.NonPublic); var section = Activator.CreateInstance(part); var bits = new ulong[512]; var parts = new ulong[8];
        for (int x = 0; x < 32; x++) for (int y = 0; y < 32; y++) for (int z = 0; z < 32; z++) if (solid(x, y, z)) { Yard.At[(x, y, z)] = rock; int k = y << 10 | z << 5 | x, q = (y >> 2) << 6 | (z >> 2) << 3 | x >> 2; bits[k >> 6] |= 1ul << (k & 63); parts[q >> 6] |= 1ul << (q & 63); }
        part.GetField("Solid").SetValue(section, bits); part.GetField("SolidParts").SetValue(section, parts); part.GetField("Checked").SetValue(section, 0L); ((IDictionary)typeof(Land).GetField("sections", inside).GetValue(land)).Add((0, 0, 0), section); return land;
    }
    /// <summary>Water in that land up to a height, everywhere where there is no block.</summary>
    internal static void Fill(Land land, int high)
    {
        const BindingFlags inside = BindingFlags.NonPublic | BindingFlags.Instance; var section = ((IDictionary)typeof(Land).GetField("sections", inside).GetValue(land))[(0, 0, 0)]; var bits = new ulong[512]; var parts = new ulong[8]; Yard.Wet = (_, y, _) => y < high;
        for (int k = 0; k < high << 10; k++) { bits[k >> 6] |= 1ul << (k & 63); int q = (k >> 12) << 6 | (k >> 7 & 7) << 3 | (k & 31) >> 2; parts[q >> 6] |= 1ul << (q & 63); }
        section.GetType().GetField("Wet").SetValue(section, bits); section.GetType().GetField("WetParts").SetValue(section, parts);
    }
    /// <summary>One step on, with the speed that the contacts have left it.</summary>
    internal static void Move(SubGridBody b, double dt)
    {
        var v = b.LinearVelocity.Clone(); var w = b.AngularVelocity.Clone(); var q = b.RotationQuat; double h = dt / 2;
        double qx = q.X + h * (w.X * q.W + w.Y * q.Z - w.Z * q.Y), qy = q.Y + h * (w.Y * q.W + w.Z * q.X - w.X * q.Z), qz = q.Z + h * (w.Z * q.W + w.X * q.Y - w.Y * q.X), qw = q.W - h * (w.X * q.X + w.Y * q.Y + w.Z * q.Z), one = 1 / Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
        b.SetPose(b.Position.AddCopy(v.X * dt, v.Y * dt, v.Z * dt), new AtlasQuatD(qx * one, qy * one, qz * one, qw * one)); (b.LinearVelocity, b.AngularVelocity) = (v, w);
    }

    /// <summary>Three planks wide and three long, with something at one side or at both that fills its place from <paramref name="low"/> up. Pulled along x or let fall, for four seconds.</summary>
    static (double Lifted, double Ends, double Ran, string Struck) Run(float low, System.Func<int, int, int, bool> solid, double x0 = 0, double above = 0, bool both = false, bool pulled = false, double along = 0)
    {
        Yard.Known.Clear(); Yard.At.Clear(); Yard.Blocks = DispatchProxy.Create<IBlockAccessor, Yard>(); var world = DispatchProxy.Create<IWorldAccessor, Yard>();
        var rock = Make(1, "rock", 0, EnumBlockMaterial.Stone, false); Make(2, "planks", 0, EnumBlockMaterial.Wood, false); Make(3, "bag", low, EnumBlockMaterial.Wood, true);
        var land = Ground(world, rock, solid);
        var b = new SubGridBody(Guid.NewGuid(), "hung", new Vec3d(), world); for (int i = 0; i < 3; i++) { for (int x = 0; x < 3; x++) b.SetBlock(x, 0, i, "game:planks"); b.SetBlock(3, 0, i, "game:bag"); if (both) b.SetBlock(-1, 0, i, "game:bag"); }
        _ = b.Map; b.SetPose(b.Position + (new Vec3d(8 + x0, 10.001 + above, 10) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); b.LinearVelocity = new Vec3d(pulled ? 2 : 0, 0, along); var edge = new Vec3d(4, low, 1.5); double lifted = 0, start = b.LocalToWorld(edge).X; string struck = "";
        for (int k = 0; k < 160; k++)
        {
            const double dt = .025; b.LinearVelocity.Y -= Air.Gravity * dt; if (pulled) b.LinearVelocity.X += 8 * dt; GroundContacts.Solve(b, world, land, null, dt); Move(b, dt); lifted = Math.Max(lifted, b.LocalToWorld(edge).Y - 10 - low - .001 - above);
            foreach (var t in b.PopTerrainStrikes()) if (struck == "") struck = $"{t.Cell.X} {t.Cell.Y} {t.Cell.Z}";
        }
        return (lifted, b.LocalToWorld(new Vec3d()).Y - 10, b.LocalToWorld(edge).X - start, struck);
    }

    public static int All()
    {
        bad = 0; bool Floor(int x, int y, int z) => y == 9; bool Ledge(int x, int y, int z) => y == 9 || y == 10 && x == 13; bool Rails(int x, int y, int z) => y == 10 && (x == 7 || x == 11);
        foreach (float low in new[] { .2f, .5f, .55f, .7f, .75f, .8f, .9f }) { var r = Run(low, Ledge, .5, 0, false, true); Check($"a body pulled against a ledge with what hangs in front, its lower edge {low:0.00} up", r.Lifted < .01 && Math.Abs(r.Ran - .5) < .02, $"lifted by {r.Lifted:0.000}, went {r.Ran:0.00} of .50 up to the ledge"); }
        var flat = Run(.5f, Floor, 0, 0, false, true); Check("over flat ground it runs on", flat.Lifted < .01 && flat.Ran > 20, $"{flat.Ran:0.0} blocks, lifted by {flat.Lifted:0.000}");
        // Held up by what hangs alone, and with less and less of it on the rails.
        foreach (double on in new[] { 1, .5, .2, .12 }) { var r = Run(.5f, Rails, 1 - on, .9, true); Check($"it comes down on two rails with {on:0.00} of what hangs on them", Math.Abs(r.Ends - .5) < .15, $"stands {r.Ends - .5:0.000} above"); }
        var fell = Run(.5f, Rails, 0, .9, true); Check("a hard landing names what struck", fell.Struck is "3 0 0" or "3 0 1" or "3 0 2" or "-1 0 0" or "-1 0 1" or "-1 0 2", $"struck was '{fell.Struck}'");
        var seams = Run(.5f, (x, y, z) => y == 10 && (x <= 7 || x >= 11), 0, .55, true, false, 2); Check("it slides over seams", Math.Abs(seams.Ends - .5) < .02, $"{seams.Ends - .5:0.000} above");
        // What it costs: a ship of 20 by 8 with a rail, without and with fifty lanterns, where nothing is near and right above the land.
        {
            double Costs(int lanterns, double high)
            {
                Yard.Known.Clear(); Yard.At.Clear(); Yard.Blocks = DispatchProxy.Create<IBlockAccessor, Yard>(); var world = DispatchProxy.Create<IWorldAccessor, Yard>(); var rock = Make(1, "rock", 0, EnumBlockMaterial.Stone, false); Make(2, "planks", 0, EnumBlockMaterial.Wood, false); Make(3, "bag", .4f, EnumBlockMaterial.Wood, true); var land = Ground(world, rock, Floor);
                var b = new SubGridBody(Guid.NewGuid(), "ship", new Vec3d(), world); for (int x = 0; x < 20; x++) for (int z = 0; z < 8; z++) { b.SetBlock(x, 0, z, "game:planks"); if (x is 0 or 19 || z is 0 or 7) b.SetBlock(x, 1, z, "game:planks"); }
                for (int i = 0; i < lanterns; i++) b.SetBlock(1 + i % 18, 5, 1 + i / 18 * 2, "game:bag"); _ = b.Map; b.SetPose(b.Position + (new Vec3d(6, high, 10) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); double best = 9e9;
                for (int round = 0; round < 12; round++) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); for (int k = 0; k < 400; k++) { b.LinearVelocity = new Vec3d(1, 0, 0); GroundContacts.Solve(b, world, land, null, .025); } best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds / 400); }
                return best;
            }
            double bare = Costs(0, 20), hung = Costs(50, 20), low0 = Costs(0, 10.3), low1 = Costs(50, 10.3);
            Check("fifty lanterns cost next to nothing where nothing is near them", hung - bare < Math.Max(1, bare * .1) && low1 - low0 < low0 * .1, $"{bare:0.00} without, {hung:0.00} with them, in millionths of a second a step; right above the land {low0:0.0} and {low1:0.0}");
        }
        Console.WriteLine(bad == 0 ? "HUNG_BENCH ALL PASS" : $"HUNG_BENCH {bad} FAILED"); return bad;
    }
}
