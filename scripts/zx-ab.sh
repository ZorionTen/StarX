#!/usr/bin/env bash
# zx-ab.sh - one A/B run of one switch, and a row in docs/perf-ab.tsv.
#
#   scripts/zx-ab.sh <name>
#   scripts/zx-ab.sh --list
#
# This is the larpcity tree (`main`). larp has no --set route: the picture and
# the tuning are LARP_* ENVIRONMENT variables, and the launcher that pins them
# is `ZZZ - play.cmd`. So one run here is that launcher's own `set "LARP_..."`
# lines, replayed verbatim, plus the one switch of <name> from the table below,
# then the launcher's launch line:
#
#   "%~dp0zx\ZX.exe" run "<game>\game_scarlett_master.exe" --execute --console series-s
#
# The engine is <game>\zx\ZX.exe, not <game>\ZX.exe: the game ships msvcp140.dll
# 14.29 and Windows resolves a DLL from the exe's own folder first, so an engine
# in the game root dies in MSVCP140.dll+0x12f70 (0xc0000005) on the first frames;
# from zx\ it loads System32's 14.51, the runtime the eval measured on.
#
# The set lines are read from the launcher instead of copied, so an A/B run
# cannot drift from the launcher the gate reviews. A candidate whose name the
# launcher already sets is refused: two values for one name is not one switch.
#
# The starting spot is restored first (`scripts/zx-save-reset.sh restore`, the
# same golden tree -> live saves copy the launcher mirrors), so every arm
# begins at the captured position. The golden tree itself is only read: this
# script records a digest of it before and after the run and says if it moved.
#
# Then it waits for the process to exit (the player drives one lap and quits),
# finds the log the run wrote, mines it with scripts/zx-perf-mine.sh --tsv and
# appends a row to docs/perf-ab.tsv.
#
# Start the capture after the world is live: at the 30 fps cap the menu idles
# at 30 fps too, so a log that begins at the menu mines menu frames.
#
# Refuses to start if a ZX.exe is already running: a leftover holds the card
# and skews the numbers.
#
# Env overrides: ZX_GAME_DIR, ZX_HOME, ZX_LOGS, ZX_AB_TSV, ZX_GOLDEN,
# ZX_LAUNCHER.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
GAME="${ZX_GAME_DIR:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}"
# %LOCALAPPDATA%\larp is larp's home (LARP_DATA_DIR / LARP_CACHE_DIR default
# under it); the launchers set no home variable.
HOME_WIN="${ZX_HOME:-/mnt/c/Users/ZorionTen/AppData/Local/larp}"
LOGS="${ZX_LOGS:-$HOME_WIN/logs}"
TSV="${ZX_AB_TSV:-$ROOT/docs/perf-ab.tsv}"
GOLDEN="${ZX_GOLDEN:-/mnt/c/Users/ZorionTen/AppData/Local/victory/save-golden}"
LAUNCHER="${ZX_LAUNCHER:-$GAME/ZZZ - play.cmd}"
RESET="$HERE/zx-save-reset.sh"
MINE="$HERE/zx-perf-mine.sh"
EXE="$GAME/zx/ZX.exe"
TITLE="$GAME/game_scarlett_master.exe"
RUN_CMD="$HOME_WIN/zx-ab-run.cmd"

# name | the one switch, then where this tree reads it (a real reader:
# env::var / env::var_os / env: Some / var()). Every entry is a name that
# exists in this tree - a Darner switch with no reader here would pin nothing.
# The expected value is the one not already in effect, so one row is one
# attributable change; the launcher's own set lines stay untouched.
declare -A CANDIDATE=(
    # BUILT = 5 and `asked()` returns None for 5 (keep the title's own count), so the
    # only real values are 6..=(BUILT + added).min(8): 8 asks for the ceiling.
    [subrender-workers]="LARP_SUBRENDER_WORKERS=8"    # apps/larp/src/subrender.rs:649 - recording threads
    [dstorage-workers]="LARP_DSTORAGE_WORKERS=6"      # crates/larp-hle/src/modules/dstorage.rs:478 - default is 12 here
    # A placebo row: this box's default pipeline-worker count is 12, so pinning it
    # changes nothing. Run it between candidates to measure how much of a result is
    # the machine drifting (heat, background) rather than the switch.
    [control]="LARP_PRELOAD_THREADS=12"
    [preload-threads]="LARP_PRELOAD_THREADS=low"      # crates/larp-gpu/src/pipeline/make.rs:1950
    [wait-spin]="LARP_WAIT_SPIN_US=200"               # crates/larp-hle/src/modules/waits.rs:60 - the cap
    [pipeline-wait]="LARP_PIPELINE_WAIT_MS=4"         # crates/larp-gpu/src/pipeline/make.rs:743
    [one-queue]="LARP_ONE_QUEUE=1"                   # crates/larp-gpu/src/queues.rs:100
    [quad-variant-wait]="LARP_QUAD_VARIANT_WAIT=1"    # crates/larp-gpu/src/pipeline/make.rs:725 - the earlier behaviour
    [shader-opt]="LARP_SHADER_OPT=0"                  # crates/larp-shader/src/emit/mod.rs:196 - no clean-up passes
    # NVIDIA float forms (FMax/FMin, med3 clamp, legacy_mul). Offline comparison over
    # the 19 048-shader corpus: 14 214 shaders change, all smaller, -2.1 % of the
    # emitted bytes. It is part of the shader cache key, so this run retranslates
    # everything first -- the same one-time 29 minutes the v1.3.0 start paid.
    [host-float]="LARP_HOST_FLOAT=1"                  # crates/larp-shader/src/emit/lower.rs:2305
)

if [ "${1:-}" = "--list" ] || [ -z "${1:-}" ]; then
    echo "usage: zx-ab.sh <name>"
    echo "candidates (one switch each, on top of the launcher's own set lines):"
    for k in "${!CANDIDATE[@]}"; do printf '  %-20s %s\n' "$k" "${CANDIDATE[$k]}"; done | sort
    exit 0
fi
NAME="$1"
if [ -z "${CANDIDATE[$NAME]:-}" ]; then
    echo "zx-ab: no candidate '$NAME' (know: $(printf '%s ' "${!CANDIDATE[@]}" | tr ' ' '\n' | sort | tr '\n' ' '))" >&2
    exit 64
fi
SETTING="${CANDIDATE[$NAME]}"

[ -x "$EXE" ] || { echo "zx-ab: no $EXE" >&2; exit 64; }
[ -f "$LAUNCHER" ] || { echo "zx-ab: no launcher $LAUNCHER" >&2; exit 64; }
[ -d "$LOGS" ] || { echo "zx-ab: no log directory $LOGS" >&2; exit 64; }

# The launcher's pins, replayed as written (`set "LARP_X=v"`), quotes and
# %LOCALAPPDATA% left for cmd to expand when the temp file runs.
GAME_WIN=$(wslpath -w "$GAME")
PINS=()
# The launcher is a cmd file (CRLF): drop the CR here, the temp file gets one
# line ending each from the sed at the end.
while IFS= read -r line; do line="${line%$'\r'}"; PINS+=("${line//\%~dp0/$GAME_WIN\\}"); done < <(grep -E '^set "?LARP_[A-Z0-9_]+=' "$LAUNCHER")
[ "${#PINS[@]}" -gt 0 ] || { echo "zx-ab: $LAUNCHER sets no LARP_* line; nothing pins the picture" >&2; exit 64; }

# One name, one value: a candidate the launcher already pins is a second value,
# not an A/B. Captured, not tested by `| grep -q`: with pipefail an early exit
# is a SIGPIPE for the writer and would hide the match.
already=$(printf '%s\n' "${PINS[@]}" | grep -E "^set \"?${SETTING%%=*}=" || true)
if [ -n "$already" ]; then
    echo "zx-ab: $LAUNCHER already sets ${SETTING%%=*}; it cannot be the one switch" >&2
    exit 64
fi

# One trial at a time: a leftover ZX.exe holds the card.
running=""
if command -v tasklist.exe >/dev/null 2>&1; then
    running=$(tasklist.exe 2>/dev/null | grep -iE '(^|[[:space:]])ZX\.exe[[:space:]]' || true)
elif pgrep -fi '(^|[/\\])ZX\.exe$' >/dev/null 2>&1; then
    running="zx"
fi
if [ -n "$running" ]; then
    echo "zx-ab: ZX.exe is running; close it first (a leftover holds the card and skews the numbers)" >&2
    exit 75
fi

# The starting spot: the golden tree over the live saves, read golden only.
[ -d "$GOLDEN" ] || { echo "zx-ab: no golden saves at $GOLDEN" >&2; exit 64; }
LARP_HOME_DIR="$HOME_WIN" VICTORY_DIR="$(dirname "$GOLDEN")" "$RESET" restore >&2

# The golden tree is read, never written.
golden_stamp() {
    [ -e "$GOLDEN" ] && find "$GOLDEN" -type f -newermt '@0' -printf '%T@ %p\n' 2>/dev/null | sort | md5sum | cut -d' ' -f1 || echo none
}
GOLDEN_BEFORE="$(golden_stamp)"

# The launcher's shape in a temp file: cd to the game folder, its own set
# lines, the one candidate, the one launch line. cmd is the only way from here
# to give a Windows process LARP_* names (WSL interop passes no variable of its
# own), and it expands %LOCALAPPDATA% in the values the launcher wrote.
START_EPOCH="$(date +%s)"
LOG_WIN="$(wslpath -w "$LOGS")\\larp-play-ab-$START_EPOCH.log"
{
    echo '@echo off'
    echo "rem zx-ab.sh: $NAME, one switch ($SETTING) on the launcher's pins"
    echo "cd /d \"$(wslpath -w "$GAME")\""
    printf '%s\n' "${PINS[@]}"
    echo "set \"$SETTING\""
    echo "\"$(wslpath -w "$EXE")\" run \"$(wslpath -w "$TITLE")\" --execute --console series-s > \"$LOG_WIN\" 2>&1"
} | sed 's/$/\r/' > "$RUN_CMD"
trap 'rm -f "$RUN_CMD"' EXIT

echo "zx-ab: starting ZX.exe with the launcher's ${#PINS[@]} set lines plus $SETTING" >&2
(cd "$GAME" && cmd.exe /c "$(wslpath -w "$RUN_CMD")") || echo "zx-ab: ZX.exe returned nonzero; the log still decides" >&2
echo "zx-ab: ZX.exe exited" >&2

GOLDEN_AFTER="$(golden_stamp)"
if [ "$GOLDEN_BEFORE" != "$GOLDEN_AFTER" ]; then
    echo "zx-ab: WARNING: the golden save tree changed during the run ($GOLDEN)" >&2
fi

# The log of this run: the newest timestamped play log written after the
# launch. larp-play-current.log is a copy of the latest, not a run of its own.
LOG="$LOGS/larp-play-ab-$START_EPOCH.log"
for _ in $(seq 1 20); do
    [ -f "$LOG" ] && break
    sleep 1
done
if [ ! -f "$LOG" ]; then
    echo "zx-ab: no new larp-play log under $LOGS; nothing appended" >&2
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
