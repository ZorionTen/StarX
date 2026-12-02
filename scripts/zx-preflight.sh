#!/usr/bin/env bash
# ZX run preflight: prove what is about to run, before it runs.
#   scripts/zx-preflight.sh            check the deployed binary and the newest run
#   scripts/zx-preflight.sh kill <ms>  arm one timer that kills that run's PID only
#
# Every check below exists because it was missed once: a release binary for a
# diagnostics-only switch, a switch stripped by the stale-switch sweep, a timer
# from an older run killing a newer one.
set -uo pipefail

GAME=${GAME:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}
LOGS=${LOGS:-/mnt/c/Users/ZorionTen/AppData/Local/victory/logs}
LAUNCHER="$GAME/ZZZ - play.cmd"
TASKLIST=/mnt/c/Windows/System32/tasklist.exe
TASKKILL=/mnt/c/Windows/System32/taskkill.exe

# Any of our binaries: the candidates (ZX-cand-*.exe) and the pre-merge build are
# different image names, and a leftover one is still a leftover.
pids() { "$TASKLIST" /FO CSV 2>/dev/null | grep -iE '"(ZX|ZX-[a-z-]+)\.exe"' | cut -d'"' -f4; }

case "${1:-}" in
kill)
    ms=${2:-900000}
    p=$(pids | head -1)
    [ -z "$p" ] && { echo "no ZX.exe running: nothing to arm a timer for"; exit 1; }
    # One timer, bound to this PID: a newer run cannot be hit by an old timer.
    nohup bash -c "sleep $((ms/1000)); if tr '\0' ' ' </proc/\$\$/cmdline >/dev/null 2>&1; then :; fi; \\
        if '$TASKLIST' /FO CSV 2>/dev/null | grep -q '\"$p\"'; then \\
            '$TASKKILL' /PID $p /F >/dev/null 2>&1; echo \"killed ZX.exe $p after ${ms} ms\"; \\
        else echo 'ZX.exe $p already gone'; fi" >/tmp/zx-kill-$p.log 2>&1 &
    echo "timer armed: PID $p in $((ms/1000)) s (log /tmp/zx-kill-$p.log)"
    ;;
esac

echo "== binary =="
ls -la --time-style=+%H:%M "$GAME/ZX.exe" "$GAME/ZX-release.exe" 2>/dev/null | awk '{print "  ", $5, $6, $7}'
echo "  header of the newest run says what actually ran:"
N=$(ls -t "$LOGS" 2>/dev/null | head -1)
[ -n "${N:-}" ] && head -1 "$LOGS/$N" | grep -oE "build=[a-z]+" | sed 's/^/    /'
# A diagnostics build is the bigger one, and its header says so on the next run.
a=$(stat -c%s "$GAME/ZX.exe" 2>/dev/null || echo 0)
b=$(stat -c%s "$GAME/ZX-release.exe" 2>/dev/null || echo 0)
[ "$b" -gt 0 ] && { [ "$a" -gt "$b" ] && echo "    deployed binary is the diagnostics build (bigger than ZX-release.exe)" \
    || echo "    deployed binary is the release build (VICTORY_D3D12_DEBUG cannot act in it)"; }

echo "== active switches in the launcher (the extras; play mode adds 57) =="
grep -E "^set VICTORY_" "$LAUNCHER" 2>/dev/null | grep -v "SKIP_PIPELINES\|REPLACE_STREAMS" | sed 's/^/  /'
echo "  diagnostics-only switches the launcher sets:"
grep -E "^set VICTORY_(D3D12_DEBUG|D3D12_GBV|TIMELINE|CALL_STATS|MEMORY_TRACE|WALLS_TRACE)" "$LAUNCHER" 2>/dev/null | sed 's/^/    /'

echo "== running =="
p=$(pids); if [ -z "$p" ]; then echo "  none"; else
    for x in $p; do echo "  PID $x"; done
    W=$(ls -t "$LOGS" | head -1)
    echo "  newest log: $W"
    head -1 "$LOGS/$W" | tr ' ' '\n' | grep -E "^VICTORY_(D3D12_DEBUG|D3D12_GBV|READBACK_LATE|SWEEP_AHEAD|TEXTURE_MAX_DIM)=" | sed 's/^/    effective: /'
    # The trap: a diagnostics-only switch in the launcher, a release binary.
    if grep -qE "^set VICTORY_(D3D12_DEBUG|D3D12_GBV|TIMELINE|WALLS_TRACE)" "$LAUNCHER" 2>/dev/null; then
        case "$(head -1 "$LOGS/$W")" in
        *build=release*) echo "    !! diagnostics-only switch armed but build=release: it is compiled out" ;;
        esac
        head -1 "$LOGS/$W" | tr ' ' '\n' | grep -q "^VICTORY_D3D12_DEBUG=" ||
            echo "    !! the switch did not reach the process: not in play.rs KEPT?"
    fi
fi

echo "== timers =="
ls /tmp/zx-kill-*.log 2>/dev/null | sed 's/^/  /' || echo "  none"
