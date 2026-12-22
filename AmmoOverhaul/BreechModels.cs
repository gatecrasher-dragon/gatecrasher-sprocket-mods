using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Cannons.Editor;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;
using Art = Prerender.Breeches;

namespace AmmoOverhaul
{
    /// <summary>
    /// The breech designs a cannon can carry. The six cannon designs are picked in the cannon editor and saved
    /// with the cannon blueprint by name. Autocannons do not choose: the small breech up to 36 mm, the large
    /// one above it.
    /// </summary>
    internal static class BreechDesigns
    {
        /// <summary>Names shown in the editor, in the order of Art.Breech.All.</summary>
        internal static readonly string[] Labels = { "Halvard", "Marlowe", "Castellan", "Dunmore", "Orrin", "Tessel" };

        /// <summary>An autocannon above this calibre carries the large breech.</summary>
        internal const int LargeAutocannonAboveMm = 36;

        /// <summary>Extra length of an autocannon's breech model: 25 mm at 20 mm calibre, 100 mm at 40 mm, on a straight line (3.75 x calibre - 50).</summary>
        internal static float AutocannonExtraMm(float calibreMm) => Math.Max(0f, 3.75f * calibreMm - 50f);

        internal static int IndexOf(CannonBlueprint blueprint)
        {
            string name = LauncherData.Breech(blueprint);
            var all = Art.Breech.All;
            if (name != null)
                for (int i = 0; i < all.Length; i++)
                    if (all[i].Name == name) return i;
            return 0;
        }

        internal static void Set(CannonBlueprint blueprint, int index)
        {
            var all = Art.Breech.All;
            LauncherData.SetBreech(blueprint, all[Math.Clamp(index, 0, all.Length - 1)].Name);
        }
    }

    /// <summary>
    /// The breeches' materials: one per look of the shared art code (Prerender.Breeches.BreechArt). A black look
    /// uses the normal map and the mask of its white twin where the art code finds them identical.
    /// Edge looks are strips whose alpha is the wear: they are alpha clipped, so a strip shows only where it is worn.
    /// </summary>
    internal static class BreechMaterials
    {
        private static Material[] byLook;
        private static Shader shader;

        internal static Material Of(Art.Look look)
        {
            if (byLook == null || byLook[0] == null) Build();
            return byLook[(int)look];
        }

        private static int TwinOf(Art.Look look) => look switch
        {
            Art.Look.Black => (int)Art.Look.Paint,
            Art.Look.BlackEdgeLight => (int)Art.Look.PaintEdgeLight,
            Art.Look.BlackEdge => (int)Art.Look.PaintEdge,
            Art.Look.BlackEdgeHeavy => (int)Art.Look.PaintEdgeHeavy,
            _ => -1,
        };

        private static void Build()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Art.BreechArt.Build();
            var maps = Art.BreechArt.Maps;
            var mats = new Material[maps.Length];
            var normals = new Texture2D[maps.Length];
            var masks = new Texture2D[maps.Length];
            int textures = 0;
            for (int i = 0; i < maps.Length; i++)
            {
                var look = (Art.Look)i;
                var map = maps[i];
                if (map == null) continue;
                int n = map.W * map.H;
                int twin = TwinOf(look);
                bool sameRelief = twin >= 0 && normals[twin] != null && Art.BreechArt.SameRelief(look, (Art.Look)twin);
                bool sameMask = sameRelief && Art.BreechArt.SameMask(look, (Art.Look)twin);

                var colour = new Color32[n];
                for (int p = 0; p < n; p++)
                {
                    var t = map.Source[p];
                    colour[p] = new Color32(B(t.R), B(t.G), B(t.B), map.Strip ? B(t.Alpha) : (byte)255);
                }
                var colourTex = Texture($"{look} colour", colour, map.W, map.H, false, map.Strip);
                textures++;

                if (sameRelief) normals[i] = normals[twin];
                else
                {
                    var normal = new Color32[n];
                    for (int p = 0; p < n; p++)
                    {
                        var s = map.Surface[p];
                        float nz = MathF.Sqrt(Math.Max(0f, 1f - s.X * s.X - s.Y * s.Y));
                        // HDRP unpacks normal maps as (x in alpha, y in green) after multiplying alpha by red: red = 1.
                        normal[p] = new Color32(255, B(s.Y * 0.5f + 0.5f), B(nz * 0.5f + 0.5f), B(s.X * 0.5f + 0.5f));
                    }
                    normals[i] = Texture($"{look} normal", normal, map.W, map.H, true, map.Strip);
                    textures++;
                }

                if (sameMask) masks[i] = masks[twin];
                else
                {
                    var mask = new Color32[n];
                    for (int p = 0; p < n; p++)
                    {
                        var s = map.Surface[p];
                        mask[p] = new Color32(B(s.Z), B(map.AO[p]), 0, B(s.W));
                    }
                    masks[i] = Texture($"{look} mask", mask, map.W, map.H, true, map.Strip);
                    textures++;
                }
                mats[i] = NewMaterial(look.ToString(), colourTex, normals[i], masks[i], map.Strip);
            }
            byLook = mats;
            Plugin.Verb($"Breech materials built: {mats.Length} looks, {textures} textures, shader '{mats[0]?.shader?.name}', {watch.ElapsedMilliseconds} ms.");
        }

        private static Texture2D Texture(string name, Color32[] data, int w, int h, bool linear, bool strip)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, linear) { name = "AmmoOverhaul breech " + name };
            tex.wrapMode = TextureWrapMode.Repeat;
            if (strip) { try { tex.wrapModeU = TextureWrapMode.Clamp; } catch { } } // a strip does not tile across
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            tex.SetPixels32(new Il2CppStructArray<Color32>(data));
            tex.Apply(true, true);
            tex.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(tex);
            return tex;
        }

        private static Material NewMaterial(string name, Texture2D colour, Texture2D normal, Texture2D mask, bool strip)
        {
            shader ??= Shader.Find("HDRP/Lit");
            Material mat = shader != null ? new Material(shader) : RackAssets.TryFind() ? new Material(RackAssets.Material) : null;
            if (mat == null) throw new InvalidOperationException("no lit shader found");
            mat.name = "AmmoOverhaul breech " + name;
            foreach (var p in new[] { "_BaseColorMap", "_MainTex", "_BaseMap" })
                if (mat.HasProperty(p)) mat.SetTexture(p, colour);
            foreach (var p in new[] { "_BaseColor", "_Color" })
                if (mat.HasProperty(p)) mat.SetColor(p, Color.white);
            if (mat.HasProperty("_NormalMap"))
            {
                mat.SetTexture("_NormalMap", normal);
                if (mat.HasProperty("_NormalScale")) mat.SetFloat("_NormalScale", 1f);
                if (mat.HasProperty("_NormalMapSpace")) mat.SetFloat("_NormalMapSpace", 0f); // tangent space
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            }
            if (mat.HasProperty("_MaskMap"))
            {
                mat.SetTexture("_MaskMap", mask);
                // The mask holds the values themselves: remap ranges 0-1.
                foreach (var (p, v) in new[] { ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_Metallic", 1f), ("_Smoothness", 1f) })
                    if (mat.HasProperty(p)) mat.SetFloat(p, v);
                mat.EnableKeyword("_MASKMAP");
            }
            if (strip)
            {
                // Alpha clip, as HDRP sets it up for an opaque Lit material: clipped in the depth prepass, then
                // drawn where the depth is equal. Should the game's build lack the alpha-test variant, the strip
                // draws in full instead, which is how the magazines' strips are drawn.
                foreach (var (p, v) in new[] { ("_AlphaCutoffEnable", 1f), ("_AlphaCutoff", 0.5f), ("_ZTestGBuffer", 3f) })
                    if (mat.HasProperty(p)) mat.SetFloat(p, v);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 2450;
            }
            mat.enableInstancing = true;
            mat.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(mat);
            return mat;
        }

        private static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
    }

    /// <summary>
    /// Draws the breech models in place of the game's breech box. The game's own renderers under the breech are
    /// switched off (forceRenderingOff), and one object is added under the breech with three parts: the base
    /// (static), the breech (recoils with the barrel) and, on a cannon, the block (rides with the breech and
    /// slides open while the gun is not loaded).
    /// Model frame: the game's breech frame (front face at z = 0, breech back along -z, bore on the z axis).
    /// The game's hit box, obstruction box and loading zone are not changed: they are still the default box.
    /// </summary>
    internal static class BreechModels
    {
        internal const string RootName = "AmmoOverhaul breech";
        private const int Cannon = 0, SmallAuto = 1, LargeAuto = 2;
        private const float OpenSeconds = 0.3f;

        private sealed class Model
        {
            public readonly Mesh[] Meshes = new Mesh[3];           // base, breech, block
            public readonly Material[][] Materials = new Material[3][];
            public float Travel;                                   // metres the breech can recoil
            public Vector3 OpenBy;                                 // metres the block slides to open
        }

        private sealed class Entry
        {
            public CannonBreech Breech;
            public CannonBlueprint Blueprint;
            public string Key;
            public Transform Root, Base, Recoil, Block;
            public Renderer[] Own, Vanilla;
            public Model Model;
            public float Open, NextLook, Depth;
            public Renderer Follow;                                // a game renderer of the cannon whose layers the model copies
            public IntPtr BarrelArray;
            public Transform[] Barrels;
            public float[] RestZ;
            public bool Rides;                                     // the breech object itself moves with a barrel
            public bool Shown = true, SeenOn;                      // SeenOn: the game has had its own breech renderers on
            public float FiredAt = -10f, FiredFrom, Stroke = 1f;   // the recoil stroke: when, from where, time scale
        }

        private static readonly Dictionary<string, Model> models = new();
        private static readonly Dictionary<IntPtr, Entry> entries = new();
        private static readonly Dictionary<IntPtr, LoadState> loadStates = new();   // by cannon behaviour
        private static readonly HashSet<string> logged = new();
        private static readonly List<IntPtr> dead = new();

        // ------------------------------------------------------------------ model

        private static Model ModelFor(string key, int kind, int design, float propellant, float calibre)
        {
            if (models.TryGetValue(key, out var cached) && cached.Meshes[0] != null) return cached;
            var model = new Model();
            Art.PMesh m;
            switch (kind)
            {
                case LargeAuto:
                    m = Art.Autocannon.BuildLarge(propellant);
                    model.Travel = Art.Autocannon.LargeTravel * calibre;
                    break;
                case SmallAuto:
                    m = Art.Autocannon.BuildSmall(propellant);
                    model.Travel = Art.Autocannon.SmallTravel * calibre;
                    break;
                default:
                    var l = Art.Breech.All[design];
                    m = Art.Breech.Build(l, propellant, 0f, 0f, false);
                    // The breech's tubes must never leave their cylinders: short propellant means a short base.
                    float inner = Math.Max(0.3f, Math.Min(2.2f, propellant + Art.Breech.DefaultBlockDepth - Art.Breech.RingLength - Art.Breech.Flange - 0.25f));
                    model.Travel = Math.Max(0.1f, Math.Min(Art.Breech.RecoilTravel, inner - 0.2f)) * calibre * TravelScale;
                    float open = Art.Breech.OpenTravel(l) * calibre;
                    model.OpenBy = l.Horizontal ? new Vector3(open, 0f, 0f) : new Vector3(0f, -open, 0f);
                    break;
            }

            var maps = Art.BreechArt.Maps;
            BreechMaterials.Of(Art.Look.Paint); // makes sure the maps exist
            float perCalibre = calibre / Art.BreechArt.RefCalibre;   // the maps are laid out for the preview's calibre
            int faces = 0, strips = 0;
            for (int g = 0; g < 3; g++)
            {
                var pos = new List<Vector3>();
                var nrm = new List<Vector3>();
                var uv = new List<Vector2>();
                var sub = new SortedDictionary<int, List<int>>();
                for (int t = 0; t < m.T.Count; t++)
                {
                    var tri = m.T[t];
                    if ((int)tri.group != g) continue;
                    var map = maps[(int)tri.look];
                    if (map == null) continue;
                    // Model uv is in calibres. A strip's u runs across it (0-1) and is left alone.
                    float us = map.Strip ? map.UScale : map.UScale * perCalibre, vs = map.VScale * perCalibre;
                    if (!sub.TryGetValue((int)tri.look, out var list)) sub[(int)tri.look] = list = new List<int>();
                    for (int k = 0; k < 3; k++)
                    {
                        var p = m.P[3 * t + k]; var n = m.N[3 * t + k]; var q = m.UV[3 * t + k];
                        list.Add(pos.Count);
                        pos.Add(new Vector3(p.X * calibre, p.Y * calibre, p.Z * calibre));
                        nrm.Add(new Vector3(n.X, n.Y, n.Z));
                        uv.Add(new Vector2(q.X * us, q.Y * vs));
                    }
                    if (tri.strip) strips++; else faces++;
                }
                if (pos.Count == 0) continue;
                var mesh = new Mesh { name = $"AmmoOverhaul breech {key} part {g}" };
                if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(pos.ToArray());
                mesh.SetNormals(nrm.ToArray());
                mesh.SetUVs(0, uv.ToArray());
                mesh.subMeshCount = sub.Count;
                var mats = new Material[sub.Count];
                int s = 0;
                foreach (var kv in sub)
                {
                    mesh.SetTriangles(kv.Value.ToArray(), s);
                    mats[s++] = BreechMaterials.Of((Art.Look)kv.Key);
                }
                mesh.RecalculateBounds();
                try { mesh.RecalculateTangents(); } catch { }
                mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                model.Meshes[g] = mesh;
                model.Materials[g] = mats;
            }
            if (models.Count > 48) models.Clear();
            models[key] = model;
            Plugin.Verb($"Breech mesh {key}: {faces} triangles, {strips} wear strip triangles, recoil travel {model.Travel * 1000f:0} mm.");
            return model;
        }

        // ------------------------------------------------------------------ on the cannon

        /// <summary>Builds (or rebuilds) the model of a breech from its cannon blueprint.</summary>
        internal static void Apply(CannonBreech breech, CannonBlueprint blueprint)
        {
            if (breech == null || blueprint == null) return;
            if (Launchers.Is(breech)) { Remove(breech); return; }

            float calibre = Math.Max(0.005f, blueprint.Caliber / 1000f);
            float depth = 0f;
            try { depth = blueprint.breechSize.z; } catch { }
            // The default breech is 3 calibres plus the propellant long; the models take the same length.
            float propellant = depth > 0.001f ? depth / calibre - Art.Breech.DefaultBlockDepth : 4f;
            propellant = Mathf.Clamp(Mathf.Round(propellant * 20f) / 20f, 1f, 40f);
            int kind = !Autocannons.Is(breech) ? Cannon : blueprint.Caliber > BreechDesigns.LargeAutocannonAboveMm ? LargeAuto : SmallAuto;
            int design = kind == Cannon ? BreechDesigns.IndexOf(blueprint) : 0;
            // An autocannon's breech model is longer than the game's box (the box itself, and so the hit box, is unchanged).
            float modelPropellant = propellant;
            if (kind != Cannon)
                modelPropellant = Mathf.Clamp(Mathf.Round((propellant + BreechDesigns.AutocannonExtraMm(blueprint.Caliber) / Math.Max(1f, blueprint.Caliber)) * 20f) / 20f, 1f, 40f);
            string key = $"{kind}:{design}:{modelPropellant:0.00}:{blueprint.Caliber}";
            var model = ModelFor(key, kind, design, modelPropellant, calibre);

            var host = breech.transform;
            var root = host.Find(RootName);
            if (root == null)
            {
                root = NewPart(RootName, host, false);
                NewPart("base", root, true);
                var recoil = NewPart("recoil", root, true);
                NewPart("block", recoil, true);
            }

            // The game's own breech renderers: switched off, and kept to copy layers from and to follow.
            var vanilla = GameRenderers(breech, root, depth > 0.001f ? depth : (propellant + Art.Breech.DefaultBlockDepth) * calibre, out var follow);
            foreach (var r in vanilla) r.forceRenderingOff = true;

            // Metres whatever the breech object's own scale, relative to the vehicle.
            Vector3 hostScale = host.lossyScale, vehicleScale = Vector3.one;
            try { var vr = breech.VehicleRoot; if (vr != null) vehicleScale = vr.transform.lossyScale; } catch { }
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = new Vector3(Ratio(vehicleScale.x, hostScale.x), Ratio(vehicleScale.y, hostScale.y), Ratio(vehicleScale.z, hostScale.z));

            var e = new Entry
            {
                Breech = breech, Blueprint = blueprint, Key = key, Model = model, Root = root,
                Base = root.Find("base"), Recoil = root.Find("recoil"), Vanilla = vanilla.ToArray(), Depth = depth, Follow = follow,
            };
            e.Block = e.Recoil != null ? e.Recoil.Find("block") : null;
            if (entries.TryGetValue(breech.Pointer, out var old)) { e.Open = old.Open; e.FiredAt = old.FiredAt; e.FiredFrom = old.FiredFrom; e.Stroke = old.Stroke; }

            int layer = vanilla.Count > 0 ? vanilla[0].gameObject.layer : host.gameObject.layer;
            uint mask = 0;
            try { mask = vanilla.Count > 0 ? vanilla[0].renderingLayerMask : RackAssets.Ready ? RackAssets.RenderingLayerMask : 0; } catch { }
            var own = new List<Renderer>();
            var parts = new[] { e.Base, e.Recoil, e.Block };
            for (int g = 0; g < 3; g++)
            {
                var part = parts[g];
                if (part == null) continue;
                part.gameObject.layer = layer;
                var filter = part.GetComponent<MeshFilter>();
                var renderer = part.GetComponent<MeshRenderer>();
                if (filter == null || renderer == null) continue;
                filter.sharedMesh = model.Meshes[g];
                if (model.Meshes[g] != null) renderer.sharedMaterials = new Il2CppReferenceArray<Material>(model.Materials[g]);
                renderer.enabled = model.Meshes[g] != null;
                if (mask != 0) { try { renderer.renderingLayerMask = mask; } catch { } }
                own.Add(renderer);
            }
            e.Own = own.ToArray();
            root.gameObject.layer = layer;
            entries[breech.Pointer] = e;
            Pose(e, 0f, 0f);

            if (logged.Add(key))
            {
                string box = "-";
                try
                {
                    if (vanilla.Count > 0)
                    {
                        var b = vanilla[0].bounds;
                        box = $"centre {host.InverseTransformPoint(b.center)} size {b.size}";
                    }
                }
                catch { }
                Plugin.Verb($"Breech model {key} on '{LauncherData.SafeName(blueprint)}': default box {blueprint.breechSize}, " +
                            $"game renderers {vanilla.Count} (first, in the breech frame: {box}), breech scale {hostScale}, vehicle scale {vehicleScale}, layer {layer}.");
            }
        }

        /// <summary>
        /// The renderers of the game's own breech box. The breech component sits on the cannon's object, so the
        /// renderers under it include the barrel: only those of the breech's model component are taken, and of
        /// those only what lies behind the breech's front face, inside the length of the default box.
        /// </summary>
        private static List<Renderer> GameRenderers(CannonBreech breech, Transform root, float depth, out Renderer follow)
        {
            var found = new List<Renderer>();
            follow = null;
            var host = breech.transform;
            Component holder = null;
            try
            {
                var model = breech.model;
                if (model != null) holder = new Il2CppSystem.Object(model.Pointer).TryCast<Component>();
            }
            catch { }
            var all = (holder != null ? holder : breech).GetComponentsInChildren<Renderer>(true);
            string seen = "";
            foreach (var r in all)
            {
                if (r == null || (root != null && r.transform.IsChildOf(root))) continue;
                Vector3 c = host.InverseTransformPoint(r.bounds.center);
                // The breech box is centred on the bore, half its length behind the front face. A magazine or rack
                // attached to the cannon is also a child of it and also lies back there: never one of those.
                bool isBreech = Math.Abs(c.z + depth / 2f) < 0.2f * depth && Math.Abs(c.x) < 0.1f * depth && Math.Abs(c.y) < 0.25f * depth
                                && !r.name.StartsWith("AmmoOverhaul")
                                && r.GetComponentInParent<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>() == null;
                if (isBreech) found.Add(r);
                // Hover and selection put the cannon's renderers on the highlight layer and back: the model follows one of them.
                if ((follow == null || (follow.name == "Shadow" && r.name != "Shadow")) && !r.name.StartsWith("AmmoOverhaul") && r.GetComponentInParent<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>() == null) follow = r;
                if (seen.Length < 900) seen += $" [{r.name}: centre {c}, size {r.bounds.size}, {(isBreech ? "breech" : "left alone")}]";
            }
            // The game's own breech piece is the best guide: the model stands in for it, so it highlights exactly when that would.
            foreach (var r in found) if (r.name != "Shadow") { follow = r; break; }
            string note = $"{(holder != null ? "model component '" + holder.name + "'" : "no model component")}:{seen}";
            if (rendererNotes.Count < 40 && rendererNotes.Add(note)) Plugin.Verb($"Breech renderers, {note}");
            return found;
        }

        private static readonly HashSet<string> rendererNotes = new();

        private static float Ratio(float vehicle, float host) => Math.Abs(host) > 1e-5f ? Math.Abs(vehicle / host) : 1f;

        private static Transform NewPart(string name, Transform parent, bool drawn)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.layer = parent.gameObject.layer;
            if (drawn)
            {
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
            }
            return go.transform;
        }

        /// <summary>Removes the model from a breech and shows the game's own again.</summary>
        internal static void Remove(CannonBreech breech)
        {
            try
            {
                entries.Remove(breech.Pointer);
                var root = breech.transform.Find(RootName);
                if (root != null) UnityEngine.Object.Destroy(root.gameObject);
            }
            catch { }
        }

        /// <summary>Every model again from its blueprint: after the design of one changed.</summary>
        internal static void RefreshAll()
        {
            foreach (var e in new List<Entry>(entries.Values))
            {
                try { if (e.Breech != null && !e.Breech.WasCollected && e.Blueprint != null) Apply(e.Breech, e.Blueprint); }
                catch (Exception ex) { Plugin.Verb($"Breech model refresh failed: {ex.Message}"); }
            }
        }

        // ------------------------------------------------------------------ animation

        /// <summary>A load task changed state: the block is open while its gun is waiting for a round or being loaded.</summary>
        internal static void OnLoadState(LoadTask task, LoadState state)
        {
            try
            {
                var b = LauncherRuntime.BehaviourOf(task);
                if (b == null) return;
                if (loadStates.Count > 512) loadStates.Clear();
                loadStates[b.Pointer] = state;
            }
            catch { }
        }

        // The recoil stroke (seconds): the breech slams back, and runs out again almost as fast, easing onto its
        // buffer for the last part. Not the game's slow barrel return.
        internal static BepInEx.Configuration.ConfigEntry<float> RecoilTime, ReturnTime, Travel;
        /// <summary>Share of the full recoil travel (2 calibres, less on a short base) the breech actually moves.</summary>
        internal static float TravelScale => Math.Clamp(Travel?.Value ?? 0.75f, 0.1f, 1f);
        internal static float BackSeconds => Math.Max(0.01f, RecoilTime?.Value ?? 0.12f);
        internal static float OutSeconds => Math.Max(0.01f, ReturnTime?.Value ?? 0.3f);

        internal static void Bind(BepInEx.Configuration.ConfigFile cfg)
        {
            RecoilTime = cfg.Bind("Breech recoil", "Recoil time (s)", 0.12f, "");
            ReturnTime = cfg.Bind("Breech recoil", "Return time (s)", 0.3f, "");
            Travel = cfg.Bind("Breech recoil", "Travel (share of full)", 0.75f, "");
        }

        /// <summary>Fraction of the travel the breech is back, <paramref name="t"/> seconds after firing.</summary>
        internal static float Stroke(float t, float from)
        {
            if (t < 0f) return from;
            if (t < BackSeconds) { float x = t / BackSeconds; return from + (1f - from) * (1f - (1f - x) * (1f - x)); }
            t -= BackSeconds;
            if (t < OutSeconds) { float x = t / OutSeconds; return 1f - x * x * (3f - 2f * x); }
            return 0f;
        }

        /// <summary>A gun fired: its breech model recoils.</summary>
        internal static void Fired(CannonBehaviour b)
        {
            if (b == null || entries.Count == 0) return;
            float stroke = 1f;
            try { float rpm = AutocannonFeed.RpmOf(b); if (rpm > 0f) stroke = Math.Min(1f, 0.8f * 60f / rpm / (BackSeconds + OutSeconds)); } catch { }
            foreach (var e in entries.Values)
            {
                CannonBehaviour own = null;
                try { own = e.Breech.behaviour; } catch { }
                if (own == null || own.Pointer != b.Pointer) continue;
                e.FiredFrom = Current(e);           // a shot before the last one ran out starts from where it is
                e.FiredAt = Time.time;
                e.Stroke = stroke;
            }
        }

        /// <summary>
        /// The gun's recoiling barrels take the breech's stroke and distance in place of the game's slow recoil. The
        /// game sets them (restZ - distance) from a coroutine every frame while its own recoil runs; this runs after
        /// it (LateUpdate) and every frame, so the game's longer recoil never shows.
        /// </summary>
        private static void DriveBarrels(Entry e, float recoil)
        {
            if (e.Barrels == null) return;
            float own = Math.Abs(e.Root.lossyScale.z);
            for (int i = 0; i < e.Barrels.Length; i++)
            {
                var t = e.Barrels[i];
                if (t == null) continue;
                float scale = 1f;
                var parent = t.parent;
                if (parent != null && Math.Abs(parent.lossyScale.z) > 1e-5f) scale = own / Math.Abs(parent.lossyScale.z);
                var p = t.localPosition;
                float z = e.RestZ[i] - recoil * scale;
                if (Math.Abs(p.z - z) > 1e-6f) { p.z = z; t.localPosition = p; }
            }
        }

        private static float Current(Entry e) => Stroke((Time.time - e.FiredAt) / Math.Max(0.05f, e.Stroke), e.FiredFrom);

        private static void Pose(Entry e, float recoil, float ride)
        {
            recoil = Mathf.Clamp(recoil, 0f, e.Model.Travel);
            // Normally the breech object stands still and the model's breech goes back. If the breech object itself
            // rides a recoiling barrel (by ride metres), the base is held still against it.
            if (e.Recoil != null) e.Recoil.localPosition = new Vector3(0f, 0f, ride - recoil);
            if (e.Base != null) e.Base.localPosition = new Vector3(0f, 0f, ride);
            if (e.Block != null) e.Block.localPosition = e.Model.OpenBy * e.Open;
        }

        /// <summary>How far the gun's barrel is back from rest, in the model's metres.</summary>
        private static float RecoilOf(Entry e)
        {
            CannonBehaviour b = null;
            try { b = e.Breech.behaviour; } catch { }
            if (b == null) return 0f;
            // barrels is an array of RecoiledBarrel { Transform transform; float restZ; } (16 bytes each).
            var barrels = b.barrels;
            if (barrels == null) return 0f;
            IntPtr array = barrels.Pointer;
            if (array != e.BarrelArray || e.Barrels == null)
            {
                e.BarrelArray = array;
                long count = Marshal.ReadInt64(array, 0x18);
                if (count < 0 || count > 64) count = 0;
                e.Barrels = new Transform[count];
                e.RestZ = new float[count];
                e.Rides = false;
                for (int i = 0; i < count; i++)
                {
                    IntPtr t = Marshal.ReadIntPtr(array, 0x20 + i * 16);
                    if (t == IntPtr.Zero) continue;
                    e.Barrels[i] = new Transform(t);
                    e.RestZ[i] = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(array, 0x20 + i * 16 + 8));
                    try { if (e.Breech.transform.IsChildOf(e.Barrels[i])) e.Rides = true; } catch { }
                }
            }
            float best = 0f;
            float own = Math.Abs(e.Root.lossyScale.z);
            for (int i = 0; i < e.Barrels.Length; i++)
            {
                var t = e.Barrels[i];
                if (t == null) continue;
                float scale = 1f;
                var parent = t.parent;
                if (parent != null && own > 1e-5f) scale = Math.Abs(parent.lossyScale.z) / own;
                best = Math.Max(best, Math.Abs(e.RestZ[i] - t.localPosition.z) * scale);
            }
            return best;
        }

        /// <summary>Every frame: recoil, the block, and the game's renderers kept off.</summary>
        private static string SafeName(CannonBreech b) { try { return b.GetComponentInParent<Sprocket.Vehicles.Cannons.Cannon>()?.name ?? b.name; } catch { return "?"; } }

        internal static void Tick()
        {
            if (entries.Count == 0) return;
            float now = Time.unscaledTime, dt = Time.deltaTime;
            dead.Clear();
            foreach (var kv in entries)
            {
                var e = kv.Value;
                try
                {
                    if (e.Breech == null || e.Breech.WasCollected || e.Root == null) { dead.Add(kv.Key); continue; }

                    if (now >= e.NextLook)
                    {
                        e.NextLook = now + 0.5f;
                        // The game may load or swap its breech model after the build: keep whatever is there off,
                        // and show the model only while the game would show its own.
                        var list = GameRenderers(e.Breech, e.Root, e.Depth, out e.Follow);
                        foreach (var r in list) if (!r.forceRenderingOff) r.forceRenderingOff = true;
                        e.Vanilla = list.ToArray();
                    }
                    // No game renderers found (the battle copy of the gun may keep its breech model elsewhere) is not the game
                    // hiding its breech: the model stays.
                    bool on = e.Vanilla == null || e.Vanilla.Length == 0;
                    if (!on) foreach (var r in e.Vanilla)
                        if (r != null && r.enabled && r.gameObject.activeInHierarchy) { on = true; break; }
                    if (on) e.SeenOn = true;
                    bool shown = on || !e.SeenOn;   // hidden only once the game is seen to turn its own off
                    if (shown != e.Shown)
                    {
                        e.Shown = shown;
                        string why = "";
                        try { foreach (var r in e.Vanilla) if (r != null) why += $" [{r.name}: enabled {r.enabled}, active {r.gameObject.activeInHierarchy}]"; } catch { }
                        Plugin.Logger.LogInfo($"Breech model on '{SafeName(e.Breech)}' {(shown ? "shown" : "hidden: the game turned its own breech off")};{why}");
                        foreach (var r in e.Own) if (r != null) r.forceRenderingOff = !shown;
                    }

                    if (e.Follow != null)
                    {
                        int layer = e.Follow.gameObject.layer;
                        uint mask = e.Follow.renderingLayerMask;
                        foreach (var r in e.Own)
                        {
                            if (r == null) continue;
                            if (r.gameObject.layer != layer) r.gameObject.layer = layer;
                            if (r.renderingLayerMask != mask) r.renderingLayerMask = mask;
                        }
                    }
                    RecoilOf(e);                       // refreshes the gun's barrel list
                    float recoil = Current(e) * e.Model.Travel;
                    DriveBarrels(e, recoil);
                    float ride = e.Rides ? recoil : 0f; // the breech object rides the barrel: the base is held against it
                    if (e.Block != null)
                    {
                        float target = 0f;
                        try
                        {
                            var b = e.Breech.behaviour;
                            if (b != null && loadStates.TryGetValue(b.Pointer, out var state))
                                target = state == LoadState.Loading || state == LoadState.Unloaded ? 1f : 0f;
                        }
                        catch { }
                        // The block opens as the gun runs back out, not while it is still going back.
                        if (target < e.Open || recoil < 0.35f * e.Model.Travel)
                            e.Open = Mathf.MoveTowards(e.Open, target, dt / OpenSeconds);
                    }
                    Pose(e, recoil, ride);
                }
                catch (Exception ex)
                {
                    dead.Add(kv.Key);
                    Plugin.Logger.LogWarning($"Breech model update failed, model dropped: {ex}");
                    // Never leave the gun without a breech: the game's own comes back.
                    try { foreach (var r in e.Vanilla) if (r != null) r.forceRenderingOff = false; } catch { }
                    try { foreach (var r in e.Own) if (r != null) r.forceRenderingOff = true; } catch { }
                }
            }
            foreach (var k in dead) entries.Remove(k);
        }
    }

    /// <summary>After the game sizes its breech for a cannon build, the model takes its place.</summary>
    [HarmonyPatch(typeof(CannonBreech), nameof(CannonBreech.OnCannonBuild))]
    internal static class BreechModelPatch
    {
        private static void Postfix(CannonBreech __instance, CannonBlueprint blueprint)
        {
            try { BreechModels.Apply(__instance, blueprint); }
            catch (Exception e) { Plugin.Logger.LogError($"Breech model failed: {e}"); }
        }
    }

    /// <summary>The Breech row of the cannon editor (cannons only: launchers have no breech, autocannons do not choose).</summary>
    internal static class BreechUi
    {
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<string> options;
        private static UnityEngine.Events.UnityAction<int> onSelect;
        private static CannonEditor editor;

        internal static bool Applies(CannonEditor e)
        {
            try
            {
                var c = e?.Component;
                return c != null && c.Blueprint != null && !Launchers.Is(c) && !Autocannons.Is(c);
            }
            catch { return false; }
        }

        internal static void Draw(CannonEditor e, DynamicGUILayout gui)
        {
            editor = e;
            options ??= GuiUtil.Options(BreechDesigns.Labels);
            onSelect ??= DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(Select));
            gui.Dropdown("Breech", options, BreechDesigns.IndexOf(e.Component.Blueprint), onSelect, "");
        }

        private static void Select(int index)
        {
            try
            {
                var cannon = editor != null && !editor.WasCollected ? editor.Component : null;
                var blueprint = cannon?.Blueprint;
                if (blueprint == null || index == BreechDesigns.IndexOf(blueprint)) return;
                BreechDesigns.Set(blueprint, index);
                try { blueprint.MarkModified(); } catch { }
                var breech = cannon.GetComponentInChildren<CannonBreech>(true);
                if (breech != null) BreechModels.Apply(breech, blueprint);
                BreechModels.RefreshAll();
                Plugin.Verb($"Cannon editor: breech of '{LauncherData.SafeName(blueprint)}' set to {BreechDesigns.Labels[Math.Clamp(index, 0, BreechDesigns.Labels.Length - 1)]}.");
                try { editor.RequestRedraw(); } catch { }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Breech design change failed: {e.Message}"); }
        }
    }
}
