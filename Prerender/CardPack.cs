using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Prerender.Cards
{
    // Offline packer for the meadow grass and flower cards (not compiled into any mod). It cuts every blade, seed head
    // and flower out of the CC0 scans (BattleOverhaul\AssetSource\Cards), stands long items upright, recolours flower
    // heads where a card needs it, and packs each card type's pieces into one atlas: <Card>_Color.png (alpha = cut-out),
    // <Card>_Normal.png and <Card>.txt (one line per piece: kind u0 v0 u1 v1 aspect).
    // Run: dotnet run -c Release -- <out folder> cardpack <AssetSource\Cards folder>
    internal static class CardPack
    {
        /// <summary>Linear-ish RGBA float image.</summary>
        internal sealed class Img
        {
            public int W, H; public float[] R, G, B, A;
            public Img(int w, int h) { W = w; H = h; R = new float[w * h]; G = new float[w * h]; B = new float[w * h]; A = new float[w * h]; }
        }

        internal static Img Load(string colour, string opacity)
        {
            using var bc = new Bitmap(colour);
            var img = new Img(bc.Width, bc.Height);
            Read(bc, (i, r, g, b, a) => { img.R[i] = r; img.G[i] = g; img.B[i] = b; img.A[i] = a; });
            if (opacity != null && File.Exists(opacity))
            {
                using var bo = new Bitmap(opacity);
                if (bo.Width == img.W && bo.Height == img.H) Read(bo, (i, r, g, b, a) => img.A[i] = r);
            }
            return img;
        }

        static void Read(Bitmap b, Action<int, float, float, float, float> set)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[d.Stride * b.Height];
            Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            b.UnlockBits(d);
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    int o = y * d.Stride + x * 4;
                    set(y * b.Width + x, buf[o + 2] / 255f, buf[o + 1] / 255f, buf[o] / 255f, buf[o + 3] / 255f);
                }
        }

        internal static void Save(Img img, string path, bool alpha)
        {
            using var b = new Bitmap(img.W, img.H, PixelFormat.Format32bppArgb);
            var d = b.LockBits(new Rectangle(0, 0, img.W, img.H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[d.Stride * img.H];
            for (int y = 0; y < img.H; y++)
                for (int x = 0; x < img.W; x++)
                {
                    int i = y * img.W + x, o = y * d.Stride + x * 4;
                    buf[o + 2] = B8(img.R[i]); buf[o + 1] = B8(img.G[i]); buf[o] = B8(img.B[i]); buf[o + 3] = alpha ? B8(img.A[i]) : (byte)255;
                }
            Marshal.Copy(buf, 0, d.Scan0, buf.Length);
            b.UnlockBits(d);
            b.Save(path, ImageFormat.Png);
        }
        static byte B8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        /// <summary>One cut-out piece: its pixels in a tight box (colour, normal, alpha), stood upright if asked.</summary>
        internal sealed class Piece { public string Kind; public Img Col, Nor; }

        /// <summary>The separate pieces of a scan: connected areas of alpha over 0.3, bigger than minPx.</summary>
        internal static List<Piece> Cut(Img col, Img nor, string kind, bool upright, int minPx)
        {
            int W = col.W, H = col.H;
            var label = new int[W * H];
            var pieces = new List<Piece>();
            var stack = new Stack<int>();
            int next = 0;
            for (int s = 0; s < W * H; s++)
            {
                if (label[s] != 0 || col.A[s] < 0.3f) continue;
                next++;
                var px = new List<int>();
                label[s] = next; stack.Push(s);
                while (stack.Count > 0)
                {
                    int p = stack.Pop(); px.Add(p);
                    int x = p % W, y = p / W;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                            int q = ny * W + nx;
                            if (label[q] != 0 || col.A[q] < 0.3f) continue;
                            label[q] = next; stack.Push(q);
                        }
                }
                if (px.Count < minPx) continue;
                pieces.Add(Extract(col, nor, label, next, px, kind, upright));
            }
            return pieces;
        }

        static Piece Extract(Img col, Img nor, int[] label, int id, List<int> px, string kind, bool upright)
        {
            int W = col.W;
            // Principal axis (for standing long pieces up).
            double mx = 0, my = 0;
            foreach (int p in px) { mx += p % W; my += p / W; }
            mx /= px.Count; my /= px.Count;
            double sxx = 0, syy = 0, sxy = 0;
            foreach (int p in px) { double dx = p % W - mx, dy = p / W - my; sxx += dx * dx; syy += dy * dy; sxy += dx * dy; }
            double ang = 0.5 * Math.Atan2(2 * sxy, sxx - syy); // axis angle from +x
            double rot = upright ? Math.PI / 2 - ang : 0;      // turn the axis to vertical
            if (upright) { while (rot > Math.PI / 2) rot -= Math.PI; while (rot < -Math.PI / 2) rot += Math.PI; }
            float c = (float)Math.Cos(rot), s = (float)Math.Sin(rot);
            // Bounding box after rotation about the centroid.
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (int p in px)
            {
                float dx = (float)(p % W - mx), dy = (float)(p / W - my);
                float rx = c * dx - s * dy, ry = s * dx + c * dy;
                x0 = Math.Min(x0, rx); y0 = Math.Min(y0, ry); x1 = Math.Max(x1, rx); y1 = Math.Max(y1, ry);
            }
            const int pad = 3;
            int w = (int)Math.Ceiling(x1 - x0) + 2 * pad, h = (int)Math.Ceiling(y1 - y0) + 2 * pad;
            var oc = new Img(w, h); var on = new Img(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // Inverse rotation back to the source.
                    float rx = x - pad + x0, ry = y - pad + y0;
                    float sx = (float)(c * rx + s * ry + mx), sy = (float)(-s * rx + c * ry + my);
                    int i = y * w + x;
                    Sample(col, label, id, sx, sy, out oc.R[i], out oc.G[i], out oc.B[i], out oc.A[i]);
                    if (nor != null) { Sample(nor, null, 0, sx, sy, out on.R[i], out on.G[i], out on.B[i], out _); RotateNormal(ref on.R[i], ref on.G[i], -rot); }
                    else { on.R[i] = 0.5f; on.G[i] = 0.5f; on.B[i] = 1f; }
                }
            Bleed(oc);
            // A piece lying with its heavy end up: flip so the base (wider half) is at the bottom of the box.
            if (upright && Weight(oc, true) > Weight(oc, false) * 1.15f) { Flip(oc); Flip(on); FlipNormalY(on); }
            return new Piece { Kind = kind, Col = oc, Nor = on };
        }

        static float Weight(Img m, bool top)
        {
            float sum = 0;
            for (int y = top ? 0 : m.H / 2; y < (top ? m.H / 2 : m.H); y++) for (int x = 0; x < m.W; x++) sum += m.A[y * m.W + x];
            return sum;
        }
        static void Flip(Img m)
        {
            for (int y = 0; y < m.H / 2; y++)
                for (int x = 0; x < m.W; x++)
                {
                    int a = y * m.W + x, b = (m.H - 1 - y) * m.W + (m.W - 1 - x);
                    (m.R[a], m.R[b]) = (m.R[b], m.R[a]); (m.G[a], m.G[b]) = (m.G[b], m.G[a]); (m.B[a], m.B[b]) = (m.B[b], m.B[a]); (m.A[a], m.A[b]) = (m.A[b], m.A[a]);
                }
            if (m.H % 2 == 1) { int y = m.H / 2; for (int x = 0; x < m.W / 2; x++) { int a = y * m.W + x, b = y * m.W + m.W - 1 - x; (m.R[a], m.R[b]) = (m.R[b], m.R[a]); (m.G[a], m.G[b]) = (m.G[b], m.G[a]); (m.B[a], m.B[b]) = (m.B[b], m.B[a]); (m.A[a], m.A[b]) = (m.A[b], m.A[a]); } }
        }
        // A 180° turn: tangent-space x and y both change sign.
        static void FlipNormalY(Img n) { for (int i = 0; i < n.R.Length; i++) { n.R[i] = 1f - n.R[i]; n.G[i] = 1f - n.G[i]; } }

        static void RotateNormal(ref float r, ref float g, double rot)
        {
            float nx = r * 2 - 1, ny = -(g * 2 - 1); // image y runs down; GL normal y runs up
            float c = (float)Math.Cos(rot), s = (float)Math.Sin(rot);
            float rx = c * nx - s * ny, ry = s * nx + c * ny;
            r = rx * 0.5f + 0.5f; g = -ry * 0.5f + 0.5f;
        }

        static void Sample(Img m, int[] label, int id, float x, float y, out float r, out float g, out float b, out float a)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float tx = x - ix, ty = y - iy;
            r = g = b = a = 0;
            float wsum = 0;
            for (int k = 0; k < 4; k++)
            {
                int px = ix + (k & 1), py = iy + (k >> 1);
                if (px < 0 || py < 0 || px >= m.W || py >= m.H) continue;
                float w = ((k & 1) == 1 ? tx : 1 - tx) * ((k >> 1) == 1 ? ty : 1 - ty);
                int i = py * m.W + px;
                bool own = label == null || label[i] == id || m.A[i] < 0.3f;
                float al = label == null ? 1f : (own ? m.A[i] : 0f);
                r += m.R[i] * w; g += m.G[i] * w; b += m.B[i] * w; a += al * w; wsum += w;
            }
            if (wsum > 0) { r /= wsum; g /= wsum; b /= wsum; a /= wsum; }
        }

        /// <summary>Colour spread into the transparent border, so mip levels don't fringe.</summary>
        internal static void Bleed(Img m)
        {
            int W = m.W, H = m.H;
            var known = new bool[W * H];
            for (int i = 0; i < known.Length; i++) known[i] = m.A[i] > 0.5f;
            for (int pass = 0; pass < 8; pass++)
            {
                var add = new List<(int i, float r, float g, float b)>();
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        int i = y * W + x;
                        if (known[i]) continue;
                        float r = 0, g = 0, b = 0; int n = 0;
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx, ny = y + dy;
                                if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                                int q = ny * W + nx;
                                if (!known[q]) continue;
                                r += m.R[q]; g += m.G[q]; b += m.B[q]; n++;
                            }
                        if (n > 0) add.Add((i, r / n, g / n, b / n));
                    }
                if (add.Count == 0) break;
                foreach (var a in add) { m.R[a.i] = a.r; m.G[a.i] = a.g; m.B[a.i] = a.b; known[a.i] = true; }
            }
        }

        /// <summary>Flower heads recoloured: petals (pale, unsaturated) and the disc (saturated yellow) each to a colour.</summary>
        internal static Piece Recolour(Piece p, (float r, float g, float b) petal, (float r, float g, float b) disc, string kind)
        {
            var c = new Img(p.Col.W, p.Col.H);
            for (int i = 0; i < c.R.Length; i++)
            {
                float r = p.Col.R[i], g = p.Col.G[i], b = p.Col.B[i];
                float mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                float sat = mx > 1e-3f ? (mx - mn) / mx : 0f, lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                // Disc: saturated and yellow (blue low). Petal: the rest of the head, shaded by its own lightness.
                bool isDisc = sat > 0.45f && b < 0.45f * mx && r > 0.4f;
                var t = isDisc ? disc : petal;
                float shade = isDisc ? mx : Math.Min(1.1f, lum / 0.85f);
                c.R[i] = t.r * shade; c.G[i] = t.g * shade; c.B[i] = t.b * shade; c.A[i] = p.Col.A[i];
            }
            return new Piece { Kind = kind, Col = c, Nor = p.Nor };
        }

        /// <summary>Shelf-packs pieces into a square atlas of the given size, scaling them all by one factor to fit.</summary>
        internal static void PackAndSave(List<Piece> pieces, int size, string dir, string card)
        {
            double area = 0; foreach (var p in pieces) area += (p.Col.W + 2) * (p.Col.H + 2);
            float scale = (float)Math.Min(1.0, Math.Sqrt(size * size * 0.72 / area));
            List<(Piece p, int x, int y, int w, int h)> placed = null;
            for (int attempt = 0; attempt < 20 && placed == null; attempt++, scale *= 0.94f)
            {
                var order = new List<Piece>(pieces); order.Sort((a, b) => b.Col.H.CompareTo(a.Col.H));
                var tmp = new List<(Piece, int, int, int, int)>();
                int x = 0, y = 0, shelf = 0; bool ok = true;
                foreach (var p in order)
                {
                    int w = Math.Max(4, (int)(p.Col.W * scale)), h = Math.Max(4, (int)(p.Col.H * scale));
                    if (x + w + 2 > size) { x = 0; y += shelf + 2; shelf = 0; }
                    if (y + h + 2 > size || w + 2 > size) { ok = false; break; }
                    tmp.Add((p, x + 1, y + 1, w, h)); x += w + 2; shelf = Math.Max(shelf, h);
                }
                if (ok) placed = tmp;
            }
            if (placed == null) throw new Exception(card + ": pieces don't fit");
            var col = new Img(size, size); var nor = new Img(size, size);
            for (int i = 0; i < nor.R.Length; i++) { nor.R[i] = 0.5f; nor.G[i] = 0.5f; nor.B[i] = 1f; }
            var lines = new List<string> { "# kind u0 v0 u1 v1 aspect(h/w); v runs up from the atlas bottom" };
            foreach (var (p, x, y, w, h) in placed)
            {
                for (int yy = 0; yy < h; yy++)
                    for (int xx = 0; xx < w; xx++)
                    {
                        float sx = (xx + 0.5f) * p.Col.W / w - 0.5f, sy = (yy + 0.5f) * p.Col.H / h - 0.5f;
                        int di = (y + yy) * size + x + xx;
                        Sample(p.Col, null, 0, sx, sy, out col.R[di], out col.G[di], out col.B[di], out _);
                        col.A[di] = SampleA(p.Col, sx, sy);
                        Sample(p.Nor, null, 0, sx, sy, out nor.R[di], out nor.G[di], out nor.B[di], out _);
                    }
                float u0 = (float)x / size, u1 = (float)(x + w) / size, v1 = 1f - (float)y / size, v0 = 1f - (float)(y + h) / size;
                lines.Add(FormattableString.Invariant($"{p.Kind} {u0:0.######} {v0:0.######} {u1:0.######} {v1:0.######} {(float)p.Col.H / p.Col.W:0.####}"));
            }
            Bleed(col);
            Directory.CreateDirectory(dir);
            Save(col, Path.Combine(dir, card + "_Color.png"), true);
            Save(nor, Path.Combine(dir, card + "_Normal.png"), false);
            File.WriteAllLines(Path.Combine(dir, card + ".txt"), lines);
            Console.WriteLine($"{card}: {placed.Count} pieces at scale {scale:0.00} into {size}px");
        }
        static float SampleA(Img m, float x, float y)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y); float tx = x - ix, ty = y - iy, a = 0, ws = 0;
            for (int k = 0; k < 4; k++) { int px = ix + (k & 1), py = iy + (k >> 1); if (px < 0 || py < 0 || px >= m.W || py >= m.H) continue; float w = ((k & 1) == 1 ? tx : 1 - tx) * ((k >> 1) == 1 ? ty : 1 - ty); a += m.A[py * m.W + px] * w; ws += w; }
            return ws > 0 ? a / ws : 0;
        }

        static (Img col, Img nor) Set(string src, string id)
        {
            string d = Path.Combine(src, id);
            var col = Load(Path.Combine(d, id + "_2K-PNG_Color.png"), Path.Combine(d, id + "_2K-PNG_Opacity.png"));
            var n = Path.Combine(d, id + "_2K-PNG_NormalGL.png");
            Img nor = null;
            if (File.Exists(n)) nor = Load(n, null);
            return (col, nor);
        }

        public static void Run(string outDir, string src)
        {
            var daisy = Set(src, "FlowerSet001");
            var heads = Cut(daisy.col, daisy.nor, "head", false, 400);
            var f001 = Set(src, "Foliage001"); var blades1 = Cut(f001.col, f001.nor, "blade", true, 300);
            var f006 = Set(src, "Foliage006"); var blades6 = Cut(f006.col, f006.nor, "blade", true, 300);
            var f002 = Set(src, "Foliage002"); var pan2 = Cut(f002.col, f002.nor, "seed", true, 300);
            var f003 = Set(src, "Foliage003"); var pan3 = Cut(f003.col, f003.nor, "seed", true, 300);
            var f004 = Set(src, "Foliage004"); var spikes = Cut(f004.col, f004.nor, "spike", true, 300);
            Console.WriteLine($"pieces: daisy heads {heads.Count}, blades {blades1.Count}+{blades6.Count}, panicles {pan2.Count}+{pan3.Count}, spikes {spikes.Count}");

            var stems = blades6.FindAll(b => b.Col.H > b.Col.W * 6); // the narrowest blades double as flower stems
            if (stems.Count == 0) stems = blades6;
            List<Piece> With(List<Piece> a, List<Piece> b) { var l = new List<Piece>(a); l.AddRange(b); return l; }

            PackAndSave(With(heads, stems), 1024, outDir, "Daisy");
            PackAndSave(With(heads.ConvertAll(h => Recolour(h, (0.98f, 0.80f, 0.06f), (0.85f, 0.70f, 0.05f), "head")), stems), 1024, outDir, "Buttercup");
            PackAndSave(With(heads.ConvertAll(h => Recolour(h, (0.30f, 0.45f, 0.95f), (0.25f, 0.20f, 0.55f), "head")), stems), 1024, outDir, "Cornflower");
            PackAndSave(With(blades1, blades6), 1024, outDir, "GrassLeafy");
            PackAndSave(With(With(pan2, pan3), blades6), 1024, outDir, "GrassSeed");
            PackAndSave(With(spikes, blades6), 1024, outDir, "GrassSpike");
        }
    }
}
