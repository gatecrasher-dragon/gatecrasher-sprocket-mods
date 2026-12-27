# M2 Bradley

References: design\reference\bradley (user's clay render, running-gear photo).

## Road wheel

| Item | Size | Source |
|---|---|---|
| Rim | 22 in (559 mm) OD, 10 nuts on a 6.562 in (166.7 mm) circle | Titan military wheel brochure |
| Over the rubber | 610 mm (24 in) | estimate from the photo |
| One disc of the pair | 140 mm wide | estimate |

- **Form (user, 2026-12-22, resin ref, rim photo):** one stamped sheet, all smoothly curved. A deep cup with a flat back. The cup wall rolls outward smoothly to the rim, then the sheet curls back over toward the axle as an inward lip (the flange), its underside overhanging the cup. On the flat bottom a pressed ring swells out 24 mm and back in one smooth cosine curve between the nuts and the wall (r 98 to 176 mm, user: taller, less angular); the nuts and hub cap sit straight on the flat bottom (user: no raised seat). Behind, a plain flat disc and the rim's rounded skirt.
- **Rubber (user, 2026-12-22):** the rubber band is never thinner than the steel lip. The rim sits 26 mm lower and the lip curls 6 mm less: about 47 mm of rubber and 39 mm of lip show face-on.
- **Hub:** a round cap with a rounded crown, 6 screws on its shoulder, and a centre dimple.
- **Model:** `Models\Bradley.cs`. The profiles are Catmull-Rom curves, so every bend is smooth.

## Bake and part (2026-12-22)

- **Bake:** approved by the user. 2048 atlas; LODs 147,348 / 33,108 / 17,868 triangles; sheets in design\tracks\bake.
- **Part:** teBradleyRoadWheel, "M2 Bradley Road Wheel", 610 Ã— 140 mm, asset bradley-road-wheel.

## Track, sprocket and idler (started 2026-12-23)

The user chose two tracks: **T157I "Bigfoot"** (single pin) and **T161** (double pin). Sizes below are from web
sources; anything marked *est.* is a guess from photos and needs the user's review.

| Part | Size | From |
|---|---|---|
| T157I link | 533 mm (21 in) wide, 152.4 mm (6 in) pitch, 82â€“84 links a side | afvdatabase.com (M2, M2A1, M3A2) |
| T161 link | pitch and width *est.* same as T157I until a source turns up | none found |
| Drive sprocket | 11 teeth; pitch circle 541 mm from the 6 in pitch | afvdatabase.com |
| Idler | at the rear, *est.* the road wheel's 610 mm | photos |

- **T157I:** single pin, rubber bushed, steel shoe with a bolted rubber pad (square block; the earlier T157 had
  triangle blocks). A centre guide horn on every link. The user's `running-gear-photo.webp` shows this track.
- **T161:** Diehl-type double pin, like the Abrams T158 but smaller. Ground face (KitMaker reference thread, post 143):
  two rounded-rectangle rubber pads per link, side by side, each set in a steel shoe; a binocular end connector at
  each end with a wedge bolt; a rounded centre connector carrying the guide horn. Faked as a single hinge, as on the
  T80E1 and T-64.
- **Sprocket:** a dished disc with large lightening holes and two toothed rings (user's photo). The T161 needs a
  **wider sprocket** than the T157 (modelling sources); the drive sprocket design may need two widths.
- **Idler:** a dished pressed disc much like the road wheel (KitMaker reference photo of the rear). No size found.

### Decisions (user, 2026-12-23)

- **One sprocket for both tracks:** the game stretches the sprocket's width to the area the player sets.
- **Idler (user's render `idler-clay.webp`):** a light, open casting, cast and machined in one piece. Not the
  pressed dish I first guessed. Five swept spokes and large windows; a drum rim with a groove; 15 nuts on the hub
  flange; a cap with 5 bolts, a dome and a centre plug. Size estimated at 610 x 150 mm.

### Idler model (2026-12-23)

- **Reference:** the user's sheet `running-gear-sheet.jpg` (sprocket, idler, road wheel).
- **User's corrections:**
  - The rim is too thick. The tread is as wide as the road wheel's, and the rim thins below it.
  - The spokes are real spokes, not windows cut into a dish. They are narrow but deep along the axle, and curve
    outward (toward the face) to meet the rim near its lip. They are not swept around the axle.
- **Model:** `Bradley.Idler`, 610 x 140 mm (estimate), 5-fold; sheet `design\bradley-idler.png`.
  - **Rim:** a lathe. The tread is 140 mm wide. Behind it the rim is a cone: 43 mm thick at the front lip, 12 mm at
    the back.
  - **Spokes:** each one is cast as a distance field and copied five times. Seen face-on it runs straight out, 30 mm
    wide, widening to 70 mm into the rim. Its front edge curves out toward the face, from the hub flange's side out
    to the lip, so the spoke deepens from about 20 to 72 mm. Edges are rounded 6 mm, with 26 mm fillets into the hub
    and the rim. The casting's own copy of the hub and rim faces sits 0.6 mm under the lathe's and is dropped.
  - **Hub:** 10 nuts on the flange, and a cap drum with 5 bolts, a dome and a plug.
- **Back web (user, 2026-12-23):** a thin web at the back stretches from spoke to spoke, for strength, and makes
  the D-shaped openings. It is 8 mm thick, flush with the spokes' back edges, from the hub out to a smooth curved edge with a half-round nose (user: not angular). The edge is one circular arc per
  window: it starts on the spoke lines at r 252 mm, near the spoke ends, and dips to r 152 mm on the window's centre
  line, just short of the 140 mm hub flange. It is built one exact sector per window, with 26 mm cast fillets into
  each spoke and small lathe fillet rings where it meets the hub flange.
- **Rim slid out (user, 2026-12-23):** the rim moves 50 mm toward the face, so its back face is level with the hub
  disc's back; the spokes are not stretched to match. The hub's axle barrel is gone, so the hub back is flat at that
  same plane. The spoke casting is trimmed at the plane, so no fillet bulges behind it. The hub and spokes now sit
  50 mm inside the rim.
- **Flat centre disc and road-wheel cover (user, 2026-12-23):**
  - The centre disc is flattened into the web's plane: one 8 mm plate, from the axle out to the curved web edges. The
    rim follows, so its back face stays level with the disc's back.
  - The road wheel's dust cover and its 10 wheel nuts are reused at the road wheel's exact size. The code is
    `Bradley.Cover`, shared by both parts; the road wheel's output is unchanged.
  - The idler is smaller than the road wheel (user). Estimate: 559 mm, the road wheel's 22 in steel rim. The design
    stays drawn at 610 mm and its radii are scaled by 0.916 at the end, so the cover looks proportionally bigger.
  - The cover's 6 screws don't share a symmetry with the 5 spokes, so the check runs at 1-fold; it is still round.
- **Hub under the cover (user, 2026-12-23: the cover needs the part underneath it, it looked too flat):** a wheel-hub
  drum, 124 mm across, stands 36 mm off the plate. It is filleted into the plate and its top edge is rounded. The
  cover sits on top of it and the 10 nuts sit round its foot on the plate (`Cover` now takes the cap and nut seats
  separately).
- 81,223 triangles. Awaiting review.

## Road wheel wear order (user, 2026-12-23)

Paint wears through on the rim first (front lip and bead), then the dust cover and wheel nuts, then inside the inner rim
(the back skirt the guide horns rub). The rest keeps the ordinary edge wear. The extra wear is a patchy head start (chip-sized noise, at most 0.4), not a strip: the rim chips bit by bit and is not bare before the dish starts (user). Code: `TrackBake.BradleyWheelWear`.
Re-baked, exported and deployed.

Grime (user, 2026-12-23): dirt collects in the dish first, heaviest at its bottom round the hub drum and fading up the wall; the raised cover, nuts and rim grime last. Code: `TrackBake.BradleyWheelGrime`, through the new optional `Bake.Finish.GrimeBoost`.

Dish crest (user, 2026-12-23): at hard used the paint begins wearing at the tip of the dish's pressed ring (r 137 mm); clean at in service. It is kept free of the dish grime (rubbed clean), which otherwise hid the chips.

## Sprocket model (started 2026-12-23)

- 12 teeth (user). Pitch circle 589 mm (12 x 6 in links), 702 mm over the tips, 414 mm over the ring bolts; the game stretches the width per track.
- From the sheet: two toothed rings on a drum; a bead round the outer ring's inner edge and a bolt under every tooth; a bowl-shaped dish (parabola, 10 mm thick) from the ring in to a raised hub flange with 12 nuts and a centre cap with a ring groove; five large windows through the bowl with straight-sided spokes; lugs on the drum against the inner ring, one per gap. Open at the back.
- The bowl is a structured grid (rows across each spoke between the window edges), so every vertex lies on the curve; ear clipping on the curved bowl cut chords through the windows.
- 1-fold symmetry (12 teeth against 5 windows); round. 70,048 triangles. Awaiting review.

## T157I link model (started 2026-12-23)

- First pass from the PS 748 chart drawing read as a T157 (user): pad and shoe wrong. Rebuilt from `reference\bradley\t157i-exploded-isogroup.jpg` (ISO Group: 152.4 mm pitch, 533.4 mm wide, 180.7 mm pad to horn tip) and the user's `t157i-ground-face.jpg`.
- Open cast frame. Front edge: two long knuckle tubes (50-205 mm) with a gap at the centre. Rear (pin) edge: a centre knuckle (to 44 mm) and an end block at each end (211-255 mm) with the pin nuts. Deep end legs, outer faces slanting from the end blocks in to the tubes' ends, a rectangular window through each.
- Horn on the rear centre knuckle. The Bigfoot pad: a thick rubber block on a steel backing plate filling the opening, a stud nut in front of the horn; its ground face a T, the tab toward the pin edge.
- Flat wheel side (user: so the road wheels roll smoothly): a deck closes the opening flush with the knuckles, whose tops are cut flat (40 mm flats); everything is cut at the running face so no fillet swells above it. The leg windows are the sprocket tooth slots (user): cut right through, outboard of the wheel paths. The stud nut sits on the deck in front of the horn, between the wheels.
- Code: `Models\T157Link.cs`. 26,610 triangles. Approved (user, 2026-12-23).

## T161 link model (started 2026-12-23)

- Refs: `reference\bradley\t161-shoe-ps748.jpg` (PS 748 chart) and `t161-kit-ground-face.jpg` (a resin kit track, KitMaker thread 37591). Pitch and width as the T157I (152.4 x 533.4 mm), estimated; pin spacing 84 mm, estimated.
- True double pin (BMP pattern): two shoe blocks on two pins with a gap at the centre; binocular end connectors at both edges with wedge bolts (nut on the wheel side, cap on the ground side); a centre connector of the same shape carrying the guide horn. Each block: a flat raised running face with a lower step at its outer end carrying the pad bolt's nut; a rounded-rectangle rubber pad on the ground side; rubber bushings at the tube ends.
- Code: `Models\T161Link.cs`. 26,760 triangles. Approved (user, 2026-12-23).

## Baked and registered (2026-12-23)

- Parts: teBradleyIdler (559 x 140, a trackWheel: the game has no idler part kind), teBradleySprocket (702 x 414), teT157ITrack (thickness 101, length 224, pin height 30), teT161Track (thickness 82, length 203, pin height 30). LODs: idler 81,223 / 30,238 / 24,598; sprocket 70,048 / 20,072 / 9,992; T157I 26,610 / 12,678; T161 26,760 / 5,572.
- Wear and grime (TrackBake.cs): idler's rolling surface strips almost at once (bare by condition 0.9, user), then the cover/nuts, grime on the back plate and web, heaviest at the hub; sprocket teeth rub bare first, mud in the bowl and on the drum between the rings; links grime on the ground side, running face and horn flanks kept clean (hooks reach the steel and rubber via `everyFinish`). Links are unpainted steel, so their wear order stays empty (condition does nothing there in game).
- Not checked in game yet.

## Link grime (all six links, user 2026-12-23)

- Dirt packs into the pockets and round the hinges (pins, bushings, connector eyes); the contact surfaces (running face, horn flanks, pad or grouser ground faces) stay clean for longer. `TrackBake.LinkGrime(pinHeight, thickness, pitch, pinGap)`. The bake starts down-facing faces (the wheel side) grimy, so the contact term cancels most of it. Check view: design\link-grime.png; bake sheets now show the grime map on the model, both faces lit.

## Sprocket belt depth (user, 2026-12-23)

In game the track hovered over the sprocket teeth: `beltDepthFraction` was 0.9, copied from vanilla, which put the
track's inner face at 316 mm, 40 mm above the toothed ring (275.5 mm). The game wraps the track's inner face at
diameter/2 x beltDepthFraction (vanilla sprockets set it to their root: Tiger I 0.875 against a 448 mm root on a
500 mm tip). Now 0.785: the inner face on the ring, the teeth (tips 351 mm) standing 75 mm up through the links'
tooth slots. The pins then run 11 mm outside the 294.4 mm pitch circle; putting them on it would sink the links into
the ring between the teeth. The rule (user, with an in-game shot): the track sits round the rim, the teeth stand up through it. The Tiger II stays at 0.9 (its 448 mm root on a 500 mm tip). Not yet checked in game.
