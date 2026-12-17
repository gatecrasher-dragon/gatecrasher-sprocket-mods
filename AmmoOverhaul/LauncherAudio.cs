using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.AudioSystems;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Launcher sounds, embedded in the DLL as 16-bit mono WAVs: the launch (blast at the launcher, fading
    /// out) and the motor loop that flies with each round until burnout. Both go through the game's
    /// volume control as effects.
    /// </summary>
    internal static class LauncherAudio
    {
        private static AudioClip launchClip, loopClip;
        private static bool loadFailed;
        internal const float LoopFull = 0.7f;
        internal static int LoopVoices;
        private static readonly Dictionary<IntPtr, AudioSourceVolumeControl> controls = new();

        /// <summary>Sets a source's level (0..1 of its full volume) through the game's effects volume control.</summary>
        internal static void SetLevel(AudioSource src, float full, float level)
        {
            if (src == null || src.WasCollected) return;
            float v = full * Mathf.Clamp01(level);
            if (controls.TryGetValue(src.Pointer, out var vc) && vc != null && !vc.WasCollected)
            {
                try { vc.SetVolumeMultiplier(v); return; } catch { }
            }
            src.volume = v;
        }

        internal static void Forget(AudioSource src)
        {
            if (src != null) controls.Remove(src.Pointer);
        }

        /// <summary>
        /// Removes a source and its volume control together. The control is registered with the game's mixer,
        /// which sets the source's volume on every remix (pausing does one): a control left behind with its
        /// source destroyed crashes it.
        /// </summary>
        internal static void Destroy(AudioSource src)
        {
            if (src == null || src.WasCollected) return;
            try { src.Stop(); } catch { }
            if (controls.TryGetValue(src.Pointer, out var vc) && vc != null && !vc.WasCollected)
            {
                try { vc.enabled = false; } catch { } // unregisters it now
                UnityEngine.Object.Destroy(vc);
            }
            controls.Remove(src.Pointer);
            UnityEngine.Object.Destroy(src);
        }

        private static bool Ready()
        {
            if (launchClip != null && !launchClip.WasCollected && loopClip != null && !loopClip.WasCollected) return true;
            if (loadFailed) return false;
            try
            {
                launchClip = Clip("missile_launch.wav");
                loopClip = Clip("missile_flight.wav");
                LauncherLog.Verb($"Audio: launch {launchClip.length:0.00} s, flight loop {loopClip.length:0.00} s at {loopClip.frequency} Hz.");
                return true;
            }
            catch (Exception e)
            {
                loadFailed = true;
                LauncherLog.Error($"Audio: sounds could not be loaded: {e.Message}");
                return false;
            }
        }

        internal static AudioClip Clip(string name)
        {
            using var s = typeof(LauncherAudio).Assembly.GetManifestResourceStream("AmmoOverhaul.Resources." + name)
                          ?? throw new FileNotFoundException(name);
            using var r = new BinaryReader(s);
            if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException(name + ": not a WAV");
            r.ReadInt32();
            if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException(name + ": not a WAV");
            int rate = 0, channels = 1, bits = 16;
            float[] data = null;
            while (s.Position + 8 <= s.Length)
            {
                string id = new string(r.ReadChars(4));
                int len = r.ReadInt32();
                if (id == "fmt ")
                {
                    r.ReadInt16(); channels = r.ReadInt16(); rate = r.ReadInt32(); r.ReadInt32(); r.ReadInt16(); bits = r.ReadInt16();
                    if (len > 16) r.ReadBytes(len - 16);
                }
                else if (id == "data")
                {
                    if (bits != 16) throw new InvalidDataException(name + ": 16-bit only");
                    int n = len / 2;
                    data = new float[n];
                    for (int i = 0; i < n; i++) data[i] = r.ReadInt16() / 32768f;
                }
                else r.ReadBytes(len);
            }
            if (data == null || rate <= 0) throw new InvalidDataException(name + ": no audio");
            return MakeClip(name, data, channels, rate);
        }

        /// <summary>
        /// AudioClip.Create, CreateUserSound and SetData cannot run in this build: their interop bodies use span
        /// helpers the IL2CPP runtime does not have, or could not be unstripped at all. The native calls they
        /// wrap can be made directly: construct the clip, create its sound (empty name), then set the samples
        /// through a span wrapper pointing at pinned managed memory.
        /// </summary>
        /// <summary>Same layout as Unity's ManagedSpanWrapper (its interop fields are read-only).</summary>
        [StructLayout(LayoutKind.Explicit)]
        private struct SpanWrap
        {
            [FieldOffset(0)] public IntPtr Begin;
            [FieldOffset(8)] public int Length;
        }

        internal static AudioClip MakeClip(string name, float[] data, int channels, int rate)
        {
            AudioClip clip = null;
            try { clip = AudioClip.Construct_Internal(); }
            catch (Exception e) { LauncherLog.Verb($"Audio: Construct_Internal failed ({e.Message}); trying the raw handle."); }
            if (clip == null)
            {
                IntPtr h = AudioClip.Construct_Internal_Injected();
                IntPtr obj = IL2CPP.il2cpp_gchandle_get_target(h);
                if (obj == IntPtr.Zero) throw new InvalidOperationException(name + ": no clip object");
                clip = new AudioClip(obj);
            }
            IntPtr native = clip.m_CachedPtr;
            if (native == IntPtr.Zero) throw new InvalidOperationException(name + ": clip has no native object");

            var empty = new SpanWrap();
            AudioClip.CreateUserSound_Injected(native, ref Unsafe.As<SpanWrap, UnityEngine.Bindings.ManagedSpanWrapper>(ref empty), data.Length / channels, channels, rate, false);

            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            bool ok;
            try
            {
                var span = new SpanWrap { Begin = pin.AddrOfPinnedObject(), Length = data.Length };
                ok = AudioClip.SetData_Injected(native, ref Unsafe.As<SpanWrap, UnityEngine.Bindings.ManagedSpanWrapper>(ref span), 0);
            }
            finally { pin.Free(); }
            if (!ok) throw new InvalidOperationException(name + ": SetData refused the samples");
            try { clip.name = "AmmoOverhaul " + name; } catch { }            clip.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(clip);
            return clip;
        }

        /// <summary>An effects-volume audio source on a new (or given) object, set up before it is enabled.</summary>
        internal static AudioSource Source(GameObject host, AudioClip clip, float volume, bool loop, float minDistance)
        {
            bool wasActive = host.activeSelf;
            if (wasActive) host.SetActive(false);
            var src = host.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = loop;
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = minDistance;
            src.maxDistance = 3000f;
            src.dopplerLevel = 1f;
            src.volume = volume;
            src.pitch = 1f + UnityEngine.Random.Range(-0.04f, 0.04f);
            try
            {
                var vc = host.AddComponent<AudioSourceVolumeControl>();
                vc.player = src;
                vc.audioType = Sprocket.AudioSystems.AudioType.Effect;
                vc.volumeMultiplier = volume;
                controls[src.Pointer] = vc;
            }
            catch (Exception e) { LauncherLog.Verb($"Audio: volume control not attached ({e.Message})."); }
            host.SetActive(true);
            return src;
        }

        /// <summary>The launch, at the launcher.</summary>
        internal static void PlayLaunch(Vector3 at)
        {
            if (!Ready()) return;
            try
            {
                var go = new GameObject("AmmoOverhaul_LaunchSound") { hideFlags = HideFlags.DontSave };
                go.transform.position = at;
                var src = Source(go, launchClip, 1f, false, 25f);
                src.Play();
                UnityEngine.Object.Destroy(go, launchClip.length / Math.Max(0.5f, src.pitch) + 0.2f);
                Forget(src);
            }
            catch (Exception e) { LauncherLog.Error($"Audio: launch sound failed: {e.Message}"); }
        }

        /// <summary>The motor loop on a flying round; null when there are already enough of them.</summary>
        internal static AudioSource StartLoop(GameObject round)
        {
            if (round == null || !Ready()) return null;
            try
            {
                var src = Source(round, loopClip, LoopFull, true, 12f);
                SetLevel(src, LoopFull, 0f); // rises with the round's speed
                src.time = UnityEngine.Random.Range(0f, loopClip.length * 0.9f); // salvos do not phase
                src.Play();
                LoopVoices++;
                return src;
            }
            catch (Exception e) { LauncherLog.Error($"Audio: flight loop failed: {e.Message}"); return null; }
        }
    }
}
