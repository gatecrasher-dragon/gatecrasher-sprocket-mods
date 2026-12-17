using System;
using HarmonyLib;
using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// A Launcher has no breech block. CannonBreech.OnCannonBuild sizes the breech model and its hit box from
    /// the blueprint's cached breech size and puts the loading zone behind the breech's rear face; for the
    /// build the cached size is made a negligible plate, so the model vanishes, the hit box is a sliver and
    /// the loading zone (and its trunnion collider) sits directly behind the launcher. The cached value is
    /// restored afterwards, so nothing else that reads it changes.
    /// </summary>
    [HarmonyPatch(typeof(CannonBreech), nameof(CannonBreech.OnCannonBuild))]
    internal static class LauncherBreechPatch
    {
        private static bool logged;

        private static void Prefix(CannonBreech __instance, CannonBlueprint blueprint, out Vector3? __state)
        {
            __state = null;
            try
            {
                if (blueprint == null || !Launchers.Is(__instance)) return;
                if (blueprint.physicalPropertiesDirty) blueprint.RecalculatePhysicalValues();
                __state = blueprint.breechSize;
                float cal = Math.Max(0.02f, blueprint.Caliber / 1000f);
                blueprint.breechSize = new Vector3(cal * 0.5f, cal * 0.5f, 0.002f);
            }
            catch (Exception e) { LauncherLog.Error($"Launcher breech set-up failed: {e.Message}"); }
        }

        private static void Postfix(CannonBreech __instance, CannonBlueprint blueprint, Vector3? __state)
        {
            if (__state == null) return;
            try
            {
                blueprint.breechSize = __state.Value;
                try { foreach (var r in __instance.GetComponentsInChildren<Renderer>(true)) if (r != null) r.forceRenderingOff = true; } catch { }
                try { LauncherSelect.Update(__instance.GetComponentInParent<Cannon>()); } catch { }
                if (!logged)
                {
                    logged = true;
                    LauncherLog.Verb($"Breech: removed on a Launcher; loading zone {__instance.loadRequiredSpaceSize} centred at {__instance.loadRequiredSpaceCentre}.");
                }
            }
            catch (Exception e) { LauncherLog.Error($"Launcher breech removal failed: {e.Message}"); }
        }
    }
}
