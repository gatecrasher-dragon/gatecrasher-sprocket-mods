using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.SettingConfiguration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AttachedBehaviours;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /*
     * Range finding.
     *
     * The player presses the range finder key (default Alt, rebindable under Options > Controls).
     * The active range-finding method takes its time (a progress bar shows it), then measures the
     * distance from the gun to the point the gunner is aiming at and sets the sight's range to it.
     *
     * Methods implement IRangeFinder: a name, how long a reading takes, and how the true distance
     * becomes the reading (rounding, error). Only the manual method exists now; better instruments
     * (stereoscopic or optical range finders, fitted as vehicle modules) add their own class and
     * are chosen in RangeFinder.Current.
     */
    internal interface IRangeFinder
    {
        string Name { get; }
        /// <summary>Seconds from the key press to the reading.</summary>
        float Delay { get; }
        /// <summary>The range the method reports for a true distance (metres).</summary>
        float Read(float trueRange);
    }

    /// <summary>The gunner estimating by eye with the sight's scales: 4 s, nearest 50 m.</summary>
    internal sealed class ManualRangeFinder : IRangeFinder
    {
        public string Name => "Manual";
        public float Delay => 4f;
        public float Read(float trueRange) => Mathf.Round(trueRange / 50f) * 50f;
    }

    internal static class RangeFinder
    {
        internal static ConfigEntry<string> Binding;
        internal const string DefaultPath = "<Keyboard>/alt";
        internal static InputAction Action;
        private static string savedJson;

        /// <summary>The method in use. Later: chosen from the range-finding modules fitted to the vehicle.</summary>
        internal static IRangeFinder Current { get; private set; } = new ManualRangeFinder();

        // State of a reading in progress.
        internal static bool Measuring;
        internal static float Started, Duration;
        internal static string Message;
        internal static float MessageUntil;

        internal static void Bind(ConfigFile config)
        {
            Binding = config.Bind("Range finding", "Key binding overrides", "",
                "Saved by the mod when the range finder key is rebound under Options > Controls (default: Alt). " +
                "Clear it to go back to Alt.");
        }

        /// <summary>Creates the input action (after Unity's input system is running).</summary>
        internal static void EnsureAction()
        {
            if (Action != null) return;
            Action = new InputAction("Range Finder", InputActionType.Button, DefaultPath, null, null, null);
            if (!string.IsNullOrEmpty(Binding.Value))
            {
                try { Action.LoadBindingOverridesFromJson(Binding.Value, true); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Range finder key binding could not be loaded ({e.Message}); using Alt."); }
            }
            Action.Enable();
            savedJson = Binding.Value;
            Plugin.Verb($"Range finder key: {KeyName()}.");
        }

        internal static string KeyName()
        {
            try { return Action.GetBindingDisplayString(0, (InputBinding.DisplayStringOptions)0); }
            catch { return "Alt"; }
        }

        /// <summary>Stores a rebind made in the Controls menu in the mod's config.</summary>
        internal static void SaveIfRebound()
        {
            string json;
            try { json = Action.SaveBindingOverridesAsJson(); } catch { return; }
            if (json == null || json == savedJson) return;
            savedJson = json;
            Binding.Value = json;
            Plugin.Verb($"Range finder key rebound: {KeyName()}.");
        }

        internal static void Update()
        {
            EnsureAction();
            SaveIfRebound();

            var sc = GunSight.Controller();
            if (sc == null) { Measuring = false; return; }

            if (!Measuring && Action.WasPressedThisFrame())
            {
                Measuring = true;
                Started = Time.time;
                Duration = Math.Max(0f, Current.Delay);
                Message = null;
            }
            if (!Measuring || Time.time - Started < Duration) return;

            Measuring = false;
            Complete(sc);
        }

        private static void Complete(ScopeController sc)
        {
            if (!TryMeasure(out float distance))
            {
                Show("No range: nothing in the sight within range");
                return;
            }
            float reading = Current.Read(distance);
            float set = GunSight.Clamp(reading);
            GunSight.SetConvergence(sc, set);
            Show(Math.Abs(set - reading) > 0.5f ? $"Range {reading:0} m (set to {set:0} m)" : $"Range {set:0} m");
            Plugin.Verb($"Range finder ({Current.Name}): true distance {distance:0} m, read {reading:0} m, range set to {set:0} m.");
        }

        private static void Show(string text)
        {
            Message = text;
            MessageUntil = Time.time + 3f;
        }

        /// <summary>
        /// Distance from the gun to what the gunner is aiming at: the game's aim ray (the sight's centre
        /// when scoped), ignoring the player's own vehicle.
        /// </summary>
        private static bool TryMeasure(out float distance)
        {
            distance = 0f;
            if (!AimRay(out Ray ray)) return false;
            var weapon = GunSight.ActiveWeapon();
            Transform own = weapon != null ? weapon.root : null;

            var hits = Physics.RaycastAll(ray, 20000f);
            float best = float.MaxValue;
            Vector3 point = default;
            bool found = false;
            foreach (var h in hits)
            {
                var t = h.transform;
                if (t == null) continue;
                if (own != null && (t == own || t.IsChildOf(own))) continue;
                if (h.distance < best) { best = h.distance; point = h.point; found = true; }
            }
            if (!found) return false;
            Vector3 from = weapon != null ? weapon.position : ray.origin;
            distance = Vector3.Distance(from, point);
            return true;
        }

        private static Sprocket.Gameplay.VehicleControl.VehicleController controller;
        private static float controllerSearch = -10f;

        private static bool AimRay(out Ray ray)
        {
            ray = default;
            try
            {
                if ((controller == null || controller.WasCollected) && Time.unscaledTime - controllerSearch > 2f)
                {
                    controllerSearch = Time.unscaledTime;
                    controller = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.VehicleControl.VehicleController>();
                }
                if (controller != null)
                {
                    ray = controller.AimRay;
                    if (ray.direction.sqrMagnitude > 0.5f) return true;
                }
            }
            catch { }
            var cam = Camera.main;
            if (cam == null) return false;
            ray = new Ray(cam.transform.position, cam.transform.forward);
            return true;
        }
    }

    /// <summary>
    /// Options > Controls: adds a "Range Finder" row by copying one of the game's key binding rows
    /// and pointing it at the mod's action, so it rebinds like any other control.
    /// </summary>
    [HarmonyPatch(typeof(KeymappingSettingMenu), nameof(KeymappingSettingMenu.DisplayGUI))]
    internal static class RangeFinderKeymapPatch
    {
        private static readonly Dictionary<string, InputActionReference> references = new();

        private static void Postfix(KeymappingSettingMenu __instance)
        {
            try
            {
                RangeFinder.EnsureAction();
                AddRow(__instance, RangeFinder.Action, "Range Finder");
                AmmoSelect.EnsureKeys();
                for (int i = 0; i < AmmoSelect.Keys.Length; i++)
                    AddRow(__instance, AmmoSelect.Keys[i], $"Ammo selection {i + 1}");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Mod keybind rows failed: {e}");
            }
        }

        /// <summary>Copies the menu's last binding row and points it at one of the mod's actions.</summary>
        private static void AddRow(KeymappingSettingMenu menu, InputAction action, string label)
        {
            string rowName = "AmmoOverhaul " + label;
            var root = menu.contentRoot;
            if (root == null) return;
            var rows = root.GetComponentsInChildren<RebindActionUI>(true);
            if (rows == null || rows.Length == 0) { Plugin.Verb("Mod keybinds: no control rows found."); return; }
            foreach (var r in rows)
                if (r != null && r.gameObject.name == rowName) return; // already added

            var template = rows[rows.Length - 1];
            var copy = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            copy.name = rowName;
            copy.transform.SetAsLastSibling();
            var ui = copy.GetComponent<RebindActionUI>() ?? copy.GetComponentInChildren<RebindActionUI>(true);
            if (ui == null) { UnityEngine.Object.Destroy(copy); return; }

            if (!references.TryGetValue(label, out var reference) || reference == null || reference.WasCollected)
                references[label] = reference = InputActionReference.Create(action);
            ui.action = reference;
            ui.bindingId = action.bindings[0].id.ToString();
            try { ui.UpdateActionLabel(); } catch { }
            try { if (ui.actionLabel != null) ui.actionLabel.text = label; } catch { }
            try { ui.UpdateBindingDisplay(); } catch { }
            Plugin.Verb($"Keybind row '{label}' added to Controls (copied from '{template.gameObject.name}').");
        }
    }
}
