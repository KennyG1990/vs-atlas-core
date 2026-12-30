// Where somebody appears who left aboard a ship that is gone by now (no game required): run with -- back
using System;
using System.Collections.Generic;
using System.Reflection;
using AtlasCore.Api;
using AtlasCore.Physics;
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

    /// <summary>Water up to 50 over rock up to 10, with ice on it or without. A body in it is of planks.</summary>
    public class Sea : DispatchProxy
    {
        internal static Block Water, Ice, Rock, Air, Plank; internal static IBlockAccessor Blocks; internal static bool Frozen; static readonly IWorldChunk There = DispatchProxy.Create<IWorldChunk, Yard>();
        protected override object Invoke(MethodInfo m, object[] a) => m.Name switch
        {
            "GetChunkAtBlockPos" => There, "get_BlockAccessor" => Blocks, "get_MapSizeY" => 256, "get_Side" => EnumAppSide.Server,
            "GetBlock" => a[0] is BlockPos p ? a.Length > 1 && a[1] is int layer && layer == BlockLayersAccess.Fluid ? p.Y < 10 ? Air : p.Y < 50 ? Water : p.Y == 50 && Frozen ? Ice : Air : p.Y < 10 ? Rock : Air : Plank,
            _ => m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null
        };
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
        // The body is under water by now, or its place is.
        var full = new[] { new Cuboidf(0, 0, 0, 1, 1, 1) }; Sea.Water = new Block { BlockId = 2, Code = new AssetLocation("game:water-still-7"), BlockMaterial = EnumBlockMaterial.Water, MatterState = EnumMatterState.Liquid, LiquidCode = "water", LiquidLevel = 7 }; Sea.Ice = new Block { BlockId = 3, Code = new AssetLocation("game:lakeice"), BlockMaterial = EnumBlockMaterial.Ice, CollisionBoxes = full };
        Sea.Rock = Yard.Rock; Sea.Air = Yard.Air; Sea.Plank = new Block { BlockId = 4, Code = new AssetLocation("game:planks-oak-ud"), BlockMaterial = EnumBlockMaterial.Wood, CollisionBoxes = full, SideSolid = new SmallBoolArray(SmallBoolArray.OnAllSides), Attributes = new JsonObject(new Newtonsoft.Json.Linq.JObject()) }; Sea.Blocks = DispatchProxy.Create<IBlockAccessor, Sea>(); var world = DispatchProxy.Create<IWorldAccessor, Sea>();
        SubGridBody Hull(double bottom, int high, Dictionary<string, string> tags = null)
        {
            reg = new SideRegistry(EnumAppSide.Server); var b = new SubGridBody(Guid.NewGuid(), "hull", new Vec3d(), world); for (int x = 0; x < 5; x++) for (int y = 0; y < high; y++) for (int z = 0; z < 5; z++) if (y == 0 || x % 4 == 0 || z % 4 == 0) b.SetBlock(x, y, z, "game:planks-oak-ud");
            if (tags != null) foreach (var t in tags) b.SetTag(t.Key, t.Value); _ = b.Map; b.SetPose(b.Position + (new Vec3d(20, bottom, 20) - b.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); reg.Bodies[b.Id] = b; return b;
        }
        var spot = new Vec3d(2.5, 1.02, 2.5); Vec3d Comes(SubGridBody b, bool wet = false, bool load = false, System.Func<Vec3d, bool> welcome = null) { reg.Away.Returns("sailor"); reg.Away.Leaves("sailor", (b.Id, spot), wet, load); return reg.Away.Where(reg, "sailor", Sea.Blocks, welcome); }
        var sunk = Hull(20, 1); var up = Comes(sunk); var rides = reg.Away.Returns("sailor"); Check("who left on a ship that has sunk since comes up to the surface and swims", up != null && up.Y is > 49 and < 50.5 && rides == null, $"at {up?.Y:0.00}, the sea is at 50, aboard {rides != null}");
        Sea.Frozen = true; up = Comes(Hull(20, 1)); Sea.Frozen = false; Check("or stands on the ice", up != null && Math.Abs(up.Y - 51) < .05, $"at {up?.Y:0.00}, the ice is at 51");
        up = Comes(Hull(20, 1), wet: true); Check("who was under water already is where they stood", up != null && Math.Abs(up.Y - 21.02) < .01, $"at {up?.Y:0.00}, the deck is at 21");
        var ship = Hull(46, 6); up = Comes(ship); rides = reg.Away.Returns("sailor"); Check("a dry hold below the waterline is no water", up != null && Math.Abs(up.Y - 47.02) < .01 && rides != null, $"at {up?.Y:0.00}, the floor of the hold is at 47, dry {ship.Map.BasinAt(2, 1, 2) != null}");
        ship = Hull(46, 6); foreach (var b in ship.Map.Basins) { b.Water = b.Cells.Count; } up = Comes(ship); var l0 = up == null ? null : ship.WorldToLocal(up); Check("a flooded one is, and they come up clear of its planks", up != null && up.Y > 49 && !ship.HasCell((int)Math.Floor(l0.X), (int)Math.Floor(l0.Y), (int)Math.Floor(l0.Z)), $"at {up?.Y:0.00}");
        ship = Hull(48.5, 1); up = Comes(ship); Check("nor is a deck that lies awash", up != null && Math.Abs(up.Y - 49.52) < .01, $"at {up?.Y:0.00}, the deck is at 49.5, the sea at 50");
        sunk = Hull(20, 1); reg.Away.Leaves("sailor", (sunk.Id, spot)); reg.Away.Ends(sunk.Id, sunk.LocalToWorld); reg.Bodies.TryRemove(sunk.Id, out _); up = reg.Away.Where(reg, "sailor", Sea.Blocks); Check("and when the wreck itself is gone", up != null && up.Y is > 49 and < 50.5, $"at {up?.Y:0.00}");
        // A load is carried off by others, also into their own house.
        var home = Hull(60, 1); bool asks = false; bool No(Vec3d at) { asks = true; return false; } var kept = Comes(home, load: true, welcome: No); bool asked = asks; asks = false; var there = Comes(home, load: true, welcome: _ => true); var deck = Comes(home, welcome: No);
        Check("who stood on a load that lies in somebody's claim now stays where they left, on a ship they come along", kept == null && asked && there != null && deck != null && !asks, $"in a claim {(kept == null ? "stays" : "comes along")}, elsewhere {(there == null ? "stays" : "comes along")}, on a ship {(deck == null ? "stays" : "comes along")}");
        var other = new SideRegistry(EnumAppSide.Server); reg.Away.Leaves("diver", (home.Id, spot), true, true); other.Away.Unpack(reg.Away.Pack()); var saved = other.Away.Pack().Find(d => d.Player == "diver"); Check("both are in the save", saved is { Wet: true, Load: true }, $"under water {saved?.Wet}, on a load {saved?.Load}");
        // Half of what a tower stands on is not loaded yet.
        Yard.Loaded = 32; Check("a tower at the end of the loaded land is not judged", !SpanYard.Read(ba, new BlockPos(29, 30, 7, 0), 4) && SpanYard.Read(ba, new BlockPos(20, 30, 7, 0), 4), $"three blocks from the end {SpanYard.Read(ba, new BlockPos(29, 30, 7, 0), 4)}, twelve {SpanYard.Read(ba, new BlockPos(20, 30, 7, 0), 4)}");
        Console.WriteLine(bad == 0 ? "BACK_BENCH ALL PASS" : $"BACK_BENCH {bad} FAILED"); return bad;
    }
}
