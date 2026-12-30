# Research: spawnable and deletable idlers

Read-only research, 2026-12-29. Game: Sprocket, Unity 6000.3.21f1, IL2CPP. VAs are image VAs (base 0x180000000), from
`tools\disasm` on the current `GameAssembly.dll`. Scratch dumps (ta.txt, bwbfull.txt, belt.txt, ps.txt, ed.txt, gs.txt)
are in `688410147315\scratchpad\idlers` and are not in the repo. Builds on `research-multi-array.md`,
`research-dynamic-slack.md` and `research-suspension.md`.

Tags: **[code]** = read in the disassembly; **[inferred]** = reasoned from the code, not run in game.

User goal: idlers you can spawn and delete like ordinary parts.
- **A. Delete:** a track with no idler (the belt wraps the end road wheel instead), or an idler removed and added back later.
- **B. Spawn:** extra hull-fixed wheels (a second idler, a raised idler plus a tensioning wheel) placed freely. The belt wraps them and the physics treats them as hull-fixed.

## Verdicts

| # | Question | Answer |
|---|---|---|
| 1 | How are sprocket and idler made? | Two ordinary vehicle objects of `fixedWheelMountPart.json` (`a57b9148…`). `TrackAssembly.Initiate` spawns them for a new track: `InstantiateWheelAssembly(fixedWheelMountPartGuid +0xD8, …)` → **sprocket +0x120**, again → **idler +0x128**. Each is parented to the track, its transform zeroed, and `WheelMount.TrackInitiation` is called. Sprocket and idler are fixed roles. **Front/rear (+0x110/+0x118) are derived on every build** from `TrackBlueprint.FrontalTransmission` (+0x44). The save stores `trackInstanceInfo {SprocketMountVUID +0x14, IdlerMountVUID +0x18, …}`. Deletion is blocked by the part JSON (`"pickup": false` → `LockAttachStatus`), not by code. [code] |
| 2 | A null idler | **Crashes vanilla in many places.** `SaveDataInternal`, `LoadDataInternal` (also when the saved idler VUID cannot be resolved), `BuildEndWheels`, `EnableBehaviour`, `DisableBehaviour`, `SetInstance` and `GetBlueprints` all dereference +0x128 and throw a NullReferenceException. `idlerAssembly` must never be null or destroyed, with or without the mod. [code] |
| 3 | Do belt and physics cope with extra hull-fixed wheels? | **Physics: yes.** Every consumer loops over the `TrackWheel` list per wheel and keys on type (`TrackBehaviour` ctor flags, `fixedPatches`, sprocket lookup). Several Idler-type wheels are fine. **Belt: yes, but wheel order matters.** `GenerateBeltKeyPoints` follows the belt-gen buffer **in list order, as one closed loop** (prev = i−1, next = i+1 mod n). It is not a gift-wrap. Each extra wheel must be **inserted at its place in the loop**. Belt anchors use `BeltWheelInfo.ID`, which is the index into `trackWheels`, so the two lists need not be in the same order. [code] |
| 4 | Feasibility | **B: feasible**, using the same pattern as `ExtraArrays`: extras are real fixedWheelMount objects parented to the track, found by scanning, built by us, and inserted into the buffers. **A: feasible as "idler off"**: the idler object stays (vanilla needs it), and we hide it and leave it out of the belt and physics. A real vanilla delete of the main idler must be intercepted. |
| ! | Side finding: bug in ExtraArrays | `ExtraArrays.Combine` puts extra mounts after the main mounts, and `BuildWheelBuffers` walks the spawner backwards, so **extras come first in the belt loop, next to the front fixed wheel**. That is only correct if every extra array is in front of the main array. **An extra array behind the main array gives a crossed belt.** Fix (§3.3): in the BuildWheelBuffers postfix, sort the bottom-run road wheel entries by belt-space x (= local z), descending. [code + inferred] |

---

## 1. How the fixed mounts are made, built and saved

### Objects and flags
- `fixedWheelMountPart.json`: one `wheelMount` component with `mountModel` (mesh `37188b2a…`, selectable), and one `axleObject` child holding `axle`, `axleRod`, `wheelArray` and `axleModel`. Transform: `translation true`, `rotation false`, `duplication false`, `pickup false`. So the sprocket and idler can be dragged but not deleted or duplicated.
- `TrackAssembly.Initiate` (0x18206BFC0) sets `vehicleObject(+0x28).flags(+0x6C) |= 0x400` on the **track's own** object only, and nothing on the mounts. The mounts are locked only by their part JSON.
- `InstantiateWheelAssembly` (0x18206F510): `VehicleAssetCreation.InstantiateVehicleObject(partGuid, track, true)` → `VehicleTransform.SetParent(trackTransform)` → `ZeroLocalTransform` → `WheelMount.TrackInitiation(track.VUID, track)` → `WheelBlueprint.ApplyDefaultValues` / `WheelMountBlueprint.ApplyDefaultValues` with the tech IDs. `InstantiateFixedWheelAssembly` (0x18206F270) is the same call with `fixedWheelMountPartGuid`, and is **callable from the mod** (public in interop).
- Initiate's tech-ID pairs: sprocket = (`[18432E8C8]`, `[18432E920]`), idler = (`[18432E918]`, `[18432E908]`). The track editor uses the same statics to label its sprocket and idler sections.
- For an existing track (load or mirror), Initiate calls `WheelMount.SetInstance(other.0x120 / 0x128)` and `WheelMountArray.SetInstance` (copies blueprints). `LoadDataInternal` (0x18206F890) resolves the four VUIDs with `TryGetComponentInVehicle` and calls `TrackInitiation` on each.

### Fields
| Type | Off | Field |
|---|---|---|
| TrackAssembly | 0xD8 | fixedWheelMountPartGuid |
| | 0x110 / 0x118 | front / rear WheelMount (written in BuildEndWheels) |
| | 0x120 / 0x128 | **sprocketAssembly / idlerAssembly** |
| | 0x168 / 0x170 | trackWheels / beltGenWheelBuffer |
| WheelMount | 0xD0 ParentAssembly, 0xD8 parentArray (null for fixed mounts), 0xF0 suspension (null for fixed), 0xF8 axles, 0x100 mountBlueprintSlot, 0x108 wheelBlueprintSlot, **0x110 layoutTrackPosition** (Vector3), **0x11C beltWrapRadius** | |
| WheelMountBlueprint | 0x30 partGuid, **0x38 HeightOffset, 0x3C ForwardOffset, 0x40 SideOffset** (int mm), 0x44 RearFacing, 0x48 Scale | |
| TrackBlueprint | 0x34 TrackSeparation, 0x38 ChassisLength, 0x42 RollersEnabled, **0x44 FrontalTransmission** | |
| TrackInstanceInfo | 0x10 LeftSide, 0x14 SprocketMountVUID, 0x18 IdlerMountVUID, 0x1C RollerVUIDs, 0x20 RoadwheelVUIDs | |
| VehicleComponent | 0x20 VUID, 0x28 vehicleObject | |
| VehicleObject | 0x38 behaviours, 0x40 vTransform, 0x6C flags | |
| VehicleTransform | 0x24 options (PlacementOptions), 0x78 localPosition | |
| BeltWheelInfo (stride 0x18) | 0x0 Position (Vector2 = local z, local y), 0x8 Transform, 0x10 Radius, 0x14 Flags, 0x15 AssignedSegmentCount, **0x16 ID** (sbyte = trackWheels index) | |
| TrackWheel (stride 0x18) | 0x0 transform, 0x8 ID, 0xA ParentID, 0xC radius, 0x10 type | |

### Build (BuildTrackBlueprint 0x18206CD90 → BuildEndWheels 0x18206EC70)
- `BuildEndWheels` gets the wheel model info for sprocket and idler (dereferences both; NRE if null). It syncs the sprocket's width to the belt, then
  `half = ChassisLength·0.001·0.5`. If `FrontalTransmission == 0`: front (+0x110) = idler at z = +half, rear (+0x118) = sprocket at z = −half. Otherwise the reverse. **Rear = −z, front = +z.**
- For each of the two: `GetSingleLayoutBuilder(wheelBP, ref modelInfo, (0,0,z))` (0x18206CC40; reuses the track's `singleWheelLayout` object), then `WheelMount.TrackBuildInternal(layout, flags, ctx, index 0, count 1, axleIndex 0)` (0x182094310). This sets `layoutTrackPosition` and builds the axle and wheels. Position = layout position + `WheelMountBlueprint.GetOffset`.
- **Free placement already exists.** `WheelMount.OnTransformChanged` (0x1820940D0), for fixed mounts only (parentArray == null), writes `HeightOffset = (local.y − layoutTrackPosition.y)·1000`, `ForwardOffset = (local.z − layoutTrackPosition.z)·1000`, `SideOffset = 0`, then `MarkModified` → `OnBlueprintModified` → `ParentAssembly.RequestRebuild`. So dragging a fixed mount moves it anywhere in the track plane.
- Afterwards `BuildTrackBlueprint` builds the arrays. **Only if the main road wheel array has ≥ 1 mount** does it call `BuildWheelBuffers` and `TrackBelt.TrackBuild`. It also reads `sprocket.beltWrapRadius` for the powertrain node.

### Save
`SaveDataInternal` (0x18206F700) writes only `trackInstanceInfo` (the four VUIDs; NRE if the sprocket or idler is null). The mounts are saved as their own objects (`pvuid` = track) with `wheelMountBlueprintVuid` / `wheelBlueprintVuid` (see research-multi-array §1). `GetBlueprints` (track preset) holds exactly one SprocketMount/Sprocket and one IdlerMount/Idler.

## 2. Everything that assumes one idler

| Consumer | VA | Idler use | Null idler | Extra hull-fixed wheels |
|---|---|---|---|---|
| TrackAssembly.Initiate / SetInstance | 0x18206BFC0 / 0x18206C7D0 | creates / copies 0x128 | NRE (SetInstance) | ignored |
| LoadDataInternal | 0x18206F890 | resolves IdlerMountVUID | **NRE** if not found | ignored (not referenced) |
| SaveDataInternal | 0x18206F700 | writes idler VUID | **NRE** | ignored |
| BuildEndWheels | 0x18206EC70 | model info, front/rear, TrackBuildInternal | **NRE** | not built (we must build them) |
| BuildWheelBuffers | 0x18206D930 | rear (0x118) and front (0x110), typed by `== sprocket` | NRE via front/rear | not in buffers (we must add them) |
| EnableBehaviour | 0x182070170 | `idler.EnableTrackPhysicsInternal` (colliders, health) | **NRE** | no colliders or health (we must enable them) |
| DisableBehaviour | 0x182071FA0 | `idler.DisableTrackPhysicsInternal` | **NRE** | — |
| BuildDamageModelColliders | 0x182072F60 | front/rear `.BuildTrackDamageModelColliders` | NRE | no damage colliders (we add them) |
| GetBlueprints (preset) | 0x18206FBA0 | idler blueprints | NRE | presets don't carry extras |
| TrackEditor ctor | 0x1820802B0 | see §5 | — | works: binds the selected mount's own blueprints |
| ComputeSprocketInertia | 0x182072640 | sprocket only | — | — |

### Belt-gen buffer (BuildWheelBuffers 0x18206D930) [code]
Order of entries in `beltGenWheelBuffer` (the cyclic belt path):
1. Road wheels: main array mounts **last → first**, axles last → first. Flags `0x0A` (Roadwheel|RoadContact). The TrackWheel (type 0) is added in the same step, so ID = index.
2. **Rear** fixed wheel (0x118): flags `0x04` (Sprocket) if rear == sprocket, else `0x20` (Idler). TrackWheel type = 2 or 1. ID = `trackBuffer.Count`. The radius is `mount.beltWrapRadius`; a radius ≤ 0 throws ArgumentOutOfRangeException (`0x18206EC0F`), so a zero-diameter idler is not an escape hatch.
3. Return run:
   - **rollers on**: roller mounts, with a TrackWheel of type 3 for each.
   - **rollers off**: **copies of the road wheel entries in reverse**, belt list only, with the same IDs. Flags are `2`, except the first and last copies, which are `3` (Unpin|Roadwheel). The belt then rides over the road wheel tops.
4. **Front** fixed wheel (0x110), typed as in step 2.

Bottom run front→rear (descending z), rear wheel, top run rear→front (ascending z), front wheel, and back to the first road wheel.

### Belt key points (GenerateBeltKeyPoints 0x181CEE190) [code]
`for i in 0..n−1: prev = (i−1+n) % n, next = (i+1) % n`, then two `TrackGeometryUtils.ComputeCommonTangentPoints` (0x181CFE240), then an arc of points round wheel i, or a single point if the turn is concave or the tangents are NaN. It requires `n < 127` (`0x7F` check). There is no sort and no hull, so **the list order is the belt route**. A wheel can sit on the bottom or the top run purely by where it is in the list, because each wheel is wrapped on the side away from the inside of the loop.

### Segments and anchors [code]
- `PlaceSegments` (0x181CF09A0): the anchor of a link on a wheel is **`wheels[k].ID`** (`movzx eax, byte [rsi+rcx*8+36h]`), so belt anchors index into `trackWheels`, not into the belt list. State: `Flags & 0x12` (Roadwheel|Roller) → Anchored, else Static. **Static = pinned** (BlockTrimmed). So any wheel with Idler or Sprocket flags gets a pinned arc, held fixed in hull space.
- `TrackBelt.InstantiateSegmentController` (0x18209DBE0) takes the radius of the wheel of type 2 (Sprocket) and fails if there is none. It needs no idler.
- `TrackBeltBehaviour` ctor: sprocketIndex = the type-2 wheel. Trim = (int)(min radius over Idler/Sprocket wheels / pitch), so a small extra idler shortens the trim for all pinned arcs. In the sim, pinned links on non-sprocket wheels rotate by θ/2 (each idler separately).

### Physics [code]
- `TrackBehaviour` ctor (0x181CF3710), per TrackWheel: type 2 → flags 0x21 plus sprocketIndex (+0xC0), yRot, radius; **type 1 → 0x22**; type 3 → 0x08; type 0 → 0x30. Idler-type wheels get no special index. Wheels without an arm (ParentID not found) have springIndex −1 and are hull-fixed.
- **fixedPatches** (0x181CF5480..5513): for every wheel with `flags & 3` (sprocket or idler), every ground patch with `|castOrigin.z − wheel.z| ≤ radius` becomes fixed. A fixed patch has no spring and no preload; the bump stop at 0 makes it a **rigid contact**. **There is no height test**, so an Idler-type wheel half way along the track makes the patches under it rigid even when the wheel is high up.
- `InstantiateGroundSampler` (0x182072BF0): the patch range is min/max of (z ± radius + pad) over **all** TrackWheels, with no type filter. Extra wheels beyond the old ends widen the sampled range.
- `EnableBehaviour`: the weight per suspension uses only the main array's mount count. Extra hull-fixed wheels don't change load sharing.

## 3. Recommended implementation

### 3.1 Data model
- **Extra hull-fixed wheel ("extra idler")** = an ordinary vanilla `fixedWheelMount` object (`a57b9148…`) parented to the track. It has its own `WheelMountBlueprint` + `WheelBlueprint`; the right side shares the left's, as vanilla does. Found every build by scanning: `track.GetComponentsInChildren<WheelMount>(true)` where `parentArray == null`, the mount is not `sprocketAssembly`/`idlerAssembly`, and is not destroyed or released. Same pattern as `ExtraArrays.Scan`, with no extra save data.
- **Role** (how it enters the belt and physics) comes from **where it is inserted in the loop** (§3.3), not from stored data:
  - **Idler role** (BeltGenWheelFlags 0x20, TrackWheelType 1): inserted next to a fixed end wheel, or outside the z range of the end wheels. The wrap is pinned and the patches under it are rigid, which is correct for a hull-fixed wheel at the end of the run.
  - **Roller role** (0x10, type 3): inserted on the return run, between the end wheels in z. The link is anchored, not pinned, and no patches are fixed. This avoids the fixedPatches trap (§4 risk 3).
- **"Idler off" (case A)** = the main idler object stays (vanilla needs it at load), plus a TE flag saved on the track (see §3.5).

### 3.2 Patch points (all main thread; no job, Burst or tiny leaf methods)

| Step | Patch | What |
|---|---|---|
| Find | prefix `TrackAssembly.BuildTrackBlueprint` 0x18206CD90 (already patched by ExtraArrays.FindOnBuild; extend Scan) | scan extras; for any new one: `TrackInitiation(track.VUID, track)`, clear `LockAttachStatus` (delete allowed), set `DuplicateEnabled|MirrorWithDuplicate` on the main idler and on extras (not the sprocket); link left/right main idlers with `VehicleTransform.SetMirrors` (as LinkMainMirrors does) |
| Build | postfix `TrackAssembly.BuildEndWheels` 0x18206EC70 (args: TrackBlueprint, TrackBuildFlags, ref BeltSegmentModelInfo, TrackBuildContext) | per extra: `wheelBP.GetModelInfo(track.suspensionMountAssemblies.PartInfoSource, ref info)`; `layout = track.GetSingleLayoutBuilder(wheelBP, ref info, anchor)`; `extra.TrackBuildInternal(layout, flags, ctx, 0, 1, 0)`. Anchor: **(0,0,0) = track centre**, so blueprint offsets are absolute track-space positions. A fresh duplicate has `layoutTrackPosition` = 0, so its first drag already writes the right offset. Trade-off: the extra drifts by ΔL/2 when the chassis length changes. |
| Buffers | postfix `TrackAssembly.BuildWheelBuffers` 0x18206D930 (ref Matrix4x4 worldToLocal, bool rollers, beltBuffer, trackBuffer) | (1) sort RoadContact entries descending by Position.x (fixes the ExtraArrays order bug); (2) if the idler is off: remove it (§3.4); (3) insert the extras (§3.3) |
| Physics on | postfix `WheelMount.EnableTrackPhysicsInternal` 0x182093A50 when `__instance == ParentAssembly.sprocketAssembly` | call the same method on each extra with the same arguments (matrix, SuspensionSetupInfo, suspension collection, ref TrackHealthSetupInfo). Colliders and health come out like the main idler's. Prefix returning false for a main idler that is off. |
| Physics off | postfix `WheelMount.DisableTrackPhysicsInternal` 0x182093EB0, same trigger | same for extras; skip a main idler that is off |
| Damage | postfix `WheelMount.BuildTrackDamageModelColliders` 0x182095460, same trigger (called for front and rear from 0x182072F60) | same for extras; skip a main idler that is off |
| Alt-drag | postfix `Operations.Duplicate.Execute` 0x182002E10 (extend ExtraArrays.Adopt) | if a dupe holds a `WheelMount` with parentArray == null whose parent is a track: left copy (or one with no mirror) → `mountBlueprintSlot.Copy()`, `wheelBlueprintSlot.Copy()`; right copy → `Load` the left copy's blueprint IDs; `TrackInitiation`; `RequestRebuild` on both tracks |
| Delete | extras: vanilla (`AllowPickup`). Main idler: see §3.4 | |
| Save flag | postfix `SaveDataInternal` 0x18206F700 / `LoadDataInternal` 0x18206F890 | write/read the "idler off" key |

**Why piggyback on the sprocket's calls:** the arguments EnableBehaviour builds (the track-space matrix, SuspensionSetupInfo, the health setup with the main health pool) are passed straight in, and the sprocket always exists.
**Fallback, if Harmony mishandles the by-ref non-blittable `TrackHealthSetupInfo`:** during EnableBehaviour / DisableBehaviour / BuildDamageModelColliders, temporarily append the extra mounts to the **roller** spawner's `assemblies`. This is ExtraArrays' Combine trick, but on rollers. EnableBehaviour loops over roller mounts unconditionally and treats them exactly like hull-fixed mounts, and the weight split only counts the main array. Do **not** add them to the road wheel spawner: that changes `SupportedWeightPerSuspension`.

### 3.3 Inserting an extra into the belt loop (B)
For each extra (main thread, inside the BuildWheelBuffers postfix):
1. `axle = extra.GetAxle(0)`, `local = worldToLocal.MultiplyPoint(axle.Position)` (vanilla does a full 4×4 with w-divide), `r = extra.beltWrapRadius`. Skip if `r ≤ 0`.
2. `id = trackBuffer.Count`. Append `new TrackWheel(axle.transform, axle.ID, axle.ParentID, r, role type)` (vanilla reads `transform`, `ID`, `ParentID` through the IWheelMountAxle interface).
3. Find the insertion edge (k−1, k) in the cyclic belt list. **Cheapest insertion:** minimise `|p_{k−1}−p| + |p−p_k| − |p_{k−1}−p_k|` on centres (or on tangent lengths for accuracy). Then `beltBuffer.Insert(k, new BeltWheelInfo(local, r, flags, axle.transform, (sbyte)id))`. This ctor stores Position = (local.z, local.y) [code, 0x181CF1E30].
4. Role from the edge: if both neighbours are on the return run (rollers, or road wheel top copies with flags 2/3) and the wheel's z is strictly between the end wheels → Roller role. Otherwise → Idler role. Decide the role before step 2.
5. Keep the total below 127 entries (sbyte IDs, key-point cap).
Insert extras in a fixed order (e.g. by VUID), so both sides and every rebuild give the same loop.

### 3.4 Idler off (A)
- **Belt and physics** (BuildWheelBuffers postfix): `k` = index of the TrackWheel whose transform belongs to the main idler's axle (or of the type-1 entry at the idler's end). Remove `trackBuffer[k]`, remove the belt entry with `ID == k`, and decrement every belt `ID > k`. Then, **with rollers off**, the last return-run copy (the top of the end road wheel) now sits next to that same road wheel's bottom entry, i.e. two adjacent entries with the same ID. Drop the copy and keep the original 0x0A entry, or `ComputeCommonTangentPoints` gets one circle twice. The belt then wraps the end road wheel. With no pinned arc at that end, its wrap links are Dynamic (only the bottom link is Anchored), so the belt is one free chain from sprocket arc to sprocket arc, held round the end wheel by wheel collision and the pre-tensioned joints [inferred; needs in-game check].
- **Still built:** let vanilla `TrackBuildInternal` build the idler normally. BuildWheelBuffers needs a valid radius, or it throws. Then hide it: postfix `WheelMount.TrackBuildInternal` for a main idler that is off → `gameObject.SetActive(false)` (fallback: disable every child Renderer), and `SetMass(0)` / `SetCost(0)`. Skip its EnableTrackPhysicsInternal, DisableTrackPhysicsInternal and BuildTrackDamageModelColliders (prefix false), so it has no collider, health or hitbox.
- **UI:** a labelled toggle **"Idler"** in the track panel (TrackEditor.OnGUI postfix, as SideLink draws "Mirror sides"). This is undo-free and safe. Optionally, make the vanilla delete work on the main idler: prefix `Operations.DestroyObject..ctor` 0x182002510, remove the main idler's object from `instances`, and set the flag instead. Without that, a vanilla delete destroys +0x128 and the next build, save or battle throws. **Do not unlock pickup on the main idler unless that intercept exists.** Undo of the intercept would not restore the flag; a toggle is the reliable way back.
- **Re-add:** toggle on → clear the flag, reactivate, `RequestRebuild`. With extras present, the main idler simply comes back alongside them.

### 3.5 What the saved file holds, and vanilla loads
| Feature | Saved | Vanilla load |
|---|---|---|
| Extra idler | a `fixedWheelMount` object (guid `a57b9148…`, `pvuid` = track, local transform, `wheelMountBlueprintVuid`, `wheelBlueprintVuid`), plus its blueprints in the vehicle blueprint list | Loads and Initiates, but never TrackInitiation'd or built: **no wheel, belt or physics**. It probably renders its `mountModel` and an unbuilt axle rod at the saved spot, and cannot be deleted in vanilla (`pickup false`). **Must test the look.** If unacceptable: save extras with VehicleObjectFlags.DontSaveWithVehicle and respawn them from a TE key on the track (blueprint persistence for unreferenced blueprints must then be verified). |
| Idler off | the idler object unchanged, plus a TE key on the track's component data (e.g. `teIdlerOff: true`), written in a SaveDataInternal postfix with `info.AddValue` | Vanilla reads only `trackInstanceInfo` by name (`GetValue`), so the key is ignored and **the idler is back, fully working**. Must test that the loader tolerates the extra key. |
| Mirror pairing | right extras share the left's blueprints; left/right main idlers linked as transform mirrors | harmless |
| Track presets | `TrackPackedBlueprint` has one idler; extras and the off flag are not in presets | — |

## 4. Top risks

1. **Belt order (cyclic list), with a wrong insertion → crossed or looping belt.** This already affects ExtraArrays (extra arrays behind the main one). Sort the bottom run, then insert by cheapest insertion. Test: second idler above or ahead of the main one, a tensioner between idler and first road wheel, an extra array behind the main array.
2. **A null or destroyed `idlerAssembly` crashes vanilla** (Save, Load, BuildEndWheels, Enable/DisableBehaviour, SetInstance, GetBlueprints). Never let the vanilla delete reach the main idler; never save a track without one. The off flag only hides it.
3. **fixedPatches have no height test.** An Idler-type wheel mid-track makes the ground patches under it rigid (suspension effectively off there). Give return-run extras the Roller role. Idler role only at the ends.
4. **Pinned arcs split the belt.** Each Idler-role wheel pins its wrap (fixed in hull space) and rotates it by θ/2 (vanilla wind-up and DynamicSlack). A short span between two pinned wheels has a fixed length and can't borrow slack. A small extra idler lowers the trim for every pinned arc. DynamicSlack's barrier logic assumes one free lower chain; re-check it with extras and with the idler off.
5. **Idler off leaves no pin at that end.** The whole belt minus the sprocket arc is one free chain held by collision only. It may creep or jitter over the end road wheel, or sag oddly when airborne. Test in game. If bad: pin the wrap links of the end road wheel at run time (DynamicSlack-style, re-seated each step to the wheel's current position, because rest positions are hull-fixed).
6. **ID bookkeeping** when removing the idler's TrackWheel: every belt `ID > k` must be renumbered. The no-roller top-run copies carry IDs too. One missed entry anchors links to the wrong wheel.
7. **Harmony and by-ref struct** (`ref TrackHealthSetupInfo`) on the EnableTrackPhysicsInternal postfix. Use the roller-spawner fallback if it misbehaves.
8. **Vanilla load of extras** shows stub models (and can't delete them); test. Undo/redo of Alt-drag and delete goes through vanilla Duplicate/DestroyObject Revert, and Scan re-adopts. SideLink "Mirror sides" off must also give right-side extras their own blueprints (pair by order, as it does for arrays).
9. **Hidden idler via SetActive(false):** some vanilla code may touch its transforms or renderers. Fallback: disable renderers and selection only.

## Address index
| Method | VA |
|---|---|
| TrackAssembly.Initiate / SetInstance / Release | 0x18206BFC0 / 0x18206C7D0 / 0x18206C9D0 |
| TrackAssembly.Build / BuildTrackBlueprint / BuildEndWheels / BuildWheelBuffers | 0x18206CAB0 / 0x18206CD90 / 0x18206EC70 / 0x18206D930 |
| TrackAssembly.GetSingleLayoutBuilder | 0x18206CC40 |
| TrackAssembly.InstantiateFixedWheelAssembly / InstantiateWheelAssembly | 0x18206F270 / 0x18206F510 |
| TrackAssembly.SaveDataInternal / LoadDataInternal / GetBlueprints | 0x18206F700 / 0x18206F890 / 0x18206FBA0 |
| TrackAssembly.EnableBehaviour / DisableBehaviour / BuildDamageModelColliders | 0x182070170 / 0x182071FA0 / 0x182072F60 |
| TrackAssembly.InstantiateGroundSampler / get_ReturnWheelAssemblyCollection | 0x182072BF0 / 0x18206BBE0 |
| WheelMount.Initiate / TrackInitiation / SetInstance | 0x1820931F0 / 0x182093440 / 0x1820938A0 |
| WheelMount.EnableTrackPhysicsInternal / DisableTrackPhysicsInternal | 0x182093A50 / 0x182093EB0 |
| WheelMount.TrackBuildInternal / OnTransformChanged / OnBlueprintModified | 0x182094310 / 0x1820940D0 / 0x182093A00 |
| WheelMount.BuildTrackDamageModelColliders | 0x182095460 |
| WheelMountBlueprint.GetOffset / SetOffset | 0x182099BA0 / 0x18209A000 |
| BeltWheelInfo..ctor (Vector2) / (Vector3 → (z,y)) | 0x181CF1E00 / 0x181CF1E30 |
| BeltPathGeneration.GenerateBeltKeyPoints / PlaceSegments | 0x181CEE190 / 0x181CF09A0 |
| TrackBelt.TrackBuild / ExecuteBeltBuild / InstantiateSegmentController | 0x18209C190 / 0x18209C3C0 / 0x18209DBE0 |
| TrackBehaviour..ctor (wheel flags 0x181CF476B; fixedPatches 0x181CF5480) | 0x181CF3710 |
| TrackEditor..ctor / TrackEditorModule.CreateEditors | 0x1820802B0 / 0x182084FD0 |
| Operations.Duplicate.Execute / DestroyObject..ctor / Execute / Revert | 0x182002E10 / 0x182002510 / 0x182002940 / 0x182002A20 |

## 5. Editor note
`TrackEditorModule.CreateEditors`: when a `WheelMount` is selected, the track is `mount.ParentAssembly` (0xD0) and the mount is passed to the `TrackEditor` ctor. The ctor reads **the passed mount's own** `mountBlueprintSlot` / `wheelBlueprintSlot`. If `parentArray` is null and the mount is not the sprocket, it builds the **idler section** (WheelMountProperties + WheelProperties) on those blueprints. So an extra idler, once `TrackInitiation` has set its ParentAssembly, opens an idler panel that edits its own wheel, size and mount without any editor patch [code]. ExtraArrays' editor swap only reacts to mounts that have a parentArray, so the two don't collide.

## Open items to verify in game
- Belt wrap with an inserted second idler and a tensioner. Belt with an extra array behind the main array (expected crossed today).
- Idler off: the free chain round the end road wheel, rollers on and off.
- Vanilla load: the look of orphan extra fixedWheelMount objects; the extra track key is tolerated.
- `ref TrackHealthSetupInfo` in a Harmony postfix under Il2CppInterop.
- Health and damage of extras in battle (hits, wheel destruction, repair).
