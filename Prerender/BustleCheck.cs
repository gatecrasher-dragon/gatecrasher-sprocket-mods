using System;
using System.Collections.Generic;
using System.Numerics;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using BM = ModuleOverhaul.Models.BustleModel;

/// <summary>
/// Collision check for the bustle autoloader's loading tray: poses every tray stage through its swing (stowed, swinging
/// down retracted, running out at the loading angle) and tests its triangles against the frame's fixed geometry. Contact
/// at the hinge knuckle (stage 0 is carried on it) is not counted.
/// </summary>
internal static class BustleCheck
{
    internal static void Run()
    {
        var cases = new (string Name, float Cal, float Proj, float Charge)[] { ("57 x 550", 0.057f, 0.171f, 0.55f), ("120 x 570", 0.12f, 0.36f, 0.57f), ("152 x 700", 0.152f, 0.5f, 0.7f), ("250 x 1000", 0.25f, 0.75f, 1.0f), ("40 x 300", 0.04f, 0.12f, 0.3f) };
        int bad = 0;
        foreach (var c in cases)
            foreach (float tray in new[] { 0.42f, 0.75f, 1.1f, 1.6f })
            {
                var r = new AL.Round { Cal = c.Cal, Proj = c.Proj, Charge = c.Charge };
                var m = BM.BuildRig(r, Box(r), tray, out var info);
                if (info.Count == 0) { Console.WriteLine($"{c.Name} tray {tray}: no loop"); continue; }
                int tris = m.T.Count / 3;
                var marks = new List<(string Part, int Tri)>(info.Marks);
                marks.Sort((a, b) => a.Tri.CompareTo(b.Tri));
                var part = new string[tris];
                for (int i = 0, k = -1; i < tris; i++) { while (k + 1 < marks.Count && marks[k + 1].Tri <= i) k++; part[i] = k < 0 ? "static" : marks[k].Part; }
                var fixedTris = new List<(Vector3, Vector3, Vector3)>();
                var trayTris = new List<(int Stage, Vector3, Vector3, Vector3)>();
                for (int i = 0; i < tris; i++)
                {
                    var a = m.P[m.T[i * 3]]; var b = m.P[m.T[i * 3 + 1]]; var d = m.P[m.T[i * 3 + 2]];
                    if (part[i] == "static") { if (Math.Max(a.Z, Math.Max(b.Z, d.Z)) < 0.06f) fixedTris.Add((a, b, d)); }
                    else if (part[i] == "tray") trayTris.Add((0, a, b, d));
                    else if (part[i].StartsWith("tray")) trayTris.Add((int.Parse(part[i].Substring(4)), a, b, d));
                }
                string worst = null; int poses = 0;
                foreach (float teDeg in new[] { -10f, 0f, 10f })
                {
                    float te = teDeg * MathF.PI / 180f;
                    var steps = new List<(float Angle, float Ext)>();
                    for (int s = 0; s <= 20; s++) steps.Add((MathF.PI * 0.5f + (te - MathF.PI * 0.5f) * s / 20f, 0f));
                    for (int s = 1; s <= 10; s++) steps.Add((te, s / 10f));
                    foreach (var (ang, ext) in steps)
                    {
                        poses++;
                        var M = new Matrix4x4[info.Stages];
                        for (int k = 0; k < info.Stages; k++)
                            M[k] = Matrix4x4.CreateTranslation(-info.TrayPivot) * Matrix4x4.CreateTranslation(0f, 0f, info.StageShift(k) * (1f - ext))
                                   * Matrix4x4.CreateRotationX(ang) * Matrix4x4.CreateTranslation(info.TrayPivot);
                        foreach (var (k, a0, b0, d0) in trayTris)
                        {
                            var a = Vector3.Transform(a0, M[k]); var b = Vector3.Transform(b0, M[k]); var d = Vector3.Transform(d0, M[k]);
                            foreach (var (p, q, s) in fixedTris)
                                if (Hit(a, b, d, p, q, s, out var at))
                                {
                                    // Stage 0 rides on the knuckle: contact within its radius of the pivot axis is the hinge itself.
                                    var rel = at - info.TrayPivot;
                                    if (k == 0 && rel.Y * rel.Y + rel.Z * rel.Z < 0.013f * 0.013f) continue;
                                    worst ??= $"stage {k} at {ang * 180f / MathF.PI:0} deg, run out {ext:0.0}: hits fixed geometry at ({at.X:0.000}, {at.Y:0.000}, {at.Z:0.000})";
                                }
                        }
                    }
                }
                if (worst != null) bad++;
                Console.WriteLine($"{c.Name}, tray {tray:0.00} m ({info.Stages} stages of {info.StageLen:0.000} m, guide {info.Guide:0.000} m): {poses} poses, " + (worst ?? "clear"));
            }
        Console.WriteLine(bad == 0 ? "Tray: all clear." : $"Tray: {bad} cases clip.");
        RoundSweep(cases);
    }

    private static Vector3 Box(AL.Round r)
    {
        float p = BM.Pitch(r), R = Math.Max(p * 0.55f, BM.Inner(r) + BM.MinSprocket + 0.005f);
        return new Vector3(2.2f, 0.024f + p + 2f * R + 0.01f, r.Charge + r.Proj + 0.25f);
    }

    /// <summary>The round itself through the whole ram, at level and at the steepest allowed angle both ways: its surface
    /// (12 lines along the case and 12 along the projectile) against the holders, links, tray stages (run out) and frame.</summary>
    private static void RoundSweep((string Name, float Cal, float Proj, float Charge)[] cases)
    {
        int bad = 0;
        foreach (var c in cases)
        {
            var r = new AL.Round { Cal = c.Cal, Proj = c.Proj, Charge = c.Charge };
            float tray = 0.6f;
            var m = BM.BuildRig(r, Box(r), tray, out var info);
            if (info.Count == 0) { Console.WriteLine($"{c.Name}: no loop"); bad++; continue; }
            float max = BM.MaxTilt(info);
            int tris = m.T.Count / 3;
            var marks = new List<(string Part, int Tri)>(info.Marks);
            marks.Sort((a, b) => a.Tri.CompareTo(b.Tri));
            var part = new string[tris];
            for (int i = 0, k = -1; i < tris; i++) { while (k + 1 < marks.Count && marks[k + 1].Tri <= i) k++; part[i] = k < 0 ? "static" : marks[k].Part; }
            string worst = null;
            foreach (float deg in new[] { 0f, max, -max })
            {
                float te = deg * MathF.PI / 180f;
                var tri = new List<(Vector3, Vector3, Vector3, string)>();
                for (int i = 0; i < tris; i++)
                {
                    string p = part[i];
                    if (p is "head" or "chainH" or "chainT") continue;
                    var M = p.StartsWith("tray") ? Matrix4x4.CreateTranslation(-info.TrayPivot) * Matrix4x4.CreateRotationX(te) * Matrix4x4.CreateTranslation(info.TrayPivot) : Matrix4x4.Identity;
                    tri.Add((Vector3.Transform(m.P[m.T[i * 3]], M), Vector3.Transform(m.P[m.T[i * 3 + 1]], M), Vector3.Transform(m.P[m.T[i * 3 + 2]], M), p));
                }
                float stroke = info.ZBase + info.Guide + tray - 0.05f;
                for (float u = 0f; u <= stroke && worst == null; u += 0.01f)
                {
                    BM.RamPath(info, u, te, out var bas, out var dir);
                    var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitX)); var up = Vector3.Cross(side, dir);
                    for (int g = 0; g < 12 && worst == null; g++)
                    {
                        float ang = g * MathF.PI / 6f;
                        var o = side * MathF.Cos(ang) + up * MathF.Sin(ang);
                        var o2 = Vector3.UnitX * MathF.Cos(ang) + Vector3.Normalize(Vector3.Cross(Vector3.UnitX, dir)) * MathF.Sin(ang);
                        float rc = AL.ChargeDia(r) * 0.5f - 0.001f, rp = r.Cal * 0.5f - 0.001f;
                        var seg = new[] { (bas + o2 * rc, bas + dir * r.Charge + o2 * rc), (bas + dir * r.Charge + o2 * rp, bas + dir * (r.Charge + r.Proj * 0.6f) + o2 * rp) };
                        foreach (var (s0, s1) in seg)
                            foreach (var (a, b, d, p) in tri)
                                if (Seg(s0, s1, a, b, d, out var at)) { worst = $"at {deg:0.0} deg, ram {u:0.00} m: round hits {p} at ({at.X:0.000}, {at.Y:0.000}, {at.Z:0.000})"; break; }
                    }
                }
            }
            if (worst != null) bad++;
            Console.WriteLine($"{c.Name}: max loading angle {max:0.0} deg, " + (worst ?? "round clear through the whole ram at 0 and both maxima"));
        }
        Console.WriteLine(bad == 0 ? "Round: all clear." : $"Round: {bad} cases clip.");
    }

    private static bool Hit(Vector3 a, Vector3 b, Vector3 c, Vector3 p, Vector3 q, Vector3 r, out Vector3 at)
    {
        if (Seg(a, b, p, q, r, out at) || Seg(b, c, p, q, r, out at) || Seg(c, a, p, q, r, out at)) return true;
        if (Seg(p, q, a, b, c, out at) || Seg(q, r, a, b, c, out at) || Seg(r, p, a, b, c, out at)) return true;
        return false;
    }

    /// <summary>Segment s0-s1 crosses triangle a b c (strictly inside, by more than a fraction of a millimetre).</summary>
    private static bool Seg(Vector3 s0, Vector3 s1, Vector3 a, Vector3 b, Vector3 c, out Vector3 at)
    {
        at = default;
        var dir = s1 - s0; var e1 = b - a; var e2 = c - a;
        var h = Vector3.Cross(dir, e2); float det = Vector3.Dot(e1, h);
        if (MathF.Abs(det) < 1e-12f) return false;
        float f = 1f / det; var sv = s0 - a;
        float u = f * Vector3.Dot(sv, h); if (u < 1e-4f || u > 1f - 1e-4f) return false;
        var qv = Vector3.Cross(sv, e1);
        float v = f * Vector3.Dot(dir, qv); if (v < 1e-4f || u + v > 1f - 1e-4f) return false;
        float t = f * Vector3.Dot(e2, qv);
        float len = dir.Length();
        if (t * len < 0.0005f || (1f - t) * len < 0.0005f) return false;
        at = s0 + dir * t;
        return true;
    }
}
