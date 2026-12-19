# Research: road wheels, suspension and track belt (damage visuals, detach, break-apart, reattach)

Read-only research. Game: Sprocket, Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788, HDRP.
Sources: interop API dump (`scratchpad\api\*.txt`), field offsets from the `disasm FIELDS` mode, method bodies from the `disasm` tool. VAs are image VAs (base 0x180000000).
Scratch dumps: `%USERPROFILE%\AppData\Local\Temp\claude\s\566820161869\scratchpad\wt\` (tb.txt, pj.txt, wm.txt, ir.txt, f2.txt = formatted field offsets).

## Verdicts

| # | Question | Verdict |
|---|---|---|
| 1 | Swap a road wheel to a damaged model in battle | **Feasible, easy.** There is one baked renderer set per axle (`WheelArray`), not GPU instancing. Swap `MeshFilter.sharedMesh` and the material on that axle's baked renderers. Never edit the shared baked Mesh itself. |
| 2 | Detach a road wheel as a physics prop | **Feasible as a visual: hide plus clone.** Do not reparent or destroy the real axle Transform, because `TrackBehaviour` writes it every frame. A real physical effect has to be faked by editing NativeArray data on the main thread: spring stiffness for sag, wheel radius in the belt sim for the belt path. Medium risk. |
| 3 | How the belt depends on wheels; what a missing wheel does | The belt is a 2D XPBD chain sim in track space. Each fixed step it collides with circles at the wheel positions (positions are copied from the suspension solve, radii are fixed at build). A wheel that is only hidden changes nothing. To make the belt "lose" a wheel, shrink its `wheelRadii` entry. Ground contact and load come from raycasts per suspension spring, not from wheel colliders. |
| 4 | Blow the track apart into debris | **Partly feasible in vanilla, fully feasible with our own props.** The sim supports a per-segment `Broken` flag, so several breaks might work (untested). But the chain lives in track-local space and is dragged with the hull, so it can never be left behind on the ground. For a real thrown or shattered track: hide the instanced belt renderer and spawn our own segment GameObjects with Rigidbodies. |
| + | Reattach on repair: does the wheel spawn inside the ground? | **No physics intersection from the wheel transform.** Every frame the wheel is placed kinematically at the end of its suspension arm, and the arm angle comes from ground raycasts, clamped to min/max. The only risks are our own collider and stiffness changes. A safe procedure is given below. |

---

## 1. How wheels are built and rendered

Hierarchy (Sprocket.Vehicles.Tracks, assembly Sprocket.Vehicles.ContinuousTracks):
`TrackAssembly` → `WheelMountArray` (rollers 0x100, suspensions 0x108) / fixed `WheelMount`s (0x110–0x128) → `WheelMount` (`axles` IWheelMountAxle[] 0xF8, `suspension` 0xF0) → `Axle` (`rod` IAxleRod 0xD0, `wheelArray` IWheelArray 0xD8) → `WheelArray`.

- **`WheelArray`** (VehicleComponent) holds all wheels on one axle (single, double, interleaved):
  - `wheels` IVehicleModel[] 0xD0 (per-wheel source models), `radius` 0xF0, `width` 0xF4, `wheelLayer` 0xF8
  - `wheelLODs` Mesh[] 0x100, `wheelShadowProxy` 0x108, `wheelMaterialInstance` VehicleMaterial 0x120
  - `combinedWheelMesh` 0x128, `sharedResources` 0x140
  - **`bakedModels` VehicleMeshRenderer[] 0x148** (one per LOD), `bakedShadowProxyRenderer` 0x150, `bakedLODs` Mesh[] 0x158, `bakedShadowProxy` 0x160
  - `meshCollider` 0x168, `meshColliderMesh` 0x170
  - `interactionColliders` 0x190
- `WheelArray.CombineArray` (VA 0x182079530) merges the wheels of the array with `Mesh.CombineMeshes` into one mesh per LOD. It registers the result in `TrackSharedResources.combinedWheelMeshes` (AddUser 0x182063BD0), keyed by `CombinedWheelMesh` (source LODs + WheelInstance {DistanceAlongAxle, Width, Diameter}). Then it parents baked `VehicleMeshRenderer`s under the axle, calls `ApplyOverlay` and `ApplyMaterial`, and `InitBakedRenderer` (0x18207AC50) sets them up.
  - **The baked meshes are shared, ref-counted, between every axle with the same wheel geometry.** Never modify those Mesh objects. Assign a different Mesh to a single renderer's MeshFilter.
- `VehicleMeshRenderer` (VehicleFramework) has `renderer` MeshRenderer and `filter` MeshFilter. Its base `VehicleRenderer` carries `lodMask`, `requestedLOD`, `HideFlags`, `forceVisible`, `material`/`materials`, and overlay state. The vehicle LOD system toggles renderers, so to hide one use `Renderer.forceRenderingOff = true` (independent of `enabled`). Do not toggle `enabled`.
- `VehicleMaterial.Material` (UnityEngine.Material, HDRP/Lit vehicle shader) is the real material. To make a damaged variant, `new Material(src)` and tint/swap textures (`VehicleMaterial.TryGetMaterialTextures` / `NewVehicleMaterial` exist). Or use a MaterialPropertyBlock on that renderer.
- **Wheel motion is kinematic.** The axle Transforms are in `TrackBehaviour.wheelTransforms` (0x40). `TrackBehaviour.Update` (VA 0x181CEE260) lerps `wheelLastLocalPositions` 0x58 → `wheelLocalPositions` 0x60 and writes localPosition and localRotation (spin angle) every frame. It does the same for arms (`suspensionArmTransforms` 0x68, Euler angle) and bogies (`bogieTransforms` 0x90).
- Wheel colliders: `Axle.CreateCollider(radius, layer, PhysicsMaterial)` (VA 0x18204DBD0) calls `WheelArray.CreateCollider` (VA 0x18207D9B0), which makes a child GameObject under the axle with a **convex MeshCollider** (built from `wheelInteractionVertices/Triangles`) and sets the layer and sharedMaterial. It is a child of the hull Rigidbody, so it is a compound collider of the hull. It is created through interface dispatch, most likely from `WheelMount.EnableTrackPhysicsInternal` (VA 0x18207F6E0, called 4× from `TrackAssembly.EnableBehaviour` 0x18205C3D0). The layer comes from `SuspensionSetupInfo.WheelLayer` (`LayerMask.NameToLayer` is called in EnableBehaviour). **These colliders do not hold the vehicle up.** Support comes from raycasts (§3).
- `Axle.EnablePhysics` / `Axle.DisablePhysics` both resolve to the shared `ret` stub **0x18054D0D0. Never patch it**, because that would hook every empty method that shares the stub.

### Q1 approach: damaged wheel model
1. Find the axle: `TrackAssembly` → `Suspensions` (0x108) → `Assemblies[i]` (WheelMount) → `axles[j]` (Axle) → `wheelArray` (cast to WheelArray).
2. For each `bakedModels[lod]`: keep the original `filter.sharedMesh`, then assign our damaged mesh for that LOD. The damaged mesh is a runtime copy of `bakedLODs[lod]` with vertices displaced or chunks removed, or a prebuilt asset scaled to `radius`/`width`. Do the same for `bakedShadowProxyRenderer` if the silhouette changes.
3. Material: `renderer.sharedMaterial = damagedCopy`, a copy of the existing HDRP material, darkened, or with the base colour swapped to a burnt texture. Cache one damaged material per source material.
4. Undo on repair by restoring the cached original mesh and material.
- Risks: a rebuild (`CombineArray` on EnableBehaviour, e.g. after the vehicle is re-enabled) restores the vanilla mesh, so re-apply after rebuild. Overlays (highlight/damage overlay via `VehicleRenderer.ApplyOverlay`) may reassign materials, so prefer MaterialPropertyBlock-free material swaps and re-apply on overlay change if needed. Each axle may hold 2+ wheels in one combined mesh, so a per-wheel damage look needs our own per-axle mesh (split by `WheelInstance.DistanceAlongAxle`).

---

## 2. Physics model: suspension, contact, wheels (needed for Q2, Q3 and reattach)

`Sprocket.ContinuousTracks.TrackBehaviour` (assembly Sprocket.ContinuousTracks, plain C# object, implements ITrackBehaviour, ITrackEffectsSource, Powertrains `IPropulsion`). Key fields:

| Off | Field |
|---|---|
| 0x20 | Transform (track space) |
| 0x28 | groundSampler (TrackGroundSampler) |
| 0x30 | segmentController (ITrackBeltBehaviour → TrackBeltBehaviour) |
| 0x38 | wheelsManaged Wheel[] |
| 0x40 | wheelTransforms Transform[] |
| 0x58 / 0x60 | wheelLast/LocalPositions float3[] |
| 0x68 | suspensionArmTransforms |
| 0x70 | suspensionsManaged SuspensionSpring[] |
| 0x78 | suspensionStatesManaged |
| 0x90 | bogieTransforms |
| 0xDA | **broken** (bool) |
| 0xE0 | wheels NativeArray<Wheel> |
| 0xF0 | **springs NativeArray<SuspensionSpring>** |
| 0x100 | springStates |
| 0x110 | bogies |
| 0x1D8 | physicsJob TrackUpdateInfo (byte `broken` is its first field) |
| 0x300 / 0x308 | Broke / Repaired events |
| 0x318 | BeltRenderer |

- `Wheel` struct (size 0x24): localPosition float3 0x0, springIndex i16 0xC, bogieIndex i16 0xE, angle 0x10, radius 0x14, angularVelocity 0x18, angularAccel 0x1C, flags 0x20 (WheelFlags Sprocket 1, Idler 2, Roller 8, Roadwheel 16, CollisionDetection 32, InContact 64).
- `SuspensionSpring`: origin float2, armLength, restAngle, radius, minAngle, maxAngle, damping, springConstant, armAngleOffset; `GetPosition(angle)`.
- **Ground contact is raycast-based.** `TrackGroundSampler` builds `RaycastSetup`s per wheel and patch. `BeltGroundSampleJob` (Powertrains) turns `RaycastCommand` hits into `BeltGroundSample {origin, contactNormal, castMaxDistance, ceilingHeight, hitDistance, appliedForce}`. `TrackPhysicsUpdateJob` (worker job; Execute VA 0x181ED63A0) runs `UpdateSprings` (0x181ED9120) → `Update(spring, state, patchHeightSamples, …)` (0x181EDA010), which uses `BeltCollisions.GetInterpolatedBlendedHitDistance` to set each spring's arm angle from the sampled ground height (MoveTowards, clamped to min/maxAngle). `SolveConstraints` then applies spring forces/impulses to the hull `RigidbodyStruct`, and `GetActivePatchCount`/`GetContactState` give Full/Partial/NoContact.
- `TrackPhysicsUpdateJob.UpdateWheels` (VA 0x181ED93B0): for a wheel with springIndex ≠ −1 and no bogie, `localPosition.yz = spring.origin + armLength·(cos θ, −sin θ)`. It advances the wheel spin angle only when `TrackUpdateInfo.broken == 0`, so **wheels stop spinning on a broken track**.
- `TrackBehaviour.FixedUpdate` (VA 0x181CED7D0) copies the native wheels to the managed copy, works with the springs (managed 0x70 ↔ native 0xF0), copies `broken` (0xDA) into `physicsJob.broken` (0x1D8), and calls the belt's FixedUpdate (interface), which reads the solved wheel positions.
- Consequence: **the wheel Transform and the wheel collider carry no load.** Hiding or removing a wheel's GameObject has no physical effect. The load is carried by the springs, whatever happens to the wheel visuals.

### Q2 approach: detached wheel as a prop
Do not detach the real axle. `wheelTransforms[]` is written every Update via icalls, and a destroyed Transform gives a NullReferenceException per frame inside `TrackBehaviour.Update`. Instead:
1. **Hide** the axle: `forceRenderingOff = true` on `bakedModels[*].renderer` and `bakedShadowProxyRenderer`. Disable the wheel collider (`WheelArray.meshCollider` 0x168 `.enabled = false`; also `interactionColliders` if present) so the hull doesn't keep an invisible wheel hitbox.
2. **Spawn a prop**: a new GameObject at the axle's world pose, with MeshFilter = a copy of `bakedLODs[0]` (or the damaged mesh), MeshRenderer.sharedMaterial = the existing renderer's material (HDRP/Lit already), Rigidbody (mass = `IWheelArray.Mass`, interpolation on, continuous collision for fast throws), and a convex MeshCollider (`meshColliderMesh` 0x170) or a CapsuleCollider fitted to radius/width.
   - Velocity = `hullRb.GetPointVelocity(pos)` plus an outward/upward kick. Angular velocity = wheel spin (`Wheel.angularVelocity`) about the axle.
   - `Physics.IgnoreCollision(prop, every hull collider)` for ~0.5 s (or for good), so it doesn't explode out of the hull compound. Put it on a debris layer that collides with terrain and default.
   - Despawn or sleep timer; cap the props alive per battle.
3. **Vehicle effects** (optional, main thread only, see threading):
   - *Suspension sag:* scale `springConstant` (and `damping`) of the wheel's spring (`Wheel.springIndex`) down to ~5–20 %, in **both** `suspensionsManaged` (0x70) and the native `springs` (0xF0). Avoid exactly 0 (possible divide/instability in `GetSpringLimits`/solver). The hull then drops at that station and the other springs take the load.
   - *Belt path:* set `TrackBeltBehaviour.wheelRadii[i]` (0xA0) to a tiny value, so belt segments stop wrapping that wheel and sag into the gap. Positions are overwritten every fixed step by `SyncWheelTransforms`, but **radii are not**, so radius is the lever.
   - *Wheel ground contact:* there is none as such; contact is the spring/raycast patch. Without changing stiffness, a missing wheel still holds the hull up "invisibly".
   - Bogie wheels (`bogieIndex ≠ −1`) share a spring through the bogie. Sagging one bogie wheel means scaling that bogie's spring, which affects both wheels.
- Risks: the wheel-to-spring/belt index mapping is built in `TrackAssembly.BuildWheelBuffers` (VA 0x182059C20) from the `trackWheels` list (TrackAssembly). Match by Transform (`TrackBehaviour.wheelTransforms[i] == axle.transform`) rather than assuming an order. Large stiffness changes on the sprocket or idler are not covered; only allow road wheels (flag Roadwheel).

### Threading
- Worker-thread or Burst jobs. **Never Harmony-patch** these, and do not touch their NativeArrays while they run: `TrackPhysicsUpdateJob.*` (Execute 0x181ED63A0, UpdateWheels 0x181ED93B0, UpdateSprings 0x181ED9120, Update 0x181EDA010), `BeltSimulationJob.Execute` (0x181CE93C0), `TrackBeltBehaviour+SegmentPositionsToTransforms.Execute` (0x181CF2870), `Instanced.SegmentToMatrixJob.Execute`, `BeltGroundSampleJob.Execute`, `CreateRaycastCommandsJob`, `GetTransformMatricesJob`.
- Safe write points: a MonoBehaviour `Update`/`LateUpdate` of ours (the physics jobs are scheduled and completed in the FixedUpdate chain). Or a prefix on `TrackBehaviour.FixedUpdate` (main thread, large method). For the belt, call `TrackBeltBehaviour.simJobHandle` (0x230) and `updateJobHandle` (0x220) `.Complete()` before writing its arrays.
- Tiny methods not to patch: `TrackBeltBehaviour.Break` 0x181CF2570 (sets one byte), `TrackBehaviour.get_Broken` 0x181CED3F0, the `Axle.EnablePhysics/DisablePhysics` shared stub 0x18054D0D0, and `ResetPositions` 0x181CF1910 (small loop). Patch `TrackBehaviour.set_Broken` (0x181CED400) or `TrackAssembly.OnHealthChanged` (0x18205E080) instead.

---

## 3. The belt: path generation, simulation, rendering

### Build time (TrackAssembly.BuildTrackBlueprint → TrackBelt.TrackBuild)
- `TrackAssembly.BuildWheelBuffers(worldToLocal, rollers, List<BeltWheelInfo>, List<TrackWheel>)` (0x182059C20) makes `BeltWheelInfo {Position (belt-space 2D = local z,y), Transform, Radius, Flags (Roadwheel 2, Sprocket 4, RoadContact 8, Roller 16, Idler 32, Unpin 1), ID}` and `TrackWheel {transform, ID, ParentID, radius, type}`.
- `BeltPathGeneration.GenerateBeltKeyPoints` builds the convex wrap of wheel circles (`TrackGeometryUtils.ComputeCommonTangentPoints`). `ApplyBeltSag` / `GenerateSag` add sag between return rollers (tension, `TrackBelt.BeltTensionSagNumerator`). `PlaceSegments` gives `BeltSegmentSpawnPoint[] {Position, Rotation, WheelAnchorIndex, Flags Anchored/Static/Dynamic}`, stored in `TrackBelt.segmentPoints` (0x198).
- `TrackBelt` fields: `segmentLODs` 0x108, `segmentAltLODs` 0x110, `segmentMaterial` VehicleMaterial 0x100, `beltParent` 0x140, `segmentMass` 0x148, `segmentPitch` 0x14C, `thickness` 0x150, `beltWidth` 0x154, `layer` 0x158, `segmentDimensions` 0x15C, `segmentLocalScale` 0x168, `beltRenderer` 0x178, `beltController` 0x180, `wheels` BeltWheelInfo[] 0x1B8, `floorHeight` 0x1C0. Helpers: `TrackBelt.ToBeltSpace(Vector3)` / `ToLocalSpace(Vector2)` (static).

### Run time: TrackBeltBehaviour (ITrackBeltBehaviour, ITrackBeltTransformSource)
| Off | Field |
|---|---|
| 0x20 | transform |
| 0x28 | segmentCount |
| 0x30 | segmentPathPositions float2 |
| 0x40 | segmentPathRestPositions |
| 0x50 | **segmentFlags** (SegmentFlags byte) |
| 0x60 | segmentVelocities |
| 0x70 | segmentWheelCollisionNormals |
| 0x80 | wheelPositions |
| 0x90 | wheelVelocities |
| 0xA0 | **wheelRadii** |
| 0xB0 | segmentAnchorIndices |
| 0xD0 | beltRestHeights |
| 0xE0 | body |
| 0xE8 | segmentStates SegmentState[] |
| 0xF8/0x100 | managedWheelPositions/Velocities |
| 0x108 | segmentTransforms NativeArray<SegmentTransform{height, forward, angle}> |
| 0x118 | simJob (BeltSimulationJob; `pitch` at 0x1C4) |
| 0x1F0 | moveJob (breakIndex at 0x208) |
| 0x220/0x230 | updateJobHandle / simJobHandle |
| 0x248 | interpolation |
| 0x258 | segmentOriginIndex |
| 0x25C | sprocketIndex |
| 0x260 | **breakIndex** |
| 0x278 | breakRequested |
| 0x279 | **broken** |

- SegmentFlags bits as the code uses them: 0x02 Pin, 0x08 CollidingWithGround/static-pin test, **0x10 Broken**. Enum metadata defaults look garbled; trust the bit uses in code.
- `FixedUpdate` (0x181CF0B80): if `breakRequested && !broken`, call `ExecuteBreak`. Then `UpdateSimExternalForces` (0x181CF1960: hull linear/angular acceleration into the belt-space sim) and `SyncWheelTransforms` (0x181CF1FA0: for each wheel, `managedWheelPositions[i] = (wheelLocal.z, wheelLocal.y)` and velocity = Δ/dt, copied into the native `wheelPositions`/`wheelVelocities`; **radii untouched**). `SchedulePhysicsUpdate` (0x181CF0CE0) schedules `BeltSimulationJob`.
- `BeltSimulationJob.Execute` (0x181CE93C0) is an XPBD chain: joint distance and angle constraints between segments (skipped across a segment flagged Broken), circle collision vs `wheelPositions/wheelRadii`, ground collision vs `groundSamples` (the same raycast samples, `GetInterpolatedBlendedHitDistance`), sprocket pins.
- `Update` (0x181CF10E0): **if not broken**, advance the belt as a conveyor (sprocket angle → `interpolation`, `segmentOriginIndex`), so segments flow around the path. If broken, this part is skipped and segments only move by the sim. Then `SegmentPositionsToTransforms` builds `segmentTransforms`.
- Belt pose is in belt-local 2D (track transform). **Segments can never leave the vehicle's frame.**

### Rendering
- `TrackBelt.CreateBeltRenderer` (0x1820889B0) asks `ITrackBeltRendererFactory.Instance`. In battle this is `Instanced.TrackBeltInstancedRenderer`, registered by `TrackBeltInstancedRendererFactory.Register`. The fallback `TrackBeltRenderer` (one MeshFilter per segment) is used for editor models.
- `TrackBeltInstancedRenderer`: `belt` 0x10, `material` 0x40, `lods` 0x48, `variantCount` 0x51, `_transformBuffers` 0x70, `_renderParams` 0x80, **`visible` 0x98** (recomputed each `Update` 0x181CF7520 from bounds), `LateUpdate` (0x181CF7F90) runs `SegmentToMatrixJob` and `Graphics.RenderMeshIndirect`. There are no GameObjects per segment. Its material reads a procedural instance buffer, so **do not reuse the instanced material on a normal MeshRenderer**. Use `TrackBelt.segmentMaterial.Material` (the MeshRenderer path, which `TrackBelt.Apply` uses) and `TrackBelt.segmentLODs`.

### Q3 answers
- The belt depends on the wheels only through (a) the build-time path/spawn points and (b) per-step circle collisions at wheel positions with fixed radii. A hidden wheel changes nothing. A wheel with radius ≈ 0 leaves a gap that the belt sags into (ground samples still push it up from below). No vanilla code removes wheels at run time. `wheelRadii`/`wheelPositions` lengths are fixed at construction (`TrackBeltBehaviour.ctor` 0x181CEF2E0), so you cannot resize them; edit values only.
- The suspension carries load even with no wheel (§2).

---

## 4. What vanilla does when a track breaks

1. The `TrackAssembly` pool changes, then `OnHealthChanged` (0x18205E080) calls the virtual health-fraction update, then `IPropulsion.set_Broken(NewValue <= 0)` on `currentTrackController` (0x130).
2. `TrackBehaviour.set_Broken(true)` (0x181CED400): `broken` = 1, `segmentController.Break()` (interface slot 6), raise `Broke`. `SetBroken()` 0x181CEF190 is the same code.
3. `TrackBeltBehaviour.Break()` sets `breakRequested`. The next FixedUpdate runs `ExecuteBreak` (0x181CF15F0):
   - `segmentFlags[breakIndex] |= Broken (0x10)`
   - clear Pin on all segments, then re-pin static blocks and the segments still anchored on the sprocket
   - `simJob.pitch += const`, `moveJob.breakIndex = breakIndex`, `breakRequested = 0`, `broken = 1`
   - **`breakIndex` is fixed in the constructor** at a sprocket-anchored segment (0x181CF002B), so vanilla always splits the belt at the sprocket. The open chain then drapes off the wheels and lies on the ground samples, still riding along with the hull.
4. Physics: `physicsJob.broken` = 1. No drive traction from that side, wheels stop spinning, suspension still supports the hull.
5. Effects: `TrackVisualEffectController` (throw-off VFX by track speed) and `TrackAudioController` read `ITrackEffectsSource` (Broken, TrackVelocity, ContactState). No debris or props are spawned.
6. **Repair:** `set_Broken(false)` / `Repair()` (0x181CEF250) only clears `TrackBehaviour.broken` and raises `Repaired`. **Nothing rejoins the belt sim**: `TrackBeltBehaviour.broken` and the segment Broken bit stay set, and `ResetPositions` only copies rest positions into transforms. So in vanilla, a repaired track drives again but the belt probably still looks split until the vehicle behaviour is rebuilt. Verify in game.

### Q4 approach: blow the track apart
- **Option A, vanilla sim (cheap, limited):** on the main thread, after completing `simJobHandle`/`updateJobHandle`, set the Broken bit (0x10) on several `segmentFlags` indices and clear Pin (0x02) around them, then call `Break()` (or `set_Broken(true)`) so the vanilla bookkeeping runs. This gives several loose belt pieces draped on the wheels and ground, but they stay in hull space and are dragged along. It is untested whether the job's angle/joint code handles more than one break cleanly (moveJob only knows one `breakIndex`, and the conveyor offset uses it).
- **Option B, real debris (recommended):** on break,
  1. read the current `segmentTransforms` (0x108) after `updateJobHandle.Complete()`, convert each to world space (`TrackBelt.ToLocalSpace(new Vector2(forward, height))` and track transform, angle about the track X axis),
  2. hide the belt: postfix `TrackBeltInstancedRenderer.Update` (main thread) and force `visible` (0x98) = false. Postfix rather than prefix, because Update recomputes `visible`.
  3. spawn segment props: `TrackBelt.segmentLODs[0]` (or `segmentAltLODs` for alternating links) with `segmentMaterial.Material`, scale `segmentLocalScale`, BoxCollider from `segmentDimensions`, Rigidbody mass `segmentMass`, velocity from `hullRb.GetPointVelocity`. To limit the number of bodies, merge runs of 3–8 links into one mesh/body (`Mesh.CombineMeshes`), or join links with `HingeJoint` for a "thrown" chain that stays where it fell.
  4. Leave the vanilla belt sim running (hidden) so drive/broken logic stays vanilla.
- On repair, destroy the props, restore `visible` control, and rejoin the vanilla belt (next section).
- Risks: cost scales with belt length (often 80–200 links per side), so pool and cap them. Without the belt, wheels on a broken track look "bare", which is correct for a thrown track.

### Rejoining the belt on repair (our responsibility)
With the jobs complete, on the main thread:
- clear 0x10 on all `segmentFlags`
- restore Pin bits from the constructor pattern (save a copy of `segmentFlags` at spawn and copy it back)
- `simJob.pitch` (0x1C4) back to `pitch` (0x244)
- `moveJob.breakIndex` (0x208) back to its spawn value (save it)
- `TrackBeltBehaviour.broken` (0x279) = 0
- copy `segmentPathRestPositions` → `segmentPathPositions`, zero `segmentVelocities`, then `ResetPositions()`

Snapshot all of this at battle spawn. The heavy alternative is `TrackAssembly.DisableBehaviour()` + `EnableBehaviour(ctx)`, which rebuilds the controllers. It needs an IBehaviourEnableContext and is risky mid-battle.

---

## 5. Reattaching a wheel on repair: ground intersection?

- **Vanilla placement:** every frame the wheel Transform goes kinematically to `spring.origin + armLength·(cos θ, −sin θ)`. θ comes from the ground raycasts, moved toward its target per step and clamped to [minAngle, maxAngle]. There is no collider-based depenetration of wheels against terrain; the hull is pushed up by spring forces in `SolveConstraints`. A wheel that was only hidden is therefore always where the suspension puts it, usually on the ground.
- **What can go wrong (only through our own changes):**
  1. If we softened the spring, the hull has sagged. Restoring full `springConstant` at once makes a stiff spring at large compression, so the hull is kicked up. Ramp stiffness back over ~0.5–1 s.
  2. If the arm hit `maxAngle` (fully compressed) while sagged, the visual wheel sits at the arm limit and terrain may poke through it until the hull rises. This is cosmetic only.
  3. The re-enabled wheel convex MeshCollider (compound on the hull Rigidbody) may overlap terrain or rocks. PhysX depenetration then shoves the whole hull, which is the real "explosion" risk.
  4. Belt radius restore: if `wheelRadii[i]` jumps back while segments sit inside the circle, the XPBD collision pushes them out over a few steps (compliance-limited), causing a visible snap.
- **Safe procedure:**
  1. Keep the wheel collider disabled.
  2. Ramp the spring back to its saved `springConstant`/`damping` over 0.5–1 s, in both the managed (0x70) and native (0xF0) arrays, written in our Update with the jobs complete.
  3. Ramp `wheelRadii[i]` from tiny to its saved value over the same time.
  4. Un-hide the renderers (restore mesh/material). The Transform is already correct because TrackBehaviour drives it.
  5. Re-enable the collider only when `Physics.ComputePenetration`/`OverlapCapsule` against non-vehicle layers reports no overlap, or after the ramp ends. Otherwise retry each frame.
  6. Destroy or fade out the detached prop.
  - No need to raise the hull, spawn at full extension, or depenetrate manually: the suspension solve does it.

---

## Address index

| Method | VA | Notes |
|---|---|---|
| TrackAssembly.EnableBehaviour | 0x18205C3D0 | builds sampler, belt controller, renderer, wheel mounts, TrackBehaviour |
| TrackAssembly.OnHealthChanged | 0x18205E080 | → IPropulsion.set_Broken(new ≤ 0) |
| TrackAssembly.DisableBehaviour | 0x18205E200 | |
| TrackAssembly.BuildWheelBuffers | 0x182059C20 | wheel → belt/track index mapping |
| TrackAssembly.InstantiateGroundSampler | 0x18205EE50 | |
| WheelMount.EnableTrackPhysicsInternal | 0x18207F6E0 | springs, arm behaviours, wheel colliders (interface) |
| WheelMount.DisableTrackPhysicsInternal | 0x18207FB40 | |
| Suspension.EnableTrackPhysics | 0x182054910 | → SuspensionArm.EnableSuspensionPhysics 0x182055C00 |
| Axle.CreateCollider | 0x18204DBD0 | → WheelArray.CreateCollider 0x18207D9B0 (convex MeshCollider child) |
| Axle.SetupHealth | 0x18204DEA0 | links to the track pool |
| Axle.EnablePhysics / DisablePhysics | 0x18054D0D0 | shared `ret` stub, DO NOT PATCH |
| WheelArray.CombineArray | 0x182079530 | baked per-axle meshes (shared) |
| WheelArray.InitBakedRenderer | 0x18207AC50 | |
| TrackBehaviour.FixedUpdate | 0x181CED7D0 | main thread |
| TrackBehaviour.Update | 0x181CEE260 | writes wheel/arm/bogie transforms |
| TrackBehaviour.LateUpdate | 0x181CEEF60 | |
| TrackBehaviour.set_Broken | 0x181CED400 | patch point for break/repair |
| TrackBehaviour.SetBroken / Repair | 0x181CEF190 / 0x181CEF250 | |
| TrackBeltBehaviour.FixedUpdate | 0x181CF0B80 | ExecuteBreak, SyncWheelTransforms |
| TrackBeltBehaviour.Update | 0x181CF10E0 | conveyor when intact |
| TrackBeltBehaviour.ExecuteBreak | 0x181CF15F0 | |
| TrackBeltBehaviour.Break | 0x181CF2570 | 8 bytes, do not patch |
| TrackBeltBehaviour.SyncWheelTransforms | 0x181CF1FA0 | |
| TrackBeltBehaviour.ResetPositions | 0x181CF1910 | tiny |
| TrackBeltBehaviour.SchedulePhysicsUpdate | 0x181CF0CE0 | |
| TrackBeltBehaviour.ctor | 0x181CEF2E0 | breakIndex chosen at 0x181CF002B |
| BeltSimulationJob.Execute | 0x181CE93C0 | job, do not patch |
| TrackPhysicsUpdateJob.Execute / UpdateWheels / UpdateSprings / Update | 0x181ED63A0 / 0x181ED93B0 / 0x181ED9120 / 0x181EDA010 | job, do not patch |
| TrackBeltInstancedRenderer.Update / LateUpdate | 0x181CF7520 / 0x181CF7F90 | `visible` 0x98 |
| TrackBelt.CreateBeltRenderer | 0x1820889B0 | |
| TrackVisualEffectController.Update | 0x182064F10 | throw-off VFX |

## Open items to verify in game
- The repaired vanilla track's belt look (does it stay split?).
- Wheel collider layer vs terrain (`SuspensionSetupInfo.WheelLayer`): does it collide with terrain at all?
- Whether several Broken bits are stable in BeltSimulationJob.
- That spring stiffness edits persist. FixedUpdate copies between the managed (0x70) and native (0xF0) spring arrays and the direction is not confirmed, so write both.
