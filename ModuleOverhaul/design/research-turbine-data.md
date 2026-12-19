# Ground-vehicle gas turbines: size and mass versus power

Research for the Module Overhaul turbine engine scale. The target range is 150 to 2,500 hp. Compiled December 2026 from web sources, which are listed at the end. Figures are rated (maximum) shaft power unless marked otherwise. kW figures use 1 hp = 0.7457 kW, and 1 PS = 0.7355 kW for Soviet and German ratings.

## 1. Data table

"Veh" means the engine was designed for ground vehicles: heavy casings, a built-in reduction gearbox, an accessory drive and usually provision for an air cleaner. "Aero" means a helicopter or aircraft engine, or a derivative of one. These are much lighter per hp and are listed for comparison only.

| # | Engine (maker) | Vehicle(s) | Year | Power hp (kW) | Dry mass kg | L x W x H m | Recup. | Shafts / layout | SFC | Class | Notes and sources |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | Chrysler A-831 | Chrysler Turbine Car | 1963 | 130 (97) at 85 F | 186 (410 lb), excludes transmission, includes reduction gear | 0.686 x 0.889 x 0.686 without accessories. Accessory drives add 0.08 to 0.23 m to length | Yes. Twin rotary ceramic/metal regenerator discs, 90% effective | Gas generator plus free power turbine. 45,700 rpm geared to 4,680 rpm. Longitudinal, front | n/a | Veh | Just under the target range. [MS64], [WP-CTC], [FO] |
| 2 | GM GT-304 Whirlfire | Firebird II, Turbo-Titan I truck | 1956 | 200 (149) | 386 (850 lb) | n/a | Yes (first GM regenerative) | Free PT | 0.77 lb/hp-h (349 g/hp-h) | Veh | [WP-WF] |
| 3 | GM GT-305 | Firebird III, Turbo-Titan II | 1958 | 225 (168) | 270-290 (600-650 lb), 283 used | 0.940 x 0.706 x 0.660 | Yes | Free PT | 0.55 lb/hp-h (249 g/hp-h) | Veh | [WP-WF] |
| 4 | GM GT-309 (with Allison) | Turbo-Titan III truck, Turbo-Cruiser II/III, RTX buses | 1964 | 280 (209) at 3,600 rpm output | 431 (950 lb) | 0.914 x 0.762 x 0.902 | Yes. Single rotating drum regenerator, over 90% | Free PT with power transfer | 0.45 lb/hp-h (204 g/hp-h) | Veh | [WP-WF], [FO] |
| 5 | GM GT-300 / GT-302 Whirlfire | Turbo-Cruiser I bus, Firebird I | 1953-54 | 370 (276). The infobox says 325 | 352 (775 lb) | n/a | No | Free PT | 1.63 lb/hp-h (739 g/hp-h) | Veh | Shows the fuel penalty of a low-pressure-ratio cycle without a regenerator. [WP-WF] |
| 6 | Boeing 502 (T50) family | Strv 103A (as a 300 hp booster beside a K60 diesel). Boats, gensets | 1950s-60s | 175-330. 502-10/T50-BO-10: 330 (246). Strv 103A: about 300 | 98 (215 lb) for T50-BO-10 | 0.945 long x 0.572 dia | No | Free PT, centrifugal compressor | 0.87 lb/hp-h (395 g/hp-h) | Aero/light industrial | Vehicle installation mass (air cleaner, gearbox) not found. [WP-T50], [FO] |
| 7 | Caterpillar (ex-Boeing) GT553 | Strv 103B/C (booster beside a diesel) | ~1968-71 | 490 (365) max. 400 hk continuous per a Swedish museum sheet | ~412 (museum sheet, not seen directly. Server was down) | n/a | No | Single centrifugal stage, free PT | n/a | Veh (militarised) | Mass is low-confidence. [S103], [RM553] (via search summary) |
| 8 | Ford 705 | Ford "Big Red" truck | 1964 | 600 (447) at 3,080 rpm. 560 net after accessories | 669 (1,475 lb) | 1.245 x 1.118 x 0.965 | Yes. Regenerative, intercooled, with reheat | Two compression stages with intercooler, reheat, free PT | n/a (target 0.35-0.4 lb/hp-h) | Veh | [FO] |
| 9 | Ford 707 | Ford W-1000 truck | 1966-71 | 375 (280) | n/a. Ford claimed "a ton lighter" than an equivalent diesel | n/a | Yes. Two driven rotary heat exchangers | Free PT, variable nozzle | Min. 0.40 lb/hp-h (181 g/hp-h), road test | Veh | Not used in the fits. [CM-search] |
| 10 | Garrett/ITI GT 601 | Mack, Kenworth and other test trucks | 1979-82 | 638 (475) at 15 C. 550 (410) at 29 C | 998 (2,200 lb) | n/a | Yes. Stainless recuperator, 650 C in, 315 C out | Free PT, variable PT nozzle | n/a | Veh | Trade-press figure from Wembley 1982. [CM82] via search |
| 11 | Leyland 2S/350/R | Leyland turbine trucks, APT-E train | 1968-73 | 350 continuous, up to 400 (BS AU141) | Reported "under 1,000 lb" (<454), unverified | n/a | Yes. Rotary ceramic disc(s): Mk I two, Mk II one | Free PT, geared 10:1, variable nozzles | n/a. Expected 10-25% worse than a diesel | Veh | Not used in the fits. [WP-LEY], [CM68] |
| 12 | Rover 2S/150(R) | Rover-BRM Le Mans car, Rover P6 turbine car | 1963-65 | 150 (112) | n/a | n/a | 1963 car without. 1965 with rotary ceramic regenerators | Two-shaft free PT, single centrifugal compressor | Le Mans: 6.97 mpg without, 13.5 mpg with regenerator | Veh/racing | No mass found. [WP-RBRM], [GTW] |
| 13 | Avco Lycoming / Textron / Honeywell AGT1500 | M1 Abrams family | 1979 | 1,500 (1,119) at 3,000 rpm output | 1,134 (2,500 lb). Honeywell: "under 2,500 lb". Includes recuperator, reduction gearbox, accessory gearbox. The complete TME powerpack is 3,538 kg | Honeywell: 1.689 x 1.016 x 0.808 (66.5 x 40 x 31.8 in), <1.35 m3. 1997 archive: 1.685 x 0.990 x 0.846. Wikipedia: 63 x 40 x 28 in | Yes. Static cylindrical plate recuperator (Solar, IN625) around the output shaft and gearbox | Two-spool gas generator (HP pressure ratio 14-14.5) plus free PT. PT at 22,500 rpm reduced to 3,000. Longitudinal in M1. A transverse version (TME) was proposed | 0.495 lb/hp-h (224 g/hp-h) full power. 0.45 (204) with DECU | Veh | 1991 uprate study: 1,675 hp in the same envelope. [ARCH97], [HON], [HON-blog], [WP-AGT] |
| 14 | Honeywell/GE LV100-5 | Crusader SPH, M1 upgrade (cancelled) | 2000-03 | ~1,500 (1,119) | 1,043 (2,300 lb) | L 1.295 (51 in). W and H not published | Yes. Honeywell recuperator | Free PT, from the GE LV100 core | n/a (fuel saving claimed, no figure found) | Veh | Programme figures, 43% fewer parts than AGT1500. [GE00] |
| 15 | Klimov GTD-1000T | T-80, T-80B | 1976 | 1,000 PS (735) | 1,050 (family figure) | 1.494 x 1.042 x 0.880 (family envelope) | No | Twin-spool gas generator plus free PT. Built-in reduction gearbox and inertial dust separation. Longitudinal in T-80 | 240 g/hp-h | Veh | [KLIM] Klimov catalogue: one envelope and mass for the whole family |
| 16 | Klimov GTD-1000TF | T-80B/BV | 1980 | 1,100 PS (809) | 1,050 | as above | No | as above | 235 g/hp-h | Veh | [KLIM] |
| 17 | Klimov GTD-1250 | T-80U, BREM-80U, Black Eagle prototypes | 1986 | 1,250 PS (919). GTD-1250G: 1,400 PS short-duration | 1,050 | 1.494 x 1.042 x 0.880. One secondary source gives H 0.888 | No | as above, optional hydrostatic steering drive | 225 g/hp-h | Veh | Klimov says the 1,500 PS-plus prototypes (GTD-1500) have the same mass and envelope. [KLIM], [W1RU] |
| 18 | Isotov/Klimov GTD-3T | Object 167T (T-64 precursor), Object 432 trials as GTD-3TL at 800 PS | 1963-65 | 700 PS (515) | 220 (one source) | n/a | No | Helicopter-derived free PT | n/a | Aero-derived | Mass probably excludes the vehicle gearbox and air cleaner. [RT] |
| 19 | Klimov GTD-350 | Mi-2 helicopter, reference only | 1960s | 400 (300) take-off | 135 | 1.350 x 0.522 x 0.680 | No | Free PT, axial-centrifugal | 0.49 kg/kWh (360 g/hp-h) | Aero | Reference for "light" construction. [WP-350] |
| 20 | BMW GT 101 | Panther trial installation (not completed) | 1944-45 | ~1,150 PS (846) net. The compressor absorbs ~2,600 | 450, excludes transmission | Longer than a Tiger bay allowed. Smaller diameter than the HL230 | No | Single shaft (BMW 003 core plus third turbine stage), longitudinal | ~2x Maybach consumption | Aero-derived | GT 102 had a separate free PT, mounted transverse. GT 103 added a recuperator. No figures. [WP-GT101] |
| 21 | Turbomeca Turmo IIIC7 / IIIF | IIIF (1,150 hp) in SNCF ETG/RTG turbotrains and Amtrak Turboliners. Turmo XII (1,600 hp) in T 2000 and TGV 001 | 1960s-70s | IIIC7: 1,632 (1,217) | 325 (IIIC7) | 1.82 long x 0.716 dia | No | Free turbine | n/a | Aero | Rail used the aero engine plus a separate gearbox. [WP-TURMO], [WP-TT] |
| 22 | Parsons PU2979 / PU2983 | FV200-series (Conqueror) test rig | 1954 | 655, then 910 | n/a | n/a | n/a | n/a | "High" | Veh | No mass. Only the power is recorded. [SP] |

Not found with usable figures: Allison GT-404/GT-505 (300-390 hp, regenerative, 2-shaft, used in Greyhound buses and trucks; the figures are in paywalled SAE papers 720695 and 790129); Solar Saturn (1,100 hp truck trials); KHD or MTU Leopard 2 turbine (no evidence found that a KHD turbine was trialled); Japanese or Kawasaki tank turbines (none found).

### Conflicts and uncertainties

- **AGT1500 height:** 31.8 in (Honeywell, current), 33.3 in (1997 archive) or 28 in (Wikipedia). Width is 39 or 40 in. Honeywell's 66.5 x 40 x 31.8 in box is 48.9 ft3, which matches its "less than 49 ft3" claim, so those figures are used in the fits.
- **GTD-1250 height:** 880 mm (Klimov catalogue, primary) or 888 mm (www1.ru). 880 is used.
- **GT-300 power:** 325 or 370 hp, from the same Wikipedia article.
- **GT553:** the museum sheet gives 400 hk continuous and about 412 kg. Other sources give 490 hp maximum. The fit uses 490 hp and 412 kg.
- **GT 601:** the rating depends strongly on ambient temperature: 638 hp ISO and 550 hp at 29 C. The fit uses 638 hp.
- **What "dry mass" includes:** this varies. Every Veh engine above includes its output reduction gearbox. AGT1500 and GTD-1000/1250 also include the accessory gearbox. Neither includes the air filter, cooling or transmission. The aero masses usually exclude the vehicle output gearbox and air filtration, so they understate an installed vehicle engine.

## 2. Fits

All fits are ordinary least squares on ln(y) = ln(a) + b ln(P), with P in hp. R2 is computed in log space. "se" is the typical multiplicative scatter (one standard error of the residual).

### 2.1 Mass

| Data set | n | Formula (kg, P in hp) | R2 | Scatter |
|---|---|---|---|---|
| Recuperated, vehicle (1-4, 8, 10, 13, 14) | 8 | M = 8.32 P^0.685 | 0.90 | x/÷1.25 |
| Unrecuperated, vehicle (5, 7, 15, 16, 17) | 5 | M = 0.82 P^1.02 | 0.97 | x/÷1.12 |
| All vehicle-built, shared exponent with a recuperator factor | 13 | M = 5.22 P^0.739 x (1.15 if recuperated) | 0.90 | x/÷1.24 |
| Aero / aero-derived, unrecuperated (6, 18, 19, 20, 21) | 5 | M = 0.80 P^0.85 | 0.86 | x/÷1.31 |

Residuals for the shared-exponent fit (actual / predicted): A-831 0.85, GT-304 1.29, GT-305 0.87, GT-309 1.12, Ford 705 0.99, GT 601 1.41, AGT1500 0.85, LV100 0.79, GT-302 0.85, GT553 0.81, GTD-1000T 1.22, GTD-1000TF 1.14, GTD-1250 1.04.

What the fits show:
- The recuperated and unrecuperated vehicle engines overlap. The recuperator penalty in the data is only about 15%, and that is within the scatter. Era and construction matter more. The heavy, ruggedised Soviet tank units (no recuperator, 1,050 kg) weigh the same as the recuperated AGT1500.
- The separate unrecuperated fit has b ≈ 1. Its points are clustered (three GTD variants share one mass), so it crosses the recuperated curve near 1,050 hp. Extrapolating the two separate fits to 2,500 hp would make the unrecuperated engine heavier than the recuperated one, which is not physical. That is why the shared-exponent model is recommended.
- Uprating within one envelope is common. GTD-1000T to GTD-1500 went from 1,000 to 1,500 PS at the same 1,050 kg and envelope. An AGT1500 study reached 1,675 hp in the same envelope. Mass per hp therefore falls with development as well as with size.
- Aero-derived engines are 2 to 4 times lighter per hp but would need a gearbox and air cleaner added for vehicle use.
- Fuel: unrecuperated high-pressure-ratio tank turbines (GTD-1250 at 225 g/hp-h) match the recuperated AGT1500 at full power (224 g/hp-h). The recuperator's gain is at part load and idle, which these sources do not tabulate. Low-pressure-ratio engines without a regenerator are 2 to 3 times worse: GT-302 739 versus GT-305 249 g/hp-h.

### 2.2 Dimensions (vehicle-built engines with published L, W and H: 1, 3, 4, 8, 13, 17. LV100 adds a length)

| Quantity | n | Formula (m or m3) | R2 | Scatter |
|---|---|---|---|---|
| Length | 7 | L = 0.172 P^0.300 | 0.91 | x/÷1.11 |
| Width | 6 | W = 0.414 P^0.128 | 0.47 | x/÷1.16 |
| Height | 6 | H = 0.469 P^0.089 | 0.32 | x/÷1.15 |
| Box volume L x W x H | 6 | V = 0.0265 P^0.559 | 0.89 | x/÷1.25 |
| Box volume, recuperated only | 5 | V = 0.0246 P^0.573 | 0.86 | x/÷1.29 |
| Box volume, aero (6, 19, 21; cylinder taken as a square box) | 3 | V = 0.0105 P^0.61 | 0.92 | x/÷1.26 |
| Length, aero | 3 | L = 0.154 P^0.34 | 0.80 | x/÷1.23 |

What the fits show:
- Length carries most of the growth with power. Cross-section grows slowly: width and height stay at 0.7 to 1.1 m from 130 to 1,500 hp. The weak R2 values for W and H mean they are almost constant, not that the data is bad.
- Width and height trade against each other with layout. The Chrysler engine is wide and flat because of its side-mounted regenerator discs. GT-309 is tall because of its drum regenerator. AGT1500 is low (0.81 m) because the recuperator is wrapped around the axis.
- Box density (mass / box volume) is 450 to 820 kg/m3: A-831 445, Ford 705 498, GT-309 686, GTD-1250 766, AGT1500 818. Newer and larger engines are denser.
- Recuperated and unrecuperated vehicle engines have the same envelope at the same power: GTD-1250 at 1.37 m3 versus AGT1500 at 1.39 m3. There is not enough data for a separate unrecuperated volume fit.

## 3. Recommendations for 150-2,500 hp

These are vehicle-type engines with the output reduction gearbox and accessory drive included, and no air filter, cooling or transmission. Anything above 1,650 hp is an extrapolation: no ground vehicle turbine with published mass exceeds 1,500-1,675 hp.

**Mass**

- Unrecuperated: **M_kg = 5.2 x P_hp^0.74**
- Recuperated: **M_kg = 6.0 x P_hp^0.74** (x1.15, the data's value). If the game should show a stronger trade-off between weight and part-load fuel use, x1.25 to x1.3 is defensible: compare GT-302 with GT-305/309 at similar power. It is still inside the data scatter.
- Optional "aero-derived / lightweight" option: **M_kg = 0.8 x P_hp^0.85**, typically 1/3 of the vehicle figure, with poorer durability and fuel use.

**Envelope (m, engine axis along L)**

- **L = 0.172 x P^0.30**
- **W = 0.414 x P^0.128**
- **H = 0.469 x P^0.089**
- Their product is about 0.0334 P^0.517, which is within 10-25% of the box-volume fit **V = 0.0265 x P^0.56 m3**. Use the per-axis formulas for shape. Swap W and H freely for a recuperated layout (flat-wide or tall-narrow); the data shows both.

**Worked values**

| P (hp) | Mass unrecup. kg | Mass recup. kg (x1.15) | L m | W m | H m | Box V m3 (fit) |
|---|---|---|---|---|---|---|
| 150 | 212 | 243 | 0.77 | 0.79 | 0.73 | 0.44 |
| 300 | 353 | 405 | 0.95 | 0.86 | 0.78 | 0.65 |
| 600 | 590 | 676 | 1.17 | 0.94 | 0.83 | 0.95 |
| 1,000 | 860 | 985 | 1.37 | 1.00 | 0.87 | 1.27 |
| 1,500 | 1,160 | 1,330 | 1.54 | 1.06 | 0.90 | 1.59 |
| 2,500 | 1,690 | 1,940 | 1.80 | 1.13 | 0.94 | 2.12 |

Checks against real engines: at 1,500 hp the recuperated formula gives 1,330 kg, against AGT1500 1,134 kg and LV100 1,043 kg. The modern recuperated engines sit at about 0.8x the curve. At 1,250 hp the unrecuperated formula gives 1,020 kg against GTD-1250 1,050 kg, and the envelope 1.47 x 1.04 x 0.88 m against 1.494 x 1.042 x 0.880 m.

**Fuel consumption (full power, for reference)**

| Type | SFC |
|---|---|
| Modern recuperated (AGT1500, GT-309) | ~205-225 g/hp-h |
| Modern high-pressure-ratio unrecuperated (GTD-1250) | ~225-240 g/hp-h |
| Low-pressure-ratio unrecuperated, 1950s or aero-derived small | 350-740 g/hp-h |

The part-load penalty of unrecuperated engines is large but is not quantified in these sources.

## 4. Sources

- [MS64] Motor Sport, Feb 1964, "The Chrysler Gas-Turbine Car": https://www.motorsportmagazine.com/archive/page/february-1964/30
- [WP-CTC] Wikipedia, Chrysler Turbine Car (cites Lehto 2010, Norbye 1975): https://en.wikipedia.org/wiki/Chrysler_Turbine_Car
- [FO] Fleet Owner archive, "Turbine trucks? 50 years ago, we got behind the wheel" (Ford 705, GT-309, A-831, Boeing 502/551, Williams): https://www.fleetowner.com/fleet-management/article/21693718/turbine-trucks-50-years-ago-we-got-behind-the-wheel
- [WP-WF] Wikipedia, GM Whirlfire engine (spec table): https://en.wikipedia.org/wiki/GM_Whirlfire_engine
- [WP-T50] Wikipedia, Boeing T50: https://en.wikipedia.org/wiki/Boeing_T50
- [S103] Wikipedia, Stridsvagn 103: https://en.wikipedia.org/wiki/Stridsvagn_103 ; tank-afv.com: https://tank-afv.com/coldwar/Sweden/Stridsvagn-103.php
- [RM553] Robotmuseum (Arsenalen) GT553 display sheet (HTTP 503 at time of research; figures via search snippet): https://usercontent.one/wp/robotmuseum.se/wp-content/uploads/GT553-webb.pdf
- [CM82] Commercial Motor, 1 May 1982, "Debut for gas Mack" (GT 601): https://archive.commercialmotor.com/article/1st-may-1982/11/debut-for-gas-mack
- [CM-search] Commercial Motor, 4 Nov 1966 and 16 Aug 1968 (Ford 707): https://archive.commercialmotor.com/article/4th-november-1966/36/turbine-trucks-in-the-1910s , https://archive.commercialmotor.com/article/16th-august-1968/34/european-debut-of-ford-gas-turbine
- [WP-LEY] Wikipedia, Leyland 2S/350 gas turbine: https://en.wikipedia.org/wiki/Leyland_2S/350_gas_turbine ; [CM68] Commercial Motor 20 Sep 1968: https://archive.commercialmotor.com/article/20th-september-1968/85/leylands-400-bhp-turbine-truck-for-production-in-1
- [WP-RBRM] Wikipedia, Rover-BRM: https://en.wikipedia.org/wiki/Rover-BRM ; [GTW] https://gasturbineworld.co.uk/rover/
- [ARCH97] AlliedSignal AGT 1500 data sheet (Forecast International, archived 3/1997, hosted by Chalmers): https://www.tfd.chalmers.se/~thgr/gasturbiner/Material_for_generating_slides/Lecture2/AlliedSignal%20AGT%201500%20-%20Archived%203-1997.htm
- [HON] Honeywell AGT1500 product page and brochure: https://aerospace.honeywell.com/us/en/products-and-services/products/power-and-propulsion/engines/gas-turbine-engines/agt1500-gas-turbine-engine , https://aerospace.honeywell.com/content/dam/aerobt/en/documents/landing-pages/brochures/AGT1500-Turbine-Engine-Brochure.pdf ; [HON-blog] https://aerospace.honeywell.com/us/en/about-us/blogs/15-surprising-facts-about-honeywell-1500-horsepower-turbine-tank-engine
- [WP-AGT] Wikipedia, Avco-Lycoming AGT1500: https://en.wikipedia.org/wiki/Avco-Lycoming_AGT1500
- [GE00] GE / Honeywell press release, Sept 2000 (LV100-5 2,300 lb, 51 in): https://www.globalsecurity.org/military/library/news/2000/09/mil-000928-ge-aviation01.htm ; https://www.geaerospace.com/press-release/military-engines/us-army-selects-honeywell-general-electric-engine-power-self
- [KLIM] Klimov (UEC) product catalogue, "Танковый двигатель ГТД-1250" table (power, SFC, envelope 1494 x 1042 x 880 mm, 1,050 kg): https://aviation21.ru/wp-content/uploads/2021/09/klimov_katalog.pdf
- [W1RU] www1.ru, GTD-1250 article: https://www1.ru/en/articles/2025/01/09/na-50-moshhnee-cem-u-abrams-tanki-t-80-stali-bystree-blagodaria-dvigateliam-gtd-1250.amp.html
- [RT] RT (Russian), history of Soviet gas-turbine tanks (GTD-3T 700 hp, 220 kg): https://russian.rt.com/russia/article/1586259-gazoturbinnyi-tank-sssr-sozdanie-svo-t-80amp/
- [WP-350] Wikipedia, Klimov GTD-350: https://en.wikipedia.org/wiki/Klimov_GTD-350
- [WP-GT101] Wikipedia, BMW GT 101 (from Kay, German Jet Engine and Gas Turbine Development): https://en.wikipedia.org/wiki/BMW_GT_101
- [WP-TURMO] Wikipedia, Turbomeca Turmo: https://en.wikipedia.org/wiki/Turbomeca_Turmo ; [WP-TT] Wikipedia, Turbotrain: https://en.wikipedia.org/wiki/Turbotrain
- [SP] Secret Projects forum, early British AFV gas turbines (Parsons, citing Ogorkiewicz): https://www.secretprojects.co.uk/threads/early-british-gas-turbine-for-afvs.32254/latest
