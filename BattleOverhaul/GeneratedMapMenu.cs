using System;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket;
using Sprocket.CustomBattles;
using Sprocket.SceneManagement;
using Sprocket.UI;
using Il2CppInterop.Runtime;

namespace BattleOverhaul
{
    /// <summary>
    /// "Generated terrain" in the custom battle map list. The entry has its own map identifier, so the dropdown shows it
    /// as selected and the saved setup remembers it; loading that identifier loads the template scene (sky, lighting,
    /// ground textures, spawns, game modes), and GeneratedMap swaps the terrain in.
    /// </summary>
    internal static class GeneratedMapMenu
    {
        public const string Label = "Generated terrain";
        /// <summary>Map identifier = what the dropdown shows (vanilla identifiers are the display names too).</summary>
        public const string Id = Label;

        /// <summary>The scene being loaded was requested as the generated map (consumed by GeneratedMap).</summary>
        public static bool Chosen;

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(MapConfigurator), nameof(MapConfigurator.Initiate)),
                postfix: new HarmonyMethod(typeof(GeneratedMapMenu), nameof(InitiatePostfix)));
            h.Patch(AccessTools.Method(typeof(SceneDatabase), nameof(SceneDatabase.TryGet)),
                prefix: new HarmonyMethod(typeof(GeneratedMapMenu), nameof(TryGetPrefix)));
            h.Patch(AccessTools.Method(typeof(MapConfigurator), nameof(MapConfigurator.DrawGUI)),
                postfix: new HarmonyMethod(typeof(GeneratedMapMenu), nameof(DrawGUIPostfix)));
            h.Patch(AccessTools.Method(typeof(DynamicGUI.DynamicGUILayout), nameof(DynamicGUI.DynamicGUILayout.Clear)),
                prefix: new HarmonyMethod(typeof(GeneratedMapMenu), nameof(ClearPrefix)));
        }

        /// <summary>A fresh terrain every time the custom battle screen is entered (type a seed to replay one). Not for debug
        /// auto-starts, which test a fixed seed.</summary>
        private static void NewSeed()
        {
#if PLAYTEST
            if (Plugin.AutoStartBattle.Value) return;
#endif
            Plugin.GenSeed.Value = new Random().Next(1, 1000000);
            Plugin.Logger.LogInfo($"Generated terrain: new seed {Plugin.GenSeed.Value}");
        }

        private static void InitiatePostfix(MapConfigurator __instance)
        {
            NewSeed();
            InitiatePostfixBody(__instance);
        }

        private static void InitiatePostfixBody(MapConfigurator __instance)
        {
            try
            {
                var maps = __instance.maps;
                if (maps == null) return;
                MapInfo template = null;
                for (int i = 0; i < maps.Length; i++)
                {
                    var m = maps[i];
                    if (m?.Config?.Identifier == Id) return; // already added
                    if (template == null && string.Equals(m?.Config?.Identifier, Plugin.TemplateScene, StringComparison.OrdinalIgnoreCase)) template = m;
                }
                if (template == null)
                {
                    Plugin.Logger.LogWarning($"Generated terrain: template map '{Plugin.TemplateScene}' is not in the custom battle list; entry not added.");
                    return;
                }

                var tc = template.Config;
                var cfg = new MapConfig
                {
                    Identifier = Id,
                    Order = tc.Order + 1,
                    ScenarioSplashPath = tc.ScenarioSplashPath,
                    CustomBattleSplashPath = tc.CustomBattleSplashPath,
                    TeamCount = tc.TeamCount,
                    TeamSpawnsSupported = tc.TeamSpawnsSupported,
                    DynamicTimeOfDay = tc.DynamicTimeOfDay,
                    DynamicClouds = tc.DynamicClouds,
                    DynamicFog = tc.DynamicFog,
                    Deathmatch = true,
                    Scenario = false,
                };
                var tl = template.Localization;
                var loc = new MapLocalization
                {
                    Identifier = Id,
                    Name = Label,
                    Description = tl?.Description ?? "",
                    Objectives = tl?.Objectives,
                    FailConditions = tl?.FailConditions,
                    Tags = tl?.Tags,
                };
                var entry = new MapInfo { Localization = loc, Config = cfg };

                var grown = new Il2CppReferenceArray<MapInfo>(maps.Length + 1);
                for (int i = 0; i < maps.Length; i++) grown[i] = maps[i];
                grown[maps.Length] = entry;
                __instance.maps = grown;

                // mapNames holds what the dropdown matches against BattleConfig.MapName (identifiers) - log to be sure.
                var names = __instance.mapNames;
                string held = "";
                if (names != null)
                {
                    for (int i = 0; i < names.Count; i++) held += (i > 0 ? ", " : "") + names[i];
                    names.Add(Id);
                }
                Plugin.Logger.LogInfo($"Generated terrain: added to the custom battle map list (template {tc.Identifier}); map names were [{held}].");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Generated terrain menu entry failed: {e}"); }
        }

        private static Il2CppSystem.Action<float> onRelief, onHills, onArea, onRoads;
        private static UnityEngine.Events.UnityAction<string> onSeed;
        private static UnityEngine.Events.UnityAction<int> onBiome;
        private static UnityEngine.Events.UnityAction<int> onSpawns;
        private static Il2CppSystem.Action<float> onSpawnDist, onGrassDist, onGrassDensity, onFog;
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<string> spawnOptions;
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<string> biomeOptions;
        private static MapConfigurator lastPanel;

        /// <summary>Seed and hill rows under Map / Clouds / Fog while "Generated terrain" is the chosen map.</summary>
        private static void DrawGUIPostfix(MapConfigurator __instance, IGUILayout layout)
        {
            try
            {
                if (layout == null || __instance.displayedDef?.Config?.Identifier != Id) return;
                lastPanel = __instance;
                if (onSeed == null)
                {
                    onSeed = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<string>>(new Action<string>(s =>
                    {
                        s = (s ?? "").Trim();
                        Plugin.GenSeed.Value = int.TryParse(s, out int v) && v > 0 ? v : 0;
                    }));
                    onRelief = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GenRelief.Value = MathF.Round(v)));
                    onHills = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GenFeatureSize.Value = MathF.Round(v / 10f) * 10f));
                    onArea = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GenArea.Value = MathF.Round(v / 250f) * 250f));
                    onRoads = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GenRoadDensity.Value = MathF.Round(v / 25f) * 0.25f));
                    onBiome = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i =>
                    {
                        if (i >= 0 && i < Plugin.Biomes.Length) Plugin.GenBiome.Value = Plugin.Biomes[i];
                        Repaint();
                    }));
                    var list = new Il2CppSystem.Collections.Generic.List<string>();
                    foreach (var b in Plugin.Biomes) list.Add(b);
                    biomeOptions = new Il2CppSystem.Collections.Generic.IReadOnlyList<string>(list.Pointer);
                    onSpawns = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i =>
                    {
                        if (i >= 0 && i < CustomSpawns.Layouts.Length) Plugin.GenSpawns.Value = CustomSpawns.Layouts[i];
                        Repaint();
                    }));
                    onGrassDist = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GrassDistance.Value = MathF.Round(v / 50f) * 50f));
                    onGrassDensity = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GrassDensity.Value = MathF.Round(v / 25f) * 0.25f));
                    onFog = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.FogDistance.Value = MathF.Round(v / 250f) * 250f));
                    onSpawnDist = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GenSpawnDistance.Value = MathF.Round(v / 50f) * 50f));
                    var sl = new Il2CppSystem.Collections.Generic.List<string>();
                    foreach (var b in CustomSpawns.Layouts) sl.Add(b);
                    spawnOptions = new Il2CppSystem.Collections.Generic.IReadOnlyList<string>(sl.Pointer);
                }
                var d = new IGUIElementDrawer(layout.Pointer);
                var dl = layout.TryCast<DynamicGUI.DynamicGUILayout>();
                d.Dropdown("Biome", biomeOptions, Math.Max(0, Array.FindIndex(Plugin.Biomes, b => b.Equals(Plugin.GenBiome.Value, StringComparison.OrdinalIgnoreCase))), onBiome,
                    "Meadow and East Germany share the land. East Germany adds our ground textures, trees, grass, houses and road props.");
                int seed = Plugin.GenSeed.Value;
                d.InputField("Seed", seed > 0 ? seed.ToString() : "", onSeed);
                Tip(dl, "Seed", "Same seed, same map. Empty: a new map each time.");
                d.Slider("Map size (m)", (int)Math.Clamp(Plugin.GenArea.Value, 2000f, 6000f), 2000, 6000, onArea);
                Tip(dl, "Map size", LoadTimes());
                d.Slider("Relief (m)", (int)Math.Clamp(Plugin.GenRelief.Value, 10f, 80f), 10, 80, onRelief);
                Tip(dl, "Relief", "Height from the lowest valley to the highest ridge.");
                d.Slider("Hill size (m)", (int)Math.Clamp(Plugin.GenFeatureSize.Value, 150f, 1000f), 150, 1000, onHills);
                Tip(dl, "Hill size", "Width of the largest hills. Small: tight, broken ground. Large: broad swells.");
                d.Slider("Road density (%)", (int)Math.Clamp(MathF.Round(Plugin.GenRoadDensity.Value * 100f), 25f, 200f), 25, 200, onRoads);
                Tip(dl, "Road density", "Number of roads and woodland paths. Streams and creeks are not affected.");
                d.Slider("Fog distance (m)", (int)Math.Clamp(Plugin.FogDistance.Value, 500f, 15000f), 500, 15000, onFog);
                Tip(dl, "Fog distance", "How far you can see through the haze.");
                int spawnIdx = Math.Max(0, Array.FindIndex(CustomSpawns.Layouts, b => b.Equals(Plugin.GenSpawns.Value, StringComparison.OrdinalIgnoreCase)));
                d.Dropdown("Spawns", spawnOptions, spawnIdx, onSpawns, "Map: the template's own spawn points. Others place the teams on the generated land.");
                if (spawnIdx > 0)
                {
                    int maxDist = (int)Math.Max(300f, Plugin.GenArea.Value - 200f);
                    float dist = Plugin.GenSpawnDistance.Value > 0f ? Plugin.GenSpawnDistance.Value : maxDist * 0.85f;
                    d.Slider("Spawn distance (m)", (int)Math.Clamp(dist, 200f, maxDist), 200, maxDist, onSpawnDist);
                    Tip(dl, "Spawn distance", "Distance between the two teams' starting points.");
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Generated terrain panel failed: {e.Message}"); }
        }

        /// <summary>Tooltips we put on the panel's elements: taken off again when the panel clears, so a reused element
        /// elsewhere does not keep one.</summary>
        private static readonly System.Collections.Generic.List<Tooltiped> tips = new();

        /// <summary>The game's tooltip on the element just drawn (its sliders and input fields take no tooltip of their own).</summary>
        private static void Tip(DynamicGUI.DynamicGUILayout dl, string header, string body)
        {
            try
            {
                var els = dl?.activeElements;
                if (els == null || els.Count == 0) return;
                var go = els[els.Count - 1]?.gameObject;
                if (go == null) return;
                var t = go.GetComponent<Tooltiped>();
                if (t == null) { t = go.AddComponent<Tooltiped>(); tips.Add(t); }
                t.header = header;
                t.message = body;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Map panel tooltip: {e.Message}"); }
        }

        /// <summary>Running from the scene request to the end of generation: the battle's load time.</summary>
        internal static System.Diagnostics.Stopwatch LoadClock;

        /// <summary>Measured load per biome: the size-independent part plus generation per km2, averaged over battles.</summary>
        internal static void RecordLoad(double genSeconds, float areaM)
        {
            if (LoadClock == null) return;
            double all = LoadClock.Elapsed.TotalSeconds; LoadClock = null;
            float km2 = areaM * areaM / 1e6f;
            if (km2 <= 0f || genSeconds <= 0 || all < genSeconds) return;
            float fix = (float)(all - genSeconds), per = (float)(genSeconds / km2);
            string biome = (Plugin.GenBiome.Value ?? "").Trim();
            var times = ReadLoadTimes();
            if (times.TryGetValue(biome, out var old) && old.per > 0f) { fix = (old.fix + fix) * 0.5f; per = (old.per + per) * 0.5f; }
            times[biome] = (fix, per);
            var parts = new System.Collections.Generic.List<string>();
            foreach (var kv in times) parts.Add(FormattableString.Invariant($"{kv.Key}={kv.Value.fix:0.##}/{kv.Value.per:0.###}"));
            Plugin.GenLoadTimes.Value = string.Join("; ", parts);
            Plugin.Logger.LogInfo($"Generated map load ({biome}): {all:0.0} s ({all - genSeconds:0.0} s scene, {genSeconds:0.0} s generation for {km2:0.0} km2)");
        }

        private static System.Collections.Generic.Dictionary<string, (float fix, float per)> ReadLoadTimes()
        {
            var d = new System.Collections.Generic.Dictionary<string, (float fix, float per)>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (Plugin.GenLoadTimes.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('='); if (eq <= 0) continue;
                var v = part.Substring(eq + 1).Split('/');
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (v.Length == 2 && float.TryParse(v[0], System.Globalization.NumberStyles.Float, inv, out float f) && float.TryParse(v[1], System.Globalization.NumberStyles.Float, inv, out float p))
                    d[part.Substring(0, eq).Trim()] = (f, p);
            }
            return d;
        }

        private static string LoadTimes()
        {
            string biome = (Plugin.GenBiome.Value ?? "").Trim();
            if (!ReadLoadTimes().TryGetValue(biome, out var t) || t.per <= 0f) return $"Load time for {biome}: measured after its first battle.";
            string At(float km) { int s = (int)MathF.Round(t.fix + t.per * km * km); return s < 60 ? $"{s} s" : $"{s / 60} min {s % 60:00} s"; }
            return $"Load time for {biome}, about: 2 km {At(2f)}, 4 km {At(4f)}, 6 km {At(6f)}.";
        }

        private static void ClearPrefix()
        {
            foreach (var t in tips) try { if (t != null) UnityEngine.Object.DestroyImmediate(t); } catch { } // now: the panel may redraw the same elements this frame
            tips.Clear();
        }

        private static void Repaint()
        {
            try { if (lastPanel != null) lastPanel.GUIRepaint = true; } catch { }
        }

        /// <summary>Scene lookup by name: our identifier resolves to the template scene.</summary>
        private static void TryGetPrefix(ref string sceneName)
        {
            if (sceneName != Id) return;
            Chosen = true;
            sceneName = Plugin.TemplateScene;
            LoadClock = System.Diagnostics.Stopwatch.StartNew();
            Plugin.Logger.LogInfo($"Generated terrain: loading template scene '{sceneName}'.");
            // Queued now, ahead of the battle scene, so it is loaded and put away before the battle initiates.
            try { Donor.Begin(Donor.SceneFor(Plugin.GenBiome.Value), sceneName); } catch (Exception e) { Plugin.Logger.LogWarning($"Donor: {e.Message}"); }
        }
    }
}
