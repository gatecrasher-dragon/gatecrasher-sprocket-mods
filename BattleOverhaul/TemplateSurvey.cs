using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>Debug: what a template scene holds (terrain layers, tree/detail prototypes, scene content to clear).</summary>
    internal static class TemplateSurvey
    {
        public static void Log(string scene, List<Terrain> terrains)
        {
            var sb = new StringBuilder($"Template survey '{scene}':");
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Sprocket.Gameplay.WorldBounds>()))
            {
                var wb = o.TryCast<Sprocket.Gameplay.WorldBounds>();
                if (wb != null) sb.Append($"\n  world bounds: centre {wb.centre} size {wb.size} thickness {wb.thickness}");
            }
            foreach (var t in terrains)
            {
                var td = t.terrainData;
                var p = t.transform.position;
                sb.Append($"\n  terrain '{t.name}' at ({p.x:0}, {p.y:0}, {p.z:0}) size {td.size} res {td.heightmapResolution} alphamap {td.alphamapResolution} " +
                          $"detail {td.detailResolution} trees {td.treeInstanceCount} layer {t.gameObject.layer} drawTrees {t.drawTreesAndFoliage}");
                var mt = t.materialTemplate;
                sb.Append($"\n    material '{mt?.name}' shader '{mt?.shader?.name}' alphamap layers {td.alphamapLayers}");
                var tc = t.GetComponent<TerrainCollider>();
                sb.Append(tc == null ? "\n    no TerrainCollider"
                    : $"\n    TerrainCollider enabled {tc.enabled} same data {(tc.terrainData != null && tc.terrainData.Pointer == td.Pointer)} bounds {tc.bounds.min}..{tc.bounds.max}");
                var layers = td.terrainLayers;
                if (layers != null)
                    for (int i = 0; i < layers.Length; i++)
                        sb.Append($"\n    splat {i}: {layers[i]?.name} tile {layers[i]?.tileSize}");
                var tps = td.treePrototypes;
                if (tps != null)
                    for (int i = 0; i < tps.Length; i++)
                        sb.Append($"\n    tree {i}: {tps[i]?.prefab?.name} (layer {tps[i]?.prefab?.layer})");
                var dps = td.detailPrototypes;
                if (dps != null)
                    for (int i = 0; i < dps.Length; i++)
                        sb.Append($"\n    detail {i}: {dps[i]?.prototype?.name ?? dps[i]?.prototypeTexture?.name}");
            }

            // Behaviours by type (scene content that may need clearing).
            var counts = new Dictionary<string, int>();
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Behaviour>()))
            {
                var b = o.TryCast<Behaviour>();
                if (b == null) continue;
                string n = b.GetIl2CppType().FullName;
                counts[n] = counts.TryGetValue(n, out int c) ? c + 1 : 1;
            }
            sb.Append("\n  behaviours: " + string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(45).Select(kv => $"{kv.Key} {kv.Value}")));

            // Root objects with their collider and renderer counts.
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            sb.Append($"\n  roots ({roots.Length}):");
            foreach (var r in roots)
            {
                int cols = r.GetComponentsInChildren<Collider>(true).Length;
                int rends = r.GetComponentsInChildren<Renderer>(true).Length;
                if (cols + rends == 0) continue;
                sb.Append($"\n    '{r.name}' active {r.activeSelf}: {cols} colliders, {rends} renderers");
                if (cols <= 40)
                    foreach (var c in r.GetComponentsInChildren<Collider>(true))
                        sb.Append($"\n      {c.GetIl2CppType().Name} '{c.name}' enabled {c.enabled} layer {c.gameObject.layer} bounds {c.bounds.min}..{c.bounds.max}");
            }
            Plugin.Logger.LogInfo(sb.ToString());
        }
    }
}
