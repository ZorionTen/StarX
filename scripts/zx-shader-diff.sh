#!/usr/bin/env bash
# Diff two builds' translations of the same console shaders. No game, no GPU.
#
#   scripts/zx-shader-diff.sh --translate <corpus> [<exe B>] [<A env>] [<B env>]
#       Translate a corpus offline with build A (the deployed ZX.exe by default)
#       and build B, each side's emitted shaders kept (`LARP_EMIT_DUMP`), then
#       compare: totals, per-shader notes, and the emitted .dxil hash by hash.
#       Answers "did this build change the shaders, which ones, and by how much"
#       in CPU minutes. Env is a space-separated list of NAME=VALUE, e.g.
#       "LARP_HOST_NVIDIA=1 LARP_HOST_FLOAT=1".
#
#   scripts/zx-shader-diff.sh --dump <dir A> <dir B>
#       Compare two `LARP_SHADER_SAVE` folders (from driving runs) the same way.
#
# The corpus comes from `scripts/zx-shader-dump.sh`; its `.cdxil` half is the
# console's own shader and never changes with our tree, so one dump serves every
# build after it.
set -euo pipefail

GAME="${ZX_GAME_DIR:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}"
EXE_A="${ZX_EXE_A:-$GAME/zx/ZX.exe}"
REPLACE="${ZX_SHADER_REPLACE:-$GAME/shader-replace}"
# Emitted shaders are Windows-written: keep the work folders on C: rather than
# pushing thousands of files through the WSL share.
WORK_ROOT="${ZX_WORK_ROOT:-/mnt/c/Users/ZorionTen/AppData/Local/larp}"

usage() { sed -n '2,20p' "$0" | sed 's/^# \{0,1\}//'; exit 64; }

# One run of `translate`, through a cmd: a WSL variable does not reach a Windows
# process, and the replacement folder has to be named.
translate() { # exe out [env assignments...]
    local exe=$1 out=$2; shift 2
    local cmd
    cmd="$(mktemp /tmp/opencode/zx/shaderdiff-cmd.XXXXXX.cmd)"
    {
        echo '@echo off'
        echo "set \"LARP_SHADER_REPLACE=$(wslpath -w "$REPLACE")\""
        for e in "$@"; do echo "set \"$e\""; done
        echo "cd /d \"$(wslpath -w "$GAME")\""
        echo "\"$(wslpath -w "$exe")\" translate \"$(wslpath -w "$CORPUS")\" --list > \"$(wslpath -w "$out")\" 2>&1"
    } | sed 's/$/\r/' > "$cmd"
    echo "zx-shader-diff: $(basename "$exe") is translating $CORPUS (minutes, CPU only)" >&2
    cmd.exe /c "$(wslpath -w "$cmd")" >/dev/null 2>&1 || true
    rm -f "$cmd"
    [ -f "$out" ] || { echo "zx-shader-diff: no report from $(basename "$exe")" >&2; exit 1; }
}

clean() { sed 's/\x1b\[[0-9;]*m//g' "$1" | tr -d '\r'; }

# Two folders of emitted shaders, by name: same, different (bytes), only in one.
compare_emitted() { # dir A dir B
    local a=$1 b=$2
    [ -d "$a" ] && [ -d "$b" ] || { echo "  (one side emitted nothing)"; return; }
    local work; work=$(mktemp -d "$WORK_ROOT/shaderdiff-cmp.XXXXXX")
    for d in "$a" "$b"; do
        find "$d" -name '*.dxil' -type f -printf '%f\n' 2>/dev/null | sort > "$work/$(basename "$d").names"
        ( cd "$d" && find . -name '*.dxil' -type f -exec sha256sum {} + 2>/dev/null ) \
            | sed 's| \./| |' | sort > "$work/$(basename "$d").sha"
    done
    local na nb
    na=$work/$(basename "$a").names; nb=$work/$(basename "$b").names
    local shared only_a only_b same diff
    shared=$(comm -12 "$na" "$nb" | wc -l)
    only_a=$(comm -23 "$na" "$nb" | wc -l)
    only_b=$(comm -13 "$na" "$nb" | wc -l)
    same=$(comm -12 <(sort "$work/$(basename "$a").sha") <(sort "$work/$(basename "$b").sha") | wc -l)
    diff=$((shared - same))
    echo "  emitted      $shared in both, $only_a only in A, $only_b only in B"
    echo "  identical    $same"
    echo "  different    $diff"
    if [ "$diff" -gt 0 ]; then
        echo "  changed (first 10):"
        comm -12 <(sort "$na") <(sort "$nb") > "$work/shared"
        while read -r n; do
            ha=$(grep -m1 "  \./$n\$\|  $n\$" "$work/$(basename "$a").sha" | cut -d' ' -f1 || true)
            hb=$(grep -m1 "  \./$n\$\|  $n\$" "$work/$(basename "$b").sha" | cut -d' ' -f1 || true)
            [ "$ha" = "$hb" ] || echo "    $n"
        done < "$work/shared" | head -10
    fi
}

mode_translate() {
    CORPUS=${1:?usage: --translate <corpus> [<exe B>] [<A env>] [<B env>]}
    local exe_b=${2:-} a_env=${3:-} b_env=${4:-}
    [ -d "$CORPUS" ] || { echo "zx-shader-diff: no corpus at $CORPUS" >&2; exit 64; }
    [ -f "$EXE_A" ] || { echo "zx-shader-diff: no build A at $EXE_A" >&2; exit 64; }
    local work; work=$(mktemp -d "$WORK_ROOT/shaderdiff.XXXXXX")
    mkdir -p "$work/emit-a" "$work/emit-b"
    translate "$EXE_A" "$work/a.txt" $a_env "LARP_EMIT_DUMP=$(wslpath -w "$work/emit-a")"
    local b_txt=$work/b.txt
    if [ -n "$exe_b" ]; then
        [ -f "$exe_b" ] || { echo "zx-shader-diff: no build B at $exe_b" >&2; exit 64; }
        translate "$exe_b" "$b_txt" $b_env "LARP_EMIT_DUMP=$(wslpath -w "$work/emit-b")"
    else
        : > "$b_txt"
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
        local a_notes=$work/a.notes b_notes=$work/b.notes
        (clean "$work/a.txt" | grep -E "^(RT-HOST|[0-9a-f]{16})" | sort > "$a_notes") || true
        (clean "$b_txt" | grep -E "^(RT-HOST|[0-9a-f]{16})" | sort > "$b_notes") || true
        echo "per-shader notes: A $(wc -l <"$a_notes"), B $(wc -l <"$b_notes")"
        echo "  only in A: $(comm -23 "$a_notes" "$b_notes" | wc -l)"
        echo "  only in B: $(comm -13 "$a_notes" "$b_notes" | wc -l)"
        echo
        echo "emitted shaders (what the card is handed)"
        compare_emitted "$work/emit-a" "$work/emit-b"
        echo
        echo "work kept under $work"
    fi
}

mode_dump() {
    local a=${1:?usage: --dump <dir A> <dir B>} b=${2:?usage: --dump <dir A> <dir B>}
    [ -d "$a" ] && [ -d "$b" ] || { echo "zx-shader-diff: need two dump folders" >&2; exit 64; }
    compare_emitted "$a" "$b"
}

case "${1:-}" in
    --translate) shift; mode_translate "$@" ;;
    --dump)      shift; mode_dump "$@" ;;
    -h|--help|"") usage ;;
    *) echo "zx-shader-diff: unknown mode $1" >&2; usage ;;
esac
