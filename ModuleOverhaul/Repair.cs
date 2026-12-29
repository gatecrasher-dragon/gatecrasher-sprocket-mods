using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Gameplay.VehicleControl;
using Sprocket.Vehicles.Powertrains;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ModuleOverhaul
{
    /// <summary>
    /// Repair (design §1.3). Started by the player (repair key) or, later, by the AI as a special task (it never
    /// cancels). While repairing the vehicle can't drive. Every living crew member except the gunner repairs one
    /// module at a time in priority order, up to the Working threshold. Options > Gameplay > Module repair decides
    /// what can be repaired. Not yet: the gunner taking over loading while the loader repairs.
    /// </summary>
    internal static class Repair
    {
        internal static ConfigEntry<string> Key;
        internal static ConfigEntry<string> Binding;
        internal static ConfigEntry<float> RatePerCrew, DestroyedRateFactor;
        private static InputAction action;
        private static VehicleController controller;
        private static float controllerSearch;

        internal static string Message;
        internal static float MessageUntil;

        private static readonly ModuleKind[] priority =
        {
            ModuleKind.Engine, ModuleKind.Transmission, ModuleKind.Tracks, ModuleKind.TraverseMotor,
            ModuleKind.LayingDrive, ModuleKind.Cannon, ModuleKind.Rangefinder, ModuleKind.Radio, ModuleKind.FuelTank, ModuleKind.AmmoRack, ModuleKind.Other,
        };

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Repair";
            Key = cfg.Bind(s, "Repair key", "<Keyboard>/r", "Default Input System path of the key that starts / cancels a repair.");
            Binding = cfg.Bind(s, "Repair key binding overrides", "", "Saved by the mod when the Repair key is rebound under Options > Controls. Clear it to go back to the default.");
            RatePerCrew = cfg.Bind(s, "Rate per crew member", 0.02f, "Fraction of a module's max HP repaired per second by each repairing crew member.");
            DestroyedRateFactor = cfg.Bind(s, "Destroyed rate factor", 0.25f, "Repair speed on Destroyed modules (Full repair only), relative to Damaged.");
        }

        // ---- API for the player key and (later) the AI ----

        internal static bool NeedsRepair(VehicleRecord v) => NextTarget(v) != null;

        internal static bool Start(VehicleRecord v)
        {
            if (v == null || v.Repairing) return false;
            if (Plugin.Repair.Value == RepairMode.NoRepair) { Say("Repairs are disabled (Options > Gameplay)."); return false; }
            if (NextTarget(v) == null) { Say("Nothing to repair."); return false; }
            v.Repairing = true;
            v.RepairStarted = Time.time;
            Plugin.Verb("Repair started.");
            return true;
        }

        internal static void Cancel(VehicleRecord v, string why)
        {
            if (v == null || !v.Repairing) return;
            v.Repairing = false;
            Say(why);
            Plugin.Verb($"Repair ended: {why}");
        }

        // ---- per frame ----

        internal static InputAction Action => action;
        private static string savedJson;

        /// <summary>The repair key's action, rebound under Options > Controls (the override is kept in the config).</summary>
        internal static void EnsureAction()
        {
            if (action != null) return;
            try
            {
                action = ModKeys.Make("Repair", Key.Value, m => Plugin.Logger.LogWarning(m));
                if (!string.IsNullOrEmpty(Binding.Value))
                {
                    try { action.LoadBindingOverridesFromJson(Binding.Value, true); }
                    catch (Exception e) { Plugin.Logger.LogWarning($"Repair key binding could not be loaded ({e.Message}); using the default."); }
                }
                action.Enable();
                savedJson = Binding.Value;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Repair key unavailable: {e.Message}"); action = null; }
        }

        internal static string KeyName() => action != null ? ModKeys.Name(action, "R") : "R";

        /// <summary>Player key, from the HUD's Update.</summary>
        internal static void PollInput()
        {
            EnsureAction();
            if (action == null) return;
            try
            {
                string json = action.SaveBindingOverridesAsJson();
                if (json != null && json != savedJson) { savedJson = json; Binding.Value = json; }
            }
            catch { }
            if (!action.WasPressedThisFrame()) return;
            var v = PlayerVehicle();
            if (v == null) return;
            if (v.Repairing) Cancel(v, "Repair cancelled.");
            else if (Start(v)) Say("Repairing...");
        }

        internal static void Tick(VehicleRecord v, float dt)
        {
            if (!v.Repairing) return;
            if (Plugin.Repair.Value == RepairMode.NoRepair) { Cancel(v, "Repairs are disabled."); return; }
            var target = NextTarget(v);
            if (target == null) { Cancel(v, "Repair complete."); return; }

            int crew = 0;
            foreach (var m in v.OfKind(ModuleKind.Crew)) if (m.Fraction > 0f) crew++;
            int repairers = Math.Max(0, crew - 1); // the gunner never leaves the gun
            if (repairers == 0) { Cancel(v, "No crew free to repair."); return; }

            var p = target.Pool.Pointer;
            float max = Raw.F(p, Raw.PoolMax), cur = Raw.F(p, Raw.PoolCurrent);
            float rate = RatePerCrew.Value * repairers * (cur <= 0f ? DestroyedRateFactor.Value : 1f);
            float goal = max * ModuleRules.DamagedBelow.Value;
            if (target.Kind == ModuleKind.Rangefinder) // fixed time from nothing to working, whatever the crew
                rate = ModuleRules.DamagedBelow.Value / Mathf.Max(0.1f, Rangefinders.RepairSeconds.Value);
            float next = Mathf.Min(goal, cur + rate * max * dt);
            if (next <= cur) return;
            Raw.F(p, Raw.PoolCurrent, next);
            target.Pool.MarkHealthModified();
            if (cur <= 0f || next >= goal) Plugin.Verb($"Repair: {target.Name} {cur / max:P0} -> {next / max:P0}.");
        }

        private static ModuleInfo NextTarget(VehicleRecord v)
        {
            bool full = Plugin.Repair.Value == RepairMode.FullRepair;
            if (Plugin.Repair.Value == RepairMode.NoRepair) return null;
            float goal = ModuleRules.DamagedBelow.Value;
            foreach (var k in priority)
                foreach (var m in v.OfKind(k))
                {
                    float f = m.Fraction;
                    if (f >= goal - 0.0005f) continue;
                    if (f <= 0f && !full) continue;
                    return m;
                }
            return null;
        }

        internal static VehicleRecord PlayerVehicle()
        {
            try
            {
                if ((controller == null || controller.WasCollected) && Time.unscaledTime - controllerSearch > 2f)
                {
                    controllerSearch = Time.unscaledTime;
                    controller = UnityEngine.Object.FindObjectOfType<VehicleController>();
                }
                var go = controller != null && !controller.WasCollected ? controller.ControlledVehicleGameObject : null;
                if (go == null) return null;
                var root = go.transform.root.gameObject;
                foreach (var v in Registry.Vehicles.Values)
                    if (v.Root != null && v.Root.Pointer == root.Pointer) return v;
            }
            catch { }
            return null;
        }

        internal static void Say(string text)
        {
            Message = text;
            MessageUntil = Time.unscaledTime + 3f;
        }
    }

    /// <summary>A repairing vehicle can't move: drive inputs are zeroed before the powertrain reads them.</summary>
    [HarmonyPatch(typeof(PowertrainBehaviour), nameof(PowertrainBehaviour.FixedUpdate))]
    internal static class RepairHoldPatch
    {
        // PowertrainBehaviour: throttleTarget 0x18, steerTarget 0x1C, Engine 0x60.
        private static void Prefix(PowertrainBehaviour __instance)
        {
            var engine = Raw.P(__instance.Pointer, 0x60);
            if (engine == IntPtr.Zero || !Registry.ByBehaviour.TryGetValue(engine, out var m)) return;
            if (m.Vehicle == null || !m.Vehicle.Repairing) return;
            Raw.F(__instance.Pointer, 0x18, 0f);
            Raw.F(__instance.Pointer, 0x1C, 0f);
        }
    }

    /// <summary>Key polling and the on-screen repair / power lines.</summary>
    public class ModuleHud : MonoBehaviour
    {
        public ModuleHud(IntPtr ptr) : base(ptr) { }

        private GUIStyle style;
        private bool failed, iconsDone;
        private float nextIconTry;

        private void LateUpdate()
        {
            EraBurst.TryHook();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double t0 = 0, t1, t2, t3, t4, t5, t6;
            try { DestroyedLooks.Tick(); } catch { }
            t1 = clock.Elapsed.TotalMilliseconds;
            try { RangefinderLook.Tick(); } catch { }
            t2 = clock.Elapsed.TotalMilliseconds;
            try { ModelLook.Tick(); } catch { }
            try { FuelTankLook.Tick(); } catch { }
            try { AutoloaderLook.Tick(); } catch { }
            try { AutoloaderPlace.Tick(); } catch { }
            try { BustleLook.Tick(); } catch { }
            try { Cooling.RadiatorPanelPatch.Tick(); } catch { }
            try { Turbochargers.PanelPatch.Tick(); } catch { }
            try { TurbineModel.Tick(); } catch (Exception e) { Plugin.Logger.LogError($"Turbine look failed: {e.Message}"); }
            try { PistonModel.Tick(); } catch (Exception e) { Plugin.Logger.LogError($"Piston engine look failed: {e.Message}"); }
            try { TransmissionLook.Tick(); } catch (Exception e) { Plugin.Logger.LogError($"Transmission look failed: {e.Message}"); }
            t3 = clock.Elapsed.TotalMilliseconds;
            try { BakedLook.Pump(); } catch { }
            t4 = clock.Elapsed.TotalMilliseconds;
            try { EraTileLook.Tick(); } catch { }
            t5 = clock.Elapsed.TotalMilliseconds;
            try { Era.Flush(); }
            catch (Exception e) { Plugin.Logger.LogError($"ERA flush failed: {e.Message}"); }
            t6 = clock.Elapsed.TotalMilliseconds;
            if (t6 > 8.0 && hitchLogs < 40)   // diagnostic: a long frame of ours
            {
                hitchLogs++;
                Plugin.Verb($"Hitch (Module Overhaul): {t6:0.0} ms: destroyed looks {t1 - t0:0.0}, rangefinder {t2 - t1:0.0}, models {t3 - t2:0.0}, bake pump {t4 - t3:0.0}, ERA looks {t5 - t4:0.0}, ERA set-off {t6 - t5:0.0}.");
            }
        }

        private static int hitchLogs;

        private void Update()
        {
            AutoloaderOverlay.Tick();
            if (failed) return;
            if (!iconsDone && Time.unscaledTime > nextIconTry)
            {
                nextIconTry = Time.unscaledTime + 2f;
                iconsDone = Parts.RegisterIcons();
            }
            try { LaserWarning.Tick(); } catch { }
            try { SmokeLaunchers.Tick(); } catch (Exception e) { Plugin.Logger.LogError($"Smoke launchers: {e.Message}"); }
            try { Repair.PollInput(); }
            catch (Exception e) { failed = true; Plugin.Logger.LogError($"Module HUD stopped: {e}"); }
        }

        private void OnGUI()
        {
            if (failed) return;
            LaunchProgress.Draw("ModuleOverhaul", s => Plugin.Logger.LogInfo(s));
            AutoloaderOverlay.Draw();
            try
            {
                if (Event.current == null || Event.current.type != EventType.Repaint) return;
                try { LaserWarning.Draw(); } catch { }
                var v = Repair.PlayerVehicle();
                var lines = new List<string>();
                if (v != null && v.Repairing)
                {
                    lines.Add($"Repairing ({Time.time - v.RepairStarted:0} s) - press {Repair.KeyName()} to stop");
                }
                if (v != null && !Power.Has(v)) lines.Add("No electrical power");
                if (Repair.Message != null && Time.unscaledTime < Repair.MessageUntil) lines.Add(Repair.Message);
                if (lines.Count == 0) return;

                if (style == null)
                {
                    style = new GUIStyle { fontSize = 16 };
                    style.normal.textColor = new Color(1f, 0.85f, 0.3f);
                }
                float y = Screen.height * 0.72f;
                foreach (var l in lines)
                {
                    GUI.Label(new Rect(Screen.width * 0.5f - 200f, y, 400f, 24f), l, style);
                    y += 22f;
                }
            }
            catch (Exception e) { failed = true; Plugin.Logger.LogError($"Module HUD drawing stopped: {e}"); }
        }
    }
}
