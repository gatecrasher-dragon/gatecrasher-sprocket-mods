using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BRG = BRGInstancedRenderer.TerrainBRGRegisterer;

namespace BattleOverhaul
{
    /// <summary>How far grass is drawn on generated maps. The game draws terrain grass with its own BRG renderer
    /// (TerrainBRGRegisterer): a per-terrain distance (100 m on the template) under a shared cap that the game's
    /// Grass distance option sets (Off 0, Near a short cap, Far uncapped). The option keeps working: Off and Near are
    /// the game's own, Far draws out to our "Grass distance" setting. The game re-applies its option whenever graphics
    /// settings apply, so the per-terrain distance is put back every time it does. The map's own values come back
    /// when the battle is released.</summary>
    internal static class GrassDistance
    {
        private static readonly List<(Terrain t, float dist)> saved = new();
        private static readonly List<(BRG r, float dist)> savedBrg = new();
        private static bool active;
        public static string Report = "";

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.GraphicsSettings), nameof(Sprocket.GraphicsSettings.Apply), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(GrassDistance), nameof(SettingsApplied)));
            h.Patch(AccessTools.Method(typeof(BRG), nameof(BRG.ApplyDetailRenderDistance)),
                prefix: new HarmonyMethod(typeof(GrassDistance), nameof(BeforeApply)));
            h.Patch(AccessTools.Method(typeof(Sprocket.SettingConfiguration.GraphicsSettingsMenu), "DisplayGUI"),
                postfix: new HarmonyMethod(typeof(GrassDistance), nameof(OptionsGUI)));
        }

        /// <summary>The game's Graphics options get a "Grass distance (m)" slider under its Near/Far choice.</summary>
        private static Il2CppSystem.Action<float> onSlide;
        private static void OptionsGUI(Sprocket.UI.IGUILayout layout)
        {
            try
            {
                if (layout == null) return;
                onSlide ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v =>
                {
                    Plugin.GrassDistance.Value = MathF.Round(v / 50f) * 50f;
                    SettingsApplied();
                }));
                new Sprocket.UI.IGUIElementDrawer(layout.Pointer).Slider("Grass distance (m)", (int)Math.Clamp(Plugin.GrassDistance.Value, 100f, 1000f), 100, 1000, onSlide);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Grass distance option: " + e.Message); }
        }

        internal static void Probe()
        {
            var sb = new System.Text.StringBuilder("Grass probe:");
            try
            {
                var cfg = BRGInstancedRenderer.BRGInstancedRendererConfig.Instance;
                if (cfg != null) sb.Append($" config cullAtDetailDistance {cfg.cullDetailsAtDetailDistance}, unloadHysteresis {cfg.terrainDetailUnloadHysteresis}, skipIntermediateLODs {cfg.skipIntermediateLODs};");
            }
            catch (Exception e) { sb.Append(" config: " + e.Message); }
            foreach (var r in UnityEngine.Object.FindObjectsByType<BRG>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            { if (r == null) continue; sb.Append($" brg detail {r._detailDistance} effective {BRG.DetailRenderDistance} cap {BRG.s_detailRenderDistance};"); break; }
            var t = Terrain.activeTerrain;
            if (t != null)
                foreach (var dp in t.terrainData.detailPrototypes)
                {
                    var go = dp?.prototype;
                    if (go == null) continue;
                    sb.Append($" [{go.name}");
                    foreach (var lg in go.GetComponentsInChildren<LODGroup>(true)) { sb.Append(" lods"); foreach (var l in lg.GetLODs()) sb.Append($" {l.screenRelativeTransitionHeight:0.####}"); }
                    var rend = go.GetComponentInChildren<Renderer>(true);
                    var m = rend != null ? rend.sharedMaterial : null;
                    if (m != null)
                    {
                        sb.Append($" shader {m.shader.name}");
                        int n = m.shader.GetPropertyCount();
                        for (int i = 0; i < n; i++)
                        {
                            string pn = m.shader.GetPropertyName(i);
                            if (pn.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0 || pn.IndexOf("dist", StringComparison.OrdinalIgnoreCase) >= 0 || pn.IndexOf("cull", StringComparison.OrdinalIgnoreCase) >= 0)
                                sb.Append($" {pn}={(m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(pn).ToString() : m.GetFloat(pn).ToString())}");
                        }
                    }
                    sb.Append("]");
                    if (sb.Length > 3000) break;
                }
            Plugin.Logger.LogInfo(sb.ToString());
            try { DumpGrassShader(); } catch (Exception e) { Plugin.Logger.LogWarning("Grass shader dump: " + e.Message); }
        }

        /// <summary>Debug: every property of one grass material (name=value), and each LOD's material.</summary>
        private static void DumpGrassShader()
        {
            var m = GrassTint.GrassMats.Count > 0 ? GrassTint.GrassMats[0] : null;
            if (m == null) return;
            var sb = new System.Text.StringBuilder($"Grass shader {m.shader.name} ({m.name}):");
            int n = m.shader.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                string pn = m.shader.GetPropertyName(i); var t = m.shader.GetPropertyType(i);
                string v = t switch
                {
                    UnityEngine.Rendering.ShaderPropertyType.Texture => m.GetTexture(pn)?.name ?? "-",
                    UnityEngine.Rendering.ShaderPropertyType.Color => m.GetColor(pn).ToString("0.###"),
                    UnityEngine.Rendering.ShaderPropertyType.Vector => m.GetVector(pn).ToString("0.###"),
                    _ => m.GetFloat(pn).ToString("0.###")
                };
                sb.Append($" {pn}={v}");
            }
            sb.Append(" | keywords " + string.Join(" ", m.shaderKeywords));
            Plugin.Logger.LogInfo(sb.ToString());
        }

        internal static void Slide(float v) { Plugin.GrassDistance.Value = v; SettingsApplied(); }
        internal static string Census()
        {
            long inst = 0; int chunks = 0, n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<BRG>(FindObjectsInactive.Include, FindObjectsSortMode.None)) { if (r == null) continue; n++; inst += r._totalLoadedDetailInstances; chunks += r._allocatedDetailChunkCount; }
            return $"{n} tiles, {chunks} chunks, {inst} instances, {resets} resets, terrain density {QualitySettings.terrainDetailDensityScale:0.00}, dist {Plugin.GrassDistance.Value:0}";
        }

        /// <summary>Something resets the renderers to 100 m after the map is built: put back once a second (fog keeper).</summary>
        // Debug ("grasssweep" in Generated map skip): steps the distance up every 15 s and logs what loads and whether
        // the renderer's buffers overflowed (Player.log error count).
        private static float sweepNext = -1f; private static int sweepStep = -1;
        private static readonly float[] SweepDist = { 300f, 450f, 600f, 750f, 900f, 1100f, 1300f, 1600f, 2000f };
        internal static void StartSweep() { sweepStep = 0; sweepNext = Time.realtimeSinceStartup + 15f; Slide(SweepDist[0]); }
        private static void SweepTick()
        {
            if (sweepStep < 0 || Time.realtimeSinceStartup < sweepNext) return;
            int errs = 0;
            try
            {
                var p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\HD\Sprocket\Player.log");
                using var fs = new System.IO.FileStream(p, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
                using var sr = new System.IO.StreamReader(fs);
                string line; while ((line = sr.ReadLine()) != null) if (line.Contains("Failed to resize pool buffer")) errs++;
            }
            catch { errs = -1; }
            Plugin.Logger.LogInfo($"Grass sweep: {Census()}, buffer errors so far {errs}");
            sweepStep++;
            if (sweepStep >= SweepDist.Length) { sweepStep = -1; return; }
            Slide(SweepDist[sweepStep]); sweepNext = Time.realtimeSinceStartup + 15f;
        }

        internal static int resets;
        internal static void Keep()
        {
            if (!active) return;
            try { SweepTick(); } catch { }
            if (Plugin.GrassGroundLight.Value) try { GrassTint.GroundLight(true); } catch { }
            foreach (var r in UnityEngine.Object.FindObjectsByType<BRG>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (r != null && Math.Abs(r._detailDistance - Plugin.GrassDistance.Value) > 1f) { r._detailDistance = Plugin.GrassDistance.Value; resets++; } // value only: a reload each time piles up buffers
        }

        private static void SettingsApplied()
        {
            if (!active) return;
            try { Enforce(out _); } catch { }
            try { GrassTint.SetCull(Plugin.GrassDistance.Value); } catch { }
        }

        private static void BeforeApply(BRG __instance)
        {
            if (!active || __instance == null) return;
            try { __instance._detailDistance = Plugin.GrassDistance.Value; } catch { }
        }

        public static void Apply(List<Terrain> terrains)
        {
            Restore();
            float want = Plugin.GrassDistance.Value;
            foreach (var t in terrains)
            {
                if (t == null) continue;
                saved.Add((t, t.detailObjectDistance));
                t.detailObjectDistance = want;
            }
            active = true;
            string brg;
            try { float before = Enforce(out int n); brg = $"BRG renderers {n} ({before:0} → {want:0} m), game cap {Cap()}"; }
            catch (Exception e) { brg = "BRG: " + e.Message; }
            Report = $"grass distance {want:0} m; {brg}";
        }

        private static string Cap()
        {
            float s = BRG.s_detailRenderDistance;
            return s <= 0f ? "off" : s > 1e30f ? "none (Far)" : $"{s:0} m (Near)";
        }

        /// <summary>Puts our distance on every grass renderer and has it re-apply. Returns the first one's old distance.</summary>
        private static float Enforce(out int n)
        {
            float want = Plugin.GrassDistance.Value, before = -1f;
            n = 0;
            bool first = savedBrg.Count == 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<BRG>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (r == null) continue;
                if (before < 0f) before = r._detailDistance;
                if (first) savedBrg.Add((r, r._detailDistance));
                r._detailDistance = want;
                try { r.ApplyDetailRenderDistance(); } catch { }
                n++;
            }
            return before;
        }

        public static void Restore()
        {
            active = false;
            foreach (var (t, d) in saved) if (t != null) t.detailObjectDistance = d;
            saved.Clear();
            try { foreach (var (r, d) in savedBrg) if (r != null) { r._detailDistance = d; r.ApplyDetailRenderDistance(); } } catch { }
            savedBrg.Clear();
        }
    }
}
