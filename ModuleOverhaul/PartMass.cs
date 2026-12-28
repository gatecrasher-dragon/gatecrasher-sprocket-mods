using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Radios;

namespace ModuleOverhaul
{
    /// <summary>
    /// Mass of the mod's parts. They are built on the vanilla radio component, which never sets a mass, so each
    /// part's mass (config, kg at its default size) is written before every build (the vehicle's mass totals follow
    /// the build's Rebuilt event). Resizable parts scale their mass with their volume.
    /// </summary>
    internal static class PartMass
    {
        private static readonly Dictionary<string, ConfigEntry<float>> masses = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, float> defaults = new(StringComparer.OrdinalIgnoreCase)
        {
            ["moBattery"] = 60f,
            ["moFcsMechanical"] = 35f,
            ["moFcs"] = 25f,
            ["moFcsDigital"] = 15f,
            ["moFcsDigitalB"] = 15f,
            ["moPoweredElevation"] = 45f,
            ["moDriverControls"] = 20f,
            ["moDriverControlsB"] = 20f,
            ["moRecuperator"] = 100f,
            ["moTurbocharger"] = 40f,
            ["moIntercooler"] = 25f,
            ["moAirFilter"] = 12f,
            ["moLaserWarning"] = 9f,
            ["moLaserWarningBox"] = 2f,
            ["moApsRadar"] = 18f,
            ["moApsRadarMast"] = 30f,
            ["moApsControl"] = 12f,
            ["moApsLauncher"] = 60f,
            ["moApsLauncherPainted"] = 60f,
            ["moApsLauncherTurret"] = 90f,
            ["moAirFilterPanel"] = 10f,
            ["moRadiator"] = 30f,
            ["moRadio"] = 25f,
            ["moRadioPair"] = 30f,
            ["moExtinguisher"] = 30f,
            ["moSmokeLauncher"] = 8f, ["moSmokeLauncher1"] = 8f, ["moSmokeLauncher2"] = 8f, ["moSmokeLauncher3"] = 8f, ["moSmokeLauncher4"] = 8f, ["moSmokeLauncher5"] = 8f,
            ["moSmokeLauncher6"] = 8f, ["moSmokeLauncher7"] = 8f, ["moSmokeLauncher8"] = 8f, ["moSmokeLauncher9"] = 8f, ["moSmokeLauncher10"] = 8f,
            ["moRadiatorRect"] = 45f,
            ["moGyroStabilizer"] = 70f,
            ["moElecVertStabilizer"] = 40f,
            ["moHydVertStabilizer"] = 80f,
            ["moElecHorzStabilizer"] = 40f,
            ["moHydHorzStabilizer"] = 80f,
            ["moEraKontakt1"] = 6f,
            ["moEraKontakt5"] = 20f,
            ["moEraBlazer"] = 5f,
            ["moEraCustom"] = 6f,
            ["moAutoloaderT72"] = 400f,
            ["moAutoloaderT64"] = 400f,
            ["moAutoloaderBustle"] = 350f,
        };

        internal static void Bind(ConfigFile cfg)
        {
            foreach (var d in Parts.All)
            {
                float def = defaults.TryGetValue(d.Name, out var v) ? v : 20f;
                if (d.Kind == ModuleKind.Battery && d.Name != "moBattery") continue; // one entry: per battery
                masses[d.Name] = cfg.Bind("Part masses", d.Title + " (kg)", def,
                    d.Kind == ModuleKind.Battery ? "Mass of each battery." : d.MaxSize != UnityEngine.Vector3.zero ? "Mass at the default size; scales with volume." : "");
                if (d.Name == "moRecuperator" && masses[d.Name].Value == 180f) masses[d.Name].Value = 100f;   // the old default, for the larger part
            }
        }

        /// <summary>Mass (kg) of a mod part at its current world size.</summary>
        internal static float MassOf(Parts.Def d, Radio r)
        {
            if (d.Kind == ModuleKind.Battery)
                return masses.TryGetValue("moBattery", out var each) ? each.Value * Parts.BatteriesIn(d, Era.WorldSize(r)) : 0f;
            if (!masses.TryGetValue(d.Name, out var e)) return 0f;
            float m = e.Value;
            if (d.MaxSize != UnityEngine.Vector3.zero)
            {
                var s = Era.WorldSize(r);
                float baseVol = d.Size.x * d.Size.y * d.Size.z;
                if (baseVol > 0f) m *= s.x * s.y * s.z / baseVol;
            }
            if (d.Kind == ModuleKind.Autoloader) m += AutoloaderLook.RoundsMass(r);   // the loaded carousel
            if (d.Kind == ModuleKind.BustleAutoloader) m += BustleLook.RoundsMass(r);   // the loaded belt
            return m;
        }

        [HarmonyPatch(typeof(VehicleComponent), nameof(VehicleComponent.BuildInternal))]
        internal static class BuildPatch
        {
            private static void Prefix(VehicleComponent __instance)
            {
                try
                {
                    var r = __instance.TryCast<Radio>();
                    if (r == null) return;
                    var d = Parts.Of(__instance);
                    if (d == null) return;
                    __instance.SetMass(MassOf(d, r), MassType.Mechanisms);
                    PartCost.Apply(__instance, d, r);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Part mass failed: {e.Message}"); }
            }
        }
    }
}
