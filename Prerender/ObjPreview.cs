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

    /// <summary>A 32-bit BMP as written by tools\bundlemesh (bottom row first, as Unity stores it): RGBA, 0..1.</summary>
    static (int W, int H, Vector4[] Px) Bmp(string path)
    {
        var b = File.ReadAllBytes(path);
        int w = BitConverter.ToInt32(b, 18), h = BitConverter.ToInt32(b, 22);
        var px = new Vector4[w * h];
        for (int i = 0; i < px.Length; i++)
            px[i] = new Vector4(b[54 + 4 * i + 2], b[54 + 4 * i + 1], b[54 + 4 * i], b[54 + 4 * i + 3]) / 255f;
        return (w, h, px);
    }

    /// <summary>
    /// The vanilla mesh with its own maps, to read its details: base colour; the paint mask (DPM blue: paint shown
    /// olive, the rest as its base colour, so rubber and bare metal stand out); metal (ARM blue) and grime (DPM red).
    /// Run: objtex [out] [title] [obj] [texture folder] [texture prefix]. Maps: prefix_BaseColour, _ARM, _DPM or _DPMask.
    /// </summary>
    public static void RunTextured(string outDir, string title, string obj, string texDir, string prefix)
    {
        string Map(params string[] names)
        {
            foreach (var n in names) foreach (var f in Directory.GetFiles(texDir, "*.bmp"))
                if (Path.GetFileNameWithoutExtension(f).Equals(prefix + "_" + n, StringComparison.OrdinalIgnoreCase)) return f;
            throw new FileNotFoundException($"{prefix}_{names[0]} in {texDir}");
        }
        var (bw, bh, bas) = Bmp(Map("BaseColour"));
        var (aw, ah, arm) = Bmp(Map("ARM"));
        var (dw, dh, dpm) = Bmp(Map("DPM", "DPMask"));
        Vector4 At(int w, int h, Vector4[] px, float u, float v)
        {
            int x = Math.Clamp((int)(u * w), 0, w - 1), y = Math.Clamp((int)(v * h), 0, h - 1);
            return px[y * w + x];
        }
        // All maps resampled to one 1024 grid, so one material can mix them.
        const int N = 1024;
        LitMaterial Make(string name, Func<float, float, (Vector3 Col, float Metal, float Smooth)> f)
        {
            var m = new LitMaterial { Name = name, W = N, H = N, Colour = new Vector4[N * N], Surface = new Vector4[N * N] };
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N, v = (y + 0.5f) / N;
                    var (c, me, sm) = f(u, v);
                    m.Colour[y * N + x] = new Vector4(c, 1f);
                    m.Surface[y * N + x] = new Vector4(0f, 0f, me, sm);
                }
            return m;
        }
        Vector3 Lin(Vector4 s) => new(LitRenderer.Linear(s.X), LitRenderer.Linear(s.Y), LitRenderer.Linear(s.Z));
        var olive = new Vector3(LitRenderer.Linear(0.36f), LitRenderer.Linear(0.38f), LitRenderer.Linear(0.27f));
        var baseM = Make("base", (u, v) => { var a = At(aw, ah, arm, u, v); return (Lin(At(bw, bh, bas, u, v)), a.Z, 1f - a.Y); });
        var paintM = Make("paint", (u, v) =>
        {
            float pm = At(dw, dh, dpm, u, v).Z; var a = At(aw, ah, arm, u, v);
            return (Vector3.Lerp(Lin(At(bw, bh, bas, u, v)), olive, pm), a.Z * (1f - pm), 1f - a.Y);
        });
        var metalM = Make("metal", (u, v) => { float me = At(aw, ah, arm, u, v).Z; return (new Vector3(0.05f + 0.6f * me), 0f, 0.3f); });
        var grimeM = Make("grime", (u, v) => { float g = At(dw, dh, dpm, u, v).X; return (Vector3.Lerp(new Vector3(0.55f), new Vector3(0.20f, 0.07f, 0.01f), g), 0f, 0.3f); });

        var mesh = new LitMesh();
        var p = new List<Vector3>(); var n = new List<Vector3>(); var t2 = new List<Vector2>();
        foreach (var line in File.ReadLines(obj))
        {
            var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            float F(int i) => float.Parse(t[i], CultureInfo.InvariantCulture);
            if (t[0] == "v") p.Add(new Vector3(F(1), F(2), F(3)));
            else if (t[0] == "vn") n.Add(new Vector3(F(1), F(2), F(3)));
            else if (t[0] == "vt") t2.Add(new Vector2(F(1), F(2)));
            else if (t[0] == "f")
            {
                int I(int i) => int.Parse(t[i].Split('/')[0]) - 1;
                foreach (int k in new[] { I(1), I(3), I(2) })
                {
                    var q = p[k]; mesh.P.Add(new Vector3(-q.X, q.Y, q.Z));
                    var nn = n.Count > k ? n[k] : Vector3.UnitY; mesh.N.Add(new Vector3(-nn.X, nn.Y, nn.Z));
                    mesh.UV.Add(t2.Count > k ? t2[k] : Vector2.Zero);
                }
                mesh.Material.Add(0);
            }
        }
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var q in mesh.P) { lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
        var mid = (lo + hi) * 0.5f;
        float r = Vector3.Distance(lo, hi) * 0.62f;
        LitView L(float x, float y, float z) => new(new Vector3(x, y, z), 1f, mid);
        Image R(LitMaterial m, LitView view) => LitRenderer.Render(mesh, new[] { m }, view, 700, 560, BgTop, BgBottom, r);
        var front = L(0.8f, 0.5f, 1f); var back = L(-0.8f, 0.4f, -1f);
        var cells = new List<(string, string, Image)>
        {
            ("base colour", "front", R(baseM, front)), ("base colour", "back", R(baseM, back)),
            ("paint mask", "olive = painted; the rest unpainted", R(paintM, front)), ("paint mask", "back", R(paintM, back)),
            ("metal", "ARM blue: bright = metal", R(metalM, front)), ("grime", "DPM red: brown = dirt first", R(grimeM, front)),
        };
        Directory.CreateDirectory(Path.Combine(outDir, "vanilla"));
        string path = Path.Combine(outDir, "vanilla", title + "-textured.png");
        LitRenderer.Sheet(path, title + " (vanilla mesh, its own maps)", cells, 3);
        Console.WriteLine("written to " + path);
    }
}
