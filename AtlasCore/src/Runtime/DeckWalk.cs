using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Essentials;
using Vintagestory.GameContent;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Server: animals and people find their way about a ship, also while it flies. Whatever walks with the game's own path finder does so here without knowing of ships: it asks for a way to a place
    /// in the world, and if it stands on a body and the place is on the same one, the way is looked for on the DeckMap and kept in the body's own measure, so that it moves and turns with the body.
    /// Nobody aboard sets out for a place that is not aboard: that would be overboard.
    /// </summary>
    internal static class DeckWalk
    {
        sealed class Trip
        {
            public Guid Body; public EntityAgent Who; public List<DeckMap.Leg> Way; public int Next;
            public V3 Goal, Best; public Vec3d Said; public long Shape; public float Speed, Near, Turn, Idle, Again; public int Tries, Tolerance; public bool Rungs;
            public Action Done, Stuck; public readonly List<(int X, int Y, int Z)> Opened = new();
        }

        sealed class SpanTrip
        {
            public Guid SpanId; public EntityAgent Who; public bool Forward, ReachedFarEnd;
            public double NextU, BestDist = double.MaxValue;
            public Vec3d Goal; public float Speed, Near, Turn, Idle;
            public Action Done, Stuck;
        }

        static readonly ConditionalWeakTable<WaypointsTraverser, Trip> trips = new();
        static readonly ConditionalWeakTable<WaypointsTraverser, SpanTrip> spanTrips = new();
        sealed class Maps { public long Shape; public DeckMap.Grid Grid; public readonly Dictionary<Walker, DeckMap> Of = new(); }
        static readonly ConditionalWeakTable<SubGridBody, Maps> maps = new();
        static AccessTools.FieldRef<PathTraverserBase, EntityAgent> whoOf;
        static AccessTools.FieldRef<WaypointsTraverser, List<Vec3d>> pointsOf;
        static AccessTools.FieldRef<WaypointsTraverser, PathfinderTask> taskOf;
        const double Rise = .028;             // blocks a sixtieth of a second, about 1.7 a second

        public static void Install(Harmony h)
        {
            var t = typeof(WaypointsTraverser);
            try
            {
                whoOf = AccessTools.FieldRefAccess<PathTraverserBase, EntityAgent>("entity");
                pointsOf = AccessTools.FieldRefAccess<WaypointsTraverser, List<Vec3d>>("waypoints");
                taskOf = AccessTools.FieldRefAccess<WaypointsTraverser, PathfinderTask>("asyncSearchObject");
            }
            catch (Exception) { BerthPatches.Missing.Add("WaypointsTraverser"); return; }
            void Hook(string name, string prefix) => BerthPatches.Hook(h, AccessTools.DeclaredMethod(t, name), t.Name + "." + name, typeof(DeckWalk), prefix);
            Hook("NavigateTo", nameof(InsteadOfNavigate)); Hook("NavigateTo_Async", nameof(InsteadOfNavigate));
            Hook("FleeFrom", nameof(InsteadOfFlee)); Hook("Flee_Async", nameof(InsteadOfFleeAsync));
            Hook("WalkTowards", nameof(InsteadOfWalk)); Hook("FollowRoute", nameof(InsteadOfRoute));
            var idle = typeof(AiTaskWander); var idleR = typeof(AiTaskWanderR);
            BerthPatches.Hook(h, AccessTools.DeclaredMethod(idle, "loadNextWanderTarget"), "AiTaskWander.loadNextWanderTarget", typeof(DeckWalk), nameof(InsteadOfWander));
            BerthPatches.Hook(h, AccessTools.DeclaredMethod(idleR, "LoadNextWanderTarget"), "AiTaskWanderR.LoadNextWanderTarget", typeof(DeckWalk), nameof(InsteadOfWanderR));
            BerthPatches.Hook(h, AccessTools.DeclaredMethod(idle, "ShouldExecute"), "AiTaskWander.ShouldExecute", typeof(DeckWalk), nameof(HomeAboard));
            BerthPatches.Hook(h, AccessTools.DeclaredMethod(idleR, "ShouldExecute"), "AiTaskWanderR.ShouldExecute", typeof(DeckWalk), nameof(HomeAboardR));
            Hook("OnGameTick", nameof(InsteadOfTick)); Hook("Stop", nameof(BeforeStop)); Hook("Retarget", nameof(InsteadOfRetarget));
        }

        // ------------------------------------------------------------ who, where, and the map

        static SideRegistry Reg => AtlasGridRegistry.ForSide(EnumAppSide.Server);

        /// <summary>The body somebody stands on.</summary>
        public static SubGridBody Aboard(Entity e) => e?.Api?.Side == EnumAppSide.Server && Reg is { } reg && reg.EntityCarriers.TryGetValue(e.EntityId, out var c) && reg.Bodies.TryGetValue(c.BodyId, out var b) && b.BlockCount > 0 ? b : null;

        static bool Within(SubGridBody b, V3 p, double by) => p.X > b.LocalMin.X - by && p.X < b.LocalMax.X + by && p.Y > b.LocalMin.Y - by && p.Y < b.LocalMax.Y + by + 1 && p.Z > b.LocalMin.Z - by && p.Z < b.LocalMax.Z + by;

        static Walker Size(EntityAgent e)
        {
            var box = e.CollisionBox; double step = e.GetBehavior<EntityBehaviorControlledPhysics>()?.StepHeight ?? .6;
            bool hands = e.Properties.Attributes?["opensDoors"] is { Exists: true } said ? said.AsBool() : e is EntityDressedHumanoid;
            return new Walker(System.Math.Round(System.Math.Max(box.X2 - box.X1, box.Z2 - box.Z1), 2), System.Math.Round(box.Y2 - box.Y1, 2), System.Math.Clamp(step, .3, 1.2), e.Properties.FallDamage ? 3 : 6, e.Properties.CanClimb && !e.Properties.CanClimbAnywhere, hands);
        }

        public static DeckMap MapOf(SubGridBody b, EntityAgent e)
        {
            var m = maps.GetOrCreateValue(b); long shape = b.ShapeVersion; var who = Size(e); var world = e.World;
            if (m.Shape != shape) { m.Of.Clear(); m.Grid = new DeckMap.Grid(b.AllBoxes()); m.Shape = shape; }
            if (m.Of.TryGetValue(who, out var map)) return map;
            if (m.Of.Count > 8) m.Of.Clear();
            var kind = who.OpensDoors ? EnumAICreatureType.Humanoid : EnumAICreatureType.LandCreature;
            return m.Of[who] = new DeckMap(m.Grid, who,
                (x, y, z) => world.GetBlock(b.BlockIdAt(x, y, z)) is { Id: > 0, Climbable: true },
                (x, y, z) => Door.At(world, b, (x, y, z)) != null,
                (x, y, z, on) =>
                {
                    if (world.GetBlock(b.BlockIdAt(x, y, z)) is not { Id: > 0 } block) return 0;
                    if (!on && who.OpensDoors && Door.At(world, b, (x, y, z)) != null) return 0;
                    if (on && !block.CanStep) return double.PositiveInfinity;
                    double c = block.GetTraversalCost(b.Berth == 0 ? new BlockPos(0) : Berths.Pos(b.Berth, x, y, z), kind);
                    return c > 10000 ? double.PositiveInfinity : System.Math.Max(0, c);
                });
        }

        // ------------------------------------------------------------ doors

        /// <summary>What opens by hand: a door, a hatch, a gate in a fence.</summary>
        sealed class Door
        {
            BEBehaviorDoor door; BEBehaviorTrapDoor hatch; BlockPos gate; IWorldAccessor world;

            public static Door At(IWorldAccessor world, SubGridBody b, (int X, int Y, int Z) c)
            {
                if (b.Berth == 0) return null;
                var pos = Berths.Pos(b.Berth, c.X, c.Y, c.Z);
                if (BlockBehaviorDoor.getDoorAt(world, pos) is { } d)
                    return d.doorBh?.handopenable == true && d.StoryLockedCode == null && d.Blockentity.GetBehavior<BEBehaviorDoorBarLock>() is not { IsLocked: true } && d.Block.Attributes?["breakOnTriggerChance"].AsFloat() is null or 0 ? new Door { door = d, world = world } : null;
                if (world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BEBehaviorTrapDoor>() is { } t) return new Door { hatch = t, world = world };
                return world.BlockAccessor.GetBlock(pos) is BlockFenceGate or BlockFenceGateRoughHewn ? new Door { gate = pos, world = world } : null;
            }

            public bool Open => door?.Opened ?? hatch?.Opened ?? (world.BlockAccessor.GetBlock(gate) as BlockBaseDoor)?.IsOpened() == true;

            public void Turn(bool open)
            {
                if (Open == open) return;
                if (door != null) door.ToggleDoorState(null, open);
                else if (hatch != null) hatch.ToggleDoorState(null, open);
                else if (world.GetBlock(world.BlockAccessor.GetBlock(gate).CodeWithVariant("state", open ? "opened" : "closed")) is { Id: > 0 } turned)
                {
                    world.BlockAccessor.ExchangeBlock(turned.Id, gate);
                    world.PlaySoundAt(new AssetLocation("sounds/block/door"), gate.X + .5, gate.InternalY + .5, gate.Z + .5);
                }
            }
        }

        // ------------------------------------------------------------ wandering about

        static Vec3d Somewhere(EntityAgent e, SubGridBody b) => MapOf(b, e).Stroll(Here(b, e), e.World.Rand, 10) is { } p ? b.LocalToWorld(new Vec3d(p.X, p.Y, p.Z)) : null;

        static bool InsteadOfWander(EntityAgent ___entity, ref Vec3d __result)
        {
            if (Aboard(___entity) is not { } b) return true;
            __result = Somewhere(___entity, b);
            return false;
        }
        static bool InsteadOfWanderR(EntityAgent ___entity, Vec3d ___mainTarget, ref bool __result)
        {
            if (Aboard(___entity) is not { } b) return true;
            var to = Somewhere(___entity, b); __result = to != null && ___mainTarget != null;
            if (__result) ___mainTarget.Set(to.X, to.Y, to.Z);
            return false;
        }

        /// <summary>Some, traders among them, go back to where they first appeared, by magic if need be. Whoever is aboard has their home there, or the ship would sail away without them.</summary>
        static bool HomeAboard(AiTaskWander __instance, EntityAgent ___entity)
        {
            if (__instance.StayCloseToSpawn && __instance.SpawnPosition != null && Aboard(___entity) != null) Move(___entity, __instance.SpawnPosition);
            return true;
        }
        static bool HomeAboardR(EntityAgent ___entity, Vec3d ___spawnPosition)
        {
            if (___spawnPosition != null && (___spawnPosition.X != 0 || ___spawnPosition.Z != 0) && Aboard(___entity) != null) Move(___entity, ___spawnPosition);
            return true;
        }
        static void Move(EntityAgent e, Vec3d home)
        {
            if (home.SquareDistanceTo(e.Pos.X, e.Pos.Y, e.Pos.Z) < 4) return;
            home.Set(e.Pos.X, e.Pos.Y, e.Pos.Z);
            if (!e.Attributes.HasAttribute("spawnX")) return;
            e.Attributes.SetDouble("spawnX", home.X); e.Attributes.SetDouble("spawnY", home.Y); e.Attributes.SetDouble("spawnZ", home.Z);
        }

        // ------------------------------------------------------------ setting out

        /// <summary>True: this has nothing to do with a ship or rope bridge. False: it has been dealt with, and result says how.</summary>
        static bool Begin(WaypointsTraverser w, Vec3d target, float speed, float near, Action done, Action stuck, Action noWay, int tolerance, ref bool result, double flee = 0)
        {
            var e = whoOf(w); var b = Aboard(e);
            if (b == null || target == null)
            {
                trips.Remove(w);
                if (target != null && flee <= 0 && TryBeginSpan(w, e, target, speed, near, done, stuck, ref result)) return false;
                spanTrips.Remove(w);
                return true;
            }
            spanTrips.Remove(w);
            var goal = Rope.Of(b.WorldToLocal(new Vec3d(target.X, target.Y, target.Z)));
            var trip = new Trip { Body = b.Id, Who = e, Speed = speed, Near = near, Done = done, Stuck = stuck, Goal = goal, Tolerance = tolerance };
            if (flee > 0) { trip.Way = MapOf(b, e).Flee(Here(b, e), goal, flee); if (trip.Way is { Count: > 0 } way) trip.Goal = way[^1].At; }
            else if (Within(b, goal, 1.5)) trip.Way = MapOf(b, e).Find(Here(b, e), goal, tolerance);
            trips.Remove(w); taskOf(w) = null;
            if (trip.Way == null)
            {
                w.Active = false; pointsOf(w) = new List<Vec3d> { target.Clone() }; Rest(e);
                (noWay ?? stuck)?.Invoke();
                return result = false;
            }
            trip.Rungs = MapOf(b, e).OnRungs(Here(b, e)); trip.Shape = b.ShapeVersion; trip.Best = new V3(double.MaxValue, 0, 0); trip.Turn = Turn(e);
            Say(w, trip, b); trips.Add(w, trip);
            (w.OnGoalReached, w.OnStuck, w.TargetDistance, w.Active) = (done, stuck, near, true);
            e.Controls.Forward = e.ServerControls.Forward = true;
            w.OnFoundPath?.Invoke();
            result = true;
            return false;
        }

        static V3 Here(SubGridBody b, Entity e) => Rope.Of(b.WorldToLocal(e.Pos.XYZ));
        static float Turn(EntityAgent e)
        {
            var a = e.Properties.Server?.Attributes?.GetTreeAttribute("pathfinder"); double least = a?.GetDecimal("minTurnAnglePerSec", 250) ?? 250, most = a?.GetDecimal("maxTurnAnglePerSec", 450) ?? 450;
            return (float)(least + e.World.Rand.NextDouble() * (most - least)) * GameMath.DEG2RAD * 50;
        }

        /// <summary>The game and other mods read where somebody is going, and some move that place along with whom they follow.</summary>
        static void Say(WaypointsTraverser w, Trip t, SubGridBody b)
        {
            var at = b.LocalToWorld(new Vec3d(t.Goal.X, t.Goal.Y, t.Goal.Z));
            if (pointsOf(w) is not { Count: 1 } list) pointsOf(w) = list = new List<Vec3d> { new() };
            list[0].Set(at.X, at.Y, at.Z); t.Said = at;
        }

        static bool InsteadOfNavigate(WaypointsTraverser __instance, Vec3d target, float movingSpeed, float targetDistance, Action OnGoalReached, Action OnStuck, Action onNoPath, int mhdistanceTolerance, ref bool __result) =>
            Begin(__instance, target, movingSpeed, targetDistance, OnGoalReached, OnStuck, onNoPath, mhdistanceTolerance, ref __result);
        static bool InsteadOfWalk(WaypointsTraverser __instance, Vec3d target, float movingSpeed, float targetDistance, Action OnGoalReached, Action OnStuck, ref bool __result) =>
            Begin(__instance, target, movingSpeed, targetDistance, OnGoalReached, OnStuck, null, 0, ref __result);
        static bool InsteadOfFlee(WaypointsTraverser __instance, Vec3d target, float movingSpeed, float fleedistance, Action OnGoalReached, Action OnStuck, Action onNoPath, ref bool __result) =>
            Begin(__instance, target, movingSpeed, 1, OnGoalReached, OnStuck, onNoPath, 0, ref __result, System.Math.Max(1, fleedistance));
        static bool InsteadOfFleeAsync(WaypointsTraverser __instance, Vec3d fleeFromPos, float fleeDistance, float movingSpeed, Action OnGoalReached, Action OnStuck, Action onNoPath, ref bool __result) =>
            Begin(__instance, fleeFromPos, movingSpeed, 1, OnGoalReached, OnStuck, onNoPath, 0, ref __result, System.Math.Max(1, fleeDistance));
        static bool InsteadOfRoute(WaypointsTraverser __instance, List<Vec3d> swoopPath, float movingSpeed, float targetDistance, Action OnGoalReached, Action OnStuck)
        {
            bool ok = false;
            return swoopPath is not { Count: > 0 } || Begin(__instance, swoopPath[^1], movingSpeed, targetDistance, OnGoalReached, OnStuck, null, 0, ref ok);
        }

        static void BeforeStop(WaypointsTraverser __instance)
        {
            spanTrips.Remove(__instance);
            if (!trips.TryGetValue(__instance, out var t)) return;
            trips.Remove(__instance);
            if (Reg?.Bodies.TryGetValue(t.Body, out var b) == true) foreach (var d in t.Opened) Shut(t, b, d);
        }

        static bool InsteadOfRetarget(WaypointsTraverser __instance)
        {
            if (spanTrips.TryGetValue(__instance, out _)) { __instance.Active = true; return false; }
            if (!trips.TryGetValue(__instance, out _)) return true;
            __instance.Active = true;
            return false;
        }

        // ------------------------------------------------------------ on the way

        static void Rest(EntityAgent e) { e.Controls.Forward = e.ServerControls.Forward = false; e.Controls.WalkVector.Set(0, 0, 0); }

        static bool InsteadOfTick(WaypointsTraverser __instance, float dt)
        {
            if (spanTrips.TryGetValue(__instance, out var st))
            {
                if (!__instance.Active) return false;
                GoSpan(__instance, st, dt);
                return false;
            }
            if (!trips.TryGetValue(__instance, out var t))
            {
                // Under way when the ground became a ship: the old way still leads over the land. From here on it goes over the deck.
                if (!__instance.Active || taskOf(__instance) != null || pointsOf(__instance) is not { Count: > 0 } old || Aboard(whoOf(__instance)) == null) return true;
                bool ok = false; var (done, stuck, near) = (__instance.OnGoalReached, __instance.OnStuck, __instance.TargetDistance);
                Begin(__instance, old[^1].Clone(), speedOf(__instance), near, done, stuck, null, 0, ref ok);
                return false;
            }
            if (!__instance.Active) return false;
            if (Reg?.Bodies.TryGetValue(t.Body, out var b) != true) { End(__instance, t.Stuck); return false; }      // she landed, and is land again
            Go(__instance, t, b, dt);
            return false;
        }
        static readonly AccessTools.FieldRef<PathTraverserBase, float> speedOf = AccessTools.FieldRefAccess<PathTraverserBase, float>("movingSpeed");

        static void End(WaypointsTraverser w, Action tell) { w.Stop(); tell?.Invoke(); }

        static void Go(WaypointsTraverser w, Trip t, SubGridBody b, float dt)
        {
            var e = t.Who; var me = Here(b, e); t.Again -= dt;
            if (Aboard(e) is { } on && on != b || !Within(b, me, 2)) { End(w, t.Stuck); return; }
            // Between two decks or on a ladder nothing is underfoot, and still the ship takes them along.
            if (Reg.EntityCarriers.TryGetValue(e.EntityId, out var c)) c.LastContactMs = e.World.ElapsedMilliseconds;
            else Reg.EntityCarriers[e.EntityId] = new CarrierState { BodyId = b.Id, LastLocalPos = new Vec3d(me.X, me.Y, me.Z), LastContactMs = e.World.ElapsedMilliseconds };

            // Whoever sent them may have moved the goal, or a block has changed.
            bool anew = t.Shape != b.ShapeVersion;
            if (pointsOf(w) is { Count: > 0 } said && (said[^1] - t.Said).LengthSq() > .0025)
            {
                var goal = Rope.Of(b.WorldToLocal(said[^1].Clone())); anew |= (goal - (t.Way.Count > 0 ? t.Way[^1].At : me)).Length > .8;
                t.Goal = goal;
            }
            Say(w, t, b);
            if (anew && t.Again <= 0 && !Afresh(t, b, me)) { End(w, t.Stuck); return; }

            var end = t.Goal - me;
            if (System.Math.Abs(end.Y) < 1 && System.Math.Sqrt(end.X * end.X + end.Z * end.Z) < t.Near || t.Next >= t.Way.Count) { End(w, t.Done); return; }

            var leg = t.Way[t.Next]; bool last = t.Next == t.Way.Count - 1, ladder = leg.Climb, onLadder = ladder || (t.Next > 0 ? t.Way[t.Next - 1].Climb : t.Rungs);      // also when the way was worked out half way up
            var at = last && !ladder && System.Math.Abs(t.Goal.Y - leg.At.Y) < 1 && System.Math.Abs(t.Goal.X - leg.At.X) < .75 && System.Math.Abs(t.Goal.Z - leg.At.Z) < .75 ? new V3(t.Goal.X, leg.At.Y, t.Goal.Z) : leg.At;
            var d = at - me; double flat = System.Math.Sqrt(d.X * d.X + d.Z * d.Z);
            if (flat < (last ? System.Math.Min(.2, System.Math.Max(.08, t.Near)) : ladder ? .3 : .28) && System.Math.Abs(d.Y) < (ladder ? .2 : .45))
            {
                t.Next++; t.Idle = 0; t.Tries = 0; t.Best = new V3(double.MaxValue, 0, 0);
                ShutBehind(t, b, me);
                if (t.Next >= t.Way.Count) End(w, t.Done);
                return;
            }

            if (leg.Door is { } shut && Door.At(e.World, b, shut) is { Open: false } door && d.Length < 1.8)
            {
                door.Turn(true); t.Opened.Add(shut); t.Again = 0;
                Rest(e); e.Controls.Forward = e.ServerControls.Forward = true;
                return;
            }

            // Getting nowhere: look again, then give up.
            t.Idle += dt; if (d.Length < t.Best.X - .1) { t.Best = new V3(d.Length, 0, 0); t.Idle = 0; }
            if (t.Idle > 2.5) { t.Idle = 0; t.Best = new V3(double.MaxValue, 0, 0); if (++t.Tries > 2 || !Afresh(t, b, me)) { End(w, t.Stuck); return; } }

            var walk = e.MountedOn?.Controls ?? e.Controls; if (walk == null) return;
            float all = GlobalConstants.OverallSpeedMultiplier, turned = curTurn(t, dt, all);
            if (onLadder)
            {
                // Face the rungs, keep to the middle of them, and climb.
                var face = Rungs(b, me, d, e.World); Head(e, b, face, turned);
                var to = b.RotationQuat.RotateVector(new Vec3d(d.X, 0, d.Z)); double pull = System.Math.Min(1, flat * 4) * t.Speed * all / System.Math.Max(.01, flat);
                // Off at the top only when the feet are high enough.
                if (!ladder && d.Y > .3) pull = 0;
                walk.WalkVector.Set(to.X * pull, d.Y > (ladder ? .05 : -.08) ? Rise : d.Y < (ladder ? -.05 : -.3) ? -Rise : 0, to.Z * pull);
                return;
            }
            double off = Head(e, b, d, turned), slow = flat < .5 && last ? System.Math.Max(.3, flat * 2) : 1;
            double v = System.Math.Max(.004, t.Speed * slow) * all / System.Math.Max(1, System.Math.Abs(off) * 3);
            walk.WalkVector.Set(System.Math.Sin(e.Pos.Yaw) * v, 0, System.Math.Cos(e.Pos.Yaw) * v);

            static float curTurn(Trip t, float dt, float all) => t.Turn * dt * all * t.Speed;
        }

        /// <summary>Turns towards a direction given in the ship's measure. Returns how far it still is.</summary>
        static double Head(EntityAgent e, SubGridBody b, V3 dir, float most)
        {
            var to = b.RotationQuat.RotateVector(new Vec3d(dir.X, 0, dir.Z));
            if (to.X * to.X + to.Z * to.Z < 1e-4) return 0;
            float off = GameMath.AngleRadDistance(e.Pos.Yaw, (float)System.Math.Atan2(to.X, to.Z));
            e.Pos.Yaw = (e.Pos.Yaw + GameMath.Clamp(off, -most, most)) % GameMath.TWOPI;
            return off;
        }

        static V3 Rungs(SubGridBody b, V3 me, V3 otherwise, IWorldAccessor world)
        {
            int x = (int)System.Math.Floor(me.X), z = (int)System.Math.Floor(me.Z), y = (int)System.Math.Floor(me.Y + .1);
            for (int k = 0; k > -2; k--)
                if (world.GetBlock(b.BlockIdAt(x, y + k, z)) is { Climbable: true } && b.Boxes(x, y + k, z) is { Length: > 0 } boxes)
                    return new V3((boxes[0].X1 + boxes[0].X2) / 2 - .5, 0, (boxes[0].Z1 + boxes[0].Z2) / 2 - .5);
            return otherwise;
        }

        static bool Afresh(Trip t, SubGridBody b, V3 me)
        {
            t.Again = .4f;
            if (MapOf(b, t.Who).Find(me, t.Goal, t.Tolerance) is not { } way) return false;
            (t.Way, t.Next, t.Shape, t.Rungs) = (way, 0, b.ShapeVersion, MapOf(b, t.Who).OnRungs(me));
            // Back to the middle of the cell they are in already? Then rather straight on.
            if (way.Count > 1 && !t.Rungs && !way[0].Climb && way[0].Door == null && (way[1].At - me).Length < (way[1].At - way[0].At).Length + .05) t.Next = 1;
            return true;
        }

        static void ShutBehind(Trip t, SubGridBody b, V3 me)
        {
            for (int i = t.Opened.Count - 1; i >= 0; i--)
            {
                var d = t.Opened[i];
                if ((new V3(d.X + .5, me.Y, d.Z + .5) - me).Length < 1.3 && System.Math.Abs(d.Y - me.Y) < 2.5) continue;
                Shut(t, b, d); t.Opened.RemoveAt(i);
            }
        }

        /// <summary>Doors are left as they were found, unless somebody else stands in them.</summary>
        static void Shut(Trip t, SubGridBody b, (int X, int Y, int Z) d)
        {
            var world = t.Who.World; var middle = b.LocalToWorld(new Vec3d(d.X + .5, d.Y + .5, d.Z + .5));
            if (Door.At(world, b, d) is not { Open: true } door || world.GetEntitiesAround(middle, 1, 2, o => o is EntityAgent).Length > 0) return;
            door.Turn(false);
        }

        // ------------------------------------------------------------ crossing flexible cable-and-slat spans (ISpan)

        static bool CompleteDeck(Span s)
        {
            if (s == null || s.Sim.State != 0 || s.Spec.Style == Api.SpanStyle.VBridge) return false;
            var p = s.Planks;
            for (int i = 0; i < p.Length; i++) if (!p[i]) return false;
            return p.Length > 0;
        }

        static bool TryBeginSpan(WaypointsTraverser w, EntityAgent e, Vec3d target, float speed, float near, Action done, Action stuck, ref bool result)
        {
            if (e?.Api?.Side != EnumAppSide.Server || Reg == null || Reg.Spans.IsEmpty) return false;
            var me = Rope.Of(e.Pos.XYZ);
            var goal = Rope.Of(target);

            Span chosen = null;
            bool forward = true;
            double startU = 0;

            // Already standing on a span: guide along its live deck toward the end closest to target
            if (Reg.SpanCarriers.TryGetValue(e.EntityId, out var carrier) && Reg.Spans.TryGetValue(carrier.SpanId, out var cur) && CompleteDeck(cur))
            {
                var eA = (cur.Sim.L[0] + cur.Sim.R[0]) * 0.5;
                var eB = (cur.Sim.L[^1] + cur.Sim.R[^1]) * 0.5;
                chosen = cur;
                forward = (goal - eB).Length <= (goal - eA).Length;
                startU = System.Math.Clamp(carrier.U, 0, 1);
            }
            else
            {
                double bestScore = double.MaxValue;
                foreach (var s in Reg.Spans.Values)
                {
                    if (!CompleteDeck(s)) continue;
                    var eA = (s.Sim.L[0] + s.Sim.R[0]) * 0.5;
                    var eB = (s.Sim.L[^1] + s.Sim.R[^1]) * 0.5;
                    double dMeA = (me - eA).Length, dMeB = (me - eB).Length;
                    double dGoalA = (goal - eA).Length, dGoalB = (goal - eB).Length;

                    if (dMeA < 4.5 && dGoalB + 2.0 < dGoalA && dGoalB < 28.0 && dMeA + dGoalB < bestScore)
                    {
                        bestScore = dMeA + dGoalB; chosen = s; forward = true; startU = 0.0;
                    }
                    else if (dMeB < 4.5 && dGoalA + 2.0 < dGoalB && dGoalA < 28.0 && dMeB + dGoalA < bestScore)
                    {
                        bestScore = dMeB + dGoalA; chosen = s; forward = false; startU = 1.0;
                    }
                }
            }

            if (chosen == null) return false;
            double stepU = System.Math.Min(0.25, 1.5 / System.Math.Max(2.0, chosen.Length));
            var st = new SpanTrip
            {
                SpanId = chosen.Id, Who = e, Forward = forward,
                NextU = System.Math.Clamp(startU + (forward ? stepU : -stepU), 0, 1),
                Goal = target.Clone(), Speed = speed, Near = near, Turn = Turn(e), Done = done, Stuck = stuck
            };
            spanTrips.Remove(w);
            taskOf(w) = null;
            pointsOf(w) = new List<Vec3d> { target.Clone() };
            spanTrips.Add(w, st);
            (w.OnGoalReached, w.OnStuck, w.TargetDistance, w.Active) = (done, stuck, near, true);
            e.Controls.Forward = e.ServerControls.Forward = true;
            w.OnFoundPath?.Invoke();
            result = true;
            return true;
        }

        static void GoSpan(WaypointsTraverser w, SpanTrip t, float dt)
        {
            var e = t.Who;
            if (Reg?.Spans.TryGetValue(t.SpanId, out var span) != true || !CompleteDeck(span))
            {
                End(w, t.Stuck);
                return;
            }

            var me = e.Pos.XYZ;
            Vec3d wp;
            if (!t.ReachedFarEnd)
            {
                if (!span.Sim.SampleSurface(t.NextU, 0, out var surf, out _, out _)) { End(w, t.Stuck); return; }
                wp = Rope.Of(surf);
                double dxW = wp.X - me.X, dzW = wp.Z - me.Z;
                if (dxW * dxW + dzW * dzW < 0.72 * 0.72)
                {
                    double stepU = System.Math.Min(0.25, 1.5 / System.Math.Max(2.0, span.Length));
                    if (t.Forward)
                    {
                        if (t.NextU >= 0.999) t.ReachedFarEnd = true;
                        else t.NextU = System.Math.Min(1.0, t.NextU + stepU);
                    }
                    else
                    {
                        if (t.NextU <= 0.001) t.ReachedFarEnd = true;
                        else t.NextU = System.Math.Max(0.0, t.NextU - stepU);
                    }
                    t.Idle = 0; t.BestDist = double.MaxValue;
                }
                if (t.ReachedFarEnd) wp = t.Goal;
            }
            else wp = t.Goal;

            double dx = wp.X - me.X, dy = wp.Y - me.Y, dz = wp.Z - me.Z;
            double flat = System.Math.Sqrt(dx * dx + dz * dz);
            if (t.ReachedFarEnd && flat < System.Math.Max(0.45, t.Near) && System.Math.Abs(dy) < 1.8)
            {
                End(w, t.Done);
                return;
            }

            t.Idle += dt;
            if (flat < t.BestDist - 0.1) { t.BestDist = flat; t.Idle = 0; }
            if (t.Idle > 4.0) { End(w, t.Stuck); return; }

            var walk = e.MountedOn?.Controls ?? e.Controls;
            if (walk == null) return;
            float all = GlobalConstants.OverallSpeedMultiplier;
            float most = t.Turn * dt * all * t.Speed;
            float off = flat > 1e-3 ? GameMath.AngleRadDistance(e.Pos.Yaw, (float)System.Math.Atan2(dx, dz)) : 0;
            e.Pos.Yaw = (e.Pos.Yaw + GameMath.Clamp(off, -most, most)) % GameMath.TWOPI;
            double slow = t.ReachedFarEnd && flat < 0.6 ? System.Math.Max(0.35, flat * 1.6) : 1.0;
            double v = System.Math.Max(0.004, t.Speed * slow) * all / System.Math.Max(1.0, System.Math.Abs(off) * 2.5);
            walk.WalkVector.Set(System.Math.Sin(e.Pos.Yaw) * v, 0, System.Math.Cos(e.Pos.Yaw) * v);
        }
    }
}
