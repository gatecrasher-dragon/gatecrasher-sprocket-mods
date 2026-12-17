using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Colliders;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Picking a Launcher in the designer. The game selects a cannon by its breech box, and a Launcher's breech
    /// is a sliver (LauncherBreechPatch), so there was next to nothing to click. Each Launcher gets one more box
    /// collider of the Selection type, on the breech box's own owner and layer, covering the whole tube block.
    /// It is for picking only: the hit box, obstruction tests and loading zone are unchanged.
    /// </summary>
    internal static class LauncherSelect
    {
        private sealed class Entry
        {
            public IVehicleBoxCollider Box;
            public VehicleCollider Raw;
        }

        private static readonly Dictionary<IntPtr, Entry> boxes = new(); // by breech
        private static bool logged;

        internal static void Update(Cannon cannon)
        {
            try
            {
                if (cannon == null || cannon.WasCollected || !Launchers.Is(cannon)) return;
                CannonBreech breech = null;
                try { breech = cannon.breechModel?.TryCast<CannonBreech>(); } catch { }
                if (breech == null) breech = cannon.GetComponentInChildren<CannonBreech>(true);
                var f = LauncherModel.FrameOf(cannon);
                var bp = cannon.Blueprint;
                if (breech == null || f == null || bp == null || f.Offsets == null || f.Offsets.Length == 0) return;
                var own = breech.breechCollider?.TryCast<VehicleCollider>();
                if (own == null) return;

                if (!boxes.TryGetValue(breech.Pointer, out var e) || e.Raw == null || e.Raw.released)
                {
                    var owner = own.owner ?? breech;
                    var box = VehicleColliders.NewBoxCollider(owner, own.layer, ColliderType.Selection,
                        VehicleColliderOptions.DisableChildCollision | VehicleColliderOptions.DisableDynamicParentCollision);
                    var raw = box?.TryCast<VehicleCollider>();
                    if (box == null || raw == null) { LauncherLog.Error("Launcher selection box: the game returned no collider."); return; }
                    try { if (own.associatedComponent != null) raw.associatedComponent = own.associatedComponent; } catch { }
                    boxes[breech.Pointer] = e = new Entry { Box = box, Raw = raw };
                }

                // The tube block, in the front segment's frame: every tube's cell, from the muzzle back over the barrel.
                float cal = Math.Max(0.02f, bp.Caliber / 1000f);
                float half = LauncherGeometry.Pitch(cal) * 0.5f + 0.01f;
                float length = bp.BarrelLength / 1000f;
                if (!(length > 0.05f)) length = LauncherGeometry.RoundLength(LauncherData.For(bp), cal);
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
                foreach (var o in f.Offsets)
                {
                    x0 = Math.Min(x0, o.x - half); x1 = Math.Max(x1, o.x + half);
                    y0 = Math.Min(y0, o.y - half); y1 = Math.Max(y1, o.y + half);
                }

                // Its bounds in the collider's own frame (the launch angle tilts the block, so the box is a little generous).
                var t = e.Raw.transform != null ? e.Raw.transform : breech.transform;
                bool unscaled = (e.Raw.options & VehicleColliderOptions.DisableTransformScale) != 0;
                Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = f.Centre + f.Right * ((i & 1) == 0 ? x0 : x1) + f.Up * ((i & 2) == 0 ? y0 : y1) - f.Forward * ((i & 4) == 0 ? -0.01f : length + 0.01f);
                    Vector3 w = f.Segment.TransformPoint(p);
                    Vector3 l = unscaled ? Quaternion.Inverse(t.rotation) * (w - t.position) : t.InverseTransformPoint(w);
                    lo = Vector3.Min(lo, l); hi = Vector3.Max(hi, l);
                }
                Vector3 size = hi - lo, centre = (hi + lo) * 0.5f;
                if (Vector3.Distance(e.Box.Size, size) > 1e-4f || Vector3.Distance(e.Box.Centre, centre) > 1e-4f)
                {
                    e.Box.Set(size, centre);
                    try { e.Raw.MarkModified(); } catch { }
                }
                if (!logged)
                {
                    logged = true;
                    LauncherLog.Info($"Launcher selection box: size {size}, centre {centre}; the breech box is type {own.type}, layer {own.layer}, " +
                                     $"options {own.options}, size {breech.breechCollider.Size}.");
                }
            }
            catch (Exception ex) { LauncherLog.Error($"Launcher selection box failed: {ex.Message}"); }
        }

        internal static void Release(CannonBreech breech)
        {
            try
            {
                if (breech == null || !boxes.TryGetValue(breech.Pointer, out var e)) return;
                boxes.Remove(breech.Pointer);
                if (e.Raw != null && !e.Raw.released) e.Raw.Release();
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(CannonBreech), nameof(CannonBreech.Release))]
    internal static class LauncherSelectReleasePatch
    {
        private static void Prefix(CannonBreech __instance) => LauncherSelect.Release(__instance);
    }
}
