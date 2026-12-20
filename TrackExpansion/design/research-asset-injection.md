# Research: supplying our own meshes and materials to wheel and belt parts

Read-only research, 2026-12-19. Game: Sprocket, Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788. Disassembly with
`tools\disasm` (plus a scratch copy with two extra modes: RIPREF = find RIP-relative references to a VA, IFACES =
list a type's interfaces). VAs are image VAs (base 0x180000000). Field offsets are from FIELDS mode.

Tags: **[code]** = read from disassembly. **[api]** = interop signatures. **[mesh]** = read from the vanilla
addressable bundles. **[guess]** = inferred, not read directly.

The question: how can a plugin give `trackWheel` parts (road wheels, rollers, sprockets) and `trackBeltSegment`
parts its own runtime-built `Mesh`es and its own material (a VehicleLit material with four maps swapped), so that
every vanilla path keeps working: `WheelArray.CombineArray`, LODs, shadow proxy, interaction colliders, left-side
mirroring, the instanced belt renderer, designer models, spare wheels and spare links?

## Verdict

**The game has no registry to add assets to, but it has one choke point that every asset reference passes
through: `SoftReferenceFactory.Create(string guid)`.** A postfix there can hand back a `SoftReference` that is
already in the *Loaded* state, holding a completed Addressables operation whose result is our own object. From
then on every vanilla path (the per-vehicle load batch, `AssetLoadRequest<T>`, `AssetLoadSlot<T>`, all the
`On…Loaded` callbacks, `slot.Asset`, unloading) runs unchanged and sees our object.

- For meshes our object is a real `Sprocket.Vehicles.AssetManagement.VehicleMesh` (the game's own
  ScriptableObject that implements `IVehicleMesh`), made with `ScriptableObject.CreateInstance` and filled with our
  meshes.
- For materials our object is a real `VehicleMaterialConfiguration` (the game's own ScriptableObject that
  implements `IVehicleMaterialFactory`), filled with our four textures. The game then builds a per-vehicle
  `VehicleMaterial` from it exactly as for a vanilla part, so paint, grime and condition processing apply, and
  the instanced belt renderer copies that material.

The part JSON keeps our own made-up GUIDs in `meshGuid`, `alternatingMeshGuid` and `materialGuid`.

The previous note "there is no registration API for mod meshes" is correct. There is no API, but this injection
point makes one unnecessary.

## 1. How a GUID becomes an asset [code]

```
WheelArray.Build / TrackBelt.TrackBuild / SpareWheel.Build / TrackBeltModelLoader.SetModelInfo
  -> AssetLoadSlot<T>.RequestAssetChange(guid, ct)            0x180D22790 (generic, shared code)
       -> CreateNewRequest (virtual)
            mesh slots:     new AssetLoadRequest<IVehicleMesh>(guid, ct)          ctor 0x180D21BC0
            material slots: VehicleMaterialAssetSlot.CreateNewRequest 0x181FDA330
                            -> new VehicleMaterialLoadRequest(component, guid, ct) 0x181FDA6F0
                               -> new AssetLoadRequest<IVehicleMaterialFactory>(guid, ct)
       AssetLoadRequest ctor: state = 1 (Unloaded);
                              reference = IAssetReferenceFactory.Instance.Create(guid)   <-- choke point
       -> subscribes OnLoadComplete / OnLoadCancelled
       -> tail-jumps to VehicleAssetCreation.RequestLoad(component, request)  0x181FD8090
            adds the request to component+0x68 (list),
            then the vehicle's IVehicleAssetLoader.Load(request)
              = VehicleAssetLoader.Load(request) 0x1820A85E0: buffers it (loadBuffer, LoadRequired)
Later, the batch: VehicleAssetLoader.Load() 0x1820A8780 / <Load>d__7 0x1820A89F0
  -> request.Load(ct) for each buffered request, then Task.WhenAll
       AssetLoadRequest<T>.Load 0x180D21F20 -> awaits SoftReference.Load<T>(ct)
       SoftReference.Load<T> (<Load>d__13`1.MoveNext 0x180A28530) switches on SoftReference.state (+0x18):
          0 Unloaded -> AssetReference.LoadAssetAsync<T>() (Addressables)
          1 Loading  -> awaits the existing m_Operation
          2 Loaded   -> returns ((AsyncOperationBase<T>)reference.m_Operation.m_InternalOp).Result
                        straight away, after checking the handle version and that the op class is
                        AsyncOperationBase<T>
  -> LoadCompleted(request, new AssetLoadCompleteEventArgs<T>(asset))
       -> AssetLoadSlot<T>.OnLoadComplete 0x180D22CE0: loaded = loading, loadedAssetLocator = locator,
          then LoadedAssetChanged -> WheelArray.OnWheelMeshLoaded etc.
VehicleMaterialLoadRequest.<Load>d__17 0x181FDADD0: awaits the factory request, then
  VehicleAssetCreation.CreateMaterial(component, factory) 0x181FD86A0 -> VehicleMaterial (stored at +0x20)
```

- **SoftReferences are made in one place only.** RIPREF on the `SoftReference` class pointer finds
  `SoftReferenceFactory.Create` and nothing else. The ctor is inlined there.
- Users of `IAssetReferenceFactory.Instance` are:
  - `AssetLoadRequest<T>` ctor and Cancel;
  - `PartComponentDefinition.GetReference`;
  - `BlueprintCopier.GetAssetReference` and `SerializationBlueprintWrapper.GetAssetReference`;
  - `SprocketApplication.<Start>d__10`, which installs the instance.
- `SoftReferenceFactory.Create` 0x181CB57F0 (0x140 bytes, non-generic instance method) does the following:
  1. `new SoftReference`, `new AssetReference`.
  2. Sets `m_AssetGUID = guid` and `softRef.reference = assetRef`.
  3. Calls the AssetReference virtual at vtable +0x248, almost certainly `RuntimeKeyIsValid()`. If that returns
     false it throws `AssetNotFoundException`.

  It does **not** consult any catalog. A well-formed 32-hex-digit GUID passes.
- `AssetLoadRequest<T>.LoadedAsset` 0x180D21EF0 is not a stored field. It calls `SoftReference.GetLoadedAsset<T>()`
  0x18091F460, which returns null unless `state == 2` and otherwise reads the result of `AssetReference.m_Operation`.
  `AssetLoadRequest<T>.AssetLocator` 0x180D21EA0 is `reference.reference.RuntimeKey.ToString()`.
- `AssetLoadSlot<T>.Asset` 0x180D226C0 is `loadedRequest.LoadedAsset` (interface slot 3).
  - `SpareWheel.OnAssetLoaded` 0x1820673C0 and `TrackBeltModelLoader.ApplyModels` 0x18209FD20 read the slot's
    `Asset` this way (both then call `VehicleAssetCreation.SetMesh` 0x181FD9A80).
  - `WheelArray` and `TrackBelt` read `e.Asset` from the event args.

  So a consumer-side swap of the event args alone would miss spare wheels and spare links. Swapping at the
  SoftReference covers both.
- `AssetConversionLookup.TryConvert` (GUID → GUID) has no callers found. `IAssetInfoDatabase` is not on the
  mesh or material load path [guess: it serves part info and icons].

### Timing and thread

- `RequestAssetChange` never completes synchronously. It only queues the request on the vehicle's
  `VehicleAssetLoader`.
- The batch (`VehicleAssetLoader.Load()`, driven by `Vehicle.ExecuteLoadAsyncVoid` [guess about who triggers it;
  no direct call site found, likely inlined in the vehicle's build/update]) calls `request.Load` per request.
- With a primed SoftReference, `SoftReference.Load<T>` returns an already-completed task. `LoadCompleted`, and so
  `OnWheelMeshLoaded` etc., fire **synchronously inside the batch loop, on the main thread**, before `WhenAll`.
- Vanilla assets go through real Addressables operations. Their continuations come back on the main thread
  through Unity's synchronization context.

## 2. Recommended approach: prime the SoftReference in a `SoftReferenceFactory.Create` postfix

### 2.1 Patch point

| Method | VA | Size / prologue | Why it is safe |
|---|---|---|---|
| `Sprocket.AssetManagement.SoftReferenceFactory.Create(string guid)` → `SoftReference` | 0x181CB57F0 | 0x140 bytes; `mov [rsp+8],rbx` / `mov [rsp+10h],rsi` / `push rdi` / `sub rsp,20h` (15 bytes), first short jump at +0x19 | non-generic, not tiny, no branch into the first 14 bytes; called through the interface, so a native detour catches every call |

Postfix: `static void Postfix(string guid, SoftReference __result)`.
- It runs for every asset reference the game makes, so keep it cheap: one `HashSet`/`Dictionary` lookup on the
  string.
- If the GUID is ours and `__result.state != Loaded`:
  1. set `__result.reference.m_Operation = entry.BaseHandle.Acquire()` (a fresh `AsyncOperationHandle` that
     shares the op and adds one reference);
  2. set `__result.state = SoftReference.LoadState.Loaded` (= 2).

`SoftReference` fields [code]: `reference` (AssetReference) 0x10, `state` (int: 0 Unloaded, 1 Loading, 2 Loaded)
0x18, `linkedCts` 0x20. `AssetReference` [code, FIELDS]: `m_AssetGUID` 0x10, `m_SubObjectName` 0x18,
`m_SubObjectType` 0x20, `m_Operation` (AsyncOperationHandle: `m_InternalOp` 0x28, `m_Version` 0x30,
`m_LocationName` 0x38).

**No-Harmony variant (equally valid).** `IAssetReferenceFactory.Instance` is a static the game sets at start
(`SprocketApplication.<Start>d__10`).
1. Register a class with `ClassInjector.RegisterTypeInIl2Cpp` that implements `IAssetReferenceFactory`.
2. Its `Create` calls the original factory's `Create`, then primes the result as above.
3. Install it as `IAssetReferenceFactory.Instance` once the game has set its own.

This avoids a native detour, but relies on Il2CppInterop interface injection. [guess: works; not tried here]

### 2.2 The objects to build (once, on the main thread, after Addressables is initialised)

**Mesh asset, one per mesh GUID (`meshGuid`, and `alternatingMeshGuid` for belts).**

```csharp
var vm = ScriptableObject.CreateInstance<Sprocket.Vehicles.AssetManagement.VehicleMesh>(); // NOT new VehicleMesh()
vm.levelsOfDetail  = new Il2CppReferenceArray<Mesh>(lods);   // +0x18, interface slot 0 = LODs
vm.shadowProxy     = shadow;                                  // +0x20, slot 1 = ShadowProxy
vm.interactionMesh = hull;                                    // +0x28, slot 2 = InteractionMesh
vm.damageModelMesh = hull;                                    // +0x30, slot 3 = DamageModelMesh
vm.hideFlags = HideFlags.DontUnloadUnusedAsset;               // same for every Mesh and Texture2D we make
var iface = new Sprocket.Vehicles.IVehicleMesh(vm.Pointer);  // or vm.Cast<IVehicleMesh>()
AsyncOperationHandle<IVehicleMesh> h =
    Addressables.ResourceManager.CreateCompletedOperation<IVehicleMesh>(iface, null);
entry.BaseHandle = h;   // implicit op to the non-generic AsyncOperationHandle; we keep this reference forever
```

**Material asset, one per material GUID.**

```csharp
var cfg = ScriptableObject.CreateInstance<Sprocket.Vehicles.AssetManagement.VehicleMaterialConfiguration>();
cfg.flags = standIn.flags;  cfg.slot = standIn.slot;     // +0x18 / +0x1C, copied from the stand-in config
cfg.materialSource = null;                              // +0x20, see below
cfg.baseColourMap = baseCol; cfg.armMap = arm; cfg.normalMap = nrm; cfg.dpmMap = dpm;  // +0x28 .. +0x40
cfg.hideFlags = HideFlags.DontUnloadUnusedAsset;
var h = Addressables.ResourceManager.CreateCompletedOperation<IVehicleMaterialFactory>(
            new IVehicleMaterialFactory(cfg.Pointer), null);
```

- **The type argument matters.** `SoftReference.Load<T>` checks that the op is an `AsyncOperationBase<T>` (exact
  class-hierarchy check). It must be `IVehicleMesh` for meshes (`AssetLoadRequest<IVehicleMesh>` in every mesh
  slot) and `IVehicleMaterialFactory` for materials (`VehicleMaterialLoadRequest.factoryLoadRequest`). Both are
  [code]/[api]. IFACES confirms that `VehicleMesh` implements `IVehicleMesh` and `VehicleMaterialConfiguration`
  implements `IVehicleMaterialFactory`.
- **How `VehicleMaterialConfiguration.Create(Shader defaultShader)` builds the material** (0x1820BBE40) [code]:
  - If `materialSource != null`: the material is `new Material(materialSource)`, the maps are **ignored**, and
    `flags |= 0x10` (CustomShader).
  - Otherwise: the material comes from `VehicleMaterial.NewVehicleMaterial(defaultShader, base, arm, normal, dpm)`
    (0x182017200). That is `new Material(shader)`, then `SetTexture` on `_BaseColour`, `_ARM`, `_NormalMap` and
    `_DPM`, then `enableInstancing = true`.
  - Then `new VehicleMaterial(material)` with `Flags = flags` and `PaintSlot = slot`.

  **Mirror the stand-in config.** If the vanilla wheel or link config has `materialSource == null`, fill the four
  maps (the clean case). If it has a `materialSource`, set `materialSource` to a copy of it with our four textures
  set on the copy (the `BakedLook.Painted` pattern). Read the stand-in config once at runtime:
  - `Addressables.LoadAssetAsync<VehicleMaterialConfiguration>(standInGuid).WaitForCompletion()`;
  - or `Resources.FindObjectsOfTypeAll` after a vanilla vehicle has loaded.

  Log its flags, slot, materialSource and texture formats.
- The game makes a **per-vehicle `VehicleMaterial`** from our config through
  `VehicleAssetCreation.CreateMaterial(component, factory)`, which goes to the vehicle's `IVehicleMaterialController`
  and `VehicleMaterialRegister`. So paint, grime and condition handling are the vanilla ones.

### 2.3 GUIDs

- Each mesh and material gets its own 32-hex-digit GUID string. Make it deterministic, for example the first 16
  bytes of MD5("TrackExpansion/<part>/mesh") as lowercase hex.
- Put these GUIDs in the part JSON (`meshGuid`, `alternatingMeshGuid`, `materialGuid`) registered through the
  existing `PartDefinitionIO.LoadAllPartDefinitions` postfix (`ModuleOverhaul\Parts.cs` pattern).
- Build the objects and fill the dictionary before the first vehicle builds, for example in the same
  `LoadAllPartDefinitions` postfix, or lazily on the first postfix hit for that GUID (the hit is on the main
  thread for slot requests).

### 2.4 Lifetime

- `AssetLoadRequest<T>.Unload` 0x180D22020 runs only when state == 8 (Loaded). It calls `SoftReference.Unload`
  0x181CB5A30, which for state 2 calls `AssetReference.ReleaseAsset()` (vtable +0x258) and sets state 0. The
  request then becomes Released (0x40) and is never reloaded. A new `RequestAssetChange` makes a new request, so a
  new SoftReference and a new prime.
- `ReleaseAsset` releases our acquired handle. Because we keep the base handle, the completed op never reaches
  zero references and our objects are never touched by Addressables. Releasing a `CompletedOperation` does not
  destroy its result [guess: Addressables source behaviour].
- SoftReferences from `PartComponentDefinition.GetReference` that are never unloaded keep one extra reference
  each. This is harmless.
- `AssetRequestState` is a flag enum, inferred from the ctor (=1) and Unload (==8 → 0x20 → 0x40): Unloaded 1,
  Faulted 2, Loading 4, Loaded 8, Cancelled 0x10, Unloading 0x20, Released 0x40.

## 3. What the consumers do with the objects

### 3.1 Wheels (`trackWheel` → `WheelArray`, and `SpareWheel`) [code]

- **`WheelArray` fields:**
  - `wheels` 0xD0;
  - `wheelLODs` 0x100, `wheelShadowProxy` 0x108;
  - `wheelInteractionVertices` 0x110, `wheelInteractionTriangles` 0x118;
  - `wheelMaterialInstance` 0x120;
  - `wheelMeshLoader` (AssetLoadSlot<IVehicleMesh>) 0x180, `wheelMaterialLoader` (VehicleMaterialAssetSlot) 0x188;
  - `interactionColliders` 0x190.
- **`OnWheelMeshLoaded(sender, e)` 0x182091540:**
  - `wheelLODs = e.Asset.LODs` (the array object itself, not a copy);
  - `wheelShadowProxy = e.Asset.ShadowProxy`;
  - `0x110 = InteractionMesh.vertices`, `0x118 = InteractionMesh.triangles`;
  - then `OnWheelAssetLoaded`.

  So **InteractionMesh must be non-null and readable**: a null one gives a NullReferenceException, a non-readable
  one gives empty arrays. If `e.Asset` is null, every field is cleared and the wheels are blanked.
- **`OnWheelMaterialLoaded`** 0x1820913D0: `wheelMaterialInstance = e.Asset`, then `OnWheelAssetLoaded`.
- **`OnWheelAssetLoaded`** 0x182091750: when `ModelFullyLoaded` (both slots settled) is true, it calls
  `UpdateWheelModel(w, collider)` 0x182091870 per wheel. That does the following:
  - `w.SetMesh(wheelLODs)`, `SetShadowProxy`, `SetMaterial(wheelMaterialInstance)`;
  - `collider.SetMesh(0x110, 0x118)`, the designer's placement/intersection collider;
  - then raises `RebuildRequired`.
- **`CombineArray`** 0x18208D8A0:
  - It uses `Mesh.CombineMeshes` on the source LODs, one combined mesh per LOD, then `UploadMeshData`. So the
    **source meshes must stay readable** (runtime meshes are, unless we call `UploadMeshData(true)`).
  - The results are shared through `TrackSharedResources`, keyed by `CombinedWheelMesh` (the source LOD array,
    the shadow proxy, and the wheel instances).
  - Our `Mesh` objects and the LOD array must **never be modified after first use**. To change a model, build
    new meshes and a new `VehicleMesh`.
- **Colliders.**
  - `CreateCollider` 0x182091D20 builds a new Mesh from 0x110/0x118 and puts it in a **convex** MeshCollider.
    Convex hulls are limited to 255 polygons, so keep the interaction mesh a low-poly hull. Vanilla
    `Roadwheel_Collider` has 66 vertices.
  - `BuildTrackDamageModelColliders` 0x182091AF0 also uses 0x110/0x118.

  `DamageModelMesh` is not read by `WheelArray`. Fill it with the hull anyway.
- **Left side:** mirrored by negative x scale on the axle holder (`research-sides.md`). This does not depend on
  the mesh source, so nothing to do.
- **Spare wheels:** `SpareWheel.Build` 0x1820676F0 requests the same `TrackWheelModelInfo` mesh and material
  GUIDs. `OnAssetLoaded` reads the slot's `Asset`, calls `VehicleAssetCreation.SetMesh(model, mesh)`, sets the
  material, and makes a collider from the interaction mesh. The primed SoftReference covers this path too.

### 3.2 Belts (`trackBeltSegment` → `TrackBelt`, and `TrackBeltSegmentArray` spare links) [code]

- **Slots:** `segmentMeshLoadRequest` 0xE8, `segmentAltMeshLoadRequest` 0xF0, `segmentMaterialLoadRequest`
  0xF8 (read by `get_RequestedAssetLoaded` 0x18209A980). All three are requested in `TrackBelt.TrackBuild`. An
  empty `alternatingMeshGuid` counts as loaded.
- **Callbacks:**
  - `OnBeltSegmentMeshLoaded` 0x18209BAA0: `segmentLODs (0x108) = e.Asset?.LODs`.
  - `OnAltSegmentMeshLoaded` 0x18209BB20: `segmentAltLODs (0x110) = e.Asset?.LODs`.
  - `OnBeltSegmentMaterialLoaded` 0x18209BBA0: `segmentMaterial (0x100) = e.Asset`.

  Each callback tail-jumps to `OnBeltSegmentAssetLoaded` 0x18209BC00. When all three have arrived, that calls
  `BeltBlueprint.GetModelInfo` and then `ExecuteBeltBuild` 0x18209C3C0.

  The belt reads **only LODs**. ShadowProxy, InteractionMesh and DamageModelMesh are unused (the belt collider
  comes from `segmentDimensions`, and the far belt from a procedural `minDetailBeltMesh`).
- **`CreateBeltRenderer` 0x18209D400:**
  - **Editor** (`editorModels`): `new TrackBeltRenderer(...)` with `segmentLODs`, one MeshFilter per link.
  - **Battle:** `lods = new Mesh[][] { segmentLODs }`, or `{ segmentLODs, segmentAltLODs }` when the alternate
    exists. Then `SegmentModelInfo { lods, material = segmentMaterial.Material (VehicleMaterial+0x10),
    localScale }` → `ITrackBeltRendererFactory.Instance.Create(...)`.
- **`TrackBeltInstancedRenderer`:**
  - **ctor** 0x181CFFDB0:
    - `material` 0x40 = the **same** Material object (no copy yet);
    - `lods` 0x48;
    - `variantCount` 0x51 = `lods.Length`;
    - `lodCount` 0x50 = `lods[0].Length`;
    - culling bounds come from each variant's LOD0 bounds.
  - **`EnsureBuffers`** 0x181D010D0 (from `Update`), per variant:
    - `new Material(this.material)`;
    - `new LocalKeyword(shader, <literal>)` [guess: `_SPROCKET_INSTANCING`];
    - `CopyPropertiesFromMaterial(this.material)`;
    - indirect args from `GetIndexCount(0)` of the variant's mesh.

    Then `Graphics.RenderMeshIndirect` in `LateUpdate` 0x181D00B80.

  So **the instanced copies are made from `VehicleMaterial.Material`, and our textures must be on that material.**
  They are, because they come from our config's maps. **Only submesh 0 is drawn**, so link meshes must have exactly
  one submesh. `GetMeshForLOD(variant, lod)` 0x181D01A50 indexes `lods[variant][lod]`, so **the alternate link
  needs at least as many LODs as the main link**; keep them equal.
- **Left belt:** moved, not mirrored (`research-sides.md`). The mirrored-mesh plan for asymmetric links can now
  be done cleanly. Register a second, mirrored `VehicleMesh` under its own GUID. Choosing it per side still needs
  a hook, because the side is decided after the GUID is requested. Candidates:
  - a prefix on `TrackBelt.ExecuteBeltBuild` that swaps `segmentLODs`/`segmentAltLODs` (0x108/0x110) for the
    mirrored arrays when `buildFlags` (+0x1CC) == Left;
  - or a postfix on `OnBeltSegmentAssetLoaded`.
- **Spare links** (`TrackBeltSegmentArray` → `TrackBeltModelLoader`): `SetModelInfo(meshGuid, materialGuid)`
  0x18209EF90 runs through the same slots. `ApplyModels` 0x18209FD20 reads the slot's `Asset` → `SetMesh`. It is
  covered.

### 3.3 Mesh requirements

| Item | Wheels | Links | Basis |
|---|---|---|---|
| LOD count | 3 (LOD0, LOD1, LOD2; LOD2 is a shared 36-vertex hexagonal "Roadwheel_LOD2") | 2 (LOD0, LOD1) | [mesh] ChiHe road wheel, Comet sprocket, centred link; Sherman link per `research-link-frame.md` |
| Shadow proxy | yes (`*_ShadowProxy`, roughly LOD1 detail) | the bundle has `*_Shadow`, but the belt path never reads it | [mesh] + [code] |
| Interaction mesh | yes, low-poly convex (`Roadwheel_Collider`, 66 vertices) | not read | [mesh] + [code] |
| Submeshes | 1 | 1 (only submesh 0 is drawn instanced) | [mesh] + [code] |
| Readable | required (CombineMeshes; `vertices`/`triangles` of the interaction mesh) | keep readable [guess: the editor renderer and spare-link SetMesh do not need it] | [code] |
| Vertex attributes | POSITION, NORMAL, TANGENT (xyzw), TEXCOORD0 | same | [code] VehicleLit vertex shader input signatures (shx dump): main passes read POSITION, NORMAL, TANGENT, TEXCOORD0; TEXCOORD1/2 appear only in some passes [guess: meta/lightmap]; TEXCOORD4 appears in some [guess: HDRP motion vectors, generated by Unity] |
| Frame (vanilla) | unit diameter (±0.5 in X/Y), axle along Z, width 0.2 from z = 0 to z ≈ 0.2 | width ±0.5 in X, inner face y = 0, length centred on z | [mesh] LOD0 bounds |

- Compute tangents (`RecalculateTangents` or our own), because VehicleLit uses a normal map.
- LOD selection inside `IVehicleModel` (`SetLODCount`, a byte `lodMask`) allows up to 8 LODs [guess, from the
  engine research]. Matching the vanilla counts (3 and 2) is the safe choice.
- When `CombineArray` merges several high-poly wheels, the merged mesh can pass 65,535 vertices. Unity's
  `CombineMeshes` should switch to 32-bit indices [guess: not checked]. Keep LOD0 wheel vertex counts in the
  vanilla range (1,230 for ChiHe and 3,364 for the Comet sprocket).

## 4. Fallback: GUID alias plus late swap in the consumers

Use this if `CreateCompletedOperation<IVehicleMesh>` cannot be called through interop, or if the primed
SoftReference misbehaves.

1. **Alias.** Prefix `SoftReferenceFactory.Create` (same patch point) with `ref string guid`: replace our GUID
   with a vanilla stand-in GUID of the same kind (for example the ChiHe road-wheel mesh
   `024246fb…` / material `d95aee50…`). Addressables then loads a real asset and every lifecycle step is vanilla.
   The slot keeps **our** string in `loadingAssetLocator` (+0x30) and `loadedAssetLocator` (+0x28).
   `OnLoadComplete` copies loading → loaded **before** it raises `LoadedAssetChanged`.
2. **Swap after load.** Use the medium-sized "all assets arrived" methods, not the 0x60–0x80-byte per-asset
   callbacks:
   - prefix `WheelArray.OnWheelAssetLoaded` 0x182091750;
   - prefix `TrackBelt.OnBeltSegmentAssetLoaded` 0x18209BC00.

   Both have a `push`/`sub rsp`/`cmp byte ptr` prologue, with the first short jump at +0x10, after the 14 patched
   bytes.

   If `wheelMeshLoader.loadedAssetLocator` (or the belt's three slots at 0xE8/0xF0/0xF8, +0x28) is one of our
   GUIDs:
   - overwrite `wheelLODs`/`wheelShadowProxy`/`0x110`/`0x118`, or `segmentLODs`/`segmentAltLODs`, with ours;
   - set our four textures on `wheelMaterialInstance.Material` / `segmentMaterial.Material`. These are per-request
     `VehicleMaterial`s made by `CreateMaterial`, so editing them does not touch other parts [guess: per request,
     not cached per vehicle; check that two different parts never share one].
3. **Limits.** `SpareWheel` and `TrackBeltModelLoader` (spare links) read `slot.Asset` directly and would still
   show the stand-in. Covering them needs more patches (`SpareWheel.OnAssetLoaded` 0x1820673C0,
   `TrackBeltModelLoader.ApplyModels` 0x18209FD20). Also, `OnWheelMeshLoaded` already ran with the stand-in mesh,
   so anything it set beyond those fields must be redone.

## 5. Rejected options

- **Our own Addressables locator and provider** (`ResourceLocationMap` + `ResourceLocationBase` +
  `Addressables.AddResourceLocator`, plus a `ResourceProviderBase` subclass injected with ClassInjector that calls
  `ProvideHandle.Complete<T>`). It is possible in principle, but needs an injected override of an abstract method
  that takes a struct, plus generic struct calls. It has many more moving parts than §2 and gives nothing extra.
- **A real Addressables catalog and bundle built in Unity 6000.3.21f1** (`Addressables.LoadContentCatalogAsync`).
  It cannot carry runtime-built meshes, and needs a stub `VehicleMesh` script matching the game's assembly and
  type. It is only of interest for static assets.
- **Patching the generic loaders** (`AssetLoadSlot<T>`, `AssetLoadRequest<T>`, `SoftReference.Load<T>`/
  `GetLoadedAsset<T>`): these are shared `__Canon` bodies, so one detour hits every T.
- **`AssetConversionLookup`**: it maps GUID → GUID only, and no callers were found.
- **The per-asset callbacks** (`OnBeltSegmentMaterialLoaded` 0x60 bytes, `OnBeltSegmentMeshLoaded` and
  `OnAltSegmentMeshLoaded` 0x80 bytes, `OnWheelMeshLoaded`): these are small. Only patch them if the
  "all assets arrived" methods do not suffice.

## 6. Risks

1. **The T must match exactly.** If any code loads one of our GUIDs with a different T (for example
   `VehicleAssetCreation.Load<VehicleMesh>` or `<UnityEngine.Object>` through `PartComponentDefinition.GetReference`),
   the class check in `SoftReference.Load<T>` fails [guess: InvalidCast → the request faults]. All slot paths found
   use `IVehicleMesh` / `IVehicleMaterialFactory`. Log every primed GUID together with the request type the first
   time, if that is possible.
2. **Thread.** `SoftReferenceFactory.Create` is also reached from `PartComponentDefinition.GetReference` and the
   blueprint copier. If any of those run off the main thread, `Acquire()` (a non-atomic reference-count
   increment) could race with a main-thread release. Mitigations: build every base op on the main thread, and
   check `Thread.CurrentThread` in the postfix and log off-thread hits.
3. **Unload of unused assets.** Runtime ScriptableObjects, Meshes and Texture2Ds that no scene object references
   can be destroyed by `Resources.UnloadUnusedAssets` on scene changes. Set `HideFlags.DontUnloadUnusedAsset` on
   all of them.
4. **Interop object creation.** `new VehicleMesh()` from interop makes a managed IL2CPP object with no native
   Unity object behind it. Always use `ScriptableObject.CreateInstance`.
5. **Validation of GUIDs at part registration** [unknown]. Nothing found checks that `meshGuid` exists in a
   catalog, but `PartDefinitionIO` and the designer part list were not traced for that.
6. **Shared meshes.** Combined wheel meshes are cached by source mesh identity (`TrackSharedResources`). Mutating
   our meshes after use corrupts every axle that uses them.
7. **Hook coverage.** Any game code that calls `Addressables.LoadAssetAsync(guid)` directly, bypassing
   `SoftReference`, would not see our assets. None was found on the wheel and belt paths, but no full search of
   Addressables callers was done.

## 7. Not confirmed

- That `ResourceManager.CreateCompletedOperation<IVehicleMesh>` / `<IVehicleMaterialFactory>` can be called
  through Il2CppInterop. Unity 6 uses full generic sharing, so it should work [guess]. Test this first; it decides
  between §2 and §4.
- The vtable slots: AssetReference +0x248 = `RuntimeKeyIsValid` and +0x258 = `ReleaseAsset` [guess from call
  context].
- Who triggers `Vehicle.ExecuteLoadAsyncVoid` and the batch load (no direct call site found).
- The keyword literal used by `TrackBeltInstancedRenderer.EnsureBuffers` (assumed `_SPROCKET_INSTANCING`), and
  whether the instanced copies are refreshed when the vehicle's paint processor later changes
  `VehicleMaterial.Material` (vanilla behaviour either way).
- What `VehicleMaterialFlags.CustomShader` (0x10) changes downstream, and the flags and slot of vanilla
  wheel and link configs, and whether they use `materialSource` (read them at runtime).
- The texture format and channel layout the game's normal maps use (BC5 / DXT5nm / plain RGB). Match the
  stand-in's `normalMap.format` and its import settings (sRGB off for ARM, normal and DPM).
- Whether `CombineMeshes` switches to 32-bit indices on its own for large merged wheel meshes.
- Whether vanilla `damageModelMesh` is set on wheel and link `VehicleMesh` assets (no separate mesh appears in
  the bundles; it may be null or the collider).
