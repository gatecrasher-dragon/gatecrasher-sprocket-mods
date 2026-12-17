using System;

namespace AmmoOverhaul
{
    /// <summary>
    /// An armour material's resistance against each kind of threat. Plain rolled steel is 1 against
    /// everything; later materials (custom densities, composites) give their own multipliers per
    /// round type, and the penetration simulator's plate rating picks them up with no other change.
    /// </summary>
    internal interface IArmourMaterial
    {
        string Name { get; }
        /// <summary>Steel-equivalent mm per mm of this material against this threat.</summary>
        float Multiplier(Threat threat);
    }

    /// <summary>A plate's rating against one threat, in mm of steel the threat has to get through.</summary>
    internal struct PlateRating
    {
        public float NominalMm, AngleDeg, RatingMm;
        public bool Effective;
        public string Material;
    }

    internal static class ArmourRating
    {
        /// <summary>
        /// Rating (mm) of a plate of this thickness against a threat. Normal mode: the plate's own
        /// thickness. Effective mode: as struck along the threat's path, with that threat's slope rule
        /// (line of sight for HEAT jets, the game's / the type's slope exponent for kinetic rounds).
        /// Both are scaled by the material's multiplier for this threat.
        /// </summary>
        internal static PlateRating Rate(float nominalMm, float angleDeg, bool effective, Threat threat, IArmourMaterial material)
        {
            material ??= ArmourMaterials.Steel;
            float mm = Math.Max(0f, nominalMm);
            if (effective)
            {
                float cos = MathF.Cos(Math.Clamp(angleDeg, 0f, 89f) * MathF.PI / 180f);
                mm /= MathF.Pow(Math.Max(0.02f, cos), threat.SlopeExponent);
            }
            return new PlateRating
            {
                NominalMm = nominalMm,
                AngleDeg = angleDeg,
                Effective = effective,
                RatingMm = mm * Math.Max(0f, material.Multiplier(threat)),
                Material = material.Name,
            };
        }
    }
}
