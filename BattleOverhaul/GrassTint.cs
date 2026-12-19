using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Grass in the colour of the ground it grows on. Each grass prototype gets variants with a greyscale copy of its
    /// texture, tinted to the average colour of a grassy terrain layer (similar layers share a variant, four at most per
    /// tile). Each detail cell picks its variant by the painted ground weights, at random in proportion, so tints blend
    /// where minibiomes meet. Flowers keep their own colours.
    /// </summary>
    internal static class GrassTint
    {
        public const int MaxTints = 4;
        public static float Brightness = 1f;
        /// <summary>Linear per-channel multiplier on the grass tint (config "Grass colour"), measured against the ground.</summary>
        internal static Color Correction()
        {
            var p = (Plugin.GrassColour.Value ?? "").Split(',');
            float F(int i) => p.Length > i && float.TryParse(p[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? Mathf.Clamp(v, 0.1f, 3f) : 1f;
            return new Color(F(0), F(1), F(2), 1f);
        }

        private static readonly Dictionary<IntPtr, (float[] map, int r, int L, int[] grassy)> alpha = new();
        private static readonly Dictionary<string, Color> sliceColour = new();
        private static readonly Dictionary<IntPtr, (Texture2D tex, float mean)> greyOf = new();
        private static readonly Dictionary<string, Material> matCache = new();
        private static readonly Dictionary<string, GameObject> prefabCache = new();
        private static GameObject holder;
        public static readonly List<string> Notes = new();

        public static void Remember(TerrainData td, float[] map, int r, int L, int[] grassy) => alpha[td.Pointer] = (map, r, L, grassy);

        public static void Reset() { alpha.Clear(); Notes.Clear(); coloursNoted = false; }

        public sealed class Plan
        {
            public DetailPrototype[] Protos;
            public int[] Orig, Bucket;
            /// <summary>Per prototype: the wildflower colour it carries (index into FlowerColours), −1 for grass.</summary>
            public int[] Flower;
            public int Tints;
            public Color[] Colours;
            /// <summary>Per terrain layer, its tint (−1: not grassy).</summary>
            public int[] LayerTint;
            public float[] Map; public int R, L;

            /// <summary>Share of each tint at (u, v) of the tile; false where no grassy layer is painted.</summary>
            public bool Shares(float u, float v, float[] share)
            {
                Array.Clear(share, 0, share.Length);
                int i = Math.Min(R - 1, (int)(u * R)), j = Math.Min(R - 1, (int)(v * R));
                int b = (j * R + i) * L;
                float sum = 0f;
                for (int k = 0; k < L; k++) { int tt = LayerTint[k]; if (tt < 0) continue; share[tt] += Map[b + k]; sum += Map[b + k]; }
                if (sum < 1e-4f) return false;
                for (int k = 0; k < share.Length; k++) share[k] /= sum;
                return true;
            }
        }

        public static Plan Make(Terrain t, Il2CppReferenceArray<DetailPrototype> dps, bool[] isFlower)
        {
            var td = t.terrainData;
            if (!alpha.TryGetValue(td.Pointer, out var a)) return null;
            var arr = t.materialTemplate != null && t.materialTemplate.HasProperty("_Diffuse") ? t.materialTemplate.GetTexture("_Diffuse")?.TryCast<Texture2DArray>() : null;
            if (arr == null) { Note("no _Diffuse array"); return null; }

            // Grassy layers and their colours, merged to at most MaxTints groups.
            var groups = new List<(Color c, List<int> layers)>();
            foreach (int k in a.grassy)
            {
                if (k < 0 || k >= arr.depth || groups.Exists(g => g.layers.Contains(k))) continue;
                groups.Add((SliceColour(arr, k), new List<int> { k }));
            }
            if (groups.Count == 0) return null;
            while (true)
            {
                float best = float.MaxValue; int bi = -1, bj = -1;
                for (int i = 0; i < groups.Count; i++)
                    for (int j = i + 1; j < groups.Count; j++)
                    {
                        float d = Dist(groups[i].c, groups[j].c);
                        if (d < best) { best = d; bi = i; bj = j; }
                    }
                if (bi < 0 || (groups.Count <= MaxTints && best > 0.012f)) break;
                var gi = groups[bi]; var gj = groups[bj];
                float ni = gi.layers.Count, nj = gj.layers.Count;
                var c = (gi.c * ni + gj.c * nj) / (ni + nj);
                gi.layers.AddRange(gj.layers);
                groups[bi] = (c, gi.layers);
                groups.RemoveAt(bj);
            }

            var plan = new Plan { Tints = groups.Count, Colours = new Color[groups.Count], LayerTint = new int[a.L], Map = a.map, R = a.r, L = a.L };
            for (int k = 0; k < a.L; k++) plan.LayerTint[k] = -1;
            for (int g = 0; g < groups.Count; g++) { plan.Colours[g] = groups[g].c; foreach (int k in groups[g].layers) plan.LayerTint[k] = g; }
            if (!coloursNoted) { coloursNoted = true; Note("tints " + string.Join(", ", groups.ConvertAll(g => ColorUtility.ToHtmlStringRGB(g.c.gamma) + " (layers " + string.Join("/", g.layers.ConvertAll(k => k + ":" + (t.terrainData.terrainLayers.Length > k ? t.terrainData.terrainLayers[k]?.name : "?"))) + ")"))); }

            var protos = new List<DetailPrototype>(); var orig = new List<int>(); var bucket = new List<int>(); var flower = new List<int>();
            for (int l = 0; l < dps.Length; l++)
            {
                var dp = dps[l];
                if (isFlower[l] && dp != null && dp.prototype != null && dp.usePrototypeMesh)
                {
                    // Wildflowers: the petals recoloured to each meadow colour; drifts pick one colour (PaintGrass).
                    for (int fc = 0; fc < FlowerColours.Length; fc++)
                    {
                        var v = FlowerColours[fc].keep ? dp : FlowerVariant(dp, fc);
                        if (v == null) continue;
                        protos.Add(v); orig.Add(l); bucket.Add(-1); flower.Add(fc);
                    }
                    continue;
                }
                if (isFlower[l] || dp == null || dp.prototype == null || !dp.usePrototypeMesh) { protos.Add(dp); orig.Add(l); bucket.Add(-1); flower.Add(-1); continue; }
                for (int g = 0; g < groups.Count; g++)
                {
                    var v = Variant(dp, groups[g].c);
                    if (v == null) { protos.Add(dp); orig.Add(l); bucket.Add(-1); flower.Add(-1); break; }
                    protos.Add(v); orig.Add(l); bucket.Add(g); flower.Add(-1);
                }
            }
            plan.Protos = protos.ToArray(); plan.Orig = orig.ToArray(); plan.Bucket = bucket.ToArray(); plan.Flower = flower.ToArray();
            return plan;
        }

        private static float Dist(Color a, Color b) { float r = a.r - b.r, g = a.g - b.g, bl = a.b - b.b; return Mathf.Sqrt(r * r + g * g + bl * bl); }

        private static void Note(string s) { if (Notes.Count < 8 && !Notes.Contains(s)) Notes.Add(s); }

        /// <summary>Average linear colour of a _Diffuse slice.</summary>
        private static bool coloursNoted;
        private static Color SliceColour(Texture2DArray arr, int k)
        {
            string key = arr.Pointer + ":" + k;
            if (sliceColour.TryGetValue(key, out var c)) return c;
            var px = GroundTextures.ReadSlice(arr, k, 32, false);
            double r = 0, g = 0, b = 0;
            foreach (var p in px) { r += Mathf.GammaToLinearSpace(p.r / 255f); g += Mathf.GammaToLinearSpace(p.g / 255f); b += Mathf.GammaToLinearSpace(p.b / 255f); }
            c = new Color((float)(r / px.Length), (float)(g / px.Length), (float)(b / px.Length), 1f);
            sliceColour[key] = c;
            return c;
        }

        /// <summary>A copy of the prefab with tinted materials. The game's renderer draws a terrain grass prefab through its
        /// BRGTerrainDetailOverride.overridePrefab, so that one is tinted as well and the copy points at it.</summary>
        private static GameObject TintedPrefab(GameObject prefab, string hex, Func<Material, Material> remat)
        {
            string key = prefab.Pointer + ":" + hex + ":" + Plugin.GrassDistance.Value.ToString("0") + ":" + Plugin.GrassColour.Value;
            if (prefabCache.TryGetValue(key, out var go) && go != null) return go;
            if (holder == null)
            {
                holder = new GameObject("BattleOverhaul grass variants");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
            }
            go = UnityEngine.Object.Instantiate(prefab, holder.transform);
            go.name = prefab.name + "~" + hex;
            ReachOut(go);
            bool any = false;
            foreach (var ov in go.GetComponentsInChildren<BRGInstancedRenderer.BRGTerrainDetailOverride>(true))
            {
                if (ov.overridePrefab == null) continue;
                var t = TintedPrefab(ov.overridePrefab, hex, remat);
                if (t != null) { ov.overridePrefab = t; any = true; }
            }
            foreach (var rend in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = rend.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var vm = remat(mats[i]);
                    if (vm != null) { mats[i] = vm; any = true; }
                }
                rend.sharedMaterials = mats;
            }
            if (!any) { UnityEngine.Object.Destroy(go); Note($"{prefab.name}: no tintable material"); return null; }
            prefabCache[key] = go;
            return go;
        }


        /// <summary>Grass clumps cull by LOD screen size (about 100 m on the map's prefabs), whatever the renderer's chunk
        /// distance: the last LOD's cut-off is lowered in proportion to the Grass distance setting.</summary>
        private static bool exLogged;
        /// <summary>Our grass and flower material copies: their shader fades grass out by itself (_CullFarStart/_CullFarDistance,
        /// 60 + 60 m), so the fade follows the Grass distance setting, live.</summary>
        internal static readonly List<Material> GrassMats = new();
        internal static void SetCull(float d)
        {
            GrassMats.RemoveAll(m => m == null);
            foreach (var m in GrassMats) { if (m.HasProperty("_CullFarStart")) m.SetFloat("_CullFarStart", d * 0.85f); if (m.HasProperty("_CullFarDistance")) m.SetFloat("_CullFarDistance", d * 0.15f); }
        }
        // Sunlight by distance: the grass shader lets the sun shine through the blades (transmission) and lights each
        // blade by its own normal, so from afar grass glows yellow against the ground. The cards' farther LODs get a copy
        // of their material lit like the ground: normals straight up, no transmission. Near blades keep their look.
        private static readonly Dictionary<IntPtr, Material> farMats = new();
        private static int farCount; private static bool farLogged;
        private static Material FarCopy(Material m)
        {
            if (m == null || !m.HasProperty("_NewNormal")) return m;
            if (farMats.TryGetValue(m.Pointer, out var f) && f != null) return f;
            f = new Material(m) { name = m.name + " far" };
            f.SetVector("_NewNormal", new Vector4(0f, 1f, 0f, 0f));
            if (f.HasProperty("_TransmissionEnable")) f.SetFloat("_TransmissionEnable", 0f);
            f.DisableKeyword("_MATERIAL_FEATURE_TRANSMISSION");
            if (f.HasProperty("_MaterialTypeMask")) f.SetFloat("_MaterialTypeMask", 1f); // standard, no transmission
            farMats[m.Pointer] = f; farCount++;
            return f;
        }
        private static void FarLight(GameObject go)
        {
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                for (int li = 1; li < lods.Length; li++)
                    foreach (var r in lods[li].renderers)
                    {
                        if (r == null) continue;
                        var mats = r.sharedMaterials;
                        for (int k = 0; k < mats.Length; k++) mats[k] = FarCopy(mats[k]);
                        r.sharedMaterials = mats;
                    }
            }
            if (!farLogged && farCount > 0) { farLogged = true; Plugin.Logger.LogInfo($"Grass far lighting: {farCount} far LOD materials lit like the ground ({go.name})"); }
        }

        // Ground-style lighting on every grass material (debug comparison and config "Grass lighting"): normals up and
        // no sun transmission, so the blades shade like the ground under them.
        private static readonly Dictionary<IntPtr, (Vector4 n, float te, float mask, bool kw)> lightSaved = new();
        internal static void GroundLight(bool on)
        {
            foreach (var m in GrassMats)
            {
                if (m == null || !m.HasProperty("_NewNormal")) continue;
                if (on)
                {
                    if (!lightSaved.ContainsKey(m.Pointer)) lightSaved[m.Pointer] = (m.GetVector("_NewNormal"), m.HasProperty("_TransmissionEnable") ? m.GetFloat("_TransmissionEnable") : 1f, m.HasProperty("_MaterialTypeMask") ? m.GetFloat("_MaterialTypeMask") : 32f, m.IsKeywordEnabled("_MATERIAL_FEATURE_TRANSMISSION"));
                    m.SetVector("_NewNormal", new Vector4(0f, 1f, 0f, 0f));
                    if (m.HasProperty("_TransmissionEnable")) m.SetFloat("_TransmissionEnable", 0f);
                    if (m.HasProperty("_MaterialTypeMask")) m.SetFloat("_MaterialTypeMask", 1f);
                    m.DisableKeyword("_MATERIAL_FEATURE_TRANSMISSION");
                }
                else if (lightSaved.TryGetValue(m.Pointer, out var s))
                {
                    m.SetVector("_NewNormal", s.n);
                    if (m.HasProperty("_TransmissionEnable")) m.SetFloat("_TransmissionEnable", s.te);
                    if (m.HasProperty("_MaterialTypeMask")) m.SetFloat("_MaterialTypeMask", s.mask);
                    if (s.kw) m.EnableKeyword("_MATERIAL_FEATURE_TRANSMISSION");
                }
            }
            if (!on) lightSaved.Clear();
        }

        private static void ReachOut(GameObject go)
        {
            float f = Math.Max(1f, Plugin.GrassDistance.Value / 100f);
            if (Plugin.GrassFarLight.Value) try { FarLight(go); } catch (Exception e) { Note("far light: " + e.Message); }
            foreach (var rr in go.GetComponentsInChildren<Renderer>(true)) foreach (var sm in rr.sharedMaterials) if (sm != null && sm.HasProperty("_CullFarStart") && !GrassMats.Contains(sm)) GrassMats.Add(sm);
            SetCull(Plugin.GrassDistance.Value);
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                if (lods == null || lods.Length == 0) continue;
                var last = lods[lods.Length - 1];
                last.screenRelativeTransitionHeight = Math.Max(1e-5f, last.screenRelativeTransitionHeight / f);
                lods[lods.Length - 1] = last;
                try { lg.SetLODs(lods); } catch (Exception e) { Note("LOD: " + e.Message); }
            }
            // The BRG renderer's own per-prefab culling: a minimum screen size, tuned for ~100 m (scaled first, so the
            // thinning set below is not scaled again).
            foreach (var ex in go.GetComponentsInChildren<BRGInstancedRenderer.BRGPrototypeExtraData>(true))
            {
                if (!exLogged) { exLogged = true; Plugin.Logger.LogInfo($"Grass prefab culling ({go.name}): minScreen {ex.minScreenSize}, distance density {ex.enableDistanceDensity} {ex.distanceDensityMode} start {ex.densityStartDistance}/{ex.densityStartScreenSize} end {ex.densityEndDistance} min {ex.densityMinFraction}"); }
                ex.minScreenSize /= f;
                ex.densityStartScreenSize /= f;
            }
            // Far grass: thinned with distance and no shadows past 120 m, or the renderer's buffers overflow (2 GB) and
            // every frame logs errors.
            try
            {
                var exd = go.GetComponent<BRGInstancedRenderer.BRGPrototypeExtraData>() ?? go.AddComponent<BRGInstancedRenderer.BRGPrototypeExtraData>();
                exd.overrideMaxShadowDistance = true;
                exd.maxShadowDistance = 120f;
                exd.enableDistanceDensity = true;
                exd.distanceDensityMode = BRGInstancedRenderer.DistanceDensityMode.RawDistance;
                exd.densityStartDistance = ThinStart;
                exd.densityEndDistance = Math.Max(ThinStart + 1f, Math.Min(Plugin.GrassDistance.Value, ThinEnd));
                exd.densityMinFraction = FarFraction(Plugin.GrassDistance.Value);
                if (!thinLogged) { thinLogged = true; Plugin.Logger.LogInfo($"Grass thinning: full to {ThinStart:0} m, {exd.densityMinFraction:0.###} of density from {exd.densityEndDistance:0} m to {Plugin.GrassDistance.Value:0} m"); }
            }
            catch (Exception e) { Note("thinning: " + e.Message); }
        }
        private static bool thinLogged;
        private const float ThinStart = 120f, ThinEnd = 400f, Budget = 450f;
        /// <summary>Density past the thinning ramp, so the instance count stays near that of full-density grass out to
        /// Budget metres whatever the distance.</summary>
        internal static float FarFraction(float d)
        {
            if (d <= ThinEnd) return 1f;
            float full = ThinStart * ThinStart, ramp = ThinEnd * ThinEnd - full, far = d * d - ThinEnd * ThinEnd;
            float m = (Budget * Budget - full - ramp * 0.5f) / (ramp * 0.5f + far); // full + ramp·(1+m)/2 + far·m = Budget²
            return Mathf.Clamp(m, 0.01f, 1f);
        }
        private static DetailPrototype CopyWith(DetailPrototype dp, GameObject go)
        {
            var v = new DetailPrototype { prototypeTexture = dp.prototypeTexture, minWidth = dp.minWidth, maxWidth = dp.maxWidth, minHeight = dp.minHeight, maxHeight = dp.maxHeight, noiseSeed = dp.noiseSeed, noiseSpread = dp.noiseSpread, density = dp.density, healthyColor = dp.healthyColor, dryColor = dp.dryColor, renderMode = dp.renderMode, usePrototypeMesh = dp.usePrototypeMesh, useDensityScaling = dp.useDensityScaling, alignToGround = dp.alignToGround, positionJitter = dp.positionJitter, holeEdgePadding = dp.holeEdgePadding, useInstancing = dp.useInstancing };
            v.m_TargetCoverage = dp.m_TargetCoverage;
            v.prototype = go;
            return v;
        }

        private static DetailPrototype Variant(DetailPrototype dp, Color lin)
        {
            string hex = ColorUtility.ToHtmlStringRGB(lin.gamma);
            var go = TintedPrefab(dp.prototype, hex, m => VariantMaterial(m, lin, hex));
            if (go == null) return null;
            var v = new DetailPrototype { prototypeTexture = dp.prototypeTexture, minWidth = dp.minWidth, maxWidth = dp.maxWidth, minHeight = dp.minHeight, maxHeight = dp.maxHeight, noiseSeed = dp.noiseSeed, noiseSpread = dp.noiseSpread, density = dp.density, healthyColor = dp.healthyColor, dryColor = dp.dryColor, renderMode = dp.renderMode, usePrototypeMesh = dp.usePrototypeMesh, useDensityScaling = dp.useDensityScaling, alignToGround = dp.alignToGround, positionJitter = dp.positionJitter, holeEdgePadding = dp.holeEdgePadding, useInstancing = dp.useInstancing };
            v.m_TargetCoverage = dp.m_TargetCoverage;
            v.prototype = go;
            return v;
        }

        private static Material VariantMaterial(Material m, Color lin, string hex)
        {
            if (m == null || !m.HasProperty("_BaseColorMap") || !m.HasProperty("_HealthyColor")) return null;
            string key = m.Pointer + ":" + hex + ":" + Plugin.GrassColour.Value;
            if (matCache.TryGetValue(key, out var vm) && vm != null) return vm;
            var src = m.GetTexture("_BaseColorMap");
            if (src == null) return null;
            var grey = Grey(src);
            vm = new Material(m) { name = m.name + "~" + hex };
            vm.SetTexture("_BaseColorMap", grey.tex);
            // Greyscale mean is 0.5 (linear): twice the ground colour gives the ground's average.
            var k = Correction();
            var healthy = new Color(lin.r * k.r, lin.g * k.g, lin.b * k.b) * (2f * Brightness);
            var dry = healthy; // one colour: the dry variant read yellow against the ground
            healthy.a = dry.a = 1f;
            vm.SetColor("_HealthyColor", healthy.gamma);
            if (vm.HasProperty("_DryColor")) vm.SetColor("_DryColor", dry.gamma);
            foreach (var sp in new[] { "_Smoothness", "_SmoothnessRemapMax", "_Glossiness", "_GlossMapScale" }) if (vm.HasProperty(sp)) vm.SetFloat(sp, vm.GetFloat(sp) * 0.4f); // blades read matte
            matCache[key] = vm;
            return vm;
        }


        // ---------------------------------------------------------------- wildflowers

        /// <summary>Meadow wildflower colours (sRGB petal colour; keep: the flower as it is) and each one's share of drifts.</summary>
        public static readonly (string name, Color c, bool keep, float share)[] FlowerColours =
        {
            ("white", new Color(0.95f, 0.94f, 0.88f), false, 0.34f),
            ("yellow", new Color(0.98f, 0.82f, 0.16f), false, 0.34f),
            ("blue", new Color(0.36f, 0.48f, 0.95f), false, 0.22f),
            ("own", Color.white, true, 0.10f),
        };

        private static DetailPrototype FlowerVariant(DetailPrototype dp, int fc)
        {
            string hex = "flower-" + FlowerColours[fc].name;
            var go = TintedPrefab(dp.prototype, hex, m => FlowerMaterial(m, fc));
            return go != null ? CopyWith(dp, go) : null;
        }

        /// <summary>The material with its petals recoloured: pixels away from leaf green take the new colour at their own
        /// brightness; stems and leaves keep theirs.</summary>
        private static Material FlowerMaterial(Material m, int fc)
        {
            if (m == null) return null;
            string prop = m.HasProperty("_BaseColorMap") ? "_BaseColorMap" : m.HasProperty("_BaseMap") ? "_BaseMap" : m.HasProperty("_MainTex") ? "_MainTex" : null;
            if (prop == null) return null;
            string key = m.Pointer + ":flower" + fc;
            if (matCache.TryGetValue(key, out var vm) && vm != null) return vm;
            var src = m.GetTexture(prop);
            if (src == null) return null;
            var tex = Petals(src, FlowerColours[fc].c, fc);
            vm = new Material(m) { name = m.name + "~" + FlowerColours[fc].name };
            vm.SetTexture(prop, tex);
            foreach (var sp in new[] { "_Smoothness", "_SmoothnessRemapMax", "_Glossiness", "_GlossMapScale" }) if (vm.HasProperty(sp)) vm.SetFloat(sp, vm.GetFloat(sp) * 0.4f);
            matCache[key] = vm;
            return vm;
        }

        private static readonly Dictionary<string, Texture2D> petalCache = new();

        private static Texture2D Petals(Texture src, Color target, int fc)
        {
            string key = src.Pointer + ":" + fc;
            if (petalCache.TryGetValue(key, out var t) && t != null) return t;
            int size = Math.Min(1024, src.width);
            var px = GroundTextures.ReadBack(src, size, false);
            int petals = 0;
            float tMax = Math.Max(target.r, Math.Max(target.g, target.b));
            for (int i = 0; i < px.Length; i++)
            {
                var p = px[i];
                if (p.a < 8) continue;
                Color.RGBToHSV(new Color(p.r / 255f, p.g / 255f, p.b / 255f), out float h, out float s, out float v);
                float deg = h * 360f;
                // Leaf green (about 60–170°) stays; saturated colour elsewhere, or very bright pale pixels, are petals.
                float green = Mathf.Clamp01(1f - Mathf.Abs(deg - 115f) / 70f) * Mathf.Clamp01(s * 4f);
                float petal = Mathf.Clamp01(Math.Max(Mathf.Clamp01((s - 0.2f) * 3f), Mathf.Clamp01((v - 0.75f) * 4f) * Mathf.Clamp01((0.35f - s) * 4f))) * (1f - green);
                if (petal <= 0.01f) continue;
                petals++;
                float k = v / Math.Max(tMax, 1e-3f);
                var nc = new Color(target.r * k, target.g * k, target.b * k);
                var oc = new Color(p.r / 255f, p.g / 255f, p.b / 255f);
                var c = Color.Lerp(oc, nc, petal);
                px[i] = new Color32((byte)Mathf.Clamp(c.r * 255f, 0, 255), (byte)Mathf.Clamp(c.g * 255f, 0, 255), (byte)Mathf.Clamp(c.b * 255f, 0, 255), p.a);
            }
            t = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = src.name + " (" + FlowerColours[fc].name + ")", wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(true, false);
            t.Compress(true);
            t.Apply(false, true);
            petalCache[key] = t;
            Note($"{src.name} → {FlowerColours[fc].name}: {petals * 100 / Math.Max(1, px.Length)}% petal pixels");
            return t;
        }
        /// <summary>The texture's luminance, scaled so the opaque pixels average 0.5 (linear); alpha kept.</summary>
        private static (Texture2D tex, float mean) Grey(Texture src)
        {
            if (greyOf.TryGetValue(src.Pointer, out var g) && g.tex != null) return g;
            int size = Math.Min(1024, src.width);
            var px = GroundTextures.ReadBack(src, size, false);
            var lum = new float[px.Length];
            double sum = 0; int n = 0;
            for (int i = 0; i < px.Length; i++)
            {
                var p = px[i];
                float l = 0.2126f * Mathf.GammaToLinearSpace(p.r / 255f) + 0.7152f * Mathf.GammaToLinearSpace(p.g / 255f) + 0.0722f * Mathf.GammaToLinearSpace(p.b / 255f);
                lum[i] = l;
                if (p.a > 128) { sum += l; n++; }
            }
            float mean = n > 0 ? (float)(sum / n) : 0.25f, k = 0.5f / Math.Max(mean, 1e-3f);
            for (int i = 0; i < px.Length; i++)
            {
                byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(lum[i] * k)) * 255f), 0, 255);
                px[i] = new Color32(v, v, v, px[i].a);
            }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = src.name + " (grey)", wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(true, false);
            t.Compress(true);
            t.Apply(false, true);
            g = (t, mean);
            greyOf[src.Pointer] = g;
            Note($"{src.name}: mean {mean:0.000}");
            return g;
        }
    }
}
