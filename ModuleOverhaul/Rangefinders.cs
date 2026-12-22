using System;
using BepInEx.Configuration;
using UnityEngine;

namespace ModuleOverhaul
{
    internal enum RangefinderType { None, Stereoscopic, Laser, Digital }

    /// <summary>
    /// Rangefinder modules (design §4c). The Ammunition Overhaul range finder key asks Api.Rangefinder for the best
    /// working one; without one the gunner estimates by eye (the ammo mod's manual method, with its range error).
    /// - Stereoscopic: no electricity; works alone (the range read off it and set by hand: slow and rough); a Mechanical
    ///   FCS makes it faster and more accurate, an Electronic or Digital one more so.
    /// - Laser: electric and needs an Electronic FCS or better.
    /// - A working Digital FCS ranges on its own, with no rangefinder module (Type Digital).
    /// A rangefinder works only while undamaged: Damaged or Destroyed, it gives no reading until repaired. Its repair
    /// takes a fixed time, whatever the crew.
    /// </summary>
    internal static class Rangefinders
    {
        internal struct Reading
        {
            internal RangefinderType Type;
            internal float Delay, ErrorFraction, ErrorMetres;
        }

        internal static ConfigEntry<float> DigitalDelay, DigitalError, StereoDelay, StereoError, StereoAloneDelay, StereoAloneError, StereoFcsDelay, StereoFcsError, LaserDelay, LaserError, LaserKw, RepairSeconds, Health;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Rangefinders";
            StereoAloneDelay = cfg.Bind(s, "Stereoscopic without FCS reading time (s)", 5f, "");
            StereoAloneError = cfg.Bind(s, "Stereoscopic without FCS error (% of range)", 4f, "Largest random error of a reading.");
            StereoDelay = cfg.Bind(s, "Stereoscopic with mechanical FCS reading time (s)", 3f, "");
            StereoError = cfg.Bind(s, "Stereoscopic with mechanical FCS error (% of range)", 2f, "Largest random error of a reading.");
            StereoFcsDelay = cfg.Bind(s, "Stereoscopic with electronic FCS reading time (s)", 2f, "Electronic or digital FCS.");
            StereoFcsError = cfg.Bind(s, "Stereoscopic with electronic FCS error (% of range)", 1f, "Electronic or digital FCS.");
            DigitalDelay = cfg.Bind(s, "Digital FCS reading time (s)", 0.5f, "Ranging by the Digital FCS itself, without a rangefinder.");
            DigitalError = cfg.Bind(s, "Digital FCS error (m)", 5f, "Largest random error of a reading.");
            LaserDelay = cfg.Bind(s, "Laser reading time (s)", 0.5f, "");
            LaserError = cfg.Bind(s, "Laser error (m)", 5f, "Largest random error of a reading.");
            LaserKw = cfg.Bind(s, "Laser rangefinder draw (kW)", 0.05f, "");
            RepairSeconds = cfg.Bind(s, "Rangefinder repair time (s)", 15f, "");
            Health = cfg.Bind(s, "Rangefinder health", 10f, "");
        }

        internal static RangefinderType TypeOf(ModuleInfo m) => Parts.Of(m.Component)?.Rf ?? RangefinderType.None;

        internal static float DrawKw(ModuleInfo m) => TypeOf(m) == RangefinderType.Laser ? LaserKw.Value : 0f;

        /// <summary>The best working ranging: a Digital FCS's own, else a usable laser, else a stereoscopic rangefinder.</summary>
        internal static bool Best(VehicleRecord v, out Reading best)
        {
            best = default;
            var level = Fcs.Level(v);
            bool power = Power.Has(v);
            if (level == FcsType.Digital)
            {
                best = new Reading { Type = RangefinderType.Digital, Delay = DigitalDelay.Value, ErrorMetres = DigitalError.Value };
                return true;
            }
            bool alone = level == FcsType.None; // only a stereoscopic rangefinder works without an FCS
            bool fast = level >= FcsType.Electronic;
            float bestScore = -1f;
            foreach (var m in v.OfKind(ModuleKind.Rangefinder))
            {
                if (m.Fraction < ModuleRules.DamagedBelow.Value - 0.0005f) continue; // any damage stops it
                var type = TypeOf(m);
                if (type == RangefinderType.Laser && !(power && level >= FcsType.Electronic)) continue;
                if (type == RangefinderType.None) continue;
                float score = type == RangefinderType.Laser ? 2f : 1f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = type == RangefinderType.Laser
                    ? new Reading { Type = type, Delay = LaserDelay.Value, ErrorMetres = LaserError.Value }
                    : new Reading
                    {
                        Type = type,
                        Delay = alone ? StereoAloneDelay.Value : fast ? StereoFcsDelay.Value : StereoDelay.Value,
                        ErrorFraction = (alone ? StereoAloneError.Value : fast ? StereoFcsError.Value : StereoError.Value) / 100f,
                    };
            }
            return bestScore >= 0f;
        }
    }
}
