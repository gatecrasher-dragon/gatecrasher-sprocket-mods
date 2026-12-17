using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Prerender
{
    /// <summary>Software rasteriser: orthographic 3/4 view, z-buffer, flat Lambert shading, dark outlines.</summary>
    public sealed class Image
    {
        public readonly int W, H;
        public readonly V[] Px;
        public Image(int w, int h) { W = w; H = h; Px = new V[w * h]; }

        public void Fill(V top, V bottom)
        {
            for (int y = 0; y < H; y++)
            {
                V c = top * (1 - (double)y / H) + bottom * ((double)y / H);
                for (int x = 0; x < W; x++) Px[y * W + x] = c;
            }
        }

        public void Blit(Image src, int ox, int oy)
        {
            for (int y = 0; y < src.H; y++)
                for (int x = 0; x < src.W; x++)
                {
                    int tx = ox + x, ty = oy + y;
                    if (tx >= 0 && ty >= 0 && tx < W && ty < H) Px[ty * W + tx] = src.Px[y * src.W + x];
                }
        }

        public void Save(string path)
        {
            using var raw = new MemoryStream();
            for (int y = 0; y < H; y++)
            {
                raw.WriteByte(0);
                for (int x = 0; x < W; x++)
                {
                    var c = Px[y * W + x];
                    raw.WriteByte(B(c.X)); raw.WriteByte(B(c.Y)); raw.WriteByte(B(c.Z));
                }
            }
            byte[] z;
            using (var o = new MemoryStream())
            {
                using (var zs = new ZLibStream(o, CompressionLevel.Optimal, true)) raw.WriteTo(zs);
                z = o.ToArray();
            }
            using var f = File.Create(path);
            f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var hdr = new byte[13];
            Be(hdr, 0, W); Be(hdr, 4, H); hdr[8] = 8; hdr[9] = 2;
            Chunk(f, "IHDR", hdr); Chunk(f, "IDAT", z); Chunk(f, "IEND", Array.Empty<byte>());
        }

        private static byte B(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
        private static void Be(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; Be(len, 0, data.Length); s.Write(len);
            var td = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
            Array.Copy(data, 0, td, 4, data.Length);
            s.Write(td);
            var crc = new byte[4]; Be(crc, 0, (int)Crc(td)); s.Write(crc);
        }

        private static uint[] table;
        private static uint Crc(byte[] d)
        {
            if (table == null)
            {
                table = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; table[n] = c; }
            }
            uint r = 0xFFFFFFFFu;
            foreach (var b in d) r = table[(r ^ b) & 0xFF] ^ (r >> 8);
            return r ^ 0xFFFFFFFFu;
        }
    }

    public static class Renderer
    {
        /// <summary>Renders a textured mesh into a w x h cell (2x supersampled). Nose points to the lower left.</summary>
        public static Image Render(Mesh mesh, int w, int h, V bgTop, V bgBottom, double yawDeg = 32, double pitchDeg = 22, double rollDeg = 24)
        {
            const int SS = 2;
            int W = w * SS, H = h * SS;
            double cy = Math.Cos(yawDeg * Math.PI / 180), sy = Math.Sin(yawDeg * Math.PI / 180);
            double cp = Math.Cos(pitchDeg * Math.PI / 180), sp = Math.Sin(pitchDeg * Math.PI / 180);
            double cr = Math.Cos(rollDeg * Math.PI / 180), sr = Math.Sin(rollDeg * Math.PI / 180);
            V View(V p)
            {
                double x = -(p.X * cy + p.Z * sy), z = -p.X * sy + p.Z * cy, y = p.Y;
                double y2 = y * cp - z * sp, z2 = y * sp + z * cp;
                return new V(x * cr - y2 * sr, x * sr + y2 * cr, z2);
            }
            V ViewN(V n) => View(n); // rotation only, same as positions

            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            var vt = new List<(Vert A, Vert B, Vert C, double Spec)>(mesh.Tris.Count);
            foreach (var t in mesh.Tris)
            {
                Vert a = t.A, b = t.B, c = t.C;
                a.P = View(a.P); b.P = View(b.P); c.P = View(c.P);
                V fn = (b.P - a.P).Cross(c.P - a.P).N;
                a.N = a.N.Len < 1e-6 ? fn : ViewN(a.N).N; b.N = b.N.Len < 1e-6 ? fn : ViewN(b.N).N; c.N = c.N.Len < 1e-6 ? fn : ViewN(c.N).N;
                vt.Add((a, b, c, t.Spec));
                foreach (var p in new[] { a.P, b.P, c.P }) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
            }
            double margin = 0.07;
            double scale = Math.Min(W * (1 - 2 * margin) / Math.Max(1e-6, maxX - minX), H * (1 - 2 * margin) / Math.Max(1e-6, maxY - minY));
            double ox = W * 0.5 - (minX + maxX) * 0.5 * scale, oy = H * 0.5 + (minY + maxY) * 0.5 * scale;

            var img = new Image(W, H);
            img.Fill(bgTop, bgBottom);
            var depth = new double[W * H];
            var hit = new bool[W * H];
            for (int i = 0; i < depth.Length; i++) depth[i] = double.NegativeInfinity;
            V light = new V(-0.35, 0.75, 0.55).N, fill = new V(0.6, -0.25, 0.45).N, half = (light + new V(0, 0, 1)).N;
            var atlas = mesh.Atlas;

            foreach (var t in vt)
            {
                (double X, double Y) P(V p) => (ox + p.X * scale, oy - p.Y * scale);
                var a = P(t.A.P); var b = P(t.B.P); var c = P(t.C.P);
                double area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (Math.Abs(area) < 1e-9) continue;
                V fn = (t.B.P - t.A.P).Cross(t.C.P - t.A.P).N;
                bool back = fn.Z < 0;
                // Texture directions on this triangle (view space), to bend the normal by the normal map.
                V tu = new V(0, 0, 0), tv = new V(0, 0, 0);
                bool mapped = mesh.HeightMap != null;
                if (mapped)
                {
                    V e1 = t.B.P - t.A.P, e2 = t.C.P - t.A.P;
                    double du1 = t.B.U - t.A.U, dv1 = t.B.W - t.A.W, du2 = t.C.U - t.A.U, dv2 = t.C.W - t.A.W;
                    double det = du1 * dv2 - du2 * dv1;
                    if (Math.Abs(det) < 1e-12) mapped = false;
                    else { tu = (e1 * dv2 - e2 * dv1) * (1 / det); tv = (e2 * du1 - e1 * du2) * (1 / det); }
                }
                int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))), x1 = Math.Min(W - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
                int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))), y1 = Math.Min(H - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double px = x + 0.5, py = y + 0.5;
                        double w0 = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                        double w1 = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                        double w2 = 1 - w0 - w1;
                        if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                        double z = w0 * t.A.P.Z + w1 * t.B.P.Z + w2 * t.C.P.Z;
                        int i = y * W + x;
                        if (z <= depth[i]) continue;
                        depth[i] = z; hit[i] = true;
                        V n = (t.A.N * w0 + t.B.N * w1 + t.C.N * w2).N;
                        if (back) n = -n;
                        if (n.Z < 0) n = n - new V(0, 0, n.Z * 1.2); // keep silhouettes lit a little
                        n = n.N;
                        double u = w0 * t.A.U + w1 * t.B.U + w2 * t.C.U, v = w0 * t.A.W + w1 * t.B.W + w2 * t.C.W;
                        V col = Sample(atlas, u, v);
                        double metal = 0, smooth = t.Spec;
                        if (mesh.HeightMap != null)
                        {
                            int tx = Math.Clamp((int)(u * atlas.W), 0, atlas.W - 1), ty = Math.Clamp((int)(v * atlas.H), 0, atlas.H - 1);
                            int ti = ty * atlas.W + tx;
                            metal = mesh.MetalMap[ti];
                            if (t.Spec < 0.8) smooth = mesh.SmoothMap[ti];
                            if (mapped)
                            {
                                V mn = mesh.NormalAt(tx, ty);
                                V T = (tu - n * n.Dot(tu)).N, B = (tv - n * n.Dot(tv)).N;
                                if (T.Len > 0.5 && B.Len > 0.5) n = (T * mn.X + B * mn.Y + n * mn.Z).N;
                            }
                        }
                        double diff = 0.24 + 0.66 * Math.Max(0, n.Dot(light)) + 0.2 * Math.Max(0, n.Dot(fill));
                        // Highlights: tighter and brighter as the surface is smoother; metal tints them and has less diffuse.
                        double power = 6 + 90 * smooth * smooth;
                        double spec = Math.Pow(Math.Max(0, n.Dot(half)), power) * (0.08 + 0.9 * smooth * smooth) * (1 + metal);
                        V specCol = V.Lerp(new V(1, 1, 1), col * 1.6, metal);
                        img.Px[i] = col * (diff * (1 - 0.55 * metal) + 0.3 * metal) + specCol * spec;
                    }
            }

            // Outlines at the silhouette and at depth steps.
            double step = 0.15 * scale;
            var outlined = (V[])img.Px.Clone();
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x;
                    if (!hit[i]) continue;
                    foreach (int j in new[] { i - 1, i + 1, i - W, i + W })
                        if (!hit[j] || depth[i] - depth[j] > step / scale) { outlined[i] = img.Px[i] * 0.4; break; }
                }

            var res = new Image(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    V s = new V(0, 0, 0);
                    for (int dy = 0; dy < SS; dy++) for (int dx = 0; dx < SS; dx++) s += outlined[(y * SS + dy) * W + x * SS + dx];
                    res.Px[y * w + x] = s * (1.0 / (SS * SS));
                }
            return res;
        }

        private static V Sample(Image a, double u, double v)
        {
            double x = u * a.W - 0.5, y = v * a.H - 0.5;
            int xi = Math.Clamp((int)Math.Floor(x), 0, a.W - 2), yi = Math.Clamp((int)Math.Floor(y), 0, a.H - 2);
            double fx = Math.Clamp(x - xi, 0, 1), fy = Math.Clamp(y - yi, 0, 1);
            V p00 = a.Px[yi * a.W + xi], p10 = a.Px[yi * a.W + xi + 1], p01 = a.Px[(yi + 1) * a.W + xi], p11 = a.Px[(yi + 1) * a.W + xi + 1];
            return V.Lerp(V.Lerp(p00, p10, fx), V.Lerp(p01, p11, fx), fy);
        }
    }
    /// <summary>5 x 7 bitmap font for labels.</summary>
    public static class Font
    {
        private static readonly Dictionary<char, string[]> g = new()
        {
            ['A'] = new[] { " ### ", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
            ['B'] = new[] { "#### ", "#   #", "#   #", "#### ", "#   #", "#   #", "#### " },
            ['C'] = new[] { " ### ", "#   #", "#    ", "#    ", "#    ", "#   #", " ### " },
            ['D'] = new[] { "#### ", "#   #", "#   #", "#   #", "#   #", "#   #", "#### " },
            ['E'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#####" },
            ['F'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#    " },
            ['G'] = new[] { " ### ", "#   #", "#    ", "# ###", "#   #", "#   #", " ####" },
            ['H'] = new[] { "#   #", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
            ['I'] = new[] { " ### ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
            ['J'] = new[] { "  ###", "   # ", "   # ", "   # ", "   # ", "#  # ", " ##  " },
            ['K'] = new[] { "#   #", "#  # ", "# #  ", "##   ", "# #  ", "#  # ", "#   #" },
            ['L'] = new[] { "#    ", "#    ", "#    ", "#    ", "#    ", "#    ", "#####" },
            ['M'] = new[] { "#   #", "## ##", "# # #", "# # #", "#   #", "#   #", "#   #" },
            ['N'] = new[] { "#   #", "##  #", "# # #", "#  ##", "#   #", "#   #", "#   #" },
            ['O'] = new[] { " ### ", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
            ['P'] = new[] { "#### ", "#   #", "#   #", "#### ", "#    ", "#    ", "#    " },
            ['Q'] = new[] { " ### ", "#   #", "#   #", "#   #", "# # #", "#  # ", " ## #" },
            ['R'] = new[] { "#### ", "#   #", "#   #", "#### ", "# #  ", "#  # ", "#   #" },
            ['S'] = new[] { " ####", "#    ", "#    ", " ### ", "    #", "    #", "#### " },
            ['T'] = new[] { "#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  " },
            ['U'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
            ['V'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", " # # ", "  #  " },
            ['W'] = new[] { "#   #", "#   #", "#   #", "# # #", "# # #", "# # #", " # # " },
            ['X'] = new[] { "#   #", "#   #", " # # ", "  #  ", " # # ", "#   #", "#   #" },
            ['Y'] = new[] { "#   #", "#   #", " # # ", "  #  ", "  #  ", "  #  ", "  #  " },
            ['Z'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", "#    ", "#####" },
            ['0'] = new[] { " ### ", "#   #", "#  ##", "# # #", "##  #", "#   #", " ### " },
            ['1'] = new[] { "  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
            ['2'] = new[] { " ### ", "#   #", "    #", "   # ", "  #  ", " #   ", "#####" },
            ['3'] = new[] { "#### ", "    #", "    #", " ### ", "    #", "    #", "#### " },
            ['4'] = new[] { "   # ", "  ## ", " # # ", "#  # ", "#####", "   # ", "   # " },
            ['5'] = new[] { "#####", "#    ", "#### ", "    #", "    #", "#   #", " ### " },
            ['6'] = new[] { " ### ", "#    ", "#    ", "#### ", "#   #", "#   #", " ### " },
            ['7'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", " #   ", " #   " },
            ['8'] = new[] { " ### ", "#   #", "#   #", " ### ", "#   #", "#   #", " ### " },
            ['9'] = new[] { " ### ", "#   #", "#   #", " ####", "    #", "    #", " ### " },
            ['-'] = new[] { "     ", "     ", "     ", "#####", "     ", "     ", "     " },
            ['.'] = new[] { "     ", "     ", "     ", "     ", "     ", "     ", "  #  " },
            [','] = new[] { "     ", "     ", "     ", "     ", "     ", "  #  ", " #   " },
            ['('] = new[] { "   # ", "  #  ", " #   ", " #   ", " #   ", "  #  ", "   # " },
            [')'] = new[] { " #   ", "  #  ", "   # ", "   # ", "   # ", "  #  ", " #   " },
            ['/'] = new[] { "    #", "    #", "   # ", "  #  ", " #   ", "#    ", "#    " },
            ['+'] = new[] { "     ", "  #  ", "  #  ", "#####", "  #  ", "  #  ", "     " },
            [':'] = new[] { "     ", "  #  ", "     ", "     ", "     ", "  #  ", "     " },
            ['>'] = new[] { "#    ", " #   ", "  #  ", "   # ", "  #  ", " #   ", "#    " },
            ['<'] = new[] { "    #", "   # ", "  #  ", " #   ", "  #  ", "   # ", "    #" },
            ['='] = new[] { "     ", "     ", "#####", "     ", "#####", "     ", "     " },
            ['\''] = new[] { "  #  ", "  #  ", "     ", "     ", "     ", "     ", "     " },
        };

        /// <summary>True where a glyph has ink (row 0-6, column 0-4).</summary>
        public static bool On(char ch, int r, int c) => g.TryGetValue(char.ToUpperInvariant(ch), out var rows) && r >= 0 && r < 7 && c >= 0 && c < 5 && rows[r][c] == '#';

        public static void Draw(Image img, string text, int x, int y, int scale, V col)
        {
            foreach (char ch0 in text.ToUpperInvariant())
            {
                if (g.TryGetValue(ch0, out var rows))
                    for (int r = 0; r < 7; r++)
                        for (int c = 0; c < 5; c++)
                            if (rows[r][c] == '#')
                                for (int dy = 0; dy < scale; dy++)
                                    for (int dx = 0; dx < scale; dx++)
                                    {
                                        int px = x + c * scale + dx, py = y + r * scale + dy;
                                        if (px >= 0 && py >= 0 && px < img.W && py < img.H) img.Px[py * img.W + px] = col;
                                    }
                x += 6 * scale;
            }
        }
    }
}
