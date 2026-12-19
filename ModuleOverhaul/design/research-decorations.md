# Research: destroyable decorations

Goal: decoration parts (stowage, headlights, tools, exhausts, jerry cans, antennas, …) look destroyed when a shell
or a burst hits them. Read-only research (2026-12-17) from part JSONs, the interop/API dump and disassembly of
GameAssembly.dll. Items marked **[verify in battle]** have not been seen at runtime yet.

## 0. Summary

| Question | Verdict |
|---|---|
| Do non-durable decorations take part in hit tests? | **No.** No damage-model collider and no PhysX collider. Shells and bursts pass straight through them. |
| What does `"damageable": false` do? | **Nothing.** The game never reads that key. `durableMaterialID` decides whether a model is in the damage model. |
| How to detect hits | **Feasible and cheap.** Test the mod's own shell segment against each decoration's box, then optionally against its mesh. Test bursts with a sphere against the box. |
| Swap, hide or detach a decoration | **Feasible.** Battle merges static decoration renderers into atlased combined meshes. Opt decorations out of the merge before it runs, or un-bake the merged group on the first hit. Then the part is an ordinary MeshRenderer. |
| Map a hit to the part | **Feasible.** Use the part GUID and the VUID. Build a per-vehicle list of decoration parts at spawn. A hit position is then a lookup in that list. |

## 1. Which parts are decorations, and what "damageable" means

- `VehicleModelDefinition` (component type `"model"`) fields are `associatedComponentFileID`, `meshGuid`,
  `materialGuids`, `scaling`, `flipping`, `selectable`, `placementSurface`, `durableMaterialID`, `mass` and
  `centerOfMass`. `VehicleModelDefinition.Load` reads 4 booleans: scaling, flipping, selectable and
  placementSurface. **`damageable` is not read.** It is a leftover key in the older v0.2 part files (137 files have it).
- `VehicleModelFactory.Load` sets `VehicleObjectModel.generateDamageColliders` (+0xE2) = `durableMaterialID` is
  non-empty. It also builds `damageColliderParameters` (+0xE4: RhaFactor, Density, SpallFactor, Priority 0x40) from
  that material in the tech frame.
- `VehicleObjectModel.BuildDamageModelColliders` adds the model's mesh to the damage model
  (`IVehicleComponentDamageModelBuilder.AddMesh(vuid, localToWorld, entityID, verts, tris, params)`) **only if
  generateDamageColliders is set**.
- 54 part files have `durableMaterialID`:
  - `armour`: mantlets and shields.
  - `sheetMetal`: fenders, track panels, applique and bullet plates.
  - `sand`: sandbags 1–3.

  These parts already stop shells. Their hits show up as damage-model hits with their VUID.
- Model parts without `durableMaterialID` are invisible to the damage model, whether or not they have
  `"damageable": false`. Examples: boltOnBoxStowage, germanHeadlight, usJerryCan, shovelAndAxe, the exhausts and
  mufflers, the antennas, woodenCrate, log, tarp, bedRolls, netBustleRack…
  - The same list also has functional parts whose model is cosmetic: cannon, radio, laying drive, suspension,
    hatches, vents, MG ports. Their real damage comes from their own module colliders.
  - **Decoration set:** parts whose only component is `"model"` with no `durableMaterialID`. Use the tags
    (`stowage`, `decoration`, `crewEquipment`, …) as a check. Exclude parts with any other component type.
- **PhysX:** `VehicleObjectModel` has no `UnityEngine.Collider`. Its `interactionCollider` / `placeSurfaceCollider`
  (+0x160/+0x168) are the game's own `VehicleMeshCollider` (BVH, non-PhysX, `ColliderType.Selection` /
  `PlacementSurface`), used for designer picking. The `PhysicsScene.Raycast` in `ProjectileInstance.Update` (terrain,
  props, vehicle physics boxes) can therefore never hit a decoration either.

## 2. Detecting hits (Q1)

### 2.1 Shell segments: hook these, don't add new ones

- `ProjectileInstance.Update` → one static `DamageModel.Raycast(&origin = old pos, &dir, maxDist = |new−old|, hit*)`
  per shell per tick, then `PhysicsScene.Raycast`. This holds for every projectile, including vanilla HE shrapnel
  fragments (`ShrapnelProjectileFunction` spawns real projectiles), the mod's APHE/HEAT fragments and MG bullets.
- AmmoOverhaul already detours both (`ShellVolume.UpdateHook` / `RaycastHook`; the first raycast of each update is
  the shell's own). The returned `hit.Distance` (when result != 0) truncates the segment at the armour. A decoration
  is hit if the segment `[origin, origin + dir·min(maxDist, hitDist)]` crosses it. Bounces and penetrations start a
  new segment next tick, so they are covered too.
- **Recommendation:** don't put a second native detour on the same two functions from ModuleOverhaul. Two
  INativeDetours on one target can chain, but it is fragile and the order is undefined. Instead:
  - add a small public event to AmmoOverhaul, `ShellSegment(Vector3 a, Vector3 b, float calibreMm, int projectileId)`,
    raised from `UpdateHook`/`RaycastHook`;
  - ModuleOverhaul subscribes through reflection (soft dependency, like `ShellEffects.EventRaised`).
  - Fallback when AmmoOverhaul is absent: ModuleOverhaul installs its own detour on `ProjectileInstance.Update` only.
    Read the slot's `position` before and after the original, which gives the segment without touching
    `DamageModel.Raycast`.
- Position and velocity of a slot: `ProjectileInstance` fields `position`, `velocity`, `def`, `ID` (offsets via
  `NativeFieldInfoPtr_*`, as `ProjectileKill.SlotOffset` does).

### 2.2 Bursts

- Vanilla HE: `ExplosiveProjectileFunction.Detonate(ref ProjectileInstance, point, normal)`. It calls
  `DamageModel.SphereCast` (bounds overlap) and then `ProjectileFunction.NewEffect` with an Explosion type.
  `explosivePower` is on the function; damage = min(P, P/d²).
- Mod APHE/HE/HEAT bursts go through `ApheDetonation.ApplyBlast(point, power, overpressure, radius, …)` and also
  raise NewEffect.
- **Single observation point:** AmmoOverhaul's `ShellEffects.EventRaised` (public, main thread) with
  `ShellEvent.Burst`, `Position` and `CalibreMm`. It covers vanilla and mod bursts. It does **not** carry the blast
  radius or power. Add `Radius`/`Power` to `ShellEventInfo` in AmmoOverhaul:
  - mod bursts already know the radius (cap 3·cbrt(filler kg));
  - vanilla can use radius = sqrt(P / threshold).
- Without AmmoOverhaul: `ProjectileFunction.NewEffect` native detour (info layout: Type byte @0, Position @4, Normal
  @0x10, Velocity @0x1C, Parent @0x28, Calibre @0x30). Use type Explosion and a fixed radius per calibre.
- Burst test: sphere(point, r) against each decoration's world box. The closest point on the oriented box gives the
  distance; scale the damage effect by distance.
  - Decorations shielded by the hull can be ignored. They are all outside the armour by definition.
  - An interior APHE burst should not wreck exterior stowage. Apply only bursts outside the armour, or check one
    `DamageModel.Raycast` from the burst to the decoration centre (it hits armour = shielded).

### 2.3 Cheapest test

Per vehicle (built once at spawn, see §4) keep an array of decoration records:

- world transform (the renderer's Transform; it follows the turret because it is parented under the compartment);
- local bounds (`VehicleRendererGroup.LocalBounds`);
- state.

Per segment:

1. Coarse cull with the vehicle's world bounds. One AABB test per vehicle; most segments end there.
2. Segment vs each decoration's OBB: transform the segment into the model's local space (`InverseTransformPoint`),
   then slab test against LocalBounds. Pad the box by the shell radius. About 20–150 decorations per tank, a few ns
   each.
3. Optional exact test: ray vs the part's mesh triangles. The meshes are CPU-readable, because the game's atlaser
   reads their UVs and `CombineMeshes` needs readable meshes. Do this only for boxy-but-sparse parts (antennas,
   tow cables, net racks), where the OBB is mostly air. Use the LOD0 `SharedMesh` or `IVehicleModel.CollisionMesh` /
   `InteractionMesh`.

**[verify in battle]** whether the designer selection colliders (`Vehicle.colliders` = `VehicleColliderRegister`,
`IVehicleColliderCollection.Raycast(origin, dir, out PartCastHit, maxDist, layerMask, ColliderType.Selection,
options)`) still exist on battle vehicles. If they do, that raycast returns `PartCastHit.Collider.Owner` (the
VehicleComponent) directly and replaces steps 2–3. It is a BVH query and still cheap.
- Log `Vehicle.Colliders` count and one raycast at spawn to decide.
- It is not needed for feasibility: the OBB path works regardless.

Do not hook `DamageModel.SphereCast` / `VehicleColliderRegister.Raycast`. Do not hook any of the tiny leaves listed in §5.

## 3. Changing a decoration in battle (Q2)

### 3.1 How decorations are rendered in battle

- Each model component owns a `VehicleRendererGroup` (MonoBehaviour, = `IVehicleModel`; `VehicleObjectModel.model`
  @0x138; also `VehicleComponent.models` list). It holds per-LOD `VehicleMeshRenderer`s (`lods` @0x30, `shadow` @0x38).
  Each of these wraps a real `MeshRenderer` + `MeshFilter` on its own GameObject (`VehicleRenderer.renderer` @0x38,
  `ID` = VUID @0x10, `Flags` @0x17, `HideFlags` @0x18, `shadowCastingMode` @0x1C, `forceVisible` @0x20).
- **Battle merges them.** `RendererMergerAssemblyStage.Execute` (a VehicleAssemblyStage from
  `VehicleAssemblyResources.Default.builtInStages`, run when the battle behaviour is assembled):
  - it walks every registered renderer;
  - a candidate is a renderer with `(Flags & Static) && shadowCastingMode != ShadowsOnly`. That check is inlined
    here; `IsValidMergeCandidate` is the same test as a separate tiny function;
  - candidates are grouped by the renderer transform's grandparent, and groups with more than 1 renderer are merged;
  - `VehicleRendererAtlaser` packs their textures into atlases (Colour / ARM / DPM / Normal), remaps UVs and
    `Mesh.CombineMeshes` each group per LOD. The CombineInstances use each renderer's local position, rotation and
    scale. It calls `UploadMeshData(markNoLongerReadable: true)`, so **the combined mesh is not readable**;
  - **each source renderer** gets `HideFlags |= Baked (2)` and `Renderer.enabled = forceVisible`, so it is off;
  - one new atlased renderer per group is parented to the group root (`CreateAtlasRenderers`);
  - combined meshes are cached in `combinedMeshLookup` by (atlas, mesh instances): identical designs share one mesh.
- `ShadowProxyMergerStage` similarly merges shadow-proxy renderers into combined shadow renderers.
- `VehicleObjectModel.staticRenderer` (+0x14D) / `rendererFlags` (+0x184) carry the Static flag.
  `VehicleObjectModel.MarkDynamic()` clears both: it sets staticRenderer = 0 and the model's renderer flags &= ~Static.
  The game uses it for parts that move.
- `VehicleRendererHideFlags`: User 1, Baked 2, Overlay 4, DetailLevel 8 (LOD controller), MarkedForDestroy 16.
  A renderer is enabled only when HideFlags == 0 (or forceVisible).
- **[verify in battle]** that the merger stage is in `builtInStages` for battle vehicles and that decorations end up
  merged. Log `VehicleAssemblyResources.Default.builtInStages` types, and count renderers with HideFlags & Baked
  after spawn. Static analysis says yes for every static decoration whose group has more than 1 renderer.

### 3.2 Consequence

Once merged, hiding or swapping the source renderer does nothing visible: its triangles live in the shared,
unreadable combined mesh. Two workable ways:

**A. Opt decorations out of merging (recommended, simplest).**
- Before the merger stage runs, clear the Static flag on decoration renderers. Two ways:
  - call `VehicleObjectModel.MarkDynamic()` on each decoration model (game method, same effect as a moving part);
  - write `VehicleRenderer.Flags &= ~1` on its LOD renderers.
- Hook point: Harmony prefix on `RendererMergerAssemblyStage.Execute`. It is large (≈3 KB), so it is safe to patch;
  its `renderers` field is the register to walk. **Not** on `IsValidMergeCandidate`: it is tiny and inlined anyway.
- Alternative hook: `Vehicle.EnableBehaviour` prefix.
- Cost: those parts keep their own draw calls (SRP batcher; tens to a couple hundred per tank) and their own shadow
  casters. Add a config toggle, e.g. "only parts within N m of the camera's vehicle", or measure.
- Shadow proxies: also keep decorations out of `ShadowProxyMergerStage` (`ValidShadowProxy`). Otherwise a removed
  part keeps a shadow. Check whether decoration groups even have a shadow proxy (`VehicleRendererGroup.shadow`).

**B. Un-bake on first hit.**
- Keep vanilla merging. On the first decoration hit on a vehicle, find that part's `AtlasUserCombineGroup`:
  - the atlaser is `RendererMergerAssemblyStage.atlaser`, the stage is in `Vehicle.behaviourAssemblyStages`;
  - `combineGroups[].Users[].Renderer` / `.combinedMeshes[].renderer`.
- Disable the combined renderer, then for every user renderer clear `Baked` and set `Renderer.enabled = true`. The
  source MeshFilters still hold the original mesh and the material; RemapMeshes made copies.
- Zero cost until the first hit and correct per vehicle: the combined renderer is per vehicle even when the mesh is
  shared. It is more code and needs care with LOD (one combine group per LOD index) and with the shadow proxy merge.

### 3.3 What can be done to the part once it has its own renderer

- **Delete:** turn off all LOD renderers and the shadow renderer (`VehicleRendererGroup.SetVisible(false)` or
  `VehicleRenderer.SetHideFlag(User, true)` followed by `UpdateVisibility()`). Calling these is fine; **do not
  Harmony-patch them** (SetHideFlag is about 0x16 bytes, UpdateVisibility a few instructions).
  - The LOD controller toggles DetailLevel, not User, so a User hide survives LOD switches.
- **Swap mesh / material:** `VehicleRendererGroup.SetMesh(Mesh)` / `SetMesh(Mesh[] lods)`, `SetMaterial(VehicleMaterial)`.
  - Or set `MeshFilter.sharedMesh` / `MeshRenderer.sharedMaterials` on every LOD renderer directly.
  - Materials must be HDRP/Lit: copy `renderer.sharedMaterial` (`new Material(src)`) and darken `_BaseColor` for
    scorch, raise `_Smoothness` 0, optional `_BaseColorMap` swap.
  - Avoid MaterialPropertyBlocks: `VehicleRenderer.ApplyOverlay` owns `overlayMaterialPropertyBlock` and may
    overwrite it on an overlay change.
  - A "wrecked" mesh can be generated at runtime (vertex jitter, crumple, cut in half) from the readable source mesh.
    Per the asset style guide, keep it boxy.
- **Detach as a physics prop:**
  1. Hide the part.
  2. Spawn a new GameObject at the renderer's world pose with `MeshFilter` (LOD0 mesh), `MeshRenderer` (copied HDRP
     materials, set `renderingLayerMask` like the source so decal layers match) and a `BoxCollider` from LocalBounds.
  3. Add a `Rigidbody` with the part's `mass` (from its definition; default ~5–25 kg), velocity = vehicle point
     velocity + shell impulse, random angular velocity.
  4. Use a layer that collides with terrain but not with the vehicle's own colliders, to avoid knocking the tank.
  5. Destroy after N s or when a cap is exceeded.

  Decals do not follow; that is acceptable.
- **Antennas, cables:** best handled by delete, or by swapping to a short stub mesh.
- **Not affected:** tracks use BRG / instanced renderers (`BRGInstancedRenderer`, `ContinuousTracks.Instanced`), not
  this path, so spare-track parts (`trackBeltSegmentArray`) need a separate look if wanted.

## 4. Mapping a hit to the part (Q3)

At battle spawn (after the vehicle is built; e.g. postfix of `Vehicle.EnableBehaviour`, or the merger-stage prefix
in 3.2 A):

- Walk `Vehicle.objects` (`VehicleObjectRegister`; `IVehicleObjectReader.Items`).
- For each `VehicleObject` with `guid` in the decoration GUID set (built once from the part definitions, §1),
  take its `VehicleObjectModel` component (`Components`). Record:
  - `VehicleObject.guid`, `EntityID`, `VehicleComponent` VUID (`VehicleObjectModel`+0x20, used as `vuid` by
    BuildDamageModelColliders; `VehicleRenderer.ID` holds the same VUID);
  - `model` → `VehicleRendererGroup` (LocalBounds, transform, LOD renderers);
  - definition `mass`.
- Store the records in a per-vehicle array (key: Vehicle pointer; drop it on vehicle release).
- A hit position or segment is then tested against that array (§2.3), and the result is the record directly. No
  reverse lookup from the hit is needed.
- When a hit comes from the game's own collider query instead (§2.3 [verify]), `PartCastHit.Collider.Owner` is the
  VehicleComponent; match by VUID.
- For the durable cosmetic parts (fenders, sandbags, track panels), damage-model hits already carry the damage-model
  ID of their mesh. ModuleOverhaul can treat those the same way if they should also visibly break; reuse the
  VUID ↔ damage-model-id map that the module-health work needs.

## 5. Do-not-patch list and threading

- Tiny leaves (call or replace by field writes, never Harmony): `RendererMergerAssemblyStage.IsValidMergeCandidate`
  (0x28 bytes, also inlined in Execute), `VehicleRenderer.SetHideFlag`, `VehicleRenderer.UpdateVisibility`,
  `VehicleObjectModel.BuildDamageModelColliders` (thin wrapper).
- Native detours only (Harmony cannot marshal them well): `ProjectileInstance.Update`, `DamageModel.Raycast`,
  `ProjectileFunction.NewEffect`. These are already owned by AmmoOverhaul, so use its events (§2).
- Worker threads, never patch: `MeshBVHBuildJob` (VehicleMeshCollider BVH) and any `*Job` struct, the
  `RuntimeAtlasPacker` / atlaser texture work if it runs in jobs, and anything in the ContinuousTracks ECS.
- Shell updates, `NewEffect`, burst application and the assembly stages run on the main thread. Unity object
  changes (hide, spawn props) are safe there. Still, defer prop spawning to the end of the frame (a queue drained in
  a MonoBehaviour Update) so no GameObjects are created inside the projectile loop.

## 6. Runtime checks before building

1. Log the `builtInStages` types and the per-vehicle count of renderers with `HideFlags & Baked` after spawn
   (merge confirmation).
2. Log `Vehicle.Colliders` count / one `Raycast` with `ColliderType.Selection` in battle (game selection colliders
   present?).
3. Check `mesh.isReadable` on a decoration's LOD0 `SharedMesh` in battle (expected true). Check whether
   `Vehicle.UnloadBakedAssets` drops anything needed.
4. Measure the draw-call cost of option A on a decoration-heavy tank.
