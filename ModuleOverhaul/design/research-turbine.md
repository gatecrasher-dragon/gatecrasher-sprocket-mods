# Turbine engine: research (editor entry, model, sound, saving)

Static analysis only (game build Unity 6000.3.21f1, IL2CPP). This extends research-powertrain.md §1 (blueprint, engine models, behaviour, torque table) and §6 (editor, Save/Load pattern). Facts already listed there are not repeated.

Offsets of reference-type fields include the 0x10 IL2CPP header. Struct offsets are from the start of the struct data and are marked "struct". The VAs are GameAssembly.dll addresses.

**Goal.** The engine editor's layout dropdown gets a fourth entry, "Turbine". When it is picked, the cylinder-count row is replaced by an arrangement choice, "Transaxial" / "Coaxial". The arrangement changes only the model and the sound.

**Short answer.**
- Do not add an `EngineLayout` value. A turbine is a **vanilla Inline engine underneath**, plus a mod key on the `EngineBlueprint`.
- The dropdown entry is an extra *name* in the editor's name list, handled by three patches: the editor ctor, `DynamicGUILayout.Dropdown` and `SetEngineLayoutRevertable`.
- The cylinder row is skipped in a `DynamicGUILayout.Step` prefix, which draws the arrangement dropdown in its place.
- The model is replaced by overwriting the **contents** of the generator's own output meshes after `CombustionEngineModel.BuildMeshes`.
- The sound is replaced by writing the `EngineAudioController` fields after `EngineFXAssemblyStage.Execute`.

---

## 1. Editor

### 1.1 Types and fields

`Sprocket.Vehicles.Engines.Editor.CombustionEngineComponentEditor` (VehicleComponentEditor&lt;CombustionEngine&gt;):

| Off | Field |
|---|---|
| static +0x0 | `EngineLayoutOption[] EngineLayoutOptions` |
| static +0x8 | `string[] PresetNames` |
| static +0x10 | `bool visible` (header foldout state) |
| 0x28 | (base) the target `CombustionEngine` component |
| 0x50 | `EngineLayoutOption[] AvailableLayoutOptions` (tech-filtered) |
| 0x58 | `List<string> availableLayoutOptionNames` (the dropdown's option list) |
| 0x60 | `EngineBlueprint blueprint` |
| 0x68 | `EngineProperties properties` |
| 0x70 | `EnginePropertyDrawer propertyDrawer` |
| 0x78 | `EngineDesignerText text` |
| 0x80 | `IReadOnlyTech tech` (from the component, `CombustionEngine+0xF0`) |
| 0x88 | `PageHandler pages` |
| 0x90 | `bool imperial` |
| 0x98 | `Page basic` |
| 0xA0 | `Page advanced` |
| 0xA8 | `EnginePower.Category powerCategory` |
| 0xB8 | `EnginePower.Category[] powerStatusCategories` |
| 0xC0 | `EngineBlueprint[] presets` |
| 0xC8 | `IVehicleComponentEditorGateway gateway` |

**`EngineLayoutOption`** is a struct (array stride 0x18, element data from array +0x20). Struct fields: `TechName` +0x0, `LocalizedName` +0x8, `Layout` +0x10.

The static array is built in `.cctor` 0x181DA8DE0 in the order **Inline (2), V (1), Radial (3)**. The tech names equal the Technology JSON types `inlineEngineLayout` (dated 1914.01.01), `vEngineLayout` and `radialEngineLayout` (`StreamingAssets\Technology\*EngineLayouts.json`).

**`EngineLayoutPropertySettings`** is a struct: `CylindersPerSegment` +0, `MinCylinderCount` +1, `MaxCylinderCount` +2.

`ExtractPropertySettings(EngineModelDefinition)` 0x181DA7340 is a leaf. It returns {def.cylindersPerSegment, def.cylindersPerSegment, def.maxCylinderCount}, or {1, 1, 255} when there is no definition. **The minimum cylinder count is cylindersPerSegment** (Inline 1, V 2, Radial 1). The maximums are Inline 12, V 24, Radial 9.

`Sprocket.Engines.Editor.EngineProperties` adds these fields to research-powertrain §6:
- `Name` 0x38
- `cylinderCount` 0x40
- `cylinderVolume` 0x48
- `cost` 0x78
- `TechMaxCylinderCount` (int) 0xB0
- `referenceMass` 0xC0

`Properties.FloatProperty` fields: `min` 0x58, `max` 0x5C, `softMin` 0x60, `softMax` 0x64, `step` 0x68, `flags` 0xA0. The base `Property` has `name` 0x10 and `PropertyChanged` 0x28. **There is no visibility flag**, so a row cannot be hidden by data.

`EnginePropertyDrawer` fields:
- `properties` 0x10
- `text` 0x18
- `imperial` 0x20
- `powertrainInfoProperties` 0x28
- `cylinderEditExpanded` 0x30, `rpmEditExpanded` 0x31, `powerPreviewExpanded` 0x32

### 1.2 How the layout dropdown is built (ctor 0x181DA65C0)

`.ctor(CombustionEngine target, IVehicleComponentEditorGateway gateway, EngineDesignerText text)`:
1. It reads `blueprint = target.blueprintSlot(0xD8).Blueprint` and stores it at 0x60.
2. It builds `EngineProperties` with the settings from `target.builtLayoutDef` (0xF8), then `EnginePropertyDrawer` and the pages. The advanced or basic page comes from PlayerPrefs `AdvancedEngineDesignKey`. It also generates 6 presets.
3. It creates the temporary list `List<EngineLayoutOption>` and the list `availableLayoutOptionNames` (0x58).
4. It gets the tech frame from the gateway: gateway iface slot 0 → slot 3 → `ITechFrame`.
5. For each static `EngineLayoutOption`: if `ITechFrame.TryGetTech(option.TechName, out _)` succeeds, it adds the option to the temporary list and its `LocalizedName` to `availableLayoutOptionNames`.
6. `AvailableLayoutOptions` (0x50) = list.ToArray().

### 1.3 How the dropdown is drawn and applied

`OnGUI(IGUILayout)` 0x181DA76F0 draws, in order:
1. `BeginDropdown(header, static visible, …)`.
2. The Name `InputField(properties.Name, save, load)` (the delegates are `_OnGUI_b__27_1` / `_b__27_2`).
3. **The layout dropdown.** The selected index is computed **inline**: the first `i` with `AvailableLayoutOptions[i].Layout == blueprint.EngineLayout`, else −1. This is the same code as `GetLayoutIndex` 0x181DA76A0, but that method is *not called*, so patching it does nothing.

   It then calls `IGUIElementDrawer.Dropdown(text label, availableLayoutOptionNames, index, new UnityAction<int>(this.SetEngineLayoutRevertable), …)`. The concrete implementation is `DynamicGUI.DynamicGUILayout.Dropdown` 0x1806ABD00.
4. `pages.DisplayPageSelection(layout)`.
5. One of two pages:
   - **Advanced page** (`pages.active == advanced`): `propertyDrawer.OnGUI(layout)` 0x181DA60C0.
   - **Basic page** (if presets exist):
     - the power category label;
     - the label `string.Format(fmt, blueprint.EngineLitres, blueprint.CylinderCount)` (the litres-and-cylinders line);
     - `DrawPresetSelection` 0x181DA8300;
     - `propertyDrawer.DisplayPhysical` 0x181DA5EF0;
     - `powertrainInfoProperties.OnGUI`.
6. `EndDropdown`.

`SetEngineLayoutRevertable(int layout)` 0x181DA7370 (the argument is the **index into AvailableLayoutOptions**, not an enum):
- `DisplayClass25_0 { targetLayout = AvailableLayoutOptions[index].Layout` (bounds-checked: an out-of-range index throws), `currentLayout = bp.EngineLayout, initialCylinderCount = bp.CylinderCount }`.
- `component.TryGetModelDefinition(targetLayout, out targetDef)`.
- It builds an `Operations.Operation` with two delegates and runs it through the gateway (iface slot 0 → slot 3 → executor):
  - Execute `<SetEngineLayoutRevertable>b__0` 0x181DA93E0:
    1. `bp.EngineLayout = target`;
    2. `count -= count % def.cylindersPerSegment`;
    3. clamp to [cylindersPerSegment, maxCylinderCount];
    4. `bp.MarkModified()`; returns 3.
  - Undo `b__1` 0x181DA9470: restores the layout and the count, then `MarkModified()`.
- `Blueprint.MarkModified` 0x181CC1CD0 raises the event. The component rebuilds (`CombustionEngine.Build` → `BuildEngineBlueprint`), then `OnComponentRebuilt` 0x181DA7280 → `EngineProperties.SyncDependentValues` 0x181DA4E30 with `ExtractPropertySettings(builtLayoutDef)`.

### 1.4 How the cylinder-count row is drawn

**Advanced page only**: `EnginePropertyDrawer.OnGUI` 0x181DA60C0. The basic page has no cylinder control; it only shows the litres-and-cylinders label and the presets.

1. `DisplayPhysical` (mass 0x70, cost 0x78, with icons).
2. `BeginDropdown(text+0x38 header, cylinderEditExpanded 0x30, …)` — the cylinders section:
   - **`Step(properties.cylinderCount)`**, IGUIElementDrawer slot 0x1F → `DynamicGUILayout.Step` 0x1806AC8C0. This is the cylinder-count row.
   - `Float(properties.cylinderVolume)` (slot 0x19, the per-cylinder displacement row);
   - `Readonly(torque 0x80)`, `Readonly(inertia 0x88)` (slot 0x1C);
   - `EndDropdown`.
3. RPM section (header text+0x30, expanded 0x31):
   - `Readonly(maxSafeRPM 0x90)`, `Readonly(idleRPM 0x50)`;
   - revLimit 0xA8: Readonly, or Float when overrideLimiter is set;
   - `Float(upshift 0x60)`, `Float(downshift 0x58)`;
   - `Bool(overrideLimiter 0xB8)`.
4. Power preview section (header text+0xF0, expanded 0x32): `Float(powerDisplayRPM 0x68)`, `Readonly(powerOutput 0x98)`, `Readonly(specificPower 0xA0)`.
5. `powertrainInfoProperties.OnGUI`.

**Slots.** The IGUIElementDrawer slot is the method index + 4 (the 2 properties' get/set come first): Float = 0x19, Readonly = 0x1C, Step = 0x1F.

**Limits of the row** (`SyncDependentValues` 0x181DA4E30, from the settings struct):
- `cylinderCount.min (0x58) = MinCylinderCount`;
- `max (0x5C) = min(TechMaxCylinderCount 0xB0, MaxCylinderCount)`;
- `step (0x68) = CylindersPerSegment`.

Each change raises PropertyChanged (Limit / Meta).

### 1.5 Adding "Turbine" without a new enum value

`EngineBlueprint.Save` writes the layout as `Enum.ToString()` ("Inline", "V", "Radial"). `LoadV0` reads it with `Enum.TryParse` and defaults to V (1). A value 4 would be saved as "4", and every other layout-keyed lookup would miss it:
- `layoutModelGuids`;
- `TryGetModelDefinition`;
- `GetLayoutKey` (throws `NotImplementedException`);
- `CombustionEngineModel.Generate`, which branches on `EngineLayout == 3`.

So:

- **Data.** A turbine is `EngineLayout = Inline (2)` with a fixed underlying `CylinderCount`, plus the mod key (§4).
- **The entry.** Postfix the **ctor** 0x181DA65C0 and append `"Turbine"` to `availableLayoutOptionNames` (0x58) **only**.
  - Do **not** touch `AvailableLayoutOptions` (0x50). Index → layout lookups stay valid for the vanilla entries, and the turbine index is simply `AvailableLayoutOptions.Length`.
  - Gate the entry yourself in the same postfix. Either reach the tech frame as the ctor does (`ITechFrame.TryGetTech` / `Date`), or check `CombustionEngine.EngineTech`. The vanilla gate is "the tech exists in the frame", so a date check or a required tech name both fit.
- **The selected index.** OnGUI computes it inline from `bp.EngineLayout`, so a turbine would show "Inline". Fix it in two patches:
  1. Prefix and postfix `CombustionEngineComponentEditor.OnGUI` 0x181DA76F0 to set and clear a static `Current` editor. Use a finalizer or try/finally.
  2. Prefix `DynamicGUILayout.Dropdown(string, IReadOnlyList<string> options, int selected, UnityAction<int>, string)` 0x1806ABD00 with `ref int selected`: when `Current != null && options.Pointer == Current.availableLayoutOptionNames.Pointer && IsTurbine(Current.blueprint)`, set `selected = Current.AvailableLayoutOptions.Length`.

  No blueprint field is ever written for display.
- **Applying.** Prefix `SetEngineLayoutRevertable(int layout)` 0x181DA7370:
  - `layout == AvailableLayoutOptions.Length` (Turbine): set the mod settings (turbine on, arrangement default Transaxial). Write `bp.EngineLayout = 2` and `bp.CylinderCount = <underlying count>` (§4.2), call `bp.MarkModified()`, and **return false**. The vanilla body would throw on the out-of-range index.
  - Otherwise: clear the turbine flag if it was set, and **return true** so the vanilla undoable operation runs. It always calls MarkModified, so the component and stats rebuild.
  - **Undo.** Vanilla undo restores the layout and count only, not the mod key.
    - To make the Turbine pick undoable, build an `Operations.Operation` like `DisplayClass25_0` does (execute and undo delegates, run through the gateway executor), with execute/undo writing the mod key and the two fields.
    - Otherwise accept that Turbine selection is not undoable. Undoing a later vanilla layout change does not restore turbine mode either.
- **Hiding the cylinder row.** Prefix `DynamicGUILayout.Step(FloatProperty prop)` 0x1806AC8C0. When `Current != null && prop.Pointer == Current.properties.cylinderCount.Pointer && IsTurbine(Current.blueprint)`:
  - draw `__instance.Dropdown("Arrangement", ["Transaxial", "Coaxial"], index, onSelect, null)`;
  - return false.

  `onSelect` writes the mod key and calls `bp.MarkModified()`, so the model rebuilds.
  - The row stays inside the vanilla cylinders foldout, followed by the displacement row (`cylinderVolume`). For a turbine that row is the turbine's size and power control (see §2.6), unless the design says otherwise.
  - `Step` is 30 instructions, the same shape as `DynamicGUILayout.Float` 0x1806AC570, which AmmoOverhaul already patches without trouble. Keep the prefix to a pointer compare.
- **Alternative to the Step patch.** Prefix `EnginePropertyDrawer.OnGUI` 0x181DA60C0 (large) and, for turbines, draw the whole advanced page yourself and return false. All the pieces are public: `DisplayPhysical`, the properties, `text`, the expanded flags, `powertrainInfoProperties.OnGUI`. This is more code but gives full control, for example a "Turbine" header in place of "Cylinders".
- **Basic page.**
  - The litres-and-cylinders label still shows the underlying count. Change it only by replacing `CombustionEngineComponentEditor.OnGUI` (prefix, return false, redraw); the label is a `string.Format` inline.
  - A preset click calls `LoadBlueprint` 0x181DA8100 → `Blueprint.Copy(preset, bp)` 0x181CC1DD0 → `SaveInternal` / `LoadInternal` through `BlueprintCopier`. The Load postfix sees no key there and must **clear** turbine mode, as `Drivetrain.Set` does. Presets are piston engines.
- **Stats.** Postfix `EngineProperties.SyncDependentValues` 0x181DA4E30 (large, main thread) to correct any displayed row. The `EngineBlueprint` getter postfixes from research-powertrain cover mass, torque, rpm and inertia anyway. `SyncDependentValues` writes the cylinder limits there too; they are harmless while the row is hidden.

The pattern is the same as `ModuleOverhaul\Drivetrain.cs`: `IGUIElementDrawer.Dropdown` with a cached Il2Cpp `IReadOnlyList<string>` and cached `UnityAction<int>` delegates.

---

## 2. Model

### 2.1 How the definition is picked

- `CombustionEngine.layoutModelGuids` is a static `Dictionary<EngineLayout,string>` (statics +0x0), filled in `.cctor` 0x181D9DBF0. It maps to the engineModel **part GUIDs**:
  - Inline → 444e964d-d057-48c5-aca9-f23af03e78eb;
  - V → 87c9e7e9-ad66-4e44-928b-f68ce389dc0f;
  - Radial → 3f58e923-84df-4adb-98b8-b17c3a3696ca.
- `TryGetModelDefinition(EngineLayout, out EngineModelDefinition)` 0x181D9BC80 looks up the guid, then calls the part provider at `component+0x28 → +0x48`: generic iface slot 0x1B, `TryGet<EngineModelDefinition>(guid, out def)`.
- `EngineModelDefinition` fields:

| Off | Field |
|---|---|
| 0x10 | `Layout` |
| 0x18 | `materialGuid` |
| 0x20 | `cylinderSegmentMeshGuid` |
| 0x28 | `startMeshGuid` |
| 0x30 | `outputMeshGuid` |
| 0x38 | `baseCylinderCount` |
| 0x3C | `cylindersPerSegment` |
| 0x40 | `maxCylinderCount` |
| 0x44 | `cylinderDisplacement` |
| 0x48 | `startSegmentLength` |
| 0x4C | `cylinderSegmentLength` |
| 0x50 | `outputSegmentLength` |
| 0x54 | `outputSideOffset` |
| 0x58 | `outputForwardOffset` |
| 0x5C | `outputHeightOffset` |
| 0x60 | `centreOfMassHeight` |

  - `GetLength(n)` 0x181DA27E0 = n · cylSegLen + startLen + outputLen.
  - `GetCylinderSegmentCount(count)` 0x181DA2800 = min((count − base) / perSegment, maxCylinderCount).
  - Both are leaves.

### 2.2 CombustionEngine build path

`CombustionEngine` fields:

| Off | Field |
|---|---|
| 0xD0 | `behaviour` |
| 0xD8 | `blueprintSlot` |
| 0xE0 | `powertrainNode` |
| 0xE8 | `modelGenerator` (ICombustionEngineModelGenerator) |
| 0xF0 | `tech` |
| 0xF8 | `builtLayoutDef` |
| 0x100 | `model` (IVehicleModel) |
| 0x108 | `materialRequest` |
| 0x110 | `meshesBuilt` |
| 0x111 | `materialsLoaded` |
| 0x114 | `builtLayout` |
| 0x118 | `meshCollider` (IVehicleMeshCollider) |
| 0x120 | `OutputPortID` |

The base `VehicleComponent` keeps the mass at 0xBC and the centre of mass at 0xC0.

- `Initiate` 0x181D9B970:
  1. blueprint slot;
  2. `ApplyDefaultTechValues` / `SyncBlueprintTech`;
  3. `model = VehicleAssetCreation.InstantiateVehicleModel(this, transform, …)`;
  4. `meshCollider = VehicleColliders.NewMeshCollider(…)`.
- `Build` 0x181D9CC70 tail-jumps to `BuildEngineBlueprint(IEngineBlueprint)` 0x181D9CCF0 (large, main thread):
  1. If `bp.EngineLayout != builtLayout`:
     - `TryGetModelDefinition`;
     - release the old generator and hide the model;
     - `modelGenerator = new CombustionEngineModel(def)` and `Built += OnModelMeshesBuilt`;
     - `materialRequest = VehicleAssetCreation.RequestMaterialLoad(this, def.materialGuid)` and `+= OnMaterialLoaded`;
     - `builtLayoutDef = def`, `builtLayout = layout`.
  2. `SetMass(bp.Mass)` (iface slot 0x12, the patched getter).
  3. `modelGenerator.Generate(new EngineModelBlueprint{count, volume, layout, Flipped = component flags & 0x800}, this as IEngineModelAssetLoader)`.
  4. The model transform localScale is (−1,1,1) when flipped, else 1.
  5. If there is a `powertrainNode` and `OutputPortID != −1`: the node's port position is set from `modelGenerator.OutputLocalPosition` (iface slot 5 → node slot 6). Then the exhaust/powertrain info is sent to the node (slot 7).
  6. `SetCost` ×2; `+0xBC = GetMass`; `+0xC0 = CalculateCenterOfMass_LocalSpace()` 0x181D9DAB0 (from `modelGenerator.LocalCentreOfMass`).
- Mesh loading. `IEngineModelAssetLoader.LoadMesh(guid)` 0x181D9DA30 tail-jumps to `VehicleAssetCreation.RequestLoad<IVehicleMesh>(component, guid, ct)`.
  - The mesh and material GUIDs are **Unity asset GUIDs** (32 hex digits) in the game's asset database. Materials go through `RequestMaterialLoad(component, guid)` → `VehicleMaterial`.
  - There is no registration API for mod meshes.
  - Neither mod registers assets: AmmoOverhaul and ModuleOverhaul build `UnityEngine.Mesh` in code (the Prerender shared art code, the `BreechModels.ModelFor` pattern).

### 2.3 CombustionEngineModel

`CombustionEngineModel` fields:

| Off | Field |
|---|---|
| 0x10 | `definition` |
| 0x18 | `offset` (Vector3) |
| 0x24 | `scale` |
| 0x28 | `outputLocalPosition` |
| 0x34 | `builtMeshHash` |
| 0x38 | `outputLODs` (Mesh[]) |
| 0x40 | `outputShadow` |
| 0x48 | `outputCollisionMesh` |
| 0x50 | `meshInstances` (EngineMeshInstance[], stride 0x48: request + Matrix4x4) |
| 0x58 | `transformMatrix` |
| 0x98 / 0xA0 / 0xA8 | start / segment / output mesh requests |
| 0xB0 | `Built` (Action) |

`Generate(ref EngineModelBlueprint, loader)` 0x181D9E510:
1. `hash = GetMeshRebuildHashCode()`.
2. `scale = (volume / def.cylinderDisplacement)^(1/3)`.
3. `segments = min((count − base) / perSegment, maxCylinderCount)`.
4. `LoadAssets(loader)` 0x181D9E2F0 (requests the three meshes once).
5. If the hash changed, rebuild `meshInstances`:
   - **non-radial:** start + N segments + output, stacked along z by the segment lengths;
   - **`EngineLayout == 3` (radial):** start + N segments rotated by 360°/N around the axis.
6. `outputLocalPosition` from outputSide / Forward / HeightOffset × scale; the side is negated when Flipped.
7. `offset` centres the stack (z = −0.5 · length · scale).
8. `transformMatrix = TRS(offset, I, scale)`.
9. If `AllAssetsLoaded`: `BuildMeshes(meshInstances)`, then `Built(this, new Output{outputLODs, outputShadow, outputCollisionMesh})`.
10. `builtMeshHash = hash`.

Other methods:
- `GenerateMesh` 0x181D9F0E0, reached from `OnAssetLoadCompleted` 0x181D9E4E0 when assets arrive later: `BuildMeshes` + `Built`. It is the same tail as `Generate`.
- `BuildMeshes(EngineMeshInstance[])` 0x181D9F150 (large):
  - It reads the LOD count from each `IVehicleMesh` (at most 8).
  - It `CombineMeshes` each LOD into the **existing** `outputLODs[i]` Mesh objects. Missing ones are created; extras are destroyed with `Object.Destroy` when the LOD count shrinks.
  - It does the same for `outputShadow` and `outputCollisionMesh`.
  - Output meshes are in **final engine-local metres**: instance matrix × transformMatrix, scale included.
- `get_LocalCentreOfMass` 0x181D9E1E0 (leaf) = (0, def.centreOfMassHeight · scale, 0).

`CombustionEngine.OnModelMeshesBuilt(generator, EngineModelOutputMeshes)` 0x181D9D850:
1. `model.SetMesh(LODs)`;
2. `model.SetShadowProxy(shadow)`;
3. `meshCollider.SetMesh(collision.vertices, collision.triangles)`;
4. `meshesBuilt = 1`;
5. the part context is notified (iface slot 0x26, flag 0x200);
6. `model.SetVisible(meshesBuilt && materialsLoaded)`.

`BuildDamageModelColliders` 0x181D9C2E0 reads `modelGenerator.Output.CollisionMesh` again (vertices/triangles × transform). So the **collider and the damage hull both come from the generator's collision mesh**.

### 2.4 Options for the turbine look

- **(a) A code-built engineModel definition** (part JSON registered like `Parts.Json` / `PartDatabasePatch`). **Not usable for new geometry.**
  - Its mesh GUIDs must be assets in the game's database.
  - Its `layout` key must be inline / v / radial (`GetLayoutKey` throws on anything else).
  - Selection is keyed by `EngineLayout` through `layoutModelGuids`.

  It can only restack vanilla segment meshes.
- **(b) Swap the generated meshes — recommended.** Postfix `CombustionEngineModel.BuildMeshes` 0x181D9F150. When this generator belongs to a turbine engine, **overwrite the contents** of `outputLODs[i]`, `outputShadow` and `outputCollisionMesh` in place: `Clear()` + `SetVertices` / `SetNormals` / `SetUVs` / `SetTriangles` / `RecalculateBounds`, with geometry from a code-built turbine mesh.
  - Do **not** put mod-owned Mesh objects into those fields. The next `BuildMeshes` combines vanilla geometry into whatever objects are there (it would overwrite a cached mod mesh) or destroys extras.
  - Both build paths (`Generate`, `GenerateMesh`) read the fields right after `BuildMeshes`. So `OnModelMeshesBuilt` (renderer + shadow + collider), the damage-model colliders and the vehicle bounds all get the turbine shape. Selection highlight, internal view, decals and LODs all keep working because the vanilla `IVehicleModel` renders it.
  - The flipped (−1,1,1) transform still mirrors it.
  - To map a generator to its engine:
    - record the engine in a prefix on `CombustionEngine.BuildEngineBlueprint` (static "building" engine, cleared in a finalizer);
    - store `generator.Pointer → engine` (and the turbine settings) in a dictionary;
    - read the dictionary in the `BuildMeshes` postfix, because the asset-completion path runs later, outside `BuildEngineBlueprint`.
  - Arrangement changes do not change `GetMeshRebuildHashCode`, but `BuildMeshes` runs on every `Generate` (assets loaded), so a `MarkModified` re-applies the shape.
  - **Output port.** Postfix `CombustionEngineModel.Generate` 0x181D9E510 and write `outputLocalPosition` (0x28). `BuildEngineBlueprint` reads it after `Generate` returns. Transaxial puts the output at one side of the engine; Coaxial puts it at an end.
  - **Centre of mass.** Postfix `CombustionEngine.CalculateCenterOfMass_LocalSpace` 0x181D9DAB0 (medium; `ref Vector3 __result`).
- **(c) Overlay a renderer**: the AmmoOverhaul breech pattern (child GameObject with MeshFilter + MeshRenderer, vanilla renderers `forceRenderingOff`, layer and renderingLayerMask copied).
  - It works, but highlight, x-ray and damage looks must be followed by hand.
  - The collider still needs `meshCollider.SetMesh` and the damage hull still uses the vanilla mesh.

  Prefer (b).
- **Material.** `IVehicleModel` gets one `VehicleMaterial` from `def.materialGuid` (the Inline engine material when the underlying layout is Inline). The simplest option is to UV the turbine mesh onto solid-colour areas of that texture.
  - Alternatives: `IVehicleModel.SetMaterials(VehicleMaterial[])` with submeshes, or `VehicleAssetCreation.CreateMaterial(component, IVehicleMaterialFactory)`.
  - Follow design\art-style.md (boxy, solid colours, full PBR) and preview with Prerender\Lit.cs.
  - Check the vanilla engine material's texture and UV layout in game before choosing.

### 2.5 LOD meshes

Keep the vanilla LOD count. Write the same turbine geometry into each `outputLODs[i]`, or simpler geometry into the higher LODs. The shadow proxy and the collision mesh can be one low-poly box hull.

### 2.6 Size, mass and footprint

- **Mass** = `bp.Mass` (getter, Volume · 1000) → `VehicleComponent.SetMass`.
- **Volume and durability** come from n and v (research-powertrain §1).
- **Physical size and required space** come entirely from the model: the scale (v / def.cylinderDisplacement)^(1/3), the segment count from n, and the collision mesh → `meshCollider` (intersections, placement) and the damage colliders. There is no separate space box for engines.
- **For a turbine:**
  - Keep the hidden underlying `CylinderCount` constant. Postfix the `EngineBlueprint` getters (Mass, Volume, MaxTorque, MaxRPM, IdleRPM, Inertia, already listed as safe) for turbine numbers.
  - Size the turbine mesh in code from the turbine's own size or power parameter (for example the displacement slider, or a derived "equivalent litres"), not from n.
  - Because method (b) replaces the collision mesh, the footprint is whatever the turbine mesh is.
- **Choose the underlying Inline count** (§4.2) so the vanilla fallback has a similar footprint and power.

---

## 3. Sound

### 3.1 How engine audio is set up

Engine audio uses **Unity `AudioSource`s, not FMOD.** It is set up per vehicle at assembly by `Sprocket.Engines.FX.EngineFXAssemblyStage.Execute` 0x181D98BF0 (main thread, large). The stage comes from the `EngineFXAddon` asset.

`EngineFXAddon` fields:

| Off | Field |
|---|---|
| 0x18 | `defaultConfig` |
| 0x20 | `engineFXTypes` (EngineFXConfig[]) |
| 0x28 / 0x2C | `min/maxPitchCylinderDiplacement` |
| 0x30 / 0x34 | `min/maxPitchMultiplier` |
| 0x38 | `volumeMultiplier` |
| 0x3C | `minPriorityDistance` |
| 0x40 / 0x44 | `min/maxCylinderDisplacementVolMultiplier` |

`EngineFXConfig` (ScriptableObject) fields:

| Off | Field |
|---|---|
| 0x18 / 0x19 | `min/maxCylinders` |
| 0x1C / 0x20 | `min/maxCylinderDisplacement` |
| 0x24 | `revMaxVolume` |
| 0x28 | `revAccelerationMapping` (Range) |
| 0x30 / 0x34 | `min/maxDistance` |
| 0x38 | `rpmPitchMapping` |
| 0x40 | `rpmPitchRange` |
| 0x48 / 0x4C | `runningClipVolume` / `runningClipPitch` |
| 0x50 | `runningClips` (AudioClip[]) |
| 0x58 | `runningIntensities` |
| 0x60 | `idle` |
| 0x68 | `ignition` |
| 0x70 | `shutdown` |
| 0x78 | `destroyed` |
| 0x80 | `rev` |

0x60–0x80 are `SFXSettings` objects: `clip` 0x10, `volume` 0x18, `pitch` 0x1C, `spacialBlend` 0x20, `panStereo` 0x24, `distanceRolloff` 0x28, `priority` 0x30, `loop` 0x31.

`Execute`, per `IEngineAudioSourceComponent` (the `CombustionEngine`):
1. `info = component.AudioSource.Info`, where the source is the `EngineBehaviour`. Its getter 0x181D970B0 is a leaf. `EngineAudioParameters` struct:
   - CylinderDisplacement +0 (beh 0x18);
   - RPM +4 (speed 0x28 · 9.549);
   - IdleRPM +8;
   - Throttle +0xC (0x70);
   - MaxRPM +0x10;
   - CurrentState +0x14;
   - ShutdownReason +0x15;
   - CylinderCount +0x16 (beh 0x40).
2. **Config** = the first `engineFXTypes[i]` with minCylinders ≤ count ≤ maxCylinders and minDisp ≤ disp ≤ maxDisp (inline `EngineFXConfig.Valid` 0x181D99530), else `defaultConfig`. **The sound depends on cylinder count and per-cylinder displacement, not on layout.**
3. `t = InverseLerp(addon.minPitchCylDisp, addon.maxPitchCylDisp, disp)`.
4. Three `AudioSource`s on the component's GameObject: `CreateAudioSource(host, config)` 0x181D99280.
5. `new EngineAudioController(source, a, b, c, config.runningClips)`; `MinPriorityDistance = addon.minPriorityDistance`; the controller is registered with the vehicle audio module.
6. Copy the SFXSettings (clip, loop, volume, pitch) into the controller's effects: `rev → accelerate`, `idle → idle`, `shutdown → shutdown`, `ignition → startup`.
7. `pitchRPMMapping = config.rpmPitchMapping`, `pitchRange = config.rpmPitchRange`, `accelerationVolumeMapping = config.revAccelerationMapping`.
8. `pitchMultiplier = Lerp(minPitchMult, maxPitchMult, t)`; `baseVolumeMultipler = Lerp(minVolMult, maxVolMult, t) · addon.volumeMultiplier`.

`Sprocket.Vehicles.Powertrains.EngineAudioController` (BehaviourAudioController) fields:

| Off | Field |
|---|---|
| 0x10 | `MinPriorityDistance` |
| 0x18 | `engine` (IEngineAudioSource = EngineBehaviour) |
| 0x20 | `runningIntensityBlender` (LinearBlender; frames 0x10) |
| 0x28 | `bChannel` |
| 0x30 | `aChannel` |
| 0x38 | `cChannel` |
| 0x40 | `runningClips` |
| 0x48 / 0x4C | `runningSwitchTimeA/B` |
| 0x50 | `runningA` |
| 0x58 | `runningB` |
| 0x60 | `accelerate` |
| 0x68 | `idle` |
| 0x70 | `shutdown` |
| 0x78 | `startup` |
| 0x80 | `pitchRPMMapping` |
| 0x88 | `pitchRange` |
| 0x90 | `accelerationVolumeMapping` |
| 0x98 | `idleRPMPitchMapping` (ctor: max 1000) |
| 0xA0 | `pitchMultiplier` |
| 0xA4 | `baseVolumeMultipler` |
| 0xA8 | `lastRPM` |
| 0xAC | `acceleration` |
| 0xB0 | `state` (State: Shutdown, StartingUp, Running, Idling) |

- `EngineEffect` fields: `requestedClip` 0x10, `volume` 0x18, `pitch` 0x1C, `volumeMultiplier` 0x20, `pitchMultiplier` 0x24, `loop` 0x28.
- `Channel` fields: `source` 0x10, `currentEffect` 0x18, `requestedEffect` 0x20, fade periods 0x2C–0x38 (ctor: 0.1 / 0.01), `state` 0x3C (FadeState: Stopped, FadingIn, Playing, FadingOut), `playRequested` 0x3D.

### 3.2 Runtime

1. `UpdateAudio(volumeMultiplier, distance)` 0x181D99CA0, every frame, main thread, reads `engine.Info` and, in the running state, calls `RunningStateUpdate(ref EngineAudioParameters)` 0x181D9A0B0.
2. **Running loop.** `blend = runningIntensityBlender.GetValue(info.RPM / 4000)`. The blender is built in the ctor 0x181D995B0 from `runningClips`, one keyframe per clip. It picks clip A/B, crossfaded on `aChannel` / `bChannel`, with the playback time kept in sync on switches.
3. **Pitch** = `pitchRange` remapped from `pitchRPMMapping` at the RPM, × `pitchMultiplier`.
4. **Rev layer.** `acceleration` is smoothed d(RPM) → `accelerate` volume through `accelerationVolumeMapping` on `cChannel`.
5. Idle, startup and shutdown are one-shot / loop effects driven by `SetState` 0x181D9A880.

### 3.3 A turbine sound

Generate the clips with `tools\soundgen` (Synth.cs; `WriteWav`, or `WriteUlw` 8-bit mu-law). Embed them as `Resources\*.wav` / `*.ulw` and load them with the AmmoOverhaul loaders:
- `LauncherAudio.Clip` (16-bit WAV);
- `ShellSounds.Clip` (ULW1 mu-law);
- `LauncherAudio.MakeClip`, which works around the broken `AudioClip.Create` / `SetData` interop by calling `Construct_Internal` + `CreateUserSound_Injected` + `SetData_Injected` through a pinned span.

Copy `MakeClip` into ModuleOverhaul, or call it through `ModuleOverhaulLink`. Clips: `HideFlags.HideAndDontSave` + `DontDestroyOnLoad`, created once.

Suggested set, per arrangement:
- 3–4 running loops (spool levels; whine with a compressor tone);
- idle loop;
- startup (spool-up, about 3–6 s);
- shutdown (spool-down);
- a rev/accelerate layer (rising whine / air rush).

Hook plan (all main thread):
1. **Postfix `EngineAudioController..ctor`** 0x181D995B0 (256 instructions, called only from `Execute`): record `__instance` in a pending list. The engine behaviour is `field 0x18`; map behaviour → CombustionEngine → turbine settings with the mod's existing `CombustionEngine.GetBehaviour` tracking (ModuleEffects.cs).
2. **Postfix `EngineFXAssemblyStage.Execute`** 0x181D98BF0. For each pending controller that is a turbine, after vanilla has copied the config:
   - **Running clips.** Write `runningClips` (0x40) and rebuild the blender: `0x20 = new LinearBlender(frames)` with one `Keyframe(fraction, index)` per clip. Or keep the vanilla clip count and replace the clips in place.
   - **Effects.** For `accelerate` / `idle` / `startup` / `shutdown` (0x60 / 0x68 / 0x78 / 0x70), write `requestedClip` 0x10, `volume` 0x18, `pitch` 0x1C and `loop` 0x28.
   - **Mappings.** Write `pitchRPMMapping` 0x80, `pitchRange` 0x88 (turbine: wide range, e.g. 0.6 → 1.8), `accelerationVolumeMapping` 0x90, `pitchMultiplier` 0xA0 = 1, `baseVolumeMultipler` 0xA4.
   - Optionally set the AudioSources' min/max distance (Channel.source 0x10).
   - Then clear the list.
3. **Spool lag (optional).** Prefix `RunningStateUpdate` 0x181D9A0B0 with the info pointer: replace `info.RPM` (+4) with a smoothed gas-generator speed, so the whine spools rather than following the output shaft. This matters most if §1's turbine model treats the job's "engine" as the output shaft.

   Do **not** patch the `Info` getter 0x181D970B0 (leaf).

---

## 4. Saving

### 4.1 Key, store and copies

- **Key.** Postfix `EngineBlueprint.Save` 0x181DA0CE0 with `info.AddValue("moduleOverhaul.engine", "type=turbine;arr=0|1")` when the blueprint is a turbine. Postfix `Load` 0x181DA0CA0 with the Drivetrain `ReadOptionalString` and `Set(bp, parsed or null)`.
  - Load **must clear** the entry when the key is missing: preset loads and copies into an existing blueprint.
  - Both calls have the signatures `Save(IBlueprintSerializer, BlueprintSaveContext)` / `Load(IBlueprintDeserializer, FileVersion, BlueprintLoadContext)`.
  - Store the settings in `Dictionary<IntPtr, Entry{Keep = bp, Settings}>`, exactly as `Drivetrain.cs` does.
- **Copies.**
  - `Blueprint.Copy` 0x181CC1DD0 (used by `CombustionEngineComponentEditor.LoadBlueprint` and the other editors' LoadBlueprint) goes through `SaveInternal` / `LoadInternal` with a `BlueprintCopier`, so the patches see it.
  - **`Blueprint.Clone` 0x181A4F000 is `jmp` to the shared MemberwiseClone stub.** `EngineBlueprint` has no Clone override, unlike `TransmissionBlueprint`, so no clone hook exists. A memberwise clone of an engine blueprint keeps the vanilla fields (Inline, n, v) but loses the pointer-keyed mod entry.
  - Engine blueprints live in the vehicle's blueprint registry (`BlueprintSlot.Load(ID)` / `Copy`). Vehicle save and load go through Save/Load. Check in game whether any designer path (duplicate component, undo snapshot) uses `Clone`.
  - If one does, add a fallback in the `CombustionEngine.GetBehaviour` / `BuildEngineBlueprint` lookups: remember settings by component as well (`CombustionEngine.Pointer → settings`, refreshed whenever its slot's blueprint is known), and re-key on a miss.

### 4.2 Without the mod

Vanilla `LoadV0` reads only its own keys; an extra SerializationInfo entry is ignored, as with the ammo and drivetrain keys. The design loads as an **Inline, n cylinders, v litres** piston engine with the saved RPM settings: valid, buildable, and Inline is tech-available from 1914.

Choose the hidden n so the fallback is sensible:
- n · v gives a vanilla torque and power close to the turbine's;
- the Inline length GetLength(n) · scale is close to the turbine's length.

For example, fix n = 6 and let the displacement slider carry size and power. Keep n within [1, 12], a multiple of `cylindersPerSegment` (1).

---

## 5. Hook safety

**Safe** (large or medium, main thread):

| Method | VA | Use |
|---|---|---|
| CombustionEngineComponentEditor..ctor | 0x181DA65C0 | postfix: append "Turbine" to names (0x58) |
| CombustionEngineComponentEditor.OnGUI | 0x181DA76F0 | prefix and finalizer: set / clear `Current` (or a full redraw) |
| CombustionEngineComponentEditor.SetEngineLayoutRevertable | 0x181DA7370 | prefix: Turbine index |
| CombustionEngineComponentEditor.LoadBlueprint / OnComponentRebuilt | 0x181DA8100 / 0x181DA7280 | if needed |
| EnginePropertyDrawer.OnGUI | 0x181DA60C0 | alternative full advanced-page redraw |
| EngineProperties.SyncDependentValues | 0x181DA4E30 | postfix: stat rows |
| DynamicGUILayout.Dropdown | 0x1806ABD00 | prefix: `ref selected` |
| DynamicGUILayout.Step | 0x1806AC8C0 | prefix: replace the cylinder row. 30 instructions, the same shape as `Float` 0x1806AC570, which AmmoOverhaul patches. Keep it cheap. |
| EngineBlueprint.Save / Load | 0x181DA0CE0 / 0x181DA0CA0 | mod key |
| EngineBlueprint getters | research-powertrain §8 | turbine numbers |
| CombustionEngine.BuildEngineBlueprint | 0x181D9CCF0 | prefix / finalizer: "building" engine |
| CombustionEngine.OnModelMeshesBuilt | 0x181D9D850 | (not needed with BuildMeshes) |
| CombustionEngine.CalculateCenterOfMass_LocalSpace | 0x181D9DAB0 | postfix: CoM |
| CombustionEngine.TryGetModelDefinition | 0x181D9BC80 | (not needed) |
| CombustionEngineModel.Generate | 0x181D9E510 | postfix: `outputLocalPosition` 0x28 |
| CombustionEngineModel.BuildMeshes | 0x181D9F150 | postfix: overwrite mesh contents |
| EngineFXAssemblyStage.Execute | 0x181D98BF0 | postfix: turbine audio fields |
| EngineAudioController..ctor | 0x181D995B0 | postfix: record controller |
| EngineAudioController.RunningStateUpdate | 0x181D9A0B0 | prefix: spool RPM |
| EngineAudioController.UpdateAudio | 0x181D99CA0 | if needed |

**Never patch:**
- **Leaves and tiny wrappers:**
  - `ExtractPropertySettings` 0x181DA7340;
  - `GetLayoutIndex` 0x181DA76A0 (also inlined in OnGUI);
  - `EngineProperties.OnRebuild` 0x181DA4E00;
  - `EngineModelDefinition.GetLength` / `GetCylinderSegmentCount` 0x181DA27E0 / 0x181DA2800;
  - `EngineModelBlueprint.GetMeshRebuildHashCode` 0x181D9DE40;
  - `CombustionEngineModel..ctor` 0x181D9E010, `get_LocalCentreOfMass` 0x181D9E1E0, `OnAssetLoadCompleted` 0x181D9E4E0, `GenerateMesh` 0x181D9F0E0 (a wrapper; use BuildMeshes);
  - `CombustionEngine.Build` 0x181D9CC70 (tail-jump), `IEngineModelAssetLoader.LoadMesh` 0x181D9DA30 (tail-jump);
  - `EngineBehaviour` `IEngineAudioSource.get_Info` 0x181D970B0;
  - `EngineFXConfig.Valid` 0x181D99530 and `EngineFXAssemblyStage.ApplyConfig` 0x181D99240 (leaves, and inlined in Execute anyway);
  - `EngineAudioController.SetState` 0x181D9A880 and `Channel.Update` / `FadeIn` / `FadeOut` / `PlayUpdate` (per-frame small);
  - the layout operation delegates `DisplayClass25_0.<SetEngineLayoutRevertable>b__0` / `b__1` 0x181DA93E0 / 0x181DA9470;
  - `Blueprint.MarkModified` 0x181CC1CD0.
- **Shared stubs:**
  - `Blueprint.Clone` 0x181A4F000 (jmp to MemberwiseClone);
  - `EngineRules.CalculateEngineHeight` 0x18054D0D0 (shared `ret`);
  - every `EngineRules` leaf listed in research-powertrain §8.
- **Worker-thread job code:** `EngineUpdateJob.*` and the others in research-powertrain §8. Nothing in this feature needs them.

## Open points (not verified in game)

- **Clone.** Whether any designer path clones an engine blueprint with `Blueprint.Clone` (MemberwiseClone) instead of Save/Load copies. If one does, the pointer-keyed turbine entry is lost (see §4.1 fallback).
- **Material.** The vanilla engine material's texture and UV layout, which decides the cheapest way to colour the turbine mesh (§2.4).
- **Mesh replacement.** Whether `IVehicleModel` keeps per-LOD bounds or baked data that needs a refresh after mesh contents change. Expected not, since `OnModelMeshesBuilt` runs right after the overwrite.
- **Audio.** The exact `EngineFXConfig` assets (clip counts, ranges) and their vanilla values. Read them at runtime from `EngineFXAddon.engineFXTypes` if needed.
- **Labels.** The localized dropdown names in `EngineLayoutOptions` and the `EngineDesignerText` header strings ("Cylinders" header = text+0x38).
