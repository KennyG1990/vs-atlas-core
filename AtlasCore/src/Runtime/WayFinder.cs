using System;
using System.Collections.Generic;
using AtlasCore.Math;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Essentials;
using Vintagestory.GameContent;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Server: finds routes across land, ships, and drawbridge bodies (any body-to-land, land-to-body, or body-to-body sequence up to 3 seams)
    /// and checks whether a seam stays physically steady and bridgeable while somebody approaches it.
    /// </summary>
    internal static class WayFinder
    {
        internal sealed class Seam
        {
            public Guid? FromBody, ToBody;
            public V3 FromLocal, ToLocal;
            public Vec3d FromWorld, ToWorld;
            public (int X, int Y, int Z)? FromDoor, ToDoor;
            public BlockPos FromWorldDoor, ToWorldDoor;
            public double Cost;

            public Vec3d LiveFrom(SideRegistry reg) => FromBody is { } id && reg.Bodies.TryGetValue(id, out var b) ? b.LocalToWorld(new Vec3d(FromLocal.X, FromLocal.Y, FromLocal.Z)) : FromWorld;
            public Vec3d LiveTo(SideRegistry reg) => ToBody is { } id && reg.Bodies.TryGetValue(id, out var b) ? b.LocalToWorld(new Vec3d(ToLocal.X, ToLocal.Y, ToLocal.Z)) : ToWorld;
        }

        internal enum StageKind { Land, Seam, Deck }

        internal sealed class Stage
        {
            public StageKind Kind;
            public Guid? BodyId;
            public Vec3d WorldTarget;
            public V3 LocalTarget;
            public Seam Seam;
            public bool IsFinal;
        }

        internal sealed class Route
        {
            public readonly List<Stage> Stages = new();
            public readonly List<Vec3d> WorldWaypoints = new();
            public double Cost;
        }

        readonly record struct PairKey(Guid? From, Guid? To, Walker Who);
        sealed class CachedSeams
        {
            public long FromShape, ToShape, TickMs;
            public Vec3d FromPos, ToPos;
            public QuaternionD FromRot, ToRot;
            public List<Seam> Raw;
        }

        const double MinUpY = 0.85;            // ~31.7 deg from upright; rejects raised drawbridges and capsized hulls
        const double MaxAngSpeed = 0.35;       // rad/s
        const double MaxSeamSpeed = 0.75;      // blocks/s at the seam point
        const double MaxRecedeSpeed = 0.30;    // blocks/s moving away along the seam axis
        const double MaxShearSpeed = 0.55;     // blocks/s sliding sideways past the seam
        const double MaxSeamDrop = 1.5;        // blocks drop across a seam
        const double MaxSeamFlat = 1.60;       // max horizontal center-to-center distance across a seam
        const long SeamCacheTtlMs = 400;
        const int MaxLandSearches = 12;
        const int MaxDeckSearches = 24;
        /// <summary>
        /// How much one plan may work out before it gives up. A search that finds nothing goes through all it can reach and costs the most. Counted in searches and never by the clock: on a busy server the
        /// clock runs on while nothing is worked out, and then there was no way where there is one. The limit is for ways with one crossing. Those with two and with three get some more each: a ship beside
        /// rocks that nobody can reach would use up all of it before the bridge to her is tried.
        /// </summary>
        const double MostWork = 10, MoreWork = 6, LandFound = 1, LandLost = 5, DeckAsked = .1, DeckSpots = 750;
        static readonly double[] ProbeDists = { 0.70, 1.05, 1.40 };

        static readonly Dictionary<PairKey, CachedSeams> pairCache = new();
        [ThreadStatic] static BlockPos scratchPos;
        static BlockPos Scratch(int x, int y, int z) { var p = scratchPos ??= new BlockPos(0); p.Set(x, y, z); return p; }

        internal static void Reset() => pairCache.Clear();

        static SideRegistry Reg => AtlasGridRegistry.ForSide(EnumAppSide.Server);
        static int Fl(double v) => (int)System.Math.Floor(v);
        static double Flat(Vec3d a, Vec3d b) => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
        static bool SamePose(Vec3d a, Vec3d b, QuaternionD qa, QuaternionD qb) =>
            (a == null && b == null) || (a != null && b != null && a.SquareDistanceTo(b) <= 0.05 * 0.05 && System.Math.Abs(qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z + qa.W * qb.W) >= 0.99995);

        internal static bool UprightSteady(SubGridBody b) =>
            b != null && b.BlockCount > 0
            && b.RotationQuat.RotateVector(new Vec3d(0, 1, 0)).Y >= MinUpY
            && b.AngularVelocity.Length() <= MaxAngSpeed
            && b.LinearVelocity.Length() <= MaxSeamSpeed + b.AngularVelocity.Length() * b.BoundingRadius;

        /// <summary>Quick check whether any steady body lies near the line from a to b (keeps normal land mobs zero-overhead).</summary>
        internal static bool AnyBodyNearSegment(Vec3d a, Vec3d b)
        {
            var reg = Reg;
            if (reg == null || reg.Bodies.IsEmpty || a == null || b == null) return false;
            var ab = b - a; double abLenSq = ab.LengthSq();
            foreach (var body in reg.Bodies.Values)
            {
                if (!UprightSteady(body)) continue;
                double t = abLenSq > 1e-6 ? GameMath.Clamp((body.Position - a).Dot(ab) / abLenSq, 0, 1) : 0;
                var closest = new Vec3d(a.X + ab.X * t, a.Y + ab.Y * t, a.Z + ab.Z * t);
                double r = body.BoundingRadius + 3.0;
                if (body.Position.SquareDistanceTo(closest) <= r * r) return true;
            }
            return false;
        }

        /// <summary>Fast O(distance) ray check whether solid dry land runs unobstructed straight from a to b (avoids synchronous A* on flat quays next to moored ships).</summary>
        internal static bool DirectLandLineClear(EntityAgent who, Vec3d a, Vec3d b)
        {
            if (who?.World == null || a == null || b == null) return false;
            double dist = Flat(a, b);
            if (dist > 40) return false;
            var w = DeckWalk.Size(who);
            int steps = System.Math.Max(2, (int)System.Math.Ceiling(dist / 0.6));
            double prevY = a.Y;
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                double wx = a.X + (b.X - a.X) * t, wz = a.Z + (b.Z - a.Z) * t;
                if (!WorldFloorAt(who.World, w, Fl(wx), Fl(wz), prevY, w.Step, System.Math.Min(w.Fall, 1.5), out double y)) return false;
                prevY = y;
            }
            return System.Math.Abs(prevY - b.Y) <= System.Math.Max(w.Step, 1.0);
        }

        /// <summary>Determines whether worldGoal sits on a walkable spot of some body, disambiguating solid land right next to a rail.</summary>
        internal static SubGridBody FindGoalBody(EntityAgent who, Vec3d worldGoal, int tolerance, out V3 localGoal)
        {
            localGoal = default;
            var reg = Reg;
            if (reg == null || reg.Bodies.IsEmpty || who == null || worldGoal == null || !SubGridBody.IsFinite(worldGoal)) return null;
            var wsize = DeckWalk.Size(who);
            SubGridBody best = null; V3 bestLocal = default; double bestDist = double.MaxValue; DeckMap bestMap = null;
            foreach (var b in reg.Bodies.Values)
            {
                if (b.BlockCount == 0) continue;
                // Keep body ownership tight to the body's real footprint (tolerance applies inside Plan/DeckMap.Find once ownership is decided).
                double r = b.BoundingRadius + 2.0;
                if (worldGoal.SquareDistanceTo(b.Position) > r * r) continue;
                var loc = Rope.Of(b.WorldToLocal(worldGoal));
                if (!DeckWalk.Within(b, loc, 1.0)) continue;
                var map = DeckWalk.MapOf(b, who);
                if (map.Nearest(loc, 1) is not { } spot) continue;
                var at = map.At(spot);
                double flat = System.Math.Sqrt((at.X - loc.X) * (at.X - loc.X) + (at.Z - loc.Z) * (at.Z - loc.Z));
                double dy = System.Math.Abs(at.Y - loc.Y);
                double maxFlat = System.Math.Max(0.75, wsize.Width * 0.45 + 0.35);
                if (flat > maxFlat || dy > 1.25) continue;
                double d = flat * flat + dy * dy;
                if (d < bestDist) { bestDist = d; best = b; bestLocal = loc; bestMap = map; }
            }
            if (best == null) return null;
            // Verify actual deck support directly under localGoal rather than coarse AABB (prevents tapered bows or U-shaped hulls from hijacking adjacent quay blocks).
            bool onActualDeck = bestMap.HasSupportAt(bestLocal, 0.25, bestLocal.Y - 1.2, bestLocal.Y + 0.5);
            if (!onActualDeck && WorldFloorNear(who.World, wsize, worldGoal, 0.7, 0.7, out double landY))
            {
                double bx = Fl(worldGoal.X) + 0.5, bz = Fl(worldGoal.Z) + 0.5;
                double landDist = (bx - worldGoal.X) * (bx - worldGoal.X) + (bz - worldGoal.Z) * (bz - worldGoal.Z) + (landY - worldGoal.Y) * (landY - worldGoal.Y);
                if (landDist < 0.36 || landDist + 0.04 < bestDist) return null;
            }
            localGoal = bestLocal;
            return best;
        }

        // ------------------------------------------------------------ world surface, support & headroom

        static bool WorldFloorNear(IWorldAccessor world, Walker w, Vec3d near, double stepUp, double dropDown, out double topY) =>
            WorldFloorAt(world, w, Fl(near.X), Fl(near.Z), near.Y, stepUp, dropDown, out topY);

        static bool WorldFloorAt(IWorldAccessor world, Walker w, int bx, int bz, double refY, double stepUp, double dropDown, out double topY)
        {
            topY = double.NaN;
            var ba = world.BlockAccessor;
            var kind = w.OpensDoors ? EnumAICreatureType.Humanoid : EnumAICreatureType.LandCreature;
            double half = System.Math.Min(w.Width, 2.5) / 2 * 0.96;
            int yHi = Fl(refY + stepUp + 0.1), yLo = Fl(refY - dropDown) - 1;
            for (int by = yHi; by >= yLo; by--)
            {
                var p = Scratch(bx, by, bz);
                var blk = ba.GetBlock(p, BlockLayersAccess.MostSolid);
                if (blk == null || blk.Id == 0 || blk.IsLiquid() || !blk.CanStep) continue;
                if (blk.GetTraversalCost(p, kind) > 10000) continue;
                var boxes = blk.GetCollisionBoxes(ba, p);
                if (boxes == null || boxes.Length == 0) continue;
                double best = double.NaN;
                foreach (var c in boxes)
                {
                    if (c == null) continue;
                    double t = by + c.Y2;
                    if (t > refY + stepUp + 0.06 || t < refY - dropDown - 0.06) continue;
                    if (double.IsNaN(best) || t > best) best = t;
                }
                if (double.IsNaN(best)) continue;
                // Feet must not stand submerged in water (never seam from a boat onto the lakebed).
                if (ba.GetBlock(Scratch(bx, Fl(best + 0.15), bz), BlockLayersAccess.Fluid).IsLiquid()) continue;
                if (!WorldHasHeadroom(world, bx + 0.5, bz + 0.5, best + 0.08, best + w.Height - 0.05, half, w.OpensDoors, out _)) continue;
                topY = best;
                return true;
            }
            return false;
        }

        static bool WorldHasSupport(IBlockAccessor ba, Vec3d w, double footR, double minY, double maxY, EnumAICreatureType kind)
        {
            int x0 = Fl(w.X - footR), x1 = Fl(w.X + footR);
            int z0 = Fl(w.Z - footR), z1 = Fl(w.Z + footR);
            int y0 = Fl(minY) - 1, y1 = Fl(maxY);
            for (int bx = x0; bx <= x1; bx++)
                for (int bz = z0; bz <= z1; bz++)
                    for (int by = y1; by >= y0; by--)
                    {
                        var p = Scratch(bx, by, bz);
                        var blk = ba.GetBlock(p, BlockLayersAccess.MostSolid);
                        if (blk == null || blk.Id == 0 || blk.IsLiquid() || !blk.CanStep) continue;
                        if (blk.GetTraversalCost(p, kind) > 10000) continue;
                        var boxes = blk.GetCollisionBoxes(ba, p);
                        if (boxes == null) continue;
                        foreach (var c in boxes)
                        {
                            if (c == null) continue;
                            double t = by + c.Y2;
                            if (t < minY - 0.02 || t > maxY + 0.02) continue;
                            if (bx + c.X1 >= w.X + footR || bx + c.X2 <= w.X - footR || bz + c.Z1 >= w.Z + footR || bz + c.Z2 <= w.Z - footR) continue;
                            if (ba.GetBlock(Scratch(bx, Fl(t + 0.15), bz), BlockLayersAccess.Fluid).IsLiquid()) continue;
                            return true;
                        }
                    }
            return false;
        }

        internal static bool WorldDoorAt(IWorldAccessor world, BlockPos p)
        {
            if (BlockBehaviorDoor.getDoorAt(world, p) is { } d)
                return d.doorBh?.handopenable == true && d.StoryLockedCode == null && d.Blockentity.GetBehavior<BEBehaviorDoorBarLock>() is not { IsLocked: true } && d.Block.Attributes?["breakOnTriggerChance"].AsFloat() is null or 0;
            return world.BlockAccessor.GetBlock(p) is BlockFenceGate or BlockFenceGateRoughHewn;
        }

        static bool WorldHasHeadroom(IWorldAccessor world, double wx, double wz, double fromY, double toY, double halfR, bool opensDoors, out BlockPos worldDoor)
        {
            worldDoor = null;
            var ba = world.BlockAccessor;
            int x0 = Fl(wx - halfR), x1 = Fl(wx + halfR);
            int z0 = Fl(wz - halfR), z1 = Fl(wz + halfR);
            int y0 = Fl(fromY) - 1, y1 = Fl(toY);
            for (int bx = x0; bx <= x1; bx++)
                for (int bz = z0; bz <= z1; bz++)
                    for (int by = y0; by <= y1; by++)
                    {
                        var p = Scratch(bx, by, bz);
                        var blk = ba.GetBlock(p, BlockLayersAccess.MostSolid);
                        if (blk == null || blk.Id == 0 || blk.IsLiquid()) continue;
                        var boxes = blk.GetCollisionBoxes(ba, p);
                        if (boxes == null) continue;
                        foreach (var c in boxes)
                        {
                            if (c == null) continue;
                            if (by + c.Y2 <= fromY + 1e-3 || by + c.Y1 >= toY - 1e-3) continue;
                            if (bx + c.X1 >= wx + halfR || bx + c.X2 <= wx - halfR || bz + c.Z1 >= wz + halfR || bz + c.Z2 <= wz - halfR) continue;
                            if (opensDoors && WorldDoorAt(world, p)) { worldDoor ??= p.Copy(); continue; }
                            return false;
                        }
                    }
            return true;
        }

        // ------------------------------------------------------------ seam geometry & live validation

        internal static bool SeamValid(EntityAgent who, Walker w, Seam seam, bool checkReceding)
        {
            var reg = Reg;
            if (reg == null || who == null || seam == null) return false;
            SubGridBody fromBody = null, toBody = null;
            if (seam.FromBody is { } fid && (!reg.Bodies.TryGetValue(fid, out fromBody) || fromBody.BlockCount == 0)) return false;
            if (seam.ToBody is { } tid && (!reg.Bodies.TryGetValue(tid, out toBody) || toBody.BlockCount == 0)) return false;
            var fromW = fromBody != null ? fromBody.LocalToWorld(new Vec3d(seam.FromLocal.X, seam.FromLocal.Y, seam.FromLocal.Z)) : seam.FromWorld;
            var toW = toBody != null ? toBody.LocalToWorld(new Vec3d(seam.ToLocal.X, seam.ToLocal.Y, seam.ToLocal.Z)) : seam.ToWorld;
            return SeamGeometryOk(who.World, who, w, fromBody, fromW, toBody, toW, checkReceding, out _, out _, out _, out _);
        }

        internal static bool SeamValid(EntityAgent who, Seam seam, bool checkReceding) =>
            who != null && SeamValid(who, DeckWalk.Size(who), seam, checkReceding);

        static bool SeamGeometryOk(IWorldAccessor world, EntityAgent whoAgent, Walker w, SubGridBody fromBody, Vec3d fromW, SubGridBody toBody, Vec3d toW, bool checkReceding, out (int, int, int)? fromDoor, out (int, int, int)? toDoor, out BlockPos fromWorldDoor, out BlockPos toWorldDoor)
        {
            fromDoor = toDoor = null;
            fromWorldDoor = toWorldDoor = null;
            double flat = Flat(fromW, toW);
            if (flat > MaxSeamFlat) return false;
            double dy = toW.Y - fromW.Y;
            double maxUp = w.Step + (checkReceding ? 0.04 : 0.01);
            double maxDown = System.Math.Min(w.Fall, MaxSeamDrop);
            if (dy > maxUp || -dy > maxDown) return false;

            var vFrom = fromBody != null ? fromBody.VelocityAt(fromW) : new Vec3d();
            var vTo = toBody != null ? toBody.VelocityAt(toW) : new Vec3d();
            if (fromBody != null && (!UprightSteady(fromBody) || vFrom.Length() > MaxSeamSpeed)) return false;
            if (toBody != null && (!UprightSteady(toBody) || vTo.Length() > MaxSeamSpeed)) return false;

            if (checkReceding && (fromBody != null || toBody != null))
            {
                double rvx = vTo.X - vFrom.X, rvy = vTo.Y - vFrom.Y, rvz = vTo.Z - vFrom.Z;
                if (System.Math.Abs(rvy) > MaxShearSpeed) return false;
                if (flat > 0.05)
                {
                    double ux = (toW.X - fromW.X) / flat, uz = (toW.Z - fromW.Z) / flat;
                    double sep = rvx * ux + rvz * uz;
                    double shear = System.Math.Abs(rvx * (-uz) + rvz * ux);
                    if (sep > MaxRecedeSpeed || shear > MaxShearSpeed) return false;
                }
            }

            var ba = world.BlockAccessor;
            var kind = w.OpensDoors ? EnumAICreatureType.Humanoid : EnumAICreatureType.LandCreature;
            var fromMap = fromBody != null ? DeckWalk.MapOf(fromBody, whoAgent) : null;
            var toMap = toBody != null ? DeckWalk.MapOf(toBody, whoAgent) : null;
            // Tight foot radius and <= 0.12-block step spacing prevent bridging open-water gaps wider than the walker.
            double footR = System.Math.Min(w.Width * 0.30, 0.22);
            double halfR = System.Math.Min(w.Width, 2.5) / 2 * 0.92;
            double minFloor = System.Math.Min(fromW.Y, toW.Y) - 0.55;
            double maxFloor = System.Math.Max(fromW.Y, toW.Y) + 0.12;

            int supportSteps = System.Math.Max(6, (int)System.Math.Ceiling(flat / 0.12));
            int iStart = checkReceding ? 0 : 1, iEnd = checkReceding ? supportSteps : supportSteps - 1;
            for (int i = iStart; i <= iEnd; i++)
            {
                double t = (double)i / supportSteps;
                var pW = new Vec3d(fromW.X + (toW.X - fromW.X) * t, fromW.Y + (toW.Y - fromW.Y) * t, fromW.Z + (toW.Z - fromW.Z) * t);
                bool supported = false;
                if (fromMap != null && fromMap.HasSupportAt(Rope.Of(fromBody.WorldToLocal(pW)), footR, fromBody.WorldToLocal(new Vec3d(pW.X, minFloor, pW.Z)).Y, fromBody.WorldToLocal(new Vec3d(pW.X, maxFloor, pW.Z)).Y))
                    supported = true;
                else if (toMap != null && toMap.HasSupportAt(Rope.Of(toBody.WorldToLocal(pW)), footR, toBody.WorldToLocal(new Vec3d(pW.X, minFloor, pW.Z)).Y, toBody.WorldToLocal(new Vec3d(pW.X, maxFloor, pW.Z)).Y))
                    supported = true;
                else if (WorldHasSupport(ba, pW, footR, minFloor, maxFloor, kind))
                    supported = true;
                if (!supported) return false;
            }

            // Headroom above the higher floor height must be clear of rails/walls on both sides and the world (including endpoints during live validation).
            double headFrom = System.Math.Max(fromW.Y, toW.Y) + 0.08;
            double headTo = System.Math.Max(fromW.Y, toW.Y) + w.Height - 0.05;
            int hStart = checkReceding ? 0 : 1, hEnd = checkReceding ? 4 : 3;
            for (int i = hStart; i <= hEnd; i++)
            {
                double t = i * 0.25;
                var pW = new Vec3d(fromW.X + (toW.X - fromW.X) * t, headFrom, fromW.Z + (toW.Z - fromW.Z) * t);
                if (!WorldHasHeadroom(world, pW.X, pW.Z, headFrom, headTo, halfR, w.OpensDoors, out var wDoor)) return false;
                if (wDoor != null) { if (t <= 0.5) fromWorldDoor ??= wDoor; else toWorldDoor ??= wDoor; }
                if (fromMap != null)
                {
                    var l0 = Rope.Of(fromBody.WorldToLocal(pW));
                    var l1 = Rope.Of(fromBody.WorldToLocal(new Vec3d(pW.X, headTo, pW.Z)));
                    if (!fromMap.HasHeadroomAt(l0, halfR, System.Math.Min(l0.Y, l1.Y), System.Math.Max(l0.Y, l1.Y), out var d)) return false;
                    if (d != null) fromDoor ??= d;
                }
                if (toMap != null)
                {
                    var l0 = Rope.Of(toBody.WorldToLocal(pW));
                    var l1 = Rope.Of(toBody.WorldToLocal(new Vec3d(pW.X, headTo, pW.Z)));
                    if (!toMap.HasHeadroomAt(l0, halfR, System.Math.Min(l0.Y, l1.Y), System.Math.Max(l0.Y, l1.Y), out var d)) return false;
                    if (d != null) toDoor ??= d;
                }
            }
            return true;
        }

        // ------------------------------------------------------------ cached seam discovery

        static List<Seam> GetRawSeams(EntityAgent who, Walker w, SubGridBody fromBody, SubGridBody toBody)
        {
            var key = new PairKey(fromBody?.Id, toBody?.Id, w);
            long now = who.World.ElapsedMilliseconds;
            long fShape = fromBody?.ShapeVersion ?? 0, tShape = toBody?.ShapeVersion ?? 0;
            if (pairCache.TryGetValue(key, out var c)
                && now - c.TickMs < SeamCacheTtlMs
                && c.FromShape == fShape && c.ToShape == tShape
                && SamePose(fromBody?.Position, c.FromPos, fromBody?.RotationQuat ?? QuaternionD.Identity, c.FromRot)
                && SamePose(toBody?.Position, c.ToPos, toBody?.RotationQuat ?? QuaternionD.Identity, c.ToRot))
                return c.Raw;

            List<Seam> raw;
            if (fromBody == null && toBody != null) raw = FindLandSeams(who, w, toBody, true);
            else if (fromBody != null && toBody == null) raw = FindLandSeams(who, w, fromBody, false);
            else raw = FindBodySeams(who, w, fromBody, toBody);

            if (pairCache.Count > 128) pairCache.Clear();
            pairCache[key] = new CachedSeams
            {
                FromShape = fShape, ToShape = tShape, TickMs = now,
                FromPos = fromBody?.Position.Clone(), ToPos = toBody?.Position.Clone(),
                FromRot = fromBody?.RotationQuat ?? QuaternionD.Identity, ToRot = toBody?.RotationQuat ?? QuaternionD.Identity,
                Raw = raw
            };
            return raw;
        }

        static List<Seam> FindLandSeams(EntityAgent who, Walker w, SubGridBody b, bool ontoBody)
        {
            var raw = new List<Seam>();
            if (!UprightSteady(b)) return raw;
            var map = DeckWalk.MapOf(b, who);
            var seenCols = new HashSet<(int, int)>();
            foreach (var edge in map.Perimeter())
            {
                var deckW = b.LocalToWorld(new Vec3d(edge.At.X, edge.At.Y, edge.At.Z));
                if (b.VelocityAt(deckW).Length() > MaxSeamSpeed) continue;
                var outW = b.DirectionToWorld(new Vec3d(edge.Dx, 0, edge.Dz));
                double hLen = System.Math.Sqrt(outW.X * outW.X + outW.Z * outW.Z);
                if (hLen < 0.2) continue;
                double ox = outW.X / hLen, oz = outW.Z / hLen;
                seenCols.Clear();
                foreach (double probeD in ProbeDists)
                {
                    int bx = Fl(deckW.X + ox * probeD), bz = Fl(deckW.Z + oz * probeD);
                    if (!seenCols.Add((bx, bz))) continue;
                    double up = ontoBody ? System.Math.Min(w.Fall, MaxSeamDrop) : w.Step + 0.01;
                    double down = ontoBody ? w.Step + 0.01 : System.Math.Min(w.Fall, MaxSeamDrop);
                    if (!WorldFloorAt(who.World, w, bx, bz, deckW.Y, up, down, out double landY)) continue;
                    var landW = new Vec3d(bx + 0.5, landY, bz + 0.5);
                    var fBody = ontoBody ? null : b;
                    var tBody = ontoBody ? b : null;
                    var fW = ontoBody ? landW : deckW;
                    var tW = ontoBody ? deckW : landW;
                    if (!SeamGeometryOk(who.World, who, w, fBody, fW, tBody, tW, false, out var fDoor, out var tDoor, out var fwDoor, out var twDoor)) continue;
                    var fromDoor = ontoBody ? fDoor : (edge.Door ?? fDoor);
                    var toDoor = ontoBody ? (edge.Door ?? tDoor) : tDoor;
                    double cost = Flat(fW, tW) + System.Math.Abs(tW.Y - fW.Y) * 1.5
                        + (fromDoor != null || fwDoor != null ? 2 : 0) + (toDoor != null || twDoor != null ? 2 : 0);
                    raw.Add(new Seam
                    {
                        FromBody = ontoBody ? null : b.Id,
                        FromLocal = ontoBody ? default : edge.At,
                        FromWorld = ontoBody ? landW : deckW,
                        ToBody = ontoBody ? b.Id : null,
                        ToLocal = ontoBody ? edge.At : default,
                        ToWorld = ontoBody ? deckW : landW,
                        FromDoor = fromDoor,
                        ToDoor = toDoor,
                        FromWorldDoor = fwDoor,
                        ToWorldDoor = twDoor,
                        Cost = cost
                    });
                }
            }
            return raw;
        }

        static List<Seam> FindBodySeams(EntityAgent who, Walker w, SubGridBody a, SubGridBody b)
        {
            var raw = new List<Seam>();
            if (!UprightSteady(a) || !UprightSteady(b)) return raw;
            double maxR = a.BoundingRadius + b.BoundingRadius + 2.5;
            if (a.Position.SquareDistanceTo(b.Position) > maxR * maxR) return raw;
            var mapA = DeckWalk.MapOf(a, who);
            var mapB = DeckWalk.MapOf(b, who);
            var dedup = new HashSet<(int, int, int, int, int, int)>();

            void Probe(SubGridBody src, DeckMap srcMap, SubGridBody dst, DeckMap dstMap, bool reversed)
            {
                foreach (var edge in srcMap.Perimeter())
                {
                    var srcW = src.LocalToWorld(new Vec3d(edge.At.X, edge.At.Y, edge.At.Z));
                    if (src.VelocityAt(srcW).Length() > MaxSeamSpeed) continue;
                    var outW = src.DirectionToWorld(new Vec3d(edge.Dx, 0, edge.Dz));
                    double hLen = System.Math.Sqrt(outW.X * outW.X + outW.Z * outW.Z);
                    if (hLen < 0.2) continue;
                    double ox = outW.X / hLen, oz = outW.Z / hLen;
                    foreach (double probeD in ProbeDists)
                    {
                        var probeW = new Vec3d(srcW.X + ox * probeD, srcW.Y, srcW.Z + oz * probeD);
                        var probeL = Rope.Of(dst.WorldToLocal(probeW));
                        if (!DeckWalk.Within(dst, probeL, 1.5)) continue;
                        if (dstMap.Nearest(probeL, 1) is not { Ladder: false } dstSpot) continue;
                        var dstAt = dstMap.At(dstSpot);
                        var dstW = dst.LocalToWorld(new Vec3d(dstAt.X, dstAt.Y, dstAt.Z));
                        var aSpot = reversed ? dstSpot : edge.Spot;
                        var bSpot = reversed ? edge.Spot : dstSpot;
                        if (!dedup.Add((aSpot.X, aSpot.Y, aSpot.Z, bSpot.X, bSpot.Y, bSpot.Z))) continue;
                        var fLocal = reversed ? dstAt : edge.At;
                        var tLocal = reversed ? edge.At : dstAt;
                        var fW = reversed ? dstW : srcW;
                        var tW = reversed ? srcW : dstW;
                        if (!SeamGeometryOk(who.World, who, w, a, fW, b, tW, false, out var fDoor, out var tDoor, out var fwDoor, out var twDoor)) continue;
                        var fromDoor = reversed ? fDoor : (edge.Door ?? fDoor);
                        var toDoor = reversed ? (edge.Door ?? tDoor) : tDoor;
                        double cost = Flat(fW, tW) + System.Math.Abs(tW.Y - fW.Y) * 1.5
                            + (fromDoor != null || fwDoor != null ? 2 : 0) + (toDoor != null || twDoor != null ? 2 : 0);
                        raw.Add(new Seam
                        {
                            FromBody = a.Id,
                            FromLocal = fLocal,
                            FromWorld = fW,
                            ToBody = b.Id,
                            ToLocal = tLocal,
                            ToWorld = tW,
                            FromDoor = fromDoor,
                            ToDoor = toDoor,
                            FromWorldDoor = fwDoor,
                            ToWorldDoor = twDoor,
                            Cost = cost
                        });
                    }
                }
            }

            Probe(a, mapA, b, mapB, false);
            Probe(b, mapB, a, mapA, true);
            return raw;
        }

        /// <summary>Keeps at most maxKeep spatially distinct seams, never merging across a bulkhead/fence between adjacent deck columns.</summary>
        static List<Seam> ClusterSeams(EntityAgent who, Walker w, SubGridBody fromBody, SubGridBody toBody, List<Seam> raw, Vec3d startHint, Vec3d goalHint, int maxKeep = 8)
        {
            if (raw.Count <= 1) return raw;
            var sorted = new List<Seam>(raw);
            sorted.Sort((x, y) => Score(x).CompareTo(Score(y)));
            var kept = new List<Seam>(System.Math.Min(sorted.Count, maxKeep));
            var fromMap = fromBody != null ? DeckWalk.MapOf(fromBody, who) : null;
            var toMap = toBody != null ? DeckWalk.MapOf(toBody, who) : null;
            double halfR = System.Math.Min(w.Width, 2.5) / 2 * 0.85;

            bool SameSide(Vec3d aW, Vec3d bW, SubGridBody body, DeckMap map)
            {
                double mx = (aW.X + bW.X) * 0.5, my = System.Math.Max(aW.Y, bW.Y) + 0.12, mz = (aW.Z + bW.Z) * 0.5;
                double hi = my + w.Height - 0.15;
                if (body == null) return WorldHasHeadroom(who.World, mx, mz, my, hi, halfR, w.OpensDoors, out _);
                var l0 = Rope.Of(body.WorldToLocal(new Vec3d(mx, my, mz)));
                var l1 = Rope.Of(body.WorldToLocal(new Vec3d(mx, hi, mz)));
                return map.HasHeadroomAt(l0, halfR, System.Math.Min(l0.Y, l1.Y), System.Math.Max(l0.Y, l1.Y), out _);
            }

            foreach (var s in sorted)
            {
                bool nearExisting = false;
                foreach (var k in kept)
                {
                    if (Flat(s.FromWorld, k.FromWorld) < 1.8 && System.Math.Abs(s.FromWorld.Y - k.FromWorld.Y) < 1.0
                        && Flat(s.ToWorld, k.ToWorld) < 1.8 && System.Math.Abs(s.ToWorld.Y - k.ToWorld.Y) < 1.0
                        && SameSide(s.FromWorld, k.FromWorld, fromBody, fromMap)
                        && SameSide(s.ToWorld, k.ToWorld, toBody, toMap))
                    { nearExisting = true; break; }
                }
                if (nearExisting) continue;
                kept.Add(s);
                if (kept.Count >= maxKeep) break;
            }
            return kept;

            double Score(Seam s) => s.Cost + Flat(startHint, s.FromWorld) * 0.5 + Flat(s.ToWorld, goalHint) * 0.5;
        }

        // ------------------------------------------------------------ land pathfinding

        internal static List<Vec3d> FindLandPath(EntityAgent who, Vec3d fromW, Vec3d toW, int tolerance = 0)
        {
            if (who?.Api is not ICoreServerAPI sapi) return null;
            var w = DeckWalk.Size(who);
            if (Flat(fromW, toW) < 0.55 && System.Math.Abs(fromW.Y - toW.Y) < 0.55)
            {
                // Verify no fence or wall separates fromW and toW before short-circuiting.
                double mx = (fromW.X + toW.X) * 0.5, mz = (fromW.Z + toW.Z) * 0.5;
                double baseY = System.Math.Max(fromW.Y, toW.Y) + 0.1;
                double halfR = System.Math.Min(w.Width, 2.5) / 2 * 0.85;
                if (WorldHasHeadroom(who.World, mx, mz, baseY, baseY + w.Height - 0.15, halfR, w.OpensDoors, out _))
                    return new List<Vec3d> { toW.Clone() };
            }
            var psys = sapi.ModLoader.GetModSystem<PathfindSystem>();
            if (psys == null) return null;
            var kind = w.OpensDoors ? EnumAICreatureType.Humanoid : EnumAICreatureType.LandCreature;
            int maxFall = System.Math.Max(1, (int)System.Math.Round(w.Fall));
            float step = (float)w.Step;

            List<Vec3d> TryOnce(BlockPos s, BlockPos e)
            {
                var pts = psys.FindPathAsWaypoints(s, e, 0f, maxFall, step, who.CollisionBox, 1500, tolerance, kind);
                if (pts == null) return null;
                if (pts.Count == 0) return Flat(fromW, toW) < 1.5 && System.Math.Abs(fromW.Y - toW.Y) < 1.2 ? new List<Vec3d> { toW.Clone() } : null;
                var end = pts[^1];
                double maxOff = System.Math.Max(1.6, tolerance + 1.1);
                if (Flat(end, toW) > maxOff || System.Math.Abs(end.Y - toW.Y) > 1.5) return null;
                return pts;
            }

            var s0 = new BlockPos(Fl(fromW.X), Fl(fromW.Y + 0.05), Fl(fromW.Z), 0);
            var e0 = new BlockPos(Fl(toW.X), Fl(toW.Y + 0.05), Fl(toW.Z), 0);
            if (s0.Equals(e0)) return new List<Vec3d> { toW.Clone() };
            if (TryOnce(s0, e0) is { } ok) return ok;

            // Near an integer Y boundary (e.g., feet slightly below block top), retry with rounded Y.
            int sy = (int)System.Math.Round(fromW.Y), ey = (int)System.Math.Round(toW.Y);
            if (sy != s0.Y || ey != e0.Y)
            {
                var s1 = new BlockPos(s0.X, sy, s0.Z, 0);
                var e1 = new BlockPos(e0.X, ey, e0.Z, 0);
                if (TryOnce(s1, e1) is { } ok2) return ok2;
            }
            return null;
        }

        internal static double PathLength(IReadOnlyList<Vec3d> pts, Vec3d start)
        {
            if (pts == null || pts.Count == 0) return 0;
            double len = 0; var prev = start;
            for (int i = 0; i < pts.Count; i++) { len += prev.DistanceTo(pts[i]); prev = pts[i]; }
            return len;
        }

        static double LegsLength(IReadOnlyList<DeckMap.Leg> legs, V3 start)
        {
            if (legs == null || legs.Count == 0) return 0;
            double len = 0; var prev = start;
            for (int i = 0; i < legs.Count; i++) { len += (legs[i].At - prev).Length; prev = legs[i].At; }
            return len;
        }

        // ------------------------------------------------------------ public FindWay + cross-domain route planner

        internal static IReadOnlyList<Vec3d> FindWay(EntityAgent who, Vec3d worldGoal)
        {
            if (who == null || worldGoal == null || !SubGridBody.IsFinite(worldGoal) || who.Api?.Side != EnumAppSide.Server) return null;
            var startBody = DeckWalk.Aboard(who);
            var goalBody = FindGoalBody(who, worldGoal, 0, out var goalLocal);
            if (startBody != null && goalBody == startBody)
            {
                var legs = DeckWalk.MapOf(startBody, who).Find(DeckWalk.Here(startBody, who), goalLocal);
                return legs?.ConvertAll(l => startBody.LocalToWorld(new Vec3d(l.At.X, l.At.Y, l.At.Z)));
            }
            if (startBody == null && goalBody == null)
            {
                bool bodyNear = AnyBodyNearSegment(who.Pos.XYZ, worldGoal);
                var direct = FindLandPath(who, who.Pos.XYZ, worldGoal, 0);
                if (!bodyNear) return direct;
                if (direct != null)
                {
                    double directLen = PathLength(direct, who.Pos.XYZ);
                    double straight = Flat(who.Pos.XYZ, worldGoal);
                    if (directLen <= straight * 1.4 + 4.0) return direct;
                    var viaBridge = Plan(who, worldGoal, 0, null, null, default);
                    return viaBridge != null && viaBridge.Cost + 1.0 < directLen ? viaBridge.WorldWaypoints : direct;
                }
            }
            var route = Plan(who, worldGoal, 0, startBody, goalBody, goalLocal);
            return route?.WorldWaypoints;
        }

        /// <summary>Plans the shortest verified route (1..3 seams) across Land and steady SubGridBodies with memoized A* and a strict limit on how much it works out.</summary>
        internal static Route Plan(EntityAgent who, Vec3d worldGoal, int tolerance, SubGridBody startBody, SubGridBody goalBody, V3 goalLocal)
        {
            var reg = Reg;
            if (reg == null || reg.Bodies.IsEmpty || who == null || worldGoal == null || !SubGridBody.IsFinite(worldGoal)) return null;
            var startW = who.Pos.XYZ;
            var w = DeckWalk.Size(who);
            var bodies = new List<SubGridBody>();
            var byId = new Dictionary<Guid, SubGridBody>();
            var seg = worldGoal - startW; double segLenSq = seg.LengthSq();
            foreach (var b in reg.Bodies.Values)
            {
                if (!UprightSteady(b)) continue;
                bool keep = b == startBody || b == goalBody;
                if (!keep)
                {
                    double t = segLenSq > 1e-6 ? GameMath.Clamp((b.Position - startW).Dot(seg) / segLenSq, 0, 1) : 0;
                    var closest = new Vec3d(startW.X + seg.X * t, startW.Y + seg.Y * t, startW.Z + seg.Z * t);
                    double r = b.BoundingRadius + 20.0;
                    keep = b.Position.SquareDistanceTo(closest) <= r * r;
                }
                if (keep) { bodies.Add(b); byId[b.Id] = b; }
            }
            if (bodies.Count == 0) return null;
            if (startBody != null && !byId.ContainsKey(startBody.Id)) return null;
            if (goalBody != null && !byId.ContainsKey(goalBody.Id)) return null;

            int landSearches = 0, deckSearches = 0; double work = 0, most = MostWork;
            bool OverBudget() => landSearches >= MaxLandSearches || deckSearches >= MaxDeckSearches || work >= most;

            var seamCache = new Dictionary<(Guid?, Guid?), List<Seam>>();
            List<Seam> SeamsBetween(Guid? from, Guid? to)
            {
                if (from == to) return null;
                if (seamCache.TryGetValue((from, to), out var cached)) return cached;
                var fBody = from is { } fb ? byId[fb] : null;
                var tBody = to is { } tb ? byId[tb] : null;
                var raw = GetRawSeams(who, w, fBody, tBody);
                return seamCache[(from, to)] = ClusterSeams(who, w, fBody, tBody, raw, startW, worldGoal);
            }

            // Memoize land and deck segment searches across candidate seam sequences.
            var landMemo = new Dictionary<(int, int, int, int, int, int, int), (List<Vec3d> Pts, double Len)>();
            var deckMemo = new Dictionary<(Guid, int, int, int, int, int, int, int), (List<DeckMap.Leg> Legs, double Len)>();

            bool CachedLand(Vec3d segFrom, Vec3d segTo, int tol, out List<Vec3d> pts, out double len)
            {
                var key = (Fl(segFrom.X), Fl(segFrom.Y + 0.05), Fl(segFrom.Z), Fl(segTo.X), Fl(segTo.Y + 0.05), Fl(segTo.Z), tol);
                if (landMemo.TryGetValue(key, out var hit)) { (pts, len) = hit; return pts != null; }
                if (OverBudget()) { pts = null; len = 0; return false; }
                landSearches++;
                pts = FindLandPath(who, segFrom, segTo, tol);
                len = pts != null ? PathLength(pts, segFrom) : 0; work += pts != null ? LandFound : LandLost;
                landMemo[key] = (pts, len);
                return pts != null;
            }

            bool CachedDeck(SubGridBody body, V3 segFromL, V3 segToL, int tol, out List<DeckMap.Leg> legs, out double len)
            {
                var key = (body.Id, Fl(segFromL.X * 2), Fl(segFromL.Y * 2), Fl(segFromL.Z * 2), Fl(segToL.X * 2), Fl(segToL.Y * 2), Fl(segToL.Z * 2), tol);
                if (deckMemo.TryGetValue(key, out var hit)) { (legs, len) = hit; return legs != null; }
                if (OverBudget()) { legs = null; len = 0; return false; }
                deckSearches++;
                var map = DeckWalk.MapOf(body, who); legs = map.Find(segFromL, segToL, tol);
                len = legs != null ? LegsLength(legs, segFromL) : 0; work += DeckAsked + map.Looked / DeckSpots;
                deckMemo[key] = (legs, len);
                return legs != null;
            }

            var domains = new List<Guid?>(bodies.Count + 1) { null };
            foreach (var b in bodies) domains.Add(b.Id);

            Guid? startDom = startBody?.Id, goalDom = goalBody?.Id;
            Route bestRoute = null;
            double bestCost = double.MaxValue;
            var visited = new HashSet<Guid?> { startDom };
            var chosenSeams = new List<Seam>(3);
            var startLocal = startBody != null ? DeckWalk.Here(startBody, who) : default;

            void EvaluateSequence()
            {
                if (OverBudget()) return;
                double lb = 0;
                var curW = startW;
                foreach (var s in chosenSeams) { lb += Flat(curW, s.FromWorld) + s.Cost; curW = s.ToWorld; }
                lb += Flat(curW, worldGoal);
                if (lb >= bestCost) return;

                var stages = new List<Stage>(chosenSeams.Count * 2 + 1);
                var wpts = new List<Vec3d>();
                double total = 0;

                for (int i = 0; i <= chosenSeams.Count; i++)
                {
                    Guid? dom = i == 0 ? startDom : chosenSeams[i - 1].ToBody;
                    bool isFinal = i == chosenSeams.Count;
                    if (dom == null)
                    {
                        var segFrom = i == 0 ? startW : chosenSeams[i - 1].ToWorld;
                        var segTo = isFinal ? worldGoal : chosenSeams[i].FromWorld;
                        if (!CachedLand(segFrom, segTo, isFinal ? tolerance : 0, out var pts, out double len)) return;
                        total += len;
                        if (total >= bestCost) return;
                        foreach (var p in pts) wpts.Add(p);
                        if (isFinal || Flat(segFrom, segTo) >= 0.45 || System.Math.Abs(segFrom.Y - segTo.Y) >= 0.5)
                            stages.Add(new Stage { Kind = StageKind.Land, WorldTarget = segTo.Clone(), IsFinal = isFinal });
                    }
                    else
                    {
                        var body = byId[dom.Value];
                        var segFromL = i == 0 ? startLocal : chosenSeams[i - 1].ToLocal;
                        var segToL = isFinal ? goalLocal : chosenSeams[i].FromLocal;
                        if (!CachedDeck(body, segFromL, segToL, isFinal ? tolerance : 0, out var legs, out double len)) return;
                        total += len;
                        if (total >= bestCost) return;
                        foreach (var l in legs) wpts.Add(body.LocalToWorld(new Vec3d(l.At.X, l.At.Y, l.At.Z)));
                        if (isFinal || (segFromL - segToL).Length >= 0.35 || legs.Count > 0)
                            stages.Add(new Stage { Kind = StageKind.Deck, BodyId = body.Id, LocalTarget = segToL, IsFinal = isFinal });
                    }

                    if (!isFinal)
                    {
                        var s = chosenSeams[i];
                        total += s.Cost;
                        if (total >= bestCost) return;
                        wpts.Add(s.ToWorld.Clone());
                        stages.Add(new Stage { Kind = StageKind.Seam, Seam = s, IsFinal = false });
                    }
                }

                bestCost = total;
                bestRoute = new Route { Cost = total };
                bestRoute.Stages.AddRange(stages);
                bestRoute.WorldWaypoints.AddRange(wpts);
            }

            // Iterative deepening (1 seam -> 2 seams -> 3 seams) so short direct routes tighten bestCost early and prune multi-hop combos.
            void Search(Guid? current, int depth, int targetDepth, double prefixLb, Vec3d prevW)
            {
                if (OverBudget() || prefixLb >= bestCost) return;
                foreach (var next in domains)
                {
                    if (OverBudget()) return;
                    if (next == current) continue;
                    bool reachesGoal = next == goalDom && (depth > 0 || startDom != goalDom);
                    if (depth == targetDepth)
                    {
                        if (!reachesGoal) continue;
                        var seams = SeamsBetween(current, next);
                        if (seams == null || seams.Count == 0) continue;
                        foreach (var s in seams)
                        {
                            if (OverBudget()) return;
                            double nextLb = prefixLb + Flat(prevW, s.FromWorld) + s.Cost;
                            if (nextLb + Flat(s.ToWorld, worldGoal) >= bestCost) continue;
                            chosenSeams.Add(s);
                            EvaluateSequence();
                            chosenSeams.RemoveAt(chosenSeams.Count - 1);
                        }
                    }
                    else
                    {
                        if (reachesGoal || visited.Contains(next)) continue;
                        var seams = SeamsBetween(current, next);
                        if (seams == null || seams.Count == 0) continue;
                        visited.Add(next);
                        foreach (var s in seams)
                        {
                            if (OverBudget()) break;
                            double nextLb = prefixLb + Flat(prevW, s.FromWorld) + s.Cost;
                            if (nextLb + Flat(s.ToWorld, worldGoal) >= bestCost) continue;
                            chosenSeams.Add(s);
                            Search(next, depth + 1, targetDepth, nextLb, s.ToWorld);
                            chosenSeams.RemoveAt(chosenSeams.Count - 1);
                        }
                        visited.Remove(next);
                    }
                }
            }

            for (int targetDepth = 0; targetDepth < 3; targetDepth++)
            {
                most = MostWork + targetDepth * MoreWork;
                Search(startDom, 0, targetDepth, 0, startW);
            }

            return bestRoute;
        }
    }
}
