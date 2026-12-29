using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

/// <summary>Front and back depth maps of a wheel OBJ (axle along z), for measuring vanilla forms. Run: depth [out] [file]</summary>
static class DepthMap
{
    public static void Run(string outDir, string file)
    {
        var p = new List<Vector3>(); var tris = new List<(int, int, int)>();
        foreach (var line in File.ReadLines(file))
        {
            var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            if (t[0] == "v") p.Add(new Vector3(float.Parse(t[1], CultureInfo.InvariantCulture), float.Parse(t[2], CultureInfo.InvariantCulture), float.Parse(t[3], CultureInfo.InvariantCulture)));
            else if (t[0] == "f") { int I(int i) => int.Parse(t[i].Split('/')[0]) - 1; for (int k = 2; k + 1 < t.Length; k++) tris.Add((I(1), I(k), I(k + 1))); }
        }
        float zlo = float.MaxValue, zhi = float.MinValue; foreach (var q in p) { zlo = MathF.Min(zlo, q.Z); zhi = MathF.Max(zhi, q.Z); }
        const int N = 1000; float rmax = 0f; foreach (var q in p) rmax = MathF.Max(rmax, MathF.Sqrt(q.X * q.X + q.Y * q.Y)); float S = 2.04f * rmax;
        var front = new float[N, N]; var back = new float[N, N];
        for (int i = 0; i < N; i++) for (int j = 0; j < N; j++) { front[i, j] = float.NaN; back[i, j] = float.NaN; }
        foreach (var (a, b, c) in tris)
        {
            Vector2 P(Vector3 v) => new((v.X / S + 0.5f) * N, (0.5f - v.Y / S) * N);
            Vector2 A = P(p[a]), B = P(p[b]), C = P(p[c]);
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(A.X, MathF.Min(B.X, C.X)))), x1 = Math.Min(N - 1, (int)MathF.Ceiling(MathF.Max(A.X, MathF.Max(B.X, C.X))));
            int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(A.Y, MathF.Min(B.Y, C.Y)))), y1 = Math.Min(N - 1, (int)MathF.Ceiling(MathF.Max(A.Y, MathF.Max(B.Y, C.Y))));
            float den = (B.Y - C.Y) * (A.X - C.X) + (C.X - B.X) * (A.Y - C.Y);
            if (MathF.Abs(den) < 1e-9f) continue;
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float wa = ((B.Y - C.Y) * (px - C.X) + (C.X - B.X) * (py - C.Y)) / den, wb = ((C.Y - A.Y) * (px - C.X) + (A.X - C.X) * (py - C.Y)) / den, wc = 1 - wa - wb;
                if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f) continue;
                float z = wa * p[a].Z + wb * p[b].Z + wc * p[c].Z;
                if (float.IsNaN(front[y, x]) || z > front[y, x]) front[y, x] = z;
                if (float.IsNaN(back[y, x]) || z < back[y, x]) back[y, x] = z;
            }
        }
        foreach (var (nm, mm) in new[] { ("front", front), ("back", back) })
            foreach (float rr in new[] { 0.30f, 0.40f, 0.50f, 0.60f, 0.70f, 0.80f, 0.90f, 0.97f }.Select(f => f * rmax))
            {
                var sb = new System.Text.StringBuilder($"{nm} r{rr:0.000}:");
                for (int deg = 0; deg < 360; deg += 3)
                {
                    double a = deg * Math.PI / 180; int x = (int)((rr * Math.Cos(a) / S + 0.5f) * N), y = (int)((0.5f - rr * Math.Sin(a) / S) * N);
                    float z = mm[y, x]; sb.Append(float.IsNaN(z) ? " ---" : $" {(int)MathF.Round(z * 1000),3}");
                }
                Console.WriteLine(sb);
            }
        foreach (var (name, m) in new[] { ("front", front), ("back", back) })
        {
            using var bmp = new Bitmap(N, N);
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float z = m[y, x];
                if (float.IsNaN(z)) { bmp.SetPixel(x, y, Color.FromArgb(20, 20, 30)); continue; }
                float u = (z - zlo) / (zhi - zlo);
                // banded ramp: 10 mm contour stripes
                int band = (int)MathF.Floor((z - zlo) / 0.010f) % 2;
                int g = (int)(40 + 200 * u) - band * 18;
                bmp.SetPixel(x, y, Color.FromArgb(Math.Clamp(g + 10, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp((int)(255 - 180 * u), 0, 255)));
            }
            using (var gr = Graphics.FromImage(bmp))
            {
                var pen = new Pen(Color.FromArgb(120, 255, 80, 80));
                foreach (float rr in new[] { 0.2f, 0.4f, 0.6f, 0.8f }) { float px = rr * rmax / S * N; gr.DrawEllipse(pen, N / 2f - px, N / 2f - px, 2 * px, 2 * px); }
                gr.DrawLine(pen, N / 2f, 0, N / 2f, N); gr.DrawLine(pen, 0, N / 2f, N, N / 2f);
            }
            string path = Path.Combine(outDir, $"depth-{name}.png"); bmp.Save(path); Console.WriteLine($"{path} z {zlo:0.000}..{zhi:0.000}");
        }
    }
}
