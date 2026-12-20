using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender;

/// <summary>Lit views of OBJ files (vanilla meshes exported by tools\bundlemesh), for reference. Run: obj [out] [title] [files...]</summary>
static class ObjPreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");

    public static void Run(string outDir, string title, IEnumerable<string> files)
    {
        var mats = new[] { LitMaterial.Flat("vanilla", 0.45f, 0.46f, 0.44f, 0f, 0.4f), LitMaterial.Flat("vanilla 2", 0.30f, 0.33f, 0.36f, 0.3f, 0.5f) };
        var mesh = new LitMesh();
        int matIndex = 0;
        foreach (var f in files)
        {
            var p = new List<Vector3>(); var n = new List<Vector3>();
            foreach (var line in File.ReadLines(f))
            {
                var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 0) continue;
                float F(int i) => float.Parse(t[i], CultureInfo.InvariantCulture);
                if (t[0] == "v") p.Add(new Vector3(F(1), F(2), F(3)));
                else if (t[0] == "vn") n.Add(new Vector3(F(1), F(2), F(3)));
                else if (t[0] == "g") matIndex = 1 - matIndex;
                else if (t[0] == "f")
                {
                    int I(int i) => int.Parse(t[i].Split('/')[0]) - 1;
                    // Unity is left-handed: flip x, which also flips the winding back.
                    foreach (int k in new[] { I(1), I(3), I(2) })
                    {
                        var q = p[k]; mesh.P.Add(new Vector3(-q.X, q.Y, q.Z));
                        var nn = n.Count > k ? n[k] : Vector3.UnitY; mesh.N.Add(new Vector3(-nn.X, nn.Y, nn.Z));
                        mesh.UV.Add(Vector2.Zero);
                    }
                    mesh.Material.Add(matIndex);
                }
            }
        }
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var q in mesh.P) { lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
        var mid = (lo + hi) * 0.5f;
        float r = Vector3.Distance(lo, hi) * 0.62f;
        string dims = $"{hi.X - lo.X:0.000} x {hi.Y - lo.Y:0.000} x {hi.Z - lo.Z:0.000} m, {mesh.Material.Count} triangles";
        LitView L(float x, float y, float z) => new(new Vector3(x, y, z), 1f, mid);
        var cells = new List<(string, string, Image)>
        {
            ("view 1", dims, LitRenderer.Render(mesh, mats, L(0.8f, 0.5f, 1f), 900, 560, BgTop, BgBottom, r)),
            ("view 2", "", LitRenderer.Render(mesh, mats, L(-0.8f, 0.4f, -1f), 900, 560, BgTop, BgBottom, r)),
            ("view 3", "", LitRenderer.Render(mesh, mats, L(1f, -0.3f, -0.6f), 900, 560, BgTop, BgBottom, r)),
            ("side", "", LitRenderer.Render(mesh, mats, L(1f, 0.05f, 0.02f), 900, 560, BgTop, BgBottom, r)),
        };
        Directory.CreateDirectory(Path.Combine(outDir, "vanilla"));
        string path = Path.Combine(outDir, "vanilla", title + ".png");
        LitRenderer.Sheet(path, title + " (vanilla mesh)", cells, 2);
        Console.WriteLine("written to " + path);
    }
}
