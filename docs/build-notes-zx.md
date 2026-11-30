# ZX build notes (private)

## Naming rule (important)
The NVIDIA driver keeps its compiled-pipeline cache **per program path**. A broken
or experimental build run under a given exe name poisons the driver cache for that
path (symptom: 0x8007000E pipeline OOM failures on every launch, dead ~2 fps /
500 ms ticks even after the layer's own caches are cleared).

Rule: **each toolchain experiment runs under a fresh exe name.** Current good name:
`ZX2.exe` (MSVC, release). `ZX.exe` is burnt (gnu cross-build experiment, 2026-11-29).

## Build
- WSL: `cargo build --release -p victory` (toolchain pinned 1.98.1, msvc target via
  Windows-hosted builds) — cross x86_64-pc-windows-gnu **does not work** for this
  codebase: D3D12 pipeline creation OOMs en masse (2,848 failures) and the frame
  loop deadlocks at 500 ms ticks. Keep the MSVC path.
- Deploy: `cp target/release/ZX.exe  D:\...\GTA6.Xbox.v1.0.2.1-CYBERLEEK\ZX2.exe`

## Data caches (two trees, both matter)
- `%LOCALAPPDATA%\victory\cache`      (lowercase: translated images, shaders)
- `%LOCALAPPDATA%\VIctory\cache`      (capital: pipelines) — miss this one and
  poisoning survives the cleanup.

## Settings gotcha
The launcher's menu state ignores the `victory-settings.txt` DLSS line at launch
(file says performance, launcher applied quality twice). Set DLSS in the F1 menu,
not the file.

## Known-follow-ups
- #2436 (filed): MNK=1 makes the physical pad invisible; regression vs 2026.11.28.03.
- Borrow candidates: Kelvaroq submission/sync patches (CPU wall ~30-40 ms preparing),
  victory-fork meshlet culling; perf data contributed to #2415.

---

# 2026-11-30 / 12-01 — the sync wall measured, and three experiments

Machine: RTX 3060 12 GB, Ryzen 7 9700X (8C/16T, one CCD, uniform L3), 1080p.
Series S profile, DLSS performance, mips 1024/512. Dense scene = traffic and
pedestrians. Every number below is a diagnostics build unless said otherwise.

## How a diagnostic run is made

```
cargo build --profile diag -p victory --features diagnostics      # target/diag/ZX.exe
set VICTORY_LOG=info
set VICTORY_TIMELINE=180+240+300+360,45,<folder>\TL.json          # from-second+from-second..., frames, file
set VICTORY_TIMELINE_STALL=25
```
- `<file>` alone: one recording, `VICTORY_TIMELINE_AT` (60 s default),
  `VICTORY_TIMELINE_FRAMES` (3 default, clamped 1..60). `a+b+c,45,file` makes one
  file per window, named `file.180.json`, `file.240.json`, …
- `VICTORY_TIMELINE_AT` counts from **process start**, and loading takes >2 min
  here, so windows must start at 180 s or later.
- What it wraps (16 imports, `victory-gpu/src/timeline/hooks.rs`):
  `WaitForSingleObject(Ex)`, `Sleep(Ex)`, `SetEvent`, `ReleaseSemaphore/Mutex`,
  `Enter/LeaveCriticalSection`, `Acquire/ReleaseSRWLock*`, `WaitOnAddress`,
  `WakeByAddress*`, condvar wait/wake, `WaitForMultipleObjects`, `GetWriteWatch`,
  `VirtualProtect/Alloc/Free/Query`, `ReadProcessMemory`, `_Mtx_lock/unlock`.
  Plus stack samples of the title's threads.
- Output: `<file>` (Chrome trace) and `<file>.txt` (summary). Sections of the
  text, in order: per-frame cause chains, chain over all frames, by thread,
  oldest-first chain, the card, threads running/waiting, spans per frame,
  waits ≥50 µs (who/what/who ended them), list calls ≥50 µs.
- **Gotcha that cost a run**: `play.rs`'s stale-switch sweep clears every
  `VICTORY_*` not in `KEPT`, so the timeline never began. The instrumentation
  switches are now in `KEPT` (`20de1091`, `8d84c832`, `5cb2f090`).

## Measurement 1 — where the wall is

60 frames of the dense scene, 5664 ms → 94.4 ms a frame, 853,885 events.

- **Every thread ran 3–15 ms of the 94.4 ms frame and waited 78–91 ms.**
  One or two threads work at a time; the rest are parked.
- Wait kinds: `WaitForSingleObject` 73 rows, `WaitOnAddress` 73, `Sleep` 4.
  **Zero CriticalSection, zero SRWLock rows** — the XMem page-guard locks and the
  SRW/CS fast paths I suspected are *not* on the path. That hypothesis is dead.
- `woken, not running yet`: in 60/60 frames, 221 ms total (3.7 ms a frame).
- Card: running submissions 13 ms a frame, **idle 29 ms between them** → the GPU
  is not the limiter.
- Longest single gaps in the whole recording: `submit: the sweep` 100.7, 76.4 and
  48.0 ms; single `streaming: a request` 199 ms.

So the wall is a **convoy**: the frame is serialized and everything else waits on
it, with periodic full-pipeline stalls on top.

## Measurement 2 — the sweep (found, and half-cured)

`Host::sweep_every_ms` (`host.rs:15602`): every 15,000 ms normally, **every
1,500 ms while memory is pressed** (residency thresholds or card use at the
texture room line). Pressed is the normal state here, so the sweep came every
1.0–1.5 s, and each one **settles every flight in the air first** — the code's own
words: *"That settle stood the submitting thread until the card had run all it was
given."*

`VICTORY_SWEEP_AHEAD=1` runs the sweep with flights in the air instead:

| | off (`175030`) | on (`182350`) |
|---|---|---|
| frame median | 82.4 ms | 78.1 ms |
| frame p90 | 105.7 | 106.2 |
| frame **max** | **327.6** | **156.4** |

Scenes differ run to run, so read the median as noise — **the tail halved**, which
is what the switch is for. Keep it.

## Measurement 3 — the copy composition (`VICTORY_CALL_STATS=1`)

`copystat` prints the ten ranges the bridge moves most bytes of, per second.

- **One allocation dominates: `0x1dcd0000+0xae00000` = 174 MB, `memory 0x40000`
  (MEM_MAPPED), copied 12.7× per frame, ~7.6 ms of the 27–34 ms copy time.**
- Everything else is diffuse: dozens of ranges at 0.00–0.6 ms each, the largest
  other being a 64 MB `MEM_PRIVATE` block at 62 MB/frame.
- **Read `MB/frame` in this log as nominal, not physical**: 12.7 × 174 MB = 2.3 GB
  a frame, impossible at 7.6 ms. The counter attributes the whole allocation while
  only dirty pieces move. Use it to identify *which* allocation, not how many bytes.
- Frame line, dense scene: `copies` **59 MB at 27 ms → ~2.2 GB/s**. PCIe 4.0 x16 is
  ~20 GB/s, so the copy is **CPU-bound staging**, not bandwidth. Halving the bytes
  would barely help.
- `textures` is 23–38 MB of that. One session uploaded **16.9 GB** of texture data,
  placed 4.97M slots, passed over 370k unmapped → slot/material churn worth a look.
- **`copying back`: 1.2–1.5 MB costing 18–19 ms, every frame, every scene.** Not
  bandwidth (15 MB/s), not load-dependent: a fixed round trip.

## Experiment — `VICTORY_RELAY_COPY=1`: no effect, dropped

The fetch of read-back pieces rides the draw queue by default and is then waited
for (`relay_card_back`, `host.rs:7843-7898`). The switch moves it to the copy
queue. Measured: **copy-back 18.0 → 18.5 ms median.** No change, so the wait is
not the draw queue's depth — the copy queue has its own backlog (the texture
uploads above) plus the round trip. Line removed from the launcher.

## What this leaves, in order of value

1. **Copy-back, 18–19 ms a frame** — the only *fixed*, scene-independent cost we
   own. No cross-frame deferral exists today: the results the title reads are
   produced and published inside the frame that made them (`host.rs:8083-8108`),
   and a title read blocks on `relay_wait(WHY_READ)` / `settle`. Deferring the
   read-back one frame is the candidate change.
2. **The 12.7×/frame copy of that 174 MB mapped heap** — first candidate range
   class for placed/BAR memory, i.e. the first slice of the direct-memory
   architecture, chosen because it is measured rather than guessed.
3. **Texture slot churn** (16.9 GB uploaded, 370k unmapped passes) — a policy fix,
   not an architecture change.
4. **The convoy itself** — 90 of 94 ms parked with 221 ms of "woken, not running
   yet" across 60 frames. Layer workers and title threads share all 16 LPs; the
   process is never placed (`no larger cache on a part of 16 logical processors`),
   so `VICTORY_CACHE_CORES` does nothing on this CPU. An SMT-sibling split (title
   on the first thread of each core, layer on the siblings) is the experiment.

## Direct memory: why the staging cost is the argument

81 MB in 33 ms is 2.4 GB/s — 8× below PCIe. The cost is per byte *on the CPU*
(memcpy + page-guard bookkeeping), so no amount of batching, mip capping or
thread pinning removes it. Moving the title's memory into GPU-visible pages from
birth removes the staging *and* the copy-back by construction. Against a 78 ms
dense frame: staging 27 + copy-back 18 = 45 ms of the 78, i.e. that is the
difference between ~13 fps and ~30 fps in the same scene.

## Crash seen twice

`a host command list did not close (0x80070057)` — 2026-11-30 22:14 (diag build)
and 2026-12-01 00:05 (release build, `SWEEP_AHEAD` + `RELAY_COPY`), both about 11
minutes into play, both immediately after a dense stretch. Not attributable to a
single switch. Next occurrence: run with `VICTORY_D3D12_DEBUG=1`, which names the
offending command.
