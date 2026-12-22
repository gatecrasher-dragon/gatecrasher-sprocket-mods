using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Modules;
using Sprocket.Vehicles.Radios;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace ModuleOverhaul
{
    /// <summary>
    /// Smoke launchers: one white phosphorus grenade per tube. Each launcher belongs to one of ten salvos (its part,
    /// so the blueprint keeps it), set from the part panel. Each press of the smoke key fires the next salvo that still
    /// has loaded, working launchers in it, one tube every 0.1 s; empty salvos are skipped. The grenade, its burst and
    /// the screen (which hides tanks from sight and thermal) are Battle Overhaul's.
    /// </summary>
    internal static class SmokeLaunchers
    {
        internal const int Salvos = 10;
        internal static ConfigEntry<string> Binding;
        internal const string DefaultPath = "<Keyboard>/g";
        internal static InputAction Action => action;
        private static string savedJson;
        internal static ConfigEntry<float> Speed, Fuse, Gap;

        private static InputAction action;
        private static readonly HashSet<IntPtr> fired = new();
        private static readonly List<(float Time, ModuleInfo M)> queue = new();
        private static VehicleRecord lastVehicle;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Smoke launchers";
            Binding = cfg.Bind(s, "Smoke key binding overrides", "",
                "Saved by the mod when the smoke key is rebound under Options > Controls (default: G). Clear it to go back to G.");
            Speed = cfg.Bind(s, "Grenade speed", 28f, "Muzzle speed of a smoke grenade (m/s).");
            Fuse = cfg.Bind(s, "Grenade fuse", 1.1f, "Seconds from launch to the air burst.");
            Gap = cfg.Bind(s, "Delay between tubes", 0.1f, "Seconds between launchers of one salvo.");
        }

        // ---- battle -----------------------------------------------------------------------------------------

        internal static void Tick()
        {
            if (queue.Count > 0)
            {
                float now = Time.time;
                for (int i = 0; i < queue.Count; i++)
                {
                    if (queue[i].Time > now) continue;
                    var m = queue[i].M;
                    queue.RemoveAt(i--);
                    Launch(m);
                }
            }
            EnsureAction();
            if (action == null) return;
            SaveIfRebound();
            if (!action.WasPressedThisFrame()) return;
            var v = Repair.PlayerVehicle();
            if (v == null) return;
            if (v != lastVehicle) { lastVehicle = v; fired.Clear(); queue.Clear(); }
            FireNext(v);
        }

        /// <summary>Creates the input action (after Unity's input system is running), with any rebind from the Controls menu.</summary>
        internal static void EnsureAction()
        {
            if (action != null || failed) return;
            try
            {
                action = new InputAction("Smoke Grenades", InputActionType.Button, DefaultPath, null, null, null);
                if (!string.IsNullOrEmpty(Binding.Value))
                {
                    try { action.LoadBindingOverridesFromJson(Binding.Value, true); }
                    catch (Exception e) { Plugin.Logger.LogWarning($"Smoke key binding could not be loaded ({e.Message}); using G."); }
                }
                action.Enable();
                savedJson = Binding.Value;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Smoke key unavailable: {e.Message}"); action = null; failed = true; }
        }
        private static bool failed;

        /// <summary>Stores a rebind made in the Controls menu in the config.</summary>
        private static void SaveIfRebound()
        {
            string json;
            try { json = action.SaveBindingOverridesAsJson(); } catch { return; }
            if (json == null || json == savedJson) return;
            savedJson = json;
            Binding.Value = json;
        }

        private static void FireNext(VehicleRecord v)
        {
            var bySalvo = new SortedDictionary<int, List<ModuleInfo>>();
            foreach (var m in v.OfKind(ModuleKind.SmokeLauncher))
            {
                if (m.Fraction <= 0f || fired.Contains(m.Component.Pointer)) continue;
                int salvo = Parts.Of(m.Component)?.Salvo ?? 0;
                if (salvo <= 0) continue;
                if (!bySalvo.TryGetValue(salvo, out var l)) bySalvo[salvo] = l = new List<ModuleInfo>();
                l.Add(m);
            }
            foreach (var kv in bySalvo)
            {
                float t = Time.time;
                foreach (var m in kv.Value) { fired.Add(m.Component.Pointer); queue.Add((t, m)); t += Gap.Value; }
                Plugin.Verb($"Smoke salvo {kv.Key}: {kv.Value.Count} grenades.");
                return;
            }
            Repair.Say("No smoke left.");
        }

        private static MethodInfo fire;
        private static bool fireSearched;

        private static void Launch(ModuleInfo m)
        {
            if (m.Fraction <= 0f) return;
            var radio = m.Component?.TryCast<Radio>();
            if (radio == null) return;
            var look = ModelLook.LookOf(radio);
            var tr = look != null ? look : radio.transform;
            var dir = tr.up;
            var muzzle = tr.position + dir * (Models.SmokeModel.Length * 0.5f + 0.02f);
            if (!fireSearched)
            {
                fireSearched = true;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = a.GetType("BattleOverhaul.SmokeApi");
                    if (t != null) { fire = t.GetMethod("Fire", BindingFlags.Public | BindingFlags.Static); break; }
                }
                if (fire == null) Plugin.Logger.LogWarning("Smoke launchers need Battle Overhaul for the grenades.");
            }
            if (fire == null) { Repair.Say("Smoke needs Battle Overhaul."); return; }
            try { fire.Invoke(null, new object[] { muzzle, dir, Speed.Value, Fuse.Value }); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Smoke grenade failed: {e.InnerException?.Message ?? e.Message}"); }
        }

        // ---- designer ---------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static VehicleObjectEditor shown;
            private static UnityAction[] picks;
            private static UITooltip noTip;

            private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
            {
                try
                {
                    var target = __instance.target;
                    var def = Parts.OfGuid(target?.GUID);
                    if (def == null || def.Kind != ModuleKind.SmokeLauncher || layout == null) return;
                    shown = __instance;
                    if (picks == null)
                    {
                        noTip = new UITooltip("", "");
                        picks = new UnityAction[Salvos + 1];
                        for (int i = 1; i <= Salvos; i++)
                        {
                            int salvo = i;
                            picks[i] = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => Pick(salvo)));
                        }
                    }
                    var counts = new int[Salvos + 1];
                    foreach (var c in Cooling.Components(target))
                    {
                        var d = c != null ? Parts.Of(c) : null;
                        if (d != null && d.Kind == ModuleKind.SmokeLauncher) counts[d.Salvo]++;
                    }
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    drawer.Header("Smoke Salvo");
                    for (int i = 1; i <= Salvos; i++)
                    {
                        string label = $"Salvo {i}" + (counts[i] > 0 ? $"  ({counts[i]})" : "");
                        if (i == def.Salvo) label = "> " + label + " <";
                        drawer.Button(label, picks[i], ref noTip);
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Smoke salvo panel failed: {e.Message}"); }
            }

            /// <summary>Puts the shown launcher in a salvo; picking its own salvo takes it out of every salvo.</summary>
            private static void Pick(int salvo)
            {
                try
                {
                    var obj = shown?.target;
                    var cur = Parts.OfGuid(obj?.GUID);
                    if (cur == null || cur.Kind != ModuleKind.SmokeLauncher) return;
                    int next = cur.Salvo == salvo ? 0 : salvo;
                    foreach (var d in Parts.All)
                        if (d.Kind == ModuleKind.SmokeLauncher && d.Salvo == next) { obj.guid = d.Guid; break; }
                    Plugin.Verb($"Smoke launcher: salvo {cur.Salvo} -> {next}.");
                    shown.RequestRedraw();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Smoke salvo change failed: {e.Message}"); }
            }
        }
    }
}

namespace ModuleOverhaul
{
    /// <summary>Options > Controls: a "Smoke Grenades" row, copied from one of the game's binding rows and pointed at
    /// the smoke action, so it rebinds like any other control (as Ammo Overhaul's Range Finder row).</summary>
    [HarmonyLib.HarmonyPatch(typeof(Sprocket.SettingConfiguration.KeymappingSettingMenu), nameof(Sprocket.SettingConfiguration.KeymappingSettingMenu.DisplayGUI))]
    internal static class SmokeKeymapPatch
    {
        private static UnityEngine.InputSystem.InputActionReference reference;

        private static void Postfix(Sprocket.SettingConfiguration.KeymappingSettingMenu __instance)
        {
            try
            {
                SmokeLaunchers.EnsureAction();
                var action = SmokeLaunchers.Action;
                var root = __instance.contentRoot;
                if (action == null || root == null) return;
                const string label = "Smoke Grenades", rowName = "ModuleOverhaul " + label;
                var rows = root.GetComponentsInChildren<Sprocket.SettingConfiguration.RebindActionUI>(true);
                if (rows == null || rows.Length == 0) return;
                foreach (var r in rows) if (r != null && r.gameObject.name == rowName) return;
                var template = rows[rows.Length - 1];
                var copy = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                copy.name = rowName;
                copy.transform.SetAsLastSibling();
                var ui = copy.GetComponent<Sprocket.SettingConfiguration.RebindActionUI>() ?? copy.GetComponentInChildren<Sprocket.SettingConfiguration.RebindActionUI>(true);
                if (ui == null) { UnityEngine.Object.Destroy(copy); return; }
                if (reference == null || reference.WasCollected) reference = UnityEngine.InputSystem.InputActionReference.Create(action);
                ui.action = reference;
                ui.bindingId = action.bindings[0].id.ToString();
                try { ui.UpdateActionLabel(); } catch { }
                try { if (ui.actionLabel != null) ui.actionLabel.text = label; } catch { }
                try { ui.UpdateBindingDisplay(); } catch { }
            }
            catch (System.Exception e) { Plugin.Logger.LogError($"Smoke key row failed: {e.Message}"); }
        }
    }
}
