using System;
using System.Collections.Generic;
using Sprocket.Vehicles.AmmunitionStorage;

namespace AmmoOverhaul
{
    /// <summary>
    /// Projectile length per shell slot and round type, as a ratio of the usual (vanilla) 3-calibre projectile,
    /// 0.5 to 1.5 (APDS / APFSDS have their own rod sizes). Length scales, in proportion:
    ///  - the projectile's mass (so its penetration, through the game's formula);
    ///  - its filler at 100% (the Filler slider is a ratio of that);
    ///  - the room it takes in a rack, and its drawn model along its axis.
    /// A heavier projectile leaves the gun slower for the same charge: v ~ 1 / sqrt(m + c/3) (Lagrange's
    /// approximation, c the charge mass).
    /// </summary>
    internal static class ShellLength
    {
        internal const float DefaultCal = 3f, MinRatio = 0.25f, MaxRatio = 3f; // wide enough for the presets (real rounds)

        internal static bool Applies(int kind) => !AmmoKinds.IsRod(kind);

        internal static float Clamp(float ratio) => Math.Clamp((float)Math.Round(ratio, 2), MinRatio, MaxRatio);

        /// <summary>
        /// The longest projectile of a type (calibres), as the longest real rounds of its kind run: the slider stops where the
        /// round reaches it. A spun full-bore shell is unstable past about 5.5 calibres; only fin-stabilised HEAT-FS goes longer.
        /// </summary>
        internal static float MaxCal(int kind) => kind switch
        {
            AmmoKinds.AP => 3.8f,        // BR-412: about 3.6
            AmmoKinds.APHE => 4.3f,
            AmmoKinds.APC => 3.5f,
            AmmoKinds.APCHE => 4.0f,
            AmmoKinds.APCR => 4.4f,      // M93 HVAP: about 4.3
            AmmoKinds.APCBC => 4.8f,     // M62: 4.7
            AmmoKinds.APCBCHE => 5.0f,
            AmmoKinds.HE => 5.5f,
            AmmoKinds.HEAT => 4.0f,      // Hl.Gr 38: about 3.7
            AmmoKinds.HEATFS => 7.0f,    // M830: about 6.5
            _ => 4.5f,
        };

        /// <summary>The largest length ratio of a round type.</summary>
        internal static float MaxOf(int kind) =>
            Math.Max(1f, Math.Min(MaxRatio, MathF.Floor(MaxCal(kind) / BaseCal(kind) * 100f + 0.001f) / 100f));

        internal static float Clamp(float ratio, int kind) => Math.Clamp((float)Math.Round(ratio, 2), MinRatio, MaxOf(kind));

        /// <summary>Length over the usual: the factor on mass and filler.</summary>
        internal static float Factor(ShellSlotBlueprint slot, int kind) => Applies(kind) ? Math.Min(RodData.Length(slot, kind), MaxOf(kind)) : 1f;

        /// <summary>Projectile length (calibres) of this round type on the slot.</summary>
        internal static float Cal(ShellSlotBlueprint slot, int kind) => BaseCal(kind) * Factor(slot, kind);

        /// <summary>
        /// The usual projectile length (calibres) of a type, as real rounds and its art run: HEAT-FS 6 for its tail boom and
        /// fins (M456A2 6.3, 3BK12 5.4), HE 4.5, a capped round longer than a plain shot. Mass, filler and velocity follow the ratio, not this length.
        /// </summary>
        internal static float BaseCal(int kind) => kind switch
        {
            AmmoKinds.AP => 3.1f,        // solid shot
            AmmoKinds.APHE => 3.8f,      // BR-350B: 4.0 with its fuze
            AmmoKinds.HE => 4.5f,        // M393: 4.6
            AmmoKinds.HEAT => 3.0f,      // M67: 2.8 without its fuze
            AmmoKinds.APC => 2.8f,
            AmmoKinds.APCHE => 3.3f,
            AmmoKinds.APCR => 3.2f,
            AmmoKinds.APCBC => 4.1f,     // M62: 4.7, PzGr 39: about 3.9
            AmmoKinds.APCBCHE => 4.3f,
            AmmoKinds.HEATFS => HeatFsCal,
            _ => DefaultCal,
        };
        internal const float HeatFsCal = 6f;

        /// <summary>Charge mass (kg) of the slot's case, as the loading model takes it (necked cases hold more).</summary>
        private static float ChargeKg(ShellSlotBlueprint slot)
        {
            float d = slot.Diameter / 1000f, len = slot.PropellantLength / 1000f;
            return MathF.PI * 0.25f * d * d * len * 1150f * NeckedCase.MassFactor(slot);
        }

        /// <summary>Muzzle velocity factor of the longer (heavier) projectile with the same charge.</summary>
        internal static float VelocityFactor(ShellSlotBlueprint slot, int kind)
        {
            float f = Factor(slot, kind);
            if (Math.Abs(f - 1f) < 1e-4f || slot == null) return 1f;
            try
            {
                float m = Math.Max(0.001f, slot.ProjectileMass * AmmoKinds.BaseMassMultiplier(kind, slot));
                float c3 = ChargeKg(slot) / 3f;
                return Math.Clamp(MathF.Sqrt((m + c3) / (m * f + c3)), 0.2f, 2f);
            }
            catch { return 1f; }
        }

        /// <summary>Kinetic penetration factor under the game's rule (pen ~ (sqrt(m) v)^1.43).</summary>
        internal static float PenetrationFactor(ShellSlotBlueprint slot, int kind) =>
            MathF.Pow(MathF.Sqrt(Factor(slot, kind)) * VelocityFactor(slot, kind), 1.43f);

        /// <summary>
        /// Filler ratio that makes the filler the default length's x f: the warheads take filler from the shell's
        /// mass on their own curves (HEAT from the calibre), so this is f over what that curve already gives.
        /// </summary>
        internal static float FillerRatio(int kind, float defaultMassKg, float f, float calibreM)
        {
            if (Math.Abs(f - 1f) < 1e-4f || !ShellFiller.HasFiller(kind)) return 1f;
            if (AmmoKinds.IsHeat(kind)) return f;
            try
            {
                var w = AmmoKinds.WarheadOf(kind);
                if (w?.FillerKg == null) return f;
                float a = w.FillerKg(defaultMassKg, calibreM), b = w.FillerKg(defaultMassKg * f, calibreM);
                return a > 0f && b > 0f ? f * a / b : f;
            }
            catch { return f; }
        }

        // ---- battle: registered types ---------------------------------------------------------------

        private sealed class TypeInfo { public float Mass = 1f, Velocity = 1f, Filler = 1f; }
        private static readonly Dictionary<int, TypeInfo> byType = new();
        private static readonly Dictionary<int, float> calByType = new();

        /// <summary>The projectile length (calibres) of a registered type; 3 if unknown.</summary>
        internal static float CalOfType(int typeId) => calByType.TryGetValue(typeId, out float c) ? c : DefaultCal;

        /// <summary>Mass factor for a type the game is registering (1 if the slot is unknown or the length default).</summary>
        internal static float FactorOfGuid(Il2CppSystem.Guid guid)
        {
            try
            {
                var slot = NeckedCase.SlotOfGuid(guid);
                int kind = AmmoKinds.OfGuid(guid);
                return slot == null || !Applies(kind) ? 1f : AmmoKinds.MassMultiplier(kind, slot) / Math.Max(1e-4f, AmmoKinds.MassMultiplier(kind));
            }
            catch { return 1f; }
        }

        /// <summary>The game registered this type: remember its length's velocity and filler factors.</summary>
        internal static void NoteType(int typeId, Il2CppSystem.Guid guid)
        {
            try
            {
                calByType.Remove(typeId);
                byType.Remove(typeId);
                var slot = NeckedCase.SlotOfGuid(guid);
                int kind = AmmoKinds.OfGuid(guid);
                if (slot != null && !AmmoKinds.IsRod(kind)) calByType[typeId] = Cal(slot, kind);
                if (slot == null || !Applies(kind)) return;
                // The slot's own figures over the config's (length; APCR also its core).
                float f = Factor(slot, kind);
                float mass = AmmoKinds.MassMultiplier(kind, slot) / Math.Max(1e-4f, AmmoKinds.MassMultiplier(kind));
                float velocity = AmmoKinds.VelocityMultiplier(kind, slot) / Math.Max(1e-4f, AmmoKinds.VelocityMultiplier(kind));
                if (Math.Abs(mass - 1f) < 1e-4f && Math.Abs(velocity - 1f) < 1e-4f && Math.Abs(f - 1f) < 1e-4f) return;
                float m0 = slot.ProjectileMass * AmmoKinds.BaseMassMultiplier(kind, slot);
                var info = new TypeInfo { Mass = mass, Velocity = velocity, Filler = FillerRatio(kind, m0, f, slot.Diameter / 1000f) };
                byType[typeId] = info;
                Plugin.Verb($"{AmmoKinds.Label(kind)} of the {slot.Diameter} mm shell: projectile {Factor(slot, kind) * 100f:0}% ({Cal(slot, kind):0.00} cal), mass x{info.Mass:0.###}, " +
                            $"muzzle velocity x{info.Velocity:0.###}, filler ratio x{info.Filler:0.###}.");
            }
            catch (Exception e) { Plugin.Verb($"Shell length type note failed: {e.Message}"); }
        }

        internal static float MassOfType(int typeId) => byType.TryGetValue(typeId, out var i) ? i.Mass : 1f;
        internal static float VelocityOfType(int typeId) => byType.TryGetValue(typeId, out var i) ? i.Velocity : 1f;
        internal static float FillerOfType(int typeId) => byType.TryGetValue(typeId, out var i) ? i.Filler : 1f;
    }
}
