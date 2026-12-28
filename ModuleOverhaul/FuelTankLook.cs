using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.FuelTanks;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;

namespace ModuleOverhaul
{
    /// <summary>
    /// The look of the vanilla box fuel tank: our own model (Models.FuelTankModel) in place of the game's. The game's
    /// model stays as the hidden placeholder that says where the tank is and how big; ours is rebuilt at that size
    /// whenever it changes, so its bevels and filler cap keep their size. Barrel tanks keep the vanilla model.
    /// </summary>
    internal static class FuelTankLook
    {
        private sealed class Entry
        {
            public FuelTank Tank;
            public GameObject Look;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public Vector3 Size;
            public bool Material, Wedge;
        }

        private const string Key = "fuel tank box", WedgeKey = "fuel tank wedge";
        private const int MapSize = 2048;   // the weld beads along the edges need the texels
        private const int ShapeOffset = 0x100;   // FuelTank.Shape: 0 box, 1 barrel
        private static readonly Dictionary<IntPtr, Entry> entries = new();

        internal static void Prewarm()
        {
            BakedLook.Get(Key, Models.FuelTankModel.Build, Bake.FuelTank, MapSize);
            BakedLook.Get(WedgeKey, Models.FuelTankModel.BuildWedge, Bake.FuelTank, MapSize);
        }

        internal static void Track(FuelTank tank)
        {
            if (tank == null) return;
            if (entries.TryGetValue(tank.Pointer, out var old) && old.Look != null) UnityEngine.Object.Destroy(old.Look);
            entries[tank.Pointer] = new Entry { Tank = tank };
        }

        /// <summary>Battle: keep the tanks' renderers out of the static merge, so the vanilla model can stay hidden.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var tanks = vehicle.GetComponentsInChildren<FuelTank>(true);
            if (tanks == null) return;
            foreach (var t in tanks)
            {
                if (!IsBox(t)) continue;
                try { t.model?.TryCast<VehicleObjectModel>()?.MarkDynamic(); } catch { }
                if (!entries.ContainsKey(t.Pointer)) Track(t);
            }
        }

        private static bool IsBox(FuelTank t)
        {
            try { return Raw.I(t.Pointer, ShapeOffset) == 0; } catch { return false; }
        }

        private static VehicleRendererGroup Group(FuelTank t) =>
            t.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();

        internal static void Tick()
        {
            if (entries.Count == 0) return;
            List<IntPtr> drop = null;
            foreach (var kv in entries)
            {
                var e = kv.Value;
                if (e.Tank == null || !e.Tank)
                {
                    (drop ??= new()).Add(kv.Key);
                    if (e.Look != null) UnityEngine.Object.Destroy(e.Look);
                    continue;
                }
                try { Update(e); }
                catch (Exception ex)
                {
                    (drop ??= new()).Add(kv.Key);
                    if (e.Look != null) UnityEngine.Object.Destroy(e.Look);
                    Plugin.Logger.LogError($"Fuel tank look failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            if (!IsBox(e.Tank)) { if (e.Look != null) { UnityEngine.Object.Destroy(e.Look); e.Look = null; } return; }
            bool wedge = FuelShape.IsWedge(e.Tank);
            string key = wedge ? WedgeKey : Key;
            var baked = wedge ? BakedLook.Get(WedgeKey, Models.FuelTankModel.BuildWedge, Bake.FuelTank, MapSize)
                              : BakedLook.Get(Key, Models.FuelTankModel.Build, Bake.FuelTank, MapSize);
            if (baked == null) return;   // still baking (or failed): the vanilla model stays
            var grp = Group(e.Tank);
            Renderer src = null;
            if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
            if (src == null) return;

            // Where and how big the game draws the tank: its model's bounds under its transform.
            var t = src.transform;
            Bounds b;
            var mf = src.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) b = mf.sharedMesh.bounds; else b = src.localBounds;
            var ls = t.lossyScale;
            var size = new Vector3(Mathf.Abs(b.size.x * ls.x), Mathf.Abs(b.size.y * ls.y), Mathf.Abs(b.size.z * ls.z));
            if (size.x < 1e-4f || size.y < 1e-4f || size.z < 1e-4f) return;

            if (e.Look == null) Create(e, src);
            if ((size - e.Size).sqrMagnitude > 1e-8f || wedge != e.Wedge)
            {
                if (wedge != e.Wedge) e.Material = false;
                e.Size = size; e.Wedge = wedge;
                var ns = new System.Numerics.Vector3(size.x, size.y, size.z);
                BakedLook.Fill(e.Mesh, wedge ? Models.FuelTankModel.BuildWedge(ns) : Models.FuelTankModel.Build(ns), baked.Maps.UV);
            }
            if (!e.Material)
            {
                var mat = BakedLook.Unpainted(key, baked);
                if (mat != null) { e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { mat }); e.Material = true; }
            }

            // Bottom-face centre of the game's model, turned and mirrored as it is; world scale 1 (ours is in metres).
            var W = t.localToWorldMatrix;
            float mirror = W.determinant < 0f ? -1f : 1f;
            Vector3 up = W.GetColumn(1), fwd = W.GetColumn(2);
            var rot = up.sqrMagnitude > 1e-12f && fwd.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(fwd.normalized, up.normalized) : t.rotation;
            var look = e.Look.transform;
            look.SetPositionAndRotation(t.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z)), rot);
            var pl = look.parent != null ? look.parent.lossyScale : Vector3.one;
            look.localScale = new Vector3(mirror / Mathf.Max(1e-6f, Mathf.Abs(pl.x)), 1f / Mathf.Max(1e-6f, Mathf.Abs(pl.y)), 1f / Mathf.Max(1e-6f, Mathf.Abs(pl.z)));
            if (look.parent != null && look.parent.localToWorldMatrix.determinant < 0f) look.localScale = Vector3.Scale(look.localScale, new Vector3(-1f, 1f, 1f));

            BakedLook.SyncHighlight(e.Renderer, src);
            if (e.Material)
            {
                foreach (var lod in grp.lods) lod?.SetVisibleRequest(false);
                grp.shadow?.SetVisibleRequest(false);
            }
        }

        private static void Create(Entry e, Renderer src)
        {
            var go = new GameObject(Key);
            go.layer = src.gameObject.layer;
            go.transform.SetParent(e.Tank.transform, false);
            var filter = go.AddComponent<MeshFilter>();
            e.Renderer = go.AddComponent<MeshRenderer>();
            e.Renderer.shadowCastingMode = ShadowCastingMode.On;
            e.Renderer.renderingLayerMask = src.renderingLayerMask;
            e.Mesh = new Mesh { name = Key, indexFormat = IndexFormat.UInt32 };
            filter.sharedMesh = e.Mesh;
            e.Look = go;
            e.Size = Vector3.zero;
            e.Material = false;
            e.Wedge = false;
        }
    }
}
