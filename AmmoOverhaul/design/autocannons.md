# Autocannons: implementation plan

Status: plan agreed 2026-12-16. Fluted barrel clay model approved (8 flutes, 45% of wall depth, plain collars at both ends, built in scratchpad\flutedbarrel). Three-piece box magazine clay model approved 2026-12-16 (1-2 columns, 12° floor plate, three stamped lines per side, bent in game; built in scratchpad\magazines). Drum approved 2026-12-16 (length locked to the round, round cross-section, auto-filled capacity). Three-piece shell tray approved 2026-12-16 (one row, massless). All magazine clay models are approved.

Built 2026-12-16, installed, not yet tested in game:
- Autocannon part and panel (rate of fire with the propellant / recoil-impulse term, recoil, per-group Fixed, fluted barrel drawn on the last group only).
- Magazine part (Magazines.cs, its own GUID, a copy of the ammo rack). Style is chosen in the autocannon panel and saved per shell size. Size is locked and snapped, capacity and mass come from the clay geometry, the body mesh is built in game with a clay colour, and curved variants are bent for necked cases. The rounds are the game's rack shells, moved to their slots.
- Feed (AutocannonFeed.cs). Rounds come straight from the nearest magazine, and CanFire is gated to the rate of fire. Reload is one crew trip to a rack of the wanted type: the vanilla loader rules for the full magazine's mass and size, plus a 2 s change time. On arrival the magazine refills from the racks. A part-used magazine's rounds go back to a rack of their type.
- Battle rack rendering (RackLod.cs, user rule 2026-12-16). Beyond 100 m from the camera, every rack and magazine shows the game's grey box. Closer in, box and drum magazines hide their rounds; shell trays and all other racks show theirs.

- Spare magazines (MagazineSpares.cs, 2026-12-16). When a vehicle has a Magazine for a shell size, every ordinary rack of that size carries whole copies of it: how many fit is the rack box divided by the magazine box on each axis. Capacity is magazines x rounds, one type per rack. Mass is the rounds plus the magazine bodies. The rack draws the magazines and shows "Magazines: N", and in battle it hides each magazine once its rounds are used. A reload takes one magazine's worth of rounds. Autocannons see these racks even when vanilla racks are off in config.
- Magazine bodies use the vehicle's own structure material (the first PlateStructure's exterior material), with box-projected UVs at the plates' measured texel density (user, 2026-12-16). The fluted barrel keeps the cannon's material.

Still open:
- The 3 cm placement rule is measured and shown in the panel ("Magazine gap"), but enforcement is off by default ([Autocannon] "Enforce magazine gap") until the measurement is confirmed in game.
- Every build-order step has a first version. Nothing is tested in game (2026-12-16).

## 1. What the game already gives us (read from the game code, 2026-12-16)

- **The cannon is three components:** `cannon`, `cannonBarrel` and `cannonBreech`. Barrel groups are separate `CannonBarrelSegment` objects, each parented to the previous one. Each group has its own segments, with start thickness, end thickness and length.
- **Loading:** `LoadTask` moves a shell from a rack to `Cannon.LoadPosition`. The stages are pickup, travel, dropoff and prepare.
- **Recoil:** `CannonBehaviour` recoils every transform in `CannonBarrelModel.BarrelTransforms`, which is every barrel group. Vanilla has no fixed-barrel flag. The designer only offers a recoil multiplier.
- **Hooks we can use:**
  - `CannonBlueprint.GetDispersion(range)` for spread.
  - `CannonBlueprint.PropellantVolume` and `ShellLength`.
  - Muzzle flash through `CannonMuzzleFlashEffectsAssemblyStage.PlayEffect`, already patched for launchers.
- **The Launcher shows the route:** a copy of the vanilla cannon part under its own GUID, recognised by part GUID. Its settings are saved with the cannon blueprint. Crew, sights, AI and racks keep working.

## 2. New parts

| Part | Built from | Notes |
|---|---|---|
| **Autocannon** | Copy of the vanilla cannon part, own GUID | Cannon panel gains the autocannon settings (section 4). |
| **Magazine** | New module | Holds complete rounds only. The module takes no damage; the rounds inside do (section 6). |

## 3. Magazine

### 3.1 Types (model swaps automatically)

| Type | Reference | Look | Curved variant |
|---|---|---|---|
| Box | box magazine / M14 / AK | One or two staggered columns, set by thickness (max 2); stamped lines along the middle; angled floor plate | Bent middle (banana curve) |
| Shell tray | Bofors clip | One row only (no double stacking), rims held in a channel with a spring tab per round; three pieces like the box; massless, so only its rounds weigh | Bent middle |
| Drum (approved) | drum | Length locked to the round, diameter scales on both axes together, capacity auto-fills; cylinder, rounds parallel to its axis, feed throat at one side, external ribs, hub and crank on the side plate | none |

- **Straight / Drum button:** in the autocannon's ammunition data.
- **The box is a three-piece assembly**, built the way the game builds engines (front, repeated cylinder segment, end, merged into one mesh with LODs, a shadow mesh and a collision mesh):
  - **Top:** feed lips (single feed for 1 column, double feed for 2), rear catch, front lug, and a cut-down front wall. Fixed size.
  - **Middle:** the stack, built at exactly rows × round pitch, carrying three stamped lines on each side that fade out at their ends. It is the only piece that bends.
  - **Bottom:** follower space and a floor plate angled 12° (deeper at the front). It stays rigid on the end of the middle, square to the last round.
  - **Scaling:**
    - Height sets the rows, snapped to whole rounds.
    - Thickness sets the columns: 1, or 2 staggered at 0.87 of a diameter.
    - The round-length axis is locked to round length plus the walls.
- **The shell tray uses the same logic:**
  - **Pieces:** top end stop, a middle channel that bends and carries a spring tab per round, and a rigid bottom end stop.
  - **Scaling:** height sets the rounds. Thickness never adds a column.
  - **Mass:** the tray has none; only the rounds in it count.
- **Drum scaling:**
  - **Axis along the rounds:** locked to the round's length plus the side plates. The player can't resize it.
  - **The other two axes:** locked together, so the drum always stays round and never squashes.
  - **Capacity:** as the player resizes, the drum fills itself like a vanilla rack. Rings of rounds are packed around the hub out to the wall, and every round that fits is added.
  - **Necked rounds:** same arrangement, packed by their widest point.
- **Necked shells in a straight type:** switch to the curved variant automatically.
- **Curved variants are bent in game.**
  - The game builds the straight magazine at the module's scaled size, split into stack segments (one per 2° of bend). It then bends every vertex around the centre of curvature.
  - The centre sits ahead of the top round. Its radius is rim diameter ÷ wedge, where wedge = (base diameter − shoulder diameter) ÷ body length.
  - The curve comes from the round's taper, not from the module scale, so it never stretches. A longer magazine sweeps a larger angle along the same arc.
  - Rounds are placed rigidly along the bent stack and are not deformed.
- **Necked shells in a drum:** arranged the same as straight cases, only taking more room.

### 3.2 Capacity from scale

- The module's scale is its inside volume. Capacity is how many rounds fit, counted per type from the round's length, rim diameter and neck diameter.
- The panel shows "Capacity: N".
- A magazine too small for one round is flagged, and the cannon can't fire.

### 3.3 Order of use

Each round has a fixed slot index, and the lowest remaining index fires first:

| Type | Order |
|---|---|
| Box | From the feed lips down; two columns alternate |
| Tray | From the feed side across |
| Drum | Outer ring first, around the ring, then inward |

### 3.4 Placement

- No loading zone.
- Exactly one magazine, which must nearly touch the breech. Proposed rule: its box within 3 cm of the breech box.
- A second magazine, or one too far away, gets a designer warning and is not used.

## 4. Autocannon settings (cannon panel, labels only)

- **Desired RPM:** a slider rounded to the nearest 5. Its range is limited by the mechanism (below) and by the round's recoil.
- **Propellant slows the gun (user, 2026-12-16):** recoil impulse = (projectile mass + 1.5 × propellant mass) × muzzle velocity, using the game's own round masses and muzzle velocity (necked cases included). The shortest cycle time is multiplied by (impulse ÷ the impulse of a reference round of the same calibre: 5.5-calibre case at 850 m/s)^0.5. So a longer case, or a faster round, means a lower maximum RPM. The panel shows "Recoil impulse". Config: [Autocannon] gas factor, reference case, reference velocity and exponent.
- **Mechanism, detected:** vanilla recoils every group, so the autocannon panel adds a per-group "Fixed" toggle, saved with our cannon data.

  | Barrel groups | Mechanism | Effect |
  |---|---|---|
  | At least one recoiling (fixed groups don't matter) | Recoiling | Shows a **Recoil** slider (recoil length). Longer recoil keeps accuracy but lowers the maximum RPM. Only recoiling groups animate. |
  | Only fixed | Fixed | High maximum RPM, larger spread that grows with RPM. No recoil animation. |
- **Fluted barrel:** a toggle that swaps the barrel groups to the fluted model and halves barrel mass. It also cools faster (more surface).
- **Ammunition:** two-piece is not offered. Our rod, filler, core and jet sliders still apply. The round's length must fit the magazine.

## 5. Firing, reloading and heat

- **Firing:** the gun holds the trigger. Each shot takes the next round from the magazine at the RPM interval, with no crew trip.
- **Reload:** only when the magazine is empty, or when the ammunition type is swapped.
  - **Spare magazines.** The magazine type never changes in battle and the ammunition belongs to the cannon, so every spare is a copy of the mounted magazine. Ammo racks linked to an autocannon store full spare magazines instead of loose rounds.
  - **Rack capacity:** rack volume divided by the magazine's outer box (drums use their bounding box). The rack panel shows "Magazines: N".
  - **Ammo types:** each spare is filled with one ammunition type, set by the rack's per-type counts. Swapping the ammo type fetches a spare of the new type; the part-used magazine goes back to a rack with its remaining rounds.
  - **Crew task:** one loader trip carrying the magazine. The vanilla loader rules set the trip, scaled by the magazine's mass (rounds plus magazine). Stripping the empty magazine and seating the new one adds a fixed handling time.
  - **Damage:** a spare in a rack is hit the same way as the mounted magazine (section 6).
- **Barrel heat:**
  - Each shot adds heat proportional to the propellant volume. Heat drains by Newton cooling scaled by barrel surface over mass.
  - Fluted barrels heat faster (half the mass) but cool faster.
  - Above a soft limit, spread grows. At the hard limit the gun pauses until it cools to the soft limit.
  - The panel shows the sustained RPM the barrel can hold.

## 6. Ammunition in the magazine is destroyable

- The magazine gets a damage-model collider but no health pool loss.
- When a shell, fragment or spall path crosses the magazine, the slots its path passes through lose their rounds (read from the simulation path, like the shell feed).
- Explosive rounds that are hit can cook off with the existing ammunition-explosion rules, scaled by the number of explosive rounds left.
- Destroyed slots are skipped in the firing order.

## 7. Sound and effects

- **Fire rate goes into `ShellEffects`:** shot events carry the RPM.
- **Above a threshold (proposal: 200 RPM):**
  - The muzzle flash uses a small flash with no per-shot smoke.
  - One smoke emitter per gun scales with the recent fire rate, so smoke doesn't stack and blind everyone.
  - Sounds use short samples with a per-gun voice limit.

## 8. Anything else we need

- **AI:**
  - **Bursts scale with fire rate.** The AI treats a faster gun as a weaker one and puts more rounds on target per burst: burst = max(3, round(RPM / 60 × 1.5 s)), capped by the rounds left in the magazine. Examples: 120 RPM fires 3, 300 RPM fires 8, 600 RPM fires 15.
  - **Pauses** between bursts give time to re-aim, and are stretched when barrel heat passes the soft limit.
  - **Reloads** when empty, and picks ammunition with the magazine-swap cost in mind.
- **HUD:** rounds left and barrel heat on the ammo selection box.
- **Gun sight, rangefinder and lead speed:** these use velocity, so no change.
- **Racks and restock:** carry complete rounds for refills.
- **Vehicle recoil:** add an impulse per shot, scaled with RPM.
- **Old saves:** an autocannon with no saved settings uses defaults (all groups recoil, so it counts as recoiling).
- **Calibre limits:** 20 to 57 mm.
- **Penetration replay and armour overlay:** fire one round, unchanged.

## 9. Decisions (2026-12-16)

1. **Recoil:** an autocannon is the recoiling type if at least one barrel group recoils; otherwise it is fixed.
2. **Reload:** with full spare magazines carried in racks (section 5).
3. **Calibre:** 20 to 57 mm.
4. **AI bursts:** scale with RPM, minimum 3 rounds (section 8).
## 10. Build order

1. Autocannon part and settings.
2. Magazine module with its models, capacity and placement check.
3. Firing and reload.
4. Heat.
5. Destroyable rounds.
6. Effects and sound.
7. AI and HUD.

Every magazine model gets a clay model for approval before any texture work.

## Resumed (user, 2026-12-16): magazine materials, bare heat, AI bursts

Built, installed, not tested in game:
- **Magazine materials (MagazineArt.cs).** HDRP/Lit with base colour, normal and mask (specular) maps, generated in code from layers: metal, paint, scratches, corner wear. Box and drum are black paint; the shell tray is light grey glossy bare metal. Colours and the amount of scratches and wear are config values under [Magazine models]. The hull-colour material is removed.
- **Corner wear.** Magazines.BuildMesh adds a narrow strip (submesh 1) on each face along every sharp edge and open sheet edge, drawn with the edge material.
- **Why config and not a paint layer:** a vehicle has 3 paint jobs (Exterior 0, Powertrain 1, Interior 2), picked by VehicleMaterial.PaintSlot as an array index, and the player can edit only Exterior. Slots 3..13 are never painted.
- **Barrel heat (bare, no visuals).** Per shot: scale x propellant mass / barrel mass (fluted = half mass). Cooling: exponential, time = 30 s x sqrt(cal/20), x 0.36 fluted. Soft limit 1, hard limit 1.5: the gun stops at the hard limit until it is back to 1. Panel row "Sustained fire rate". Log lines on battle start, soft limit, hard limit and resume. Spread above the soft limit: FireInternal takes its direction from the last barrel transform's forward, so that transform is tilted for the call (0 at the soft limit to 0.4 deg at the hard limit) and restored after.
- **AI bursts.** GunnerAI.Step is bracketed with a flag; shots inside it count toward a burst of max(3, round(rpm/60 x 1.5)), then the gate holds the AI for 1 s, or until heat is back to 0.8 when past the soft limit. Player fire is not limited.

Vehicle shader facts, if a painted material is ever wanted: textures _BaseColour, _ARM, _NormalMap, _DPM; paint properties _PaintTexture, _PaintTint, _Saturation, _PaintRoughness, _PaintMetallic, _PaintCondition; a mod material goes through VehicleMaterialConfiguration and VehicleAssetCreation.CreateMaterial(component, factory).- **Destroyable rounds (MagazineDamage.cs).** Prefix on PenetrationSimulation.ApplyFragmentHits: hits on a Magazine or a spare-magazine rack are removed from the fragment hit lists (no health loss), and the fragment's world path is tested against each round's drawn position. Rounds crossed are destroyed in path order while the fragment's damage lasts (toughness 4 x (width / 20 mm)^2 each, the first always). A destroyed explosive round has a 15% chance to call AmmoRackBehaviour.Detonate. Destroyed slots stay empty and are skipped (ObjectArray3D.SetVisualizationCount postfix redraws); a fresh magazine clears them. Blast damage is left to the game.
- **HUD.** The ammo selection overlay shows one line for the player's autocannon, "Magazine N/M     Heat P%", above the ammo boxes or alone when there is one ammo type.- **Fast-fire effects (AutocannonFx.cs).** Above 200 rpm: the vanilla muzzle visual (flash and smoke) plays for at most 6 shots a second per gun, and only the newest 3 gun reports per gun keep sounding. No custom flash, smoke emitter or short samples were made: the mod has no gun-fire sound files, and new particle effects cannot be checked without the game.
- **Vehicle recoil.** Not added: the game already does it. CannonBehaviour.FireInternal raises its Fired event with ProjectileFireEventArgs(projectileID, force, position, kineticEnergy) on every shot, so each autocannon round already pushes the vehicle.
- **Fluted mass (FlutedMassPatch in AutocannonFx.cs).** Postfix on CannonBlueprint.RecalculatePhysicalValues takes half the last barrel group's mass off the cannon (its share of the barrel by steel volume).
- **Magazine gap.** AutocannonFeed.GapMetres: box-to-box distance between the breech's meshes and the magazine body, in the breech's frame.
- **AI and the magazine-swap cost.** An AI autocannon gives up a part-used magazine for another type only after it has wanted that type for at least as long as the magazine change takes ([Autocannon] "AI magazine swap patience", a multiple of that time). The player's swaps are immediate. `AiAmmoApi` version 3 adds `SwitchSeconds(task, label)` and `MagazineRounds(task)` so the AI Overhaul can weigh the cost itself.
- **No loading position (user, 2026-12-16).** Autocannons are exempt from the loading-position rule and have no loading zone; the magazine will get its own requirements (not specified yet).
## Ammo box and belt (user, 2026-12-29)

Rules from the user:
- An ammo box feeds an autocannon through a belt drawn from the box to the gun. Rounds are fitted along the belt; the last one lies along the bore.
- The belt may meet the gun from ANY side (diagonally, underneath, from above): cannons cannot be rolled in the game, so there is no fixed feed port. Only the rounds have to line up.
- Quarter and half turns are possible, but harder as rounds grow in length and diameter.
- A belt cannot clip armour, another part, another belt or itself.
- Two boxes may feed one gun, one from each side. With different ammunition in them the player swaps between them freely, with no reload time, until that box is empty.
- The ammunition in a box is a repeating belt: 1 AP and 2 HE make a repeating three-round pattern.
- The box follows the magazine logic: two axes resize, the third is fixed (the round's length).

Built (not in the game yet):
- `BeltPath.cs`: the solver. Rounds one pitch apart (1.12 x rim diameter). Per link: wrap 30 deg; sideways bend until the noses close by a quarter diameter; twist until the ends step 0.6 diameter apart (twist goes where the belt runs straight). `SolveAround` tries every 10 deg round the bore and several curves, and keeps the shortest belt inside the limits; `Space` holds what it must clear (a callback for the vehicle, and the belts already drawn). Reasons: belt turn too tight, belt bends sideways too sharply, belt twists too sharply, ammo box too close to the gun, belt blocked.
- Check sheet: `Prerender belt` -> design\belt-paths.png.

My plan, not yet confirmed by the user: the box is a fourth Magazine style ("Ammo box"), not held to the breech-gap rule; its pattern comes from the per-type counts the racks already have (RackMix).

### In the game (built 2026-12-29, not yet tested in game)

- Magazine style 3, "Ammo box" (`MagazineStyle.Belt`). Rounds lie across the box (x, fixed to the round's length); z sets the rounds per layer, y the layers. Open top, low front wall.
- User: the belt always leaves the box forward (+z); the player turns the box to send it elsewhere; the belt cannot be grabbed. Tilt the box up and the belt reaches the top of the breech; it may cross over the breech to enter the far side.
- `AmmoBelts.cs`: finds the nearest autocannon of the box's shell size, solves in the breech's frame, draws copies of the box's round models plus two link plates per joint. Designer: full search with clearance (Physics.OverlapCapsule; the box's and the breech's own colliders ignored), again whenever the box or gun moves and once a second. Battle: one full search without clearance at spawn (that verdict stands), then the same arrival angle re-solved at up to 10 Hz while the gun moves (config "Belt follows the gun in battle"; user: if too costly, draw once and leave it).
- A box feeds only through a belt that fits (`AmmoBelts.Feeds`); the magazine gap rule does not apply to it. Panel row "Belt".
- Two boxes: `AutocannonFeed.PickBox` turns to the box holding the wanted type at once, no reload, while it has rounds.
- Belt pattern: the box's loadout sliders are rounds per repeat (`RackMix.Seq`): main type first, then the others.
- Elevation (user, 2026-12-29: pre-check the whole range and warn; if the player goes ahead, the gun is limited the way the loading angle limits it): `AmmoBelts.Range` steps outward from rest until the belt no longer fits; the panel row adds "gun held to A to B deg"; the verdict (fits, angle, round direction, range) is saved with the rack (`ammoOverhaulBelt`); in battle `LoadingPosition.SetLimit` holds the elevation target to that range during the axis update. Traverse (user, 2026-12-29: must be checked) is swept the same way: the mount's own azimuth, and the turret ring when the box and the gun are not carried by the same ring (`AmmoBelts.Rings`); limits go on `azimuthHandle` and the turret's `physicsHandle`. During any sweep, what moves with the gun (barrel, mantlet, the turret's own parts) is not an obstacle: the user's gameplay decision. Unverified: the sign of the sweep angle against the game's axis angle.
- Not done: the belt's rounds are not part of the stock; preview sheet still shows the old box (belt out of the top).

### Ammo box model (approved by user, 2026-12-29)

Sheet: design/ammo-box.png. Rectangular body on the drum's parts: closed lid with a rim, two hinges on the far side from the feed mouth, no lid bolts, no lid handle. A folding handle lying flat in a rectangular pocket on each long face (the other pair when the long ones are too low; none on a box too low for either). One diagonal pressed line in each half of every side panel, mirrored across the handle. Rounds are hidden in battle, as for the drum.
