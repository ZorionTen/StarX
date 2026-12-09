# Upstream audit — larpcity `5807999` → `9b3d8db`

Our base is the import commit `dc1a1c3e` ("import upstream larp 5807999 over the
tree", 2026-12-07 14:37 UTC). Upstream's `main` at the time of this audit is
`9b3d8db` (2026-12-08 12:26 UTC, "fix(shader): round a reciprocal that feeds a
rounding correctly so SSR reflections stop resolving in 4x4 squares").

Between the two: **216 commits, 128 files, +12 151 / −1 246**, of which 139 touch
`crates/larp-shader`, `crates/larp-gpu`, `crates/larp-hle` or `apps/larp`.

The point of reading them: our frame is 55.5 ms, of which ~47 ms is the card
executing ~6 800 draws, 7.4 ms preparing and 1.1 ms waiting on the card. Only
commits that cut **GPU work or GPU-visible submission** can move the number; the
rest are maintenance or picture.

## A. Could move the card's 47 ms

| commit | subject | note |
|---|---|---|
| `d964563` | perf(gpu): skip submitting untouched empty command lists to `ExecuteCommandLists` | fewer submissions per frame; the closest thing to a direct frame-time cut in the window |
| `54bf91a` | perf(gpu): deduplicate redundant fixed-function state calls and avoid depth-bounds QI | `draw.rs`, +307/−…: state calls and a query per draw removed, exactly the per-draw tax |
| `0e17413` | perf(gpu): reuse frame interval from the next tick | pacing, not work |
| `fbe7875` | perf(gpu): compact joined ranges in place | allocation churn in the submit path |

**Not in this tree, but released:** `2502e45` perf(shader): opt-in NVIDIA host
float forms (`LARP_HOST_FLOAT`) was merged on 2026-12-07, **reverted in
`b81a203`** for v1.2.5 (patch releases may not change the translator's cache
key, and this one re-keys every program even with the switch off), and
re-applied for **v1.3.0, released 2026-12-09 01:12 UTC** — 33 commits after
`9b3d8db`. So it is testable as soon as the tree moves to v1.3.0, at the cost of
a full retranslation (Cache: FULL) on first start.

## B. Prep only (the 7.4 ms)

| commit | subject |
|---|---|
| `fdb35be` | perf(gpu): reuse buffer object range scratch |
| `3e6c00c` | perf(gpu): deduplicate copyback sources without scratch `Vec` |
| `f9ca48b` | perf(dstorage): retain pending command capacity across submissions |
| `8d824ab` | perf(hle): lock-free drive mask |

These are free to take but cannot move a GPU-bound frame; the ceiling for all of
prep is 7.4 ms and none of these zeroes it.

## C. Picture and correctness

| commit | subject | why |
|---|---|---|
| `9b3d8db` | fix(shader): round a reciprocal that feeds a rounding (SSR reflections) | the title bins SSR rays with `ceil(w * rcp(w / 2))`; one ULP high put them in 4×4 squares. Shader-cache key unchanged, but every shader is retranslated by the new lowering |
| `c5afd02` | Descriptors: a sampler's record in a heap of views becomes a null view | supersedes #665 |
| `6e1c82a` | fix(gpu/queue): held queue waits and signals retain a reference to their fence | stability |
| `9adc437` | fix(gpu): saturate the input element running offset in `elements()` | stability |
| `e94d3ce` | fix(gpu/rt): scan all block records when sizing packed index buffers | RT only |
| `4d6b1c2` | fix(loader): clamp `LARP_STACKS` schedule times so overflow cannot panic | stability |
| `58a733c` | feat(hle): hold the world LOD scale at what `lod_scale` asks | picture |
| `355755b` | feat(audio): add CPU reverb bypass | audio |

## D. Not worth reading

The rest: docs, tests, issue templates, mod handling, launcher-era launcher
changes, and platform fixes that do not apply to this box. `1cfbb4d`
(concurrent publisher's cache file counted as a hit) only matters when two
copies build at once.

## What to do with it

Do not cherry-pick: `crates/larp-shader/src/emit/lower.rs` alone carries
`446ff86`, `00779b8`, `6258c59`, `b81a203` and `9b3d8db` between our base and
HEAD, so a single-commit port of the shader fix does not apply. Re-import the
tree at `9b3d8db` instead, which is what branch `upstream-2026-12-08` does:
the upstream tree over ours, with our eight touched source files re-applied
(`LARP_NO_CONSOLE`, `LARP_AUTO_CENTER_DELAY_MS`, `LARP_REPLACE_STREAMS` + prompt
stand-down, the HLE dstorage addition).

Then one lap, compared against a control lap in the same session, as
`docs/perf-history.md` asks. Expect the number to stay near 55–57 ms: section A
is submission and per-draw state, which is worth a millisecond or two at most on
a frame the card spends 47 ms in.

## Tooling gap found while auditing

`scripts/zx-shader-diff.sh` still points at `crates/victory-shader/examples/translate`,
which does not exist in this tree: offline translation is now the engine's own
`translate` subcommand (`apps/larp/src/translate.rs`, `ZX.exe translate <dir>`),
and its output shape is not the one the script's `harvest` awk expects. So the
script is stale in both halves and cannot be used as-is.

To make offline shader comparison work again it needs:

1. one run with `LARP_SHADER_SAVE=<dir>` to write the corpus
   (`<hash>.<stage>.cdxil` + the host `.dxil` for each) — the only step that
   needs the game, and it stays useful for every later build.
   `scripts/zx-shader-dump.sh` arms that run (it writes
   `%LOCALAPPDATA%\larp\zx-shader-dump.cmd` and launches nothing without
   `--launch`), with its own log because a dumping run is not a measurement;
2. the script rewritten around `larp.exe translate <dir> --list` with the new
   output shape, and pointed at two built binaries rather than two trees'
   examples.


---

# v1.3.0 — released 2026-12-09 01:12 UTC, 33 commits past `9b3d8db`

The batch this audit said to wait for. Importer branch: `upstream-v1.3.0`
(re-import of tag `v1.3.0`, `f2d29fe`; 66 files, +7 106 / −2 717).

## For us specifically (NVIDIA, 32-lane)

| commit | subject | why it matters here |
|---|---|---|
| `#484` re-apply | `LARP_HOST_FLOAT` opt-in NVIDIA float forms | three bits: FMax/FMin, med3 clamp, legacy_mul (`host.rs` logs which are on). Off by default |
| `#2586` | stair-stepped tiled shadow edges on 32-lane NVIDIA (ten shaders as lane pairs) | **picture fix on this card**: 32-lane wave, NVIDIA |
| `#2206` | pass over stale NVIDIA static-sampler blobs with a generation tag | removes a class of stale-blob mismatches |
| `#3838` | Streamline frame generation gets the title's camera again | frame generation is off here; not used |

## Perf

| commit | subject |
|---|---|
| `#3951` | dstorage: archives read about **4× faster**, one file handle per worker |
| `#3986` | descriptor stage tables swept incrementally, outside the submit lock |
| `#3099` + scoping merges | shader cache keys scoped by code features; test-only code and the package version out of the key — fewer needless retranslations |

## Diagnostics (support, not frames)

- `play.log` now opens with the build, the system and the card (`header::print`).
- A crash lists the faulting instruction and the memory at the registers.
- `zip-logs` takes the pipeline notes, `BUILD.txt` and text files from `logs`.

## Cost

**Cache: FULL.** The translator key changed, so the first start on this build
retranslates everything — the same one-time cost as the last sync, and the
reason not to run it twice.
