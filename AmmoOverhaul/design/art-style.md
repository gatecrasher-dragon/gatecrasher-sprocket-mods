# Asset style guide

The look of every model and texture the mod adds (breeches, magazines, rounds, racks, launchers). A new asset
follows this unless the user says otherwise for that asset. Every model is approved by the user before its
texture is started.

## Models

- **Boxy, utilitarian, simple.** The part looks like what it does and nothing more.
- **Clean lines are not low poly.** Hard edges and flat faces are the look; the polygon count goes into detail
  and roundness instead. A finished module runs 12,000 to 35,000 triangles (driver panels about 12,000 to
  18,000, the FCS boxes 23,000 to 33,000), and that is right, not too much.
- **Not low-poly and not low-detail.** Simple means few ideas, not few faces: functional detail (slots, lips,
  retainers, flanges, bolts) is modelled, and round parts have enough segments to read as round.
- **Primitives first:** rectangles, cylinders and cones. Build a part from these before reaching for anything
  freeform.
- **Avoid curved or rounded corners.** Edges are hard by default. A curve is used where the part is functionally
  round (a bore, a drum, a loading trough), not to soften a box.
- **Always remove unused or unnecessary faces:** faces that can never be seen (buried, mated, inside a closed
  volume) are not built.
- **Shading:** flat faces stay flat. A surface that is round by function is smoothed across faces meeting at
  less than 60 degrees; sharper edges stay hard.
- **Scale by calibre.** Parts are sized in calibres so one design serves every gun.

## Detail that worked (modules)

Learned modelling the Module Overhaul parts (FCS boxes, driver panels, batteries, ERA). Code in
`ModuleOverhaul\FcsModel.cs`, `PanelKit.cs`, `DigitalModel.cs`, `DriverModel.cs`, `EraModel.cs`.

- **Segment counts:** 24 for anything you look at as round (knobs, gauges, washers, cable ends), 16 for small
  round bits (lamp lenses, bolt ends), 6 for hex heads. Never fewer to save faces.
- **Pressed metal is bent, not drawn.** Louvres and vents are real hoods: a curved profile (`1-(1-t)^2`), ends
  pinched in, a cut lip, a dark slot behind, about 22 by 8 segments each (`Louvre`). A flat dark rectangle
  standing in for a vent reads as greebling and was rejected.
- **Stamped panels over greebling.** A raised or recessed pressed panel (`Emboss`) with vents or ribs in it
  is better than scattered small boxes on a lid.
- **Fasteners are modelled:** a hex head on a washer with the bolt end cut flush in it; sunk bolts in a
  counterbore; screws at panel corners. They carry most of the "real object" read.
- **Panel kit:** gauges with bezels and needles, guarded toggles (the guard slim), rockers, lamps in guards,
  fuse rows, keys with legends, capped sockets. Build from the shared kit so every panel matches.
- **No open cables.** Every cable runs into a junction box or connector on or right beside the model; spare
  entries are closed with blanking plugs.
- **Mounting is what the part really has.** Ceiling-hung boxes get rails on top and no base; bolt-on armour
  gets rails or flanges and feet. Never a floating base nobody asked for.
- **Fixed-size parts are built to their exact part size;** resizable panels scale uniformly (all axes locked)
  so the detail never stretches. Only a plain block (Custom ERA) may stretch.
- **Set the material before each helper call.** A helper inherits the current sub, so a louvre built after
  a latch came out steel.
- **Texture density:** about 0.55 to 0.8 texels per millimetre on a module atlas.

## Textures

- **Solid colours.** A surface is one colour; variety comes from the relief and the gloss, not from painted
  patterns or pictures.
- **Full PBR set on every surface:** colour, a full normal map, a bump (height) map, and a specular response
  (metal and smoothness in the mask map of HDRP/Lit).
- **Re-use textures whenever possible.** One paint recipe and one set of metal maps serve every asset. A
  different colour of the same paint shares the normal and mask maps of its twin. A new map is made only when
  no existing one fits.
- **Texture detail follows calibre,** so a 20 mm part and a 120 mm part read the same.

## Palette

| Surface | Value | Used for |
|---|---|---|
| Charcoal paint | `#1C1C1E` | All gun hardware: cannon breeches, autocannon breeches, box and drum magazines |
| Machined steel | bare, slightly matt | Sliding blocks, slots, working faces, the inside of loading openings |
| Polished steel | bare, bright | Recoil tubes, rods, polished pins |

White paint was tried on the cannon breeches and dropped: it blew out in the game's light.

## Gloss

Smoothness, 0 = matt, 1 = mirror. Nothing should look wet or oiled: paint at 0.90 did, and was brought down.

| Surface | Smoothness | Where it is set |
|---|---|---|
| Charcoal paint (breeches, autocannons, box and drum magazines) | 0.74 | `PaintGloss`, `Prerender\BreechArt.cs` |
| Machined steel | 0.68 | `Machined`, `Prerender\BreechArt.cs` |
| Polished steel | 0.80 | `Polished`, `Prerender\BreechArt.cs` |
| Steel rubbed bare at a corner | 0.60 | `RubbedSmooth`, `Prerender\BreechArt.cs` |
| Shell tray metal | 0.68 | `TraySmooth`, `MagazineArt.cs` |
| Shell paint | 0.54 | strip value 0.46 + `GlossLift` 0.08, `Prerender\AmmoAtlas.cs` |
| Shell bare metal (rods, fuzes, bands) | 0.44 to 0.60 | strip value + `GlossLift` |
| Brass cases | 0.68 | strip value 0.60 + `GlossLift` |
| Obturators, tracer compound | 0.30, 0.22 | matt strips, no lift |

A new painted gun part takes the charcoal paint value; a new shell surface takes its strip value plus the lift.

## Wear

- **Grime** (dirt in cavities and broad patches, the vehicle's grime amount) goes on external parts that
  sit on the hull, such as ERA tiles. Internal modules carry none.

- **Painted parts** carry edge wear, in three strengths by how much the edge is handled (light, normal, heavy).
  It is drawn on narrow strips along the edges, not baked into the surface map.
- **Bare metal carries no edge wear** and no remnants of paint. There is no paint on it to wear through.
- **Scratches on paint:** light and random, and faint: strength 0.18 (`PaintFinish` in `Prerender\BreechArt.cs`).
  Shallow ones dull the gloss, deep ones reach the steel.
- **Scratches on bare metal:** fine and fainter still, 2.5 times finer than on paint and at 11% opacity
  (`MetalScratchOpacity`).
- **Scratches on rounds:** 2.5 times finer and at 25% opacity (`Prerender\AmmoAtlas.cs`).

## Ammunition

- **Noses stay round** (true ogives). The style goes into everything else: fuzes, plugs, tracers, driving
  bands, cap joints and steps are angular bevels with hard edges.
- **Cases are rimless,** straight and necked alike.
- **One shared sheet** (`Prerender\AmmoAtlas.cs`) textures every round, case and replay piece: one solid-colour
  strip per surface, three recipes only (enamel paint, machined metal, drawn brass). A new colour is a new
  strip, not a new texture. Colour stripes are their own strips, split into the model as rings.
- **No stencils or markings** on rounds.
- The shell paints are one family, mid-dark and low in saturation, taken from the earlier shell colours. The
  obturators use the charcoal `#1C1C1E`.
- The bag charge and the bag half of the two-piece APFSDS keep their own painted cloth.

## Not settled yet

- Wood and cloth have no rules of their own beyond what the bag-charge model already does. Rubber is matt
  black (smoothness 0.28) on browpads, hoods and grommets.
