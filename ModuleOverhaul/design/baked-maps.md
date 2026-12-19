# Baked maps for mod models (2026-12-18)

[User] "make sure we include wear, pbr maps on these assets, including the ones we made earlier- but anywhere
we're using the tank materials and camo, we need to make sure it follows the vanilla camo condition"; "we will not
be using grime"; "let's see if we can bake ambient occlusion shadows into a texture layer for all our assets. UV
map? if it has to stretch as it scales, that's okay".

## Vanilla part materials (read from the game's bundles)

Every vanilla part material (`VehicleMaterialConfiguration`) has four maps on the `Shader Graphs/VehicleLit`
shader (`VehicleMaterial.NewVehicleMaterial(shader, baseColour, arm, normal, dpm)`):

- **BaseColour** (BC1, sRGB): the bare surface. Painted parts show a dark steel grey (~0.32) here: what shows where
  paint wears through. The paint job tints the painted areas.
- **ARM** (BC1, linear): R ambient occlusion, G roughness, B metallic.
- **Normal** (BC3).
- **DPM** (BC7, linear): R grime (where dirt settles: flats high, edges low), G wear order (edges, corners and
  scratches bright: those wear through first as the condition drops), B paint mask (1 painted, 0 bare; e.g. the
  .50 cal is 44 % unpainted). A unused.
- The painter (`PainterSettings`) sets paint, camo and `Weather(condition, grime)` on the material
  (`_PaintCondition`, `_GrimeAmount`), with `_PaintCoordMatrix` for camo coordinates.

Decoded with: scratchpad tools `unfs` (UnityFS/LZ4 bundle unpacker) and `bc7` (BC1/BC3/BC7 decoder to channel PNGs).
Unity's editor could not run batch mode (licence token unavailable without the Hub running).

## What the mod does (Models\Bake.cs, BakedLook.cs)

- `Bake.Unwrap`: charts = triangles joined across edges with the same position and metre uv on both ends (flat,
  no stretch); charts shelf-packed into one square atlas at the largest density that fits (1024: FCS ~1 texel/mm,
  battery stack 0.5, stereo 0.73).
- `Bake.Run`: per texel occlusion (32 cosine rays, 6 cm, BVH), distance to sharp edges (faces at > ~35 degrees;
  open edges ignored, so markings laid on a face do not wear as edges), scratches (chart uv) and noise. Output in
  the vanilla layout: base colour, ARM, normal, DPM (R 0: no grime).
- Finishes per model (`Bake.Rangefinder`, `Bake.Battery`, `Bake.FcsMechanical`): tank paint (DPM blue 1, wear
  order in DPM green, condition applied by the game's shader), and fixed-wear finishes (paint chips to steel,
  scuffed plastic, rubbed metal with darker cavities, glass).
- In game: baked once per session on a worker thread (~1 s per model), textures compressed. Painted models
  (rangefinders) use a copy of the vehicle's own VehicleLit material with the four maps swapped in, so paint, camo
  and condition go on as on vanilla parts; texture slots are found by matching `VehicleMaterial.TryGetMaterialTextures`.
  Unpainted models (batteries, Mechanical FCS) use HDRP/Lit with base colour, mask and normal maps.
- The stereo rangefinder is baked at its default baseline; other baselines reuse the atlas, so the pipe's maps
  stretch with it (accepted by the user).
- Preview: `Prerender <out> baked [fcs|battery|stereo]`; sheets in design\*_baked.png (stereo shown at conditions
  1, 0.6, 0.3, 0.05, assuming worn where DPM green > condition).

## Not verified

- In game: nothing yet (built, not deployed: the game was running). Check the log for "Vehicle material '…'" (the
  slot names found) and "Baked …" lines.
- Whether the game's shader reads DPM green as "worn where above the condition" exactly (preview assumes so).
