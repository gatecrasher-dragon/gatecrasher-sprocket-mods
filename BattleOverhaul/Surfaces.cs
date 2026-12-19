using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>A surface type of our own (water so far): tags other systems read, and its effects and sounds.</summary>
    public sealed class SurfaceDef
    {
        public string Id = "", Name = "";
        /// <summary>Tags: "wet" (washes dynamic mud off a tank in it, once that exists), "water", ...</summary>
        public readonly HashSet<string> Tags = new(StringComparer.OrdinalIgnoreCase);
        public Color SplashColour = new(0.80f, 0.85f, 0.86f);
        public float SplashScale = 1f, WakeScale = 1f, SoundVolume = 0.8f;
        /// <summary>For dynamic mud (later): share of a tank's mud washed off per second while in this surface.</summary>
        public float CleanRate = 0.15f;
        public bool Has(string tag) => Tags.Contains(tag);
    }

    /// <summary>
    /// Custom surfaces. Definitions are read from Assets\Surfaces\&lt;Id&gt;.txt ("key = value"; Tags comma separated), with
    /// built-in defaults. Water is where Ways says a stream's surface is.
    /// - Shells: AmmoOverhaul raises every terrain impact (ShellEffects.EventRaised, linked by reflection so this plugin
    ///   runs without it); one landing in water throws a splash sized by calibre, with a splash sound.
    /// - Tanks: each heavy rigidbody is checked a few times a second; one in water throws spray off its tracks while it
    ///   moves, sloshes, and is tagged wet (In, Since, TagsOf) for the dynamic mud to come.
    /// </summary>
    public static class Surfaces
    {
        public static SurfaceDef Water { get; private set; } = Default();
        public static string Report = "";

        /// <summary>Raised when a tank enters or leaves a surface (null on leaving).</summary>
        public static event Action<Rigidbody, SurfaceDef> Changed;

        private sealed class Body { public Rigidbody Rb; public SurfaceDef In; public float Since, NextWake, NextSlosh; }
        private static readonly Dictionary<int, Body> bodies = new();
        private static readonly List<Rigidbody> heavy = new();
        private static float nextScan, nextCheck;

        // ---------------------------------------------------------------- queries

        /// <summary>The surface at a world point (null: ordinary ground). Within 0.6 m above the water counts as in it.</summary>
        public static SurfaceDef At(Vector3 p)
        {
            var w = Ways.Current;
            if (w != null && w.WaterAt(p.x, p.z, out float y) && p.y < y + 0.6f) return Water;
            return null;
        }

        public static bool HasTag(Vector3 p, string tag) => At(p)?.Has(tag) ?? false;

        /// <summary>The surface a tank (its rigidbody) is in now, or null.</summary>
        public static SurfaceDef In(Rigidbody rb) => rb != null && bodies.TryGetValue(rb.GetInstanceID(), out var b) ? b.In : null;

        /// <summary>Seconds the tank has been in its current surface (0 when in none).</summary>
        public static float Since(Rigidbody rb) => rb != null && bodies.TryGetValue(rb.GetInstanceID(), out var b) && b.In != null ? Time.time - b.Since : 0f;

        public static bool IsWet(Rigidbody rb) => In(rb)?.Has("wet") ?? false;

        // ---------------------------------------------------------------- setup

        private static SurfaceDef Default()
        {
            var d = new SurfaceDef { Id = "Water", Name = "Water" };
            d.Tags.Add("wet"); d.Tags.Add("water");
            return d;
        }

        /// <summary>Each battle: read the definitions, link to AmmoOverhaul's shell events, forget last battle's tanks.</summary>
        public static void Begin()
        {
            bodies.Clear(); heavy.Clear(); nextScan = 0f;
            Water = Load("Water") ?? Default();
            Link();
            Report = $"surfaces: water [{string.Join(", ", Water.Tags)}], splash x{Water.SplashScale:0.##}, wake x{Water.WakeScale:0.##}; shells {(linked ? "linked to AmmoOverhaul" : "not linked (" + linkNote + ")")}";
        }

        private static SurfaceDef Load(string id)
        {
            try
            {
                string file = Path.Combine(AssetFolder.Root, "Surfaces", id + ".txt");
                if (!File.Exists(file)) return null;
                var d = new SurfaceDef { Id = id, Name = id };
                foreach (var raw in File.ReadAllLines(file))
                {
                    var line = raw.Split('#')[0];
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    float F(float def) => float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : def;
                    switch (k.ToLowerInvariant())
                    {
                        case "name": d.Name = v; break;
                        case "tags": foreach (var t in v.Split(',')) if (t.Trim().Length > 0) d.Tags.Add(t.Trim()); break;
                        case "splashcolour":
                            var c = v.Split(',');
                            if (c.Length >= 3) d.SplashColour = new Color(Pf(c[0]), Pf(c[1]), Pf(c[2]));
                            break;
                        case "splashscale": d.SplashScale = F(1f); break;
                        case "wakescale": d.WakeScale = F(1f); break;
                        case "soundvolume": d.SoundVolume = F(0.8f); break;
                        case "cleanrate": d.CleanRate = F(0.15f); break;
                    }
                }
                return d;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Surface {id}: {e.Message}"); return null; }
        }

        private static float Pf(string s) => float.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 0f;

        // ---------------------------------------------------------------- shells (AmmoOverhaul, by reflection)

        private static bool linked, linkTried;
        private static string linkNote = "";
        private static FieldInfo fEvent, fPos, fCal;

        private static void Link()
        {
            if (linkTried) return;
            linkTried = true;
            try
            {
                var se = Type.GetType("AmmoOverhaul.ShellEffects, AmmoOverhaul");
                var info = Type.GetType("AmmoOverhaul.ShellEventInfo, AmmoOverhaul");
                var ev = se?.GetEvent("EventRaised", BindingFlags.Public | BindingFlags.Static);
                if (ev == null || info == null) { linkNote = "AmmoOverhaul not loaded"; return; }
                fEvent = info.GetField("Event"); fPos = info.GetField("Position"); fCal = info.GetField("CalibreMm");
                var m = typeof(Surfaces).GetMethod(nameof(OnShell), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(info);
                ev.AddEventHandler(null, Delegate.CreateDelegate(ev.EventHandlerType, m));
                linked = true;
            }
            catch (Exception e) { linkNote = e.Message; }
        }

        private static void OnShell<T>(T info)
        {
            try
            {
                object o = info;
                if (fEvent.GetValue(o)?.ToString() != "EnvironmentImpact" && fEvent.GetValue(o)?.ToString() != "Explosion") return;
                var p = (Vector3)fPos.GetValue(o);
                var s = At(p);
                if (s == null || !s.Has("water")) return;
                float cal = fCal != null ? Convert.ToSingle(fCal.GetValue(o)) : 75f;
                Splash(s, p, cal);
            }
            catch { }
        }

        // ---------------------------------------------------------------- effects

        private static Gradient Spray(SurfaceDef s, float alpha)
        {
            float k = Plugin.HouseDustBrightness.Value;
            var c = s.SplashColour * k;
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(new[] { new GradientColorKey(c * 1.1f, 0f), new GradientColorKey(c * 0.9f, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f * alpha, 0.05f), new GradientAlphaKey(0.45f * alpha, 0.5f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static readonly Vector3 Gravity = new(0f, -9.8f, 0f);

        /// <summary>A shell landing in water: a fast, narrow column that rises and falls back, a crown of spray thrown
        /// out and up round it, and a low mist rolling off the surface. Droplets shrink as they fall (they never billow).</summary>
        public static void Splash(SurfaceDef s, Vector3 at, float calibreMm)
        {
            if (HouseFx.Smoke() == null) return;
            float k = Mathf.Clamp(calibreMm / 75f, 0.5f, 2.2f) * s.SplashScale, sk = Mathf.Sqrt(k);
            var w = Ways.Current;
            if (w != null && w.WaterAt(at.x, at.z, out float y)) at.y = y;
            // Column.
            HouseFx.Emit(at, Vector3.up * 14f * sk, 0.3f, 0.55f * k, 0.2f * k, 0f, 0.12f, 1.6f, 900f, Gravity, 1f, Spray(s, 1f), 0.12f);
            HouseFx.Emit(at, Vector3.up * 8f * sk, 0.5f, 0.7f * k, 0.25f * k, 0f, 0.1f, 1.3f, 500f, Gravity, 1f, Spray(s, 1f), 0.15f);
            // Crown.
            int crown = HouseFx.Live < 40 ? 6 : 3;
            float a0 = (float)rng.NextDouble() * 6.283f;
            for (int i = 0; i < crown; i++)
            {
                float a = a0 + i / (float)crown * 6.283f;
                var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                HouseFx.Emit(at + o * 0.5f * k, (o * 3.5f + Vector3.up * 6f) * sk, 0.45f, 0.35f * k, 0.12f * k, 0f, 0.07f, 1.2f, 350f, Gravity, 1f, Spray(s, 0.95f), 0.2f);
            }
            // Mist.
            if (HouseFx.Live < 50) HouseFx.Emit(at + Vector3.up * 0.4f, Vector3.up * 0.4f, 2.2f, 1.2f * k, 3.5f * k, 0.15f, 0.25f, 3f, 50f, new Vector3(0.12f, -0.04f, 0.08f), 0.4f, Spray(s, 0.4f), 1.2f);
            Sounds();
            if (splash.Count > 0) HouseFx.Play(splash[rng.Next(splash.Count)], at, Mathf.Clamp(0.5f + k * 0.25f, 0.5f, 1f) * s.SoundVolume, Mathf.Clamp(1.15f - k * 0.15f, 0.8f, 1.15f), 15f, 1500f);
        }

        /// <summary>Spray off a tank's tracks in water: thrown up and out each side and back off the front, by speed.</summary>
        private static void Wake(SurfaceDef s, Rigidbody rb, float speed, float waterY)
        {
            if (HouseFx.Smoke() == null || HouseFx.Live > 44) return;
            var t = rb.transform;
            var fwd = Vector3.ProjectOnPlane(rb.velocity, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = t.forward;
            var side = Vector3.Cross(Vector3.up, fwd);
            var c = rb.worldCenterOfMass; c.y = waterY;
            float k = Mathf.Clamp(speed / 6f, 0.3f, 1.4f) * s.WakeScale;
            foreach (float sgn in new[] { -1f, 1f })
                HouseFx.Emit(c + side * sgn * 1.7f + fwd * 2.4f, (side * sgn * 2.2f + Vector3.up * 3f) * k + fwd * speed * 0.5f, 0.6f, 0.45f * k, 0.15f, 0f, 0.25f, 1.1f, 200f * k, Gravity, 0.9f, Spray(s, 0.8f), 0.4f);
            HouseFx.Emit(c + fwd * 3.2f, (fwd * 1.5f + Vector3.up * 2.2f) * k + fwd * speed * 0.6f, 0.8f, 0.5f * k, 0.2f, 0f, 0.25f, 1f, 150f * k, Gravity, 0.8f, Spray(s, 0.7f), 0.4f);
        }

        // ---------------------------------------------------------------- tanks

        /// <summary>Per frame (HouseDamage.Update).</summary>
        public static void Tick()
        {
            var w = Ways.Current;
            if (w == null || w.Streams.Lines.Count == 0) return;
            Pending();
            float now = Time.time;
            if (now >= nextScan)
            {
                nextScan = now + 2f;
                heavy.Clear();
                try
                {
                    foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Rigidbody>()))
                    {
                        var rb = o.TryCast<Rigidbody>();
                        if (rb != null && !rb.isKinematic && rb.mass >= 4000f) heavy.Add(rb);
                    }
                }
                catch { }
            }
            if (now < nextCheck) return;
            nextCheck = now + 0.2f;
            foreach (var rb in heavy)
            {
                if (rb == null) continue;
                int id = rb.GetInstanceID();
                if (!bodies.TryGetValue(id, out var b)) bodies[id] = b = new Body { Rb = rb };
                var p = rb.worldCenterOfMass;
                SurfaceDef now2 = null; float y = 0f;
                if (w.WaterAt(p.x, p.z, out y) && p.y < y + 2.2f) now2 = Water;
                if (now2 != b.In)
                {
                    b.In = now2; b.Since = now;
                    if (now2 != null) { Splash(now2, new Vector3(p.x, y, p.z), 60f); Plugin.Logger.LogInfo($"Surfaces: {rb.name} entered {now2.Name} [{string.Join(", ", now2.Tags)}]"); }
                    try { Changed?.Invoke(rb, now2); } catch { }
                }
                if (b.In == null) continue;
                float speed = Vector3.ProjectOnPlane(rb.velocity, Vector3.up).magnitude;
                if (speed > 0.8f && now >= b.NextWake) { b.NextWake = now + 0.3f; Wake(b.In, rb, speed, y); }
                if (speed > 0.5f && now >= b.NextSlosh)
                {
                    Sounds();
                    b.NextSlosh = now + 0.55f + (float)rng.NextDouble() * 0.35f;
                    if (slosh.Count > 0) HouseFx.Play(slosh[rng.Next(slosh.Count)], new Vector3(p.x, y, p.z), Mathf.Clamp(speed / 7f, 0.25f, 0.9f) * b.In.SoundVolume, 0.9f + (float)rng.NextDouble() * 0.2f, 8f, 600f);
                }
            }
        }

        // ---------------------------------------------------------------- debug (houseshots)

        private static readonly List<(float at, Vector3 p, float cal)> pending = new();

        /// <summary>Debug: a splash at a point after a delay (as a shell of this calibre landing there).</summary>
        public static void DebugSplash(Vector3 p, float delay, float calibreMm) => pending.Add((Time.time + delay, p, calibreMm));

        private static void Pending()
        {
            for (int i = pending.Count - 1; i >= 0; i--)
                if (Time.time >= pending[i].at) { Splash(Water, pending[i].p, pending[i].cal); Plugin.Logger.LogInfo($"Surfaces: debug splash at {pending[i].p}"); pending.RemoveAt(i); }
        }

        /// <summary>Debug: the heavy body nearest a point (the player's tank, near its camera).</summary>
        public static Rigidbody NearestHeavy(Vector3 p)
        {
            Rigidbody best = null; float bd = float.MaxValue;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Rigidbody>()))
            {
                var rb = o.TryCast<Rigidbody>();
                if (rb == null || rb.isKinematic || rb.mass < 4000f) continue;
                float d = (rb.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = rb; }
            }
            return best;
        }

        // ---------------------------------------------------------------- sounds

        private static readonly List<AudioClip> splash = new(), slosh = new();
        private static bool soundsTried;
        private static readonly System.Random rng = new();
        private const int Rate = 44100;

        /// <summary>Assets\Surfaces\Sounds: splash*.wav and slosh*.wav if present, else synthesised.</summary>
        private static void Sounds()
        {
            if (soundsTried) return;
            soundsTried = true;
            try
            {
                string dir = Path.Combine(AssetFolder.Root, "Surfaces", "Sounds");
                if (Directory.Exists(dir))
                {
                    foreach (var f in Directory.GetFiles(dir, "splash*.wav")) try { splash.Add(HouseFx.Wav(f)); } catch { }
                    foreach (var f in Directory.GetFiles(dir, "slosh*.wav")) try { slosh.Add(HouseFx.Wav(f)); } catch { }
                }
                if (splash.Count == 0) for (int i = 0; i < 3; i++) splash.Add(HouseFx.MakeClip("water splash " + i, SplashSynth(300 + i), 1, Rate));
                if (slosh.Count == 0) for (int i = 0; i < 4; i++) slosh.Add(HouseFx.MakeClip("water slosh " + i, SloshSynth(400 + i), 1, Rate));
                Plugin.Logger.LogInfo($"Surfaces: {splash.Count} splash and {slosh.Count} slosh sounds");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Surface sounds: " + e.Message); }
        }

        /// <summary>A shell into water: a hard slap, a rush of falling spray, and bubbling after.</summary>
        private static float[] SplashSynth(int seed)
        {
            var r = new System.Random(seed);
            float R() => (float)r.NextDouble();
            int n = (int)(Rate * 2.2f);
            var o = new float[n];
            float hp = 0f, prev = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float x = R() * 2f - 1f;
                hp = 0.9f * (hp + x - prev); prev = x;          // bright hiss
                lp += (x - lp) * 0.08f;                         // body
                float slap = Mathf.Exp(-t * 40f) * (lp * 2.5f + Mathf.Sin(2f * Mathf.PI * 90f * t) * 0.6f);
                float rush = Mathf.Min(1f, t / 0.15f) * Mathf.Exp(-Mathf.Max(0f, t - 0.25f) * 2.2f) * (hp * 0.55f + lp * 0.5f);
                o[i] = slap + rush;
            }
            // Bubbles: short rising chirps in the tail.
            for (int g = 0; g < 40; g++)
            {
                float t0 = 0.2f + R() * 1.6f, f0 = 300f + R() * 900f, amp = 0.12f * Mathf.Exp(-t0 * 1.2f);
                int s0 = (int)(t0 * Rate), len = (int)(Rate * 0.05f);
                for (int k = 0; k < len && s0 + k < n; k++)
                {
                    float t = k / (float)Rate;
                    o[s0 + k] += Mathf.Sin(2f * Mathf.PI * f0 * (1f + t * 12f) * t) * amp * Mathf.Exp(-t * 70f);
                }
            }
            return Finish(o, 2.2f);
        }

        /// <summary>Tracks churning through water: a swell of low, gurgling wash.</summary>
        private static float[] SloshSynth(int seed)
        {
            var r = new System.Random(seed);
            float R() => (float)r.NextDouble();
            int n = (int)(Rate * 0.9f);
            var o = new float[n];
            float l1 = 0f, l2 = 0f, hp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float x = R() * 2f - 1f;
                l1 += (x - l1) * 0.05f; l2 += (l1 - l2) * 0.05f;
                hp = 0.85f * (hp + x - prev); prev = x;
                float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.9f));
                float gurgle = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * (5f + 3f * R() * 0.01f) * t);
                o[i] = (l2 * 6f + hp * 0.25f) * env * gurgle;
            }
            return Finish(o, 0.9f);
        }

        private static float[] Finish(float[] o, float len)
        {
            float peak = 1e-4f; foreach (var x in o) peak = Mathf.Max(peak, Mathf.Abs(x));
            for (int i = 0; i < o.Length; i++)
            {
                float t = i / (float)Rate, fade = Mathf.Clamp01((len - t) / 0.15f);
                o[i] = (float)Math.Tanh(o[i] / peak * 1.3f) * 0.85f * fade;
            }
            return o;
        }
    }
}
