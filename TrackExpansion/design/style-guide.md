# Track Expansion: asset style guide

The look and build rules for every model and texture the Track Expansion mod adds: road wheels, idlers, drive
sprockets, return rollers, track links, suspension units and anything else on the running gear. A new asset
follows this guide unless the user says otherwise for that asset. Every model is approved by the user before
its texture is started.

Reference images (from the user, 2026-12-19) are in `design\reference\`:

| File | Shows |
|---|---|
| `1-lineup.webp` | The target: eight road wheels, seven sprockets, two idlers and a return roller, with triangle counts |
| `2-sprocket-sheet.webp` | A sprocket: 3/4, face, edge, painted, and its four maps |
| `3`, `4`, `5`, `6-…-sheet.webp` | Road wheels (pressed disc, spoked, slotted, dished with hub nut): same layout |
| `7-track-links-sheet.webp` | Track links, single and in a run, in two conditions, and five maps |

## Where this guide stands

This mod is standalone. It shares the toolchain of the other mods (Prerender's `Lit.cs` renderer, the `Bake`
pipeline, the vanilla map layout) but **not** the Ammunition Overhaul look:

- The "boxy, avoid curves, prefer rectangles" rule in `AmmoOverhaul\design\art-style.md` does **not** apply.
  Running gear is round by function. The look here is a faithful, detailed rendering of real cast and pressed
  running gear, as in the reference sheets.
- What carries over: every model is approved before texturing, full PBR maps, modelled fasteners, no faces
  that can never be seen, smooth shading on round surfaces with hard edges elsewhere, and re-used textures.

## The three hard rules

The user's words: "Our assets MUST be perfectly round, they must be symmetrical, and they must be uniform in
design." Each rule has an exact meaning that the build code enforces and the checker tests (see "Checks").

### 1. Perfectly round

- Every surface that turns is a **surface of revolution about the axle**, built by sweeping a profile around
  it (a lathe). A wheel is never modelled as a polygon with bumps added afterwards.
- **One segment count per model** for every revolved surface, so all rings share the same angles and line up
  vertex for vertex. Default **96** around (outer rim, tyre, flanges, hub). Small revolved parts (bolt heads,
  hub caps, grease nipples) use their own count (24 round, 16 for very small bits, 6 for hex heads).
- The silhouette (tyre tread, rim lip, sprocket root circle) must read as a circle at any zoom the game
  allows. If 96 shows facets on the largest wheel, the count goes up for that model; it never goes down to save
  triangles.
- Vertex positions are computed from the angle, never accumulated by rotating step after step, so the last
  segment closes exactly on the first and nothing drifts.
- Every vertex of a revolved ring lies at its ring's radius to within **0.01 mm** at 1:1 scale.
- Smooth normals around the circle (the normal is the radial direction); hard edges only where the profile
  has a real corner (a lip, a step, a chamfer).

### 2. Symmetrical

- **Rotational symmetry.** A wheel is made of N identical sectors (N = spoke count, hole count, tooth count…).
  One sector is built and the others are exact rotated copies. The ring segment count is a multiple of every
  N used in the model, so each sector holds the same number of segments and the joins fall on the same
  angles. Examples: 96 serves N = 2, 3, 4, 6, 8, 12, 16, 24, 32, 48; a 10- or 20-fold pattern uses 120; a 13-
  or 14-tooth sprocket uses a count that is a multiple of 13 or 14 (e.g. 104 or 112).
- **Bolt circles** sit on an exact pitch circle, evenly spaced, with the same phase on every ring of the same
  wheel unless the real part staggers them (then the stagger is half a pitch, exact).
- **Mirror symmetry where the real part has it.** A sector that is symmetric about its centre line is built
  as a half sector and mirrored. Track links are mirror-symmetric across the track centre line (left and right
  ends identical) unless the real link is not.
- **Both faces of a double wheel or a sprocket are the same part.** The second disc or ring is a mirror of the
  first across the wheel's mid plane, not a second hand-built copy.

### 3. Uniform

- Every repeat is identical: every spoke, hole, bolt, tooth, lug and link is the same shape and size. No one-off
  features (no single valve, odd bolt, dent or casting number in one place).
- Wear and dirt may vary across the surface in the texture, but the geometry never does.
- A family of parts (all road wheels of one design, the matching idler and return roller) shares the same
  hub, bolt and rim details so a fitted set reads as one design.

## Part frame and scale-to-fit

Sprocket scales every track wheel and track link to fit the size the player sets. The part file states the
size the mesh was built at; the game scales from that. So:

- **The mesh is built at the exact size named in its part file.** For a wheel, the `trackWheel` block's
  `diameter` and `width` (millimetres) are the true bounding diameter and width of the mesh. Vanilla does both:
  most wheels at 1000 × 200, the VVSS wheel at its real 556 × 243.
- **Our convention:** build at the real part's size where it is known, and write those numbers into the part
  file. Where the real size is not known, build at 1000 mm diameter with the real width-to-diameter ratio.
- **Axle on the origin.** The wheel's axis is the local X axis (the belt works in the wheel's local Z, Y plane),
  the centre of the wheel is at the origin, and the mid plane of the wheel is X = 0 unless an offset is meant.
  To be confirmed against a vanilla wheel mesh before the first model: which X direction is the outer face, and
  how the game mirrors wheels for the other side.
- **Offsets live in the part file, not in the mesh.** `axleOffset`, `axleOffsetWidthFraction`,
  `axleConnectionDepthFraction`, `axleDiameterFraction`, `beltWidthFraction` and `beltDepthFraction` line the
  model up with the belt and the axle. The mesh stays centred on its axle; a wheel that sits off-centre on its
  axle says so with these numbers.
- **The belt runs on the tyre or rim.** For a road wheel the running surface is the outer diameter. For a
  sprocket, `beltDepthFraction` sets how deep the belt sits relative to the outer (tooth tip) diameter, so the
  mesh's tooth tips are the outer diameter and the root circle follows from the real part. Rule (user, 2026-12-29):
  `beltDepthFraction` = tooth root radius / part radius, so the track.s inner face sits on the deepest point of the
  tooth gap, never on the tips. Rebuilt vanilla sprockets get theirs in `Parts.RootDepth`. The numbers are
  read off the finished mesh and written into the part file, then checked in game against the belt.
- **Width and diameter scale separately.** The game scales the face plane by diameter and the axle direction by
  width. A circle on the face stays a circle (round rule holds), but anything with depth along the axle
  stretches with width. Do not put a feature on the face that relies on depth staying in proportion
  (e.g. a dome that must stay a hemisphere); accept that hub caps flatten or deepen with width.
- **Track links:** the `trackBeltSegment` block's `width`, `thickness`, `length` and `pitch` match the mesh.
  `pitch` is the exact pin-to-pin distance: two links placed one pitch apart meet with no gap and no overlap
  (end connectors, pins and hinge knuckles interleave as on the real track). `toothLength` and `pinHeight` are
  read off the mesh. A link that alternates with a second shape uses `alternatingMeshGuid`, and both meshes share
  the same pitch, pin line and width.
- **Suspension parts** (fixed size in vanilla: `"scaling": false`) are built at real size, metres, with their arm
  pivots and wheel stations where the part file's arms put them.

## Building each family

### Road wheels (pressed, cast, dished, spoked, slotted)

- Rubber tyre bonded to the rim: a full revolved tyre with a slightly rounded tread shoulder and a flat tread.
  Tyre width and section height follow the real wheel.
- Disc: the real form, as a revolved profile (dish, steps, hub boss) plus the N-fold pattern cut or pressed
  into it: lightening holes, pressed pockets, spokes, ribs.
- Pressed pockets and holes have real depth and wall thickness, with a small radius where the real pressing
  has one (pressed steel is bent, not cut).
- Hub: boss, bolt circle(s) with hex heads on washers, hub cap (domed, flat or with a nut), any grease
  nipple repeated N-fold or placed on the axis only.
- Inner face: modelled to the same detail where it can be seen from outside or under the hull. A face the
  belt or hull always hides is not built.
- Double wheels are one model with two discs, mirrored about the mid plane, and a spacer between them.

### Idlers

Same construction as the road wheels of the set. Whether an idler has a tyre follows the real part (Leopard 1
style: rubber; Challenger 2 style: steel with a rubbing face and spokes).

### Drive sprockets

- Two toothed rings (or one, where the real sprocket has one) with a hub drum between them, as in
  `2-sprocket-sheet.webp`.
- **Teeth are uniform and exact:** one tooth profile, N copies, symmetric about the tooth's own centre line
  (drive and reverse flanks alike). Tooth count is the real part's.
- The teeth do not line up with the track pins in game (vanilla sprockets don't either). The user would like
  them to, but there is no known way to account for it: ignored for now (user, 2026-12-19).
- Teeth bolt-on or integral as on the real part; bolt-on rings carry their bolt circle.
- The tooth tips and flanks are worn bright (bare steel) where the track pins bear; the rest is painted.

### Return rollers

A small rubber-tyred roller on a hub, built like a road wheel of the set at its own scale. The reference roller
gets the same triangle budget as a road wheel (user, 2026-12-19).

### Track links

- Cast or forged link body with real form: guide horns, end connectors, pins and bushes, rubber pads where the
  real track has them, cut-outs and lightening holes.
- Built so a run of links reads as continuous: pin lines on the pitch, connectors interlocking.
- **Asymmetric links (wide grousers on one side) are allowed** but need the plugin: the game draws the same
  link mesh unmirrored on both tracks, so the left belt gets a mirrored copy of each link mesh at build
  (`research-sides.md`). The mesh is authored as the right-hand link, grouser on +x, origin at the body's centre;
  the part file's `width` is the body's width.
- Unpainted. The finish is bare cast steel, clean grey or rusted brown (top and bottom rows of
  `7-track-links-sheet.webp`). The vanilla shader has no condition effect on bare metal, so these are two
  separate base colour textures unless we add our own. Road-contact faces and pin bosses are polished
  bright by wear.

### Suspension units

Arms, bogies, volute and leaf springs, torsion bar ends and shock absorbers are modelled at real size from the
real part. Springs and coils are true helices; arms and bogies are cast forms with their bolts. The round and
symmetric rules apply to every turned part on them (pivots, bushes, spring coils).

## Detail and triangle budget

| Part | Triangles (LOD 0) | Source |
|---|---|---|
| Road wheel | 31,000 to 35,000 | reference lineup |
| Idler | 33,000 to 35,000 | reference lineup |
| Drive sprocket | 31,000 to 35,000 | reference lineup |
| Return roller | 31,000 to 35,000, as a road wheel | user, 2026-12-19 (the reference roller was about 4,400) |
| Track link | full detail at LOD 0; carried by aggressive LODs (below) | user, 2026-12-19 |
| Suspension unit | to be settled per part | |

- The count goes into roundness and real detail (bolts, pressings, lips, chamfers), never into noise.
- LOD levels follow vanilla (wheels 3, links 2; M26 counts in m26-pershing.md): every wheel, link and suspension part gets them (vanilla `WheelArray` keeps one
  baked mesh per LOD). Lower LODs keep the silhouette round: they cut detail and inner segments first, the
  rim and tyre segment count last.

### Track links: heavy, aggressive LODs

The user's decision (2026-12-19): track links keep their detail at LOD 0 and rely on heavy, aggressive use of
LODs, because a belt draws 80 to 200 links per side.

- LOD 0 only close up; each step down roughly halves the triangles or better, and the last LOD is little more
  than the link's outline (a block with the horn) for the far distance.
- Every LOD is the same link: same pitch, pin line, width and outline, so the belt never changes length or
  shape when a LOD switches.
- **Every LOD keeps the full texture set and its grime** (see "Grime at every distance"). A cheap far LOD is
  cheap in triangles, never in maps.

## How VehicleLit applies paint, wear and grime (read from the shader)

Read on 2026-12-19 from the compiled `Shader Graphs/VehicleLit` in `Sprocket_Data\sharedassets0.assets`
(D3D11 programs unpacked and disassembled; every variant, instanced ones included, does the same maths). Full
notes: `design\research-vehiclelit.md`.

- **Paint and wear (DPM green and blue):** paint shows by
  `paint = DPM.blue × (1 − saturate(3 × (DPM.green − condition)))`. A texel is fully painted while its wear
  value is at or below the vehicle's paint condition, and the paint is gone once wear is a third above it: a soft
  edge one third wide, not a hard cut. The colour is `lerp(BaseColour, camo × tint, paint)`; roughness and
  metallic go from the ARM values to the paint's own the same way.
- **Grime is procedural. DPM red does nothing.** The shader computes a grime factor from:
  - the baked ambient occlusion: `2 × (1 − ARM.red)` (cavities, and the dark side of anything shadowed);
  - an underside term from the vertex shader: surfaces facing away from the vehicle's up direction;
  - a height term from the vertex shader: lower on the vehicle is dirtier;
  - two per-vehicle numbers (the grime settings), which scale and offset it, then clamp to 0 to 1.

  It then takes `max(grime, DPM.red × grime)`, which is always just `grime`: the red channel has no visible effect.
  Grime blends the colour towards two grime colours (mixed by a noise texture inside the shader, sampled in the
  mesh's own UV0), pushes roughness and metallic towards the grime's values, and raises the bump height.
- **So for us:** the grime that shows comes from our **baked AO in ARM red**, from our geometry's normals (the
  underside term) and from where the part sits on the tank (the height term). DPM red is still written (as the
  vanilla layout has it) but cannot be relied on.

## Grime at every distance

The user's rule (2026-12-19): the grime layer must always be visible, so tanks far away never appear to have
clean tracks or running gear. With the shader's maths above:

1. **Two of the three grime sources never fade with distance.** The underside and height terms come from vertex
   positions and normals, so they hold at every LOD and every mip, as long as each LOD keeps true normals (no
   flattened or averaged-away undersides) and sits in the same place.
2. **The AO source must survive mips.** Grime from AO is `2 × (1 − AO)`; narrow dark cavities average up towards
   white in small mips, so a far link would lose its cavity grime. Running gear therefore bakes **broad AO as well
   as cavity AO** (the inside of the rim, between links, under the horns, the inner face of the wheel), and the
   ARM mip chain keeps the AO darker than a plain average: each mip level's AO is filtered so that the mean grime
   it gives (`2 × (1 − AO)`, clamped) matches the level above, instead of averaging the AO itself.
3. **Every LOD samples the same atlas.** Lower LOD meshes are reductions of LOD 0 that keep its UVs on the same
   charts. No LOD gets its own maps, an untextured material or a plain colour.
4. **No renderer drops the maps.** The instanced belt renderer, the baked wheel renderers and the shadow proxies
   all draw with the vehicle-material copy that carries our four maps.
5. **The UV0 scale sets the grime noise scale.** The shader's grime noise is sampled in our mesh's UV0, so our
   atlas UVs decide how big the grime blotches look. To be matched against a vanilla wheel's UV density before
   the first texture, so our grime blotches are the same size as vanilla's.
6. **Checked at distance:** every part is previewed at its lowest LOD with the smallest mip it will use, at full
   and at low grime, beside LOD 0.

## Textures

Every part ships the vanilla vehicle map set on `Shader Graphs/VehicleLit`, as in the reference sheets and
`ModuleOverhaul\design\baked-maps.md`:

| Map | Content |
|---|---|
| BaseColour | The bare surface under the paint (dark steel grey on painted parts), rubber, bare metal |
| ARM | R ambient occlusion (baked), G roughness, B metallic |
| Normal | Full normal map: fine casting and pressing texture, rubber grain, scuffs |
| DPM | R grime (written for the vanilla layout, but the shader ignores it), G wear order (edges, rims, tooth tips and bolt heads first), B paint mask |

- **Track steel is never painted (user, 2026-12-19):** link bodies, connectors, pins and wedges are bare track steel
  in every set (DPM blue 0); they never take the vehicle's paint or camo.
- **Track steel is the game's RHA (user, 2026-12-20):** its base layer is Sprocket's own RHAMetal base colour and ARM
  (metallic 0.95, smoothness about 0.33), its colour at 80 %, tiled once a metre, so links match the game's unpainted plates. The maps are
  read from the game's rhamaterial bundle (`tools\bundlemesh`, BM_LIST=1) into `TrackExpansion\Assets\source`, which
  stays out of the repo. Our edge wear and grime go on top.
- **Tank paint and camo.** Painted surfaces (discs, hubs, rings, sprocket bodies, suspension) take the
  vehicle's own paint, camo and paint condition, exactly like vanilla wheels: the model is drawn with a copy of
  the vehicle's VehicleLit material with our four maps swapped in. The flat green and sand in the reference
  sheets are paint jobs, not baked colour.
- **Grime is used** on running gear (external parts, like ERA tiles): dirt in pockets, round hubs and bolt
  heads, along the tyre edge and in link cavities. In game it comes from our baked AO, undersides and height (see "How VehicleLit applies"), driven by the game's grime
  setting. (The "no grime" rule of the module overhaul applies to internal modules only.)
- **Wear order:** rim edges, tyre-side lips, bolt heads, pocket edges and sprocket teeth wear first. Wear
  reveals bare steel.
- **Rubber: one finish for every part (user, 2026-12-19),** so wheels, rollers, idlers and pads from any set mix
  without clashing. Defined once in `Models\Rubber.cs` and read by every part; change it only there. From the M26
  photos (reference\m26\04, 05, 11, 12): aged charcoal #141518 with a faint cool cast, the worn running face a touch
  lighter #1A1B1F; dead matt (smoothness 0.26, tread 0.34); fine grain in the normal map; a few hairline cracks
  running round the tyre sides; no paint
  (DPM blue 0). Paint overspray on the tyre side is not shown.
- **Uniform texture follows uniform geometry:** surface texture (casting grain, rubber grain) has no seams at
  sector joins, and the atlas layout repeats nothing that breaks the symmetry (no single painted stencil).

### Atlas layout (as the reference sheets)

- One square atlas per part.
- **Wheel face:** the face is projected flat onto a circle (planar UV along the axle), so the face texture is
  round and centred: one circle per face, or one shared circle for both faces where they are mirror copies.
- **Tyre and rim bands:** unrolled into straight strips (U along the circumference, V across the profile),
  placed beside and below the face circle.
- **Track link:** the link's faces laid out in charts, plus strips for the pad and pins.
- Texture density matched across a part so the tyre and the face read at the same sharpness.

## Preview sheets

Every model is shown for approval the same way as the reference sheets, rendered with `Prerender\Lit.cs`:

1. Top row: three quarters, face on, edge on, and three quarters with a paint colour applied.
2. Bottom row: BaseColour, Normal, ARM, DPM (and height where used).
3. Track links: single link and a run of five, at full and at low condition.
4. Triangle count printed under each model, as in the lineup.

Run: `dotnet run -c Release -- <out folder> tracks [model name]` from `Prerender` (mode added with this guide).

## Getting parts into the game

- **Registering new parts works** (checked 2026-12-19 against Module Overhaul): a postfix on
  `PartDefinitionIO.LoadAllPartDefinitions` builds each part from its JSON with the game's own
  `PartDefinitionIO.DeserializePartDefinitionJSON` and appends it; a prefix on `PartLocalizationIO.GetPartLocalization`
  gives the name and description; `GameIcons.Initiate` takes the icon. Proven in game: the last log shows
  "Registered 24 Module Overhaul part(s)" and Ammunition Overhaul's "Registered 5 mod part(s)". Pattern:
  `ModuleOverhaul\Parts.cs`.
- **Meshes are the new part.** Module Overhaul points each part at a vanilla mesh GUID as a stand-in, hides it and
  draws its own model on a child object. That cannot work here: the game merges an axle's wheels into one baked
  mesh (`WheelArray.CombineArray`) and draws belt links instanced. So our meshes go into the game's own slots
  before those steps run: the wheel array's `wheelLODs` (0x100), `wheelShadowProxy` (0x108) and interaction mesh
  arrays (0x110, 0x118), filled from the `IVehicleMesh` its `wheelMeshLoader` (0x180) loads by `meshGuid`; and
  the belt's `segmentLODs` / `segmentAltLODs`. Then merging, LODs, colliders, the left-side mirror and the
  instanced belt all stay vanilla. The material is a copy of the stand-in's VehicleLit material with our four
  maps, as `RangefinderLook` does. Exact hook to be found when the first wheel is wired in.

## Checks

`TrackExpansion\Models\RunningGearKit.cs` builds the revolved and patterned geometry and `Check` tests a model
before it is shown:

- every ring vertex at its radius (round, 0.01 mm);
- the mesh's bounding diameter and width equal the part file's numbers (scale-to-fit, 0.1 mm);
- the axle centred on the origin;
- N-fold symmetry: rotating the mesh by 360/N degrees maps every vertex onto a vertex (uniform, 0.01 mm);
- mirror symmetry where the model declares it.

A model that fails a check is not previewed until it is fixed.

## Not settled yet

- Where to hand our meshes to the wheel array and the belt (see "Getting parts into the game").

- The LOD count and distances for links and wheels.
- Which X direction is a vanilla wheel's outer face (the left side is a mirror: `research-sides.md`)
  (measure a vanilla mesh before the first model).
- The names of the two grime settings and the grime colours in the material buffer (read them off a live vehicle material).
- Condition on unpainted parts: the shader has none (`research-vehiclelit.md`). Rusty vs clean links are two
  base colour textures; a rust look that follows condition would need our own handling. User to decide.

## Cast forms (user, 2026-12-22)

Cast parts (track shoes, connectors, horns; later hubs, arms, bogies) are modelled as castings, not as turned and
extruded pieces butted together: those read as tubes welded together. `Models\Cast.cs` describes a casting as one
signed distance field of rounded primitives merged with smooth unions (every joint filleted, every edge rounded). It
meshes the field with surface nets (1.25 mm grid), then reduces it by quadric edge collapse. The reduction refuses any
collapse that moves a triangle off the true surface (0.12 mm at LOD 0) or makes its corner normals disagree with
its face (beyond 12 degrees at LOD 0, 37 at LOD 1) more than before; it relaxes vertices first and retries edges
after each collapse. Every prism edge and outline corner is rounded: a sharp crease cannot be meshed cleanly. Check
layouts with the wireframe view (`wire <part>`). Mirror-symmetric castings are meshed as the +x half and mirrored. Separate real parts (pins, bushes, bolts) stay
kit parts.
