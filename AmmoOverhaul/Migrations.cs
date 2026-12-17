using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace AmmoOverhaul
{
    /// <summary>Config migrations that need every section bound (run by the plugin after the last Bind).</summary>
    internal static class Migrations
    {
        internal static void Run(ConfigFile config)
        {
            if (!ApheConfig.MigrateV8) return;
            var changed = new List<string>();
            void Set(ConfigEntry<float> e, float v, string name)
            {
                if (e == null) return;
                if (Math.Abs(e.Value - v) > 1e-5f) changed.Add($"{name} {e.Value:0.###} -> {v:0.###}");
                e.Value = v;
            }
            // War Thunder medians (projectile mass / calibre^3 against our AP), and its APCR / APDS geometry.
            Set(ApheConfig.MassMultiplier, 1.0f, "APHE mass");
            Set(HeConfig.MassMultiplier, 0.92f, "HE mass");
            Set(CapConfig.MassMultiplier, 1.02f, "cap mass");
            Set(CapConfig.BallisticCapMass, 1.0f, "ballistic cap mass");
            Set(HeatConfig.MassMultiplier, 0.62f, "HEAT mass");
            Set(HeatConfig.PenetrationCalibres, 1.2f, "HEAT jet (cal)");
            Set(RodConfig.HeatFsMassMultiplier, 0.59f, "HEAT-FS mass");
            Set(RodConfig.HeatFsCalibres, 3.9f, "HEAT-FS jet (cal)");
            Set(ApcrConfig.CoreDiameter, 0.47f, "APCR core diameter (cal)");
            Set(ApcrConfig.CoreLength, 1.35f, "APCR core length (cal)");
            Set(ApcrConfig.BodyDensity, 3.5f, "APCR body density");
            Set(ApcrConfig.VelocityExponent, 0.5f, "APCR velocity exponent");
            Set(RodConfig.SheathShare, 0.5f, "APDS sheath share");
            config.Save();
            Plugin.Logger.LogInfo($"Config migrated to v8 (War Thunder pass): {(changed.Count == 0 ? "no values changed" : string.Join("; ", changed))}. " +
                                  "APDS default core 0.6 x 0.95 cal tungsten carbide (cannons with their own core keep it).");
        }
    }
}