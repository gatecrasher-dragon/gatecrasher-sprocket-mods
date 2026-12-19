# Breech models (user request, 2026-12-16)

Status: the six basic designs were approved 2026-12-16, and the request to texture them was taken as approval of the higher-poly pass. Hidden faces were removed and a first textured version was rendered and sent the same day; the textures are not approved yet. Nothing is in the mod.

## What the user asked for

- Six very low poly example breech models, clay first.
- They will be animated later, so every design is the same three groups:
  - **Base:** where the cannon bolts to the elevation drive. Always static. Includes one half of the recoil cylinders.
  - **Breech:** the whole breech ring and its half of the recoil cylinders. Recoils.
  - **Breech block:** the block that slides open when the gun needs loading.
- The main difference between models is the arrangement of the recoil cylinders: one each side (wide), two underneath, two above, and a more modern one with four smaller cylinders.
- Recoil cylinder size is consistent across the models.
- Roughly the same total area for each, but some wider, some taller, some balanced.
- Art style matches the magazines (the user first wrote "shells" and corrected it).
- Sharp corners on the breech: the breech is resized along its depth, so nothing on its corners may be curved in a way a stretch would distort. Recoil cylinders are round; round parts along the barrel axis are fine.
- The breech's hit box and obstruction limits should follow the selected model (feasibility notes are in loading-position.md, "Breech models").
- Second round (same day):
  - Check the space the models occupy against the default breech.
  - Drop the over/under model and add another modern breech look.
  - The cylinder between the breech and the base plate must stretch as the breech recoils.
  - Bigger bolt heads on the base plate.

## The default breech (from disassembly)

- `CannonBlueprint.RecalculatePhysicalValues` sets `breechSize` = (4 x calibre, 2 x calibre, 3 x calibre + propellant length). `Caliber` and `PropellantLength` are millimetres (ushort, blueprint +0x32 and +0x30).
- `CannonBreech.OnCannonBuild` centres the box on the bore: centre (0, 0, -depth / 2), size `breechSize`. So it runs from the breech's front face back, 2 calibres each side of the bore and 1 above and below.
- Cross-section: 8 square calibres.
- The first round of models was too big: 10.8 to 12.6 square calibres, and a fixed 5.6 calibres deep whatever the propellant.

## The six clay models (second round)

Units are calibres. Frame as the game's breech: front face at z = 0, breech back along -Z, barrel forward, x across, y up. Every model is 3 calibres + propellant deep, as the default.

| Name | Recoil system | Across x up | Area | Outside the default box | Block slides |
|---|---|---|---|---|---|
| side | one cylinder each side | 4.00 x 2.00 | 8.0 | nothing | down |
| under | two underneath | 2.60 x 2.99 | 7.8 | 1.0 below | sideways |
| over | two above | 2.60 x 2.99 | 7.8 | 1.0 above | down |
| big_under | larger cylinder under (radius 0.46), smaller over (0.33) | 2.40 x 3.30 | 7.9 | 0.78 below, 0.52 above | sideways |
| quad | four small at the corners | 2.65 x 2.65 | 7.0 | 0.32 above and below | sideways |
| sleeve | one sleeve around the barrel | 2.83 x 2.83 | 8.0 | 0.42 above and below | sideways |

- Every model except "side" is narrower than the default (0.6 to 0.7 calibres spare each side).
- Cylinder radius 0.4 calibres; the four small ones are 0.283 (the same total cross-section as two).
- Third round (user, same day): the diagonal design was dropped for big_under. Its two cylinders have the same total cross-section as a normal pair.
- Fourth round (user, same day: "in principle I like the designs"): big_under was too tall, so its cylinders now sit against the barrel sleeve (3.96 tall became 3.30, ring widened from 2.05 to 2.40 to hold the area). The quad's cylinders moved in from 1.05 to 0.97 off each axis; its area fell from 7.9 to 7.0 because the ring was left alone.
- Triangles: 844 (side, under, over, big_under), 1,348 (quad), 400 (sleeve).
- The base is the part that stretches with propellant length (flange, sleeve, cylinder bodies). The breech ring is a fixed 2.6 calibres long.
- Recoil: the breech group carries a tube inside each base cylinder and one inside the barrel sleeve, 2.2 calibres long, so the cylinders lengthen in recoil with no gap and all three groups stay rigid. Preview travel: recoil 1.6 calibres, block 1.5.
- Not settled: with very short propellant (under about 1.5 calibres) the base is shorter than the recoil travel shown; the travel or the split would need a rule.
- Not settled: the open block sticks 1.5 calibres out of the ring (below or to the side). Whether that needs clear space is the user's call.
- My choices: which way each block slides, the concentric sleeve as the second modern look, and the two radii on big_under.

## Higher-poly pass (user, 2026-12-16)

The user approved the six basic designs ("I approve the basic designs") and asked for higher poly, with the breech ring and the sliding block given their curves as in the third reference photo (a sliding-block breech, open and closed). Rendered and sent the same day; this pass is not approved yet.

- Layouts, sizes and the three groups are unchanged from the table above.
- **Angular, not rounded (user, same day, with a sixth reference picture: "Get rid of the rounded corners. I want them to look harsher, more angular and rough"):** the ring's corners and rear edges are now single narrow flat bevels (0.1 and 0.08), the U's lip is one flat bevel, the lugs are half-hexagons (octagons on the four-small design), and the base plate and the sleeve design's collar have flat-cut corners. The U opening, the block's groove and the turned parts (cylinders, sleeves, retainer) stay round. The description below is the earlier rounded version where it differs.
- **Lugs match the cylinders (user, same day):** the half-hexagon lugs read as lower poly than the cylinders, so the lugs are round about the piston again, with the cylinders' 24 facets and the facets lined up. Piston tubes and washers are 24-sided too. The lug's sides and buried end stay flat. Triangles after this: 3,472 (side, under, over, big_under), 4,916 (quad), 1,888 (sleeve).
- **Breech ring (earlier, rounded):** rounded corners (0.22), rear edges rounded off, a U-shaped loading opening (0.62 half-width, round bottom about the bore) with a lip bevelled out to 0.74, and the chamber mouth (0.52) through the front wall.
- **Sloped rear edge (user, same day, with a fifth reference photo of a bare breech ring):** on every design the ring's rear edge is chamfered on the side opposite the block's slide (block goes down: top edge). One flat slope, starting 1.0 calibre ahead of the rear face and falling 0.7 calibres by the rear face. It runs over the rear of the cheeks and the rear wall, and clears the closed block. The sizes are my choice.
- **Block:** a curved loading groove across the end that passes the bore; open, it completes the round bottom of the U. A square crank slot in the far end and a round firing-mechanism retainer on the rear face.
- **Open travel** is now per design, so the groove ends up about the bore: ring half-length along the slide + 0.05 (1.05 to 1.47 calibres).
- **Lugs:** round about the piston, with washer, hex nut and thread end. The four-small design has plain round lugs and no nuts (its pistons sit inside the ring's outline).
- **Base:** turned sleeve and cylinder bodies with glands, bands and stepped caps; flange with rounded corners; bolts are hex heads on washers.
- The ring is a fixed length and only the base stretches with propellant, so none of the ring's or block's curves is ever stretched. Everything on the base is turned about the barrel axis or flat.
- Triangles (angular version): 3,304 (side, under, over, big_under), 4,564 (quad), 1,888 (sleeve).
- The reference photos were pulled out of the session transcript to `scratchpad\breeches\refs` (ref1 to ref4). Shapes are by eye; nothing is copied from a named gun.

## Hidden faces and textures (user, 2026-12-16)

Request: remove unused or unseen faces to save triangles, then texture in layers as the magazines are, with a preview (normal maps, PBR, specular). Almost-new parts: glossy white paint, shiny unpainted metal, scratched around the corners, particularly the loading groove and the breech block. The user also asked for a permanent, small renderer, because many more models and textures will follow.

Faces removed: each lug's buried end, the ends of the piston tubes and the length of every sliding tube that never leaves its sleeve, the webs' buried sides, and the doubled ring at the start of each cylinder body. The block's front face stays: it shows once the block is open.

Triangles, without the barrel stub (before, after): side, under, over and large-under 3,380 to 3,150; four small 4,824 to 4,270; concentric 1,796 to 1,794. The corner wear is drawn as strips on top (as on the magazines), which adds 1,084, 1,452 and 908 triangles, so the drawn total went up, not down.

Materials (my choices, not yet approved):
- glossy white paint on the base, the breech ring and the lugs;
- machined bare steel on the block, the slot it runs in, the chamber mouth, and the nuts, bolts and washers;
- polished steel on the sliding tubes;
- corner wear in three grades of paint strip (base light, breech ring normal, loading opening heavy) and one steel strip (block). The strips are alpha-clipped: they draw only where worn, so strips that overlap at a corner add up.

Layers, as in MagazineArt: metal, paint, scratches, wear. Each look has a base colour map, a normal map and a mask (metallic, occlusion, smoothness). Surface maps are 512 x 512 and tile every 0.2 m; edge strips are 64 x 1024.

## Where the code is

`Prerender` (the preview tool whose shared files are compiled into the mod):
- `Breeches.cs`: the generator (namespace Prerender.Breeches; System.Numerics only, so it can be compiled into the mod later);
- `BreechArt.cs`: the layered materials;
- `BreechPreview.cs`: the preview sheets;
- `Lit.cs`: the permanent lit renderer (namespace Prerender.Lit), for any model. Fill a `LitMesh`, give a `LitMaterial` per material number, call `LitRenderer.Render` per view, and `LitRenderer.Sheet` to lay the pictures out with labels.

Run: `cd Prerender; dotnet run -c Release -- out breeches`. Pictures go to `out\breeches`.

None of these four files is in the mod's compile list yet. The old clay tool in the session scratchpad is superseded.

Not done: the mod side (Unity meshes and HDRP materials from these, model selection, hit box, animation). The preview assumes a 75 mm gun for texture scale.

## Grain direction and softer wear (user, 2026-12-16)

Request: "Rotate the texture in the breech. We need to reduce the harshness of the wear on the breech block somehow. Equalize it with the scratches overlay, maybe." One example first; apply to all if approved.

Done, shown on the "one each side" model only (`out\breeches\breech_example.png`, mode `breech-example`), not approved yet:
- my reading of "rotate": the machined-steel grain on the flat faces inside the breech (front of the slot, inner face of the rear wall, the block's front and rear faces) is turned a quarter turn so it runs along the block's slide;
- my reading of "breech block": the breech ring, whose paint wear was the harsh part. Paint wear now grades like the scratches: a shallow mark only dulls the gloss, and only the deepest part at the very edge goes through. Worn-through paint is a pale dull grey with a little glint (metallic 0.35) instead of mirror steel, which went black wherever it reflected something dark. The same rule applies to deep scratches on the painted surfaces. Wear amounts dropped (base 0.6, ring 0.85, loading opening 1.25).
- The steel block's own edge scuffs are unchanged.

The change is in the shared generator and materials, so every model has it; only the example was re-rendered.

## Loading opening scraped bare (user, 2026-12-16)

Request: "Make almost all of the paint be stripped off the inside face of the curve on the breech block that is behind the sliding block. As if rounds have been scraping as they were loaded."

Done on the example only, not approved yet: a new material (`Look.Scraped`, `BreechArt.ScrapedMap`) on the inside of the U-shaped loading opening in the ring's rear wall, lip bevel included. Bare steel with streaks and long scratches running the way rounds go in, and a few thin islands of dulled paint (roughly a tenth of the face). It is 0.65 metallic with a soft sheen rather than a mirror, so it does not go black where it reflects something dark. Those faces no longer carry wear strips, which saves 108 strip triangles on the side model (1,084 to 976). The rear face around the opening keeps its heavy paint wear.

## Autocannon breeches (user, 2026-12-16)

Request: two autocannon models, clay first. Large calibre based on a 40 mm Bofors: no sliding block; mostly a rectangle, with a cylinder in front that has a slot cut out on each side to show the recoil cylinder inside, and gussets at the rear of the front cylinder to mount it. Small calibre like a 20 mm Hispano: a rectangular lower base, and the breech slides back atop it as it fires. Do not draw the barrel, the magazine or additional equipment: the player adds those.

Clay models sent, not approved yet (`Prerender\Autocannons.cs`, mode `autocannons`, pictures in `out\autocannons`). Two groups each, no block. Shapes are generic, by eye.

| Model | Static base | Recoiling part | Envelope (calibres) | Area | Travel | Triangles |
|---|---|---|---|---|---|---|
| Large | box, slotted round housing, flange with four gussets, guide tube | recoil cylinder with three collars, seen through the slots | 3.0 x 2.80 | 8.4 | 1.2 | 1,628 |
| Small | bed with two rails, front yoke with a sleeve | long body, front tube inside the sleeve, rear buffer | 2.6 x 2.65 | 6.9 | 0.85 | 574 |

- Only the box (large) and the bed and body (small) stretch with the propellant; the housing, flange and yoke keep their size.
- Both carry a raised rim on top where a feed would sit; no magazine or feed is modelled.
- My additions, not asked for: the yoke and telescoping tube on the small model (so the barrel has something fixed to sit on while the body goes back), the guide tube in the large housing (so the slots are never empty), side cover plates, bolts and rear buffers.
- Open: which calibre splits small from large; the travel figures are guesses.

Correction (user, 2026-12-16): "I want the breech block to connect to that cylinder inside the slotted cylinder, so that the whole thing recoils when fired." On the large model the box is now in the recoiling group, fixed to the rear of the recoil cylinder; only the slotted housing, its flange and gussets, and the guide tube stay put. In recoil the cylinder shows between the flange and the box. Triangles are unchanged at 1,628 (static 788, recoiling 840). The table row above is out of date on this point. Sent, not approved yet.

Correction (user, 2026-12-16): "Feed rim is unnecessary- magazines and feed straps may mount on any side." The raised feed rim is removed from both models, and no side of either breech is marked as the feed side. Now: large 3.0 x 2.70 calibres, 1,596 triangles; small 2.6 x 2.60 calibres, 542 triangles. Sent, not approved yet.

## Textures approved for the cannons; autocannons textured (user, 2026-12-16)

- User: "I approve that design for the texture of the cannons, do it for all of them." The grain along the slide, the softer paint wear and the scraped loading opening are on all six cannon breeches. All sheets in `Prerender\out\breeches` are re-rendered.
- User: autocannons "will be black, like the box magazine model. Mimic the wear and scratches on the cannons." And: "Let's see if we can re use any textures across these models".
- Autocannon clay models approved (by the request to texture them), with the feed rim removed and the large model's box recoiling.

Autocannon materials (sent, not approved yet):

| Part | Material |
|---|---|
| Large: housing, flange, gussets, box, cover plates, rear buffer | satin black paint; heaviest wear on the slot edges |
| Large: recoil cylinder | polished steel; collars and guide tube machined steel |
| Small: bed, rails, yoke, body, ribs, rear buffer | satin black paint; heaviest wear on the rails |
| Small: front tube | polished steel; sleeve, bed top and cocking lug machined steel |
| Both: bolts | machined steel |

Reuse:

- The autocannons use seven materials. Three are the cannons' own, unchanged: machined steel, polished steel, scuffed steel edge.
- The four black paint materials (surface, and light, normal and heavy edge wear) are built from the white paint's layers with the same seeds. Checked in the preview: normal map, occlusion, alpha and metallic are identical to the white's; only colour and smoothness differ. So in the mod the black paint needs four colour maps and four mask maps and no normal maps: 32 textures for all eight models instead of 36.
- Black is the magazine's recipe (colour 0.043, 0.043, 0.047; smoothness 0.40; steel grey 0.50 under it; shallow marks scuff grey). Not done: making the magazine and the autocannons use one black paint map in the mod.
- If the black were as glossy as the white, the mask maps would be shared too (28 textures). Not done: the magazine's black is satin.

Triangles (drawn, with wear strips): large 1,494 + 536; small 542 + 456.

Preview: `autocannons` (textured), `autocannons-clay`, `all-breeches` (all eight, two views: `out\breeches\all_breeches_rear.png`, `all_breeches_front.png`).

## One paint for breeches and magazines (user, 2026-12-16)

User: "Let's match the gloss, and swap the magazine texture to match", "Make sure the drum magazine uses the same texture."

- The black paint now has the white's gloss (0.90). Checked in the preview: for the surface and all three edge strips, the black's normal map, occlusion, alpha and mask (metallic, smoothness) are identical to the white's. Only the colour maps differ: 28 textures for the eight breech models instead of 36.
- `BreechArt` has one paint recipe for any colour: `PaintSurface(r, g, b, scratches)` and `PaintEdge(r, g, b, wear class, wear)`. Dark colours scuff grey and show a darker steel (0.50) where worn through; light ones show the pale steel (0.78).
- In the mod: `Prerender\Breeches.cs` and `Prerender\BreechArt.cs` are now compiled into the DLL, and `MagazineArt` builds the box and drum magazine paint (both use the one painted material) from those two calls with the magazine's colour, scratch and corner-wear settings, normal wear class. The old satin paint code is removed; the shell tray's bare metal is unchanged. Built and installed. Not checked in game.
- The magazine's edge strips are still drawn in full (no alpha clip), as before; the breeches' strips will need the clip when they go into the mod.
- Preview: mode `feed` draws each autocannon breech with a box and a drum magazine (`out\autocannons\autocannons_with_magazines.png`). The magazine shapes there are a preview-only copy of the mod's generator (`Prerender\MagazinePreview.cs`), drawn empty and, at the user's request, at half size.

## Recoil animation (user, 2026-12-17)

Request: animate the recoil of the mod's breech models only. "Many cannon recoil animations feature the breech
sliding back slowly, but I want ours to come back almost as fast as it fired. After we've decided on how far it
slides back, we will make a new barrel animation that matches it."

Built, untested in game (BreechModels.Fired/Stroke/Current; hooked in AutocannonFirePatch's FireInternal postfix,
which runs for every cannon):
- The model's recoil group no longer copies the game's barrel recoil; it runs its own stroke from the shot: back in
  0.05 s (fast start, ease-out), out again in 0.075 s (ease-in-out, so it settles onto the buffer). The game's
  barrel still recoils its own slow way until the matching barrel animation is made.
- If the breech object itself rides a recoiling barrel, the base is still held still against it and the stroke is
  added on top.
- Autocannons: the stroke is shortened to fit 80% of the shot interval at the gun's rate of fire; a shot before the
  breech is home starts from where it is.
- Travel (proposed, waiting for the user's decision): cannons 1.6 calibres (the designed figure), cut short on
  short propellant so the tubes never leave their cylinders: min(1.6, inner - 0.2), inner = min(2.2, propellant
  - 0.03), floor 0.1 calibres. So full travel from about 1.85 calibres of propellant up. Autocannons unchanged:
  large 1.2, small 0.85 calibres (not checked against short propellant).
- [User] "Longer, up to 2": cannon travel is now 2.0 calibres (Art.Breech.RecoilTravel 1.6 -> 2.0, shared with the
  preview). The tubes drawn outside their sleeves grow to 2.2 calibres (the most the base holds), so they keep
  0.2 calibres inside at full recoil. Full travel from about 2.25 calibres of propellant; shorter propellant cuts it
  (inner - 0.2). Next: a barrel recoil animation matching this stroke and distance.
- [User] "Yes, match barrel": every recoiling barrel of a gun with a breech model now takes the breech's stroke and
  distance (BreechModels.DriveBarrels). The game's VisualizeRecoil coroutine sets each barrel to restZ - distance
  (RecoiledBarrel.SetRecoilDistance, from disassembly) every frame while it runs; BreechModels.Tick now runs in
  LauncherTicker.LateUpdate (after coroutines) and writes restZ - travel x stroke every frame, so the game's slow
  recoil never shows. Metres are converted by the barrel parent's scale against the model root's. When the breech
  object rides a barrel, the base is held still against the same stroke. Guns without a model (launchers) keep the
  game's recoil. Untested in game; recoil physics (the game's recoil force) is not touched.
