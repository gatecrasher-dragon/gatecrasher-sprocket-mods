using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// HEAT balancing, [HEAT] in the config. Filler and chemical (jet) penetration grow with calibre
    /// as power laws fitted to three reference shells:
    ///    75 mm:  875 g filler,  80 mm jet penetration;
    ///   105 mm: 1.6 kg filler, 160 mm;
    ///   152 mm: 3.73 kg filler, 380 mm.
    /// </summary>
    internal static class HeatConfig
    {
        internal static ConfigEntry<float> MassMultiplier, VelocityExponent, KineticPenetrationMm;
        internal static ConfigEntry<float> FillerCoefficient, FillerExponent;
        internal static ConfigEntry<float> PenetrationCalibres, FalloffPerMetre;
        internal static ConfigEntry<float> NoRicochetBelowDeg, AlwaysRicochetFromDeg, RicochetRestitution;
        internal static ConfigEntry<int> JetFragmentCount;
        internal static ConfigEntry<float> JetConeDeg, JetMassShare, JetSpeed, JetModuleDamageMultiplier;
        internal static ConfigEntry<float> PowerPerGram, OverpressureCoefficient, OverpressureExponent, BlastRadiusCoefficient;

        internal static void Bind(ConfigFile config)
        {
            const string s = "HEAT";
            MassMultiplier = config.Bind(s, "Projectile mass multiplier", 0.62f,
                "HEAT projectile mass = the cannon's AP projectile mass x this. The muzzle velocity follows it " +
                "(see Muzzle velocity mass exponent). Filler and jet penetration come from the calibre, not the mass. " +
                "Applies to newly started battles.");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 0.5f, ApheConfig.VelocityExponentNote);
            if (ApheConfig.MigrateV7 && Math.Abs(MassMultiplier.Value - 1f) < 1e-4f)
            {
                MassMultiplier.Value = 0.6f;
                Plugin.Logger.LogInfo("Config migrated to v7: HEAT projectile mass x0.6.");
            }
            KineticPenetrationMm = config.Bind(s, "Kinetic penetration (mm)", 1f,
                "Armour the shell body itself penetrates. The shell bursts on the first plate it strikes either way.");
            FillerCoefficient = config.Bind(s, "Filler coefficient", 1.18242e-4f,
                "Explosive filler (kg) = coefficient x (calibre mm ^ exponent). Defaults: 75 mm -> 849 g, " +
                "105 mm -> 1.70 kg, 152 mm -> 3.63 kg, 170 mm -> 4.57 kg.");
            FillerExponent = config.Bind(s, "Filler exponent", 2.05649f, "See Filler coefficient.");
            ApheConfig.RemoveOrphan(config, s, "Chemical penetration coefficient");
            ApheConfig.RemoveOrphan(config, s, "Chemical penetration exponent");
            PenetrationCalibres = config.Bind(s, "Penetration (calibres)", 1.2f,
                "Default jet penetration at the plate = calibre x this x cube root of the filler ratio; each cannon sets its own with Jet (cal).");
            FalloffPerMetre = config.Bind(s, "Jet penetration falloff per metre", 1.5f,
                "Jet penetration is divided by this for every metre the jet travels from the burst, through air or armour " +
                "(1.5: 67% at 1 m, 44% at 2 m, 30% at 3 m). 1 = no falloff.");
            NoRicochetBelowDeg = config.Bind(s, "Ricochet chance 0% at or below (deg)", 62f,
                "Impact angle from the plate's normal (0 = square-on) up to which the shell never ricochets.");
            AlwaysRicochetFromDeg = config.Bind(s, "Ricochet chance 100% at or above (deg)", 73f,
                "Impact angle from which the shell always ricochets without bursting. In between, the chance rises linearly.");
            RicochetRestitution = config.Bind(s, "Ricochet bounce", 0.2f,
                "A ricocheting shell keeps its speed along the plate and bounces off with this fraction of its speed into it.");
            JetFragmentCount = config.Bind(s, "Jet fragment count", 6, "Fragments the shaped-charge jet is simulated as.");
            JetConeDeg = config.Bind(s, "Jet cone angle (deg)", 7f,
                "Full angle of the narrow cone the jet fragments fly in, centred on the shell's flight path.");
            JetMassShare = config.Bind(s, "Jet mass, share of filler", 0.15f,
                "Total mass of the jet fragments as a share of the filler mass (the liner), split evenly between them.");
            JetSpeed = config.Bind(s, "Jet fragment speed (m/s)", 2500f,
                "Speed of the jet fragments. Their penetration is set by the chemical penetration, whatever the speed.");
            JetModuleDamageMultiplier = config.Bind(s, "Jet module damage multiplier", 1.0f,
                "Scales the damage HEAT jet fragments deal to modules and crew they hit (1 = the game's own fragment damage). " +
                "Does not change their penetration or the blast.");
            PowerPerGram = config.Bind(s, "Blast power per gram of filler", 50f,
                "Explosive power = filler grams x this, applied at the plate's outer face (HE blast rules).");
            OverpressureCoefficient = config.Bind(s, "Overpressure coefficient", 0.177358f,
                "Overpressure (thickest armour, effective mm, the blast damages through) = coefficient x " +
                "(filler grams ^ exponent). Same defaults as HE.");
            OverpressureExponent = config.Bind(s, "Overpressure exponent", 0.648876f, "See Overpressure coefficient.");
            BlastRadiusCoefficient = config.Bind(s, "Blast radius coefficient", 3f,
                "Furthest the blast reaches (m) = coefficient x cube root of filler kg. Never more than the vanilla sqrt(power / 10).");
        }

        internal static float FillerKg(float calibreM)
        {
            float mm = calibreM * 1000f;
            return mm <= 0f ? 0f : Math.Max(0f, FillerCoefficient.Value) * MathF.Pow(mm, FillerExponent.Value);
        }

        /// <summary>
        /// Jet penetration at the plate: the calibre curve x cube root of the filler ratio (as missiles),
        /// so the default 100% filler gives exactly the calibre curve and 90-110% gives about -3.5% to +3.2%.
        /// </summary>
        internal static float ChemicalPenetrationMm(float calibreM, float fillerRatio = 1f, float jetCal = 0f)
        {
            float mm = calibreM * 1000f;
            float cal = jetCal > 0f ? jetCal : PenetrationCalibres?.Value ?? 1.2f;
            return mm <= 0f ? 0f : Math.Max(0f, cal) * mm * MathF.Cbrt(Math.Max(0.01f, fillerRatio));
        }

        /// <summary>Jet penetration left after travelling this far from the burst.</summary>
        internal static float Falloff(float metres) =>
            MathF.Pow(Math.Max(1f, FalloffPerMetre.Value), -Math.Max(0f, metres));

        internal static float OverpressureMm(float fillerKg)
        {
            float grams = Math.Max(0f, fillerKg * 1000f);
            return grams <= 0f ? 0f : Math.Max(0f, OverpressureCoefficient.Value) * MathF.Pow(grams, OverpressureExponent.Value);
        }

        internal static float BlastRadiusM(float fillerKg) =>
            Math.Max(0f, BlastRadiusCoefficient.Value) * MathF.Cbrt(Math.Max(0f, fillerKg));

        /// <summary>Chance (0..1) that a hit at this angle from the plate normal ricochets.</summary>
        internal static float RicochetChance(float angleDeg)
        {
            float lo = NoRicochetBelowDeg.Value, hi = AlwaysRicochetFromDeg.Value;
            if (angleDeg <= lo) return 0f;
            if (angleDeg >= hi || hi <= lo) return 1f;
            return (angleDeg - lo) / (hi - lo);
        }
    }

    /// <summary>
    /// The HEAT entry of each shell slot, next to AP, APHE and HE. Its GUID is derived from the AP
    /// entry's, so saved racks keep pointing at it. Like HE it stores an AP + HE function list; the
    /// GUID is what marks it as HEAT.
    /// </summary>
    internal static class HeatShells
    {
        private static readonly HashSet<string> heatGuids = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, ApheShells.ApheType> TypesById = new();

        internal static bool IsHeatGuid(string guid) => guid != null && heatGuids.Contains(guid);

        internal static bool IsHeatGuid(Il2CppSystem.Guid guid)
        {
            try { return IsHeatGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsHeatTypeId(int id) => TypesById.ContainsKey(id);

        internal static string DeriveGuid(string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes("AmmoOverhaul.HEAT:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds the HEAT entry to the shell slot if it has none (called from EnsureAphe).</summary>
        internal static void EnsureHeat(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string guid = DeriveGuid(list[0].ProjectileTypeGuid.ToString());
                heatGuids.Add(guid);
                foreach (var e in list)
                    if (e != null && string.Equals(e.ProjectileTypeGuid.ToString(), guid, StringComparison.OrdinalIgnoreCase))
                        return;

                ushort penetratorConstant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { penetratorConstant = apDef.PenetratorConstant; break; }
                }
                var defs = ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(penetratorConstant, 0f, 0f, slot.PropellantLength);
                var heat = new ShellBlueprint(Il2CppSystem.Guid.Parse(guid), defs);
                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + 1);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                grown[list.Length] = heat;
                slot.generatedProjectileBlueprint = grown;
                Plugin.Verb($"Added HEAT shell {guid} to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not add HEAT to shell slot: {e}");
            }
        }
    }

    /// <summary>The shaped-charge jet: a narrow cone of heavy, fast fragments with a distance falloff.</summary>
    internal static class HeatJet
    {
        private const float Steel = 7850f;

        internal struct Jet
        {
            public List<PenetratorInfo> Fragments;
            public float FillerKg, PenetrationMm, FragmentMassKg;
        }

        /// <summary>Jet fragments from a burst at point, flying along dir, for a shell of this calibre.</summary>
        internal static Jet Make(Vector3 point, Vector3 dir, float calibreM, System.Random rng, float fillerRatio = 1f, bool finStabilised = false,
            float jetCal = 0f, float jetFillerRatio = -1f)
        {
            var jet = new Jet { Fragments = new List<PenetratorInfo>() };
            jet.FillerKg = HeatConfig.FillerKg(calibreM) * fillerRatio;
            // The jet follows the filler setting but not the projectile's length (jetFillerRatio); the blast follows both.
            float jr = jetFillerRatio > 0f ? jetFillerRatio : fillerRatio;
            jet.PenetrationMm = finStabilised ? RodConfig.HeatFsPenetrationMm(calibreM, jr, jetCal) : HeatConfig.ChemicalPenetrationMm(calibreM, jr, jetCal);
            int count = Math.Clamp(HeatConfig.JetFragmentCount.Value, 0, 100);
            if (count == 0 || jet.PenetrationMm <= 0f || dir.sqrMagnitude < 1e-8f) return jet;

            float mass = Math.Max(0.001f, jet.FillerKg * Math.Max(0f, HeatConfig.JetMassShare.Value) / count);
            jet.FragmentMassKg = mass;
            float speed = Math.Max(10f, HeatConfig.JetSpeed.Value);
            float diameter = HeConfig.FragmentDiameterM(mass);
            ushort constant = HeConfig.ConstantForTarget(diameter, mass, speed, 1000, jet.PenetrationMm);

            dir = dir.normalized;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 up = Vector3.Cross(dir, side);
            float half = Math.Clamp(HeatConfig.JetConeDeg.Value, 0f, 90f) * 0.5f * Mathf.Deg2Rad;
            float cosHalf = MathF.Cos(half);
            for (int i = 0; i < count; i++)
            {
                // Uniform direction within the cone (spherical cap).
                float cos = 1f - (float)rng.NextDouble() * (1f - cosHalf);
                float sin = MathF.Sqrt(Math.Max(0f, 1f - cos * cos));
                float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                var d = dir * cos + (side * MathF.Cos(a) + up * MathF.Sin(a)) * sin;
                jet.Fragments.Add(new PenetratorInfo(mass, diameter, Steel, 0f, constant, point, d * speed));
            }
            return jet;
        }

        /// <summary>
        /// Traces a jet fragment with the distance falloff. Penetration divides by FalloffPerMetre for
        /// every metre from the burst to where the jet ends (the far side of the last material it goes
        /// through). The jet is traced at full strength, then again with the falloff for the length the
        /// first trace reached, then once more at the average of the two lengths. Penetration goes as
        /// speed^1.43, so the falloff is applied as speed x falloff^(1/1.43).
        /// </summary>
        internal static IPenetrationSimulation Trace(Func<PenetratorInfo, IPenetrationSimulation> penetrate, PenetratorInfo info, out float reachM)
        {
            reachM = 0f;
            penetrate = SimRules.As(SimRole.HeatJet, penetrate); // jet: line-of-sight armour, special-armour rules
            var sim = penetrate(info);
            if (sim == null || !sim.Hit || HeatConfig.FalloffPerMetre.Value <= 1f) return sim;
            if (SimRules.Installed)
            {
                // The falloff is applied step by step inside the simulation (SimRules), by each step's
                // distance from the burst: one trace is the whole jet.
                reachM = Reach(sim, info.Position);
                return sim;
            }
            // Fallback without the simulation hook: the whole jet weakened for the length it reaches.
            float s1 = Reach(sim, info.Position);
            if (s1 <= 0.001f) return sim;
            var sim2 = penetrate(Scaled(info, s1));
            if (sim2 == null) { reachM = s1; return sim; }
            float s2 = sim2.Hit ? Reach(sim2, info.Position) : s1;
            reachM = s1;
            if (Math.Abs(s2 - s1) < 0.05f) return sim2;
            float mid = (s1 + s2) * 0.5f;
            var sim3 = penetrate(Scaled(info, mid));
            reachM = mid;
            return sim3 ?? sim2;
        }

        private static PenetratorInfo Scaled(PenetratorInfo info, float metres)
        {
            float k = MathF.Pow(HeatConfig.Falloff(metres), 1f / 1.43f);
            return new PenetratorInfo(info.Mass, info.Diameter, info.Density, info.MaxNormalizationAngle,
                info.PenetratorConstant, info.Position, info.Velocity * k);
        }

        /// <summary>Distance from the burst to the far end of the last material the jet passed through.</summary>
        private static float Reach(IPenetrationSimulation sim, Vector3 origin)
        {
            float best = 0f;
            int n = sim.FragmentCount;
            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                var flags = f.Flags;
                if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;
                if ((flags & PenetrationFragmentFlag.InMaterial) == 0) continue;
                float t = f.TravelDistance;
                if (!float.IsFinite(t)) continue;
                var end = sim.SimToWorldSpacePoint(f.SpawnPoint + f.Direction * t);
                float d = Vector3.Distance(origin, end);
                if (float.IsFinite(d) && d > best) best = d;
            }
            return best;
        }

        /// <summary>Angle (deg) between the flight direction and the plate normal: 0 = square-on.</summary>
        internal static float ImpactAngle(Vector3 velocity, Vector3 normal)
        {
            if (velocity.sqrMagnitude < 1e-8f || normal.sqrMagnitude < 1e-8f) return 0f;
            float cos = Math.Abs(Vector3.Dot(velocity.normalized, normal.normalized));
            return MathF.Acos(Math.Clamp(cos, 0f, 1f)) * Mathf.Rad2Deg;
        }
    }

    /// <summary>Where a shell's path first meets material, read from a penetration simulation.</summary>
    internal static class HeatContact
    {
        internal struct Surface
        {
            public bool Found;
            public Vector3 Point, Normal;
            /// <summary>Index into Path(sim) of the segment that starts at the surface.</summary>
            public int Segment;
            /// <summary>Impact angle from the plate normal (deg), set only by Measure (world space).</summary>
            public bool HasAngle;
            public float AngleDeg;
            public string Debug;
            /// <summary>Line-of-sight thickness of the first plate along the probe (m; 0 = unknown). Set by Probe / Measure.</summary>
            public float LosM;
            /// <summary>The first plate's armour material (null = not one of the catalogue's).</summary>
            public ArmourDef Material;
            /// <summary>Plate thickness along its normal (m; 0 = unknown).</summary>
            public float NormalThicknessM => LosM > 0f && HasAngle ? LosM * MathF.Cos(AngleDeg * MathF.PI / 180f) : 0f;
        }

        /// <summary>
        /// The first armour surface along a straight line: fires an unstoppable, non-turning probe from
        /// start along dir through the structure and reads where it first enters material. Unlike the
        /// shell's own 1 mm hit (which may deflect before entering anything), this always finds the face.
        /// </summary>
        /// <remarks>
        /// The shell flies a ballistic arc, so the probe is not aimed along the barrel: it starts just in
        /// front of the face (0.5 m) along the shell's velocity at impact, the arc's tangent there. Over
        /// that distance the arc departs from the line by a few thousandths of a millimetre.
        /// </remarks>
        internal static Surface Probe(Func<PenetratorInfo, IPenetrationSimulation> penetrate, Vector3 start, Vector3 dir)
        {
            var result = new Surface { Segment = -1 };
            if (penetrate == null || dir.sqrMagnitude < 1e-8f) return result;
            penetrate = SimRules.As(SimRole.Probe, penetrate);
            try
            {
                var probe = new PenetratorInfo(1000f, 0.01f, 7850f, 0f, 1, start, dir.normalized * 3000f);
                var sim = penetrate(probe);
                if (sim == null || !sim.Hit) return result;
                result = Find(sim);
                if (result.Found)
                {
                    // The probe goes through everything: the segment after the entry starts at the plate's far face.
                    var path = Path(sim);
                    int s = result.Segment;
                    if (s >= 0 && s + 1 < path.Count)
                    {
                        var entry = SimInterop.GetFragment(sim, path[s]);
                        var exit = SimInterop.GetFragment(sim, path[s + 1]);
                        if (exit != null) result.LosM = Vector3.Distance(result.Point, sim.SimToWorldSpacePoint(exit.SpawnPoint));
                        if (entry != null) result.Material = SimRules.MaterialOf(sim, entry.MaterialIndex);
                    }
                    result.Segment = -1; // a probe segment, not one of the shell's own path
                }
            }
            catch (Exception e) { Plugin.Verb($"HEAT surface probe failed: {e.Message}"); }
            return result;
        }

        /// <summary>
        /// Measures the struck plate itself: three parallel straight probes, a few millimetres apart,
        /// along the shell's velocity at impact (the tangent of its arc there). Their three entry points
        /// lie on the plate's face, so the face normal is the normal of the triangle they form, in world
        /// space, independent of the game's per-fragment HitNormal (which is not a unit face normal).
        /// The impact angle is between that normal and the same flight direction, both in world space.
        /// </summary>
        internal static Surface Measure(Func<PenetratorInfo, IPenetrationSimulation> penetrate, Vector3 start, Vector3 dir)
        {
            var result = new Surface { Segment = -1 };
            if (penetrate == null || dir.sqrMagnitude < 1e-8f) return result;
            penetrate = SimRules.As(SimRole.Probe, penetrate);
            dir = dir.normalized;
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(dir, u).normalized;

            var centre = Probe(penetrate, start, dir);
            if (!centre.Found) { result.Debug = "probe found no armour"; return result; }
            result.Found = true;
            result.Point = centre.Point;
            result.LosM = centre.LosM;
            result.Material = centre.Material;
            float centreDepth = Vector3.Dot(centre.Point - start, dir);

            // Try small offsets first; flip sides if a probe slips past an edge onto another plate.
            float[] sizes = { 0.004f, 0.002f, 0.008f };
            int[][] signs = { new[] { 1, 1 }, new[] { -1, -1 }, new[] { 1, -1 }, new[] { -1, 1 } };
            foreach (float e in sizes)
            {
                foreach (var s in signs)
                {
                    var a = Probe(penetrate, start + u * (e * s[0]), dir);
                    var b = Probe(penetrate, start + w * (e * s[1]), dir);
                    if (!a.Found || !b.Found) continue;
                    // Same plate: the depth step across e must fit a face no steeper than ~88 deg.
                    float maxStep = e * 30f;
                    float da = Vector3.Dot(a.Point - start, dir) - centreDepth;
                    float db = Vector3.Dot(b.Point - start, dir) - centreDepth;
                    if (Mathf.Abs(da) > maxStep || Mathf.Abs(db) > maxStep) continue;
                    Vector3 n = Vector3.Cross(a.Point - centre.Point, b.Point - centre.Point);
                    if (n.sqrMagnitude < 1e-14f) continue;
                    n.Normalize();
                    if (Vector3.Dot(n, dir) > 0f) n = -n; // facing the shell
                    result.Normal = n;
                    result.HasAngle = true;
                    result.AngleDeg = HeatJet.ImpactAngle(dir, n);
                    result.Debug = $"measured plate: flight {V(dir)}, face normal {V(n)} (world), depth steps " +
                                   $"{da * 1000f:0.##}/{db * 1000f:0.##} mm over {e * 1000f:0} mm -> {result.AngleDeg:0.#} deg";
                    return result;
                }
            }
            result.Debug = "plate could not be measured (edge or gap under every probe pair)";
            return result;
        }

        private static string V(Vector3 v) => $"({v.x:0.###}, {v.y:0.###}, {v.z:0.###})";

        /// <summary>The original penetrator's segments, in order (fragment indices).</summary>
        internal static List<int> Path(IPenetrationSimulation sim)
        {
            var path = new List<int>();
            int n = sim?.FragmentCount ?? 0;
            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                if ((f.Flags & PenetrationFragmentFlag.OriginalPenetrator) != 0) path.Add(i);
            }
            return path;
        }

        /// <summary>
        /// The first surface on the shell's path: the start of its first segment inside material, or,
        /// if it never entered material (deflected), the start of the first segment spawned with a hit normal.
        /// </summary>
        internal static Surface Find(IPenetrationSimulation sim)
        {
            var result = new Surface { Segment = -1 };
            if (sim == null) return result;
            var path = Path(sim);
            int fallback = -1;
            for (int s = 0; s < path.Count; s++)
            {
                var f = SimInterop.GetFragment(sim, path[s]);
                if (f == null) break;
                bool hasNormal = f.HitNormal.sqrMagnitude > 0.25f;
                if ((f.Flags & PenetrationFragmentFlag.InMaterial) != 0) { Fill(ref result, sim, path, s); return result; }
                if (s > 0 && hasNormal && fallback < 0) fallback = s;
            }
            if (fallback >= 0) Fill(ref result, sim, path, fallback);
            return result;
        }

        private static void Fill(ref Surface r, IPenetrationSimulation sim, List<int> path, int segment)
        {
            var f = SimInterop.GetFragment(sim, path[segment]);
            if (f == null) return;
            var p = sim.SimToWorldSpacePoint(f.SpawnPoint);
            if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) return;
            r.Found = true;
            r.Point = p;
            r.Segment = segment;
            // No normal or angle here: the game's HitNormal is not a unit face normal (see Measure).
        }
    }

    /// <summary>What a HEAT shell does when it strikes a vehicle in battle (called from ApheHitPatch).</summary>
    internal static class HeatHit
    {
        private static readonly System.Random rng = new();

        /// <summary>True while the jet fragments' hits are being applied (scaled by "Jet module damage multiplier").</summary>
        [ThreadStatic] internal static bool ApplyingJet;

        internal static void Resolve(ArmourPiercingProjectileFunction function, ref ProjectileInstance projectile,
            ref ProjectileDamageModelHit hit, ref DamageModelHitResult result, ShellRecord record,
            HeatContact.Surface surface, int kineticHitsRemoved)
        {
            var def = projectile.def;
            bool finStabilised = false;
            try { finStabilised = def != null && AmmoKinds.OfTypeId(def.ID.Value) == AmmoKinds.HEATFS; } catch { }
            string label = finStabilised ? "HEAT-FS" : "HEAT";
            Vector3 velocity = projectile.velocity;
            Vector3 normal = default, point = default;
            try { normal = hit.ModelHit.Normal; } catch { }
            try { point = hit.HitPoint; } catch { }
            if (!float.IsFinite(point.x) || point == Vector3.zero) { try { point = hit.Position; } catch { } }
            // The simulation's first material surface is the real outer face of the armour.
            string source = "hit point";
            if (surface.Found)
            {
                point = surface.Point;
                source = "first armour surface";
            }
            // The impact angle comes from measuring the plate (world space) along the shell's velocity
            // at impact, starting just in front of the face.
            Vector3 flight = velocity.sqrMagnitude > 1e-6f ? velocity.normalized : Vector3.forward;
            var structure = hit.ModelHit.Model;
            int id = projectile.ID;
            var missile = LauncherWarheads.Find(id); // rockets and missiles: [Missile HEAT] / [Tandem]
            float angle = 0f, chance = 0f;
            bool ricochet = false;
            if (EdgeContact.TakeHeatAxis(id, out Vector3 edgeOffset))
            {
                // Edge contact: the fuze fires on the edge, but the jet forms on the shell's axis
                // (the liner is centred), so it bursts there and the jet runs down the centre line.
                point -= edgeOffset;
                source = $"edge contact {edgeOffset.magnitude * 1000f:0} mm off the axis, jet on the axis";
                normal = -flight;
                if (Plugin.Verbose.Value) Plugin.Logger.LogInfo($"HEAT hit (projectile {id}): {source}; no ricochet roll.");
            }
            else
            {
                Vector3 probeStart = surface.Found ? surface.Point - flight * 0.5f : point - flight * 0.5f;
                var plate = structure == null ? new HeatContact.Surface { Segment = -1, Debug = "no structure" }
                    : HeatContact.Measure(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), probeStart, flight);
                string angleSource = plate.Debug;
                if (plate.Found) { point = plate.Point; source = "measured plate"; }
                if (plate.HasAngle) normal = plate.Normal;
                else
                {
                    angleSource += ": treated as square-on";
                    normal = -flight;
                }
                angle = plate.HasAngle ? plate.AngleDeg : 0f;
                // The plate the jet meets, for the feed: the shell body only dents the face, so its own path
                // (a few mm deep) says nothing about the plate.
                if (record != null && plate.Found && plate.NormalThicknessM > 0f)
                {
                    float cos = MathF.Cos(Math.Clamp(angle, 0f, 89f) * MathF.PI / 180f);
                    record.JetPlateMm = plate.NormalThicknessM * 1000f / Math.Max(0.02f, cos);
                    record.JetPlateName = plate.Material?.Label;
                    record.JetPlateReactive = plate.Material?.Reactive ?? false;
                    // Its rated protection against HEAT (thickness x the material's HEAT factor), as set for the block.
                    record.JetPlateHeatMm = plate.Material != null ? plate.NormalThicknessM * 1000f * plate.Material.Heat : -1f;
                }
                if (Plugin.Verbose.Value)
                    Plugin.Logger.LogInfo($"HEAT impact angle ({source}): {angleSource}.");
                chance = plate.Material != null && plate.Material.NoRicochet ? 0f : // textolite, ceramics, quartz
                         missile != null ? MissileWarheadConfig.RicochetChance(angle) :
                         finStabilised ? RodConfig.HeatFsRicochetChance(angle) : HeatConfig.RicochetChance(angle);
                ricochet = chance > 0f && rng.NextDouble() < chance;
            }

            if (ricochet)
            {
                if (Ricochet(function, id, velocity, normal, point, def,
                    missile != null ? MissileWarheadConfig.RicochetBounce.Value : HeatConfig.RicochetRestitution.Value, out var newPos, out var newVel))
                {
                    projectile.position = newPos;   // the game copies this back over its list after the hit
                    projectile.velocity = newVel;
                }
                result = DamageModelHitResult.Deflected;
                if (record != null)
                {
                    record.Result = "HEAT ricochet";
                    record.Aphe = $"HEAT ricocheted at {angle:0.#} deg ({chance * 100f:0}% chance)";
                }
                Plugin.Verb($"HEAT hit (projectile {id}): ricocheted at {angle:0.#} deg ({chance * 100f:0}% chance).");
                return;
            }

            Vector3 dir = flight;
            Vector3 burst = point - dir * 0.003f; // the plate's outer face, in air
            float calibre = def?.Diameter ?? 0f;
            if (missile != null)
            {
                MissileBurst(function, missile, structure, burst, dir, velocity, calibre, id, record, angle, chance, source);
                result = DamageModelHitResult.Absorbed;
                return;
            }
            int typeId = def?.ID.Value ?? -1;
            float fillerOf = ShellFiller.Of(id);
            var jet = HeatJet.Make(burst, dir, calibre, rng, fillerOf, finStabilised, HeatSlot.CalOfType(typeId),
                fillerOf / Math.Max(1e-4f, ShellLength.FillerOfType(typeId)));
            int hits = 0;
            float farthest = 0f;
            if (structure != null)
            {
                ShellFeed.Phase = "fragment";
                foreach (var info in jet.Fragments)
                {
                    var sim = HeatJet.Trace(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), info, out float reach);
                    bool hitSomething = sim != null && sim.Hit;
                    record?.AddFragment(hitSomething ? sim : null, true);
                    if (hitSomething)
                    {
                        ApplyingJet = true;
                        try { SimInterop.ApplyHits(sim); }
                        finally { ApplyingJet = false; }
                        hits++;
                        farthest = Math.Max(farthest, reach);
                    }
                }
            }

            var w = Warhead.Heat;
            float power = w.Power(jet.FillerKg);
            float overpressure = w.OverpressureMm(jet.FillerKg);
            float radius = w.Radius(jet.FillerKg);
            int blastHit = 0, blastShielded = 0;
            ShellFeed.Phase = "blast";
            CameraShakeDamping.Arm();
            try { ApheDetonation.ApplyBlast(burst, power, overpressure, radius, out blastHit, out blastShielded); }
            catch (Exception e) { Plugin.Logger.LogWarning($"HEAT blast damage skipped: {e.Message}"); }
            ShellFeed.Phase = "shell";

            try
            {
                var effect = new ProjectileEffectInfo
                {
                    Type = ProjectileEffectType.Explosion,
                    Position = burst,
                    HitNormal = -dir,
                    HitVelocity = velocity,
                    Calibre = (ushort)Math.Clamp(calibre * 1000f, 1f, 65535f),
                };
                function.NewEffect(ref effect);
            }
            catch (Exception e) { Plugin.Verb($"HEAT explosion effect skipped: {e.Message}"); }

            result = DamageModelHitResult.Absorbed;
            bool released = ProjectileKill.Release(id);
            if (!released) Plugin.Logger.LogWarning($"HEAT projectile {id} could not be released after detonation.");
            string text = $"{label} burst outside the armour ({source}) at {angle:0.#} deg ({chance * 100f:0}% ricochet chance); " +
                          $"shell body hits removed: {kineticHitsRemoved}; filler {jet.FillerKg * 1000f:0} g, " +
                          $"jet {jet.PenetrationMm:0} mm at the plate, {hits}/{jet.Fragments.Count} jet fragments hit " +
                          $"(deepest reach {farthest:0.00} m); blast reached {blastHit} module(s), {blastShielded} shielded";
            if (record != null) { record.Result = "HEAT burst"; record.Aphe = text; record.JetMm = jet.PenetrationMm; }
            Plugin.Verb($"{text}; shell {(released ? "destroyed" : "NOT destroyed")}.");
        }

        /// <summary>
        /// Bounces the shell off the plate: it keeps its speed along the plate and leaves with
        /// RicochetRestitution of its speed into it. Written into the projectile's pool slot, as the
        /// game's own deflection does.
        /// </summary>
        /// <summary>Rocket or missile HEAT / tandem burst: its own jet(s) and blast ([Missile HEAT], [Tandem]).</summary>
        private static void MissileBurst(ArmourPiercingProjectileFunction function, MissileWarhead m, IDamageModelStructure structure, Vector3 burst,
            Vector3 dir, Vector3 velocity, float calibre, int id, ShellRecord record, float angle, float chance, string source)
        {
            LauncherWarheads.Forget(id);
            var jets = new LauncherWarheads.JetResult { FillerKg = m.Tandem ? m.TandemFillerKg : m.HeatFillerKg, Text = "no structure" };
            if (structure != null)
            {
                ShellFeed.Phase = "fragment";
                jets = LauncherWarheads.Jets(m, pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), burst, dir, record);
            }
            float filler = jets.FillerKg;
            float power = filler * 1000f * Math.Max(0f, MissileWarheadConfig.PowerPerGram.Value);
            float overpressure = MissileWarheadConfig.OverpressureMm(filler);
            float radius = Math.Min(MathF.Sqrt(Math.Max(0f, power) / 10f),
                Math.Max(0f, MissileWarheadConfig.BlastRadiusCoefficient.Value) * MathF.Cbrt(Math.Max(0f, filler)));
            int blastHit = 0, blastShielded = 0;
            ShellFeed.Phase = "blast";
            CameraShakeDamping.Arm();
            try { ApheDetonation.ApplyBlast(burst, power, overpressure, radius, out blastHit, out blastShielded); }
            catch (Exception e) { LauncherLog.Warn($"Missile blast damage skipped: {e.Message}"); }
            ShellFeed.Phase = "shell";
            try
            {
                var effect = new ProjectileEffectInfo
                {
                    Type = ProjectileEffectType.Explosion,
                    Position = burst,
                    HitNormal = -dir,
                    HitVelocity = velocity,
                    Calibre = (ushort)Math.Clamp(calibre * 1000f, 1f, 65535f),
                };
                function.NewEffect(ref effect);
            }
            catch { }
            bool released = ProjectileKill.Release(id);
            string text = $"{jets.Text}; burst at {source}, {angle:0.#} deg ({chance * 100f:0}% ricochet chance); filler {filler:0.##} kg, " +
                          $"blast reached {blastHit} module(s), {blastShielded} shielded";
            if (record != null) { record.Result = m.Tandem ? $"{m.Label} tandem burst" : $"{m.Label} HEAT burst"; record.Aphe = text; }
            LauncherLog.Info($"Hit: {text}; round {(released ? "destroyed" : "NOT destroyed")}.");
        }

        internal static void Ricochet(ArmourPiercingProjectileFunction function, int id, Vector3 velocity, Vector3 normal, Vector3 point, ProjectileDefinition def, float restitution)
            => Ricochet(function, id, velocity, normal, point, def, restitution, out _, out _);

        /// <summary>Bounces the shell off the plate. <paramref name="newPosition"/> and <paramref name="newVelocity"/> must also be
        /// written to the projectile the game passed in by reference: it copies that back over its list after the hit.</summary>
        internal static bool Ricochet(ArmourPiercingProjectileFunction function, int id, Vector3 velocity, Vector3 normal, Vector3 point, ProjectileDefinition def, float restitution,
            out Vector3 newPosition, out Vector3 newVelocity)
        {
            newPosition = point; newVelocity = velocity;
            if (normal.sqrMagnitude < 1e-8f) return false;
            Vector3 n = normal.normalized;
            if (Vector3.Dot(velocity, n) > 0f) n = -n; // face the incoming shell
            float into = Vector3.Dot(velocity, n);       // negative
            Vector3 along = velocity - n * into;
            Vector3 bounced = along - n * into * Math.Clamp(restitution, 0f, 1f);
            newPosition = point + n * 0.02f; newVelocity = bounced;
            if (!ProjectileKill.SetMotion(id, newPosition, bounced))
                Plugin.Verb($"HEAT ricochet: projectile {id} not found, left as the game resolved it.");
            try
            {
                var effect = new ProjectileEffectInfo
                {
                    Type = ProjectileEffectType.Ricochet,
                    Position = point,
                    HitNormal = n,
                    HitVelocity = bounced,   // as the game's own ricochets: the velocity the shell leaves with
                    Calibre = (ushort)Math.Clamp((def?.Diameter ?? 0.1f) * 1000f, 1f, 65535f),
                };
                function.NewEffect(ref effect);
            }
            catch { }
            return true;
        }
    }

    /// <summary>
    /// HEAT / HEAT-FS jet penetration per shell slot (cannon panel slider, calibres); the config's where unset.
    /// </summary>
    internal static class HeatSlot
    {
        private static readonly Dictionary<int, float> byType = new();

        internal static (float min, float max) Limits(int kind) => kind == AmmoKinds.HEATFS ? (2.5f, 4.5f) : (1.0f, 4.0f);

        internal static float Default(int kind) => kind == AmmoKinds.HEATFS ? RodConfig.HeatFsCalibres?.Value ?? 3.9f : HeatConfig.PenetrationCalibres?.Value ?? 1.2f;

        /// <summary>Jet penetration (calibres) on this slot.</summary>
        internal static float Cal(ShellSlotBlueprint slot, int kind)
        {
            float j = RodData.Jet(slot, kind);
            var (min, max) = Limits(kind);
            return j > 0f ? Math.Clamp(j, min, max) : Default(kind);
        }

        internal static void Set(ShellSlotBlueprint slot, int kind, float cal)
        {
            var (min, max) = Limits(kind);
            RodData.SetJet(slot, kind, Math.Clamp((float)Math.Round(cal, 2), min, max));
        }

        /// <summary>Jet penetration (mm) at the plate for a slot's shell, at this filler ratio (the Filler % alone).</summary>
        internal static float PenetrationMm(ShellSlotBlueprint slot, int kind, float calibreM, float fillerRatio = 1f) =>
            kind == AmmoKinds.HEATFS ? RodConfig.HeatFsPenetrationMm(calibreM, fillerRatio, Cal(slot, kind))
                                     : HeatConfig.ChemicalPenetrationMm(calibreM, fillerRatio, Cal(slot, kind));

        internal static void NoteType(int typeId, int kind, ShellSlotBlueprint slot)
        {
            if (!AmmoKinds.IsHeat(kind) || slot == null) return;
            float j = RodData.Jet(slot, kind);
            if (j <= 0f) { byType.Remove(typeId); return; }
            byType[typeId] = Cal(slot, kind);
            Plugin.Verb($"{AmmoKinds.Label(kind)} type {typeId}: jet {byType[typeId]:0.##} calibres.");
        }

        /// <summary>Jet calibres of a registered type (0: the config's).</summary>
        internal static float CalOfType(int typeId) => byType.TryGetValue(typeId, out float j) ? j : 0f;
    }
}