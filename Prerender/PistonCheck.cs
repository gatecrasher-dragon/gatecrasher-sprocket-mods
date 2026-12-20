using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModuleOverhaul.Models;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;

/// <summary>Triangle counts per piece, and for the radial a clash check of the base against every cylinder the game
/// spaces round the crank, and of neighbouring cylinders, at every count.</summary>
internal static class PistonCheck
{
    internal static void Run()
    {
        foreach (PistonEngineModel.Layout l in Enum.GetValues(typeof(PistonEngineModel.Layout)))
        {
            var s = PistonEngineModel.Build(l, PistonEngineModel.Piece.Start).T.Count / 3;
            var c = PistonEngineModel.Build(l, PistonEngineModel.Piece.Cylinder).T.Count / 3;
            var o = l == PistonEngineModel.Layout.Radial ? 0 : PistonEngineModel.Build(l, PistonEngineModel.Piece.Output).T.Count / 3;
            Console.WriteLine($"{l}: start {s}, cylinder {c}, output {o}");
            foreach (var pc in l == PistonEngineModel.Layout.Radial ? new[] { PistonEngineModel.Piece.Start, PistonEngineModel.Piece.Cylinder } : new[] { PistonEngineModel.Piece.Start, PistonEngineModel.Piece.Cylinder, PistonEngineModel.Piece.Output }) Console.WriteLine($"   {pc} by sub: " + string.Join(", ", PistonEngineModel.Build(l, pc).Sub.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        }
        var bas = Tris(PistonEngineModel.Build(PistonEngineModel.Layout.Radial, PistonEngineModel.Piece.Start), Matrix4x4.Identity);
        var cyl = PistonEngineModel.Build(PistonEngineModel.Layout.Radial, PistonEngineModel.Piece.Cylinder);
        var grid = new Grid(bas);
        for (int n = 1; n <= 9; n++)
        {
            var hits = new List<(string What, Vector3 At)>();
            for (int i = 0; i < n; i++)
            {
                var t = Matrix4x4.CreateRotationZ(-i * MathF.PI * 2f / n);
                var ct = Tris(cyl, t);
                foreach (var a in ct) foreach (var b in grid.Near(a)) if (Hit(a, b)) hits.Add(($"base sub {b.Sub} / cyl sub {a.Sub}", Unrot(Mid(a, b), t)));
                if (n > 1 && (i < n - 1 || n > 2))
                {
                    var nt = Tris(cyl, Matrix4x4.CreateRotationZ(-(i + 1) * MathF.PI * 2f / n));
                    var g2 = new Grid(nt);
                    foreach (var a in ct) foreach (var b in g2.Near(a)) if (Hit(a, b)) hits.Add(($"neighbour cyl sub {b.Sub} / cyl sub {a.Sub}", Unrot(Mid(a, b), t)));
                }
            }
            Console.WriteLine($"N={n}: {hits.Count} crossings");
            hits.RemoveAll(h => Expected(h.What, h.At));
            Console.WriteLine($"   {hits.Count} unexpected");
            foreach (var g in hits.GroupBy(h => (h.What, R(h.At))).OrderBy(g => g.Key.What).Take(40))
                Console.WriteLine($"   {g.Key.What} near {g.Key.Item2} x{g.Count()}");
        }
    }

    private static bool Expected(string w, Vector3 p) =>
        (w == "base sub 0 / cyl sub 0" && p.Y < 0.24f) || (w == "base sub 0 / cyl sub 7" && p.Y < 0.27f) ||
        w == "base sub 1 / cyl sub 8" || (w == "base sub 4 / cyl sub 4" && p.Y > 0.45f);

    private static (float, float, float) R(Vector3 p) => (MathF.Round(p.X * 20f) / 20f, MathF.Round(p.Y * 20f) / 20f, MathF.Round(p.Z * 20f) / 20f);
    private static Vector3 Mid(Tri a, Tri b) => (a.A + a.B + a.C + b.A + b.B + b.C) / 6f;
    private static Vector3 Unrot(Vector3 p, Matrix4x4 t) { Matrix4x4.Invert(t, out var inv); return Vector3.Transform(p, inv); }

    internal readonly record struct Tri(Vector3 A, Vector3 B, Vector3 C, int Sub)
    {
        internal Vector3 Lo => Vector3.Min(A, Vector3.Min(B, C));
        internal Vector3 Hi => Vector3.Max(A, Vector3.Max(B, C));
    }

    private static List<Tri> Tris(Mesh m, Matrix4x4 t)
    {
        var r = new List<Tri>(m.T.Count / 3);
        for (int i = 0; i < m.T.Count; i += 3)
            r.Add(new Tri(Vector3.Transform(m.P[m.T[i]], t), Vector3.Transform(m.P[m.T[i + 1]], t), Vector3.Transform(m.P[m.T[i + 2]], t), m.Sub[i / 3]));
        return r;
    }

    private sealed class Grid
    {
        private const float Cell = 0.03f;
        private readonly Dictionary<(int, int, int), List<Tri>> cells = new();
        internal Grid(List<Tri> tris)
        {
            foreach (var t in tris) foreach (var k in Keys(t.Lo, t.Hi)) { if (!cells.TryGetValue(k, out var l)) cells[k] = l = new(); l.Add(t); }
        }
        private static IEnumerable<(int, int, int)> Keys(Vector3 lo, Vector3 hi)
        {
            for (int x = (int)MathF.Floor(lo.X / Cell); x <= (int)MathF.Floor(hi.X / Cell); x++)
            for (int y = (int)MathF.Floor(lo.Y / Cell); y <= (int)MathF.Floor(hi.Y / Cell); y++)
            for (int z = (int)MathF.Floor(lo.Z / Cell); z <= (int)MathF.Floor(hi.Z / Cell); z++) yield return (x, y, z);
        }
        internal IEnumerable<Tri> Near(Tri a)
        {
            var seen = new HashSet<Tri>();
            foreach (var k in Keys(a.Lo, a.Hi))
                if (cells.TryGetValue(k, out var l))
                    foreach (var t in l)
                        if (seen.Add(t) && t.Lo.X <= a.Hi.X && t.Hi.X >= a.Lo.X && t.Lo.Y <= a.Hi.Y && t.Hi.Y >= a.Lo.Y && t.Lo.Z <= a.Hi.Z && t.Hi.Z >= a.Lo.Z) yield return t;
        }
    }

    /// <summary>True when an edge of either triangle passes through the other's interior (by more than a hair).</summary>
    private static bool Hit(Tri a, Tri b) =>
        Seg(a.A, a.B, b) || Seg(a.B, a.C, b) || Seg(a.C, a.A, b) || Seg(b.A, b.B, a) || Seg(b.B, b.C, a) || Seg(b.C, b.A, a);

    private static bool Seg(Vector3 p, Vector3 q, Tri t)
    {
        const float eps = 1e-4f;
        var d = q - p; var e1 = t.B - t.A; var e2 = t.C - t.A;
        var h = Vector3.Cross(d, e2); float det = Vector3.Dot(e1, h);
        if (MathF.Abs(det) < 1e-9f) return false;
        float f = 1f / det; var s = p - t.A;
        float u = f * Vector3.Dot(s, h); if (u < eps || u > 1f - eps) return false;
        var qq = Vector3.Cross(s, e1);
        float v = f * Vector3.Dot(d, qq); if (v < eps || u + v > 1f - eps) return false;
        float w = f * Vector3.Dot(e2, qq);
        return w > 0.01f && w < 0.99f;
    }
}
