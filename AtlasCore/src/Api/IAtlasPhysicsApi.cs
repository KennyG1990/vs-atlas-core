using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Api
{
    public enum JointType
    {
        RevoluteHinge = 0,
        EntityDraftHitch = 1,
        PrismaticSlider = 2,
        WheelSuspension = 3,
        RopeTether = 4,
        WeldDock = 5,
        /// <summary>Body A turns about a line fixed in the world and can do nothing else: a drawbridge, a hatch, the jib of a crane. The line goes through LocalAnchorB along LocalAxisB in the world, and through LocalAnchorA along LocalAxisA in the body. MinLimit and MaxLimit bound the angle in radians when the second is greater. Exact, and cheaper than a free body.</summary>
        Axle = 6
    }

    public readonly record struct AtlasQuatD(double X, double Y, double Z, double W);

    public sealed class JointSpec
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public JointType Type { get; set; }
        public Guid BodyAId { get; set; }
        public Guid BodyBId { get; set; }
        public long TargetEntityId { get; set; }
        public Vec3d LocalAnchorA { get; set; } = new();
        public Vec3d LocalAnchorB { get; set; } = new();
        public Vec3d LocalAxisA { get; set; } = new(0, 1, 0);
        public Vec3d LocalAxisB { get; set; } = new(0, 1, 0);
        public double MinLimit { get; set; }
        public double MaxLimit { get; set; }
        public double Stiffness { get; set; } = 0.85;
        public double Damping { get; set; } = 0.25;
        public double RestLength { get; set; } = 1.0;
        public double SteerAngleRad { get; set; }
        public double MotorTarget { get; set; }
    }

    public sealed class JointHandle
    {
        public Guid Id { get; init; }
        public JointType Type { get; init; }
        public Guid BodyAId { get; init; }
        public Guid BodyBId { get; init; }
        public long TargetEntityId { get; init; }
        public double CurrentAngleRad { get; set; }
        public double LastStrain { get; set; }
        /// <summary>Axles: how fast the outermost part was when it ran into something, in blocks a second. It stays until somebody has made the noise and puts it back to 0.</summary>
        public double Struck { get; set; }
    }

    /// <summary>How people get up and down it.</summary>
    public enum RopeGrip { None, Rope, Ladder }

    /// <summary>What a rope is made of. The physics follow from these numbers alone.</summary>
    public sealed class RopeSpec
    {
        /// <summary>The name its mod knows it by, "flax" for example.</summary>
        public string Kind { get; set; } = "";
        /// <summary>A texture, like game:block/cloth/reedrope.</summary>
        public string Texture { get; set; } = "game:block/cloth/reedrope";
        public double Thickness { get; set; } = .07;
        public double KgPerBlock { get; set; } = .5;
        /// <summary>The pull it breaks at, in newtons. A ton hangs with 9,810.</summary>
        public double Breaks { get; set; } = 40000;
        /// <summary>How much longer it is just before it breaks: .08 is eight percent.</summary>
        public double Stretch { get; set; } = .08;
        public RopeGrip Grip { get; set; } = RopeGrip.Rope;
        /// <summary>A short stay that is always tight. It costs next to nothing, but it does not bend round things.</summary>
        public bool Straight { get; set; }
        /// <summary>Drawn as links instead of a round line. The texture shows two of them, one above the other.</summary>
        public bool Chain { get; set; }
    }

    /// <summary>What a piece of cloth is made of.</summary>
    public sealed class ClothSpec
    {
        public string Kind { get; set; } = "";
        public string Texture { get; set; } = "game:block/cloth/linen/plain";
        /// <summary>For one block by one.</summary>
        public double KgPerArea { get; set; } = .35;
        /// <summary>What a strip one block wide bears, in newtons, and how much longer it is by then.</summary>
        public double Breaks { get; set; } = 20000;
        public double Stretch { get; set; } = .08;
        /// <summary>What part of the wind goes straight through.</summary>
        public double Leaks { get; set; } = .05;
    }

    /// <summary>A piece of cloth, held at three or four corners. The wind fills it, and what it pulls on its corners a ship or a load feels.</summary>
    public interface ICloth
    {
        Guid Id { get; }
        ClothSpec Spec { get; }
        /// <summary>Four of them, going round. For a triangle the last two are the same.</summary>
        IReadOnlyList<RopeEnd> Corners { get; }
        double Area { get; }
        /// <summary>How much of it is left: 1 without a hole.</summary>
        double Whole { get; }
        /// <summary>Server only: the hardest pull in it as a share of what tears it, and what it pulls at a corner in newtons. Nothing where it is not worked out, because it only hangs on land in a light wind.</summary>
        double Strain { get; }
        Vec3d PullAt(int corner);
        /// <summary>Where corner 0..3 lies right now in world coordinates.</summary>
        Vec3d CornerAt(int corner);
        /// <summary>Does this line of sight go through it, and how far away?</summary>
        bool Nearest(Vec3d eye, Vec3d look, double reach, out double away);
        /// <summary>Something the mod that owns it wants to remember about it.</summary>
        string Note { get; set; }
    }

    /// <summary>How a walkable cable-and-slat span is rigged.</summary>
    public enum SpanStyle
    {
        /// <summary>Two side cables linked by cross slats (catenary plank, bamboo, or log bridge).</summary>
        Deck = 0,
        /// <summary>One lower foot-rope with optional upper handrails (Tibetan 3-rope V-bridge).</summary>
        VBridge = 1,
        /// <summary>Deck cables supported from overhead main cables draped over tower saddles by vertical hangers.</summary>
        Suspension = 2
    }

    public enum SpanState
    {
        Intact = 0,
        LeftCut = 1,
        RightCut = 2,
        HangingFromA = 3,
        HangingFromB = 4,
        Collapsed = 5
    }

    /// <summary>What a walkable cable-and-slat span is made of. Physics follow from these numbers and the RopeWerks coil spec alone.</summary>
    public sealed class SpanSpec
    {
        /// <summary>Mod identifier for style/rendering (e.g. "bridgewerks:catenary").</summary>
        public string Kind { get; set; } = "";
        public SpanStyle Style { get; set; } = SpanStyle.Deck;
        /// <summary>Width between left and right deck cables in blocks (1-3 typical; ~0.4 for VBridge).</summary>
        public double Width { get; set; } = 1.4;
        /// <summary>Deck slat mass per linear block when planked (kg/block).</summary>
        public double SlatKgPerBlock { get; set; } = 18.0;
        /// <summary>Minimum up-normal Y before walkers slide (0.68 ~47 deg; lower for cleated stepped spans).</summary>
        public double MaxSlopeCos { get; set; } = 0.68;
        public bool HasHandrails { get; set; } = true;
        public double HandrailHeight { get; set; } = 1.05;
        /// <summary>Main load-bearing cable spec (from RopeWerks ItemCoil.SpecOf).</summary>
        public RopeSpec Cable { get; set; } = new();
    }

    /// <summary>A lightweight walkable cable-and-slat span backed by real IRopes. Active ~0.04 ms/tick, asleep 0.00 ms/tick.</summary>
    public interface ISpan
    {
        Guid Id { get; }
        SpanSpec Spec { get; }
        SpanState State { get; }
        RopeEnd ALeft { get; }
        RopeEnd ARight { get; }
        RopeEnd BLeft { get; }
        RopeEnd BRight { get; }
        /// <summary>Backing IRope IDs in RopeYard so RopeWerks cutting, strain HUD, and hanging-ladder climbing work natively.</summary>
        Guid LeftRopeId { get; }
        Guid RightRopeId { get; }
        double Length { get; }
        /// <summary>How deep the main cables of a suspension bridge hang below the line between its tower tops, in blocks: tall towers, deep cables, less pull. Nothing for other bridges.</summary>
        double MainSag { get; }
        /// <summary>How much of its strength each tower of a suspension bridge uses, from 0 to 1, where it gives way: left and right at A, left and right at B. Empty for other bridges.</summary>
        IReadOnlyList<double> TowerUse { get; }
        /// <summary>Where the main cables lie on the towers now, in the world. A tower on a ship moves with it.</summary>
        IReadOnlyList<Vec3d> TowerTops { get; }
        /// <summary>What the main cable pulls each tower top with, in newtons, in the same order.</summary>
        IReadOnlyList<Vec3d> TowerPulls { get; }
        /// <summary>Whether that tower still holds its cable. If one of the two under a cable does not, the deck hangs on its own ropes on that side.</summary>
        bool TowerHolds(int top);
        int Stations { get; }
        double Tension { get; }
        double Strain { get; }
        bool[] Planks { get; }
        IReadOnlyList<Vec3d> LeftPoints { get; }
        IReadOnlyList<Vec3d> RightPoints { get; }
        string Note { get; set; }
        /// <summary>Ray-cast against slats for aiming planks, axe, or repairs.</summary>
        bool Nearest(Vec3d eye, Vec3d look, double reach, out int slatIndex, out double along, out double away);
        /// <summary>Exact surface point, normal, and velocity at normalized (u in [0,1], v in [-1,1]). False if missing slat.</summary>
        bool SampleSurface(double u, double v, out Vec3d pos, out Vec3d normal, out Vec3d vel);
    }

    /// <summary>A drum at end B of a rope, with the spare rope on it. It holds, lets rope run out, or winds it in.</summary>
    public sealed class RopeDrive
    {
        /// <summary>The pull it takes to turn it, in newtons. Little for a loose drum. For a brake as much as the brake holds: with more it slips, softly.</summary>
        public double Holds { get; init; } = 60;
        /// <summary>And so many newtons more for every block of rope that is out. A little over the rope's own weight, and it never runs off by itself.</summary>
        public double HoldsPerBlock { get; init; }
        /// <summary>Never lets rope out faster than this, in blocks a second. Nothing: a ratchet.</summary>
        public double OutAtMost { get; init; } = 60;
        /// <summary>Winds in: how hard in newtons, how fast at most, and what both together may come to in watts.</summary>
        public double Pulls { get; init; }
        public double InAtMost { get; init; }
        public double Power { get; init; } = 1e9;
    }

    public enum RopeTie { Loose, World, Body, Hand, Cloth, Hook, Entity }

    /// <summary>How a player moves along a rope: normal hand-over-hand climbing or trolley ziplining.</summary>
    public enum RopeTraverse { Climb = 0, Zipline = 1, FastZipline = 2 }

    /// <summary>What an end of a rope is tied to: nothing, a block in the world, a block of a body, somebody's hand, a corner of a cloth, a lifting hook on another rope, or a dynamic living entity.</summary>
    public sealed class RopeEnd
    {
        public RopeTie Tie { get; private init; }
        public Guid BodyId { get; private init; }
        public Guid ClothId { get; private init; }
        public Guid HookRopeId { get; private init; }
        public bool HookEndB { get; private init; }
        public int Corner { get; private init; }
        public long EntityId { get; private init; }
        /// <summary>Optional rip-out threshold in newtons for <see cref="RopeTie.Entity"/> (0 = never rips out; sustained 0.1 s or 1.6x shock fires RopeCameOff).</summary>
        public double PullOutNewtons { get; private init; }
        /// <summary>The knot, in the world, in the body's own space, or as a yaw-rotated local offset on a tethered entity.</summary>
        public Vec3d At { get; private init; } = new();
        /// <summary>The block it is tied round. When that is gone, so is the knot.</summary>
        public BlockPos Cell { get; private init; }
        /// <summary>Which way a ladder tied here faces, in radians, in the space its knot is measured in.</summary>
        public float Facing { get; set; }
        double knotFactor = 1.0;
        /// <summary>Strength efficiency of the knot or splice at this end in (0.2..1.0]. Default 1.0 (chains, drums, direct API). Plain fiber knots use 0.65; eye-splices use 0.95.</summary>
        public double KnotFactor
        {
            get => knotFactor;
            set => knotFactor = double.IsFinite(value) ? System.Math.Clamp(value, 0.2, 1.0) : 1.0;
        }
        int turns;
        /// <summary>Capstan turns wrapped around the anchor post (0..4). Multiplies holding/paying-out control by exp(2*pi*mu*turns).</summary>
        public int Turns
        {
            get => turns;
            set => turns = System.Math.Clamp(value, 0, 4);
        }

        /// <summary>Euler-Eytelwein capstan holding multiplier exp(2*pi*mu*turns) for a rope or chain wrapped around a post.</summary>
        public static double CapstanMultiplier(int turns, bool chain)
        {
            int n = System.Math.Clamp(turns, 0, 4);
            if (n == 0) return 1.0;
            double mu = chain ? 0.14 : 0.22;
            return System.Math.Min(500.0, System.Math.Exp(2.0 * System.Math.PI * mu * n));
        }

        public static RopeEnd Loose() => new();
        public static RopeEnd ToWorld(Vec3d at, BlockPos block) => new() { Tie = RopeTie.World, At = at.Clone(), Cell = block?.Copy() };
        public static RopeEnd ToBody(Guid body, Vec3d local, BlockPos cell) => new() { Tie = RopeTie.Body, BodyId = body, At = local.Clone(), Cell = cell?.Copy() };
        public static RopeEnd InHand(long entity) => new() { Tie = RopeTie.Hand, EntityId = entity };
        public static RopeEnd ToCloth(Guid cloth, int corner) => new() { Tie = RopeTie.Cloth, ClothId = cloth, Corner = System.Math.Clamp(corner, 0, 3) };
        public static RopeEnd ToHook(Guid parentRopeId, bool endB = false) => new() { Tie = RopeTie.Hook, HookRopeId = parentRopeId, HookEndB = endB };
        public static RopeEnd ToEntity(long entityId, Vec3d localOffset = null, double pullOutNewtons = 0) => new()
        {
            Tie = RopeTie.Entity,
            EntityId = entityId,
            At = localOffset != null && double.IsFinite(localOffset.X) && double.IsFinite(localOffset.Y) && double.IsFinite(localOffset.Z)
                ? localOffset.Clone()
                : new Vec3d(0, 0.8, 0),
            PullOutNewtons = double.IsFinite(pullOutNewtons) && pullOutNewtons > 0 ? pullOutNewtons : 0
        };
    }

    /// <summary>An intermediate pulley sheave (Turns = 0, low bearing friction) or capstan post wrap (Turns = 1..4) that a continuous rope runs through.</summary>
    public sealed class RopeGuide
    {
        public RopeEnd At { get; set; } = RopeEnd.Loose();
        double friction = 0.04;
        /// <summary>Bearing loss per pass for a pulley sheave (~0.04), or capstan mu (~0.22 fiber / 0.14 chain) when Turns &gt; 0.</summary>
        public double Friction
        {
            get => friction;
            set => friction = double.IsFinite(value) ? System.Math.Clamp(value, 0.0, 0.5) : 0.04;
        }
        int turns;
        /// <summary>0 for a rolling pulley sheave; 1..4 for capstan turns around a fixed post.</summary>
        public int Turns
        {
            get => turns;
            set => turns = System.Math.Clamp(value, 0, 4);
        }
    }

    public interface IRope
    {
        Guid Id { get; }
        RopeSpec Spec { get; }
        RopeEnd A { get; }
        RopeEnd B { get; }
        /// <summary>Ordered intermediate pulley sheaves or capstan posts this continuous rope runs through (from A toward B).</summary>
        IReadOnlyList<RopeGuide> Guides { get; }
        /// <summary>How much of it is out, and how much there is. The rest lies coiled at end B.</summary>
        double Length { get; }
        double Full { get; }
        /// <summary>The hardest pull anywhere in it, in newtons, and as a share of what it bears (accounting for knot efficiency).</summary>
        double Tension { get; }
        double Strain { get; }
        /// <summary>Effective breaking strength in newtons after accounting for the weaker knot/splice at either end.</summary>
        double EffectiveBreaks { get; }
        /// <summary>Server only: how fast rope runs off the drum at end B, in blocks a second. Less than nothing while it is wound in.</summary>
        double Running { get; }
        Vec3d PointAt(double along);
        /// <summary>The point nearest to a line of sight: how far along the rope, how far along the line, and how far beside it.</summary>
        bool Nearest(Vec3d eye, Vec3d look, double reach, out double along, out double away, out double beside);
        /// <summary>Something the mod that owns the rope wants to remember about it.</summary>
        string Note { get; set; }
    }

    /// <summary>What a body coming down may lie on without asking.</summary>
    public static class Underfoot
    {
        /// <summary>Air, grass, and what grows wild and has nothing solid about it, such as flowers and ferns. Crops, bushes and whatever somebody has put there do not give way.</summary>
        public static bool GivesWay(Vintagestory.API.Common.Block b) => b == null || b.Id == 0 || b.Replaceable >= 6000 || b.BlockMaterial == Vintagestory.API.Common.EnumBlockMaterial.Plant && b.CollisionBoxes is not { Length: > 0 } && b.EntityClass == null && b.CropProps == null;
    }

    public sealed class SubGridRaycastHit
    {
        public ISubGridBody Body { get; init; }
        public BlockPos LocalPos { get; init; }
        public BlockFacing Face { get; init; }
        public Vec3d WorldHitPos { get; init; }
        public double Distance { get; init; }
    }

    /// <summary>Single solid-terrain impact reported by Layer-0 contact resolution (Cell in body-local coordinates, blocked closing speed in blocks/s).</summary>
    public readonly record struct TerrainStrike(BlockPos Cell, Vec3d WorldPos, double Speed, double MassKg, EnumBlockMaterial TerrainMaterial);

    public interface ISubGridBody
    {
        Guid Id { get; }
        string Name { get; set; }
        Vec3d Position { get; }
        AtlasQuatD Rotation { get; }
        Vec3d LinearVelocity { get; set; }
        Vec3d AngularVelocity { get; set; }
        /// <summary>What its blocks weigh, with what lies in them.</summary>
        double Mass { get; }
        /// <summary>What a push has to get going: its blocks, the water in its hull, and the air in and around its balloons, which weighs nothing but moves along.</summary>
        double Moves { get; }
        /// <summary>How hard it is to turn about its own three axes, in kg m2, balloon air and water in the hull included.</summary>
        Vec3d Inertia { get; }
        /// <summary>The middle of all that moves, balloon air and water in the hull included. It turns about this.</summary>
        Vec3d LocalCenterOfMass { get; }
        /// <summary>The middle of what its blocks weigh.</summary>
        Vec3d WeightAt { get; }
        bool IsSleeping { get; }
        /// <summary>How many of its blocks' worth of space is under water right now.</summary>
        double SubmergedBlocks { get; }
        /// <summary>World Y of the water surface directly above this body, or NaN when dry.</summary>
        double WaterSurfaceY { get; }
        /// <summary>Hydrostatic submersion depth of the body center below the water surface in blocks (0 when dry or above surface).</summary>
        double SubmersionDepth { get; }
        /// <summary>The cloth bags aboard that can hold hot air.</summary>
        IReadOnlyList<IGasBag> Bags { get; }
        /// <summary>Enclosed or open-top dry hull cavities (cabins, holds, and sealed ballast compartments).</summary>
        IReadOnlyList<IHullCavity> Cavities { get; }
        /// <summary>How hard the air around it pushes, in kg per block (1.2 at sea level), how warm it is and where it is going.</summary>
        double AirDensity { get; }
        double OutsideCelsius { get; }
        Vec3d Wind { get; }
        /// <summary>What water and wind hold it back with right now, in newtons.</summary>
        Vec3d Drag { get; }
        /// <summary>Goes up whenever a block is added, changed or taken away.</summary>
        long BlocksVersion { get; }
        /// <summary>It lies on the ground or on another body.</summary>
        bool OnGround { get; }
        bool IsAnchored { get; set; }
        int BlockCount { get; }
        /// <summary>How far its furthest block is from the middle of its weight.</summary>
        double BoundingRadius { get; }
        IReadOnlyDictionary<string, string> Tags { get; }

        /// <summary>
        /// A mod may use any key. Three of them mean something here. <c>atlasClaimOwners</c>: the player ids of those whose own this body is, with commas between them; whoever is in a group with one of them right now counts as well. <c>atlasClaimGroups</c>: the same for groups of the game, by their numbers. <c>atlasWhole</c>: this body loses no blocks when it strikes something, or with 0 it does. A body with owners or groups and without <c>atlasWhole</c> stays whole.
        /// With owners or groups the body can turn into blocks on their land, and a land claim protects the blocks aboard like those on
        /// the ground, from everybody but them. Without either nobody is kept from them, wherever the body is. <c>World.Claims.TestAccess</c> gives the same answer for a block aboard.
        /// </summary>
        void SetTag(string key, string value);
        /// <summary>
        /// What only the server knows about this body. Saved with it like the tags, and never sent to anybody: for places and settings that are nobody else's business. Always empty on a player's side.
        /// A key here has nothing to do with a tag of the same name.
        /// </summary>
        IReadOnlyDictionary<string, string> ServerTags { get; }
        /// <summary>Server only. Nothing as value takes it away.</summary>
        void SetServerTag(string key, string value);
        /// <summary>Local positions of all blocks of this body.</summary>
        IReadOnlyList<BlockPos> GetBlockPositions();
        string GetBlockCode(int lx, int ly, int lz);
        bool SetBlock(int lx, int ly, int lz, string blockCode, byte[] blockEntityNbt = null);
        byte[] GetBlockEntityData(int lx, int ly, int lz);
        bool SetBlockEntityData(int lx, int ly, int lz, byte[] nbt);
        /// <summary>
        /// Server only. Kilograms that lie in one of its blocks on top of what the block weighs, for a load that changes all the time, such as water in a tank. They weigh and have to be set going like the block itself, from the next step on.
        /// Nought takes them away. False when there is no block. It is not saved and does not go over to a piece that comes off: whoever owns the load says it again.
        /// For a container whose load changes now and then, <see cref="IWeighs"/> is enough. Do not push down with the same weight as well.
        /// </summary>
        bool Carry(int lx, int ly, int lz, double kg);
        void AddForce(Vec3d worldForce, Vec3d worldPoint = null);
        void AddImpulse(Vec3d worldImpulse, Vec3d worldPoint = null);
        void AddTorque(Vec3d worldTorque);
        /// <summary>Blocks whose wind somebody else works out, wings for one. The drag of the hull leaves them out. Give all of them each time.</summary>
        void SetOwnWind(IReadOnlyCollection<(int X, int Y, int Z)> cells);
        void Wake();
        /// <summary>Places the body at an exact world center-of-mass position and orientation with zero velocity (used for berths and mooring clamps).</summary>
        void SetPose(Vec3d position, AtlasQuatD rotation);
        Vec3d LocalToWorld(Vec3d localPos);
        Vec3d WorldToLocal(Vec3d worldPos);
        /// <summary>Velocity of the point of this body that is at a world position, turning included.</summary>
        Vec3d VelocityAt(Vec3d worldPoint);
        /// <summary>A direction of the body, turned the way it lies in the world, and back.</summary>
        Vec3d DirectionToWorld(Vec3d local);
        Vec3d DirectionToLocal(Vec3d world);
        /// <summary>Numbers that change all the time (a shaft's speed, a rudder's angle). Set on the server, they reach every player's game smoothly, in step with the movement.</summary>
        void SetSignal(string key, double value);
        double GetSignal(string key);
        /// <summary>Consumes and returns solid-terrain strikes recorded since the previous call (empty when none occurred).</summary>
        IReadOnlyList<TerrainStrike> PopTerrainStrikes();
    }

    /// <summary>Cloth that keeps hot air from rising away. What it carries follows from its size and from how hot it is, nothing else.</summary>
    public interface IGasBag
    {
        /// <summary>In blocks, cloth and all. Nothing: a piece of cloth with no air behind it, as below the highest mouth of a balloon. It is only there to be drawn. It takes no heat and lifts nothing.</summary>
        double Volume { get; }
        double Celsius { get; }
        double Outside { get; }
        double MaxCelsius { get; }
        double LiftKg { get; }
        double MostLiftKg { get; }
        double LiftPerDegreeKg { get; }
        Vec3d LocalCentre { get; }
        /// <summary>Every cell it takes up, cloth and hot air alike, in local coordinates.</summary>
        IReadOnlyCollection<(int X, int Y, int Z)> Space { get; }
        double JoulesPerDegree { get; }
        /// <summary>What goes out through the cloth.</summary>
        double LossWatts { get; }
        /// <summary>And what goes out for each degree it is warmer than the air around.</summary>
        double LossPerDegree { get; }
        void AddHeat(double joules);
        void Vent(double share);
    }

    /// <summary>A dry hull cavity (open hold, sealed cabin, or sealed ballast compartment) with hydrostatic water volume, cabin air, and structural crush depth.</summary>
    public interface IHullCavity
    {
        /// <summary>True when enclosed on all six sides by watertight hull blocks (no open rim).</summary>
        bool Sealed { get; }
        /// <summary>When true, this sealed cavity acts as an intentional ballast tank and will not be automatically bailed dry.</summary>
        bool IsTank { get; set; }
        double Volume { get; }
        /// <summary>Cubic metres of water currently inside this cavity.</summary>
        double Water { get; set; }
        /// <summary>Remaining breathable cabin air fraction in [0..1] (1 = fresh air, 0 = depleted).</summary>
        double Air { get; set; }
        /// <summary>Hydrostatic depth (blocks below water surface) at which the weakest enclosing hull block gives way (Infinity if unsealed).</summary>
        double CrushDepth { get; }
        /// <summary>Local coordinates of the weakest enclosing hull block for this sealed cavity.</summary>
        (int X, int Y, int Z) WeakestCell { get; }
        Vec3d LocalCentre { get; }
        int Floor { get; }
        /// <summary>Exclusive top local Y of this cavity (max cell Y + 1).</summary>
        int Ceiling { get; }
        double Level { get; }
        bool Contains(int x, int y, int z);
        bool Borders(int x, int y, int z);
        /// <summary>Active dynamic orifice leaks (body-local position and area in m^2) simulated via Torricelli orifice flow.</summary>
        IReadOnlyList<(Vec3d LocalPos, double Area)> Leaks { get; }
        /// <summary>Total active dynamic orifice leak area on this cavity in m^2.</summary>
        double LeakArea { get; }
        /// <summary>Adds or enlarges a localized dynamic orifice leak on this cavity (area clamped to [0.002, 0.25] m^2, capped at 16 per cavity).</summary>
        bool AddLeak(Vec3d localPos, double areaSqM);
        /// <summary>Seals the nearest dynamic leak within <paramref name="radius"/> blocks of <paramref name="localPos"/> (or the largest leak when <paramref name="localPos"/> is null).</summary>
        bool PatchLeak(Vec3d localPos, double radius = 2.0);
        /// <summary>Clears all dynamic orifice leaks on this cavity.</summary>
        void ClearLeaks();
    }

    /// <summary>The blocks around a block, whether it stands in the world or sails on a body.</summary>
    public interface IGridView
    {
        Block GetBlock(int x, int y, int z);
        /// <summary>The body it is part of, or null in the world.</summary>
        ISubGridBody Body { get; }
    }

    /// <summary>A block whose shape depends on its neighbours. Implement it on the Block class; Atlas Core then draws it the same way aboard as in the world.</summary>
    public interface IGridMeshed { void OnGridMesh(IGridView grid, int x, int y, int z, ref MeshData mesh); }

    /// <summary>A block with parts that move on a body: wheels, propellers, rudders, ropes. Atlas Core draws them, with shadows.</summary>
    public interface IGridParts
    {
        IEnumerable<GridPart> CreateParts(ICoreClientAPI capi, IGridView grid, int x, int y, int z);
        /// <summary>True when the parts are all there is to see of the block.</summary>
        bool ReplacesBlock => false;
        /// <summary>True when the parts depend on more of the body than the blocks right next to this one, like a balloon with ropes down to the hull.</summary>
        bool WholeBody => false;
    }

    /// <summary>Moving parts for blocks of the game itself, such as its axles and gears.</summary>
    public static class GridLooks
    {
        public static readonly List<(System.Func<Block, bool> Which, IGridParts Parts)> Extra = new();
        internal static IGridParts Of(Block b)
        {
            if (b is IGridParts own) return own;
            foreach (var (which, parts) in Extra) if (which(b)) return parts;
            return null;
        }
    }

    public sealed class GridPart
    {
        /// <summary>In local coordinates of the body.</summary>
        public MeshData Mesh;
        /// <summary>Applied to the mesh before it is placed on the body. Update it in <see cref="Update"/>.</summary>
        public float[] Matrix = Mat4f.Create();
        public System.Action<GridPart, ISubGridBody, float> Update;
        /// <summary>Asked before each picture: a new mesh when the part looks different now, null when it does not. For parts whose looks come from a block entity, which may arrive later than the block.</summary>
        public System.Func<MeshData> Renew;
        public int Glow;
        public bool Hidden, TwoSided;
        /// <summary>Hangs out in the open, like a balloon: nothing aboard shades it.</summary>
        public bool OpenAir;
        /// <summary>Light it gives off, and where. May change every frame.</summary>
        public Vec3f Light;
        public Vec3d LightAt;
        internal MultiTextureMeshRef Ref;
    }

    /// <summary>A block entity that knows what it weighs, because that depends on what is in it. Implement it on the block entity.</summary>
    public interface IWeighs { double Kg { get; } }

    public interface IForceProvider
    {
        string ProviderId { get; }
        void ApplyForces(ISubGridBody body, double dt, ICoreServerAPI sapi);
    }

    public interface IBuoyancyField
    {
        string FieldId { get; }
        bool TrySampleBuoyancy(Vec3d worldPos, out double fluidDensity, out Vec3d flowVelocity);
    }

    public interface IAtlasPhysicsApi
    {
        ISubGridBody GetBody(Guid id);
        /// <summary>
        /// Where on a body somebody stands, in the body's own space, or null when they are not aboard. Ask this instead of turning their world position
        /// into a place on deck: on a slow line, or while their game hangs, that position trails behind a body that moves.
        /// </summary>
        Vec3d WhereAboard(long entityId, Guid bodyId);
        /// <summary>
        /// While a body moves, its blocks stand in the game's hidden dimension, where the game runs them like any others. A click on one, or a block entity's own position, is a place there.
        /// This says which body that is and which of its cells.
        /// </summary>
        bool TryFindAboard(BlockPos pos, out ISubGridBody body, out BlockPos cell);
        /// <summary>
        /// Where somebody is in the world. While a click on a ship's block is being dealt with, their own position is a place among the ship's blocks: there use this. At any other time it is simply their position.
        /// </summary>
        EntityPos PosInWorld(Entity entity);
        /// <summary>Server only: the body an animal, a person or a thing is standing on, or null.</summary>
        ISubGridBody Aboard(Entity entity);
        /// <summary>Server only: everyone and everything standing aboard this body right now — their weight in kilograms and local position on the body.</summary>
        IReadOnlyList<(double Kg, Vec3d Local)> RidersOn(Guid bodyId);
        /// <summary>
        /// Server only. Kilograms that a body passes on to the ground: itself, who is aboard, and what lies on it, hangs on it or is joined to it, as far as neither water nor gas, a rope or another body bears it.
        /// Right while it is at rest, up to a second late after something has changed. The deck of a bridge and another body are no ground. Nought when it touches none, or hangs on an axle. What is anchored passes on everything.
        /// </summary>
        double WeightOnGround(Guid bodyId);
        /// <summary>
        /// Server only. How many newtons may press straight down on this block before what stands under it gives way at its weakest joint: a prop under a roof, a post under a floor. Its own weight is taken off already.
        /// A block counts with what it is made of and how thick it is: a fence bears a sixteenth of a full block of the same wood. Nought when there is nothing, or when it does not reach the ground.
        /// Without end when the block is ground itself, grown rock or soil, and when that land is not loaded.
        /// </summary>
        /// <param name="at">What is at a place, for a question about a post that is gone already or not there yet. It is asked for every block and must not keep the position. Nothing as its answer: what is there in the world. Air is a block too.</param>
        /// <param name="wide">How far the post may spread to the sides on its way down, from 0 to 4 blocks. At 0 only the blocks right under it bear.</param>
        double PillarBears(BlockPos top, System.Func<BlockPos, Block> at = null, int wide = 1);
        /// <summary>
        /// Server only: the way from where somebody stands to a place on the same body, both in the body's own space, over decks and stairs, up ladders if they can climb, and through doors if they open them.
        /// Null: there is none. Whoever walks with the game's own path finder needs no call at all: send them to a place in the world, and aboard they take this way.
        /// </summary>
        IReadOnlyList<Vec3d> FindWayAboard(EntityAgent who, Vec3d localGoal);
        /// <summary>
        /// Server only: the way from where somebody stands to a place in the world — on land, aboard a body, or across a quay, plank or drawbridge between them (including a bridge that is a body of its own).
        /// Waypoints are in world coordinates at the time of the call. Null: there is none. Whoever walks with the game's own path finder needs no call at all.
        /// </summary>
        IReadOnlyList<Vec3d> FindWay(EntityAgent who, Vec3d worldGoal);
        /// <summary>The other way round: where the block of this cell stands, to ask the game's block accessor about it. Null while the body has no such place yet.</summary>
        BlockPos LivePos(Guid bodyId, int x, int y, int z);
        /// <summary>Part of the land and what grows on it, and never part of anything that somebody built.</summary>
        bool IsLandscape(Block block);
        /// <summary>
        /// How far out something that turns round this block may reach before it strikes something: the ship or land it stands on, another ship, or the land its ship passes. The reach asked for when nothing is in the way.
        /// The middle is counted from the corner of the block, and the axis on the grid where the block stands.
        /// </summary>
        double RoomToTurn(BlockPos hub, Vec3d middle, Vec3d axis, double reach);
        /// <summary>Lengths of sail have been torn off a mill here: the sound of it, the shreds, and the half of the cloth that is still good. Only on the server.</summary>
        void TearSails(BlockPos hub, int lengths);
        IReadOnlyList<ISubGridBody> GetAllBodies();
        ISubGridBody CreateBody(string name, Vec3d worldOrigin);
        ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8);
        /// <summary>Lists the connected build at a position without changing anything.</summary>
        bool TryScanBuild(BlockPos seedPos, int maxRadius, out List<BlockPos> blocks, out string error);
        /// <summary>Assembles the whole connected build, or takes nothing and explains why.</summary>
        bool TryAssembleFromWorld(string name, BlockPos seedPos, int maxRadius, out ISubGridBody body, out string error);
        /// <summary>Server only. Makes one body of exactly these blocks. The first one becomes its cell 0 0 0. Ropes that were tied to them are tied to the body. Null when there is nothing.</summary>
        ISubGridBody Assemble(string name, IReadOnlyList<BlockPos> blocks);
        /// <summary>The same, with tags that everybody's game knows from the first moment on.</summary>
        ISubGridBody Assemble(string name, IReadOnlyList<BlockPos> blocks, IReadOnlyDictionary<string, string> tags);
        /// <summary>Server only, the other way round: a body that lies exactly as it was built, turned by nothing, becomes blocks of the world again, with all they hold and the ropes tied to them. False, and nothing happens, when it lies differently or something is in the way.</summary>
        bool SetDown(Guid id);
        bool RemoveBody(Guid id);
        /// <summary>Server only. These blocks come off a body and are one of their own from now on, which goes on just as they were going, with what they hold and the ropes tied to them. Null when there is nothing to part.</summary>
        ISubGridBody Part(Guid id, IReadOnlyCollection<BlockPos> cells);
        /// <summary>Server only. Takes blocks off a body, many at once. They are gone, and nothing drops.</summary>
        void Take(Guid id, IReadOnlyCollection<BlockPos> cells);
        /// <summary>
        /// Server only. A body becomes blocks of the world where it lies, however it lies: turned to the nearest right angle and moved to the nearest place with room for it, at most so many blocks up. Leaves that find no room are left out.
        /// Turned says which block stands for one that lies differently now: it is given the block and where each of its directions points. False, and nothing happens, when there is no room or something somebody claimed is in the way.
        /// </summary>
        bool Settle(Guid id, System.Func<Block, System.Func<Vec3i, Vec3i>, Block> turned = null, int up = 1);

        /// <summary>Client only. Works out what these blocks, which still stand in the world, would be as a body: its bags, its weight. Nothing is shown and nothing changes.</summary>
        ISubGridBody Model(IReadOnlyList<(BlockPos At, Block Block)> blocks);
        /// <summary>Client only. Draws a model where its blocks stand, the way they would look aboard, until it is taken away again.</summary>
        void ShowModel(ISubGridBody model, bool show);

        bool TryCreateJoint(JointSpec spec, out JointHandle handle, out string error);
        bool RemoveJoint(Guid jointId);
        IReadOnlyList<JointHandle> GetAllJoints();
        JointHandle GetJoint(Guid jointId);

        /// <summary>A rope from one end to the other. Both sides: on the server they are worked out, on the client they are what is on screen.</summary>
        IReadOnlyCollection<IRope> Ropes { get; }
        IRope GetRope(Guid id);
        /// <summary>Server only. Without points it lies straight between its ends.</summary>
        IRope AddRope(RopeSpec spec, RopeEnd a, RopeEnd b, double length, double full, IReadOnlyList<Vec3d> points = null);
        void RemoveRope(Guid id);
        /// <summary>Ties an end to something else, or lets it go. The rest of the rope stays as it is.</summary>
        void TieRope(Guid id, bool endB, RopeEnd to);
        /// <summary>Server only. Appends an intermediate pulley sheave or capstan post guide along a rope (max 8 guides).</summary>
        bool AddRopeGuide(Guid id, RopeGuide guide);
        /// <summary>Server only. Removes a pulley or capstan guide at the given index.</summary>
        bool RemoveRopeGuide(Guid id, int index);
        /// <summary>Server only. Removes all intermediate guides from a rope.</summary>
        void ClearRopeGuides(Guid id);
        /// <summary>Server only. Sets capstan turns (0..4) wrapped around the anchor post at end A or B.</summary>
        bool SetRopeTurns(Guid id, bool endB, int turns);
        /// <summary>Server only. Sets knot/splice strength efficiency in (0.2..1.0] at end A or B.</summary>
        bool SetRopeKnotFactor(Guid id, bool endB, double factor);
        void SetRopeLength(Guid id, double length, double full);
        /// <summary>Server only. Puts a drum at end B, or changes how it is held and turned. It lasts until the server stops: whoever owns the drum says it again. Null makes it an ordinary knot, which never gives.</summary>
        void DriveRope(Guid id, RopeDrive drive);
        /// <summary>Server only. Cuts it at a place along it, lying, hanging or under load. The first one is the rope there was, the second one is new and has its end B, with whatever lay coiled there. Null when a side would be shorter than half a block.</summary>
        IRope[] PartRope(Guid id, double along);
        /// <summary>Calls end A end B and the other way round. Nothing moves.</summary>
        void TurnRope(Guid id);
        /// <summary>A body becomes blocks of the world: ties its ropes to those instead. Whoever left the game aboard comes back on them, too. To be called before the body is removed.</summary>
        void MoveRopesAshore(Guid body, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block);
        /// <summary>Gives the rope a swing: the speed at end B, less and less towards end A.</summary>
        void ThrowRope(Guid id, Vec3d speed);
        /// <summary>Who hangs on ropes, on either side.</summary>
        bool IsOnRope(long entityId);
        /// <summary>The rope that somebody hangs on or climbs, on either side. After a cut it is the piece they still hold. Nothing when they hang on none.</summary>
        IRope RopeOf(long entityId);
        /// <summary>Client only: this player takes hold of a rope, or lets go. While they hold on they climb with the walking keys, swing with left and right, slide with sneak and let go with jump.</summary>
        bool GrabRope(Guid id, double along);
        /// <summary>Client only: clip onto a rope with a specific traverse mode (hand climbing or iron/steel zipline trolley).</summary>
        bool GrabRope(Guid id, double along, RopeTraverse mode);
        void LetGoOfRope();
        /// <summary>Client only: the rope this player hangs on.</summary>
        IRope Climbing { get; }
        /// <summary>Server only. A rope has broken in two. The second one is new.</summary>
        event System.Action<IRope, IRope> RopeBroke;
        /// <summary>Server only. An end came off, because its block, its ship or the hand that held it is gone. True means end B.</summary>
        event System.Action<IRope, bool> RopeCameOff;

        /// <summary>Pieces of cloth, on both sides. On the client they lie the way they are on screen.</summary>
        IReadOnlyCollection<ICloth> Cloths { get; }
        ICloth GetCloth(Guid id);
        /// <summary>Server only. A piece of cloth between three or four corners, going round, with so much to spare: .05 is five percent longer each way than the corners are apart. Where it was cut for other corners than those it hangs from now, say so with the last list.</summary>
        ICloth AddCloth(ClothSpec spec, IReadOnlyList<RopeEnd> corners, double slack = .04, IReadOnlyList<Vec3d> cut = null);
        void RemoveCloth(Guid id);
        /// <summary>Server only. Ties a corner to something else, or lets it go.</summary>
        void TieCloth(Guid id, int corner, RopeEnd to);
        /// <summary>Client only. Shows how a piece would hang between these corners and a last one that is still being chosen. Nothing takes it away again.</summary>
        ICloth TryCloth(ClothSpec spec, IReadOnlyList<RopeEnd> corners, Vec3d last, double slack = .04);
        /// <summary>
        /// Client only. A bag of cloth with its mouth held at this place, for the eye. It lies there in a heap and fills with warm air as far as share says, from 0 to 1. The rings are its shape when it is full, from the mouth up: how far each reaches along, how high it is, how far across.
        /// turn turns it about the upright axis, in radians. Disposed of, it is gone.
        /// </summary>
        IDisposable ShowBag(ClothSpec spec, Vec3d mouth, IReadOnlyList<Vec3d> rings, double turn, System.Func<double> share, bool full = false);
        /// <summary>Server only. It has torn, or torn further.</summary>
        event System.Action<ICloth> ClothTore;
        /// <summary>Server only. A corner came off, because what it was tied to is gone.</summary>
        event System.Action<ICloth, int> ClothCameOff;

        /// <summary>Walkable cable-and-slat spans, on both sides. Dynamic length with no arbitrary block cap.</summary>
        IReadOnlyCollection<ISpan> Spans { get; }
        ISpan GetSpan(Guid id);
        /// <summary>Server only. Creates a walkable cable-and-slat span anchored to world blocks or moving SubGridBodies, backed by real IRopes.</summary>
        ISpan AddSpan(SpanSpec spec, RopeEnd aLeft, RopeEnd aRight, RopeEnd bLeft, RopeEnd bRight, double length, bool[] planks = null, IReadOnlyList<Vec3d> towers = null);
        /// <summary>
        /// The same for a suspension bridge, and it says which block each main cable lies on: left and right at A, left and right at B, in the world or aboard a ship. Two cables may lie on one block, also a little beside it.
        /// With bare points the block is looked for: in the point, up to a block below it, and at most half a block beside that. A top with nothing under it is a tower that is gone, and its cable comes off.
        /// Fewer than four are taken for none.
        /// </summary>
        ISpan AddSpan(SpanSpec spec, RopeEnd aLeft, RopeEnd aRight, RopeEnd bLeft, RopeEnd bRight, double length, bool[] planks, IReadOnlyList<RopeEnd> towers);
        void RemoveSpan(Guid id);
        void SetSpanLength(Guid id, double length);
        void SetSpanPlanks(Guid id, bool[] planks);
        void SetSpanSlat(Guid id, int index, bool present);
        /// <summary>Server only. Updates deck slat mass (kg per linear block) when decking material changes (e.g. bamboo, planks, logs, stone masonry, steel grate).</summary>
        void SetSpanSlatMass(Guid id, double slatKgPerBlock);
        void CutSpanCable(Guid id, bool rightSide, double along);
        /// <summary>
        /// Server only. Puts a whole cable in the place of a torn one, between these two knots and as long as the other one, or ties one again that came off its post. The deck comes level within a few seconds, with whoever
        /// stands on it, and the bridge is <see cref="SpanState.Intact"/> from the call on. The torn rope is gone, and that side has a new one of its own. False, and nothing has changed, when that side is whole, when both
        /// are torn, for a bridge on one rope, and when a knot holds nothing or the two lie further apart than the cable is long.
        /// </summary>
        bool MendSpanCable(Guid id, bool rightSide, RopeEnd a, RopeEnd b);
        /// <summary>Server only. A span cable snapped under overload.</summary>
        event System.Action<ISpan> SpanBroke;
        /// <summary>Server only. A span cable was cut (true = right rail).</summary>
        event System.Action<ISpan, bool> SpanCableCut;
        /// <summary>Server only. A span anchor came off (0=ALeft, 1=ARight, 2=BLeft, 3=BRight).</summary>
        event System.Action<ISpan, int> SpanEndCameOff;
        /// <summary>
        /// A tower no longer holds its main cable: the bridge, which of the four tops, and the block of the tower that gave way, or nothing if the top was taken away. Atlas Core only lets go of the cable.
        /// What becomes of the tower is up to the mod that built it.
        /// </summary>
        event System.Action<ISpan, int, BlockPos> SpanTowerGaveWay;

        void RegisterForceProvider(IForceProvider provider);
        void UnregisterForceProvider(string providerId);
        void RegisterBuoyancyField(IBuoyancyField field);
        void UnregisterBuoyancyField(string fieldId);

        SubGridRaycastHit RaycastSubGrids(Vec3d rayOrigin, Vec3d rayDir, double maxRange = 6.0);
        /// <summary>Swept segment hit test against moving SubGridBodies (accounts for PrevPosition -> Position body motion so fast projectiles/harpoons do not tunnel).</summary>
        SubGridRaycastHit RaycastSubGridsSegment(Vec3d from, Vec3d to);

        /// <summary>Current synchronized physics simulation clock in seconds (server simTime; client interpolated play time).</summary>
        double SimTime { get; }
        /// <summary>Local open-water wave exposure in [0..1] at world (x, z): 0 in caves, shallow shores, puddles, and sheltered harbor lees; 1 in deep open sea.</summary>
        double WaveExposureAt(double x, double z);
        /// <summary>Ocean wave surface displacement (blocks above still water) at world (x, z) right now, accounting for local depth and shelter.</summary>
        double WaveHeightAt(double x, double z);
        /// <summary>Ocean wave surface displacement (blocks above still water) at world (x, z) at explicit simulation time <paramref name="time"/>.</summary>
        double WaveHeightAt(double x, double z, double time);
        /// <summary>Ocean wave orbital water velocity (blocks/s) at world (x, z) right now, accounting for local depth and shelter.</summary>
        Vec3d WaveVelocityAt(double x, double z);
        /// <summary>Server only: overrides the wave-driving wind vector (m/s) and optional amplitude scale for weather mods or tests; broadcast to clients.</summary>
        void SetWaveOverride(Vec3d wind, double scale = 1.0);
        /// <summary>Server only: clears any wave override and returns waves to following live world wind.</summary>
        void ClearWaveOverride();
    }
}
