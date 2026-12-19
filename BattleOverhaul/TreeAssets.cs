using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.TreeDestruction;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// The map's own trees and bushes (Assets\Meadow\Trees, from Prerender trees): oak, beech and lime, mature and young,
    /// and hazel, blackthorn and privet bushes. Each becomes a terrain tree prototype cloned from one of the template's
    /// destructible trees (so it breaks and bends like the game's own), with its look swapped for our four levels of
    /// detail (the last two crossed cards) and the vanilla tree's own materials carrying our textures.
    /// </summary>
    internal static class TreeAssets
    {
        private static bool fadeLogged;
        public const string Prefix = "BO tree ";
        public static string Report = "";

        private sealed class Model
        {
            public string Name, Species, Layer; public float Height, TrunkR, Width;
            public Mesh[] Lods; public List<string>[] LodMats; public string Dir;
            public GameObject Template;
            public GameObject Interior; // the same tree with every level, switched down and culled sooner: deep in a forest
        }

        private static List<Model> models;
        private static GameObject holder;
        private static readonly Dictionary<string, Material> mats = new();

        private static string Folder => Path.Combine(AssetFolder.Root, "Meadow", "Trees");

        /// <summary>Our prototypes, appended to the tile's (once). False when there are none to add.</summary>
        public static bool Add(Terrain t)
        {
            var td = t.terrainData;
            var protos = td.treePrototypes;
            if (protos == null) return false;
            foreach (var p in protos) if (IsOurs(p?.prefab)) return true;
            var list = Models(protos);
            if (list.Count == 0) return false;
            var interiors = list.FindAll(x => x.Interior != null);
            var all = new Il2CppReferenceArray<TreePrototype>(protos.Length + list.Count + interiors.Count);
            for (int i = 0; i < protos.Length; i++) all[i] = protos[i];
            for (int i = 0; i < list.Count; i++) all[protos.Length + i] = new TreePrototype { prefab = list[i].Template, bendFactor = 0f };
            for (int i = 0; i < interiors.Count; i++) all[protos.Length + list.Count + i] = new TreePrototype { prefab = interiors[i].Interior, bendFactor = 0f };
            td.treePrototypes = all;
            return true;
        }

        public static bool IsOurs(GameObject pf) => pf != null && (pf.name ?? "").StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>One of our cheaper interior variants (planted only by the forest interior pass).</summary>
        public static bool IsInterior(GameObject pf) { if (models == null || pf == null) return false; foreach (var m in models) if (m.Interior == pf) return true; return false; }

        /// <summary>The interior variant of one of our full-detail prototypes, or null.</summary>
        public static GameObject InteriorOf(GameObject pf) { if (models == null || pf == null) return null; foreach (var m in models) if (m.Template == pf) return m.Interior; return null; }

        /// <summary>The species of one of our prototypes (Oak, Spruce, Pine, Hazel...), or "" for any other.</summary>
        public static string SpeciesOf(GameObject pf)
        {
            if (models == null || pf == null) return "";
            foreach (var m in models) if ((m.Template == pf || m.Interior == pf)) return m.Species;
            return "";
        }

        /// <summary>Height, crown width and trunk radius (metres at scale 1) of one of our prototypes; false for any other.</summary>
        public static bool SizeOf(GameObject pf, out float height, out float width, out float trunkR)
        {
            height = width = trunkR = 0f;
            if (models == null || pf == null) return false;
            foreach (var m in models) if ((m.Template == pf || m.Interior == pf)) { height = m.Height; width = m.Width; trunkR = m.TrunkR; return true; }
            return false;
        }

        /// <summary>Big (a mature tree), small (a young tree) or bush, for one of our prototypes.</summary>
        public static string LayerOf(GameObject pf)
        {
            if (models == null || pf == null) return "small";
            foreach (var m in models) if ((m.Template == pf || m.Interior == pf)) return m.Layer;
            return "small";
        }

        private static List<Model> Models(Il2CppReferenceArray<TreePrototype> protos)
        {
            if (models != null) return models;
            models = new List<Model>();
            var notes = new List<string>();
            try
            {
                string info = Path.Combine(Folder, "Trees.txt");
                if (!File.Exists(info)) { Report = "none (no " + info + ")"; return models; }
                // Templates: the smallest destructible tree for young trees and bushes, the biggest tree for mature ones.
                GameObject small = null, big = null; float hs = float.MaxValue, hb = 0f;
                foreach (var tp in protos)
                {
                    var pf = tp?.prefab;
                    if (pf == null || IsOurs(pf)) continue;
                    string n = pf.name ?? "";
                    if (n.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Stone", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    float h = 0f;
                    foreach (var r in pf.GetComponentsInChildren<Renderer>(true)) h = Math.Max(h, r.bounds.size.y);
                    bool destructible = pf.GetComponentInChildren<DestructableTree>(true) != null;
                    if (destructible && h > 1.5f && h < hs) { hs = h; small = pf; }
                    if (h > hb) { hb = h; big = pf; }
                }
                if (small == null) small = big;
                if (small == null) { Report = "none (no template tree to copy)"; return models; }
                notes.Add("small on " + Describe(small));
                if (big != null && big != small) notes.Add("big on " + Describe(big));
                holder = new GameObject("BattleOverhaul tree templates");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                holder.hideFlags = HideFlags.HideAndDontSave;

                var inv = System.Globalization.CultureInfo.InvariantCulture;
                foreach (var raw in File.ReadAllLines(info))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length < 6) continue;
                    var m = new Model
                    {
                        Name = f[0], Species = f[1], Layer = f[2], Dir = Folder,
                        Height = float.Parse(f[3], inv), TrunkR = float.Parse(f[4], inv), Width = float.Parse(f[5], inv),
                    };
                    try
                    {
                        m.Lods = new Mesh[4]; m.LodMats = new List<string>[4];
                        for (int l = 0; l < 4; l++)
                        {
                            string obj = Path.Combine(Folder, $"{m.Name}_LOD{l}.obj");
                            if (File.Exists(obj)) { m.Lods[l] = AssetFolder.ReadObjMesh(obj, out var names, out _); m.LodMats[l] = names; }
                        }
                        if (m.Lods[0] == null) { notes.Add(m.Name + ": no LOD0"); continue; }
                        m.Template = Build(m, m.Layer == "big" && big != null ? big : small, notes);
                        if (m.Template != null) m.Interior = Build(m, m.Layer == "big" && big != null ? big : small, notes, true);
                        if (m.Template != null) models.Add(m);
                    }
                    catch (Exception e) { notes.Add($"{m.Name}: {e.Message}"); }
                }
                Report = $"{models.Count} trees and bushes ({string.Join(", ", models.ConvertAll(x => x.Name))}); " + string.Join("; ", notes);
            }
            catch (Exception e) { Report = "failed: " + e.Message; }
            Plugin.Logger.LogInfo("Generated map trees: " + Report);
            return models;
        }

        /// <summary>What a template tree is made of, for the log: renderers, materials, shaders, LODs, colliders.</summary>
        private static string Describe(GameObject pf)
        {
            var sb = new System.Text.StringBuilder(pf.name + $" (layer {pf.layer}");
            var lg = pf.GetComponentInChildren<LODGroup>(true);
            if (lg != null) sb.Append($", {lg.lodCount} LODs");
            foreach (var r in pf.GetComponentsInChildren<Renderer>(true))
            {
                sb.Append($"; {r.name}:");
                foreach (var m in r.sharedMaterials)
                    if (m != null) sb.Append($" {m.name} [{m.shader?.name}; kw {string.Join(",", m.shaderKeywords)}]");
            }
            var cap = pf.GetComponentInChildren<CapsuleCollider>(true);
            if (cap != null) sb.Append($"; capsule r {cap.radius:0.##} h {cap.height:0.#}");
            var dt = pf.GetComponentInChildren<DestructableTree>(true);
            if (dt != null) sb.Append($"; destructible mass {dt.mass:0} bend {dt.maxBendBackForce:0}");
            if (pf.GetComponentInChildren<BRGInstancedRenderer.BRGPrototypeExtraData>(true) != null) sb.Append("; BRG extra data");
            return sb.Append(')').ToString();
        }

        private static bool IsLeafMaterial(Material m)
        {
            if (m == null) return false;
            string n = (m.name ?? "").ToLowerInvariant();
            if (n.Contains("leaf") || n.Contains("leaves") || n.Contains("foliage") || n.Contains("crown") || n.Contains("branch")) return true;
            if (m.HasProperty("_AlphaCutoffEnable") && m.GetFloat("_AlphaCutoffEnable") > 0.5f) return true;
            foreach (var k in m.shaderKeywords) if (k == "_ALPHATEST_ON") return true;
            return false;
        }

        /// <summary>A copy of the template's leaf or bark material carrying one of our texture sets.</summary>
        private static Material Copy(Material from, string dir, string map, string key, bool cutout)
        {
            if (mats.TryGetValue(key, out var have) && have != null) return have;
            var m = new Material(from) { name = "BattleOverhaul " + key, hideFlags = HideFlags.DontUnloadUnusedAsset };
            var col = cutout ? LoadCutout(Path.Combine(dir, map + ".png")) : AssetFolder.LoadTexture(Path.Combine(dir, map + ".png"), false);
            var nor = AssetFolder.LoadTexture(Path.Combine(dir, map + "_n.png"), true);
            var msk = AssetFolder.LoadTexture(Path.Combine(dir, map + "_m.png"), true);
            foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_BaseMap", "_Albedo" }) if (col != null && m.HasProperty(p)) m.SetTexture(p, col);
            foreach (var p in new[] { "_NormalMap", "_BumpMap" }) if (nor != null && m.HasProperty(p)) m.SetTexture(p, nor);
            if (msk != null && m.HasProperty("_MaskMap")) m.SetTexture("_MaskMap", msk);
            foreach (var p in new[] { "_BaseColor", "_Color", "_HealthyColor", "_DryColor" }) if (m.HasProperty(p)) m.SetColor(p, Color.white);
            m.enableInstancing = true;
            mats[key] = m;
            return m;
        }


        /// <summary>A cut-out texture whose smaller mips keep the top level's coverage (alpha ≥ 0.5), so leaves do not thin
        /// out and vanish with distance.</summary>
        private static Texture2D LoadCutout(string path)
        {
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = Path.GetFileName(path), hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) return null;
            float Cover(Color32[] px, float s) { int n = 0; foreach (var p in px) if (p.a * s >= 127.5f) n++; return n / (float)Math.Max(1, px.Length); }
            float want = Cover(t.GetPixels32(0), 1f);
            for (int m = 1; m < t.mipmapCount; m++)
            {
                var px = (Color32[])t.GetPixels32(m);
                if (px.Length < 4) break;
                float lo = 0.5f, hi = 8f;
                for (int it = 0; it < 14; it++) { float mid = (lo + hi) * 0.5f; if (Cover(px, mid) < want) lo = mid; else hi = mid; }
                float s = (lo + hi) * 0.5f;
                for (int i = 0; i < px.Length; i++) px[i].a = (byte)Math.Min(255, (int)(px[i].a * s));
                t.SetPixels32(new Il2CppStructArray<Color32>(px), m);
            }
            t.Apply(false);
            t.wrapMode = TextureWrapMode.Clamp; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4;
            return t;
        }
        private static GameObject Build(Model m, GameObject template, List<string> notes, bool interior = false)
        {
            // The template's materials: leaf (alpha-cut) and bark.
            Material leaf = null, bark = null;
            foreach (var r in template.GetComponentsInChildren<Renderer>(true))
                foreach (var mt in r.sharedMaterials)
                {
                    if (mt == null) continue;
                    if (IsLeafMaterial(mt)) leaf ??= mt; else bark ??= mt;
                }
            if (leaf == null || bark == null) { notes.Add($"{m.Name}: template has no {(leaf == null ? "leaf" : "bark")} material"); if (leaf == null && bark == null) return null; leaf ??= bark; bark ??= leaf; }

            var go = UnityEngine.Object.Instantiate(template, holder.transform);
            go.name = Prefix + m.Name + (interior ? " interior" : "");
            var vanillaFade = LODFadeMode.None; bool vanillaAnim = false;
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true)) { vanillaFade = lg.fadeMode; vanillaAnim = lg.animateCrossFading; UnityEngine.Object.DestroyImmediate(lg); }
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { var mf = r.GetComponent<MeshFilter>(); UnityEngine.Object.DestroyImmediate(r); if (mf != null) UnityEngine.Object.DestroyImmediate(mf); }

            var barkM = Copy(bark, m.Dir, m.Species + "Bark", m.Species + " bark", false);
            var leafM = Copy(leaf, m.Dir, m.Species + "Leaf", m.Species + " leaf", true);
            var cardM = Copy(leaf, m.Dir, m.Name + "Card", m.Name + " card", true);
            bool bush = m.Layer == "bush";
            float[] screen = bush ? new[] { 0.15f, 0.06f, 0.025f, 0.005f } : new[] { 0.32f, 0.13f, 0.05f, 0.005f };
            // Deep in a forest: down a level about twice as near, cards sooner, and gone once small (it is behind other trees).
            if (interior) screen = bush ? new[] { 0.4f, 0.16f, 0.07f, 0.03f } : new[] { 0.6f, 0.3f, 0.12f, 0.025f };
            if (interior && Plugin.ForestInteriorCull != null) screen[3] = Math.Max(screen[2] * 0.5f, Plugin.ForestInteriorCull.Value);
            var lods = new List<LOD>();
            for (int l = 0; l < 4; l++)
            {
                if (m.Lods[l] == null) continue;
                var c = new GameObject("LOD" + l);
                c.transform.SetParent(go.transform, false);
                c.layer = go.layer;
                c.AddComponent<MeshFilter>().sharedMesh = m.Lods[l];
                var mr = c.AddComponent<MeshRenderer>();
                // Submeshes in the order the OBJ uses its materials (bark, leaf; card on the last level).
                int subs = m.Lods[l].subMeshCount;
                var arr = new Il2CppReferenceArray<Material>(subs);
                for (int s = 0; s < subs; s++) { string nm = s < m.LodMats[l].Count ? m.LodMats[l][s] : ""; arr[s] = nm == "card" ? cardM : nm == "leaf" ? leafM : barkM; }
                mr.sharedMaterials = arr;
                lods.Add(new LOD { screenRelativeTransitionHeight = screen[l], fadeTransitionWidth = 0.1f, renderers = new Il2CppReferenceArray<Renderer>(new Renderer[] { mr }) });
            }
            var group = go.AddComponent<LODGroup>();
            group.SetLODs(new Il2CppReferenceArray<LOD>(lods.ToArray()));
            // Blend between levels (a short dithered cross-fade) instead of switching outright.
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            if (!fadeLogged) { fadeLogged = true; Plugin.Logger.LogInfo($"Trees: LOD cross-fade on (vanilla template: {vanillaFade}, animated {vanillaAnim})"); }
            group.RecalculateBounds();

            var cap = go.GetComponentInChildren<CapsuleCollider>(true);
            if (cap != null)
            {
                cap.direction = 1;
                cap.radius = bush ? 0.12f : Math.Max(0.06f, m.TrunkR);
                cap.height = bush ? 1.6f : m.Height * 0.55f;
                cap.center = new Vector3(0f, cap.height * 0.5f, 0f);
            }
            var dt = go.GetComponentInChildren<DestructableTree>(true);
            if (dt != null && !bush && m.Layer == "small")
            {
                // A young tree is about as stout as the sapling it copies; scale its strength with the trunk.
                float k = Math.Clamp(m.TrunkR / 0.08f, 0.6f, 2.5f);
                dt.mass *= k; dt.maxBendBackForce *= k;
            }
            return go;
        }
    }
}
