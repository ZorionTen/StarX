#!/usr/bin/env bash
# Build without stopping for a play session. Beside the game a full-width build
# doubles the frame time, so the job count is halved while a run is up and left
# alone otherwise; the build is never refused — development comes first.
# A deploy cannot overwrite a running exe (Windows holds it), so zx-deploy.sh stages
# the result instead.
set -euo pipefail
TASKLIST=/mnt/c/Windows/System32/tasklist.exe
running=$("$TASKLIST" /FO CSV 2>/dev/null | grep -icE '"(ZX|ZX-[a-z0-9-]+)\.exe"' || true)
pkg=darner
[ -f "$(dirname "$0")/../apps/larp/Cargo.toml" ] && pkg=larp
jobs=""
if [ "${running:-0}" -gt 0 ]; then
    half=$(( $(nproc) / 2 )); [ "$half" -lt 1 ] && half=1; jobs="-j $half"
    echo "zx-build: $running ZX process(es) running - building with $jobs so the game keeps its cores" >&2
fi
exec /mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe -NoProfile -Command \
    "Set-Location D:\Projects\StarX; \$env:PATH = \$env:USERPROFILE + '\.cargo\bin;' + \$env:PATH; cargo build --release -p $pkg $jobs"
