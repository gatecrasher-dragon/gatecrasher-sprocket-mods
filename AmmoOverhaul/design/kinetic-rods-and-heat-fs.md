# Design: APDS, APFSDS and HEAT-FS

Status: proposal (2026-12-15). Nothing is built yet. Revised to fit 3BM60.

## 1. New ammunition types

| Type | Stabilised by | What the player sets | Penetration model |
|---|---|---|---|
| APDS | spin | penetrator diameter (calibres), length (calibres), material | long-rod model × APDS factor |
| APFSDS | fins | penetrator diameter (calibres), length (calibres), material | long-rod model |
| HEAT-FS | fins | filler ratio (90-110%, as other filler rounds) | jet = calibre × 3.9 × cube root of filler ratio |

All three are added as shell slot entries alongside the existing types, in the same way as APHE and HE. They appear in the penetration simulator's threat list and in the AI ammunition API.

### Slider ranges

| | APDS | APFSDS |
|---|---|---|
| Diameter (calibres) | 0.30 - 0.70 | 0.12 - 0.40 |
| Length (calibres) | 1.0 - 5.0 | 2.5 - 7.0 |
| Length ÷ diameter, after both sliders | clamped 2 - 12 | clamped 8 - 35 |

The length ranges overlap (user, 2026-12-15: that is fine). The two types stay different through the APDS factor (section 5a), the ricochet angles (section 7a), and the sabot and drag.

## 2. Penetrator materials

| Material | Density (g/cm³) | a | S (GPa) | Brittleness | Bending | Example rounds |
|---|---|---|---|---|---|---|
| Steel | 7.85 | 1.104 | 12 | 0 | 0.8 | cheapest, worst |
| Steel, carbide slug | 9.0 | 1.0 | 10.3 | +0.30 | 0.8 | early Soviet darts (3BM9-3BM22) |
| Tungsten carbide | 15.0 | 0.90 | 20 | +0.10 | 0 | L28 APDS |
| Tungsten alloy | 17.6 | 0.994 | 25.0 | 0 | 0 | 3BM42, 3BM60, DM33, L52 |
| Depleted uranium | 18.6 | 0.825 | 17.66 | 0 | 0 | M829 series |

- **Where the numbers come from:** a and S for tungsten alloy and DU are the published Lanz-Odermatt coefficients, against a target of Brinell 260. For those two materials, S = (c0 + c1·BHN)·BHN, with c0/c1 = 134.5/-0.148 for tungsten and 90.0/-0.0849 for DU. These still need checking against the original paper.
- The steel and carbide rows are fitted values, not published ones.
- Brittleness and bending feed the slope rule (section 5).
- All of these are config entries.

## 3. Mass and muzzle velocity

- Rod mass = density × π/4 × d² × L.
- **Flight mass:** APFSDS adds fins, ballistic cap and tail, 0.9 kg × (calibre ÷ 125 mm)³. This fits 3BM60: a 4.21 kg rod and a 5.1 kg projectile. APDS adds its sheath instead.
- **Launch mass:** adds a sabot of kS × calibre² × L, with kS ≈ 450 kg/m³, which fits M829A1's 4.4 kg sabot.
- **Muzzle velocity:** the mod's existing rule, v = gun velocity × (launch mass ÷ AP mass)^-x, with x = 0.5 as a config entry. A thinner, lighter dart leaves the barrel faster.
- **Drag:** deceleration = k × v² × d ÷ m. It is proportional to diameter, not frontal area, because fins and nose dominate. k = 7.15e-3 is fitted to spread the 2 km error evenly across DM23, 3BM42 and 3BM60, at most ±4% each (user, 2026-12-15: no per-shell fin drag). With 3BM60 this gives 1660 → 1561 m/s at 2 km.

## 4. Penetration at 0°: Lanz-Odermatt

    P0 = a × L × coth(0.283 + 0.0656 × L/D) × sqrt(ρp / 7.85) × exp(-S / (ρp × v²))

where:

- L is the rod length and ρp is the rod density.
- v is the impact speed at the range slider's distance, so penetration falls with distance through the velocity term.
- In the `coth` term, longer rods gain penetration but with diminishing returns.
- In the `exp` term, low-density rods lose much more as they slow down.

## 5. Sloped armour: a slope exponent for each round

The existing rule applies: the thickest plate defeated at angle θ is P0 × cos(θ)^e. Each rod works out its own e:

    s = clamp((10 - L/D) / 6, 0, 1)
    F = (ρp / 7.85) × (d / calibre)²          "bore fill by weight"
    e = 0.79 + 0.40 × s + brittleness + bending × ln(0.12 / F)

- **Long rods:** a strong rod (tungsten or DU) at L/D 10 or more gets e = 0.79. That is the published long-rod angle term: along its path it gets through more armour at 60° than straight on. DM23 (L/D 13.6), 3BM42 (L/D 18) and 3BM60 (L/D 29) all show exactly this.
- **Short rods:** they lose up to 0.40 more.
- **Bending:** only steel-bodied darts bend at obliquity. For them a thin rod (low F) is worse at angle than a fat one, which is the 3BM15 against 3BM22 difference. Tungsten and DU rods have bending 0.
- **Brittleness:** a flat penalty for tungsten carbide, and for the carbide slug in steel-bodied darts.
- **Scaling:** F is relative to the calibre, so a scaled-down copy of a round behaves the same in a smaller gun.
- **Weight and length:** the weight-per-length effect is in the composite multiplier (section 6), not in the slope rule.

## 5a. APDS correction

The long-rod equation underrates short, spin-stabilised cores by about 1.4×. It was fitted for long rods, and an APDS core also gets help from its sheath. APDS therefore gets one type term, a config entry:

- **APDS penetration factor = 1.40.** It multiplies P0.

The slope rule needs no APDS term: short cores already get the full 0.40 short-rod penalty.

Fit, with an L28-style 105 mm core (tungsten carbide, 40 × 160 mm, 2.98 kg):

| Range | Model | Reference |
|---|---|---|
| Muzzle, 1478 m/s | 300 | War Thunder 350 |
| 2 km, 1294 m/s | 248 | real figure 245 |
| 60° at 914 m | 113 | real figure 120 |

With the same core in tungsten alloy (L52-style, 1427 m/s):

| Range | Model | Reference |
|---|---|---|
| 0° at 1830 m | 274 | |
| 60° at 1830 m | 120 | real 120 |

So the L52 keeps more at angle than the L28, the historical trade-off. One part is not reproduced: the model's L52 also comes out higher at 0°, where in reality the carbide L28 was better on flat steel.

## 6. Armour materials and composites

### How the game does it now

Armour materials are tech entries in `StreamingAssets/Technology`. Each one has `rhaFactor`, `density`, `costMultiplier` and `spallFactor`.

| Tech | rhaFactor | Density (kg/m³) |
|---|---|---|
| Rolled homogeneous armour (`rha`) | 1.0 | 7850 |
| Structural steel (`sheetMetal`) | 0.4 | 7850 |
| Sand (`sand`) | 0.2 | |

- A plate structure picks one material (`armourTechID`, `SetArmourMaterial(name)`).
- The damage model carries its `RhaFactor` and `Density`.
- Composites plug in the same way: a new tech entry, picked per plate structure from the same material choice as structural steel.
- The DLL registers the entries at load, the same way it registers the mod parts. No game files are edited.

Fix needed first: `ArmourMaterials.Of` returns steel 1.0 for every plate today. Structural-steel plates in the penetration simulator and heat map are therefore over-rated by 2.5×. It must read `armourTechID`.

### The material model

Density is not a mod property. The game already models it: each armour tech has a `density`, which sets plate weight, and every plate structure carries it as `armourDensity` (the damage model gets it as `Density`). The mod reads that value. A composite's density is simply its tech entry's `density`, so weight and protection come from the same number.

On top of that, each material sets, per mm of plate:

| Property | Meaning |
|---|---|
| KE factor | mm of RHA per mm of material against kinetic rounds, for a reference dart (λ = 10 kg/m, a DM23-class dart) |
| HEAT factor | mm of RHA per mm of material against jets |
| Light-dart sensitivity, k | how much more it does to lighter darts |

Kinetic multiplier for a round with weight per length λ (kg/m):

    k = 0.5 × (1 - armourDensity / 7850)              the plate's own density, from the game
    KE multiplier = KE factor × clamp((10 / λ)^k, 0.7, 2.5)

- **k from density:** k comes from the material's density by default, so the lighter the composite, the more it punishes light darts. Steel and RHA get k = 0 and rate the same against every round. Each material can override k in the config.
- **λ (rod weight ÷ rod length):** for full-calibre AP, APCR and APDS, it is the penetrator's mass ÷ its length. Heavy, short penetrators shrug composites off; light, long darts suffer.
- **The game's own value:** the tech entry's `rhaFactor` (used by vanilla code) is set to the KE factor at the reference dart.
- **HEAT:** HEAT and HEAT-FS use the HEAT factor with no λ term.

### Proposed starting materials (to tune in testing)

| Material | Tech entry density (kg/m³) | KE factor | HEAT factor | k (from density) | Available from |
|---|---|---|---|---|---|
| Textolite (glass-reinforced plastic) | 1850 | 0.30 | 0.50 | 0.38 | 1960 |
| Ceramic (alumina) | 3900 | 0.90 | 1.20 | 0.25 | 1965 |
| RHA (game) | 7850 | 1.0 | 1.0 | 0 | game |
| Structural steel (game) | 7850 | 0.4 | 0.4 | 0 | game |

Textolite per kilogram: 0.30 × 7850 ÷ 1850 ≈ 1.3× as good as RHA against kinetic rounds, and ≈ 2.1× against HEAT. That is the historical reason it went into the T-64's front plate.

### Effect on real rounds (KE multiplier ÷ the material's KE factor)

| Round | λ (kg/m) | Textolite | Ceramic | Steel |
|---|---|---|---|---|
| 30 mm dart | 0.5 | ×2.50 | ×2.12 | ×1 |
| 3BM60 | 6.7 | ×1.17 | ×1.11 | ×1 |
| M829A1 | 7.1 | ×1.14 | ×1.09 | ×1 |
| 3BM42 | 8.7 | ×1.06 | ×1.04 | ×1 |
| 3BM15 | 9.2 | ×1.03 | ×1.02 | ×1 |
| DM23 | 10.0 | ×1.00 | ×1.00 | ×1 |
| 3BM22 | 13.7 | ×0.89 | ×0.92 | ×1 |
| L28 APDS core | 18.6 | ×0.79 | ×0.86 | ×1 |

- **Example:** 100 mm of textolite rates 35 mm against 3BM60, 30 mm against DM23 and 27 mm against 3BM22.
- **Layered plates:** the heat map and penetration simulator rate each layer with its own material against the threat, so a steel-textolite-steel sandwich built from three plate structures adds up correctly.

### Future ERA

ERA reuses λ with a larger k (heavy ERA against long rods) and its own HEAT factor. Its bricks are a material too.
## 7. HEAT-FS

- Penetration = 3.9 × calibre × cube root of the filler ratio. This is linear in calibre, where the current spun-HEAT curve is about 1.9 calibres at 125 mm.
- Reference points (the quoted figures are unverified):

  | Round | Model | Usually quoted |
  |---|---|---|
  | 125 mm | ≈ 490 mm | 3BK18M ≈ 500-550 |
  | 105 mm | ≈ 410 mm | M456 ≈ 400 |
  | 100 mm | ≈ 390 mm | |

- Filler, jet falloff, ricochet and the jet fragments are the same as HEAT. HEAT-FS keeps its penetration at any range.
- Velocity uses the HEAT mass exponent.
- Spun HEAT stays as it is: the weaker, older type.

## 7a. Ricochet angles

Where real data is unknown, War Thunder's tables are the reference (user rule). Each row gives the angle from the plate normal at which ricochet chance is 0%, 50% and 100%. All are config entries.

| Type | 0% | 50% | 100% | Source |
|---|---|---|---|---|
| APFSDS | 76° → 82° | 77° → 84° | 80° → 86° | War Thunder wiki, 152 mm APFSDS (M-69), for L/D ≤ 12. Scales with L/D (below) |
| HEAT-FS | 65° | 72° | 77° | War Thunder wiki, 152 mm HEAT-FS (M-69) |
| APDS | 75° | 78° | 80° | not confirmed: the War Thunder wiki refused automated reads; check against an in-game APDS ammo card |
| HEAT (existing) | 62° | - | 73° | already in the mod |

### APFSDS ricochet by rod length

A longer rod carries more momentum along its axis, so the sideways load at a glancing hit turns it less and it digs in instead of skipping. Tate's ricochet criterion has the same trend. The thresholds slide with L/D:

    s = clamp((L/D - 12) / (30 - 12), 0, 1)
    0%   = 76 + 6 × s    (76° → 82°)
    50%  = 77 + 7 × s    (77° → 84°)
    100% = 80 + 6 × s    (80° → 86°)

| Rod | L/D | Ricochet starts | 50% | Always |
|---|---|---|---|---|
| 3BM22 | 8 | 76° | 77° | 80° |
| DM23 | 13.6 | 76.5° | 77.6° | 80.5° |
| 3BM15 | 12 | 76° | 77° | 80° |
| 3BM42 | 18 | 78.0° | 79.4° | 82.0° |
| 3BM60 | 28.7 | 81.6° | 83.6° | 85.6° |
| M829A1 | 31 | 82° | 84° | 86° |

A modern long rod (L/D 30 or more) has no ricochet chance up to 82° (user, 2026-12-15). The endpoints and shifts are config entries. APDS keeps fixed angles.

## 8. Check against real rounds (model run)

Impact speeds at 2 km come from the drag rule. Targets are commonly quoted figures, and the sources disagree. The 60° columns give plate thickness measured normal to the plate.

| Round | Rod (material, d × L) | Model 0° | Target 0° | Model 60° | Target 60° | Composite multiplier |
|---|---|---|---|---|---|---|
| 3BM60, point blank | tungsten, 22 × 632 (real 22 × 620-640) | 577 | 580 | 334 | 335 | 1.15 |
| 3BM60, 2 km | same | 539 | 533 | 312 | 308 | 1.15 |
| 3BM42, point blank | tungsten, 25 × 451 (fitted) | 457 | 457 | 264 | 264 | 1.05 |
| 3BM42, 2 km | same | 422 | 406 | 244 | 235 | 1.05 |
| DM23 (105 mm), point blank | tungsten, 26.9 × 367 (fitted) | 337 | 338 | 195 | 195 | 1.00 |
| DM23, 2 km | same | 295 | 307 | 171 | 177 | 1.00 |
| 3BM15 | steel+carbide, 36 × 435 | 386 | ~400 | 159 | ~150 | 1.03 |
| 3BM22 | steel+carbide, 44 × 350 | 363 | ~380 | 171 | ~170 | 0.90 |
| M829A1 | DU, 22 × 684 | 567 | ~540-600 | 328 | n/a | 1.13 |

- **3BM60:** this is the user's reference round (125 mm, 5.1 kg, 580/335 point blank, 533/308 at 2 km). The real dart is 22 mm across and 620-640 mm long. The equation lands inside that range at 632 mm, at an assumed 1660 m/s, with no constant tuned for it.
- **3BM15 against 3BM22:** 3BM15 is thinner, lighter and faster, and gets about 6% more on flat steel. 3BM22 gets about 11% more at 60°, and composite is about 15% less effective against it.
- **3BM42:** the user's figures (4.8 kg, 1700 m/s, 457/264 point blank, 406/235 at 2 km) replace the Wikipedia ones. Taking off the 0.9 kg of fins and cap leaves a 3.9 kg tungsten rod, and the equation then needs 25 × 451 mm (L/D 18) for 457. At 2 km it is 4% high (422 against 406).
- **DM23:** the user's figures are 105 mm, 4.2 kg, 1455 m/s, 338/195 point blank and 307/177 at 2 km. Taking off 0.53 kg of fins leaves a 3.67 kg tungsten rod, which fits at 26.9 × 367 mm (L/D 13.6). Point blank matches. At 2 km it is 4% low: the drag rule slows it to 1328 m/s, where the figures imply 1361.
- **Drag spread:** the figures imply speed losses over 2 km of 94 m/s (DM23), 114 (3BM60) and 174 (3BM42). No single rule based on size and mass fits all three. The differences come from fin and nose design, which the model does not represent. With k = 7.15e-3, the error at 2 km is -3.9% for DM23, +1.1% for 3BM60 and +4.0% for 3BM42.
- **Constants:** none was tuned specifically for 3BM60, for DM23, or for 3BM42 at 0°.
- **Modern rods:** M829A1 and 3BM60 come out most sensitive to composite. That matches why heavy ERA was aimed at long, thin rods.

## 9. Penetration simulator and UI

- The threat list gains APDS, APFSDS and HEAT-FS.
- Kinetic rods get these controls:
  - diameter and length sliders, in calibres
  - a material dropdown
  - read-outs for rod mass, L/D, muzzle velocity and slope exponent
- **Own shells** also copies the tank's dart settings.
- **Cannon editor:** the same sliders and dropdown appear on APDS and APFSDS slots. They are saved per shell in the cannon data with the existing Save shell data button, the same way as the filler ratio.
- **Plate heat map:** each layer is rated with the round's own slope exponent and its material's composite multiplier. Composite blocks therefore show up as tougher against thin darts than against heavy ones.

## Open points

- The APDS ricochet angles are unconfirmed.
- APDS core dimensions are estimates.
- 3BM60's muzzle velocity (1660 m/s) is assumed.
- Velocity and drag can only be confirmed in game, because the cannon's propellant sets the base velocity.
- **Constants to check against the original paper:** b0 = 0.283 and b1 = 0.0656, and the DU and tungsten coefficients.

## Muzzle velocity check (2026-12-21)

A playtester matching real rounds came up about 600 m/s and 350 mm short. Findings:

- **The game's interior ballistics** (`ShellProperties.CalculateFireInfo`, read from the disassembly) are Powley's
  equation in imperial units: charge = case volume at 1 kg/L, shot = a 3-calibre cylinder at 7000 kg/m³, travel = bore
  minus case length, expansion ratio capped at 50, pressure in psi
  (`v² ∝ (P + 17902)/1.516 / (0.53/(C/W) + 0.26) / ((R + 1.071 − 0.009736 R²)(9.3 − C/W) × 0.024075) × (R − 1)`).
- **The mod's rod velocity** is that velocity × (launch mass ÷ the game's AP shot mass)^−0.5. Same-charge real pairs
  (Rh120 DM13 against DM12) fit the 0.5 exponent within about 5%.
- **Lanz-Odermatt is not the cause.** At real velocities it gives real figures: a 3BM42-like tungsten 22 × 570 mm rod
  539 mm at 1700 m/s, an M829A1-like DU 24 × 780 mm rod 686 mm at 1575 m/s. 600 m/s less (1100 m/s) costs 270-300 mm.
- **The cause is the pressure ceiling.** The game's newest cannon tech (Latewar, 1944) runs 45,000 psi (310 MPa).
  Modern smoothbores run about 75,000-100,000 psi. A 125 mm L/48 with 550 mm of propellant and a 7.1 kg launch mass gets
  1480 m/s at 45,000 psi and 1800 m/s at 75,000 psi.

### Post-war eras (built 2026-12-21, ColdWarEras.cs)

Three playable eras replace the game's unplayable Coldwar end cap. Each era's cannon tech starts on the era's first day.

| Era | Start | Cannon pressure | Medium / heavy (t) |
|---|---|---|---|
| Postwar | 1945-09-03 | 55,000 psi | 20 / 40 |
| Cold War | 1960-01-01 | 65,000 psi | 25 / 45 |
| Late Cold War | 1975-01-01 | 80,000 psi | 35 / 55 |

Check with the game's formula and the mod's mass rule (propellant length as the real case; launch masses published):

| Gun and round | Tier | Model | Real |
|---|---|---|---|
| 20-pounder APDS | Postwar | 1501 | 1465 |
| L7 + L28 APDS | Postwar | 1483 | 1478 |
| 2A46 + 3BM15 | Cold War | 1901 | 1785 |
| Rh120 L/44 + DM33 | Late Cold War | 1730 | 1650 |
| M256 + M829A1 | Late Cold War | 1558 | 1575 |
| 2A46M + 3BM42 | Late Cold War | 1853 | 1700 |
| Rh120 L/55 + DM53 | Late Cold War | 1675 | 1750 |

All within about 9%; the 125 mm rows depend most on the propellant length guessed for the Soviet charge.
