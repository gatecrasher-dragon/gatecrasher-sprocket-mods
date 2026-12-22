using System;
using System.Collections.Generic;

namespace Prerender
{
    /// <summary>
    /// The one texture set every round, case and replay piece shares (the bag charge keeps its own cloth).
    /// One solid-colour strip per surface, stacked down a square sheet: colour, relief, metal and smoothness.
    /// A strip repeats along the sheet's width (a part's length runs that way, any distance) and closes on
    /// itself over its own height (which wraps once round a part). There are three recipes only: enamel paint,
    /// machined metal and drawn brass; every strip of a recipe has the same relief and differs in colour,
    /// metal and gloss.
    /// </summary>
    public static class AmmoAtlas
    {
        public enum Recipe { Paint, Machined, Drawn, Matt }

        /// <summary>Every surface: palette slot, colour, recipe, metalness, smoothness.</summary>
        public static readonly (string Slot, string Hex, Recipe Recipe, double Metal, double Smooth)[] Strips =
        {
            // Paints, kept to one family: mid-dark, low in saturation.
            ("ap", "40423a", Recipe.Paint, 0.0, 0.46),          // AP family body: olive drab grey
            ("cap", "4a4f52", Recipe.Paint, 0.0, 0.46),         // caps, windscreens, APCR cone: steel grey
            ("he", "62592c", Recipe.Paint, 0.0, 0.46),          // HE body: olive
            ("heat", "2a4a49", Recipe.Paint, 0.0, 0.46),        // HEAT and HEAT-FS body: teal
            ("blue", "4e686d", Recipe.Paint, 0.0, 0.46),        // APCR body, APDS pot, APFSDS sabot and fins: faded blue
            ("gold", "8c7d48", Recipe.Paint, 0.0, 0.5),         // HEAT-FS fin structure: dull gold
            ("filler", "b68d32", Recipe.Paint, 0.0, 0.46),      // stripe: filler behind armour piercing
            ("he-stripe", "a0331f", Recipe.Paint, 0.0, 0.46),   // stripe on HE
            ("heat-stripe", "94a1a1", Recipe.Paint, 0.0, 0.46), // stripe on HEAT
            ("white", "c4c2b8", Recipe.Paint, 0.0, 0.46),       // band on the APDS sheath: dull white
            ("black", "1c1c1e", Recipe.Matt, 0.0, 0.3),         // obturators: the mod's charcoal
            ("tracer", "84301f", Recipe.Matt, 0.0, 0.22),       // tracer compound
            // Bare metals.
            ("rod", "7f8386", Recipe.Machined, 1.0, 0.52),      // APFSDS rod, APDS core
            ("fuze", "a9aeb2", Recipe.Machined, 1.0, 0.5),      // fuzes
            ("plug", "878c91", Recipe.Machined, 1.0, 0.44),     // base plugs, primers
            ("armour", "4b4d4f", Recipe.Machined, 0.9, 0.36),   // fragments and torn steel
            ("band", "96643a", Recipe.Machined, 1.0, 0.5),      // driving bands: copper
            ("brass", "b08e4a", Recipe.Drawn, 1.0, 0.6),        // cartridge cases
            ("stub", "a3a8a4", Recipe.Machined, 0.6, 0.4),      // the steel stub of a combustible case
        };

        /// <summary>Added to the smoothness of every paint and metal strip (the matt ones keep theirs).</summary>
        public const double GlossLift = 0.08;

        public const int Size = 2048, StripH = 80, Gutter = 8, Pitch = StripH + 2 * Gutter;
        /// <summary>Texels per calibre along a part.</summary>
        public const double Ppc = 128;

        private static readonly Dictionary<string, int> index = new();
        static AmmoAtlas() { for (int i = 0; i < Strips.Length; i++) index[Strips[i].Slot] = i; }

        public static bool Has(string slot) => slot != null && index.ContainsKey(slot);

        /// <summary>First row of a slot's strip (its StripH rows wrap once round a part).</summary>
        public static int Row(string slot) => (index.TryGetValue(slot ?? "", out int i) ? i : 0) * Pitch + Gutter;

        public static V[] Colour; public static float[] Height, Metal, Smooth;

        // Value noise that repeats every px by py lattice cells.
        private static double PNoise(double x, double y, int px, int py, int s)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double fx = x - xi, fy = y - yi;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            int M(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }
            double a = Tex.Hash(M(xi, px), M(yi, py), s), b = Tex.Hash(M(xi + 1, px), M(yi, py), s);
            double c = Tex.Hash(M(xi, px), M(yi + 1, py), s), d = Tex.Hash(M(xi + 1, px), M(yi + 1, py), s);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        /// <summary>One recipe's pattern over a strip (Size by StripH - 1, the wrap period): relief, shade, gloss change.</summary>
        private static (float[] H, float[] Shade, float[] Gloss) Pattern(Recipe r)
        {
            int w = Size, p = StripH - 1;
            var h = new float[w * p]; var shade = new float[w * p]; var gloss = new float[w * p];
            for (int y = 0; y < p; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    double u = (double)x / w, v = (double)y / p, hh = 0, sh = 1, gl = 0;
                    switch (r)
                    {
                        case Recipe.Paint:
                            // Enamel: faint orange peel, and broad, barely visible changes in gloss.
                            hh = (PNoise(u * 512, v * 24, 512, 24, 913) - 0.5) * 0.16 + (PNoise(u * 1024, v * 48, 1024, 48, 77) - 0.5) * 0.08;
                            gl = (PNoise(u * 32, v * 3, 32, 3, 41) - 0.5) * 0.08;
                            sh = 1 + (PNoise(u * 16, v * 2, 16, 2, 5) - 0.5) * 0.03;
                            break;
                        case Recipe.Matt:
                            hh = (PNoise(u * 1024, v * 48, 1024, 48, 311) - 0.5) * 0.3;
                            break;
                        case Recipe.Machined:
                            // Turned on a lathe: fine lines round the part (the same all the way round), a little grain.
                            hh = 0.2 * Math.Sin(x * Math.PI * 2 / 4.0 + PNoise(u * 128, 0, 128, 1, 517) * 5.0) + (PNoise(u * 1024, v * 48, 1024, 48, 913) - 0.5) * 0.1;
                            gl = (PNoise(u * 256, 0, 256, 1, 19) - 0.5) * 0.06;
                            sh = 1 + (PNoise(u * 256, 0, 256, 1, 23) - 0.5) * 0.03;
                            break;
                        case Recipe.Drawn:
                            // Drawn brass: faint lines along the case from the die, and a soft tarnish that barely shifts the gloss.
                            hh = 0.14 * (PNoise(u * 8, v * p, 8, p, 71) - 0.5) * 2 + (PNoise(u * 1024, v * 48, 1024, 48, 913) - 0.5) * 0.05;
                            gl = (PNoise(u * 24, v * 4, 24, 4, 29) - 0.5) * 0.14 + (PNoise(u * 8, v * p, 8, p, 73) - 0.5) * 0.05;
                            sh = 1 + (PNoise(u * 24, v * 4, 24, 4, 29) - 0.5) * 0.07;
                            break;
                    }
                    h[i] = (float)hh; shade[i] = (float)sh; gloss[i] = (float)gl;
                }
            if (r == Recipe.Paint) Scratches(h, gloss, w, p, 46, 0.35f, -0.10f, 9);     // light handling marks: they dull the gloss
            if (r == Recipe.Machined) Scratches(h, gloss, w, p, 24, 0.09f, -0.03f, 4);  // bare metal: fine and faint
            if (r == Recipe.Drawn) Scratches(h, gloss, w, p, 30, 0.09f, -0.04f, 6);
            return (h, shade, gloss);
        }

        /// <summary>Scratches are this many times finer (shorter, and more of them) and at this share of their full strength.</summary>
        public const double ScratchScale = 2.5; public const float ScratchOpacity = 0.25f;

        /// <summary>Short random scratches, wrapped both ways.</summary>
        private static void Scratches(float[] h, float[] gloss, int w, int p, int count, float depth, float dull, int seed)
        {
            count = (int)(count * ScratchScale); depth *= ScratchOpacity; dull *= ScratchOpacity;
            for (int n = 0; n < count; n++)
            {
                double x = Tex.Hash(n, seed, 1) * w, y = Tex.Hash(n, seed, 2) * p, a = (Tex.Hash(n, seed, 3) - 0.5) * 1.2;
                int len = (int)((30 + Tex.Hash(n, seed, 4) * 150) / ScratchScale);
                double dx = Math.Cos(a), dy = Math.Sin(a) * 0.5;
                for (int s = 0; s < len; s++)
                {
                    double fade = Math.Sin(Math.PI * s / len);
                    int xi = (((int)Math.Round(x + dx * s)) % w + w) % w, yi = (((int)Math.Round(y + dy * s)) % p + p) % p;
                    h[yi * w + xi] -= depth * (float)fade; gloss[yi * w + xi] += dull * (float)fade;
                }
            }
        }

        /// <summary>Paints the sheet (once).</summary>
        public static void Build()
        {
            if (Colour != null) return;
            var colour = new V[Size * Size]; var height = new float[Size * Size]; var metal = new float[Size * Size]; var smooth = new float[Size * Size];
            for (int i = 0; i < colour.Length; i++) { colour[i] = new V(0.3, 0.3, 0.3); smooth[i] = 0.4f; }
            var patterns = new Dictionary<Recipe, (float[] H, float[] Shade, float[] Gloss)>();
            int p = StripH - 1;
            for (int s = 0; s < Strips.Length; s++)
            {
                var (_, hex, recipe, m, sm) = Strips[s];
                if (!patterns.TryGetValue(recipe, out var pat)) patterns[recipe] = pat = Pattern(recipe);
                V c = V.Hex(hex);
                for (int row = 0; row < Pitch; row++)
                {
                    int y = s * Pitch + row;
                    if (y >= Size) break;
                    int py = (((row - Gutter) % p) + p) % p; // the gutters carry the strip on round its wrap
                    for (int x = 0; x < Size; x++)
                    {
                        int i = y * Size + x, j = py * Size + x;
                        colour[i] = c * pat.Shade[j];
                        height[i] = pat.H[j];
                        metal[i] = (float)m;
                        smooth[i] = (float)Math.Clamp(sm + (recipe == Recipe.Matt ? 0.0 : GlossLift) + pat.Gloss[j], 0.02, 0.95);
                    }
                }
            }
            Height = height; Metal = metal; Smooth = smooth; Colour = colour;
        }

        /// <summary>Tangent-space normal from the relief (x along the row, y down the rows, z out); wraps along the row.</summary>
        public static V NormalAt(int x, int y, double strength = 0.5)
        {
            float H(int xx, int yy) => Height[Math.Clamp(yy, 0, Size - 1) * Size + ((xx % Size) + Size) % Size];
            double dx = (H(x + 1, y) - H(x - 1, y)) * 0.5 * strength, dy = (H(x, y + 1) - H(x, y - 1)) * 0.5 * strength;
            return new V(-dx, -dy, 1).N;
        }
    }
}
