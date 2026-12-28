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
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Air filter module: a fixed-size part linked to the nearest engine of any kind. While it works the engine makes
    /// more power (config share, scaled down with the filter's lost HP; nothing once destroyed). Several filters on one
    /// engine do not stack: the best one counts.
    /// </summary>
    internal static class AirFilters
    {
        internal static ConfigEntry<float> PowerGain;

        internal static void Bind(ConfigFile cfg)
        {
            PowerGain = cfg.Bind("Air filter", "Power gain", 0.05f, "Extra engine power with a working air filter (0.05 = +5%).");
        }

        private static readonly Dictionary<IntPtr, List<ModuleInfo>> byEngine = new();   // engine behaviour
        private static readonly HashSet<IntPtr> linked = new();

        internal static void Link(VehicleRecord v)
        {
            if (linked.Contains(v.Register.Pointer)) return;
            foreach (var m in v.OfKind(ModuleKind.Engine)) if (m.Behaviour == IntPtr.Zero) return;
            linked.Add(v.Register.Pointer);
            foreach (var f in v.OfKind(ModuleKind.AirFilter))
            {
                ModuleInfo best = null; float bestD = float.MaxValue;
                foreach (var e in v.OfKind(ModuleKind.Engine))
                {
                    float d = (e.Component.transform.position - f.Component.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = e; }
                }
                if (best == null) { Plugin.Verb("Air filter: no engine to link."); continue; }
                if (!byEngine.TryGetValue(best.Behaviour, out var list)) byEngine[best.Behaviour] = list = new();
                list.Add(f);
                Plugin.Verb($"Air filter linked to {best.Name} ({Mathf.Sqrt(bestD):0.00} m).");
            }
        }

        internal static void Forget(VehicleRecord v)
        {
            linked.Remove(v.Register.Pointer);
            List<IntPtr> dead = null;
            foreach (var kv in byEngine) if (kv.Value.Count > 0 && kv.Value[0].Vehicle == v) (dead ??= new()).Add(kv.Key);
            if (dead != null) foreach (var k in dead) byEngine.Remove(k);
        }

        /// <summary>Engine torque multiplier from its air filter (1 without one).</summary>
        internal static float PowerFactor(ModuleInfo engine)
        {
            if (engine.Behaviour == IntPtr.Zero || !byEngine.TryGetValue(engine.Behaviour, out var list)) return 1f;
            float best = 0f;
            foreach (var f in list) best = Mathf.Max(best, f.Performance);
            return 1f + PowerGain.Value * best;
        }

        // ---- designer ----------------------------------------------------------------------------------------

        /// <summary>The engine this filter will link to in battle (nearest), or null.</summary>
        internal static EngineBlueprint EngineOf(Radio filter, VehicleObject any)
        {
            CombustionEngine best = null; float bestD = float.MaxValue;
            foreach (var c in Cooling.Components(any))
            {
                var ce = c.TryCast<CombustionEngine>();
                if (ce == null) continue;
                float d = (ce.transform.position - filter.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = ce; }
            }
            return best != null ? FuelTypes.EngineBp(best) : null;
        }

        private static readonly Color Warn = new(0.9f, 0.45f, 0.35f, 1f);

        [HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
            {
                try
                {
                    var target = __instance.target;
                    if (layout == null || Parts.OfGuid(target?.GUID)?.Kind != ModuleKind.AirFilter) return;
                    var r = target.GetComponentInChildren<Radio>(true);
                    var bp = r == null ? null : EngineOf(r, target);
                    var d = new IGUIElementDrawer(layout.Pointer);
                    layout.BeginDropdown("Air filter", true, null);
                    if (bp == null) d.InfoField("Engine: none", 1, Warn);
                    else
                    {
                        d.InfoField($"Engine: {FuelTypes.EngineName(bp)}", 1);
                        d.InfoField($"Power: +{PowerGain.Value * 100f:F0}%", 1);
                    }
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Air filter panel failed: {e.Message}"); }
            }
        }
    }
}
