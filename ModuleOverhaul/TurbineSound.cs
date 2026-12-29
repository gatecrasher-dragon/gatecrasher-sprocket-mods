using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Powertrains.EngineAudioEffects;
using Sprocket.Vehicles.Powertrains;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Turbine sound (research-turbine.md §3). Clips are synthesised at load: a compressor whine with a blade-pass
    /// tone over a shaft tone and air rush. Coaxial sits higher and thinner, transaxial lower with more rumble.
    /// The vanilla engine audio controller keeps running them; its clips and pitch mapping are swapped, and the
    /// RPM it hears is the gas generator level, so the whine spools rather than following the output shaft.
    /// </summary>
    internal static class TurbineSound
    {
        private const int Rate = 32000;

        private static readonly EngineSoundSet[] sets = new EngineSoundSet[2];

        /// <summary>Registers the synthesised turbine sounds for the two arrangements (built on first use).</summary>
        internal static void Register()
        {
            EngineSound.Register("turbine/transaxial", () => Clips((int)TurbineArrangement.Transaxial));
            EngineSound.Register("turbine/coaxial", () => Clips((int)TurbineArrangement.Coaxial));
        }

        // ---- synthesis --------------------------------------------------------------------------------

        private struct Voice { public float Blade, Shaft, Rumble, Hiss; }

        private static Voice VoiceOf(int arrangement) => arrangement == (int)TurbineArrangement.Coaxial
            ? new Voice { Blade = 1894f, Shaft = 82f, Rumble = 0.25f, Hiss = 0.5f }   // sweeps end on the idle loop's tones (70 and 1610 Hz)
            : new Voice { Blade = 1894f, Shaft = 82f, Rumble = 0.25f, Hiss = 0.5f };

        private static EngineSoundSet Clips(int arrangement)
        {
            if (sets[arrangement] != null) return sets[arrangement];
            var v = VoiceOf(arrangement);
            var rng = new System.Random(1234 + arrangement);
            var set = new EngineSoundSet
            {
                Running = new[]
                {
                    MakeClip($"turbine{arrangement}_run0", Loop(v, 2f, 0.6f, rng), 1, Rate),
                    MakeClip($"turbine{arrangement}_run1", Loop(v, 2f, 0.8f, rng), 1, Rate),
                    MakeClip($"turbine{arrangement}_run2", Loop(v, 2f, 1.0f, rng), 1, Rate),
                },
                Idle = MakeClip($"turbine{arrangement}_idle", Loop(v, 2f, 0.45f, rng), 1, Rate),
                Start = MakeClip($"turbine{arrangement}_start", Sweep(v, 4.5f, 0.05f, 0.45f, true, rng), 1, Rate),
                Stop = MakeClip($"turbine{arrangement}_stop", Sweep(v, 6f, 0.45f, 0.02f, false, rng), 1, Rate),
                Rev = MakeClip($"turbine{arrangement}_rush", Rush(2f, rng), 1, Rate),
                PitchMin = 0.6f, PitchMax = 1.25f, FollowSpool = true,
            };
            // The running and idle loops come from the turbine loop files (made from scratch by tools\sndedit "turbine");
            // the loops built above only stand in when the files are missing. The five loops are already pitched for
            // their place in the range, so the game bends them only a little.
            try
            {
                var loops = PistonSound.Load("turbine");
                if (loops != null) { set.Idle = loops.Idle; set.Running = loops.Running; set.PitchMin = 0.88f; set.PitchMax = 1.1f; }
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Turbine sound: loop files not loaded ({e.Message}); built-in whine used."); }
            sets[arrangement] = set;
            return set;
        }

        /// <summary>Seamless loop: tones at frequencies that fit whole cycles in the loop, noise cross-faded at the seam.</summary>
        private static float[] Loop(Voice v, float seconds, float level, System.Random rng)
        {
            int n = (int)(seconds * Rate);
            float step = 1f / seconds;
            float blade = MathF.Round(v.Blade * (0.7f + 0.3f * level) / step) * step;
            float shaft = MathF.Round(v.Shaft * (0.7f + 0.3f * level) / step) * step;
            var air = LoopNoise(n, rng, 0.06f);
            var hiss = LoopNoise(n, rng, 0.6f);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float tone = 0.35f * MathF.Sin(2f * MathF.PI * blade * t)
                           + 0.12f * MathF.Sin(2f * MathF.PI * blade * 2f * t)
                           + 0.25f * MathF.Sin(2f * MathF.PI * shaft * t)
                           + 0.1f * MathF.Sin(2f * MathF.PI * shaft * 2f * t);
                d[i] = level * tone + v.Rumble * air[i] + v.Hiss * level * hiss[i];
            }
            return Normalise(d, 0.7f);
        }

        /// <summary>Spool up (exponential approach) or down (slow decay), frequency and level together.</summary>
        private static float[] Sweep(Voice v, float seconds, float from, float to, bool up, System.Random rng)
        {
            int n = (int)(seconds * Rate);
            var d = new float[n];
            float pb = 0f, ps = 0f, lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = (float)i / n;
                float k = up ? 1f - MathF.Exp(-u * 4f) : MathF.Exp(-u * 3f);
                float level = up ? from + (to - from) * k / (1f - MathF.Exp(-4f)) : to + (from - to) * k;
                float f = 0.3f + 0.7f * Math.Clamp(level / 0.45f, 0f, 1f);
                pb += 2f * MathF.PI * v.Blade * f * 0.85f / Rate;
                ps += 2f * MathF.PI * v.Shaft * f * 0.85f / Rate;
                float w = (float)(rng.NextDouble() * 2 - 1);
                lp += 0.06f * (w - lp);
                lp2 += 0.6f * (w - lp2);
                float tone = 0.35f * MathF.Sin(pb) + 0.12f * MathF.Sin(2f * pb) + 0.25f * MathF.Sin(ps);
                float amp = Math.Clamp(level / 0.45f, 0f, 1f);
                float fade = up ? Math.Min(1f, i / (0.05f * Rate)) : Math.Min(1f, (n - i) / (0.3f * Rate));
                d[i] = fade * amp * (tone + v.Rumble * 3f * lp + v.Hiss * lp2);
            }
            return Normalise(d, 0.7f);
        }

        private static float[] Rush(float seconds, System.Random rng)
        {
            int n = (int)(seconds * Rate);
            var a = LoopNoise(n, rng, 0.25f);
            var b = LoopNoise(n, rng, 0.03f);
            var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = a[i] - b[i];   // band-passed air
            return Normalise(d, 0.6f);
        }

        private static float[] LoopNoise(int n, System.Random rng, float alpha)
        {
            int fade = Rate / 5;
            var raw = new float[n + fade];
            float lp = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                lp += alpha * ((float)(rng.NextDouble() * 2 - 1) - lp);
                raw[i] = lp;
            }
            var d = new float[n];
            Array.Copy(raw, d, n);
            for (int i = 0; i < fade; i++)
            {
                float w = (float)i / fade;
                d[i] = raw[n + i] * (1f - w) + raw[i] * w;   // the tail runs on into the head
            }
            return Normalise(d, 1f);
        }

        private static float[] Normalise(float[] d, float peak)
        {
            float m = 1e-6f;
            foreach (var x in d) m = Math.Max(m, Math.Abs(x));
            float k = peak / m;
            for (int i = 0; i < d.Length; i++) d[i] *= k;
            return d;
        }

        // ---- clip creation (AudioClip.Create / SetData are broken in this interop; same route as the ammo mod) ----

        [StructLayout(LayoutKind.Explicit)]
        private struct SpanWrap
        {
            [FieldOffset(0)] public IntPtr Begin;
            [FieldOffset(8)] public int Length;
        }

        internal static AudioClip MakeClip(string name, float[] data, int channels, int rate)
        {
            AudioClip clip = null;
            try { clip = AudioClip.Construct_Internal(); } catch { }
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
            try { clip.name = "ModuleOverhaul " + name; } catch { }
            clip.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(clip);
            return clip;
        }

        internal static void Prune()
        {
            EngineSound.Prune();
            EngineEmission.Prune();
        }
    }
}
