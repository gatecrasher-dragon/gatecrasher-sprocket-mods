using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>Electric state of one vehicle (design §3).</summary>
    internal sealed class PowerState
    {
        internal float CapacityKj;     // sum of working batteries
        internal float ChargeKj;
        internal bool Initialised;
        internal bool TraverseMoving;  // set by the traverse patch this frame
        internal bool EngineRunning;
        internal bool Blocking;        // the engine restart is being held by us
        internal byte SavedReason;
        internal float DrawKw;
    }

    /// <summary>
    /// Battery pool and electric draw. Until the Battery part exists every vehicle gets one implicit battery
    /// (config), so "battery required" is not enforced yet. While the engine runs the pool stays full; when it
    /// doesn't, electric parts drain it; at zero they fail and a stopped engine can't be restarted.
    /// </summary>
    internal static class Power
    {
        internal static ConfigEntry<bool> RequireBattery;
        internal static ConfigEntry<float> ImplicitBatteryKwh, BatteryKwh, ChargeKw, FcsKw, RadioKw, TraverseKw, TraverseIdleKw;

        // EngineBehaviour: state 0x1C (4 = Running), shutdownReason 0x1E (4 Stalled, 8 Destroyed).
        private const int EbState = 0x1C, EbReason = 0x1E;
        private const byte Running = 4, Stalled = 4, Destroyed = 8;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Electrics";
            ImplicitBatteryKwh = cfg.Bind(s, "Implicit battery (kWh)", 2f,
                "Battery capacity every vehicle gets until Battery parts are placeable. 0 = vehicles have no power.");
            BatteryKwh = cfg.Bind(s, "Battery capacity (kWh)", 2f, "Capacity of each battery in a Battery part.");
            ChargeKw = cfg.Bind(s, "Charging rate (kW)", 3f, "What a running engine puts back into the pool, however many batteries.");
            RequireBattery = cfg.Bind(s, "Battery required", true, "A vehicle without a Battery part is invalid in the designer.");
            FcsKw = cfg.Bind(s, "FCS draw (kW)", 0.2f, "");
            RadioKw = cfg.Bind(s, "Radio draw (kW)", 0.1f, "");
            TraverseKw = cfg.Bind(s, "Traverse motor draw while moving (kW)", 2f, "");
            TraverseIdleKw = cfg.Bind(s, "Traverse motor idle draw (kW)", 0.05f, "");
        }

        private static float CellsOf(ModuleInfo m)
        {
            try
            {
                var d = Parts.Of(m.Component);
                var r = m.Component?.TryCast<Sprocket.Vehicles.Radios.Radio>();
                return d == null ? 1 : r != null ? Parts.BatteriesIn(d, Era.WorldSize(r)) : Models.BatteryModel.Batteries(d.Bat);
            }
            catch { return 1; }
        }

        internal static bool Has(VehicleRecord v) => v != null && v.Power.CapacityKj > 0f && v.Power.ChargeKj > 0f;

        internal static void Tick(VehicleRecord v, float dt)
        {
            var p = v.Power;
            // Capacity = working batteries; a destroyed one leaves the pool with its share of the charge (the
            // rescale below). A vehicle with no Battery part at all gets the implicit one until "battery required"
            // is enforced in the designer.
            float fitted = 0f, working = 0f; // batteries, not parts: a pair or stack holds two
            foreach (var m in v.OfKind(ModuleKind.Battery))
            {
                if (m.Cells <= 0) m.Cells = CellsOf(m);
                fitted += m.Cells;
                if (m.Fraction > 0f) working += m.Cells;
            }
            float cap = fitted <= 0f ? ImplicitBatteryKwh.Value * 3600f : working * BatteryKwh.Value * 3600f;
            if (!p.Initialised)
            {
                p.CapacityKj = cap;
                p.ChargeKj = cap;
                p.Initialised = true;
            }
            else if (Math.Abs(cap - p.CapacityKj) > 0.01f)
            {
                p.ChargeKj = p.CapacityKj > 0f ? p.ChargeKj * cap / p.CapacityKj : 0f;
                p.CapacityKj = cap;
            }

            p.EngineRunning = false;
            foreach (var m in v.OfKind(ModuleKind.Engine))
                if (m.Behaviour != IntPtr.Zero && Raw.B(m.Behaviour, EbState) == Running) p.EngineRunning = true;

            float draw = 0f;
            foreach (var m in v.Modules)
            {
                if (m.Fraction <= 0f) continue;
                if (m.Kind == ModuleKind.Radio) draw += RadioKw.Value;
                else if (m.Kind == ModuleKind.TraverseMotor) draw += TraverseIdleKw.Value;
                else if (m.Kind == ModuleKind.Fcs && Fcs.Powered(Fcs.TypeOf(m))) draw += FcsKw.Value; // mechanical: none
                else if (m.Kind == ModuleKind.Rangefinder) draw += Rangefinders.DrawKw(m);
                else if (m.Kind == ModuleKind.LaserWarning) draw += LaserWarning.DrawKw.Value;
                else if (m.Kind == ModuleKind.ApsRadar) draw += Aps.RadarKw.Value;
                else if (m.Kind == ModuleKind.ApsControl) draw += Aps.ControlKw.Value;
                else if (m.Kind == ModuleKind.ApsLauncher) draw += Aps.LauncherKw.Value;
                else if (m.Kind == ModuleKind.Autoloader) draw += AutoloaderLook.DrawKw(m);
                else if (m.Kind == ModuleKind.BustleAutoloader) draw += BustleLook.DrawKw(m);
            }
            if (p.TraverseMoving) draw += TraverseKw.Value;
            draw += Stabilisers.DrawKw(v);
            draw += ElevationBooster.DrawKw(v);
            p.TraverseMoving = false;
            p.DrawKw = draw;

            bool before = Has(v);
            float net = (p.EngineRunning ? ChargeKw.Value : 0f) - draw; // the charge rate is fixed, whatever the capacity
            p.ChargeKj = Mathf.Clamp(p.ChargeKj + net * dt, 0f, p.CapacityKj);
            bool after = Has(v);
            if (before != after) Plugin.Verb($"Vehicle power {(after ? "restored" : "lost")} (charge {p.ChargeKj / 3600f:0.###} kWh).");
        }

        /// <summary>
        /// Called before each EngineBehaviour.Update. No power: a stopped engine's shutdown reason is held at
        /// Destroyed, which blocks the key, the stall auto-restart and the spawn start (research-health.md §restart).
        /// A repaired engine whose reason is still Destroyed gets Stalled, so it restarts on throttle.
        /// </summary>
        internal static void EngineGate(ModuleInfo m)
        {
            var v = m.Vehicle;
            var p = v.Power;
            var b = m.Behaviour;
            bool running = Raw.B(b, EbState) == Running;
            bool powered = Has(v);

            if (!powered && !running && !p.Blocking)
            {
                p.SavedReason = Raw.B(b, EbReason);
                p.Blocking = true;
                Raw.B(b, EbReason, Destroyed);
                Plugin.Verb($"{m.Name}: no power, restart blocked.");
            }
            else if (p.Blocking && (powered || running))
            {
                p.Blocking = false;
                Raw.B(b, EbReason, p.SavedReason);
                Plugin.Verb($"{m.Name}: power back, restart allowed.");
            }

            if (!p.Blocking && !running && Raw.B(b, EbReason) == Destroyed && m.Fraction > 0f)
            {
                Raw.B(b, EbReason, Stalled);
                Plugin.Verb($"{m.Name}: repaired, can be restarted.");
            }
        }
    }
}
