# Vanilla running gear overhaul (started 2026-12-23)

User brief: overhauled copies of every road wheel, sprocket and track link the base game ships. With Track
Expansion installed they replace the vanilla meshes in place (saved vehicles pick them up). Scratch-built with our
lathe and casting kit, using the vanilla mesh only as the design reference; wear and grime in logical places; the
shared rubber (Models\Rubber.cs) wherever there is rubber; our model quality standard (perfectly round, symmetrical,
uniform; full detail at LOD 0, aggressive LODs).

References: `catalogue.png` (every vanilla LOD 0 mesh) and one sheet per mesh in this folder. OBJs extracted with
tools\bundlemesh into `TrackExpansion\Assets\source\vanilla` (gitignored).

## Inventory (part file -> size as the part states it)

Road wheels (15): 6HoleWheel 1000x200, airTyreWheel 1000x195, celeresaharianoRoadwheel 1000x200,
chiHeRoadwheel 1000x200, covenanterRoadwheel 1000x200, italianPostWarRoadWheel 1000x200, pantherRoadwheel 1000x190,
spokedRoadwheel 1000x200, spokedWheel 1000x190, t34Roadwheel 1000x185, t55RoadwheelModel 1000x200,
vvssRoadwheel 556x243, wheel1 1000x186, wheel2 1000x163, wheel3 1000x160.

Sprockets (6): cometSprocketWheel 1000x200, m4SprocketWheel 660x465, smoothDriveSprocketWheel 1000x200,
strvM42SprocketWheel 827x200, tigerISprocketWheel 1000x200, valentineSprocketWheel 1000x210.

Track links (11; width x thickness x pitch): amx13 1000x180x420, b1 1000x220x480, bigCat 1000x92x217,
bt 1000x150x700 (blank + horn alternating), centred 1000x110x380, markIV 999x207x504, reinforced 1000x125x240,
sherman 1000x118x250, soviet 1000x125x210, t66 587x57x146, triplePad 1000x140x300. invisibleTrackBeltSegment skipped.

Part -> mesh mapping: by each part file's meshGuid; not all mesh names match the part names (e.g. Roadwheel00-03,
Sprocket00/01, Segment00, TrackSegment01, BeltSegment02), so the mapping is settled per part as it is built.

## Part -> vanilla mesh (from each bundle's contents)

6HoleWheel 6HoleWheel; airTyreWheel AirTyreWheel; celeresaharianoRoadwheel CeleresaharianoRoadwheel; chiHeRoadwheel
ChiheRoadwheel; covenanterRoadwheel CovenanterRoadwheel; italianPostWarRoadWheel ItalianpostwarRoadwheel;
pantherRoadwheel Roadwheel03; spokedRoadwheel SpokedRoadwheel; spokedWheel Idler00; t34Roadwheel Roadwheel02;
t55RoadwheelModel T55Roadwheel; vvssRoadwheel VvssRoadwheel; wheel1/2/3 most likely RoadWheel00 / Roadwheel01 /
ReturnRoller00 (bundles wheel00/01/03; wheel2's 163 mm width matches Roadwheel01). Unconfirmed in game.

## Built

- 6HoleWheel: Models\Vanilla.cs SixHoleWheel, 62,460 triangles. All steel, no rubber. Steel tyre painted (user); its
  contact face wears clean almost at once, the rest of the rim by half condition (TrackBake.SixHoleWear); grime in the
  dish toward the hub. Baked: 83,628 / 21,444 / 10,068. Outer hub after the Bradley (user): six hex nuts on washers with stud ends round a pressed dust cap (Bradley cap x1.3, six shoulder screws) on a flat seat. Steel tyre, conical cast disc with six holes (kit Perforated: structured grid, holes clean
  through curved faces), 6-bolt outer hub, 8 socket-head screws on the inner hub. Approved 2026-12-23.

- AirTyreWheel: Models\VanillaAirTyre.cs, 124,744 / 33,552 / 11,016 triangles. Two opposed oval windows in the dish and the M26
  six-bulge hub and domed cap (user); disc a pressed sheet, open at the back. Balloon tyre (shared rubber) lofted round the axle (kit Loft):
  three zig-zag grooves, 80 zigs, 40 shoulder notches a side; deep-dished painted wheel, flanged rim, bead ring, six
  nuts round a hub boss with a domed cap; flat back plate. Wear: rim lip first, then cap and nuts. Grime: grooves,
  notches, lower sidewall, deep dish; crown clean. Approved 2026-12-23.

- CeleresaharianoRoadwheel: Models\VanillaCelere.cs, 76,704 / 20,688 / 7,568 triangles. Thick plain rubber band, full width,
  ten shallow round recesses moulded into each face (user: cosmetic, no bolts; 30 mm across, 6 mm deep); steel rim recessed 30 mm; coned disc on the centre plane; a flange ring with
  eight nuts each side; hub drum flush with the band, grooved front face and a cap 10 mm proud. Flange nuts 30 mm (user). Width 210 mm (the cap). Wear: the rim face's inner edge, hub edge and cap, flanges. Grime: the dish, deepest under the rim, round
  the nuts; a little on the band's lower faces. Approved 2026-12-23.

- ChiheRoadwheel: Models\VanillaChiHe.cs, 72,396 / 17,868 / 7,356 triangles. Flange set 65 mm back inside the rim barrel (user: too close made it chunky), disc a broad shallow bowl. Rebuilt from real references (user:
  vanilla geometry wrong; design\reference\chihe-wheel.jpg render, chiha-wheel-photo.jpg museum photo; the Chi-He shares
  the Shinhoto Chi-Ha wheel): rubber tyre bonded onto a steel rim between two lips; a flat ring set 25 mm back with
  twelve bolts round its inner edge (the rim's inner flange, bolted to the disc); six triangular gussets brace the
  rim to that flange (user); the disc rolls over into a deep bowl; a raised hub
  flange with six bolts; a tall dust cap (collar, drum, domed top). Back: ring, dish, plain axle boss. 6-fold, 210 mm.
  Wear: rim lips, bolt heads and gusset tops, then hub flange edge and cap, then hub bolts. Grime: the bowl (deepest
  at the hub's foot), round the ring's bolts and under the rim; tread clean. Approved 2026-12-23.
- CovenanterRoadwheel: Models\VanillaCovenanter.cs, 115,380 / 31,860 / 17,028 triangles. From its maps, IWM KID 778
  and the user's Bovington photo (design\reference\covenanter-wheel-photo.jpg): a thick rubber band with 36 round
  dimples in each face (user: dimples, nothing in them); one deep pressed steel sheet: a heavy rolled lip at the rim
  nearly level with the rubber (user: noticeable rim stamping), one large rounded step down to a nearly flat disc set deep (user: not curved out to the rim; one step, every bend rounded), ten large bolts on it (42 mm, user), a
  tall pressed cone up to the hub plate, a collar with six small bolts and a big domed cap 10 mm proud; rim barrel open behind. 2-fold,
  210 mm. Wear: the lip's crown, the ten bolts, hub plate edge, collar and cap. Grime: the bowl's trough, under the
  lip, round the bolts and the hub plate's foot, dimples and bore. Approved 2026-12-23.
- ItalianpostwarRoadwheel: Models\VanillaItalianPostWar.cs, 62,580 / 12,948 / 5,652 triangles. Redesigned after the PT-76
  road wheel (user; photo: Parola Tank Museum PT-76, Wikimedia Commons): a narrow 120 mm tyre on a steel rim with thin
  lips; a hollow wheel domed outward both sides; sixteen broad radial flutes pressed 12 mm into the front dome (Gear.Loft; user: concave, not raised),
  widening to the rim; a raised hub flange with ten bolts and a tall round cap 35 mm proud of the body. Back: plain dome
  and a flat hub plate. 2-fold, 235 mm. Wear: rim lips and the lands between the flutes, then the flange edge, cap and bolts. Grime: the
  flutes, deepest at the hub, the corner under the rim lip, round the flange. Approved 2026-12-23.
- Roadwheel03 (pantherRoadwheel): Models\VanillaPanther.cs, 88,500 / 21,428 / 13,108 triangles. Built to the vanilla
  mesh's own form (user: the museum photos misled the first draft; use the old model): rubber tyre with faces sloping
  in 14 mm; rim face flush at +-100 mm; a flange recessed 30 mm with 32 round-headed bolts at r 0.408; a straight cone
  130 mm down to the hub plate; ten big nuts on studs at r 0.150; collar, cap plate with eight small bolts, dome. Back:
  rim barrel, cone back, flat hub. 2-fold, 200 mm. Wear: rim faces, recess edge, bolt heads, hub nuts, dome. Grime: the
  cone, packed at its foot round the hub, the recess round the bolts, the back. Approved 2026-12-23.
- SpokedRoadwheel (spokedRoadwheel): Models\VanillaSpoked.cs, 124,260 / 31,572 / 17,052 triangles. The dish curves: back from the hub to its deepest three quarters out, then gently out to the rim, with a curved step on the web before the band (user). The vanilla form: a
  deep 120 mm rubber tyre between the flanges of a steel rim band; a web ring under the band; six broad spokes, a dished
  disc 40 mm thick with six rounded windows (Gear.Perforated), set deep at the back (user) and sloping 60 mm out to the
  hub, where it flattens to a mounting ring held by ten bolts to a small hub drum with a domed cap (user: smaller hub,
  ten mounting bolts). 2-fold, 200 mm. Wear: flanges, window edges, bolts, drum edge, cap crown, scuff. Grime: spokes
  at the web, under the band, the deep disc, the ring round the drum and bolts, the back. Approved 2026-12-23.

- spokedWheel (Idler00): Models\VanillaNineSpoke.cs NineSpokeWheel, 99,162 / 25,722 / 14,058 triangles, 1000x198, 9-fold. All
  steel like the vanilla maps (no rubber): a painted steel tyre 32 mm thick (user: no rubber, so a thin rim) over a rim band at r .432 with a front lip, a 30 mm curved cove down from the band to the spokes (user); nine cast spokes (kit
  Perforated, 52 mm thick) widening to the rim, set deep and curving out to it like the spoked road wheel; hub with nine
  bolts on the spokes' lines, a boss and a round axle cap with a bore. Wear: tread bare at once, tyre corners and lip,
  rim face edge, spoke edges, bolts, chamfer, boss, cap, Scuff. Grime: rim channel in front of the spokes, under the
  band, spokes (thickest at the hub), round the bolts and boss, the back. Approved 2026-12-23.

- t34Roadwheel (Roadwheel02): Models\VanillaT34.cs T34Wheel, 131,196 / 30,036 / 18,708 triangles, 1000x212, 6-fold. The
  vanilla form: rubber tyre (shared rubber) with chamfered shoulders on a steel rim whose front bore steps up 13 mm at the ribs' ends, 37 mm in front of the mid plane (user); a cast disc 17 mm thick set deep at
  the back, flat round the hub with six small holes, curving forward to the rim through twelve large holes (two kit
  Perforated rings); six long ribs from the hub collar climbing to the rim's front (37 mm proud of the mid plane at the rim, per the vanilla mesh; user) and six short blade ribs (climbing to the same height; user) rising off the cone between
  them (swept, round-crowned, tapering); collar, drum and domed cap; back boss with a centre recess. Wear: rim lip, rib
  crowns, hole edges, collar and drum edges, cap crown, back boss edge, Scuff. Grime: disc-to-rim corner, rib feet, the
  disc toward the collar, collar foot, the back. Approved 2026-12-23.

- Extra (not a vanilla replacement; user): T-34 all-steel road wheel, Stalingrad type. Models\T34Steel.cs T34SteelWheel,
  116,524 / 27,404 / 18,524 triangles, 1000x212 like the T-34 wheel, 2-fold (10 holes, 20 plate bolts, 6 boss nuts).
  Plain steel tyre 34 mm thick, flat tread and front face (user: no groove, no step, thin rim); flat disc 40 mm behind the mid plane with ten holes in raised
  collars; ten tall ribs climbing from the hub plate to the rim; short ribs from each collar in to the plate and out to the
  rim; raised hub plate with twenty round-headed bolts, boss with six nuts, round dome. Wear: tread bare at once, tyre
  corners, front face inner edge, rib crowns and collar tops, plate edge and bolts, nuts, dome, Scuff. Grime: deep disc between the
  ribs, rim corner and plate foot thickest, round the bolts and boss, the back. Approved 2026-12-23.

- t55RoadwheelModel (T55Roadwheel): Models\VanillaT55.cs T55Wheel, 66,724 / 17,504 / 11,984 triangles, 1000x226 (vanilla
  width, dome included), no rotational check (5 arms, 6 nuts). Rebuilt to the vanilla mesh's proportions (user: the
  vanilla is accurate, just low poly; measured with the new Prerender `depth` mode): plate 32 mm thick pressed into five
  arms 64 mm proud of the valleys, crowned across their width (user: curved, not flat) down to the valley floor 26
  degrees off each arm,
  windows on the valley floors r .175-.377 with 12 mm corners, a 50 mm rounded-square hole in each arm at r .338; drum
  to the flange at x .080, six nuts to the tyre face, dome to x .126; steel rim band under the shared rubber. First two
  tries (curved starfish from photos) rejected. Wear: rim band faces, arm crests, window and hole edges, drum edge,
  nuts, dome crown, Scuff. Grime: valleys and wall feet, rim and drum corners, round the nuts, the back. Approved 2026-12-23.

- vvssRoadwheel (VvssRoadwheel): Models\VanillaVvss.cs VvssWheel, 108,080 / 25,120 / 13,120 triangles, 560x243, 5-fold,
  mirror symmetric. Built to the vanilla mesh's proportions (depth map vanilla-vvss-depth.png): tapered rubber tyre
  (shared rubber; the vanilla maps were inconclusive, real VVSS wheels are rubber-tyred) between 8 mm flanges to r .228
  on a rim base; a 6 mm web on the mid plane with five parallel-sided spokes 57 mm wide and five rounded windows r
  .095-.180; a fin along each spoke on both faces, lowest mid-spoke, rising into the drum and the rim; hub drum r .091,
  tube r .068 out to the faces, closed by a raised cap (user: no hole in the hub). Wear: flange tops and faces, fin
  crowns, window edges, drum and tube edges, Scuff. Grime: both faces (runs between bogie arms), window corners, spoke
  roots, the rim base against the flanges, round the drum. Approved 2026-12-23.

- wheel1 (RoadWheel00): Models\VanillaWheel1.cs Wheel1, 119,802 / 30,042 / 16,122 triangles, 1000x250 (vanilla mesh width,
  hub included), 6-fold. Solid disc dished on both faces to the vanilla's proportions (depth map vanilla-wheel1-depth.png):
  61 mm rubber tyre (shared rubber) with 14x21 mm chamfers, stepped steel rim lips, front dish from the rim face (x .080)
  down to a flat seat at x .012 (user: deeper at the centre than the vanilla .039), back dish to a boss with a bearing housing. Hub redesigned (user: no raised plate under the
  nuts, a realistic hub and dust cap): six large wheel nuts (40 mm, user) on washers straight on the seat, the axle hub's barrel with a weld
  fillet and rolled lip, a pressed dust cap on a flange with six small bolts, a hex grease plug in its crown. Wear: rim
  lips and step, the dish's crest, nuts, lip and flange, cap crown and plug, Scuff. Grime: dish bottom round the hub,
  under the rim's lip, the back. Approved 2026-12-23.

- wheel2 (Roadwheel01): Models\VanillaWheel2.cs Wheel2, 126,834 / 39,250 / 25,298 triangles, 1000x163, 2-fold. The
  Tiger II steel-tyred road wheel (user, with photos: a model wheel and a close-up of a real one), to the vanilla mesh's
  proportions; its maps: bare steel tread, painted disc. All steel. Steel tyre band 21 mm thick, flat contact face; the
  disc's edge (user, photo): the main plate stops at r 452 mm, leaving a 27 mm gap to the tyre band (user); its edge rolls outward to a rounded bead 12 mm proud of the face, then back in; sixteen evenly spaced bolts on their own 52x44 mm
  locking plates round the flat outer face (the real wheel; the model's paired straps not used); no steps (user): at
  the hub (cutaway photo) a large rounded roll outward and back down; sixteen 30 mm hub bolts level with the outer set (user: not recessed); a groove, then a flanged dust cap held by eight small bolts, its drum rising to a rounded shoulder, a stamped ring on its crowned top and a hex grease plug (user: more work) (replacing the
  vanilla's ten nuts, twelve bolts and axle nut); back flat and flush with the tyre band (user: no ridge), a shallow bearing recess. Wear: contact face bare at once,
  band faces chip, bead crest, roll crest, plates and bolts, boss edge, dome shoulder and boss, Scuff. Grime: under the bead,
  the roll's outer foot, the S-curve's lower wall, the recessed flange, round the cap's foot, the back. Approved 2026-12-23.

- wheel3 (ReturnRoller00): Models\VanillaWheel3.cs Wheel3, 13,158 / 4,878 / 3,582 triangles, 1000x160, 6-fold. A return
  roller (user: always scaled to about 0.3 m, so simpler than a road wheel). To the vanilla mesh's proportions; its
  maps: unpainted steel tyre, painted disc. Steel tyre 65 mm deep, flat contact face, chamfered edges; a deep dish inside
  it; a raised hub plate with six 60 mm nuts; the hub boss and a 100 mm axle nut, lowered to stay inside the tyre's width
  (the vanilla's stands 43 mm proud); back flat and flush with the tyre (as wheel2), a shallow bearing recess. Wear:
  tyre bare steel, plate and boss edges, nuts, Scuff. Grime: the dish against the tyre wall, the plate's foot, round
  the nuts, the back. Approved 2026-12-23.

- cometSprocketWheel (Sprocket01): Models\VanillaComet.cs Comet, 96,720 / 28,800 / 19,920 triangles, 1000x200, 4-fold.
  To the vanilla mesh's proportions; its maps: all painted steel. Two toothed plates 19 mm thick, 20 trapezoid teeth
  (tip 28 mm wide, flat 9-degree gap floors, rounded roots and tip corners); a round rivet under every tooth on each
  outer face; a pressed double cone between the plates, 13 mm thick, eight oval holes in each cone; the hub (user: more detail) with eight
  bolts at r 170 (heads front, nuts back) round a barrel 14 mm proud with a turned groove; a dust cap bolted on by eight small bolts, rounded shoulder, stamped ring, round grease nipple (a hex broke the 4-fold
  symmetry); a stepped bearing cap on the back. Wear: teeth bare from the edge (tips, flanks, gap floors) fading 35 mm into the plates, rivets, bore and
  hole edges, hub bolts, barrel edge, cap bolts, shoulder, ring edges and nipple, Scuff. Grime: gap floors, between the plates, down the cones to the hub, round
  the hub bolts; working tooth faces clean. Approved 2026-12-23.

- m4SprocketWheel (Sprocket_M4): Models\VanillaM4.cs M4Sprocket, 48,646 / 21,034 / 16,666 triangles, 727x465 (the
  vanilla mesh's size; the part file's 660 is not the tip circle), 1-fold. Its maps: all painted steel. Two toothed
  rings 39 mm thick on a 300 mm drum, 13 teeth each traced from the vanilla: pointed tip, a shoulder, a round U gap (a
  24.7 mm circle) for the pins; a bolt under every tooth on each ring's outer face (added); back cap with a turned
  groove; front hub: a raised lip round a recessed face with eight nuts, a lip round the bore, the axle nut. Plate
  builder shared with the Comet (ToothPlate). Wear: gaps, shoulders, flanks and tips bare fading 30 mm into the rings,
  ring bolts, lip, nuts, bore lip, axle nut, back cap edge, Scuff. Grime: the drum and the rings' inner faces, the gaps,
  the hub's recess; working faces clean. Approved 2026-12-23.

- tigerISprocketWheel (Sprocket00): Models\VanillaTigerI.cs TigerI, 89,230 / 39,970 / 31,510 triangles, 1000x200, 5-fold.
  Its maps: all painted steel. Two rings 20 mm thick, 20 teeth (vanilla: root r 448 at +-4 deg, r 493 at +-2.06, tip
  r 500 at +-1.37), teeth tapering to 10 mm at the tip; a bolt under every tooth (r 402, heads front, nuts back). The
  back ring carries a pressed cone 10 mm thick (slope 0.5) to the hub; the front ring on ten spokes (38 mm wide, deep
  at the hub drum, their backs running to the middle plane (user), thin into the ring) off a 396 mm hub drum. Hub: raised bolt ring with five counterbored bolts, domed
  centre, round axle cap (a hex broke the 5-fold layout); back: stepped bearing cap and grease plug. Wear: teeth bare
  from the edge fading 35 mm in, ring bolts, bolt ring edges, hub bolts, axle cap, drum edge, spoke fronts, bearing
  cap, Scuff. Grime: the cone's front behind the spokes, spoke roots, counterbores; working faces clean. Approved 2026-12-23.

- valentineSprocketWheel (ValentineSprocket): Models\VanillaValentine.cs Valentine, 61,624 / 25,088 / 17,408 triangles,
  993x210 (the vanilla mesh), 2-fold. Its maps: all painted steel. One ring 30 mm thick, 20 trapezoid teeth (vanilla:
  root r 439 at +-4.5 deg, tip r 496.6 at +-2.38), between two 35 mm plates (r 386 back, 375 front) on a 700 mm drum.
  Front: rounded rim, raised band with two drain plugs (r 265), recessed hub with twelve sunk bolts (r 160), a groove
  round the centre nub; a bolt through the plates under every tooth (added). Back flat with a recessed bearing cover.
  Wear: teeth bare from the edge fading 35 mm in, plate rims, band edges, plugs, bolts, nub, Scuff. Grime: the drum,
  the ring's roots, the hub recess; working faces clean. Approved 2026-12-23.

- amx13 link (Amx13Track): Models\VanillaAmx13.cs Amx13Link, 25,536 / 8,312 triangles, built in the vanilla mesh's own
  frame (1 m wide, pitch 0.42, pins y 0.035; no origin shift needed). Its maps: all bare steel; the pad is rubber (user). Cast shoe: 70 plate
  with chamfered outer edges, centre knuckle at the front, end blocks round the rear pin joined by a bar over the
  neighbour's knuckle, a rubber centre pad (shared rubber) with cut front corners on a steel backing plate, sprocket windows, two pockets per end, twin
  tapered guide horns; the pin's domed heads in counterbores (added). Wear: running face, horn flanks and tips, window
  end walls, pad face, bar tops. Grime: pad foot, end pockets, hinges, horn roots. Soft 3D-distance grime (user: no hard edges). Approved 2026-12-23.

- b1 link (B1Tracks, the Char B1): Models\VanillaB1.cs B1Link, 20,612 / 7,452 triangles, in the vanilla mesh's own frame
  (1 m wide, pitch 0.48, pins y 0.06). Its maps: all bare steel. A shoe plate (y 0.12-0.14) with straight front and
  rear edges and elliptical corners, a transverse ridge grouser to y 0.22 with leaning ends; two side bars with flat
  feet (the running face), eyes round the front pin and a lightening pocket outside; the rear tongue wraps the centre
  knuckle below the next plate; the front pin with a nut and washer outside each eye; square bolt heads on seats under
  the plate (vanilla). The plate stretched 0.16% across to the exact width. Wear: bar feet, knuckle, eyes, ridge
  crown, plate rim. Grime (soft 3D falloffs): under the plate, bar inner faces and pockets, hinges, ridge foot.
  Approved 2026-12-23.
- Big cat link (BeltSegment02) = Panther Kgs 64/660/150 late pattern (user): cast shoe, full-width front bar with the
  pin and domed heads, notched for the next link's lugs; plate with sprocket windows, six chevroned cleats, one centre
  horn indented both sides. Bare steel; soft grime. 27,156 / 9,812 tris. Approved 2026-12-23.
- BT link (btTrackHorn + btTrackBlank, alternating): Christie plate, edge bars, 2 front + 3 rear knuckles, diamond
  bosses, cored recesses; horn link with a tapered curved horn, plain link with a chamfered window. One material:
  the plain link carries the horn link's atlas (Part altFile). 22,864 / 7,424 tris. Approved 2026-12-24.
- Centred link (CenteredTrack) = the Valentine's (user), built to the vanilla proportions (user: little real data): plate
  and ground block with rounded edges, five deep cored pockets (centre, two skewed, one per solid end), ends shaved
  down a pocket's depth (no chamfers: user), twin guide horns with side pockets, 3 + 2 knuckles, hex-headed pin.
  Bare steel; soft grime. 20,264 / 10,068 tris. Approved 2026-12-24.
- Mark IV link (MKIVTrackSegment): the WWI rhomboid's track. Rolled shoe with a curled bead, two rows of four snap
  rivets (turned heads, not SDF: a smooth union streaked the flat shoe), inner links with a boss and spacer bush, outer
  links with a boss and a roller foot, round-headed pins with hex nuts. Centred on its pins (vanilla sits 50 mm off).
  Bare steel; soft grime. 25,592 / 8,168 tris. Approved 2026-12-24. Its bake takes about 12 minutes.
- Reinforced link (ReinforcedTrack): follows vanilla (user). Cast plate, 2 front knuckles a side + back ones across
  the middle and between, cleats over the front knuckles with chamfered ends, pockets behind them, centre horn, thin
  end flanges, domed pin heads. Bare steel; soft grime. 20,864 / 7,536 tris. Approved 2026-12-24.
- Sherman link (TrackSegment01): the rubber chevron track, T48 type (vanilla maps make the block non-metal). Rubber
  block on the shared rubber, raised swept chevron, no pad recesses (user removed them); steel binocular end
  connectors with wedge and hex bolt, horn under each; pins through both. Centred on the joint (vanilla sits 31 mm
  off). 28,848 / 9,404 tris. Approved 2026-12-24.
- T51 track (new part teShermanT51Track, sherman-t51-link; user asked for a bare smooth-pad variant): the same link
  with a plain rubber block, its ground face flush at 118 mm so it sits like the chevron link. Same part fields.
- Soviet link (Segment00): the IS-2 cast track (user's photos, design\vanilla\soviet-ref-is2*.webp; user asked to
  start over from them). Front pin: a long bar each side, flat on its ground face; back pin: a centre knuckle with a
  chamfered lug and a short outer knuckle under the pin head. Floored plate: a wide centre pocket, a thin rib, a wide
  pocket and a thick curved strut beside the sprocket window each side, floors ramping up toward the front bar, back
  wall at strut height; flat end plates; only the sprocket windows go through (user). Bare steel; soft grime.
  28,480 / 9,284 tris. Approved 2026-12-24.
- T66 link (T66TrackBeltSegment; maps TrackBeltSegment_German, bare steel): vanilla proportions, detailed after the
  user's photos (design\vanilla\t66-ref-*.png). Front pin: a bar each side under one grouser bowed forward mid-half,
  stepping back and lower across the centre behind the pin cutout (user); back pin: a centre knuckle with a raised block
  (sits in the next link's cutout) and open-frame end connectors with a bolt head over the joint. Four deep cells a
  side behind the grouser; horn pierced along the track as vanilla. 27,748 / 11,476 tris. Approved 2026-12-25.
- Triple-pad link (TriplePadTrack; maps TriplePadTrackBeltSegment, all steel): vanilla proportions (1000 x 140, pitch
  300). User: a Challenger or Vickers MBT track, so Chieftain-family rubber pads (no source confirmed the layout; kept
  vanilla's): three drafted rubber pads (long centre, short ends) bedded in low cast steel seats on the shoe; two
  knuckles a side on the front pin, centre plus two a side on the back, a running gap between links; pin heads set
  the width; drafted horn. 64,616 / 19,876 tris. Approved 2026-12-25. Every vanilla link is now built.

- smoothDriveWheel: a T-34 drive wheel (user, 2026-12-23), Models\VanillaSmoothDrive.cs SmoothDrive, 130,896 / 36,696 /
  26,136 triangles, 6-fold. Built to real proportions (my estimate; no published drawing found): tyres r 330 x 80 mm
  wide on dished webs with six lightening holes, 110 mm horn gap, six rollers 90 mm across on pins at r 262 (boss and
  cap each face), twelve hub bolts, domed cap, back bearing boss; real width 290 mm. User photo, more detail:
  raised lipped collars on the holes, large domed roller caps with a nub, a flange with twelve big nuts on studs and
  a tall conical cap. Then stretched as a whole to the
  vanilla box 1000 x 238 (user: the game resizes it anyway); normals by the inverse scale. Its maps: all painted
  steel. Wear and grime are worked out at real size (T34dUnstretch): treads and corners bare, rollers polished, horn
  rub on the tyres' inner faces, nuts, bolts, cap, Scuff; mud between the halves, in the dishes. Approved 2026-12-23.

- strvM42SprocketWheel (Strvm42Sprocket): Models\VanillaStrvM42.cs StrvM42, 49,570 / 20,440 / 18,290 triangles,
  830x204 (the vanilla mesh), 5-fold. Its maps: all painted steel. Two rings 23 mm thick, 25 pointed teeth (vanilla:
  gap root r 356.7, base r 364.9 at +-4.67 deg, r 409.1 at +-1.32, tip r 415.1) tapering to 9 mm at the tips. The back
  ring a flange on a pressed dish (8 mm, slope 0.42) running deep into a recessed hub; the front ring on fifteen spokes
  off the skirt of a domed front cap; the dome's flat crown with a centre boss and five bolts (added). Wear: teeth bare
  from the edge fading 30 mm in, spoke fronts, crown, boss, bolts, Scuff. Grime: the dish behind the spokes, the back
  hub recess; working faces clean. Approved 2026-12-23.

Every wheel's own maps on its mesh: *-textured.png (objtex). Read them before modelling each wheel (user).

## Open

- Replacement hook (2026-12-23, user: looks fine in game; UniformGrime cleared, grime maps show): Parts.Vanilla maps each finished part file to our asset; Injection
  serves ours under the vanilla part's own mesh and material GUIDs (the vanilla material is the stand-in). Width and
  diameter come from the baked mesh; the wheel frame shift is half that width.
- Proportions: vanilla meshes are normalised (1 m diameter, 1 m link width); ours must keep each mesh's proportions so
  the game's scaling gives the same size.
- Origin: the vanilla meshes run z 0 to the width (back face at z 0); ours are centred on x = 0, so the hook must
  shift ours by half the body width (100 mm on the 1000 mm wheels) along the axle.

## Added parts (not vanilla replacements)

- tiger2-sprocket (teTigerIISprocket, "Tiger II Sprocket"; user 2026-12-23: a copy of the approved Tiger I sprocket,
  design altered slightly after a Tiger II sprocket photo): Models\VanillaTigerI.cs TigerII (shared builder TigerBuild),
  73,890 / 37,314 / 31,914 triangles, 1000x200, 6-fold. Same rings, cone, drum, back and spoke profile as the Tiger I;
  18 teeth (tooth widths scaled to the pitch), two ring bolts per tooth (36 a ring, r 398), six broad spokes (64 mm),
  a flat raised hub ring with twelve bolts, a hex axle nut. Wear and grime: the Tiger I's on the 18-tooth outline.
  Registered in Parts.cs; DLL deployed. Approved 2026-12-23.
