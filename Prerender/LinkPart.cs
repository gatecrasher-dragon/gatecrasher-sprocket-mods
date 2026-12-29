using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Prerender;

internal static partial class Program
{
    /// <summary>Debug: writes a vanilla-replacement link (or the part of it beyond x = xMin) to an OBJ, for the obj
    /// preview's close views.</summary>
    static void LinkPart(string outDir, string which, float xMin)
    {
        var m = which switch
        {
            "sherman" => TrackExpansion.Models.Vanilla.ShermanLink(false),
            "markiv" => TrackExpansion.Models.Vanilla.MarkIVLink(false),
            "soviet" => TrackExpansion.Models.Vanilla.SovietLink(false),
            _ => throw new ArgumentException(which),
        };
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        foreach (var p in m.P) sb.Append(string.Format(ci, "v {0} {1} {2}\n", p.X, p.Y, p.Z));
        for (int t = 0; t < m.T.Count; t += 3)
        {
            int a = m.T[t], b = m.T[t + 1], c = m.T[t + 2];
            if (m.P[a].X < xMin || m.P[b].X < xMin || m.P[c].X < xMin) continue;
            sb.Append($"f {a + 1} {b + 1} {c + 1}\n");
        }
        string path = Path.Combine(outDir, $"linkpart-{which}.obj");
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine(path);
    }
}
