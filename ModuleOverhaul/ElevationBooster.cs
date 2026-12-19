using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Powered elevation drive (design §5): a modern module that boosts the manual laying drive's torque and speed.
    /// Electric. Linked for now to the nearest laying drive without one. Damaged: boost × performance;
    /// Destroyed or unpowered: the manual drive alone.
    /// </summary>
    internal static class ElevationBooster
    {
        internal static ConfigEntry<float> TorqueFactor, SpeedFactor, Kw;
        private static readonly HashSet<System.IntPtr> linked = new();

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Powered elevation drive";
            TorqueFactor = cfg.Bind(s, "Torque multiplier", 3f, "");
            SpeedFactor = cfg.Bind(s, "Speed multiplier", 2f, "");
            Kw = cfg.Bind(s, "Draw (kW)", 0.3f, "");
        }

        internal static void Link(VehicleRecord v)
        {
            if (linked.Contains(v.Register.Pointer)) return;
            foreach (var m in v.OfKind(ModuleKind.LayingDrive)) if (m.Behaviour == System.IntPtr.Zero) return;
            linked.Add(v.Register.Pointer);
            foreach (var b in v.OfKind(ModuleKind.ElevationBooster))
            {
                ModuleInfo best = null;
                float bestD = float.MaxValue;
                foreach (var d in v.OfKind(ModuleKind.LayingDrive))
                {
                    if (d.Booster != null) continue;
                    float dist = (d.Component.transform.position - b.Component.transform.position).sqrMagnitude;
                    if (dist < bestD) { bestD = dist; best = d; }
                }
                if (best == null) { Plugin.Verb("Powered elevation drive: no free laying drive to link."); continue; }
                best.Booster = b;
                Plugin.Verb($"Powered elevation drive linked to {best.Name} ({Mathf.Sqrt(bestD):0.00} m).");
            }
        }

        /// <summary>Speed factor for a laying drive (1 = manual); torque factor out.</summary>
        internal static float Factor(ModuleInfo drive, out float torque)
        {
            torque = 1f;
            var b = drive.Booster;
            if (b == null || b.Fraction <= 0f || !Power.Has(b.Vehicle)) return 1f;
            float k = b.Performance;
            torque = 1f + (TorqueFactor.Value - 1f) * k;
            return 1f + (SpeedFactor.Value - 1f) * k;
        }

        internal static float DrawKw(VehicleRecord v)
        {
            float kw = 0f;
            foreach (var m in v.OfKind(ModuleKind.ElevationBooster)) if (m.Fraction > 0f) kw += Kw.Value;
            return kw;
        }

        internal static void Forget(VehicleRecord v) => linked.Remove(v.Register.Pointer);
    }
}
