# Bustle autoloader (2026-12-21)

Reference: Type 90 / Type 10 bustle loader cutaway (user's diagram): ammo holders on a lateral-feed belt, loading
guide in the front plate, loading tray to the breech, motor unit, lateral feed gearbox, controller, empty-case sensor.

## User rules

- Its own spawnable part (later autoloader types each get their own). Resized freely in all three axes like an
  ammo rack.
- Complete rounds, nose forward, each in a holder linked on a belt. The belt is an oblong loop: straight top and
  bottom runs, round ends whose radius follows the height the player gives the box. It turns either way (the short way)
  to bring the chosen round to the station.
- A chain rammer pushes the round into the breech, angling itself the way the carousel's does. If the gun's breech is
  above or below the rammer, the gun moves to the loading angle before loading begins.
- Cycle: just under 4 s when the wanted round is next or one holder over, with the gun already at the loading angle.
  Further rounds take longer by the holders passed.
- The breech must sit far enough away that its recoil hits neither the rack nor the rammer.
- No side plates: the mechanism stays visible; the player adds plates for protection.
- Requires bag charges, like every autoloader (complete rounds with bag charges in the belt).

## Design (Models/BustleModel.cs, preview Prerender/BustleAnim.cs)

- Origin: front plate, floor, centre; x across, y up, z to the rear. Rounds lie along z, nose at the front plate.
- Open frame: floor, front plate (loading opening), corner posts, top rails, rear crossbeam for the drive and shafts.
- Clearance follows the shape: the player sizes only the belt box (length = round + 6.5 cm behind the base for the
  ram head and crossbeam). The rammer housing (0.12 x 0.15 x 0.2 m at the station), the gearbox and motor (behind the
  right shaft) and the controller (behind the left shaft) stand out behind it, each with its own clearance box
  (BustleModel.Info.Protrusions), so bustle armour can follow them.
- Loop: radius R = inner height / 2 - pitch / 2; straight runs 2·Cx = inner width - pitch - 2R. Pitch = case body
  width + 3 cm. Rounds = floor(perimeter / pitch), spaced evenly. Station: bottom run, centre (the ramming line).
- Sprocket shafts at the loop's end centres, two chains (projectile and case cradles), two links per holder.
- Drive: lateral feed gearbox and motor behind the right shaft; controller behind the left one; empty-case
  sensor housing beside the guide.
- Rammer: folding chain housed behind the station; one stroke for the complete round.
- Loading tray: hinged at the guide; stowed standing up against the front plate; swings down to the bore angle
  while the belt indexes, back up once the rammer is home (the gun may fire only then).
- Gun angle: the bore must pass through the tray hinge on the ramming line; the gun holds that angle (Ammo Overhaul
  LoadingPosition, as the carousel) and the tray and rammer tilt to it.

## Timing (preview constants, to share with the plugin)

Start 0.2 s; belt 0.45 s per holder passed; settle 0.15 s; tray stow 0.45 s. Ram and retract scale with the stroke
(round length + nose gap + guide + tray to the breech): ram 0.3 s + stroke / 1.66 m/s, retract 0.2 s + stroke / 2.13 m/s.
120 x 570 (0.93 m round, 1.44 m stroke), aligned gun, next holder: rammed at 1.97 s, ready to fire at 3.29 s.

## Validity (to build)

- No loop fits (box too low for the turn radius, narrower than tall) or the box too short for round + rammer.
- Not on the gun's turret; gun has no round.
- Station off the bore sideways (> 0.15 m).
- Loading angle outside the gun's elevation limits, or steeper than the tray allows.
- Breech too close: gap from the guide to the breech face < recoil + 5 cm + stowed tray thickness. Recoil from
  CannonBehaviour.RecoilAmplitude in battle; designer estimate max(0.25 m, 2.8 calibres).
- Breech too far: tray longer than its limit (0.7 m, to decide).
- Armour clipping: the tray's swing and the ram corridor to the breech.

## Implementation (game part)

- Part: `moAutoloaderBustle`, "Bustle Autoloader", ModuleKind.BustleAutoloader, Ammunition folder. Default 1.6 x 0.42 x 1.05 m; min 0.4 x 0.2 x 0.4, max 3.2 x 1.2 x 2.6. 350 kg empty plus the loaded rounds.
- Files: `BustleModel.cs` (geometry, shared with Prerender), `BustleRules.cs` (pure checks and timing), `BustleRig.cs` (baked model split into moving parts), `BustleLook.cs` (designer evaluation, clearance boxes, bake, battle feed, animation, validation, panel).
- Frame: the part's +z faces the gun; the model (front plate at z = 0, rounds toward +z) sits under a child turned 180 degrees about y at z = L/2.
- Clearance: four boxes. One is the box itself; the others are the rammer housing, the drive and the controller standing out behind it. No box for the tray: armour in the tray swing and the corridor to the breech is checked by raycasts instead ("armour in the way").
- Gun pivot: the laying drive's trunnions when available, else the gun's origin. The log line "Bustle autoloader: ..." says which was used.
- Battle: AutoloaderFeed with LoadAngle = the loading angle, and GunBy = the time the ram starts. The feed's clock holds there until the gun is in position. The gun may fire after retract plus tray stow. The belt takes the nearest round of the wanted type either way round, and its offset persists between cycles.
- Bake: `Bake.Autoloader` finishes, 2048 atlas. The key holds the calibre, projectile, charge, box size in cm and tray length in cm.

## Telescoping tray (breech gap up to 1.6 m)

- The breech gap may run from recoil + 0.05 + 0.05 m (the stowed tray's nested thickness) up to 1.6 m. A longer gap means a longer ram stroke, which costs about 1.07 s per metre.
- Tray: one trough up to 0.5 m. Beyond that, 2 to 4 nested stages of about 0.42 m each, with 0.06 m of overlap. Each later stage sits 12 mm lower and wider than the one before it and slides back under stage 0 to stow. The stowed stack stands one stage long, plus 15 mm.
- Cycle: the tray swings down stowed, then runs out at 2.5 m/s. It runs back in after the retract and before it folds up. Ram start = Start + max(index, fold + run-out) + settle.
- Front wall: the stowed tray stands StowRise = 0.2·pitch + 0.024 m toward the plate. Its walls reach 0.4·half-pitch above the floor, and the stops sit on top. The guide is StowRise + 0.035 m long, and the guide channel starts behind the stowed tray. The hinge knuckle sits on brackets outside the widest stage, and the empty-case sensor's junction is on the plate.
- Armour check: the swing box (stowed height, one stage long), plus a corridor tilted to the loading angle from the hinge to the breech.
- Checks:
  - `Prerender ... baked bustlecheck` poses every stage through the swing and the run-out, at -10, 0 and +10 degrees, and tests the triangles against the fixed frame.
  - The ram-path sweep confirms the round clears the hinge knuckle and the guide floor at every angle.

## Large rounds and the loading angle limit

- Floors: the guide and tray floors sit a fixed 8 mm under the case at any calibre (FloorAt). The plate opening is half the pitch plus 14 mm around the ramming line, which also takes in the guide channel.
- Station spacing:
  - Both cradles of a holder take the case, because the whole round passes through them when rammed.
  - The back plate sits CradleGap = 20 mm above the case, with the chain line above that: Inner = case radius + 0.036 m.
  - The loop also needs a sprocket of at least 25 mm (Chain >= MinSprocket).
  - The ram head and the rammer chain are sized to the round.
  - The default box height is 0.45 m.
- Loading angle limit (cached in memory by round length and pitch in mm), scaled by round length: a round crossing a bent tray lifts inside the box. On a rising tray it bridges the valley; on a drooping tray it tips over the edge. MaxTilt is the steepest angle, up to 10 degrees, at which the lift stays within CradleGap - 4 mm. It works out to about 8.7 degrees for 40 x 300, 5.1 for 57 x 550, 3.9 for 120 x 570, 3.1 for 152 x 700 and 2.1 for 250 x 1000.
- `bustlecheck` also sweeps the round itself through the whole ram, at level and at both maxima, against every holder, link, tray stage and frame part. At 1.6 times the maximum it reports clips.
