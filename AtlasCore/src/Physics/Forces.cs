using System;
using System.Collections.Generic;
using System.Numerics;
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
            double[] top = System.Array.Empty<double>(); int x0, z0, wide, deep; readonly BlockPos p = new(0);
            public double Low, High;
            /// <summary>No water anywhere near: nothing needs to be asked.</summary>
            public bool Dry;
            /// <summary>No water stands higher than this, and if it is an open sea everywhere, none lower.</summary>
            public double Most, Least;

            public void Look(SubGridBody body, IBlockAccessor ba, Land land)
            {
                double r = body.BoundingRadius + 3; var at = body.Position; (Low, High) = (at.Y - r, at.Y + r);
                (x0, z0) = ((int)System.Math.Floor(at.X - r) - 1, (int)System.Math.Floor(at.Z - r) - 1); wide = (int)System.Math.Ceiling(2 * r) + 3; deep = wide; (Most, Least) = (double.NegativeInfinity, double.PositiveInfinity);
                Dry = !land.Any(new V3(x0, Low - 1, z0), new V3(x0 + wide, High + 1, z0 + deep), true); if (Dry) return;
                if (top.Length < wide * deep) top = new double[wide * deep];
                int hi = (int)System.Math.Floor(High) + 1, lo = (int)System.Math.Floor(Low) - 1;
                for (int z = 0, i = 0; z < deep; z++) for (int x = 0; x < wide; x++, i++)
                {
                    double t = double.NegativeInfinity; int y = land.Wettest(x0 + x, z0 + z, hi, lo);
                    if (y >= 0) { p.Set(x0 + x, y, z0 + z); var f = ba.GetBlock(p, BlockLayersAccess.Fluid); t = y + (y == hi ? 1.0 : (f?.LiquidLevel ?? 0) / 8.0); }
                    top[i] = t; Most = System.Math.Max(Most, t); Least = System.Math.Min(Least, t);
                }
            }

            public double At(double x, double z)
            {
                if (Dry) return double.NegativeInfinity;
                int a = (int)System.Math.Floor(x) - x0, b = (int)System.Math.Floor(z) - z0;
                return a < 0 || b < 0 || a >= wide || b >= deep ? double.NegativeInfinity : top[b * wide + a];
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SubGridBody, SeaCache> seas = new();
        sealed class SeaCache { public readonly Sea Sea = new(); public double Age = 99; public Vec3d Where; }

        public static void Weather(SubGridBody body, IWorldAccessor world, double dt)
        {
            // The game knows the air by whole blocks and seconds. A balloon would jerk at every such step, so the air around a body changes within seconds.
            if (!double.IsNaN(body.ClimateCelsius))
            {
                body.FeltCelsius += (body.ClimateCelsius - body.FeltCelsius) * System.Math.Min(1, dt / 4);
                body.OutsideCelsius = Air.Outside(body.FeltCelsius, body.Position.Y, world.BlockAccessor.MapSizeY);
            }
            if ((body.WeatherAge += dt) < 1.0) return;
            body.WeatherAge = 0;
            var at = new BlockPos((int)body.Position.X, (int)System.Math.Clamp(body.Position.Y, 1, world.BlockAccessor.MapSizeY - 1), (int)body.Position.Z, 0);
            double climate = 15;
            try { climate = world.BlockAccessor.GetClimateAt(at, EnumGetClimateMode.NowValues)?.Temperature ?? 15; } catch { }
            if (double.IsNaN(body.ClimateCelsius)) body.OutsideCelsius = Air.Outside(body.FeltCelsius = climate, body.Position.Y, world.BlockAccessor.MapSizeY);
            body.ClimateCelsius = climate;
            body.AirDensity = Air.Density(climate, body.Position.Y - world.SeaLevel);
            var w = world.BlockAccessor.GetWindSpeedAt(body.Position);
            body.Wind = new Vec3d(w.X * Air.StiffWind, 0, w.Z * Air.StiffWind);
        }

        public static void Apply(SubGridBody body, IWorldAccessor world, Land land, IEnumerable<IBuoyancyField> fields, double dt)
        {
            Weather(body, world, dt);
            body.AddAmbientForce(new Vec3d(0, -body.Mass * G, 0), body.Along > 0 ? body.LocalToWorld(body.WeightAt) : null);
            foreach (var bag in body.Map.Bags)
            {
                // Every tick: a block set down aboard makes a new bag, and that one must not take the air outside for colder than it is.
                (bag.Outside, bag.AboveSea) = (body.OutsideCelsius, body.Position.Y - world.SeaLevel);
                if (double.IsNaN(bag.Celsius)) bag.Celsius = bag.Outside;
                bag.Cool(dt);
                if (bag.LiftKg > 0) body.AddAmbientForce(new Vec3d(0, bag.LiftKg * G, 0), body.LocalToWorld(bag.LocalCentre));
            }

            // Water changes slowly, so it is looked at a few times a second, and whenever the ship has come somewhere else.
            var cache = seas.GetOrCreateValue(body); var sea = cache.Sea;
            if ((cache.Age += dt) > 0.4 || body.Position.Y - body.BoundingRadius < sea.Low - .5 || body.Position.Y + body.BoundingRadius > sea.High + .5 || cache.Where == null || cache.Where.HorizontalSquareDistanceTo(body.Position) > 4)
            { sea.Look(body, world.BlockAccessor, land); (cache.Age, cache.Where) = (0, body.Position.Clone()); }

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

        /// <summary>Archimedes: what is under water pushes that much water aside, solid blocks and dry spaces in the hull alike. Cell by cell at the surface, in lumps below it.</summary>
        static double Float(SubGridBody body, Sea sea, double dt)
        {
            double under = 0, fy = 0, tx = 0, tz = 0; var map = body.Map; var turn = body.Turn; V3 at = Rope.Of(body.Position), com = Rope.Of(body.LocalCenterOfMass), v = Rope.Of(body.LinearVelocity), w = Rope.Of(body.AngularVelocity);
            if (!sea.Dry)
                foreach (var b in map.Bulks)
                {
                    var mid = turn.Out(b.Mid - com); double room = turn.Room(b.Half).Y; if (at.Y + mid.Y - room >= sea.Most) continue;
                    if (at.Y + mid.Y + room <= sea.Least)
                    {
                        var r = turn.Out(b.Centre - com); double lift = Air.Water * b.Fill * G; under += b.Fill; fy += lift; tx -= r.Z * lift; tz += r.X * lift;
                        continue;
                    }
                    for (int i = b.From; i < b.End; i++)
                    {
                        var c = map.Wets[i]; var r = turn.Out(c.AtX - com.X, c.AtY - com.Y, c.AtZ - com.Z);
                        double part = System.Math.Clamp(sea.At(at.X + r.X, at.Z + r.Z) - (at.Y + r.Y - c.Half), 0, 2 * c.Half) / (2 * c.Half); if (part <= 0) continue;
                        double cube = part * c.Fill, lift = Air.Water * cube * G;
                        // A hull that bobs makes waves, and the waves carry the energy off. Only what cuts the surface makes them.
                        if (part < 1) lift -= 1300.0 * System.Math.Min(1, c.Fill / (2 * c.Half)) * (v.Y + w.Z * r.X - w.X * r.Z);
                        under += cube; fy += lift; tx -= r.Z * lift; tz += r.X * lift;
                    }
                }
            foreach (var b in map.Basins)
            {
                double had = b.Water, over = 0;               // how far the sea stands above the lowest point of the rim
                if (b.Rim is { } r && !sea.Dry)
                {
                    var p = at + turn.Out(r.X + .5 - com.X, r.Y + b.Rise - com.Y, r.Z + .5 - com.Z);
                    over = sea.At(p.X, p.Z) - p.Y;
                }
                if (over > 0) b.Water = System.Math.Min(b.Volume, b.Water + 1.7 * System.Math.Pow(over, 1.5) * dt);      // flow over a weir one block wide
                else if (!Leak(b)) b.Water = System.Math.Max(0, b.Water - 0.05 * dt);                                // the crew bails
                bool Leak(Basin b)
                {
                    if (b.Leaks.Count == 0) return false; bool runs = false; double inside = b.Water > 0 ? b.Level : double.MinValue;
                    foreach (var (hole, area) in b.Leaks)
                    {
                        // What stands above the hole on either side pushes through it, as out of a barrel.
                        var p = at + turn.Out(hole - com); double head = (sea.Dry ? 0 : System.Math.Max(0, sea.At(p.X, p.Z) - p.Y)) - System.Math.Max(0, inside - hole.Y); if (System.Math.Abs(head) < .002) { runs |= b.Water > 0; continue; }
                        b.Water = System.Math.Clamp(b.Water + System.Math.Sign(head) * .6 * area * System.Math.Sqrt(2 * G * System.Math.Abs(head)) * dt, 0, b.Volume); runs |= head > 0;
                    }
                    return runs;
                }
                if (System.Math.Abs(b.Water - had) > 1e-5 * dt) body.Wake();          // while water comes or goes it does not lie still, however still it lies
                if (b.Water > 0)
                {
                    var q = turn.Out(b.Centre.X - com.X, (b.Floor + b.Level) * .5 - com.Y, b.Centre.Z - com.Z); double weight = -Air.Water * b.Water * G;
                    fy += weight; tx -= q.Z * weight; tz += q.X * weight;
                }
            }
            body.AddAmbientForce(new Vec3d(0, fy, 0)); body.AccumulatedTorque.Add(tx, 0, tz);
            return under;
        }

        /// <summary>Pressure and friction on every side that meets water or wind. A flat side is pushed hard, a sloped one sheds the flow:
        /// a single block gets a drag coefficient of 1.1, a ball 0.24 and a rounded balloon end-on 0.13, close to real tables for this size and speed.</summary>
        static void Drag(SubGridBody body, Sea sea, double dt)
        {
            var turn = body.Turn; var map = body.Map; V3 force = default, torque = default, com = Rope.Of(body.LocalCenterOfMass), at = Rope.Of(body.Position);
            V3 v = turn.In(Rope.Of(body.LinearVelocity)), w = turn.In(Rope.Of(body.AngularVelocity)), wind = turn.In(Rope.Of(body.Wind));
            if (body.SubmergedBlocks > 0)
            {
                foreach (var s in map.Panels)
                {
                    double rx = s.X - com.X, ry = s.Y - com.Y, rz = s.Z - com.Z, rho = body.AirDensity, cf = .006;
                    double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                    var p = at + turn.Out(rx, ry, rz);
                    if (sea.At(p.X, p.Z) > p.Y) { rho = Air.Water; cf = .004; } else { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
                    double speed = System.Math.Sqrt(ux * ux + uy * uy + uz * uz);
                    if (speed < 1e-6) continue;
                    // Air and water are never quite still: half a block per second of eddies keeps small swings from going on for ever.
                    double q = .5 * rho * speed * (speed + .5), n = (ux * s.Nx + uy * s.Ny + uz * s.Nz) / speed;
                    double n2 = n * n, press = -q * .55 * n * n2 * n2 * n2 * s.Area, rub = -q * cf * s.Area / speed;
                    var f = new V3(press * s.Nx + rub * ux, press * s.Ny + rub * uy, press * s.Nz + rub * uz); force += f; torque += new V3(rx, ry, rz).Cross(f);
                }
                for (int i = 0; i < map.SlimCount; i++)              // masts, ropes, rails and wheels
                {
                    double rx = map.Slim[0][i] - com.X, ry = map.Slim[1][i] - com.Y, rz = map.Slim[2][i] - com.Z; var p = at + turn.Out(rx, ry, rz); bool inWater = sea.At(p.X, p.Z) > p.Y;
                    double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                    if (!inWater) { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
                    double k = -.5 * (inWater ? Air.Water : body.AirDensity) * map.Slim[3][i] * .5 * (System.Math.Sqrt(ux * ux + uy * uy + uz * uz) + .5);
                    var f = new V3(k * ux, k * uy, k * uz); force += f; torque += new V3(rx, ry, rz).Cross(f);
                }
            }
            else Airflow(map, v - wind, w, com, body.AirDensity, ref force, ref torque);
            // Drag can bring a body to the speed of the air within one step, never beyond it.
            double most = body.Moves * System.Math.Max(System.Math.Max(v.Length, (v - wind).Length), .05) / dt, f1 = force.Length;
            if (f1 > .5 * most) { force *= .5 * most / f1; torque *= .5 * most / f1; }
            body.Drag = Rope.Of(turn.Out(force));
            body.AddAmbientForce(body.Drag);
            body.AccumulatedTorque.Add(Rope.Of(turn.Out(torque)));
            BluffSway(body, dt);
        }

        /// <summary>
        /// Den Hartog / bluff-body aeroelastic galloping for airborne large, light underslung crates above critical airspeed
        /// (UK CAA CAP 426: light bluff loads become laterally unstable past a critical drag-to-weight ratio, and calm down once slowed by 10%).
        /// Uses van der Pol negative lateral damping along the pendulum's own natural frequency, strictly zero below threshold
        /// and strictly zero for ships, balloons, curved hulls, heavy compact blocks, or grounded/waterborne bodies.
        /// </summary>
        static void BluffSway(SubGridBody body, double dt)
        {
            if (!body.Slung || body.Grounded || body.SubmergedBlocks > 0 || body.IsAnchored || body.Bags.Count > 0 || body.Map.Hull != null || body.Tags.ContainsKey("horizonshulls.bow"))
            {
                body.SwayFlow = default;
                return;
            }
            if (body.BlockCount < 2 || body.BlockCount > 128 || body.Mass <= 0) return;
            var rel = Rope.Of(body.LinearVelocity) - Rope.Of(body.Wind);
            var hRel = new V3(rel.X, 0, rel.Z);
            // Low-pass steady airflow vector so the lateral axis stays orthogonal to the mean wind/flight path as the crate swings.
            if (body.SwayFlow.Dot(body.SwayFlow) < 1e-4) body.SwayFlow = hRel;
            else body.SwayFlow += (hRel - body.SwayFlow) * System.Math.Min(1.0, dt * 0.45);
            double uFlow = body.SwayFlow.Length;
            if (uFlow < 2.0) return;

            double sx = System.Math.Max(0.5, body.LocalMax.X - body.LocalMin.X);
            double sy = System.Math.Max(0.5, body.LocalMax.Y - body.LocalMin.Y);
            double sz = System.Math.Max(0.5, body.LocalMax.Z - body.LocalMin.Z);
            double width = System.Math.Max(sx, sz);
            double area = width * sy;
            double q = 0.5 * body.AirDensity * uFlow * uFlow;
            double dRef = q * 0.55 * area;
            double weight = body.Mass * G;
            const double ratioCrit = 0.165;
            double ratio = dRef / System.Math.Max(1.0, weight);
            double invU = 1.0 / uFlow;
            double latX = -body.SwayFlow.Z * invU, latZ = body.SwayFlow.X * invU;
            double vLat = rel.X * latX + rel.Z * latZ;

            if (ratio <= ratioCrit)
            {
                // Below critical airspeed: real crossflow aerodynamic damping -(D_x / U) * v_lat that decoupled face-normal drag misses.
                double fDamp = System.Math.Clamp(-0.55 * body.AirDensity * 0.55 * area * uFlow * vLat, -0.35 * weight, 0.35 * weight);
                if (System.Math.Abs(fDamp) > 1e-4) body.AddAmbientForce(new Vec3d(latX * fDamp, 0, latZ * fDamp));
                return;
            }

            double excess = System.Math.Clamp((ratio - ratioCrit) / 0.005, 0.0, 1.0);
            double vLim = System.Math.Min(4.5, 0.30 * uFlow);
            double drive = vLat / System.Math.Max(0.4, vLim);
            double gain = 0.60 * excess * q * area;

            body.SwayPhase += 2.0 * System.Math.PI * 0.16 * dt;
            if (body.SwayPhase > 1e6) body.SwayPhase -= 1e6;

            double fLat = System.Math.Clamp(gain * (drive * (1.0 - drive * drive) * 2.4 + 0.10 * System.Math.Sin(body.SwayPhase)), -0.45 * weight, 0.45 * weight);
            body.AddAmbientForce(new Vec3d(latX * fLat, 0, latZ * fLat));
            double tYaw = System.Math.Clamp(0.08 * fLat * width, -0.25 * weight * width, 0.25 * weight * width);
            body.AccumulatedTorque.Add(0, tYaw, 0);
        }

        /// <summary>The same sums for something that is all in the air, several panels at once.</summary>
        static void Airflow(HullMap map, V3 flow, V3 w, V3 com, double rho, ref V3 force, ref V3 torque)
        {
            Vector<double> vx = new(flow.X), vy = new(flow.Y), vz = new(flow.Z), wx = new(w.X), wy = new(w.Y), wz = new(w.Z), cx = new(com.X), cy = new(com.Y), cz = new(com.Z), half = new(.5), tiny = new(1e-12);
            Vector<double> fx = default, fy = default, fz = default, tx = default, ty = default, tz = default; int wide = Vector<double>.Count;
            if (map.Sides.Length > 0)
            {
                double[] X = map.Sides[0], Y = map.Sides[1], Z = map.Sides[2], NX = map.Sides[3], NY = map.Sides[4], NZ = map.Sides[5], A = map.Sides[6]; Vector<double> push = new(-.5 * rho * .55), slide = new(-.5 * rho * .006);
                for (int i = 0; i < X.Length; i += wide)
                {
                    Vector<double> rx = new Vector<double>(X, i) - cx, ry = new Vector<double>(Y, i) - cy, rz = new Vector<double>(Z, i) - cz, nx = new(NX, i), ny = new(NY, i), nz = new(NZ, i), area = new(A, i);
                    Vector<double> ux = vx + wy * rz - wz * ry, uy = vy + wz * rx - wx * rz, uz = vz + wx * ry - wy * rx, speed = Vector.SquareRoot(ux * ux + uy * uy + uz * uz + tiny), n = (ux * nx + uy * ny + uz * nz) / speed, n2 = n * n;
                    Vector<double> press = push * speed * (speed + half) * n * n2 * n2 * n2 * area, rub = slide * (speed + half) * area, gx = press * nx + rub * ux, gy = press * ny + rub * uy, gz = press * nz + rub * uz;
                    fx += gx; fy += gy; fz += gz; tx += ry * gz - rz * gy; ty += rz * gx - rx * gz; tz += rx * gy - ry * gx;
                }
            }
            if (map.Slim.Length > 0)
            {
                double[] X = map.Slim[0], Y = map.Slim[1], Z = map.Slim[2], S = map.Slim[3]; var thin = new Vector<double>(-.25 * rho);
                for (int i = 0; i < X.Length; i += wide)
                {
                    Vector<double> rx = new Vector<double>(X, i) - cx, ry = new Vector<double>(Y, i) - cy, rz = new Vector<double>(Z, i) - cz;
                    Vector<double> ux = vx + wy * rz - wz * ry, uy = vy + wz * rx - wx * rz, uz = vz + wx * ry - wy * rx, k = thin * new Vector<double>(S, i) * (Vector.SquareRoot(ux * ux + uy * uy + uz * uz) + half), gx = k * ux, gy = k * uy, gz = k * uz;
                    fx += gx; fy += gy; fz += gz; tx += ry * gz - rz * gy; ty += rz * gx - rx * gz; tz += rx * gy - ry * gx;
                }
            }
            force += new V3(Vector.Sum(fx), Vector.Sum(fy), Vector.Sum(fz)); torque += new V3(Vector.Sum(tx), Vector.Sum(ty), Vector.Sum(tz));
        }
    }
}
