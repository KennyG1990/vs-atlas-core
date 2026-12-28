using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace AtlasCore.Physics
{
    using Math = System.Math;
    /// <summary>Selectable hull bottom profile for ship planking blocks.</summary>
    public enum HullProfile : byte
    {
        None = 0,
        Curved = 1,
        Vee = 2,
        Flat = 3
    }

    /// <summary>
    /// Hull-wide, size-aware bottom shaper (inverted-roof / medial-axis keel surface) shared by Atlas Core physics
    /// (buoyancy &amp; drag) and client hull meshing. Computes an exact 2D Euclidean distance field from the hull's
    /// true exterior perimeter inward to the keel spine so arbitrary footprints (rectangles, tapered bows, rounded sterns,
    /// hollow holds, embedded floor blocks, stepped keels, and L-notches) slope smoothly across multiple blocks while
    /// keeping top decks flat and walkable.
    /// </summary>
    public sealed class HullShape
    {
        readonly int x0, z0, nx, nz;          // column grid bounds (size nx x nz)
        readonly bool[] hasCol;
        readonly int[] colMinY, colBottomTopY;
        readonly HullProfile[] colProfile;
        readonly bool[] colHasBot, colUseHull;
        readonly float[] colB00, colB10, colB01, colB11;   // per-column corner heights (bit-exact across equal-base neighbors, >= colMinY)

        public int MinX => x0;
        public int MinZ => z0;
        public int SizeX => nx;
        public int SizeZ => nz;
        /// <summary>Order-independent hash of all planking cells &amp; profiles so meshers only redraw when hull geometry changes.</summary>
        public ulong FootprintHash { get; }
        public double MaxHalfBeam { get; private set; }
        public double MaxRise { get; private set; }

        public static HullProfile ProfileOf(Block b)
        {
            string s = b?.Attributes?["atlasHullShape"].AsString();
            if (string.IsNullOrEmpty(s)) return HullProfile.None;
            return s switch
            {
                "curved" => HullProfile.Curved,
                "vee" => HullProfile.Vee,
                "flat" => HullProfile.Flat,
                _ => HullProfile.None
            };
        }

        HullShape(int x0, int z0, int nx, int nz, ulong footprintHash)
        {
            (this.x0, this.z0, this.nx, this.nz, FootprintHash) = (x0, z0, nx, nz, footprintHash);
            int nc = nx * nz;
            hasCol = new bool[nc];
            colMinY = new int[nc];
            colBottomTopY = new int[nc];
            colProfile = new HullProfile[nc];
            colHasBot = new bool[nc];
            colUseHull = new bool[nc];
            colB00 = new float[nc];
            colB10 = new float[nc];
            colB01 = new float[nc];
            colB11 = new float[nc];
            Array.Fill(colMinY, int.MaxValue);
        }

        int CI(int lx, int lz) => lz * nx + lx;

        static ulong MixCell(int x, int y, int z, HullProfile p)
        {
            ulong h = (ulong)(uint)x * 0x9E3779B185EBCA87UL
                    ^ (ulong)(uint)y * 0xC2B2AE3D27D4EB4FUL
                    ^ (ulong)(uint)z * 0x165667B19E3779F9UL
                    ^ (ulong)(byte)p * 0x85EBCA77C2B2AE63UL;
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            return h;
        }

        /// <summary>Builds a HullShape from all hull planking cells. Returns null if fewer than 4 hull columns exist.</summary>
        public static HullShape Build(IReadOnlyList<(int X, int Y, int Z, HullProfile Profile)> cells)
        {
            if (cells == null || cells.Count < 4) return null;
            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
            int count = 0;
            ulong hashSum = 0, hashXor = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (c.Profile == HullProfile.None) continue;
                count++;
                if (c.X < minX) minX = c.X; if (c.X > maxX) maxX = c.X;
                if (c.Z < minZ) minZ = c.Z; if (c.Z > maxZ) maxZ = c.Z;
                ulong mh = MixCell(c.X, c.Y, c.Z, c.Profile);
                hashSum += mh;
                hashXor ^= mh;
            }
            if (count < 4) return null;

            int nx = maxX - minX + 1, nz = maxZ - minZ + 1;
            if (nx > 256 || nz > 256) return null;
            ulong footprintHash = hashSum ^ (hashXor * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)count << 32);
            var shape = new HullShape(minX, minZ, nx, nz, footprintHash);

            // Track vertical occupancy per column so hollow holds (floor at y=0, roof at y=4) and detached cabin roofs
            // keep an exact contiguous bottom hull shell height (matching unlaunched and launched hulls).
            var colYs = new Dictionary<int, List<int>>(count / 2 + 4);
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (c.Profile == HullProfile.None) continue;
                int lx = c.X - minX, lz = c.Z - minZ, ci = shape.CI(lx, lz);
                shape.hasCol[ci] = true;
                if (c.Y < shape.colMinY[ci]) { shape.colMinY[ci] = c.Y; shape.colProfile[ci] = c.Profile; }
                if (!colYs.TryGetValue(ci, out var ys)) colYs[ci] = ys = new List<int>(4);
                ys.Add(c.Y);
            }

            foreach (var (ci, ys) in colYs)
            {
                ys.Sort();
                int top = ys[0] + 1;
                for (int k = 1; k < ys.Count; k++)
                {
                    if (ys[k] == top) top++;
                    else if (ys[k] > top) break;
                }
                shape.colBottomTopY[ci] = top;
            }

            // Partition footprint columns into 4-connected components (e.g., separate hulls of a catamaran).
            var compId = new int[nx * nz];
            var comps = new List<List<int>>();
            var q = new Queue<int>();
            for (int ci = 0; ci < nx * nz; ci++)
            {
                if (!shape.hasCol[ci] || compId[ci] != 0) continue;
                int id = comps.Count + 1;
                var list = new List<int>();
                compId[ci] = id;
                q.Enqueue(ci);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    list.Add(cur);
                    int lx = cur % nx, lz = cur / nx;
                    if (lx > 0 && shape.hasCol[cur - 1] && compId[cur - 1] == 0) { compId[cur - 1] = id; q.Enqueue(cur - 1); }
                    if (lx + 1 < nx && shape.hasCol[cur + 1] && compId[cur + 1] == 0) { compId[cur + 1] = id; q.Enqueue(cur + 1); }
                    if (lz > 0 && shape.hasCol[cur - nx] && compId[cur - nx] == 0) { compId[cur - nx] = id; q.Enqueue(cur - nx); }
                    if (lz + 1 < nz && shape.hasCol[cur + nx] && compId[cur + nx] == 0) { compId[cur + nx] = id; q.Enqueue(cur + nx); }
                }
                comps.Add(list);
            }

            foreach (var comp in comps)
                shape.SolveComponent(comp, compId, compId[comp[0]]);

            return shape;
        }

        void SolveComponent(List<int> comp, int[] compId, int id)
        {
            if (comp.Count < 4) return;
            int minLx = int.MaxValue, maxLx = int.MinValue, minLz = int.MaxValue, maxLz = int.MinValue;
            int yBase = int.MaxValue;
            var perimHeights = new List<int>();

            foreach (int ci in comp)
            {
                int lx = ci % nx, lz = ci / nx;
                if (lx < minLx) minLx = lx; if (lx > maxLx) maxLx = lx;
                if (lz < minLz) minLz = lz; if (lz > maxLz) maxLz = lz;
                if (colMinY[ci] < yBase) yBase = colMinY[ci];
            }

            bool InComp(int lx, int lz) => lx >= 0 && lx < nx && lz >= 0 && lz < nz && compId[CI(lx, lz)] == id;

            // Flood-fill the true exterior of this 2D component on a 1-cell-padded grid so enclosed interior holes
            // (e.g., cobblestone ballast, hatches, or burners embedded flush in the hull floor) do NOT create EDT craters.
            int cw = maxLx - minLx + 1, ch = maxLz - minLz + 1;
            int pw = cw + 2, ph = ch + 2;
            var exterior = new bool[pw * ph];
            var fq = new Queue<int>();
            exterior[0] = true;
            fq.Enqueue(0);
            while (fq.Count > 0)
            {
                int cur = fq.Dequeue();
                int px = cur % pw, pz = cur / pw;
                void TryStep(int nx2, int nz2)
                {
                    if ((uint)nx2 >= (uint)pw || (uint)nz2 >= (uint)ph) return;
                    int ni = nz2 * pw + nx2;
                    if (exterior[ni]) return;
                    if (InComp(minLx + nx2 - 1, minLz + nz2 - 1)) return;
                    exterior[ni] = true;
                    fq.Enqueue(ni);
                }
                TryStep(px - 1, pz);
                TryStep(px + 1, pz);
                TryStep(px, pz - 1);
                TryStep(px, pz + 1);
            }
            bool IsExt(int lx, int lz)
            {
                int px = lx - minLx + 1, pz = lz - minLz + 1;
                if ((uint)px >= (uint)pw || (uint)pz >= (uint)ph) return true;
                return exterior[pz * pw + px];
            }

            // Collect true outer perimeter contiguous shell heights (ignoring detached upper planking cabin roofs).
            foreach (int ci in comp)
            {
                int lx = ci % nx, lz = ci / nx;
                bool edge = IsExt(lx - 1, lz) || IsExt(lx + 1, lz) || IsExt(lx, lz - 1) || IsExt(lx, lz + 1);
                if (edge) perimHeights.Add(Math.Max(1, colBottomTopY[ci] - yBase));
            }
            if (perimHeights.Count == 0) return;
            perimHeights.Sort();
            double hullH = perimHeights[perimHeights.Count / 2];

            // Local vertex bounding box for this component (compact exact 2D Euclidean Distance Transform).
            int vx0 = minLx, vz0 = minLz, vw = cw + 1, vh = ch + 1;
            const int INF = 1 << 26;
            var g = new int[vw * vh];
            var inCompVert = new bool[vw * vh];

            for (int lz = 0; lz < vh; lz++)
            {
                int vz = vz0 + lz;
                for (int lx = 0; lx < vw; lx++)
                {
                    int vx = vx0 + lx;
                    bool hasAny = InComp(vx - 1, vz - 1) || InComp(vx, vz - 1) || InComp(vx - 1, vz) || InComp(vx, vz);
                    bool touchesExt = IsExt(vx - 1, vz - 1) || IsExt(vx, vz - 1) || IsExt(vx - 1, vz) || IsExt(vx, vz);
                    int idx = lz * vw + lx;
                    inCompVert[idx] = hasAny;
                    // Only true outer perimeter vertices seed distance = 0; interior vertices (including enclosed floor holes) are INF.
                    g[idx] = touchesExt ? 0 : INF;
                }
            }

            // Exact 2-pass squared Euclidean Distance Transform (Meijster / Felzenszwalb-Huttenlocher, O(vw*vh)).
            for (int x = 0; x < vw; x++)
            {
                for (int y = 1; y < vh; y++)
                    if (g[(y - 1) * vw + x] + 1 < g[y * vw + x]) g[y * vw + x] = g[(y - 1) * vw + x] + 1;
                for (int y = vh - 2; y >= 0; y--)
                    if (g[(y + 1) * vw + x] + 1 < g[y * vw + x]) g[y * vw + x] = g[(y + 1) * vw + x] + 1;
            }
            for (int i = 0; i < g.Length; i++) g[i] = g[i] >= INF / 2 ? INF : g[i] * g[i];

            var d2 = new float[vw * vh];
            var vBuf = new int[vw];
            var zBuf = new float[vw + 1];
            for (int y = 0; y < vh; y++)
            {
                int row = y * vw;
                int k = 0;
                vBuf[0] = 0;
                zBuf[0] = float.NegativeInfinity;
                zBuf[1] = float.PositiveInfinity;
                for (int q = 1; q < vw; q++)
                {
                    float fqVal = g[row + q];
                    if (fqVal >= INF) continue;
                    float s;
                    while (true)
                    {
                        int vk = vBuf[k];
                        float fvk = g[row + vk];
                        if (fvk >= INF) { k--; if (k < 0) { k = 0; s = float.NegativeInfinity; break; } continue; }
                        s = ((fqVal + q * q) - (fvk + vk * vk)) / (2f * (q - vk));
                        if (s <= zBuf[k]) { k--; if (k < 0) { k = 0; s = float.NegativeInfinity; break; } }
                        else break;
                    }
                    k++;
                    vBuf[k] = q;
                    zBuf[k] = s;
                    zBuf[k + 1] = float.PositiveInfinity;
                }
                int kk = 0;
                for (int q = 0; q < vw; q++)
                {
                    while (zBuf[kk + 1] < q) kk++;
                    int vk = vBuf[kk];
                    float dq = q - vk;
                    d2[row + q] = dq * dq + g[row + vk];
                }
            }

            double maxD = 0;
            for (int i = 0; i < d2.Length; i++)
            {
                if (!inCompVert[i]) continue;
                double dist = Math.Sqrt(d2[i]);
                if (dist > maxD) maxD = dist;
            }
            // Single-block-wide thin plank wall/fin: leave unshaped so normal panels & Skin.Mesh apply cleanly.
            if (maxD < 0.5) return;

            if (maxD > MaxHalfBeam) MaxHalfBeam = maxD;

            // Compute component-scoped vertex bottom heights so diagonally touching components never overwrite each other.
            var localVertBot = new float[vw * vh];
            double compMaxRise = 0;
            bool compHasFlat = false;

            for (int lz = 0; lz < vh; lz++)
            {
                int vz = vz0 + lz;
                for (int lx = 0; lx < vw; lx++)
                {
                    int idx = lz * vw + lx;
                    if (!inCompVert[idx]) continue;
                    int vx = vx0 + lx;

                    int minBase = int.MaxValue, minTop = int.MaxValue;
                    int cCurved = 0, cVee = 0, cFlat = 0;
                    for (int a = -1; a <= 0; a++) for (int b = -1; b <= 0; b++)
                    {
                        int cx = vx + a, cz = vz + b;
                        if (!InComp(cx, cz)) continue;
                        int ci = CI(cx, cz);
                        if (colMinY[ci] < minBase) minBase = colMinY[ci];
                        if (colBottomTopY[ci] < minTop) minTop = colBottomTopY[ci];
                        switch (colProfile[ci])
                        {
                            case HullProfile.Curved: cCurved++; break;
                            case HullProfile.Vee: cVee++; break;
                            case HullProfile.Flat: cFlat++; compHasFlat = true; break;
                        }
                    }

                    HullProfile prof = cFlat >= cVee && cFlat >= cCurved && cFlat > 0 ? HullProfile.Flat
                        : cVee >= cCurved && cVee > 0 ? HullProfile.Vee
                        : HullProfile.Curved;

                    double dist = Math.Sqrt(d2[idx]);
                    double s = Math.Clamp(dist / maxD, 0.0, 1.0);
                    double rise, f;
                    if (hullH <= 1)
                    {
                        rise = 0; f = 0;
                    }
                    else if (prof == HullProfile.Flat)
                    {
                        rise = hullH <= 2 ? 0.0 : 0.25;
                        f = s < 0.22 ? (1.0 - s / 0.22) : 0.0;
                    }
                    else if (prof == HullProfile.Vee)
                    {
                        double maxAllowed = hullH <= 2 ? 0.75 : Math.Max(0.60, hullH - 0.55);
                        double target = hullH <= 2 ? maxD * 0.30 : Math.Max(0.70, maxD * 0.74);
                        rise = Math.Clamp(Math.Min(maxAllowed, target), 0.30, maxAllowed);
                        f = s >= 0.78 ? 0.0 : (0.78 - s) / 0.78;
                    }
                    else
                    {
                        if (hullH <= 2) { rise = 0; f = 0; }
                        else
                        {
                            double maxAllowed = Math.Max(0.50, hullH - 0.65);
                            double target = Math.Max(0.60, maxD * 0.68);
                            rise = Math.Clamp(Math.Min(maxAllowed, target), 0.50, maxAllowed);
                            double u = 1.0 - s;
                            f = Math.Pow(u, 2.4);
                        }
                    }

                    if (rise > compMaxRise) compMaxRise = rise;
                    if (rise > MaxRise) MaxRise = rise;
                    double rawBot = yBase + rise * f;
                    // Safety cap: never carve above adjacent deck/floor top minus 0.20 (preserves walkable flat deck & watertight hold).
                    double cap = Math.Max(minBase, minTop - 0.20);
                    localVertBot[idx] = (float)Math.Clamp(rawBot, minBase, cap);
                }
            }

            // Decide MeshHull vs classic Skin.Mesh uniformly per component (eliminates mixed-profile seam cracks on 2-high hulls).
            bool useHull = compMaxRise >= 0.05 || compHasFlat;

            // Write per-column corners clamped to >= colMinY[ci]:
            // - Equal-base neighbors read the exact same localVertBot value (bit-exact vertex sharing).
            // - Raised overhangs / stepped keels never dip below their own block bottom (zero hanging skirts or side gaps).
            foreach (int ci in comp)
            {
                int lx = ci % nx, lz = ci / nx;
                int rx = lx - vx0, rz = lz - vz0;
                float baseY = colMinY[ci];
                colB00[ci] = MathF.Max(baseY, localVertBot[rz * vw + rx]);
                colB10[ci] = MathF.Max(baseY, localVertBot[rz * vw + (rx + 1)]);
                colB01[ci] = MathF.Max(baseY, localVertBot[(rz + 1) * vw + rx]);
                colB11[ci] = MathF.Max(baseY, localVertBot[(rz + 1) * vw + (rx + 1)]);
                colHasBot[ci] = true;
                colUseHull[ci] = useHull;
            }
        }

        public bool HasColumn(int x, int z)
        {
            int lx = x - x0, lz = z - z0;
            return (uint)lx < (uint)nx && (uint)lz < (uint)nz && hasCol[CI(lx, lz)];
        }

        public bool UseHullMesh(int x, int z)
        {
            int lx = x - x0, lz = z - z0;
            return (uint)lx < (uint)nx && (uint)lz < (uint)nz && colUseHull[CI(lx, lz)];
        }

        public int ColumnMinY(int x, int z)
        {
            int lx = x - x0, lz = z - z0;
            return (uint)lx < (uint)nx && (uint)lz < (uint)nz && hasCol[CI(lx, lz)] ? colMinY[CI(lx, lz)] : int.MaxValue;
        }

        public HullProfile ProfileAt(int x, int z)
        {
            int lx = x - x0, lz = z - z0;
            return (uint)lx < (uint)nx && (uint)lz < (uint)nz && hasCol[CI(lx, lz)] ? colProfile[CI(lx, lz)] : HullProfile.None;
        }

        /// <summary>Per-column clamped corner heights (b00 at (x,z), b10 at (x+1,z), b01 at (x,z+1), b11 at (x+1,z+1)), guaranteed >= ColumnMinY(x, z).</summary>
        public bool ColumnCorners(int x, int z, out float b00, out float b10, out float b01, out float b11)
        {
            int lx = x - x0, lz = z - z0;
            if ((uint)lx < (uint)nx && (uint)lz < (uint)nz)
            {
                int ci = CI(lx, lz);
                if (colHasBot[ci])
                {
                    b00 = colB00[ci]; b10 = colB10[ci]; b01 = colB01[ci]; b11 = colB11[ci];
                    return true;
                }
            }
            b00 = b10 = b01 = b11 = float.NegativeInfinity;
            return false;
        }

        /// <summary>Minimum finite bottom height among columns sharing grid vertex (vx, vz).</summary>
        public float BottomAt(int vx, int vz)
        {
            float best = float.PositiveInfinity;
            bool any = false;
            void Check(int cx, int cz, int corner)
            {
                int lx = cx - x0, lz = cz - z0;
                if ((uint)lx >= (uint)nx || (uint)lz >= (uint)nz) return;
                int ci = CI(lx, lz);
                if (!colHasBot[ci]) return;
                float v = corner switch { 0 => colB00[ci], 1 => colB10[ci], 2 => colB01[ci], _ => colB11[ci] };
                if (v < best) { best = v; any = true; }
            }
            Check(vx, vz, 0);
            Check(vx - 1, vz, 1);
            Check(vx, vz - 1, 2);
            Check(vx - 1, vz - 1, 3);
            return any ? best : float.NegativeInfinity;
        }

        /// <summary>
        /// Deterministic 2D horizontal outline smoothing at grid vertex (vx, vz): rounds convex/concave
        /// footprint corners by ±0.25 so diagonal bows, rounded sterns, and L-notches flow smoothly while
        /// straight edges remain flush on the grid and every vertical layer shares exact vertex coordinates.
        /// </summary>
        public void OffsetXZ(int vx, int vz, out float ox, out float oz)
        {
            bool f00 = HasColumn(vx - 1, vz - 1);
            bool f10 = HasColumn(vx, vz - 1);
            bool f01 = HasColumn(vx - 1, vz);
            bool f11 = HasColumn(vx, vz);
            int n = (f00 ? 1 : 0) + (f10 ? 1 : 0) + (f01 ? 1 : 0) + (f11 ? 1 : 0);
            ox = 0f; oz = 0f;
            if (n == 1)
            {
                ox = (f10 || f11) ? 0.25f : -0.25f;
                oz = (f01 || f11) ? 0.25f : -0.25f;
            }
            else if (n == 3)
            {
                ox = (!f10 || !f11) ? 0.25f : -0.25f;
                oz = (!f01 || !f11) ? 0.25f : -0.25f;
            }
        }

        /// <summary>True if all 4 corners of block (x, y, z) are carved completely above y + 1 (zero solid volume left).</summary>
        public bool IsCarvedAway(int x, int y, int z)
        {
            if (!ColumnCorners(x, z, out float b00, out float b10, out float b01, out float b11)) return false;
            return b00 >= y + 0.999f && b10 >= y + 0.999f && b01 >= y + 0.999f && b11 >= y + 0.999f;
        }

        /// <summary>True when this block is intersected or carved by the hull bottom surface.</summary>
        public bool TouchesBottom(int x, int y, int z)
        {
            if (!ColumnCorners(x, z, out float b00, out float b10, out float b01, out float b11)) return false;
            return MathF.Max(MathF.Max(b00, b10), MathF.Max(b01, b11)) > y + 0.001f;
        }

        /// <summary>
        /// Integrates exact remaining solid volume fraction (0..1) and vertical center/half-height of cell (x, y, z)
        /// above the carved hull bottom surface, using 2x2 Gauss quadrature. Guarantees [midY - halfY, midY + halfY] ⊆ [0, 1].
        /// </summary>
        public void CellVolume(int x, int y, int z, out double fill, out double midY, out double halfY)
        {
            if (!ColumnCorners(x, z, out float fb00, out float fb10, out float fb01, out float fb11)) { fill = 1.0; midY = 0.5; halfY = 0.5; return; }
            double b00 = fb00, b10 = fb10, b01 = fb01, b11 = fb11;
            if (b00 <= y + 1e-4 && b10 <= y + 1e-4 && b01 <= y + 1e-4 && b11 <= y + 1e-4) { fill = 1.0; midY = 0.5; halfY = 0.5; return; }
            if (b00 >= y + 1 - 1e-4 && b10 >= y + 1 - 1e-4 && b01 >= y + 1 - 1e-4 && b11 >= y + 1 - 1e-4) { fill = 0.0; midY = 0.5; halfY = 0.0; return; }

            const double g0 = 0.2113248654, g1 = 0.7886751346;
            double vSum = 0, ySum = 0, lo = 1.0;
            for (int i = 0; i < 4; i++)
            {
                double u = (i & 1) == 0 ? g0 : g1, v = i < 2 ? g0 : g1;
                double yb = ((1 - u) * b00 + u * b10) * (1 - v) + ((1 - u) * b01 + u * b11) * v;
                double localBot = Math.Clamp(yb - y, 0.0, 1.0);
                double h = 1.0 - localBot;
                if (h <= 0) continue;
                vSum += h * 0.25;
                ySum += h * (localBot + h * 0.5) * 0.25;
                if (localBot < lo) lo = localBot;
            }
            fill = Math.Clamp(vSum, 0.0, 1.0);
            if (fill < 1e-5) { fill = 0; midY = 0.5; halfY = 0; return; }
            midY = Math.Clamp(ySum / fill, 0.005, 0.995);
            // Keep [midY - halfY, midY + halfY] strictly inside [0, 1] so waterline buoyancy and Bulk bounds stay exact.
            halfY = Math.Max(0.005, Math.Min(1.0 - midY, midY - lo));
        }

        /// <summary>
        /// Computes the real outward-downward surface normal, center, and sloped surface area for the hull bottom quad
        /// of column (x, z), used directly by Atlas Core drag panels so V-hulls and curved hulls shed water and air flow.
        /// </summary>
        public bool BottomPanel(int x, int z, out double cx, out double cy, out double cz, out double nxOut, out double nyOut, out double nzOut, out double area)
        {
            cx = cy = cz = nxOut = nyOut = nzOut = area = 0;
            if (!ColumnCorners(x, z, out float fb00, out float fb10, out float fb01, out float fb11)) return false;
            double b00 = fb00, b10 = fb10, b01 = fb01, b11 = fb11;
            double gx = 0.5 * ((b10 - b00) + (b11 - b01));
            double gz = 0.5 * ((b01 - b00) + (b11 - b10));
            double len = Math.Sqrt(gx * gx + 1.0 + gz * gz);
            cx = x + 0.5;
            cy = 0.25 * (b00 + b10 + b01 + b11);
            cz = z + 0.5;
            nxOut = gx / len;
            nyOut = -1.0 / len;
            nzOut = gz / len;
            area = len;
            return true;
        }
    }
}
