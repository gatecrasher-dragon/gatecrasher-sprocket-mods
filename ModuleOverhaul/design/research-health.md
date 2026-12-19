# Module health research (vanilla Sprocket)

Read-only research from the GameAssembly.dll disassembly and the interop signatures (Unity 6000.3.21f1, IL2CPP, BepInEx be.788). **Nothing here was tested in game.**

Conventions:
- VAs are GameAssembly.dll addresses (image base 0x180000000).
- Object field offsets include the 0x10 IL2CPP header. Struct (value type) offsets start at 0.

Tools:
- Method bodies: `tools\disasm` (`dotnet run --project tools\disasm -- <game dir> Type::Method`).
- Field offsets: the same tool with `FIELDS <type>`.
- Lambda and local-function bodies need a "contains" name match. The scratch copy `disasmc` does this (scratchpad, not durable).

## 1. The health system (Sprocket.HealthSystems)

### HealthPool (class, implements IDurable)

| Offset | Field | Notes |
|---|---|---|
| 0x10 | `next` HealthPool | Chain of pools linked under the same id (LinkHealthPool). |
| 0x18 | `register` HealthRegister | |
| 0x20 | `current` float | **Current health.** |
| 0x24 | `max` float | **Max health.** |
| 0x28 | `hasChanged` bool | |
| 0x29 | `released` bool | |
| 0x2C | `publishedHealthValue` float | Value at the last notify; becomes OldValue. |
| 0x30 | `accumulatedDelta` DamageModifiers | Per-type sum of the deltas applied since the last notify. |
| 0x40 | `HealthChanged` HealthChange delegate | |
| 0x48 | `DamageModifiers` (backing field) | The pool's resistances, (Piercing, BluntForce, Pressure, Thermal). |

Value types used by the pool:
- `HealthInfo` {Current 0x0, Max 0x4}. `Fraction` = Current/Max; `Alive` = Current > 0.
- `HealthChangeInfo` {OldValue 0x0, NewValue 0x4, Modifiers 0x8}. Its `Pierce/Blunt/Pressure/ThermalDelta` properties = (New - Old) × the matching component of Modifiers.
- `DamageModifiers` {Piercing, BluntForce, Pressure, Thermal}. Static presets: Default, PiercingDamage, BluntForceDamage, PressureDamage, ThermalDamage.

**`HealthPool.HealthDelta(float value, DamageModifiers mods)`** (0x181DD8010):
1. It computes `delta = value × Σ(pool.DamageModifiers[i] × mods[i])`.
2. It adds `poolMod[i] × delta` to `accumulatedDelta`.
3. It clamps `delta`:
   - a positive (healing) delta is capped at `max - current`;
   - a negative delta is capped at `-current`.
4. It does `current += delta`, sets `hasChanged` and `register.healthChanged`, and returns the applied delta.
5. **No event fires here.**

Other HealthPool methods:
- `HealthDelta(float)` (0x181DD8190) does the same with no modifiers.
- `SetMaxHealth(v)` (0x181DD8200) sets `max = max(v, 0)` and marks the pool changed. It does NOT touch `current`.
- `get_Alive` (0x181DD7FE0) returns `current > 0`. It is a 5-instruction leaf.

**Healing works through the same call.** A positive value heals, capped at max, and there is no "dead" latch in the pool.
- `HealthUtils.FullyHeal(IDurable)` (0x181DD8EA0) = `HealthDelta(max - current, DamageModifiers.Default)`.
- `HealthUtils.Kill` (0x181DD8F70) = `HealthDelta(-current, Default)`.
- `HealthUtils.SetHealthFraction(durable, f)` (0x181DD9020) clamps f to 0..1, then calls `HealthDelta(max×f - current)` through the IDurable interface.
- Caveat: these helpers multiply by `Σ(poolMods × Default)`. With a pool such as tracks (0.05, 0.95, 0, 0) the sum is 1. With (1,1,1,1) the sum is 4, but the clamp to `max` still makes FullyHeal reach max exactly. SetHealthFraction to a value BELOW the current health would overshoot, ×4 on a (1,1,1,1) pool, if Default is (1,1,1,1). Writing `current` (+0x20) directly and then calling `MarkHealthModified` is exact.

### HealthRegister (0x10 `register` List<HealthPool>, 0x18 `lookup` Dictionary<int,HealthPool>, 0x20 `healthChanged`)
- `Create(id, initial, max)` (0x181DD82D0):
  - It sets DamageModifiers = `DamageModifiers.Default`, then `current = publishedHealthValue = max(initial,0)` and `max = max(max,0)`.
  - If the id already exists, the new pool is chained via `next`, and the lookup is overwritten with the new pool.
- `HealthDelta(id, value, mods)` (0x181DD89D0) applies to the pool for that id, then walks `next`. **Each linked pool receives the delta the previous one actually applied.**
- `NotifyHealthChanges` (0x181DD8890): for every pool with `hasChanged`, it calls `HealthPool.NotifyHealthChanges` (0x181DD8230).
  - That raises `HealthChanged(pool, HealthChangeInfo(publishedHealthValue, current, accumulatedDelta))`.
  - Then it sets `publishedHealthValue = current`, zeroes accumulatedDelta and clears hasChanged.

### VehicleHealthRegister (Sprocket.Vehicles, VehicleFramework)

| Offset | Field |
|---|---|
| 0x10 | `entries` List<VehicleComponentHealth{Owner, HealthPool}> |
| 0x18 | `objectReader` |
| 0x20 | `register` HealthRegister |
| 0x28 | `healthDelta` float (net change this frame) |
| 0x30 | `Changed` EventHandler<VehicleHealthChangeEventArgs> |

- `CreateHealthPool(id, max)` (0x181FCE5E0):
  1. It finds the VehicleComponent `owner` from `id` through objectReader.
  2. It calls `register.Create(owner.VUID [VehiclePart+0x20], max, max)` and subscribes its own `OnHealthChanged`.
  3. It appends `(owner, pool)` to `entries`.
  4. **Pool id == the component's VUID.**
- `CreateHealthPoolInternal(owner, max)` (0x181FCE810) does the same with the owner passed in.
- `LinkHealthPool(pool, id)` (0x181FCEB30) tail-jumps to `HealthRegister.Add`. The tracks use it so that wheels and axles hit the track pool.
- `OnHealthChanged` (0x181FCE990, 0x16 bytes, **do not patch**): `healthDelta += New - Old`.
- `Update` (0x181FCEB60) runs once per frame. If anything changed, it calls `HealthPool.NotifyHealthChanges` for each changed pool (inlined loop), then raises `Changed(NetChange)` and resets healthDelta.
  - **All module health handlers run from here, once per frame, with that frame's damage batched.** A handler sees the summed damage of everything that hit the module in that frame.
- Damage entry: `IDamageApplier.HealthDelta(id, value, DamageModelDamageModifiers)` is the explicit interface method on VehicleHealthRegister. It converts the modifiers and calls `HealthRegister.HealthDelta`.

**Where module pools live:** most modules do not keep the pool in a field. CrewSeat is the exception (`healthPool` +0xF8), and so is TransmissionBlock (`behaviourHealthPool` +0x108). To find any module's pool, scan `VehicleHealthRegister.entries` for `Owner == component`. Alternatively, keep the `__result` of a CreateHealthPool postfix keyed by `owner`, which is the last entry at postfix time.

**Common handler pattern** (all modules):
- `f = Current/Max`, then the virtual `VehicleComponent.set_HealthFraction(f)` (vtable +0x1B8, base 0x181FD0660). The base writes `VehicleComponent.healthFraction` (+0x4C) and tints the overlay renderers.
- Overrides forward f to the module's behaviour.

**DamageModifiers are overwritten by most modules right AFTER CreateHealthPool returns.** The AmmoOverhaul `CreateHealthPool` postfix therefore logs only the defaults (1,1,1,1), and `ModuleHealth.cs`'s note that every pool is (1,1,1,1) is wrong for the modules marked † below. Order is (Pierce, Blunt, Pressure, Thermal):

| Module | Max HP | DamageModifiers |
|---|---|---|
| CrewSeat | 100 | default (1,1,1,1) |
| Radio | 100 | default |
| Cannon | 500 | default |
| TraverseMotor | 100 | default |
| LayingDrive † | 100 | (1, 0.5, 0.25, 0) |
| AmmoRack † | 100 | (2, 0.25, 0, 0.1) |
| CombustionEngine † | 500 | (1, 0.25, 0.01, 0) |
| TransmissionBlock † | 500 | (1, 0.25, 0.01, 0) |
| FuelTank † | 100 | (1, 0, 0.05, 0) |
| FuelReserve | none | no pool: indestructible |
| TrackAssembly † | Thickness_mm × Width_mm + 10000 | (0.05, 0.95, 0, 0) |

Destroyed modules:
- **Can a destroyed module be re-enabled?** Every handler recomputes its state from the current health on every change, and no handler calls `DisableBehaviour`. That method is battle teardown only. So healing the pool above 0 brings every module back.
- The engine is the exception: after the heal, the engine must also be restarted (see §2 engine).
- Lost fuel and cooked-off rounds are not restored.

## 2–4. Crew seats and radio

### CrewSeat (Sprocket.Vehicles.CrewSystems.CrewSeat)
Fields: postureArmature 0xD0, seatCollider 0xD8, collisionMesh 0xE0, **healthPool 0xF8**, **operatorDefinition (OperatorSeat) 0x100**, blueprintSlot (CrewSeatBlueprint) 0x118, postureBlueprintRef 0x120.

Setup and health handler:
- `EnableBehaviour` (0x1820C7660, ~0x108 bytes; ends in a tail-jump to the add_HealthChanged helper):
  - It creates the pool with `CreateHealthPool(VUID, 100 [0x183FB392C])`, stores it at +0xF8, and subscribes `OnHealthChanged`.
  - It does not set modifiers.
- `OnHealthChanged` (0x1820C7580, ~0xD4 bytes):
  - It sets `f = Current/Max` and calls `set_HealthFraction(f)` (visual).
  - If `operatorDefinition.activeBehaviour` (OperatorSeat +0x38) is not null, it does `activeBehaviour.HealthFraction = this.HealthFraction` (IVehicleOperatorBehaviour slot 3).
- The behaviour is a `CrewMember` {Context 0x10, **HealthFraction 0x18**, **BaseEfficiency 0x1C**}. It is created in `CrewSeat.Create(handle)` (0x1820C8D90) with HealthFraction = 1 and BaseEfficiency = `CrewSeatBlueprint.BaseEfficiency` (+0x30).

At zero:
- `CrewMember.get_Enabled` (0x1820C91D0, leaf) returns `HealthFraction > 0`.
- `Operator.Update` (0x181D4C9C0, CrewBehaviour) reads `Context.Enabled` every update and sets the `OperatorFlags.Enabled` bit (+0x50).
  - When the crew member is disabled, the operator drops its active role (activeRole +0x30 = null).
  - The workspace then re-assigns roles to the other crew.
- `InjectedTask.Perform` (0x181F6C550) gives the task `efficiency = op.Enabled ? Context.BaseEfficiency : 0`.

Partial damage:
- **None.** BaseEfficiency is not scaled by HealthFraction anywhere on this path, so a crewman at 1 HP works at full speed.
- `EfficiencyModifiers` {Base, Command, Workspace, Health}. Its `CombinedEfficiency` (0x1820BBFD0) is the product of the four, but it has no callers (it is inlined or unused).

Speed multiplier for crew:
- Write `CrewMember.BaseEfficiency` (+0x1C) from a postfix on `CrewSeat.OnHealthChanged`. Reach the CrewMember through `seat.operatorDefinition(+0x100).activeBehaviour(+0x38)`, or keep the one `CrewSeat.Create` returns.
- Alternatively, scale `TaskUpdateResources.Efficiency` in a prefix on the large consumers. Per the weapons section these are `LoadContributeTask.Contribute` (0x181D60C10) and `GunLayer.ExecuteUpdateEnd` (0x181D5FA60).
- Operator travel speed: `Operator.travelSpeed` (+0x4C) = `0.5 + 0.5 × commandEfficiency`, written in `Operator.Update`.

Size and mass:
- The seat has no box. Use `VehicleComponent.LocalBounds`, the `seatCollider` mesh (+0xD8) or `collisionMesh` (+0xE0).
- Mass comes from the static `CrewSeat.CrewMemberMass` / `CrewSeatBlueprint.Mass`, or `GetMass(MassType.Crew)`.

### Radio (Sprocket.Vehicles.Radios.Radio)
Fields: model 0xD0, **size Vector3 0xD8** (from RadioComponentDefinition.size; the part's physical box), **behaviour (RadioBehaviour) 0xE8**.

Setup and health handler:
- `EnableBehaviour` (0x1820FE510, ~0x128 bytes; ends in a tail-jump):
  - It creates `new RadioBehaviour(MaxRange = 10000)` (the constant 0x2710 is hard-coded) and stores it at +0xE8.
  - Then it creates the pool with `CreateHealthPool(VUID, 100)`, default modifiers, and the lambda handler.
- Handler `<EnableBehaviour>b__9_0` (0x1820FE650): `behaviour.functional (+0x14) = NewValue > 0`.
  - It does **not** call set_HealthFraction, so the radio's overlay tint never changes.
- RadioBehaviour {**MaxRange uint 0x10**, **functional bool 0x14**}.

How range is read:
- `RadioBehaviour.get_TransmitterInfo` (0x1820FE6C0) and `RadioOperateTask.get_TransmitterInfo` (0x1820FEEF0) return `Range = MaxRange` when functional (and, for the task, when `operating` +0x18 is set).
- Otherwise they return `RadioTransmitterInfo.VisualSignalling` = **100** (set in the cctor 0x181FCC2F0).
- At zero, radio range drops from 10000 to 100 (flag signalling).

Partial damage and recovery:
- No partial-damage effect. Healing restores the range.

Range multiplier:
- Write `RadioBehaviour.MaxRange` (+0x10) after `Radio.EnableBehaviour`.
- Postfix on Radio.EnableBehaviour should be OK (not a tiny leaf). Writing the field from another hook is safer: the `Radio` component's `behaviour` field is reachable any time after spawn.
- The getters are tiny leaves: do not patch.

### Generic size / mass of any module in battle (VehicleComponent)

| Source | Location |
|---|---|
| `cachedMass` | +0xBC |
| `GetMass(MassType mask)` | 0x181FD1DC0 |
| `MassInfo` property | {Mass, CentreOfMass, MomentOfInertia} |
| `centerOfMass_LocalSpace` | +0xC0 |
| `colliders` (List<IVehicleCollider>) | +0x50 |
| `LocalBounds` | property |
| `VehicleTransform` | property; scale is the box size for scaled parts such as racks and fuel tanks |

MassType flags: Armour, Fuel, Ammunition, Weapons, Crew, Mechanisms, Powertrain, RunningGear, Everything.

Per-module blueprint sizes are listed in the weapon and powertrain sections below.

---

## Weapon modules (Cannon, LayingDrive, TraverseMotor, AmmoRack)

All VAs are GameAssembly.dll (image base 0x180000000). Object field offsets include the 0x10 IL2CPP header.

#### Shared facts

- Every module creates its pool in its battle setup: `ctx` (IBehaviourEnableContext) interface slot 1 -> IHealthPoolSource, then `CreateHealthPool(id = this.VUID ([+0x20] of VehiclePart), max)` (helper 0x180366D00), then `add_HealthChanged(new HealthChange(this, handler))` (helper 0x180366BD0). The pool is NOT stored in a field on Cannon / LayingDrive / TraverseMotor / AmmoRack; only the delegate keeps the link. To find it later use `VehicleHealthRegister.entries` (Owner == component).
- The id passed is the component's VUID (VehiclePart+0x20), and HealthRegister keys pools by owner+0x20 = VUID too.
- Handlers run only from `VehicleHealthRegister.Update` (0x181FCEB60) -> `HealthPool.NotifyHealthChanges`, i.e. once per frame per pool with the batched change (OldValue = last published value, NewValue = current).
- Common handler pattern: `fraction = Current/Max` (0 if Max<=0), then virtual `set_HealthFraction(fraction)` (vtable +0x1B8). Base `VehicleComponent.set_HealthFraction` (0x181FD0660) writes `VehicleComponent.healthFraction` [+0x4C] and tints renderers (VehicleRendererGroup.set_OverlayValue). Overrides forward to the behaviour, listed per module below.
- **Damage modifiers are NOT all (1,1,1,1)**: they are set AFTER CreateHealthPool returns (so the AmmoOverhaul CreateHealthPool postfix logs the defaults). Order is (Piercing, BluntForce, Pressure, Thermal):
  - LayingDrive: (1, 0.5, 0.25, 0) — const 0x183FB4070, set via IDurable DamageModifiers setter (helper 0x180366C60).
  - AmmoRack: (2, 0.25, 0, 0.1) — const 0x183FB4250, IDurable interface slot 4.
  - Cannon, TraverseMotor: defaults (1,1,1,1) (no setter call).

#### Cannon (Sprocket.Vehicles.Cannons.Cannon)

Fields: barrel 0xD0, breechModel 0xD8, blueprintSlot 0xF0, instanceBlueprintSlot 0xF8, shellBlueprintSlot 0x100, **behaviour 0x108** (CannonBehaviour), childBehaviours 0x110, operable 0x118, body 0x120, muzzleVelocity 0x12C, **massInfo 0x130** (MassInfo: Mass +0, CentreOfMass +4, MomentOfInertia +0x10).

- `EnableBehaviour` 0x1820301F0 (big, ~0x850 bytes, safe hook): pool max **500** (FLOATVA 0x183FB3A00), handler = Cannon.OnHealthChanged. Builds CannonBehaviour (ctor 0x18210DF70), sets caliber [+0xA8] = bp.Caliber, PropellantVolume [+0xAC] = pi*(cal*0.0005)^2*PropellantLength*0.001, recoilCoefficient [+0xB4] = bp.MuzzleRecoilCoefficient*0.0025, FireLoadFraction [+0x30] = instBp.FireDelayLoadFraction*0.01, Flags/FireGroup from instance blueprint. Stores behaviour at Cannon+0x108.
- `OnHealthChanged` 0x182030A70 (~0xB8 bytes): set_HealthFraction(fraction) then **`behaviour.Functioning` [WeaponBehaviour+0x91] = (NewValue > 0)**. No partial-damage effect on firing.
  - `Cannon.set_HealthFraction` 0x18202F630: base + breech.HealthFraction (ICannonBreech slot 3) + barrel.SetHealthFraction (slot 7) — visuals only.
- At zero: Functioning = false -> `WeaponBehaviour.get_CanFire` 0x18210C3D0 and `Fire` 0x18210C600 both bail on [+0x91]==0. Loader/reload is not blocked by this flag.
- **Re-enable: yes.** Functioning is recomputed on every change, so healing the pool above 0 makes the gun fire again.
- `DisableBehaviour` 0x182030B30: teardown (clears Fired [+0x80]/ReloadRequired [+0x88], NeedsReload [+0x90]=1, releases, nulls behaviour 0x108 and childBehaviours 0x110). Not called by any health handler.

WeaponBehaviour fields (base of CannonBehaviour): FireLoadFraction 0x30, loadTask 0x40, LoadTaskContributors 0x48, Flags 0x50, FireGroup 0x54, LastFireTime 0x78, Fired 0x80, ReloadRequired 0x88, NeedsReload 0x90, **Functioning 0x91**, LoadedProjectileTypeID 0x94. CannonBehaviour: projectileFactory 0x98, barrels 0xA0, caliber 0xA8 (u16), PropellantVolume 0xAC, recoilTime 0xB0, recoilCoefficient 0xB4, projectileLaunchInfo 0xB8.

Size (CannonBlueprint, Cannon.blueprintSlot [+0xF0] -> slot+0x30 -> +0x38 = blueprint): PropellantLength 0x30 (u16 mm), **Caliber 0x32** (u16 mm), MuzzleMass 0x50, mass 0x70, centreOfMass 0x74, totalSolidVolume 0x78, **barrelLength 0x7C** (u16 mm), breechSize 0x80 (Vector3). Call `CannonBlueprint.RecalculatePhysicalValues` (0x182036E70) if physicalPropertiesDirty [+0x60]. Battle mass: Cannon.massInfo [+0x130].

#### LayingDrive (Sprocket.Vehicles.Weapons.LayingDrive)

Fields: rotationRange (trunnions) 0xD8, model 0xE0, **behaviour 0xE8** (ILayingDriveBehaviour -> LayingDriveBehaviour), blueprintSlot 0xF0, projectileVelocity 0x100, driveOperator 0x108, **supportedMassInfo 0x110** (Mass +0).

- `EnableBehaviour` 0x181DE41A0 (~0x580 bytes, safe hook): **returns early, with no pool and no behaviour, if supportedMassInfo.Mass == 0.** Pool max **100** (0x183FB392C), modifiers (1,0.5,0.25,0). Builds RotationAxisInfo per axis from LayingDriveBlueprint.Axis {TorqueMultiplier 0x10, Ratio 0x14, Min 0x18, Max 0x1C}:
  - `MotorTorque = TorqueMultiplier * Ratio * 125` (0x183FB3948), `MaxSpeed = 180 / Ratio` (0x183FB3984, deg/s), Min, Max.
  - Factory `ILayingDriveBehaviourFactory.Instance.Create(trunnions, foundation, ref elevation, ref azimuth, ref supportedMassInfo)` -> stored at +0xE8; handler = OnHealthChange.
- `OnHealthChange` 0x181DE49B0 (0x80 bytes, ends in tail-jmp through vtable: do not patch) -> `LayingDrive.set_HealthFraction` 0x181DE3DB0: model.HealthFraction + **behaviour.HealthFraction** (ILayingDriveBehaviour slot 1) -> LayingDriveBehaviour.healthFraction [+0x74].
- **Partial damage: linear.** `LayingDriveBehaviour.MoveToTarget(dt, speedMultiplier, flags)` 0x181DE7530 multiplies speedMultiplier by healthFraction [+0x74] and sets each axis physics max speed = `speedMultiplier*health*MaxSpeed` (elevation MaxSpeed +0x44, azimuth MaxSpeed +0x58). Torque/acceleration is not scaled by health. At 0 HP the gun cannot elevate/traverse on its laying drive.
- **Re-enable: yes** (healing raises healthFraction again). `DisableBehaviour` 0x181DE4A30: Dispose + null +0xE8 (teardown only).

LayingDriveBehaviour fields: trunnions 0x10, foundation 0x18, moving 0x30, **elevationInfo 0x40** {MotorTorque 0x40, MaxSpeed 0x44, Min 0x48, Max 0x4C}, elevationHandle 0x50, **azimuthInfo 0x54** {MotorTorque 0x54, MaxSpeed 0x58, Min 0x5C, Max 0x60}, azimuthHandle 0x64, mass 0x68, centreOfMass 0x6C, momentOfInertia 0x70, **healthFraction 0x74**.
`UpdateAxis` 0x181DE7FA0 (0x52-byte leaf, UNSAFE to patch): physics accel = (MotorTorque +/- mass*COM*g)/MoI, max speed = speedMultiplier*MaxSpeed.

Size: no geometric blueprint size; use VehicleComponent.GetMass / CachedMass [+0xBC] / LocalBounds; supported (gun) mass = +0x110.

#### TraverseMotor (Sprocket.Vehicles.Turrets.TraverseMotor)

Fields: model 0xD0, **behaviour 0xD8** (ITurretBehaviour -> Sprocket.Vehicles.Weapons.TurretBehaviour), driveOperable 0xE0, traverseBlueprintSlot 0xE8 (TraverseMotorBlueprint: MinAngle 0x30 s16, MaxAngle 0x32 s16, Radial 0x34), motorBlueprintSlot 0xF0 (MotorBlueprint: **Torque 0x30, Ratio 0x34**, Type 0x38, **Resistance 0x3C**), connected 0xF8, projectileVelocity 0xFC, ringRadius 0x100, ControlledTransform 0x110.

- `EnableBehaviour` 0x181E17D50 (~0x560 bytes, safe hook): needs both blueprints and a live ControlledTransform, else no pool. TurretBehaviourInfo:
  - `MaxTraversalRate = 720 / (Resistance * Ratio)` (0x183FB3A14)
  - `MaxAcceleration = Ratio * Torque / GetMovedMass()` (GetMovedMass 0x181E17C40)
  - `MaxBrakeAcceleration = MaxAcceleration * 5` (0x183FB34C0), MinAngle/MaxAngle from TraverseMotorBlueprint.
  - Pool max **100**, default modifiers, handler OnHealthChanged. Behaviour stored at +0xD8.
- `OnHealthChanged` 0x181E182C0 (~0xC2 bytes): set_HealthFraction(f) and **behaviour.MotorTorqueMultiplier = f** (ITurretBehaviour slot 1). `TraverseMotor.set_HealthFraction` 0x181E173B0 also sets model.HealthFraction and MotorTorqueMultiplier.
- **Partial damage: linear on acceleration only.** `TurretBehaviour.MoveToTarget(dt, speedMultiplier, flags)` 0x181E15E90: physics accel and brake = MotorTorqueMultiplier [+0x30] * maxAcceleration [+0x10]; physics max rate = speedMultiplier * maxTraverseRate [+0x18]. Top speed is unaffected by health; at 0 HP acceleration is 0, so the turret cannot start moving (it can still coast).
- **Re-enable: yes** (multiplier follows health). `DisableBehaviour` 0x181E18390: Dispose + null +0xD8.

TurretBehaviour fields: **maxAcceleration 0x10, maxBrakeAcceleration 0x14, maxTraverseRate 0x18**, move 0x1C, physicsHandle 0x2C, **MotorTorqueMultiplier 0x30**, physicsDriven 0x34, transform 0x38, foundation 0x40.

Size: ringRadius [+0x100]; moved mass via GetMovedMass(); motor has no physical-size field (use GetMass / LocalBounds).

#### AmmoRack (Sprocket.Vehicles.AmmunitionStorage.AmmoRack)

Fields: **behaviour 0x108** (AmmoRackBehaviour), model 0x110 (IAmmoRackModel), boundsCollider 0x118, rackCollider 0x120, loadInfo 0x128, projectileSizeID 0x134, loadLocalPosition 0x138, **capacity 0x144** (int), **boundsSize 0x148**, damageModelSize 0x154 (Vector3), blueprintReference 0x160, shellSlotBlueprintSlot 0x168.

- `EnableBehaviour` 0x181C95410 (~0x910 bytes, safe hook): pool max **100**, modifiers (2, 0.25, 0, 0.1), handler OnHealthChanged. Creates AmmoRackBehaviour {RackIdentifier 0x10, ShellSizeID 0x18 (packed: hi16 calibre, lo16 round length), StoredTypeID 0x1C, Capacity 0x20 (u16), currentUseLoadTime 0x24 = -1, amountStored 0x28 = Capacity}, subscribes StorageValueChanged, stores at +0x108.
- `OnHealthChanged` 0x181C95DA0 (~0x240 bytes, safe hook; inlines `AmmoRackBehaviour.ApplyDamage(max, dmg)` 0x181C98930):
  - If the frame's damage `-(New-Old) >= Max * 0.5` (DetonationMinDamageHealthFraction, 0x183FB2980) -> raises `FlameoutStarted` [behaviour+0x30] with (propellantVolume*(amountStored-1), propellantVolume), where propellantVolume = pi*(cal*0.0005)^2*(roundLength-3*cal)*0.001 m^3. That is the cook-off; it is based on single-frame damage, not on reaching zero.
  - Then set_HealthFraction(f) and model.HealthFraction = f (IAmmoRackModel slot 3, visual).
- **At zero: nothing extra.** No zero check in the handler; TakeShell (0x181C98710) only checks amountStored [+0x28]; VehicleAmmoRackFinder.Refresh (0x18203CD90) does not read health. A 0-HP rack keeps supplying shells unless a cook-off empties/destroys it. `DisableBehaviour` 0x181C95FE0 (teardown: model reset, null +0x108 -> shells unusable) is not called from the health handler.
- Re-enable: n/a (never disabled by health).

Size (AmmoRackBlueprint via blueprintReference+0x160 -> +0x30 -> +0x38): ShellDiameter 0x44, ShellLength 0x46, **Width 0x48, Height 0x4A, Length 0x4C** (u16 mm); count = AmmoRack.capacity 0x144 / behaviour.Capacity 0x20, current = amountStored 0x28.

#### Crew-driven speed (where a multiplier fits)

- Aim speed: `GunLayer.ExecuteUpdateEnd` 0x181D5FA60 (medium, safe) calls IAimable slot 4 `MoveToTarget(dt, speedMultiplier = GunLayer.efficiency [+0x28], appliedAimFlags)` on the laying drive / turret behaviour. efficiency is copied from TaskUpdateResources[0] in `GunLayer.ExecutePerform` 0x181D5FA30 (0x25 bytes, UNSAFE).
- Loading: `LoadContributeTask.Contribute` 0x181D60C10 (medium, safe): result.speed [+4] = techniqueFactor * 0.75 (0x183FB2AA8) * efficiency [+0x18]; techniqueFactor = 1, or 30/mass for crane loads (0x183FB3868 = 30, 10 / 0.5 thresholds); result[+0] = efficiency; result[+8] = f(1 - commandEfficiency [+0x1C]) * 0.5. efficiency/commandEfficiency are written by `ExecutePerform` 0x181D60E30 (0xC bytes, UNSAFE).

#### Multiplier options (safest first)

1. Postfix on `EnableBehaviour` (all four are large) and scale the stored behaviour fields once:
   - Traverse: TurretBehaviour.maxTraverseRate +0x18, maxAcceleration +0x10, maxBrakeAcceleration +0x14.
   - Laying: LayingDriveBehaviour elevation MaxSpeed +0x44 / MotorTorque +0x40, azimuth +0x58 / +0x54.
   - Cannon: CannonBehaviour fields (reload is in LoadTask, see the ammo-mod notes).
2. Health-driven curves: postfix `OnHealthChanged` (Cannon 0x182030A70, TraverseMotor 0x181E182C0, AmmoRack 0x181C95DA0) or `set_HealthFraction` overrides (Cannon 0x18202F630, LayingDrive 0x181DE3DB0, TraverseMotor 0x181E173B0; about 0xA0 bytes each, no short jump into the prologue, probably OK but test) and then overwrite LayingDriveBehaviour.healthFraction +0x74, TurretBehaviour.MotorTorqueMultiplier +0x30, WeaponBehaviour.Functioning +0x91 with the mod's own curve. Do not patch LayingDrive.OnHealthChange (tail-jmp stub).
3. Per-tick: prefix on `TurretBehaviour.MoveToTarget` 0x181E15E90 / `LayingDriveBehaviour.MoveToTarget` 0x181DE7530 (large) to scale the speedMultiplier float, or on GunLayer.ExecuteUpdateEnd.

Do NOT Harmony-patch: WeaponBehaviour.get_Functioning 0x181FF4A00, HealthPool.get_Alive, VehicleHealthRegister.OnHealthChanged 0x181FCE990 (0x16 bytes), LayingDriveBehaviour.UpdateAxis, GunLayer.ExecutePerform, LoadContributeTask.ExecutePerform, LayingDrive.OnHealthChange, TraverseMotor/LayingDrive.DisableBehaviour (small; fine to leave alone).

---

## Powertrain modules (engine, transmission, fuel, tracks)

All VAs are GameAssembly.dll (image base 0x180000000). Offsets are from the object start (fields begin at 0x10).

### Shared facts (from this pass)
- Every powertrain module creates its pool with `IHealthPoolSource.CreateHealthPool(id = this.VUID ([comp+0x20]), max)`. Then it **overwrites the pool's DamageModifiers** through the `IDurable.set_DamageModifiers` interface. The (1,1,1,1) the ammo mod logs is the value before that overwrite, because the CreateHealthPool postfix runs before the module sets them. Modifier order is (Piercing, Blunt, Pressure, Thermal).
- The handler on each module divides current by max and calls the virtual `VehicleComponent.set_HealthFraction` (vtable +0x1B8, VA 0x181FD0660). That setter writes `VehicleComponent.healthFraction` (0x4C) and the overlay tint of the renderer groups. It is display only.
- Damage to engines and transmissions is (1, 0.25, 0.01, 0). Over-rev damage is blunt, so it is cut to 25%.

### CombustionEngine (`Sprocket.Vehicles.Engines.CombustionEngine`)
- Fields: `behaviour` IEngineBehaviour 0xD0, `blueprintSlot` 0xD8, `builtLayoutDef` (EngineModelDefinition) 0xF8, `meshCollider` 0x118.
- Setup is `GetBehaviour(IHealthPoolSource)` at VA 0x181D9C9F0.
  - It runs only when `behaviour` is null.
  - It calls CreateHealthPool(VUID, **500** [183FB3A00]) and sets DamageModifiers to (1, 0.25, 0.01, 0) [183FB4040].
  - It subscribes the lambda `<GetBehaviour>b__47_0` (VA 0x181D9DDA0; it only calls set_HealthFraction).
  - It creates `new EngineBehaviour(pool)` (ctor at VA 0x181D96940; the ctor subscribes `EngineBehaviour.OnHealthChanged`).
- `DisableBehaviour` (VA 0x181D9CC10) disposes the behaviour and nulls 0xD0.

### EngineBehaviour (`Sprocket.Engines.EngineBehaviour`)
Fields:

| Offset | Field |
|---|---|
| 0x10 | fuelSystem (IFuelProvider) |
| 0x18 | cylinderDisplacement |
| 0x1C | state (EngineState: 1 = Off, 4 = Running) |
| 0x1D | requestedState |
| 0x1E | shutdownReason (2 = out of fuel, 4 = stalled, 8 = destroyed) |
| 0x20 | ignitionFraction |
| 0x28 | s (EngineInternalState: speed 0x28, accel 0x2C, angle 0x30, generatedTorque 0x34, returnTorque 0x38, fuelInjectionFraction 0x3C) |
| 0x40 | cylinderCount (byte) |
| 0x44 / 0x48 | targetMaxRPM / targetMinRPM |
| 0x4C | lastDamageTime |
| 0x50 | maxFuelUsePerRotation |
| 0x54 | TechFactor |
| 0x58 | health (IDurable) |
| 0x60 | physicsJob (EngineUpdateJob) |
| 0x88 | internal-state NativeArray ptr |
| 0x98 / 0xA0 | torque lookup table (NativeArray<float2>) |
| 0xB8 | FireStarted event |

EngineUpdateJob is embedded at 0x60:

| Job offset | Behaviour offset | Field |
|---|---|---|
| +0x0 | 0x60 | maxTorque |
| +0x4 | 0x64 | inertia |
| +0x8 | **0x68** | **healthFraction** |
| +0xC | 0x6C | maxSpeed (rad/s) |
| +0x10 | 0x70 | throttle |
| +0x14 | 0x74 | revLimit |
| +0x18 | 0x78 | friction |
| +0x1C | 0x7C | operatingSpeed |
| +0x20 | 0x80 | idleSpeed |

**OnHealthChanged** (VA 0x181D971F0):
- It sets `healthFraction` (0x68) = current / max.
- If NewValue <= 0 and shutdownReason != 8, it raises FireStarted(FireStartEventArgs.FireDuration = **6** s [183FB3548]).

**Partial damage:**
- `EngineUpdateJob.Update` (VA 0x181ED4F50) computes output torque = `TorqueCurve.Sample(table, speed) * throttle * healthFraction` (the multiply by job+0x8 is at 0x181ED5142). **Engine torque therefore scales linearly with health.**
- Over-rev self-damage happens in `EngineBehaviour.Update` (VA 0x181D978A0):
  - Trigger: speed > maxSpeed, at most once per second.
  - Amount: `health.HealthDelta(-(speed - maxSpeed) * 0.01, DamageModifiers.BluntForceDamage)`.
  - `DamageFromExcessRPM` (VA 0x181D97320) is the same formula.

**At zero:**
- In `EngineBehaviour.Update`, after fuel is pulled: when fuel is enough and speed >= 5.236 rad/s, a `healthFraction <= 0` sets shutdownReason = 8 (Destroyed) and shuts the engine down (state 1, speed and ignition zeroed).
- `UpdateIgnition` (VA 0x181D97BD0) refuses to restart while shutdownReason == 8.
- The pool and behaviour are NOT removed.

**Re-enable:**
- Heal the pool with `HealthUtils.FullyHeal` or `SetHealthFraction`. OnHealthChanged then restores healthFraction.
- Ignition stays blocked until the state goes through Running. `RequestState(4)` (VA 0x181D97CA0, 2-instruction leaf, do NOT patch) only writes requestedState (0x1D). The next `Update` copies it into state, and `SetStateInternal(4)` (VA 0x181D97CB0) clears shutdownReason. That should let the engine run again. Not tested.

**Performance read points (multiplier targets):**
- `SetBlueprint(IEngineBlueprint)` (VA 0x181D97340, large) fills every number. IEngineBlueprint getter slots: 1 CylinderCount, 2 CylinderVolume, 3 TechFactor, 4 IdleRPM, 5 Downshift, 6 Upshift, 8 TorqueCoefficient, 9 MaxTorque, 12 MaxRPM, 13 RevLimit, 14 Inertia, 21 Friction.
  - maxTorque (0x60) = MaxTorque * TorqueCoefficient.
  - The torque table (0x98) = the normalised curve scaled by (maxSpeed, maxTorque).
  - **Torque multiplier:** a postfix on SetBlueprint that scales 0x60 and the table y values. Alternatively, override healthFraction (0x68) after OnHealthChanged. It is a plain multiplier in the job.
- **Fuel use:**
  - maxFuelUsePerRotation (0x50) = cylinderCount * CylinderVolume * 5.6604e-5 [183FB261C]. Set in SetBlueprint; IEngineBlueprint.FuelPerRevolution is ignored.
  - Per tick, Update pulls `speed / 2π * 0x50 * dt * fuelInjectionFraction` from the fuel system (interface call). When it gets less than requested, shutdownReason = 2.
  - `GetFuelConsumeRate` (VA 0x181D971E0) is a 3-instruction leaf: unsafe to patch.

### TransmissionBlock (`Sprocket.Vehicles.Transmissions.TransmissionBlock`)
- Fields:

| Offset | Field |
|---|---|
| 0xE8 | referenceShroudSize (Vector3) |
| 0xF8 | blueprintSlot |
| 0x100 | behaviour (TransmissionBehaviour) |
| 0x108 | behaviourHealthPool |
| 0x118 | materialAllowableShearStress |
| 0x148 / 0x150 | gearRadii / auxGearRadii (GearCombination {CountershaftRadius, OutputRadius}) |
| 0x158 / 0x160 | resultingDrive / ReverseGearRatios (float[]) |
| 0x180 | selectionCollider (IVehicleBoxCollider) |
| 0x188 | obstructionCollider |
| 0x19C | MaxReductionRatio |

- Setup is `GetBehaviour` at VA 0x181F29060.
  - It creates `new TransmissionBehaviour(driveRatios 0x158, reverseRatios 0x160, meshType)` (ctor at VA 0x181F25080).
  - It calls CreateHealthPool(VUID, **500**), sets modifiers to (1, 0.25, 0.01, 0), and subscribes `<GetBehaviour>g__OnHealthChanged|79_0` (VA 0x181F29950; interop name `Method_Private_Void_IDurable_HealthChangeInfo_PDM_0`).
- The handler and `TransmissionBehaviour.set_HealthFraction` (VA 0x181F257F0) do the same thing, with f = current / max:
  - `updateJob.outputTorqueMultiplier` (behaviour **0x50** = job 0x20 + 0x30) = clamp01(f / **0.1** [183FB2784]). Output torque only drops below 10% health, and is 0 at 0 HP.
  - `updateJob.allowShift` (behaviour **0x41**) = f >= **0.6** [183FB29C0]. **Below 60% health the gearbox cannot change gear.**
- `TransmissionFail` (VA 0x181F297E0) is HealthUtils.Kill on the pool. `TransmissionPartialFail` (VA 0x181F29890) is `SetHealthFraction(pool, 0.25)` [183FB2848].
  - Neither has a direct caller in the binary; they are only reachable through the IVehicleTransmissionBlock interface. `PowertrainBehaviour.OnShiftFail` (VA 0x1820DF370) only logs a string.
  - The static `PowertrainBehaviour.TransmissionOutputMultiplierBrokenThreshold` presumably marks the gearbox as broken when outputTorqueMultiplier is below it. Its value was not read.
- `DisableBehaviour` (VA 0x181F292C0) disposes the NativeArrays, nulls 0x100 and 0x108, and sets the model state to 1.
- **Re-enable:** heal the pool. The handler recomputes the multiplier and allowShift, so the gearbox fully recovers.
- TransmissionBehaviour fields:
  - 0x10 driveRatios (float[]) and 0x18 reverseRatios (float[]).
  - 0x20 updateJob (TransmissionUpdateJob): driveGears NativeArray +0x0, reverseGears +0x10, requestedMode +0x20, allowShift +0x21, requestedGear +0x24, gearDisengagePeriod +0x28, gearEngagePeriod +0x2C, outputTorqueMultiplier +0x30.
  - 0x78 internal state (activeRatio at +0x10).
  - 0x90 meshType.
- **Multiplier targets:**
  - Output torque: outputTorqueMultiplier (behaviour 0x50). It is rewritten on every health change, so reapply it in a postfix on the handler or on set_HealthFraction.
  - Shift speed: gearEngagePeriod / gearDisengagePeriod (behaviour 0x48 / 0x4C), set in the ctor by mesh type.
  - Ratios: the ctor copies 0x158 / 0x160 into job NativeArrays.

### FuelTank / FuelReserve (`Sprocket.Vehicles.FuelTanks`)
- FuelTank fields: model 0xD0, `behaviour` (FuelTankBehaviour) 0xD8, boxCollider 0xE0, blueprintSlot 0xE8, **Dimensions** Vector3 0xF0, Axis 0xFC, Shape 0x100, **capacity** 0x104.
- FuelTankBlueprint fields: Width 0x30, Height 0x32, Length 0x34 (ushort, mm).
- Setup is `GetFuelTank(IHealthPoolSource)` at VA 0x181DB5E10.
  - It calls CreateHealthPool(VUID, **100** [183FB392C]) with modifiers **(1, 0, 0.05, 0)** [183FB4050], and subscribes `FuelTank.OnHealthChanged`.
  - It creates the FuelTankBehaviour, whose Storage has capacity = FuelTank.capacity and is filled to full.
- FuelReserve (fields: Capacity 0xD0, behaviour 0xD8) uses `GetFuelTank` at VA 0x181DB7160 and creates **no health pool**, so it is indestructible.
- FuelTankBehaviour fields: leakRate 0x10, leakThreshold 0x14, tank (Storage {capacity 0x10, stored 0x14}) 0x18, fireStarted 0x20, FireStarted event 0x28, FuelLeakStart 0x30, FuelLeakEnd 0x38, HealthFraction 0x40.
- `FuelTank.OnHealthChanged` (VA 0x181DB6030) calls `FuelTankBehaviour.OnHealthChanged` (VA 0x181DB57D0), then set_HealthFraction. The behaviour handler:
  - Sets leakThreshold = (current / max) * capacity.
  - Sets leakRate = max(0, (stored >= threshold ? leakRate : 0) + (HP lost / max) * capacity) through `SetLeakRate` (VA 0x181DB55A0). That method raises FuelLeakStart / FuelLeakEnd when the rate moves between 0 and non-zero.
  - `Update(dt)` (VA 0x181DB5760, small) drains leakRate * dt while stored >= leakThreshold. In effect, fuel above health-fraction × capacity leaks out at about (fraction lost) × capacity per second.
  - Fire: when -(PierceDelta + ThermalDelta) > 0.5 * max [183FB2980] and no fire has started yet, it raises FireStarted(FireDuration 3.0).
    - PierceDelta = (New - Old) × accumulatedDelta.Piercing, per get_PierceDelta (VA 0x181DD7DC0). Both factors are negative for damage, so the product is positive and **the condition looks unreachable**. Verify in game.
    - Fuel fires probably come from elsewhere, for example `StartFire` (VA 0x181DB56B0), which has no direct caller.
- **At zero:** threshold = 0, so all fuel leaks out. Nothing is disabled.
  - `DisableBehaviour` (VA 0x181DB61F0) is a 2-instruction leaf that nulls 0xD8: never patch it.
  - **Re-enable:** heal the pool; the threshold goes back up, but leaked fuel is not refilled. `FuelTankBehaviour.Fill` is at VA 0x181DB5530.
- **Multiplier targets:**
  - Capacity: FuelTank.capacity (0x104), read in GetFuelTank. Prefix or postfix GetFuelTank, or call `FuelTankBehaviour.SetCapacity` (VA 0x181DB5500).
  - Consumption: `FuelTankBehaviour.Consume` (VA 0x181DB5550, small leaf), `FuelSystem.Pull` / `ConsumeFromAll` (Sprocket.Vehicles.Powertrains.FuelSystem), or engine 0x50.
- Leaf methods that must not be patched: Consume, Update, SetLeakRate on FuelTank (VA 0x181DB6FF0), get_*.

### TrackAssembly (`Sprocket.Vehicles.Tracks.TrackAssembly`)
- Fields: belt (TrackBelt) 0xF0, roller / suspension WheelMountArrays 0x100 / 0x108, the four WheelMounts 0x110–0x128, `currentTrackController` (ITrackBehaviour → ContinuousTracks.TrackBehaviour) 0x130, blueprintSlot 0x140, Bounds 0x178.
- Setup is in `EnableBehaviour` (VA 0x18205C3D0, very large).
  - **Max HP = Thickness_mm × Width_mm + 10000.** In code: `Thickness * 0.001 * (Width * 0.001) * 1e6 + 1e4` (0x18205CF5D..CF7B).
  - Thickness and Width come from the BeltBlueprint: `belt.blueprintSlot.(+0x30).(+0x38)`; BeltBlueprint Thickness 0x3C and Width 0x3E (ushort, mm). This fits the ~49k–62k logged values.
  - Pool id = VUID. Modifiers **(0.05, 0.95, 0, 0)** [183FB3E20]: tracks take mostly blunt/HE damage.
  - Axles and wheels do not get pools of their own. `Axle.SetupHealth` (VA 0x18204DEA0) and `TrackHealthSetupInfo.LinkToMainHealthPool` (VA 0x182060AF0) call `IHealthPoolSource.LinkHealthPool(mainPool, partID)`, so hits on road wheels and suspension go to the one track pool.
- **OnHealthChanged** (VA 0x18205E080):
  - Calls set_HealthFraction.
  - Calls `ITrackBehaviour` interface slot 1 with `NewValue <= 0`, i.e. set_Broken. This maps to `TrackBehaviour.SetBroken()` / `Repair()`, which raise the Broke / Repaired events.
  - `get_Broken` (VA 0x182057F60) reads it back through slot 0.
- **Partial damage:** none, apart from the overlay tint.
- **Re-enable:** yes. Healing above 0 passes false, which repairs the track.
- `DisableBehaviour` is at VA 0x18205E200.

### Physical size and mass in battle
- **Mass:**
  - `VehicleComponent.GetMass(MassType mask)` (VA 0x181FD1DC0; the track code calls it with mask 0x7FFFFFFF) and `cachedMass` (0xBC). `MassInfo` is {Mass 0x0, CentreOfMass 0x4, MomentOfInertia 0x10}.
  - Engine blueprint mass is IEngineBlueprint slot 18 (Mass).
- **Engine:**
  - EngineBlueprint: EngineLayout 0x30, CylinderCount 0x34 (byte), CylinderVolume 0x38, TechnologyFactor 0x3C, IdleRPMLegacy 0x40, Downshift 0x42, Upshift 0x44, CustomRevLimit 0x46, TorqueCoefficient 0x48.
  - Displacement = CylinderCount × CylinderVolume (also behaviour 0x40 / 0x18).
  - Model geometry: `builtLayoutDef` (EngineModelDefinition) has startSegmentLength 0x48, cylinderSegmentLength 0x4C, outputSegmentLength 0x50, cylindersPerSegment 0x3C, and cylinderDisplacement 0x44 (the reference displacement the mesh is scaled from).
  - For a bounding size, use `meshCollider` (0x118) or the VehicleComponent `colliders` list (0x50).
- **Transmission:**
  - Bounding size: `selectionCollider` / `obstructionCollider` (IVehicleBoxCollider, 0x180 / 0x188) and `referenceShroudSize` (0xE8).
  - Gear radii: 0x148.
  - TransmissionBlueprint: MaxInputTorque 0x34, MaxResistanceTorque 0x38, FinalDriveRatio 0x3C, meshType 0x50, driveGears / reverseGears (GearAssemblyBlueprint.gearRatios 0x10) 0x58 / 0x60.
- **Fuel tank:** Dimensions (0xF0, Vector3) and capacity (0x104). The capacity formula is the static `FuelTank.GetCapacity(shape, size, axis)`. FuelReserve: Capacity 0xD0.
- **Track:** BeltBlueprint Length 0x38, Pitch 0x3A, Thickness 0x3C, Width 0x3E; TrackBelt segmentMass 0x148, thickness 0x150, beltWidth 0x154; TrackAssembly.Bounds 0x178.

### Hook-point safety

**Good targets** (large managed bodies):

| Method | VA | Size |
|---|---|---|
| CombustionEngine.GetBehaviour | 0x181D9C9F0 | ~0x220 |
| EngineBehaviour.SetBlueprint | 0x181D97340 | ~0x4A0 |
| EngineBehaviour.OnHealthChanged | 0x181D971F0 | ~0xE0 |
| EngineBehaviour.Update | 0x181D978A0 | ~0x320 |
| TransmissionBlock.GetBehaviour | 0x181F29060 | ~0x250 |
| TransmissionBlock handler `g__OnHealthChanged\|79_0` | 0x181F29950 | ~0xD0 |
| FuelTank.GetFuelTank | 0x181DB5E10 | ~0x210 |
| FuelTank.OnHealthChanged | 0x181DB6030 | ~0xD0 |
| FuelTankBehaviour.OnHealthChanged | 0x181DB57D0 | ~0x180 |
| TrackAssembly.EnableBehaviour | 0x18205C3D0 | huge |
| TrackAssembly.OnHealthChanged | 0x18205E080 | ~0xD0 |

Also good: the generic `VehicleHealthRegister.CreateHealthPool` (already hooked by the ammo mod). Its postfix runs BEFORE the module sets DamageModifiers, so change modifiers in the module-level postfixes instead.

**Do NOT Harmony-patch** (tiny leaves or shared stubs):

| Method | VA |
|---|---|
| EngineBehaviour.RequestState | 0x181D97CA0 |
| EngineBehaviour.GetFuelConsumeRate | 0x181D971E0 |
| EngineBehaviour.Sync | 0x181D971C0 |
| EngineBehaviour.DamageFromExcessRPM | 0x181D97320 |
| EngineBehaviour.ShutdownEngine | 0x181D972E0 (short-branch leaf) |
| SetStateInternal | 0x181D97CB0 |
| TransmissionBehaviour.get_HealthFraction | 0x181C84E10 (shared getter) |
| TransmissionBehaviour.set_HealthFraction | 0x181F257F0 |
| TransmissionPartialFail | 0x181F29890 |
| FuelTank.DisableBehaviour | 0x181DB61F0 |
| FuelTank.SetLeakRate | 0x181DB6FF0 |
| FuelTankBehaviour.Consume / Update / HealthDeltaToLeakRateDelta | (small leaves) |
| FuelTankBehaviour.get_HealthFraction / set_HealthFraction | 0x180560B60 / 0x180560B70 (shared auto-property stubs) |
| HealthPool.get_Alive, HealthPool.SetMaxHealth, MarkHealthModified, VehicleHealthRegister.OnHealthChanged | (all tiny) |

**Data-write alternative to patching:** write these fields directly (Unsafe pointer writes on the IL2CPP object) from a postfix on a large method:
- engine 0x68 healthFraction and 0x60 maxTorque;
- transmission behaviour 0x50 and 0x41;
- fuel 0x14 leakThreshold and 0x10 leakRate.

### Engine stall and restart

#### State
- `EngineBehaviour.state` (byte, **0x1C**) uses `Sprocket.Powertrains.Engines.EngineState`, a flags-style enum: Off = 1, Starting = 2, **Running = 4**, ShuttingDown = 8.
- `requestedState` (0x1D) is written only by `RequestState` (VA 0x181D97CA0, 2-instruction leaf) and by `SetStateInternal`.
- `shutdownReason` (byte, **0x1E**) uses `EngineShutdownReason`: None = 0, Manual = 1, OutOfFuel = 2, Stalled = 4, Destroyed = 8.
- `ignitionFraction` (0x20) runs from 0 (off) to 1 (running). `ignitionDelta` (0x24) holds a pending ignition change, applied in the next Update. `s.speed` (0x28) is crank speed in rad/s.
- Mirrors:
  - `PowertrainBehaviour.ignitionFraction` (0x74) is copied from the engine every FixedUpdate.
  - `PowertrainBehaviour.ignitionInput` (0x82) uses `IgnitionInputState`: Idle = 0, Starting = 1, Stopping = 2.
  - `Driver.inputs.Flags` (Driver 0x28) uses `DriverInputFlags`: HoldingIgnition = 1, Functioning = 2.
- `SetStateInternal(s)` (VA 0x181D97CB0, small leaf, do not patch):
  - s = Off: zeroes speed, generated torque, ignitionFraction and lastDamageTime.
  - s = Running: **clears shutdownReason to 0**, sets speed = idleSpeed (0x80), and sets ignitionFraction = 1.
  - Either way it pushes the state to the job NativeArray.

#### What stalls the engine
This happens in `EngineBehaviour.Update(dt)` (VA 0x181D978A0). It only runs while state == Running and fuelSystem (0x10) is non-null.

1. **Fuel check.** The engine asks the fuel system (`IFuelProvider`, interface call at 0x181D97B2E) for `speed / 2π [183FB3590] * maxFuelUsePerRotation (0x50) * dt * fuelInjectionFraction (0x3C)`. If it gets less than requested, the reason is **OutOfFuel (2)**.
2. **Speed check.** Otherwise, if speed < **5.2359877 rad/s** (= 50 RPM) [183FB34E8], the reason is **Stalled (4)**. Speed drops when the load torque from the gearbox or clutch is higher than the engine torque, which already scales with health.
3. **Health check.** Otherwise, if healthFraction (0x68) <= 0, the reason is **Destroyed (8)**.
4. When any of the three is set, the engine shuts down in place: state = requestedState = Off, speed, ignition and lastDamageTime are zeroed, and the job is synced.

Over-rev only causes damage (see the engine section above); it does not stall the engine. `VehiclePowertrainBehaviourModule.ShutdownInstantly` (VA 0x1820E6E00) is a separate forced shutdown.

#### Restart paths
All restart paths end in the same ignition logic. It exists twice:
- `EngineBehaviour.UpdateIgnition(value)` (VA 0x181D97BD0, about 0xC0 bytes).
- An inlined copy at the top of `EngineBehaviour.Update`.

The logic:
- If value == 0 **or shutdownReason == Destroyed**, it returns. Destroyed engines cannot be started.
- If the reason is OutOfFuel, the only extra code is a fuelSystem null check. The start proceeds, and the next Update stalls the engine again if there is still no fuel.
- Otherwise: if fraction == 0 and value > 0, the state becomes Starting. If fraction == 1 and value < 0, it becomes ShuttingDown. The code then does `fraction = clamp01(fraction + value)`. A fraction of 0 gives Off and 1 gives **Running**, then it calls SetStateInternal.

**Starter delay.** Fraction 0 to 1 at +dt per tick takes **1.0 s** of holding. There is no other starter timer.

**Who drives it:**

a) **Automatic restart after a stall (used by both AI and player).** At the top of `EngineBehaviour.Update`: when shutdownReason == **Stalled (4)** and `job.throttle` (0x70) > 0, the code sets ignitionDelta = dt. As long as throttle is applied, a stalled engine starts itself again in about 1 s. OutOfFuel and Destroyed engines do not restart this way. This is probably all the AI ever needs. AI tanks never use the key; no AI code references ignition.

b) **Player ignition key.**
- The input is the `Ignition` InputAction (`VehicleInputSystemInputs.Ignition`). It drives `Sprocket.Gameplay.Tasks.IgnitionTask` (Start VA 0x181F5DF30, Update VA 0x181F5DF90, Cancel VA 0x181F5E010).
- Start and Cancel set `IDrivable.HoldingIgnition` = true / false. That lands in `Driver.set_HoldingIgnition` (VA 0x181D5F3F0, leaf), which sets Driver.inputs.Flags bit 0.
- The `Driver` crew task (`Sprocket.Vehicles.CrewSystems.Driver`) sends inputs and flags every tick in `ExecutePerform` (VA 0x181D5F6B0) through `IDriverInputReciever.SetInputs`.
- `PowertrainBehaviour.SetInputs` (VA 0x1820DF2C0):
  - When HoldingIgnition goes up while ignitionInput is Idle: an engine that is Running gets ignitionInput = Stopping (2); an engine that is Off gets Starting (1).
  - Releasing the key gives Idle.
- `PowertrainBehaviour.UpdateEngineIgnition` (VA 0x1820DEAB0) has no direct callers: it is **inlined into `PowertrainBehaviour.FixedUpdate`** (VA 0x1820DE530, around 0x1820DE7EE). It calls engine.UpdateIgnition through interface slot 10:

| Engine state | Key input | Call |
|---|---|---|
| Off | Starting | UpdateIgnition(+dt) |
| Starting | Starting | UpdateIgnition(+dt) |
| Starting | released | UpdateIgnition(-1) [183FB3C70], back to Off |
| Running | Stopping | UpdateIgnition(-dt) |
| ShuttingDown | Stopping | UpdateIgnition(-dt*3) [183FB3220] |
| ShuttingDown | released | UpdateIgnition(+1) [183FB2BDC], back to Running |

  - After the switch it copies engine.IgnitionFraction into 0x74.
- Note: with the key held on a stalled (Off) engine, the input reaches Starting and the engine restarts in 1 s.

c) **Instant start at spawn.** `Driver.StartupInstant` (VA 0x181D5F550; caller is virtual or interface) calls `PowertrainBehaviour.set_IgnitionFraction(1)` (VA 0x1820DE030). That calls `EngineBehaviour.set_IgnitionFraction` (VA 0x181D97080, leaf), which sets ignitionDelta = 1 - fraction. The next Update applies it through the inlined ignition logic (still blocked by Destroyed).

#### Best way to block a restart (battery dead or flat)
**Recommended: write a field instead of patching.** From a postfix on a large method that runs every tick, either `EngineBehaviour.Update` (VA 0x181D978A0, ~0x320 bytes) or `PowertrainBehaviour.FixedUpdate` (VA 0x1820DE530):
- While the battery is dead and engine.state != Running (4), set **shutdownReason (0x1E) = 8 (Destroyed)**, keeping the real reason somewhere of your own.
- Both ignition paths (the inlined one in Update and UpdateIgnition) return early on reason 8, so the key, auto-restart and StartupInstant are all blocked.
- The stall auto-restart only fires on reason 4, so it is blocked too.
- When the battery comes back, restore the saved reason. If you restore 4 the engine auto-restarts on throttle; 0 or 1 needs the key.
- Side effect: `EngineBehaviour.OnHealthChanged` skips the zero-HP engine fire while the reason is 8. The UI or AI may read the reason, which is unverified.

**Patch alternative:**
1. A prefix on `EngineBehaviour.Update` that zeroes ignitionDelta (0x24) when the battery is dead. This covers auto-restart and StartupInstant.
2. A prefix on `EngineBehaviour.UpdateIgnition` (VA 0x181D97BD0) that returns false while the engine is not Running and the battery is dead. This covers the key path. It is medium-sized and has calls, so it is acceptable, but disassemble before hooking.

**Do NOT patch:**

| Method | VA |
|---|---|
| RequestState | 0x181D97CA0 |
| IgnitionDelta | 0x180CCD110 (2 instructions) |
| EngineBehaviour.get_State | 0x180AB2F10 (shared getter stub) |
| SetStateInternal | 0x181D97CB0 |
| EngineBehaviour.set_IgnitionFraction | 0x181D97080 |
| PowertrainBehaviour.get_IgnitionFraction | 0x181D96EF0 |
| Driver.get_HoldingIgnition / set_HoldingIgnition | 0x181D5F3E0 / 0x181D5F3F0 |

#### Is the engine running? (per tick)
- Running: `EngineBehaviour.state` (byte at **0x1C**) == 4. Get the behaviour from `CombustionEngine.behaviour` (0xD0) or `PowertrainBehaviour.Engine` (0x60). Read the field directly; do not hook get_State.
- Stalled: shutdownReason (0x1E) == 4 while state == 1.
- Starting progress: ignitionFraction (0x20), or PowertrainBehaviour 0x74.
- Crank speed: 0x28 (rad/s; ×9.549 = RPM).
