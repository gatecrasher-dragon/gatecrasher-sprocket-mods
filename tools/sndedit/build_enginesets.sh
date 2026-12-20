#!/usr/bin/env bash
# Builds standardised engine sound sets from temp/enginesounds into temp/enginesets.
# Slots (user, 2026-12-20): on-throttle idle low mid high top (rpm stages, grid below),
# off-throttle low_off high_off, one-shots rev_short rev_long; turbo sets add turbo,
# rev_short_turbo, rev_long_turbo and blowoff_N; sets without their own turbo use common/turbo_gas.wav (gas) or common/turbo.wav (others). Recordings that fit no slot go to extra/.
# Missing on-throttle stage: nearest recorded stage resampled by the grid rpm ratio (`shift`).
# Missing off-throttle loop: that stage's on-throttle loop through `offify`.
# Missing revs: `rev` with the leo settings the user approved (short; long = 0.6 s hold, higher peak).
# Originals are never modified. Re-run any time; it rebuilds everything.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)/temp"   # the repo's temp\ folder (kept out of git)
SRC="$ROOT/enginesounds"
DST="$ROOT/enginesets"
TOOL="$(cd "$(dirname "$0")" && pwd)/bin/out/sndedit.exe"

# rpm grid (user: most Sprocket engines stop at 4500; idle -> low switch at 1200).
# A set can override it with `grid` (turbines: their pitch barely moves, see the turbine set) and
# declare that a recorded loop sits at another pitch with `native` (it is then shifted onto its slot).
DEFAULT_GRID=(800 1200 2500 3500 4500 1200 3500)
declare -A RPM
ON=(idle low mid high top)

ratio() { awk -v a="$1" -v b="$2" 'BEGIN{printf "%.4f", a/b}'; }
grid() {                 # grid idle low mid high top low_off high_off  (rpm, or any pitch unit)
  RPM=([idle]=$1 [low]=$2 [mid]=$3 [high]=$4 [top]=$5 [low_off]=$6 [high_off]=$7)
  LOW_RATIO=$(ratio "$2" "$1")                                                   # idle -> low step of the revs
  LONG_PEAK=$(awk -v r="$LOW_RATIO" 'BEGIN{printf "%.4f", 1 + (r - 1) * (1.80 - 1) / (1.62 - 1)}') # leo's approved long/short proportion
}
declare -A NATIVE        # slot -> pitch the recording really sits at (same unit as the grid)
declare -A TRIM          # slot -> ear-tuned pitch trim
native() { NATIVE[$1]=$2; }
trim() { TRIM[$1]=$2; }    # trim <slot> <ratio>: pitch trim from the tuner (user, by ear), on the built file
fade() { FADES="${FADES}fade $1 width=$2 centre=$3"$'\n'; }   # fade <gap> <width> <centre>: crossfade from the tuner (user, by ear)
name() { NAME="$1"; }   # name "<label>": the set's entry in the game's Engine sound dropdown (user)

ratio() { awk -v a="$1" -v b="$2" 'BEGIN{printf "%.4f", a/b}'; }

declare -A SLOT          # slot -> source path for the current set
declare -A HOW           # slot -> how it was made (manifest)
SET=""; SDIR=""; OUT=""

begin() {                # begin <set folder> <standard name>
  SDIR="$SRC/$1"; SET="$2"; OUT="$DST/$SET"
  SLOT=(); HOW=(); NATIVE=(); TRIM=(); FADES=""; NAME=""; NO_TURBO=""
  grid "${DEFAULT_GRID[@]}"
  rm -rf "$OUT"; mkdir -p "$OUT"
}
place() {                # place <slot>: recorded slot -> output, shifted if its native pitch differs
  local s=$1 f="$OUT/${SET}_$1.wav"
  if [[ -n "${NATIVE[$s]:-}" ]]; then
    local r; r=$(ratio "${RPM[$s]}" "${NATIVE[$s]}")
    "$TOOL" shift "${SLOT[$s]}" "$f" "$r"
    HOW[$s]="${HOW[$s]}, shifted x$r (sits at ${NATIVE[$s]}, slot ${RPM[$s]})"
  else cp "${SLOT[$s]}" "$f"; fi
}
use() {                  # use <slot> <file in set folder>: recorded sound for a slot
  SLOT[$1]="$SDIR/$2"; HOW[$1]="recorded: $2"
}
extra() {                # extra <file...>: kept, unmapped
  mkdir -p "$OUT/extra"; for f in "$@"; do cp "$SDIR/$f" "$OUT/extra/$f"; done
}
nearest_on() {           # nearest recorded on-throttle stage to <slot> by rpm ratio
  local t=$1 best="" bestd=999
  for s in "${ON[@]}"; do
    [[ -n "${SLOT[$s]:-}" && "${HOW[$s]}" == recorded* ]] || continue
    local d; d=$(awk -v a="${RPM[$t]}" -v b="${RPM[$s]}" 'BEGIN{r=a/b; if(r<1)r=1/r; print r}')
    if awk -v d="$d" -v b="$bestd" 'BEGIN{exit !(d<b)}'; then best=$s; bestd=$d; fi
  done
  echo "$best"
}
finish() {
  local f
  # 1. on-throttle stages: recorded ones first (placed at their slot pitch), then fills from those
  for s in "${ON[@]}"; do if [[ -n "${SLOT[$s]:-}" ]]; then place "$s"; fi; done
  for s in "${ON[@]}"; do
    f="$OUT/${SET}_$s.wav"
    if [[ -z "${SLOT[$s]:-}" ]]; then
      local n r; n=$(nearest_on "$s")
      # high / top: pitch UP the stage below when there is one (user: high as a pitched-down top made the
      # mid -> high handover a change of recording plus a pitch jump; now the recording changes once, at high -> top)
      if [[ $s == high && -n "${SLOT[mid]:-}" ]]; then n=mid; fi
      if [[ $s == top && -n "${SLOT[high]:-}" ]]; then n=high; fi
      r=$(ratio "${RPM[$s]}" "${RPM[$n]}")
      "$TOOL" shift "$OUT/${SET}_$n.wav" "$f" "$r"
      SLOT[$s]="$f"; HOW[$s]="filled: ${n} stage x$r (${RPM[$n]} -> ${RPM[$s]})"
    fi
  done
  # 2. off-throttle
  for s in low_off high_off; do
    f="$OUT/${SET}_$s.wav"; local on=${s%_off}
    if [[ -n "${SLOT[$s]:-}" ]]; then place "$s"
    else
      "$TOOL" offify "$OUT/${SET}_$on.wav" "$f"
      SLOT[$s]="$f"; HOW[$s]="filled: from the $on stage made off-throttle (offify)"
    fi
  done
  # 3. revs
  local turbo="${SLOT[turbo]:-}"
  revbuild() {           # revbuild <slot> <hold> <peak> <length> [turbo]
    local o="$OUT/${SET}_$1.wav"
    REV_LOAD="$OUT/${SET}_low.wav" REV_LOAD_RATIO=$LOW_RATIO REV_LOAD_MIX=0.6 \
    REV_HOLD=$2 REV_PEAK=$3 REV_TURBO="${5:-}" REV_TURBO_DB=-6 \
      "$TOOL" rev "$OUT/${SET}_idle.wav" "$OUT/${SET}_low_off.wav" "$o" $LOW_RATIO 0.30 "$4" -1.0 38 >/dev/null
  }
  for s in rev_short rev_long; do
    f="$OUT/${SET}_$s.wav"
    if [[ -n "${SLOT[$s]:-}" ]]; then cp "${SLOT[$s]}" "$f"
    else
      if [[ $s == rev_short ]]; then revbuild $s 0 $LOW_RATIO 1.30; else revbuild $s 0.6 $LONG_PEAK 1.90; fi
      local hold=''; if [[ $s == rev_long ]]; then hold=', 0.6 s hold'; fi
      HOW[$s]="built: rev from idle + low (load) + low_off$hold"
    fi
  done
  if [[ -n "$turbo" ]]; then
    cp "$turbo" "$OUT/${SET}_turbo.wav"
    for s in rev_short_turbo rev_long_turbo; do
      f="$OUT/${SET}_$s.wav"
      if [[ -n "${SLOT[$s]:-}" ]]; then cp "${SLOT[$s]}" "$f"
      else
        if [[ $s == rev_short_turbo ]]; then revbuild $s 0 $LOW_RATIO 1.30 "$turbo"; else revbuild $s 0.6 $LONG_PEAK 1.90 "$turbo"; fi
        HOW[$s]="built: ${s%_turbo} + turbo whine layer (spools up late, winds down slowly)"
      fi
    done
  elif [[ -z "$NO_TURBO" ]]; then
    # no turbo recording: fallback whistle laid over this set's own revs (user-approved on v12 gas:
    # 3 dB louder than the builder's -6, and 15% higher at full spool)
    for s in rev_short rev_long; do
      local fb=turbo.wav; if [[ $SET == *gas* ]]; then fb=turbo_gas.wav; fi
      "$TOOL" turbolay "$OUT/${SET}_$s.wav" "$DST/common/$fb" "$OUT/${SET}_${s}_turbo.wav" -3 1.5 1.15
      HOW[${s}_turbo]="built: $s + common/$fb (turbolay -3 dB, top pitch x1.15)"
    done
  fi
  # 3b. ear-tuned pitch / level trims (tuner.html), applied last so the revs keep their sound
  for s in "${!TRIM[@]}"; do
    f="$OUT/${SET}_$s.wav"; [[ -e "$f" ]] || continue
    "$TOOL" shift "$f" "$f.tmp.wav" "${TRIM[$s]}" && mv "$f.tmp.wav" "$f"
    HOW[$s]="${HOW[$s]}, ear-tuned pitch x${TRIM[$s]}"
  done
  if [[ -n "$FADES" ]]; then printf "%s" "$FADES" > "$OUT/${SET}_fades.txt"; fi   # read by the game's engine player
  if [[ -n "$NAME" ]]; then printf "%s" "$NAME" > "$OUT/${SET}_name.txt"; fi   # dropdown label, read by EngineSoundPick
  # 4. manifest
  {
    echo "# $SET"
    echo
    echo "| slot | rpm | source |"
    echo "|---|---|---|"
    for s in "${ON[@]}" low_off high_off rev_short rev_long turbo rev_short_turbo rev_long_turbo; do
      if [[ -n "${HOW[$s]:-}" ]]; then echo "| $s | ${RPM[$s]:-} | ${HOW[$s]} |"; fi
    done
    for f in "$OUT"/${SET}_blowoff_*.wav; do if [[ -e "$f" ]]; then echo "| $(basename "$f" .wav | sed "s/^${SET}_//") | | recorded |"; fi; done
    if [[ -d "$OUT/extra" ]]; then echo; echo "extra/ (recorded, no standard slot): $(ls "$OUT/extra" | tr '\n' ' ')"; fi
  } > "$OUT/MANIFEST.md"
  echo "built $SET"
}
turbo() { SLOT[turbo]="$SDIR/$1"; HOW[turbo]="recorded: $1"; }
blowoff() { local i=1; for f in "$@"; do cp "$SDIR/$f" "$OUT/${SET}_blowoff_$i.wav"; i=$((i+1)); done; }

rm -rf "$DST"; mkdir -p "$DST/common"
# Turbo whistle (user): played over an engine that has a turbo, at turbo rpm, separately from the rpm
# stages. A set with its own recorded turbo uses <set>_turbo.wav; the others fall back to a common one:
# gas engines to the V12 diesel turbo (user: steadier, fits gas engines better), the rest to the V6's.
cp "$SRC/v6 diesel/bmp_turbo_p.wav" "$DST/common/turbo.wav"
cp "$SRC/v12 diesel/bull_turbo_p.wav" "$DST/common/turbo_gas.wav"
# Gear shift (user): played each time the transmission shifts in or out of gear. A set may add its own
# <set>_shift.wav; otherwise this one plays. Its source copy is enginesounds/common/default_shift.wav.
cp "$SRC/common/default_shift.wav" "$DST/common/default_shift.wav"

begin "l4 gas" l4_gas
use idle mb_idle.wav; use low mb_low.wav; use high mb_high.wav; use top mb_top.wav
use low_off mb_low_off.wav; use high_off mb_high_off.wav; use rev_short mb_rev2.wav
extra mb_top_off.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "L4"
trim idle 0.750; trim low 0.875; trim high 1.055; trim top 1.205
fade idle-low 1.00 0.58; fade low-mid 1.00 0.49; fade mid-high 1.00 0.50; fade high-top 1.00 0.51; fade low_off-high_off 1.00 0.63
finish

begin "l6 diesel large" l6_diesel_large
use idle peterbilt_onidle_p.wav; use low peterbilt_low_p.wav; use mid peterbilt_mid_p.wav; use top peterbilt_top_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "L6 Diesel 2"
trim low 0.910; trim mid 1.190; trim high 1.195; trim top 1.435; trim low_off 0.750
fade idle-low 1.00 0.74; fade low-mid 1.00 0.52; fade mid-high 0.28 0.81; fade high-top 1.00 0.65; fade low_off-high_off 1.00 0.63
finish

begin "l6 diesel" l6_diesel
use idle kamaz_idle_p.wav; use low kamaz_low.wav; use mid kamaz_mid1.wav; use high kamaz_high.wav; use top kamaz_top.wav
use rev_short kamaz_rev_low5.wav; use rev_long kamaz_rev_low1.wav
extra kamaz_lowest.wav kamaz_mid2.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "L6 Diesel 1"
trim idle 0.755; trim low 0.810; trim mid 0.910
fade idle-low 1.00 0.49; fade low-mid 1.00 0.49; fade mid-high 1.00 0.50; fade high-top 1.00 0.51; fade low_off-high_off 1.00 0.63
finish

begin "l6 gas large" l6_gas_large
use idle zubilo_idle_p.wav; use low zubilo_low_p.wav; use mid zubilo_mid_p.wav; use top zubilo_top_p.wav
use low_off zubilo_low_off_p.wav; use high_off zubilo_top_off_p.wav
turbo zubilo_turbo_p.wav
blowoff zubilo_blowoff1.wav zubilo_blowoff2.wav zubilo_blowoff3.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "L6 Smooth"
trim idle 0.750; trim low 0.795; trim mid 1.035; trim high 1.095; trim top 1.325
fade idle-low 0.53 0.79; fade low-mid 0.53 0.80; fade mid-high 0.55 0.81; fade high-top 0.59 0.65; fade low_off-high_off 1.00 0.63
finish

begin "l6 gas" l6_gas
use idle maz_idle_p.wav; use low maz_add_low_p.wav; use top maz_add_top_p.wav
use rev_short maz_revs_low3_p.wav; use rev_long maz_revs_low1_p.wav
extra maz_revs_high1_p.wav maz_revs_high2_p.wav maz_revs_high3_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "L6 Gas"
trim idle 0.750; trim low 0.835; trim mid 1.165; trim high 1.165; trim top 1.185; trim low_off 0.730
fade idle-low 1.00 0.74; fade low-mid 1.00 0.52; fade mid-high 0.55 0.81; fade high-top 0.59 0.65; fade low_off-high_off 1.00 0.63
finish

begin "radial" radial
NO_TURBO=1   # user: no turbo for radial and turbine
use idle plane2_idle_p.wav; use low plane2_low_p.wav; use mid plane2_mid_p.wav; use high plane2_high_p.wav; use top plane2_top_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
trim idle 0.740; trim mid 1.160; trim high 1.295; trim top 1.260; trim low_off 0.590
fade idle-low 1.00 0.79; fade low-mid 1.00 0.80; fade mid-high 1.00 0.65; fade high-top 1.00 0.65; fade low_off-high_off 1.00 0.63
finish

begin "turbine" turbine
NO_TURBO=1
# A turbine's pitch barely moves: its main shaft line sits at 290 Hz (idle), ~300 (main), 325 (mid off),
# 370 (high off). The piston rpm grid made the revs play idle at 1.5x against the off loop = a clashing
# note (user). Grid in pitch units (idle = 100) so every loop's lines meet; revs spool to 1.12 / 1.24.
grid 100 112 120 128 140 112 128
use idle heli_idle_p.wav; use mid heli_main_p.wav; native mid 103
# off loops: _clean = sweeping "alarm" tones removed (sndedit desweep 1500..14000 Hz, 5 dB; user heard them)
use low_off heli_mid_off_p_clean.wav; use high_off heli_high_off_p_clean.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "Turbine"
trim idle 0.720; trim low 0.850; trim mid 1.190; trim high 1.360; trim top 1.485
fade idle-low 1.00 0.79; fade low-mid 0.54 0.49; fade mid-high 0.51 0.65; fade high-top 0.53 0.65; fade low_off-high_off 1.00 0.50
finish

begin "v10 diesel" v10_diesel
use idle leo_idle_p_clean.wav; use low leo_main1_p_clean.wav; use mid leo_mid_p_clean.wav
use low_off leo_low_off_p_clean.wav; use high_off leo_high_off_p_clean.wav
use rev_short leo_rev.wav; use rev_long leo_rev_long.wav
extra leo_main2_p_clean.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V10 Leopard"
trim low 0.510; trim mid 0.910; trim high 0.915; trim top 0.910; trim low_off 0.720
fade idle-low 1.00 0.50; fade low-mid 0.48 0.50; fade mid-high 0.70 0.40; fade high-top 0.42 0.39; fade low_off-high_off 0.49 0.50
finish

begin "v10 gas" v10_gas
use idle wyvern_idle_p.wav; use low wyvern_low_p.wav; use mid wyvern_mid_p.wav; use high wyvern_high_p.wav
use low_off wyvern_low_off_p.wav; use high_off wyvern_top_off_p.wav
extra wyvern_idle.wav wyvern_low_mid_p.wav wyvern_mid_high_p.wav wyvern_revs_high.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V12 Old"
trim low 0.695; trim mid 0.905; trim high 0.895; trim top 0.870; trim low_off 0.400; trim high_off 0.900
fade idle-low 1.00 0.48; fade low-mid 0.51 0.50; fade mid-high 0.75 0.40; fade high-top 1.00 0.62; fade low_off-high_off 0.63 0.50
finish

begin "v12 diesel" v12_diesel
use idle bull_idle_p.wav; use low bull_low_p.wav; use mid bull_mid_p.wav; use top bull_top_p.wav
use low_off bull_off_p.wav; use high_off bull_top_off_p.wav
use rev_long bull_revs_low_p.wav; use rev_long_turbo bull_revs_low_p_turbo.wav
turbo bull_turbo_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V12 NATO"
trim mid 1.320; trim high 1.170; trim top 1.440; trim low_off 0.980; trim high_off 0.920
fade idle-low 0.48 0.66; fade low-mid 0.49 0.60; fade mid-high 0.70 0.60; fade high-top 1.00 0.64; fade low_off-high_off 1.00 0.50
finish

begin "v12 gas" v12_gas
use idle panzer_idle_p.wav; use low panzer_low_p.wav; use mid panzer_mid_p.wav; use top panzer_top_p.wav
use low_off panzer_off_p.wav
use rev_short panzer_revs_low1_p.wav; use rev_long panzer_revs_low3_p.wav
extra panzer_revs_low2_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V12 Russian"
trim low 0.740; trim mid 0.880; trim high 0.815; trim top 1.015
trim low_off 0.418; trim high_off 0.815   # by ear: low_off 0.740 x 0.565 (second tuner pass); high_off follows high
fade idle-low 1.00 0.80; fade low-mid 0.48 0.50; fade mid-high 0.70 0.40; fade high-top 1.00 0.54; fade low_off-high_off 1.00 0.50
finish

begin "v6 diesel" v6_diesel
use idle bmp_idle.wav; use low bmp_low.wav; use mid bmp_mid.wav; use top bmp_top.wav
use low_off bmp_low_off.wav; use high_off bmp_high_off.wav
use rev_short bmp_rev.wav; use rev_short_turbo bmp_rev_turbo.wav
turbo bmp_turbo_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V6 BMP"
trim low 0.600; trim top 1.185; trim low_off 0.990; trim high_off 1.250
fade idle-low 1.00 0.75; fade low-mid 1.00 0.77; fade mid-high 1.00 0.65; fade high-top 1.00 0.65; fade low_off-high_off 1.00 0.50
finish

begin "v8 gas medium" v8_gas_medium
use idle gaz66_idle_p.wav; use low gaz66_low_p.wav; use mid gaz66_mid_p.wav; use high gaz66_high_p.wav; use top gaz66_top_p.wav
use low_off gaz66_low_off_p.wav; use high_off gaz66_top_off_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V8 Gas 2"
trim idle 0.775; trim mid 1.090; trim high 0.860; trim top 0.860; trim low_off 0.705; trim high_off 1.100
fade idle-low 0.50 0.50; fade low-mid 1.00 0.57; fade mid-high 1.00 0.56; fade high-top 1.00 0.77; fade low_off-high_off 1.00 0.50
finish

begin "v8 gas small" v8_gas_small
use idle chevy_idle_p.wav; use low chevy_low_p.wav; use mid chevy_mid_p.wav; use top chevy_top_p.wav
use low_off chevy_mid_off_p.wav; use high_off chevy_top_off_p.wav
# ear-tuned in tuner.html (user, 2026-12-20)
name "V8 Gas"
trim low 0.685; trim high 0.955; trim top 1.110; trim low_off 0.640; trim high_off 1.205
fade idle-low 0.55 0.49; fade low-mid 0.57 0.50; fade mid-high 0.70 0.40; fade high-top 0.86 0.74; fade low_off-high_off 0.54 0.50
finish

echo "done -> $DST"
