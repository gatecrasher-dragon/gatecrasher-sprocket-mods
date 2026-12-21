using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Rocket and missile warheads, balanced apart from shells:
    /// [Missile HEAT] its own copy of the shell HEAT jet, blast and ricochet rules;
    /// [Missile HE]   HE blast and fragment rules scaled from [HE], with the missile filler;
    /// [Tandem]       guided missiles only: a precursor and a main jet, each 60% of the missile HEAT jet.
    /// Filler (kg) = filler at 125 mm x (calibre / 125)^exponent x type filler factor (x HE multiplier, x tandem multiplier).
    /// Jet penetration (mm) = ceiling x (1 - e^(-(calibre - d0) / scale)) x type penetration factor x filler slider^(1/3).
    /// </summary>
    internal static class MissileWarheadConfig
    {
        // Missile HEAT
        internal static ConfigEntry<float> Ceiling, Scale, ZeroCalibre, FillerAt125, FillerExponent;
        internal static ConfigEntry<float>[] PenFactor, FillerFactor;
        internal static ConfigEntry<int> JetFragments;
        internal static ConfigEntry<float> JetCone, JetMassShare, JetSpeed;
        internal static ConfigEntry<float> NoRicochetBelow, AlwaysRicochetFrom, RicochetBounce;
        internal static ConfigEntry<float> PowerPerGram, OverpressureCoefficient, OverpressureExponent, BlastRadiusCoefficient;
        // Missile HE
        internal static ConfigEntry<float> HeFillerMultiplier, HePower, HeOverpressure, HeRadius, HeFragments;
        // Tandem
        internal static ConfigEntry<float> TandemFiller, PrecursorCeiling, MainCeiling, PrecursorShare;

        internal static void Bind(ConfigFile c)
        {
            const string h = "Missile HEAT";
            string[] names = GuidanceNames.Labels;
            float[] pen = { 1.0f, 1.0f, 1.2f, 1.25f, 1.0f };
            float[] fill = { 1.168f, 1.0f, 1.163f, 1.163f, 0.512f };
            Ceiling = c.Bind(h, "Penetration ceiling (mm)", 534.2f, "Jet penetration (mm) = ceiling x (1 - e^(-(calibre - zero calibre) / scale)) x type penetration factor.");
            Scale = c.Bind(h, "Penetration calibre scale (mm)", 73.1f, "See Penetration ceiling.");
            ZeroCalibre = c.Bind(h, "Zero penetration calibre (mm)", 24f, "See Penetration ceiling.");
            FillerAt125 = c.Bind(h, "Filler at 125 mm (kg)", 3.3f, "Filler (kg) = this x (calibre / 125 mm)^exponent x type filler factor.");
            FillerExponent = c.Bind(h, "Filler exponent", 2.056f, "See Filler at 125 mm.");
            PenFactor = new ConfigEntry<float>[5];
            FillerFactor = new ConfigEntry<float>[5];
            for (int i = 0; i < 5; i++)
            {
                PenFactor[i] = c.Bind(h, $"{names[i]} penetration factor", pen[i], $"Jet penetration multiplier of {names[i]} warheads (filler and mass unchanged).");
                FillerFactor[i] = c.Bind(h, $"{names[i]} filler factor", fill[i], $"Filler multiplier of {names[i]} warheads (penetration unchanged).");
            }
            JetFragments = c.Bind(h, "Jet fragment count", 6, "Fragments the jet is simulated as.");
            JetCone = c.Bind(h, "Jet cone angle (deg)", 7f, "Full angle of the jet cone.");
            JetMassShare = c.Bind(h, "Jet mass, share of filler", 0.15f, "Total jet fragment mass as a share of the filler; sets the damage they deal.");
            JetSpeed = c.Bind(h, "Jet fragment speed (m/s)", 2500f, "Speed of the jet fragments.");
            NoRicochetBelow = c.Bind(h, "Ricochet chance 0% at or below (deg)", 62f, "Impact angle up to which the missile never ricochets.");
            AlwaysRicochetFrom = c.Bind(h, "Ricochet chance 100% at or above (deg)", 73f, "Impact angle from which the missile always ricochets.");
            RicochetBounce = c.Bind(h, "Ricochet bounce", 0.2f, "Share of the speed into the plate kept on a ricochet.");
            PowerPerGram = c.Bind(h, "Blast power per gram of filler", 50f, "Explosive power = filler grams x this.");
            OverpressureCoefficient = c.Bind(h, "Overpressure coefficient", 0.177358f, "Overpressure (mm) = coefficient x filler grams ^ exponent.");
            OverpressureExponent = c.Bind(h, "Overpressure exponent", 0.648876f, "See Overpressure coefficient.");
            BlastRadiusCoefficient = c.Bind(h, "Blast radius coefficient", 3f, "Blast reach (m) = coefficient x cube root of filler kg.");

            const string e = "Missile HE";
            HeFillerMultiplier = c.Bind(e, "Filler multiplier", 1.25f, "HE filler = the missile HEAT filler x this (no liner).");
            HePower = c.Bind(e, "Blast power multiplier", 1f, "Multiplies [HE] blast power per gram for missile HE.");
            HeOverpressure = c.Bind(e, "Overpressure multiplier", 1f, "Multiplies the [HE] overpressure for missile HE.");
            HeRadius = c.Bind(e, "Blast radius multiplier", 1f, "Multiplies the [HE] blast radius for missile HE.");
            HeFragments = c.Bind(e, "Fragment count multiplier", 1f, "Multiplies the [HE] fragment count for missile HE.");

            const string t = "Tandem";
            TandemFiller = c.Bind(t, "Filler multiplier", 1.15f, "Tandem filler = the missile HEAT filler x this (both charges together).");
            PrecursorCeiling = c.Bind(t, "Precursor penetration ceiling (mm)", 320.5f, "Precursor jet ceiling; same curve and factors as [Missile HEAT].");
            MainCeiling = c.Bind(t, "Main penetration ceiling (mm)", 320.5f, "Main jet ceiling. The main jet follows the precursor through its hole, so its reach is the precursor's plus this jet's.");
            PrecursorShare = c.Bind(t, "Precursor damage share", 0.3f, "Share of the jet fragment mass (damage) in the precursor; the main jet has the rest.");
        }

        internal static float Curve(float calibreM)
        {
            float d = calibreM * 1000f - ZeroCalibre.Value;
            return d <= 0f ? 0f : 1f - MathF.Exp(-d / Math.Max(1f, Scale.Value));
        }

        internal static float HeatFillerKg(Guidance g, float calibreM, float k) =>
            Math.Max(0f, FillerAt125.Value) * MathF.Pow(calibreM / 0.125f, FillerExponent.Value) * FillerFactor[(int)g].Value * k;

        internal static float JetMm(float ceiling, Guidance g, float calibreM, float k) =>
            Math.Max(0f, ceiling) * Curve(calibreM) * PenFactor[(int)g].Value * MathF.Cbrt(Math.Max(0.01f, k));

        internal static float RicochetChance(float angleDeg)
        {
            float lo = NoRicochetBelow.Value, hi = AlwaysRicochetFrom.Value;
            if (angleDeg <= lo) return 0f;
            if (angleDeg >= hi || hi <= lo) return 1f;
            return (angleDeg - lo) / (hi - lo);
        }

        internal static float OverpressureMm(float fillerKg)
        {
            float g = Math.Max(0f, fillerKg * 1000f);
            return g <= 0f ? 0f : Math.Max(0f, OverpressureCoefficient.Value) * MathF.Pow(g, OverpressureExponent.Value);
        }
    }

    /// <summary>What a Launcher round carries, noted at launch and read when it hits.</summary>
    internal sealed class MissileWarhead
    {
        public Guidance Guidance;
        public float Calibre;
        public float FillerSlider = 1f;
        public bool Tandem;

        public string Label => GuidanceNames.Label(Guidance);
        public float HeatFillerKg => MissileWarheadConfig.HeatFillerKg(Guidance, Calibre, FillerSlider);
        public float TandemFillerKg => HeatFillerKg * Math.Max(0f, MissileWarheadConfig.TandemFiller.Value);
        public float HeFillerKg => HeatFillerKg * Math.Max(0f, MissileWarheadConfig.HeFillerMultiplier.Value);
        public float JetMm => MissileWarheadConfig.JetMm(MissileWarheadConfig.Ceiling.Value, Guidance, Calibre, FillerSlider);
        public float PrecursorMm => MissileWarheadConfig.JetMm(MissileWarheadConfig.PrecursorCeiling.Value, Guidance, Calibre, FillerSlider);
        public float MainMm => MissileWarheadConfig.JetMm(MissileWarheadConfig.MainCeiling.Value, Guidance, Calibre, FillerSlider);

        public string Describe(int kind) => Tandem
            ? $"tandem, filler {TandemFillerKg:0.##} kg, jets {PrecursorMm:0} + {MainMm:0} = {PrecursorMm + MainMm:0} mm"
            : kind == AmmoKinds.HE ? $"HE, filler {HeFillerKg:0.##} kg, overpressure {HeConfig.OverpressureMm(HeFillerKg) * MissileWarheadConfig.HeOverpressure.Value:0} mm"
            : $"HEAT, filler {HeatFillerKg:0.##} kg, jet {JetMm:0} mm";
    }

    internal static class LauncherWarheads
    {
        private static readonly HashSet<string> tandemGuids = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<int> tandemTypeIds = new();
        private static readonly Dictionary<int, MissileWarhead> byProjectile = new();
        private static readonly System.Random rng = new();
        private static float nextPurge;

        internal static bool IsTandemGuid(string guid) => guid != null && tandemGuids.Contains(guid);

        internal static bool IsTandemGuid(Il2CppSystem.Guid guid)
        {
            try { return IsTandemGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsTandemTypeId(int id) => tandemTypeIds.Contains(id);

        private static string DeriveGuid(string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes("AmmoOverhaul.TANDEM:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds the tandem entry to a shell slot (every slot, so its GUID is known in battle).</summary>
        internal static void EnsureTandem(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string guid = DeriveGuid(list[0].ProjectileTypeGuid.ToString());
                tandemGuids.Add(guid);
                foreach (var e in list)
                    if (e != null && string.Equals(e.ProjectileTypeGuid.ToString(), guid, StringComparison.OrdinalIgnoreCase)) return;
                ushort constant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var ap = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (ap != null) { constant = ap.PenetratorConstant; break; }
                }
                var defs = ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(constant, 0f, 0f, slot.PropellantLength);
                var entry = new ShellBlueprint(Il2CppSystem.Guid.Parse(guid), defs);
                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + 1);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                grown[list.Length] = entry;
                slot.generatedProjectileBlueprint = grown;
                LauncherLog.Verb($"Added tandem entry {guid} to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e) { LauncherLog.Error($"Could not add tandem entry: {e.Message}"); }
        }

        internal static ShellBlueprint TandemEntry(ShellSlotBlueprint slot)
        {
            EnsureTandem(slot);
            var list = slot?.generatedProjectileBlueprint;
            if (list == null) return null;
            foreach (var e in list) if (e != null && IsTandemGuid(e.ProjectileTypeGuid)) return e;
            return null;
        }

        /// <summary>Notes a launched round's warhead (by its projectile type).</summary>
        internal static MissileWarhead Note(int projectileId, Guidance g, float calibreM, out int kind)
        {
            int type = ProjectileKill.TypeIdOf(projectileId);
            kind = type >= 0 ? AmmoKinds.OfTypeId(type) : AmmoKinds.AP;
            var w = new MissileWarhead
            {
                Guidance = g,
                Calibre = calibreM,
                FillerSlider = LauncherData.MissileFiller(ShellFiller.Of(projectileId)),
                Tandem = g != Guidance.Rocket && type >= 0 && IsTandemTypeId(type),
            };
            byProjectile[projectileId] = w;
            if (Time.time >= nextPurge)
            {
                nextPurge = Time.time + 10f;
                var gone = new List<int>();
                foreach (var id in byProjectile.Keys) if (!ProjectileKill.TryReadMotion(id, out _, out _)) gone.Add(id);
                foreach (var id in gone) if (id != projectileId) byProjectile.Remove(id);
            }
            return w;
        }

        internal static MissileWarhead Find(int projectileId) =>
            byProjectile.TryGetValue(projectileId, out var w) ? w : null;

        internal static void Forget(int projectileId) => byProjectile.Remove(projectileId);

        /// <summary>The HE warhead of a Launcher round, or null for a shell.</summary>
        internal static Warhead HeWarhead(int projectileId)
        {
            var m = Find(projectileId);
            if (m == null) return null;
            float filler = m.HeFillerKg;
            return new Warhead
            {
                Label = $"{m.Label} HE",
                ArmingMm = () => HeConfig.FuzeSensitivityMm.Value,
                DelayMs = () => HeConfig.FuzeDelayMs.Value,
                FillerKg = (mass, calibre) => filler,
                OverpressureMm = f => HeConfig.OverpressureMm(f) * Math.Max(0f, MissileWarheadConfig.HeOverpressure.Value),
                PowerPerGram = () => HeConfig.PowerPerGram.Value * Math.Max(0f, MissileWarheadConfig.HePower.Value),
                BurstBehindPenetratedPlate = true,
                BlastRadiusM = f => HeConfig.BlastRadiusM(f) * Math.Max(0f, MissileWarheadConfig.HeRadius.Value),
                FragmentCount = () => Math.Max(0, (int)Math.Round(HeConfig.FragmentCount.Value * MissileWarheadConfig.HeFragments.Value)),
                FragmentMassGrams = () => HeConfig.FragmentMassGrams.Value,
                FragmentSpread = () => HeConfig.FragmentSpread.Value,
                FragmentConstant = HeConfig.FragmentConstant,
                FragmentHalfDistanceM = () => HeConfig.FragmentHalfDistanceM.Value,
            };
        }

        internal struct JetResult
        {
            public int Hits, Fragments, Deduped;
            public float FillerKg, Farthest;
            public string Text;
        }

        /// <summary>
        /// The jet (or both tandem jets) of a missile HEAT burst at 'burst' (in air, at the plate face),
        /// traced and applied through the struck structure. Never starts a jet inside armour.
        /// </summary>
        /// <summary>True while a tandem main jet is traced or applied (reactive armour is spent for it).</summary>
        [ThreadStatic] internal static bool MainJet;

        internal static JetResult Jets(MissileWarhead m, Func<PenetratorInfo, IPenetrationSimulation> penetrate, Vector3 burst, Vector3 dir, ShellRecord record)
        {
            var r = new JetResult();
            int count = Math.Clamp(MissileWarheadConfig.JetFragments.Value, 1, 100);
            float speed = Math.Max(10f, MissileWarheadConfig.JetSpeed.Value);
            float share = Math.Max(0f, MissileWarheadConfig.JetMassShare.Value);
            var dirs = ConeDirections(dir, count);
            if (!m.Tandem)
            {
                r.FillerKg = m.HeatFillerKg;
                float mass = Math.Max(0.001f, r.FillerKg * share / count);
                float pen = m.JetMm;
                foreach (var d in dirs)
                {
                    var sim = Trace(penetrate, Fragment(burst, d, mass, speed, pen), out float reach);
                    r.Fragments++;
                    record?.AddFragment(sim != null && sim.Hit ? sim : null, true);
                    if (sim == null || !sim.Hit) continue;
                    Apply(sim);
                    r.Hits++;
                    r.Farthest = Math.Max(r.Farthest, reach);
                }
                r.Text = $"{m.Label} HEAT jet {pen:0} mm, {r.Hits}/{r.Fragments} fragments hit (deepest {r.Farthest:0.00} m)";
                return r;
            }

            // Tandem: the precursor, then the main jet along each precursor fragment's own direction,
            // from the same in-air burst point, carrying the precursor's reach plus its own.
            r.FillerKg = m.TandemFillerKg;
            float preShare = Math.Clamp(MissileWarheadConfig.PrecursorShare.Value, 0f, 1f);
            float jetMass = r.FillerKg * share / count;
            float preMass = Math.Max(0.001f, jetMass * preShare), mainMass = Math.Max(0.001f, jetMass * (1f - preShare));
            float prePen = m.PrecursorMm, mainPen = m.MainMm;
            int preHits = 0, mainHits = 0;
            float bestAchieved = 0f;
            foreach (var d in dirs)
            {
                var pre = Trace(penetrate, Fragment(burst, d, preMass, speed, prePen), out float reach1);
                r.Fragments += 2;
                bool preHit = pre != null && pre.Hit;
                record?.AddFragment(preHit ? pre : null, true);
                float achieved = 0f;
                var seen = new HashSet<int>();
                if (preHit)
                {
                    achieved = MaterialMm(pre);
                    foreach (var h in SimInterop.ReadHits(pre)) foreach (int id in h.Ids) seen.Add(id);
                    Apply(pre);
                    preHits++;
                    r.Farthest = Math.Max(r.Farthest, reach1);
                }
                bestAchieved = Math.Max(bestAchieved, achieved);
                IPenetrationSimulation main;
                float reach2;
                MainJet = true;
                try { main = Trace(penetrate, Fragment(burst, d, mainMass, speed, achieved + mainPen), out reach2); }
                finally { MainJet = false; }
                bool mainHit = main != null && main.Hit;
                record?.AddFragment(mainHit ? main : null, true);
                if (!mainHit) continue;
                r.Deduped += SimInterop.RemoveHits(main, seen); // what the precursor already hit is not hit twice
                MainJet = true;
                try { Apply(main); }
                finally { MainJet = false; }
                mainHits++;
                r.Farthest = Math.Max(r.Farthest, reach2);
            }
            r.Hits = preHits + mainHits;
            r.Text = $"{m.Label} tandem: precursor {prePen:0} mm ({preHits}/{count} hit, up to {bestAchieved:0} mm of armour), " +
                     $"main {mainPen:0} mm beyond it ({mainHits}/{count} hit, {r.Deduped} repeat hit(s) dropped), total {prePen + mainPen:0} mm";
            return r;
        }

        private static IPenetrationSimulation Trace(Func<PenetratorInfo, IPenetrationSimulation> penetrate, PenetratorInfo info, out float reach) =>
            HeatJet.Trace(penetrate, info, out reach);

        private static void Apply(IPenetrationSimulation sim)
        {
            HeatHit.ApplyingJet = true;
            try { SimInterop.ApplyHits(sim); }
            finally { HeatHit.ApplyingJet = false; }
        }

        private static PenetratorInfo Fragment(Vector3 point, Vector3 dir, float mass, float speed, float penMm)
        {
            float diameter = HeConfig.FragmentDiameterM(mass);
            ushort constant = HeConfig.ConstantForTarget(diameter, mass, speed, 1000, Math.Max(1f, penMm));
            return new PenetratorInfo(mass, diameter, 7850f, 0f, constant, point, dir * speed);
        }

        private static List<Vector3> ConeDirections(Vector3 dir, int count)
        {
            var list = new List<Vector3>(count);
            dir = dir.normalized;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 up = Vector3.Cross(dir, side);
            float cosHalf = MathF.Cos(Math.Clamp(MissileWarheadConfig.JetCone.Value, 0f, 90f) * 0.5f * Mathf.Deg2Rad);
            for (int i = 0; i < count; i++)
            {
                float cos = 1f - (float)rng.NextDouble() * (1f - cosHalf);
                float sin = MathF.Sqrt(Math.Max(0f, 1f - cos * cos));
                float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                list.Add(dir * cos + (side * MathF.Cos(a) + up * MathF.Sin(a)) * sin);
            }
            return list;
        }

        /// <summary>Line-of-sight armour (mm) the jet's own path went through.</summary>
        private static float MaterialMm(IPenetrationSimulation sim)
        {
            float total = 0f;
            int n = sim.FragmentCount;
            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                var flags = f.Flags;
                if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0 || (flags & PenetrationFragmentFlag.InMaterial) == 0) continue;
                if (!float.IsFinite(f.TravelDistance)) continue;
                var a = sim.SimToWorldSpacePoint(f.SpawnPoint);
                var b = sim.SimToWorldSpacePoint(f.SpawnPoint + f.Direction * f.TravelDistance);
                float len = Vector3.Distance(a, b);
                if (float.IsFinite(len)) total += len;
            }
            return total * 1000f;
        }

        /// <summary>Records which projectile type IDs are tandem rounds when a battle registers them.</summary>
        [HarmonyPatch(typeof(ProjectileTypeRegister), nameof(ProjectileTypeRegister.Create))]
        internal static class TandemRegisterPatch
        {
            private static void Postfix(IProjectileType __result, string name, Il2CppSystem.Guid guid)
            {
                try
                {
                    if (__result == null || !IsTandemGuid(guid)) return;
                    tandemTypeIds.Add(__result.ID.Value);
                    LauncherLog.Verb($"Registered tandem projectile '{name}' ({guid}) as type {__result.ID.Value}.");
                }
                catch (Exception e) { LauncherLog.Error($"Tandem registration failed: {e.Message}"); }
            }
        }
    }
}
