using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BattleOverhaul
{
    /// <summary>
    /// Biome assets from another vanilla map ("donor"). The donor scene loads additively, queued just ahead of the battle's
    /// own scene, so it loads behind the battle loading screen. As soon as it is loaded every root is switched off,
    /// the terrain assets are kept (and marked to survive unloading), and the scene is unloaded again.
    /// The assets stay for the session: each donor is loaded at most once per launch.
    /// </summary>
    internal static class Donor
    {
        internal sealed class Assets
        {
            public string Scene;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TerrainLayer> Layers;
            public List<GameObject> TreePrefabs = new();
            public List<(GameObject prefab, Texture2D texture, DetailPrototype proto)> Details = new();
            public float LoadSeconds, HandlerMs;
            public string Notes = "";
        }

        private static readonly Dictionary<string, Assets> cache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> startedAt = new(StringComparer.OrdinalIgnoreCase);
        private static bool hooked;

        /// <summary>The donor scene for a biome, or null when the template's own look is used.</summary>
        public static string SceneFor(string biome) => (biome ?? "").Trim().ToLowerInvariant() switch
        {
            "snow" => "Taiga",
            "meadow" => "Railway",
            "east germany" => "Railway",
            "desert" => "Dunes",
            _ => null,
        };

        public static bool TryGet(string scene, out Assets a) { a = null; return scene != null && cache.TryGetValue(scene, out a) && a.Layers != null && a.Layers.Length > 0; }

        /// <summary>Start loading the donor now (called when the battle's own scene is about to load).</summary>
        public static void Begin(string scene, string template)
        {
            if (scene == null || cache.ContainsKey(scene) || pending.Contains(scene)) return;
            if (string.Equals(scene, template, StringComparison.OrdinalIgnoreCase)) return; // the template already has them
            if (!hooked)
            {
                SceneManager.add_sceneLoaded(DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<Scene, LoadSceneMode>>(
                    new Action<Scene, LoadSceneMode>(OnSceneLoaded)));
                hooked = true;
            }
            pending.Add(scene);
            startedAt[scene] = Time.realtimeSinceStartup;
            var op = SceneManager.LoadSceneAsync(scene, new LoadSceneParameters(LoadSceneMode.Additive));
            Plugin.Logger.LogInfo(op == null ? $"Donor: could not start loading '{scene}'." : $"Donor: loading '{scene}' behind the battle loading screen.");
            if (op == null) pending.Remove(scene);
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            string name = s.name;
            if (!pending.Contains(name)) return;
            pending.Remove(name);
            var sw = Stopwatch.StartNew();
            var a = new Assets { Scene = name, LoadSeconds = Time.realtimeSinceStartup - startedAt[name] };
            string stage = "start";
            try
            {
                stage = "roots";
                var roots = s.GetRootGameObjects();
                // Off first: undoes what OnEnable did (navmesh, BRG and MicroSplat registration, cameras, lights, audio).
                stage = $"switch off {roots?.Length} roots";
                var offFails = new List<string>();
                var rootNames = new List<string>();
                foreach (var r in roots) { try { rootNames.Add(r.name); } catch { rootNames.Add("(dead)"); } }
                a.Notes += $"; scene loaded {s.isLoaded}, roots: {string.Join(", ", rootNames)}";
                foreach (var r in roots)
                {
                    try { r.SetActive(false); }
                    catch (Exception e) { string n = "?"; try { n = r.name + " active " + r.activeSelf; } catch { n = "dead object"; } offFails.Add($"'{n}': {e.Message.Split('\n')[0]}"); }
                }
                if (offFails.Count > 0) a.Notes += "; switch-off errors: " + string.Join("; ", offFails);
                stage = "search terrains";
                Terrain first = null;
                foreach (var r in roots)
                    if (r != null) foreach (var t in r.GetComponentsInChildren<Terrain>(true))
                        if (t.terrainData != null && (first == null || t.terrainData.treeInstanceCount > first.terrainData.treeInstanceCount)) first = t;
                stage = "terrain found";
                if (first != null)
                {
                    var td = first.terrainData;
                    stage = "layers";
                    a.Layers = td.terrainLayers;
                    if (a.Layers != null) foreach (var l in a.Layers) if (l != null) Keep(l);
                    stage = "trees";
                    var tps = td.treePrototypes;
                    if (tps != null) foreach (var tp in tps) if (tp?.prefab != null) { Keep(tp.prefab); a.TreePrefabs.Add(tp.prefab); }
                    stage = "details";
                    var dps = td.detailPrototypes;
                    if (dps != null) foreach (var dp in dps) if (dp != null) { if (dp.prototype != null) Keep(dp.prototype); if (dp.prototypeTexture != null) Keep(dp.prototypeTexture); a.Details.Add((dp.prototype, dp.prototypeTexture, dp)); }
                }
                stage = "count";
                int cams = 0, music = 0;
                foreach (var r in roots) if (r != null) { cams += r.GetComponentsInChildren<Camera>(true).Length; music += r.GetComponentsInChildren<Light>(true).Length; }
                a.Notes += $"; {roots.Length} roots switched off ({cams} cameras, {music} lights)";
                stage = "unload";
                SceneManager.UnloadSceneAsync(s);
            }
            catch (Exception e) { a.Notes += $"; harvest failed at {stage}: {e.GetType().Name} {e.Message.Split('\n')[0]}"; }
            a.HandlerMs = (float)sw.Elapsed.TotalMilliseconds;
            cache[name] = a;
            Plugin.Logger.LogInfo($"Donor '{name}': loaded in {a.LoadSeconds:0.0} s, kept {a.Layers?.Length ?? 0} ground layers, {a.TreePrefabs.Count} tree types, " +
                                  $"{a.Details.Count} grass types; {a.Notes}; unloading. Handler {a.HandlerMs:0} ms.");
        }

        private static void Keep(UnityEngine.Object o) => o.hideFlags |= HideFlags.DontUnloadUnusedAsset;

        /// <summary>
        /// Puts the donor's ground layers and tree types on a template tile. Its grass types replace the template's when the
        /// donor has any; otherwise the template's grass is cleared later. The template's terrain shader draws the layers
        /// (Defence: HDRP/TerrainLit).
        /// </summary>
        public static bool ApplyTo(Terrain t, Assets a)
        {
            var td = t.terrainData;
            if (a.Layers != null && a.Layers.Length > 0) td.terrainLayers = a.Layers;
            var protos = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TreePrototype>(a.TreePrefabs.Count);
            for (int i = 0; i < a.TreePrefabs.Count; i++) protos[i] = new TreePrototype { prefab = a.TreePrefabs[i] };
            td.treePrototypes = protos;
            if (a.Details.Count > 0)
            {
                var dps = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<DetailPrototype>(a.Details.Count);
                for (int i = 0; i < a.Details.Count; i++) dps[i] = a.Details[i].proto;
                td.detailPrototypes = dps;
            }
            td.RefreshPrototypes();
            return true;
        }
    }
}
