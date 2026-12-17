using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;

namespace AmmoOverhaul
{
    /// <summary>
    /// Capped shells, [Capped shells] in the config. APC and APC-HE behave like AP and APHE, but the
    /// cap turns the shell INTO the plate's normal while it passes through armour (vanilla shells turn
    /// away from it), and the cap makes the projectile heavier.
    /// </summary>
    internal static class CapConfig
    {
        internal static ConfigEntry<float> MassMultiplier, VelocityExponent, NormalizationStrength;
        internal static ConfigEntry<float> BluntCapDrag, BallisticCapDrag, BallisticCapMass;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Capped shells";
            MassMultiplier = config.Bind(s, "Cap mass multiplier", 1.02f,
                "APC projectile mass = AP projectile mass x this; APC-HE = APHE projectile mass x this. " +
                "Applies to newly started battles.");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 1.0f,
                "Muzzle velocity of a capped shell = its uncapped version's x (cap mass multiplier ^ -this). " +
                "1 keeps the momentum the same (x1.05 mass -> x0.952 velocity, about 3.4% less kinetic penetration); " +
                "0.5 keeps the energy the same (no penetration change); 0 = no velocity change.");
            ApheConfig.RemoveOrphan(config, s, "Slope factor"); // slopes: War Thunder's APC table (WtTables)
            NormalizationStrength = config.Bind(s, "Normalization strength", 0.28f,
                "How far the cap turns the shell towards the plate's normal inside armour, as a multiple of the turn " +
                "an uncapped shell makes away from it (0.28: a shell an uncapped one would turn 21 deg away turns 6 deg towards; " +
                "1 = the same angle, mirrored; 0 = goes straight on).");
            BluntCapDrag = config.Bind(s, "APC drag multiplier", 1.30f,
                "Air drag of APC and APC-HE against the same shell with a pointed nose. The blunt penetrating cap is a " +
                "poor nose shape: drag form factor about 1.3 against a pointed shot.");
            BallisticCapDrag = config.Bind(s, "APCBC drag multiplier", 0.95f,
                "Air drag of APCBC and APCBC-HE against the same shell with a pointed nose. The thin pointed ballistic cap " +
                "(windshield) over the penetrating cap gives a long ogive: form factor about 0.95.");
            BallisticCapMass = config.Bind(s, "Ballistic cap mass multiplier", 1.0f,
                "APCBC mass = APC mass x this (the thin sheet-steel windshield).");
            // The first build defaulted to 1.0 (too strong); move an untouched value to the new default.
            if (Math.Abs(NormalizationStrength.Value - 1f) < 1e-4f)
            {
                NormalizationStrength.Value = 0.28f;
                Plugin.Logger.LogInfo("Capped shells: normalization strength set to 0.28 (new default).");
            }
        }

        internal static float Mass => Math.Max(0.01f, MassMultiplier?.Value ?? 1.05f);
        internal static float WindshieldMass => Math.Max(0.01f, BallisticCapMass?.Value ?? 1.02f);

        /// <summary>Drag of a capped kind against its pointed-nose version (1 for other kinds).</summary>
        internal static float Drag(int kind) =>
            kind == AmmoKinds.APC || kind == AmmoKinds.APCHE ? Math.Max(0.05f, BluntCapDrag?.Value ?? 1.3f) :
            AmmoKinds.IsBallisticCapped(kind) ? Math.Max(0.05f, BallisticCapDrag?.Value ?? 0.95f) : 1f;

        /// <summary>Muzzle velocity of the capped version relative to the uncapped one.</summary>
        internal static float VelocityFactor()
        {
            float e = VelocityExponent?.Value ?? 1f;
            return Math.Abs(e) < 1e-6f ? 1f : Math.Clamp(MathF.Pow(Mass, -e), 0.1f, 10f);
        }
    }

    /// <summary>
    /// The APC and APC-HE entries of each shell slot. Their GUIDs are derived from the AP entry's, so
    /// saved racks keep pointing at them. APC stores the AP function list, APC-HE the APHE one; the
    /// GUID is what marks them as capped.
    /// </summary>
    internal static class CappedShells
    {
        private static readonly HashSet<string> apcGuids = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> apcHeGuids = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> apcbcGuids = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> apcbcHeGuids = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, ApheShells.ApheType> ApcbcById = new();
        internal static readonly Dictionary<int, ApheShells.ApheType> ApcbcHeById = new();
        internal static bool IsApcbcGuid(string guid) => guid != null && apcbcGuids.Contains(guid);
        internal static bool IsApcbcHeGuid(string guid) => guid != null && apcbcHeGuids.Contains(guid);
        internal static bool IsApcbcGuid(Il2CppSystem.Guid guid) { try { return IsApcbcGuid(guid.ToString()); } catch { return false; } }
        internal static bool IsApcbcHeGuid(Il2CppSystem.Guid guid) { try { return IsApcbcHeGuid(guid.ToString()); } catch { return false; } }
        internal static bool IsApcbcTypeId(int id) => ApcbcById.ContainsKey(id);
        internal static bool IsApcbcHeTypeId(int id) => ApcbcHeById.ContainsKey(id);
        internal static readonly Dictionary<int, ApheShells.ApheType> ApcById = new();
        internal static readonly Dictionary<int, ApheShells.ApheType> ApcHeById = new();

        internal static bool IsApcGuid(string guid) => guid != null && apcGuids.Contains(guid);
        internal static bool IsApcHeGuid(string guid) => guid != null && apcHeGuids.Contains(guid);

        internal static bool IsApcGuid(Il2CppSystem.Guid guid)
        {
            try { return IsApcGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsApcHeGuid(Il2CppSystem.Guid guid)
        {
            try { return IsApcHeGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsApcTypeId(int id) => ApcById.ContainsKey(id);
        internal static bool IsApcHeTypeId(int id) => ApcHeById.ContainsKey(id);

        private static string DeriveGuid(string prefix, string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(prefix + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds the APC and APC-HE entries to the shell slot if missing (called from EnsureAphe).</summary>
        internal static void Ensure(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string ap = list[0].ProjectileTypeGuid.ToString();
                string apc = DeriveGuid("AmmoOverhaul.APC:", ap);
                string apcHe = DeriveGuid("AmmoOverhaul.APCHE:", ap);
                string apcbc = DeriveGuid("AmmoOverhaul.APCBC:", ap);
                string apcbcHe = DeriveGuid("AmmoOverhaul.APCBCHE:", ap);
                apcGuids.Add(apc);
                apcHeGuids.Add(apcHe);
                apcbcGuids.Add(apcbc);
                apcbcHeGuids.Add(apcbcHe);

                bool hasApc = false, hasApcHe = false, hasApcbc = false, hasApcbcHe = false;
                foreach (var e in list)
                {
                    if (e == null) continue;
                    string g = e.ProjectileTypeGuid.ToString();
                    if (string.Equals(g, apc, StringComparison.OrdinalIgnoreCase)) hasApc = true;
                    if (string.Equals(g, apcHe, StringComparison.OrdinalIgnoreCase)) hasApcHe = true;
                    if (string.Equals(g, apcbc, StringComparison.OrdinalIgnoreCase)) hasApcbc = true;
                    if (string.Equals(g, apcbcHe, StringComparison.OrdinalIgnoreCase)) hasApcbcHe = true;
                }
                if (hasApc && hasApcHe && hasApcbc && hasApcbcHe) return;

                ushort penetratorConstant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { penetratorConstant = apDef.PenetratorConstant; break; }
                }

                var added = new List<ShellBlueprint>();
                if (!hasApc)
                    added.Add(new ShellBlueprint(Il2CppSystem.Guid.Parse(apc),
                        ShellSlotBlueprint.CreateAPShellFunctionDefinitions(penetratorConstant, slot.PropellantLength)));
                if (!hasApcHe)
                    added.Add(new ShellBlueprint(Il2CppSystem.Guid.Parse(apcHe),
                        ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(penetratorConstant, ApheConfig.FuzeDelayMs.Value / 1000f, 0f, slot.PropellantLength)));
                if (!hasApcbc)
                    added.Add(new ShellBlueprint(Il2CppSystem.Guid.Parse(apcbc),
                        ShellSlotBlueprint.CreateAPShellFunctionDefinitions(penetratorConstant, slot.PropellantLength)));
                if (!hasApcbcHe)
                    added.Add(new ShellBlueprint(Il2CppSystem.Guid.Parse(apcbcHe),
                        ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(penetratorConstant, ApheConfig.FuzeDelayMs.Value / 1000f, 0f, slot.PropellantLength)));

                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + added.Count);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                for (int i = 0; i < added.Count; i++) grown[list.Length + i] = added[i];
                slot.generatedProjectileBlueprint = grown;
                Plugin.Verb($"Added {added.Count} capped shell(s) (APC / APC-HE / APCBC / APCBC-HE) to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not add capped shells to shell slot: {e}");
            }
        }
    }
}
