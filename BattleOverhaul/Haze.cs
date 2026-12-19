using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BattleOverhaul
{
    /// <summary>Fog on generated maps: the scene's HDRP fog attenuation distance ("mean free path") from our "Fog distance"
    /// setting instead of the battle's Fog preset, whose lightest still hazes the far side of a big map. The game may set
    /// its fog again during the battle, so the value is put back each second. The scene's own values return on release.</summary>
    internal static class Haze
    {
        private static readonly List<(Fog fog, float path, bool over)> saved = new();
        private static bool active, hooked;
        private static float next;
        public static string Report = "";

        public static void Apply()
        {
            Restore();
            float want = Plugin.FogDistance.Value;
            var found = new List<string>();
            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var p = v != null ? v.sharedProfile : null;
                if (p == null || p.components == null) continue;
                foreach (var c in p.components)
                {
                    var fog = c?.TryCast<Fog>();
                    if (fog == null) continue;
                    saved.Add((fog, fog.meanFreePath.value, fog.meanFreePath.overrideState));
                    found.Add($"{v.name} {fog.meanFreePath.value:0} m");
                }
            }
            active = saved.Count > 0;
            Set(want);
            if (active && !hooked)
            {
                hooked = true;
                RenderPipelineManager.add_beginContextRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>>(
                    new Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>((_, _) => Keep())));
            }
            Report = active ? $"fog {want:0} m (was {string.Join(", ", found)})" : "fog: no HDRP fog volume";
        }

        private static void Set(float want)
        {
            foreach (var (fog, _, _) in saved)
                try { if (fog != null && Math.Abs(fog.meanFreePath.value - want) > 1f) fog.meanFreePath.Override(want); } catch { }
        }

        private static void Keep()
        {
            if (!active || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 1f;
            Set(Plugin.FogDistance.Value);
            try { GroundTextures.Keep(); } catch { }
            try { GrassDistance.Keep(); } catch { }
        }

        public static void Restore()
        {
            active = false;
            foreach (var (fog, path, over) in saved)
                try { if (fog != null) { fog.meanFreePath.value = path; fog.meanFreePath.overrideState = over; } } catch { }
            saved.Clear();
        }
    }
}
