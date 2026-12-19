# Research: ERA blocks with their own decoration plate structure

Read-only research (2026-12-17) against the interop/API dump and GameAssembly disassembly (Unity 6000.3.21f1,
BepInEx 6 be.788). Nothing here was tested in game; items marked **[verify]** need a runtime check.
Object field offsets include the 0x10 IL2CPP header; value-type (struct) offsets start at 0. VAs are GameAssembly.dll
addresses (base 0x180000000). Scratch disassembly: `%TEMP%\claude\s\566820161869\scratchpad\era1.txt` … `era15.txt`.

## 0. Verdict

| Question | Answer |
|---|---|
| Can a plate structure belong to a module? | **Yes.** Parenting is plain `VehicleTransform` parenting, and an add-on plate structure placed on a part's placement-surface collider becomes that part's child. Our mod parts already have a PlacementSurface box (`Designer.cs` PartSpacePatch). |
| Does a separate plate structure stay separate in battle? | **Renderers: separate objects, but merged by the renderer merger unless opted out. Damage model: its triangles are merged into the compartment's one mesh, but every triangle keeps its own object index, so they can be found and switched off. Physics: its own `MeshCollider`.** |
| How to link it | **(a) Parent the decoration to the ERA part** (recommended). (b) saved VUID link and (c) overlap detection are worse (§2). |
| Remove at runtime | Hide its 3 renderers (User hide flag), make its damage-model triangles degenerate (array writes, no rebuild), disable its MeshCollider(s). All on the main thread, no Harmony patch on any hot path (§3). |
| ERA block protection | A box in the damage model with its own material (unique RHA/density pair). Kinetic vs HEAT through the ammo mod's per-material channels (Ke / Heat) in its `SimulateFragment` detour (§4). |
| Decoration as armour? | Recommended: **not armour** (skip its damage-model colliders). Option kept: armour while intact (§5). |

---

## 1. Plate structures in the designer and in battle

### 1.1 Data model (summary; details in research-freeform-fuel.md §1.1)

`Sprocket.Vehicles.PlateStructures.PlateStructure : VehicleComponent`

| Offset | Field | Notes |
|---|---|---|
| 0xD0 | `damageModelParameters` (DamageModelParameters struct: RhaFactor 0x0, Density 0x4, SpallFactor 0x8, Priority 0xC) | from the armour tech |
| 0xE0 / 0xE4 | `armourCostMultiplier` / `armourDensity` | mass and cost in Build |
| 0x108 | `highDetailRenderer` (VehicleMeshRenderer) | |
| 0x110 | `lowDetailRenderer` | |
| 0x118 | `shadowProxyRenderer` | |
| 0x120 / 0x128 | `mirroredHighDetail` / `mirroredLowDetail` (Mesh) | |
| 0x130 / 0x138 / 0x140 | `exteriorCollider` / `interiorCollider` / `requiredSpaceCollider` (IVehicleMeshCollider, designer BVH colliders) | |
| 0x148 / 0x150 | `physicsCollider` / `mirrorPhysicsCollider` (UnityEngine.MeshCollider) | battle only |
| 0x1E8 | `blueprintRef` (BlueprintSlot<StructureBlueprint>) | |
| 0x1F0 | `meshReference` (MeshReference<PlateStructureMesh>) | |
| 0x20E | `Applique` (bool, from part def `applique`) | add-on structure part = true |
| 0x218 | `armourTechID` | |
| 0x228 | `armourVolume` | |

`StructureBlueprint : Blueprint`: `BodyMeshVUID` 0x30, `ArmourVolume` 0x34, `PartRepositioning` 0x38,
**`CollisionEnabled` 0x39**, `armourTechID` 0x40.

The plate mesh is saved as a `PlateStructureMeshBlueprint` in the vehicle's mesh list; `BodyMeshVUID` points to it.

Part definitions (`StreamingAssets\Parts`):
- `plateStructurePart.json` (guid 7f8a9d20-…, `applique: false`): the hull/turret structure. Its transform has no
  pickup, translation or mirroring.
- `addonPlateStructurePart.json` (guid 8f8a9d20-…, `applique: true`): the add-on structure. Its transform has
  `pickup`, `translation`, `rotation`, `mirroring`, `duplication`, `airPlacement`, `placementMode: upFaceNormal`.
  **It is placed like any part.**
- `cubePlateStructurePart.json`: a `plateStructurePrefab` (a 0.25 m cube mesh) used by `LoadPrefabPlateStructure`.

### 1.2 Parenting

- Every vehicle object is a node in the `VehicleTransform` tree. `VehicleTransform` fields: `vehicleObject` 0x50,
  **`parent` 0x58**, `placeTarget` 0x60, **`children` 0x68** (List<VehicleTransform>), `localPosition` 0x78,
  `localRotation` 0x84, `mirrorVUID` 0x98. It is saved as `VehicleObjectBlueprint.ParentID`.
- `VehicleTransform.SetParent(VehicleTransform, …)` 0x181FE49F0 is all it takes. `PlateStructureDesigner.NewStructureWithFoundation`
  (0x181E8AA20) does exactly that for turrets:
  1. it spawns the marker part (turret ring);
  2. it gets its `IStructureFoundation`;
  3. it calls `NewStructure(structureGuid)` (0x181E8AC00);
  4. it calls `structure.VehicleTransform.SetParent(foundation.VehicleTransform)`;
  5. it calls `foundation.SetStructure(structure.VehicleObject)`.

  The turret ring is just a part. Nothing restricts a structure's parent to rings or the hull.
- **Placement picks the parent.** `PlaceOperationFactoryPlugin.PlacementRayCast` (0x181FC0E40) raycasts the
  vehicle's collider collection with `ColliderType` 0x10 = **PlacementSurface**. The hit collider's owner
  `VehicleTransform` becomes `PlacementCastHit.Target`, which is the new parent (`PlaceOperation.attachOp` is a
  `ParentChange` op, so it is undoable).
  - `ColliderType` values: Physics 1, Selection 2, RequiredSpace 8, PlacementSurface 16, Detection 32.
  - ModuleOverhaul already gives every mod part a box of type Selection|RequiredSpace|PlacementSurface (`Designer.cs`
    PartSpacePatch). **So an add-on plate structure dropped on an ERA part becomes the ERA part's child with no
    new code.**

### 1.3 Battle: renderers

- `PlateStructure.InstantiateRenderer` (0x181E7C180):
  - it calls `IVehicleRendererFactory.InstantiateMeshRenderer(name, VUID)` (`VehicleRendererRegister.InstantiateMeshRenderer`
    0x1820A2F40, which registers the renderer);
  - it clears `ApplyMainOverlay` (`Flags` &= ~2);
  - it sets `associatedPartType` = 1 and `HideFlags |= User` (hidden until the mesh is synced);
  - it parents the renderer GameObject to the plate's transform.
- The `VehicleRenderer` constructor (0x181FCB060) sets `Flags = 3` (Static | ApplyMainOverlay) and
  `shadowCastingMode = On`. **So plate renderers keep `Static` and are merge candidates.**
- `VehicleRenderer` fields:

  | Offset | Field |
  |---|---|
  | 0x10 | `ID` (VUID) |
  | 0x17 | `Flags`: Static 1, ApplyMainOverlay 2, RequiredByBattleOverlay 4 |
  | 0x18 | `HideFlags`: User 1, Baked 2, Overlay 4, DetailLevel 8, MarkedForDestroy 16 |
  | 0x1C | `shadowCastingMode` |
  | 0x20 | `forceVisible` |
  | 0x38 | `renderer` (UnityEngine.Renderer) |

  `VehicleMeshRenderer` adds `renderer` 0x70 (MeshRenderer) and `filter` 0x78.
- Merger candidate tests:
  - `RendererMergerAssemblyStage.IsValidMergeCandidate` (0x182008370; the same test is inlined in Execute 0x1820076D0)
    = `shadowCastingMode != ShadowsOnly(3) && (Flags & Static)`. It also needs material textures
    (`VehicleMaterial.TryGetMaterialTextures`).
  - `ShadowProxyMergerStage.ValidShadowProxy` (0x182009950) = `shadowCastingMode == ShadowsOnly && (Flags & Static)`.
- Both merger stages group by the renderer transform's grandparent and bake candidates into combined, unreadable
  meshes. They set `Baked` on the sources (research-decorations §3.1).
  - Battle also flattens fixed transforms: `TransformHeirarchyOptimization.ReparentFixedConnectionsRecursive` is
    called from `Vehicle.EnableBehaviour`. So after spawn, the plate's GameObject hierarchy is not a reliable way
    to reach its renderers. **Use the three field references above.**
- **Order in `Vehicle.EnableBehaviour` (0x182091FD0):**
  1. `Build`
  2. `SetupRigidbody`
  3. transform flatten
  4. … `BuildDamageModel` (0x182090060)
  5. … `VehicleAssemblyStaging.Run` (0x181FED5F0). This runs the merger stages.

  **A postfix on `Vehicle.BuildDamageModel` runs after the damage model exists and before any renderer merge.**
- **Consequence:** a separate plate structure has its own renderers, but in battle they are normally baked into
  the compartment's combined mesh together with the hull. To be able to hide it, clear `Static` on its three
  renderers before the merge (§3.1).

### 1.4 Battle: damage model

- `Vehicle.BuildDamageModel` → `VehicleDamageModelGeneration.CreateStructures` (0x181FFCEC0) calls every
  component's `BuildDamageModelColliders(builder)`.
- `PlateStructure.BuildDamageModelColliders` (0x181E7EB10) does this:
  1. If `vehicleObject.flags` (VehicleObject+0x6C) has `Mirrored` (0x20), it adds the mirror half with
     `MeshMirroring.MirrorMeshAdditive`.
  2. It calls `builder.AddMesh(VUID [+0x20], transform.localToWorldMatrix, vehicleObject.entityID [VehicleObject+0x68],
     points, thickness, triangles, damageModelParameters [+0xD0], markers, markerTypes)`.

  This is one call, so a plate structure is **one damage-model object, ID = its VUID**.
- `CompoundStructureBuilder.CreatePlateStructure` (0x181D7B240) and `CreateBoxStructure` (0x181D7AF50) do this:
  1. They get or insert the `MaterialInfo` (spallFactor, rhaFactor, density, priority) in `materialIndices`.
     **Identical parameters share one material index.**
  2. They append `ObjectInfo { int ID = VUID; short materialIndex }` to `objects`. Its index is the **object index**.
  3. They call **`MeshStructure.Add`** (0x181D80820) on `meshEntities[entityID]`. This concatenates the vertices
     (transformed into entity space), thickness and triangles. Every new triangle gets
     `TriangleMaterialInfo { short materialIndex; short objectIndex }` in `materialMap`.

  **All objects of one entity (compartment) share one MeshStructure. Each triangle remembers its object.**
- `CompoundStructureBuilder.Construct` (0x181D7A710) → `CompoundStructure.SetStructures` (0x181D76DC0). That builds one
  `MeshBVH` per mesh with `MeshBVH.SetMesh(vertices, triangles)` (0x181CDFDC0). **SetMesh stores the arrays by reference**
  (MeshBVH `vertices` 0x10, `triangles` 0x18, `nodes` 0x38). It runs synchronously on the main thread (no job).
- Queries read the arrays live:
  - `MeshStructure.WriteIntersectionsToBuffer` (0x181D7FDB0) and `MeshBVH.FindAllIntersectionsRecursive`
    (0x181CE1320) call `Sprocket.PlateMesh.Maths.IntersectsTriangle` (0x181CD4370), which reads `vertices[triangles[…]]`
    at query time;
  - `IntersectsTriangle` is Möller–Trumbore: **a triangle with |det| < ε never hits**.
- Layouts:

  | Type | Fields |
  |---|---|
  | `CompoundStructure` | `materials` 0x38 (MaterialInfo[]: spallFactor 0, rhaFactor 4, density 8, priority 0xC; stride 16), `objects` 0x48 (ObjectInfo[]: ID 0, materialIndex 4; stride 8), **`meshes` 0x50** (MeshStructure[], an inline struct array, **stride 0x58**), `damageApplier` 0x78 |
  | `MeshStructure` (struct) | `transform` 0x0, `vertices` 0x8, `thickness` 0x10, **`triangles` 0x18**, `meshMarkers` 0x20, `meshMarkerTypes` 0x28, **`materialMap` 0x30** (TriangleMaterialInfo[]: materialIndex 0, objectIndex 2; stride 4), `localBounds` 0x38, `bvhTree` 0x50 |
  | `PenetrationSimulation` | `materials` 0x20, `objects` 0x28, `meshes` 0x30, `Penetrator` 0x48 (PenetratorInfo: Mass 0, Diameter 4, Density 8, …), `fragments` 0x80, `fragCount` 0x88 |
  | `Fragment` (struct, stride 0x50) | diameter 0, mass 4, speed 8, travelDistance 0xC, spawnPoint 0x10, direction 0x1C, **hitTriangleIndex 0x28**, depthLookup 0x30, **hitObjects 0x38** (short[] object indices), parentIndex 0x40, **hitStructureIndex 0x42**, **materialIndex 0x44**, pathIndex 0x46, projectileProfileIndex 0x47, flags 0x48 |

- Priorities (`DamageModelParameters` constants): PartPriority 192, ArmourPriority 128, AppliqueArmourPriority 64,
  StructuralSteelRhaFactor 0.4.
- **Consequence:** a separate plate structure is *not* separate geometry in the damage model, but it is fully
  separable. Its triangles are exactly those whose `materialMap[t].objectIndex` is an index `i` with
  `objects[i].ID == plate.VUID`.

### 1.5 Battle: physics and health

- `PlateStructure.EnableBehaviour` (0x181E7C330) does nothing unless `StructureBlueprint.CollisionEnabled` (+0x39) is set.
  If it is set, it adds a convex `MeshCollider` to the plate's GameObject (`physicsCollider` +0x148), and a second one
  for the mirror (+0x150) when the object is Mirrored. They are part of the vehicle rigidbody's compound collider.
  `DisableBehaviour` (0x181E7C5C0) destroys them.
- Plate structures have **no health pool**. Hits on them are not "armour damage"; there is nothing to update.
- Impact marks are timed HDRP `DecalProjector` effects (`ProjectileImpactMark`). After the plate is hidden, a fresh
  mark can float or project onto what is behind it until it fades. This is cosmetic and can be ignored.
- Mass and cost come from `PlateStructure.Build` (0x181E7D0B0): `SetMass` (0x181FD2020) and `SetCost` (0x181FD21C0)
  from `armourVolume × armourDensity`.

---

## 2. Linking a plate structure to its ERA block

| Option | How | Verdict |
|---|---|---|
| **(a) Parented** | The player places an add-on plate structure on the ERA part (vanilla placement parents it), then edits its vertices. The link is `ERA.VehicleTransform.children` → child `vehicleObject.behaviours` → `PlateStructure`. | **Recommended.** Zero save code; the parent is saved by vanilla (`ParentID`). Duplicate, symmetry, undo and delete-with-parent all come from vanilla. Survives loading without the mod: it loads as a plain add-on plate. |
| (b) Saved VUID | ERA stores the plate's VUID. | The radio component has **no blueprint** (Radio fields: model 0xD0, size 0xD8, behaviour 0xE8). The data would have to go in `VehicleComponent.SaveData/LoadData` hooks, and VUIDs are remapped on duplicate and copy, so the link breaks unless the mod remaps it. The LauncherData pattern does not apply (it rides on `CannonBlueprint.Save/Load`). |
| (c) Overlap | The mod finds plates that overlap an ERA box. | Fragile: one plate across two tiles, or the hull plates next to a tile. Use it at most as a designer hint. |

**Recommended rules for (a):**
- A linked decoration is a `PlateStructure` with `Applique` (+0x20E) set whose `VehicleTransform.parent` (+0x58)
  belongs to a VehicleObject whose GUID is an ERA GUID. Only direct children count; hide the whole subtree under it.
- Keep it out of the vehicle's other armour by construction: it is its own add-on structure, never faces of the hull or
  turret mesh. The player must not extend the hull mesh around a tile; that geometry would belong to the hull.
- Designer validation (labels only, no tooltips):
  - mark an ERA decoration that is not an add-on structure;
  - mark one carrying a `Mirrored` flag (VehicleObject flags 0x20). A Mirrored structure carries its own mirror half
    in the same object, so destroying one tile would also hide the half on the other side. Use ERA part symmetry
    instead: each mirrored ERA gets its own child. **[verify]** whether symmetric placement of an add-on structure
    makes two objects or one Mirrored object.
  - mark any non-decoration part placed on an ERA or its decoration.
- Optional convenience: an "Add decoration" button in the ERA editor that:
  1. calls `PlateStructureDesigner.NewStructure(addonPlateStructureGuid, useOperation: true, opGroupID)` (0x181E8AC00);
  2. optionally loads the cube prefab (`LoadPrefabPlateStructure`, 0x181E8A610 / 0x181E8A7A0);
  3. calls `VehicleTransform.SetParent(eraTransform)`, as `NewStructureWithFoundation` does.

  Vanilla placement already does all of this, so the button is optional.
- `PlateStructure.CollisionEnabled`: default it off for decorations (UI or validation hint) so they never add physics
  colliders. §3.3 disables it in battle anyway.

---

## 3. Removing one plate structure (and the ERA box) in battle

**At spawn: one postfix on `Vehicle.BuildDamageModel` (0x182090060).** It runs after the damage model is built and
before the merger stages. For every ERA object on the vehicle:
1. Collect the ERA radio component and its linked plate structures (§2).
2. Clear `Static` (`Flags` +0x17 `&= ~1`) on each plate's `highDetailRenderer` +0x108, `lowDetailRenderer` +0x110 and
   `shadowProxyRenderer` +0x118. This keeps them out of both `RendererMergerAssemblyStage` and `ShadowProxyMergerStage`.
   Call `VehicleObjectModel.MarkDynamic()` (0x18209EBB0) on the ERA's own model. It also needs its own renderer for
   the destroyed-model swap.
3. From `vehicle.DamageModel` (cast to `CompoundStructure`), find every object index `i` with `objects[i].ID` == ERA VUID
   or == a decoration VUID. Then, for every mesh `m` in `meshes` and every triangle `t` with
   `materialMap[t].objectIndex == i`, store `(m, t)` in the ERA's record. Precomputing this makes destruction
   O(own triangles).
4. Keep a per-vehicle list of ERA records: VUID, world OBB, triangle lists, renderers, physics colliders, health pool.

Draw-call cost: each decoration keeps 2–3 renderers out of the merge. That is a few draw calls per tile and should be
measured on a tile-heavy tank.

### 3.1 Hide (main thread, deferred to end of frame)
- For each of the three renderers: `VehicleRenderer.SetVisibleRequest(false)` (0x181FCB5D0) sets `HideFlags |= User` and
  disables the Unity renderer. Alternatively write `HideFlags |= 1` and call `UpdateVisibility()` (0x181FCB630).
  The LOD controller toggles only `DetailLevel`, so the hide survives LOD changes.
- If a renderer was baked anyway (the opt-out ran too late), fall back to research-decorations §3.2 B: un-bake the
  group.
- **Do not Harmony-patch** `SetHideFlag` (0x181FCBCE0, 0x16 bytes), `UpdateVisibility`, `SetVisibleRequest`,
  `IsValidMergeCandidate` or `ValidShadowProxy`. These are tiny leaves; call them or write the fields directly.

### 3.2 Shells pass through (main thread)
- For each stored `(m, t)`: `tri = meshes[m].triangles`; set `tri[3t+1] = tri[3t+2] = tri[3t]`. The triangle becomes
  degenerate and `IntersectsTriangle` rejects it (det = 0).
  - This works for the decoration and the ERA box alike: `DamageModel.Raycast`, `Penetrate`, spall and the bursts'
    sphere casts all go through the same arrays.
  - BVH node bounds stay stale but conservative (broad phase only). No rebuild, no allocation, no job.
- Do it after the shot that set the tile off is fully resolved (see §4.3). Pure array writes outside any simulation
  are safe on the main thread.
- Alternatives (rejected):
  - rebuild the damage model (`SetStructures`): expensive and resets the BVH;
  - set the material to `DamageModelRules.AirMaterialIndex`: the material-block logic may still record the object;
  - collapse vertices: this also works, but triangle writes are simpler.

### 3.3 Physics, mass, health
- `physicsCollider` (+0x148) and `mirrorPhysicsCollider` (+0x150): set `Collider.enabled = false` if they are not
  null. Do not `Destroy` them; vanilla `DisableBehaviour` destroys them at teardown and would hit a dead reference.
- Mass: optional `rigidbody.mass -= tile + decoration mass` (`Vehicle.Rigidbody`). The rigidbody's inertia
  updates itself unless the game set it explicitly. Small effect; can be skipped.
- Plate health: nothing exists. ERA health: kill its pool (`HealthUtils.Kill` 0x181DD8F70, or write `HealthPool.current`
  +0x20 = 0) so the module UI shows Destroyed.

### 3.4 Do-not-patch and threading
- Native detours already owned by AmmoOverhaul. Do not add a second detour or a Harmony patch on these:
  `CompoundStructure.SimulateFragment`, `CreateSpallBurst`, `DamageModelRules.ComputeOvermatchFactor`,
  `ProjectileInstance.Update`, `DamageModel.Raycast`.
- Hot leaves and recursion, never patch:
  - `Maths.IntersectsTriangle`;
  - `MeshBVH.*` (`FindAllIntersectionsRecursive`, `Raycast`, `BuildTreeRecursively`);
  - `MeshStructure.WriteIntersectionsToBuffer`;
  - `StructureIntersection.GetNextMaterialBlock`;
  - `HealthPool.get_Alive`;
  - `VehicleHealthRegister.OnHealthChanged`;
  - `Radio.Initiate` (a shared empty stub).
- Worker-thread code, never patch: `MeshBVHBuildJob`, any `*Job`, `RuntimeAtlasPacker`.
- Safe managed hook points:

  | Hook | VA | Size note |
  |---|---|---|
  | `Vehicle.BuildDamageModel` postfix | 0x182090060 | |
  | `Radio.BuildDamageModelColliders` prefix | 0x1820FE1C0 | ~0x320 B |
  | `PlateStructure.BuildDamageModelColliders` prefix | 0x181E7EB10 | ~0x470 B |
  | `PenetrationSimulation.ApplyFragmentHits` prefix/postfix | 0x181D7EBA0 | AmmoOverhaul's MagazineDamage already uses a Harmony prefix here, and Harmony patches chain |
  | `PlateStructure.Build` postfix | 0x181E7D0B0 | |

  They all run on the main thread, in battle and in the designer.

---

## 4. The ERA block as a damage-model part

### 4.1 Geometry and material
- Replace the radio's module box. Add a prefix on `Radio.BuildDamageModelColliders` for ERA GUIDs that calls
  `builder.AddBox(VUID, localToWorld, entityID, centre, rotation, size, params)` and returns false.
  - `params` are `{ RhaFactor = base, Density = unique, SpallFactor = 0, Priority = 128 (Armour) }`.
  - Object ID = the radio component's VUID, which is also its health-pool ID.
  - Priority 128 rather than the module 192: a module-priority box would override any hull armour it touches.
- Vanilla also has an unused `damageBox` component (`VehicleComponentDamageBoxCollider`, factory
  `VehicleComponentDamageModelBoxFactory`, def `centre/size/rhaFactor/spallFactor/density/priority`; collider fields
  spallFactor 0xD0, rhaFactor 0xD4, density 0xD8, priority 0xDC, Centre 0xE0, Size 0xEC; its
  `BuildDamageModelColliders` 0x1820947E0 calls `AddBox`).
  - Its JSON type string is most likely `"damageBox"` (that literal sits in the metadata string table next to
    `"damageMesh"`) **[verify]**.
  - It would be a second component with its own VUID, and the radio's module box would remain. So the prefix is
    cleaner.
- **One material per ERA type.** Identical `MaterialInfo` values are de-duplicated into one index, so each type needs
  a unique (rhaFactor, density) pair. For example density 3001, 3002, 3003 kg/m³ for Kontakt-1, Kontakt-5 and Blazer.
  That is plausible for ERA and collides with no ArmourCatalog entry. All tiles of one type share a material, so a
  spent tile is removed geometrically (§3.2), not by material.

### 4.2 Kinetic vs HEAT values
- The step rule: penetration = basePen × apModifier / material.rhaFactor, compared with the line-of-sight thickness.
  For a tile of normal depth `d` mm to equal `X` mm RHA at normal incidence, its factor is `X / d`.
- The ammo mod already does per-material channels in `SimRules.Hook`, the `SimulateFragment` detour:
  - every material whose (rhaFactor, density) matches an `ArmourCatalog` `ArmourDef` gets its RHA scaled per step to
    `def.Ke` (kinetic shell), `def.Heat` (HEAT shell or jet) or `def.Blast` (HE, fragments, spall), over `def.GameRha`;
  - HEAT is already line-of-sight only (obliquity exponent 1).
- **Recommended:** add a small public method to AmmoOverhaul, `ArmourCatalog.RegisterExternal(id, gameRha, density, ke,
  heat, blast, noSpall)` (primitives only, so ModuleOverhaul can call it by reflection). `Match` would then also
  search those entries. ModuleOverhaul registers, per type, with tile depth `d`:
  - `gameRha` = max(Ke_mm, 1) / d;
  - `Ke` = that same value;
  - `Heat` = Heat_mm / d;
  - `Blast` = Ke.

  Example: Kontakt-5 on a 60 mm tile gives Ke 2.0 and Heat 5.83. The detour then applies the right channel with no
  new hook.
  - Alternative with no AmmoOverhaul change: `ArmourResistance.Register(id, rule)`.
    - `ArmourQuery` has MaterialIndex, RhaFactor, AmmoType and Part, but no density. The rule can read the density
      from `ArmourResistance.Materials` by index; that table is refreshed by `NoteMaterials` before the rules run in
      the same step.
    - The rule returns `Heat_mm / Ke_mm` when `Part == HeatJet` or (`AmmoType == "HEAT"` and `Part == Shell`),
      otherwise 1.
    - Calling it needs either a reference to AmmoOverhaul.dll (isolate it in its own class, BepInDependency soft) or
      `Expression`-built delegates. Adding `Density` to `ArmourQuery` would remove the lookup.
- Angle: values are at normal incidence. At an angle, line-of-sight grows (HEAT) and the slope table applies (kinetic),
  as for any armour. That is ERA-like (sloped tiles are better). A truly angle-independent value would need the
  impact angle inside the detour; not recommended.
- Without AmmoOverhaul there is no HEAT/kinetic distinction in vanilla. The tile is just a `Ke`-factor box.
- Tandem warheads: the main jet should ignore ERA material. When AmmoOverhaul simulates a tandem main jet, the ERA
  def's channel becomes a tiny factor (e.g. 0.01; never 0, the step divides by it). A flag in the query or role is
  needed.
- PenSim / PlateMap (AmmoOverhaul previews) currently list ERA parts as module boxes (radio type, via
  `ModuleHealth.IsModuleType`). They need the ERA GUIDs as armour boxes with Ke/Heat, and must skip ERA decorations
  (§5).

### 4.3 Detecting "struck by a shell or missile"
- **Hook:** a postfix (or prefix) on `PenetrationSimulation.ApplyFragmentHits` (0x181D7EBA0). Every real hit goes
  through it:
  - vanilla shells;
  - AmmoOverhaul HEAT jets (`HeatShells.cs` ~574), APHE fragments and slugs (`Aphe.cs`), and missiles
    (`LauncherWarheads.cs` ~328).

  Designer previews never call it.
- **Filter:**
  - Projectile: `sim.Penetrator.Diameter` (sim+0x4C) ≥ the threshold (config, default 20 mm). This excludes
    machine guns and vanilla HE shrapnel, which are real small projectiles.
  - Fragment: skip spall. Spall fragments have a profile with `ProjectileFlags.Spall` (2):
    `projectileProfiles[frag.projectileProfileIndex].flags` (profile stride 24, flags at 0x14 per SimRules).
  - AmmoOverhaul's own APHE fragments pass through the role `SimRole.Fragment`. Exclude them with an AmmoOverhaul flag
    or event, or by diameter.
- **Which tile:**
  - for each kept fragment, check `hitObjects` (+0x38: short object indices → `objects[i].ID`) for an ERA VUID;
  - **[verify]** that a shell stopped inside the tile still lists it. If not, use
    `meshes[frag.hitStructureIndex].materialMap[frag.hitTriangleIndex].objectIndex` (+0x42 / +0x28) → `objects[].ID`;
  - geometric fallback: `frag.materialIndex` (+0x44) is an ERA material, and the spawn point lies in that tile's OBB.
- **HE shells and missiles that burst on the tile** (no penetration step): AmmoOverhaul `ShellEffects.EventRaised` with
  `ShellEvent.Burst` and its position. Set off an intact tile whose OBB is within a few cm of the burst point.
- **Timing:** set the tile off, but **apply the removal (§3.1–3.3) at the end of the frame**, e.g. in the
  `VehicleHealthRegister.Update` postfix ModuleOverhaul already has, or a LateUpdate. Otherwise:
  - a HEAT shell's own body sim would remove the tile before its jet sim (same shot) runs, and the tile would never
    stop a jet;
  - in the same postfix, strip hits on ERA VUIDs (MagazineDamage `RemoveHits` pattern) so machine guns do not grind
    the tile's pool down;
  - kill the pool on trigger.
- No effect on neighbouring tiles: only tiles whose own object is hit are set off.

---

## 5. Should the decoration count as armour while the ERA is intact?

| | A. Non-armour (recommended) | B. Armour until the tile is set off |
|---|---|---|
| How | Prefix on `PlateStructure.BuildDamageModelColliders` (0x181E7EB10): return false for linked decorations. They never enter the damage model, in battle or in the designer previews. | Vanilla. On trigger, degenerate its triangles (§3.2) together with the tile. |
| Protection | Exactly the tile's fixed values. | Tile value plus decoration steel, so the user's fixed values are no longer fixed. |
| Ricochet / trigger | Shells reach the tile directly. | A thin cover can **ricochet** a shell before it reaches the tile: no trigger and no protection logic. It also throws spall. |
| Mass / cost | Still priced and weighed as steel by `PlateStructure.Build`. Add a `Build` postfix that calls `SetMass(0x181FD2020)` / `SetCost` with a token value (e.g. 1 mm sheet, or zero). | Vanilla steel mass and cost. |
| Other mods | AmmoOverhaul `PlateMap` / `PenSim` / `EffectiveArmour` use `FindObjectsOfType<PlateStructure>()` and must skip decorations. Expose `ModuleOverhaul.Api.IsEraDecoration(PlateStructure)` (by reflection, parent GUID test). The armour overlay still tints it (cosmetic). | No exclusions needed, but the previews double-count. |
| Removal work | Renderers and physics collider only. | Renderers, physics collider and triangles. |
| Code | One small prefix, one postfix. | No extra code until removal. |

The tile and its decoration are both removed with the §3 steps; only the triangle step differs.

---

## 6. Runtime checks before building
1. Place an add-on plate on a mod part in the designer. Confirm its `VehicleTransform.parent` is the part, and that
   it survives save and load (ParentID) and duplication.
2. In battle, log the three plate renderers' `Flags` and `HideFlags` after spawn. They should not be `Baked` once
   `Static` is cleared in the BuildDamageModel postfix. Also check whether plate renderers were merge candidates
   at all (material textures).
3. Log `objects.Length` and each ERA and decoration object index, and the triangle counts found in `materialMap`.
4. Fire at a tile and confirm `hitObjects` lists the tile when the shell stops in it (§4.3 [verify]).
5. After degenerating the triangles, fire through the spent tile and confirm the shell reaches the hull plate behind
   it (the replay shows no tile).
6. Confirm the `"damageBox"` type string if the JSON component route is ever used.
