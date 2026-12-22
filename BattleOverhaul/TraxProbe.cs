using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>MicroSplat's track buffer (TraxManager) on a generated map: follows the camera; logged twice in the battle.</summary>
    internal static class TraxProbe
    {
        private static float startAt = -1f;
#pragma warning disable CS0414 // probe log count: playtest builds only
        private static int logged;
#pragma warning restore CS0414

        private static JBooth.MicroSplat.TraxManager trax;
        private static bool followNoted;

        public static void Tick()
        {
            if (!GeneratedMap.Active) { startAt = -1f; logged = 0; trax = null; followNoted = false; return; }
            Follow();
            if (startAt < 0f) startAt = Time.time;
            float t = Time.time - startAt;
#if PLAYTEST
            if ((logged == 0 && t > 20f) || (logged == 1 && t > 90f)) { logged++; Log(); if (logged == 2 && Plugin.AutoShot.Value) Shots(); }
#endif
        }

        /// <summary>The track buffer covers worldSize metres around the TraxManager's own transform, which the templates leave
        /// at their original play area: on a generated map it follows the camera, so tracks show wherever the battle is.</summary>
        private static float nextFind;

        private static void Follow()
        {
            if (trax == null)
            {
                if (Time.unscaledTime < nextFind) return;   // none in this scene yet: look again in a second
                nextFind = Time.unscaledTime + 1f;
                var all = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<JBooth.MicroSplat.TraxManager>());
                if (all == null || all.Length == 0) return;
                trax = all[0].TryCast<JBooth.MicroSplat.TraxManager>();
                if (trax == null) return;
            }
            var cam = Camera.main;
            if (cam == null) return;
            var c = cam.transform.position;
            var tr = trax.transform;
            var p = tr.position;
            if (Math.Abs(p.x - c.x) < 1f && Math.Abs(p.z - c.z) < 1f) return;
            tr.position = new Vector3(c.x, p.y, c.z);
            if (!followNoted) { followNoted = true; Plugin.Logger.LogInfo($"Track buffer: follows the camera ({trax.worldSize:0} m around it; it stood at {p})."); }
        }

#if PLAYTEST
        /// <summary>Debug: a view down onto each tank's trail (auto-start screenshots), to see the track marks.</summary>
        private static void Shots()
        {
            int n = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Rigidbody>()))
            {
                var rb = o.TryCast<Rigidbody>();
                if (rb == null || rb.isKinematic || rb.mass < 4000f || n >= 4) continue;
                var p = rb.worldCenterOfMass; var f = rb.transform.forward; f.y = 0f; f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                var go = new GameObject("BattleOverhaul trail camera");
                try
                {
                    var cam = go.AddComponent<Camera>();
                    cam.enabled = false; cam.fieldOfView = 55f; cam.farClipPlane = 2000f;
                    go.transform.position = p + Vector3.up * 14f + f * 6f;
                    go.transform.LookAt(p - f * 14f);
                    AutoStart.RenderTo(cam, System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"BattleOverhaul-trail{n}.png"));
                    Plugin.Logger.LogInfo($"Trax probe: trail view {n} of '{rb.name}' at {p}, moving {rb.velocity.magnitude:0.0} m/s");
                    n++;
                }
                catch (Exception e) { Plugin.Logger.LogWarning("Trail view: " + e.Message); }
                UnityEngine.Object.Destroy(go);
            }
        }
#endif

        private static void Log()
        {
            var lines = new List<string>();
            var main = Camera.main;
            lines.Add($"main camera {(main != null ? main.transform.position.ToString() : "none")}");
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<JBooth.MicroSplat.TraxManager>()))
            {
                var m = o.TryCast<JBooth.MicroSplat.TraxManager>();
                if (m == null) continue;
                string cam = "no camera";
                var c = m.cam;
                if (c != null) cam = $"cam at {c.transform.position} rot {c.transform.eulerAngles} ortho {c.orthographic} size {c.orthographicSize:0.#} near {c.nearClipPlane:0.##} far {c.farClipPlane:0.#} mask {c.cullingMask} enabled {c.enabled}";
                lines.Add($"TraxManager '{m.name}' active {m.isActiveAndEnabled} update {m.updateEnabled} worldSize {m.worldSize} buffer {m.bufferSize} precision {m.precision} layers {m.layerMask.value} collision {m.collsionDistance} sink {m.sinkStrength} blend {m.bufferBlend} repair {m.repairRate}/{m.repairDelay} buffers {(m.bufferA != null ? m.bufferA.width : 0)}; {cam}");
            }
            foreach (var t in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Terrain>()))
            {
                var tr = t.TryCast<Terrain>();
                if (tr == null || main == null) continue;
                var p = tr.transform.position; var s = tr.terrainData.size; var c = main.transform.position;
                if (c.x < p.x || c.z < p.z || c.x > p.x + s.x || c.z > p.z + s.z) continue;
                lines.Add($"terrain under camera '{tr.name}' y {p.y:0.#} height {s.y:0.#}, ground {tr.SampleHeight(c) + p.y:0.#}, material {tr.materialTemplate?.shader?.name}");
            }
            Plugin.Logger.LogInfo("Trax probe: " + string.Join(" | ", lines));
        }
    }
}
