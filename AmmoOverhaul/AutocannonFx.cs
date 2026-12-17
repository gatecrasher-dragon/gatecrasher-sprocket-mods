using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Fires;
using Sprocket.Vehicles.Weapons.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Firing effects of fast autocannons. The game plays one pooled MuzzleFlashEffect per shot
    /// (CannonMuzzleFlashEffectsAssemblyStage.PlayEffect -> MuzzleFlashEffect.Setup): a flash-and-smoke visual
    /// effect and two audio sources (near and long range) with a full gun report each. At several shots a
    /// second that stacks smoke until the gun is hidden, and stacks reports until the audio voices run out.
    ///
    /// For an autocannon firing faster than the threshold (200 rpm):
    ///  - the flash-and-smoke visual plays for at most N shots a second per gun (the others fire without it), so
    ///    the smoke is a steady stream instead of a pile;
    ///  - every shot still has its report, but only the newest few per gun keep sounding: older reports of the
    ///    same gun are cut when a new one starts.
    /// Slower autocannons and every other gun are untouched.
    /// </summary>
    internal static class AutocannonFx
    {
        private static ConfigEntry<float> fastRpm, flashesPerSecond;
        private static ConfigEntry<int> voices;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Autocannon";
            fastRpm = config.Bind(s, "Fast-fire effects above (rpm)", 200f,
                "Autocannons firing faster than this use the reduced muzzle effects below.");
            flashesPerSecond = config.Bind(s, "Fast-fire flashes per second", 6f,
                "A fast autocannon shows the muzzle flash and smoke for at most this many shots a second.");
            voices = config.Bind(s, "Fast-fire report voices", 3,
                "A fast autocannon keeps at most this many gun reports sounding at once; older ones are cut.");
        }

        private sealed class FxGun
        {
            public float LastFlash = -10f;
            public readonly Queue<(MuzzleFlashEffect fx, int token)> Voices = new();
        }

        private static readonly Dictionary<IntPtr, FxGun> guns = new();
        private static readonly Dictionary<IntPtr, int> tokens = new();
        private static int counter;
        private static bool logged;
        private static int visualOffset;

        /// <summary>The fast autocannon whose FireInternal is running.</summary>
        private static FxGun firing;
        /// <summary>The gun the muzzle effect being set up belongs to, and whether its visual is skipped.</summary>
        private static FxGun active;
        private static bool skipVisual;

        // ------------------------------------------------------------------ gun report
        // Autocannons have their own report: the small gun's up to 36 mm, the large gun's above (the same split
        // as the breech models). MuzzleFlashEffect is pooled and shared with every other gun, so the game's own
        // clips are put back whenever an effect is set up again.

        private static float firingCalibre, activeCalibre;
        private static readonly AudioClip[] reports = new AudioClip[2];
        private static readonly bool[] reportFailed = new bool[2];
        private static readonly Dictionary<IntPtr, (AudioClip near, AudioClip far)> swapped = new();

        private static AudioClip Report(float calibreMm)
        {
            int i = calibreMm > BreechDesigns.LargeAutocannonAboveMm ? 1 : 0;
            if (reports[i] != null && !reports[i].WasCollected) return reports[i];
            if (reportFailed[i]) return null;
            try { reports[i] = ShellSounds.Clip(i == 1 ? "gun_autocannon-l.ulw" : "gun_autocannon-s.ulw"); }
            catch (Exception e) { reportFailed[i] = true; Plugin.Logger.LogWarning($"Autocannon report could not be loaded: {e.Message}"); }
            return reports[i];
        }

        private static void RestoreClips(MuzzleFlashEffect fx)
        {
            if (!swapped.TryGetValue(fx.Pointer, out var was)) return;
            swapped.Remove(fx.Pointer);
            try { if (fx.audioSource != null && was.near != null && !was.near.WasCollected) fx.audioSource.clip = was.near; } catch { }
            try { if (fx.longRangeAudioSource != null && was.far != null && !was.far.WasCollected) fx.longRangeAudioSource.clip = was.far; } catch { }
        }

        private static void SwapClips(MuzzleFlashEffect fx)
        {
            if (activeCalibre <= 0f || !ShellSounds.On) return;
            var clip = Report(activeCalibre);
            if (clip == null) return;
            var near = fx.audioSource; var far = fx.longRangeAudioSource;
            if (swapped.Count > 1024) swapped.Clear();
            swapped[fx.Pointer] = (near != null ? near.clip : null, far != null ? far.clip : null);
            foreach (var src in new[] { near, far })
            {
                if (src == null || src.WasCollected) continue;
                bool playing = src.isPlaying;
                src.clip = clip;
                if (playing) { src.Stop(); src.Play(); }
            }
            if (!reportLogged) { reportLogged = true; Plugin.Logger.LogInfo($"Autocannon report: {(activeCalibre > BreechDesigns.LargeAutocannonAboveMm ? "large" : "small")} gun sound in use ({activeCalibre:0} mm)."); }
        }
        private static bool reportLogged;

        internal static void Begin(CannonBehaviour b, float rpm, float calibreMm)
        {
            firingCalibre = calibreMm;
            firing = null;
            if (rpm <= Math.Max(1f, fastRpm?.Value ?? 200f)) return;
            if (!guns.TryGetValue(b.Pointer, out var g))
            {
                if (guns.Count > 512) guns.Clear();
                guns[b.Pointer] = g = new FxGun();
            }
            firing = g;
        }

        internal static void End() { firing = null; firingCalibre = 0f; }

        internal static void PlayBegin()
        {
            activeCalibre = firingCalibre;
            active = firing;
            skipVisual = false;
            if (active == null) return;
            float now = Time.time;
            float gap = 1f / Math.Max(0.5f, flashesPerSecond?.Value ?? 6f);
            if (now - active.LastFlash < gap) skipVisual = true;
            else active.LastFlash = now;
            if (!logged)
            {
                logged = true;
                Plugin.Verb("Autocannon effects: fast-fire muzzle effects in use (flash rate and report voices limited).");
            }
        }

        internal static void PlayEnd() { active = null; activeCalibre = 0f; }

        /// <summary>MuzzleFlashEffect.Setup prefix. Effects are pooled, so the visual is switched every time.</summary>
        internal static void SetupBegin(MuzzleFlashEffect fx)
        {
            RestoreClips(fx);
            // The visual is a VisualEffect (a Behaviour); read it by field offset, as ShellEffects does.
            if (visualOffset == 0)
            {
                visualOffset = -1;
                var f = typeof(MuzzleFlashEffect).GetField("NativeFieldInfoPtr_visualEffect",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (f != null) visualOffset = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
                if (visualOffset <= 0) Plugin.Verb("Autocannon effects: muzzle visual not found; flashes are not limited.");
            }
            if (visualOffset <= 0) return;
            IntPtr component = System.Runtime.InteropServices.Marshal.ReadIntPtr(fx.Pointer, visualOffset);
            if (component == IntPtr.Zero) return;
            var visual = new Behaviour(component);
            bool on = !(active != null && skipVisual);
            if (visual.enabled != on) visual.enabled = on;
        }

        /// <summary>MuzzleFlashEffect.Setup postfix: the report has started; cut this gun's oldest ones.</summary>
        internal static void SetupEnd(MuzzleFlashEffect fx)
        {
            try { SwapClips(fx); } catch (Exception e) { Plugin.Verb($"Autocannon report failed: {e.Message}"); }
            if (active == null)
            {
                if (tokens.ContainsKey(fx.Pointer)) tokens[fx.Pointer] = ++counter; // reused by another gun
                return;
            }
            int token = ++counter;
            if (tokens.Count > 2048) tokens.Clear();
            tokens[fx.Pointer] = token;
            active.Voices.Enqueue((fx, token));
            int limit = Math.Clamp(voices?.Value ?? 3, 1, 16);
            while (active.Voices.Count > limit)
            {
                var (old, oldToken) = active.Voices.Dequeue();
                try
                {
                    if (old == null || old.WasCollected) continue;
                    if (!tokens.TryGetValue(old.Pointer, out int current) || current != oldToken) continue; // already reused
                    foreach (var src in new[] { old.audioSource, old.longRangeAudioSource })
                        if (src != null && !src.WasCollected && src.isPlaying) src.Stop();
                }
                catch { }
            }
        }
    }

    [HarmonyPatch(typeof(CannonMuzzleFlashEffectsAssemblyStage), nameof(CannonMuzzleFlashEffectsAssemblyStage.PlayEffect))]
    internal static class AutocannonFlashPatch
    {
        private static void Prefix() { try { AutocannonFx.PlayBegin(); } catch { } }
        private static void Postfix() => AutocannonFx.PlayEnd();
    }

    [HarmonyPatch(typeof(MuzzleFlashEffect), nameof(MuzzleFlashEffect.Setup))]
    internal static class AutocannonFlashSetupPatch
    {
        private static void Prefix(MuzzleFlashEffect __instance) { try { AutocannonFx.SetupBegin(__instance); } catch { } }
        private static void Postfix(MuzzleFlashEffect __instance) { try { AutocannonFx.SetupEnd(__instance); } catch { } }
    }

    /// <summary>
    /// A fluted barrel is lighter: half the mass of the last barrel group (the one drawn fluted) comes off the
    /// cannon. CannonBlueprint.RecalculatePhysicalValues works the cannon's mass out; the last group's share of
    /// the barrel is taken by steel volume (tube wall x length per segment), so no density is assumed.
    /// </summary>
    [HarmonyPatch(typeof(CannonBlueprint), nameof(CannonBlueprint.RecalculatePhysicalValues))]
    internal static class FlutedMassPatch
    {
        private static readonly HashSet<IntPtr> logged = new();

        private static float Volume(BarrelBlueprint group, float bore)
        {
            float v = 0f;
            var segments = group?.segments;
            if (segments == null) return 0f;
            for (int i = 0; i < segments.Length; i++)
            {
                var s = segments[i];
                if (s == null) continue;
                float wall = Math.Max(0f, (s.StartThicknessMetres + s.EndThicknessMetres) * 0.5f);
                float outer = bore * 0.5f + wall;
                v += MathF.PI * (outer * outer - bore * bore * 0.25f) * Math.Max(0f, s.LengthMetres);
            }
            return v;
        }

        private static void Postfix(CannonBlueprint __instance)
        {
            try
            {
                var s = LauncherData.AutocannonFind(__instance);
                if (s == null || !s.Fluted) return;
                var groups = __instance.groups;
                if (groups == null || groups.Length == 0) return;
                float bore = Math.Max(1f, __instance.Caliber) / 1000f;
                float all = 0f, last = 0f;
                for (int i = 0; i < groups.Length; i++)
                {
                    float v = Volume(groups[i], bore);
                    all += v;
                    if (i == groups.Length - 1) last = v;
                }
                if (!(all > 0f) || !(last > 0f)) return;
                float before = __instance.mass;
                float barrel = before - __instance.BreechMass - __instance.MuzzleMass;
                if (!(barrel > 0f)) return;
                float saved = 0.5f * barrel * last / all;
                __instance.mass = before - saved;
                if (logged.Add(__instance.Pointer))
                    Plugin.Verb($"Fluted barrel: {saved:0.#} kg off the last barrel group ({before:0.#} -> {before - saved:0.#} kg).");
            }
            catch (Exception e) { Plugin.Verb($"Fluted barrel mass failed: {e.Message}"); }
        }
    }
}
