using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace BattleOverhaul
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.battleoverhaul";
        public const string Name = "Battle Overhaul";
        public const string Version = "0.0.7";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<bool> ProbeEnabled;
        internal static ConfigEntry<string> ReportKey;
        internal static ConfigEntry<string> FullBuildKey;
        internal static ConfigEntry<string> SlopeNavKey;
        internal static ConfigEntry<int> SlopeNavStep;
        internal static ConfigEntry<float> SlopeNavGap;
        internal static ConfigEntry<bool> SlopeNavAuto;
#if PLAYTEST // playtest builds only: auto-start and debug screenshots
        internal static ConfigEntry<bool> AutoStartBattle, AutoShot, MinimapShots;
        internal static ConfigEntry<float> AutoStartDelay;
        internal static ConfigEntry<string> AutoStartMap;
#endif
        internal static ConfigEntry<bool> SlopeRoutingOn;
        internal static ConfigEntry<float> ClimbMargin;
        internal static ConfigEntry<float> ClimbDefault;
        internal static ConfigEntry<bool> GenEnabled;
        internal static ConfigEntry<string> GenSkip;
        internal static ConfigEntry<string> GenTemplate;
        internal static ConfigEntry<int> GenSeed;
        internal static ConfigEntry<float> GenRelief;
        internal static ConfigEntry<float> GenFeatureSize;
        internal static ConfigEntry<float> GenArea;
        internal static ConfigEntry<string> GenBiome;
        internal static ConfigEntry<bool> GenRoads;
        internal static ConfigEntry<bool> GenStructures;
        internal static ConfigEntry<bool> HousesDestructible, HouseProbe;
        internal static ConfigEntry<bool> ForestInterior, ForestNavBlock;
        internal static ConfigEntry<float> GuardrailDrop, Pulloffs, StreamsPerKm2, CreeksPerKm2, PathsPerKm2;
        internal static ConfigEntry<float> GenRoadDensity;
        internal static ConfigEntry<string> GenLoadTimes;
        internal static ConfigEntry<int> GuardrailRun;
        internal static ConfigEntry<float> ForestInteriorDepth, ForestInteriorCull;
        internal static ConfigEntry<float> HouseStrength, HouseShotFactor, HouseBlastFactor, HouseRamFactor, HouseDustBrightness;
        internal static ConfigEntry<bool> GenGround;
        internal static ConfigEntry<bool> GenRoadDecals;
        internal static ConfigEntry<float> GrassDistance;
        internal static ConfigEntry<float> GrassDensity, GrassDensityScale;
        internal static ConfigEntry<bool> GrassShadows;
        internal static ConfigEntry<float> GrassHeight;
        internal static ConfigEntry<float> FogDistance;
        internal static ConfigEntry<bool> RandomSun;
        internal static ConfigEntry<bool> RallyOrder;
        internal static ConfigEntry<bool> AiReverseFix;
        internal static ConfigEntry<bool> AiPassCorners;
        internal static ConfigEntry<bool> AiTurnRound;
        internal static ConfigEntry<bool> AiPocketEscape;
        internal static ConfigEntry<bool> ReachMapOn;
        internal static ConfigEntry<bool> MinimapOn;
        internal static ConfigEntry<bool> KillfeedOn;
        internal static ConfigEntry<float> MinimapScale;
        internal static ConfigEntry<bool> GrassFarLight;
        internal static ConfigEntry<bool> GrassGroundLight;
        internal static ConfigEntry<string> GrassColour;
        internal static ConfigEntry<bool> GenGrassTint;
        internal static ConfigEntry<float> GroundGloss;
        internal static ConfigEntry<int> TerrainDetail;
        internal static ConfigEntry<bool> GenMiniBiomes;
        internal static ConfigEntry<float> GenMiniBiomeSize;
        internal static ConfigEntry<string> GenSpawns;
        internal static ConfigEntry<float> GenSpawnDistance;
        internal static ConfigEntry<string> RoadPreference;
        internal static ConfigEntry<bool> AiRoadFollow;
        internal static ConfigEntry<float> AiRoadSpacing;
        internal static ConfigEntry<float> AiRoadLookAhead;
        internal static ConfigEntry<float> AiColumnGap;
        internal static readonly string[] Biomes = { "Meadow", "East Germany", "Snow", "Desert" };

        /// <summary>East Germany is the meadow with the mod's own ground textures, trees, grass cards, houses, road props and road
        /// decals; Meadow is the same generated land with the game's own look.</summary>
        internal static bool IsEastGermany(string biome) => string.Equals((biome ?? "").Trim(), "East Germany", StringComparison.OrdinalIgnoreCase);

        /// <summary>The biome the generator works from: East Germany is a meadow.</summary>
        internal static string BaseBiome(string biome) => IsEastGermany(biome) ? "Meadow" : (biome ?? "").Trim();

        /// <summary>Scene hosting a generated battle: the debug override, else the biome's own vanilla map.</summary>
        internal static string TemplateScene
        {
            get
            {
                var t = GenTemplate.Value?.Trim();
                if (!string.IsNullOrEmpty(t)) return t;
                return (GenBiome.Value ?? "").Trim().ToLowerInvariant() switch { "snow" => "Taiga", "desert" => "Dunes", _ => "Railway" };
            }
        }

        public override void Load()
        {
            Logger = Log;
            ProbeEnabled = Config.Bind("Debug", "Nav probe", true,
                "Log AI pathing and navmesh facts to BepInEx\\BattleOverhaul-probe.log.");
            ReportKey = Config.Bind("Debug", "Probe report key", "<Keyboard>/f9",
                "Input System path of the key that writes a full probe report.");
            SlopeNavKey = Config.Bind("Debug", "Slope navmesh toggle key", "<Keyboard>/f11",
                "Input System path of the key that builds and swaps in the slope-band navmesh (or restores the baked one).");
            SlopeNavStep = Config.Bind("Debug", "Slope navmesh sample step", 2,
                "Heightmap samples per terrain mesh cell (1 = full resolution).");
            SlopeNavGap = Config.Bind("Debug", "Slope navmesh gap fill", 4f,
                "Ditches and trenches narrower than this many metres are filled before measuring slope (tanks bridge them).");
            SlopeNav.GapFill = SlopeNavGap.Value;
            SlopeNavAuto = Config.Bind("Debug", "Slope navmesh auto test", false,
                "Build the slope-band navmesh and run the comparison automatically 4 s after the first probe report.");
            FullBuildKey = Config.Bind("Debug", "Probe full build key", "<Keyboard>/f10",
                "Input System path of the key that times a full-map navmesh build (freezes the game while it runs).");

#if PLAYTEST
            AutoStartBattle = Config.Bind("Debug", "Auto-start custom battle", false,
                "On launch, open Custom Battle and press its confirm button with the saved setup (once per launch).");
            AutoStartDelay = Config.Bind("Debug", "Auto-start delay", 4f,
                "Seconds to wait on the main menu and on the setup screen before acting.");
            AutoStartMap = Config.Bind("Debug", "Auto-start map", "",
                "Map name to switch the setup to before starting (empty = the saved setup's map). The saved setup is put back afterwards.");
            if (AutoStartBattle.Value)
            {
                try { AddComponent<AutoStart>(); Logger.LogInfo("Auto-start custom battle is on."); }
                catch (Exception e) { Logger.LogError($"Auto-start unavailable: {e}"); }
            }
#endif

            SlopeRoutingOn = Config.Bind("Navigation", "Slope-aware routing", true,
                "Build a slope-band navmesh at battle start and route each AI tank around hills steeper than it can climb.");
            ClimbMargin = Config.Bind("Navigation", "Climb margin", 2f,
                "Degrees subtracted from each tank's computed climb limit.");
            ClimbDefault = Config.Bind("Navigation", "Default climb angle", 25f,
                "Climb limit used when a tank's powertrain data cannot be read.");
            var harmony = new Harmony(Guid);
            GenSkip = Config.Bind("Debug", "Generated map skip", "", "Generation steps to leave out: survey, size, heights, nav, spawns.");
#if PLAYTEST
            AutoShot = Config.Bind("Debug", "Auto-start screenshots", false, "Save two screenshots of an auto-started battle into the BepInEx folder.");
#endif
            GenEnabled = Config.Bind("Generated map", "Enabled", false,
                "Replace the template map's terrain with generated terrain when a battle on it starts.");
            GenTemplate = Config.Bind("Generated map", "Template map", "",
                "Debug override: vanilla map whose scene hosts the generated terrain. Empty = the biome's own map (Meadow: Railway, Snow: Taiga, Desert: Dunes); another map borrows the biome's ground and trees from it.");
            GenSeed = Config.Bind("Generated map", "Seed", 0,
                "Terrain seed. 0 = a new random seed every battle (written to the log).");
            GenRelief = Config.Bind("Generated map", "Relief", 40f,
                "Metres from the lowest valley to the highest ridge.");
            GenFeatureSize = Config.Bind("Generated map", "Hill size", 450f,
                "Metres across the largest hills.");
            GenBiome = Config.Bind("Generated map", "Biome", "Meadow",
                new ConfigDescription("Look of the generated map: the matching vanilla map's ground, trees, grass, sky and lighting. East Germany: the meadow with the mod's own ground, trees, grass, houses and road props.",
                    new AcceptableValueList<string>(Biomes)));
            GenRoads = Config.Bind("Generated map", "Roads", true, "Lay a road network between the spawn areas.");
            GenStructures = Config.Bind("Generated map", "Structures", true, "Place models from BepInEx\\plugins\\BattleOverhaul\\Assets (by biome folder or name prefix; the next word is the kind: House, Fence, Rock...).");
            StreamsPerKm2 = Config.Bind("Generated map", "Streams per km2", 0.5f, new ConfigDescription("Watercourses with water.", new AcceptableValueRange<float>(0f, 3f)));
            CreeksPerKm2 = Config.Bind("Generated map", "Creeks per km2", 0.9f, new ConfigDescription("Dry watercourses.", new AcceptableValueRange<float>(0f, 4f)));
            PathsPerKm2 = Config.Bind("Generated map", "Paths per km2", 1.2f, new ConfigDescription("Dirt tracks through the woods.", new AcceptableValueRange<float>(0f, 5f)));
            GenRoadDensity = Config.Bind("Generated map", "Road density", 1f, new ConfigDescription("Multiplier on the number of roads and paths (not streams or creeks).", new AcceptableValueRange<float>(0.25f, 2f)));
            GenLoadTimes = Config.Bind("Generated map timing", "Load times", "Snow=0.46/3.79; Desert=0.46/3.79",
                "Measured per biome: Biome=scene seconds/generation seconds per km2, separated by semicolons. Each battle updates its biome.");
            Pulloffs = Config.Bind("Generated map", "Road pull-offs per km", 1f, new ConfigDescription("Lay-bys with a guardrail beside the road.", new AcceptableValueRange<float>(0f, 4f)));
            GuardrailDrop = Config.Bind("Generated map", "Guardrail drop", 2f, "Metres the ground beside a road must fall within 9 m of the edge for a guardrail.");
            GuardrailRun = Config.Bind("Generated map", "Guardrail min run", 5, "Road points (about 3 m each) the drop must last for a guardrail.");
            ForestNavBlock = Config.Bind("Generated map", "Dense forest not walkable", true, "Navmesh: dense forest is off limits; edges, roads and clearings stay open.");
            ForestInterior = Config.Bind("Generated map", "Forest interior LOD", true, "Trees deep in woodland switch detail down and cull sooner.");
            ForestInteriorDepth = Config.Bind("Generated map", "Forest interior depth", 24f, "Metres of woodland all round before a tree counts as interior.");
            ForestInteriorCull = Config.Bind("Generated map", "Forest interior cull", 0.025f, "Screen height below which interior trees are not drawn.");
            HousesDestructible = Config.Bind("Destructible houses", "Enabled", true, "Sectioned houses take damage and collapse.");
            HouseStrength = Config.Bind("Destructible houses", "Strength", 1f, "Section health multiplier.");
            HouseShotFactor = Config.Bind("Destructible houses", "Shot damage", 1f, "Damage per kJ of a striking shell.");
            HouseBlastFactor = Config.Bind("Destructible houses", "Blast damage", 0.1f, "Damage per point of HE blast.");
            HouseRamFactor = Config.Bind("Destructible houses", "Ram damage", 8f, "Damage per kJ of a tank driving into a wall.");
            HouseDustBrightness = Config.Bind("Destructible houses", "Dust brightness", 6f, "HDR brightness of collapse dust.");
            HouseProbe = Config.Bind("Debug", "House hit log", true, "Log the first shell hits on physics objects in each battle.");
            GenGround = Config.Bind("Generated map", "Ground textures", true, "Replace ground layers with texture sets from the asset folder (folders named like TaigaGround_SnowLayer).");
            GenRoadDecals = Config.Bind("Generated map", "Road decals", true, "Draw roads as decals with tyre ruts and depth.");
            GrassDistance = Config.Bind("Generated map", "Grass distance", 600f, new ConfigDescription("Metres.", new AcceptableValueRange<float>(100f, 1000f)));
            RallyOrder = Config.Bind("Generated map", "Rally order", true, "AI tanks move to a random point near the centre.");
            RandomSun = Config.Bind("Generated map", "Random sun direction", true, "");
            FogDistance = Config.Bind("Generated map", "Fog distance", 5000f, new ConfigDescription("Metres.", new AcceptableValueRange<float>(500f, 15000f)));
            GrassDensityScale = Config.Bind("Graphics", "Grass density scale", 1f, new ConfigDescription("Graphics option: times the generated map grass density.", new AcceptableValueRange<float>(0.5f, 2f)));
            GrassHeight = Config.Bind("Generated map", "Grass height", 1f, new ConfigDescription("Times our meadow grass height.", new AcceptableValueRange<float>(0.5f, 2f)));
            GrassShadows = Config.Bind("Graphics", "Grass shadows", true, "Graphics option: grass and flowers cast shadows.");
            GrassDensity = Config.Bind("Generated map", "Grass density", 1.75f, new ConfigDescription("Times the map's own.", new AcceptableValueRange<float>(0.25f, 4f)));
            GenGrassTint = Config.Bind("Generated map", "Grass tint", true, "Tint grass to the ground it grows on.");
            GroundGloss = Config.Bind("Generated map", "Ground gloss v2", 0.12f, new ConfigDescription("Scales the ground textures' smoothness.", new AcceptableValueRange<float>(0f, 1f)));
            TerrainDetail = Config.Bind("Generated map", "Terrain detail", 1025, new ConfigDescription("Heightmap resolution of generated tiles.", new AcceptableValueList<int>(513, 1025, 2049)));
            GenMiniBiomes = Config.Bind("Generated map", "Minibiomes", true, "Split the map into regions (e.g. GrassyField, SparseWoodland, DenseForest) with their own trees, grass and ground.");
            GenMiniBiomeSize = Config.Bind("Generated map", "Minibiome size", 500f, "Metres across a typical region.");
            GenSpawns = Config.Bind("Generated map", "Spawns", "Opposite", new ConfigDescription("Team spawn layout: Map keeps the template's points; the others place each team in rows facing the enemy.", new AcceptableValueList<string>(CustomSpawns.Layouts)));
            GenSpawnDistance = Config.Bind("Generated map", "Spawn distance", 0f, "Metres between team centres. 0 = most of the battle area.");
            GrassColour = Config.Bind("Generated map", "Grass colour", "1, 1, 1", "Linear RGB multiplier on the grass tint.");
            GrassGroundLight = Config.Bind("Generated map", "Grass ground lighting", true, "Grass lit like the ground: normals up, no sun shining through.");
            GrassFarLight = Config.Bind("Generated map", "Grass far lighting", false, "Far grass LODs lit like the ground.");
            AiPassCorners = Config.Bind("Navigation", "Skip passed path corners", true, "AI tanks past a path corner move on to the next one.");
            AiTurnRound = Config.Bind("Navigation", "Reverse only when blocked", true, "AI tanks drive backwards only when stuck or blocked ahead, or when a tactic asks for it.");
            AiPocketEscape = Config.Bind("Navigation", "Escape cut-off pockets", true, "An AI tank whose path cannot reach its destination from where it stands drives to a nearby point that can.");
            ReachMapOn = Config.Bind("Debug", "Navmesh reach map", false, "Writes BepInEx\\BattleOverhaul-reach.txt on the first unreachable AI destination of a battle.");
            MinimapOn = Config.Bind("Minimap", "Show minimap", true, "Battle minimap in the bottom right; M opens the large map.");
            KillfeedOn = Config.Bind("Minimap", "Show killfeed", true, "Knocked-out vehicles above the minimap: killer, shell and victim, 10 s each.");
            MinimapScale = Config.Bind("Minimap", "Map scale", 100f, new ConfigDescription("Minimap size, percent.", new AcceptableValueRange<float>(75f, 200f)));
#if PLAYTEST
            MinimapShots = Config.Bind("Debug", "Minimap screenshots", false, "Screenshots of the minimap and the large map in the next battle.");
#endif
            try { AddComponent<Minimap>(); } catch (Exception e) { Logger.LogWarning("Minimap: " + e.Message); }
            AiReverseFix = Config.Bind("Navigation", "No reversing far from destination", false, "Stops AI tanks turning round and reversing along a path.");
            AiRoadFollow = Config.Bind("Navigation", "Follow road centreline", true, "AI paths along roads run on the centreline.");
            AiRoadSpacing = Config.Bind("Navigation", "Road path spacing", 12f, new ConfigDescription("Metres between centreline path points.", new AcceptableValueRange<float>(3f, 40f)));
            AiColumnGap = Config.Bind("Navigation", "Road column gap", 18f, new ConfigDescription("Metres between tanks of a formation on a road.", new AcceptableValueRange<float>(10f, 60f)));
            AiRoadLookAhead = Config.Bind("Navigation", "Road look-ahead", 10f, new ConfigDescription("Metres ahead the driver aims on a road, plus 1.2 s of travel.", new AcceptableValueRange<float>(4f, 30f)));
            RoadPreference = Config.Bind("Navigation", "Road preference by mood", "Calm 3, Defensive 2, Fearful 1.5, Aggressive 1.2, Sneaky 0.7, Other 2",
                "How many metres off road an AI tank counts as one metre of road, per AIOverhaul mood. Below 1 avoids roads. Other: tanks without a mood.");
            GenArea = Config.Bind("Generated map", "Map size", 4000f, new ConfigDescription(
                "Metres across the generated terrain (rounded up to whole tiles). The world border stands at its edge.",
                new AcceptableValueRange<float>(2000f, 6000f)));
            try { GeneratedMap.Patch(harmony); GeneratedMapMenu.Patch(harmony); TerrainRestore.Patch(harmony); BattleOverhaul.GrassDistance.Patch(harmony); SunBearing.Patch(harmony); }
            catch (Exception e) { Logger.LogError($"Generated map patch failed: {e}"); }
            try { GrassGraphics.Patch(harmony); } catch (Exception e) { Logger.LogWarning("Grass options: " + e.Message); }
            try { HouseDamage.Patch(harmony); AddComponent<HouseDamage>(); } catch (Exception e) { Logger.LogWarning("Destructible houses: " + e.Message); }
            try { TreeConcealment.Patch(harmony, Config); } catch (Exception e) { Logger.LogWarning("Forest concealment: " + e.Message); }
            try { Minimap.Patch(harmony); } catch (Exception e) { Logger.LogWarning("Minimap cursor: " + e.Message); }
            try { Minimap.PatchSight(harmony); } catch (Exception e) { Logger.LogWarning("Minimap sightings: " + e.Message); }
            try { Minimap.PatchOptions(harmony); } catch (Exception e) { Logger.LogWarning("Map scale option: " + e.Message); }

            if (SlopeRoutingOn.Value)
            {
                try { RoadColumn.Patch(harmony); MoveOrders.Patch(harmony); } catch (Exception e) { Logger.LogWarning("Road column: " + e.Message); }
                try { SlopeRouting.Patch(harmony); }
                catch (Exception e) { Logger.LogError($"Slope routing patch failed: {e}"); }
            }

            if (!ProbeEnabled.Value)
            {
                Logger.LogInfo($"{Name} {Version} loaded (probe off, slope routing {(SlopeRoutingOn.Value ? "on" : "off")}).");
                return;
            }

            try { harmony.CreateClassProcessor(typeof(PathTiming)).Patch(); }
            catch (Exception e) { Logger.LogError($"Path timing patch failed: {e}"); }

            try { AddComponent<NavProbe>(); }
            catch (Exception e) { Logger.LogError($"Nav probe unavailable: {e}"); }

            Logger.LogInfo($"{Name} {Version} loaded (nav probe on: {ReportKey.Value} report, {FullBuildKey.Value} full build test).");
        }
    }
}
