# Research: several road wheel arrays on one track (mixed suspension on one belt)

Read-only research, 2026-12-29. Game: Sprocket, Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788.
Sources: fresh interop dump (`tools\dumper`), field offsets and bodies from `tools\disasm` (FIELDS / LIST / XREF modes)
against the current `GameAssembly.dll`, part JSONs, and a saved blueprint (`clean2.blueprint`, Test6).
VAs are image VAs (base 0x180000000). Builds on `research-suspension.md` (solver, Σk, bogies) and `research-sides.md`
(mirroring); those are not repeated here.

User goal: **several independent road wheel arrays on one belt**, so suspension types can be combined
(e.g. torsion bar + leaf bogie + volute), each array with its own wheel, size, spacing and suspension settings.
Per-wheel overrides inside one array are only a fallback.

## Verdicts

| # | Question | Verdict |
|---|---|---|
| 1 | One array per track: data model or UI? | **Data model.** `TrackAssembly` has exactly one road wheel field, `suspensionMountAssemblies` (+0x108), one roller array (+0x100) and four fixed mounts. Save (`TrackInstanceInfo.RoadwheelVUIDs`), the track preset (`TrackPackedBlueprint.Roadwheels`), the build (`BuildTrackBlueprint`), the wheel buffers, physics enable and the editor all read +0x108 only. Nothing in the physics side (TrackBehaviour, solver, belt) assumes one array: they take flat lists of wheels and `SuspensionBehaviour`s. |
| 2 | Can a TrackAssembly gather axles from more than one array? | **Yes, with patches at three points** (wheel buffers, physics enable, build). The belt, ground sampler and TrackBehaviour then accept the extra wheels/springs unchanged, because their arrays are sized from those lists at construction. |
| 3 | Suspension settings per array? | **Not in vanilla: one `SuspensionBlueprint` (arm length, target angle, damper, up-travel) and one spring blueprint per type (torsion bar, Christie) per vehicle.** `SuspensionArm.Initiate` and `TorsionBar.Initiate` call `BlueprintSlot.TrySetToFirst` (take the first registered blueprint of that type in the vehicle). Both tracks and every mount share it. Extra arrays need their own blueprints assigned after spawn. Volute and leaf springs have no blueprint at all (fixed by part JSON). |
| 4 | Mixed suspension in the solver | **Works structurally, wrong numerically unless we fix it.** The side gets Σk over all springs, one arm length L = max, one preload = max, one max travel = max (`research-suspension.md` §1). Mixing types makes the longest arm set L for everyone and the leaf part's ~40× k dominate Σk. Fix with a build-time data write (rescale each spring's k so Σk/L² equals Σ kᵢ/Lᵢ², and set preload/travel deliberately). No job patching needed. |
| 5 | Alt-drag (vanilla duplicate) | **Blocked today by part data, and would create an orphan if unblocked.** The gate is `PlacementOptions.DuplicateEnabled` (2) on the part's VehicleTransform; `wheelArrayPart.json` has `"duplication": false`. A vanilla duplicate is a full serialize → respawn of the object, which gives a WheelMountArray parented to the track that the track never calls (`TrackInitiation`/`TrackBuild`). We can hook it: enable the flag on the road wheel array and adopt the new object in a postfix. |
| 6 | Save/load | **Feasible and vanilla-tolerant.** Arrays are already their own saved objects (`wheelMountArray` part, `pvuid` = track); their spawned mounts are not saved. Extra arrays would save the same way, plus one extra key for the link. In vanilla they load as unreferenced arrays that nothing builds (likely inert; must be tested). |
| 7 | Fallback (per-wheel overrides in one array) | Feasible but smaller: wheel size/model per mount can be changed after spawn, but suspension type per mount cannot (all mounts are `Duplicate`s of one wheel-mount part). Mixed suspension types require multiple arrays. |

---

## 1. How vanilla builds a track

### Object structure (save file, 2 tracks)
| Saved object | Part GUID | Components / links |
|---|---|---|
| track | `ef551781…` (`trackPart.json`: trackAssembly + powertrainNode + trackBelt) | `trackBlueprintVuid`, `beltBlueprintVuid`, `trackInstanceInfo {leftSide, sprocketMountVuid, idlerMountVuid, rollerArrayVuid, roadwheelArrayVuid}` |
| sprocket / idler mount | `a57b9148…` (`fixedWheelMountPart.json`) | `wheelMountBlueprintVuid`, `wheelBlueprintVuid` |
| roller array, road wheel array | `7cbbe780…` (`wheelArrayPart.json`: one `wheelMountArray` component) | `wheelMountArrayBlueprintVuid`, `sharedWheelMountBlueprintVuid`, `sharedWheelBlueprintVuid`; `pvuid` = track |
| road wheel mounts (torsion bar part etc.) | from `WheelMountBlueprint.partGuid` | **not saved**; spawned at build |

The right track's arrays reference the **same** blueprint ids as the left (blueprints 14–19 are shared), so the two sides are one design.

Blueprints (types in the save `blueprints` list):

| Blueprint | Holds | Count per vehicle |
|---|---|---|
| `trackWheelArray` (WheelMountArrayBlueprint) | spacingMode (Uniform/Interleaved/Grouped), spacing, length, count, interleaveOverlapFraction, groupSpacing, perGroup, groupingOffset, origin xyz, offset xyz, syncLength, angle, flags (LockAngle, RunningGear) | one per array design |
| `trackWheelMount` (WheelMountBlueprint) | `mountID` = suspension part GUID, scale, offset xyz, rearFacing | one per array/fixed mount |
| `trackWheel` (WheelBlueprint) | wheelID = wheel part GUID, perAxle, spacingOnAxle, xOffset, diameter, width | one per array/fixed mount |
| `suspension` (SuspensionBlueprint) | targetAngle, upTravelLimit, damper, armLength | **one per vehicle** (slot `TrySetToFirst`) |
| `torsionBar` (TorsionBarSuspensionBlueprint) | length, diameter | **one per vehicle** |

The suspension and torsion bar blueprints (ids 36/37 in the sample) are referenced by no object; they are found by type.

### Fields (current build)
| Type | Off | Field |
|---|---|---|
| TrackAssembly | 0xD0 | buildFlags (Left 1 / Right 2) |
| | 0xE0 | wheelMountArrayPartGuid |
| | 0xF0 | belt (TrackBelt) |
| | 0xF8 | groundSampler |
| | 0x100 | rollerAssemblies (WheelMountArray) |
| | **0x108** | **suspensionMountAssemblies (WheelMountArray)** |
| | 0x110/0x118/0x120/0x128 | front / rear / sprocket / idler WheelMount |
| | 0x130 | currentTrackController (TrackBehaviour) |
| | 0x140 | blueprintSlot<TrackBlueprint> |
| | 0x168 | trackWheels List<TrackWheel> |
| | 0x170 | beltGenWheelBuffer List<BeltWheelInfo> |
| WheelMountArray | 0xD0 | parentAssembly (TrackAssembly) |
| | 0xD8 | mountPartGuidOverride |
| | 0xE0 | builtTrackFlags |
| | 0xF0 | spawner (WheelMountArraySpawner) |
| | 0xF8 / 0x100 / 0x108 | arrayBlueprintSlot / sharedMountBlueprintSlot / sharedWheelBlueprintSlot |
| WheelMountArraySpawner | 0x10 | partGuid |
| | 0x18 | assemblies WheelMount[] |
| | 0x20 / 0x28 | parentAssembly / array |
| WheelMount | 0xD0 / 0xD8 | ParentAssembly / parentArray |
| | 0xF0 | suspension |
| | 0xF8 | axles IWheelMountAxle[] |
| | 0x100 / 0x108 | mountBlueprintSlot / wheelBlueprintSlot |
| SuspensionArm | 0x138 | blueprintSlot<SuspensionBlueprint> |
| TorsionBar | 0xE8 | torsionBarBlueprint slot; results 0x104 |
| VehicleComponent | 0x20 | VUID (read by SaveDataInternal) |
| VehicleTransform | 0x24 | options (PlacementOptions) |
| TrackInstanceInfo | 0x10 LeftSide, 0x14 Sprocket, 0x18 Idler, 0x1C Rollers, 0x20 Roadwheels (VUIDs) | |
| SuspensionSetupInfo | 0x0 SupportedWeightPerSuspension, 0x4 BeltWidth, 0x8 BeltThickness, 0xC WheelLayer, 0x10 RoadwheelAxleCount, 0x18 PhysicMaterial | |

### Build chain
1. `TrackAssembly.Initiate` (0x18206BFC0), new track only: `InstantiateWheelAssembly` ×2 → 0x120/0x128, `InstantiateWheelMountArray` (0x18206F2A0) ×2 → 0x100/0x108. Exactly two arrays.
2. `TrackAssembly.LoadDataInternal` (0x18206F890): reads `trackInstanceInfo`, `TryGetComponentInVehicle(vuid)` for each of the four, then `WheelMount.TrackInitiation` / `WheelMountArray.TrackInitiation(track, tech)` (0x182097B50, sets `spawner.ParentAssembly`).
3. `TrackAssembly.Build` (0x18206CAB0) → `BuildTrackBlueprint` (0x18206CD90):
   - x = ±separation/2 (left negated), `BuildEndWheels`, then `WheelMountArray.TrackBuild` (0x1820970B0) for 0x100 and 0x108 (only callers).
   - `WheelMountArray.TrackBuild`: if the mount part GUID changed → `spawner.DestroyAll`; set its own local position/rotation from origin/offset/angle; `WheelBlueprint.GetModelInfo`; layout setup by `SpacingMode` (Uniform/Interleaved/Grouped `WheelLayoutSetup.GetLayoutBuilder` / `GetAssemblyCount`); `spawner.SetCount(n)`; then `WheelMount.TrackBuildInternal(layout, flags, ctx, index, count, axleIndex)` per mount (positions from `IWheelLayoutBuilder.GetMountAssemblyTrackPosition(i)`, wheel from `GetWheelArrayBlueprint(i)`).
   - `WheelMountArraySpawner.SetCount` (0x182099410): mount 0 = `VehicleAssetCreation.InstantiateVehicleObject(partGuid)`, mounts 1..n = `VehicleObject.Duplicate(mount0)`; extras destroyed with `VehicleObject.Destroy`. Each new mount → `InitiateAssembly` (0x1820996D0): parent under the array, zero local transform, `WheelMount.TrackInitiation`, selection root = array, `mountBlueprintSlot` / `wheelBlueprintSlot` ← the array's shared blueprints.
   - **Count, spacing, layout**: `WheelMountArrayBlueprint`. **Wheel part/size**: shared `WheelBlueprint`. **Suspension part**: shared `WheelMountBlueprint.partGuid` (`mountID`). **Suspension settings**: the vehicle-wide `SuspensionBlueprint` / spring blueprint (§3 verdict).
   - `BuildWheelBuffers` (0x18206D930), then `TrackBelt.TrackBuild` (0x18209C190) → `ExecuteBeltBuild` (0x18209C3C0) → `BeltPathGeneration.GenerateBeltKeyPoints` (0x181CEE190).
4. `BuildWheelBuffers` (only caller: BuildTrackBlueprint): clears both lists, then
   - road wheels: **reads only `[track+0x108].spawner.assemblies`**, iterates mounts last→first and their axles last→first; for each axle appends a `BeltWheelInfo` (flags 0x0A = Roadwheel|RoadContact, belt-space position from `worldToLocal`) and a `TrackWheel` (ID, ParentID, radius) **in the same iteration**, so belt index = physics wheel index;
   - then rear/sprocket/idler fixed mounts, then rollers (0x100) if `rollers`.
5. Belt key points: `ExecuteBeltBuild` only checks `track.0x108.AssemblyCount > 0`. `GenerateBeltKeyPoints` walks the wheel list with `index mod count` and a 127-step cap, calling `ComputeCommonTangentPoints` — a gift-wrap over all circles. **It does not appear to need wheels sorted** (no sort call), so appended wheels from a second array should wrap correctly. Unverified in game.
6. `EnableBehaviour` (0x182070170), battle:
   - `InstantiateGroundSampler(… trackWheels 0x168 …)`, `TrackBelt.InstantiateSegmentController`, `CreateBeltRenderer` (all sized from the wheel lists).
   - weight per mount = (mass·g share) / `0x108.spawner.assemblies.Length` (0x182070BD6..BE2). **Only the main array counts.**
   - `WheelMount.EnableTrackPhysicsInternal(worldToTrack, SuspensionSetupInfo, ICollection<SuspensionBehaviour>, ref healthSetup)` for sprocket, idler, every mount of 0x108, every roller mount. This fills the shared `SuspensionBehaviour` list (arms, bogies) and makes wheel colliders.
   - `CreateTrackController(rb, factory, belt, sampler, TrackWheel[], SuspensionBehaviour[], inertia)` (0x1820726D0, only caller EnableBehaviour) → TrackBehaviour ctor (0x181CF3710) builds springs, bogies, wheels, fixedPatches and the job data from those two arrays.

**Conclusion for Q1:** everything downstream of `trackWheels` + `SuspensionBehaviour[]` is list-based. A second array needs (a) its mounts spawned and laid out, (b) its axles appended in `BuildWheelBuffers`, (c) its mounts' physics enabled into the same suspension list, (d) the weight split recomputed. Arm/wheel matching is by ID (`TrackWheel.ParentID` → arm map), so arrays don't collide as long as component IDs are unique (they are vehicle-unique VUIDs/IDs).

## 2. Editor

- `TrackEditorModule.CreateEditors` (0x182084FD0) builds one `TrackEditor` (ctor 0x1820802B0) per selected track. The ctor reads `track+0x100` / `+0x108` and the first mount's first `SuspensionArm` to create `WheelMountArrayProperties`, `WheelMountProperties`, `WheelProperties`, `SuspensionProperties`, `TorsionBarProperties`, `ChristieProperties`. The panel therefore edits the main array only; an extra array selected in the viewport would open the main array's panel (it resolves the track through the array's parentAssembly).
- `TrackEditor.SaveBlueprint`/`LoadBlueprint` use `TrackPackedBlueprint` (one Roadwheels / RoadwheelMount / Roadwheel / Suspension / SuspensionSpring). Track presets cannot hold extras without our own extension.
- **Alt-drag:** `VehiclePartTransformManipulationOperator.DuplicateAndBeginTransform` (0x181FA20D0) on the hovered/selected parts, gated by
  - `IsValidDuplicateAndTransformTarget` (0x181FA3050): attached, `options & 0xE0` (translate/rotate/scale allowed), `options & DuplicateEnabled(2)`;
  - `IsValidDuplicateTarget` (0x181FA3170): `options & 2`.
  These are tiny leaf methods: **do not patch them**; set the data they read. The bit comes from the part JSON `transform.duplication`. `wheelArrayPart.json` and `trackPart.json` have `duplication: false`, so Alt-drag on running gear is blocked by data, not code.
- The duplicate itself: `VehicleOperations.Duplicate` → `Operations.Duplicate.Execute` (0x182002E10) → `VehicleObject.Duplicate` (0x181FEC240) = `VehicleObjectSerialization.ToBlueprint` + `SprocketIO.SerializeToJSON` → respawn (`ObjectTreeDestroy.ExecuteRespawn`), then mirror handling (`VehicleTransform.SetMirrors`). Blueprint slots follow `SlotDupeOptions` (Default/ForceLinked/ForceCopied/ForceNew). The result is a new wheelMountArray object, same parent (the track), which the track does not know about.
- The road wheel array object is translatable/rotatable already (`translation`/`rotation` true; `TrackBuild` writes the array transform from its blueprint origin/offset/angle).

## 3. Save / load

- `TrackAssembly.SaveDataInternal` (0x18206F700): writes `trackInstanceInfo` with the four VUIDs, nothing else. `LoadDataInternal` resolves them by VUID. Other arrays parented to the track are not looked at.
- Proposed format: extra arrays saved as ordinary `wheelMountArray` objects (`pvuid` = track, own `wheelMountArrayBlueprintVuid` / `sharedWheelMountBlueprintVuid` / `sharedWheelBlueprintVuid`), plus our own key (e.g. `extraRoadwheelArrayVuids` on the track object, or a TrackExpansion component) and our own suspension/spring blueprints per array.
- Vanilla behaviour with such a file: the extra objects load and Initiate, but nobody calls `TrackInitiation`/`TrackBuild`, so no mounts spawn and no wheels are added (expected result: extras silently ignored). **To test:** orphan `WheelMountArray.OnTransformChanged`/`OnBlueprintModified`/`OnFlagsChanged` (0x182096E90/0x182096C20/0x1820969D0) may dereference a null `parentAssembly` in the designer; if so, save extras under a non-vanilla key/sidecar instead so vanilla never instantiates them.
- **Blueprint order hazard:** extra `suspension` / `torsionBar` blueprints are saved in the vehicle blueprint list. Vanilla `TrySetToFirst` uses the first one of each type, so the main array's blueprints must stay first in that list, or a vanilla load (and our own spawn before we reassign) picks the wrong settings.

## 4. Mixed suspension in the solver (the user's main case)

What the TrackBehaviour gets with several arrays on one side (all from the per-side `springs` array, see `research-suspension.md`):

| Quantity | Vanilla rule | Effect of mixing |
|---|---|---|
| Σk (support stiffness) | sum of every arm's `springConstant` | Fine in principle. But the leaf part's k is ~40× (7.6e6 vs 1.9e5), so one leaf unit dominates the side. |
| L (`suspensionArmLength`, job +0x4C, TrackBehaviour 0x234) | max armLength over arms | Vertical rate ≈ Σk/L². The longest arm sets L for all; short-arm springs are under-counted (soft) when mixed with a long arm. |
| preload (0x22C) | max preloadOffset | One preload for the side; the stiffest/longest unit sets ride height for all. |
| max displacement (0x230) | max travel | Bump stop at the most generous unit's travel. |
| per-arm angle (visual) | each spring's own arm/limits | Correct per unit (each arm swings on its own geometry). |
| bogies | per bogie, kinematic | Unaffected by mixing. |
| weight per mount (preload calc) | mass share / main array count | Wrong with extras unless recomputed. |

So mixing does not crash or need job changes; the per-wheel kinematics are already independent, and only the four scalar side values are shared. **Patch (data only, build time):** after the TrackBehaviour ctor (postfix `TrackAssembly.CreateTrackController` or `EnableBehaviour`, main thread, no job running):
- choose L_eff (e.g. the main array's arm length), and rewrite each native `springs[i].springConstant` (TrackBehaviour+0xF0, stride 0x28, +0x20) to `kᵢ·(L_eff/Lᵢ)²`, so Σk/L_eff² = Σ kᵢ/Lᵢ² (each unit contributes its own vertical rate);
- write `physicsJob` preload/maxDisp/armLength (TrackBehaviour 0x22C/0x230/0x234) to the values we want (e.g. a k-weighted preload, L_eff, the smallest travel);
- apply the leaf fixes from `research-suspension.md` §3 (k scale, pivot-drop radius) per leaf spring.
These offsets are never rewritten by FixedUpdate. Real per-wheel load (one unit carrying more than another) still does not exist; that would mean replacing `SolveConstraints` (job; not recommended).

## 5. Recommended approach

Data model: a TrackExpansion-owned list of extra road wheel arrays per track. Each extra is a real `WheelMountArray` vehicle object parented to the track, with its own array/mount/wheel blueprints (vanilla types), plus its own `SuspensionBlueprint` and spring blueprint. The track's main array stays vanilla (so the vehicle still loads in vanilla with only the main array).

| Step | Patch point | Kind | Notes |
|---|---|---|---|
| Register extras on load | postfix `TrackAssembly.LoadDataInternal` (0x18206F890) | read our key, `TryGetComponentInVehicle`, call `WheelMountArray.TrackInitiation(track, tech)` | main thread |
| Build extras | postfix on `WheelMountArray.TrackBuild` when `this == track.0x108`, or prefix `TrackAssembly.BuildWheelBuffers` (0x18206D930) | call `extra.TrackBuild(track.buildFlags, ctx)` for each extra | must run before BuildWheelBuffers; TrackBuildContext comes from BuildTrackBlueprint, so the TrackBuild postfix (which receives it) is the clean spot |
| Per-array suspension blueprints | postfix `WheelMountArraySpawner.InitiateAssembly` (0x1820996D0) | for extras: set each `SuspensionArm.blueprintSlot` (+0x138) and spring slot (TorsionBar +0xE8 …) to the array's blueprints | overrides `TrySetToFirst` |
| Wheels into belt + physics lists | postfix `TrackAssembly.BuildWheelBuffers` | append each extra axle to `beltBuffer` and `trackBuffer` **together** (same maths/flags as vanilla: flags 0x0A, belt-space z,y, radius, ID, ParentID) | keeps belt index = wheel index; sampler and belt sim are built from these lists |
| Physics of extra mounts | prefix `TrackAssembly.CreateTrackController` (0x1820726D0) | for each extra mount call `EnableTrackPhysicsInternal` into a new list and concatenate into `suspensionBehaviours`; fix weight per mount (`SuspensionSetupInfo` 0x0) and `RoadwheelAxleCount` (0x10) to the total | ref array parameter; also reverse with `DisableTrackPhysicsInternal` on DisableBehaviour |
| Mixed-suspension rates | postfix `CreateTrackController` | rewrite native springs k and 0x22C/0x230/0x234 (§4) | data only |
| Save | postfix `TrackAssembly.SaveDataInternal` (0x18206F700) | add our key with extra VUIDs | |
| Alt-drag | at part load / after `VehicleObject` creation, set `VehicleTransform.options |= DuplicateEnabled` on road wheel arrays only (not rollers); postfix `Operations.Duplicate.Execute` (0x182002E10): if a dupe is a `WheelMountArray` whose source is a track's road wheel array, adopt it as an extra (TrackInitiation, add to list, new blueprints = ForceCopied semantics), request track rebuild | | Mirror: the right track mirrors the left through shared blueprints, not transforms; the extra must be added to the mirror track as well (with the same blueprints), like vanilla's pair of arrays. |
| Editor panel | postfix `TrackEditorModule.CreateEditors` / `TrackEditor` ctor | when the selection is an extra array, rebind the properties to that array's blueprints (or show our own panel) | otherwise selecting an extra edits the main array |
| Delete | postfix on destroy of an extra array object | remove from list, rebuild track | |

Belt endpoints: the sprocket/idler `fixedPatches` (within one radius of the end wheels) are by wheel flags, so extras are unaffected.

## 6. Risks

1. **Hidden single-array assumptions** we have not traced: `TrackAssembly.get_ReturnWheelAssemblyCollection`, `ComputeSprocketInertia`, `BuildDamageModelColliders`, health (`SetTrackHealth`, `TrackHealthSetupInfo`), mass/cost, `OnChassisModified`/sync-length, and `RoadwheelAxleCount` consumers. Each may silently ignore extras (no damage model, no mass) rather than crash. Check each.
2. **Physics arrays fixed at construction:** wheels, springs, bogies, belt radii, ground-sampler ray setups are sized in EnableBehaviour/ctor. Extras must be in the lists before then; any designer change means a full track rebuild (vanilla already rebuilds on change).
3. **Shared vehicle-wide suspension blueprints:** `TrySetToFirst` + blueprint order. Wrong order or a missed reassignment makes every array share one arm length/angle/damper. Vanilla loads may pick an extra's blueprint if it is saved first.
4. **Mixed-suspension tuning:** the solver has one L, preload and travel per side; without our rescale, mixing makes the longest arm and the leaf k dominate. The rescale is an approximation (no per-wheel load).
5. **Duplicate/mirror flow:** enabling `DuplicateEnabled` on the array also allows vanilla Alt-drag where we have not hooked adoption → orphan arrays parented to the track. Keep the flag off rollers and fixed mounts; adopt in the same frame; handle undo (`Duplicate.Revert` 0x182003400). Orphan-array behaviour in vanilla loads must be tested (null parent in OnTransformChanged/OnBlueprintModified).
6. **Harmony safety:** never patch `TrackPhysicsUpdateJob.*`, `BeltSimulationJob`, `BeltCollisions`, `SuspensionSpring.GetPosition`, the `IsValidDuplicate*` leaf methods, `Axle.TryGetBogie`, or the shared `ret` stub. All patch points above are main-thread, large methods (BuildWheelBuffers ~1000 instr, CreateTrackController, LoadDataInternal, SaveDataInternal, InitiateAssembly, TrackBuild, Duplicate.Execute). Write native arrays only with the jobs complete.

## Fallback (per-wheel overrides in one array)
Postfix `WheelMountArray.TrackBuild` and, per mount index, swap that mount's `wheelBlueprintSlot` to an override `WheelBlueprint` and rebuild that mount; or override `IWheelLayoutBuilder.GetWheelArrayBlueprint(i)` results. Suspension *settings* per mount need per-mount `SuspensionBlueprint` slots (same `InitiateAssembly` postfix). Suspension *type* per mount is not possible (all mounts are duplicates of one part), so this does not meet the mixed-suspension goal.

## Address index (new in this note)
| Method | VA |
|---|---|
| TrackAssembly.Initiate / LoadDataInternal / SaveDataInternal | 0x18206BFC0 / 0x18206F890 / 0x18206F700 |
| TrackAssembly.Build / BuildTrackBlueprint / BuildWheelBuffers | 0x18206CAB0 / 0x18206CD90 / 0x18206D930 |
| TrackAssembly.EnableBehaviour / CreateTrackController | 0x182070170 / 0x1820726D0 |
| TrackAssembly.InstantiateWheelMountArray | 0x18206F2A0 |
| WheelMountArray.Initiate / TrackInitiation / TrackBuild | 0x182096700 / 0x182097B50 / 0x1820970B0 |
| WheelMountArray.OnBlueprintModified / OnTransformChanged / OnFlagsChanged | 0x182096C20 / 0x182096E90 / 0x1820969D0 |
| WheelMountArraySpawner.SetCount / InitiateAssembly | 0x182099410 / 0x1820996D0 |
| WheelMount.TrackInitiation / TrackBuildInternal / EnableTrackPhysicsInternal | 0x182093440 / 0x182094310 / 0x182093A50 |
| SuspensionArm.Initiate (TrySetToFirst) / TorsionBar.Initiate | 0x182068DF0 / 0x18206A480 |
| TrackBelt.TrackBuild / ExecuteBeltBuild | 0x18209C190 / 0x18209C3C0 |
| BeltPathGeneration.GenerateBeltKeyPoints | 0x181CEE190 |
| VehiclePartTransformManipulationOperator.DuplicateAndBeginTransform | 0x181FA20D0 |
| IsValidDuplicateAndTransformTarget / IsValidDuplicateTarget (do not patch) | 0x181FA3050 / 0x181FA3170 |
| VehicleObject.Duplicate / Operations.Duplicate.Execute / Revert | 0x181FEC240 / 0x182002E10 / 0x182003400 |
| TrackEditor..ctor / TrackEditorModule.CreateEditors | 0x1820802B0 / 0x182084FD0 |

## Open items to verify in game
- Belt wrap with appended, unsorted extra wheels.
- Vanilla load of a file with an orphan road wheel array (crash or inert).
- The unlisted single-array consumers in risk 1.
- Leaf + torsion bar on one side with the k rescale: ride height and sag.
