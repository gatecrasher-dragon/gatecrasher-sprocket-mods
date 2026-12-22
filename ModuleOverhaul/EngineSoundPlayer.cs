using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Powertrains.EngineAudioEffects;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Powertrains.Layouts;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Plays the recorded engine sound sets (EngineSoundChoice picks the set). Works from the engine's own rpm and
    /// throttle as the game reports them to the engine audio controller, so player and AI tanks sound the same.
    ///
    ///  - On-throttle rpm stages idle / low / mid / high / top, crossfaded by rpm (equal power, log-rpm), each
    ///    pitched to the engine's rpm. Low sits at 1200 rpm (idle -> low switch, user); idle at the engine's idle.
    ///  - Off-throttle low_off / high_off blend in when the throttle closes above the idle zone.
    ///  - Revs (user): a throttle TAP from the idle zone plays rev_short, a HOLD plays rev_long (it bridges idle and
    ///    low). Neither starts when the rpm is already out of the idle zone (at or above the low stage).
    ///    Both start together on the press; the hold decision comes 0.2 s in and crossfades to the long one.
    ///  - Turbo (if the engine has one): the turbo revs replace the plain ones, and the whistle loop plays at the
    ///    turbo's own speed, which lags the engine; blow-off one-shots on a sharp lift where the set has them.
    /// The vanilla controller keeps its start-up and shut-down sounds; only its running voices are muted.
    /// </summary>
    internal static class EngineSoundPlayer
    {
        private static bool mixerCopyWorks = true;
        private static ConfigEntry<bool> enabled;
        private static ConfigEntry<float> volume, pitch, idleVolume;
        private static ConfigEntry<int> heardAtOnce, realVoices;
        private static ConfigEntry<string> stageRpm;

        /// <summary>Mid, high, top stage rpm from the config (user: the 2500 recording belongs at 3000).</summary>
        private static float[] Stages()
        {
            var d = new[] { 3000f, 4250f, 5000f };
            try
            {
                var parts = stageRpm.Value.Split(',');
                if (parts.Length != 3) return d;
                var r = new float[3];
                for (int i = 0; i < 3; i++) r[i] = float.Parse(parts[i].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                return r[0] > 1300f && r[1] > r[0] && r[2] > r[1] ? r : d;
            }
            catch { return d; }
        }

        internal static void Bind(ConfigFile cfg)
        {
            enabled = cfg.Bind("Engine sound", "Recorded engine sounds", true,
                "Play the recorded engine sound sets (EngineSounds folder) instead of the vanilla engine sound.");
            volume = cfg.Bind("Engine sound", "Recorded engine volume", 1f, "Volume of the recorded engine sounds.");
            pitch = cfg.Bind("Engine sound", "Recorded engine pitch", 1.25f, "Pitch multiplier above idle for the recorded engine sounds.");
            idleVolume = cfg.Bind("Engine sound", "Recorded idle volume", 0.6f, "Volume of the idle loop relative to the other stages.");
            heardAtOnce = cfg.Bind("Engine sound", "Engines heard at once", 8, "Only this many engines nearest the camera play their recorded loops (each uses up to two of the game's real voices).");
            realVoices = cfg.Bind("Engine sound", "Real voices", 64, "Sounds Unity plays at once, for the whole game (Unity default 32, most 255). Set at startup.");
            if (heardAtOnce.Value == 4) heardAtOnce.Value = 8;   // the 32-voice default this replaced (user: bump to 64 voices)
            RaiseVoices();
            stageRpm = cfg.Bind("Engine sound", "Stage rpm (mid, high, top)", "3000, 4250, 5000", "Engine rpm at which the mid, high and top recordings play at their own pitch.");
            EngineSoundChoice.Changed += engine =>
            {
                foreach (var p in players.Values) if (p.Engine == engine) p.Reload();
            };
        }

        // rev timing
        private const float PressAt = 0.15f;        // throttle above this counts as pressed
        private const float HoldDecision = 0.2f;    // seconds after the press: still pressed = hold
        private const float HoldFade = 0.08f;
        private const float LoopDuck = 0.5f;        // loops drop by this much while a rev overlay plays
        private const float OffBelow = 0.08f;      // throttle under this = off-throttle
        private const int IdlingState = 8;          // EngineAudioController.State value seen while idling
        private const int RunningState = 4;
        private const int StartingState = 2;        // StartingUp; Shutdown is 1 (State flags: Shutdown 1, StartingUp 2, Running 4, Idling 8)
        private const float RpmGlide = 0.1f;       // seconds: smoothing of the rpm that drives the loops
        private const float StageRamp = 1.1f;      // each stage above low a little louder than the last
        private const float OffLevel = 0.85f;      // off-throttle loops vs their on-throttle stage
        private const float ShiftHold = 1.5f;      // seconds the running state alone keeps the sound on without rpm updates

        // ---- clips ------------------------------------------------------------------------------------

        private static readonly Dictionary<string, AudioClip> clips = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, float> rms = new();
        private static float Rms(string rel) => rel != null && rms.TryGetValue(rel, out float r) ? r : 0f;

        private static AudioClip Clip(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            if (clips.TryGetValue(rel, out var c) && c != null && !c.WasCollected) return c;
            c = null;
            try
            {
                string path = Path.Combine(EngineSoundChoice.Root, rel);
                if (File.Exists(path))
                {
                    var (data, ch, rate) = ReadWav(path);
                    c = TurbineSound.MakeClip(Path.GetFileNameWithoutExtension(rel), data, ch, rate);
                    double sum = 0; for (int i = 0; i < data.Length; i++) sum += data[i] * data[i];
                    rms[rel] = data.Length > 0 ? (float)Math.Sqrt(sum / data.Length) : 0f;
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Engine sound {rel}: {e.Message}"); }
            clips[rel] = c;
            return c;
        }

        /// <summary>16-bit PCM WAV -> interleaved floats.</summary>
        private static (float[] data, int channels, int rate) ReadWav(string path)
        {
            var b = File.ReadAllBytes(path);
            if (b.Length < 12 || b[0] != 'R' || b[8] != 'W') throw new InvalidDataException("not a WAV file");
            int pos = 12, channels = 0, rate = 0, bits = 0;
            while (pos + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                int len = BitConverter.ToInt32(b, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(b, body + 2);
                    rate = BitConverter.ToInt32(b, body + 4);
                    bits = BitConverter.ToInt16(b, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels <= 0) throw new InvalidDataException("only 16-bit PCM is supported");
                    int n = Math.Min(len, b.Length - body) / 2;
                    var d = new float[n];
                    for (int i = 0; i < n; i++) d[i] = BitConverter.ToInt16(b, body + i * 2) / 32768f;
                    return (d, channels, rate);
                }
                pos = body + len + (len & 1);
            }
            throw new InvalidDataException("no data chunk");
        }

        // ---- one engine -------------------------------------------------------------------------------

        private sealed class Voice
        {
            public AudioSource Src;
            public float Grid = 1f;   // rpm the file was built for
            public float Pos, Pitch = 1f, Gain = 1f;   // stage position (rpm or pitch units) for loops; loudness gain
            public void Set(float vol, float pitch)
            {
                if (Src == null) return;
                if (vol < 0.0005f) { if (Src.isPlaying && Src.loop) Src.Pause(); Src.volume = 0f; return; }
                Src.volume = vol * Gain;
                Src.pitch = Mathf.Clamp(pitch, 0.4f, 2.5f);
                if (!Src.isPlaying && Src.loop && Src.clip != null) { Src.UnPause(); if (!Src.isPlaying) Src.Play(); }
            }
        }

        private sealed class Player
        {
            public EngineAudioController Ctrl;
            public IntPtr Engine;
            public GameObject Host;
            public EngineSoundSelect.Choice Choice;
            public bool Turbine;
            public Voice[] On = Array.Empty<Voice>(), Off = Array.Empty<Voice>();
            public Voice RevShort, RevLong, Whistle, Blow, Shift;
            public int CtrlState;
            public float Master;   // last engine volume (no rev duck), for one-shots fired outside Update

            /// <summary>Gear shift one-shot (in or out of gear); a new shift restarts it.</summary>
            public void PlayShift()
            {
                if (Shift?.Src?.clip == null || Master <= 0.0001f) return;
                Shift.Src.Stop();
                Shift.Src.volume = Master;
                Shift.Src.pitch = 0.95f + 0.1f * (float)Rng.NextDouble();
                Shift.Src.Play();
            }
            public string[] Blowoffs = Array.Empty<string>();

            // live state from RunningStateUpdate
            public float Rpm, IdleRpm = 800f, MaxRpm = 4000f, Throttle;
            public float LastInfo = -1f;
            // smoothed
            public float Thr, OffAmt, Fade, Spool;
            // revs
            public bool Pressed, RevActive, HoldChosen, Decided;
            public float RevT, RevLen, HoldMix;
            public float LastThrottle;
            public static readonly System.Random Rng = new();

            public void Build(AudioSource template)
            {
                Host = new GameObject("ModuleOverhaul engine sound");
                Host.transform.SetParent(template.transform, false);
                Load(template);
            }

            public void Reload()
            {
                var c = EngineSoundChoice.Of(Engine);
                if (c == null) return;
                AudioSource template = Ctrl?.aChannel?.source;
                if (template == null) return;
                foreach (var s in Host.GetComponents<AudioSource>()) UnityEngine.Object.Destroy(s);
                RevActive = false;
                Load(template);
            }

            private void Load(AudioSource template)
            {
                Choice = EngineSoundChoice.Of(Engine);
                Turbine = Choice.Set.Layout == EngineSoundSelect.Layout.Turbine;
                float idle = Math.Min(IdleRpm, 1000f);
                // stage positions: rpm for piston engines, the set's pitch grid for the turbine (see build script)
                float[] st = Stages();
                float[] on = Turbine ? new[] { 100f, 112f, 120f, 128f, 140f } : new[] { idle, 1200f, st[0], st[1], st[2] };
                float[] off = Turbine ? new[] { 112f, 128f } : new[] { 1200f, st[1] };   // high off-throttle sits with the high stage
                string[] onF = { Choice.Idle, Choice.Low, Choice.Mid, Choice.High, Choice.Top };
                string[] offF = { Choice.LowOff, Choice.HighOff };
                On = new Voice[5]; Off = new Voice[2];
                // Grid = the rpm each file was built for (build_enginesets.sh grid); Pos = the game rpm where it plays at
                // its own pitch. They differ once the stages are moved (Stage rpm setting).
                float[] grid = Turbine ? on : new[] { idle, 1200f, 2500f, 3500f, 4500f };
                float[] offGrid = Turbine ? off : new[] { 1200f, 3500f };
                for (int i = 0; i < 5; i++) { On[i] = Loop(template, onF[i], on[i]); On[i].Grid = grid[i]; }
                for (int i = 0; i < 2; i++) { Off[i] = Loop(template, offF[i], off[i]); Off[i].Grid = offGrid[i]; }
                Level(onF, offF);
                LoadFades();
                RevShort = OneShot(template, Choice.RevShort);
                RevLong = OneShot(template, Choice.RevLong);
                Whistle = Choice.TurboWhistle != null ? Loop(template, Choice.TurboWhistle, 1f) : null;
                Blowoffs = Choice.Blowoffs ?? Array.Empty<string>();
                Blow = Blowoffs.Length > 0 ? OneShot(template, null) : null;
                Shift = OneShot(template, Choice.Shift);
                Plugin.Verb($"Engine sound player: {Choice}.");
            }

            /// <summary>
            /// Loudness levelling (user: the high and top stages jump harshly from the stage before): low..top get a
            /// gain so their RMS follows a gentle ramp from the low stage; off-throttle loops sit a little under their
            /// on-throttle stage. Idle keeps its own level (Recorded idle volume). Gains clamped to 0.5..2.
            /// </summary>
            private void Level(string[] onF, string[] offF)
            {
                if (Turbine) return;
                float baseRms = Rms(onF[1]);
                if (baseRms <= 0f) return;
                for (int i = 1; i < 5; i++) On[i].Gain = GainFor(Rms(onF[i]), baseRms * Mathf.Pow(StageRamp, i - 1));
                Off[0].Gain = GainFor(Rms(offF[0]), baseRms * OffLevel);
                Off[1].Gain = GainFor(Rms(offF[1]), baseRms * Mathf.Pow(StageRamp, 2) * OffLevel);
                Plugin.Verb($"Engine sound levels {Choice.Set?.Name}: on {On[1].Gain:0.00}/{On[2].Gain:0.00}/{On[3].Gain:0.00}/{On[4].Gain:0.00} off {Off[0].Gain:0.00}/{Off[1].Gain:0.00}");
            }

            private static float GainFor(float r, float target) => r <= 0f ? 1f : Mathf.Clamp(target / r, 0.5f, 2f);

            private Voice Loop(AudioSource template, string rel, float pos)
            {
                var v = new Voice { Pos = pos, Src = Source(template) };
                v.Src.clip = Clip(rel);
                v.Src.loop = true;
                v.Src.volume = 0f;
                if (v.Src.clip != null) { v.Src.time = (float)(Rng.NextDouble() * v.Src.clip.length * 0.9); v.Src.Play(); v.Src.Pause(); }
                return v;
            }

            private Voice OneShot(AudioSource template, string rel)
            {
                var v = new Voice { Src = Source(template) };
                v.Src.clip = Clip(rel);
                v.Src.loop = false;
                v.Src.volume = 0f;
                return v;
            }

            private AudioSource Source(AudioSource t)
            {
                var s = Host.AddComponent<AudioSource>();
                s.playOnAwake = false;
                // The mixer group getter fails in Il2CppInterop (its type initializer throws: the first build of
                // this player died here, 2026-12-20), so it's left off; volume follows the controller's multiplier.
                if (mixerCopyWorks)
                    try { s.outputAudioMixerGroup = t.outputAudioMixerGroup; }
                    catch (Exception e) { mixerCopyWorks = false; Plugin.Verb($"Engine sound: no mixer group ({e.GetType().Name})."); }
                s.spatialBlend = t.spatialBlend;
                s.rolloffMode = t.rolloffMode;
                if (t.rolloffMode == AudioRolloffMode.Custom)
                    try { s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, t.GetCustomCurve(AudioSourceCurveType.CustomRolloff)); }
                    catch { s.rolloffMode = AudioRolloffMode.Logarithmic; }
                s.minDistance = t.minDistance;
                s.maxDistance = t.maxDistance;
                s.dopplerLevel = t.dopplerLevel;
                s.spread = t.spread;
                s.priority = t.priority; BasePriority = t.priority;
                s.bypassReverbZones = t.bypassReverbZones;
                return s;
            }

            /// <summary>
            /// Voice priority by distance to the camera (user: engine sound cut out in a 10-tank match). Every engine
            /// plays several loops at once, and past Unity's real-voice limit the lowest-priority voices drop; with the
            /// vanilla priority for all, the player's own engine could lose its voices to far tanks. Near engines now
            /// rank above the vanilla priority, far ones below. Twice a second.
            /// </summary>
            public void Prioritise()
            {
                if (Time.time < NextPriority || Host == null) return;
                NextPriority = Time.time + 0.5f;
                var cam = Camera.main;
                if (cam == null) return;
                float d = Vector3.Distance(cam.transform.position, Host.transform.position);
                int pr = Mathf.Clamp(BasePriority - 64 + (int)(d * 0.5f), 0, 255);   // 64 better at the camera, vanilla at 128 m
                foreach (var v in On) if (v.Src != null) v.Src.priority = pr;
                foreach (var v in Off) if (v.Src != null) v.Src.priority = pr;
                foreach (var v in new[] { RevShort, RevLong, Whistle, Blow, Shift }) if (v?.Src != null) v.Src.priority = pr;
                if (!voicesLogged)
                {
                    voicesLogged = true;
                    try { var c = AudioSettings.GetConfiguration(); Plugin.Verb($"Audio voices: {c.numRealVoices} real, {c.numVirtualVoices} virtual."); } catch { }
                }
            }
            private static bool voicesLogged;

            /// <summary>Stage position the engine is at (rpm, or the turbine's pitch units).</summary>
            public float SRpm, LastAudio, NextPriority;
            public int LastAudioFrame, BasePriority = 128;
            public bool WasRunning, Heard = true, EverRan;
            public bool Silenced;
            public void Silence()
            {
                Silenced = true; Fade = 0f;
                foreach (var v in On) v?.Set(0f, 1f);
                foreach (var v in Off) v?.Set(0f, 1f);
                Whistle?.Set(0f, 1f);
                if (RevShort?.Src != null) RevShort.Src.Stop();
                if (RevLong?.Src != null) RevLong.Src.Stop();
                RevActive = false;
            }

            /// <summary>Game rpm (position) -> the rpm the recordings should sound at: log-linear between the stages'
            /// (Pos, Grid) points, proportional beyond the ends.</summary>
            private float Content(float x)
            {
                if (x <= On[0].Pos) return On[0].Grid * x / On[0].Pos;
                for (int i = 0; i < On.Length - 1; i++)
                    if (x < On[i + 1].Pos)
                    {
                        float t = Mathf.Log(x / On[i].Pos) / Mathf.Log(On[i + 1].Pos / On[i].Pos);
                        return On[i].Grid * Mathf.Pow(On[i + 1].Grid / On[i].Grid, t);
                    }
                return On[^1].Grid * x / On[^1].Pos;
            }

            private float Position(float rpm) => Turbine
                ? 100f + 40f * Mathf.Clamp01((rpm - IdleRpm) / Math.Max(1f, MaxRpm - IdleRpm))
                : Math.Max(rpm, 1f);

            // Crossfade per transition (idle-low, low-mid, mid-high, high-top; off: low_off-high_off):
            // width = share of the log-rpm gap the fade takes, centre = where in the gap (0 lower stage, 1 upper).
            // Defaults below; a set's <set>_fades.txt (written from the ear tuner, tools\sndedit\tuner.html) overrides.
            private static readonly string[] OnGaps = { "idle-low", "low-mid", "mid-high", "high-top" };
            private const string OffGap = "low_off-high_off";
            private readonly float[] OnFadeW = { 0.15f, 0.15f, 0.7f, 0.7f }, OnFadeC = { 0.925f, 0.5f, 0.4f, 0.4f };
            private readonly float[] OffFadeW = { 0.15f }, OffFadeC = { 0.5f };

            /// <summary>Reads "fade &lt;gap&gt; width=&lt;w&gt; centre=&lt;c&gt;" lines from the set's fades file, if any.</summary>
            private void LoadFades()
            {
                if (Turbine) OnFadeC[0] = 0.5f;   // the turbine default: no idle zone switch at the low stage (its fades file still overrides)
                if (Choice?.Idle == null) return;
                try
                {
                    string dir = Path.GetDirectoryName(Path.Combine(EngineSoundChoice.Root, Choice.Idle));
                    string file = Path.Combine(dir, Choice.Set.Name + "_fades.txt");
                    if (!File.Exists(file)) return;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    foreach (var raw in File.ReadAllLines(file))
                    {
                        var p = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length < 4 || p[0] != "fade") continue;
                        float w = float.Parse(p[2].Substring(p[2].IndexOf('=') + 1), inv), c = float.Parse(p[3].Substring(p[3].IndexOf('=') + 1), inv);
                        int i = Array.IndexOf(OnGaps, p[1]);
                        if (i >= 0) { OnFadeW[i] = w; OnFadeC[i] = c; }
                        else if (p[1] == OffGap) { OffFadeW[0] = w; OffFadeC[0] = c; }
                    }
                    Plugin.Verb($"Engine sound fades {Choice.Set.Name}: {string.Join(" ", OnGaps)} = {string.Join(" ", OnFadeW)} / {string.Join(" ", OnFadeC)}");
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Engine sound fades: {e.Message}"); }
            }

            /// <summary>Equal-power weights over voices ordered by position. idleFirst: the first gap is idle -> low,
            /// whose switch lands at the low stage (1200 rpm, user) instead of the midpoint.</summary>
            private static void Weights(Voice[] vs, float x, float[] w, float[] fw, float[] fc)
            {
                Array.Clear(w, 0, w.Length);
                if (x <= vs[0].Pos) { w[0] = 1f; return; }
                if (x >= vs[^1].Pos) { w[^1] = 1f; return; }
                for (int i = 0; i < vs.Length - 1; i++)
                    if (x < vs[i + 1].Pos)
                    {
                        // crossfade only in a narrow band around the midpoint (user heard two engines at once with
                        // full-width fades: neighbouring recordings never sit at exactly the same engine speed)
                        float centre = fc[i];
                        float band = Math.Max(0.02f, fw[i]);
                        float f = Mathf.Clamp01((Mathf.Log(x / vs[i].Pos) / Mathf.Log(vs[i + 1].Pos / vs[i].Pos) - centre) / band + 0.5f);
                        w[i] = Mathf.Cos(f * Mathf.PI * 0.5f);
                        w[i + 1] = Mathf.Sin(f * Mathf.PI * 0.5f);
                        return;
                    }
            }

            private readonly float[] wOn = new float[5], wOff = new float[2];

            public void Update(float volMul, bool running, float dt)
            {
                if (Choice == null || dt <= 0f) return;

                bool on_ = running && Heard;   // the nearest engines only (voice budget)
                Fade = Mathf.MoveTowards(Fade, on_ ? 1f : 0f, dt / (on_ ? 0.3f : 0.15f));
                float master = volMul * volume.Value * Fade;
                Master = master;
                if (master <= 0.0001f)
                {
                    foreach (var v in On) v.Set(0f, 1f);
                    foreach (var v in Off) v.Set(0f, 1f);
                    Whistle?.Set(0f, 1f);
                    if (RevActive) { RevShort.Src.Stop(); RevLong.Src.Stop(); RevActive = false; }
                    return;
                }

                // low stage at 1200 rpm (user); an engine idling near or above that moves it up so an idle zone remains
                if (!Turbine) { On[1].Pos = Math.Max(1200f, IdleRpm * 1.25f); Off[0].Pos = On[1].Pos; On[0].Pos = Math.Min(IdleRpm, On[1].Pos * 0.85f); }
                // rpm glides (user: harsh cuts at shifts, where the game rpm jumps)
                SRpm = SRpm <= 0f ? Rpm : SRpm + (Rpm - SRpm) * Mathf.Clamp01(dt / RpmGlide);
                float x = Position(SRpm), lowPos = On[1].Pos;
                bool idleZone = x < lowPos;
                Thr += (Throttle - Thr) * Mathf.Clamp01(dt / 0.08f);
                // off-throttle loops only with the throttle (nearly) closed: part throttle is still on-throttle sound
                // (a blend by throttle played both layers at once at the 0.2-0.35 throttle tanks cruise at)
                // closed throttle never plays the on-throttle low loop (user): idle blends straight into the off loops,
                // from idle up to the low stage, and above it only the off loops play
                float closed = Mathf.Clamp01((OffBelow - Thr) / OffBelow);
                float offTarget = closed * Mathf.Clamp01((x - On[0].Pos) / Math.Max(1f, lowPos - On[0].Pos));
                OffAmt += (offTarget - OffAmt) * Mathf.Clamp01(dt / 0.05f);

                // revs: press / tap / hold, only from the idle zone
                bool pressed = Throttle > PressAt;
                if (pressed && !Pressed && idleZone && (!RevActive || RevT > RevLen * 0.6f) && RevShort.Src.clip != null)
                {
                    RevActive = true; RevT = 0f; Decided = false; HoldChosen = false; HoldMix = 0f;
                    RevLen = RevShort.Src.clip.length;
                    RevShort.Src.Stop(); RevShort.Src.time = 0f; RevShort.Src.Play();
                    if (RevLong.Src.clip != null) { RevLong.Src.Stop(); RevLong.Src.time = 0f; RevLong.Src.Play(); }
                }
                Pressed = pressed;
                float duck = 0f;
                if (RevActive)
                {
                    RevT += dt;
                    if (!Decided && RevT >= HoldDecision)
                    {
                        Decided = true;
                        HoldChosen = pressed && RevLong.Src.clip != null;
                        if (HoldChosen) RevLen = RevLong.Src.clip.length; else RevLong.Src.Stop();
                    }
                    if (HoldChosen) HoldMix = Mathf.MoveTowards(HoldMix, 1f, dt / HoldFade);
                    float revVol = master;
                    RevShort.Src.volume = revVol * Mathf.Sqrt(1f - HoldMix);
                    RevLong.Src.volume = revVol * Mathf.Sqrt(HoldMix);
                    if (HoldMix >= 1f && RevShort.Src.isPlaying) RevShort.Src.Stop();
                    duck = LoopDuck * Mathf.Clamp01(1f - (RevT - RevLen * 0.6f) / (RevLen * 0.4f));
                    if (RevT >= RevLen) RevActive = false;
                }

                float loops = master * (1f - duck);
                Weights(On, x, wOn, OnFadeW, OnFadeC);
                Weights(Off, Math.Max(x, Off[0].Pos), wOff, OffFadeW, OffFadeC);
                float on = Mathf.Sqrt(1f - OffAmt), off = Mathf.Sqrt(OffAmt);
                // pitch lift above idle (user: 3500 rpm sounded like it was barely going); idle keeps its own pitch
                float lift = 1f + (pitch.Value - 1f) * Mathf.Clamp01((x - On[0].Pos) / Math.Max(1f, lowPos - On[0].Pos));
                // closed throttle: the on side is idle alone (low and up drop out, idle takes the whole on share)
                for (int i = 1; i < wOn.Length; i++) wOn[i] *= 1f - closed;
                wOn[0] = Mathf.Lerp(wOn[0], 1f, closed);
                wOn[0] *= Turbine ? 1f : idleVolume.Value;   // user: idle played louder than the low stage
                // one engine speed for every voice (user heard a doubled engine: with moved stages each loop was
                // pitched against its own position, so two blending stages played different engine speeds)
                if (!Turbine) On[0].Grid = On[0].Pos;
                float content = Content(x);
                // two loudest loops only (voice budget: user heard engines cut out in a 10-tank match, 32 voices in all)
                int n1 = -1, n2 = -1; float v1 = 0f, v2 = 0f;
                for (int i = 0; i < On.Length + Off.Length; i++)
                {
                    float v = i < On.Length ? on * wOn[i] * On[i].Gain : off * wOff[i - On.Length] * Off[i - On.Length].Gain;
                    if (v > v1) { n2 = n1; v2 = v1; n1 = i; v1 = v; } else if (v > v2) { n2 = i; v2 = v; }
                }
                // the two kept share the full loudness (equal power), so dropping a quiet third never dips the level
                float keep = Mathf.Sqrt(v1 * v1 + v2 * v2), all = 0f;
                for (int i = 0; i < On.Length; i++) all += Sq(on * wOn[i] * On[i].Gain);
                for (int i = 0; i < Off.Length; i++) all += Sq(off * wOff[i] * Off[i].Gain);
                float norm = keep > 1e-4f ? Mathf.Sqrt(all) / keep : 1f;
                for (int i = 0; i < On.Length; i++) On[i].Set(i == n1 || i == n2 ? loops * on * wOn[i] * norm : 0f, lift * content / On[i].Grid);
                for (int i = 0; i < Off.Length; i++) { int k = On.Length + i; Off[i].Set(k == n1 || k == n2 ? loops * off * wOff[i] * norm : 0f, lift * content / Off[i].Grid); }

                // turbo: spools from rpm and load, lags the engine both ways (its own speed, not engine rpm)
                if (Whistle != null)
                {
                    float drive = Mathf.Clamp01((Rpm - IdleRpm) / Math.Max(1f, MaxRpm - IdleRpm)) * (0.35f + 0.65f * Thr);
                    float tau = drive > Spool ? 0.6f : 1.2f;
                    float before = Spool;
                    Spool += (drive - Spool) * Mathf.Clamp01(dt / tau);
                    // whistle pitch at full spool 1.15x its recording (user-approved on the turbo revs)
                    Whistle.Set(master * 0.7f * Mathf.Pow(Spool, 1.5f), 0.7f + 0.45f * Spool);
                    if (Blow != null && LastThrottle > 0.5f && Throttle < 0.1f && before > 0.5f && !Blow.Src.isPlaying)
                    {
                        Blow.Src.clip = Clip(Blowoffs[Rng.Next(Blowoffs.Length)]);
                        if (Blow.Src.clip != null) { Blow.Src.volume = master * 0.8f * before; Blow.Src.pitch = 1f; Blow.Src.Play(); }
                    }
                }
                LastThrottle = Throttle;
            }
        }

        // ---- hooks --------------------------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, Player> players = new();

        /// <summary>Starts the recorded sound on a controller if its engine has a set. True if it did.</summary>
        internal static bool Attach(EngineAudioController c, IntPtr engine)
        {
            if (enabled == null || !enabled.Value || c == null) return false;
            if (players.ContainsKey(c.Pointer)) return true;
            var choice = EngineSoundChoice.Of(engine);
            AudioSource template = c.aChannel?.source;
            if (choice == null || template == null) return false;
            var p = new Player { Ctrl = c, Engine = engine };
            var (bpIdle, bpMax) = EngineSoundChoice.RpmOf(engine);
            if (bpIdle > 100f) { p.IdleRpm = bpIdle; p.Rpm = bpIdle; }
            if (bpMax > p.IdleRpm + 100f) p.MaxRpm = bpMax;
            try { p.Build(template); }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Engine sound player failed: {e}");
                try { if (p.Host != null) UnityEngine.Object.Destroy(p.Host); } catch { }
                return false;
            }
            if (players.Count > 512) Prune();
            players[c.Pointer] = p;
            return true;
        }

        [HarmonyPatch(typeof(EngineAudioController), nameof(EngineAudioController.RunningStateUpdate))]
        internal static class InfoPatch
        {
            // after EngineSound's prefix, so a turbine reports its gas generator speed
            private static void Postfix(EngineAudioController __instance, ref EngineAudioParameters info)
            {
                if (players.Count == 0 || !players.TryGetValue(__instance.Pointer, out var p)) return;
                p.Rpm = info.RPM; p.IdleRpm = Math.Max(100f, info.IdleRPM); p.MaxRpm = Math.Max(p.IdleRpm + 100f, info.MaxRPM);
                p.Throttle = Mathf.Clamp01(info.Throttle);
                p.LastInfo = Time.time;
            }
        }

        // Watchdog: a controller the game stops updating (engine gone, tank destroyed) would leave our loops playing at
        // their last volume (user: "engine sounds keep playing"). Swept from any other controller's update.
        private static float Sq(float v) => v * v;

        /// <summary>
        /// Raises Unity's real voice count (user: engines cut out in a 10-tank match; Sprocket runs Unity's default 32,
        /// shared by every sound). Reset restarts the audio output, so it runs once at plugin load, before battle audio.
        /// </summary>
        private static void RaiseVoices()
        {
            try
            {
                var c = AudioSettings.GetConfiguration();
                int want = Mathf.Clamp(realVoices.Value, 1, 255);
                if (c.numRealVoices == want) return;
                int was = c.numRealVoices;
                c.numRealVoices = want;
                if (c.numVirtualVoices < want) c.numVirtualVoices = want;
                bool ok = AudioSettings.Reset(c);
                Plugin.Logger.LogInfo($"Audio real voices: {was} -> {AudioSettings.GetConfiguration().numRealVoices} ({(ok ? "ok" : "refused")}).");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Raising audio voices failed: {e.Message}"); }
        }

        private static readonly List<(float d, Player p)> ranking = new();

        /// <summary>Marks the engines nearest the camera as heard (voice budget; the rest fade out until they come close).</summary>
        private static void Rank()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 c = cam.transform.position;
            ranking.Clear();
            foreach (var p in players.Values)
                if (p.Host != null && !p.Host.WasCollected) ranking.Add(((p.Host.transform.position - c).sqrMagnitude, p));
            ranking.Sort((a, b) => a.d.CompareTo(b.d));
            int n = Math.Max(1, heardAtOnce?.Value ?? 4);
            for (int i = 0; i < ranking.Count; i++) ranking[i].p.Heard = i < n;
        }

        private static float nextSweep;
        internal static void Sweep()
        {
            if (Time.time < nextSweep) return;
            nextSweep = Time.time + 0.25f;
            try { Rank(); } catch (Exception e) { Plugin.Logger.LogWarning($"Engine sound ranking: {e.Message}"); }
            foreach (var p in players.Values)
                // missed several frames AND a second: a single long frame (a hitch in a busy match) is not a stopped controller
                if (p.LastAudio > 0f && Time.frameCount - p.LastAudioFrame > 10 && Time.time - p.LastAudio > 1f && !p.Silenced)
                {
                    if (p.Master > 0.01f) Plugin.Verb($"Engine sound {p.Choice?.Set?.Name}: watchdog silenced (no audio update for {Time.time - p.LastAudio:0.0}s).");
                    try { p.Silence(); } catch { }
                }
        }

        [HarmonyPatch(typeof(EngineAudioController), nameof(EngineAudioController.UpdateAudio))]
        internal static class AudioPatch
        {
            private static void Postfix(EngineAudioController __instance, float volumeMultiplier)
            {
                Sweep();
                if (players.Count == 0 || !players.TryGetValue(__instance.Pointer, out var p)) return;
                p.LastAudio = Time.time; p.LastAudioFrame = Time.frameCount; p.Silenced = false;
                try
                {
                    if (p.Host == null || p.Host.WasCollected) { players.Remove(__instance.Pointer); return; }
                    // The controller state is a flag value in battle (log 2026-12-20): 4 while running, 8 while idling.
                    // Running feeds RunningStateUpdate (rpm, throttle); idling feeds nothing, so it plays at idle rpm.
                    p.CtrlState = (int)__instance.state;
                    bool idling = p.CtrlState == IdlingState && Time.time - p.LastInfo >= 0.25f;
                    if (idling) { p.Rpm = p.IdleRpm; p.Throttle = 0f; p.LastInfo = Time.time - 0.25f; }
                    // also running while the controller says running or idling: rpm updates pause during shifts
                    // (user heard a silent gap at every shift when only fresh updates counted)
                    if (p.CtrlState == RunningState || p.CtrlState == IdlingState) p.EverRan = true;
                    // a restart from standby (user: sound cut in and out in matches; the log showed StartingUp 43 times): an
                    // engine that has run before keeps playing through StartingUp at idle rpm, and the vanilla starter is muted.
                    // The first start at spawn still plays the vanilla start-up; Shutdown still fades out.
                    bool restart = p.CtrlState == StartingState && p.EverRan;
                    if (restart && Time.time - p.LastInfo >= 0.25f) { p.Rpm = p.IdleRpm; p.Throttle = 0f; }
                    bool running = restart || Time.time - p.LastInfo < 0.3f || p.CtrlState == IdlingState || (p.CtrlState == RunningState && Time.time - p.LastInfo < ShiftHold);

                    if (p.WasRunning && !running) Plugin.Verb($"Engine sound {p.Choice?.Set?.Name}: fading out (state={p.CtrlState}, rpm info {Time.time - p.LastInfo:0.0}s old).");
                    p.WasRunning = running;
                    p.Prioritise();
                    p.Update(volumeMultiplier, running, Time.deltaTime);
                    if (running) { Mute(__instance, __instance.aChannel, restart); Mute(__instance, __instance.bChannel, restart); Mute(__instance, __instance.cChannel, restart); }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine sound player: {e.Message}"); players.Remove(__instance.Pointer); }
            }

            /// <summary>Silences a vanilla channel playing a running voice (start-up / shut-down stay).</summary>
            private static void Mute(EngineAudioController c, EngineAudioController.Channel ch, bool all = false)
            {
                var src = ch?.source;
                if (src == null) return;
                IntPtr e = ch.currentEffect?.Pointer ?? IntPtr.Zero;
                // everything but start-up / shut-down (user still heard a second engine under ours)
                if (all || e == IntPtr.Zero || (e != c.startup?.Pointer && e != c.shutdown?.Pointer))
                    src.volume = 0f;
            }
        }

        // ---- gear shifts ------------------------------------------------------------------------------
        // The shift runs inside the transmission job, so it's read each driver tick from the transmission's
        // internal state (Drivetrain.cs offsets): ClutchBraking -> transmission 0xD0 -> internal state 0x68,
        // engage state +0x0C (Neutral 0, Disengaging 1, Engaging 2, Engaged 3). Out of gear = entering
        // Disengaging, in gear = reaching Engaged. Same path for player and AI tanks.

        private const int PtTransmission = 0xD0, TbInternal = 0x68, EngageState = 0x0C;
        private static readonly Dictionary<IntPtr, int> lastEngage = new();

        [HarmonyPatch(typeof(ClutchBraking), nameof(ClutchBraking.ExecuteDriverFixedUpdate))]
        internal static class ShiftPatch
        {
            private static unsafe void Postfix(ClutchBraking __instance)
            {
                if (players.Count == 0) return;
                try
                {
                    IntPtr tb = Raw.P(__instance.Pointer, PtTransmission);
                    IntPtr ti = tb == IntPtr.Zero ? IntPtr.Zero : Raw.P(tb, TbInternal);
                    if (ti == IntPtr.Zero) return;
                    int state = *(int*)((byte*)ti + EngageState);
                    if (!lastEngage.TryGetValue(__instance.Pointer, out int last)) { lastEngage[__instance.Pointer] = state; return; }
                    if (state == last) return;
                    lastEngage[__instance.Pointer] = state;
                    if (state != 1 && state != 3) return;
                    IntPtr engine = __instance.Engine?.Pointer ?? IntPtr.Zero;
                    if (engine == IntPtr.Zero) return;
                    foreach (var p in players.Values)
                        if (p.Engine == engine) { p.PlayShift(); break; }
                }
                catch (Exception e) { Plugin.Verb($"Shift sound: {e.Message}"); }
            }
        }

        internal static void Prune()
        {
            if (lastEngage.Count > 1024) lastEngage.Clear();
            foreach (var k in new List<IntPtr>(players.Keys))
            {
                var p = players[k];
                if (p.Host == null || p.Host.WasCollected || p.Ctrl == null || p.Ctrl.WasCollected) players.Remove(k);
            }
        }
    }
}
