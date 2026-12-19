# Gun aiming in vanilla Sprocket: research for a Stabiliser module

Research only, 2026-12-17. Game: Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788. Everything below comes from disassembly with
`tools\disasm` (method bodies, FIELDS, XREF, FLOATVA) and the interop signatures, unless marked **unconfirmed**.
IL2CPP object fields start at 0x10; struct fields start at 0x00.

## 0. Short answers

1. **Vanilla is already a perfect two-plane stabiliser, limited only by drive speed and acceleration.** The player's aim is a
   world-space point, and every frame the game turns it back into hull-local angle targets for the traverse and elevation drives.
   When the hull pitches or yaws, the target moves in hull terms and the drives counter-rotate the gun at full drive speed.
   Hull motion only disturbs the gun when the hull turns faster than the drive can follow, or accelerates faster than the drive
   can brake and reverse.
2. **No movement or slewing penalty exists.** Shot dispersion is a small uniform random offset from the cannon's own figures
   (calibre, bore length, muzzle velocity), applied at launch in `DetonationPropellantProjectileFunction.AggregateLaunchInfo`.
   The launch direction is the last barrel transform's `forward`. The shell **inherits the vehicle's linear velocity**, and the
   player's aim does not correct for this, so the only vanilla "moving penalty" is that drift.
3. **The AI aims by world direction** (20 Hz, held world-fixed between ticks by the same machinery) and leads for its own
   velocity. It fires on the move when its engage mode is `FireOnTheMove`, gated by deviation < 0.6 degrees.
4. **Hook:** swap the axis targets around `RotationAxisPhysicsRegister.Update` (prefix and postfix, the pattern of the ammo mod's
   `LoadingPosition`), using a per-axis "disturbance offset" that the stabiliser removes and the gunner works off. Shot
   dispersion: tilt the last barrel transform around `CannonBehaviour.FireInternal` (the pattern of `AutocannonFeed.SpreadBegin`).
5. **Parts:** both are a JSON part with a vanilla component type (`layingDrive`, `traverseMotor` plus `traverseMotorModel`) and a
   blueprint. The ammo mod adds parts in a postfix on `PartDefinitionIO.LoadAllPartDefinitions` and identifies them by GUID.
   A Stabiliser is best done as model-only parts identified by GUID: "Vertical Stabiliser" and "Two-plane Stabiliser".

## 1. From aim point to traverse and elevation

### 1.1 The player's aim point

`VehicleController.UpdateControl(time, aimRay, inputs, camera)` (Sprocket.VehicleController.dll), every frame:

- `targetPoint` (+0xB0) = `Physics.Raycast(aimRay, maxDistance, thirdPersonTargetLayerMask)` hit point.
- If the scope is active, or the raycast misses: `aimRay.origin + aimRay.direction * scope.<slot 1>`, which is the scope's
  convergence distance (`ScopeController.gunConverganceDistance`).
- For every `IGunLayerControl` in `gunLayers` (+0x58): if `gunnerLock` (+0x72, the hold-aim-lock key) is clear,
  `AimAtPosition(targetPoint, None)` (interface slot 5). Otherwise `ClearTarget()` (slot 6).

`aimRay` comes from the camera, `VehicleControlPlayerState.GetAimRay`. Both cameras aim in **world** angles:

- Third person: `OrbitalMovementController` (yaw and pitch angles, orbiting a tracked pivot).
- Scope: `ScopeCameraController.ApplyInputs` builds
  `targetRotation = Euler(-targetAngles.y, targetAngles.x, parent.eulerAngles.z)`. Yaw and pitch come from the mouse in
  world space. Only the **roll** and the position are taken from the parent (the gun mount).

So the player's aim point stays fixed in the world while the hull moves.

Side note: aim lock (`gunnerLock`) calls `ClearTarget`, which locks the gun to the hull (see 1.3). A locked gun drifts with the hull.

### 1.2 GunLayer (crew task) turns the point into a direction

`Sprocket.Vehicles.CrewSystems.GunLayer` fields: `aimable` IAimable 0x18, `projectileSpeed` 0x20, `mode` 0x24
(0 None, 1 Direction, 2 Position), `flags` 0x25, `appliedAimFlags` 0x26, `efficiency` 0x28, `targetDirection` 0x2C,
`targetPosition` 0x38, `TargetID` 0x44.

- `AimAtPosition(pos, flags)`: stores `targetPosition`, sets mode 2. `AimAtDirection(dir, flags)`: stores `targetDirection`,
  sets mode 1. Both are 7-instruction leaf methods (**do not patch**).
- `ExecutePerform(resources, crew)`: `efficiency = resources[0]`. `appliedAimFlags = SimultaneousAim (1)`, or
  `SimultaneousAim|Lock (3)` if efficiency <= 0, meaning no working gunner. Tiny (**do not patch**).
- `ExecuteUpdateEnd(crew)`, every frame while the task is active:
  - mode 2: `aimable.AimAtDirection(targetPosition - aimable.PivotPosition, IsTarget?)`
  - mode 1: `aimable.AimAtDirection(targetDirection, ...)`
  - mode 0: `aimable.ClearTarget()`
  - then `aimable.TargetID = TargetID` and `aimable.MoveToTarget(Time.deltaTime, efficiency, appliedAimFlags)`
  - then an on-target check (`IReadOnlyAimable` slot 7, threshold 0.1) into the task result at +0x15.

  The ammo mod already prefixes and postfixes this method (`GunLayerAimPatch`, range-setting correction).

`aimable` is the cannon's aiming mechanism: `TurretBehaviour` (turret ring, driven by a TraverseMotor) or `LayingDriveBehaviour`
(trunnions: elevation, plus azimuth for limited-traverse mounts). `Cannon.VerticalAimingMechanism` and
`HorizontalAimingMechanism` (`IAimingMechanismReceiver`) point at them.

### 1.3 The aiming mechanisms: world direction in, hull-local angle targets out

Both mechanisms keep the **world** direction and recompute the local angle target **every frame** from the current foundation
(parent) rotation. This is the whole stabilisation.

**`LayingDriveBehaviour`** (Sprocket.LayingDriveDesigner.dll) fields: `trunnions` 0x10, `foundation` 0x18, `zeroLocalRot` 0x20,
`moving` 0x30, `aimSetFlags` 0x31, `hasAppliedTarget` 0x32, `disposed` 0x33, `targetDirection` 0x34 (world, normalised),
`elevationInfo` 0x40 (RotationAxisInfo {MotorTorque, MaxSpeed, Min, Max}), `elevationHandle` 0x50, `azimuthInfo` 0x54,
`azimuthHandle` 0x64, `mass` 0x68, `centreOfMass` 0x6C, `momentOfInertia` 0x70, `healthFraction` 0x74, `TargetID` 0x78.

- `AimAtDirection(worldDir, flags)`: `moving = true`, `targetDirection = normalize(worldDir)`. Leaf (**do not patch**).
- `MoveToTarget(dt, speedMultiplier, flags)` (0x181DE7530, about 300 instructions, safe to patch):
  - Returns if disposed or dt <= 0.
  - `local = Inverse(foundation.rotation * zeroLocalRot) * targetDirection`.
  - Elevation target = `atan(local.y / local.z)` in degrees (+180 if z < 0). Azimuth target = `atan(local.x / local.z)` in degrees.
    If z == 0, both targets are 0. Positive elevation is up (`Apply` uses Euler X = -angle).
    **Note:** elevation uses y/z, not y/sqrt(x² + z²), so a mount with its own azimuth has slight cross-coupling.
  - `flags |= Lock` if `!moving` or `speedMultiplier <= 0`.
  - Azimuth axis: `maxAcceleration = (azimuthInfo.MotorTorque + 0) / momentOfInertia`, maxDeceleration the same,
    `maxSpeed = speedMultiplier * healthFraction * azimuthInfo.MaxSpeed`.
  - Elevation axis: `maxAcceleration = (elevationInfo.MotorTorque + dot(trunnions.up, Physics.gravity) * mass * centreOfMass) / momentOfInertia`,
    `maxDeceleration = -(-MotorTorque + gravityTerm) / momentOfInertia`, `maxSpeed = speedMultiplier * healthFraction * elevationInfo.MaxSpeed`.
    An unbalanced gun accelerates faster one way than the other, and the gravity term changes as the hull pitches.
  - Without `SimultaneousAim`, elevation waits until the azimuth error is under 0.1 degrees. Crews always pass SimultaneousAim,
    so this never applies to them.
- `UpdateAxis(...)`: a 14-instruction leaf (**do not patch**).
- `Apply()` (the axis `apply` callback): `trunnions.localRotation = zeroLocalRot * Euler(-(elev + elevVel * extrapDt), az + azVel * extrapDt, 0)`.
- `get_TargetAngleDeviation` = whichever of (elev.target - elev.angle) and (az.target - az.angle) is larger in magnitude.

**`TurretBehaviour`** (Sprocket.Motors.dll, `Sprocket.Vehicles.Weapons.TurretBehaviour`) fields: `maxAcceleration` 0x10,
`maxBrakeAcceleration` 0x14, `maxTraverseRate` 0x18, `move` 0x1C, `aimSetFlags` 0x1D, `hasAppliedTarget` 0x1E,
`targetDirection` 0x20 (world), `physicsHandle` 0x2C, `MotorTorqueMultiplier` 0x30, `physicsDriven` 0x34, `transform` 0x38,
`foundation` 0x40, `restRotation` 0x48, `aimResult` 0x58, `axis` 0x5C (local up), `restForwards` 0x68, `TargetID` 0x74.

- `AimAtDirection`: `move = true`, `targetDirection = normalize(dir)`. Leaf (**do not patch**). `ClearTarget` is 2 instructions (**do not patch**).
- `MoveToTarget(dt, speedMultiplier, flags)` (0x181E15E90, safe to patch):
  - If the transform's parent has changed: `foundation = parent`, `restRotation = localRotation`, `axis = restRotation * up`,
    `restForwards = restRotation * forward`, the axis is reset, and `physicsDriven` is set if a certain component is found
    (**unconfirmed** which one).
  - If `move` and `speedMultiplier > 0`: `local = Inverse(foundation.rotation) * targetDirection`, projected onto the plane
    normal to `axis`. If its length is under 1e-5, the axis locks. Otherwise target = the signed angle from `restForwards` about `axis`.
  - Otherwise `flags |= Lock`. `Wrapping` (4) is always added.
  - `maxAcceleration = maxDeceleration = MotorTorqueMultiplier * maxAcceleration`, `maxSpeed = speedMultiplier * maxTraverseRate`.

`foundation` is the mount's parent: the hull for a turret ring, the turret for a turret gun's trunnions, and the hull for a casemate.

### 1.4 The axis integrator: RotationAxisPhysics / RotationAxisPhysicsRegister

`RotationAxisPhysics` struct (0x38 bytes): `angle` 0x00, `velocity` 0x04, `acceleration` 0x08, `min` 0x0C, `max` 0x10, `target` 0x14,
`maxAcceleration` 0x18, `maxDeceleration` 0x1C, `maxSpeed` 0x20, `apply` Action 0x28, `extrapolationDeltaTime` 0x30,
`flags` 0x34 (AimFlags: SimultaneousAim 1, Lock 2, Wrapping 4), `result` 0x35 (TargetAchievable 1), `axisFlags` 0x36 (Active 1).
All angles are in degrees and **relative to the foundation**.

`RotationAxisPhysicsRegister` is static. `axes` is an array of the struct: elements start at array+0x20, the length is at array+0x18.
`Get(id)` returns a ref.

- `Update(deltaTime)` is called once a frame from `GameController.SceneUpdate`, **after** the game mode update (where crew and AI
  run) and before `EffectRegister.Update`. It adds deltaTime to an accumulator and runs fixed **0.01 s** substeps. Each substep
  calls `RotationAxisPhysics.Update(0.01, iteration)` for every Active axis. Afterwards, for each Active axis, it sets
  `extrapolationDeltaTime = remainder` and invokes `apply` (sets the transform).
- `RotationAxisPhysics.Update(dt, iteration)` (do not patch: a struct method called per axis per substep):
  - On iteration 0, wrap the target into (-180, 180].
  - Error = target - angle, clamped into [min, max] for limited axes (sets `result`), choosing the shorter way if Wrapping.
  - Braking deceleration = `maxDeceleration` if velocity > 0, otherwise `maxAcceleration`.
  - Desired velocity: if Lock, **0**. Otherwise a time-optimal (bang-bang) profile: brake when |error| is within the stopping
    distance v²/(2a), else head toward `±min(maxSpeed, error/dt)`.
  - `acceleration = clamp((desired - v)/dt, -maxDecel, maxAccel)`, then `v += a*dt`, `angle += v*dt` (wrapped).
  - Hitting a limit clamps the angle and sets `v *= -0.5`.
- `get_TargetAngleDeviation` (target - angle) and `OnTarget(threshold)` are 3- to 5-instruction leaves (**do not patch**).

### 1.5 Is vanilla already stabilised? Yes.

- The world aim direction is fixed (player: camera ray; AI: world direction).
- Every frame `MoveToTarget` re-expresses it in the current foundation frame. A hull pitch of Δφ shifts the elevation target by
  about -Δφ, and a hull yaw shifts the traverse target the same way.
- The axis angle is foundation-relative, so the gun is carried with the hull ("locked to the hull") until the drive moves it.
  The drive then chases the moved target at up to maxSpeed and maxAcceleration. In effect, this is an ideal two-plane
  stabiliser with perfect sensors.
- **How hull motion disturbs it:**
  1. The hull angular rate exceeds the drive's `maxSpeed`. Elevation drives are often slow, and hull pitch rates over bumps reach
     tens of degrees per second.
  2. Reversals faster than `maxAcceleration` and `maxDeceleration` allow. These include the gravity term on unbalanced guns.
  3. A one-frame lag: the target is computed before the hull's next physics steps. This is small.
  4. With no gunner, a dead gunner, or aim lock, Lock is set. The axis brakes to zero relative velocity, so the gun rides with the hull: fully unstabilised.
- Crew efficiency scales `maxSpeed` (speedMultiplier). Laying drive health scales it too (`healthFraction`).

## 2. Accuracy and dispersion

### 2.1 Fire direction and launch

`CannonBehaviour.FireInternal(projectileID)` (WeaponFramework; already prefixed and postfixed by the ammo mod's
`AutocannonFirePatch` and `LauncherFlight`):

- direction = `barrels[last].transform.forward`. This is the rendered barrel, including recoil, the `Apply` extrapolation and
  any tilt a mod gives it.
- position = `WeaponBehaviour.ShellSpawnPosition`.
- initial velocity = `IWeaponMount.InheritedVelocity`, which for a `Cannon` is `Cannon.body` (+0x120, the vehicle Rigidbody)
  linear velocity.
- `projectileFactory.Launch(source, launchState{Position, Direction, InitialVelocity}, launcherInfo{BarrelLength, MaxPressure}, typeID, out fireInfo)`.
  The implementation is `ProjectileRegister.Launch`.

### 2.2 Dispersion

`DetonationPropellantProjectileFunction.AggregateLaunchInfo(ref launchState, ref launcherInfo, ref projectile)`
(Sprocket.Projectiles.dll, 0x181EE16F0, about 200 instructions):

- `FireInfo = ShellProperties.CalculateFireInfo(bore*1000, calibre*1000, projectileLength*1000, propellantLength, maxPressure)`
- `orientation = Quaternion.LookRotation(launchState.Direction, up)`
- `maxOffset = 25 * calibre_mm * 0.01 / (0.5 * MV * bore_mm)` (constants 25, 0.5, 0.01, 1000, 0.001 read with FLOATVA)
- `x = (Random.value - 0.5) * 2 * maxOffset`, `y` the same, `dir = normalize(x, y, 1)`
- `projectile.velocity (+0x34) += orientation * dir * MV`, added to the inherited vehicle velocity.

So the spread is a **uniform square**, not a cone, and depends only on the gun's design. The designer's "Dispersion" readout is
`CannonBlueprint.GetDispersion(range)`, which uses the same ratio (`ShellProperties.CalculateDispersion(cal, dist, MV, L) = cal*25/(MV*0.5*L) * dist/100 * 1000`).
By the formula it is on the order of centimetres at 1 km for a normal gun. The exact units are **unconfirmed**; compare with the designer readout.
`GetFireDirection` and `GetRandomAccuracyOffset` are standalone static copies of the same maths (the second is tiny; **do not patch**).

- **No term for vehicle speed, hull angular rate, turret slewing, or crew.** Nothing else in the fire path randomises the direction.
- The RNG is global `UnityEngine.Random`. The AI reseeds it every fast tick (`FindAndAimAtTargetGunLayerTask`, see AI-RESEARCH §5b),
  so draws are not independent. Use a `System.Random` of our own for any added spread.
- **The vanilla moving penalty is inherited velocity.** The player's GunLayer aims straight at the point (no own-motion lead), and
  the shell gets the hull's velocity. A 10 m/s crossing speed with 1 s of flight time means about 10 m of drift. This is
  **unconfirmed in game**; check before adding any further penalty. The AI compensates (it leads with relative velocity).

## 3. AI gunner

From `AIOverhaul\AI-RESEARCH.md` §4-5b, checked against `GunLayerAI.Step`:

- `CommanderAI.FastTick` (20 Hz) → `GunLayerAI.Step(vehicleVelocity, dt)` → `FindAndAimAtTargetGunLayerTask.Update`
  → `Ballistics.CalculateInterceptPoint(pivot, point, relVel, LeadSpeed, 3)` → `IGunLayerControl.AimAtDirection(dir)` (slot 4;
  `ClearTarget` slot 6 when no task).
- The AI aims by **world direction**. `GunLayer.ExecuteUpdateEnd` and `MoveToTarget` run every frame, so between ticks the aim
  stays world-fixed and is stabilised the same way as the player's.
- Own motion: `GunLayerTaskInfo.PivotVelocity`; the intercept uses target velocity minus own velocity, which also covers the inherited velocity.
- Fire gate: `FireWhenAimedGunnerAITask`, deviation = max |`TargetAngleDeviation`| (axis target - angle) < `MaxFireAngleDeviation`
  (0.6 degrees), plus a line-of-sight hitscan and a 0.1 to 0.5 s reaction delay.
- **Fires on the move:** yes, when `combat.EngagementMode == FireOnTheMove (0)`. With `StopToFire (1)`, a gunner requests a halt
  (deviation < 20 degrees and reload < 0.5) and the driver halts if crew value > 0.5 and more than 5 s have passed since the last
  stop. The mode comes from the attack order (mission or skirmish), and its default is **unconfirmed**.
- The deviation the AI reads is (target - angle). A Stabiliser that restores the vanilla target after the physics step (see 4.2)
  keeps this honest. An unstabilised AI tank bouncing along will then see a large deviation and hold fire on its own.

## 4. Stabiliser design

### 4.1 What to model

| Stabiliser | Elevation (laying drive elevation axis) | Traverse (turret ring axis, laying drive azimuth) |
|---|---|---|
| None (no part) | gun rides with the hull; the gunner works the error off slowly | same |
| Vertical | stabilised | gun rides with the hull; the gunner corrects |
| Two-plane | stabilised | stabilised |

"Stabilised" here means the vanilla behaviour, optionally with a residual factor k < 1 (imperfect early stabilisers).
"Rides with the hull" means the hull-rotation part of the target change does **not** reach the drive at once: the gun keeps its
hull-relative angle and the gunner's correction removes the error with a lag.

The player's own aim changes always pass through unchanged and stay limited by the drive, as in vanilla. Only hull motion becomes error.
At a halt the error decays to zero, giving vanilla accuracy.

### 4.2 Algorithm (per axis, per frame)

The state per axis handle is `prevDir` (last world target direction), `prevTarget` (last vanilla target) and `offset` (degrees).

1. Read the vanilla target θv (axis.target). Vanilla `MoveToTarget` has just written it this frame.
2. Hull part of this frame's change: `Δφ = θ(foundation.rotation_now, prevDir) - prevTarget`. Here θ() is the same formula the game
   uses: for the laying drive, `Inverse(foundation.rot * zeroLocalRot) * d`, then atan(y/z) or atan(x/z); for the turret, project onto
   the plane normal to `axis` and take the signed angle from `restForwards`. Wrap to ±180. Using the previous direction excludes the
   player's own aim change.
3. `offset -= (1 - k) * Δφ`, where k = 1 on a stabilised axis and 0 on an unstabilised axis.
4. Gunner correction: `offset -= clamp(offset * (1 - exp(-dt/τ)), ±gunnerRate*dt)`. Scale τ and gunnerRate by crew efficiency
   (`GunLayer.efficiency`). Skip this step if the axis has Lock set: with no gunner, nobody corrects.
5. Write `axis.target = θv + offset` for the physics step only. Restore θv after `RotationAxisPhysicsRegister.Update`, so the AI
   deviation, `OnTarget`, the HUD and the ammo mod all see the true aim error.
6. Store `prevDir = targetDirection` and `prevTarget = θv`. Reset `offset` when the target changes discontinuously (a new
   `TargetID`, the first frame, or Lock to unlock).

Suggested starting config (rebalance freely): τ = 0.6 s and gunnerRate = 4 deg/s for an unstabilised axis; k = 0.9 for early
Vertical and Two-plane types if wanted.

### 4.3 Hook points

| Purpose | Hook | Notes |
|---|---|---|
| Apply stabiliser offset | Prefix and postfix on `RotationAxisPhysicsRegister.Update` (static, 0x181D3C690) | Already patched by AmmoOverhaul `LoadingPositionAxisPatch`, which swaps the elevation target the same way. **Nesting:** give the Stabiliser prefix `Priority.First` and its postfix `Priority.Last`. Harmony runs postfixes by priority too (high first), so this gives Stab-pre → Load-pre → physics → Load-post → Stab-post. LoadingPosition then overrides the stabilised target while loading and puts back ours, and we put back vanilla. Alternatively, skip any axis whose Lock flag the loader cleared. Write raw floats at element + offset, exactly as LoadingPosition does. |
| Find the mounts | Postfix `LayingDrive.EnableBehaviour` and `TraverseMotor.EnableBehaviour` (battle spawn) | `LayingDrive.behaviour` → `LayingDriveBehaviour` (handles 0x50 and 0x64). `TraverseMotor.behaviour` → `TurretBehaviour` (handle 0x2C). Drop entries when `disposed` is set or `DisableBehaviour` runs. |
| Which axes are stabilised | At spawn: find Stabiliser parts (by GUID) on the vehicle and link each to the mounts it serves | Suggested rule: a stabiliser serves every laying drive and traverse motor in its own compartment (turret). This needs design sign-off. |
| Read the vanilla target without patching | Fields: `LayingDriveBehaviour.targetDirection` 0x34, `foundation` 0x18, `zeroLocalRot` 0x20; `TurretBehaviour.targetDirection` 0x20, `foundation` 0x40, `axis` 0x5C, `restForwards` 0x68 | No patch on `MoveToTarget` is needed. Optional: a postfix there is safe (large methods) if a per-call hook is preferred. |
| Moving dispersion | Prefix and postfix `CannonBehaviour.FireInternal` | Tilt `barrels[last].transform.localRotation` and restore it afterwards (copy `AutocannonFeed.SpreadBegin`). Use the same nesting rule as the two existing patches: prefix First, postfix Last. Use a `System.Random` of our own. |
| AI behaviour | AIOverhaul: set `combat.EngagementMode = StopToFire` for unstabilised tanks, and optionally relax `MaxFireAngleDeviation` for two-plane | No vanilla change is needed for the AI to "feel" it, because deviation stays honest. |
| Player aim drift from inherited velocity (optional) | `GunLayerAimPatch` already adjusts `targetPosition` before `ExecuteUpdateEnd` | A two-plane stabiliser with fire control could add own-motion lead there. Check the drift in game first. |

### 4.4 Dispersion while moving

The gun-pointing error already comes out of 4.2: an unstabilised gun is off target while bouncing, and its rounds go where it points.
An extra random term is only for vibration and jitter that the rigid-body model does not produce. Suggested model:

`cone (mrad) = S_type * (a * min(speed/10 m/s, 1) + b * |ω_hull| (deg/s))`, applied as a random tilt with uniform disc
distribution (sqrt(r) radius, random roll), as in `AutocannonFeed`.

Suggested values (to tune): S = 1.0 none, 0.6 vertical, 0.3 two-plane; a = 0.5 mrad; b = 0.05 mrad per deg/s. Take speed from
the vehicle Rigidbody (`Cannon.body` +0x120), and ω from `Rigidbody.angularVelocity` projected perpendicular to the bore.

### 4.5 Methods that must NOT be Harmony-patched (tiny leaves, crash risk)

- `GunLayer.AimAtPosition`, `GunLayer.AimAtDirection` (7 instructions); `GunLayer.ExecutePerform` (short jumps)
- `LayingDriveBehaviour.AimAtDirection`, `LayingDriveBehaviour.UpdateAxis`; `TurretBehaviour.AimAtDirection`, `TurretBehaviour.ClearTarget`
- `RotationAxisPhysics.get_TargetAngleDeviation`, `RotationAxisPhysics.OnTarget`, `RotationAxisPhysics.Update` (struct method in the 100 Hz loop)
- `RotationAxisPhysicsRegister.Get`
- `ShellProperties.CalculateDispersion` (8 instructions), `DetonationPropellantProjectileFunction.GetRandomAccuracyOffset`

Safe, already patched by our mods: `RotationAxisPhysicsRegister.Update`, `GunLayer.ExecuteUpdateEnd`, `CannonBehaviour.FireInternal`.
Large enough to patch: `LayingDriveBehaviour.MoveToTarget`, `TurretBehaviour.MoveToTarget`, `GunLayerAI.Step`,
`DetonationPropellantProjectileFunction.AggregateLaunchInfo`.
Prefer field writes and swaps over patches, as LoadingPosition does.

## 5. How the laying drive and traverse motor parts are defined

### 5.1 Part JSON (Sprocket_Data\StreamingAssets\Parts)

- `layingDrivePart.json`: guid `0c396ede-f39b-46ac-9d7e-e37c22b2c89e`, name `layingDrive`. Components:
  `{type "layingDrive", info {modelFileID "model"}}` and `{type "model", meshGuid, materialGuids, scaling, flipping, selectable, damageable false}`.
  Transform: upright placement, no mirroring or duplication.
- `traverseMotorPart.json`: guid `147d4042-4a13-4477-9adf-12e8291481e0`, name `traverseMotor`. Components:
  `{type "traverseMotor", info {modelFileID "motorModel"}}` and `{type "traverseMotorModel", gear and motor geometry, meshes for the
  gearbox, final drive, hand crank and electric motor, radial/inline positions}`. Placement `forwardFaceNormal`, snapToCentre,
  autoRotate, scale 0.5 to 2.
- The closest "internal box" template is `radioPart.json`: `{model}` plus `{type "radio", info {modelFileID, size [x,y,z]}}`.
  The `internal` tag is used by ammoRack, boxFuelTank and crewSeat.
- Model-only parts (decorations, for example `fireExtinguisherAndCuttersPart.json`) need no gameplay component.

### 5.2 Runtime and blueprint classes

- Laying drive: `LayingDriveDefinition` (component definition, `modelFileID`) → `LayingDriveComponentFactory` → `LayingDrive`
  (VehicleComponent). The component holds `blueprintSlot` (`LayingDriveBlueprint`), `behaviour` (`ILayingDriveBehaviour` →
  `LayingDriveBehaviour` in battle), `rotationRange` (`RotationRangeArea`, the trunnions) and `supportedMassInfo`.
  - `LayingDriveBlueprint`: `Elevation` and `Azimuth` (`Axis` {TorqueMultiplier, Ratio, Min, Max, Flags (SupportedByMount,
    SupportedByLocation)}), `Mass`. Saved with `Save`/`Load`, LoadV0/LoadV1. `LayingDrive.BuildRotationAxis(ref RotationAxisInfo, Axis)` builds the battle axis.
  - Editor: `LayingDriveDesigner` (VehicleEditorModule, `CreateEditors`) → `LayingDriveEditor` (VehicleComponentEditor<LayingDrive>,
    `OnGUI`) with `LayingDriveProperties` (PropertyGroup<LayingDriveBlueprint>: Elevation and Azimuth `AxisProperties`, MovedMass) and `LayingDriveDesignUI`.
- Traverse motor: `TraverseMotorComponentDefinition` → `TraverseMotorComponentFactory` → `TraverseMotor`. It holds
  `traverseBlueprintSlot` (`TraverseMotorBlueprint` {MinAngle, MaxAngle int16, Radial}), `motorBlueprintSlot` (`MotorBlueprint`
  {Torque, Ratio, Type, Resistance → ResultantTorque, MaxTraverseRate, Mass}) and `behaviour` (`ITurretBehaviour` → `TurretBehaviour`).
  The model is `TraverseMotorModelComponent`.
  - Editor: `TraverseMotorDesigner` → `TraverseMotorEditor` (`TraverseMotorProperties` {cost, minAngle, maxAngle, radial} plus
    `MotorProperties`), and `DrawGizmos` for the arc.

### 5.3 How the ammo mod adds parts (PartPatches.cs)

- Postfix on `PartDefinitionIO.LoadAllPartDefinitions(componentDefinitionSource)`. It adds parts only to the list that contains the
  vanilla ammo rack GUID, i.e. the game's own part set. Each embedded JSON (`Resources\*.json`, read by `RackKinds.ReadResource`) is
  passed through `PartDefinitionIO.DeserializePartDefinitionJSON(json, componentDefinitionSource)` and appended unless its GUID is already known.
- Names and descriptions come from a prefix on `PartLocalizationIO.GetPartLocalization(localizationID)`, which returns a `PartLocalization` for the mod's part names.
- Every mod part **reuses vanilla component types** and is told apart by GUID: Launcher and Autocannon are `cannon`, `cannonBarrel`,
  `cannonBreech` and `model` (`Launchers.Is` walks `VehicleObject.GUID` up the parent chain); the racks and Magazine are `ammoRack` and `ammoRackModel`.
- Extra per-part settings are saved under a key in a postfix on the reused blueprint's `Save`/`Load` (`LauncherData.SaveKey`).

### 5.4 Recommendation for the Stabiliser part

- **Two parts, no setting:** "Vertical Stabiliser" and "Two-plane Stabiliser". No part means none. Each is a model-only internal box
  (a `model` component with a box mesh, `scaling: true`, tags `["internal"]`), placed like the radio (upright, mirroring off,
  duplication off), with its own GUID. No blueprint is needed, so there is nothing to save.
- Registered through ModuleOverhaul's own `LoadAllPartDefinitions` postfix (same pattern; the GUID check makes it safe if both mods
  add parts). Labels only in the description (per the no-tooltips preference).
- **Open questions before building:**
  - Do model-only parts get mass, internal volume and a damage-model collider or health pool? ModuleHealth lists pools only for real
    component types. If not, a destroyed or damaged stabiliser needs its own hit tracking, or the part reuses a component that has a
    pool (for example `radio`, which would add a radio). Check in game, or check the radio and fuel tank `EnableBehaviour`.
  - Which mounts a stabiliser serves (compartment rule above), and what to show in the laying drive panel (for example a read-only
    "Stabiliser: Two-plane" line).

## 6. To check in game

- Pitch a moving tank hard. In vanilla the gun should stay on the aim point unless the elevation drive is slow, which confirms 1.5.
- Fire while crossing at speed. The size of the inherited-velocity drift (2.2) decides whether to add own-motion lead.
- The designer "Dispersion" units against the formula in 2.2.
- The default AI engage mode in skirmish.
