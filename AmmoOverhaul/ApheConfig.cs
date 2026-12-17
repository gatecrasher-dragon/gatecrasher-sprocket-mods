using System.Collections.Generic;
using System;
using System.IO;
using BepInEx.Configuration;

namespace AmmoOverhaul
{
    /// <summary>
    /// Balancing values for the APHE round. All of them live in
    /// BepInEx\config\sprocket.ammooverhaul.cfg under [APHE] and are re-read whenever that file is
    /// saved, so they can be tuned while the game is running.
    /// </summary>
    internal static class ApheConfig
    {
        internal static ConfigEntry<float> MassMultiplier;
        internal static ConfigEntry<float> FillerMultiplier;
        internal static ConfigEntry<float> FillerCoefficient, FillerExponent;
        internal static ConfigEntry<float> PowerPerGram;
        internal static ConfigEntry<float> ArmingThicknessMm;
        internal static ConfigEntry<float> FuzeDelayMs;
        internal static ConfigEntry<int> FragmentCount;
        internal static ConfigEntry<float> FragmentMassGrams;
        internal static ConfigEntry<float> GurneyVelocity;
        internal static ConfigEntry<float> ShellVelocityCarried;
        internal static ConfigEntry<float> FragmentSpread;
        internal static ConfigEntry<float> BlastDamageMultiplier;
        internal static ConfigEntry<float> OverpressureCoefficient;
        internal static ConfigEntry<float> OverpressureExponent;
        internal static ConfigEntry<float> BlastRadiusCoefficient;

        internal static float BlastRadiusM(float fillerKg) =>
            Math.Max(0f, BlastRadiusCoefficient.Value) * MathF.Cbrt(Math.Max(0f, fillerKg));
        internal static ConfigEntry<float> ApPenetrationMultiplier;
        internal static ConfigEntry<float> VelocityExponent;
        private static ConfigEntry<int> configVersion;
        internal static bool MigrateV7, MigrateV8;
        private const int CurrentConfigVersion = 8;
        /// <summary>Set when this config predates v5: HeConfig moves an untouched HE mass multiplier to its new default.</summary>
        internal static bool MigrateMassV5;

        internal const string VelocityExponentNote =
            "Muzzle velocity = the cannon's vanilla muzzle velocity x (projectile mass multiplier ^ -this). " +
            "0.5 keeps the muzzle energy the same (x1.05 mass -> x0.976 velocity, x1.1 -> x0.953); 0 = no change. " +
            "The gun sight's range marks, the AI's aim and the cannon panel use the same velocity.";
        /// <summary>True when this config predates v4 (restocking could have been switched off by an overlay bug).</summary>
        internal static bool ResetRestockEnabled;

        private static FileSystemWatcher watcher;
        private static DateTime lastReload;

        internal static void Bind(ConfigFile config)
        {
            // Detect a config written by an older version before binding adds new entries.
            bool existing = false, versioned = false;
            try
            {
                if (File.Exists(config.ConfigFilePath))
                {
                    string text = File.ReadAllText(config.ConfigFilePath);
                    existing = text.Contains("[APHE]");
                    versioned = text.Contains("Config version");
                }
            }
            catch { }

            ApPenetrationMultiplier = config.Bind("AP", "Penetration multiplier", 1f,
                "Kinetic penetration of plain AP rounds x this (1.1 = +10%). Applied by lowering the penetrator " +
                "constant, so it also shows in the armour overlay. APHE is not affected.");

            const string s = "APHE";
            MassMultiplier = config.Bind(s, "Projectile mass multiplier", 1.0f,
                "APHE projectile mass = vanilla AP projectile mass x this. Filler scales with it, and the muzzle " +
                "velocity follows it (see Muzzle velocity mass exponent). Applies to newly started battles.");
            VelocityExponent = config.Bind(s, "Muzzle velocity mass exponent", 0.5f, VelocityExponentNote);
            FillerCoefficient = config.Bind(s, "Filler coefficient (g)", 12.9f,
                "Explosive filler (g) = coefficient x (shell mass kg ^ exponent) x Filler multiplier (fitted to War Thunder's " +
                "APHE-family shells). Defaults (12.9, 1.078): 2 kg -> 27 g (1.4%), 5 kg -> 73 g (1.5%), 20 kg -> 325 g (1.6%), " +
                "80 kg -> 1.43 kg (1.8%). A larger filler share costs penetration (War Thunder's table: 1.6% -> x0.93, 4% -> x0.75).");
            FillerExponent = config.Bind(s, "Filler exponent", 1.078f,
                "See Filler coefficient. 1 = filler in proportion to mass; below 1, heavy shells carry relatively less.");
            FillerMultiplier = config.Bind(s, "Filler multiplier", 1.0f,
                "Scales the filler from Filler coefficient / Filler exponent (1 = as given there).");
            PowerPerGram = config.Bind(s, "Blast power per gram of filler", 50f,
                "Explosive power = filler grams x this. For reference, vanilla HE shells used a power of 1000 " +
                "(an 88 mm APHE shell of about 10.8 kg carries about 84 g of filler).");
            ArmingThicknessMm = config.Bind(s, "Arming thickness (mm)", 15f,
                "Armour (line-of-sight mm) the shell must pass through before the fuze starts.");
            FuzeDelayMs = config.Bind(s, "Fuze delay (ms)", 1.25f,
                "Time between arming and detonation. The shell keeps travelling at its residual speed meanwhile.");
            FragmentCount = config.Bind(s, "Fragment count", 40,
                "Number of shell-body fragments simulated at detonation (each runs the game's penetration simulation).");
            FragmentMassGrams = config.Bind(s, "Fragment mass (g)", 20f,
                "Mass of each simulated shell-body fragment, in grams (steel, roughly spherical). Heavier fragments " +
                "penetrate more armour. 20 g fragments go through roughly 8-30 mm depending on speed.");
            GurneyVelocity = config.Bind(s, "Gurney velocity (m/s)", 2400f,
                "Explosive energy constant. Fragment burst speed = this x sqrt(C/M / (1 + C/2M)), C = filler, M = body.");
            ShellVelocityCarried = config.Bind(s, "Shell velocity carried by fragments", 1.0f,
                "Fraction of the shell's residual velocity that fragments keep (they fly on in a forward cone).");
            FragmentSpread = config.Bind(s, "Fragment spread multiplier", 2.0f,
                "Widens (above 1) or narrows (below 1) the cone fragments fly out in, by scaling the sideways part " +
                "of the blast velocity. The forward speed is unchanged.");
            BlastDamageMultiplier = config.Bind(s, "Blast damage multiplier", 1.0f,
                "Scales the vanilla HE pressure damage applied at detonation (power / distance^2). 0 = fragments only.");
            OverpressureCoefficient = config.Bind(s, "Overpressure coefficient", 1.1666f,
                "Overpressure = the thickest armour (effective mm) the blast can damage through. " +
                "Overpressure (mm) = coefficient x (filler grams ^ exponent). Defaults: 50 g -> 3.5 mm, 250 g -> 5.5 mm.");
            OverpressureExponent = config.Bind(s, "Overpressure exponent", 0.2808f,
                "How fast overpressure grows with filler mass (see Overpressure coefficient).");
            BlastRadiusCoefficient = config.Bind(s, "Blast radius coefficient", 3f,
                "Furthest the blast reaches (m) = coefficient x cube root of filler kg (blast scaling, as for HE and HEAT). " +
                "Defaults: 50 g -> 1.1 m, 122 g (a 100 mm shell of about 17 kg) -> 1.5 m, 460 g -> 2.3 m. " +
                "Never more than the vanilla sqrt(power / 10).");
            RemoveOrphan(config, s, "Blast blocked by armour (mm)");
            RemoveOrphan(config, s, "Fragment mass fraction");

            configVersion = config.Bind("Internal", "Config version", existing && !versioned ? 1 : CurrentConfigVersion,
                "Used to migrate balance values between mod versions. Do not edit.");
            if (configVersion.Value < 2)
            {
                // v2 balance pass: half the fragments, half the blast power, fuze at half the distance.
                // Applied relative to whatever the user had, so their own tuning keeps its proportions.
                FragmentCount.Value = Math.Max(1, (int)Math.Round(FragmentCount.Value / 2.0));
                PowerPerGram.Value /= 2f;
                FuzeDelayMs.Value /= 2f;
                configVersion.Value = 2;
                Plugin.Logger.LogInfo($"Config migrated to v2 balance: {Describe()}");
            }
            if (configVersion.Value < 3)
            {
                // v3: the fragment nerf moved from the blast to the initial penetration spall; undo v2's halving.
                FragmentCount.Value *= 2;
                configVersion.Value = 3;
                Plugin.Logger.LogInfo($"Config migrated to v3: {Describe()}");
            }
            if (configVersion.Value < 4)
            {
                // v4: 0.3.0 switched restocking off when its on-screen ring failed to draw; turn it back on.
                ResetRestockEnabled = true;
                configVersion.Value = 4;
            }
            if (configVersion.Value < 5)
            {
                // v5 balance pass: APHE +5% and HE +10% projectile mass. Only an untouched 1.0 is changed.
                if (Math.Abs(MassMultiplier.Value - 1f) < 1e-4f) MassMultiplier.Value = 1.05f;
                MigrateMassV5 = true; // HE's entry is bound later, in HeConfig.Bind
                configVersion.Value = 5;
                Plugin.Logger.LogInfo($"Config migrated to v5: APHE projectile mass x{MassMultiplier.Value}.");
            }
            if (configVersion.Value < 6)
            {
                // v6: plain AP's +10% penetration removed. Only an untouched 1.1 is changed.
                if (Math.Abs(ApPenetrationMultiplier.Value - 1.1f) < 1e-4f) ApPenetrationMultiplier.Value = 1f;
                configVersion.Value = 6;
                Plugin.Logger.LogInfo($"Config migrated to v6: AP penetration x{ApPenetrationMultiplier.Value}.");
            }
            if (configVersion.Value < 7)
            {
                // v7 War Thunder pass: APHE filler refit (12.9 g x m^1.078); HEAT 0.6 x AP mass (HeatConfig.Bind).
                if (Math.Abs(FillerCoefficient.Value - 11.0957f) < 1e-3f && Math.Abs(FillerExponent.Value - 0.85f) < 1e-4f)
                {
                    FillerCoefficient.Value = 12.9f;
                    FillerExponent.Value = 1.078f;
                }
                MigrateV7 = true;
                configVersion.Value = 7;
                Plugin.Logger.LogInfo($"Config migrated to v7: APHE filler {FillerCoefficient.Value} g x m^{FillerExponent.Value}.");
            }
            if (configVersion.Value < 8)
            {
                // v8 War Thunder pass: shell masses and APCR / APDS geometry from War Thunder's medians, set
                // outright (Migrations.ApplyV8, after every section is bound).
                MigrateV8 = true;
                configVersion.Value = 8;
            }
            config.Save();

            try
            {
                watcher = new FileSystemWatcher(Path.GetDirectoryName(config.ConfigFilePath), Path.GetFileName(config.ConfigFilePath))
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                configFile = config;
                watcher.Changed += OnConfigChanged;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Live config reload unavailable: {e.Message}");
            }
        }

        private static ConfigFile configFile;

        private static void OnConfigChanged(object sender, FileSystemEventArgs args)
        {
            if ((DateTime.UtcNow - lastReload).TotalMilliseconds < 500) return;
            lastReload = DateTime.UtcNow;
            try
            {
                System.Threading.Thread.Sleep(150);
                configFile.Reload();
                Plugin.Logger.LogInfo($"Config reloaded. APHE: {Describe()}");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Config reload failed: {e.Message}"); }
        }

        /// <summary>Filler mass in kg for an APHE projectile of the given mass (already multiplied).</summary>
        internal static float FillerKg(float projectileMassKg) =>
            projectileMassKg <= 0f ? 0f :
            Math.Max(0f, FillerCoefficient.Value) * MathF.Pow(projectileMassKg, FillerExponent.Value) / 1000f *
            Math.Max(0f, FillerMultiplier.Value);

        internal static float ExplosivePower(float fillerKg) => fillerKg * 1000f * PowerPerGram.Value;

        /// <summary>Thickest armour (effective mm) the blast of this much filler damages through.</summary>
        internal static float OverpressureMm(float fillerKg)
        {
            float grams = Math.Max(0f, fillerKg * 1000f);
            if (grams <= 0f) return 0f;
            return Math.Max(0f, OverpressureCoefficient.Value) * MathF.Pow(grams, OverpressureExponent.Value);
        }

        /// <summary>Deletes a setting from older versions that is still sitting in the .cfg file.</summary>
        internal static void RemoveOrphan(ConfigFile config, string section, string key)
        {
            try
            {
                var prop = typeof(ConfigFile).GetProperty("OrphanedEntries",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (prop?.GetValue(config) is Dictionary<ConfigDefinition, string> orphans)
                    orphans.Remove(new ConfigDefinition(section, key));
            }
            catch { }
        }

        internal static string Describe() =>
            $"mass x{MassMultiplier.Value}, filler {FillerCoefficient.Value} g x m^{FillerExponent.Value} x{FillerMultiplier.Value}, {PowerPerGram.Value} power/g, " +
            $"arms at {ArmingThicknessMm.Value} mm, delay {FuzeDelayMs.Value} ms, {FragmentCount.Value} fragments";
    }
}
