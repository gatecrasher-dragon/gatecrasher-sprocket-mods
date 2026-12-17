using System;
using HarmonyLib;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// The armour overlay's effective thickness follows the selected shell type.
    ///
    /// CompoundStructure.Sample fills SampleHit (Thickness = raw, LOSThickness, EffectiveThickness,
    /// SurfaceIncidenceAngle in degrees) with the game's fixed slope rule (decoded 2026-12-14):
    ///   B = line-of-sight thickness x material RHA factor
    ///   A = B / (cos^1.33 / cos)
    ///   effective = Lerp(A, B, overmatch)   (overmatch = ComputeOvermatchFactor(mass, speed, calibre, raw, angle);
    ///                                         above 1 the sample is flagged Overmatch and effective = B)
    /// Every shell type is tested in the penetration step with its own exponent (SimRules), so the
    /// readout is recomputed with that exponent: B is recovered from the vanilla figure, then
    ///   effective = Lerp(B / cos^(e - 1), B, overmatch).
    /// Applies while a simulation context is set (the overlay's update), never to other callers.
    /// </summary>
    [HarmonyPatch(typeof(CompoundStructure), nameof(CompoundStructure.Sample))]
    internal static class EffectiveArmourPatch
    {
        private const float Vanilla = 1.33f;
        private static int logged;

        private static void Postfix(bool __result, ref SampleSettings settings, ref SampleHit hit)
        {
            if (!__result) return;
            try
            {
                int kind = SimRules.Kind;
                if (kind < 0) return;
                float angle = hit.SurfaceIncidenceAngle;
                // War Thunder's table for this plate (it carries the calibre / thickness effect: no overmatch blend).
                var table = SimRules.SlopeTablesInstalled ? SimRules.SlopeTable(kind) : null;
                float e = table != null ? SimRules.TableExponent(table, angle, settings.Diameter / Math.Max(1e-6f, hit.Thickness))
                                        : SimRules.SlopeExponent(kind);
                if (float.IsNaN(e) || (table == null && Math.Abs(e - Vanilla) < 1e-4f)) return;
                if (table == null && (hit.Flags & SampleFlags.Overmatch) != 0) return; // full overmatch: line of sight only
                float cos = Mathf.Cos(angle * Mathf.Deg2Rad);
                if (cos < 1e-4f || hit.EffectiveThickness <= 0f) return;

                float om = DamageModelRules.ComputeOvermatchFactor(settings.Mass, settings.Speed, settings.Diameter, hit.Thickness, angle);
                om = (hit.Flags & SampleFlags.Overmatch) != 0 ? 1f : Mathf.Clamp01(om);
                // vanilla: E = B x ((1 - om) x cos^(1 - 1.33) + om)
                float vanillaScale = (1f - om) * MathF.Pow(cos, 1f - Vanilla) + om;
                float b = hit.EffectiveThickness / vanillaScale;
                float before = hit.EffectiveThickness;
                if (table != null) om = 0f;
                hit = new SampleHit(hit.Thickness, hit.LOSThickness, b * ((1f - om) * MathF.Pow(cos, 1f - e) + om), angle, hit.Flags);
                if (logged < 3 && angle > 20f)
                {
                    logged++;
                    Plugin.Verb($"Effective armour ({AmmoKinds.Label(SimRules.Kind)}, slope factor {e:0.##}): " +
                                $"{hit.LOSThickness * 1000f:0.#} mm line of sight at {angle:0.#} deg -> {before * 1000f:0.#} mm vanilla, {hit.EffectiveThickness * 1000f:0.#} mm.");
                }
            }
            catch (Exception ex)
            {
                if (logged++ < 3) Plugin.Logger.LogWarning($"Effective armour readout failed: {ex.Message}");
            }
        }
    }
}
