using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Blueprints;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;

namespace AmmoOverhaul
{
    /// <summary>A penetrator material for APDS and APFSDS rods (design section 2).</summary>
    internal sealed class RodMaterial
    {
        public string Key, Label;
        public float Density;       // g/cm3
        public float A, S;          // Lanz-Odermatt coefficient and strength term (GPa)
        public float Brittleness, Bending;
        public float DemarreK = 1f;  // APDS: de Marre K on the core (War Thunder's APDS rule)
        /// <summary>Not offered for APFSDS (too brittle for a long dart); a saved APFSDS rod of it loads as tungsten alloy.</summary>
        public bool NoApfsds;

        internal static readonly RodMaterial[] All =
        {
            new RodMaterial { Key = "steel", Label = "Steel", Density = 7.85f, A = 1.104f, S = 17.03f, Brittleness = 0f, Bending = 0.8f, DemarreK = 0.8f },
            new RodMaterial { Key = "steelCarbide", Label = "Steel/Tungsten", Density = 9.0f, A = 1.0f, S = 10.3f, Brittleness = 0.30f, Bending = 0.8f, DemarreK = 1.0f },
            new RodMaterial { Key = "tungstenCarbide", Label = "Tungsten carbide", Density = 15.0f, A = 0.90f, S = 20f, Brittleness = 0.10f, Bending = 0f, DemarreK = 1.32f, NoApfsds = true },
            new RodMaterial { Key = "tungsten", Label = "Tungsten", Density = 17.6f, A = 0.994f, S = 25.0f, Brittleness = 0f, Bending = 0f, DemarreK = 1.1f },
            new RodMaterial { Key = "du", Label = "DU", Density = 18.6f, A = 0.825f, S = 17.66f, Brittleness = 0f, Bending = 0f, DemarreK = 1.15f },
        };

        internal static readonly string[] Labels = Array.ConvertAll(All, m => m.Label);

        /// <summary>The material's key in tech-dates.txt.</summary>
        internal static string EraKey(int i) => i switch { 0 => "rod.steel", 1 => "rod.steelw", 2 => "rod.wc", 3 => "rod.tungsten", _ => "rod.du" };

        /// <summary>
        /// The materials offered for this round type, as indices into All. era: only those invented by the design's era,
        /// plus keep (the rod's own, so a loaded design shows it); the penetration simulator lists them all.
        /// </summary>
        internal static int[] Offered(int kind, bool era = false, int keep = -1)
        {
            var list = new List<int>();
            for (int i = 0; i < All.Length; i++)
            {
                if (kind == AmmoKinds.APFSDS && All[i].NoApfsds) continue;
                if (era && i != keep && !Gatecrasher.Shared.TechDates.Available(EraKey(i))) continue;
                list.Add(i);
            }
            if (list.Count == 0) list.Add(kind == AmmoKinds.APFSDS ? 3 : 0);
            return list.ToArray();
        }

        internal static string[] LabelsFor(int kind, bool era = false, int keep = -1) => Array.ConvertAll(Offered(kind, era, keep), i => All[i].Label);

        /// <summary>The dropdown entry of a material (0 if it is not offered).</summary>
        internal static int Entry(int kind, int material, bool era = false) => Math.Max(0, Array.IndexOf(Offered(kind, era, material), material));

        /// <summary>The material of a dropdown entry.</summary>
        internal static int FromEntry(int kind, int entry, bool era = false, int keep = -1)
        {
            var o = Offered(kind, era, keep);
            return o[Math.Clamp(entry, 0, o.Length - 1)];
        }

        internal static int IndexOf(string key)
        {
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i].Key, key, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }

    /// <summary>[Kinetic rods] and [HEAT-FS] config sections.</summary>
    internal static class RodConfig
    {
        internal static ConfigEntry<float> DragK, SabotK, FinMass125, SheathShare, VelocityExponent, ApdsFactor, ApdsTipCalibres, ApfsdsTipCalibres;
        internal static ConfigEntry<float> RicochetBounce;
        internal static ConfigEntry<float> HeatFsCalibres, HeatFsRic0, HeatFsRic50, HeatFsRic100, HeatFsMassMultiplier;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Kinetic rods";
            DragK = config.Bind(s, "Drag coefficient", 7.15e-3f, "APDS and APFSDS in flight: deceleration = this x speed^2 x rod diameter (m) / flight mass (kg).");
            SabotK = config.Bind(s, "Sabot mass coefficient", 450f, "Sabot mass (kg) = this x calibre (m)^2 x rod length (m). Fired with the round, dropped at the muzzle.");
            FinMass125 = config.Bind(s, "APFSDS fin and cap mass at 125 mm (kg)", 0.9f, "Fins, tail and ballistic cap; scales with calibre cubed.");
            SheathShare = config.Bind(s, "APDS sheath share", 0.5f, "APDS core sheath and tip: flight mass = core mass x (1 + this).");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 0.5f, "Muzzle velocity = the cannon's x (launch mass / AP mass)^-this.");
            ApheConfig.RemoveOrphan(config, s, "APDS penetration factor");
            ApdsFactor = config.Bind(s, "APDS penetration multiplier", 1.0f,
                "APDS penetration = de Marre on the core (K by material, effective mass core + 0.75 x sheath) x this.");
            ApdsTipCalibres = config.Bind(s, "APDS round length over the core (calibres)", 1.65f, "Projectile length in the rack = core length + this (sabot base and windshield; M392 is 2.6 calibres).");
            if (Math.Abs(ApdsTipCalibres.Value - 1.0f) < 1e-4f) ApdsTipCalibres.Value = 1.65f;   // the old default: real APDS is longer
            ApfsdsTipCalibres = config.Bind(s, "APFSDS round length over the rod (calibres)", 0.5f, "Projectile length in the rack = rod length + this.");
            ApheConfig.RemoveOrphan(config, s, "Ricochet plate strength (GPa)"); // ricochet: War Thunder's tables (ShellRicochet)
            ApheConfig.RemoveOrphan(config, s, "Ricochet band (deg)");
            RicochetBounce = config.Bind(s, "Ricochet bounce", 0.15f, "Share of the speed into the plate kept on a ricochet.");

            const string h = "HEAT-FS";
            HeatFsCalibres = config.Bind(h, "Penetration (calibres)", 3.9f,
                "Default jet penetration at the plate = calibre x this x cube root of the filler ratio; each cannon sets its own with Jet (cal).");
            HeatFsMassMultiplier = config.Bind(h, "Projectile mass multiplier", 0.59f,
                "HEAT-FS projectile mass = the cannon's AP projectile mass x this; the muzzle velocity follows it (HEAT's mass exponent).");
            HeatFsRic0 = config.Bind(h, "Ricochet chance 0% at or below (deg)", 65f, "");
            HeatFsRic50 = config.Bind(h, "Ricochet chance 50% at (deg)", 72f, "");
            HeatFsRic100 = config.Bind(h, "Ricochet chance 100% at or above (deg)", 77f, "");
        }

        internal static float HeatFsPenetrationMm(float calibreM, float fillerRatio = 1f, float jetCal = 0f) =>
            Math.Max(0f, calibreM * 1000f * (jetCal > 0f ? jetCal : HeatFsCalibres?.Value ?? 3.9f) * MathF.Cbrt(Math.Max(0.01f, fillerRatio)));

        internal static float HeatFsRicochetChance(float angle)
        {
            float a = HeatFsRic0.Value, b = HeatFsRic50.Value, c = HeatFsRic100.Value;
            if (angle <= a) return 0f;
            if (angle >= c) return 1f;
            if (angle <= b) return b > a ? 0.5f * (angle - a) / (b - a) : 0.5f;
            return c > b ? 0.5f + 0.5f * (angle - b) / (c - b) : 1f;
        }
    }

    /// <summary>The player's rod settings for one round type of one shell size.</summary>
    internal sealed class RodSettings
    {
        public float DiameterCal, LengthCal;
        public int Material;

        internal static RodSettings Default(int kind) => kind == AmmoKinds.APDS
            ? new RodSettings { DiameterCal = 0.6f, LengthCal = 0.95f, Material = 0 }
            : new RodSettings { DiameterCal = 0.22f, LengthCal = 4.5f, Material = 0 };

        internal static (float dMin, float dMax, float lMin, float lMax, float rMin, float rMax) Limits(int kind) => kind == AmmoKinds.APDS
            ? (0.30f, 0.70f, 0.4f, 5.0f, 0.8f, 12f)
            : (0.12f, 0.40f, 1.5f, 7.0f, 8f, 35f);

        internal void Clamp(int kind)
        {
            var l = Limits(kind);
            if (float.IsNaN(DiameterCal)) DiameterCal = Default(kind).DiameterCal;
            if (float.IsNaN(LengthCal)) LengthCal = Default(kind).LengthCal;
            DiameterCal = Math.Clamp(DiameterCal, l.dMin, l.dMax);
            LengthCal = Math.Clamp(LengthCal, l.lMin, l.lMax);
            Material = Math.Clamp(Material, 0, RodMaterial.All.Length - 1);
            if (kind == AmmoKinds.APFSDS && RodMaterial.All[Material].NoApfsds) Material = Math.Max(0, RodMaterial.IndexOf("tungsten"));
        }

        internal RodSettings Copy() => (RodSettings)MemberwiseClone();

        public JsonObject ToJson() => new JsonObject
        {
            ["diameter"] = Math.Round(DiameterCal, 4),
            ["length"] = Math.Round(LengthCal, 4),
            ["material"] = RodMaterial.All[Math.Clamp(Material, 0, RodMaterial.All.Length - 1)].Key,
        };

        public static RodSettings FromJson(JsonObject o, int kind)
        {
            var s = Default(kind);
            if (o == null) return s;
            try { if (o["diameter"] is JsonValue v) s.DiameterCal = (float)v.GetValue<double>(); } catch { }
            try { if (o["length"] is JsonValue v) s.LengthCal = (float)v.GetValue<double>(); } catch { }
            try { if (o["material"] is JsonValue v) { int i = RodMaterial.IndexOf(v.GetValue<string>()); if (i >= 0) s.Material = i; } } catch { }
            s.Clamp(kind);
            return s;
        }
    }

    /// <summary>A rod round at a given calibre: masses, speed, penetration and slope rule (design sections 3-5).</summary>
    internal sealed class RodSpec
    {
        public int Kind;
        public float CalibreM;
        public RodSettings Settings;
        public RodMaterial Material => RodMaterial.All[Math.Clamp(Settings.Material, 0, RodMaterial.All.Length - 1)];

        internal static RodSpec Of(int kind, float calibreM, RodSettings settings) =>
            new RodSpec { Kind = kind, CalibreM = Math.Max(0.001f, calibreM), Settings = (settings ?? RodSettings.Default(kind)).Copy() };

        public float DiameterM => Settings.DiameterCal * CalibreM;

        /// <summary>Rod length after the length / diameter clamp.</summary>
        public float LengthM
        {
            get
            {
                var l = RodSettings.Limits(Kind);
                float d = DiameterM;
                return Math.Clamp(Settings.LengthCal * CalibreM, l.rMin * d, l.rMax * d);
            }
        }

        public float LengthOverDiameter => LengthM / Math.Max(1e-6f, DiameterM);

        public float RodMassKg => Material.Density * 1000f * MathF.PI / 4f * DiameterM * DiameterM * LengthM;

        public float FlightMassKg => Kind == AmmoKinds.APFSDS
            ? RodMassKg + Math.Max(0f, RodConfig.FinMass125?.Value ?? 0.9f) * MathF.Pow(CalibreM / 0.125f, 3f)
            : RodMassKg * (1f + Math.Max(0f, RodConfig.SheathShare?.Value ?? 0.15f));

        /// <summary>
        /// Sabot mass: the coefficient x calibre^2 x rod length, times the share of the bore the sabot fills
        /// around the rod (a thicker rod leaves less sabot), against the default rod (where the factor is 1).
        /// </summary>
        public float SabotMassKg
        {
            get
            {
                float d = Settings.DiameterCal, d0 = RodSettings.Default(Kind).DiameterCal;
                float annulus = Math.Max(0.05f, 1f - d * d) / Math.Max(0.05f, 1f - d0 * d0);
                return Math.Max(0f, RodConfig.SabotK?.Value ?? 450f) * CalibreM * CalibreM * LengthM * annulus;
            }
        }

        public float LaunchMassKg => FlightMassKg + SabotMassKg;

        /// <summary>Weight per length (kg/m) for the composite rule.</summary>
        public float Lambda => RodMassKg / Math.Max(1e-4f, LengthM);

        /// <summary>Length of the projectile (rod + tip, fins or sheath) in the rack, metres.</summary>
        public float ProjectileLengthM => LengthM + CalibreM * Math.Max(0f, Kind == AmmoKinds.APDS
            ? RodConfig.ApdsTipCalibres?.Value ?? 1.65f : RodConfig.ApfsdsTipCalibres?.Value ?? 0.5f);

        /// <summary>Launch mass over the gun's AP mass -> muzzle velocity factor.</summary>
        public float VelocityMultiplier(float apMassKg)
        {
            if (apMassKg <= 0f) return 1f;
            float x = RodConfig.VelocityExponent?.Value ?? 0.5f;
            return Math.Clamp(MathF.Pow(LaunchMassKg / apMassKg, -x), 0.1f, 4f);
        }

        /// <summary>APDS: de Marre counts the core up to this length over diameter; longer cores follow the long-rod equation.</summary>
        internal const float ApdsDemarreMaxLd = 2.5f, ApdsLongRodFactor = 1.4f;

        /// <summary>
        /// Penetration at 0 deg (mm). APFSDS: Lanz-Odermatt. APDS: the larger of de Marre on the core
        /// (War Thunder's rule, 100 K (v/1900)^1.43 m_eff^0.71 / (d/100)^1.07, m_eff = core + 0.75 x sheath, the core
        /// counted up to L/D 2.5) and the long-rod equation x 1.4; both x the APDS multiplier.
        /// </summary>
        public float PenetrationMm(float speed)
        {
            var m = Material;
            if (Kind == AmmoKinds.APDS)
            {
                float share = Math.Min(1f, ApdsDemarreMaxLd / Math.Max(1e-4f, LengthOverDiameter));
                float core = RodMassKg * share, sheath = Math.Max(0f, FlightMassKg - RodMassKg) * share;
                float meff = core + 0.75f * sheath;
                float demarre = 100f * m.DemarreK * MathF.Pow(Math.Max(1f, speed) / 1900f, 1.43f) * MathF.Pow(Math.Max(1e-4f, meff), 0.71f)
                                / MathF.Pow(Math.Max(0.1f, DiameterM * 1000f) / 100f, 1.07f);
                return Math.Max(0f, Math.Max(demarre, LongRodMm(speed) * ApdsLongRodFactor) * Math.Max(0f, RodConfig.ApdsFactor?.Value ?? 1f));
            }
            return LongRodMm(speed);
        }

        private float LongRodMm(float speed)
        {
            var m = Material;
            float lmm = LengthM * 1000f;
            float ld = LengthOverDiameter;
            float x = 0.283f + 0.0656f * ld;
            float coth = 1f / MathF.Tanh(x);
            float v = Math.Max(1f, speed) / 1000f;
            float p = m.A * lmm * coth * MathF.Sqrt(m.Density / 7.85f) * MathF.Exp(-m.S / (m.Density * v * v));
            return Math.Max(0f, p);
        }

        /// <summary>The slope exponent e: thickest plate at angle = P0 x cos^e.</summary>
        public float SlopeExponent
        {
            get
            {
                var m = Material;
                float s = Math.Clamp((10f - LengthOverDiameter) / 6f, 0f, 1f);
                float f = m.Density / 7.85f * Settings.DiameterCal * Settings.DiameterCal;
                float e = 0.79f + 0.40f * s + m.Brittleness + m.Bending * MathF.Log(0.12f / Math.Max(1e-4f, f));
                return Math.Clamp(e, 0.5f, 3f);
            }
        }

        /// <summary>Speed after flying this far (the drag rule above).</summary>
        public float SpeedAt(float v0, float rangeM)
        {
            float k = Math.Max(0f, RodConfig.DragK?.Value ?? 7.15e-3f) * DiameterM / Math.Max(0.01f, FlightMassKg);
            // dv/dx = -k v  =>  v = v0 exp(-k x)
            return v0 * MathF.Exp(-k * Math.Max(0f, rangeM));
        }

        public override string ToString() =>
            $"{Material.Label} {DiameterM * 1000f:0.#} x {LengthM * 1000f:0} mm (L/D {LengthOverDiameter:0.#}), rod {RodMassKg:0.##} kg, " +
            $"flight {FlightMassKg:0.##} kg, launch {LaunchMassKg:0.##} kg, slope exponent {SlopeExponent:0.##}";
    }

    /// <summary>
    /// Rod settings stored on the shell slot blueprint (one shell size of the vehicle), saved as the
    /// "ammoOverhaul" key of that blueprint. Racks and projectile types belong to the shell slot, so
    /// the round's size and mass are the same in every rack and gun that uses it.
    /// </summary>
    internal static class RodData
    {
        private sealed class Entry
        {
            public ShellSlotBlueprint KeepAlive;
            public RodSettings Apds, Apfsds;
            public bool Bag;
            public bool TwoPiece;
            /// <summary>Propellant as a ratio of the straight case's (see NeckedCase.Charge): 0 = unset (1), infinity = the most the necked case holds.</summary>
            public float Propellant;
            /// <summary>Autocannon magazine style (Magazines.Style): 0 box, 1 shell tray, 2 drum.</summary>
            public int Magazine;
            /// <summary>Projectile length per round type as a ratio of the usual, where set (see ShellLength).</summary>
            public Dictionary<int, float> Lengths;
            /// <summary>APCR core size (calibres; 0 = the config core) and HEAT / HEAT-FS jet penetration (calibres).</summary>
            public float ApcrCoreDia, ApcrCoreLen;
            public Dictionary<int, float> Jets;
        }

        internal static (float dia, float len) ApcrCore(ShellSlotBlueprint slot)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) ? (e.ApcrCoreDia, e.ApcrCoreLen) : (0f, 0f); }
            catch { return (0f, 0f); }
        }

        internal static void SetApcrCore(ShellSlotBlueprint slot, float dia, float len)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.ApcrCoreDia = dia; e.ApcrCoreLen = len;
        }

        /// <summary>Jet penetration (calibres) of this HEAT type on the slot; 0 if unset (the config default).</summary>
        internal static float Jet(ShellSlotBlueprint slot, int kind)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) && e.Jets != null && e.Jets.TryGetValue(kind, out float j) ? j : 0f; }
            catch { return 0f; }
        }

        internal static void SetJet(ShellSlotBlueprint slot, int kind, float cal)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            (e.Jets ??= new Dictionary<int, float>())[kind] = cal;
        }

        /// <summary>Projectile length of this round type on the slot, as a ratio of the usual; 1 if unset.</summary>
        internal static float Length(ShellSlotBlueprint slot, int kind)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) && e.Lengths != null && e.Lengths.TryGetValue(kind, out float l) ? l : 1f; }
            catch { return 1f; }
        }

        internal static void SetLength(ShellSlotBlueprint slot, int kind, float ratio)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.Lengths ??= new Dictionary<int, float>();
            ratio = ShellLength.Clamp(ratio, kind);
            if (Math.Abs(ratio - 1f) < 1e-4f) e.Lengths.Remove(kind); else e.Lengths[kind] = ratio;
        }

        /// <summary>Separate-loading charges are cloth bags (two-piece APFSDS casings follow), not straight cases.</summary>
        internal static bool Bag(ShellSlotBlueprint slot)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) && e.Bag; } catch { return false; }
        }

        internal static void SetBag(ShellSlotBlueprint slot, bool bag)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.Bag = bag;
        }

        /// <summary>The gun fires two-piece rounds (projectile and charge loaded apart): its APFSDS case section holds charge too.</summary>
        internal static bool TwoPiece(ShellSlotBlueprint slot)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) && e.TwoPiece; } catch { return false; }
        }

        internal static void SetTwoPiece(ShellSlotBlueprint slot, bool on)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.TwoPiece = on;
        }

        /// <summary>Autocannon magazine style of this shell size (0 box, 1 shell tray, 2 drum).</summary>
        internal static int Magazine(ShellSlotBlueprint slot)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) ? e.Magazine : 0; } catch { return 0; }
        }

        internal static void SetMagazine(ShellSlotBlueprint slot, int style)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.Magazine = Math.Clamp(style, 0, 2);
        }

        /// <summary>The shell slot uses a necked (bottlenecked) case: its propellant is set above the straight case's.</summary>
        internal static bool Necked(ShellSlotBlueprint slot) => NeckedCase.IsNecked(slot);

        /// <summary>Propellant ratio as stored (0 = unset, infinity = the necked case's most); read it through NeckedCase.Charge.</summary>
        internal static float Propellant(ShellSlotBlueprint slot)
        {
            try { return slot != null && entries.TryGetValue(slot.Pointer, out var e) ? e.Propellant : 0f; } catch { return 0f; }
        }

        internal static void SetPropellant(ShellSlotBlueprint slot, float ratio)
        {
            if (slot == null) return;
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            e.Propellant = Math.Abs(ratio - 1f) < 1e-4f ? 0f : ratio;
        }

        private static readonly Dictionary<IntPtr, Entry> entries = new();

        internal static RodSettings For(ShellSlotBlueprint slot, int kind)
        {
            if (slot == null) return RodSettings.Default(kind);
            if (!entries.TryGetValue(slot.Pointer, out var e)) return RodSettings.Default(kind);
            return (kind == AmmoKinds.APDS ? e.Apds : e.Apfsds) ?? RodSettings.Default(kind);
        }

        internal static void Set(ShellSlotBlueprint slot, int kind, RodSettings s)
        {
            if (slot == null || s == null) return;
            s.Clamp(kind);
            if (!entries.TryGetValue(slot.Pointer, out var e)) entries[slot.Pointer] = e = new Entry { KeepAlive = slot };
            if (kind == AmmoKinds.APDS) e.Apds = s.Copy(); else e.Apfsds = s.Copy();
        }

        internal static RodSpec Spec(ShellSlotBlueprint slot, int kind)
        {
            float cal = 0.075f;
            try { if (slot != null) cal = slot.Diameter / 1000f; } catch { }
            return RodSpec.Of(kind, cal, For(slot, kind));
        }

        internal static string Serialize(ShellSlotBlueprint slot)
        {
            if (slot == null || !entries.TryGetValue(slot.Pointer, out var e) || (e.Apds == null && e.Apfsds == null && e.Propellant == 0f && !e.Bag && !e.TwoPiece && e.Magazine == 0 && (e.Lengths == null || e.Lengths.Count == 0) && e.ApcrCoreDia <= 0f && e.ApcrCoreLen <= 0f && (e.Jets == null || e.Jets.Count == 0))) return null;
            var root = new JsonObject { ["v"] = 1 };
            if (e.Propellant != 0f)
            {
                float charge = NeckedCase.Charge(slot);
                if (Math.Abs(charge - 1f) > 1e-4f) root["propellant"] = Math.Round(charge, 3);
            }
            if (e.Bag) root["bag"] = true;
            if (e.TwoPiece) root["twoPiece"] = true;
            if (e.Magazine != 0) root["magazine"] = e.Magazine;
            if (e.Apds != null) root["apds"] = e.Apds.ToJson();
            if (e.Apfsds != null) root["apfsds"] = e.Apfsds.ToJson();
            if (e.Lengths != null && e.Lengths.Count > 0)
            {
                var len = new JsonObject();
                foreach (var kv in e.Lengths) len[AmmoKinds.Label(kv.Key)] = Math.Round(kv.Value, 2);
                root["lengthRatio"] = len;
            }
            if (e.ApcrCoreDia > 0f || e.ApcrCoreLen > 0f)
                root["apcrCore"] = new JsonObject { ["d"] = Math.Round(e.ApcrCoreDia, 2), ["l"] = Math.Round(e.ApcrCoreLen, 2) };
            if (e.Jets != null && e.Jets.Count > 0)
            {
                var jet = new JsonObject();
                foreach (var kv in e.Jets) jet[AmmoKinds.Label(kv.Key)] = Math.Round(kv.Value, 2);
                root["jet"] = jet;
            }
            return root.ToJsonString();
        }

        internal static void Deserialize(ShellSlotBlueprint slot, string text)
        {
            if (slot == null) return;
            if (string.IsNullOrEmpty(text)) { entries.Remove(slot.Pointer); return; }
            JsonObject root = null;
            try { root = JsonNode.Parse(text) as JsonObject; } catch { }
            var e = new Entry { KeepAlive = slot };
            if (root?["apds"] is JsonObject a) e.Apds = RodSettings.FromJson(a, AmmoKinds.APDS);
            if (root?["apfsds"] is JsonObject f) e.Apfsds = RodSettings.FromJson(f, AmmoKinds.APFSDS);
            // Older saves: "necked": true was the necked case filled to the top.
            try { if (root?["necked"] is JsonValue n && n.GetValue<bool>()) e.Propellant = float.PositiveInfinity; } catch { }
            try { if (root?["propellant"] is JsonValue pr) e.Propellant = (float)pr.GetValue<double>(); } catch { }
            try { if (root?["bag"] is JsonValue g) e.Bag = g.GetValue<bool>(); } catch { }
            try { if (root?["twoPiece"] is JsonValue tp) e.TwoPiece = tp.GetValue<bool>(); } catch { }
            try { if (root?["magazine"] is JsonValue mg) e.Magazine = Math.Clamp((int)Math.Round(mg.GetValue<double>()), 0, 2); } catch { }
            if (root?["apcrCore"] is JsonObject core)
            {
                try { e.ApcrCoreDia = (float)core["d"].GetValue<double>(); } catch { }
                try { e.ApcrCoreLen = (float)core["l"].GetValue<double>(); } catch { }
            }
            if (root?["jet"] is JsonObject jets)
                foreach (var kv in jets)
                {
                    int kind = Array.IndexOf(AmmoKinds.Labels, kv.Key);
                    if (!AmmoKinds.IsHeat(kind)) continue;
                    try { (e.Jets ??= new Dictionary<int, float>())[kind] = (float)kv.Value.GetValue<double>(); } catch { }
                }
            // "lengthRatio": ratio of the usual length; "length" (first build): calibres, read as a ratio of 3.
            foreach (var (key, scale) in new[] { ("length", 1f / ShellLength.DefaultCal), ("lengthRatio", 1f) })
                if (root?[key] is JsonObject len)
                    foreach (var kv in len)
                    {
                        int kind = Array.IndexOf(AmmoKinds.Labels, kv.Key);
                        if (kind < 0 || !ShellLength.Applies(kind)) continue;
                        try { float l = ShellLength.Clamp((float)kv.Value.GetValue<double>() * scale); (e.Lengths ??= new Dictionary<int, float>())[kind] = l; } catch { }
                    }
            entries[slot.Pointer] = e;
        }

        [HarmonyPatch(typeof(ShellSlotBlueprint), nameof(ShellSlotBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(ShellSlotBlueprint __instance, IBlueprintSerializer info)
            {
                try
                {
                    string text = Serialize(__instance);
                    if (text == null) return;
                    info.AddValue(LauncherData.SaveKey, text);
                    Plugin.Verb($"Saved rod data of the {__instance.Diameter} mm shell: {text}");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Saving rod data failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(ShellSlotBlueprint), nameof(ShellSlotBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(ShellSlotBlueprint __instance, IBlueprintDeserializer info)
            {
                try
                {
                    string text = LauncherData.ReadOptionalString(info, LauncherData.SaveKey);
                    Deserialize(__instance, text);
                    if (text != null) Plugin.Verb($"Loaded rod data of the {__instance.Diameter} mm shell: {text}");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Loading rod data failed: {e.Message}"); }
            }
        }
    }

    /// <summary>
    /// The APDS, APFSDS and HEAT-FS entries of each shell slot. GUIDs are derived from the AP entry's,
    /// so saved racks keep pointing at them. Rods store the AP function list, HEAT-FS the AP + HE list
    /// (as HEAT); the GUID marks the type.
    /// </summary>
    internal static class RodShells
    {
        internal sealed class RodType
        {
            public int Kind;
            public RodSpec Spec;
            public float ApMassKg;
        }

        private static readonly Dictionary<string, (int kind, ShellSlotBlueprint slot)> byGuid = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, RodType> ById = new();
        internal static readonly Dictionary<int, ApheShells.ApheType> HeatFsById = new();

        internal static string DeriveGuid(string apGuid, int kind)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes($"AmmoOverhaul.{AmmoKinds.Label(kind)}:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        internal static int KindOfGuid(string guid) => guid != null && byGuid.TryGetValue(guid, out var v) ? v.kind : -1;

        internal static int KindOfGuid(Il2CppSystem.Guid guid)
        {
            try { return KindOfGuid(guid.ToString()); } catch { return -1; }
        }

        internal static ShellSlotBlueprint SlotOfGuid(Il2CppSystem.Guid guid)
        {
            try { return byGuid.TryGetValue(guid.ToString(), out var v) ? v.slot : null; } catch { return null; }
        }

        internal static int KindOfTypeId(int id) => ById.TryGetValue(id, out var r) ? r.Kind : HeatFsById.ContainsKey(id) ? AmmoKinds.HEATFS : -1;

        /// <summary>Adds the three entries to the shell slot if missing (called from EnsureAphe).</summary>
        internal static void Ensure(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null || list.Length == 0 || list[0] == null) return;
                string ap = list[0].ProjectileTypeGuid.ToString();
                ushort constant = 1800;
                foreach (var d in list[0].functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { constant = apDef.PenetratorConstant; break; }
                }
                var add = new List<ShellBlueprint>();
                foreach (int kind in new[] { AmmoKinds.APDS, AmmoKinds.APFSDS, AmmoKinds.HEATFS })
                {
                    string guid = DeriveGuid(ap, kind);
                    byGuid[guid] = (kind, slot);
                    bool present = false;
                    foreach (var e in list)
                        if (e != null && string.Equals(e.ProjectileTypeGuid.ToString(), guid, StringComparison.OrdinalIgnoreCase)) { present = true; break; }
                    if (present) continue;
                    var defs = kind == AmmoKinds.HEATFS
                        ? ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(constant, 0f, 0f, slot.PropellantLength)
                        : ShellSlotBlueprint.CreateAPShellFunctionDefinitions(constant, slot.PropellantLength);
                    add.Add(new ShellBlueprint(Il2CppSystem.Guid.Parse(guid), defs));
                }
                if (add.Count == 0) return;
                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + add.Count);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                for (int i = 0; i < add.Count; i++) grown[list.Length + i] = add[i];
                slot.generatedProjectileBlueprint = grown;
                Plugin.Verb($"Added {add.Count} rod / HEAT-FS shell(s) to {slot.Diameter} mm shell slot.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Could not add APDS / APFSDS / HEAT-FS to shell slot: {e}"); }
        }

        /// <summary>Velocity factor of a registered rod type (1 if it is not one).</summary>
        internal static float VelocityMultiplierOfType(int typeId) =>
            ById.TryGetValue(typeId, out var r) ? r.Spec.VelocityMultiplier(r.ApMassKg) : 1f;

        /// <summary>Launch mass over AP mass of a registered rod type (1 if it is not one).</summary>
        internal static float MassMultiplierOfType(int typeId) =>
            ById.TryGetValue(typeId, out var r) && r.ApMassKg > 0f ? r.Spec.LaunchMassKg / r.ApMassKg : 1f;
    }

    /// <summary>Game kinetic penetration formula (PenetrationUtils), used to turn the long-rod figure into a modifier.</summary>
    internal static class GamePen
    {
        internal static float Mm(float diameterM, float mass, float speed, ushort constant)
        {
            try { return Math.Max(0f, PenetrationUtils.ComputePenetration(diameterM * 1000f, mass, speed, constant)); }
            catch { return 0f; }
        }
    }
}
