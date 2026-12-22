# Autoloader (2026-12-21)

## User rules

- Two carousel parts: T-72 (cassette lift, two ram strokes) and T-64 (L cassette, telescoping arm on a low mount, one
  stroke). Motion and models approved; textured with Soviet interior blue-green on the fixed frame.
- The radius is free. The carousel holds however many rounds fit for the linked gun's round; if none fit it is
  invalid, never resized.
- Faster than a crew loader, own magazine, needs FCS and power. Must sit on the same turret as its gun.
- Every autoloader requires bag charges (Ammo Overhaul's per-gun "Bag charge" setting); otherwise invalid: "gun needs
  bag charges".
- Everything follows the player's gun, turret ring and placement; anything the mechanism cannot do makes the part
  invalid. Listed by the user: breech too far, breech too close, armour clipping.
- Below the turret ring the whole cycle stays inside the part's cylinder; above it the round may stand out behind the
  breech. T-64 charge swings as soon as the ring allows; the roof needed follows from that.
- Loadout panel: per-ammo-type counts (slider or typed). Applies to carousels, Ammo Overhaul magazines and ammo racks,
  not charge racks. Even spread in carousels and magazines; vertical columns where possible in racks.

## Split

- ModuleOverhaul: the part (radio-based like every module part, `ModuleKind.Autoloader`, GUID per variant), the baked
  mechanism look and its animation, validity (`AutoloaderRules.Check` + game checks), power and FCS gating, mass.
- Ammo Overhaul: a public `AutoloaderApi` (round geometry per cannon, ammo types, loadout storage on the cannon
  blueprint, the LoadTask seam the autoloader feeds, the loading position, rack round art). Mixed-type rack and
  magazine loadouts live entirely in Ammo Overhaul.

## Validity (designer, as blueprint validation issues)

From `AutoloaderRules.Check` (pure geometry, shared with the preview):
no rounds fit / wider than the turret ring / carousel above the ring / breech off the ram line (> 0.15 m beside the
axis) / breech too close (nose would be inside the breech) / breech too far (> 0.35 m gap) / breech too low (T-64: the
unfolded charge must clear the ring; T-72: the lifted cassette must) / breech too high (T-64 arm reach).
Game checks: no gun of this calibre on the same turret; armour clipping (the cylinder below the ring, and the swept
round, lift and rammer above it, raycast against the vehicle's plates).

## Stages

1. Ammo Overhaul `AutoloaderApi`: round geometry and ammo types for a cannon (designer and battle).
2. ModuleOverhaul part: definition, resizable radius, look rebuilt per (variant, round, radius, lift), validity.
3. Loadout storage and panel (carousel on the cannon blueprint; racks and magazines on the rack blueprint).
4. Battle: the autoloader as the cannon's load source (its own stock, timed by the animation), loading position,
   power/FCS gating, the animation, damage.
5. Mixed-type racks and magazines in battle (per-type counts, models per element).
   Built (AmmoOverhaul RackMix.cs, RackMixPanel.cs; untested in game): the rack's Ammo type fills what the added types
   leave; mix saved as "ammoOverhaulMix" on the rack blueprint; racks sized for the longest round, mass averaged; art fills
   vertical columns per type (main first), magazines spread evenly; in battle the rack switches its game type to the
   wanted type before a take, magazines fire the even spread, restock leaves mixed racks alone, an emptied magazine
   refilled from spares is single-type again.

## Status

- 2026-12-21: models, animation previews, textures, `AutoloaderRules` done.
- 2026-12-21: stages 1 and 2 built and deployed, NOT tested in game. Ammo Overhaul `AutoloaderApi` (RoundOf,
  ProjectileLength, RoundMass, Get/SetLoadout saved as "ammoOverhaulCarousel" on CannonBlueprint). ModuleOverhaul:
  parts moAutoloaderT72 (…1ca0) / moAutoloaderT64 (…1ca1, hidden, Model dropdown), Ammunition folder, x/z scale = diameter
  (0.8–3.6 m), y fixed; AutoloaderLook (finds the ring: the TraverseMotor whose ControlledTransform carries the part, or
  on the hull the ring above it, centred within 5 cm; the gun on that ring nearest the axis; breech frame from
  CannonBreech.transform, station = behind the breech), rebakes per (variant, round, radius, lift) after 0.4 s settle,
  turns the look to face the gun, three crossing required-space boxes for the cylinder; validation issues
  "Autoloader: …"; panel (gun, rounds, roof, reach, issues, loadout sliders + Add dropdown). Logs one "Autoloader:"
  line per change with the measured ring, breech and issues.
- Not done: mass from rounds, armour clipping raycasts, required space above the ring, rounds drawn in the seats,
  stages 4 and 5. Also fixed: smoke launchers, extinguishers and radiators no longer act as radios.
- Names (user): the T-72 type is "AZ carousel", the T-64 type "MZ carousel" (Model dropdown and log).
- 2026-12-21: stage 4 (battle, without animation) built and deployed, NOT tested. Ammo Overhaul `AutoloaderFeed`
  (AutoloaderApi.Attach): a LoadTask.UpdateRequest prefix runs the cycle; one `new AmmoRackBehaviour(...)` per type as
  the gun's IAmmoSource (type id from IProjectileTypeRegister.Instance.GetID(entry guid); a type not registered in the
  battle is skipped with a warning); fixed loading angle 0 deg via LoadingPosition.Hold(arcs); carousel stock counts in
  AmmoSelect.Stock; a type not carried, or a loader not working, falls to the crew. Hand loading with a non-working
  autoloader: crew handling speed halved (user rule: 2x load time on top of the walk). ModuleOverhaul: layout frozen at
  spawn; seats spread evenly; cycle = wait for return + (0.2 s + half a turn per s + ram 3.2 s T-72 / 1.92 s T-64) /
  performance; return 1.5 / 1.76 s; working = part alive + power + FCS; 3 kW while cycling; mass 400 kg at 2 m (by area)
  + rounds. "Place autoloader" button on the traverse ring panel (basket floor, bottom segment diameter, parented to
  the turret, one undo).
- 2026-12-21: in-battle animation and refill built and deployed, NOT tested. AutoloaderRig splits the bake (BuildRig with
  target Split marks "cas<i>" / "hol<i>") into static, carousel, tray, holder, arm, mid, slide, chain, carriage; the
  active seat's triangles move to the tray each cycle; poses from the preview timeline (mechanism starts at 1.2 s;
  MZ swing from the rules plan); ram and return times now come from the rig. Rounds: AutoloaderApi.SpawnPiece (rack art,
  projectile or charge) in every filled seat (designer shows the loadout spread) and riding the tray/holder until rammed.
  Refill (user rule): an intact autoloader restocks itself from the racks towards its loadout while the gun is loaded and
  idle, no loader or power needed, at 2x the restock time (AutoloaderFeeds.RefillFactor).
- 2026-12-21: armour clipping built and deployed, NOT tested: rays both ways along a grid through the station corridor
  (x ±max(charge/2+8 cm, 20 cm); y carousel top to the roof needed; z round nose to the rammer housing; below the ring
  held inside the cylinder) against plate layers (mask bits 1 and 2: PlateStructure, Interior; a guess), issue "armour
  in the way", hit logged in the "Autoloader:" line. Cylinder space boxes now inscribed (15/45/75 deg corners).

## Caches

- The MZ carousel's charge swing plan (AutoloaderRules.PlanSwing) is cached in memory. The key is the calibre, case length, case diameter, carousel radius, hinge position, ram line and ring height, each to 0.1 mm. A miss costs 0.5 to 2 ms and a hit about 1 microsecond. `Prerender ... baked swingcache` checks that cached plans equal a fresh search.
