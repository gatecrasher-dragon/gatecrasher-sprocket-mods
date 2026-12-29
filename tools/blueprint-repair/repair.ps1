param([string]$src, [string]$dst, [string]$newName, [double]$weld = 0.0012)
$ci = [Globalization.CultureInfo]::InvariantCulture
$text = [regex]::Replace([IO.File]::ReadAllText($src), '"(?:\\.|[^"\\])*"|\s+', { param($m) if ($m.Value[0] -eq [char]34) { $m.Value } else { '' } })
# ---- find the hull mesh (vuid 0) as text; everything else in the file is left byte for byte
$at = $text.IndexOf('"meshes":[{"vuid":0,')
if ($at -lt 0) { 'hull mesh not found'; exit 1 }
$ms = $text.IndexOf('"mesh":{', $at) + 7
$depth = 0; $me = -1
for ($i = $ms; $i -lt $text.Length; $i++) { $c = $text[$i]; if ($c -eq '{') { $depth++ } elseif ($c -eq '}') { $depth--; if ($depth -eq 0) { $me = $i; break } } }
$mesh = $text.Substring($ms, $me - $ms + 1)
$rest = $text.Substring($me + 1, 200)
"after the mesh: " + $rest.Substring(0, [Math]::Min(120, $rest.Length))
function Arr($name) { $r = [regex]::Match($mesh, '"' + $name + '":\[([^\]]*)\]'); if (-not $r.Success) { throw "no $name" }; ,($r.Groups[1].Value.Split(',')) }
$vt = Arr 'vertices'; $et = Arr 'edges'; $eft = Arr 'edgeFlags'
$head = [regex]::Match($mesh, '^\{(.*?)"vertices"').Groups[1].Value
$nv = $vt.Count / 3
$x = New-Object double[] $vt.Count
for ($i = 0; $i -lt $vt.Count; $i++) { $x[$i] = [double]::Parse($vt[$i], $ci) }
$faces = New-Object System.Collections.ArrayList
foreach ($fm in [regex]::Matches($mesh, '\{"v":\[([^\]]*)\],"t":\[([^\]]*)\],"tm":(-?\d+),"te":(-?\d+)\}')) {
  [void]$faces.Add(@{ v = @($fm.Groups[1].Value.Split(',') | ForEach-Object { [int]$_ }); t = @($fm.Groups[2].Value.Split(',')); tm = $fm.Groups[3].Value; te = $fm.Groups[4].Value })
}
"read: $nv vertices, $($et.Count/2) edges, $($faces.Count) faces"
# ---- weld vertices closer than $weld (keeps the lowest index)
$to = 0..($nv-1)
function Root($i) { while ($to[$i] -ne $i) { $i = $to[$i] }; $i }
$welded = 0
for ($i = 0; $i -lt $nv; $i++) { for ($k = $i + 1; $k -lt $nv; $k++) {
  $dx=$x[3*$i]-$x[3*$k]; if ([Math]::Abs($dx) -gt $weld) { continue }
  $dy=$x[3*$i+1]-$x[3*$k+1]; $dz=$x[3*$i+2]-$x[3*$k+2]
  if ($dx*$dx+$dy*$dy+$dz*$dz -le $weld*$weld) { $a = Root $i; $b = Root $k; if ($a -ne $b) { $to[[Math]::Max($a,$b)] = [Math]::Min($a,$b); $welded++; "  weld $k -> $i" } }
} }
function Area($idx) {
  $a = 0.0
  for ($i = 1; $i -lt $idx.Count - 1; $i++) {
    $o=$idx[0];$b=$idx[$i];$c=$idx[$i+1]
    $ux=$x[3*$b]-$x[3*$o];$uy=$x[3*$b+1]-$x[3*$o+1];$uz=$x[3*$b+2]-$x[3*$o+2]
    $wx=$x[3*$c]-$x[3*$o];$wy=$x[3*$c+1]-$x[3*$o+1];$wz=$x[3*$c+2]-$x[3*$o+2]
    $nx=$uy*$wz-$uz*$wy;$ny=$uz*$wx-$ux*$wz;$nz=$ux*$wy-$uy*$wx
    $a += [Math]::Sqrt($nx*$nx+$ny*$ny+$nz*$nz)/2
  }
  $a
}
# ---- faces: remap, drop repeated corners, drop collapsed / zero-area / duplicate faces
$kept = New-Object System.Collections.ArrayList; $seen = @{}; $dropped = 0; $trimmed = 0
for ($fi = 0; $fi -lt $faces.Count; $fi++) {
  $f = $faces[$fi]; $v2 = @(); $t2 = @()
  for ($i = 0; $i -lt $f.v.Count; $i++) { $r = Root $f.v[$i]; if ($v2.Count -gt 0 -and $v2[-1] -eq $r) { continue }; $v2 += $r; $t2 += $f.t[$i] }
  if ($v2.Count -gt 1 -and $v2[0] -eq $v2[-1]) { $v2 = $v2[0..($v2.Count-2)]; $t2 = $t2[0..($t2.Count-2)] }
  $distinct = @($v2 | Sort-Object -Unique)
  if ($v2.Count -lt 3 -or $distinct.Count -ne $v2.Count -or (Area $v2) -lt 1e-7) { $dropped++; "  drop face $fi [$($f.v -join ',')] (collapsed or zero area)"; continue }
  $key = $distinct -join ','
  if ($seen.ContainsKey($key)) { $dropped++; "  drop face $fi [$($f.v -join ',')] (same corners as face $($seen[$key]))"; continue }
  $seen[$key] = $fi
  $te = $f.te
  if ($v2.Count -ne $f.v.Count) { $trimmed++; $te = '0'; "  face $fi lost a corner: [$($f.v -join ',')] -> [$($v2 -join ',')] (edge data reset)" }
  [void]$kept.Add(@{ v = $v2; t = $t2; tm = $f.tm; te = $te; id = $fi })
}
# ---- winding: flip a face that walks an edge the same way as its neighbour, when the flip clears it
function Clashes() {
  $d = @{}
  for ($i = 0; $i -lt $kept.Count; $i++) { $v = $kept[$i].v; for ($k = 0; $k -lt $v.Count; $k++) { $e = "$($v[$k])>$($v[($k+1)%$v.Count])"; if ($d.ContainsKey($e)) { $d[$e] += ,$i } else { $d[$e] = @($i) } } }
  ,$d
}
$flipped = 0
for ($pass = 0; $pass -lt 4; $pass++) {
  $d = Clashes; $bad = @{}
  foreach ($e in $d.Keys) { if ($d[$e].Count -gt 1) { foreach ($i in $d[$e]) { $bad[$i] = 1 + [int]$bad[$i] } } }
  if ($bad.Count -eq 0) { break }
  $did = $false
  foreach ($i in @($bad.Keys | Sort-Object { -$bad[$_] })) {
    $v = $kept[$i].v; $n = $v.Count; $now = 0; $after = 0
    for ($k = 0; $k -lt $n; $k++) { $a=$v[$k]; $b=$v[($k+1)%$n]; if ($d["$a>$b"].Count -gt 1) { $now++ }; if ($d.ContainsKey("$b>$a")) { $after++ } }
    if ($after -lt $now) {
      # reversed corner order; the thickness of each corner goes with it. Edge data (te) is per edge in order: reset.
      $rv = @($v[0]) + @($v[($n-1)..1]); $t = $kept[$i].t; $rt = @($t[0]) + @($t[($n-1)..1])
      $kept[$i].v = $rv; $kept[$i].t = $rt; if ($kept[$i].te -ne '0') { $kept[$i].te = '0' }
      $flipped++; $did = $true; "  flip face $($kept[$i].id)"; break
    }
  }
  if (-not $did) { break }
}
# ---- vertices: drop the unused ones and renumber
$used = New-Object bool[] $nv
foreach ($f in $kept) { foreach ($i in $f.v) { $used[$i] = $true } }
$map = New-Object int[] $nv; $nn = 0; $vout = New-Object System.Collections.ArrayList
for ($i = 0; $i -lt $nv; $i++) { if ($used[$i]) { $map[$i] = $nn++; [void]$vout.Add($vt[3*$i]); [void]$vout.Add($vt[3*$i+1]); [void]$vout.Add($vt[3*$i+2]) } else { $map[$i] = -1 } }
# ---- edges: keep each old edge still used by a face (with its flag), add any a face needs
$need = @{}
foreach ($f in $kept) { $v = $f.v; for ($k = 0; $k -lt $v.Count; $k++) { $a=$v[$k]; $b=$v[($k+1)%$v.Count]; $need["$([Math]::Min($a,$b))-$([Math]::Max($a,$b))"] = 1 } }
$eout = New-Object System.Collections.ArrayList; $fout = New-Object System.Collections.ArrayList; $have = @{}; $lostEdges = 0; $oldUnused = 0
$ne = $et.Count / 2; $emap = New-Object int[] $ne
for ($i = 0; $i -lt $ne; $i++) {
  $a = Root ([int]$et[2*$i]); $b = Root ([int]$et[2*$i+1]); $k = "$([Math]::Min($a,$b))-$([Math]::Max($a,$b))"
  if ($a -eq $b) { $emap[$i] = -1; $lostEdges++; continue }
  if ($have.ContainsKey($k)) { $emap[$i] = $have[$k]; $lostEdges++; continue }
  if (-not $need.ContainsKey($k)) { $emap[$i] = -1; $oldUnused++; $lostEdges++; continue }
  $have[$k] = $eout.Count / 2; $emap[$i] = $have[$k]; [void]$eout.Add($map[$a]); [void]$eout.Add($map[$b]); [void]$fout.Add($eft[$i])
}
$added = 0
foreach ($k in $need.Keys) { if (-not $have.ContainsKey($k)) { $have[$k] = $eout.Count / 2; $p = $k.Split('-'); [void]$eout.Add($map[[int]$p[0]]); [void]$eout.Add($map[[int]$p[1]]); [void]$fout.Add('0'); $added++ } }
# ---- "te" is the face's thicken edge indices, 16 bits each, into the edge list: follow the renumbering
$mask = [uint64]65535; $teFaces = 0; $teMoved = 0; $teOnFace = 0; $teOff = 0; $teLost = 0
foreach ($f in $kept) {
  if ($f.te -eq '0') { continue }
  $teFaces++
  $u = [BitConverter]::ToUInt64([BitConverter]::GetBytes([int64]::Parse($f.te)), 0)
  $fk = @{}; $v = $f.v; for ($k = 0; $k -lt $v.Count; $k++) { $a=$v[$k]; $b=$v[($k+1)%$v.Count]; $fk["$([Math]::Min($a,$b))-$([Math]::Max($a,$b))"] = 1 }
  $nu = [uint64]0
  for ($s = 0; $s -lt 4; $s++) {
    $old = [int](($u -shr (16*$s)) -band $mask); $new = $old
    if ($old -lt $ne) {
      $a = Root ([int]$et[2*$old]); $b = Root ([int]$et[2*$old+1])
      if ($fk.ContainsKey("$([Math]::Min($a,$b))-$([Math]::Max($a,$b))")) { $teOnFace++ } elseif ($old -ne 0) { $teOff++ }
      if ($emap[$old] -ge 0) { $new = $emap[$old] } elseif ($old -ne 0) { $new = 0; $teLost++; "  face $($f.id): edge index $old is gone" }
    } else { "  face $($f.id): edge index $old out of range"; $teLost++; $new = 0 }
    if ($new -ne $old) { $teMoved++ }
    $nu = $nu -bor ([uint64]$new -shl (16*$s))
  }
  $f.te = [BitConverter]::ToInt64([BitConverter]::GetBytes($nu), 0).ToString()
}
"edge indices on faces: $teFaces face(s) carry them; $teOnFace point at an edge of their own face, $teOff at another edge; $teMoved renumbered, $teLost lost"
$fs =($kept | ForEach-Object { '{"v":[' + (($_.v | ForEach-Object { $map[$_] }) -join ',') + '],"t":[' + ($_.t -join ',') + '],"tm":' + $_.tm + ',"te":' + $_.te + '}' }) -join ','
$newMesh = '{' + $head + '"vertices":[' + ($vout -join ',') + '],"edges":[' + ($eout -join ',') + '],"edgeFlags":[' + ($fout -join ',') + '],"faces":[' + $fs + ']}'
$out = $text.Substring(0, $ms) + $newMesh + $text.Substring($me + 1)
if ($newName) {
  $old = [regex]::Match($out, '"header":\{"v":"[^"]*","name":"([^"]*)"')
  if ($old.Success) { $g = $old.Groups[1]; $out = $out.Substring(0, $g.Index) + $newName + $out.Substring($g.Index + $g.Length) }
}
if (Test-Path $dst) { "REFUSED: $dst exists"; exit 1 }
[IO.File]::WriteAllText($dst, $out, (New-Object Text.UTF8Encoding($false)))
"welded $welded vertex pair(s); dropped $dropped face(s); $trimmed face(s) lost a corner; flipped $flipped; vertices $nv -> $nn; edges $($et.Count/2) -> $($eout.Count/2) (removed $lostEdges, of which $oldUnused no longer on a face; added $added); faces $($faces.Count) -> $($kept.Count)"
"written: $dst"
