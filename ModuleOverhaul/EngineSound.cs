using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Powertrains.EngineAudioEffects;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Powertrains;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>A replacement sound for an engine type. Null clips keep the vanilla ones.</summary>
    public sealed class EngineSoundSet
    {
        /// <summary>Running loops, low to high intensity (crossfaded by rpm).</summary>
        public AudioClip[] Running;
        public AudioClip Idle, Start, Stop, Rev;
        /// <summary>Pitch at idle rpm and at max rpm.</summary>
        public float PitchMin = 0.6f, PitchMax = 1.25f;
        /// <summary>Pitch and running blend follow the turbine's gas generator, not the output shaft.</summary>
        public bool FollowSpool;
        /// <summary>Leave the controller's own pitch mapping alone (sets made to sit beside the vanilla loops).</summary>
        public bool KeepPitch;
    }

    /// <summary>
    /// Sound type of every engine, and the hook that swaps its sound. Each engine gets a type key when its battle
    /// behaviour is set up; a sound registered for that key (or the nearest shorter key) replaces the vanilla
    /// clips in its audio controller. Engines with no registered sound keep the vanilla sound.
    /// Keys:
    ///   turbine/transaxial, turbine/coaxial
    ///   piston/{gasoline|high-octane|diesel}/{four-stroke|two-stroke}/{inline|v|radial}
    /// Lookup falls back segment by segment: piston/diesel/two-stroke/v, then piston/diesel/two-stroke,
    /// piston/diesel, piston.
    /// </summary>
    internal static class EngineSound
    {
        internal static readonly string[] KnownTypes = BuildKnown();

        private static string[] BuildKnown()
        {
            var list = new List<string> { "turbine/coaxial" };
            foreach (var f in new[] { "gasoline", "high-octane", "diesel" })
                foreach (var s in new[] { "four-stroke", "two-stroke" })
                    foreach (var l in new[] { "inline", "v", "radial", "flat" })
                        list.Add($"piston/{f}/{s}/{l}");
            return list.ToArray();
        }

        /// <summary>Sound type key of an engine blueprint.</summary>
        internal static string TypeOf(EngineBlueprint bp)
        {
            if (bp == null) return "piston/gasoline/four-stroke/inline";
            var t = Turbine.Get(bp);
            if (t != null) return "turbine/coaxial";
            var o = EngineOptions.Get(bp.Pointer);
            string fuel = EngineOptions.FuelOf(bp) switch { FuelType.Diesel => "diesel", FuelType.HighOctane => "high-octane", _ => "gasoline" };
            string stroke = o?.TwoStroke == true ? "two-stroke" : "four-stroke";
            string layout = (int)bp.EngineLayout switch { 1 => o?.Flat == true ? "flat" : "v", 3 => "radial", _ => "inline" };
            return $"piston/{fuel}/{stroke}/{layout}";
        }

        // ---- registry -----------------------------------------------------------------------------------

        private static readonly Dictionary<string, Func<EngineSoundSet>> providers = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, EngineSoundSet> built = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Registers a sound for a type key (replaces any earlier one). The provider runs on first use.</summary>
        internal static void Register(string key, Func<EngineSoundSet> provider)
        {
            if (string.IsNullOrEmpty(key) || provider == null) return;
            providers[key] = provider;
            built.Remove(key);
        }

        private static EngineSoundSet Resolve(string key)
        {
            for (string k = key; !string.IsNullOrEmpty(k); k = k.Contains('/') ? k.Substring(0, k.LastIndexOf('/')) : null)
            {
                if (built.TryGetValue(k, out var s)) return s;
                if (providers.TryGetValue(k, out var p))
                {
                    try { s = p(); } catch (Exception e) { Plugin.Logger.LogError($"Engine sound '{k}' failed: {e.Message}"); s = null; }
                    built[k] = s;
                    return s;
                }
            }
            return null;
        }

        // ---- engine behaviour -> type -------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, string> typeOfBehaviour = new();

        internal static string TypeOfBehaviour(IntPtr behaviour) => typeOfBehaviour.TryGetValue(behaviour, out var k) ? k : null;

        [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.SetBlueprint))]
        internal static class SetBlueprintPatch
        {
            private static void Postfix(EngineBehaviour __instance, IEngineBlueprint blueprint)
            {
                try
                {
                    if (typeOfBehaviour.Count > 1024) typeOfBehaviour.Clear();
                    var bp = blueprint?.TryCast<EngineBlueprint>();
                    typeOfBehaviour[__instance.Pointer] = TypeOf(bp);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound type failed: {e.Message}"); }
            }
        }

        // ---- the audio controller hook ------------------------------------------------------------------

        // EngineAudioController: engine (IEngineAudioSource = EngineBehaviour) 0x18.
        private const int AcEngine = 0x18;
        private static readonly Dictionary<IntPtr, int> pending = new();       // controller -> frames left to wait for the type
        private static readonly HashSet<IntPtr> spoolControllers = new();

        // Controllers are picked up on their first update: the game builds them natively, which a constructor patch
        // never sees (Il2CppInterop cannot detour that constructor).
        private static readonly HashSet<IntPtr> seen = new();

        private static void FirstSight(IntPtr controller)
        {
            if (!seen.Add(controller)) return;
            if (pending.Count > 1024) pending.Clear();
            pending[controller] = 600;
            spoolControllers.Remove(controller);
        }

        [HarmonyPatch(typeof(EngineAudioController), nameof(EngineAudioController.UpdateAudio))]
        internal static class UpdatePatch
        {
            private static void Prefix(EngineAudioController __instance)
            {
                FirstSight(__instance.Pointer);
                if (pending.Count == 0 || !pending.TryGetValue(__instance.Pointer, out int left)) return;
                try
                {
                    IntPtr engine = Raw.P(__instance.Pointer, AcEngine);
                    string key = TypeOfBehaviour(engine);
                    if (key == null)
                    {
                        if (left <= 1) pending.Remove(__instance.Pointer);
                        else pending[__instance.Pointer] = left - 1;
                        return;
                    }
                    pending.Remove(__instance.Pointer);
                    var set = Resolve(key);
                    if (set != null) Apply(__instance, engine, set, key);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound failed: {e.Message}"); pending.Remove(__instance.Pointer); }
            }
        }

        [HarmonyPatch(typeof(EngineAudioController), nameof(EngineAudioController.RunningStateUpdate))]
        internal static class RunningPatch
        {
            private static void Prefix(EngineAudioController __instance, ref EngineAudioParameters info)
            {
                if (spoolControllers.Count == 0 || !spoolControllers.Contains(__instance.Pointer)) return;
                float spool = Turbine.SpoolOf(Raw.P(__instance.Pointer, AcEngine));
                if (spool < 0f) return;
                unsafe { *(float*)((byte*)Unsafe.AsPointer(ref info) + 4) = info.IdleRPM + spool * (info.MaxRPM - info.IdleRPM); }   // RPM +4
            }
        }

        private static void Apply(EngineAudioController c, IntPtr engine, EngineSoundSet set, string key)
        {
            var running = c.runningClips;
            if (set.Running != null && set.Running.Length > 0 && running != null)
            {
                for (int i = 0; i < running.Length; i++)
                    running[i] = set.Running[Math.Min(set.Running.Length - 1, i * set.Running.Length / Math.Max(1, running.Length))];
                if (c.runningA != null) c.runningA.requestedClip = set.Running[0];
                if (c.runningB != null) c.runningB.requestedClip = set.Running[0];
            }
            if (set.Idle != null && c.idle != null) { c.idle.requestedClip = set.Idle; c.idle.loop = true; }
            if (set.Start != null && c.startup != null) { c.startup.requestedClip = set.Start; c.startup.loop = false; }
            if (set.Stop != null && c.shutdown != null) { c.shutdown.requestedClip = set.Stop; c.shutdown.loop = false; }
            if (set.Rev != null && c.accelerate != null) { c.accelerate.requestedClip = set.Rev; c.accelerate.loop = true; }
            if (!set.KeepPitch)
            {
            float max = Math.Max(100f, new EngineBehaviour(engine).MaxRPM);
            c.pitchRPMMapping = new Sprocket.Range(max * 0.2f, max);
            c.pitchRange = new Sprocket.Range(set.PitchMin, set.PitchMax);
            c.pitchMultiplier = 1f;
            }
            if (set.FollowSpool) spoolControllers.Add(c.Pointer);
            Plugin.Verb($"Engine sound: {key}.");
        }

        internal static void Prune()
        {
            if (spoolControllers.Count > 1024) spoolControllers.Clear();
            if (seen.Count > 4096) seen.Clear();
        }
    }
}
