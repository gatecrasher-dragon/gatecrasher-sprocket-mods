using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Our own meadow grass and flower cards (Assets\Meadow\Cards: &lt;Card&gt;_Color.png, &lt;Card&gt;_Normal.png and
    /// &lt;Card&gt;.txt, packed offline from CC0 scans by Prerender's cardpack mode). Each card is a copy of the map's own
    /// flower prefab (its foliage shader, wind and renderer set-up) with a clump mesh built here from the atlas pieces.
    /// They keep their own colours: they are added after the grass tinting.
    /// </summary>
    internal static class MeadowCards
    {
        internal sealed class Card
        {
            public string Name; public bool Flower; public float Density; public DetailPrototype Proto;
        }

        private sealed class Piece { public string Kind; public float U0, V0, U1, V1, Aspect; }

        // Name, flower, instances per detail cell at full weight, clump recipe.
        private static readonly (string name, bool flower, float density)[] Recipes =
        {
            ("GrassLeafy", false, 1.7f), ("GrassSeed", false, 0.1f), ("GrassSpike", false, 0.3f), // a thick leafy sward; seed plumes rare
            ("Daisy", true, 0.7f), ("Buttercup", true, 0.8f), ("Cornflower", true, 0.5f),
        };

        private static List<Card> cards;
        private static IntPtr builtFrom;
        private static GameObject holder;
        private static bool missingLogged;
        internal static readonly List<string> Notes = new();

        internal static string Folder => Path.Combine(AssetFolder.Root, "Meadow", "Cards");

        /// <summary>The cards, built once from the first flower (or any mesh) prototype of the tile.</summary>
        internal static List<Card> Get(Il2CppReferenceArray<DetailPrototype> dps)
        {
            if (!Directory.Exists(Folder) || dps == null) { if (!missingLogged) { missingLogged = true; Plugin.Logger.LogInfo("Meadow cards: none (no " + Folder + ")"); } return null; }
            DetailPrototype tpl = null;
            foreach (var dp in dps)
                if (dp != null && dp.usePrototypeMesh && dp.prototype != null && (tpl == null || dp.prototype.name.IndexOf("flower", StringComparison.OrdinalIgnoreCase) >= 0 && tpl.prototype.name.IndexOf("flower", StringComparison.OrdinalIgnoreCase) < 0)) tpl = dp;
            if (tpl == null) { if (!missingLogged) { missingLogged = true; Plugin.Logger.LogInfo("Meadow cards: none (the tile has no mesh grass to copy)"); } return null; }
            if (cards != null && holder != null) return cards; // built once a session, from the first tile's template
            cards = new List<Card>();
            builtFrom = tpl.prototype.Pointer;
            Notes.Clear();
            if (holder == null)
            {
                holder = new GameObject("BattleOverhaul meadow cards");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
            }
            var rng = new System.Random(7);
            foreach (var (name, flower, density) in Recipes)
            {
                try
                {
                    var pieces = ReadPieces(Path.Combine(Folder, name + ".txt"));
                    var col = LoadTex(Path.Combine(Folder, name + "_Color.png"), false, true);
                    var nor = LoadTex(Path.Combine(Folder, name + "_Normal.png"), true, false);
                    if (pieces == null || col == null) { Notes.Add(name + ": missing"); continue; }
                    var full = Clump(name, pieces, rng, 1f);
                    var lite = Clump(name + " far", pieces, rng, 0.5f);
                    var go = MakePrefab(tpl.prototype, name, full, lite, col, nor);
                    if (go == null) { Notes.Add(name + ": no material"); continue; }
                    var p = new DetailPrototype
                    {
                        prototype = go, usePrototypeMesh = true, renderMode = DetailRenderMode.VertexLit, useInstancing = true, // drawn instanced, like the map's meadow_02 grass
                        minWidth = 0.8f, maxWidth = 1.25f, minHeight = 0.75f * Plugin.GrassHeight.Value, maxHeight = 1.35f * Plugin.GrassHeight.Value,
                        noiseSeed = tpl.noiseSeed + cards.Count + 1, noiseSpread = tpl.noiseSpread, density = tpl.density,
                        healthyColor = Color.white, dryColor = Color.white, useDensityScaling = tpl.useDensityScaling,
                        alignToGround = tpl.alignToGround, positionJitter = tpl.positionJitter, holeEdgePadding = tpl.holeEdgePadding,
                    };
                    p.m_TargetCoverage = tpl.m_TargetCoverage;
                    cards.Add(new Card { Name = name, Flower = flower, Density = density, Proto = p });
                }
                catch (Exception e) { Notes.Add(name + ": " + e.Message); }
            }
            Plugin.Logger.LogInfo($"Meadow cards: {cards.Count} from {tpl.prototype.name} ({string.Join(", ", cards.ConvertAll(c => c.Name))}){(Notes.Count > 0 ? "; " + string.Join("; ", Notes) : "")}");
            return cards;
        }

        private static List<Piece> ReadPieces(string path)
        {
            if (!File.Exists(path)) return null;
            var l = new List<Piece>();
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.StartsWith("#")) continue;
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 6) continue;
                float P(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                l.Add(new Piece { Kind = f[0], U0 = P(1), V0 = P(2), U1 = P(3), V1 = P(4), Aspect = P(5) });
            }
            return l.Count > 0 ? l : null;
        }

        private static List<Piece> Of(List<Piece> all, string kind) { var l = all.FindAll(p => p.Kind == kind); return l.Count > 0 ? l : all; }

        // ------------------------------------------------------------------ mesh

        private sealed class MeshData
        {
            public readonly List<Vector3> V = new(), N = new();
            public readonly List<Vector2> UV = new();
            public readonly List<float> H = new(); // height share, for wind weights
            public readonly List<int> T = new();
        }

        /// <summary>A clump: blades, seed heads or flowers on stems, in about a 0.35 m circle. keep &lt; 1 drops items
        /// for the far LODs.</summary>
        private static Mesh Clump(string name, List<Piece> pieces, System.Random rng, float keep)
        {
            var d = new MeshData();
            float R() => (float)rng.NextDouble();
            List<Piece> blades = Of(pieces, "blade");
            switch (name)
            {
                case "GrassLeafy":
                    // Wild, uneven sward: many blades, from short to knee high, leaning every way.
                    for (int i = 0; i < 16; i++) if (R() < keep) Blade(d, Pick(blades, rng), rng, 0.35f + R() * R() * 0.85f, 0.38f, 0.05f);
                    break;
                case "GrassSeed":
                    for (int i = 0; i < 6; i++) if (R() < keep) Blade(d, Pick(Of(pieces, "seed"), rng), rng, 0.85f + R() * 0.45f, 0.25f, 0.16f);
                    for (int i = 0; i < 5; i++) if (R() < keep) Blade(d, Pick(blades, rng), rng, 0.35f + R() * 0.3f, 0.25f, 0.05f);
                    break;
                case "GrassSpike":
                    for (int i = 0; i < 6; i++) if (R() < keep) Blade(d, Pick(Of(pieces, "spike"), rng), rng, 0.7f + R() * 0.4f, 0.25f, 0.06f);
                    for (int i = 0; i < 5; i++) if (R() < keep) Blade(d, Pick(blades, rng), rng, 0.35f + R() * 0.3f, 0.25f, 0.05f);
                    break;
                default: // flowers: heads on thin stems, a few blades at the foot
                    float head = name == "Daisy" ? 0.075f : name == "Buttercup" ? 0.05f : 0.06f;
                    var heads = Of(pieces, "head");
                    var stems = blades.FindAll(p => p.Aspect > 10f); if (stems.Count == 0) stems = blades;
                    for (int i = 0; i < 6; i++)
                    {
                        if (R() >= keep) continue;
                        float h = 0.4f + R() * 0.35f;
                        var top = Blade(d, Pick(stems, rng), rng, h, 0.2f, 0.012f);
                        Head(d, Pick(heads, rng), rng, top, head * (0.8f + R() * 0.4f));
                    }
                    for (int i = 0; i < 4; i++) if (R() < keep) Blade(d, Pick(blades, rng), rng, 0.3f + R() * 0.25f, 0.2f, 0.04f);
                    break;
            }
            var m = new Mesh { name = "BattleOverhaul " + name };
            m.vertices = new Il2CppStructArray<Vector3>(d.V.ToArray());
            m.normals = new Il2CppStructArray<Vector3>(d.N.ToArray());
            m.uv = new Il2CppStructArray<Vector2>(d.UV.ToArray());
            var c = new Color[d.V.Count];
            for (int i = 0; i < c.Length; i++) { float h = d.H[i]; c[i] = new Color(h, h, h, 1f); }
            m.colors = new Il2CppStructArray<Color>(c);
            m.triangles = new Il2CppStructArray<int>(d.T.ToArray());
            m.RecalculateTangents();
            m.RecalculateBounds();
            m.UploadMeshData(false); // kept readable: the terrain may read detail meshes on the CPU
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return m;
        }

        private static Piece Pick(List<Piece> l, System.Random rng) => l[rng.Next(l.Count)];

        /// <summary>One upright card, bending as it rises; width from the piece's own shape (capped). Returns its tip.</summary>
        private static Vector3 Blade(MeshData d, Piece p, System.Random rng, float h, float spread, float maxW)
        {
            float a = (float)(rng.NextDouble() * Math.PI * 2), r = spread * MathF.Sqrt((float)rng.NextDouble());
            var root = new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
            float yaw = (float)(rng.NextDouble() * Math.PI * 2);
            var side = new Vector3(MathF.Cos(yaw), 0f, MathF.Sin(yaw));
            var face = new Vector3(-side.z, 0f, side.x);
            float w = Math.Min(maxW, h / Math.Max(1f, p.Aspect)) * 1.0f;
            float lean = 0.08f + (float)rng.NextDouble() * 0.25f; // tip offset as a share of height
            var leanDir = (root.sqrMagnitude > 1e-4f ? root.normalized : face) * 0.6f + face * ((float)rng.NextDouble() - 0.5f);
            int baseIdx = d.V.Count;
            const int Rows = 4;
            Vector3 tip = root;
            for (int k = 0; k <= Rows; k++)
            {
                float t = (float)k / Rows;
                var c = root + Vector3.up * (h * t * (1f - 0.15f * t * lean * 3f)) + leanDir * (h * lean * t * t);
                float v = p.V0 + (p.V1 - p.V0) * t;
                var n = (Vector3.up * 0.55f + face * 0.45f).normalized;
                d.V.Add(c - side * (w * 0.5f)); d.N.Add(n); d.UV.Add(new Vector2(p.U0, v)); d.H.Add(t);
                d.V.Add(c + side * (w * 0.5f)); d.N.Add(n); d.UV.Add(new Vector2(p.U1, v)); d.H.Add(t);
                tip = c;
            }
            for (int k = 0; k < Rows; k++)
            {
                int i0 = baseIdx + k * 2;
                d.T.Add(i0); d.T.Add(i0 + 2); d.T.Add(i0 + 1);
                d.T.Add(i0 + 1); d.T.Add(i0 + 2); d.T.Add(i0 + 3);
            }
            return tip;
        }

        /// <summary>A flower head: a square card at the stem tip, facing up and out.</summary>
        private static void Head(MeshData d, Piece p, System.Random rng, Vector3 at, float size)
        {
            float yaw = (float)(rng.NextDouble() * Math.PI * 2), tilt = 0.35f + (float)rng.NextDouble() * 0.5f; // radians from facing up
            var outDir = new Vector3(MathF.Cos(yaw), 0f, MathF.Sin(yaw));
            var n = (Vector3.up * MathF.Cos(tilt) + outDir * MathF.Sin(tilt)).normalized;
            var ax = Vector3.Cross(n, Vector3.up).normalized;
            if (ax.sqrMagnitude < 1e-4f) ax = Vector3.right;
            var ay = Vector3.Cross(ax, n).normalized;
            float hw = size * 0.5f;
            var c = at + n * 0.004f;
            int b = d.V.Count;
            d.V.Add(c - ax * hw - ay * hw); d.UV.Add(new Vector2(p.U0, p.V0));
            d.V.Add(c + ax * hw - ay * hw); d.UV.Add(new Vector2(p.U1, p.V0));
            d.V.Add(c - ax * hw + ay * hw); d.UV.Add(new Vector2(p.U0, p.V1));
            d.V.Add(c + ax * hw + ay * hw); d.UV.Add(new Vector2(p.U1, p.V1));
            for (int i = 0; i < 4; i++) { d.N.Add(n); d.H.Add(1f); }
            d.T.Add(b); d.T.Add(b + 2); d.T.Add(b + 1);
            d.T.Add(b + 1); d.T.Add(b + 2); d.T.Add(b + 3);
        }

        // ------------------------------------------------------------------ prefab and material

        private static GameObject MakePrefab(GameObject tpl, string name, Mesh full, Mesh lite, Texture2D col, Texture2D nor)
        {
            var go = UnityEngine.Object.Instantiate(tpl, holder.transform);
            go.name = "BattleOverhaul " + name;
            bool any = Dress(go, full, lite, col, nor);
            foreach (var ov in go.GetComponentsInChildren<BRGInstancedRenderer.BRGTerrainDetailOverride>(true))
            {
                if (ov.overridePrefab == null) continue;
                var o = UnityEngine.Object.Instantiate(ov.overridePrefab, holder.transform);
                o.name = go.name + " (draw)";
                if (Dress(o, full, lite, col, nor)) { ov.overridePrefab = o; any = true; }
            }
            if (!any) { UnityEngine.Object.Destroy(go); return null; }
            return go;
        }

        private static readonly Dictionary<IntPtr, Material> matCache = new();
        private static Texture2D mask;

        /// <summary>Our mesh on every renderer (the lighter one past the first LOD), our textures on a copy of each material.</summary>
        private static bool Dress(GameObject go, Mesh full, Mesh lite, Texture2D col, Texture2D nor)
        {
            var lodOf = new Dictionary<IntPtr, int>();
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                for (int i = 0; i < lods.Length; i++) foreach (var r in lods[i].renderers) if (r != null) lodOf[r.Pointer] = i;
            }
            bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<Renderer>();
                int lod = r != null && lodOf.TryGetValue(r.Pointer, out var li) ? li : 0;
                mf.sharedMesh = lod == 0 ? full : lite;
            }
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = Material(mats[i], col, nor);
                    if (m != null) { mats[i] = m; any = true; }
                }
                r.sharedMaterials = mats;
            }
            Reach(go);
            return any;
        }

        private static Material Material(Material src, Texture2D col, Texture2D nor)
        {
            if (src == null) return null;
            string prop = src.HasProperty("_BaseColorMap") ? "_BaseColorMap" : src.HasProperty("_BaseMap") ? "_BaseMap" : src.HasProperty("_MainTex") ? "_MainTex" : null;
            if (prop == null) return null;
            var key = (IntPtr)((long)src.Pointer ^ ((long)col.Pointer << 1));
            if (matCache.TryGetValue(key, out var vm) && vm != null) return vm;
            if (mask == null)
            {
                mask = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "BattleOverhaul card mask" };
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = new Color32(0, 255, 0, 64); // not metal, no occlusion, matt
                mask.SetPixels32(new Il2CppStructArray<Color32>(px));
                mask.Apply(false, true);
                mask.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            vm = new Material(src) { name = src.name + "~" + col.name };
            vm.SetTexture(prop, col);
            if (nor != null) foreach (var np in new[] { "_NormalMap", "_BumpMap" }) if (vm.HasProperty(np)) vm.SetTexture(np, nor);
            if (vm.HasProperty("_MaskMap")) vm.SetTexture("_MaskMap", mask);
            foreach (var cp in new[] { "_BaseColor", "_Color" }) if (vm.HasProperty(cp)) vm.SetColor(cp, Color.white);
            vm.enableInstancing = true;
            vm.hideFlags = HideFlags.DontUnloadUnusedAsset;
            matCache[key] = vm;
            return vm;
        }

        /// <summary>Like the tinted grass: fades with the Grass distance setting, culls and thins the same way.</summary>
        private static void Reach(GameObject go)
        {
            float f = Math.Max(1f, Plugin.GrassDistance.Value / 100f);
            foreach (var rr in go.GetComponentsInChildren<Renderer>(true)) foreach (var sm in rr.sharedMaterials) if (sm != null && sm.HasProperty("_CullFarStart") && !GrassTint.GrassMats.Contains(sm)) GrassTint.GrassMats.Add(sm);
            GrassTint.SetCull(Plugin.GrassDistance.Value);
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                if (lods == null || lods.Length == 0) continue;
                var last = lods[lods.Length - 1];
                last.screenRelativeTransitionHeight = Math.Max(1e-5f, last.screenRelativeTransitionHeight / f);
                lods[lods.Length - 1] = last;
                try { lg.SetLODs(lods); } catch { }
            }
            foreach (var ex in go.GetComponentsInChildren<BRGInstancedRenderer.BRGPrototypeExtraData>(true)) { ex.minScreenSize /= f; ex.densityStartScreenSize /= f; }
            try
            {
                var exd = go.GetComponent<BRGInstancedRenderer.BRGPrototypeExtraData>() ?? go.AddComponent<BRGInstancedRenderer.BRGPrototypeExtraData>();
                exd.overrideMaxShadowDistance = true;
                exd.maxShadowDistance = 120f;
                exd.enableDistanceDensity = true;
                exd.distanceDensityMode = BRGInstancedRenderer.DistanceDensityMode.RawDistance;
                exd.densityStartDistance = 120f;
                exd.densityEndDistance = Math.Max(121f, Math.Min(Plugin.GrassDistance.Value, 400f));
                exd.densityMinFraction = GrassTint.FarFraction(Plugin.GrassDistance.Value);
            }
            catch { }
        }

        /// <summary>A card atlas; the colour one keeps its cut-out from thinning away in the small mips.</summary>
        private static Texture2D LoadTex(string path, bool linear, bool keepAlpha)
        {
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(path) };
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) { UnityEngine.Object.Destroy(t); return null; }
            t.Apply(true);
            if (keepAlpha)
                for (int mip = 1; mip < t.mipmapCount; mip++)
                {
                    var px = t.GetPixels32(mip);
                    float gain = 1f + 0.35f * mip;
                    for (int i = 0; i < px.Length; i++) { var p = px[i]; p.a = (byte)Math.Min(255, (int)(p.a * gain)); px[i] = p; }
                    t.SetPixels32(px, mip);
                }
            t.Apply(false);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 4;
            try { t.Compress(true); } catch { }
            t.Apply(false, true);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }
    }
}
