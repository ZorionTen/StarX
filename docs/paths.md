# The paths, in one place

Stop searching for these. `source scripts/zx-paths.sh` in a shell and use the
variables (`$GAME`, `$HOME_D`, `$ATLAS`, …).

## Repositories

| what | path |
|---|---|
| engine source | `/mnt/d/Projects/StarX` (Windows `D:\Projects\StarX`), branch `main` |
| launcher source | `/mnt/d/Projects/ZeeX-Launcher` (Windows `D:\Projects\ZeeX-Launcher`) |
| upstream clone (read-only reference) | `/tmp/opencode/dn` (Gitea `git.gtahub.st/TrustNo1/Darner`) |
| other fork clone (read-only) | `/tmp/opencode/larp` (`github.com/gamingwithhomie/larp`) |

## Game

| what | path |
|---|---|
| game folder | `/mnt/d/Installed_Games/GTA6/GTA6.Xbox.v1.0.2.1-CYBERLEEK` |
| the game itself | `<game>\game_scarlett_master.exe` |
| our engine (deployed) | `<game>\ZX.exe` |
| pending/deployed build | `<game>\ZX-pending.exe`, `<game>\ZX.exe.bak` |
| old victory build (rollback) | `<game>\ZX-victory-final.exe` |
| launcher (portable) | `<game>\ZLauncher.exe` |
| launcher (installer) | `<game>\ZeeX-Launcher-Setup-1.0.3.exe` |
| editable launcher layout | `<game>\layout.json` |
| bench launcher (mirrors golden) | `<game>\ZZZ - play.cmd` |
| normal play launcher | `<game>\PLAY - keep saves.cmd` |
| manual trial launcher | `<game>\TEST - zx.cmd` |

## Our data (`DARNER_HOME`)

| what | path |
|---|---|
| home | `%LOCALAPPDATA%\darner` = `/mnt/c/Users/ZorionTen/AppData/Local/darner` |
| settings file (panel + F1 share it) | `<home>\darner-settings.txt` |
| settings backup after migration | `<home>\darner-settings.txt.before-v*` |
| saves | `<home>\data\7952987A\saves` |
| shader/pipeline cache | `<home>\cache` (pipelines in `cache\pipelines`, `host-pipelines.bin`) |
| play logs | `<home>\logs\darner-play-*.log` |
| crash log | `<home>\data\7952987A\crashes.log` |
| mods (ViceHook, trainers) | `<home>\mods` |
| launcher state | `<home>\launcher.json`, `<home>\game-dir.txt`, `<home>\gh-token.txt` |
| DLSS/FSR files | `<home>\nvidia-sdk` |
| NVIDIA driver cache warning | never `rm -rf` junctions in it |

## Golden saves and old data

| what | path |
|---|---|
| golden save tree (bench mirrors it) | `%LOCALAPPDATA%\victory\save-golden` |
| its backup before the 2026-12-06 capture | `...\victory\save-golden.prev-20261206` |
| old victory home (pre-rebase) | `%LOCALAPPDATA%\victory` (read-only now) |
| bench picture (gate compares it) | `/mnt/d/Projects/StarX/scripts/zx-bench-picture.txt` |
| reviewer stamp | `/tmp/opencode/zx/review-stamp` |

## Prompt atlas

| what | path |
|---|---|
| generator | `/mnt/d/Projects/StarX/tools/gfx_input_icons.py` |
| font | `/mnt/d/Projects/StarX/BarlowCondensed-SemiBold.ttf` |
| bindings (labels come from here) | `/mnt/c/Users/ZorionTen/AppData/Local/darner/bindings.ini` |
| deployed atlas (the game reads this) | `%LOCALAPPDATA%\victory\input_icons_kbm.gfx` |
| older variants | `...\input_icons_kbm.prev.gfx`, `...\.kbdonly.gfx`, `...\.bothwide-prev.gfx` |
| build command | `python3 -I tools/gfx_input_icons.py <game>/data.rpf <out>.gfx --font BarlowCondensed-SemiBold.ttf --bindings <bindings> --sheet` |
| player's design sheet | `/mnt/x/zx-prompts/sheet-custom-FULL.png` |
| extracted icons, previews, scripts | `/mnt/x/zx-prompts/` (`buttons.tsv`, `current/`, `custom/`, `make_custom*.py`) |
| latest atlas + previews | `/tmp/opencode/atlas-preview/` (`sheet.gfx`, `sheet.png`, `sheet-strip.png`) |

## Scripts that matter

| what | path |
|---|---|
| build (halves jobs while a run is up) | `/mnt/d/Projects/StarX/scripts/zx-build.sh` |
| deploy (stages `ZX-pending.exe` if running) | `/mnt/d/Projects/StarX/scripts/zx-deploy.sh` |
| pre-run gate + reviewer stamp | `/mnt/d/Projects/StarX/scripts/zx-arm-check.sh` (`stamp`) |
| frame-phase table from a log | `/mnt/d/Projects/StarX/scripts/zx-phases.sh` |
| log miner (all metrics) | `/mnt/d/Projects/StarX/scripts/zx-perf-mine.sh` |
| one-lap A/B harness | `/mnt/d/Projects/StarX/scripts/zx-ab.sh <candidate>` |
| golden save capture/restore | `/mnt/d/Projects/StarX/scripts/zx-save-reset.sh capture\|restore` |
| shader diff helper | `/mnt/d/Projects/StarX/scripts/zx-shader-diff.sh` |
| shader parts | `/mnt/d/Projects/StarX/tools/zx_shader_parts.py` |
| launcher build | `/mnt/d/Projects/ZeeX-Launcher/package.json` (`npm run dist`) |

## Releases and web

| what | where |
|---|---|
| engine repo / releases | `ZorionTen/StarX` — `https://github.com/ZorionTen/StarX/releases` |
| launcher repo / releases | `ZorionTen/ZeeX-Launcher` — `https://github.com/ZorionTen/ZeeX-Launcher/releases` |
| latest engine release | `v2026.12.06.02-zeex` (`ZX.exe`) |
| latest launcher release | `v1.0.3` (installer + portable) |
| PortWatch stats (CNF) | `https://portwatch-vi.xyz/lab/#stats/cnf` (API `https://portwatch-vi.xyz/api/lab/stats/cnf`) |
| upstream (read-only) | `https://git.gtahub.st/TrustNo1/Darner` |
| other fork (read-only) | `https://github.com/gamingwithhomie/larp` |

## Machine

| what | value |
|---|---|
| GPU | RTX 3060 12 GB, driver 610.88, BAR1 16 384 MiB (ReBAR on) |
| CPU | Ryzen 7 9700X |
| RAM | 32 GB, XMP 5200 MT/s |
| panel | 1080p |
