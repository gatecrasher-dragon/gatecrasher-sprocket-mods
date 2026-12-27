# Research: the track link's mesh frame (origin, axes, part-file fields)

Read-only research, 2026-12-19. Game: Sprocket, Unity 6000.3.21f1, IL2CPP. Disassembly with `tools\disasm`;
VAs are image VAs (base 0x180000000). Offsets are current (FIELDS mode), not from the older API dump.

The question: where does the game put a link mesh's origin relative to the link's two hinge points, how is the
mesh oriented, and how do the `trackBeltSegment` fields (width, thickness, length, pitch, toothLength, pinHeight,
sprocket*) enter?

Tags: **[code]** = read from disassembly. **[mesh]** = measured from the vanilla link meshes (bounds read out of
the addressable bundles). **[inferred]** = deduced, not read directly.

## Verdicts

| Question | Answer | Basis |
|---|---|---|
| Mesh origin along the belt | **Midway between two consecutive hinge stations.** Each link is drawn at the midpoint of the chord between belt points i−1 and i. | [code] `SegmentPositionsToTransforms.Execute` 0x181CFB460 |
| Mesh origin across the belt (height) | **On the link's inner face, the face that runs on the wheels (y = 0).** The belt points sit on the wheels' rolling radius R. They are not on the pin line. | [code] `PlaceSegments` offsets the points by −pinHeight from a path built at R + pinHeight. [mesh] every vanilla link has body y ∈ [0, thickness] |
| Belt direction | **Local +Z runs along the chord**, from point i−1 to point i (the direction of increasing index). Positive-angle rotation is about the axle. | [code] `SegmentToMatrixJob.Execute` 0x181D01DE0 plus the `beltParent` rotation |
| Up axis | **Local +Y is the outer (ground) side**, away from the wheels. Guide horns point to −Y. | [code] the +Y normal is the same left normal that `GenerateBeltKeyPoints` uses to put the belt outside the wheels. [mesh] the horns of every vanilla link are at negative y |
| Axle axis | **Local X = the track's local X.** It is not swapped, and it is the same on both sides (see `research-sides.md`). | [code] |
| On the ground run | Mesh +Y points down to the ground and mesh +Z points to the **rear** of the vehicle. On the top run, +Y points up and +Z points forward. | [inferred] from the loop direction (see §3) |
| Where links pivot | Neighbouring links share the belt point at **(y = 0, z = ±chord/2)**: the inner-face corner, **not** the pin at y = pinHeight. | [code] for rendering. [inferred] that the physics keeps the points on radius R |
| `pitch` | The spacing of the belt points. The mesh is scaled in z by **beltPitch / part pitch** (1.0 unless the player changes the belt pitch). | [code] |
| `pinHeight` | The pin axis height above the inner face, in mesh y. It only lengthens the build path: the path is built on circles of radius R + pinHeight, so the **link count** is about round((L_R + 2π·pinHeight)/pitch). Then it is subtracted again, so the drawn links sit at R. It does **not** move the mesh. It is scaled by the thickness ratio. | [code] |
| `thickness` | Mesh y scale = belt thickness / part thickness. It is also used for the low-detail belt mesh and for mass. It does **not** shift the mesh. | [code] |
| `width` | Mesh x scale = belt width / part width. | [code] |
| `length` | Only goes into `segmentDimensions.z` (link box size). It does **not** scale the mesh. In vanilla it is the full z extent of the mesh. | [code] + [mesh] |
| `toothLength` | **Not read by the belt build.** `TrackSegmentComponentDefinition.Get` does not copy it into `BeltSegmentModelInfo`. In vanilla it equals the guide-horn depth below y = 0. | [code] + [mesh] |
| `sprocketWidthFraction`, `sprocketAxleOffset`, `sprocketAxleOffsetWidthScale` | They size and place the **sprocket wheel**, not the link (`TrackAssembly.SyncSprocketWidthWithBelt`). | [code] |
| `sprocketOffsetThicknessMultiplier` | Scales the path radius on wheels with BeltWheelInfo flag 4: r = (R + pin)·(1 + thickness·k). Vanilla uses 0. | [code]. That flag 4 marks the toothed sprocket is [inferred] |

### For a link whose hinge pins are exactly `pitch` apart

Model the link so that:
- the mesh origin is midway between the two pins in z;
- y = 0 is the inner face, the face that runs on the wheels;
- the pins are at (y = pinHeight, z = ±pitch/2);
- the body runs from y = 0 to y = +thickness, toward the ground;
- guide horns go to −Y;
- the axle direction is X, and the mesh is centred on x = 0 over the part's `width`.

Part file:
- `pitch` = pin-to-pin distance;
- `pinHeight` = the y of the pin axis;
- `thickness` = the top of the body/grouser;
- `toothLength` = the horn depth (bookkeeping, matching vanilla);
- `length` = the full z extent, connectors included;
- `width` = the x extent.

Caveat [inferred]: the game pivots neighbouring links about their inner-face corners (y = 0), not about the
pins. On straight runs this makes no difference. Around a wheel of rolling radius R, each joint turns by about
pitch/R. Features at height h then separate by about h·pitch/R. For example, pins at 51 mm with pitch 250 mm and
R ≈ 0.3 m open up by about 40 mm. Real tracks open only beyond the pin and overlap below it. So end connectors or
knuckles modelled at the pin will not stay closed around the sprocket and idler. A pin closer to the inner face
(smaller pinHeight) reduces this. A modded renderer that pivots at (y = pinHeight) would remove it.

## Evidence

### 1. The part file goes into BeltSegmentModelInfo

Part definition field offsets: `TrackSegmentComponentDefinition` width 0x28, thickness 0x2A, length 0x2C,
pitch 0x2E, toothLength 0x30, pinHeight 0x32 (int16), sprocketWidthFraction 0x34, sprocketAxleOffsetWidthScale
0x38, sprocketAxleOffset 0x3C, sprocketOffsetThicknessMultiplier 0x40.

`BeltSegmentModelInfo` (struct): Thickness 0x18, Width 0x1A, Length 0x1C, Pitch 0x1E, PinHeight 0x20,
SprocketWidthFraction 0x24, SprocketAxleOffset 0x28, SprocketAxleOffsetWidthScale 0x2C,
SprocketOffsetThicknessMultiplier 0x30.

`TrackSegmentComponentDefinition.Get` 0x18205FCA0 copies every field except toothLength:
```
movzx eax,word ptr [rcx+28h] ; mov [rdx+1Ah],ax   ; width
movzx eax,word ptr [rcx+2Ah] ; mov [rdx+18h],ax   ; thickness
movzx eax,word ptr [rcx+2Ch] ; mov [rdx+1Ch],ax   ; length
movzx eax,word ptr [rcx+2Eh] ; mov [rdx+1Eh],ax   ; pitch
movzx eax,word ptr [rcx+32h] ; mov [rdx+20h],ax   ; pinHeight   (0x30 toothLength skipped)
```
`toothLength` is a field of the definition only. No other reader turned up. `BeltSegmentModelInfo` has no
ToothLength member.

### 2. TrackBelt.ExecuteBeltBuild 0x18209C3C0 (scale, pinHeight, link count)

BeltBlueprint: Length 0x38, Pitch 0x3A, Thickness 0x3C, Width 0x3E. TrackBelt (current): segmentMass 0x150,
segmentPitch 0x154, thickness 0x158, beltWidth 0x15C, segmentDimensions 0x164, segmentLocalScale 0x170,
segmentPoints 0x1A0, points 0x1A8, saggedPointBuffer 0x1B0, wheels 0x1C0. Constants: 0x183FCB72C = 0.001,
0x183FCB798 = 0.01.

- If blueprint.Pitch == 0, it becomes the part pitch (`18209C4D8`).
- `segmentDimensions` = 0.001·(bp.Width, bp.Thickness, bp.Length), and `segmentPitch` = 0.001·bp.Pitch.
- `segmentLocalScale` (18209C5B8..18209C621):
  ```
  0x174 = bpThickness / (model.Thickness·0.001)        ; y
  0x178 = bpPitch / max(model.Pitch·0.001, 0.01)       ; z
  0x170 = bpWidth / (model.Width·0.001)                ; x
  ```
  This is the same formula as `BeltSegmentModelInfo.GetLocalScale` 0x182063E10. **Length is not used.**
- pinHeight (18209C659..18209C683):
  ```
  movsx eax,word ptr [rdi+20h]   ; PinHeight
  cvtsi2ss xmm8,eax ; mulss xmm8,xmm6 (0.001) ; mulss xmm8,xmm7 (scale.y)
  mulss xmm9,[rdi+30h]           ; thickness·SprocketOffsetThicknessMultiplier
  call BeltPathGeneration.GenerateBeltKeyPoints(wheels, pitch, pinScaled, thick·k, points)
  ```
- The path is sagged (`ApplyBeltSag`) and measured (`CalculatePathLength`). Then count = round(L / pitch) and
  pitch = L / count (written back to 0x154).
- Then `PlaceSegments(wheels, path, L, −pinScaled, segmentPoints)` is called (`xorps xmm8,-0.0` at 18209C89A).
- Mass: `segmentMass = width·2408.08·thickness·pitch` (18209C8BA).

### 3. GenerateBeltKeyPoints 0x181CEE190: the path runs on the pin circle, outside the wheels

- Radius per wheel (181CEE4C6..181CEE4E0): `r = pinScaled + wheel.Radius` (BeltWheelInfo.Radius at +0x10). If
  `wheel.Flags & 4`, then `r = r + r·(thickness·k)`.
- Direction of the path's left normal. Take a wheel whose neighbours are in line with it, i.e. a road wheel in
  the middle of a straight run. Here the dot of the in and out directions is above the constant at 0x183FCBCA8.
  The point is placed at `wheel + r · cross((dx,dy,0), Vector3.back)` = `wheel + r·(−dy, dx)`. Vector3.back is
  the Vector3 static at +0x54:
  ```
  movss xmm1,[rcx+5Ch] ; movss xmm0,[rcx+58h] ; ... movss xmm7,[rcx+54h]
  xmm6 = c5C·dy − c58·0  = −dy
  xmm7 = c54·0 − c5C·dx  =  dx
  point = wheel + (xmm6, xmm7)·r
  ```
  (dx, dy) is the normalised (current − previous) wheel step. The belt must lie outside such a wheel, so
  **the left normal (−dy, dx) of the path direction points outward**. [inferred] So the loop runs clockwise when
  seen with z to the right and y up. The bottom run then goes toward −z, the rear.

### 4. PlaceSegments 0x181CF09A0: belt points are offset back onto the wheel surface

`PathSegment.New` 0x181CF1520 stores start +0x0, dir +0x8 (normalised), **normal +0x10 = (−dir.y, dir.x)**
(`xorps xmm0,-0.0` on dir.y → +0x10, dir.x → +0x14), length +0x18 and angle +0x1C. This is the same left normal
as in §3, which points outward.

Placement loop (181CF0B8D..181CF0CCB), with `off = −pinScaled` (xmm10):
```
pos.x = start.x + dir.x·d + normal.x·off
pos.y = start.y + dir.y·d + normal.y·off
d += pitch
```
So each `BeltSegmentSpawnPoint.Position` (z, y) = (pin-circle path) − pinHeight·outward. That lies on the
**wheel rolling radius R**, and on the straight runs on the tangent lines at R. The second loop
(181CF0D93..) sets each point's Rotation, in degrees and measured clockwise. It is the direction from the front
end of link i−1 to the rear end of link i+1. This only affects the first pose and the editor models.

`TrackBelt.InstantiateSegmentController` 0x18209DBE0 turns spawn points into `SegmentSetupData`:
heightOffset = Position.y, forwardOffset = Position.x, angle = −Rotation·Deg2Rad. The
`TrackBeltBehaviour` constructor (181CF8B2A..181CF8B4F) writes `(forwardOffset, heightOffset)` into both position
arrays (current and rest), so `segmentPathPositions[i]` = (z, y) of belt point i. The same constructor computes
the wheel-collision normal of point i as `(−(y[i+1]−y[i]), z[i+1]−z[i])`, the same left (outward) normal.

### 5. SegmentPositionsToTransforms.Execute 0x181CFB460: link = chord midpoint, chord angle

After the conveyor interpolation (first loop), for each link i, with q = point i−1, or the extrapolated
2p − p[i+1] at the break index:
```
d = p − q
call 0x181CFF390          ; = (float)Math.Atan2(d.y, d.x)   (xmm0 = d.y, xmm1 = d.x)
height  = q.y + 0.5·d.y   ; SegmentTransform +0
forward = q.x + 0.5·d.x   ; SegmentTransform +4
angle   = atan2(d.y, d.x) ; SegmentTransform +8   (0x183FCBA70 = 0.5)
```

### 6. SegmentToMatrixJob.Execute 0x181D01DE0: the instance matrix

```
t = Transforms[i·VariantCount + VariantIndex]
rot = quaternion.Euler(0, t.angle, −π/2, RotationOrder.ZXY)  ; 0xBFC90FDB = −π/2, order 4 = ZXY → Ry(angle)·Rz(−90°)
pos = (t.height, 0, t.forward)
M   = BeltToWorld · TRS(pos, rot, beltLocalScale)
```
- `BeltToWorld` = TRS(beltParent.position, beltParent.rotation, 1). This is `TrackBeltInstancedRenderer.Update`
  0x181D00110, using its `parent` at +0x38.
- `beltLocalScale` = `TrackBelt.segmentLocalScale`. `CreateBeltRenderer` 0x18209D400 reads +0x170/+0x178 into
  `SegmentModelInfo.localScale`; Update reads it back from +0x28..+0x30.

`beltParent` (TrackBelt +0x148, created in `TrackBelt.Initiate` 0x18209AE0E) gets its local rotation from the
static `SegmentRotationFix`. `TrackBelt.cctor` 0x18209EA20 builds that as `Internal_FromEulerRad(0, 0, +π/2)`
(0x3FC90FDB) = Rz(+90°). [inferred] The icall at 18209AED6 is `set_localRotation`. In track-local space the net
rotation is therefore:

`Rz(+90°) · Ry(θ) · Rz(−90°)` = a rotation about the track's local X by −θ, which gives:
- mesh X → local X (axle);
- mesh Z → (0, sin θ, cos θ) = the chord direction in (z, y);
- mesh Y → (0, cos θ, −sin θ) = the chord's left normal, which points **outward**.

At θ = 0 this is the identity. The editor models (`TrackBelt.Apply` 0x18209CD40) use the same frame: localPosition
(Position.y, 0, Position.x) and `Internal_FromEulerRad(0, −Rotation·Deg2Rad, 3π/2)` under `beltParent`.
`TrackBelt.ToLocalSpace((a, b))` = (0, b, a). Belt 2-D space is (local z, local y).

### 7. Sprocket fields: TrackAssembly.SyncSprocketWidthWithBelt 0x18206CBF0

```
sprocket.Width      = beltWidth · wheelModel.BeltWidthFraction · seg.SprocketWidthFraction     ; WheelBlueprint +0x48
sprocket.AxleOffset = seg.SprocketAxleOffset + wheelModel.AxleOffset + seg.SprocketAxleOffsetWidthScale · beltWidth ; +0x3C
```

## Vanilla link meshes [mesh]

The bounds below were read from `StreamingAssets\aa\StandaloneWindows64\*.bundle`, LOD0 submesh AABBs, in
metres. They were matched to the part files by width, thickness and length. Every vanilla link has y = 0 on the
inner face, the body from y = 0 to +thickness, horns from −toothLength to 0, and its length centred on z = 0.

| Mesh (bundle) | Part | thickness / toothLength / length / pitch / pinHeight (mm) | y range | z range |
|---|---|---|---|---|
| TrackSegment01 (segmenttrackbeltsegmentmesh) | **sherman** | 118 / 107 / 356 / 250 / 51 | −0.107 … +0.119 | −0.202 … +0.155 |
| Segment00 (soviettrackbeltsegmentmesh) | soviet | 125 / 115 / 292 / 210 / 42 | −0.115 … +0.125 | −0.148 … +0.145 |
| CenteredTrack | centred | 110 / 180 / 460 / 380 / 60 | −0.180 … +0.110 | ±0.230 |
| btTrackHorn / btTrackBlank | bt | 150 / 300 / 850 / 700 / 75 | −0.300 (horn) / 0 … +0.150 | ±0.425 |
| Amx13Track | amx13 | 180 / 150 / 495 / 420 / 35 | −0.150 … +0.180 | −0.250 … +0.245 |
| B1Tracks | b1 | 220 / 0 / 608 / 480 / 60 | 0 … +0.220 | ±0.304 |
| MKIVTrackSegment | markIV | 207 / 0 / 642 / 504 / 67 | 0 … +0.208 | −0.273 … +0.369 |
| TriplePadTrack | triplePad | 140 / 140 / 400 / 300 / 50 | ±0.140 | ±0.200 |
| T66TrackBeltSegment | t66 (width 587) | 57 / 89 / 194 / 146 / 26 | −0.089 … +0.058 | ±0.097 |
| BeltSegment02 (germantrackbeltsegmentmesh) | bigCat (likely) | 92 / 92 / 284 / 217 / 23 | −0.092 … +0.093 | −0.142 … +0.142 |

On the Sherman, the pins at z = ±0.125 (pitch 250) would leave 30 mm of block beyond the +Z pin and 77 mm of end
connector beyond the −Z pin. That is the double-pin connector overhang, which `length` 356 covers. The exact pin
positions were not measured from the vertices (bounds only). The Sherman mesh is in the bundle
`vehicle_assets_segmenttrackbeltsegmentmesh_26e13e02dcc3ab646514282794584d43.bundle`, with LOD0, LOD1 and Shadow
meshes.

## Open points

- [inferred] The physics (`BeltSimulationJob`) keeps the belt points on the wheel radius R and joint distance =
  pitch. This was not traced through the solver. The build-time placement on R and the chord-based rendering are
  read from code.
- [inferred] Which wheels carry BeltWheelInfo flag 4 (the sprocket radius factor). It does not matter while
  `sprocketOffsetThicknessMultiplier` = 0.
- `TrackBelt.ToBeltSpace` 0x18209D3C0 reads [rcx] and [rcx+8] (x, z). It was not used for the frame verdict;
  `ToLocalSpace` is the clear one.

## Where the sprocket's teeth land (2026-12-22)

The user saw stretched sprocket teeth missing our tracks. This section records the check.

- **Width:** the mesh widths match the part widths: M26 ±292, T-64 ±270, 2S3 ±241 and BMP ±150 mm. Vanilla meshes are
  1 m wide with `width` 1000; ours are built at real size with the real `width`. The game's x scale is belt width /
  part width, so both conventions draw the same.
- **Cause:** every link of ours had copied the M26's `sprocketWidthFraction` 0.97 with no offset. That fraction
  sets where the teeth land.
- **Vanilla sprockets** (Sprocket00, Sprocket01, M4, Strv m/42, read from their meshes) have two toothed rings near
  their edges, about 0.8 of their width apart.
- **Teeth position:** with `SyncSprocketWidthWithBelt` (sprocket width = belt width × wheel `beltWidthFraction` ×
  link `sprocketWidthFraction`) the teeth land at about **±0.4 × fraction × belt width** from the track's centre line.
- **Offset:** fitting all ten vanilla links gives **`sprocketAxleOffsetWidthScale` ≈ 0.5 − 0.46 × fraction**. The
  error is 0.01 or less on each, which keeps the rings centred on the belt.
- **Teeth are meant to engage** at a = half the engagement spacing / belt width. Then the fraction is 2.5a and the
  offset is 0.5 − 0.46 × fraction:

| Link | Teeth engage | a | fraction | offset |
|---|---|---|---|---|
| M26 T80E1 | end connectors, x 250–287 mm | 0.460 | 1.15 | −0.029 |
| T-64 | the double pins, centred on each shoe half (x 36–228 mm, user: drives by the double pins, even) | 0.244 | 0.611 | 0.219 |
| 2S3 | middle of the rear knuckles, x 102.5 mm | 0.213 | 0.532 | 0.255 |
| BMP-1 | end connectors, x 122–147.5 mm | 0.449 | 1.123 | −0.017 |

- **Our M26 sprocket:** its rings are at ±0.45 of its width, not ±0.4, so its `beltWidthFraction` goes from 1.0 to
  0.89 to keep them on the T80E1's end connectors. With vanilla's offset rule it sits about 10 mm off centre.
- **Still to check in the game:** whether the sprocket's z = 0 is the belt's inner or outer edge. The fitted offset
  makes that matter only at the 0.01 level.

**In game (user, 2026-12-22):** only the BMP-1 values (1.123, −0.017) put the teeth where they grab. The others pulled
the teeth toward the middle, which does not work, so every link now uses the BMP-1 values. This replaces the T-64 and
2S3 rows in the table above.
