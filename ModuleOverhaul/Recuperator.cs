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

        /// <summary>Recuperator volume (m3) a turbine of this power needs for the full effect.</summary>
        internal static float NeededVolume(float kw) => VolumeShare.Value * 0.0265f * MathF.Pow(Math.Max(kw / Turbine.KwPerHp, 1f), 0.56f);

        private static readonly Dictionary<IntPtr, (float time, float k)> cache = new();

        /// <summary>0..1: recuperator coverage of the turbines on the vehicle that owns this engine behaviour.</summary>
        internal static float Effect(IntPtr engineBehaviour)
        {
            if (!Registry.ByBehaviour.TryGetValue(engineBehaviour, out var engine) || engine.Vehicle == null) return 0f;
            var v = engine.Vehicle;
            IntPtr key = v.Register?.Pointer ?? IntPtr.Zero;
            float now = Time.time;
            if (cache.TryGetValue(key, out var c) && now - c.time < 0.5f) return c.k;

            float have = 0f, need = 0f;
            foreach (var m in v.Modules)
            {
                if (m.Kind == ModuleKind.Recuperator && m.Performance > 0f)
                {
                    var r = m.Component?.TryCast<Radio>();
                    if (r == null) continue;
                    var size = Era.WorldSize(r);
                    have += size.x * size.y * size.z * m.Performance;
                }
                else if (m.Kind == ModuleKind.Engine)
                {
                    var t = Turbine.SettingsOf(m.Behaviour);
                    if (t != null) need += NeededVolume(t.PowerKw);
                }
            }
            float k = need > 0f ? Mathf.Clamp01(have / need) : 0f;
            if (cache.Count > 256) cache.Clear();
            cache[key] = (now, k);
            return k;
        }

        internal static float Fuel(float k) => Mathf.Lerp(1f, FuelFactor.Value, k);
        internal static float Power(float k) => Mathf.Lerp(1f, PowerFactor.Value, k);
        internal static float HeatScale(float k) => Mathf.Lerp(1f, HeatFactor.Value, k);
    }
}
