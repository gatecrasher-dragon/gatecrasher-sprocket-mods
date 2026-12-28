using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Radios;

namespace ModuleOverhaul
{
    /// <summary>
    /// Engineering cost of the mod's parts. The vanilla radio component they are built on sets no cost, so each part's
    /// cost (config) is written with its mass before every build. Scale against vanilla: an engine or a transmission
    /// casting is about 405, a crew member 243. Batteries cost per battery.
    /// </summary>
    internal static class PartCost
    {
        private sealed class Group
        {
            internal string Label;
            internal float Default;
            internal string[] Names;
            internal ConfigEntry<float> Entry;
        }

        private static readonly Group[] groups =
        {
            new() { Label = "Battery (each)", Default = 30f, Names = new[] { "moBattery", "moBatteryPair", "moBatteryStacked" } },
            new() { Label = "Radio", Default = 120f, Names = new[] { "moRadio" } },
            new() { Label = "Radio pair", Default = 200f, Names = new[] { "moRadioPair" } },
            new() { Label = "Driver controls", Default = 80f, Names = new[] { "moDriverControls", "moDriverControlsB" } },
            new() { Label = "Powered elevation drive", Default = 100f, Names = new[] { "moPoweredElevation" } },
            new() { Label = "Radiator", Default = 10f, Names = new[] { "moRadiator", "moRadiatorRect" } },
            new() { Label = "Recuperator", Default = 300f, Names = new[] { "moRecuperator" } },
            new() { Label = "Fire extinguisher", Default = 60f, Names = new[] { "moExtinguisher" } },
            new() { Label = "Turbocharger", Default = 150f, Names = new[] { "moTurbocharger" } },
            new() { Label = "Intercooler", Default = 60f, Names = new[] { "moIntercooler" } },
            new() { Label = "Laser warning sensor", Default = 400f, Names = new[] { "moLaserWarning", "moLaserWarningBox" } },
            new() { Label = "APS radar", Default = 1500f, Names = new[] { "moApsRadar", "moApsRadarMast" } },
            new() { Label = "APS control unit", Default = 800f, Names = new[] { "moApsControl" } },
            new() { Label = "APS launcher", Default = 1200f, Names = new[] { "moApsLauncher", "moApsLauncherPainted", "moApsLauncherTurret" } },
            new() { Label = "Air filter", Default = 20f, Names = new[] { "moAirFilter", "moAirFilterPanel" } },
            new() { Label = "Smoke launcher (per tube)", Default = 20f, Names = new[] { "moSmokeLauncher" } },
            new() { Label = "Mechanical FCS", Default = 400f, Names = new[] { "moFcsMechanical" } },
            new() { Label = "Electronic FCS", Default = 800f, Names = new[] { "moFcs" } },
            new() { Label = "Digital FCS", Default = 1200f, Names = new[] { "moFcsDigital", "moFcsDigitalB" } },
            new() { Label = "Gyro stabiliser", Default = 250f, Names = new[] { "moGyroStabilizer" } },
            new() { Label = "Single-plane stabiliser", Default = 500f, Names = new[] { "moElecVertStabilizer", "moHydVertStabilizer" } },
            new() { Label = "Two-plane stabiliser", Default = 900f, Names = new[] { "moElecHorzStabilizer", "moHydHorzStabilizer" } },
            new() { Label = "Stereoscopic rangefinder", Default = 300f, Names = new[] { "moStereoRangefinder" } },
            new() { Label = "Laser rangefinder", Default = 700f, Names = new[] { "moLaserRangefinder" } },
            new() { Label = "Carousel autoloader", Default = 800f, Names = new[] { "moAutoloaderT72", "moAutoloaderT64" } },
            new() { Label = "Bustle autoloader", Default = 1000f, Names = new[] { "moAutoloaderBustle" } },
            new() { Label = "ERA block (explosive)", Default = 10f, Names = Array.Empty<string>() },
        };

        private static readonly Dictionary<string, Group> byName = new(StringComparer.OrdinalIgnoreCase);
        private static Group era;

        internal static void Bind(ConfigFile cfg)
        {
            foreach (var g in groups)
            {
                g.Entry = cfg.Bind("Part costs", g.Label, g.Default, "");
                foreach (var n in g.Names) byName[n] = g;
            }
            era = groups[groups.Length - 1];
        }

        /// <summary>Engineering cost of a mod part as built.</summary>
        internal static float CostOf(Parts.Def d, Radio r)
        {
            if (d.Kind == ModuleKind.Era) return era?.Entry?.Value ?? 0f;
            if (d.Kind == ModuleKind.SmokeLauncher) return byName.TryGetValue("moSmokeLauncher", out var s) ? s.Entry.Value : 0f;
            if (!byName.TryGetValue(d.Name, out var g)) return 0f;
            float c = g.Entry.Value;
            if (d.Kind == ModuleKind.Battery) c *= Parts.BatteriesIn(d, Era.WorldSize(r));
            return c;
        }

        internal static void Apply(VehicleComponent c, Parts.Def d, Radio r) =>
            c.SetCost(CostOf(d, r), MassType.Mechanisms, CostType.Material);
    }
}
