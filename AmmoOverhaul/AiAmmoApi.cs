using System;
using System.Collections.Generic;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Public entry points for other mods (the AI Overhaul calls these by reflection, so the two mods
    /// work with or without each other). All methods are safe to call with null or dead objects.
    /// </summary>
    public static class AiAmmoApi
    {
        /// <summary>Bumped when a method is added or changes meaning.</summary>
        public const int ApiVersion = 4; // 2: PenetrationAt; 3: SwitchSeconds, MagazineRounds; 4: GuidedMissilesInFlight, missile PenetrationAt

        /// <summary>The loader of a weapon (the weapon's GameObject or one of its parents), or null.</summary>
        public static LoadTask TaskForWeapon(GameObject weapon)
        {
            try
            {
                var t = weapon != null ? weapon.transform : null;
                for (int depth = 0; t != null && depth < 4; depth++, t = t.parent)
                    if (Restock.TaskByWeapon.TryGetValue(t.gameObject.GetInstanceID(), out var task) && task != null && !task.WasCollected)
                        return task;
            }
            catch { }
            return null;
        }

        /// <summary>Ammo types this loader can still load, alphabetical.</summary>
        public static string[] AvailableTypes(LoadTask task)
        {
            try { if (task != null) return new List<string>(AmmoSelect.Stock(task).Keys).ToArray(); }
            catch { }
            return Array.Empty<string>();
        }

        /// <summary>Rounds left of one type for this loader.</summary>
        public static int Count(LoadTask task, string label)
        {
            try { if (task != null && AmmoSelect.Stock(task).TryGetValue(label, out int n)) return n; }
            catch { }
            return 0;
        }

        /// <summary>Type of the round in (or being loaded into) the breech, or null.</summary>
        public static string LoadedType(LoadTask task)
        {
            try
            {
                var b = task?.rack?.TryCast<AmmoRackBehaviour>();
                return b != null ? AmmoSelect.LabelOf(b) : null;
            }
            catch { return null; }
        }

        /// <summary>Type this loader will fetch next.</summary>
        public static string WantedType(LoadTask task)
        {
            try { return task != null ? AmmoSelect.Want(task) : null; } catch { return null; }
        }

        /// <summary>
        /// Relative armour penetration of a type: higher penetrates more, unknown 0. Only the order matters.
        /// APCR has the most raw penetration. A capped type ranks above its uncapped one, because a shot that
        /// keeps failing to get through usually hit sloped armour.
        /// </summary>
        public static int PenetrationRank(string label) => label switch
        {
            "APFSDS" => 12,
            "APDS" => 11,
            "APCR" => 10,
            "HEAT-FS" => 9,
            "HEAT" => 8,
            "APCBC" => 7,
            "APC" => 6,
            "AP" => 5,
            "APCBC-HE" => 4,
            "APC-HE" => 3,
            "APHE" => 2,
            "HE" => 1,
            _ => 0,
        };

        /// <summary>Guided missiles (not rockets) this weapon has in the air: while any fly, its gunner must keep aiming at their target.</summary>
        public static int GuidedMissilesInFlight(GameObject weapon)
        {
            try { return LauncherFlight.GuidedInFlight(FindCannon(weapon)); } catch { return 0; }
        }

        private static Cannon FindCannon(GameObject weapon)
        {
            if (weapon == null) return null;
            Cannon cannon = null;
            var t = weapon.transform;
            for (int depth = 0; t != null && depth < 4 && cannon == null; depth++, t = t.parent)
                cannon = t.GetComponent<Cannon>();
            return cannon ?? weapon.GetComponentInChildren<Cannon>();
        }

        /// <summary>
        /// A Launcher round's armour reach (mm, line of sight): the missile's own jet (both tandem jets
        /// when its racks hold tandem rounds), HE overpressure for HE; 0 beyond a guided missile's range.
        /// </summary>
        private static float MissilePenetration(GameObject weapon, Cannon cannon, int kind, float distance)
        {
            var s = LauncherRuntime.SettingsOf(cannon);
            float calibre = LauncherRuntime.CalibreOf(cannon);
            if (s.Guidance != Guidance.Rocket)
            {
                var spec = MissileSpec.For(s, calibre);
                if (spec.StatedRange > 0f && distance > spec.StatedRange) return 0f;
            }
            var m = new MissileWarhead { Guidance = s.Guidance, Calibre = calibre, FillerSlider = 1f };
            if (kind == AmmoKinds.HE)
                return HeConfig.OverpressureMm(m.HeFillerKg) * MissileWarheadConfig.HeOverpressure.Value;
            if (s.Guidance != Guidance.Rocket)
            {
                var task = TaskForWeapon(weapon);
                if (task != null)
                    foreach (var r in Restock.RacksOf(task))
                    {
                        try { if (r.Behaviour.AmountStored > 0 && LauncherWarheads.IsTandemTypeId(r.Behaviour.StoredTypeID.Value)) return m.PrecursorMm + m.MainMm; }
                        catch { }
                    }
            }
            return m.JetMm;
        }

        /// <summary>Impact angle the AI compares types at: most hits land at some angle, and slope rules differ by type.</summary>
        internal const float CompareAngleDeg = 30f;

        /// <summary>
        /// Line-of-sight armour (mm) this weapon's ammo type gets through at this distance, against a plate
        /// struck at 30 deg: the type's own muzzle velocity, mass and drag, penetrator and slope rule. HEAT's
        /// jet does not depend on distance. -1 when it cannot be worked out.
        /// </summary>
        public static float PenetrationAt(GameObject weapon, string label, float distance)
        {
            try
            {
                int kind = Array.IndexOf(AmmoKinds.Labels, label);
                if (kind < 0 || weapon == null) return -1f;
                var cannon = FindCannon(weapon);
                if (cannon == null) return -1f;
                if (Launchers.Is(cannon)) return MissilePenetration(weapon, cannon, kind, distance);

                var slot = cannon.ShellBlueprint;
                var entry = AmmoKinds.Entry(slot, kind);
                var def = GunSight.Definition(entry);
                if (def == null) return -1f;

                float pen;
                if (AmmoKinds.IsHeat(kind)) pen = HeatSlot.PenetrationMm(slot, kind, def.Diameter);
                else
                {
                    float v0 = 0f;
                    try { v0 = cannon.muzzleVelocity; } catch { }
                    if (v0 <= 1f) try { v0 = cannon.Blueprint.MuzzleVelocity; } catch { }
                    if (v0 <= 1f) return -1f;
                    RodShells.ById.TryGetValue(def.ID.Value, out var rodType);
                    v0 *= rodType != null ? rodType.Spec.VelocityMultiplier(rodType.ApMassKg) : AmmoKinds.VelocityMultiplier(kind);
                    try { v0 *= NeckedCase.VelocityFactorFor(slot, cannon.Blueprint, kind); } catch { }

                    ushort vanilla = 1800;
                    var ap = AmmoKinds.Entry(slot, AmmoKinds.AP);
                    if (ap != null)
                        foreach (var d in ap.functionDefinitions)
                        {
                            var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                            if (apDef != null) { vanilla = apDef.PenetratorConstant; break; }
                        }
                    float speed = GunSight.SpeedAt(v0, def, Math.Max(0f, distance));
                    pen = rodType != null ? rodType.Spec.PenetrationMm(speed)
                        : kind == AmmoKinds.HE ? HeConfig.PenetrationMm(def.Mass, def.Diameter, speed)
                        : PenetrationUtils.ComputePenetration(def.Diameter * 1000f, def.Mass, speed,
                            AmmoKinds.OwnConstant(kind, vanilla, def.Diameter * 1000f, def.Mass,
                                KineticRule.FillerFraction(kind, def.Mass, def.Diameter, ShellFiller.Shown(kind)), slot));
                }

                // Thickest plate = pen * cos^exponent, so the line-of-sight armour it gets through is pen * cos^(exponent - 1).
                float cos = MathF.Cos(CompareAngleDeg * MathF.PI / 180f);
                if (SimRules.SlopeTable(kind) != null)
                {
                    float cal = def.Diameter * 1000f;
                    return Math.Max(0f, SimRules.TablePlateMm(kind, pen, CompareAngleDeg, cal) / Math.Max(0.02f, cos));
                }
                float exponent = SimRules.SlopeExponent(kind, AmmoKinds.IsRod(kind) ? RodData.Spec(slot, kind) : null);
                if (float.IsNaN(exponent)) exponent = 1.33f;
                return Math.Max(0f, pen * MathF.Pow(cos, exponent - 1f));
            }
            catch (Exception e)
            {
                Plugin.Verb($"AI penetration estimate failed for {label}: {e.Message}");
                return -1f;
            }
        }

        /// <summary>
        /// Makes an AI loader prefer one type while it has rounds of it (null goes back to the
        /// configured AI priorities). A load of another type in progress starts over; a round already
        /// in the breech is still fired. Ignored for the player's cannons.
        /// </summary>
        public static void SetPreferredType(LoadTask task, string label)
        {
            try { if (task != null) AmmoSelect.SetAiOverride(task, label); }
            catch (Exception e) { Plugin.Logger.LogWarning($"AI ammo preference failed: {e.Message}"); }
        }

        /// <summary>
        /// Seconds this loader needs to change to a type before the gun fires again, on top of nothing else:
        /// an autocannon must change its whole magazine (0 when that type is mounted, -1 when no spare of it
        /// is left). 0 for other cannons, whose next round simply comes from another rack.
        /// </summary>
        public static float SwitchSeconds(LoadTask task, string label)
        {
            try { return AutocannonFeed.SwitchSeconds(task, label); } catch { return 0f; }
        }

        /// <summary>Rounds ready to fire without a loader trip (mounted magazine and chamber), or -1 when the gun is not an autocannon.</summary>
        public static int MagazineRounds(LoadTask task)
        {
            try { return AutocannonFeed.MagazineRounds(task); } catch { return -1; }
        }

        /// <summary>The preference set with SetPreferredType, or null.</summary>
        public static string PreferredType(LoadTask task)
        {
            try { return task != null ? AmmoSelect.AiOverride(task) : null; } catch { return null; }
        }
    }
}
