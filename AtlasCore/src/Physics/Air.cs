using System;

namespace AtlasCore.Physics
{
    /// <summary>What the air of a place has that a standard dry day has not: how many pascals more there are at sea level, and how many of them are water vapour. Nothing of both is the standard day.</summary>
    internal readonly record struct AirHere(double Over, double Vapour)
    {
        /// <summary>The air follows within seconds. A step in it would give a balloon a jerk.</summary>
        public AirHere Towards(AirHere next, double dt) { if (this == next) return this; double k = System.Math.Min(1, dt / 4); return new(Over + (next.Over - Over) * k, Vapour + (next.Vapour - Vapour) * k); }
    }

    /// <summary>
    /// The air and water every body moves through. Real formulas and real numbers: one air for lift, drag, propellers, sails, wind and whatever falls. A cubic metre of hot air lifts about 0.3 kg, so balloons have
    /// to be as big as real ones and ships as light. The one thing drawn together is height: a world is only a few hundred blocks high (see <see cref="Metres"/>).
    /// </summary>
    public static class Air
    {
        public const double Gravity = 9.81;
        public const double Water = 1000.0;                 // kg per block
        /// <summary>What the game calls a wind of 1, in blocks a second: a near gale, which breaks twigs off trees.</summary>
        public const double StiffWind = 15.0;
        /// <summary>
        /// Whoever moves a balloon moves the air in it as well, and pushes some of the air around it out of the way: about half of what a ball of that size holds. In kilograms for each block of the bag, warm air inside included.
        /// It weighs nothing, since the air around carries it, but it takes just as long to get going as any other load.
        /// </summary>
        public const double Along = 1.0 + .5 * 1.2;
        /// <summary>One block up thins the air as much as this many metres do. A world is only a few hundred blocks high, and in real metres nobody would ever notice. So a mountain takes a fifth of the lift, and a heavy ship has a height it does not get over.</summary>
        public const double Metres = 25.0;
        internal const double SeaPressure = 101325.0;
        const double GasConstant = 287.05, HeatCapacity = 1005.0;

        /// <summary>Density in kg per cubic metre of air at this temperature and this many blocks above the sea, on a standard dry day.</summary>
        public static double Density(double celsius, double aboveSea) => Density(celsius, aboveSea, default);
        /// <summary>The same in the air of this place. Water vapour is lighter than the air it takes the place of, so damp air lifts less.</summary>
        internal static double Density(double celsius, double aboveSea, AirHere here) =>
            ((SeaPressure + here.Over) * System.Math.Exp(-aboveSea * Metres / 8400.0) - .378 * here.Vapour) / (GasConstant * (celsius + 273.15));

        /// <summary>What a cubic metre of hot air lifts: the cold air it pushes aside, minus the hot air itself (Archimedes).</summary>
        public static double LiftPerCube(double hot, double cold, double aboveSea) => LiftPerCube(hot, cold, aboveSea, default);
        internal static double LiftPerCube(double hot, double cold, double aboveSea, AirHere here) =>
            System.Math.Max(0.0, Density(cold, aboveSea, here) - Density(hot, aboveSea, here));

        /// <summary>Joules that warm this much air by one degree.</summary>
        public static double HeatPerDegree(double volume, double celsius, double aboveSea) => HeatPerDegree(volume, celsius, aboveSea, default);
        internal static double HeatPerDegree(double volume, double celsius, double aboveSea, AirHere here) =>
            volume * Density(celsius, aboveSea, here) * HeatCapacity;

        /// <summary>It gets this much colder with every block up, in the game as in the real world: 6.3 degrees in a thousand metres.</summary>
        public const double Cooler = .158;
        /// <summary>How many blocks higher (or lower) a balloon at its hottest can just carry the ship, when it lifts so many times the weight here and it is so warm outside. With its height and the world's, the warm layer at the top of the world counts as well. Warmer is how many degrees above the air around the burners can keep it.</summary>
        public static double Climbs(double spare, double outside, double hottest = 120, double y = 0, double worldHeight = 1e6, double warmer = 1e6)
        {
            double here = LiftPerCube(hottest, outside, 0); if (here <= 0 || spare <= 0) return 0; double low = -400, high = 1200;
            for (int i = 0; i < 40; i++) { double mid = (low + high) / 2, there = Outside(outside - Cooler * mid, y + mid, worldHeight); if (LiftPerCube(System.Math.Min(hottest, there + warmer), there, mid) * spare > here) low = mid; else high = mid; } return low;
        }

        /// <summary>Warm air lies over the top of the world like the inversion layers that stop real balloons and smoke: up there hot air no longer lifts.</summary>
        public static double Outside(double climate, double y, double worldHeight) =>
            climate + 110.0 * System.Math.Clamp((y - (worldHeight - 56.0)) / 32.0, 0.0, 1.0);
    }
}
