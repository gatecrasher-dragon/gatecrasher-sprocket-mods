# Research: the VehicleLit shader (paint, wear, grime)

Read-only research, 2026-12-19. Source: the compiled `Shader Graphs/VehicleLit` in
`Sprocket_Data\sharedassets0.assets` (Shader object at about byte 269,000; one platform, D3D11 (id 4); program blob
2,834,478 bytes, LZ4, three chunks; 440 DXBC programs, 328 pixel and 112 vertex). Unpacked and disassembled with a
scratch tool (`shx`: finds the platform table after the shader name, LZ4-decodes, cuts out each DXBC and runs
`D3DDisassemble` from Windows' `d3dcompiler_47.dll`). Unity strips the variable names from the bytecode, so names
below come from the shader's property list plus what each value does in the code.

## Material properties (in the order the shader declares them)

`_BaseColour`, `_ARM`, `_DPM` ("Dirt-Paint-PaintMask Maps"), `_NormalMap`, `_PaintTexture`, `_PaintTint`,
`_PaintRoughness`, `_PaintMetallic`, `_PaintCondition`, `_Saturation`, `_GrimePrimary`, `_GrimeSecondary`, `_Up`,
`_GrimeAmount`, `_GrimeSettings`; keywords `_SPROCKET_INSTANCING`, `_HIGH_QUALITY`; one shader-internal texture
(`_SampleTexture2D_7e72…_Texture_1`).

Per-material buffer (`CB2[18]` in the non-instanced GBuffer pass, `CB6` in the instanced forward pass), by use:

| Slot | Use in code | Likely property |
|---|---|---|
| [6].x, [6].y | roughness, metallic where painted | `_PaintRoughness`, `_PaintMetallic` |
| [6].z | wear threshold; also darkens paint (`min(c, 0.75)`) | `_PaintCondition` |
| [7], [10] | two grime colours (rgba), mixed by the internal texture's green | `_GrimePrimary`, `_GrimeSecondary` |
| [8].x | saturation of the camo colour | `_Saturation` |
| [9].xyz | camo colour multiplier | `_PaintTint` |
| [16].x, [16].y | grime remap: `saturate(lerp(y, x, …))`, y also scales the AO/underside term | `_GrimeAmount` / `_GrimeSettings` (unconfirmed) |
| [16].z | bump height offset under grime | `_GrimeSettings` (unconfirmed) |
| [17].y, [17].x | roughness and metallic of grime | `_GrimeSettings` (unconfirmed) |

## The maths (GBuffer pass, `ps 0140`; identical in the forward and instanced variants)

Textures: BaseColour, ARM (R AO, G roughness, B metallic), DPM (R, G wear, B paint mask), normal, camo
(`_PaintTexture`, sampled in a projection from the vertex shader, not UV0), and the internal texture `D` (UV0).

```
camo    = saturate-adjust(_PaintTexture × tint)
camo   *= 1 − D.r × (1 − min(condition, 0.75))            // paint dulls with low condition
paint   = DPM.b × (1 − saturate(3 × (DPM.g − condition)))
colour  = lerp(BaseColour, camo, paint)
rough   = lerp(ARM.g, _PaintRoughness, paint);  metal = lerp(ARM.b, _PaintMetallic, paint)

z       = [16].y × (2 × (1 − ARM.r) + underside) + height   // underside, height from the vertex shader
grime   = saturate(lerp([16].y, [16].x, z))
grime   = max(grime, DPM.r × grime)                        // = grime: DPM red has no effect
gcol    = lerp([7], [10], D.g)
colour  = lerp(colour, gcol.rgb, grime × gcol.a)
rough   = lerp(rough, [17].y, grime);  metal = lerp(metal, [17].x, grime)
bumpH   = grime + [16].z + paint × 0.125 − D.b × DPM.b + D.g × grime   // screen-space bump from this height
```

Vertex shader (`vs 0099`): `underside = saturate(−dot(normal, U) × s1)` and
`height = (dot(position, U) + U.w) × s2`, with `U` a direction (most likely `_Up`) and `s1`, `s2` scales from a
per-draw buffer. Both are per vertex, so they do not change with mips.

## Consequences

- Wear: a texel loses its paint once its wear value passes the vehicle's condition, over a soft band one third
  wide. High wear values (edges, scratches) go first, as `Bake.cs` already assumes.
- Grime ignores DPM red. What makes a part dirty in game: dark baked AO, faces pointing down, and being low on the
  vehicle. **This also applies to Module Overhaul:** the grime baked into DPM red for the ERA tiles has no effect
  in game; their in-game grime comes from their AO.
- Unpainted surfaces (DPM blue 0, e.g. track links, rubber) never show paint, so the vehicle's condition has
  no effect on them: there is no condition effect on bare metal. Rusty vs clean links (the
  reference sheet's two rows) are two different base colour textures, not a condition effect. A condition-driven
  rust look would need our own handling.
- The internal noise `D` is in UV0: atlas UV density sets the size of grime blotches and paint dulling.

## Open items

- Confirm the names behind [16] and [17] by reading a live vehicle material (`Material.GetFloat` /
  `GetVector` on `_GrimeAmount`, `_GrimeSettings`, `_Up`) in game.
- Extract the internal texture `D` to see its pattern and tiling.
- What `U`, `s1`, `s2` are (vertex buffer `CB3[15..17]`).
