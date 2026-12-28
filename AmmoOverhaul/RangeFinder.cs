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

    /// <summary>
    /// The gunner estimating by eye with the sight's scales: 4 s, nearest 50 m. With Module Overhaul's rangefinder
    /// modules in the game, the estimate is also off by up to range x (5 % + 10 % per km) (500 m: +-50 m, 1 km: +-150 m,
    /// 2 km: +-500 m). Re-measuring the same target (true range within 25 m of the last reading's) gives the exact range.
    /// </summary>
    internal sealed class ManualRangeFinder : IRangeFinder
    {
        private static float lastTrue = -1f;

        public string Name => "Manual";
        public float Delay => 4f;
        public float Read(float trueRange)
        {
            if (!ModuleOverhaulLink.HasRangefinders) return Mathf.Round(trueRange / 50f) * 50f;
            bool again = lastTrue >= 0f && Math.Abs(trueRange - lastTrue) <= 25f;
            lastTrue = trueRange;
            if (again) return Mathf.Round(trueRange);
            float bound = trueRange * (0.05f + 0.10f * trueRange / 1000f);
            float guess = trueRange + UnityEngine.Random.Range(-bound, bound);
            return Mathf.Max(50f, Mathf.Round(guess / 50f) * 50f);
        }
    }

    /// <summary>A rangefinder module (Module Overhaul): its reading time and random error, to the nearest metre.</summary>
    internal sealed class ModuleRangeFinder : IRangeFinder
    {
        private readonly float fraction, metres;
        public string Name { get; }
        public float Delay { get; }

        internal ModuleRangeFinder(string name, float delay, float errorFraction, float errorMetres)
        {
            Name = name; Delay = delay; fraction = errorFraction; metres = errorMetres;
        }

        public float Read(float trueRange)
        {
            float bound = trueRange * fraction + metres;
            return Mathf.Max(0f, Mathf.Round(trueRange + UnityEngine.Random.Range(-bound, bound)));
        }
    }

    internal static class RangeFinder
    {
        internal static ConfigEntry<string> Binding;
        internal const string DefaultPath = "<Keyboard>/alt";
        internal static InputAction Action;
        private static string savedJson;

        private static readonly ManualRangeFinder manual = new();

        /// <summary>The method in use: the vehicle's best working rangefinder module, else the manual estimate.</summary>
        internal static IRangeFinder Current { get; private set; } = manual;

        /// <summary>Picks the method at the key press (modules can be damaged or lose power between readings).</summary>
        private static IRangeFinder Choose()
        {
            var weapon = GunSight.ActiveWeapon();
            var vehicle = weapon != null ? weapon.root.gameObject : null;
            if (ModuleOverhaulLink.Rangefinder(vehicle, out string type, out float delay, out float fraction, out float metres))
                return new ModuleRangeFinder(type, delay, fraction, metres);
            return manual;
        }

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
            Action = ModKeys.Make("Range Finder", DefaultPath, m => Plugin.Logger.LogWarning(m));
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
                Current = Choose();
                Lase();
                Measuring = true;
                Started = Time.time;
                Duration = Math.Max(0f, Current.Delay);
                Message = null;
            }
            if (!Measuring || Time.time - Started < Duration) return;

            Measuring = false;
            Complete(sc);
        }

        /// <summary>Tells Module Overhaul a rangefinder was activated, from the gun towards the aim point (its laser
        /// warning sensors react when the instrument is a laser).</summary>
        private static void Lase()
        {
            try
            {
                if (!ModuleOverhaulLink.HasRangefinders || !AimRay(out Ray ray)) return;
                var weapon = GunSight.ActiveWeapon();
                if (weapon == null) return;
                Vector3 from = weapon.position;
                Vector3 dir = TryMeasure(out _, out Vector3 point) ? point - from : ray.direction;
                ModuleOverhaulLink.LaserRangefinderActivated(weapon.root.gameObject, from, dir);
            }
            catch { }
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
        private static bool TryMeasure(out float distance) => TryMeasure(out distance, out _);

        private static bool TryMeasure(out float distance, out Vector3 point)
        {
            distance = 0f; point = default;
            if (!AimRay(out Ray ray)) return false;
            var weapon = GunSight.ActiveWeapon();
            Transform own = weapon != null ? weapon.root : null;

            var hits = Physics.RaycastAll(ray, 20000f);
            float best = float.MaxValue;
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
        private static void Postfix(KeymappingSettingMenu __instance)
        {
            Add(__instance, () => { RangeFinder.EnsureAction(); return RangeFinder.Action; }, "Range Finder");
            Add(__instance, () => { MissileKeyAction.Ensure(); return MissileKeyAction.Action; }, "Fire Missile");
            try { AmmoSelect.EnsureKeys(); } catch { }
            for (int i = 0; AmmoSelect.Keys != null && i < AmmoSelect.Keys.Length; i++)
            {
                int k = i;
                Add(__instance, () => AmmoSelect.Keys[k], $"Ammo selection {i + 1}");
            }
        }

        private static readonly HashSet<string> failed = new();

        /// <summary>One row; a failure is logged once and does not stop the others.</summary>
        private static void Add(KeymappingSettingMenu menu, Func<InputAction> action, string label)
        {
            try { ModKeys.Row(menu, action(), label, "AmmoOverhaul", m => Plugin.Verb(m)); }
            catch (Exception e) { if (failed.Add(label)) Plugin.Logger.LogError($"Key row '{label}' failed: {e.Message}"); }
        }
    }

    /// <summary>The Fire missile key: fires Launchers on a vehicle that also has a cannon. Rebound under Options > Controls.</summary>
    internal static class MissileKeyAction
    {
        internal const string DefaultPath = "<Keyboard>/6";
        internal static InputAction Action;
        private static string savedJson;

        internal static void Ensure()
        {
            if (Action != null) return;
            Action = ModKeys.Make("Fire Missile", DefaultPath, m => Plugin.Logger.LogWarning(m));
            string json = LauncherConfig.FireMissileBinding.Value;
            if (!string.IsNullOrEmpty(json))
            {
                try { Action.LoadBindingOverridesFromJson(json, true); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Fire missile key binding could not be loaded ({e.Message}); using 6."); }
            }
            Action.Enable();
            savedJson = json;
        }

        /// <summary>Pressed this frame; also stores a rebind made in the Controls menu.</summary>
        internal static bool Pressed()
        {
            Ensure();
            try
            {
                string json = Action.SaveBindingOverridesAsJson();
                if (json != null && json != savedJson) { savedJson = json; LauncherConfig.FireMissileBinding.Value = json; }
            }
            catch { }
            return Action.WasPressedThisFrame();
        }
    }
}
