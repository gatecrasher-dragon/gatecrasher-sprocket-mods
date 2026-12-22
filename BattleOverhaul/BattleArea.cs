using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Sprocket.Gameplay;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Generated maps: a square battle area. The template's four world-border walls move out (or in) around the same
    /// centre, the spawn groups spread with them, and WorldBounds.size follows. The cap is the full-resolution terrain
    /// around that centre: the walls stand just outside it.
    /// </summary>
    internal static class BattleArea
    {
        /// <summary>Centre of the template's world border and its wall thickness.</summary>
        public static bool Border(out float cx, out float cz, out float th)
        {
            cx = cz = th = 0f;
            WorldBounds wb = null;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<WorldBounds>())) { wb = o.TryCast<WorldBounds>(); if (wb != null) break; }
            var cols = wb?.colliders;
            if (cols == null || cols.Length < 4) return false;
            var u = cols[0].bounds;
            for (int i = 1; i < cols.Length; i++) u.Encapsulate(cols[i].bounds);
            cx = u.center.x; cz = u.center.z; th = wb.thickness;
            return true;
        }

        public static (float x0, float z0, float x1, float z1)? Resize(float want, (float x0, float z0, float x1, float z1) terrain)
        {
            WorldBounds wb = null;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<WorldBounds>())) { wb = o.TryCast<WorldBounds>(); if (wb != null) break; }
            var cols = wb?.colliders;
            if (cols == null || cols.Length < 4) { Plugin.Logger.LogWarning("Battle area: no world border walls found, size unchanged."); return null; }

            var u = cols[0].bounds;
            for (int i = 1; i < cols.Length; i++) u.Encapsulate(cols[i].bounds);
            float th = wb.thickness;
            float cx = u.center.x, cz = u.center.z;
            float oldW = u.size.x - 2f * th, oldD = u.size.z - 2f * th;
            float maxHalf = Math.Min(Math.Min(cx - terrain.x0, terrain.x1 - cx), Math.Min(cz - terrain.z0, terrain.z1 - cz)) - 1f; // the walls stand just outside the terrain
            float half = Math.Clamp(want * 0.5f, 200f, Math.Max(200f, maxHalf));
            float yMid = u.center.y, h = u.size.y;

            foreach (var col in cols)
            {
                var b = col.bounds;
                float dx = b.center.x - cx, dz = b.center.z - cz;
                Vector3 pos, size;
                if (Math.Abs(dz) > Math.Abs(dx)) { pos = new Vector3(cx, yMid, cz + Math.Sign(dz) * (half + th * 0.5f)); size = new Vector3(2f * half + 2f * th, h, th); }
                else { pos = new Vector3(cx + Math.Sign(dx) * (half + th * 0.5f), yMid, cz); size = new Vector3(th, h, 2f * half); }
                var tr = col.transform;
                var ls = tr.lossyScale;
                // Wall boxes are axis-aligned in the templates; a rotated wall would swap x and z here.
                var local = tr.InverseTransformVector(size);
                col.center = tr.InverseTransformPoint(pos);
                col.size = new Vector3(Math.Abs(local.x), Math.Abs(local.y), Math.Abs(local.z));
            }
            float kx = 2f * half / oldW, kz = 2f * half / oldD;
            var s = wb.size;
            wb.size = new Vector3(2f * half, s.y, 2f * half);
            string graphic = "";
            if (wb.graphicTransform != null)
            {
                var g = wb.graphicTransform;
                var sc = g.localScale;
                g.localScale = new Vector3(sc.x * kx, sc.y, sc.z * kz);
                graphic = $"; border graphic '{g.name}' scaled {kx:0.00} x {kz:0.00}";
            }

            // Spawn groups keep their own spread and move with the walls (their offset from the centre scales).
            int moved = 0, pulled = 0;
            float keep = half - 60f;
            foreach (var loc in GeneratedMap.AllSpawnLocators())
            {
                var tr = loc.transform;
                var p = tr.position;
                float nx = cx + Math.Clamp((p.x - cx) * kx, -keep, keep), nz = cz + Math.Clamp((p.z - cz) * kz, -keep, keep);
                tr.position = new Vector3(nx, p.y, nz);
                moved++;
                // Its points must all stand inside the walls: shift the group in by its overshoot, and pull single points
                // in when the group is wider than the area (Defence spreads one group over 2.7 km).
                if (tr.childCount == 0) continue;
                float lo = float.MaxValue, hi = float.MinValue, lo2 = float.MaxValue, hi2 = float.MinValue;
                for (int i = 0; i < tr.childCount; i++)
                {
                    var c = tr.GetChild(i).position;
                    lo = Math.Min(lo, c.x - cx); hi = Math.Max(hi, c.x - cx); lo2 = Math.Min(lo2, c.z - cz); hi2 = Math.Max(hi2, c.z - cz);
                }
                float sx = hi > keep ? keep - hi : lo < -keep ? -keep - lo : 0f;
                float sz = hi2 > keep ? keep - hi2 : lo2 < -keep ? -keep - lo2 : 0f;
                tr.position += new Vector3(sx, 0f, sz);
                for (int i = 0; i < tr.childCount; i++)
                {
                    var ch = tr.GetChild(i);
                    var c = ch.position;
                    float x = cx + Math.Clamp(c.x - cx, -keep, keep), z = cz + Math.Clamp(c.z - cz, -keep, keep);
                    if (x != c.x || z != c.z) { ch.position = new Vector3(x, c.y, z); pulled++; }
                }
            }
            Plugin.Logger.LogInfo($"Battle area: {oldW:0} x {oldD:0} m -> {2f * half:0} x {2f * half:0} m around ({cx:0}, {cz:0}) " +
                                  $"(asked {(want > 1e6f ? "the terrain edge" : want.ToString("0"))}, terrain allows up to {2f * Math.Max(200f, maxHalf):0}); {moved} spawn groups moved, {pulled} single spawn points pulled inside{graphic}.");
            return (cx - half, cz - half, cx + half, cz + half);
        }

        /// <summary>Templates only collide on the tiles their own play area uses (Railway: the middle tile). Every tile the new
        /// area reaches gets its TerrainCollider on, or tanks spawned there fall through the world.</summary>
        public static void EnableColliders(List<Terrain> terrains, (float x0, float z0, float x1, float z1) a)
        {
            int on = 0;
            foreach (var t in terrains)
            {
                var p = t.transform.position; var s = t.terrainData.size;
                if (p.x > a.x1 + 50f || p.x + s.x < a.x0 - 50f || p.z > a.z1 + 50f || p.z + s.z < a.z0 - 50f) continue;
                var tc = t.GetComponent<TerrainCollider>();
                if (tc == null || tc.enabled) continue;
                tc.enabled = true;
                on++;
            }
            if (on > 0) Plugin.Logger.LogInfo($"Battle area: ground collision switched on for {on} more terrain tiles.");
        }
    }
}
