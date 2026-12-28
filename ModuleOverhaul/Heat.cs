using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Engines;

namespace ModuleOverhaul
{
    /// <summary>
    /// Heat rating (hidden; for thermal vision later): the waste heat a part gives off at full load, in kW.
    /// Engines: peak power x a waste factor per engine kind (a recuperator cools a turbine). Electrical devices: their
    /// rated draw (it all ends up as heat). Read through Api.HeatRating / Api.VehicleHeatRating.
    /// </summary>
    internal static class Heat
    {
        internal static ConfigEntry<float> GasolineWaste, DieselWaste, TurbineWaste;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Heat";
            GasolineWaste = cfg.Bind(s, "Gasoline engine waste heat per kW", 2.3f, "Heat given off per kW of peak power.");
            DieselWaste = cfg.Bind(s, "Diesel engine waste heat per kW", 1.6f, "Heat given off per kW of peak power.");
            TurbineWaste = cfg.Bind(s, "Turbine waste heat per kW", 2.6f, "Heat given off per kW of peak power, without a recuperator.");
        }

        private struct EngineHeat { public float PeakKw, Waste; public bool Turbine, Radial; }
        private static readonly Dictionary<IntPtr, EngineHeat> engines = new();

        /// <summary>Peak power from the final battle torque table (after the turbine / diesel / two-stroke reshaping).</summary>
        [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.SetBlueprint))]
        internal static class SetBlueprintPatch
        {
            [HarmonyPriority(Priority.Last)]
            private static unsafe void Postfix(EngineBehaviour __instance, IEngineBlueprint blueprint)
            {
                try
                {
                    IntPtr beh = __instance.Pointer;
                    float* table = (float*)Raw.P(beh, 0x98);
                    int n = Raw.I(beh, 0xA0);
                    float peak = 0f;
                    if (table != null)
                        for (int i = 0; i < n; i++) peak = Math.Max(peak, table[i * 2] * table[i * 2 + 1]);
                    bool turbine = blueprint != null && Turbine.Get(blueprint.Pointer) != null;
                    bool diesel = blueprint != null && EngineOptions.Get(blueprint.Pointer)?.Diesel == true;
                    engines[beh] = new EngineHeat
                    {
                        PeakKw = peak / 1000f,
                        Turbine = turbine,
                        Radial = !turbine && blueprint != null && (int)blueprint.EngineLayout == 3,   // air cooled
                        Waste = turbine ? TurbineWaste.Value : diesel ? DieselWaste.Value : GasolineWaste.Value,
                    };
                    if (engines.Count > 1024) engines.Clear();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine heat rating failed: {e.Message}"); }
            }
        }

        /// <summary>Peak power (kW) of an engine in battle, and whether it is an air-cooled radial.</summary>
        internal static bool EngineInfo(IntPtr behaviour, out float peakKw, out bool radial)
        {
            peakKw = 0f; radial = false;
            if (!engines.TryGetValue(behaviour, out var e)) return false;
            peakKw = e.PeakKw; radial = e.Radial;
            return true;
        }

        /// <summary>Waste heat per kW of an engine blueprint (designer).</summary>
        internal static float WasteOf(Sprocket.Vehicles.Engines.EngineBlueprint bp) =>
            Turbine.Get(bp) != null ? TurbineWaste.Value : EngineOptions.Get(bp.Pointer)?.Diesel == true ? DieselWaste.Value : GasolineWaste.Value;

        /// <summary>Heat rating of one module (kW of waste heat at full load); 0 for parts that make none.</summary>
        internal static float RatingOf(ModuleInfo m)
        {
            switch (m.Kind)
            {
                case ModuleKind.Engine:
                    if (!engines.TryGetValue(m.Behaviour, out var e)) return 0f;
                    float h = e.PeakKw * e.Waste;
                    return e.Turbine ? h * Recuperator.HeatScale(Recuperator.Effect(m.Behaviour)) : h * Turbochargers.HeatFactor(m);
                case ModuleKind.Radio: return Power.RadioKw.Value;
                case ModuleKind.Fcs: return Power.FcsKw.Value;
                case ModuleKind.TraverseMotor: return Power.TraverseKw.Value;
                case ModuleKind.ElevationBooster: return ElevationBooster.Kw.Value;
                case ModuleKind.Rangefinder: return Rangefinders.DrawKw(m);
                case ModuleKind.Stabiliser:
                    return Stabilisers.Specs.TryGetValue(m.Stab, out var spec) ? spec.Kw.Value : 0f;
                default: return 0f;
            }
        }

        internal static float VehicleRating(VehicleRecord v)
        {
            float sum = 0f;
            foreach (var m in v.Modules) sum += RatingOf(m);
            return sum;
        }
    }
}
