using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace AmmoOverhaul
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.ammooverhaul";
        public const string Name = "Ammunition Overhaul";
        public const string Version = "1.1.5";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<bool> VanillaRacksEnabled;
        internal static ConfigEntry<bool> Verbose;
        internal static ConfigEntry<bool> IgnoreEra;
        private static void OnIgnoreEra(object sender, EventArgs e) => Gatecrasher.Shared.TechDates.Ignored = IgnoreEra.Value;

        public override void Load()
        {
            Logger = Log;

            VanillaRacksEnabled = Config.Bind("Gameplay", "Vanilla racks enabled", true,
                "If true, the vanilla one-piece Ammo Rack still supplies complete rounds when no " +
                "Projectile Rack + Charge Rack pair is available. If false, cannons can only load " +
                "from a Projectile Rack and a Charge Rack (this also affects AI vehicles).");
            Verbose = Config.Bind("Debug", "Verbose logging", false,
                "Log rack pairing, load-time breakdowns, ammunition taken/returned and every shell hit in detail " +
                "to BepInEx\\LogOutput.log. Also toggled in Options > Gameplay > Ammo Overhaul.");
            ApheConfig.Bind(Config);
            AmmoCost.Bind(Config);
            CaseHealth.Bind(Config);
            HeConfig.Bind(Config);
            HeatConfig.Bind(Config);
            CapConfig.Bind(Config);
            ShellRicochet.Bind(Config);
            Penetrator.BindShared(Config);
            ApcrConfig.Bind(Config);
            RodConfig.Bind(Config);
            NeckedCase.Bind(Config);
            ShellFeed.Bind(Config);
            IgnoreEra = Config.Bind("Cheats", "Ignore era requirements", false, "Every piece of the mods' technology is available in every era.");
            Gatecrasher.Shared.TechDates.Ignored = IgnoreEra.Value;
            IgnoreEra.SettingChanged += OnIgnoreEra;
            Restock.Bind(Config);
            GunSight.Bind(Config);
            RangeFinder.Bind(Config);
            AmmoSelect.Bind(Config);
            ShellVolume.Bind(Config);
            PenetrationHoles.Bind(Config);
            PartDestruction.Bind(Config);
            BreechModels.Bind(Config);
            LodDistance.Bind(Config);
            ImpactEffects.Bind(Config);
            PenReplay.Bind(Config);
            LauncherConfig.Bind(Config);
            AutocannonRules.Bind(Config);
            RackLod.Bind(Config);
            AutocannonFeed.Bind(Config); AmmoBelts.Bind(Config); MagazineArt.Bind(Config); MagazineDamage.Bind(Config); AutocannonFx.Bind(Config);
            LoadingZone.Bind(Config); LoadingPosition.Bind(Config);
            MissileWarheadConfig.Bind(Config);
            Migrations.Run(Config);
            SpallDetour.Install();
            SimRules.Install();
            ShellEffects.Install();
            PenetrationHoles.Install();
            PartDestruction.Install();
            ImpactEffects.Install();
            ParallaxMarks.Install();
            try { ShellSounds.Install(Config); } catch (Exception e) { Logger.LogWarning($"Sound banks unavailable: {e.Message}"); }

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

            // After the Harmony patches: the hit hook wraps the already-patched HitDamageModel.
            ShellVolume.Install();

            try { AddComponent<RestockOverlay>(); }
            catch (Exception e) { Logger.LogError($"Restock overlay unavailable: {e.Message}"); }
            try { AddComponent<RackIconRegistrar>(); } catch (Exception e) { Logger.LogError($"Rack icons could not start: {e.Message}"); }
            try { AddComponent<AmmoSelectOverlay>(); } catch (Exception e) { Logger.LogError($"Ammo selection display could not start: {e.Message}"); }
            try { AddComponent<GunSightOverlay>(); }
            catch (Exception e) { Logger.LogError($"Range mark overlay could not start: {e.Message}"); }
            try { AddComponent<ReplayTicker>(); }
            catch (Exception e) { Logger.LogError($"Penetration replay ticker unavailable: {e.Message}"); }
            try { AddComponent<LauncherTicker>(); }
            catch (Exception e) { Logger.LogError($"Launcher ticker unavailable: {e.Message}"); }
            try { AddComponent<RackLodTicker>(); }
            catch (Exception e) { Logger.LogError($"Rack model distance rule unavailable: {e.Message}"); }
            try { AddComponent<ShellFeedOverlay>(); }
            catch (Exception e) { Logger.LogError($"Shell feed overlay unavailable: {e.Message}"); }

            Logger.LogWarning($"{Name} {Version} is a work in progress: back up your saves and expect bugs.");
            Logger.LogInfo($"{Name} {Version} loaded ({ok} patches, {failed} failed). " +
                           $"Parts: '{RackKinds.ProjectileRackName}' ({RackKinds.ProjectileRackGuid}), " +
                           $"'{RackKinds.ChargeRackName}' ({RackKinds.ChargeRackGuid}).");
            try { Logger.LogInfo($"Fragment penetrator constant (game spall rule): {Sprocket.DamageModelling.DamageModelRules.SpallFragmentPenetratorConstant}."); }
            catch (Exception e) { Logger.LogWarning($"Fragment penetrator constant unreadable: {e.Message}"); }
            try
            {
                Logger.LogInfo($"HE fragments: {HeConfig.FragmentCount.Value} x {HeConfig.FragmentMassGrams.Value:0.#} g, constant {HeConfig.FragmentConstant()} " +
                               $"({HeConfig.FragmentPointBlankMm.Value:0.#} mm at point blank from a 25 kg shell, halved every {HeConfig.FragmentHalfDistanceM.Value:0.##} m of flight).");
            }
            catch (Exception e) { Logger.LogWarning($"HE fragment constant unavailable: {e.Message}"); }
        }

        internal static void Verb(string message)
        {
            if (Verbose != null && Verbose.Value) Logger.LogInfo(message);
        }
    }
}
