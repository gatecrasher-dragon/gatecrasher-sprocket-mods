# BattleOverhaul: vanilla battle setup, spotting and HUD research

Game build Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788. Sources: interop signatures (`BepInEx\interop\Sprocket.*.dll`, dumped
to text with `tools\dumper`), field offsets and method bodies from `tools\disasm` (`FIELDS`, `XREF`, method disassembly).
Offsets are IL2CPP object offsets (fields start at 0x10). This builds on `AIOverhaul\AI-RESEARCH.md` (AI tick, target buffers)
and does not repeat it.

## 1. Game modes and battle setup

### 1.1 Mode classes (`Sprocket.GameModes.dll`, `Sprocket.DeathmatchGameMode.dll`, `Sprocket.ScenarioGameMode.dll`)

`Sprocket.GameMode : MonoBehaviour` (abstract base): `Initiate(IGameModeGameController, GameModeContext)` → virtual
`InitiateInternal(GameModeContext)`; per frame `GameModeUpdate(GameTime)` → virtual **`ModeUpdate(GameTime)`**, and
`GameModeFixedUpdate` → `ModeFixedUpdate`; `ExitGame/ExitGameInternal`, `ResetLevel`, `SetState(GameModeState)`, `Pause/Unpause`.
Properties `Mode` (SupportedGameModes), `Context`, `Settings`, `State` (Uninitiated/Starting/Running/Ending/Reset), `PhysicsEnabled`.

| Class | SupportedGameModes | Used for |
|---|---|---|
| `Sprocket.DeathmatchGameMode` | `Deathmatch` (4) | **Custom battles** |
| `Sprocket.DevelopmentGameMode` | `Sandbox` (1) | Test drive / sandbox |
| `Sprocket.ScenarioGameMode` | `Mission` (2) | Scenarios; delegates to `ScenarioGameState`s: `IdleScenarioGameState`, `MissionScenarioGameState` (has `Update()` that calls AIRegister/missions), `VehicleEditorScenarioGameState` |

`Sprocket.GameControl.GameController : MainSceneRoot` (the battle scene root) holds `sceneGameModes` (GameMode[] placed in the
map scene), `setupContext` (GameSetupContext), `gamemode` (the active one). `Initiate(settings, object[] arguments)` reads the
`GameSetupContext` from the scene-load arguments, picks the scene's GameMode matching `SetupContext.Mode`, activates it and
calls `GameMode.Initiate`. `GameScenePlugin` (MonoBehaviour: `Initiate(GameRegisters, GamePluginContext)`, `GameUpdate`,
`GameLateUpdate`, `GameFixedUpdate`) are extra per-scene plugins on the controller (`scenePlugins`).

`GameModeContext`: `SetupContext` (GameSetupContext), `Player` (IPlayerStateLoader), `Settings`, `Effects`.
`GameSetupContext`: `Mode` (SupportedGameModes), `SetupConfig` (**IBattleConfig**).

### 1.2 Custom battle setup flow

1. Main menu screen `Sprocket.CustomBattles.MainMenuCustomBattle : MainMenuScreen` (`Sprocket.MainMenu.dll`). `Run(MainMenuContext, ct)`
   → `ICustomBattleSetupFactory.Factory.CreateSetupContext(sceneManager, ct)` (implemented by `CustomBattlesMain`) which loads the
   setup scene and returns the `ICustomBattleSetupScreen` (= `CustomBattleCreation`), then awaits `CreateBattleConfig(ct)`,
   releases the screen and loads the map scene with a `GameSetupContext{Mode=Deathmatch, SetupConfig=config}` via
   `ISceneManager.Load(sceneName, object[] arguments, SceneLoadOptions, ct)` (`ISceneManager.Instance`).
   Other menu screens: `MainMenu.screens` (MainMenuScreen[]), `SceneChangeMenuScreen`, `SceneProgression.MissionSelect`, `MainMenuSettingsScreen`.
2. Setup scene root `Sprocket.CustomBattles.CustomBattleCreation : SceneRoot` (`Sprocket.CustomBattles.dll`):
   `modules` (BattleConfigModule[]), `configEdit` (BattleConfigEditContext), `confirmButton/cancelButton` (Sprocket.UI.Tab),
   `errorMessageDisplay`, `AutoSavePath`; `CreateBattleConfig(ct)`, `WaitForFinish(ct)`, `LoadConfig()/LoadConfig(json)`,
   `SaveConfig()/SaveConfigToJSON()`, `MenuUpdate()`. Autosave = `%USERPROFILE%\AppData\LocalLow\HD\Sprocket\CustomBattleSetup.json`.
3. Modules, all `BattleConfigModule : MonoBehaviour` (`Initiate()`, `ModuleUpdate(BattleConfigDirtyFlags)`, `SetConfig(...)`, helpers
   `SetMap`, `GetBudget/SetBudget`, `SetTeamAttacking/Defending`, `SetTeamFlag`, `SetMaxUnits`, `SetPaintSchemePath`, `GetUnits/SetUnits`,
   `TimeCycleFraction`, `FogDistance`, `CloudChannelMapping`, `WearLevel`, `DirtLevel`, `MarkConfigurationChanged()`):

| Module | Role |
|---|---|
| `MapConfigurator` (also `IInspectableBattleConfig`) | map dropdown (`maps` MapInfo[], filtered by `gameModeFilter`), `times` (TimeOfDay{Name, TimeCycleFraction}), `cloudPresets` (Vector4 CloudChannelMapping), `fogPresets` (AttenuationDistance); `mapSplash` RawImage; `DrawGUI(IGUILayout)` |
| `TeamSelector` | `teams` (TeamCard[]), `teamStanceSwitch` (attacker/defender) |
| `TeamConfigurationUI` (IInspectable) | paint scheme, wear, dirt; `DrawGUI` |
| `UnitSelectionLoader` | faction dropdown (`FactionIO.GetAllFactions`), **era** dropdown (`eras`, `SetEraFilter`), unit directory |
| `UnitSelection` / `Roster` / `UnitDisplayer` / `UnitCard` | available units, roster (slotCount, RemainingSlots), random team (`GenerateTeam`) |
| `Budgeter` | budget dropdown (`budgets` BudgetOption{Name, Cost}) |
| `UnitConfigurationUI` (IInspectable) | selected unit details |
| `BattleConfigInspector` | draws every `IInspectableBattleConfig` through `DynamicGUI.DynamicGUILayout layout` (`Repaint()`) |
| `CustomBattleSetupIO` | save/load buttons (`CustomBattleFiler` saves under `SaveDirectory/CustomBattleDirectoryName`) |

4. Settings objects:
   * `CustomBattles.BattleConfig` (implements IBattleConfig): `MapName` +0x10, `Environment` (EnvironmentConfig) +0x18, `Teams`
     (TeamDefinition[]) +0x20; `Units` (GameUnitDefinition[], built from teams), `PurgeInvalidUnits()`, ISerializable `GetObjectData`.
   * `EnvironmentConfig`: `TimeCycleFraction` +0x10, `CloudMapR/G/B/A` +0x14..0x20, `FogDistance` +0x24. **No weather beyond clouds/fog.**
   * `CustomBattles.TeamDefinition`: `Name`, `units` Dictionary<UnitDefinition, UnitInstanceInfo{Count}>, `Budget` (Cost), `maxUnits`,
     `PaintSchemePath`, `Flags` (TeamDefinitionFlags None0 Player1 Attacker2 Defender4 RequiresUnits8), `UnitWearLevel`, `UnitDirtLevel`.
     JSON keys `unitDefs`, `unitInstances`, `flags`, `paint`, `condition`, `dirt`, `budget`.
   * `CustomBattles.UnitDefinition`: `Name`, `Description`, `CreationDate` (TechDate), `Path` (blueprint), `IconPath`, `Cost`, `Valid`.
   * Game-side interface `IBattleConfig`: `MapName`, `Teams` (GameTeamDefinition[] {int ID, GameTeamDefinitionFlags Attacker1 Defender2 Player4}),
     `Units` (GameUnitDefinition[] {int TeamID +0, string Path +8, GameUnitInstanceInfo[] UnitInstances +0x10}), `Environment`.
     `BattleConfig.ToTeamDefinitionFlags` converts the flags.
5. Maps: `IScenarioLoader.Instance.LoadedScenarioDefinitions` (IReadOnlyList<MapInfo>), `MapInfo{MapLocalization Localization, MapConfig Config}`.
   `MapConfig` from `Sprocket_Data\StreamingAssets\Scenarios\Configs\<map>.json`: `Identifier`, `Order`, `ScenarioSplashPath`,
   `CustomBattleSplashPath`, `TeamCount` (always 2 today), `TeamSpawnsSupported` (ushort per team, e.g. Fields 32/32, Ambush 6/6),
   `DynamicTimeOfDay`, `DynamicClouds`, `DynamicFog`, `Deathmatch` (available in custom battle), `Scenario`, `GameModes`.
   Localization in `StreamingAssets\Localization\en-UK\Scenarios\<map>.xml` (Name, Description, Objectives, FailConditions, Tags).
   Maps: Ambush, Defence, Dunes, Fields, No Tank's Land, Railway, Silent Border, Taiga, The Crossroad.
   **Era** is only a unit filter in the setup screen (faction/era of designs); not part of the battle config.

### 1.3 How a deathmatch (custom battle) runs — `DeathmatchGameMode`

Fields: `teams` +0x40 (TeamDeathmatchConfig[] {Mission mission, VehicleSpawner spawner, SpawnLocator spawnPoints}, scene-authored, one per side),
`missions` +0x48 (Mission[]), `context` +0x50, `playerTeamID` +0x58 (TeamID), `vehicleControlState` +0x60, `photomodeController` +0x68,
`resetRequested` +0x70, `missionRunning` +0x71, `gameState` +0x72 (ModeState Uninitiated/Initiating/Running/Resetting/Exiting/Exited),
`teamIDMap` +0x78 (Dictionary<int,int>: config team ID → index in `teams`), **`vehicleRegister` +0x80 (IVehicleRegister, public)**,
`sceneResetter` +0x88, `detectionRegister` +0x90 (IDetectionController), `vehicleSpawns` +0x98 (List<VehicleSpawn>).

* `InitiateInternal` (async): creates `SceneResetter`, `new VehicleRegister()`, walks each mission's stages
  (`Stage.ForeachObjectiveInStageBranch` → `InitiateObjective`, `ForeachEventInStageBranch` → `InitiateEvent`), finds tagged
  objects, then `LoadGameSetup(context.SetupContext)` and `SetupGame()`.
* `LoadGameSetup`: the first `GameTeamDefinition` with the Player flag decides whether the player is attacker or defender; each
  scene team's `mission.flags` is set from that; `teamIDMap[team.ID] = scene team index` for teams whose Attacker/Defender flag matches.
* `Load(GameUnitDefinition[])`: loads each blueprint (`IVehicleBlueprintSerializer`), takes spawn points from the scene team's
  `SpawnLocator.Get(ref SpawnPointInfo)` and spawns with `VehicleSpawner.Spawn(blueprint, VehicleSpawnInstance[], options, ct)`;
  results kept in `vehicleSpawns`.
* `SetupGame`: `Mission.StartMission` for all missions (`Task.WhenAll`), gives the player control (`_SetupGame_b__28_0` picks the
  player vehicle from the register).
* **`ModeUpdate(GameTime)`** (real method, 0x181D862B0): sync-context pump → **`AIRegister.Update()`** → `vehicleRegister.VehicleUpdate()`
  → if `missionRunning`: for each `missions[i]`, `Mission.MissionUpdate()`: `MissionFinished(2)` → `CompleteMission(m)`, `Failed(4)` →
  `FailMission(m)`, `StageFinished(8)` → `AdvanceMission(m)` → then `photomodeController.Update(this)`.
* Win/loss: **scene-authored `Mission` per side** (`Stage` tree with `Objective`s, typically `KillObjective{minFractionKilled}`;
  map XML says e.g. "Lose all vehicles"). `CompleteMission`/`FailMission` → `ShowSuccessScreen`/`ShowFailScreen` →
  `ShowEndScreen(sceneName, MissionEndScreenInfo, MissionEndScreenResult)`. Retry: `Retry()`/`ResetGame()` (reset → respawn → SetupGame).
  Objective types available: `KillObjective`, `ImmobilizeObjective`, `CaptureObjective` (radius, captureTime, attacker/defender layer masks),
  `PositionObjective`, `WaitObjective`, `WaveObjective`, `AreaStageTrigger`, `CombinedObjective`, `ObjectiveConditionLogic`, `ValueTestObjective`.
  Objectives see vehicles through `IObjectiveEntityRegister` (`Count`, `GetEntity(i, out ObjectiveEntity{Transform, LocalBounds, TeamID,
  GroupID, BuildID, SpawnerID, Flags Dead1/Immobilized/Armed})`) — implemented by the game mode itself.
  Mission stage events usable in custom modes: `StageVehicleSpawnEvent`, `MoveToPosition/MoveToLine/Attack/AimAtPosition/FormationVehicleOrderStageEvent`,
  `MineFieldInitiateStageEvent`, `DelayStageEvent` (`Sprocket.Vehicles.Missions.dll`).

### 1.4 Spawning (`Sprocket.Vehicle.Spawning.dll`, `Sprocket.SpawningFramework.dll`, `Sprocket.Spawning.dll`)

* `VehicleSpawner : MonoBehaviour`: `teamID`, `groupID`, `SpawnerID`, `assembleCount`, `nameOverride`, `appendNameID`,
  `DefaultEnableBehaviourOptions`; `Spawn(IVehicleBlueprint, VehicleSpawnInstance, VehicleSpawnOptions, ct)` and an array overload
  → `Task<VehicleSpawn{IVehicleEditGateway Vehicle, Spawned}>`; `ResetIDs()`.
* `VehicleSpawnInstance` struct: `position`, `rotation`, `teamIdOverride` (TeamID), `groupIdOverride` (GroupID).
* `SpawnLocator` (base; `MaxSpawn`, `NextSpawnIndex`, `Get(ref SpawnPointInfo)`, `Get(int, ref SpawnPointInfo)`, `NewSeed()`);
  `SpawnPoints : SpawnLocator` (children transforms, `random`, `randomOnConnectingLines`, `seed`); `SpawnPoint` (TeamIdOverride/GroupIdOverride);
  `SpawnPointInfo{Position, Rotation, TeamIdOverride, GroupIdOverride}`; `SpawnPointGenerator` (Grid/Hex, count, spacing, snapToGround).
* `VehicleSource` (scenario style): `Mode` (FromScript/Explicit/Random/EditorExitSave), `BlueprintName`, `MinTechDate/MaxTechDate`,
  `ClassificationFilters`, `MinMass/MaxMass` — useful for random-era opponents.

### 1.5 Hook points for new modes / setup options

| Goal | Hook |
|---|---|
| Custom per-frame rules, scoring, timers, win/loss | Postfix `DeathmatchGameMode.ModeUpdate`. To replace vanilla end conditions set `missionRunning` (+0x71) false after start and call `CompleteMission(m)`/`FailMission(m)` (real methods) or `ShowEndScreen` yourself. |
| Know the battle config in battle | `DeathmatchGameMode.context.SetupContext.SetupConfig` (IBattleConfig; cast to `CustomBattles.BattleConfig` for full team data). |
| Extra setup UI (mode dropdown, rules) | Postfix `MapConfigurator.DrawGUI(IGUILayout)` (or `TeamConfigurationUI.DrawGUI`) and draw with `new IGUIElementDrawer(layout.Pointer)` (`Header`, `Dropdown`, `Slider`, `ToggleField`, `InputField`, `Button`) — same pattern as `ModuleOverhaul\SettingsSection.cs`. Call `BattleConfigInspector.Repaint()` / `MarkConfigurationChanged()` after changes. |
| Persist extra setup options | Vanilla JSON has fixed keys; keep the mod's options in its own file (keyed by save name), or postfix `CustomBattleCreation.SaveConfigToJSON`/`LoadConfig(string)`. |
| Change spawns (positions, extra waves, reinforcements) | `VehicleSpawner.Spawn` (async; patch the call site or call it yourself with your own `VehicleSpawnInstance[]`); `SpawnLocator.Get`. Vehicle added events: `IVehicleRegister.add_VehicleRegistered/VehicleDeregistered`. |
| Objectives (capture zones etc.) | Reuse `CaptureObjective`-style logic in mod code driven from the ModeUpdate postfix (simpler than building Stage trees at runtime). |
| New main-menu entry for a mode | Add a `MainMenuScreen` subclass to `MainMenu.screens` (needs ClassInjector) — more work; prefer an option inside the custom battle setup. |

## 2. Spotting / visibility

### 2.1 Vanilla detection model (AI only)

* Registry: `DetectionSystems.DetectionRegister` (via `IDetectionRegister.Instance`, `IDetectionService.Instance`, created per mode by
  `DetectionRegisterFactory.Create(capacity)`; mode keeps it as `detectionRegister` and calls `FixedUpdate`). Holds
  `DetectableObject{entityID, transform, structures (DetectableStructure{transform, DetectionPoint[]{position, lod}}), position, velocity}`.
  Vehicles register from `VehicleBehaviour.InitiateVehicle(detectableStructures...)`.
* Queries: `GetTargetCentroidsInSphere(pos, radius, EntityID filter, DetectedObject[] out...)`, and
  **`TryGetLOSTargetPoint(observerPos, ref DetectedObject, occlusionLayerMask, lod, out TargetLOSDetectionInfo{Centroid, VisibilityFraction})`**
  — `Physics.Linecast` to the target's detection points; usable by the mod for player-side spotting.
* Per AI commander (CommanderAI, offsets): `visibleTargets` +0x38 (DetectionBuffer: ViewRange +0x18, OcclusionLayerMask +0x1C, CheckLOS +0x3C;
  sphere query + LOS) → `fieldOfVisionTargets` +0x40 (**ViewRange 1000 m, FieldOfVision 90°** set in the ctor) → `recognizedTargets` +0x48
  (`RecognizedTargetBuffer`: AlertConeAngle 15, AlertPeriod 60, `detectionHistory` VisualDetectionHistoryMap — recognition takes time, faster
  for moving targets via `ComputeDetectionAngleThreshold(speed)`) → **`longtermTargetBuffer` +0x50** → `prioritizedTargets` +0x58.
  Allies: `localAllies` +0x60 (DetectionBuffer, ViewRange 200 m), `allyLongTermInfo` +0x68.
* **`LongtermTargetBuffer`** (memory = "last spotted"): `indexMap` +0x10 (Dictionary<EntityID,int>), `buffer` +0x18 (LongTargetInfo[]),
  `AliveCount`, `TryGet(EntityID, out LongTargetInfo)`, `TryGetClosestAliveTarget(Vector2, out ...)`, `ReadFromBuffer(i, out ...)`.
  `LongTargetInfo` (0x28): `attacks` +0x0, `entityID` +0x8, **`lastKnownPosition` (Vector2 x,z) +0xC**, **`lastSightingTime` +0x14** (Time.time),
  `lastActivityTime` +0x18, `lastHitTime` +0x1C, `features` +0x20 (TargetFeatures Alive/Active/OnFire/…Impenetrable), `LastKnownPosition3D`.
  `EstimateTargetStates()` refreshes Alive/Active via `IEntityVisualFeatureSource` (= `VehicleRegister.GetVisualFeatures(EntityID)`), using Time.time.
* No team-level spotting in vanilla: each AI vehicle has only its own buffers; there is no shared "known enemies" list and **no spotted flag**
  on vehicles. AIOverhaul adds team sharing: `AIOverhaul.Team.Of(id).Know.Sightings` (Dictionary<enemyId, (Vector3 Pos, float Time)>,
  fed by `Brain.SeeTargets` every slow tick, 5 s report interval, delivered after `Settings.ShareDelay`) — internal; BattleOverhaul
  would need a public API in AIOverhaul (reflection bridge like `AmmoOverhaul.AiAmmoApi`) or read the vanilla buffers itself.
* Vanilla has a **Radio part** (`Sprocket.Vehicles.Radios.Radio`, `RadioBehaviour{MaxRange, Functional, TransmitterInfo}`, `VehicleFlags.RadioActive`,
  `IVehicleController.RadioOperator`) used for giving orders — a natural gate for "allies share spotting only by radio".
* AI registry: static `AIRegister.register` (List<AI>; AI has `Enabled`). CommanderAI per AI vehicle; to verify: whether the player's
  vehicle has an (disabled) CommanderAI — if not, player sight must be computed by the mod (LOS via `IDetectionService.Instance`).

### 2.2 What the player sees

No enemy markers, no map, no spotting UI. HUD only shows `BattleMemberCountIndicator` (alive/functioning count per team,
`IRegister{MemberCount, IsFunctioning(i)}`), kill feed (`KillConfirmDisplayer`, `KillLogger`, `KillEventArgs{Killer, Victim, Relation}`),
received-hit direction (`VehicleRecievedHitDirectionIndicator`), `Compass` (bearing strip), and `FormationVisualizer` which uses
`EntityMarker` (`SetMarkers(MarkerData[]{Position, Rotation, Colour32})`, `Marker.SetColour`) — world-space markers for formation slots;
reusable for 3D "last seen" markers.

### 2.3 Vehicle and team registries

* `Sprocket.Vehicles.VehicleRegister` (IVehicleRegister): `register` +0x10 (List<IVehicleEditGateway>), `behaviourRegister` +0x18
  (IVehicleBehaviour[]), `RegisteredVehicles`, **`Behaviours`**, events `VehicleRegistered/VehicleDeregistered/VehicleCountChanged`.
  Get it from `DeathmatchGameMode.vehicleRegister` (public field) or `ScenarioGameState.VehicleRegister` / `GameModeSharedState.VehicleRegister`.
* `Sprocket.Vehicles.VehicleBehaviour : MonoBehaviour` (concrete IVehicleBehaviour / IAIControllableVehicle): **`ID` (EntityID)**, `Position`,
  `Velocity`, `LookDirection`, `WorldBounds`, `Mass`, `Flags` (VehicleFlags Enabled1 Casemate4 Mobile8 RadioActive16 Armed32 OnFire64
  VisibleActivity128 SelfPropelled256), **`ControlType`** (None/Player/AI), `Health`, `HealthPool`, `Rigidbody`, `Modules`, `TryGetModule<T>`,
  events `Releasing/Released`. Fields: `id` +0xA9, `flags` +0xAE, `<ControlType>` +0x108. `FindObjectsOfType<VehicleBehaviour>()` also works.
* `EntityID` (4 bytes, implicit int): `BuildNumber`, `SpawnerID`, `GroupID`, `TeamID` (high byte). **`TeamID` is a bitmask enum**:
  None0, Team1=1, Team2=2, Team3=4 … Team8=128 (`GroupID` likewise). `EntityID.FilterMatch(id, filter)`.
  Player's team: `DeathmatchGameMode.playerTeamID`; player's vehicle: `IVehicleController.ControlledVehicle` (see `AIOverhaul.Player`).
  Alive/mobile: `ObjectiveEntityFlags` / `VehicleFlags.Mobile`/`Armed`, or `VehicleRegister.GetVisualFeatures(id)` (EntityVisualFeatures OnFire/Active).

## 3. HUD / UI framework

* The HUD is **uGUI** (Canvas, `UnityEngine.UI.Image/RawImage`, `TMPro.TMP_Text`). In-battle HUD pieces are `VehicleControllerPlugin : MonoBehaviour`
  (`Initiate(IVehicleController, SettingsProfile)`, `SetTargetVehicle(old, new)`, `ControlUpdate/ControlLateUpdate(GameTime, VehicleControlContext{Camera})`),
  e.g. `CompassPlugin{Canvas canvas, Compass compass}`. Menus/settings use **DynamicGUI** (immediate-style layout over uGUI): `IGUILayout`,
  `IGUIElementDrawer`, `DynamicGUILayout`, `DynamicGUI.DropDown`. No UI Toolkit.
* Existing mods: own `GameObject` + `Canvas` (`RenderMode.ScreenSpaceOverlay`, `sortingOrder` 400/410, `DontDestroyOnLoad`), `UI.Image` rects,
  TMP text cloned from the game's reload-timer text for the font (`AmmoOverhaul\AmmoSelect.cs` `EnsureCanvas/EnsureFont/Rect/Text`;
  `GunSight.cs`, `TvLock.cs`); simple text overlays via IMGUI `OnGUI` + `GUI.Label` (`ShellFeed.cs`, `ModuleOverhaul\Repair.cs`);
  settings section via Harmony postfix on `GameplaySettingsMenu.DisplayGUI(IGUILayout)` (`ModuleOverhaul\SettingsSection.cs`).
  Overlay MonoBehaviours are added with `AddComponent<T>()` from the plugin (`AmmoOverhaul\Plugin.cs`).
* Minimap recommendation: a ScreenSpaceOverlay Canvas with a `RawImage` (terrain texture) masked/clipped, plus pooled `Image` icons
  (allies, known enemies, last-seen ghost with TMP "Ns" label). Rotate with the player's camera/hull or keep north-up and use `Compass` bearing.

## 4. Map bounds and top-down data

* `Sprocket.Gameplay.WorldBounds : MonoBehaviour` (one per map scene): `centre` +0x20 (Vector3), `size` +0x2C (Vector3), `thickness` +0x38,
  `colliders` (BoxCollider[] border walls), `graphicTransform`. Playable area = centre ± size/2 (XZ). `FindObjectOfType<WorldBounds>()`.
* Terrain: standard `UnityEngine.Terrain` (maps generated with MapMagic + MicroSplat, baked into the scene). `Terrain.activeTerrains`,
  `terrainData.size`, `GetPosition()`, `terrainData.GetHeights(...)` / `SampleHeight`. `SceneResetter.EnvironmentState.terrains` holds them too.
* Splash images (`StreamingAssets\Scenarios\Splash\*_CustomBattle.png`, 1920x1080) are **perspective screenshots**, not usable as a map.
  No vanilla top-down map exists. Options: (a) render once at battle start with an orthographic camera over WorldBounds into a RenderTexture
  (real look incl. roads/trees; disable fog/UI layers); (b) build a shaded-relief/contour texture from the terrain heightmap (cheap, stylised,
  matches the boxy solid-colour style guide). Cache per map name.
