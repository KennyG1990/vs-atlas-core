using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// What a body presses down with, and on what. Measured in the contacts themselves: there everything is in it already that stands on it, hangs on it or is joined to it, and what water, gas or a rope bears is not.
    /// While the body sleeps it stays as it was, and it presses on.
    /// </summary>
    internal sealed class Footing
    {
        /// <summary>How long it is averaged over, in seconds.</summary>
        const double Over = .25;
        /// <summary>It stands on nothing.</summary>
        public const int Far = 1000;
        double land, all, taken; List<(Guid On, double Push, V3 At)> others;            // this step, in newton seconds
        double overLand, overAll, overTaken; Dictionary<Guid, (double Kg, V3 At)> on;    // averaged, in kilograms. The place is in the directions of the other, times the kilograms
        double age;
        /// <summary>How many bodies are between it and the ground: nought on the land, one on somebody who stands there. Two bodies that only hold on to each other never get a small number.</summary>
        public int Level = Far;
        /// <summary>Water, gas or a rope holds it, and nothing below it. Whoever stands on something aboard stands on something firm, and it feels itself what lies on it.</summary>
        public bool Afloat;
        /// <summary>It has lain on that one lately.</summary>
        public bool LiesOn(Guid other) => on != null && on.ContainsKey(other);

        /// <summary>It presses down on the land with so many newton seconds.</summary>
        public void OnLand(double push) { land += push; all += push; }
        /// <summary>On the deck of a bridge, which is no ground.</summary>
        public void OnDeck(double push) => all += push;
        /// <param name="from">Where, counted from the middle of the other one.</param>
        public void On(SubGridBody other, double push, V3 from = default) { all += push; (others ??= new()).Add((other.Id, push, other.Turn.In(from) + Rope.Of(other.LocalCenterOfMass))); }
        /// <summary>Somebody else has pressed down on it, and it has felt that.</summary>
        public void Bears(double push) => taken += push;

        public void Step(double dt)
        {
            if (!(dt > 0)) return;
            double share = System.Math.Max(System.Math.Min(1, dt / Over), dt / (age + dt)), kg = share / (dt * Air.Gravity); age += dt;
            overLand += land * kg - overLand * share; overAll += all * kg - overAll * share; overTaken += taken * kg - overTaken * share;
            if (on != null) foreach (var (id, had) in on) if (had.Kg * (1 - share) < .01) on.Remove(id); else on[id] = (had.Kg * (1 - share), had.At * (1 - share));
            if (others != null) { foreach (var (id, push, where) in others) { on ??= new(); on.TryGetValue(id, out var had); on[id] = (had.Kg + push * kg, had.At + where * (push * kg)); } others.Clear(); }
            land = all = taken = 0;
        }

        /// <summary>For what is held otherwise, at anchor or on an axle. Nothing is counted there, and afterwards it begins anew.</summary>
        public void Clear() { others?.Clear(); (on, seats, under) = (null, null, null); land = all = taken = overLand = overAll = overTaken = age = 0; Level = Far; Afloat = false; }

        /// <summary>From the ground up: whoever lies on somebody comes after them, and meets them with the speed that they really have, not with what has just pulled at them.</summary>
        public static void FromBelow(List<SubGridBody> all, List<SubGridBody> into)
        {
            // Who stands on nothing comes last. When the ground goes, everybody above learns of it in the same step, one after the other.
            into.Clear(); foreach (var b in all) if (b.Footing.Level == 0) into.Add(b); int low = into.Count;
            foreach (var b in all) if (b.Footing.Level is > 0 and < Far) into.Add(b); if (into.Count - low > 1) into.Sort(low, into.Count - low, Lower);
            if (into.Count < all.Count) foreach (var b in all) if (b.Footing.Level >= Far) into.Add(b);
        }
        static readonly IComparer<SubGridBody> Lower = Comparer<SubGridBody>.Create((a, b) => a.Footing.Level.CompareTo(b.Footing.Level));

        // ------------------------------------------------------------ Asleep

        List<(Guid On, Vec3d Seat)> seats; List<(BlockPos At, int Id)> under; readonly V3[] ends = new V3[4]; bool stands;

        /// <summary>It stands on the land here. The four of these places that are farthest apart are kept.</summary>
        public void Stands(V3 p)
        {
            if (!stands) { ends[0] = ends[1] = ends[2] = ends[3] = p; stands = true; return; }
            if (p.X + p.Z < ends[0].X + ends[0].Z) ends[0] = p; if (p.X + p.Z > ends[1].X + ends[1].Z) ends[1] = p; if (p.X - p.Z < ends[2].X - ends[2].Z) ends[2] = p; if (p.X - p.Z > ends[3].X - ends[3].Z) ends[3] = p;
        }
        /// <summary>A new step: where it stood in the last one does not count any more.</summary>
        public void Lift() => stands = false;

        /// <summary>It falls asleep. It keeps in mind how it lies on others, and which blocks are at its feet.</summary>
        public void Rest(SubGridBody body, IReadOnlyDictionary<Guid, SubGridBody> bodies, IBlockAccessor ba)
        {
            (seats, under) = (null, null); bears = -1;
            if (on != null) foreach (var id in on.Keys) if (bodies.TryGetValue(id, out var o)) (seats ??= new()).Add((id, o.WorldToLocal(body.Position)));
            // A little inwards from its corners. They often lie just between two blocks.
            if (stands && ba != null) foreach (var end in ends) for (int k = 0; k < 2; k++)
            {
                var p = new V3(end.X + .1 * System.Math.Sign(body.Position.X - end.X), end.Y, end.Z + .1 * System.Math.Sign(body.Position.Z - end.Z)); var cell = new BlockPos((int)System.Math.Floor(p.X), (int)System.Math.Floor(p.Y + (k == 0 ? -.06 : .06)), (int)System.Math.Floor(p.Z), 0); if (under?.Exists(u => u.At.Equals(cell)) == true || ba.GetChunkAtBlockPos(cell) == null) continue;
                (under ??= new()).Add((cell, ba.GetBlock(cell, BlockLayersAccess.MostSolid)?.Id ?? 0));
            }
        }

        /// <summary>The blocks at its feet are still the ones it fell asleep on. What is not loaded has not changed.</summary>
        public bool Same(IBlockAccessor ba)
        {
            if (under != null) foreach (var (cell, id) in under) if (ba.GetChunkAtBlockPos(cell) != null && (ba.GetBlock(cell, BlockLayersAccess.MostSolid)?.Id ?? 0) != id) return false;
            return true;
        }

        int bears = -1, now;
        /// <summary>Wakes who has fallen asleep with somebody on top who is gone now: it would go on pressing with their weight, too.</summary>
        public static void Relieve(List<SubGridBody> all, Dictionary<Guid, SubGridBody> known)
        {
            known.Clear(); foreach (var b in all) { known[b.Id] = b; b.Footing.now = 0; }
            foreach (var b in all) if (b.Footing.on is { } its) foreach (var id in its.Keys) if (known.TryGetValue(id, out var o)) o.Footing.now++;
            foreach (var b in all) if (b.IsSleeping && b.Footing.seats != null) { if (b.Footing.bears < 0) b.Footing.bears = b.Footing.now; else if (b.Footing.now < b.Footing.bears) b.Wake(); }
        }

        /// <summary>Asleep it presses on whatever it lies on, as long as that is awake. False when that has gone, or has moved away under it: then it is time to wake.</summary>
        /// <param name="paused">Who is left alone in this step. Nobody presses on them, or it would pile up until they go on.</param>
        public bool Lies(SubGridBody body, IReadOnlyDictionary<Guid, SubGridBody> bodies, double dt, HashSet<Guid> paused = null)
        {
            if (seats == null) return true;
            foreach (var (id, seat) in seats)
            {
                if (!bodies.TryGetValue(id, out var o) || o.WorldToLocal(body.Position).DistanceTo(seat) > .01) return false;
                if (o.IsSleeping || paused != null && paused.Contains(id) || o.IsAnchored || o.Axle != null || !on.TryGetValue(id, out var its) || !(its.Kg > 0)) continue;
                double push = its.Kg * Air.Gravity * dt; var at = o.Turn.Out(its.At * (1 / its.Kg) - Rope.Of(o.LocalCenterOfMass)); o.Footing.Bears(push);
                // Springs feel a push like any other, there is no ground that would have to know of it first.
                if (o.Sprung) { o.LinearVelocity = o.LinearVelocity + new Vec3d(0, -push / o.Moves, 0); o.AngularVelocity = o.AngularVelocity + o.Spin(Rope.Of(at.Cross(new V3(0, -push, 0)))); } else o.Press(new V3(0, -push, 0), at);
            }
            return true;
        }

        // ------------------------------------------------------------ Asked

        /// <summary>What others press on it, in kilograms.</summary>
        public double Borne => overTaken;
        /// <summary>It has been awake since it came into the world, so it is known what it stands on.</summary>
        public bool Known => age > 0;

        /// <summary>Kilograms that a body passes on to the ground, with everything that lies on it.</summary>
        public static double OnGround(SubGridBody body, ICollection<SubGridBody> bodies, System.Func<SubGridBody, double> aboard)
        {
            if (body.Axle != null) return 0;
            var f = body.Footing; double share = body.IsAnchored || !f.Known ? 1 : f.overAll > 1 ? System.Math.Clamp(f.overLand / f.overAll, 0, 1) : 0; if (share <= 0) return 0;
            Dictionary<Guid, List<(SubGridBody, double)>> above = null;
            foreach (var o in bodies) if (o.Footing is { on: { } its, overAll: > 1 } g && !o.IsAnchored && o.Axle == null) foreach (var (id, p) in its) { above ??= new(); if (!above.TryGetValue(id, out var there)) above[id] = there = new(); there.Add((o, System.Math.Min(1, p.Kg / g.overAll))); }
            return share * Down(body, above, aboard, new());
        }

        /// <summary>Its own weight as far as nothing else bears it, and the share of everybody who stands on it. Everybody is worked out once, however many ways lead down from them.</summary>
        static double Down(SubGridBody body, Dictionary<Guid, List<(SubGridBody, double)>> above, System.Func<SubGridBody, double> aboard, Dictionary<Guid, double> known)
        {
            if (known.TryGetValue(body.Id, out double kg)) return double.IsNaN(kg) ? 0 : kg;
            var f = body.Footing; known[body.Id] = double.NaN;            // nobody stands on themselves
            if (body.IsAnchored || !f.Known) { kg = body.Mass + aboard(body); foreach (var b in body.Map.Basins) kg += b.Water * Air.Water; } else kg = System.Math.Max(0, f.overAll - f.overTaken);
            if (above != null && above.TryGetValue(body.Id, out var there)) foreach (var (o, part) in there) kg += Down(o, above, aboard, known) * part;
            return known[body.Id] = kg;
        }
    }
}
