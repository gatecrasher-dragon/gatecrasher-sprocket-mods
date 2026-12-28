using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace ModuleOverhaul
{
    internal enum RepairMode
    {
        FullRepair = 0,
        DamagedOnly = 1,
        NoRepair = 2,
    }

    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("sprocket.ammooverhaul", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.moduleoverhaul";
        public const string Name = "Module Overhaul";
        public const string Version = "0.2.9";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<bool> Verbose;
        internal static ConfigEntry<RepairMode> Repair;
        internal static ConfigEntry<float> CarouselTurnRate, CarouselPause;

        public override void Load()
        {
            Logger = Log;

            Repair = Config.Bind("Gameplay", "Module repair", RepairMode.DamagedOnly,
                "Which modules crews can repair in battle. Also set in Options > Gameplay > Module Overhaul.");
            CarouselTurnRate = Config.Bind("Autoloader", "Carousel turn rate (deg/s)", 12f, "How fast a carousel turns the next round to the loading station.");
            CarouselPause = Config.Bind("Autoloader", "Pause between stages (s)", 0.15f, "Pause after each stage of the carousel's load cycle (lift, push, retract, lower).");
            Verbose = Config.Bind("Debug", "Verbose logging", false,
                "Log module health pools, damage state changes and repairs to BepInEx\\LogOutput.log.");
            ModuleRules.Bind(Config);
            Power.Bind(Config);
            Stabilisers.Bind(Config);
            ElevationBooster.Bind(Config);
            DriverControls.Bind(Config);
            Era.Bind(Config);
            EraBurst.Bind(Config);
            EraLook.Bind(Config);
            EraDecorationMassPatch.Bind(Config);
            Drivetrain.Bind(Config);
            Turbine.Bind(Config);
            FuelTypes.Bind(Config);
            Recuperator.Bind(Config);
            Rangefinders.Bind(Config);
            Heat.Bind(Config);
            Cooling.Bind(Config);
            PartMass.Bind(Config);
            PartCost.Bind(Config);
            EngineSoundChoice.Bind(Config);
            EngineSoundPlayer.Bind(Config);
            EngineCoast.Bind(Config);
            try { AddComponent<EngineSoundWatch>(); } catch (Exception e) { Logger.LogWarning($"Engine sound watchdog: {e.Message}"); }
            TurbineSound.Register();
            EngineEmission.RegisterDefaults();
            DestroyedLooks.Bind(Config);
            DestroyedLooks.RegisterDefaults();
            ModuleOverhaul.Repair.Bind(Config);
            SmokeLaunchers.Bind(Config);
            Extinguishers.Bind(Config);
            Turbochargers.Bind(Config);
            AirFilters.Bind(Config);
            LaserWarning.Bind(Config);
            Aps.Bind(Config);

            var harmony = new Harmony(Guid);
            int ok = 0, failed = 0;
            foreach (var type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    ok++;
                    Verb($"Patched {type.Name}");
                }
                catch (Exception e)
                {
                    failed++;
                    Logger.LogError($"Failed to apply {type.Name}: {e}");
                }
            }
            try { AddComponent<ModuleHud>(); }
            catch (Exception e) { Logger.LogError($"Module HUD unavailable: {e.Message}"); }
            Logger.LogInfo($"{Name} {Version} loaded: {ok} patch classes applied, {failed} failed.");
            // Bake every model now, while the game loads (baked on worker threads; cached on disk between launches).
            try { BakedLook.StartupBakes(); } catch (Exception e) { Logger.LogWarning($"Startup bakes not started: {e.Message}"); }
        }

        internal static void Verb(string msg)
        {
            if (Verbose != null && Verbose.Value) Logger.LogInfo(msg);
        }
    }
}
