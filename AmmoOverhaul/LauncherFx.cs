using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Cannons.FX;
using Sprocket.Vehicles.Fires;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Launcher firing effects. The vanilla gun report (the muzzle flash effect's two audio sources) and the
    /// shell-eject clank are silenced on Launchers; the launch sound is LauncherAudio's. The vanilla flash
    /// itself still plays unless <see cref="CustomFlash"/> is set: a replacement flash is one assignment,
    /// and returning true from it skips the vanilla effect entirely.
    /// </summary>
    internal static class LauncherFx
    {
        /// <summary>Replacement muzzle flash for Launchers: (launcher, world position, rotation, parent). Return true when it handled the flash.</summary>
        internal static Func<Cannon, Vector3, Quaternion, Transform, bool> CustomFlash;

        /// <summary>The Launcher whose FireInternal is running (the effect is played from inside it).</summary>
        internal static Cannon Firing;

        /// <summary>True while the vanilla muzzle effect for a Launcher round is being set up.</summary>
        internal static bool Muting;

        private static readonly List<(Vector3 Pos, float Time, Cannon Cannon)> recent = new();
        private static bool loggedMute, loggedEject;

        internal static void Begin(Cannon launcher)
        {
            Firing = launcher;
            try
            {
                recent.Add((launcher.transform.position, Time.time, launcher));
                if (recent.Count > 32) recent.RemoveRange(0, recent.Count - 32);
            }
            catch { }
        }

        internal static void End() => Firing = null;

        /// <summary>The Launcher a muzzle effect belongs to: the one firing now, else one that fired here a moment ago.</summary>
        internal static Cannon LauncherAt(Vector3 position)
        {
            if (Firing != null && !Firing.WasCollected) return Firing;
            float now = Time.time;
            for (int i = recent.Count - 1; i >= 0; i--)
            {
                var r = recent[i];
                if (now - r.Time > 0.3f) break;
                if ((r.Pos - position).sqrMagnitude < 36f && r.Cannon != null && !r.Cannon.WasCollected) return r.Cannon;
            }
            return null;
        }

        internal static void Silence(MuzzleFlashEffect fx, bool mute)
        {
            foreach (var src in new[] { fx.audioSource, fx.longRangeAudioSource })
            {
                if (src == null || src.WasCollected) continue;
                src.mute = mute; // pooled effects: set every time, so a gun's report is never left muted
                if (mute) src.Stop();
            }
            if (mute && !loggedMute) { loggedMute = true; LauncherLog.Verb("Fx: vanilla cannon report muted for a Launcher."); }
        }

        internal static void LogEject()
        {
            if (loggedEject) return;
            loggedEject = true;
            LauncherLog.Verb("Fx: shell-eject sound skipped for a Launcher.");
        }
    }

    [HarmonyPatch(typeof(CannonMuzzleFlashEffectsAssemblyStage), nameof(CannonMuzzleFlashEffectsAssemblyStage.PlayEffect))]
    internal static class LauncherFlashPatch
    {
        private static bool Prefix(Transform parent, Vector3 position, Quaternion rotation)
        {
            LauncherFx.Muting = false;
            try
            {
                var launcher = LauncherFx.LauncherAt(position);
                if (launcher == null) return true;
                LauncherFx.Muting = true;
                var custom = LauncherFx.CustomFlash;
                if (custom != null && custom(launcher, position, rotation, parent)) { LauncherFx.Muting = false; return false; }
            }
            catch (Exception e) { LauncherLog.Error($"Launcher flash failed: {e.Message}"); }
            return true;
        }

        private static void Postfix() => LauncherFx.Muting = false;
    }

    [HarmonyPatch(typeof(MuzzleFlashEffect), nameof(MuzzleFlashEffect.Setup))]
    internal static class LauncherFlashSoundPatch
    {
        private static void Prefix(MuzzleFlashEffect __instance)
        {
            try { LauncherFx.Silence(__instance, LauncherFx.Muting); } catch { }
        }

        private static void Postfix(MuzzleFlashEffect __instance)
        {
            try { if (LauncherFx.Muting) LauncherFx.Silence(__instance, true); } catch { }
        }
    }

    [HarmonyPatch(typeof(CannonEffect), nameof(CannonEffect.OnFire))]
    internal static class LauncherEjectSoundPatch
    {
        private static bool Prefix(CannonEffect __instance)
        {
            try
            {
                if (LauncherFx.Firing != null || LauncherRuntime.LauncherOf(__instance.behaviour) != null)
                {
                    LauncherFx.LogEject();
                    return false;
                }
            }
            catch { }
            return true;
        }
    }
}
