# Vanilla map assets: catalogue and runtime access

Read-only research, 2026-12-17. Game: Unity 6000.3.21f1, IL2CPP, HDRP. Follows `research-maps.md` §1–5.

Method: a scratch SerializedFile reader (`%TEMP%\claude\s\951217973868\scratchpad\assets\cat`, built on `tools\sf`) walked every
`levelN` hierarchy (GameObject/Transform/MeshFilter/MeshRenderer/colliders/LODGroup/MonoBehaviour script names), decoded
`TerrainData` (terrain layers, detail prototypes, tree prototypes, tree instances) and read mesh bounds from the sub-mesh AABBs.
Sizes are mesh-local bounds in metres (W x H x D) **before** the instance scale. Scene instances are grouped by their render meshes.
Prefab links do not exist in a player build, so "prefab" below means "same meshes + components".

Key findings first:
- **Vanilla maps hold very few placed props.** Most of the look comes from terrain trees, terrain detail (grass) and terrain layers.
  There are **no buildings, ruins, walls, bridges or wrecks** in any battle map. The only structures are a barn (Silent Border) and
  liquid storage tanks (Taiga), and both are static-batched (see below).
- **Nothing map-related is in `Resources` or Addressables.** Resources holds only MapMagic biome presets and TMP shaders. Addressables
  hold only `vehicle_assets_*`. Every map asset is reachable only by loading its scene.
- **Real prefab assets in the build** (instantiable once loaded) are limited to the terrain tree and detail prototypes and a few
  referenced prefabs: `WoodenFence_destroyed`, `SuspensionTestBump`, `Rail_20m`, `ATMine`, `LandmineDetonationEffect`,
  `OakTreeBend/OakTreeFall`, `SnowTreeBend/SnowTreeFall Variant`, `ProjectileImpactEffect/Mark`. Every other prop exists only as a scene
  instance and has to be cloned from a loaded scene.
- **Static batching blocker.** Objects marked static were batched at build time into `Combined Mesh (root: scene) N` meshes inside
  `levelN`. Those meshes are not CPU-readable (`m_IsReadable = 0`) and are in world space. Their original meshes are **gone from the
  build**. This affects wooden trenches, liquid tanks, barn walls, some rocks, concrete steps, slope ramps, RAM road meshes, distant
  forest cards and Meadow hills where noted. A clone of a batched renderer will not render correctly once it is moved.

---

## 1. Summary table

Category: veg = vegetation, rock, bld = building, fort = fortification, infra = infrastructure, deco = decoration.
"Batched" means the visual mesh was lost to static batching (only colliders and materials survive). Maps: SB = Sandbox, NTL = No
Tank's Land, FLD = Fields, CRX = The Crossroad, AMB = Ambush, TAI = Taiga, SIL = Silent Border, RWY = Railway, DUN = Dunes, DEF = Defence.

### 1a. Terrain trees (TerrainData.treePrototypes; prefab assets)
| Asset (prefab) | Cat | Size (m) | Maps (instances) | Gameplay components | Notes |
|---|---|---|---|---|---|
| prefab_Baked_05_Poplar | veg | 14.5 x 24.4 x 12.3 | SB 384, CRX 566 | layer 24 Tree, CapsuleCollider, DestructableTree, LODGroup (5 LODs incl. cross billboard) | sharedassets17 |
| prefab_Baked_04_Poplar | veg | 12.4 x 21.8 x 12.3 | AMB 77 | same as above | sharedassets22 |
| prefab_Baked_03_Poplar | veg | 10.7 x 18.2 x 11.5 | SB 280, AMB 200, RWY 256 | same | sharedassets17 |
| prefab_Baked_02_Poplar | veg | 6.5 x 13.2 x 6.4 | SB 166, CRX 35, RWY 787 | layer 21 Foliage, Capsule, DestructableTree, LODGroup | sharedassets17 |
| prefab_Baked_01_Poplar | veg | 4.3 x 7.8 x 4.5 | SB 102, CRX 27, AMB 19, RWY 1598 | layer 21, Capsule, DestructableTree, LODGroup | sharedassets17 |
| prefab_Baked_00_Poplar_plant_A | veg (sapling) | 2.1 x 3.2 x 1.8 | SB 287, AMB 69, RWY 414 | layer 21, Capsule, DestructableTree, LODGroup | sharedassets17 |
| prefab_grey_willow_04 | veg (bush) | 4.2 x 3.1 x 4.5 | SB 358, CRX 31, AMB 30 | layer 0, LODGroup, **no collider** | sharedassets17 |
| prefab_grey_willow_01 | veg (bush) | 1.4 x 2.1 x 1.8 | CRX (prototype, 0 placed) | layer 0, LODGroup, no collider | sharedassets20 |
| prefab_maple_bush_04 | veg (bush) | 2.4 x 4.5 x 2.4 | CRX 88 | layer 0, LODGroup, no collider | sharedassets20 |
| Fir_04_Standalone_cheap(_Static_Snow) | veg | 8.8 x 20.4 x 8.5 | TAI 1333 (snow), SIL 551 | layer 24, Capsule, DestructableTree, LODGroup (5) | sharedassets24 / 25 |
| Fir_05_Standalone_cheap_Static_Snow | veg | 5.3 x 18.5 x 5.4 | TAI 12 | layer 24, Capsule, DestructableTree, LODGroup | sharedassets24 |
| Fir_01_Plant(_Static_Snow) | veg (sapling) | 3.8 x 5.5 x 4.2 | TAI 296 (snow), SIL 48 | layer 21, Capsule, DestructableTree, LODGroup | sharedassets24 / 25 |
| BrokenTree | veg (stump) | 0.6 x 1.6 x 0.6 | NTL 885 | layer 24, Capsule, DestructableTree, LODGroup | sharedassets18 |
| prefab_m_rock_01 | rock | 1.1 x 0.6 x 1.2 | AMB 30 | layer 0, LODGroup, no collider | sharedassets22 (meshes in 17) |
| prefab_Rock_01_grass / Rock_02 / Rock_02_grass | rock | 2.4 x 1.2 x 2.5 / 2.5 x 0.6 x 2.1 | RWY (prototypes, 0 placed) | LODGroup; Box or MeshCollider child | sharedassets26; the only intact Rock_01/02 meshes in the build |

Note: tree colliders are what `TreeDestruction` and `TreeBenderVehicleModule` hit. `DestructableTree` fields (`mass`, `maxBendBackForce`,
`bendLayer`=14, curves, effects) differ per prefab: a sharedassets17 tree has 10 / 500, a Taiga fir 2000 / 250000.

### 1b. Terrain detail (grass) prototypes (prefab assets, rendered by BRG)
| Asset | Cat | Size (m) | Maps | Notes |
|---|---|---|---|---|
| prefab_Terrain_grass_meadow_03_1 | veg | 1.1 x 0.4 x 1.0 | SB, CRX, AMB, SIL, RWY | `BRGTerrainDetailOverride` points to the LOD prefab `prefab_grass_meadow_03_1` |
| prefab_Terrain_grass_meadow_03_2 / prefab_grass_meadow_03_2 | veg | 1.2 x 0.7 x 1.1 | CRX, AMB, RWY | sharedassets19 |
| prefab_Terrain_grass_meadow_03_3 / _03_4 | veg | 1.4 x 0.7 x 1.2 / 0.7 x 1.6 x 0.8 | DEF | sharedassets28 (dry grass) |
| prefab_Terrain_grass_meadow_02_cross_1 | veg | 0.6 x 0.7 x 0.7 | CRX | sharedassets20 |
| prefab_Terrain_grass_meadow_02_4 | veg | 0.4 x 0.5 | RWY | sharedassets26 |
| prefab_Terrain_flower_bouncing_bet_01_cross_1 / _detailed_1 | veg | 0.2 x 0.7 x 0.2 | SB | sharedassets17 |
| prefab_Terrain_flower_common_poppy_01_1 | veg | 0.5 x 0.7 | RWY | sharedassets26 |
| prefab_Terrain_flower_goldenrod_01_3 | veg | 0.2 x 1.0 | RWY | sharedassets26 |
| prefab_grey_willow_04_terrain | veg (bush as detail) | 4.2 x 3.1 x 4.5 | SB | detail version of the willow |
| SmallRocks_dry / SmallRocks_wet | rock (pebbles) | 1.9 x 0.2 x 1.5 | SB, AMB (dry); NTL (wet) | sharedassets17 / 18; also placed loose in TAI |

Not used by any map but present: `prefab_Terrain_flower_chamomile_01_1`, `prefab_Terrain_grass_meadow_02_detailed_1` (sharedassets19).

### 1c. Placed scene props (scene instances only, except where noted)
| Asset | Cat | Size (m) | Maps (count) | Gameplay components | Notes |
|---|---|---|---|---|---|
| WoodenFence_single | infra (fence) | 0.2 x 1.0 x 1.9 | CRX 80, SB 10 | layer 14 Soft Obstacle, **SoftObstacle** (`destructionPrefab` = WoodenFence_destroyed), BoxCollider **trigger**, LODGroup (LOD0, LOD1, Shadow) | Grouped in 10-piece `WoodenFence_20m` parents. HDRP/Lit `WoodenFence`. Debris meshes (post, debrisTop/Bot) live in the destroyed prefab |
| CzechHedgehog | fort | 3.4 x 3.5 x 2.9 | NTL 33, SIL 6, SB 4 | layer 17 Rammable, **HardObstacle** (breakForce 30000), Rigidbody, BoxCollider(s), LODGroup (3) | Instance scale 0.5–1.4 |
| WoodenTrench (2m / 10m) | fort | 2.2 x 1.8 x 8.4 | NTL 201, SB 3 | layer 0, 2 BoxColliders, LODGroup | **Batched**; only `WoodenTrench_2m_LOD2` survives (sharedassets17). Materials `WoodenTrench_2m`, `_dry` |
| ATMine | fort (mine) | – | SIL (generated) | prefab asset used by `MineFieldGenerator` (+ NavMeshModifierVolume) | Spawned at runtime by `MineFieldInitiateStageEvent` |
| VehicleRamp | infra | 0.6 x 0.1 x 2.0 | NTL 20 | layers 0 and 20 Wheel Obstacle, HardObstacle (30000), Rigidbody, Box, LODGroup | sharedassets18 |
| WoodenPlanks | infra | 3.1 x 0.1 x 5.6 | NTL 5 (all inactive) | layers 0 and 20, Box | sharedassets18 |
| Rail (Rail_20m prefab) | infra (rail) | 2.0 x 0.2 x 20 per piece | RWY (1 line, 1000 m) | layer 0, Box, LODGroup (4); `ObjectArrayGenerator` (prefab, spacing, count) | Rail_20m is a prefab asset (sharedassets26) |
| RAM roads (RamSpline) | infra (road) | spline mesh | CRX 2, RWY 2, AMB 1 (`Main Road`, 187 x 874 m) | RamSpline/NmSpline; layer 0 or 4 | CRX/RWY meshes **batched**; AMB mesh intact in level22. Materials `M_Road_01` (LayeredLit), `M_Road` (Lit) |
| RAM rivers, lakes | infra (water) | stream 394 x 78 m etc. | SB (4 streams, 2 lakes) | RamSpline / LakePolygon, layer 4 Water, no colliders | Meshes in level17. Shader `NatureManufacture/HDRP/Water/River Offset` |
| MudPool | infra (water/mud) | 10 x 1 x 10 | NTL 5 (inactive) | BoxCollider trigger + **FluidDrag**, layer 4 | Batched visual, material `M_Ground_Meadow_Wet_Soil_01` |
| Barn (Left/Right Barn) | bld | door 5.1 x 3.0 | SIL 2 | MeshCollider (`BarnWalls_SolidifiedCollision`), Box, Animation (doors, driven by `AnimationPlayStageEvent`) | Walls **batched**; only door mesh and wall collider survive (sharedassets25) |
| LiquidStorageTank_SnowVariant | bld (industrial) | 5.1 x 0.5 x 2.4 (collider) | TAI 6 | Capsule + Box colliders, LODGroup | **Batched**, no surviving mesh |
| cliff_base / cliff_piece / cliff_overpaint (grey) | rock | 2.3–22 m long, 2.4–9.8 m high | SB 20 | layer 0, MeshCollider (LOD2/LOD3 mesh, 2 convex), LODGroup (3–4) | Shader `NatureManufacture/HDRP/Lit/Top Cover`. Scale 2.8–9.1 |
| prefab_cliff_base_*_grass_top, cliff_overpaint_03_grass_top | rock | 10–22 m long, 4–10 m high | FLD 16, AMB 4 | same, MeshCollider on most | Grass-top material variant. Meshes in 17/19/22 |
| prefab_Rock_0x_grass (01/02/03/05) | rock | 1.6–2.5 m | FLD 8 | Box or MeshCollider, LODGroup | **Batched** in FLD; Rock_01/02 intact via RWY prototypes; Rock_03/05 only collider LODs survive |
| prefab_m_rock (placed) | rock | 1.1 x 0.6 x 1.2 | SB 3 | LODGroup, no collider | |
| Fir_08_Dead_Forest_cheap_Static_Snow | veg | 7.1 x 17.7 x 9.1 | TAI 2 | layer 0, DestructableTree, Capsule, LODGroup | Scene-placed (not a terrain tree) |
| Barrel | deco (physics) | 0.5 x 0.9 x 0.5 | SB 17 | Rigidbody, convex MeshCollider, LODGroup | sharedassets17 |
| Barrel (explosive) | deco / hazard | 0.5 x 0.9 x 0.5 | SIL 5 | `Sprocket.Vehicles.Explosive`, Capsule, LODGroup | Same meshes as Barrel |
| WW1HeavyArtillery_Prop | deco | 2.6 x 3.6 x 7.1 | SB 1 | layer 12, Box, LODGroup | |
| ConcreteStep, slope ramps (5°–40°), Ramp, SuspensionTestBump | infra (test course) | 1 m cube x 6; 10 x 0.8 x 10; 2 x 1.4 x 4.7; 10 x 0.1 x 0.9 | SB, SB-low | Box / MeshCollider; `ObjectArrayGenerator` for bumps | Mostly **batched**; `SuspensionTestBump` is a prefab asset, `Ramp` mesh in sharedassets21. Materials `Concrete_Planar`, `Concrete_TriPlanar` |
| Prefab_Meadow_Hill (01/04/05) | deco (horizon) | about 1000 x 2–120 x 1000 | SB, NTL, CRX, AMB, DEF | no colliders | Distant horizon hills, HDRP/Lit (`M_Meadow_Hill_01(_Dry)/04/05`) |
| FarDistantForest Variant | deco (horizon) | cards | DEF 79 | none | Batched, HDRP/Unlit |
| Decal projectors | deco | – | SB 9, NTL 2 (TrackPrintIntersection) | HDRP DecalProjector | |
| LowDetailZeppelin, Moon, BeltSegment00Roll, Track Design Area | deco | – | NTL, SIL, SB/TAI | – | Set dressing / designer leftovers |
| Tree Obstacle | nav helper | – | CRX 602, AMB 296, TAI 1693, SIL 551, RWY 904 | NavMeshObstacle only | Baked per terrain tree by the editor-only `TreeBaker`; there is none in SB/NTL |

### 1d. Terrain layers (TerrainLayer assets; diffuse / normal / mask textures, tile size)
| Layer | Diffuse texture | Tile | Maps |
|---|---|---|---|
| AlpsGrass / SandboxGrassTerrainLayer / DarkGrassTerrainLayer / RailwayDarkGrass / RailwayLightGrass / FieldsGrassTerrainLayer | T_ground_meadow_grass_01 | 1.5–5 m | SB, CRX, AMB, RWY, FLD |
| AlpsSparseGrass / FieldsSparseGrassTerrainLayer | T_ground_meadow_grass_02 | 2–3 m | SB, CRX, AMB, FLD, RWY |
| DryDirtTerrainLayer / SnowDirtTerrainLayer / NoTanksDampDirt / FieldsDirtRoad / DefenceDryDirtTerrainLayer | T_ground_meadow_soil_01 | 10 m | SB, SIL, RWY, TAI, NTL, FLD, DEF |
| Dry Mud / Bumpy Dry Mud / NoTanksLandDampMud | Albedo_4K__sbglpdp0 | 3 m | CRX, SIL, NTL |
| microsplat_layer_T_ground_meadow_soil_wet_01 | T_ground_meadow_soil_wet_01 | – | NTL |
| ForestFloorLeaves | T_forest_ground_leaves_01 | 5 m | SB |
| layer_T_forest_ground_needles_01 | T_forest_ground_needles_01 | 4 m | SB, SIL |
| Grass_01_Darker / DryDarkGrass / DryLightGrass | T_forest_ground_grass_01 | 3.5–5 m | SIL, DEF |
| layer_T_ground_meadow_grass_01 (4 m) | T_ground_meadow_grass_01 | 4 m | SIL |
| PressedDirtTerrainLayer | Albedo_2K__vbzmcdyg | 10 m | SB |
| HayField | Albedo_2K__tmjmbhsl | 15 m | CRX |
| RailwayGravel | Albedo_2K__udylccglw | 3 m | RWY |
| RailwayRockyGrass / FieldsRockyGrass | Albedo_2K__pjwcJ0 | 5 m | RWY, FLD |
| AlpsRocks | Albedo_2K__olqjg0 | 5 m | AMB |
| AlpsCloverPatches | Albedo_2K__sgmkajak | 3 m | AMB |
| AlpsCliff | CliffDark (no mask) | 150 m | AMB |
| SnowLayer / microsplat_layer_Albedo_2K__ueqmfe3fw | Albedo_2K__ueqmfe3fw | 5–10 m | TAI, AMB, DUN |
| WindsweptSnow / DunesSand | Albedo_2K__ugjichedy | 5 m | TAI, DUN |

All maps render the layers through MicroSplat (`MicroSplatTerrain`, texture arrays in the scene's MicroSplat material). Reusing a layer
on another map's terrain means reusing that map's MicroSplat material too (see research-maps §4.3).

---

## 2. Per-map detail

**Sandbox (level17, 6 terrain tiles, 839 MB on disk incl. shared data).**
- Trees: 1577 (Poplar_05 384, willow_04 358, Poplar_00 287, Poplar_03 280, Poplar_02 166, Poplar_01 102).
- Detail: grass_meadow_03_1, bouncing_bet flowers, SmallRocks_dry, willow_04_terrain.
- Layers: SandboxGrass, ForestFloorLeaves, DryDirt, PressedDirt, AlpsSparseGrass, forest needles.
- Props: grey cliff kit x20 (MeshCollider), Barrel x17 (physics), WoodenFence x10, CzechHedgehog x4, m_rock x3, WoodenTrench x3 (batched), WW1HeavyArtillery_Prop, test course (concrete steps, 8 slope ramps, 3 suspension-bump arrays: batched), Meadow hills x3, 9 decals.
- Water: RAM streams x4 (incl. waterfall), LakePolygon x2, HDRP `WaterSurface`.
- Unique: WW1HeavyArtillery_Prop, the grey cliff kit (cliff_piece_01/03/04/07, cliff_overpaint_02/04, cliff_base_01/04), streams.
- *Sandbox (Low performance, level21)* adds only a concrete test pad (`Ramp` mesh, Concrete materials). No unique battle assets.

**No Tank's Land (level18, 2 tiles, 239 MB).**
- Trees: BrokenTree x885. Detail: SmallRocks_wet. Layers: soil_wet (MicroSplat), NoTanksDampDirt, NoTanksLandDampMud.
- Props: WoodenTrench_10m x201 (batched, the trench lines), CzechHedgehog x33, VehicleRamp x20, Cube blocks x22 (built-in cube scaled 4.6–41 m, DefaultHDMaterial, Box; likely blockers or level geometry), WoodenPlanks x5 (inactive), MudPool x5 FluidDrag (inactive), Meadow hills x6, TrackPrint decals x2, LowDetailZeppelin.
- Unique: BrokenTree, VehicleRamp, WoodenPlanks, SmallRocks_wet.

**Fields (level19, 6 main + 14 draft tiles, 130 MB).**
- No terrain trees or detail are painted (MapMagic-made TerrainData). Layers: FieldsSparseGrass, FieldsGrass, FieldsRockyGrass, FieldsDirtRoad.
- Props: prefab_cliff_base_03_grass_top x11, cliff_base_04/01 grass-top x2 each, cliff_base_05 grass-top x1, Rock_0x_grass x8 (batched).
- Unique: cliff_base_03, cliff_base_05 meshes (sharedassets19).

**The Crossroad (level20, 3 tiles, 69 MB).**
- Trees: Poplar_05 566, maple_bush_04 88, Poplar_02 35, willow_04 31, Poplar_01 27 (willow_01 unused).
- Detail: grass_meadow_03_1/03_2/02_cross_1. Layers: AlpsSparseGrass, DarkGrass, HayField, Dry Mud.
- Props: WoodenFence_single x80 (8 fence runs of 20 m), 2 RAM roads (batched), 2 Meadow hills, 602 Tree Obstacles.
- **Cheapest donor for fences.**

**Ambush (level22, 1 painted terrain + MapMagic tiles, 181 MB).**
- Trees: Poplar_03 200, Poplar_04 77, Poplar_00 69, m_rock_01 30, willow_04 30, Poplar_01 19.
- Detail: grass_meadow_03_1/03_2, SmallRocks_dry. Layers: AlpsGrass, AlpsSparseGrass, AlpsRocks, AlpsCloverPatches, AlpsCliff, SnowLayer.
- Props: cliff_base_06, cliff_base_05, cliff_overpaint_03 grass-top (MeshCollider), RAM `Main Road` (intact mesh), Meadow hills x3, 296 Tree Obstacles, 2 NavMeshModifierVolumes. MapMagic `ObjectsPool`s are empty.
- Unique: Poplar_04, cliff_base_06, cliff_overpaint_03.

**Taiga (level24, 4 tiles, 202 MB).**
- Trees: Fir_04 snow 1333, Fir_01 snow 296, Fir_05 snow 12. No detail. Layers: WindsweptSnow, SnowLayer, SnowDirt.
- Props: LiquidStorageTank_SnowVariant x6 (batched), Fir_08 dead fir x2 (DestructableTree), SmallRocks_wet x4, snow planes x2 (batched), 1693 Tree Obstacles.
- Unique: snow firs, dead fir, storage tank (visual lost).

**Silent Border (level25, 1 tile, 142 MB).**
- Trees: Fir_04 551, Fir_01 48 (non-snow). Detail: grass_meadow_03_1.
- Layers: Bumpy Dry Mud, DryDirt, meadow grass 4 m, forest needles, Grass_01_Darker.
- Props: CzechHedgehog x6, explosive Barrel x5, Barn doors (animated; walls batched), 2 minefields (`MineFieldGenerator` + NavMeshModifierVolume, ATMine prefab), Moon, 551 Tree Obstacles.
- Unique: green firs, ATMine, Barn, explosive barrels.

**Railway (level26, 9 tiles, 173 MB).**
- Trees: Poplar_01 1598, Poplar_02 787, Poplar_00 414, Poplar_03 256 (Rock_01/02 prototypes unused).
- Detail: grass_meadow_03_1/03_2/02_4, poppy, goldenrod. Layers: RailwayLight/DarkGrass, RailwayGravel, RailwayRockyGrass, FieldsSparseGrass, DryDirt.
- Props: 1000 m rail line (about 50 Rail_20m pieces via ObjectArrayGenerator), 2 RAM roads (batched), 904 Tree Obstacles.
- Unique: Rail_20m, intact Rock_01/02 meshes, poppy/goldenrod.

**Dunes (level27, 1 + 9 ring tiles, 64 MB).** Terrain only: DunesSand + snow-albedo MicroSplat layer. No trees, detail or props.

**Defence (level28, 9 + 9 tiles, 26 MB).** Detail: grass_meadow_03_3/03_4. Layers: DryLightGrass, DryDarkGrass, DefenceDryDirt. Props: FarDistantForest cards x79 (batched), dry Meadow hills x4. No trees or obstacles.

**Showroom (level23).** Floor slab and a decal only; skipped.

---

## 3. Getting these assets at runtime on a custom map

### Facts that shape the options
- All map assets are serialized in `sharedassetsN.assets` (or `levelN` for scene-only meshes) and are loaded only through the scene
  that references them. Unity has no public API to open a player `sharedassets` file by path (`AssetBundle.LoadFromFile` needs a
  bundle). Resources and Addressables do not contain them.
- Sprocket scene roots do no work in `Awake`/`OnEnable`. `GameController : MainSceneRoot` runs only when Sprocket's scene manager calls
  `MainSceneInitiate`/`Initiate`. Components that do act on load are Unity and middleware ones: `NavMeshSurface.OnEnable` (adds its
  navmesh), cameras, lights, HDRP Volumes, `TerrainBRGRegisterer`, MicroSplat, `PlayerMusic.Awake`, `HardObstacle.Awake`,
  `DestructableTree.Awake/OnEnable`. `Player` has an `OnDestroy`.
- Vanilla code uses global lookups: `SceneResetter` calls `FindObjectsByType<Terrain>`, and WorldBounds and Player are found per scene.
  A donor scene must therefore be gone, or at least inactive, before the battle's game mode initiates.

### Routes
| Route | How | Cost | Risk |
|---|---|---|---|
| **A. Template scene** (already the plan in research-maps §4) | The generated map runs inside one vanilla scene. Its terrain prototypes, layers and props are already loaded: re-place them with `Object.Instantiate`, move or disable the originals, write `TerrainData.treeInstances` from the existing `treePrototypes`. | Zero | Low. Limited to that map's set |
| **B. Additive donor-scene harvest** | `SceneManager.LoadSceneAsync(buildIndex, new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D))`. In `sceneLoaded` (after Awake/OnEnable, before Start and before the next render), `SetActive(false)` every root. Harvest: (1) `terrainData.treePrototypes[i].prefab`, `detailPrototypes[i].prototype`, `terrainLayers` (assets: keep managed refs and set `hideFlags \|= DontUnloadUnusedAsset`); (2) scene props: `Instantiate` one template of each into an inactive `DontDestroyOnLoad` cache root (clones keep their mesh, material and `destructionPrefab` refs). Then `UnloadSceneAsync` and `Resources.UnloadUnusedAssets()`. | Per donor, one scene load: about 26–240 MB of data read, roughly 1–5 s behind a loading screen. Do it once per session. Templates stay in memory | Medium. Donor Awake/OnEnable side effects (music, navmesh add/remove, BRG and MicroSplat registration, an extra AudioListener for a frame, `Player.OnDestroy` on unload). Run it from the main menu, not during a battle |
| C. Load sharedassets without the scene | Not possible with Unity APIs. Undocumented native `PersistentManager` calls are not viable | – | – |
| D. Rebuild from the files on disk | The plugin parses `sharedassetsN`/`.resS` itself (as this research did), decodes vertex buffers and BCn textures, and builds `Mesh`/`Texture2D` at runtime. The only way to recover **static-batched** geometry: slice the combined mesh by the renderer's `m_StaticBatchInfo` sub-mesh range and re-centre it. | High: vertex formats, texture formats, material mapping. Shaders: `HDRP/Lit` is always present, but the NatureManufacture shaders load only with a map scene | High effort, low runtime risk. No redistribution issue because it reads the user's own files |
| E. Own AssetBundle | Extract and rebuild in a Unity 6000.3 HDRP project | High; must ship the shaders | **Licensing**: NatureManufacture and photoscan assets cannot be redistributed. Fine only for the mod's **own** assets (see art-style guide) |

### Recommendation
**Use A as the base and B for cross-map variety. Keep D as a later option for the batched structures only.**

1. Pick the template scene by asset set. **Railway** has the most varied intact vegetation (4 poplars, Rock_01/02, five detail types,
   rails). **Crossroad** has fences, maple and willow and is the cheapest at 69 MB. **Silent Border** has green firs, mines and explosive
   barrels.
2. Add an `AssetCache` service. At the main menu, harvest a short donor list once per session:
   - CRX: fence, maple, willow.
   - NTL: hedgehog, BrokenTree, VehicleRamp, planks.
   - TAI: snow firs, dead fir.
   - AMB: Poplar_04, grass-top cliffs.
   - SB, only if needed (839 MB): barrels, grey cliff kit, artillery prop.

   Key the cache by the names in this document. Store prefab assets with `DontUnloadUnusedAsset`, and scene props as inactive
   `DontDestroyOnLoad` clones.
3. On the generated map:
   - Place props by cloning the cache. Keep their layers (14 fence, 17 hedgehog, 24/21 trees) and components. `SoftObstacle`,
     `HardObstacle` and `DestructableTree` work as-is because they are plain MonoBehaviours with serialized fields.
   - For trees, append the harvested prefabs to the template terrain's `treePrototypes` (and detail prototypes), then
     `RefreshPrototypes()` + `TerrainBRGRegisterer.RefreshTrees`. Unverified: whether a prototype from an unloaded scene's
     sharedassets stays valid. Pin it with `hideFlags`, or fall back to an inactive clone as the prototype.
   - Rebuild the navmesh (research-maps §4 step 7). The navmesh ignores trigger colliders, so fences do not block it. Vanilla trees
     carve the navmesh via per-tree `NavMeshObstacle`s ("Tree Obstacle", created by the editor-only TreeBaker). Create those yourself
     for each placed tree (carving capsule, radius about the trunk collider).
4. **Blockers and gaps:**
   - Batched props (trenches, storage tanks, barn walls, Fields rocks, roads, test-course pieces) cannot be cloned usefully.
     Substitutes: `WoodenTrench_2m_LOD2` (low-poly survivor), Rock_01/02 from Railway, primitive cubes with `Concrete_*`/
     `WoodenTrench_2m` materials, or own modelled assets (route E with own art).
   - Vanilla has **no buildings, ruins, bridges or wrecks** to reuse. Any of these must be the mod's own assets.
   - Before building on route B, a 1-hour spike should confirm four things:
     - additive load of one donor from the main menu without side effects;
     - templates survive `UnloadSceneAsync` + `UnloadUnusedAssets`;
     - cloned `LODGroup`/HDRP materials render correctly in another scene;
     - the cross-scene tree prototypes render through BRG.
