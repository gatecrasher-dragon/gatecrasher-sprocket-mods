# Research: vanilla track suspension, bogies, and the leaf spring bug

Read-only research. Game: Sprocket, Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788.
Sources: part JSONs in `Sprocket_Data\StreamingAssets\Parts`, interop API dump (`566820161869\scratchpad\api\*.txt`, partly stale, see below), field offsets and method bodies from the `disasm` tool run against the current `GameAssembly.dll`. VAs are image VAs (base 0x180000000).
Scratch dumps for this note (job.txt, solve.txt, tbctor.txt, arm.txt, loads.txt, ta.txt, fields.txt, cf.txt, tbf.txt) were kept locally and are not in the repo.

**The game has been updated since `ModuleOverhaul\design\research-wheels-tracks.md` was written.** Every VA in that note has moved, and `TrackBehaviour` gained a field: `fixedPatches` (0x120) was added, so `physicsJob` moved from 0x1D8 to **0x1E8**. Use the addresses in this note. The interop text dump in `566820161869\scratchpad\api` predates the change too (it has no `fixedPatches`).

## Verdicts

| # | Question | Verdict |
|---|---|---|
| 1 | Physics constraint or custom solver? | **Custom solver, no Unity joints, no ArticulationBody.** It runs in the worker job `TrackPhysicsUpdateJob`. The important finding: **the hull is not held up by the arms.** Support is a uniform "elastic foundation" over the belt's ground-sample patches. Its stiffness is the **sum** of every spring constant on that track side, spread evenly over the patches, and it uses **one** arm length, one preload and one max travel for the whole side. Arm angles, bogie angles and wheel positions are cosmetic followers computed from the same ground samples. They never feed back into the hull force. |
| 2 | Bogies | `Bogie` = {localPosition, angle, springIndex, frontWheelIndex, rearWheelIndex, frontWheelOffset, rearWheelOffset, offsetScale}. **Exactly two wheels.** The bogie pivot sits at the arm end (`spring.GetPosition(angle)`). It rocks kinematically toward `-atan2(hFront - hRear, zFront - zRear)` at up to 5 rad/s, with no angle limit. It shares its arm's spring, and **no load is split between its wheels**, because there is no per-wheel load anywhere. In vanilla, **only the leaf spring part uses the `bogie` component.** HVSS and VVSS are modelled as two independent swing arms, each carrying one axle of side-by-side wheels. |
| 3 | Why the leaf spring ("Carro Armato LSS") rides unsprung and has no arc | Two independent bugs. **(a) Stiffness:** `LeafSpringUtils.CalculateSpringConstant` gives about 7.6e6 N/m per spring at scale 1, against 1.9e5 for an HVSS volute and 1.1e5 for VVSS. The solver also divides by the arm length squared, and the leaf arm is the shortest (0.291 m against 0.561 and 0.400). Together that makes the effective vertical rate **about 130 to 150 times HVSS/VVSS**: about 0.1 mm of static sag, which is effectively rigid. **(b) Arc:** the arm's ground probe sits at the bogie pivot, with `radius = wheel radius + belt thickness`. But the bogie axles hang 0.0906 m (times scale) below the pivot, so the arm's target is always below its rest stop. Down-travel is 0, so the arm stays pinned at rest until the ground rises more than about 9 cm above the contact line. With the rigid hull from (a), that almost never happens. |
| 4 | Building N-wheel bogies on a swinging arm | **2 wheels: feasible with part JSON alone**, using a volute or torsion spring (not leaf) and axles placed at the bogie pivot height (no pivot drop). **N > 2: feasible with JSON plus a small runtime fixup.** The vanilla `Bogie` cannot hold more than 2 wheels, so the outer pair is a vanilla bogie and the middle wheels are positioned by us in a `TrackBehaviour.FixedUpdate` prefix (main thread). Load physics stays vanilla (the sum of k), because vanilla has no per-wheel load to imitate anyway. A full custom load solver would mean replacing a job: not recommended. |
| 5 | Belt | **Follows bogie wheels correctly.** Each fixed step `TrackBehaviour.FixedUpdate` passes every wheel's solved `localPosition`, bogie wheels included, to the belt sim. Belt radii and the belt rest-height profile (which drives the support force) are fixed at build. Middle wheels that we position ourselves are followed too, as long as we write them before that call. |

---

## 1. The solver: what actually holds the hull up

### Pipeline per fixed step (TrackPhysicsUpdateJob.Execute, VA 0x181EE9460)
1. `GetSpringLimits(t.springs)` (0x181EEC360) sums `springConstant` (+0x20) and `damping` (+0x1C) over **all** springs of the side, giving `maxSpringStiffness` and `maxSpringDamping`.
2. `GetActivePatchCount(beltSamplePoints, patchBeltRestHeights, preload)` (0x181EEC430). The IL2CPP body just returns the sample count. Whether the Burst build counts only touching patches is unverified.
3. `SolveConstraints` (0x181EEAF60), once per side. For each ground patch `i` (the `beltSamplePoints` slice, `TrackUpdateInfo`+0xA8):
   - `h = terrainSample[i].contactHeight + ComputeSolveOffset(point)` (the offset corrects for hull motion inside the step, using job fields `up`/`totalPositionDelta`/`totalRotationDelta` at 0x250..0x274).
   - `fixed = t.fixedPatches[i]` (+0xC8). It is true for patches within one radius of the sprocket or idler (built in the TrackBehaviour ctor at 0x181CF5480..0x181CF5513: `wheel.flags & 3` and `|castOrigin.z - wheel.z| <= radius`).
   - `d = h - patchBeltRestHeights[i]` (+0xB8), plus `t.suspensionPreload` (+0x44) if not fixed.
   - `kPatch = maxSpringStiffness / activePatchCount`, `cPatch = maxSpringDamping / activePatchCount`.
   - spring force: `F = kPatch * asin(clamp(d / t.suspensionArmLength, -1, 1)) / t.suspensionArmLength`, clamped to ≥ 0 and ≤ `maxSuspensionForce`. Fixed patches get 0.
   - damping `-cPatch * v` when `d > 0` and not fixed.
   - **bump stop:** if `d > t.suspensionMaxDisplacement` (+0x48; 0 for fixed patches), an extra position-correcting impulse makes the contact rigid.
   - forces and torques accumulate at the patch point (x = `t.outerXOffset` +0x50) on the hull `RigidbodyStruct`.

   Excerpt (0x181EEB721..0x181EEB7E6):
   ```
   test r12b,r12b                 ; fixedPatches[i]
   je   ...B730
   subss xmm15,[rax+r14*4]        ; fixed: d = h - restHeight
   ...B730: movaps xmm15,xmm9 ; addss xmm15,[rdi+44h]   ; d = h - rest + suspensionPreload
   movaps xmm6,xmm15 ; divss xmm6,[rdi+4Ch]             ; d / suspensionArmLength, clamp ±1
   call 18053F5B0                 ; Math.Asin
   mulss xmm1,[rsp+38h]           ; * (sum k / patchCount)
   divss xmm1,[rdi+4Ch]           ; / suspensionArmLength
   ```
   Small-angle approximation: the side's vertical rate is about `Σk / L²`, where L is the side's single `suspensionArmLength`.
4. Then, for visuals only: `UpdateSprings` (0x181EEC220) → `UpdateBogies` (0x181EEC780) → `UpdateWheels` (0x181EEC4B0), for both sides.

### The three track-wide values (set once in the TrackBehaviour ctor, never rewritten)
The TrackBehaviour ctor (0x181CF3710) loops over every `SuspensionArmBehaviour` and stores into `physicsJob` (TrackBehaviour+0x1E8):

| physicsJob field | TrackBehaviour off | Value |
|---|---|---|
| suspensionPreload (+0x44) | 0x22C | max over arms of `preloadOffset` |
| suspensionMaxDisplacement (+0x48) | 0x230 | max over arms of `armLength * sin(max(|maxAngle-restAngle|, |restAngle-minAngle|))` |
| suspensionArmLength (+0x4C) | 0x234 | max over arms of `armLength` |

`TrackBehaviour.FixedUpdate` (0x181CF63A0) rewrites other physicsJob fields every step (broken, sprocket speeds, traction 0x228) but **not** 0x22C..0x234. So these are safe to override after construction. Mixing suspension types on one side couples them: the longest arm sets L for everyone.

### Per-spring update (visual): `TrackPhysicsUpdateJob.Update` (0x181EED110)
Geometry: `GetPosition(θ)` (0x181EED8A0) = `origin + armLength·(sin θ, −cos θ)` in belt space (z, y). θ is measured from straight down. (Confirmed by the libm targets: wrapper 0x180616900 → 0x180544120 = `Math.Sin`, wrapper 0x180616C80 → 0x1805409F0 = `Math.Cos`, 0x1805D54F0 → 0x18053F0B0 = `Math.Acos`.)
1. Sample the ground at the arm end's z (`GetInterpolatedBlendedHitDistance`). On no hit: θ → `restAngle`.
2. `cosθt = clamp((origin.y − (groundH + solveOffset + spring.radius)) / armLength, −1, 1)`, `θt = sign(restAngle) · acos(cosθt)`. Note that **`restAngle == 0` gives sign 0, which freezes the arm.**
3. Clamp θt to [minAngle, maxAngle]. Then `θ = MoveTowards(θ, θt, 5·dt)`, where 5 rad/s is the constant at 0x183FCC5B0.
Nothing here uses `springConstant` or `damping`. **Per-spring stiffness only matters through the sum in step 1.**

### Wheels: `UpdateWheels` (0x181EEC4B0)
A wheel with `springIndex ≠ −1 && bogieIndex == −1` gets `localPosition.zy = GetPosition(state.angle)`. Wheels with a bogie are skipped here (UpdateBogies places them). Wheels with neither keep their build position for ever. Spin advances for **every** wheel when not broken: `angle += sprocketRadius/radius · Δ`.

### Where the per-arm numbers come from: `SuspensionArm.EnableSuspensionPhysics` (0x1820698F0)
Called from `Suspension.EnableTrackPhysics` (0x182068600) with `weightPerArm = supportedWeight / arms.Length`. It fills `SuspensionArmBehaviour` {transform 0x0, origin 0x8, ID 0x10, stiffness 0x14, damping 0x18, armLength 0x1C, restAngle 0x20, minAngle 0x24, maxAngle 0x28, preloadOffset 0x2C, armAngleOffset 0x30}:
- `SpringResults r = spring.SpringResults` (virtual). That is {SpringConstant, MaxUpTravelAngle, MaxDownTravelAngle} from the spring component's Build.
- `stiffness = r.SpringConstant`. `damping = SuspensionBlueprint.Damper` (+0x38). `armLength = SuspensionArm.ArmLength` (+0x140).
- `preloadAngle = min(weightPerArm · armLength / r.SpringConstant, r.MaxUpTravelAngle)`. `preloadOffset = trig(preloadAngle) · armLength` (0x180544A00, probably sinf, the same helper as `SuspensionBlueprint.GetTravelHeight`).
- `target = lockArmAngle ? −armPreBendAngle : blueprint.TargetAngle` (degrees → rad).
- `restAngle = clamp(target − preloadAngle, −80°, +80°) + 90°` (constants ±1.3962634 and 1.5707964).
- forward-facing: `minAngle = rest + MaxDown`, `maxAngle = rest + MaxUp`. Rear-facing: everything is negated (`min = −(rest+MaxUp)`, `max = −rest−MaxDown`, `rest = −rest`).
- `armAngleOffset = ±armPreBendAngle` (rad, sign by facing).
- `origin` = the arm transform position in track space.
- `ArmLength` (SuspensionArm.Build 0x182069200): `lockArmScale ? scale·armModelLength : blueprint.ArmLength·0.001`. `armModelLength` is `modelArmLength`·0.001 from the JSON (factory Load 0x18208B000).

Spring components (all vanilla `MaxDownTravelAngle = 0`, so no droop below rest):

| Component (JSON type) | Build VA | SpringConstant | MaxUpTravelAngle |
|---|---|---|---|
| voluteSpring | 0x18208D180 | `8e10·(1−0.63a+0.052a⁵)·w·t³/3 / (8n·(D−t)³)`, a = t/w (a linear rate, N/m) | fixed 0.2618 rad (15°) |
| leafSpring | 0x182066860 | `(minLengthLeafCount·0.25 + maxLengthLeafCount)·1.6e12·w·t³ / (3·L³)`, L = maxLeafLength (linear, N/m) | `maxUpTravelAngle` (deg→rad in Load 0x18207BDE0) |
| torsionBar | 0x18206A8D0 | `8e10·J / length` (true torsional, N·m/rad) | `5.8e8·J/r·length/(8e10·J)` |
| coilSpring (Christie) | not traced | not traced | not traced |

All dimensions are mm·0.001·assemblyScale. The solver treats every SpringConstant as torsional (N·m/rad). Volute and leaf give linear rates, which is a vanilla unit mismatch, but it is consistent between them.

---

## 2. Bogies

### Data
`Sprocket.ContinuousTracks.Bogie` (NativeArray struct, size 0x34):

| Off | Field |
|---|---|
| 0x00 | localPosition float3 (track space; y,z = pivot) |
| 0x0C | angle (rad, about track X) |
| 0x10 | springIndex i16 |
| 0x12 | frontWheelIndex i16 |
| 0x14 | rearWheelIndex i16 |
| 0x18 | frontWheelOffset float3 (bogie-local) |
| 0x24 | rearWheelOffset float3 |
| 0x30 | offsetScale |

TrackBehaviour: `bogieTransforms` 0x90, `bogiesManaged` 0x98, `bogieLastAngles` 0xA0, `bogieAngles` 0xA8, `bogieLastLocalPositions` 0xB0, `bogieLocalPositions` 0xB8, native `bogies` 0x110. `Wheel.bogieIndex` is at +0xE.

### Build (TrackBehaviour ctor 0x181CF3710)
- Arms first: each `SuspensionArmBehaviour` becomes a `SuspensionSpring` {origin, armLength, restAngle, radius = 0, min, max, damping, springConstant = stiffness, armAngleOffset}, and the map arm.ID → springIndex is recorded.
- Bogies from `SuspensionBehaviour.bogieBehaviours`. These come from `AxleBogie.TryGetBogie` (0x182062DE0): {transform, ParentID = AxleBogie+0x118, ID, FrontAxleID = axles[0].ID, RearAxleID = axles[1].ID, mass, axleLocalPositions for every axle}. For each one:
  - `springIndex = armMap[ParentID]`. A missing key branches to the throw path at 0x181CF5793.
  - `frontWheelIndex/rearWheelIndex = wheelMap[Front/RearAxleID]`. These default to −1 if missing, and **UpdateBogies does not check for −1**, so never let that happen.
  - `localPosition` = bogie transform in track space. `frontWheelOffset/rearWheelOffset = bogieTransform.InverseTransformPoint(wheel.position)`. `offsetScale = bogieTransform.localScale.z`. `angle = 0`.
- Wheels (`TrackWheel` {transform, ID, ParentID, radius, type}, from `TrackAssembly.BuildWheelBuffers` 0x18206D930): `springIndex = armMap[ParentID]` and `bogieIndex = bogieMap[ParentID]`, each −1 if absent. **Spring radius:** if the wheel's parent is an arm, `springs[s].radius = wheel.radius + beltThickness`. If the parent is a bogie, the same is written to `springs[bogie.springIndex].radius` (0x181CF49C2..0x181CF4A31). **The pivot-to-axle drop is not included.**
- `AxleBogie.minAngle/maxAngle` (0xDC/0xE0, the JSON ±20) are not read by Initiate, Build, TryGetBogie or EnablePhysics, and the `Bogie` struct has no limit. **Bogie rock is unclamped.**

### Run time: `UpdateBogies` (0x181EEC780)
For each bogie with springIndex ≠ −1:
1. `pivot.zy = spring.GetPosition(springStates[s].angle)`, so the pivot is the arm end.
2. Sample the ground at `pivot.z + frontOffset.z` and at `pivot.z + rearOffset.z`.
3. Only if both samples hit, and at least one wheel bottom (`pivot.y + offsetScale·offset.y − radius − beltThickness`) is below its ground height: `target = −atan2(hFront − hRear, frontOffset.z − rearOffset.z)` (0x181CFF390 → `Math.Atan2`). Otherwise `target = 0`.
4. `angle = MoveTowards(angle, target, 5·dt)`, then quaternion about X.
5. `wheel[front].localPosition = (offset.x·scale + bogie.x, pivot + scale·rotate(q, frontOffset).yz)`, and the same for the rear wheel. The bogie localPosition and angle are written back.

So a bogie is a kinematic rocker. It does not share load (no load exists per wheel), it takes no force, and its arm's spring is treated like a single wheel of radius `wheelRadius + belt` sitting at the pivot.

### Part JSON → runtime mapping
| JSON component | Runtime class | Becomes |
|---|---|---|
| wheelMount (`axleFileIDs`) | WheelMount | the list of axles → TrackWheels (BuildWheelBuffers) |
| suspension (`armFileIDs`) | Suspension | arms → SuspensionBehaviour(armBehaviours, bogieBehaviours) |
| suspensionArm (`springFileID`, `axleFileID`, `modelArmLength`, `armPreBendAngle`, lock flags) | SuspensionArm | one `SuspensionSpring` and one `SuspensionState`. `axleFileID` may name an axle or a bogie (`ISuspensionArmMountable`) |
| voluteSpring / leafSpring / torsionBar / coilSpring | VoluteSuspensionSpring / LeafSpringSuspension / TorsionBar / ChristieCoilSpring | `SpringResults` → stiffness, travel |
| bogie (`frontAxleFileID`, `rearAxleFileID`, `minAngle`, `maxAngle`, `mass`) | AxleBogie (factory Load 0x18208C9A0 fills `axles[0]`, `axles[1]`) | one `Bogie`. Exactly 2 axles |
| axle / axleRod / wheelArray | Axle / AxleRod / WheelArray | one `Wheel` per axle (all wheels on an axle share one Wheel; `layoutMode` only changes visuals) |

Vanilla users of `bogie`: **only `leafSpringSuspensionPart.json`**. HVSS (`hvssPart.json`) and VVSS (`vvssPart.json`) have two `suspensionArm`s, each with its own `voluteSpring` and its own `axle` directly. The "bogie" look is just two arms. Christie and torsion bar: one arm, one axle. `churchillWheelMount.json` and `shermanIdlerArmWheelMount.json` are model-only (`wheelMountModel`), with no suspension.

---

## 3. The leaf spring ("Carro Armato LSS", `leafSpringSuspensionPart.json`)

Structure: wheelMount (4 axles) → suspension (rearArm, frontArm) → each arm `lockArmAngle`, `lockArmScale`, `modelArmLength` 291, `armPreBendAngle` 17.27, `springFileID` → a `leafSpring` (`maxUpTravelAngle` 15, `leafWidth` 130, `maxLeafLength` 380, `leafThickness` 10, `maxLengthLeafCount` 4, `minLengthLeafCount` 8). Each `axleFileID` → a `bogie` (pivot at y −0.0864, z ±0.393). Its two axles are at bogie-local y **−0.0906**, z ±0.198.

Checks that rule things out:
- min ≠ max: rest = 72.7° from vertical, min = rest, max = rest + 15°. The same pattern as volute.
- Arm length is not zero: 0.291·scale.
- `maxUpTravelAngle` is converted to radians in Load (0x18207BDE0), so 0.2618, the same as volute.
- The bogie has a spring (ParentID = arm ID) and valid wheel indices.
- restAngle ≠ 0, so the `sign(restAngle)` freeze does not apply.

### Cause A: the spring constant is 40 times too stiff, and on top of that the arm is short (physics: "rides unsprung")
At assembly scale 1 (all values scale the same way, so the ratios hold at any scale):

| Part | k per spring (N/m, from Build) | arm L (m) | k/L² (N/m per spring) |
|---|---|---|---|
| HVSS volute (t 34.6, w 272, D 346, n 6) | 1.9e5 | 0.561 | 6.1e5 |
| VVSS volute (t 20, w 157, D 200, n 6) | 1.1e5 | 0.400 | 6.9e5 |
| Leaf (w 130, L 380, t 10, counts 4/8) | **7.6e6** | 0.291 | **9.0e7** |

The leaf formula is the textbook semi-elliptic rate `8·E·n·w·t³/(3·L³)` (E = 2e11, n = 4 + 0.25·8 = 6). It is physically plausible as a linear rate, but the solver treats it as N·m/rad and divides by the short L². The side's vertical rate is about Σk/L². A 10 t tank with two LSS units per side therefore sags about 0.1 mm statically, against about 1 cm for HVSS. In practice it is rigid.

### Cause B: the arm probe ignores the pivot drop (visual: "no travel arc")
`springs[s].radius = wheelRadius + beltThickness`, but the probe point is the bogie pivot, 0.0906·scale above the axles. At rest the arm target lies 9 cm below the actual pivot, so θt is clamped to `minAngle = rest` (down-travel 0): the arm sits on its stop. It only leaves the stop when the local ground rises more than about 9 cm above the rest contact line. With the rigid hull from cause A, the hull rides up over bumps instead. The bogies still rock (UpdateBogies works), which is why the part looks like it has bogies but no arm travel.

### Fixes (mod side, no game-file edits)
- A: postfix `LeafSpringSuspension.Build` (0x182066860, main thread, about 500 bytes) and scale `results.SpringConstant` (LeafSpringSuspension+0xF4). Or, after build, rewrite `springConstant` in the native `springs` array (TrackBehaviour+0xF0, +0x20 per element). Target: Σk/L² close to HVSS, which is about a 1/150 factor. Postfixing Build also changes designer readouts (preload, SpringResults), which is probably wanted.
- B: after the TrackBehaviour is built, for each bogie: `springs[b.springIndex].radius += −min(frontOffset.y, rearOffset.y)·offsetScale` (the pivot drop). Or design new parts with axles at the pivot height.

---

## 4. Building new suspension: N wheels on a bogie at the end of a swinging arm

Ground truth to design against: in vanilla, **no suspension has per-wheel load**. The hull sees Σk, one L, one preload, one max travel per side. Arms and bogies only decide where the wheels are drawn and where the belt wraps. So "real" multi-wheel bogie behaviour means correct **kinematics** (arm swing plus rigid rocking beam). The load model stays vanilla unless we replace the job, which is not recommended.

### Option 1: pure part JSON (2 wheels per bogie). Feasible.
Copy the leaf spring structure: suspension → suspensionArm (`axleFileID` → bogie) → bogie (front and rear axles). Changes:
- Use `voluteSpring` or `torsionBar` (sane k), or a `leafSpring` with much thinner or longer leaves. Check Σk/L² against HVSS.
- Put the bogie axles at **bogie-local y = 0** (pivot at axle height). Then `spring.radius = wheelRadius + belt` is correct and the arm swings. If you want a visible pivot above the axles, that's only the bogie model mesh; keep the bogie transform at axle height.
- Arm: `lockArmScale` with `modelArmLength` = the true pivot-to-bogie distance, and `armPreBendAngle` = the rest angle above horizontal. These must match where the bogie object sits, because the ctor takes the bogie's localPosition from its transform but moves it with the arm from then on.
- Remember that `forwardFacing` flips signs. The bogie rock is unclamped (JSON min/max are ignored).
- Unknown: whether our plugin can register a new part JSON at all. Not covered here.

### Option 2: JSON + build-time data patch + small per-step fixup (N > 2). Recommended.
- Part: the arm → a vanilla 2-axle bogie for the **outermost** wheels. Add the middle axles to `wheelMount.axleFileIDs` so `BuildWheelBuffers` creates Wheels and belt circles for them. Their parent must be the bogie object.
  - To verify: whether a middle axle that no arm or bogie references gets `Build()` and positioned, and what its ParentID is. If not, postfix `AxleBogie.Build` (0x182062870, main thread) to build and position the extra axles and set their ParentID to the bogie ID. Extending `AxleBogie.axles` (0xD0) is another route; `TryGetBogie` already iterates all axles for `axleLocalPositions`, but `AxleBogie.Build` was not traced.
  - Whatever their ParentID, the ctor leaves them either frozen (no spring, no bogie) or with `bogieIndex` = that bogie but no slot in it. **Both cases are skipped by UpdateWheels and UpdateBogies**, so they stay where we put them.
- Build-time patch (postfix `TrackAssembly.EnableBehaviour` 0x182070170, or the TrackBehaviour ctor; no job runs yet). Get `TrackAssembly.currentTrackController` → TrackBehaviour, then:
  - record each middle wheel's bogie-local offset (the same maths as the ctor: `bogieTransform.InverseTransformPoint(wheel.position)`) and its master bogie index
  - fix `springs[s].radius` for the pivot drop (if any) and set `springConstant`/`damping` to the design values
  - optionally override physicsJob 0x22C/0x230/0x234 (preload, max displacement, arm length)
  - write the **native** arrays only. `FixedUpdate` copies native → managed for wheels (0xE0→0x38), states (0x100→0x78) and bogies (0x110→0x98) every step. `springs` (0xF0) is never copied back, and the job reads 0xF0 through `physicsJob.springs` (the same buffer).
- Per step: a prefix on `TrackBehaviour.FixedUpdate` (0x181CF63A0, main thread, large; vanilla already reads the native arrays here, so the job is complete). For each N-bogie, read `bogies[b]` (pivot, angle, offsetScale) and write `wheels[i].localPosition = (x, pivot + offsetScale·R(angle)·offset_i)` for the middle wheels. The belt and transforms then pick them up in the same FixedUpdate. Spin is already advanced by the job for all wheels.
  - Optional better rocking: overwrite `bogies[b].angle` with our own fit over all N contacts. Read the ground with `physicsJob.beltSamplePoints` (TrackBehaviour+0x1E8+0xA8) and call `BeltCollisions.GetInterpolatedBlendedHitDistance` from managed code (calling is fine; patching is not). The job moves toward its own two-wheel target from our value at 5 rad/s, so on rough ground ours and vanilla's will fight. If you override, also recompute the front and rear wheels yourself.
- A variant without per-step code: several 2-wheel `Bogie` entries sharing one springIndex (pairs). They rock independently, which suits "bogie pairs on a beam" designs (Matilda-style), not one rigid N-wheel beam. It needs the bogie entries at build, i.e. the part JSON has one arm per bogie. Arms cannot share a bogie, and a bogie cannot hold a bogie (`axles` is `Axle[]`).

### Option 3: our own solver. Kinematics yes, loads no.
Taking over kinematics entirely is feasible: give our wheels `springIndex = bogieIndex = −1` (frozen), compute arm and bogie angles ourselves in the FixedUpdate prefix, and pose arm and bogie transforms in a postfix of `TrackBehaviour.Update` (0x181CF6E30, which otherwise poses them from `suspensionArmAngles` 0x80 and `bogieAngles` 0xA8). Per-wheel load (a real arm torque into the hull) would need replacing `SolveConstraints` inside the job, or adding our own `AddForceAtPosition` on top of a softened vanilla foundation. The second is untested, may double-count, and needs careful tuning. Not recommended.

### Risks and rules
- **Never Harmony-patch** `TrackPhysicsUpdateJob.*` (Execute 0x181EE9460, SolveConstraints 0x181EEAF60, UpdateSprings 0x181EEC220, UpdateBogies 0x181EEC780, UpdateWheels 0x181EEC4B0, Update 0x181EED110, GetSpringLimits 0x181EEC360, GetActivePatchCount 0x181EEC430, ComputeSolveOffset 0x181EECEB0, MoveTowards 0x181EED350), `BeltCollisions.*`, or `SuspensionSpring.GetPosition` (0x181EED8A0). They are job or Burst code and may not even run the IL2CPP body (`lib_burst_generated.dll` exists; job names are hashed there).
- Tiny methods not to patch: `Axle.TryGetBogie` (0x182061C00, 13 bytes), `AxleBogie.EnablePhysics` (0x182062660, a small loop), `MoveTowards`.
- Do not write native arrays while the job runs. Safe points: a `TrackBehaviour.FixedUpdate` prefix; a postfix on the ctor or `EnableBehaviour`; our own Update or LateUpdate (between fixed steps the job is complete).
- Array lengths (wheels, bogies, springs, belt wheelRadii) are fixed at construction. All wheels must exist in the part at build.
- Every `Bogie` must have valid front and rear wheel indices. UpdateBogies writes `wheels[index]` unchecked.
- `restAngle` must not be exactly 0 (sign 0 freezes the arm). Keep `|target − preload| < 80°`.
- Σk is per side and L is the longest arm on the side. Tune a new part against HVSS and VVSS Σk/L² (about 6e5 to 7e5 N/m per spring at scale 1).

---

## 5. Belt and bogie wheels
- `BuildWheelBuffers` (0x18206D930) appends each axle to the `BeltWheelInfo` list and the `TrackWheel` list in the same loop iteration, so belt wheel i = physics wheel i. Bogie wheels are included like any other axle.
- Each step `TrackBehaviour.FixedUpdate` builds `wheelLocalPositions` (0x60) from the solved `wheels` and calls `segmentController.FixedUpdate(dt, wheelLocalPositions, …)`. The belt collides with circles at those positions. Bogie wheels moved by UpdateBogies, and middle wheels we position, are followed.
- Fixed at build: belt wheel radii (`TrackBeltBehaviour.wheelRadii`) and the belt rest heights (`ITrackBeltBehaviour.BeltRestHeights`, copied into `physicsJob.patchBeltRestHeights` at TrackBehaviour+0x2A0). The rest heights define the support profile, so the build pose of the wheels decides where the foundation "is". Build the part so its rest pose equals the loaded pose.

---

## Address index

| Method | VA | Notes |
|---|---|---|
| TrackPhysicsUpdateJob.Execute | 0x181EE9460 | job |
| TrackPhysicsUpdateJob.SolveConstraints | 0x181EEAF60 | job; patch foundation, fixedPatches, bump stop |
| TrackPhysicsUpdateJob.UpdateSprings / Update | 0x181EEC220 / 0x181EED110 | job; arm angle (visual) |
| TrackPhysicsUpdateJob.UpdateBogies | 0x181EEC780 | job; 2-wheel rocker |
| TrackPhysicsUpdateJob.UpdateWheels | 0x181EEC4B0 | job |
| TrackPhysicsUpdateJob.GetSpringLimits | 0x181EEC360 | job; Σk, Σc |
| TrackPhysicsUpdateJob.GetActivePatchCount | 0x181EEC430 | job |
| TrackPhysicsUpdateJob.ComputeSolveOffset | 0x181EECEB0 | job |
| SuspensionSpring.GetPosition | 0x181EED8A0 | origin + L·(sin θ, −cos θ) |
| TrackBehaviour..ctor | 0x181CF3710 | builds springs, bogies, wheels, fixedPatches, physicsJob |
| TrackBehaviour.FixedUpdate | 0x181CF63A0 | main thread; native → managed copies; belt FixedUpdate |
| TrackBehaviour.Update | 0x181CF6E30 | poses wheel, arm and bogie transforms |
| TrackBehaviour.LateUpdate | 0x181CF7B30 | |
| TrackAssembly.EnableBehaviour | 0x182070170 | builds controllers |
| TrackAssembly.BuildWheelBuffers | 0x18206D930 | wheel lists, same order for belt and physics |
| TrackAssembly.CreateTrackController | 0x1820726D0 | |
| WheelMount.EnableTrackPhysicsInternal | 0x182093A50 | → Suspension.EnableTrackPhysics |
| Suspension.EnableTrackPhysics | 0x182068600 | weight per arm, arms, bogies |
| SuspensionArm.EnableSuspensionPhysics | 0x1820698F0 | arm behaviour values |
| SuspensionArm.Build | 0x182069200 | ArmLength, calls axle and spring Build |
| SuspensionArm.GetRequiredPreload | 0x182069890 | |
| AxleBogie.TryGetBogie | 0x182062DE0 | bogie behaviour (axles[0], axles[1]) |
| AxleBogie.Build / Initiate | 0x182062870 / 0x182061FC0 | not fully traced |
| Axle.TryGetBogie | 0x182061C00 | returns false; tiny |
| LeafSpringSuspension.Build | 0x182066860 | leaf k; results at +0xF4 |
| VoluteSuspensionSpring.Build | 0x18208D180 | volute k; results at +0xEC |
| TorsionBar.Build | 0x18206A8D0 | results at +0x104 |
| LeafSpringComponentFactory.Load | 0x18207BDE0 | deg→rad, mm→m |
| VoluteSpringComponentFactory.Load | 0x18207BAC0 | |
| SuspensionArmComponentFactory.Load | 0x18208B000 | modelArmLength·0.001 |
| AxleBogieComponentFactory.Load | 0x18208C9A0 | 2 axles, mass, min, max |

Key offsets: TrackBehaviour `wheels` 0xE0, `springs` 0xF0, `springStates` 0x100, `bogies` 0x110, `fixedPatches` 0x120, `physicsJob` 0x1E8 (preload 0x22C, maxDisp 0x230, armLength 0x234, beltSamplePoints 0x290, patchBeltRestHeights 0x2A0). SuspensionSpring (0x28): origin 0, armLength 8, restAngle 0xC, radius 0x10, min 0x14, max 0x18, damping 0x1C, springConstant 0x20, armAngleOffset 0x24. SuspensionState (0xC): angle 0, contactNormal 4. Wheel (0x24): localPosition 0, springIndex 0xC, bogieIndex 0xE, angle 0x10, radius 0x14.

## Open items to verify in game
- Read the live `springs[]` for an LSS tank and an HVSS tank and confirm the k ratio (about 40 times) and Σk/L² (about 150 times).
- Confirm that raising `springs[].radius` by the pivot drop makes the LSS arms swing.
- Whether the Burst `GetActivePatchCount` counts all patches or only touching ones (it affects the per-patch k).
- Whether a wheel-mount axle not referenced by any arm or bogie is built and positioned, and its ParentID.
- `AxleBogie.Build` behaviour with more than 2 entries in `axles`.
- Whether the plugin can register a new part JSON (outside this note).
- The size of the fight between a custom bogie angle and the job's 5 rad/s MoveTowards on rough ground.
