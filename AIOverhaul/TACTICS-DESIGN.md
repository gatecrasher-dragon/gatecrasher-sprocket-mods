# AI Overhaul — Moods, Plans & Tactics (approved design)

Edit anything in this file: numbers, rows, wording. Strike a row to drop it, add a row to request it.
All proposals approved ("all as proposed"). **Phase 1 is coded (not yet tested in battle)**; see §10 for what it covers.

Goal: the AI wants to **win the match**. Staying alive beats trading. It doesn't take shots or
pushes that can't achieve anything, and it picks fights it can win.

---

## 1. How it decides (three layers, re-checked every 1 s)

```
 Situation (what it knows)  ──►  MOOD (how it feels)  ──►  PLAN (what it does)  ──►  driver/gunner tasks
   threat, matchup, health        5 moods, sticky           14 plans                   move / face / fire
```

* The **mood** changes slowly. It must hold for at least **8 s**, except that Fearful can start at once. (There is no Alert mood: not knowing where the enemy is gets the Scouting tactic, §6e.)
* The **plan** comes from the mood and the situation. It must hold for at least **6 s**, unless a "break" condition fires (§4).
* Fire discipline (when to shoot) follows the mood (§5).
* Everything is written to the behaviour log: "mood Calm → Fearful (cannot penetrate T-1 frontally, it penetrates me at 900 m)".
* The vanilla plan logic is replaced completely. The vanilla driver moves (move to point, face target, flank,
  reverse) are reused where they fit. New moves are added as custom driver tasks.

---

## 1a. Performance budget (must hold at 20 v 20 = 40 AI vehicles)

Target: **under 0.5 ms per frame for all 40 vehicles combined**. Measured by the mod itself and written
to the behaviour log every 10 s ("AI cost: 0.21 ms/frame avg, 0.9 ms peak").

| Rule | How |
|---|---|
| Think at 1 Hz, spread out | Mood, plan, scores and target choice run only in the vanilla slow tick (1 s), which the game already staggers across vehicles. Nothing tactical runs per frame. |
| Fast tick (20 Hz) does almost nothing | Only the fire-gate value and the **current target's** "just fired" check (one float). No scoring, no raycasts, no logging. |
| Shared facts, computed once | One registry entry per vehicle, refreshed once per second: position, hull and gun facing, mass, "just fired" flag, speeds. Every enemy reads the same entry, so 20 tanks looking at one enemy cost one read, not 20. |
| Team brain, not 20 brains | One coordinator per team at 1 Hz assigns Pincer roles and shares known enemy positions; vehicles don't each search for allies. |
| Few targets considered | Only the top 5 targets of the vanilla list are scored. |
| Raycasts on a budget | Cover/line-of-sight searches are the only expensive work: at most 2 vehicles search per frame, about 16 rays each, from a queue. Found cover points are cached on a shared map grid and reused by every vehicle. |
| Plans are sticky | Hold times (§1) stop constant re-planning, which is also what stops repeated NavMesh path requests. |
| Speeds computed once | Top and reverse speed are calculated at spawn, not per tick. |
| No garbage | No LINQ, no per-tick allocations, reused lists and arrays; game objects and transforms cached once per vehicle. |
| Logging free when off | Every log line is skipped before any text is built when the behaviour log is off. |
| Cheap fallbacks under load | If the measured cost goes over budget, cover searches are delayed first, then team coordination drops to every 2 s. Fire and movement are never delayed. |

---

## 2. What the AI knows

| Fact | Source | Notes |
|---|---|---|
| Visible enemies, distance, velocity | vanilla detection | ✔ |
| Last known position of enemies out of sight | vanilla long-term memory | ✔ |
| Allies nearby / knocked out | vanilla | ✔ |
| Hits I landed: side, penetrated or blocked, which ammo | this mod | ✔ |
| Hits I received: penetrating / blocked, bearing | vanilla + this mod | ✔ |
| Own state: immobile, gun usable, ammo left by type | vanilla + ammo mod | ✔ |
| My penetration against each type at a given range | ammo mod API 2 | ✔ |
| **Extra info**: approved in principle (the AI is given special information) | | |
| Target's mass vs mine | rigidbody | ✔ **confirmed by you**, already read (kg, verified in the log) |
| Own max forward speed and max reverse speed | engine max RPM × gear ratios (top forward gear, top reverse gear) × drive sprocket, computed at spawn; corrected upward by the fastest speed actually reached in battle | ✔ **confirmed by you** (see §6a) |
| Enemy gun's penetration | **not given** (would be cheating) | ✘ judged from hits on itself and its allies (§2d) |
| Target's hull facing | target rigidbody's forward | ✔ **confirmed by you** (already read for target scoring) |
| Target's gun facing | target's gun object (`IGunnerControl.WeaponGameObject`) forward | ✔ **confirmed by you** |
| Target just fired | a drop in the target's `IGunnerControl.ReloadFraction` (§2a) | ✔ **found**, simplest option |
| Enemy armour thickness | **not given** (would be cheating) | ✘ the AI judges armour for itself (§2b) |

Without armour data the AI **estimates** whether it can penetrate from history: hits blocked or penetrated,
on each side, with each ammo type (§2b).

### 2b. Judging armour for itself

The AI never reads the target's armour. It works out an **armour estimate per target per side** (front / side / rear)
from its own shots, the way a gunner would:

| Evidence | What it concludes |
|---|---|
| Nothing yet | A first guess from the target's mass compared with its own (heavier → assume a tougher front). Sides and rear are assumed weaker than the front. |
| My round **penetrated** that side | That side is thinner than my round's penetration at that range. Penetration comes from my own gun via ammo mod API 2, which is knowledge about my own gun, not the enemy. |
| My round was **blocked** on that side | That side is at least as strong as my round's penetration at that range (allowing for angle, so it is a soft conclusion). |
| Several results | It keeps the range between "blocked by" and "penetrated by", so it gets more certain with each hit. |

Use: **CanHurt(side)** = how my best round at the current range compares with that estimate. This drives ammo choice,
fire discipline (no shots at a side it can't get through), flank choice and the Futile mark.

Cheap by design: two numbers per side per target, updated only when a hit result comes in.

**Shared by design (confirmed by you).** Knowledge is filed under the **target's design**, not the single vehicle,
and passed to every ally (subject to the commander rule, §2c).
Example: an enemy T-14 fires APHE at my M58 and it is blocked. Every other T-14 on its team (with a living commander)
now knows its APHE won't penetrate an M58 on that side at that range, before it fires a shot.

| Stored per | Content | Who can use it |
|---|---|---|
| target design + side | armour estimate in **mm** (the "blocked by / penetrated by" range) | any ally, any gun: it compares its own round's penetration at its own range |
| target design + side + shooter design + ammo type | direct results (blocked / penetrated, at what range) | allies of the same design (same gun), who skip the guessing |

* "Identical design" means the same design name. The instance number the game adds to each copy is ignored ("M58 MBT (1)" and "M58 MBT (2)" are both "M58 MBT").
* The range matters: APHE blocked at 1,500 m doesn't rule out APHE at 300 m. The mm estimate keeps that apart.
* Cost: one small table per enemy design per team, updated only when a hit result arrives.

### 2d. Judging the enemy gun (confirmed by you)

The AI never reads the enemy gun's penetration or ammo. It judges it from **hits taken by itself and its allies**:

| Evidence | What it concludes |
|---|---|
| Nothing yet | A first guess from the enemy's mass compared with its own (heavier enemy → assume a stronger gun). |
| An enemy design's shot **penetrated** one of our designs on a side at a range | that enemy design can penetrate that side of that design at that range or closer |
| An enemy design's shot was **blocked** | that enemy design can't penetrate that side at that range (soft: it may have used weaker ammo or hit at an angle) |

* Stored per **enemy design + our design + side**, with the ranges. This mirrors §2b, so it costs one small table per enemy design, updated only when a hit lands.
* My own hits are always known to me; allies' hits arrive through the team (§2c commander rule, whole team, 2 s delay).
* Where the shot came from: the hit's bearing plus the enemy that "just fired" (§2a) in that direction. If no enemy matches, the result is stored as "unknown shooter" and only nudges the guess.
* Use: **CanHurtMe(E)** for my design and the side I show at the current range. This drives mood (Fearful when it gets through me
  and I can't get through it), safe range (stay outside the range where it penetrated us), and Hold & Angle (show the side it failed against).

### 2e. The player's tank (confirmed by you)

| Rule | Detail |
|---|---|
| **Controlled only by the player** | the mod never drives, aims, fires, caps the speed of, or changes ammo for the tank the player controls, in any situation. It has a vanilla AI commander (the log's "New Vehicle"), and the mod gives that commander no plans, moods or orders |
| **Regroup target** | retreating AI allies may regroup on the player's tank like any other ally (§6c) |
| **Charge** | the player's tank counts toward the group and the outnumbering check. When it is in a charge group, **it is the leader at the tip** (the player can't be told to hold a slot), and the AI tanks take their Arrow/Echelon slots around it. **No exceptions (confirmed by you): the player's tank is never speed-capped or interfered with in any way**, even when it leads a charge. The followers chase their slots at whatever speed they need; if the player outruns them, that is the player's choice |
| **Shared data** (approved) | the player's hits (given and taken) are reported to allies like any tank's, if the player's commander is alive. Proposal: yes |

### 2c. Sharing target data between allies (limited)

Allies pass on what they learned (armour estimates, enemy positions, "it just fired", Futile marks) through
the team coordinator, **only between tanks that have a working commander**.

| Rule (confirmed by you) | How it is checked |
|---|---|
| A tank designed **without a commander** can **never receive** data from allies | at spawn: the vehicle's crew has no `Commander` role (`IVehicleCrewController.TryGetRole<Commander>`) |
| A tank whose **commander was killed** can **never receive** data again, for the rest of the match (even if another crewman takes over) | checked once per second: the Commander role is no longer operated by a living crewman (`CrewTask.OperateCount` = 0 / the crewman's `HealthFraction` = 0); latched permanently |
| Such a tank can also **never send** data to allies (nobody reports) | same check; its findings stay with it |
| Data is shared across the **whole team**, at any distance | one coordinator per team; reports arrive after a 2 s delay (tunable, 0 = instant) |
| Such a tank still uses everything **it sees itself** | its own eyes and its own hit results only |

To confirm at the first test: which of the two signals flips when the commander dies (logged as "commander killed, cut off from allies").

**Radio (built 2026-12-21, untested):** with Module Overhaul installed, `CanShare` also needs a working, powered
radio (`ModuleBridge.RadioWorking` -> `ModuleOverhaul.Api.RadioWorking`, checked once a second; not latched: a repaired
radio reconnects the tank). No radio part at all counts as no radio. A cut-off scout ignores team sightings. Without
Module Overhaul every tank counts as having a radio. Group tactics within 150 m (pincer, charge) still include it.

**Earlier plan:**

| Future rule | Code status |
|---|---|
| Ally data travels through a **radio module** fitted to the tank | written as a commented-out check in the "can share" test, with a TODO naming the radio module |
| **Radio destroyed** → the tank is cut off (cannot send or receive), even with a living commander | same commented-out check; until then only the commander rule applies |
| (the radio module will also let data transmissions between allies be intercepted) | not designed yet; the sharing step goes through one function so interception can hook in there later |

Cost: one bool per vehicle (latched), the role check once per second; sharing is done once per second by the team coordinator.

### 2a. "Did my target just fire?" (reload check, lowest cost)

* Every vehicle, the player's included, already gets a vanilla AI commander that this mod tracks (seen in the
  log: "New Vehicle" is the player). Each commander's gunners hold an `IGunnerControl` with **`ReloadFraction`**
  (0 → 1 while reloading) and **`Firing`**.
* The target's commander is found by its entity id (a dictionary lookup that is already kept). No new hooks
  and no per-shot events: one float read per gun, per target, each 0.05 s tick.
* **Just fired** = its ReloadFraction dropped since the last tick. **This event is the only thing used.**
* **Not used (your call):** how far along its reload is, or any guess of when it can fire again. Reload time varies too much
  (shots already fired, which ammo comes next, crew, and so on), so no behaviour depends on an expected reload time.
* Fallback when the target has no commander: the ammo mod's loader for that weapon (`LoadTask.State` /
  `LoadFraction`).
* To confirm at the first test: that the value runs 0 → 1 (not 1 → 0), and that a player's shot shows up the same way.

What it is used for (proposal):
| Use | Mood / plan |
|---|---|
| Start the peek right after the target fires | Defensive / Fearful / Sneaky: Peek and Fire |
| Start a push or a dash across open ground right after it fires | Aggressive: Push, Bound Forward |
| Duck (reverse / angle hull) when its gun points at me and it has **not** just fired | all moods; Fearful: Break Contact |
| Ambush: hold fire until it has fired at someone else, then strike at once | Sneaky: Ambush, Stalk |
| Pincer: the flanker crosses the target's view right after it fires | Pincer |

---

## 3. Situation scores (inputs to mood)

Each score is 0–1 and computed per enemy, then summed over all visible or recent enemies.

| Score | Meaning | Rough formula (tunable) |
|---|---|---|
| **CanHurt(E)** | I can penetrate enemy E | my best penetration at range compared with my own armour estimate (§2b) for the side I'll see |
| **CanHurtMe(E)** | E can penetrate me from the enemy-gun judgement (§2d) for my design and the side I show at the current range; mass ratio as a first guess |
| **Threat(E)** | danger from E right now | CanHurtMe × (E sees/faces me) × closeness |
| **Opportunity(E)** | worth attacking | CanHurt × (side/rear exposed) × (E not facing me) |
| **Health** | my condition | 1 − (recent penetrations, crew lost, immobile, gun out, ammo low) |
| **Odds** | force ratio | (active allies + 1) ÷ active enemies nearby, weighted by CanHurt / CanHurtMe |
| **Detected** | enemy knows where I am | shot at / hit in the last 20 s, or an enemy is facing me within its view |

---

## 4. MOODS

| Mood | Enters when (any) | Leaves when | Default plans | Range preference | Retreat threshold | Target choice |
|---|---|---|---|---|---|---|
| **Aggressive** | after first contact: Odds ≥ 2, or the enemies met so far can't hurt me (§2d) | Odds < 1.5 or Health < 0.5 | Charge, Push, Flank, Pincer, Finish | close (≤ 400 m) | 2.5 penetrations | weakest / already penetrated |
| **Calm** (balanced) | default; Odds ≈ 1 and fair matchup | any other mood triggers | Hold & Angle, Hull-down, Bound Forward, Flank, Charge (with a clear advantage) | my best effective range | 1.5 | best Opportunity |
| **Defensive** | after first contact: Odds < 1; or Health < 0.6; or CanHurtMe high and CanHurt low frontally | Odds ≥ 1.5 and Health ≥ 0.7 | Peek and Fire, Hull-down, Hold & Angle, Fall Back, Ambush | long, at the edge of where it can hurt me | 1.0 | biggest Threat that I can hurt |
| **Fearful** | Health < 0.3; or gun/ammo gone; or no enemy is CanHurt and some enemy CanHurtMe; or Odds < 0.34 | Health and Odds recover above Defensive levels and no enemy CanHurtMe in sight, held for 15 s | Regroup (first choice), Break Contact (only as the first step of a regroup), Peek and Fire (only when it must fight: cornered or can't break contact) | back with its allies | — (already leaving) | fires only in self-defence (§5) |
| **Sneaky** | not Detected, and (the enemy can only be penetrated in the side/rear, or the enemy is heavier by ≥ 15 t), and Odds ≥ 0.5 | Detected, or in position (switches to Aggressive for the shot) | Stalk, Ambush, Peek and Fire, Flank (wide) | close for the shot, far while moving | 1.0 | target whose side/rear can be reached unseen |

**Starting mood (confirmed by you):** every tank **spawns Calm**. There is no random bravery.
**First contact decides:** a tank leaves Calm for Aggressive or Defensive only on what it has **learned in contact**: hits given and taken, penetrations and blocks (its own, or shared by allies through §2c), and odds counted from enemies actually seen. Mass and other first guesses steer tactics (e.g. flanking a heavier tank) but never change the mood on their own. Exceptions that need no contact: Fearful when its gun is destroyed or out of ammo. Mission orders still shape behaviour (see the table below), so the preset missions begin the way they were designed.

**Mission orders (confirmed by you: they influence behaviour).** The mood still starts Calm; the order sets what the tank does **before first contact** and **leans the thresholds** after it.

| Mission order | Before first contact | After first contact |
|---|---|---|
| Approach **Aggressive** | advances toward the enemy or the mission objective (as the vanilla Aggressive order did) | thresholds lean Aggressive: Aggressive at Odds ≥ 1.5 instead of 2; retreat threshold +0.5 |
| Approach **Balanced** | holds, or scouts per §6e | thresholds as designed |
| Approach **Defensive** | holds its position, front toward the expected enemy; doesn't scout (the mission placed it there) | thresholds lean Defensive: Defensive at Odds < 1.2 instead of 1; retreats toward its ordered position rather than away from it |
| Approach **Passive** | static, never moves | static; mood only changes fire discipline and target choice |
| **Move to position** / **Join formation** / **Aim at position** | carried out as ordered (vanilla) | **always carried out, in every mood** (confirmed by you): no mood breaks off a mission order; tanks fire on the way per their mood's fire discipline |
| **Halt** | stays put | stays put; mood only changes fire discipline and target choice |

Mission orders win over the mod's own plans wherever they conflict, until the order is finished or replaced.

---

## 5. Fire discipline by mood

| Mood | Fires when | Holds fire when |
|---|---|---|
| Aggressive | target in sight and aimed (current tight gate) | target known impenetrable on the facing side with all ammo |
| Calm | aimed, and CanHurt on the facing side ≥ 0.3 | target impenetrable on the facing side; or firing would reveal a hull-down spot it is about to leave |
| Defensive | aimed, and (CanHurt ≥ 0.3 or the target is shooting at me) | target far beyond the range where my pen works |
| Fearful | **once it has been spotted (confirmed by you)**: hit in the last 20 s, an enemy gun pointing at it, or the target shooting at it. Also when an enemy is within 150 m, from a Peek and Fire it was forced into, and **while retreating, whenever its gun comes on target** (§6c) | only while still unseen (don't reveal myself) |
| Sneaky | in position (an ambush spot or a Peek and Fire), the target shows side/rear, and the shot is likely (distance ≤ 600 m) | everything else, so it isn't seen |

"Pointless attack" rule (all moods): after **N blocked hits on every reachable side with every ammo type**,
the target is marked **Futile**. The AI stops firing at it, deprioritises it, and changes plan (outflank → if there is no reachable weak side, avoid it).

---

## 6. PLANS (tactics catalogue)

Implementation key: **V** = vanilla driver task reused · **V+** = vanilla task with my own computed position · **N** = new custom driver task.

| # | Plan | What it does | Used by moods | Breaks off when | Impl |
|---|---|---|---|---|---|
| 1 | **Hold & Angle** | stays put, turns the hull 25–35° off the threat to raise effective armour (if there is a turret) | Calm, Defensive | threat moves > 40° off; ≥ 4 shots from this spot | N |
| 2 | **Hull-down** | finds a crest or cover within 60 m that hides the hull but not the gun, moves there, holds | Defensive, Calm | penetrated there; no shot for 20 s | N (cover finder + V+ move) |
| 3 | **Peek and Fire** | full cover → wait for the target to fire (max 8 s) → full-throttle dash to the firing point (≤ 15 m) → fire 1 (or 2–3 if its own reload ≤ 4 s) → reverse to cover. Full spec in §6b | Defensive, Fearful, Sneaky (never Aggressive: it doesn't waste time hiding) | target lost; cover gone | N |
| 4 | **Bound Forward** | advances to the next cover point 100–150 m closer, then holds | Calm, Aggressive | taking penetrations; reached preferred range | V+ |
| 5 | **Push** | drives straight at the target to close range, firing on the move or stopping to fire | Aggressive | Health < 0.5; odds turn | V (close distance) |
| 6 | **Flank** | drives an arc to hit the target's side (vanilla offset, or a wider arc of my own). **Never used by tank destroyers (§6f)** | Aggressive, Calm, Sneaky | target turns to face; I'm penetrated | V / V+ |
| 7 | **Stalk** | wide route outside the target's view cone (and out of line of sight if possible) to its side/rear; doesn't fire en route | Sneaky | Detected; in position → shoot | N (route via waypoints) |
| 8 | **Pincer** (team) | with allies: one or more hold the target's front (Hold & Angle), the others Flank from opposite sides | Aggressive, Calm (≥ 2 allies on 1 target) | ally lost; target dead | N (team coordinator) |
| 9 | **Finish** | target is burning, immobile or gunless: closes to a safe angle and finishes it only if it still shoots, otherwise ignores it | Aggressive, Calm | target stops being a threat | V+ |
| 10 | **Fall Back** | reverses (front to the enemy) **toward the nearest group of allies**, using cover on the way; only to plain cover if no ally is reachable | Defensive, Calm, Aggressive (on retreat threshold) | out of the threat's sight; reached cover | V+ (reverse move) |
| 11 | **Break Contact** | gets out of line of sight first (reversing), then heads **straight for the nearest group of allies** (never to a far-off hiding spot) | Fearful | out of sight → Regroup | V+ |
| 12 | **Regroup** | drives to the nearest group of active allies, takes a spot beside or just behind them facing the enemy, and **fights from there** (Hull-down / Hold & Angle / Peek and Fire) | Fearful, Defensive (outnumbered) | joined allies → mood re-evaluates | V+ |
| 13 | **Ambush** | stays hidden in cover covering the enemy's likely approach; holds fire until a side/rear shot or the target is within kill range. Not a retreat: it is chosen near allies or on the enemy's path, never as a hiding place | Sneaky, Defensive | Detected; target passes | N (cover finder) + V (face) |
| 14 | **Scout** (one tank per group) | nobody knows where the enemy is: the group's fastest-enough, lightest tank drives out to regain sight of the last known enemy position, or tours the map's outskirts if no enemy has been seen yet this match. Full spec in §6e | any mood except Fearful (chosen by the team coordinator) | enemy found; nothing found at the last spot | N (coordinator + vantage finder) |
| 15 | **Face Threat** (reaction) | hit by an unseen enemy: turns the front toward the hit bearing and reverses toward cover or allies | any mood | enemy found | V (face) + V+ |
| 16 | **Charge** (group) | several allies close together that outnumber the enemy all drive at the enemy (or its last known position) together in Arrow or Echelon formation. Only the **leader** is speed-capped (20 mph); the others drive as fast as they need to hold their slots. Full spec in §6d | Aggressive, Calm | group no longer outnumbers; enemy gone; member Fearful (that member leaves) | N (team coordinator + leader speed governor) |
| — | **Immobile** | can't move: points the hull at the threat if the tracks still turn, picks targets it can hurt, fires per mood | any | — | V |

### 6c. Retreat rule: always regroup (confirmed by you)

The AI never hides from the enemy or leads it on a chase around the map. **Every retreat ends with the allies.**

| Rule | Detail |
|---|---|
| Destination | the nearest group of **active allies** (the team's positions are known to every tank, the same as vanilla's ally awareness; this is not the shared target data of §2c, so it doesn't need a commander) |
| Route | reversing, front to the enemy, using cover on the way; it turns and drives forward only once out of the enemy's sight |
| Arrival | takes a spot beside or just behind the allies, facing the enemy, and fights from there (Hull-down / Hold & Angle / Peek and Fire). The mood is re-checked: being with allies raises the Odds |
| No hiding spots | no retreat ever targets a distant hidden spot. "Hide" is removed as a plan; Ambush stays, but only near allies or on the enemy's path |
| No ally reachable | falls back to the nearest good cover **within 150 m** and fights from there (Peek and Fire / Hull-down). It doesn't run further |
| **Firing while retreating (confirmed by you)** | any retreating tank **may fire whenever its gun comes on target**, in every mood (this overrides Fearful's hold-fire while it retreats). The hope is to break the pursuer's track and stop the chase, but the AI doesn't aim for tracks or try to force a critical hit; it simply takes the shot it gets. This includes tank destroyers: retreating is their one exception to "never fires on the move" (confirmed by you) |
| **Smoke (planned, inactive)** | when a retreat starts, the tank would fire its smoke grenades toward the threat to cover the retreat. **No smoke module exists yet**, so this is written as an inactive hook: one `OnRetreatStarted` point that today does nothing but log "retreat: no smoke module". It is commented out until the module exists, like the radio hook (§2c) |
| Last tank on the team | enemy known: holds the best cover within 150 m and fights. **No enemy known: it scouts (§6e), whatever its speed**, because the match can only be won by finding the enemy |

### 6d. Charge (group tactic, defined by you)

"We will smash the enemy" (Aggressive) or "we have a tactical advantage" (Calm).

| Part | Rule |
|---|---|
| **Group** | **3 or more** active allied tanks, each within **150 m** of another member (approved). Found by the team coordinator once per second (at most 20 tanks per team, so about 200 distance checks: trivial) |
| **Outnumber** | the group outnumbers the enemies it can see or knows of around the target area (within 600 m of the target) |
| **Mood gate** | Aggressive members: outnumbering is enough. Calm members: they also need a clear advantage, either **Odds ≥ 2**, or the group can penetrate the target (§2b) while the target has failed to penetrate them (§2d) (approved). The charge starts when the majority of the group passes. **Only Aggressive and Calm tanks can start or join it: Fearful, Defensive and Sneaky tanks never trigger or join a charge (confirmed by you)**, and they don't count toward the group size |
| **Destination** | the enemy, or its last known position (shared, §2c), in **Arrow** or **Echelon** formation (below), never a line |
| **Formation** | **Arrow (wedge)**, the default: the leader at the tip, the others alternating left and right, each slot 25 m behind and 25 m to the side of the one ahead. Every gun can fire forward and the flanks are covered. **Echelon** (left or right): one diagonal stepping back away from the enemy's side, used when the enemies are off to one side of the charge direction (more than 30°), so every tank can fire toward that side without its own allies in the way (approved) |
| **Leader** | if the player's tank is in the group it always leads (§2e). Otherwise the heaviest tank takes the tip (the most likely to survive the first shots) (approved). If the leader is knocked out or leaves, the next heaviest takes over |
| **Keeping slots** | slots are offsets from the leader, turned to face the charge direction, recalculated once per second by the coordinator. Each tank is given the free slot nearest to it, so no one crosses the formation. Followers have no speed cap: they drive as fast as they need to reach and hold their slots |
| **Speed (confirmed by you)** | only the **leader** is capped, at **20 mph**, so nobody outruns the group; **the player's tank is never capped** (§2e): when the player leads, nothing limits its speed. The cap is a throttle governor on the tank's crew driver, which drives both AI and player tanks: when the leader is over 20 mph its throttle is cut back, one comparison per tick. Followers are not capped. A leader slower than 20 mph just drives at its own top speed. The governor checks that the tank is AI-controlled before touching it |
| **Firing** | fires on the move: no stop-to-fire halts during the charge (they'd break the formation) (approved). **Tank destroyers are the exception: they halt briefly to fire, then catch up (§6f)**. Once followers are in their slots they move at the leader's pace (≤ 20 mph), which keeps the guns reasonably accurate |
| **Close in** | within 150 m of the target, each tank steers toward the target's side instead of its front |
| **Ends when** | the target and its nearby allies are destroyed or out of sight at the last known position; or the group no longer outnumbers them (losses) → each member re-checks its mood |
| **Leaving** | a member that turns Fearful or passes its retreat threshold leaves the charge and follows the retreat rule (§6c): it regroups with the nearest allies, normally the charging group itself |
| **Commander rule** | the coordinated start uses team data (§2c), so a tank with no living commander can't receive the order. Approved: it **joins by sight** when allies within 150 m of it start charging, and only if its own mood is Aggressive or Calm |

### 6e. Scouting (replaces the Alert mood, defined by you)

"None of us know where the enemy is."

| Part | Rule |
|---|---|
| **When** | no tank in the group can see an enemy, and the team's shared data (§2c) has no enemy sighting from the last **20 s** (approved) |
| **Who** | **one tank per group**, chosen by the team coordinator: top speed **above 20 mph** (required), preferring **the lightest** tank in the group. A living commander is **not required** (confirmed by you); without one the scout still hunts, it just can't report what it finds (§2c), so it fights on its own mood. If no tank qualifies, the group doesn't scout. **Exception: the last tank alive on the team may always scout, whatever its speed** (confirmed by you): the match is only won by finding and killing the enemy |
| **Everyone else** | holds good positions near the group (Hull-down / Ambush, front toward the last contact or the enemy side of the map). No roaming: the game's own scout wandering is switched off for all AI |
| **Enemy seen before this match** | the scout drives to a **vantage point**: a reachable spot with line of sight to the **last known enemy position**, on the group's side of it and as close to the scout as possible. Found once with about 24 line checks through the shared raycast queue (§1a). Several old positions → the most recent first |
| **Never seen an enemy this match** | the scout tours the **outskirts of the map**: waypoints on a loop about 150 m inside the map edge (read once per map from the game's `WorldBounds`), starting at the nearest point and heading toward the far (enemy) half first |
| **Nothing at the last position** | marks it cleared and tries the next older one. When none are left, it switches to the outskirts loop |
| **Contact** | reports at once (team data, §2c), stops scouting, and its mood takes over. A light scout facing a stronger enemy normally regroups (§6c) |
| **Firing** | holds fire while scouting unless the shot is very likely to penetrate, or it is fired upon. Its job is to find, not to fight (approved) |
| **Cost** | the coordinator picks scouts once per second; the vantage search runs once per destination |
### 6f. Tank destroyers (defined by you)

**Designation:** a tank is a **tank destroyer (TD)** if its main gun has **no turret**, or sits on a turret that **can't traverse 360°**.
Decided once at spawn and written to the log ("StuG: tank destroyer (casemate)" / "(turret limited to −15°…+15°)").

| How it is detected | Detail |
|---|---|
| No turret | the game's own `Casemate` flag on the AI's combat state, or no turret ring (traverse motor) between the main gun and the hull |
| Limited turret | the main gun's turret ring has traverse limits (the ring's `MinAngle` / `MaxAngle`) covering less than 360°. Other limited rings (e.g. a machine-gun mount) don't count; only the main gun's ring matters |
| To confirm at the first test | how the game stores "unlimited" on a full-traverse ring (e.g. both angles 0, or −180…180) |

**Never flanks (confirmed by you).** Proposed other exemptions, maneuvers that turn the hull (and so the gun) away from the enemy (approved):

| Maneuver | TD behaviour |
|---|---|
| Flank (plan 6) | **never** |
| Stalk (plan 7) | never (it is a wide flank) |
| Pincer (plan 8) | **prefers the front-holding role (confirmed by you)**: the coordinator gives that role to a TD first; a TD is never a flanker |
| Charge (plan 16) | joins, but drives **straight at** the enemy; doesn't swing to the target's side at close range. To fire it **halts briefly**, then catches up to its slot (followers have no speed cap) (confirmed by you) |
| Hold & Angle (plan 1) | angles the hull only as far as its gun can still reach the target (a casemate: not at all) |
| Scout (plan 14) | not chosen as a scout unless it is the last tank alive |
| Firing on the move | **never (confirmed by you)**: TDs often have long reloads and shouldn't waste the shot. A TD fires only when halted. **One exception: while retreating it may fire whenever its gun comes on target** (§6c, confirmed by you) |
| Preferred plans | Peek and Fire, Hull-down, Ambush: a TD fights best facing the enemy from cover |

### 6b. Peek and Fire (plan 3, defined by you)

**Safe position** = terrain blocks every line of sight between the tank and the enemy (full cover, not hull-down).

| Step | What happens | How (game's own systems) |
|---|---|---|
| 1. Take cover | drive to the safe position, front toward the enemy | driver destination + FaceDirection; game pathfinding and steering |
| 2. Wait | hold in cover, gun pre-laid on the enemy's last known position | game `AimAtPointTask` (gun layer) |
| 3. Choose the moment | go as soon as the target **just fired** (§2a); don't wait forever: go after **8 s** max. Also go at once if the target's gun points away from the peek line | "just fired" check + gun facing |
| 4. Peek | **one continuous dash at full throttle** straight to the chosen firing point (computed in advance), front toward the enemy, then brake hard to stop on it. No creeping, no stepping | driver destination set **past** the firing point, so the game's driver doesn't ease off the throttle as it nears it; Halt issued when the tank's own stopping distance (measured) is reached |
| 5. Lay and fire | halt, lay, fire | game gunner; the tight fire gate |
| 6. Back to cover | **full-throttle reverse** to the same safe position **immediately after the shot**; brakes once covered | driver destination past the safe position + ForceReverse; Halt at the stopping distance |
| Multi-shot | if my reload is **4 s or less**: fire **2** shots (3 if the target just fired or is facing away), then reverse | own reload rate, measured |
| Safety limits | not fired within **4 s** of being exposed → back to cover anyway. Hit while peeking → back to cover, and the next peek uses a different spot | |
| Vary the spot | after 2–3 peeks from the same place, or if the enemy keeps its gun on it, shift sideways to a new safe position | so the enemy can't pre-aim |

Only for tanks with a reverse speed of at least 15 mph (§6a).

**Finding the safe position (the expensive part, done rarely)**
* Candidates: points behind and beside the tank, away from the enemy (about 12), snapped to the navmesh (reachable).
* **Covered** = the line from the enemy's gun height to my turret-top height (+0.5 m margin) is blocked at that point.
  It's checked against the top 3 known threats, not just the target. It uses the game's own "obstruction" mask, the same
  one its gunners use to decide whether a shot is blocked.
* **Peek point** = from the safe position toward the enemy, the first spot where my gun height can see the target (the search checks every 2 m; the tank itself drives there in one dash).
* **Must be close to the safe position (confirmed by you)**: the firing point is **at most 15 m** from the safe position.
  If no firing point lies within 15 m, that safe position is rejected and the next candidate is tried.
  - There is **no time limit** on the trip (a 4 s cap was rejected: most tanks, especially cresting a hill, can't make it).
  - The AI still **estimates** the trip time (its own speeds, measured acceleration, slower uphill). It uses that estimate only to
    **rank** candidates (shortest exposure first).
* Cost: about 40–70 line checks, once per setup, through the shared raycast queue (§1a). Then 1–2 checks per cycle to re-confirm the spot.

**Feasibility verdict: feasible with the game's pathfinding, moderate effort, needs in-game tuning.**

| Part | Rating | Notes |
|---|---|---|
| Dash out, stop, reverse back | ✔ good, one thing to tune | One continuous move each way (firing point ≤ 15 m from cover). The game's driver normally **eases off the throttle as it approaches its destination** (its throttle-distance settings), which would make the dash slow. So the destination is set beyond the firing point and the tank is halted on the spot: full throttle the whole way, then one hard stop. The stopping distance is measured per tank (a few metres of overshoot is acceptable: it is still in view). Done by taking over a game move task's instructions, so no new task type has to be injected. |
| Keep the gun laid while hidden | ✔ good | `AimAtPointTask` already exists |
| Detect a safe position | ✔ reliable on hills, ridges, rolling ground, buildings; ✘ none on flat open ground (then the AI simply doesn't pick this plan) | |
| Risks to check at the first test | | (1) Whether trees and bushes count as blocking in the obstruction mask (they may hide but not stop shells). (2) Stopping distance after the dash: the halt point is tuned from measured braking. (3) That the 0.3 s re-acquire (decided below) works without upsetting the zeroing fix. (4) A moving enemy: the spot is re-checked each cycle. Not accounted for (your call): gun depression; a gun that can't depress enough is a design flaw. |

Decided: the AI knows the target just fired at any distance, through terrain (no earshot limit).

Decided: when the gun is already laid on the target's last known position, the game's 1 s target-acquire delay is cut to **0.3 s**
(done in the existing aiming patch, by starting the acquire timer at 0.7 s for that target).

### 6a. Mobility rules (confirmed by you)

| Rule | Effect |
|---|---|
| Max forward speed below **20 mph** (Slow tank) | **never scouts** (plan 14 needs a top speed above 20 mph), **unless it is the last tank alive on its team** (§6e). With no enemy known it holds a good spot near its group (Hull-down / Ambush, front toward the last contact or the enemy side of the map) |
| Max reverse speed below **15 mph** | **never uses plan 3 Peek and Fire**; uses Hull-down (static) or Hold & Angle instead |

Both speeds are written to the log when the vehicle spawns, e.g. "Tiger: top speed 23 mph, reverse 4 mph → no peek".

---

## 7. Scenario matrix (incl. unfair matchups)

| # | Situation | Expected mood → plan |
|---|---|---|
| 1 | 1 v 1, both can penetrate each other | Calm → Hull-down / Hold & Angle, Flank if it doesn't face me |
| 2 | 1 v 1, it can penetrate me, I can only get through its side/rear | Sneaky (if undetected) → Stalk → shot; if Detected → Defensive → Fall Back toward allies, Ambush its approach from beside them |
| 3 | 1 v 1, it can penetrate me, I can't penetrate it anywhere | Fearful → Break Contact → Regroup with allies (so the team deals with it); never fires at it except cornered |
| 4 | 1 v 1, I can penetrate it, it can't penetrate me | Aggressive → Push / Finish (no cover needed) |
| 5 | Neither can penetrate the other | Calm → try every side (Flank / Stalk); all Futile → disengage, pick another target or wait (Ambush) |
| 6 | Outnumbered 1 v 3+ | Defensive/Fearful → Fall Back toward allies → Regroup; Hull-down beside them |
| 7 | Outnumbering 3 v 1 | Aggressive/Calm → Charge as a group; Pincer instead if the target can't be penetrated from the front |
| 8 | Target ≥ 15 t heavier | Sneaky or Calm → Flank / Stalk (side shots); avoid a frontal duel |
| 9 | Target ≥ 15 t lighter | Aggressive or Calm → Bound Forward / Push, angle the hull |
| 10 | Enemy outranges me (penetrates me at 1500 m, I need 600 m) | Defensive → Break line of sight, Bound Forward between covers, never sit in the open |
| 11 | I outrange the enemy | Calm/Defensive → hold at the range where I penetrate and it doesn't, Fall Back if it closes |
| 12 | Surprise contact < 150 m | Aggressive if Odds ≥ 1 (brawl: keep moving to its side); else Break Contact |
| 13 | Hit by an unseen enemy | Face Threat → Hull-down or back toward allies; if the shooter stays unseen, the group sends a Scout (§6e) |
| 14 | Immobilised | Immobile: fire at anything it can hurt; mood Defensive |
| 15 | Gun destroyed / out of usable ammo | Fearful → Break Contact → Regroup |
| 16 | Heavily damaged (crew lost, repeated penetrations) | Fearful → Break Contact → Regroup; fights from beside its allies once recovered |
| 17 | Ally knocked out next to me | mood re-checked (Odds drop); Defensive if the killer is CanHurtMe-high |
| 18 | Last vehicle on my team | no one to regroup with: holds the best cover within 150 m and fights there; if no enemy is known it scouts to find one (§6c, §6e); thresholds lean Defensive (approved) |
| 19 | Enemy retreating | Aggressive: pursue to 1.5× my best range; others let it go |
| 20 | Target burning / knocked out | ignored unless it still fires (Finish) |
| 21 | Player in a formation with AI | formation orders win (vanilla, always obeyed, §4); moods only change fire discipline |
| 22 | Passive order (static targets, sandbox) | never moves; mood only changes fire discipline (§4) |

---

## 8. Tunables (all in config; main switches in Options > Gameplay)

| Setting | Default |
|---|---|
| Mood min hold / plan min hold | 8 s / 6 s |
| Fearful exit hold | 15 s |
| Retreat thresholds (penetrations) Aggr / Calm / Def / Sneaky | 2.5 / 1.5 / 1.0 / 1.0 |
| Futile after blocked hits (per side, all ammo) | 3 |
| Flank mass difference | 15 t |
| Hull angle | 30° |
| Charge: group size / spacing between members / speed cap (leader) / slot spacing / echelon angle | 3 tanks / 150 m / 20 mph (leader only) / 25 m back, 25 m aside / enemies > 30° off axis |
| Slow tank (never scouts) below | 20 mph forward |
| Scout: no sighting for / outskirts inset from map edge / vantage search | 20 s / 150 m / about 24 line checks |
| Peek needs reverse speed of at least | 15 mph |
| Cover search radius | 60 m (hull-down), 150 m (bound) |
| Detected window | 20 s |
| Extra info (enemy pen / facing / armour) | on, one switch each |

---

## 9. Decisions needed from you

1. **Extra info** (confirmed: mass, own speeds, hull facing, gun facing, target just fired). Ruled out, judged by the AI instead: enemy armour (§2b) and enemy gun penetration (§2d). Decided.
2. ~~Temperament~~: decided, no randomness. Every tank spawns Calm; contact results decide the mood.
3. ~~Passive order~~: decided by the mission-order table (§4): static, mood only changes firing.
4. ~~Formations~~: decided by the mission-order table (§4): Join formation is carried out as ordered.
5. ~~Player's own vehicle~~: decided, see §2e: only the player controls it; it still counts as an ally for Charge (leader) and Regroup.
6. ~~Last vehicle on team~~: approved, leans Defensive.
7. ~~Slow tank threshold~~: decided, **20 mph**.
8. ~~Slow reverse and retreating~~ (approved): should a slow reverse speed also change Fall Back / Break Contact (turn around and drive forward to cover sooner instead of reversing 100–200 m)? Proposal: yes, below 8 mph reverse.
9. ~~Build order~~ (approved): (1) situation scores + mood + logging, reusing vanilla moves → test; (2) cover finder + Hull-down / Peek and Fire / Hold & Angle; (3) Stalk + Pincer + Ambush.

---

## 10. Implementation status

**Phase 1 (coded, awaiting the first test):** `Brain.cs`, `Mood.cs`, `Team.cs`.

| Part | Status |
|---|---|
| Player's tank never touched (§2e) | every action checks `IsPlayer` (the vehicle the game's VehicleController drives): no plans, fire gate, ammo, aim or target changes. Its hits and shots are still learned from |
| Speeds (§2, §6a) | from the powertrain's design estimate, raised by the fastest seen; logged at spawn. Used by phase 2/3 |
| Tank destroyer (§6f) | casemate flag, or the main gun's turret ring limits; logged with the raw limits. Never flanks (vanilla flank is replaced by hold), never fires on the move unless retreating |
| Just fired (§2a) | reload fraction drop, every vehicle including the player's; the first one per vehicle is logged to confirm the direction |
| Commander rule, team sharing (§2c) | commander role checked at spawn, death latched; reports through one `Team.Transmit` (radio hook commented out), 2 s delay |
| Armour and enemy-gun judgement (§2b, §2d) | per design, shared; also starts a tank on better ammo when an ally of its design already found a type blocked |
| Scores and moods (§3, §4) | all five moods with hold times, hysteresis, mission-order leaning, last-tank leaning |
| Plans | through the vanilla plans: Aggressive → push / flank; Calm → vanilla, flanks much heavier targets; Defensive → hold, regroup when outnumbered; Fearful / retreat → fall back **to the nearest ally** (vanilla fall-back point moved beside the ally; within 150 m if none); Sneaky → flank. Mission orders (formation, halt, move) pause the mod's plans |
| Fire discipline (§5, §6c) | per mood; retreating tanks take any shot they get |
| Smoke hook (§6c) | inactive, logs "retreat: no smoke module" |
| Cost meter (§1a) | "AI cost" line every 10 s |

**Phase 2 (coded, awaiting the first test):** `Cover.cs`, `Moves.cs`. Option: Options › Gameplay › "AI cover and positions"; config section [Positions].

| Part | Status |
|---|---|
| Cover finder (§1a, §6b) | one shared queue, 2 searches per frame, 16 rays per step; navmesh-snapped candidates (16 ahead/beside for hull-down, 17 behind/beside for full cover); the game's AI obstruction mask; vehicles on the line are looked past; results cached per 10 m cell / 50 m threat cell for 20 s; checked against the target and up to 2 other threats |
| How a position is driven | the plan stays the vanilla hold (FaceTargetTask); while a position is active its driver instructions are rewritten every tick (move to a point, reverse, face a direction, halt). The flank task's own face task is left alone |
| Hold & Angle | hull 30° off the threat, on the side needing the least turn; a tank destroyer only as far as its gun still reaches (casemate: not at all); after 4 shots from one spot it looks for a hull-down spot again |
| Hull-down | spot within 60 m where the target can't see the hull but the gun sees it; reverses there if the spot is behind; leaves when penetrated there (spot avoided) or after 20 s without a shot |
| Peek and Fire | full cover + firing point ≤ 15 m; waits until loaded and the target just fired, or its gun points away, or 8 s; dash past the point, halt at the measured stopping distance; 1 shot (2–3 if its reload ≤ 4 s); back after the shots, after 4 s without a shot, or when hit; new cover after 3 peeks or a hit; gun held while dashing and reversing |
| Bound Forward | Calm, target beyond 800 m: hull-down spot around a point 125 m closer; repeats while still too far |
| Face Threat | hit by an enemy it hasn't seen: turns to the shot and reverses 25 m, for up to 12 s or until it sees the shooter |
| Who uses what | Defensive, Fearful last tank, tank destroyers (Calm, Sneaky): Peek and Fire if reverse ≥ 15 mph, else Hull-down, else Hold & Angle. Calm: Bound Forward when far, else Hull-down, else Hold & Angle. Aggressive: unchanged (push / flank) |
| 0.3 s re-acquire | in the aiming patch: a newly acquired target the gun is already laid on (within 2.5°) starts at 0.7 s of the 1 s acquire |
| Stopping distance | measured per tank from its own halts (starts at 3 m/s²) |

**Phase 2 risks to check at the first test:** the vanilla hold task's own flags (logged once per tank) and whether "face direction + stop and rotate" turns the hull as intended; whether the hold task survives while the target is out of sight in cover (if the game drops the plan, the tank waits in cover until it sees the enemy again); whether trees count in the obstruction mask; reverse speed is unknown until measured, so until then only tanks faster than 25 mph peek.

**Phase 3 (coded, awaiting the first test):** `Tactics.cs` (team coordinator + tactics), Ambush in `Moves.cs`. Option: Options › Gameplay › "AI team tactics"; config section [Team tactics].

| Part | Status |
|---|---|
| How a tactic is driven | the mod adds its own driver task to each tank that has a tactic: a vanilla move task at priority 250 whose update is replaced. With no tactic, or while a mission order is active, it passes through to the vanilla tasks below. A copy left behind when the task is re-added retires itself |
| Team coordinator | once per second per team: groups of allies each within 150 m of another; runs charge, pincer and scouting for each group |
| Charge | 3+ Aggressive/Calm tanks (the player counts and always leads), outnumbering the enemies known within 600 m of the target, majority with a clear advantage (Aggressive: always; Calm: odds ≥ 2, or it penetrates the target and the target has failed against it). Heaviest AI tank leads otherwise. Arrow slots 25 m back and 25 m out, alternating; Echelon when the enemies are > 30° off the charge line, stepping back away from them. Slots re-assigned each second (nearest free slot). AI leader capped at 20 mph by a throttle governor on the driver; followers uncapped. No stop-to-fire while charging, except tank destroyers. Within 150 m each tank goes for the target's side (a tank destroyer drives straight at it). Ends when no enemy is left around the target, the group no longer outnumbers it, or under 2 tanks; Fearful, Defensive, Sneaky or retreating members leave. 15 s before another charge |
| Pincer | 2+ Aggressive/Calm tanks on one target whose front is too tough (blocked hits, much heavier, or front known to stop them): a tank destroyer holds the front if there is one (else the heaviest), angled; the others flank on alternate sides via a wide point and then the target's side, and hold there. Tank destroyers never flank |
| Stalk | Sneaky (not a tank destroyer): wide point outside the target's view, then its side/rear 160 m out; holds fire en route; on arrival turns Aggressive for the shot; spotted → mood takes over |
| Ambush | Sneaky tank destroyers, and Defensive tanks with an ally within 200 m that haven't been spotted: a hull-down spot, holding fire until the target shows its side/rear or comes within 400 m; spotted → leaves |
| Scouting | Balanced approach only, no mission order: when nobody in the group has seen an enemy for 20 s and the team has no sighting from the last 20 s, the lightest tank faster than 20 mph (not a tank destroyer; the last tank always) scouts: to a vantage point that sees the newest uncleared sighting (up to 15 checks), looks 5 s, clears it, then the next; with nothing known it tours a loop of 8 points 150 m inside the map's WorldBounds, starting nearest and heading away first. Everyone else halts facing the last contact (or the map centre). Holds fire unless spotted or the shot is very likely to penetrate. Any sighting ends scouting |
| Finish | the target is immobile or gunless and still fired in the last 10 s: drives to a point 100° off its gun, then fires; if it stops shooting for 12 s it is marked ignored (targeted last) |

**Phase 3 risks to check at the first test:** that the replaced move-task update takes over (log "tactic driver task added", then tanks actually follow slots / waypoints); that the speed governor holds the leader near 20 mph; scouting halts every Balanced tank except the scout until the first sighting, so the opening of a skirmish changes completely (check it doesn't stall a match); non-scouts only halt and face (no hull-down search yet before contact).

**Found in the first tests (fixed):** the game's ally count reads 0 inside formations (allies are now counted by the mod); knocked-out tanks kept counting as allies (now: all crew dead, or immobile with the commander dead); the game's "penetrated" flag on a hit only means the shell left the far side, and the ammo mod reports every detonated APHE as absorbed, so **a penetration is now judged by crew health dropping** on the hit; the hit-taken event never fires, so the victim learns from the shooter's report instead (only if it has seen the shooter).

**To confirm at the first test:** which commander signal flips on its death; the reload fraction direction; the speed estimate's units; how a full-traverse ring stores its limits; that the fall-back point is really moved (log "regrouping beside"); that a held mission order is detected correctly (log "mission order ... active").