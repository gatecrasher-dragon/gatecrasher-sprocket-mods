using System;
using System.Numerics;

namespace TrackExpansion.Models
{
    /// <summary>
    /// The one rubber finish every Track Expansion part uses (user, 2026-12-19: "our rubber color", so road wheels,
    /// return rollers, idlers and track pads from different sets mix without clashing). Taken from the M26 reference
    /// photos (design\reference\m26\04, 05, 11, 12): aged charcoal rubber with a faint cool cast, dead matt, fine
    /// grain, a few hairline weathering cracks running round the tyre, the tread a touch lighter and smoother where
    /// it is worn by the track. Never painted. Change it here only: every part reads these values.
    /// </summary>
    internal static class Rubber
    {
        /// <summary>Base colour, sRGB 0..1: #141518 (darkened twice, 2026-12-19/20, against the vanilla wheels in game).</summary>
        internal static readonly Vector3 Colour = new(0x14 / 255f, 0x15 / 255f, 0x18 / 255f);
        /// <summary>The worn running face (tread and its shoulders): #1A1B1F, a little lighter.</summary>
        internal static readonly Vector3 TreadColour = new(0x1A / 255f, 0x1B / 255f, 0x1F / 255f);
        internal const float Smoothness = 0.26f, TreadSmoothness = 0.34f, Metallic = 0f;
        /// <summary>Colour mottle (fraction of the value, either way) and smoothness spread.</summary>
        internal const float Mottle = 0.06f, SmoothSpread = 0.04f;
        /// <summary>Grain: feature size and normal strength. Cracks: hairlines running round the tyre.</summary>
        internal const float GrainSize = 0.0008f, GrainStrength = 0.05f, CrackSpacing = 0.011f, CrackStrength = 1.2f;
        /// <summary>The tile the maps repeat over, metres (seamless).</summary>
        internal const float TileMetres = 0.20f;
        /// <summary>DPM for rubber: no grime channel use, no wear to bare steel, never painted.</summary>
        internal const float WearOrder = 0f, PaintMask = 0f;

        /// <summary>
        /// One seamless tile of the rubber maps, size x size texels over TileMetres. U runs round the tyre (the
        /// cracks follow it), V across. Colour in sRGB; surface = (normal x, normal y, metallic, smoothness).
        /// tread selects the running-face values.
        /// </summary>
        internal static (Vector3[] colour, Vector4[] surface) Tile(int size, bool tread = false, int seed = 7)
        {
            var colour = new Vector3[size * size];
            var surface = new Vector4[size * size];
            var height = new float[size * size];
            float texel = TileMetres / size;
            int grain = Math.Max(2, (int)Math.Round(TileMetres / GrainSize / 2));      // grain cells across the tile
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size, v = (float)y / size;
                    float h = 0.6f * Noise(u, v, grain, seed) + 0.4f * Noise(u, v, grain * 2, seed + 1);
                    // Hairline cracks: thin dark grooves along U, short and broken, wavering a little.
                    if (!tread)
                    {
                        float lines = TileMetres / CrackSpacing;
                        float vv = v * lines + 0.35f * (Noise(u, v, 6, seed + 2) - 0.5f);
                        float d = MathF.Abs(vv - MathF.Round(vv));                          // 0 on a crack line
                        float on = Noise(u, MathF.Round(vv) / lines, 9, seed + 3);           // breaks along the line
                        if (on > 0.55f) h -= CrackStrength * MathF.Max(0f, 1f - d * lines * TileMetres / (2.5f * texel)) * (on - 0.55f) / 0.45f;
                    }
                    height[y * size + x] = h;
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float hx = height[y * size + (x + 1) % size] - height[y * size + (x - 1 + size) % size];
                    float hy = height[((y + 1) % size) * size + x] - height[((y - 1 + size) % size) * size + x];
                    var n = Vector3.Normalize(new Vector3(-hx * GrainStrength * 4f, -hy * GrainStrength * 4f, 1f));
                    float u = (float)x / size, v = (float)y / size;
                    float m = Noise(u, v, 5, seed + 4) - 0.5f;
                    var c = (tread ? TreadColour : Colour) * (1f + 2f * Mottle * m);
                    float sm = (tread ? TreadSmoothness : Smoothness) + 2f * SmoothSpread * (Noise(u, v, 11, seed + 5) - 0.5f);
                    colour[y * size + x] = c;
                    surface[y * size + x] = new Vector4(n.X, n.Y, Metallic, sm);
                }
            return (colour, surface);
        }


        /// <summary>
        /// The rubber at one point, for the bake: uv in metres (u round the tyre, v across). sRGB colour, smoothness,
        /// and height in bake units (1 = 0.12 mm): fine grain everywhere, hairline cracks on the sides only.
        /// </summary>
        internal static (Vector3 Colour, float Smooth, float Height) Sample(Vector2 uv, bool tread, int seed = 7)
        {
            float u = uv.X / TileMetres, v = uv.Y / TileMetres;
            u -= MathF.Floor(u); v -= MathF.Floor(v);
            int grain = Math.Max(2, (int)Math.Round(TileMetres / GrainSize / 2));
            float h = 4f * (0.6f * Noise(u, v, grain, seed) + 0.4f * Noise(u, v, grain * 2, seed + 1) - 0.5f);
            if (!tread)
            {
                float lines = TileMetres / CrackSpacing;
                float vv = v * lines + 0.35f * (Noise(u, v, 6, seed + 2) - 0.5f);
                float d = MathF.Abs(vv - MathF.Round(vv)) * TileMetres / lines;              // metres from the line
                float on = Noise(u, MathF.Round(vv) / lines, 9, seed + 3);
                if (on > 0.55f) h -= 12f * CrackStrength * MathF.Max(0f, 1f - d / 0.0006f) * (on - 0.55f) / 0.45f;
            }
            float m = Noise(u, v, 5, seed + 4) - 0.5f;
            var c = (tread ? TreadColour : Colour) * (1f + 2f * Mottle * m);
            float sm = (tread ? TreadSmoothness : Smoothness) + 2f * SmoothSpread * (Noise(u, v, 11, seed + 5) - 0.5f);
            return (c, sm, h);
        }
        /// <summary>Tileable value noise in 0..1: period 1 in u and v, `cells` cells across.</summary>
        internal static float Noise(float u, float v, int cells, int seed)
        {
            float fx = u * cells, fy = v * cells;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            float H(int i, int j)
            {
                i = ((i % cells) + cells) % cells; j = ((j % cells) + cells) % cells;
                uint k = (uint)(i * 73856093) ^ (uint)(j * 19349663) ^ (uint)(seed * 83492791);
                k ^= k >> 13; k *= 0x5bd1e995; k ^= k >> 15;
                return (k & 0xFFFFFF) / (float)0xFFFFFF;
            }
            float a = H(x0, y0), b = H(x0 + 1, y0), c = H(x0, y0 + 1), d = H(x0 + 1, y0 + 1);
            return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        }
    }
}
