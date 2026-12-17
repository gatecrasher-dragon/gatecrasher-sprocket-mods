using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Materials of the magazine bodies, generated in code from layers so each can be changed on its own:
    ///   1. metal      the steel underneath;
    ///   2. paint      a flat colour over the metal (box and drum: black). The shell tray has no paint layer:
    ///                 it is light grey, glossy bare metal;
    ///   3. scratches  light random scratches, mostly scuffing the paint, a few through to the metal;
    ///   4. wear       paint rubbed off along corners and sheet edges.
    /// The paint of the box and the drum is the breeches' paint (Prerender.Breeches.BreechArt, shared code): the
    /// same gloss, scratches and corner wear in the magazine's colour, so a magazine in the default black and an
    /// autocannon breech carry the same texture. Only the shell tray's bare metal is made here.
    /// Every look has two materials: the surface (tiles over the faces, box-projected UVs) and the edge strip
    /// (laid along sharp edges by Magazines.BuildMesh: u from the edge inward, v along it). Each material has a
    /// base colour map, a normal map and a mask map (HDRP Lit: metallic in red, occlusion in green, smoothness
    /// in alpha - the specular response).
    /// The colours and the amount of scratches and wear are config values; changing one rebuilds the maps.
    /// </summary>
    internal static class MagazineArt
    {
        /// <summary>Metres of surface one tile of the surface maps covers.</summary>
        internal const float SurfaceTile = 0.2f;
        /// <summary>Metres of edge one tile of the edge maps covers (along the edge).</summary>
        internal const float EdgeTile = 0.16f;
        /// <summary>Width of the edge strip (m) for the clay reference round; scales with the round.</summary>
        internal const float EdgeWidth = 0.004f;

        private const int SurfaceSize = 512, EdgeAcross = 64, EdgeAlong = 512;

        private static ConfigEntry<string> paintColour, trayColour;
        private static ConfigEntry<float> scratchAmount, wearAmount;
        private static readonly Dictionary<int, Material[]> cache = new();
        private static Shader shader;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Magazine models";
            paintColour = config.Bind(s, "Magazine colour", "#1C1C1E", "Paint colour of box and drum magazines (hex RGB).");
            // The old default was too dark: a config still holding it takes the new one (the autocannon breeches' black).
            if (string.Equals(paintColour.Value?.Trim(), "#0B0B0C", StringComparison.OrdinalIgnoreCase)) paintColour.Value = "#1C1C1E";
            trayColour = config.Bind(s, "Shell tray colour", "#B4B7BB", "Metal colour of the shell tray (hex RGB). The tray is bare, glossy metal.");
            scratchAmount = config.Bind(s, "Scratches", 1f, "Amount of light scratches on magazines (0 = none, 1 = normal, 2 = heavy).");
            wearAmount = config.Bind(s, "Corner wear", 1f, "Amount of wear along corners and edges of magazines (0 = none, 1 = normal, 2 = heavy).");
            EventHandler changed = Changed;
            paintColour.SettingChanged += changed;
            trayColour.SettingChanged += changed;
            scratchAmount.SettingChanged += changed;
            wearAmount.SettingChanged += changed;
        }

        private static void Changed(object sender, EventArgs e) => cache.Clear();

        /// <summary>[surface, edge strip] for a magazine style.</summary>
        internal static Material[] MaterialsFor(MagazineStyle style)
        {
            int look = style == MagazineStyle.Tray ? 1 : 0;
            if (cache.TryGetValue(look, out var m) && m != null && m[0] != null && m[1] != null) return m;
            try
            {
                m = Build(look);
                cache[look] = m;
                return m;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Magazine materials failed: {e}");
                return null;
            }
        }

        // ------------------------------------------------------------------ layers

        private struct Texel
        {
            public float R, G, B;      // base colour (sRGB)
            public float Metal, Smooth, Height;
        }

        /// <summary>The shell tray's bare metal.</summary>
        private sealed class Look
        {
            public float R, G, B;      // the metal's colour
            public float Scratches, Wear;
        }

        private const float TraySmooth = 0.68f;

        /// <summary>The tray's surface with scratch depth s (0-1) and two noise values (0-1).</summary>
        private static Texel Surface(Look k, float s, float broad, float brushed)
        {
            Texel t;
            float tone = (0.97f + 0.04f * brushed + 0.02f * broad) * (1f - 0.20f * s);
            t.R = k.R * tone; t.G = k.G * tone; t.B = k.B * tone;
            t.Metal = 1f;
            t.Smooth = TraySmooth + 0.04f - 0.08f * brushed - 0.30f * s;
            t.Height = -0.8f * s + 0.10f * (brushed - 0.5f);
            return t;
        }

        /// <summary>The tray's edge strip with wear w (0-1) and a noise value: bare metal scuffs duller and a touch lighter where it rubs.</summary>
        private static Texel Edge(Look k, float w, float fine)
        {
            Texel t;
            float tone = 1f + w * (0.10f * fine - 0.02f);
            t.R = k.R * tone; t.G = k.G * tone; t.B = k.B * tone;
            t.Metal = 1f;
            t.Smooth = Mathf.Lerp(TraySmooth, 0.48f + 0.10f * fine, w);
            t.Height = -0.4f * w * fine;
            return t;
        }

        /// <summary>A shared paint map's texels as this file's.</summary>
        private static Texel[] From(Prerender.Breeches.BreechArt.Map map)
        {
            var px = new Texel[map.Source.Length];
            for (int i = 0; i < px.Length; i++)
            {
                var s = map.Source[i];
                px[i] = new Texel { R = s.R, G = s.G, B = s.B, Metal = s.Metal, Smooth = s.Smooth, Height = s.Height };
            }
            return px;
        }

        // ------------------------------------------------------------------ maps

        private static Material[] Build(int look)
        {
            var k = new Look();
            var c = ParseColour(look == 0 ? paintColour?.Value : trayColour?.Value, look == 0 ? new Color(0.110f, 0.110f, 0.118f) : new Color(0.706f, 0.718f, 0.733f));
            k.R = c.r; k.G = c.g; k.B = c.b;
            k.Scratches = Mathf.Clamp(scratchAmount?.Value ?? 1f, 0f, 3f);
            k.Wear = Mathf.Clamp(wearAmount?.Value ?? 1f, 0f, 3f);
            if (look == 0)
            {
                // Box and drum: the breeches' paint in the magazine's colour, with normal corner wear.
                var paint = Prerender.Breeches.BreechArt.PaintSurface(c.r, c.g, c.b, k.Scratches);
                var worn = Prerender.Breeches.BreechArt.PaintEdge(c.r, c.g, c.b, 2, k.Wear);
                var paintMat = NewMaterial("magazine painted", From(paint), paint.W, paint.H, false, 1.4f);
                var wornMat = NewMaterial("magazine painted edge", From(worn), worn.W, worn.H, true, 0.6f);
                Plugin.Verb($"Magazine materials built (painted, shared with the breeches): colour #{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}, scratches {k.Scratches:0.##}, corner wear {k.Wear:0.##}, shader '{paintMat.shader?.name}'.");
                return new[] { paintMat, wornMat };
            }
            const string name = "tray";

            // Surface.
            int n = SurfaceSize;
            var scratch = ScratchField(n, 100, k.Scratches, 7919 + look);
            var surface = new Texel[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float broad = Noise(x / 64f, y / 64f, n / 64, n / 64, 11);
                    float brushed = Noise(x / 64f, y / 2f, n / 64, n / 2, 37);
                    surface[y * n + x] = Surface(k, scratch[y * n + x], broad, brushed);
                }
            var surfaceMat = NewMaterial("magazine " + name, surface, n, n, false, 1.4f);

            // Edge strip: x across (u, 0 at the edge), y along (v).
            int w = EdgeAcross, h = EdgeAlong;
            var edge = new Texel[w * h];
            for (int y = 0; y < h; y++)
            {
                float reach = (0.10f + 0.30f * Noise(y / 32f, 0.5f, h / 32, 1, 41) + 0.14f * Noise(y / 8f, 0.5f, h / 8, 1, 43)) * k.Wear;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    float jitter = 0.10f * (Noise(x / 8f, y / 8f, w / 8, h / 8, 47) - 0.5f);
                    float rubbed = k.Wear <= 0f ? 0f : 1f - Smooth01(reach - 0.05f, reach + 0.05f, u + jitter);
                    float chips = Smooth01(0.74f, 0.80f, Noise(x / 4f, y / 4f, w / 4, h / 4, 53)) * (1f - Smooth01(0.30f, 0.75f, u)) * Mathf.Clamp01(k.Wear);
                    float wear = Mathf.Max(rubbed, chips) * (1f - Smooth01(0.72f, 0.92f, u)); // nothing at the inner border
                    edge[y * w + x] = Edge(k, wear, Noise(x / 2f, y / 2f, w / 2, h / 2, 59));
                }
            }
            var edgeMat = NewMaterial("magazine " + name + " edge", edge, w, h, true, 1.0f);
            Plugin.Verb($"Magazine materials built ({name}): colour #{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}, scratches {k.Scratches:0.##}, corner wear {k.Wear:0.##}, shader '{surfaceMat.shader?.name}'.");
            return new[] { surfaceMat, edgeMat };
        }

        /// <summary>Random light scratches drawn into a tiling field (0-1 depth).</summary>
        private static float[] ScratchField(int n, int count, float amount, int seed)
        {
            var f = new float[n * n];
            if (amount <= 0f) return f;
            var rng = new System.Random(seed);
            float dominant = (float)(rng.NextDouble() * Math.PI);
            int total = (int)(count * Mathf.Clamp(amount, 0f, 3f));
            for (int i = 0; i < total; i++)
            {
                float x = (float)rng.NextDouble() * n, y = (float)rng.NextDouble() * n;
                float angle = rng.NextDouble() < 0.7 ? dominant + ((float)rng.NextDouble() - 0.5f) * 0.9f : (float)(rng.NextDouble() * Math.PI * 2);
                float length = 20f + (float)Math.Pow(rng.NextDouble(), 2.0) * 200f;
                float depth = Mathf.Clamp01((float)Math.Pow(rng.NextDouble(), 2.2) * 1.05f); // most are shallow
                float width = 0.7f + (float)rng.NextDouble() * 0.7f;
                float bend = ((float)rng.NextDouble() - 0.5f) * 0.006f;
                int steps = (int)(length * 2f);
                for (int s = 0; s <= steps; s++)
                {
                    float t = s / (float)steps;
                    float d = depth * Mathf.Sin(t * Mathf.PI); // fades in and out
                    angle += bend;
                    x += Mathf.Cos(angle) * 0.5f;
                    y += Mathf.Sin(angle) * 0.5f;
                    int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
                    for (int oy = -1; oy <= 2; oy++)
                        for (int ox = -1; ox <= 2; ox++)
                        {
                            float dx = cx + ox + 0.5f - x, dy = cy + oy + 0.5f - y;
                            float v = d * Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / width);
                            if (v <= 0f) continue;
                            int ix = Mod(cx + ox, n), iy = Mod(cy + oy, n);
                            if (v > f[iy * n + ix]) f[iy * n + ix] = v;
                        }
                }
            }
            return f;
        }

        private static Material NewMaterial(string name, Texel[] px, int w, int h, bool edge, float relief)
        {
            var colour = new Color32[w * h];
            var normal = new Color32[w * h];
            var mask = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    var t = px[i];
                    colour[i] = new Color32(B(t.R), B(t.G), B(t.B), 255);
                    // Normal from the height's slope. The strip does not tile across (x), so clamp there.
                    int xl = edge ? Math.Max(0, x - 1) : Mod(x - 1, w), xr = edge ? Math.Min(w - 1, x + 1) : Mod(x + 1, w);
                    float dx = (px[y * w + xr].Height - px[y * w + xl].Height) * relief;
                    float dy = (px[Mod(y + 1, h) * w + x].Height - px[Mod(y - 1, h) * w + x].Height) * relief;
                    var nv = new Vector3(-dx, -dy, 1f).normalized;
                    // HDRP unpacks normal maps as (x in alpha, y in green) after multiplying alpha by red: red = 1.
                    normal[i] = new Color32(255, B(nv.y * 0.5f + 0.5f), B(nv.z * 0.5f + 0.5f), B(nv.x * 0.5f + 0.5f));
                    float ao = Mathf.Clamp(1f + Math.Min(0f, t.Height) * 0.15f, 0.7f, 1f);
                    mask[i] = new Color32(B(t.Metal), B(ao), 0, B(t.Smooth));
                }

            Texture2D Make(string kind, Color32[] data, bool linear)
            {
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, linear) { name = $"AmmoOverhaul {name} {kind}" };
                tex.wrapMode = TextureWrapMode.Repeat;
                if (edge) { try { tex.wrapModeU = TextureWrapMode.Clamp; } catch { } } // the mesh also keeps u inside the strip
                tex.filterMode = FilterMode.Trilinear;
                tex.anisoLevel = 8;
                tex.SetPixels32(new Il2CppStructArray<Color32>(data));
                tex.Apply(true, true);
                tex.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(tex);
                return tex;
            }

            shader ??= Shader.Find("HDRP/Lit");
            Material mat = shader != null ? new Material(shader) : RackAssets.TryFind() ? new Material(RackAssets.Material) : null;
            if (mat == null) throw new InvalidOperationException("no lit shader found");
            mat.name = "AmmoOverhaul " + name;
            var baseMap = Make("colour", colour, false);
            foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_BaseMap" })
                if (mat.HasProperty(p)) mat.SetTexture(p, baseMap);
            foreach (var p in new[] { "_BaseColor", "_Color" })
                if (mat.HasProperty(p)) mat.SetColor(p, Color.white);
            if (mat.HasProperty("_NormalMap"))
            {
                mat.SetTexture("_NormalMap", Make("normal", normal, true));
                if (mat.HasProperty("_NormalScale")) mat.SetFloat("_NormalScale", 1f);
                if (mat.HasProperty("_NormalMapSpace")) mat.SetFloat("_NormalMapSpace", 0f); // tangent space
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            }
            if (mat.HasProperty("_MaskMap"))
            {
                mat.SetTexture("_MaskMap", Make("mask", mask, true));
                // The mask holds the values themselves: remap ranges 0-1.
                foreach (var (p, v) in new[] { ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_Metallic", 1f), ("_Smoothness", 1f) })
                    if (mat.HasProperty(p)) mat.SetFloat(p, v);
                mat.EnableKeyword("_MASKMAP");
            }
            else
            {
                // No mask map on this shader: fall back to the look's average values.
                float metal = 0f, smooth = 0f;
                foreach (var t in px) { metal += t.Metal; smooth += t.Smooth; }
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metal / px.Length);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth / px.Length);
            }
            mat.enableInstancing = true;
            mat.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(mat);
            return mat;
        }

        // ------------------------------------------------------------------ helpers

        private static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        private static int Mod(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

        private static float Smooth01(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Math.Max(1e-6f, b - a));
            return t * t * (3f - 2f * t);
        }

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1103515245u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        /// <summary>Value noise that tiles every px by py lattice cells.</summary>
        private static float Noise(float x, float y, int px, int py, int seed)
        {
            px = Math.Max(1, px); py = Math.Max(1, py);
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(Mod(xi, px), Mod(yi, py), seed), b = Hash(Mod(xi + 1, px), Mod(yi, py), seed);
            float c = Hash(Mod(xi, px), Mod(yi + 1, py), seed), d = Hash(Mod(xi + 1, px), Mod(yi + 1, py), seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static Color ParseColour(string hex, Color fallback)
        {
            try
            {
                string s = (hex ?? "").Trim().TrimStart('#');
                if (s.Length == 6)
                {
                    int v = Convert.ToInt32(s, 16);
                    return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
                }
            }
            catch { }
            return fallback;
        }
    }
}
