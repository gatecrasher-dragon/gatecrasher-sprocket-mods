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
    /// A kinetic round described by what it is made of: a penetrating core (density, diameter, length)
    /// inside a body of another material. Mass, the core's share of it, and penetration all follow from
    /// these, so new round types only need their materials and core shape.
    ///
    /// Reference: the game's AP shot. Its mass is 1.59e-5 x calibre(mm)^3 kg, which is a steel
    /// (7.85 g/cm^3) cylinder <see cref="EnvelopeCalibres"/> calibres long. Every round fills the same
    /// envelope (same calibre and length), in calibre units:
    ///   core volume     Vc = pi/4 x Dc^2 x Lc          (Dc, Lc in calibres, capped at the envelope)
    ///   envelope volume Ve = pi/4 x EnvelopeCalibres
    ///   mass (x AP)        = (rho_core Vc + rho_body (Ve - Vc)) / (7.85 Ve)
    ///   core share       s = rho_core Vc / (rho_core Vc + rho_body (Ve - Vc))
    ///   penetrator factor  = (sqrt(s) / Dc^0.75)^1.43 x (rho_core / 7.85)^DensityExponent
    /// The game's kinetic penetration is 100 x (sqrt(m) v / ((d x 0.01)^0.75 C))^1.43: the factor is
    /// the core's mass and diameter put through that rule, against the whole round, times a bonus for
    /// a denser core. A plain steel shot (both densities 7.85, Dc = 1, Lc = the envelope) gives mass 1
    /// and factor 1. Mass and launch speed are applied as for every other type; the factor goes into
    /// the penetrator constant C.
    /// </summary>
    internal sealed class Penetrator
    {
        internal const float Steel = 7.85f;
        internal const float EnvelopeCalibres = 2.58f;

        internal static ConfigEntry<float> DensityExponent;

        internal float CoreDensity, CoreDiameter, CoreLength, BodyDensity;

        internal static void BindShared(ConfigFile config)
        {
            DensityExponent = config.Bind("Penetrator density", "Density exponent", 1f / 3f,
                "Extra penetration of a dense core over a steel one of the same mass, diameter and speed: " +
                "x (core density / 7.85)^this. 1/3: tungsten carbide (15.6 g/cm^3) x1.26. 0 = mass and diameter only.");
        }

        private float CoreVolume
        {
            get
            {
                float d = Math.Clamp(CoreDiameter, 0.01f, 1f);
                return MathF.Min(MathF.PI / 4f * d * d * Math.Max(0f, CoreLength), EnvelopeVolume);
            }
        }

        private static float EnvelopeVolume => MathF.PI / 4f * EnvelopeCalibres;

        private float CoreMass => Math.Max(0.01f, CoreDensity) * CoreVolume;
        private float BodyMass => Math.Max(0f, BodyDensity) * (EnvelopeVolume - CoreVolume);

        /// <summary>Round mass relative to the game's steel AP shot of the same calibre.</summary>
        internal float MassMultiplier => Math.Max(0.01f, (CoreMass + BodyMass) / (Steel * EnvelopeVolume));

        /// <summary>Share of the round's mass in the core.</summary>
        internal float CoreShare => CoreMass / Math.Max(1e-6f, CoreMass + BodyMass);

        /// <summary>The core's mass and diameter against the whole round's, through the game's rule: (sqrt(s) / Dc^0.75)^1.43.</summary>
        internal float GeometryFactor => MathF.Pow(MathF.Sqrt(CoreShare) / MathF.Pow(Math.Clamp(CoreDiameter, 0.01f, 1f), 0.75f), 1.43f);

        /// <summary>The bonus for a denser core: (core density / steel)^DensityExponent.</summary>
        internal float DensityFactor => MathF.Pow(Math.Max(0.01f, CoreDensity) / Steel, DensityExponent?.Value ?? 1f / 3f);

        /// <summary>
        /// Penetration relative to a steel shot of the round's own mass, calibre and speed (geometry x density).
        /// Used for the first plate, where the whole round arrives. Behind it only the core carries on
        /// (SimRules strips the body), with its own mass and diameter, so only the density bonus is kept.
        /// </summary>
        internal float Factor => GeometryFactor * DensityFactor;
    }

    /// <summary>
    /// APCR, [APCR] in the config: a light alloy body carrying a small, dense tungsten-carbide core
    /// (see <see cref="Penetrator"/>). The round is lighter than AP, so it leaves the gun faster, and the
    /// dense, narrow core penetrates far more armour. It loses speed faster in flight (light, draggy)
    /// and suffers more on slopes.
    /// </summary>
    internal static class ApcrConfig
    {
        internal static ConfigEntry<float> CoreDensity, CoreDiameter, CoreLength, BodyDensity, VelocityExponent, DragMultiplier;

        internal static void Bind(ConfigFile config)
        {
            const string s = "APCR";
            CoreDensity = config.Bind(s, "Core density (g/cm3)", 15.6f, "Tungsten carbide: 15.6. Steel: 7.85.");
            CoreDiameter = config.Bind(s, "Core diameter (calibres)", 0.47f,
                "Diameter of the core as a fraction of the calibre (45 mm round: 25 mm core).");
            CoreLength = config.Bind(s, "Core length (calibres)", 1.35f, "Length of the core in calibres.");
            BodyDensity = config.Bind(s, "Body density (g/cm3)", 3.5f, "The light alloy body around the core. Aluminium alloy: 2.7.");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 0.5f,
                "Muzzle velocity = the cannon's vanilla muzzle velocity x (projectile mass multiplier ^ -this). " +
                "Defaults: x0.6 mass -> x1.36 velocity. 0.5 keeps the muzzle energy the same (x1.29).");
            ApheConfig.RemoveOrphan(config, s, "Slope factor"); // slopes: War Thunder's APCR table (WtTables)
            DragMultiplier = config.Bind(s, "Air drag multiplier", 1.3f,
                "Air drag on the round x this (the light, wide alloy body slows down quickly). Being lighter it already " +
                "loses speed faster than AP: deceleration = drag / mass. Applies to newly started battles.");
        }

        internal static Penetrator Round => new Penetrator
        {
            CoreDensity = CoreDensity?.Value ?? 15.6f,
            CoreDiameter = CoreDiameter?.Value ?? 0.55f,
            CoreLength = CoreLength?.Value ?? 1.33f,
            BodyDensity = BodyDensity?.Value ?? 2.7f,
        };

        /// <summary>Projectile mass relative to the cannon's AP (from the densities and core shape).</summary>
        internal static float Mass => Round.MassMultiplier;
        internal static float Drag => Math.Clamp(DragMultiplier?.Value ?? 1.3f, 0.1f, 10f);

        /// <summary>Penetration from the core relative to a steel shot of the round's mass and calibre at the same speed.</summary>
        internal static float CoreFactor => Round.Factor;

        /// <summary>The APCR penetrator constant for the cannon's AP constant (the core; mass and speed apply on top).</summary>
        internal static ushort Constant(ushort apConstant) => EdgeContact.ScaleConstant(apConstant, CoreFactor);
    }

    /// <summary>
    /// APCR core per shell slot (cannon panel sliders): its diameter and length in calibres; the config's
    /// core where unset. Sets the round's mass (core plus light body) and, with KineticRule, its penetration.
    /// </summary>
    internal static class ApcrSlot
    {
        internal const float DiaMin = 0.30f, DiaMax = 0.70f, LenMin = 0.6f, LenMax = 3.0f;

        internal static Penetrator Of(ShellSlotBlueprint slot)
        {
            var p = ApcrConfig.Round;
            if (slot == null) return p;
            var (d, l) = RodData.ApcrCore(slot);
            if (d > 0f) p.CoreDiameter = Math.Clamp(d, DiaMin, DiaMax);
            if (l > 0f) p.CoreLength = Math.Clamp(l, LenMin, LenMax);
            return p;
        }

        /// <summary>Round mass over the slot's AP mass, at the usual length.</summary>
        internal static float MassRatio(ShellSlotBlueprint slot) => Of(slot).MassMultiplier;

        private static readonly Dictionary<int, Penetrator> byType = new();
        /// <summary>The core of the APCR round being simulated now (null: the config's).</summary>
        internal static Penetrator Current;
        internal static Penetrator CurrentOrConfig => Current ?? ApcrConfig.Round;

        internal static void NoteType(int typeId, ShellSlotBlueprint slot)
        {
            if (slot == null) return;
            var (d, l) = RodData.ApcrCore(slot);
            if (d <= 0f && l <= 0f) { byType.Remove(typeId); return; }
            var p = Of(slot);
            byType[typeId] = p;
            Plugin.Verb($"APCR type {typeId}: core {p.CoreDiameter:0.##} x {p.CoreLength:0.##} calibres, {p.CoreShare * 100f:0}% of the round, " +
                        $"round mass x{p.MassMultiplier:0.###} of AP.");
        }

        internal static Penetrator OfType(int typeId) => byType.TryGetValue(typeId, out var p) ? p : null;

        /// <summary>The core's mass (kg): fixed by its size, whatever the round's length.</summary>
        internal static float CoreMassKg(ShellSlotBlueprint slot)
        {
            try { var p = Of(slot); return slot.ProjectileMass * p.MassMultiplier * p.CoreShare; } catch { return 0f; }
        }
    }

    /// <summary>
    /// The APCR entry of each shell slot. Its GUID is derived from the AP entry's, so saved racks keep
    /// pointing at it. It stores the AP function list; the GUID marks it as APCR.
    /// </summary>
    internal static class ApcrShells
    {
        private static readonly HashSet<string> guids = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, ApheShells.ApheType> ById = new();

        internal static bool IsApcrGuid(string guid) => guid != null && guids.Contains(guid);

        internal static bool IsApcrGuid(Il2CppSystem.Guid guid)
        {
            try { return IsApcrGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsApcrTypeId(int id) => ById.ContainsKey(id);

        private static string DeriveGuid(string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes("AmmoOverhaul.APCR:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds the APCR entry to the shell slot if missing (called from EnsureAphe).</summary>
        internal static void Ensure(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string apcr = DeriveGuid(list[0].ProjectileTypeGuid.ToString());
                guids.Add(apcr);
                foreach (var e in list)
                    if (e != null && string.Equals(e.ProjectileTypeGuid.ToString(), apcr, StringComparison.OrdinalIgnoreCase)) return;

                ushort penetratorConstant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { penetratorConstant = apDef.PenetratorConstant; break; }
                }

                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + 1);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                grown[list.Length] = new ShellBlueprint(Il2CppSystem.Guid.Parse(apcr),
                    ShellSlotBlueprint.CreateAPShellFunctionDefinitions(penetratorConstant, slot.PropellantLength));
                slot.generatedProjectileBlueprint = grown;
                Plugin.Verb($"Added APCR shell to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not add APCR to shell slot: {e}");
            }
        }
    }
}
