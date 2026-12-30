using System;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Api
{
    /// <summary>
    /// The air of a place, for a mod that knows the weather. Atlas Core works out density, lift and drag from it. All types belong to .NET and to the game, so a mod can set this without a reference to Atlas Core:
    /// <c>api.ModLoader.GetModSystem("AtlasCore.AtlasPhysicsModSystem")?.GetType().Assembly.GetType("AtlasCore.Api.AtlasAir")?.GetField("Local")?.SetValue(null, mine)</c>.
    /// </summary>
    public static class AtlasAir
    {
        /// <summary>
        /// The pressure at sea level and the pressure of the water vapour at this place, both in pascals. Not set: a standard dry day, 101,325 and 0. That it gets thinner with height is worked out here and not to be counted in.
        /// Asked on the main thread of each side, once a second for each body, cloth and bridge that is awake, and once for each shot. The world says which side asks: in single player both run in one process.
        /// Taken are 85,000 to 110,000 and 0 to 6,000, and what lies outside is cut to that. Whoever sets it clears it again when the world is left.
        /// </summary>
        public static System.Func<IWorldAccessor, Vec3d, (double SeaPressure, double Vapour)> Local;

        static bool told;
        internal static AirHere At(IWorldAccessor world, Vec3d at)
        {
            var ask = Local; if (ask == null) return default;
            try
            {
                var (sea, vapour) = ask(world, at.Clone());
                if (double.IsFinite(sea) && double.IsFinite(vapour)) return new AirHere(System.Math.Clamp(sea, 85000, 110000) - Air.SeaPressure, System.Math.Clamp(vapour, 0, 6000));
                Say(world, "it gave no number");
            }
            catch (Exception e) { Say(world, e.ToString()); }
            return default;
        }
        /// <summary>
        /// The wind that makes the waves at a place, to the east and to the south in metres a second. A mod that knows the weather says what blows over open water there, as <c>api.ObjectCache["weatherwerks.openwind"]</c>,
        /// a System.Func of x, z and a list of two to fill in. Without it the wind of the game counts, above roofs and hills, so that nobody indoors calms the sea.
        /// </summary>
        internal static void SeaWind(ICoreAPI api, Vec3d at, double[] into)
        {
            if (api.ObjectCache is { } cache && cache.TryGetValue("weatherwerks.openwind", out object found) && found is System.Func<double, double, double[], bool> open)
                try
                {
                    into[0] = into[1] = 0; if (open(at.X, at.Z, into) && double.IsFinite(into[0]) && double.IsFinite(into[1])) return;
                    Mute(api, "it gave no number");
                }
                catch (Exception e) { Mute(api, e.ToString()); }
            var ba = api.World.BlockAccessor; double sky = System.Math.Min(ba.MapSizeY - 2, System.Math.Max(at.Y, ba.GetRainMapHeightAt((int)System.Math.Floor(at.X), (int)System.Math.Floor(at.Z)) + 2));
            var w = ba.GetWindSpeedAt(new Vec3d(at.X, sky, at.Z)); into[0] = w.X * Air.StiffWind; into[1] = w.Z * Air.StiffWind;
        }
        static bool muted;
        static void Mute(ICoreAPI api, string why) { if (muted) return; muted = true; api.Logger?.Warning("[atlasphysics] The wind over open water could not be asked, so the waves follow the wind of the game: {0}", why); }

        static void Say(IWorldAccessor world, string why) { if (told) return; told = true; world?.Logger?.Warning("[atlasphysics] The air of this place could not be asked, so it is a standard dry day there: {0}", why); }
    }
}
