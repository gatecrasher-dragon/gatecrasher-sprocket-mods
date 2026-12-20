using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.Powertrains;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Engine behaviour with no driver input (player and AI alike; both run the same powertrain code).
    ///
    /// Standby: after any input, vanilla sets standbyToMove (0x84) and NoEngineDemandThrottleUpdate holds the engine
    /// at its operating rpm until 30 s after the current drive action began. That wait is cut to a configurable hold
    /// after the last input.
    ///
    /// Coasting: vanilla UpdateCoast (no input, rolling above 5 km/h) opens the main clutch, so rpm drops straight to
    /// idle. Here the clutch stays engaged while the engine is clear of idle: the tracks keep it turning, it engine-
    /// brakes on zero throttle, and the off-throttle sounds play. Released near idle so it can't lug or stall.
    /// Main clutch flag: ClutchBraking 0x1F8, TwinTransmission 0x100 (both written to 0 by their UpdateCoast).
    /// </summary>
    internal static unsafe class EngineCoast
    {
        private static ConfigEntry<float> standbyHold;
        private static ConfigEntry<bool> coastInGear;

        private const int StandbyToMove = 0x84, AnyInput = 0x85;
        private const int CoastAction = 6;
        private const float EngageAbove = 1.3f, ReleaseBelow = 1.12f;   // × idle rpm

        private static readonly Dictionary<IntPtr, float> lastInput = new();
        private static readonly HashSet<IntPtr> holding = new();

        internal static void Bind(ConfigFile cfg)
        {
            standbyHold = cfg.Bind("Engine behaviour", "Hold operating rpm after input (s)", 2f,
                "Seconds the engine stays at operating rpm after the last drive input before dropping to idle. Vanilla: up to 30.");
            coastInGear = cfg.Bind("Engine behaviour", "Coast in gear", true,
                "Keep the clutch engaged when rolling with no input, so the engine holds rpm and engine-brakes.");
        }

        private static void After(PowertrainBehaviour b, int action, int clutchFlag)
        {
            IntPtr p = b.Pointer;
            byte* bp = (byte*)p;
            float now = Time.time;

            if (bp[AnyInput] != 0) lastInput[p] = now;
            else if (!lastInput.TryGetValue(p, out float t) || now - t >= standbyHold.Value) bp[StandbyToMove] = 0;

            if (action != CoastAction || !coastInGear.Value) { holding.Remove(p); return; }
            float rpm = b.EngineRPM, idle = b.EngineIdleRPM;
            if (idle <= 0f) { holding.Remove(p); return; }
            bool hold = holding.Contains(p) ? rpm > idle * ReleaseBelow : rpm > idle * EngageAbove;
            if (!hold) { holding.Remove(p); return; }
            holding.Add(p);
            bp[clutchFlag] = 1;          // main clutch stays in
            bp[StandbyToMove] = 0;       // and no governor throttle: the engine is driven, not driving
        }

        [HarmonyPatch(typeof(ClutchBraking), nameof(ClutchBraking.ExecuteDriverFixedUpdate))]
        internal static class ClutchBrakingPatch
        {
            private static void Postfix(ClutchBraking __instance, PowertrainBehaviour.DriveAction __result)
            {
                try { After(__instance, (int)__result, 0x1F8); } catch (Exception e) { Plugin.Verb($"Engine coast: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(TwinTransmission), nameof(TwinTransmission.ExecuteDriverFixedUpdate))]
        internal static class TwinPatch
        {
            private static void Postfix(TwinTransmission __instance, PowertrainBehaviour.DriveAction __result)
            {
                try { After(__instance, (int)__result, 0x100); } catch (Exception e) { Plugin.Verb($"Engine coast: {e.Message}"); }
            }
        }

        internal static void Prune()
        {
            if (lastInput.Count > 512) lastInput.Clear();
            if (holding.Count > 512) holding.Clear();
        }
    }
}
