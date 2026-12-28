using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Engines.Editor;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Designer: an engine's true power, with the engine modules that change it in battle counted in (its
    /// turbochargers and its air filter). The engine panel lists the base power, each module's gain and the true power,
    /// and the game's power preview is scaled by the same factor (EngineOptions.PowerAtRpmPatch reads Boost).
    /// The factor is kept per engine blueprint and the preview is redrawn whenever it changes (a turbo moved, resized,
    /// added or removed while the panel is open).
    /// </summary>
    internal static class EnginePower
    {
        private const float HpPerKw = 1.34102f;
        private static readonly Dictionary<IntPtr, float> boostOf = new();   // engine blueprint -> power factor

        /// <summary>The power factor the preview of this blueprint is drawn with (1 when none is known).</summary>
        internal static float Boost(EngineBlueprint bp) =>
            bp != null && boostOf.TryGetValue(bp.Pointer, out float b) && b > 0f ? b : 1f;

        /// <summary>Air filter gain on this engine in the designer: any filter whose nearest engine it is.</summary>
        internal static float FilterFactor(VehicleObject any, CombustionEngine ce)
        {
            if (any == null || ce == null) return 1f;
            var engines = new List<CombustionEngine>();
            var filters = new List<Radio>();
            foreach (var c in Cooling.Components(any))
            {
                var e = c.TryCast<CombustionEngine>();
                if (e != null) { engines.Add(e); continue; }
                if (Parts.Of(c)?.Kind != ModuleKind.AirFilter) continue;
                var r = c.TryCast<Radio>();
                if (r != null) filters.Add(r);
            }
            foreach (var f in filters)
            {
                CombustionEngine best = null; float bestD = float.MaxValue;
                foreach (var e in engines)
                {
                    float d = (e.transform.position - f.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = e; }
                }
                if (best != null && best.Pointer == ce.Pointer) return 1f + AirFilters.PowerGain.Value;
            }
            return 1f;
        }

        [HarmonyPatch(typeof(EnginePropertyDrawer), nameof(EnginePropertyDrawer.DisplayPhysical))]
        internal static class PanelPatch
        {
            private static void Postfix(EnginePropertyDrawer __instance, IGUILayout layout)
            {
                try
                {
                    var bp = __instance.properties?.Target;
                    if (bp == null || layout == null) return;
                    var ed = Turbine.EditorOf(__instance);
                    var ce = ed?.Component?.TryCast<CombustionEngine>();
                    var veh = ed?.Component?.VehicleObject;
                    float turbo = 1f, filter = 1f;
                    if (veh != null && ce != null)
                    {
                        foreach (var l in Turbochargers.Design(veh))
                            if (l.Engine.Pointer == ce.Pointer) { turbo = Turbochargers.PowerOf(l.K, 0f); break; }
                        filter = FilterFactor(veh, ce);
                    }
                    float boost = turbo * filter;
                    bool changed = !boostOf.TryGetValue(bp.Pointer, out float was) || Mathf.Abs(was - boost) > 0.0005f;
                    boostOf[bp.Pointer] = boost;
                    if (changed) Turbine.RefreshPreview(__instance, bp);   // the preview curve follows

                    float baseKw = EngineOptions.PeakKw(bp);
                    var d = new IGUIElementDrawer(layout.Pointer);
                    d.InfoField($"Base power: {baseKw * HpPerKw:F0} hp", 1);
                    if (turbo > 1.0005f) d.InfoField($"Turbocharger: +{(turbo - 1f) * 100f:F0}%", 1);
                    if (filter > 1.0005f) d.InfoField($"Air filter: +{(filter - 1f) * 100f:F0}%", 1);
                    d.InfoField($"True power: {baseKw * boost * HpPerKw:F0} hp", 1);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine power panel failed: {e.Message}"); }
            }
        }
    }
}
