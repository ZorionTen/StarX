# Missing textures, green flashes, then a hang — audit

Symptom: after a while textures go black, some flash green, then the game
freezes and the GPU faults (`nvlddmkm` 153, `LiveKernelEvent 141`). It happens at
**stock memory clocks**, on a card that runs KCD2 for hours without a fault, so
the workload is ours to explain.

## Cleared

| suspect | why it is not the cause |
|---|---|
| **format views** (`formatviews.rs`) | one cast pair only, `R32_UINT` → `R9G9B9E5` (42→67), the title's packed lighting. Any other pair comes from the title's own list and, missing that, the view gets a texture of its own and a copy — correct, just slower. It cannot produce garbage. |
| **BC decoding** | we upload BCn compressed and the GPU decodes natively; `larp-gpu` has no CPU decode path that could leave a block half-written. |
| **copy ordering** | the copy queue is waited on (`cardzones::behind`, `Host::copy_send`), so a submission does not sample a copy in flight. |
| **memory clock** | measured `7501 / 7501 MHz` — stock. The crash reproduced at stock. |

## The live suspect: the view heap is smaller than the title asks for

`descriptor/host.rs`:

- the title requests **1 245 184** view slots;
- an NVIDIA host caps a shader-visible heap at **1 000 000** (`PORTABLE_VIEWS`);
- the layer reserves `SINGLES` = 131 072 and `STAGED` = 262 144 for its own
  views, so the title's slots **end at 606 782**;
- every index at or past that reads the **null slot** — a null view sampled
  with a real sampler is black, and on some drivers not black at all.

So on this card the title gets **half** of what it asked for. The warning has been
in every log since the 8th:

```
host view heap: title slots past 606782 read a null slot count=1245184 end=606782
```

The engine does not know whether the title *uses* those slots. It measures:
`DEVICE_WRITES` counts the highest slot a device call wrote and every write at or
past the end, reported once a frame in a **diagnostics** build:

```
title slots device calls wrote, since the start: the highest N
  (the host's title slots end at 606782), M writes at or past that end
```

That single line settles it, and `0x DIAG (ZX).cmd` produces it.

## If it is the heap

Not a bug to fix in the title — a budget to re-cut. The heap cannot exceed
1 000 000 on this host, but the split is ours: halving `STAGED` to 131 072 moves
the title's ceiling from 606 782 to **737 926**, and halving both to
**803 390**. The price is fewer staged views, i.e. slower bulk descriptor
staging — a `prep` cost, measurable with a control lap.

The retail title's own heap is "a little over 1 000 000 views" per the same
comment, so a ceiling around 800 000 is inside its real usage; 606 782 may not be.

## What would still be unexplained

If `M writes at or past that end` comes back **0**, the heap is innocent and the
next step is the finals table: a streamed range whose title bytes changed after
our copy keeps the old bytes (`finals.rs` copies once per generation and does not
re-copy), which shows old content rather than garbage, plus the fenced gap
between a `written()` announcement and the copy that follows it.
