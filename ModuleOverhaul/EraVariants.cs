using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Modules;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// ERA bricks come in three styles in the spawn list (Kontakt-1, Kontakt-5, Blazer); each style's variants are parts
    /// of their own, hidden from the lists, all the same size and armour. Selecting a brick shows a Variant dropdown in the
    /// part panel; picking one switches the brick to that variant's part (its GUID), which the blueprint saves like any
    /// part, and its look follows (EraTileLook reads the part each frame).
    /// </summary>
    internal static class EraVariants
    {
        /// <summary>The variants of a brick's style, in list order; null for a part with none.</summary>
        internal static List<Parts.Def> Of(Parts.Def d)
        {
            if (d == null || d.Variant == null) return null;
            var l = new List<Parts.Def>();
            foreach (var x in Parts.All)
                if (x.Kind == d.Kind && x.Variant != null && (d.Kind != ModuleKind.Era || x.Era == d.Era)) l.Add(x);
            return l.Count > 1 ? l : null;
        }

        private static readonly Dictionary<IntPtr, (VehicleObjectEditor Keep, UnityAction<int> Pick)> actions = new();
        private static readonly Dictionary<string, Il2CppGeneric.IReadOnlyList<string>> options = new();

        private static string GroupOf(Parts.Def d) => d.Kind == ModuleKind.Era ? "era " + d.Era : d.Kind.ToString();

        [HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
            {
                try
                {
                    var target = __instance.target;
                    var def = Parts.OfGuid(target?.GUID);
                    var variants = Of(def);
                    if (variants == null || layout == null) return;
                    if (!options.TryGetValue(GroupOf(def), out var names))
                    {
                        var list = new Il2CppGeneric.List<string>();
                        foreach (var v in variants) list.Add(v.Variant);
                        options[GroupOf(def)] = names = new Il2CppGeneric.IReadOnlyList<string>(list.Pointer);
                    }
                    if (!actions.TryGetValue(__instance.Pointer, out var a))
                    {
                        var owner = __instance;
                        a.Keep = owner;
                        a.Pick = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                        {
                            try
                            {
                                var obj = owner.target;
                                var cur = Parts.OfGuid(obj?.GUID);
                                var vs = Of(cur);
                                if (vs == null || i < 0 || i >= vs.Count || vs[i] == cur) return;
                                // Carousel models have their own dates (T-64's MZ before T-72's AZ): no switching to one the era lacks.
                                string g = vs[i].Guid ?? "";
                                string eraKey = g.EndsWith("1ca0", StringComparison.OrdinalIgnoreCase) ? "part.carouselAZ"
                                              : g.EndsWith("1ca1", StringComparison.OrdinalIgnoreCase) ? "part.carouselMZ" : null;
                                if (eraKey != null && !global::Gatecrasher.Shared.TechDates.Available(eraKey)) return;
                                obj.guid = vs[i].Guid;
                                // The new variant's size range (the six-sided plate is fixed in size; the others resize).
                                var r = obj.GetComponentInChildren<Sprocket.Vehicles.Radios.Radio>(true);
                                if (r != null) PartSpacePatch.FixScale(r, vs[i]);
                                Plugin.Verb($"{cur.Title}: {cur.Variant} -> {vs[i].Variant}.");
                            }
                            catch (Exception e) { Plugin.Logger.LogError($"ERA variant change failed: {e.Message}"); }
                        }));
                        actions[__instance.Pointer] = a;
                    }
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    drawer.Dropdown(def.Kind == ModuleKind.Era ? "Variant" : "Model", names, variants.IndexOf(def), a.Pick, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"ERA variant panel failed: {e.Message}"); }
            }
        }
    }
}
