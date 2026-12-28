using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Engines.Editor;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Modules;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Events.Fires;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Engine cooling. Every liquid-cooled engine has a required cooling: its heat rating (peak power x waste factor, kW).
    /// Radials are air cooled and need none. Radiators are resizable; each one sheds cooling in proportion to its volume
    /// (x its performance), and all the radiators on a vehicle serve all its engines.
    /// In battle the coolant heats when the engines make more heat (required cooling x load) than the radiators shed, and
    /// cools when they shed more. Coolant 0 is normal, 1 overheating, 2 the limit. Above 1 the engines lose power; above
    /// 1.5 they take damage; at the limit they may catch fire.
    /// </summary>
    internal static class Cooling
    {
        internal static ConfigEntry<float> PerCubicMetre, WarmSeconds, IdleLoad, OverheatedPower, DamagePerSecond, FireChance, FireSeconds;
        internal static ConfigEntry<bool> NoRadiatorOverheats;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Cooling";
            PerCubicMetre = cfg.Bind(s, "Radiator cooling per m3", 12000f, "kW of cooling per cubic metre of radiator.");
            WarmSeconds = cfg.Bind(s, "Overheat time", 90f, "Seconds from normal to overheating at full load with no cooling.");
            IdleLoad = cfg.Bind(s, "Idle heat share", 0.2f, "Heat a running engine makes at idle, as a share of full load.");
            OverheatedPower = cfg.Bind(s, "Power at the limit", 0.5f, "Engine power at the overheat limit, as a share of full.");
            DamagePerSecond = cfg.Bind(s, "Overheat damage per second", 0.02f, "Share of engine HP lost per second at the limit (from halfway there).");
            FireChance = cfg.Bind(s, "Overheat fire chance per second", 0.05f, "Chance per second of an engine fire at the limit.");
            FireSeconds = cfg.Bind(s, "Overheat fire duration", 20f, "Seconds an overheat fire burns.");
            NoRadiatorOverheats = cfg.Bind(s, "Vehicles without radiators overheat", true, "Off: a vehicle with no radiator at all never overheats (older designs).");
        }

        // ---- values ---------------------------------------------------------------------------------------

        /// <summary>Required cooling (kW) of an engine blueprint (designer); 0 for an air-cooled radial.</summary>
        internal static float Required(EngineBlueprint bp)
        {
            if (bp == null || IsRadial(bp)) return 0f;
            return EngineOptions.PeakKw(bp) * Heat.WasteOf(bp);
        }

        internal static bool IsRadial(EngineBlueprint bp) => bp != null && Turbine.Get(bp) == null && (int)bp.EngineLayout == 3;

        /// <summary>Required cooling (kW) of an engine in battle; 0 for an air-cooled radial.</summary>
        internal static float Required(ModuleInfo m) =>
            Heat.EngineInfo(m.Behaviour, out _, out bool radial) && !radial ? Heat.RatingOf(m) : 0f;

        /// <summary>Cooling (kW) of a radiator at its current size, when whole.</summary>
        internal static float Capacity(Radio r)
        {
            if (r == null) return 0f;
            var s = Era.WorldSize(r);
            return Mathf.Abs(s.x * s.y * s.z) * PerCubicMetre.Value;
        }

        // ---- battle ---------------------------------------------------------------------------------------

        // EngineBehaviour: angular speed 0x28, generated torque 0x34.
        private const int EbSpeed = 0x28, EbTorque = 0x34;
        private static readonly System.Random rng = new();

        internal static void Tick(VehicleRecord v, float dt)
        {
            float heat = 0f, need = 0f, cool = 0f;
            bool radiators = false;
            foreach (var m in v.Modules)
            {
                if (m.Kind == ModuleKind.Radiator)
                {
                    radiators = true;
                    cool += Capacity(m.Component?.TryCast<Radio>()) * m.Performance;
                }
                else if (m.Kind == ModuleKind.Engine && m.Behaviour != IntPtr.Zero)
                {
                    float req = Required(m);
                    if (req <= 0f) continue;
                    need += req;
                    heat += req * Load(m);
                }
            }
            if (need <= 0f || (!radiators && !NoRadiatorOverheats.Value)) { v.Coolant = 0f; return; }

            float before = v.Coolant;
            v.Coolant = Mathf.Clamp(v.Coolant + (heat - cool) / need / Mathf.Max(1f, WarmSeconds.Value) * dt, 0f, 2f);
            if (before < 1f && v.Coolant >= 1f) Plugin.Verb($"Overheating: heat {heat:F0} kW, cooling {cool:F0} kW.");
            if (v.Coolant <= 1.5f) return;

            // Damage from halfway to the limit, fire at the limit.
            float k = (v.Coolant - 1.5f) / 0.5f;
            v.FireWait -= dt;
            foreach (var m in v.Modules)
            {
                if (m.Kind != ModuleKind.Engine || m.Pool == null || Required(m) <= 0f) continue;
                var p = m.Pool.Pointer;
                float max = Raw.F(p, Raw.PoolMax), cur = Raw.F(p, Raw.PoolCurrent);
                if (cur > 0f && max > 0f)
                {
                    Raw.F(p, Raw.PoolCurrent, Mathf.Max(0f, cur - DamagePerSecond.Value * k * max * dt));
                    m.Pool.MarkHealthModified();
                }
                if (v.Coolant >= 2f && v.FireWait <= 0f)
                {
                    v.FireWait = 1f;
                    if (rng.NextDouble() < FireChance.Value) StartFire(m);
                }
            }
        }

        /// <summary>0..1: the engine's output as a share of its peak; the idle share while it turns over.</summary>
        private static float Load(ModuleInfo m)
        {
            if (!Heat.EngineInfo(m.Behaviour, out float peakKw, out _) || peakKw <= 0f) return 0f;
            float speed = Raw.F(m.Behaviour, EbSpeed), torque = Raw.F(m.Behaviour, EbTorque);
            if (speed <= 1f) return 0f;
            return Mathf.Clamp(speed * torque / (peakKw * 1000f), IdleLoad.Value, 1f);
        }

        private static void StartFire(ModuleInfo m)
        {
            try
            {
                var beh = new EngineBehaviour(m.Behaviour);
                var h = beh.FireStarted;
                if (h == null) return;
                h.Invoke(beh, new FireStartEventArgs(FireSeconds.Value));
                Plugin.Verb("Overheat: engine fire.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Overheat fire failed: {e.Message}"); }
        }

        /// <summary>Engine power factor from overheating: 1 up to overheating, down to the limit's share at the limit.</summary>
        internal static float PowerFactor(ModuleInfo m)
        {
            var v = m.Vehicle;
            if (v == null || v.Coolant <= 1f || Required(m) <= 0f) return 1f;
            return Mathf.Lerp(1f, OverheatedPower.Value, Mathf.Clamp01(v.Coolant - 1f));
        }

        // ---- designer -------------------------------------------------------------------------------------

        internal static IEnumerable<VehicleComponent> Components(VehicleObject any)
        {
            var items = any?.reader?.Items;
            if (items == null) yield break;
            int count = new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
            for (int i = 0; i < count; i++)
            {
                var comps = items[i]?.behaviours;
                if (comps == null) continue;
                foreach (var c in comps) if (c != null) yield return c;
            }
        }

        /// <summary>0..1: recuperator coverage of the vehicle's turbines (designer), as Recuperator.Effect in battle.</summary>
        private static float Recuperation(VehicleObject any)
        {
            if (any == null) return 0f;
            float have = 0f, need = 0f;
            foreach (var c in Components(any))
            {
                var r = c.TryCast<Radio>();
                if (r != null)
                {
                    if (Parts.Of(r)?.Kind == ModuleKind.Recuperator) { var s = Era.WorldSize(r); have += Mathf.Abs(s.x * s.y * s.z); }
                    continue;
                }
                var ce = c.TryCast<CombustionEngine>();
                var t = ce != null ? Turbine.Get(FuelTypes.EngineBp(ce)) : null;
                if (t != null) need += Recuperator.NeededVolume(t.PowerKw);
            }
            return need > 0f ? Mathf.Clamp01(have / need) : 0f;
        }

        /// <summary>Required cooling of an engine blueprint on a vehicle: a turbine's falls with recuperator coverage.</summary>
        private static float Required(EngineBlueprint bp, float recup)
        {
            float req = Required(bp);
            return bp != null && Turbine.Get(bp) != null ? req * Recuperator.HeatScale(recup) : req;
        }

        /// <summary>The vehicle's radiator cooling and its engines' required cooling (designer).</summary>
        private static void Totals(VehicleObject any, out float cooling, out float required, List<(string, float, bool)> engines)
        {
            cooling = 0f; required = 0f;
            float recup = Recuperation(any);
            var turbos = Turbochargers.Design(any);
            foreach (var c in Components(any))
            {
                var r = c.TryCast<Radio>();
                if (r != null)
                {
                    if (Parts.Of(r)?.Kind == ModuleKind.Radiator) cooling += Capacity(r);
                    continue;
                }
                var ce = c.TryCast<CombustionEngine>();
                if (ce == null) continue;
                var bp = FuelTypes.EngineBp(ce);
                float req = Required(bp, recup) * Turbochargers.DesignHeat(turbos, ce);
                required += req;
                engines?.Add((FuelTypes.EngineName(bp), req, IsRadial(bp)));
            }
        }

        private static readonly Color Short = new(0.9f, 0.45f, 0.35f, 1f);

        private static void Line(IGUIElementDrawer d, string text, bool warn)
        {
            if (warn) d.InfoField(text, 1, Short);
            else d.InfoField(text, 1);
        }

        [HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
        internal static class RadiatorPanelPatch
        {
            private static VehicleObjectEditor shown;
            private static float shownCooling = -1f;

            /// <summary>Every frame: redraws the open radiator panel when its cooling changes (resizing).</summary>
            internal static void Tick()
            {
                if (shown == null) return;
                try
                {
                    var target = shown.target;
                    if (target == null || Parts.OfGuid(target.GUID)?.Kind != ModuleKind.Radiator) { shown = null; return; }
                    float c = Capacity(target.GetComponentInChildren<Radio>(true));
                    if (Mathf.Abs(c - shownCooling) > 0.5f) { shownCooling = c; shown.RequestRedraw(); }
                }
                catch { shown = null; }
            }

            private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
            {
                try
                {
                    var target = __instance.target;
                    if (layout == null || Parts.OfGuid(target?.GUID)?.Kind != ModuleKind.Radiator) return;
                    var r = target.GetComponentInChildren<Radio>(true);
                    var engines = new List<(string, float, bool)>();
                    Totals(target, out float cooling, out float required, engines);
                    shown = __instance; shownCooling = Capacity(r);
                    var d = new IGUIElementDrawer(layout.Pointer);
                    layout.BeginDropdown("Cooling", true, null);
                    d.InfoField($"Cooling: {Capacity(r):F0} kW", 1);
                    Line(d, $"Vehicle cooling: {cooling:F0} / {required:F0} kW", cooling < required);
                    foreach (var (name, req, radial) in engines)
                        d.InfoField(radial ? $"{name}: air cooled" : $"{name}: {req:F0} kW", 1);
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Radiator panel failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(EnginePropertyDrawer), nameof(EnginePropertyDrawer.DisplayPhysical))]
        internal static class EnginePanelPatch
        {
            private static void Postfix(EnginePropertyDrawer __instance, IGUILayout layout)
            {
                try
                {
                    var bp = __instance.properties?.Target;
                    if (bp == null || layout == null) return;
                    var d = new IGUIElementDrawer(layout.Pointer);
                    if (IsRadial(bp)) { d.InfoField("Air cooled", 1); return; }
                    var veh = Turbine.EditorOf(__instance)?.Component?.VehicleObject;
                    var ce = Turbine.EditorOf(__instance)?.Component?.TryCast<CombustionEngine>();
                    float turbo = veh != null ? Turbochargers.DesignHeat(Turbochargers.Design(veh), ce) : 1f;
                    d.InfoField($"Required cooling: {Required(bp, Recuperation(veh)) * turbo:F0} kW", 1);
                    if (veh == null) return;
                    Totals(veh, out float cooling, out float required, null);
                    Line(d, $"Vehicle cooling: {cooling:F0} / {required:F0} kW", cooling < required);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine cooling panel failed: {e.Message}"); }
            }
        }
    }
}
