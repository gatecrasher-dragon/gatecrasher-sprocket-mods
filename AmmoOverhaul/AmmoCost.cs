using System;
using BepInEx.Configuration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;

namespace AmmoOverhaul
{
    /// <summary>
    /// Engineering cost of dense penetrators. Vanilla charges 0.486 per kg of projectile whatever it is made of; a
    /// tungsten carbide, tungsten alloy or DU core (APCR core, APDS and APFSDS rods) costs that times its multiplier
    /// instead, so the rack adds the difference for each such round it holds.
    /// </summary>
    internal static class AmmoCost
    {
        private const float PerKgProjectile = 0.48599172f;   // Sprocket.Constants.CostPerKgOfShellProjectile
        internal static ConfigEntry<float> SteelW, Carbide, Tungsten, Du;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Ammunition cost";
            SteelW = cfg.Bind(s, "Steel rod with tungsten carbide tip (x projectile cost)", 2f, "");
            Carbide = cfg.Bind(s, "Tungsten carbide core (x projectile cost)", 3f, "APCR cores and tungsten carbide rods.");
            Tungsten = cfg.Bind(s, "Tungsten alloy (x projectile cost)", 3f, "");
            Du = cfg.Bind(s, "Depleted uranium (x projectile cost)", 4f, "");
        }

        /// <summary>Multiplier of a rod material (RodMaterial order: steel, steel + carbide tip, carbide, tungsten, DU).</summary>
        private static float Of(int material) => material switch
        {
            1 => SteelW?.Value ?? 2f,
            2 => Carbide?.Value ?? 3f,
            3 => Tungsten?.Value ?? 3f,
            4 => Du?.Value ?? 4f,
            _ => 1f,
        };

        /// <summary>Extra cost of one round of a type: its dense core's mass at the material's premium.</summary>
        internal static float ExtraPerRound(ShellSlotBlueprint slot, int kind)
        {
            if (kind == AmmoKinds.APCR)
                return ApcrSlot.CoreMassKg(slot) * PerKgProjectile * Math.Max(0f, (Carbide?.Value ?? 3f) - 1f);
            if (!AmmoKinds.IsRod(kind)) return 0f;
            var spec = RodData.Spec(slot, kind);
            return spec.RodMassKg * PerKgProjectile * Math.Max(0f, Of(spec.Settings.Material) - 1f);
        }

        /// <summary>Adds the dense-core premium of every round the rack holds (projectile-bearing racks only).</summary>
        internal static void Apply(AmmoRack rack, ShellSlotBlueprint slot, RackKind kind)
        {
            try
            {
                if (kind == RackKind.Charge) return;
                int capacity = Math.Max(0, rack.capacity);
                if (capacity == 0) return;
                var counts = RackMix.Counts(rack.Blueprint, slot, capacity, RackMix.IsBelt(RackKinds.Of(rack), slot));
                float extra = 0f;
                for (int k = 0; k < counts.Length; k++)
                    if (counts[k] > 0) extra += counts[k] * ExtraPerRound(slot, k);
                if (extra <= 0f) return;
                const MassType ammo = (MassType)4;
                float material = rack.GetCost(ammo, CostType.Material);
                rack.SetCost(material + extra, ammo, CostType.Material);
                Plugin.Verb($"Rack dense-core cost: +{extra:0.##} ({material:0.##} -> {material + extra:0.##}).");
            }
            catch (Exception e) { Plugin.Verb($"Rack ammo cost failed: {e.Message}"); }
        }
    }
}
