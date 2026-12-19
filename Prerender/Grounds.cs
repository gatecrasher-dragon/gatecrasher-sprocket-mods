using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Prerender.Lit;

namespace Prerender.Grounds
{
    /// <summary>
    /// Ground texture sets side by side: each a lit, displaced patch seen from a standing tank's height and from above,
    /// plus its maps. Usage: Prerender.exe &lt;sheet.png&gt; grounds &lt;folder&gt;[=metres] ... (metres per repeat; default the
    /// folder's size.txt, else 2.5).
    /// </summary>
    internal static class GroundPreview
    {
        const int S = 384;       // texels per side, as previewed
        const int Grid = 120;    // patch vertices per side
        const float Patch = 6f;  // metres

        public static void Run(string sheet, IList<string> folders)
        {
            var cells = new List<(string, string, Image)>();
            foreach (var arg in folders)
            {
                string dir = arg; float metres = 0f;
                int eq = arg.LastIndexOf('=');
                if (eq > 2) { dir = arg.Substring(0, eq); metres = float.Parse(arg.Substring(eq + 1), System.Globalization.CultureInfo.InvariantCulture); }
                if (metres <= 0f)
                {
                    string st = Path.Combine(dir, "size.txt");
                    metres = File.Exists(st) && float.TryParse(File.ReadAllText(st).Trim().TrimStart('﻿'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 2.5f;
                }
                string name = Path.GetFileName(dir.TrimEnd('\\', '/'));
                var (mat, height) = Load(dir, name);
                var mesh = PatchMesh(height, metres);
                V top = V.Hex("a9bccd"), bottom = V.Hex("5d6670");
                var low = LitRenderer.Render(mesh, new[] { mat }, new LitView(new Vector3(0f, 0.32f, -1f), 1.5f), 520, 360, top, bottom);
                var high = LitRenderer.Render(mesh, new[] { mat }, new LitView(new Vector3(0.15f, 1f, -0.35f), 1.15f), 360, 360, top, bottom);
                cells.Add((name, $"{metres:0.##} m repeat, low view", low));
                cells.Add((name, "from above", high));
                cells.Add((name, "colour / normal / mask", LitRenderer.Maps(mat, 160)));
            }
            LitRenderer.Sheet(sheet, "Ground sets: " + string.Join(", ", folders.Select(f => Path.GetFileName(f.Split('=')[0].TrimEnd('\\', '/')))), cells, 3);
            Console.WriteLine("wrote " + sheet);
        }

        static string Find(string dir, params string[] keys) =>
            Directory.GetFiles(dir).FirstOrDefault(f => keys.Any(k => Path.GetFileNameWithoutExtension(f).EndsWith(k, StringComparison.OrdinalIgnoreCase)));

        static (LitMaterial, float[]) Load(string dir, string name)
        {
            byte[] Get(string file) => file == null ? null : Road.RoadProps.Bytes(Road.RoadProps.Scaled(file, S));
            var col = Get(Find(dir, "_Color"));
            var nor = Get(Find(dir, "_NormalGL"));
            var rou = Get(Find(dir, "_Roughness"));
            var ao = Get(Find(dir, "_AmbientOcclusion"));
            var dis = Get(Find(dir, "_Displacement"));
            var m = new LitMaterial { Name = name, W = S, H = S, Colour = new Vector4[S * S], Surface = new Vector4[S * S], Occlusion = new float[S * S] };
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int i = ((S - 1 - y) * S + x) * 4, o = y * S + x; // image rows run down, v runs up
                    m.Colour[o] = new Vector4(LitRenderer.Linear(col[i + 2] / 255f), LitRenderer.Linear(col[i + 1] / 255f), LitRenderer.Linear(col[i] / 255f), 1f);
                    float nx = nor == null ? 0f : nor[i + 2] / 127.5f - 1f, ny = nor == null ? 0f : nor[i + 1] / 127.5f - 1f;
                    float smooth = rou == null ? 0.2f : 1f - rou[i + 2] / 255f;
                    m.Surface[o] = new Vector4(nx, ny, 0f, smooth);
                    m.Occlusion[o] = ao == null ? 1f : ao[i + 2] / 255f;
                    h[o] = dis == null ? 0.5f : dis[i + 2] / 255f;
                }
            return (m, h);
        }

        /// <summary>A 6 m square, displaced up to 6 cm, uv in repeats of the set's size.</summary>
        static LitMesh PatchMesh(float[] height, float metres)
        {
            var mesh = new LitMesh();
            Vector3 P(int gx, int gz, out Vector2 uv)
            {
                float x = (gx / (float)Grid - 0.5f) * Patch, z = (gz / (float)Grid - 0.5f) * Patch;
                uv = new Vector2(x / metres, z / metres);
                float u = uv.X - MathF.Floor(uv.X), v = uv.Y - MathF.Floor(uv.Y);
                int tx = Math.Clamp((int)(u * S), 0, S - 1), ty = Math.Clamp((int)(v * S), 0, S - 1);
                return new Vector3(x, (height[ty * S + tx] - 0.5f) * 0.06f, z);
            }
            for (int gz = 0; gz < Grid; gz++)
                for (int gx = 0; gx < Grid; gx++)
                {
                    var a = P(gx, gz, out var ua); var b = P(gx + 1, gz, out var ub); var c = P(gx + 1, gz + 1, out var uc); var d = P(gx, gz + 1, out var ud);
                    foreach (var (p, q, r, up, uq, ur) in new[] { (a, d, c, ua, ud, uc), (a, c, b, ua, uc, ub) })
                    {
                        var n = Vector3.Normalize(Vector3.Cross(q - p, r - p));
                        if (n.Y < 0f) n = -n;
                        mesh.P.Add(p); mesh.P.Add(q); mesh.P.Add(r);
                        mesh.N.Add(n); mesh.N.Add(n); mesh.N.Add(n);
                        mesh.UV.Add(up); mesh.UV.Add(uq); mesh.UV.Add(ur);
                        mesh.Material.Add(0);
                    }
                }
            return mesh;
        }
    }
}
