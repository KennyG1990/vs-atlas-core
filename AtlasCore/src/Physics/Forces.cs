using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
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

        /// <summary>Height of the water surface over each column of the world near a body, plus hull-tight coarse wave evaluation (&lt;0.015 ms/ship).</summary>
        sealed class Sea
        {
            double[] top = System.Array.Empty<double>(); int x0, z0, wide, deep; readonly BlockPos p = new(0);
            // 3x3 exposure map covering only the body's own footprint [ex0..ex0+2*eh, ez0..ez0+2*eh] so nearby breakwaters never bleed across walls.
            readonly double[] exp3 = new double[9];
            double ex0, ez0, invExpStep;
            bool uniformExp;
            double uniformExpVal;
            // Hull-tight wave grid (3x3 small/medium hulls br <= 9, 5x5 large hulls br > 9) centered directly on body (bx, bz) each substep.
            int wn = 3, wnM2 = 1;
            double wx0, wz0, wInvStep = 0.25;
            readonly double[] wH = new double[25], wVy = new double[25];
            // Exact quadratic wave surface fit over 3x3 grid for small/medium open-ocean hulls (br <= 9),
            // and fast drag-plane quadratic fit for all uniform open-ocean hulls (including 5x5 large ships).
            double qBx, qBz, qH0, qHx, qHz, qHxx, qHzz, qHxz, qVy0, qVyx, qVyz;
            public bool FastQuad;
            public bool FastDragQuad;
            public double Low, High;
            /// <summary>No water anywhere near: nothing needs to be asked.</summary>
            public bool Dry;
            /// <summary>True when every column in the ship's sea footprint contains water (enables O(1) deep-panel &amp; deep-cell fast paths).</summary>
            public bool AllWet;
            /// <summary>True when every column in the footprint has the exact same still water level (skips Math.Floor + top[] lookups in open sea).</summary>
            public bool UniformSea;
            /// <summary>No water stands higher than this, and if it is an open sea everywhere, none lower.</summary>
            public double Most, Least;
            /// <summary>Wave-adjusted vertical bounds for broadphase culling this step.</summary>
            public double MostNow, LeastNow;
            /// <summary>True water surface Y above this body (scanning above High when deeply submerged), or NaN when dry.</summary>
            public double TrueSurfaceY = double.NaN;
            /// <summary>True only when the body center column is submerged above the local sea search ceiling hi.</summary>
            public bool DeepSubmerged;
            /// <summary>Local search ceiling threshold above which a wet column represents deep submergence.</summary>
            public double ScanCeil = double.PositiveInfinity;
            public double MaxExposure;
            public bool HasWaves;
            /// <summary>Wave orbital velocity at the ship's center in world space (used by Drag without per-panel matrix transforms).</summary>
            public V3 CenterWaveVel;

            public void Look(SubGridBody body, IBlockAccessor ba, Land land, bool wavesActive, bool refreshExposure, double windDirX, double windDirZ)
            {
                double r = body.BoundingRadius + 3; var at = body.Position; (Low, High) = (at.Y - r, at.Y + r);
                (x0, z0) = ((int)System.Math.Floor(at.X - r) - 1, (int)System.Math.Floor(at.Z - r) - 1); wide = (int)System.Math.Ceiling(2 * r) + 3; deep = wide; (Most, Least) = (double.NegativeInfinity, double.PositiveInfinity);
                HasWaves = false; AllWet = false; UniformSea = false; CenterWaveVel = default; TrueSurfaceY = double.NaN; DeepSubmerged = false; ScanCeil = double.PositiveInfinity;
                Dry = !land.Any(new V3(x0, Low - 1, z0), new V3(x0 + wide, High + 1, z0 + deep), true); if (Dry) { MaxExposure = 0; MostNow = Most; LeastNow = Least; return; }
                if (top.Length < wide * deep) top = new double[wide * deep];
                int hi = (int)System.Math.Floor(High) + 1, lo = (int)System.Math.Floor(Low) - 1;
                bool allWet = true;
                for (int z = 0, i = 0; z < deep; z++) for (int x = 0; x < wide; x++, i++)
                {
                    double t = double.NegativeInfinity; int y = land.Wettest(x0 + x, z0 + z, hi, lo);
                    if (y >= 0) { p.Set(x0 + x, y, z0 + z); var f = ba.GetBlock(p, BlockLayersAccess.Fluid); t = y + (y == hi ? 1.0 : (f?.LiquidLevel ?? 0) / 8.0); }
                    else allWet = false;
                    top[i] = t; Most = System.Math.Max(Most, t); Least = System.Math.Min(Least, t);
                }
                AllWet = allWet;
                UniformSea = allWet && (Most - Least) < 1e-6;
                MostNow = Most; LeastNow = Least;
                int bcx = (int)System.Math.Floor(at.X), bcz = (int)System.Math.Floor(at.Z);
                if (!double.IsNegativeInfinity(Most) && land.Wet(bcx, hi, bcz))
                {
                    DeepSubmerged = true;
                    ScanCeil = hi + 0.99;
                    int maxScan = System.Math.Min(ba.MapSizeY - 1, hi + 192);
                    int topY = hi;
                    for (int sy = hi + 1; sy <= maxScan; sy++)
                    {
                        p.Set(bcx, sy, bcz);
                        var fb = ba.GetBlock(p, BlockLayersAccess.Fluid);
                        if (fb != null && fb.Id != 0 && fb.IsLiquid()) topY = sy;
                        else break;
                    }
                    p.Set(bcx, topY, bcz);
                    var tf = ba.GetBlock(p, BlockLayersAccess.Fluid);
                    TrueSurfaceY = topY + (tf != null && tf.LiquidLevel > 0 ? tf.LiquidLevel / 8.0 : 1.0);
                }
                else if (!double.IsNegativeInfinity(Most))
                {
                    // Sample the water surface under the body's own center footprint (avoids adopting a nearby cliff waterfall 3 blocks away).
                    double coreSurf = double.NegativeInfinity;
                    int rad = System.Math.Max(1, (int)System.Math.Ceiling(body.BoundingRadius * 0.5));
                    int sx0 = System.Math.Max(x0, bcx - rad), sx1 = System.Math.Min(x0 + wide - 1, bcx + rad);
                    int sz0 = System.Math.Max(z0, bcz - rad), sz1 = System.Math.Min(z0 + deep - 1, bcz + rad);
                    for (int wz = sz0; wz <= sz1; wz++)
                        for (int wx = sx0; wx <= sx1; wx++)
                        {
                            double t = top[(wz - z0) * wide + (wx - x0)];
                            if (t > coreSurf) coreSurf = t;
                        }
                    TrueSurfaceY = double.IsNegativeInfinity(coreSurf) ? (allWet ? Least : double.NaN) : coreSurf;
                }
                if (!wavesActive) { MaxExposure = 0; return; }
                if (!refreshExposure) return;

                // Compact 3x3 exposure map bounded strictly to the ship's own hull radius so waves never bleed through a nearby breakwater wall.
                double eh = System.Math.Max(1.0, body.BoundingRadius);
                ex0 = at.X - eh; ez0 = at.Z - eh;
                invExpStep = 1.0 / eh;
                double maxExp = 0, minExp = 1.0;
                for (int gz = 0, gi = 0; gz < 3; gz++)
                {
                    int wz = System.Math.Clamp((int)System.Math.Floor(ez0 + gz * eh), z0, z0 + deep - 1);
                    int cz = wz - z0;
                    for (int gx = 0; gx < 3; gx++, gi++)
                    {
                        int wx = System.Math.Clamp((int)System.Math.Floor(ex0 + gx * eh), x0, x0 + wide - 1);
                        int cx = wx - x0;
                        double t = top[cz * wide + cx];
                        if (double.IsNegativeInfinity(t)) { exp3[gi] = 0; minExp = 0; continue; }
                        int sy = (int)System.Math.Floor(t - 0.05);
                        // Deeply submerged wreck (water continues above the search ceiling hi): zero surface wave exposure.
                        if (sy >= hi && land.Wet(wx, hi + 1, wz)) { exp3[gi] = 0; minExp = 0; continue; }
                        double e = Waves.Exposure(land, wx, sy, wz, windDirX, windDirZ);
                        exp3[gi] = e;
                        if (e > maxExp) maxExp = e;
                        if (e < minExp) minExp = e;
                    }
                }
                MaxExposure = maxExp;
                uniformExp = (maxExp - minExp) < 1e-4;
                uniformExpVal = maxExp;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            double SampleExp(double x, double z)
            {
                double fx = (x - ex0) * invExpStep;
                double fz = (z - ez0) * invExpStep;
                int gx0 = fx < 1.0 ? 0 : 1;
                int gz0 = fz < 1.0 ? 0 : 1;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * 3 + gx0;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                return omx * omz * exp3[i00] + tx * omz * exp3[i00 + 1] + omx * tz * exp3[i00 + 3] + tx * tz * exp3[i00 + 4];
            }

            public void UpdateWaves(in WaveFrame wf, double bx, double bz, double br)
            {
                if (Dry || !wf.Active || MaxExposure <= 1e-4)
                {
                    HasWaves = false;
                    FastQuad = false;
                    FastDragQuad = false;
                    CenterWaveVel = default;
                    MostNow = Most;
                    LeastNow = Least;
                    return;
                }
                HasWaves = true;
                // Hull-tight coarse grid: 3x3 (with exact C-inf quadratic surface) for hulls up to 18 blocks, 5x5 bilinear for larger ships.
                int n = br <= 9.0 ? 3 : 5;
                wn = n; wnM2 = n - 2;
                double half = System.Math.Max(1.0, br + 0.25);
                double step = (2.0 * half) / (n - 1);
                wx0 = bx - half;
                wz0 = bz - half;
                wInvStep = 1.0 / step;

                Waves.FillGrid(in wf, wx0, wz0, step, n, wH, wVy, out double cvx, out double cvy, out double cvz);

                int total = n * n;
                double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
                if (uniformExp)
                {
                    double e = uniformExpVal;
                    if (e < 0.9999)
                    {
                        for (int gi = 0; gi < total; gi++)
                        {
                            double h = wH[gi] * e;
                            wH[gi] = h; wVy[gi] *= e;
                            if (h < minH) minH = h;
                            if (h > maxH) maxH = h;
                        }
                    }
                    else
                    {
                        for (int gi = 0; gi < total; gi++)
                        {
                            double h = wH[gi];
                            if (h < minH) minH = h;
                            if (h > maxH) maxH = h;
                        }
                    }
                    CenterWaveVel = new V3(cvx * e, cvy * e, cvz * e);
                }
                else
                {
                    for (int gz = 0, gi = 0; gz < n; gz++)
                    {
                        double wz = wz0 + gz * step;
                        for (int gx = 0; gx < n; gx++, gi++)
                        {
                            double e = SampleExp(wx0 + gx * step, wz);
                            double h = wH[gi] * e;
                            wH[gi] = h; wVy[gi] *= e;
                            if (h < minH) minH = h;
                            if (h > maxH) maxH = h;
                        }
                    }
                    double ce = SampleExp(bx, bz);
                    CenterWaveVel = new V3(cvx * ce, cvy * ce, cvz * ce);
                }
                if (minH > maxH) { minH = 0; maxH = 0; }
                MostNow = Most + maxH + 0.05;
                LeastNow = Least + minH - 0.05;

                // Exact quadratic fit to center + 4 cardinal edges + corner twist: used for Float+Drag on br <= 9 (3x3),
                // and for Drag's binary wet/dry panel switch on large 5x5 hulls (Float keeps full 5x5 bilinear for multi-crest buoyancy).
                FastDragQuad = UniformSea;
                FastQuad = UniformSea && n == 3;
                if (FastDragQuad)
                {
                    qBx = bx; qBz = bz;
                    double invH = 1.0 / half, inv2H = 0.5 * invH, invH2 = invH * invH;
                    int cIdx = n == 3 ? 4 : 12;
                    int lIdx = n == 3 ? 3 : 10, rIdx = n == 3 ? 5 : 14;
                    int tIdx = n == 3 ? 1 : 2, bIdx = n == 3 ? 7 : 22;
                    int tlIdx = 0, trIdx = n - 1, blIdx = n * (n - 1), brIdx = n * n - 1;
                    double hc = wH[cIdx];
                    qH0 = Most + hc;
                    qHx = (wH[rIdx] - wH[lIdx]) * inv2H;
                    qHz = (wH[bIdx] - wH[tIdx]) * inv2H;
                    qHxx = (wH[rIdx] - 2.0 * hc + wH[lIdx]) * (0.5 * invH2);
                    qHzz = (wH[bIdx] - 2.0 * hc + wH[tIdx]) * (0.5 * invH2);
                    qHxz = (wH[brIdx] - wH[blIdx] - wH[trIdx] + wH[tlIdx]) * (0.25 * invH2);
                    if (FastQuad)
                    {
                        qVy0 = wVy[4];
                        qVyx = (wVy[5] - wVy[3]) * inv2H;
                        qVyz = (wVy[7] - wVy[1]) * inv2H;
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double QuadHeightAt(double x, double z)
            {
                double dx = x - qBx, dz = z - qBz;
                return qH0 + dx * (qHx + qHxx * dx + qHxz * dz) + dz * (qHz + qHzz * dz);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double QuadHeightRel(double dx, double dz) => qH0 + dx * (qHx + qHxx * dx + qHxz * dz) + dz * (qHz + qHzz * dz);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void GetDragQuad(double br, out double h0, out double hx, out double hz, out double hxx, out double hzz, out double hxz, out double curvPad)
            {
                h0 = qH0; hx = qHx; hz = qHz; hxx = qHxx; hzz = qHzz; hxz = qHxz;
                // Exact upper bound on |hxx*dx^2 + hzz*dz^2 + hxz*dx*dz| for dx^2 + dz^2 <= br^2 (AM-GM: |dx*dz| <= 0.5*(dx^2+dz^2)).
                curvPad = (System.Math.Max(System.Math.Abs(hxx), System.Math.Abs(hzz)) + 0.5 * System.Math.Abs(hxz)) * (br * br) + 1e-6;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double QuadPlaneRel(double dx, double dz, out double hx, out double hz, out double waveVy)
            {
                hx = qHx + 2.0 * qHxx * dx + qHxz * dz;
                hz = qHz + 2.0 * qHzz * dz + qHxz * dx;
                waveVy = qVy0 + qVyx * dx + qVyz * dz;
                return qH0 + dx * (qHx + qHxx * dx + qHxz * dz) + dz * (qHz + qHzz * dz);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double UniformPlaneAt(double x, double z, out double hx, out double hz, out double waveVy)
            {
                double fx = (x - wx0) * wInvStep, fz = (z - wz0) * wInvStep;
                int gx0 = (int)fx; if (gx0 < 0) gx0 = 0; else if (gx0 > wnM2) gx0 = wnM2;
                int gz0 = (int)fz; if (gz0 < 0) gz0 = 0; else if (gz0 > wnM2) gz0 = wnM2;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * wn + gx0, i10 = i00 + 1, i01 = i00 + wn, i11 = i01 + 1;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                double h00 = wH[i00], h10 = wH[i10], h01 = wH[i01], h11 = wH[i11];
                double h0 = omz * h00 + tz * h01, h1 = omz * h10 + tz * h11;
                hx = (h1 - h0) * wInvStep;
                hz = (omx * (h01 - h00) + tx * (h11 - h10)) * wInvStep;
                waveVy = omx * (omz * wVy[i00] + tz * wVy[i01]) + tx * (omz * wVy[i10] + tz * wVy[i11]);
                return Most + (omx * h0 + tx * h1);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double UniformWaveH(double x, double z)
            {
                double fx = (x - wx0) * wInvStep, fz = (z - wz0) * wInvStep;
                int gx0 = (int)fx; if (gx0 < 0) gx0 = 0; else if (gx0 > wnM2) gx0 = wnM2;
                int gz0 = (int)fz; if (gz0 < 0) gz0 = 0; else if (gz0 > wnM2) gz0 = wnM2;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * wn + gx0, i10 = i00 + 1, i01 = i00 + wn, i11 = i01 + 1;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                return Most + (omx * omz * wH[i00] + tx * omz * wH[i10] + omx * tz * wH[i01] + tx * tz * wH[i11]);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double UniformAtWithVy(double x, double z, out double waveVy)
            {
                double fx = (x - wx0) * wInvStep, fz = (z - wz0) * wInvStep;
                int gx0 = (int)fx; if (gx0 < 0) gx0 = 0; else if (gx0 > wnM2) gx0 = wnM2;
                int gz0 = (int)fz; if (gz0 < 0) gz0 = 0; else if (gz0 > wnM2) gz0 = wnM2;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * wn + gx0, i10 = i00 + 1, i01 = i00 + wn, i11 = i01 + 1;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                double w00 = omx * omz, w10 = tx * omz, w01 = omx * tz, w11 = tx * tz;
                waveVy = w00 * wVy[i00] + w10 * wVy[i10] + w01 * wVy[i01] + w11 * wVy[i11];
                return Most + (w00 * wH[i00] + w10 * wH[i10] + w01 * wH[i01] + w11 * wH[i11]);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double At(double x, double z)
            {
                if (Dry) return double.NegativeInfinity;
                if (UniformSea) return HasWaves ? Most + SampleWaveH(x, z) : Most;
                int a = (int)System.Math.Floor(x) - x0, b = (int)System.Math.Floor(z) - z0;
                if ((uint)a >= (uint)wide || (uint)b >= (uint)deep) return double.NegativeInfinity;
                double still = top[b * wide + a];
                if (!HasWaves || double.IsNegativeInfinity(still)) return still;
                return still + SampleWaveH(x, z);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double AtWithVy(double x, double z, out double waveVy)
            {
                waveVy = 0;
                if (Dry) return double.NegativeInfinity;
                double still;
                if (UniformSea)
                {
                    still = Most;
                    if (!HasWaves) return still;
                }
                else
                {
                    int a = (int)System.Math.Floor(x) - x0, b = (int)System.Math.Floor(z) - z0;
                    if ((uint)a >= (uint)wide || (uint)b >= (uint)deep) return double.NegativeInfinity;
                    still = top[b * wide + a];
                    if (!HasWaves || double.IsNegativeInfinity(still)) return still;
                }
                double fx = (x - wx0) * wInvStep, fz = (z - wz0) * wInvStep;
                int gx0 = (int)fx; if (gx0 < 0) gx0 = 0; else if (gx0 > wnM2) gx0 = wnM2;
                int gz0 = (int)fz; if (gz0 < 0) gz0 = 0; else if (gz0 > wnM2) gz0 = wnM2;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * wn + gx0, i10 = i00 + 1, i01 = i00 + wn, i11 = i01 + 1;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                double w00 = omx * omz, w10 = tx * omz, w01 = omx * tz, w11 = tx * tz;
                waveVy = w00 * wVy[i00] + w10 * wVy[i10] + w01 * wVy[i01] + w11 * wVy[i11];
                return still + (w00 * wH[i00] + w10 * wH[i10] + w01 * wH[i01] + w11 * wH[i11]);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            double SampleWaveH(double x, double z)
            {
                double fx = (x - wx0) * wInvStep, fz = (z - wz0) * wInvStep;
                int gx0 = (int)fx; if (gx0 < 0) gx0 = 0; else if (gx0 > wnM2) gx0 = wnM2;
                int gz0 = (int)fz; if (gz0 < 0) gz0 = 0; else if (gz0 > wnM2) gz0 = wnM2;
                double tx = fx - gx0; if (tx < 0) tx = 0; else if (tx > 1) tx = 1;
                double tz = fz - gz0; if (tz < 0) tz = 0; else if (tz > 1) tz = 1;
                int i00 = gz0 * wn + gx0, i10 = i00 + 1, i01 = i00 + wn, i11 = i01 + 1;
                double omx = 1.0 - tx, omz = 1.0 - tz;
                return omx * omz * wH[i00] + tx * omz * wH[i10] + omx * tz * wH[i01] + tx * tz * wH[i11];
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SubGridBody, SeaCache> seas = new();
        static int nextSeaSlot;
        sealed class SeaCache
        {
            public readonly Sea Sea = new();
            public readonly int Slot = System.Threading.Interlocked.Increment(ref nextSeaSlot) & 7;
            public double Age = 99, ExpAge = 99;
            public Vec3d Where;
            public double WindDirX, WindDirZ;
            public bool WavesLooked;
        }

        public static void Weather(SubGridBody body, IWorldAccessor world, double dt)
        {
            // The game knows the air by whole blocks and seconds. A balloon would jerk at every such step, so the air around a body changes within seconds.
            if (!double.IsNaN(body.ClimateCelsius))
            {
                body.FeltCelsius += (body.ClimateCelsius - body.FeltCelsius) * System.Math.Min(1, dt / 4);
                body.OutsideCelsius = Air.Outside(body.FeltCelsius, body.Position.Y, world.BlockAccessor.MapSizeY);
                body.Here = body.Here.Towards(body.HereNext, dt);
            }
            if ((body.WeatherAge += dt) < 1.0) return;
            body.WeatherAge = 0;
            var at = new BlockPos((int)body.Position.X, (int)System.Math.Clamp(body.Position.Y, 1, world.BlockAccessor.MapSizeY - 1), (int)body.Position.Z, 0);
            double climate = 15;
            try { climate = world.BlockAccessor.GetClimateAt(at, EnumGetClimateMode.NowValues)?.Temperature ?? 15; } catch { }
            body.HereNext = AtlasCore.Api.AtlasAir.At(world, body.Position);
            if (double.IsNaN(body.ClimateCelsius)) { body.OutsideCelsius = Air.Outside(body.FeltCelsius = climate, body.Position.Y, world.BlockAccessor.MapSizeY); body.Here = body.HereNext; }
            body.ClimateCelsius = climate;
            body.AirDensity = Air.Density(climate, body.Position.Y - world.SeaLevel, body.Here);
            var w = world.BlockAccessor.GetWindSpeedAt(body.Position);
            body.Wind = new Vec3d(w.X * Air.StiffWind, w.Y * Air.StiffWind, w.Z * Air.StiffWind);          // in the game itself the air neither rises nor sinks, a weather mod lets it
        }

        public static void Apply(SubGridBody body, IWorldAccessor world, Land land, IEnumerable<IBuoyancyField> fields, in WaveFrame waveFrame, double dt)
        {
            Weather(body, world, dt);
            body.AddAmbientForce(new Vec3d(0, -body.Mass * G, 0), body.Along > 0 ? body.LocalToWorld(body.WeightAt) : null);
            foreach (var bag in body.Map.Bags)
            {
                // Every tick: a block set down aboard makes a new bag, and that one must not take the air outside for colder than it is.
                (bag.Outside, bag.AboveSea, bag.Here) = (body.OutsideCelsius, body.Position.Y - world.SeaLevel, body.Here);
                if (double.IsNaN(bag.Celsius)) bag.Celsius = bag.Outside;
                bag.Cool(dt);
                if (bag.LiftKg > 0) body.AddAmbientForce(new Vec3d(0, bag.LiftKg * G, 0), body.LocalToWorld(bag.LocalCentre));
            }

            // Water changes slowly, so it is looked at a few times a second (staggered per ship to avoid synchronized fleet spikes),
            // and wave exposure is refreshed on movement, wind turn, or every 1.2 s.
            var cache = seas.GetOrCreateValue(body); var sea = cache.Sea;
            double windDot = cache.WindDirX * waveFrame.WindDirX + cache.WindDirZ * waveFrame.WindDirZ;
            bool moved = cache.Where == null || cache.Where.HorizontalSquareDistanceTo(body.Position) > 4 || body.Position.Y - body.BoundingRadius < sea.Low - .5 || body.Position.Y + body.BoundingRadius > sea.High + .5;
            bool needWaveLook = waveFrame.Active && (!cache.WavesLooked || windDot < 0.85);
            cache.Age += dt; cache.ExpAge += dt;
            if (cache.Age > 0.4 || needWaveLook || moved)
            {
                bool firstLook = cache.Where == null;
                bool refreshExp = waveFrame.Active && (needWaveLook || moved || cache.ExpAge >= 2.4);
                sea.Look(body, world.BlockAccessor, land, waveFrame.Active, refreshExp, waveFrame.WindDirX, waveFrame.WindDirZ);
                // Deterministic round-robin stagger across 8 ticks (and 2.4 s exposure slots) so ships never clump on Sea.Look.
                double phaseOffset = cache.Slot * 0.05;
                cache.Age = (firstLook || needWaveLook) ? phaseOffset : 0;
                if (refreshExp) cache.ExpAge = (firstLook || needWaveLook) ? (phaseOffset * 6.0) : 0;
                (cache.Where, cache.WindDirX, cache.WindDirZ, cache.WavesLooked) = (body.Position.Clone(), waveFrame.WindDirX, waveFrame.WindDirZ, waveFrame.Active);
            }
            sea.UpdateWaves(in waveFrame, body.Position.X, body.Position.Z, body.BoundingRadius);
            body.WaterSurfaceY = sea.Dry ? double.NaN : sea.TrueSurfaceY;
            body.SubmersionDepth = double.IsFinite(body.WaterSurfaceY) ? System.Math.Max(0.0, body.WaterSurfaceY - body.Position.Y) : 0.0;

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
            {
                bool hasWaves = sea.HasWaves, allWet = sea.AllWet, fastQuad = sea.FastQuad, uniformSea = sea.UniformSea;
                double mostNow = sea.MostNow, leastNow = sea.LeastNow;
                // Project (w x r).Y and world-down into body-local space once per ship; accumulate local buoyancy moment
                // and rotate once at the end (exact linearity: sum(lift * R*(c-com)) == R * sum(lift * (c-com))).
                V3 aL = turn.In(new V3(w.Z, 0, -w.X));
                V3 upNegL = turn.In(new V3(0, -1, 0));
                double lmx = 0, lmy = 0, lmz = 0;
                // What the ripples take is added up on its own: the area at the surface, its speed, and how that turns the body, in its own frame and in that of the world.
                double area = 0, slow = 0, smx = 0, smy = 0, smz = 0, stx = 0, stz = 0;
                var wets = map.Wets;
                foreach (var b in map.Bulks)
                {
                    var mid = turn.Out(b.Mid - com); var roomV = turn.Room(b.Half); double room = roomV.Y;
                    if (at.Y + mid.Y - room >= mostNow) continue;
                    if (at.Y + mid.Y + room <= leastNow)
                    {
                        double lift = Air.Water * b.Fill * G; under += b.Fill; fy += lift;
                        lmx += (b.Centre.X - com.X) * lift; lmy += (b.Centre.Y - com.Y) * lift; lmz += (b.Centre.Z - com.Z) * lift;
                        continue;
                    }
                    if (uniformSea)
                    {
                        double d0, bVy;
                        V3 nL;
                        if (hasWaves)
                        {
                            // Exact tangent wave plane + orbital velocity at each 4x4x4 Bulk center (1 lookup per Bulk),
                            // transformed into body-local coordinates once per Bulk (zero turn.Out calls inside the slice loop).
                            double bH0 = fastQuad
                                ? sea.QuadPlaneRel(mid.X, mid.Z, out double bHx, out double bHz, out bVy)
                                : sea.UniformPlaneAt(at.X + mid.X, at.Z + mid.Z, out bHx, out bHz, out bVy);
                            double bPad = System.Math.Abs(bHx) * roomV.X + System.Math.Abs(bHz) * roomV.Z + 0.08;
                            if (at.Y + mid.Y - room >= bH0 + bPad) continue;
                            if (at.Y + mid.Y + room <= bH0 - bPad)
                            {
                                double lift = Air.Water * b.Fill * G; under += b.Fill; fy += lift;
                                lmx += (b.Centre.X - com.X) * lift; lmy += (b.Centre.Y - com.Y) * lift; lmz += (b.Centre.Z - com.Z) * lift;
                                continue;
                            }
                            nL = turn.In(new V3(bHx, -1.0, bHz));
                            d0 = bH0 - bHx * mid.X - bHz * mid.Z - at.Y;
                        }
                        else
                        {
                            nL = upNegL;
                            d0 = mostNow - at.Y;
                            bVy = 0;
                        }
                        double nx = nL.X, ny = nL.Y, nz = nL.Z;
                        double d0c = d0 - (nx * com.X + ny * com.Y + nz * com.Z);
                        for (int i = b.From; i < b.End; i++)
                        {
                            var c = wets[i];
                            double depth = d0c + nx * c.AtX + ny * c.AtY + nz * c.AtZ;
                            double half = c.Half;
                            if (depth <= -half) continue;
                            double dx = c.AtX - com.X, dy = c.AtY - com.Y, dz = c.AtZ - com.Z;
                            double cube, lift;
                            if (depth >= half)
                            {
                                cube = c.Fill;
                                lift = Air.Water * cube * G;
                            }
                            else
                            {
                                double inv2h = 0.5 / half;
                                double part = (depth + half) * inv2h;
                                cube = part * c.Fill;
                                lift = Air.Water * cube * G;
                                double open = System.Math.Min(1, c.Fill * inv2h), takes = open * ((v.Y + aL.X * dx + aL.Y * dy + aL.Z * dz) - bVy);
                                area += open; slow += takes; smx += dx * takes; smy += dy * takes; smz += dz * takes;
                            }
                            under += cube; fy += lift; lmx += dx * lift; lmy += dy * lift; lmz += dz * lift;
                        }
                        continue;
                    }
                    for (int i = b.From; i < b.End; i++)
                    {
                        var c = wets[i]; var r = turn.Out(c.AtX - com.X, c.AtY - com.Y, c.AtZ - com.Z);
                        double wy = at.Y + r.Y;
                        if (wy - c.Half >= mostNow) continue;
                        double part, waveVy = 0;
                        if (allWet && wy + c.Half <= leastNow) part = 1.0;
                        else
                        {
                            double surf = sea.AtWithVy(at.X + r.X, at.Z + r.Z, out waveVy);
                            part = System.Math.Clamp(surf - (wy - c.Half), 0, 2 * c.Half) / (2 * c.Half);
                            if (part <= 0) continue;
                        }
                        double cube = part * c.Fill, lift = Air.Water * cube * G;
                        // A hull that bobs relative to the wave surface makes radiating ripples that carry the energy off.
                        if (part < 1) { double open = System.Math.Min(1, c.Fill / (2 * c.Half)), takes = open * ((v.Y + w.Z * r.X - w.X * r.Z) - waveVy); area += open; slow += takes; stx -= r.Z * takes; stz += r.X * takes; }
                        under += cube; fy += lift; tx -= r.Z * lift; tz += r.X * lift;
                    }
                }
                if (area > 0)
                {
                    // The force holds for a whole step. On a hull of a few kilograms it would take more than the speed there is, and throw it out of still water. So it takes half of that at the most: from 33 kg on a square block on it is what it always was.
                    double ripples = System.Math.Min(1300.0, body.Moves / (2 * area * dt));
                    fy -= ripples * slow; lmx -= ripples * smx; lmy -= ripples * smy; lmz -= ripples * smz; tx -= ripples * stx; tz -= ripples * stz;
                }
                if (lmx != 0 || lmy != 0 || lmz != 0)
                {
                    var wm = turn.Out(lmx, lmy, lmz);
                    tx -= wm.Z; tz += wm.X;
                }
            }
            foreach (var b in map.Basins)
            {
                double had = b.Water, over = 0;               // how far the sea stands above the lowest point of the rim
                double deepSurf = sea.DeepSubmerged && double.IsFinite(body.WaterSurfaceY) ? body.WaterSurfaceY : double.NegativeInfinity;
                double SurfAt(double wx, double wz)
                {
                    double col = sea.At(wx, wz);
                    return sea.DeepSubmerged && col >= sea.ScanCeil && deepSurf > col ? deepSurf : col;
                }
                if (b.Rim is { } r && !sea.Dry)
                {
                    if (!sea.HasWaves)
                    {
                        var p = at + turn.Out(r.X + .5 - com.X, r.Y + b.Rise - com.Y, r.Z + .5 - com.Z);
                        over = SurfAt(p.X, p.Z) - p.Y;
                    }
                    else
                    {
                        var pts = b.WaveRim ??= BuildWaveRim(body, b, r);
                        for (int ri = 0; ri < pts.Length; ri++)
                        {
                            var q = pts[ri];
                            var p = at + turn.Out(q.X - com.X, q.Y - com.Y, q.Z - com.Z);
                            double o = SurfAt(p.X, p.Z) - p.Y;
                            if (o > over) over = o;
                        }
                    }
                }
                if (over > 0) b.Water = System.Math.Min(b.Volume, b.Water + 1.7 * System.Math.Pow(over, 1.5) * dt);      // flow over a weir one block wide
                else if (!b.IsTank && !Leak(b)) b.Water = System.Math.Max(0, b.Water - 0.05 * dt);                    // the crew bails non-tank hulls
                bool Leak(Basin b)
                {
                    if (b.Leaks.Count == 0 && b.DynamicLeaks.Count == 0) return false;
                    bool runs = false;
                    double inside = b.Water > 0 ? b.Level : double.MinValue;
                    void Flow(List<(V3 At, double Area)> holes)
                    {
                        for (int hi = 0; hi < holes.Count; hi++)
                        {
                            var (hole, area) = holes[hi];
                            // What stands above the hole on either side pushes through it, as out of a barrel.
                            var p = at + turn.Out(hole - com); double surf = sea.Dry ? double.NegativeInfinity : SurfAt(p.X, p.Z);
                            double outsideHead = (sea.Dry || double.IsNegativeInfinity(surf)) ? 0 : System.Math.Max(0, surf - p.Y);
                            // For orifices in a 1-block-thick bottom slab below b.Floor, interior back-pressure is the interior fluid depth above b.Floor (not counting solid floor thickness as fluid); for side openings at or above b.Floor, use hole.Y directly.
                            double insideRefY = System.Math.Max(hole.Y, b.Floor);
                            double insideHead = b.Water > 0 ? System.Math.Max(0, inside - insideRefY) : 0;
                            double head = outsideHead - insideHead;
                            if (System.Math.Abs(head) < .002) { runs |= b.Water > 0; continue; }
                            b.Water = System.Math.Clamp(b.Water + System.Math.Sign(head) * .6 * area * System.Math.Sqrt(2 * G * System.Math.Abs(head)) * dt, 0, b.Volume);
                            runs |= head > 0;
                        }
                    }
                    if (b.Leaks.Count > 0) Flow(b.Leaks);
                    if (b.DynamicLeaks.Count > 0) Flow(b.DynamicLeaks);
                    return runs;
                }
                if (System.Math.Abs(b.Water - had) > 1e-5 * dt) body.Wake();          // while water comes or goes it does not lie still, however still it lies
                if (b.Water > 0)
                {
                    var q = turn.Out(b.Centre.X - com.X, (b.Floor + b.Level) * .5 - com.Y, b.Centre.Z - com.Z); double weight = -Air.Water * b.Water * G;
                    fy += weight; tx -= q.Z * weight; tz += q.X * weight;
                }
            }
            if (body.Floods(dt)) body.Wake();
            body.AddAmbientForce(new Vec3d(0, fy, 0)); body.AccumulatedTorque.Add(tx, 0, tz);
            return under;
        }

        static V3[] BuildWaveRim(SubGridBody body, Basin b, (int X, int Y, int Z) r)
        {
            double rimY = r.Y + b.Rise;
            var list = new List<V3>(5) { new V3(r.X + 0.5, rimY, r.Z + 0.5) };
            // Find the 4 horizontal extremes of genuinely open rim spill cells (no solid roof/overhead at any y >= r.Y,
            // AND at least one horizontal neighbor at y = r.Y open to exterior water outside a low gunwale wall)
            // so enclosed cabins and high bow bulwarks NEVER flood through solid hull walls.
            int maxSolidY = r.Y;
            foreach (var s in body.Solids()) if (s.Y > maxSolidY) maxSolidY = s.Y;

            bool OpenOverhead(int cx, int cz)
            {
                for (int y = r.Y; y <= maxSolidY; y++)
                    if (body.HasCell(cx, y, cz)) return false;
                return true;
            }
            bool HasOpenGunwaleAtRim(int cx, int cy, int cz)
            {
                if (!OpenOverhead(cx, cz)) return false;
                // A cell borders a genuine overtopping gunwale at r.Y when a horizontal neighbor is open at r.Y
                // and is either a wall top ending below r.Y (HasCell at r.Y - 1) or outside the basin (not inside b).
                ReadOnlySpan<(int Dx, int Dz)> dirs = stackalloc (int, int)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dirs[d].Dx, nz = cz + dirs[d].Dz;
                    if (body.HasCell(nx, r.Y, nz)) continue;
                    if (body.Map.BasinAt(nx, cy, nz) == b) continue;
                    if (!OpenOverhead(nx, nz)) continue;
                    return true;
                }
                return false;
            }

            bool any = false;
            (int X, int Z) minX = default, maxX = default, minZ = default, maxZ = default;
            int topY = int.MinValue;
            foreach (var c in b.Cells) if (c.Y > topY) topY = c.Y;
            if (topY != int.MinValue && topY <= r.Y)
            {
                foreach (var c in b.Cells)
                {
                    if (c.Y != topY || !HasOpenGunwaleAtRim(c.X, c.Y, c.Z)) continue;
                    if (!any) { minX = maxX = minZ = maxZ = (c.X, c.Z); any = true; continue; }
                    if (c.X < minX.X) minX = (c.X, c.Z);
                    if (c.X > maxX.X) maxX = (c.X, c.Z);
                    if (c.Z < minZ.Z) minZ = (c.X, c.Z);
                    if (c.Z > maxZ.Z) maxZ = (c.X, c.Z);
                }
                if (any)
                {
                    void AddUnique((int X, int Z) pt)
                    {
                        var v = new V3(pt.X + 0.5, rimY, pt.Z + 0.5);
                        for (int i = 0; i < list.Count; i++)
                            if (System.Math.Abs(list[i].X - v.X) < 0.1 && System.Math.Abs(list[i].Z - v.Z) < 0.1) return;
                        list.Add(v);
                    }
                    AddUnique(minX); AddUnique(maxX); AddUnique(minZ); AddUnique(maxZ);
                }
            }
            return list.ToArray();
        }

        /// <summary>Pressure and friction on every side that meets water or wind. A flat side is pushed hard, a sloped one sheds the flow:
        /// a single block gets a drag coefficient of 1.1, a ball 0.24 and a rounded balloon end-on 0.13, close to real tables for this size and speed.</summary>
        static void Drag(SubGridBody body, Sea sea, double dt)
        {
            var turn = body.Turn; var map = body.Map; V3 force = default, torque = default, com = Rope.Of(body.LocalCenterOfMass), at = Rope.Of(body.Position);
            V3 v = turn.In(Rope.Of(body.LinearVelocity)), w = turn.In(Rope.Of(body.AngularVelocity)), wind = turn.In(Rope.Of(body.Wind));
            if (body.SubmergedBlocks > 0)
            {
                bool hasWaves = sea.HasWaves, allWet = sea.AllWet, fastDragQuad = sea.FastDragQuad, uniformWaved = hasWaves && sea.UniformSea;
                double mostNow = sea.MostNow, leastNow = sea.LeastNow;
                V3 waveVelLocal = hasWaves ? turn.In(sea.CenterWaveVel) : default;
                V3 rxL = turn.In(new V3(1, 0, 0)), ryL = turn.In(new V3(0, 1, 0)), rzL = turn.In(new V3(0, 0, 1));
                V3 dragWaveN = default;
                double dragWaveD0 = 0, dHxx = 0, dHzz = 0, dHxz = 0, dCurvPad = 0;
                if (fastDragQuad)
                {
                    sea.GetDragQuad(body.BoundingRadius, out double dH0, out double dHx, out double dHz, out dHxx, out dHzz, out dHxz, out dCurvPad);
                    dragWaveN = turn.In(new V3(dHx, -1.0, dHz));
                    dragWaveD0 = dH0 - at.Y;
                }
                foreach (var s in map.Panels)
                {
                    double rx = s.X - com.X, ry = s.Y - com.Y, rz = s.Z - com.Z, rho = body.AirDensity, cf = .006;
                    double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                    bool inWater;
                    if (fastDragQuad)
                    {
                        double d = dragWaveD0 + dragWaveN.X * rx + dragWaveN.Y * ry + dragWaveN.Z * rz;
                        if (d > dCurvPad) inWater = true;
                        else if (d <= -dCurvPad) inWater = false;
                        else
                        {
                            double dx = rxL.X * rx + rxL.Y * ry + rxL.Z * rz;
                            double dz = rzL.X * rx + rzL.Y * ry + rzL.Z * rz;
                            inWater = (d + dHxx * dx * dx + dHzz * dz * dz + dHxz * dx * dz) > 0;
                        }
                    }
                    else
                    {
                        double py = at.Y + ryL.X * rx + ryL.Y * ry + ryL.Z * rz;
                        inWater = false;
                        if (py < mostNow)
                        {
                            if (allWet && py <= leastNow) inWater = true;
                            else
                            {
                                double px = at.X + rxL.X * rx + rxL.Y * ry + rxL.Z * rz;
                                double pz = at.Z + rzL.X * rx + rzL.Y * ry + rzL.Z * rz;
                                inWater = (uniformWaved ? sea.UniformWaveH(px, pz) : sea.At(px, pz)) > py;
                            }
                        }
                    }
                    if (inWater)
                    {
                        rho = Air.Water; cf = .004;
                        if (hasWaves) { ux -= waveVelLocal.X; uy -= waveVelLocal.Y; uz -= waveVelLocal.Z; }
                    }
                    else { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
                    double speed = System.Math.Sqrt(ux * ux + uy * uy + uz * uz);
                    if (speed < 1e-6) continue;
                    // Air and water are never quite still: half a block per second of eddies keeps small swings from going on for ever.
                    double q = .5 * rho * speed * (speed + .5), n = (ux * s.Nx + uy * s.Ny + uz * s.Nz) / speed;
                    double n2 = n * n, press = -q * .55 * n * n2 * n2 * n2 * s.Area, rub = -q * cf * s.Area / speed;
                    var f = new V3(press * s.Nx + rub * ux, press * s.Ny + rub * uy, press * s.Nz + rub * uz); force += f; torque += new V3(rx, ry, rz).Cross(f);
                }
                for (int i = 0; i < map.SlimCount; i++)              // masts, ropes, rails and wheels
                {
                    double rx = map.Slim[0][i] - com.X, ry = map.Slim[1][i] - com.Y, rz = map.Slim[2][i] - com.Z;
                    bool inWater;
                    if (fastDragQuad)
                    {
                        double d = dragWaveD0 + dragWaveN.X * rx + dragWaveN.Y * ry + dragWaveN.Z * rz;
                        if (d > dCurvPad) inWater = true;
                        else if (d <= -dCurvPad) inWater = false;
                        else
                        {
                            double dx = rxL.X * rx + rxL.Y * ry + rxL.Z * rz;
                            double dz = rzL.X * rx + rzL.Y * ry + rzL.Z * rz;
                            inWater = (d + dHxx * dx * dx + dHzz * dz * dz + dHxz * dx * dz) > 0;
                        }
                    }
                    else
                    {
                        double py = at.Y + ryL.X * rx + ryL.Y * ry + ryL.Z * rz;
                        inWater = false;
                        if (py < mostNow)
                        {
                            if (allWet && py <= leastNow) inWater = true;
                            else
                            {
                                double px = at.X + rxL.X * rx + rxL.Y * ry + rxL.Z * rz;
                                double pz = at.Z + rzL.X * rx + rzL.Y * ry + rzL.Z * rz;
                                inWater = (uniformWaved ? sea.UniformWaveH(px, pz) : sea.At(px, pz)) > py;
                            }
                        }
                    }
                    double ux = v.X + w.Y * rz - w.Z * ry, uy = v.Y + w.Z * rx - w.X * rz, uz = v.Z + w.X * ry - w.Y * rx;
                    if (inWater)
                    {
                        if (hasWaves) { ux -= waveVelLocal.X; uy -= waveVelLocal.Y; uz -= waveVelLocal.Z; }
                    }
                    else { ux -= wind.X; uy -= wind.Y; uz -= wind.Z; }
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
            if (!body.Slung || body.Grounded || body.SubmergedBlocks > 0 || body.IsAnchored || body.Map.Bags.Exists(b => b.Volume > 0) || body.Map.Hull != null || body.Tags.ContainsKey("horizonshulls.bow"))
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
        internal static void Airflow(HullMap map, V3 flow, V3 w, V3 com, double rho, ref V3 force, ref V3 torque)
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
