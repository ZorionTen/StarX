#!/usr/bin/env bash
# Gate before every test run: the launcher, the binary, the switches, the saves.
#
# Written after four preventable test runs were spent on mistakes that this
# script would have caught: a launch line left in after an edit (two launches in
# one file), a switch the sweep stripped because it was not in KEPT, a "armed"
# claim that was never written to the file, a candidate binary that kept
# running after a run was reported as finished, and a save tree flattened by a
# restore. Exit code 0 only when every check passes.
set -uo pipefail

GAME=${GAME:-/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK}
REPO=${REPO:-/mnt/d/Projects/StarX}
LAUNCHER=${LAUNCHER:-"$GAME/ZZZ - play.cmd"}
# The golden save tree stays where it was captured; the Darner build keeps its live
# data (saves, settings, logs) under DARNER_HOME, which the launchers set.
VICTORY=${VICTORY_DIR:-/mnt/c/Users/ZorionTen/AppData/Local/victory}
DARNER_HOME=${DARNER_HOME_DIR:-/mnt/c/Users/ZorionTen/AppData/Local/zx-darner}
TASKLIST=/mnt/c/Windows/System32/tasklist.exe
fail=0
bad() { printf '  FAIL %s\n' "$*"; fail=$((fail + 1)); }
ok() { printf '  ok   %s\n' "$*"; }

# `zx-arm-check.sh stamp` writes the stamp the gate looks for; the hash is
# computed in exactly one place, so a manual `sha256sum` cannot disagree with it.
STAMP=${STAMP:-/tmp/opencode/zx/review-stamp}
stamp_hash() { { sha256sum "$LAUNCHER"; sha256sum "$REPO/apps/darner/src/play.rs"; } | sha256sum | cut -d" " -f1; }
if [ "${1:-}" = "stamp" ]; then
    mkdir -p "$(dirname "$STAMP")"; stamp_hash >"$STAMP"; cp "$LAUNCHER" "$STAMP.plain"
    sha256sum "$REPO/apps/darner/src/play.rs" | cut -d' ' -f1 >"$STAMP.play"
    echo "stamped $(cat "$STAMP")"; exit 0
fi

echo "== launcher: $LAUNCHER"
[ -f "$LAUNCHER" ] || { echo "  FAIL missing"; exit 1; }

# 1. Exactly one launch line, and it names a binary that exists.
# A launch line starts with an image name; `taskkill /IM ZX.exe` names one too
# but is a command, so the patterns are anchored to the leading token.
mapfile -t launches < <(grep -nE '^[A-Za-z][A-Za-z0-9._-]*\.exe( .*)?$' "$LAUNCHER")
if [ "${#launches[@]}" -eq 1 ]; then
    ok "one launch line: ${launches[0]#*:}"
else
    bad "${#launches[@]} launch lines (a leftover one runs a second build afterwards):"
    printf '       %s\n' "${launches[@]}"
fi
exe=$(printf '%s\n' "${launches[0]:-}" | sed 's/^[0-9]*://; s/ .*//')
if [ -n "$exe" ] && [ -f "$GAME/$exe" ]; then
    ok "binary $exe: $(stat -c%s "$GAME/$exe") bytes, $(stat -c%y "$GAME/$exe" | cut -c1-16)"
else
    bad "binary '${exe:-none}' is not in the game folder"
fi
# Provenance: a binary older than the newest source file is a stale build, and
# a stale build is indistinguishable from a fresh one by size alone (this caught
# a run where "deployed" printed and the copy had silently failed).
# Examples, tests and benches do not go into the binary: an edit there must not
# force a rebuild (the disassembler and the translate oracle live in examples/).
newest_src=$(find "$REPO/apps" "$REPO/crates" -name '*.rs' \
    -not -path '*/examples/*' -not -path '*/tests/*' -not -path '*/benches/*' \
    -newer "$GAME/$exe" -print -quit 2>/dev/null)
if [ -z "$newest_src" ]; then
    ok "binary is newer than every source file"
else
    bad "binary is older than ${newest_src#"$REPO"/} - rebuild (the run would test old code)"
fi

diag=no
case "$exe" in *diag*) diag=yes;; esac
ok "build: $([ "$diag" = yes ] && echo 'diagnostics (slower: only splits matter)' || echo 'release (numbers comparable)')"

# 2. Every pinned switch appears once, and every DARNER_ set is in KEPT.
#    A launcher pins a switch two ways: `set DARNER_X=v` in the environment, which
#    the sweep keeps only for KEPT names, or `--set DARNER_X=v` on the launch line,
#    which is applied after the sweep and therefore beats darner-settings.txt (the
#    file the F1 menu and the settings panel write). A measured value must be the
#    --set route: a `set` line loses to the file the panel wrote.
pinned_names() {
    { grep -oE '^set "?(DARNER_[A-Z0-9_]+)=' "$1" | sed -E 's/^set "?//; s/=$//'
      grep -oE -- '--set "?(DARNER_[A-Z0-9_]+)=' "$1" | sed -E 's/^--set "?//; s/=$//'
    } | sort
}
# NAME=VALUE for both routes, so two launchers can be compared by what they set,
# not by where they set it. cmd strips one pair of quotes around a `set` argument
# and the launcher strips them around a --set value, so they are stripped here too;
# a quoted value may contain spaces (a path with one), an unquoted one may not.
pinned_values() {
    { grep -oE '^set "DARNER_[A-Z0-9_]+=[^"]*"' "$1" | sed -E 's/^set "//; s/"$//'
      grep -oE '^set DARNER_[A-Z0-9_]+=.*$' "$1" | sed -E 's/^set //'
      grep -oE -- '--set "DARNER_[A-Z0-9_]+=[^"]*"' "$1" | sed -E 's/^--set "//; s/"$//'
      grep -oE -- '--set DARNER_[A-Z0-9_]+=[^ ]*' "$1" | sed -E 's/^--set //'
    } | sort
}
dups=$(pinned_names "$LAUNCHER" | uniq -d)
[ -z "$dups" ] && ok "no switch pinned twice" || bad "pinned twice: $dups"
# Only the KEPT list's own body counts. A name that is a SETTINGS key (a tuple
# in the same file), a menu label or a line of a comment is not kept, and
# grepping the whole file once said it was: the sweep still cleared the switch
# and the launcher's value never ran.
kept=$(sed -n '/^const KEPT:.*= &\[/,/^\];/p' "$REPO/apps/darner/src/play.rs")
if [ -z "$kept" ]; then
    bad "KEPT not found in $REPO/apps/darner/src/play.rs (the anchor is stale: fix the script)"
fi
missing=()
while read -r name; do
    grep -qE "^[[:space:]]*\"$name\"," <<<"$kept" || missing+=("$name")
done < <(grep -oE '^set "?(DARNER_[A-Z0-9_]+)=' "$LAUNCHER" | sed -E 's/^set "?//; s/=$//')
if [ "${#missing[@]}" -eq 0 ] && [ -n "$kept" ]; then
    ok "every switch set is in KEPT"
else
    bad "not in KEPT (the sweep strips these, the value never reaches the code): ${missing[*]:-none}"
fi

# 3. No build of ours left running - a leftover keeps the game up while a run
#    is reported finished.
running=$("$TASKLIST" /FO CSV 2>/dev/null | grep -icE '"(ZX|ZX-[a-z0-9-]+)\.exe"')
[ "$running" -eq 0 ] && ok "nothing of ours is running" || bad "$running ZX* process(es) still running"

# 4. The saves are the frozen tree, so the run starts at the same spot.
if [ -d "$VICTORY/save-golden" ]; then
    g=$(find "$VICTORY/save-golden" -type f | wc -l)
    l=$(find "$DARNER_HOME/data" -path '*saves*' -type f 2>/dev/null | wc -l)
    ok "golden saves: $g files (live: $l, mirrored at launch)"
    find "$VICTORY/save-golden" -mindepth 1 -maxdepth 1 -type d -name '[0-9]*' | grep -q . ||
        bad "golden has no slot directory: capture would restore a flattened tree"
else
    bad "no golden saves: every run starts wherever the last one ended"
fi

# 4b. Every other launcher must carry the same configuration as the armed one,
#     or a "normal play" cmd silently drifts from the measured one (the only
#     difference allowed is what the file names say: the save mirror). The values
#     count, not the route: the armed launcher pins a measurement's values with
#     --set (the file cannot override it) where the play launcher uses `set`.
NORMAL="$GAME/PLAY - keep saves.cmd"
if [ -f "$NORMAL" ]; then
    # An empty TEXTURE_ROOM_PERCENT and an explicit 90 are the same picture: resource.rs
    # parses an unparsable/empty value to None -> 90, so the armed launcher may pin 90
    # where the play launcher leaves the switch empty ("unset" on the environment route).
    norm() { sed -E -e 's/DARNER_SHADER_OPT=[0-9]+/DARNER_SHADER_OPT=N/' -e 's/DARNER_TEXTURE_ROOM_PERCENT=$/DARNER_TEXTURE_ROOM_PERCENT=90/'; }
    a=$(pinned_values "$LAUNCHER" | norm)
    b=$(pinned_values "$NORMAL" | norm)
    if [ "$a" = "$b" ]; then
        ok "PLAY - keep saves.cmd carries the same switches"
    else
        bad "PLAY - keep saves.cmd differs from the armed launcher: $(diff <(printf '%s\n' "$a") <(printf '%s\n' "$b") | head -3 | tr '\n' ' ')"
    fi
fi

# 4c. The picture a code-A/B run is measured under. It cannot be pinned with
#     --set DARNER_MENU_*: play.rs re-derives those from darner-settings.txt
#     after --set, so the file the F1 menu and the panel write decides. The file
#     is checked against scripts/zx-bench-picture.txt (NAME=VALUE must equal the
#     file's last value, !NAME must be absent), one mismatch per line.
PICTURE="$REPO/scripts/zx-bench-picture.txt"
SETTINGS="$DARNER_HOME/darner-settings.txt"
if [ ! -f "$PICTURE" ]; then
    bad "no $PICTURE: the measurement's picture settings are stated nowhere"
elif [ ! -f "$SETTINGS" ]; then
    bad "no $SETTINGS: a measurement would run on the engine's defaults"
else
    declare -A last_value=() named=()
    while IFS= read -r line || [ -n "$line" ]; do
        line=${line%$'\r'}
        case "$line" in ''|'#'*) continue;; esac
        key=${line%%=*}
        case "$line" in *=*) value=${line#*=};; *) value=;; esac
        key=${key#"${key%%[![:space:]]*}"}; key=${key%"${key##*[![:space:]]}"}
        value=${value%"${value##*[![:space:]]}"}
        [ -n "$key" ] || continue
        last_value[$key]=$value
        named[$key]=1
    done <"$SETTINGS"
    mismatch=0
    while IFS= read -r rule || [ -n "$rule" ]; do
        rule=${rule%$'\r'}
        case "$rule" in ''|'#'*) continue;; esac
        rule=${rule%"${rule##*[![:space:]]}"}
        case "$rule" in
        '!'*)
            key=${rule#!}
            if [ -n "${named[$key]:-}" ]; then
                bad "the panel's file names $key (a measurement must not run under it)"
                mismatch=$((mismatch + 1))
            fi
            ;;
        *=*)
            key=${rule%%=*}; want=${rule#*=}
            if [ -z "${named[$key]:-}" ]; then
                bad "$key is $want but the file does not name it"
                mismatch=$((mismatch + 1))
            elif [ "${last_value[$key]}" != "$want" ]; then
                bad "$key is $want but the file has ${last_value[$key]}"
                mismatch=$((mismatch + 1))
            fi
            ;;
        *)
            bad "rule '$rule' is neither NAME=VALUE nor !NAME (fix scripts/zx-bench-picture.txt)"
            mismatch=$((mismatch + 1))
            ;;
        esac
    done <"$PICTURE"
    [ "$mismatch" -eq 0 ] && ok "measurement picture settings match scripts/zx-bench-picture.txt"
fi

# 5. A reviewer pass over the exact launcher that is armed. The stamp is the
#    launcher's hash, written only after a review; any edit invalidates it, so
#    "I armed it without a pass" cannot happen silently again.
STAMP=${STAMP:-/tmp/opencode/zx/review-stamp}
# The launcher alone is not the whole configuration: KEPT and settings() in
# play.rs decide what a launcher value even reaches, so both are hashed (the
# reviewer's note: the stamp must not survive a change to either).
hash=$(stamp_hash)
# A bisect step changes only the mask of DARNER_SHADER_OPT; the review covered
# the procedure, so that one value is allowed to differ from the stamped text.
mask_only() {
    [ -f "$STAMP.plain" ] && [ -f "$STAMP.play" ] || return 1
    # The mask allowance covers the launcher text only: play.rs must still be the
    # one reviewed, or the stamp would survive a change to KEPT/settings().
    [ "$(cat "$STAMP.play")" = "$(sha256sum "$REPO/apps/darner/src/play.rs" | cut -d' ' -f1)" ] || return 1
    local a b
    a=$(sed -E 's/DARNER_SHADER_OPT=[0-9]+/DARNER_SHADER_OPT=N/g' "$STAMP.plain")
    b=$(sed -E 's/DARNER_SHADER_OPT=[0-9]+/DARNER_SHADER_OPT=N/g' "$LAUNCHER")
    [ "$a" = "$b" ]
}
if [ -f "$STAMP" ] && [ "$(cat "$STAMP")" = "$hash" ]; then
    ok "reviewed configuration (stamp matches this launcher)"
elif mask_only; then
    ok "reviewed configuration, only the bisect mask changed since the review"
else
    bad "no reviewer pass for this launcher - run the reviewer, then: sha256sum <launcher> | cut -d' ' -f1 > $STAMP"
fi

echo
[ "$fail" -eq 0 ] && echo "ARMED: all checks passed" || echo "NOT ARMED: $fail check(s) failed"
exit $((fail > 0))
