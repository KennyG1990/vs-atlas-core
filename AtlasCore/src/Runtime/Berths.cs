using System;
using AtlasCore.Math;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// While a body moves, its blocks stand as ordinary blocks in the game's hidden dimension for such things, each body in a berth of its own. The game runs them there:
    /// chests hold things, fires burn. This is where a berth lies, and how a place in it is told from any other and carried over to where the ship really is.
    /// Berths lie south of the map's edge, so no position in one can be mistaken for land.
    /// </summary>
    internal static class Berths
    {
        public const int Size = BlockAccessorSize, Mid = 8192, Dim = 1, InternalY = 32768, PerRow = 64;
        const int BlockAccessorSize = 16384;
        /// <summary>Rows of berths start here. Both sides of one game work it out from the size of the same map.</summary>
        public static int FirstRow = int.MaxValue / Size;
        static int southOf = int.MaxValue;

        public static void SetMap(int mapSizeZ) { FirstRow = mapSizeZ / Size + 1; southOf = FirstRow * Size; }
        public static bool South(double z) => z >= southOf;

        /// <summary>Berths count from 1.</summary>
        public static int SubDimension(int berth) => (FirstRow + (berth - 1) / PerRow) * 4096 + (berth - 1) % PerRow;
        public static int X0(int berth) => (berth - 1) % PerRow * Size + Mid;
        public static int Z0(int berth) => (FirstRow + (berth - 1) / PerRow) * Size + Mid;
        public static int NumberAt(int x, int z) => z < southOf || x < 0 ? 0 : (z / Size - FirstRow) * PerRow + x / Size + 1;

        public static BlockPos Pos(int berth, int x, int y, int z) => new(X0(berth) + x, Mid + y, Z0(berth) + z, Dim);

        public static SubGridBody At(EnumAppSide side, double x, double z)
        {
            if (!(z >= southOf)) return null;
            int n = NumberAt((int)x, (int)z);
            return AtlasGridRegistry.ForSide(side) is { } reg && n > 0 && reg.Berthed.TryGetValue(n, out var id) && reg.Bodies.TryGetValue(id, out var body) ? body : null;
        }

        public static SubGridBody At(EnumAppSide side, BlockPos pos) => pos == null ? null : At(side, pos.X, pos.Z);

        /// <summary>From the berth to the ship's own measure. Heights come in both ways: within the dimension, or with the dimension counted in.</summary>
        public static Vec3d ToLocal(SubGridBody body, double x, double y, double z) => new(x - X0(body.Berth), (y >= InternalY ? y - InternalY : y) - Mid, z - Z0(body.Berth));
        public static BlockPos ToCell(SubGridBody body, BlockPos pos) => new(pos.X - X0(body.Berth), (pos.Y >= InternalY ? pos.Y - InternalY : pos.Y) - Mid, pos.Z - Z0(body.Berth), 0);
        public static Vec3d ToWorld(SubGridBody body, double x, double y, double z) => body.LocalToWorld(ToLocal(body, x, y, z));

        /// <summary>If this is a place in a berth: where that is in the world now.</summary>
        public static bool Real(EnumAppSide side, double x, double y, double z, out SubGridBody body, out Vec3d world)
        {
            world = null;
            if ((body = At(side, x, z)) == null) return false;
            world = ToWorld(body, x, y, z);
            return true;
        }

        /// <summary>Where somebody is in the world, also while a click aboard has them among the ship's blocks.</summary>
        public static EntityPos Real(Entity e)
        {
            var p = e.Pos;
            if (e.Api == null || !South(p.Z) || At(e.Api.Side, p.X, p.Z) is not { } body) return p;
            var w = ToWorld(body, p.X, p.Y, p.Z); var r = p.Copy();
            r.SetPos(w.X, w.Y, w.Z); r.Dimension = 0; r.Yaw += (float)body.RotationQuat.ExtractYawRad();
            return r;
        }

        public static BlockPos Real(EnumAppSide side, BlockPos pos)
        {
            if (pos == null || !South(pos.Z) || !Real(side, pos.X + .5, pos.Y + .5, pos.Z + .5, out _, out var w)) return null;
            return new BlockPos((int)System.Math.Floor(w.X), (int)System.Math.Floor(w.Y), (int)System.Math.Floor(w.Z), 0);
        }

        // ------------------------------------------------------------ stepping into the ship's space

        /// <summary>Where somebody really is, to be put back.</summary>
        public sealed class Stay { public Entity Who; public double X, Y, Z; public int Dimension; public float Yaw, HeadYaw, BodyYaw; }

        /// <summary>
        /// For the length of one call somebody is where their feet are on the ship, among its blocks. The game then measures reach, facing and room as it does ashore.
        /// </summary>
        public static Stay Enter(Entity e, SubGridBody body, Vec3d local = null)
        {
            if (e == null || body == null || body.Berth == 0 || e.Pos.Dimension != 0) return null;
            var p = e.Pos;
            var stay = new Stay { Who = e, X = p.X, Y = p.Y, Z = p.Z, Dimension = p.Dimension, Yaw = p.Yaw, HeadYaw = p.HeadYaw };
            var l = local ?? body.WorldToLocal(new Vec3d(p.X, p.Y, p.Z));
            float turn = (float)body.RotationQuat.ExtractYawRad();
            if (e is EntityAgent a) { stay.BodyYaw = a.BodyYaw; a.BodyYaw -= turn; }
            p.SetPos(X0(body.Berth) + l.X, Mid + l.Y, Z0(body.Berth) + l.Z);
            p.Dimension = Dim;
            p.Yaw -= turn;
            return stay;
        }

        public static void Leave(Stay stay)
        {
            if (stay == null) return;
            var p = stay.Who.Pos;
            if (!South(p.Z)) return;                    // whatever was used has sent them somewhere else in the world
            p.SetPos(stay.X, stay.Y, stay.Z);
            p.Dimension = stay.Dimension;
            p.Yaw = stay.Yaw;
            p.HeadYaw = stay.HeadYaw;
            if (stay.Who is EntityAgent a) a.BodyYaw = stay.BodyYaw;
        }
    }
}
