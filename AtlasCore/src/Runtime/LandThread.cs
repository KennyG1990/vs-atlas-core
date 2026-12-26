using HarmonyLib;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Whoever flies fast has land loading all the time, and nearly always one piece at the edge of view waits for its neighbours. As long as any piece waits, the game's loading thread goes round without a pause,
    /// a million times a second, and every round leaves a little rubbish behind: some 400 MB a second. The runtime has to stop the game again and again to sweep it up, and the picture stutters.
    /// Here the thread rests for a moment whenever a round got nothing done. While there is something to do it runs as fast as ever.
    /// </summary>
    internal static class LandThread
    {
        /// <summary>For tests: as if this were not here.</summary>
        internal static bool Off;
        static volatile bool worked;

        public static void Install(Harmony harmony)
        {
            var land = AccessTools.TypeByName("Vintagestory.Server.ServerSystemSupplyChunks"); if (land == null) return;
            var asks = AccessTools.Method(land, "GetUpdateInterval"); var tries = AccessTools.Method(land, "tryLoadOrGenerateChunkColumnsInQueue"); if (asks == null || tries == null || tries.ReturnType != typeof(bool) || asks.ReturnType != typeof(int)) return;          // another version of the game: leave it alone
            harmony.Patch(tries, postfix: new HarmonyMethod(typeof(LandThread), nameof(Tried))); harmony.Patch(asks, postfix: new HarmonyMethod(typeof(LandThread), nameof(Asked)));
        }

        static void Tried(bool __result) { if (__result) worked = true; }
        /// <summary>Less than nothing means: again at once. Nothing means: again after a thousandth of a second.</summary>
        static void Asked(ref int __result) { if (__result >= 0 || Off) return; if (worked) worked = false; else __result = 0; }
    }
}
