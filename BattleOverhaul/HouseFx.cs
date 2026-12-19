using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.VFX;

namespace BattleOverhaul
{
    /// <summary>
    /// Dust and sound for a collapsing house section.
    /// Dust: the smoke graph from the impact-effects bundle (AmmoOverhaul's, found if it is loaded; otherwise our own
    /// embedded copy), driven as a heavy plaster-and-brick cloud: a billow rolling out from the base toward the fall,
    /// a puff from the top as the roof goes, and a slow haze that hangs for several seconds.
    /// Sound: synthesised once per battle (three variants): the crack of the wall going, a low rumble, then bricks and
    /// tiles clattering down. Sounds in Assets\Sounds\collapse*.wav (16-bit PCM) are used instead when present.
    /// </summary>
    internal static class HouseFx
    {
        private sealed class Puff { public GameObject Go; public VisualEffect V; public float Rate, StartAt, StopAt, EndAt; public bool Started, Stopped, Probed; }
        private static int probes; // debug: particle counts of the first few emitters, a second after they start

        private static VisualEffectAsset smoke;
        private static bool smokeTried;
        private static readonly List<Puff> puffs = new();
        private static readonly List<AudioClip> clips = new();
        private static bool clipsTried;
        private static readonly System.Random rng = new();
        public static string Note = "";

        public static void Reset()
        {
            foreach (var p in puffs) if (p.Go != null) UnityEngine.Object.Destroy(p.Go);
            puffs.Clear();
        }

        // ---------------------------------------------------------------- dust

        internal static VisualEffectAsset Smoke()
        {
            if (smokeTried) return smoke;
            smokeTried = true;
            try
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<VisualEffectAsset>())
                    if (a != null && a.name == "Smoke") { smoke = a; Note = "dust: shared smoke"; break; }
                // AmmoOverhaul present: ask its loader, so the bundle is never opened twice (the second open fails).
                if (smoke == null)
                {
                    var bundles = Type.GetType("AmmoOverhaul.Bundles, AmmoOverhaul");
                    var load = bundles?.GetMethod("Load", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (load != null)
                    {
                        smoke = load.MakeGenericMethod(typeof(VisualEffectAsset)).Invoke(null, new object[] { "impactfx", "Smoke.vfx" }) as VisualEffectAsset;
                        Note = smoke != null ? "dust: AmmoOverhaul's smoke" : "dust: AmmoOverhaul has no smoke";
                        if (smoke == null) { Plugin.Logger.LogInfo("House " + Note); return null; }
                    }
                }
                if (smoke == null)
                {
                    using var s = typeof(HouseFx).Assembly.GetManifestResourceStream("BattleOverhaul.impactfx.bundle");
                    if (s != null)
                    {
                        var bytes = new byte[s.Length]; int read = 0;
                        while (read < bytes.Length) { int n = s.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                        string file = Path.Combine(Path.GetTempPath(), $"BattleOverhaul-impactfx-{bytes.Length}.bundle");
                        if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length) File.WriteAllBytes(file, bytes);
                        var ab = AssetFolder.OpenBundle(file);
                        if (ab != null) smoke = AssetFolder.LoadBundleAsset<VisualEffectAsset>(ab, "Smoke");
                        Note = smoke != null ? "dust: own bundle" : "dust: bundle failed " + AssetFolder.LastBundleError;
                    }
                }
                if (smoke != null) smoke.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                else if (Note == "") Note = "dust: no smoke effect";
            }
            catch (Exception e) { Note = "dust: " + e.Message; }
            Plugin.Logger.LogInfo("House " + Note);
            return smoke;
        }

        /// <summary>
        /// A cinematic collapse cloud for a section with these bounds, falling toward dir (it lands about 1.6 s later).
        /// The smoke graph holds 128 particles per emitter, so the cloud is many emitters of large, long-lived particles:
        /// a column boiling up as it breaks, a surge rolling out 15-20 m along the ground when it lands, and a heavy
        /// pall that hangs over the ruin for most of a minute before it thins and drifts off.
        /// </summary>
        public static void Dust(Bounds b, Vector3 dir)
        {
            var asset = Smoke();
            if (asset == null) return;
            float size = Mathf.Clamp(Mathf.Max(b.size.x, b.size.z), 3f, 14f), k = Mathf.Clamp(size / 6f, 0.7f, 1.5f);
            var floor = new Vector3(b.center.x, b.min.y + 0.3f, b.center.z);
            var side = Vector3.Cross(Vector3.up, dir);
            bool heavy = puffs.Count < MaxPuffs - 18;
            // The cloud hides tanks from the AI too: a short, tall column while it falls, then the pall over the ruin.
            try
            {
                float now = Time.time;
                TreeConcealment.AddCloud(floor, size * 0.6f, b.max.y + 4f, now + 0.8f, 6f, 6f);
                TreeConcealment.AddCloud(floor + dir * size * 0.3f, Mathf.Clamp(size * 1.3f, 9f, 16f), floor.y + 8f, now + 1.6f, 30f, 20f);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("House dust concealment: " + e.Message); }
            // 1. Breaking: a column boiling up from the falling walls and roof.
            for (int i = 0; i < 3; i++)
            {
                var at = new Vector3(b.center.x, Mathf.Lerp(b.min.y + 2f, b.max.y, i / 2f), b.center.z) + side * UnityEngine.Random.Range(-1f, 1f) * size * 0.25f;
                Emit(at, Vector3.up * (0.7f + i * 0.25f) + dir * 1.5f, 2f, 3f * k, 8f * k, 0f, 1.2f, 6f, 110f, new Vector3(0f, -0.25f, 0f), 0.9f); // brief: it settles as the walls come down
            }
            // 2. Landing: a surge pushed out along the ground, mostly the way it fell, some all round.
            int ring = heavy ? 8 : 4;
            for (int i = 0; i < ring; i++)
            {
                float a = i / (float)ring * Mathf.PI * 2f;
                var outward = (Mathf.Cos(a) * dir + Mathf.Sin(a) * side).normalized;
                float bias = 0.55f + 0.45f * Mathf.Max(0f, Vector3.Dot(outward, dir));
                var at = floor + outward * size * 0.35f;
                Emit(at, outward * 7.5f * bias + Vector3.up * 0.6f, 2.2f, 2.6f * k, 10f * k, 1.35f, 1.1f, 22f, 120f, new Vector3(0f, -0.03f, 0f), 1f);
            }
            if (!heavy) return;
            // 3. The pall: huge, slow, hanging over the ruin for most of a minute and drifting downwind.
            var drift = new Vector3(0.22f, -0.02f, 0.12f);
            for (int i = 0; i < 4; i++)
            {
                var at = floor + Vector3.up * (1.5f + i * 0.4f) + (dir * (i - 1.5f) + side * ((i & 1) == 0 ? 1f : -1f)) * size * 0.35f;
                Emit(at, Vector3.up * 0.05f + dir * 0.7f, 1.6f, 7f * k, 16f * k, 1.8f, 7f, 45f, 18f, drift, 0.6f); // low and wide: it spreads, never climbs
            }
        }

        /// <summary>Emitters alive at once, all collapses together; past it a collapse gets only its column and a short surge.</summary>
        private const int MaxPuffs = 64;

        /// <summary>Emitters alive now (splashes keep under the cap).</summary>
        internal static int Live => puffs.Count;

        internal static void Emit(Vector3 at, Vector3 vel, float divergence, float size0, float size1, float delay, float burst, float life, float rate, Vector3 force, float alpha, Gradient colour = null, float drag = 1.1f)
        {
            try
            {
                var go = new GameObject("BO house dust") { hideFlags = HideFlags.DontSave };
                go.transform.position = at;
                var v = go.AddComponent<VisualEffect>();
                v.visualEffectAsset = Smoke();
                v.SetFloat("Spawn Rate", delay > 0f ? 0f : rate);
                v.SetVector3("Initial Velocity_vector", vel);
                v.SetFloat("Initial Velocity Divergence", divergence);
                v.SetVector3("Global Force_vector", force);
                v.SetFloat("Drag", drag);
                // Bounds (local, like AmmoOverhaul's): the graph's own are sized for a shell impact, and the cloud grows to tens of
                // metres; a system whose bounds leave every camera's view is culled and stops simulating.
                v.SetVector3("Bounds_center", new Vector3(0f, 6f, 0f)); v.SetVector3("Bounds_size", new Vector3(60f, 30f, 60f));
                v.SetFloat("LifeTime", life);
                v.SetAnimationCurve("Size Over Life", new AnimationCurve(new Keyframe(0f, size0 * 0.8f), new Keyframe(0.15f, size0 * 1.6f), new Keyframe(1f, size1 * 1.6f)));
                v.SetGradient("Color Over Life", colour ?? DustColour(alpha));
                v.Play();
                float now = Time.time;
                puffs.Add(new Puff { Go = go, V = v, Rate = rate, StartAt = now + delay, Started = delay <= 0f, StopAt = now + delay + burst, EndAt = now + delay + burst + life + 0.5f });
            }
            catch (Exception e) { Plugin.Logger.LogWarning("House dust emit: " + e.Message); }
        }

        /// <summary>Plaster and brick dust: a dull warm grey-brown, at a modest HDR scale so it reads as dust, not steam.</summary>
        private static Gradient DustColour(float alpha)
        {
            float k = Plugin.HouseDustBrightness.Value;
            var c0 = new Color(0.40f, 0.35f, 0.29f) * k; var c1 = new Color(0.47f, 0.44f, 0.39f) * k;
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f * alpha, 0.07f), new GradientAlphaKey(0.55f * alpha, 0.5f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        public static void Tick()
        {
            float now = Time.time;
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                var p = puffs[i];
                if (p.Go == null) { puffs.RemoveAt(i); continue; }
                if (!p.Started && now >= p.StartAt) { p.Started = true; try { p.V.SetFloat("Spawn Rate", p.Rate); } catch { } }
                if (p.Started && !p.Stopped && now >= p.StopAt) { p.Stopped = true; try { p.V.SetFloat("Spawn Rate", 0f); } catch { } }
                if (p.Started && !p.Probed && now >= p.StartAt + 1f && probes < 8) { p.Probed = true; probes++; try { Plugin.Logger.LogInfo($"House dust probe: alive {p.V.aliveParticleCount}, awake {p.V.HasAnySystemAwake()}, culled {p.V.culled}, asset {p.V.visualEffectAsset?.name}, at {p.Go.transform.position}, rate {p.Rate}"); } catch (Exception e) { Plugin.Logger.LogInfo("House dust probe: " + e.Message); } }
                if (now >= p.EndAt) { UnityEngine.Object.Destroy(p.Go); puffs.RemoveAt(i); }
            }
        }

        // ---------------------------------------------------------------- sound

        /// <summary>A one-shot 3D sound at a point, through the game's effect volume.</summary>
        internal static void Play(AudioClip clip, Vector3 at, float volume, float pitch, float minDistance, float maxDistance)
        {
            if (clip == null) return;
            var go = new GameObject("BO sound") { hideFlags = HideFlags.DontSave };
            go.transform.position = at;
            go.SetActive(false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip; src.loop = false; src.playOnAwake = false;
            src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = minDistance; src.maxDistance = maxDistance; src.dopplerLevel = 0f;
            src.volume = volume; src.pitch = pitch;
            try
            {
                var vc = go.AddComponent<Sprocket.AudioSystems.AudioSourceVolumeControl>();
                vc.player = src; vc.audioType = Sprocket.AudioSystems.AudioType.Effect; vc.volumeMultiplier = src.volume;
            }
            catch { }
            go.SetActive(true);
            src.Play();
            UnityEngine.Object.Destroy(go, clip.length / Math.Max(0.1f, pitch) + 0.3f);
        }

        public static void Sound(Vector3 at, float size)
        {
            if (!clipsTried) { clipsTried = true; LoadClips(); }
            if (clips.Count == 0) return;
            var clip = clips[rng.Next(clips.Count)];
            var go = new GameObject("BO house collapse") { hideFlags = HideFlags.DontSave };
            go.transform.position = at;
            go.SetActive(false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip; src.loop = false; src.playOnAwake = false;
            src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 30f; src.maxDistance = 3000f; src.dopplerLevel = 0f;
            src.volume = Mathf.Clamp(size / 12f, 0.6f, 1f);
            src.pitch = Mathf.Clamp(1.15f - size / 60f, 0.85f, 1.1f) * (1f + (float)(rng.NextDouble() - 0.5) * 0.08f);
            try
            {
                var vc = go.AddComponent<Sprocket.AudioSystems.AudioSourceVolumeControl>();
                vc.player = src; vc.audioType = Sprocket.AudioSystems.AudioType.Effect; vc.volumeMultiplier = src.volume;
            }
            catch { }
            go.SetActive(true);
            src.Play();
            UnityEngine.Object.Destroy(go, clip.length / src.pitch + 0.3f);
        }

        private static void LoadClips()
        {
            try
            {
                string dir = Path.Combine(AssetFolder.Root, "Sounds");
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "collapse*.wav"))
                        try { clips.Add(Wav(f)); } catch (Exception e) { Plugin.Logger.LogWarning($"House sound {Path.GetFileName(f)}: {e.Message}"); }
                if (clips.Count == 0)
                    for (int i = 0; i < 3; i++) clips.Add(MakeClip("house collapse " + i, Synth(1000 + i), 1, Rate));
                Plugin.Logger.LogInfo($"House collapse sounds: {clips.Count}");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("House sounds: " + e.Message); }
        }

        private const int Rate = 44100;

        /// <summary>A building section coming down: crack, rumble, and a long tail of falling masonry.</summary>
        private static float[] Synth(int seed)
        {
            var r = new System.Random(seed);
            float R() => (float)r.NextDouble();
            int n = (int)(Rate * 5.5f);
            var o = new float[n];
            // 1. The crack: a sharp, bright burst with a low thump under it.
            float lp = 0f, thump = 0f;
            for (int i = 0; i < Rate * 0.35f; i++)
            {
                float t = i / (float)Rate;
                float e = Mathf.Exp(-t * 18f);
                lp += (R() * 2f - 1f - lp) * 0.35f;
                thump = Mathf.Sin(2f * Mathf.PI * (55f - 25f * t) * t) * Mathf.Exp(-t * 9f);
                o[i] += lp * e * 0.9f + thump * 0.8f;
            }
            // 2. The rumble: brown noise, low-passed, swelling and dying over ~4 s.
            float b = 0f, l1 = 0f, l2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                b = Mathf.Clamp(b + (R() * 2f - 1f) * 0.06f, -1f, 1f) * 0.998f;
                l1 += (b - l1) * 0.02f; l2 += (l1 - l2) * 0.02f;
                float env = Mathf.Min(1f, t / 0.25f) * Mathf.Exp(-Mathf.Max(0f, t - 0.4f) * 0.9f);
                o[i] += l2 * env * 9f;
            }
            // 3. Masonry: hundreds of short knocks (bricks, tiles, beams), thick early, thinning out.
            int grains = 380 + r.Next(80);
            for (int g = 0; g < grains; g++)
            {
                float t0 = 0.08f + Mathf.Pow(R(), 1.8f) * 4.6f;
                float amp = (0.08f + R() * 0.3f) * Mathf.Exp(-t0 * 0.5f);
                float f = 180f + R() * R() * 2200f;                 // brick knocks low, tile chinks higher
                float decay = 25f + R() * 60f;
                int s0 = (int)(t0 * Rate), len = (int)(Rate * 0.12f);
                float ph = R() * 6.28f, nl = 0f;
                for (int k = 0; k < len && s0 + k < n; k++)
                {
                    float t = k / (float)Rate;
                    nl += (R() * 2f - 1f - nl) * Mathf.Clamp01(f / 4000f + 0.1f);
                    o[s0 + k] += (Mathf.Sin(ph + 2f * Mathf.PI * f * t) * 0.5f + nl) * amp * Mathf.Exp(-t * decay);
                }
            }
            // Normalise, fade out the end.
            float peak = 1e-4f; foreach (var x in o) peak = Mathf.Max(peak, Mathf.Abs(x));
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, fade = Mathf.Clamp01((5.5f - t) / 0.4f);
                o[i] = (float)Math.Tanh(o[i] / peak * 1.4f) * 0.9f * fade;
            }
            return o;
        }

        internal static AudioClip Wav(string file)
        {
            using var rd = new BinaryReader(File.OpenRead(file));
            if (new string(rd.ReadChars(4)) != "RIFF") throw new InvalidDataException("not a RIFF file");
            rd.ReadInt32();
            if (new string(rd.ReadChars(4)) != "WAVE") throw new InvalidDataException("not a WAVE file");
            int channels = 1, rate = Rate, bits = 16; float[] data = null;
            while (rd.BaseStream.Position + 8 <= rd.BaseStream.Length)
            {
                string id = new string(rd.ReadChars(4)); int len = rd.ReadInt32();
                if (id == "fmt ") { rd.ReadInt16(); channels = rd.ReadInt16(); rate = rd.ReadInt32(); rd.ReadInt32(); rd.ReadInt16(); bits = rd.ReadInt16(); if (len > 16) rd.ReadBytes(len - 16); }
                else if (id == "data")
                {
                    if (bits != 16) throw new InvalidDataException("16-bit only");
                    data = new float[len / 2];
                    for (int i = 0; i < data.Length; i++) data[i] = rd.ReadInt16() / 32768f;
                }
                else rd.ReadBytes(len + (len & 1));
            }
            if (data == null) throw new InvalidDataException("no audio");
            return MakeClip(Path.GetFileNameWithoutExtension(file), data, channels, rate);
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct SpanWrap { [FieldOffset(0)] public IntPtr Begin; [FieldOffset(8)] public int Length; }

        /// <summary>AudioClip.Create cannot run in this build; the native calls it wraps can (as in AmmoOverhaul's LauncherAudio).</summary>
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
            try { clip.name = "BattleOverhaul " + name; } catch { }
            clip.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(clip);
            return clip;
        }
    }
}
