#!/usr/bin/env bash
# Arm a shader-corpus run: the one lap that makes offline shader comparison
# possible afterwards.
#
#   scripts/zx-shader-dump.sh            # arm: write the launch cmd, run nothing
#   scripts/zx-shader-dump.sh --launch   # arm and start it
#
# `LARP_SHADER_SAVE=<dir>` makes the engine write every console shader it
# translates (`<hash>.<stage>.cdxil`) and its host translation (`.dxil`), by the
# hash a crash report names (`crates/larp-gpu/src/pipeline.rs:165-176`). With a
# corpus on disk, `ZX.exe translate <dir> --list` re-translates offline -- no
# game, no GPU -- so a new build's translation can be compared before anyone
# drives a lap (`docs/upstream-audit-2026-12-08.md`, "Tooling gap found while
# auditing").
#
# This run is NOT a measurement: it writes to disk while it translates, so a
# frame time taken from it means nothing. Its log goes to its own file for that
# reason.
#
# The corpus is written once and stays useful; a new build only needs a fresh
# run when the translator changes (the audit says when).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
GAME="${ZX_GAME_DIR:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}"
HOME_WIN="${ZX_HOME:-/mnt/c/Users/ZorionTen/AppData/Local/larp}"
LAUNCHER="${ZX_LAUNCHER:-$GAME/ZZZ - play.cmd}"
EXE="$GAME/zx/ZX.exe"
TITLE="$GAME/game_scarlett_master.exe"
DUMP_WIN='%LOCALAPPDATA%\larp\shader-dump'
DUMP="$HOME_WIN/shader-dump"
LOG_WIN='%LOCALAPPDATA%\larp\logs\larp-shader-dump.log'
CMD="$HOME_WIN/zx-shader-dump.cmd"

[ -f "$EXE" ] || { echo "zx-shader-dump: no $EXE" >&2; exit 64; }
[ -f "$LAUNCHER" ] || { echo "zx-shader-dump: no launcher $LAUNCHER" >&2; exit 64; }
running=$(/mnt/c/Windows/System32/tasklist.exe 2>/dev/null | grep -icE '"(ZX|ZX-[a-z0-9-]+)\.exe"' || true)
[ "${running:-0}" -eq 0 ] || { echo "zx-shader-dump: ZX.exe is running; close it first" >&2; exit 75; }

GAME_WIN=$(wslpath -w "$GAME")
PINS=()
while IFS= read -r line; do line="${line%$'\r'}"; PINS+=("${line//\%~dp0/$GAME_WIN\\}"); done < <(grep -E '^set "?LARP_[A-Z0-9_]+=' "$LAUNCHER")
[ "${#PINS[@]}" -gt 0 ] || { echo "zx-shader-dump: $LAUNCHER sets no LARP_* line" >&2; exit 64; }

mkdir -p "$DUMP" "$HOME_WIN/logs"
mkdir -p "$GAME" 2>/dev/null || true
{
    echo '@echo off'
    echo 'rem zx-shader-dump.sh: the launcher pins, plus LARP_SHADER_SAVE. Not a measurement run.'
    echo "cd /d \"$GAME_WIN\""
    printf '%s\n' "${PINS[@]}"
    echo "set \"LARP_SHADER_SAVE=$DUMP_WIN\""
    echo "\"$GAME_WIN\\zx\\ZX.exe\" run \"$GAME_WIN\\game_scarlett_master.exe\" --execute --console series-s > \"$LOG_WIN\" 2>&1"
} | sed 's/$/\r/' > "$CMD"

echo "zx-shader-dump: armed"
echo "  launch   $(wslpath -w "$CMD")"
echo "  corpus   $DUMP"
echo "  log      $LOG_WIN"
echo "  pins     ${#PINS[@]} from $(basename "$LAUNCHER"), plus LARP_SHADER_SAVE"
echo "Drive until the world is live and the shaders you care about have been seen;"
echo "then quit. Expect a few hundred MB of .cdxil/.dxil under $DUMP."

case "${1:-}" in
    --launch)
        echo "zx-shader-dump: starting ZX.exe" >&2
        (cd "$GAME" && cmd.exe /c "$(wslpath -w "$CMD")")
        echo "zx-shader-dump: ZX.exe exited; corpus has $(find "$DUMP" -name '*.cdxil' 2>/dev/null | wc -l) shaders" >&2
        ;;
    "") ;;
    *) echo "zx-shader-dump: unknown argument $1 (only --launch)" >&2; exit 64 ;;
esac
