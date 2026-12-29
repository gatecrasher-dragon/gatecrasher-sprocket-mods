using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles.AssetManagement;
using UnityEngine;
using Bake = ModuleOverhaul.Models.Bake;
using ModelMesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul
{
    /// <summary>
    /// The baked maps of the mod's models in game (Models.Bake). A model is baked once per session on a worker thread
    /// (about a second) and its textures uploaded when it is done; looks draw nothing of their own until then. Two
    /// kinds of material:
    ///  - Painted: a copy of a vanilla vehicle material (the game's VehicleLit shader, with the vehicle's paint job,
    ///    camo and weathering on it) with the model's four maps in place of the vanilla ones, so the paint, camo and
    ///    its condition go on exactly as on a vanilla part (DPM blue = paint mask, green = wear order, red = grime 0);
    ///  - Unpainted: an HDRP/Lit material with the base colour, mask (metallic, occlusion, smoothness) and normal maps.
    /// </summary>
    internal static class BakedLook
    {
        internal sealed class Baked
        {
            public Bake.Maps Maps;
            public Texture2D Base, Arm, Normal, Dpm, Mask;
            public Material Unpainted;
        }

        private static readonly Dictionary<string, Task<Prepared>> jobs = new();
        private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
        private static readonly System.Threading.SemaphoreSlim gate = new(Workers, Workers);
        private static readonly Dictionary<string, Baked> ready = new();
        private static readonly Dictionary<string, Stopwatch> clocks = new();
        private static string pBase, pArm, pNormal, pDpm;   // the vanilla material's texture properties
        private static bool namesTried;

        /// <summary>The designer's hover and selection highlights go on the part's own (hidden) renderers, by their layer and
        /// rendering layers: copied onto the model each frame so it lights up as the part would.</summary>
        internal static void SyncHighlight(Renderer look, Sprocket.Vehicles.Radios.Radio radio)
        {
            if (look == null || radio == null) return;
            Renderer src = null;
            try
            {
                var grp = radio.model?.TryCast<Sprocket.Vehicles.VehicleObjectModel>()?.model?.TryCast<Sprocket.Vehicles.VehicleRendererGroup>();
                if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
            }
            catch { }
            SyncHighlight(look, src);
        }

        /// <summary>The same, from the game's own (hidden) renderer of any part.</summary>
        internal static void SyncHighlight(Renderer look, Renderer src)
        {
            if (look == null || src == null) return;
            try
            {
                int srcLayer = src.gameObject.layer;
                bool lit = IsHighlight(srcLayer);
                // The look's own layer and mask, as first seen; a look made while the part was highlighted (a rebuild while
                // hovering or resizing) carries the highlight mask, so its own is taken from the part once that ends.
                if (!baseOf.TryGetValue(look.Pointer, out var b))
                {
                    if (lit && IsHighlight(look.gameObject.layer))
                    {
                        if (look.renderingLayerMask != src.renderingLayerMask) look.renderingLayerMask = src.renderingLayerMask;
                        return;
                    }
                    // The vehicle layer the designer draws vehicles on; in battle parts sit on Default (0), which the
                    // battle camera may not draw.
                    int vehicleLayer = LayerMask.NameToLayer("Vehicle Default");
                    baseOf[look.Pointer] = b = (vehicleLayer >= 0 ? vehicleLayer : look.gameObject.layer, IsHighlight(look.gameObject.layer) ? src.renderingLayerMask : look.renderingLayerMask);
                }
                if (Plugin.Verbose.Value && !visLogged.Contains(look.Pointer))
                {
                    if (!visSince.TryGetValue(look.Pointer, out float since)) visSince[look.Pointer] = since = Time.unscaledTime;
                    else if (Time.unscaledTime - since > 3f)
                    {
                        visLogged.Add(look.Pointer);
                        var cam = Camera.main;
                        Plugin.Logger.LogInfo($"Model visibility ({look.name}): visible {look.isVisible}, enabled {look.enabled}, active {look.gameObject.activeInHierarchy}, layer {look.gameObject.layer} '{LayerMask.LayerToName(look.gameObject.layer)}', " +
                            $"rendering mask {look.renderingLayerMask}, bounds {look.bounds.center} size {look.bounds.size}, forced off {look.forceRenderingOff}, " +
                            $"material {(look.sharedMaterial != null ? look.sharedMaterial.shader?.name : "none")}; camera {(cam != null ? $"'{cam.name}' mask {cam.cullingMask:X} draws layer {((cam.cullingMask >> look.gameObject.layer) & 1) == 1}, distance {Vector3.Distance(cam.transform.position, look.bounds.center):0.0} m" : "none")}.");
                    }
                }
                // Only the designer's highlight layers are copied: the hidden placeholder may sit on a layer the camera
                // does not draw (in battle), and the model must not follow it there.
                int layer = srcLayer;
                string name = LayerMask.LayerToName(layer) ?? "";
                bool highlight = lit;
                if (Plugin.Verbose.Value && seenLayers.Add(layer)) Plugin.Logger.LogInfo($"Model highlight: placeholder layer {layer} '{name}'{(highlight ? " (highlight)" : "")}, model base layer {b.Layer} '{LayerMask.LayerToName(b.Layer)}'.");
                int want = highlight ? layer : b.Layer;
                uint mask = highlight ? src.renderingLayerMask : b.Mask;
                if (look.gameObject.layer != want) look.gameObject.layer = want;
                if (look.renderingLayerMask != mask) look.renderingLayerMask = mask;
            }
            catch { }
        }

        /// <summary>Whether a layer is one of the designer's hover or selection highlight layers.</summary>
        internal static bool IsHighlight(int layer)
        {
            string name = LayerMask.LayerToName(layer) ?? "";
            return name.IndexOf("Highlight", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Hover", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Select", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static readonly Dictionary<IntPtr, (int Layer, uint Mask)> baseOf = new();
        private static readonly HashSet<int> seenLayers = new();
        private static readonly HashSet<IntPtr> visLogged = new();
        private static readonly Dictionary<IntPtr, float> visSince = new();

        /// <summary>The scale that undoes the part's own (the models are in metres) and carries its mirror: the game mirrors a
        /// part by flipping its model in x (VehicleObjectModel.SetXFlipped), not by a negative scale.</summary>
        /// <summary>The game's own drawn model of the part (the hidden placeholder), or null.</summary>
        internal static Renderer GameModel(Sprocket.Vehicles.Radios.Radio radio)
        {
            try
            {
                var grp = radio.model?.TryCast<Sprocket.Vehicles.VehicleObjectModel>()?.model?.TryCast<Sprocket.Vehicles.VehicleRendererGroup>();
                if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) return lod.renderer;
            }
            catch { }
            return null;
        }

        /// <summary>The part's world rotation as the game draws its model (the frame our model and its armour box share).</summary>
        internal static Quaternion ModelRotation(Sprocket.Vehicles.Radios.Radio radio)
        {
            var src = GameModel(radio);
            var W = src != null ? src.transform.localToWorldMatrix : radio.transform.localToWorldMatrix;
            Vector3 up = W.GetColumn(1), fwd = W.GetColumn(2);
            return up.sqrMagnitude > 1e-12f && fwd.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(fwd.normalized, up.normalized) : radio.transform.rotation;
        }

        /// <summary>
        /// Where the game draws the part: the bottom-face centre of its own model (the hidden placeholder), turned and
        /// mirrored as that model. In battle the part's own GameObjects all sit at one point on the vehicle; only the
        /// model renderer is where the part is. Falls back to the part's transform.
        /// </summary>
        internal static void Anchor(Sprocket.Vehicles.Radios.Radio radio, out Vector3 position, out Quaternion rotation, out float mirror)
        {
            var rt = radio.transform;
            Renderer src = GameModel(radio);
            var t = src != null ? src.transform : rt;
            var W = t.localToWorldMatrix;
            mirror = W.determinant < 0f ? -1f : 1f;
            Vector3 up = W.GetColumn(1), fwd = W.GetColumn(2);
            rotation = up.sqrMagnitude > 1e-12f && fwd.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(fwd.normalized, up.normalized) : t.rotation;
            position = t.position;
            if (src == null) return;
            try
            {
                // The model's own bounds: its bottom-face centre is the part's origin.
                Bounds b;
                var mf = src.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) b = mf.sharedMesh.bounds;
                else b = src.localBounds;
                if (b.size.sqrMagnitude > 1e-10f) position = t.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z));
                // A carousel turns about the part's origin (its space boxes and the ring checks use it), not the placeholder's centre.
                if (Parts.Of(radio)?.Kind == ModuleKind.Autoloader)
                {
                    var u = rotation * Vector3.up;
                    // The game model's own origin (the part's in the designer; in battle the part's transform may be elsewhere).
                    position = t.position + u * Vector3.Dot(position - t.position, u);
                }
            }
            catch { }
        }

        internal static void PlaceLook(Transform look, Sprocket.Vehicles.Radios.Radio radio)
        {
            var rt = radio.transform;
            Anchor(radio, out var pos, out var rot, out float f);
            look.SetPositionAndRotation(pos, rot);
            // World scale 1 (the model is in metres), mirrored as the game's model.
            var pl = look.parent != null ? look.parent.lossyScale : Vector3.one;
            look.localScale = new Vector3(f / Mathf.Max(1e-6f, Mathf.Abs(pl.x)), 1f / Mathf.Max(1e-6f, Mathf.Abs(pl.y)), 1f / Mathf.Max(1e-6f, Mathf.Abs(pl.z)));
            if (look.parent != null && look.parent.localToWorldMatrix.determinant < 0f) look.localScale = Vector3.Scale(look.localScale, new Vector3(-1f, 1f, 1f));
            if (Plugin.Verbose.Value && logged.Add(radio.Pointer))
            {
                var src = GameModel(radio);
                string vt = ""; try { vt = radio.VehicleTransform != null ? radio.VehicleTransform.transform.position.ToString() : "none"; } catch { }
                Plugin.Logger.LogInfo($"Model pose: part at {rt.position}, vehicle transform at {vt}, game model at {(src != null ? src.transform.position.ToString() : "none")} (det {(src != null ? src.transform.localToWorldMatrix.determinant : 0f):0.#}), look at {pos}, mirror {f}.");
            }
        }

        private static readonly HashSet<IntPtr> logged = new();

        /// <summary>Whether this model's bake failed (its part then keeps the placeholder).</summary>
        internal static bool Failed(string key) => ready.TryGetValue(key, out var b) && b == null;

        /// <summary>The baked model, or null while it is still baking (or failed).</summary>
        /// <summary>A finished bake as the GPU wants it: the maps' atlas uv, and each texture as a ready BC3 mip chain.</summary>
        internal sealed class Prepared
        {
            internal Bake.Maps Maps;   // Size, TexelsPerMetre, UV (the raw maps are dropped once compressed)
            internal byte[] Base, Arm, Normal, Dpm, Mask;
        }

        internal static Baked Get(string key, Func<ModelMesh> build, Bake.Finish[] finishes, int size)
        {
            if (ready.TryGetValue(key, out var b)) return b;
            if (!jobs.TryGetValue(key, out var job))
            {
                clocks[key] = Stopwatch.StartNew();
                jobs[key] = Task.Run(() =>
                {
                    gate.Wait();   // a few at a time: a burst of bakes (game load, battle) would otherwise starve each other
                    try
                    {
                        var model = build();
                        string id = BakeCache.Id(key, model, finishes, size);   // the model's content, not the mod's build
                        var cached = BakeCache.Load(id, size);
                        if (cached != null) return cached;
                        baking = key;   // a cache miss: the slow path, named on the loading screen
                        System.Threading.Interlocked.Increment(ref bakedNow);
                        var m = Bake.Run(model, finishes, size);
                        var p = new Prepared
                        {
                            Base = TexturePrep.Bc3Chain(m.Base, m.Size),
                            Arm = TexturePrep.Bc3Chain(m.Arm, m.Size),
                            Normal = TexturePrep.Bc3Chain(m.Normal, m.Size),
                            Dpm = TexturePrep.Bc3Chain(m.Dpm, m.Size),
                            Mask = TexturePrep.Bc3Chain(MaskFrom(m.Arm), m.Size),
                        };
                        m.Base = m.Arm = m.Normal = m.Dpm = null;
                        p.Maps = m;
                        BakeCache.Save(id, p);
                        if (baking == key) baking = null;
                        return p;
                    }
                    finally { gate.Release(); }
                });
                return null;
            }
            if (!job.IsCompleted) return null;
            if (job.IsFaulted || job.Result == null)
            {
                if (!ready.ContainsKey(key)) Plugin.Logger.LogError($"Bake of {key} failed: {job.Exception?.GetBaseException().Message}");
                ready[key] = null;
                return null;
            }
            var r = job.Result;
            int s = r.Maps.Size;
            b = new Baked
            {
                Maps = r.Maps,
                Base = Upload(key + " base colour", r.Base, s, false),
                Arm = Upload(key + " ARM", r.Arm, s, true),
                Normal = Upload(key + " normal", r.Normal, s, true),
                Dpm = Upload(key + " DPM", r.Dpm, s, true),
                Mask = Upload(key + " mask", r.Mask, s, true),
            };
            ready[key] = b;
            Plugin.Verb($"Baked {key}: {s}^2 atlas, {r.Maps.TexelsPerMetre / 1000f:0.00} texels/mm, {clocks[key].ElapsedMilliseconds} ms.");
            return b;
        }

        private static bool startupStarted, launchDone;
        private static volatile string baking;
        private static int bakedNow;
        private static readonly Stopwatch pumpClock = new();

        /// <summary>Starts every model's bakes at their default sizes, from the plugin's load (the game is still loading).
        /// Again at the part database load is harmless: started bakes are not repeated.</summary>
        internal static void StartupBakes()
        {
            if (startupStarted) return;
            startupStarted = true;
            ModelLook.Prewarm();
            RangefinderLook.Prewarm();
            EraTileLook.Prewarm();
            Plugin.Logger.LogInfo($"Startup bakes: {jobs.Count} model(s) queued, {Workers} at a time (cached ones load from disk).");
        }

        /// <summary>Each frame: one finished bake is turned into textures, so they are ready before they are needed (a tile
        /// set off in battle would otherwise upload its spent models' maps all in that frame).</summary>
        internal static void Pump()
        {
            if (startupStarted && !launchDone)
            {
                if (ready.Count >= jobs.Count)
                {
                    launchDone = true; LaunchProgress.Done("Module Overhaul");
                    Plugin.Logger.LogInfo($"Launch: {jobs.Count} models ready {UnityEngine.Time.realtimeSinceStartup:0.0} s after start ({bakedNow} baked now, the rest from the cache).");
                }
                else
                {
                    string b = baking;
                    LaunchProgress.Report("Module Overhaul", b != null ? $"Baking and caching models (first launch): {b}" : "Loading models", ready.Count, jobs.Count);
                }
            }
            if (jobs.Count == ready.Count) return;
            pumpClock.Restart();
            foreach (var kv in jobs)
            {
                if (ready.ContainsKey(kv.Key) || !kv.Value.IsCompleted) continue;
                try { Get(kv.Key, null, null, 0); } catch (Exception e) { Plugin.Logger.LogError($"Bake upload of {kv.Key} failed: {e.Message}"); ready[kv.Key] = null; }
                if (launchDone || pumpClock.ElapsedMilliseconds > 60) return;   // one per frame; several behind the loading screen
            }
        }

        /// <summary>HDRP's mask map from the ARM map: metallic, occlusion, detail mask, smoothness.</summary>
        private static byte[] MaskFrom(byte[] arm)
        {
            var o = new byte[arm.Length];
            for (int i = 0; i < arm.Length; i += 4)
            {
                o[i] = arm[i + 2]; o[i + 1] = arm[i]; o[i + 2] = 0; o[i + 3] = (byte)(255 - arm[i + 1]);
            }
            return o;
        }

        /// <summary>A texture from a ready BC3 mip chain: one copy, no work on the main thread.</summary>
        private static Texture2D Upload(string name, byte[] bc3, int size, bool linear)
        {
            var tex = new Texture2D(size, size, TextureFormat.DXT5, TexturePrep.Mips(size), linear) { name = "MO baked " + name };
            var h = System.Runtime.InteropServices.GCHandle.Alloc(bc3, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { tex.LoadRawTextureData(h.AddrOfPinnedObject(), bc3.Length); }
            finally { h.Free(); }
            tex.Apply(false, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            tex.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(tex);
            return tex;
        }

        /// <summary>Fills a Unity mesh from a model mesh: one submesh, the atlas in uv0, tangents for the normal map.
        /// The model may be a stretched build of the baked one (same vertices, other positions).</summary>
        internal static void Fill(Mesh mesh, ModelMesh m, System.Numerics.Vector2[] atlas)
        {
            int n = m.P.Count;
            var verts = new Vector3[n];
            var normals = new Vector3[n];
            var uvs = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                verts[i] = new Vector3(m.P[i].X, m.P[i].Y, m.P[i].Z);
                normals[i] = new Vector3(m.N[i].X, m.N[i].Y, m.N[i].Z);
                uvs[i] = i < atlas.Length ? new Vector2(atlas[i].X, atlas[i].Y) : Vector2.zero;
            }
            mesh.Clear();
            mesh.vertices = new Il2CppStructArray<Vector3>(verts);
            mesh.normals = new Il2CppStructArray<Vector3>(normals);
            mesh.uv = new Il2CppStructArray<Vector2>(uvs);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(new Il2CppStructArray<int>(m.T.ToArray()), 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }

        /// <summary>The unpainted material of a baked model (HDRP/Lit), shared by every part of that model.</summary>
        internal static Material Unpainted(string key, Baked b)
        {
            if (b.Unpainted != null) return b.Unpainted;
            var shader = Shader.Find("HDRP/Lit");
            if (shader == null) return null;
            var mat = new Material(shader) { name = "MO baked " + key, hideFlags = HideFlags.HideAndDontSave };
            if (mat.HasProperty("_BaseColorMap")) mat.SetTexture("_BaseColorMap", b.Base);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_NormalMap"))
            {
                mat.SetTexture("_NormalMap", b.Normal);
                if (mat.HasProperty("_NormalScale")) mat.SetFloat("_NormalScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            }
            if (mat.HasProperty("_MaskMap"))
            {
                mat.SetTexture("_MaskMap", b.Mask);
                foreach (var (p, v) in new[] { ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_Metallic", 1f), ("_Smoothness", 1f) })
                    if (mat.HasProperty(p)) mat.SetFloat(p, v);
                mat.EnableKeyword("_MASKMAP");
            }
            UnityEngine.Object.DontDestroyOnLoad(mat);
            b.Unpainted = mat;
            return mat;
        }

        /// <summary>A copy of a vanilla vehicle material (paint job, camo, weathering) with the baked maps in place of its
        /// own; null if the vanilla material's texture slots cannot be found.</summary>
        internal static Material Painted(Material vanilla, Baked b, string name)
        {
            if (vanilla == null || !Names(vanilla)) return null;
            var copy = new Material(vanilla) { name = name, hideFlags = HideFlags.DontSave };
            copy.SetTexture(pBase, b.Base);
            copy.SetTexture(pArm, b.Arm);
            copy.SetTexture(pNormal, b.Normal);
            copy.SetTexture(pDpm, b.Dpm);
            return copy;
        }

        /// <summary>Finds which texture properties of the vanilla material hold its base colour, ARM, normal and DPM maps.</summary>
        private static bool Names(Material vanilla)
        {
            if (pBase != null) return true;
            if (namesTried) return false;
            try
            {
                Texture2D tb = null, ta = null, tn = null, td = null;
                if (!VehicleMaterial.TryGetMaterialTextures(vanilla, out tb, out ta, out tn, out td)) return false;
                namesTried = true;
                var names = vanilla.GetTexturePropertyNames();
                var all = new List<string>();
                foreach (var n in names)
                {
                    var t = vanilla.GetTexture(n);
                    all.Add($"{n}={(t != null ? t.name : "-")}");
                    if (t == null) continue;
                    if (tb != null && t.Pointer == tb.Pointer) pBase = n;
                    else if (ta != null && t.Pointer == ta.Pointer) pArm = n;
                    else if (tn != null && t.Pointer == tn.Pointer) pNormal = n;
                    else if (td != null && t.Pointer == td.Pointer) pDpm = n;
                }
                Plugin.Verb($"Vehicle material '{vanilla.name}' ({vanilla.shader?.name}): base {pBase}, ARM {pArm}, normal {pNormal}, DPM {pDpm}; all: {string.Join(", ", all)}.");
                if (pBase == null || pArm == null || pNormal == null || pDpm == null) { pBase = null; return false; }
                return true;
            }
            catch (Exception e)
            {
                namesTried = true;
                Plugin.Logger.LogError($"Vehicle material slots not found: {e.Message}");
                return false;
            }
        }
    }
}
