using System;
using BepInEx.Configuration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// The physics method of a destroyed ERA tile (DestroyedLooks has the animated swap method). When a tile is set off its own
    /// renderers are hidden and two pieces take its place:
    ///  - the remnant: the tile's back plate (the bottom slice of the block), left in place, darkened, following
    ///    the vehicle;
    ///  - the cover: the top slice of the block, thrown off along the tile's up direction with a spin, falling
    ///    as a physics prop and removed after a few seconds.
    /// Both are placeholders built from cubes until the per-type destroyed models exist; Remnant/Cover are the
    /// two places a real mesh plugs in. Nothing here touches the damage model (the tile is already gone there).
    /// </summary>
    internal static class EraLook
    {
        internal static ConfigEntry<float> RemnantFraction, CoverFraction, CoverSpeed, CoverLifetime, Darken;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "ERA";
            RemnantFraction = cfg.Bind(s, "Remnant thickness", 0.2f, "Part of the tile's thickness left in place when it is set off.");
            CoverFraction = cfg.Bind(s, "Cover thickness", 0.15f, "Part of the tile's thickness thrown off as the cover.");
            CoverSpeed = cfg.Bind(s, "Cover launch speed (m/s)", 7f, "");
            CoverLifetime = cfg.Bind(s, "Cover lifetime (s)", 60f, "");
            if (CoverLifetime.Value < 60f) CoverLifetime.Value = 60f;   // thrown covers stay at least a minute
            Darken = cfg.Bind(s, "Scorch darkening", 0.35f, "Colour multiplier of the remnant and cover (1 = unchanged).");
        }

        private static readonly System.Random random = new();

        /// <summary>Replaces a set-off tile's look. Call after its renderers are hidden.</summary>
        internal static void Swap(Radio tile, VehicleRendererGroup group)
        {
            if (tile == null || !tile) return;
            var tr = tile.transform;
            var local = tile.size;                       // the box in the part's own (unscaled) frame
            if (local.sqrMagnitude < 1e-8f) return;
            var source = FirstRenderer(group);
            var material = Scorched(source);
            int layer = source != null ? source.gameObject.layer : tile.gameObject.layer;

            // Remnant: bottom slice, a child of the tile so it rides with the vehicle and keeps the tile's scale.
            float rh = local.y * Mathf.Clamp01(RemnantFraction.Value);
            if (rh > 0f)
            {
                var remnant = Piece("ERA remnant", material, layer);
                remnant.transform.SetParent(tr, false);
                remnant.transform.localPosition = new Vector3(0f, rh * 0.5f, 0f);
                remnant.transform.localRotation = Quaternion.identity;
                remnant.transform.localScale = new Vector3(local.x, rh, local.z);
            }

            // Cover: top slice, thrown off in world space.
            float ch = local.y * Mathf.Clamp01(CoverFraction.Value);
            if (ch > 0f && CoverLifetime.Value > 0f)
            {
                var cover = Piece("ERA cover", material, layer);
                var ls = tr.lossyScale;
                cover.transform.position = tr.TransformPoint(new Vector3(0f, local.y - ch * 0.5f, 0f));
                cover.transform.rotation = tr.rotation;
                cover.transform.localScale = new Vector3(local.x * Mathf.Abs(ls.x), ch * Mathf.Abs(ls.y), local.z * Mathf.Abs(ls.z));
                var box = cover.AddComponent<BoxCollider>();
                var body = cover.AddComponent<Rigidbody>();
                body.mass = 2f;
                var hull = tr.GetComponentInParent<Rigidbody>();
                Vector3 inherited = hull != null ? hull.GetPointVelocity(cover.transform.position) : Vector3.zero;
                Vector3 jitter = new Vector3((float)random.NextDouble() - 0.5f, 0f, (float)random.NextDouble() - 0.5f) * 0.6f;
                body.velocity = inherited + (tr.up + tr.rotation * jitter).normalized * CoverSpeed.Value;
                body.angularVelocity = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f,
                                                   (float)random.NextDouble() - 0.5f) * 20f;
                if (hull != null)
                    foreach (var c in hull.GetComponentsInChildren<Collider>(true))
                        if (c != null) Physics.IgnoreCollision(box, c, true);
                UnityEngine.Object.Destroy(cover, CoverLifetime.Value);
            }
        }

        private static GameObject Piece(string name, Material material, int layer)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private static Renderer FirstRenderer(VehicleRendererGroup group)
        {
            try
            {
                if (group?.lods == null) return null;
                foreach (var r in group.lods)
                    if (r?.renderer != null) return r.renderer;
            }
            catch { }
            return null;
        }

        /// <summary>A darkened copy of the tile's material (copied, not a property block: the overlay code may overwrite blocks).</summary>
        private static Material Scorched(Renderer source)
        {
            try
            {
                var m = source != null ? source.sharedMaterial : null;
                if (m == null) return null;
                var copy = new Material(m) { name = m.name + " (set off)" };
                float k = Mathf.Clamp01(Darken.Value);
                if (copy.HasProperty("_BaseColor")) copy.SetColor("_BaseColor", copy.GetColor("_BaseColor") * new Color(k, k, k, 1f));
                return copy;
            }
            catch (Exception e)
            {
                Plugin.Verb($"ERA: scorched material failed ({e.Message}); default material used.");
                return null;
            }
        }
    }
}
