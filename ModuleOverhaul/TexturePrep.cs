using System;

namespace ModuleOverhaul
{
    /// <summary>
    /// Baked maps made ready for the GPU on a worker thread: a full mip chain, block-compressed (BC3 / DXT5, what Unity's own
    /// Compress made of them). The main thread then only copies the bytes into a texture, which takes about a millisecond,
    /// where building mips and compressing there took up to a second per model.
    /// </summary>
    internal static class TexturePrep
    {
        /// <summary>Mip levels of a square texture down to 1 x 1.</summary>
        internal static int Mips(int size)
        {
            int n = 1;
            while (size > 1) { size >>= 1; n++; }
            return n;
        }

        /// <summary>RGBA32 (row 0 at the bottom, as Unity stores it) to a BC3 mip chain, the layout Texture2D's raw data wants.</summary>
        internal static byte[] Bc3Chain(byte[] rgba, int size)
        {
            int total = 0;
            for (int s = size; ; s = Math.Max(1, s >> 1)) { total += Blocks(s) * Blocks(s) * 16; if (s == 1) break; }
            var o = new byte[total];
            int at = 0;
            byte[] level = rgba;
            int ls = size;
            while (true)
            {
                at = Encode(level, ls, o, at);
                if (ls == 1) break;
                level = Down(level, ls);
                ls = Math.Max(1, ls >> 1);
            }
            return o;
        }

        private static int Blocks(int s) => (s + 3) / 4;

        /// <summary>Half size by a 2 x 2 box filter.</summary>
        private static byte[] Down(byte[] src, int s)
        {
            int d = Math.Max(1, s >> 1);
            var o = new byte[d * d * 4];
            for (int y = 0; y < d; y++)
            for (int x = 0; x < d; x++)
            {
                int x0 = Math.Min(s - 1, 2 * x), x1 = Math.Min(s - 1, 2 * x + 1), y0 = Math.Min(s - 1, 2 * y), y1 = Math.Min(s - 1, 2 * y + 1);
                int a = (y0 * s + x0) * 4, b = (y0 * s + x1) * 4, c = (y1 * s + x0) * 4, e = (y1 * s + x1) * 4, t = (y * d + x) * 4;
                for (int k = 0; k < 4; k++) o[t + k] = (byte)((src[a + k] + src[b + k] + src[c + k] + src[e + k] + 2) >> 2);
            }
            return o;
        }

        private static int Encode(byte[] px, int s, byte[] o, int at)
        {
            int bs = Blocks(s);
            var blk = new byte[64];
            for (int by = 0; by < bs; by++)
            for (int bx = 0; bx < bs; bx++)
            {
                for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    int x = Math.Min(s - 1, bx * 4 + i), y = Math.Min(s - 1, by * 4 + j);
                    Buffer.BlockCopy(px, (y * s + x) * 4, blk, (j * 4 + i) * 4, 4);
                }
                EncodeAlpha(blk, o, at);
                EncodeColour(blk, o, at + 8);
                at += 16;
            }
            return at;
        }

        private static void EncodeAlpha(byte[] b, byte[] o, int at)
        {
            int lo = 255, hi = 0;
            for (int p = 0; p < 16; p++) { int a = b[p * 4 + 3]; if (a < lo) lo = a; if (a > hi) hi = a; }
            int inset = (hi - lo) / 34;
            lo = Math.Min(255, lo + inset); hi = Math.Max(0, hi - inset);
            if (hi < lo) hi = lo;
            o[at] = (byte)hi; o[at + 1] = (byte)lo;
            Span<int> pal = stackalloc int[8];
            pal[0] = hi; pal[1] = lo;
            if (hi > lo) for (int i = 2; i < 8; i++) pal[i] = ((8 - i) * hi + (i - 1) * lo) / 7;
            else for (int i = 2; i < 8; i++) pal[i] = hi;
            ulong bits = 0;
            for (int p = 0; p < 16; p++)
            {
                int a = b[p * 4 + 3], best = 0, bd = int.MaxValue;
                for (int i = 0; i < 8; i++) { int dd = Math.Abs(pal[i] - a); if (dd < bd) { bd = dd; best = i; } }
                bits |= (ulong)best << (3 * p);
            }
            for (int k = 0; k < 6; k++) o[at + 2 + k] = (byte)(bits >> (8 * k));
        }

        private static void EncodeColour(byte[] b, byte[] o, int at)
        {
            int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0;
            for (int p = 0; p < 16; p++)
            {
                int r = b[p * 4], g = b[p * 4 + 1], bl = b[p * 4 + 2];
                if (r < r0) r0 = r; if (g < g0) g0 = g; if (bl < b0) b0 = bl;
                if (r > r1) r1 = r; if (g > g1) g1 = g; if (bl > b1) b1 = bl;
            }
            // Inset the box a little: the end points fit the block better than its extremes (van Waveren's real-time DXT).
            int ir = (r1 - r0) >> 4, ig = (g1 - g0) >> 4, ib = (b1 - b0) >> 4;
            r0 += ir; g0 += ig; b0 += ib; r1 -= ir; g1 -= ig; b1 -= ib;
            int c0 = To565(r1, g1, b1), c1 = To565(r0, g0, b0);
            if (c0 < c1) (c0, c1) = (c1, c0);
            o[at] = (byte)c0; o[at + 1] = (byte)(c0 >> 8); o[at + 2] = (byte)c1; o[at + 3] = (byte)(c1 >> 8);
            Span<int> pr = stackalloc int[4]; Span<int> pg = stackalloc int[4]; Span<int> pb = stackalloc int[4];
            From565(c0, out pr[0], out pg[0], out pb[0]);
            From565(c1, out pr[1], out pg[1], out pb[1]);
            pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
            pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
            uint bits = 0;
            if (c0 != c1)
                for (int p = 0; p < 16; p++)
                {
                    int r = b[p * 4], g = b[p * 4 + 1], bl = b[p * 4 + 2], best = 0, bd = int.MaxValue;
                    for (int i = 0; i < 4; i++)
                    {
                        int dr = pr[i] - r, dg = pg[i] - g, db = pb[i] - bl, dd = dr * dr + dg * dg + db * db;
                        if (dd < bd) { bd = dd; best = i; }
                    }
                    bits |= (uint)best << (2 * p);
                }
            o[at + 4] = (byte)bits; o[at + 5] = (byte)(bits >> 8); o[at + 6] = (byte)(bits >> 16); o[at + 7] = (byte)(bits >> 24);
        }

        private static int To565(int r, int g, int b) => ((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3);

        private static void From565(int c, out int r, out int g, out int b)
        {
            r = (c >> 11) & 31; g = (c >> 5) & 63; b = c & 31;
            r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
        }
    }
}
