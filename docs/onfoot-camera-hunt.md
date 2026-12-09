# The on-foot camera auto-centre — what the static pass found

Question: `LARP_AUTO_CENTER_DELAY_MS` (and `vehicle_auto_center = auto`) holds the
camera for 1.5 s after the last mouse motion **in a vehicle only**. Does the title
have an equivalent auto-centre on foot that we could hook the same way?

## What is known

| | |
|---|---|
| the vehicle call site | `0x1407c5ee1` — `call 0x140b69900` |
| the update it calls | `0x140b69900`, the follow camera's auto-centre update |
| our hook | redirects that one call, and bypasses it while `seat() != Seat::None` |
| the function around the call | starts at `0x1407c5dc0` (MSVC prologue: pushes r15…rbx, `sub rsp, 0x28`), reached through a vtable — **no direct callers** |

## What the scan of the title found

- **`0x140b69900` has exactly one caller in the whole image**: our call site.
  So there is no second, ped-side caller of the same update to redirect. The
  on-foot camera, if it auto-centres at all, does it somewhere else.
- **No RTTI names to aim with.** The image keeps four camera-ish strings
  (`ptxu_CameraEvolution`, `CameraSetting`, `Camera_Move`,
  `EntityInteractionCamera`) and nothing like `camFollowPedCamera`. The engine
  identifies classes by **joaat hashes** (`0x3e9ed27f` for `camGameplayDirector`,
  as our own constants show), so there is no symbol to search for.
- **The gameplay director global** (`0x14099fece8`) is referenced from only four
  places (`0x3ddbf34`, `0x3ddbf40`, `0x5073c10`, `0x5715697`), none of them a
  per-frame ped camera path. The dominant director's global has 14 references,
  spread across setup code.
- The camera code sits in a dense cluster (`0xb68000`–`0xb6c000`, 49 distinct
  call targets). Nothing in it distinguishes a ped auto-centre from the dozens of
  helpers by xref alone; `0xb6a2b0` alone has 94 callers.

## What that means

There is **no cheap second hook**. Either:

1. the on-foot camera has no separable auto-centre — its yaw is part of the ped
   follow camera's own update, which would have to be intercepted wholesale
   (invasive, and risks breaking aim/lock-on behaviour); or
2. it exists as a call inside that update, findable only by reading the ped
   camera code — hours of disassembly with no guarantee it is isolated as
   cleanly as the vehicle one.

## The one experiment worth doing first

Instrument the existing hook: log, per call, the seat and whether a bypass would
apply, then walk around for a minute. Two outcomes:

- the call fires on foot → the only blocker is the `Seat::None` gate, a one-line
  change;
- it never fires on foot → the title uses a different path, and the honest answer
  is "the hold is a vehicle feature" unless we invest in (2).

Cheap, decisive, and it needs one short run rather than a rebuild-and-hope.
