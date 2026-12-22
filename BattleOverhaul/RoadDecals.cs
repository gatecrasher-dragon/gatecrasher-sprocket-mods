using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BattleOverhaul
{
    /// <summary>
    /// Roads drawn as decals over the terrain: the biome's Road texture set through our own HDRP decal shader
    /// (BattleOverhaul/RoadDecal, built in the Unity project and embedded as a bundle), which adds parallax occlusion
    /// depth, tyre ruts with tread marks, and ragged edges. One projector per road segment; the road coordinates run on
    /// from one projector to the next (uv scale and bias), so ruts and texture continue unbroken.
    /// The terrain's own road painting stays underneath.
    /// </summary>
    internal static class RoadDecals
    {
        public const float Width = 8.4f;          // decal width (road 7 m plus the edges fading into the shoulder)
        public const float EdgeWidth = 9.8f;      // gravel border decal under the road: about 0.7 m of loose gravel each side
        public const float PathWidth = 3.4f;       // a path's decal: trodden earth with two tyre ruts
        public const float BankWidth = 3.2f, BankUp = 0.15f; // stream bank mud: strip width, its centre up the bank from the waterline
        public const float BayWidth = Pulloff.Depth + 1.2f; // a pull-off bay's asphalt strip, overlapping the road edge
        public const float Depth = 0.15f;         // parallax relief, metres
        public const float Box = 1.2f;            // projector depth, metres (centred on the road surface; covers a 5° bank)
        public const int DecalLayerBit = 6;       // rendering layer only the terrain gets, when the pipeline has decal layers

        private static Material shaderMat;        // from the bundle (kept for the session)
        private static bool bundleTried;
        private static string bundleNote = "";
        private static readonly Dictionary<string, (Material mat, long stamp)> mats = new();
        private static GameObject root;
        private static readonly List<(Terrain t, uint mask)> layered = new();
        public static string Report = "";

        public static void Reset()
        {
            DecalGuard.Stop();
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            foreach (var (t, mask) in layered) if (t != null) t.renderingLayerMask = mask;
            layered.Clear();
        }

        private static Material ShaderMaterial()
        {
            if (bundleTried) return shaderMat;
            bundleTried = true;
            try
            {
                using var s = typeof(RoadDecals).Assembly.GetManifestResourceStream("BattleOverhaul.roaddecal.bundle");
                if (s == null) { bundleNote = "bundle not embedded"; return null; }
                var bytes = new byte[s.Length];
                int read = 0;
                while (read < bytes.Length) { int n = s.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                string file = Path.Combine(Path.GetTempPath(), $"BattleOverhaul-roaddecal-{bytes.Length}.bundle");
                if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length) File.WriteAllBytes(file, bytes);
                var ab = AssetFolder.OpenBundle(file);
                if (ab == null) { bundleNote = "bundle did not load: " + AssetFolder.LastBundleError; return null; }
                shaderMat = AssetFolder.LoadBundleAsset<Material>(ab, "RoadDecal");
                if (shaderMat == null) bundleNote = "no material in the bundle: " + AssetFolder.LastBundleError;
                else
                {
                    shaderMat.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    bundleNote = $"shader {shaderMat.shader.name} (supported {shaderMat.shader.isSupported}, {shaderMat.passCount} passes)";
                }
            }
            catch (Exception e) { bundleNote = "bundle: " + e.Message; }
            return shaderMat;
        }

        private static Texture2D Load(string path, bool linear, Func<Color32[], Color32[]> edit = null)
        {
            if (path == null || !File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) { UnityEngine.Object.Destroy(t); return null; }
            if (edit != null)
            {
                var px = edit(t.GetPixels32());
                if (px.Length != t.width * t.height) { int n = (int)Math.Round(Math.Sqrt(px.Length)); t.Reinitialize(n, n); }
                t.SetPixels32(new Il2CppStructArray<Color32>(px));
            }
            t.Apply(true);
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 8;
            try { t.Compress(true); } catch { }
            t.Apply(false, true); // free the CPU copy
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }

        /// <summary>Source repeats baked into one road texture tile, as randomly turned patches: the pattern repeats this
        /// many times further apart, at the same texel size (the bake is ScatterRepeats × larger, up to 4096 px).</summary>
        private const int ScatterRepeats = 3;

        /// <summary>How far the terrain shader's tessellation can raise the ground near the camera: the boxes reach that much
        /// higher, or the road drops out of them as the displacement fades in (it flickered with the camera distance).</summary>
        internal static float Lift;

        internal static float LiftOf(List<Terrain> terrains)
        {
            var m = terrains.Find(t => t.materialTemplate != null)?.materialTemplate;
            if (m == null || !m.HasProperty("_TessData1")) return 0f;
            float d = Math.Abs(m.GetVector("_TessData1").y);
            if (m.HasProperty("_TessDisplaceSnowMultiplier") && m.HasProperty("_SnowAmount") && m.GetFloat("_SnowAmount") > 0f) d *= Math.Max(1f, m.GetFloat("_TessDisplaceSnowMultiplier"));
            return Math.Min(d + 0.05f, 1.5f);
        }

        /// <summary>
        /// Keeps a projector off vehicles by shape alone (decal layers can't reach everything: track belts are drawn
        /// instanced, outside the renderers the layer guard sweeps): the box reaches only `top` metres above the surface
        /// it was laid on, and surfaces turned more than about 50-70 degrees from it (wheel and hull sides, anything facing
        /// down) take none of it.
        /// </summary>
        private static void Hug(DecalProjector p, float top, float fade0 = 50f, float fade1 = 70f)
        {
            top += Lift;
            p.pivot = new Vector3(0f, 0f, p.size.z * 0.5f - top);
            p.startAngleFade = fade0; p.endAngleFade = fade1;
        }

        /// <summary>The surface's up under a strip running along fwd, `width` wide: tilted with its length and its banking.</summary>
        private static Vector3 SurfaceUp(MapGen gen, float baseY, Vector3 mid, Vector3 fwd, float width)
        {
            var n = Vector3.Cross(Vector3.up, fwd); n.y = 0f; n = n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.right;
            float h = width * 0.5f;
            float ya = gen.Height(mid.x + n.x * h, mid.z + n.z * h), yb = gen.Height(mid.x - n.x * h, mid.z - n.z * h);
            var across = new Vector3(n.x * width, ya - yb, n.z * width).normalized;
            var up = Vector3.Cross(across, fwd).normalized;
            if (up.y < 0f) up = -up;
            return up;
        }

        private static Material MaterialFor(string biome, List<string> notes, string token = "Road", float width = Width)
        {
            var set = GroundTextures.RoadSet(biome, token);
            if (set == null) { notes.Add($"no {token} texture set for " + biome); return null; }
            var s = set.Value;
            long stamp = 0;
            foreach (var f in new[] { s.color, s.normal, s.rough, s.ao, s.height })
                if (f != null && File.Exists(f)) stamp ^= File.GetLastWriteTimeUtc(f).Ticks ^ f.GetHashCode();
            string key = (biome ?? "").ToLowerInvariant() + "/" + token.ToLowerInvariant() + "/" + width.ToString("0.0");
            if (mats.TryGetValue(key, out var c) && c.mat != null && c.stamp == stamp) { Tune(c.mat, Path.Combine(Path.GetDirectoryName(s.color), "decal.txt"), 2.5f * s.scale, notes, width); return c.mat; }
            var baseMat = ShaderMaterial();
            if (baseMat == null) return null;

            var mat = new Material(baseMat) { name = "BattleOverhaul road " + key, hideFlags = HideFlags.DontUnloadUnusedAsset };
            // Every map is scattered the same way (same seed, same height-driven blend), so colour, relief and mask line up.
            byte[] hraw = null;
            int seed = GroundTextures.SeedOfPath(s.color);
            Color32[] Sc(Color32[] px, int chX, int chY)
            {
                int n = (int)Math.Round(Math.Sqrt(px.Length));
                if (n * n != px.Length) return px;
                var h = hraw != null && hraw.Length == px.Length ? hraw : null;
                return GroundTextures.Scatter(px, h, n, ScatterRepeats, seed, chX, chY, Math.Min(4096, n * ScatterRepeats));
            }
            // A cracked variant of the same surface ("<biome>Ground_<token>Cracked"): each of its maps gets exactly the same
            // treatment (grade, scatter with the same seed and height), then the two are blended through one tiling patch mask.
            var cr = GroundTextures.RoadSet(biome, token + "Cracked");
            Color32[] Raw(string path)
            {
                if (path == null || !File.Exists(path)) return null;
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                Color32[] px = null;
                if (ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) px = t.GetPixels32();
                UnityEngine.Object.Destroy(t);
                return px;
            }
            Color32[] Mix(Color32[] a, string crackPath, Func<Color32[], Color32[]> prep, float boost = 1f)
            {
                if (cr == null) return a;
                var b = Raw(crackPath);
                if (b == null || (hraw != null && b.Length != hraw.Length)) return a;
                b = prep(b);
                return b.Length == a.Length ? Blend(a, b, boost) : a;
            }
            Color32[] Hgt(Color32[] px) => Sc(px, -1, -1);
            Color32[] Col(Color32[] px) { GroundTextures.GradeDir(px, Path.GetDirectoryName(s.color)); return Sc(px, -1, -1); }
            Func<Color32[], Color32[]> Nrm(bool dx) => px =>
            {
                if (dx) for (int i = 0; i < px.Length; i++) px[i].g = (byte)(255 - px[i].g);
                for (int i = 0; i < px.Length; i++) px[i].a = 255;
                return Sc(px, 0, 1);
            };
            var hgt = Load(s.height, true, px =>
            {
                hraw = new byte[px.Length];
                for (int i = 0; i < px.Length; i++) hraw[i] = px[i].r;
                return Mix(Hgt(px), cr?.height, Hgt);
            });
            var col = Load(s.color, false, px => Mix(Col(px), cr?.color, Col, CrackContrast));
            var nrm = Load(s.normal, true, px => Mix(Nrm(s.normalDX)(px), cr?.normal, Nrm(cr?.normalDX ?? false)));
            // Mask: R metal 0, G AO, B blend 1, A smoothness (1 - roughness).
            Color32[] ao = null;
            if (s.ao != null)
            {
                var at = Load(s.ao, true, px => { ao = px; return px; });
                if (at != null) UnityEngine.Object.Destroy(at);
            }
            Func<Color32[], Color32[]> Msk(bool rough, Color32[] aoPx) => px =>
            {
                for (int i = 0; i < px.Length; i++)
                {
                    byte sm = (byte)((rough ? 255 - px[i].r : 60) * Plugin.GroundGloss.Value); // matte like the ground
                    byte a = aoPx != null && aoPx.Length == px.Length ? aoPx[i].r : (byte)255;
                    px[i] = new Color32(0, a, 255, sm);
                }
                return Sc(px, -1, -1);
            };
            var crAo = cr != null ? Raw(cr.Value.ao) : null;
            var msk = Load(s.rough ?? s.color, true, px => Mix(Msk(s.rough != null, ao)(px), cr?.rough ?? cr?.color, Msk(cr?.rough != null, crAo)));
            if (cr != null) notes.Add($"cracked patches from {Path.GetFileName(Path.GetDirectoryName(cr.Value.color))} ({CrackShare:P0})");
            if (col != null) mat.SetTexture("_BaseColorMap", col);
            if (nrm != null) mat.SetTexture("_NormalMap", nrm);
            if (msk != null) mat.SetTexture("_MaskMap", msk);
            if (hgt != null) mat.SetTexture("_HeightMap", hgt);

            float texMetres = 2.5f * s.scale;
            Tune(mat, Path.Combine(Path.GetDirectoryName(s.color), "decal.txt"), texMetres, notes, width);
            mats[key] = (mat, stamp);
            notes.Add($"{Path.GetFileName(Path.GetDirectoryName(s.color))}");
            return mat;
        }

        /// <summary>Share of the road surface in the cracked variant.</summary>
        private const float CrackShare = 0.45f;
        /// <summary>The cracked colour's contrast about its mean, so the thin cracks read from a turret.</summary>
        private const float CrackContrast = 1.9f;
        private static float[] crackMask; private static int crackMaskN;

        /// <summary>Two scattered maps blended by a tiling patch mask: soft-edged blobs a few metres across.</summary>
        private static Color32[] Blend(Color32[] a, Color32[] b, float boost = 1f)
        {
            int n = (int)Math.Round(Math.Sqrt(a.Length));
            if (crackMask == null || crackMaskN != n)
            {
                crackMask = new float[n * n]; crackMaskN = n;
                var rng = new System.Random(4711);
                (int p, float w)[] oct = { (5, 0.6f), (11, 0.3f), (23, 0.1f) };
                var lat = new float[oct.Length][];
                for (int o = 0; o < oct.Length; o++) { lat[o] = new float[oct[o].p * oct[o].p]; for (int i = 0; i < lat[o].Length; i++) lat[o][i] = (float)rng.NextDouble(); }
                // Value noise averages 0.5 with a spread of about 0.15: the threshold that leaves CrackShare above it.
                float mid = 0.5f + (0.5f - CrackShare) * 0.3f, lo = mid - 0.05f, hi = mid + 0.05f;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float v = 0f;
                        for (int o = 0; o < oct.Length; o++)
                        {
                            int P = oct[o].p; float fx = (float)x * P / n, fy = (float)y * P / n;
                            int x0 = (int)fx, y0 = (int)fy; float tx = fx - x0, ty = fy - y0;
                            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
                            int x1 = (x0 + 1) % P, y1 = (y0 + 1) % P; x0 %= P; y0 %= P;
                            var L = lat[o];
                            float top = L[y0 * P + x0] + (L[y0 * P + x1] - L[y0 * P + x0]) * tx;
                            float bot = L[y1 * P + x0] + (L[y1 * P + x1] - L[y1 * P + x0]) * tx;
                            v += (top + (bot - top) * ty) * oct[o].w;
                        }
                        float k = Math.Clamp((v - lo) / (hi - lo), 0f, 1f);
                        crackMask[y * n + x] = k * k * (3 - 2 * k);
                    }
            }
            if (boost != 1f)
            {
                double mr = 0, mg = 0, mb = 0;
                for (int i = 0; i < b.Length; i += 7) { mr += b[i].r; mg += b[i].g; mb += b[i].b; }
                int cnt = (b.Length + 6) / 7; mr /= cnt; mg /= cnt; mb /= cnt;
                static byte C(double m, int v, float k) => (byte)Math.Clamp(m + (v - m) * k, 0, 255);
                for (int i = 0; i < b.Length; i++) b[i] = new Color32(C(mr, b[i].r, boost), C(mg, b[i].g, boost), C(mb, b[i].b, boost), b[i].a);
            }
            var r = new Color32[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                float w = crackMask[i];
                r[i] = new Color32((byte)(a[i].r + (b[i].r - a[i].r) * w), (byte)(a[i].g + (b[i].g - a[i].g) * w),
                                   (byte)(a[i].b + (b[i].b - a[i].b) * w), (byte)(a[i].a + (b[i].a - a[i].a) * w));
            }
            return r;
        }

        /// <summary>Road decal look, in metres where it is a length. Defaults below; a decal.txt in the road's texture
        /// folder overrides any of them ("name = value", vectors as "a, b, c, d"). Read each battle, so it can be tuned
        /// without a rebuild.</summary>
        private static void Tune(Material mat, string file, float texMetres, List<string> notes, float W = Width)
        {
            var v = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["TextureMetres"] = new[] { texMetres },
                ["Depth"] = new[] { Depth },
                ["TexRelief"] = new[] { 0.35f },
                ["LaneOffset"] = new[] { 1.75f },
                ["Track"] = new[] { 1.7f },
                ["RutWidth"] = new[] { 0.3f },
                ["RutWander"] = new[] { 0.18f },
                ["RutDepth"] = new[] { 0.5f },
                ["RutBerm"] = new[] { 0.2f },
                ["TreadDepth"] = new[] { 0.06f },
                ["TreadPitch"] = new[] { 0.16f },
                ["TreadShare"] = new[] { 0.35f },
                ["RutDarken"] = new[] { 0.9f },
                ["RutSmooth"] = new[] { 0.08f },
                ["EdgeFade"] = new[] { 0.9f },
                ["EdgeNoise"] = new[] { 0.7f },
                ["Patchiness"] = new[] { 0.08f },
                ["GrassTint"] = new[] { 0.30f, 0.34f, 0.17f, 0.45f },
                ["ParallaxSteps"] = new[] { 24f },
            };
            int read = 0;
            if (File.Exists(file))
                foreach (var raw in File.ReadAllLines(file))
                {
                    var line = raw.Split('#')[0];
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    var parts = line.Substring(eq + 1).Split(',');
                    var vals = new float[parts.Length];
                    bool ok = true;
                    for (int i = 0; i < parts.Length; i++)
                        ok &= float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out vals[i]);
                    if (ok) { v[line.Substring(0, eq).Trim()] = vals; read++; }
                }

            float centre = W * 0.5f, lane = v["LaneOffset"][0], half = v["Track"][0] * 0.5f;
            mat.SetFloat("_RoadWidth", W);
            // The textures hold ScatterRepeats source repeats, scattered and turned (see MaterialFor): one tile of them spans that many.
            mat.SetFloat("_Tiling", W / Math.Max(0.1f, v["TextureMetres"][0] * ScatterRepeats));
            mat.SetFloat("_ParallaxDepth", v["Depth"][0] / W);
            mat.SetFloat("_TexRelief", v["TexRelief"][0]);
            mat.SetVector("_RutCentres", new Vector4((centre - lane - half) / W, (centre - lane + half) / W, (centre + lane - half) / W, (centre + lane + half) / W));
            foreach (var k in new[] { "RutWidth", "RutWander", "RutDepth", "RutBerm", "TreadDepth", "TreadPitch", "TreadShare", "RutDarken", "RutSmooth", "EdgeFade", "EdgeNoise", "Patchiness", "ParallaxSteps" })
                mat.SetFloat("_" + k, v[k][0]);
            var g = v["GrassTint"];
            if (g.Length >= 4) mat.SetVector("_GrassTint", new Vector4(g[0], g[1], g[2], g[3]));
            mat.SetFloat("_DecalBlend", 1f);
            if (read > 0) notes.Add($"decal.txt: {read} values");
        }

        private static string DecalLayers()
        {
            try
            {
                var asset = GraphicsSettings.currentRenderPipeline?.TryCast<HDRenderPipelineAsset>();
                if (asset == null) return "unknown";
                return asset.currentPlatformRenderPipelineSettings.supportDecalLayers ? "on" : "off";
            }
            catch (Exception e) { return "? " + e.Message; }
        }

        /// <summary>Decal layers only work where the camera's frame settings have them: turns them on for every HDRP
        /// camera (an override of that one setting) and reports what each had.</summary>
        internal static string CameraDecalLayers(Camera only = null)
        {
            var parts = new List<string>();
            foreach (var cam in only != null ? new[] { only } : (Camera[])Camera.allCameras)
            {
                if (cam == null) continue;
                string before = "?";
                try { before = HDCamera.GetOrCreate(cam).frameSettings.IsEnabled(FrameSettingsField.DecalLayers) ? "on" : "off"; } catch { }
                var hd = cam.GetComponent<HDAdditionalCameraData>();
                if (hd == null) { parts.Add($"{cam.name} {before} (no HDRP data)"); continue; }
                try
                {
                    var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
                    var bits = mask.mask;
                    bits[(uint)FrameSettingsField.DecalLayers] = true;
                    mask.mask = bits;
                    hd.renderingPathCustomFrameSettingsOverrideMask = mask;
                    var fs = hd.renderingPathCustomFrameSettings;
                    fs.SetEnabled(FrameSettingsField.DecalLayers, true);
                    hd.renderingPathCustomFrameSettings = fs;
                    hd.customRenderingSettings = true;
                    parts.Add($"{cam.name} {before}→on");
                }
                catch (Exception e) { parts.Add($"{cam.name} {before} ({e.Message})"); }
            }
            return string.Join(", ", parts);
        }

        public static void Build(MapGen gen, float baseY, string biome, List<Terrain> terrains)
        {
            Reset();
            var notes = new List<string>();
            try { Lift = LiftOf(terrains); } catch { Lift = 0f; }
            notes.Add($"boxes lifted {Lift:0.00} m for the ground's displacement");
            var roads = gen.Roads;
            if (roads == null || roads.Lines.Count == 0) { Report = "no roads"; return; }
            var mat = MaterialFor(biome, notes);
            if (mat == null) { Report = string.Join("; ", notes) + (bundleNote != "" ? "; " + bundleNote : ""); return; }
            notes.Add(bundleNote);
            var edgeMat = MaterialFor(biome, notes, "RoadEdge", EdgeWidth); // optional: gravel border under the asphalt
            // Draw order: HDRP sorts decals by the material's sorting priority (_DrawOrder); the asphalt goes on top of the gravel.
            // Pull-off bays: their own strips (asphalt over the bay's gravel), under the road's own decal.
            var bayMat = roads.Pulloffs.Count > 0 ? MaterialFor(biome, notes, "Road", BayWidth) : null;
            var bayEdge = roads.Pulloffs.Count > 0 ? MaterialFor(biome, notes, "RoadEdge", BayWidth + 0.7f) : null;
            if (bayMat != null && bayMat.HasProperty("_DrawOrder")) bayMat.SetFloat("_DrawOrder", 0f);
            if (bayEdge != null && bayEdge.HasProperty("_DrawOrder")) bayEdge.SetFloat("_DrawOrder", -2f);
            if (edgeMat != null) { if (edgeMat.HasProperty("_DrawOrder")) edgeMat.SetFloat("_DrawOrder", -1f); if (mat.HasProperty("_DrawOrder")) mat.SetFloat("_DrawOrder", 1f); notes.Add($"draw order {(mat.HasProperty("_DrawOrder") ? "set" : "unavailable")}"); }

            // Only the terrain takes the road, where the pipeline has decal layers (tanks and props stay clean).
            string dl = DecalLayers();
            bool useLayer = dl == "on";
            if (useLayer)
                foreach (var t in terrains)
                {
                    layered.Add((t, t.renderingLayerMask));
                    t.renderingLayerMask = t.renderingLayerMask | (1u << DecalLayerBit);
                }
            notes.Add("decal layers " + dl);
            if (useLayer) { notes.Add("cameras: " + CameraDecalLayers()); DecalGuard.Hook(); DecalGuard.Start(); }

            root = new GameObject("BattleOverhaul road decals");
            int count = 0, edges = 0, bays = 0;
            string maskNote = "";
            float total = 0f;
            for (int li = 0; li < roads.Lines.Count; li++)
            {
                var line = roads.Lines[li];
                float along = 0f;
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    var p = line[i];
                    var q = line[i + 1];
                    var d = new Vector2(q.x - p.x, q.y - p.y);
                    float len = d.magnitude;
                    if (len < 0.05f) continue;
                    var dir = new Vector3(d.x / len, 0f, d.y / len);
                    float mx = (p.x + q.x) * 0.5f, mz = (p.y + q.y) * 0.5f;
                    float y = baseY + gen.Height(mx, mz);
                    // Follow the road's slope along its length.
                    float yp = baseY + gen.Height(p.x, p.y), yq = baseY + gen.Height(q.x, q.y);
                    var fwd = new Vector3(dir.x * len, yq - yp, dir.z * len).normalized;
                    float over = 0.35f;                 // overlap, so curves leave no gaps
                    float L = len + 2f * over;

                    var go = new GameObject("road decal");
                    go.transform.SetParent(root.transform, false);
                    go.transform.position = new Vector3(mx, y, mz);
                    var up = SurfaceUp(gen, baseY, new Vector3(mx, y, mz), fwd, Width); // banked roads too, so the box can sit close over it
                    go.transform.rotation = Quaternion.LookRotation(-up, fwd);
                    var proj = go.AddComponent<DecalProjector>();
                    proj.material = mat;
                    proj.size = new Vector3(Width, L, Box);
                    proj.pivot = Vector3.zero;
                    proj.uvScale = new Vector2(1f, L / Width);
                    proj.uvBias = new Vector2(0f, (along - over) / Width);
                    proj.fadeFactor = 1f;
                    proj.drawDistance = 1200f;
                    proj.fadeScale = 0.9f;
                    Hug(proj, 0.25f);
                    if (useLayer) { try { proj.decalLayerMask = (UnityEngine.Rendering.HighDefinition.RenderingLayerMask)(1 << DecalLayerBit); } catch (Exception e) { maskNote = e.Message; } if (count == 0) maskNote += $" mask {(int)proj.decalLayerMask}"; }
                    if (edgeMat != null)
                    {
                        // The gravel border: a wider projector under the asphalt (lower draw order), same frame and run of uv.
                        var eg = new GameObject("road edge decal");
                        eg.transform.SetParent(root.transform, false);
                        eg.transform.SetPositionAndRotation(go.transform.position, go.transform.rotation);
                        var ep = eg.AddComponent<DecalProjector>();
                        ep.material = edgeMat;
                        ep.size = new Vector3(EdgeWidth, L, Box * 1.6f); // deeper: the border slopes down off the raised road
                        ep.pivot = Vector3.zero;
                        ep.uvScale = new Vector2(1f, L / EdgeWidth);
                        ep.uvBias = new Vector2(0f, (along - over) / EdgeWidth);
                        ep.fadeFactor = 1f; ep.drawDistance = 900f; ep.fadeScale = 0.9f; Hug(ep, 0.35f);

                        if (useLayer) try { ep.decalLayerMask = proj.decalLayerMask; } catch { }
                        edges++;
                    }
                    if (bayMat != null)
                        foreach (int side in new[] { -1, 1 })
                        {
                            float e0 = roads.Extra(li, along - over, side), e1 = roads.Extra(li, along + len + over, side);
                            if (e0 < 0.05f && e1 < 0.05f) continue;
                            // The strip's outer edge follows the bay: from e0 out at one end to e1 at the other (turned to match).
                            var n = new Vector3(-dir.z, 0f, dir.x) * side;
                            float yaw = Mathf.Atan2(e1 - e0, L) * Mathf.Rad2Deg * side;
                            var turn = Quaternion.AngleAxis(-yaw, Vector3.up);
                            foreach (var (m, w, outer, nameB) in new[] { (bayMat, BayWidth, Width * 0.5f, "bay decal"), (bayEdge, BayWidth + 0.7f, EdgeWidth * 0.5f, "bay edge decal") })
                            {
                                if (m == null) continue;
                                float lat = outer + (e0 + e1) * 0.5f - w * 0.5f;
                                var bg = new GameObject(nameB);
                                bg.transform.SetParent(root.transform, false);
                                bg.transform.SetPositionAndRotation(go.transform.position + n * lat, turn * go.transform.rotation);
                                var bp = bg.AddComponent<DecalProjector>();
                                bp.material = m;
                                bp.size = new Vector3(w, L, Box * 1.6f);
                                bp.pivot = Vector3.zero;
                                bp.uvScale = new Vector2(1f, L / w);
                                bp.uvBias = new Vector2(0f, (along - over) / w);
                                bp.fadeFactor = 1f; bp.drawDistance = 1200f; bp.fadeScale = 0.9f; Hug(bp, 0.35f);
                                if (useLayer) try { bp.decalLayerMask = proj.decalLayerMask; } catch { }
                                bays++;
                            }
                        }
                    along += len;
                    count++;
                }
                total += along;
            }
            // Paths: a strip of trodden earth with a pair of tyre ruts (the shader's parallax ruts and tread), under the roads.
            int nPath = 0;
            var ways = Ways.Current;
            var pathMat = ways != null && ways.Paths.Lines.Count > 0 ? MaterialFor(biome, notes, "Path", PathWidth) : null;
            if (pathMat != null)
            {
                if (pathMat.HasProperty("_DrawOrder")) pathMat.SetFloat("_DrawOrder", -3f);
                foreach (var line in ways.Paths.Lines)
                {
                    float along = 0f;
                    for (int i = 0; i + 1 < line.Length; i++)
                    {
                        Vector2 p = line[i], q = line[i + 1];
                        var d = q - p; float len = d.magnitude;
                        if (len < 0.05f) continue;
                        float yp = baseY + gen.Height(p.x, p.y), yq = baseY + gen.Height(q.x, q.y);
                        var fwd = new Vector3(d.x, yq - yp, d.y).normalized;
                        float over = 0.35f, L = len + 2f * over;
                        var go = new GameObject("path decal");
                        go.transform.SetParent(root.transform, false);
                        go.transform.position = new Vector3((p.x + q.x) * 0.5f, baseY + gen.Height((p.x + q.x) * 0.5f, (p.y + q.y) * 0.5f), (p.y + q.y) * 0.5f);
                        var up = SurfaceUp(gen, baseY, go.transform.position, fwd, PathWidth);
                        go.transform.rotation = Quaternion.LookRotation(-up, fwd);
                        var pp = go.AddComponent<DecalProjector>();
                        pp.material = pathMat;
                        pp.size = new Vector3(PathWidth, L, Box);
                        pp.pivot = Vector3.zero;
                        pp.uvScale = new Vector2(1f, L / PathWidth);
                        pp.uvBias = new Vector2(0f, (along - over) / PathWidth);
                        pp.fadeFactor = 1f; pp.drawDistance = 700f; pp.fadeScale = 0.9f; Hug(pp, 0.25f);
                        if (useLayer) try { pp.decalLayerMask = (UnityEngine.Rendering.HighDefinition.RenderingLayerMask)(1 << DecalLayerBit); } catch { }
                        along += len; nPath++;
                    }
                }
            }
            // Stream banks: a strip of wet mud along each waterline, from just under the water up the bank, projected
            // straight down (the decal reaches only the terrain, never the water).
            int nBank = 0;
            var bankMat = ways != null && ways.Streams.Lines.Count > 0 ? MaterialFor(biome, notes, "Bank", BankWidth) : null;
            if (bankMat != null)
            {
                if (bankMat.HasProperty("_DrawOrder")) bankMat.SetFloat("_DrawOrder", -4f);
                foreach (var (wline, wlev) in ways.Waterlines(gen, Roads.Current))
                {
                    float along = 0f;
                    for (int i = 0; i + 1 < wline.Length; i++)
                    {
                        Vector2 p = wline[i], q = wline[i + 1];
                        var d = q - p; float len = d.magnitude;
                        if (len < 0.05f) continue;
                        // Centred a little up the bank from the waterline: the outward side is away from the stream's line.
                        var side = new Vector2(-d.y, d.x) / len;
                        var mid = (p + q) * 0.5f;
                        if (baseY + gen.Height(mid.x + side.x, mid.y + side.y) < baseY + gen.Height(mid.x - side.x, mid.y - side.y)) side = -side;
                        var c = mid + side * BankUp;
                        float over = 1.2f, L = len + 2f * over;
                        var go = new GameObject("bank decal");
                        go.transform.SetParent(root.transform, false);
                        // The box stands on the water: its floor above the higher end of this stretch plus the waves at the edge (about
                        // 10 cm), so the mud stops at the waterline
                        // and can never reach the water mesh, however far under it the strip runs.
                        float floor = baseY + Math.Max(wlev[i], wlev[i + 1]) + 0.1f;
                        // ...and its roof 25 cm over the highest ground the strip covers, so a tank wading past stays clear of it.
                        float roof = float.MinValue;
                        foreach (var e in new[] { p, q, mid })
                            foreach (float s in new[] { -0.5f, 0f, 0.5f })
                            {
                                var g = e + side * BankUp + side * BankWidth * s;
                                roof = Math.Max(roof, baseY + gen.Height(g.x, g.y));
                            }
                        float depth = Math.Max(0.4f, roof + 0.25f - floor);
                        go.transform.position = new Vector3(c.x, floor + depth * 0.5f, c.y);
                        var fwd = new Vector3(d.x, 0f, d.y) / len;
                        go.transform.rotation = Quaternion.LookRotation(Vector3.down, fwd);
                        var bp = go.AddComponent<DecalProjector>();
                        bp.material = bankMat;
                        bp.size = new Vector3(BankWidth, L, depth);
                        bp.pivot = Vector3.zero;
                        bp.uvScale = new Vector2(1f, L / BankWidth);
                        bp.uvBias = new Vector2(0f, (along - over) / BankWidth);
                        bp.fadeFactor = 1f; bp.drawDistance = 600f; bp.fadeScale = 0.9f; bp.startAngleFade = 55f; bp.endAngleFade = 75f; // steep banks still take it, tank sides do not
                        if (useLayer) try { bp.decalLayerMask = (UnityEngine.Rendering.HighDefinition.RenderingLayerMask)(1 << DecalLayerBit); } catch { }
                        along += len; nBank++;
                    }
                }
            }
            notes.Insert(0, $"{count} projectors over {total / 1000f:0.0} km, {edges} gravel edge projectors, {bays} pull-off projectors, {nPath} path projectors, {nBank} stream bank projectors");
            if (maskNote != "") notes.Add("projector" + maskNote);
            Report = string.Join("; ", notes);
        }
    }
}
