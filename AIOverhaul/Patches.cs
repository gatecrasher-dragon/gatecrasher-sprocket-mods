using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using Sprocket.SettingConfiguration;
using Sprocket.UI;
using Sprocket.VehicleControl;
using UnityEngine;

namespace AIOverhaul
{
    // ---------------------------------------------------------------------------------------------
    // Commander ticks: give the vanilla code a "current brain" while it runs.
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.SlowTick))]
    internal static class SlowTickPatch
    {
        private static void Prefix(CommanderAI __instance)
        {
            try { Brain.Current = Brain.For(__instance); } catch (Exception e) { AiLog.Write($"Slow tick setup failed: {e.Message}"); }
        }

        private static void Postfix()
        {
            try { Brain.Current?.SlowUpdate(); }
            catch (Exception e) { AiLog.Write($"Slow tick update failed: {e}"); }
            finally { Brain.Current = null; }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.FastTick))]
    internal static class FastTickPatch
    {
        private static void Prefix(CommanderAI __instance)
        {
            Brain b;
            try { b = Brain.Current = Brain.For(__instance); }
            catch { return; }
            b?.FastUpdate();
        }

        private static void Postfix() => Brain.Current = null;
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.Release))]
    internal static class ReleasePatch
    {
        private static void Prefix(CommanderAI __instance)
        {
            try { Brain.Forget(__instance.Pointer); } catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Spotting: vanilla recognises a still target only within 5 degrees of the commander's view.
    // SlowTick writes DetectionAngleMultiplier (0.5 + 0.5 crew) just before this runs, so scale it here.
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(RecognizedTargetBuffer), nameof(RecognizedTargetBuffer.Update))]
    internal static class RecognitionPatch
    {
        private static void Prefix(RecognizedTargetBuffer __instance)
        {
            var b = Brain.Current;
            if (b == null || b.IsPlayer || !Settings.On) return;
            try
            {
                if (b.C.recognizedTargets == null || b.C.recognizedTargets.Pointer != __instance.Pointer) return;
                if (Settings.SkillLevel <= 0f) return; // Novice: vanilla
                __instance.DetectionAngleMultiplier *= Settings.Cone;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(FieldOfVisionDetectionBuffer), nameof(FieldOfVisionDetectionBuffer.Update))]
    internal static class FieldOfViewPatch
    {
        private static void Prefix(FieldOfVisionDetectionBuffer __instance)
        {
            var b = Brain.Current;
            if (b == null || b.IsPlayer || !Settings.On) return;
            try
            {
                if (b.C.fieldOfVisionTargets == null || b.C.fieldOfVisionTargets.Pointer != __instance.Pointer) return;
                if (Settings.SkillLevel <= 0f) return; // Novice: vanilla
                __instance.FieldOfVision = Mathf.Clamp(Settings.Fov, 1f, 360f);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Target choice
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(PrioritizedTargetBuffer), nameof(PrioritizedTargetBuffer.Update))]
    internal static class TargetOrderPatch
    {
        private static void Postfix(PrioritizedTargetBuffer __instance)
        {
            var b = Brain.Current;
            if (b == null) return;
            try
            {
                if (b.C.prioritizedTargets == null || b.C.prioritizedTargets.Pointer != __instance.Pointer) return;
                b.SeeTargets(__instance.Pointer);
                if (Settings.On && !b.IsPlayer)
                {
                    bool guiding = b.TargetId != int.MinValue && b.GuidingMissile();
                    if (guiding) HoldTarget(b, __instance.Pointer);
                    else if (Settings.SmartTargeting.Value) Reorder(b, __instance.Pointer);
                }
                b.UpdateTarget();
            }
            catch (Exception e) { AiLog.Write($"{b.Name}: target ordering failed: {e.Message}"); }
        }

        private static readonly float[] scoreBuf = new float[32];

        /// <summary>Its guided missile steers on the gun's aim: the current target stays first until it lands.</summary>
        private static void HoldTarget(Brain b, IntPtr buffer)
        {
            int n = Math.Min(32, Raw.PrioritizedCount(buffer));
            if (n < 2) return;
            IntPtr array = Raw.PrioritizedArray(buffer);
            int at = -1;
            for (int i = 0; i < n && at < 0; i++)
                if (Raw.ReadTarget(array, i, out var t) && t.Id == b.TargetId) at = i;
            if (at <= 0) return;
            var order = new int[n];
            order[0] = at;
            for (int i = 0, k = 1; i < n; i++) if (i != at) order[k++] = i;
            Raw.Reorder(array, order);
            if (AiLog.On) AiLog.Info($"{b.Name}: keeps its target while its guided missile flies.");
        }

        private static void Reorder(Brain b, IntPtr buffer)
        {
            int n = Raw.PrioritizedCount(buffer);
            if (n < 2) return;
            IntPtr array = Raw.PrioritizedArray(buffer);
            IntPtr longBuffer = IntPtr.Zero;
            try { longBuffer = b.C.longtermTargetBuffer?.Pointer ?? IntPtr.Zero; } catch { }
            if (n > 32) n = 32;
            var scores = scoreBuf;
            var order = new int[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                scores[i] = Raw.ReadTarget(array, i, out var t) ? b.Score(t, longBuffer) : float.MaxValue;
            }
            Array.Sort(scores, order, 0, n);
            bool changed = false;
            for (int i = 0; i < n; i++) if (order[i] != i) { changed = true; break; }
            if (!changed) return;
            Raw.Reorder(array, order);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Combat plan: the plan choice is inlined in CombatUpdate, so it is steered through its inputs.
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.CollectCombatInfo))]
    internal static class CollectCombatInfoPatch
    {
        internal sealed class Saved
        {
            public CombatStrategy Combat;
            public AttackApproachType Approach;
            public bool Immobile;
            public byte Hostiles, Allies, ActiveAllies, InactiveAllies;
        }
        internal static Saved Pending;

        private static void Postfix(CommanderAI __instance, CombatStrategy output)
        {
            Pending = null;
            var b = Brain.Current;
            if (b == null || b.Ptr != __instance.Pointer || output == null) return;
            try
            {
                b.DecidePlan(output);
                if (b.Override == null)
                {
                    if (b.AppliedOverrideReason != null)
                    {
                        AiLog.Change($"{b.Name}: back to the vanilla plan choice.");
                        b.AppliedOverrideReason = null;
                    }
                    return;
                }
                Pending = new Saved
                {
                    Combat = output,
                    Approach = output.AttackApproachType,
                    Immobile = output.Immobile,
                    Hostiles = output.NearbyActiveHostileCount,
                    Allies = output.NearbyAllyCount,
                    ActiveAllies = output.NearbyActiveAllyCount,
                    InactiveAllies = output.NearbyInactiveAllyCount,
                };
                switch (b.Override.Value)
                {
                    case CommanderPlan.Flank:
                        output.AttackApproachType = AttackApproachType.Aggressive;
                        if (output.NearbyActiveHostileCount == 0) output.NearbyActiveHostileCount = 1;
                        break;
                    case CommanderPlan.CloseDistance:
                        output.AttackApproachType = AttackApproachType.Aggressive;
                        output.NearbyActiveHostileCount = 0;
                        break;
                    case CommanderPlan.FallBack:
                        output.AttackApproachType = AttackApproachType.Defensive;
                        output.NearbyActiveHostileCount = 2;
                        output.NearbyActiveAllyCount = 0;
                        output.NearbyAllyCount = 0;
                        break;
                    case CommanderPlan.HoldPosition:
                        output.Immobile = true;
                        break;
                }
                if (b.AppliedOverrideReason != b.OverrideReason)
                {
                    AiLog.Change($"{b.Name}: plan override {b.Override.Value} ({b.OverrideReason}).");
                    b.AppliedOverrideReason = b.OverrideReason;
                }
            }
            catch (Exception e) { AiLog.Write($"{b.Name}: plan decision failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.CombatUpdate))]
    internal static class CombatUpdatePatch
    {
        private static void Prefix() => CollectCombatInfoPatch.Pending = null;

        private static void Postfix()
        {
            var s = CollectCombatInfoPatch.Pending;
            CollectCombatInfoPatch.Pending = null;
            if (s == null) return;
            try
            {
                var c = s.Combat;
                c.AttackApproachType = s.Approach;
                c.Immobile = s.Immobile;
                c.NearbyActiveHostileCount = s.Hostiles;
                c.NearbyAllyCount = s.Allies;
                c.NearbyActiveAllyCount = s.ActiveAllies;
                c.NearbyInactiveAllyCount = s.InactiveAllies;
            }
            catch (Exception e) { AiLog.Write($"Combat state restore failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CombatStrategy), nameof(CombatStrategy.NewPlan))]
    internal static class NewPlanPatch
    {
        private static void Postfix(CommanderPlan plan, Sprocket.EntityID targetID)
        {
            var b = Brain.Current;
            if (b == null || !AiLog.On) return;
            try
            {
                int id = Raw.Id(targetID);
                string target = b.Targets.TryGetValue(id, out var r) ? r.Name : id.ToString("X8");
                string why = b.Override == plan && b.OverrideReason != null
                    ? $"AI Overhaul: {b.OverrideReason}"
                    : Brain.VanillaReason(b.C.combat, plan);
                string line = $"{b.Name}: new plan {plan} against {target} ({why}).";
                // The game re-issues the same plan often: only a different plan or target is a change.
                if (plan != b.LastPlan || id != b.LastPlanTarget) AiLog.Change(line); else AiLog.Info(line);
                b.LastPlan = plan;
                b.LastPlanTarget = id;
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Shots and their results
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(GunnerAI), nameof(GunnerAI.OnGunnerFired))]
    internal static class GunnerFiredPatch
    {
        private static void Postfix(GunnerAI __instance, GunnerFireEventArgs e)
        {
            try
            {
                if (!Brain.ByGunner.TryGetValue(__instance.Pointer, out var b)) return;
                var gun = b.GunOf(__instance.Pointer);
                if (gun != null && e != null) b.OnFired(gun, e.ProjectileID);
            }
            catch (Exception ex) { AiLog.Write($"Shot logging failed: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Shot results reach the commander (HitEntity/MissedEntity) from inside
    /// GunnerAI.UpdatePreviousShotStates; this pairs each result with the projectile it belongs to,
    /// so it can be credited to the ammunition type that was fired.
    /// </summary>
    [HarmonyPatch(typeof(GunnerAI), nameof(GunnerAI.UpdatePreviousShotStates))]
    internal static class ShotStatesPatch
    {
        internal struct Result { public bool Hit; public int Target; public short Bearing; public bool Penetrated; }

        internal static Brain B;
        internal static Brain.Gun Gun;
        internal static readonly List<Result> Results = new();
        private static readonly List<int> before = new(), after = new();

        private static void Snapshot(GunnerAI g, List<int> into)
        {
            into.Clear();
            try
            {
                var buf = g.fireBuffer;
                if (buf == null) return;
                for (int i = 0; i < buf.Length; i++) into.Add(buf[i].ProjectileID);
            }
            catch { }
        }

        private static void Prefix(GunnerAI __instance)
        {
            Results.Clear();
            B = null; Gun = null;
            if (!Brain.ByGunner.TryGetValue(__instance.Pointer, out var b)) return;
            B = b;
            Gun = b.GunOf(__instance.Pointer);
            Snapshot(__instance, before);
        }

        private static void Postfix(GunnerAI __instance)
        {
            var b = B; var gun = Gun;
            B = null; Gun = null;
            if (b == null || Results.Count == 0) return;
            try
            {
                Snapshot(__instance, after);
                var resolved = new List<int>();
                var left = new List<int>(after);
                foreach (int id in before)
                {
                    int k = left.IndexOf(id);
                    if (k >= 0) left.RemoveAt(k); else resolved.Add(id);
                }
                for (int i = 0; i < Results.Count; i++)
                {
                    var r = Results[i];
                    string label = gun?.LastFired;
                    if (gun != null && resolved.Count == Results.Count && gun.FiredLabels.TryGetValue(resolved[i], out var l))
                    {
                        label = l;
                        gun.FiredLabels.Remove(resolved[i]);
                    }
                    b.OnResult(gun, r.Target, r.Hit, r.Bearing, r.Penetrated, label);
                }
            }
            catch (Exception e) { AiLog.Write($"{b.Name}: shot result handling failed: {e.Message}"); }
            finally { Results.Clear(); }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.HitEntity))]
    internal static class HitEntityPatch
    {
        private static void Postfix(CommanderAI __instance, Sprocket.EntityID id, short receivedHitBearing, bool penetrated)
        {
            try
            {
                var r = new ShotStatesPatch.Result { Hit = true, Target = Raw.Id(id), Bearing = receivedHitBearing, Penetrated = penetrated };
                if (ShotStatesPatch.B != null && ShotStatesPatch.B.Ptr == __instance.Pointer) ShotStatesPatch.Results.Add(r);
                else Brain.For(__instance)?.OnResult(null, r.Target, true, r.Bearing, r.Penetrated, null);
            }
            catch (Exception e) { AiLog.Write($"Hit logging failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.MissedEntity))]
    internal static class MissedEntityPatch
    {
        private static void Postfix(CommanderAI __instance, Sprocket.EntityID id)
        {
            try
            {
                var r = new ShotStatesPatch.Result { Hit = false, Target = Raw.Id(id) };
                if (ShotStatesPatch.B != null && ShotStatesPatch.B.Ptr == __instance.Pointer) ShotStatesPatch.Results.Add(r);
                else Brain.For(__instance)?.OnResult(null, r.Target, false, 0, false, null);
            }
            catch (Exception e) { AiLog.Write($"Miss logging failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.OnRecievedHit))]
    internal static class ReceivedHitPatch
    {
        private static void Postfix(CommanderAI __instance, Sprocket.Vehicles.ControlHitEventArgs e)
        {
            if (e == null) return;
            try { Brain.For(__instance)?.OnHitTaken(e); }
            catch (Exception ex) { AiLog.Write($"Hit taken handling failed: {ex.Message}"); }
        }
    }

    /// <summary>Every retreat ends with the allies (§6c): the fall-back destination is moved beside the nearest ally.</summary>
    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.GetFallbackPosition))]
    internal static class FallbackPositionPatch
    {
        private static void Postfix(ref PositionTarget info)
        {
            var b = Brain.Current;
            if (b == null || b.IsPlayer || !Settings.On || !Settings.AdaptiveTactics.Value || b.Override != CommanderPlan.FallBack) return;
            try { b.RegroupPoint(ref info); }
            catch (Exception e) { AiLog.Write($"{b.Name}: regroup point failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.Order))]
    internal static class OrderPatch
    {
        private static void Postfix(CommanderAI __instance, Order order)
        {
            if (order == null) return;
            try { Brain.For(__instance).LastOrderIsAttack = order.GetIl2CppType().Name.Contains("Attack"); } catch { }
            if (!AiLog.On) return;
            try
            {
                string approach = "";
                try { approach = $", approach {__instance.combat.AttackApproachType}, engage {__instance.combat.EngagementMode}"; } catch { }
                AiLog.Info($"{Brain.For(__instance).Name}: received order {order.GetIl2CppType().Name}{approach}.");
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Aiming: vanilla zeroing bug fix and RNG protection.
    // ---------------------------------------------------------------------------------------------

    /// <summary>Phase 2 positions: the vanilla hold task (FaceTargetTask) is taken over while a position is active.</summary>
    [HarmonyPatch(typeof(FaceTargetTask), nameof(FaceTargetTask.Update))]
    internal static class FaceTaskPatch
    {
        private static bool failed;

        private static void Postfix(ref DriverInstructions output, ref DriverTaskResult __result)
        {
            var b = Brain.Current;
            // Only the hold plan's task: the flank task carries a FaceTargetTask of its own.
            if (b == null || b.Move == MoveKind.None || b.Override != CommanderPlan.HoldPosition) return;
            try { if (b.Drive(ref output)) __result = DriverTaskResult.Running; }
            catch (Exception e)
            {
                if (!failed) { failed = true; AiLog.Write($"{b.Name}: position driving failed: {e}"); }
            }
        }
    }

    /// <summary>Phase 3 tactics: the mod's own driver task (a vanilla move task whose update is replaced).</summary>
    [HarmonyPatch(typeof(MoveToPositionTask), nameof(MoveToPositionTask.Update))]
    internal static class OwnTaskPatch
    {
        private static bool failed;

        private static bool Prefix(MoveToPositionTask __instance, ref DriverInstructions output, ref DriverTaskResult __result)
        {
            var b = Brain.Current;
            if (b == null || !b.IsOwnTask(__instance.Pointer)) return true;
            // A replaced copy of the own task (re-added after the stack dropped out of reach): retire it.
            if (!b.IsCurrentOwnTask(__instance.Pointer)) { __result = DriverTaskResult.Finished; return false; }
            b.OwnTaskSeen();
            try { __result = b.DriveOwn(ref output) ? DriverTaskResult.Running : DriverTaskResult.PassThrough; }
            catch (Exception e)
            {
                __result = DriverTaskResult.PassThrough;
                if (!failed) { failed = true; AiLog.Write($"{b.Name}: tactic driving failed: {e}"); }
            }
            return false;
        }
    }

    /// <summary>The charge leader's speed governor (§6d): throttle cut while over the cap. AI tanks only.</summary>
    [HarmonyPatch(typeof(DriverAI), nameof(DriverAI.StandardMovementState))]
    internal static class SpeedCapPatch
    {
        private static void Postfix(ref Sprocket.VehicleControl.DriveSolution solution)
        {
            var b = Brain.Current;
            if (b == null || b.IsPlayer || !b.SpeedCapped(out float cap) || b.Body == null) return;
            float v = b.Body.velocity.magnitude;
            if (solution.Throttle <= 0f) return;
            if (v > cap) solution.Throttle = 0f;
            else if (v > cap * 0.9f) solution.Throttle *= 0.5f;
        }
    }

    [HarmonyPatch(typeof(FindAndAimAtTargetGunLayerTask), nameof(FindAndAimAtTargetGunLayerTask.Update))]
    internal static class AimPatch
    {
        private const float AcquireTime = 1f; // FindAndAimAtTargetGunLayerTask.TargetAquireTime
        private static UnityEngine.Random.State savedRandom;
        private static bool randomSaved;
        private static readonly Dictionary<IntPtr, int> lastTarget = new();
        private static readonly Dictionary<IntPtr, int> lastAcquired = new();

        private static void Prefix(FindAndAimAtTargetGunLayerTask __instance, out float __state)
        {
            __state = -1f;
            try { __state = __instance.timeSinceTargetAquire; } catch { }
            randomSaved = false;
            if (Settings.On && Settings.ProtectRandom.Value)
            {
                try { savedRandom = UnityEngine.Random.state; randomSaved = true; } catch { }
            }
        }

        private static void Postfix(FindAndAimAtTargetGunLayerTask __instance, float deltaTime, float __state)
        {
            if (randomSaved)
            {
                try { UnityEngine.Random.state = savedRandom; } catch { }
                randomSaved = false;
            }
            try
            {
                float now = __instance.timeSinceTargetAquire;
                // Vanilla only advances the timer during the 1 s acquisition, and counts the shots
                // that "zero" the gun over that timer's span: keep it running so every shot counts.
                if (Settings.On && Settings.FixZeroing.Value && !(Brain.Current?.IsPlayer ?? false) && __state >= AcquireTime && now == __state)
                    __instance.timeSinceTargetAquire = now + deltaTime;

                // A target the gun is already laid on is acquired in 0.3 s instead of 1 s (§6b).
                var b = Brain.Current;
                if (b != null && !b.IsPlayer && Settings.On && Settings.Positions.Value)
                {
                    int acq = Raw.Id(__instance.aquiredTarget);
                    if (!lastAcquired.TryGetValue(__instance.Pointer, out int prev) || prev != acq)
                    {
                        lastAcquired[__instance.Pointer] = acq;
                        if (lastAcquired.Count > 512) lastAcquired.Clear();
                        float start = AcquireTime - Math.Clamp(Settings.ReacquireTime.Value, 0f, AcquireTime);
                        float cur = __instance.timeSinceTargetAquire;
                        if (acq != 0 && cur < start && b.GunLaidOn(acq))
                        {
                            __instance.timeSinceTargetAquire = start;
                            if (AiLog.On) AiLog.Info($"{b.Name}: gun already laid on its target: quick re-acquire.");
                        }
                    }
                }

                if (AiLog.On)
                {
                    int target = Raw.Id(__instance.aquiredTarget);
                    if (!lastTarget.TryGetValue(__instance.Pointer, out int last) || last != target)
                    {
                        lastTarget[__instance.Pointer] = target;
                        if (lastTarget.Count > 512) lastTarget.Clear();
                        string who = Brain.Current?.Name ?? "AI";
                        string name = Brain.Current != null && Brain.Current.Targets.TryGetValue(target, out var r) ? r.Name : target.ToString("X8");
                        AiLog.Info($"{who}: gun layer acquiring {name} (accuracy modifier {__instance.AccuracyModifier:0.##}, " +
                                   $"zeroing fix {(Settings.On && Settings.FixZeroing.Value ? "on" : "off")}).");
                    }
                }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Options > Gameplay > AI Overhaul
    // ---------------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(GameplaySettingsMenu), nameof(GameplaySettingsMenu.DisplayGUI))]
    internal static class GameplaySettingsPatch
    {
        private static GameplaySettingsMenu lastMenu;
        private static readonly Dictionary<string, Il2CppSystem.Action<bool>> actions = new();

        private static Il2CppSystem.Action<bool> Toggle(string key, BepInEx.Configuration.ConfigEntry<bool> entry, string logName)
        {
            if (actions.TryGetValue(key, out var a)) return a;
            a = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
            {
                entry.Value = v;
                AiLog.Write($"{logName} {(v ? "on" : "off")} (Options menu).");
                try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
            }));
            actions[key] = a;
            return a;
        }

        private static UnityEngine.Events.UnityAction<int> onSkill;
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<string> skillOptions;

        private static void Postfix(GameplaySettingsMenu __instance, IGUILayout layout)
        {
            try
            {
                if (layout == null || Settings.Enabled == null) return;
                lastMenu = __instance;
                var d = new IGUIElementDrawer(layout.Pointer);
                d.Header("AI Overhaul");
                d.ToggleField("AI overhaul enabled", Settings.Enabled.Value, Toggle("on", Settings.Enabled, "AI Overhaul"), "");
                if (onSkill == null)
                {
                    onSkill = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i =>
                    {
                        if (i < 0 || i >= Settings.Skills.Length) return;
                        Settings.Skill.Value = Settings.Skills[i];
                        AiLog.Write($"AI skill {Settings.Skills[i]} (Options menu).");
                        try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                    }));
                    var list = new Il2CppSystem.Collections.Generic.List<string>();
                    foreach (var s in Settings.Skills) list.Add(s);
                    skillOptions = new Il2CppSystem.Collections.Generic.IReadOnlyList<string>(list.Pointer);
                }
                d.Dropdown("AI skill", skillOptions, Math.Max(0, Array.FindIndex(Settings.Skills, s => s.Equals(Settings.Skill.Value, StringComparison.OrdinalIgnoreCase))), onSkill, "");
                d.ToggleField("Fix AI zeroing", Settings.FixZeroing.Value, Toggle("zero", Settings.FixZeroing, "Zeroing fix"), "");
                d.ToggleField("AI switches ammunition", Settings.AmmoSwitching.Value, Toggle("ammo", Settings.AmmoSwitching, "Ammo switching"), "");
                d.ToggleField("AI moods and battle plans", Settings.AdaptiveTactics.Value, Toggle("tactics", Settings.AdaptiveTactics, "Moods and battle plans"), "");
                d.ToggleField("AI cover and positions", Settings.Positions.Value, Toggle("positions", Settings.Positions, "Cover and positions"), "");
                d.ToggleField("AI team tactics", Settings.TeamTactics.Value, Toggle("team", Settings.TeamTactics, "Team tactics"), "");
                d.ToggleField("AI fire discipline", Settings.FireDiscipline.Value, Toggle("fire", Settings.FireDiscipline, "Fire discipline"), "");
                d.ToggleField("AI smarter target choice", Settings.SmartTargeting.Value, Toggle("targets", Settings.SmartTargeting, "Smart targeting"), "");
                d.ToggleField("AI behaviour log", Settings.BehaviourLog.Value, Toggle("log", Settings.BehaviourLog, "Behaviour log"), "");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"AI Overhaul options row failed: {e.Message}");
            }
        }
    }
}

namespace AIOverhaul
{
    /// <summary>
    /// Passive AI (the game's Passive attack approach, e.g. the target tanks in the designer test level) never
    /// moves or reacts, so it asks for no path (user, 2026-12-20: those path requests stalled the game for up to
    /// 1.8 s). Move and formation orders still path (halt does not); the player's tank is never touched.
    /// </summary>
    [HarmonyPatch(typeof(DriverAI), nameof(DriverAI.TryComputePath))]
    internal static class PassivePathPatch
    {
        private static readonly Dictionary<IntPtr, Brain> byDriver = new();
        private static readonly HashSet<IntPtr> logged = new();
        private static readonly HashSet<IntPtr> noBrain = new();

        internal static Brain BrainOfDriver(DriverAI d) => BrainOf(d);

        private static Brain BrainOf(DriverAI d)
        {
            if (byDriver.TryGetValue(d.Pointer, out var b) && b != null && Brain.All.ContainsKey(b.Ptr)) return b;
            if (byDriver.Count > 512) byDriver.Clear();
            foreach (var x in Brain.All.Values)
            {
                try { if (x.C != null && x.C.driver != null && x.C.driver.Pointer == d.Pointer) { byDriver[d.Pointer] = x; return x; } }
                catch { }
            }
            return null;
        }

        private static bool Prefix(DriverAI __instance, Vector3 destination, ref bool __result)
        {
            try
            {
                if (!Settings.On) return true;
                var b = BrainOf(__instance);
                if (b == null) { if (noBrain.Add(__instance.Pointer) && AiLog.On) AiLog.Info("Path request from a driver with no AI brain: allowed."); return true; }
                if (b.IsPlayer) return true;
                var combat = b.C.combat;
                if (combat == null || combat.AttackApproachType != AttackApproachType.Passive) return true;
                // a halt order keeps it still too; so does a formation with no real destination (the designer
                // targets carry "join formation" and path to the origin, 2026-12-20 log); real move / formation orders path
                string order = b.ActiveOrder();
                bool noDest = destination.sqrMagnitude < 0.01f;
                if (Settings.ApplyToPassive.Value || (order != null && order != "halt" && !noDest)) { if (logged.Add(__instance.Pointer) && AiLog.On) AiLog.Info($"{b.Name}: passive but order {order}, paths allowed."); return true; }
                __instance.pathRecomputeRequired = false;
                __result = false;
                if (logged.Add(__instance.Pointer) && AiLog.On) AiLog.Info($"{b.Name}: passive, no path requests.");
                return false;
            }
            catch { return true; }
        }
    }
}

namespace AIOverhaul
{
    /// <summary>
    /// Passive AI that stays put (no order, a halt, or a formation with no real destination) also sends no drive
    /// input: user, 2026-12-20, the designer targets revved in glitchy bursts every few seconds (driver blips after
    /// declined paths / stall prevention). The driver's solution is replaced with Idle after its step.
    /// </summary>
    [HarmonyPatch(typeof(DriverAI), nameof(DriverAI.Step))]
    internal static class PassiveStillPatch
    {
        private static readonly HashSet<IntPtr> logged = new();

        private static void Postfix(DriverAI __instance)
        {
            try
            {
                if (!Settings.On || Settings.ApplyToPassive.Value) return;
                var b = PassivePathPatch.BrainOfDriver(__instance);
                if (b == null || b.IsPlayer) return;
                var combat = b.C.combat;
                if (combat == null || combat.AttackApproachType != AttackApproachType.Passive) return;
                string order = b.ActiveOrder();
                bool noDest = __instance.destination.sqrMagnitude < 0.01f;
                if (order != null && order != "halt" && !noDest) return;
                var t = __instance.target;
                if (t == null) return;
                t.Solution = Sprocket.VehicleControl.DriveSolution.Idle;
                if (logged.Add(__instance.Pointer) && AiLog.On) AiLog.Info($"{b.Name}: passive and still, no drive input.");
            }
            catch { }
        }
    }
}
