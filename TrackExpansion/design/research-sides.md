# Research: how the two sides of a tank are built (mirroring of links and wheels)

Read-only research, 2026-12-19. Game: Sprocket, Unity 6000.3.21f1, IL2CPP. Disassembly with `tools\disasm`;
VAs are image VAs (base 0x180000000).

The user's question: "check how tracks are used on both sides of the tank. is one side mirrored? I need to know
if asymmetrical tracks are possible - the type with wide grousers sticking out".

## Verdicts

| Part | Left side | Evidence |
|---|---|---|
| Track assembly (whole track) | **Moved, not mirrored, not rotated.** Local position x = ±(track separation / 2); no scale or rotation per side. | `TrackAssembly.BuildTrackBlueprint` 0x18206CFEF: `test flags,1` → `xorps x, -0.0` (negate) → `VehicleTransform.set_LocalPosition` |
| Track belt (links) | **Moved, not mirrored.** The belt is shifted sideways by ±(width × 0.5 + constant); the same link mesh in the same orientation is drawn on both sides. | `TrackBelt.TrackBuild` stores the flags at +0x1CC; the only reader, `TrackBelt.ExecuteBeltBuild` 0x18209C8C5, negates that offset for the left. `BeltSegmentModelInfo.GetLocalScale` (0x182063E10) is width / thickness / pitch ratios, all positive. `SegmentToMatrixJob.Execute` (0x181D01DE0) has no sign flip. |
| Road wheels, idlers, sprockets, rollers | **Mirrored.** The axle's wheel holder gets `localScale.x = scale × −1` on the left side, `× +1` on the right. | `AxleBogie.Build(position, scale, left)` 0x182062927: `left ? -1.0 : 1.0` (constants at 0x183FCCD60 / 0x183FCBCCC) multiplied into x, then `Transform.set_localScale_Injected` |

`TrackBuildFlags`: Left = 1, Right = 2 (`TrackAssembly.buildFlags` at +0xD0, set in `TrackAssembly.Build` from the
powertrain node's side).

## What this means for asymmetric links (wide grousers on one side)

- The link mesh's +x end faces the vehicle's right on **both** tracks. A grouser built on the +x end would stick
  out on the right track and **into the hull** on the left track. Out of the box, asymmetric links are not
  possible.
- **They are possible with a mod-side swap (recommended):** for the left track's belt (`buildFlags == 1`), give
  that belt mirrored copies of the link meshes (x negated, winding reversed, normals and tangents fixed) in
  `TrackBelt.segmentLODs` / `segmentAltLODs`, before the instanced renderer is made from them
  (`TrackBelt.CreateBeltRenderer`, 0x18209D400, reads the belt's meshes). One mirrored copy per link type per
  LOD, made once and cached. The authored mesh stays the right-hand link.
  - Patch point: a postfix on `TrackBelt.ExecuteBeltBuild` (large, main thread) or a prefix on
    `CreateBeltRenderer`, both well above the "tiny method" size that crashed before. To verify in game: that
    the renderer reads the arrays at creation and not again later.
  - The editor's non-instanced fallback renderer (`TrackBeltRenderer`, one MeshFilter per link) must get the
    same swap, or the left belt looks wrong in the designer only.
- **Not recommended:** a negative `beltLocalScale.x` in `SegmentToMatrixJob`. It is a Burst job (never patched),
  and `Graphics.RenderMeshIndirect` with a negative-determinant matrix turns the faces inside out under back-face
  culling.
- **Width and fit:** scale-to-fit uses the part file's `width` for the x scale. For an asymmetric link, `width`
  is the main body's width and the mesh origin is the body's centre, so the wheels line up with the body; the
  grouser hangs outside the stated width and scales with it. To verify: whether the belt collider
  (`segmentDimensions`) and the clearance to the hull and fenders use `width`, so a grouser outside it can clip
  fenders or neighbouring parts.

## What this means for wheels

- Wheels are mirrored on the left by negative x scale, so one wheel model serves both sides and its outer face
  points out on both. The model is authored for one side (the right, +x scale); which local X direction is its
  outer face is still to be read off a vanilla wheel mesh.
- Negative scale on the wheel holder means the baked wheel meshes are drawn with a mirrored transform: Unity
  flips the winding for negative-determinant renderers, so nothing extra is needed for our models. Asymmetric
  wheel details (a cast number, a one-sided hub feature) come out mirrored on the left, as on a real mirrored
  pair; the style guide forbids one-off features anyway.

## Open items to verify in game

- The left belt with a test asymmetric link and the mesh swap in place (designer and battle).
- Grouser clearance to fenders and hull side.
- Which X direction is a vanilla wheel's outer face.
