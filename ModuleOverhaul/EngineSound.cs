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
                    Switch(__instance, engine, key);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound failed: {e.Message}"); pending.Remove(__instance.Pointer); }
            }

            /// <summary>After the first pick: follows the engine's type when the player changes it (fuel, strokes,
            /// layout), to another set or back to the vanilla sound.</summary>
            private static void Postfix(EngineAudioController __instance)
            {
                if (applied.Count == 0 || !applied.TryGetValue(__instance.Pointer, out var was)) return;
                try
                {
                    IntPtr engine = Raw.P(__instance.Pointer, AcEngine);
                    string key = TypeOfBehaviour(engine);
                    if (key == null || string.Equals(key, was, StringComparison.OrdinalIgnoreCase)) return;
                    Switch(__instance, engine, key);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound change failed: {e.Message}"); applied.Remove(__instance.Pointer); }
            }
        }

        /// <summary>The controller's own vanilla setup, kept from before any change of ours.</summary>
        private sealed class Original
        {
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AudioClip> Running;
            public AudioClip A, B, Idle, Start, Stop, Acc;
            public bool IdleLoop, StartLoop, StopLoop, AccLoop;
            public float AccVolume, PitchMultiplier;
            public Sprocket.Range AccMapping, PitchMapping, PitchRange;
        }

        private static readonly Dictionary<IntPtr, Original> originals = new();
        private static readonly Dictionary<IntPtr, string> applied = new();   // controller -> type key it now sounds as

        private static Original Keep(EngineAudioController c)
        {
            if (originals.TryGetValue(c.Pointer, out var o)) return o;
            if (originals.Count > 1024) originals.Clear();
            o = new Original
            {
                Running = c.runningClips,
                A = c.runningA?.requestedClip, B = c.runningB?.requestedClip, Idle = c.idle?.requestedClip,
                Start = c.startup?.requestedClip, Stop = c.shutdown?.requestedClip, Acc = c.accelerate?.requestedClip,
                IdleLoop = c.idle?.loop ?? true, StartLoop = c.startup?.loop ?? false, StopLoop = c.shutdown?.loop ?? false, AccLoop = c.accelerate?.loop ?? true,
                AccVolume = c.accelerate?.volumeMultiplier ?? 1f, PitchMultiplier = c.pitchMultiplier,
                AccMapping = c.accelerationVolumeMapping, PitchMapping = c.pitchRPMMapping, PitchRange = c.pitchRange,
            };
            originals[c.Pointer] = o;
            return o;
        }

        /// <summary>Puts the controller's vanilla setup back; channels playing one of our clips go back to the vanilla
        /// clip it stood in for.</summary>
        private static void Restore(EngineAudioController c, Original o)
        {
            var back = new Dictionary<IntPtr, AudioClip>();
            void Back(AudioClip now, AudioClip was) { if (now != null && was != null && now.Pointer != was.Pointer) back.TryAdd(now.Pointer, was); }
            var cur = c.runningClips;
            if (cur != null && o.Running != null)
                for (int i = 0; i < Math.Min(cur.Length, o.Running.Length); i++) Back(cur[i], o.Running[i]);
            c.runningClips = o.Running;
            if (c.runningA != null) { Back(c.runningA.requestedClip, o.A); c.runningA.requestedClip = o.A; }
            if (c.runningB != null) { Back(c.runningB.requestedClip, o.B); c.runningB.requestedClip = o.B; }
            if (c.idle != null) { Back(c.idle.requestedClip, o.Idle); c.idle.requestedClip = o.Idle; c.idle.loop = o.IdleLoop; }
            if (c.startup != null) { Back(c.startup.requestedClip, o.Start); c.startup.requestedClip = o.Start; c.startup.loop = o.StartLoop; }
            if (c.shutdown != null) { Back(c.shutdown.requestedClip, o.Stop); c.shutdown.requestedClip = o.Stop; c.shutdown.loop = o.StopLoop; }
            if (c.accelerate != null) { Back(c.accelerate.requestedClip, o.Acc); c.accelerate.requestedClip = o.Acc; c.accelerate.loop = o.AccLoop; c.accelerate.volumeMultiplier = o.AccVolume; }
            c.accelerationVolumeMapping = o.AccMapping;
            c.pitchRPMMapping = o.PitchMapping;
            c.pitchRange = o.PitchRange;
            c.pitchMultiplier = o.PitchMultiplier;
            spoolControllers.Remove(c.Pointer);
            SwapPlaying(c, back);
        }

        /// <summary>The controller sounds as the given type: vanilla first, then the type's set if it has one.</summary>
        private static void Switch(EngineAudioController c, IntPtr engine, string key)
        {
            var o = Keep(c);
            bool wasOurs = applied.TryGetValue(c.Pointer, out var was) && Resolve(was) != null;
            if (applied.Count > 1024) applied.Clear();
            applied[c.Pointer] = key;
            if (wasOurs) Restore(c, o);
            var set = Resolve(key);
            if (set != null) Apply(c, engine, set, key);
            else if (wasOurs) Plugin.Verb($"Engine sound: {key} (vanilla).");
        }

        /// <summary>Channels already playing a clip in the map switch to its counterpart at the same point in the loop.</summary>
        private static void SwapPlaying(EngineAudioController c, Dictionary<IntPtr, AudioClip> map)
        {
            if (map.Count == 0) return;
            foreach (var ch in new[] { c.aChannel, c.bChannel, c.cChannel })
            {
                var src = ch?.source;
                var now = src?.clip;
                if (now == null || !map.TryGetValue(now.Pointer, out var to)) continue;
                bool playing = src.isPlaying;
                float t = to.length > 0f ? src.time % to.length : 0f;
                src.clip = to;
                if (playing) { src.time = t; src.Play(); src.time = t; }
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
            // Every vanilla clip replaced, against its replacement: used for the layers the set gives no clip of its
            // own (the acceleration layer) and for channels already playing a vanilla clip.
            var swap = new Dictionary<IntPtr, AudioClip>();
            var found = new List<string>();
            void Note(AudioClip from, AudioClip to)
            {
                if (from == null || to == null || from.Pointer == to.Pointer) return;
                if (swap.TryAdd(from.Pointer, to)) found.Add($"{from.name} -> {to.name}");
            }
            var running = c.runningClips;
            if (set.Running != null && set.Running.Length > 0 && running != null)
            {
                // A new array: the vanilla one may be shared with other engines, and is kept to switch back to.
                var mine = new AudioClip[running.Length];
                for (int i = 0; i < running.Length; i++)
                {
                    var ours = set.Running[Math.Min(set.Running.Length - 1, i * set.Running.Length / Math.Max(1, running.Length))];
                    Note(running[i], ours);
                    mine[i] = ours;
                }
                c.runningClips = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AudioClip>(mine);
                if (c.runningA != null) { Note(c.runningA.requestedClip, set.Running[0]); c.runningA.requestedClip = set.Running[0]; }
                if (c.runningB != null) { Note(c.runningB.requestedClip, set.Running[0]); c.runningB.requestedClip = set.Running[0]; }
            }
            if (set.Idle != null && c.idle != null) { Note(c.idle.requestedClip, set.Idle); c.idle.requestedClip = set.Idle; c.idle.loop = true; }
            if (set.Start != null && c.startup != null) { Note(c.startup.requestedClip, set.Start); c.startup.requestedClip = set.Start; c.startup.loop = false; }
            if (set.Stop != null && c.shutdown != null) { Note(c.shutdown.requestedClip, set.Stop); c.shutdown.requestedClip = set.Stop; c.shutdown.loop = false; }
            if (c.accelerate != null)
            {
                // The acceleration layer plays over the running loops while the engine speeds up. With no rev of its
                // own, a set plays its own version of whatever vanilla clip the layer had (else its highest loop),
                // so no vanilla sound is left under ours.
                var old = c.accelerate.requestedClip;
                AudioClip ours = set.Rev
                    ?? (old != null && swap.TryGetValue(old.Pointer, out var mapped) ? mapped : null)
                    ?? (set.Running != null && set.Running.Length > 0 ? set.Running[Math.Max(0, set.Running.Length - 2)] : null);
                if (ours != null) { Note(old, ours); c.accelerate.requestedClip = ours; c.accelerate.loop = true; }
                // Without a rev of its own the layer would only double the running loop (user, 2026-12-30: "it simply
                // overlays the current engine sound, doubling it"): silence it.
                if (set.Rev == null)
                {
                    c.accelerate.volumeMultiplier = 0f;
                    c.accelerationVolumeMapping = new Sprocket.Range(0f, 0f);
                }
            }
            // Channels already playing a vanilla clip switch to ours at the same point in the loop.
            SwapPlaying(c, swap);
            if (found.Count > 0) Plugin.Verb($"Engine sound {key}: vanilla clips replaced: {string.Join(", ", found)}.");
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
            if (applied.Count > 1024) applied.Clear();
            if (originals.Count > 1024) originals.Clear();
        }
    }
}
