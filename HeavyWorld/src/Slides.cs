using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HeavyWorld
{
    public enum SlideMaterial : byte
    {
        None = 0,
        Mud = 1,       // 20 deg: 1 up / 3 across (0.333)
        Sand = 2,      // 34 deg: 2 up / 3 across (0.667)
        Gravel = 3,    // 38 deg: 4 up / 5 across (0.800)
        Soil = 4,      // 45 deg: 1 up / 1 across (1.000)
        Grass = 5      // 60 deg: 7 up / 4 across (1.750)
    }

    /// <summary>
    /// Server-side sum-based loose-ground physics (#79): sand, gravel, bare soil, grass/rooted soil, and soaked mud
    /// relax to their true angles of repose without spawning rigid bodies, conserving every single block,
    /// respecting land claims and 3-high stamped player dirt huts, pushing entities &amp; Atlas Core bodies per slide cluster,
    /// and sleeping at 0 ms when terrain is undisturbed.
    /// </summary>
    public sealed class Slides
    {
        const string StampedKey = "heavyworld.slides.stamped";
        const string RainKey = "heavyworld.slides.rain";
        const double SoakHoursThreshold = 24.0;
        const int MaxParticlesPerTick = 40;
        const int MaxWakeDepth = 24;
        const int MaxQueueCapacity = 32768;
        const long EntityHitCooldownMs = 800;

        readonly struct SlopeSpec
        {
            public readonly int Rise, Run, MaxStep;
            public readonly int DiagRise, DiagRun, DiagMaxStep;
            public SlopeSpec(int rise, int run, int maxStep, int diagRise, int diagRun, int diagMaxStep)
                => (Rise, Run, MaxStep, DiagRise, DiagRun, DiagMaxStep) = (rise, run, maxStep, diagRise, diagRun, diagMaxStep);
        }

        static readonly SlopeSpec[] Specs =
        {
            default,                                      // None
            new(2, 5, 1, 2, 4, 1),                        // Mud:    2/5 = 0.400 (discrete avg ~0.30, diag 2/5.66 = 0.354) ~ 20 deg
            new(2, 3, 1, 2, 2, 1),                        // Sand:   2/3 = 0.667 (diag 2/2.83 = 0.707) ~ 34 deg
            new(4, 5, 1, 6, 5, 2),                        // Gravel: 4/5 = 0.800 (diag 6/7.07 = 0.848) ~ 38 deg
            new(1, 1, 1, 7, 5, 2),                        // Soil:   1/1 = 1.000 (diag 7/7.07 = 0.990) ~ 45 deg
            new(9, 5, 2, 5, 2, 3),                        // Grass:  9/5 = 1.800 (discrete avg ~1.70, diag 5/2.83 = 1.768) ~ 60 deg
        };

        static readonly (int Dx, int Dz, bool Diag, double StepDist)[] Rays =
        {
            ( 1,  0, false, 1.0), (-1,  0, false, 1.0), ( 0,  1, false, 1.0), ( 0, -1, false, 1.0),
            ( 1,  1, true, 1.41421356), (-1,  1, true, 1.41421356), ( 1, -1, true, 1.41421356), (-1, -1, true, 1.41421356),
        };

        sealed class Cluster
        {
            public int Moved;
            public double SumFromX, SumFromY, SumFromZ;
            public double SumDx, SumDy, SumDz;
            public double MinX = double.MaxValue, MinY = double.MaxValue, MinZ = double.MaxValue;
            public double MaxX = double.MinValue, MaxY = double.MinValue, MaxZ = double.MinValue;
            public SlideMaterial LastMat = SlideMaterial.Sand;
            public readonly List<(Block Block, Vec3d At)> Particles = new();

            public void Reset()
            {
                Moved = 0;
                SumFromX = SumFromY = SumFromZ = SumDx = SumDy = SumDz = 0;
                MinX = MinY = MinZ = double.MaxValue;
                MaxX = MaxY = MaxZ = double.MinValue;
                LastMat = SlideMaterial.Sand;
                Particles.Clear();
            }

            public void Add(int fx, int fy, int fz, int tx, int ty, int tz, SlideMaterial mat, Block blk, ref int totalParticles)
            {
                Moved++;
                LastMat = mat;
                SumFromX += fx + 0.5; SumFromY += fy + 0.5; SumFromZ += fz + 0.5;
                SumDx += tx - fx; SumDy += ty - fy; SumDz += tz - fz;
                if (tx < MinX) MinX = tx; if (tx + 1 > MaxX) MaxX = tx + 1;
                if (ty < MinY) MinY = ty; if (ty + 1 > MaxY) MaxY = ty + 1;
                if (tz < MinZ) MinZ = tz; if (tz + 1 > MaxZ) MaxZ = tz + 1;
                if (fx < MinX) MinX = fx; if (fx + 1 > MaxX) MaxX = fx + 1;
                if (fy < MinY) MinY = fy; if (fy + 1 > MaxY) MaxY = fy + 1;
                if (fz < MinZ) MinZ = fz; if (fz + 1 > MaxZ) MaxZ = fz + 1;
                if (totalParticles < MaxParticlesPerTick)
                {
                    Particles.Add((blk, new Vec3d(tx + 0.5, ty + 0.5, tz + 0.5)));
                    totalParticles++;
                }
            }
        }

        readonly ICoreServerAPI api;
        readonly IAtlasPhysicsApi atlas;
        readonly Settings settings;

        readonly Dictionary<(int Rx, int Rz), Queue<(int X, int Y, int Z)>> regionQueues = new();
        readonly Queue<(int Rx, int Rz)> activeRegions = new();
        readonly HashSet<(int Rx, int Rz)> activeRegionSet = new();
        readonly HashSet<(int X, int Y, int Z)> inQueue = new();
        readonly HashSet<(int X, int Y, int Z)> stamped = new();
        readonly Dictionary<(int X, int Y, int Z), IPlayer> actors = new();
        readonly Dictionary<(int Rx, int Rz), Cluster> clusters = new();
        readonly Dictionary<(int Rx, int Rz), long> clusterSoundMs = new();
        readonly Dictionary<long, long> hitCooldownMs = new();
        readonly BlockPos probe = new(0);
        readonly BlockPos probe2 = new(0);
        readonly Stopwatch watch = new();
        int totalQueued;

        System.Func<Vec3d, float> getPrecip;
        bool weatherChecked;
        double lastCalendarHours = double.NaN;
        double weatherAcc;
        int tickCounter;

        /// <summary>Set while Slides itself moves blocks to suppress recursive break/place/building hooks.</summary>
        [ThreadStatic] public static bool SuppressHooks;

        public double RainHours { get; private set; }
        public bool IsSoaked => RainHours >= SoakHoursThreshold;
        public double LastTickMs { get; private set; }
        public long TotalMoved { get; private set; }
        public int QueueCount => totalQueued;
        public int StampedCount => stamped.Count;
        public bool Busy => totalQueued > 0;
        internal IBlockAccessor ServerAccessor => api.World.BlockAccessor;

        public Slides(ICoreServerAPI api, IAtlasPhysicsApi atlas, Settings settings)
        {
            (this.api, this.atlas, this.settings) = (api, atlas, settings);
            api.Event.RegisterGameTickListener(Tick, 50);
        }

        // ------------------------------------------------------------ material classification

        /// <summary>True when a block belongs to the loose-ground materials managed by HeavyWorld (superseding vanilla UnstableFalling).</summary>
        public static bool IsManaged(Block b) => BaseMaterial(b) != SlideMaterial.None;

        /// <summary>Classifies a full solid loose block by its intrinsic material, guarding against partial, crafted-exempt, or BlockEntity blocks.</summary>
        public static SlideMaterial BaseMaterial(Block b)
        {
            if (b == null || b.Id == 0 || b.EntityClass != null || !b.SideSolid.All) return SlideMaterial.None;
            string path = b.Code?.Path ?? "";

            // Exempt packed dirt, paths (including stonepathfullblock which uses Gravel material!), farmland, cob, rammed earth, clay, mudbricks, peat bricks/piles.
            if (path.StartsWith("packeddirt") || path.StartsWith("drypackeddirt") || path.StartsWith("farmland")
                || path.StartsWith("stonepath") || path.StartsWith("soilpath") || path.StartsWith("cob")
                || path.StartsWith("rammed") || path.StartsWith("mudbrick") || path.StartsWith("rawclay")
                || path.StartsWith("clay") || path.StartsWith("peatbrick") || path.StartsWith("peatpile")
                || path.StartsWith("strawbedding"))
                return SlideMaterial.None;

            if (b.BlockMaterial == EnumBlockMaterial.Sand) return SlideMaterial.Sand;
            if (path.StartsWith("muddygravel") || path.StartsWith("sludgygravel")) return SlideMaterial.Mud;
            if (b.BlockMaterial == EnumBlockMaterial.Gravel) return SlideMaterial.Gravel;
            if (b.BlockMaterial != EnumBlockMaterial.Soil) return SlideMaterial.None;

            if (path.StartsWith("soil-"))
                return path.EndsWith("-none", StringComparison.Ordinal) ? SlideMaterial.Soil : SlideMaterial.Grass;
            if (path.StartsWith("forestfloor-") || path.StartsWith("bonysoil") || path.StartsWith("peat-"))
                return SlideMaterial.Soil;

            return SlideMaterial.None;
        }

        /// <summary>Effective slide material at (x, y, z) accounting for adjacent water, sky-exposed rain soaking, and grass/tree roots.</summary>
        public SlideMaterial EffectiveMaterial(IBlockAccessor ba, int x, int y, int z, Block b)
        {
            var m = BaseMaterial(b);
            if (m is SlideMaterial.None or SlideMaterial.Sand or SlideMaterial.Gravel or SlideMaterial.Mud)
                return m;

            // Adjacent or flooding water (strictly Water, never lava) soaks soil into mud (20 deg).
            if (IsWaterAdjacent(ba, x, y, z)) return SlideMaterial.Mud;

            // Days of sustained rain soak sky-exposed unfrozen soil/grass into mud (20 deg); caves/cellars/roofed barns and frozen arctic ground stay dry.
            if (IsSoaked && y >= ba.GetRainMapHeightAt(x, z) - 2)
            {
                probe2.Set(x, y, z);
                var clim = ba.GetClimateAt(probe2, EnumGetClimateMode.NowValues);
                if (clim == null || clim.Temperature > 0.5f) return SlideMaterial.Mud;
            }

            // Bare soil within 2 blocks directly below living grass or a grown tree trunk is held by roots (60 deg).
            if (m == SlideMaterial.Soil)
            {
                for (int dy = 1; dy <= 2; dy++)
                {
                    if (y + dy >= ba.MapSizeY) break;
                    probe2.Set(x, y + dy, z);
                    var up = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                    if (BaseMaterial(up) == SlideMaterial.Grass || Tree.Grown(up)) return SlideMaterial.Grass;
                    if (IsVoid(up)) break;
                }
            }
            return m;
        }

        static bool IsWaterBlock(Block b) => b != null && b.Id != 0 && b.BlockMaterial == EnumBlockMaterial.Water;

        bool IsWaterAdjacent(IBlockAccessor ba, int x, int y, int z)
        {
            probe2.Set(x, y, z);
            if (IsWaterBlock(ba.GetBlock(probe2, BlockLayersAccess.Fluid))) return true;
            for (int i = 0; i < 4; i++)
            {
                probe2.Set(x + Rays[i].Dx, y, z + Rays[i].Dz);
                if (IsWaterBlock(ba.GetBlock(probe2, BlockLayersAccess.Fluid))) return true;
            }
            if (y + 1 < ba.MapSizeY)
            {
                probe2.Set(x, y + 1, z);
                if (IsWaterBlock(ba.GetBlock(probe2, BlockLayersAccess.Fluid))) return true;
            }
            return false;
        }

        /// <summary>
        /// Space that sliding loose ground can occupy: air, water, snow layers, and replaceable wild ground cover.
        /// Explicitly excludes living tree leaves, crops, torches, and BlockEntity blocks so canopies &amp; crops are never erased.
        /// </summary>
        public static bool IsVoid(Block b)
        {
            if (b == null || b.Id == 0) return true;
            if (b.BlockMaterial is EnumBlockMaterial.Air or EnumBlockMaterial.Water) return true;
            if (b.BlockMaterial == EnumBlockMaterial.Leaves) return false;
            if (b.EntityClass != null || b.CropProps != null) return false;
            if (b.CollisionBoxes is { Length: > 0 } || b.SideSolid.Any) return false;
            return b.Replaceable >= 6000;
        }

        // ------------------------------------------------------------ Harmony prefix suppressing vanilla UnstableFalling

        public static bool SuppressVanillaFall(IWorldAccessor world, BlockPos pos, ref EnumHandling handling, ref bool __result)
        {
            if (world == null || pos == null || pos.dimension != 0 || !HeavyWorldSystem.SlidesOn(world)) return true;
            if (world.Side == EnumAppSide.Server && HeavyWorldSystem.Ground == null) return true;
            if (!IsManaged(world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid))) return true;
            // Forward non-BreakBlock disturbances (explosions, fire, Assemble, SetBlock) into Slides before suppressing vanilla!
            if (world.Side == EnumAppSide.Server && !SuppressHooks)
                HeavyWorldSystem.Ground.Wake(pos, 1);
            handling = EnumHandling.PreventDefault;
            __result = false;
            return false;
        }

        // ------------------------------------------------------------ stamped hand-placed dirt hut rule

        /// <summary>True when (x, y, z) is a live player-stamped soil block belonging to a stable &lt;= 3-high dirt shelter.</summary>
        public bool IsStampedBlock(int x, int y, int z)
        {
            if (!stamped.Contains((x, y, z))) return false;
            var ba = api.World.BlockAccessor;
            probe2.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe2) == null) return true;
            var m = BaseMaterial(ba.GetBlock(probe2, BlockLayersAccess.Solid));
            if (m is not (SlideMaterial.Soil or SlideMaterial.Grass)) { stamped.Remove((x, y, z)); return false; }
            return IsStampedStable(ba, x, y, z, m);
        }

        /// <summary>
        /// Dirt placed by hand is stamped firm and stands straight up to 3 blocks high (first shelter / low wall)
        /// even through a week of rain. Built higher than 3 blocks without support/slope, it slumps.
        /// </summary>
        bool IsStampedStable(IBlockAccessor ba, int x, int y, int z, SlideMaterial baseMat)
        {
            if (baseMat is not (SlideMaterial.Soil or SlideMaterial.Grass)) return false;
            if (!stamped.Contains((x, y, z))) return false;

            probe2.Set(x, y - 1, z);
            bool directSupport = y <= 1 || !IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid));

            if (directSupport)
            {
                int down = 0;
                for (int k = 1; k <= 4 && y - k >= 1; k++)
                {
                    if (!stamped.Contains((x, y - k, z))) break;
                    down++;
                }
                int up = 0;
                for (int k = 1; k <= 4 && y + k < ba.MapSizeY; k++)
                {
                    if (!stamped.Contains((x, y + k, z))) break;
                    up++;
                }
                return (down + 1 + up) <= 3;
            }

            // Stamped hut roof block: air below, nothing stacked above, bridged within 2 blocks horizontally to a <= 3-high stamped wall.
            probe2.Set(x, y + 1, z);
            if (y + 1 < ba.MapSizeY && !IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid))) return false;
            for (int r = 1; r <= 2; r++)
            {
                for (int i = 0; i < 4; i++)
                {
                    int wx = x + Rays[i].Dx * r, wz = z + Rays[i].Dz * r;
                    if (!stamped.Contains((wx, y, wz))) continue;
                    if (r == 2 && !stamped.Contains((x + Rays[i].Dx, y, z + Rays[i].Dz))) continue;
                    int wallH = 1;
                    bool grounded = false;
                    for (int d = 1; d <= 3 && y - d >= 1; d++)
                    {
                        probe2.Set(wx, y - d, wz);
                        if (stamped.Contains((wx, y - d, wz))) wallH++;
                        else { grounded = !IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)); break; }
                    }
                    if (grounded && wallH <= 3) return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------ world hooks & waking

        public void OnRemoved(BlockPos pos, int oldBlockId, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.SlidesOn(api.World)) return;
            stamped.Remove((pos.X, pos.Y, pos.Z));
            WakeRetrogressive(pos.X, pos.Y, pos.Z, SlideMaterial.None, by);
            WakeColumnUp(pos.X, pos.Y + 1, pos.Z, by);
        }

        public void OnPlaced(BlockPos pos, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.SlidesOn(api.World)) return;
            var ba = api.World.BlockAccessor;
            var b = ba.GetBlock(pos, BlockLayersAccess.Solid);
            var m = BaseMaterial(b);
            if (m is SlideMaterial.Soil or SlideMaterial.Grass)
                stamped.Add((pos.X, pos.Y, pos.Z));
            else
                stamped.Remove((pos.X, pos.Y, pos.Z));

            if (m != SlideMaterial.None)
            {
                EnqueueManaged(ba, pos.X, pos.Y, pos.Z, by);
                if (m is SlideMaterial.Soil or SlideMaterial.Grass)
                    for (int dy = 1; dy <= 8 && pos.Y - dy >= 1; dy++)
                        if (stamped.Contains((pos.X, pos.Y - dy, pos.Z))) EnqueueManaged(ba, pos.X, pos.Y - dy, pos.Z, by);
                for (int i = 0; i < Rays.Length; i++)
                {
                    EnqueueManaged(ba, pos.X + Rays[i].Dx, pos.Y, pos.Z + Rays[i].Dz, by);
                    EnqueueManaged(ba, pos.X + Rays[i].Dx, pos.Y + 1, pos.Z + Rays[i].Dz, by);
                }
            }
        }

        public void MarkStamped(BlockPos pos)
        {
            if (pos != null && pos.dimension == 0) stamped.Add((pos.X, pos.Y, pos.Z));
        }

        public void Wake(BlockPos pos, int radius = 0, IPlayer by = null)
        {
            if (pos == null || pos.dimension != 0) return;
            var ba = api.World.BlockAccessor;
            if (radius <= 0) EnqueueManaged(ba, pos.X, pos.Y, pos.Z, by);
            else
            {
                int maxY = ba.MapSizeY - 1;
                for (int dy = -1; dy <= 2; dy++)
                {
                    int y = pos.Y + dy;
                    if (y < 1 || y > maxY) continue;
                    for (int dx = -radius; dx <= radius; dx++)
                        for (int dz = -radius; dz <= radius; dz++)
                            EnqueueManaged(ba, pos.X + dx, y, pos.Z + dz, by);
                }
            }
        }

        // Exact (distance k, vertical rise dy) crest offsets matching every (Run, Rise) & (DiagRun, DiagRise) in Specs.
        // Cardinal: k=1 (MaxStep 1..2 + side face 0), k=3 (Sand 2), k=5 (Mud 2, Gravel 4, Grass 9).
        static readonly (int K, int Dy)[] CardinalRetroAll =
        {
            (1, 0), (1, 1), (1, 2),
            (3, 2), (3, 3),
            (5, 2), (5, 3), (5, 4), (5, 5), (5, 9), (5, 10),
        };

        // Diagonal: k=1 (DiagMaxStep 1..3), k=2 (Sand 2, Grass 5), k=4 (Mud 2), k=5 (Gravel 6, Soil 7).
        static readonly (int K, int Dy)[] DiagRetroAll =
        {
            (1, 0), (1, 1), (1, 2), (1, 3),
            (2, 2), (2, 3), (2, 5), (2, 6),
            (4, 2), (4, 3),
            (5, 6), (5, 7), (5, 8),
        };

        /// <summary>
        /// Wakes exact retrogressive slope-crest positions along all 8 cardinal &amp; diagonal rays matching Specs.
        /// Uses material-specific offsets during continuous moves (12-28 fast probes, 90% short-circuited by inQueue)
        /// and all-material offsets on player/world removal (<paramref name="mat"/> == None).
        /// </summary>
        void WakeRetrogressive(int cx, int cy, int cz, SlideMaterial mat, IPlayer by)
        {
            var ba = api.World.BlockAccessor;
            EnqueueManaged(ba, cx, cy - 1, cz, by);

            if (mat == SlideMaterial.None)
            {
                for (int ri = 0; ri < 4; ri++)
                {
                    int dx = Rays[ri].Dx, dz = Rays[ri].Dz;
                    for (int j = 0; j < CardinalRetroAll.Length; j++)
                        EnqueueManaged(ba, cx + dx * CardinalRetroAll[j].K, cy + CardinalRetroAll[j].Dy, cz + dz * CardinalRetroAll[j].K, by);
                }
                for (int ri = 4; ri < 8; ri++)
                {
                    int dx = Rays[ri].Dx, dz = Rays[ri].Dz;
                    for (int j = 0; j < DiagRetroAll.Length; j++)
                        EnqueueManaged(ba, cx + dx * DiagRetroAll[j].K, cy + DiagRetroAll[j].Dy, cz + dz * DiagRetroAll[j].K, by);
                }
                return;
            }

            var spec = Specs[(int)mat];
            for (int ri = 0; ri < 4; ri++)
            {
                int dx = Rays[ri].Dx, dz = Rays[ri].Dz;
                EnqueueManaged(ba, cx + dx, cy, cz + dz, by);
                EnqueueManaged(ba, cx + dx, cy + 1, cz + dz, by);
                if (spec.MaxStep >= 2) EnqueueManaged(ba, cx + dx, cy + 2, cz + dz, by);
                if (spec.Run > 1)
                {
                    EnqueueManaged(ba, cx + dx * spec.Run, cy + spec.Rise, cz + dz * spec.Run, by);
                    EnqueueManaged(ba, cx + dx * spec.Run, cy + spec.Rise + 1, cz + dz * spec.Run, by);
                }
            }
            for (int ri = 4; ri < 8; ri++)
            {
                int dx = Rays[ri].Dx, dz = Rays[ri].Dz;
                EnqueueManaged(ba, cx + dx, cy + 1, cz + dz, by);
                if (spec.DiagMaxStep >= 2) EnqueueManaged(ba, cx + dx, cy + 2, cz + dz, by);
                if (spec.DiagMaxStep >= 3) EnqueueManaged(ba, cx + dx, cy + 3, cz + dz, by);
                if (spec.DiagRun > 1)
                {
                    EnqueueManaged(ba, cx + dx * spec.DiagRun, cy + spec.DiagRise, cz + dz * spec.DiagRun, by);
                    EnqueueManaged(ba, cx + dx * spec.DiagRun, cy + spec.DiagRise + 1, cz + dz * spec.DiagRun, by);
                }
            }
        }

        void EnqueueManaged(IBlockAccessor ba, int x, int y, int z, IPlayer by)
        {
            if (y < 1 || y >= ba.MapSizeY || totalQueued >= MaxQueueCapacity) return;
            var k = (x, y, z);
            if (inQueue.Contains(k)) { if (by != null) actors[k] = by; return; }
            probe.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe) == null) return;
            if (!IsManaged(ba.GetBlock(probe, BlockLayersAccess.Solid))) return;
            EnqueueUnchecked(k, by);
        }

        void Enqueue(int x, int y, int z, IPlayer by = null)
        {
            if (y < 1 || y >= api.World.BlockAccessor.MapSizeY || totalQueued >= MaxQueueCapacity) return;
            var k = (x, y, z);
            if (inQueue.Contains(k)) { if (by != null) actors[k] = by; return; }
            EnqueueUnchecked(k, by);
        }

        void EnqueueUnchecked((int X, int Y, int Z) k, IPlayer by)
        {
            inQueue.Add(k);
            var rk = (k.X >> 4, k.Z >> 4);
            if (!regionQueues.TryGetValue(rk, out var rq)) regionQueues[rk] = rq = new Queue<(int, int, int)>();
            rq.Enqueue(k);
            totalQueued++;
            if (activeRegionSet.Add(rk)) activeRegions.Enqueue(rk);
            if (by != null) actors[k] = by;
        }

        void ClearQueues()
        {
            regionQueues.Clear();
            activeRegions.Clear();
            activeRegionSet.Clear();
            inQueue.Clear();
            actors.Clear();
            totalQueued = 0;
        }

        void WakeColumnUp(int x, int startY, int z, IPlayer by)
        {
            var ba = api.World.BlockAccessor;
            int maxY = Math.Min(ba.MapSizeY - 1, startY + MaxWakeDepth);
            for (int y = Math.Max(1, startY); y <= maxY; y++)
            {
                probe.Set(x, y, z);
                if (ba.GetChunkAtBlockPos(probe) == null) break;
                var b = ba.GetBlock(probe, BlockLayersAccess.Solid);
                if (IsVoid(b)) break;
                if (IsManaged(b)) Enqueue(x, y, z, by);
            }
        }

        // ------------------------------------------------------------ rain soak tracking

        public void SetRainHours(double hours)
        {
            bool wasSoaked = IsSoaked;
            RainHours = Math.Clamp(hours, 0, 240);
            if (!wasSoaked && IsSoaked) WakeLoadedStamped();
        }

        void WakeLoadedStamped()
        {
            var ba = api.World.BlockAccessor;
            List<(int X, int Y, int Z)> stale = null;
            foreach (var k in stamped)
            {
                probe.Set(k.X, k.Y, k.Z);
                if (ba.GetChunkAtBlockPos(probe) == null) continue;
                var m = BaseMaterial(ba.GetBlock(probe, BlockLayersAccess.Solid));
                if (m is not (SlideMaterial.Soil or SlideMaterial.Grass)) { (stale ??= new()).Add(k); continue; }
                Enqueue(k.X, k.Y, k.Z);
            }
            if (stale != null) foreach (var s in stale) stamped.Remove(s);
        }

        void UpdateRain(float dt)
        {
            weatherAcc += dt;
            if (weatherAcc < 5.0) return;
            weatherAcc = 0;

            double nowH = api.World.Calendar?.TotalHours ?? 0;
            if (double.IsNaN(lastCalendarHours)) { lastCalendarHours = nowH; return; }
            double dh = Math.Clamp(nowH - lastCalendarHours, 0, 24);
            lastCalendarHours = nowH;
            if (dh <= 1e-5) return;

            float rain = SampleWarmRain();
            bool wasSoaked = IsSoaked;
            if (rain > 0.15f) RainHours = Math.Min(240.0, RainHours + dh * (0.5 + rain));
            else RainHours = Math.Max(0.0, RainHours - dh * 1.5);

            if (!wasSoaked && IsSoaked) WakeLoadedStamped();
        }

        float SampleWarmRain()
        {
            if (!weatherChecked)
            {
                weatherChecked = true;
                try
                {
                    var ws = api.ModLoader.GetModSystem("Vintagestory.GameContent.WeatherSystemServer")
                        ?? api.ModLoader.GetModSystem("Vintagestory.GameContent.WeatherSystemBase");
                    if (ws != null)
                    {
                        var mi = ws.GetType().GetMethod("GetPrecipitation", new[] { typeof(Vec3d) });
                        if (mi != null) getPrecip = (System.Func<Vec3d, float>)Delegate.CreateDelegate(typeof(System.Func<Vec3d, float>), ws, mi);
                        else api.Logger.Warning("[heavyworld] WeatherSystem.GetPrecipitation(Vec3d) not found; rain soaking will rely on manual config.");
                    }
                }
                catch (Exception ex)
                {
                    api.Logger.Warning($"[heavyworld] failed binding weather precipitation hook: {ex.Message}");
                    getPrecip = null;
                }
            }
            if (getPrecip == null) return 0f;

            // Average liquid rain across online players (ignoring snow in freezing climates <= 0.5 C).
            float sum = 0; int count = 0;
            var ba = api.World.BlockAccessor;
            foreach (var pl in api.World.AllOnlinePlayers)
            {
                if (pl?.Entity?.Pos?.XYZ is not { } p) continue;
                var bp = p.AsBlockPos;
                var clim = ba.GetClimateAt(bp, EnumGetClimateMode.NowValues);
                if (clim != null && clim.Temperature <= 0.5f) { count++; continue; } // snow, not rain!
                sum += getPrecip(p);
                count++;
            }
            if (count > 0) return sum / count;
            if (api.World.DefaultSpawnPosition?.XYZ is { } sp)
            {
                var clim = ba.GetClimateAt(sp.AsBlockPos, EnumGetClimateMode.NowValues);
                if (clim != null && clim.Temperature <= 0.5f) return 0f;
                return getPrecip(sp);
            }
            return 0f;
        }

        // ------------------------------------------------------------ per-tick budgeted solver

        public void Tick(float dt)
        {
            if (!HeavyWorldSystem.SlidesOn(api.World))
            {
                if (totalQueued > 0) ClearQueues();
                LastTickMs = 0;
                return;
            }
            UpdateRain(dt);
            if (totalQueued == 0)
            {
                LastTickMs = 0;
                if (actors.Count > 0) actors.Clear();
                return;
            }

            watch.Restart();
            tickCounter++;
            var ba = api.World.BlockAccessor;
            int maxMoves = Math.Clamp(settings.MaxSlideBlocks, 1, 400);
            double budgetMs = Math.Clamp(settings.SlideBudgetMs, 0.05, 2.0);
            int moved = 0, inspected = 0, totalParticles = 0;

            foreach (var cl in clusters.Values) cl.Reset();

            // Fair round-robin across active 16x16 slide regions (up to 8 moves per region burst) so multiple simultaneous
            // slides or multiplayer diggers never starve one another.
            const int BurstPerRegion = 8;
            while (activeRegions.Count > 0 && moved < maxMoves)
            {
                if (inspected > 0 && watch.Elapsed.TotalMilliseconds >= budgetMs * 0.85)
                    break;

                var activeRk = activeRegions.Dequeue();
                activeRegionSet.Remove(activeRk);
                if (!regionQueues.TryGetValue(activeRk, out var rq) || rq.Count == 0)
                {
                    regionQueues.Remove(activeRk);
                    continue;
                }

                int regionMoved = 0;
                int regionInspected = 0;
                while (rq.Count > 0 && moved < maxMoves && regionMoved < BurstPerRegion && regionInspected < 32)
                {
                    if (inspected > 0 && ((inspected & 3) == 0 || moved > 0) && watch.Elapsed.TotalMilliseconds >= budgetMs * 0.85)
                        break;

                    var cell = rq.Dequeue();
                    totalQueued--;
                    inQueue.Remove(cell);
                    actors.TryGetValue(cell, out var by);
                    actors.Remove(cell);
                    inspected++;
                    regionInspected++;

                    if (cell.Y < 1 || cell.Y >= ba.MapSizeY) continue;
                    probe.Set(cell.X, cell.Y, cell.Z);
                    if (ba.GetChunkAtBlockPos(probe) == null) continue;

                    var blk = ba.GetBlock(probe, BlockLayersAccess.Solid);
                    var baseMat = BaseMaterial(blk);
                    if (baseMat == SlideMaterial.None) { stamped.Remove(cell); continue; }
                    if (IsStampedStable(ba, cell.X, cell.Y, cell.Z, baseMat)) continue;
                    if (!Permitted(probe, by)) continue;

                    var mat = EffectiveMaterial(ba, cell.X, cell.Y, cell.Z, blk);
                    if (mat == SlideMaterial.None) continue;

                    if (!TryFindLanding(ba, cell.X, cell.Y, cell.Z, mat, by, out int tx, out int ty, out int tz))
                        continue;

                    ExecuteMove(ba, cell.X, cell.Y, cell.Z, tx, ty, tz, blk, mat, by);
                    moved++;
                    regionMoved++;
                    TotalMoved++;

                    var rk = (tx >> 4, tz >> 4);
                    if (!clusters.TryGetValue(rk, out var cl)) clusters[rk] = cl = new Cluster();
                    cl.Add(cell.X, cell.Y, cell.Z, tx, ty, tz, mat, blk, ref totalParticles);
                }

                if (rq.Count > 0)
                {
                    if (activeRegionSet.Add(activeRk)) activeRegions.Enqueue(activeRk);
                }
                else
                {
                    regionQueues.Remove(activeRk);
                }
            }

            if (moved > 0)
            {
                long nowMs = api.World.ElapsedMilliseconds;
                bool anyPlayers = api.World.AllOnlinePlayers.Length > 0;
                foreach (var (rk, cl) in clusters)
                {
                    if (cl.Moved == 0) continue;
                    if (anyPlayers && cl.Particles.Count > 0)
                        HeavyWorldSystem.ShowParticles(api, cl.Particles);

                    double inv = 1.0 / cl.Moved;
                    var mid = new Vec3d(cl.SumFromX * inv, cl.SumFromY * inv, cl.SumFromZ * inv);
                    var flow = new Vec3d(cl.SumDx * inv, cl.SumDy * inv, cl.SumDz * inv);

                    if (!clusterSoundMs.TryGetValue(rk, out long prevSfx) || nowMs - prevSfx > 280)
                    {
                        clusterSoundMs[rk] = nowMs;
                        string sfx = cl.LastMat == SlideMaterial.Gravel ? "sounds/block/gravel" : cl.LastMat == SlideMaterial.Sand ? "sounds/block/sand" : "sounds/block/dirt";
                        api.World.PlaySoundAt(new AssetLocation(sfx), mid.X, mid.Y, mid.Z, null, 0.85f, 36, (float)Math.Clamp(cl.Moved / 24.0, 0.35, 1.0));
                    }

                    if (cl.Moved >= 2 && (tickCounter & 1) == 0)
                        PushCaught(mid, flow, cl.Moved, cl.MinX, cl.MinY, cl.MinZ, cl.MaxX, cl.MaxY, cl.MaxZ, nowMs);
                }
                if (clusters.Count > 64) clusters.Clear();
                if (clusterSoundMs.Count > 128) clusterSoundMs.Clear();
                if (hitCooldownMs.Count > 256) hitCooldownMs.Clear();
            }

            LastTickMs = watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>
        /// Finds the steepest legal downhill landing spot (tx, ty, tz) with strictly <c>ty &lt; y</c>.
        /// Handles straight vertical free fall first, then slope relaxation along cardinal &amp; diagonal rays
        /// with full vertical path &amp; claim validation so loose ground can never teleport through roofs or walls.
        /// </summary>
        bool TryFindLanding(IBlockAccessor ba, int x, int y, int z, SlideMaterial mat, IPlayer by, out int tx, out int ty, out int tz)
        {
            tx = x; ty = y; tz = z;
            int maxY = ba.MapSizeY - 1;

            // 1. Free fall / overhang / tunnel roof: void directly underneath.
            if (y > 1)
            {
                probe2.Set(x, y - 1, z);
                if (ba.GetChunkAtBlockPos(probe2) != null && IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)))
                {
                    int landY = y - 1;
                    for (int k = 2; k <= 24 && y - k >= 1; k++)
                    {
                        probe2.Set(x, y - k, z);
                        if (ba.GetChunkAtBlockPos(probe2) == null) break;
                        if (!IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid))) break;
                        if (!Permitted(probe2, by)) break;
                        landY = y - k;
                    }
                    probe2.Set(x, landY, z);
                    if (Permitted(probe2, by))
                    {
                        tx = x; ty = landY; tz = z;
                        return true;
                    }
                    return false;
                }
            }

            // 2. Lateral slope relaxation: top-exposed (y+1 void) or side-exposed loose column.
            bool topExposed = y >= maxY;
            bool looseAbove = false;
            if (!topExposed)
            {
                probe2.Set(x, y + 1, z);
                var upBlk = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                topExposed = IsVoid(upBlk);
                if (!topExposed) looseAbove = BaseMaterial(upBlk) != SlideMaterial.None;
            }
            if (!topExposed && !looseAbove) return false;

            var spec = Specs[(int)mat];
            double bestExcess = 0;
            int bestX = x, bestY = y, bestZ = z;
            int hash = ((x * 73856093) ^ (y * 19349663) ^ (z * 83492791) ^ tickCounter) & 7;

            for (int ri = 0; ri < Rays.Length; ri++)
            {
                int idx = (ri + hash) & 7;
                var ray = Rays[idx];
                int stepX = x + ray.Dx, stepZ = z + ray.Dz;

                if (ray.Diag)
                {
                    probe2.Set(x + ray.Dx, y, z);
                    bool openA = IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)) && Permitted(probe2, by);
                    probe2.Set(x, y, z + ray.Dz);
                    bool openB = IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)) && Permitted(probe2, by);
                    if (!openA && !openB) continue;
                }

                probe2.Set(stepX, y, stepZ);
                if (ba.GetChunkAtBlockPos(probe2) == null) continue;
                if (!IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)) || !Permitted(probe2, by)) continue;

                int maxStep = ray.Diag ? spec.DiagMaxStep : spec.MaxStep;
                int h1 = FindFloorChecked(ba, stepX, y - 1, stepZ, by);
                if (h1 < 0) continue;
                int drop1 = y - h1;

                // 2a. Immediate 1-step steep drop.
                if (drop1 > maxStep)
                {
                    int landY = h1 + 1;
                    probe2.Set(stepX, landY, stepZ);
                    if (landY < y && Permitted(probe2, by))
                    {
                        double excess = (drop1 - maxStep) / ray.StepDist + 0.5;
                        if (excess > bestExcess)
                        {
                            bestExcess = excess;
                            bestX = stepX; bestY = landY; bestZ = stepZ;
                        }
                    }
                    continue;
                }

                // 2b. Multi-block rational slope check (Run steps across vs Rise drop) for top-exposed blocks.
                if (!topExposed) continue;
                int run = ray.Diag ? spec.DiagRun : spec.Run;
                int rise = ray.Diag ? spec.DiagRise : spec.Rise;
                if (run <= 1) continue;

                // Trace down the open surface along k = 2..run, scanning EVERY column from y-1 down so no solid roof/wall or claim can be phased through!
                bool pathClear = true;
                int prevH = h1;
                for (int k = 2; k <= run; k++)
                {
                    int cx = x + ray.Dx * k, cz = z + ray.Dz * k;
                    probe2.Set(cx, y, cz);
                    if (ba.GetChunkAtBlockPos(probe2) == null || !IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid)) || !Permitted(probe2, by))
                    { pathClear = false; break; }

                    // Start strictly at y-1: any roof/wall/claim between prevH+1 and y-1 stops the ray immediately!
                    int hk = FindFloorChecked(ba, cx, y - 1, cz, by);
                    if (hk < 0 || hk >= y || hk > prevH) { pathClear = false; break; }
                    prevH = hk;
                }
                if (!pathClear) continue;

                int dropK = y - prevH;
                if (dropK > rise)
                {
                    int landX = x + ray.Dx * run, landY = prevH + 1, landZ = z + ray.Dz * run;
                    probe2.Set(landX, landY, landZ);
                    if (landY < y && Permitted(probe2, by))
                    {
                        double excess = (double)(dropK - rise) / (run * ray.StepDist);
                        if (excess > bestExcess)
                        {
                            bestExcess = excess;
                            bestX = landX; bestY = landY; bestZ = landZ;
                        }
                    }
                }
            }

            if (bestExcess <= 0) return false;
            tx = bestX; ty = bestY; tz = bestZ;
            return true;
        }

        /// <summary>
        /// Scans downward from <paramref name="startY"/> through void &amp; permitted cells to find the highest solid floor Y.
        /// Returns -1 if hitting an unloaded chunk or a land-claim boundary in the open air column.
        /// </summary>
        int FindFloorChecked(IBlockAccessor ba, int x, int startY, int z, IPlayer by)
        {
            int limit = Math.Max(0, startY - 24);
            for (int y = startY; y >= limit; y--)
            {
                if (y == 0) return 0;
                probe2.Set(x, y, z);
                if (ba.GetChunkAtBlockPos(probe2) == null) return -1;
                if (!IsVoid(ba.GetBlock(probe2, BlockLayersAccess.Solid))) return y;
                if (!Permitted(probe2, by)) return -1;
            }
            return limit;
        }

        static readonly (int Dx, int Dy, int Dz)[] SixFaces = { (0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, -1, 0) };

        void ExecuteMove(IBlockAccessor ba, int fx, int fy, int fz, int tx, int ty, int tz, Block srcBlock, SlideMaterial mat, IPlayer by)
        {
            stamped.Remove((fx, fy, fz));
            stamped.Remove((tx, ty, tz));

            SuppressHooks = true;
            Buildings.SuppressHooks = true;
            try
            {
                probe.Set(fx, fy, fz);
                ba.SetBlock(0, probe);
                probe2.Set(tx, ty, tz);
                ba.SetBlock(srcBlock.Id, probe2);
                if (!HeavyWorldSystem.WaterOn(api.World) && ba.GetBlock(probe2, BlockLayersAccess.Fluid).IsLiquid())
                    ba.SetBlock(0, probe2, BlockLayersAccess.Fluid);

                // Selectively notify non-managed fragile/liquid/BlockEntity neighbors (plants, torches, snow, water)
                // so nothing stays floating, without paying 6x UnstableFalling overhead on adjacent managed sand/stone.
                bool notify = false;
                for (int i = 0; i < 6; i++)
                {
                    int nx = fx + SixFaces[i].Dx, ny = fy + SixFaces[i].Dy, nz = fz + SixFaces[i].Dz;
                    if (ny < 0 || ny >= ba.MapSizeY) continue;
                    probe2.Set(nx, ny, nz);
                    var nb = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                    if (nb.Id != 0 && !IsManaged(nb) && (!nb.SideSolid.All || nb.EntityClass != null || nb.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Snow or EnumBlockMaterial.Leaves))
                    { notify = true; break; }
                    if (ba.GetBlock(probe2, BlockLayersAccess.Fluid).IsLiquid())
                    { notify = true; break; }
                }
                if (notify) ba.TriggerNeighbourBlockUpdate(new BlockPos(fx, fy, fz, 0));
            }
            finally
            {
                SuppressHooks = false;
                Buildings.SuppressHooks = false;
            }

            // Keep HeavyWorld exact water synchronized when sand/soil slides into or away from water (displaces without deleting litres!).
            HeavyWorldSystem.Water?.OnBlockRemoved(new BlockPos(fx, fy, fz, 0), by);
            HeavyWorldSystem.Water?.OnBlockPlaced(new BlockPos(tx, ty, tz, 0), by);

            // Wake moved block (continue rolling if still steep), column above source, and material retrogressive horizon!
            Enqueue(tx, ty, tz, by);
            WakeColumnUp(fx, fy + 1, fz, by);
            WakeRetrogressive(fx, fy, fz, mat, by);
            for (int i = 0; i < 4; i++)
            {
                EnqueueManaged(ba, tx + Rays[i].Dx, ty, tz + Rays[i].Dz, by);
                EnqueueManaged(ba, tx + Rays[i].Dx, ty + 1, tz + Rays[i].Dz, by);
            }

            // Notify Buildings if a crafted structural block directly relied on (fx, fy, fz).
            if (HeavyWorldSystem.Structures is { } st && HeavyWorldSystem.BuildingsOn(api.World))
            {
                for (int i = 0; i < 5; i++)
                {
                    int bx = i < 4 ? fx + Rays[i].Dx : fx;
                    int by2 = i < 4 ? fy : fy + 1;
                    int bz = i < 4 ? fz + Rays[i].Dz : fz;
                    probe2.Set(bx, by2, bz);
                    var nb = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                    if (!Buildings.IsVoid(nb) && !Buildings.IsNatural(nb))
                    {
                        st.OnRemoved(new BlockPos(fx, fy, fz, 0), srcBlock.Id, by);
                        break;
                    }
                }
            }
        }

        // ------------------------------------------------------------ pushing entities & Atlas Core bodies (per-cluster)

        void PushCaught(Vec3d mid, Vec3d flow, int moved, double minX, double minY, double minZ, double maxX, double maxY, double maxZ, long nowMs)
        {
            double flowLen = Math.Sqrt(flow.X * flow.X + flow.Z * flow.Z);
            var dir = flowLen > 0.05 ? new Vec3d(flow.X / flowLen, -0.15, flow.Z / flowLen) : new Vec3d(0, -0.2, 0);
            double strength = Math.Clamp(moved * 0.012, 0.03, 0.20);
            float range = (float)Math.Clamp(Math.Max(maxX - minX, maxZ - minZ) * 0.6 + 3.0, 3.5, 16.0);

            foreach (var e in api.World.GetEntitiesAround(mid, range, range, ent => ent != null && ent.Alive && ent is not EntityItem))
            {
                if (e is EntityPlayer ep && ep.Player?.WorldData?.CurrentGameMode is EnumGameMode.Creative or EnumGameMode.Spectator)
                    continue;
                var p = e.ServerPos;
                if (p.X < minX - 1.5 || p.X > maxX + 1.5 || p.Z < minZ - 1.5 || p.Z > maxZ + 1.5 || p.Y < minY - 1.5 || p.Y > maxY + 2.0)
                    continue;
                double curAlong = e.ServerPos.Motion.X * dir.X + e.ServerPos.Motion.Z * dir.Z;
                if (curAlong < 0.35)
                {
                    double add = Math.Min(strength, 0.35 - curAlong);
                    e.ServerPos.Motion.Add(dir.X * add, 0.02, dir.Z * add);
                    e.Pos.Motion.Add(dir.X * add, 0.02, dir.Z * add);
                }
                if (moved >= 3 && e is EntityAgent && (!hitCooldownMs.TryGetValue(e.EntityId, out long prevHit) || nowMs - prevHit >= EntityHitCooldownMs))
                {
                    hitCooldownMs[e.EntityId] = nowMs;
                    e.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Block, Type = EnumDamageType.Crushing }, (float)Math.Clamp(moved * 0.12, 0.5, 4.0));
                }
            }

            if (atlas == null) return;
            double massKg = moved * 1500.0;
            double slideSpeed = Math.Clamp(1.2 + moved * 0.08, 1.2, 4.0);
            foreach (var body in atlas.GetAllBodies())
            {
                if (body.IsAnchored) continue;
                // Vertical overlap check: never push an airship flying overhead!
                if (body.Position.Y < minY - body.BoundingRadius - 1.0 || body.Position.Y > maxY + body.BoundingRadius + 1.0)
                    continue;
                double r = body.BoundingRadius + range;
                if (body.Position.SquareDistanceTo(mid) > r * r) continue;
                double along = body.LinearVelocity.X * dir.X + body.LinearVelocity.Z * dir.Z;
                if (along >= slideSpeed) continue;
                double maxPush = Math.Min(massKg * 0.15, body.Mass * (slideSpeed - along));
                double impulseMag = Math.Clamp(maxPush, 0.0, 12000.0);
                if (impulseMag > 1.0) body.AddImpulse(new Vec3d(dir.X * impulseMag, 0, dir.Z * impulseMag));
            }
        }

        // ------------------------------------------------------------ claims & persistence

        bool Permitted(BlockPos p, IPlayer by)
        {
            var claims = api.World.Claims;
            if (claims == null) return true;
            if (by == null) return claims.Get(p) is not { Length: > 0 };
            return claims.TestAccess(by, p, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted;
        }

        public void Load()
        {
            stamped.Clear();
            var raw = api.WorldManager.SaveGame?.GetData(StampedKey);
            if (raw != null && raw.Length >= 4)
            {
                using var ms = new MemoryStream(raw);
                using var br = new BinaryReader(ms);
                int n = br.ReadInt32();
                for (int i = 0; i < n && ms.Position + 12 <= ms.Length; i++)
                    stamped.Add((br.ReadInt32(), br.ReadInt32(), br.ReadInt32()));
            }
            var rainRaw = api.WorldManager.SaveGame?.GetData(RainKey);
            if (rainRaw != null && rainRaw.Length >= 8)
            {
                double r = BitConverter.ToDouble(rainRaw, 0);
                if (double.IsFinite(r)) RainHours = Math.Clamp(r, 0, 240);
            }
        }

        public void Save()
        {
            if (api.WorldManager.SaveGame == null) return;
            // Prune stale stamped entries in loaded chunks before persisting.
            var ba = api.World.BlockAccessor;
            List<(int X, int Y, int Z)> stale = null;
            foreach (var k in stamped)
            {
                probe.Set(k.X, k.Y, k.Z);
                if (ba.GetChunkAtBlockPos(probe) == null) continue;
                var m = BaseMaterial(ba.GetBlock(probe, BlockLayersAccess.Solid));
                if (m is not (SlideMaterial.Soil or SlideMaterial.Grass)) (stale ??= new()).Add(k);
            }
            if (stale != null) foreach (var s in stale) stamped.Remove(s);

            using var ms = new MemoryStream(4 + stamped.Count * 12);
            using var bw = new BinaryWriter(ms);
            bw.Write(stamped.Count);
            foreach (var (x, y, z) in stamped) { bw.Write(x); bw.Write(y); bw.Write(z); }
            api.WorldManager.SaveGame.StoreData(StampedKey, ms.ToArray());
            api.WorldManager.SaveGame.StoreData(RainKey, BitConverter.GetBytes(RainHours));
        }
    }
}
