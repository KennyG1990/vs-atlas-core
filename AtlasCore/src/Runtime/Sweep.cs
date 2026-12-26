using System;
using System.Collections.Generic;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Runtime
{
    /// <summary>Whether something that turns has the room for it: sails, and whatever else goes round a hub.</summary>
    static class Sweep
    {
        const double Step = .5, Apart = .6;

        /// <summary>
        /// Goes round the hub in circles, from the inside out, and says how wide the first one is that runs through a block. The reach asked for when none does.
        /// Middle is counted from the corner of the hub's block and the axis on the grid where it stands. Aboard that is the ship's own, and then the land she passes counts too. Other ships always do.
        /// </summary>
        public static double Room(SideRegistry reg, IBlockAccessor ba, BlockPos hub, Vec3d middle, Vec3d axis, double reach)
        {
            var own = Berths.At(reg.Side, hub); var cell = own == null ? hub : Berths.ToCell(own, hub); Vec3d Out(Vec3d p) { var l = new Vec3d(cell.X + p.X, cell.Y + p.Y, cell.Z + p.Z); return own == null ? l : own.LocalToWorld(l); }
            List<SubGridBody> near = null; var at = Out(middle);
            foreach (var b in reg.Bodies.Values) if (b != own && b.Berth > 0 && b.Position.DistanceTo(at) < b.BoundingRadius + reach + 1) (near ??= new()).Add(b);
            V3 a = Rope.Of(axis); a *= 1 / System.Math.Max(1e-9, a.Length); V3 u = a.Cross(System.Math.Abs(a.Y) < .9 ? new V3(0, 1, 0) : new V3(1, 0, 0)); u *= 1 / u.Length; V3 v = a.Cross(u); var pos = hub.Copy(); var land = own == null ? null : new BlockPos(0, 0, 0, 0);
            for (double r = 1; r <= reach; r += Step)
            {
                int n = (int)System.Math.Ceiling(GameMath.TWOPI * r / Apart);
                for (int k = 0; k < n; k++)
                {
                    double t = GameMath.TWOPI * k / n, c = System.Math.Cos(t) * r, s = System.Math.Sin(t) * r; var p = new Vec3d(middle.X + u.X * c + v.X * s, middle.Y + u.Y * c + v.Y * s, middle.Z + u.Z * c + v.Z * s);
                    if (Hit(ba, pos.Set(hub.X + (int)System.Math.Floor(p.X), hub.Y + (int)System.Math.Floor(p.Y), hub.Z + (int)System.Math.Floor(p.Z)), p)) return r;
                    if (own == null && near == null) continue;
                    var w = Out(p); if (own != null && Hit(ba, land.Set((int)System.Math.Floor(w.X), (int)System.Math.Floor(w.Y), (int)System.Math.Floor(w.Z)), w)) return r;
                    if (near != null) foreach (var b in near) { var l = b.WorldToLocal(w); if (Hit(ba, Berths.Pos(b.Berth, (int)System.Math.Floor(l.X), (int)System.Math.Floor(l.Y), (int)System.Math.Floor(l.Z)), l)) return r; }
                }
            }
            return reach;
        }

        static bool Hit(IBlockAccessor ba, BlockPos pos, Vec3d p)
        {
            var b = ba.GetBlock(pos); if (b == null || b.Id == 0 || b is Vintagestory.GameContent.BlockSnowLayer or Vintagestory.GameContent.BlockSnow || b.GetCollisionBoxes(ba, pos) is not { } boxes) return false;
            double x = p.X - System.Math.Floor(p.X), y = p.Y - System.Math.Floor(p.Y), z = p.Z - System.Math.Floor(p.Z); foreach (var c in boxes) if (x >= c.X1 && x <= c.X2 && y >= c.Y1 && y <= c.Y2 && z >= c.Z1 && z <= c.Z2) return true;
            return false;
        }

        /// <summary>Sails so many lengths long reach this far, and as many lengths are left when the circle this wide struck something.</summary>
        public static double Reach(int sails) => sails + .4;
        public static int Left(double room) => System.Math.Max(0, (int)System.Math.Floor(room - .45));
    }
}
