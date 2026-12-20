# Project 1: M26 Pershing running gear

Started 2026-12-19. The first Track Expansion set: the **T80E1 track**, the **road wheel**, the **return roller** and
the **drive sprocket** of the M26 Pershing. Everything follows `style-guide.md` (round, symmetrical, uniform;
full PBR; grime from AO). Reference photos: `reference\m26\` (more to come from the user).


## Real sizes

Sources: AFV Database M26 data page and gallery captions (citing TM 9-735), a Missing-Lynx forum post quoting
Hunnicutt, and measurement off photo 10 (the side-on model, wheels at the same depth).

| Item | Figure | Source |
|---|---|---|
| T80E1 track | 23 in = **584 mm** wide, 6 in = **152.4 mm** pitch, 82 shoes per side; centre guide, double pin, rubber and steel | AFV Database data page |
| Ground contact | 151.5 in left, 155.5 in right; tread 110 in | AFV Database |
| Road wheel tyre | **660 mm** (26 in) outside diameter when new; rubber 1.5 in = 38 mm thick, so the steel rim is 584 mm | AFV Database gallery (TM 9-735). The page prints "1.3cm", a conversion slip: 1.5 in is 3.8 cm |
| Road wheel width | **152 mm** (6 in) per disc | Hunnicutt, quoted second-hand on Missing-Lynx; to confirm if a better source turns up |
| Road wheels | 6 dual stations per side, torsion bar | AFV Database |
| Return roller | **356 mm** (14 in) tyre diameter; 5 dual per side | AFV Database gives 14 in for the T25E1; photo 10 measures the M26 roller at 0.55 of the road wheel = 14.2 in, so the same |
| Return roller width | not published; taken from the photos when modelled | |
| Drive sprocket | rear, 13 teeth per ring, two rings | AFV Database; photos 07, 08 |
| Sprocket pitch circle | 152.4 / sin(180°/13) = **636.9 mm** | follows from the pitch and teeth |
| Idler (not in this set) | about the road wheel size (photo 10) | photo |

Bolt counts (confirmed by the user, 2026-12-19): road wheel **10 nuts** on the outer ring and a domed hub
cap with **6 nuts**; the return roller has the same pattern, smaller.

## The T80E1 track, and the faked double pin

The real track is double pin. Each shoe carries **two pins**, one at its front and one at its rear. **Connectors**
join one shoe's rear pin to the next shoe's front pin:
- two **end connectors**, one at each outer edge, each held by a wedge bolt;
- one **centre guide connector** with the pair of guide horns (photo 02: the horns sit over the joint between
  shoes, not on the shoe).

So a real track bends at both pins. The game's belt bends at only one point per link.

**User's decision (2026-12-19):** fake it. The **outer pin is the hinge** that joins one link to the next; the
**inner pin is fixed**. My reading, to confirm: one game link is
- one shoe with both its pins, plus
- the three connectors that hang off its rear pin.

The connectors are rigid with that shoe on its rear (inner) pin. They reach forward to the next shoe's front
(outer) pin, which is the game's hinge. Since the connector eyes sit on the hinge pin's axis, the next link
swings about the right point and the connector always lines up with it. The only cheat is that the shoe never
bends against its own connectors.

What this means for the part file and the mesh:
- `pitch` = **152.4 mm**, the distance from one shoe's front pin to the next shoe's front pin. The two hinge
  points of a link are its own front pin and the next shoe's front pin.
- `length` = the full mesh length along the belt, from the front of the shoe to the tip of the connectors.
  It is longer than `pitch`, as on the vanilla Sherman link (length 356, pitch 250, also double pin).
- `pinHeight` = the pin axis above the link's inner face; `thickness` = the full depth, guide horns included
  where the game expects it; `toothLength` = the guide horn height. All three are read off the finished mesh
  and checked against how the vanilla Sherman link fills its numbers.
- **Not mirrored:** the T80E1 is symmetrical across the belt, so the same mesh serves both sides with no swap.
- **Mesh frame (settled 2026-12-19, research-link-frame.md):** origin midway between the two hinge pins and on the
  running face (y = 0); +Y towards the ground, guide horns at -Y; +Z along the belt. The game pivots neighbouring
  links at the running-face corners, not at the pins, so anything at the pin opens by about pinHeight x pitch / R
  round a wheel (about 19 mm for our 40 mm pinHeight on the sprocket). **The user accepts the gap (2026-12-19).**
- **Structure (user, 2026-12-19):** the shoe is two separate pads, each with one half of the chevron grouser,
  joined only by the pins. The guide teeth are on the centre connector: two triangular teeth in line along the
  belt with a bolt between them; each pad's half-chevron runs straight for 40 mm at both ends. Built:
  m26-t80e1.png. **Approved by the user, 2026-12-19** (1,948 triangles).
- (old note) where the game puts the hinge relative to the mesh origin was to be measured on the
  vanilla Sherman link mesh. This must be settled before the link is built.

Look (photos 02, 06):
- **Inner face:** two flat road-wheel paths either side of the centre connector. AFV Database lists the T80E1
  as "rubber and steel" (M46 page: "rubber backed steel"); the dark textured pads in photo 02 read as the rubber,
  so the road-wheel paths are a rubber finish, the rest steel.
- **Outer edges:** dog-bone end connectors with two pin eyes and a central wedge bolt and nut.
- **Ground face** (photos 01, 09): a raised **chevron grouser** across each shoe. The chevron is symmetrical
  about the belt centre line, so the mesh stays mirror-symmetric across the width. It points one way along the
  belt; both tracks point the same way, as on the real tank, which matches the game drawing the link unmirrored.
- **Finish:** bare cast steel, unpainted (DPM blue 0). Polished where the wheels run and on the guide horn
  faces; rusted or dark elsewhere, per the style guide's link rules.

## Road wheel

Photos 05 and 06:
- Deep pressed dish, a rubber tyre, a ring of **wheel nuts**, and a domed hub cap with its own small ring of
  nuts. Nut counts are to be confirmed from close photos. All bolt counts and every other repeat on the wheel
  set the segment count (a multiple of each).
- **Dual wheels:** the game builds a station's pair from one wheel mesh. A road wheel has a per-axle count and a
  spacing (`WheelArray`: `RoadWheelSpacing`, `GetAxleLength(width, spacing, perAxle, …)`). So we model **one
  disc with one tyre**, and the guide horns run in the gap the spacing leaves.
- **The game turns the second disc of a pair around** (user, 2026-12-19), so the pair sits back to back as on the
  real M26 with no extra work.

## Return roller

Photo 04:
- Pressed disc with a rubber tyre, an outer ring of bolts and a domed centre cap with a small nut ring.
- **Split pair** (user, 2026-12-19): the guide horns run between the two discs. Modelled as one disc with one
  tyre, paired by the game like the road wheels.
- Counts to confirm.

## Drive sprocket

Photos 03, 07, 08:
- Two toothed rings bolted to the flanges of a hub drum. Each ring has **13 teeth** and a round lightening hole
  in each tooth root, and the ring bolts sit on a circle. The hub has a large central hex nut on a bolt circle.
- **Bolt counts follow the teeth** (user, 2026-12-19): if a ring needs 13 bolts, it gets 13, so the whole ring is
  13-fold. The teeth must be evenly spaced: every tooth is an exact rotated copy at 360°/13. The segment count is
  a multiple of 13 (104 or 156), and `Check` runs 13-fold. The hub may carry its own count (e.g. 12 nuts); each
  ring is then checked on its own repeat and the segment count is a multiple of both.
- `toothed: true`. Teeth line up with the pins is not required (user, 2026-12-19).
- Photo 03 is an M46 sprocket. The M26's is to be checked against photos 07 and 08 before borrowing details from
  it.

## Order of work

1. Settle the counts and sizes above from the user's photos.
2. Measure the vanilla Sherman link: its hinge position against its mesh origin, and how its `length`,
   `pinHeight` and `toothLength` relate to its mesh.
3. Build in this order: road wheel (it proves the wheel mesh hook), sprocket, return roller, then the T80E1 link
   (it proves the belt hook). Each part passes `Check` and gets a preview sheet before its maps are baked.

## Progress

- **Road wheel: shape approved by the user (2026-12-19).** `Models\M26.cs` `RoadWheel()`, sheet `m26-roadwheel.png`,
  28,464 triangles, passes `Check` (660 x 152 mm, 2-fold). Shape, as settled over several rounds with the user:
  - two steps down from the rim lip (16 mm each, user) into a straight, steep conical cup wall;
  - a hard-edged bevel into a flat bottom only just wider than the 10 wheel nuts (r 128 mm);
  - a sharp 10 mm step down into a round recess (r 100 mm);
  - a round hub (128 mm across) with six bolt bulges reaching r 92 mm, a bevelled groove right round near the
    top (the removable cap's joint), the bulges ending in flat seats for the six cap bolts, and a domed cap.
  Not yet baked or wired into the game.
- **Return roller: approved by the user (2026-12-19).** `Models\M26.cs` `ReturnRoller()`, sheet
  `m26-returnroller.png`, 28,464 triangles, 356 x 152 mm (the road wheel's width, user). Built from the road
  wheel: tyre, rim and steps scaled across the face only; the middle inside the bevel (bottom, nuts, recess,
  hub, cap) scaled evenly and lifted so the cap clears the lip as on the road wheel; the cup wall sheared to
  join them. Same triangle budget as a road wheel (user; style guide updated).

- **Sprocket (user, 2026-12-19):** a rebuild to the 1/35 Cults3D model "M26 Pershing tank sprockets" (renders sent by the user). Plain tooth plates, no cuts, bolted to hub flanges; rolled cup and windowed cage at the outer end; double flange; bulging drum. Assembled form only. **Then the user preferred the first version and it was restored** (two 13-tooth rings, round holes under the gaps, bolts under the teeth, double-flanged drum, windowed barrel; 36,840 triangles).
- **Sprocket plates (user, 2026-12-19):** M46-style teeth; U-shaped cuts open at the bore, one under each gap, between the bolts (no round holes).
- **Plate mounting (user, 2026-12-19):** each plate sits on top of a flange (not flush with the hub), bolted close to its bore so the bolts catch the flange; the flange shows in the bore and the cuts.
- **Tooth gaps (user, 2026-12-19):** cut with circular marks only, overlapping into a lobed shape: deep round bottom, side lobes, mouth lobes at the tips (GapMarks in M26Sprocket.cs).
- **Texture bake (2026-12-19), first pass:** `Prerender trackbake <wheel|roller|sprocket|link|all>` (Prerender\TrackBake.cs) unwraps each part
  and bakes the four vanilla maps with the Module Overhaul baker. Sub 0 tank paint (wear order: edges, bolt heads, tooth
  tips), 1 the shared rubber (Rubber.Sample through the baker's new Finish.Surface hook; the running face gets the tread
  values), 2 bare track steel. Atlases: wheel, roller, sprocket 2048; link 1024. Unrolled bands are cut into 16 sectors
  so the strips pack. The return roller keeps the road wheel's uv: its rubber grain scales down with it (user
  choice, 2026-12-19; same colour and finish). Review sheets in design\bake. Still open: how the plugin loads the maps (ship PNGs vs bake at load).
- **Sprocket tooth wear (user, 2026-12-19): aggressive.** The tooth edges (flanks, gap bottoms, tips) wear through first,
  fading over 45 mm into the plate faces, and the rubbed steel is polished bright rather than dull (TrackBake.ToothWear
  through the baker's Finish.WearBoost hook).
- **Track steel (user, 2026-12-19):** bare, never takes the vehicle paint or camo (TrackBake: sub 2, TrackSteel).

## LODs (2026-12-20)

Lower LODs are the same designs built with fewer segments, so they stay perfectly round, symmetric and uniform:

| Part | LOD 0 | LOD 1 | LOD 2 |
|---|---|---|---|
| Road wheel | 240 segments, 28,464 tris | 120 light, 10,728 | 60 light, 5,508 |
| Return roller | removed (2026-12-20) | | |
| Drive sprocket | 156 segments, 64 samples per tooth, 37,620 | 78 / 20 light, 11,184 | 78 / 8 light, 8,688 |
| Track link | 1,948 | light (one step per round, 8-sided pins), 692 | |

- "Light" drops washers and stud ends and uses fewer steps on shoulders and cuts.
- Every LOD uses LOD 0's atlas: each lower-LOD triangle finds the LOD 0 triangle under it and goes through that chart
  (`TrackBake.Transfer`, `Bake.Charts`). The bake's band sectors fall on segment edges at every LOD (wheels 20,
  sprocket 13), so a band never crosses a chart cut.
- The shadow proxy is the lightest LOD. Review sheets: `design\bake\<part>-lods.png`.

## Return roller removed (2026-12-20)

The user dropped the M26 return roller: in game it was too close to the road wheel to be worth a part. Its model,
bake, assets and part definition (GUID ...4a02) are gone; vehicles that used it lose that part. The set is now the
road wheel, the drive sprocket and the T80E1 track. The roller notes above are kept as history.
