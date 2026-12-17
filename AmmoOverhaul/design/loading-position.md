# Loading position (user request, 2026-12-16)

Status: first version built and installed 2026-12-16 (DLL 2:32 PM, with the autocannon exemption and a "Loading arc" row in the cannon panel). Nothing tested in game.

## What the user asked for

Vanilla sweeps the loading zone over the gun's whole elevation range and calls the cannon invalid if anything is in that swept arc. Change it to:

- Measure the blocked part of the arc and find a valid loading arc (elevations where the loading zone is clear).
- When the cannon needs to load, override its elevation to move it to that position.
- Loading cannot begin until the gun is there.
- While this happens the gunner, player or AI, cannot use elevation.
- As soon as the round is loaded, elevation unlocks and the gunner can aim again.
- The breech model must still be unobstructed over the whole arc, as now. Only the loading zone rule changes.
- If no elevation leaves the loading zone unblocked, the cannon is invalid.
- In the designer, draw the loading arc only as its valid arc (user, same day).
- Same rule for launchers (user, same day).

## Planned link: autoloader modules (user, 2026-12-16)

The user will add autoloader modules later, and they will link to this. So the loading position is its own service (`LoadingPosition`): `Hold(owner, cannon, behaviour)` every frame returns whether the gun is in position, `Release(owner)` gives the elevation back, `LoadingZone.ArcsFor(behaviour)` gives the valid arcs. The crew loader is just the first caller.

## Decisions I made (not from the user; change if they say otherwise)

- **Which angle:** the valid elevation nearest to where the gun is when the reload starts.
- **Traverse** stays with the gunner the whole time. A mount with its own limited azimuth (casemate) must have the zone clear over that whole azimuth range at the loading elevation.
- **Sampling:** elevations 1 degree apart, at most 40 per cannon ([Loading position] config). A valid arc is a run of clear samples.
- **Nobody loading:** the elevation is only taken while a loader is actually working on the load. If the loader is dead or away, the gunner keeps the gun.
- **No gunner:** the gun is still moved to position at the drive's own speed.
- **Wrecked elevation drive, or a mount that cannot elevate:** the gun loads where it is.
- **Give up after 20 s:** if the gun has not arrived, it loads where it is and a warning is logged (guard against a stuck gun; config).
- **No valid arc in battle, or arcs unknown:** the gun loads where it is (no softlock).
- **Autocannons are exempt (user, 2026-12-16):** "Autocannons don't follow this rule- they load from a magazine which will have its own requirements." An autocannon has no loading zone at all: nothing is tested or drawn for it and its gun is never moved to load, magazine changes included. The magazine's own requirements are still to come from the user.
- **Two weapons on one mount:** the first to need loading moves the gun; the other waits unless the angle suits it too.
- **HUD:** "Loading position" is added to the status line while the player's gun is on its way.

## How it works (facts from disassembly, see the two research folders in the scratchpad)

Designer and spawn (`LoadingZone.cs`):
- The zone sweep and the breech sweep are two separate mesh colliders on a `RotationRangeArea` (the trunnions): breech on layer WeaponArc, zone on WeaponLoadArea. Only the zone's is switched off (type None). The breech's static rest-pose zone box (`CannonBreech.loadAreaCollider`) is switched off too.
- Postfix on `RotationRangeArea.Build`: one probe mesh collider per tested elevation, same layer, type and options as the vanilla zone sweep, mesh from the game's `TrunnionSweepMeshGeneration` (plain boxes if that call fails).
- Postfix on `VehicleColliderRegister.CheckObstructions` (runs after the test, before parts are marked): reads each probe's intersections. If any elevation is clear, blocked probes are detached from the parts they hit, so nothing is marked. If none is clear, the hits stay, so the mount and the parts in the arc are marked obstructed as in vanilla.
- `VehicleColliderRegister.FinishBuild` clears every collider's intersection list before each test, so detached probes are tested afresh every time.
- The drawn outline (`RotationRangeArea.drawLines[i]`) is replaced by the valid arcs, or the whole range in the obstructed colour when there is none. The breech's own rest-pose box is hidden.
- The same probes are made when a vehicle spawns in battle, which is where battle gets its arcs. Whether the game runs the obstruction test at spawn is unconfirmed; if it does not, arcs are unknown and guns load where they are.

Battle (`LoadingPosition.cs`):
- Elevation is one `RotationAxisPhysics` struct per axis in `RotationAxisPhysicsRegister.axes`, integrated once a frame by `RotationAxisPhysicsRegister.Update`. Prefix and postfix on that call swap the struct's target for the loading angle and put the gunner's target back afterwards. Azimuth and the turret are never touched.
- Prefix and postfix on `LoadTask.Update`: while the state is Loading, a loader is working and the gun is not in position, the frame's time is zeroed and the progress fields are restored, so the load does not advance.

## To check in game

- The arc drawn for a cannon is only the clear part, and a cannon with a fully blocked zone is still invalid.
- Parts inside the blocked part of the arc are not marked obstructed when a clear part exists.
- The up/down sense: the arc is drawn where the zone really is clear (the elevation sign follows the game's own convention but is unconfirmed).
- In battle the gun moves to the arc before the reload bar starts, and aiming returns when the round is in.
- BepInEx log lines start with "Loading zone" and "Loading position".

## Breech models (user question, 2026-12-16): can the hit box and obstruction limits change with the model?

Yes, checked in the game's code; nothing built.

- Everything about the breech's size comes from one value, `CannonBlueprint.breechSize`, read in `CannonBreech.OnCannonBuild`: the model's scale, the designer obstruction box (`breechCollider`), the swept breech arc (`breechTrunnionCollider`, set from that box in `UpdateTrunnionCollider`), and where the loading zone starts.
- The battle hit box is built from the same box: `CannonBreech.BuildDamageModelColliders` reads `breechCollider`'s centre and size and calls the builder's `AddBox`.
- The Launcher already does this: `LauncherBreechPatch` swaps `breechSize` for the build and puts it back.
- So a breech model that is a different-sized box needs only its size set for the build, when the model is picked (a rebuild is triggered the same way the Fluted toggle does it).
- Shapes that are not a box: the damage builder also has `AddMesh`, and the designer has mesh colliders, so the hit box and the static obstruction shape can follow the model. The swept arc is made from boxes only (centre and extents), so it would use the model's bounding box, or several boxes. That part is unconfirmed.