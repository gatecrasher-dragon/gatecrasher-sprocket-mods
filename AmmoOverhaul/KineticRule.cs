using System;
using Sprocket.Vehicles.AmmunitionStorage;

namespace AmmoOverhaul
{
    /// <summary>
    /// Kinetic penetration of full-calibre shells, APCR and HE bodies, fitted to War Thunder's de Marre rule
    /// (datamine: pen = 100 K m^0.71 (v/1900)^1.43 / (d/100)^1.07, x the filler table for explosive shells).
    /// The game's formula is pen = 100 (sqrt(m) v / ((d/100)^0.75 C))^1.43; this gives the penetrator constant C
    /// as a factor on the gun's vanilla constant (1800), so the two agree for any mass, calibre and speed.
    /// </summary>
    internal static class KineticRule
    {
        internal const float VanillaConstant = 1800f, BaseSpeed = 1900f;
        private const float Exp = 1.43f;

        /// <summary>The type's de Marre K: 0.9 uncapped, 1.0 capped, 0.15 an HE shell's body.</summary>
        internal static float K(int kind) => kind switch
        {
            AmmoKinds.AP or AmmoKinds.APHE => 0.9f,
            AmmoKinds.HE => 0.15f,
            _ => 1f,
        };

        /// <summary>Uses this rule (full-calibre kinetic shells, APCR and HE).</summary>
        internal static bool Applies(int kind) =>
            AmmoKinds.Base(kind) == AmmoKinds.AP && !AmmoKinds.IsRod(kind) || kind == AmmoKinds.APHE || kind == AmmoKinds.APCHE
            || kind == AmmoKinds.APCBCHE || kind == AmmoKinds.HE;

        /// <summary>War Thunder's penetrationByExplosiveMassModifier: penetration x this, by filler mass over shell mass.</summary>
        internal static float Efficiency(float fillerFraction)
        {
            ReadOnlySpan<float> x = stackalloc float[] { 0.0065f, 0.016f, 0.02f, 0.03f, 0.04f };
            ReadOnlySpan<float> y = stackalloc float[] { 1f, 0.93f, 0.9f, 0.85f, 0.75f };
            if (!(fillerFraction > x[0])) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (fillerFraction <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (fillerFraction - x[i - 1]) / (x[i] - x[i - 1]);
            return y[^1];
        }

        /// <summary>Filler mass over shell mass for this type at this filler ratio (0 for inert shells).</summary>
        internal static float FillerFraction(int kind, float massKg, float calibreM, float ratio)
        {
            if (!ShellFiller.HasFiller(kind) || AmmoKinds.IsHeat(kind) || massKg <= 0f) return 0f;
            try
            {
                var w = AmmoKinds.WarheadOf(kind);
                return w?.FillerKg == null ? 0f : Math.Max(0f, w.FillerKg(massKg, calibreM) * ratio / massKg);
            }
            catch { return 0f; }
        }

        /// <summary>
        /// Penetrator constant over the vanilla constant for this round: shell mass (kg), calibre (mm), filler
        /// fraction, and for APCR its slot (core; null = the config core, sized from the shell mass).
        /// </summary>
        internal static float Scale(int kind, float dMm, float massKg, float fillerFraction, ShellSlotBlueprint slot = null)
        {
            dMm = Math.Max(1f, dMm); massKg = Math.Max(1e-4f, massKg);
            float d = dMm / 100f;
            if (kind == AmmoKinds.APCR) return ApcrScale(dMm, massKg, slot);
            float k = K(kind) * Efficiency(fillerFraction);
            if (kind == AmmoKinds.AP || kind == AmmoKinds.APC || kind == AmmoKinds.APCBC) k *= ApBuff.Multiplier;
            // C = 1900 K^(-1/1.43) m^(0.715 - 0.71)/1.43 d^(-(1.0725 - 1.07)/1.43)
            double c = BaseSpeed * Math.Pow(k, -1.0 / Exp) * Math.Pow(massKg, 0.005 / Exp) * Math.Pow(d, -0.0025 / Exp);
            return (float)(c / VanillaConstant);
        }

        /// <summary>
        /// APCR (War Thunder's rule): de Marre K 0.65 on the core's calibre, with an effective mass of the core plus a
        /// share of the body that grows with the core's share of the shell (fitted to the game's figures).
        /// </summary>
        private static float ApcrScale(float dMm, float massKg, ShellSlotBlueprint slot)
        {
            var core = ApcrSlot.Of(slot);
            return ApcrScale(dMm, massKg, core, slot != null ? ApcrSlot.CoreMassKg(slot) : massKg * core.CoreShare);
        }

        /// <summary>The APCR scale for a given core and its mass (the penetration simulator's threat).</summary>
        internal static float ApcrScale(float dMm, float massKg, Penetrator core, float coreKg)
        {
            dMm = Math.Max(1f, dMm); massKg = Math.Max(1e-4f, massKg);
            coreKg = Math.Clamp(coreKg, 1e-4f, massKg);
            float c = coreKg / massKg * 100f; // core share, %
            float kf = c < 30f ? 0.28f + 0.0075f * c : c < 40f ? 0.505f + 0.0245f * (c - 30f) : 0.75f;
            float meff = coreKg + kf * (massKg - coreKg);
            float dc = Math.Max(0.1f, dMm * Math.Clamp(core.CoreDiameter, 0.01f, 1f)) / 100f;
            double wt = 0.65 * Math.Pow(meff, 0.71) * Math.Pow(dc, -1.07); // pen / (100 (v/1900)^1.43)
            double cst = Math.Sqrt(massKg) * Math.Pow(dMm / 100f, -0.75) * BaseSpeed * Math.Pow(wt, -1.0 / Exp);
            return (float)(cst / VanillaConstant);
        }

        internal static ushort Constant(ushort vanilla, float scale) =>
            (ushort)Math.Clamp(Math.Round(Math.Max(1, (int)vanilla) * (double)scale), 1, ushort.MaxValue);

        /// <summary>Penetration factor of a constant scale (pen ~ C^-1.43).</summary>
        internal static float PenetrationFactor(float scale) => MathF.Pow(Math.Max(1e-4f, scale), -Exp);

        /// <summary>The scale for a shell on a slot as the editor shows it (its set length, filler and core).</summary>
        internal static float ScaleFor(int kind, ShellSlotBlueprint slot, float fillerRatio)
        {
            if (slot == null) return 1f;
            float m = slot.ProjectileMass * AmmoKinds.MassMultiplier(kind, slot);
            float cal = slot.Diameter / 1000f;
            // Filler at the set length: the default's x the length (ShellLength), as a share of the longer shell.
            float frac = 0f;
            if (ShellFiller.HasFiller(kind) && !AmmoKinds.IsHeat(kind))
            {
                float m0 = slot.ProjectileMass * AmmoKinds.MassMultiplier(kind);
                frac = FillerFraction(kind, m0, cal, fillerRatio) * m0 * ShellLength.Factor(slot, kind) / Math.Max(1e-4f, m);
            }
            return Scale(kind, slot.Diameter, m, frac, slot);
        }
    }
}
