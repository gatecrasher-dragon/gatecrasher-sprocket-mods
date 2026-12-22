using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Sprocket.Validation;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Radios;
using UnityEngine;
using UnityEngine.Rendering;
using Stereo = ModuleOverhaul.Models.StereoModel;
using Bake = ModuleOverhaul.Models.Bake;

namespace ModuleOverhaul
{
    /// <summary>
    /// The rangefinders' looks. The laser rangefinder is the same, with a fixed-size model and its one vanilla box.
    /// The stereoscopic rangefinder's look. The part sits on the vanilla radio component, whose placeholder renderers are
    /// hidden; a child object carries the StereoModel mesh instead. The part's x scale sets the baseline (the distance
    /// between the two heads): the child undoes the part's scale, so the heads keep their size and only the pipe
    /// stretches. One material: a copy of the exterior material of the structure the part sits on (the part's own when it
    /// sits on none), with its paint matrix moved to this mesh and the model's baked maps (BakedLook) in place of the
    /// vanilla ones, so colour, camo and condition carry on from the structure and wear the housing as on a vanilla part;
    /// the inside and the glass are unpainted in the maps.
    /// The required-space boxes follow the shape: one per head and one for the pipe, so armour may pass through and
    /// other modules may not, while the space beside the pipe stays free.
    /// </summary>
    internal static class RangefinderLook
    {
        private const float RadioX = 0.317f;          // the radio component's box length, scaled by the part's x scale
        private const float RadioY = 0.178f;          // its box height, scaled by the part's y scale: the tube diameter
        internal const float MinDiameter = 0.12f, MaxDiameter = 0.40f;
        private const float RefreshSeconds = 1f;      // materials are copied again this often (paint changes in the designer)

        private sealed class Entry
        {
            public Radio Radio;
            public IVehicleBoxCollider[] Boxes;
            public GameObject Look;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public Material Outer;
            public float Baseline = -1f, K = 1f, NextRefresh;
            public Vector3 PartScale;
            public bool Laser;
            public string Source = "";
            public BakedLook.Baked Baked;
        }

        private static readonly Dictionary<IntPtr, Entry> entries = new();
        private const int BakeSize = 1024;

        internal static void Track(Radio radio, IVehicleBoxCollider[] boxes, bool laser = false)
        {
            if (radio == null) return;
            if (entries.TryGetValue(radio.Pointer, out var old) && old.Look != null) UnityEngine.Object.Destroy(old.Look);
            entries[radio.Pointer] = new Entry { Radio = radio, Boxes = boxes, Laser = laser };
        }

        /// <summary>Game load: starts both models' bakes.</summary>
        internal static void Prewarm()
        {
            BakedLook.Get("laser rangefinder", Models.LaserModel.Build, Bake.Rangefinder, BakeSize);
            BakedLook.Get("stereo rangefinder", () => Stereo.Build(Stereo.DefaultBaseline), Bake.Rangefinder, BakeSize);
        }

        /// <summary>Battle: keep the rangefinders' renderers out of the static merge, so they can stay hidden.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var radios = vehicle.GetComponentsInChildren<Radio>(true);
            if (radios == null) return;
            foreach (var r in radios)
                if ((Parts.Of(r)?.Rf ?? RangefinderType.None) != RangefinderType.None)
                    try { r.model?.TryCast<VehicleObjectModel>()?.MarkDynamic(); } catch { }
        }

        internal static void Tick()
        {
            if (entries.Count == 0) return;
            List<IntPtr> drop = null;
            foreach (var kv in entries)
            {
                var e = kv.Value;
                if (e.Radio == null || !e.Radio)
                {
                    (drop ??= new()).Add(kv.Key);
                    if (e.Look != null) UnityEngine.Object.Destroy(e.Look);
                    continue;
                }
                try { Update(e); }
                catch (Exception ex)
                {
                    (drop ??= new()).Add(kv.Key);
                    Plugin.Logger.LogError($"Stereoscopic rangefinder look failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            var tr = e.Radio.transform;
            var ls = tr.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-5f || Mathf.Abs(ls.y) < 1e-5f || Mathf.Abs(ls.z) < 1e-5f) return;
            // The maps are baked once (the stereo at its default baseline: the pipe's map stretches with it).
            var baked = e.Laser ? BakedLook.Get("laser rangefinder", Models.LaserModel.Build, Bake.Rangefinder, BakeSize)
                                : BakedLook.Get("stereo rangefinder", () => Stereo.Build(Stereo.DefaultBaseline), Bake.Rangefinder, BakeSize);
            if (baked == null) { if (!BakedLook.Failed(e.Laser ? "laser rangefinder" : "stereo rangefinder")) Hide(e); return; }   // still baking: hidden
            if (e.Look == null) Create(e);
            BakedLook.PlaceLook(e.Look.transform, e.Radio); // world scale 1 (the model is in metres), turned and mirrored as the game's own model
            float k = e.Laser ? 1f : Diameter(e.Radio) / (2f * Stereo.R);   // the stereo scales evenly with its diameter
            if (!e.Laser) e.Look.transform.localScale *= k;
            BakedLook.SyncHighlight(e.Renderer, e.Radio);
            e.Baked = baked;

            if (e.Laser)
            {
                if (e.Baseline < 0f)
                {
                    Rebuild(e, Models.LaserModel.Build());
                    e.Baseline = 0f;
                    Plugin.Verb($"Laser rangefinder: model built (part scale {ls.x:0.###}, {ls.y:0.###}, {ls.z:0.###}), {e.Mesh.vertexCount} vertices.");
                }
            }
            else if (Mathf.Abs(Baseline(e.Radio) - e.Baseline) > 0.0005f || Mathf.Abs(k - e.K) > 0.0005f || (PartScale(e.Radio) - e.PartScale).sqrMagnitude > 1e-8f)
            {
                float b = Baseline(e.Radio);
                Rebuild(e, Stereo.Build(b / k));   // in model units: the look's scale k brings it to b
                SetBoxes(e, b, k, PartScale(e.Radio));   // the boxes are in the part's scaled units
                e.Baseline = b; e.K = k; e.PartScale = PartScale(e.Radio);
                Plugin.Verb($"Stereoscopic rangefinder: baseline {b:0.000} m, diameter {2f * Stereo.R * k:0.000} m (part scale {PartScaleX(e.Radio):0.###}), {e.Mesh.vertexCount} vertices.");
            }

            Hide(e);
            if (Time.unscaledTime >= e.NextRefresh)
            {
                e.NextRefresh = Time.unscaledTime + RefreshSeconds;
                Materials(e);
            }
        }

        /// <summary>The part's x scale as the designer sets it: on the part's own scale, not the transform (which stays at 1).</summary>
        private static float PartScaleX(Radio r) => PartScale(r).x;

        private static float PartScaleY(Radio r) => PartScale(r).y;

        private static Vector3 PartScale(Radio r)
        {
            Vector3 s;
            try { s = r.VehicleTransform != null ? r.VehicleTransform.Scale : r.transform.lossyScale; } catch { s = r.transform.lossyScale; }
            return new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        /// <summary>The tube diameter the part's height sets.</summary>
        internal static float Diameter(Radio r) => Mathf.Clamp(RadioY * PartScaleY(r), MinDiameter, MaxDiameter);

        /// <summary>The baseline the part's width sets (its limits scale with the diameter, as the whole model does).</summary>
        internal static float Baseline(Radio r)
        {
            float k = Diameter(r) / (2f * Stereo.R);
            return k * Mathf.Clamp(RadioX * PartScaleX(r) / k, Stereo.MinBaseline, Stereo.MaxBaseline);
        }

        private static VehicleRendererGroup Group(Radio r) =>
            r.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();

        private static Renderer FirstRenderer(Radio r)
        {
            var grp = Group(r);
            if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) return lod.renderer;
            return null;
        }

        private static void Create(Entry e)
        {
            var src = FirstRenderer(e.Radio);
            var go = new GameObject(e.Laser ? "Laser rangefinder" : "Stereoscopic rangefinder");
            go.layer = src != null ? src.gameObject.layer : e.Radio.gameObject.layer;
            go.transform.SetParent(e.Radio.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var filter = go.AddComponent<MeshFilter>();
            e.Renderer = go.AddComponent<MeshRenderer>();
            e.Renderer.shadowCastingMode = ShadowCastingMode.On;
            if (src != null) e.Renderer.renderingLayerMask = src.renderingLayerMask;
            e.Mesh = new Mesh { name = "Stereoscopic rangefinder", indexFormat = IndexFormat.UInt32 };
            filter.sharedMesh = e.Mesh;
            e.Look = go;
        }

        private static void Rebuild(Entry e, Stereo.Mesh m)
        {
            if (m.P.Count != e.Baked.Maps.UV.Length)
                Plugin.Logger.LogWarning($"Rangefinder model has {m.P.Count} vertices, its baked atlas {e.Baked.Maps.UV.Length}: the maps will not fit.");
            BakedLook.Fill(e.Mesh, m, e.Baked.Maps.UV);
            e.NextRefresh = 0f;
        }

        /// <summary>The required-space boxes, in the part's own (scaled) frame: each head, and the pipe between them.</summary>
        private static void SetBoxes(Entry e, float b, float k, Vector3 ls)
        {
            if (e.Boxes == null || e.Boxes.Length < 3) return;
            b /= k;   // measured in model units, then the scale divides by ls / k
            float ax = Mathf.Abs(ls.x) / k, ay = Mathf.Abs(ls.y) / k, az = Mathf.Abs(ls.z) / k;
            float head = Stereo.HeadLength + Stereo.Extension(b);
            float zMin = -Stereo.R, zMax = Stereo.R + Stereo.HoodReach, ySize = 2f * Stereo.R;
            float cx = b * 0.5f - head * 0.5f;
            var headSize = new Vector3(head / ax, ySize / ay, (zMax - zMin) / az);
            float zc = (zMin + zMax) * 0.5f / az;
            e.Boxes[0].Set(headSize, new Vector3(-cx / ax, Stereo.R / ay, zc));
            e.Boxes[1].Set(headSize, new Vector3(cx / ax, Stereo.R / ay, zc));
            float pipe = Mathf.Max(0.01f, b - 2f * head), d = 2f * Stereo.CollarRadius;
            e.Boxes[2].Set(new Vector3(pipe / ax, d / ay, d / az), new Vector3(0f, Stereo.R / ay, 0f));
        }

        private static void Hide(Entry e)
        {
            var grp = Group(e.Radio);
            if (grp == null) return;
            if (grp.lods != null) foreach (var lod in grp.lods) lod?.SetVisibleRequest(false);
            grp.shadow?.SetVisibleRequest(false);
        }

        // ---- materials ----

        private static void Materials(Entry e)
        {

            // The structure the part sits on, else the part's own painted material.
            Material src = null;
            Transform space = null;
            string name = "own";
            try
            {
                var parent = e.Radio.VehicleTransform?.Parent?.VehicleObject;
                var comps = parent?.behaviours;
                if (comps != null)
                    foreach (var c in comps)
                    {
                        var p = c?.TryCast<PlateStructure>();
                        if (p == null) continue;
                        src = p.exteriorMaterial?.Material;
                        space = p.highDetailRenderer?.renderer?.transform;
                        name = "structure";
                        break;
                    }
            }
            catch { src = null; }
            if (src == null || space == null)
            {
                var own = FirstRenderer(e.Radio);
                src = own != null ? own.sharedMaterial : null;
                space = own != null ? own.transform : null;
                name = "own";
            }

            if (src != null)
            {
                // The baked maps on a copy of the vehicle material: paint, camo and condition as on a vanilla part.
                var copy = BakedLook.Painted(src, e.Baked, e.Laser ? "MO laser rangefinder" : "MO stereo rangefinder")
                           ?? new Material(src) { name = "MO rangefinder (vanilla maps)", hideFlags = HideFlags.DontSave };
                if (space != null && src.HasProperty("_PaintCoordMatrix"))
                    copy.SetMatrix("_PaintCoordMatrix", src.GetMatrix("_PaintCoordMatrix") * space.worldToLocalMatrix * e.Look.transform.localToWorldMatrix);
                if (e.Outer != null) UnityEngine.Object.Destroy(e.Outer);
                e.Outer = copy;
            }
            var outer = e.Outer ?? BakedLook.Unpainted(e.Laser ? "laser rangefinder" : "stereo rangefinder", e.Baked);
            if (outer != null) e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { outer });
            if (name != e.Source)
            {
                e.Source = name;
                Plugin.Verb($"Rangefinder: paint from the {name} material ({src?.name ?? "none"}, shader {src?.shader?.name ?? "none"}); baked maps {(e.Outer != null && e.Outer.name.StartsWith("MO ") && !e.Outer.name.Contains("vanilla") ? "on" : "not on")}.");
            }
        }

    }
}

namespace ModuleOverhaul
{
    /// <summary>
    /// Rangefinders need a clear view ahead, checked like the driver's vision port (Viewport.CheckViewportClear): a ray
    /// through the vehicle's colliders, required-space colliders only, installed parts only, unlimited range. The ray runs
    /// along the rangefinder's own forward and starts at the glass, skipping the part's own space boxes. The stereoscopic
    /// rangefinder casts one ray from each optic (they move apart with the baseline), the laser one from between its
    /// lenses. A blocked ray makes the design invalid.
    /// </summary>
    [HarmonyPatch(typeof(AllComponentsUnobstructedCriterion), nameof(AllComponentsUnobstructedCriterion.Validate))]
    internal static class RangefinderClearPatch
    {
        private const int RequiredSpace = 8, InstalledPartsOnly = 1;

        private static void Postfix(AllComponentsUnobstructedCriterion __instance, IValidationIssueCollection collection)
        {
            try
            {
                if (collection == null) return;
                var items = __instance.register?.Items;
                int count = items == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
                for (int i = 0; i < count; i++)
                {
                    var comps = items[i]?.behaviours;
                    if (comps == null) continue;
                    foreach (var c in comps)
                    {
                        var r = c?.TryCast<Radio>();
                        if (r == null) continue;
                        var type = Parts.Of(r)?.Rf ?? RangefinderType.None;
                        if (type == RangefinderType.None) continue;
                        foreach (var (name, local) in Optics(r, type))
                            if (Blocked(r, local, out string what))
                            {
                                collection.Add(new ValidationIssue(name + " obstructed"));
                                Plugin.Verb($"{name}: view blocked by {what}.");
                            }
                    }
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Rangefinder view check failed: {e.Message}"); }
        }

        /// <summary>Each ray's start in the model frame (metres): at the glass.</summary>
        private static IEnumerable<(string, Vector3)> Optics(Radio r, RangefinderType type)
        {
            const float ahead = 0.008f; // just clear of the domed glass
            if (type == RangefinderType.Laser)
            {
                yield return ("Laser rangefinder", new Vector3(0f, Models.LaserModel.SlotY, Models.LaserModel.GlassZ + ahead));
                yield break;
            }
            float k = RangefinderLook.Diameter(r) / (2f * Models.StereoModel.R);
            float b = RangefinderLook.Baseline(r) / k;
            float x = k * (b * 0.5f - Models.StereoModel.HeadLength * 0.5f + Models.StereoModel.WindowShift);
            float z = k * Models.StereoModel.LensFace + ahead;
            yield return ("Stereoscopic rangefinder left optic", new Vector3(-x, k * Models.StereoModel.R, z));
            yield return ("Stereoscopic rangefinder right optic", new Vector3(x, k * Models.StereoModel.R, z));
        }

        private static bool Blocked(Radio r, Vector3 model, out string what)
        {
            what = "";
            var tr = r.transform;
            var ls = tr.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-5f || Mathf.Abs(ls.y) < 1e-5f || Mathf.Abs(ls.z) < 1e-5f) return false;
            var colliders = r.Vehicle?.Colliders;
            if (colliders == null) return false;
            Vector3 origin = tr.TransformPoint(new Vector3(model.x / ls.x, model.y / ls.y, model.z / ls.z));
            Vector3 dir = tr.forward;
            for (int step = 0; step < 64; step++)
            {
                if (!colliders.Raycast(origin, dir, out PartCastHit hit, float.PositiveInfinity, 0x7FFFFFFF, (ColliderType)RequiredSpace, (VehicleRaycastOptions)InstalledPartsOnly))
                    return false;
                float dist = hit != null ? hit.Distance : 0f;
                var owner = hit?.Collider?.Owner;
                if (owner != null && owner.Pointer == r.Pointer)
                {
                    origin += dir * (Mathf.Max(dist, 0f) + 0.002f); // its own box: look on past it
                    continue;
                }
                what = owner != null ? $"{owner.name} at {dist:0.00} m" : $"a collider at {dist:0.00} m";
                return true;
            }
            return false;
        }
    }
}
