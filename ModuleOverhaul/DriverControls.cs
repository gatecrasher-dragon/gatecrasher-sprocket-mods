using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Powertrains.Layouts;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Driver Controls module (design §4d, research-powertrain §7). Driver inputs reach the drivetrain unsmoothed; the
    /// lag is in the clutch-brake drive logic's fixed ramps. With a working module these ramps run faster, scaled by the
    /// module's performance and capped by the config rates ("scaling for balance"):
    ///  - steering brake build-up (vanilla 0.1 /s: ~10 s to a full brake while driving);
    ///  - throttle (vanilla 2 /s) and brake release when accelerating (vanilla 3 /s);
    ///  - shifting: gear change delay, the 1 s no-shift-after-steering lockout, gear engage/disengage times and the
    ///    main clutch engage speed.
    /// AI drivers get the effect x the AI share (their steering curves were tuned for the vanilla lag).
    /// The new transmission types already steer through the ratios, so only the vanilla clutch-brake steering is sped up.
    /// </summary>
    internal static class DriverControls
    {
        internal static ConfigEntry<float> SteerRate, ThrottleRate, BrakeRelease, ShiftTime, ClutchRate, AiShare;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Driver controls";
            SteerRate = cfg.Bind(s, "Steering brake rate", 4f, "Steering brake build-up per second at full effect (vanilla 0.1).");
            ThrottleRate = cfg.Bind(s, "Throttle rate", 8f, "Throttle change per second at full effect (vanilla 2).");
            BrakeRelease = cfg.Bind(s, "Brake release rate", 12f, "Brake release per second when accelerating, at full effect (vanilla 3).");
            ShiftTime = cfg.Bind(s, "Shift time share", 0.4f, "Gear change delays and engage times at full effect, as a share of vanilla.");
            ClutchRate = cfg.Bind(s, "Clutch engage multiplier", 2.5f, "Main clutch engage speed at full effect, as a multiple of vanilla.");
            AiShare = cfg.Bind(s, "AI effect share", 0.5f, "Share of the module's effect AI drivers get (1 = the same as players).");
        }

        // PowertrainBehaviour / ClutchBraking offsets (research-powertrain.md).
        private const int SteerTarget = 0x1C, HardShiftDelay = 0x70, NoSteerTime = 0x7C, ThrottleInput = 0xB8, AppliedThrottle = 0xC8;
        private const int SteerBuildup = 0xD8, TransmissionField = 0xD0, ClutchEngageSpeed = 0x204;
        private const int LeftEngaged = 0x1F9, RightEngaged = 0x1FA, LeftBrake = 0x1FC, RightBrake = 0x200;
        private const int LeftClutch = 0x22C, RightClutch = 0x230; // InternalState copy in the behaviour (0x220 + 0xC / 0x10)
        private const int TbDisengage = 0x48, TbEngage = 0x4C;   // TransmissionBehaviour gear periods (= job +0x28 / +0x2C)

        private const float VanillaSteer = 0.1f, VanillaThrottle = 2f, VanillaBrakeRelease = 3f, SteerShiftLockout = 1f;

        private sealed class Live
        {
            public ClutchBraking Keep;
            public IntPtr Root;            // the vehicle's root GameObject
            public VehicleRecord Record;
            public float NextLookup;
            public float BaseShiftDelay, WroteShiftDelay = -1f;
            public float BaseClutch, WroteClutch = -1f;
            public float BaseDisengage, BaseEngage;
            public bool HaveGearBase;
            public float WasEffect = -1f;
        }

        private static readonly Dictionary<IntPtr, Live> live = new();

        [HarmonyPatch(typeof(ClutchBrakingPowertrain), nameof(ClutchBrakingPowertrain.GetBehaviour))]
        internal static class SetupPatch
        {
            private static void Postfix(ClutchBrakingPowertrain __instance, PowertrainBehaviour __result)
            {
                try
                {
                    var cb = __result?.TryCast<ClutchBraking>();
                    if (cb == null) return;
                    live[cb.Pointer] = new Live { Keep = cb, Root = __instance.transform.root.gameObject.Pointer };
                }
                catch (Exception e) { Plugin.Logger.LogError($"Driver controls setup failed: {e.Message}"); }
            }
        }

        /// <summary>0..1: the best working Driver Controls module's performance, x the AI share for AI drivers.</summary>
        private static float Effect(Live l)
        {
            if ((l.Record == null || !l.Record.Alive) && Time.time >= l.NextLookup)
            {
                l.NextLookup = Time.time + 1f;
                l.Record = null;
                foreach (var v in Registry.Vehicles.Values)
                    if (v.Root != null && v.Root.Pointer == l.Root) { l.Record = v; break; }
            }
            var rec = l.Record;
            if (rec == null) return 0f;
            float best = 0f;
            foreach (var m in rec.OfKind(ModuleKind.DriverControls)) best = Math.Max(best, m.Performance);
            if (best <= 0f) return 0f;
            bool player = Repair.PlayerVehicle() == rec;
            return best * (player ? 1f : Mathf.Clamp01(AiShare.Value));
        }

        private static unsafe float F(IntPtr p, int off) => *(float*)((byte*)p + off);
        private static unsafe void W(IntPtr p, int off, float v) => *(float*)((byte*)p + off) = v;
        private static unsafe byte B(IntPtr p, int off) => *((byte*)p + off);
        private static unsafe IntPtr P(IntPtr p, int off) => *(IntPtr*)((byte*)p + off);

        private static float Toward(float cur, float target, float step) =>
            cur < target ? Math.Min(target, cur + step) : Math.Max(target, cur - step);

        [HarmonyPatch(typeof(ClutchBraking), nameof(ClutchBraking.ExecuteDriverFixedUpdate))]
        internal static class DrivePatch
        {
            [HarmonyPriority(Priority.High)] // before the drivetrain's own overrides for the new transmission types
            private static void Postfix(ClutchBraking __instance, float deltaTime, PowertrainBehaviour.DriveAction __result)
            {
                try
                {
                    if (!live.TryGetValue(__instance.Pointer, out var l)) return;
                    float k = Effect(l);
                    IntPtr beh = __instance.Pointer;
                    Shifting(beh, l, k);
                    if (k <= 0f) return;
                    float dt = deltaTime;
                    float steer = F(beh, SteerTarget), throttle = F(beh, ThrottleInput);
                    bool steering = Math.Abs(steer) > 0.05f;

                    // Steering brake (vanilla clutch-brake steering only; the new types steer through the ratios).
                    if (steering && throttle > 0.01f && !Drivetrain.Steers(beh))
                    {
                        float b = F(beh, SteerBuildup);
                        if (Math.Sign(b) != Math.Sign(steer)) b = 0f;
                        float rate = VanillaSteer + (Math.Max(VanillaSteer, SteerRate.Value) - VanillaSteer) * k;
                        b = Toward(b, steer, rate * dt);
                        W(beh, SteerBuildup, b);
                        bool rightInner = steer > 0f;
                        int flag = rightInner ? RightEngaged : LeftEngaged, clutch = rightInner ? RightClutch : LeftClutch;
                        if (B(beh, flag) == 0 && F(beh, clutch) < 0.01f) W(beh, rightInner ? RightBrake : LeftBrake, Math.Abs(b));
                    }

                    // Throttle response while driving or pivoting (shifts keep the vanilla throttle handling).
                    if (__result == PowertrainBehaviour.DriveAction.Accelerating || __result == PowertrainBehaviour.DriveAction.Steering
                        || __result == PowertrainBehaviour.DriveAction.Pivoting)
                    {
                        float extra = (Math.Max(VanillaThrottle, ThrottleRate.Value) - VanillaThrottle) * k * dt;
                        W(beh, AppliedThrottle, Toward(F(beh, AppliedThrottle), throttle, extra));
                    }

                    // Brakes come off faster when accelerating straight.
                    if (__result == PowertrainBehaviour.DriveAction.Accelerating && !steering)
                    {
                        float extra = (Math.Max(VanillaBrakeRelease, BrakeRelease.Value) - VanillaBrakeRelease) * k * dt;
                        W(beh, LeftBrake, Math.Max(0f, F(beh, LeftBrake) - extra));
                        W(beh, RightBrake, Math.Max(0f, F(beh, RightBrake) - extra));
                    }

                    // The no-shift-after-steering lockout (1 s) runs out sooner.
                    float share = Mathf.Lerp(1f, Mathf.Clamp(ShiftTime.Value, 0.05f, 1f), k);
                    if (!steering) W(beh, NoSteerTime, F(beh, NoSteerTime) + dt * (1f / share - 1f));
                }
                catch (Exception e) { Plugin.Logger.LogError($"Driver controls update failed: {e.Message}"); }
            }
        }

        /// <summary>
        /// Shift delay, gear engage/disengage periods and main clutch engage speed, scaled from their vanilla values.
        /// Values the game rewrites (shift delay, clutch speed) are re-based whenever they differ from what was written.
        /// </summary>
        private static void Shifting(IntPtr beh, Live l, float k)
        {
            float share = Mathf.Lerp(1f, Mathf.Clamp(ShiftTime.Value, 0.05f, 1f), k);
            float clutch = Mathf.Lerp(1f, Math.Max(1f, ClutchRate.Value), k);

            float delay = F(beh, HardShiftDelay);
            if (Math.Abs(delay - l.WroteShiftDelay) > 1e-5f) l.BaseShiftDelay = delay;
            l.WroteShiftDelay = l.BaseShiftDelay * share;
            W(beh, HardShiftDelay, l.WroteShiftDelay);

            float speed = F(beh, ClutchEngageSpeed);
            if (Math.Abs(speed - l.WroteClutch) > 1e-5f) l.BaseClutch = speed;
            l.WroteClutch = l.BaseClutch * clutch;
            W(beh, ClutchEngageSpeed, l.WroteClutch);

            IntPtr tb = P(beh, TransmissionField);
            if (tb == IntPtr.Zero) return;
            if (!l.HaveGearBase)
            {
                l.BaseDisengage = F(tb, TbDisengage); l.BaseEngage = F(tb, TbEngage);
                l.HaveGearBase = l.BaseDisengage > 0f && l.BaseEngage > 0f;
                if (!l.HaveGearBase) return;
            }
            if (Math.Abs(k - l.WasEffect) < 1e-3f) return;
            l.WasEffect = k;
            W(tb, TbDisengage, l.BaseDisengage * share);
            W(tb, TbEngage, l.BaseEngage * share);
            if (k > 0f) Plugin.Verb($"Driver controls: effect {k:0.00}, shift time x{share:0.00}, clutch x{clutch:0.00}.");
        }

        internal static void Prune()
        {
            foreach (var key in new List<IntPtr>(live.Keys))
                if (live[key].Keep == null || live[key].Keep.WasCollected) live.Remove(key);
        }
    }
}
