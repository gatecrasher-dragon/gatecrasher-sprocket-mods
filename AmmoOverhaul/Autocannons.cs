using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using BepInEx.Configuration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;

namespace AmmoOverhaul
{
    /// <summary>
    /// The Autocannon part: a copy of the vanilla cannon part (same component types, so crew, sights, racks
    /// and AI treat it as a cannon) under its own GUID and name. A cannon is an autocannon when the vehicle
    /// object it belongs to, or any object above it, was made from that part.
    /// </summary>
    internal static class Autocannons
    {
        public const string PartGuid = "6724b6b5-d2f4-4d8a-a86a-7ce09e9737ae";
        public const string PartName = "autocannon";
        public const float MinCalibreMm = 20f, MaxCalibreMm = 57f;
        public const ushort DefaultCalibreMm = 40, DefaultPropellantMm = 300;

        public static bool IsGuid(string guid) =>
            !string.IsNullOrEmpty(guid) && string.Equals(guid, PartGuid, StringComparison.OrdinalIgnoreCase);

        /// <summary>True if this component (a cannon or any of its parts) belongs to an Autocannon part.</summary>
        public static bool Is(VehicleComponent component)
        {
            if (component == null) return false;
            try
            {
                var obj = component.VehicleObject;
                if (obj != null && IsGuid(obj.GUID)) return true;
                var chain = component.GetComponentsInParent<VehicleObject>(true);
                if (chain != null)
                    foreach (var o in chain)
                        if (o != null && IsGuid(o.GUID)) return true;
                return false;
            }
            catch { return false; }
        }

        /// <summary>Barrel groups of a cannon design (at least 1).</summary>
        public static int GroupCount(CannonBlueprint blueprint)
        {
            try { return Math.Max(1, blueprint?.groups?.Length ?? 1); } catch { return 1; }
        }
    }

    /// <summary>An autocannon's builder settings, saved with its cannon blueprint ("autocannon" section).</summary>
    internal sealed class AutocannonSettings
    {
        public const int RpmStep = 5;
        public const float MinRecoilMm = 10f, MaxRecoilMm = 300f;

        /// <summary>Desired rate of fire, a multiple of 5; the gun fires at the lower of this and its maximum.</summary>
        public int Rpm = 150;
        /// <summary>Recoil length of the recoiling barrel groups (recoiling guns only).</summary>
        public float RecoilMm = 60f;
        public bool Fluted;
        /// <summary>Barrel groups (by index) that do not recoil. Every other group recoils.</summary>
        public SortedSet<int> FixedGroups = new();

        public bool IsFixed(int group) => FixedGroups.Contains(group);

        public void SetFixed(int group, bool fixedGroup)
        {
            if (group < 0) return;
            if (fixedGroup) FixedGroups.Add(group); else FixedGroups.Remove(group);
        }

        /// <summary>Recoiling type if at least one of the cannon's barrel groups recoils; fixed otherwise.</summary>
        public bool Recoiling(int groupCount)
        {
            for (int i = 0; i < Math.Max(1, groupCount); i++) if (!IsFixed(i)) return true;
            return false;
        }

        public static int RoundRpm(float rpm) => (int)Math.Round(rpm / RpmStep, MidpointRounding.AwayFromZero) * RpmStep;

        public void Clamp()
        {
            Rpm = Math.Max(AutocannonRules.MinRpm, RoundRpm(Rpm));
            if (float.IsNaN(RecoilMm)) RecoilMm = 60f;
            RecoilMm = (float)Math.Round(Math.Clamp(RecoilMm, MinRecoilMm, MaxRecoilMm));
            FixedGroups.RemoveWhere(g => g < 0 || g > 64);
        }

        public AutocannonSettings Copy()
        {
            var c = (AutocannonSettings)MemberwiseClone();
            c.FixedGroups = new SortedSet<int>(FixedGroups);
            return c;
        }

        public JsonObject ToJson()
        {
            var fixedArr = new JsonArray();
            foreach (int g in FixedGroups) fixedArr.Add(g);
            return new JsonObject
            {
                ["rpm"] = Rpm,
                ["recoil"] = Math.Round(RecoilMm, 1),
                ["fluted"] = Fluted,
                ["fixedGroups"] = fixedArr,
            };
        }

        public static AutocannonSettings FromJson(JsonObject o)
        {
            var s = new AutocannonSettings();
            if (o == null) return s;
            try { if (o["rpm"] is JsonValue v) s.Rpm = (int)Math.Round(v.GetValue<double>()); } catch { }
            try { if (o["recoil"] is JsonValue v) s.RecoilMm = (float)v.GetValue<double>(); } catch { }
            try { if (o["fluted"] is JsonValue v) s.Fluted = v.GetValue<bool>(); } catch { }
            try
            {
                if (o["fixedGroups"] is JsonArray a)
                    foreach (var n in a)
                        if (n is JsonValue gv) s.FixedGroups.Add((int)Math.Round(gv.GetValue<double>()));
            }
            catch { }
            s.Clamp();
            return s;
        }

        public override string ToString() =>
            $"{Rpm} rpm wanted, recoil {RecoilMm:0} mm, {(Fluted ? "fluted" : "plain")} barrel, fixed groups [{string.Join(",", FixedGroups)}]";
    }

    /// <summary>[Autocannon] config section: the rate-of-fire limits.</summary>
    internal static class AutocannonRules
    {
        public const int MinRpm = 30;
        internal static ConfigEntry<float> CycleAt20, CycleExponent, RecoilReturnSpeed;
        internal static ConfigEntry<float> GasFactor, ReferenceCase, ReferenceVelocity, ImpulseExponent;
        internal static ConfigEntry<bool> HeatEnabled;
        internal static ConfigEntry<float> HeatScale, CoolAt20, HeatHardLimit, FlutedCooling, BurstSeconds, BurstPause, HeatSpread;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Autocannon";
            CycleAt20 = config.Bind(s, "Cycle time at 20 mm (s)", 0.05f,
                "Shortest time between shots of a 20 mm fixed autocannon (0.05 s = 1200 rpm).");
            CycleExponent = config.Bind(s, "Cycle time calibre exponent", 1.5f,
                "The shortest cycle time grows with (calibre / 20 mm) to this power.");
            RecoilReturnSpeed = config.Bind(s, "Recoil speed (m/s)", 2f,
                "Average speed of a recoiling barrel through its recoil and return; each shot adds 2 x recoil length / this to the cycle.");
            GasFactor = config.Bind(s, "Propellant gas velocity factor", 1.5f,
                "Recoil impulse = projectile mass x muzzle velocity + propellant mass x muzzle velocity x this (the powder gas leaves faster than the shell).");
            ReferenceCase = config.Bind(s, "Reference case length (calibres)", 5.5f,
                "The round the base cycle time is set for has a case this many calibres long (20x110 mm = 5.5).");
            ReferenceVelocity = config.Bind(s, "Reference muzzle velocity (m/s)", 850f,
                "The round the base cycle time is set for leaves the muzzle at this speed.");
            ImpulseExponent = config.Bind(s, "Recoil impulse exponent", 0.5f,
                "The cycle time is multiplied by (recoil impulse / the reference round's impulse at the same calibre) to this power. 0 = propellant has no effect.");
            HeatEnabled = config.Bind(s, "Barrel heat", true,
                "Autocannon barrels heat up as they fire. Heat 1 is the soft limit; from the hard limit the gun shoots at its widest spread until it has cooled back to 1.");
            HeatScale = config.Bind(s, "Heat per shot scale", 4f,
                "Heat added by one shot = this x propellant mass / barrel mass. A balance value, not real data.");
            CoolAt20 = config.Bind(s, "Barrel cooling time at 20 mm (s)", 60f,
                "Time for a 20 mm barrel's heat to fall to about a third. Grows with the square root of the calibre.");
            HeatHardLimit = config.Bind(s, "Heat hard limit", 1.5f,
                "The barrel gets no hotter than this. Once it is reached the gun keeps its widest spread until it has cooled to 1.");
            // Rebalanced: the old defaults give way to the new ones.
            if (Math.Abs(HeatScale.Value - 10f) < 1e-3f) HeatScale.Value = 4f;
            if (Math.Abs(CoolAt20.Value - 30f) < 1e-3f) CoolAt20.Value = 60f;
            FlutedCooling = config.Bind(s, "Fluted barrel cooling factor", 0.36f,
                "A fluted barrel's cooling time is multiplied by this. It also has half the mass, so each shot heats it twice as much.");
            HeatSpread = config.Bind(s, "Heat spread at hard limit (deg)", 0.4f,
                "Past the soft heat limit each shot is thrown off by up to this angle, growing from 0 at the soft limit to this at the hard limit.");
            BurstSeconds = config.Bind(s, "AI burst length (s)", 1.5f,
                "AI gunners fire an autocannon in bursts of rate of fire x this, at least 3 rounds.");
            BurstPause = config.Bind(s, "AI burst pause (s)", 1f,
                "Pause between an AI gunner's bursts. Longer while the barrel is past the soft heat limit.");
        }

        // ---------------------------------------------------------------------------------- barrel heat (game balance)

        /// <summary>A plain steel tube one calibre thick over the barrel's length; a fluted barrel has half of it.</summary>
        internal static float BarrelMassKg(CannonBlueprint blueprint, AutocannonSettings s)
        {
            float cal = Math.Max(1f, blueprint.Caliber) / 1000f;
            float length = Math.Max(cal * 10f, blueprint.BarrelLength / 1000f);
            float mass = 7850f * MathF.PI * 0.75f * cal * cal * length;
            return s != null && s.Fluted ? mass * 0.5f : mass;
        }

        /// <summary>Heat one shot adds (1 = the soft limit).</summary>
        internal static float HeatPerShot(CannonBlueprint blueprint, ShellSlotBlueprint slot, AutocannonSettings s)
        {
            if (blueprint == null) return 0f;
            float caseFactor = 1f;
            try { if (slot != null) caseFactor = NeckedCase.MassFactor(slot); } catch { }
            float propellant = PropellantMassKg(Math.Max(1f, blueprint.Caliber), blueprint.PropellantLength) * caseFactor;
            return Math.Max(0f, HeatScale?.Value ?? 4f) * propellant / Math.Max(0.01f, BarrelMassKg(blueprint, s));
        }

        /// <summary>Cooling time constant (s): heat falls by e in this time.</summary>
        internal static float CoolSeconds(CannonBlueprint blueprint, AutocannonSettings s)
        {
            if (blueprint == null) return 60f;
            float t = Math.Max(0.5f, CoolAt20?.Value ?? 60f) * MathF.Sqrt(Math.Max(1f, blueprint.Caliber) / 20f);
            if (s != null && s.Fluted) t *= Math.Clamp(FlutedCooling?.Value ?? 0.36f, 0.05f, 1f);
            return t;
        }

        /// <summary>The rate of fire the barrel can hold for ever without passing the soft limit.</summary>
        internal static int SustainedRpm(CannonBlueprint blueprint, ShellSlotBlueprint slot, AutocannonSettings s)
        {
            int fires = EffectiveRpm(blueprint, slot, s);
            if (HeatEnabled != null && !HeatEnabled.Value) return fires;
            float perShot = HeatPerShot(blueprint, slot, s);
            if (perShot <= 0f) return fires;
            if (perShot >= 0.999f) return 0;
            // Steady state: the peak after each shot is perShot / (1 - e^(-T / tau)) = 1.
            float interval = -CoolSeconds(blueprint, s) * MathF.Log(1f - perShot);
            return Math.Min(fires, (int)MathF.Floor(60f / Math.Max(1e-3f, interval)));
        }

        /// <summary>Rounds in one AI burst at this rate of fire.</summary>
        internal static int BurstRounds(int rpm) =>
            Math.Max(3, (int)MathF.Round(rpm / 60f * Math.Max(0.1f, BurstSeconds?.Value ?? 1.5f)));

        // The game's own round masses (CannonBlueprint / LoadTask): projectile 1.59e-5 x cal^3 kg, propellant a
        // cylinder of the calibre and case length at 1150 kg/m3.
        private static float ProjectileMassKg(float calibreMm) => MathF.Pow(calibreMm, 3f) * 1.59e-5f;
        private static float PropellantMassKg(float calibreMm, float caseMm) =>
            MathF.Pow(calibreMm * 0.0005f, 2f) * MathF.PI * caseMm * 0.001f * 1150f;

        private static float Impulse(float projectileKg, float propellantKg, float velocity) =>
            (projectileKg + Math.Max(0f, GasFactor?.Value ?? 1.5f) * propellantKg) * velocity;

        /// <summary>
        /// Recoil impulse (N s) of one shot: the projectile plus the powder gas, both at the cannon's muzzle
        /// velocity (necked cases burn more powder and fire faster).
        /// </summary>
        internal static float RecoilImpulse(CannonBlueprint blueprint, ShellSlotBlueprint slot)
        {
            if (blueprint == null) return 0f;
            float cal = Math.Max(1f, blueprint.Caliber);
            float v = 0f;
            try { v = blueprint.MuzzleVelocity; } catch { }
            if (!(v > 1f)) v = ReferenceVelocity?.Value ?? 850f;
            float caseFactor = 1f;
            try
            {
                if (slot != null)
                {
                    v *= NeckedCase.VelocityFactor(slot, blueprint);
                    caseFactor = NeckedCase.MassFactor(slot);
                }
            }
            catch { }
            return Impulse(ProjectileMassKg(cal), PropellantMassKg(cal, blueprint.PropellantLength) * caseFactor, v);
        }

        /// <summary>Impulse of the reference round of this calibre.</summary>
        internal static float ReferenceImpulse(float calibreMm)
        {
            float cal = Math.Max(1f, calibreMm);
            return Impulse(ProjectileMassKg(cal), PropellantMassKg(cal, cal * Math.Max(0.5f, ReferenceCase?.Value ?? 5.5f)),
                Math.Max(50f, ReferenceVelocity?.Value ?? 850f));
        }

        /// <summary>How much this cannon's recoil slows its cycle (1 = the reference round).</summary>
        internal static float ImpulseFactor(CannonBlueprint blueprint, ShellSlotBlueprint slot)
        {
            if (blueprint == null) return 1f;
            float reference = ReferenceImpulse(blueprint.Caliber);
            float impulse = RecoilImpulse(blueprint, slot);
            if (!(reference > 0f) || !(impulse > 0f)) return 1f;
            return MathF.Pow(Math.Clamp(impulse / reference, 0.1f, 20f), Math.Max(0f, ImpulseExponent?.Value ?? 0.5f));
        }

        /// <summary>Shortest cycle time (s) of a gun of this calibre, mechanism, recoil length and round.</summary>
        internal static float CycleSeconds(float calibreMm, bool recoiling, float recoilMm, float impulseFactor = 1f)
        {
            float baseCycle = Math.Max(0.005f, CycleAt20?.Value ?? 0.05f) *
                              MathF.Pow(Math.Max(1f, calibreMm) / 20f, CycleExponent?.Value ?? 1.5f);
            float recoil = recoiling ? 2f * recoilMm / 1000f / Math.Max(0.05f, RecoilReturnSpeed?.Value ?? 2f) : 0f;
            return (baseCycle + recoil) * Math.Max(0.05f, impulseFactor);
        }

        /// <summary>Highest rate of fire (rpm, rounded down to 5) for these settings.</summary>
        internal static int MaxRpm(float calibreMm, bool recoiling, float recoilMm, float impulseFactor = 1f)
        {
            float rpm = 60f / Math.Max(1e-3f, CycleSeconds(calibreMm, recoiling, recoilMm, impulseFactor));
            int r = (int)Math.Floor(rpm / AutocannonSettings.RpmStep) * AutocannonSettings.RpmStep;
            return Math.Max(MinRpm, r);
        }

        internal static int MaxRpm(CannonBlueprint blueprint, ShellSlotBlueprint slot, AutocannonSettings s)
        {
            if (blueprint == null || s == null) return MinRpm;
            return MaxRpm(blueprint.Caliber, s.Recoiling(Autocannons.GroupCount(blueprint)), s.RecoilMm, ImpulseFactor(blueprint, slot));
        }

        /// <summary>The rate the gun actually fires at: the desired rate, held to its maximum.</summary>
        internal static int EffectiveRpm(CannonBlueprint blueprint, ShellSlotBlueprint slot, AutocannonSettings s)
        {
            if (blueprint == null || s == null) return MinRpm;
            return Math.Clamp(s.Rpm, MinRpm, MaxRpm(blueprint, slot, s));
        }
    }
}
