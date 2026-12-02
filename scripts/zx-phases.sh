#!/usr/bin/env bash
# zx-phases: what a frame costs, in percentiles, over a victory run.
#   scripts/zx-phases.sh              newest log in $LOGS
#   scripts/zx-phases.sh a.log b.log  and the median delta between them
# Read-only, coreutils + awk only. The first 90 s of each log is dropped: that
# is pipeline and shader warm-up, not what the frame costs once running.
set -uo pipefail
LOGS=${LOGS:-/mnt/c/Users/ZorionTen/AppData/Local/victory/logs}; WARMUP=${WARMUP:-90}
# WINDOW=n measures only n seconds after the warm-up (0: to the end). With a
# loop run twice, WINDOW=lap makes the measured part the second, warm lap.
WINDOW=${WINDOW:-0}

if [ "$#" -gt 0 ]; then files=("$@"); else
    newest=$(ls -t "$LOGS" 2>/dev/null | head -1)
    [ -n "$newest" ] || { echo "zx-phases: no logs in $LOGS" >&2; exit 1; }
    files=("$LOGS/$newest")
fi
for f in "${files[@]}"; do [ -s "$f" ] || { echo "zx-phases: missing or empty log: $f" >&2; exit 1; }; done

awk -v warm="$WARMUP" -v window="$WINDOW" '
BEGIN {
  nq = split("frame_ms fps prep_ms copies_ms copies_mb tex_ms tex_mb gpu_ms cback_ms cback_mb card_ms submit_ms trefresh_ms", Q, " ")
  L["frame_ms"]="frame ms"; L["fps"]="fps"; L["prep_ms"]="preparing ms"; L["card_ms"]="card ms"
  L["copies_ms"]="  copies ms"; L["copies_mb"]="  copies MB"; L["tex_ms"]="  textures ms"; L["tex_mb"]="  textures MB"; L["gpu_ms"]="  GPU ms"
  L["cback_ms"]="  copy-back ms"; L["cback_mb"]="  copy-back MB"
  L["submit_ms"]="submitting ms"; L["trefresh_ms"]="texture refresh ms"
}
function base(p,  a, n) { n = split(p, a, "/"); return a[n] }
# Line 1 is one huge environment dump: keep only the catalogue switches, in
# the order the header has them, so two blocks line up for eyeballing.
function want_switches(s,  i, a, n, out) {
  n = split(s, a, /[ \t]+/); out = ""
  for (i = 1; i <= n; i++) if (a[i] ~ /^VICTORY_(TEXTURE_MAX_DIM|CARD_ALL|INDEX_HEAP_SPANS|FILL_TITLE|COPY_BESIDE|STORE_BESIDE|TEXTURE_PRESSURE_CAP|LIST_TRACE)=/) out = out (out == "" ? "" : " ") a[i]
  return out
}
# Seconds since the epoch for YYYY-MM-DDThh:mm:ss (civil-date arithmetic), so
# the warm-up cut stays numeric when a run crosses midnight.
function epoch(ts,  y, m, d, hh, mi, ss, era, yoe, doy) {
  y = substr(ts, 1, 4) + 0; m = substr(ts, 6, 2) + 0; d = substr(ts, 9, 2) + 0; hh = substr(ts, 12, 2) + 0; mi = substr(ts, 15, 2) + 0; ss = substr(ts, 18, 2) + 0
  if (m <= 2) y--
  era = int(y / 400); yoe = y - era * 400
  doy = int((153 * (m + (m > 2 ? -3 : 9)) + 2) / 5) + d - 1
  return (era * 146097 + yoe * 365 + int(yoe / 4) - int(yoe / 100) + doy - 719468) * 86400 + hh * 3600 + mi * 60 + ss
}
function add(k, v) { S[k, ++N[k]] = v; SUM[k] += v }
# Chop the next part off REST, leaving its words in A, so callers name only the
# part that follows: a wording change touches one pattern, not five offsets.
# Patterns are strings on purpose: mawk turns a regex constant argument into 0/1.
function chop(re,  n) {
  if (!match(REST, re)) return 0
  n = split(substr(REST, RSTART, RLENGTH), A, " "); REST = substr(REST, RSTART + RLENGTH)
  return n
}
# Nearest rank: ceil(p*n) clamped, over the sorted samples.
function rank(p, n,  k) { k = int(p * n + 1 - 1e-9); if (k < 1) k = 1; if (k > n) k = n; return k }
function qsort(B, lo, hi,  i, last, t) {
  if (lo >= hi) return
  t = B[int((lo + hi) / 2)]; B[int((lo + hi) / 2)] = B[lo]; B[lo] = t
  last = lo
  for (i = lo + 1; i <= hi; i++) if (B[i] < B[lo]) { last++; t = B[last]; B[last] = B[i]; B[i] = t }
  t = B[lo]; B[lo] = B[last]; B[last] = t; qsort(B, lo, last - 1); qsort(B, last + 1, hi)
}
function stats(k,  i, n) {
  n = N[k]
  if (n == 0) { P10[k] = MED[k] = P90[k] = MEAN[k] = "-"; return }
  split("", B); for (i = 1; i <= n; i++) B[i] = S[k, i]
  qsort(B, 1, n)
  P10[k] = sprintf("%.2f", B[rank(.10, n)]); MED[k] = sprintf("%.2f", B[rank(.50, n)])
  P90[k] = sprintf("%.2f", B[rank(.90, n)]); MEAN[k] = sprintf("%.2f", SUM[k] / n)
}
function finish(  i, k) {
  if (cur == "") return
  printf "\n== %s ==\nstart %s", base(cur), start
  if (sw != "") printf "   %s", sw
  if (seenf == 0) { print "\nzx-phases: " base(cur) ": no frame lines" > "/dev/stderr"; bad = 1 }
  printf "\n%-18s %9s %9s %9s %9s %6s\n", "", "p10", "median", "p90", "mean", "n"
  for (i = 1; i <= nq; i++) {
    k = Q[i]; stats(k)
    printf "%-18s %9s %9s %9s %9s %6d\n", L[k], P10[k], MED[k], P90[k], MEAN[k], N[k]
  }
  nr++; NAM[nr] = base(cur); for (i = 1; i <= nq; i++) M[nr, Q[i]] = (N[Q[i]] ? MED[Q[i]] + 0 : "")
  printf "warm-up: first %d s skipped, %d samples dropped\n", warm, dropped
  if (window > 0) printf "window: %d s measured, %d samples past it\n", window, beyond
  cur = ""
}
{
  if (FILENAME != cur) {
    finish(); cur = FILENAME; start = ""; t0 = 0; dropped = 0; seenf = 0
    split("", S); split("", N); split("", SUM); sw = want_switches($0)
  }
  # ISO stamp heads every logger line; the first one is the run start.
  ts = match($0, /^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}/) ? substr($0, RSTART, RLENGTH) : ""
  if (ts != "" && t0 == 0) { t0 = epoch(ts); start = substr(ts, 1, 10) " " substr(ts, 12, 8) }
  # Which per-second line is this? The module tag decides, not the prose.
  typ = ""
  if (index($0, " fps, ") && index($0, " ms/frame ")) typ = "frame"
  else if (index($0, "cardmeter: the card") && index($0, "time per frame by kind")) typ = "card"
  else if (index($0, "preparing per frame, the submitting thread:")) typ = "submit"
  else if (index($0, "texture refreshes per frame, all threads:")) typ = "trefresh"
  if (typ == "") next
  if (typ == "frame") seenf++
  if (ts != "" && t0 && epoch(ts) - t0 < warm) { dropped++; next }
  if (ts != "" && t0 && window > 0 && epoch(ts) - t0 >= warm + window) { beyond++; next }
  if (typ == "frame") {
    # Prefix "13.7 fps, 78.6 ms/frame": number immediately before each unit.
    if (match($0, /[0-9.]+ fps,/)) { s = substr($0, RSTART, RLENGTH); sub(/ .*/, "", s); add("fps", s + 0) }
    if (match($0, /[0-9.]+ ms\/frame/)) { s = substr($0, RSTART, RLENGTH); sub(/ .*/, "", s); add("frame_ms", s + 0) }
    # Parenthesis in order: "<prep> preparing: copies <ms> ms <mb> MB, textures
    # <ms> ms <mb> MB; <gpu> on the GPU; <cb> copying back <mb> MB".
    REST = substr($0, index($0, " ms/frame (") + 11)
    if (chop("^[0-9.]+ preparing:")) add("prep_ms", A[1])
    if (chop("copies [0-9.]+ ms [0-9.]+ MB,")) { add("copies_ms", A[2]); add("copies_mb", A[4]) }
    if (chop("textures [0-9.]+ ms [0-9.]+ MB;")) { add("tex_ms", A[2]); add("tex_mb", A[4]) }
    if (chop("[0-9.]+ on the GPU;")) add("gpu_ms", A[1])
    if (chop("[0-9.]+ copying back [0-9.]+ MB")) { add("cback_ms", A[1]); add("cback_mb", A[4]) }
  } else if (typ == "card") {
    # "<card ms> ms in the title list counter": first number after "): " (the rest are counts).
    if (match($0, /\): [0-9.]+ ms/)) { s = substr($0, RSTART, RLENGTH); sub(/^\): /, "", s); sub(/ ms$/, "", s); add("card_ms", s + 0) }
  } else if (typ == "submit" && match($0, /submitting thread: [0-9.]+ ms/)) { s = substr($0, RSTART, RLENGTH); sub(/.*: /, "", s); sub(/ ms$/, "", s); add("submit_ms", s + 0)
  } else if (typ == "trefresh" && match($0, /all threads: [0-9.]+ ms/)) { s = substr($0, RSTART, RLENGTH); sub(/.*: /, "", s); sub(/ ms$/, "", s); add("trefresh_ms", s + 0)
  }
}
END {
  finish()
  if (nr >= 2) {
    printf "\nΔ median (run2 − run1): %s − %s\n", NAM[2], NAM[1]
    for (i = 1; i <= nq; i++) {
      k = Q[i]
      if (M[2, k] != "" && M[1, k] != "") printf "%-18s %+9.2f\n", L[k], M[2, k] - M[1, k]
      else printf "%-18s %9s\n", L[k], "-"
    }
  }
  if (bad) exit 1
}
' "${files[@]}"
exit $?
