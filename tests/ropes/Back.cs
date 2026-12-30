// Where somebody appears who left aboard a ship that is gone by now (no game required): run with -- back
using System;
using System.Collections.Generic;
using System.Reflection;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

static class BackBench
{
    /// <summary>Land with its top at 20, loaded only west of x = 32: what the game has read when it asks for the second time.</summary>
    public class Yard : DispatchProxy
    {
        internal static Block Rock, Air; internal static double Loaded = 32; static readonly IWorldChunk There = DispatchProxy.Create<IWorldChunk, Yard>();
        protected override object Invoke(MethodInfo m, object[] a)
        {
            var p = a.Length > 0 ? a[0] as BlockPos : null;
            if (m.Name == "GetChunkAtBlockPos") return p != null && p.X < Loaded ? There : null;
            if (m.Name == "GetBlock") return p != null && p.X < Loaded && p.Y < 20 && !(a.Length > 1 && a[1] is int layer && layer == BlockLayersAccess.Fluid) ? Rock : Air;
            return m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
        }
    }

    public static int All()
    {
        int bad = 0; void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
        Yard.Air = new Block { BlockId = 0, CollisionBoxes = null }; Yard.Rock = new Block { BlockId = 1, CollisionBoxes = new[] { new Cuboidf(0, 0, 0, 1, 1, 1) } }; var ba = DispatchProxy.Create<IBlockAccessor, Yard>(); var reg = new SideRegistry(EnumAppSide.Server);
        foreach (var (x, y, what) in new[] { (10.5, 20.01, "far from the border of a chunk"), (31.9, 20.01, "a tenth of a block from land that is not loaded"), (32.5, 70.0, "over land that is not loaded") })
        {
            reg.Away.Unpack(new List<AtlasAwayDto> { new() { Player = "sailor", X = x, Y = 70, Z = 7.5 } }); var at = reg.Away.Where(reg, "sailor", ba);
            Check($"without a ship, {what}, they {(y < 70 ? "stand on the ground" : "wait where they were")}", at != null && Math.Abs(at.Y - y) < .02, $"at {at?.Y:0.00}, the ground is at 20");
        }
        Console.WriteLine(bad == 0 ? "BACK_BENCH ALL PASS" : $"BACK_BENCH {bad} FAILED"); return bad;
    }
}
