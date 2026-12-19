using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

// Shared by the Unity asset project (preview) and the AmmoOverhaul mod (compiled in by a link in its .csproj).
// Only UnityEngine API that exists the same way in both the editor and the game's interop assemblies.
namespace ImpactFxShared
{
    public enum Dir { Back, Reflect, Along, Sphere }
    public enum Side { Entry, Exit }

    /// <summary>A burst of sparks. Temperature: 0 white, 1 yellow, 2 orange, 3 red (the colour it starts at).</summary>
    public struct SparkSpec
    {
        public int Count; public float SpeedMin, SpeedMax, Cone, Life, Size, Gravity, Drag; public int Temp; public Dir Dir; public Side Side;
    }

    /// <summary>A short glow at the hit (a few large slow sparks) and a point light.</summary>
    public struct FlashSpec { public float Size, Duration, Light; public int Temp; public Side Side; }

    /// <summary>A puff of dust or smoke. Dark: soot and smoke rather than dust.</summary>
    public struct DustSpec { public float Scale; public Dir Dir; public Side Side; public bool Dark; }

    public sealed class Recipe
    {
        public SparkSpec[] Sparks = Array.Empty<SparkSpec>();
        public FlashSpec[] Flashes = Array.Empty<FlashSpec>();
        public DustSpec[] Dust = Array.Empty<DustSpec>();
    }

    /// <summary>What happened: a penetration, a stopped shell, a ricochet or edge glance, or a burst.</summary>
    public enum Outcome { Penetration, Stopped, Glance, Burst }

    /// <summary>Where and how: unit normal out of the face towards the shooter, unit shell direction.</summary>
    public struct Hit
    {
        public Vector3 Point, Normal, Dir;
        public float Thickness;   // metres to the exit side
        public float Scale;       // calibre / 75 mm (the penetrator's for sub-calibre shells)
    }

    public static class Recipes
    {
        static SparkSpec S(int count, float v0, float v1, float cone, int temp, Dir dir, Side side = Side.Entry, float life = 0.5f, float size = 0.025f, float gravity = 1f, float drag = 1.5f) =>
            new SparkSpec { Count = count, SpeedMin = v0, SpeedMax = v1, Cone = cone, Temp = temp, Dir = dir, Side = side, Life = life, Size = size, Gravity = gravity, Drag = drag };
        static FlashSpec F(float size, float dur, int temp, float light, Side side = Side.Entry) => new FlashSpec { Size = size, Duration = dur, Temp = temp, Light = light, Side = side };
        static DustSpec D(float scale, Dir dir = Dir.Back, Side side = Side.Entry, bool dark = false) => new DustSpec { Scale = scale, Dir = dir, Side = side, Dark = dark };

        /// <summary>Families: kinetic (full calibre, capped or not, with or without filler), apcr, apds, apfsds, heat, he.</summary>
        public static readonly string[] Families = { "kinetic", "apcr", "apds", "apfsds", "heat", "he" };

        public static string FamilyOf(string ammoLabel)
        {
            switch ((ammoLabel ?? "").ToUpperInvariant())
            {
                case "APCR": return "apcr";
                case "APDS": return "apds";
                case "APFSDS": return "apfsds";
                case "HEAT": case "HEAT-FS": return "heat";
                case "HE": return "he";
                default: return "kinetic";
            }
        }

        public static Recipe Of(string family, Outcome o)
        {
            switch (family)
            {
                case "apcr":
                case "apds":
                {
                    // A tungsten-carbide core: finer, whiter, more numerous sparks; less dust.
                    bool apds = family == "apds";
                    switch (o)
                    {
                        case Outcome.Penetration: return new Recipe
                        {
                            Sparks = new[] { S(apds ? 24 : 30, 10, 25, 60, 0, Dir.Back, life: 0.45f, size: 0.018f), S(apds ? 26 : 30, 15, 30, 30, 0, Dir.Along, Side.Exit, 0.6f, 0.018f) },
                            Flashes = new[] { F(0.28f, 0.06f, 0, 1f) },
                            Dust = new[] { D(0.3f) },
                        };
                        case Outcome.Stopped: return new Recipe   // the core shatters on the face
                        {
                            Sparks = new[] { S(50, 10, 28, 80, 0, Dir.Back, life: 0.5f, size: 0.018f) },
                            Flashes = new[] { F(0.35f, 0.07f, 0, 1.1f) },
                            Dust = new[] { D(0.4f) },
                        };
                        case Outcome.Glance: return new Recipe
                        {
                            Sparks = new[] { S(30, 15, 35, 15, 0, Dir.Reflect, life: 0.5f, size: 0.018f) },
                            Flashes = new[] { F(0.2f, 0.05f, 0, 0.6f) },
                            Dust = new[] { D(0.25f, Dir.Reflect) },
                        };
                        default: return null;
                    }
                }
                case "apfsds":
                    // A long rod: a white-hot shower, pyrophoric fragments burning longer.
                    switch (o)
                    {
                        case Outcome.Penetration: return new Recipe
                        {
                            Sparks = new[] { S(40, 15, 35, 45, 0, Dir.Back, life: 0.8f, size: 0.02f), S(60, 20, 45, 22, 0, Dir.Along, Side.Exit, 0.9f, 0.02f) },
                            Flashes = new[] { F(0.45f, 0.1f, 0, 1.6f), F(0.3f, 0.08f, 0, 0.8f, Side.Exit) },
                            Dust = new[] { D(0.35f) },
                        };
                        case Outcome.Stopped: return new Recipe
                        {
                            Sparks = new[] { S(70, 15, 35, 60, 0, Dir.Back, life: 0.8f, size: 0.02f) },
                            Flashes = new[] { F(0.45f, 0.1f, 0, 1.6f) },
                            Dust = new[] { D(0.45f) },
                        };
                        case Outcome.Glance: return new Recipe
                        {
                            Sparks = new[] { S(45, 20, 45, 12, 0, Dir.Reflect, life: 0.7f, size: 0.02f) },
                            Flashes = new[] { F(0.3f, 0.07f, 0, 1f) },
                            Dust = new[] { D(0.3f, Dir.Reflect) },
                        };
                        default: return null;
                    }
                case "heat":
                    // The jet: molten streaks straight through; a big flash and a dark cloud at the burst.
                    switch (o)
                    {
                        case Outcome.Penetration: return new Recipe
                        {
                            Sparks = new[] { S(30, 30, 60, 8, 0, Dir.Along, Side.Exit, 0.5f, 0.03f, 0.3f, 0.5f), S(10, 8, 20, 50, 1, Dir.Back) },
                            Flashes = new[] { F(0.3f, 0.08f, 0, 1f, Side.Exit) },
                        };
                        case Outcome.Burst: return new Recipe
                        {
                            Sparks = new[] { S(25, 6, 15, 80, 2, Dir.Back, life: 0.7f) },
                            Flashes = new[] { F(0.8f, 0.12f, 1, 2.5f) },
                            Dust = new[] { D(1.1f, dark: true) },
                        };
                        case Outcome.Stopped: return new Recipe { Sparks = new[] { S(20, 6, 14, 70, 2, Dir.Back) }, Dust = new[] { D(0.6f) } };
                        case Outcome.Glance: return new Recipe { Sparks = new[] { S(20, 10, 25, 20, 1, Dir.Reflect) }, Dust = new[] { D(0.4f, Dir.Reflect) } };
                        default: return null;
                    }
                case "he":
                    // HE: an orange fireball flash, burning fragments, a heavy cloud of dust and smoke.
                    switch (o)
                    {
                        case Outcome.Burst: return new Recipe
                        {
                            Sparks = new[] { S(35, 8, 20, 85, 2, Dir.Back, life: 0.8f, size: 0.03f, gravity: 1.2f) },
                            Flashes = new[] { F(1.0f, 0.15f, 2, 3f) },
                            Dust = new[] { D(1.0f), D(0.7f, Dir.Sphere, dark: true) },
                        };
                        case Outcome.Penetration: return new Recipe
                        {
                            Sparks = new[] { S(30, 8, 20, 50, 2, Dir.Along, Side.Exit, 0.7f, 0.03f) },
                            Dust = new[] { D(0.7f, Dir.Along, Side.Exit) },
                        };
                        case Outcome.Stopped: return new Recipe { Sparks = new[] { S(15, 6, 14, 70, 2, Dir.Back) }, Dust = new[] { D(0.7f) } };
                        case Outcome.Glance: return new Recipe { Sparks = new[] { S(15, 10, 22, 25, 2, Dir.Reflect) }, Dust = new[] { D(0.5f, Dir.Reflect) } };
                        default: return null;
                    }
                default:
                    // Full-calibre kinetic: AP, APC, APCBC and their HE-filled versions all look the same at the plate.
                    switch (o)
                    {
                        case Outcome.Penetration: return new Recipe
                        {
                            Sparks = new[] { S(14, 8, 18, 55, 2, Dir.Back), S(22, 10, 25, 35, 1, Dir.Along, Side.Exit, 0.6f) },
                            Flashes = new[] { F(0.25f, 0.07f, 1, 1f) },
                            Dust = new[] { D(0.5f) },
                        };
                        case Outcome.Stopped: return new Recipe
                        {
                            Sparks = new[] { S(30, 6, 16, 70, 2, Dir.Back, life: 0.6f) },
                            Flashes = new[] { F(0.3f, 0.08f, 1, 1f) },
                            Dust = new[] { D(0.6f) },
                        };
                        case Outcome.Glance: return new Recipe
                        {
                            Sparks = new[] { S(26, 12, 30, 18, 1, Dir.Reflect) },
                            Flashes = new[] { F(0.2f, 0.05f, 1, 0.6f) },
                            Dust = new[] { D(0.4f, Dir.Reflect) },
                        };
                        case Outcome.Burst: return new Recipe   // a filled shell bursting (outside after a failed penetration)
                        {
                            Sparks = new[] { S(30, 6, 15, 180, 2, Dir.Sphere, life: 0.7f) },
                            Flashes = new[] { F(0.7f, 0.12f, 2, 2.5f) },
                            Dust = new[] { D(0.6f, Dir.Sphere, dark: true) },
                        };
                        default: return null;
                    }
            }
        }

        public static readonly Color[] Temps =
        {
            new Color(1.00f, 0.95f, 0.85f), new Color(1.00f, 0.78f, 0.35f), new Color(1.00f, 0.45f, 0.10f), new Color(0.70f, 0.12f, 0.03f),
        };
    }

    /// <summary>One playing effect: a VisualEffect, when its spawning stops and when it is removed.</summary>
    public sealed class Emitter
    {
        public GameObject Go;
        public VisualEffect Vfx;
        public float Born, StopAt, EndAt;
        public bool Stopped;
        public Light Light; public float LightPeak, LightEnd;

        /// <summary>Spawning ends at StopAt; the object goes at EndAt. Returns false once it should be removed.</summary>
        public bool Update(float now)
        {
            if (Go == null) return false;
            if (!Stopped && now >= StopAt && Vfx != null)
            {
                Stopped = true;
                try { Vfx.SetFloat(Player.SpawnRate, 0f); } catch { }
                try { Vfx.Stop(); } catch { }
            }
            if (Light != null)
            {
                float f = LightEnd > Born ? 1f - (now - Born) / (LightEnd - Born) : 0f;
                Light.intensity = f > 0f ? LightPeak * f * f : 0f;
                Light.enabled = f > 0f;
            }
            return now < EndAt;
        }

        public void Dispose()
        {
            try { if (Go != null) UnityEngine.Object.Destroy(Go); } catch { }
            Go = null;
        }
    }

    /// <summary>Plays a recipe with the two effect assets (sparks, smoke) from the impactfx bundle.</summary>
    public static class Player
    {
        public const string SpawnRate = "Spawn Rate";
        public static float SparkBrightness = 35f, LightIntensity = 60000f, DustBrightness = 7f;
        static readonly System.Random rng = new System.Random();
        static float U(float a, float b) => a + (b - a) * (float)rng.NextDouble();

        public static List<Emitter> Play(Recipe recipe, Hit hit, VisualEffectAsset sparks, VisualEffectAsset smoke, Transform parent, float now = 0f, bool lights = true)
        {
            var list = new List<Emitter>();
            if (recipe == null) return list;
            Vector3 n = hit.Normal.normalized, d = hit.Dir.normalized;
            Vector3 entry = hit.Point, exit = hit.Point + d * Math.Max(0.02f, hit.Thickness + 0.02f);
            Vector3 reflect = Vector3.Reflect(d, n);
            float cal = Mathf.Max(0.07f, hit.Scale);
            float countK = Mathf.Clamp(Mathf.Sqrt(cal), 0.35f, 1.8f), sizeK = Mathf.Clamp(Mathf.Sqrt(cal), 0.6f, 1.6f), flashK = Mathf.Clamp(cal, 0.35f, 3f);
            Vector3 Axis(Dir dir) => dir == Dir.Back ? n : dir == Dir.Reflect ? reflect : dir == Dir.Along ? d : Vector3.up;

            if (sparks != null)
                foreach (var s in recipe.Sparks)
                {
                    Vector3 at = s.Side == Side.Exit ? exit : entry + n * 0.01f;
                    int count = Math.Max(1, Mathf.RoundToInt(s.Count * countK * 1.8f));
                    var e = New("AO spark burst", sparks, at, parent, now);
                    float speed = (s.SpeedMin + s.SpeedMax) * 0.5f;
                    Vector3 axis = Axis(s.Dir);
                    // Divergence adds a random vector: kept under the speed along the axis, so nothing goes back through the plate.
                    float spread = s.Dir == Dir.Sphere ? speed : speed * 0.75f * Mathf.Sin(Mathf.Min(89f, s.Cone) * Mathf.Deg2Rad);
                    var v = e.Vfx;
                    v.SetFloat(SpawnRate, 0f);
                    v.SetVector2("Burst Count Min/Max", new Vector2(count, count));
                    v.SetVector2("Loop Duration Min/Max", new Vector2(30f, 30f));
                    v.SetVector2("Lifetime Min/Max", new Vector2(s.Life * 0.6f, s.Life * 1.3f));
                    v.SetVector3("Initial Velocity_vector", s.Dir == Dir.Sphere ? Vector3.zero : axis * speed);
                    v.SetFloat("Initial Velocity Divergence", s.Dir == Dir.Sphere ? spread : Mathf.Min(speed * 0.85f, spread + (s.SpeedMax - s.SpeedMin) * 0.25f));
                    v.SetFloat("Drag", s.Drag);
                    v.SetVector3("Gravity Vector", new Vector3(0f, -9.81f * s.Gravity, 0f));
                    // Drawn as streaks along the velocity: length from the spark's size and speed, thin.
                    float length = (s.Size * 5f + speed * 0.013f) * sizeK;
                    v.SetVector2("Size Min/Max", new Vector2(length * 0.6f, length * 1.2f));
                    v.SetFloat("Sparkle Width", 0.12f);
                    v.SetFloat("Turbulence Intensity", 0.2f);
                    v.SetFloat("HDRP Exposure Weight", 0f);
                    var g = Cooling(s.Temp, SparkBrightness);
                    v.SetGradient("Color Over Life", g);
                    if (s.Temp < 2) v.SetGradient("Sparkle Fire Gradient", Fire(s.Temp));
                    Bounds(v);
                    v.Play();
                    e.StopAt = now + 0.05f;
                    e.EndAt = now + s.Life * 1.4f + 0.2f;
                    list.Add(e);
                }

            foreach (var f in recipe.Flashes)
            {
                Vector3 at = f.Side == Side.Exit ? exit : entry + n * 0.02f;
                Emitter e;
                if (sparks != null)
                {
                    e = New("AO flash", sparks, at, parent, now);
                    var v = e.Vfx;
                    float size = f.Size * flashK * 0.55f;   // a small white-hot core; the light does the rest
                    v.SetFloat(SpawnRate, 0f);
                    v.SetVector2("Burst Count Min/Max", new Vector2(1f, 1f));
                    v.SetVector2("Loop Duration Min/Max", new Vector2(30f, 30f));
                    v.SetVector2("Lifetime Min/Max", new Vector2(f.Duration * 0.45f, f.Duration * 0.6f));
                    v.SetVector3("Initial Velocity_vector", n * 0.2f);
                    v.SetFloat("Initial Velocity Divergence", 0.05f);
                    v.SetFloat("Drag", 0f);
                    v.SetVector3("Gravity Vector", Vector3.zero);
                    v.SetVector2("Size Min/Max", new Vector2(size * 0.6f, size));
                    v.SetFloat("Sparkle Width", 1f);
                    v.SetFloat("Turbulence Intensity", 0f);
                    v.SetFloat("HDRP Exposure Weight", 0f);
                    var g = Cooling(f.Temp, SparkBrightness * 3f);
                    v.SetGradient("Color Over Life", g);
                    if (f.Temp < 2) v.SetGradient("Sparkle Fire Gradient", Fire(f.Temp));
                    Bounds(v);
                    v.Play();
                    e.StopAt = now + 0.03f;
                }
                else e = new Emitter { Go = NewGo("AO flash", at, parent), Born = now, StopAt = now };
                e.EndAt = now + f.Duration * 1.6f + 0.1f;
                if (lights && f.Light > 0f)
                {
                    try
                    {
                        var light = e.Go.AddComponent<Light>();
                        try { e.Go.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>(); } catch { }
                        light.type = LightType.Point;
                        light.shadows = LightShadows.None;
                        light.color = Recipes.Temps[Mathf.Clamp(f.Temp, 0, 3)];
                        light.range = Mathf.Max(2f, f.Size * flashK * 12f);
                        e.Light = light;
                        e.LightPeak = LightIntensity * f.Light * flashK;
                        e.LightEnd = now + f.Duration * 1.5f;
                        light.intensity = e.LightPeak;
                    }
                    catch { }
                }
                list.Add(e);
            }

            if (smoke != null)
                foreach (var du in recipe.Dust)
                {
                    Vector3 at = du.Side == Side.Exit ? exit : entry + n * 0.02f;
                    float k = du.Scale * Mathf.Clamp(cal, 0.4f, 2.5f);
                    Vector3 axis = du.Dir == Dir.Sphere ? Vector3.up : Axis(du.Dir);
                    var e = New("AO dust", smoke, at, parent, now);
                    var v = e.Vfx;
                    float burst = 0.12f;
                    v.SetFloat(SpawnRate, Mathf.Clamp(55f * k, 8f, 200f) / burst);
                    v.SetVector3("Initial Velocity_vector", du.Dir == Dir.Sphere ? Vector3.up * 0.5f : axis * (3.2f * Mathf.Sqrt(k)));
                    v.SetFloat("Initial Velocity Divergence", (du.Dir == Dir.Sphere ? 2.2f : 1.6f) * Mathf.Sqrt(k));
                    v.SetVector3("Global Force_vector", du.Dark ? new Vector3(0f, 0.25f, 0f) : new Vector3(0f, -0.15f, 0f));
                    v.SetFloat("Drag", 2.5f);
                    float life = du.Dark ? 3f : 1.4f;
                    v.SetFloat("LifeTime", life);
                    var curve = new AnimationCurve(new Keyframe(0f, 0.2f * k), new Keyframe(0.2f, 0.6f * k), new Keyframe(1f, 1.05f * k));
                    v.SetAnimationCurve("Size Over Life", curve);
                    v.SetGradient("Color Over Life", Dust(du.Dark, DustBrightness));
                    v.Play();
                    e.StopAt = now + burst;
                    e.EndAt = now + burst + life + 0.3f;
                    list.Add(e);
                }
            return list;
        }

        static void Bounds(VisualEffect v)
        {
            v.SetVector3("Bounds_center", Vector3.zero);
            v.SetVector3("Bounds_size", new Vector3(16f, 16f, 16f));
        }

        // The sample's fire gradient (times and luminance kept; the graph uses its ramp for more than colour), in an
        // orange hue. Hotter starts keep the ramp and take their own hue.
        static readonly float[] fireT = { 0f, 0.3f, 0.5f, 0.7f, 0.9f, 1f };
        static readonly float[] fireL = { 0f, 0.13f, 0.5f, 4.6f, 47f, 520f };

        static Gradient Fire(int temp)
        {
            Color hue = temp <= 0 ? new Color(1f, 0.97f, 0.9f) : new Color(1f, 0.85f, 0.55f);
            float lum = hue.r * 0.2126f + hue.g * 0.7152f + hue.b * 0.0722f;
            var c = new GradientColorKey[fireT.Length];
            for (int i = 0; i < c.Length; i++) c[i] = new GradientColorKey(hue * (fireL[i] / lum), fireT[i]);
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(c, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        static GameObject NewGo(string name, Vector3 at, Transform parent)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.position = at;
            if (parent != null) go.transform.SetParent(parent, true);
            return go;
        }

        static Emitter New(string name, VisualEffectAsset asset, Vector3 at, Transform parent, float now)
        {
            var go = NewGo(name, at, parent);
            var v = go.AddComponent<VisualEffect>();
            v.visualEffectAsset = asset;
            return new Emitter { Go = go, Vfx = v, Born = now };
        }

        /// <summary>Starts at a temperature and cools to dull red, fading at the end.</summary>
        static Gradient Cooling(int temp, float k)
        {
            temp = Mathf.Clamp(temp, 0, 3);
            var c = new GradientColorKey[4 - temp];
            for (int i = temp; i < 4; i++)
            {
                float t = (i - temp) / (float)Math.Max(1, 3 - temp);
                c[i - temp] = new GradientColorKey(Recipes.Temps[i] * k * Mathf.Lerp(1f, 0.35f, t), t);
            }
            if (c.Length == 1) c = new[] { new GradientColorKey(Recipes.Temps[3] * k, 0f), new GradientColorKey(Recipes.Temps[3] * k * 0.35f, 1f) };
            var a = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) };
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(c, a);
            return g;
        }

        static Gradient Dust(bool dark, float k)
        {
            Color c0 = dark ? new Color(0.06f, 0.055f, 0.05f) : new Color(0.46f, 0.41f, 0.34f);
            Color c1 = dark ? new Color(0.14f, 0.13f, 0.12f) : new Color(0.55f, 0.52f, 0.47f);
            var c = new[] { new GradientColorKey(c0 * k, 0f), new GradientColorKey(c1 * k, 1f) };
            var a = new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(dark ? 0.9f : 0.7f, 0.06f), new GradientAlphaKey(dark ? 0.55f : 0.35f, 0.45f), new GradientAlphaKey(0f, 1f) };
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(c, a);
            return g;
        }
    }
}
