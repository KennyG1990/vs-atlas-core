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
        public int MaxBlocksPerGrid { get; set; } = 12000;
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
        /// <summary>How much water it pushes aside, of a block. Wickerwork fills its cell for the wind and not for the water, which runs through it.</summary>
        internal double Wet = 1;
        /// <summary>Kilograms, when somebody has weighed this very block, because no two of its kind are alike.</summary>
        internal double? Weighed;
        /// <summary>Portion of CellMassKg coming from cargo stowed inside this container block (0 for non-containers or empty containers).</summary>
        internal double CargoKg;
        /// <summary>Nothing gets past it: neither water nor hot air.</summary>
        public bool Tight { get; set; }
        /// <summary>Balloon cloth: whatever it encloses can hold hot air.</summary>
        public bool Cloth { get; set; }
        /// <summary>Share of the cell that is really filled, for blocks such as slabs and fences.</summary>
        public double Fill { get; set; } = 1.0;
        /// <summary>A block that has been worked down to a board, a trough or a slope: how water gets round what is left of it. Nothing for any other.</summary>
        internal Carved Carved;
        /// <summary>Leaves: they give way to everything, catch the wind, and weigh next to nothing.</summary>
        internal bool Leafy;
        /// <summary>Hull bottom shaping profile for ship planking blocks (Curved, Vee, Flat, or None).</summary>
        public HullProfile Hull;
        /// <summary>Custom ground friction / fluke grip coefficient (e.g. 4.0 for an iron anchor). 0 uses default.</summary>
        internal double Grip;
        /// <summary>Anisotropic ground-contact axis: 0 = normal block, 1..2 = wheel along X/Z, 4..9 = sliding runner grade 0..2 along X/Z.</summary>
        internal byte RollAxis;
        /// <summary>Hydrostatic crush depth limit for this block (metres of water below surface).</summary>
        internal double CrushDepth = double.PositiveInfinity;
        /// <summary>A block that hangs on its neighbour and takes up only part of its place (<c>atlasHangs</c>): the box that it fills. Its weight and its underside are there. Nothing for any other.</summary>
        internal Cuboidd Hung;
        internal double WeightX => X + (Hung == null ? .5 : (Hung.X1 + Hung.X2) / 2);
        internal double WeightY => Y + (Hung == null ? .5 : (Hung.Y1 + Hung.Y2) / 2);
        internal double WeightZ => Z + (Hung == null ? .5 : (Hung.Z1 + Hung.Z2) / 2);
        /// <summary>What an entity bumps into.</summary>
        public Cuboidf[] Boxes { get; set; } = System.Array.Empty<Cuboidf>();

        internal VoxelCell CopyAt(int x, int y, int z, byte[] nbt) => new()
        {
            X = x, Y = y, Z = z, BlockCode = BlockCode, ResolvedBlockId = ResolvedBlockId,
            BlockEntityNbt = nbt, CellMassKg = CellMassKg, Weighed = Weighed, CargoKg = CargoKg, Tight = Tight, Cloth = Cloth,
            Fill = Fill, Wet = Wet, Carved = Carved, Leafy = Leafy, Hull = Hull,
            Grip = Grip, RollAxis = RollAxis, CrushDepth = CrushDepth, Hung = Hung, Boxes = Boxes
        };
    }

    /// <summary>The blocks of a body as real blocks of the game, with their contents, somewhere the physics does not need to know.</summary>
    internal interface ILiveBlocks
    {
        bool Put(int x, int y, int z, string code, byte[] nbt);
        void Take(IEnumerable<(int X, int Y, int Z)> cells);
        byte[] Data(int x, int y, int z);
        bool SetData(int x, int y, int z, byte[] nbt);
    }

    /// <summary>What a body puts on the deck of a bridge: up to four places along and across it, in kilograms.</summary>
    internal sealed class DeckLoad
    {
        public Span On; public readonly double[] U = new double[4], Side = new double[4], Kg = new double[4];
        /// <summary>From where to where its underside lies along and across the deck, and where its weight is between that.</summary>
        public double U0, U1, V0, V1, Um, Vm; public int Near;
        /// <summary>How much of what holds it up is this deck, how much of its weight needs holding up at all, and how long it has not touched.</summary>
        public double Part, Rests = 1, Off;
        /// <summary>How much of what it presses with is itself, and has to be moved along with the deck.</summary>
        public double Own = 1;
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

        /// <summary>Accumulated skipped step time (seconds) for distant high-flying ships stepped at 20 Hz instead of 40 Hz.</summary>
        internal double SkippedDt;
        public Vec3d LinearVelocity { get; set; } = new();
        public Vec3d AngularVelocity { get; set; } = new();
        public double Mass { get; private set; } = 1000.0;
        /// <summary>Kilograms that have to go wherever it goes, besides its blocks: the air of its balloons and the water in its hull. What they weigh is reckoned where they are.</summary>
        internal double Along { get; private set; }
        /// <summary>Portion of <see cref="Along"/> from balloon air (moves with the body without net downward weight).</summary>
        internal double AirAlong { get; private set; }
        public double Moves => Mass + Along;
        public Vec3d Inertia => InertiaDiag;
        public Vec3d WeightAt { get; private set; } = new(0.5, 0.5, 0.5);
        HullMap airOf;
        /// <summary>Counts in what goes along with its blocks and has changed since the last step: the air in and around its balloons, the water in its hull, and what somebody has set with <see cref="Carry"/>. The ship stays where it is, only the point it turns about moves, for a balloon weighs more than the ship below it.</summary>
        internal void TakeAir()
        {
            var now = Map; bool any = carriedNew, mapChanged = !ReferenceEquals(now, airOf);
            if (mapChanged) { any |= now.Bags.Count > 0 || Along > 0; airOf = now; }
            if (!any) { double news = 0; foreach (var b in now.Basins) news += System.Math.Abs(b.Water - b.Counted); if (news * Air.Water < System.Math.Max(1, Mass * 1e-4)) return; }
            var from = LocalToWorld(new Vec3d()); var prev = PrevLocalToWorld(new Vec3d()); lock (gate) AddUpLocked(mapChanged); StayAt(from, prev);
        }

        /// <summary>What lies in single blocks on top of what they weigh, and which block it was meant for.</summary>
        Dictionary<(int X, int Y, int Z), (double Kg, string Code)> carried; bool carriedNew;
        public bool Carry(int lx, int ly, int lz, double kg)
        {
            if (!double.IsFinite(kg) || kg < 0) return false;
            lock (gate)
            {
                if (!voxels.TryGetValue((lx, ly, lz), out var cell)) return false;
                double had = carried != null && carried.TryGetValue((lx, ly, lz), out var was) ? was.Kg : 0;
                if (System.Math.Abs(kg - had) < .01 && (kg > 0 || had == 0)) return true;
                if (kg > 0) (carried ??= new())[(lx, ly, lz)] = (kg, cell.BlockCode); else carried.Remove((lx, ly, lz));
                carriedNew = true;
            }
            Wake();
            return true;
        }
        public Vec3d LocalCenterOfMass { get; private set; } = new(0.5, 0.5, 0.5);
        public Vec3d InertiaDiag { get; private set; } = new(2000.0, 2000.0, 2000.0);
        public Vec3d LocalMin { get; private set; } = new();
        public Vec3d LocalMax { get; private set; } = new(1, 1, 1);
        public double BoundingRadius { get; private set; } = 1.5;

        public bool IsSleeping { get; internal set; }
        bool isAnchored;
        public bool IsAnchored { get => isAnchored; set { isAnchored = value; if (value) SkippedDt = 0.0; } }
        public double LowMotionTimer { get; internal set; }
        Vec3d stayedAt, stayedTo, stayedUp; double stayed;
        /// <summary>For a second and a half it has been in the same place but for a hand's breadth, whatever its speed says: it only trembles between the points that it rests on.</summary>
        internal bool Stays(double dt)
        {
            Vec3d to = RotationQuat.RotateVector(new Vec3d(BoundingRadius, 0, 0)), up = RotationQuat.RotateVector(new Vec3d(0, BoundingRadius, 0)); const double near = .12 * .12;
            if (stayedAt == null || stayedAt.SquareDistanceTo(Position) > near || (stayedTo - to).LengthSq() > near || (stayedUp - up).LengthSq() > near) { (stayedAt, stayedTo, stayedUp, stayed) = (Position.Clone(), to, up, 0); return false; }
            return (stayed += dt) > 1.5;
        }
        public long Version { get; internal set; } = 1;
        public long MeshVersion { get; internal set; } = 1;
        public double LastStepDeltaYaw { get; internal set; }
        public Guid? CarrierBodyId { get; internal set; }
        internal readonly Footing Footing = new();
        /// <summary>It stands on wheel springs or hangs on joints, which hold it instead of the ground.</summary>
        internal bool Sprung;
        /// <summary>How it moved when the ground had last been asked.</summary>
        internal V3 HeldV, HeldW;
        V3 pressed, pressedTurn; bool isPressed;
        /// <summary>Somebody who rests on it presses on it at a spot (seen from its middle). It feels that together with what holds it from below.</summary>
        internal void Press(V3 push, V3 at) { pressed += push; pressedTurn += at.Cross(push); isPressed = true; }
        /// <summary>What has been pressed on it since it was last asked, and how that turns it.</summary>
        internal bool Pressed(out V3 push, out V3 turn) { bool any = isPressed; (push, turn) = (pressed, pressedTurn); (pressed, pressedTurn, isPressed) = (default, default, false); return any; }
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
        public double WaterSurfaceY { get; internal set; } = double.NaN;
        public double SubmersionDepth { get; internal set; }
        /// <summary>It rested on solid ground or on another body at the end of the last step.</summary>
        internal bool Grounded { get; set; }
        /// <summary>It rested specifically on world terrain (not only on another moving body) at the end of the last step.</summary>
        internal bool GroundedOnWorld { get; set; }
        /// <summary>The bridges it stands on, and where it presses on them. Nothing for nearly every body.</summary>
        internal List<DeckLoad> Decks;
        /// <summary>True when at least one WheelSuspension joint contacted static world terrain in the current step.</summary>
        internal bool WheelOnWorld { get; set; }
        /// <summary>True when this body was last seen supported by water or world terrain; holds it safely if its chunks unload.</summary>
        internal bool SupportedByWorld { get; set; }
        /// <summary>True when at least one non-span rope pulled upward on this body in the last step (gates bluff-body aeroelastic sway).</summary>
        internal bool Slung { get; set; }
        public bool OnGround => Grounded;
        /// <summary>The line in the world it turns about, if it hangs on one. Then it can do nothing else.</summary>
        internal Axle Axle { get; set; }
        /// <summary>The spot that forces turn it about: its middle, or its axle. In the world and in its own space.</summary>
        internal Vec3d Hub => Axle?.At ?? Position;
        internal Vec3d LocalHub => Axle?.Local ?? LocalCenterOfMass;

        HullMap map; long mapVersion = -1; System.Threading.Tasks.Task<HullMap> making; long makingVersion;
        /// <summary>A ship with more blocks than this has its map drawn beside the game.</summary>
        internal const int Large = 1500;
        /// <summary>
        /// What its shape means for air and water. Drawn anew only when a block changes. For a large ship that takes a while, so it is done beside the game,
        /// and for the tick or two until it is ready the ship flies by the map from before that block: its weight counts at once.
        /// </summary>
        public HullMap Map
        {
            get
            {
                lock (gate)
                {
                    if (map != null && mapVersion == MeshVersion) return map;
                    if (map == null && making != null) { try { making.Wait(); } catch { } if (making.IsCompletedSuccessfully) { ApplySavedLocked(making.Result); (map, mapVersion) = (making.Result, makingVersion); } making = null; if (mapVersion == MeshVersion && savedCelsius == null && savedBasinWater == null && savedBasinAir == null && savedBasinLeaks == null) return map; }
                    bool simple = Simple;
                    if (map != null && savedCelsius == null && savedBasinWater == null && savedBasinAir == null && savedBasinLeaks == null && voxels.Count > Large)
                    {
                        if (making == null) { var cells = ShapeLocked(); makingVersion = MeshVersion; making = System.Threading.Tasks.Task.Run(() => HullMap.Build(cells, simple)); return map; }
                        if (!making.IsCompleted) return map;
                        var made = making.IsCompletedSuccessfully ? making.Result : HullMap.Build(ShapeLocked(), simple);
                        if (!making.IsCompletedSuccessfully) makingVersion = MeshVersion;
                        making = null; made.Inherit(map, Deep); (map, mapVersion) = (made, makingVersion);
                        return map;
                    }
                    var next = HullMap.Build(ShapeLocked(), simple); next.Inherit(map, Deep); ApplySavedLocked(next); map = next;
                    mapVersion = MeshVersion;
                    return map;
                }
            }
        }
        /// <summary>
        /// Non-blocking client/render-thread lookup for <see cref="Map"/>. When the body is large and its map is not ready yet,
        /// kicks off background <see cref="HullMap.Build"/> and returns false without stalling the frame.
        /// </summary>
        public bool TryGetMap(out HullMap ready)
        {
            lock (gate)
            {
                if (map != null && mapVersion == MeshVersion) { ready = map; return true; }
                if (making != null)
                {
                    if (!making.IsCompleted) { ready = map; return false; }
                    if (making.IsCompletedSuccessfully)
                    {
                        var made = making.Result;
                        if (map != null) made.Inherit(map, Deep);
                        ApplySavedLocked(made);
                        (map, mapVersion) = (made, makingVersion);
                    }
                    making = null;
                    if (map != null && mapVersion == MeshVersion) { ready = map; return true; }
                }
                bool simple = Simple;
                if (voxels.Count > 400)
                {
                    var cells = ShapeLocked();
                    makingVersion = MeshVersion;
                    making = System.Threading.Tasks.Task.Run(() => HullMap.Build(cells, simple));
                    ready = map;
                    return false;
                }
                var next = HullMap.Build(ShapeLocked(), simple);
                if (map != null) next.Inherit(map, Deep);
                ApplySavedLocked(next);
                map = next;
                mapVersion = MeshVersion;
                ready = map;
                return true;
            }
        }
        /// <summary>Rooms that stand open to the sea take in what runs through the hole. What is in them counts when they are closed again.</summary>
        /// <returns>Whether more of it came in.</returns>
        internal bool Floods(double dt)
        {
            bool more = false; if (Map.Open is { } holes) foreach (var hole in holes) more |= hole.Runs(Deep(hole.Low) + .5, dt); return more;
        }
        /// <summary>How far under the sea the middle of a cell lies, as the last step found the sea. Not a number: there is none. In a dock that is pumped dry there is none either, however high it stands behind the wall.</summary>
        internal double Deep((int X, int Y, int Z) c)
        {
            if (!double.IsFinite(WaterSurfaceY) || world?.BlockAccessor is not { } blocks) return double.NaN;
            var p = LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5)); double deep = WaterSurfaceY - p.Y; if (deep <= -.5) return deep;
            return blocks.GetBlock(new BlockPos((int)System.Math.Floor(p.X), (int)System.Math.Floor(System.Math.Min(p.Y, WaterSurfaceY - .05)), (int)System.Math.Floor(p.Z), 0), BlockLayersAccess.Fluid)?.IsLiquid() == true ? deep : double.NaN;
        }
        void ApplySavedLocked(HullMap m)
        {
            if (savedCelsius != null) { for (int i = 0; i < System.Math.Min(savedCelsius.Length, m.Bags.Count); i++) if (m.Bags[i].Volume > 0) m.Bags[i].Celsius = savedCelsius[i]; savedCelsius = null; }
            if (savedBasinWater != null) { for (int i = 0; i < System.Math.Min(savedBasinWater.Length, m.Basins.Count); i++) m.Basins[i].Water = System.Math.Clamp(savedBasinWater[i], 0, m.Basins[i].Volume); savedBasinWater = null; }
            if (savedBasinAir != null) { for (int i = 0; i < System.Math.Min(savedBasinAir.Length, m.Basins.Count); i++) m.Basins[i].Air = savedBasinAir[i]; savedBasinAir = null; }
            if (savedBasinLeaks != null)
            {
                for (int i = 0; i + 4 < savedBasinLeaks.Length; i += 5)
                {
                    if (!double.IsFinite(savedBasinLeaks[i])) continue;
                    int bi = (int)System.Math.Round(savedBasinLeaks[i]);
                    if (bi < 0 || bi >= m.Basins.Count) continue;
                    m.Basins[bi].AddLeak(new Vec3d(savedBasinLeaks[i + 1], savedBasinLeaks[i + 2], savedBasinLeaks[i + 3]), savedBasinLeaks[i + 4]);
                }
                savedBasinLeaks = null;
            }
        }
        /// <summary>Its map has been needed before: there may be heat in its bags or water in its hull.</summary>
        internal bool Drawn { get { lock (gate) return map != null; } }
        /// <summary>Has its first map drawn beside the game, while the rest of the launch goes on.</summary>
        internal void Draw() { lock (gate) { if (map != null || making != null) return; var cells = ShapeLocked(); bool simple = Simple; makingVersion = MeshVersion; making = System.Threading.Tasks.Task.Run(() => HullMap.Build(cells, simple)); } }
        HullMap.Cell[] ShapeLocked()
        {
            var all = new HullMap.Cell[voxels.Count]; int k = 0;
            foreach (var c in voxels.Values) all[k++] = new HullMap.Cell(c.X, c.Y, c.Z, c.Tight, c.Cloth, c.Boxes.Length > 0, c.Fill, c.Wet, c.Carved, ownWind.Contains((c.X, c.Y, c.Z)), c.Leafy, c.Hull, c.RollAxis, c.CrushDepth, c.Hung);
            return all;
        }
        HashSet<(int X, int Y, int Z)> ownWind = new();
        public void SetOwnWind(IReadOnlyCollection<(int X, int Y, int Z)> cells) { lock (gate) { if (ownWind.SetEquals(cells)) return; ownWind = new(cells); MeshVersion++; } }
        /// <summary>The way it lies, as nine numbers.</summary>
        internal M3 Turn => new(RotationQuat);
        double[] savedCelsius, savedBasinWater, savedBasinAir, savedBasinLeaks;
        internal double[] BagCelsius { get => Map.Bags.ConvertAll(b => b.Celsius).ToArray(); set => savedCelsius = value; }
        internal double[] BasinWater { get => Map.Basins.ConvertAll(b => b.Water).ToArray(); set => savedBasinWater = value; }
        internal double[] BasinAir { get => Map.Basins.ConvertAll(b => b.Air).ToArray(); set => savedBasinAir = value; }
        internal double[] BasinLeaks
        {
            get
            {
                if (!Drawn) return savedBasinLeaks;
                var basins = Map.Basins;
                int total = 0;
                for (int i = 0; i < basins.Count; i++) total += basins[i].DynamicLeaks.Count;
                if (total == 0) return null;
                var packed = new double[total * 5];
                int k = 0;
                for (int bi = 0; bi < basins.Count; bi++)
                {
                    var dl = basins[bi].DynamicLeaks;
                    for (int li = 0; li < dl.Count; li++)
                    {
                        packed[k++] = bi;
                        packed[k++] = dl[li].At.X;
                        packed[k++] = dl[li].At.Y;
                        packed[k++] = dl[li].At.Z;
                        packed[k++] = dl[li].Area;
                    }
                }
                return packed;
            }
            set => savedBasinLeaks = value;
        }

        readonly List<TerrainStrike> terrainStrikes = new();
        internal void RecordTerrainStrike(TerrainStrike strike)
        {
            if (strike.Cell == null || strike.WorldPos == null || !double.IsFinite(strike.Speed) || strike.Speed <= 0) return;
            lock (gate)
            {
                if (terrainStrikes.Count < 8) { terrainStrikes.Add(strike); return; }
                int weak = 0;
                for (int i = 1; i < terrainStrikes.Count; i++)
                    if (terrainStrikes[i].Speed < terrainStrikes[weak].Speed) weak = i;
                if (strike.Speed > terrainStrikes[weak].Speed) terrainStrikes[weak] = strike;
            }
        }
        public IReadOnlyList<TerrainStrike> PopTerrainStrikes()
        {
            lock (gate)
            {
                if (terrainStrikes.Count == 0) return Array.Empty<TerrainStrike>();
                var copy = terrainStrikes.ToArray();
                terrainStrikes.Clear();
                return copy;
            }
        }
        public IReadOnlyList<IGasBag> Bags => Map.Bags;
        public IReadOnlyList<IHullCavity> Cavities => Map.Basins;
        public double AirDensity { get; internal set; } = Air.Density(15, 0);
        public double OutsideCelsius { get; internal set; } = 15;
        internal AirHere Here, HereNext;                               // pressure and vapour as the body feels them, and as they were told last
        internal double ClimateCelsius = double.NaN, FeltCelsius;    // what the game says it is outside, and what the body feels of it
        public Vec3d Wind { get; internal set; } = new();
        public Vec3d Drag { get; internal set; } = new();
        public long BlocksVersion => MeshVersion;
        internal double WeatherAge = 99;

        readonly Dictionary<string, float> signals = new();
        public void SetSignal(string key, double value) { lock (signals) signals[key] = (float)value; }
        public double GetSignal(string key) { lock (signals) return signals.TryGetValue(key, out float v) ? v : 0; }
        internal Dictionary<string, float> CopySignals() { lock (signals) return new Dictionary<string, float>(signals); }

        (int X, int Y, int Z)[] cellCache = System.Array.Empty<(int, int, int)>();
        long cacheVersion = -1;

        /// <summary>All block positions, without copying their contents. Rebuilt only when a block changes.</summary>
        internal (int X, int Y, int Z)[] Cells() { lock (gate) { RefreshCachesLocked(); return cellCache; } }

        public IReadOnlyList<BlockPos> GetBlockPositions() => System.Array.ConvertAll(Cells(), c => new BlockPos(c.X, c.Y, c.Z, 0));

        internal bool HasCell(int x, int y, int z) { lock (gate) return voxels.TryGetValue((x, y, z), out var c) && c.Boxes.Length > 0; }
        static readonly Cuboidf[] Nothing = System.Array.Empty<Cuboidf>();
        internal Cuboidf[] Boxes(int x, int y, int z) { lock (gate) return voxels.TryGetValue((x, y, z), out var c) ? c.Boxes : Nothing; }
        /// <summary>Counts up whenever there is something else to bump into: a block more or less, a door that swung.</summary>
        internal long ShapeVersion => MeshVersion * 1000003 + swings;
        long swings;
        internal Dictionary<(int, int, int), Cuboidf[]> AllBoxes() { lock (gate) { var d = new Dictionary<(int, int, int), Cuboidf[]>(voxels.Count); foreach (var c in voxels.Values) if (c.Boxes.Length > 0) d[(c.X, c.Y, c.Z)] = c.Boxes; return d; } }
        internal int BlockIdAt(int x, int y, int z) { lock (gate) return voxels.TryGetValue((x, y, z), out var c) ? c.ResolvedBlockId : 0; }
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
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> serverTags = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> ServerTags => serverTags;
        public void SetServerTag(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key) || world?.Side == EnumAppSide.Client) return;
            if (value == null) serverTags.TryRemove(key, out _); else serverTags[key] = value;
        }
        /// <summary>The leaves of trees do not hold it up: it goes through them.</summary>
        internal bool Brushes { get; private set; }
        /// <summary>Rubble / collapsing building piece: skips boat-basin hull flood-fills and settles quickly at rest.</summary>
        internal bool Simple { get; private set; }
        /// <summary>Loose small weight (iron ring load or anchor): auto-settles back into world blocks once resting quietly.</summary>
        internal bool Loose { get; private set; }
        /// <summary>Seconds this loose weight has rested quietly on world ground without strong rope pull.</summary>
        internal double LooseQuiet;
        /// <summary>Aerodynamic vortex-shedding phase and low-pass mean airflow for suspended bluff loads.</summary>
        internal double SwayPhase;
        internal V3 SwayFlow;
        double cellGrip, tagGrip;
        /// <summary>Custom ground friction / fluke grip (&gt; 0 overrides default Friction in GroundContacts). Cell-level atlasGrip only applies to loose weights so stowed anchors never alter a parent ship's hull friction.</summary>
        internal double Grip => Loose ? System.Math.Max(cellGrip, tagGrip) : tagGrip;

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
            if (worldAccessor == null || ReferenceEquals(world, worldAccessor)) return;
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

        bool ResolveCell(VoxelCell cell, Cuboidf[] boxes = null)
        {
            if (world == null || string.IsNullOrEmpty(cell.BlockCode)) return false;
            var b = world.GetBlock(new AssetLocation(cell.BlockCode));
            if (b == null || b.Id == 0) return false;
            bool idChanged = cell.ResolvedBlockId != b.Id;
            cell.ResolvedBlockId = b.Id;
            var at = b.Attributes;
            // A chiselled block that has just been set has no shape until its entity knows it. Till then it is a whole one: as a hole in the hull it would let the sea into a room that was never open.
            if (boxes is { Length: 0 } && b.EntityClass != null && Carved.Counts(b)) boxes = null;
            cell.Boxes = boxes ?? b.CollisionBoxes ?? System.Array.Empty<Cuboidf>();
            double fill = 0; bool whole = false;
            foreach (var x in cell.Boxes)
            {
                if (x == null) continue;
                fill += System.Math.Max(0, x.X2 - x.X1) * System.Math.Max(0, x.Y2 - x.Y1) * System.Math.Max(0, x.Z2 - x.Z1);
                whole |= x.X1 < .01f && x.Y1 < .01f && x.Z1 < .01f && x.X2 > .99f && x.Y2 > .99f && x.Z2 > .99f;
            }
            cell.Fill = System.Math.Clamp(fill, 0.001, 1.0);
            cell.Cloth = at?["atlasCloth"].AsBool(false) == true;
            bool watertight = at?["atlasWatertight"].AsBool(false) == true && cell.Boxes.Length > 0;
            cell.Tight = cell.Cloth || watertight || whole && b.BlockMaterial != EnumBlockMaterial.Leaves && at?["atlasLeaky"].AsBool(false) != true;
            cell.Carved = null; if (!cell.Tight && cell.Boxes.Length > 0 && Carved.Counts(b)) { if (fill > .9995) cell.Tight = true; else cell.Carved = Carved.Of(System.Array.FindAll(cell.Boxes, x => x != null)); }
            cell.CellMassKg = cell.Weighed ?? Weights.Of(b, cell.Boxes);
            cell.Wet = at?["atlasLeaky"].AsBool(false) == true ? System.Math.Min(cell.Fill, cell.CellMassKg / Matter.Density(b)) : cell.Fill;
            cell.Hull = HullShape.ProfileOf(b);
            cell.Grip = at?["atlasGrip"].AsDouble(0) ?? 0;
            cell.CrushDepth = Matter.CrushDepth(b);
            cell.Hung = null;
            if (at?["atlasHangs"].AsBool(false) == true) foreach (var x in cell.Boxes)
            {
                if (x == null) continue; var h = cell.Hung ??= new Cuboidd(x.X1, x.Y1, x.Z1, x.X2, x.Y2, x.Z2);
                h.Set(System.Math.Min(h.X1, x.X1), System.Math.Min(h.Y1, x.Y1), System.Math.Min(h.Z1, x.Z1), System.Math.Max(h.X2, x.X2), System.Math.Max(h.Y2, x.Y2), System.Math.Max(h.Z2, x.Z2));
            }
            cell.RollAxis = 0;
            string runner = at?["atlasRunner"].AsString(null);
            bool hasRunner = !string.IsNullOrEmpty(runner) && !string.Equals(runner, "false", StringComparison.OrdinalIgnoreCase);
            if (at?["atlasRoll"].AsBool(false) == true || hasRunner)
            {
                string ax = at["atlasRollAxis"].AsString(null);
                byte axis;
                if (string.Equals(ax, "x", StringComparison.OrdinalIgnoreCase)) axis = 1;
                else if (string.Equals(ax, "z", StringComparison.OrdinalIgnoreCase)) axis = 2;
                else
                {
                    string side = b.Variant != null && b.Variant.TryGetValue("side", out var sv) ? sv : b.Code?.Path ?? "";
                    axis = (side.EndsWith("east", StringComparison.OrdinalIgnoreCase) || side.EndsWith("west", StringComparison.OrdinalIgnoreCase)) ? (byte)1 : (byte)2;
                }
                if (hasRunner)
                {
                    int grade = string.Equals(runner, "iron", StringComparison.OrdinalIgnoreCase) ? 2
                        : string.Equals(runner, "bone", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    cell.RollAxis = (byte)(4 + grade * 2 + (axis == 1 ? 0 : 1));
                }
                else cell.RollAxis = axis;
            }
            if (cell.Leafy = b.BlockMaterial == EnumBlockMaterial.Leaves) (cell.Boxes, cell.Wet, cell.Fill) = (System.Array.Empty<Cuboidf>(), .03, whole ? 1 : .15);
            return idChanged;
        }

        void RefreshTagFlagsLocked()
        {
            Brushes = tags.ContainsKey("atlasBrushes");
            Simple = tags.ContainsKey("atlasSimple");
            Loose = tags.ContainsKey("atlasLoose");
            tagGrip = tags.TryGetValue("atlasGrip", out var gs) && double.TryParse(gs, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gv) && double.IsFinite(gv) && gv > 0 ? gv : 0;
        }

        public void SetTag(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            bool changed;
            lock (gate)
            {
                if (value == null) changed = tags.Remove(key);
                else if (tags.TryGetValue(key, out var cur) && cur == value) changed = false;
                else { tags[key] = value; changed = true; }
                if (changed) RefreshTagFlagsLocked();
            }
            if (changed) Version++;
        }

        /// <summary>Client: what the server says its tags are.</summary>
        internal void TakeTags(IEnumerable<KeyValuePair<string, string>> all)
        {
            lock (gate) { tags.Clear(); foreach (var (k, v) in all) tags[k] = v; RefreshTagFlagsLocked(); }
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
                copy = c.CopyAt(c.X, c.Y, c.Z, c.BlockEntityNbt?.Clone() as byte[]);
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
                    var data = Live?.Data(c.X, c.Y, c.Z) ?? c.BlockEntityNbt?.Clone() as byte[];
                    list.Add(c.CopyAt(c.X, c.Y, c.Z, data));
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

        /// <summary>Goes up whenever a block's mass changes without altering collision geometry (such as loading or unloading a chest).</summary>
        internal long MassVersion { get; private set; } = 1;
        /// <summary>Goes up whenever what is aboard is added up anew, which water in a hull or a running pump does all the time. Only for what costs next to nothing to work out again.</summary>
        internal long LoadVersion { get; private set; } = 1;

        /// <summary>Doors swing and chiselled blocks have shapes of their own: asks each block what there is to bump into right now.</summary>
        internal void Reshape(System.Func<int, int, int, Cuboidf[]> ask, System.Func<int, int, int, bool> where = null, System.Func<int, int, int, (double Kg, double Cargo)?> weigh = null)
        {
            bool shaped = false, weighed = false; var from = LocalToWorld(new Vec3d()); var prev = PrevLocalToWorld(new Vec3d());
            lock (gate)
            {
                foreach (var c in voxels.Values)
                {
                    if (c.ResolvedBlockId == 0 || where != null && !where(c.X, c.Y, c.Z) || !Bends(c.ResolvedBlockId)) continue;
                    if (weigh?.Invoke(c.X, c.Y, c.Z) is { } w && double.IsFinite(w.Kg) && w.Kg > 0)
                    {
                        double cargo = double.IsFinite(w.Cargo) && w.Cargo > 0 ? w.Cargo : 0;
                        if (System.Math.Abs(w.Kg - c.CellMassKg) > .01 || System.Math.Abs(cargo - c.CargoKg) > .01)
                        {
                            weighed = true;
                            c.Weighed = w.Kg;
                            c.CellMassKg = w.Kg;
                            c.CargoKg = cargo;
                        }
                    }
                    if (ask(c.X, c.Y, c.Z) is not { } boxes) continue;
                    if (ReferenceEquals(boxes, c.Boxes) || Same(boxes, c.Boxes)) continue;
                    var (fill, tight, carved) = (c.Fill, c.Tight, c.Carved);
                    ResolveCell(c, System.Array.FindAll(boxes, b => b != null));
                    swings++;
                    shaped |= System.Math.Abs(fill - c.Fill) > .02 || tight != c.Tight || !ReferenceEquals(carved, c.Carved);
                }
                if (shaped || weighed) RecomputeMassPropertiesLocked();
            }
            if (!shaped && !weighed) return;
            StayAt(from, prev);
            if (shaped) MeshVersion++; else MassVersion++;
            Wake();          // lighter, heavier or with a hole in it: either way it lies differently now
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> bends = new();
        /// <summary>Can what one bumps into change while the block stays the same? Doors and chiselled blocks can, planks cannot, and a ship is mostly planks.</summary>
        bool Bends(int id) => world?.GetBlock(id) is not { } b || b.EntityClass != null || bends.GetOrAdd(b.GetType(), t => t.GetMethod(nameof(Block.GetCollisionBoxes), new[] { typeof(IBlockAccessor), typeof(BlockPos) })?.DeclaringType != typeof(Block));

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
        internal void SetBlocks(IEnumerable<(int X, int Y, int Z, string Code, byte[] Nbt)> blocks)
        {
            lock (gate)
            {
                // Default shape and material depend only on the registered block
                // during this batch. Each voxel still owns its mutable state.
                var defaults = new Dictionary<string, VoxelCell>(StringComparer.Ordinal);
                foreach (var (x, y, z, code, nbt) in blocks)
                {
                    if (string.IsNullOrWhiteSpace(code) || code == "game:air" || code == "air") continue;
                    if (nbt == null && defaults.TryGetValue(code, out var resolved))
                    {
                        voxels[(x, y, z)] = resolved.CopyAt(x, y, z, null);
                        continue;
                    }
                    var cell = new VoxelCell { X = x, Y = y, Z = z, BlockCode = code, BlockEntityNbt = nbt };
                    if (ResolveCell(cell) && nbt == null && cell.Carved == null && world.GetBlock(cell.ResolvedBlockId)?.EntityClass == null)
                        defaults.Add(code, cell);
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
            if (Live != null)
            {
                if (!Live.SetData(lx, ly, lz, nbt)) return false;
                Version++;
                Wake();
                return true;
            }
            NewsAll = true;
            Version++;
            Wake();
            return true;
        }

        /// <summary>The blocks alone: what they weigh, where their middle is and how hard they are to turn about it. Kept, so that a load that changes does not ask every block again.</summary>
        (double Kg, double X, double Y, double Z, double Xx, double Yy, double Zz, double Xy, double Xz, double Yz) own;
        /// <summary>How far the blocks reach from a spot. Another spot is at most as much further from them as it is away from this one.</summary>
        (double R, double X, double Y, double Z) reach;

        void RecomputeMassPropertiesLocked()
        {
            own = default; reach = default; carriedNew = false;
            if (voxels.Count == 0)
            {
                Mass = 500.0; Along = 0; AirAlong = 0; cellGrip = 0; carried = null;
                LocalCenterOfMass = WeightAt = new Vec3d(0.5, 0.5, 0.5);
                InertiaDiag = new Vec3d(500.0, 500.0, 500.0);
                LocalMin = new Vec3d(0, 0, 0);
                LocalMax = new Vec3d(1, 1, 1);
                BoundingRadius = 1.5;
                return;
            }

            double totalM = 0.0, maxGrip = 0.0;
            double sx = 0.0, sy = 0.0, sz = 0.0;
            int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;

            foreach (var c in voxels.Values)
            {
                double m = c.CellMassKg;
                if (c.Grip > maxGrip) maxGrip = c.Grip;
                totalM += m;
                sx += c.WeightX * m;
                sy += c.WeightY * m;
                sz += c.WeightZ * m;
                if (c.X < minX) minX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Z < minZ) minZ = c.Z;
                if (c.X + 1 > maxX) maxX = c.X + 1;
                if (c.Y + 1 > maxY) maxY = c.Y + 1;
                if (c.Z + 1 > maxZ) maxZ = c.Z + 1;
            }

            cellGrip = maxGrip;
            LocalMin = new Vec3d(minX, minY, minZ);
            LocalMax = new Vec3d(maxX, maxY, maxZ);

            double bx = sx / totalM, by = sy / totalM, bz = sz / totalM;
            double ix = 0.0, iy = 0.0, iz = 0.0, xy = 0.0, xz = 0.0, yz = 0.0;
            foreach (var c in voxels.Values)
            {
                double dx = c.WeightX - bx;
                double dy = c.WeightY - by;
                double dz = c.WeightZ - bz;
                double m = c.CellMassKg;
                ix += m * (dy * dy + dz * dz + 1.0 / 6.0);
                iy += m * (dx * dx + dz * dz + 1.0 / 6.0);
                iz += m * (dx * dx + dy * dy + 1.0 / 6.0);
                xy -= m * dx * dy; xz -= m * dx * dz; yz -= m * dy * dz;
            }
            own = (totalM, bx, by, bz, ix, iy, iz, xy, xz, yz);
            // What lay in a block goes with it. The same block set anew keeps it.
            if (carried != null)
            {
                foreach (var (at, load) in carried) if (!voxels.TryGetValue(at, out var c) || c.BlockCode != load.Code) carried.Remove(at);
                if (carried.Count == 0) carried = null;
            }
            AddUpLocked();

            var com = LocalCenterOfMass; double maxR = 1.0;
            foreach (var c in voxels.Values)
            {
                double dx = c.WeightX - com.X, dy = c.WeightY - com.Y, dz = c.WeightZ - com.Z, r = System.Math.Sqrt(dx * dx + dy * dy + dz * dz) + 0.9;
                if (r > maxR) maxR = r;
            }
            reach = (maxR, com.X, com.Y, com.Z); BoundingRadius = maxR;
        }

        /// <summary>The blocks, and what goes along with them: loads that weigh on the body, and air and water that only have to be set going, for their weight is reckoned where they are.</summary>
        void AddUpLocked(bool refreshReach = false)
        {
            carriedNew = false; if (own.Kg <= 0) return;
            double kg = own.Kg, sx = own.X * own.Kg, sy = own.Y * own.Kg, sz = own.Z * own.Kg;
            if (carried != null) foreach (var (at, load) in carried) { kg += load.Kg; sx += (at.X + .5) * load.Kg; sy += (at.Y + .5) * load.Kg; sz += (at.Z + .5) * load.Kg; }
            Mass = System.Math.Max(kg, 5.0);
            var com = WeightAt = new Vec3d(sx / kg, sy / kg, sz / kg); Along = 0; AirAlong = 0;
            if (airOf != null)
            {
                double ax = 0, ay = 0, az = 0;
                foreach (var g in airOf.Bags) { double m = g.Volume * Air.Along; Along += m; AirAlong += m; ax += g.LocalCentre.X * m; ay += g.LocalCentre.Y * m; az += g.LocalCentre.Z * m; }
                foreach (var b in airOf.Basins)
                {
                    b.Counted = b.Water; if (b.Water <= 0) continue;
                    double m = b.Water * Air.Water; b.CountedY = (b.Floor + b.Level) * .5; Along += m; ax += b.Centre.X * m; ay += b.CountedY * m; az += b.Centre.Z * m;
                }
                if (Along > 0) com = new Vec3d((sx + ax) / (kg + Along), (sy + ay) / (kg + Along), (sz + az) / (kg + Along));
            }
            LocalCenterOfMass = com;

            double ix = own.Xx, iy = own.Yy, iz = own.Zz, xy = own.Xy, xz = own.Xz, yz = own.Yz;
            void Add(double m, double x, double y, double z)
            {
                double dx = x - com.X, dy = y - com.Y, dz = z - com.Z;
                ix += m * (dy * dy + dz * dz); iy += m * (dx * dx + dz * dz); iz += m * (dx * dx + dy * dy); xy -= m * dx * dy; xz -= m * dx * dz; yz -= m * dy * dz;
            }
            Add(own.Kg, own.X, own.Y, own.Z);
            if (carried != null) foreach (var (at, load) in carried) { Add(load.Kg, at.X + .5, at.Y + .5, at.Z + .5); double round = load.Kg / 6; ix += round; iy += round; iz += round; }
            if (airOf != null)
            {
                foreach (var g in airOf.Bags)
                {
                    Add(g.Volume * Air.Along, g.LocalCentre.X, g.LocalCentre.Y, g.LocalCentre.Z); var o = g.Spread;
                    ix += Air.Along * o[0]; iy += Air.Along * o[1]; iz += Air.Along * o[2]; xy += Air.Along * o[3]; xz += Air.Along * o[4]; yz += Air.Along * o[5];
                }
                foreach (var b in airOf.Basins) if (b.Counted > 0) Add(b.Counted * Air.Water, b.Centre.X, b.CountedY, b.Centre.Z);
            }
            InertiaDiag = new Vec3d(System.Math.Max(ix, Mass * 0.4), System.Math.Max(iy, Mass * 0.4), System.Math.Max(iz, Mass * 0.4));
            if (refreshReach)
            {
                double maxR = 1.0;
                foreach (var c in voxels.Values)
                {
                    double dx = c.WeightX - com.X, dy = c.WeightY - com.Y, dz = c.WeightZ - com.Z, r = System.Math.Sqrt(dx * dx + dy * dy + dz * dz) + 0.9;
                    if (r > maxR) maxR = r;
                }
                reach = (maxR, com.X, com.Y, com.Z); BoundingRadius = maxR;
            }
            else if (reach.R > 0) BoundingRadius = reach.R + System.Math.Sqrt((com.X - reach.X) * (com.X - reach.X) + (com.Y - reach.Y) * (com.Y - reach.Y) + (com.Z - reach.Z) * (com.Z - reach.Z));
            // The full inertia tensor, inverted once.
            double a = InertiaDiag.X, h = InertiaDiag.Y, e = InertiaDiag.Z;
            (about, aboutCross) = (InertiaDiag, new Vec3d(xy, xz, yz)); LoadVersion++;
            double c00 = h * e - yz * yz, c01 = xz * yz - xy * e, c02 = xy * yz - xz * h;
            double det = a * c00 + xy * c01 + xz * c02;
            if (!(det > 1e-6 * a * h * e)) { inv = new[] { 1 / a, 1 / h, 1 / e, 0, 0, 0 }; return; }
            inv = new[] { c00 / det, (a * e - xz * xz) / det, (a * h - xy * xy) / det, c01 / det, c02 / det, (xy * xz - a * yz) / det };
        }

        double[] inv = { 1e-3, 1e-3, 1e-3, 0, 0, 0 };        // xx yy zz xy xz yz
        internal double[] InverseInertia => inv;
        Vec3d about = new(2000, 2000, 2000), aboutCross = new();
        /// <summary>Its inertia about a line through a spot, both in its own space.</summary>
        internal double InertiaAbout(Vec3d along, Vec3d through)
        {
            var d = LocalCenterOfMass - through; double off = d.LengthSq() - d.Dot(along) * d.Dot(along);
            return along.X * along.X * about.X + along.Y * along.Y * about.Y + along.Z * along.Z * about.Z + 2 * (along.X * along.Y * aboutCross.X + along.X * along.Z * aboutCross.Y + along.Y * along.Z * aboutCross.Z) + Moves * off;
        }
        /// <summary>How fast a spot of the world gives way along n to a push of one newton second.</summary>
        internal double GiveAt(Vec3d p, Vec3d n) { if (Axle != null) return Axle.Give(this, p, n); var r = p - Position; return 1 / Moves + Cross(Spin(Cross(r, n)), r).Dot(n); }
        internal void KickAt(Vec3d p, Vec3d j)
        {
            if (Axle != null) { Axle.Kick(this, p, j); return; }
            LinearVelocity = LinearVelocity + j * (1 / Moves); AngularVelocity = AngularVelocity + Spin(Cross(p - Position, j));
        }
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
            if (Axle != null) { Axle.Kick(this, worldPoint ?? Position, worldImpulse); return; }
            LinearVelocity.Add(worldImpulse.X / Moves, worldImpulse.Y / Moves, worldImpulse.Z / Moves);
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
            if (IsSleeping) SkippedDt = 0.0;
            IsSleeping = false;
            LowMotionTimer = 0.0;
            LooseQuiet = 0.0;
            Axle?.Stir();
        }

        public void SetPose(Vec3d position, AtlasQuatD rotation)
        {
            if (position == null || !IsFinite(position)) return;
            if (!double.IsFinite(rotation.X) || !double.IsFinite(rotation.Y) || !double.IsFinite(rotation.Z) || !double.IsFinite(rotation.W)) return;
            var q = new QuaternionD(rotation.X, rotation.Y, rotation.Z, rotation.W);
            double n2 = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
            if (n2 < 1e-12) return;
            double yawBefore = RotationQuat.ExtractYawRad();
            Position = position.Clone();
            RotationQuat = q.Normalized();
            double dYaw = RotationQuat.ExtractYawRad() - yawBefore;
            while (dYaw > System.Math.PI) dYaw -= 2.0 * System.Math.PI;
            while (dYaw < -System.Math.PI) dYaw += 2.0 * System.Math.PI;
            LastStepDeltaYaw += dYaw;
            LinearVelocity = new Vec3d();
            AngularVelocity = new Vec3d();
            AccumulatedForce.Set(0, 0, 0);
            AccumulatedTorque.Set(0, 0, 0);
            LowMotionTimer = 0.0;
            SkippedDt = 0.0;
            if (!IsAnchored) IsSleeping = false;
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
