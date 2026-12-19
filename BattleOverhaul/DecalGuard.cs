using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace BattleOverhaul
{
    /// <summary>
    /// Keeps road decals on the ground. They reach only renderers carrying the terrain-only rendering layer, and only on
    /// cameras whose frame settings have decal layers; a camera without them (a sight, a camera that turns on later)
    /// would draw the decals over everything in the road volume, vehicles included. While decals are up, every camera
    /// gets decal layers the first time it renders, and every few seconds any renderer that carries the terrain-only
    /// layer (a mesh left on "Everything") has it cleared.
    /// </summary>
    internal static class DecalGuard
    {
        public static bool Active;
        private static readonly HashSet<int> cams = new();
        private static readonly List<Renderer> stripped = new(); // given back the layer when the decals go
        private static bool hooked;
        private static float nextSweep;
        public static int Cleared, CamerasFixed;

        public static void Hook()
        {
            if (hooked) return;
            hooked = true;
            RenderPipelineManager.add_beginCameraRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                new Action<ScriptableRenderContext, Camera>(BeforeCamera)));
        }

        public static void Start() { Active = true; cams.Clear(); nextSweep = 0f; Cleared = 0; CamerasFixed = 0; }
        public static void Stop()
        {
            Active = false; cams.Clear();
            uint bit = 1u << RoadDecals.DecalLayerBit;
            foreach (var r in stripped) try { if (r != null) r.renderingLayerMask |= bit; } catch { }
            stripped.Clear();
        }

        private static void BeforeCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (!Active || cam == null) return;
            try
            {
                // Every frame, not once per camera: the game's views (gunner sight, binoculars) rewrite a camera's
                // frame settings, and with decal layers off the road decals land on tanks too.
                if (!LayersOn(cam))
                {
                    string r = RoadDecals.CameraDecalLayers(cam);
                    CamerasFixed++;
                    if (cams.Add(cam.GetInstanceID()) || CamerasFixed % 50 == 1) Plugin.Logger.LogInfo($"Road decals: decal layers turned on for camera {r} (fix {CamerasFixed})");
                }
                if (Time.realtimeSinceStartup >= nextSweep) { nextSweep = Time.realtimeSinceStartup + 4f; Sweep(); }
            }
            catch { }
        }

        /// <summary>Whether the camera's own frame settings keep decal layers on (custom settings on, the field
        /// overridden and enabled).</summary>
        private static bool LayersOn(Camera cam)
        {
            var hd = cam.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
            if (hd == null) return true; // nothing to set; CameraDecalLayers can't fix it either
            if (!hd.customRenderingSettings) return false;
            if (!hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)UnityEngine.Rendering.HighDefinition.FrameSettingsField.DecalLayers]) return false;
            return hd.renderingPathCustomFrameSettings.IsEnabled(UnityEngine.Rendering.HighDefinition.FrameSettingsField.DecalLayers);
        }

        private static void Sweep()
        {
            uint bit = 1u << RoadDecals.DecalLayerBit;
            int n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || (r.renderingLayerMask & bit) == 0) continue;
                r.renderingLayerMask &= ~bit;
                stripped.Add(r);
                n++;
            }
            if (n > 0) { Cleared += n; Plugin.Logger.LogInfo($"Road decals: cleared the terrain-only layer from {n} renderers (total {Cleared})."); }
        }
    }
}
