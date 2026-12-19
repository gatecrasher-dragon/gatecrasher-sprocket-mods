# Real shell penetrations

[User] Penetrations cut see-through holes in the rendered armour mesh, behind Options > Graphics >
"Real shell penetrations" (config [Real penetrations], default on; "Holes per vehicle" 60). Visual only: the
damage model is a separate structure and is never touched. Chosen over decals: HDRP decals cannot cut holes or do
parallax, and there is no Unity Editor here to build shaders. Built in PenetrationHoles.cs, not yet tested in game.

- Trigger: ShellEffects.EventRaised, Penetration events. ShellEventInfo gained PenetratorMm (calibre x
  ShellEffects.CurrentPenetratorCal, set in ApheHitPatch: APCR core diameter from ApcrSlot.OfType or config,
  APDS/APFSDS rod Settings.DiameterCal, else 1). Events within the entry radius over 0.3 s are merged (HEAT jet
  fragments).
- Meshes: every enabled MeshRenderer under the hit Parent's root whose bounds reach the hit and whose mesh the
  shot line actually meets within 0.1 m. First hole copies the mesh (Object.Instantiate) and assigns it to that
  MeshFilter only, so shared meshes and MeshColliders keep the original. Copies are destroyed once their filter is
  gone. Unreadable or non-triangle meshes are skipped.
- Shape: frustum along the shot, entry and exit radius, N sides, random spin. Depth: from the plate's own faces
  along the shot line and each ring line (first and second surface hit), so oblique and curved plates cut cleanly
  front and back without reaching anything behind.
  - Full-calibre kinetic (AP, APHE, APC, APC-HE, APCBC, APCBC-HE, unknown): r 0.53c entry, 0.56c exit, 16 sides.
  - APCR 0.58p/0.55p (p = core diameter), APDS 0.62p/0.56p, APFSDS 0.85p/0.60p (eroded crater narrowing).
  - HEAT / HEAT-FS: own treatment, cratered entry 0.24c tapering to a 0.07c jet channel, 10 sides.
  - HE breach: 0.9c/0.78c, 7 sides, 12 % radius jitter (still convex).
- Cut: triangle minus convex region = convex pieces (Sutherland-Hodgman over side planes + front/back slab).
- Shading on complex structures (user requirement): attributes (normals, tangents, colours, every UV channel)
  are barycentric from the source triangle; normals are never recalculated. Every vertex added on an original
  edge is recorded by edge (quantised positions, so hard-edge duplicates match) and inserted into every other
  triangle on that edge; pieces inside one triangle also share each other's vertices; edge vertices snap to the
  shared parameter and are placed from the edge ends in a fixed order (bit-identical across triangles). Result: no
  T-junction cracks or sparkles. Polygons are fanned from their centre (no slivers).
- Wall: quads between consecutive ring lines' entry and exit surface hits, normals facing the axis (crisp rim),
  attributes from the surface they meet. Edge clip: a ring line that misses the mesh leaves that wall segment
  open; the plate's edge faces are notched by the same cut, so an edge hit takes a bite out of the edge.
- Limits: 4000 cut triangles per mesh per hole; holes per vehicle. Vanilla impact decal still plays (scorch).
- Not done: parallax rim layer, own impact/penetration VFX per shell type, small gaps where the wall meets an
  edge notch, stress test of cut time on large hull meshes.

## Rim, decals, HE fragments (2026-12-17)

[User] "Parallax rim layer", decals over the hole, HE armour pieces flying away. All three built, untested in game.

- Rim (instead of parallax, which needs a shader): real geometry in Cutter.AddLip / AddPetals.
  - Entry lip: per ring segment two bands, hole edge -> crest -> foot on the plate, crest 0.35 of the lip width
    out, random 0.75-1.25 roughness per ring point (torn). Normals smooth around the ring, creased at the crest;
    attributes from the surface under each ring point. Lip width / height (shares of entry radius): kinetic
    0.35/0.08, APCR 0.28/0.06, APDS 0.3/0.07, APFSDS 0.6/0.18 (eroded splash), HEAT 0.8/0.1 (crater), HE 0.15/0.04.
  - Exit petals on thin plates (thickness < PetalBelow x hole diameter): 4 (HE 5) two-sided tongues from the exit
    rim bent out along the shot and outward; gap segment between petals. Length share of exit radius 0.45-0.8.
    HEAT has none (jet).
- Decal (HoleEffects.cs): the vanilla ProjectileImpactMark penetration DecalMaterial (found with
  FindObjectsOfTypeAll), copied per shell type with generated 256 px textures swapped into its existing colour and
  normal slots only (no new keywords, so no missing shader variants). Slot names are logged on first use; no
  colour slot -> keep the vanilla mark. Colour: dark hole wall, cut-metal band, heat-tint band, soot falling off
  with angular streaks (HEAT and HE wide and streaky). Normal: crest bump at the lip plus ripples. Vanilla glow
  colour and time on a per-hole material copy, fading (squared) in HoleEffects.Tick (LauncherTicker.Update).
  DecalProjector parented to the cut renderer, box depth = plate + lip + 5 cm, no angle fade (walls get soot),
  layer mask and draw distance from the vanilla projector. The vanilla decal of that hit is hidden
  (EffectDetours.HideLastMarkDecal: NewEffect remembers the mark it played).
- HE fragments: 6-12 convex slabs (5-7 sided outline, plate thickness 4-60 mm, 0.15-0.4 x entry radius) in the
  cut plate's own material; 65 % thrown out of the face (5-14 m/s + sideways + up), 35 % inward along the shot;
  plus the vehicle's velocity; spin 5-25 rad/s; steel mass; collisions with their own vehicle ignored; live 5-8 s,
  shrink away over the last 0.6 s; at most 80 at once (oldest removed).

## Impact effects: moving to real Unity assets (2026-12-17)

[User] "Make the custom impact effects for each shell type", "include sparks and puffs of dust", then "I'll get the
unity editor... let's do this properly". A runtime-only version (drawn spark streaks cooling white->red, flash
balls + point lights, extra instances of the game's dirt-impact VFX as dust, recipes per shell family x outcome)
was written and parked at design\parked\ImpactFx.cs.txt (not compiled, not deployed). It needs
PenetrationHoles.LastHole (entry/exit/time) if revived. Plan instead: Unity 6000.3.21f1 with HDRP, Shader Graph and
VFX Graph 17.3.0 (the game's exact versions), assets in AssetBundles embedded in the DLL.

## Part destroyed state; decorations detach at real holes (2026-12-17)

[User] Decorative parts sitting on a face cut by a real penetration detach; use a destroyed model if there is one
and toss it away. "Parts do not have a destroyed state yet. I want to build this functionality." Built in
PartDestruction.cs (public API), untested in game. No vanilla part has a destroyed model.

- Destroyed state: PartDestruction.Destroy(VehicleObject, push, root, info). The vehicle's part is NOT moved or
  removed (its bookkeeping stays intact): its VehicleObjectModels get SetVisible(false) and its renderers are
  disabled; a loose copy (LOD0 renderers only) takes its place, marked destroyed (IsDestroyed(go)).
  - Registered destroyed model (RegisterDestroyedModel(partGuid, provider) -> DestroyedModel{Mesh, Materials,
    Offset, Rotation, Scale}) if any (for Unity-built models later); else a procedural wreck: each mesh copied
    and dented (2-4 smooth dents pushed in from the bounds' faces, slight bend along the longest axis; original
    normals kept) and charred (per-renderer MaterialPropertyBlock: _BaseColor ~0.2x, _Smoothness 0.08).
  - Physics: box collider from world bounds, mass ~900 kg/m3 of the bounds (1-150 kg), the vehicle's point
    velocity plus the push, spin with the push; collisions with its own vehicle ignored. Lives 25-35 s, shrinks
    away in the last second; at most 40 loose parts.
- Decorative = the part's subtree has only VehicleObjectModel (with generateDamageColliders false, i.e. the part
  file's "damageable": false), texture or icon-model components: headlights, stowage, tools, fenders, track panels.
  Anything functional on or attached to it -> not detached.
- Trigger: after a real hole is cut, every decorative part whose model bounds come within the entry hole + lip
  (+3 cm) or the exit hole + petals of the hole. Push: out of the face 2-5 m/s, away from the hole 1-3, up 1-3;
  HE x1.8. Interpretation chosen: parts over the hole, not every part on the whole cut plate face.
- [User] "Only over the hole" confirmed. Blast damage added (PartDestruction.OnEvent/OnBlast, config
  [Part destruction]): Explosion events of the mod's HE (direct or fired as artillery: "our standard HE shells,
  fired as artillery") at or above 75 mm, and HEAT/HEAT-FS at half reach; APHE-family bursts (inside the vehicle)
  and unidentified bursts are skipped. Reach = 1.2 m per 100 mm of calibre. Vehicles found with
  Physics.OverlapSphere(reach + 3 m) -> roots; each decorative part within reach (bounds distance) comes off with
  probability min(1, 1.6 x closeness), pushed away from the burst at 2-10 m/s by closeness plus a little up.
  Unverified: that ground bursts of HE raise the Explosion event with the HE label (CurrentKind is set in the
  hit hooks, including HitPhysicsObject).
- [User] "APHE seems to explode outside the armor on a failed penetration, so we do need to account for APHE-type
  shells." APHE, APC-HE and APCBC-HE bursts now count unless they follow a Penetration event of the same shell
  (last armour outcome within 0.5 s and 3 m -> burst inside, skipped). Stopped, ricochet, edge glance or no
  armour outcome (ground) -> outside. Reach x "APHE blast share" 0.6 of HE (smaller filler; ~cube root of the
  filler ratio), same 75 mm minimum. Unverified: that the burst event follows the outcome event within that window.

## Unity asset project (2026-12-17)

Editor licensed (user signed in through Unity Hub). Project: SprocketMods\UnityAssets (Unity 6000.3.21f1; HDRP,
HDRP-config, core, Shader Graph, VFX Graph all 17.3.0, built in; its own .gitignore keeps Library, Temp, Logs and
Build out of git). Assets\Editor\BundleBuilder.cs:
- BuildAll (menu "Sprocket Mods/Build bundles", or batch mode -executeMethod BundleBuilder.BuildAll): every folder
  under Assets\Bundles becomes one bundle named after it; built for StandaloneWindows64, chunk-compressed, into Build\.
- EnsurePipeline: an HDRP asset at Assets\Settings\HDRP.asset set as the project's pipeline (and every quality
  level's), so shaders build with HDRP's passes.
- MakeTest: a checker texture and an HDRP/Lit material in Assets\Bundles\test.
Test: the "test" bundle built (37 KB). A "unifiedraytracing" bundle also comes out (named inside the core package);
harmless, not embedded. Not yet done: loading a bundle from the DLL in game, and checking HDRP shader variants
built here render in the game (the game's HDRP settings may need variants this project strips).

## Impact effects in Unity, first pass (2026-12-17)

[User] "Start impact effects". Built in UnityAssets, previews sent, NOT in the mod yet, not approved.
- Effects are VFX Graph: the package's sample Sparks and Smoke graphs (Unity Companion License, sample folder in
  Assets\ThirdParty\VFXGraphAdditions), driven through their exposed properties. Assets\Bundles\impactfx holds
  Sparks.vfx and Smoke.vfx (the bundle).
- Assets\Shared\ImpactFxShared.cs (namespace ImpactFxShared): the recipes (families kinetic/apcr/apds/apfsds/heat/he x
  Penetration/Stopped/Glance/Burst, ported from the parked ImpactFx) and the Player that spawns VisualEffects and
  point lights from a Hit. Meant to be compiled into the mod too (link from AmmoOverhaul.csproj), so the preview is
  exactly what plays in game.
- Property names: vector-typed exposed properties take a suffix ("Initial Velocity_vector", "Global Force_vector",
  "Bounds_center"/"Bounds_size"). The sample's "Sparkle Fire Gradient" is a luminance ramp (0 to ~1000) the graph
  uses for more than colour: never flatten it; Fire(temp) keeps its times and luminance and changes the hue (white,
  yellow); orange keeps the sample's. Sparks: Exposure Weight 0, streaks = Size (length) x Sparkle Width 0.12.
- Smoke output is unlit and not exposure-weighted: dust colour is display brightness (3.5 x albedo-ish); will not
  darken at night. A lit smoke output is a later step.
- Preview: Assets\Editor\ImpactPreview.cs + Assets\Scripts\ImpactPreviewRunner.cs (play mode, fixed 1/120 s), batch:
  Unity.exe -batchmode -projectPath UnityAssets -executeMethod ImpactPreview.RenderAll (no -quit; IMPACT_ONLY env
  filters). Sheets and impact_effects_overview.png in Build\preview.
- Project gotchas fixed in BundleBuilder.EnsurePipeline: linear colour space (HDRP renders unlit/black in gamma);
  empty ProjectSettings\VFXManager.asset (CheckVFXManager + CheckCompilationVersion via reflection);
  VFXManager.activateVFX = true; the camera must render every frame or VFX stay culled and never simulate.

## Impact effects wired into the mod (2026-12-17)

[User] "Tune first", then "Wire into the mod". Built, compiled, NOT deployed yet (game was running), untested in game.
- ImpactEffects.cs: config [Impact effects] "Shell impact effects" true, "Impact flash lights" true. The bundle
  (UnityAssets\Build\impactfx, copied to Resources\Bundles\impactfx.bundle, embedded as AmmoOverhaul.Bundles.impactfx)
  loads from memory on the first event; Sparks/Smoke VisualEffectAssets kept with DontUnloadUnusedAsset.
- ImpactFxShared.cs is linked from UnityAssets\Assets\Shared (one copy: the preview plays what the game plays).
  Rebuild the bundle and re-copy it after changing the .vfx files.
- Events: Penetration -> Penetration, NonPenetration -> Stopped, Ricochet/EdgeGlance -> Glance, Explosion -> Burst;
  ArmourHit and terrain hits get nothing extra. Vanilla effects still play underneath. Exit side from
  PenetrationHoles.LastHole (set after each cut; installed before ImpactEffects so it runs first), else 4 cm.
  At most 160 emitters and 8 flash lights at once; ticked from LauncherTicker.Update. Effects are world space.
- Next: parallax rim on the hole lips ([User] "don't forget our parallax effects"), now that shaders can be built.

## Parallax impact marks (2026-12-17)

[User] "don't forget our parallax effects", then "a full set of parallax impact effects including ricochets, as a
graphics option to choose instead of rendering real holes". Built and deployed with the impact effects; untested in game.
- Option: Options > Graphics > Ammo Overhaul "Shell penetrations" dropdown: Real holes (default) / Parallax marks /
  Game default (config [Real penetrations] "Shell penetrations", replaces the old bool). Real holes: mesh holes for
  penetrations, parallax marks for stopped shells and ricochets. Parallax marks: parallax for everything.
  Game default: neither.
- Shader: UnityAssets\Assets\Bundles\parallaxmarks\ParallaxDecal.shader = HDRP 17.3 Decal.shader renamed
  "Sprocket/ParallaxDecal" + _HeightMap/_ParallaxDepth/_ParallaxSteps; ParallaxDecalData.hlsl = HDRP DecalData.hlsl
  with ParallaxUV() (POM in the projector frame from _NormalToWorld, refined last step) run before every sample.
  Projector path only. Materials validated by HDRP's internal DecalAPI.ValidateMaterial (reflection).
- Marks (MarkMaker.cs, procedural 512 px height/colour/normal/mask): kinetic_pen, sub_pen, apfsds_pen, heat_pen,
  he_pen, kinetic_stop, heat_stop, he_stop, gouge (runs along decal +x = shell direction on the face). Depth is a
  share of the decal width. Preview: MarkPreview.RenderAll -> Build\preview\parallax_marks.png.
- Mod: ParallaxMarks.cs; Bundles.cs loads embedded bundles (impactfx, parallaxmarks). Projector faces into the face
  (-normal), 4 cm in front / 5 cm behind, angle fade 60-80, parented to info.Parent, hides the vanilla mark, max 300.
  Sizes: penetrations from PenetrationHoles.ShapeOf entry radius / hole share; stops from calibre; gouge 1.6 cal.
