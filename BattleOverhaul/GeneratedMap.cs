using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.GameControl;
using Sprocket.Spawning;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Replaces the template map's terrain with a seeded noise heightmap as the battle scene initiates: before the game
    /// mode snapshots the scene (SceneResetter) and before vehicles spawn. Spawn points keep their places and get
    /// flat ground; the navmesh is rebuilt from the new terrain (the map's bake no longer matches it).
    /// </summary>
    internal static unsafe class GeneratedMap
    {
        public static int LastSeed;
        public static bool Active;

        [StructLayout(LayoutKind.Sequential)]
        private struct ManagedSpanWrapper { public IntPtr Begin; public int Length; }

        private static delegate* unmanaged<IntPtr, int, int, int, int, ManagedSpanWrapper*, void> setHeights;

        public static void Patch(Harmony h)
        {
            var m = AccessTools.Method(typeof(GameController), nameof(GameController.Initiate));
            h.Patch(m, prefix: new HarmonyMethod(typeof(GeneratedMap), nameof(Prefix)));
        }

        private static void Prefix(GameController __instance)
        {
            Active = false;
            try { TerrainRestore.RestoreAll("before the next battle"); } catch { }
            try { TileGrid.Release(); } catch { }
            Roads.Current = null; Ways.Current = null;
            Structures.Reset();
            Regions.Current = null;
            SlopeNav.Blockers.Clear();
            SlopeNav.ForestBlocks.Clear();
            SlopeNav.AreaOverride = null;
            bool chosen = GeneratedMapMenu.Chosen;
            GeneratedMapMenu.Chosen = false; // one load per request
            try
            {
                string scene = __instance.gameObject.scene.name;
                if (!Wanted(scene, chosen)) return;
                Apply(scene);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Generated map failed, the normal map is used: {e}"); }
        }

        /// <summary>Generation is requested for this scene (set by the menu option or the debug config).</summary>
        private static bool Wanted(string scene, bool chosen)
        {
            if (!string.Equals(scene, Plugin.TemplateScene, StringComparison.OrdinalIgnoreCase)) return false;
            if (chosen || Plugin.GenEnabled.Value) return true;
            return false;
        }

        private static void Apply(string scene)
        {
            var total = Stopwatch.StartNew();
            var laps = new List<string>(); long lapAt = 0;
            void Lap(string what) { long now = total.ElapsedMilliseconds; laps.Add($"{what} {now - lapAt}"); lapAt = now; }
            int seed = Plugin.GenSeed.Value != 0 ? Plugin.GenSeed.Value : (Environment.TickCount & 0x7FFFFFFF) % 1000000 + 1;
            LastSeed = seed;
            var gen = new MapGen(seed, Plugin.GenRelief.Value, Plugin.GenFeatureSize.Value);

            // MapMagic (Dunes, Ambush, Defence) could regenerate its tiles over ours.
            int mm = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MonoBehaviour>()))
            {
                var b = o.TryCast<MonoBehaviour>();
                if (b == null) continue;
                string tn = b.GetIl2CppType().FullName;
                if (tn.StartsWith("MapMagic", StringComparison.Ordinal) && b.enabled) { b.enabled = false; mm++; }
            }

            var terrains = new List<Terrain>();
            foreach (var t in Terrain.activeTerrains) if (t != null && t.terrainData != null) terrains.Add(t);
            if (terrains.Count == 0) { Plugin.Logger.LogWarning("Generated map: no terrain in the scene."); return; }
            if (!Skip("survey")) try { TemplateSurvey.Log(scene, terrains); } catch (Exception e) { Plugin.Logger.LogWarning($"Template survey failed: {e.Message}"); }

            // Spawn points: remember their height above the old ground (before the battle area moves them), flatten around them.
            var spawnRecords = new List<(Transform t, float offset)>();
            var spawnXZ = new List<(float, float)>();
            foreach (var o in AllSpawnLocators())
            {
                var loc = o.TryCast<SpawnLocator>();
                if (loc == null) continue;
                var tr = loc.transform;
                for (int i = 0; i < tr.childCount; i++)
                {
                    var c = tr.GetChild(i);
                    var p = c.position;
                    float ground = GroundAt(terrains, p.x, p.z, out bool on) ;
                    float off = on ? Mathf.Clamp(p.y - ground, 0f, 5f) : 1f;
                    spawnRecords.Add((c, off));
                    spawnXZ.Add((p.x, p.z));
                }
            }
            if (!Skip("props")) try { TemplateProps.Hide(); } catch (Exception e) { Plugin.Logger.LogWarning($"Template props: {e.Message}"); }
            // Larger than the template's terrain: grow the tile grid first (cloned tiles), then size the border on it.
            if (!Skip("area") && !Skip("grid") && BattleArea.Border(out float bcx, out float bcz, out float bth))
                try { TileGrid.Cover(terrains, bcx, bcz, Plugin.GenArea.Value * 0.5f); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Tile grid: {e.Message}"); }
            (float x0, float z0, float x1, float z1)? battle = null;
            if (!Skip("area")) try { battle = BattleArea.Resize(float.MaxValue, MainArea(terrains)); } catch (Exception e) { Plugin.Logger.LogWarning($"Battle area: {e.Message}"); } // the border at the terrain's edge: no invisible walls inside the land
            MoveOrders.Setup(battle, LastSeed);
            if (battle.HasValue) BattleArea.EnableColliders(terrains, battle.Value);
            SlopeNav.AreaOverride = battle.HasValue ? (battle.Value.x0 - 60f, battle.Value.z0 - 60f, battle.Value.x1 + 60f, battle.Value.z1 + 60f) : null;
            // Team spawns: our own layout, or the map's (moved by the battle area). Only the team points get plateaus and road nodes.
            List<(float x, float z)> teamPoints = null;
            string spawnReport = "skipped";
            Lap("setup");
            if (!Skip("spawns")) try { teamPoints = CustomSpawns.Place(gen, battle ?? MainArea(terrains), seed, out spawnReport); } catch (Exception e) { spawnReport = "failed: " + e.Message; }
            Plugin.Logger.LogInfo($"Generated spawns: {spawnReport}");
            // The battle area moved the spawn groups: their flattened plateaus go where they now stand.
            spawnXZ.Clear();
            if (teamPoints != null && teamPoints.Count > 0) foreach (var p in teamPoints) spawnXZ.Add((p.x, p.z));
            else foreach (var (c, _) in spawnRecords) spawnXZ.Add((c.position.x, c.position.z));
            gen.SetSpawns(spawnXZ.ToArray());
            Dressing.TreeClear = spawnXZ;
            var area = MainArea(terrains);
            gen.Normalize(area.x0, area.z0, area.x1, area.z1);

            // Roads: laid on the base terrain, then levelled into it by gen.Height.
            string roadReport = "off";
            if (Plugin.GenRoads.Value && !Skip("roads"))
                try
                {
                    var rsw = System.Diagnostics.Stopwatch.StartNew();
                    gen.Roads = Roads.Build(gen, battle ?? area, spawnXZ, new System.Random(seed * 31 + 5), out roadReport);
                    Roads.Current = gen.Roads;
                    if (gen.Roads != null && !Skip("pulloffs")) roadReport += "; " + gen.Roads.PlanPulloffs(new System.Random(seed * 13 + 7));
                    roadReport += $"; {rsw.Elapsed.TotalMilliseconds:0} ms";
                }
                catch (Exception e) { roadReport = "failed: " + e.Message; gen.Roads = null; }
            Plugin.Logger.LogInfo($"Generated roads: {roadReport}");
            Lap("spawns+roads");

            // New height range: base just above the highest tile origin, room for the full relief on every tile.
            float baseY = float.MinValue;
            foreach (var t in terrains) baseY = Math.Max(baseY, t.transform.position.y);
            baseY += 1f;
            if (gen.Roads != null) gen.Roads.BaseY = baseY;
            Dressing.RoadTiles = 0; Dressing.TintedTiles = 0; Dressing.TintCount = 0; GrassTint.Reset(); Dressing.LayerNames.Clear();

            if (!ResolveSetHeights()) return;
            // Sprocket's BRG renderer (trees, grass) registers each tile on enable; a height change under a live registration
            // stops the whole scene rendering (Railway). Unregister while writing, register again afterwards.
            var brg = FindBrg();
            if (!Skip("brg")) SetBrg(brg, false);
            long samples = 0;
            var rng = new System.Random(seed * 7919 + 17);
            foreach (var t in terrains) TerrainRestore.Remember(t.terrainData); // all originals first: grass density is read from them

            // Biome: normally the template IS the biome's own map (its ground, trees, grass, sky and lighting match). With the
            // debug template override, the biome's map is a donor: its ground layers, tree and grass types go onto the tiles.
            string biome = Plugin.BaseBiome(Plugin.GenBiome.Value);
            OurAssets = Plugin.IsEastGermany(Plugin.GenBiome.Value);
            string donorScene = Donor.SceneFor(biome);
            Dressing.Ground = Dressing.RolesFor(biome);
            bool donorUsed = false, clearGrass = false;
            if (donorScene != null && !donorScene.Equals(scene, StringComparison.OrdinalIgnoreCase) && !Skip("dress"))
            {
                if (Donor.TryGet(donorScene, out var da))
                {
                    foreach (var t in terrains) Donor.ApplyTo(t, da);
                    donorUsed = true;
                    clearGrass = da.Details.Count == 0;
                    Plugin.Logger.LogInfo($"Biome {biome}: '{donorScene}' ground, trees{(clearGrass ? ", no grass" : " and grass")} on {terrains.Count} tiles (template '{scene}' keeps its own sky and lighting).");
                }
                else Plugin.Logger.LogWarning($"Biome {biome}: '{donorScene}' assets are not loaded; the template's own look is used.");
            }
            if (!donorUsed) Dressing.Ground = Dressing.RolesMatching(terrains[0].terrainData, Dressing.Ground);
            clearGrass |= Dressing.Ground.NoGrass;

            // Minibiomes: regions with their own tree cover, grass and ground mix.
            Regions.Current = null;
            if (Plugin.GenMiniBiomes.Value && !Skip("regions"))
                try
                {
                    var msw = System.Diagnostics.Stopwatch.StartNew();
                    float rx0 = float.MaxValue, rz0 = float.MaxValue, rx1 = float.MinValue, rz1 = float.MinValue;
                    foreach (var t in terrains) { var tp0 = t.transform.position; var ts = t.terrainData.size; rx0 = Math.Min(rx0, tp0.x); rz0 = Math.Min(rz0, tp0.z); rx1 = Math.Max(rx1, tp0.x + ts.x); rz1 = Math.Max(rz1, tp0.z + ts.z); }
                    Farmland.Setup(seed, gen);
                    var reg = Regions.Build(biome, Plugin.GenMiniBiomeSize.Value, seed, gen, battle ?? area);
                    if (reg != null) { reg.Prepare((rx0, rz0, rx1, rz1)); Regions.Current = reg; }
                    Plugin.Logger.LogInfo($"Minibiomes: {(reg == null ? "none for " + biome : reg.Summary())}; {msw.Elapsed.TotalMilliseconds:0} ms");
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Minibiomes: {e.Message}"); }
            // Paths, creeks and streams: after the minibiomes (paths seek the woods), before any height is written.
            Ways.Current = null; gen.Ways = null;
            if (Plugin.GenRoads.Value && !Skip("ways"))
                try
                {
                    var wsw = System.Diagnostics.Stopwatch.StartNew();
                    var ways = Ways.Build(gen, gen.Roads, battle ?? area, spawnXZ, new System.Random(seed * 41 + 9), out string waysReport);
                    ways.BaseY = baseY; gen.Ways = ways; Ways.Current = ways;
                    Plugin.Logger.LogInfo($"Generated ways: {waysReport}; {wsw.Elapsed.TotalMilliseconds:0} ms");
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Generated ways: {e}"); }
            Lap("regions+ways");
            if (Skip("texdump")) try { GroundTextures.Dump(terrains); } catch (Exception e) { Plugin.Logger.LogWarning($"Ground dump: {e.Message}"); }
            if (OurAssets && Plugin.GenGround.Value && !Skip("ground"))
                try { GroundTextures.Apply(terrains, biome); if (GroundTextures.Report.Length > 0) Plugin.Logger.LogInfo($"Ground textures: {GroundTextures.Report}"); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Ground textures: {e.Message}"); }
            int roadLayersAdded = gen.Roads != null && !Skip("dress") ? Dressing.AddRoadLayers(terrains) : 0;
            // Asset folder: plan placements now (their pads go into the heights written below).
            Lap("ground textures");
            Structures.Reset();
            if (OurAssets && Plugin.GenStructures.Value && !Skip("structures"))
                try { Structures.Plan(gen, battle ?? area, spawnXZ, biome, seed); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Structures: plan failed: {e.Message}"); }

            var grassDensity = !clearGrass && terrains.Exists(x => Dressing.HasMeadowLayers(x.terrainData)) && !Skip("dress") ? Dressing.GrassDensities(terrains) : new Dictionary<string, (int density, float cover)>();
            int grassTiles = 0;
            int painted = 0, planted = 0, treeTiles = 0;
            Dressing.BushCount = Dressing.HedgeSpots = Dressing.HedgeCount = Dressing.ConiferCount = 0;
            bool meadow = false;
            foreach (var t in terrains) if (Dressing.HasMeadowLayers(t.terrainData)) meadow = true;
            Lap("structures plan");
            int normalsRebuilt = 0;
            var tsw = new Stopwatch(); long tH = 0, tN = 0, tP = 0, tG = 0, tT = 0; void T(ref long acc) { acc += tsw.ElapsedMilliseconds; tsw.Restart(); }
            PerPixelNormals.Reset();
            if (!Skip("normals")) try { PerPixelNormals.Calibrate(terrains); } catch (Exception e) { PerPixelNormals.Report = "per-pixel normals: " + e.Message; }
            foreach (var t in terrains)
            {
                // Written in place: Sprocket's BRG renderer caches each tile's TerrainData, so a swapped-in copy is not
                // drawn (Railway). The originals are kept and written back when the battle ends (TerrainRestore).
                var td = t.terrainData;
                TerrainRestore.Remember(td);
                var tp = t.transform.position;
                var size = td.size;
                // Finer heightmap (Terrain detail): the ditches and road shoulders are a few metres wide, too narrow for 2 m cells.
                T(ref tT); // the previous tile's trees
                int wantRes = Plugin.TerrainDetail.Value;
                if (!Skip("hires") && wantRes > td.heightmapResolution) { var keep = td.size; td.heightmapResolution = wantRes; td.size = keep; size = keep; }
                // Ground paint follows: 1 m texels (512 on a 1 km tile is ~2 m, which blurs road edges and ditches).
                if (!Skip("hires") && meadow && wantRes > 1000 && td.alphamapResolution < 1024 && TerrainRestore.Has(td).alpha && Dressing.HasMeadowLayers(td)) { var keep = td.size; td.alphamapResolution = 1024; td.size = keep; }
                float needY = baseY + gen.Relief * 1.25f + 5f - tp.y;
                if (!Skip("size") && size.y < needY) { size = new Vector3(size.x, needY, size.z); td.size = size; }
                int res = td.heightmapResolution;
                var heights = new float[res * res];
                for (int z = 0; z < res; z++)
                {
                    float wz = tp.z + size.z * z / (res - 1);
                    for (int x = 0; x < res; x++)
                    {
                        float wx = tp.x + size.x * x / (res - 1);
                        float h = baseY + gen.Height(wx, wz);
                        heights[z * res + x] = Mathf.Clamp01((h - tp.y) / size.y);
                    }
                }
                if (Skip("same")) heights = TerrainRestore.Original(td) ?? heights; // debug: rewrite the original heights
                if (!Skip("heights")) SetHeights(td, heights, res);
                T(ref tH);
                if (!Skip("normals")) try { if (PerPixelNormals.Rebuild(t, heights, res, size)) normalsRebuilt++; } catch (Exception e) { PerPixelNormals.Report += "; " + e.Message; }
                T(ref tN);
                samples += heights.Length;
                if (meadow && !Skip("dress"))
                {
                    var saved = TerrainRestore.Has(td);
                    if (saved.alpha && Dressing.PaintMeadow(gen, t, heights, res)) painted++;
                    T(ref tP);
                    if (saved.details && clearGrass) Dressing.ClearGrass(td);
                    else if (saved.details && Dressing.PaintGrass(gen, t, heights, res, grassDensity, rng)) grassTiles++;
                    T(ref tG);
                    if (OurAssets && saved.trees && !Skip("ourtrees")) try { TreeAssets.Add(t); } catch (Exception e) { Plugin.Logger.LogWarning("Generated map trees: " + e.Message); }
                    if (saved.trees) { int n = Dressing.PlantTrees(gen, t, heights, res, spawnXZ, area, SlopeNav.Blockers, rng); if (n >= 0) { planted += n; treeTiles++; } }
                }
            }
            if (meadow && !Skip("dress") && !Skip("interior") && Plugin.ForestInterior.Value) try { var fi = Dressing.ForestInterior(terrains); Plugin.Logger.LogInfo($"Forest interior: {fi.swapped} of {fi.total} trees deep in woodland use the cheaper LOD set"); } catch (Exception e) { Plugin.Logger.LogWarning("Forest interior: " + e.Message); }
            if (meadow && !Skip("dress") && !Skip("forestnav") && Plugin.ForestNavBlock.Value) try { int before = SlopeNav.Blockers.Count; float ha = Dressing.ForestNav(terrains, Roads.Current); Plugin.Logger.LogInfo($"Forest nav: {ha:0.0} ha of dense forest not walkable in {SlopeNav.ForestBlocks.Count} boxes, trunk blockers {before} -> {SlopeNav.Blockers.Count}"); } catch (Exception e) { Plugin.Logger.LogWarning("Forest nav: " + e.Message); }
            T(ref tT); Lap($"tiles (heights {tH}, normals {tN}, paint {tP}, grass {tG}, trees and forest {tT})");
            TerrainRestore.Arm();
            if (!Skip("brg")) SetBrg(brg, true);
            try { Structures.Spawn(gen, baseY); } catch (Exception e) { Plugin.Logger.LogWarning($"Structures: {e.Message}"); }
            Lap("structures spawn");
            if (Ways.Current != null) try { var wroot = new GameObject("BattleOverhaul streams"); Plugin.Logger.LogInfo($"Generated ways: {Ways.Current.SpawnWater(gen, baseY, gen.Roads, wroot.transform)} stream water surfaces; {Ways.FlowNote}"); Surfaces.Begin(); Plugin.Logger.LogInfo("Generated ways: " + Surfaces.Report); } catch (Exception e) { Plugin.Logger.LogWarning($"Stream water: {e}"); }
            if (OurAssets && Plugin.GenStructures.Value && !Skip("roadprops")) try { RoadProps.Spawn(gen, baseY, biome, terrains, new System.Random(seed * 17 + 3)); } catch (Exception e) { Plugin.Logger.LogWarning($"Road props: {e}"); }
            Lap("water+road props");
            try { Plugin.Logger.LogInfo("Terrain look: " + TerrainLook.Describe(terrains.Count > 0 ? terrains[0] : null)); } catch (Exception e) { Plugin.Logger.LogWarning("Terrain look: " + e.Message); }
            try { var mats = new HashSet<string>(); foreach (var t in terrains) mats.Add($"{t.materialTemplate?.name}|{t.materialTemplate?.shader?.name}|layers {t.terrainData.terrainLayers?.Length}"); Plugin.Logger.LogInfo("Terrain materials: " + string.Join("; ", mats)); } catch (Exception e) { Plugin.Logger.LogWarning("Terrain materials: " + e.Message); }
            Plugin.Logger.LogInfo($"Generated map filtering: anisotropic {QualitySettings.anisotropicFiltering}, mip bias/limit {QualitySettings.globalTextureMipmapLimit}, streaming {QualitySettings.streamingMipmapsActive}");
            try { SunBearing.Apply(LastSeed); Plugin.Logger.LogInfo("Generated map " + SunBearing.Report); } catch (Exception e) { Plugin.Logger.LogWarning("Sun: " + e.Message); }
            try { Haze.Apply(); Plugin.Logger.LogInfo("Generated map " + Haze.Report); } catch (Exception e) { Plugin.Logger.LogWarning("Fog: " + e.Message); }
            try { GrassDistance.Apply(terrains); Plugin.Logger.LogInfo("Generated map " + GrassDistance.Report); } catch (Exception e) { Plugin.Logger.LogWarning("Grass distance: " + e.Message); }
            GrassGraphics.ApplyShadows(); Plugin.Logger.LogInfo("Generated map " + GrassGraphics.Report);
            if (OurAssets && Plugin.GenRoadDecals.Value && !Skip("roaddecals")) { try { RoadDecals.Build(gen, baseY, biome, terrains); } catch (Exception e) { RoadDecals.Report = e.ToString(); } Plugin.Logger.LogInfo("Road decals: " + RoadDecals.Report); }
            Lap("look+decals");
            if (Structures.Report.Length > 0) Plugin.Logger.LogInfo($"Structures: {Structures.Report}");

            // Reseat the spawn points on the new ground.
            foreach (var (tr, off) in spawnRecords)
            {
                var p = tr.position;
                tr.position = new Vector3(p.x, baseY + gen.Height(p.x, p.z) + off, p.z);
            }

            try { WritePreview(gen, terrains, spawnXZ); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Generated map: preview not written: {e.Message}"); }

            Lap("spawns+preview");
            Plugin.Logger.LogInfo("Generated map steps (ms): " + string.Join(", ", laps));
            try { GeneratedMapMenu.RecordLoad(total.Elapsed.TotalSeconds, Plugin.GenArea.Value); } catch (Exception e) { Plugin.Logger.LogWarning("Load time: " + e.Message); }
            Active = true;
            Plugin.Logger.LogInfo($"Generated map on '{scene}': seed {seed}, relief {gen.Relief:0} m, hills {gen.FeatureSize:0} m; " +
                                  $"{terrains.Count} terrain tiles ({samples} samples), {spawnRecords.Count} spawn points flattened and reseated, " +
                                  $"{mm} MapMagic components disabled; {total.Elapsed.TotalMilliseconds:0} ms");

            // The map's baked navmesh describes the old terrain: build ours now, before any AI asks for a path.
            int obstacles = meadow && !Skip("dress") ? Dressing.ClearTreeObstacles() : 0;
            Plugin.Logger.LogInfo($"Generated map {PerPixelNormals.Report}; rebuilt on {normalsRebuilt} tiles.");
            if (meadow) Plugin.Logger.LogInfo($"Generated map dressing: roads painted on {Dressing.RoadTiles} tiles, road layer added to {roadLayersAdded} (layers {string.Join("; ", Dressing.LayerNames)}).");
            if (meadow) Plugin.Logger.LogInfo($"Generated map grass tint: {Dressing.TintedTiles} tiles, up to {Dressing.TintCount} tints ({string.Join("; ", GrassTint.Notes)}).");
            if (meadow) Plugin.Logger.LogInfo($"Generated map dressing: ground painted on {painted} tiles, grass on {grassTiles} tiles ({string.Join(", ", grassDensity.Select(kv => $"{kv.Key} {kv.Value.density} on {kv.Value.cover:P0}"))}), {planted} trees on {treeTiles} tiles ({SlopeNav.Blockers.Count} path blockers; {Dressing.ConiferCount} conifers, {Dressing.BushCount} bushes, hedgerows {Dressing.HedgeCount} plants on {Dressing.HedgeSpots} border spots), {obstacles} template tree obstacles off.");
            if (!Skip("nav")) SlopeRouting.BuildNow(bakeTrusted: false);
            SpawnCheck(gen, baseY, spawnRecords);
        }

        /// <summary>Every SpawnLocator in the loaded scenes, inactive ones too: on Railway one side's locators are still
        /// switched off when GameController initiates, and a locator left at the old ground height spawns its tanks
        /// under the new terrain.</summary>
        internal static List<SpawnLocator> AllSpawnLocators()
        {
            var list = new List<SpawnLocator>();
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<SpawnLocator>()))
            {
                var loc = o.TryCast<SpawnLocator>();
                if (loc != null && loc.gameObject.scene.IsValid()) list.Add(loc);
            }
            return list;
        }

        /// <summary>Debug: what a straight-down ray finds at each of the first few spawn points, against what was generated.</summary>
        internal static void GroundProbe(string when)
        {
            var sb = new System.Text.StringBuilder($"Ground probe ({when}):");
            int n = 0;
            foreach (var o in AllSpawnLocators())
            {
                var tr = o.TryCast<SpawnLocator>()?.transform;
                if (tr == null) continue;
                for (int i = 0; i < tr.childCount && n < 4; i++, n++)
                {
                    var p = tr.GetChild(i).position;
                    var t = Terrain.activeTerrain;
                    foreach (var tt in Terrain.activeTerrains) { var q = tt.transform.position; var s = tt.terrainData.size; if (p.x >= q.x && p.x < q.x + s.x && p.z >= q.z && p.z < q.z + s.z) t = tt; }
                    string hit = Physics.Raycast(new Vector3(p.x, 500f, p.z), Vector3.down, out RaycastHit h, 2000f, -1, QueryTriggerInteraction.Ignore)
                        ? $"{h.collider.GetIl2CppType().Name} '{h.collider.name}' y {h.point.y:0.0}" : "nothing";
                    var tc = t.GetComponent<TerrainCollider>();
                    sb.Append($"\n  spawn ({p.x:0}, {p.y:0.0}, {p.z:0}): ray hits {hit}; '{t.name}' SampleHeight {t.SampleHeight(p) + t.transform.position.y:0.0} size.y {t.terrainData.size.y:0.0}; collider enabled {tc?.enabled} bounds y {tc?.bounds.min.y:0.0}..{tc?.bounds.max.y:0.0}");
                }
            }
            Plugin.Logger.LogInfo(sb.ToString());
        }

        /// <summary>Each spawn point must stand on navmesh, or its AI tank can never get a path.</summary>
        private static void SpawnCheck(MapGen gen, float baseY, List<(Transform t, float offset)> spawns)
        {
            int off = 0;
            var sb = new System.Text.StringBuilder();
            foreach (var (tr, _) in spawns)
            {
                var p = tr.position;
                if (UnityEngine.AI.NavMesh.SamplePosition(p, out UnityEngine.AI.NavMeshHit h, 5f, -1) && !float.IsInfinity(h.position.x)) continue;
                off++;
                float maxSlope = 0f;
                for (int a = 0; a < 8; a++)
                    for (float r = 2f; r <= 12f; r += 2f)
                    {
                        float ang = a * Mathf.PI / 4f, dx = Mathf.Cos(ang) * r, dz = Mathf.Sin(ang) * r;
                        float h0 = gen.Height(p.x + dx - 1f, p.z + dz), h1 = gen.Height(p.x + dx + 1f, p.z + dz);
                        float h2 = gen.Height(p.x + dx, p.z + dz - 1f), h3 = gen.Height(p.x + dx, p.z + dz + 1f);
                        float s = Mathf.Atan(Mathf.Sqrt((h1 - h0) * (h1 - h0) + (h3 - h2) * (h3 - h2)) / 2f) * Mathf.Rad2Deg;
                        maxSlope = Math.Max(maxSlope, s);
                    }
                if (off <= 8) sb.Append($"\n    '{tr.parent?.name}/{tr.name}' at ({p.x:0}, {p.y:0}, {p.z:0}): ground {baseY + gen.Height(p.x, p.z):0.0}, steepest within 12 m {maxSlope:0} deg");
            }
            Plugin.Logger.LogInfo($"Generated map spawn check: {spawns.Count - off}/{spawns.Count} spawn points on navmesh{sb}");
        }

        /// <summary>
        /// Shaded top-down picture of the playable tiles (the full-resolution ones), north up, spawn points in red.
        /// Plain 24-bit BMP so nothing depends on stripped image encoders.
        /// </summary>
        // Preview tints per minibiome, in set order (Meadow: field, woodland, forest, heath).
        private static readonly (float r, float g, float b)[] RegionTint = { (0.85f, 0.85f, 0.45f), (0.55f, 0.8f, 0.45f), (0.25f, 0.5f, 0.3f), (0.8f, 0.55f, 0.35f) };

        private static void WritePreview(MapGen gen, List<Terrain> terrains, List<(float x, float z)> spawns)
        {
            var (x0, z0, x1, z1) = MainArea(terrains);
            const int W = 512;
            float span = Math.Max(x1 - x0, z1 - z0), mpp = span / W;
            int H = W;
            var h = new float[W * H];
            float lo = float.MaxValue, hi = float.MinValue;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    float v = gen.Height(x0 + (i + 0.5f) * mpp, z0 + (j + 0.5f) * mpp);
                    h[j * W + i] = v; lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                }
            int stride = (W * 3 + 3) & ~3;
            var px = new byte[stride * H];
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    float c = h[j * W + i];
                    float dx = (h[j * W + Math.Min(W - 1, i + 1)] - h[j * W + Math.Max(0, i - 1)]) / (2 * mpp);
                    float dz = (h[Math.Min(H - 1, j + 1) * W + i] - h[Math.Max(0, j - 1) * W + i]) / (2 * mpp);
                    // light from the north-west, 45 degrees up
                    float nx = -dx, nz = -dz, ny = 1f, nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    float shade = Math.Clamp((nx * -0.5f + ny * 0.707f + nz * 0.5f) / nl, 0f, 1f);
                    float elev = hi > lo ? (c - lo) / (hi - lo) : 0.5f;
                    float slope = (float)(Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180 / Math.PI);
                    float r = 0.55f + 0.35f * elev, g = 0.50f + 0.30f * elev, b = 0.35f + 0.25f * elev;
                    if (slope > 23f) { r *= 0.8f; g *= 0.7f; b *= 0.7f; }   // steeper than vanilla's walkable limit
                    if (Regions.Current != null)
                    {
                        var tint = RegionTint[Regions.Current.KindAt(x0 + (i + 0.5f) * mpp, z0 + (j + 0.5f) * mpp) % RegionTint.Length];
                        r = r * 0.55f + tint.r * 0.45f; g = g * 0.55f + tint.g * 0.45f; b = b * 0.55f + tint.b * 0.45f;
                    }
                    float k = 0.35f + 0.75f * shade;
                    int o = j * stride + i * 3; // BMP rows run bottom-up, matching +z = up (north)
                    px[o] = (byte)Math.Clamp(b * k * 255, 0, 255); px[o + 1] = (byte)Math.Clamp(g * k * 255, 0, 255); px[o + 2] = (byte)Math.Clamp(r * k * 255, 0, 255);
                }
            foreach (var (tp, _) in SlopeNav.Blockers) // generated trees
            {
                int i = (int)((tp.x - x0) / mpp), j = (int)((tp.z - z0) / mpp);
                if (i < 0 || j < 0 || i >= W || j >= H) continue;
                int o = j * stride + i * 3; px[o] = 20; px[o + 1] = 70; px[o + 2] = 25;
            }
            foreach (var (sx2, sz2, role) in Structures.Placed) // structures: purple buildings, grey rocks, brown fences, orange props
            {
                int ci = (int)((sx2 - x0) / mpp), cj = (int)((sz2 - z0) / mpp), rad = role == "building" ? 2 : 0;
                byte rr = role == "building" ? (byte)170 : role == "rock" ? (byte)150 : role == "fence" ? (byte)120 : (byte)230;
                byte gg = role == "building" ? (byte)40 : role == "rock" ? (byte)150 : role == "fence" ? (byte)80 : (byte)140;
                byte bb = role == "building" ? (byte)200 : role == "rock" ? (byte)150 : role == "fence" ? (byte)40 : (byte)30;
                for (int dj = -rad; dj <= rad; dj++)
                    for (int di = -rad; di <= rad; di++)
                    {
                        int i = ci + di, j = cj + dj;
                        if (i < 0 || j < 0 || i >= W || j >= H) continue;
                        int o = j * stride + i * 3; px[o] = bb; px[o + 1] = gg; px[o + 2] = rr;
                    }
            }
            if (Roads.Current != null) // roads: dark centrelines
                foreach (var line in Roads.Current.Lines)
                    foreach (var p in line)
                    {
                        int i = (int)((p.x - x0) / mpp), j = (int)((p.y - z0) / mpp);
                        if (i < 0 || j < 0 || i >= W || j >= H) continue;
                        int o = j * stride + i * 3; px[o] = 30; px[o + 1] = 30; px[o + 2] = 30;
                    }
            foreach (var (sx, sz) in spawns)
            {
                int ci = (int)((sx - x0) / mpp), cj = (int)((sz - z0) / mpp);
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++)
                    {
                        int i = ci + di, j = cj + dj;
                        if (i < 0 || j < 0 || i >= W || j >= H) continue;
                        int o = j * stride + i * 3; px[o] = 30; px[o + 1] = 30; px[o + 2] = 220;
                    }
            }
            string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-generated.bmp");
            using var f = new System.IO.BinaryWriter(System.IO.File.Create(path));
            f.Write((byte)'B'); f.Write((byte)'M'); f.Write(54 + px.Length); f.Write(0); f.Write(54);
            f.Write(40); f.Write(W); f.Write(H); f.Write((short)1); f.Write((short)24); f.Write(0); f.Write(px.Length);
            f.Write(2835); f.Write(2835); f.Write(0); f.Write(0);
            f.Write(px);
            Plugin.Logger.LogInfo($"Generated map preview: {path} ({span:0} m across, height {lo:0}-{hi:0} m)");
        }

        /// <summary>World rectangle of the playable tiles: those at the highest heightmap resolution (not the horizon ring).</summary>
        private static (float x0, float z0, float x1, float z1) MainArea(List<Terrain> terrains)
        {
            int maxRes = 0;
            foreach (var t in terrains) maxRes = Math.Max(maxRes, t.terrainData.heightmapResolution);
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            foreach (var t in terrains)
            {
                if (t.terrainData.heightmapResolution < maxRes) continue;
                var p = t.transform.position; var s = t.terrainData.size;
                x0 = Math.Min(x0, p.x); z0 = Math.Min(z0, p.z); x1 = Math.Max(x1, p.x + s.x); z1 = Math.Max(z1, p.z + s.z);
            }
            return (x0, z0, x1, z1);
        }

        /// <summary>Debug: every Terrain in the scene (active or not) and every enabled MeshRenderer whose bounds reach
        /// 40 m or more, with position, so stray surfaces can be found.</summary>
        internal static void TerrainCensus()
        {
            var sb = new System.Text.StringBuilder("Terrain census:");
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Terrain>()))
            {
                var t = o.TryCast<Terrain>();
                if (t == null || !t.gameObject.scene.IsValid()) continue;
                var p = t.transform.position; var s = t.terrainData != null ? t.terrainData.size : Vector3.zero;
                string path = t.name; var tr = t.transform.parent; for (int k = 0; k < 3 && tr != null; k++) { path = tr.name + "/" + path; tr = tr.parent; }
                sb.Append($"\n  T {path} active {t.gameObject.activeInHierarchy} enabled {t.enabled} draw {t.drawHeightmap} at ({p.x:0},{p.y:0},{p.z:0}) size ({s.x:0},{s.y:0},{s.z:0}) res {t.terrainData?.heightmapResolution} mat {t.materialTemplate?.name}");
            }
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Renderer>()))
            {
                var r = o.TryCast<Renderer>();
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                if (Math.Max(b.size.x, b.size.z) < 40f) continue;
                string path = r.name; var tr = r.transform.parent; for (int k = 0; k < 3 && tr != null; k++) { path = tr.name + "/" + path; tr = tr.parent; }
                sb.Append($"\n  R {r.GetIl2CppType().Name} {path} centre ({b.center.x:0},{b.center.y:0},{b.center.z:0}) size ({b.size.x:0},{b.size.y:0},{b.size.z:0}) mat {r.sharedMaterial?.name}");
            }
            Plugin.Logger.LogInfo(sb.ToString());
        }

        private static List<Behaviour> FindBrg()
        {
            var list = new List<Behaviour>();
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Behaviour>()))
            {
                var b = o.TryCast<Behaviour>();
                if (b != null && b.enabled && b.GetIl2CppType().Name == "TerrainBRGRegisterer") list.Add(b);
            }
            return list;
        }

        private static void SetBrg(List<Behaviour> brg, bool on)
        {
            foreach (var b in brg) b.enabled = on;
            if (brg.Count > 0) Plugin.Logger.LogInfo($"Generated map: {brg.Count} terrain BRG registrations {(on ? "re-enabled" : "disabled for the height write")}.");
        }

        /// <summary>Debug: generation steps listed in "Generated map skip" are left out (bisecting a template problem).</summary>
        /// <summary>The map being built uses the mod's own assets (East Germany).</summary>
        internal static bool OurAssets;

        private static bool Skip(string step) => (Plugin.GenSkip.Value ?? "").IndexOf(step, StringComparison.OrdinalIgnoreCase) >= 0;

        private static float GroundAt(List<Terrain> terrains, float x, float z, out bool on)
        {
            foreach (var t in terrains)
            {
                var tp = t.transform.position; var td = t.terrainData; var s = td.size;
                if (x < tp.x || z < tp.z || x > tp.x + s.x || z > tp.z + s.z) continue;
                int res = td.heightmapResolution;
                int ix = Mathf.Clamp(Mathf.RoundToInt((x - tp.x) / s.x * (res - 1)), 0, res - 1);
                int iz = Mathf.Clamp(Mathf.RoundToInt((z - tp.z) / s.z * (res - 1)), 0, res - 1);
                on = true;
                return tp.y + td.GetHeight(ix, iz);
            }
            on = false;
            return 0f;
        }

        internal static bool ResolveSetHeights()
        {
            if (setHeights != null) return true;
            IntPtr p = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_SetHeights_Injected");
            if (p == IntPtr.Zero) { Plugin.Logger.LogError("Generated map: TerrainData.Internal_SetHeights_Injected icall not found."); return false; }
            setHeights = (delegate* unmanaged<IntPtr, int, int, int, int, ManagedSpanWrapper*, void>)p;
            return true;
        }

        /// <summary>
        /// TerrainData.SetHeights(0, 0, float[res,res]) through the engine icall: the interop wrapper wants an
        /// Il2Cpp float[,]. Layout as Unity's: row-major [z, x], values 0..1 of size.y. Self = the native object
        /// pointer (m_CachedPtr, object offset 0x10), as the game's own wrapper reads it.
        /// </summary>
        internal static void SetHeights(TerrainData td, float[] heights, int res)
        {
            IntPtr self = Marshal.ReadIntPtr(td.Pointer, 0x10);
            if (self == IntPtr.Zero) throw new InvalidOperationException("TerrainData has no native object");
            fixed (float* h = heights)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)h, Length = heights.Length };
                setHeights(self, 0, 0, res, res, &span);
            }
        }
    }
}
