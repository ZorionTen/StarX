#!/usr/bin/env bash
# Build only when no run is watching. A release build of this tree takes 4-15
# minutes on every core; run beside the game it doubles the frame time.
set -euo pipefail
TASKLIST=/mnt/c/Windows/System32/tasklist.exe
running=$("$TASKLIST" /FO CSV 2>/dev/null | grep -icE '"(ZX|ZX-[a-z0-9-]+)\.exe"' || true)
if [ "$running" -gt 0 ] && [ "${1:-}" != "--force" ]; then
    echo "zx-build: $running ZX process(es) running - a build now would slow the game." >&2
    echo "zx-build: wait for it to exit, or pass --force." >&2
    exit 1
fi
exec /mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe -NoProfile -Command \
    "Set-Location D:\Projects\StarX; \$env:PATH = \$env:USERPROFILE + '\.cargo\bin;' + \$env:PATH; cargo build --release -p victory"
