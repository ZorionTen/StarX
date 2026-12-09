# ZeeX

A Windows runtime that plays the Xbox Series build of GTA VI from a copy of the
game you already own. It loads the game's own code, reimplements the console's
system software and translates its shaders for Direct3D 12. No game files are
here, and nothing goes online.

**Download, install and the full performance numbers: [zeex.surge.sh](https://zeex.surge.sh)**

- Downloads — the launcher and the engine build, with the install steps.
- Performance — the measured frame times, per build, on the reference route
  ([zeex.surge.sh/performance.html](https://zeex.surge.sh/performance.html)).

## What it needs

- Your own copy of the Xbox Series package, version **1.0.2.1**, with its files
  readable on disk.
- Windows 10 or 11, x64.
- A Direct3D 12 card with shader model 6.6 and mesh shaders — NVIDIA or AMD.
  DLSS needs an NVIDIA RTX; frame generation is the runtime's own (MVFG), so it
  works without one.
- NVIDIA: set the driver's shader heap for the engine once, which the launcher
  does for you.

## State

Playable in the open world: walking, driving, the phone, the map, the weapon
wheel, saves, keyboard/mouse and pads. The frame is GPU-bound; 55 ms a frame at
the reference settings on an RTX 3060.

## Licence

GPL-3.0-or-later — see [LICENSE](LICENSE). This project is a fork of an
open-source compatibility layer and carries its licence; the source is required
to stay available under the same terms.
