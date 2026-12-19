# Research: splitting mirrored plate structures (and the camouflage bug)

Read-only research (2026-12-17) against the interop/API dump, GameAssembly disassembly and the compiled vehicle
shader (Unity 6000.3.21f1, BepInEx 6 be.788). Nothing here was tested in game; **[verify]** marks runtime checks.
Object field offsets include the 0x10 IL2CPP header; struct offsets start at 0. VAs are GameAssembly.dll addresses.
Scratch output: `%TEMP%\claude\s\566820161869\scratchpad\` — `mir1.txt`, `mir2.txt`, `uv1.txt`, `paint1.txt`, `place.txt`,
`psinit.txt`, `ns.txt`, `dup.txt`, `dup2.txt`, `flip.txt`, `pe.txt`; shader disassembly in `dxbc\v\` (GBuffer pixel shader
`v_0010C3AA.txt`, its vertex shader `v_00095B6A.txt`). New scratch tools: `scan\` (`sc.sh DUMP|FIND <type filters> [regex]`,
whole-method disassembly and binary-wide pattern search) and `dxbc\` (LZ4-unpacks the VehicleLit5 shader blob from
`sharedassets0.assets` and disassembles it with d3dcompiler_47).

## 0. Verdict

| Question | Answer |
|---|---|
| What makes a structure Mirrored? | Only **placing it with symmetry on** (`PlaceOperation.ApplyFreePlaceOperation`). That sets flag 0x20 on *every* part placed symmetrically; plate structures differ because `PlateStructure.Initiate` **removes the `MirrorWithDuplicate` placement option**, so no twin is spawned and the structure draws its own mirror half. Hull/turret structures are never Mirrored. |
| What does the vertex-edit "mirror" in the plate editor do? | Something else: it mirrors edits **inside one mesh** across the structure's own local x = 0 (KD-tree vertex pairs). It knows nothing about `mirrorVUID`. |
| How is camouflage projected? | **Not from UVs.** The vertex shader computes `paint = _PaintCoordMatrix · objectPosition − (0,1,1)`; the pixel shader samples the paint texture at `paint.xz · acos(normalize(paint).y) · 0.22`. The matrix is per material, built from the object's transform relative to its dynamic parent. UV0 (the plate's own planar unwrap) only drives the steel base-colour/ARM/normal/grime-mask textures. |
| Why does the mirrored half wrap wrongly? | Most likely **the `Flipped` flag, not the mirroring itself.** Every new object gets `AutoFlip`; `ExecuteAutoFlip` sets `Flipped` when the object's origin has x < 0 in its dynamic parent. The painter then puts x-scale −1 into the paint matrix (meant for parts whose model is flipped), but a plate structure's geometry ignores `Flipped`. The camo of the whole structure is reflected about the plate's own origin, and the mirror half (far from the origin) samples a completely different area. A Mirrored structure is otherwise shaded continuously, because both halves are in one object space with one paint matrix. **[verify]** with the tests in §2.4. |
| Would two separate objects fix it? | **Not on their own.** The copy on the x < 0 side would be `Flipped` too and show the same bug. The fix for the camo is to clear `AutoFlip`/`Flipped` on plate structures (§2.5); splitting is a separate, optional feature. Splitting does fix the mirror-imaged UV0 detail textures (steel texture, weld/grime masks) on the generated half. |
| Symmetric vertex editing after a split? | Lost in vanilla: the plate editor only mirrors within one mesh. Moving/rotating the pair stays symmetric through `mirrorVUID`. The mod can keep vertex edits symmetric by regenerating the twin's mesh from its partner after each edit (§4.4). |
| Recommended | (1) Ship the camo fix (clear AutoFlip/Flipped on plate structures). (2) If a split is still wanted: **option (b), an explicit undoable "Split mirror" action** on a selected Mirrored add-on structure, plus an optional mirror-sync of vertex edits. Avoid (a) (vanilla twin spawning) and (c) (battle-time split). |

---

## 1. How a plate structure becomes Mirrored

### 1.1 Data and flags

| Item | Offset / value |
|---|---|
| `VehicleObject.flags` | +0x6C. Mirrored 0x20, Flipped 0x800, AutoFlip 0x1000, Dynamic 0x4000, FlippingDisabled 0x10000, Installed 0x80 |
| `VehicleObject.entityID` | +0x68 |
| `VehicleTransform.options` (`PlacementOptions`) | +0x24. XMirrorEnabled 1, DuplicateEnabled 2, SnapToCentre 4, ManualRotation 8, **MirrorWithDuplicate 0x10**, AllowTranslate 0x20, AllowRotate 0x40, AllowScale 0x80, AllowAirPlacement 0x100, LockAttachStatus 0x400, DisableChildSnapping 0x800 |
| `VehicleTransform` | scale 0x28, vehicleObject 0x50, parent 0x58, placeTarget 0x60, children 0x68, localPosition 0x78, localRotation 0x84, dirtyFlags 0x94, **mirrorVUID 0x98** |
| `VehicleObjectSerializedFlags` (saved) | Flipped 1, AutoFlip 2, **Mirrored 4** (`VehicleObjectSerialization.GetSerializedFlags` 0x181FECA10, restored in `ApplyBaseObjectState` 0x181FECFC0) |
| `PlateStructure` | mirroredHighDetail 0x120, mirroredLowDetail 0x128, exterior/interior/requiredSpace colliders 0x130/0x138/0x140, physicsCollider 0x148, mirrorPhysicsCollider 0x150, physicsMeshProxy 0x198, physicsMeshMirroredProxy 0x1A0, exteriorMaterial 0x1C8, blueprintRef 0x1E8, meshReference 0x1F0, Applique 0x20E, meshRefresh 0x20F, armourTechID 0x218, weldLength 0x220, cutCount 0x224, armourVolume 0x228 |
| `StructureBlueprint` | BodyMeshVUID 0x30, ArmourVolume 0x34, PartRepositioning 0x38, CollisionEnabled 0x39, armourTechID 0x40 |
| `PlateStructureMesh` (VehicleMeshObject) | id 0x18, userCount 0x1C, editMesh 0x50, maxDetailMesh 0x70, minDetailMesh 0x78, solidVolume 0x1E4, weldLength 0x1E8, plateCutCount 0x1EC |
| `PlateStructureMeshBlueprint` | Name 0x10, GridSize 0x18, SmoothAngleThreshold 0x1C, MeshBlueprint 0x20, GenerationBlueprint 0x28, GenerationBlueprintID 0x30, GenerationFormatID 0x38, RivetMap 0x40 |
| `MeshBlueprint` | vertexPositions (float[]) 0x10, serializedEdges 0x18, serializedEdgeFlags 0x20, serializedFaces 0x28 (`SerializedFace` struct: vertices int[] 0x0, thicknesses ushort[] 0x8, thickenModes 0x10, thickenEdgeIndicies 0x18) |

### 1.2 Which operations set the flag

- **`PlaceOperation.ApplyFreePlaceOperation` 0x181FBF8C0** is the only writer in game code (binary-wide scan for writes to
  `+0x6C` bit 0x20; `VehicleObjectMarking.SetMirrored` 0x181FD9B40 exists but has no callers):
  1. it applies the hit or miss to the placement (`Placement.mirrorEnabled` +0x5C is cleared when the part snaps to
     the centre, `PlacementInfo.isSnapped` +0x80);
  2. **0x181FBFB82–0x181FBFBA4: if `mirrorEnabled` set `flags |= 0x20`, else clear it, then `RequestRebuild`. This runs
     for every part type;**
  3. **0x181FBFBA9: only if `VehicleTransform.options & MirrorWithDuplicate (0x10)`** does it call
     `ApplyDuplicateMirrorState` 0x181FBFDE0, which runs `Duplicate(DuplicateOptions.Instance = 2)` on the target, keeps it
     in `PlaceOperation.mirror` (+0x18) / `mirrorSpawn` (+0x48), and links the pair with `VehicleTransform.SetMirrors`
     0x181FE59E0. Turning symmetry off reverts the duplicate (or uses `DestroyObject` when the part started mirrored,
     `initiallyMirrored` +0x64). The twin's placement comes from `PlacementInfo.ApplyMirror` 0x181F79D50: position through
     `mirrorMatrix` (+0x40), rotation `(x,y,z,w) → (−x,y,z,−w)`, **same scale (no negative scale)**.
- **The plate-structure special case: `PlateStructure.Initiate` 0x181E7B440**, on its own VehicleTransform:
  - 0x181E7B986: `options &= ~0x800` (DisableChildSnapping);
  - **0x181E7BA58: `options &= ~0x10` (MirrorWithDuplicate)**. This is the one line that makes plate structures "one
    Mirrored object" instead of "two linked objects";
  - 0x181E7BC9B: if `options` lacks XMirrorEnabled set `FlippingDisabled` (0x10000), else clear it. Add-on structures
    (part JSON `mirroring: true`) therefore keep flipping enabled; the hull/turret structure (`mirroring: false`) gets
    FlippingDisabled.
- Who can be Mirrored: only objects placed through `PlaceOperation` with XMirrorEnabled. That is the **add-on structure**
  (`addonPlateStructurePart.json`: mirroring, duplication, pickup all true). The hull structure (`plateStructurePart.json`:
  mirroring/pickup false) and turret structures (spawned by `NewStructureWithFoundation` 0x181E8AA20, never placed) are
  never Mirrored. Re-placing (pickup/Reattach), symmetric Ctrl+D placement and symmetric initial placement all go through
  the same `ApplyFreePlaceOperation`, so each of them can set or clear the flag.
- The **"mirror" toggle in the freeform editor** (`FreeformPlateStructureEditor.mirror` BoolProperty) is unrelated to the
  flag: it is vertex-edit symmetry inside one mesh (see §3).

### 1.3 Where the mirror half is generated (all from the one saved half)

The mirror matrix: `PlateStructure.GetMirrorMatrix` 0x181E7DA70 takes the first place-target parent with the Dynamic
flag (`VehicleTransformQuery.GetFirstPlaceTarget(0x4000)` 0x181FE7D80), else the vehicle root, and returns
`plate.worldToLocal · anchor.localToWorld · Scale(−1,1,1) · anchor.worldToLocal · plate.localToWorld`. So the mirror plane is
the turret's or the hull's x = 0, expressed in the plate's local space.

| Consumer | Code | What happens |
|---|---|---|
| Rendering | `PlateStructure.SyncMesh` 0x181E7E190 | If not Mirrored: renderers +0x108/+0x110/+0x118 get the mesh's max/min-detail meshes, and the mirrored meshes are destroyed. If Mirrored: `EnsureMesh` (0x181E7E090) the two meshes at +0x120/+0x128, then `MeshMirroring.MirrorMeshAdditive(Mesh,Mesh,matrix)` 0x181D46290 writes original + reflected copy into them. high = mirroredHighDetail, low and shadow proxy = mirroredLowDetail. |
| `MirrorMeshAdditive` (Mesh) | 0x181D46290 → `MirrorSubMeshes` 0x181D47310 | Copies positions (transformed), normals (3×3 transformed), **UV0 copied verbatim**, triangles with **winding swapped (a,c,b)**, submeshes; then `RecalculateBounds` + `RecalculateTangents`. Other UV channels are dropped (plate meshes only have UV0 anyway: `TessellatedMesh.ToUnityMesh` 0x181E666C0 writes position, normal, UV0, triangles, then RecalculateTangents). |
| Designer BVH colliders | `SyncMesh` 0x181E7E7BD–0x181E7E9CC | `TessellatedMesh.Combine` of the exterior/interior/required-space meshes, then the array overload `MirrorMeshAdditive` 0x181D46940 three times, then `IVehicleMeshCollider.SetMesh` on +0x140, +0x130, +0x138. Selection, picking, armour-clip and required-space intersections see both halves. |
| Physics | `PlateStructure.EnableBehaviour` 0x181E7C330 (0x181E7C4E0) | Only when `StructureBlueprint.CollisionEnabled` (+0x39): a second convex MeshCollider (+0x150) from `physicsMeshMirroredProxy` (+0x1A0). |
| Damage model | `PlateStructure.BuildDamageModelColliders` 0x181E7EB10 (0x181E7ECF6) | `MirrorMeshAdditive` (arrays) on the damage-model mesh, then **one** `builder.AddMesh` call. Both halves are one damage-model object with ID = the structure's VUID. |
| Mass / cost | `SyncMesh` 0x181E7E67A | `armourVolume` (+0x228), `weldLength` (+0x220) and `cutCount` (+0x224) are **doubled**; `Build` 0x181E7D0B0 then calls `SetMass(armourVolume × armourDensity)` and `SetCost`. |
| Centre of mass | `CalculateCenterOfMass_LocalSpace` 0x181E7F720 | Uses `GetMirrorMatrix` to include the mirrored centroid. |
| Transform changes | `OnTransformChanged` 0x181E7C9E0 | Tests Mirrored (a move changes the mirror half, so the mesh is refreshed). |
| Rebuild trigger | `Build` 0x181E7D20B | `meshRefresh` (+0x20F) is set when `Mirrored != (mirroredHighDetail != null)`. |
| Ammo mod | `PlateMap.cs` | Reads `ps.Mirrored` and builds a second plate from `GetMirrorMatrix`. |

### 1.4 Saving

Saved as **one** `PlateStructureMeshBlueprint` (the edited half only) plus the object flag. `VehicleObjectBlueprint.Flags`
carries `VehicleObjectSerializedFlags.Mirrored` (4). `StructureBlueprint.ArmourVolume` (+0x34) is the single-half
`solidVolume` (Build copies `mesh.solidVolume` → blueprint +0x34); the component's doubled `armourVolume` is not saved. Load
restores the flag in `ApplyBaseObjectState`, and `SyncMesh` regenerates the mirror half. A split design (two structures,
flag clear, linked by `MirrorVUID` in `TransformBlueprint`) is plain vanilla data.

---

## 2. Camouflage / paint projection

### 2.1 Mesh UVs (UV0)

- `TessellationBuffer.Tessellate` → `UVUnwrapping.UnwrapMesh` 0x181E68180: per face, `Projection.PlanarProject`
  0x181E5F540 of the face's own structure-local vertex positions onto its plane (axis from `ProjectionAxis`
  X/XNegative/Y/YNegative/Z/ZNegative), scaled by `UVSettings.Scale`; thickness strips get their own strip UVs.
- So UV0 is a per-mesh planar unwrap in structure-local metres.

### 2.2 Shader (VehicleLit5, from the compiled DXBC)

The VehicleLit5 HDRP ShaderGraph has `_PaintCoordMatrix` in its UnityPerMaterial buffer. The GBuffer pass:

- **Vertex shader** (`v_00095B6A.txt`): `o7.xyz = cb2[11..14] · POSITION(object space) − (0, 1, 1)`. cb2[11..14] is the
  per-material 4×4 matrix (UnityPerMaterial), applied to the **object-space** position; no UV input is involved.
- **Pixel shader** (`v_0010C3AA.txt`): the paint texture `t7` is sampled at `o7.xz × acos(o7.y / |o7|) × 0.22` and
  tinted with cb2[9] (tint) and cb2[8].x (saturation). This is an azimuthal projection around the paint-space y axis, not
  triplanar and not UV-based.
- UV0 (`TEXCOORD0`, passed through as `o2`) is used for the base-colour, ARM, normal and grime-mask textures
  (t3/t4/t5/t6), i.e. the steel surface, not the camo.

### 2.3 The paint matrix

`VehicleDesigner.PaintJobs.VehicleMaterialPainter.PaintRegisteredMaterial` 0x181E2C280 (the per-transform path
`PaintJobLoader.PaintExecute` 0x181E26930 / 0x181E26EF0 does the same via `GetParentSpacePaintCoordinates`):

- Skipped for materials with `VehicleMaterialFlags.CustomShader` (0x10). `VehicleMaterial`: Material 0x10, Flags 0x18,
  PaintSlot 0x1C, associatedTransform 0x28.
- anchor = the transform itself if Dynamic, else its first Dynamic parent (`GetFirstParent(0x4000)`), else the place
  target.
- `M = Scale(paint.Scale) · anchor.worldToLocal · TRS(vt.position, vt.rotation, s)`, where
  **`s = vt.scale × (Flipped (0x800) ? (−1,1,1) : (1,1,1))`** (0x181E2C536: `test [VehicleObject+0x6C],800h` → x factor
  −1.0f at 0x183FB3C70).
- Set with `IVehicleMaterialPainter.SetPaintCoordMatrix` (PainterSettings 0x181FC2FA0).

Each structure has its own exterior material (+0x1C8) and so its own matrix. Both halves of a Mirrored structure share
it.

### 2.4 Why the mirrored half looks wrong

- **Without Flipped, a Mirrored structure is shaded correctly.** The generated half is in the structure's object space, so
  `M · v` gives its true anchor-space position. The camo continues across the centre line exactly like on a full-width
  hull.
- **With Flipped, it breaks.** `VehicleObject.InitiateBehaviour` 0x181FD6410 sets AutoFlip (0x1000) on every object created
  with `LoadDefaults` (new parts). `ExecuteAutoFlip` 0x181FD6FF0 (on init and on every transform change,
  `ProcessTransformChange`) sets **Flipped when the object's origin has x < 0 in its dynamic parent**. Flipped is meant for
  `VehicleObjectModel` parts (`GetModelScale` / `set_ModelScale` negate the model's x), and the paint matrix compensates
  for that. `PlateStructure` never reads Flipped (no reference in any PlateStructure method) and its mesh is not flipped,
  so the paint matrix reflects the camo about the plate's local x axis through its origin:
  - the half near the origin shows locally mirrored camo with a seam to the hull;
  - the generated mirror half (on the other side of the vehicle) samples camo from a point reflected through the plate
    origin, i.e. a completely unrelated area. This matches "the mirrored half's projection is wrong".
  - A non-mirrored add-on plate with its origin on the left side has the same bug; on the right side it is fine. Hull and
    turret structures sit at x = 0 and are never flipped.
- Secondary, cosmetic: UV0 is copied verbatim, so the steel texture, normal map and grime masks on the generated half are
  a mirror image of the original half (winding swapped, tangents recalculated). This is not the camo.
- **[verify] in game** (cheap):
  1. Place one non-mirrored add-on plate with its origin left of centre and one right of centre. Is the camo wrong only on
     the left one?
  2. Select a broken Mirrored plate and turn its **Auto flip** toggle off in the object editor
     (`VehicleObjectEditor.OnAutoFlipToggled` 0x181F933xx; add-on plates have FlippingDisabled clear, so it should be
     offered). If the camo becomes right, the cause is confirmed. If the toggle is not offered, clear the flags with the
     mod's debug tools instead.
  3. Compare a Mirrored plate placed by clicking on the right vs. the left side.

### 2.5 Would two objects fix it?

- Camo: **no, not alone.** The copy on the negative-x side would get AutoFlip (copied in the blueprint, serialized flag 2)
  and then Flipped, and show the same reflected camo.
- The real fix is independent of splitting: **for plate structures, clear AutoFlip (0x1000) and Flipped (0x800)**:
  - in a postfix on `PlateStructure.Initiate` 0x181E7B440 (after vanilla, so it also covers loaded designs that saved
    AutoFlip/Flipped);
  - again in the existing `PlateStructure.Build` postfix (cheap; covers `FlipObject` ops and re-placement, because
    `ExecuteAutoFlip` only acts while AutoFlip is set);
  - then call `VehicleObjectMarking.RequestRebuild` 0x181FD9B90 or let the next repaint pick it up. The painter re-runs on
    `OnVehicleTransformChange` / material registration **[verify]** that the matrix refreshes; if not, call
    `VehicleMaterialPainter.Process(material, transform)` 0x181E2C070 for the exterior material.
  - The geometry is unaffected (Flipped is ignored by PlateStructure). The saved file only loses the flags, which vanilla
    re-adds harmlessly. Optional config toggle, default on.
- The UV0 detail mirroring is fixed by a split, because the copy's UVs are unwrapped from its own (reflected) geometry.
  Without a split it could be fixed by rewriting the second half's UV0 in a `SyncMesh` postfix (vertices
  `[n/2, n)` of mirroredHighDetail/LowDetail). That is low priority.

---

## 3. Symmetric editing: one Mirrored mesh vs. two linked objects

- **Vertex/face edits are symmetric only inside one mesh.** `MeshGeometryEditOp.Initiate` uses
  `MeshTransformation.CreateTransformDataMirrored`; thickness, hole and selection operations use
  `ElementSelection.AppendMirrors` → `GetVertexXMirrors` / `TryGetVertexXMirror` (KD tree, `MirrorMaxDistance`). Pairs are
  vertices at (x,y,z) and (−x,y,z) **in the structure's local space**, inside the same `EditMesh`. No plate-editing code
  reads `VehicleTransform.Mirror`, `mirrorVUID` (+0x98) or `TryGetBehaviourInMirror` (binary scan of
  PlateStructure/PlateMesh/MeshEditing/MeshGeneration).
- For a **Mirrored add-on**, the user edits only the real half; the other half is regenerated by SyncMesh, so it is always
  symmetric (across the turret/hull plane, not the plate's local plane).
- For **two objects linked by `mirrorVUID`**: whole-object moves, rotations and deletes are mirrored
  (`TransformOperation.GenerateMirrorMap` 0x181FBBEB0 uses `VehicleTransform.Mirror` 0x181FE16B0; delete/duplicate handle
  mirrors in `Duplicate.Execute` 0x181FEF540 via `get_IsMirrored`/`SetMirrors`). **Vertex edits on one are not applied to
  the other.**
- Conclusion: after a split, keeping vertex symmetry needs mod code (§4.4).

---

## 4. Producing two copies

### 4.1 (a) Spawn a twin at placement time, like other parts — not recommended

- The decision is the `MirrorWithDuplicate` bit, cleared by `PlateStructure.Initiate` at 0x181E7BA58. A postfix could set
  `vt.options |= 0x10` for `Applique` structures, and vanilla would then spawn an `Instance` duplicate and link it.
- Problems:
  1. `ApplyFreePlaceOperation` still sets Mirrored on the target (and the duplicate copies it), so both would draw an
     internal mirror half. A per-frame postfix on ApplyFreePlaceOperation would have to clear it on `target` (+0x10) and
     `mirror` (+0x18).
  2. **The twin's geometry is wrong.** Twins get a mirrored rotation and position but the same, unreflected mesh. Model
     parts fix that with Flipped (model x-scale −1); PlateStructure ignores Flipped. An asymmetric plate would come out as
     a rotated copy, not a mirror image. The twin's mesh would have to be reflected and kept reflected during the drag.
  3. `DuplicateOptions.Instance` may share the mesh object (`VehicleMeshObject.userCount` +0x1C exists;
     `PlateStructure.Initiate` looks the mesh up by `BodyMeshVUID` in `IVehicleMeshRegister.TryGet` when not
     LoadDefaults). **[verify]** If it is shared, a reflected twin is impossible without breaking the share.
  4. It happens inside a live, per-frame placement operation with Revert/Cancel paths (`DestroyAndEnd`,
     `ApplyDuplicateMirrorState` revert); hard to get right.

### 4.2 (b) Explicit "Split mirror" action — recommended

A button (label only) in the plate-structure editor for a selected structure with Mirrored set (and `Applique` set, unless
the config allows all). Add it with a postfix on `PlateStructureEditor.OnGUI` 0x181E8F5B0 (the ammo mod already prefixes
it; postfixes coexist). All steps share one `groupID = IVehicleOperationCreator.GetNewGroupID()`, so one Ctrl+Z undoes the
whole split. The op creator is the editor (`VehicleEditorModule.editor` +0x28 cast to `IVehicleOperationCreator`).

1. **Copy.** `ops.Duplicate([original soft ref], DuplicateOptions.Copy (1), groupID)` → `Duplicate.get_Duplicates`
   0x181FEF3F0 gives the copy (undoable; Revert = `ObjectTreeDestroy`). Get the soft reference with
   `VehicleObject.GetReference` 0x181FD78C0.
   - **[verify] that the copy owns a separate `PlateStructureMesh`**: compare `meshReference.Mesh` / `BodyMeshVUID` (or
     `userCount` > 1). If it is shared, give the copy a new mesh the way `LoadPrefabPlateStructure` 0x181E8A7A0 does:
     `vehicle.Meshes.New<PlateStructureMesh>()` (IVehicleGateway.Meshes → IVehicleMeshRegister),
     `mesh.LoadBlueprint(bp)` 0x181E829D0, `blueprint.BodyMeshVUID = mesh.id`, `blueprint.ArmourVolume = mesh.solidVolume`,
     `meshReference.set_Mesh(mesh)`.
2. **Place the copy as the mirror twin**, the same way `PlacementInfo.ApplyMirror` does: position through the mirror plane
   of the anchor used by `GetMirrorMatrix`, rotation `(x,y,z,w) → (−x,y,z,−w)`, same scale. Parent: the original's
   parent's `Mirror` if it has one (`VehicleTransform.get_Mirror`), else the same parent; use
   `ops.SetParent(parent, [copy], groupID)` so it is undoable.
   - **This matters for ERA decorations** (ModuleOverhaul `Era.IsDecoration` uses the parent link): a split decoration
     must hang under the mirrored tile.
3. **Reflect the copy's mesh in its own local space.** With the mirrored transform, the exact mirror of world point
   `R·v + p` is `R'·(Mx·v) + p'`, where `Mx = diag(−1,1,1)`. So:
   - take `bp = copyMesh.ToMeshBlueprint(false)` 0x181E82890;
   - negate every x in `MeshBlueprint.vertexPositions` (+0x10, stride 3);
   - reverse each `SerializedFace.vertices` loop, and permute `thicknesses`, `thickenModes` and `thickenEdgeIndicies`
     to match (they are per face corner/edge; **[verify]** the edge-index convention);
   - `copyMesh.LoadBlueprint(bp)`, then `RaiseRebuildFlags` 0x181E82870 / `PlateStructure.RequestMeshRefresh`.
   - Alternatively reverse winding on the live `EditMesh` with `TopoOperations.InvertWindingOrder` 0x181E668F0 per face
     after moving the vertices.
   - Rivets (`RivetMap` +0x40) are stored against faces/edges **[verify]** that they survive the winding change; else drop
     generated rivets on the copy and regenerate.
   - Wrap this step and steps 4–5 in one `ops.CreateOp(name, VehicleOperationCallbacks{Execute, Revert, …}, flags,
     groupID, mode)`. Execute: load the reflected blueprint, write the flags, link. Revert: load the saved unreflected
     blueprint, restore the flags, `ClearMirrors`. The callbacks are Il2Cpp delegates; managed lambdas convert (see
     research-freeform-fuel §2).
4. **Clear Mirrored** (0x20) on both the original and the copy (the copy inherits it through the blueprint). Write
   `flags &= ~0x20` and call `VehicleObjectMarking.RequestRebuild` 0x181FD9B90; `Build` sees the mismatch with
   `mirroredHighDetail` and runs SyncMesh, which destroys the mirrored meshes and un-doubles volume, weld length and cut
   count. Also clear AutoFlip/Flipped (§2.5).
5. **Link** with `VehicleTransform.SetMirrors(original, copy)` 0x181FE59E0 (writes `mirrorVUID` both ways;
   `ClearMirrors` 0x181FE58F0 to undo). This gives symmetric move, rotate and delete for free, and it is saved in vanilla
   `TransformBlueprint.MirrorVUID`.

Result: two ordinary add-on structures. Mass, cost and armour volume are the same as before (the Mirrored one counted
double). The damage model gets two objects with their own VUIDs; that is better for the ERA logic too.

### 4.3 Automatic variant

The same routine can run automatically (config: "Split mirrored plates: Off / Add-on plates / All"). Hook: when the user
finishes a symmetric placement of a plate structure, i.e. a postfix on `PlaceOperation.AttachAndEnd` 0x181FBF010 (once per
placement, not per frame). If the placed target is a PlateStructure with Mirrored set, run the split in the same op group as
the placement (`groupID` from the op). **[verify]** that AttachAndEnd runs before the op group closes. Otherwise queue the
split for the next frame in its own group; it then takes two undos. Converting existing designs: a one-off "Split all
mirrored plates" button, never on load.

### 4.4 Keeping vertex edits symmetric (optional)

The pair stays linked by mirrorVUID. After any mesh edit on one structure of a split pair, push a reflected copy to the
other:
- **Hook:** postfix on `PlateStructure.OnAssignedMeshModified` 0x181E7D0A0 (event handler, main thread, once per
  rebuild), or on `Build`. Only act on the structure that is selected in the plate editor, so the twin's own rebuild does
  not bounce back. Guard with a re-entrancy flag. Mark pairs that should stay synced with a mod-side set of VUID pairs; only
  pairs the mod split itself qualify.
- **Undo:** do not create separate ops for the sync. Undoing an edit rebuilds the edited mesh, which triggers the sync
  again, so the twin follows. Redo works the same way.
- Without the mod the pair is just two linked structures; edits stop being mirrored but nothing breaks.

### 4.5 (c) At load or battle time — not recommended

- Creating a new vehicle object in battle has to happen before `Vehicle.Build` / `BuildDamageModel` and outside the
  designer's operation system. It needs the object loader, entity IDs and a mesh registration, and the designer would
  still show the bug.
- The camo problem does not need a new object (§2.5), and the UV0 detail can be fixed by rewriting UVs in a SyncMesh
  postfix. So (c) has no advantage.

### 4.6 Risks for (b)

| Risk | Notes |
|---|---|
| Undo/redo | Everything in one groupID: Duplicate, SetParent, CreateOp (mesh + flags + link). Test Ctrl+Z / Ctrl+Y across a split, and a split followed by edits. |
| Save/load without the mod | Safe: two vanilla add-on structures, MirrorVUID link, no custom data. Vanilla may set AutoFlip again on a new placement; harmless. |
| Copy/paste and Ctrl+D | Duplicating one of a split pair with symmetry on goes through `ApplyFreePlaceOperation` and comes out as a new **Mirrored** structure (vanilla behaviour). The auto mode would split it again; manual mode leaves it. **[verify]** whether copy/paste keeps the MirrorVUID link between pasted pairs (`Duplicate.Execute` re-links mirrors through `referenceMapping`). |
| Symmetric editing | Moves/rotations/deletes stay symmetric (mirrorVUID). Vertex edits do not, unless §4.4 is built. Tell the user in the button label, e.g. "Split mirror". |
| Mesh sharing | **[verify]** the copy's mesh is separate before reflecting it; reflecting a shared mesh would also reflect the original. |
| Mirror plane | Use the same anchor as `GetMirrorMatrix` (first Dynamic place target, else the root). For a plate on a turret, the plane is the turret's x = 0. |
| Parenting | The copy must go under the parent's mirror (ERA tiles, mantlets), else it follows the wrong part. |
| Ammo mod PlateMap / PenSim | `FindObjectsOfType<PlateStructure>()` finds both structures. With Mirrored cleared, each is mapped once, so nothing is doubled or lost. The battle cache is built from live objects, so the split must happen in the designer, not during battle. |
| ModuleOverhaul ERA | Each half becomes its own decoration with its own VUID, so one tile no longer hides the other side's half. This is an improvement. |
| Generated meshes | Only freeform add-ons. Never split a generated (`GenerationBlueprint` set) or hull/turret structure; they are not Mirrored anyway. |
| Camo | Splitting alone does not fix it; ship the AutoFlip/Flipped clear (§2.5) with it. |

---

## 5. Hooks: safe and unsafe

**Safe (main thread, called per build/edit/placement, not per triangle):**

| Method | VA | Use |
|---|---|---|
| `PlateStructure.Initiate` | 0x181E7B440 | Postfix: clear AutoFlip/Flipped; (option a only) re-enable MirrorWithDuplicate |
| `PlateStructure.Build` | 0x181E7D0B0 | Already prefixed/postfixed by both mods; re-clear Flipped |
| `PlateStructure.OnAssignedMeshModified` | 0x181E7D0A0 | Mirror sync trigger (§4.4) |
| `PlateStructure.SyncMesh` | 0x181E7E190 | Postfix only if rewriting UV0 of the mirrored half |
| `PlateStructure.BuildDamageModelColliders` | 0x181E7EB10 | Already prefixed by ModuleOverhaul Era |
| `PlateStructureEditor.OnGUI` | 0x181E8F5B0 | "Split mirror" button (ammo mod has a prefix) |
| `PlaceOperation.AttachAndEnd` | 0x181FBF010 | Auto split after a symmetric placement |
| `VehicleMaterialPainter.PaintRegisteredMaterial` | 0x181E2C280 | Fallback only: prefix that ignores Flipped for plate materials. Prefer the flag clear. |

**Call, don't patch:** `GetMirrorMatrix` 0x181E7DA70, `VehicleTransform.SetMirrors` 0x181FE59E0 / `ClearMirrors`
0x181FE58F0 / `get_Mirror` 0x181FE16B0, `VehicleObjectMarking.RequestRebuild` 0x181FD9B90, `PlateStructureMesh.LoadBlueprint`
0x181E829D0 / `ToMeshBlueprint` 0x181E82890 / `RaiseRebuildFlags` 0x181E82870, `PlateStructureDesigner.NewStructure`
0x181E8AC00, `LoadPrefabPlateStructure` 0x181E8A7A0 (as a recipe), `TopoOperations.InvertWindingOrder` 0x181E668F0.

**Never patch:**
- tiny leaves: `PlateStructure.get_Mirrored` 0x181E7B340 (5 instructions), `VehicleObjectMarking.SetMirrored` 0x181FD9B40,
  `SetFlipped` 0x181FD9A90, `SetAutoFlipEnabled` 0x181FD9CA0, `VehicleComponent.get_Flipped`, `VehicleObjectQuery.IsFlipped`,
  `VehicleObjectSerialization.GetSerializedFlags` 0x181FECA10, `PlacementInfo.ApplyMirror` 0x181F79D50,
  `VehicleTransform.get_IsMirrored`, `PainterSettings.SetPaintCoordMatrix` 0x181FC2FA0;
- shared static mesh helpers: `MeshMirroring.MirrorMeshAdditive` 0x181D46290 / 0x181D46940, `MirrorSubMeshes` 0x181D47310,
  `UVUnwrapping.UnwrapMesh` 0x181E68180, `Projection.PlanarProject`, `TessellatedMesh.ToUnityMesh` 0x181E666C0 / `Combine`;
- `PlateStructureMesh.ExecuteRebuild` 0x181E812C0 (big, possibly off the main thread **[verify]**);
- per-frame placement code: `PlaceOperation.Update` / `ApplyFreePlaceOperation` 0x181FBF8C0 (patch only if option (a) is
  ever pursued, and keep it trivial);
- all damage-model and penetration code (`MeshBVH`, `Maths.IntersectsTriangle` 0x181CD4370,
  `PenetrationSimulation`/job code).

## 6. Open checks [verify]

1. Camo cause: the Auto-flip toggle test (§2.4). This decides whether a split is needed for the camo at all.
2. Whether `Duplicate(Copy)` gives the copy its own `PlateStructureMesh` (compare BodyMeshVUID / userCount).
3. `SerializedFace` thickness/edge arrays under winding reversal, and the rivet map.
4. That the paint matrix refreshes after clearing Flipped without a forced `Process` call.
5. That copy/paste of a split pair keeps the MirrorVUID link.
