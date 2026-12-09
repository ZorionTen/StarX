# Do analog inputs reach the title?

Short answer: **yes, and the value coming out of the engine is analog** — but how
fine it is depends on which source feeds it, and on this box that is XInput,
because `SDL3.dll` is not beside the engine.

**Confirmed on hardware, 2026-12-09.** With a different pad on the same
XInput-only path (the log still reads `host pads: from XInput`, `SDL3.dll` still
absent), sticks and both triggers respond smoothly in the title. So the 8-bit
trigger of the XInput path is fine in practice; SDL3 is only needed for a
DualShock 4 or DualSense, which XInput cannot see at all.

## The three sources

| source | when | sticks | triggers |
|---|---|---|---|
| SDL3 (`sdl.rs`) | `SDL3.dll` beside `ZX.exe`, or in the folder `LARP_SDL_PATH` names | `SDL_GetGamepadAxis` → `-1.0 ..= 1.0` (`sdl.rs:365`) | `0.0 ..= 1.0` float (`sdl.rs:366`) |
| XInput (`gameinput.rs`) | SDL3 missing, or PlayStation pads off | `SHORT` → full range | `bLeftTrigger / 255.0` (`gameinput.rs:1747`) — **8-bit** |
| PlayStation HID (`playstation.rs`) | `LARP_DUALSENSE=1` (or auto while XInput lists none) | HID report bytes | HID report bytes, plus adaptive triggers |

The title sees `GameInputGamepadState`, whose axes are floats; nothing in the
path rounds them back to buttons. The half-way trigger threshold in `sdl.rs:54`
is only for the edge/keyboard stand-in mapping, not for the value handed to the
title.

## What this machine does today

The last run's log says:

```
WARN gameinput: host pads: from XInput, which sees no DualShock 4 or DualSense:
     SDL3.dll not loaded from …\zx\SDL3.dll (os error 126; LARP_SDL_PATH names its folder)
```

So on this box:

- an Xbox-style pad's sticks arrive with full range, and its **triggers arrive
  in 256 steps** — analog, but coarse compared with the console's own resolution;
- a DualShock 4 or DualSense over Bluetooth/USB is **invisible to XInput** unless
  Steam Input or DS4Windows remaps it, which is the common "my pad does nothing"
  case.

## To get full-resolution analog

1. **SDL3** — drop an x64 `SDL3.dll` in `<game>\zx\` (beside `ZX.exe`), or point
   `LARP_SDL_PATH` at the folder that holds it. The engine picks it up on the next
   start, logs `host pads: from SDL3`, and triggers become floats from 0 to 1,
   with DualSense/DualShock 4 read natively (haptics and adaptive triggers come
   alive too).
2. **PlayStation without SDL** — `LARP_DUALSENSE=1` reads them over raw HID
   beside XInput pads (`playstation.rs:1081`); `LARP_DS_TRIGGERS` and
   `LARP_DS_TRIGGER_RUMBLE` control the adaptive-trigger side.

## How to prove it, rather than trust it

`LARP_INPUT_SCRIPT` replays presses on host slot 0 (`gameinput/script.rs`), and
the per-second frame line carries draw counts, not input — so the honest test is
in the title: pull a trigger slowly and watch how the action ramps. If a
half-pull gives a half effect, the value is analog; if it snaps at the half-way
point, something downstream is thresholding it and the log line above says which
source was feeding it.
