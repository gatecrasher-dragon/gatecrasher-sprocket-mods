# Destructible houses: feasibility (2026-12-18)

Request: houses made of 4 sections with jagged edges, each with its own health. A section that takes enough damage
collapses, with a collapse animation, sound and dust.

## Verdict: feasible, all within BattleOverhaul, no other plugin required

### How shells reach a house (API dump, Sprocket.DamageModelFramework)
- Tanks use the game's own damage model (`IDamageModelStructure`, `HitDamageModel`). Everything else a shell meets is a
  plain Unity collider: each projectile function has
  `HitPhysicsObject(ref ProjectileInstance, ref RaycastHit) -> PhysicsObjectHitResult`
  (PassThrough, Miss, Penetrated, Absorbed, Deflected, Hit).
  - A Harmony postfix sees `hit.collider` (which house section) and the shell (`def` mass and diameter, `velocity`).
  - It can also decide the outcome. Example: AP passes through thin walls (Penetrated), HE detonates on them.
  - AmmoOverhaul already prefixes `ArmourPiercingProjectileFunction.HitPhysicsObject` (it only records the ammo kind),
    so the two patches coexist.
- HE: `ExplosiveProjectileFunction.Detonate(ref projectile, point, normal)`. A postfix applies blast damage to the
  sections within reach, from `explosivePower` and distance. AmmoOverhaul's blast-reach formula can be mirrored.
- Unknown, to probe first: each projectile has its own `layerMask`. Our houses sit on layer 0 with a MeshCollider or
  BoxCollider (AssetFolder). Whether shells currently stop at, or pass through, our houses has not been checked. A
  one-run probe that logs HitPhysicsObject colliders answers it. If they pass through, put the sections on a layer the
  mask includes (the layer the vanilla barn or the rocks use).

### Damage
- Each section has its own HP, scaled by its wall area (the idea behind ModuleOverhaul's size-based HP, done locally;
  BattleOverhaul must not require ModuleOverhaul).
- AP and solid shot: a share of kinetic energy (½mv²). A gun-sized round mostly punches through brick, so a few hits
  per section.
- HE: from filler and distance. One large HE shell drops the section it hits and hurts its neighbours.
- Ramming: a tank above a set speed and mass that touches a section damages it, so heavy tanks can drive through
  sheds and walls. Detected by polling vehicle bounds each FixedUpdate, or OnCollisionEnter on an injected component.
  AutoStart, Minimap and NavProbe already inject MonoBehaviours.
- Damaging one section can weaken the roof over its neighbours: optional knock-on damage.

### Collapse
Two ways; recommended: B with a few pieces from A.
- A. Physics: the section is swapped for pre-cut chunks with Rigidbodies that tumble, then go kinematic and are
  cleaned up. It looks best, but costs physics bodies, and chunks must not push tanks around (layer them away from
  vehicles).
- B. Scripted: over about 1.5 s the section tilts and sinks along its jagged seam. A rubble-pile mesh rises in its
  place, and the dust hides the swap. It is cheap, deterministic, and the same every time on every machine.
- The collapsed section's collider becomes a low rubble collider, so sight lines open and the rubble still gives a
  little cover.

### Assets (Prerender, realism per the world-asset rule; reference: German village houses)
- A house generator, like the trees and road props: masonry walls, plaster, tiled roof, windows and doors, cut into 4
  sections (quadrants) along jagged seams.
  - Each section is a separate mesh and collider, with exposed brick on the broken faces.
  - Each section also gets a rubble mesh and 4–8 debris chunks.
- Full PBR sets from ambientCG or Poly Haven (brick, plaster, roof tiles, timber).

### Sound and dust
- Sound: an embedded sound bank, the same scheme as AmmoOverhaul's ShellSounds (mu-law banks in the DLL). It needs
  CC0 collapse, rumble and debris recordings, chosen and approved like the other sounds.
- Dust: a VFX Graph effect built in the UnityAssets project (Unity 6000.3.21f1, VFX 17.3.0) and embedded as a bundle.
  This is proven: AmmoOverhaul loads Smoke.vfx from a bundle, and RoadDecal ships the same way.
  - The effect: a billowing cloud from the base, falling grit and a lingering haze.

### Gameplay and AI (playability is the original session's area: agree it there)
- Navmesh: houses block driving now. After a collapse, either keep the area blocked (simple) or rebuild the local
  navmesh so tanks can cross the rubble.
- Spotting: if the AI's sight raycasts hit house colliders, collapsed sections open sight lines on their own.

## Plan
1. Probe: log HitPhysicsObject and Detonate hits on house colliders in one test battle.
2. HouseDamage.cs: section HP, the shell and HE patches, ramming, the collapse state machine (scripted sink plus
   rubble swap).
3. Prerender houses: a German village house in 4 sections with jagged seams, plus rubble and debris.
4. Dust VFX bundle and a collapse sound bank.
5. Agree navmesh and sight handling with the original session; test in game.

## Built (2026-12-18)
- Collapse: sink into rubble (user's choice), plus physics wall and roof chunks (`HouseDebris`) that a big blast
  throws, or that drop onto a tank ploughing through. Chunks ease apart (max depenetration 2 m/s), freeze after
  settling or 25 s, and at most 120 are awake at once.
- `HouseDamage.cs`: section HP = wall area × 40 × Strength. Shots: kinetic energy in kJ × Shot damage (1). HE:
  min(power, power/d²) × Blast damage (0.1, to tune from the log). Ramming: tanks of 4 t and up, faster than
  1.5 m/s: kJ × Ram damage (8), once a second per tank per section. A quarter of any overkill passes to the
  neighbouring sections.
- `HouseFx.cs`: dust uses AmmoOverhaul's Smoke.vfx (through its loader by reflection, so the bundle is never opened
  twice; otherwise an embedded copy). The collapse sound is `Assets\Sounds\collapse*.wav` (the user's own recording,
  kept in PrivateSounds, out of the repo); without it, a synthesised fallback.
- Assets: Prerender `houses` → MeadowHouse_02 (two storeys) and _03 (cottage). Each is Name.obj (the plinth) plus
  @section0-3, @section0-3_col, @rubble0-3 and @debris<n>_<k>. AssetFolder loads the pieces as children.
- Rubble stays blocked for AI paths (decided by the original session).
- The Unity licence has lapsed (batch build exits 198), so there is no dedicated dust VFX bundle yet.
