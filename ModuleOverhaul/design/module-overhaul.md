# Module Overhaul — design

A BepInEx plugin of its own (`sprocket.moduleoverhaul`, `%USERPROFILE%\SprocketMods\ModuleOverhaul`), separate from
Ammunition Overhaul. Research: `research-health.md`, `research-aiming.md`, `research-settings.md` in this folder.

Marks: **[User]** = the user's decision. **[Proposal]** = mine, waiting for the user's yes or change.

## 1. Module health

### 1.1 HP from size — [User] HP scales with the module's size instead of fixed 100/500

[Proposal] `HP = vanillaHP × clamp((V / Vref)^(1/3), 0.5, 3)`, where V is the module's volume in battle and Vref is a
typical vanilla module of that type (so a typical module keeps vanilla HP). Cube root, because a shell's damage is
roughly a hole through the module: a bigger box is more of it left after one hole, but not in proportion to volume.

| Module | V from | Vref (proposal) |
|---|---|---|
| Engine | cylinders × cylinder volume (block size from the built layout) | V8 of 1.5 L/cyl |
| Transmission | its box colliders | vanilla default box |
| Fuel tank | `Dimensions` | 0.2 m³ |
| Ammo rack | Width × Height × Length | 0.1 m³ |
| Radio | `size` | vanilla default |
| Cannon | breech size × calibre | 75 mm breech |
| Laying drive, traverse motor, crew seat | no size field: mass (traverse motor: moved mass) | 10 t turret |
| Tracks | unchanged (vanilla already uses thickness × width) | — |
| Mod modules (battery, stabiliser, …) | fixed size → fixed HP per part | — |

The vanilla damage modifiers per module (research §corrections) are kept. The ammo mod's penetration replay
(`AmmoOverhaul\ModuleHealth.cs`) must read the HP and modifiers from this plugin (it currently assumes fixed HP and
modifiers 1,1,1,1, which research showed is wrong for racks, laying drive, engine, transmission and fuel tanks).

### 1.2 States — [User] Working / Damaged / Destroyed, Damaged cuts performance with lost HP

[Proposal] Working = HP ≥ 75 %. Damaged = 0 < HP < 75 %: performance = HP fraction ÷ 0.75 (so it starts at 100 % and
falls to 0 % just above Destroyed), except where a floor is listed. Destroyed = 0 HP.

| Module | Damaged | Destroyed |
|---|---|---|
| Traverse motor | [User] capped at 4 °/s (and never below hand-crank) | [User] 4 °/s hand-crank cap |
| Laying drive | [User] capped at 2 °/s | [User] 2 °/s hand-crank cap |
| Engine | torque × performance (vanilla already scales by health) | vanilla: 6 s fire, shuts down, no restart |
| Transmission | torque × performance; vanilla's "no gear change below 60 %" kept | no drive |
| Cannon | reload time ÷ performance (bent breech / damaged recoil) | cannot fire |
| Crew | not a module: unchanged (no partial effect) | — |
| Radio | range × performance | range 100 m (vanilla) |
| Ammo rack | unchanged (cook-off rule kept) | [Proposal] stops supplying shells (vanilla keeps supplying at 0 HP) |
| Fuel tank | vanilla leak above HP × capacity | vanilla: all fuel leaks |
| Battery | capacity × performance | removed from the pool (see §3) |

[User] Drive damage drops the speed to the 2 / 4 °/s cap instantly — no gradual scaling for laying drive or traverse.

### 1.3 Repair — [User] Options > Gameplay > Module Overhaul > "Module repair": Full repair / Damaged only / No repair

Built (SettingsSection.cs, BepInEx config value).

[User] Repair is a process the player starts, not automatic. The AI treats it as a special task. A repairing vehicle
cannot move, even if the damage has nothing to do with mobility.

[Proposal] for how repair works in battle:
- Player: a repair key (config, default R) starts repair; pressing it again cancels. Drive inputs are ignored while
  repairing. Repair ends by itself when nothing is left to repair. A HUD line shows
  "Repairing" and progress.
- While repairing: no drive (throttle forced to 0, brakes on). The gun can still traverse and fire, but crew busy
  repairing don't load or aim (see next point).
- Crew: [User] the gunner never leaves the gun; while repairing, the gunner also takes the loader role if needed and
  loads the gun himself. [Proposal] every other crew member (loader, driver, commander, radio operator) repairs.
- AI: starts repair when it has damaged modules and no enemy has seen it for N seconds (or it is behind cover),
  [User] the AI never cancels a repair once started (it runs until nothing is left to repair). Lives in AIOverhaul as a special task; Module Overhaul exposes Start/Cancel/IsRepairing.
- Order: engine, transmission, tracks, traverse, laying drive, cannon, battery, radio, others.
- Rate: 2 % of max HP per second per crew member, × crew efficiency.
- **Damaged only**: Damaged modules are repaired up to 75 % (back to Working); Destroyed stay destroyed.
- **Full repair**: as above, and Destroyed modules can be repaired too, at a quarter of the rate, up to 75 %.
  A repaired engine must be restarted (needs battery, §3). Leaked fuel and cooked-off rounds stay lost.
- **No repair**: nothing.
- Tracks: vanilla already re-joins a track as soon as health is above 0, so track repair uses the same rule.
- Healing = positive `HealthDelta` (research: revives every module except the engine, which also needs a start).

## 2. New modules — general rules

[User] All mod modules: fixed size (not resizable), vanilla clipping rules — invalid if intersecting any other module;
clipping an armour plate is allowed and shows the armour-clip overlay, exactly like vanilla fuel tanks. To be built on the
fuel tank's placement/validation path. Parts come from embedded JSON (like the ammo mod's racks), told apart by GUID.

## 3. Electrics and the Battery — [User]

- Electric parts: everything that would really be electric — the vanilla traverse motor, radio, stabiliser, powered
  elevation drive, and later autoloader, APS, thermal sights, night-vision sights, IR spotlights, headlights.
  The laying drive is manual.
- Battery is required on every vehicle (designer invalid without one). Capacity is a vehicle-wide pool like fuel: any
  number of batteries, each adds its fixed capacity.
- While the engine runs, the pool stays full. When the engine is not running (stalled, shut down or destroyed),
  electric parts drain it. At zero — or when every battery is destroyed — electric parts fail. A destroyed battery takes
  its capacity and its share of charge out of the pool; the rest still recharge while the engine runs.
- Engines already stall in vanilla. No restart while the pool is empty or every battery is destroyed (research: hold
  `EngineBehaviour` shutdown reason at Destroyed (8) from a postfix while unpowered; restore the real reason when power
  returns — blocks automatic restart, ignition key and spawn).
- Without power: traverse motor drops to the 4 °/s hand-crank cap; radio as destroyed; stabiliser and powered elevation
  drive off.

[Proposal] numbers (config values):
- Battery part: one size, 0.4 × 0.25 × 0.25 m, 50 kg, 2 kWh (7200 kJ), HP 100.
- Draw: radio 0.1 kW; stabiliser 0.5 kW; powered elevation drive 0.3 kW while moving; traverse motor 2 kW while moving,
  0.05 kW idle. One battery then runs radio + stabiliser for ~3 h, or ~1 h of continuous traverse.
  → a single battery lasts the battle unless the engine dies early and the turret keeps swinging. Tell me if you want
  the drain to bite harder.

## 4. Stabiliser — first new module

[User] Vanilla elevation and turret drives are disturbed when the hull moves; stabilisation = countering that.
Vanilla stays as the unstabilised case.

How vanilla disturbs the gun (research-aiming §1): every frame the world aim is turned into hull-relative targets, and
each axis chases its target within the drive's `maxSpeed` and `maxAcceleration` (elevation includes a gravity term).
When the hull pitches or yaws faster than the drive can follow, or reverses faster than it can brake, the gun is thrown
off the aim point until the drive catches up.

[User] Mechanism: physics-based counter forces, so the vanilla weight distribution matters — a balanced gun needs less
force to stabilise.

[Proposal] each stabiliser has a torque budget τmax (N·m; hydraulic highest, gyro lowest) and, for the gyro, a rate cap.
Every physics step (inside `RotationAxisPhysicsRegister.Update`, 0.01 s steps) for a linked axis:
- Hull disturbance about the axis, from the vehicle Rigidbody: angular acceleration α_h and the linear acceleration a_h
  at the trunnion (bumps, braking, pitching).
- Torque needed to keep the gun still in the world:
  `τ_need = I·α_h + m·(r_cm × (a_h − g))·axis` — I = the mount's moment of inertia, m·r_cm = mass × centre-of-mass
  offset from the trunnion, both already used by the vanilla drive (`LayingDriveBehaviour.MoveToTarget` gravity term;
  turret: moved mass and inertia). A balanced gun (r_cm ≈ 0) only pays I·α_h; a muzzle-heavy gun pays the extra term on
  every bump. On the turret axis gravity matters only when the hull is tilted.
- Applied: `τ = clamp(τ_need, −τmax, τmax)`, turned into a counter-acceleration τ/I added to the axis on top of the
  drive's own acceleration (the drive's speed/torque budget stays for the gunner's aim). Gyro: also stops adding once
  the compensated relative rate exceeds its °/s cap, and is off above 10 mph.
- What's left over (τ_need − τ) still disturbs the gun, as in vanilla.
Hook: prefix/postfix swap-and-restore on `RotationAxisPhysicsRegister.Update` (as the ammo mod's `LoadingPosition`;
prefix `Priority.First`, postfix `Priority.Last`); tiny axis methods are not patched.
No gunner / aim lock: vanilla (gun rides with the hull); a stabiliser needs a gunner.
Proposed τmax (config) are set after measuring τ_need on vanilla tanks in a test drive (logged in verbose mode), so
a hydraulic unit holds a typical 75 mm gun over rough ground, electrical a typical 75 mm gun over moderate ground, and
the gyro only gentle pitching.

[User] Parts: Gyro Stabilizer (WW2 era, vertical only, "top speed limited"); Hydraulic Vertical, Electrical Vertical,
Hydraulic Horizontal, Electrical Horizontal stabilisers. The hydraulic/electrical ones require an FCS (new module).

**Questions:**
1. Gyro: [User] has a maximum compensation rate (°/s) AND shuts off above 10 mph (16.1 km/h).
   [Proposal] rate 6 °/s, 30 °/s² (config). Gyro power?
   [User] Hydraulic: bulkier, heavier, more torque; needs NO electricity, only a running engine (engine-driven pump);
   the fluid is flammable, so damage can start fires. Electrical: lighter, smaller, less torque, needs battery power.
   [Proposal] hydraulic fire: a hit that damages a hydraulic stabiliser starts a fire with 20 % chance (40 % if it
   destroys it), using the game's own vehicle fire (the path the ammo-rack cook-off / engine fire uses — to research).
   Strength is a torque budget (see Mechanism), hydraulic > electrical. Hydraulic off while the engine isn't running. What the FCS does beyond being required?
2. Coverage: [User] each stabiliser links to one turret (horizontal: traverse motor) or one elevation system
   (vertical / gyro: laying drive). Horizontal and vertical stabilisers are different models, so they never overlap.
   [Proposal] the link is a dropdown in the stabiliser's properties listing the vehicle's turrets or laying drives
   (default: the nearest one), saved with the part; one stabiliser per axis — a second one on the same drive is
   marked invalid. Gyro power: [Proposal] electric, 0.1 kW.
3. Stabiliser health: Damaged → compensation limits × performance; Destroyed → off (proposal).

## 4b. FCS — [User] the brain for accessories

Without a working FCS the tank only has the basic fighting vanilla already has: manual rangefinding, manual gun reload,
no stabilisers, no lead computing, no APS radars, no IRCM, no laser warning, no SACLOS, beam-riding or TV missiles.
So the FCS gates: powered stabilisers, autoloaders, automatic rangefinding, lead computing, APS radar, IRCM, LWS,
MCLOS / SACLOS / beam-riding / TV guidance — [User] MCLOS requires an FCS too.
[User] The Gyro Stabilizer predates FCS systems and works on its own (no FCS needed).

Cross-mod: Ammunition Overhaul already has a rangefinder (RangeFinder.cs) and SACLOS / beam-riding / TV missiles
(LauncherFlight.cs, TvLock.cs). Those must check `ModuleOverhaul.Fcs.Available(vehicle)` when this plugin is installed
(and work as now when it is not).

[Proposal] FCS is electric (needs battery power), has HP like other modules; Damaged = works, Destroyed or unpowered = off.

## 4c. More modules — [User] list (2026-12-17)

Laser rangefinder, mechanical rangefinder, laser warning sensor, APS launcher, APS radar, APS control module, smoke
grenade launcher, radio module. All fixed-size with the §2 placement rules.

- **Stereoscopic rangefinder** — [User] the mechanical rangefinder is stereoscopic; for now no simulated optics, just a
  rangefinder module, no electricity. It plugs into the ammo mod's `IRangeFinder` (RangeFinder.cs; vanilla-level
  Manual = 4 s, nearest 50 m). [User] works without an FCS, better with one. [Proposal] alone: 3 s, error ±2 % of range ÷ crew
  efficiency; with a working FCS: 2 s, ±1 %, and the range is set on the sight automatically.
- **Manual rangefinding nerf** — [User] when rangefinders exist, manual estimation gets a distance error whose margin
  grows with range. [Proposal] each reading is off by a random amount up to
  `range × (0.05 + 0.10 × range_km) ÷ crew efficiency` (500 m → ±50 m, 1 km → ±150 m, 2 km → ±500 m), still 4 s and
  rounded to 50 m. [User] player override: if the player rangefinds again and the true range is within 25 m of their
  last reading's true range (same target, re-measured), the second reading is exact (not rounded). Balanced by the
  time each reading takes. Player only; the AI keeps the error. Lives in the ammo mod's `ManualRangeFinder`; applied when Module Overhaul is installed.
- **Laser rangefinder** — [Proposal] electric, needs FCS; 0.5 s, ±5 m.
- **Laser warning sensor** — [Proposal] electric, needs FCS; warns (HUD + tone) when an enemy laser rangefinder or
  beam-riding missile beam is on the vehicle; optional link to the smoke launcher for auto-fire.
- **APS** — three parts: radar (detects incoming), control module (decides), launcher (the interceptor). [Proposal] all
  electric and FCS-gated; a working radar + control + launcher with charges is needed to intercept. Details to design.
- **Smoke grenade launcher** — [Proposal] fires a smoke screen in its facing direction on a key (no FCS needed, electric
  firing circuit); auto-fire from the laser warning sensor needs the FCS.
- **Radio module** — [User] the vanilla radio has no real function; ours replaces it entirely (vanilla part hidden from
  the designer; [User] a vanilla radio found in a loaded design is converted to ours, just in case) and expands on it as already
  designed in AIOverhaul (`TACTICS-DESIGN.md` §2c): ally data (armour estimates, enemy positions, "it just fired",
  Futile marks) travels only through a working radio; a destroyed radio (or no power) cuts the tank off — cannot send or
  receive — even with a living commander; transmissions can later be intercepted. AIOverhaul's `Team.Transmit` has the
  commented-out `HasWorkingRadio` check waiting for this: Module Overhaul exposes `Radio.Working(vehicle)`.
  Electric. The commander rule stays.
- **Smoke ↔ AI**: AIOverhaul §6c has an inactive `OnRetreatStarted` hook to fire smoke toward the threat when a retreat
  starts; Module Overhaul exposes `Smoke.TryFire(vehicle, direction)` for it.

## 4d. Powertrain — [User] engines and transmissions are part of the rework (2026-12-17)

- New engine models and new transmission models.
- Transmission types that work completely differently from vanilla: double-differential, regenerative steering, CVT.
  [User 2026-12-17] Start fresh on the clutch-braking layout (one gearbox); never the twin-transmission layout ("too bulky
  and unrealistic"). Types: double differential (fixed turn radius per gear, on/off steering, neutral pivots) and CVT;
  both with optional regenerative steering = power cut from the inner track is applied to the outer track x a balancing
  multiplier (config). Picked in the transmission editor. Research: research-drivetrain.md.
  Built (Drivetrain.cs, untested): per-side finalDriveRatio written to outputs[0/1] in a ClutchBraking.ScheduleForceUpdate
  prefix (k_s scaled so k_s*FDR^2 never exceeds vanilla; capacity x1.5 with regen). Transmission editor: "Transmission
  type" dropdown (Clutch-brake / Double differential / CVT) + "Regenerative steering" toggle, saved on the
  TransmissionBlueprint (key moduleOverhaul.drive; Clone postfix copies it). Radius in track widths (q =
  (rho+1/2)/(rho-1/2)): double diff rho = first-gear radius x r1/r; [User] CVT rho follows speed, on/off steer: rho =
  low-speed radius x r_high / r_want (r_want = engine target / split speed, so rho ~ speed); regen clutch-brake rho =
  min radius / |steer|. [User] Partial steer on double diff and CVT: rho / |steer| (full steer = the gear/speed radius).
  Regen: a = m b split; off: inner clutch released + brake P-controller to 1/q. Neutral pivot: opposite-sign FDRs, all
  clutches in. CVT: ratio between lowest and highest drive gear holding downshift + f x (max - downshift) speed, written
  to activeRatio, externalState.Ratio, driveGears and driveRatios; idealGear pinned to the active gear. Verify in game:
  stability, pivot keeps a gear engaged, reverse steering sign, MultiPropulsionBlock (more than one track per side).
- Engine types with completely different powerbands: turbine, 2-stroke, diesel (and the vanilla petrol engine).
  [User 2026-12-17] Turbine: a fourth entry in the engine layout dropdown. Instead of a cylinder count it offers
  Transaxial / Coaxial, which change only the model and the sound. Real turbine band (torque highest at stall, falling
  to near zero at max output speed, no stalling, fuel per second at gas-generator throttle). Sized by a power output
  slider (mass, volume, torque follow). Placeholder boxy models and a generated whine now; real models after the
  user gathers reference data. Research: research-turbine.md (in progress).
- Fuel types: diesel, gasoline, high octane.
  [User 2026-12-17] Current (vanilla) engines count as gasoline; their models get replaced later. Fuel types
  Gasoline / High octane / Diesel. Radials and turbines need high octane. The fuel tank module's right-hand panel
  (selected tank) gets a fuel type dropdown, and lists the engines the tank feeds with the fuel each needs, plus the
  tank's capacity and the vehicle's total capacity. Engines only draw from tanks of their own fuel type; a tank
  of the wrong fuel is simply ignored (no designer error). Fire when hit: diesel never ignites, gasoline 3/4 as
  often as vanilla, high octane 1/4 more often. Diesel engine type to be added (none yet).
- Modules: automatic fire-extinguishing equipment, radiator (sized from the engine's measured HP: the volume of radiator
  material it needs), turbocharger, air filter.
- Driver controls module: [User] vanilla driving has large delays (a full steering brake lands at least 1 s after the
  key press). The module cuts that reaction time greatly — as close to instantaneous as possible. [User] "Scaling for
  balance" = hidden config multipliers that cap how much it can buff (one per control: steering, brake, throttle,
  clutch/shift), not tiers or mass scaling. Source of the lag added to the powertrain research.
  Built (DriverControls.cs, part "Driver Controls" ...1c40, no power draw, untested): ExecuteDriverFixedUpdate postfix
  (High priority, before Drivetrain) scaled by module performance: steering brake build-up to 4/s (vanilla 0.1; vanilla
  clutch-brake steering only), throttle 8/s (2), brake release 12/s (3), shift delay / gear engage / disengage x0.4,
  main clutch engage x2.5, no-shift-after-steer lockout runs out 1/0.4 as fast. Values the game rewrites are re-based.
  [User] AI coping: AI drivers get the effect x "AI effect share" (0.5): their steer curves were tuned for vanilla lag.
Research done (`research-powertrain.md`). Key facts for the design:
- Every engine shares one hard-coded 9-point torque curve; layout (inline/V/radial) changes only the mesh. Engine types
  = replace the per-engine copy of the table after `EngineBehaviour.SetBlueprint` (+ max torque, rpm, idle, fuel,
  inertia; editor getters patched to match). Turbine also needs the <50 rpm stall suppressed.
- Only two drivetrains exist (ClutchBraking, TwinTransmission); shifting is automatic. Physics runs in worker-thread
  jobs that must not be patched: new transmission types (CVT, double differential, regenerative) = write ratios/brakes
  on the main thread each tick before the job is scheduled, on top of TwinTransmission.
- Driver lag: ClutchBraking builds the steering brake at 0.1 × steer per second while throttle is held (~10 s to full
  brake); other ramps: throttle 2/s, brake release 3/s, pivot brake 1/s, service brakes 0.2 s. Driver controls module =
  postfix `ExecuteDriverFixedUpdate` and write those state fields faster, capped by the hidden multipliers.
- Fuel: no fuel types in vanilla (FuelTankType is only box/barrel).
- Fire: one fire per vehicle, 5 HP/s to every pool with a thermal modifier; it NEVER goes out by itself — only crew
  extinguishing or vanilla "auto extinguish" work it off. The automatic fire-extinguishing module = switching that on.
- No heat/cooling/intake simulation: radiator, turbo and air filter need their own heat state, applied via engine
  torque/health or fire.
To design after a vanilla powertrain research pass (engine torque table, powertrain/steering model, fuel system, what
"fire" is in vanilla). Scratch notes from the health research: scratchpad `powertrain.md`.

## 4e. ERA — [User] (2026-12-17)

- Placeable ERA modules with special behaviour against HEAT. Each has a fixed RHA value and a fixed HEAT protection
  value (e.g. 120 mm / 350 mm).
- Triggered by any cannon shell or missile hit (not machine-gun fire or fragments). On a hit the tile is destroyed and
  non-functional; an animation plays and the model swaps to a destroyed version.
- No effect on neighbouring tiles.
- Several fixed types, each its own part and model. [User] the basic one is a replica of Kontakt-1; also Kontakt-5,
  Blazer and more. [Proposal] values (KE / HEAT): Kontakt-1 0 / 400 mm, Kontakt-5 120 / 350 mm, Blazer 0 / 350 mm.
- [User] ERA cannot clip other modules and is not resizable (same as every mod module).
- [Proposal] the hit that sets it off is resolved against the tile's value for its channel (HEAT/tandem precursor
  → HEAT value, kinetic → RHA value); a tandem's precursor spends the tile and the main jet passes. Built on the ammo
  mod's armour channels (`ArmourResistance.Register`, ArmourDef Ke/Heat, `IArmourMaterial` in the pen simulator).
- [User] Built-in types stay as described above (fixed size, fixed values, own models).
- [User] **Custom ERA** (the one exception to "not resizable"): a plain rectangular block the player rescales freely;
  a thicker block protects more. Players may build a plate structure on top as decoration only: shells pass through
  it (it is not armour), and it must share its mesh only with its ERA block, so that when the block is destroyed both
  disappear and nothing else on the vehicle changes.
  [User, 2026-12-17: accepted] protection = per-mm rate × block thickness (its smallest dimension), KE and HEAT rates in config,
  capped in config. Starting values: KE 0.5 mm per mm, HEAT 5 mm per mm, caps KE 150 / HEAT 500 mm, thickness 20–200 mm.
  Research on linking the plate structure: `research-era-plates.md` (in progress).

## 4f. Lights, thermals, IR — findings (2026-12-17)

- The game has a working light system: `Sprocket.VehicleLights.dll` — `VehicleLight` (a VehicleComponent holding a real
  `UnityEngine.Light` at 0xD0, `connectedToPower` 0xD8, `SetOn`, `SetConnectedToPower` which toggles the light's
  GameObject), `VehicleLights` module (`On`, `Toggle`), `VehicleLightComponentFactory`, assembly stage
  `VehicleLightAssemblyStage`. `connectedToPower` is a ready-made hook for the battery rule.
- The vanilla headlight/tail-light part JSONs have only a `model` component (tags "light", "headLight"), so they show
  no light by themselves — a mod part can add the light component or attach its own Light.
- HDRP is in use; the interop has `HDAdditionalLightData` with `AddHDLight`, `SetIntensity`, `SetSpotAngle`, light
  units. So real spot and point lights can be created at runtime (Light + HDAdditionalLightData).
- IR spotlight: a spot light that only shows in night vision — [Proposal] an HDRP light on its own rendering layer that
  only the night-vision view renders, or the light enabled only while NV is active.
- Thermal sights: not a light. Vanilla has no thermal or night-vision view (only damage "Thermal" values), so thermals
  need a sight render mode (camera post-process / material override showing heat). To research when we get there.
- [User] IR and thermal sights use a custom shader, and the render resolution changes dynamically and is stretched to
  fit the screen, to simulate older NVGs. [Proposal] the sight camera renders into a low-resolution RenderTexture
  (per sight generation, e.g. 320×240 for early units, higher for later), shown full-screen with point filtering plus
  the custom shader (IR: green phosphor, noise, bloom on bright sources; thermal: white-hot/black-hot from a heat value
  per object — engine, exhaust, tracks, crew, recent shots). HDRP needs it as a custom pass or full-screen
  post-process; shaders must be HDRP-compatible (built-in shaders don't render — see the ammo mod's notes) and shipped
  in an AssetBundle embedded in the DLL.

## 4g. Freeform fuel tank and spall liner — research done (`research-freeform-fuel.md`)

Feasible. Shared "hexahedron part": vanilla FuelTank component cloned under new GUIDs, 8 corners saved in its
blueprint (Save/Load postfixes), corner handles drawn and dragged by the mod (DrawGizmos postfix; prefixes on the
pointer operators to take the click), one undoable op per drag. Capacity, damage-model mesh, mesh collider (armour-clip
overlay), centre of mass and model all replaced from the corners; volume from signed tetrahedra with a convexity check.
Not as a plate structure (would be armour; the fuel system ignores it).
Spall liner: same hexahedron base with its fuel behaviour nulled; a damage-model part with its own material whose RHA
is multiplied ~10,000× for spall only (via the ammo mod's ArmourResistance/SimRules, not a second detour), so spall
embeds natively and the designer preview shows it; own health pool; when destroyed the multiplier drops to near zero
(never 0), further hits are stripped and it is hidden. Build order: hexahedron core → fuel tank → handles → liner.

## 4h. Wheels and tracks — research done (`research-wheels-tracks.md`)

Wheels hold nothing up: per-spring raycasts carry the vehicle; wheels are placed at their arm ends every frame.
- Damaged wheel model: easy — swap mesh/material on that axle's baked renderers (never edit the shared meshes; one
  axle mesh can hold several wheels, so single-wheel damage needs our own split mesh).
- Detached wheel: hide its renderers + collider and spawn a physics clone (don't reparent the real one). Real effects:
  lower that spring's stiffness (sag) and shrink its belt radius (belt sags into the gap).
- Track blown apart: vanilla breaks at one fixed segment and drags the loose chain along, no debris. Recommended:
  hide the instanced belt renderer and spawn segment props (runs of 3–8 links per body).
- Vanilla repair probably doesn't rejoin the belt visually — check in game; rejoin = restore a belt snapshot.
- Reattaching a wheel won't stick in the ground (position comes from the suspension solve). Safe order: collider off,
  ramp stiffness and belt radius back over 0.5–1 s, un-hide, re-enable collider after an overlap check, remove prop.

## 4i. Destroyable decorations — research done (`research-decorations.md`)

Feasible, with two workarounds. Shells and bursts pass through plain model parts today (no damage-model or PhysX
collider; `"damageable"` in part JSON is ignored — only `durableMaterialID` parts, ~54 of them, stop shells).
- Hit detection: subscribe (by reflection) to a new public `ShellSegment` event in Ammunition Overhaul, fed by its
  existing ShellVolume detours (covers shells, shrapnel, fragments); bursts from `ShellEffects.EventRaised`
  (add radius/power to ShellEventInfo). Test vehicle bounds, then each decoration's local box padded by shell radius,
  optionally mesh triangles for sparse parts. Possible shortcut if designer picking colliders survive into battle.
- Battle merges static renderers into shared combined meshes. Option A (recommended): keep decorations out of the merge
  (MarkDynamic / clear Static flag in a prefix on RendererMergerAssemblyStage.Execute; costs draw calls, config toggle).
  [User] The draw-call cost is offset with LOD models: unmerged decorations (and their damaged versions) get LOD
  levels in the part's VehicleRendererGroup so distant ones stay cheap.
  Option B: un-merge a part on its first hit.
- Then: delete = hide LOD + shadow renderers; damage = mesh/material swap (copied HDRP/Lit, darkened); detach = spawn
  a physics clone. Map hits by walking Vehicle.objects at spawn (decorations = model-only parts without durableMaterialID).
- Check in game first: merger runs in battle; picking colliders in battle; meshes readable; draw-call cost.

## 5. Powered elevation drive — [User] a modern module that boosts the manual laying drive's torque and speed

[Proposal] fixed-size part; in the same compartment as a laying drive it multiplies `MotorTorque` × 3 and `MaxSpeed` × 2
(config). Electric: off without power → the manual drive alone. Damaged → boost × performance; Destroyed → off.
Coverage follows the stabiliser answer.

## 5b. Build status (2026-12-17, v0.1.0, built and installed, NOT run in game yet)

- Modules.cs: registry (every pool via CreateHealthPool postfix), HP from size (mass or volume per kind, config
  reference sizes are guesses; verbose log prints each module's size so they can be tuned), states, per-vehicle tick
  (VehicleHealthRegister.Update postfix).
- ModuleEffects.cs: laying drive / traverse caps (MoveToTarget prefixes; vanilla health scaling replaced; traverse also
  capped without power), engine torque = performance (EngineBehaviour.Update prefix), transmission output =
  performance, radio off without power, destroyed ammo rack holds its rounds until repaired. Cannon reload ÷
  performance NOT done (needs the ammo mod's loader).
- Power.cs: implicit 2 kWh battery per vehicle until the Battery part exists; engine running keeps it full; radio /
  traverse draw; restart block via shutdown reason; repaired engine set to Stalled so it restarts on throttle.
- Repair.cs: R key starts/cancels (player); no-drive while repairing (PowertrainBehaviour.FixedUpdate prefix zeroes
  throttle/steer targets); crew − 1 repair at 2 %/s each up to 75 %; Destroyed at ¼ rate with Full repair; HUD lines.
  NOT done: gunner taking over loading, AI repair task (needs AIOverhaul), crew efficiency.
- SettingsSection.cs: Options > Gameplay > Module Overhaul (repair dropdown, verbose logging).
- Unverified units: drive top speeds are assumed deg/s (logged at spawn with verbose on).
- Second pass (same day, installed, not run): Parts.cs registers 8 fixed-size parts on the vanilla radio component
  (placeholder radio mesh stretched to size, radio icon): Battery, Fire Control System, Powered Elevation Drive, Gyro /
  Electrical Vertical / Hydraulic Vertical / Electrical Horizontal / Hydraulic Horizontal Stabilizer. Battery capacity
  = working batteries × 2 kWh (implicit battery only when none is fitted). FCS = working FCS part + power.
  Stabiliser.cs: torque-budget compensation on RotationAxisPhysicsRegister.Update (First/Last, nests around the ammo
  mod's LoadingPosition); auto-linked to the nearest matching drive; requirements per type (gyro: power + ≤16.1 km/h;
  electrical: power + FCS; hydraulic: running engine + FCS); verbose log prints peak torque needed vs budget every 5 s
  for tuning (torque defaults are guesses). ElevationBooster.cs: ×3 torque, ×2 speed on the nearest laying drive.
  Api.cs: public FcsAvailable / HasPower / RadioWorking / NeedsRepair / IsRepairing / StartRepair for the other mods.
  NOT done: designer link dropdown, hydraulic fire, part models.
- Third pass (installed, not run): Designer.cs. Each mod part gets a fuel-tank-style box collider (Fuel layer,
  Selection|RequiredSpace|PlacementSurface; radio size, origin at bottom; transform scale applies) from a postfix on
  VehicleComponent.InitiateBehaviour, so the vanilla obstruction check flags it when it intersects another module
  and armour may pass through it. "Battery required" issue added in a postfix on
  AllComponentsUnobstructedCriterion.Validate (config "Battery required", default on). Unverified: that
  InitiateBehaviour runs in the designer, and that the box lines up with the stretched model.

## 6. Build order

1. Plugin skeleton + settings section — done.
2. Size-based HP + modifiers table shared with the ammo mod.
3. States and performance effects; drive caps.
4. Repair.
5. Part loading (embedded JSON, GUIDs, fixed size, fuel-tank placement rules).
6. Battery + power pool + restart block.
7. Stabiliser, then powered elevation drive.

## ERA build status (2026-12-17, built, NOT installed, not run)

- Era.cs: parts Kontakt-1 (0.25×0.07×0.13 m), Kontakt-5 (0.30×0.08×0.20), Blazer (0.25×0.06×0.15), Custom ERA
  (0.25×0.06×0.15, rescales 0.05–1.0 × 0.02–0.2 × 0.05–1.0 m). Placeholder look: the stretched radio mesh.
- Armour box: prefix on Radio.BuildDamageModelColliders adds a priority-128 box per tile; material unique per type
  (density 3001/3002/3003) and per whole mm for Custom (3100 + mm). Kinetic/HEAT factors registered with Ammunition
  Overhaul's new public `AmmoOverhaul.ExternalArmour.Register` (by reflection; built, not deployed).
- Trigger: prefix on PenetrationSimulation.ApplyFragmentHits — hits on tiles are always stripped (no pool damage);
  a non-spall fragment of a projectile ≥ 20 mm sets the tile off. Removal in ModuleHud.LateUpdate: triangles made
  degenerate, ERA renderers and decoration renderers hidden, decoration physics colliders off, pool killed.
- Decorations: any add-on plate structure parented to a tile (place it on the tile); kept out of the renderer merge
  (Static cleared in a Vehicle.BuildDamageModel postfix) and out of the damage model (prefix on
  PlateStructure.BuildDamageModelColliders). Api.IsEraDecoration for the ammo mod's previews.
- HE bursts (EraBurst.cs): Ammunition Overhaul ShellEffects.EventRaised, ShellEvent.Explosion, calibre ≥ trigger,
  burst within "Burst reach" (0.15 m) of a tile box sets it off. Soft dependency + compile reference on AmmoOverhaul.dll.
- Destroyed look (EraLook.cs, placeholder until per-type destroyed models exist): tile renderers hidden; a darkened
  remnant (bottom 20% of the block) stays parented to the tile; the cover (top 15%) is thrown off at 7 m/s with
  spin as a physics prop (ignores the hull colliders), removed after 6 s. Material = darkened copy of the tile's.
- [User] Destroyed looks have two methods: animated model swap (no physics) and physics debris; config per tiles and
  decorations (Swap / Physics / Random, default Swap). Each destruction draws a variant from a short per-key list
  through a shuffled bag (no immediate repeats). DestroyedLooks.cs: keys "era" / "era.<Type>" / "decoration";
  placeholder tile variants: cover hinged open, cover split, cover thrown (scripted arc), walls peeled; decoration
  variants (copy of the player's mesh): peeled back, blown off (scripted arc), crumpled, gone. Real destroyed
  models plug in as more variants.
- Decoration mass/cost: PlateStructure.Build postfix (after the ammo mod) scales armour mass and material/assembly
  cost by config factors (0.05 each). In the designer it updates on the plate's next rebuild after it is placed on a tile.
- Designer issues (Designer.cs EraDecorationRulesPatch, on AllComponentsUnobstructedCriterion.Validate):
  "Not allowed on ERA: <part>" for any child of a tile that is not an add-on plate structure; "Mirrored ERA
  decoration" for a decoration with the Mirrored flag. Unverified: whether symmetric placement makes Mirrored objects.
- Ammo-mod previews: PlateMap skips decorations, adds each ERA tile as a 6-face armour box (half depth per face,
  tile material's KE/HEAT), and no longer counts tiles as modules (ModuleOverhaulLink.cs by reflection; Api.EraBox).
  EffectiveArmour and the click replay already read the damage model, so they see tiles and not decorations.
- Tandem bypass: ERA materials are marked Reactive (ExternalArmour.MarkReactive); while a tandem main jet is traced
  or applied (LauncherWarheads.MainJet), SimRules rates them as plain steel of their physical thickness, which the
  precursor's measured reach already includes. Known gap: a main-jet fragment also passes a tile its precursor missed.
- Plate fixes, now the separate PlateFixes plugin (SprocketMods\PlateFixes, sprocket.platefixes, config [Fixes]): camo fix clears AutoFlip/Flipped on plate structures (Initiate + Build
  postfixes). "Split mirror" button (PlateStructureEditor.OnGUI postfix) on Mirrored freeform add-ons with no children:
  Duplicate(Copy) + SetParent to the parent's mirror + CreateOp (flags 0x37) that reflects the copy's vertices by the
  mirror matrix, inverts every face's winding and clears Mirrored on both; undo restores the flag. Pair is NOT linked by
  mirrorVUID (the copy keeps the source's origin). Unverified: camo cause, copy owns its mesh, undo/redo, rivets.
- Check in game: decoration becomes the tile's child and survives save/copy; decoration renderers not baked;
  hitObjects lists the tile when a shell stops inside it; box lines up with the model (origin at the bottom face).

### Turbine engine (built 2026-12-17, not tested in game)
- Turbine.cs, TurbineModel.cs, TurbineSound.cs. A turbine is a vanilla Inline 6 underneath (displacement set from the
  power, so it loads as a piston engine without the mod) plus the key `moduleOverhaul.engine` = "type=turbine;arr;kw".
- Editor: "Turbine" appended to the layout dropdown names (needs Inline available); picking it is not undoable. The
  advanced page for a turbine is redrawn: physical rows, Arrangement (Transaxial / Coaxial), Power slider 150-2000 kW,
  torque / max / idle readouts, upshift / downshift. The basic page still shows the hidden litres-and-cylinders line;
  a preset click turns it back into a piston engine.
- Stats (getter postfixes): max rpm 4000 (config), stall torque = P / (0.2778 x max speed), idle 0.2 x max,
  mass 1 kg/kW, volume = mass / 1000.
- Battle: torque table rewritten to 1 - 0.9x (0.1 at max speed, 0 at 1.2); no stall (speed floored at 5.4 rad/s);
  gas generator spool (1.5 s) scales torque via healthFraction (40 % when spooled down); fuel per second
  = P x 1.7e-4 x 1.5 x (0.3 + 0.7 x spool).
- Model: generator output meshes overwritten after BuildMeshes; boxy placeholder (recuperator, octagonal core,
  gearbox, intake); output at the front end (coaxial) or the side (transaxial). Texels picked from the vanilla mesh.
- Sound: synthesised whine / spool-up / spool-down / air rush; controller clips swapped; the audio RPM is the gas
  generator level.
- [User 2026-12-17] Piston engines get two clickable boxes: Diesel and Two-stroke. Diesel shifts the powerband to a
  wider, flatter curve (and burns diesel). Two-stroke makes the curve taller: less torque at both edges, a gain in
  the middle. Both may be ticked together (the effects multiply). Curve shape only for now.
- Built (EngineOptions.cs, untested): key `moduleOverhaul.piston` = "diesel=1;two=1". Boxes drawn after the physical
  rows (both pages; hidden for turbines). Battle torque table multiplied per point: diesel y 0 .15 .55 .85 .97 1.0 .98
  .85 0; two-stroke y 0 .03 .18 .5 .85 1.05 1.15 .7 0 (vanilla 0 .05 .3 .65 .85 .95 1 .8 0). The editor's power
  preview still shows the vanilla curve. Fuel each engine needs: diesel box -> Diesel; radial or turbine -> High
  octane; otherwise Gasoline (EngineOptions.FuelOf).

### Fuel types (built 2026-12-17, not tested in game; research-fuel.md)
- FuelTypes.cs. Key `moduleOverhaul.fuel` on FuelTankBlueprint (absent = Gasoline, so every vanilla tank is gasoline).
- Tank panel (FuelTankProperties.DisplayInternalFuelDesignInterface postfix): a "Fuel" section after vanilla's
  Selected / Total: Fuel type dropdown, "<fuel> total: N L" for tanks of the same type, then each engine on the
  vehicle with the fuel it needs (greyed when this tank does not feed it).
- Battle: VehiclePowertrain.EnableBehaviour postfix filters the engine's FuelSystem to tanks of its fuel plus its own
  built-in reserve (SetFuelTanks, active cleared). Wrong-type tanks still leak and burn.
- Fire: vanilla tanks never ignite (the vanilla test can never pass). The mod rolls per hit in the vehicle tick:
  chance = 1.0 x share of the tank's HP lost x fuel factor (gasoline 0.75, high octane 1.25, diesel 0), one fire
  per tank (vanilla latch). Base chance is a config value, not a vanilla number.
- Undo: blueprint undo snapshots are memberwise clones that lose pointer-keyed settings. BlueprintEdit.StartEdit /
  FinishEdit postfixes copy the fuel type, turbine settings and piston options onto the snapshots.
- Not done: the scenario supplies check (MinFuelCapacityCriterion) still counts every tank.
- Undo (2026-12-17): turbine pick, switching a turbine back to Inline / V / Radial (handled by the mod, 6 cylinders,
  not the vanilla layout operation), arrangement, power, the Diesel / Two-stroke boxes and the tank fuel type each
  run inside the editor's NewBlueprintEditFrame, so each is one undo step (snapshots carry the tags, see above).

### Recuperator module and heat rating (built 2026-12-17, untested)
- [User] The recuperator is its own spawnable module: boosts turbine efficiency, lowers its heat rating, buffs power.
  Heat rating is a hidden value for later thermal vision; every engine and every electrical device has one.
- Recuperator.cs: part "Recuperator" (guid ...1c41, 0.90 x 0.55 x 0.45 m, radio clone). The best working
  recuperator's performance k scales: turbine fuel x lerp(1, 0.7, k), torque x lerp(1, 1.1, k), heat x lerp(1, 0.7, k).
  Several do not stack; no link to a particular turbine; no effect on piston engines.
- Heat.cs: rating = kW of waste heat at full load. Engines: peak power from the final battle torque table x waste
  factor (gasoline 2.3, diesel 1.6, turbine 2.6). Electrical devices: rated draw (radio, FCS, traverse motor while
  moving, stabilisers, powered elevation). Api.HeatRating(part), Api.VehicleHeatRating(vehicle). No UI.
- The turbine model no longer has a recuperator block (exhaust collector instead); box 0.8 x 0.75 x 1.3 m coaxial,
  1.3 x 0.75 x 0.75 m transaxial at 1100 kW. Mass still 1 kg/kW pending the turbine data research.
- [User] Power slider is in hp, 150-2,500 hp (stored as kW). Size/mass scale to be fitted from ground-vehicle
  turbine data (research-turbine-data.md, in progress).
- [User] The recuperator's size scales with turbine power. Built: the part is resizable (0.3 x 0.2 x 0.2 to
  2.0 x 1.2 x 1.2 m). Coverage = sum of working recuperator volume x performance / volume the vehicle's turbines
  need (0.15 m3 per 1000 hp, placeholder until the turbine data is in), capped at 1; it scales all three effects.
  Several recuperators now add up. No designer readout of the needed size yet.
- Turbine scale from research-turbine-data.md (13 ground-vehicle turbines; fits +-25 %), P in hp:
  mass 5.2 x P^0.74 kg (no recuperator; 212 kg at 150 hp, 860 kg at 1000, 1690 kg at 2500); box L 0.172 P^0.30 along
  the shaft, W 0.414 P^0.128, H 0.469 P^0.089 (0.77 x 0.79 x 0.73 m at 150 hp, 1.80 x 1.13 x 0.94 m at 2500).
  Coaxial: shaft along the hull; transaxial: the same box turned 90 degrees. Above ~1,675 hp is extrapolation.
- Recuperator needed volume = 0.2 x turbine box volume (0.0265 x P^0.56 m3): 0.13 m3 at 150 hp, 0.32 m3 at 1500 hp,
  0.42 m3 at 2500 hp. Default part 1.0 x 0.6 x 0.55 m (0.33 m3). Real data put a recuperated engine at ~1.15x the
  mass; the part's mass is still the radio's (mod parts have no mass setting yet).
- [User] Mod parts get a mass setting. Built (PartMass.cs): the radio component never sets a mass, so every mod
  part was massless. A VehicleComponent.BuildInternal prefix (0x181FD12C0: virtual Build, then the Rebuilt event)
  writes SetMass(kg, Mechanisms) for mod parts. Config [Part masses], one entry per part (kg at default size;
  resizable parts scale with volume). Defaults: battery 60, FCS 25, powered elevation 45, driver controls 20,
  recuperator 180 (~550 kg/m3, about 15 % of a matching turbine, as in the data), gyro 70, electric stabilisers 40,
  hydraulic 80, Kontakt-1 6, Kontakt-5 20, Blazer 5, custom ERA 6. Untested: that rescaling a part rebuilds it.
- [User] Every engine has a type hook for later sound replacements. Built (EngineSound.cs): each engine behaviour
  gets a sound type key at SetBlueprint: turbine/{transaxial|coaxial}, piston/{gasoline|high-octane|diesel}/
  {four-stroke|two-stroke}/{inline|v|radial} (fuel first: it matters most to the sound). A registry maps keys to
  EngineSoundSet (running loops, idle, start, stop, rev, pitch range, follow-spool); lookup falls back to shorter
  keys (piston/diesel covers every diesel). Engines with nothing registered keep the vanilla sound. The turbine's
  synthesised sounds are now just the two turbine/* registrations. Api: EngineSoundTypes(), EngineSoundType(engine),
  RegisterEngineSound(key, set).
- [User] Engine type hooks on the exhaust effect; diesel, two-stroke and turbine get their own emissions. Built
  (EngineEmission.cs): ExhaustEffects.Update postfix (0x181DABCD0; producer 0x30 is the EngineBehaviour, output
  ExhaustOutputInfo 0x28: Rate 0x10, Speed 0x14, Richness 0x18, LOD 0x1C) reshapes rate and richness by the
  engine's type key (EngineSound keys, shorter-key fallback). ExhaustEffect.EffectUpdate postfix forces the heat
  haze (distortion toggle, vanilla only at LOD 0) on to LOD 1 for types that ask. Only the VFX graph's exposed
  rate, richness and haze are driven: no colour control (the graph exposes none we know of).
  [User 2026-12-20] FIX: vanilla rate (RPM / 0.9 max RPM) and richness (fuel burn fraction) are both 0-1 and the graph
  only ever sees 0-1; plain multipliers pushed rate to 4.5 and gave LESS smoke. Profiles now apply 1-(1-x)^scale
  (stays in 0-1), the puff pushes rate toward 1, verbose log every 2 s per exhaust. Diesel: rate 2.5, richness 3
  (floor 0.55), puff 4 / 3 s / 0.8; diesel two-stroke rate 3, richness 3.5 (floor 0.65). Superseded first attempt:
  diesel rate x1.8, richness x2.8 (floor 0.55), throttle puff sized
  by the relative rate rise (rise / rate, above 0.3/s jitter) that also boosts the rate (PuffRate x2.5 at full),
  clears in ~3 s; diesel two-stroke rate x2.4, richness x3.2 (floor 0.65), stronger puff. Earlier defaults:
  high-octane richness x0.8; diesel richness x1.4 + black puff on throttle-up (clears in ~1.2 s);
  two-stroke rate x1.4 with a constant oily-smoke floor (richness >= 0.35 gasoline, 0.3 high-octane, 0.25 diesel
  with a bigger puff); turbine rate x0.7, richness x0.1 (nearly clear), heat haze. Gasoline four-stroke is vanilla.
  Api: RegisterEngineEmission(key, EmissionProfile{scales, floors, puff, haze, Hook(ExhaustEmission)}).
  Csproj: Sprocket.Exhausts.dll, UnityEngine.VFXModule.dll references.

### Rangefinders (built 2026-12-18, not tested in game)
- Parts: Stereoscopic Rangefinder (1.2 x 0.15 x 0.15 m, no power, no FCS needed) and Laser Rangefinder
  (0.25 x 0.15 x 0.2 m, electric 0.05 kW, needs a working FCS). Rangefinders.cs; config section [Rangefinders].
- Values are the §4c proposals: stereoscopic 3 s / ±2 % of range alone, 2 s / ±1 % with a working FCS; laser 0.5 s / ±5 m.
  Damaged: error ÷ performance (up to ×4). Crew efficiency not applied yet (no crew-efficiency source).
- Api.Rangefinder(vehicle, out type, out delay, out errorFraction, out errorMetres): best working one (usable laser first).
- Ammo mod: RangeFinder.Choose() asks it at each key press; ModuleRangeFinder rounds to 1 m. ManualRangeFinder gets
  the range error (range × (5 % + 10 %/km), nearest 50 m) only when Module Overhaul is present; a re-measure whose true
  range is within 25 m of the last one is exact.
