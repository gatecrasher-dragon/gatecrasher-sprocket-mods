using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Recuperator module: a heat exchanger for gas turbines (exhaust heat warms the compressor air). It is resizable;
    /// the turbines on the vehicle need a recuperator volume in proportion to their power. Coverage = working
    /// recuperator volume (x each one's performance) / the volume the turbines need, capped at 1. With full coverage
    /// every turbine burns less fuel, makes more power and runs cooler (lower heat rating). No effect on piston engines.
    /// </summary>
    internal static class Recuperator
    {
        internal static ConfigEntry<float> FuelFactor, PowerFactor, HeatFactor, VolumeShare;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Recuperator";
            FuelFactor = cfg.Bind(s, "Turbine fuel use factor", 0.7f, "Turbine fuel use with full recuperator coverage, as a share of without.");
            PowerFactor = cfg.Bind(s, "Turbine power factor", 1.1f, "Turbine torque with full recuperator coverage, as a multiple of without.");
            HeatFactor = cfg.Bind(s, "Turbine heat factor", 0.7f, "Turbine heat rating with full recuperator coverage, as a share of without.");
            VolumeShare = cfg.Bind(s, "Needed volume share of turbine", 0.11f,
                "Recuperator volume a turbine needs for full effect, as a share of the turbine's box volume (0.0265 x hp^0.56 m3).");
            if (VolumeShare.Value == 0.2f) VolumeShare.Value = 0.11f;   // the old default, for the larger part
        }



        /// <summary>0..1: recuperator coverage of the turbines on the vehicle that owns this engine behaviour.</summary>
        internal static float Effect(IntPtr engineBehaviour)
        {
            return 1f;   // the recuperator is part of every turbine now (2026-12-28); the old part no longer counts
        }

        internal static float Fuel(float k) => Mathf.Lerp(1f, FuelFactor.Value, k);
        internal static float Power(float k) => Mathf.Lerp(1f, PowerFactor.Value, k);
        internal static float HeatScale(float k) => Mathf.Lerp(1f, HeatFactor.Value, k);
    }
}
