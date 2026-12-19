using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// The template map's placed props (rails, roads, storage tanks, fences, rocks, far forest cards) stand on its old
    /// ground, so on generated terrain they float or sink. Everything under the 'Environment' root that draws or collides is
    /// switched off, except branches holding what the scene needs: terrain, lights, volumes, probes, wind and audio.
    /// They are scene objects, gone with the scene, so nothing needs restoring.
    /// </summary>
    internal static class TemplateProps
    {
        public static void Hide()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            int hidden = 0;
            var names = new List<string>();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Environment") continue;
                Walk(root.transform, 0, ref hidden, names);
            }
            Plugin.Logger.LogInfo($"Template props: {hidden} objects switched off{(names.Count > 0 ? " (" + string.Join(", ", names) + (hidden > names.Count ? ", ..." : "") + ")" : "")}.");
        }

        private static void Walk(Transform t, int depth, ref int hidden, List<string> names)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                var c = t.GetChild(i);
                var go = c.gameObject;
                if (!go.activeSelf) continue;
                if (NeedsKeeping(go))
                {
                    if (go.GetComponent<Terrain>() == null && depth < 5) Walk(c, depth + 1, ref hidden, names);
                    continue;
                }
                if (go.GetComponentsInChildren<Renderer>(true).Length + go.GetComponentsInChildren<Collider>(true).Length == 0) continue;
                go.SetActive(false);
                hidden++;
                if (names.Count < 12) names.Add(go.name);
            }
        }

        private static bool HasType(GameObject go, string typeName)
        {
            foreach (var b in go.GetComponentsInChildren<Component>(true))
                if (b != null && b.GetIl2CppType().Name == typeName) return true;
            return false;
        }

        private static bool NeedsKeeping(GameObject go) =>
            go.GetComponentsInChildren<Terrain>(true).Length > 0 ||
            go.GetComponentsInChildren<Light>(true).Length > 0 ||
            HasType(go, "Volume") ||
            go.GetComponentsInChildren<ReflectionProbe>(true).Length > 0 ||
            HasType(go, "WindZone") ||
            HasType(go, "WorldBounds") || HasType(go, "SpawnLocator") || HasType(go, "NavMeshSurface") ||
            go.GetComponentsInChildren<Camera>(true).Length > 0;
    }
}
