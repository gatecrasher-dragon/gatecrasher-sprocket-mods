#!/usr/bin/env bash
# Measures every stage pair of each engine set with `sndedit mratio` (firing-rhythm ratio) and solves for the
# native rpm of each recording that best agrees with all pairs (weighted least squares in log rpm, low = 1200).
# Output: "<set> <slot> <native>" lines. User, 2026-12-20: stages came in at different pitches.
set -u
cd "$(dirname "$0")"
S=../../temp/enginesounds; T=bin/out/sndedit.exe
declare -A G=([idle]=800 [low]=1200 [mid]=2500 [high]=3500 [top]=4500 [low_off]=1200 [high_off]=3500)
while IFS='|' read -r set files; do
  [[ -z "$set" ]] && continue
  declare -A F=(); slots=()
  for kv in $files; do F[${kv%%=*}]=${kv#*=}; slots+=("${kv%%=*}"); done
  pairs=""
  for ((i=0;i<${#slots[@]};i++)); do for ((j=i+1;j<${#slots[@]};j++)); do
    a=${slots[$i]}; b=${slots[$j]}
    e=$(awk -v x=${G[$a]} -v y=${G[$b]} 'BEGIN{printf "%.4f", y/x}')
    r=$($T mratio "$S/$set/${F[$a]}" "$S/$set/${F[$b]}" $e 1.35 | awk '{print $1}')
    pairs="$pairs $a $b $r"
  done; done
  echo "$pairs" | awk -v set="$set" -v grid="idle 800 low 1200 mid 2500 high 3500 top 4500 low_off 1200 high_off 3500" '
  { n=split(grid,g," "); for(i=1;i<n;i+=2) G[g[i]]=log(g[i+1]);
    m=0; for(i=1;i<=NF;i+=3){ a=$i; b=$(i+1); s=$(i+2); r=s; sub(/\(.*/,"",r); c=s; sub(/.*\(/,"",c); sub(/\)/,"",c);
      w=(c>0.12)?c*c:0; m++; A[m]=a; B[m]=b; R[m]=log(r); W[m]=w; seen[a]=1; seen[b]=1 }
    for(k in seen) L[k]=G[k]; L["low"]=log(1200);
    for(it=0;it<500;it++) for(k in seen){ if(k=="low") continue; num=0; den=0;
      for(p=1;p<=m;p++){ if(A[p]==k){num+=W[p]*(L[B[p]]-R[p]); den+=W[p]} if(B[p]==k){num+=W[p]*(L[A[p]]+R[p]); den+=W[p]} }
      if(den>0) L[k]=num/den }
    for(k in seen) printf "%s %s %.0f\n", set, k, exp(L[k]) }'
  unset F
done
