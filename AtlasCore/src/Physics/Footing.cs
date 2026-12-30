using System;
using System.Collections.Generic;

namespace AtlasCore.Physics
{
    /// <summary>
    /// What a body presses down with, and on what. Measured in the contacts themselves: there everything is in it already that stands on it, hangs on it or is joined to it, and what water, gas or a rope bears is not.
    /// While the body sleeps it stays as it was.
    /// </summary>
    internal sealed class Footing
    {
        /// <summary>How long it is averaged over, in seconds.</summary>
        const double Over = .25;
        double land, all, taken; List<(Guid On, double Push)> others;       // this step, in newton seconds
        double overLand, overAll, overTaken; Dictionary<Guid, double> on;    // averaged, in kilograms
        double age;

        /// <summary>It presses down on the land with so many newton seconds.</summary>
        public void OnLand(double push) { land += push; all += push; }
        /// <summary>On the deck of a bridge, which is no ground.</summary>
        public void OnDeck(double push) => all += push;
        public void On(SubGridBody other, double push) { all += push; (others ??= new()).Add((other.Id, push)); }
        /// <summary>Somebody else has pressed down on it, and it has felt that.</summary>
        public void Bears(double push) => taken += push;

        public void Step(double dt)
        {
            if (!(dt > 0)) return;
            double share = System.Math.Max(System.Math.Min(1, dt / Over), dt / (age + dt)), kg = share / (dt * Air.Gravity); age += dt;
            overLand += land * kg - overLand * share; overAll += all * kg - overAll * share; overTaken += taken * kg - overTaken * share;
            if (on != null) foreach (var id in on.Keys) if ((on[id] -= on[id] * share) < .01) on.Remove(id);
            if (others != null) { foreach (var (id, push) in others) { on ??= new(); on.TryGetValue(id, out double had); on[id] = had + push * kg; } others.Clear(); }
            land = all = taken = 0;
        }

        /// <summary>What others press on it, in kilograms.</summary>
        public double Borne => overTaken;
        /// <summary>It has been awake since it came into the world, so it is known what it stands on.</summary>
        public bool Known => age > 0;

        /// <summary>Kilograms that a body passes on to the ground, with everything that lies on it.</summary>
        public static double OnGround(SubGridBody body, ICollection<SubGridBody> bodies, System.Func<SubGridBody, double> aboard)
        {
            if (body.Axle != null) return 0;
            var f = body.Footing; double share = body.IsAnchored || !f.Known ? 1 : f.overAll > 1 ? System.Math.Clamp(f.overLand / f.overAll, 0, 1) : 0;
            return share <= 0 ? 0 : share * Down(body, bodies, aboard, new());
        }

        /// <summary>Its own weight as far as nothing else bears it, and the share of everybody who stands on it. What they press with is asked of them, because somebody who has fallen asleep on it does not press any more.</summary>
        static double Down(SubGridBody body, ICollection<SubGridBody> bodies, System.Func<SubGridBody, double> aboard, HashSet<Guid> below)
        {
            var f = body.Footing; double kg;
            if (body.IsAnchored || !f.Known) { kg = body.Mass + aboard(body); foreach (var b in body.Map.Basins) kg += b.Water * Air.Water; } else kg = System.Math.Max(0, f.overAll - f.overTaken);
            if (!below.Add(body.Id)) return kg;
            foreach (var o in bodies)
                if (!o.IsAnchored && o.Axle == null && o.Footing is { on: { } its, overAll: > 1 } g && its.TryGetValue(body.Id, out double push) && !below.Contains(o.Id)) kg += Down(o, bodies, aboard, below) * System.Math.Min(1, push / g.overAll);
            below.Remove(body.Id);
            return kg;
        }
    }
}
