# BMP-1 track

References: `reference/bmp/link-textured-run.webp`, `link-clay-pair.webp` (user, 2026-12-22). The user describes it as
"not unlike T-64, but double toothed".

## Sizes

- Width 300 mm: the Soviet manual via an HMVF forum thread, and Armsnet.
- No published pitch or link count was found. The **pitch is estimated at 100 mm** from the references' proportions.
- Shoe pin gap 56 mm, so the shoes clear each other by about 6 mm.
- Tubes 38 mm, pins 18 mm.
- Running pad 23 mm above the pin line.
- Horns 95 mm above the pin line, at x 89 to 111 mm.
- Grousers 27 mm below the pin line.

## Model (clay, 2026-12-22): `Models\BmpLink.cs`

- **Pins:** double pin with rubber bushes, as the T-64.
- **Shoe:** a casting of two pin tubes joined by a web.
- **Wheel side:** a raised running pad between two guide horns near the shoe's ends. Each horn's outer face is
  hollowed, as in the references.
- **Ground side:** a channel between the tubes, a bar grouser along each tube, and a lug across both tubes at each end.
- **End connectors:** binocular, on both sides. Each has a wedge bolt with the nut on the wheel side and a round cap
  on the ground side (the T-64 rule, user).
- **Symmetry:** the references stagger the tube grousers; ours are centred on both tubes, for mirror symmetry.
- 18,516 triangles.

Clay approved for the bake by the user (2026-12-22).

## Bake and part (2026-12-22)

Part `teBmpTrack` ("BMP-1 Track", guid ...4a09), asset `bmp-link`, bare track steel like the other links. LOD 0 has
18,516 triangles and LOD 1 has 3,296. Fields read off the baked mesh: width 300, thickness 50, length 138, pitch 100,
toothLength 72, pinHeight 23.
