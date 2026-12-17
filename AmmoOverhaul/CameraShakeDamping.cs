using System;
using HarmonyLib;
using Sprocket;
using Sprocket.VehicleControl;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Damps the player camera's shake for a short time after any explosive shell burst (APHE, HE,
    /// HEAT; settings in the [HE] section). The
    /// game shakes the camera in proportion to nearby explosions and damage, and a multi-kilogram
    /// HE filler is far beyond what those curves were tuned for.
    /// </summary>
    internal static class CameraShakeDamping
    {
        private static float until = -1f;

        internal static void Arm()
        {
            try { until = Time.unscaledTime + Math.Max(0f, HeConfig.CameraShakeSeconds.Value); } catch { }
        }

        internal static bool Active
        {
            get { try { return Time.unscaledTime <= until; } catch { return false; } }
        }
    }

    [HarmonyPatch(typeof(VehicleControlPlayerState), nameof(VehicleControlPlayerState.Shake))]
    internal static class CameraShakeDampingPatch
    {
        private static void Prefix(ref float value, ShakeForceType type)
        {
            if (!CameraShakeDamping.Active) return;
            float mult = Math.Clamp(HeConfig.CameraShakeMultiplier.Value, 0f, 1f);
            float before = value;
            value *= mult;
            if (Plugin.Verbose.Value)
                Plugin.Logger.LogInfo($"Camera shake after shell burst ({type}): {before:0.###} -> {value:0.###}.");
        }
    }
}
