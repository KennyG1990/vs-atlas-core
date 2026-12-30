using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Whoever is struck by something heavy and fast gets hurt: under a load that comes down, a drawbridge whose chain is cut, the bow of a ship. Only the speed counts at which the thing itself comes
    /// at them, and how heavy it is next to them. Let down slowly on a brake it hurts nobody, and nobody is hurt by what they stand on, or by what rides along beside them. Nor is an animal in harness by the
    /// sled or the cart that its own rope is tied to: when it misses a step, that runs up on it.
    /// </summary>
    static class Blows
    {
        /// <summary>At this many blocks a second nothing happens yet. That is a fall of half a block.</summary>
        internal const double Harmless = 3;
        /// <summary>Health lost for every block a second above it. A stone from two blocks up takes about half of what a healthy person has, one from four blocks kills.</summary>
        internal const double Hurts = 2.5;
        /// <summary>The mark that a mod puts on an animal in harness, among its watched attributes.</summary>
        internal const string Harnessed = "atlasHarnessed";
        static readonly Dictionary<long, double> struck = new();
        static readonly Dictionary<long, (Guid On, double At)> rode = new();

        internal static double Damage(double speed, double kg, double weight) => System.Math.Max(0, speed * kg / (kg + weight) - Harmless) * Hurts;

        /// <summary>Who is around every fast body in this tick. Asked for once, however many steps the tick has.</summary>
        static readonly Dictionary<Guid, List<Entity>> around = new();
        static readonly Stack<List<Entity>> spare = new();

        /// <summary>A new tick begins.</summary>
        internal static void Begin()
        {
            foreach (var l in around.Values) { l.Clear(); if (spare.Count < 64) spare.Push(l); }
            around.Clear();
        }

        /// <param name="ahead">How long the steps take that this tick still has to go.</param>
        internal static void Deal(SideRegistry reg, ICoreServerAPI api, double now, double dt, double ahead, IEnumerable<KeyValuePair<long, Guid>> aboard)
        {
            foreach (var (id, on) in aboard) rode[id] = (on, now);
            if (rode.Count > 0) foreach (var id in rode.Where(r => now - r.Value.At > 2).Select(r => r.Key).ToList()) rode.Remove(id);
            if (struck.Count > 0) foreach (var id in struck.Where(r => now - r.Value > 1).Select(r => r.Key).ToList()) struck.Remove(id);
            foreach (var body in reg.Bodies.Values)
            {
                if (body.IsSleeping || body.BlockCount == 0) continue;
                double reach = body.BoundingRadius; if (body.LinearVelocity.Length() + body.AngularVelocity.Length() * reach < Harmless) continue;
                if (!around.TryGetValue(body.Id, out var who))
                {
                    // Everybody it can come to until the tick is over, also when it falls faster and faster.
                    var list = around[body.Id] = who = spare.Count > 0 ? spare.Pop() : new List<Entity>(); float near = (float)(reach + 2 + body.LinearVelocity.Length() * ahead + 5 * ahead * ahead);
                    api.World.GetEntitiesAround(body.Position, near, near, e => { if (e is EntityAgent { Alive: true }) list.Add(e); return false; });
                }
                foreach (var e in who) if (e.Alive && !struck.ContainsKey(e.EntityId) && !(rode.TryGetValue(e.EntityId, out var r) && r.On == body.Id)) Meet(reg, api, body, e, now, dt);
            }
        }

        /// <summary>In harness, and on a rope to this body.</summary>
        static bool Pulls(SideRegistry reg, Entity e, SubGridBody body)
        {
            if (e.WatchedAttributes?.GetBool(Harnessed) != true) return false;
            foreach (var r in reg.Ropes.Values) if (Ties(r.A, r.B) || Ties(r.B, r.A)) return true;
            return false;
            bool Ties(RopeEnd animal, RopeEnd load) => animal.Tie == RopeTie.Entity && animal.EntityId == e.EntityId && load.Tie == RopeTie.Body && load.BodyId == body.Id;
        }

        static void Meet(SideRegistry reg, ICoreServerAPI api, SubGridBody body, Entity e, double now, double dt)
        {
            var box = e.CollisionBox; if (box == null) return; double h = box.Y2 - box.Y1; var p = new Vec3d(e.Pos.X, e.Pos.Y + h / 2, e.Pos.Z);
            // The server moves animals along with their deck once a tick, after all the steps. Until then they are where the deck was, and their own motion says nothing of the ride. Where a player stands on a
            // deck their own game says. Their place in the world is older than that: it is where that game drew them, a tenth of a second behind, and a fast ship is a block further by then.
            SubGridBody deck = null; bool said = false;
            if (BerthPatches.ServerAboard?.Invoke(e.EntityId) is { } told) { if (reg.Bodies.TryGetValue(told.Body, out var under) && under.BlockCount > 0) { (deck, said) = (under, true); p = deck.LocalToWorld(told.Local); p.Y += h / 2; } }
            else if (e is not EntityPlayer && rode.TryGetValue(e.EntityId, out var ride) && ride.At == now && reg.Bodies.TryGetValue(ride.On, out var on) && on.BlockCount > 0) { deck = on; p = deck.LocalToWorld(deck.PrevWorldToLocal(p)); }
            var comes = body.VelocityAt(p); if (comes.Length() < Harmless) return;
            // Somebody who runs along with it is not run over. The game counts in blocks per sixtieth of a second, and lets whoever stands on the ground fall a little, which is none.
            // What it says of a player is their way over the ground, with the ship in it and in jumps when their game is slow. On a deck only the speed of the deck counts, so nobody is hurt by running into cargo there.
            var own = said ? new Vec3d() : e.Pos.Motion.Clone().Mul(60); if (own.Length() > 20) own = new Vec3d(); if (e.OnGround) own.Y = System.Math.Max(0, own.Y); if (deck != null) own += deck.VelocityAt(p); var meets = comes - own;
            double wide = (box.X2 - box.X1) / 2, reach = body.BoundingRadius + h / 2 + wide + meets.Length() * dt; if (p.SquareDistanceTo(body.Position) > reach * reach) return;
            var turn = body.RotationQuat; var c = body.WorldToLocal(p); var way = turn.UnrotateVector(meets) * -dt;                 // how they move past it in one tick, seen from it
            Vec3d x = turn.UnrotateVector(new Vec3d(1, 0, 0)), y = turn.UnrotateVector(new Vec3d(0, 1, 0)), z = turn.UnrotateVector(new Vec3d(0, 0, 1));
            double[] half = { Side(x.X, y.X, z.X), Side(x.Y, y.Y, z.Y), Side(x.Z, y.Z, z.Z) }, at = { c.X, c.Y, c.Z }, go = { way.X, way.Y, way.Z }; double Side(double a, double b, double d) => (System.Math.Abs(a) + System.Math.Abs(d)) * wide + System.Math.Abs(b) * h / 2;
            double first = double.MaxValue; Vec3d face = null;
            CollisionPatches.EachBox(body, Lo(0), Lo(1), Lo(2), Hi(0), Hi(1), Hi(2), b =>
            {
                double[] lo = { b.X1, b.Y1, b.Z1 }, hi = { b.X2, b.Y2, b.Z2 }; double enter = double.MinValue, leave = 1; int axis = 0;
                for (int i = 0; i < 3; i++)
                {
                    double l = lo[i] - half[i] - at[i], u = hi[i] + half[i] - at[i]; if (System.Math.Abs(go[i]) < 1e-9) { if (l > 0 || u < 0) return; continue; }
                    double t0 = System.Math.Min(l / go[i], u / go[i]), t1 = System.Math.Max(l / go[i], u / go[i]); if (t0 > enter) (enter, axis) = (t0, i); leave = System.Math.Min(leave, t1);
                }
                // Long inside it already: then it is not a blow.
                if (enter > leave || enter > 1 || enter < -1.5 || leave < 0 || enter >= first) return;
                first = enter; double s = -System.Math.Sign(go[axis]); face = axis == 0 ? new Vec3d(s, 0, 0) : axis == 1 ? new Vec3d(0, s, 0) : new Vec3d(0, 0, s);
            });
            if (face == null) return;
            var n = turn.RotateVector(face); double yet = System.Math.Max(0, -n.Y) * 9.81 * System.Math.Clamp(first, 0, 1) * dt, speed = System.Math.Min(comes.Dot(n), meets.Dot(n)) + yet, weight = e is EntityPlayer ? 80 : System.Math.Max(5, e.Properties.Weight), harm = Damage(speed, body.Mass, weight); if (harm < .25 || Pulls(reg, e, body)) return;
            if (!Impact.KineticImpacts.CanCrush(api, body, e, out var owner)) return;
            struck[e.EntityId] = now; e.ReceiveDamage(new DamageSource { Source = owner == null ? EnumDamageSource.Block : EnumDamageSource.Player, SourceEntity = owner?.Entity, Type = EnumDamageType.Crushing, SourcePos = p - n }, (float)harm);

            double Lo(int i) => at[i] - half[i] + System.Math.Min(0, go[i]); double Hi(int i) => at[i] + half[i] + System.Math.Max(0, go[i]);
        }
    }
}
