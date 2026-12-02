#!/usr/bin/env bash
# Disassemble the same shader as two translators emitted it, and compare.
#
# The byte diff of DXIL is useless (label numbering alone changes), so this goes
# one level down: `dxc -dumpbin` prints the LLVM IR of each side, and the
# comparison is (a) an opcode histogram, which shows a missing or added
# instruction, and (b) the raw IR diff for reading.
#
#   scripts/zx-ir-diff.sh <stem> [pre-dir] [main-dir]
#   e.g. scripts/zx-ir-diff.sh b6df66af105d8b2d.compute
#
# Inputs are the `.offline.dxil` files `crates/victory-shader/examples/translate`
# writes (see scripts/zx-shader-diff.sh). dxc comes from the Windows SDK.
set -euo pipefail

STEM=${1:?usage: zx-ir-diff.sh <stem.with.stage> [pre-dir] [main-dir]}
PRE=${2:-/tmp/opencode/zx/shaderdiff.goLAoS/pre}
MAIN=${3:-/tmp/opencode/zx/shaderdiff.goLAoS/main}
DXC=${DXC:-"/mnt/c/Program Files (x86)/Windows Kits/10/bin/10.0.26100.0/x64/dxc.exe"}
OUT=${OUT:-/mnt/c/Users/ZorionTen/AppData/Local/victory/ir}

[ -x "$DXC" ] || { echo "no dxc at $DXC (set DXC=)" >&2; exit 1; }
for f in "$PRE/$STEM.offline.dxil" "$MAIN/$STEM.offline.dxil"; do
    [ -f "$f" ] || { echo "missing $f" >&2; exit 1; }
done
mkdir -p "$OUT"
# Named per stem and forced: a shared pre.dxil/main.dxil let a stale file from
# an earlier shader be disassembled as if it were this one (reviewer caught it).
cp -f "$PRE/$STEM.offline.dxil" "$OUT/$STEM.pre.src.dxil"
cp -f "$MAIN/$STEM.offline.dxil" "$OUT/$STEM.main.src.dxil"

# dxc needs a Windows path; derive it from where the copies actually went.
win() { wslpath -w "$1"; }
"$DXC" -dumpbin "$(win "$OUT/$STEM.pre.src.dxil")" > "$OUT/$STEM.pre.ll" 2>&1 || { echo "dxc failed on pre" >&2; exit 1; }
"$DXC" -dumpbin "$(win "$OUT/$STEM.main.src.dxil")" > "$OUT/$STEM.main.ll" 2>&1 || { echo "dxc failed on main" >&2; exit 1; }

python3 - "$OUT/$STEM.pre.ll" "$OUT/$STEM.main.ll" "$STEM" <<'PY'
import collections, re, sys
pre, main, stem = sys.argv[1], sys.argv[2], sys.argv[3]

def hist(p):
    h = collections.Counter()
    for line in open(p, errors="replace"):
        s = line.strip()
        if not s or s.startswith(";"):
            continue
        m = re.search(r"@dx\.op\.([\w.]+)", s)
        if m:
            h["dx.op." + m.group(1)] += 1
            continue
        m = re.search(r"@llvm\.([\w.]+)", s)
        if m:
            h["llvm." + m.group(1)] += 1
            continue
        m = re.match(r"(?:%[\w.]+ = )?([a-z]+)", s)
        if m:
            h[m.group(1)] += 1
    return h

a, b = hist(pre), hist(main)
same = a == b
print(f"{stem}: {'identical opcode mix' if same else 'opcode mix differs'}")
rows = [(k, a[k], b[k]) for k in set(a) | set(b) if a[k] != b[k]]
rows.sort(key=lambda r: -abs(r[2] - r[1]))
for k, x, y in rows[:20]:
    print(f"  {k:38} pre {x:5}  main {y:5}  {y - x:+5}")
PY

echo
echo "IR:      $OUT/$STEM.pre.ll   $OUT/$STEM.main.ll"
echo "diff it: diff $OUT/$STEM.pre.ll $OUT/$STEM.main.ll   (labels renumber, so read it, don't count)"
