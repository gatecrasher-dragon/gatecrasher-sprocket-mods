using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Numerics;

/// <summary>
/// Wireframe check for a track link: one shoe seen square-on from the ground (game frame +y), faces shaded flat by
/// their normal with every triangle edge drawn, so the triangle layout can be judged. Also prints how many triangles
/// have a vertex normal more than 10 degrees off the face's own normal (those smear shading across flats).
/// Command: dotnet run -c Release -- &lt;out&gt; wire &lt;t64-link|...&gt; [ground|wheel]
/// </summary>
internal static class Wire
{
    internal static void Run(string outDir, string name, string side)
    {
        var m = name switch
        {
            "t64-link" => TrackExpansion.Models.T64.TrackLink(),
            "t64-link-light" => TrackExpansion.Models.T64.TrackLink(true),
            "2s3-link" => TrackExpansion.Models.S2S3.TrackLink(),
            "2s3-link-light" => TrackExpansion.Models.S2S3.TrackLink(true),
            "bmp-link" => TrackExpansion.Models.Bmp.TrackLink(),
            "bmp-link-light" => TrackExpansion.Models.Bmp.TrackLink(true),
            _ => throw new ArgumentException("unknown part " + name),
        };
        float s = side == "wheel" ? -1f : 1f;   // ground face is +y in the game frame
        int bad = 0;
        for (int t = 0; t < m.T.Count; t += 3)
        {
            Vector3 a = m.P[m.T[t]], b = m.P[m.T[t + 1]], c = m.P[m.T[t + 2]];
            var fn = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (new[] { m.N[m.T[t]], m.N[m.T[t + 1]], m.N[m.T[t + 2]] }.Any(n => Vector3.Dot(n, fn) < 0.985f)) bad++;
        }
        Console.WriteLine($"{name}: {m.T.Count / 3} triangles, {bad} with a vertex normal over 10 degrees off the face");

        // One shoe: game x from -0.25 to -0.02 (the build's +x half, turned), z across the pitch.
        float x0 = -0.255f, x1 = -0.015f, z0 = -0.12f, z1 = 0.12f;
        int W = 2400, H = (int)(W * (z1 - z0) / (x1 - x0));
        using var bmp = new Bitmap(W, H);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(32, 36, 46));
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var tris = Enumerable.Range(0, m.T.Count / 3).Select(i => (m.P[m.T[3 * i]], m.P[m.T[3 * i + 1]], m.P[m.T[3 * i + 2]]))
            .Where(q => Vector3.Cross(q.Item2 - q.Item1, q.Item3 - q.Item1).Y * s > 0f)
            .OrderBy(q => s * (q.Item1.Y + q.Item2.Y + q.Item3.Y));
        PointF P(Vector3 p) => new((p.X - x0) / (x1 - x0) * W, (p.Z - z0) / (z1 - z0) * H);
        var light = Vector3.Normalize(new Vector3(0.4f, s * 1f, 0.5f));
        using var pen = new Pen(Color.FromArgb(200, 10, 10, 10), 1f);
        foreach (var (a, b, c) in tris)
        {
            var fn = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            int v = (int)(60 + 170 * MathF.Max(0f, Vector3.Dot(fn, light)));
            var pts = new[] { P(a), P(b), P(c) };
            using var br = new SolidBrush(Color.FromArgb(v, v, v));
            g.FillPolygon(br, pts);
            g.DrawPolygon(pen, pts);
        }
        Directory.CreateDirectory(Path.Combine(outDir, "tracks"));
        string file = Path.Combine(outDir, "tracks", $"{name}-wire-{side}.png");
        bmp.Save(file);
        Console.WriteLine("written to " + file);
    }
}
