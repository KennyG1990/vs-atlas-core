using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// Blocks that still stand in the world, noted down to work out what they would be as a body. Noting is quick and reads the world, so it belongs on the main thread. Making the body is slow and touches nothing else, so it may be done beside the game.
    /// </summary>
    public sealed class Blueprint
    {
        readonly IWorldAccessor world; readonly BlockPos o; readonly (BlockPos At, Block Block)[] blocks; readonly Dictionary<(int, int, int), Cuboidf[]> shapes = new(); readonly Dictionary<(int, int, int), (double Kg, double Cargo)> weights = new(); readonly double low, high; const int Up = 40;

        /// <param name="blocks">The first one becomes cell 0 0 0.</param>
        public Blueprint(IWorldAccessor world, IReadOnlyList<BlockPos> blocks)
        {
            this.world = world; o = blocks[0].Copy(); var ba = world.BlockAccessor; this.blocks = blocks.Select(p => (p, ba.GetBlock(p, BlockLayersAccess.Solid))).ToArray();
            foreach (var (p, b) in this.blocks)
            {
                var key = (p.X - o.X, p.Y - o.Y, p.Z - o.Z);
                if (b.GetType() != typeof(Block)) shapes[key] = b.GetCollisionBoxes(ba, p);        // doors and chiselled blocks have shapes of their own
                if (b.EntityClass != null && ba.GetBlockEntity(p) is { } be && Weights.Of(be, out double cargo) is { } kg) weights[key] = (kg, cargo);
            }
            double Climate(int y) { try { return ba.GetClimateAt(new BlockPos(o.X, GameMath.Clamp(y, 1, ba.MapSizeY - 1), o.Z, 0), EnumGetClimateMode.NowValues)?.Temperature ?? 15; } catch { return 15; } }
            (low, high) = (Climate(o.Y), Climate(o.Y + Up));
        }

        /// <summary>The body these blocks would become, lying where they stand, in the air that is there, its bags filled with that air. Nobody else sees it.</summary>
        public ISubGridBody Make()
        {
            var body = new SubGridBody(Guid.NewGuid(), "sketch", new Vec3d(), world); body.SetBlocks(blocks.Select(b => (b.At.X - o.X, b.At.Y - o.Y, b.At.Z - o.Z, b.Block.Code.ToString(), (byte[])null)));
            body.Reshape((x, y, z) => shapes.TryGetValue((x, y, z), out var s) ? s : null, null, (x, y, z) => weights.TryGetValue((x, y, z), out var w) ? w : null);
            body.Position = new Vec3d(o.X + body.LocalCenterOfMass.X, o.Y + body.LocalCenterOfMass.Y, o.Z + body.LocalCenterOfMass.Z); body.PrevPosition = body.Position.Clone(); _ = body.Map; body.TakeAir();
            // The game says how warm it is at a height, and a balloon reaches far above the hull. In between it is in between.
            double climate = low + (high - low) * (body.Position.Y - o.Y) / Up, over = body.Position.Y - world.SeaLevel; body.Here = body.HereNext = AtlasCore.Api.AtlasAir.At(world, body.Position); (body.OutsideCelsius, body.AirDensity) = (Air.Outside(climate, body.Position.Y, world.BlockAccessor.MapSizeY), Air.Density(climate, over, body.Here));
            foreach (var bag in body.Map.Bags) (bag.Outside, bag.AboveSea, bag.Celsius, bag.Here) = (body.OutsideCelsius, over, body.OutsideCelsius, body.Here);
            return body;
        }
    }

    /// <summary>What bodies know about themselves, for whoever does sums with them. Nothing here moves or changes anything.</summary>
    public static class Paper
    {
        /// <summary>Every block of a body, what it weighs, and whether it is balloon cloth.</summary>
        public static IEnumerable<(int X, int Y, int Z, string Code, double Kg, bool Cloth)> Weights(ISubGridBody of) { foreach (var c in ((SubGridBody)of).LiveCells()) yield return (c.X, c.Y, c.Z, c.BlockCode, c.CellMassKg, c.Cloth); }

        /// <summary>What one block weighs. 0: there is none.</summary>
        public static double Weighs(ISubGridBody of, int x, int y, int z) => ((SubGridBody)of).TryGetCell(x, y, z, out var c) ? c.CellMassKg : 0;

        /// <summary>Goes up whenever a block's weight changes in place (such as loading or unloading a container).</summary>
        public static long MassVersion(ISubGridBody of) => ((SubGridBody)of).MassVersion;

        /// <summary>Total kilograms of cargo stored inside all containers on this body.</summary>
        public static double Cargo(ISubGridBody of) { double sum = 0; foreach (var c in ((SubGridBody)of).LiveCells()) sum += c.CargoKg; return sum; }

        /// <summary>Kilograms of cargo stored inside the container at this cell (0 if empty or not a container).</summary>
        public static double CargoAt(ISubGridBody of, int x, int y, int z) => ((SubGridBody)of).TryGetCell(x, y, z, out var c) ? c.CargoKg : 0;

        /// <summary>Every container cell holding meaningful cargo (&gt; 0.5 kg), with its empty shell weight and cargo weight.</summary>
        public static IEnumerable<(int X, int Y, int Z, string Code, double ShellKg, double CargoKg)> Containers(ISubGridBody of)
        {
            foreach (var c in ((SubGridBody)of).LiveCells())
                if (c.CargoKg > .5) yield return (c.X, c.Y, c.Z, c.BlockCode, System.Math.Max(0, c.CellMassKg - c.CargoKg), c.CargoKg);
        }

        /// <summary>What one bumps into there, doors as they stand. Nothing where there is nothing solid.</summary>
        public static Cuboidf[] Boxes(ISubGridBody of, int x, int y, int z) => ((SubGridBody)of).Boxes(x, y, z);

        /// <summary>Kilograms of water that have come in, and where they lie.</summary>
        public static IEnumerable<(double Kg, Vec3d At)> Bilge(ISubGridBody of) { foreach (var b in ((SubGridBody)of).Map.Basins) if (b.Water > .001) yield return (Air.Water * b.Water, new Vec3d(b.Centre.X, (b.Floor + b.Level) * .5, b.Centre.Z)); }
    }
}
