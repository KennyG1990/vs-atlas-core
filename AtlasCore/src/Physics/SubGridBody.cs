using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    public sealed class AtlasConfig
    {
        public int MaxBlocksPerGrid { get; set; } = 3000;
        public int MaxJointsPerBody { get; set; } = 12;
        public double MaxLinearSpeed { get; set; } = 35.0;
        public double MaxAngularSpeed { get; set; } = 6.0;
        public double MaxImpulsePerStep { get; set; } = 25000.0;
        public double SleepLinearThreshold { get; set; } = 0.02;
        public double SleepAngularThreshold { get; set; } = 0.02;
        public double SleepDelaySec { get; set; } = 2.0;
    }

    public sealed class VoxelCell
    {
        public int X { get; init; }
        public int Y { get; init; }
        public int Z { get; init; }
        public string BlockCode { get; set; }
        public int ResolvedBlockId { get; set; }
        public byte[] BlockEntityNbt { get; set; }
        public double CellMassKg { get; set; } = 600.0;
        /// <summary>Nothing gets past it: neither water nor hot air.</summary>
        public bool Tight { get; set; }
        /// <summary>Balloon cloth: whatever it encloses can hold hot air.</summary>
        public bool Cloth { get; set; }
        /// <summary>Share of the cell that is really filled, for blocks such as slabs and fences.</summary>
        public double Fill { get; set; } = 1.0;
        /// <summary>What an entity bumps into.</summary>
        public Cuboidf[] Boxes { get; set; } = System.Array.Empty<Cuboidf>();
    }

    /// <summary>The blocks of a body as real blocks of the game, with their contents, somewhere the physics does not need to know.</summary>
    internal interface ILiveBlocks
    {
        bool Put(int x, int y, int z, string code, byte[] nbt);
        byte[] Data(int x, int y, int z);
        bool SetData(int x, int y, int z, byte[] nbt);
    }

    public sealed class SubGridBody : ISubGridBody
    {
        readonly object gate = new();
        readonly Dictionary<(int X, int Y, int Z), VoxelCell> voxels = new();
        readonly Dictionary<string, string> tags = new(StringComparer.OrdinalIgnoreCase);

        IWorldAccessor world;

        public Guid Id { get; }
        public string Name { get; set; }
        public Vec3d Position { get; internal set; } = new();
        public Vec3d PrevPosition { get; internal set; } = new();
        public QuaternionD RotationQuat { get; internal set; } = QuaternionD.Identity;
        public QuaternionD PrevRotationQuat { get; internal set; } = QuaternionD.Identity;
        public AtlasQuatD Rotation => RotationQuat.ToApi();

        public Vec3d LinearVelocity { get; set; } = new();
        public Vec3d AngularVelocity { get; set; } = new();
        public double Mass { get; private set; } = 1000.0;
        public Vec3d LocalCenterOfMass { get; private set; } = new(0.5, 0.5, 0.5);
        public Vec3d InertiaDiag { get; private set; } = new(2000.0, 2000.0, 2000.0);
        public Vec3d LocalMin { get; private set; } = new();
        public Vec3d LocalMax { get; private set; } = new(1, 1, 1);
        public double BoundingRadius { get; private set; } = 1.5;

        public bool IsSleeping { get; internal set; }
        public bool IsAnchored { get; set; }
        public double LowMotionTimer { get; internal set; }
        public long Version { get; internal set; } = 1;
        public long MeshVersion { get; internal set; } = 1;
        public double LastStepDeltaYaw { get; internal set; }
        public Guid? CarrierBodyId { get; internal set; }
        internal long SyncedVersion { get; set; }

        /// <summary>Which berth of the hidden dimension its blocks stand in, counted from 1. 0: none yet.</summary>
        internal int Berth { get; set; }
        /// <summary>Server: its blocks as the game itself runs them. Null until it has a berth.</summary>
        internal ILiveBlocks Live { get; set; }
        /// <summary>Cells that changed since the clients last heard.</summary>
        internal HashSet<(int X, int Y, int Z)> News { get; } = new();
        /// <summary>More changed than News can say.</summary>
        internal bool NewsAll { get; set; }

        public double SubmergedBlocks { get; internal set; }
        /// <summary>It rested on solid ground or on another body at the end of the last step.</summary>
        internal bool Grounded { get; set; }
        public bool OnGround => Grounded;

        HullMap map; long mapVersion = -1;
        /// <summary>What its shape means for air and water. Rebuilt only when a block changes.</summary>
        public HullMap Map
        {
            get
            {
                lock (gate)
                {
                    if (map != null && mapVersion == MeshVersion) return map;
                    map = HullMap.Build(voxels.Values, map);
                    if (savedCelsius != null) for (int i = 0; i < System.Math.Min(savedCelsius.Length, map.Bags.Count); i++) map.Bags[i].Celsius = savedCelsius[i];
                    savedCelsius = null;
                    mapVersion = MeshVersion;
                    return map;
                }
            }
        }
        double[] savedCelsius;
        internal double[] BagCelsius { get => Map.Bags.ConvertAll(b => b.Celsius).ToArray(); set => savedCelsius = value; }
        public IReadOnlyList<IGasBag> Bags => Map.Bags;
        public double AirDensity { get; internal set; } = Air.Density(15, 0);
        public double OutsideCelsius { get; internal set; } = 15;
        public Vec3d Wind { get; internal set; } = new();
        public Vec3d Drag { get; internal set; } = new();
        public long BlocksVersion => MeshVersion;
        internal double WeatherAge = 99;

        readonly Dictionary<string, float> signals = new();
        public void SetSignal(string key, double value) { lock (signals) signals[key] = (float)value; }
        public double GetSignal(string key) { lock (signals) return signals.TryGetValue(key, out float v) ? v : 0; }
        internal Dictionary<string, float> CopySignals() { lock (signals) return new Dictionary<string, float>(signals); }

        (int X, int Y, int Z)[] cellCache = System.Array.Empty<(int, int, int)>(), outerCache = System.Array.Empty<(int, int, int)>();
        long cacheVersion = -1;

        /// <summary>All block positions, without copying their contents. Rebuilt only when a block changes.</summary>
        internal (int X, int Y, int Z)[] Cells() { lock (gate) { RefreshCachesLocked(); return cellCache; } }

        /// <summary>Blocks with an open side or underside: the only ones that can touch land or another body first.</summary>
        internal (int X, int Y, int Z)[] OuterCells() { lock (gate) { RefreshCachesLocked(); return outerCache; } }

        public IReadOnlyList<BlockPos> GetBlockPositions() => System.Array.ConvertAll(Cells(), c => new BlockPos(c.X, c.Y, c.Z, 0));

        internal bool HasCell(int x, int y, int z) { lock (gate) return voxels.TryGetValue((x, y, z), out var c) && c.Boxes.Length > 0; }
        static readonly Cuboidf[] Nothing = System.Array.Empty<Cuboidf>();
        internal Cuboidf[] Boxes(int x, int y, int z) { lock (gate) return voxels.TryGetValue((x, y, z), out var c) ? c.Boxes : Nothing; }
        /// <summary>Cells with something solid in them: how much of the cell it fills.</summary>
        internal (int X, int Y, int Z, double Fill, bool Tight)[] Solids()
        {
            lock (gate)
            {
                if (solidVersion == MeshVersion) return solids;
                var list = new List<(int, int, int, double, bool)>(voxels.Count);
                foreach (var c in voxels.Values) list.Add((c.X, c.Y, c.Z, c.Fill, c.Tight));
                solidVersion = MeshVersion;
                return solids = list.ToArray();
            }
        }
        (int, int, int, double, bool)[] solids = System.Array.Empty<(int, int, int, double, bool)>(); long solidVersion = -1;

        void RefreshCachesLocked()
        {
            if (cacheVersion == MeshVersion && cellCache.Length == voxels.Count) return;
            cellCache = new (int, int, int)[voxels.Count];
            voxels.Keys.CopyTo(cellCache, 0);
            outerCache = System.Array.FindAll(cellCache, c =>
                !voxels.ContainsKey((c.X + 1, c.Y, c.Z)) || !voxels.ContainsKey((c.X - 1, c.Y, c.Z)) ||
                !voxels.ContainsKey((c.X, c.Y, c.Z + 1)) || !voxels.ContainsKey((c.X, c.Y, c.Z - 1)) || !voxels.ContainsKey((c.X, c.Y - 1, c.Z)));
            cacheVersion = MeshVersion;
        }

        /// <summary>Gravity, water and righting. They act on every awake body, so unlike AddForce they must not wake it.</summary>
        internal void AddAmbientForce(Vec3d worldForce, Vec3d worldPoint = null)
        {
            AccumulatedForce.Add(worldForce);
            if (worldPoint != null) AccumulatedTorque.Add(Cross(worldPoint - Position, worldForce));
        }

        public Vec3d AccumulatedForce { get; } = new();
        public Vec3d AccumulatedTorque { get; } = new();
        public IReadOnlyDictionary<string, string> Tags => tags;

        public int BlockCount { get { lock (gate) return voxels.Count; } }

        public SubGridBody(Guid id, string name, Vec3d worldPos, IWorldAccessor worldAccessor = null)
        {
            Id = id;
            Name = string.IsNullOrWhiteSpace(name) ? "subgrid" : name;
            Position = worldPos.Clone();
            PrevPosition = worldPos.Clone();
            world = worldAccessor;
        }

        internal void AttachWorld(IWorldAccessor worldAccessor)
        {
            if (worldAccessor == null) return;
            world = worldAccessor;
            bool changed = false;
            lock (gate)
            {
                foreach (var cell in voxels.Values)
                {
                    if (ResolveCell(cell)) changed = true;
                }
                if (changed) RecomputeMassPropertiesLocked();
            }
            if (changed) MeshVersion++;
        }

        /// <summary>Kilograms per cubic metre for blocks that do not say what their material weighs (the game then says 9999).</summary>
        static double Usual(EnumBlockMaterial m) => m switch
        {
            EnumBlockMaterial.Wood => 600, EnumBlockMaterial.Stone or EnumBlockMaterial.Ceramic or EnumBlockMaterial.Brick or EnumBlockMaterial.Ore => 2500, EnumBlockMaterial.Metal => 7800, EnumBlockMaterial.Glass => 2500,
            EnumBlockMaterial.Cloth or EnumBlockMaterial.Leaves or EnumBlockMaterial.Plant => 150, EnumBlockMaterial.Soil or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel => 1500, EnumBlockMaterial.Ice => 920, EnumBlockMaterial.Snow => 200, _ => 600
        };

        bool ResolveCell(VoxelCell cell, Cuboidf[] boxes = null)
        {
            if (world == null || string.IsNullOrEmpty(cell.BlockCode)) return false;
            var b = world.GetBlock(new AssetLocation(cell.BlockCode));
            if (b == null || b.Id == 0) return false;
            bool idChanged = cell.ResolvedBlockId != b.Id;
            cell.ResolvedBlockId = b.Id;
            var at = b.Attributes;
            cell.Boxes = boxes ?? b.CollisionBoxes ?? System.Array.Empty<Cuboidf>();
            double fill = 0; bool whole = false;
            foreach (var x in cell.Boxes)
            {
                if (x == null) continue;
                fill += System.Math.Max(0, x.X2 - x.X1) * System.Math.Max(0, x.Y2 - x.Y1) * System.Math.Max(0, x.Z2 - x.Z1);
                whole |= x.X1 < .01f && x.Y1 < .01f && x.Z1 < .01f && x.X2 > .99f && x.Y2 > .99f && x.Z2 > .99f;
            }
            cell.Fill = System.Math.Clamp(fill, 0.03, 1.0);
            cell.Cloth = at?["atlasCloth"].AsBool(false) == true;
            cell.Tight = cell.Cloth || whole && b.BlockMaterial != EnumBlockMaterial.Leaves && at?["atlasLeaky"].AsBool(false) != true;
            // What a cubic metre of its material weighs, for the part of the cell it fills, unless the block says what it weighs.
            double own = at?["atlasMass"].AsDouble(0) ?? 0;
            cell.CellMassKg = own > 0 ? own : System.Math.Clamp(b.MaterialDensity is > 0 and < 9000 ? b.MaterialDensity : Usual(b.BlockMaterial), 20, 8000) * cell.Fill;
            return idChanged;
        }

        public void SetTag(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            lock (gate)
            {
                if (value == null) tags.Remove(key);
                else tags[key] = value;
            }
            Version++;
        }

        /// <summary>Client: what the server says its tags are.</summary>
        internal void TakeTags(IEnumerable<KeyValuePair<string, string>> all)
        {
            lock (gate) { tags.Clear(); foreach (var (k, v) in all) tags[k] = v; }
        }

        public string GetBlockCode(int lx, int ly, int lz)
        {
            lock (gate) return voxels.TryGetValue((lx, ly, lz), out var cell) ? cell.BlockCode : null;
        }

        public bool TryGetCell(int lx, int ly, int lz, out VoxelCell copy)
        {
            lock (gate)
            {
                if (!voxels.TryGetValue((lx, ly, lz), out var c)) { copy = null; return false; }
                copy = new VoxelCell
                {
                    X = c.X, Y = c.Y, Z = c.Z,
                    BlockCode = c.BlockCode,
                    ResolvedBlockId = c.ResolvedBlockId,
                    BlockEntityNbt = c.BlockEntityNbt?.Clone() as byte[],
                    CellMassKg = c.CellMassKg, Tight = c.Tight, Cloth = c.Cloth, Fill = c.Fill, Boxes = c.Boxes
                };
                return true;
            }
        }

        /// <summary>Every cell with its block, and whether that block has data of its own that may change how it looks.</summary>
        internal List<(int X, int Y, int Z, int Id, bool Own)> Looks()
        {
            lock (gate)
            {
                var list = new List<(int, int, int, int, bool)>(voxels.Count);
                foreach (var c in voxels.Values) list.Add((c.X, c.Y, c.Z, c.ResolvedBlockId, c.ResolvedBlockId > 0 && world?.GetBlock(c.ResolvedBlockId)?.EntityClass != null));
                return list;
            }
        }

        /// <summary>The cells themselves, for whoever only reads them on this thread.</summary>
        internal VoxelCell[] LiveCells() { lock (gate) { var a = new VoxelCell[voxels.Count]; voxels.Values.CopyTo(a, 0); return a; } }

        public List<VoxelCell> SnapshotCells()
        {
            lock (gate)
            {
                var list = new List<VoxelCell>(voxels.Count);
                foreach (var c in voxels.Values)
                {
                    list.Add(new VoxelCell
                    {
                        X = c.X, Y = c.Y, Z = c.Z,
                        BlockCode = c.BlockCode,
                        ResolvedBlockId = c.ResolvedBlockId,
                        BlockEntityNbt = Live?.Data(c.X, c.Y, c.Z) ?? c.BlockEntityNbt?.Clone() as byte[],
                        CellMassKg = c.CellMassKg, Tight = c.Tight, Cloth = c.Cloth, Fill = c.Fill, Boxes = c.Boxes
                    });
                }
                return list;
            }
        }

        public bool SetBlock(int lx, int ly, int lz, string blockCode, byte[] blockEntityNbt = null)
        {
            bool remove = string.IsNullOrWhiteSpace(blockCode) || blockCode == "game:air" || blockCode == "air";
            // Where the blocks live, the change is made there and comes back as one of its own.
            if (Live != null) return Live.Put(lx, ly, lz, remove ? null : blockCode, blockEntityNbt);
            if (blockEntityNbt != null) NewsAll = true;
            News.Add((lx, ly, lz));
            lock (gate)
            {
                if (remove)
                {
                    if (!voxels.Remove((lx, ly, lz))) return false;
                }
                else
                {
                    var cell = new VoxelCell
                    {
                        X = lx, Y = ly, Z = lz,
                        BlockCode = blockCode,
                        BlockEntityNbt = blockEntityNbt?.Clone() as byte[]
                    };
                    ResolveCell(cell);
                    voxels[(lx, ly, lz)] = cell;
                }
                RecomputeMassPropertiesLocked();
            }
            Version++;
            MeshVersion++;
            Wake();
            return true;
        }

        /// <summary>
        /// Blocks that were placed, broken or exchanged aboard. The ship stays where it is: only its centre of mass moves. True if anything is different now.
        /// </summary>
        internal bool Adopt(IEnumerable<(int X, int Y, int Z, string Code)> changes)
        {
            var from = LocalToWorld(new Vec3d()); var prev = PrevLocalToWorld(new Vec3d()); bool any = false;
            lock (gate)
            {
                foreach (var (x, y, z, code) in changes)
                {
                    if (string.IsNullOrEmpty(code)) { if (!voxels.Remove((x, y, z))) continue; }
                    else
                    {
                        if (voxels.TryGetValue((x, y, z), out var was) && was.BlockCode == code) continue;
                        var cell = new VoxelCell { X = x, Y = y, Z = z, BlockCode = code };
                        ResolveCell(cell);
                        voxels[(x, y, z)] = cell;
                    }
                    News.Add((x, y, z));
                    any = true;
                }
                if (any) RecomputeMassPropertiesLocked();
            }
            if (!any) return false;
            StayAt(from, prev);
            Version++;
            MeshVersion++;
            Wake();
            return true;
        }

        Dictionary<(int X, int Z), int> rainTops; long rainVersion = -1;
        /// <summary>The highest block in a column that rain does not get through.</summary>
        internal int? RainTop(int x, int z)
        {
            lock (gate)
            {
                if (rainTops == null || rainVersion != MeshVersion)
                {
                    rainTops = new();
                    foreach (var c in voxels.Values)
                        if (c.ResolvedBlockId != 0 && world?.GetBlock(c.ResolvedBlockId)?.RainPermeable == false && (!rainTops.TryGetValue((c.X, c.Z), out int top) || c.Y > top)) rainTops[(c.X, c.Z)] = c.Y;
                    rainVersion = MeshVersion;
                }
                return rainTops.TryGetValue((x, z), out int y) ? y : null;
            }
        }

        void StayAt(Vec3d origin, Vec3d prevOrigin)
        {
            var at = Position;
            Position = origin + RotationQuat.RotateVector(LocalCenterOfMass);
            PrevPosition = prevOrigin + PrevRotationQuat.RotateVector(LocalCenterOfMass);
            LinearVelocity = LinearVelocity + Cross(AngularVelocity, Position - at);        // the same motion, seen from the new centre
        }

        /// <summary>Doors swing and chiselled blocks have shapes of their own: asks each block what there is to bump into right now.</summary>
        internal void Reshape(System.Func<int, int, int, Cuboidf[]> ask)
        {
            bool heavier = false; var from = LocalToWorld(new Vec3d()); var prev = PrevLocalToWorld(new Vec3d());
            lock (gate)
            {
                foreach (var c in voxels.Values)
                {
                    if (c.ResolvedBlockId == 0) continue;
                    if (ask(c.X, c.Y, c.Z) is not { } boxes) continue;
                    if (ReferenceEquals(boxes, c.Boxes) || Same(boxes, c.Boxes)) continue;
                    var (fill, tight) = (c.Fill, c.Tight);
                    ResolveCell(c, System.Array.FindAll(boxes, b => b != null));
                    heavier |= System.Math.Abs(fill - c.Fill) > .02 || tight != c.Tight;
                }
                if (heavier) RecomputeMassPropertiesLocked();
            }
            if (!heavier) return;
            StayAt(from, prev);
            MeshVersion++;
        }

        static bool Same(Cuboidf[] a, Cuboidf[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] == null || b[i] == null || !a[i].Equals(b[i])) return false;
            return true;
        }

        /// <summary>What the live blocks hold is written into the cells, for good: the berth is about to go.</summary>
        internal void TakeLiveData()
        {
            if (Live == null) return;
            lock (gate) foreach (var c in voxels.Values) c.BlockEntityNbt = Live.Data(c.X, c.Y, c.Z) ?? c.BlockEntityNbt;
        }

        /// <summary>Many blocks at once: weight and shape are worked out a single time.</summary>
        internal void SetBlocks(IEnumerable<(int X, int Y, int Z, string Code)> blocks)
        {
            lock (gate)
            {
                foreach (var (x, y, z, code) in blocks)
                {
                    var cell = new VoxelCell { X = x, Y = y, Z = z, BlockCode = code };
                    ResolveCell(cell);
                    voxels[(x, y, z)] = cell;
                }
                RecomputeMassPropertiesLocked();
            }
            Version++;
            MeshVersion++;
        }

        public byte[] GetBlockEntityData(int lx, int ly, int lz)
        {
            lock (gate) return voxels.TryGetValue((lx, ly, lz), out var cell) ? Live?.Data(lx, ly, lz) ?? cell.BlockEntityNbt?.Clone() as byte[] : null;
        }

        public bool SetBlockEntityData(int lx, int ly, int lz, byte[] nbt)
        {
            lock (gate)
            {
                if (!voxels.TryGetValue((lx, ly, lz), out var cell)) return false;
                cell.BlockEntityNbt = nbt?.Clone() as byte[];
            }
            if (Live != null) return Live.SetData(lx, ly, lz, nbt);
            NewsAll = true;
            Version++;
            Wake();
            return true;
        }

        void RecomputeMassPropertiesLocked()
        {
            if (voxels.Count == 0)
            {
                Mass = 500.0;
                LocalCenterOfMass = new Vec3d(0.5, 0.5, 0.5);
                InertiaDiag = new Vec3d(500.0, 500.0, 500.0);
                LocalMin = new Vec3d(0, 0, 0);
                LocalMax = new Vec3d(1, 1, 1);
                BoundingRadius = 1.5;
                return;
            }

            double totalM = 0.0;
            double sx = 0.0, sy = 0.0, sz = 0.0;
            int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;

            foreach (var c in voxels.Values)
            {
                double m = c.CellMassKg;
                totalM += m;
                sx += (c.X + 0.5) * m;
                sy += (c.Y + 0.5) * m;
                sz += (c.Z + 0.5) * m;
                if (c.X < minX) minX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Z < minZ) minZ = c.Z;
                if (c.X + 1 > maxX) maxX = c.X + 1;
                if (c.Y + 1 > maxY) maxY = c.Y + 1;
                if (c.Z + 1 > maxZ) maxZ = c.Z + 1;
            }

            Mass = System.Math.Max(totalM, 200.0);
            var com = new Vec3d(sx / Mass, sy / Mass, sz / Mass);
            LocalCenterOfMass = com;
            LocalMin = new Vec3d(minX, minY, minZ);
            LocalMax = new Vec3d(maxX, maxY, maxZ);

            double ix = 0.0, iy = 0.0, iz = 0.0, xy = 0.0, xz = 0.0, yz = 0.0;
            double maxR = 1.0;
            foreach (var c in voxels.Values)
            {
                double dx = (c.X + 0.5) - com.X;
                double dy = (c.Y + 0.5) - com.Y;
                double dz = (c.Z + 0.5) - com.Z;
                double m = c.CellMassKg;
                ix += m * (dy * dy + dz * dz + 1.0 / 6.0);
                iy += m * (dx * dx + dz * dz + 1.0 / 6.0);
                iz += m * (dx * dx + dy * dy + 1.0 / 6.0);
                xy -= m * dx * dy; xz -= m * dx * dz; yz -= m * dy * dz;
                double r = System.Math.Sqrt(dx * dx + dy * dy + dz * dz) + 0.9;
                if (r > maxR) maxR = r;
            }
            InertiaDiag = new Vec3d(System.Math.Max(ix, Mass * 0.4), System.Math.Max(iy, Mass * 0.4), System.Math.Max(iz, Mass * 0.4));
            BoundingRadius = maxR;
            // The full inertia tensor, inverted once.
            double a = InertiaDiag.X, b = InertiaDiag.Y, g = InertiaDiag.Z;
            double c00 = b * g - yz * yz, c01 = xz * yz - xy * g, c02 = xy * yz - xz * b;
            double det = a * c00 + xy * c01 + xz * c02;
            if (!(det > 1e-6 * a * b * g)) { inv = new[] { 1 / a, 1 / b, 1 / g, 0, 0, 0 }; return; }
            inv = new[] { c00 / det, (a * g - xz * xz) / det, (a * b - xy * xy) / det, c01 / det, c02 / det, (xy * xz - a * yz) / det };
        }

        double[] inv = { 1e-3, 1e-3, 1e-3, 0, 0, 0 };        // xx yy zz xy xz yz
        /// <summary>How a turning push (world, newton metres) changes its spin.</summary>
        internal Vec3d Spin(Vec3d torque)
        {
            var t = RotationQuat.UnrotateVector(torque);
            return RotationQuat.RotateVector(new Vec3d(inv[0] * t.X + inv[3] * t.Y + inv[4] * t.Z, inv[3] * t.X + inv[1] * t.Y + inv[5] * t.Z, inv[4] * t.X + inv[5] * t.Y + inv[2] * t.Z));
        }

        public Vec3d VelocityAt(Vec3d p) => LinearVelocity + Cross(AngularVelocity, p - Position);
        public Vec3d DirectionToWorld(Vec3d l) => RotationQuat.RotateVector(l);
        public Vec3d DirectionToLocal(Vec3d w) => RotationQuat.UnrotateVector(w);

        public void AddForce(Vec3d worldForce, Vec3d worldPoint = null)
        {
            if (IsAnchored || worldForce == null || !IsFinite(worldForce)) return;
            Wake();
            AccumulatedForce.Add(worldForce);
            if (worldPoint != null && IsFinite(worldPoint))
            {
                var r = worldPoint - Position;
                AccumulatedTorque.Add(Cross(r, worldForce));
            }
        }

        public void AddImpulse(Vec3d worldImpulse, Vec3d worldPoint = null)
        {
            if (IsAnchored || worldImpulse == null || !IsFinite(worldImpulse)) return;
            Wake();
            LinearVelocity.Add(worldImpulse.X / Mass, worldImpulse.Y / Mass, worldImpulse.Z / Mass);
            if (worldPoint != null && IsFinite(worldPoint))
            {
                var r = worldPoint - Position;
                var torq = Cross(r, worldImpulse);
                AngularVelocity.Add(Spin(torq));
            }
        }

        public void AddTorque(Vec3d worldTorque)
        {
            if (IsAnchored || worldTorque == null || !IsFinite(worldTorque)) return;
            Wake();
            AccumulatedTorque.Add(worldTorque);
        }

        public void Wake()
        {
            IsSleeping = false;
            LowMotionTimer = 0.0;
        }

        public Vec3d LocalToWorld(Vec3d localPos)
        {
            var rel = localPos - LocalCenterOfMass;
            return Position + RotationQuat.RotateVector(rel);
        }

        public Vec3d PrevLocalToWorld(Vec3d localPos)
        {
            var rel = localPos - LocalCenterOfMass;
            return PrevPosition + PrevRotationQuat.RotateVector(rel);
        }

        public Vec3d PrevWorldToLocal(Vec3d worldPos) =>
            PrevRotationQuat.UnrotateVector(worldPos - PrevPosition) + LocalCenterOfMass;

        public Vec3d WorldToLocal(Vec3d worldPos)
        {
            var rel = worldPos - Position;
            return RotationQuat.UnrotateVector(rel) + LocalCenterOfMass;
        }

        public Vec3d[] WorldObbCorners(double alpha = 1.0)
        {
            var pos = Lerp(PrevPosition, Position, alpha);
            var rot = QuaternionD.Slerp(PrevRotationQuat, RotationQuat, alpha);
            Vec3d ToW(double lx, double ly, double lz) => pos + rot.RotateVector(new Vec3d(lx, ly, lz) - LocalCenterOfMass);
            double x0 = LocalMin.X, y0 = LocalMin.Y, z0 = LocalMin.Z;
            double x1 = LocalMax.X, y1 = LocalMax.Y, z1 = LocalMax.Z;
            return new[]
            {
                ToW(x0, y0, z0), ToW(x1, y0, z0), ToW(x1, y0, z1), ToW(x0, y0, z1),
                ToW(x0, y1, z0), ToW(x1, y1, z0), ToW(x1, y1, z1), ToW(x0, y1, z1)
            };
        }

        internal static bool IsFinite(Vec3d v) =>
            double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

        internal static Vec3d Cross(Vec3d a, Vec3d b) => new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        internal static Vec3d Lerp(Vec3d a, Vec3d b, double t) => new(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t);
    }
}
