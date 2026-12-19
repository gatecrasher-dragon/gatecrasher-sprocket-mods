using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Ground layers from the asset folder. A folder named &lt;Biome or map&gt;Ground_&lt;Layer&gt; (e.g. TaigaGround_SnowLayer)
    /// holds one PBR set, as ambientCG ships it: *_Color, *_NormalGL (or *_NormalDX), *_Roughness, *_AmbientOcclusion,
    /// *_Displacement. Flat files named TaigaGround_SnowLayer_Color.png work too. &lt;Layer&gt; is a terrain layer name (or the
    /// start of one), its index, or "Road" for the biome's road layer.
    ///
    /// The maps render through MicroSplat, which samples two texture arrays on the terrain material: _Diffuse (RGB colour,
    /// A height) and _NormalSAO (normal, smoothness, AO). Both are rebuilt at up to 2048 px with our slices in place of the
    /// replaced layers (the others are copied from the originals, upscaled when needed) and set on each terrain's own
    /// material. The game's arrays are never changed. Built arrays are kept for later battles while the files are unchanged.
    /// </summary>
    internal static class GroundTextures
    {
        public static string Report = "";
        private const int MaxSize = 2048;

        /// <summary>Source repeats baked into each of our slices: enough for the random turns to hide the repeat.</summary>
        private const float SliceRepeats = 3f;

        private sealed class Set
        {
            public string Token, Source;
            public string Color, Normal, Rough, Smooth, AO, Height;
            public bool NormalDX;
            public long Stamp;
            public float Scale => Math.Max(1f, SliceMetres / Metres); // source repeats baked into one slice (scattered, turned)
            public float Metres = 2f;          // size.txt: metres one repeat of the source covers on the ground
            public bool Straight;              // straight.txt: tiled as shot, not scattered and turned (furrows, rows)
            public Color? GradeMean; public float GradeSat = 1f; // grade.txt: "mean = #RRGGBB" (sRGB average to match), "saturation = 0.8"
        }

        private static readonly Dictionary<string, (Texture2DArray diff, Texture2DArray nsao)> cache = new();

        private static string[] Aliases(string biome) => (biome ?? "").Trim().ToLowerInvariant() switch
        {
            "snow" => new[] { "Snow", "Taiga" },
            "desert" => new[] { "Desert", "Dunes" },
            _ => new[] { "Meadow", "Railway" },
        };

        // ---------------------------------------------------------------- find

        private static List<Set> Find(string biome)
        {
            var sets = new Dictionary<string, Set>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(AssetFolder.Root)) return new List<Set>();
            var aliases = Aliases(biome);
            foreach (var file in Directory.GetFiles(AssetFolder.Root, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".tga") continue;
                string name = Path.GetFileNameWithoutExtension(file);
                string dir = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
                string token = Token(dir, aliases);
                string mapName = name;
                if (token == null)
                {
                    token = Token(name, aliases);
                    if (token == null) continue;
                    int us = token.IndexOf('_');
                    if (us < 0) continue;
                    mapName = token.Substring(us + 1);
                    token = token.Substring(0, us);
                }
                if (!sets.TryGetValue(token, out var s)) sets[token] = s = new Set { Token = token, Source = Path.GetDirectoryName(file) };
                string n = mapName.ToLowerInvariant();
                s.Stamp ^= File.GetLastWriteTimeUtc(file).Ticks ^ StableHash(file); // stable across launches: the disk cache is keyed by it
                if (n.Contains("normaldx")) { s.Normal = file; s.NormalDX = true; }
                else if (n.Contains("normal")) { if (s.Normal == null || !s.NormalDX) s.Normal = file; s.NormalDX = false; }
                else if (n.Contains("roughness")) s.Rough = file;
                else if (n.Contains("smoothness") || n.Contains("gloss")) s.Smooth = file;
                else if (n.Contains("ambientocclusion") || n.EndsWith("_ao") || n == "ao") s.AO = file;
                else if (n.Contains("displacement") || n.Contains("height")) s.Height = file;
                else if (n.Contains("color") || n.Contains("albedo") || n.Contains("diffuse")) s.Color = file;
            }
            foreach (var s in sets.Values)
            {
                string f = Path.Combine(s.Source, "size.txt");
                ReadGrade(s);
                if (File.Exists(f) && float.TryParse(File.ReadAllText(f).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sc) && sc > 0f) s.Metres = sc;
                s.Straight = File.Exists(Path.Combine(s.Source, "straight.txt"));
            }
            var list = new List<Set>();
            foreach (var s in sets.Values) if (s.Color != null) list.Add(s);
            return list;
        }

        /// <summary>The biome's Road set (null when it has none): colour, normal (DirectX or OpenGL), roughness, AO, height.</summary>
        public static (string color, string normal, bool normalDX, string rough, string ao, string height, float scale)? RoadSet(string biome, string token = "Road")
        {
            foreach (var s in Find(biome))
                if (s.Token.Equals(token, StringComparison.OrdinalIgnoreCase)) return (s.Color, s.Normal, s.NormalDX, s.Rough, s.AO, s.Height, s.Scale);
            return null;
        }

        /// <summary>"TaigaGround_SnowLayer" → "SnowLayer" (null when the name is not a ground set of this biome).</summary>
        private static string Token(string name, string[] aliases)
        {
            foreach (var al in aliases)
            {
                string pre = al + "Ground_";
                if (name.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && name.Length > pre.Length) return name.Substring(pre.Length);
            }
            return null;
        }

        // ---------------------------------------------------------------- apply

        /// <summary>Role tokens: these sets are added as new layers (the map's own stay), and the painter draws them in the
        /// minibiomes' "New" share: Base (main grass/ground), Alt (darker variant), Steep, Bare, Forest (floor under trees).</summary>
        public static readonly string[] Roles = { "Base", "Alt", "Steep", "Bare", "Forest", "Ditch", "Field", "Stubble" };
        /// <summary>Roles drawn in a map layer's slot that keeps its name (the map's own light and dark grass, retired when our Base
        /// and Alt sets replace them): role → that layer's name.</summary>
        public static readonly Dictionary<string, string> InPlaceOf = new(StringComparer.OrdinalIgnoreCase);
        public static string AddedName(string role) => "BattleOverhaul " + role;

        // Template materials we changed: the original arrays go back when the battle is released.
        private static readonly List<(Material mat, Texture diff, Texture nsao, Texture props)> changed = new();
        private static readonly Dictionary<IntPtr, (Material m, Vector4 uv, Vector4 tri)> uvSaved = new();
        /// <summary>Metres one slice spans at _UVScale 1 (checker calibration), and the span we want.</summary>
        private const float SliceMetresAtOne = 67f, SliceMetres = 12f, UVScale = SliceMetresAtOne / SliceMetres;

        public static void Restore()
        {
            foreach (var (mat, diff, nsao, props) in changed)
            {
                if (mat == null) continue;
                mat.SetTexture("_Diffuse", diff);
                mat.SetTexture("_NormalSAO", nsao);
                if (props != null) mat.SetTexture("_PerTexProps", props);
            }
            foreach (var (um, uv, tri) in uvSaved.Values) if (um != null) { um.SetVector("_UVScale", uv); if (um.HasProperty("_TriplanarUVScale")) um.SetVector("_TriplanarUVScale", tri); }
            uvSaved.Clear();
            changed.Clear();
            Full = null;
        }

        public static void Apply(List<Terrain> terrains, string biome)
        {
            Report = "";
            Full = null;
            var sets = Find(biome);
            string[] order = { "Base", "Forest", "Alt", "Bare", "Steep", "Field", "Stubble" };
            InPlaceOf.Clear();
            bool haveGrass = sets.Exists(x => x.Token.Equals("Base", StringComparison.OrdinalIgnoreCase)) && sets.Exists(x => x.Token.Equals("Alt", StringComparison.OrdinalIgnoreCase));
            sets.Sort((a, b) => Array.FindIndex(order, r => r.Equals(a.Token, StringComparison.OrdinalIgnoreCase)).CompareTo(Array.FindIndex(order, r => r.Equals(b.Token, StringComparison.OrdinalIgnoreCase))));
            if (sets.Count == 0 || terrains.Count == 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var notes = new List<string>();
            // Layers in slice order: the tile with the most layers (MicroSplat's arrays follow the terrain layer order).
            TerrainLayer[] layers = null;
            foreach (var t in terrains) { var tl = t.terrainData.terrainLayers; if (tl != null && (layers == null || tl.Length > layers.Length)) layers = tl; }
            if (layers == null) return;
            var mat0 = terrains.Find(x => x.materialTemplate != null)?.materialTemplate;
            if (mat0 == null || !mat0.HasProperty("_Diffuse")) return;
            int controls = 0;
            while (controls < 8 && mat0.HasProperty("_Control" + controls)) controls++;
            int capacity = controls * 4;

            var bySlice = new Dictionary<int, Set>();
            var added = new List<(string role, int slice, int like)>();
            var renamed = new Dictionary<int, string>();
            var slotted = new List<(string role, int slice, int like)>(); // roles placed in another layer's slot: they take the settings (tiling) of the layer they stand in for
            int depth = layers.Length;
            foreach (var s in sets)
            {
                string role = Array.Find(Roles, r => r.Equals(s.Token, StringComparison.OrdinalIgnoreCase));
                if (role != null)
                {
                    if (depth >= capacity)
                    {
                        // No room for another layer: Steep replaces the map's steep layer; the others take a slot of the
                        // minor patch layers (sparse grass, gravel), renamed so the painter draws them in their role.
                        var g0 = Dressing.Ground;
                        if (role == "Steep" && !string.IsNullOrEmpty(g0.Steep) && Slice(g0.Steep, layers, biome) is int st && st >= 0 && !bySlice.ContainsKey(st)) { bySlice[st] = s; notes.Add($"{s.Token} → {layers[st].name} (no room to add)"); continue; }
                        int spare = -1;
                        // With roads drawn as decals the road layer is free: it goes first.
                        string roadSlot = Plugin.GenRoadDecals.Value && Dressing.RoadLayer(layers, g0) is int ri && ri >= 0 ? layers[ri].name : null;
                        foreach (var sp in new[] { roadSlot, g0.Speck, g0.Speck2 })
                        {
                            if (string.IsNullOrEmpty(sp)) continue;
                            int k = Slice(sp, layers, biome);
                            if (k >= 0 && !bySlice.ContainsKey(k)) { spare = k; break; }
                        }
                        // Farm sets: with our Base and Alt sets drawing all the grass, the map's own light and dark grass are
                        // spare too. Their slots keep their names (tiles are told apart by them); the painter knows.
                        if (spare < 0 && haveGrass && (role == "Field" || role == "Stubble"))
                            foreach (var sp in new[] { g0.Base, g0.Alt })
                            {
                                if (string.IsNullOrEmpty(sp)) continue;
                                int k = Slice(sp, layers, biome);
                                if (k >= 0 && !bySlice.ContainsKey(k)) { bySlice[k] = s; InPlaceOf[role] = layers[k].name; slotted.Add((role, k, k)); notes.Add($"{s.Token} → {layers[k].name} (retired: Base and Alt draw the grass)"); break; }
                            }
                        if (InPlaceOf.ContainsKey(role)) continue;
                        if (spare < 0) { notes.Add($"{s.Token}: no room (the map's shader takes {capacity} layers)"); continue; }
                        bySlice[spare] = s;
                        renamed[spare] = AddedName(role);
                        { var gs = Dressing.Ground; string ln = role switch { "Base" => gs.Base, "Alt" => gs.Alt, "Steep" => gs.Steep, "Bare" => gs.Bare, _ => gs.Alt }; slotted.Add((role, spare, Math.Max(0, Slice(string.IsNullOrEmpty(ln) ? gs.Base : ln, layers, biome)))); }
                        notes.Add($"{s.Token} → slot of {layers[spare].name} (no room to add)");
                        continue;
                    }
                    var gr = Dressing.Ground;
                    string likeName = role switch { "Base" => gr.Base, "Alt" => gr.Alt, "Steep" => gr.Steep, "Bare" => gr.Bare, _ => gr.Alt };
                    int like = Math.Max(0, Slice(string.IsNullOrEmpty(likeName) ? gr.Base : likeName, layers, biome));
                    bySlice[depth] = s;
                    added.Add((role, depth, like));
                    notes.Add($"{s.Token} added as layer {depth}");
                    depth++;
                    continue;
                }
                if (Plugin.GenRoadDecals.Value && s.Token.Equals("Road", StringComparison.OrdinalIgnoreCase)) { notes.Add("Road: drawn as decals"); continue; }
                int slice = Slice(s.Token, layers, biome);
                if (slice < 0) { notes.Add($"{s.Token}: no such layer ({LayerList(layers)})"); continue; }
                bySlice[slice] = s;
                if (s.Token.Equals("Road", StringComparison.OrdinalIgnoreCase)) Dressing.Ground.Road = layers[slice].name;
                notes.Add($"{s.Token} → {layers[slice].name}");
            }
            // Road bed: with roads drawn as decals, the ground under them shows through the decal's lighting (HDRP adds a
            // decal's normal onto the surface's and keeps the surface's AO). A flat, plain layer of the road's own colour
            // goes under the decal: no relief, no occlusion. It takes the dark grass slot (Meadow's Alt).
            var roadSet = sets.Find(x => x.Token.Equals("Road", StringComparison.OrdinalIgnoreCase));
            // Off: the slot is worth more as a ground layer; the decal covers the road and bare soil goes under it (Dressing).
            if (false && Plugin.GenRoadDecals.Value && roadSet != null && !string.IsNullOrEmpty(Dressing.Ground.Alt)
                && Slice(Dressing.Ground.Alt, layers, biome) is int bed && bed >= 0 && !bySlice.ContainsKey(bed))
            {
                bySlice[bed] = new Set
                {
                    Token = "RoadBed", Source = roadSet.Source, Color = roadSet.Color, GradeMean = roadSet.GradeMean, GradeSat = roadSet.GradeSat,
                    Stamp = roadSet.Stamp * 7 + 3, Metres = 6f,
                };
                renamed[bed] = AddedName("RoadBed");
                slotted.Add(("RoadBed", bed, bed));
                notes.Add($"RoadBed → slot of {layers[bed].name}");
            }
            if (bySlice.Count == 0) { Report = string.Join("; ", notes); return; }

            // The full layer list (the tile with the most layers, in slice order) plus the added layers. Tiles holding the
            // same list get the added layers now; tiles holding a subset in another order are given the full list just
            // before they are repainted (Prepare), which rewrites every channel, so nothing is scrambled.
            baseNames = LayerList(layers);
            var extra = new List<TerrainLayer>();
            foreach (var (role, slice, like) in added)
                extra.Add(new TerrainLayer { name = AddedName(role), diffuseTexture = layers[like].diffuseTexture, normalMapTexture = layers[like].normalMapTexture, tileSize = layers[like].tileSize, hideFlags = HideFlags.DontUnloadUnusedAsset });
            Full = new TerrainLayer[layers.Length + extra.Count];
            for (int i = 0; i < layers.Length; i++)
                Full[i] = renamed.TryGetValue(i, out string rn) ? new TerrainLayer { name = rn, diffuseTexture = layers[i].diffuseTexture, normalMapTexture = layers[i].normalMapTexture, tileSize = layers[i].tileSize, hideFlags = HideFlags.DontUnloadUnusedAsset } : layers[i];
            for (int i = 0; i < extra.Count; i++) Full[layers.Length + i] = extra[i];
            fullNames = LayerList(Full);

            // Build from the full tile's arrays (cached across battles).
            var fullTile = terrains.Find(x => LayerList(x.terrainData.terrainLayers) == baseNames);
            var fm = fullTile?.materialTemplate;
            var diff = fm?.GetTexture("_Diffuse")?.TryCast<Texture2DArray>();
            var nsao = fm?.GetTexture("_NormalSAO")?.TryCast<Texture2DArray>();
            if (diff == null || nsao == null || diff.name.EndsWith("(BattleOverhaul)")) { Full = null; Report = "no MicroSplat arrays on the full tile; " + string.Join("; ", notes); return; }
            var props = fm.HasProperty("_PerTexProps") ? fm.GetTexture("_PerTexProps")?.TryCast<Texture2D>() : null;
            long stamp = 17;
            foreach (var kv in bySlice) stamp = stamp * 31 + kv.Key * 7 + kv.Value.Stamp;
            // LayerGrade.txt in the biome's folder: the map's own layers graded like our sets ("<layer name>: mean = #RRGGBB,
            // saturation = 0.9"), so they sit with ours.
            var vanillaGrade = LayerGrades(layers, biome, bySlice, notes);
            foreach (var kv in vanillaGrade) stamp = stamp * 31 + kv.Key * 13 + kv.Value.Stamp;
            string key = diff.name + "|" + nsao.name + "|" + depth + "|" + stamp + "|gloss" + Plugin.GroundGloss.Value.ToString("0.00") + "|bomb1|" + SliceMetres + string.Concat(System.Linq.Enumerable.Select(bySlice.Values, s => "," + s.Metres));
            if (!cache.TryGetValue(key, out var c) || c.Item1 == null || c.Item2 == null)
            {
                var likeOf = new Dictionary<int, int>();
                foreach (var a in added) likeOf[a.slice] = a.like;
                foreach (var a in slotted) likeOf[a.slice] = a.like;
                c = (Build(diff, depth, bySlice, likeOf, false, notes, vanillaGrade, key + "|d"), Build(nsao, depth, bySlice, likeOf, true, notes, null, key + "|n"));
                cache[key] = c;
            }
            if (c.Item1 == null || c.Item2 == null) { Full = null; Report = string.Join("; ", notes); return; }
            var scales = new Dictionary<int, float>();
            // Per-texture UV values: one value (the ditch's, which measures right) for every slice we fill, so a vanilla slot's
            // own value can't shrink or stretch the set put in it.
            foreach (var kv in bySlice) scales[kv.Key] = 1000f / SliceMetres; // value = tile metres ÷ slice span (vanilla: 667 = 1.5 m)
            // (Per-texture values are ignored by this shader; scale comes from _UVScale and the bake.)
            // Per-texture tint (row 1) multiplies the albedo: vanilla gives its light grass a warm tint and the rest a dark red one,
            // which overrode our grades. White on every slice we grade, so grade.txt / LayerGrade.txt is the colour you see.
            var neutral = new HashSet<int>(bySlice.Keys); foreach (var k in vanillaGrade.Keys) neutral.Add(k);
            built = (c.Item1, c.Item2, props != null ? Props(props, new List<(string role, int slice, int like)>(added.Concat(slotted)), scales, notes, neutral) : null, diff, nsao, props);

            int mats = 0, tiles = 0;
            foreach (var t in terrains) { int r = Prepare(t, false); if (r > 0) tiles++; if (r > 1) mats++; }
            Report = $"{bySlice.Count} layers ({added.Count} added, capacity {capacity}); {tiles} tiles now, the rest as they are repainted; {changed.Count} templates; {sw.ElapsedMilliseconds} ms ({string.Join("; ", notes)})";
        }

        internal static TerrainLayer[] Full;
        private static string fullNames, baseNames;
        private static (Texture2DArray d, Texture2DArray n, Texture2D p, Texture2DArray od, Texture2DArray on, Texture2D op) built;

        /// <summary>
        /// Gives a tile the full layer list and the built arrays. reorder: the tile is about to be repainted, so a subset in
        /// another order may be replaced too. Returns 0 (left as it is), 1 (layers set) or 2 (layers and material set).
        /// </summary>
        internal static int Prepare(Terrain t, bool reorder)
        {
            if (Full == null || t == null) return 0;
            var td = t.terrainData;
            var tl = td.terrainLayers;
            string names = LayerList(tl);
            if (names != fullNames)
            {
                bool subset = true;
                foreach (var l in tl) if (l == null || (fullNames.IndexOf(l.name, StringComparison.Ordinal) < 0 && baseNames.IndexOf(l.name, StringComparison.Ordinal) < 0)) subset = false;
                if (!(names == baseNames || (reorder && subset))) return 0;
                td.terrainLayers = new Il2CppReferenceArray<TerrainLayer>(Full);
            }
            int r = 1;
            var ms = t.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>();
            var tm = ms?.templateMaterial;
            if (tm != null && tm.GetTexture("_Diffuse")?.Pointer != built.d.Pointer)
            {
                changed.Add((tm, built.od, built.on, built.op));
                SetArrays(tm);
                try { ms.Sync(); } catch { }
                SetArrays(tm); // Sync puts MicroSplat's own per-texture settings back
            }
            var m = t.materialTemplate;
            if (m != null && m.HasProperty("_Diffuse")) { SetArrays(m); r = 2; }
            return r;
        }


        /// <summary>MicroSplat re-syncs its terrains (enable, repaint) and puts its own per-texture settings texture back;
        /// ours goes back on, checked once a second (called from the fog keeper).</summary>
        internal static void Keep()
        {
            if (Full == null || built.p == null) return;
            int fixedN = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null) continue;
                var ms = t.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>();
                foreach (var m in new[] { t.materialTemplate, ms != null ? ms.templateMaterial : null, ms != null ? ms.matInstance : null })
                {
                    if (m == null || !m.HasProperty("_PerTexProps") || m.GetTexture("_Diffuse")?.Pointer != built.d.Pointer) continue;
                    if (m.GetTexture("_PerTexProps")?.Pointer == built.p.Pointer) continue;
                    SetArrays(m);
                    fixedN++;
                }
            }
            if (fixedN > 0 && !keepLogged) { keepLogged = true; Plugin.Logger.LogInfo($"Ground textures: per-texture settings put back on {fixedN} materials after a MicroSplat sync."); }
        }
        private static bool keepLogged;
        private static void SetArrays(Material m)
        {
            m.SetTexture("_Diffuse", built.d);
            m.SetTexture("_NormalSAO", built.n);
            if (built.p != null && m.HasProperty("_PerTexProps")) m.SetTexture("_PerTexProps", built.p);
            // The shader ignores per-texture UV scale (calibrated with a checker): every slice spans ~67 m at _UVScale 1.
            // One slice is made SliceMetres across instead, and each set is baked to its real size inside it (see Bomb).
            // Slopes use triplanar mapping with its own scale: it gets the same factor, or the walls stay ~11× larger.
            if (false && m.HasProperty("_UVScale")) // global scale left vanilla: per-texture values (Props) set the span
            {
                if (!uvSaved.ContainsKey(m.Pointer)) uvSaved[m.Pointer] = (m, m.GetVector("_UVScale"), m.HasProperty("_TriplanarUVScale") ? m.GetVector("_TriplanarUVScale") : Vector4.zero);
                var (_, uv0, tri0) = uvSaved[m.Pointer];
                float fx = uv0.x != 0f ? UVScale / uv0.x : UVScale, fy = uv0.y != 0f ? UVScale / uv0.y : UVScale;
                m.SetVector("_UVScale", new Vector4(UVScale, UVScale, uv0.z, uv0.w));
                if (m.HasProperty("_TriplanarUVScale")) m.SetVector("_TriplanarUVScale", new Vector4(tri0.x * fx, tri0.y * fy, tri0.z, tri0.w));
            }
        }

        /// <summary>MicroSplat's per-texture settings (one column per slice): the added slices copy their model layer's column.</summary>
        private static Texture2D Props(Texture2D src, List<(string role, int slice, int like)> added, Dictionary<int, float> scales, List<string> notes, HashSet<int> neutralTint = null)
        {
            try
            {
                int w = src.width, h = src.height;
                Color[] px;
                if (src.isReadable) px = src.GetPixels();
                else
                {
                    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                    rt.filterMode = FilterMode.Point;
                    var prev = RenderTexture.active;
                    Graphics.Blit(src, rt);
                    RenderTexture.active = rt;
                    var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
                    t.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                    px = t.GetPixels();
                    UnityEngine.Object.Destroy(t);
                }
                var log = new System.Text.StringBuilder("per-texture settings:");
                foreach (var (_, slice, like) in added)
                    for (int y = 0; y < h; y++) px[y * w + slice] = px[y * w + like];
                // Absolute per-texture UV values (decimetres per slice) for our slices.
                foreach (var kv in scales) { if (kv.Key >= w) continue; var c0 = px[kv.Key]; c0.r = kv.Value; c0.g = kv.Value; px[kv.Key] = c0; }
                if (neutralTint != null && h > 1) foreach (int s1 in neutralTint) { if (s1 >= w) continue; var t1 = px[w + s1]; t1.r = 1f; t1.g = 1f; t1.b = 1f; px[w + s1] = t1; }
                var o = new Texture2D(w, h, src.format == TextureFormat.RGBAHalf || src.format == TextureFormat.RGBAFloat ? src.format : TextureFormat.RGBAFloat, false, true)
                {
                    name = src.name + " (BattleOverhaul)", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
                o.SetPixels(px);
                o.Apply(false);
                // Every row for the slices in use: MicroSplat keeps tint, brightness and contrast here, applied over the albedo.
                var rows = new System.Text.StringBuilder();
                for (int y = 0; y < Math.Min(h, 16); y++) { rows.Append($" row{y}:"); for (int s2 = 0; s2 < Math.Min(w, 8); s2++) { var c = px[y * w + s2]; rows.Append($" {s2}=({c.r:0.##},{c.g:0.##},{c.b:0.##},{c.a:0.##})"); } }
                Plugin.Logger.LogInfo($"Ground textures: per-texture rows {w}x{h}:{rows}");
                var uv = new System.Collections.Generic.List<string>(); for (int s2 = 0; s2 < Math.Min(w, 10); s2++) uv.Add($"{s2}:{px[s2].r:0.##}/{px[s2].g:0.##}"); foreach (var (role, slice, like) in added) uv.Add($"{role}@{slice} like {like}");
                notes.Add($"per-texture settings {src.format} copied; uv [{string.Join(" ", uv)}]");
                return o;
            }
            catch (Exception e) { notes.Add("per-texture settings: " + e.Message); return null; }
        }

        private static string LayerList(TerrainLayer[] tl) { var s = new List<string>(); foreach (var x in tl) s.Add(x?.name ?? "-"); return string.Join("/", s); }

        private static int Slice(string token, TerrainLayer[] layers, string biome)
        {
            if (int.TryParse(token, out int idx)) return idx >= 0 && idx < layers.Length ? idx : -1;
            if (token.Equals("Road", StringComparison.OrdinalIgnoreCase))
            {
                int r = Dressing.RoadLayer(layers, Dressing.Ground);
                if (r >= 0) return r;
                // Dunes: the spare second layer (a snow albedo the map hardly uses) becomes the road.
                for (int i = 0; i < layers.Length; i++)
                    if (layers[i] != null && layers[i].name.StartsWith("microsplat_layer", StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            }
            for (int i = 0; i < layers.Length; i++) if (layers[i] != null && layers[i].name.Equals(token, StringComparison.OrdinalIgnoreCase)) return i;
            for (int i = 0; i < layers.Length; i++) if (layers[i] != null && layers[i].name.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return i;
            for (int i = 0; i < layers.Length; i++) if (layers[i] != null && layers[i].name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return i;
            return -1;
        }

        // ---------------------------------------------------------------- build

        /// <summary>A new array like <paramref name="src"/> (DXT5), at up to 2048 px, with the replaced slices packed in.</summary>
        private static Texture2DArray Build(Texture2DArray src, int depth, Dictionary<int, Set> bySlice, Dictionary<int, int> likeOf, bool normal, List<string> notes, Dictionary<int, Set> vanillaGrade, string diskKey)
        {
            try
            {
                bool linear = !src.isDataSRGB;
                int size = src.width;
                foreach (var s in bySlice.Values)
                {
                    int w = ImageWidth(s.Color);
                    if (w > size) size = Math.Min(MaxSize, w);
                }
                var dst = new Texture2DArray(size, size, depth, TextureFormat.DXT5, true, linear)
                {
                    name = src.name + " (BattleOverhaul)",
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                    wrapMode = src.wrapMode,
                    filterMode = src.filterMode,
                    anisoLevel = 16,
                };
                // Disk cache: each slice's compressed mip chain, keyed by everything that goes into it plus the plugin build.
                string file = CacheFile(diskKey + "|" + size + "|" + linear);
                byte[][] saved = file != null ? ReadCache(file, depth) : null;
                if (saved != null)
                {
                    bool ok = true;
                    for (int s = 0; s < depth && ok; s++)
                    {
                        var tex = new Texture2D(size, size, TextureFormat.DXT5, true, linear);
                        try
                        {
                            tex.LoadRawTextureData(new Il2CppStructArray<byte>(saved[s]));
                            tex.Apply(false, false);
                            int mips = Math.Min(tex.mipmapCount, dst.mipmapCount);
                            for (int mip = 0; mip < mips; mip++) Graphics.CopyTexture(tex, 0, mip, dst, s, mip);
                        }
                        catch (Exception e) { notes.Add($"cache {Path.GetFileName(file)}: {e.Message}"); ok = false; }
                        finally { UnityEngine.Object.Destroy(tex); }
                    }
                    if (ok) { notes.Add($"{(normal ? "normals" : "colour")} from cache"); return dst; }
                }
                var raw = new byte[depth][];
                for (int s = 0; s < depth; s++)
                {
                    Color32[] px = bySlice.TryGetValue(s, out var set) ? (normal ? PackNSAO(set, size) : PackDiffuse(set, size)) : ReadSlice(src, s, size, linear);
                    if (set != null && !normal) MatchHeight(px, src, likeOf.TryGetValue(s, out int lk) ? lk : s, linear, notes);
                    if (set == null && !normal && vanillaGrade != null && vanillaGrade.TryGetValue(s, out var vg)) Grade(px, vg);
                    if (normal) { float gl = Plugin.GroundGloss.Value; for (int i = 0; i < px.Length; i++) px[i].r = (byte)Math.Round(px[i].r * gl); } // R: smoothness
                    var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, linear);
                    tex.SetPixels32(new Il2CppStructArray<Color32>(px));
                    tex.Apply(true);
                    tex.Compress(true);
                    int mips = Math.Min(tex.mipmapCount, dst.mipmapCount);
                    if (tex.format != TextureFormat.DXT5) { notes.Add($"slice {s} compressed to {tex.format}"); UnityEngine.Object.Destroy(tex); return null; }
                    for (int mip = 0; mip < mips; mip++) Graphics.CopyTexture(tex, 0, mip, dst, s, mip);
                    if (file != null) try { raw[s] = tex.GetRawTextureData(); } catch { file = null; }
                    UnityEngine.Object.Destroy(tex);
                }
                if (file != null) WriteCache(file, raw, notes);
                return dst;
            }
            catch (Exception e) { notes.Add($"{src.name}: {e.Message}"); return null; }
        }


        /// <summary>FNV-1a of a string: the same every launch (string.GetHashCode is not).</summary>
        private static long StableHash(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (char ch in s ?? "") { h ^= ch; h *= 1099511628211UL; }
            return (long)h;
        }

        /// <summary>BepInEx/cache/BattleOverhaul/ground_<hash>.bin for a build key; the plugin DLL's time is part of it, so a
        /// new build starts afresh. Old files of this kind are removed when a new one is written.</summary>
        private static string CacheFile(string key)
        {
            try
            {
                string dll = typeof(GroundTextures).Assembly.Location;
                long built = !string.IsNullOrEmpty(dll) && File.Exists(dll) ? File.GetLastWriteTimeUtc(dll).Ticks : 0;
                string dir = Path.Combine(BepInEx.Paths.CachePath, "BattleOverhaul");
                return Path.Combine(dir, $"ground_{(ulong)StableHash(key + "|" + built):x16}.bin");
            }
            catch { return null; }
        }

        private static byte[][] ReadCache(string file, int depth)
        {
            try
            {
                if (!File.Exists(file)) return null;
                using var r = new BinaryReader(File.OpenRead(file));
                if (r.ReadInt32() != depth) return null;
                var o = new byte[depth][];
                for (int s = 0; s < depth; s++) o[s] = r.ReadBytes(r.ReadInt32());
                return o;
            }
            catch { return null; }
        }

        private static void WriteCache(string file, byte[][] raw, List<string> notes)
        {
            try
            {
                string dir = Path.GetDirectoryName(file);
                Directory.CreateDirectory(dir);
                // Keep the folder from growing: drop stale ground files older than a day (the current pair is rewritten now).
                foreach (var old in Directory.GetFiles(dir, "ground_*.bin"))
                    if (old != file && File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) try { File.Delete(old); } catch { }
                string tmp = file + ".tmp";
                using (var w = new BinaryWriter(File.Create(tmp)))
                {
                    w.Write(raw.Length);
                    foreach (var b in raw) { w.Write(b.Length); w.Write(b); }
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception e) { notes.Add("cache not written: " + e.Message); }
        }

        /// <summary>The biome folder's LayerGrade.txt, by slice: only the map's own layers (not ones our sets fill).</summary>
        private static Dictionary<int, Set> LayerGrades(TerrainLayer[] layers, string biome, Dictionary<int, Set> bySlice, List<string> notes)
        {
            var o = new Dictionary<int, Set>();
            try
            {
                if (!Directory.Exists(AssetFolder.Root)) return o;
                var aliases = Aliases(biome);
                foreach (var file in Directory.GetFiles(AssetFolder.Root, "LayerGrade.txt", SearchOption.AllDirectories))
                {
                    string dir = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
                    if (!Array.Exists(aliases, a => a.Equals(dir, StringComparison.OrdinalIgnoreCase))) continue;
                    foreach (var raw in File.ReadAllLines(file))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        int colon = line.IndexOf(':');
                        if (colon <= 0) continue;
                        string layer = line.Substring(0, colon).Trim();
                        int slice = Array.FindIndex(layers, l => l != null && l.name.Equals(layer, StringComparison.OrdinalIgnoreCase));
                        if (slice < 0 || bySlice.ContainsKey(slice)) continue;
                        var s = new Set { Token = layer };
                        foreach (var part in line.Substring(colon + 1).Split(','))
                        {
                            var kv = part.Split('=');
                            if (kv.Length != 2) continue;
                            string k = kv[0].Trim().ToLowerInvariant(), v = kv[1].Trim();
                            if (k == "mean" && ColorUtility.TryParseHtmlString(v, out var gc)) { s.GradeMean = gc; s.Stamp ^= gc.GetHashCode(); }
                            else if (k == "saturation" && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float gs)) { s.GradeSat = gs; s.Stamp ^= (long)(gs * 7919); }
                        }
                        if (s.GradeMean == null && s.GradeSat == 1f) continue;
                        o[slice] = s;
                        notes.Add($"{layer} (slice {slice}) graded to {(s.GradeMean is Color m ? "#" + ColorUtility.ToHtmlStringRGB(m) : "its own mean")}, saturation {s.GradeSat:0.##}");
                    }
                }
            }
            catch (Exception e) { notes.Add("LayerGrade.txt: " + e.Message); }
            return o;
        }
        /// <summary>One slice of a (compressed, unreadable) array as pixels: GPU copy to a texture of its own, blit to size, read back.</summary>
        internal static Color32[] ReadSlice(Texture2DArray src, int slice, int size, bool linear)
        {
            var tmp = new Texture2D(src.width, src.height, src.format, src.mipmapCount, linear);
            for (int mip = 0; mip < src.mipmapCount; mip++) Graphics.CopyTexture(src, slice, mip, tmp, 0, mip);
            var px = Blit(tmp, size, linear);
            UnityEngine.Object.Destroy(tmp);
            return px;
        }

        internal static Color32[] ReadBack(Texture src, int size, bool linear) => Blit(src, size, linear);

        private static Color32[] Blit(Texture src, int size, bool linear)
        {
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var t = new Texture2D(size, size, TextureFormat.RGBA32, false, linear);
                t.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                t.Apply(false);
                Color32[] px = t.GetPixels32();
                UnityEngine.Object.Destroy(t);
                return px;
            }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
        }

        /// <summary>An image file at size × size (null when missing).</summary>
        private static Color32[] Load(string path, int size, bool linear)
        {
            if (path == null || !File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            try
            {
                if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), false)) return null;
                if (t.width == size && t.height == size) return t.GetPixels32();
                return Blit(t, size, linear);
            }
            finally { UnityEngine.Object.Destroy(t); }
        }

        private static int ImageWidth(string path)
        {
            // PNG: width at byte 16 (big endian). Other formats: assume 2048.
            try
            {
                using var f = File.OpenRead(path);
                var b = new byte[24];
                if (f.Read(b, 0, 24) == 24 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
            }
            catch { }
            return MaxSize;
        }

        /// <summary>
        /// The height in _Diffuse alpha drives MicroSplat's height blending and, on maps that use it, parallax: a new layer's
        /// height gets the mean and contrast of the original slice it stands in for, so the surface behaves as the map's did
        /// (full-range displacement maps made Dunes' sand swim as the camera moved).
        /// </summary>
        private static void MatchHeight(Color32[] px, Texture2DArray src, int slice, bool linear, List<string> notes)
        {
            if (slice < 0 || slice >= src.depth) return;
            var o = ReadSlice(src, slice, 256, linear);
            Stats(o, out double mo, out double so);
            Stats(px, out double mn, out double sn);
            double k = sn > 0.5 ? so / sn : 0.0;
            for (int i = 0; i < px.Length; i++) px[i].a = (byte)Math.Clamp(Math.Round(mo + (px[i].a - mn) * k), 0, 255);
            notes.Add($"height {slice}: mean {mn:0}→{mo:0}, spread {sn:0}→{so:0}");
        }

        private static void Stats(Color32[] px, out double mean, out double sd)
        {
            double s = 0, s2 = 0;
            int step = Math.Max(1, px.Length / 65536), n = 0;
            for (int i = 0; i < px.Length; i += step) { double a = px[i].a; s += a; s2 += a * a; n++; }
            mean = s / n;
            sd = Math.Sqrt(Math.Max(0, s2 / n - mean * mean));
        }

        /// <summary>_Diffuse: RGB colour, A height (0.5 without a displacement map).</summary>
        /// <summary>The grade.txt of a texture folder (if any) applied to its colour pixels; used by the road decals.</summary>
        internal static void GradeDir(Color32[] px, string dir)
        {
            var s = new Set { Source = dir };
            ReadGrade(s);
            Grade(px, s);
        }

        private static void ReadGrade(Set s)
        {
            string gf = Path.Combine(s.Source, "grade.txt");
            if (!File.Exists(gf)) return;
            foreach (var line in File.ReadAllLines(gf))
            {
                var kv = line.Split(new[] { '=' }, 2); if (kv.Length < 2) continue;
                string k = kv[0].Trim().ToLowerInvariant(), v = kv[1].Trim();
                if (k == "mean" && ColorUtility.TryParseHtmlString(v, out var gc)) { s.GradeMean = gc; s.Stamp ^= gc.GetHashCode(); }
                else if (k == "saturation" && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float gs)) { s.GradeSat = gs; s.Stamp ^= (long)(gs * 7919); }
            }
        }

        /// <summary>grade.txt: saturation about the pixel's luminance, then a per-channel gain (linear) so the average
        /// matches "mean". Detail and contrast are kept.</summary>
        private static void Grade(Color32[] c, Set s)
        {
            if (s.GradeMean == null && s.GradeSat == 1f) return;
            int n = c.Length;
            var lin = new float[n * 3];
            double mr = 0, mg = 0, mb = 0;
            for (int i = 0; i < n; i++)
            {
                float r = Mathf.GammaToLinearSpace(c[i].r / 255f), g = Mathf.GammaToLinearSpace(c[i].g / 255f), b = Mathf.GammaToLinearSpace(c[i].b / 255f);
                float l = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                r = l + (r - l) * s.GradeSat; g = l + (g - l) * s.GradeSat; b = l + (b - l) * s.GradeSat;
                lin[i * 3] = r; lin[i * 3 + 1] = g; lin[i * 3 + 2] = b;
                mr += r; mg += g; mb += b;
            }
            float kr = 1f, kg = 1f, kb = 1f;
            if (s.GradeMean is Color t)
            {
                var tl = t.linear;
                kr = tl.r / Math.Max(1e-4f, (float)(mr / n)); kg = tl.g / Math.Max(1e-4f, (float)(mg / n)); kb = tl.b / Math.Max(1e-4f, (float)(mb / n));
            }
            for (int i = 0; i < n; i++)
            {
                c[i].r = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(lin[i * 3] * kr)) * 255f);
                c[i].g = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(lin[i * 3 + 1] * kg)) * 255f);
                c[i].b = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(lin[i * 3 + 2] * kb)) * 255f);
            }
        }

        private static Color32[] PackDiffuse(Set s, int size)
        {
            var c = Load(s.Color, size, false);
            var h = Load(s.Height, size, true);
            for (int i = 0; i < c.Length; i++) c[i].a = h != null ? h[i].r : (byte)128;
            Grade(c, s);
            // Scale (scale.txt) and random patch rotation are baked in: the terrain shader has no per-texture UV scale.
            if ((Plugin.GenSkip.Value ?? "").IndexOf("uvgrid", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Debug: an 8 × 8 checker (red / white, every 4th line black) instead of the texture, unscattered, to measure
                // how many metres one slice spans in game.
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    int cx = x * 8 / size, cy = y * 8 / size;
                    bool line = x % (size / 8) < size / 128 || y % (size / 8) < size / 128;
                    var tint = s.Token == "Base" ? new Color32(220, 30, 30, 128) : s.Token == "Alt" ? new Color32(30, 60, 230, 128) : s.Token == "Ditch" ? new Color32(230, 210, 20, 128) : s.Token == "Forest" ? new Color32(160, 30, 200, 128) : new Color32(20, 200, 200, 128);
                    c[y * size + x] = line ? new Color32(0, 0, 0, 128) : ((cx + cy) & 1) == 0 ? tint : new Color32(240, 240, 240, 128);
                }
                return c;
            }
            c = s.Straight ? Tile(c, size, s.Scale) : Bomb(c, HeightBytes(s, size), size, s.Scale, SeedOf(s), false);
            return c;
        }

        /// <summary>
        /// _NormalSAO as MicroSplat packs it: R normal x... see NsaoLayout. Smoothness = 1 - roughness; AO 1 without a map.
        /// </summary>
        private static Color32[] PackNSAO(Set s, int size)
        {
            var n = Load(s.Normal, size, true);
            var r = Load(s.Rough, size, true);
            var g = r == null ? Load(s.Smooth, size, true) : null;
            var ao = Load(s.AO, size, true);
            var o = new Color32[size * size];
            for (int i = 0; i < o.Length; i++)
            {
                byte nx = n != null ? n[i].r : (byte)128;
                byte ny = n != null ? (s.NormalDX ? (byte)(255 - n[i].g) : n[i].g) : (byte)128;
                byte sm = r != null ? (byte)(255 - r[i].r) : g != null ? g[i].r : s.Token == "RoadBed" ? (byte)15 : (byte)60;
                byte a = ao != null ? ao[i].r : (byte)255;
                o[i] = new Color32(sm, ny, a, nx); // R smoothness, G normal y, B AO, A normal x
            }
            return s.Straight ? Tile(o, size, s.Scale) : Bomb(o, HeightBytes(s, size), size, s.Scale, SeedOf(s), true);
        }

        /// <summary>The source repeated a whole number of times across the slice, as shot (no turning, so rows stay rows).</summary>
        private static Color32[] Tile(Color32[] src, int size, float k)
        {
            float n = Math.Max(1f, MathF.Round(k));
            var o = new Color32[size * size];
            float inv = 1f / size;
            System.Threading.Tasks.Parallel.For(0, size, y =>
            {
                for (int x = 0; x < size; x++)
                {
                    Bilinear4(src, size, (x + 0.5f) * inv * n, (y + 0.5f) * inv * n, out float r, out float g, out float b, out float a);
                    o[y * size + x] = new Color32((byte)Math.Clamp(r + 0.5f, 0f, 255f), (byte)Math.Clamp(g + 0.5f, 0f, 255f), (byte)Math.Clamp(b + 0.5f, 0f, 255f), (byte)Math.Clamp(a + 0.5f, 0f, 255f));
                }
            });
            return o;
        }

        /// <summary>
        /// Rebuilds a slice from scattered, randomly rotated patches of the source, scaled down by k (the set's scale.txt),
        /// height-blended where they overlap. The result still tiles, but the set repeats k times smaller per slice and
        /// shows no repeating grid. The same seed lays out the patches identically for a set's colour and normal slices.
        /// normal: px is NSAO-packed (A normal x, G normal y), and the normal is turned with its patch.
        /// </summary>
        private static Color32[] Bomb(Color32[] src, byte[] height, int size, float k, int seed, bool normal) => Scatter(src, height, size, k, seed, normal ? 3 : -1, normal ? 1 : -1);

        /// <summary>Bomb for any packing: chX, chY are the channels (0 R … 3 A) holding the normal's x and y, −1 for none.</summary>
        internal static Color32[] Scatter(Color32[] src, byte[] height, int size, float k, int seed, int chX, int chY, int outSize = 0)
        {
            int g = Math.Max(3, (int)Math.Ceiling(k * 1.6f));
            var rng = new System.Random(seed);
            int np = g * g;
            var cx = new float[np]; var cy = new float[np]; var cs = new float[np]; var sn = new float[np]; var ox = new float[np]; var oy = new float[np];
            for (int j = 0, p = 0; j < g; j++)
                for (int i = 0; i < g; i++, p++)
                {
                    cx[p] = (i + 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.4f) / g;
                    cy[p] = (j + 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.4f) / g;
                    double th = rng.NextDouble() * Math.PI * 2;
                    cs[p] = (float)Math.Cos(th); sn[p] = (float)Math.Sin(th);
                    ox[p] = (float)rng.NextDouble(); oy[p] = (float)rng.NextDouble();
                }
            int os = outSize > 0 ? outSize : size;
            float R = 1.2f / g, inv = 1f / os;
            var o = new Color32[os * os];
            System.Threading.Tasks.Parallel.For(0, os, y =>
            {
                Span<float> wt = stackalloc float[16]; Span<int> id = stackalloc int[16];
                Span<float> su = stackalloc float[16]; Span<float> sv = stackalloc float[16];
                float v = (y + 0.5f) * inv;
                for (int x = 0; x < os; x++)
                {
                    float u = (x + 0.5f) * inv;
                    int n = 0; float best = -1f;
                    for (int p = 0; p < np && n < 16; p++)
                    {
                        float dx = u - cx[p], dy = v - cy[p];
                        dx -= MathF.Round(dx); dy -= MathF.Round(dy); // wrap: the slice still tiles
                        float d = MathF.Sqrt(dx * dx + dy * dy);
                        if (d >= R) continue;
                        float f = 1f - d / R; f = f * f * (3f - 2f * f);
                        float a = (cs[p] * dx - sn[p] * dy) * k + ox[p], b = (sn[p] * dx + cs[p] * dy) * k + oy[p];
                        float h = height != null ? Bilinear1(height, size, a, b) : 0.5f;
                        float score = h + f * 1.5f;
                        wt[n] = score; id[n] = p; su[n] = a; sv[n] = b; n++;
                        if (score > best) best = score;
                    }
                    float r0 = 0, g0 = 0, b0 = 0, a0 = 0, sum = 0;
                    for (int q = 0; q < n; q++)
                    {
                        float w = wt[q] - (best - 0.25f); if (w <= 0f) continue;
                        Bilinear4(src, size, su[q], sv[q], out float cr, out float cg, out float cb, out float ca);
                        if (chX >= 0)
                        {
                            // Patch content is the source turned by -theta, so its normal turns the same way.
                            int p = id[q];
                            float vx = chX == 0 ? cr : chX == 1 ? cg : chX == 2 ? cb : ca, vy = chY == 0 ? cr : chY == 1 ? cg : chY == 2 ? cb : ca;
                            float nx = vx / 127.5f - 1f, ny = vy / 127.5f - 1f;
                            float rx = cs[p] * nx + sn[p] * ny, ry = -sn[p] * nx + cs[p] * ny;
                            float ox2 = (rx + 1f) * 127.5f, oy2 = (ry + 1f) * 127.5f;
                            if (chX == 0) cr = ox2; else if (chX == 1) cg = ox2; else if (chX == 2) cb = ox2; else ca = ox2;
                            if (chY == 0) cr = oy2; else if (chY == 1) cg = oy2; else if (chY == 2) cb = oy2; else ca = oy2;
                        }
                        r0 += cr * w; g0 += cg * w; b0 += cb * w; a0 += ca * w; sum += w;
                    }
                    int i0 = y * os + x;
                    if (sum <= 0f) { o[i0] = src[(y * size / os) * size + x * size / os]; continue; }
                    float s1 = 1f / sum;
                    o[i0] = new Color32(B(r0 * s1), B(g0 * s1), B(b0 * s1), B(a0 * s1));
                }
            });
            return o;
        }

        private static byte B(float v) => (byte)Math.Clamp((int)(v + 0.5f), 0, 255);

        private static void Bilinear4(Color32[] c, int size, float u, float v, out float r, out float g, out float b, out float a)
        {
            float x = u * size - 0.5f, y = v * size - 0.5f;
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int xa = ((x0 % size) + size) % size, ya = ((y0 % size) + size) % size, xb = (xa + 1) % size, yb = (ya + 1) % size;
            Color32 p00 = c[ya * size + xa], p10 = c[ya * size + xb], p01 = c[yb * size + xa], p11 = c[yb * size + xb];
            float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
            r = p00.r * w00 + p10.r * w10 + p01.r * w01 + p11.r * w11;
            g = p00.g * w00 + p10.g * w10 + p01.g * w01 + p11.g * w11;
            b = p00.b * w00 + p10.b * w10 + p01.b * w01 + p11.b * w11;
            a = p00.a * w00 + p10.a * w10 + p01.a * w01 + p11.a * w11;
        }

        private static float Bilinear1(byte[] h, int size, float u, float v)
        {
            float x = u * size - 0.5f, y = v * size - 0.5f;
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int xa = ((x0 % size) + size) % size, ya = ((y0 % size) + size) % size, xb = (xa + 1) % size, yb = (ya + 1) % size;
            return ((h[ya * size + xa] * (1 - fx) + h[ya * size + xb] * fx) * (1 - fy) + (h[yb * size + xa] * (1 - fx) + h[yb * size + xb] * fx) * fy) / 255f;
        }

        private static byte[] HeightBytes(Set s, int size)
        {
            var h = Load(s.Height, size, true);
            if (h == null) return null;
            var o = new byte[h.Length];
            for (int i = 0; i < h.Length; i++) o[i] = h[i].r;
            return o;
        }

        internal static int SeedOfPath(string p) { int x = 17; foreach (char ch in p ?? "") x = x * 31 + ch; return x; }
        private static int SeedOf(Set s) { int x = 17; foreach (char ch in s.Color ?? "") x = x * 31 + ch; return x; }

        // ---------------------------------------------------------------- debug

        /// <summary>Debug ("texdump" in Generated map skip): each terrain material's arrays, every slice saved as PNG with
        /// its channels split (BepInEx\BattleOverhaul-ground).</summary>
        public static void Dump(List<Terrain> terrains)
        {
            string dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-ground");
            Directory.CreateDirectory(dir);
            var seen = new HashSet<IntPtr>();
            foreach (var t in terrains)
            {
                var m = t.materialTemplate;
                if (m == null || !seen.Add(m.Pointer)) continue;
                Plugin.Logger.LogInfo($"Ground dump: {t.name} material {m.name} / {m.shader.name}; layers {LayerList(t.terrainData.terrainLayers)}");
                foreach (var p in new[] { "_Diffuse", "_NormalSAO" })
                {
                    var arr = m.HasProperty(p) ? m.GetTexture(p)?.TryCast<Texture2DArray>() : null;
                    if (arr == null) continue;
                    Plugin.Logger.LogInfo($"  {p}: {arr.name} {arr.width} x{arr.depth} {arr.format} sRGB {arr.isDataSRGB}");
                    for (int s = 0; s < arr.depth; s++)
                    {
                        try
                        {
                            var px = ReadSlice(arr, s, 256, !arr.isDataSRGB);
                            string stem = Path.Combine(dir, $"{Clean(m.name)}{p}_{s}");
                            Write(px, 256, stem + ".png", -1);
                            for (int ch = 0; ch < 4; ch++) Write(px, 256, stem + "_" + "RGBA"[ch] + ".png", ch);
                        }
                        catch (Exception e) { Plugin.Logger.LogWarning($"  slice {s}: {e.Message}"); }
                    }
                }
            }
        }

        private static void Write(Color32[] px, int size, string path, int channel)
        {
            var o = new Color32[px.Length];
            for (int i = 0; i < px.Length; i++)
            {
                if (channel < 0) { o[i] = px[i]; o[i].a = 255; continue; }
                byte v = channel == 0 ? px[i].r : channel == 1 ? px[i].g : channel == 2 ? px[i].b : px[i].a;
                o[i] = new Color32(v, v, v, 255);
            }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            t.SetPixels32(new Il2CppStructArray<Color32>(o));
            t.Apply(false);
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(t));
            UnityEngine.Object.Destroy(t);
        }

        private static string Clean(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s.Replace(' ', '_'); }
    }
}
