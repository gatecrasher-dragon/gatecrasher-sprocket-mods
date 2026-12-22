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
    /// The mod's ammo types. Numbers are used everywhere a type is stored or compared
    /// (rack editor and cannon panel dropdown indices, range tables, loader bookkeeping).
    /// </summary>
    internal static class AmmoKinds
    {
        internal const int AP = 0, APHE = 1, HE = 2, HEAT = 3, APC = 4, APCHE = 5, APCR = 6, APDS = 7, APFSDS = 8, HEATFS = 9, APCBC = 10, APCBCHE = 11;
        internal const int Count = 12;
        internal static readonly string[] Labels = { "AP", "APHE", "HE", "HEAT", "APC", "APC-HE", "APCR", "APDS", "APFSDS", "HEAT-FS", "APCBC", "APCBC-HE" };

        /// <summary>The type's key in tech-dates.txt (ammo.AP, ammo.APCHE, ammo.HEATFS ...).</summary>
        internal static string EraKey(int kind) => "ammo." + Label(kind).Replace("-", "");

        /// <summary>Invented by the design's era (Gatecrasher.Shared.TechDates).</summary>
        internal static bool Invented(int kind) => Gatecrasher.Shared.TechDates.Available(EraKey(kind));

        /// <summary>The types to offer, in order: those invented by the design's era, plus current (kept so a loaded design shows it).</summary>
        internal static System.Collections.Generic.List<int> Offered(int current = -1)
        {
            var list = new System.Collections.Generic.List<int>();
            for (int k = 0; k < Count; k++) if (k == current || Invented(k)) list.Add(k);
            return list;
        }

        /// <summary>APCBC or APCBC-HE: a penetrating cap under a pointed ballistic cap.</summary>
        internal static bool IsBallisticCapped(int kind) => kind == APCBC || kind == APCBCHE;

        /// <summary>APDS or APFSDS: a sub-calibre rod with its own diameter, length and material.</summary>
        internal static bool IsRod(int kind) => kind == APDS || kind == APFSDS;

        /// <summary>A shaped-charge shell (HEAT or HEAT-FS).</summary>
        internal static bool IsHeat(int kind) => kind == HEAT || kind == HEATFS;

        /// <summary>
        /// The type a variant behaves like for warheads and kinetic handling (APC and APCR -> AP,
        /// APC-HE -> APHE); others unchanged. APCR's penetrator differs: see <see cref="ApcrConfig"/>.
        /// </summary>
        internal static int Base(int kind) => kind == APC || kind == APCBC || kind == APCR || kind == APDS || kind == APFSDS ? AP : kind == APCHE || kind == APCBCHE ? APHE : kind == HEATFS ? HEAT : kind;

        /// <summary>The shell has a cap: it turns into the plate's normal inside armour.</summary>
        internal static bool IsCapped(int kind) => kind == APC || kind == APCHE || IsBallisticCapped(kind);

        /// <summary>Plain kinetic shell (AP, APC or APCR): no filler.</summary>
        internal static bool IsKinetic(int kind) => Base(kind) == AP;

        internal static string Label(int kind) => kind >= 0 && kind < Labels.Length ? Labels[kind] : "AP";

        /// <summary>Type of a registered projectile (battle), by ProjectileTypeID value.</summary>
        internal static int OfTypeId(int id) =>
            RodShells.KindOfTypeId(id) is int rod && rod >= 0 ? rod :
            ApheShells.IsApheTypeId(id) ? APHE : HeShells.IsHeTypeId(id) ? HE : HeatShells.IsHeatTypeId(id) ? HEAT :
            CappedShells.IsApcTypeId(id) ? APC : CappedShells.IsApcHeTypeId(id) ? APCHE : ApcrShells.IsApcrTypeId(id) ? APCR :
            CappedShells.IsApcbcTypeId(id) ? APCBC : CappedShells.IsApcbcHeTypeId(id) ? APCBCHE : AP;

        internal static int OfGuid(Il2CppSystem.Guid guid) =>
            RodShells.KindOfGuid(guid) is int rod && rod >= 0 ? rod :
            HeShells.IsHeGuid(guid) ? HE : HeatShells.IsHeatGuid(guid) ? HEAT : CappedShells.IsApcGuid(guid) ? APC :
            ApcrShells.IsApcrGuid(guid) ? APCR : CappedShells.IsApcbcGuid(guid) ? APCBC : CappedShells.IsApcbcHeGuid(guid) ? APCBCHE :
            CappedShells.IsApcHeGuid(guid) ? APCHE : ApheShells.IsApheGuid(guid) ? APHE : AP;

        internal static int OfEntry(ShellBlueprint entry)
        {
            if (entry == null) return AP;
            try
            {
                int rod = RodShells.KindOfGuid(entry.ProjectileTypeGuid);
                if (rod >= 0) return rod;
                if (HeShells.IsHeGuid(entry.ProjectileTypeGuid)) return HE;
                if (HeatShells.IsHeatGuid(entry.ProjectileTypeGuid)) return HEAT;
                if (CappedShells.IsApcGuid(entry.ProjectileTypeGuid)) return APC;
                if (CappedShells.IsApcHeGuid(entry.ProjectileTypeGuid)) return APCHE;
                if (ApcrShells.IsApcrGuid(entry.ProjectileTypeGuid)) return APCR;
                if (CappedShells.IsApcbcGuid(entry.ProjectileTypeGuid)) return APCBC;
                if (CappedShells.IsApcbcHeGuid(entry.ProjectileTypeGuid)) return APCBCHE;
            }
            catch { }
            return ApheShells.IsAphe(entry) ? APHE : AP;
        }

        /// <summary>The shell slot's entry for this type, adding the mod's entries if missing.</summary>
        internal static ShellBlueprint Entry(ShellSlotBlueprint slot, int kind)
        {
            if (slot == null) return null;
            ApheShells.EnsureAphe(slot); // also adds HE
            var list = slot.generatedProjectileBlueprint;
            if (list == null) return null;
            foreach (var e in list)
                if (e != null && OfEntry(e) == kind) return e;
            return kind == AP && list.Length > 0 ? list[0] : null;
        }

        /// <summary>Mass multiplier with the shell slot known (rods: launch mass over the slot's AP mass).</summary>
        internal static float MassMultiplier(int kind, ShellSlotBlueprint slot)
        {
            if (!IsRod(kind)) return BaseMassMultiplier(kind, slot) * ShellLength.Factor(slot, kind);
            float ap = 0f;
            try { ap = slot?.ProjectileMass ?? 0f; } catch { }
            var spec = RodData.Spec(slot, kind);
            return ap > 0f ? Math.Max(0.01f, spec.LaunchMassKg / ap) : 1f;
        }

        /// <summary>Velocity multiplier with the shell slot known (rods: from launch mass).</summary>
        internal static float VelocityMultiplier(int kind, ShellSlotBlueprint slot)
        {
            if (!IsRod(kind)) return BaseVelocityMultiplier(kind, slot) * ShellLength.VelocityFactor(slot, kind);
            float ap = 0f;
            try { ap = slot?.ProjectileMass ?? 0f; } catch { }
            return RodData.Spec(slot, kind).VelocityMultiplier(ap);
        }

        /// <summary>Kinetic penetration over vanilla AP from this round's mass and speed alone (usual length, slot known).</summary>
        internal static float SlotKineticFactor(int kind, ShellSlotBlueprint slot) =>
            MathF.Pow(MathF.Sqrt(BaseMassMultiplier(kind, slot)) * BaseVelocityMultiplier(kind, slot), 1.43f);

        /// <summary>Mass multiplier at the usual length with the slot known (APCR: the slot's core).</summary>
        internal static float BaseMassMultiplier(int kind, ShellSlotBlueprint slot) =>
            kind == APCR && slot != null ? ApcrSlot.MassRatio(slot) : MassMultiplier(kind);

        /// <summary>Velocity multiplier at the usual length with the slot known (APCR: from the slot's core).</summary>
        internal static float BaseVelocityMultiplier(int kind, ShellSlotBlueprint slot)
        {
            if (kind != APCR || slot == null) return VelocityMultiplier(kind);
            float e = ApcrConfig.VelocityExponent?.Value ?? 0f;
            return Math.Abs(e) < 1e-6f ? 1f : Math.Clamp(MathF.Pow(ApcrSlot.MassRatio(slot), -e), 0.1f, 10f);
        }

        /// <summary>Mass multiplier of a registered projectile type (rods from their registration).</summary>
        internal static float MassMultiplierOfType(int typeId)
        {
            int kind = OfTypeId(typeId);
            return IsRod(kind) ? RodShells.MassMultiplierOfType(typeId) : MassMultiplier(kind) * ShellLength.MassOfType(typeId);
        }

        internal static float MassMultiplier(int kind) => kind switch
        {
            APHE => Math.Max(0.01f, ApheConfig.MassMultiplier.Value),
            HE => Math.Max(0.01f, HeConfig.MassMultiplier.Value),
            HEAT => Math.Max(0.01f, HeatConfig.MassMultiplier.Value),
            HEATFS => Math.Max(0.01f, RodConfig.HeatFsMassMultiplier?.Value ?? 0.55f),
            APC => CapConfig.Mass,
            APCHE => Math.Max(0.01f, ApheConfig.MassMultiplier.Value) * CapConfig.Mass,
            APCBC => CapConfig.Mass * CapConfig.WindshieldMass,
            APCBCHE => Math.Max(0.01f, ApheConfig.MassMultiplier.Value) * CapConfig.Mass * CapConfig.WindshieldMass,
            APCR => ApcrConfig.Mass,
            _ => 1f,
        };

        /// <summary>
        /// Muzzle velocity of this ammo type relative to the cannon's (vanilla) muzzle velocity. The game
        /// sets launch speed from the cannon alone, so the mod scales it from the mass multiplier.
        /// </summary>
        internal static float VelocityMultiplier(int kind)
        {
            // Capped: the uncapped version's velocity, slowed by the cap's extra mass.
            if (IsCapped(kind))
            {
                float e = CapConfig.VelocityExponent?.Value ?? 1f;
                float capMass = MassMultiplier(kind) / Math.Max(0.01f, MassMultiplier(Base(kind)));
                float f = Math.Abs(e) < 1e-6f ? 1f : MathF.Pow(capMass, -e);
                return Math.Clamp(VelocityMultiplier(Base(kind)) * f, 0.1f, 10f);
            }
            float exponent = kind switch
            {
                APHE => ApheConfig.VelocityExponent?.Value ?? 0f,
                HE => HeConfig.VelocityExponent?.Value ?? 0f,
                HEAT or HEATFS => HeatConfig.VelocityExponent?.Value ?? 0f,
                APCR => ApcrConfig.VelocityExponent?.Value ?? 0f,
                _ => 0f,
            };
            if (Math.Abs(exponent) < 1e-6f) return 1f;
            return Math.Clamp(MathF.Pow(MassMultiplier(kind), -exponent), 0.1f, 10f);
        }

        /// <summary>
        /// Kinetic penetration relative to vanilla under the game's AP rule (pen ~ (sqrt(m) v)^1.43),
        /// for this type's mass and velocity multipliers.
        /// </summary>
        internal static float KineticPenetrationFactor(int kind) =>
            MathF.Pow(MathF.Sqrt(MassMultiplier(kind)) * VelocityMultiplier(kind), 1.43f);

        /// <summary>
        /// The penetrator constant this type fires with, for the cannon's vanilla AP constant, with mass
        /// and speed applied separately (they come from the registered mass and the launch speed).
        /// </summary>
        internal static ushort OwnConstant(int kind, ushort vanilla, float dMm, float massKg, float fillerFraction = 0f, ShellSlotBlueprint slot = null) =>
            KineticRule.Applies(kind) && kind != HE ? KineticRule.Constant(vanilla, KineticRule.Scale(kind, dMm, massKg, fillerFraction, slot)) : vanilla;

        /// <summary>Kinetic penetration relative to vanilla AP at the vanilla speed: mass, speed and penetrator together.</summary>
        internal static float TotalKineticFactor(int kind) => kind switch
        {
            AP => ApBuff.Multiplier,
            APC or APCBC => ApBuff.Multiplier * KineticPenetrationFactor(kind),
            APCR => ApcrConfig.CoreFactor * KineticPenetrationFactor(APCR),
            _ => KineticPenetrationFactor(kind),
        };

        internal static Warhead WarheadOf(int kind) => kind switch
        {
            APHE => Warhead.Aphe,
            HE => Warhead.He,
            HEAT or HEATFS => Warhead.Heat,
            APCHE => Warhead.ApcHe,
            APCBCHE => Warhead.ApcbcHe,
            _ => null,
        };
    }

    /// <summary>
    /// What an explosive shell does on a hit: when the fuze arms, how long it waits, how much
    /// filler it carries and how thick a wall its blast damages through. APHE and HE share the
    /// detonation code (fragments, blast, overpressure); only these numbers differ.
    /// </summary>
    internal sealed class Warhead
    {
        public string Label;
        public Func<float> ArmingMm;
        public Func<float> DelayMs;
        /// <summary>Filler (kg) of a shell: (projectile mass kg, calibre m) -> kg.</summary>
        public Func<float, float, float> FillerKg;
        public Func<float, float> OverpressureMm;  // filler (kg) -> mm
        public Func<float> PowerPerGram;
        /// <summary>Zero-delay fuzes: a shell that punches through a plate bursts on its far side.</summary>
        public bool BurstBehindPenetratedPlate;
        /// <summary>Filler (kg) -> furthest the blast reaches (m); null = vanilla sqrt(power / 10).</summary>
        public Func<float, float> BlastRadiusM;
        public Func<int> FragmentCount;
        public Func<float> FragmentMassGrams;
        public Func<float> FragmentSpread;
        /// <summary>Penetrator constant of the fragments; null = the game's spall fragment constant.</summary>
        public Func<ushort> FragmentConstant;
        /// <summary>Air distance (m) over which fragment penetration halves; 0 = no falloff.</summary>
        public Func<float> FragmentHalfDistanceM;

        /// <summary>The shared warhead this one was copied from (null when it is not a filler copy).</summary>
        private Warhead origin;

        /// <summary>Same warhead type, whatever the filler. Use this, never ==: WithFiller returns copies.</summary>
        internal bool Is(Warhead w) => w != null && (origin ?? this) == (w.origin ?? w);

        /// <summary>A copy whose filler is scaled by ratio (the cannon's saved filler setting).</summary>
        internal Warhead WithFiller(float ratio)
        {
            if (Math.Abs(ratio - 1f) < 1e-4f || FillerKg == null) return this;
            var c = (Warhead)MemberwiseClone();
            c.origin = origin ?? this;
            var f = FillerKg;
            c.FillerKg = (mass, calibre) => f(mass, calibre) * ratio;
            return c;
        }

        internal float Power(float fillerKg) => Math.Max(0f, fillerKg) * 1000f * PowerPerGram();

        internal float Radius(float fillerKg)
        {
            float vanilla = MathF.Sqrt(Math.Max(0f, Power(fillerKg)) / 10f);
            return BlastRadiusM == null ? vanilla : Math.Min(vanilla, Math.Max(0f, BlastRadiusM(fillerKg)));
        }

        internal static readonly Warhead Aphe = new()
        {
            Label = "APHE",
            ArmingMm = () => ApheConfig.ArmingThicknessMm.Value,
            DelayMs = () => ApheConfig.FuzeDelayMs.Value,
            FillerKg = (mass, calibre) => ApheConfig.FillerKg(mass),
            OverpressureMm = ApheConfig.OverpressureMm,
            PowerPerGram = () => ApheConfig.PowerPerGram.Value,
            BlastRadiusM = ApheConfig.BlastRadiusM,
            FragmentCount = () => ApheConfig.FragmentCount.Value,
            FragmentMassGrams = () => ApheConfig.FragmentMassGrams.Value,
            FragmentSpread = () => ApheConfig.FragmentSpread.Value,
            FragmentHalfDistanceM = () => 0f,
        };

        /// <summary>APC-HE: APHE with a cap. The filler is the uncapped shell's (the cap adds steel, not explosive).</summary>
        internal static readonly Warhead ApcHe = new()
        {
            Label = "APC-HE",
            ArmingMm = () => ApheConfig.ArmingThicknessMm.Value,
            DelayMs = () => ApheConfig.FuzeDelayMs.Value,
            FillerKg = (mass, calibre) => ApheConfig.FillerKg(mass / CapConfig.Mass),
            OverpressureMm = ApheConfig.OverpressureMm,
            PowerPerGram = () => ApheConfig.PowerPerGram.Value,
            BlastRadiusM = ApheConfig.BlastRadiusM,
            FragmentCount = () => ApheConfig.FragmentCount.Value,
            FragmentMassGrams = () => ApheConfig.FragmentMassGrams.Value,
            FragmentSpread = () => ApheConfig.FragmentSpread.Value,
            FragmentHalfDistanceM = () => 0f,
        };

        /// <summary>APCBC-HE: APC-HE under a ballistic cap; same filler (the windshield is sheet steel).</summary>
        internal static readonly Warhead ApcbcHe = new()
        {
            Label = "APCBC-HE",
            ArmingMm = () => ApheConfig.ArmingThicknessMm.Value,
            DelayMs = () => ApheConfig.FuzeDelayMs.Value,
            FillerKg = (mass, calibre) => ApheConfig.FillerKg(mass / (CapConfig.Mass * CapConfig.WindshieldMass)),
            OverpressureMm = ApheConfig.OverpressureMm,
            PowerPerGram = () => ApheConfig.PowerPerGram.Value,
            BlastRadiusM = ApheConfig.BlastRadiusM,
            FragmentCount = () => ApheConfig.FragmentCount.Value,
            FragmentMassGrams = () => ApheConfig.FragmentMassGrams.Value,
            FragmentSpread = () => ApheConfig.FragmentSpread.Value,
            FragmentHalfDistanceM = () => 0f,
        };

        internal static readonly Warhead He = new()
        {
            Label = "HE",
            ArmingMm = () => HeConfig.FuzeSensitivityMm.Value,
            DelayMs = () => HeConfig.FuzeDelayMs.Value,
            FillerKg = (mass, calibre) => HeConfig.FillerKg(mass),
            OverpressureMm = HeConfig.OverpressureMm,
            PowerPerGram = () => HeConfig.PowerPerGram.Value,
            BurstBehindPenetratedPlate = true,
            BlastRadiusM = HeConfig.BlastRadiusM,
            FragmentCount = () => HeConfig.FragmentCount.Value,
            FragmentMassGrams = () => HeConfig.FragmentMassGrams.Value,
            FragmentSpread = () => HeConfig.FragmentSpread.Value,
            FragmentConstant = HeConfig.FragmentConstant,
            FragmentHalfDistanceM = () => HeConfig.FragmentHalfDistanceM.Value,
        };

        /// <summary>
        /// HEAT: bursts on the plate it strikes. Its jet fragments are made by HeatJet, not Fragments();
        /// the filler sets the blast. Fragment entries here only describe the jet for shared code.
        /// </summary>
        internal static readonly Warhead Heat = new()
        {
            Label = "HEAT",
            ArmingMm = () => 0f,
            DelayMs = () => 0f,
            FillerKg = (mass, calibre) => HeatConfig.FillerKg(calibre),
            OverpressureMm = HeatConfig.OverpressureMm,
            PowerPerGram = () => HeatConfig.PowerPerGram.Value,
            BlastRadiusM = HeatConfig.BlastRadiusM,
            FragmentCount = () => HeatConfig.JetFragmentCount.Value,
            FragmentMassGrams = () => 0f,
            FragmentSpread = () => 0f,
            FragmentHalfDistanceM = () => 0f,
        };
    }

    /// <summary>
    /// HE balancing, [HE] in the config. Filler grows with shell mass (5 kg: 500 g, 25 kg: 3.6 kg).
    /// Kinetic penetration: de Marre with K 0.15 x the filler table (KineticRule), so small fast shells
    /// punch through more. Overpressure: War Thunder's table of HE penetration by explosive mass.
    /// </summary>
    internal static class HeConfig
    {
        internal static ConfigEntry<float> MassMultiplier, FuzeSensitivityMm, FuzeDelayMs, PowerPerGram;
        internal static ConfigEntry<float> FillerCoefficient, FillerExponent;
        internal static ConfigEntry<float> KineticMultiplier, OverpressureMultiplier;
        internal static ConfigEntry<float> BlastRadiusCoefficient, CameraShakeMultiplier, CameraShakeSeconds;
        internal static ConfigEntry<int> FragmentCount;
        internal static ConfigEntry<float> FragmentMassGrams, FragmentSpread, FragmentPointBlankMm, FragmentHalfDistanceM;
        internal static ConfigEntry<float> VelocityExponent;

        internal static void Bind(ConfigFile config)
        {
            const string s = "HE";
            MassMultiplier = config.Bind(s, "Projectile mass multiplier", 0.92f,
                "HE projectile mass = the cannon's AP projectile mass x this. Filler and kinetic penetration scale " +
                "with it, and the muzzle velocity follows it (see Muzzle velocity mass exponent). Applies to newly started battles.");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 0.5f, ApheConfig.VelocityExponentNote);
            if (ApheConfig.MigrateMassV5 && Math.Abs(MassMultiplier.Value - 1f) < 1e-4f)
            {
                MassMultiplier.Value = 1.1f;
                Plugin.Logger.LogInfo("Config migrated to v5: HE projectile mass x1.1.");
            }
            FuzeSensitivityMm = config.Bind(s, "Fuze sensitivity (mm)", 1f,
                "Armour (line-of-sight mm) that sets the fuze off.");
            FuzeDelayMs = config.Bind(s, "Fuze delay (ms)", 0f,
                "Time between the fuze going off and the burst. 0 = bursts on contact; a shell that punches " +
                "through the plate bursts just behind it.");
            PowerPerGram = config.Bind(s, "Blast power per gram of filler", 50f,
                "Explosive power = filler grams x this. Damage = min(power, power / distance^2), as in vanilla. " +
                "Fragments use the [APHE] fragment settings.");
            FillerCoefficient = config.Bind(s, "Filler coefficient", 0.069444f,
                "Filler (kg) = coefficient x (shell mass kg ^ exponent). Defaults: 5 kg -> 0.5 kg, 25 kg -> 3.6 kg.");
            FillerExponent = config.Bind(s, "Filler exponent", 1.226566f, "See Filler coefficient.");
            foreach (var k in new[] { "Kinetic penetration coefficient", "Kinetic penetration exponent", "Overpressure coefficient", "Overpressure exponent" })
                ApheConfig.RemoveOrphan(config, s, k);
            KineticMultiplier = config.Bind(s, "Kinetic penetration multiplier", 1f,
                "Kinetic penetration = de Marre (K 0.15, less for a larger filler share) x this; it rises with impact speed.");
            OverpressureMultiplier = config.Bind(s, "Overpressure multiplier", 1f,
                "Overpressure (thickest armour, effective mm, the blast damages through) = War Thunder's table by filler mass x this. " +
                "Defaults: 500 g -> 8.3 mm, 3.6 kg -> 36.5 mm, 10 kg -> 62 mm.");
            BlastRadiusCoefficient = config.Bind(s, "Blast radius coefficient", 3f,
                "Furthest the blast reaches (m) = coefficient x cube root of filler kg (blast scaling). " +
                "Defaults: 500 g -> 2.4 m, 3.6 kg -> 4.6 m. Never more than the vanilla sqrt(power / 10).");
            CameraShakeMultiplier = config.Bind(s, "Camera shake multiplier", 0.2f,
                "Camera shake right after any explosive shell bursts (APHE, HE or HEAT) is multiplied by this " +
                "(1 = vanilla, 0 = none).");
            CameraShakeSeconds = config.Bind(s, "Camera shake damping time (s)", 1f,
                "How long after an APHE, HE or HEAT burst the camera shake is damped.");
            FragmentCount = config.Bind(s, "Fragment count", 80, "Fragments thrown by an HE burst.");
            FragmentMassGrams = config.Bind(s, "Fragment mass (g)", 20f,
                "Mass of each HE fragment (never more than the shell casing divided by the fragment count).");
            FragmentSpread = config.Bind(s, "Fragment spread multiplier", 1f,
                "Multiplies the sideways part of the burst velocity. 1 = an even burst in all directions " +
                "(plus the shell's own velocity).");
            FragmentPointBlankMm = config.Bind(s, "Fragment penetration at point blank, 25 kg shell (mm)", 36.5f,
                "Sets the fragments' penetrator constant: a fragment thrown at the burst speed of a 25 kg HE shell " +
                "penetrates this much armour right at the burst. Other shell sizes follow from their burst speed; " +
                "a moving shell adds its velocity, so forward fragments hit harder.");
            FragmentHalfDistanceM = config.Bind(s, "Fragment penetration half distance (m)", 1f,
                "Fragments slow down exponentially with the distance they fly through air before hitting " +
                "something: penetration halves every this many metres (25% at 2x, 6% at 4x). 0 = no falloff.");
        }

        /// <summary>Burst (Gurney) speed of a shell's fragments, m/s.</summary>
        internal static float BurstSpeed(float fillerKg, float bodyKg)
        {
            float cm = fillerKg / Math.Max(0.001f, bodyKg);
            return ApheConfig.GurneyVelocity.Value * MathF.Sqrt(cm / (1f + cm / 2f));
        }

        /// <summary>Fragment diameter (m) of a steel sphere of this mass.</summary>
        internal static float FragmentDiameterM(float massKg) => MathF.Pow(6f * massKg / (MathF.PI * 7850f), 1f / 3f);

        /// <summary>
        /// Fragment penetrator constant solved from the game's penetration formula so a fragment of a
        /// 25 kg HE shell, at that shell's burst speed, penetrates FragmentPointBlankMm.
        /// </summary>
        internal static ushort FragmentConstant()
        {
            const float refMass = 25f;
            float filler = FillerKg(refMass), body = Math.Max(0.001f, refMass - filler);
            int count = Math.Max(1, FragmentCount.Value);
            float frag = Math.Min(Math.Max(0.0001f, FragmentMassGrams.Value / 1000f), body / count);
            float v = BurstSpeed(filler, body);
            float target = Math.Max(0.1f, FragmentPointBlankMm.Value);
            double d = Math.Pow(FragmentDiameterM(frag) * 1000.0 * 0.01, 0.75);
            double c = Math.Sqrt(frag) * v / (d * Math.Pow(target / 100.0, 1.0 / 1.43));
            return (ushort)Math.Clamp(Math.Round(double.IsFinite(c) ? c : 4000.0), 1, ushort.MaxValue);
        }

        internal static float BlastRadiusM(float fillerKg) =>
            Math.Max(0f, BlastRadiusCoefficient.Value) * MathF.Cbrt(Math.Max(0f, fillerKg));

        internal static float FillerKg(float massKg) =>
            massKg <= 0f ? 0f : Math.Max(0f, FillerCoefficient.Value) * MathF.Pow(massKg, FillerExponent.Value);

        /// <summary>Kinetic penetration (mm) of an HE shell of this mass and calibre striking at this speed.</summary>
        internal static float PenetrationMm(float massKg, float diameterM, float speed)
        {
            if (massKg <= 0f || diameterM <= 0f || speed <= 1f) return 0f;
            float frac = FillerKg(massKg) / massKg;
            float k = KineticRule.K(AmmoKinds.HE) * KineticRule.Efficiency(frac) * Math.Max(0f, KineticMultiplier?.Value ?? 1f);
            return 100f * k * MathF.Pow(massKg, 0.71f) * MathF.Pow(speed / 1900f, 1.43f) / MathF.Pow(diameterM * 10f, 1.07f);
        }

        // War Thunder's HE penetration by explosive mass (kg TNT -> mm), interpolated linearly.
        private static readonly float[] TableKg = { 0f, 0.005f, 0.1f, 0.2f, 2f, 3f, 5f, 6f, 8f, 9f, 10f, 11f, 25f, 40f, 120f, 300f, 500f, 700f, 1500f, 3500f, 5000f, 6000f };
        private static readonly float[] TableMm = { 0f, 2f, 4f, 5f, 25f, 35f, 40f, 50f, 60f, 61f, 62f, 63f, 65f, 70f, 82f, 96f, 111f, 127f, 191f, 320f, 350f, 365f };

        internal static float BlastTableMm(float fillerKg)
        {
            if (!(fillerKg > 0f)) return 0f;
            for (int i = 1; i < TableKg.Length; i++)
                if (fillerKg <= TableKg[i])
                    return TableMm[i - 1] + (TableMm[i] - TableMm[i - 1]) * (fillerKg - TableKg[i - 1]) / (TableKg[i] - TableKg[i - 1]);
            return TableMm[^1];
        }

        internal static float OverpressureMm(float fillerKg) => BlastTableMm(fillerKg) * Math.Max(0f, OverpressureMultiplier?.Value ?? 1f);

        /// <summary>
        /// Penetrator constant that makes the game's penetration formula give the HE penetration for
        /// this shell at this speed (penetration falls as the constant rises).
        /// </summary>
        internal static ushort ConstantFor(float diameter, float massKg, float speed, ushort current, out float targetMm)
        {
            targetMm = PenetrationMm(massKg, diameter, speed);
            return ConstantForTarget(diameter, massKg, speed, current, targetMm);
        }

        /// <summary>
        /// Penetrator constant giving targetMm for a penetrator of this diameter (metres), mass and
        /// speed. The game's formula (PenetrationUtils.ComputePenetration, diameter in mm) is
        ///   penetration = 100 x (sqrt(mass) x speed / ((diameter_mm x 0.01)^0.75 x constant))^1.43
        /// which solves for the constant directly.
        /// </summary>
        internal static ushort ConstantForTarget(float diameterM, float massKg, float speed, ushort current, float targetMm)
        {
            if (targetMm <= 0f || speed <= 1f || massKg <= 0f || diameterM <= 0f) return current;
            double d = Math.Pow(diameterM * 1000.0 * 0.01, 0.75);
            double c = Math.Sqrt(massKg) * speed / (d * Math.Pow(targetMm / 100.0, 1.0 / 1.43));
            if (!double.IsFinite(c)) return current;
            return (ushort)Math.Clamp(Math.Round(c), 1, ushort.MaxValue);
        }

        /// <summary>The game's penetration (mm) for a penetrator; diameter in metres.</summary>
        internal static float Penetration(float diameterM, float massKg, float speed, ushort constant) =>
            PenetrationUtils.ComputePenetration(diameterM * 1000f, massKg, speed, constant);
    }

    /// <summary>
    /// The HE entry of each shell slot, next to AP and APHE. Its GUID is derived from the AP
    /// entry's, so saved racks keep pointing at it. Its function list is the same as APHE's
    /// (AP + HE); the GUID is what marks it as HE.
    /// </summary>
    internal static class HeShells
    {
        private static readonly HashSet<string> heGuids = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, ApheShells.ApheType> TypesById = new();

        internal static bool IsHeGuid(string guid) => guid != null && heGuids.Contains(guid);

        internal static bool IsHeGuid(Il2CppSystem.Guid guid)
        {
            try { return IsHeGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsHeTypeId(int id) => TypesById.ContainsKey(id);

        internal static string DeriveGuid(string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes("AmmoOverhaul.HE:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds the HE entry to the shell slot if it has none (called from EnsureAphe).</summary>
        internal static void EnsureHe(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string guid = DeriveGuid(list[0].ProjectileTypeGuid.ToString());
                heGuids.Add(guid);
                foreach (var e in list)
                    if (e != null && string.Equals(e.ProjectileTypeGuid.ToString(), guid, StringComparison.OrdinalIgnoreCase))
                        return;

                ushort penetratorConstant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { penetratorConstant = apDef.PenetratorConstant; break; }
                }
                // Kinetic penetration and the burst are set at registration and at the hit; these
                // stored values only describe an AP shell with an HE function.
                var defs = ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(penetratorConstant, 0f, 0f, slot.PropellantLength);
                var he = new ShellBlueprint(Il2CppSystem.Guid.Parse(guid), defs);
                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + 1);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                grown[list.Length] = he;
                slot.generatedProjectileBlueprint = grown;
                Plugin.Verb($"Added HE shell {guid} to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not add HE to shell slot: {e}");
            }
        }
    }
}
