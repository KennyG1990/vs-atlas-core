using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Math;
using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Surgical Harmony patches for moving-deck entity collision, safe sneaking at deck edges, carry stepping, and raycasts.
    /// </summary>
    internal static class CollisionPatches
    {
        public const string HarmonyId = "atlasphysics.runtime";
        static Harmony harmony;
        static readonly object patchGate = new();
        static int refCount;
        sealed class SideBox { public EnumAppSide Side; }
        static readonly ConditionalWeakTable<IBlockAccessor, SideBox> accessorSides = new();
        static readonly ConcurrentDictionary<Type, FieldInfo> worldAccessorFields = new();

        static SideRegistry ResolveRegistry(IBlockAccessor blockAccessor)
        {
            if (blockAccessor == null) return null;
            if (ReferenceEquals(blockAccessor, AtlasGridRegistry.ServerBlockAccessor))
                return AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (ReferenceEquals(blockAccessor, AtlasGridRegistry.ClientBlockAccessor))
                return AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (accessorSides.TryGetValue(blockAccessor, out var cached))
                return AtlasGridRegistry.ForSide(cached.Side);

            var t = blockAccessor.GetType();
            var fi = worldAccessorFields.GetOrAdd(t, tp =>
                tp.GetField("worldAccessor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));
            if (fi?.GetValue(blockAccessor) is IWorldAccessor wa)
            {
                accessorSides.AddOrUpdate(blockAccessor, new SideBox { Side = wa.Side });
                return AtlasGridRegistry.ForSide(wa.Side);
            }
            return null;
        }

        public static void Install()
        {
            lock (patchGate)
            {
                refCount++;
                if (harmony != null) return;
                harmony = new Harmony(HarmonyId);

                var applyTerrain = AccessTools.Method(typeof(CollisionTester), nameof(CollisionTester.ApplyTerrainCollision),
                    new[] { typeof(Entity), typeof(EntityPos), typeof(float), typeof(Vec3d).MakeByRefType(), typeof(float), typeof(float) });
                if (applyTerrain != null)
                    harmony.Patch(applyTerrain, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterApplyTerrainCollision)));

                var isColliding = AccessTools.Method(typeof(CollisionTester), nameof(CollisionTester.IsColliding),
                    new[] { typeof(IBlockAccessor), typeof(Cuboidf), typeof(Vec3d), typeof(bool) });
                if (isColliding != null)
                    harmony.Patch(isColliding, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterIsColliding)));
                var tests = AccessTools.Method(typeof(Vintagestory.GameContent.EntityBehaviorControlledPhysics), "ApplyTests");
                if (tests != null) harmony.Patch(tests, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterPhysics)));
                foreach (var walks in new[] { typeof(Vintagestory.GameContent.EntityBehaviorControlledPhysics), typeof(Vintagestory.GameContent.EntityBehaviorPlayerPhysics) })
                    if (AccessTools.DeclaredMethod(walks, "HandleSteppingOnBlocks") is { } step) harmony.Patch(step, prefix: new HarmonyMethod(typeof(CollisionPatches), nameof(BeforeStep)), finalizer: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterStep)));
                var breathe = AccessTools.Method(typeof(Vintagestory.GameContent.EntityBehaviorBreathe), "Check");
                if (breathe != null) harmony.Patch(breathe, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterBreatheCheck)));
                BerthPatches.Install(harmony);
                RopeHands.Install(harmony);
                Ladders.Install(harmony);
                DeckWalk.Install(harmony);
                LandThread.Install(harmony);
            }
        }

        static Vintagestory.API.Client.ICoreClientAPI clientApi;

        public static void InstallClient(Vintagestory.API.Client.ICoreClientAPI capi)
        {
            lock (patchGate)
            {
                clientApi = capi;
                if (harmony != null) Client.BerthView.Install(harmony, capi);
                var game = capi.World.GetType();
                if (harmony != null && AccessTools.Method(game, "EyesInWaterDepth") is { } depth) harmony.Patch(depth, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterEyes)));
                if (harmony != null && AccessTools.Method(game, "GetEyesInWaterColorShift") is { } shift) harmony.Patch(shift, postfix: new HarmonyMethod(typeof(CollisionPatches), nameof(AfterEyesShift)));
            }
        }

        public static void Uninstall()
        {
            lock (patchGate)
            {
                refCount = System.Math.Max(0, refCount - 1);
                if (refCount == 0 && harmony != null)
                {
                    harmony.UnpatchAll(HarmonyId);
                    harmony = null;
                    clientApi = null;
                }
            }
        }

        [ThreadStatic] static bool level;
        /// <summary>The game is looking whether somebody can step up here.</summary>
        [ThreadStatic] static bool stepping;
        static void BeforeStep() => stepping = true;
        static void AfterStep() => stepping = false;

        static void AfterApplyTerrainCollision(CollisionTester __instance, Entity entity, EntityPos entityPos, float dtFactor, ref Vec3d newPosition, float stepHeight, float yExtra)
        {
            if (level) return;
            if (entity?.World == null || entityPos == null || newPosition == null || entityPos.Dimension != 0) return;
            var reg = AtlasGridRegistry.ForSide(entity.Api?.Side);
            if (reg == null || (reg.Bodies.IsEmpty && reg.Spans.IsEmpty)) return;

            var box = entity.CollisionBox;
            if (box == null) return;

            double hw = System.Math.Max(System.Math.Abs(box.X1), System.Math.Abs(box.X2));
            double hd = System.Math.Max(System.Math.Abs(box.Z1), System.Math.Abs(box.Z2));
            double entHeight = System.Math.Max(0.5, box.Y2 - box.Y1);
            // The game moves the box of a dead animal to where it lies, up to a block beside its middle. Only land under the box itself holds it up.
            double footX = (box.X1 + box.X2) * .5, footZ = (box.Z1 + box.Z2) * .5, footW = (box.X2 - box.X1) * .5, footD = (box.Z2 - box.Z1) * .5;

            var startW = new Vec3d(entityPos.X, entityPos.Y, entityPos.Z);
            var endW = new Vec3d(newPosition.X, newPosition.Y, newPosition.Z);
            double stepLimit = System.Math.Max(0.55, stepHeight), stride = -1;
            bool aboard = reg.EntityCarriers.TryGetValue(entity.EntityId, out var stood) && entity.World.ElapsedMilliseconds - stood.LastContactMs < 200;

            if ((aboard || !reg.Spans.IsEmpty && reg.SpanCarriers.TryGetValue(entity.EntityId, out var hung) && entity.World.ElapsedMilliseconds - hung.LastContactMs < 200) && entity.CollidedHorizontally && entityPos.Motion.Y <= 0)
            {
                // The game knows of no deck and believes them to be sinking, so land that is level with the deck stops them like a wall. Once more without the sinking, and they walk ashore.
                // From a finger's breadth higher, because an edge of up to a hundredth is a wall as well, and too low for the game to step up.
                var on = new Vec3d(); double sinking = entityPos.Motion.Y, feet = entityPos.Y; bool stands = entity.CollidedVertically; level = true; entityPos.Motion.Y = 0; entityPos.Y = feet + Lip;
                try { __instance.ApplyTerrainCollision(entity, entityPos, dtFactor, ref on, stepHeight, yExtra); } finally { level = false; entityPos.Motion.Y = sinking; entityPos.Y = feet; }
                if (System.Math.Abs(on.X - newPosition.X) + System.Math.Abs(on.Z - newPosition.Z) > 1e-6) { newPosition.Set(on.X, System.Math.Max(startW.Y, Shore(entity.World.BlockAccessor, on.X + footX, startW.Y, on.Z + footZ, footW, footD)), on.Z); endW = newPosition.Clone(); } else (entity.CollidedHorizontally, entity.CollidedVertically) = (true, stands);
            }

            SubGridBody bestBody = null;
            double bestTop = double.MinValue; bool near = false;
            // The land under their feet already holds them up here. A deck a finger's breadth lower beside it must not pull them down into it: they would fall through the quay.
            double land = entity.CollidedVertically && entityPos.Motion.Y <= 0 ? newPosition.Y : double.MinValue;

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                double maxDist = body.BoundingRadius + 3.0;
                if (endW.SquareDistanceTo(body.Position) > maxDist * maxDist) continue;
                near = true;

                var sL = body.WorldToLocal(startW);
                var eL = body.WorldToLocal(endW);

                // Walls and ceilings first, then what there is to stand on.
                double lift = 0;
                bool sameBody = aboard && stood.BodyId == body.Id;
                if ((sameBody || DeckWalk.CrossingOnto(entity, body.Id)) && entity is EntityAgent { Controls: { TriesToMove: true, Sneak: false, IsClimbing: false } })
                {
                    // A step or a stair in the way, or stepping up onto a deck while crossing a boarding seam (bounded by the creature's own Stride).
                    double maxLift = 1.25;
                    EachBox(body, eL.X - hw, sL.Y + .35, eL.Z - hd, eL.X + hw, sL.Y + maxLift + .05, eL.Z + hd, b => { if (b.Y2 > sL.Y + .35 && b.Y2 <= sL.Y + maxLift) lift = System.Math.Max(lift, (stride = stride < 0 ? Stride(entity) : stride) >= b.Y2 - sL.Y - .01 ? b.Y2 - sL.Y : 0); });
                    if (lift > 0)
                    {
                        var up = new Vec3d(eL.X, sL.Y + lift, eL.Z); ResolveWalls(body, ref up, hw, hd, entHeight, .02); bool free = (up.X - eL.X) * (up.X - eL.X) + (up.Z - eL.Z) * (up.Z - eL.Z) < .25 * .25;
                        if (free) EachBox(body, up.X - hw * .98, up.Y + .03, up.Z - hd * .98, up.X + hw * .98, up.Y + entHeight - .05, up.Z + hd * .98, _ => free = false);
                        if (free) { eL = new Vec3d(up.X, eL.Y, up.Z); endW = body.LocalToWorld(eL); } else lift = 0;
                    }
                }
                double reach = System.Math.Max(stepLimit, lift + .01);
                if (lift == 0 && ResolveWalls(body, ref eL, hw, hd, entHeight, stepLimit)) endW = body.LocalToWorld(eL);
                if (entityPos.Motion.Y > 0 && Ceiling(body, sL, eL, hw, hd, entHeight) is { } under)
                {
                    eL.Y = under;
                    endW = body.LocalToWorld(eL);
                    entityPos.Motion.Y = 0;
                    entity.CollidedVertically = true;
                }

                double deck = double.MinValue;
                if (entityPos.Motion.Y <= 0.12)
                    EachBox(body, eL.X - hw * .9, eL.Y - .5, eL.Z - hd * .9, eL.X + hw * .9, System.Math.Max(sL.Y, eL.Y) + reach, eL.Z + hd * .9, b =>
                    {
                        double top = b.Y2;
                        if (sL.Y + 0.08 >= top - reach && eL.Y <= top + 0.03 && top > deck) deck = top;
                    });
                if (deck > double.MinValue)
                {
                    // Straight down onto a deck that may be tilted: gravity then never makes anyone creep downhill.
                    var n = body.RotationQuat.RotateVector(new Vec3d(0, 1, 0));
                    var on = body.LocalToWorld(new Vec3d(eL.X, deck, eL.Z));
                    double y = n.Y < .3 ? on.Y : on.Y + ((on.X - endW.X) * n.X + (on.Z - endW.Z) * n.Z) / n.Y;
                    // Too steep to stand on: down they slide, the faster the steeper.
                    if (n.Y < Slope)
                    {
                        var down = body.RotationQuat.UnrotateVector(new Vec3d(0, -1, 0)); double flat = System.Math.Sqrt(down.X * down.X + down.Z * down.Z), slip = 9 * (System.Math.Sqrt(1 - n.Y * n.Y) - System.Math.Sqrt(1 - Slope * Slope)) * dtFactor / 60 / flat;
                        var to = body.LocalToWorld(new Vec3d(eL.X + down.X * slip, deck, eL.Z + down.Z * slip)); bool free; level = true;
                        try { free = !__instance.IsColliding(entity.World.BlockAccessor, box, new Vec3d(to.X, System.Math.Max(to.Y, startW.Y - .02) + .02, to.Z), false); } finally { level = false; }
                        if (free) { endW = to; y = to.Y; }
                    }
                    if (y > bestTop) (bestTop, bestBody) = (y, body);
                }
            }
            if (bestBody != null) bestTop = System.Math.Max(bestTop, Shore(entity.World.BlockAccessor, endW.X + footX, bestTop, endW.Z + footZ, footW, footD));

            newPosition.X = endW.X;
            // Pushed back by the wall of a body that lies a little askew, they also come down by a hair. Below the top of the land the game no longer finds it, and they would fall through.
            newPosition.Y = System.Math.Max(endW.Y, land);
            newPosition.Z = endW.Z;
            if (bestTop < land - 1e-4) bestBody = null;
            // Wide creature disembarking onto flush/slightly-lower land: once its center has left the deck and land already holds it up, release the body so rear-hitbox overlap does not pin it to the rail.
            if (bestBody != null && land > double.MinValue && bestTop <= land + 0.15 && DeckWalk.CrossingOff(entity, bestBody.Id))
            {
                var cL = bestBody.WorldToLocal(endW);
                bool centerOnDeck = false;
                EachBox(bestBody, cL.X - 0.15, cL.Y - 0.5, cL.Z - 0.15, cL.X + 0.15, cL.Y + 0.25, cL.Z + 0.15, b => centerOnDeck |= b.Y2 >= cL.Y - 0.35 && b.Y2 <= cL.Y + 0.20);
                if (!centerOnDeck) bestBody = null;
            }
            // The last step off a deck that has just moved a hair's breadth down: the land is right there, only the game no longer sees it. How long ago they stood on the deck is not asked: it takes them
            // along for a moment after that, and longer when the computer hitches.
            if (bestBody == null && near && land == double.MinValue && entityPos.Motion.Y <= 0 && Shore(entity.World.BlockAccessor, endW.X + footX, startW.Y, endW.Z + footZ, footW, footD) is > double.MinValue and var shore)
            {
                newPosition.Y = land = shore; entityPos.Motion.Y = 0; entity.OnGround = true; entity.CollidedVertically = entity is not EntityAgent { Controls: { IsClimbing: true } };
            }
            if (bestBody != null)
            {
                // Up a step takes a moment, as on land, or the eye would jump.
                newPosition.Y = aboard && stood.BodyId == bestBody.Id ? System.Math.Min(bestTop, System.Math.Max(endW.Y, startW.Y + .085 * System.Math.Max(.2, dtFactor))) : bestTop;
                if (Climbs(entity, stepHeight)) newPosition.Y = System.Math.Max(newPosition.Y, endW.Y);
                if (entityPos.Motion.Y < 0.0) entityPos.Motion.Y = 0.0;
                entity.OnGround = true;
                // Beside a ladder the game counts them as climbing and presses nobody down. If they had landed all the same, every moment anew, it would neither let them walk nor climb.
                // On the way up a step they have not landed either. The game looks for the step from higher up then, no longer finds a low one, and lets them drop.
                if (newPosition.Y <= bestTop + 1e-3) entity.CollidedVertically = entity is not EntityAgent { Controls: { IsClimbing: true } };
                reg.EntityCarriers[entity.EntityId] = new CarrierState
                {
                    BodyId = bestBody.Id,
                    LastLocalPos = bestBody.WorldToLocal(newPosition),
                    LastContactMs = entity.World.ElapsedMilliseconds
                };
            }
            // Whoever stands on land has gone ashore, and the deck takes them along no more. Whoever is in the air may only be jumping.
            else if (entity.World.Side == EnumAppSide.Server && reg.EntityCarriers.TryGetValue(entity.EntityId, out var prev) && (land > double.MinValue || entity.World.ElapsedMilliseconds - prev.LastContactMs is > 250 and var since && !Leaps(reg, entity, prev, endW, since)))
                reg.EntityCarriers.TryRemove(entity.EntityId, out _);

            // Walkable cable-and-slat spans (rope bridges, Tibetan V-bridges, suspension bridges)
            if (!reg.Spans.IsEmpty)
                ApplySpanCollision(reg, entity, entityPos, dtFactor, ref newPosition, stepHeight, hw, hd, bestBody != null ? newPosition.Y : land, footX, footZ, footW, footD);
        }

        /// <summary>The game lifts whoever climbs a step by a little at a time, and after each lift it asks once more, with a step height of 1. Taken back down onto the deck in between, they would never get up.</summary>
        static bool Climbs(Entity e, float stepHeight) => e is EntityAgent { Controls: { } c } && (c.IsStepping || stepHeight >= 1 && c.TriesToMove);

        static void ApplySpanCollision(SideRegistry reg, Entity entity, EntityPos entityPos, float dtFactor, ref Vec3d newPosition, float stepHeight, double hw, double hd, double floorAlready, double footX, double footZ, double footW, double footD)
        {
            if (entityPos.Motion.Y > 0.14) return;
            double entHalf = System.Math.Max(hw, hd);
            double stepReach = System.Math.Max(0.65, stepHeight);
            bool wasOnSpan = reg.SpanCarriers.TryGetValue(entity.EntityId, out var prevSpan) && entity.World.ElapsedMilliseconds - prevSpan.LastContactMs < 250;

            // The rail holds them on the way up a step too, as high as somebody has to jump to get over it.
            bool climbing = Climbs(entity, stepHeight);
            Span bestSpan = null;
            double bestY = double.MinValue;
            double bestU = 0, bestV = 0;
            V3 bestSurf = default, bestNorm = new V3(0, 1, 0);

            foreach (var span in reg.Spans.Values)
            {
                if (!span.Sim.QueryFoot(newPosition.X, entityPos.Y, newPosition.Z, entHalf, out _, out double u, out double v, out var surf, out var norm, out _, out _))
                    continue;
                double topY = surf.Y;
                if (entityPos.Y + 0.12 >= topY - stepReach && newPosition.Y <= topY + (climbing && wasOnSpan && prevSpan.SpanId == span.Id ? Rail : 0.08) && topY > bestY)
                {
                    bestY = topY;
                    bestSpan = span;
                    bestU = u;
                    bestV = v;
                    bestSurf = surf;
                    bestNorm = norm;
                }
            }

            // There is land higher than the deck under their feet, or a finger's breadth above them: the bank at its end. It holds them, and on the deck they would stand inside it.
            double feet = newPosition.Y;
            if (bestSpan != null && Highest(entity.World.BlockAccessor, newPosition.X + footX, bestY, System.Math.Max(feet, bestY) + .06, newPosition.Z + footZ, footW, footD) is var bank && bank > bestY)
            {
                bestSpan = null;
                if (bank > feet && entityPos.Motion.Y <= 0) { newPosition.Y = floorAlready = bank; entityPos.Motion.Y = 0; entity.OnGround = true; entity.CollidedVertically = entity is not EntityAgent { Controls: { IsClimbing: true } }; }
            }
            if (bestSpan != null && bestY >= floorAlready - 1e-3)
            {
                // Smooth step-up so walking onto a sagging bridge feels grounded without snapping the camera
                // From the ground onto its end as well. Whoever comes down on it is held at once.
                bool climbs = wasOnSpan && prevSpan.SpanId == bestSpan.Id || entity.OnGround && entityPos.Motion.Y > -.1;
                newPosition.Y = System.Math.Max(floorAlready, climbs ? System.Math.Min(bestY, System.Math.Max(newPosition.Y, entityPos.Y + 0.12 * System.Math.Max(0.25, dtFactor))) : bestY);
                if (climbing) newPosition.Y = System.Math.Max(newPosition.Y, feet);

                // Soft handrail lateral guard when intact handrails exist (can still jump over)
                if (bestSpan.Spec.HasHandrails && bestSpan.Sim.State == 0 && !bestSpan.Sim.SingleCable && System.Math.Abs(bestV) > 0.88 && entityPos.Y < bestY + Rail)
                {
                    double clampedV = System.Math.Sign(bestV) * 0.88;
                    if (bestSpan.Sim.SampleSurface(bestU, clampedV, out _, out _, out _))
                    {
                        var (dx, dz) = bestSpan.Sim.RailPull(bestU, clampedV, newPosition.X, newPosition.Z);
                        newPosition.X += dx; newPosition.Z += dz; bestV = clampedV;
                    }
                }

                // Too steep (e.g. heavily tilted after one cable is cut): slide down the slope
                if (bestNorm.Y < bestSpan.Sim.MaxSlopeCos)
                {
                    double slide = 6.0 * (bestSpan.Sim.MaxSlopeCos - bestNorm.Y) * dtFactor / 60.0;
                    newPosition.X += bestNorm.X * slide;
                    newPosition.Z += bestNorm.Z * slide;
                }

                if (entityPos.Motion.Y < 0.0) entityPos.Motion.Y = 0.0;
                entity.OnGround = true;
                if (newPosition.Y <= bestY + 1e-3) entity.CollidedVertically = entity is not EntityAgent { Controls: { IsClimbing: true } };

                reg.SpanCarriers[entity.EntityId] = new SpanCarrierState
                {
                    SpanId = bestSpan.Id,
                    U = bestU,
                    V = bestV,
                    LastSurfacePos = Rope.Of(bestSurf),
                    LastContactMs = entity.World.ElapsedMilliseconds
                };
            }
            else if (wasOnSpan && (floorAlready > double.MinValue || entity.World.ElapsedMilliseconds - prevSpan.LastContactMs > 250))
            {
                reg.SpanCarriers.TryRemove(entity.EntityId, out _);
            }
        }

        /// <summary>In the air over the deck, on the way down again: a jump does not end the ride. The same rule holds for the player on their own screen.</summary>
        static bool Leaps(SideRegistry reg, Entity e, CarrierState ride, Vec3d at, long since) => since < 2500 && e is not EntityPlayer && !e.OnGround && !e.Swimming && reg.Bodies.TryGetValue(ride.BodyId, out var b) && b.BlockCount > 0 && b.WorldToLocal(at) is var l &&
            l.X > b.LocalMin.X - .5 && l.X < b.LocalMax.X + .5 && l.Z > b.LocalMin.Z - .5 && l.Z < b.LocalMax.Z + .5 && l.Y > b.LocalMin.Y && l.Y < b.LocalMax.Y + 4;

        /// <summary>So high above the deck the handrail of a bridge still holds.</summary>
        const double Rail = .55;
        /// <summary>The game steps up from a hundredth on. What is lower is no step.</summary>
        const double Lip = .011;

        /// <summary>A deck steeper than some forty degrees is no place to stand.</summary>
        const double Slope = .766;

        /// <summary>Whoever falls along a wall touches it, and that is no land under their feet.</summary>
        const double Beside = .001;
        /// <summary>Land at the height of the feet, or a finger's breadth above them. Whoever walks from a deck onto it has to stand on it exactly, or the game lets them sink through.</summary>
        static double Shore(IBlockAccessor ba, double x, double y, double z, double hw, double hd) => Highest(ba, x, y, y + .06, z, hw, hd);

        /// <summary>The highest land under this footprint whose top lies between two heights.</summary>
        static double Highest(IBlockAccessor ba, double x, double low, double high, double z, double hw, double hd)
        {
            double top = double.MinValue; var p = new BlockPos(0); int cy = (int)System.Math.Floor(high - 1e-9), deep = 1 + (int)System.Math.Ceiling(System.Math.Max(0, high - low - .0601));
            for (int cx = (int)System.Math.Floor(x - hw); cx <= (int)System.Math.Floor(x + hw); cx++) for (int cz = (int)System.Math.Floor(z - hd); cz <= (int)System.Math.Floor(z + hd); cz++) for (int up = 0; up <= deep; up++)
            {
                p.Set(cx, cy - up, cz); if (ba.GetBlock(p, BlockLayersAccess.MostSolid) is not { Id: > 0 } b || b.IsLiquid() || b.GetCollisionBoxes(ba, p) is not { } boxes) continue;
                foreach (var c in boxes) if (c != null && cx + c.X2 > x - hw + Beside && cx + c.X1 < x + hw - Beside && cz + c.Z2 > z - hd + Beside && cz + c.Z1 < z + hd - Beside && p.Y + c.Y2 is var t && t > low - .001 && t < high && t > top) top = t;
            }
            return top;
        }

        /// <summary>
        /// A deck takes whoever is on it along, also down, and in a frame or a tick that hangs that can be a good part of a block. It never takes them into the land: how much higher than the deck would have
        /// them they stay. Once below its top the game no longer finds it, and they would fall through.
        /// </summary>
        /// <param name="aboard">Whether the deck is still under them there. Then a bump beside the deck does not take them off it: only land they stood on already, or land under their middle.</param>
        internal static double KeptUp(Entity e, Vec3d from, Vec3d to, System.Func<bool> aboard)
        {
            double down = from.Y - to.Y; if (down < 1e-4 || down > 8 || e?.World?.BlockAccessor is not { } ba || e.CollisionBox is not { } box) return 0;
            double x = to.X + (box.X1 + box.X2) * .5, z = to.Z + (box.Z1 + box.Z2) * .5, top = Highest(ba, x, to.Y, from.Y + .06, z, (box.X2 - box.X1) * .5, (box.Z2 - box.Z1) * .5);
            if (top <= to.Y) return 0;
            if (top < from.Y - .06 && aboard()) top = Highest(ba, x, to.Y, from.Y + .06, z, .05, .05);
            return System.Math.Max(0, top - to.Y);
        }

        /// <summary>Is there something of this body right under the feet of whoever stands there?</summary>
        internal static bool Under(SubGridBody body, Entity e, Vec3d at)
        {
            if (e.CollisionBox is not { } box) return false; var l = body.WorldToLocal(at); double hw = (box.X2 - box.X1) * .45, hd = (box.Z2 - box.Z1) * .45; bool on = false;
            EachBox(body, l.X - hw, l.Y - .15, l.Z - hd, l.X + hw, l.Y + .15, l.Z + hd, b => on |= System.Math.Abs(b.Y2 - l.Y) < .15); return on;
        }

        internal static bool Under(Span span, Entity e, Vec3d at) =>
            e.CollisionBox is { } box && span.Sim.QueryFoot(at.X, at.Y, at.Z, System.Math.Max(box.X2 - box.X1, box.Z2 - box.Z1) * .5, out _, out _, out _, out var deck, out _, out _, out _) && System.Math.Abs(deck.Y - at.Y) < .15;

        static double Stride(Entity e) => e.GetBehavior<Vintagestory.GameContent.EntityBehaviorControlledPhysics>()?.StepHeight ?? .6;

        /// <summary>Blocks have just become a body under someone's feet: they are aboard from the first moment, before the body has moved at all.</summary>
        internal static void Board(SideRegistry reg, SubGridBody body, Entity e)
        {
            if (e?.CollisionBox is not { } box) return;
            var l = body.WorldToLocal(e.Pos.XYZ); double hw = (box.X2 - box.X1) / 2, hd = (box.Z2 - box.Z1) / 2; bool on = false;
            EachBox(body, l.X - hw, l.Y - .2, l.Z - hd, l.X + hw, l.Y + .05, l.Z + hd, b => on |= System.Math.Abs(b.Y2 - l.Y) < .15);
            if (!on && DeckWalk.CrossingOnto(e, body.Id))
                EachBox(body, l.X - .25, l.Y - .45, l.Z - .25, l.X + .25, l.Y + .20, l.Z + .25, b => on |= l.Y >= b.Y2 - .15 && l.Y <= b.Y2 + .40);
            if (on) reg.EntityCarriers[e.EntityId] = new CarrierState { BodyId = body.Id, LastLocalPos = l, LastContactMs = e.World.ElapsedMilliseconds };
        }

        internal static void Appears(Entity e)
        {
            if (e is not EntityAgent || AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg || e.Pos.Dimension != 0) return;
            foreach (var b in reg.Bodies.Values) if (b.BlockCount > 0 && e.Pos.XYZ.SquareDistanceTo(b.Position) < (b.BoundingRadius + 3) * (b.BoundingRadius + 3)) Board(reg, b, e);
        }

        /// <summary>Every collision box of a body that touches this local space.</summary>
        internal static void EachBox(SubGridBody body, double x1, double y1, double z1, double x2, double y2, double z2, Action<Cuboidd> with)
        {
            for (int lx = (int)System.Math.Floor(x1); lx <= (int)System.Math.Floor(x2); lx++)
                for (int ly = (int)System.Math.Floor(y1) - 1; ly <= (int)System.Math.Floor(y2); ly++)          // fences reach into the cell above
                    for (int lz = (int)System.Math.Floor(z1); lz <= (int)System.Math.Floor(z2); lz++)
                        foreach (var b in body.Boxes(lx, ly, lz))
                            if (b != null && lx + b.X2 > x1 && lx + b.X1 < x2 && ly + b.Y2 > y1 && ly + b.Y1 < y2 && lz + b.Z2 > z1 && lz + b.Z1 < z2)
                                with(new Cuboidd(lx + b.X1, ly + b.Y1, lz + b.Z1, lx + b.X2, ly + b.Y2, lz + b.Z2));
        }

        static bool ResolveWalls(SubGridBody body, ref Vec3d eL, double hw, double hd, double height, double step)
        {
            bool moved = false;
            for (int round = 0; round < 3; round++)
            {
                double best = 0, dx = 0, dz = 0; var e = eL;
                EachBox(body, e.X - hw, e.Y + System.Math.Min(.35, step), e.Z - hd, e.X + hw, e.Y + height - .08, e.Z + hd, b =>
                {
                    double px = b.X2 - (e.X - hw) < e.X + hw - b.X1 ? b.X2 - (e.X - hw) : -(e.X + hw - b.X1);
                    double pz = b.Z2 - (e.Z - hd) < e.Z + hd - b.Z1 ? b.Z2 - (e.Z - hd) : -(e.Z + hd - b.Z1);
                    double least = System.Math.Min(System.Math.Abs(px), System.Math.Abs(pz));
                    if (least <= best || least < 1e-6) return;
                    best = least;
                    (dx, dz) = System.Math.Abs(px) < System.Math.Abs(pz) ? (px, 0.0) : (0.0, pz);
                });
                if (best <= 0) break;
                eL = new Vec3d(e.X + dx, e.Y, e.Z + dz);
                moved = true;
            }
            return moved;
        }

        static double? Ceiling(SubGridBody body, Vec3d from, Vec3d to, double hw, double hd, double height)
        {
            double low = double.MaxValue;
            EachBox(body, to.X - hw * .9, from.Y + height - .1, to.Z - hd * .9, to.X + hw * .9, to.Y + height, to.Z + hd * .9, b => { if (b.Y1 >= from.Y + height - .1) low = System.Math.Min(low, b.Y1); });
            return low == double.MaxValue ? null : System.Math.Min(to.Y, low - height - 1e-4);
        }

        static void AfterIsColliding(IBlockAccessor blockAccessor, Cuboidf entityBoxRel, Vec3d pos, bool alsoCheckTouch, ref bool __result)
        {
            if (level || __result || blockAccessor == null || entityBoxRel == null || pos == null) return;
            if (pos.Y < -512 || pos.Y > 4096) return;
            var reg = ResolveRegistry(blockAccessor);
            if (reg == null || (reg.Bodies.IsEmpty && reg.Spans.IsEmpty)) return;

            var centerW = new Vec3d(
                pos.X + (entityBoxRel.X1 + entityBoxRel.X2) * 0.5,
                pos.Y + (entityBoxRel.Y1 + entityBoxRel.Y2) * 0.5,
                pos.Z + (entityBoxRel.Z1 + entityBoxRel.Z2) * 0.5);

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                double maxDist = body.BoundingRadius + 2.5;
                if (centerW.SquareDistanceTo(body.Position) > maxDist * maxDist) continue;
                var loc = body.WorldToLocal(pos);
                bool hit = false;
                EachBox(body, loc.X + entityBoxRel.X1, loc.Y + entityBoxRel.Y1, loc.Z + entityBoxRel.Z1, loc.X + entityBoxRel.X2, loc.Y + entityBoxRel.Y2, loc.Z + entityBoxRel.Z2, _ => hit = true);
                if (hit) { __result = true; return; }
            }

            if (!reg.Spans.IsEmpty)
            {
                double halfW = System.Math.Max(System.Math.Abs(entityBoxRel.X2 - entityBoxRel.X1), System.Math.Abs(entityBoxRel.Z2 - entityBoxRel.Z1)) * 0.5;
                double feetY = pos.Y + entityBoxRel.Y1;
                double headY = pos.Y + entityBoxRel.Y2;
                foreach (var span in reg.Spans.Values)
                {
                    if (span.Sim.QueryFoot(centerW.X, feetY, centerW.Z, halfW, out _, out _, out _, out var surf, out _, out _, out _))
                    {
                        // Is there room to step up? A deck that lies a step higher at most is no wall then, they are lifted onto it.
                        if (feetY < surf.Y - (stepping ? 0.65 : 0.01) && headY > surf.Y - Ribbon.SlatThick * 2) { __result = true; return; }
                    }
                }
            }
        }

        // ------------------------------------------------------------ dry inside a hull

        /// <summary>The world still has its water where a hull lies. Inside the hull there is none, unless it has flooded.</summary>
        internal static bool Dry(SideRegistry reg, double x, double y, double z)
        {
            if (reg == null || reg.Bodies.IsEmpty) return false;
            foreach (var body in reg.Bodies.Values)
            {
                double dx = x - body.Position.X, dy = y - body.Position.Y, dz = z - body.Position.Z, r = body.BoundingRadius + 2;
                if (body.BlockCount == 0 || dx * dx + dy * dy + dz * dz > r * r) continue;
                var l = body.WorldToLocal(new Vec3d(x, y, z));
                int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y), cz = (int)System.Math.Floor(l.Z);
                if (body.Map.BasinAt(cx, cy, cz) is { } b && (b.Water <= 0 || l.Y > b.Level)) return true;
                if (body.Map.BagAt(cx, cy, cz) != null || body.HasCell(cx, cy, cz)) return true;
            }
            return false;
        }

        internal static bool DryAir(SideRegistry reg, double x, double y, double z, out double airShare)
        {
            airShare = 1.0;
            if (reg == null || reg.Bodies.IsEmpty) return false;
            foreach (var body in reg.Bodies.Values)
            {
                double dx = x - body.Position.X, dy = y - body.Position.Y, dz = z - body.Position.Z, r = body.BoundingRadius + 2;
                if (body.BlockCount == 0 || dx * dx + dy * dy + dz * dz > r * r) continue;
                var l = body.WorldToLocal(new Vec3d(x, y, z));
                int cx = (int)System.Math.Floor(l.X), cy = (int)System.Math.Floor(l.Y), cz = (int)System.Math.Floor(l.Z);
                if (body.Map.BasinAt(cx, cy, cz) is { } b && (b.Water <= 0 || l.Y > b.Level))
                {
                    airShare = b.Air;
                    return true;
                }
            }
            return false;
        }

        static void AfterBreatheCheck(Vintagestory.GameContent.EntityBehaviorBreathe __instance)
        {
            var e = __instance?.entity;
            if (e?.Pos == null || e.Pos.Dimension != 0) return;
            var reg = AtlasGridRegistry.ForSide(e.Api?.Side);
            if (reg == null || reg.Bodies.IsEmpty) return;
            double ex = e.Pos.X + e.LocalEyePos.X, ey = e.Pos.Y + e.LocalEyePos.Y, ez = e.Pos.Z + e.LocalEyePos.Z;
            if (!DryAir(reg, ex, ey, ez, out double airShare)) return;
            __instance.HasAir = airShare > 0.01;
        }

        static void AfterPhysics(Entity ___entity, EntityPos pos)
        {
            if (___entity == null || !___entity.Swimming && !___entity.FeetInLiquid) return;
            var reg = AtlasGridRegistry.ForSide(___entity.Api?.Side);
            if (!Dry(reg, pos.X, pos.Y + .05, pos.Z) && !Dry(reg, pos.X, pos.Y + .55, pos.Z)) return;
            ___entity.Swimming = false;
            ___entity.FeetInLiquid = false;
        }

        static bool EyesDry() => clientApi?.World?.Player?.Entity is { } me && me.CameraPos is { } c && Dry(AtlasGridRegistry.ForSide(EnumAppSide.Client), c.X, c.Y, c.Z);
        static void AfterEyes(ref float __result) { if (__result > 0 && EyesDry()) __result = 0; }
        static void AfterEyesShift(ref int __result) { if (__result > 0 && EyesDry()) __result = 0; }

        static void MigrateEntityChunk(Entity ent, ServerMain sm)
        {
            if (sm == null || ent == null || !ent.StoreWithChunk || ent.Pos.Dimension != 0 || !SubGridBody.IsFinite(ent.Pos.XYZ)) return;
            int cx = (int)System.Math.Floor(ent.Pos.X) >> 5;
            int cy = (int)System.Math.Floor(ent.Pos.Y) >> 5;
            int cz = (int)System.Math.Floor(ent.Pos.Z) >> 5;
            if (cx < 0 || cx >= sm.WorldMap.ChunkMapSizeX || cy < 0 || cy >= sm.WorldMap.ChunkMapSizeY || cz < 0 || cz >= sm.WorldMap.ChunkMapSizeZ) return;
            if (sm.WorldMap.GetServerChunk(cx, cy, cz) == null) return;
            long wantIdx = sm.WorldMap.ChunkIndex3D(cx, cy, cz);
            if (ent.InChunkIndex3d != wantIdx) sm.UpdateEntityChunk(ent, wantIdx);
        }

        /// <summary>Animals, items and everything else the server moves. Players' own games move the players.</summary>
        public static void ApplyEntityCarry(SideRegistry reg, IWorldAccessor world)
        {
            if (reg == null || world == null) return;
            var sm = world as ServerMain;
            if (!reg.EntityCarriers.IsEmpty)
            foreach (var kv in reg.EntityCarriers)
            {
                var ent = world.GetEntityById(kv.Key);
                // With no player near the game puts them to sleep. The ship may sail on all the same, and takes them along.
                if (!reg.Bodies.TryGetValue(kv.Value.BodyId, out var body) || body.BlockCount == 0 || ent == null || ent.State == EnumEntityState.Despawned)
                {
                    reg.EntityCarriers.TryRemove(kv.Key, out _);
                    continue;
                }
                if (ent is EntityPlayer) continue;
                var state = kv.Value;
                var delta = body.LocalToWorld(state.LastLocalPos) - body.PrevLocalToWorld(state.LastLocalPos);
                if (delta.LengthSq() > 1e-12 && delta.LengthSq() < 25.0)
                {
                    // A deck that comes down by less than this in a tick leaves them where the game still finds the land by itself.
                    if (delta.Y < -.02) { var to = ent.Pos.XYZ + delta; delta.Y += KeptUp(ent, ent.Pos.XYZ, to, () => Under(body, ent, to)); }
                    ent.Pos.X += delta.X;
                    ent.Pos.Y += delta.Y;
                    ent.Pos.Z += delta.Z;
                    ent.Pos.Yaw += (float)body.LastStepDeltaYaw;
                }
                state.LastLocalPos = body.WorldToLocal(ent.Pos.XYZ);
                MigrateEntityChunk(ent, sm);
            }

            if (!reg.SpanCarriers.IsEmpty)
            foreach (var kv in reg.SpanCarriers)
            {
                var ent = world.GetEntityById(kv.Key);
                if (!reg.Spans.TryGetValue(kv.Value.SpanId, out var span) || ent == null || ent.State == EnumEntityState.Despawned || span.Sim.State is 3 or 4 or 5)
                {
                    reg.SpanCarriers.TryRemove(kv.Key, out _);
                    continue;
                }
                // Players are taken along on their own computer, and so is the animal they steer.
                if (ent is EntityPlayer || ent.GetInterface<IMountable>()?.Controller is EntityPlayer) continue;
                var st = kv.Value;
                if (span.Sim.SampleSurface(st.U, st.V, out var nowSurf, out _, out _))
                {
                    var nowW = Rope.Of(nowSurf);
                    var delta = nowW - st.LastSurfacePos;
                    if (delta.LengthSq() > 1e-10 && delta.LengthSq() < 9.0)
                    {
                        if (delta.Y < -.02) { var to = ent.Pos.XYZ + delta; delta.Y += KeptUp(ent, ent.Pos.XYZ, to, () => Under(span, ent, to)); }
                        ent.Pos.X += delta.X;
                        ent.Pos.Y += delta.Y;
                        ent.Pos.Z += delta.Z;
                    }
                    st.LastSurfacePos = nowW;
                    MigrateEntityChunk(ent, sm);
                }
            }
        }

        public static SubGridRaycastHit Raycast(SideRegistry reg, Vec3d rayOrigin, Vec3d rayDir, double maxRange)
        {
            if (reg == null || reg.Bodies.IsEmpty || rayOrigin == null || rayDir == null || !SubGridBody.IsFinite(rayOrigin) || !SubGridBody.IsFinite(rayDir) || !(maxRange > 0)) return null;
            var dir = rayDir.Clone().Normalize();
            if (!SubGridBody.IsFinite(dir) || dir.LengthSq() < 0.5) return null;
            SubGridRaycastHit best = null;
            double bestDist = maxRange;
            foreach (var body in reg.Bodies.Values)
            {
                var hit = RaycastBody(body, rayOrigin, dir, bestDist);
                if (hit != null) { best = hit; bestDist = hit.Distance; }
            }
            return best;
        }

        /// <summary>Swept segment hit test against moving SubGridBodies (compensates for PrevPosition -> Position body motion so fast harpoons/projectiles never tunnel).</summary>
        public static SubGridRaycastHit RaycastSegment(SideRegistry reg, Vec3d from, Vec3d to)
        {
            if (reg == null || reg.Bodies.IsEmpty || from == null || to == null || !SubGridBody.IsFinite(from) || !SubGridBody.IsFinite(to)) return null;
            var seg = to - from;
            double segLen = seg.Length();
            SubGridRaycastHit best = null;
            double bestFrac = double.MaxValue;
            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                var bodyDelta = body.Position - body.PrevPosition;
                if (!SubGridBody.IsFinite(bodyDelta) || bodyDelta.LengthSq() > 100.0) bodyDelta = new Vec3d();
                // At time u in [0,1]: P(u) - B(u) = (from - PrevPosition) + (seg - bodyDelta)*u = ((from + bodyDelta) - Position) + rel*u.
                var sweptOrigin = from + bodyDelta;
                var rel = seg - bodyDelta;
                double relLen = rel.Length();
                double rad = body.BoundingRadius + 1.0;
                var toCenter = body.Position - sweptOrigin;
                if (relLen < 1e-6)
                {
                    if (toCenter.LengthSq() > rad * rad) continue;
                    var loc0 = body.WorldToLocal(sweptOrigin);
                    int lx0 = (int)System.Math.Floor(loc0.X), ly0 = (int)System.Math.Floor(loc0.Y), lz0 = (int)System.Math.Floor(loc0.Z);
                    if (body.TryGetCell(lx0, ly0, lz0, out _))
                        return new SubGridRaycastHit { Body = body, LocalPos = new BlockPos(lx0, ly0, lz0, 0), Face = BlockFacing.UP, WorldHitPos = from.Clone(), Distance = 0 };
                    continue;
                }
                var relDir = rel * (1.0 / relLen);
                double proj = toCenter.Dot(relDir);
                double perpSq = toCenter.LengthSq() - proj * proj;
                double maxRel = bestFrac < double.MaxValue ? bestFrac * relLen : relLen;
                if (proj + rad < 0 || proj - rad > maxRel || perpSq > rad * rad) continue;
                if (toCenter.LengthSq() <= rad * rad)
                {
                    var loc0 = body.WorldToLocal(sweptOrigin);
                    int lx0 = (int)System.Math.Floor(loc0.X), ly0 = (int)System.Math.Floor(loc0.Y), lz0 = (int)System.Math.Floor(loc0.Z);
                    if (body.TryGetCell(lx0, ly0, lz0, out _))
                        return new SubGridRaycastHit { Body = body, LocalPos = new BlockPos(lx0, ly0, lz0, 0), Face = BlockFacing.UP, WorldHitPos = from.Clone(), Distance = 0 };
                }
                var hit = RaycastBody(body, sweptOrigin, relDir, maxRel);
                if (hit == null) continue;
                double frac = hit.Distance / relLen;
                if (frac >= bestFrac) continue;
                bestFrac = frac;
                best = new SubGridRaycastHit
                {
                    Body = hit.Body,
                    LocalPos = hit.LocalPos,
                    Face = hit.Face,
                    WorldHitPos = from + seg * frac,
                    Distance = frac * segLen
                };
            }
            return best;
        }

        internal static SubGridRaycastHit Raycast(SubGridBody body, Vec3d rayOrigin, Vec3d rayDir, double maxRange)
        {
            if (body == null || rayOrigin == null || rayDir == null || !SubGridBody.IsFinite(rayOrigin) || !SubGridBody.IsFinite(rayDir) || !(maxRange > 0)) return null;
            var dir = rayDir.Clone().Normalize();
            return !SubGridBody.IsFinite(dir) || dir.LengthSq() < 0.5 ? null : RaycastBody(body, rayOrigin, dir, maxRange);
        }

        static SubGridRaycastHit RaycastBody(SubGridBody body, Vec3d rayOrigin, Vec3d dir, double maxRange)
        {
            if (body == null || body.BlockCount == 0 || !(maxRange > 0)) return null;
            var toCenter = body.Position - rayOrigin;
            double proj = toCenter.Dot(dir);
            double perpSq = toCenter.LengthSq() - proj * proj;
            double rad = body.BoundingRadius + 1.0;
            if (proj + rad < 0 || proj - rad > maxRange || perpSq > rad * rad) return null;

            // Fine ray march in local space, clamped strictly to the bounding-sphere chord [tStart..tEnd] so 40-100 b harpoon raycasts stay fast.
            var locOrig = body.WorldToLocal(rayOrigin);
            var locDir = body.RotationQuat.UnrotateVector(dir).Normalize();
            const double step = 0.06;
            double tStart = System.Math.Max(step, proj - rad);
            double tEnd = System.Math.Min(maxRange, proj + rad);
            if (tStart > tEnd) tStart = tEnd;
            int prevX = (int)System.Math.Floor(locOrig.X + locDir.X * System.Math.Max(0, tStart - step));
            int prevY = (int)System.Math.Floor(locOrig.Y + locDir.Y * System.Math.Max(0, tStart - step));
            int prevZ = (int)System.Math.Floor(locOrig.Z + locDir.Z * System.Math.Max(0, tStart - step));

            for (double t = tStart; ; t = t < tEnd && t + step > tEnd ? tEnd : t + step)
            {
                double px = locOrig.X + locDir.X * t;
                double py = locOrig.Y + locDir.Y * t;
                double pz = locOrig.Z + locDir.Z * t;
                int lx = (int)System.Math.Floor(px);
                int ly = (int)System.Math.Floor(py);
                int lz = (int)System.Math.Floor(pz);

                if (body.TryGetCell(lx, ly, lz, out _))
                {
                    BlockFacing face = BlockFacing.UP;
                    int dx = prevX - lx, dy = prevY - ly, dz = prevZ - lz;
                    if (dx > 0) face = BlockFacing.EAST;
                    else if (dx < 0) face = BlockFacing.WEST;
                    else if (dy > 0) face = BlockFacing.UP;
                    else if (dy < 0) face = BlockFacing.DOWN;
                    else if (dz > 0) face = BlockFacing.SOUTH;
                    else if (dz < 0) face = BlockFacing.NORTH;

                    return new SubGridRaycastHit
                    {
                        Body = body,
                        LocalPos = new BlockPos(lx, ly, lz, 0),
                        Face = face,
                        WorldHitPos = rayOrigin + dir * t,
                        Distance = t
                    };
                }
                prevX = lx; prevY = ly; prevZ = lz;
                if (t >= tEnd) break;
            }
            return null;
        }
    }
}
