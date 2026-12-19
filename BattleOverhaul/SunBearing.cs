using System;
using HarmonyLib;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>The sun's path turned to a random compass bearing each generated battle (EnvironmentController.sunsetBearing:
    /// where it sets; it rises opposite). The game places sun and moon in SetTimeCycleFraction, so the last time it set is
    /// applied again after the change, and reflections are rebaked.</summary>
    internal static class SunBearing
    {
        public static string Report = "";
        private static float lastFraction = -1f;

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.EnvironmentController), nameof(Sprocket.EnvironmentController.SetTimeCycleFraction)),
                prefix: new HarmonyMethod(typeof(SunBearing), nameof(Remember)));
        }

        private static void Remember(float value) => lastFraction = value;

        public static void Apply(int seed)
        {
            Report = "sun: no environment controller";
            if (!Plugin.RandomSun.Value) { Report = "sun: as the map has it"; return; }
            var rng = new System.Random(seed * 7919 + 17);
            float bearing = (float)(rng.NextDouble() * 360.0);
            foreach (var ec in UnityEngine.Object.FindObjectsByType<Sprocket.EnvironmentController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (ec == null) continue;
                float was = ec.sunsetBearing;
                ec.sunsetBearing = bearing;
                if (lastFraction >= 0f) { ec.SetTimeCycleFraction(lastFraction); try { ec.RebakeReflections(); } catch { } }
                Report = $"sun sets at bearing {bearing:0}° (map's {was:0}°; time {lastFraction:0.00})";
            }
        }
    }
}
