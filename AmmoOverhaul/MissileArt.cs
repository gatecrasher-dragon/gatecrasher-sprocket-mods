using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using P = Prerender;

namespace AmmoOverhaul
{
    /// <summary>
    /// Textured Launcher models. The shapes and painted skins come from the shared Prerender code (linked
    /// into this assembly); each model is built once on first use into a Unity mesh (nose along +Z, in
    /// calibres) and a texture, with a matte and a glossy (glass) material.
    /// </summary>
    internal static class MissileArt
    {
        internal sealed class Art
        {
            public string Key;
            public Mesh Mesh;
            public Material[] Materials;
            public float MinZ, MaxZ; // extent along the axis, calibres
            public Vector3 Centre;   // bounds centre, calibres
            public float Size;       // largest bounds extent, calibres
            public float Volume;     // enclosed volume of closed parts, cubic calibres
        }

        private static readonly Dictionary<string, Art> cache = new();
        private static readonly HashSet<string> failed = new();
        private static Shader shader;
        private static bool shaderLogged;

        private static readonly Dictionary<string, Action<P.Mesh>> builders = new()
        {
            ["hvar"] = P.Shapes.Hvar,
            ["rp3"] = P.Shapes.Rp3,
            ["hydra"] = m => P.Shapes.Hydra(m, true),
            ["hydra-folded"] = m => P.Shapes.Hydra(m, false),
            ["zuni"] = m => P.Shapes.Zuni(m, false),
            ["zuni-folded"] = m => P.Shapes.Zuni(m, true),
            ["malyutka"] = P.Shapes.Malyutka,
            ["type64"] = P.Shapes.Type64,
            ["konkurs"] = m => P.Shapes.Konkurs(m, false),
            ["konkurs-folded"] = m => P.Shapes.Konkurs(m, true),
            ["tow"] = m => P.Shapes.Tow(m, false),
            ["tow-folded"] = m => P.Shapes.Tow(m, true),
            ["it1"] = P.Shapes.ItOne,
            ["kornet"] = m => P.Shapes.Kornet(m, false),
            ["kornet-folded"] = m => P.Shapes.Kornet(m, true),
            ["compact-tv"] = P.Shapes.CompactTv,
            ["maverick"] = P.Shapes.Maverick,
            ["rail-malyutka"] = P.Shapes.MalyutkaRail,
            ["rail-type64"] = P.Shapes.Type64Rail,
            ["tube-konkurs"] = m => P.Shapes.KonkursTube(m, false),
            ["tube-tow"] = m => P.Shapes.TowTube(m, false),
            ["beam-it1"] = m => P.Shapes.ItOneBeam(m, false),
            ["tube-kornet"] = m => P.Shapes.KornetTube(m, false),
            ["unit-konkurs"] = P.Shapes.KonkursUnit,
            ["unit-tow"] = P.Shapes.TowUnit,
            ["unit-green"] = P.Shapes.GreenUnit,
        };

        /// <summary>Model by key; launcher keys with a length take it after a colon ("rail-rocket:13.6").</summary>
        internal static Art Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (cache.TryGetValue(key, out var a) && a.Mesh != null && !a.Mesh.WasCollected) return a;
            if (failed.Contains(key)) return null;
            // Long pieces (rails over ~16 calibres) do not fit the texture sheet at full detail: retry coarser.
            string last = null;
            foreach (double ppc in new[] { 64.0, 40.0, 24.0, 12.0 })
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var m = new P.Mesh(2048, 2048, ppc) { Name = key };
                    if (!Shape(key, m)) { failed.Add(key); return null; }
                    double volume = m.Volume();
                    a = ToUnity(key, m);
                    a.Volume = (float)volume;
                    cache[key] = a;
                    LauncherLog.Verb($"Art: built '{key}' ({m.Tris.Count} triangles, texture 2048x{m.UsedHeight} at {ppc} px per calibre) in {sw.ElapsedMilliseconds} ms.");
                    return a;
                }
                catch (Exception e)
                {
                    last = e.Message;
                    if (!e.Message.Contains("Atlas full")) break;
                }
            }
            failed.Add(key);
            LauncherLog.Error($"Art: '{key}' could not be built: {last}");
            return null;
        }

        private static bool Shape(string key, P.Mesh m)
        {
            if (builders.TryGetValue(key, out var b)) { b(m); return true; }
            if (P.RackKeys.Build(key, m)) return true; // shells, cases, charges, replay pieces
            int colon = key.IndexOf(':');
            if (colon < 0) return false;
            string kind = key.Substring(0, colon);
            if (!double.TryParse(key.Substring(colon + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double len)) return false;
            switch (kind)
            {
                case "rail-rocket": P.Shapes.RocketRail(m, len); return true;
                case "tube-rocket": P.Shapes.RocketTube(m, len); return true;
                case "rail-guided": P.Shapes.GuidedRail(m, len); return true;
                default: return false;
            }
        }
        /// <summary>Model space (x nose, y up, z side) to Unity (z nose, y up, x right): a rotation, no mirror.</summary>
        private static Vector3 U(P.V v) => new Vector3((float)-v.Z, (float)v.Y, (float)v.X);

        private static Art ToUnity(string key, P.Mesh m)
        {
            int texH = Math.Max(8, m.UsedHeight);
            int S = m.Atlas.W;
            var verts = new List<Vector3>(m.Tris.Count * 3);
            var norms = new List<Vector3>(m.Tris.Count * 3);
            var uvs = new List<Vector2>(m.Tris.Count * 3);
            var matte = new List<int>(m.Tris.Count * 3);
            var gloss = new List<int>();
            var sheet = new List<int>(); // triangles drawn from the shared ammunition sheet
            bool own = false, onSheet = false;
            float minZ = float.MaxValue, maxZ = float.MinValue;

            void Add(List<int> into, P.Vert a, P.Vert b, P.Vert c, Vector3 na, Vector3 nb, Vector3 nc)
            {
                foreach (var (v, n) in new[] { (a, na), (b, nb), (c, nc) })
                {
                    into.Add(verts.Count);
                    var p = U(v.P);
                    verts.Add(p);
                    norms.Add(n);
                    uvs.Add(onSheet ? new Vector2((float)v.U, (float)v.W) : new Vector2((float)v.U, (float)(v.W * S / texH)));
                    if (p.z < minZ) minZ = p.z;
                    if (p.z > maxZ) maxZ = p.z;
                }
            }

            for (int ti = 0; ti < m.Tris.Count; ti++)
            {
                var t = m.Tris[ti];
                onSheet = m.SharedTri[ti];
                if (!onSheet) own = true;
                var list = onSheet ? sheet : t.Spec >= 0.8 ? gloss : matte;
                Vector3 a = U(t.A.P), b = U(t.B.P), c = U(t.C.P);
                Vector3 g = Vector3.Cross(b - a, c - a);
                if (g.sqrMagnitude < 1e-14f) continue;
                Vector3 na = U(t.A.N), nb = U(t.B.N), nc = U(t.C.N);
                bool smooth = na.sqrMagnitude > 1e-6f && nb.sqrMagnitude > 1e-6f && nc.sqrMagnitude > 1e-6f;
                if (smooth)
                {
                    // Unity's front face: Cross(b - a, c - a) towards the viewer, i.e. along the normal.
                    if (Vector3.Dot(g, na + nb + nc) >= 0f) Add(list, t.A, t.B, t.C, na.normalized, nb.normalized, nc.normalized);
                    else Add(list, t.A, t.C, t.B, na.normalized, nc.normalized, nb.normalized);
                }
                else
                {
                    // Flat parts (fins, plates): both sides, flat shaded.
                    Vector3 f = g.normalized;
                    Add(list, t.A, t.B, t.C, f, f, f);
                    Add(list, t.A, t.C, t.B, -f, -f, -f);
                }
            }

            var mesh = new Mesh { name = "AmmoOverhaul art " + key };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = new Il2CppStructArray<Vector3>(verts.ToArray());
            mesh.normals = new Il2CppStructArray<Vector3>(norms.ToArray());
            mesh.uv = new Il2CppStructArray<Vector2>(uvs.ToArray());
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new Il2CppStructArray<int>(matte.ToArray()), 0);
            mesh.SetTriangles(new Il2CppStructArray<int>(gloss.ToArray()), 1);
            mesh.SetTriangles(new Il2CppStructArray<int>(sheet.ToArray()), 2);
            mesh.RecalculateBounds();
            try { mesh.RecalculateTangents(); } catch { }
            mesh.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(mesh);
            mesh.UploadMeshData(true);

            Material shared = sheet.Count > 0 ? SheetMaterial() : null;
            Material ownMatte = shared, ownGloss = shared;
            if (own || shared == null)
            {
                m.PadAtlas(); // no magenta between parts for the distant mipmaps to blend in
                var tex = Texture(key, m, texH);
                Texture2D normal = null, mask = null;
                try { (normal, mask) = SurfaceMaps(key, m, texH); }
                catch (Exception e) { LauncherLog.Error($"Art: surface maps for '{key}' failed: {e.Message}"); }
                ownMatte = NewMaterial(tex, 0.28f, key, normal, mask);
                ownGloss = NewMaterial(tex, 0.9f, key + " glass", normal, null);
            }
            return new Art
            {
                Key = key, Mesh = mesh, MinZ = minZ, MaxZ = maxZ,
                Centre = mesh.bounds.center, Size = Math.Max(mesh.bounds.size.x, Math.Max(mesh.bounds.size.y, mesh.bounds.size.z)),
                Materials = new[] { ownMatte, ownGloss, shared ?? ownMatte },
            };
        }

        /// <summary>
        /// The normal map (tangent space, from the painted relief) and the mask map (HDRP Lit: metal in red,
        /// occlusion in green, detail mask in blue, smoothness in alpha), both linear.
        /// </summary>
        private static (Texture2D normal, Texture2D mask) SurfaceMaps(string key, P.Mesh m, int h)
        {
            if (m.HeightMap == null) return (null, null);
            int w = m.Atlas.W;
            var np = new Color32[w * h];
            var mp = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    var n = m.NormalAt(x, y);
                    // HDRP unpacks normal maps as (x in alpha, y in green) after multiplying alpha by red: red = 1.
                    np[i] = new Color32(255, B(n.Y * 0.5 + 0.5), B(n.Z * 0.5 + 0.5), B(n.X * 0.5 + 0.5));
                    // Occlusion: a little darker in grooves.
                    double ao = Math.Clamp(1.0 + Math.Min(0f, m.HeightMap[i]) * 0.25, 0.6, 1.0);
                    mp[i] = new Color32(B(m.MetalMap[i]), B(ao), 0, B(m.SmoothMap[i]));
                }
            Texture2D Make(string name, Color32[] px)
            {
                var t = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "AmmoOverhaul art " + key + " " + name };
                t.wrapMode = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Trilinear;
                t.anisoLevel = 4;
                t.SetPixels32(new Il2CppStructArray<Color32>(px));
                t.Apply(true, true);
                t.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(t);
                return t;
            }
            return (Make("normal", np), Make("mask", mp));
        }

        private static Material sheetMaterial;

        /// <summary>
        /// The one material every round, case and replay piece shares: the ammunition sheet (colour, normal,
        /// mask), built on first use. It repeats along its width and is clamped down its height.
        /// </summary>
        private static Material SheetMaterial()
        {
            if (sheetMaterial != null) return sheetMaterial;
            var sw = Stopwatch.StartNew();
            P.AmmoAtlas.Build();
            int s = P.AmmoAtlas.Size;
            var cp = new Color32[s * s]; var np = new Color32[s * s]; var mp = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int i = y * s + x;
                    var c = P.AmmoAtlas.Colour[i];
                    cp[i] = new Color32(B(c.X), B(c.Y), B(c.Z), 255);
                    var n = P.AmmoAtlas.NormalAt(x, y);
                    np[i] = new Color32(255, B(n.Y * 0.5 + 0.5), B(n.Z * 0.5 + 0.5), B(n.X * 0.5 + 0.5));
                    double ao = Math.Clamp(1.0 + Math.Min(0f, P.AmmoAtlas.Height[i]) * 0.25, 0.6, 1.0);
                    mp[i] = new Color32(B(P.AmmoAtlas.Metal[i]), B(ao), 0, B(P.AmmoAtlas.Smooth[i]));
                }
            Texture2D Make(string name, Color32[] px, bool linear)
            {
                var t = new Texture2D(s, s, TextureFormat.RGBA32, true, linear) { name = "AmmoOverhaul ammunition " + name };
                t.wrapModeU = TextureWrapMode.Repeat;
                t.wrapModeV = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Trilinear;
                t.anisoLevel = 4;
                t.SetPixels32(new Il2CppStructArray<Color32>(px));
                t.Apply(true, true);
                t.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(t);
                return t;
            }
            sheetMaterial = NewMaterial(Make("colour", cp, false), 0.28f, "ammunition", Make("normal", np, true), Make("mask", mp, true));
            LauncherLog.Verb($"Art: shared ammunition sheet {s}x{s} ({P.AmmoAtlas.Strips.Length} surfaces) built in {sw.ElapsedMilliseconds} ms.");
            return sheetMaterial;
        }

        private static Texture2D Texture(string key, P.Mesh m, int h)
        {
            int w = m.Atlas.W;
            var px = new Color32[w * h];
            var src = m.Atlas.Px;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = src[y * w + x];
                    px[y * w + x] = new Color32(B(c.X), B(c.Y), B(c.Z), 255);
                }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "AmmoOverhaul art " + key };
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels32(new Il2CppStructArray<Color32>(px));
            tex.Apply(true, true);
            tex.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(tex);
            return tex;
        }

        private static byte B(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);

        private static bool mapsLogged;

        private static Material NewMaterial(Texture2D tex, float smoothness, string name, Texture2D normal = null, Texture2D mask = null)
        {
            Material mat = null;
            shader ??= Shader.Find("HDRP/Lit");
            if (shader != null) mat = new Material(shader);
            else if (RackAssets.TryFind()) mat = new Material(RackAssets.Material);
            if (mat == null) throw new InvalidOperationException("no lit shader found");
            if (!shaderLogged)
            {
                shaderLogged = true;
                LauncherLog.Verb($"Art: material shader '{mat.shader?.name}', base map {mat.HasProperty("_BaseColorMap")}, main tex {mat.HasProperty("_MainTex")}.");
            }
            mat.name = "AmmoOverhaul art " + name;
            foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_BaseMap" })
                if (mat.HasProperty(p)) mat.SetTexture(p, tex);
            foreach (var p in new[] { "_BaseColor", "_Color" })
                if (mat.HasProperty(p)) mat.SetColor(p, Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            var used = new List<string>();
            if (normal != null && mat.HasProperty("_NormalMap"))
            {
                mat.SetTexture("_NormalMap", normal);
                if (mat.HasProperty("_NormalScale")) mat.SetFloat("_NormalScale", 1f);
                if (mat.HasProperty("_NormalMapSpace")) mat.SetFloat("_NormalMapSpace", 0f); // tangent space
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
                used.Add("normal");
            }
            if (mask != null && mat.HasProperty("_MaskMap"))
            {
                mat.SetTexture("_MaskMap", mask);
                // The mask holds the values themselves: remap ranges 0-1.
                foreach (var (p, v) in new[] { ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_Metallic", 1f) })
                    if (mat.HasProperty(p)) mat.SetFloat(p, v);
                mat.EnableKeyword("_MASKMAP");
                used.Add("mask");
            }
            if (!mapsLogged && used.Count > 0)
            {
                mapsLogged = true;
                LauncherLog.Verb($"Art: surface maps on '{name}': {string.Join(", ", used)} (keywords {string.Join(" ", mat.shaderKeywords ?? new string[0])}).");
            }
            mat.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(mat);
            return mat;
        }

        /// <summary>A child object drawing an art model.</summary>
        internal static GameObject Spawn(Art art, Transform parent, string name, int layer)
        {
            var go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;
            if (parent != null) go.transform.SetParent(parent, false);
            go.layer = layer;
            go.AddComponent<MeshFilter>().sharedMesh = art.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new Il2CppReferenceArray<Material>(art.Materials);
            try { if (RackAssets.Ready) r.renderingLayerMask = RackAssets.RenderingLayerMask; } catch { }
            return go;
        }

        // ------------------------------------------------------------------ which model

        /// <summary>The models of a Launcher: missile, its launcher piece, the sight (or null) and the missile's offset along the axis.</summary>
        internal readonly struct Pick
        {
            public readonly string Missile, Flight, Launcher, Unit;
            public readonly float Offset; // calibres the missile sits forward of the launcher piece's origin
            public Pick(string missile, string flight, string launcher, string unit, float offset)
            { Missile = missile; Flight = flight; Launcher = launcher; Unit = unit; Offset = offset; }
        }

        internal static Pick For(LauncherSettings s, float calibreM, bool heat)
        {
            float mm = calibreM * 1000f;
            bool tube = !s.Rails;
            switch (s.Guidance)
            {
                case Guidance.Rocket:
                    if (mm >= 127f) return tube ? new Pick("zuni-folded", "zuni", "tube-rocket:21.4", null, 0.3f) : new Pick("zuni", "zuni", "rail-rocket:21", null, 0f);
                    if (!tube) return heat ? new Pick("rp3", "rp3", "rail-rocket:12.2", null, 0f) : new Pick("hvar", "hvar", "rail-rocket:13.6", null, 0f);
                    return new Pick("hydra-folded", "hydra", "tube-rocket:15", null, 0.4f);
                case Guidance.Mclos:
                    return mm >= 150f ? new Pick("type64", "type64", "rail-type64", null, 0.3f) : new Pick("malyutka", "malyutka", "rail-malyutka", null, 0.2f);
                case Guidance.Saclos:
                    if (!tube)
                    {
                        string m = mm >= 170f ? "it1" : mm >= 150f ? "tow" : "konkurs";
                        return new Pick(m, m, "beam-it1", "unit-green", 0.2f);
                    }
                    return mm >= 150f ? new Pick("tow-folded", "tow", "tube-tow", "unit-tow", 0f) : new Pick("konkurs-folded", "konkurs", "tube-konkurs", "unit-konkurs", 0.3f);
                case Guidance.BeamRiding:
                    return tube ? new Pick("kornet-folded", "kornet", "tube-kornet", "unit-green", 0.3f) : new Pick("kornet", "kornet", "rail-guided:8.6", "unit-green", 0f);
                default: // TV: rail only
                    {
                        string m = mm >= 200f ? "maverick" : "compact-tv";
                        return new Pick(m, m, "rail-guided:7", null, 0.2f);
                    }
            }
        }
    }
}
