using System;
using BepInEx.Configuration;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Kinetic and HE shell ricochet in battle, by War Thunder's ricochet tables (datamine ricochet.blkx):
    /// the chance by impact angle and calibre / plate thickness, per family (AP and APHE: ap; capped
    /// shells: apbc; APCR; APDS; APFSDS: apds_fs_long; HE). Before the game simulates the hit, the struck
    /// face is measured (HeatContact.Measure: angle, thickness, material); a ricochet bounces the round off
    /// the face and skips the game's simulation of the hit. Textolite, ceramics and quartz never ricochet.
    /// HEAT has its own rule (HeatHit), which matches War Thunder's heat / heat_fs tables.
    /// </summary>
    internal static class ShellRicochet
    {
        internal static ConfigEntry<float> Bounce;
        private static readonly System.Random rng = new();

        internal static void Bind(ConfigFile config)
        {
            Bounce = config.Bind("Ricochet", "Ricochet bounce", 0.3f,
                "Share of the speed into the plate a full-calibre or HE shell keeps on a ricochet (APDS / APFSDS: [APDS / APFSDS] Ricochet bounce).");
        }

        internal static WtTable Table(int kind) =>
            AmmoKinds.IsHeat(kind) ? null :
            kind == AmmoKinds.APFSDS ? WtTables.Ricochet_apds_fs_long :
            kind == AmmoKinds.APDS ? WtTables.Ricochet_apds :
            kind == AmmoKinds.APCR ? WtTables.Ricochet_apcr :
            kind == AmmoKinds.HE ? WtTables.Ricochet_he :
            AmmoKinds.IsCapped(kind) ? WtTables.Ricochet_apbc : WtTables.Ricochet_ap;

        /// <summary>Ricochet chance on a plate (angle from the normal, deg; calibre and plate thickness along its normal, m).</summary>
        internal static float Chance(int kind, float angleDeg, float calibreM, float plateM, ArmourDef material)
        {
            if (material != null && material.NoRicochet) return 0f;
            var table = Table(kind);
            if (table == null) return 0f;
            float dt = plateM > 1e-5f ? calibreM / plateM : 1f;
            return Math.Clamp(table.At(angleDeg, dt), 0f, 1f);
        }

        internal static bool Try(ArmourPiercingProjectileFunction function, ref ProjectileInstance projectile,
            ref ProjectileDamageModelHit hit, int kind, RodSpec rod, ShellRecord record)
        {
            if (Table(kind) == null) return false;
            int id = projectile.ID;
            Vector3 velocity = projectile.velocity;
            float speed = velocity.magnitude;
            if (speed < 1f) return false;
            Vector3 flight = velocity / speed;
            var structure = hit.ModelHit.Model;
            if (structure == null) return false;

            Vector3 point = default;
            try { point = hit.HitPoint; } catch { }
            if (!float.IsFinite(point.x) || point == Vector3.zero) { try { point = hit.Position; } catch { } }
            var plate = HeatContact.Measure(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), point - flight * 0.5f, flight);
            if (!plate.HasAngle) return false;

            float calibre = rod != null ? rod.DiameterM : projectile.def.Diameter;
            float thickness = plate.NormalThicknessM;
            float chance = Chance(kind, plate.AngleDeg, calibre, thickness, plate.Material);
            bool ricochet = chance > 0f && rng.NextDouble() < chance;
            string label = AmmoKinds.Label(kind);
            string mat = plate.Material?.Label ?? "armour";
            Plugin.Verb($"{label} hit (projectile {id}): {plate.AngleDeg:0.#} deg on {thickness * 1000f:0} mm {mat} " +
                        $"(D/T {(thickness > 0f ? calibre / thickness : 0f):0.##}), {chance * 100f:0}% ricochet chance: {(ricochet ? "ricocheted" : "bites")}.");
            if (!ricochet) return false;

            float bounce = rod != null ? RodConfig.RicochetBounce?.Value ?? 0.15f : Bounce?.Value ?? 0.3f;
            if (HeatHit.Ricochet(function, id, velocity, plate.Normal, plate.Found ? plate.Point : point, projectile.def, bounce, out var newPos, out var newVel))
            {
                // the game writes this copy back over its projectile list after the hit: without this the shell flies on
                // along its old line, through the plate it bounced off
                projectile.position = newPos;
                projectile.velocity = newVel;
            }
            if (record != null)
            {
                record.Result = $"{label} ricochet";
                record.Aphe = $"{label} ricocheted at {plate.AngleDeg:0.#} deg off {thickness * 1000f:0} mm {mat} ({chance * 100f:0}% chance)";
            }
            return true;
        }
    }
}
