using System;
using System.Runtime.CompilerServices;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// Precomputed per-step directional wave spectrum frame.
    /// Wave directions, wavenumbers and frequencies are compile-time constants so changing wind direction
    /// smoothly shifts directional amplitudes without ever teleporting wave phase (even at X = 512,000).
    /// </summary>
    internal struct WaveFrame
    {
        public double Time;
        public double WindX, WindZ, WindSpeed, WindDirX, WindDirZ;
        public double Scale;
        public bool Active;
        public double MaxAmp;
        public double A0, A1, A2, A3, A4, A5;
        public double P0, P1, P2, P3, P4, P5;
    }

    /// <summary>
    /// Shared deterministic ocean wave field evaluated identically on server (hull buoyancy, flooding, swimmers)
    /// and client (synchronized Chunkliquid / Chunkliquiddepth vertex shaders).
    /// Uses six fixed-azimuth deep-water wave trains with exact dispersion omega = sqrt(g * k)
    /// and Land-based depth + upwind-fetch attenuation so shallow shores, caves, and sheltered harbors stay calm.
    /// </summary>
    internal static class Waves
    {
        public const int Count = 6;
        const double TwoPi = 2.0 * System.Math.PI;
        const double G = Air.Gravity;

        // Six fixed-azimuth deep-water wave trains spanning 9.2..54 m wavelengths (irrational compass spread so swells never tile).
        // Component 0: L=54.0 m, az=0 deg
        const double K0 = TwoPi / 54.0, W0 = 1.0684145, D0X = 1.0000000, D0Z = 0.0000000, Phi0 = 0.70, Wt0 = 0.34;
        // Component 1: L=37.0 m, az=61 deg
        const double K1 = TwoPi / 37.0, W1 = 1.2907072, D1X = 0.4848096, D1Z = 0.8746197, Phi1 = 2.10, Wt1 = 0.26;
        // Component 2: L=25.0 m, az=127 deg
        const double K2 = TwoPi / 25.0, W2 = 1.5702006, D2X = -0.6018150, D2Z = 0.7986355, Phi2 = 3.90, Wt2 = 0.20;
        // Component 3: L=17.5 m, az=193 deg
        const double K3 = TwoPi / 17.5, W3 = 1.8767502, D3X = -0.9743701, D3Z = -0.2249511, Phi3 = 5.20, Wt3 = 0.14;
        // Component 4: L=12.5 m, az=259 deg
        const double K4 = TwoPi / 12.5, W4 = 2.2205990, D4X = -0.1908090, D4Z = -0.9816272, Phi4 = 1.40, Wt4 = 0.09;
        // Component 5: L=9.2 m, az=317 deg
        const double K5 = TwoPi / 9.2, W5 = 2.5883862, D5X = 0.7313537, D5Z = -0.6819984, Phi5 = 4.60, Wt5 = 0.06;

        internal const double K0X = K0 * D0X, K0Z = K0 * D0Z;
        internal const double K1X = K1 * D1X, K1Z = K1 * D1Z;
        internal const double K2X = K2 * D2X, K2Z = K2 * D2Z;
        internal const double K3X = K3 * D3X, K3Z = K3 * D3Z;
        internal const double K4X = K4 * D4X, K4Z = K4 * D4Z;
        internal const double K5X = K5 * D5X, K5Z = K5 * D5Z;

        /// <summary>Minimum wind speed (m/s, Beaufort 0-1 calm air) below which waves stay completely flat.</summary>
        public const double CalmWind = 2.5;

        /// <summary>Builds a deterministic wave frame from synchronized simulation time, horizontal wind (m/s), and optional scale.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static WaveFrame BuildFrame(double time, double windX, double windZ, double scale = 1.0)
        {
            var f = new WaveFrame
            {
                Time = double.IsFinite(time) ? time : 0.0,
                WindX = double.IsFinite(windX) ? windX : 0.0,
                WindZ = double.IsFinite(windZ) ? windZ : 0.0,
                Scale = double.IsFinite(scale) ? System.Math.Clamp(scale, 0.0, 2.5) : 1.0
            };
            double speed = System.Math.Sqrt(f.WindX * f.WindX + f.WindZ * f.WindZ);
            f.WindSpeed = speed;
            if (speed > 1e-4)
            {
                f.WindDirX = f.WindX / speed;
                f.WindDirZ = f.WindZ / speed;
            }
            if (f.Scale <= 1e-4 || speed <= CalmWind)
            {
                f.Active = false;
                return f;
            }

            // Beaufort-style quadratic/linear wave build capped below Michell steepness limit.
            double u = speed - CalmWind;
            double baseAmp = System.Math.Min(1.30, (0.0110 * u * u + 0.030 * u)) * f.Scale;
            if (baseAmp <= 1e-4)
            {
                f.Active = false;
                return f;
            }

            double DirWeight(double dx, double dz)
            {
                double align = 0.5 * (1.0 + dx * f.WindDirX + dz * f.WindDirZ);
                return 0.30 + 1.15 * align * align;
            }

            f.A0 = baseAmp * Wt0 * DirWeight(D0X, D0Z);
            f.A1 = baseAmp * Wt1 * DirWeight(D1X, D1Z);
            f.A2 = baseAmp * Wt2 * DirWeight(D2X, D2Z);
            f.A3 = baseAmp * Wt3 * DirWeight(D3X, D3Z);
            f.A4 = baseAmp * Wt4 * DirWeight(D4X, D4Z);
            f.A5 = baseAmp * Wt5 * DirWeight(D5X, D5Z);
            f.MaxAmp = f.A0 + f.A1 + f.A2 + f.A3 + f.A4 + f.A5;
            f.P0 = FoldAngle(Phi0 - W0 * f.Time);
            f.P1 = FoldAngle(Phi1 - W1 * f.Time);
            f.P2 = FoldAngle(Phi2 - W2 * f.Time);
            f.P3 = FoldAngle(Phi3 - W3 * f.Time);
            f.P4 = FoldAngle(Phi4 - W4 * f.Time);
            f.P5 = FoldAngle(Phi5 - W5 * f.Time);
            f.Active = f.MaxAmp > 1e-4;
            return f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double FoldAngle(double a)
        {
            double r = System.Math.IEEERemainder(a, TwoPi);
            return double.IsFinite(r) ? r : 0.0;
        }

        /// <summary>Evaluates wave elevation (m above still surface) and orbital water velocity (m/s) at world (x, z).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void Sample(in WaveFrame f, double x, double z, double exposure, out double height, out double vy, out double vx, out double vz)
        {
            if (!f.Active || exposure <= 1e-4)
            {
                height = vy = vx = vz = 0.0;
                return;
            }
            double e = System.Math.Clamp(exposure, 0.0, 1.0);
            double h = 0, dv = 0, ux = 0, uz = 0;

            var (s0, c0) = System.Math.SinCos(K0X * x + K0Z * z + f.P0); double a0 = f.A0 * e;
            h += a0 * s0; dv -= a0 * W0 * c0; ux += a0 * W0 * D0X * s0; uz += a0 * W0 * D0Z * s0;

            var (s1, c1) = System.Math.SinCos(K1X * x + K1Z * z + f.P1); double a1 = f.A1 * e;
            h += a1 * s1; dv -= a1 * W1 * c1; ux += a1 * W1 * D1X * s1; uz += a1 * W1 * D1Z * s1;

            var (s2, c2) = System.Math.SinCos(K2X * x + K2Z * z + f.P2); double a2 = f.A2 * e;
            h += a2 * s2; dv -= a2 * W2 * c2; ux += a2 * W2 * D2X * s2; uz += a2 * W2 * D2Z * s2;

            var (s3, c3) = System.Math.SinCos(K3X * x + K3Z * z + f.P3); double a3 = f.A3 * e;
            h += a3 * s3; dv -= a3 * W3 * c3; ux += a3 * W3 * D3X * s3; uz += a3 * W3 * D3Z * s3;

            var (s4, c4) = System.Math.SinCos(K4X * x + K4Z * z + f.P4); double a4 = f.A4 * e;
            h += a4 * s4; dv -= a4 * W4 * c4; ux += a4 * W4 * D4X * s4; uz += a4 * W4 * D4Z * s4;

            var (s5, c5) = System.Math.SinCos(K5X * x + K5Z * z + f.P5); double a5 = f.A5 * e;
            h += a5 * s5; dv -= a5 * W5 * c5; ux += a5 * W5 * D5X * s5; uz += a5 * W5 * D5Z * s5;

            height = h; vy = dv; vx = ux; vz = uz;
        }

        /// <summary>Fast height + vertical orbital velocity only (skips unused horizontal velocity on coarse grid nodes).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void SampleHeightVy(in WaveFrame f, double x, double z, double exposure, out double height, out double vy)
        {
            if (!f.Active || exposure <= 1e-4) { height = vy = 0.0; return; }
            double e = exposure >= 1.0 ? 1.0 : exposure;
            var (s0, c0) = System.Math.SinCos(K0X * x + K0Z * z + f.P0);
            var (s1, c1) = System.Math.SinCos(K1X * x + K1Z * z + f.P1);
            var (s2, c2) = System.Math.SinCos(K2X * x + K2Z * z + f.P2);
            var (s3, c3) = System.Math.SinCos(K3X * x + K3Z * z + f.P3);
            var (s4, c4) = System.Math.SinCos(K4X * x + K4Z * z + f.P4);
            var (s5, c5) = System.Math.SinCos(K5X * x + K5Z * z + f.P5);
            height = e * (f.A0 * s0 + f.A1 * s1 + f.A2 * s2 + f.A3 * s3 + f.A4 * s4 + f.A5 * s5);
            vy = -e * (f.A0 * W0 * c0 + f.A1 * W1 * c1 + f.A2 * W2 * c2 + f.A3 * W3 * c3 + f.A4 * W4 * c4 + f.A5 * W5 * c5);
        }

        /// <summary>
        /// Evaluates wave height and vertical orbital velocity on an n x n regular grid using exact angle-addition
        /// recurrence (18 SinCos calls total regardless of n, machine-epsilon identical to per-node SampleHeightVy),
        /// and also outputs the unscaled center orbital velocity at grid index (n/2, n/2) with zero extra trig calls.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void FillGrid(in WaveFrame f, double wx0, double wz0, double step, int n, double[] wH, double[] wVy, out double cVx, out double cVy, out double cVz)
        {
            int count = n * n;
            cVx = cVy = cVz = 0.0;
            if (!f.Active)
            {
                Array.Clear(wH, 0, count);
                Array.Clear(wVy, 0, count);
                return;
            }
            int mid = (n >> 1) * n + (n >> 1);
            double ux = 0, uy = 0, uz = 0;
            void AddTrain(double kx, double kz, double dx, double dz, double amp, double w, double pBase, bool first)
            {
                double aw = amp * w;
                var (sr, cr) = System.Math.SinCos(kx * wx0 + kz * wz0 + pBase);
                var (dsx, dcx) = System.Math.SinCos(kx * step);
                var (dsz, dcz) = System.Math.SinCos(kz * step);
                for (int gz = 0, gi = 0; gz < n; gz++)
                {
                    double s = sr, c = cr;
                    for (int gx = 0; gx < n; gx++, gi++)
                    {
                        if (first) { wH[gi] = amp * s; wVy[gi] = -aw * c; }
                        else { wH[gi] += amp * s; wVy[gi] -= aw * c; }
                        if (gi == mid) { ux += aw * dx * s; uy -= aw * c; uz += aw * dz * s; }
                        double ns = s * dcx + c * dsx;
                        c = c * dcx - s * dsx;
                        s = ns;
                    }
                    double nsr = sr * dcz + cr * dsz;
                    cr = cr * dcz - sr * dsz;
                    sr = nsr;
                }
            }
            AddTrain(K0X, K0Z, D0X, D0Z, f.A0, W0, f.P0, true);
            AddTrain(K1X, K1Z, D1X, D1Z, f.A1, W1, f.P1, false);
            AddTrain(K2X, K2Z, D2X, D2Z, f.A2, W2, f.P2, false);
            AddTrain(K3X, K3Z, D3X, D3Z, f.A3, W3, f.P3, false);
            AddTrain(K4X, K4Z, D4X, D4Z, f.A4, W4, f.P4, false);
            AddTrain(K5X, K5Z, D5X, D5Z, f.A5, W5, f.P5, false);
            cVx = ux; cVy = uy; cVz = uz;
        }

        /// <summary>Evaluates wave elevation (m above still surface) at world (x, z).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static double Height(in WaveFrame f, double x, double z, double exposure = 1.0)
        {
            if (!f.Active || exposure <= 1e-4) return 0.0;
            double e = System.Math.Clamp(exposure, 0.0, 1.0);
            return e * (
                f.A0 * System.Math.Sin(K0X * x + K0Z * z + f.P0) +
                f.A1 * System.Math.Sin(K1X * x + K1Z * z + f.P1) +
                f.A2 * System.Math.Sin(K2X * x + K2Z * z + f.P2) +
                f.A3 * System.Math.Sin(K3X * x + K3Z * z + f.P3) +
                f.A4 * System.Math.Sin(K4X * x + K4Z * z + f.P4) +
                f.A5 * System.Math.Sin(K5X * x + K5Z * z + f.P5));
        }

        /// <summary>
        /// Packs camera-relative 64-bit pre-folded wave parameters into 6 vec4 entries (24 floats) for GPU shaders:
        /// (kx, kz, amp, camPhase) so GLSL evaluates sin(kx * relX + kz * relZ + camPhase) at sub-millimeter precision even at X = 512,000.
        /// </summary>
        public static void FillGpuData(in WaveFrame f, double camX, double camZ, float[] dst24)
        {
            if (dst24 == null || dst24.Length < 24) return;
            if (!f.Active)
            {
                Array.Clear(dst24, 0, 24);
                return;
            }
            void Put(int idx, double kx, double kz, double amp, double pBase)
            {
                int o = idx * 4;
                dst24[o] = (float)kx;
                dst24[o + 1] = (float)kz;
                dst24[o + 2] = (float)amp;
                dst24[o + 3] = (float)FoldAngle(kx * camX + kz * camZ + pBase);
            }
            Put(0, K0X, K0Z, f.A0, f.P0);
            Put(1, K1X, K1Z, f.A1, f.P1);
            Put(2, K2X, K2Z, f.A2, f.P2);
            Put(3, K3X, K3Z, f.A3, f.P3);
            Put(4, K4X, K4Z, f.A4, f.P4);
            Put(5, K5X, K5Z, f.A5, f.P5);
        }

        /// <summary>Evaluates the exact GPU float32 wave formula from FillGpuData (for server/client parity checks).</summary>
        public static double EvalGpuParity(float[] gpu24, float relX, float relZ, float exposure)
        {
            if (gpu24 == null || gpu24.Length < 24 || exposure <= 1e-4f) return 0.0;
            float h = 0f;
            for (int i = 0; i < Count; i++)
            {
                int o = i * 4;
                float ph = gpu24[o] * relX + gpu24[o + 1] * relZ + gpu24[o + 3];
                h += gpu24[o + 2] * exposure * MathF.Sin(ph);
            }
            return h;
        }

        static readonly (int Dx, int Dz, double InvLen)[] Compass =
        {
            (1, 0, 1.0), (1, 1, 0.70710678), (0, 1, 1.0), (-1, 1, 0.70710678),
            (-1, 0, 1.0), (-1, -1, 0.70710678), (0, -1, 1.0), (1, -1, 0.70710678)
        };

        /// <summary>
        /// Computes local wave exposure in [0..1] using Land's O(1) bitset:
        /// 0 in caves/under roofs, shallow water, canals, and 4-block harbors (&lt;= 4 blocks deep), or immediately behind breakwaters/harbor walls;
        /// shoals smoothly across depths 5..6 (Smoothstep 4.0..6.5) to 1.0 in deep open ocean (&gt;= 7 blocks deep, &gt;= 30 blocks upwind fetch, &gt;= 12 blocks from shore).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static double Exposure(Land land, int wx, int surfaceY, int wz, double windDirX, double windDirZ)
        {
            if (land == null || surfaceY < 2) return 0.0;
            if (!land.Wet(wx, surfaceY, wz) || land.Solid(wx, surfaceY, wz)) return 0.0;

            // Caves, cisterns, and water directly under a solid roof stay calm.
            for (int y = surfaceY + 1; y <= surfaceY + 6; y++)
                if (land.Solid(wx, y, wz)) return 0.0;

            // Measure water depth (up to 7 blocks): shallow beaches, puddles, canals, and 4-block harbors stay flat;
            // coastal water (5..6) shoals smoothly into full ocean swells at depth >= 7.
            int depth = 1;
            for (int d = 1; d < 7 && surfaceY - d >= 0; d++)
            {
                if (!land.Wet(wx, surfaceY - d, wz) || land.Solid(wx, surfaceY - d, wz)) break;
                depth++;
            }
            if (depth <= 4) return 0.0;
            double depthFade = Smoothstep(4.0, 6.5, depth);

            // Cast 8 compass rays up to 32 blocks at 1-block resolution so thin 1-block stone breakwaters/jetties are never skipped.
            const int MaxDist = 32;
            bool hasWind = windDirX * windDirX + windDirZ * windDirZ > 0.25;
            double minClear = MaxDist;
            double upwindSum = 0.0, upwindWeight = 0.0;
            double meanSum = 0.0;

            for (int ri = 0; ri < 8; ri++)
            {
                var (dx, dz, invLen) = Compass[ri];
                int maxStep = invLen < 0.9 ? 23 : MaxDist;
                double clear = MaxDist;
                for (int step = 1; step <= maxStep; step += step < 12 ? 1 : 2)
                {
                    int state = land.SurfaceState(wx + dx * step, surfaceY, wz + dz * step);
                    if (state < 0)
                    {
                        // Do not treat unloaded distant chunks as solid walls; keep open-sea exposure seamless.
                        break;
                    }
                    if (state == 0)
                    {
                        double prev = step <= 12 ? step - 0.5 : step - 1.0;
                        clear = prev / invLen;
                        break;
                    }
                }
                if (clear > MaxDist) clear = MaxDist;
                if (clear < minClear) minClear = clear;
                meanSum += clear;
                if (hasWind)
                {
                    // Upwind direction is opposite wind vector (-windDirX, -windDirZ): breakwaters upwind block waves.
                    double dotUpwind = -(dx * invLen * windDirX + dz * invLen * windDirZ);
                    if (dotUpwind > 0.15)
                    {
                        double w = dotUpwind * dotUpwind;
                        upwindSum += clear * w;
                        upwindWeight += w;
                    }
                }
            }

            double shoreFade = Smoothstep(2.0, 12.0, minClear);
            double fetch = upwindWeight > 1e-4 ? upwindSum / upwindWeight : meanSum * 0.125;
            double fetchFade = Smoothstep(10.0, 30.0, fetch);
            return depthFade * shoreFade * fetchFade;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double Smoothstep(double edge0, double edge1, double x)
        {
            double t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }
    }
}
