# Vanilla powertrain: research for new engines, transmissions, steering, fuel and cooling

Sprocket on Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788. All VAs are in GameAssembly.dll (image base 0x180000000). Offsets count from the start of the object (IL2CPP instance fields begin at 0x10). Offsets inside value types (jobs, states) count from the start of the struct. Constants are written as `name = value [float VA]`.

Already covered elsewhere and not repeated here: `research-health.md` (engine health pool, engine state byte 0x1C, shutdown reasons, stall below 50 rpm, health→torque multiplier, transmission 0x50 output multiplier, fuel-tank leaks).

Scratch dumps used for this file are in `%USERPROFILE%\AppData\Local\Temp\claude\s\566820161869\scratchpad`:
- `er.txt`: EngineRules
- `eng.txt`: torque curve and engine job
- `cbjob.txt`: clutch-braking job, transmission job, track job
- `steer.txt`, `cb2.txt`: driver logic
- `fire2.txt`: fire
- `fuel.txt`, `vp2.txt`, `vas.txt`

## 0. Architecture: one physics tick

```
VehicleMovementRegister.FixedUpdate(dt)                                   (main thread)
 └ VehiclePowertrainBehaviourModule.FixedUpdate            0x1820E5D60
    └ PowertrainBehaviour.FixedUpdate(dt, fwdVel, incline) 0x1820DE530
       ├ gearbox health → allowShift; engine ignition (UpdateEngineIgnition, inlined)
       ├ throttleInput 0xB8 = |throttleTarget 0x18|; steerInput 0xBC = |steerTarget 0x1C|   (no smoothing)
       ├ action 0xAC = virtual ExecuteDriverFixedUpdate(dt)          vtable +0x268
       │   ClutchBraking 0x1820D9C50 / TwinTransmission 0x1820E0490
       │   → UpdateStopped / Launch / Pivot / Accel / Steer / Shift / Coast / Brake
       ├ engine.Throttle = appliedThrottle 0xC8 ; engine.Update(dt) (EngineBehaviour.Update: fuel, stall, over-rev)
 └ PowertrainBehaviour.ScheduleForceUpdate(dt, dependsOn)   (virtual)
     ClutchBraking 0x1820DC070 / TwinTransmission 0x1820E0D00
     copies engine.UpdateJob, transmission.UpdateJob and the track PowertrainUpdateJobs into its own job struct, then schedules it on a WORKER THREAD:
       ClutchBraking+ClutchBrakingForceUpdateJob.Execute   0x1820DC500
       TwinTransmission+PhysicsUpdateJob.Execute            (nested type; resolve via interop)
         loop 200 sub-steps (dt/200 [183FB3998]):
           EngineUpdateJob.Update(dt/200)            0x181ED4F50
           TransmissionUpdateJob.Update(dt/200)      0x181ECF1F0
           main and steering clutch ramps (PowertrainBehaviour.UpdateClutch 0x1820DEF60, static)
           5 iterations of a stiff clutch/split-gear coupling (torque = clamp(stiffness*Δangle, ±capacity*f(clutch)))
           PowertrainUpdateJob.Execute(left) / (right)   0x181ECFE40   ← per-track sprocket, brake, belt
         ideal gear (TransmissionUpdateJob.GetIdealGear 0x181ECF670) → InternalState.idealGear
 └ TrackPhysicsUpdateJob (Sprocket.ContinuousTracks) applies belt traction to the rigidbody
```

Consequences for modding:
- Everything inside the job (`*Job.Execute`, `EngineUpdateJob.Update`, `TransmissionUpdateJob.Update`, `PowertrainUpdateJob.Execute`, `TorqueCurve.Sample`, `UpdateClutch`) runs on Unity worker threads. **Never Harmony-patch these.** IL2CPP worker threads are not attached to the managed runtime, so a managed detour would crash or misbehave. The methods are IL2CPP code, not Burst: `lib_burst_generated.dll` exists, but it holds no Sprocket job names, and the job bodies are present in GameAssembly and called directly.
- Change job behaviour by writing **data** on the main thread before scheduling:
  - fields of the behaviour or its embedded job struct;
  - contents of the NativeArrays the job reads (torque table, gear ratios).
- Good places to write:
  - a postfix on `ExecuteDriverFixedUpdate`;
  - a prefix on `ScheduleForceUpdate`;
  - a postfix on `EngineBehaviour.SetBlueprint` for one-time data.
- The job struct is copied by value at schedule time. NativeArray contents are shared by pointer, so in-place writes to them are seen by the next job.

Only two drivetrain behaviours exist: `Sprocket.Vehicles.Powertrains.ClutchBraking` and `TwinTransmission`. Both derive from `PowertrainBehaviour`. The "powertrainSteering" part (`powertrainSteeringPart.json`, type `powertrainSteering` → `PowertrainSteeringControls`) is only the driver's controls model. It is not a steering type.

Layout factories create the behaviours. Both are VehicleComponents with `GetBehaviour(IPowertrainComponentSource, IHealthPoolSource)`:
- `Layouts.ClutchBrakingPowertrain.GetBehaviour` 0x181EAD220 calls `new ClutchBraking(engine, transmission)`.
- `Layouts.TwinTransmissionPowertrain.GetBehaviour` 0x181EB8060 calls `new TwinTransmission(engine, left, right)`.
- The layout component type comes from the powertrain part JSON: `"type": "clutchBraking"` or `"twinTransmission"`.
- `VehiclePowertrain.EnableBehaviour` 0x181EB8D60 drives this.

---

## 1. Engine

### Blueprint
`Sprocket.Vehicles.Engines.EngineBlueprint : Blueprint`. Stored fields (the getters compute everything else):

| Off | Field | Saved as |
|---|---|---|
| 0x30 | EngineLayout (int enum: None, V, Inline, Radial) | `EngineLayoutID` |
| 0x34 | CylinderCount (byte) | |
| 0x38 | CylinderVolume (float, **litres per cylinder**) | |
| 0x3C | TechnologyFactor (0..1, from tech) | |
| 0x40 | IdleRPMLegacy (u16) | |
| 0x42 | Downshift (u16 rpm) | |
| 0x44 | Upshift (u16 rpm) | |
| 0x46 | CustomRevLimit (i16; RevLimitOverride when > 0) | |
| 0x48 | TorqueCoefficient (float, from tech) | |

- `Save` 0x181DA0CE0 and `Load` 0x181DA0CA0 → `LoadV0` 0x181DA0EF0.
- Tech values are written by `ApplyDefaultTechValues` and by `CombustionEngine.SyncBlueprintTech`, from `EngineTechnology` (ScriptableObject: engineTechFactor, torqueCoefficient).

The getters are **inlined formulas**. They do not call EngineRules, except MaxRPM. Here n = cylinder count, v = litres per cylinder, t = tech factor.

| Getter | VA | Formula |
|---|---|---|
| Volume | 0x181DA0370 | (n^1.8 · 8 · (v + 0.1)) · 0.001 + 0.35 m³ |
| Mass | 0x181DA0240 | Volume · 1000 kg. The box is "engine density 1000 kg/m³". A V12 of 1.5 L is about 1.47 t. |
| Durability | | Volume · 1000 · 0.15 (int). The battle pool is fixed at 500 HP anyway. |
| MaxTorque | 0x181DA0580 | (810 + 500 · t^0.2) · (n · v · 5.66038e-5) · 1000 Nm, i.e. 0.0566 · L · (810 … 1310). In battle it is ×TorqueCoefficient. |
| MaxRPM | 0x181DA0670 | EngineRules.CalculateMaxRPM(v, t) = (2200 · √t + 1200) / (v/3)^0.3. Small cylinders rev high. |
| IdleRPM | 0x181DA0950 | MaxRPM · 0.2 |
| FuelPerRevolution | | n · v · 5.66038e-5. **Unused in battle** (the behaviour recomputes the same value). |
| Inertia | 0x181DA0B20 | EngineRules.CalculateInertia: (v · 0.001)^(4/3) · n · 3000 |
| FrictionCoefficient | 0x181DA0BB0 | v^(1.6 − 0.4t) · n · (0.05 − 0.03t), t clamped 0..1 |
| Efficiency | | clamp01((v − 3) / −2.5) · t²: display only, also EngineBehaviour.get_Efficiency 0x181D96F50 |
| AutoRevLimit | | min(Upshift + 50, MaxRPM) |
| AveragePower, EngineLitres | | display |
| TorqueCurve / RevLimiterCurve / BrakeCurve (AnimationCurve) | | EngineRules defaults, **editor display only** (see the torque curve below) |

`Sprocket.Engines.EngineRules`: all constants are compile-time literals (patch the users, not the fields). The `.cctor` is at 0x181D98610. The static functions are at 0x181D97F50–0x181D984C0:
- CalculateMaxRPM 0x181D98100
- CalculateEngineMaxTorque 0x181D981E0 / 0x181D98280
- CalculatePowerAtRPM 0x181D982E0. It samples an AnimationCurve: kW = curve(rpm/maxRPM) · T · rpm / 9.5488 · 0.001.

Other literals:
- EngineFireDuration 6
- StartupTime 2 (unused; the real start is 1 s)
- DamagePerExcessRPM 0.01, RPMDamageInterval 1
- ExhaustRateRPMRange (0, 2000)
- Default curves:
  - DefaultTorqueCurve is a **flat line** = 1.
  - RPMLimitCurve: 1 up to 0.95, then 0 at 1.0.
  - EngineBrakeCurve: 0 → 0.05 at 0.95 → 1 at 1.0.

### Engine models (inline / V / radial)
- The JSON part `inlineEngineModel.json` / `vEngineModel.json` / `radialEngineModel.json` has component type `engineModel`, which becomes `EngineModelDefinition` (factory `EngineModelComponentFactory`). Its fields:
  - layout key "inline" / "v" / "radial" (`GetLayoutKey` / `GetLayoutFromKey`);
  - materialGuid, startMeshGuid, cylinderSegmentMeshGuid, outputMeshGuid;
  - baseCylinderCount, cylindersPerSegment, maxCylinderCount;
  - cylinderDisplacement (the reference litres the mesh was modelled at: 3.464 / 1.85 / 1.777);
  - start / cylinder / output segment lengths, output offsets, centreOfMassHeight.
- The engine part (`combustionEnginePart.json`, guid ebcf5eda…) carries:
  - `combustionEngine` → `CombustionEngine` (VehicleComponent; EngineComponentFactory);
  - `powertrainNode`;
  - `fuelReserve` (capacity 1, the built-in reserve).
- `CombustionEngine.layoutModelGuids` (Dictionary<EngineLayout,string>) maps layout to model part. `TryGetModelDefinition(layout)` resolves the definition. `builtLayoutDef` is at 0xF8.
- Building:
  1. `CombustionEngine.Build` 0x181D9CC70 calls `BuildEngineBlueprint` 0x181D9CCF0.
  2. That makes `EngineModelBlueprint {CylinderCount, CylinderVolume, EngineLayout, Flipped}` and calls `ICombustionEngineModelGenerator.Generate`, implemented by `CombustionEngineModel`.
  3. `CombustionEngineModel.GenerateMesh` 0x181D9F0E0 stacks start + N cylinder segments + output.
  4. The cylinder segment count comes from `EngineModelDefinition.GetCylinderSegmentCount` / `GetLength` 0x181DA27E0.
  5. The whole model is uniformly scaled by `EngineRules.CalculateScaleFactor` = (v / def.cylinderDisplacement)^(1/3).
- The layout is tech-gated:
  - tech names "vEngineLayout", "inlineEngineLayout", "radialEngineLayout" (EngineRules.GetTechID);
  - editor option list `CombustionEngineComponentEditor.EngineLayoutOptions` / `AvailableLayoutOptions`.
- **Layout changes only the mesh and the allowed cylinder counts.** No performance number depends on EngineLayout.
  - For mod engine *types* (diesel / 2-stroke / turbine), do not add EngineLayout enum values. Store the type in a mod key on the EngineBlueprint (§6) and keep the vanilla layout for the mesh.
  - A new look can be another `engineModel` part JSON. That still needs a new layout key, though, because `GetLayoutFromKey` only knows the three.

### Runtime: EngineBehaviour (`Sprocket.Engines.EngineBehaviour`)
The field map is in research-health.md. The parts needed here:
- 0x18 cylinderDisplacement (litres per cylinder)
- 0x40 cylinderCount
- 0x44 / 0x48 targetMax / targetMinRPM (Upshift / Downshift)
- 0x50 maxFuelUsePerRotation
- 0x54 TechFactor
- 0x60 the embedded **EngineUpdateJob** (struct offsets in brackets):

| Behaviour off | Job off | Field |
|---|---|---|
| 0x60 | +0x00 | maxTorque (Nm) |
| 0x64 | +0x04 | inertia |
| 0x68 | +0x08 | healthFraction |
| 0x6C | +0x0C | maxSpeed (rad/s) = MaxRPM · 0.10472 |
| 0x70 | +0x10 | throttle |
| 0x74 | +0x14 | revLimit (rad/s) |
| 0x78 | +0x18 | frictionCoefficient |
| 0x7C | +0x1C | operatingSpeed (rad/s) = **Downshift** rpm · 0.10472 |
| 0x80 | +0x20 | idleSpeed (rad/s) = IdleRPM · 0.10472 |
| 0x88 | +0x28 | internalStateReference (NativeArray<EngineInternalState>: speed, accel, angle, generatedTorque, returnTorque, fuelInjectionFraction) |
| 0x98 / 0xA0 / 0xA4 | +0x38 | **torqueCurveLookupTable** (NativeArray<float2>: ptr, length, allocator = 4 Persistent) |
| 0xA8 | +0x48 | outputStateReference (NativeArray<EngineOutputState>: AngularSpeed, OutputTorque, ReturnTorque) |

`EngineBehaviour.SetBlueprint(IEngineBlueprint)` 0x181D97340 (large, safe to postfix):
- It reads interface slots 9 MaxTorque · 8 TorqueCoefficient → 0x60; 4 IdleRPM; 5 Downshift; 12 MaxRPM; 6 Upshift; 1 count; 2 volume; 3 tech; 13 RevLimit; 14 Inertia; 21 Friction.
- maxFuelUsePerRotation = n · v · 5.66e-5.
- It disposes any old table and builds the new one: **table[i] = (normalised.x · maxSpeed, normalised.y · maxTorque)**, from the static `TorqueCurve.NormalizedTorqueCurveLookupTable`.
- `CreateTorqueCurve` 0x181D977E0 is the same scaling as a helper.

**The real torque curve.** `TorqueCurve.NormalizedTorqueCurveLookupTable` is built in `.cctor` 0x181ED5570 and is a hard-coded, static, shared array. It is used for all engines, whatever the blueprint's AnimationCurve says. x is the speed fraction of MaxRPM; y is the torque fraction:

| x | 0 | 0.05 | 0.1 | 0.2 | 0.4 | 0.6 | 0.8 | 1.0 | 1.2 |
|---|---|---|---|---|---|---|---|---|---|
| y | 0 | 0.05 | 0.3 | 0.65 | 0.85 | 0.95 | 1.0 | 0.8 | 0 |

`TorqueCurve.Sample(table, x)` 0x181ED5260:
- monotone cubic Hermite (harmonic-mean tangents, zero tangent at local extrema);
- clamps to the end y values outside the table;
- binary search, so any length ≥ 2 works.

`EngineUpdateJob.Update(dt)` 0x181ED4F50 (job, do not patch), per sub-step:
1. **Rev limiter.** If speed > revLimit − 5.236 (b = 50 rpm): x = (speed − (revLimit − b)) / b; throttle *= 1 − x⁴ (`SpeedLimiterEasing`); extra drag (speed − (revLimit − b)) · friction · 5 · x².
2. **Idle governor.** If throttle < 0.01: below idle − b the throttle is 1; between idle − b and idle it is 1 − ((speed − idle + b)/b)²; above idle it is 0.
3. **Engine braking.** Above idle: drag += ramp · (1 − throttle)³ · speed · friction.
4. **torque = Sample(table, speed) · throttle · healthFraction − drag.**
5. accel = (torque + ReturnTorque) / inertia; speed += accel · dt. Speed is floored to 0 below 5.236 rad/s. angle += speed · dt.
6. The result is written to the internal and output state. fuelInjectionFraction = effective throttle.

Fuel draw is in `EngineBehaviour.Update` (main thread, research-health.md): Pull(speed/2π · maxFuelUsePerRotation · dt · fuelInjectionFraction). **Fuel scales with revolutions × throttle × displacement only.** Torque produced, load and efficiency do not enter it.

Gear selection also reads the torque table: `TransmissionUpdateJob.GetIdealGear(... torqueCurve, ratios, torqueMargin)`. A changed table therefore changes shift choice automatically.

### Replacing the torque curve (new engine types)
The cleanest hook is a postfix on `EngineBehaviour.SetBlueprint`. After it runs, either:
- (a) write new y (and x) values **in place** into the 9-point table at `*(float2*)[beh+0x98]` (length at 0xA0), or
- (b) allocate a new `NativeArray<float2>(N, Allocator.Persistent)`, dispose the old one, and write ptr/length/allocator to 0x98/0xA0/0xA4.

The clutch job copies `engine.UpdateJob` every tick, so the new pointer propagates. Points are absolute (rad/s, Nm). Also:
- adjust 0x60 maxTorque (used for clutch capacity, exhaust, AI);
- adjust 0x6C maxSpeed, 0x74 revLimit, 0x7C/0x80 operating and idle speeds, 0x50 fuel per rev, 0x64 inertia;
- also postfix the `EngineBlueprint` getters (MaxTorque, MaxRPM, IdleRPM, Mass, Volume, Inertia) so the editor, mass and gearbox auto-configuration agree.

Clutch stiffness and capacity are computed **once** in the ClutchBraking or TwinTransmission ctor from the engine's MaxTorque (§2). Set MaxTorque before the powertrain behaviour is constructed (in SetBlueprint or the getter), or rewrite the job fields afterwards.

Per type:
- **Diesel:** high low-end torque, low max rpm.
  - Lower MaxRPM (getter postfix).
  - Table y like 0.75 / 0.9 / 1.0 / 1.0 / 0.95 / 0.85, with a steep fall after 1.0.
  - Lower fuel per rev (better efficiency), higher mass and inertia, higher idle fraction.
  - Optionally torque ×1.2.
- **2-stroke:** narrow peaky band. Table y low until about 0.6, peaks at about 0.85–0.95, drops hard by 1.05. Fuel per rev ×1.5–2 (a power stroke every revolution); lower mass per litre.
- **Turbine** (free power turbine: torque highest at stall, falling about linearly to 0 at max output speed): table (0, 1.0) … (1.0, 0.1). Two vanilla behaviours fight this:
  1. The job floors speed to 0 below 50 rpm, and `EngineBehaviour.Update` **stalls** the engine below 50 rpm when loaded (shutdownReason 4).
  2. The idle governor only acts at throttle < 0.01.

  So a turbine needs the stall suppressed. For example: prefix or postfix `EngineBehaviour.Update` to clear shutdownReason 4 and restore state 4. Better: model the gas generator separately and keep the job's "engine" as the output shaft with idle speed 0 and the vanilla starter skipped. Fuel should then be per-second at gas-generator throttle, not per revolution: replace the Pull in a prefix of `EngineBehaviour.Update` (large, main thread, OK to patch). Expect to tune the launch logic (§2), which revs the engine before engaging the clutch.

---

## 2. Transmission, clutches and steering

### Transmission data
- `TransmissionBlueprint`: MaxInputTorque 0x34, MaxResistanceTorque 0x38, FinalDriveRatio 0x3C, meshType string 0x50 ("constantMesh" / "synchromesh" / "slidingMesh"), driveGears 0x58, reverseGears 0x60 (`GearAssemblyBlueprint.gearRatios`).
  - Auxiliary ratio, multi-stage thresholds and AutoConfigure flags.
  - `Save` 0x181F2C430, `Load` 0x181F2BF10.
  - The final ratios come from `GetRatios(source, multiplier, aux)`.
- `TransmissionBlock` (VehicleComponent) holds resultingDriveRatios 0x158 and Reverse 0x160.
- Its `GetBehaviour` 0x181F29060 calls `new TransmissionBehaviour(driveRatios, reverseRatios, meshType)`, ctor 0x181F25080. The ctor sets:
  - outputTorqueMultiplier (job +0x30, behaviour 0x50) = 1 and allowShift 0x41 = 1;
  - gearDisengagePeriod (behaviour 0x48) = **0.1 s**;
  - gearEngagePeriod (0x4C) by mesh type: ConstantMesh(0) **0.1 s**, Synchromesh(1) **0.3 s**, SlidingMesh(2) **0.2 s**.
- `TransmissionUpdateJob` (embedded at TransmissionBehaviour 0x20):

| Job off | Field |
|---|---|
| +0x00 | driveGears NativeArray<float> |
| +0x10 | reverseGears |
| +0x20 | requestedMode (Drive / Neutral / Reverse) |
| +0x21 | allowShift |
| +0x24 | requestedGear |
| +0x28 / +0x2C | disengage / engage period |
| +0x30 | outputTorqueMultiplier |
| +0x38 | externalState NativeArray<TransmissionState {Ratio 0, Engage 4, ActiveGear 8}> |
| +0x48 | internalState NativeArray<TransmissionInternalState {timeSinceStateEnter 0, timeSinceGearChange 4, engageFraction 8, state 0xC (Neutral / Disengaging / Engaging / Engaged), activeRatio 0x10, activeMode 0x14, activeGear 0x15, lastMode 0x16, lastGear 0x17}> |

- `TransmissionUpdateJob.Update` 0x181ECF1F0 runs the disengage → neutral → engage state machine and ramps Engage.
- `TransmissionState`: outputSpeed = input / Ratio; outputTorque = input · Engage · Ratio; inputTorque = output · Engage / Ratio. Methods 0x181ECF180–0x181ECF1A0.

### Shift logic (automatic only)
- The job computes `InternalState.idealGear` with `GetIdealGear` 0x181ECF670. Inputs: output speed, resistive torque, current gear, min/operating/max engine speed, upshift threshold, torque multiplier, body inertia, shift time, torque table, ratios, margin.
- The main-thread `UpdateAccel` shifts when idealGear != current, subject to all of these:
  - `hardShiftDelay` (PowertrainBehaviour 0x70) since the last change. The Driver sets it: **GearShiftDelay = 3 − 2 · crew efficiency** (Driver.MinEfficiencyGearChangeInterval 3 s, Max 1 s).
  - `noSteerTime` 0x7C > **SteerShiftDisableDelay 1 s** (UpdateSteer and UpdatePivot zero it);
  - transmission allowShift (health ≥ 60%);
  - a failed speed-match retry timer (lastFailedShiftTime 0xF0 + 10 s);
  - hill-start rules.
- Shift sequences (`ShiftState`: synchromesh clutch disengage, or double-declutch with speed match) are in `ClutchBraking.UpdateShift` 0x1820DB5F0 and `TwinTransmission.UpdateShift` 0x1820E2620.
- Launch from standstill is `UpdateLaunch` 0x1820DB1A0 (LaunchState: disengage clutch → select gear → rev → engage). Main clutch engage speed (job 0x10C) is **1.0/s during launch** and **4.0/s during shifts**.
- No manual gear selection exists.

### Clutch-braking (`ClutchBraking`)
Behaviour fields:
- 0xD0 Transmission
- **0xD8 steerBuildup**
- 0xDC shiftGearTarget, 0xE0 shiftStartGear
- 0xE8 / 0xEC track resistance
- 0xF0 lastFailedShiftTime
- **0xF8 updateJob** (ClutchBrakingForceUpdateJob, copied to the worker on schedule)
- 0x220 s (InternalState)

ClutchBrakingForceUpdateJob (behaviour offset = 0xF8 + job offset):

| Job | Beh. | Field |
|---|---|---|
| 0x00 | 0xF8 | mainClutchStiffness = engine MaxTorque · 5 |
| 0x04 | 0xFC | mainClutchCapacity = MaxTorque · 1.5 |
| 0x08 | 0x100 | steeringClutchStiffness = MaxTorque · max \|gear ratio\| · 5 |
| 0x0C | 0x104 | steeringClutchCapacity = MaxTorque · max ratio · 1.5 |
| 0x10 | 0x108 | engineUpdateJob (copy) |
| 0x68 | 0x160 | transmissionUpdateJob (copy) |
| 0xC0 | 0x1B8 | internalStateReference |
| 0xD0 | 0x1C8 | outputs NativeArray<PowertrainUpdateJob> (left, right) |
| 0xE0 / 0xF0 | 0x1D8 / 0x1E8 | left / right PowertrainState arrays |
| 0x100 | **0x1F8** | mainClutchEngaged |
| 0x101 | **0x1F9** | leftClutchEngaged (set to steer > 0: the flag means "this side's steering clutch is released") |
| 0x102 | **0x1FA** | rightClutchEngaged (steer < 0) |
| 0x104 | **0x1FC** | leftBrakeFraction |
| 0x108 | **0x200** | rightBrakeFraction |
| 0x10C | 0x204 | clutchEngageSpeed |
| 0x110 | 0x208 | deltaTime |
| 0x114.. | | gravity, mass, incline, upshiftEngineSpeed, throttleTarget 0x124 (0x21C) |

The stiffness and capacity values come from the ctor 0x1820D8DD0 (literals ClutchStiffnessMultiplier 5, ClutchCapacityMultiplier 1.5).

InternalState (behaviour 0x220+):
- clutchSlip 0, clutchSyncTorque 4
- **mainClutch 8 (0x228), leftClutch 0xC (0x22C), rightClutch 0x10 (0x230)**: 0..1 engagement
- syncTorque 0x14
- left slip / split angle / split speed / split torque 0x18–0x24; right 0x28–0x34
- left / right track speed 0x38 / 0x3C
- idealGear 0x40
- left / right PropulsionReturn 0x44 / 0x50

How it drives the tracks (job `Execute` 0x1820DC500): engine → main clutch → gearbox → split shaft → left and right **steering clutches** → left and right sprocket.
- Each clutch transmits torque = clamp(stiffness · Δangle, ±capacity · g(engagement)), with g a cubic ease (4x³ below 0.5).
- Each track gets `PropulsionInput {angle, angularVelocity, torque, brakeFraction}` = (split angle, split speed, transmitted torque, left/rightBrakeFraction).
- `PowertrainUpdateJob.Execute` returns `PropulsionReturn {angle, angularVelocity, resistiveTorque}`.
- Brake torque = `Traction.CalculateBrakeTorque` 0x181ED4E90 = clamp01(frac) · maxBrake · clamp01(speed term).

Steering (main thread, `SteeringClutchUpdate` 0x1820DB070, about 0x120 bytes, no calls):
- leftClutchEngaged = steer > 0; rightClutchEngaged = steer < 0. The job ramps that clutch open at **5/s**, so it is free after 0.2 s.
- **If throttleInput ≤ 0.01**, the steer-side brake is 1 at once and steerBuildup = 0.
- **Otherwise:** steerBuildup += steer · dt · **0.1** (clamped ±1, reset when the sign flips), and the steer-side brake = |steerBuildup|.
- The brake is written only once that side's clutch is below 0.01 engagement.
- **A full steering brake while driving takes 10 s of held steering.**

### Twin transmission (`TwinTransmission`)
Fields:
- 0xD0 LeftTransmission, 0xD8 RightTransmission
- **0xE0 maxEngineThrottle** (0.5 while gear-steering)
- 0xEE gearSteering
- 0xF0 updateJob (PhysicsUpdateJob)
- 0x270 s

PhysicsUpdateJob:
- 0x0 clutchStiffness, 0x4 clutchCapacity
- **0x8 leftBrakeFraction (beh 0xF8), 0xC rightBrakeFraction (beh 0xFC)**
- 0x10 mainClutchEngaged (beh 0x100), 0x14 clutchEngageSpeed
- 0x30 engineUpdateJob
- 0x88 / 0xE0 left / right TransmissionUpdateJob
- 0x138 internal state, 0x148 outputs, 0x158 / 0x168 output states, 0x178 deltaTime

InternalState: splitGearAngularSpeed / Angle / Torque, clutchSlip, mainClutch 0x14, left / right split angle and torque, left / right input speed, idealGear 0x30.

Steering is `ApplySteering` 0x1820E1350:
- On the inner side it asks the inner transmission for a lower gear: `SetGear(gear, mode)` through the ITransmission interface. The ideal gear is chosen from track speed · 9.549 against the engine rpm window. The outer side keeps its gear.
- If no lower gear exists (inner gear 0), it brakes the inner track instead: the brake moves toward 1 at a rate limited by dt.
- It sets maxEngineThrottle = 0.5 and gearSteering = 1.
- At standstill: pivot (`UpdatePivot` 0x1820E1890), with PivotRotateMaxSpeed 0.5 and NeutralSteerBrakeSpeed 1.
- Each track is driven through its own gearbox from a common split gear, so power is regenerative between the sides by construction.

### Where new steering types fit
Writing a whole new `PowertrainBehaviour` subclass would need ClassInjector virtual overrides of `ExecuteDriverFixedUpdate` and `ScheduleForceUpdate`, plus a native job. That is impractical. The recommended pattern is to keep the vanilla behaviour and **drive its data each tick** from a postfix on `ExecuteDriverFixedUpdate` (large, virtual, main thread) or a prefix on `ScheduleForceUpdate`:
- **Faster or different clutch-brake behaviour:** overwrite steerBuildup 0xD8, the brake fractions 0x1FC / 0x200, the clutch flags 0x1F9 / 0x1FA and appliedThrottle 0xC8 (ClutchBraking).
- **CVT (continuous ratio):** write the wanted ratio each tick into:
  - the transmission's `driveGears` NativeArray (job +0x0, the shared pointer) at the active index;
  - `TransmissionInternalState.activeRatio` (+0x10);
  - `externalState.Ratio`.

  Pick the ratio that holds the engine at peak power (or the operating speed 0x7C) for the current track speed. Suppress gear changes (allowShift 0x41 = 0, or keep requestedGear 0x24 fixed). Works with either behaviour.
- **Double differential (fixed turn radius per gear):** build on **TwinTransmission**. Its two gearboxes already share a split gear, which gives a regenerative path.
  - For steer s and outer ratio r_o, set the inner ratio r_i = r_o · (R + B/2)/(R − B/2) by writing each side's activeRatio / externalState.Ratio. R is the gear's fixed radius and B the track centre distance. Note the speed relation is out = in / ratio.
  - Set gearSteering off, maxEngineThrottle 1, and zero the brakes.
  - Use a fixed radius per gear index; pivot in neutral by giving opposite signs.
- **Regenerative steering (Merritt-Brown style continuous):** the same as the double differential, but R comes from the steer input (and the hydrostatic variant gives a continuous R).
- **Torque per track as output:** the only per-track handles are the PropulsionInput torque (built inside the job from clutch transmission), the brake fraction and ratios. Directly setting track torque would mean replacing the job. One option is a prefix on `ScheduleForceUpdate` that returns `dependsOn` and runs your own simulation on the main thread, calling the native `PowertrainUpdateJob.Execute(dt, stateRef, PropulsionInput)` per track and per sub-step. That costs 400 interop calls per vehicle per tick at vanilla resolution; reduce sub-steps. Avoid unless needed.

---

## 3. Fuel

- **Tanks:** `FuelTank` (VehicleComponent, `fuelTank` JSON).
  - Shape `FuelTankType` {Box 0, Barrel 1}. This is shape only; no fuel types exist anywhere in vanilla.
  - Dimensions 0xF0, axis 0xFC, shape 0x100, capacity 0x104.
  - `GetCapacity` 0x181DB6C50: box = x · y · z · 1000 L; barrel = π · (d1/2) · (d2/2) · L · 1000.
  - `FuelTankBlueprint` Width / Height / Length (u16 mm) 0x30–0x34; `Save` 0x181DB7380, `Load` 0x181DB72C0.
  - Editor: `FuelTankProperties` (capacity, mass, totals, cost) and `FuelTankEditor`.
  - Battle: `FuelTankBehaviour` (Storage capacity / stored; leak logic in research-health.md). `FuelFireExtinguishTime` = 3. `StartFire` 0x181DB56B0 has no direct caller.
- **Reserve:** `FuelReserve` is on every engine part ("capacity": 1, field 0xD0). It has no health pool.
- **System:** `Sprocket.Vehicles.Powertrains.FuelSystem` (created by `VehiclePowertrainFactories.CreateFuelSystem`):
  - fields: tanks array, active tank;
  - `Pull(desired)` 0x1820DD900 drains tanks one at a time (TryGetFirstAbove 0x1820DD810, threshold [183FB3B88]);
  - `ConsumeFromAll` 0x1820DDAA0.
  - The engine uses it as `IFuelProvider` (EngineBehaviour 0x10). When Pull returns less than requested, the engine shuts down OutOfFuel (2).
  - The fuel units are the same "litres" as tank capacity.
- **Consumption:** per engine revolution only (§1). `FuelConsumptionRules.GetConsumedFuel(mass, distance)` 0x1820E6F60 (7.21e-8 · mass · distance) and `GetConsumedFuelAtTopSpeed` are designer and scenario range estimates (`MinFuelCapacityCriterion`). They are not the battle burn.
- **Fuel types (mod):** add a key to the EngineBlueprint (engine fuel: petrol / diesel / kerosene) and optionally to the FuelTankBlueprint. Then apply:
  - per-litre energy by scaling 0x50 maxFuelUsePerRotation in a SetBlueprint postfix;
  - flammability: tank fire threshold in a `FuelTankBehaviour.OnHealthChanged` postfix (0x181DB57D0);
  - leak rate.

  Mixed fuel across tanks needs a per-tank tag kept in a side dictionary keyed by FuelTank pointer.

---

## 4. Fire

- **Sources** (`IFireSource.FireStarted` events, all with `FireStartEventArgs.FireDuration` +0x10):
  - engine at 0 HP: 6 s (EngineRules.EngineFireDuration);
  - fuel tank: 3 s, on a big single pierce / thermal hit (condition probably unreachable, see research-health.md);
  - others implementing IFireSource.
- **Controller:** one `FireControlVehicleModule` per vehicle (`Sprocket.Vehicles.Fires`). Fields:
  - fireControl 0x20, effectFactory 0x28, fireSources 0x30, fireExits 0x38, **extinguishers 0x40** (IFireExtinguisher[]), receiver 0x48 (IFireReceiver: ComponentHealthPools, SetOnFire);
  - FireStarted 0x50, FireStopped 0x58, lastDamageTime 0x60;
  - literals FireDamageApplyInterval 1, MaxFiresPerVehicle 2.
  - `OnFireSourceFireStarted` 0x182109570 → `StartFire` 0x1821095F0.
- `FireControl` fields: currentFireDuration 0x10, extinguishPerformed 0x14, AutoExtinguishEnabled 0x18, ManualExtinguishInProgress 0x19, onFire 0x1A.
  - `StartFire(d)` 0x1821085D0: if not burning, onFire = 1, progress 0, duration d. **If already burning, the duration is added** (fires stack).
  - `ExtinguishUpdate(dt, rate)` 0x182108600:
    - only when Auto or Manual is set: progress += rate · dt; when progress ≥ duration the fire is out;
    - otherwise progress decays by 1 per call (ExtinguishDecay).
  - **The "duration" is extinguishing work, not a burn time. A vanilla fire does not go out by itself.**
  - `GetDamage(dt)` 0x182108660 = dt · **5** (DamagePerSecond).
- `FireControlVehicleModule.Update` 0x182109AF0:
  - sums `IFireExtinguisher.ExtinguishRate` over extinguishers. These are the crew seats: `CrewSeat.get_ExtinguishRate` is virtual (vtable +0x1A8), presumably the occupant's efficiency.
  - runs ExtinguishUpdate;
  - every 1 s calls `ApplyFireDamage` 0x182109E90 with 5 · elapsed.
- `ApplyFireDamage` applies that HP to **every** pool in `receiver.ComponentHealthPools` (IDurable slot 5 = HealthDelta) with a static DamageModifiers (class static +0x40; presumably thermal, unverified).
  - Modules whose thermal modifier is 0 take nothing: engines, transmissions, fuel tanks (1, 0.25, 0.01, 0) / (1, 0, 0.05, 0).
  - In practice fire damages the crew and anything with a thermal modifier above 0.
  - There is no spread between modules: one vehicle-wide fire.
- **Manual extinguish:** `Sprocket.Gameplay.Tasks.ExtinguishTask` (Update 0x181F5DE80) sets `IFireController.ManualExtinguishInProgress` while held and reads FractionExtinguished. Auto-extinguish is the `AutoExtinguishEnabled` flag (setter not traced; presumably AI or crew).
- **Ammo cook-off:** a separate system, `FlameoutControlVehicleModule` (`Sprocket.Vehicles.AmmunitionStorage`):
  - fields: sim (`FlameoutSimulation` {Unburnt, Burning, Burnt, InternalPressure, PressureReleaseArea}) 0x40, lastDamageApplyTime 0x54, FlameoutStarted 0x60;
  - literals IgniteRate 20, BurnRate 0.1, PressureConversionFactor 5e5, PressureReleaseDecayConstant 0.15, DamageApplyInterval 0.5 s, PressureDamageCoefficient 0.025, with FlameoutDamageModifiers;
  - it blows the exits (`BlowExit`). It is triggered by the rack (research-health.md).
- **Mod hooks:**
  - fire chance / duration: prefix `FireControlVehicleModule.StartFire` (large);
  - damage: prefix `ApplyFireDamage`;
  - extinguishers (a fire-suppression module): add rate in an `Update` postfix, or set AutoExtinguishEnabled;
  - a fuel-type-dependent fire: in the fuel-tank OnHealthChanged postfix, call `FuelTankBehaviour.StartFire` 0x181DB56B0.
  - Do not patch the tiny FireControl leaves (StartFire, ExtinguishUpdate, GetDamage, get_FireExitIntensity).

---

## 5. Heat, cooling, intake, exhaust

- **No heat or cooling simulation exists.** No temperature field is anywhere in the engine, transmission or powertrain types.
- **No air-intake model exists.** Vent parts are cosmetic models.
- `Sprocket.Exhausts` is **visual only**:
  - `EngineExhaust` (VehicleComponent; outputLocalPosition / Euler from the part JSON) is the smoke emitter location.
  - `ExhaustEffects` (VehicleModule) reads `IExhaustProducer.ExhaustInfo` from the engine (`EngineBehaviour` explicit getter 0x181D96FF0): Rate = clamp01(speed / (0.9 · maxSpeed)) blend, Throttle = job throttle, FuelBurnFraction = clamp01(generatedTorque / maxTorque). These drive `ExhaustEffect` VFX properties (rate, richness, inherited velocity).
  - `EngineFXAddon` / `EngineFXConfig` pick the engine audio by cylinder count and displacement.
- **A cooling module has to be all mod state.** For example, a heat value per engine fed by generatedTorque · speed · (1 − efficiency), shed by radiator and vent parts. Apply its effects through existing data:
  - power derate: scale healthFraction 0x68 or table y;
  - damage: HealthDelta on the engine pool;
  - fire: raise `EngineBehaviour.FireStarted`, or call FireControl StartFire.
- Tick it from a postfix on `PowertrainBehaviour.FixedUpdate` or `EngineBehaviour.Update`. Read speed 0x28, generated torque 0x34 and throttle 0x70 from the engine behaviour.

---

## 6. Editor and saving

- **Engine editor:** `CombustionEngineComponentEditor` (VehicleComponentEditor<CombustionEngine>).
  - `OnGUI(IGUILayout)` 0x181DA76F0: layout dropdown (`EngineLayoutOptions` / `AvailableLayoutOptions`, `SetEngineLayoutRevertable`), presets, basic and advanced pages (`DesignerFramework.PageHandler`).
  - It owns `EngineProperties` (PropertyGroup<EngineBlueprint>). Its FloatProperty fields: cylinderCount, cylinderVolume, idleRPM, downshift, upshift, mass, torque, inertia, maxSafeRPM, powerOutput, specificPower, revLimit; plus BoolProperty overrideLimiter. `SyncDependentValues` is 0x181DA4E30.
  - It also owns `EnginePropertyDrawer` (`OnGUI` 0x181DA60C0, `DisplayPhysical`).
- **Transmission editor:** `TransmissionEditor.OnGUI` 0x181F33A30, `TransmissionProperties` (MeshType StringProperty, gear assemblies), `TransmissionPropertyDrawer.OnGUI`.
- **Fuel tank editor:** `FuelTankProperties.DisplayInternalFuelDesignInterface`.
- **Adding a selector** (engine type, fuel type, transmission type): use the same pattern the ammo mod uses on `CannonEditor.OnGUI` and `AmmoRackProperties.OnGUI`. Postfix (or prefix) `EnginePropertyDrawer.OnGUI(IGUILayout)` or `CombustionEngineComponentEditor.OnGUI`, and draw a dropdown with the IGUILayout API. On change:
  - write the mod data;
  - mark the blueprint dirty so the stats rebuild (call `EngineProperties.SyncDependentValues`, or raise the property change the editor listens to);
  - getter postfixes on `EngineBlueprint` make the vanilla stat rows show the modified numbers.

  The steering type is part of the powertrain part (`clutchBraking` / `twinTransmission` layout). A mod steering type is best stored as a key and selected in `VehiclePowertrainEditor`, or added as a variant on top of an existing layout.
- **Saving:** `EngineBlueprint.Save` 0x181DA0CE0 and `Load` 0x181DA0CA0, `TransmissionBlueprint.Save` / `Load` (0x181F2C430 / 0x181F2BF10) and `FuelTankBlueprint.Save` / `Load` (0x181DB7380 / 0x181DB72C0) all have the signature `Save(IBlueprintSerializer, BlueprintSaveContext)` / `Load(IBlueprintDeserializer, FileVersion, BlueprintLoadContext)`. That is the same as CannonBlueprint, so the ammo mod's `LauncherData` pattern carries over unchanged:
  - in a Save postfix, `info.AddValue("moduleOverhaul", json)`;
  - in a Load postfix, `ReadOptionalString(info, key)` (it handles `BlueprintCopier` and `SerializationBlueprintWrapper`, so copy, paste and preset paths work).
  - Key data by blueprint pointer.
  - Battle code reaches the blueprint through `CombustionEngine.blueprintSlot` 0xD8 (`.Blueprint`) and `TransmissionBlock.blueprintSlot` 0xF8.
- The powertrain layout itself saves through `VehiclePowertrain.SaveDataInternal` / `LoadDataInternal` (SerializationInfo, `PowertrainBlueprint`). Use it for a vehicle-wide steering-type key.

---

## 7. Driver input lag (for a "driver controls" module)

Where the delay comes from, in order along the chain:

1. **Driver crew task** (`Sprocket.Vehicles.CrewSystems.Driver`): inputs at 0x20 (Steer 0x20, Throttle 0x24, Flags 0x28), solution 0x2C.
   - `ExecutePerform` 0x181D5F6B0 copies solution → inputs with **no smoothing**. Its step limiter (±2 per call when |Δ| > 2) can never trigger for inputs in −1..1.
   - It sends them with `IDriverInputReciever.SetInputs`.
   - It sets **GearShiftDelay = 3 − 2 · clamp01(efficiency)** s through receiver slot 4. This is the only efficiency effect on driving.
   - If no crew member performs the task, `ExecuteUpdateEnd` 0x181D5F8B0 sends `DriverInputs.Idle`.
   - Crew efficiency does **not** scale steering, brake or throttle rates.
2. **`PowertrainBehaviour.SetInputs`** 0x1820DF2C0 stores throttleTarget 0x18 and steerTarget 0x1C directly. **`FixedUpdate`** copies their absolute values to throttleInput 0xB8 and steerInput 0xBC. Again no smoothing.
3. **ClutchBraking per-tick ramps.** These are compile-time literals, so change them by overwriting the resulting fields:

| What | Rate | Where | Effect |
|---|---|---|---|
| Steering clutch release / re-engage | 5 /s (SteeringClutchSpeed / DisengageSpeed) | in job, `UpdateClutch` | 0.2 s |
| **Steering brake while moving** | steerBuildup += steer · dt · **0.1** | `SteeringClutchUpdate` | **10 s to full brake**; main cause of the lag |
| Steering brake when throttle released | instant 1 | same | |
| Pivot brakes | → 1 at 1 /s | `UpdatePivot` 0x1820DA6E0 | 1 s |
| appliedThrottle 0xC8 | 2 /s (throttleShiftSpeed) | Accel / Steer / Pivot | 0.5 s |
| Brake release when accelerating | 3 /s (brakeShiftSpeed) | `UpdateAccel` 0x1820DA8B0 | |
| Service brakes | `Mathf.SmoothDamp` to the logistic target 1 / (1 + exp(−0.1 · (speed − 10))), smoothTime 0.2 s, velocity refs 0xA4 / 0xA8 | `UpdateBrake` 0x1820DA2A0, `UpdateStopped` | |
| Main clutch | 1 /s launch, 4 /s shift (job 0x10C) | `UpdateLaunch` / `UpdateShift` | |
| Gear engage | 0.1–0.3 s by mesh type | TransmissionBehaviour 0x48 / 0x4C | |
| Shift lockouts | hardShiftDelay 0x70 (1–3 s), SteerShiftDisableDelay 1 s after any steer (noSteerTime 0x7C) | | |

4. **TwinTransmission:**
   - gear steering needs a gearbox shift on the inner side (disengage 0.1 s + engage 0.1–0.3 s, plus allowShift);
   - brake fallback ramp in `ApplySteering`;
   - throttle capped at 0.5 while steering;
   - appliedThrottle 2 /s.

Steering does not depend on vehicle mass or crew. It depends only on the steering type, the throttle state (moving or pivot) and the rates above. The heavier the tank, the longer the slow brake build matters.

**Near-instant controls.** Use a postfix on `ClutchBraking.ExecuteDriverFixedUpdate` 0x1820D9C50 and `TwinTransmission.ExecuteDriverFixedUpdate` 0x1820E0490. Both are large and run on the main thread every FixedUpdate before `ScheduleForceUpdate` copies the job. Do these, scaled by a reaction factor:
- ClutchBraking:
  - set steerBuildup 0xD8 = sign(steer) · min(1, |steerBuildup| + k · dt) with a large k, or simply = steerTarget 0x1C;
  - set the steer-side brake 0x1FC / 0x200 = |steer| as soon as the clutch flag 0x1F9 / 0x1FA is set. Optionally skip waiting for clutch release (InternalState.leftClutch 0x22C / rightClutch 0x230 < 0.01);
  - move appliedThrottle 0xC8 toward throttleInput faster;
  - zero noSteerTime handling or lower hardShiftDelay 0x70 for faster shifts.
- TwinTransmission: brakes 0xF8 / 0xFC, maxEngineThrottle 0xE0, appliedThrottle 0xC8.
- The steering clutch's own 5 /s ramp lives inside the job and is not reachable as data. Setting the brake directly makes it irrelevant.

Both ExecuteDriverFixedUpdate and FixedUpdate are safe Harmony targets. Do not patch `SteeringClutchUpdate`, `UpdatePivot`, `UpdateClutch`, `GetBrakeFraction`, `GetAutoBrakeFraction` or `SetInputs`. They are small leaves, and writing fields from the big postfix is enough.

---

## 8. Hook safety summary

**Safe** (large, main thread):

| Method | VA |
|---|---|
| EngineBehaviour.SetBlueprint | 0x181D97340 |
| EngineBehaviour.Update | 0x181D978A0 |
| CombustionEngine.GetBehaviour | 0x181D9C9F0 |
| CombustionEngine.BuildEngineBlueprint | 0x181D9CCF0 |
| EngineBlueprint getters (MaxTorque, MaxRPM, Mass, Volume, IdleRPM, Inertia) | 0x181DA0580 / 0x181DA0670 / 0x181DA0240 / 0x181DA0370 / 0x181DA0950 / 0x181DA0B20 (medium bodies with pow calls) |
| EngineBlueprint.Save / Load | 0x181DA0CE0 / 0x181DA0CA0 |
| TransmissionBlueprint.Save / Load | |
| FuelTankBlueprint.Save / Load | |
| TransmissionBlock.GetBehaviour | 0x181F29060 |
| TransmissionBehaviour..ctor | 0x181F25080 |
| ClutchBraking..ctor | 0x1820D8DD0 |
| TwinTransmission..ctor | 0x1820DF5B0 |
| ClutchBrakingPowertrain.GetBehaviour | 0x181EAD220 |
| TwinTransmissionPowertrain.GetBehaviour | 0x181EB8060 |
| PowertrainBehaviour.FixedUpdate | 0x1820DE530 |
| ClutchBraking / TwinTransmission ExecuteDriverFixedUpdate | 0x1820D9C50 / 0x1820E0490 |
| ScheduleForceUpdate | 0x1820DC070 / 0x1820E0D00 |
| ClutchBraking UpdateAccel / UpdateShift / UpdateLaunch | 0x1820DA8B0 / 0x1820DB5F0 / 0x1820DB1A0 |
| TwinTransmission ApplySteering | 0x1820E1350 |
| FuelSystem.Pull | 0x1820DD900 |
| FireControlVehicleModule StartFire / Update / ApplyFireDamage | 0x1821095F0 / 0x182109AF0 / 0x182109E90 |
| Editor OnGUI methods | listed in §6 |

**Never patch** (worker-thread job code):
- `ClutchBrakingForceUpdateJob.Execute` 0x1820DC500
- `TwinTransmission+PhysicsUpdateJob.Execute`
- `EngineUpdateJob.Update` 0x181ED4F50
- `TransmissionUpdateJob.Update` 0x181ECF1F0
- `TransmissionUpdateJob.GetIdealGear` 0x181ECF670
- `PowertrainUpdateJob.Execute` 0x181ECFE40 / `ApplyBeltTension` 0x181ED05C0
- `TorqueCurve.Sample` 0x181ED5260
- `Traction.*`
- `PowertrainBehaviour.UpdateClutch` 0x1820DEF60 (called from the job)
- `TrackPhysicsUpdateJob.*`

**Never patch** (tiny leaves or shared stubs):

| Method | VA |
|---|---|
| EngineRules.CalculateMass | 0x181D980A0 (2 instr) |
| EngineRules.CalculateFuelUse | 0x181D981C0 |
| EngineRules.CalculateAutomaticRevLimit | 0x181D980F0 |
| EngineRules.GetExhaustSize | 0x181D982D0 |
| EngineRules.CalculateEngineDisplacement | 0x181D97FF0 |
| EngineRules.CalculateScaleFactor | 0x181D98000 (tail-jump) |
| EngineRules.CalculateEngineHeight | 0x18054D0D0 (shared `ret` stub) |
| EngineRules.GetEfficiency | 0x181D980B0 |
| EngineUpdateJob.SpeedLimiterEasing / IdleSpeedEasing | 0x181ED4F10 / 0x181ED4F30 |
| TransmissionState.GetOutputSpeed / GetOutputTorque / GetInputTorque | 0x181ECF180 / 0x181ECF190 / 0x181ECF1A0 |
| FuelConsumptionRules.GetConsumedFuel | 0x1820E6F60 |
| FireControl.StartFire / ExtinguishUpdate / GetDamage / get_FireExitIntensity | 0x1821085D0 / 0x182108600 / 0x182108660 / 0x182108590 |
| CrewSeat.get_ExtinguishRate | 0x1805ED2E0 (vtable thunk) |
| PowertrainBehaviour.GetBrakeFraction / GetAutoBrakeFraction / SetInputs | 0x1820DF200 / 0x1820DF240 / 0x1820DF2C0 |
| ClutchBraking.SteeringClutchUpdate / UpdatePivot | 0x1820DB070 / 0x1820DA6E0 (leaves; write fields instead) |
| EngineBehaviour leaves | listed in research-health.md (RequestState, SetStateInternal, GetFuelConsumeRate, …) |

EngineRules is also mostly inlined into its callers (the blueprint getters), so patching EngineRules would not change the blueprint numbers anyway.

## Open points (not verified in game)
- Which DamageModifiers `ApplyFireDamage` uses (static at class +0x40), and who sets `FireControl.AutoExtinguishEnabled`.
- The exact `CrewSeat.ExtinguishRate` formula (virtual).
- The full `GetIdealGear` math and torque margin.
- The exact TwinTransmission brake-fallback rate in `ApplySteering`.
- `TwinTransmission+PhysicsUpdateJob.Execute` VA (the name lookup needs the nested-type separator `+`).
