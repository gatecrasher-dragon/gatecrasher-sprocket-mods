using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;

namespace AmmoOverhaul
{
    /// <summary>
    /// Rack health by cartridge case: a rack of brass-cased rounds (or brass charges) gets a larger health pool, a rack
    /// of combustible-cased rounds or charges a smaller one. Projectile racks hold no cases and are left alone. Runs
    /// after the Module Overhaul's size scaling, multiplying whatever pool it set.
    /// </summary>
    internal static class CaseHealth
    {
        internal static ConfigEntry<float> Brass, Combustible;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Rack health";
            Brass = cfg.Bind(s, "Brass case health multiplier", 1.25f, "");
            Combustible = cfg.Bind(s, "Combustible case health multiplier", 0.75f, "");
        }

        // HealthPool fields: current, maximum, published (same layout the Module Overhaul writes).
        private const int PoolCurrent = 0x20, PoolMax = 0x24, PoolPublished = 0x2C;

        private static float Read(IntPtr p, int o) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, o));
        private static void Write(IntPtr p, int o, float v) => Marshal.WriteInt32(p, o, BitConverter.SingleToInt32Bits(v));

        internal static void Apply(AmmoRack rack, IntPtr pool)
        {
            var kind = RackKinds.Of(rack);
            if (kind == RackKind.Projectile) return;
            var slot = rack.shellSlotBlueprintSlot?.Blueprint;
            if (slot == null) return;
            bool combustible = RodData.Bag(slot);
            float k = combustible ? Combustible.Value : Brass.Value;
            if (k <= 0f || Math.Abs(k - 1f) < 0.0001f) return;
            float max = Read(pool, PoolMax) * k;
            Write(pool, PoolMax, max);
            Write(pool, PoolCurrent, max);
            Write(pool, PoolPublished, max);
            Plugin.Verb($"{kind} rack, {(combustible ? "combustible" : "brass")} cases: HP x{k:0.##} = {max:0}.");
        }
    }

    [HarmonyPatch(typeof(VehicleHealthRegister), nameof(VehicleHealthRegister.CreateHealthPool))]
    internal static class CaseHealthPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(VehicleHealthRegister __instance, IDurable __result)
        {
            try
            {
                if (__result == null) return;
                var entries = __instance.entries;
                if (entries == null || entries.Count == 0) return;
                var last = entries[entries.Count - 1];
                if (last.HealthPool == null || last.HealthPool.Pointer != __result.Pointer) return;
                var rack = last.Owner?.TryCast<AmmoRack>();
                if (rack == null) return;
                CaseHealth.Apply(rack, __result.Pointer);
            }
            catch (Exception e) { Plugin.Verb($"Rack case health failed: {e.Message}"); }
        }
    }
}
