using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace AIOverhaul
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("sprocket.ammooverhaul", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.aioverhaul";
        public const string Name = "AI Overhaul";
        public const string Version = "0.3.0";

        internal static ManualLogSource Logger;

        public override void Load()
        {
            Logger = Log;
            Settings.Bind(Config);
            AiLog.Start();

            var harmony = new Harmony(Guid);
            int ok = 0, failed = 0;
            foreach (var type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(type).Patch(); ok++; }
                catch (Exception e) { failed++; Logger.LogError($"Failed to apply {type.Name}: {e}"); }
            }

            bool ammo = AmmoBridge.Available;
            Logger.LogInfo($"{Name} {Version} loaded ({ok} patches, {failed} failed). " +
                           $"Ammunition Overhaul {(ammo ? "found: AI ammo switching available" : "not found: AI ammo switching off")}.");
            AiLog.Write($"{Name} {Version} started. Ammunition Overhaul API {(ammo ? "found" : "not found")}.");
        }
    }

    /// <summary>All settings (BepInEx\config\sprocket.aioverhaul.cfg). The main switches are also under Options > Gameplay.</summary>
    internal static class Settings
    {
        internal static ConfigEntry<bool> Enabled, BehaviourLog, LogToConsole;
        internal static ConfigEntry<bool> FixZeroing, ProtectRandom, TightFireGate;
        internal static ConfigEntry<float> FireGateHalfSize, FireGateMinDegrees, AimErrorScale;
        internal static ConfigEntry<bool> AmmoSwitching;
        internal static ConfigEntry<int> BlockedHitsBeforeAmmoSwitch;
        internal static ConfigEntry<float> AutocannonBurstWindow;
        internal static ConfigEntry<bool> AdaptiveTactics, ApplyToPassive;
        internal static ConfigEntry<int> BlockedHitsBeforePlanChange;
        internal static ConfigEntry<float> PlanChangeInterval, FlankMassDifferenceTons, RetreatLevel, RecoverLevel;
        internal static ConfigEntry<bool> SmartTargeting, FireDiscipline;
        internal static ConfigEntry<float> MoodHold, PlanHold, FearExitHold, RetreatLevelAggressive, RetreatLevelDefensive;
        internal static ConfigEntry<float> ShareDelay, ScoutMinMph, PeekMinReverseMph;
        internal static ConfigEntry<bool> Positions, TeamTactics;
        internal static ConfigEntry<float> ChargeLeaderMph, AmbushKillRange;
        internal static ConfigEntry<float> BoundDistance, AngleDegrees, PeekMaxDistance, PeekWaitMax, ReacquireTime;
        internal static ConfigEntry<float> SpottingCone, FieldOfView;
        internal static ConfigEntry<string> Skill;
        internal static readonly string[] Skills = { "Novice", "Veteran", "Expert" };

        /// <summary>How far spotting goes from vanilla (Novice, 0) to the configured cone and field of view (Expert, 1).</summary>
        internal static float SkillLevel => Array.FindIndex(Skills, s => s.Equals((Skill?.Value ?? "Expert").Trim(), StringComparison.OrdinalIgnoreCase)) switch { 0 => 0f, 1 => 0.5f, _ => 1f };
        internal static float Cone => 1f + (Math.Max(0f, SpottingCone.Value) - 1f) * SkillLevel;
        internal static float Fov => 90f + (FieldOfView.Value - 90f) * SkillLevel;

        internal static bool On => Enabled == null || Enabled.Value;

        internal static void Bind(ConfigFile c)
        {
            Enabled = c.Bind("General", "Enabled", true, "Master switch for every AI change below. Also in Options > Gameplay > AI Overhaul.");

            FixZeroing = c.Bind("Accuracy", "Fix zeroing", true,
                "Vanilla bug: the AI's aim error is meant to shrink with every shot at a target (x1, 0.5, 0.3, 0.2, 0.1, 0.025) but " +
                "only shots from the last second are counted, so it never shrinks. With this on, every shot since the target was " +
                "picked counts.");
            ProtectRandom = c.Bind("Accuracy", "Protect shared random numbers", true,
                "Vanilla reseeds Unity's shared random number generator every aiming tick. Restore its state afterwards.");
            TightFireGate = c.Bind("Accuracy", "Fire only when aimed within the target size", true,
                "Vanilla fires once the gun is within 0.6 degrees of its aim point (10 m at 1 km). With this on the allowed " +
                "error is the angle the target's half size covers at its range (never above 0.6 degrees).");
            FireGateHalfSize = c.Bind("Accuracy", "Target half size (m)", 1.0f, "Half the size of a typical target, for the fire gate above.");
            FireGateMinDegrees = c.Bind("Accuracy", "Smallest fire gate (degrees)", 0.12f, "The fire gate is never tighter than this.");
            AimErrorScale = c.Bind("Accuracy", "Aim error scale", 1.0f,
                "Multiplies the AI's range and target speed estimate errors (vanilla default 0.1 = up to 10%). 1 = vanilla.");

            AmmoSwitching = c.Bind("Ammunition", "Switch ammunition against armour it cannot penetrate", true,
                "Needs the Ammunition Overhaul. When rounds keep bouncing off a side of a target, the AI loads a type with more " +
                "penetration (AP > APHE > HE) that it has not yet failed with on that side.");
            AutocannonBurstWindow = c.Bind("Ammunition", "Autocannon result window (s)", 1.5f,
                "Autocannon hits with the same outcome inside this window count as one result (switching, flanking, team reports).");
            BlockedHitsBeforeAmmoSwitch = c.Bind("Ammunition", "Blocked hits before switching", 2,
                "Hits that did not penetrate one side of a target with one ammunition type before the AI tries another type.");

            AdaptiveTactics = c.Bind("Tactics", "Adaptive tactics", true,
                "Moods (Calm, Aggressive, Defensive, Fearful, Sneaky) and the battle plans they choose. Off: vanilla plans.");
            MoodHold = c.Bind("Tactics", "Mood hold (s)", 8f, "A mood is kept at least this long (Fearful can start at once).");
            PlanHold = c.Bind("Tactics", "Plan hold (s)", 6f, "A plan is kept at least this long unless the tank must retreat.");
            FearExitHold = c.Bind("Tactics", "Fearful recovery (s)", 15f, "Conditions must stay recovered this long before a Fearful tank fights again.");
            RetreatLevelAggressive = c.Bind("Tactics", "Fall back at penetration level (Aggressive)", 2.5f, "Retreat threshold of an Aggressive tank.");
            RetreatLevelDefensive = c.Bind("Tactics", "Fall back at penetration level (Defensive, Sneaky)", 1.0f, "Retreat threshold of a Defensive or Sneaky tank.");
            ScoutMinMph = c.Bind("Tactics", "Slowest scout (mph)", 20f, "Tanks with a lower top speed never scout (except the last tank alive).");
            PeekMinReverseMph = c.Bind("Tactics", "Slowest peek and fire reverse (mph)", 15f, "Tanks with a lower reverse speed never peek and fire.");
            Positions = c.Bind("Positions", "Cover and positions", true,
                "Holding tanks fight from cover: hull-down spots, peek and fire from full cover, angled armour, bounding forward between covers, turning to face unseen shooters.");
            BoundDistance = c.Bind("Positions", "Bound forward beyond (m)", 800f, "A Calm tank further than this from its target advances to cover about 125 m closer.");
            AngleDegrees = c.Bind("Positions", "Armour angle (degrees)", 30f, "How far a holding tank turns its hull off the threat.");
            PeekMaxDistance = c.Bind("Positions", "Firing point within (m)", 15f, "A peek and fire firing point is at most this far from its cover.");
            PeekWaitMax = c.Bind("Positions", "Longest wait in cover (s)", 8f, "A tank in cover peeks after this long even if the target has not fired.");
            ReacquireTime = c.Bind("Positions", "Re-acquire time (s)", 0.3f, "Acquiring a target the gun is already laid on takes this long instead of the game's 1 s.");
            TeamTactics = c.Bind("Team tactics", "Team tactics", true,
                "Charges in arrow or echelon formation, pincers (one tank holds the front, others flank), stalking, scouting for unseen enemies, finishing crippled targets.");
            ChargeLeaderMph = c.Bind("Team tactics", "Charge leader speed cap (mph)", 20f, "The AI tank leading a charge drives no faster than this so the group keeps together. The player is never capped.");
            AmbushKillRange = c.Bind("Positions", "Ambush kill range (m)", 400f, "A tank in ambush opens fire at a target showing its front only within this range.");
            SpottingCone = c.Bind("Spotting", "Recognition cone multiplier", 6f,
                "Vanilla recognises a still target only within 5 degrees of where the commander looks (30 / 45 / 90 when moving), times its visible fraction and crew skill. 1 = vanilla.");
            FieldOfView = c.Bind("Spotting", "Field of view (degrees)", 120f, "Vanilla 90.");
            Skill = c.Bind("Spotting", "AI skill", "Expert", new ConfigDescription("Spotting: Novice = vanilla, Veteran = halfway, Expert = the cone and field of view above.", new AcceptableValueList<string>(Skills)));
            ShareDelay = c.Bind("Team data", "Report delay (s)", 2f, "Time for a finding to reach the rest of the team. 0 = instant.");
            BlockedHitsBeforePlanChange = c.Bind("Tactics", "Blocked hits before changing plan", 3,
                "Hits that failed to penetrate, with no better ammunition left to try, before the AI changes its plan against that target.");
            PlanChangeInterval = c.Bind("Tactics", "Seconds between plan changes", 15f, "A new plan against the same target is given at least this long.");
            FlankMassDifferenceTons = c.Bind("Tactics", "Flank targets heavier by (t)", 15f,
                "Flank instead of engaging head on when the target is this much heavier than the AI's vehicle. 0 = off.");
            RetreatLevel = c.Bind("Tactics", "Fall back at penetration level", 1.5f,
                "Retreat threshold of a Calm tank. The game counts penetrating hits the vehicle receives (+1 each, -0.1 per second). 0 = off.");
            RecoverLevel = c.Bind("Tactics", "Re-engage below penetration level", 0.5f, "Stop falling back once the count above drops below this.");
            ApplyToPassive = c.Bind("Tactics", "Also steer passive AI", false,
                "AI given the Passive approach normally never manoeuvres. If on, the plan changes above apply to it too.");

            FireDiscipline = c.Bind("Tactics", "Fire discipline", true,
                "Each mood decides when to fire (no shots at armour it can't get through; Fearful and Sneaky tanks keep hidden). " +
                "Tank destroyers never fire on the move unless retreating.");

            SmartTargeting = c.Bind("Targeting", "Smarter target choice", true,
                "Vanilla picks the closest target that is not burning. With this on, targets showing their side or rear, targets " +
                "already penetrated and the current target are preferred, and targets that proved impenetrable are left for last.");

            BehaviourLog = c.Bind("Debug", "AI behaviour log", false,
                "Write what every AI vehicle decides (targets, plans, shots, hit results, ammunition) to BepInEx\\AIOverhaul.log. " +
                "Also in Options > Gameplay > AI Overhaul.");
            LogToConsole = c.Bind("Debug", "Also write the behaviour log to the BepInEx log", false, "Copy every behaviour log line to LogOutput.log.");
        }
    }
}
