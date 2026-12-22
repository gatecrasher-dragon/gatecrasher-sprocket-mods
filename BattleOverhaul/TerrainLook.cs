using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BattleOverhaul
{
    /// <summary>Debug: the terrain material's settings and the smoothness each _NormalSAO slice carries.</summary>
    internal static class TerrainLook
    {
        public static string Describe(Terrain t)
        {
            var m = t != null ? t.materialTemplate : null;
            if (m == null) return "no terrain material";
            var sh = m.shader;
            var parts = new List<string>();
            int n = sh.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                string name = sh.GetPropertyName(i);
                var type = sh.GetPropertyType(i);
                string low = name.ToLowerInvariant();
                if (!(low.Contains("tess") || low.Contains("trax") || low.Contains("displace") || low.Contains("snow") || low.Contains("parallax") || low.Contains("smooth") || low.Contains("metal") || low.Contains("spec") || low.Contains("gloss") || low.Contains("rough") || low.Contains("wet") || low.Contains("poros") || low.Contains("ao") || low.Contains("occl") || low.Contains("bright") || low.Contains("contrast") || low.Contains("uv") || low.Contains("scale") || low.Contains("tile"))) continue;
                string v = type switch
                {
                    ShaderPropertyType.Float or ShaderPropertyType.Range => m.GetFloat(name).ToString("0.###"),
                    ShaderPropertyType.Color => m.GetColor(name).ToString(),
                    ShaderPropertyType.Vector => m.GetVector(name).ToString(),
                    ShaderPropertyType.Texture => m.GetTexture(name)?.name ?? "-",
                    _ => "?",
                };
                parts.Add($"{name}={v}");
            }
            string slices = "";
            try
            {
                var arr = m.HasProperty("_NormalSAO") ? m.GetTexture("_NormalSAO")?.TryCast<Texture2DArray>() : null;
                if (arr != null)
                {
                    var s = new List<string>();
                    for (int k = 0; k < arr.depth; k++)
                    {
                        var px = GroundTextures.ReadSlice(arr, k, 32, true);
                        double r = 0, g = 0, b = 0, a = 0;
                        foreach (var p in px) { r += p.r; g += p.g; b += p.b; a += p.a; }
                        int c = px.Length;
                        s.Add($"{k}:{r / c / 255:0.00}/{g / c / 255:0.00}/{b / c / 255:0.00}/{a / c / 255:0.00}");
                    }
                    slices = " NormalSAO RGBA means [" + string.Join(" ", s) + "]";
                }
            }
            catch (Exception e) { slices = " slices: " + e.Message; }
            var dArr = m.HasProperty("_Diffuse") ? m.GetTexture("_Diffuse") : null;
            if (dArr != null) slices += $" diffuse {dArr.width}px";
            return $"{sh.name} kw [{string.Join(",", m.shaderKeywords)}] {string.Join(", ", parts)}{slices}";
        }
    }
}
