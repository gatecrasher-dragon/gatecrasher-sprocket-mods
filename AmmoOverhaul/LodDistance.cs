using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.Optimizations;

namespace AmmoOverhaul
{
    /// <summary>
    /// Vehicles keep their detailed model further away: each vehicle's LOD controller switches level where the vehicle's
    /// screen height falls below transitionScreenHeights[i]; those heights are divided by the "LOD distance" setting.
    /// Done once, on the first update of any vehicle (the heights are one table for every vehicle).
    /// </summary>
    internal static class LodDistance
    {
        internal static ConfigEntry<float> Scale;
        private static readonly HashSet<IntPtr> scaled = new();
        private static bool done;

        internal static void Bind(ConfigFile cfg) =>
            Scale = cfg.Bind("Graphics", "Vehicle LOD distance", 1.4f, "");

        [HarmonyPatch(typeof(VehicleLODController), nameof(VehicleLODController.Update))]
        private static class UpdatePatch
        {
            private static void Prefix(VehicleLODController __instance)
            {
                try
                {
                    if (done) return;
                    done = true;
                    float k = Scale?.Value ?? 1f;
                    var h = VehicleLODController.transitionScreenHeights;
                    if (h == null || k <= 0f || Math.Abs(k - 1f) < 1e-3f || !scaled.Add(h.Pointer)) return;
                    var before = new List<string>();
                    for (int i = 0; i < h.Length; i++) { before.Add($"{h[i]:0.###}"); h[i] = h[i] / k; }
                    Plugin.Verb($"LOD distance x{k}: screen heights {string.Join(", ", before)} scaled.");
                }
                catch (Exception e) { Plugin.Verb($"LOD distance failed: {e.Message}"); }
            }
        }
    }
}
