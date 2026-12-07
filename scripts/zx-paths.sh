#!/usr/bin/env bash
# The paths every session ends up looking for. `source scripts/zx-paths.sh`.
# Kept in sync with docs/paths.md — if a path moves, change both.
#
# This is the larpcity tree: `main` is larp, and the Darner tree is the
# `darner-final` tag (rollback binary ZX-darner-final.exe).

REPO=/mnt/d/Projects/StarX
REPO_WIN='D:\Projects\StarX'
LAUNCHER_REPO=/mnt/d/Projects/ZeeX-Launcher
UPSTREAM=/tmp/opencode/dn
ROLLBACK_TAG=darner-final

GAME=/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK
GAME_EXE="$GAME/game_scarlett_master.exe"
# The engine lives in its own folder inside the game, not in the game root: the
# game ships msvcp140.dll 14.29, Windows loads a DLL from the exe's own folder
# first, and larp under 14.29 dies in MSVCP140.dll+0x12f70 (0xc0000005) on the
# first frames. From zx\ it loads System32's 14.51 - the runtime the eval ran on.
# The cwd stays the game folder (the title path is passed; data.rpf is found
# from it).
ENGINE_DIR="$GAME/zx"
ZX="$ENGINE_DIR/ZX.exe"
ZX_DARNER="$GAME/ZX-darner-final.exe"
ZX_PENDING="$ENGINE_DIR/ZX-pending.exe"
ZX_BAK="$ENGINE_DIR/ZX.exe.bak"
ZX_VICTORY="$GAME/ZX-victory-final.exe"
ZLAUNCHER="$GAME/ZLauncher.exe"
LAYOUT="$GAME/layout.json"
BENCH="$GAME/ZZZ - play.cmd"
PLAY="$GAME/PLAY - keep saves.cmd"
TRIAL="$GAME/TEST - zx.cmd"

# The build zx-build.sh and zx-deploy.sh move into place.
LARP_EXE="$REPO/target/release/larp.exe"

LOCALAPPDATA=/mnt/c/Users/ZorionTen/AppData/Local
# %LOCALAPPDATA%\larp: LARP_CACHE_DIR / LARP_DATA_DIR default to cache/ and data/
# under it.
LARP_HOME="$LOCALAPPDATA/larp"
# Per-title: data\<title id>\settings.ini (panel and F1 share it), and its saves.
SETTINGS="$LARP_HOME/data/7952987A/settings.ini"
SAVES="$LARP_HOME/data/7952987A/saves"
CACHE="$LARP_HOME/cache"
LOGS="$LARP_HOME/logs"
CRASHES="$LARP_HOME/data/7952987A/crashes.log"

VICTORY="$LOCALAPPDATA/victory"
GOLDEN="$VICTORY/save-golden"
GOLDEN_PREV="$VICTORY/save-golden.prev-20261206"
ATLAS="$VICTORY/input_icons_kbm.gfx"
# larp reads no bindings.ini (the atlas is built from these); the file is still
# the Darner tree's, used by tools/gfx_input_icons.py when an atlas is rebuilt.
BINDINGS="$LOCALAPPDATA/darner/bindings.ini"

PROMPT_TOOL="$REPO/tools/gfx_input_icons.py"
PROMPT_FONT="$REPO/BarlowCondensed-SemiBold.ttf"
PROMPT_SHEET=/mnt/x/zx-prompts/sheet-custom-FULL.png
PROMPT_OUT=/mnt/x/zx-prompts
PREVIEW=/tmp/opencode/atlas-preview

BENCH_PICTURE="$REPO/scripts/zx-bench-picture.txt"
STAMP=/tmp/opencode/zx/review-stamp

export REPO REPO_WIN LAUNCHER_REPO UPSTREAM ROLLBACK_TAG \
       GAME GAME_EXE ENGINE_DIR ZX ZX_DARNER ZX_PENDING ZX_BAK ZX_VICTORY ZLAUNCHER LAYOUT BENCH PLAY TRIAL \
       LARP_EXE LOCALAPPDATA LARP_HOME SETTINGS SAVES CACHE LOGS CRASHES \
       VICTORY GOLDEN GOLDEN_PREV ATLAS BINDINGS \
       PROMPT_TOOL PROMPT_FONT PROMPT_SHEET PROMPT_OUT PREVIEW BENCH_PICTURE STAMP
