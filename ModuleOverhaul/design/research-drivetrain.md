# New drivetrains on the clutch-braking layout: double differential, CVT, regenerative steering

Extends `research-powertrain.md` (read that first; its tick diagram, ClutchBraking field map, job table, ramps and hook lists are not repeated). Same conventions: VAs in GameAssembly.dll (base 0x180000000), object offsets include the 0x10 IL2CPP header, struct offsets count from the struct start.

Scratch dumps for this file (scratchpad `%USERPROFILE%\AppData\Local\Temp\claude\s\566820161869\scratchpad`): `tb1.txt` (TrackBehaviour, VehicleMovementRegister.FixedUpdate), `mod1.txt` (module/track ctors), `lfu.txt` (LateFixedUpdate), `ta1.txt` / `csi.txt` (TrackAssembly), `hdr.txt` (editor/save VAs), `fld_drv.txt` (field offsets), plus the older `cbjob.txt`, `steer.txt`, `vp2.txt`.

**Result in one line:** Option B works. `PowertrainUpdateJob.finalDriveRatio` is a per-track gear between the clutch-braking split shaft and that track's sprocket. The vanilla job reads it fresh from a shared NativeArray every sub-step. Writing a different value per side on the main thread, before the job is scheduled, gives each side its own ratio from one gearbox. The two sides stay kinematically linked through the split shaft, so power flows from the inner track to the outer track. No job replacement is needed.

---

## 1. Tick order and data flow (verified)

`VehicleMovementRegister.FixedUpdate` 0x1820E4450 (main thread):

1. `RaycastBatchScheduler.ScheduleRaycastBatch` 0x181ED2C60 → raycast handle H_r.
2. For every vehicle, `VehiclePowertrainBehaviourModule.FixedUpdate` 0x1820E5D60:
   - Rigidbody → `rigidbodyStruct` (module 0x298).
   - **`PowertrainBehaviour.FixedUpdate`** 0x1820DE530: SetInputs values → throttleInput / steerInput, then `ExecuteDriverFixedUpdate`, engine Update (fuel).
   - **`leftPropulsion.FixedUpdate(dt)`**, then right (`IPropulsion` interface slot 9 = `TrackBehaviour.FixedUpdate` 0x181CED7D0, reached only by interface dispatch, so it has no direct callers):
     - copies `powertrainState[0]` → `powS` (0x150) and `physicsState[0]` → `physS` (0x1C4);
     - trackVelocity 0xD4 = powS.sprocketAngularVelocity · sprocket wheel radius;
     - fills its own `powertrainJob` (0x190): hullForwardVelocityAtTrack (job+0x20) and totalNormalForce (+0x24) from physS, rollingResistance (+0x28), broken (+0x2C);
     - **writes the whole 0x34-byte `powertrainJob` into `jobBuffer` (0x2E0), a slice of the powertrain's `outputs` NativeArray**;
     - fills `physicsJob` (TrackUpdateInfo 0x1D8) with powS.sprocketAngularVelocity, sprocketDeltaAngle, beltVelocity, wheelDeltaAngle and **beltTractionForce** (+0x40);
     - drives the belt visual (`ITrackBeltBehaviour.FixedUpdate(dt, wheels, sprocketDeltaAngle, tensionOffset)`), zeroes the delta angles and writes powS back.
   - Copies both `TrackUpdateInfo`s into `physicsUpdate` (TrackPhysicsUpdateJob, module 0x38).
3. For every vehicle: schedule the `TrackPhysicsUpdateJob`, **depending on H_r only**.
4. `JobHandle.ScheduleBatchedJobs`.
5. For every vehicle: `powertrain.ScheduleForceUpdate(dt, default)` (virtual, vtable +0x278, **dependsOn = default**). Then `left/right.ScheduleBodyIndependentPhysicsUpdates(dt, H_r)` (belt segment sim). `CombineDependencies(3)` → `updateJobHandles[i]` and module.updateHandle 0x2A8.
6. `ScheduleBatchedJobs`.

`VehicleMovementRegister.LateFixedUpdate` 0x1820E4E00: CombineDependencies(all) → **Complete**, then `SyncRigidbody` 0x1820E6830 per module.

Consequences:
- **Nothing depends on the ScheduleForceUpdate handle** except the combine/Complete in LateFixedUpdate. TrackPhysicsUpdateJob is already scheduled and runs **in parallel** with the force job.
- The body gets the powertrain's effect **one tick late**: belt traction force and belt velocity come from PowertrainState through the TrackUpdateInfo snapshot.
- All jobs are complete after LateFixedUpdate, so from then until step 5 of the next tick the main thread may freely read and write `outputs`, state arrays and internal state.
- `outputs` is overwritten from each track's own `powertrainJob` every tick (step 2), **after** ExecuteDriverFixedUpdate and **before** ScheduleForceUpdate.

Wiring (module ctor `VehiclePowertrainBehaviourModule..ctor` 0x1820E51F0):
- `powertrain.leftState` 0x20 = `leftPropulsion.State` and `rightState` 0x30 = `rightPropulsion.State`. These are the same NativeArray as `TrackBehaviour.powertrainState` 0x130.
- `left.JobBuffer = {outputs.ptr, stride 0x34, len 1}`; `right.JobBuffer = {outputs.ptr + 0x34, 0x34, 1}`. So **outputs[0] = left, outputs[1] = right**.
- The ClutchBraking ctor copies `outputs` (beh 0x40) into the job's outputs (beh 0x1C8), so both hold the same pointer. It also allocates the InternalState NativeArray (0x5C bytes) at beh 0x1B8.

---

## 2. Struct layouts

### PowertrainUpdateJob (blittable, size 0x34; interop emits a real C# struct with fields)

| Off | Field | Source |
|---|---|---|
| 0x00 | **finalDriveRatio** | `TrackBehaviourSettings.FinalDriveRatio` ← **TrackBlueprint.FinalDriveRatio (0x30)**, set per track in `TrackAssembly.CreateTrackController` 0x18205E930 and `TrackBehaviour.LoadSettings` 0x181CED610 |
| 0x04 | bendingResistance | settings 0x4C |
| 0x08 | viscousDragCoefficient | settings 0x48 |
| 0x0C | sprocketInertia | `TrackAssembly.ComputeSprocketInertia` 0x18205E8A0 = (sprocket mass + 2 · segment count · segment mass) · r² |
| 0x10 | maxBrake | settings.MaxBrakeForce |
| 0x14 | frictionCoefficient | settings.DynamicFrictionCoefficient |
| 0x18 | initialTension | 2 · settings.Tension |
| 0x1C | sprocketRadius | set at construction (not by LoadSettings) |
| 0x20 | hullForwardVelocityAtTrack | each tick, from PhysicsState |
| 0x24 | totalNormalForce | each tick |
| 0x28 | rollingResistance | each tick |
| 0x2C | broken (byte) | each tick |
| 0x2D | sideMultiplier (sbyte) | not read by Execute |
| 0x30 | maxTensionOffset | |

`TrackBehaviour` holds this struct at 0x190 (`get_UpdateJob` 0x181CED560 copies 0x190..0x1C3). Other TrackBehaviour fields: sprocketIndex 0xC0, maxBrake 0xCC, trackVelocity 0xD4, broken 0xDA, inContact 0xDB, output 0x120, powertrainState 0x130, physicsState 0x140, powS 0x150, physS 0x1C4, physicsJob 0x1D8, jobBuffer 0x2E0.

### PowertrainState (size 0x40)
tightTension 0, slackTension 4, **inputAngle 8**, **beltTractionForce 0xC**, sprocketDeltaAngle 0x10, sprocketBeltDeltaAngle 0x14, wheelDeltaAngle 0x18, **sprocketAngularVelocity 0x1C**, sprocketAngularAccel 0x20, sprocketAngle 0x24, viscousDragTorque 0x28, brakeTorque 0x2C, beltTensionTorque 0x30, currentTensionOffset 0x34, smoothedSprocketResistance 0x38, beltGroundVelocity 0x3C.

### PropulsionInput (0x10) / PropulsionReturn (0x0C)
- Input: angle 0, angularVelocity 4, **torque 8**, **brakeFraction 0xC**.
- Return: angle 0, angularVelocity 4, resistiveTorque 8.

### EngineUpdateJob (in EngineBehaviour at 0x60; see research-powertrain §1)
Fields: maxTorque 0, inertia 4, healthFraction 8, maxSpeed 0xC, throttle 0x10, revLimit 0x14, frictionCoefficient 0x18, operatingSpeed 0x1C, idleSpeed 0x20, internalStateReference 0x28, torqueCurveLookupTable 0x38, outputStateReference 0x48.
- `EngineInternalState`: speed 0, acceleration 4, angle 8, generatedTorque 0xC, returnTorque 0x10, fuelInjectionFraction 0x14.
- `EngineOutputState`: AngularSpeed 0, OutputTorque 4, **ReturnTorque 8**. This is the load torque the engine sees. The clutch job writes it as Engage · ΣT_main / 5 after each sub-step.

### TransmissionUpdateJob (in TransmissionBehaviour at 0x20)
Fields: driveGears 0, reverseGears 0x10, requestedMode 0x20, allowShift 0x21, requestedGear 0x24, disengage 0x28, engage 0x2C, outputTorqueMultiplier 0x30, externalState 0x38, internalState 0x48.

TransmissionBehaviour itself: managed `float[] driveRatios` 0x10 / `reverseRatios` 0x18 (used by main-thread `GetGearRatio` / `GetInputSpeed`), job 0x20, s 0x78, meshType 0x90.

`Update` copies `internalState.activeRatio` (+0x10) into `externalState.Ratio` every sub-step. It reads `driveGears[i]` only on a gear change (`SetActiveGear` 0x181ECF490).

### ClutchBrakingForceUpdateJob (size 0x128, beh 0xF8..0x21F) and InternalState (0x5C, beh 0x220)
Offsets are as in research-powertrain §2. Two corrections from this pass:
- **The clutch flags mean "engaged".** `UpdateClutch(bool target, cur, dt, engage, disengage)` 0x1820DEF60 moves cur toward (float)target. `ExecuteDriverFixedUpdate` sets 0x1F9/0x1FA = 1 at the start of every tick. `SteeringClutchUpdate` sets the flag of the side to release (the inner side) to 0: steer > 0 releases right, steer < 0 releases left. `UpdateAccel` sets flag = (that side's brake < 0.01).
- `ExecuteDriverFixedUpdate` copies the InternalState NativeArray (beh 0x1B8 → ptr) into `s` 0x220 at the start of the tick. **To change what the driver logic sees (e.g. idealGear 0x40), write the NativeArray in a prefix of ExecuteDriverFixedUpdate**, not `s`.

---

## 3. What the vanilla job actually does per sub-step (decoded, `ClutchBrakingForceUpdateJob.Execute` 0x1820DC500)

dt_s = dt/200 (200 = [183FB3998]). Per sub-step:
1. `EngineUpdateJob.Update(dt_s)` on the job's engine copy. `TransmissionUpdateJob.Update(dt_s)`. Read Ratio / Engage from externalState.
2. Clutch ramps: main clutch (engage speed job 0x10C, disengage 4), left and right steering clutch (5/s both ways). g(x) = EaseInOutCubic.
3. **5 coupling iterations**, each with h = dt_s/5:
   - T_L = clamp(k_s · (leftReturn.angularVelocity − leftSplitSpeed), ±cap_s · g(leftClutch)). The same for the right side. **This is a velocity (damper) coupling**, with k_s = steeringClutchStiffness (job 0x08 = beh 0x100) and cap_s = steeringClutchCapacity (job 0x0C = beh 0x104).
   - T_main = clamp(k_m · (engineSpeed − Ratio · ½(leftSplitSpeed + rightSplitSpeed)), ±cap_m · g(main)).
   - Split halves are tied by a spring-damper: 40000 · (θL − θR) + 1000 · (ωL − ωR) ([183FB3AD8], [183FB3A20]). This is a stiff but elastic "axle": the halves twist under torque, they do not slip.
   - Each split half: torque = Engage · Ratio · T_main · ½ ± coupling − 0.1 · speed-friction + T_side. ω += torque · 0.5 · h (implied split inertia ≈ 2). θ += ω · h.
   - Accumulate −T_L, −T_R and −T_main.
4. Engine output ReturnTorque = Engage · ΣT_main / 5 (for the next sub-step).
5. Split angles are wrapped at ±2π.
6. Left track: `PowertrainUpdateJob.Execute(dt_s, leftOutputState, {leftReturn.angle, leftReturn.ω, ΣT_L/5, leftBrakeFraction})`, with the **job struct re-read from `outputs[0]` (the NativeArray) every sub-step**. The right track is the same with outputs[1] and rightBrakeFraction.
7. After the loop, if main clutch > 0.99 and Engage > 0.99: `GetIdealGear(½(ωL + ωR) split, resist, gear, …, body inertia = mass · r_L² / FDR_L …)`, using **outputs[0].sprocketRadius and outputs[0].finalDriveRatio**. The result is stored in InternalState.

### PowertrainUpdateJob.Execute 0x181ECFE40 (decoded)

Native ABI:

```
PropulsionReturn* Execute(PropulsionReturn* ret, PowertrainUpdateJob* self, float dt,
                          NativeArray<PowertrainState>* state, PropulsionInput* input, MethodInfo* mi)
```

Register use: rcx=ret, rdx=self, xmm2=dt, r9=&state (a 16-byte copy {ptr, len, allocator}), [rsp+20]=&input, [rsp+28]=null. No class-init stub; it calls only math helpers (pow 0x181C728B0, exp 0x181EDA890, tanh-like 0x181EDA800, fmod 0x180540CE0) and `ApplyBeltTension`.

- **input.angle and input.angularVelocity are not read.** Only torque and brakeFraction are read. The track is a torque-driven inertia; the coupling is entirely in the caller.
- Resistances (state-based):
  - bending = −bendingResistance · tanh(0.1 · ω_s) · (1 − tensionFactor);
  - viscous = −viscousDragCoefficient · ω_s;
  - brake = −sign(ω_s) · clamp01(brakeFraction) · maxBrake · clamp01(|ω_s · r|).
- Traction (not broken):
  - beltGroundVelocity is a low-pass (τ 0.02 s) of belt speed;
  - slip blend vs hullForwardVelocityAtTrack;
  - F = μ · N · f(slip);
  - `ApplyBeltTension(&state, dt, −F + rollingResistance)` 0x181ED05C0 is a **first-order lag (τ 0.05 s, unconditionally stable)** on tight and slack tension. It returns the torque (tight − slack) · sprocketRadius.
- **ω_s += (input.torque · finalDriveRatio + resistances) / sprocketInertia · dt.** sprocketAngle and the delta angles are updated from ω_s.
- **Return.angularVelocity = ω_s · finalDriveRatio.** `state.inputAngle += ω_s · FDR · dt` (wrapped), and Return.angle = inputAngle. Return.resistiveTorque = smoothed (τ 0.025 s) Σresistance / FDR.

So finalDriveRatio is a perfect gear between the split shaft and the sprocket:
- shaft speed = ω_s · FDR, and sprocket torque = shaft torque · FDR;
- the angle is integrated, not computed as sprocketAngle · FDR, so **changing FDR between ticks causes no angle jump**;
- belt, wheel spin and traction use ω_s and sprocketRadius only, so visuals stay physically consistent.

---

## 4. Option B — keep the vanilla job, write per-side ratios (recommended)

### Mechanism
In a **prefix on `ClutchBraking.ScheduleForceUpdate` 0x1820DC070** (main thread; the tracks have already refreshed outputs[] this tick; the job has not been scheduled):

```
outputs = *(byte**)(beh + 0x40)          // NativeArray<PowertrainUpdateJob>.ptr, len at +0x48 (=2)
*(float*)(outputs + 0x00) = FDR_left     // outputs[0].finalDriveRatio
*(float*)(outputs + 0x34) = FDR_right    // outputs[1].finalDriveRatio
```

- **Self-healing:** each TrackBehaviour.FixedUpdate rewrites outputs[] from its own `powertrainJob` (0x190) next tick, so there is nothing to restore when the mod type is off or the vehicle is destroyed.
- Cache the base FDR per behaviour and side on first sight (or read `TrackBehaviour+0x190`). If a tick ever skips the track FixedUpdate (it early-outs when dt < 1e-45), the slot still holds the mod's last value. Re-scaling that value would compound.
- **Do not write after scheduling.** The worker reads outputs[] on every sub-step.
- Alternative: write `TrackBehaviour.powertrainJob.finalDriveRatio` (track+0x190) from an `ExecuteDriverFixedUpdate` postfix, which runs before the track FixedUpdate in the same tick. That needs a restore and a reach through `module.leftPropulsion` (an interface, which may be a `MultiPropulsionBlock`), so the outputs[] write is simpler.

With both steering clutches engaged and locked, the steady state is ω_s,side = splitSpeed / FDR_side. The split halves are elastically one shaft, so **v_outer / v_inner = FDR_inner / FDR_outer, whatever the load**.
- The inner track's ground resistance is carried as negative torque through its steering clutch into the split shaft, then out through the outer clutch. This is **regenerative by construction**: a double differential / Merritt-Brown kinematic link with power flow between the sides.
- If the needed torque exceeds cap_s · g, the clutch slips. That softens the turn rather than failing.

### Per-type data

**Double differential (fixed radius per gear):**
- B = track centre distance: `TrackBlueprint.TrackSeparation` 0x34 (int, mm presumably), or measure the TrackBehaviour transforms.
- In a real double differential the steering speed difference comes from the engine side, so R_g ∝ 1/r_g: R_g = R_1 · r_1 / r_g, or a per-gear list.
- Speed ratio q = (R + B/2) / (R − B/2) for R > B/2.
- With the balancing multiplier m (0 = only the inner side slows; 1 = symmetric; larger = the outer side speeds up more): pick a, b with (1 + a) / (1 − b) = q and a = m · b, then FDR_outer = FDR0 / (1 + a) and FDR_inner = FDR0 / (1 − b). Mean speed is kept for m = 1.
- Steering is on/off per side: |steerTarget 0x1C| > ε picks the side; the magnitude is ignored. Neither clutch is released, brakes are 0, and the throttle is untouched.
- **Neutral pivot** (stopped, or Pivoting action 2): FDR_L = +k · FDR0, FDR_R = −k · FDR0 (signs by steer). Negative FDR is fine: it is just a reversing gear, and stability depends on FDR². The split shaft must turn, so keep gear 1 engaged with the main clutch in (mainClutchEngaged 0x1F8 = 1), not true neutral. k sets the pivot speed.
- **Regen off:** release the inner clutch and brake it, the vanilla clutch-brake way: flag = 0, brake 0x1FC/0x200 = 1 at once. Scale only the outer FDR (power is lost in the brake).

**CVT:**
- Give the gearbox a single drive gear in the editor (ratio = r_max); then `idealGear` is always 0 and no shift logic ever fires.
- Each tick in the same prefix, write the ratio r: TransmissionBehaviour (`ClutchBraking.Transmission` 0xD0) →
  - `internalState.ptr = *(tb+0x68)`, set `activeRatio` +0x10;
  - `externalState.ptr = *(tb+0x58)`, set `Ratio` +0;
  - keep `driveGears[0]` (`*(tb+0x20)`) and managed `driveRatios[0]` (tb+0x10) equal, so main-thread GetInputSpeed and shift speed-matching agree.
- Target: r = ω_target / (½(ω_sL · FDR_L + ω_sR · FDR_R)), with ω_s from leftState / rightState +0x1C. ω_target is operatingSpeed (EngineBehaviour+0x7C) or the peak-power speed from the torque table. Clamp r to [r_min, r_max] and rate-limit it; the main clutch absorbs small mismatches.
- **Keep r ≤ the vanilla max gear ratio** (main-clutch stability scales with k_m · r²).
- Steering options are the same: the per-side FDR split composes multiplicatively with r. For a continuous (hydrostatic-like) feel, take q from the steer magnitude instead of a per-gear radius.

**Regenerative clutch-brake on the vanilla type:** the same FDR split, with R from the steer input or a fixed value.

### Stability limits (important)
- Track side per sub-step, explicit: κ = k_s · FDR² · dt_s / I_s must stay < 2.
- Vanilla sets k_s = MaxTorque · max |lowest drive/reverse ratio| · 5 (ctor 0x1820D8DD0). I_s is a few hundred kg·m², so vanilla runs at κ ≈ O(1). **Raising |FDR| on a side by more than about 1.3–1.4× risks oscillation.**
- Two fixes:
  1. Choose ratios so that max |FDR_side| ≤ FDR0 (scale the outer side down, keep the inner side at base).
  2. Or, every tick in the same prefix, set `k_s = k_s0 · (FDR0 / max|FDR_side|)²` (beh 0x100). Cache k_s0; the value persists in the behaviour, so restore it too. Lower k_s only increases steady clutch slip (T / k_s, vanilla about 0.3 rad/s at full capacity); it also makes the split side more stable.
- If turns stall because a clutch slips under regenerative load, raise `steeringClutchCapacity` beh 0x104 (cache and restore it).
- The split side: k_s · h · 0.5 ≈ 0.8 at vanilla values; never raise k_s above vanilla.

### What else sees the change
- GetIdealGear uses outputs[0] FDR and radius for its inertia term. Shifting is blocked while steering (UpdateSteer and UpdatePivot zero noSteerTime; SteerShiftDisableDelay 1 s), so this is harmless. During pivot FDR_L may be negative; idealGear is only consumed by UpdateAccel.
- `UpdateStopTime` 0x1820DEA70 uses |ωL| + |ωR| (input side), so counter-rotation does not break stop detection.
- `DrivetrainRPM` 0x1820D9160 = ½(split speeds) · 9.549, unchanged. Engine rpm, sound, gear display, fuel (revs × throttle) and exhaust are untouched, because the engine, gearbox and job all still run vanilla code.
- `TrackBehaviour.trackVelocity` and belt and wheel visuals use real sprocket speed.
- AI: DriverAI steers by heading error through `SetInputs`. With on/off per-side radius it still converges, but expect a fixed minimum radius per gear and possible overshoot at low gears. StopAndRotate becomes a neutral pivot.

---

## 5. Option A — main-thread replacement (feasible, not recommended)

### Hook
Harmony prefix on `ClutchBraking.ScheduleForceUpdate(float deltaTime, JobHandle dependsOn)` 0x1820DC070, returning false.
- Native ABI: `JobHandle* (JobHandle* ret, ClutchBraking* this, float dt, JobHandle* dependsOn, MethodInfo*)`.
- Set `__result = dependsOn` (the register passes default) and `beh+0x50 updateJobHandle = default`.
- Only LateFixedUpdate's Complete consumes the handle. Default handles combine and complete as no-ops.

### Callability from the main thread
Il2CppInterop wrappers:
- `PowertrainUpdateJob` is blittable, so it is a real C# struct.
- `EngineUpdateJob`, `TransmissionUpdateJob`, `ClutchBrakingForceUpdateJob` and `NativeArray<T>` are generic or non-blittable, so they are boxed `Il2CppSystem.ValueType` wrappers.
- Calling `Execute` through the wrapper means `il2cpp_runtime_invoke` plus boxed NativeArray objects for every call: about 400 allocations per vehicle per tick. Too slow.

Use raw function pointers instead (`delegate* unmanaged`). Take the method pointer from the interop `NativeMethodInfoPtr_*` field (first qword of the MethodInfo) rather than hard-coded VAs. Native ABIs:

```
void  EngineUpdateJob.Update      (EngineUpdateJob* self, float dt, MethodInfo*)          0x181ED4F50
void  TransmissionUpdateJob.Update(TransmissionUpdateJob* self, float dt, MethodInfo*)    0x181ECF1F0
PropulsionReturn* PowertrainUpdateJob.Execute(PropulsionReturn* ret, PowertrainUpdateJob* self, float dt,
                          NativeArray* state, PropulsionInput* input, MethodInfo*)        0x181ECFE40
```

- Pass `self` as a pointer into the live object (EngineBehaviour+0x60, TransmissionBehaviour+0x20, outputs.ptr + i·0x34). The IL2CPP GC does not move objects.
- Their writes go only into the NativeArrays (engine internal and output state, transmission internal and external state, PowertrainState), which is what the vanilla copies do too.
- `EngineUpdateJob.Update` has a one-time metadata-init stub, which is idempotent and fine on the main thread.
- None of them touches Unity APIs.
- Collections safety checks are off in the player build, so main-thread raw writes are unchecked. They are safe because no job uses these arrays at that time: TrackPhysicsUpdateJob, running in parallel, only uses its TrackUpdateInfo snapshot and the PhysicsState array.

### What the replacement must write each tick (or vanilla logic stalls)
- Engine: `EngineOutputState.ReturnTorque` (load), via the Update calls. Speed and fuelInjectionFraction then feed EngineBehaviour.Update (fuel and stall), sound, exhaust and the rpm UI.
- Transmission: run its Update, so the shift state machine (Disengaging / Engaging, Engage ramp) and ActiveGear still advance for the gear display and UpdateShift.
- InternalState NativeArray (beh 0x1B8): main/left/right clutch engagement (UpdateLaunch, UpdateShift and SteeringClutchUpdate wait on these thresholds), clutchSlip, left/right split speed (DrivetrainRPM), idealGear, leftReturn/rightReturn (stop detection, track resistance 0xE8/0xEC).
- leftState / rightState: produced by Execute. Belt traction force and velocity go to the body next tick through the track snapshot.

Engine sound, rpm UI, fuel, gear display and AI keep working only as far as these are reproduced. The driver state machine (launch, shift, steer, pivot) keeps running on the main thread and still writes the job fields (clutch flags, brakes, engage speed). The replacement must honour them.

### Sub-steps
- Vanilla needs 200 × 5 because the clutches are **explicit stiff dampers**: k up to MaxTorque · ratio · 5 against split inertia ≈ 2 and sprocket inertia / FDR².
- The rest is not stiff:
  - belt tension is a first-order lag (τ 0.05 s), stable at any dt;
  - traction slope about 4 μN per m/s at low speed gives roughly dt < ~10 ms for a heavy tank;
  - the brake term is speed-clamped below 1 m/s.
- An implicit / analytic drivetrain makes **10–20 sub-steps (1–2 ms)** plausible: a rigid lock when |required torque| ≤ capacity, a torque-limited slip otherwise, inertias engine·r² + split + I_s/FDR² per side. Per sub-step, compute the sprocket torque that hits the target speed, using last sub-step's resistance (Return.resistiveTorque, or save and restore the 0x40-byte state for a predictor pass). Clamp it to capacity, then call Execute once per track.
- Cost at 20 sub-steps: about 40 Execute + 20 engine + 20 transmission native calls per vehicle per tick, roughly 20–40 µs. At vanilla 200 it would be about 0.3 ms per vehicle per tick, serial on the main thread.
- Unproven: the traction curve's exact slope (the tanh helper 0x181EDA800 was not decoded) and the slip blend at very low speed.

Use Option A only if a feature needs direct per-track torque control that a ratio and clutch-capacity model cannot express.

---

## 6. Setup, editor and save points

- **Part JSON:** `StreamingAssets/Parts/clutchBrakingPowertrainPart.json` (guid 5081f19f…). Its components:
  - `powertrain` (VehiclePowertrain: control, engine, transmission and output part guids);
  - `driveshaftBuilder`;
  - `powertrainLayout` with **`"type": "clutchBraking"`** → `Layouts.ClutchBrakingPowertrain` (InitialEngine / TransmissionPosition 0xD0 / 0xDC, port ids engineID 0xE8, transmissionID 0xEC, leftOutputID 0xF0, rightOutputID 0xF4).

  `twinTransmissionPowertrainPart.json` is the same with `twinTransmission`. A new layout part is not needed: the new types are variants of clutchBraking.
- **`ClutchBrakingPowertrain.GetBehaviour(IPowertrainComponentSource, IHealthPoolSource)`** 0x181EAD220:
  1. `source.Get<IPowertrainEngineComponent>(engineID).GetBehaviour(health)` and `Get<IPowertrainTransmissionBlock>(transmissionID).GetBehaviour(health)` (slot 6 → `TransmissionBlock.GetBehaviour` 0x181F29060).
  2. `new ClutchBraking(engine, transmission)`.

  **Postfix it** to tag `__result` with the mod drivetrain config: `__result.Transmission` (0xD0) → TransmissionBehaviour → the block/blueprint mapping recorded by a `TransmissionBlock.GetBehaviour` postfix (block.blueprintSlot 0xF8). Cache base k_s / cap_s (0x100 / 0x104) and FDR there.
- **Store the type on the gearbox:** `TransmissionBlueprint` (`Save` 0x181F2C430 `(IBlueprintSerializer, BlueprintSaveContext)`, `Load` 0x181F2BF10 `(IBlueprintDeserializer, FileVersion, BlueprintLoadContext)`).
  - Use the ammo-mod `info.AddValue("moduleOverhaul", json)` / `ReadOptionalString` pattern, keyed by blueprint pointer.
  - Fields: type (clutchBrake / doubleDiff / cvt), regen bool, balance m, radius per gear or R1, pivot factor, CVT range.
  - Check `TransmissionBlueprint.Clone()`. If it is not serialization-based, postfix it to copy the side-table entry.
  - Ratios and radii belong to the gearbox, so this beats the vehicle-wide `VehiclePowertrain.SaveDataInternal` 0x181EBC4B0 / `LoadDataInternal` 0x181EBBE70.
- **Editor:**
  - `TransmissionEditor.OnGUI(IGUILayout)` 0x181F33A30 (185 instructions) calls `PageHandler.DisplayPageSelection`, then `TransmissionPropertyDrawer.DisplayBasicEdit` 0x181F37F10 or `DisplayAdvancedEdit` 0x181F37770.
  - Postfix one of the drawers (TransmissionEditor fields: properties 0x50, propertyDrawer 0x58) and draw a dropdown, labels only.
  - Show it only when the vehicle's layout is clutchBraking.
  - For CVT, force one drive gear (`TransmissionProperties.DriveGearCount`).
  - Mark the blueprint dirty with the existing property-change path.
- **Inputs:** Driver or AI → `IDriverInputReciever.SetInputs` → `PowertrainBehaviour.SetInputs` 0x1820DF2C0 (leaf: throttleTarget 0x18, steerTarget 0x1C) → FixedUpdate copies |values| to throttleInput 0xB8 / steerInput 0xBC. Read steerTarget for the sign; do not patch SetInputs.
- `PowertrainBehaviour.ForceDifferential` 0x81 exists, but nothing in the drivetrain paths dumped here reads it.

---

## 7. Recommendation, hooks, risks

**Recommend Option B**, as a hybrid of two main-thread writes per tick:
1. **`ClutchBraking.ExecuteDriverFixedUpdate` 0x1820D9C50 postfix:** drive-logic overrides.
   - Double differential / regen: both steering-clutch flags 0x1F9/0x1FA = 1, brakes 0x1FC/0x200 = 0, steerBuildup 0xD8 = 0. Pivot: mainClutchEngaged 0x1F8 = 1, gear 1.
   - Regen off: release inner (flag 0) and brake = 1.
   - Leave throttle, launch and shift to vanilla.
2. **`ClutchBraking.ExecuteDriverFixedUpdate` prefix** (only if needed): write InternalState NativeArray fields (e.g. idealGear) before vanilla copies them.
3. **`ClutchBraking.ScheduleForceUpdate` 0x1820DC070 prefix (return true):** write outputs[0/1].finalDriveRatio, k_s 0x100 and cap_s 0x104 (scaled from cached bases), and the CVT ratio (activeRatio, Ratio, driveGears[0], driveRatios[0]).
4. Setup: postfixes on `ClutchBrakingPowertrain.GetBehaviour` 0x181EAD220 and `TransmissionBlock.GetBehaviour` 0x181F29060. Save and editor: `TransmissionBlueprint.Save` / `Load`, `TransmissionPropertyDrawer.DisplayBasicEdit` / `DisplayAdvancedEdit` (or `TransmissionEditor.OnGUI`).

Risks:
- Clutch-damper instability if |FDR| rises above base without lowering k_s (see §4).
- Steering-clutch slip under heavy regenerative load (raise cap_s).
- Ground skid resistance may make the real radius larger than R. That is physics, not a bug.
- AI turning feel changes.
- The one-tick body lag is vanilla.
- With more than one track per side (`MultiPropulsionBlock`), confirm how the slices map before relying on outputs[0/1].
- In game, verify the pivot sign convention and that UpdatePivot / Launch keep a gear engaged.

**Safe to patch** (main thread, large): ExecuteDriverFixedUpdate (ClutchBraking), ClutchBraking.ScheduleForceUpdate, PowertrainBehaviour.FixedUpdate 0x1820DE530, VehiclePowertrainBehaviourModule.FixedUpdate 0x1820E5D60 (postfix only, if needed), ClutchBrakingPowertrain.GetBehaviour, TransmissionBlock.GetBehaviour, ClutchBraking ctor 0x1820D8DD0, TransmissionBlueprint Save/Load, the transmission editor drawers listed above, TrackAssembly.CreateTrackController 0x18205E930 (postfix for base FDR).

**Never patch:**
- Job and worker code: `ClutchBrakingForceUpdateJob.Execute` 0x1820DC500, `TwinTransmission+PhysicsUpdateJob.Execute` (calls PowertrainUpdateJob at 0x1820E380E / 0x1820E3886), `PowertrainUpdateJob.Execute` 0x181ECFE40, `ApplyBeltTension` 0x181ED05C0, `EngineUpdateJob.Update` 0x181ED4F50, `TransmissionUpdateJob.Update` 0x181ECF1F0 / `SetActiveGear` 0x181ECF490 / `GetIdealGear` 0x181ECF670, `PowertrainBehaviour.UpdateClutch` 0x1820DEF60, `Traction.*`, `TrackPhysicsUpdateJob.*`, the belt and segment jobs.
- Tiny leaves and getters: `PowertrainBehaviour.SetInputs` / `UpdateStopTime` 0x1820DEA70 / `GetBrakeFraction` / `GetAutoBrakeFraction`, `ClutchBraking.SteeringClutchUpdate` 0x1820DB070 / `UpdatePivot` 0x1820DA6E0 / `get_DrivetrainRPM` 0x1820D9160, `TrackBehaviour.get_UpdateJob` 0x181CED560 / `get_JobBuffer` 0x181CED300 / `set_JobBuffer` 0x181CED310 / `get_State` 0x181CED3D0, `TransmissionState.Get*` 0x181ECF180–0x181ECF1A0.
- Also avoid `TrackBehaviour.FixedUpdate` 0x181CED7D0 and `LoadSettings`. They are main thread but reached only by interface dispatch, and data writes cover the need.

Open points (verify in game):
- The real κ margin (log k_s, FDR, I_s per vehicle).
- The tanh helper's exact slope.
- `TrackBlueprint.TrackSeparation` units.
- Whether `TransmissionBlueprint.Clone` uses serialization.
- How `MultiPropulsionBlock` slices outputs.
