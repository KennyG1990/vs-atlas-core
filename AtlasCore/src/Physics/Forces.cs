using System;
using System.Collections.Generic;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// Everything nature does to a body: weight, the water and hot air it pushes aside, water that gets in, and the drag of water and wind.
    /// Every force acts where it really acts, so ships right themselves, heel, pitch and swing by themselves. Nothing here sets a speed.
    /// </summary>
    internal static class Forces
    {
        const double G = Air.Gravity;

        /// <summary>Height of the water surface over each column of the world near a body.</summary>
        sealed class Sea
        {
            readonly Dictionary<(int, int), double> top = new();
            readonly IBlockAccessor ba; readonly BlockPos p = new(0);
            public double Low, High;
            public bool Any;
            public Sea(IBlockAccessor ba) => this.ba = ba;
            public double At(double x, double z)
            {
                var key = ((int)System.Math.Floor(x), (int)System.Math.Floor(z));
                if (top.TryGetValue(key, out double t)) return t;
                t = double.NegativeInfinity;
                int hi = (int)System.Math.Floor(High) + 1, lo = (int)System.Math.Floor(Low) - 1;
                for (int y = hi; y >= lo; y--)
                {
                    p.Set(key.Item1, y, key.Item2);
                    var f = ba.GetBlock(p, BlockLayersAccess.Fluid);
                    if (f == null || f.Id == 0 || !f.IsLiquid() || f.BlockMaterial == EnumBlockMaterial.Lava) continue;
                    t = y + (y == hi ? 1.0 : f.LiquidLevel / 8.0);
                    break;
                }
                top[key] = t;
                Any |= t > double.NegativeInfinity;
                return t;
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SubGridBody, SeaCache> seas = new();
        sealed class SeaCache { public Sea Sea; public double Age = 99; }

        public static void Weather(SubGridBody body, IWorldAccessor world, double dt)
        {
            if ((body.WeatherAge += dt) < 1.0) return;
            body.WeatherAge = 0;
            var at = new BlockPos((int)body.Position.X, (int)System.Math.Clamp(body.Position.Y, 1, world.BlockAccessor.MapSizeY - 1), (int)body.Position.Z, 0);
            double climate = 15;
            try { climate = world.BlockAccessor.GetClimateAt(at, EnumGetClimateMode.NowValues)?.Temperature ?? 15; } catch { }
            body.OutsideCelsius = Air.Outside(climate, body.Position.Y, world.BlockAccessor.MapSizeY);
            body.AirDensity = Air.Density(climate, body.Position.Y - world.SeaLevel);
            var w = world.BlockAccessor.GetWindSpeedAt(body.Position);
            body.Wind = new Vec3d(w.X * 3.0, 0, w.Z * 3.0);           // a stiff wind in the game is 1, here about 3 blocks per second
            foreach (var bag in body.Map.Bags)
            {
                (bag.Outside, bag.AboveSea) = (body.OutsideCelsius, body.Position.Y - world.SeaLevel);
                if (double.IsNaN(bag.Celsius)) bag.Celsius = bag.Outside;
            }
        }

        public static void Apply(SubGridBody body, IWorldAccessor world, IEnumerable<IBuoyancyField> fields, double dt)
        {
            Weather(body, world, dt);
            body.AddAmbientForce(new Vec3d(0, -body.Mass * G, 0));
            foreach (var bag in body.Map.Bags)
            {
                if (double.IsNaN(bag.Celsius)) bag.Celsius = body.OutsideCelsius;
                bag.Cool(dt);
                if (bag.LiftKg > 0) body.AddAmbientForce(new Vec3d(0, bag.LiftKg * G, 0), body.LocalToWorld(bag.LocalCentre));
            }

            var cache = seas.GetOrCreateValue(body);
            if ((cache.Age += dt) > 0.4 || cache.Sea == null || body.Position.Y - body.BoundingRadius < cache.Sea.Low - 0.5 || body.Position.Y + body.BoundingRadius > cache.Sea.High + 0.5)
                (cache.Sea, cache.Age) = (new Sea(world.BlockAccessor) { Low = body.Position.Y - body.BoundingRadius - 1, High = body.Position.Y + body.BoundingRadius + 1 }, 0);
            var sea = cache.Sea;

            double under = 0;
            foreach (var bf in fields)
                foreach (var c in body.Solids())
                {
                    var p = body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5));
                    if (!bf.TrySampleBuoyancy(p, out double density, out var flow)) continue;
                    under += c.Fill;
                    body.AddAmbientForce(new Vec3d(0, density * c.Fill * G, 0), p);
                    if (flow != null) body.AddForce(flow * 40.0, p);
                }
            under += Float(body, sea, dt);
            body.SubmergedBlocks = under;
            Drag(body, sea, dt);
        }

        /// <summary>Archimedes, cell by cell: what is under water pushes that much water aside, solid blocks and dry spaces in the hull alike.</summary>
        static double Float(SubGridBody body, Sea sea, double dt)
        {
            double under = 0;
            double Push(double x, double y, double z, double fill)
            {
                var p = body.LocalToWorld(new Vec3d(x + .5, y + .5, z + .5));
                double part = System.Math.Clamp(sea.At(p.X, p.Z) - (p.Y - .5), 0, 1);
                if (part <= 0) return 0;
                double cube = part * fill;
                p.Y += (part - 1) * .5;
                var f = new Vec3d(0, Air.Water * cube * G, 0);
                // A hull that bobs makes waves, and the waves carry the energy off. Only what cuts the surface makes them.
                if (part < 1) f.Y -= 1300.0 * fill * body.VelocityAt(p).Y;
                body.AddAmbientForce(f, p);
                return cube;
            }
            foreach (var c in body.Solids()) under += Push(c.X, c.Y, c.Z, c.Fill);

            var map = body.Map;
            foreach (var b in map.Basins)
            {
                foreach (var c in b.Cells) under += Push(c.X, c.Y, c.Z, 1);
                double over = 0;                              // how far the sea stands above the lowest point of the rim
                if (b.Rim is { } r)
                {
                    var p = body.LocalToWorld(new Vec3d(r.X + .5, r.Y, r.Z + .5));
                    over = sea.At(p.X, p.Z) - p.Y;
                }
                if (over > 0) b.Water = System.Math.Min(b.Volume, b.Water + 1.7 * System.Math.Pow(over, 1.5) * dt);      // flow over a weir one block wide
                else if (b.Water > 0) b.Water = System.Math.Max(0, b.Water - 0.05 * dt);                             // the crew bails
                if (b.Water > 0)
                    body.AddAmbientForce(new Vec3d(0, -Air.Water * b.Water * G, 0), body.LocalToWorld(new Vec3d(b.Centre.X, (b.Floor + b.Level) * .5, b.Centre.Z)));
            }
            return under;
        }

        /// <summary>Pressure and friction on every side that meets water or wind. A flat side is pushed hard, a sloped one sheds the flow:
        /// a single block gets a drag coefficient of 1.1, a ball 0.24 and a rounded balloon end-on 0.13, close to real tables for this size and speed.</summary>
        static void Drag(SubGridBody body, Sea sea, double dt)
        {
            Vec3d force = new(), torque = new();
            var rot = body.RotationQuat; var com = body.LocalCenterOfMass;
            var v = rot.UnrotateVector(body.LinearVelocity); var w = rot.UnrotateVector(body.AngularVelocity); var wind = rot.UnrotateVector(body.Wind);
            bool wet = body.SubmergedBlocks > 0;
            foreach (var s in body.Map.Panels)
            {
                double rx = s.X - com.X, ry = s.Y - com.Y, rz = s.Z - com.Z, rho = body.AirDensity, cf = .006;
                double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                bool inWater = false;
                if (wet)
                {
                    var p = body.LocalToWorld(new Vec3d(s.X, s.Y, s.Z));
                    if (sea.At(p.X, p.Z) > p.Y) { inWater = true; rho = Air.Water; cf = .004; }
                }
                if (!inWater) { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
                double speed = System.Math.Sqrt(ux * ux + uy * uy + uz * uz);
                if (speed < 1e-6) continue;
                // Air and water are never quite still: half a block per second of eddies keeps small swings from going on for ever.
                double q = .5 * rho * speed * (speed + .5), n = (ux * s.Nx + uy * s.Ny + uz * s.Nz) / speed;
                double n2 = n * n, press = -q * .55 * n * n2 * n2 * n2 * s.Area, rub = -q * cf * s.Area / speed;
                double fx = press * s.Nx + rub * ux, fy = press * s.Ny + rub * uy, fz = press * s.Nz + rub * uz;
                force.X += fx; force.Y += fy; force.Z += fz;
                torque.X += ry * fz - rz * fy; torque.Y += rz * fx - rx * fz; torque.Z += rx * fy - ry * fx;
            }
            foreach (var c in body.Solids())                  // masts, ropes, rails and wheels
            {
                if (c.Tight || body.Map.BasinAt(c.X, c.Y, c.Z) != null) continue;                 // what stands down in the hull is out of the wind
                var p = body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5));
                bool inWater = wet && sea.At(p.X, p.Z) > p.Y;
                double rx = c.X + .5 - com.X, ry = c.Y + .5 - com.Y, rz = c.Z + .5 - com.Z, rho = inWater ? Air.Water : body.AirDensity;
                double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                if (!inWater) { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
                double k = -.5 * rho * System.Math.Pow(c.Fill, 2.0 / 3.0) * .5 * (System.Math.Sqrt(ux * ux + uy * uy + uz * uz) + .5);
                double fx = k * ux, fy = k * uy, fz = k * uz;
                force.X += fx; force.Y += fy; force.Z += fz;
                torque.X += ry * fz - rz * fy; torque.Y += rz * fx - rx * fz; torque.Z += rx * fy - ry * fx;
            }
            // Drag can stop a body within one step, never throw it back.
            double most = body.Mass * System.Math.Max(v.Length(), .05) / dt, f1 = force.Length();
            if (f1 > .5 * most) { force *= .5 * most / f1; torque *= .5 * most / f1; }
            body.Drag = rot.RotateVector(force);
            body.AddAmbientForce(body.Drag);
            body.AccumulatedTorque.Add(rot.RotateVector(torque));
        }
    }
}
