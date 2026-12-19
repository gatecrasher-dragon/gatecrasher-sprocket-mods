using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Radios;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using Bat = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul
{
    /// <summary>
    /// The look of the fixed-size mod parts that have a model: the batteries (one battery, a pair, a stack) and the
    /// Mechanical and Electronic FCS. The part sits on the vanilla radio component; its placeholder renderers are hidden once the
    /// model's maps are baked (BakedLook), and a child object carries the model with one baked, unpainted material.
    /// </summary>
    internal static class ModelLook
    {
        private sealed class Entry
        {
            public Radio Radio;
            public string Key;
            public Func<Models.StereoModel.Mesh> Build;
            public Bake.Finish[] Finishes;
            public GameObject Look;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public bool Built;
        }

        private const int Size = 1024;
        private static readonly Dictionary<IntPtr, Entry> entries = new();

        /// <summary>Whether a part has a model here.</summary>
        internal static bool Has(Parts.Def def) => def != null && (def.Kind == ModuleKind.Battery || def.Fcs == FcsType.Mechanical || def.Fcs == FcsType.Electronic);

        internal static void Track(Radio radio, Parts.Def def)
        {
            if (radio == null || !Has(def)) return;
            if (entries.TryGetValue(radio.Pointer, out var old) && old.Look != null) UnityEngine.Object.Destroy(old.Look);
            var e = new Entry { Radio = radio };
            if (def.Kind == ModuleKind.Battery)
            {
                var v = def.Bat;
                e.Key = "battery " + v; e.Build = () => Bat.Build(v); e.Finishes = Bake.Battery;
            }
            else if (def.Fcs == FcsType.Electronic)
            {
                e.Key = "electronic FCS"; e.Build = Models.FcsModel.Build; e.Finishes = Bake.FcsElectronic;
            }
            else
            {
                e.Key = "mechanical FCS"; e.Build = Models.FcsModel.BuildMechanical; e.Finishes = Bake.FcsMechanical;
            }
            entries[radio.Pointer] = e;
        }

        /// <summary>Game load: starts every model's bake, so a part shows its model as soon as it is placed.</summary>
        internal static void Prewarm()
        {
            foreach (var d in Parts.All)
            {
                if (!Has(d)) continue;
                if (d.Kind == ModuleKind.Battery) { var v = d.Bat; BakedLook.Get("battery " + v, () => Bat.Build(v), Bake.Battery, Size); }
                else if (d.Fcs == FcsType.Electronic) BakedLook.Get("electronic FCS", Models.FcsModel.Build, Bake.FcsElectronic, Size);
                else BakedLook.Get("mechanical FCS", Models.FcsModel.BuildMechanical, Bake.FcsMechanical, Size);
            }
        }

        /// <summary>Battle: keep these parts' renderers out of the static merge, so they can stay hidden.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var radios = vehicle.GetComponentsInChildren<Radio>(true);
            if (radios == null) return;
            foreach (var r in radios)
                if (Has(Parts.Of(r)) || EraTileLook.Has(Parts.Of(r)))   // ERA too: kept out of the battle's baked vehicle mesh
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
                    Plugin.Logger.LogError($"Model look ({e.Key}) failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            var baked = BakedLook.Get(e.Key, e.Build, e.Finishes, Size);
            if (baked == null) { if (!BakedLook.Failed(e.Key)) Hide(e); return; }   // still baking: hidden (the radio placeholder is not shown)
            var tr = e.Radio.transform;
            var ls = tr.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-5f || Mathf.Abs(ls.y) < 1e-5f || Mathf.Abs(ls.z) < 1e-5f) return;
            if (e.Look == null) Create(e);
            BakedLook.PlaceLook(e.Look.transform, e.Radio); // world scale 1 (the model is in metres), turned and mirrored as the game's own model
            BakedLook.SyncHighlight(e.Renderer, e.Radio);
            if (!e.Built)
            {
                BakedLook.Fill(e.Mesh, e.Build(), baked.Maps.UV);
                var mat = BakedLook.Unpainted(e.Key, baked);
                if (mat != null) e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { mat });
                e.Built = true;
                Plugin.Verb($"{e.Key}: model built, {e.Mesh.vertexCount} vertices.");
            }
            Hide(e);
        }

        private static VehicleRendererGroup Group(Radio r) =>
            r.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();

        private static void Create(Entry e)
        {
            Renderer src = null;
            var grp = Group(e.Radio);
            if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
            var go = new GameObject(e.Key);
            go.layer = src != null ? src.gameObject.layer : e.Radio.gameObject.layer;
            go.transform.SetParent(e.Radio.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var filter = go.AddComponent<MeshFilter>();
            e.Renderer = go.AddComponent<MeshRenderer>();
            e.Renderer.shadowCastingMode = ShadowCastingMode.On;
            if (src != null) e.Renderer.renderingLayerMask = src.renderingLayerMask;
            e.Mesh = new Mesh { name = e.Key, indexFormat = IndexFormat.UInt32 };
            filter.sharedMesh = e.Mesh;
            e.Look = go;
        }

        private static void Hide(Entry e)
        {
            var grp = Group(e.Radio);
            if (grp == null) return;
            if (grp.lods != null) foreach (var lod in grp.lods) lod?.SetVisibleRequest(false);
            grp.shadow?.SetVisibleRequest(false);
        }
    }
}
