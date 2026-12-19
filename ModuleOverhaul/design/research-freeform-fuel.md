# Research: freeform fuel tank and freeform spall liner

Read-only research (2026-12-17) against the game's interop and GameAssembly disassembly (Unity 6000.3.21f1,
BepInEx 6 be.788). Scratch disassembly: `%TEMP%\claude\s\566820161869\scratchpad\ft.asm` (fuel tank) and `ps.asm`
(plate structure).

**Verdict: feasible.** Recommended approach: **a "hexahedron part"**. It is a vanilla `FuelTank` component cloned
under new GUIDs (the PartPatches pattern), with 8 corner points saved in its blueprint. The mod draws and drags the
corner handles itself, and each drag is one undoable designer operation. Both the freeform fuel tank and the spall
liner are built on it. Do not build the fuel tank as a plate structure (see section 1.3).

---

## 1. Plate-structure vertex editing (vanilla)

### 1.1 Data model
- `PlateStructure : VehicleComponent` (hull, turret, add-on plates). It holds `blueprintRef` (`StructureBlueprint`:
  `BodyMeshVUID`, `ArmourVolume`, `PartRepositioning`, `CollisionEnabled`, `armourTechID`) and
  `meshReference : MeshReference<PlateStructureMesh>`. Flags: `Applique` (add-on armour, from
  `PlateStructureDefinition.applique`) and `Mirrored`.
- `PlateStructureMesh : VehicleMeshObject` owns a `Sprocket.PlateMesh.EditMesh`. That is a half-edge mesh:
  `vertices/edges/faces/loops` lists, a selection, per-face/vertex thickness and rivet layers.
- It is saved as `PlateStructureMeshBlueprint`, which holds a `MeshBlueprint`: flattened `vertexPositions` floats,
  `serializedEdges`, `serializedFaces` (with thickness) and edge flags, plus grid size, smooth angle, an optional
  generation blueprint and the rivet map. It sits in the vehicle blueprint's mesh list, and
  `StructureBlueprint.BodyMeshVUID` points to it.
- `PlateStructureMesh.ExecuteRebuild` calls `EditMesh.Build`, then
  `MeshThicknessOperations.GetMeshSolidVolume` / `GetMeshCentroid`, then tessellation and rivets. It produces the
  max/min-detail Unity meshes and TessellatedMeshes (`DamageModelMesh`, `PhysicsCollisionMesh`,
  `Exterior/InteriorInteractionMesh`, `RequiredSpaceMesh`, `PartRepositionMesh`).
  - **`SolidVolume` is the volume of the plate material (area × thickness, per face via `CalculateVolume(face)`),
    not the volume the plates enclose.** Nothing in vanilla computes an enclosed volume.
- `PlateStructure.Build` calls SyncMesh, MarkCollidersDirty, SetArmourMaterial, then SetMass/SetCost from the armour
  volume.
- `PlateStructure.BuildDamageModelColliders` calls the builder's thickness `AddMesh` (armour priority, with optional
  mirror copy via `MeshMirroring.MirrorMeshAdditive`).
- `PlateStructure.EnableBehaviour` adds convex Unity `MeshCollider`s (physics, and the mirror).

### 1.2 Editor
- `PlateStructureDesigner : VehicleEditorModule` holds the part GUIDs `plateStructureGuid`,
  `addonPlateStructureGuid` and `turretRingPartGuid`, plus a shared `MeshEditor` and `MeshOperatorContext`.
  `NewStructure(partGuid, useOperation, opGroupID)` creates structures. `CreateEditors` builds a
  `FreeformPlateStructureEditor`, or a generated-hull editor when the mesh has a `GenerationFormat`.
- `PlateStructureEditor : VehicleComponentEditor<PlateStructure>` holds `PlateStructureEditOperations`
  (`opControl : IOperatable`, MeshEditor, `ITransformInputProvider`). Its methods are Fill, CreateHole, Merge,
  Duplicate, Split, Extrude, Delete, thickness, Pick, Box/RadialSelect, Slope, and `Transform(mode, axis, space,
  groupID)`, which returns a `MeshGeometryEditOp`.
- Every edit is a `StructureEdit`. It wraps an `Operations.Operation` with managed-style delegates (`execute`,
  `revert`, `start`, `update`, `finish`, `cancel`) and is queued with `IOperatable.Execute(op, groupID, mode)`.
  Undo and redo come from `Operations.IOperationController.Undo/Redo`.
- Vertex drag works like this: `FreeformPointerOperator` picks vertices, edges or faces (MeshEditing PickOp,
  BoxSelectOp). `Design.TransformPointerOperator(MeshGeometryEditOp, ITransformInputProvider)` then runs a
  grab/rotate/scale with axis constraint and draws the gizmo (`MeshGeometryEditOp.DrawGizmos`). There is no
  per-vertex handle: you select, then transform.
- Generated hulls use a different handle system, `Sprocket.MeshGeneration.Handles`. Each `Handle` struct has
  `axis`, a `Func<float> get` and an `Action<float> set`. `HandleRaycaster` draws and raycasts the handles, and
  `HandleMoveOp` drags one value along one axis. These handles are one-dimensional (push a face). They cannot drag a
  corner freely.

### 1.3 Can these tools edit a non-plate part, or can a fuel tank be a plate structure?
- **The editor tools cannot work on another part.** `PlateStructureEditor`'s context and `StructureEdit.Initiate`
  take a `PlateStructure` and a `PlateStructureMesh`. `MeshEditor` works through IL2CPP interfaces
  (`IMeshEditTarget`, `IGeneratableMesh`, `IReadOnlyMesh`, `IMeshWriter`). Implementing those would need
  ClassInjector interface injection, and no mod here uses ClassInjector. That is fragile, so rule it out.
- **A fuel tank as a flagged plate structure is possible, but it is the worse path.** You would clone the
  plate-structure part under a fuel GUID and seed a box mesh (8 vertices, 6 quads). The editing, undo, symmetry and
  saving would then come free. But the costs are:
  - It is armour. Its walls go into the damage model at armour priority with thickness, it is priced and weighed as
    armour, and it appears in the armour overlay. It also appears in the ammo mod's `PlateMap` / PenSim
    effective-armour tracing, which treats every plate structure as armour and would need an exclusion.
  - The fuel system does not know it. `FuelTankAssemblyStage.Execute` gathers the vehicle's `IFuelTank`
    components, reads `Behaviour` for each, skips null, and builds `FuelTankVehicleModule(array)` (disassembly).
    A plate structure is not an `IFuelTank`, so the mod would have to build `FuelTankBehaviour`, its health pool,
    leak and fire wiring, and patch the assembly stage or the module constructor.
  - It would need its own enclosed-volume code (divergence theorem over `EditMesh.Faces`) with closed-mesh
    validation, because the user can Extrude, Split or Delete. Those operations would have to be blocked or
    validated for fuel structures.
  - It has compartment, foundation and part-repositioning semantics (`IStructureFoundation`, `chassisBlueprint`,
    `requiredSpaceCollider`). Parts attach to it and it is listed among the hull structures.
  - It needs the fuel UI (capacity, totals) added to a plate editor.

---

## 2. A custom part with 8 corner handles: designer APIs

There are no vanilla per-part handles. The fuel tank's "scale handles" are the generic transform gizmo in scale
mode (`VehiclePartTransformManipulationOperator`, `TransformGizmoHandle`). `FuelTank.OnTransformChanged`
(`ManualScaleChange`) folds the transform scale into the blueprint `Width/Height/Length` and calls
`RequestRebuild`. So the corner handles are new mod code. Everything they need exists:

| Need | API |
|---|---|
| Draw corners and edges | `VehicleEditor.DrawGizmos` postfix (the ammo mod already does this in ApheEditor.cs). `IPrimitiveDrawer.DrawSphere / DrawWireSphere / DrawCube` and `IEdgeDrawer.DrawEdge(p0,p1,width,depthTest,mat)` through the `IGizmoDrawer` |
| Pointer ray / pick | `IPointerOperatorContext.PointerRay`, `PointerPosition`, `View/ProjectionMatrix`, `PointerOverGUI`. Or `Camera.ScreenPointToRay` + `Mouse.current` as PlateMap.cs / LauncherEditor.cs do. Pick the corner nearest in screen space within N px |
| Stop vanilla taking the click | Prefix on `VehicleEditorDefaultPointerOperator.Update` and `VehiclePartTransformManipulationOperator.Update`: while a corner is hovered or dragged, return a "handled" `PointerInputHandleResult` and skip vanilla |
| Drag | Move in the camera-facing plane through the corner, with optional axis lock (keys X/Y/Z, matching the plate editor) and grid snap (`EditMesh.gridSize`-style step) |
| Undo / redo | (a) `IVehicleOperationCreator.CreateOp(name, VehicleOperationCallbacks{Execute, Revert, UpdateStart, Update, Cancel, Release}, …)`. The callbacks are `Il2CppSystem.Func/Action`, so managed lambdas convert. (b) `VehicleComponentEditor.NewBlueprintEditFrame(name, blueprint, instigator, groupID, …)`, the IDisposable snapshot the property edits use. If the snapshot goes through `FuelTankBlueprint.Save/Load`, the mod's corner data is undone with it (to verify). `Operations.Operation` itself also has delegate fields with `op_Implicit` from `System.Func` |
| Selection | Only show handles when the part is selected. `FuelTankDesigner.GetSelection` / `CreateEditors` give the selected FuelTank; a `FuelTankEditor.OnGUI` postfix adds labels (capacity, volume, reset-to-box) |

No ClassInjector is needed: the mod adds hooks and lambdas only.

---

## 3. The vanilla fuel tank today, and what a hexahedron replaces

`FuelTank` fields: model @0xD0, behaviour @0xD8, boxCollider @0xE0, blueprintSlot @0xE8, Dimensions @0xF0,
Axis @0xFC, Shape @0x100 (0 = Box, 1 = Barrel), capacity @0x104. `FuelTankBlueprint` stores Width/Height/Length as
`ushort` mm.

| Aspect | Vanilla (from disassembly) | For a hexahedron |
|---|---|---|
| Capacity | `GetCapacity`: Box = x·y·z·1000 L. Barrel = π·(a/2)·(b/2)·len·1000 on `axis`. **`GetCapacity` has no direct callers: `Build` inlines the same maths**, so patching GetCapacity does nothing | `Build` postfix: write `capacity` (@0x104) from the hexahedron volume × 1000 L |
| Mass / cost | `Build`: mass from the inlined volume (shell factor), `SetMass`; cost `SetCost` (×0.2025 constant) | Re-run `SetMass` / `SetCost` in the postfix from volume and surface area |
| Model | `GetModelScale(shape,size)` scales the box or barrel model | Replace the model's mesh with a procedural 8-vertex, 12-triangle mesh (flat-shaded, duplicated vertices per face, reused tank material), and set the scale to 1 |
| Selection / clip collider | `Initiate`: `VehicleColliders.NewBoxCollider(this, layer, type, flags)`. The box is sized in Build | Set the box to the hull's bounding box and add a mesh collider (`VehicleColliders.NewMeshCollider` + `IVehicleMeshCollider.SetMesh(verts,tris)`) of the same types, so selection, required-space intersections and the armour-clip overlay follow the real shape. Alternatively shrink the box to zero |
| Damage model | `BuildDamageModelColliders`: one `builder.AddBox(VUID, localToWorld, vehicleEntityID, pos, rot, size, params)` with `DamageModelParameters{Rha 0.1, Density 0.832, Spall 0, Priority 0xC0}`. The object ID is the component VUID, which is how health pools are keyed | Prefix that skips vanilla for mod GUIDs and calls `builder.AddMesh(VUID, localToWorld, entityID, 8 verts, 36 indices, params)` with the same parameters |
| Centre of mass | `CalculateCenterOfMass_LocalSpace` (box centre with the barrel offset) | Postfix that returns the solid's centroid (volume-weighted tetrahedron centroids) |
| Health / leak / fire | `GetFuelTank(IHealthPoolSource)` makes the `FuelTankBehaviour`, its health pool and leak (`HealthDeltaToLeakRateDelta(capacity, …)`) | Unchanged. It reads `capacity`, so it follows the volume |
| Battle fuel | `FuelTankAssemblyStage` → `FuelTankVehicleModule` | Unchanged |

**Volume of the hexahedron:** triangulate each quad face with a fixed diagonal (the same one the mesh and colliders
use). Then V = (1/6)·Σ over the 12 triangles of a·(b×c), and the centroid comes from the 12 tetrahedra to the
origin.

**Shape validity:** require every tetrahedron of a 6-tetrahedron split to have positive volume, and every vertex to
be on the inner side of every face triangle (convex). If a drag breaks this, reject it or clamp it to the last valid
position. Keep a minimum edge length of 20 mm.

---

## 4. Saving

- Add a `FuelTankBlueprint.Save` postfix that writes `info.AddValue("moFreeform", "x,y,z;…")`: 8 corners in mm,
  local to the part. Add a `Load` postfix that reads it as optional (the `LauncherData` / `Rods` pattern). The data
  is per part instance, inside that part's blueprint in the vehicle file.
- Write `Width/Height/Length` as the hull's bounding box. Then the vanilla model, box and early code stay sane,
  and loading without the mod gives a box tank of the same outer size.
- A missing key means the mod uses the default box corners from Width/Height/Length, so newly placed parts start as
  boxes.
- Mirrored copies: the symmetry or flip copy must mirror the corners (negate local X and reverse the face winding).
  Hook the mirror/flip path, or store the corners in the unmirrored frame and mirror at build time when the
  transform is mirrored.

---

## 5. Spall liner (extra item)

### 5.1 How spall works in vanilla
- The vehicle damage model is built once at spawn: `Vehicle.BuildDamageModel` → `VehicleDamageModelGeneration.CreateStructures`
  → each component's `BuildDamageModelColliders(builder)` → `IDamageModelConstructor.CreateBoxStructure` or
  `CreatePlateStructure`. The result is a `CompoundStructure` with `materials` (MaterialInfo: RHA, density, …),
  `objects` (ObjectInfo `{int ID; short materialIndex}`, where ID is the component VUID) and `meshes`.
- A hit runs `CompoundStructure.Penetrate` → `SimulateFragment(sim, index)` for each fragment in the tree. Each step
  takes a fragment through the next block of material: penetration = basePen × apModifier / material.rhaFactor,
  then slope rules. It spawns children: the continuation, deflection, and spall via the static
  `CreateSpallBurst(sim, ref SpallSpawnBurst)`, which makes up to 32 fragments of volume/count. Spall fragments
  carry `ProjectileFlags.Spall` in their profile.
- Modules are obstacles with low RHA (fuel tank 0.1). A fragment that passes through records the object in its hit
  list. `PenetrationSimulation.ApplyFragmentHits` then deals `GetDamage(mass, speed)` to each ID via
  `IDamageApplier.HealthDelta(id, …)`, which reaches the component's health pool (`IHealthPoolSource.CreateHealthPool(VUID, max)`).
- Ammo mod hooks that already exist:
  - `SimRules` is a native detour on `SimulateFragment`. It knows whether the step is spall, and scales any
    material's RHA per step through `ArmourResistance` rules or `ArmourCatalog` channels (Ke / Heat / Blast, where
    spall and fragments use Blast). It identifies materials by their (rha, density) pair.
  - `SpallDetour` is a native detour on `CreateSpallBurst`.
  - `MagazineDamage` is a prefix on `ApplyFragmentHits` that reads and removes hits per ID (`SimInterop.ReadHits` /
    `RemoveHits`).

### 5.2 How a liner catches spall
- **Recommended: the liner as a damage-model part.** It is a hexahedron part, so it has the same corner editing.
  - Its `BuildDamageModelColliders` adds `AddMesh(hexahedron)` with module priority 0xC0, SpallFactor 0 (it throws
    no spall itself), a low RHA (it barely slows shells), and a **density unique to this liner**, for example
    0.95 + k·1e-4. That gives each liner its own material slot.
  - A per-step rule (an `ArmourResistance` rule, or a liner entry in `SimRules`) multiplies that material's RHA by
    about 1e4 when the step is spall (`ShellPart.Spall`), and optionally for HE fragments. The spall then embeds in
    the liner and stops.
  - Because the stop happens inside the native simulation, modules behind the liner are never put in the hit list.
    The designer's penetration preview and the replay show the same stop.
  - The hits the liner records (on its own VUID) damage its health pool.
- **Removing itself:** when its pool reaches 0, the mod:
  1. adds the liner's (rha, density) key to a dead set, so the rule returns a tiny multiplier such as 1e-3 (never 0,
     because the step divides by RHA);
  2. removes further hits on its VUID in the `ApplyFragmentHits` prefix (the MagazineDamage pattern);
  3. hides its renderers.

  The damage model is not rebuilt.
- **Rejected alternative: a mod-side ray test in `ApplyFragmentHits`.** Hit lists hold object IDs without distances,
  so the mod cannot tell which modules lie beyond the liner without testing every module's geometry along every
  segment. The preview would also still draw spall passing through. Use it only as a fallback if a material cannot
  be made unique.
- **Liner base component:** the cheapest base is again `FuelTank` under a liner GUID, but it must not become a fuel
  tank. Intercept its `GetFuelTank` / behaviour so `Behaviour` is null (the assembly loop skips null). Create its
  own health pool with `CreateHealthPool(VUID, max)` (ModuleOverhaul already patches `CreateHealthPool`). Exclude it
  from the fuel-tank UI totals.
  - Alternatives: a `Radio` clone (has `size` and a health pool, but registers a radio), or a ClassInjector-made
    `VehicleComponent` (riskiest).
- Mass and cost come from the liner volume × liner density (aramid or glass, about 1.4 t/m³), not the
  damage-model density.
- Alternative shape source: the liner as an applique plate structure with a liner material. It hugs curved hull
  walls with no new handles, and plate thickness gives mass. But plate structures have no health pool (it would
  need mod-side tracking) and that path does not use the corner editing the user asked for.

---

## 6. Risks
- **Tiny or inlined native methods:**
  - `FuelTank.GetCapacity` is inlined into Build, so patch `Build`, not GetCapacity.
  - Getters such as `FuelTank.Capacity`, `Vector3.get_Item` and the 2-3 instruction property accessors are often
    inlined. Never patch them.
  - Structs that cannot be passed directly (`SpallSpawnBurst`, `PenetrationFragment`, `DamageModelParameters` by
    ref) need raw native detours or careful `ref` marshalling. The ammo mod documents these crashes.
- **One detour per method:** two plugins detouring `SimulateFragment` must not fight. Put the liner rule into the
  ammo mod's `ArmourResistance.Register` API, which is public and spall-aware, instead of a second detour. Or make
  ModuleOverhaul's liner depend on AmmoOverhaul being present, with a vanilla-only fallback rule hooked
  separately.
- **Threads:** penetration simulations are run from the main thread in battle and in the designer (the ammo mod
  relies on this). Plate tessellation may use jobs, but the recommended path does not touch it. Keep the
  hexahedron mesh and collider rebuild on the main thread in `Build`.
- **Designer input:** the hardest part. The default and transform pointer operators must not also act on the click
  (prefix return-false while a corner is hot), and keyboard shortcuts must not fire while dragging. An `Escape` or
  right-click cancel must revert.
- **Undo snapshot:** confirm that `NewBlueprintEditFrame` round-trips through `FuelTankBlueprint.Save/Load`, so the
  corners are restored. Otherwise use `CreateOp` with an explicit before/after corner revert.
- **Symmetry, flip and duplicate** must copy or mirror the corner data.
- **Vehicles loaded without the mod** lose the mod parts (unknown GUID). That is the same as the ammo mod's racks.
- **Ammo mod compatibility:**
  - `PlateMap` treats modules as boxes (`ModuleBox`), so liners should be added there as stop layers for spall.
  - `ModuleHealth` HP tables need entries for the new kinds.
  - The penetration replay should show the liner stopping spall (it will, because the stop is native).

## 7. Recommended plan
1. **Hexahedron core (shared):** corners in the blueprint (Save/Load postfixes), a procedural mesh,
   bounding-box Width/Height/Length, a mesh collider, the volume and centroid, and a validity check.
2. **Freeform fuel tank:** a `FuelTank` clone GUID, then:
   - a `Build` postfix for capacity, mass and cost;
   - a `BuildDamageModelColliders` prefix that adds the hexahedron mesh;
   - a CoM postfix.

   Everything else stays vanilla.
3. **Corner handles:**
   - gizmo draw in a `VehicleEditor.DrawGizmos` postfix;
   - screen-space pick;
   - pointer-operator prefixes to take input;
   - camera-plane drag with axis lock and snap;
   - one undoable operation per drag.
4. **Spall liner:**
   - the same hexahedron part with a unique per-liner material;
   - a spall-only RHA multiplier rule (via the AmmoOverhaul `ArmourResistance` API);
   - its own health pool;
   - on death: dead-set the material, strip its hits, hide it.
