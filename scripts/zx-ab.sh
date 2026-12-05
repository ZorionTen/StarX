#!/usr/bin/env bash
# zx-ab.sh - one A/B run of one switch, and a row in docs/perf-ab.tsv.
#
#   scripts/zx-ab.sh <name>
#   scripts/zx-ab.sh --list
#
# It starts ZX.exe in the game folder with the measurement pins every run in
# docs/perf-2026-12-06.md was taken with, plus the one switch of <name> from
# the table below (a single switch, so a row is attributable), waits for the
# process to exit (the player drives one lap and quits), finds the log the run
# wrote, mines it with scripts/zx-perf-mine.sh --tsv and appends a row to
# docs/perf-ab.tsv.
#
# Refuses to start if a ZX.exe is already running: a leftover holds the card
# and skews the numbers.
#
# Never writes to the golden saves. The golden tree is
# $DARNER_HOME/../victory/save-golden (scripts/zx-save-reset.sh); this script
# only reads its mtime before and after the run and says if the run changed
# it. It does not restore or capture anything; restore lives in
# scripts/zx-save-reset.sh and the launcher already does it.
#
# Env overrides: ZX_GAME_DIR, ZX_LOGS, ZX_HOME, ZX_AB_TSV.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
GAME="${ZX_GAME_DIR:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}"
HOME_WIN="${ZX_HOME:-/mnt/c/Users/ZorionTen/AppData/Local/darner}"
LOGS="${ZX_LOGS:-$HOME_WIN/logs}"
TSV="${ZX_AB_TSV:-$ROOT/docs/perf-ab.tsv}"
GOLDEN="${ZX_GOLDEN:-/mnt/c/Users/ZorionTen/AppData/Local/victory/save-golden}"
MINE="$HERE/zx-perf-mine.sh"
EXE="$GAME/ZX.exe"

# The measurement pins: the set the 2026-12-05 play logs were taken with, as
# the header of each log lists them. Kept identical for every candidate.
PINS=(
    --set DARNER_PIPELINE_WAIT_ALL=0
    --set DARNER_PIPELINE_WORKERS=2
    --set DARNER_HELD_FRAME_MS=20000
    --set DARNER_TEXTURE_ROOM_PERCENT=90
    --set DARNER_SHARPEN=0.55
    --set DARNER_SWEEP_AHEAD=1
    --set DARNER_FILL_TITLE=1
    --set DARNER_COPY_BESIDE=1
    --set DARNER_STORE_BESIDE=1
    --set DARNER_BARRIER_STATS=1
    --set DARNER_FPS_LINE=1
    --set DARNER_WINDOW_KB=512
    --set DARNER_CARD_ROOM_FOR_TARGETS_MB=1024
    --set "DARNER_REPLACE_STREAMS=data.rpf@293433344=C:\\Users\\ZorionTen\\AppData\\Local\\victory\\input_icons_kbm.gfx"
)

# name | the one switch. Order: the expected value (docs/perf-2026-12-06.md).
# Every entry is a setting whose README.darner.md row has a measured effect
# and which the 2026-12-05 runs had off.
declare -A CANDIDATE=(
    [due-index]="DARNER_DUE_INDEX=1"
    [placed-fills]="DARNER_PLACED_FILLS=1"
  [fast-publish]="DARNER_FAST_PUBLISH=1"
    [submit-split]="DARNER_SUBMIT_SPLIT=1"
      [late-fills]="DARNER_LATE_FILLS=1"
    [range-lock]="DARNER_RANGE_LOCK=1"
)

if [ "${1:-}" = "--list" ] || [ -z "${1:-}" ]; then
    echo "usage: zx-ab.sh <name>"
    echo "candidates:"
    for k in "${!CANDIDATE[@]}"; do printf '  %-14s %s\n' "$k" "${CANDIDATE[$k]}"; done | sort
    exit 0
fi
NAME="$1"
if [ -z "${CANDIDATE[$NAME]:-}" ]; then
    echo "zx-ab: no candidate '$NAME' (know: $(printf '%s ' "${!CANDIDATE[@]}" | tr ' ' '\n' | sort | tr '\n' ' '))" >&2
    exit 64
fi
SETTING="${CANDIDATE[$NAME]}"

[ -x "$EXE" ] || { echo "zx-ab: no $EXE" >&2; exit 64; }
[ -d "$LOGS" ] || { echo "zx-ab: no log directory $LOGS" >&2; exit 64; }

# One trial at a time: a leftover ZX.exe holds the card.
if command -v tasklist.exe >/dev/null 2>&1; then
    if tasklist.exe 2>/dev/null | grep -qiE '(^|[[:space:]])ZX\.exe[[:space:]]'; then
        echo "zx-ab: ZX.exe is running; close it first (a leftover holds the card and skews the numbers)" >&2
        exit 75
    fi
elif pgrep -fi '(^|[/\\])ZX\.exe$' >/dev/null 2>&1; then
    echo "zx-ab: a ZX.exe process is running; close it first" >&2
    exit 75
fi

# The golden tree is read, never written.
golden_stamp() {
    [ -e "$GOLDEN" ] && find "$GOLDEN" -type f -newermt '@0' -printf '%T@ %p\n' 2>/dev/null | sort | md5sum | cut -d' ' -f1 || echo none
}
GOLDEN_BEFORE="$(golden_stamp)"

START_EPOCH="$(date +%s)"
echo "zx-ab: starting ZX.exe play with $SETTING (pins: $((${#PINS[@]} / 2)) settings)" >&2
(cd "$GAME" && ./ZX.exe play "${PINS[@]}" --set "$SETTING")
echo "zx-ab: ZX.exe exited" >&2

GOLDEN_AFTER="$(golden_stamp)"
if [ "$GOLDEN_BEFORE" != "$GOLDEN_AFTER" ]; then
    echo "zx-ab: WARNING: the golden save tree changed during the run ($GOLDEN)" >&2
fi

# The log of this run: the newest play log written after the launch.
LOG=""
for _ in $(seq 1 20); do
    CAND="$(ls -t "$LOGS"/darner-play-*.log 2>/dev/null | head -1 || true)"
    if [ -n "$CAND" ] && [ "$(stat -c %Y "$CAND")" -ge "$START_EPOCH" ]; then LOG="$CAND"; break; fi
    sleep 1
done
if [ -z "$LOG" ]; then
    echo "zx-ab: no new darner-play log under $LOGS; nothing appended" >&2
    exit 66
fi
echo "zx-ab: mining $LOG" >&2

ROW="$("$MINE" --tsv "$LOG")"
[ -n "$ROW" ] || { echo "zx-ab: the miner produced no row" >&2; exit 66; }

if [ ! -f "$TSV" ]; then
    printf 'name\tdate\tmedian_ms\tp90_ms\tdraws\tcopies_ms\tcopies_mb\tgpu_ms\tqueue_lock_ms\tviews_lock_ms\tframes\n' > "$TSV"
fi
# name, date, then the miner's columns without its own run name.
DATE="$(date +%F)"
REST="$(printf '%s' "$ROW" | cut -f3-)"
printf '%s\t%s\t%s\n' "$NAME" "$DATE" "$REST" >> "$TSV"

echo "zx-ab: $NAME ($DATE): $(printf '%s' "$REST" | tr '\t' ' ')" >&2
echo "zx-ab: appended to $TSV" >&2
