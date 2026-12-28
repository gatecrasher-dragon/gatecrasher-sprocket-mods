using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.Fires;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Automatic fire extinguishers. Each part holds two bottles; one bottle puts out one fire. The game has one fire
    /// per vehicle, so a part covers the whole vehicle. When the fire starts, the sensor (powered) releases a bottle
    /// after a short delay; without power the crew pull the manual release after a longer one. The bottle then works
    /// the fire off over the discharge time, and the fire keeps burning until it is out. A destroyed part releases
    /// nothing. With every bottle spent only the crew's vanilla extinguishing is left. Spent bottles are not refilled.
    /// </summary>
    internal static class Extinguishers
    {
        internal const int BottlesPerPart = 2;
        internal static ConfigEntry<float> SensorDelay, ManualDelay, DischargeTime;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Fire extinguisher";
            SensorDelay = cfg.Bind(s, "Sensor delay (s)", 1f, "Seconds from a fire starting to the automatic release (needs power).");
            ManualDelay = cfg.Bind(s, "Manual release delay (s)", 4f, "Seconds from a fire starting to the crew pulling the manual release (no power).");
            DischargeTime = cfg.Bind(s, "Discharge time (s)", 2f, "Seconds a released bottle takes to put the fire out.");
        }

        private sealed class Fire
        {
            internal VehicleRecord Vehicle;
            internal float Started, Out = -1f;
            internal bool Released, NoneLeft;
        }

        // Keyed by the vehicle's FireControlVehicleModule; an entry lives while that vehicle burns.
        private static readonly Dictionary<IntPtr, Fire> fires = new();

        private static ModuleInfo NextBottle(VehicleRecord v)
        {
            foreach (var m in v.OfKind(ModuleKind.Extinguisher))
                if (m.ShotsUsed < BottlesPerPart && m.Fraction > 0f) return m;
            return null;
        }

        private static void Tick(FireControlVehicleModule module)
        {
            if (module == null) return;
            var key = module.Pointer;
            if (!module.OnFire) { fires.Remove(key); return; }

            float now = Time.time;
            if (!fires.TryGetValue(key, out var f))
            {
                var v = Api.Find(module.receiver?.GameObject);
                fires[key] = f = new Fire { Vehicle = v, Started = now, NoneLeft = v == null };
            }
            if (f.NoneLeft) return;

            if (!f.Released)
            {
                bool powered = Power.Has(f.Vehicle);
                if (now < f.Started + (powered ? SensorDelay.Value : ManualDelay.Value)) return;
                var part = NextBottle(f.Vehicle);
                if (part == null) { f.NoneLeft = true; return; }
                part.ShotsUsed++;
                f.Released = true;
                f.Out = now + Mathf.Max(0f, DischargeTime.Value);
                Plugin.Verb($"Fire extinguisher: bottle released on {f.Vehicle.Root?.name} ({(powered ? "sensor" : "manual")}).");
                if (f.Vehicle == Repair.PlayerVehicle()) Repair.Say(powered ? "Fire extinguisher discharging." : "Crew pulled the extinguisher release.");
                return;
            }

            if (now < f.Out) return;
            module.fireControl?.Extinguish();
            fires.Remove(key);
            Plugin.Verb($"Fire extinguisher: fire put out on {f.Vehicle.Root?.name}.");
            if (f.Vehicle == Repair.PlayerVehicle()) Repair.Say("Fire extinguished.");
        }

        [HarmonyPatch(typeof(FireControlVehicleModule), nameof(FireControlVehicleModule.Update))]
        internal static class UpdatePatch
        {
            private static void Postfix(FireControlVehicleModule __instance)
            {
                try { Tick(__instance); }
                catch (Exception e) { Plugin.Logger.LogError($"Fire extinguisher failed: {e.Message}"); }
            }
        }
    }
}
