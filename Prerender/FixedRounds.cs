using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender
{
    /// <summary>
    /// Fixed (one-piece) rounds assembled as the mod's racks draw them: the case, and the projectile at its full
    /// length with its tail inset into the case mouth (AmmoOverhaul RackArt.InsetCal), on a 105x617 case, nose up
    /// at one scale; the overall lengths printed beside real rounds.
    /// Run: dotnet run -c Release -- [out folder] fixed-rounds
    /// </summary>
    internal static class FixedRounds
    {
        const double CaseCal = 617.0 / 105.0;

        // Label, projectile key, full projectile length (calibres; 0 = the art's own, for rods), real round to compare.
        static readonly (string Label, string Key, double Full, string Real)[] Rounds =
        {
            ("AP", "shell-ap", 3.1, ""),
            ("APHE", "shell-aphe", 3.8, ""),
            ("APC", "shell-apc", 2.8, ""),
            ("APCHE", "shell-apche", 3.3, ""),
            ("APCBC", "shell-apcbc", 4.1, ""),
            ("APCBCHE", "shell-apcbche", 4.3, ""),
            ("APCR", "shell-apcr", 3.2, ""),
            ("HE", "shell-he", 4.5, ""),
            ("HEAT", "shell-heat", 3.0, ""),
            ("HEAT-FS", "shell-heatfs", 6, "M456A2: 9.58 cal"),
            ("APDS", "rack-apds", 2.6, "M392: 7.98 cal"),
            ("APFSDS 4.5", "rack-apfsds:0.22:4.5", 0, "M833: 9.51 cal"),
            ("APFSDS 7", "rack-apfsds:0.2:7", 0, "M829A3: 8.18 cal (120 mm)"),
        };

        static double Inset(string key, double full)
        {
            if (RackKeys.IsSeatedRod(key) && RackKeys.RodOf(key, out double d, out double l)) return ShellShapes.ApfsdsSeat(d, l);
            if (key == "shell-heatfs") return Math.Max(ShellShapes.HeatFsSeat / ShellShapes.HeatFsLen * full, full - 3.7);
            return Math.Min(0.5, full * 0.25);
        }

        static Mesh Build(string key)
        {
            var m = new Mesh { Name = key };
            if (!RackKeys.Build(key, m)) throw new InvalidOperationException("not built: " + key);
            return m;
        }

        public static void Run(string outDir)
        {
            Mesh.Clay = true; Mesh.Layered = false;
            Directory.CreateDirectory(outDir);
            const int cellW = 170, cellH = 900, top = 64, label = 70;
            var sheet = new Image(Rounds.Length * cellW, top + cellH + label);
            sheet.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
            V text = V.Hex("e8e8e8"), sub = V.Hex("a8adb2");
            Font.Draw(sheet, "FIXED ROUNDS, 105X617 CASE, PROJECTILE INSET (SHAPE REVIEW)", 20, 18, 4, text);
            var mats = new[] { LitMaterial.Flat("case", 0.55f, 0.45f, 0.25f, 0.6f, 0.5f), LitMaterial.Flat("projectile", 0.40f, 0.39f, 0.36f, 0f, 0.35f) };
            var lines = new List<string>();
            for (int i = 0; i < Rounds.Length; i++)
            {
                var (name, key, fullSet, real) = Rounds[i];
                var c = ShellLineup.StandingOf(Build("case:" + CaseCal.ToString("0.###", CultureInfo.InvariantCulture)));
                var p = ShellLineup.StandingOf(Build(key));
                float cy0 = float.MaxValue, cy1 = float.MinValue, py0 = float.MaxValue, py1 = float.MinValue;
                foreach (var v in c.P) { cy0 = Math.Min(cy0, v.Y); cy1 = Math.Max(cy1, v.Y); }
                foreach (var v in p.P) { py0 = Math.Min(py0, v.Y); py1 = Math.Max(py1, v.Y); }
                bool rod = RackKeys.IsSeatedRod(key);
                double artLen = py1 - py0, full = fullSet > 0 ? fullSet : artLen;
                float s = rod || fullSet <= 0 ? 1f : (float)(full / artLen);
                double inset = Inset(key, full);
                // The projectile's base 'inset' below the case mouth (rods: the art's own base, its seat measured from it).
                float baseY = (float)(cy1 - inset) - (rod ? 0f : 0f);
                var o = new LitMesh();
                for (int k = 0; k < c.P.Count; k++) { o.P.Add(c.P[k] - new Vector3(0, cy0, 0)); o.N.Add(c.N[k]); o.UV.Add(c.UV[k]); }
                foreach (var _ in c.Material) o.Material.Add(0);
                for (int k = 0; k < p.P.Count; k++)
                {
                    var v = p.P[k];
                    o.P.Add(new Vector3(v.X, (v.Y - py0) * s + baseY - cy0, v.Z));
                    var n = p.N[k]; n = Vector3.Normalize(new Vector3(n.X, n.Y / s, n.Z));
                    o.N.Add(n); o.UV.Add(p.UV[k]);
                }
                foreach (var _ in p.Material) o.Material.Add(1);
                double overall = (cy1 - cy0) - inset + full;
                var view = new LitView(new Vector3(0.35f, 0.32f, 1f), 1f, new Vector3(0f, 5.6f, 0f));
                var img = LitRenderer.Render(o, mats, view, cellW, cellH, V.Hex("3a3d42"), V.Hex("232528"), 6.2f);
                sheet.Blit(img, i * cellW, top);
                Font.Draw(sheet, name, i * cellW + 8, top + cellH + 10, 2, text);
                Font.Draw(sheet, string.Format(CultureInfo.InvariantCulture, "{0:0.00} CAL", overall), i * cellW + 8, top + cellH + 38, 2, sub);
                lines.Add(string.Format(CultureInfo.InvariantCulture, "{0,-12} projectile {1,5:0.00} cal, inset {2,4:0.00}, overall {3,5:0.00} cal ({4,4:0} mm at 105)   real: {5}",
                    name, full, inset, overall, overall * 105, real));
            }
            string path = Path.Combine(outDir, "fixed-rounds.png");
            sheet.Save(path);
            File.WriteAllLines(Path.Combine(outDir, "fixed-rounds.txt"), lines);
            foreach (var l in lines) Console.WriteLine(l);
            Console.WriteLine("written to " + path);
        }
    }
}
