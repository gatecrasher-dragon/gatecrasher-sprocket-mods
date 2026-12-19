using System;

namespace BattleOverhaul
{
    /// <summary>
    /// Farm parcels for the Farmland minibiome: long strips (the long side along world x, so the ploughed set's furrows,
    /// tiled straight, run down each field), staggered so their ends do not line up, with soft wobbly borders. Each parcel
    /// is ploughed, stubble or green ley, and a parcel only counts as field where the minibiome's Farm share is high
    /// enough for it (whole parcels drop out at the region edges). Some long borders carry a hedgerow.
    /// </summary>
    internal static class Farmland
    {
        public enum Kind { None, Ploughed, Stubble, Ley }

        private const float Width = 48f, Length = 210f, Margin = 2.5f;
        private static int seed;

        internal static MapGen Gen;
        public static void Setup(int s, MapGen gen) { seed = s * 7919 + 17; Gen = gen; }

        private static float Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791) ^ (uint)seed;
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        /// <summary>The parcel at a point: its kind (None off farmland), how far inside its border the point is, and whether
        /// the nearest long border is a hedgerow.</summary>
        public static Kind At(MapGen gen, float x, float z, Mix mb, out float inside, out bool hedge)
        {
            inside = 0f; hedge = false;
            if (mb.Farm <= 0.02f) return Kind.None;
            // Wobbly borders: a few metres of warp keeps the grid from reading as a grid.
            float wx = x + (gen.Noise(x, z, 90f, 71.3f) - 0.5f) * 14f, wz = z + (gen.Noise(x, z, 90f, 37.9f) - 0.5f) * 10f;
            int col = (int)Math.Floor(wz / Width);
            float fz = wz / Width - col;
            float stagger = Hash(col, 0, 3) * Length;
            int row = (int)Math.Floor((wx + stagger) / Length);
            float fx = (wx + stagger) / Length - row;
            float r = Hash(col, row, 1);
            // A parcel is field where the Farm share at the point beats its own threshold: whole parcels in or out.
            if (mb.Farm < 0.25f + 0.6f * Hash(col, row, 7)) return Kind.None;
            float dz = Math.Min(fz, 1f - fz) * Width, dx = Math.Min(fx, 1f - fx) * Length;
            inside = Math.Min(dz, dx);
            hedge = dz < dx && Hash(fz < 0.5f ? col : col + 1, 0, 11) < 0.3f;
            return r < 0.38f ? Kind.Ploughed : r < 0.7f ? Kind.Stubble : Kind.Ley;
        }

        /// <summary>How fully the parcel's own surface shows at a point (0 on the grass margin, 1 a few metres in).</summary>
        public static float Cover(float inside) => Mix.Smooth(Margin * 0.6f, Margin + 1.5f, inside);
    }
}
