using System;
using M = ModuleOverhaul.Models;
using ModelMesh = ModuleOverhaul.Models.StereoModel.Mesh;

/// <summary>Prints each transmission model's pieces and flange face centres (the game hook puts the ports on them).</summary>
static class FlangeCheck
{
    static System.Numerics.Vector3 Face(ModelMesh m, int kind, int axis, float sign, out int count)
    {
        float best = float.MinValue; count = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            System.Numerics.Vector3 sum = default;
            for (int p = 0; p < m.Marks.Count; p++)
            {
                if (m.Marks[p].Kind != kind) continue;
                int vEnd = p + 1 < m.Marks.Count ? m.Marks[p + 1].V : m.P.Count;
                for (int v = m.Marks[p].V; v < vEnd; v++)
                {
                    var q = m.P[v]; float t = sign * (axis == 0 ? q.X : axis == 1 ? q.Y : q.Z);
                    if (pass == 0) { if (t > best) best = t; } else if (t > best - 0.0005f) { sum += q; count++; }
                }
            }
            if (pass == 1 && count > 0) return sum / count;
        }
        return default;
    }

    public static void Run()
    {
        foreach (var (name, build, lon, inline) in new (string, Func<int, ModelMesh>, bool, bool)[] {
            ("vanilla lon", M.GearboxVanillaModel.AssembleLongitudinal, true, false), ("vanilla tra", M.GearboxVanillaModel.AssembleTransverse, false, false),
            ("dd transverse", M.GearboxTransverseModel.Assemble, false, false), ("cvt", M.GearboxCvtModel.Assemble, false, false), ("dd inline", M.GearboxInlineModel.Assemble, false, true) })
            foreach (int n in new[] { 1, 4 })
            {
                var m = build(n);
                Console.WriteLine($"== {name}, {n} gears: {m.P.Count} verts, {m.T.Count / 3} tris, {m.Marks.Count} pieces");
                bool closed = true; int sv = -1;
                for (int p = 0; p < m.Marks.Count; p++)
                {
                    int vEnd = p + 1 < m.Marks.Count ? m.Marks[p + 1].V : m.P.Count, tEnd = p + 1 < m.Marks.Count ? m.Marks[p + 1].T : m.T.Count;
                    for (int t = m.Marks[p].T; t < tEnd; t++) if (m.T[t] < m.Marks[p].V || m.T[t] >= vEnd) closed = false;
                    if (m.Marks[p].Kind == 1) { if (sv < 0) sv = vEnd - m.Marks[p].V; else if (sv != vEnd - m.Marks[p].V) closed = false; }
                    System.Numerics.Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                    for (int v = m.Marks[p].V; v < vEnd; v++) { lo = System.Numerics.Vector3.Min(lo, m.P[v]); hi = System.Numerics.Vector3.Max(hi, m.P[v]); }
                    if (m.Marks[p].Kind != 1 || p < 3) Console.WriteLine($"   piece kind {m.Marks[p].Kind}: {vEnd - m.Marks[p].V} verts, {lo:0.000} .. {hi:0.000}");
                }
                Console.WriteLine($"   pieces self-contained and sections equal: {closed}; first mark at vertex {m.Marks[0].V}");
                Console.WriteLine($"   input face {Face(m, 0, 2, -1f, out int c0):0.0000} ({c0} verts)");
                if (lon) Console.WriteLine($"   output face {Face(m, 2, 2, 1f, out int c1):0.0000} ({c1})");
                else Console.WriteLine($"   low face {Face(m, 2, 0, -1f, out int c2):0.0000} ({c2}), high face {Face(m, inline ? 2 : 3, 0, 1f, out int c3):0.0000} ({c3})");
            }
    }
}
