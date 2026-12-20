using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.Engines.Editor;
using Sprocket.UI;
using Sprocket.Vehicles.Engines;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// Engine sound picked by hand (user, 2026-12-20): a dropdown in the engine editor lists every piston sound set
    /// by layout and cylinders, numbered ("V12 1", "V12 2", "L6 3"; no gas / diesel names). Saved in the engine
    /// blueprint as the set folder name, so renumbering never breaks a saved tank. Radial and turbine engines get
    /// no dropdown: they always use their own sets. An engine with no pick uses the automatic choice
    /// (EngineSoundSelect), shown as the selected entry.
    /// </summary>
    internal static class EngineSoundPick
    {
        internal const string SaveKey = "moduleOverhaul.engineSound";

        private sealed class Entry { public EngineBlueprint Keep; public string Set; }
        private static readonly Dictionary<IntPtr, Entry> byBlueprint = new();

        internal static string Get(IntPtr bp) => bp != IntPtr.Zero && byBlueprint.TryGetValue(bp, out var e) ? e.Set : null;

        internal static void Set(EngineBlueprint bp, string set)
        {
            if (bp == null) return;
            if (string.IsNullOrEmpty(set)) byBlueprint.Remove(bp.Pointer);
            else byBlueprint[bp.Pointer] = new Entry { Keep = bp, Set = set };
        }

        /// <summary>Engines that get the dropdown: piston engines that aren't radials.</summary>
        internal static bool Pickable(EngineBlueprint bp) => bp != null && Turbine.Get(bp) == null && (int)bp.EngineLayout != 3;

        // ---- the list ---------------------------------------------------------------------------------------

        private static List<(string folder, string label)> list;
        private static Il2CppGeneric.IReadOnlyList<string> options;

        /// <summary>Piston sets ordered by layout then cylinders, numbered within each layout + cylinder count.</summary>
        internal static List<(string folder, string label)> List
        {
            get
            {
                if (list != null) return list;
                list = new List<(string, string)>();
                var piston = EngineSoundChoice.Sets
                    .Where(s => s.Layout == EngineSoundSelect.Layout.Inline || s.Layout == EngineSoundSelect.Layout.V)
                    .OrderBy(s => s.Layout == EngineSoundSelect.Layout.Inline ? 0 : 1).ThenBy(s => s.Cylinders).ThenBy(s => s.Name, StringComparer.Ordinal);
                string group = null; int n = 0;
                foreach (var s in piston)
                {
                    string g = (s.Layout == EngineSoundSelect.Layout.Inline ? "L" : "V") + s.Cylinders;
                    if (g != group) { n = 0; group = g; }
                    string named = NameOf(s.Name);   // the user's name for a set (<set>_name.txt) replaces its number
                    list.Add((s.Name, named ?? $"{g} {++n}"));
                }
                // a named set sits with the group its name starts with ("V12 Old" among the V12s, whatever it was recorded from)
                list = list.Select((x, i) => (x, i)).OrderBy(t => GroupKey(t.x.label)).ThenBy(t => t.i).Select(t => t.x).ToList();
                Plugin.Verb("Engine sound list: " + string.Join(", ", list.Select(x => $"{x.label}={x.folder}")));
                return list;
            }
        }

        /// <summary>Sort key from a label's leading layout and cylinders: L before V, then cylinders. Others last.</summary>
        private static int GroupKey(string label)
        {
            var m = System.Text.RegularExpressions.Regex.Match(label ?? "", @"^([LV])(\d+)");
            if (!m.Success) return int.MaxValue;
            return (m.Groups[1].Value == "L" ? 0 : 1000) + int.Parse(m.Groups[2].Value);
        }

        private static string NameOf(string set)
        {
            try
            {
                string f = System.IO.Path.Combine(EngineSoundChoice.Root, set, set + "_name.txt");
                if (!System.IO.File.Exists(f)) return null;
                string s = System.IO.File.ReadAllText(f).Trim();
                return s.Length > 0 ? s : null;
            }
            catch { return null; }
        }

        private static Il2CppGeneric.IReadOnlyList<string> Options
        {
            get
            {
                if (options != null) return options;
                var l = new Il2CppGeneric.List<string>();
                foreach (var x in List) l.Add(x.label);
                options = new Il2CppGeneric.IReadOnlyList<string>(l.Pointer);
                return options;
            }
        }

        // ---- saving -----------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintSerializer info)
            {
                try { var s = Get(__instance.Pointer); if (s != null && info != null) info.AddValue(SaveKey, s); }
                catch (Exception e) { Plugin.Logger.LogError($"Saving engine sound failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintDeserializer info)
            {
                try { Set(__instance, Drivetrain.ReadOptionalString(info, SaveKey)); }
                catch (Exception e) { Plugin.Logger.LogError($"Loading engine sound failed: {e.Message}"); }
            }
        }

        // ---- editor -----------------------------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, (EnginePropertyDrawer keep, UnityAction<int> pick)> actions = new();

        [HarmonyPatch(typeof(EnginePropertyDrawer), nameof(EnginePropertyDrawer.DisplayPhysical))]
        internal static class DropdownPatch
        {
            private static void Postfix(EnginePropertyDrawer __instance, IGUILayout layout)
            {
                try
                {
                    var bp = __instance.properties?.Target;
                    if (layout == null || !Pickable(bp) || List.Count == 0) return;
                    if (!actions.TryGetValue(__instance.Pointer, out var a))
                    {
                        var owner = __instance;
                        a.keep = owner;
                        a.pick = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => Pick(owner, i)));
                        actions[__instance.Pointer] = a;
                    }
                    string current = Get(bp.Pointer) ?? EngineSoundChoice.AutoSet(bp);
                    int index = Math.Max(0, List.FindIndex(x => x.folder == current));
                    new IGUIElementDrawer(layout.Pointer).Dropdown("Engine sound", Options, index, a.pick, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound dropdown failed: {e.Message}"); }
            }
        }

        private static void Pick(EnginePropertyDrawer owner, int i)
        {
            var bp = owner.properties?.Target;
            if (bp == null || i < 0 || i >= List.Count) return;
            string set = List[i].folder;
            Turbine.Undoable(Turbine.EditorOf(owner), "Engine sound", bp, () =>
            {
                Set(bp, set);
                bp.MarkModified();
            });
            Plugin.Verb($"Engine sound picked: {List[i].label} ({set}).");
        }
    }
}
