#!/usr/bin/env bash
# ZX run preflight, live side: what is up, what it logged, what timer is armed.
#   scripts/zx-preflight.sh            the deployed binary, the running process,
#                                      the newest log, the timers
#   scripts/zx-preflight.sh kill <ms>  arm one timer that kills that run's PID only
#
# The pre-run checks live in scripts/zx-arm-check.sh (one launch line, a binary
# newer than its sources, every switch read, the picture against
# scripts/zx-bench-picture.txt, the golden saves, the reviewer stamp) and are
# not repeated here; nothing here gates a run. This is the other half: the
# state of a run that is up or has just ended, and the one timer.
#
# Ported to the larpcity tree (`main`): larp's console, streams and picture are
# LARP_* environment variables set by the launcher, its home and logs are under
# %LOCALAPPDATA%\larp, and the rollback binary is ZX-darner-final.exe. Its size
# says nothing about ZX.exe's (another tree, another image), so no size
# comparison is made: the build a run used is the one the gate checked, and
# `zx\ZX-pending.exe` is the deploy's, not a second build to compare.
#
# The engine is <game>\zx\ZX.exe, not <game>\ZX.exe: the game ships msvcp140.dll
# 14.29 and Windows resolves a DLL from the exe's own folder first, so an engine
# in the game root dies in MSVCP140.dll+0x12f70 (0xc0000005) on the first frames;
# from zx\ it loads System32's 14.51, the runtime the eval measured on.
set -uo pipefail

GAME=${GAME:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}
# The engine folder: see above.
ZX_EXE=${ZX_EXE:-$GAME/zx/ZX.exe}
LARP_HOME=${LARP_HOME_DIR:-/mnt/c/Users/ZorionTen/AppData/Local/larp}
LOGS=${LOGS:-$LARP_HOME/logs}
LAUNCHER=${LAUNCHER:-"$GAME/ZZZ - play.cmd"}
TASKLIST=/mnt/c/Windows/System32/tasklist.exe
TASKKILL=/mnt/c/Windows/System32/taskkill.exe

# Any of our binaries: the candidates (ZX-cand-*.exe) and the rollback are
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
ls -la --time-style=+%H:%M "$ZX_EXE" 2>/dev/null | awk '{print "  ", $5, $6, $7}'
[ -f "$GAME/ZX-darner-final.exe" ] && \
    echo "  rollback: ZX-darner-final.exe (the darner-final tag's build, another tree)"

echo "== launcher pins ($LAUNCHER) =="
if [ -f "$LAUNCHER" ]; then
    n=$(grep -cE '^set "?LARP_[A-Z0-9_]+=' "$LAUNCHER")
    echo "  $n LARP_* set lines; the values are the run's, the gate checks them:"
    # Names only, long values elided: LARP_SKIP_PIPELINES is a page of hashes
    # and the point here is which names reach the process, not their text.
    grep -E '^set "?LARP_[A-Z0-9_]+=' "$LAUNCHER" |
        sed -E 's/\r$//; s/^set "//; s/"$//; s/^set //' |
        awk -F= '{ v = substr($0, length($1) + 2); printf "    %-28s %s\n", $1, (length(v) > 40 ? substr(v, 1, 40) "..." : v) }'
else
    echo "  no such launcher"
fi

echo "== running =="
p=$(pids); if [ -z "$p" ]; then echo "  none"; else
    for x in $p; do echo "  PID $x"; done
fi

echo "== newest log =="
W=$(ls -t "$LOGS"/larp-play-*.log 2>/dev/null | grep -v -- '-current\.log$' | head -1)
if [ -n "${W:-}" ]; then
    echo "  $W"
    echo "  written $(date -r "$W" '+%F %H:%M'), $(stat -c%s "$W") bytes"
    # The 5 s host frame line is the run's own answer to "what was it doing": a
    # menu idles at the 30 fps cap too, so a short log that only ever shows
    # 30 fps may never have reached the world.
    grep -aE '[0-9.]+ fps, [0-9.]+ ms/frame' "$W" 2>/dev/null | tail -1 |
        sed -E 's/\x1b\[[0-9;]*m//g' | sed 's/^/  last frame line: /'
else
    echo "  no larp-play-*.log under $LOGS"
fi

echo "== timers =="
ls /tmp/zx-kill-*.log 2>/dev/null | sed 's/^/  /' || echo "  none"
