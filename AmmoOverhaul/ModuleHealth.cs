using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles;

namespace AmmoOverhaul
{
    /// <summary>
    /// Module health for the penetration replay. In the designer no module has a health pool: the game
    /// creates them only when a vehicle spawns, each component type passing its own maximum to
    /// IHealthPoolSource.CreateHealthPool from its battle setup (EnableBehaviour / GetBehaviour). The
    /// values below are read from those methods' disassembly. Pools start with the default damage
    /// modifiers (1, 1, 1, 1), so piercing and pressure damage reach them unchanged.
    ///
    /// In battle, every pool the game creates is checked against this table (verbose log), and the
    /// values seen there are used from then on, so the designer always matches the last battle.
    /// </summary>
    internal static class ModuleHealth
    {
        private static readonly Dictionary<string, float> table = new Dictionary<string, float>
        {
            ["CrewSeat"] = 100f,
            ["AmmoRack"] = 100f,
            ["FuelTank"] = 100f,
            ["FuelReserve"] = 100f,
            ["LayingDrive"] = 100f,
            ["TraverseMotor"] = 100f,
            ["Radio"] = 100f,
            ["Cannon"] = 500f,
            ["CombustionEngine"] = 500f,
            ["TransmissionBlock"] = 500f,
        };

        private static readonly Dictionary<string, float> seen = new Dictionary<string, float>();

        /// <summary>Maximum health of a component type; false if unknown (shown as raw damage).</summary>
        internal static bool TryGet(string typeName, out float max)
        {
            if (seen.TryGetValue(typeName, out max)) return true;
            return table.TryGetValue(typeName, out max);
        }

        internal static bool IsModuleType(string typeName) => seen.ContainsKey(typeName) || table.ContainsKey(typeName);

        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static void Observe(VehicleHealthRegister register, int id, float maxHealth, IDurable pool)
        {
            try
            {
                string type = "?";
                int entity = int.MinValue;
                var entries = register?.entries;
                if (entries != null && entries.Count > 0)
                {
                    var last = entries[entries.Count - 1];
                    if (last.HealthPool != null && pool != null && last.HealthPool.Pointer == pool.Pointer && last.Owner != null)
                    {
                        type = last.Owner.GetIl2CppType().Name;
                        entity = last.Owner.VUID.Value;
                    }
                }
                if (type != "?" && type != "TrackAssembly") seen[type] = maxHealth; // track health differs per vehicle
                if (!Plugin.Verbose.Value) return;
                string mods = "";
                try
                {
                    var hp = pool?.TryCast<HealthPool>();
                    if (hp != null)
                    {
                        var m = hp.DamageModifiers;
                        mods = $", damage modifiers ({m.Piercing:0.##}, {m.BluntForce:0.##}, {m.Pressure:0.##}, {m.Thermal:0.##})";
                    }
                }
                catch { }
                string expected = table.TryGetValue(type, out float t) ? (Math.Abs(t - maxHealth) < 0.01f ? "matches the replay table" : $"replay table says {t:0}") : "not in the replay table";
                string key = $"{type}|{maxHealth}|{mods}|{id == entity}";
                if (logged.Add(key) && logged.Count < 200)
                    Plugin.Logger.LogInfo($"Module health: {type} {maxHealth:0.##} HP (health id {id}, VUID {(entity == int.MinValue ? "?" : entity.ToString())}" +
                                          $"{(id == entity ? ", same" : "")}){mods}; {expected}.");
            }
            catch (Exception e)
            {
                Plugin.Verb($"Module health check failed: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(VehicleHealthRegister), nameof(VehicleHealthRegister.CreateHealthPool))]
    internal static class ModuleHealthPatch
    {
        private static void Postfix(VehicleHealthRegister __instance, int id, float maxHealth, IDurable __result) =>
            ModuleHealth.Observe(__instance, id, maxHealth, __result);
    }
}
