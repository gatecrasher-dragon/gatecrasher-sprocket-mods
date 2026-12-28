using System;

namespace AmmoOverhaul
{
    /// <summary>
    /// Surface relief for materials whose texture shows through paint: a tiling height field in metres, turned into a
    /// tangent-space normal map that replaces the plate's own. Pure C# (no Unity), so Prerender previews the same maps.
    /// Every feature uses a whole number of cells per tile, so the map tiles without seams.
    /// Cast (design\reference\cast-armour.jpg): soft mottling a few cm across, a fine sandy grain from
    /// the mould, and a few small pits.
    /// Grit: the anti-radiation lining, knurled (user, 2026-12-22): a regular diamond knurl of rounded pyramids on two
    /// crossing 45 degree line sets, about 7 mm pitch.
    /// Both use gradient noise (smooth slopes, no square value-noise cells) at 2048 texels, so neither shows pixels
    /// next to RHA (user: cast too low quality).
    /// </summary>
    internal static class SurfaceRelief
    {
        internal enum Kind { Cast, Grit }

        /// <summary>Texels per side for each kind.</summary>
        internal static int Size(Kind k) => 2048;

        /// <summary>The height field, n x n texels over a tile tileMetres wide, in metres.</summary>
        internal static float[] Height(Kind kind, int n, float tileMetres)
        {
            var h = new float[n * n];
            if (kind == Kind.Cast)
            {
                // No swells wider than a few cm: plate meshes give each triangle its own uv patch, so broad relief changes
                // its slope at every triangle edge and the facets show (user screenshot, 2026-12-22). Only fine detail.
                Add(h, n, tileMetres, 0.040f, 0.0005f, 23, 1);     // soft mottling of the casting skin
                Add(h, n, tileMetres, 0.014f, 0.00018f, 37, 2);   // orange peel: soft, no glitter
                Add(h, n, tileMetres, 0.005f, 0.00004f, 41, 1);    // sandy grain of the mould: soft, a few texels wide
                Pits(h, n, tileMetres, 25f, 0.0015f, 0.0035f, 0.0008f, 53);       // a few small pits
            }
            else
            {
                Knurl(h, n, tileMetres, 0.007f, 0.0011f);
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

        /// <summary>Wrapping gradient noise, octaves doubling, cells of about featureMetres, amplitude in metres. Gradient
        /// (not value) noise: its slopes are smooth across cell edges, so the normal map shows no square cells.</summary>
        private static void Add(float[] h, int n, float tile, float featureMetres, float amp, int seed, int octaves)
        {
            int cells = Math.Max(1, (int)MathF.Round(tile / featureMetres));
            float a = amp;
            for (int o = 0; o < octaves; o++, cells *= 2, a *= 0.45f)
            {
                if (cells > n / 3) break;
                var gx = new float[cells * cells]; var gy = new float[cells * cells];
                var rng = new Random(seed * 7919 + o);
                for (int i = 0; i < gx.Length; i++) { double t = rng.NextDouble() * Math.PI * 2; gx[i] = (float)Math.Cos(t); gy[i] = (float)Math.Sin(t); }
                float k = a * 2f;   // gradient noise peaks near 0.5: scale to the amplitude
                System.Threading.Tasks.Parallel.For(0, n, y =>
                {
                    float fy = (float)y / n * cells;
                    int y0 = (int)fy; float dy = fy - y0, ty = S(dy); int y1 = (y0 + 1) % cells;
                    for (int x = 0; x < n; x++)
                    {
                        float fx = (float)x / n * cells;
                        int x0 = (int)fx; float dx = fx - x0, tx = S(dx); int x1 = (x0 + 1) % cells;
                        float D(int cx, int cy, float ox, float oy) => gx[cy * cells + cx] * ox + gy[cy * cells + cx] * oy;
                        float v00 = D(x0, y0, dx, dy), v10 = D(x1, y0, dx - 1f, dy), v01 = D(x0, y1, dx, dy - 1f), v11 = D(x1, y1, dx - 1f, dy - 1f);
                        float v0 = v00 + (v10 - v00) * tx, v1 = v01 + (v11 - v01) * tx;
                        h[y * n + x] += (v0 + (v1 - v0) * ty) * k;
                    }
                });
            }
        }

        /// <summary>A diamond knurl: rounded pyramids between two sets of grooves at +-45 degrees, about `pitch` apart
        /// (a whole number of rows per tile, so it tiles), standing `depth` above the groove bottoms.</summary>
        private static void Knurl(float[] h, int n, float tile, float pitch, float depth)
        {
            int k = Math.Max(1, (int)MathF.Round(tile / (pitch * MathF.Sqrt(2f))));   // rows across one tile edge
            System.Threading.Tasks.Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (float)(x + y) * k / n, v = (float)(x - y) * k / n;
                    float su = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * u), sv = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * v);
                    h[y * n + x] += depth * MathF.Pow(su * sv, 0.6f);
                }
            });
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
