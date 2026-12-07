#!/usr/bin/env bash
# Put a freshly built binary in place without disturbing a running game.
#
# Windows holds the image of a running exe, so copying over it fails. When a run
# is up this stages the build as ZX-pending.exe beside it and the next launch
# swaps it in through PLAY - keep saves.cmd / ZZZ - play.cmd, which is why those
# launchers run this before starting.
#
# The engine goes to <game>\zx\ZX.exe, NOT to the game root: the game ships
# msvcp140.dll 14.29 and Windows resolves a DLL from the exe's own folder first,
# so an engine in the root loads 14.29 and crashes in MSVCP140.dll+0x12f70
# (0xc0000005) on the first frames. From zx\ it gets System32's 14.51, the
# runtime the eval ran on. The pending file and the .bak stay in zx\ too.
set -euo pipefail
GAME=${GAME:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}
ENGINE_DIR="$GAME/zx"
# `main` is the larpcity tree: its binary is larp.exe (the package zx-build.sh
# picks when apps/larp exists), so deploy that one here; the darner build is
# only the rollback (ZX-darner-final.exe).
if [ -f "$(dirname "$0")/../apps/larp/Cargo.toml" ]; then
    BUILT=${BUILT:-/mnt/d/Projects/StarX/target/release/larp.exe}
else
    BUILT=${BUILT:-/mnt/d/Projects/StarX/target/release/darner.exe}
fi
TASKLIST=/mnt/c/Windows/System32/tasklist.exe

[ -f "$BUILT" ] || { echo "deploy: no build at $BUILT" >&2; exit 1; }
mkdir -p "$ENGINE_DIR"
running=$("$TASKLIST" /FO CSV 2>/dev/null | grep -icE '"(ZX|ZX-[a-z0-9-]+)\.exe"' || true)

if [ "${running:-0}" -eq 0 ]; then
    cp -f "$BUILT" "$ENGINE_DIR/ZX.exe"
    rm -f "$ENGINE_DIR/ZX-pending.exe" "$ENGINE_DIR/ZX-pending.sha"
    echo "deploy: zx/ZX.exe replaced ($(stat -c%s "$ENGINE_DIR/ZX.exe") bytes)"
else
    # A pending from an older build must not survive: the launchers swap whatever
    # is there at the next start, and an older one would replace a newer ZX.exe.
    rm -f "$ENGINE_DIR/ZX-pending.exe"
    cp -f "$BUILT" "$ENGINE_DIR/ZX-pending.exe"
    sha256sum "$BUILT" | cut -d' ' -f1 > "$ENGINE_DIR/ZX-pending.sha"
    echo "deploy: a run is up - staged as zx/ZX-pending.exe; the launchers swap it in"
fi
