using System;
using System.Numerics;

namespace Prerender.Breeches;

/// <summary>
/// Breech materials, generated from layers as the magazines' are (MagazineArt), so each can be changed alone:
///   1. metal      the steel underneath: machined (block, slot, fasteners) or polished (sliding tubes);
///   2. paint      glossy white over the metal (base and breech ring);
///   3. scratches  light random scratches; shallow ones dull the gloss, deep ones reach the steel;
///   4. wear       corners: paint rubbed and chipped through, bare steel scuffed and nicked; and the inside
///                 of the loading opening, scraped almost bare by rounds going in.
/// Surface looks tile over the faces. Edge looks are strips laid along sharp edges (u from the edge inward,
/// v along it); their alpha is the wear, so a strip only shows where it is worn (alpha clip) and strips that
/// overlap at a corner add up instead of covering each other.
/// Each look has a base colour map, a normal map and a mask (metallic, occlusion, smoothness).
/// </summary>
static class BreechArt
{
    public const float RefCalibre = 0.075f;     // metres per calibre in the preview
    public const float SurfaceTile = 0.2f;      // metres one surface tile covers (as the magazines)
    public const float EdgeTile = 0.16f;        // metres one edge tile covers along the edge, at normal width
    const int SurfaceSize = 512, EdgeAcross = 64, EdgeAlong = 1024;

    public struct Texel { public float R, G, B, Metal, Smooth, Height, Alpha; }

    public sealed class Map
    {
        public int W, H; public bool Strip;
        public Vector4[] Colour;    // linear rgb, alpha
        public Vector4[] Surface;   // normal x, normal y, metallic, smoothness
        public float[] AO;
        public Texel[] Source;
        public float UScale, VScale;   // model uv (calibres) to texture uv
    }

    sealed class Finish
    {
        public bool Painted;
        public float R, G, B;          // paint colour, or the bare metal's colour (sRGB)
        public float Gloss;            // smoothness of the clean surface
        public float Scratches, Wear;  // amounts: 0 none, 1 normal, 2 heavy
        public float Grain;            // bare metal: depth of the machining or polishing lines
        public float Peel;             // paint: depth of the slight waviness a sprayed gloss coat has
        public float Scuff;            // paint: how much a shallow mark lightens it (dark paints scuff grey)
        public float Bare = SteelGrey; // paint: the steel that shows where it is worn through (sRGB)
    }

    const float SteelGrey = 0.78f;          // what shows where the paint is worn through (sRGB)
    const float WornMetal = 0.35f;          // and how metallic it is: a dull grey with a little glint, not mirror steel, so it stays soft in any light
    const float RubbedSmooth = 0.60f;       // steel rubbed bare at a corner

    // One paint recipe for every colour: the same gloss, peel, scratches and wear, with the same seeds, so two
    // colours differ only in their colour maps. Dark paints scuff grey and show a darker steel where worn
    // through; light ones do not scuff lighter and show a pale steel.
    public const float PaintGloss = 0.74f;
    // The white is a white-grey (pure white blew out in the game's light); the black a dark charcoal (#1C1C1E).
    public const float WhiteR = 0.110f, WhiteG = 0.110f, WhiteB = 0.118f, BlackR = 0.110f, BlackG = 0.110f, BlackB = 0.118f;
    static readonly float[] WearOf = { 0f, 0.6f, 0.85f, 1.25f };   // by wear class: none, light, normal, heavy
    static readonly int[] EdgeSeed = { 0, 77, 101, 202 };

    static Finish PaintFinish(float r, float g, float b, float wear, float scratches)
    {
        float light = Smooth01(0.2f, 0.7f, 0.2126f * r + 0.7152f * g + 0.0722f * b);
        return new Finish { Painted = true, R = r, G = g, B = b, Gloss = PaintGloss, Scratches = 0.18f * scratches, Wear = wear, Peel = 0.05f,
                            Scuff = Lerp(0.10f, 0f, light), Bare = Lerp(0.50f, SteelGrey, light) };
    }

    /// <summary>The painted surface in a colour (sRGB). scratches: 0 none, 1 normal, 2 heavy.</summary>
    public static Map PaintSurface(float r, float g, float b, float scratches = 1f)
        => SurfaceMap(PaintFinish(r, g, b, WearOf[2], scratches), 60, 7919, RefCalibre / SurfaceTile);

    /// <summary>The paint's edge strip in a colour, for a wear class (1 light, 2 normal, 3 heavy). wear: 0 none, 1 normal, 2 heavy.</summary>
    public static Map PaintEdge(float r, float g, float b, int cls, float wear = 1f)
    {
        cls = Math.Clamp(cls, 1, 3);
        // Wider strips repeat less often along, so marks keep their shape.
        return EdgeMap(PaintFinish(r, g, b, WearOf[cls] * wear, 1f), EdgeSeed[cls], RefCalibre / EdgeTile * Geo.Width(1) / Geo.Width(cls), Geo.Width(cls));
    }

    static readonly Finish Machined = new() { R = 0.76f, G = 0.77f, B = 0.79f, Gloss = 0.68f, Scratches = 0.8f, Wear = 1.6f, Grain = 0.10f };
    static readonly Finish Polished = new() { R = 0.86f, G = 0.87f, B = 0.88f, Gloss = 0.80f, Scratches = 0.25f, Wear = 0f, Grain = 0.03f };

    /// <summary>Bare and polished steel repeat their map this many times as often as paint does: finer scratches and grain.</summary>
    public const float MetalDetail = 2.5f;
    /// <summary>How strongly scratches show on bare and polished steel (tone, gloss and relief alike).</summary>
    public const float MetalScratchOpacity = 0.11f;

    public static readonly Map[] Maps = new Map[12];

    public static void Build()
    {
        float perCalibre = RefCalibre / SurfaceTile, alongNormal = RefCalibre / EdgeTile;
        Maps[(int)Look.Paint] = PaintSurface(WhiteR, WhiteG, WhiteB);
        Maps[(int)Look.Steel] = SurfaceMap(Machined, 100, 7920, perCalibre * MetalDetail);
        Maps[(int)Look.Chrome] = SurfaceMap(Polished, 100, 7921, perCalibre * MetalDetail);
        Maps[(int)Look.PaintEdgeLight] = PaintEdge(WhiteR, WhiteG, WhiteB, 1);
        Maps[(int)Look.PaintEdge] = PaintEdge(WhiteR, WhiteG, WhiteB, 2);
        Maps[(int)Look.PaintEdgeHeavy] = PaintEdge(WhiteR, WhiteG, WhiteB, 3);
        Maps[(int)Look.Scraped] = ScrapedMap(PaintFinish(WhiteR, WhiteG, WhiteB, WearOf[2], 1f), Machined, 404, perCalibre);
        Maps[(int)Look.Black] = PaintSurface(BlackR, BlackG, BlackB);
        Maps[(int)Look.BlackEdgeLight] = PaintEdge(BlackR, BlackG, BlackB, 1);
        Maps[(int)Look.BlackEdge] = PaintEdge(BlackR, BlackG, BlackB, 2);
        Maps[(int)Look.BlackEdgeHeavy] = PaintEdge(BlackR, BlackG, BlackB, 3);
        Maps[(int)Look.SteelEdge] = EdgeMap(Machined, 303, alongNormal * Geo.Width(1) / Geo.Width(3), Geo.Width(3));
    }

    // ------------------------------------------------------------------ layers

    /// <summary>The surface with scratch depth s (0-1) and noise values (0-1).</summary>
    static Texel Surface(Finish k, float s, float broad, float fine, float lines, float peel)
    {
        Texel t;
        if (k.Painted)
        {
            float metal = Smooth01(0.55f, 0.85f, s);           // deep scratches reach the steel
            float tone = (0.975f + 0.03f * broad) * (1f - 0.10f * s);   // shallow ones leave a faint grey line
            float steel = k.Bare * (0.9f + 0.2f * fine);
            float lift = k.Scuff * s;
            t.R = Lerp(k.R * tone + lift, steel, metal);
            t.G = Lerp(k.G * tone + lift, steel, metal);
            t.B = Lerp(k.B * tone + lift, steel * 1.02f, metal);
            t.Metal = metal * WornMetal;
            t.Smooth = Lerp(k.Gloss + 0.04f * (broad - 0.5f) - 0.35f * s, RubbedSmooth, metal);
            t.Height = -s + k.Peel * (peel - 0.5f) + 0.015f * (fine - 0.5f);
        }
        else
        {
            s *= MetalScratchOpacity;
            float tone = (0.96f + 0.06f * lines + 0.02f * broad) * (1f - 0.15f * s);
            t.R = k.R * tone; t.G = k.G * tone; t.B = k.B * tone;
            t.Metal = 1f;
            t.Smooth = k.Gloss + 0.03f - 0.06f * lines - 0.30f * s;
            t.Height = -0.8f * s + k.Grain * (lines - 0.5f);
        }
        t.Alpha = 1f;
        return t;
    }

    /// <summary>The edge strip with wear w (0-1; 1 = rubbed through), scratch depth s and a noise value.</summary>
    static Texel Edge(Finish k, float w, float s, float fine)
    {
        Texel t;
        if (k.Painted)
        {
            // Wear and scratches read alike: a shallow mark only dulls the gloss and leaves a faint grey, and
            // only the deepest part, right at the edge, is through to the steel (the same depths as Surface).
            float depth = MathF.Max(w, s);
            float bare = Smooth01(0.55f, 0.85f, depth);
            float steel = k.Bare * (0.85f + 0.3f * fine);
            float lift = k.Scuff * depth;
            float tone = 1f - 0.10f * depth * (1f - bare);
            t.R = Lerp(k.R * tone + lift, steel, bare);
            t.G = Lerp(k.G * tone + lift, steel, bare);
            t.B = Lerp(k.B * tone + lift, steel * 1.02f, bare);
            t.Metal = bare * WornMetal;
            t.Smooth = Lerp(k.Gloss - 0.35f * depth, RubbedSmooth - 0.08f + 0.14f * fine, bare);
            t.Height = -0.7f * depth;                    // down to the paint's thickness
            t.Alpha = Smooth01(0f, 0.04f, depth);
        }
        else
        {
            // Bare steel scuffs duller and a touch lighter where it rubs, and takes nicks.
            float rub = MathF.Max(w, 0.7f * s);
            float tone = 1f + rub * (0.12f * fine - 0.08f) - 0.15f * s;
            t.R = k.R * tone; t.G = k.G * tone; t.B = k.B * tone;
            t.Metal = 1f;
            t.Smooth = Lerp(k.Gloss, 0.44f + 0.12f * fine, rub);
            t.Height = -0.4f * w * fine - 0.9f * s;
            t.Alpha = Smooth01(0f, 0.04f, rub);
        }
        return t;
    }

    // ------------------------------------------------------------------ maps

    static Map SurfaceMap(Finish k, int scratchCount, int seed, float perCalibre)
    {
        int n = SurfaceSize;
        var scratch = ScratchField(n, n, scratchCount, k.Scratches, seed, 1f, false);
        var px = new Texel[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float broad = Noise(x / 64f, y / 64f, n / 64, n / 64, 11);
                float fine = Noise(x / 4f, y / 4f, n / 4, n / 4, 23);
                float lines = 0.6f * Noise(x / 64f, y / 2f, n / 64, n / 2, 37) + 0.4f * Noise(x / 16f, y / 4f, n / 16, n / 4, 39);
                float peel = Noise(x / 32f, y / 32f, n / 32, n / 32, 29);
                px[y * n + x] = Surface(k, scratch[y * n + x], broad, fine, lines, peel);
            }
        return Pack(px, n, n, false, 1.4f, perCalibre, perCalibre);
    }

    /// <summary>
    /// The inside of the loading opening: rounds scrape along it (texture y) as they go in, so almost all the
    /// paint is gone. Bare steel burnished in streaks along the way the rounds travel, long scratches the same
    /// way, and a few thin islands of dulled paint left between the streaks.
    /// </summary>
    static Map ScrapedMap(Finish paint, Finish steel, int seed, float perCalibre)
    {
        int n = SurfaceSize;
        var scratch = ScratchField(n, n, 150, 1f, seed, 1f, false, MathF.PI / 2);
        var px = new Texel[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float broad = Noise(x / 64f, y / 64f, n / 64, n / 64, 11);
                float fine = Noise(x / 4f, y / 4f, n / 4, n / 4, 23);
                float streak = 0.55f * Noise(x / 4f, y / 128f, n / 4, n / 128, 61) + 0.45f * Noise(x / 2f, y / 64f, n / 2, n / 64, 63);
                float s = scratch[y * n + x];
                // Where paint is left: thin islands drawn out along the scrape, cut by any scratch across them.
                float left = 0.65f * Noise(x / 8f, y / 128f, n / 8, n / 128, 67) + 0.35f * Noise(x / 16f, y / 32f, n / 16, n / 32, 69);
                float p = Smooth01(0.67f, 0.71f, left) * (1f - Smooth01(0.15f, 0.45f, s));

                Texel bare;
                float tone = (1.00f + 0.10f * streak + 0.02f * broad) * (1f - 0.12f * s);
                bare.R = MathF.Min(1f, steel.R * tone * 1.06f); bare.G = MathF.Min(1f, steel.G * tone * 1.06f); bare.B = MathF.Min(1f, steel.B * tone * 1.06f);
                bare.Metal = 0.65f;        // scuffed steel scatters light as well as mirroring it, so it never goes black
                bare.Smooth = 0.46f + 0.12f * streak - 0.20f * s;     // scraped, not polished: a soft sheen, no mirror
                bare.Height = -0.45f * s + 0.04f * (streak - 0.5f);
                bare.Alpha = 1f;

                Texel coat = Surface(paint, 0.35f, broad, fine, 0f, 0.5f);      // what is left is scuffed dull
                coat.Height += 0.3f;                                              // and stands above the steel
                Texel t;
                t.R = Lerp(bare.R, coat.R, p); t.G = Lerp(bare.G, coat.G, p); t.B = Lerp(bare.B, coat.B, p);
                t.Metal = Lerp(bare.Metal, coat.Metal, p); t.Smooth = Lerp(bare.Smooth, coat.Smooth, p);
                t.Height = Lerp(bare.Height, coat.Height, p); t.Alpha = 1f;
                px[y * n + x] = t;
            }
        return Pack(px, n, n, false, 1.4f, perCalibre, perCalibre);
    }

    /// <summary>x across (u, 0 at the edge), y along (v).</summary>
    static Map EdgeMap(Finish k, int seed, float alongPerCalibre, float widthCalibres)
    {
        int w = EdgeAcross, h = EdgeAlong;
        // How much longer a texel is along the edge than across it.
        float aspect = (1f / alongPerCalibre / h) / (widthCalibres / w);
        var scratch = ScratchField(w, h, k.Painted ? 70 : 260, k.Wear, seed, aspect, true);
        var px = new Texel[w * h];
        for (int y = 0; y < h; y++)
        {
            float reach = MathF.Max(0f, -0.11f + 0.34f * Noise(y / 64f, 0.5f, h / 64, 1, 41) + 0.14f * Noise(y / 16f, 0.5f, h / 16, 1, 43)) * k.Wear;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float jitter = 0.10f * (Noise(x / 8f, y / 4f, w / 8, h / 4, 47) - 0.5f);
                float soft = k.Painted ? 0.12f : 0.04f;        // paint thins gradually toward the edge
                float rubbed = (1f - Smooth01(reach - soft, reach + soft, u + jitter)) * Smooth01(0f, 0.03f, reach);   // some stretches are untouched
                float chips = Smooth01(k.Painted ? 0.80f : 0.76f, k.Painted ? 0.86f : 0.81f, Noise(x / 4f, y / 2f, w / 4, h / 2, 53)) * (1f - Smooth01(0.25f, 0.70f, u)) * Math.Clamp(k.Wear, 0f, 1f);
                float fade = 1f - Smooth01(0.72f, 0.92f, u);     // nothing at the inner border
                px[y * w + x] = Edge(k, MathF.Max(rubbed, chips) * fade, scratch[y * w + x] * fade, Noise(x / 2f, y / 2f, w / 2, h / 2, 59));
            }
        }
        return Pack(px, w, h, true, k.Painted ? 0.6f : 1.0f, 1f, alongPerCalibre);
    }

    /// <summary>
    /// Random light scratches drawn into a field (0-1 depth) that tiles along y, and along x unless it is a
    /// strip. In a strip they start near the edge (x = 0) and are short; aspect is how much longer a texel is
    /// along y than along x.
    /// </summary>
    static float[] ScratchField(int w, int h, int count, float amount, int seed, float aspect, bool strip, float along = float.NaN)
    {
        var f = new float[w * h];
        if (amount <= 0f) return f;
        var rng = new Random(seed);
        float dominant = (float)(rng.NextDouble() * Math.PI);
        if (!float.IsNaN(along)) dominant = along;   // a set direction instead of a random one
        int total = (int)(count * Math.Clamp(amount, 0f, 3f));
        for (int i = 0; i < total; i++)
        {
            float x, y = (float)rng.NextDouble() * h, angle, length;
            if (strip)
            {
                x = (float)Math.Pow(rng.NextDouble(), 1.8) * w * 0.55f;
                angle = (float)(rng.NextDouble() * Math.PI * 2);
                length = 5f + (float)Math.Pow(rng.NextDouble(), 2.0) * 38f;
            }
            else
            {
                x = (float)rng.NextDouble() * w;
                angle = rng.NextDouble() < 0.7 ? dominant + ((float)rng.NextDouble() - 0.5f) * 0.9f : (float)(rng.NextDouble() * Math.PI * 2);
                length = 20f + (float)Math.Pow(rng.NextDouble(), 2.0) * 200f;
            }
            float depth = Math.Clamp((float)Math.Pow(rng.NextDouble(), 2.2) * 1.05f, 0f, 1f);   // most are shallow
            float width = 0.7f + (float)rng.NextDouble() * 0.7f;
            float bend = ((float)rng.NextDouble() - 0.5f) * (strip ? 0.006f : 0.002f);
            int steps = (int)(length * 2f);
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float d = depth * MathF.Sin(t * MathF.PI);   // fades in and out
                angle += bend;
                x += MathF.Cos(angle) * 0.5f;
                y += MathF.Sin(angle) * 0.5f / aspect;
                int cx = (int)MathF.Floor(x), cy = (int)MathF.Floor(y);
                for (int oy = -1; oy <= 2; oy++)
                    for (int ox = -1; ox <= 2; ox++)
                    {
                        float dx = cx + ox + 0.5f - x, dy = (cy + oy + 0.5f - y) * aspect;
                        float v = d * Math.Clamp(1f - MathF.Sqrt(dx * dx + dy * dy) / width, 0f, 1f);
                        if (v <= 0f) continue;
                        int ix = cx + ox, iy = Mod(cy + oy, h);
                        if (strip) { if (ix < 0 || ix >= w) continue; } else ix = Mod(ix, w);
                        if (v > f[iy * w + ix]) f[iy * w + ix] = v;
                    }
            }
        }
        return f;
    }

    static Map Pack(Texel[] px, int w, int h, bool strip, float relief, float uScale, float vScale)
    {
        var m = new Map { W = w, H = h, Strip = strip, Source = px, UScale = uScale, VScale = vScale, Colour = new Vector4[w * h], Surface = new Vector4[w * h], AO = new float[w * h] };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x; var t = px[i];
                // Normal from the height's slope. A strip does not tile across (x), so clamp there.
                int xl = strip ? Math.Max(0, x - 1) : Mod(x - 1, w), xr = strip ? Math.Min(w - 1, x + 1) : Mod(x + 1, w);
                float dx = (px[y * w + xr].Height - px[y * w + xl].Height) * relief;
                float dy = (px[Mod(y + 1, h) * w + x].Height - px[Mod(y - 1, h) * w + x].Height) * relief;
                var nv = Vector3.Normalize(new Vector3(-dx, -dy, 1f));
                m.Colour[i] = new Vector4(Linear(t.R), Linear(t.G), Linear(t.B), t.Alpha);
                m.Surface[i] = new Vector4(nv.X, nv.Y, Math.Clamp(t.Metal, 0f, 1f), Math.Clamp(t.Smooth, 0f, 1f));
                m.AO[i] = Math.Clamp(1f + MathF.Min(0f, t.Height) * 0.15f, 0.7f, 1f);
            }
        return m;
    }

    /// <summary>Whether two looks have the same normal map and the same alpha: then one texture serves both.</summary>
    public static bool SameRelief(Look a, Look b)
    {
        Map x = Maps[(int)a], y = Maps[(int)b];
        if (x.W != y.W || x.H != y.H) return false;
        for (int i = 0; i < x.Surface.Length; i++)
            if (x.Surface[i].X != y.Surface[i].X || x.Surface[i].Y != y.Surface[i].Y || x.Colour[i].W != y.Colour[i].W || x.AO[i] != y.AO[i]) return false;
        return true;
    }

    /// <summary>Whether two looks also have the same metallic and smoothness everywhere: then they share the mask map too.</summary>
    public static bool SameMask(Look a, Look b)
    {
        Map x = Maps[(int)a], y = Maps[(int)b];
        for (int i = 0; i < x.Surface.Length; i++) if (x.Surface[i].Z != y.Surface[i].Z || x.Surface[i].W != y.Surface[i].W) return false;
        return true;
    }

    // ------------------------------------------------------------------ helpers

    public static float Linear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
    public static float Srgb(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f;
    static float Lerp(float a, float b, float t) => a + (b - a) * t;
    static int Mod(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

    public static float Smooth01(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / MathF.Max(1e-6f, b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    static float Hash(int x, int y, int seed)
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
    static float Noise(float x, float y, int px, int py, int seed)
    {
        px = Math.Max(1, px); py = Math.Max(1, py);
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float a = Hash(Mod(xi, px), Mod(yi, py), seed), b = Hash(Mod(xi + 1, px), Mod(yi, py), seed);
        float c = Hash(Mod(xi, px), Mod(yi + 1, py), seed), d = Hash(Mod(xi + 1, px), Mod(yi + 1, py), seed);
        return Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fy);
    }
}
