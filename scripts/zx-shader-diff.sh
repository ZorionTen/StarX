#!/usr/bin/env bash
# Diff two builds' translations of the same console shaders.
#
# `VICTORY_SHADER_SAVE=<dir>` makes a run write every console shader it
# translated (`<hash>.<stage>.cdxil`) and its host translation (`.dxil`).
# `crates/victory-shader/examples/translate` translates a directory offline,
# so the same bytes can be fed to the pre-merge and the merged translator and
# the outputs compared. Only the translation is compared: no game, no GPU.
#
#   scripts/zx-shader-diff.sh <dump-dir> [<premerge-tree>]
#
# Expects a built example in each tree:
#   cargo build --release -p victory-shader --example translate
set -euo pipefail

DUMP=${1:?usage: zx-shader-diff.sh <dump-dir> [<premerge-tree>]}
PRE=${2:-/mnt/d/Projects/starx-pre}
MAIN=${MAIN_TREE:-/mnt/d/Projects/StarX}
WIN=/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe

exe() { printf '%s/target/release/examples/translate.exe' "$1"; }
[ -x "$(exe "$PRE")" ] || { echo "no translate.exe in $PRE (build the example)" >&2; exit 1; }
[ -x "$(exe "$MAIN")" ] || { echo "no translate.exe in $MAIN (build the example)" >&2; exit 1; }

work=$(mktemp -d /tmp/opencode/zx/shaderdiff.XXXXXX)
cp -a "$DUMP" "$work/pre"
cp -a "$DUMP" "$work/main"

run() { # tree dir out
    "$WIN" -NoProfile -Command "& '$(wslpath -w "$(exe "$1")")' '$(wslpath -w "$2")'" >"$3" 2>&1
}
run "$PRE" "$work/pre" "$work/pre.txt"
run "$MAIN" "$work/main" "$work/main.txt"

# "<stem> <hash> <bytes>" per line, "# ..." lines are totals.
harvest() { awk '$2 != "FAILED" && $1 !~ /^#/ {print $1, $2, $3}' "$1" | sort; }
harvest "$work/pre.txt" >"$work/pre.hashes"
harvest "$work/main.txt" >"$work/main.hashes"

total=$(wc -l <"$work/main.hashes")
same=$(join "$work/pre.hashes" "$work/main.hashes" | awk '$2 == $4' | wc -l)
printf 'shaders translated by both: %s\n' "$total"
printf 'identical outputs:          %s\n' "$same"
printf 'differing outputs:          %s\n' "$((total - same))"
printf '\n%s\n' "--- differing (stem  pre-bytes  main-bytes) ---"
join "$work/pre.hashes" "$work/main.hashes" |
    awk '$2 != $4 {printf "%-46s %8s %8s\n", $1, $3, $6}' | head -80
printf '\nwork dir (both outputs kept): %s\n' "$work"
