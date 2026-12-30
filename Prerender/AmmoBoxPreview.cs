using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender.Breeches;

/// <summary>
/// Preview-only copy of the mod's ammo box body (AmmoOverhaul\Magazines.cs: Compute's Belt case and Gen.AmmoBox;
/// the mod's own code is the one the game uses). Run: dotnet run -c Release -- [out folder] ammobox
/// </summary>
static class AmmoBoxModel
{
    const float ClayDia = 0.042f;

    /// <summary>Model frame: rounds lie along x, y up from the bottom, the belt leaves forward (+z) under the lid.</summary>
    public static MagazineModel.Body Build(float rd, float roundLen, int columns, int rows)
    {
        var g = new MagazineModel.Body();
        float k = rd / ClayDia, t = 0.003f * Math.Clamp(k, 0.5f, 1.5f);
        float pitch = AmmoOverhaul.Belts.BeltPath.Pitch(rd), wall = t + 0.003f * k;
        float fixedH = t + 0.002f * k + t + 0.002f * k;
        g.Size = new Vector3(roundLen + 2f * (0.004f * k + t), fixedH + rows * rd, columns * pitch + 2f * wall);
        g.K = k;
        g.Note = $"{columns} x {rows} rounds";
        float hx = g.Size.X / 2f, hz = g.Size.Z / 2f, h = g.Size.Y;
        Func<Vector3, Vector3> id = p => p;
        Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;

        // Shell: the floor here; the four walls come below, two of them with a handle pocket.
        float mouth = MathF.Max(2f * t, h - 1.6f * rd), chute = 0.35f * rd;
        g.Box(new Vector3(-hx, 0f, -hz), new Vector3(hx, t, hz), id);

        // Lid with a rim down the back and the ends (the drum's end rims), carried forward as a hood over the mouth.
        float lip = 0.003f * k, skirt = MathF.Min(0.012f * k, 0.25f * h);
        g.Box(new Vector3(-hx - lip, h - t, -hz - lip), new Vector3(hx + lip, h, hz + chute), id);
        g.Box(new Vector3(-hx - lip, h - skirt, -hz - lip), new Vector3(hx + lip, h - t, -hz), id);
        foreach (float sx in new[] { -1f, 1f })
            g.Box(new Vector3(sx > 0 ? hx : -hx - lip, h - skirt, -hz), new Vector3(sx > 0 ? hx + lip : -hx, h - t, hz + chute), id);

        // Feed mouth (the drum's throat): a lip under the belt and a cheek at each end of the rounds.
        g.Box(new Vector3(-hx, mouth - t, hz), new Vector3(hx, mouth, hz + chute), id);
        foreach (float sx in new[] { -1f, 1f })
            g.Box(new Vector3(sx > 0 ? hx - t : -hx, mouth, hz), new Vector3(sx > 0 ? hx : -hx + t, h - t, hz + chute), id);

        // Stampings: one diagonal pressed line in each half of all four side panels, leaning one way on one half of a panel and the
        // other way on the other half (mirrored across the handle, or across the middle of a panel without one).
        float margin = 0.009f * k;
        void Line(Vector3 a, Vector3 b, Vector3 n)
        {
            float hw = 0.007f * k, hgt = 0.003f * k, ramp = 0.014f * k, len = Vector3.Distance(a, b);
            if (len < 2f * ramp + 0.004f * k) return;
            Vector3 axis = (b - a) / len, side = Vector3.Cross(n, axis);
            float[] ss = { 0f, ramp / 3f, 2f * ramp / 3f, ramp, len - ramp, len - 2f * ramp / 3f, len - ramp / 3f, len };
            const int across = 6;
            Vector3[] prev = null;
            foreach (float s in ss)
            {
                float x = Math.Clamp(MathF.Min(s, len - s) / ramp, 0f, 1f), e = x * x * (3f - 2f * x);
                var ring = new Vector3[across + 1];
                for (int j = 0; j <= across; j++)
                {
                    float ang = MathF.PI * j / across;
                    ring[j] = a + axis * s - side * (hw * MathF.Cos(ang)) + n * (hgt * e * MathF.Sin(ang));
                }
                if (prev != null)
                    for (int j = 0; j < across; j++) g.Quad(prev[j], prev[j + 1], ring[j + 1], ring[j]);
                prev = ring;
            }
        }
        // One line corner to corner across a stretch of a panel (u0 to u1 along u, on the surface through at); lean: +1 rises toward +u.
        void Fields(Vector3 at, Vector3 u, Vector3 n, float u0, float u1, float y0, float y1, float lean)
        {
            float lo = y0 + margin, hi = y1 - margin, hw = 0.007f * k;
            if (hi - lo < 0.02f * k || u1 - u0 < 0.02f * k) return;
            Vector3 a = at + Y * lo + u * (lean > 0 ? u0 : u1), b = at + Y * hi + u * (lean > 0 ? u1 : u0);
            Vector3 dir = (b - a) / Vector3.Distance(a, b);
            Line(a + dir * hw, b - dir * hw, n);
        }

        // A wall (outward normal n, u along it, outer surface at half from the centre) from y0 to y1, with fields up
        // to yField. With a handle: a rectangular pocket let into the wall, and in it a handle that hangs from two
        // pivot lugs and lies flat, below the wall's surface.
        const float PocketW = 0.10f, PocketMin = 0.028f;
        bool Fits(float halfW, float y0, float yField) => yField - y0 - 2f * margin >= PocketMin * k && 2f * halfW >= (PocketW + 0.03f) * k;
        void Wall(Vector3 n, Vector3 u, float half, float halfW, float y0, float y1, float yField, bool handle)
        {
            Vector3 P(float a, float y, float d) => n * (half - d) + u * a + Y * y;
            if (!handle)
            {
                foreach (float d in new[] { 0f, t }) g.Quad(P(-halfW, y0, d), P(halfW, y0, d), P(halfW, y1, d), P(-halfW, y1, d));
                g.Quad(P(-halfW, y1, 0f), P(halfW, y1, 0f), P(halfW, y1, t), P(-halfW, y1, t));
                Fields(n * half, u, n, -halfW + margin, -margin / 2f, y0, yField, 1f);
                Fields(n * half, u, n, margin / 2f, halfW - margin, y0, yField, -1f);
                return;
            }
            float pw = PocketW * k, ph = MathF.Min(0.04f * k, yField - y0 - 2f * margin), pd = 0.010f * k;
            float a0 = -pw / 2f, a1 = pw / 2f, b0 = (y0 + yField) / 2f - ph / 2f, b1 = b0 + ph;
            float[] us = { -halfW, a0, a1, halfW }, ys = { y0, b0, b1, y1 };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    if (i == 1 && j == 1) continue;
                    foreach (float d in new[] { 0f, t }) g.Quad(P(us[i], ys[j], d), P(us[i + 1], ys[j], d), P(us[i + 1], ys[j + 1], d), P(us[i], ys[j + 1], d));
                }
            g.Quad(P(-halfW, y1, 0f), P(halfW, y1, 0f), P(halfW, y1, t), P(-halfW, y1, t));
            g.Quad(P(a0, b0, pd), P(a1, b0, pd), P(a1, b1, pd), P(a0, b1, pd));
            g.Quad(P(a0, b0, 0f), P(a1, b0, 0f), P(a1, b0, pd), P(a0, b0, pd));
            g.Quad(P(a0, b1, 0f), P(a1, b1, 0f), P(a1, b1, pd), P(a0, b1, pd));
            g.Quad(P(a0, b0, 0f), P(a0, b1, 0f), P(a0, b1, pd), P(a0, b0, pd));
            g.Quad(P(a1, b0, 0f), P(a1, b1, 0f), P(a1, b1, pd), P(a1, b0, pd));

            float r = 0.0035f * k, w = pw / 2f - 0.012f * k, yt = b1 - 0.008f * k, yb = b0 + 0.007f * k, rc = MathF.Min(0.008f * k, (yt - yb) * 0.6f), dc = pd - r - 0.0005f * k;
            var path = new List<Vector3> { P(-w, yt, dc) };
            for (int i = 0; i <= 6; i++) { float a = i / 6f * MathF.PI / 2f; path.Add(P(-w + rc * (1f - MathF.Cos(a)), yb + rc * (1f - MathF.Sin(a)), dc)); }
            for (int i = 0; i <= 6; i++) { float a = i / 6f * MathF.PI / 2f; path.Add(P(w - rc * (1f - MathF.Sin(a)), yb + rc * (1f - MathF.Cos(a)), dc)); }
            path.Add(P(w, yt, dc));
            const int sides = 16;
            Vector3[] prev = null;
            for (int i = 0; i < path.Count; i++)
            {
                var tan = Vector3.Normalize(path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]);
                var side = Vector3.Normalize(Vector3.Cross(tan, n));
                var ring = new Vector3[sides];
                for (int s = 0; s < sides; s++) { float a = s * MathF.Tau / sides; ring[s] = path[i] + (n * MathF.Cos(a) + side * MathF.Sin(a)) * r; }
                if (prev != null)
                    for (int s = 0; s < sides; s++) { int s1 = (s + 1) % sides; g.Quad(prev[s], prev[s1], ring[s1], ring[s]); }
                prev = ring;
            }
            foreach (float sg in new[] { -1f, 1f })
            {
                float l0 = sg * w - 0.006f * k, l1 = sg * w + 0.006f * k, m0 = yt - 0.004f * k, m1 = yt + 0.005f * k, d0 = pd - 2f * r - 0.002f * k;
                g.Quad(P(l0, m0, d0), P(l1, m0, d0), P(l1, m1, d0), P(l0, m1, d0));
                g.Quad(P(l0, m0, d0), P(l1, m0, d0), P(l1, m0, pd), P(l0, m0, pd));
                g.Quad(P(l0, m1, d0), P(l1, m1, d0), P(l1, m1, pd), P(l0, m1, pd));
                g.Quad(P(l0, m0, d0), P(l0, m1, d0), P(l0, m1, pd), P(l0, m0, pd));
                g.Quad(P(l1, m0, d0), P(l1, m1, d0), P(l1, m1, pd), P(l1, m0, pd));
            }
            Fields(n * half, u, n, -halfW + margin, a0 - margin, y0, yField, 1f);
            Fields(n * half, u, n, a1 + margin, halfW - margin, y0, yField, -1f);
        }
        // The handles go on the two long faces; on the other pair where the long ones have no room for the pocket.
        float fieldTop = h - skirt, backTop = fieldTop - 0.008f * k;
        bool fitEnds = Fits(hz, t, fieldTop), fitLong = Fits(hx - t, t, mouth - t) && Fits(hx - t, t, backTop);
        bool onFrontBack = fitLong && (hx > hz || !fitEnds), onEnds = !onFrontBack && fitEnds;
        Wall(-X, Z, hx, hz, t, h - t, fieldTop, onEnds);
        Wall(X, Z, hx, hz, t, h - t, fieldTop, onEnds);
        Wall(-Z, X, hz, hx - t, t, h - t, backTop, onFrontBack);
        Wall(Z, X, hz, hx - t, t, mouth, mouth - t, onFrontBack);

        // Lid hinges on the far side from the mouth: a leaf on the body, a leaf on the lid's rim, knuckles between.
        void Hinge(float xc)
        {
            float r = 0.004f * k, len = 0.05f * k, y = h - skirt, z = -hz - lip - r * 0.6f;
            for (int i = 0; i < 3; i++)
            {
                float x0 = xc - len / 2f + i * len / 3f + 0.0006f * k, x1 = xc - len / 2f + (i + 1) * len / 3f - 0.0006f * k;
                g.Lathe(new[] { (x0, 0f), (x0, r), (x1, r), (x1, 0f) }, 16, p => new Vector3(p.Z, y + p.Y, z + p.X));
            }
            g.Lathe(new[] { (xc - len / 2f - 0.002f * k, 0f), (xc - len / 2f - 0.002f * k, 0.0018f * k), (xc + len / 2f + 0.002f * k, 0.0018f * k), (xc + len / 2f + 0.002f * k, 0f) }, 10, p => new Vector3(p.Z, y + p.Y, z + p.X));
            g.Box(new Vector3(xc - len / 2f, y - 0.012f * k, -hz - 0.0015f * k), new Vector3(xc + len / 2f, y, -hz), id);
            g.Box(new Vector3(xc - len / 2f, y, -hz - lip - 0.0015f * k), new Vector3(xc + len / 2f, h - t, -hz - lip), id);
        }
        if (hx > 0.09f * k) { Hinge(-0.55f * hx); Hinge(0.55f * hx); } else Hinge(0f);
        return g;
    }
}

internal static class AmmoBoxPreview
{
    static readonly V Top = V.Hex("d4d7db"), Bottom = V.Hex("9da1a7");

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "ammobox");
        Directory.CreateDirectory(o);
        BreechPreview.BuildMaterials();
        var mats = new List<LitMaterial>(BreechPreview.materials);
        var edge = mats[(int)Look.BlackEdge];
        mats.Add(new LitMaterial { Name = "magazine edge", W = edge.W, H = edge.H, Colour = edge.Colour, Surface = edge.Surface, Occlusion = edge.Occlusion, UScale = edge.UScale, VScale = edge.VScale, Overlay = true, Opaque = true });
        int surfaceMat = (int)Look.Black, edgeMat = mats.Count - 1;
        const float mpc = BreechArt.RefCalibre, units = 1f / mpc;
        float edgeV = mpc / MagazineModel.EdgeTile / edge.VScale;

        float exposure = LitRenderer.Exposure;
        LitRenderer.Exposure = 2.2f;
        var cells = new List<(string, string, Image)>();
        // Round (rim diameter, length in metres), columns along the box, layers.
        foreach (var (name, dia, len, cols, rows) in new[] { ("30 x 170", 0.0425f, 0.285f, 5, 4), ("20 x 102", 0.0295f, 0.168f, 10, 5), ("40 x 365", 0.062f, 0.534f, 4, 3), ("30 x 170, low", 0.0425f, 0.285f, 9, 2) })
        {
            var box = AmmoBoxModel.Build(dia, len, cols, rows);
            var mesh = new LitMesh();
            int strips = MagazineModel.Append(mesh, box, p => new Vector3(-p.X, p.Y, p.Z) * units, units, surfaceMat, edgeMat, edgeV, 30f);
            Console.WriteLine($"{name}: {box.Note}, {box.T.Count / 3} faces, {strips} strips, {box.Size.X * 1000:0} x {box.Size.Y * 1000:0} x {box.Size.Z * 1000:0} mm");
            var focus = new Vector3(0, box.Size.Y / 2f, 0) * units;
            float radius = box.Size.Length() * units / 2f * 1.15f;
            string note = $"{box.Note}, {box.Size.X * 1000:0} x {box.Size.Y * 1000:0} x {box.Size.Z * 1000:0} mm";
            cells.Add((name, "feed mouth side - " + note, LitRenderer.Render(mesh, mats, new LitView(new Vector3(0.75f, 0.5f, 1f), 1.25f, focus), 900, 640, Top, Bottom, radius)));
            cells.Add((name, "from behind", LitRenderer.Render(mesh, mats, new LitView(new Vector3(-0.75f, 0.5f, -1f), 1.25f, focus), 900, 640, Top, Bottom, radius)));
        }
        LitRenderer.Exposure = exposure;
        string path = Path.Combine(o, "ammo_box.png");
        LitRenderer.Sheet(path, "Ammo box: lidded, pressed side panels, belt leaves forward under the hood", cells, 2);
        Console.WriteLine("written to " + path);
    }
}
