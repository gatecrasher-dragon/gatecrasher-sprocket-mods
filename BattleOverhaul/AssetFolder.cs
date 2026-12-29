using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>One placeable model from the asset folder.</summary>
    internal sealed class FolderAsset
    {
        public string Name, Kind, Source;
        public GameObject Prefab;          // inactive template, kept between battles
        public Vector3 Size;               // local bounds size
        public Vector3 Centre;             // local bounds centre
        public float Radius => Mathf.Max(Size.x, Size.z) * 0.5f;
    }

    /// <summary>
    /// Per-biome asset folder: BepInEx\plugins\BattleOverhaul\Assets\&lt;Biome or map&gt;\. Files are matched to a biome by
    /// folder or by name prefix (Meadow/Railway, Snow/Taiga, Desert/Dunes); the word after the prefix is the kind that
    /// decides placement (TaigaHouse_01 is a House). Formats:
    ///   - Wavefront OBJ (+ optional MTL). Textures: map_Kd / map_Bump / map_Mask in the MTL, else &lt;name&gt;.png,
    ///     &lt;name&gt;_n.png (normal) and &lt;name&gt;_m.png (HDRP mask: metal, AO, detail, smoothness) beside the OBJ.
    ///     A box collider is fitted to the model unless a &lt;name&gt;_col.obj gives a mesh collider.
    ///   - Unity asset bundles (*.bundle, built in Unity 6000.3.21f1 HDRP): every prefab inside, named the same way.
    /// Everything is loaded once and kept.
    /// </summary>
    internal static class AssetFolder
    {
        public static readonly string Root = Path.Combine(BepInEx.Paths.PluginPath, "BattleOverhaul", "Assets");
        private static readonly Dictionary<string, FolderAsset> loaded = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> failed = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> textures = new(StringComparer.OrdinalIgnoreCase);
        private static GameObject holder;
        public static string LastReport = "";

        public static readonly string[] BuildingKinds = { "House", "Barn", "Shed", "Hut", "Cabin", "Building", "Church", "Ruin", "Farm", "Stable", "Warehouse" };
        public static readonly string[] FenceKinds = { "Fence", "Wall", "Hedge" };
        public static readonly string[] RockKinds = { "Rock", "Stone", "Boulder" };

        private static string[] Aliases(string biome) => (biome ?? "").Trim().ToLowerInvariant() switch
        {
            "snow" => new[] { "Snow", "Taiga" },
            "desert" => new[] { "Desert", "Dunes" },
            _ => new[] { "Meadow", "Railway" },
        };

        /// <summary>The assets for a biome (loading any not loaded yet).</summary>
        public static List<FolderAsset> For(string biome)
        {
            var list = new List<FolderAsset>();
            var notes = new List<string>();
            try
            {
                if (!Directory.Exists(Root)) { Directory.CreateDirectory(Root); foreach (var b in new[] { "Meadow", "Snow", "Desert" }) Directory.CreateDirectory(Path.Combine(Root, b)); }
                var aliases = Aliases(biome);
                foreach (var file in Directory.GetFiles(Root, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".obj" && ext != ".bundle") continue;
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.EndsWith("_col", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains('@')) continue; // a piece of a sectioned model (Name@section0...), loaded with Name
                    string folder = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
                    if (folder.Equals("Bundles", StringComparison.OrdinalIgnoreCase)) continue;   // the mod's own effect bundles, not placeable models
                    if (ext == ".obj")
                    {
                        if (!Matches(name, folder, aliases, out string kind)) continue;
                        var a = LoadObj(file, name, kind, notes);
                        if (a != null) list.Add(a);
                    }
                    else
                        foreach (var a in LoadBundle(file, folder, aliases, notes)) list.Add(a);
                }
            }
            catch (Exception e) { notes.Add("scan failed: " + e.Message); }
            var kinds = new Dictionary<string, int>();
            foreach (var a in list) kinds[a.Kind] = kinds.TryGetValue(a.Kind, out int n) ? n + 1 : 1;
            LastReport = $"{list.Count} assets for {biome} from {Root}" + (kinds.Count > 0 ? " (" + string.Join(", ", System.Linq.Enumerable.Select(kinds, kv => $"{kv.Value} {kv.Key}")) + ")" : "") +
                         (notes.Count > 0 ? "; " + string.Join("; ", notes) : "");
            return list;
        }

        /// <summary>Biome by folder or prefix; kind = the next word (letters up to '_', a digit or a capital that follows lower case... simply up to '_' or a digit).</summary>
        private static bool Matches(string name, string folder, string[] aliases, out string kind)
        {
            kind = null;
            string rest = null;
            foreach (var al in aliases)
                if (name.StartsWith(al, StringComparison.OrdinalIgnoreCase)) { rest = name.Substring(al.Length); break; }
            bool inFolder = false;
            foreach (var al in aliases) if (folder.Equals(al, StringComparison.OrdinalIgnoreCase)) inFolder = true;
            if (rest == null)
            {
                if (!inFolder) return false;
                // In the biome's folder without a biome prefix: the name itself starts with the kind.
                rest = name;
                foreach (var other in new[] { "Meadow", "Railway", "Snow", "Taiga", "Desert", "Dunes" })
                    if (name.StartsWith(other, StringComparison.OrdinalIgnoreCase)) return false; // another biome's asset
            }
            int end = 0;
            while (end < rest.Length && char.IsLetter(rest[end]) && rest[end] != '_') end++;
            kind = end > 0 ? rest.Substring(0, end) : "Prop";
            // Canonical spelling for known kinds.
            foreach (var k in new[] { BuildingKinds, FenceKinds, RockKinds })
                foreach (var s in k) if (kind.Equals(s, StringComparison.OrdinalIgnoreCase)) kind = s;
            return true;
        }

        public static bool Is(string kind, string[] group)
        {
            foreach (var s in group) if (string.Equals(kind, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static GameObject Holder()
        {
            if (holder != null) return holder;
            holder = new GameObject("BattleOverhaul asset templates");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            holder.hideFlags = HideFlags.HideAndDontSave;
            return holder;
        }

        // ---------------------------------------------------------------- OBJ

        private sealed class Part { public string Material = ""; public readonly List<int> Tris = new(); }

        private static FolderAsset LoadObj(string file, string name, string kind, List<string> notes)
        {
            string key = file + "|" + File.GetLastWriteTimeUtc(file).Ticks;
            if (loaded.TryGetValue(key, out var have)) return have;
            if (failed.Contains(key)) return null;
            try
            {
                var mesh = ReadObj(file, out var materials, out string mtlLib);
                var mtl = ReadMtl(file, mtlLib);
                var go = new GameObject(name);
                go.transform.SetParent(Holder().transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mats = new Il2CppReferenceArray<Material>(materials.Count);
                for (int i = 0; i < materials.Count; i++) mats[i] = MakeMaterial(file, name, materials[i], mtl);
                mr.sharedMaterials = mats;
                string col = Path.Combine(Path.GetDirectoryName(file), name + "_col.obj");
                var bounds = mesh.bounds;
                int pieces = LoadPieces(file, name, go, mtl, ref bounds);
                if (File.Exists(col)) go.AddComponent<MeshCollider>().sharedMesh = ReadObj(col, out _, out _);
                else if (pieces == 0) { var bc = go.AddComponent<BoxCollider>(); bc.center = mesh.bounds.center; bc.size = mesh.bounds.size; }
                else go.AddComponent<MeshCollider>().sharedMesh = mesh; // the plinth of a sectioned house; the sections collide on their own
                var a = new FolderAsset { Name = name, Kind = kind, Source = file, Prefab = go, Size = bounds.size, Centre = bounds.center };
                loaded[key] = a;
                return a;
            }
            catch (Exception e) { failed.Add(key); notes.Add($"{name}: {e.Message}"); return null; }
        }

        /// <summary>
        /// The pieces of a sectioned model, as children of its template: Name@section&lt;n&gt; (drawn, with a mesh collider
        /// from Name@section&lt;n&gt;_col when present, else its own mesh made convex), Name@rubble&lt;n&gt; (the pile left when
        /// section n falls; mesh collider) and Name@debris&lt;n&gt;_&lt;k&gt; (loose chunks thrown when section n falls; no
        /// collider until then). Bounds grow to hold the sections. Returns how many pieces there were.
        /// </summary>
        private static int LoadPieces(string file, string name, GameObject parent, Dictionary<string, MtlEntry> mtl, ref Bounds bounds)
        {
            string dir = Path.GetDirectoryName(file);
            int count = 0;
            foreach (var f in Directory.GetFiles(dir, name + "@*.obj"))
            {
                string piece = Path.GetFileNameWithoutExtension(f).Substring(name.Length + 1);
                if (piece.EndsWith("_col", StringComparison.OrdinalIgnoreCase)) continue;
                var mesh = ReadObj(f, out var materials, out _);
                var go = new GameObject(piece);
                go.transform.SetParent(parent.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mats = new Il2CppReferenceArray<Material>(materials.Count);
                for (int i = 0; i < materials.Count; i++) mats[i] = MakeMaterial(file, name, materials[i], mtl);
                mr.sharedMaterials = mats;
                if (piece.StartsWith("section", StringComparison.OrdinalIgnoreCase))
                {
                    string col = Path.Combine(dir, name + "@" + piece + "_col.obj");
                    if (File.Exists(col))
                    {
                        // One convex collider per part (usemtl group), so the shape keeps the roof's pitch.
                        var colMesh = ReadObj(col, out var colParts, out _);
                        if (colParts.Count > 1) foreach (var part in Split(colMesh)) { var pc = go.AddComponent<MeshCollider>(); pc.sharedMesh = part; pc.convex = true; }
                        else go.AddComponent<MeshCollider>().sharedMesh = colMesh;
                    }
                    else { var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mesh; mc.convex = true; }
                    bounds.Encapsulate(mesh.bounds);
                }
                else if (piece.StartsWith("rubble", StringComparison.OrdinalIgnoreCase)) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                count++;
            }
            return count;
        }

        /// <summary>Each submesh as a mesh of its own, holding only the vertices it uses (a convex hull reads them all).</summary>
        private static List<Mesh> Split(Mesh m)
        {
            var res = new List<Mesh>();
            var verts = m.vertices;
            for (int s = 0; s < m.subMeshCount; s++)
            {
                var tris = m.GetTriangles(s);
                if (tris.Length < 3) continue;
                var map = new Dictionary<int, int>(); var v = new List<Vector3>(); var t = new int[tris.Length];
                for (int i = 0; i < tris.Length; i++)
                {
                    if (!map.TryGetValue(tris[i], out int k)) { k = v.Count; map[tris[i]] = k; v.Add(verts[tris[i]]); }
                    t[i] = k;
                }
                var pm = new Mesh { name = m.name + " part " + s };
                pm.vertices = new Il2CppStructArray<Vector3>(v.ToArray());
                pm.triangles = new Il2CppStructArray<int>(t);
                pm.RecalculateBounds();
                res.Add(pm);
            }
            return res;
        }

        /// <summary>OBJ to a Unity mesh: right-handed to left-handed (x mirrored, winding reversed), polygons fanned, one
        /// submesh per usemtl. Normals from the file when every face has them, else recalculated.</summary>
        private static Mesh ReadObj(string file, out List<string> materials, out string mtlLib)
        {
            var v = new List<Vector3>(); var vt = new List<Vector2>(); var vn = new List<Vector3>();
            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var norms = new List<Vector3>();
            var index = new Dictionary<(int, int, int), int>();
            var parts = new List<Part> { new Part() };
            bool allNormals = true;
            mtlLib = null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                switch (t[0])
                {
                    case "v": v.Add(new Vector3(-float.Parse(t[1], inv), float.Parse(t[2], inv), float.Parse(t[3], inv))); break;
                    case "vt": vt.Add(new Vector2(float.Parse(t[1], inv), t.Length > 2 ? float.Parse(t[2], inv) : 0f)); break;
                    case "vn": vn.Add(new Vector3(-float.Parse(t[1], inv), float.Parse(t[2], inv), float.Parse(t[3], inv))); break;
                    case "mtllib": mtlLib = line.Substring(6).Trim(); break;
                    case "usemtl":
                        {
                            string m = line.Substring(6).Trim();
                            var p = parts.Find(x => x.Material == m);
                            if (p == null) { p = new Part { Material = m }; parts.Add(p); }
                            parts.Remove(p); parts.Add(p); // current = last
                            break;
                        }
                    case "f":
                        {
                            var ids = new int[t.Length - 1];
                            for (int k = 1; k < t.Length; k++)
                            {
                                var s = t[k].Split('/');
                                int pi = Ref(s[0], v.Count), ti = s.Length > 1 && s[1].Length > 0 ? Ref(s[1], vt.Count) : -1, ni = s.Length > 2 && s[2].Length > 0 ? Ref(s[2], vn.Count) : -1;
                                if (ni < 0) allNormals = false;
                                if (!index.TryGetValue((pi, ti, ni), out int id))
                                {
                                    id = verts.Count;
                                    verts.Add(v[pi]); uvs.Add(ti >= 0 ? vt[ti] : Vector2.zero); norms.Add(ni >= 0 ? vn[ni] : Vector3.up);
                                    index[(pi, ti, ni)] = id;
                                }
                                ids[k - 1] = id;
                            }
                            var cur = parts[^1];
                            for (int k = 1; k + 1 < ids.Length; k++) { cur.Tris.Add(ids[0]); cur.Tris.Add(ids[k + 1]); cur.Tris.Add(ids[k]); } // reversed for the mirror
                            break;
                        }
                }
            }
            parts.RemoveAll(p => p.Tris.Count == 0);
            if (parts.Count == 0) throw new InvalidDataException("no faces");
            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(file) };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = new Il2CppStructArray<Vector3>(verts.ToArray());
            mesh.uv = new Il2CppStructArray<Vector2>(uvs.ToArray());
            mesh.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++) mesh.SetTriangles(new Il2CppStructArray<int>(parts[i].Tris.ToArray()), i);
            if (allNormals) mesh.normals = new Il2CppStructArray<Vector3>(norms.ToArray()); else mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            materials = parts.ConvertAll(p => p.Material);
            return mesh;
        }

        /// <summary>An OBJ as a mesh (submesh per usemtl, in file order; names in materials), for loaders of their own.</summary>
        internal static Mesh ReadObjMesh(string file, out List<string> materials, out string mtlLib) => ReadObj(file, out materials, out mtlLib);
        internal static Texture2D LoadTexture(string path, bool linear) => Texture(path, linear);

        private static int Ref(string s, int count) { int i = int.Parse(s); return i < 0 ? count + i : i - 1; }

        private sealed class MtlEntry { public Color Kd = Color.white; public string Kd_map, Bump, Mask; public float Cutout; }

        private static Dictionary<string, MtlEntry> ReadMtl(string objFile, string lib)
        {
            var d = new Dictionary<string, MtlEntry>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(lib)) return d;
            string path = Path.Combine(Path.GetDirectoryName(objFile), lib);
            if (!File.Exists(path)) return d;
            MtlEntry cur = null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                string rest = line.Substring(t[0].Length).Trim();
                switch (t[0])
                {
                    case "newmtl": cur = new MtlEntry(); d[rest] = cur; break;
                    case "Kd": if (cur != null && t.Length >= 4) cur.Kd = new Color(float.Parse(t[1], inv), float.Parse(t[2], inv), float.Parse(t[3], inv)); break;
                    case "map_Kd": if (cur != null) cur.Kd_map = t[^1]; break;
                    case "map_Bump": case "bump": case "norm": if (cur != null) cur.Bump = t[^1]; break;
                    case "map_Mask": if (cur != null) cur.Mask = t[^1]; break;
                    case "cutout": if (cur != null && t.Length >= 2) cur.Cutout = float.Parse(t[1], inv); break;
                }
            }
            return d;
        }

        private static Shader lit;

        private static readonly Dictionary<string, Material> materials = new(StringComparer.OrdinalIgnoreCase);

        private static Material MakeMaterial(string objFile, string name, string matName, Dictionary<string, MtlEntry> mtl)
        {
            // Models that point at the same textures (an atlas) share one material, so they batch.
            mtl.TryGetValue(matName ?? "", out var me);
            string tex = me?.Kd_map != null ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(objFile), me.Kd_map)) : null;
            string key = tex != null && File.Exists(tex) ? "tex|" + tex + "|" + File.GetLastWriteTimeUtc(tex).Ticks + "|" + me.Bump + "|" + me.Mask + "|" + me.Cutout
                                                         : objFile + "|" + File.GetLastWriteTimeUtc(objFile).Ticks + "|" + matName;
            if (materials.TryGetValue(key, out var have) && have != null) return have;
            return materials[key] = NewMaterial(objFile, name, matName, mtl);
        }

        private static Material NewMaterial(string objFile, string name, string matName, Dictionary<string, MtlEntry> mtl)
        {
            lit ??= Shader.Find("HDRP/Lit");
            if (lit == null) throw new InvalidOperationException("HDRP/Lit shader not found");
            string dir = Path.GetDirectoryName(objFile);
            mtl.TryGetValue(matName ?? "", out var e);
            string baseName = e?.Kd_map != null ? Path.Combine(dir, e.Kd_map) : Path.Combine(dir, name + ".png");
            string stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(baseName));
            bool cut = e != null && e.Cutout > 0f;
            var colour = (cut ? Cutout(baseName) : Texture(baseName, false)) ?? Solid(e?.Kd ?? Color.white, false);
            var normal = Texture(e?.Bump != null ? Path.Combine(dir, e.Bump) : stem + "_n.png", true) ?? Solid(new Color(0.5f, 0.5f, 1f, 1f), true);
            var mask = Texture(e?.Mask != null ? Path.Combine(dir, e.Mask) : stem + "_m.png", true) ?? Solid(new Color(0f, 1f, 0f, 0.35f), true);
            var mat = new Material(lit) { name = $"BattleOverhaul {name} {matName}", hideFlags = HideFlags.DontUnloadUnusedAsset };
            mat.SetTexture("_BaseColorMap", colour);
            mat.SetColor("_BaseColor", e != null && e.Kd_map == null ? Color.white : (e?.Kd ?? Color.white));
            mat.SetTexture("_NormalMap", normal);
            mat.SetFloat("_NormalScale", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            mat.SetTexture("_MaskMap", mask);
            foreach (var (p, v) in new[] { ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_Metallic", 1f), ("_Smoothness", 1f) })
                if (mat.HasProperty(p)) mat.SetFloat(p, v);
            mat.EnableKeyword("_MASKMAP");
            if (cut)
            {
                // Alpha-clipped and drawn from both sides (chain link, wire mesh), normals mirrored on the back face.
                mat.SetFloat("_AlphaCutoffEnable", 1f); mat.SetFloat("_AlphaCutoff", e.Cutout);
                if (mat.HasProperty("_AlphaCutoffShadow")) mat.SetFloat("_AlphaCutoffShadow", e.Cutout);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.SetFloat("_DoubleSidedEnable", 1f); mat.EnableKeyword("_DOUBLESIDED_ON");
                foreach (var p in new[] { "_CullMode", "_CullModeForward" }) if (mat.HasProperty(p)) mat.SetFloat(p, 0f);
                if (mat.HasProperty("_DoubleSidedNormalMode")) mat.SetFloat("_DoubleSidedNormalMode", 1f);
                if (mat.HasProperty("_DoubleSidedConstants")) mat.SetVector("_DoubleSidedConstants", new Vector4(1f, 1f, -1f, 0f));
                mat.renderQueue = 2450;
            }
            return mat;
        }

        /// <summary>A cut-out colour texture whose smaller mips keep the top level's coverage (alpha ≥ 0.5), so thin wire
        /// does not fade away with distance.</summary>
        private static Texture2D Cutout(string path)
        {
            if (!File.Exists(path)) return null;
            string key = path + "|cutout";
            if (textures.TryGetValue(key, out var have) && have != null) return have;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = Path.GetFileName(path), hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) return null;
            float Cover(Color32[] px, float s) { int n = 0; foreach (var p in px) if (p.a * s >= 127.5f) n++; return n / (float)Math.Max(1, px.Length); }
            float want = Cover(t.GetPixels32(0), 1f);
            for (int m = 1; m < t.mipmapCount; m++)
            {
                var px = (Color32[])t.GetPixels32(m);
                if (px.Length < 4 || (t.width >> m) < 32) break; // far away the wire is allowed to thin out and go
                float lo = 0.5f, hi = 8f;
                for (int it = 0; it < 14; it++) { float mid = (lo + hi) * 0.5f; if (Cover(px, mid) < want) lo = mid; else hi = mid; }
                float s = (lo + hi) * 0.5f;
                for (int i = 0; i < px.Length; i++) px[i].a = (byte)Math.Min(255, (int)(px[i].a * s));
                t.SetPixels32(new Il2CppStructArray<Color32>(px), m);
            }
            t.Apply(false);
            t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 8;
            textures[key] = t;
            return t;
        }

        private static Texture2D Texture(string path, bool linear)
        {
            if (!File.Exists(path)) return null;
            string key = path + "|" + linear;
            if (textures.TryGetValue(key, out var t) && t != null) return t;
            var bytes = File.ReadAllBytes(path);
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileName(path), hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(bytes), false)) return null;
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 4;
            // Atlases are large: block-compressed on the GPU (a quarter of the memory), then the CPU copy is dropped.
            if (Path.GetFileName(path).Contains("Atlas") && t.width >= 1024) { t.Compress(true); t.Apply(false, true); }
            textures[key] = t;
            return t;
        }

        private static Texture2D Solid(Color c, bool linear)
        {
            string key = $"solid {c} {linear}";
            if (textures.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(4, 4, TextureFormat.RGBA32, false, linear) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            var px = new Il2CppStructArray<Color>(16);
            for (int i = 0; i < 16; i++) px[i] = c;
            t.SetPixels(px);
            t.Apply();
            textures[key] = t;
            return t;
        }

        // ---------------------------------------------------------------- asset bundles

        private static readonly Dictionary<string, List<(GameObject go, string name)>> bundles = new(StringComparer.OrdinalIgnoreCase);

        [StructLayout(LayoutKind.Sequential)]
        private struct Span { public IntPtr Begin; public int Length; }

        /// <summary>Opens a bundle file. Calls the engine directly: in Unity 6 the call returns a GC handle to the bundle
        /// object (the interop wrapper read it as an object pointer and gave null).</summary>
        internal static string LastBundleError = "";
        internal static unsafe AssetBundle OpenBundle(string file)
        {
            LastBundleError = "";
            IntPtr fn = IL2CPP.il2cpp_resolve_icall("UnityEngine.AssetBundle::LoadFromFile_Internal_Injected");
            if (fn != IntPtr.Zero)
            {
                IntPtr r;
                fixed (char* p = file)
                {
                    var span = new Span { Begin = (IntPtr)p, Length = file.Length };
                    r = ((delegate* unmanaged<Span*, uint, ulong, IntPtr>)fn)(&span, 0u, 0ul);
                }
                if (r == IntPtr.Zero) { LastBundleError = "engine returned nothing"; return null; }
                IntPtr obj = IL2CPP.il2cpp_gchandle_get_target(r);
                if (obj == IntPtr.Zero) obj = r;
                return new AssetBundle(obj);
            }
            try { var ab = AssetBundle.LoadFromFile(file); if (ab == null) LastBundleError = "wrapper returned null"; return ab; }
            catch (Exception e) { LastBundleError = e.Message; return null; }
        }
        /// <summary>Loads one asset from a bundle by name or path, calling the engine directly (the interop wrapper's string
        /// marshalling is missing in this build). Null when absent.</summary>
        internal static unsafe T LoadBundleAsset<T>(AssetBundle ab, string name) where T : UnityEngine.Object
        {
            IntPtr fn = IL2CPP.il2cpp_resolve_icall("UnityEngine.AssetBundle::LoadAsset_Internal_Injected");
            if (fn == IntPtr.Zero) { LastBundleError = "asset loader not found"; return null; }
            IntPtr self = ab.m_CachedPtr;
            IntPtr type = Il2CppType.Of<T>().Pointer;
            IntPtr r;
            fixed (char* p = name)
            {
                var span = new Span { Begin = (IntPtr)p, Length = name.Length };
                r = ((delegate* unmanaged<IntPtr, Span*, IntPtr, IntPtr>)fn)(self, &span, type);
            }
            if (r == IntPtr.Zero) { LastBundleError = $"no asset {name}"; return null; }
            IntPtr obj = IL2CPP.il2cpp_gchandle_get_target(r);
            if (obj == IntPtr.Zero) obj = r;
            return new UnityEngine.Object(obj).TryCast<T>();
        }

        private static unsafe List<FolderAsset> LoadBundle(string file, string folder, string[] aliases, List<string> notes)
        {
            var list = new List<FolderAsset>();
            if (!bundles.TryGetValue(file, out var prefabs))
            {
                prefabs = new List<(GameObject, string)>();
                bundles[file] = prefabs;
                try
                {
                    AssetBundle ab = null;
                    try { ab = AssetBundle.LoadFromFile(file); }
                    catch
                    {
                        // The managed wrapper may be stripped: call the engine directly.
                        IntPtr fn = IL2CPP.il2cpp_resolve_icall("UnityEngine.AssetBundle::LoadFromFile_Internal_Injected");
                        if (fn == IntPtr.Zero) throw new InvalidOperationException("bundle loader not found");
                        fixed (char* p = file)
                        {
                            var span = new Span { Begin = (IntPtr)p, Length = file.Length };
                            IntPtr r = ((delegate* unmanaged<Span*, uint, ulong, IntPtr>)fn)(&span, 0u, 0ul);
                            if (r != IntPtr.Zero) ab = new AssetBundle(r);
                        }
                    }
                    if (ab == null) throw new InvalidDataException("not an asset bundle for this Unity version");
                    foreach (var o in ab.LoadAllAssets(Il2CppType.Of<GameObject>()))
                    {
                        var go = o.TryCast<GameObject>();
                        if (go != null) prefabs.Add((go, go.name));
                    }
                }
                catch (Exception e) { notes.Add($"{Path.GetFileName(file)}: {e.Message}"); }
            }
            foreach (var (go, name) in prefabs)
            {
                if (go == null || !Matches(name, folder, aliases, out string kind)) continue;
                var b = Bounds(go);
                list.Add(new FolderAsset { Name = name, Kind = kind, Source = file, Prefab = go, Size = b.size, Centre = b.center - go.transform.position });
            }
            return list;
        }

        private static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
