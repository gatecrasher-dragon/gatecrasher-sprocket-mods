# Research: dynamic track slack (slack follows sprocket torque)

Read-only research. Game: Sprocket (IL2CPP, current GameAssembly.dll). VAs are image VAs (base 0x180000000).
Sources: `disasm` bodies and field offsets, interop dumps in `688410147315\scratchpad\api`. Scratch dumps
(b1.txt, b2.txt, b3b.txt, exec.txt, pt.txt, place.txt) stay in `688410147315\scratchpad\slack` and are not in the repo.
Builds on `research-suspension.md` (TrackBehaviour offsets, FixedUpdate order) and `research-link-frame.md`.

Tags: **[code]** = read in the disassembly; **[inferred]** = reasoned from the code, not run in game.

## Verdicts

| # | Question | Answer |
|---|---|---|
| 1 | What decides which spans sag? | **Length, not segment state.** The belt sim is a fixed-slot XPBD chain. Only the links wrapped on the **sprocket and idler** are pinned (kinematic). Everything else, including every lower span and the links under the road wheels, is already a free (dynamic) chain. The belt splits into **two independent free chains**: the return run (sprocket arc → rollers → idler arc) and the lower run (sprocket arc → road wheels → idler arc). How much each chain sags depends only on how many links it has against the distance it spans. The return run sags because `ApplyBeltSag` built extra path length into it. Making the lower spans "Dynamic" at build time would change nothing, because they already are. [code] |
| 2 | `tensionOffsetAngle` / `sprocketPinOffsetAngle` | **This is vanilla's own dynamic-slack mechanism.** `TrackBehaviour.FixedUpdate` passes `powS.currentTensionOffset` to `TrackBeltBehaviour.FixedUpdate`, which stores it in `simJob.sprocketPinOffsetAngle`. In the job, every pinned link anchored to the sprocket is rotated about the sprocket centre by θ, and every pinned link anchored to any other wheel (the idler) by **θ/2**. Rotating a pinned arc winds track in on one side and pays it out on the other: ΔL = R·θ moves from the upstream chain to the downstream one. Vanilla's θ is a **rotation wind-up** (`offset −= ω·dt`, clamped to ±`maxTensionOffset`), not torque. So the slack takes one shape when rolling forward and another in reverse, and the shape is the same whether the tank is pulling or coasting. That matches the user's description of vanilla. `PitchTensionOffset` is the static belt Tension: it shortens the joint rest length. [code] |
| 3 | Per-track drive torque on the main thread | **`powS.beltTensionTorque` = (tightTension − slackTension) · sprocketRadius** (TrackBehaviour+0x190). This is the signed torque the belt carries between the sprocket and the ground. Its sign tells which side is under load, and it already includes engine drive, brakes, engine braking and gravity (coasting downhill). It is smoothed over about 50 ms. It is read from native `powertrainState[0]` at the start of every `TrackBehaviour.FixedUpdate`. [code] |
| 4 | Feasible? | **Yes, with no job patching.** Each step, from main-thread code: (a) override the pin offset angle with a torque-driven θ; (b) add **one "barrier" pin**: the lowest link under the road wheel nearest the sprocket, re-seated each step to that wheel's bottom. The barrier splits the lower chain, so the sprocket-side lower span gets its own length budget. Together these give the user's three pictures (proof in §4). [inferred; needs in-game check] |

---

## 1. How the belt is built and simulated

### 1.1 Segment classification at build (main thread)
`BeltPathGeneration.PlaceSegments` (0x181CF09A0) walks the key-point path and writes one `BeltSegmentSpawnPoint` (stride 0x14: Position 0x0, Rotation 0x8, FloatingAnchorWeight 0xC, WheelAnchorIndex 0x10, FloatingAnchorIndex 0x11, Flags 0x12) per link slot into `TrackBelt.segmentPoints` (+0x1A0):
- The link lies on a wheel (`PathSegment.GetWheelIndex` ≠ −1). It is **Anchored (1)** if that wheel's `BeltWheelInfo.Flags & (Roadwheel 2 | Roller 0x10)`, otherwise **Static (2)**, so the sprocket and idler wraps are Static. The anchor is the wheel index, and `AssignedSegmentCount++`.
- Otherwise it is **Dynamic (4)**, with anchor −1.
- Second pass: on a RoadContact (8) wheel with more than one assigned link, a link whose angle is more than 5° off the wheel bottom is demoted to Dynamic with anchor −1. So **only the bottom link of each road wheel stays Anchored.**

`TrackBelt.InstantiateSegmentController` (0x18209DBE0) converts each spawn point to `SegmentSetupData` (stride 0x14: heightOffset 0x0 = Position.y, forwardOffset 0x4 = Position.x, angle 0x8 = −Rotation·deg2rad, floatingAnchorWeight 0xC, anchorID 0x10, floatingAnchorID 0x11, state 0x12). The flag maps to `SegmentState` as Static→**Static 1**, Anchored→**Anchored 4**, else **Dynamic 2**. `TrackBeltParameters` = {Tension = belt blueprint int, SegmentArc = 2·asin(pitch/(2·R_sprocket)), Pitch, SegmentMass, BeltThickness}. It then calls `ITrackSegmentControllerFactory.Create`. **`TrackRules.TrackFactory.Create` (0x181CFF240) always passes `BeltPinMode.BlockTrimmed` (1).**

### 1.2 TrackBeltBehaviour ctor (0x181CF7ED0)
- `segmentPathPositions` (0x30) and `segmentPathRestPositions` (0x40) = (forwardOffset, heightOffset) in belt space (z, y). `segmentAnchorIndices` (0xB0) = anchorID. `segmentStates` (0xE8, managed) = state. `segmentWheelCollisionNormals` (0x70) = normal of the chord to the next slot.
- `sprocketIndex` (0x25C) = the wheel with `TrackWheel.type == Sprocket (2)`. `breakIndex` (0x260) = a sprocket-anchored slot.
- **BlockTrimmed:** `PinStaticBlocks` (0x181CFB1F0) sets `segmentFlags |= Pin (2)` on every Static slot. Then two `TrimStaticBlocks` (0x181CFB250) passes unpin slots from the ends of each pinned block: `trim − 1` slots from ends whose normal has +y, and `trim` slots from ends whose normal has −y, where `trim = (int)(min radius of Idler/Sprocket wheels / pitch)`. Result: **a pinned arc on the sprocket and one on the idler, each roughly one wheel radius of links shorter at each end than the wrap.** Rollers and road wheels are never pinned. BlockCentre mode (`PinStaticBlockCentres`, which pins only the middle link of each block) is unused in vanilla.
- `simJob` (0x118, `BeltSimulationJob`, size 0xD8): segmentMass, beltThickness, jointCompliance 6e‑8, collision/ground 1e‑8, 20 solver iterations, sprocketIndex. Also **`pitch` (job 0xAC, TB 0x1C4) = pitch − 0.0025 − 0.0025·clamp01((Tension − 1000)/19000)**. The joint rest length is 2.5–5 mm shorter than the built spacing, so every chain is pre-tensioned. That is `PitchTensionOffset`.

### 1.3 BeltSimulationJob.Execute (0x181CF1E80, IL2CPP copy; Burst copy assumed equivalent)
Per step, for each slot i:
- **Not pinned:** integrate velocity with `uniformAcceleration` (gravity plus hull acceleration, from `UpdateSimExternalForces`) and predict the position.
- **Pinned, anchor a ≥ 0:** `pos = wheel[a] + Rot(φ)·(rest[i] − wheel[a])`, where φ = `sprocketPinOffsetAngle` if a == sprocketIndex, else **0.5·sprocketPinOffsetAngle** (constant 0x183FCBA70 = 0.5). Rot is a standard CCW rotation in (z, y).
- **Pinned, anchor −1:** `pos = rest[i]` exactly.
Then 20 iterations of:
- XPBD distance constraints between neighbours, with rest length = `pitch`. A pinned slot has inverse mass 0, and a pair that is both pinned is skipped. **A pinned slot therefore splits the chain: length cannot flow past it.**
- Ground collision on non-pinned slots: normal only, with no tangential friction, so free links slide freely along the ground. Wheel collision: segment-vs-circle against the anchor wheel, or against all wheels if the anchor is −1 or the belt is broken.

**Rest positions are never updated at run time** (`SyncWheelTransforms` 0x181CFAB90 only copies wheel positions and velocities). Pins therefore stay fixed in hull space, which is why only the hull-fixed sprocket and idler are pinned.

The sim slots do not circulate. Visible link motion is `segmentOriginIndex` and `interpolation`, driven by `sprocketDeltaAngle` in `UpdateInterpolation` and `SegmentPositionsToTransforms`. **Slot i stays at the same place on the belt shape for the life of the belt.**

### 1.4 ApplyBeltSag (build time, static)
`IsValidSag(a, b, wheels)` (0x181CEEFA0) returns true for any key-point pair on different wheels, unless both wheels are RoadContact. So sprocket→road wheel spans are eligible too. `ApplyBeltSag` (0x181CEF000) then shapes the sag with `GenerateSag` and the statics `SegMultiplierHeightDeltaCoefficient`, `MaxSagMultiplier`, `MinSagSegmentCount`. I did not trace the size of each span's sag. It is only build-time extra length, so it cannot follow torque. Not the tool for this.

## 2. The vanilla tension offset

`TrackBehaviour.FixedUpdate` (0x181CF63A0):
1. `powS` (0x160, `PowertrainState`, 0x40 bytes) ← native `powertrainState[0]` (0x140). `physS` (0x1D4) ← `physicsState[0]` (0x150).
2. … then `segmentController.FixedUpdate(dt, wheelLocalPositions, sprocketDeltaAngle: powS.sprocketBeltDeltaAngle (0x174), tensionOffsetAngle: powS.currentTensionOffset (0x194))` (0x181CF6C29).
3. Zeroes `powS.sprocketDeltaAngle` and `powS.wheelDeltaAngle`, then writes `powS` back to `powertrainState[0]`.

`TrackBeltBehaviour.FixedUpdate` (0x181CF9770): ExecuteBreak if requested → `UpdateSimExternalForces` → `SyncWheelTransforms` → **`[this+0x1E0] = tensionOffsetAngle`** (simJob.sprocketPinOffsetAngle) → `lastSprocketAngle = sprocketAngle; sprocketAngle += sprocketDeltaAngle` → `fixedDeltaTime` and `timeAccumulator` updated.
`SchedulePhysicsUpdate` (0x181CF98D0) **copies** `simJob` by value when it schedules. A write to 0x1E0 before scheduling takes effect for that step.

`PowertrainUpdateJob.Execute` (0x181EE2EF0; job fields: finalDriveRatio 0, bendingResistance 4, viscousDrag 8, sprocketInertia 0xC, maxBrake 0x10, frictionCoefficient 0x14, initialTension 0x18, sprocketRadius 0x1C, hullForwardVelocityAtTrack 0x20, totalNormalForce 0x24, rollingResistance 0x28, broken 0x2C, sideMultiplier 0x2D, maxTensionOffset 0x30; at TrackBehaviour+0x1A0):
- `currentTensionOffset' = clamp(offset − (1−√brake)·Δ − √brake·5·dt·(slip term), ±maxTensionOffset)`, where Δ = ω·dt is the sprocket's own step angle. **It is a wind-up of sprocket rotation.** While the offset is not yet saturated, belt motion is held back: `sprocketBeltDeltaAngle` gets Δ scaled by `(1 − f⁴)`, with f = |offset|/max. That is the "take up slack before the belt moves" effect.
- `maxTensionOffset` (TB 0x1D0, set in the TrackBehaviour ctor at 0x181CF5283) = **0.5 − 0.4975·clamp01((Tension − 1000)/19000)** rad. Loose tracks wind up 0.5 rad; the tightest wind up 0.0025.
- Because offset ≈ −∫ω, vanilla rotates the pins **against** the sprocket's rotation. The upstream chain (return run for a front sprocket going forward) gains length and the downstream (lower) chain is shortened. That is "tight everywhere except the return run", and it does not depend on whether torque is pulling or braking.

## 3. Torque source (main thread, each fixed step)

`PowertrainState` (in `powS` at TrackBehaviour+0x160; native `powertrainState` at 0x140):

| Off | TB off | Field | Meaning |
|---|---|---|---|
| 0x00 | 0x160 | tightTension | (sum + diff)/2, smoothed |
| 0x04 | 0x164 | slackTension | (sum − diff)/2. `ApplyBeltTension` (0x181EE3670) smooths diff = tight − slack toward `tractionReaction = rollingResistance − beltTractionForce` (τ = 0.05 s), and sum toward `initialTension` (= 2·settings.Tension, TB 0x1B8) |
| 0x0C | 0x16C | beltTractionForce | ground traction force, `tanh(2·slip)·μ·N` |
| 0x10 | 0x170 | sprocketDeltaAngle | ω·dt accumulated (zeroed after the belt update) |
| 0x14 | 0x174 | sprocketBeltDeltaAngle | belt advance passed to the belt |
| 0x1C | 0x17C | sprocketAngularVelocity | ω |
| 0x20 | 0x180 | sprocketAngularAccel | net torque / inertia |
| 0x24 | 0x184 | sprocketAngle | wrapped |
| 0x28 | 0x188 | viscousDragTorque | −c·ω |
| 0x2C | 0x18C | brakeTorque | −sign(ω)·clamp01(brakeFraction)·maxBrake·clamp01(abs(ω·R)) |
| 0x30 | 0x190 | **beltTensionTorque** | **(tight − slack)·sprocketRadius**: the belt's reaction torque on the sprocket |
| 0x34 | 0x194 | currentTensionOffset | vanilla wind-up θ (§2) |
| 0x38 | 0x198 | smoothedSprocketResistance | resistance reflected to the gearbox |
| 0x3C | 0x19C | beltGroundVelocity | |

Sprocket balance: `I·α = input.torque·finalDriveRatio + brakeTorque + viscousDragTorque + beltTensionTorque + bending`.
**Recommended signal: τ_belt = −beltTensionTorque.** It is the torque the sprocket puts into the belt. Its sign says which span is loaded, and it reverses under brakes, engine braking and downhill coasting. It is about 0 when coasting on the flat with no load, and its size scales with the effort.
Normaliser: `τ_ref = μ·N·R` = `powertrainJob.frictionCoefficient` (TB 0x1B4) · `totalNormalForce` (TB 0x1C4, from physS) · `sprocketRadius` (TB 0x1BC).

Other TrackBehaviour fields:
- `output` (0x130, `PropulsionReturn` {angle, angularVelocity, resistiveTorque}) is what the track returns to the transmission. It is not drive torque.
- `PropulsionInput` {angle, angularVelocity, torque, brakeFraction} is passed into the powertrain job by the vehicle and is **not stored** on TrackBehaviour.
- `maxBrake` (0xCC) = settings.MaxBrakeForce.
- `trackVelocity` (0xD4) = ω·R_sprocket.
- `physS` (0x1D4) = {totalNormalForce, hullForwardVelocityAtTrack, rollingResistance, contactState}.
- `sideMultiplier` (0xC8) = ±1 per side.

Each side has its own TrackBehaviour, powertrain state and belt, so neutral steer gives opposite shapes without extra work.

## 4. Recommended mechanism

Two pieces, both written in a **postfix on `TrackBehaviour.FixedUpdate` (0x181CF63A0)**: main thread, a large method, with the belt job complete (vanilla writes the belt's native wheel arrays in the same call).

**A. Torque-driven pin angle.** Write `float` at `belt + 0x1E0` (simJob.sprocketPinOffsetAngle), where `belt = *(IntPtr*)(track + 0x30)`. Check that it is a `TrackBeltBehaviour` and not `NullTrackSegmentController` (or an Instanced/ECS variant), and skip it if `*(bool*)(belt + 0x279)` (broken) is set.
```
x      = clamp(-beltTensionTorque / max(τ_ref, ε), -1, 1)    // shaped, e.g. sign(x)·|x|^0.5, plus a small deadband
θ_tgt  = x · θmax          // θmax = maxTensionOffset (TB 0x1D0), so the player's Tension still scales it; or a config value ≤ ~0.5 rad
θ      = MoveTowards(θ, θ_tgt, rate·dt)   // rate ≈ 2–4 rad/s, per track
```
Pins on the sprocket rotate by θ and on the idler by θ/2. ΔL = R_s·θ goes from the sprocket's upstream chain to its downstream chain, and R_i·θ/2 likewise at the idler. Because the vanilla wind-up runs against ω while this θ runs with the drive torque, the sign comes out consistent without knowing the absolute angle convention. Check it in game anyway (§6).

Do **not** write `powertrainState[0].currentTensionOffset` or `powS.currentTensionOffset`. The powertrain feeds that value back into its own belt-advance gating.

**B. Barrier pin under the sprocket-side end road wheel.** Done once (lazily on the first step, or in a postfix on the TrackBeltBehaviour ctor), using these TrackBeltBehaviour native arrays (buffer pointer at the field, length at +8):
- `w` = the road wheel nearest the sprocket in z. Road wheels are `TrackBehaviour.wheels[i].flags & Roadwheel (0x10)`; Wheel struct `flags` at +0x20 (WheelFlags: Sprocket 1, Idler 2, Roller 8, Roadwheel 0x10). Belt wheel index = physics wheel index.
- `slot` = the index with `segmentAnchorIndices[slot] == w` (0xB0, sbyte) whose rest position is lowest. After `PlaceSegments` that is the bottom link. Save its original anchor and flags.

Every step, if not broken:
- `segmentPathRestPositions[slot]` (0x40, float2 z,y) = `(wheelPositions[w].x, wheelPositions[w].y − wheelRadii[w])`, using native `wheelPositions` 0x80 (synced this step) and `wheelRadii` 0xA0. Belt points sit on the rolling radius.
- `segmentAnchorIndices[slot] = −1`, so the job places it exactly at rest and does not rotate it by θ/2.
- `segmentFlags[slot] |= 2` (0x50, byte).

When broken, restore the original flags and anchor and leave everything alone. `ExecuteBreak` (0x181CFA1E0) rewrites all pins itself (it clears all pins, re-pins block centres, pins the ground-contact links and adds 2.5 mm to the joint length).

Why one barrier gives all three pictures. Sprocket upstream/downstream follow from the belt's circulation, with the top run moving forward when driving forward:
- **Front sprocket, pulling forward (θ > 0):**
  - return run: −R_sθ + R_iθ/2 → taut
  - front lower span (sprocket → barrier, isolated): +R_sθ → **sags**
  - barrier → middle → rear lower → idler arc: −R_iθ/2 → rear lower span taut
- **Front sprocket, pushing or braking (θ < 0):** all of the above reverse. Return run sags, sprocket→first road wheel is taut, idler→last road wheel sags.
- **Rear sprocket, forward:** the barrier sits at the last road wheel.
  - rear lower span (isolated): −R_sθ → **taut**
  - return run: +R_sθ − R_iθ/2 → sags
  - front lower span (shares with the middle section): +R_iθ/2 → **sags**
- **θ ≈ 0:** the built shape, with only the return run sagging.

The middle section stays linked to the idler-side span, so suspension articulation can still borrow length there, as in vanilla. A barrier at **both** ends would freeze the middle length; avoid that.

Optional C: to fully decouple the idler from the fixed 0.5 factor, rotate the idler's pinned rest positions yourself each step (`rest_i = c + Rot(φ)·(rest0_i − c)` about the idler centre, for slots pinned with anchor = idler). Not needed for the user's pictures.

Alternative patch point: a prefix on `TrackBeltBehaviour.FixedUpdate` (0x181CF9770) with `ref float tensionOffsetAngle`. That works regardless of order, but it needs a belt→track map, because the belt has no back reference. Use this if the postfix write turns out to land after scheduling.

## 5. Risks

1. **Order of scheduling (unverified).** `VehicleMovementRegister.FixedUpdate` (0x1820F8EC0) calls each module's `FixedUpdate` and then IPropulsion slot 0xC (assumed to be `ScheduleBodyIndependentPhysicsUpdates`, which reaches `TrackBeltBehaviour.SchedulePhysicsUpdate` and its value copy of simJob). `LateFixedUpdate` completes the jobs. I did not confirm that `TrackBehaviour.FixedUpdate` runs inside the module FixedUpdate. If it runs later, the 0x1E0 write lags by one step, which is harmless. Native array writes are safe either way, since vanilla writes the same arrays there.
2. **Over-tight isolated span.** The barrier span has a fixed link count. If θ is large and the end road wheel drops in travel, the span cannot borrow length: the XPBD chain stretches or the wheel visibly cuts into the belt. Cap θ at ≤ vanilla `maxTensionOffset` and ≤ ~0.5 rad, and rate-limit it. Trimmed pin ends leave about one radius of free links, so arcs rotated beyond ~1 rad would kink.
3. **Sign and side conventions** (`sideMultiplier` 0xC8; CCW rotation in (z, y)) were reasoned, not observed. Calibrate once in game: log `beltTensionTorque`, `sprocketAngularVelocity` and the vanilla `currentTensionOffset` while accelerating forward, then confirm that the front lower span sags with a front sprocket.
4. **Repair path.** `TrackBehaviour.Repair` (0x181CF7E40) clears `broken` and makes one interface call into the belt. I did not check whether that re-pins the Static blocks. Re-derive the barrier after a repair and never assume the saved flags are still valid.
5. **Non-standard belts.** `segmentController` may be `NullTrackSegmentController` or an Instanced/ECS belt (namespaces exist). Check the class before using raw offsets.
6. **Belt visual lag unchanged.** The vanilla wind-up still gates `sprocketBeltDeltaAngle`, so link motion lags at start-up as before. Only the shape is replaced.
7. **Several road wheel arrays** (research-multi-array.md): the barrier choice must use the merged wheel list (belt index = wheel index). Pick by z, not by array.
8. Never Harmony-patch `BeltSimulationJob.*`, `SegmentPositionsToTransforms`, `TrackPhysicsUpdateJob.*`, `BeltCollisions.*`, `PowertrainUpdateJob.*`, or the small statics (`PinStaticBlocks`, `TrimStaticBlocks`, `PinStaticBlockCentres`, `GetPinTrim`, `IsValidSag`).

## 6. In-game test plan
- Front-sprocket tank, forward throttle: front lower span sags, return run and rear lower span go taut. Lift throttle: the shape relaxes to the built one. Brake: the shape mirrors.
- Rear-sprocket tank: the mirror case.
- Neutral steer: the two sides show opposite shapes.
- Downhill with no throttle: should look like braking (θ < 0 for a forward-rolling tank held back by the engine or brakes), and like pulling when the tank runs freely and gravity drives the belt.
- Suspension articulation over bumps at full θ: watch the barrier span for stretching or wheel clipping.

## Key addresses
| Item | VA / offset |
|---|---|
| TrackBehaviour.FixedUpdate | 0x181CF63A0 (belt call 0x181CF6C29) |
| TrackBehaviour ctor (maxTensionOffset) | 0x181CF3710 (write 0x181CF5283) |
| TrackBehaviour.LoadSettings | 0x181CF61E0 |
| TrackBeltBehaviour ctor / FixedUpdate / SchedulePhysicsUpdate | 0x181CF7ED0 / 0x181CF9770 / 0x181CF98D0 |
| UpdateSimExternalForces / SyncWheelTransforms / ExecuteBreak | 0x181CFA550 / 0x181CFAB90 / 0x181CFA1E0 |
| PinStaticBlocks / TrimStaticBlocks / PinStaticBlockCentres / GetPinTrim | 0x181CFB1F0 / 0x181CFB250 / 0x181CFB340 / 0x181CFB170 |
| BeltSimulationJob.Execute | 0x181CF1E80 |
| BeltPathGeneration.PlaceSegments / ApplyBeltSag / IsValidSag / GenerateSag | 0x181CF09A0 / 0x181CEF000 / 0x181CEEFA0 / 0x181CEF870 |
| TrackBelt.ExecuteBeltBuild / InstantiateSegmentController | 0x18209C3C0 / 0x18209DBE0 |
| TrackRules.TrackFactory.Create (belt, BlockTrimmed) | 0x181CFF240 |
| PowertrainUpdateJob.Execute / ApplyBeltTension | 0x181EE2EF0 / 0x181EE3670 |
| VehicleMovementRegister.FixedUpdate / LateFixedUpdate | 0x1820F8EC0 / 0x1820F9850 |

TrackBeltBehaviour fields: segmentCount 0x28, segmentPathPositions 0x30, segmentPathRestPositions 0x40, segmentFlags 0x50, segmentVelocities 0x60, segmentWheelCollisionNormals 0x70, wheelPositions 0x80, wheelVelocities 0x90, wheelRadii 0xA0, segmentAnchorIndices 0xB0, beltRestHeights 0xD0, segmentStates 0xE8 (managed), managedWheelPositions 0xF8, simJob 0x118 (pitch → 0x1C4, sprocketPinOffsetAngle → **0x1E0**, sprocketIndex → 0x1E4), pitchArc 0x240, pitch 0x244, segmentOriginIndex 0x258, sprocketIndex 0x25C, breakIndex 0x260, sprocketAngle 0x26C, breakRequested 0x278, broken 0x279.
BeltSimulationJob: segmentMass 0, beltThickness 4, groundSamples 8, segmentPositions 0x18, segmentRestPositions 0x28, segmentVelocities 0x38, segmentAnchorIndices 0x48, segmentWheelCollisionNormals 0x58, wheelPositions 0x68, wheelVelocities 0x78, wheelRadii 0x88, segmentFlags 0x98, deltaTime 0xA8, pitch 0xAC, uniformAcceleration 0xB0, angularAcceleration 0xB8, jointCompliance 0xBC, collisionCompliance 0xC0, groundCompliance 0xC4, sprocketPinOffsetAngle 0xC8, sprocketIndex 0xCC, solverIterationCount 0xD0.
Enums: SegmentFlags Pin 2, FrontCollidingWithWheel 4, CollidingWithGround 8, Broken 0x10, RearCollidingWithWheel 0x20. SegmentState Static 1, Dynamic 2, Anchored 4. BeltSegmentSpawnFlags Anchored 1, Static 2, Dynamic 4. BeltGenWheelFlags Unpin 1, Roadwheel 2, Sprocket 4, RoadContact 8, Roller 0x10, Idler 0x20. TrackWheelType RoadWheel 0, Idler 1, Sprocket 2, Roller 3.
