using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// MicroSplat lights each tile from a baked per-pixel normal map (_PerPixelNormal, from the map's own heights). With new
    /// heights the lighting showed the old dunes and broke at tile edges (clones carried their source tile's map), so each
    /// tile gets a new map from the generated heights. The encoding is read off the original map first: the channel layout
    /// that best matches Unity's own terrain normals at 64 points wins.
    /// </summary>
    internal static class PerPixelNormals
    {
        private struct Enc { public int Up; public bool Swap, FlipX, FlipZ, FlipV; public override string ToString() => $"up {"RGB"[Up]}{(Swap ? " swap" : "")}{(FlipX ? " -x" : "")}{(FlipZ ? " -z" : "")}{(FlipV ? " flipV" : "")}"; }
        private static Enc? enc;
        private static readonly List<Texture2D> made = new();
        public static string Report = "";

        public static void Reset()
        {
            foreach (var t in made) if (t != null) UnityEngine.Object.Destroy(t);
            made.Clear();
            enc = null;
            Report = "";
        }

        private static Texture Current(Terrain t)
        {
            var ms = t.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>();
            if (ms != null && ms.perPixelNormal != null) return ms.perPixelNormal;
            var m = t.materialTemplate;
            return m != null && m.HasProperty("_PerPixelNormal") ? m.GetTexture("_PerPixelNormal") : null;
        }

        /// <summary>Reads the encoding off a tile that still has its original heights and map.</summary>
        public static void Calibrate(List<Terrain> terrains)
        {
            enc = null;
            foreach (var t in terrains)
            {
                if (TileGrid.IsClone(t.terrainData)) continue;
                var tex = Current(t);
                if (tex == null) continue;
                int w = tex.width;
                var px = GroundTextures.ReadBack(tex, w, !tex.isDataSRGB);
                var td = t.terrainData;
                var samples = new List<(Vector3 n, Color32 c, Color32 cf)>();
                var rng = new System.Random(5);
                for (int k = 0; k < 400 && samples.Count < 64; k++)
                {
                    int i = 8 + rng.Next(w - 16), j = 8 + rng.Next(w - 16);
                    float u = i / (float)(w - 1), v = j / (float)(w - 1);
                    var n = td.GetInterpolatedNormal(u, v);
                    if (n.y > 0.995f) continue; // flat ground says nothing about the axes
                    samples.Add((n, px[j * w + i], px[(w - 1 - j) * w + i]));
                }
                if (samples.Count < 16) continue;
                float best = float.MaxValue; Enc bestE = default;
                for (int up = 1; up <= 2; up++)
                    for (int m = 0; m < 16; m++)
                    {
                        var e = new Enc { Up = up, Swap = (m & 1) != 0, FlipX = (m & 2) != 0, FlipZ = (m & 4) != 0, FlipV = (m & 8) != 0 };
                        float err = 0f;
                        foreach (var (n, c, cf) in samples)
                        {
                            var d = Decode(e.FlipV ? cf : c, e);
                            err += (d - n).sqrMagnitude;
                        }
                        if (err < best) { best = err; bestE = e; }
                    }
                float rms = Mathf.Sqrt(best / samples.Count);
                Report = $"per-pixel normals: {tex.name} {w} px, encoding {bestE} (error {rms:0.000} over {samples.Count} points)";
                if (rms < 0.15f) enc = bestE;
                else Report += " - no layout fits, left as they are";
                return;
            }
            Report = "per-pixel normals: no original map to read";
        }

        private static Vector3 Decode(Color32 c, Enc e)
        {
            float r = c.r / 127.5f - 1f, g = c.g / 127.5f - 1f, b = c.b / 127.5f - 1f;
            float up = e.Up == 1 ? g : b, other = e.Up == 1 ? b : g;
            float x = e.Swap ? other : r, z = e.Swap ? r : other;
            if (e.FlipX) x = -x;
            if (e.FlipZ) z = -z;
            return new Vector3(x, up, z);
        }

        private static Color32 Encode(Vector3 n, Enc e)
        {
            float x = e.FlipX ? -n.x : n.x, z = e.FlipZ ? -n.z : n.z;
            float r = e.Swap ? z : x, other = e.Swap ? x : z;
            float g = e.Up == 1 ? n.y : other, b = e.Up == 1 ? other : n.y;
            static byte B(float f) => (byte)Math.Clamp(Math.Round((f + 1f) * 127.5f), 0, 255);
            return new Color32(B(r), B(g), B(b), 255);
        }

        /// <summary>A new map for the tile from its written heights (0..1 of size.y, row z, column x).</summary>
        public static bool Rebuild(Terrain t, float[] heights, int res, Vector3 size)
        {
            if (enc == null) return false;
            var e = enc.Value;
            var old = Current(t);
            int w = old != null ? Math.Max(old.width, res) : res; // follows Terrain detail
            if (w > 1100) w = (w - 1) / 4 * 4; // 2049 → 2048: block compression needs multiples of 4
            bool linear = old == null || !old.isDataSRGB;
            var px = new Color32[w * w];
            float cell = size.x / (res - 1), cellZ = size.z / (res - 1);
            for (int j = 0; j < w; j++)
                for (int i = 0; i < w; i++)
                {
                    float fx = i * (res - 1f) / (w - 1f), fz = j * (res - 1f) / (w - 1f);
                    int x = Math.Clamp((int)Math.Round(fx), 1, res - 2), z = Math.Clamp((int)Math.Round(fz), 1, res - 2);
                    float dx = (heights[z * res + x + 1] - heights[z * res + x - 1]) * size.y / (2f * cell);
                    float dz = (heights[(z + 1) * res + x] - heights[(z - 1) * res + x]) * size.y / (2f * cellZ);
                    var n = new Vector3(-dx, 1f, -dz).normalized;
                    int row = e.FlipV ? w - 1 - j : j;
                    px[row * w + i] = Encode(n, e);
                }
            var tex = new Texture2D(w, w, TextureFormat.RGBA32, true, linear) { name = "BattleOverhaul normals " + t.name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(new Il2CppStructArray<Color32>(px));
            tex.Apply(true);
            if (w > 1100) tex.Compress(true); // 2049: about 4 MB instead of 22
            made.Add(tex);
            var ms = t.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>();
            if (ms != null) ms.perPixelNormal = tex;
            var m = t.materialTemplate;
            if (m != null && m.HasProperty("_PerPixelNormal")) m.SetTexture("_PerPixelNormal", tex);
            return true;
        }
    }
}
