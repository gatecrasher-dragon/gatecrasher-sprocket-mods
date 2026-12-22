using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.UI;
using Sprocket.Vehicles.PlateStructures.Design;

namespace AmmoOverhaul
{
    /// <summary>
    /// The structure info section of a freeform plate structure: after the armour cost row, the selected material's
    /// factors against kinetic shells, HEAT jets and blast, and the vehicle paint checkbox (StructurePaint). Editors are noted by their cost property as they update;
    /// the row is drawn where the layout draws that property.
    /// </summary>
    internal static class MaterialFactorRow
    {
        private static readonly Dictionary<IntPtr, PlateStructureEditor> byCost = new();
        private static bool logged;

        private static void Note(PlateStructureEditor editor)
        {
            try
            {
                var free = editor?.TryCast<FreeformPlateStructureEditor>();
                var cost = free?.armourCost;
                if (cost == null) return;
                if (byCost.Count > 64) byCost.Clear();
                byCost[cost.Pointer] = editor;
            }
            catch { }
        }

        [HarmonyPatch(typeof(PlateStructureEditor), nameof(PlateStructureEditor.Update), typeof(float))]
        internal static class NoteUpdatePatch { private static void Prefix(PlateStructureEditor __instance) => Note(__instance); }

        [HarmonyPatch(typeof(FreeformPlateStructureEditor), nameof(FreeformPlateStructureEditor.OnEditGUI))]
        internal static class NoteGuiPatch { private static void Prefix(FreeformPlateStructureEditor __instance) => Note(__instance); }

        [HarmonyPatch(typeof(DynamicGUI.DynamicGUILayout), nameof(DynamicGUI.DynamicGUILayout.InfoField), typeof(Properties.Property), typeof(int))]
        internal static class CostRowPatch
        {
            private static void Postfix(DynamicGUI.DynamicGUILayout __instance, Properties.Property property)
            {
                try
                {
                    if (property == null || byCost.Count == 0 || !byCost.TryGetValue(property.Pointer, out var editor)) return;
                    if (editor == null || editor.WasCollected) { byCost.Remove(property.Pointer); return; }
                    string id = editor.Component?.armourTechID ?? editor.properties?.Target?.armourTechID;
                    var def = ArmourCatalog.Shown(ArmourCatalog.ById(id));
                    var d = new IGUIElementDrawer(__instance.Pointer);
                    if (def != null) d.InfoField($"{def.Label}: KE {def.Ke:0.00}  HEAT {def.Heat:0.00}  Blast {def.Blast:0.00}", 1);
                    StructurePaint.Draw(d, editor.properties?.Target ?? editor.Component?.Blueprint, editor.Component);
                    if (!logged) { logged = true; Plugin.Logger.LogInfo("Material factors shown in the structure info section."); }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Material factor row failed: {e.Message}"); }
            }
        }
    }
}
