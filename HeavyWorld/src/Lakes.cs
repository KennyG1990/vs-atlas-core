using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HeavyWorld
{
    /// <summary>
    /// Exact-volume water engine for Heavy World (#33, Steps 0-2):
    /// - Exact integer litre conservation (1 full block = 1,000 L; zero floating-point drift over 10,000+ moves).
    /// - One-level <see cref="LakeBody"/> representation with runtime worldgen pond/lock/sea discovery so a 100,000-block
    ///   lake drains through a hole at &lt; 1 ms/tick and sleeps at 0.000 ms/tick at rest, with atomic per-layer visual syncing.
    /// - Cell-by-cell gravity, drop-seeking streams, horizontal equalization, and column-jumping hydrostatic pipe/U-tube
    ///   leveling (including inverted -Y siphons) so joined pools and locks end level and lift floating Atlas Core ships natively.
    /// - Uses standard vanilla <c>game:water-still-1..7</c> / <c>saltwater-still-1..7</c> blocks in the fluid layer so
    ///   buckets, farmland, swimming, freezing, and mod removal stay 100% safe.
    /// </summary>
    public sealed class Lakes
    {
        public const int FullLitres = 1000;
        const double Gravity = 9.81;
        const int MaxQueueCapacity = 65536;
        const int MaxDeferredCapacity = 262144;
        const int PipeSearchCap = 192;
        const int LakePromoteMinBlocks = 48;
        const int SeaDetectCols = 256;
        const int MaxDiscoverCols = 16384;
        const int MaxHeadroomScanCols = 1024;
        const int MaxVisualWritesPerTick = 10;
        const int MaxLakeVisualWritesPerTick = 8;
        const string CellsSaveKey = "heavyworld.water.cells";
        const string LakesSaveKey = "heavyworld.water.lakes";

        static readonly (int Dx, int Dz, BlockFacing OutFace, BlockFacing InFace)[] Card =
        {
            ( 1,  0, BlockFacing.EAST,  BlockFacing.WEST),
            (-1,  0, BlockFacing.WEST,  BlockFacing.EAST),
            ( 0,  1, BlockFacing.SOUTH, BlockFacing.NORTH),
            ( 0, -1, BlockFacing.NORTH, BlockFacing.SOUTH),
        };

        static readonly (int Dx, int Dy, int Dz)[] SixFaces =
        {
            (0, -1, 0), (0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)
        };

        static readonly BlockFacing[] SixOutFacing =
        {
            BlockFacing.DOWN, BlockFacing.UP, BlockFacing.EAST, BlockFacing.WEST, BlockFacing.SOUTH, BlockFacing.NORTH
        };

        static readonly BlockFacing[] SixInFacing =
        {
            BlockFacing.UP, BlockFacing.DOWN, BlockFacing.WEST, BlockFacing.EAST, BlockFacing.NORTH, BlockFacing.SOUTH
        };

        public sealed class Outlet
        {
            public int X, Y, Z;
            public double Area = 1.0;
            /// <summary>Optional target lake id (&gt;= 0) for direct lake-to-lake culvert/lock transfer; -1 spills into free-flow cell (X,Y,Z).</summary>
            public int TargetLakeId = -1;
            /// <summary>When true, water leaving this outlet drains out of the world / into infinite sea without creating free cells.</summary>
            public bool ToSea;
            /// <summary>True when an authorized player opened a culvert across their own claim boundary.</summary>
            public bool OwnerAuthorized;
        }

        /// <summary>
        /// One coherent water body (lake, pond, reservoir, ship lock basin, or ocean frontier) tracked as a single continuous level.
        /// Columns store (MinY, MaxY) so a 100,000-block lake (100x100x10) occupies only 10,000 compact entries (~240 KB).
        /// </summary>
        public sealed class LakeBody
        {
            public readonly int Id;
            public readonly bool IsSalt;
            public readonly bool IsSea;
            public readonly int MinY;
            public readonly int MaxY;
            public readonly Dictionary<(int X, int Z), (int MinY, int MaxY)> Columns;
            public readonly (int X, int Z)[] AllCols;
            public readonly int[] LayerCounts;
            public long CapacityLitres { get; internal set; }
            public long TotalLitres;
            public readonly List<Outlet> Outlets = new();
            internal HashSet<(int X, int Y, int Z)> BlockedCells;

            // Atomic per-layer budgeted visual synchronization state (persisted across save/load).
            internal int SyncedTopY;
            internal int SyncedVisLevel; // 0..7
            internal int TargetTopY;
            internal int TargetVisLevel;
            internal int ActiveSweepY = int.MinValue;
            internal int ActiveSweepBlockId = -1;
            internal int VisualCursor;
            internal bool VisualDirty;

            public double Level
            {
                get
                {
                    if (IsSea) return MaxY + 1.0;
                    if (TotalLitres <= 0) return MinY;
                    long rem = TotalLitres;
                    for (int i = 0; i < LayerCounts.Length; i++)
                    {
                        int area = LayerCounts[i];
                        if (area <= 0) continue;
                        long sliceCap = (long)area * FullLitres;
                        if (rem <= sliceCap)
                            return MinY + i + (double)rem / sliceCap;
                        rem -= sliceCap;
                    }
                    return MaxY + 1.0;
                }
            }

            public LakeBody(int id, Dictionary<(int X, int Z), (int MinY, int MaxY)> columns, long initialLitres, bool isSalt = false, bool isSea = false, HashSet<(int X, int Y, int Z)> blocked = null)
            {
                Id = id;
                IsSalt = isSalt;
                IsSea = isSea;
                Columns = columns;
                AllCols = new (int X, int Z)[columns.Count];
                int idx = 0;

                int minY = int.MaxValue, maxY = int.MinValue;
                foreach (var kv in columns)
                {
                    AllCols[idx++] = kv.Key;
                    if (kv.Value.MinY < minY) minY = kv.Value.MinY;
                    if (kv.Value.MaxY > maxY) maxY = kv.Value.MaxY;
                }
                if (minY > maxY) { minY = 0; maxY = 0; }
                MinY = minY;
                MaxY = maxY;
                BlockedCells = blocked != null && blocked.Count > 0 ? blocked : null;

                LayerCounts = new int[maxY - minY + 1];
                long cap = 0;
                foreach (var kv in columns)
                {
                    for (int y = kv.Value.MinY; y <= kv.Value.MaxY; y++)
                    {
                        if (BlockedCells != null && BlockedCells.Contains((kv.Key.X, y, kv.Key.Z))) continue;
                        LayerCounts[y - minY]++;
                        cap += FullLitres;
                    }
                }
                CapacityLitres = cap;
                TotalLitres = isSea ? cap : Math.Clamp(initialLitres, 0, cap);

                ComputeTargetVisual(out int topY, out int vis);
                SyncedTopY = TargetTopY = topY;
                SyncedVisLevel = TargetVisLevel = vis;
                VisualDirty = false;
            }

            public bool Contains(int x, int y, int z)
            {
                if (y < MinY || y > MaxY) return false;
                if (!Columns.TryGetValue((x, z), out var span) || y < span.MinY || y > span.MaxY) return false;
                return BlockedCells == null || !BlockedCells.Contains((x, y, z));
            }

            internal bool AddBlockedCell(int x, int y, int z, out long overflowLitres)
            {
                overflowLitres = 0;
                if (!Contains(x, y, z)) return false;
                BlockedCells ??= new HashSet<(int, int, int)>();
                if (!BlockedCells.Add((x, y, z))) return false;
                LayerCounts[y - MinY] = Math.Max(0, LayerCounts[y - MinY] - 1);
                CapacityLitres = Math.Max(0, CapacityLitres - FullLitres);
                if (!IsSea && TotalLitres > CapacityLitres)
                {
                    overflowLitres = TotalLitres - CapacityLitres;
                    TotalLitres = CapacityLitres;
                }
                return true;
            }

            internal bool RemoveBlockedCell(int x, int y, int z)
            {
                if (BlockedCells == null || !BlockedCells.Remove((x, y, z))) return false;
                if (!Columns.TryGetValue((x, z), out var span) || y < span.MinY || y > span.MaxY) return false;
                LayerCounts[y - MinY]++;
                CapacityLitres += FullLitres;
                return true;
            }

            public void ComputeTargetVisual(out int topY, out int visLevel)
            {
                if (TotalLitres <= 0) { topY = MinY; visLevel = 0; return; }
                double lvl = Level;
                int y = (int)Math.Floor(lvl);
                double frac = lvl - y;
                if (frac < 1e-6 && y > MinY)
                {
                    topY = Math.Min(MaxY, y - 1);
                    visLevel = 7;
                    return;
                }
                if (y > MaxY) { topY = MaxY; visLevel = 7; return; }
                topY = Math.Clamp(y, MinY, MaxY);
                visLevel = Math.Clamp((int)Math.Ceiling(frac * 7.0), 1, 7);
            }

            public bool HasActiveOutlets()
            {
                if (Outlets.Count == 0) return false;
                double lvl = Level;
                for (int i = 0; i < Outlets.Count; i++)
                {
                    var o = Outlets[i];
                    if (o.TargetLakeId >= 0) return true;
                    if ((IsSea || TotalLitres > 0) && lvl > o.Y + 0.005) return true;
                }
                return false;
            }
        }

        sealed class ChunkLakeResync
        {
            public int LakeId;
            public int Cx, Cz;
            public (int X, int Z)[] Cols;
            public int ColIndex;
            public int Y;
        }

        readonly ICoreServerAPI api;
        readonly Settings settings;
        readonly long tickListenerId;

        // Water block IDs indexed 0..7 (0 = air, 1..7 = water-still-1..7).
        readonly int[] freshIds = new int[8];
        readonly int[] saltIds = new int[8];
        bool idsResolved;

        // Tier 1: one-level lakes.
        readonly Dictionary<int, LakeBody> lakes = new();
        readonly HashSet<int> activeLakes = new();
        readonly Dictionary<(int Cx, int Cz), List<int>> lakesByChunk = new();
        readonly Dictionary<(int Cx, int Cz), HashSet<int>> waitingLakesByChunk = new();
        readonly Dictionary<(int X, int Y, int Z), List<int>> lakesByOutlet = new();
        readonly Queue<ChunkLakeResync> chunkResyncQueue = new();
        readonly HashSet<(int LakeId, int Cx, int Cz)> queuedChunkResyncs = new();
        readonly HashSet<(int X, int Y, int Z)> scoopedThisTick = new();
        readonly HashSet<(int X, int Y, int Z)> pouredThisTick = new();
        int nextLakeId = 1;

        // Tier 2: exact-litre cell solver with fair regional round-robin queue + deferred overflow.
        readonly Dictionary<(int X, int Y, int Z), int> cells = new();
        readonly HashSet<(int X, int Y, int Z)> saltCells = new();
        readonly Dictionary<(int Rx, int Rz), Queue<(int X, int Y, int Z)>> regionQueues = new();
        readonly Queue<(int Rx, int Rz)> activeRegions = new();
        readonly HashSet<(int Rx, int Rz)> activeRegionSet = new();
        readonly HashSet<(int X, int Y, int Z)> inQueue = new();
        readonly Queue<(int X, int Y, int Z)> deferredOverflow = new();
        readonly HashSet<(int X, int Y, int Z)> inOverflow = new();
        readonly Dictionary<(int X, int Y, int Z), IPlayer> actors = new();
        readonly Dictionary<(int Cx, int Cz), HashSet<(int X, int Y, int Z)>> waitingOnChunk = new();
        int totalQueued;

        // Scratch collections for zero-alloc hot loops.
        readonly BlockPos probe = new(0);
        readonly BlockPos probe2 = new(0);
        readonly BlockPos probe3 = new(0);
        readonly BlockPos claimA = new(0);
        readonly BlockPos claimB = new(0);
        readonly Stopwatch watch = new();
        readonly Queue<(int X, int Y, int Z)> pipeBfs = new();
        readonly HashSet<(int X, int Y, int Z)> pipeVisited = new();
        readonly Dictionary<(int X, int Y, int Z), int> pendingVis = new();
        bool batchingVis;

        [ThreadStatic] public static bool SuppressHooks;
        [ThreadStatic] static BlockPos lavaProbe;

        public double LastTickMs { get; private set; }
        public long TotalMoves { get; private set; }
        public long TotalLitresMoved { get; private set; }
        public int ActiveCellCount => totalQueued + deferredOverflow.Count;
        public int TrackedCellCount => cells.Count;
        public int LakeCount => lakes.Count;
        public int ActiveLakeCount => activeLakes.Count;
        public bool Busy => totalQueued > 0 || deferredOverflow.Count > 0 || activeLakes.Count > 0 || chunkResyncQueue.Count > 0;
        internal IBlockAccessor ServerAccessor => api.World.BlockAccessor;

        public Lakes(ICoreServerAPI api, Settings settings)
        {
            (this.api, this.settings) = (api, settings);
            tickListenerId = api.Event.RegisterGameTickListener(Tick, 50);
            api.Event.ChunkColumnLoaded += OnChunkColumnLoaded;
        }

        public void Dispose()
        {
            api.Event.UnregisterGameTickListener(tickListenerId);
            api.Event.ChunkColumnLoaded -= OnChunkColumnLoaded;
        }

        void EnsureIds()
        {
            if (idsResolved) return;
            idsResolved = true;
            for (int lvl = 1; lvl <= 7; lvl++)
            {
                freshIds[lvl] = api.World.GetBlock(new AssetLocation("game:water-still-" + lvl))?.Id ?? 0;
                saltIds[lvl] = api.World.GetBlock(new AssetLocation("game:saltwater-still-" + lvl))?.Id ?? freshIds[lvl];
            }
        }

        // ------------------------------------------------------------ liquid classification & Harmony suppression

        public static bool IsManagedWater(Block b)
        {
            if (b == null || b.Id == 0 || b.BlockMaterial != EnumBlockMaterial.Water) return false;
            string lc = b.LiquidCode;
            return lc == "water" || lc == "saltwater";
        }

        public static bool IsSaltWater(Block b) => b != null && b.LiquidCode == "saltwater";

        static bool HasAdjacentLava(IBlockAccessor ba, int x, int y, int z)
        {
            var p = lavaProbe ??= new BlockPos(0);
            for (int i = 0; i < 6; i++)
            {
                int ny = y + SixFaces[i].Dy;
                if (ny < 0 || ny >= ba.MapSizeY) continue;
                p.Set(x + SixFaces[i].Dx, ny, z + SixFaces[i].Dz);
                if (ba.GetChunkAtBlockPos(p) == null) continue;
                var f = ba.GetBlock(p, BlockLayersAccess.Fluid);
                if (f != null && f.BlockMaterial == EnumBlockMaterial.Lava) return true;
            }
            return false;
        }

        /// <summary>
        /// Harmony prefix suppressing vanilla FiniteSpreadingLiquid copying for managed water while waking our exact solver.
        /// Lava is NOT managed water, so lava's own BlockBehaviorFiniteSpreadingLiquid still runs obsidian/basalt collisions
        /// without ever re-enabling vanilla infinite water copying!
        /// </summary>
        public static bool SuppressVanillaNeighbour(IWorldAccessor world, BlockPos pos, BlockPos neibpos, ref EnumHandling handled)
        {
            if (world == null || pos == null || pos.dimension != 0 || !HeavyWorldSystem.WaterOn(world)) return true;
            if (world.Side == EnumAppSide.Server && HeavyWorldSystem.Water == null) return true;
            var ba = world.BlockAccessor;
            var blk = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (!IsManagedWater(blk)) return true;
            if (world.Side == EnumAppSide.Server && !SuppressHooks)
            {
                if (HasAdjacentLava(ba, pos.X, pos.Y, pos.Z))
                    HeavyWorldSystem.Water.NotifyAdjacentLava(ba, pos.X, pos.Y, pos.Z);
                HeavyWorldSystem.Water.HandleExternalFluidChange(ba, pos, neibpos);
                HeavyWorldSystem.Water.WakeFromWorld(pos);
            }
            handled = EnumHandling.PreventDefault;
            return false;
        }

        /// <summary>
        /// Reconciles external vanilla fluid-layer writes (e.g., wooden bucket scoop or pour) on tracked
        /// <see cref="LakeBody"/> volumes and partial <see cref="cells"/> so integer litre conservation holds (R2-M2).
        /// </summary>
        public void HandleExternalFluidChange(IBlockAccessor ba, BlockPos pos, BlockPos neibpos)
        {
            EnsureIds();
            if (neibpos != null && neibpos.dimension == 0 && neibpos.Y >= 1 && neibpos.Y < ba.MapSizeY)
                ReconcileExternalFluidAt(ba, neibpos.X, neibpos.Y, neibpos.Z);
            if (pos != null && pos.dimension == 0 && pos.Y >= 1 && pos.Y < ba.MapSizeY)
                ReconcileExternalFluidAt(ba, pos.X, pos.Y, pos.Z);
        }

        void ReconcileExternalFluidAt(IBlockAccessor ba, int x, int y, int z)
        {
            var k = (x, y, z);
            if (pendingVis.ContainsKey(k)) return;
            probe3.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe3) == null || !CanOccupy(ba, probe3)) return;
            var fl = ba.GetBlock(probe3, BlockLayersAccess.Fluid);

            if (fl == null || fl.Id == 0)
            {
                if (FindLakeAt(x, y, z) is { } scoopedLake)
                {
                    if (!scoopedLake.IsSea && y <= scoopedLake.SyncedTopY && y <= scoopedLake.TargetTopY && scoopedLake.TotalLitres > 0 && scoopedThisTick.Add(k))
                    {
                        int take = (int)Math.Min(FullLitres, scoopedLake.TotalLitres);
                        scoopedLake.TotalLitres -= take;
                        MarkLakeVisualChanged(scoopedLake);
                        activeLakes.Add(scoopedLake.Id);
                        scoopedLake.ComputeTargetVisual(out int topY, out int vis);
                        int cellVis = y < topY ? 7 : (y == topY ? vis : 0);
                        WriteVisualCell(ba, x, y, z, cellVis, scoopedLake.IsSalt);
                    }
                }
                else if (cells.TryGetValue(k, out int oldAmt) && oldAmt > 0 && scoopedThisTick.Add(k))
                {
                    cells.Remove(k);
                    saltCells.Remove(k);
                    WakeNeighbours(x, y, z, null);
                }
                return;
            }

            if (IsManagedWater(fl) && fl.LiquidLevel >= 7)
            {
                bool salt = IsSaltWater(fl);
                if (FindLakeAt(x, y, z) is { } pouredLake)
                {
                    if (!pouredLake.IsSea && y > pouredLake.SyncedTopY && y > pouredLake.TargetTopY && pouredThisTick.Add(k))
                    {
                        long room = pouredLake.CapacityLitres - pouredLake.TotalLitres;
                        int add = (int)Math.Min(FullLitres, Math.Max(0L, room));
                        pouredLake.TotalLitres += add;
                        int overflow = FullLitres - add;
                        MarkLakeVisualChanged(pouredLake);
                        activeLakes.Add(pouredLake.Id);
                        pouredLake.ComputeTargetVisual(out int topY, out int vis);
                        int cellVis = y < topY ? 7 : (y == topY ? vis : 0);
                        WriteVisualCell(ba, x, y, z, cellVis, pouredLake.IsSalt);
                        if (overflow > 0) DisplaceWater(ba, x, y, z, overflow, salt, null, clearOrigin: false);
                    }
                }
                else if (cells.TryGetValue(k, out int oldL) && oldL > 0 && LitresToVis(oldL) < 7 && pouredThisTick.Add(k))
                {
                    // Visual block jumped from 1..6 to 7 outside SuppressHooks (bucket pour onto partial cell): conserve oldL + 1000!
                    cells[k] = FullLitres;
                    if (salt) saltCells.Add(k);
                    Enqueue(x, y, z);
                    DisplaceWater(ba, x, y, z, oldL, salt, null, clearOrigin: false);
                }
            }
        }

        public static bool SuppressVanillaTick(IWorldAccessor world, BlockPos pos)
        {
            if (world == null || pos == null || pos.dimension != 0 || !HeavyWorldSystem.WaterOn(world)) return true;
            if (world.Side == EnumAppSide.Server && HeavyWorldSystem.Water == null) return true;
            var ba = world.BlockAccessor;
            var blk = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (!IsManagedWater(blk)) return true;
            if (world.Side == EnumAppSide.Server && !SuppressHooks)
                HeavyWorldSystem.Water.WakeFromWorld(pos);
            return false;
        }

        void NotifyAdjacentLava(IBlockAccessor ba, int x, int y, int z)
        {
            for (int i = 0; i < 6; i++)
            {
                int nx = x + SixFaces[i].Dx, ny = y + SixFaces[i].Dy, nz = z + SixFaces[i].Dz;
                if (ny < 0 || ny >= ba.MapSizeY) continue;
                probe3.Set(nx, ny, nz);
                if (ba.GetChunkAtBlockPos(probe3) == null) continue;
                var f = ba.GetBlock(probe3, BlockLayersAccess.Fluid);
                if (f != null && f.BlockMaterial == EnumBlockMaterial.Lava)
                    ba.TriggerNeighbourBlockUpdate(new BlockPos(nx, ny, nz, 0));
            }
        }

        // ------------------------------------------------------------ lake management & runtime discovery (Steps 0 & 2)

        /// <summary>Registers a rectangular water lake/basin as a single-level <see cref="LakeBody"/> without per-block world writes.</summary>
        public LakeBody RegisterBoxLake(int minX, int maxX, int minY, int maxY, int minZ, int maxZ, long initialLitres, bool isSalt = false, bool isSea = false, bool syncWorldNow = false)
        {
            EnsureIds();
            var cols = new Dictionary<(int, int), (int, int)>((maxX - minX + 1) * (maxZ - minZ + 1));
            for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                    cols[(x, z)] = (minY, maxY);
            return RegisterLake(cols, initialLitres, isSalt, isSea, syncWorldNow);
        }

        public LakeBody RegisterLake(Dictionary<(int X, int Z), (int MinY, int MaxY)> columns, long initialLitres, bool isSalt = false, bool isSea = false, bool syncWorldNow = false, HashSet<(int X, int Y, int Z)> blocked = null)
        {
            EnsureIds();
            var lake = new LakeBody(nextLakeId++, columns, initialLitres, isSalt, isSea, blocked);
            lakes[lake.Id] = lake;
            IndexLakeChunks(lake);
            // Ensure no cell inside this lake is double-tracked in Tier 2 cells.
            foreach (var kv in columns)
                for (int y = kv.Value.MinY; y <= kv.Value.MaxY; y++)
                {
                    var k = (kv.Key.X, y, kv.Key.Z);
                    if (cells.Remove(k)) saltCells.Remove(k);
                }
            if (syncWorldNow) SyncWholeLakeNow(lake);
            return lake;
        }

        void IndexLakeChunks(LakeBody lake)
        {
            var seen = new HashSet<(int, int)>();
            for (int i = 0; i < lake.AllCols.Length; i++)
            {
                var col = lake.AllCols[i];
                var ck = (col.X >> 5, col.Z >> 5);
                if (!seen.Add(ck)) continue;
                if (!lakesByChunk.TryGetValue(ck, out var list)) lakesByChunk[ck] = list = new List<int>();
                if (!list.Contains(lake.Id)) list.Add(lake.Id);
            }
        }

        public void RemoveLake(int lakeId)
        {
            if (!lakes.Remove(lakeId, out var lake)) return;
            activeLakes.Remove(lakeId);
            foreach (var list in lakesByChunk.Values) list.Remove(lakeId);
            foreach (var set in waitingLakesByChunk.Values) set.Remove(lakeId);
            foreach (var other in lakes.Values) other.Outlets.RemoveAll(o => o.TargetLakeId == lakeId);
        }

        public LakeBody GetLake(int lakeId) => lakes.TryGetValue(lakeId, out var l) ? l : null;

        public LakeBody FindLakeAt(int x, int y, int z)
        {
            if (!lakesByChunk.TryGetValue((x >> 5, z >> 5), out var list)) return null;
            for (int i = 0; i < list.Count; i++)
                if (lakes.TryGetValue(list[i], out var l) && l.Contains(x, y, z)) return l;
            return null;
        }

        /// <summary>
        /// Runtime discovery for real worldgen ponds, lakes, canal locks, and open ocean (Rule 2 &amp; Rule 3).
        /// Called automatically when a solid bank/sluice block adjacent to untracked vanilla water is removed.
        /// Promotes connected bodies &gt;= <see cref="LakePromoteMinBlocks"/> to a <see cref="LakeBody"/> (or <c>IsSea</c>
        /// when saltwater meets the endless sea at <c>SeaLevel - 1</c>), while leaving small puddles to Tier 2 cells.
        /// </summary>
        public LakeBody TryDiscoverLakeAt(IBlockAccessor ba, int startX, int startY, int startZ, BlockPos brokenPos = null)
        {
            if (startY < 1 || startY >= ba.MapSizeY) return null;
            if (FindLakeAt(startX, startY, startZ) is { } existing) return existing;
            if (cells.ContainsKey((startX, startY, startZ))) return null;

            probe.Set(startX, startY, startZ);
            if (ba.GetChunkAtBlockPos(probe) == null) return null;
            var startFl = ba.GetBlock(probe, BlockLayersAccess.Fluid);
            if (!IsManagedWater(startFl)) return null;
            bool isSalt = IsSaltWater(startFl);
            int seaTop = api.World.SeaLevel - 1;

            var cols = new Dictionary<(int X, int Z), (int MinY, int MaxY)>();
            var visitedCols = new HashSet<(int X, int Z)>();
            var q = new Queue<(int X, int Y, int Z)>();
            long totalLitres = 0;
            int totalBlocks = 0;
            int seaLevelSaltCols = 0;
            bool hitUnloadedSea = false;
            int globalWaterTopY = startY;

            visitedCols.Add((startX, startZ));
            q.Enqueue((startX, startY, startZ));

            while (q.Count > 0 && cols.Count < MaxDiscoverCols)
            {
                var (cx, seedY, cz) = q.Dequeue();
                if (FindLakeAt(cx, seedY, cz) != null || cells.ContainsKey((cx, seedY, cz))) continue;

                int lo = seedY, hi = seedY;
                while (lo - 1 >= 1)
                {
                    probe2.Set(cx, lo - 1, cz);
                    if (!CanOccupy(ba, probe2) || HasBarrier(ba, cx, lo, cz, BlockFacing.DOWN, cx, lo - 1, cz, BlockFacing.UP)) break;
                    var f = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                    if (!IsManagedWater(f) || FindLakeAt(cx, lo - 1, cz) != null) break;
                    lo--;
                }
                while (hi + 1 < ba.MapSizeY)
                {
                    probe2.Set(cx, hi + 1, cz);
                    if (!CanOccupy(ba, probe2) || HasBarrier(ba, cx, hi, cz, BlockFacing.UP, cx, hi + 1, cz, BlockFacing.DOWN)) break;
                    var f = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                    if (!IsManagedWater(f) || FindLakeAt(cx, hi + 1, cz) != null) break;
                    hi++;
                }

                cols[(cx, cz)] = (lo, hi);
                if (hi > globalWaterTopY) globalWaterTopY = hi;
                for (int y = lo; y <= hi; y++)
                {
                    probe2.Set(cx, y, cz);
                    var f = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                    totalLitres += VisToLitres(f.LiquidLevel);
                    totalBlocks++;
                }

                if (isSalt && hi == seaTop)
                {
                    seaLevelSaltCols++;
                    if (seaLevelSaltCols >= SeaDetectCols) break;
                }

                for (int i = 0; i < 4; i++)
                {
                    int nx = cx + Card[i].Dx, nz = cz + Card[i].Dz;
                    if (!visitedCols.Add((nx, nz))) continue;
                    int sampleY = Math.Clamp(seedY, lo, hi);
                    probe2.Set(nx, sampleY, nz);
                    if (ba.GetChunkAtBlockPos(probe2) == null)
                    {
                        if (isSalt && hi == seaTop) hitUnloadedSea = true;
                        continue;
                    }
                    int foundY = -1;
                    int[] tryYs = hi == sampleY ? new[] { sampleY } : new[] { sampleY, hi, lo };
                    for (int ti = 0; ti < tryYs.Length; ti++)
                    {
                        int ty = tryYs[ti];
                        probe2.Set(nx, ty, nz);
                        if (!CanOccupy(ba, probe2) || HasBarrier(ba, cx, ty, cz, Card[i].OutFace, nx, ty, nz, Card[i].InFace)) continue;
                        var nf = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                        if (IsManagedWater(nf) && FindLakeAt(nx, ty, nz) == null && !cells.ContainsKey((nx, ty, nz)))
                        {
                            foundY = ty;
                            break;
                        }
                    }
                    if (foundY >= 0) q.Enqueue((nx, foundY, nz));
                }
            }

            bool detectedSea = isSalt && (seaLevelSaltCols >= SeaDetectCols || (hitUnloadedSea && seaLevelSaltCols >= 16));
            if (detectedSea)
            {
                var seaCols = new Dictionary<(int, int), (int, int)>(cols.Count);
                foreach (var kv in cols)
                    seaCols[kv.Key] = (kv.Value.MinY, Math.Max(kv.Value.MaxY, seaTop));
                return RegisterLake(seaCols, 0, isSalt: true, isSea: true, syncWorldNow: false);
            }

            // R2-C2: Never register a truncated half-lake cliff if an enormous freshwater body exceeded MaxDiscoverCols!
            if (q.Count > 0) return null;
            if (totalBlocks < LakePromoteMinBlocks) return null;

            // R2-C2: Perimeter-only headroom scan (compact basins <= MaxHeadroomScanCols), skipping brokenPos sluice.
            if (cols.Count <= MaxHeadroomScanCols)
            {
                var perimWalls = new List<(int Nx, int Nz)>();
                var seenWall = new HashSet<(int, int)>();
                foreach (var kv in cols)
                {
                    int cx = kv.Key.X, cz = kv.Key.Z;
                    for (int i = 0; i < 4; i++)
                    {
                        int nx = cx + Card[i].Dx, nz = cz + Card[i].Dz;
                        if (!cols.ContainsKey((nx, nz)) && seenWall.Add((nx, nz)))
                            perimWalls.Add((nx, nz));
                    }
                }

                int headroom = globalWaterTopY;
                for (int upY = globalWaterTopY + 1; upY <= Math.Min(ba.MapSizeY - 2, globalWaterTopY + 12); upY++)
                {
                    bool enclosed = true;
                    for (int i = 0; i < perimWalls.Count; i++)
                    {
                        var (wx, wz) = perimWalls[i];
                        if (brokenPos != null && wx == brokenPos.X && upY == brokenPos.Y && wz == brokenPos.Z) continue;
                        probe3.Set(wx, upY, wz);
                        if (ba.GetChunkAtBlockPos(probe3) == null || CanOccupy(ba, probe3)) { enclosed = false; break; }
                    }
                    if (!enclosed) break;
                    foreach (var kv in cols)
                    {
                        probe2.Set(kv.Key.X, upY, kv.Key.Z);
                        if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)) { enclosed = false; break; }
                    }
                    if (!enclosed) break;
                    headroom = upY;
                }
                if (headroom > globalWaterTopY)
                {
                    var raised = new Dictionary<(int, int), (int, int)>(cols.Count);
                    foreach (var kv in cols)
                        raised[kv.Key] = (kv.Value.MinY, Math.Max(kv.Value.MaxY, headroom));
                    cols = raised;
                }
            }

            return RegisterLake(cols, totalLitres, isSalt: isSalt, isSea: false, syncWorldNow: false);
        }

        /// <summary>Opens a drain hole on a lake, waking it immediately.</summary>
        public void OpenOutlet(int lakeId, int x, int y, int z, double area = 1.0, int targetLakeId = -1, bool toSea = false, bool ownerAuthorized = false)
        {
            if (!lakes.TryGetValue(lakeId, out var lake)) return;
            for (int i = 0; i < lake.Outlets.Count; i++)
            {
                var e = lake.Outlets[i];
                if (e.X == x && e.Y == y && e.Z == z && e.TargetLakeId == targetLakeId)
                {
                    e.Area = Math.Max(e.Area, area);
                    e.ToSea |= toSea;
                    e.OwnerAuthorized |= ownerAuthorized;
                    activeLakes.Add(lakeId);
                    return;
                }
            }
            lake.Outlets.Add(new Outlet { X = x, Y = y, Z = z, Area = area, TargetLakeId = targetLakeId, ToSea = toSea, OwnerAuthorized = ownerAuthorized });
            IndexLakeOutlet(lakeId, x, y, z);
            activeLakes.Add(lakeId);
            if (targetLakeId >= 0 && lakes.ContainsKey(targetLakeId)) activeLakes.Add(targetLakeId);
        }

        void IndexLakeOutlet(int lakeId, int x, int y, int z)
        {
            var ok = (x, y, z);
            if (!lakesByOutlet.TryGetValue(ok, out var list)) lakesByOutlet[ok] = list = new List<int>();
            if (!list.Contains(lakeId)) list.Add(lakeId);
        }

        void WakeOutletLakes(int x, int y, int z)
        {
            if (lakesByOutlet.TryGetValue((x, y, z), out var list))
                for (int i = 0; i < list.Count; i++)
                    if (lakes.ContainsKey(list[i])) activeLakes.Add(list[i]);
        }

        public void CloseOutlet(int lakeId, int x, int y, int z)
        {
            if (!lakes.TryGetValue(lakeId, out var lake)) return;
            lake.Outlets.RemoveAll(o => o.X == x && o.Y == y && o.Z == z);
            if (lakesByOutlet.TryGetValue((x, y, z), out var list))
            {
                list.Remove(lakeId);
                if (list.Count == 0) lakesByOutlet.Remove((x, y, z));
            }
        }

        /// <summary>Connects two lakes/locks via a reversible culvert/sluice at (x, y, z) so they equalize to the exact same level.</summary>
        public void ConnectLakes(int lakeA, int lakeB, int x, int y, int z, double area = 1.0, bool ownerAuthorized = false)
        {
            OpenOutlet(lakeA, x, y, z, area, targetLakeId: lakeB, ownerAuthorized: ownerAuthorized);
            OpenOutlet(lakeB, x, y, z, area, targetLakeId: lakeA, ownerAuthorized: ownerAuthorized);
        }

        /// <summary>Synchronously paints a small lake/lock into the world fluid layer (respecting solid blocks).</summary>
        public void SyncWholeLakeNow(LakeBody lake)
        {
            EnsureIds();
            var ba = api.World.GetBlockAccessorBulkUpdate(true, false);
            var readBa = api.World.BlockAccessor;
            lake.ComputeTargetVisual(out int topY, out int vis);
            int fullId = lake.IsSalt ? saltIds[7] : freshIds[7];
            int topId = vis > 0 ? (lake.IsSalt ? saltIds[vis] : freshIds[vis]) : 0;
            SuppressHooks = true;
            try
            {
                foreach (var kv in lake.Columns)
                {
                    int x = kv.Key.X, z = kv.Key.Z;
                    for (int y = kv.Value.MinY; y <= kv.Value.MaxY; y++)
                    {
                        if (!lake.Contains(x, y, z)) continue;
                        var p = new BlockPos(x, y, z, 0);
                        if (readBa.GetChunkAtBlockPos(p) == null || !CanOccupy(readBa, p)) continue;
                        int id = y < topY ? fullId : (y == topY ? topId : 0);
                        ba.SetBlock(id, p, BlockLayersAccess.Fluid);
                    }
                }
                ba.Commit();
            }
            finally { SuppressHooks = false; }
            lake.SyncedTopY = lake.TargetTopY = topY;
            lake.SyncedVisLevel = lake.TargetVisLevel = vis;
            lake.ActiveSweepY = int.MinValue;
            lake.ActiveSweepBlockId = -1;
            lake.VisualDirty = false;
            lake.VisualCursor = 0;
        }

        // ------------------------------------------------------------ exact cell API & world hooks

        public int GetCellLitres(int x, int y, int z) => cells.TryGetValue((x, y, z), out int v) ? v : 0;

        /// <summary>Places an exact integer amount of water (0..1000 L) at (x, y, z) and wakes it.</summary>
        public void SetCellLitres(int x, int y, int z, int litres, bool isSalt = false, IPlayer by = null)
        {
            EnsureIds();
            litres = Math.Clamp(litres, 0, FullLitres);
            var k = (x, y, z);
            int prev = cells.TryGetValue(k, out int p) ? p : 0;
            if (litres == 0) { cells.Remove(k); saltCells.Remove(k); }
            else { cells[k] = litres; if (isSalt) saltCells.Add(k); else saltCells.Remove(k); }

            int prevVis = LitresToVis(prev);
            int newVis = LitresToVis(litres);
            if (prevVis != newVis) WriteVisualCell(api.World.BlockAccessor, x, y, z, newVis, isSalt);

            if (litres > 0) Enqueue(x, y, z, by);
            WakeNeighbours(x, y, z, by);
        }

        /// <summary>Total litres stored across all tracked free-flow cells inside an axis-aligned box.</summary>
        public long SumCellLitresInBox(int minX, int maxX, int minY, int maxY, int minZ, int maxZ)
        {
            long sum = 0;
            foreach (var kv in cells)
            {
                var p = kv.Key;
                if (p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY && p.Z >= minZ && p.Z <= maxZ)
                    sum += kv.Value;
            }
            return sum;
        }

        /// <summary>Total litres across all non-sea lakes plus all tracked free-flow cells.</summary>
        public long TotalWorldLitres()
        {
            long sum = 0;
            foreach (var l in lakes.Values) if (!l.IsSea) sum += l.TotalLitres;
            foreach (var v in cells.Values) sum += v;
            return sum;
        }

        public void ClearAll()
        {
            lakes.Clear();
            activeLakes.Clear();
            lakesByChunk.Clear();
            waitingLakesByChunk.Clear();
            lakesByOutlet.Clear();
            chunkResyncQueue.Clear();
            queuedChunkResyncs.Clear();
            scoopedThisTick.Clear();
            pouredThisTick.Clear();
            cells.Clear();
            saltCells.Clear();
            ClearQueues();
            waitingOnChunk.Clear();
        }

        public void OnBlockRemoved(BlockPos pos, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.WaterOn(api.World)) return;
            EnsureIds();
            var ba = api.World.BlockAccessor;

            // R2-M1: Restore visual fluid immediately when breaking a previously blocked underwater lake cell,
            // and never register a spurious self-outlet for that lake at pos!
            int restoredInLakeId = -1;
            if (lakesByChunk.TryGetValue((pos.X >> 5, pos.Z >> 5), out var chunkLakes))
            {
                for (int i = 0; i < chunkLakes.Count; i++)
                {
                    if (lakes.TryGetValue(chunkLakes[i], out var l) && l.RemoveBlockedCell(pos.X, pos.Y, pos.Z))
                    {
                        restoredInLakeId = l.Id;
                        l.ComputeTargetVisual(out int topY, out int vis);
                        int cellVis = pos.Y < topY ? 7 : (pos.Y == topY ? vis : 0);
                        WriteVisualCell(ba, pos.X, pos.Y, pos.Z, cellVis, l.IsSalt);
                        MarkLakeVisualChanged(l);
                        activeLakes.Add(l.Id);
                    }
                }
            }

            // Check existing adjacent LakeBodies and automatically discover any untouched worldgen pond/lake/sea!
            LakeBody firstLake = null, secondLake = null;
            int fAdjX = pos.X, fAdjY = pos.Y, fAdjZ = pos.Z;
            int sAdjX = pos.X, sAdjY = pos.Y, sAdjZ = pos.Z;
            for (int i = 0; i < 6; i++)
            {
                int nx = pos.X + SixFaces[i].Dx, ny = pos.Y + SixFaces[i].Dy, nz = pos.Z + SixFaces[i].Dz;
                var l = FindLakeAt(nx, ny, nz) ?? TryDiscoverLakeAt(ba, nx, ny, nz, pos);
                if (l == null || l.Id == restoredInLakeId) continue;
                if (firstLake == null) { firstLake = l; fAdjX = nx; fAdjY = ny; fAdjZ = nz; }
                else if (l.Id != firstLake.Id && secondLake == null) { secondLake = l; sAdjX = nx; sAdjY = ny; sAdjZ = nz; }
            }
            // R2-C4: Enforce land-claim checks before opening or connecting LakeBody outlets!
            if (firstLake != null && secondLake != null)
            {
                if (PermittedTransfer(fAdjX, fAdjY, fAdjZ, pos.X, pos.Y, pos.Z, by)
                    && PermittedTransfer(sAdjX, sAdjY, sAdjZ, pos.X, pos.Y, pos.Z, by)
                    && PermittedTransfer(fAdjX, fAdjY, fAdjZ, sAdjX, sAdjY, sAdjZ, by))
                {
                    ConnectLakes(firstLake.Id, secondLake.Id, pos.X, pos.Y, pos.Z, 1.0, ownerAuthorized: by != null);
                }
            }
            else if (firstLake != null)
            {
                if (PermittedTransfer(fAdjX, fAdjY, fAdjZ, pos.X, pos.Y, pos.Z, by))
                    OpenOutlet(firstLake.Id, pos.X, pos.Y, pos.Z, 1.0, ownerAuthorized: by != null);
            }

            WakeNeighbours(pos.X, pos.Y, pos.Z, by);
            for (int i = 0; i < 6; i++)
                SeedFromWorldIfWater(ba, pos.X + SixFaces[i].Dx, pos.Y + SixFaces[i].Dy, pos.Z + SixFaces[i].Dz, by);
        }

        public void OnBlockPlaced(BlockPos pos, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.WaterOn(api.World)) return;
            EnsureIds();
            var ba = api.World.BlockAccessor;
            var solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (solid != null && solid.Id != 0 && solid.DisplacesLiquids(ba, pos))
            {
                // Plug any adjacent lake outlet.
                for (int i = 0; i < 6; i++)
                {
                    var l = FindLakeAt(pos.X + SixFaces[i].Dx, pos.Y + SixFaces[i].Dy, pos.Z + SixFaces[i].Dz);
                    if (l != null) CloseOutlet(l.Id, pos.X, pos.Y, pos.Z);
                }

                // If solid block was placed INSIDE a LakeBody, shrink that lake's capacity and displace overflow cleanly!
                if (FindLakeAt(pos.X, pos.Y, pos.Z) is { } insideLake)
                {
                    if (insideLake.AddBlockedCell(pos.X, pos.Y, pos.Z, out long overflow))
                    {
                        WriteVisualCell(ba, pos.X, pos.Y, pos.Z, 0, insideLake.IsSalt);
                        if (overflow > 0)
                            DisplaceWater(ba, pos.X, pos.Y, pos.Z, (int)Math.Min(int.MaxValue, overflow), insideLake.IsSalt, by);
                        MarkLakeVisualChanged(insideLake);
                        activeLakes.Add(insideLake.Id);
                    }
                }
                // Otherwise displace any tracked (or untracked finite) water cell at pos into reachable open cells!
                else if (cells.TryGetValue((pos.X, pos.Y, pos.Z), out int displaced) && displaced > 0)
                {
                    bool salt = saltCells.Contains((pos.X, pos.Y, pos.Z));
                    DisplaceWater(ba, pos.X, pos.Y, pos.Z, displaced, salt, by);
                }
                else
                {
                    var fl = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                    if (IsManagedWater(fl) && !LooksLikeOpenOcean(ba, pos.X, pos.Y, pos.Z, fl))
                    {
                        int amt = VisToLitres(fl.LiquidLevel);
                        if (amt > 0) DisplaceWater(ba, pos.X, pos.Y, pos.Z, amt, IsSaltWater(fl), by);
                    }
                }
            }
            SeedFromWorldIfWater(ba, pos.X, pos.Y, pos.Z, by);
            WakeNeighbours(pos.X, pos.Y, pos.Z, by);
        }

        /// <summary>
        /// Conservatively pushes displaced water out of (x, y, z) by shooting straight up columns first (O(depth), so
        /// placing a solid block at depth 4..64 underwater NEVER destroys litres — R2-C3) and falling back to a bounded
        /// column-jumping 6-neighbor BFS, respecting barriers, land claims, existing fluid, and adjacent LakeBodies.
        /// </summary>
        void DisplaceWater(IBlockAccessor ba, int x, int y, int z, int amount, bool salt, IPlayer by, bool clearOrigin = true)
        {
            if (clearOrigin)
            {
                cells.Remove((x, y, z));
                saltCells.Remove((x, y, z));
                WriteVisualCell(ba, x, y, z, 0, salt);
            }
            if (amount <= 0) return;

            var order = new (int Dx, int Dy, int Dz, BlockFacing OutF, BlockFacing InF)[]
            {
                (0, 1, 0, BlockFacing.UP, BlockFacing.DOWN),
                (1, 0, 0, BlockFacing.EAST, BlockFacing.WEST),
                (-1, 0, 0, BlockFacing.WEST, BlockFacing.EAST),
                (0, 0, 1, BlockFacing.SOUTH, BlockFacing.NORTH),
                (0, 0, -1, BlockFacing.NORTH, BlockFacing.SOUTH),
                (0, -1, 0, BlockFacing.DOWN, BlockFacing.UP),
            };

            var q = new Queue<(int X, int Y, int Z)>();
            var vis = new HashSet<(int X, int Y, int Z)> { (x, y, z) };
            int rem = amount;

            bool TryDepositAt(int tx, int ty, int tz)
            {
                if (FindLakeAt(tx, ty, tz) is { } adjLake)
                {
                    if (adjLake.IsSea) { rem = 0; return true; }
                    long room = adjLake.CapacityLitres - adjLake.TotalLitres;
                    if (room > 0)
                    {
                        int give = (int)Math.Min(rem, room);
                        adjLake.TotalLitres += give;
                        rem -= give;
                        MarkLakeVisualChanged(adjLake);
                        activeLakes.Add(adjLake.Id);
                    }
                    return rem <= 0;
                }
                probe2.Set(tx, ty, tz);
                if (!CanOccupy(ba, probe2)) return false;
                int cur = PeekCellLitres(ba, tx, ty, tz, out _, out bool isOcean);
                if (isOcean) { rem = 0; return true; }
                if (FullLitres - cur > 0)
                {
                    cur = ReadOrAbsorbCellLitres(ba, tx, ty, tz, out _, out _);
                    int space = FullLitres - cur;
                    if (space > 0)
                    {
                        int give = Math.Min(rem, space);
                        cells[(tx, ty, tz)] = cur + give;
                        if (salt) saltCells.Add((tx, ty, tz));
                        if (LitresToVis(cur) != LitresToVis(cur + give))
                            WriteVisualCell(ba, tx, ty, tz, LitresToVis(cur + give), salt);
                        Enqueue(tx, ty, tz, by);
                        rem -= give;
                    }
                }
                return rem <= 0;
            }

            void ShootUpColumn(int sx, int sy, int sz, bool fromOrigin)
            {
                int cy = sy;
                while (rem > 0 && cy + 1 < ba.MapSizeY)
                {
                    int ny = cy + 1;
                    probe2.Set(sx, ny, sz);
                    if (ba.GetChunkAtBlockPos(probe2) == null) break;
                    if (fromOrigin && cy == sy && clearOrigin)
                    {
                        var tb = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                        if (tb != null && tb.Id != 0 && tb.GetLiquidBarrierHeightOnSide(BlockFacing.DOWN, probe2) >= 0.99f) break;
                    }
                    else if (HasBarrier(ba, sx, cy, sz, BlockFacing.UP, sx, ny, sz, BlockFacing.DOWN))
                    {
                        break;
                    }
                    if (!PermittedTransfer(x, y, z, sx, ny, sz, by)) break;
                    bool inLake = FindLakeAt(sx, ny, sz) != null;
                    if (!inLake && !CanOccupy(ba, probe2)) break;
                    if (TryDepositAt(sx, ny, sz)) return;
                    cy = ny;
                    if (vis.Count < 192 && vis.Add((sx, cy, sz))) q.Enqueue((sx, cy, sz));
                }
            }

            ShootUpColumn(x, y, z, fromOrigin: true);
            if (rem <= 0) return;

            q.Enqueue((x, y, z));
            while (q.Count > 0 && rem > 0 && vis.Count < 192)
            {
                var (cx, cy, cz) = q.Dequeue();
                for (int i = 0; i < order.Length && rem > 0; i++)
                {
                    int nx = cx + order[i].Dx, ny = cy + order[i].Dy, nz = cz + order[i].Dz;
                    if (ny < 1 || ny >= ba.MapSizeY || !vis.Add((nx, ny, nz))) continue;
                    probe2.Set(nx, ny, nz);
                    if (ba.GetChunkAtBlockPos(probe2) == null) continue;
                    if (cx == x && cy == y && cz == z && clearOrigin)
                    {
                        var tb = ba.GetBlock(probe2, BlockLayersAccess.Solid);
                        if (tb != null && tb.Id != 0 && tb.GetLiquidBarrierHeightOnSide(order[i].InF, probe2) >= 0.99f) continue;
                    }
                    else if (HasBarrier(ba, cx, cy, cz, order[i].OutF, nx, ny, nz, order[i].InF))
                    {
                        continue;
                    }
                    if (!PermittedTransfer(x, y, z, nx, ny, nz, by)) continue;
                    bool inLake = FindLakeAt(nx, ny, nz) != null;
                    if (!inLake && !CanOccupy(ba, probe2)) continue;
                    if (TryDepositAt(nx, ny, nz)) return;
                    if (rem > 0)
                    {
                        ShootUpColumn(nx, ny, nz, fromOrigin: false);
                        if (rem > 0) q.Enqueue((nx, ny, nz));
                    }
                }
            }
        }

        public void WakeFromWorld(BlockPos pos, IPlayer by = null)
        {
            if (pos == null || pos.dimension != 0) return;
            EnsureIds();
            var ba = api.World.BlockAccessor;
            SeedFromWorldIfWater(ba, pos.X, pos.Y, pos.Z, by);
            WakeNeighbours(pos.X, pos.Y, pos.Z, by);
        }

        /// <summary>
        /// True only when (x, y, z) has vertical saltwater continuity up to SeaLevel - 1 AND reaches wide open
        /// ocean (16+ blocks / unloaded ocean edge), preventing dry caves under oceans or small player saltwater tanks
        /// from being misclassified as the endless sea (R2-C2).
        /// </summary>
        bool LooksLikeOpenOcean(IBlockAccessor ba, int x, int y, int z, Block fl)
        {
            if (!IsSaltWater(fl) || y >= api.World.SeaLevel) return false;
            int seaTop = api.World.SeaLevel - 1;
            for (int cy = y; cy < seaTop; cy++)
            {
                probe3.Set(x, cy + 1, z);
                if (ba.GetChunkAtBlockPos(probe3) == null || !CanOccupy(ba, probe3)) return false;
                if (HasBarrier(ba, x, cy, z, BlockFacing.UP, x, cy + 1, z, BlockFacing.DOWN)) return false;
                if (!IsSaltWater(ba.GetBlock(probe3, BlockLayersAccess.Fluid))) return false;
            }
            int openLongDirs = 0;
            int openMedDirs = 0;
            bool hitUnloadedSea = false;
            for (int i = 0; i < 4; i++)
            {
                int reached = 0;
                bool hitEdge = false;
                for (int step = 1; step <= 16; step++)
                {
                    int nx = x + Card[i].Dx * step, nz = z + Card[i].Dz * step;
                    probe3.Set(nx, seaTop, nz);
                    if (ba.GetChunkAtBlockPos(probe3) == null) { hitEdge = true; break; }
                    if (!IsSaltWater(ba.GetBlock(probe3, BlockLayersAccess.Fluid))) break;
                    reached = step;
                }
                if (hitEdge) hitUnloadedSea = true;
                if (hitEdge || reached >= 16) openLongDirs++;
                if (hitEdge || reached >= 8) openMedDirs++;
            }
            return openLongDirs >= 2 || (hitUnloadedSea && openMedDirs >= 1);
        }

        void SeedFromWorldIfWater(IBlockAccessor ba, int x, int y, int z, IPlayer by)
        {
            if (y < 1 || y >= ba.MapSizeY) return;
            var k = (x, y, z);
            if (cells.ContainsKey(k)) { Enqueue(x, y, z, by); return; }
            if (pendingVis.ContainsKey(k) || FindLakeAt(x, y, z) != null) return;

            probe.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe) == null) return;
            var fl = ba.GetBlock(probe, BlockLayersAccess.Fluid);
            if (!IsManagedWater(fl)) return;
            if (LooksLikeOpenOcean(ba, x, y, z, fl)) return;
            if (!CanWorldWaterMove(ba, x, y, z, fl)) return;

            int litres = VisToLitres(fl.LiquidLevel);
            if (litres <= 0) return;
            cells[k] = litres;
            if (IsSaltWater(fl)) saltCells.Add(k);
            Enqueue(x, y, z, by);
        }

        /// <summary>
        /// Strictly read-only water lookup at (x, y, z) for solver probes &amp; BFS (R2-C1):
        /// NEVER writes to <see cref="cells"/> or <see cref="saltCells"/> so calm untouched world water is never absorbed.
        /// </summary>
        int PeekCellLitres(IBlockAccessor ba, int x, int y, int z, out bool isSalt, out bool isOcean)
        {
            isSalt = false;
            isOcean = false;
            if (FindLakeAt(x, y, z) is { } ownLake)
            {
                isSalt = ownLake.IsSalt;
                isOcean = ownLake.IsSea;
                return FullLitres;
            }
            var k = (x, y, z);
            if (cells.TryGetValue(k, out int v))
            {
                isSalt = saltCells.Contains(k);
                return v;
            }
            if (pendingVis.ContainsKey(k)) return 0;

            probe3.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe3) == null) return 0;
            var fl = ba.GetBlock(probe3, BlockLayersAccess.Fluid);
            if (!IsManagedWater(fl)) return 0;
            if (LooksLikeOpenOcean(ba, x, y, z, fl)) { isOcean = true; isSalt = true; return FullLitres; }
            isSalt = IsSaltWater(fl);
            return VisToLitres(fl.LiquidLevel);
        }

        /// <summary>
        /// Reads exact litres at (x, y, z) at transfer commit time; absorbs an untracked finite vanilla water block
        /// into <see cref="cells"/> ONLY when water is actually being moved into it so incoming water never destroys existing litres.
        /// </summary>
        int ReadOrAbsorbCellLitres(IBlockAccessor ba, int x, int y, int z, out bool isSalt, out bool isOcean)
        {
            isSalt = false;
            isOcean = false;
            if (FindLakeAt(x, y, z) is { } ownLake)
            {
                isSalt = ownLake.IsSalt;
                isOcean = ownLake.IsSea;
                return FullLitres;
            }
            var k = (x, y, z);
            if (cells.TryGetValue(k, out int v))
            {
                isSalt = saltCells.Contains(k);
                return v;
            }
            if (pendingVis.ContainsKey(k)) return 0;

            probe3.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe3) == null) return 0;
            var fl = ba.GetBlock(probe3, BlockLayersAccess.Fluid);
            if (!IsManagedWater(fl)) return 0;
            if (LooksLikeOpenOcean(ba, x, y, z, fl)) { isOcean = true; isSalt = true; return FullLitres; }

            int amt = VisToLitres(fl.LiquidLevel);
            if (amt <= 0) return 0;
            cells[k] = amt;
            isSalt = IsSaltWater(fl);
            if (isSalt) saltCells.Add(k);
            return amt;
        }

        bool CanWorldWaterMove(IBlockAccessor ba, int x, int y, int z, Block fl)
        {
            int lvl = fl.LiquidLevel;
            int myLitres = VisToLitres(lvl);
            if (y > 1)
            {
                probe2.Set(x, y - 1, z);
                if (ba.GetChunkAtBlockPos(probe2) != null && CanOccupy(ba, probe2) && !HasBarrier(ba, x, y, z, BlockFacing.DOWN, x, y - 1, z, BlockFacing.UP))
                {
                    if (cells.TryGetValue((x, y - 1, z), out int bl)) { if (bl < FullLitres) return true; }
                    else if (FindLakeAt(x, y - 1, z) is { } dl) { if (!dl.IsSea && dl.TotalLitres < dl.CapacityLitres) return true; }
                    else
                    {
                        var bf = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                        if (!IsManagedWater(bf) || bf.LiquidLevel < 7) return true;
                    }
                }
            }
            for (int i = 0; i < 4; i++)
            {
                int nx = x + Card[i].Dx, nz = z + Card[i].Dz;
                probe2.Set(nx, y, nz);
                if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)
                    || HasBarrier(ba, x, y, z, Card[i].OutFace, nx, y, nz, Card[i].InFace)) continue;
                if (cells.TryGetValue((nx, y, nz), out int nl)) { if (nl < myLitres - 2) return true; }
                else if (FindLakeAt(nx, y, nz) is { } al) { if (al.Level < y + (double)myLitres / FullLitres - 0.01) return true; }
                else
                {
                    var nf = ba.GetBlock(probe2, BlockLayersAccess.Fluid);
                    if (!IsManagedWater(nf) || nf.LiquidLevel < lvl) return true;
                }
            }
            return false;
        }

        void WakeNeighbours(int x, int y, int z, IPlayer by)
        {
            WakeOutletLakes(x, y, z);
            for (int i = 0; i < 6; i++)
            {
                int nx = x + SixFaces[i].Dx, ny = y + SixFaces[i].Dy, nz = z + SixFaces[i].Dz;
                WakeOutletLakes(nx, ny, nz);
                if (cells.ContainsKey((nx, ny, nz))) Enqueue(nx, ny, nz, by);
                else if (FindLakeAt(nx, ny, nz) is { } adjLake && adjLake.Outlets.Count > 0)
                    activeLakes.Add(adjLake.Id);
            }
        }

        void OnChunkColumnLoaded(Vec2i chunkCoord, IWorldChunk[] chunks)
        {
            var ck = (chunkCoord.X, chunkCoord.Y);
            if (waitingOnChunk.Remove(ck, out var pending))
            {
                foreach (var p in pending)
                    if (cells.ContainsKey(p)) Enqueue(p.X, p.Y, p.Z);
            }
            if (waitingLakesByChunk.Remove(ck, out var pendingLakes))
            {
                foreach (int lid in pendingLakes)
                    if (lakes.ContainsKey(lid)) activeLakes.Add(lid);
            }
            if (lakesByChunk.TryGetValue(ck, out var present))
            {
                for (int i = 0; i < present.Count; i++)
                {
                    if (!lakes.TryGetValue(present[i], out var lake)) continue;
                    if (!queuedChunkResyncs.Add((lake.Id, ck.X, ck.Y))) continue;
                    var cols = new List<(int X, int Z)>();
                    for (int c = 0; c < lake.AllCols.Length; c++)
                    {
                        var col = lake.AllCols[c];
                        if ((col.X >> 5) == ck.X && (col.Z >> 5) == ck.Y) cols.Add(col);
                    }
                    if (cols.Count > 0)
                    {
                        chunkResyncQueue.Enqueue(new ChunkLakeResync
                        {
                            LakeId = lake.Id,
                            Cx = ck.X,
                            Cz = ck.Y,
                            Cols = cols.ToArray(),
                            ColIndex = 0,
                            Y = lake.MinY
                        });
                        activeLakes.Add(lake.Id);
                    }
                    else
                    {
                        queuedChunkResyncs.Remove((lake.Id, ck.X, ck.Y));
                    }
                }
            }
        }

        void Enqueue(int x, int y, int z, IPlayer by = null)
        {
            if (y < 1 || y >= api.World.BlockAccessor.MapSizeY) return;
            var k = (x, y, z);
            if (inQueue.Contains(k)) { if (by != null) actors[k] = by; return; }
            if (totalQueued >= MaxQueueCapacity)
            {
                if (inOverflow.Count < MaxDeferredCapacity && inOverflow.Add(k))
                {
                    deferredOverflow.Enqueue(k);
                    if (by != null) actors[k] = by;
                }
                return;
            }
            inQueue.Add(k);
            var rk = (x >> 4, z >> 4);
            if (!regionQueues.TryGetValue(rk, out var rq)) regionQueues[rk] = rq = new Queue<(int, int, int)>();
            rq.Enqueue(k);
            totalQueued++;
            if (activeRegionSet.Add(rk)) activeRegions.Enqueue(rk);
            if (by != null) actors[k] = by;
        }

        void DrainOverflow()
        {
            while (deferredOverflow.Count > 0 && totalQueued < MaxQueueCapacity)
            {
                var k = deferredOverflow.Dequeue();
                inOverflow.Remove(k);
                if (!cells.ContainsKey(k) || inQueue.Contains(k)) continue;
                inQueue.Add(k);
                var rk = (k.X >> 4, k.Z >> 4);
                if (!regionQueues.TryGetValue(rk, out var rq)) regionQueues[rk] = rq = new Queue<(int, int, int)>();
                rq.Enqueue(k);
                totalQueued++;
                if (activeRegionSet.Add(rk)) activeRegions.Enqueue(rk);
            }
        }

        void ClearQueues()
        {
            regionQueues.Clear();
            activeRegions.Clear();
            activeRegionSet.Clear();
            inQueue.Clear();
            deferredOverflow.Clear();
            inOverflow.Clear();
            actors.Clear();
            totalQueued = 0;
        }

        // ------------------------------------------------------------ per-tick budgeted solver

        public void Tick(float dt)
        {
            if (!HeavyWorldSystem.WaterOn(api.World))
            {
                if (totalQueued > 0 || deferredOverflow.Count > 0) ClearQueues();
                if (activeLakes.Count > 0) activeLakes.Clear();
                if (chunkResyncQueue.Count > 0) chunkResyncQueue.Clear();
                LastTickMs = 0;
                return;
            }
            if (!Busy)
            {
                LastTickMs = 0;
                if (actors.Count > 0) actors.Clear();
                return;
            }

            EnsureIds();
            watch.Restart();
            double budgetMs = Math.Clamp(settings.WaterBudgetMs, 0.10, 2.0);
            var ba = api.World.BlockAccessor;
            pendingVis.Clear();
            batchingVis = true;
            try
            {
                // Phase 1: Step active one-level lakes (O(1) flow math + atomic budgeted visual sync + chunk resync).
                if (activeLakes.Count > 0 || chunkResyncQueue.Count > 0)
                    StepLakes(ba, dt, Math.Min(0.25, budgetMs * 0.35));

                // Phase 2: Step active exact-litre free-flow cells within remaining tick budget (leaving room for FlushVisualBatch).
                if ((totalQueued > 0 || deferredOverflow.Count > 0) && pendingVis.Count < MaxVisualWritesPerTick && watch.Elapsed.TotalMilliseconds < budgetMs * 0.45)
                {
                    DrainOverflow();
                    StepCells(ba, budgetMs * 0.45);
                }

                FlushVisualBatch();
            }
            finally
            {
                batchingVis = false;
                pendingVis.Clear();
                if (scoopedThisTick.Count > 0) scoopedThisTick.Clear();
                if (pouredThisTick.Count > 0) pouredThisTick.Clear();
            }

            LastTickMs = watch.Elapsed.TotalMilliseconds;
        }

        void FlushVisualBatch()
        {
            if (pendingVis.Count == 0) return;
            var bulk = api.World.GetBlockAccessorBulkUpdate(true, false);
            var ba = api.World.BlockAccessor;
            SuppressHooks = true;
            try
            {
                foreach (var kv in pendingVis)
                    bulk.SetBlock(kv.Value, new BlockPos(kv.Key.X, kv.Key.Y, kv.Key.Z, 0), BlockLayersAccess.Fluid);
                bulk.Commit();
            }
            finally { SuppressHooks = false; }

            // Trigger lava-water conversion cleanly if any freshly written water block touches lava.
            foreach (var kv in pendingVis)
                if (kv.Value != 0 && HasAdjacentLava(ba, kv.Key.X, kv.Key.Y, kv.Key.Z))
                    NotifyAdjacentLava(ba, kv.Key.X, kv.Key.Y, kv.Key.Z);
        }

        // ------------------------------------------------------------ Phase 1: one-level lakes (Step 0 & Step 2)

        bool HasLakeOutletBarrier(IBlockAccessor ba, LakeBody lake, int ox, int oy, int oz, out int lakeAdjX, out int lakeAdjY, out int lakeAdjZ)
        {
            lakeAdjX = ox; lakeAdjY = oy; lakeAdjZ = oz;
            probe.Set(ox, oy, oz);
            var sb = ba.GetBlock(probe, BlockLayersAccess.Solid);
            if (sb != null && sb.Id != 0 && sb.DisplacesLiquids(ba, probe)) return true;

            bool anyLakeNeighbor = false;
            bool foundOpenSide = false;
            for (int i = 0; i < 6; i++)
            {
                int lx = ox + SixFaces[i].Dx, ly = oy + SixFaces[i].Dy, lz = oz + SixFaces[i].Dz;
                if (!lake.Contains(lx, ly, lz)) continue;
                anyLakeNeighbor = true;
                lakeAdjX = lx; lakeAdjY = ly; lakeAdjZ = lz;
                if (!HasBarrier(ba, lx, ly, lz, SixInFacing[i], ox, oy, oz, SixOutFacing[i]))
                { foundOpenSide = true; break; }
            }
            if (anyLakeNeighbor) return !foundOpenSide;
            // Remote/piped culvert not directly 1-block adjacent to lake: check only whether the block at (ox,oy,oz) blocks all horizontal faces.
            if (sb != null && sb.Id != 0)
            {
                for (int i = 0; i < 4; i++)
                    if (sb.GetLiquidBarrierHeightOnSide(Card[i].OutFace, probe) >= 0.99f) return true;
            }
            return false;
        }

        void StepLakes(IBlockAccessor ba, float dt, double lakeBudgetMs)
        {
            // Process any pending chunk-load visual resyncs strictly within budget.
            StepChunkLakeResyncs(ba, lakeBudgetMs * 0.45);

            var ids = activeLakes.ToArray();
            for (int li = 0; li < ids.Length; li++)
            {
                int id = ids[li];
                if (!lakes.TryGetValue(id, out var lake)) { activeLakes.Remove(id); continue; }

                bool anyFlow = false;
                for (int oi = lake.Outlets.Count - 1; oi >= 0; oi--)
                {
                    var o = lake.Outlets[oi];
                    probe.Set(o.X, o.Y, o.Z);
                    bool outletLoaded = ba.GetChunkAtBlockPos(probe) != null;
                    int srcAdjX = o.X, srcAdjY = o.Y, srcAdjZ = o.Z;
                    if (outletLoaded)
                    {
                        if (HasLakeOutletBarrier(ba, lake, o.X, o.Y, o.Z, out srcAdjX, out srcAdjY, out srcAdjZ)) continue;
                    }

                    // Case 1: Lake-to-lake culvert / ship lock sluice!
                    if (o.TargetLakeId >= 0)
                    {
                        if (!lakes.TryGetValue(o.TargetLakeId, out var dst)) { lake.Outlets.RemoveAt(oi); continue; }
                        if (lake.IsSea && dst.IsSea) continue;
                        // R2-M3 & R2-C4: Enforce two-sided outlet barrier check (both lake and dst faces) AND land-claim permissions!
                        if (outletLoaded)
                        {
                            if (HasLakeOutletBarrier(ba, dst, o.X, o.Y, o.Z, out int dstAdjX, out int dstAdjY, out int dstAdjZ)) continue;
                            if (!o.OwnerAuthorized && (!PermittedTransfer(srcAdjX, srcAdjY, srcAdjZ, o.X, o.Y, o.Z, null)
                                || !PermittedTransfer(o.X, o.Y, o.Z, dstAdjX, dstAdjY, dstAdjZ, null)
                                || !PermittedTransfer(srcAdjX, srcAdjY, srcAdjZ, dstAdjX, dstAdjY, dstAdjZ, null)))
                                continue;
                        }
                        double hSrc = lake.Level, hDst = dst.Level;
                        if (hSrc <= o.Y + 0.002) continue;
                        double effDst = Math.Max(hDst, (double)o.Y);
                        double dh = hSrc - effDst;
                        if (dh <= 0.002) continue;
                        if (!lake.IsSea && lake.TotalLitres <= 0) continue;
                        if (!dst.IsSea && dst.TotalLitres >= dst.CapacityLitres) continue;

                        double q = 0.62 * o.Area * Math.Sqrt(2.0 * Gravity * dh) * FullLitres * dt;
                        int srcArea = Math.Max(1, lake.LayerCounts[Math.Clamp((int)Math.Floor(hSrc) - lake.MinY, 0, lake.LayerCounts.Length - 1)]);
                        int dstArea = Math.Max(1, dst.LayerCounts[Math.Clamp((int)Math.Floor(Math.Max(hDst, dst.MinY)) - dst.MinY, 0, dst.LayerCounts.Length - 1)]);
                        double twoLakeEq = dh * FullLitres / (1.0 / srcArea + 1.0 / dstArea);
                        double eqCap = hDst >= o.Y
                            ? twoLakeEq
                            : Math.Min((hSrc - o.Y) * srcArea * FullLitres, twoLakeEq);
                        long move = (long)Math.Clamp(Math.Min(q, eqCap * 0.65), 1.0, 200000.0);
                        if (!lake.IsSea) move = Math.Min(move, lake.TotalLitres);
                        if (!dst.IsSea) move = Math.Min(move, dst.CapacityLitres - dst.TotalLitres);
                        if (move <= 0) continue;

                        if (!lake.IsSea) lake.TotalLitres -= move;
                        if (!dst.IsSea) dst.TotalLitres += move;
                        TotalMoves++;
                        TotalLitresMoved += move;
                        anyFlow = true;
                        MarkLakeVisualChanged(lake);
                        MarkLakeVisualChanged(dst);
                        activeLakes.Add(dst.Id);
                        continue;
                    }

                    // Case 2: Open drain hole out of lake!
                    if (o.ToSea)
                    {
                        if (lake.IsSea) continue;
                        double headSea = lake.Level - Math.Max((double)o.Y, (double)api.World.SeaLevel);
                        if (headSea <= 0.005 || lake.TotalLitres <= 0) continue;
                        double qHole = 0.62 * o.Area * Math.Sqrt(2.0 * Gravity * headSea) * FullLitres * dt;
                        long drain = Math.Min((long)Math.Clamp(qHole, 1.0, 25000.0), lake.TotalLitres);
                        if (drain <= 0) continue;
                        lake.TotalLitres -= drain;
                        TotalMoves++;
                        TotalLitresMoved += drain;
                        anyFlow = true;
                        MarkLakeVisualChanged(lake);
                        continue;
                    }

                    if (!outletLoaded)
                    {
                        RecordWaitingLakeOnChunk(o.X, o.Z, lake.Id);
                        continue;
                    }
                    if (!o.OwnerAuthorized && !PermittedTransfer(srcAdjX, srcAdjY, srcAdjZ, o.X, o.Y, o.Z, null)) continue;

                    // R2-C1: Use read-only PeekCellLitres while probing outlet & climbing column!
                    int tx = o.X, ty = o.Y, tz = o.Z;
                    int cur = PeekCellLitres(ba, tx, ty, tz, out _, out bool outIsOcean);
                    if (outIsOcean)
                    {
                        // R2-M5: Never drain below-SeaLevel lakes uphill into ocean, and IsSea sleeps cleanly at 0.000 ms!
                        if (lake.IsSea) continue;
                        double dhSea = lake.Level - api.World.SeaLevel;
                        if (dhSea > 0.005 && lake.TotalLitres > 0)
                        {
                            double qSea = 0.62 * o.Area * Math.Sqrt(2.0 * Gravity * dhSea) * FullLitres * dt;
                            long drainSea = Math.Min((long)Math.Clamp(qSea, 1.0, 25000.0), lake.TotalLitres);
                            if (drainSea > 0)
                            {
                                lake.TotalLitres -= drainSea;
                                TotalMoves++; TotalLitresMoved += drainSea; anyFlow = true; MarkLakeVisualChanged(lake);
                            }
                        }
                        else if (dhSea < -0.005 && lake.TotalLitres < lake.CapacityLitres)
                        {
                            double qIn = 0.62 * o.Area * Math.Sqrt(2.0 * Gravity * (-dhSea)) * FullLitres * dt;
                            long fillIn = Math.Min((long)Math.Clamp(qIn, 1.0, 25000.0), lake.CapacityLitres - lake.TotalLitres);
                            if (fillIn > 0)
                            {
                                lake.TotalLitres += fillIn;
                                TotalMoves++; TotalLitresMoved += fillIn; anyFlow = true; MarkLakeVisualChanged(lake);
                            }
                        }
                        continue;
                    }

                    double head = lake.Level - o.Y;
                    if (head <= 0.005 || (!lake.IsSea && lake.TotalLitres <= 0)) continue;

                    while (cur >= FullLitres && ty + 1 < ba.MapSizeY && ty + 1 < lake.Level)
                    {
                        probe2.Set(tx, ty + 1, tz);
                        if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)
                            || HasBarrier(ba, tx, ty, tz, BlockFacing.UP, tx, ty + 1, tz, BlockFacing.DOWN)
                            || !PermittedTransfer(tx, ty, tz, tx, ty + 1, tz, null))
                            break;
                        if (FindLakeAt(tx, ty + 1, tz) != null) break;
                        ty++;
                        cur = PeekCellLitres(ba, tx, ty, tz, out _, out _);
                    }

                    if (cur >= FullLitres)
                    {
                        if (TryFindPipeSurface(ba, o.X, o.Y, o.Z, srcAdjX, srcAdjY, srcAdjZ, null, out int px, out int py, out int pz, out int pl))
                        { tx = px; ty = py; tz = pz; cur = pl; }
                    }

                    double headDst = ty + (double)cur / FullLitres;
                    double dhCell = lake.Level - Math.Max(headDst, (double)o.Y);
                    if (dhCell <= 0.005 || cur >= FullLitres) continue;

                    // Commit transfer: absorb untracked target cell ONLY now that spill > 0!
                    cur = ReadOrAbsorbCellLitres(ba, tx, ty, tz, out _, out _);
                    int space = FullLitres - cur;
                    if (space <= 0) continue;
                    double qCell = 0.62 * o.Area * Math.Sqrt(2.0 * Gravity * dhCell) * FullLitres * dt;
                    long maxStep = Math.Max(1L, (long)Math.Floor(dhCell * FullLitres * 0.75));
                    int spill = (int)Math.Min(Math.Min((long)Math.Clamp(qCell, 1.0, 25000.0), maxStep), space);
                    if (!lake.IsSea) spill = (int)Math.Min(spill, lake.TotalLitres);
                    if (spill <= 0) continue;

                    if (!lake.IsSea) lake.TotalLitres -= spill;
                    int next = cur + spill;
                    cells[(tx, ty, tz)] = next;
                    if (lake.IsSalt) saltCells.Add((tx, ty, tz));
                    if (LitresToVis(cur) != LitresToVis(next))
                        WriteVisualCell(ba, tx, ty, tz, LitresToVis(next), lake.IsSalt);
                    Enqueue(tx, ty, tz);
                    if (tx != o.X || ty != o.Y || tz != o.Z) Enqueue(o.X, o.Y, o.Z);
                    TotalMoves++;
                    TotalLitresMoved += spill;
                    anyFlow = true;
                    MarkLakeVisualChanged(lake);
                }

                // Atomic per-layer budgeted visual sync for this lake (strictly bounded within lakeBudgetMs!).
                if (lake.VisualDirty && pendingVis.Count < MaxVisualWritesPerTick && watch.Elapsed.TotalMilliseconds < lakeBudgetMs)
                    SyncLakeVisualBudgeted(ba, lake, lakeBudgetMs);

                if (!anyFlow && !lake.VisualDirty)
                    activeLakes.Remove(id);
            }
        }

        void StepChunkLakeResyncs(IBlockAccessor ba, double deadlineMs)
        {
            int writes = 0, scanned = 0;
            while (chunkResyncQueue.Count > 0 && writes < MaxLakeVisualWritesPerTick && pendingVis.Count < MaxVisualWritesPerTick && scanned < 256 && watch.Elapsed.TotalMilliseconds < deadlineMs)
            {
                var job = chunkResyncQueue.Peek();
                if (!lakes.TryGetValue(job.LakeId, out var lake))
                {
                    chunkResyncQueue.Dequeue();
                    queuedChunkResyncs.Remove((job.LakeId, job.Cx, job.Cz));
                    continue;
                }
                lake.ComputeTargetVisual(out int topY, out int vis);
                int fullId = lake.IsSalt ? saltIds[7] : freshIds[7];
                int topId = vis > 0 ? (lake.IsSalt ? saltIds[vis] : freshIds[vis]) : 0;

                while (job.ColIndex < job.Cols.Length && writes < MaxLakeVisualWritesPerTick && pendingVis.Count < MaxVisualWritesPerTick && scanned < 256)
                {
                    if ((scanned & 7) == 0 && watch.Elapsed.TotalMilliseconds >= deadlineMs) return;
                    var (cx, cz) = job.Cols[job.ColIndex];
                    if (!lake.Columns.TryGetValue((cx, cz), out var span)) { job.ColIndex++; job.Y = lake.MinY; continue; }
                    if (job.Y < span.MinY) job.Y = span.MinY;
                    while (job.Y <= span.MaxY && writes < MaxLakeVisualWritesPerTick && pendingVis.Count < MaxVisualWritesPerTick && scanned < 256)
                    {
                        int y = job.Y++;
                        scanned++;
                        if (!lake.Contains(cx, y, cz)) continue;
                        probe.Set(cx, y, cz);
                        if (ba.GetChunkAtBlockPos(probe) == null || !CanOccupy(ba, probe)) continue;
                        int wantId = y < topY ? fullId : (y == topY ? topId : 0);
                        if (ba.GetBlock(probe, BlockLayersAccess.Fluid).Id != wantId)
                        {
                            pendingVis[(cx, y, cz)] = wantId;
                            writes++;
                        }
                    }
                    if (job.Y > span.MaxY) { job.ColIndex++; job.Y = lake.MinY; }
                }
                if (job.ColIndex >= job.Cols.Length)
                {
                    chunkResyncQueue.Dequeue();
                    queuedChunkResyncs.Remove((job.LakeId, job.Cx, job.Cz));
                }
            }
        }

        static void MarkLakeVisualChanged(LakeBody lake)
        {
            lake.ComputeTargetVisual(out int topY, out int vis);
            if (topY != lake.TargetTopY || vis != lake.TargetVisLevel)
            {
                lake.TargetTopY = topY;
                lake.TargetVisLevel = vis;
                lake.VisualDirty = true;
            }
            else if (lake.SyncedTopY != topY || lake.SyncedVisLevel != vis)
            {
                lake.VisualDirty = true;
            }
        }

        void SyncLakeVisualBudgeted(IBlockAccessor ba, LakeBody lake, double deadlineMs)
        {
            const int MaxScanPerTick = 256;
            int writes = 0, scanned = 0;
            int fullId = lake.IsSalt ? saltIds[7] : freshIds[7];

            while (lake.VisualDirty && writes < MaxLakeVisualWritesPerTick && pendingVis.Count < MaxVisualWritesPerTick
                && scanned < MaxScanPerTick && watch.Elapsed.TotalMilliseconds < deadlineMs)
            {
                int wantY = lake.SyncedTopY;
                int wantId;
                int nextSyncedY = lake.SyncedTopY;
                int nextSyncedVis = lake.TargetVisLevel;

                if (lake.TargetTopY < lake.SyncedTopY)
                {
                    wantId = 0;
                    nextSyncedY = lake.SyncedTopY - 1;
                    nextSyncedVis = 7;
                }
                else if (lake.TargetTopY > lake.SyncedTopY)
                {
                    wantId = fullId;
                    nextSyncedY = lake.SyncedTopY + 1;
                    nextSyncedVis = 0;
                }
                else
                {
                    wantId = lake.TargetVisLevel > 0 ? (lake.IsSalt ? saltIds[lake.TargetVisLevel] : freshIds[lake.TargetVisLevel]) : 0;
                }

                // C3: Reset sweep cursor cleanly whenever target layer or target fluid level changes mid-sweep!
                if (wantY != lake.ActiveSweepY || wantId != lake.ActiveSweepBlockId)
                {
                    lake.ActiveSweepY = wantY;
                    lake.ActiveSweepBlockId = wantId;
                    lake.VisualCursor = 0;
                }

                var cols = lake.AllCols;
                while (lake.VisualCursor < cols.Length && writes < MaxLakeVisualWritesPerTick && pendingVis.Count < MaxVisualWritesPerTick && scanned < MaxScanPerTick)
                {
                    if ((scanned & 7) == 0 && watch.Elapsed.TotalMilliseconds >= deadlineMs) break;
                    var (cx, cz) = cols[lake.VisualCursor++];
                    scanned++;
                    if (!lake.Contains(cx, wantY, cz)) continue;
                    probe.Set(cx, wantY, cz);
                    if (ba.GetChunkAtBlockPos(probe) == null)
                    {
                        RecordWaitingLakeOnChunk(cx, cz, lake.Id);
                        continue;
                    }
                    if (!CanOccupy(ba, probe)) continue;
                    if (ba.GetBlock(probe, BlockLayersAccess.Fluid).Id != wantId)
                    {
                        pendingVis[(cx, wantY, cz)] = wantId;
                        writes++;
                    }
                }

                if (lake.VisualCursor >= cols.Length)
                {
                    lake.VisualCursor = 0;
                    lake.SyncedTopY = nextSyncedY;
                    lake.SyncedVisLevel = nextSyncedVis;
                    lake.ActiveSweepY = int.MinValue;
                    lake.ActiveSweepBlockId = -1;
                    if (lake.SyncedTopY == lake.TargetTopY && lake.SyncedVisLevel == lake.TargetVisLevel)
                        lake.VisualDirty = false;
                }
            }
        }

        // ------------------------------------------------------------ Phase 2: exact-litre cell solver (Step 1)

        void StepCells(IBlockAccessor ba, double deadlineMs)
        {
            const int BurstPerRegion = 16;
            int inspected = 0;

            while (activeRegions.Count > 0 && pendingVis.Count < MaxVisualWritesPerTick)
            {
                if (inspected > 0 && watch.Elapsed.TotalMilliseconds >= deadlineMs) break;

                var rk = activeRegions.Dequeue();
                activeRegionSet.Remove(rk);
                if (!regionQueues.TryGetValue(rk, out var rq) || rq.Count == 0)
                {
                    regionQueues.Remove(rk);
                    continue;
                }

                int regionSteps = 0;
                while (rq.Count > 0 && regionSteps < BurstPerRegion && pendingVis.Count < MaxVisualWritesPerTick)
                {
                    if (inspected > 0 && (inspected & 3) == 0 && watch.Elapsed.TotalMilliseconds >= deadlineMs)
                        break;

                    var cell = rq.Dequeue();
                    totalQueued--;
                    inQueue.Remove(cell);
                    actors.TryGetValue(cell, out var by);
                    actors.Remove(cell);
                    inspected++;
                    regionSteps++;

                    StepSingleCell(ba, cell.X, cell.Y, cell.Z, by);
                }

                if (rq.Count > 0)
                {
                    if (activeRegionSet.Add(rk)) activeRegions.Enqueue(rk);
                }
                else
                {
                    regionQueues.Remove(rk);
                }
            }
        }

        void StepSingleCell(IBlockAccessor ba, int x, int y, int z, IPlayer by)
        {
            var key = (x, y, z);
            if (!cells.TryGetValue(key, out int srcLitres) || srcLitres <= 0) return;
            probe.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe) == null) return;

            // C2d: Verify source cell is still open (not frozen to lakeice, converted to basalt, or filled by another mod)
            // and not scooped dry by a vanilla bucket!
            if (!CanOccupy(ba, probe))
            {
                cells.Remove(key);
                saltCells.Remove(key);
                return;
            }
            if (!pendingVis.ContainsKey(key) && LitresToVis(srcLitres) > 0)
            {
                var curFl = ba.GetBlock(probe, BlockLayersAccess.Fluid);
                if (!IsManagedWater(curFl))
                {
                    cells.Remove(key);
                    saltCells.Remove(key);
                    return;
                }
            }

            bool salt = saltCells.Contains(key);

            // 1. Gravity first: fall straight down if (x, y-1, z) is open and has room.
            if (y > 1)
            {
                probe2.Set(x, y - 1, z);
                if (ba.GetChunkAtBlockPos(probe2) == null)
                {
                    RecordWaitingOnChunk(x, y - 1, z, x, y, z);
                    return;
                }
                if (!HasBarrier(ba, x, y, z, BlockFacing.DOWN, x, y - 1, z, BlockFacing.UP)
                    && PermittedTransfer(x, y, z, x, y - 1, z, by))
                {
                    if (FindLakeAt(x, y - 1, z) is { } downLake)
                    {
                        if (downLake.IsSea || downLake.TotalLitres < downLake.CapacityLitres)
                        {
                            int give = downLake.IsSea ? srcLitres : (int)Math.Min(srcLitres, downLake.CapacityLitres - downLake.TotalLitres);
                            if (give > 0) { TransferCellToLake(ba, x, y, z, downLake, give, salt, by); return; }
                        }
                    }
                    else if (CanOccupy(ba, probe2))
                    {
                        int below = PeekCellLitres(ba, x, y - 1, z, out _, out bool belowOcean);
                        if (belowOcean) { TransferCellToSea(ba, x, y, z, srcLitres, salt, by); return; }
                        int space = FullLitres - below;
                        if (space > 0)
                        {
                            int move = Math.Min(srcLitres, space);
                            TransferCell(ba, x, y, z, x, y - 1, z, move, salt, by);
                            return;
                        }
                    }
                }
            }

            // 2. Find hydrostatic free surface of this cell's column (C6 & M1: climb ONLY when full, barrier-free, and claim-permitted!).
            int sx = x, sy = y, sz = z;
            int srcTop = srcLitres;
            if (srcLitres >= FullLitres)
            {
                while (sy + 1 < ba.MapSizeY && cells.TryGetValue((sx, sy + 1, sz), out int upL) && upL > 0)
                {
                    probe2.Set(sx, sy + 1, sz);
                    if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)) break;
                    if (HasBarrier(ba, sx, sy, sz, BlockFacing.UP, sx, sy + 1, sz, BlockFacing.DOWN)) break;
                    if (!PermittedTransfer(sx, sy + 1, sz, sx, sy, sz, by)) break;
                    sy++;
                    srcTop = upL;
                    if (upL < FullLitres) break;
                }
            }
            bool topSalt = saltCells.Contains((sx, sy, sz));
            double headSrc = sy + (double)srcTop / FullLitres;

            // 3. Look ahead up to 4 blocks for a drop when unpressurized so streams form & drain cleanly (down to 1 L)!
            if (sy == y && srcLitres >= 1)
            {
                int bestDropDist = 99;
                int bestDir = -1;
                for (int i = 0; i < 4; i++)
                {
                    int d = DistanceToDrop(ba, x, y, z, Card[i].Dx, Card[i].Dz, Card[i].OutFace, Card[i].InFace, by);
                    if (d < bestDropDist) { bestDropDist = d; bestDir = i; }
                }
                if (bestDir >= 0)
                {
                    int nx = x + Card[bestDir].Dx, nz = z + Card[bestDir].Dz;
                    if (FindLakeAt(nx, y, nz) == null)
                    {
                        int nLitres = PeekCellLitres(ba, nx, y, nz, out _, out bool isOcean);
                        if (isOcean) { TransferCellToSea(ba, x, y, z, srcLitres, salt, by); return; }
                        int space = FullLitres - nLitres;
                        if (space > 0)
                        {
                            int want = Math.Max(1, Math.Min(srcLitres, Math.Max((srcLitres + 1) / 2, (srcLitres - nLitres + 1) / 2)));
                            int move = Math.Min(want, space);
                            if (move > 0)
                            {
                                TransferCell(ba, x, y, z, nx, y, nz, move, salt, by);
                                return;
                            }
                        }
                    }
                }
            }

            // 4. Horizontal leveling & submerged U-tube/pipe pressure transfer!
            double bestDh = 0.002; // 2 L deadband -> clean sleep at 0 ms!
            int bestTx = 0, bestTy = 0, bestTz = 0;
            int bestDstLitres = 0;
            LakeBody bestDstLake = null;
            bool bestDstOcean = false;

            for (int i = 0; i < 4; i++)
            {
                int nx = x + Card[i].Dx, nz = z + Card[i].Dz;
                probe2.Set(nx, y, nz);
                if (ba.GetChunkAtBlockPos(probe2) == null)
                {
                    RecordWaitingOnChunk(nx, y, nz, x, y, z);
                    continue;
                }
                if (HasBarrier(ba, x, y, z, Card[i].OutFace, nx, y, nz, Card[i].InFace)) continue;
                if (!PermittedTransfer(sx, sy, sz, nx, y, nz, by)) continue;

                // Direct spill into an adjacent LakeBody (e.g. pond/lock/sea)?
                if (FindLakeAt(nx, y, nz) is { } adjLake)
                {
                    double hLake = adjLake.Level;
                    if (headSrc - hLake > bestDh && (adjLake.IsSea || adjLake.TotalLitres < adjLake.CapacityLitres))
                    {
                        bestDh = headSrc - hLake;
                        bestDstLake = adjLake;
                        bestDstOcean = false;
                    }
                    continue;
                }

                if (!CanOccupy(ba, probe2)) continue;

                int nLitres = PeekCellLitres(ba, nx, y, nz, out _, out bool isOcean);
                if (isOcean)
                {
                    double seaLvl = api.World.SeaLevel;
                    if (headSrc - seaLvl > bestDh)
                    {
                        bestDh = headSrc - seaLvl;
                        bestDstLake = null;
                        bestDstOcean = true;
                    }
                    continue;
                }

                if (nLitres < FullLitres)
                {
                    double hDst = y + (double)nLitres / FullLitres;
                    double dh = headSrc - hDst;
                    if (dh > bestDh)
                    {
                        bestDh = dh;
                        bestDstLake = null;
                        bestDstOcean = false;
                        bestTx = nx; bestTy = y; bestTz = nz;
                        bestDstLitres = nLitres;
                    }
                }
                else if (sy > y)
                {
                    if (TryFindPipeSurface(ba, nx, y, nz, x, y, z, by, out int px, out int py, out int pz, out int pLitres)
                        && PermittedTransfer(sx, sy, sz, px, py, pz, by))
                    {
                        double hDst = py + (double)pLitres / FullLitres;
                        double dh = headSrc - hDst;
                        if (dh > bestDh)
                        {
                            bestDh = dh;
                            bestDstLake = null;
                            bestDstOcean = false;
                            bestTx = px; bestTy = py; bestTz = pz;
                            bestDstLitres = pLitres;
                        }
                    }
                }
            }

            if (bestDstOcean)
            {
                int move = Math.Min(srcTop, Math.Max(1, (int)Math.Floor(bestDh * 500.0)));
                if (move > 0) TransferCellToSea(ba, sx, sy, sz, move, topSalt, by);
                return;
            }

            if (bestDstLake != null)
            {
                int want = Math.Max(1, (int)Math.Floor(bestDh * 500.0));
                int move = Math.Min(want, srcTop);
                if (!bestDstLake.IsSea) move = (int)Math.Min(move, bestDstLake.CapacityLitres - bestDstLake.TotalLitres);
                if (move > 0) TransferCellToLake(ba, sx, sy, sz, bestDstLake, move, topSalt, by);
                return;
            }

            if (bestDh > 0.002)
            {
                int want = Math.Max(1, (int)Math.Floor(bestDh * 500.0));
                int move = Math.Min(want, Math.Min(srcTop, FullLitres - bestDstLitres));
                if (move > 0)
                {
                    TransferCell(ba, sx, sy, sz, bestTx, bestTy, bestTz, move, topSalt, by);
                    if (sy > y && bestDh > 0.006) Enqueue(x, y, z, by);
                }
            }
        }

        /// <summary>
        /// Traces through connected full (1000 L) submerged pipe/U-tube/siphon cells starting from (startX, startY, startZ)
        /// without stepping back into (fromX, fromY, fromZ), returning the lowest-head reachable receiving free surface.
        /// Shoots straight up every visited column (O(depth) without consuming BFS slots) AND traverses -Y so inverted siphons
        /// and deep pools equalize reliably within O(1) <see cref="PipeSearchCap"/>.
        /// </summary>
        bool TryFindPipeSurface(IBlockAccessor ba, int startX, int startY, int startZ, int fromX, int fromY, int fromZ, IPlayer by,
            out int outX, out int outY, out int outZ, out int outLitres)
        {
            outX = outY = outZ = outLitres = 0;
            pipeBfs.Clear();
            pipeVisited.Clear();
            pipeVisited.Add((fromX, fromY, fromZ));
            pipeVisited.Add((startX, startY, startZ));
            pipeBfs.Enqueue((startX, startY, startZ));

            double bestHead = double.MaxValue;
            bool found = false;

            while (pipeBfs.Count > 0 && pipeVisited.Count < PipeSearchCap)
            {
                var (cx, cy, cz) = pipeBfs.Dequeue();

                // 1. Shoot straight up this column to reach the free surface regardless of pool depth!
                int upY = cy;
                while (upY + 1 < ba.MapSizeY)
                {
                    probe2.Set(cx, upY + 1, cz);
                    if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)
                        || HasBarrier(ba, cx, upY, cz, BlockFacing.UP, cx, upY + 1, cz, BlockFacing.DOWN)
                        || !PermittedTransfer(cx, upY, cz, cx, upY + 1, cz, by)
                        || FindLakeAt(cx, upY + 1, cz) != null)
                        break;

                    int upL = PeekCellLitres(ba, cx, upY + 1, cz, out _, out bool isOcean);
                    if (isOcean) break;
                    if (upL < FullLitres)
                    {
                        double h = (upY + 1) + (double)upL / FullLitres;
                        if (h < bestHead) { bestHead = h; outX = cx; outY = upY + 1; outZ = cz; outLitres = upL; found = true; }
                        break;
                    }
                    upY++;
                    if (upY > cy && pipeVisited.Count < PipeSearchCap && pipeVisited.Add((cx, upY, cz)))
                        pipeBfs.Enqueue((cx, upY, cz));
                }

                // 2. Step downward (-Y) for dipped/inverted U-tube siphons under walls or roads!
                if (cy - 1 >= 1 && pipeVisited.Add((cx, cy - 1, cz)))
                {
                    probe2.Set(cx, cy - 1, cz);
                    if (ba.GetChunkAtBlockPos(probe2) != null && CanOccupy(ba, probe2)
                        && !HasBarrier(ba, cx, cy, cz, BlockFacing.DOWN, cx, cy - 1, cz, BlockFacing.UP)
                        && PermittedTransfer(cx, cy, cz, cx, cy - 1, cz, by)
                        && FindLakeAt(cx, cy - 1, cz) == null)
                    {
                        int dl = PeekCellLitres(ba, cx, cy - 1, cz, out _, out bool isOcean);
                        if (!isOcean)
                        {
                            if (dl < FullLitres)
                            {
                                double h = (cy - 1) + (double)dl / FullLitres;
                                if (h < bestHead) { bestHead = h; outX = cx; outY = cy - 1; outZ = cz; outLitres = dl; found = true; }
                            }
                            else
                            {
                                pipeBfs.Enqueue((cx, cy - 1, cz));
                            }
                        }
                    }
                }

                // 3. Step horizontally along 4 cardinals.
                for (int i = 0; i < 4; i++)
                {
                    int nx = cx + Card[i].Dx, nz = cz + Card[i].Dz;
                    if (!pipeVisited.Add((nx, cy, nz))) continue;
                    probe2.Set(nx, cy, nz);
                    if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)
                        || HasBarrier(ba, cx, cy, cz, Card[i].OutFace, nx, cy, nz, Card[i].InFace)
                        || !PermittedTransfer(cx, cy, cz, nx, cy, nz, by)
                        || FindLakeAt(nx, cy, nz) != null)
                        continue;
                    int nl = PeekCellLitres(ba, nx, cy, nz, out _, out bool isOcean);
                    if (isOcean) continue;
                    if (nl < FullLitres)
                    {
                        double h = cy + (double)nl / FullLitres;
                        if (h < bestHead) { bestHead = h; outX = nx; outY = cy; outZ = nz; outLitres = nl; found = true; }
                    }
                    else
                    {
                        pipeBfs.Enqueue((nx, cy, nz));
                    }
                }
            }
            return found;
        }

        int DistanceToDrop(IBlockAccessor ba, int x, int y, int z, int dx, int dz, BlockFacing outFace, BlockFacing inFace, IPlayer by)
        {
            if (y <= 1) return 99;
            int px = x, pz = z;
            for (int step = 1; step <= 4; step++)
            {
                int nx = x + dx * step, nz = z + dz * step;
                probe2.Set(nx, y, nz);
                if (ba.GetChunkAtBlockPos(probe2) == null || !CanOccupy(ba, probe2)
                    || HasBarrier(ba, px, y, pz, outFace, nx, y, nz, inFace)
                    || !PermittedTransfer(px, y, pz, nx, y, nz, by))
                    return 99;
                // C2b: Never drop-seek through or into a LakeBody!
                if (FindLakeAt(nx, y, nz) != null) return 99;
                if (step == 1 && PeekEffectiveLitres(ba, nx, y, nz) >= FullLitres) return 99;

                probe2.Set(nx, y - 1, nz);
                if (ba.GetChunkAtBlockPos(probe2) != null
                    && !HasBarrier(ba, nx, y, nz, BlockFacing.DOWN, nx, y - 1, nz, BlockFacing.UP)
                    && PermittedTransfer(nx, y, nz, nx, y - 1, nz, by))
                {
                    if (FindLakeAt(nx, y - 1, nz) is { } downLake)
                    {
                        if (downLake.IsSea || downLake.Level < y - 0.01) return step;
                    }
                    else if (CanOccupy(ba, probe2) && PeekEffectiveLitres(ba, nx, y - 1, nz) < FullLitres)
                    {
                        return step;
                    }
                }

                px = nx; pz = nz;
            }
            return 99;
        }

        int PeekEffectiveLitres(IBlockAccessor ba, int x, int y, int z)
        {
            var k = (x, y, z);
            if (cells.TryGetValue(k, out int v)) return v;
            if (pendingVis.ContainsKey(k)) return 0;
            probe3.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe3) == null) return FullLitres;
            var fl = ba.GetBlock(probe3, BlockLayersAccess.Fluid);
            return IsManagedWater(fl) ? VisToLitres(fl.LiquidLevel) : 0;
        }

        void TransferCell(IBlockAccessor ba, int fx, int fy, int fz, int tx, int ty, int tz, int move, bool salt, IPlayer by)
        {
            var fk = (fx, fy, fz);
            var tk = (tx, ty, tz);
            int fOld = cells.TryGetValue(fk, out int fv) ? fv : 0;
            int tOld = ReadOrAbsorbCellLitres(ba, tx, ty, tz, out _, out bool isOcean);
            if (isOcean) { TransferCellToSea(ba, fx, fy, fz, move, salt, by); return; }
            int actual = Math.Min(move, Math.Min(fOld, FullLitres - tOld));
            if (actual <= 0) return;

            int fNew = fOld - actual;
            int tNew = tOld + actual;
            if (fNew == 0) { cells.Remove(fk); saltCells.Remove(fk); }
            else cells[fk] = fNew;
            cells[tk] = tNew;
            if (salt) saltCells.Add(tk);

            int fOldVis = LitresToVis(fOld), fNewVis = LitresToVis(fNew);
            if (fOldVis != fNewVis) WriteVisualCell(ba, fx, fy, fz, fNewVis, salt);

            int tOldVis = LitresToVis(tOld), tNewVis = LitresToVis(tNew);
            if (tOldVis != tNewVis) WriteVisualCell(ba, tx, ty, tz, tNewVis, salt);

            TotalMoves++;
            TotalLitresMoved += actual;

            if (fNew > 0) Enqueue(fx, fy, fz, by);
            Enqueue(tx, ty, tz, by);
            WakeNeighbours(fx, fy, fz, by);
            WakeNeighbours(tx, ty, tz, by);
            if (fNew < FullLitres)
            {
                // Propagate hydrostatic head drop down a full column so submerged lake sluices at the bottom wake immediately (R2-M4)!
                for (int dy = fy - 1; dy >= Math.Max(1, fy - 16); dy--)
                {
                    if (!cells.TryGetValue((fx, dy, fz), out int bl) || bl < FullLitres) break;
                    WakeOutletLakes(fx, dy, fz);
                    for (int i = 0; i < 4; i++) WakeOutletLakes(fx + Card[i].Dx, dy, fz + Card[i].Dz);
                }
                SeedFromWorldIfWater(ba, fx, fy + 1, fz, by);
                for (int i = 0; i < 4; i++) SeedFromWorldIfWater(ba, fx + Card[i].Dx, fy, fz + Card[i].Dz, by);
            }
        }

        void TransferCellToLake(IBlockAccessor ba, int fx, int fy, int fz, LakeBody lake, int move, bool salt, IPlayer by)
        {
            var fk = (fx, fy, fz);
            int fOld = cells.TryGetValue(fk, out int fv) ? fv : 0;
            int actual = Math.Min(move, fOld);
            if (!lake.IsSea) actual = (int)Math.Min(actual, lake.CapacityLitres - lake.TotalLitres);
            if (actual <= 0) return;

            int fNew = fOld - actual;
            if (fNew == 0) { cells.Remove(fk); saltCells.Remove(fk); }
            else cells[fk] = fNew;
            if (!lake.IsSea) lake.TotalLitres += actual;

            int fOldVis = LitresToVis(fOld), fNewVis = LitresToVis(fNew);
            if (fOldVis != fNewVis) WriteVisualCell(ba, fx, fy, fz, fNewVis, salt);

            if (!lake.IsSea)
            {
                MarkLakeVisualChanged(lake);
                activeLakes.Add(lake.Id);
            }
            TotalMoves++;
            TotalLitresMoved += actual;

            if (fNew > 0) Enqueue(fx, fy, fz, by);
            WakeNeighbours(fx, fy, fz, by);
        }

        void TransferCellToSea(IBlockAccessor ba, int fx, int fy, int fz, int move, bool salt, IPlayer by)
        {
            var fk = (fx, fy, fz);
            int fOld = cells.TryGetValue(fk, out int fv) ? fv : 0;
            int actual = Math.Min(move, fOld);
            if (actual <= 0) return;
            int fNew = fOld - actual;
            if (fNew == 0) { cells.Remove(fk); saltCells.Remove(fk); }
            else cells[fk] = fNew;
            int fOldVis = LitresToVis(fOld), fNewVis = LitresToVis(fNew);
            if (fOldVis != fNewVis) WriteVisualCell(ba, fx, fy, fz, fNewVis, salt);
            TotalMoves++;
            TotalLitresMoved += actual;
            if (fNew > 0) Enqueue(fx, fy, fz, by);
            WakeNeighbours(fx, fy, fz, by);
        }

        // ------------------------------------------------------------ barriers, visuals, claims, chunk waits

        static int LitresToVis(int litres)
        {
            if (litres <= 0) return 0;
            if (litres >= 858) return 7;
            return Math.Clamp((litres * 7 + 999) / 1000, 1, 7);
        }

        static int VisToLitres(int visLevel) => visLevel switch
        {
            <= 0 => 0,
            1 => 142,
            2 => 285,
            3 => 428,
            4 => 571,
            5 => 714,
            6 => 857,
            _ => FullLitres
        };

        void WriteVisualCell(IBlockAccessor ba, int x, int y, int z, int visLevel, bool salt)
        {
            probe2.Set(x, y, z);
            if (ba.GetChunkAtBlockPos(probe2) == null) return;
            int id = visLevel > 0 ? (salt ? saltIds[visLevel] : freshIds[visLevel]) : 0;
            if (batchingVis)
            {
                pendingVis[(x, y, z)] = id;
                return;
            }
            SuppressHooks = true;
            try { ba.SetBlock(id, probe2, BlockLayersAccess.Fluid); }
            finally { SuppressHooks = false; }
            if (id != 0 && HasAdjacentLava(ba, x, y, z)) NotifyAdjacentLava(ba, x, y, z);
        }

        static bool CanOccupy(IBlockAccessor ba, BlockPos pos)
        {
            var sb = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (sb == null || sb.Id == 0) return true;
            return !sb.DisplacesLiquids(ba, pos);
        }

        bool HasBarrier(IBlockAccessor ba, int fx, int fy, int fz, BlockFacing outFace, int tx, int ty, int tz, BlockFacing inFace)
        {
            probe3.Set(fx, fy, fz);
            var fb = ba.GetBlock(probe3, BlockLayersAccess.Solid);
            if (fb != null && fb.Id != 0 && fb.GetLiquidBarrierHeightOnSide(outFace, probe3) >= 0.99f) return true;
            probe3.Set(tx, ty, tz);
            var tb = ba.GetBlock(probe3, BlockLayersAccess.Solid);
            if (tb != null && tb.Id != 0 && tb.GetLiquidBarrierHeightOnSide(inFace, probe3) >= 0.99f) return true;
            return false;
        }

        void RecordWaitingOnChunk(int targetX, int targetY, int targetZ, int wakeX, int wakeY, int wakeZ)
        {
            var ck = (targetX >> 5, targetZ >> 5);
            if (!waitingOnChunk.TryGetValue(ck, out var set))
            {
                if (waitingOnChunk.Count >= 512) return;
                waitingOnChunk[ck] = set = new HashSet<(int, int, int)>();
            }
            if (set.Count < 256) set.Add((wakeX, wakeY, wakeZ));
        }

        void RecordWaitingLakeOnChunk(int targetX, int targetZ, int lakeId)
        {
            var ck = (targetX >> 5, targetZ >> 5);
            if (!waitingLakesByChunk.TryGetValue(ck, out var set))
            {
                if (waitingLakesByChunk.Count >= 512) return;
                waitingLakesByChunk[ck] = set = new HashSet<int>();
            }
            set.Add(lakeId);
        }

        /// <summary>
        /// Land-claim guard for every water movement (C6):
        /// - When <paramref name="by"/> is present, both source and destination must be permitted for <paramref name="by"/>.
        /// - When <paramref name="by"/> is null (passive flow, buckets, reloads), allows unclaimed-&gt;unclaimed and same-owner
        ///   internal flow within a claim, while blocking both unclaimed-&gt;claimed intrusion and claimed-&gt;unclaimed theft!
        /// </summary>
        bool PermittedTransfer(int fx, int fy, int fz, int tx, int ty, int tz, IPlayer by)
        {
            var claims = api.World.Claims;
            if (claims == null) return true;
            claimA.Set(fx, fy, fz);
            claimB.Set(tx, ty, tz);
            if (by != null)
            {
                return claims.TestAccess(by, claimA, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted
                    && claims.TestAccess(by, claimB, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted;
            }
            var cFrom = claims.Get(claimA);
            var cTo = claims.Get(claimB);
            bool hasFrom = cFrom is { Length: > 0 };
            bool hasTo = cTo is { Length: > 0 };
            if (!hasFrom && !hasTo) return true;
            if (hasFrom != hasTo) return false;
            for (int i = 0; i < cTo.Length; i++)
            {
                bool match = false;
                for (int j = 0; j < cFrom.Length; j++)
                {
                    if (string.Equals(cTo[i].OwnedByPlayerUid, cFrom[j].OwnedByPlayerUid, StringComparison.Ordinal))
                    { match = true; break; }
                }
                if (!match) return false;
            }
            for (int i = 0; i < cFrom.Length; i++)
            {
                bool match = false;
                for (int j = 0; j < cTo.Length; j++)
                {
                    if (string.Equals(cFrom[i].OwnedByPlayerUid, cTo[j].OwnedByPlayerUid, StringComparison.Ordinal))
                    { match = true; break; }
                }
                if (!match) return false;
            }
            return true;
        }

        // ------------------------------------------------------------ persistence (Save / Load / Dispose)

        public void Save()
        {
            if (api.WorldManager.SaveGame == null) return;

            // 1. Save exact free-flow cell amounts, active queue flags, and waitingOnChunk (v2).
            using (var ms = new MemoryStream(16 + cells.Count * 17))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(2); // format version 2 (adds waitingOnChunk)
                bw.Write(cells.Count);
                foreach (var kv in cells)
                {
                    var k = kv.Key;
                    byte flags = 0;
                    if (saltCells.Contains(k)) flags |= 1;
                    if (inQueue.Contains(k) || inOverflow.Contains(k)) flags |= 2;
                    bw.Write(k.X); bw.Write(k.Y); bw.Write(k.Z);
                    bw.Write(kv.Value);
                    bw.Write(flags);
                }
                bw.Write(waitingOnChunk.Count);
                foreach (var kv in waitingOnChunk)
                {
                    bw.Write(kv.Key.Cx); bw.Write(kv.Key.Cz);
                    bw.Write(kv.Value.Count);
                    foreach (var p in kv.Value)
                    { bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Z); }
                }
                api.WorldManager.SaveGame.StoreData(CellsSaveKey, ms.ToArray());
            }

            // 2. Save LakeBody list (v3: adds Outlet.OwnerAuthorized).
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(3); // format version 3
                bw.Write(lakes.Count);
                foreach (var l in lakes.Values)
                {
                    bw.Write(l.Id);
                    bw.Write(l.IsSalt);
                    bw.Write(l.IsSea);
                    bw.Write(l.TotalLitres);
                    bw.Write(activeLakes.Contains(l.Id));
                    bw.Write(l.SyncedTopY);
                    bw.Write(l.SyncedVisLevel);
                    bw.Write(l.TargetTopY);
                    bw.Write(l.TargetVisLevel);
                    bw.Write(l.ActiveSweepY);
                    bw.Write(l.ActiveSweepBlockId);
                    bw.Write(l.VisualCursor);
                    bw.Write(l.VisualDirty);

                    bw.Write(l.Columns.Count);
                    foreach (var col in l.Columns)
                    {
                        bw.Write(col.Key.X); bw.Write(col.Key.Z);
                        bw.Write(col.Value.MinY); bw.Write(col.Value.MaxY);
                    }
                    int blkN = l.BlockedCells?.Count ?? 0;
                    bw.Write(blkN);
                    if (l.BlockedCells != null)
                        foreach (var bc in l.BlockedCells)
                        { bw.Write(bc.X); bw.Write(bc.Y); bw.Write(bc.Z); }

                    bw.Write(l.Outlets.Count);
                    foreach (var o in l.Outlets)
                    {
                        bw.Write(o.X); bw.Write(o.Y); bw.Write(o.Z);
                        bw.Write(o.Area);
                        bw.Write(o.TargetLakeId);
                        bw.Write(o.ToSea);
                        bw.Write(o.OwnerAuthorized);
                    }
                }
                bw.Write(waitingLakesByChunk.Count);
                foreach (var kv in waitingLakesByChunk)
                {
                    bw.Write(kv.Key.Cx); bw.Write(kv.Key.Cz);
                    bw.Write(kv.Value.Count);
                    foreach (int lid in kv.Value) bw.Write(lid);
                }
                api.WorldManager.SaveGame.StoreData(LakesSaveKey, ms.ToArray());
            }
        }

        public void Load()
        {
            ClearAll();
            var sg = api.WorldManager.SaveGame;
            if (sg == null) return;

            var cRaw = sg.GetData(CellsSaveKey);
            if (cRaw != null && cRaw.Length >= 8)
            {
                using var ms = new MemoryStream(cRaw);
                using var br = new BinaryReader(ms);
                int ver = br.ReadInt32();
                int n = br.ReadInt32();
                if (ver is 1 or 2 or 3 && n >= 0)
                {
                    for (int i = 0; i < n && ms.Position + 17 <= ms.Length; i++)
                    {
                        int x = br.ReadInt32(), y = br.ReadInt32(), z = br.ReadInt32(), amt = br.ReadInt32();
                        byte flags = br.ReadByte();
                        if (amt <= 0) continue;
                        var k = (x, y, z);
                        cells[k] = Math.Clamp(amt, 1, FullLitres);
                        if ((flags & 1) != 0) saltCells.Add(k);
                        if ((flags & 2) != 0) Enqueue(x, y, z);
                    }
                    if (ver >= 2 && ms.Position + 4 <= ms.Length)
                    {
                        int wCount = br.ReadInt32();
                        for (int i = 0; i < wCount && ms.Position + 12 <= ms.Length; i++)
                        {
                            int cx = br.ReadInt32(), cz = br.ReadInt32(), pCount = br.ReadInt32();
                            if (pCount < 0 || ms.Position + (long)pCount * 12 > ms.Length) break;
                            var set = new HashSet<(int, int, int)>(Math.Min(pCount, 256));
                            for (int j = 0; j < pCount; j++)
                                set.Add((br.ReadInt32(), br.ReadInt32(), br.ReadInt32()));
                            if (set.Count > 0) waitingOnChunk[(cx, cz)] = set;
                        }
                    }
                }
            }

            var lRaw = sg.GetData(LakesSaveKey);
            if (lRaw != null && lRaw.Length >= 8)
            {
                using var ms = new MemoryStream(lRaw);
                using var br = new BinaryReader(ms);
                int ver = br.ReadInt32();
                int n = br.ReadInt32();
                if (ver is 1 or 2 or 3 && n >= 0)
                {
                    int headerSize = ver >= 2 ? (4 + 1 + 1 + 8 + 1 + 29 + 4) : (4 + 1 + 1 + 8 + 1 + 4);
                    for (int i = 0; i < n && ms.Position + headerSize <= ms.Length; i++)
                    {
                        int id = br.ReadInt32();
                        bool isSalt = br.ReadBoolean();
                        bool isSea = br.ReadBoolean();
                        long totalL = br.ReadInt64();
                        bool isAct = br.ReadBoolean();

                        int syncedY = 0, syncedVis = 0, targetY = 0, targetVis = 0, sweepY = int.MinValue, sweepId = -1, cursor = 0;
                        bool visDirty = false;
                        if (ver >= 2)
                        {
                            syncedY = br.ReadInt32(); syncedVis = br.ReadInt32();
                            targetY = br.ReadInt32(); targetVis = br.ReadInt32();
                            sweepY = br.ReadInt32(); sweepId = br.ReadInt32();
                            cursor = br.ReadInt32(); visDirty = br.ReadBoolean();
                        }

                        int colN = br.ReadInt32();
                        if (colN < 0 || ms.Position + (long)colN * 16 > ms.Length) break;
                        var cols = new Dictionary<(int, int), (int, int)>(colN);
                        for (int c = 0; c < colN; c++)
                        {
                            int cx = br.ReadInt32(), cz = br.ReadInt32(), lo = br.ReadInt32(), hi = br.ReadInt32();
                            cols[(cx, cz)] = (lo, hi);
                        }

                        HashSet<(int, int, int)> blocked = null;
                        if (ver >= 2)
                        {
                            if (ms.Position + 4 > ms.Length) break;
                            int blkN = br.ReadInt32();
                            if (blkN < 0 || ms.Position + (long)blkN * 12 > ms.Length) break;
                            if (blkN > 0)
                            {
                                blocked = new HashSet<(int, int, int)>(blkN);
                                for (int b = 0; b < blkN; b++)
                                    blocked.Add((br.ReadInt32(), br.ReadInt32(), br.ReadInt32()));
                            }
                        }

                        var lake = new LakeBody(id, cols, totalL, isSalt, isSea, blocked);
                        if (ver >= 2)
                        {
                            lake.SyncedTopY = syncedY; lake.SyncedVisLevel = syncedVis;
                            lake.TargetTopY = targetY; lake.TargetVisLevel = targetVis;
                            lake.ActiveSweepY = sweepY; lake.ActiveSweepBlockId = sweepId;
                            lake.VisualCursor = Math.Clamp(cursor, 0, lake.AllCols.Length);
                            lake.VisualDirty = visDirty;
                        }

                        if (ms.Position + 4 > ms.Length) break;
                        int outN = br.ReadInt32();
                        int outStride = ver >= 3 ? 26 : 25;
                        if (outN < 0 || ms.Position + (long)outN * outStride > ms.Length) break;
                        for (int o = 0; o < outN; o++)
                        {
                            var loadedOut = new Outlet
                            {
                                X = br.ReadInt32(), Y = br.ReadInt32(), Z = br.ReadInt32(),
                                Area = br.ReadDouble(), TargetLakeId = br.ReadInt32(), ToSea = br.ReadBoolean(),
                                OwnerAuthorized = ver >= 3 && br.ReadBoolean()
                            };
                            lake.Outlets.Add(loadedOut);
                            IndexLakeOutlet(id, loadedOut.X, loadedOut.Y, loadedOut.Z);
                        }

                        lakes[id] = lake;
                        IndexLakeChunks(lake);
                        if (id >= nextLakeId) nextLakeId = id + 1;
                        if (isAct || lake.VisualDirty || lake.HasActiveOutlets()) activeLakes.Add(id);
                    }
                    if (ver >= 2 && ms.Position + 4 <= ms.Length)
                    {
                        int wlCount = br.ReadInt32();
                        for (int i = 0; i < wlCount && ms.Position + 12 <= ms.Length; i++)
                        {
                            int cx = br.ReadInt32(), cz = br.ReadInt32(), idCount = br.ReadInt32();
                            if (idCount < 0 || ms.Position + (long)idCount * 4 > ms.Length) break;
                            var set = new HashSet<int>(idCount);
                            for (int j = 0; j < idCount; j++) set.Add(br.ReadInt32());
                            if (set.Count > 0) waitingLakesByChunk[(cx, cz)] = set;
                        }
                    }
                }
            }
        }
    }
}
