using System;
using HarmonyLib;
using Sprocket.Vehicles.Fires;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Automatic fire extinguishers: when the vehicle's fire starts, one working, unspent extinguisher part puts it out
    /// at once and is spent. It needs electrical power. The game has one fire per vehicle, so a part covers the whole
    /// vehicle; with none left (or no power) the crew's vanilla extinguish key is all there is.
    /// </summary>
    internal static class Extinguishers
    {
        private static void After(FireControlVehicleModule module)
        {
            try
            {
                if (module == null || !module.OnFire) return;
                var go = module.receiver?.GameObject;
                var v = Api.Find(go);
                if (v == null || !Power.Has(v)) return;
                foreach (var m in v.OfKind(ModuleKind.Extinguisher))
                {
                    if (m.Spent || m.Fraction <= 0f) continue;
                    m.Spent = true;
                    module.fireControl?.Extinguish();
                    Plugin.Verb($"Fire extinguisher: fire put out on {v.Root?.name}.");
                    if (v == Repair.PlayerVehicle()) Repair.Say("Fire extinguished.");
                    return;
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Fire extinguisher failed: {e.Message}"); }
        }

        [HarmonyPatch(typeof(FireControlVehicleModule), nameof(FireControlVehicleModule.StartFire))]
        internal static class StartPatch { private static void Postfix(FireControlVehicleModule __instance) => After(__instance); }

        [HarmonyPatch(typeof(FireControlVehicleModule), nameof(FireControlVehicleModule.OnFireSourceFireStarted))]
        internal static class SourcePatch { private static void Postfix(FireControlVehicleModule __instance) => After(__instance); }
    }
}
