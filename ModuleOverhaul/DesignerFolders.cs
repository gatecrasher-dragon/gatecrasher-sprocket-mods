using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Selection;
using Sprocket.VehicleDesigner.Access;
using Sprocket.Vehicles.Cannons.Editor;
using Sprocket.Vehicles.Engines.Editor;

namespace ModuleOverhaul
{
    /// <summary>
    /// Our own spawn-list folders in the designer's existing tabs. A tab's folders are the asset pickers its editor
    /// modules add in GetSelection, each listing the parts that carry its tag:
    /// Powertrain (engine designer): Engine Modules; Firepower (cannons module): Fire Control, Ammunition, Smoke
    /// Launchers, Protection (ERA and the active protection system);
    /// Crew (crew designer, beside Seats): Crew Equipment.
    /// Parts join a folder by tag (Parts.Tags); the vanilla ammo rack, and any part tagged ammoRack, is moved from the
    /// cannon folder into Ammunition (other plugins' ammunition parts can carry AmmunitionTag instead).
    /// </summary>
    internal static class DesignerFolders
    {
        internal const string EngineModulesTag = "moEngineModule", FireControlTag = "moFireControl", AmmunitionTag = "moAmmunition", CrewEquipmentTag = "moCrewEquipment", SmokeTag = "moSmoke", ProtectionTag = "moProtection";

        private static readonly Dictionary<IntPtr, List<IAssetOptionGroup>> groups = new();

        private static void Add(Sprocket.VehicleDesigner.Access.Editors.VehicleEditorModule module, ISelectionBuffer buffer, params (string name, string tag)[] folders)
        {
            if (module == null || buffer == null) return;
            if (!groups.TryGetValue(module.Pointer, out var list))
            {
                list = new List<IAssetOptionGroup>();
                foreach (var (name, tag) in folders)
                {
                    var g = module.NewAssetPicker(name, new Il2CppStringArray(new[] { tag }));
                    if (g != null) list.Add(g);
                }
                groups[module.Pointer] = list;
            }
            foreach (var g in list)
            {
                var sel = g.Selection;
                if (sel != null) buffer.Add(sel);
            }
        }

        [HarmonyPatch(typeof(EngineDesigner), nameof(EngineDesigner.GetSelection))]
        internal static class PowertrainPatch
        {
            private static void Postfix(EngineDesigner __instance, ISelectionBuffer buffer)
            {
                try { Add(__instance, buffer, ("Engine Modules", EngineModulesTag)); }
                catch (Exception e) { Plugin.Logger.LogError($"Engine Modules folder failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(CannonsEditorModule), nameof(CannonsEditorModule.GetSelection))]
        internal static class FirepowerPatch
        {
            private static void Postfix(CannonsEditorModule __instance, ISelectionBuffer buffer)
            {
                try { Add(__instance, buffer, ("Fire Control", FireControlTag), ("Ammunition", AmmunitionTag), ("Smoke Launchers", SmokeTag), ("Protection", ProtectionTag)); }
                catch (Exception e) { Plugin.Logger.LogError($"Fire Control and Ammunition folders failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(Sprocket.Vehicles.CrewSystems.Editor.CrewDesigner), nameof(Sprocket.Vehicles.CrewSystems.Editor.CrewDesigner.GetSelection))]
        internal static class CrewPatch
        {
            private static void Postfix(Sprocket.Vehicles.CrewSystems.Editor.CrewDesigner __instance, ISelectionBuffer buffer)
            {
                try { Add(__instance, buffer, ("Crew Equipment", CrewEquipmentTag)); }
                catch (Exception e) { Plugin.Logger.LogError($"Crew Equipment folder failed: {e.Message}"); }
            }
        }

        /// <summary>Ammunition parts (tagged ammoRack) go to the Ammunition folder instead of the cannon folder.</summary>
        internal static void Retag(IList<Sprocket.PartImporting.PartDefinition> parts)
        {
            foreach (var p in parts)
            {
                try
                {
                    var tags = p?.tags;
                    if (tags == null) continue;
                    var list = new List<string>();
                    bool rack = false, has = false;
                    for (int i = 0; i < tags.Length; i++)
                    {
                        string t = tags[i];
                        if (t == "ammoRack") rack = true;
                        if (t == AmmunitionTag) has = true;
                        list.Add(t);
                    }
                    if (!rack || has) continue;
                    list.Remove("cannon");
                    list.Add(AmmunitionTag);
                    p.tags = new Il2CppStringArray(list.ToArray());
                }
                catch { }
            }
        }
    }
}
