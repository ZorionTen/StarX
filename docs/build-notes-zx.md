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
