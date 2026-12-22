using System;

namespace AmmoOverhaul
{
    /// <summary>
    /// Surface relief for materials whose texture shows through paint: a tiling height field in metres, turned into a
    /// tangent-space normal map that replaces the plate's own. Pure C# (no Unity), so Prerender previews the same maps.
    /// Every feature uses a whole number of cells per tile, so the map tiles without seams.
    /// Cast (design\reference\cast-armour.jpg): broad soft undulations over the whole face, a fine sandy grain from
    /// the mould, and a few small pits.
    /// Grit: the anti-radiation lining (design\reference\antiradiation-lining.jpg): sagging waves, soft blotches and dents
    /// from the moulding, under a sandpaper grain with coarse grains standing proud.
    /// </summary>
    internal static class SurfaceRelief
    {
        internal enum Kind { Cast, Grit }

        /// <summary>Texels per side for each kind.</summary>
        internal static int Size(Kind k) => k == Kind.Grit ? 2048 : 1024;

        /// <summary>The height field, n x n texels over a tile tileMetres wide, in metres.</summary>
        internal static float[] Height(Kind kind, int n, float tileMetres)
        {
            var h = new float[n * n];
            if (kind == Kind.Cast)
            {
                Add(h, n, tileMetres, 0.33f, 0.012f, 11, 2);      // broad soft undulations
                Add(h, n, tileMetres, 0.10f, 0.003f, 23, 2);      // smaller swells
                Add(h, n, tileMetres, 0.012f, 0.0004f, 37, 2);    // orange peel
                Add(h, n, tileMetres, 0.0035f, 0.00015f, 41, 1);   // sandy grain of the mould
                Pits(h, n, tileMetres, 25f, 0.0015f, 0.0035f, 0.0008f, 53);       // a few small pits
            }
            else
            {
                Add(h, n, tileMetres, 0.35f, 0.010f, 61, 2);      // sagging waves of the moulding
                Add(h, n, tileMetres, 0.08f, 0.004f, 67, 2);      // soft blotches and dents
                Add(h, n, tileMetres, 0.0016f, 0.00035f, 71, 2);   // grit
                Pits(h, n, tileMetres, 90f, 0.008f, 0.02f, 0.0015f, 79);          // shallow dents
                Pits(h, n, tileMetres, 4000f, 0.0008f, 0.0016f, -0.0004f, 83);   // coarse grains standing proud
            }
            return h;
        }

        /// <summary>Tangent-space normals (x, y; z is implied) from a height field: central differences, wrapping.</summary>
        internal static void Normals(float[] h, int n, float tileMetres, float strength, float[] nx, float[] ny)
        {
            float texel = tileMetres / n;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int xl = (x + n - 1) % n, xr = (x + 1) % n, yd = (y + n - 1) % n, yu = (y + 1) % n;
                    float dx = (h[y * n + xr] - h[y * n + xl]) / (2f * texel) * strength;
                    float dy = (h[yu * n + x] - h[yd * n + x]) / (2f * texel) * strength;
                    float l = MathF.Sqrt(dx * dx + dy * dy + 1f);
                    nx[y * n + x] = -dx / l;
                    ny[y * n + x] = -dy / l;
                }
        }

        /// <summary>Wrapping value noise, octaves doubling, cells of about featureMetres, amplitude in metres.</summary>
        private static void Add(float[] h, int n, float tile, float featureMetres, float amp, int seed, int octaves)
        {
            int cells = Math.Max(1, (int)MathF.Round(tile / featureMetres));
            float a = amp;
            for (int o = 0; o < octaves; o++, cells *= 2, a *= 0.45f)
            {
                if (cells > n / 2) break;
                var lat = new float[cells * cells];
                var rng = new Random(seed * 7919 + o);
                for (int i = 0; i < lat.Length; i++) lat[i] = (float)rng.NextDouble() * 2f - 1f;
                for (int y = 0; y < n; y++)
                {
                    float fy = (float)y / n * cells;
                    int y0 = (int)fy; float ty = S(fy - y0); int y1 = (y0 + 1) % cells;
                    for (int x = 0; x < n; x++)
                    {
                        float fx = (float)x / n * cells;
                        int x0 = (int)fx; float tx = S(fx - x0); int x1 = (x0 + 1) % cells;
                        float v0 = lat[y0 * cells + x0] + (lat[y0 * cells + x1] - lat[y0 * cells + x0]) * tx;
                        float v1 = lat[y1 * cells + x0] + (lat[y1 * cells + x1] - lat[y1 * cells + x0]) * tx;
                        h[y * n + x] += (v0 + (v1 - v0) * ty) * a;
                    }
                }
            }
        }

        private static float S(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        /// <summary>Round dents (depth &gt; 0) or bumps (depth &lt; 0), per square metre, radius between rMin and rMax.</summary>
        private static void Pits(float[] h, int n, float tile, float perM2, float rMin, float rMax, float depth, int seed)
        {
            var rng = new Random(seed);
            int count = (int)(perM2 * tile * tile);
            float texel = tile / n;
            for (int i = 0; i < count; i++)
            {
                float cx = (float)rng.NextDouble() * n, cy = (float)rng.NextDouble() * n;
                float r = (rMin + (rMax - rMin) * (float)rng.NextDouble()) / texel;
                float d = depth * (0.5f + (float)rng.NextDouble());
                int span = (int)MathF.Ceiling(r);
                for (int oy = -span; oy <= span; oy++)
                    for (int ox = -span; ox <= span; ox++)
                    {
                        float q = ((ox + 0.5f - (cx % 1f)) * (ox + 0.5f - (cx % 1f)) + (oy + 0.5f - (cy % 1f)) * (oy + 0.5f - (cy % 1f))) / (r * r);
                        if (q >= 1f) continue;
                        int x = (((int)cx + ox) % n + n) % n, y = (((int)cy + oy) % n + n) % n;
                        float bowl = (1f - q); bowl *= bowl;
                        h[y * n + x] -= d * bowl;
                    }
            }
        }
    }
}
