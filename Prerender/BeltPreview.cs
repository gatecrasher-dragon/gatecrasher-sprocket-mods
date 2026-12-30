using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using AmmoOverhaul.Belts;
using Prerender.Lit;

namespace Prerender;

/// <summary>
/// Check sheet for the ammo box belt (AmmoOverhaul\BeltPath.cs): the same four box positions beside a stand-in
/// autocannon, for four round sizes, so the limits show (a belt that fits a 20 mm round fails for a 57 mm one in the
/// same space). Box, gun and links are plain stand-ins; rounds of a belt that does not fit are drawn red.
/// Gun frame: bore along +z, y up, feed port on the left (-x) side or on top.
/// </summary>
static class BeltPreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "belt");
        Directory.CreateDirectory(o);
        var mats = new List<LitMaterial>
        {
            LitMaterial.Flat("gun", 0.16f, 0.17f, 0.18f, 0.7f, 0.45f),
            LitMaterial.Flat("box", 0.27f, 0.31f, 0.20f, 0f, 0.35f),
            LitMaterial.Flat("brass", 0.72f, 0.55f, 0.24f, 0.9f, 0.55f),
            LitMaterial.Flat("projectile", 0.20f, 0.21f, 0.22f, 0.6f, 0.4f),
            LitMaterial.Flat("link", 0.42f, 0.43f, 0.44f, 0.9f, 0.4f),
            LitMaterial.Flat("no fit", 0.75f, 0.12f, 0.10f, 0f, 0.4f),
            LitMaterial.Flat("plate", 0.45f, 0.47f, 0.50f, 0.8f, 0.4f),
        };
        // Calibre (m), rim diameter, whole round length.
        var rounds = new (string Name, float Cal, float Dia, float Len)[]
        {
            ("20 x 102", 0.020f, 0.0295f, 0.168f), ("30 x 170", 0.030f, 0.0425f, 0.285f),
            ("40 x 365", 0.040f, 0.062f, 0.534f), ("57 x 348", 0.057f, 0.072f, 0.536f),
        };
        // Each case: the boxes (bottom centre, round axis) and a plate in the way, if any (centre, half size).
        var L = Vector3.UnitZ;
        var cases = new (string Name, (Vector3 At, Vector3 Axis)[] Boxes, (Vector3 C, Vector3 H)? Plate)[]
        {
            ("box beside, below", new[] { (new Vector3(-0.42f, -0.55f, 0f), L) }, null),
            ("box underneath", new[] { (new Vector3(0f, -0.75f, 0f), L) }, null),
            ("box turned", new[] { (new Vector3(-0.50f, -0.55f, 0f), Vector3.UnitX) }, null),
            ("box set back", new[] { (new Vector3(-0.42f, -0.55f, -0.55f), L) }, null),
            ("two boxes", new[] { (new Vector3(-0.42f, -0.55f, 0f), L), (new Vector3(0.42f, -0.55f, 0f), L) }, null),
            ("plate in the way", new[] { (new Vector3(-0.42f, -0.55f, 0f), L) }, (new Vector3(-0.30f, -0.12f, 0f), new Vector3(0.16f, 0.006f, 0.45f))),
        };
        var sheet = new List<(string, string, Image)>();
        foreach (var c in cases)
            foreach (var rd in rounds)
            {
                var m = new LitMesh();
                float k = rd.Cal / 0.030f;
                // Everything a belt must stay clear of: (centre, x, y, z, half size).
                var solids = new List<(Vector3 C, Vector3 X, Vector3 Y, Vector3 Z, Vector3 H)>();
                // Stand-in gun: breech block, barrel stub.
                Vector3 bh = new Vector3(0.075f, 0.085f, 0.21f) * MathF.Max(0.8f, k);
                Box(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, bh, 0);
                solids.Add((Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, bh));
                Lathe(m, new Vector3(0, 0, bh.Z), Vector3.UnitZ, new[] { (0f, rd.Cal * 1.6f), (0.5f, rd.Cal * 1.3f), (0.5f, 0f) }, 0);
                solids.Add((new Vector3(0, 0, bh.Z + 0.25f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(rd.Cal * 1.6f, rd.Cal * 1.6f, 0.25f)));
                if (c.Plate is { } pl)
                {
                    Box(m, pl.C, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, pl.H, 6);
                    solids.Add((pl.C, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, pl.H));
                }
                // Ammo boxes: three rounds across, six high, mouth on top.
                var ends = new List<BeltPath.End>();
                foreach (var b in c.Boxes)
                {
                    var bz = Vector3.Normalize(b.Axis); var by = Vector3.UnitY; var bx = Vector3.Cross(by, bz);
                    Vector3 half = new Vector3(1.7f * rd.Dia, 3.3f * rd.Dia, rd.Len * 0.5f + 0.006f);
                    var boxMid = b.At + by * half.Y;
                    Box(m, boxMid, bx, by, bz, half, 1);
                    solids.Add((boxMid, bx, by, bz, half));
                    ends.Add(new BeltPath.End { Pos = boxMid + by * (half.Y + rd.Dia * 0.5f), Axis = bz, Dir = by });
                }
                var space = new BeltPath.Space
                {
                    Blocked = (a, b, rad) =>
                    {
                        foreach (var s in solids)
                            for (int i = 0; i <= 6; i++)
                            {
                                var q = Vector3.Lerp(a, b, i / 6f) - s.C;
                                if (MathF.Abs(Vector3.Dot(q, s.X)) < s.H.X + rad * 0.9f && MathF.Abs(Vector3.Dot(q, s.Y)) < s.H.Y + rad * 0.9f && MathF.Abs(Vector3.Dot(q, s.Z)) < s.H.Z + rad * 0.9f) return true;
                            }
                        return false;
                    },
                };
                string note = "";
                foreach (var box in ends)
                {
                    var res = BeltPath.SolveAround(box, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, bh.X, bh.Y, rd.Dia, rd.Len, space);
                    if (res.Valid) space.Belts.Add((res, rd.Dia, rd.Len));
                    int body = res.Valid ? 2 : 5, tip = res.Valid ? 3 : 5;
                    for (int i = 0; i < res.Rounds.Count; i++)
                    {
                        var r = res.Rounds[i];
                        var rear = r.Pos - r.Axis * (rd.Len * 0.5f);
                        float cr = rd.Dia * 0.5f, pr = rd.Cal * 0.5f, Ln = rd.Len;
                        Lathe(m, rear, r.Axis, new[] { (0f, 0f), (0f, cr), (0.60f * Ln, cr * 0.97f), (0.66f * Ln, pr * 1.02f), (0.70f * Ln, pr * 1.02f) }, body);
                        Lathe(m, rear, r.Axis, new[] { (0.70f * Ln, pr), (0.82f * Ln, pr), (0.92f * Ln, pr * 0.62f), (Ln, 0f) }, tip);
                        if (i == 0) continue;
                        var q = res.Rounds[i - 1];
                        foreach (float f in new[] { 0.14f, 0.46f })
                        {
                            Vector3 a = q.Pos + q.Axis * ((f - 0.5f) * Ln), b = r.Pos + r.Axis * ((f - 0.5f) * Ln);
                            var along = b - a; float al = along.Length();
                            if (al < 1e-5f) continue;
                            along /= al;
                            var ax = Vector3.Normalize(q.Axis + r.Axis);
                            var up = Vector3.Normalize(Vector3.Cross(along, ax));
                            Box(m, (a + b) * 0.5f + up * (cr * 0.9f), along, up, ax, new Vector3(al * 0.5f, 0.0012f, Ln * 0.045f), 4);
                        }
                    }
                    note += (note.Length > 0 ? "; " : "") + (res.Rounds.Count == 0 ? res.Why : $"{(res.Valid ? "fits" : res.Why)}, {res.Rounds.Count} rounds, at {res.Angle:0} deg");
                }
                Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                var img = LitRenderer.Render(m, mats, new LitView(new Vector3(-0.75f, 0.42f, 0.62f), 1f, (lo + hi) * 0.5f), 560, 430, BgTop, BgBottom, (hi - lo).Length() * 0.5f);
                sheet.Add(($"{rd.Name}, {c.Name}", note, img));
                Console.WriteLine($"{rd.Name}, {c.Name}: {note}");
            }
        string path = Path.Combine(o, "belt_paths.png");
        LitRenderer.Sheet(path, "Ammo box belt: six layouts, four round sizes (red = does not fit)", sheet, 4);
        Console.WriteLine("written to " + path);
    }

    internal static void Tri(LitMesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, int mat)
    {
        m.P.Add(a); m.P.Add(b); m.P.Add(c); m.N.Add(na); m.N.Add(nb); m.N.Add(nc);
        m.UV.Add(Vector2.Zero); m.UV.Add(Vector2.Zero); m.UV.Add(Vector2.Zero); m.Material.Add(mat);
    }

    /// <summary>A box by its centre, three unit axes and half sizes.</summary>
    internal static void Box(LitMesh m, Vector3 c, Vector3 x, Vector3 y, Vector3 z, Vector3 h, int mat)
    {
        void Face(Vector3 n, Vector3 u, Vector3 v, float hn, float hu, float hv)
        {
            if (Vector3.Dot(Vector3.Cross(u, v), n) < 0f) { (u, v) = (v, u); (hu, hv) = (hv, hu); }
            Vector3 o = c + n * hn, a = o - u * hu - v * hv, b = o + u * hu - v * hv, d = o + u * hu + v * hv, e = o - u * hu + v * hv;
            Tri(m, a, b, d, n, n, n, mat); Tri(m, a, d, e, n, n, n, mat);
        }
        Face(x, y, z, h.X, h.Y, h.Z); Face(-x, y, z, h.X, h.Y, h.Z);
        Face(y, z, x, h.Y, h.Z, h.X); Face(-y, z, x, h.Y, h.Z, h.X);
        Face(z, x, y, h.Z, h.X, h.Y); Face(-z, x, y, h.Z, h.X, h.Y);
    }

    /// <summary>A turned shape: profile points (distance along the axis, radius) swept round the axis from origin.</summary>
    internal static void Lathe(LitMesh m, Vector3 origin, Vector3 axis, (float z, float r)[] prof, int mat, int seg = 20)
    {
        axis = Vector3.Normalize(axis);
        var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var v = Vector3.Cross(axis, u);
        for (int i = 0; i + 1 < prof.Length; i++)
        {
            var (z0, r0) = prof[i]; var (z1, r1) = prof[i + 1];
            float dz = z1 - z0, dr = r1 - r0, len = MathF.Sqrt(dz * dz + dr * dr);
            if (len < 1e-7f) continue;
            float nz = -dr / len, nr = dz / len;   // outward normal of the profile edge
            for (int s = 0; s < seg; s++)
            {
                float a0 = s * MathF.Tau / seg, a1 = (s + 1) * MathF.Tau / seg;
                Vector3 d0 = u * MathF.Cos(a0) + v * MathF.Sin(a0), d1 = u * MathF.Cos(a1) + v * MathF.Sin(a1);
                Vector3 p00 = origin + axis * z0 + d0 * r0, p01 = origin + axis * z0 + d1 * r0, p10 = origin + axis * z1 + d0 * r1, p11 = origin + axis * z1 + d1 * r1;
                Vector3 n0 = d0 * nr + axis * nz, n1 = d1 * nr + axis * nz;
                if (r0 > 1e-6f) Tri(m, p00, p01, p11, n0, n1, n1, mat);
                if (r1 > 1e-6f) Tri(m, p00, p11, p10, n0, n1, n0, mat);
            }
        }
    }
}
