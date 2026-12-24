using System;

namespace AtlasCore.Physics
{
    /// <summary>
    /// The air and water every body moves through. Real formulas and real numbers with one deliberate exception:
    /// <see cref="Thickness"/>. A cubic metre of real hot air lifts about 0.3 kg, so a real balloon for a small wooden
    /// ship would be 60 blocks across. Here air pushes 250 times harder, in everything it does: lift, drag, propellers, sails and rudders alike.
    /// </summary>
    public static class Air
    {
        public const double Gravity = 9.81;
        public const double Water = 1000.0;                 // kg per block
        public const double Thickness = 250.0;
        const double GasConstant = 287.05, SeaPressure = 101325.0, HeatCapacity = 1005.0;

        /// <summary>Real density in kg per cubic metre of air at this temperature and height above the sea.</summary>
        public static double RealDensity(double celsius, double aboveSea) =>
            SeaPressure * System.Math.Exp(-aboveSea / 8400.0) / (GasConstant * (celsius + 273.15));

        /// <summary>Density as far as pushing and lifting goes.</summary>
        public static double Density(double celsius, double aboveSea) => Thickness * RealDensity(celsius, aboveSea);

        /// <summary>What a cubic metre of hot air lifts: the cold air it pushes aside, minus the hot air itself (Archimedes).</summary>
        public static double LiftPerCube(double hot, double cold, double aboveSea) =>
            System.Math.Max(0.0, Density(cold, aboveSea) - Density(hot, aboveSea));

        /// <summary>Joules that warm this much air by one degree, for real air.</summary>
        public static double HeatPerDegree(double volume, double celsius, double aboveSea) =>
            volume * RealDensity(celsius, aboveSea) * HeatCapacity;

        /// <summary>Warm air lies over the top of the world like the inversion layers that stop real balloons and smoke: up there hot air no longer lifts.</summary>
        public static double Outside(double climate, double y, double worldHeight) =>
            climate + 110.0 * System.Math.Clamp((y - (worldHeight - 56.0)) / 32.0, 0.0, 1.0);
    }
}
