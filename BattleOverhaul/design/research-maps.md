# Sprocket maps: research for generated and custom maps

Read-only research, 2026-12-17. Game: Unity 6000.3.21f1, IL2CPP, HDRP, BepInEx 6 be.788.
Scratch tools used (not part of the repo): `%TEMP%\claude\s\951217973868\scratchpad\maps\`
- `dumper2` is a copy of tools\dumper that takes the assembly prefixes as arguments.
- `sf` is a small Unity SerializedFile (v22) reader. It counts the objects in a scene, resolves MonoBehaviour script names, finds the GameObject layer of a component class and locates the TerrainData heightmap.
- `tools\disasm` was used for XREF and disassembly.

Confidence: **confirmed** means seen in data or code. **inferred** means it follows from signatures and was not traced through the code.

---

## 1. Where maps live and how one is loaded

### Every map is a built-in Unity scene (no asset bundles)
In build settings (`globalgamemanagers`), the build index equals the N in `Sprocket_Data\levelN`:

| idx | scene | | idx | scene |
|---|---|---|---|---|
| 17 | Game Scenes/Sandbox | | 23 | Showroom |
| 18 | No Tank's Land | | 24 | Taiga |
| 19 | Fields | | 25 | Silent Border |
| 20 | The Crossroad | | 26 | Railway |
| 21 | Sandbox (Low performance) | | 27 | Dunes |
| 22 | Ambush | | 28 | Defence |

Indices 0 to 16 are Main, MainMenu and the UI scenes. Large data sits in `levelN` and `levelN.resS`. The scene's assets (TerrainData, NavMeshData, PhysicMaterials) are in `sharedassetsN.assets`. Fields, Ambush, Dunes and Defence embed their TerrainData directly in `levelN`.

Addressables (`StreamingAssets\aa`) hold only `vehicle_assets_*` bundles (470) plus a monoscripts bundle. **Maps are not addressable.**

### Map list (StreamingAssets, plain text)
- `StreamingAssets\Scenarios\Configs\<name>.json` maps to `Sprocket.MapConfig`. Its fields are `Identifier`, `Order`, `ScenarioSplashPath`, `CustomBattleSplashPath`, `TeamCount`, `TeamSpawnsSupported[]` (for example Fields `[32,32]`, the others `[16,16]`), `DynamicTimeOfDay/Clouds/Fog`, `Deathmatch` and `Scenario`. `Identifier` is the scene name.
- `StreamingAssets\Localization\en-UK\Scenarios\<name>.xml` maps to `Sprocket.MapLocalization` (Name, Description, Objectives, FailConditions, Tags).
- `StreamingAssets\Scenarios\Splash\*.png` holds the menu images.
- `Sprocket.MapInfo` (struct) holds `{ Localization, Config }`.
- `Sprocket.UI.ScenarioLoader` (implements `Sprocket.IScenarioLoader`, static `Instance`):
  - `static MapInfo[] GetScenarioDefinitions(string directory)`, `Reload()`, `LoadedScenarioDefinitions`, `GetScenarioConfigPath(id)`, `SaveConfig(MapConfig, path)`.
  - `ScenarioConfigSubDirectory`, `ScenarioLocalizationSubDirectory` and `ScenarioSplashSubDirectory` are properties.

### Selection, then load
- Scenario menu: `Sprocket.UI.ScenarioSelectScreen.Select(ISceneManager, IEnumerable<MapInfo>, ...)` returns `Task<MapInfo>`, and `ScenarioDefinitionDisplay.Display(MapInfo)` shows it. `SceneProgression.MissionSelect` covers missions.
- Custom battle: `Sprocket.CustomBattles.MapConfigurator.SetMap(MapInfo)` (fields `maps`, `times`, `cloudPresets`, `fogPresets`) calls `BattleConfigModule.SetMap(string sceneName)`, which sets `BattleConfig.MapName` (plus `BattleConfig.Environment : EnvironmentConfig`, `Teams`, `Units`).
- Scene load: `ISceneManager.Load(sceneName, object[] args, SceneLoadOptions, ct)` goes to `MainSceneManager.Load` and then `SceneDatabase.TryGet(sceneName, out SprocketScene)`.
  - `SceneDatabase` is a ScriptableObject whose `sceneDefinitions` is a `SprocketSceneDefinition[]` (each has `SprocketScene{sceneName, SceneType, SceneFlags}`).
  - The load ends in `SprocketSceneInstance.<LoadScene>d__28.MoveNext`, which calls `UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(name)` (**confirmed** by XREF).
  - `GameController.RequestSceneChange(string)` triggers the change from inside a game.
- Each game scene is a full "main scene": its root `Sprocket.GameControl.GameController : MainSceneRoot` has `scenePlugins` (`GameScenePlugin[]`) and `sceneGameModes` (`GameMode[]`). Every map scene contains its own Player, camera controllers, VehicleController and even a whole VehicleDesigner (confirmed in level19).

### Custom map support in vanilla: none
A new JSON in `Scenarios\Configs` only lists a map. Its `Identifier` must name a scene that is in the build and in `SceneDatabase`. There is no loader for external terrain, scenes or bundles. The MapMagic 2 runtime is shipped (see §2), but nothing exposes it to the user.

---

## 2. Terrain tech: Unity Terrain, authored with MapMagic 2 and MicroSplat

- **Unity `Terrain` + `TerrainCollider` + `TerrainData`** on every outdoor map. Each terrain GameObject is on **layer 0 Default** (confirmed in Fields, NTL, Taiga and Defence).
- Authoring and runtime middleware found in the interop folder and in the scenes:
  - **MapMagic 2** (`MapMagic.dll`, `Den.Tools.dll`): `MapMagic.Core.MapMagicObject` and `MapMagic.Terrains.TerrainTile` sit in Ambush, Dunes and Defence, and their `MapMagic.Nodes.Graph` assets are in sharedassets22/27/28. Fields keeps only the `MaterialPropertySerializer` leftovers.
  - **MicroSplat** (`JBooth.MicroSplat.Core.dll`): `MicroSplatTerrain` and `TraxManager` handle the terrain shader and the track trails. `Sprocket.SprocketTraxManager` wraps the trails.
  - **NatureManufacture RAM** (`RAM.dll`): `RamSpline`, `LakePolygon` and `TerrainPainterData` build rivers, lakes and road meshes.
  - **BRGInstancedRenderer** (`TerrainBRGRegisterer`): renders the terrain trees and details with BatchRendererGroup. `OnInitialize` and `RefreshTrees` call `RefreshTerrainDataCaches`.
- Sprocket code that touches terrain:
  - `SceneResetter` and its `EnvironmentState(Terrain[])` snapshot and restore `TerrainData` tree instances. `SceneResetter..ctor` calls `Object.FindObjectsByType<Terrain>` and is constructed in `DeathmatchGameMode.<InitiateInternal>d__22` and `MissionScenarioGameState..ctor`.
  - `TreeDestruction.*` (`BRGTerrainTreeRemover`, `TreeCollisions`, `TreeCollisionInfo.RemoveTree`) and `Vehicles.TreeBenderVehicleModule` use `terrainData.size` and the tree instances.
  - `Landmines` has `targetTerrain`.
  - No Sprocket code calls `Terrain.SampleHeight` or `TerrainData.GetHeight`. Ground contact is done with physics raycasts (`ContinuousTracks.TrackGroundSampler`, layerMask-based).
- No custom terrain class exists. `Sprocket.ProceduralMeshGeneration.TopoMap` is for vehicle meshes.

### Heightmap resolution and size of the main playable terrains (decoded from TerrainData)
| Map | tiles | heightmap res | m per sample | tile size | height range |
|---|---|---|---|---|---|
| Sandbox | 6 | 513 | 0.78 | 400 m | 40 m |
| No Tank's Land | 2 | 1025 | 0.98 | 1000 m | 20 m |
| Fields | 6 main + 14 draft (129, 1000 m) | 513 | 1.95 | 1000 m | 64 m |
| Crossroad | 3 | 513 | 1.46 | 750 m | 30 m |
| Ambush | 1 + MapMagic tiles 257 | 513 | 1.95 | 1000 m | 40 m |
| Taiga | 4 | 513 | 0.98 | 500 m | 15 m |
| Silent Border | 1 | 513 | 1.46 x 1.95 | 750 x 1000 m | 20 m |
| Railway | 9 | 513 | 1.95 | 1000 m | 20 m |
| Dunes | 1 main + 9 ring (129) | 513 | 1.95 | 1000 m | 32 m |
| Defence | 9 main + 9 draft | 513 | 1.95 | 1000 m | 35 m |

**The standard is 513 x 513 over 1000 m (about 2 m per sample), with 15 to 64 m of relief, plus low-resolution 129 "draft" ring tiles for the horizon.** Showroom has no terrain (meshes only).

---

## 3. What a map scene contains

From the object census of each `levelN`, "MB" meaning MonoBehaviour script:

**Gameplay**
- `Sprocket.DeathmatchGameMode` with `teams : TeamDeathmatchConfig[] {mission, spawner : VehicleSpawner, spawnPoints : SpawnLocator}`. It is used for custom battles.
- `Sprocket.ScenarioGameMode`, plus the `MissionFramework` objects (`Mission`, `Stage`, `PositionObjective`, `WaveObjective`, `ImmobilizeObjective`) and the `Vehicles.Missions.*StageEvent` objects, which hold world positions.
- **Spawns**:
  - `Sprocket.Spawning.SpawnPoints : SpawnLocator`: its child transforms are the points. It has `Get(int, out SpawnPointInfo)`, `GetRandomPair`, `random`, `seed`, `SnapChildrenToGround()` and `LineUpChildren()`.
  - `SpawnPoint` (per-point `TeamIdOverride`/`GroupIdOverride`), `SpawnPointGenerator` (grid or hex, `snapToGround`, `groundSnapOffset`), `Positioner`, and `Vehicles.Spawning.VehicleSpawner`/`VehicleSource`.
  - `SpawnPointInfo{Position, Rotation, TeamIdOverride, GroupIdOverride}`.
  - Counts: Fields 7, Defence 37.
- **Bounds**: `Sprocket.Gameplay.WorldBounds` (`centre`, `size`, `thickness`, `colliders : BoxCollider[]`, `graphicTransform`, `Names`, `BorderComponents : Type[]`, `Generate()`, `Clear()`). One per scene. Fields: centre (-356, 35, 19), size 1463 x 100 x 2463, thickness 15. No game code calls `Generate()`, so the colliders are pre-baked. **There is no minimap.** The map UI (`BattleMemberCountIndicator`, markers) is screen-space.
- **Obstacles**:
  - `Sprocket.Gameplay.HardObstacle` and `SoftObstacle` (breakable: `breakForce`, `TryBreak`, `ResetBehaviour`). NTL has 53 hard obstacles and 744 BoxColliders; Crossroad has 80 soft ones.
  - `TreeDestruction.DestructableTree`.
  - `Landmines` `MineFieldGenerator` (Silent Border).

**Navigation**
- One `Unity.AI.Navigation.NavMeshSurface` per scene, plus `NavMeshModifierVolume` on Ambush and Silent Border.
- **The navmesh is baked, not built at runtime**: a `NavMeshData` asset (class 238) ships in sharedassets17/18/19/20/21/22/25/26/27/28 and inside level24 (Taiga).
- XREF: **no game code calls** `NavMeshSurface.BuildNavMesh`, `UpdateNavMesh`, `NavMeshBuilder.*` or `new NavMeshData`. The only caller of `AddData` is `NavMeshSurface` itself (`OnEnable`/`UpdateActive`).
- AI only queries the navmesh: `NavMesh.CalculatePath` in DriverAI (see AI-RESEARCH.md), and each vehicle has a `NavMeshObstacle`. "AI builds a navmesh at spawn" is not correct for vanilla.
- Baked surface settings (Fields): CollectObjects = All, UseGeometry = PhysicsColliders, layerMask = Default + layer 18, tile 256, voxel 0.833, minRegionArea 2. NTL uses layerMask = everything. Taiga overrides the voxel and tile settings.

**Environment and rendering**
- `Sprocket.EnvironmentController : GameScenePlugin` holds `latitude`, `sunsetBearing`, `sun`, `moon`, `skyVolume`, `reflectionProbes`, `autoBake`. Its methods are `SetConfig(EnvironmentConfig)`, `SetTimeCycleFraction`, `SetFogDistance`, `SetCloudMapping` and `RebakeReflections`.
- Other scene components: `HDRPUserSceneSettingsApplier`, `WindController` (WindZone), `StaticLightingSky`, two `Volume`s, ReflectionProbes, LightmapSettings/RenderSettings, and the HDRP `WaterSurface` (Sandbox only).
- `EnvironmentConfig` holds TimeCycleFraction, CloudMapR/G/B/A, FogDistance and CloudChannelMapping.

**Water**: there are no water physics beyond the `Sprocket.Vehicles.Environment.FluidDrag` trigger volumes (drag, angularDrag, physMat; 5 in NTL). The rivers and lakes are RAM meshes. Layer 4 "Water" exists.

**Physics layers** (TagManager): 0 Default, 4 Water, 10 Wheel, 14 Soft Obstacle, 17 Rammable Objects, 18 Ignore Projectile, 20 Wheel Obstacle, 21 Foliage, 23 AI Obstacle, 24 Tree, 27 Vehicle Default, 28 Vehicle Decor Physics.

**Ground material and type**
- **There is no per-surface ground type.** XREF shows no Sprocket code calls `Collider.sharedMaterial` or `Collider.material`.
- Shell-on-ground behaviour uses global values on `Vehicles.Weapons.Cannons.Shell` (`groundRicochetMinIncidence`, `groundRicochetMinSpeed`) and produces `DamageModelling.HitGroundProjectileEvent`.
- `ProjectileImpactEffect.environmentImpactAssets` is a single effect set.
- Track and wheel grip comes from the vehicle's own physics materials (`WheelCollisionPhysicMaterial`, `zeroFrictionPhysicMaterial`). The track model does its own ground raycasts (`TrackGroundSampler`, `BeltGroundSample`).
- A generated terrain therefore needs only a TerrainCollider on layer 0. Use the vanilla terrain's collider material if you want an exact match.

---

## 4. Feasibility of generating a map at runtime

### API availability (IL2CPP interop)
- `UnityEngine.TerrainModule` is fully present: `TerrainData` (heightmapResolution, size, SetHeights, SetHeightsDelayLOD, SyncHeightmap, SetAlphamaps, terrainLayers, SetTreeInstances, SetDetailLayer, CopyActiveRenderTextureToHeightmap) and `Terrain.CreateTerrainGameObject`.
- **Catch**: in interop, `float[,]` and `float[,,]` parameters are typed as `Il2CppObjectBase`, so you cannot pass a managed 2D array. There are three ways around it:
  1. Call the injected icall directly. `TerrainData.Internal_SetHeights_Injected(IntPtr self, x, y, w, h, ref ManagedSpanWrapper)` takes a pointer and a length, so you pass a pinned managed `float[]` (row-major, 0..1). The same works for `Internal_SetAlphamaps_Injected` and `SetTreeInstances_Injected`. This is the fastest option.
  2. Build an Il2Cpp multi-dimensional array with `Il2CppSystem.Array.CreateInstance(Il2CppType.Of<float>(), h, w)` and write its data block through a pointer. The data starts after the array header and bounds pointer; verify the offset.
  3. Upload a 16-bit or float texture to a RenderTexture and call `CopyActiveRenderTextureToHeightmap` (GPU path, no arrays).
- `Unity.AI.Navigation.NavMeshSurface.BuildNavMesh()` and `UpdateNavMesh(NavMeshData)` are compiled into GameAssembly (they have method bodies; `BuildNavMesh` calls `NavMeshBuilder.BuildNavMeshData`). Runtime rebuilding works. The scene's surface already collects physics colliders on Default, which includes the TerrainCollider.

### Recommended approach: a template scene with the terrain swapped in place
1. **Add a menu entry.**
   - Harmony postfix on `ScenarioLoader.GetScenarioDefinitions` (or on `LoadedScenarioDefinitions`) to append a `MapInfo` (new `MapConfig` + `MapLocalization`) with `Identifier = "<TemplateScene>"`, or with a private id.
   - With a private id, patch `SceneDatabase.TryGet` or `MainSceneManager.Load` to redirect it to a template scene (for example Fields or Railway: Deathmatch, EnvironmentController, many spawn points).
   - Remember the chosen generated map in a plugin static.
2. **Hook early in the scene.** Use a prefix on `GameController.Initiate` or a `SceneManager.sceneLoaded` handler that checks the active scene.
   - This must run **before** `DeathmatchGameMode.InitiateInternal`, which constructs `SceneResetter` (it snapshots the terrains and trees), and before vehicles spawn.
3. **Reuse the vanilla Terrain objects.** Keep the GameObjects, the MicroSplat material, the `TerrainBRGRegisterer`, the collider and the layer. For each tile:
   - Call `Object.Instantiate(terrain.terrainData)`. This is needed only if the same TerrainData object must stay clean for a later vanilla load of the same scene; scene-embedded data reloads with the scene anyway.
   - Write the heights (one of the 3 routes above) and the alphamaps for the existing `terrainLayers`.
   - Clear or regenerate the trees with `SetTreeInstances`, using the existing `treePrototypes`.
   - Assign the data to both `Terrain.terrainData` and `TerrainCollider.terrainData`, call `SyncHeightmap()`, then make BRG refresh (`TerrainBRGRegisterer.RefreshTrees` or a disable/enable cycle).
   - Disable the draft and ring tiles, or flatten them to the edge height.
   - This avoids rebuilding the MicroSplat and HDRP terrain material, which is the hardest part to recreate from scratch.
4. **Clear out scene content.**
   - Disable the scene clutter that would float or sink: RAM rivers and lakes, `FluidDrag` volumes, `HardObstacle`/`SoftObstacle`, `DestructableTree`, buildings (MeshColliders), mission objects, `WaterSurface`.
   - Alternatively, use a sparse template such as Dunes or Taiga.
   - Optionally place your own props on layer 0 (or 14 Soft Obstacle / 17 Rammable).
5. **Move the spawn points.**
   - For each `DeathmatchGameMode.teams[i].spawnPoints` (a `SpawnPoints`), move its child transforms into the generated deployment zones, then call `SnapChildrenToGround()` or raycast down yourself.
   - Alternatively, Harmony-patch `SpawnPoints.Get(int, out SpawnPointInfo)`.
   - Keep the counts at or above `TeamSpawnsSupported` (16 or 32).
6. **Set the bounds.** Set `WorldBounds.centre`, `size` and `thickness`, then call `Generate()`, or resize the 4 `colliders` directly.
7. **Rebuild the navmesh.** Call `NavMeshSurface.BuildNavMesh()` after the terrain is applied and before the AI spawns.
   - Expect roughly 1 to 5 s for 1 km² (at tile 256, voxel 0.83), behind the loading screen.
   - For async, use `UpdateNavMesh(surface.navMeshData)` and await the AsyncOperation before letting the game mode continue.
   - Remove the old data first (`RemoveData`/`AddData` happen inside `BuildNavMesh`).
8. **Environment**: `EnvironmentController.SetConfig`, `SetFogDistance` and `RebakeReflections()` (reflection probes are baked for the old terrain).

### Risks
- **Initialisation order.** Anything cached before your hook keeps vanilla state: `SceneResetter` tree snapshots, BRG caches, baked reflection probes and lightmaps, and the AI's `AvoidanceEntityRegister`. Hook as early as possible and verify in the log.
- **Scenario missions** in the template scene reference world positions and spawn events. Restrict the generated map to Deathmatch / custom battle, and disable `ScenarioGameMode` content.
- **Retry or reset.** `SceneResetter.ResetScene` restores the trees from its snapshot. That is fine if the snapshot was taken after generation.
- **Navmesh quality.** If the surface layerMask also catches props, they become holes in the navmesh. Generated steep slopes need a sensible max-slope; the agent type settings are in the NavMesh project settings, which you cannot change at runtime. Use the existing agent type 0.
- **Holes and water.** The heightmap has no water simulation. Use `FluidDrag` trigger boxes for "deep" areas and a flat mesh for visuals.
- **Seams** between tiles: write shared edge rows identically, or use a single 1025 tile (NTL already does this).
- **Performance.** 513² heights per tile is trivial; 9 tiles is fine. Generate on the main thread during the loading screen.
- **Harmony.** Do not patch tiny native methods (see the environment notes). The hooks above are large async or menu methods.

### Alternative: drive the shipped MapMagic 2 runtime (spike only)
Ambush, Dunes and Defence contain a `MapMagicObject` with a `Graph` (nodes such as `Noise200` and `Erosion200` exist in interop). Changing the seed and calling `MapMagicObject.Refresh(true)` / `StartGenerate(true, false)` might regenerate the terrain natively with all the splat and tree outputs wired.

Risks:
- The graph generators are `[SerializeReference]` objects.
- IL2CPP stripping may have removed node types or editor-only paths.
- MapMagic's threaded generation and its apply coroutines must finish before the game mode starts.

Worth a 1-hour test on Dunes before writing a generator from scratch.

---

## 5. Fallback: a cheap standalone map editor with a mod-side loader

### Recommended format: raw data that the plugin turns into terrain at load (no Unity editor needed)
One folder per map under `BepInEx\plugins\BattleOverhaul\Maps\<id>\`:

| file | content |
|---|---|
| `map.json` | `id`, `name`, `description`; `template` (vanilla scene to borrow sky, lighting, MicroSplat and game modes, for example `"Fields"`); `sizeMeters` (e.g. 1000); `heightMeters` (relief, e.g. 40); `heightmapResolution` (513 or 1025); `tiles` (1 or NxN); `bounds` (rect, thickness); `teams[]` with spawn zones (polygons or rects plus facing) and/or explicit spawn points; `layers[]` mapping splat channels to the template's TerrainLayer index or name; `trees` (prototype index from the template, density, min/max scale, or an explicit list); `props[]` (template object name or primitive box, position, rotation, scale, `breakable`); `water[]` (FluidDrag boxes); `environment` (time of day, fog, clouds as `EnvironmentConfig`) |
| `height.r16` | Raw 16-bit unsigned little-endian, square, (2ⁿ+1)², row-major from the south-west corner. This is what Unity's "Import Raw" and World Machine, Gaea, World Creator and L3DT already export. Also accept 16-bit greyscale PNG. |
| `splat.png` | RGBA weights for up to 4 layers (`splat1.png` adds 4 more). The plugin normalises them. |
| `trees.png` (optional) | Greyscale density mask for tree scattering. |
| `preview.png` | Splash image for the menu. |

The plugin side is the §4 pipeline, reading these files instead of noise. The runtime generator and the editor then share one loader: the noise generator simply writes the same in-memory structure.

The editor can be anything cheap, because it only paints 2D grids and places markers:
- **Minimum**: a single-page HTML/JS canvas tool (height brush, noise fill, smooth and erode, splat paint, spawn and prop markers, export of the r16, PNGs and JSON).
- **Desktop alternative**: a small .NET WinForms or Avalonia app.
- External heightmap tools work out of the box through the r16 format.

### Not recommended as the first route: a Unity AssetBundle built with Unity 6000.3.21f1 + HDRP
- It is possible to load bundles from a plugin (`AssetBundle.LoadFromFile`, then `SceneManager.LoadSceneAsync` of a bundled scene, with `SceneDatabase.TryGet` patched).
- Costs:
  - Every Sprocket component in the scene (GameController, game modes, SpawnPoints, WorldBounds, EnvironmentController, MicroSplat) needs stub scripts with matching assembly, namespace and class names, and matching serialized field layouts.
  - HDRP and MicroSplat shaders must be compiled with the same HDRP package version, or they render pink.
  - Users would need the Unity editor and a stub project.
- Keep it as a later option for **custom prop and mesh packs** only (meshes, materials and prefabs without Sprocket scripts). The plugin instantiates them into a template scene.

### Exporting vanilla maps as starting points
- **Runtime export (recommended)**: a debug key in the plugin on any loaded map writes, for each terrain tile:
  - `TerrainData.GetHeights` (via `Internal_GetHeights_Injected` or `heightmapTexture` readback) to r16;
  - `GetAlphamaps` to PNG;
  - tree instances, the spawn-point world positions, `WorldBounds`, and obstacle transforms to JSON.
  
  This captures exact world placement.
- **Offline**: the heights are a plain int16 array inside the TerrainData objects in `levelN` / `sharedassetsN.assets`. The scratch `sf` tool already locates them: count `res²` followed by the shorts, then `m_Resolution` and `m_Scale`. A full exporter is a small extension of that tool.
- Exported vanilla terrain is game content. Use it only as a local template, and do not redistribute it in the public repo.

### Recommended plan
1. Write the loader for the §5 format, driving the §4 template-scene pipeline (start with template Dunes or Fields, a single 513 or 1025 tile, Deathmatch only).
2. Make the noise generator (fBm + ridged + simple thermal erosion, with a seed in the custom battle UI) a producer of that same format.
3. Add the vanilla exporter (debug key) so users can start from real maps.
4. Build the HTML editor last; external tools cover the editor role until then.
5. Spike MapMagic regeneration (§4 alternative) in parallel; if it works, it is the cheapest route to good-looking random terrain.

## 7. AI pathing on custom maps — DriverAI disassembly (2026-12-17)

### When vanilla computes a path
`DriverAI.Step` runs on every CommanderAI FastTick (20 Hz). Per step:

1. Runs the task stack; the winning task's `DriverInstructions` are copied to `+0x70`.
2. If not immobilized (`+0x9C`) and the flags contain `MoveToDestination` (0x10) → `SetDestination(dest)`; else `ClearPath()`.
3. If `pathRecomputeRequired` (`+0x9A`) → `TryComputePath(currentPos, destination +0xC4)`.
4. Later in Step: `pathRecomputeRequired |= (2D distance from the current path leg > 10 m)` (float literal 10.0 at 0x183FB36B0; the `MaxDistanceFromComputedPath` const). It is acted on next tick.

`SetDestination(value)` (0x18201D2C0):
- Returns true with no path if the vehicle is within `minDestinationDistance` (`+0x28`) of `value`.
- Snaps `value` to ground: `PhysicsScene.Raycast` from value+100 m straight down, 200 m long. This is one raycast per tick while moving.
- **Repaths only if the snapped destination moved more than `minDestinationDistance` from the stored `destination` (`+0xC4`).** Otherwise it keeps the old path.

`TryComputePath(start, dest)` (0x18201D6C0), the only place a path is computed (called from SetDestination and Step):
- `path.ClearCorners()`, then the `NavMesh.CalculatePathInternal(start, dest, areaMask = -1, path)` icall. It is not a NavMeshQueryFilter call, so it uses Unity's default agent type for the query.
- On success: `pathCorners = path.corners` (`+0xB8`), `nextCornerIndex = 1` (`+0xC0`), `destination = dest`. On failure: empty corners, index -1, destination = `Vector3.zero` static.
- Clears `pathRecomputeRequired`.

**Path rate:** one search per destination change larger than `minDestinationDistance`, plus one each time the tank is pushed more than 10 m off its path (avoidance, collisions, slopes it can't climb). A tank chasing a moving target or orbiting repaths each time the target point drifts past that threshold. `minDestinationDistance` is a `DriverAISettings` asset value that still needs to be read at runtime. Upper bound: 20 searches/s per tank if a task jitters its destination by more than the threshold every tick.

### DriverAI field offsets used here
`+0x28` minDestinationDistance · `+0x70` last instructions · `+0x9A` pathRecomputeRequired · `+0x9C` immobilized · `+0xA8` target (IDrivable) · `+0xB0` path (NavMeshPath) · `+0xB8` pathCorners · `+0xC0` nextCornerIndex · `+0xC4` destination.

### Slope-aware routing plan (proposal)
- **Hook:** Harmony prefix on `DriverAI.TryComputePath`. It is a real method with 2 call sites and is not tiny, so it is safe per the ammo-mod crash rule. Run our own query and write the same outputs (`path`, `pathCorners`, `nextCornerIndex = 1`, `destination`, clear `+0x9A`), then return false.
- **Our query:** `NavMesh.CalculatePathFilterInternal` is present in interop (icall, agentTypeID + areaMask + cost array). Pass the tank's slope-band mask and costs. Keep agentTypeID equal to the template surface's, so other vanilla navmesh queries still work.
- **Build:** `NavMeshBuilder.CollectSources`, `BuildNavMeshData`, `UpdateNavMeshData(Async)`, `NavMesh.GetSettingsByID`, `CreateSettings` and `AddNavMeshData` all exist in interop. As icalls they should resolve even if the C# wrappers were unused; confirm in game. Terrain goes in as per-slope-band mesh sources with `area` set. Use `UpdateNavMeshDataAsync` to keep the load from freezing.
- **Uphill check:** walk the returned corners and sample our heightmap every 4 m; only legs crossing the 1–2 bands just under the tank's limit need checking. On failure, query again with the strict mask. This runs only when TryComputePath runs (rate above), never per frame.
- **Free improvements in the same hook:**
  - Cache the result per (start cell, dest cell, mask) for a few seconds to absorb jitter repaths.
  - Spread first-tick path requests across frames at battle start.
  - Since a stuck-on-slope tank drifts 10 m off-path and repaths onto the same leg, mark that leg's area blocked for that tank for N seconds.

### Still to check in game (one debug log line each)
- `minDestinationDistance` and the other DriverAISettings values.
- Template surface `agentTypeID` and its `NavMeshBuildSettings` (agentSlope / agentClimb / agentRadius / voxelSize).
- That the builder icalls resolve.
- Real search time of one CalculatePath on a 1000 m map.

## 8. Nav probe results — No Tank's Land, 4 AI tanks (2026-12-17)

Raw log: `design\probe-2026-12-17-no-tanks-land.log`.

- **Driver:** `minDestinationDistance` = **1 m** (same for every driver), MaxDistanceFromComputedPath = 10 m, AvoidanceTickInterval = 8, AvoidanceDetectionRange = 20, stopAndRotate 80°/10°, maxReverseDistance 20 m / reverseAngle 120°.
- **Vanilla agent (type 0, the only one):** radius **2.5 m**, height 5 m, slope **23°**, climb **0.5 m**, voxel auto (0.833 m on the surface), tile 256. Areas: 0 cost 1, 1 cost 1, 2 cost 2, 3 cost 10.
- **Surface:** one NavMeshSurface on 'Terrain', collect All, PhysicsColliders, layer mask all layers; baked data covers 1000 × 2000 m.
- **Terrain:** 1000 m tiles, heightmap 1025, 3 splat layers, 20 m height range. Playable tile slopes: 76% under 5°, 2.84% steeper than the 23° agent limit, max 56.6°.
- **Path cost:** a successful path takes 0.5–1.7 ms over 650–1080 m (19–28 corners); short or complete paths 0.01–0.3 ms. Long cross-map paths often come back **PathPartial**.
- **Vanilla bug, repath every tick on failure:** one of 4 drivers failed `TryComputePath` on every tick (161 calls in 8 s = 20/s, all fails, ~0.01 ms each). A failed path sets `destination` to zero, so the next `SetDestination` sees a "moved" destination and searches again. That tank never has a path. The other three computed one path each in 8 s.
- **Runtime build works:** `CollectSources` over 200 × 200 m found 17 sources (Terrain 1, Mesh 12, Sphere 4) in 2.8 ms; `BuildNavMeshData` OK in 15.6 ms. A full-map build should take well under a second (not measured; F10 does it).
- **CRASH:** `NavMesh.CalculatePathFilterInternal` (the per-agent filtered query) hard-crashes the game through the Il2CppInterop span wrapper (coreclr access violation, no managed exception). Per-tank area filters therefore need either a hand-built call to the `CalculatePathFilterInternal_Injected` icall with a correct `ManagedSpanWrapper` (pointer + length), or another route (per-tank `NavMeshAgent.CalculatePath` with area mask and costs set on the agent, or global `SetAreaCost` swapped around each query).
- The probe's random sample points include some NaN/∞ entries (SamplePoints bug, harmless).
- The same coreclr crash signature (`coreclr.dll+0x1D1FDD`) also appears in dumps from Dec 16 01:16 and Dec 17 00:23, before this plugin existed; something else in the mod set hits the same kind of fault.

### 8b. Filtered path query fixed (2026-12-17)

**Cause of the crash:** the build stripped `UnityEngine.AI.NavMesh::CalculatePathFilterInternal` from GameAssembly (no method body), so the interop wrapper called a null method pointer. The engine icall `UnityEngine.AI.NavMesh::CalculatePathFilterInternal_Injected` is still in UnityPlayer.dll.

**Fix:** `BattleOverhaul\NavQuery.cs` resolves the icall with `IL2CPP.il2cpp_resolve_icall` and calls it through an unmanaged function pointer. The layout matches the game's own `NavMesh.CalculatePath` wrapper (0x182FEEA30):
`byte (Vector3* src, Vector3* dst, IntPtr path.m_Ptr, int agentTypeID, int areaMask, ManagedSpanWrapper* costs{float* begin, int length = 32})`. It calls `path.ClearCorners()` first, as vanilla does.

**In-game test** (No Tank's Land, raw log `design\probe-2026-12-17-filtered-icall.log`):
- 8/8 point pairs give results identical to vanilla `CalculatePath` (status and corner count), at the same cost (≤1.4 ms for ~1 km).
- A mask without area 0 returns PathInvalid, as does an unknown agent type, so mask and agent type are applied.
- No crash over 100+ s.

**Another observation:** in a ~100 s battle, 3 of 4 AI tanks computed only one path each. The 4th failed every tick (20/s, ~0.2 ms CPU per second in total).

## 9. Decision: where custom maps live (user, 2026-12-17)

Custom maps go in a folder inside the plugins folder so users can share them by copying one folder:
`BepInEx\plugins\BattleOverhaul\Maps\<map id>\` holding `map.json`, `height.r16`, `splat.png`, optional `trees.png` and `preview.png` (format in section 5). The loader scans that folder for the map list; the noise generator, the vanilla exporter and the editor all write the same layout there.

## 10. Slope-band navmesh: working (2026-12-17, No Tank's Land)

What it took to get a runtime-rebuilt navmesh to path as well as the map's bake:

1. **Build area = the baked navmesh's `sourceBounds`** (surface-local, transformed to world). `WorldBounds.centre` is not the play area: on No Tank's Land the tanks spawn outside it, so the first builds had no navmesh under them (SamplePosition returned ok with an Infinity hit, every path PathInvalid). Area used: x -102..898, z -314..1686.
2. **Sources from `surface.CollectSources()`** (the surface's own collection, survives in GameAssembly) rather than bare `NavMeshBuilder.CollectSources`. 634 sources, 0 NavMeshModifiers on this map.
3. **Drop what the bake did not use:**
   - the 4 `WorldBounds.colliders` walls (created at runtime);
   - trigger colliders;
   - moving bodies (226);
   - colliders the baked navmesh runs over: 383 `WoodenTrench_10m` boxes. The baked navmesh rides across their tops 1.3–2 m from the box centre line, inside the 2.5 m agent radius a real obstacle would erode. The test probes 5 points along the long axis and requires the box to be under 4 m tall, so tall rocks stay obstacles.
4. **Gap fill (closing filter) on the height grid before measuring slope.** The trenches are cut into the heightmap, so the navmesh was evidently baked before the cut. Tanks bridge them. A max filter then a min filter, radius ceil(gap/2 / cell), with the config default of 4 m (2 cells of 1.95 m at step 2), fills ditches narrower than a tank and leaves hills alone.
   - Effect on terrain steeper than 23°: 1.5% → 0.1%. Most of the map's "steep" terrain was trench walls.
   - Every AI path is PathComplete afterwards. Before the fix, paths were partial, stopping 220–475 m short at the trench lines.

**Cost:** terrain sampling ~460 ms (GetHeight per sample; GetHeights in one call would cut this), build ~210 ms, total ~690 ms once per battle.

**Slope limits through the direct icall (same 10 point pairs):**

| Limit | Path time |
|---|---|
| ≤45° | 0.4–2.1 ms |
| ≤23° | 0.3–1.6 ms |
| ≤15° | 0.2–0.7 ms |

All three limits gave complete paths, with ≤15° routes 0–2% longer. The map is flat, so the routes barely differ. The band readout samples within 1 m of the path, so it can report a neighbouring polygon's band.

**Next:** a per-tank hook on `DriverAI.TryComputePath`:
- climb angle measured at spawn → `MaskUpTo(angle)`;
- area costs scaled by how close each band is to the tank's limit;
- cache the result per tank;
- fall back to vanilla when the masked query fails.

## 11. Per-tank slope routing (2026-12-17, BattleOverhaul 0.0.2)

**Hook (`SlopeRouting.cs`):**
- Harmony prefix replaces `DriverAI.TryComputePath`.
- On the battle's first path request it builds the slope-band navmesh, about 0.4–0.7 s once per battle.
- Each tank is then routed with its own area mask and band costs through `NavQuery`.
- It writes the same fields as vanilla: `pathCorners`, `nextCornerIndex = 1`, `destination`, and clears `pathRecomputeRequired`.
- **Two-stage query:**
  - First query: the lenient mask, allowing bands up to the tank's descent limit.
  - If the route climbs a sustained stretch (6 m or more, measured over a 4 m baseline on the gap-filled height grid) steeper than the climb limit, it is re-queried with the strict mask.
  - If there is no way around, the lenient route is kept.
  - If our query finds nothing at all, vanilla runs.
- **Config [Navigation]:** "Slope-aware routing" (on), "Climb margin" (2°), "Default climb angle" (25°, used when powertrain data is unreadable).

**Climb profile (`ClimbProfile.cs`, once per driver):**
- Sprocket torque: the sum over track-drive (Propulsion) modules of `PowertrainComponent.GetOutputPeakRotationalEnergy`.
- `VehiclePowertrain.RunInfoEstimation` is incomplete in battle (outputRadius 0, torque equals the engine's), so it is not used.
- Force = torque / sprocket radius, where the radius comes from `TrackBehaviour.UpdateJob.sprocketRadius`, via a cast of `IPropulsion`.
- Power limit: sin t + c cos t ≤ F/mg. Grip limit: tan t ≤ μ − c.
  - μ is the lower of `UpdateInfo.staticFrictionCoefficient` (1.10) and `UpdateJob.frictionCoefficient` (0.80).
  - c is `rrParameters.rollingResistanceConstant` (0.031).
- Descent limit: atan μ. Both limits have the margin subtracted.
- **Example, A24 Pamafor (12 t):** engine 800 Nm → gearbox 1st 1799 Nm → each track 8276 Nm (final drive 4.6), sprocket r 0.254 m, F/W 0.55. Power limit 31.7°, grip limit 37.6° → climbs 29.7°, descends 36.7°.

**Source rules, final (`SlopeNav.Enable`):**
- **Always dropped:** world-bounds walls, triggers, and any collider on a vehicle (rigidbody root carries a `VehiclePowertrain`). Before this rule, 3 tank wheels slipped through as obstacles.
- **Bake as referee:** 5 probes along the collider's long axis look for baked navmesh inside the band a real obstacle would have eroded.
  - A static collider is dropped only if the bake ran over or through it **and** it sits flush with the gap-filled ground: its top no more than 1 m above the surroundings.
  - Anything standing clear of the ground stays solid. On Taiga the bake runs straight through all 6 storage tanks (placed after the bake, so a vanilla bug); ours blocks them, which the structure check confirms (bake 100% walkable vs ours about 35–58%).
  - A moving body (barrels, hedgehogs) is kept only if the bake routed around it.
- **Structure check:** in each build log, a walkable grid around the kept moving bodies and the 10 largest structures, map bake vs ours.

**Results:**
- **Taiga:** 4 band levels, routing with 0 fallbacks.
- **No Tank's Land:** every status path PathComplete, 0 fallbacks.
- **Trenches:** the 4 m gap fill makes every trench line crossable anywhere. The bake allowed crossing only at about half of each line (the check reports this as "LEAK" on 10 trench pieces). Lower "Slope navmesh gap fill" to make trenches block.

**Silent Border (the barn) is scenario-only:** its config has `TeamSpawnsSupported [0,0]` and loading it as a custom battle throws "Game started with game mode unsupported by the scene". The Crossroad is the same. Testing the barn needs the scenario route.

**Debug:** "Auto-start map" overrides the saved setup's `MapName` (via `SaveConfigToJSON`/`LoadConfig`) and restores `CustomBattleSetup.json` 20 s after confirm. Verified unchanged after 4 runs.

### 11b. Trenches follow the map's own crossings (user decision, 2026-12-17)

User: trenches are crossable only at the map's gaps. Tank trench-crossing ability is not modelled yet ("difficult to gauge").

**How it works (`SlopeNav.TryCarve`):**
- Applies to every static box wall up to 40 m long and 6 m thick.
- Its long axis is walked 1 m at a time. A metre counts as a crossing when the bake's navmesh lies on the wall line itself (within 0.6 m, at gap-filled ground height).
- Stretches without a crossing become NotWalkable (area 1) `ModifierBox` sources: the wall's thickness, from its bottom to 2 m above its top. Our build erodes them like a solid wall.
- Each blocked stretch is pulled back 2 m from any end that borders a crossing. The bake's gap is already shrunk by the agent radius, and our build shrinks it again otherwise.
- Flush walls lose their collider; raised walls keep it as well.
- The 4 m gap fill stays, so tanks roll through the real gaps.

**Result on No Tank's Land:**
- All status paths are PathComplete.
- Grid comparison per trench piece:
  - ours walkable where the bake isn't: 0–17 points, one piece 46;
  - bake walkable where ours isn't: 9–82 points.
- So the lines run slightly thicker than the map's, and the crossings match.
- Earlier attempts:
  - "navmesh within 2 m of the line" counted parallel navmesh beside the trench as a crossing, leaving 4783 m of 5033 m open;
  - untrimmed runs closed narrow gaps, so paths went partial at the z≈300 line.

## 12. Generated terrain: first playable version (2026-12-17, BattleOverhaul 0.0.3)

**In the menu.** "Generated terrain" is a custom battle map entry (`GeneratedMapMenu`).
- A postfix on `MapConfigurator.Initiate` appends a `MapInfo` whose `MapConfig.Identifier` and name are both "Generated terrain". The other fields are copied from the template map (default Dunes), plus Deathmatch only.
- The identifier must equal the display name. The dropdown finds its selection with `mapNames.IndexOf(BattleConfig.MapName)` and shows that string. Vanilla `mapNames` = [Defence, Dunes, Fields, No Tank's Land, Railway, Taiga]: identifiers are the names.
- A prefix on `SceneDatabase.TryGet` turns "Generated terrain" into the template scene name and flags the load. The saved setup remembers the choice.

**At load** (`GeneratedMap`, a prefix on `GameController.Initiate`, before the game mode snapshots the scene and before vehicles spawn):
1. Disable the MapMagic components (19 on Dunes).
2. Collect the spawn points: every `SpawnLocator`'s children, 56 on Dunes.
3. Build `MapGen(seed, relief, hill size)`. It is world-space noise, so all 9 tiles (main 513 + ring 129) join without seams.
   - Domain-warped fBm (rolling hills) plus masked ridged noise.
   - Spawn plateaus: flat out to 40 m, blending back to the terrain by 150 m. The target is the terrain's own lowest octave, so there is no cliff rim.
   - Normalised so the playable tile spans 0..relief.
4. For each tile: `Instantiate` the TerrainData, raise `size.y` if needed, write the heights through the `TerrainData::Internal_SetHeights_Injected` icall (the interop wrapper needs an Il2Cpp `float[,]`), and assign the data to the Terrain and the TerrainCollider.
5. Reseat the spawn points on the new ground, keeping their old height offset.
6. Write a hillshade preview (`BepInEx\BattleOverhaul-generated.bmp`): slopes over 23° darker, spawns in red.
7. `SlopeRouting.BuildNow(bakeTrusted: false)`: the slope-band navmesh is built at once from the new terrain. The map's bake is not used to referee sources.
8. Spawn check: is every spawn point on the navmesh?

Takes about 350 ms for generation plus about 0.9 s for the navmesh build, behind the loading screen.

**Rendering:** MicroSplat textures the new heights correctly, with no material work needed (Dunes sand; see design/shots).

**AI:**
- Routing recovers a tank that stands off the navmesh, or whose destination is off it. It samples within 25 m; when that returns "found" with an infinite position (the tank's own obstacle cut), it samples a ring at 6/12/18 m. It then routes from that point and drives straight there first.
- Seeds 1234, 500126 and 959782: all spawns on the navmesh, 0 vanilla fallbacks after the fixes.

**Fixed along the way:**
- Ridge streaks: the domain warp was too strong (0.45 → 0.25).
- Only 17 of 40 m relief used: fixed by normalisation.
- A cliff rim around the spawn plateaus stranded a tank off the navmesh: fixed by the plateau target and the recovery.

**Config** (`[Generated map]`):
- Template map (Dunes), Seed (0 = random, logged), Relief (40), Hill size (450).
- Enabled (debug: always generate on the template map).

**Debug:**
- "Auto-start map = Generated terrain" picks the entry through `MapConfigurator.SetMap`.
- "Auto-start screenshots" saves the setup screen and two battle shots through the `ScreenCapture::CaptureScreenshot_Injected` icall. The interop wrapper needs a stripped span method.

**Open:**
- Seed and relief controls in the setup screen (currently config only).
- Show the preview as the map's splash (it currently reuses Dunes').
- Other templates (Fields, Taiga, which have trees and props to clear).
- Ground texture painting (splat).
- Some AI tasks pick destination (0, 0, 0) (seen once); the source is not traced.
- If the mod is removed after "Generated terrain" was saved as the last map, how vanilla handles the unknown map name is untested.

### 12b. Setup-screen controls (2026-12-17)
A `MapConfigurator.DrawGUI` postfix adds rows under Map / Clouds / Fog while "Generated terrain" is selected. It uses the game's own `IGUIElementDrawer`:
- a seed input (empty = random);
- a "New seed" button;
- "Last seed N" when the seed is random;
- Relief slider, 10–80 m;
- Hill size slider, 150–1000 m.

Values go straight to the plugin config. Verified with seed 4242 and relief 60: the panel showed both values and the battle used them. Typing in the field, clicking the button and dragging the sliders are not tested (no input to the game window over Remote Control). Next steps for detail: design/generated-detail-plan.md.

## 12c. Meadow dressing and battle area size (2026-12-17, BattleOverhaul 0.0.4)

Template default is now **Railway** (9 tiles of 1000 m, heightmap 513, alphamap 512, detail 1024).

**Falling-through bug, root cause.** Railway switches one team's SpawnLocators off when GameController initiates.
`FindObjectsOfType` skipped them, so their spawn points kept the old ground height and those tanks spawned under the new hills.
Generation now collects them with `Resources.FindObjectsOfTypeAll`, filtered to objects in a loaded scene. The earlier "invisible terrain" was the camera following a tank that had fallen.

**Written in place.** Heights, ground paint, grass and trees go into the template's own TerrainData. Sprocket's BRG renderer caches each tile's TerrainData (`TerrainBRGRegisterer`: cached heightmap, detail layers and tree instances), so a copied TerrainData is never drawn.
- The registerers are disabled while we write and enabled afterwards, which makes them re-cache everything.
- `TerrainRestore` keeps each tile's original heights, size, trees, alphamaps and detail layers (bytes), and writes them back on `GameController.Release` or before the next battle.
- Untested: a vanilla Railway battle straight after a generated one, in the same session.

**Engine icalls used (UnityEngine.TerrainData::...):**
- `Internal_GetHeights_Injected` / `Internal_SetHeights_Injected`
- `Internal_GetAlphamaps_Injected` / `Internal_SetAlphamaps_Injected`
- `GetDetailLayer_Injected` / `Internal_SetDetailLayer_Injected`
- `SetTreeInstances_Injected(self, span*, bool)`; TreeInstance is 40 bytes

Getters return the Il2Cpp array, with its data at +0x20. Setters take a ManagedSpanWrapper.

**Dressing (Dressing.cs):**
- **Ground:** light and dark grass in about 140 m patches, dark grass under forest, rocky grass from 13–21°, dirt from 23–31°, rare sparse-grass and gravel specks. Layers are found by name. Outer tiles that only have light grass still get painted.
- **Grass:** each detail prototype copies the template's own density (90th percentile of the non-zero cells, 1–2 on Railway) and coverage (share of cells planted). There is none on rock or dirt and it is thinner under trees; flowers grow in drifts.
- **Trees:** forest patches from 380 m noise, with cover above about 0.6, plus rare lone trees, on a jittered 9 m grid.
  - None within 70 m of a spawn point or on slopes over 24°.
  - The template's prototypes are used; rocks are skipped, and layer-24 big trees go mostly in forest interiors.
  - Seed 1234 planted about 17,800 trees over 3 km.
- **AI paths:** each trunk becomes a not-walkable ModifierBox (`SlopeNav.Blockers`). The template's 904 "Tree Obstacle" NavMeshObstacles are switched off.
- **Result:** paths complete with 0 vanilla fallbacks. The navmesh build stays about 1 s.
- **Untested:** whether `BRGTerrainTreeRemover` (tree destruction) sees our instances.

**Battle area (BattleArea.cs, setting "Battle area", setup slider 400–2800 m, default 1000).**
- The four WorldBounds walls move around the same centre, `WorldBounds.size` follows, and the border graphic is scaled.
- Spawn locators spread out with the walls. Each spawn's height above the old ground is measured before the move; measuring it after the move put tanks inside the ground, and they flipped.
- The navmesh is built over the battle area plus 60 m (`SlopeNav.AreaOverride`), not over the template's bake.
- Railway only collides on its middle tile. Every tile the area reaches gets its TerrainCollider switched on; without that, the moved spawns fell through.
- **Maximum size:** the full-resolution terrain around the border centre, less the wall thickness and 40 m.
  - Railway: border centre (500, 481), vanilla area 750 x 878 m; up to about **2850 m**.
  - Dunes: 1 km main tile; about 900 m.
  - Going further would need extra or stretched tiles; stretching costs heightmap detail, since there are 513 samples per tile.
- **Test:** a 2000 x 2000 m area, all 57 spawns on the navmesh, 0 fallbacks, generation 2.8 s.

Screenshots: shots\generated-meadow-battle.png, shots\generated-meadow-preview.png (trees in green, spawns in red).

## 12d. Defence tests: cloned tiles, donor map, Taiga snow (2026-12-17)

Templates surveyed:
- **Defence:** 9 tiles of 1 km, HDRP/TerrainLit, grass meadow_03_3/03_4, no trees. Border centre (500, 1020), vanilla area 1497 x 1378 m.
- **Taiga:** 4 tiles of 500 m. MicroSplat shader 'Taiga'. Layers SnowLayer, WindsweptSnow, SnowDirt; snow firs; no grass.

1. **Cloned tiles work (TileGrid.cs).**
   - A 4 km battle area on Defence cloned 16 tiles: `Instantiate` of a main tile GameObject plus a copy of its TerrainData, assigned to Terrain and TerrainCollider.
   - Clones draw, including grass through BRG, and collide: the player tank stood on a cloned tile.
   - 25 tiles generate in 5.1 s. Clones are destroyed when the battle ends.
   - Spawn groups wider than the area are shifted in, and single points are clamped (Defence spreads one group over 2.7 km).
   - The setup slider now goes to 4000 m.
2. **Donor map behind the loading screen works (Donor.cs).**
   - `SceneManager.LoadSceneAsync(name, Additive)` is started in the `SceneDatabase.TryGet` redirect, ahead of the battle scene.
   - `sceneLoaded` fires before the battle initiates: Taiga reported 0.3 s from request to loaded, plus a 13 ms handler. The handler switches the donor's 9 roots off, keeps the layers and tree prefabs (`DontUnloadUnusedAsset`) and unloads the scene.
   - One root throws a NullReferenceException on SetActive(false), probably Player or Trax Camera, whose OnDisable expects an initiated scene. It is caught; the battle runs normally and spawns stay correct (the donor's own locators are inactive).
   - Untested: total loading time against a plain battle, a second battle in the same session (assets kept), and leaks.
3. **Taiga's ground and trees on Defence work.**
   - HDRP/TerrainLit draws Taiga's TerrainLayers without its MicroSplat shader.
   - Snow roles: base SnowLayer, patches WindsweptSnow, steep WindsweptSnow, bare SnowDirt. Defence's grass is cleared and 21,375 snow firs planted.
   - Problem: the snow is overexposed under Defence's lighting. The fix is to copy the donor's sky/exposure Volume profile and sun settings (EnvironmentController: sun, moon, skyVolume).
   - Defence's far-distance forest cards and Meadow hill meshes stay at their old heights; they need hiding.

Settings: "Biome" = Template / Meadow / Snow (config only so far; no setup-screen dropdown yet).

Night and weather, from the dump:
- `EnvironmentController` has sun and moon lights, `SetTimeCycleFraction`, fog distance, cloud mapping and a sky Volume.
- `MapConfigurator` already has TimeOfDay (Name, TimeCycleFraction) and FogPreset (Name, AttenuationDistance) presets.
- `Sprocket.Weathering.Weather` is tank grime, not weather.

## 12e. Biomes on their own maps (2026-12-17)

Now that cloned tiles remove the size limit, each biome runs on its own vanilla map, so sky, exposure, sun and sounds match the ground.
- Meadow uses Railway, Snow uses Taiga, Desert uses Dunes.
- "Template map" is now a debug override (empty by default). With an override, the biome's map becomes a donor, as in §12d.

Biome dropdown in the setup panel: Meadow / Snow / Desert.

TemplateProps.Hide switches off drawn or colliding objects under the 'Environment' root, such as rails, storage tanks, planes and dead-fir props. It keeps any branch holding terrain, lights, Volume, probes, WindZone, cameras, WorldBounds, SpawnLocator or NavMeshSurface. Taiga keeps its World Bounds under Environment; switching it off broke the border.

Results at 2 km, seed 1234:

| Biome | Map | Tiles | Trees | Spawns on navmesh | Routing fallbacks |
|---|---|---|---|---|---|
| Snow | Taiga | 36 | 17,227 | 46/46 | 0 |
| Desert | Dunes | 9 | none | 56/56 | 0 |
| Meadow | Railway | – | – | 57/57 | 0 |

Snow is correctly exposed under Taiga's sky.

Custom asset folders: the engine has `AssetBundle::LoadFromFile_Internal_Injected` and `LoadAsset_Internal_Injected` in UnityPlayer.dll, and the interop has AssetBundleModule. Bundles built in Unity 6000.3.21f1 HDRP can be loaded at runtime.

## 12f. Generated roads (2026-12-17)

**Network (Roads.cs).**
- Nodes: spawn groups (spawns within 150 m are grouped), waypoints on gentle ground (about 1.5 per km², 2 to 10), and 2–3 map exits.
- Links: a minimum spanning tree plus N/4 loops. Each exit connects to its nearest node.
- Routing: A* on a 10 m grid.
  - Cost per step: length × (1 + 1.5·(grade/5%)² + 0.6·wander noise). Steps over 14% grade add a ×40 penalty.
  - Roads already laid cost ×0.35, and reaching one ends the route, which makes a T-junction.
  - Bug fixed: a road starting from the end of an earlier road ran back along it, fragmenting the network. The roads at a route's start are now excluded from merging and from the discount.
- Smoothing: Chaikin ×3, then resampled every 4 m.
- Level profile: the terrain height along the road, box-smoothed (±32 m, two passes). An end that meets another road takes that road's level, eased in over 80 m.

**Junctions.** A joining road is extended to the nearest point on the other road's centreline. The nearest-road rule then keeps the trunk's ditch out of the junction mouth.

**Terrain (MapGen.Height).**
- The terrain blends to the road level over half-width 3.5 m plus a 14 m shoulder.
- Ditches: 0.7 m deep, centred 1.9 m beyond the road edge, ±1.5 m wide. They fade within 18 m of a road's ends and near spawn plateaus.
- Spawns, trees and the navmesh all read the same height function.

**Dressing.**
- Road layer by name:
  - Meadow: Dirt or Gravel (RailwayGravel).
  - Snow: SnowDirt at 80% mixed with WindsweptSnow (at 50% it was invisible; pure SnowDirt read as black asphalt).
  - Desert: none.
- Railway tiles hold 1–4 layers each, so the road layer is added to the tiles that lack it (it renders under MicroSplat 'RailwayTerrain').
- No trees within 8.5 m of the centreline; grass fades out by 6.5 m.

**Navmesh and AI.**
- Road area 12: rotated ModifierBoxes every 12 m.
- `Navigation / Road preference by mood` = "Calm 3, Defensive 2, Fearful 1.5, Aggressive 1.2, Sneaky 0.7, Other 2".
  - p > 1: off-road areas cost p×.
  - p < 1: the road area costs 1/p×.
- AIOverhaul publishes each tank's mood as AppDomain data `Sprocket.AIMood.<root instance id>`. Neither plugin references the other.

**Results at 2 km, seed 1234:**

| Biome | Roads | Spawns on navmesh | Routing fallbacks |
|---|---|---|---|
| Meadow | 12 roads, 7.3 km, built in 63 ms | 57/57 | 0 |
| Snow | 528 road boxes | 46/46 | 0 |
| Desert | 5.0 km | 56/56 | 0 |

Routing logged "road moods Calm n", so the AIOverhaul link works.

An earlier Snow run hit about 1,700 vanilla fallbacks that kept climbing, probably one tank repeatedly asking for a path. It did not recur. Slope routing now logs the first 6 fallbacks with start, destination and navmesh samples.

**Debug screenshots.** With "Auto-start screenshots" on, a third and fourth image are rendered from a temporary camera into a RenderTexture: one along the longest road, one at a junction. Grass is not drawn in them.

**Road surface on MicroSplat maps.** Taiga and Dunes have no suitable road layer; Dunes holds DunesSand and one 'microsplat_layer_Albedo_2K...' layer. Their MicroSplat shaders sample baked texture arrays, so a new TerrainLayer would not draw. Roads there need our own overlay (a ribbon mesh or HDRP decals) with our own textures and height or displacement maps, built in the Unity project.

## 12g. Custom team spawns (2026-12-17)

Each Deathmatch team has one SpawnLocator: `DeathmatchGameMode.teams[i].spawnPoints`. Its child transforms are the points. CustomSpawns.cs finds them with FindObjectsOfTypeAll, so inactive locators are included.

**Settings:**
- `Spawns` = Map / Opposite / Diagonal / Random. Default Opposite.
- `Spawn distance` in metres; 0 = automatic (85% of the room the area allows).
- Both are in the setup panel; the slider shows only when the layout is not Map. Not clicked through in game yet.

**Placement:**
- Team centres sit on a circle around the battle-area centre: Opposite on a cardinal axis, Diagonal at 45° plus a multiple of 90°, Random at any angle (set by the seed).
- Centres stay at least 130 m inside the border. Each is nudged to the flattest spot within 120 m, so the actual separation differs a little from the one asked (Diagonal: asked 1200, got 1057).
- Points form rows of 6, 20 m apart sideways and 25 m between rows. Rows run back from the front, all facing the enemy. The locator and its points are rotated to face the enemy too.
- Only team points get spawn plateaus and road nodes. Previously every locator in the scene did, including unused ones.

**Road fix found while testing.** A route stopped at any earlier road, even one not yet connected to its own destination, which stranded a piece of road. Tree links are now routed in the order Prim's algorithm adds them, each from its new node towards the network, so any road a route reaches is already connected. Loops and exits come last.

**Results** (0 routing fallbacks in all three):

| Biome | Layout | Area | Separation | Spawns on navmesh | Roads |
|---|---|---|---|---|---|
| Meadow | Opposite | 2 km | 1509 m | 57/57 | connected, one loop |
| Snow | Diagonal | 2 km | 1057 m | 46/46 | – |
| Desert | Random | 3 km | 2329 m | 56/56 | 17 roads, 11.5 km in 101 ms |

The spawn check counts every locator, including unused ones.

## 12h. Minibiomes (2026-12-17)

MiniBiomes.cs: regions come from a jittered grid of seed points (`Minibiome size`, default 500 m), each assigned a profile by weighted hash.
- Region borders are warped by noise (±25% of the size) and blended softly over about 65 m.
- The blended profile is cached on an 8 m grid over every tile, then interpolated. Building the cache takes about 36 ms.

A profile (`Mix`) sets:
- **Trees:** forest-noise threshold (Lo), cover inside forest (Max), lone-tree chance (Scatter), and the big-tree share.
- **Grass and flowers:** density multipliers.
- **Ground:** a bias towards the dark/Alt layer, a sparse-grass multiplier, and bare-layer patches.

| Set | Profiles (weight) |
|---|---|
| Meadow | GrassyField (0.30), SparseWoodland (0.30), DenseForest (0.25), DryHeath (0.15) |
| Snow | OpenSnow (0.30), SparseTaiga (0.30), DenseTaiga (0.25), Tundra (0.15) |
| Desert | none |

The tree planter, ground painter and grass painter all read `Regions.At(x, z)`. The preview tints regions in order: field yellow, woodland light green, forest dark green, heath brown.

Results at 2 km, seed 1234:

| Biome | Regions | Trees (before minibiomes) | Spawns on navmesh |
|---|---|---|---|
| Meadow | 10 / 8 / 2 / 5 | 10,182 (17,727) | 57/57 |
| Snow | 10 / 8 / 2 / 5 | 9,867 (17,227) | 46/46 |

Generation time was unchanged (3.05 s), with 0 routing fallbacks. Both biomes draw the same region layout for the same seed (same hash); a per-biome salt would vary it.

Config: `Minibiomes` (on) and `Minibiome size`; not in the setup panel. Minibiomes are the natural key for the planned asset folder, e.g. placing `TaigaHouse_*` only in OpenSnow/Tundra near roads.

### 12i. Asset folder and structures (2026-12-17)

- Folder: `BepInEx\plugins\BattleOverhaul\Assets\<Meadow|Snow|Desert>\` (created on first run). An asset belongs to a biome by its folder or by a name prefix (Meadow/Railway, Snow/Taiga, Desert/Dunes); the next word is its kind: `TaigaHouse_01` is a House.
- Formats: OBJ + MTL (map_Kd, map_Bump/norm, map_Mask, else `<name>.png`, `_n.png`, `_m.png` beside it) on HDRP/Lit; `<name>_col.obj` gives a mesh collider, else a fitted box. Unity `.bundle` files (6000.3.21f1, HDRP) load every prefab inside under the same naming. Loaded once and kept between battles.
- Placement (Structures.cs): buildings (House, Barn, Shed, Hut, Cabin, Building, Church, Ruin, Farm) in villages of 2-6 along roads, 1.2 per km², 260 m apart, 220 m from spawns, outside thick forest, set back past the ditch, facing the road, each on a levelled pad (MapGen pads, 8 m blend). Other kinds are props, 0-2 per building. Fences/walls/hedges run along the village stretch outside the ditch. Rocks/stones/boulders: 40 per km², more in bare minibiomes, sunk 25 %. Trees and grass keep clear. Colliders go into the navmesh.
- Test (Snow, 2 km, seed 1234, placeholder models): 5 villages, 20 buildings, 24 props, 91 fence pieces, 160 rocks; 295 placed; 46/46 spawns on the navmesh; 0 routing fallbacks. Shots: structures-taiga-village.png, structures-taiga-map.png.
- The test models are pipeline placeholders only. World assets aim for realism and detail, not the tank style guide.

### 12j. Ground textures from the asset folder (2026-12-17)

- Folder `<Biome or map>Ground_<Layer>` (e.g. `Snow\TaigaGround_SnowLayer`) holding an ambientCG set as shipped (Color, NormalGL/DX, Roughness, AmbientOcclusion, Displacement). `<Layer>` = a layer name or its start, an index, `Road` (the biome's road layer; on Dunes the spare second slot), or a role (`Base`, `Forest`, `Alt`, `Bare`, `Steep`), which is added as a new layer instead of replacing one. Optional `scale.txt` multiplies the layer's UV scale.
- MicroSplat facts: `_Diffuse` array = RGB colour + A height; `_NormalSAO` = R smoothness, G normal y, B AO, A normal x (DXT5, sRGB colour / linear normal). Slices follow the full tile's layer order. `_PerTexProps` (32x32 float) has one column per slice, row 0 = UV scale xy + offset. Taiga 3 slices 1024 px, Dunes 2 at 1024, Railway 6 at 2048. Railway's shader takes 8 layers (two `_Control` maps), so only 2 roles can be added there.
- MicroSplat rebuilds each tile's material from `MicroSplatTerrain.templateMaterial` on Sync: the new arrays go on the template (originals restored on release) and on each tile material. Arrays are rebuilt at up to 2048 px; untouched slices are read back from the GPU (CopyTexture to a 2D texture, Blit, ReadPixels).
- New height maps are matched to the mean and spread of the slice they replace: full-range ambientCG displacement made Dunes' sand swim (parallax).
- Railway tiles hold layer subsets in other orders; a tile is given the full list (plus added layers) right before it is repainted.
- Minibiomes have a `New` share (GrassyField 1, DryHeath 0.85, SparseWoodland 0.5, DenseForest 0): the painter moves that share of each role onto the added layer, so the map's own textures stay in the forests.
- Fixed along the way: Dunes' MapMagic "Draft Terrain" LODs (129 px, original dunes) were switched back on after the grid hid them and cut through the map; they are now destroyed under the grid. MicroSplat's per-tile `_PerPixelNormal` maps (baked from the original heights, copied into clones) lit the old dunes and showed tile seams; each tile now gets a map from the generated heights (encoding read off the original: XYZ, up in G, error 0.004).
- Sets used (ambientCG, CC0): Taiga Snow004 / Snow008A (scale 2.5) / Snow012 (road); Dunes Ground093C / Ground102 (road); Meadow Grass004 (Base), Ground037 (Forest), with Grass001, Ground048, Ground068 present but without room on Railway.
- Shots: ground-dunes-road.png, ground-dunes-sand.png, ground-taiga-snow.png, ground-meadow-grass.png.
- Railway full (8 layers): Base and Forest are added; Alt takes FieldsSparseGrass's slot, Bare takes RailwayGravel's, Steep replaces RailwayRockyGrass (renamed slots so the painter draws them in their role). Taiga's own slices carry no height (alpha 0), so new snow heights are flattened to match.
- The 8-layer cap is MicroSplat's compiled shader variant (two _Control maps), not the map; a scene of our own does not lift it unless we bring a shader compiled for more layers (Unity 6000.3 + MicroSplat source, which we do not have) or draw extra detail with decals/meshes. Reference look for a future own region: user's screenshots of mixed meadow, scrub, birch copses, dirt tracks, farm buildings, trenches (2026-12-17).

### 12k. Road decals (2026-12-17)
- Roads are HDRP decal projectors (one per 4 m road segment, road coordinates continued by uv scale/bias) with our own shader BattleOverhaul/RoadDecal: HDRP's Decal.shader with RoadDecalData.hlsl (parallax occlusion, 4 tyre ruts with tread lugs, ragged edges, slope guard from depth-derived normals). Source in UnityAssets\Assets\Bundles\roaddecal; built by RoadDecalSetup.Run; embedded in the DLL as Resources\roaddecal.bundle.
- Unity 6 bundle loading under Il2CppInterop: LoadFromFile_Internal_Injected and LoadAsset_Internal_Injected return GC handles (il2cpp_gchandle_get_target); the interop wrappers fail (string span marshalling missing). AssetFolder.OpenBundle / LoadBundleAsset call the icalls directly.
- The HDRP asset supports decal layers but the game camera's frame settings had them off, so decals hit tanks. We override DecalLayers on per camera and put terrains on rendering layer 6; projectors use mask 64.
- Meadow road texture: ambientCG Ground107 (MeadowGround_Road), also replaces the terrain's road layer.

### 12l. Grass, gloss and heightmap detail (Meadow tuning)

- **Grass renderer**: terrain grass is drawn by `BRGInstancedRenderer.TerrainBRGRegisterer`, not Unity's detail renderer. Distance: per-terrain `_detailDistance` (100 m on Railway) plus static `s_detailRenderDistance` (float.MaxValue = no cap); `ApplyDetailRenderDistance()` applies it. Setting "Grass distance" (default 600 m), restored on release.
- **Grass prefab redirect**: a terrain grass prefab carries `BRGTerrainDetailOverride.overridePrefab`; the BRG draws that prefab instead. Tinted clones must clone and retarget the override too (GrassTint.TintedPrefab).
- **Grass tint**: NatureManufacture foliage material (`_BaseColorMap` × `_HealthyColor`/`_DryColor`). Greyscale copy normalised to mean 0.5 linear; colour = 2 × the average linear colour of the grassy terrain slice. Up to 4 tints per tile (similar layers merged); each detail cell picks a tint at random in proportion to the painted weights.
- **Gloss**: MicroSplat `_NormalSAO` R = smoothness. Railway's own slices: 0.03–0.38; our ambientCG sets came out 0.44–0.73 (Base 0.73). "Ground gloss" (0.4) scales R for every slice when the arrays are rebuilt (only on maps where ground textures rebuild the arrays).
- **Heightmap detail**: tiles are 1000 m at 513 (1.95 m cells); ditches about 3 m wide stair-stepped. "Terrain detail" 1025 (0.98 m) makes them smooth; restored to 513 on release. Shots: shots/ditch-1025.png, shots/grass-tint.png. Per-pixel normal map stays 513 px.
- **Ground grade** (2026-12-17): per-set `grade.txt` (`mean = #RRGGBB` sRGB average to match via linear per-channel gain; `saturation = x`) and `scale.txt` (multiplies MicroSplat per-texture UV scale: >1 = smaller). Meadow: Base #47552E sat 0.85 ×2.5, Alt #3C4D27 sat 0.85 ×2.5, Forest #5A5436 ×2. Grass tint follows.
- **Ditch paint**: inside the ditch band slope rock/dirt layers, gravel specks and bare patches are suppressed and the dark grass share raised 30% (finer heightmap made walls pass the 13° rock threshold, giving orange patches). DitchDepth 0.7 → 0.5.
- **2049 heightmap**: 37.8 M samples, map generation 41 s (vs 513: ~2.4 M). Per-pixel normal map now follows the heightmap resolution (DXT5-compressed above 1024 px). Shots: shots/ditch-2049.png, meadow-graded.png, grass-sight.png.

### 12m. Farmland and Scrub minibiomes (2026-12-18)
- Reference shots the Meadow look follows are saved in design\reference (meadow-reference-1..3.jpg): wildflower meadow with field strips and spruce edges, pine clearing with scrub, flowering shrub bank by a road.
- Railway slot audit: all 8 slots full (0 vanilla light grass, 1 Alt, 2 Steep, 3 Bare, 4 vanilla dark grass, 5 Forest, 6 Ditch, 7 Base). The vanilla grass slices 0 and 4 only duplicated Base/Alt (graded to the same colours), so they are retired when both Base and Alt sets exist: new roles Field (Poly Haven farm_furrows, straight.txt, 2.1 m) and Stubble (withered_grass, 2 m) take them. These slots keep their layer names (tiles are told apart by them); GroundTextures.InPlaceOf maps role to layer name and the painter redirects light/dark to Base/Alt.
- straight.txt in a set folder: tiled a whole number of times per slice as shot (no turned stamps), so furrows stay parallel. Furrows run along world x; parcels are laid out long side along x.
- Farmland.cs: 48 x 210 m parcels, staggered ends, borders warped by noise, kinds ploughed/stubble/ley, 2.5 m grass margins, 30% of long borders hedged. Whole parcels drop out where the Farm share is low.
- Mix.Farm and Mix.Bush (share of small picks planted as bushes). New minibiomes Farmland 0.16 and Scrub 0.08.
- Bushes are no longer nav blockers.
- Gap: all three references show dark spruce/pine; our own trees are deciduous only.
- Conifers (2026-12-18): Prerender trees gained a conifer growth form (stem to the tip, limbs in whorls, length from the crown envelope; shoots drawn on cards). Needle sprays are painted procedurally (NeedleAtlas): no CC0 conifer leaf sets exist. Norway spruce (Bark014) and Scots pine (Poly Haven pine_bark), mature and young. Mix.Conifer / Mix.Pine pick them per minibiome: DenseForest mostly spruce, DryHeath mostly pine, Farmland and hedgerows broadleaf.
- Farmland verified in game (2026-12-18, shots/farmland-oblique.png, farmland-hillside.png): furrows read as rows, margins and strips read from a distance. Stubble graded to #9C8857 (it came out near white ungraded); ley shifts 45% back to Alt (it was a flat lime). Debug "farmshots" in Generated map skip points screenshots 2–5 at the nearest farmland parcel. The dressing log line now counts conifers, bushes and hedgerow plants (one map: 27922 conifers, 3780 bushes, 2463 hedgerow plants).
