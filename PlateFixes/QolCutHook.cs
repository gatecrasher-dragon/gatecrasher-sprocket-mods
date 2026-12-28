using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using BepInEx.Configuration;
using HarmonyLib;

namespace PlateFixes
{
    /// <summary>
    /// Quality of Life's boolean cuts (hole, pocket, keep inside) all go through SprocketQoL.MeshCut.Cut(meshData, ...),
    /// which rewrites the mesh JSON in place. This runs CutCleanup on that result before Quality of Life applies it, so
    /// its buttons, trial, undo and backups work as before, on the cleaned mesh. A managed method of another plugin:
    /// found by name, so an update of theirs can unhook it (logged once at start).
    /// </summary>
    internal static class QolCutHook
    {
        internal const string QolGuid = "local.sprocket.qol";
        private static ConfigEntry<bool> enabled;
        private static ConfigEntry<float> weldMm;

        internal static void Bind(ConfigFile cfg)
        {
            enabled = cfg.Bind("Fixes", "Cut clean-up", true, "Merges doubled points and removes sliver faces left by Quality of Life's cuts.");
            weldMm = cfg.Bind("Fixes", "Cut clean-up weld distance (mm)", 1.5f, "A new point this close to another point is merged into it.");
        }

        internal static void Patch(Harmony harmony)
        {
            try
            {
                var type = AccessTools.TypeByName("SprocketQoL.MeshCut");
                if (type == null) { Plugin.Logger.LogInfo("Cut clean-up: Quality of Life is not installed."); return; }
                var cut = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == "Cut" && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(JsonObject));
                if (cut == null) { Plugin.Logger.LogWarning("Cut clean-up: Quality of Life's cut was not found (its version changed?); cuts are not cleaned."); return; }
                harmony.Patch(cut, prefix: new HarmonyMethod(typeof(QolCutHook), nameof(Prefix)), postfix: new HarmonyMethod(typeof(QolCutHook), nameof(Postfix)));
                Plugin.Logger.LogInfo("Cut clean-up: attached to Quality of Life's cut.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cut clean-up could not attach: {e.Message}"); }
        }

        private static void Prefix(JsonObject __0, out HashSet<(float, float, float)> __state)
        {
            __state = null;
            try { if (enabled.Value) __state = CutCleanup.Positions(__0); }
            catch (Exception e) { Plugin.Logger.LogError($"Cut clean-up (before the cut) failed: {e.Message}"); }
        }

        private static void Postfix(JsonObject __0, HashSet<(float, float, float)> __state)
        {
            try
            {
                if (!enabled.Value || __state == null || __0 == null) return;
                var r = CutCleanup.Clean(__0, __state, weldMm.Value * 0.001);
                if (r.Any)
                    Plugin.Logger.LogInfo($"Cut clean-up: merged {r.Welded} doubled point(s), removed {r.Faces} sliver face(s)" +
                        (r.Corners > 0 ? $", {r.Corners} face(s) lost a doubled corner" : "") + (r.Rivets > 0 ? $", {r.Rivets} rivet(s) removed" : "") + ".");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cut clean-up failed (the cut is left as Quality of Life made it): {e}"); }
        }
    }
}
