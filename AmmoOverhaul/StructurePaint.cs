using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.PlateStructures.Blueprints;
using Sprocket.Vehicles.PlateStructures;

namespace AmmoOverhaul
{
    /// <summary>
    /// Per structure: whether the vehicle's paint and camo apply to it (on by default, as in the game). Off shows the bare
    /// material everywhere, drawn by MaterialLook through the plate's DPM map with its paint mask cleared. Saved on the
    /// structure blueprint; set from a checkbox in the structure info section (MaterialFactorRow).
    /// </summary>
    internal static class StructurePaint
    {
        internal const string SaveKey = "ammoOverhaulBare";
        private static readonly HashSet<IntPtr> bare = new();
        private static readonly Dictionary<IntPtr, Il2CppSystem.Action<bool>> actions = new();

        internal static bool IsBare(StructureBlueprint bp) => bp != null && bare.Contains(bp.Pointer);

        internal static bool IsBare(PlateStructure plate)
        {
            try { return IsBare(plate?.Blueprint); } catch { return false; }
        }

        internal static void Set(StructureBlueprint bp, PlateStructure plate, bool painted)
        {
            if (bp == null) return;
            if (painted) bare.Remove(bp.Pointer); else bare.Add(bp.Pointer);
            try { bp.MarkModified(); } catch { }
            MaterialLook.Refresh(plate);
            Plugin.Verb($"Structure '{plate?.name}': vehicle paint {(painted ? "on" : "off")}.");
        }

        /// <summary>The checkbox, drawn under the material factors.</summary>
        internal static void Draw(Sprocket.UI.IGUIElementDrawer d, StructureBlueprint bp, PlateStructure plate)
        {
            if (bp == null) return;
            if (!actions.TryGetValue(bp.Pointer, out var a))
            {
                if (actions.Count > 64) actions.Clear();
                var p = bp.Pointer;
                a = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    try { Set(new StructureBlueprint(p), plate, v); }
                    catch (Exception e) { Plugin.Logger.LogError($"Vehicle paint toggle failed: {e.Message}"); }
                }));
                actions[p] = a;
            }
            d.ToggleField("Vehicle paint", !IsBare(bp), a, "");
        }

        [HarmonyPatch(typeof(StructureBlueprint), nameof(StructureBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(StructureBlueprint __instance, IBlueprintSerializer info)
            {
                try { if (IsBare(__instance)) info.AddValue(SaveKey, "1"); }
                catch (Exception e) { Plugin.Logger?.LogWarning($"Saving structure paint failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(StructureBlueprint), nameof(StructureBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(StructureBlueprint __instance, IBlueprintDeserializer info)
            {
                try
                {
                    if (LauncherData.ReadOptionalString(info, SaveKey) == "1") bare.Add(__instance.Pointer);
                    else bare.Remove(__instance.Pointer);
                }
                catch (Exception e) { Plugin.Logger?.LogWarning($"Loading structure paint failed: {e.Message}"); }
            }
        }
    }
}
