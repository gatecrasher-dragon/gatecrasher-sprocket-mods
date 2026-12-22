using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender
{
    /// <summary>
    /// Every unique ammunition model in one picture, standing nose up in a row at one scale, and a table of
    /// each model's length and width (to check an edit has not changed them).
    /// Run: dotnet run -c Release -- [out folder] shell-lineup | shell-lineup-clay | shell-dims
    /// </summary>
    internal static class ShellLineup
    {
        static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528"), Text = V.Hex("e8e8e8"), Sub = V.Hex("a8adb2");

        internal static readonly (string Label, string Key)[] Models =
        {
            ("AP", "shell-ap"), ("APHE", "shell-aphe"), ("APC", "shell-apc"), ("APC-HE", "shell-apche"),
            ("APCBC", "shell-apcbc"), ("APCBC-HE", "shell-apcbche"), ("HE", "shell-he"), ("HEAT", "shell-heat"),
            ("HEAT-FS", "shell-heatfs"), ("APCR", "shell-apcr"), ("APDS", "rack-apds"), ("APDS CORE", "shell-apds"),
            ("APFSDS", "rack-apfsds"), ("APFSDS ROD", "shell-apfsds"), ("2P CASED", "rack-apfsds-twopiece"), ("2P BAG", "rack-apfsds-twopiece-bag"),
            ("CASE", "case:5"), ("NECKED", "case-necked:5"), ("CHARGE", "charge:4"), ("BAG", "bag:3"),
            ("APHE SLUG", "shell-aphe-slug"), ("BENT ROD", "shell-apfsds-bent"),
        };

        static Mesh Build(string key)
        {
            var m = new Mesh { Name = key };
            if (!RackKeys.Build(key, m)) throw new InvalidOperationException("not built: " + key);
            return m;
        }

        /// <summary>Length along the axis and the widest diameter, in calibres.</summary>
        internal static (double X0, double X1, double Dia) Dims(Mesh m)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, r = 0;
            foreach (var t in m.Tris)
                foreach (var v in new[] { t.A, t.B, t.C })
                {
                    x0 = Math.Min(x0, v.P.X); x1 = Math.Max(x1, v.P.X);
                    r = Math.Max(r, Math.Sqrt(v.P.Y * v.P.Y + v.P.Z * v.P.Z));
                }
            return (x0, x1, 2 * r);
        }

        public static void PrintDims(string outDir)
        {
            Mesh.Clay = true;
            var lines = new List<string>();
            foreach (var (label, key) in Models)
            {
                var m = Build(key);
                var (x0, x1, d) = Dims(m);
                lines.Add(string.Format(CultureInfo.InvariantCulture, "{0,-26} from {1,7:0.0000} to {2,7:0.0000}  length {3,7:0.0000}  width {4,6:0.0000}  triangles {5}", key, x0, x1, x1 - x0, d, m.Tris.Count));
            }
            Directory.CreateDirectory(outDir);
            string path = Path.Combine(outDir, "shell-dims.txt");
            File.WriteAllLines(path, lines);
            foreach (var l in lines) Console.WriteLine(l);
            Console.WriteLine("written to " + path);
        }

        /// <summary>The model standing nose up (its axis x becomes y), as a mesh for the lit renderer.</summary>
        internal static LitMesh StandingOf(Mesh m) => Standing(m);
        static LitMesh Standing(Mesh m)
        {
            var o = new LitMesh(); int mat = 0;
            Vector3 Turn(V v) => new Vector3((float)-v.Y, (float)v.X, (float)v.Z);
            void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc)
            {
                o.P.Add(a); o.P.Add(b); o.P.Add(c); o.N.Add(na); o.N.Add(nb); o.N.Add(nc); o.UV.Add(ua); o.UV.Add(ub); o.UV.Add(uc); o.Material.Add(mat);
            }
            for (int ti = 0; ti < m.Tris.Count; ti++)
            {
                var t = m.Tris[ti];
                mat = !Mesh.Clay && m.SharedTri[ti] ? 1 : 0;
                Vector3 a = Turn(t.A.P), b = Turn(t.B.P), c = Turn(t.C.P);
                Vector3 face = Vector3.Cross(b - a, c - a);
                if (face.LengthSquared() < 1e-14f) continue;
                face = Vector3.Normalize(face);
                Vector3 na = Turn(t.A.N), nb = Turn(t.B.N), nc = Turn(t.C.N);
                Vector2 ua = new((float)t.A.U, (float)t.A.W), ub = new((float)t.B.U, (float)t.B.W), uc = new((float)t.C.U, (float)t.C.W);
                Vector3 sum = na + nb + nc;
                if (sum.LengthSquared() < 1e-8f)
                {
                    // No normals given: flat, drawn from both sides.
                    Add(a, b, c, face, face, face, ua, ub, uc);
                    Add(a, c, b, -face, -face, -face, ua, uc, ub);
                    continue;
                }
                Vector3 N(Vector3 n) => n.LengthSquared() < 1e-8f ? Vector3.Normalize(sum) : Vector3.Normalize(n);
                if (Vector3.Dot(face, sum) >= 0f) Add(a, b, c, N(na), N(nb), N(nc), ua, ub, uc);
                else Add(a, c, b, N(na), N(nc), N(nb), ua, uc, ub);
            }
            return o;
        }

        /// <summary>The model's painted atlas as a material (colour as painted, relief, metal and smoothness).</summary>
        static LitMaterial Painted(Mesh m)
        {
            m.PadAtlas();
            int w = m.Atlas.W, h = Math.Max(1, m.UsedHeight);
            var mat = new LitMaterial { Name = m.Name, W = w, H = h, Colour = new Vector4[w * h], Surface = new Vector4[w * h], VScale = (float)m.Atlas.H / h };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * m.Atlas.W + x;
                    V c = m.Atlas.Px[i];
                    mat.Colour[y * w + x] = new Vector4(LitRenderer.Linear((float)c.X), LitRenderer.Linear((float)c.Y), LitRenderer.Linear((float)c.Z), 1f);
                    V n = m.NormalAt(x, y);
                    mat.Surface[y * w + x] = new Vector4((float)n.X, (float)n.Y, m.MetalMap != null ? m.MetalMap[i] : 0f, m.SmoothMap != null ? m.SmoothMap[i] : 0.3f);
                }
            return mat;
        }

        /// <summary>The shared ammunition sheet as a material.</summary>
        static LitMaterial SharedSheet()
        {
            AmmoAtlas.Build();
            int s = AmmoAtlas.Size;
            var mat = new LitMaterial { Name = "ammunition", W = s, H = s, Colour = new Vector4[s * s], Surface = new Vector4[s * s] };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int i = y * s + x;
                    V c = AmmoAtlas.Colour[i];
                    mat.Colour[i] = new Vector4(LitRenderer.Linear((float)c.X), LitRenderer.Linear((float)c.Y), LitRenderer.Linear((float)c.Z), 1f);
                    V n = AmmoAtlas.NormalAt(x, y);
                    mat.Surface[i] = new Vector4((float)n.X, (float)n.Y, AmmoAtlas.Metal[i], AmmoAtlas.Smooth[i]);
                }
            return mat;
        }

        public static void Run(string outDir, bool clay) => Run(outDir, clay, Models, "AMMUNITION MODELS, ONE SCALE", clay ? "shell-lineup-clay.png" : "shell-lineup.png");

        public static void Run(string outDir, bool clay, (string Label, string Key)[] Models, string title, string file)
        {
            Mesh.Clay = clay;
            Mesh.Layered = false;
            Directory.CreateDirectory(outDir);
            const int cellW = 180, cellH = 860, top = 64, label = 44;
            const float tallest = 7.2f;   // calibres: every model is drawn at one scale
            var sheet = new Image(Models.Length * cellW, top + cellH + label);
            sheet.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
            Font.Draw(sheet, $"{title} ({(clay ? "SHAPE REVIEW" : "TEXTURED")})", 20, 18, 4, Text);
            var clayMat = new[] { LitMaterial.Flat("clay", 0.40f, 0.39f, 0.36f, 0f, 0.35f) };
            var sheetMat = clay ? null : SharedSheet();
            if (!clay)
            {
                var tex = new Image(AmmoAtlas.Size, AmmoAtlas.Strips.Length * AmmoAtlas.Pitch);
                for (int i = 0; i < tex.Px.Length; i++) tex.Px[i] = AmmoAtlas.Colour[i];
                tex.Save(Path.Combine(outDir, "ammo-sheet-colour.png"));
            }
            for (int i = 0; i < Models.Length; i++)
            {
                var (name, key) = Models[i];
                var m = Build(key);
                var mesh = Standing(m);
                var mats = clay ? clayMat : new[] { m.SharedTri.Contains(false) ? Painted(m) : clayMat[0], sheetMat };
                if (!clay) Console.WriteLine($"  own texture: {(m.SharedTri.Contains(false) ? m.UsedHeight + " rows" : "none")}");
                var view = new LitView(new Vector3(0.35f, 0.32f, 1f), 1f, new Vector3(0f, 3.15f, 0f));
                var img = LitRenderer.Render(mesh, mats, view, cellW, cellH, BgTop, BgBottom, 3.76f);
                sheet.Blit(img, i * cellW, top);
                Font.Draw(sheet, name, i * cellW + 8, top + cellH + 12, 2, i % 2 == 0 ? Text : Sub);
                Console.WriteLine($"rendered {key}");
            }
            string path = Path.Combine(outDir, file);
            sheet.Save(path);
            Console.WriteLine("written to " + path);
        }
    }
}
