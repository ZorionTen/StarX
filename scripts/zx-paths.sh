#!/usr/bin/env bash
# The paths every session ends up looking for. `source scripts/zx-paths.sh`.
# Kept in sync with docs/paths.md — if a path moves, change both.

REPO=/mnt/d/Projects/StarX
REPO_WIN='D:\Projects\StarX'
LAUNCHER_REPO=/mnt/d/Projects/ZeeX-Launcher
UPSTREAM=/tmp/opencode/dn

GAME=/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK
GAME_EXE="$GAME/game_scarlett_master.exe"
ZX="$GAME/ZX.exe"
ZX_PENDING="$GAME/ZX-pending.exe"
ZX_BAK="$GAME/ZX.exe.bak"
ZX_VICTORY="$GAME/ZX-victory-final.exe"
ZLAUNCHER="$GAME/ZLauncher.exe"
LAYOUT="$GAME/layout.json"
BENCH="$GAME/ZZZ - play.cmd"
PLAY="$GAME/PLAY - keep saves.cmd"
TRIAL="$GAME/TEST - zx.cmd"

LOCALAPPDATA=/mnt/c/Users/ZorionTen/AppData/Local
HOME_D="$LOCALAPPDATA/darner"
SETTINGS="$HOME_D/darner-settings.txt"
SAVES="$HOME_D/data/7952987A/saves"
CACHE="$HOME_D/cache"
LOGS="$HOME_D/logs"
CRASHES="$HOME_D/data/7952987A/crashes.log"
MODS="$HOME_D/mods"
LAUNCHER_JSON="$HOME_D/launcher.json"

VICTORY="$LOCALAPPDATA/victory"
GOLDEN="$VICTORY/save-golden"
GOLDEN_PREV="$VICTORY/save-golden.prev-20261206"
ATLAS="$VICTORY/input_icons_kbm.gfx"
BINDINGS="$HOME_D/bindings.ini"

PROMPT_TOOL="$REPO/tools/gfx_input_icons.py"
PROMPT_FONT="$REPO/BarlowCondensed-SemiBold.ttf"
PROMPT_SHEET=/mnt/x/zx-prompts/sheet-custom-FULL.png
PROMPT_OUT=/mnt/x/zx-prompts
PREVIEW=/tmp/opencode/atlas-preview

BENCH_PICTURE="$REPO/scripts/zx-bench-picture.txt"
STAMP=/tmp/opencode/zx/review-stamp

export REPO REPO_WIN LAUNCHER_REPO UPSTREAM \
       GAME GAME_EXE ZX ZX_PENDING ZX_BAK ZX_VICTORY ZLAUNCHER LAYOUT BENCH PLAY TRIAL \
       LOCALAPPDATA HOME_D SETTINGS SAVES CACHE LOGS CRASHES MODS LAUNCHER_JSON \
       VICTORY GOLDEN GOLDEN_PREV ATLAS BINDINGS \
       PROMPT_TOOL PROMPT_FONT PROMPT_SHEET PROMPT_OUT PREVIEW BENCH_PICTURE STAMP
