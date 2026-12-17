# Sprocket AI — reverse-engineering notes (game build Unity 6000.3.21f1, IL2CPP)

Source: interop signatures (`BepInEx\interop\Sprocket.AI.dll`, `Sprocket.Vehicles.AI.dll`, `Sprocket.Orders.dll`)
plus disassembly of `GameAssembly.dll`. Tools: `tools\disasm`
(`disasm.dll <gameDir> <Type::Method>...`, `FIELDS <type>...`, `XREF <Type::Method>...`, `FLOATVA<hex>`).

## 1. Architecture

```
GameMode.ModeUpdate (Deathmatch / Development / MissionScenarioGameState.Update)
 └─ AIRegister.Update()                      static list of AI; per AI accumulates Time.deltaTime
     ├─ AI.FastTick(0.05)   every 50 ms  (20 Hz)
     └─ AI.SlowTick(1.0)    every 1 s     (TickSpacing 1/30 staggers AIs)

CommanderAI : AI            one per AI vehicle (created in VehicleAIAssemblyStage.Execute -> AddCommanderAI)
 ├─ DriverAI                movement; AITaskStack<DriverAITask>
 ├─ GunLayerAI[]            turret/gun aiming; AITaskStack<GunLayerAITask>
 ├─ GunnerAI[]              trigger; single GunnerAITask
 ├─ CombatStrategy combat   blackboard + current CommanderPlan
 ├─ ViewDirectionController where the commander looks (Idle/Scanning/Targeting/TargetReacquisition)
 └─ target pipeline: DetectionBuffer -> FieldOfVisionDetectionBuffer -> RecognizedTargetBuffer
                     -> LongtermTargetBuffer (memory) -> PrioritizedTargetBuffer (sorted)
```

Settings objects (set at assembly): `DriverAISettings`, `GunnerAISettings`, `GunLayerAISettings`,
`CommanderAISettings` (fireMode, prioritization Closest/ClosestToFront, aimingAboveReloadFraction,
aimingWithinAngleOfTarget, holdPosition). Exposed on `VehicleAIAssemblyStageDefinition`.

## 2. Slow tick (1 Hz) — perception + decision — `CommanderAI.SlowTick`

1. If the vehicle is not operational (IAIControllableVehicle state != 2) → `formation.SetLead(null)`, return.
2. `UpdateFormationTasks()`.
3. Crew skill/effectiveness float (IVehicleCrewController, clamped 0..1) scales view parameters.
4. `ViewDirectionController` state update (Scan / Targeting / Reacquire).
5. Perception: `visibleTargets.Update` → `fieldOfVisionTargets.Update` → `recognizedTargets.Update`
   → `longtermTargetBuffer.Update` → `prioritizedTargets.Update(visible, longterm)`;
   view controller's PrimaryTarget = highest-priority target. Allies: `localAllies`, `allyLongTermInfo`.
6. If any prioritized target → **`CombatUpdate(dt)`**.
   Else if in a formation → `combat.CancelPlan()`.
   Else find the closest *alive* remembered target (LongtermTargetBuffer, last known pos) → Plan = **Scout**,
   `MoveToPosition(lastKnownPos, radius 10, duration ∞, priority 0x80)`.
7. Position bookkeeping: if moved > `combat.PositionRadius` from `combat.Position` → new position,
   `AttacksFromCurrentPosition = 0`, `MaxAttacksFromCurrentPosition = Random.Range(2,5)`, `PositionEnterTime = now`.

## 3. Combat decision — `CommanderAI.CombatUpdate`

* `CollectCombatInfo(combat)` fills the blackboard (counts of visible/nearby hostiles & allies, etc.).
* Decay: `ReceivedPenetrations -= 0.1*dt`, `ReceivedBlocks -= 0.1*dt`, `AllyLosses -= 0.05*dt` (floored at 0).
* If in a formation (member count > 0) → CancelPlan, no individual plan.
* **`GetIdealCombatPlan` is INLINED here** — patching it does nothing. Logic:

| Condition | Plan |
|---|---|
| `Immobile` | HoldPosition |
| Approach **Aggressive** | hostiles nearby → **Flank**, else **CloseDistance** |
| Approach **Defensive** | (allies losing: inactive > active) or outnumbered (hostiles > activeAllies+1) or ReceivedPenetrations > 0 → **FallBack**, else HoldPosition |
| Approach **Balanced** | hostiles nearby → Flank; attacks from this spot > Max (2–4) → CloseDistance; 0 attacks and > 5 s at spot → CloseDistance; else HoldPosition |
| Approach **Passive** | None |

* If plan or target changed → `combat.NewPlan(plan, targetID)` → `CreateDriverEngagementTask(...)` → `driver.AddTask(task)`.

`CreateDriverEngagementTask(plan)`:

| Plan | Driver task |
|---|---|
| HoldPosition | `FaceTargetTask(target, maxDev 25°, DontApplyNextTasks)` |
| CloseDistance | `MoveToPositionTask` to 100 m short of the target, radius 10, duration ∞ |
| Flank | `FlankTargetTask` (offset (10,0,-20) from target, with inner FaceTargetTask 30°) |
| FallBack | `GetFallbackPosition(target, 100 m)` → `MoveToPositionTask` with `ForceReverse = true` |

Enums: CommanderPlan None0 Hold1 FallBack2 Flank4 CloseDistance8 Scout16 · AttackApproachType Passive0
Aggressive1 Defensive2 Balanced3 · AttackEngageMode FireOnTheMove0 StopToFire1 · FireMode FireAtWill0 HoldFire1 ReturnFire2.

## 4. Fast tick (20 Hz) — `CommanderAI.FastTick`

1. If not operational → skip.
2. `GunLayerAI.Step(vehicleVelocity, dt)` for each gun layer (aim).
3. `GunnerAI.Step(dt)` for each gunner; collects `StopRequested`.
4. Stop-to-fire: if any gunner requests a stop AND crew value > 0.5 AND EngagementMode == StopToFire AND
   > 5 s since last stop → `halt |= Firing`. Cleared when no gunner requests a stop.
5. Copies driver steering weights from a global singleton, then `DriverAI.Step(dt, AllowStopAndRotate | (halt ? Halt : 0))`.

## 5. Targeting & gunnery

* `AdvancedTargetComparer.Compare`: score = (+2 if target **OnFire**) then nearer first. That is the
  whole target priority — burning targets deprioritized, otherwise closest. (`PrioritizeByDistanceComparer` = pure distance.)
* `LongtermTargetBuffer` records per-target `AttackAttempt`s (Miss / PenetratingHit / BlockedHit + Front/Side/Rear),
  sets `TargetFeatures.FrontImpenetrable/SideImpenetrable/RearImpenetrable` after repeated blocked hits
  (`ImpenetrableIneffectiveShotThreshold`). Fed by `GunnerAI.UpdatePreviousShotStates` → `HitEntity/MissedEntity`.
* `FindAndAimAtTargetGunLayerTask.Update`: picks target, simulates range/velocity estimation error
  (seeded `Random`, error shrinks with `CountAttacks` → crew "walks in" shots), lead via `Ballistics.CalculateInterceptPoint`.
* `FireWhenAimedGunnerAITask.Update`: fires when aim deviation < MaxFireAngleDeviation, random reaction delay,
  `ExecuteHitscan` rejects shots obstructed by terrain / ally / other enemy; may set `RequestVehicleStop`.

## 5b. Firing accuracy — full error model (decoded 2026-12-13)

Pipeline per fast tick: `GunLayerAI.Step` builds `GunLayerTaskInfo` {PivotPosition, PivotVelocity, AimDeviation,
RangeError = `GunLayerAI.maxRangeError`, VelocityError = `maxVelocityError`, LeadSpeed} — raw settings, **no crew-skill scaling**.
`GunLayerAISettings` ctor defaults: maxRangeError 0.1, maxVelocityError 0.1, fireAtAnyPoint true (asset may override).

`FindAndAimAtTargetGunLayerTask.Update` (gun-layer task pushed by `CommanderAI.Attack`, AccuracyModifier = order.accuracyModifier, default 1.0):
1. Target = PrioritizedTargetBuffer[0]. New target → `timeSinceTargetAquire = 0`; for 1 s (`TargetAquireTime`) only accumulates time, no aim/fire.
2. `hits` = all hits (Penetrating|Blocked) in the target's 32-entry attack ring buffer.
   `attempts = CountAttacks(Miss|Hit, timespan = timeSinceTargetAquire)` = attempts logged within the last `timespan` seconds.
3. `z = ZeroingErrors[min(attempts, 5)]`, `ZeroingErrors = {1, 0.5, 0.3, 0.2, 0.1, 0.025}` (static array, Vehicles.AI metadata).
4. `Random.InitState(hash(targetID) + hits)` — **global UnityEngine.Random reseeded every tick**.
5. `rangeErr = Lerp(-z, z, rand) * RangeError * AccuracyModifier`; `velErr = Lerp(-z, z, rand) * VelocityError * AccuracyModifier`.
6. Aim point = target VisibleCentroid extrapolated by its velocity + `Random.insideUnitSphere * 0.25` (MaxAimOffset), then moved
   along the line of sight to `distance * (1 + rangeErr)`; relative velocity scaled by `(1 + velErr)`.
7. `Ballistics.CalculateInterceptPoint(pivot, point, relVel, LeadSpeed, 3 iterations)` → AimDirection, flags AimAtDirection|FireWhenAimed.
   (Following call is only `Debug.DrawLine`.)

`FireWhenAimedGunnerAITask.Update` (trigger):
* deviation = max |AimDeviation| over aiming mechanisms that have a target (degrees).
* Fire gate: deviation < `MaxFireAngleDeviation` = **0.6°** AND `ExecuteHitscan(FirePosition → target centroid)` == Valid
  (LOS only, not the barrel line), then a random reaction delay `Random.Range(0.1, 0.5)` s, re-checked each tick.
* Stop request (StopToFire): deviation < 20° and ReloadFraction < 0.5.

### Defects that make the AI miss
* **Zeroing never progresses (likely bug).** `timeSinceTargetAquire` stops increasing once ≥ 1 s (only the "< 1 s" branch adds dt),
  so `CountAttacks` only counts shots resolved in the last ~1 s. With multi-second reloads attempts is ~always 0 → `z` stays 1.0;
  the intended walk-in (1 → 0.5 → … → 0.025) almost never happens.
* **Misses repeat the same error.** The seed only changes when the hit count changes; after a miss the next shot draws the same
  random numbers → same fractional range/lead error, same 0.25 m offset. A first-shot miss tends to repeat until the target or range changes.
* **0.6° fire gate** is loose: at 1000 m it allows ~10 m of barrel error; a 2.5 m tall hull at 500 m subtends ~0.29°.
* Global RNG reseed each tick is a side effect on everything else using `UnityEngine.Random`.

## 6. Pathfinding — `DriverAI`

* **Unity NavMesh**: `TryComputePath(start, dest)` = `NavMesh.CalculatePath(start, dest, AllAreas, path)`;
  success → `pathCorners = path.corners`, `nextCornerIndex = 1`; failure → empty path, index -1.
  `SetDestination` raycasts (ground snap) then `TryComputePath`. Recompute when `pathRecomputeRequired`
  or the vehicle strays > `MaxDistanceFromComputedPath`.
* Each vehicle carries a `NavMeshObstacle` (for others' paths).
* **Local avoidance**: `CollisionAvoidance` every `AvoidanceTickInterval` ticks, using
  `AvoidanceEntityRegister.Spherecast/Raycast` (custom AABB casts against registered vehicles, not physics),
  steering weights EmptySpace / Heuristic / MinSteer / Preference.
* Steering: `StandardMovementState` vs `StopAndRotateMovementState` (pivot turn when angle > stopAndRotateEnter),
  throttle/steer curves from `DriverAISettings`; reverse allowed under maxReverseDistance / reverseAngle.
* **Task stack** (`DriverAI.Step`): `ClearEndedTasks`, then for each task in priority order call virtual
  `Update(ref DriverInfo, ref DriverInstructions, dt)`:
  `Running(0)` → stop, use these instructions; `PassThrough(1)` → continue to next task;
  `Finished(2)` → mark finished, continue. Instructions = flags (Halt, ForceReverse, StopAndRotate,
  FaceDirection, MoveToDestination, PreferReverse) + Destination + FaceDirection; MoveToDestination → `SetDestination`.

Gun layer stack works the same way (`GunLayerAITask.Update` → `GunLayerInstructions`).

## 7. Orders (player / mission → AI)

`CommanderAI.Order(Order)` (via `IOrderReceiver`, no direct callers) dispatches to
`MoveToPosition`, `MoveToLine`, `Attack(AttackOrderInfo{targetFilter, type, mode, accuracyModifier})`,
`AimAtPosition`, `JoinFormation`, `Halt`. `Attack` sets combat.AttackApproachType/EngagementMode and pushes a gun-layer task.

## 8. Hook points for an overhaul

| Goal | Hook | Notes |
|---|---|---|
| Per-vehicle brain loop | Postfix `CommanderAI.SlowTick` / `FastTick` | Instance has every sub-AI. Keep a `Dictionary<IntPtr, MyBrain>` keyed by `Pointer`. |
| Replace plan selection | Prefix `CommanderAI.CombatUpdate` (return false) | GetIdealCombatPlan is inlined; re-implement CombatUpdate (call `CollectCombatInfo`, `combat.NewPlan`, `driver.AddTask`). |
| Different manoeuvre per plan | Prefix `CommanderAI.CreateDriverEngagementTask` | Real call; return own task via `__result`. |
| New behaviours (hull-down, peek, retreat-to-cover, angle armour) | Custom `DriverAITask` subclass via `ClassInjector.RegisterTypeInIl2Cpp`, override `Update`; push with `driver.AddTask` | Cleanest extension: plugs into the existing stack/priority/cancellation. |
| Target priority (threat, penetrability, aiming at us) | Replace `PrioritizedTargetBuffer.prioritizationMethod` with own `IComparer<ShortTargetInfo>` | Or prefix `AdvancedTargetComparer.Compare`. Data: `LongtermTargetBuffer.TryGet` (features, attacks). |
| Aim at weak spots / accuracy | Prefix/postfix `FindAndAimAtTargetGunLayerTask.Update` | Edit `GunLayerInstructions.AimDirection`. |
| Fire discipline | `FireWhenAimedGunnerAITask.Update` | |
| React to being hit | Postfix `CommanderAI.OnRecievedHit`, `OnMobilityChanged`, `OnFunctionalityLost` | Event handlers, good trigger points. |
| Hearing | `AINoiseRegister.Register(pos, dB)` / `GetNoiseSourceInRadius` | Already used by ViewDirectionController scan weights. |
| Pathing cost / cover | `DriverAI.TryComputePath` / `SetDestination` | Pick destinations from own cover analysis; NavMesh does the routing. |
| Tunables | `VehicleAIAssemblyStage` ctor / `*Settings` objects, `CommanderAI.SetSettings` | |

Caveats: check each target for inlining before patching (CombatUpdate/SlowTick/FastTick are real calls;
GetIdealCombatPlan is not). Struct `ref` params (`ShortTargetInfo&`, `DriverInstructions&`) arrive as pointers in Harmony.

## 9. Implementation (AIOverhaul 0.1.0)

Source: this folder (Plugin.cs settings, AiLog.cs, AmmoBridge.cs reflection → AmmoOverhaul.AiAmmoApi, Raw.cs struct reads, Brain.cs per-commander state, Patches.cs).
- Zeroing fix: FindAndAimAtTargetGunLayerTask.Update postfix keeps timeSinceTargetAquire running after 1 s so CountAttacks covers every shot since acquisition; Random.state saved/restored around the call.
- Fire gate: FastTick prefix sets FireWhenAimedGunnerAITask.MaxFireAngleDeviation = clamp(atan(halfSize/dist), min, 0.6°).
- Shot attribution: OnGunnerFired → projectile id → loaded label; UpdatePreviousShotStates prefix/postfix diffs fireBuffer and pairs the HitEntity/MissedEntity calls made inside it with resolved projectiles. Own side classification (|b|≤45 front, ≥135 rear).
- Ammo switching: after N blocked hits per (target, side, label) → highest-rank type not yet failed on that side; per-target preference re-applied on target change via AiAmmoApi.SetPreferredType (AmmoOverhaul ≥ 0.3.1).
- Plan steering: CollectCombatInfo postfix edits CombatStrategy inputs (approach/hostile/ally counts/Immobile) so the inlined vanilla logic picks the wanted plan; CombatUpdate postfix restores them. Priority: Immobile > retreat (ReceivedPenetrations ≥ 1.5, recover < 0.5) > escalation (front→Flank, →CloseDistance, →FallBack, min 15 s apart) > target ≥15 t heavier → Flank > vanilla.
- Targeting: PrioritizedTargetBuffer.Update postfix (commander's own buffer only) re-sorts ShortTargetInfo elements by distance × modifiers (rear 0.6, side 0.75, penetrated 0.8, current 0.8, OnFire ×3, futile ×4).
- Verified: loads with 15 patches, 0 failed, API found. NOT yet verified in battle: rigidbody mass units, side bearings, plan effects.
