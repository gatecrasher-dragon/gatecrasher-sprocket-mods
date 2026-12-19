# Fuel types: research (tank panel, per-engine fuel draw, ignition)

Static analysis only (Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788). This extends research-powertrain.md §3 (fuel) and
§4 (fire), research-health.md (FuelTank / FuelTankBehaviour fields, leaks) and research-freeform-fuel.md §3. Facts
already listed there are not repeated.

Offsets of reference-type fields include the 0x10 IL2CPP header. VAs are GameAssembly.dll addresses. Scratch
disassembly is in the scratchpad: `fte.txt`, `fs.txt`, `vpe.txt`, `fire.txt`, `hp.txt`, `sup.txt`, `be.txt`, `tbc.txt`.
`disasmg\` there is a copy of the disasm tool with a `GREF <va>` mode (finds RIP-relative references to a global,
which is how the interface call sites below were found); run it with `g.sh`.

**Goal (updated 2026-12-17).**
- Each fuel tank has a fuel type: Gasoline, High octane or Diesel.
- An engine draws only from tanks of its own type. Tanks of other types are ignored by that engine. This is not a
  designer error.
- When a tank is selected, its panel gets a "Fuel type" dropdown and lists:
  - the engines on the vehicle, with the fuel each needs;
  - the tank's capacity;
  - the vehicle's total capacity.
- Ignition when hit: diesel never ignites, gasoline 0.75×, high octane 1.25×.

The engine side already exists: `EngineOptions.FuelOf(EngineBlueprint)` returns `FuelType`. Turbines and radials
need high octane, diesel pistons need diesel, everything else needs gasoline.

**Short answer.**
- **Panel:** postfix `FuelTankProperties.DisplayInternalFuelDesignInterface`. Do not patch `FuelTankEditor.OnGUI`,
  which is a 0x1F-byte tail jump.
- **Storage:** a side dictionary keyed by `FuelTankBlueprint` pointer, with `FuelTankBlueprint.Save` / `Load`
  postfixes (the Drivetrain pattern).
  - **But `FuelTankBlueprint` has no `Clone` override.** Its Clone is the shared MemberwiseClone stub, so a
    `ClonePatch` like Drivetrain's is impossible.
  - Property-edit undo snapshots are MemberwiseClones, so tag them in postfixes on `BlueprintEdit.StartEdit` /
    `FinishEdit` (§1.5).
- **Per-engine draw:** in vanilla, **one `FuelSystem` per powertrain holds every fuel tank on the vehicle**. It is
  built in `VehiclePowertrain.EnableBehaviour`. A postfix there calls `FuelSystem.SetFuelTanks(filtered)` on that same
  object and clears `active`. Nothing runs per tick, and `Pull` is not patched.
  - The battle HUD, `Remaining` / `Capacity` and out-of-fuel all follow automatically.
- **Ignition:** **vanilla fuel tanks never ignite.**
  - The only trigger is a threshold test in `FuelTankBehaviour.OnHealthChanged`, and its sign makes it impossible to
    meet.
  - There is no random roll anywhere in the fire path.
  - So the mod defines the base chance itself: roll it in the existing per-vehicle tick and call
    `FuelTankBehaviour.StartFire()`. Multiply the base chance by 0 / 0.75 / 1.25.

---

## 1. Fuel tank part, blueprint, editor

### 1.1 Components (`Sprocket.Vehicles.FuelTanks`)

`FuelTank : VehicleComponent` implements IFuelTank and IFireSource. Fields:

| Off | Field |
|---|---|
| 0x28 | (base) `vehicleObject` (VehicleObject) |
| 0xD0 | `model` (IVehicleModelComponent) |
| 0xD8 | `behaviour` (FuelTankBehaviour), set by `GetFuelTank` |
| 0xE0 | `boxCollider` |
| 0xE8 | `blueprintSlot` (BlueprintSlot&lt;FuelTankBlueprint&gt;). The blueprint is at `slot+0x30 → +0x38` (see the editor ctor), or use the `BlueprintReference` property |
| 0xF0 | `Dimensions` (Vector3, m) |
| 0xFC | `Axis` (byte) |
| 0x100 | `Shape` (FuelTankType: Box 0, Barrel 1) |
| 0x104 | `capacity` (float, litres) |

Capacity:
- `Build` 0x181DB6200 computes it inline: Box = x·y·z·1000; Barrel = π·(a/2)·(b/2)·len·1000.
- `GetCapacity` 0x181DB6C50 has no callers.
- The `Capacity` getter returns 0x104.

`FuelReserve : VehicleComponent` is the engine's built-in reserve:
- It sits on every engine part (JSON `"capacity": 1`).
- Fields: `Capacity` 0xD0, `behaviour` 0xD8.
- `GetFuelTank` 0x181DB7160 makes a FuelTankBehaviour with no health pool, so it cannot be destroyed.
- It is an `IFuelTank`, so it joins the vehicle-wide tank list (§2).
- It is **not** in the designer's FuelTank totals: `fuelTanks` is a `FuelTank[]`.

`FuelTankBlueprint : Blueprint`:
- Base fields: `Name` 0x10, `Description` 0x18, `LoadedVersion` 0x20, `MarkedAsModified` 0x28.
- Own fields: `Width` 0x30, `Height` 0x32, `Length` 0x34 (ushort, mm).
- `Save(IBlueprintSerializer, BlueprintSaveContext)` 0x181DB7380 and `Load(IBlueprintDeserializer, FileVersion,
  BlueprintLoadContext)` 0x181DB72C0. These are the same signatures as TransmissionBlueprint, so the Drivetrain
  `SavePatch` / `LoadPatch` / `ReadOptionalString` code carries over unchanged.
- **No `Clone` override.** `typeof(FuelTankBlueprint).Clone` resolves to `Blueprint.Clone` 0x181A4F000, which is
  `jmp 0x1804D9FE0`: the IL2CPP MemberwiseClone used by every blueprint type that does not override Clone. **Never
  patch it.**
  - TransmissionBlueprint has its own Clone at 0x181F2BBA0, which is why Drivetrain's ClonePatch works.
  - EngineBlueprint has no Clone override either. EngineOptions and Turbine store their settings by blueprint pointer
    and have no clone handling, so they may have the same undo problem (§1.5). That is worth checking.

### 1.2 Editor classes

`Sprocket.Vehicles.FuelTanks.Editor.FuelTankDesigner : VehicleEditorModule`:
- `CreateEditors(IReadOnlyList<VehicleComponent>, ICollection<DesignerEditor>)` 0x181DB8720 builds one
  `FuelTankEditor` for each selected FuelTank.
- `GetSelection` 0x181DB89D0.

`FuelTankEditor : VehicleComponentEditor<FuelTank>` (the right-hand panel):

| Off | Field |
|---|---|
| 0x28 | (base) `Component` (the FuelTank) |
| 0x50 | `blueprint` (FuelTankBlueprint) |
| 0x58 | `properties` (FuelTankProperties) |
| 0x60 | `fuelTanks` (FuelTank[]), **every FuelTank on the vehicle**. The ctor gets it as gateway → `Target` (IVehicleGateway) → a generic `GetComponents<FuelTank>`-style call |

Its methods:
- `.ctor(FuelTank, IVehicleComponentEditorGateway, FuelTankDesignText)` 0x181DB80A0: base ctor, then blueprint,
  `NewPropertyRegister`, `new FuelTankProperties(bp, text, register)`, then fuelTanks.
- `OnGUI(IGUILayout)` 0x181DB8320: **0x1F bytes**. It is `properties.DisplayInternalFuelDesignInterface(layout)` as a
  tail jump. Do not patch it.
- `OnComponentRebuilt()` 0x181DB8340: sums over `fuelTanks`:
  - total capacity = Σ `FuelTank.capacity` (0x104);
  - total mass and cost come from `GetResource`;
  - the selected tank's values come from the component.

  It writes the six FloatProperties through their virtual setter. `OnRebuild` is inlined.

`VehicleDesigner.FuelTanks.FuelTankProperties : PropertyGroup<FuelTankBlueprint>`:
- `Target` is the blueprint (the base PropertyGroup property).
- Fields: `text` 0x38, `capacity` 0x40, `mass` 0x48, `totalCapacity` 0x50, `totalMass` 0x58, `cost` 0x60,
  `totalCost` 0x68.

`FuelTankDesignText` fields: `Capacity` 0x10, `Total` 0x18, `Selected` 0x20, `FuelTank` 0x28, `Fuel` 0x30, `Mass` 0x38,
`Cost` 0x40.

### 1.3 What the panel draws today

`DisplayInternalFuelDesignInterface(IGUILayout layout)` 0x181DB4550 (~0x318 bytes, non-leaf, main-thread UI):

1. `layout.BeginDropdown(text.Selected, expanded = true, null)`. This is IGUILayout slot 0.
2. `Readonly(capacity)`. This is IGUIElementDrawer slot 0x1C.
3. `Readonly(mass, icon)` and `Readonly(cost, icon)`. This is slot 0x1E, with icons from `GameIcons.GetOrDefault`.
4. `EndDropdown()`. This is slot 1.
5. `BeginDropdown(text.Total)`, then `Readonly(totalCapacity)`, `Readonly(totalMass, icon)`,
   `Readonly(totalCost, icon)`, then `EndDropdown()`.

So the vehicle total capacity is already on the panel ("Total" section). The method has no other caller: it is
reached only by the OnGUI tail jump, so a postfix affects only this panel.

### 1.4 Adding the rows

- **Hook:** postfix `FuelTankProperties.DisplayInternalFuelDesignInterface(IGUILayout layout)`. It draws after the
  Total section. Use the Drivetrain code: `new IGUIElementDrawer(layout.Pointer)`.
  - `Dropdown("Fuel type", IReadOnlyList<string>{"Gasoline","High octane","Diesel"}, index, UnityAction<int>, null)`.
  - Info lines: `InfoField(string text, int lines)` or `Header(string)`. Optionally wrap them in
    `layout.BeginDropdown("Fuel", true, null)` … `EndDropdown()`.
  - Labels only, no tooltips.
- **Blueprint:** `__instance.Target`.
- **Component and vehicle:** postfix `FuelTankEditor..ctor` 0x181DB80A0 and record `properties pointer → editor`.
  The editor gives:
  - the tank: `editor.Component` (0x28);
  - every tank: `editor.fuelTanks` (0x60);
  - the vehicle: `tank.vehicleObject` (0x28) → `reader` (VehicleObject 0x58, `IVehicleObjectReader`) → `Items`.
- **Rows to draw:**
  - Engines fed: walk `reader.Items`, each `VehicleObject.behaviours` (0x38), `TryCast<CombustionEngine>()`. Read
    `ce.Blueprint` (blueprintSlot 0xD8) and `EngineOptions.FuelOf(bp)`. The same walk is used in Designer.cs.
    - Vanilla has exactly one engine.
    - Show every engine with the fuel it needs and whether this tank feeds it (same type). The name can come from
      `ValidationUtils.GetPartLocalizedName` or from the layout and litres.
  - Tank capacity: `tank.capacity` (0x104) or `properties.capacity`.
  - Vehicle total: `properties.totalCapacity`, or Σ over `editor.fuelTanks`.
    - Per-type totals: the same sum, filtered by each tank's blueprint tag.
    - Add the engine's 1 L `FuelReserve` only if wanted: vanilla's total excludes it.
- **On dropdown change:**
  - set the tag;
  - call `bp.MarkModified()` (0x181CC1CD0). It raises `MarkedAsModified`, so the tank rebuilds, the vehicle is
    dirty, and `OnComponentRebuilt` refreshes the panel.
  - Undoable variant: wrap the change in `editor.NewBlueprintEditFrame("Fuel type", bp, null,
    editor.GetNewOperationGroupID(), mode)` (an IDisposable). This needs §1.5.

### 1.5 Keeping the tag through undo, copy and duplicate

- Copy, paste, duplicate and mirror go through `BlueprintCopier` (Save → Load), so the Save and Load postfixes cover
  them.
- **Property-edit undo** works like this:
  - `BlueprintEditFrame` → `BlueprintEdit` has fields `target` 0x10, `initial` 0x18, `final` 0x20.
  - `StartEdit` 0x181CC3E10: `initial = clone(target)`, through the virtual `Clone()`. For a fuel tank that is a
    MemberwiseClone, so **the side dictionary has no entry for the clone**.
  - `FinishEdit` 0x181CC3EA0: `final = clone(target)`.
  - `Undo` 0x181CC3FB0 / Redo: `Blueprint.Copy(initial/final, target)` 0x181CC1DD0, which is SaveInternal then
    LoadInternal into target.
  - With the Drivetrain-style Load ("missing key ⇒ remove the entry"), **undoing a resize would reset the tank to
    Gasoline.**
- **Fix (recommended):** postfix `BlueprintEdit.StartEdit` and `FinishEdit`. If `target` is a FuelTankBlueprint,
  copy its tag onto `initial` (or `final`).
  - Both methods are small but not leaves, run on the main thread and are unique bodies.
  - They run for every blueprint edit, so return after one `TryCast`.
- **Fallback:** if the snapshots carry no tag, make Load keep the current tag when the key is missing. This is
  correct for every Copy-based undo except undoing the fuel-type change itself. That case can use a mod operation.
- `BlueprintOperations.CreateCoroutineEdit` may use another edit class. Check whether fuel-tank resize uses it.

---

## 2. Fuel system: tank to engine wiring

### 2.1 Battle (and designer test drive)

`VehiclePowertrain.EnableBehaviour(IBehaviourEnableContext ctx)` 0x181EB8D60
(`Sprocket.Vehicles.Powertrains.Layouts`, ~0x4B0 bytes, main thread, once per spawn):

1. `healthSource = ctx` (IBehaviourEnableContext slot 1).
2. `behaviour (0x118) = layoutFactory (0x110).GetBehaviour(this, healthSource)` (slot 3). This goes through
   `ClutchBrakingPowertrain` / `TwinTransmissionPowertrain.GetBehaviour`, then `CombustionEngine.GetBehaviour`
   0x181D9C9F0. GetBehaviour caches `CombustionEngine.behaviour` 0xD0.
3. It copies two values from the steering-controls blueprint into the behaviour.
4. **It gets `tanks` = every `IFuelTank` component on the vehicle:** `vehicleObject (0x28).reader (0x58)` → generic
   get-components. This includes FuelTank and FuelReserve.
5. `arr = new IFuelTankBehaviour[n]`, and for each tank `arr[i] = tank.GetFuelTank(healthSource)` (IFuelTank slot 2).
   - `FuelTank.GetFuelTank` 0x181DB5E10 creates the health pool, the behaviour and the leak wiring. It does **not**
     cache.
   - `FuelReserve.GetFuelTank` 0x181DB7160.
6. `fs = IFuelSystemFactory.Factory.CreateFuelSystem()`. Here that is `VehiclePowertrainFactories.CreateFuelSystem`
   0x1820E6FC0, which makes `new FuelSystem` with `tanks = Array.Empty`.
7. `fs.SetFuelTanks(arr)` (IFuelSystem slot 0).
8. `behaviour.Engine (PowertrainBehaviour 0x60, IPowertrainEngine).FuelSource = fs` (slot 5).
   - This is `EngineBehaviour.set_FuelSource` → field 0x10.
9. `controls (0x158).0xD8 = behaviour`.

So in vanilla:
- There is **one VehiclePowertrain with one engine, and its FuelSystem holds every tank and reserve on the
  vehicle.**
- A second powertrain would build its own FuelSystem over the same tanks and call `GetFuelTank` again, which would
  make duplicate pools. That does not happen in vanilla.

Afterwards `FuelTankAssemblyStage.Execute` 0x181DB4AB0 reads each `IFuelTank.Behaviour`, skipping nulls, and adds
`FuelTankVehicleModule(tanks)`:
- Its `Update` 0x181DB4E00 calls `IFuelTankBehaviour.Update(dt)` (leaks) on **all** tanks.
- So tanks of the wrong type still leak and burn.

`Sprocket.Vehicles.Powertrains.FuelSystem` (IFuelSystem, IFuelProvider):

| Off | Field |
|---|---|
| 0x10 | `tanks` (IFuelTankBehaviour[]) |
| 0x18 | `active` (IFuelTankBehaviour, the current tank) |

Its methods:
- `.ctor()` 0x1820DCE90.
- `.ctor(tanks)` / `SetFuelTanks(tanks)`: **both are 0x1820DCED0 (identical-code folded)**. It stores the array and
  throws ArgumentException on a null element.
- `Pull(float desired)` 0x1820DD900:
  - if `active` is null or below the threshold, it picks one with `TryGetFirstAbove(min, ref active, max)`
    0x1820DD810;
  - it consumes from `active` and repeats for the remainder.
- `ConsumeFromAll` 0x1820DDAA0, and `Remaining` / `Capacity` / `LeakRate` / `FillFraction` / `CurrentTank`
  (iterate `tanks`).

Who reads the provider:
- `EngineBehaviour.Update` → `fuelSystem (0x10).Pull(...)`. When it gets less than requested, the engine shuts down
  with OutOfFuel (2).
- `VehiclePowertrainBehaviourModule.FuelProvider` 0x1820E5B60 = `powertrain (0x20).Engine (0x60).FuelSource`. It is
  read by the HUD (`VehicleMovementInfo.activeFuel`, `DisplayFuel(amount, capacity)`).
- Turbine.cs caches `EngineBehaviour+0x10` as its `Fuel`.

### 2.2 Per-engine filtering (recommended)

Postfix `VehiclePowertrain.EnableBehaviour(IBehaviourEnableContext context)`. It is large, main thread and runs once
per vehicle spawn:

1. Read `pb = __instance.behaviour` (0x118), then `eng = pb.Engine` (0x60) → `TryCast<EngineBehaviour>()`, then
   `fs = eng.fuelSystem` (0x10) → `TryCast<FuelSystem>()`. Return if any of them is null.
2. Find the engine's CombustionEngine: the one among `vehicleObject.reader.Items[*].behaviours` whose `behaviour`
   (0xD0) pointer equals `eng.Pointer`. Or record `behaviour → CombustionEngine` in a `CombustionEngine.GetBehaviour`
   postfix (0x181D9C9F0, non-leaf; it caches, so record on the first call).
   - `need = EngineOptions.FuelOf(ce.Blueprint)`.
3. Build a map from tank behaviour to owner over the same objects:
   - `FuelTank.behaviour` (0xD8) → the FuelTank, whose type is the tag of `tank.blueprintSlot` blueprint (default
     Gasoline);
   - `FuelReserve.behaviour` (0xD8) → the reserve.
4. `keep` = the elements of `fs.tanks` (0x10) whose owner is either:
   - a FuelTank tagged `need`, or
   - a FuelReserve on the **same VehicleObject as the engine** (the engine's own 1 L reserve).
   An unknown owner is kept (safer).
5. `fs.SetFuelTanks(new Il2CppReferenceArray<IFuelTankBehaviour>(keep))`, then `fs.active = null`.
   - These are calls, not patches.
   - Do not pass null elements.
   - An empty array is fine: Pull returns 0 and the engine stops with OutOfFuel.

Notes:
- The provider object stays the same, so the HUD, `GetConsumedFuelAtTopSpeed`, Turbine's cached pointer and
  OutOfFuel behave the same and show only the matching fuel.
- Wrong-type tanks keep their pools, leaks and fire source in `FuelTankVehicleModule` and the fire module. They just
  never feed this engine.
- With more than one engine (one per VehiclePowertrain), each postfix run filters its own FuelSystem, so mixed
  vehicles work. The duplicate-pool problem (§2.1 step 5) remains: it is vanilla's.
- This needs no per-tick hook. `Pull` / `TryGetFirstAbove` are hot paths and should not be patched for this.

### 2.3 Designer: tanks ↔ engines, totals, range

- **Tank → engines:** in the designer, every tank feeds every engine (vanilla). Filtering is by type only, so "feeds"
  means `FuelOf(engine) == tag(tank)`. List the engines as in §1.4.
- **Engine → tanks:** walk `reader.Items` the same way for FuelTank components with that tag. Optionally add
  `FuelReserve.Capacity` (0xD0) on the engine's object.
- **Vehicle total:** `FuelTankEditor.fuelTanks` (0x60), Σ capacity. Vanilla shows it as "Total". For "usable by
  engine X", filter by type.
- **Range / supplies:** the only designer fuel-capacity check is scenario-only:
  - `SuppliesScenarioVehicleEditorPlugin.UpdateCriterion` 0x181EAC650:
    - fields: `fuelCapacityCriterion` 0x20, `editor` 0x28, `fuelTanks` (List&lt;IFuelTank&gt;, including reserves)
      0x30;
    - `RequiredFuelCapacity` (crit 0x14) = powertrain `GetConsumedFuelAtTopSpeed(distance)` × k;
    - `CurrentFuelCapacity` (crit 0x10) = Σ `IFuelTank.Capacity`.
  - `MinFuelCapacityCriterion` (`CurrentFuelCapacity` 0x10, `RequiredFuelCapacity` 0x14, `DistanceSinceLastRefuel`
    0x18), with `Validate` 0x181EACBC0.
  - To make it follow fuel types, postfix UpdateCriterion and overwrite crit 0x10 with the capacity matching the
    engine's fuel.
  - There is no other range readout in the designer. The engine panel shows fuel per rev / fuel use only.

---

## 3. Designer validation (low priority, no longer required)

- Pattern: postfix `AllComponentsUnobstructedCriterion.Validate(IValidationIssueCollection collection)` and call
  `collection.Add(new ValidationIssue(text))`. Designer.cs already does this twice (battery, ERA). Iterate
  `__instance.register.Items`.
- Wrong fuel is no longer an error. A useful optional warning: "No <fuel> tank for engine", because the engine would
  run only on its 1 L reserve.
- For scenarios, the `MinFuelCapacityCriterion` route (§2.3) already flags insufficient fuel once its capacity is
  filtered.

---

## 4. Fire on hit

### 4.1 What vanilla does

`FuelTank.OnHealthChanged(IDurable, HealthChangeInfo)` 0x181DB6030:
- It is subscribed to the tank's pool in GetFuelTank.
- It calls `FuelTankBehaviour.OnHealthChanged(HealthInfo, HealthChangeInfo)` 0x181DB57D0, then set_HealthFraction.

Structs:
- `HealthInfo { Current 0x0, Max 0x4 }`.
- `HealthChangeInfo { OldValue 0x0, NewValue 0x4, Modifiers (DamageModifiers: Piercing 0x8, BluntForce 0xC,
  Pressure 0x10, Thermal 0x14) }`.

The behaviour handler:
1. Leak threshold and rate: see research-health.md.
2. Fire test: `x = -((New−Old)·Mod.Thermal + (New−Old)·Mod.Piercing)`. If `x > Max · 0.5` (constant [183FB2980] =
   0.5) and `fireStarted` (0x20) is 0:
   - it sets `fireStarted = 1`;
   - it invokes `FireStarted` (0x28) with `new FireStartEventArgs { FireDuration (0x10) = 3.0 }`.
3. **This can never be true:**
   - `HealthPool.HealthDelta(value, hitMods)` 0x181DD8010 adds `poolMod·hitMod·(Σ poolMod·hitMod)·value` into
     `accumulatedDelta` (pool 0x30), which is negative for damage.
   - `NotifyHealthChanges` 0x181DD8230 passes `{Old = published 0x2C, New = current 0x20, Modifiers =
     accumulatedDelta}`.
   - (New−Old) < 0 and Mod < 0, so both products are ≥ 0 and x ≤ 0.
   - The same holds for healing.
   - **Vanilla fuel tanks never catch fire.**

`FuelTankBehaviour.StartFire()` 0x181DB56B0:
- Same effect with no condition: `fireStarted = 1`, then `FireStarted(this, {3.0})`.
- It has no callers or references in the binary.

How the fire reaches the vehicle:
- `FuelTank.add_FireStarted` 0x181DB5980 forwards to `behaviour.FireStarted`, only when `behaviour` (0xD8) is set.
- `FireControlAssemblyStage` subscribes the vehicle's IFireSources. Fuel tanks get their behaviour in the powertrain's
  EnableBehaviour, presumably before this stage. Verify in game that the tank's FireStarted has a subscriber.
- `FireControlVehicleModule.OnFireSourceFireStarted` 0x182109570 → `StartFire(duration)` 0x1821095F0:
  - if the vehicle is not burning: onFire, progress 0, duration 3, effects at up to 2 fire exits;
  - if it is burning: `duration += 3` (stacking).
  - **No random roll anywhere** on this path.

### 4.2 Mod ignition roll

- There is no vanilla chance to scale, so the mod defines the base. Suggested base, with config: per damaging event
  on a tank, `p = clamp01(BaseChance × (HP lost / max HP))`. A "large-hit" rule is another option (for example HP
  lost ≥ X% gives a chance P), which is what the dead vanilla code intended.
- Then multiply p by the type factor: Diesel 0, Gasoline 0.75, High octane 1.25.
- **Where to roll (safest):** the existing per-vehicle tick (`VehicleTickPatch`, a VehicleHealthRegister.Update
  postfix, runs after the vehicle's health handlers).
  1. For each `ModuleInfo` with Kind == FuelTank, compare `pool.current` (Raw `PoolCurrent`, 0x20) with the value
     last seen.
  2. On a drop: if the type is not Diesel, the roll succeeds, the behaviour's `fireStarted` (0x20) is 0 (vanilla's
     one-fire-per-tank latch, optional), and the behaviour is not null, then call
     `tank.behaviour.StartFire()` (FuelTank 0xD8).
  - Main thread. No struct-parameter hook. Repairs (HP up) are ignored.
- **Alternative:** a postfix on `FuelTank.OnHealthChanged` 0x181DB6030. It passes the 24-byte `HealthChangeInfo` by
  value (hidden pointer on x64), which Il2CppInterop / Harmony marshalling has crashed on before in the ammo mod.
  Use it only if the tick timing is too coarse.
- Do not touch `FireControlVehicleModule.StartFire`: it is vehicle-wide and does not know the tank.

---

## 5. Hook safety

**Safe to postfix (non-leaf, main thread):**

| Method | VA | Use |
|---|---|---|
| `FuelTankProperties.DisplayInternalFuelDesignInterface(IGUILayout)` | 0x181DB4550 | dropdown and info rows |
| `FuelTankEditor..ctor(FuelTank, IVehicleComponentEditorGateway, FuelTankDesignText)` | 0x181DB80A0 | map properties → editor / component |
| `FuelTankEditor.OnComponentRebuilt()` | 0x181DB8340 | optional: cache per-type totals |
| `FuelTankBlueprint.Save` / `Load` | 0x181DB7380 / 0x181DB72C0 | tag persistence |
| `BlueprintEdit.StartEdit()` / `FinishEdit()` | 0x181CC3E10 / 0x181CC3EA0 | copy the tag onto undo snapshots (TryCast filter) |
| `VehiclePowertrain.EnableBehaviour(IBehaviourEnableContext)` | 0x181EB8D60 | per-engine tank filtering |
| `CombustionEngine.GetBehaviour(IHealthPoolSource)` | 0x181D9C9F0 | optional: map engine behaviour → part |
| `SuppliesScenarioVehicleEditorPlugin.UpdateCriterion()` | 0x181EAC650 | scenario capacity by type |
| `AllComponentsUnobstructedCriterion.Validate` | (already patched) | optional warnings |
| `VehicleHealthRegister.Update` | (already patched) | ignition roll |

**Call, never patch:**
- `FuelSystem.SetFuelTanks` / `.ctor(tanks)`: both are **0x1820DCED0**, identical-code folded.
- `FuelTankBehaviour.StartFire` 0x181DB56B0.
- `Blueprint.MarkModified` 0x181CC1CD0.

**Never patch:**
- `FuelTankEditor.OnGUI` 0x181DB8320: 0x1F-byte tail jump. Patch DisplayInternalFuelDesignInterface instead.
- `Blueprint.Clone` 0x181A4F000 (`jmp 0x1804D9FE0`, the shared MemberwiseClone). `typeof(FuelTankBlueprint).Clone`
  and `typeof(EngineBlueprint).Clone` both resolve to it.
- `Blueprint.CloneForEdit<T>` 0x1807DAA80 (shared generic) and the clone helper 0x1803681B0.
- `EngineBehaviour.get_FuelSource` 0x180573780 / `set_FuelSource` 0x180573790: 2-instruction shared field stubs.
- `FuelSystem.Pull` 0x1820DD900 and `TryGetFirstAbove` 0x1820DD810: per-tick hot path, and not needed.
- `FuelTankBehaviour.Consume` 0x181DB5550, `Update` 0x181DB5760, `SetLeakRate` 0x181DB55A0; `FuelTank.SetLeakRate`
  0x181DB6FF0; `FuelTank.DisableBehaviour` 0x181DB61F0; all `get_*`.
- `FuelTankVehicleModule..ctor` 0x181DB4D90 (tiny).
- `FuelTank.GetCapacity` 0x181DB6C50: inlined in Build, so patching it does nothing.
- `HealthChangeInfo.get_PierceDelta` 0x181DD7DC0 and the other delta getters (leaves). `HealthPool.HealthDelta(float)`
  0x181DD8190 (leaf).
- The FireControl leaves (`StartFire` 0x1821085D0, `ExtinguishUpdate`, `GetDamage`).
- The shared `ret` stub 0x18054D0D0.
- No job or worker-thread code is involved: fuel draw, leaks and fire all run on the main thread.

## 6. VA index

| Method | VA |
|---|---|
| FuelTankEditor..ctor / OnGUI / OnComponentRebuilt | 0x181DB80A0 / 0x181DB8320 / 0x181DB8340 |
| FuelTankProperties..ctor / DisplayInternalFuelDesignInterface / OnRebuild | 0x181DB3CE0 / 0x181DB4550 / 0x181DB4870 |
| FuelTankDesigner..ctor / CreateEditors / GetSelection | 0x181DB8620 / 0x181DB8720 / 0x181DB89D0 |
| FuelTank.GetFuelTank / OnHealthChanged / add_FireStarted / Build | 0x181DB5E10 / 0x181DB6030 / 0x181DB5980 / 0x181DB6200 |
| FuelReserve.GetFuelTank | 0x181DB7160 |
| FuelTankBehaviour.StartFire / OnHealthChanged | 0x181DB56B0 / 0x181DB57D0 |
| FuelTankAssemblyStage.Execute | 0x181DB4AB0 |
| FuelTankVehicleModule..ctor / Update | 0x181DB4D90 / 0x181DB4E00 |
| VehiclePowertrain.EnableBehaviour | 0x181EB8D60 |
| VehiclePowertrainFactories.CreateFuelSystem | 0x1820E6FC0 |
| FuelSystem..ctor() / SetFuelTanks(=ctor(tanks)) / TryGetFirstAbove / Pull / ConsumeFromAll | 0x1820DCE90 / 0x1820DCED0 / 0x1820DD810 / 0x1820DD900 / 0x1820DDAA0 |
| VehiclePowertrainBehaviourModule.get_FuelProvider | 0x1820E5B60 |
| CombustionEngine.GetBehaviour | 0x181D9C9F0 |
| SuppliesScenarioVehicleEditorPlugin.UpdateCriterion / MinFuelCapacityCriterion.Validate | 0x181EAC650 / 0x181EACBC0 |
| BlueprintEdit.StartEdit / FinishEdit / Undo; Blueprint.Copy / MarkModified / Clone | 0x181CC3E10 / 0x181CC3EA0 / 0x181CC3FB0; 0x181CC1DD0 / 0x181CC1CD0 / 0x181A4F000 |
| HealthPool.HealthDelta(v, mods) / NotifyHealthChanges | 0x181DD8010 / 0x181DD8230 |
| FireControlVehicleModule.OnFireSourceFireStarted / StartFire | 0x182109570 / 0x1821095F0 |
