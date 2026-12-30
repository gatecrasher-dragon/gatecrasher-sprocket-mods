using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.AmmunitionStorage.Editor;
using UnityEngine;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace AmmoOverhaul
{
    /// <summary>
    /// The rack panel's loadout: the rack's Ammo type fills what the other types leave; a slider per other type carried
    /// and a dropdown to add one. Not for charge racks, launcher crates or spare-magazine racks.
    /// </summary>
    [HarmonyPatch(typeof(AmmoRackProperties), nameof(AmmoRackProperties.OnGUI))]
    internal static class RackMixPanel
    {
        /// <summary>Most rounds of one type in one repeat of an ammo box's belt.</summary>
        private const int MaxPerRepeat = 10;
        internal static readonly Dictionary<IntPtr, int> Capacity = new();
        internal static readonly HashSet<IntPtr> Spare = new();
        private static AmmoRackProperties shown;
        private static Il2CppSystem.Action<float>[] sets;
        private static UnityAction<int> add;
        private static readonly List<int> addable = new();

        [HarmonyPriority(Priority.Low)]
        private static void Postfix(AmmoRackProperties __instance, IGUILayout layout)
        {
            try
            {
                if (!RackPropertiesKindPatch.Kinds.TryGetValue(__instance.Pointer, out var kind) || kind == RackKind.Charge) return;
                if (Spare.Contains(__instance.Pointer)) return;
                var rack = __instance.Target;
                var source = __instance.blueprintSource;
                if (rack == null || source == null) return;
                ShellSlotBlueprint slot = null;
                if (!source.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;
                if (!RackMix.Allowed(kind, null, slot)) return;
                if (!Capacity.TryGetValue(__instance.Pointer, out int capacity)) return;
                shown = __instance;

                var labels = AmmoKinds.Labels;
                if (sets == null)
                {
                    sets = new Il2CppSystem.Action<float>[labels.Length];
                    for (int k = 0; k < labels.Length; k++)
                    {
                        int type = k;
                        sets[k] = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Set(type, v)));
                    }
                    add = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => { if (i > 0 && i - 1 < addable.Count) Set(addable[i - 1], 1f); }));
                }

                int main = AmmoCapacity.AmmoTypeOf(rack, slot);
                bool belt = RackMix.IsBelt(kind, slot);
                var counts = RackMix.Counts(rack, slot, capacity, belt);
                var mix = RackMix.MixOf(rack) ?? new int[AmmoKinds.Count];
                var drawer = new IGUIElementDrawer(layout.Pointer);
                if (belt)
                {
                    // Ammo box: rounds of each type per repeat of the belt.
                    drawer.Header("Belt pattern");
                    drawer.Slider(labels[main], Mathf.Max(1, mix[main]), 1f, MaxPerRepeat, sets[main]);
                    addable.Clear();
                    var beltNames = new Il2CppGeneric.List<string>();
                    beltNames.Add("Add type");
                    for (int k = 0; k < labels.Length; k++)
                    {
                        if (k == main || AmmoKinds.Entry(slot, k) == null) continue;
                        if (mix[k] > 0) drawer.Slider(labels[k], mix[k], 0f, MaxPerRepeat, sets[k]);
                        else if (AmmoKinds.Invented(k)) { addable.Add(k); beltNames.Add(labels[k]); }
                    }
                    if (addable.Count > 0) drawer.Dropdown("Add", new Il2CppGeneric.IReadOnlyList<string>(beltNames.Pointer), 0, add, null);
                    drawer.InfoField(RackMix.Describe(counts), 1);
                    return;
                }
                drawer.Header("Loadout");
                drawer.InfoField($"{labels[main]}: {counts[main]}", 1);
                addable.Clear();
                var names = new Il2CppGeneric.List<string>();
                names.Add("Add type");
                int others = 0;
                for (int k = 0; k < labels.Length; k++)
                {
                    if (k == main) continue;
                    if (AmmoKinds.Entry(slot, k) == null) continue;
                    if (mix[k] > 0) { drawer.Slider(labels[k], counts[k], 0f, Mathf.Max(1, capacity), sets[k]); others += counts[k]; }
                    else if (AmmoKinds.Invented(k)) { addable.Add(k); names.Add(labels[k]); }
                }
                if (addable.Count > 0 && others < capacity)
                    drawer.Dropdown("Add", new Il2CppGeneric.IReadOnlyList<string>(names.Pointer), 0, add, null);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Rack loadout panel failed: {e.Message}"); }
        }

        /// <summary>Sets one type's count, held to what the rack has left after the other added types.</summary>
        private static void Set(int type, float value)
        {
            try
            {
                var p = shown;
                var rack = p?.Target;
                if (rack == null || !Capacity.TryGetValue(p.Pointer, out int capacity)) return;
                ShellSlotBlueprint slot = null;
                if (!p.blueprintSource.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;
                int main = AmmoCapacity.AmmoTypeOf(rack, slot);
                var mix = (int[])(RackMix.MixOf(rack) ?? new int[AmmoKinds.Count]).Clone();
                RackPropertiesKindPatch.Kinds.TryGetValue(p.Pointer, out var kind);
                if (RackMix.IsBelt(kind, slot))
                {
                    int per = Mathf.Clamp(Mathf.RoundToInt(value), type == main ? 1 : 0, MaxPerRepeat);
                    if (per == (type == main ? Mathf.Max(1, mix[type]) : mix[type])) return;
                    mix[type] = per;
                    bool any = false; for (int k = 0; k < mix.Length; k++) if (k != main && mix[k] > 0) any = true;
                    RackMix.SetMix(rack, any ? mix : null); // one type only: an ordinary box
                    Plugin.Verb($"Belt pattern: {RackMix.Describe(RackMix.Counts(rack, slot, capacity, true))}.");
                    p.RequestRedraw();
                    try { RodUi.RebuildRacks("Belt pattern change"); } catch { }
                    return;
                }
                int others = 0; for (int k = 0; k < mix.Length; k++) if (k != type && k != main) others += mix[k];
                int n = Mathf.Clamp(Mathf.RoundToInt(value), 0, Mathf.Max(0, capacity - others));
                if (n == mix[type]) return;
                mix[type] = n;
                RackMix.SetMix(rack, mix);
                Plugin.Verb($"Rack loadout: {RackMix.Describe(RackMix.Counts(rack, slot, capacity))}.");
                p.RequestRedraw();
            }
            catch (Exception e) { Plugin.Logger.LogError($"Rack loadout change failed: {e.Message}"); }
        }
    }
}
