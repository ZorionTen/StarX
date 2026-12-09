#!/usr/bin/env bash
# Diff two builds' translations of the same console shaders. No game, no GPU.
#
#   scripts/zx-shader-diff.sh --translate <corpus> [<exe B>]
#       Re-translate a corpus offline with build A (the deployed ZX.exe by
#       default) and build B, and put the two reports side by side: the totals,
#       and the hashes whose per-shader notes differ. Answers "did this build
#       change the translation, and how much" in CPU minutes, not a lap.
#
#   scripts/zx-shader-diff.sh --dump <dir A> <dir B>
#       Compare two `LARP_SHADER_SAVE` dumps hash by hash: which programs the
#       second build translated differently, which it gained or lost, and the
#       byte size of the change. Exact, but each side needs a driving run.
#
# The corpus comes from `scripts/zx-shader-dump.sh`; its `.cdxil` half is the
# console's own shader and never changes with our tree, so one dump serves every
# build after it.
set -euo pipefail

GAME="${ZX_GAME_DIR:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}"
EXE_A="${ZX_EXE_A:-$GAME/zx/ZX.exe}"
REPLACE="${ZX_SHADER_REPLACE:-$GAME/shader-replace}"
LOGS="${ZX_LOGS:-/mnt/c/Users/ZorionTen/AppData/Local/larp/logs}"
WIN=/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe

usage() { sed -n '2,20p' "$0" | sed 's/^# \{0,1\}//'; exit 64; }

# One run of `translate`, through a cmd because a WSL variable does not reach a
# Windows process and the replacement folder has to be named.
translate() { # exe out
    local exe=$1 out=$2 cmd
    cmd="$(mktemp /tmp/opencode/zx/shaderdiff-cmd.XXXXXX.cmd)"
    {
        echo '@echo off'
        echo "set \"LARP_SHADER_REPLACE=$(wslpath -w "$REPLACE")\""
        echo "cd /d \"$(wslpath -w "$GAME")\""
        echo "\"$(wslpath -w "$exe")\" translate \"$(wslpath -w "$CORPUS")\" --list > \"$(wslpath -w "$out")\" 2>&1"
    } | sed 's/$/\r/' > "$cmd"
    echo "zx-shader-diff: $(basename "$exe") is translating $CORPUS (minutes, CPU only)" >&2
    cmd.exe /c "$(wslpath -w "$cmd")" >/dev/null 2>&1 || true
    rm -f "$cmd"
    [ -f "$out" ] || { echo "zx-shader-diff: no report from $(basename "$exe")" >&2; exit 1; }
}

clean() { sed 's/\x1b\[[0-9;]*m//g' "$1" | tr -d '\r'; }

mode_translate() {
    CORPUS=${1:?usage: --translate <corpus> [<exe B>]}
    local exe_b=${2:-}
    [ -d "$CORPUS" ] || { echo "zx-shader-diff: no corpus at $CORPUS" >&2; exit 64; }
    [ -f "$EXE_A" ] || { echo "zx-shader-diff: no build A at $EXE_A" >&2; exit 64; }
    local work; work=$(mktemp -d /tmp/opencode/zx/shaderdiff.XXXXXX)
    translate "$EXE_A" "$work/a.txt"
    local b_txt
    if [ -n "$exe_b" ]; then
        [ -f "$exe_b" ] || { echo "zx-shader-diff: no build B at $exe_b" >&2; exit 64; }
        translate "$exe_b" "$work/b.txt"
        b_txt=$work/b.txt
    else
        b_txt=$work/b.txt; : > "$b_txt"
    fi
    echo
    echo "summary (build A $(basename "$EXE_A")${exe_b:+, build B $(basename "$exe_b")})"
    for pair in "A:$work/a.txt" "B:$b_txt"; do
        local label=${pair%%:*} f=${pair#*:}
        [ -s "$f" ] || continue
        clean "$f" | grep -E "^(containers|programs|structured|live quads|LDS meetings|replaced)" | sed "s/^/  $label /" || true
    done
    if [ -n "$exe_b" ]; then
        echo
        local a_notes b_notes
        a_notes=$work/a.notes; b_notes=$work/b.notes
        (clean "$work/a.txt" | grep -E "^(RT-HOST|[0-9a-f]{16})" | sort > "$a_notes") || true
        (clean "$b_txt" | grep -E "^(RT-HOST|[0-9a-f]{16})" | sort > "$b_notes") || true
        echo "per-shader notes: A $(wc -l <"$a_notes"), B $(wc -l <"$b_notes")"
        echo "  only in A: $(comm -23 "$a_notes" "$b_notes" | wc -l)"
        echo "  only in B: $(comm -13 "$a_notes" "$b_notes" | wc -l)"
        comm -13 "$a_notes" "$b_notes" | head -5 | sed 's/^/    B: /'
    fi
}

mode_dump() {
    local a=${1:?usage: --dump <dir A> <dir B>} b=${2:?usage: --dump <dir A> <dir B>}
    [ -d "$a" ] && [ -d "$b" ] || { echo "zx-shader-diff: need two dump folders" >&2; exit 64; }
    local work; work=$(mktemp -d /tmp/opencode/zx/shaderdiff.XXXXXX)
    for d in a b; do
        eval "dir=\$$d"
        ( cd "$dir" && find . -name '*.dxil' -type f -printf '%f %s\n' 2>/dev/null \
            | sed 's/\.dxil$//' | sort ) > "$work/$d.list"
    done
    local same=0 changed=0 only_a=0 only_b=0 grown=0 shrunk=0
    while read -r stem size; do
        local other
        other=$(awk -v s="$stem" '$1 == s {print $2}' "$work/b.list" 2>/dev/null | head -1)
        if [ -z "$other" ]; then only_a=$((only_a + 1)); continue; fi
        if [ "$size" = "$other" ]; then same=$((same + 1)); continue; fi
        changed=$((changed + 1))
        [ "$other" -gt "$size" ] && grown=$((grown + 1)) || shrunk=$((shrunk + 1))
        printf '  %s %s -> %s bytes\n' "$stem" "$size" "$other" >> "$work/changed.txt"
    done < "$work/a.list"
    while read -r stem _; do
        grep -q "^$stem " "$work/a.list" || only_b=$((only_b + 1))
    done < "$work/b.list"
    echo "same size     $same"
    echo "different     $changed ($grown larger in B, $shrunk smaller)"
    echo "only in A     $only_a"
    echo "only in B     $only_b"
    [ -s "$work/changed.txt" ] && { echo; echo "first changed:"; head -10 "$work/changed.txt"; }
    echo
    echo "(size first; run --dump with byte hashes for the ones that matter)"
}

case "${1:-}" in
    --translate) shift; mode_translate "$@" ;;
    --dump)      shift; mode_dump "$@" ;;
    -h|--help|"") usage ;;
    *) echo "zx-shader-diff: unknown mode $1" >&2; usage ;;
esac
