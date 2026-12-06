# Port plan: the graphics heap as a fed card buffer (`heapfeed`)

Sources read: `/tmp/opencode/larp/crates/larp-gpu/src/{heapfeed,shadow,watch,host,staging}.rs`,
`/tmp/opencode/larp/apps/larp/src/heap_events.rs`, `/tmp/opencode/larp/crates/larp-game/src/hooks.rs`,
`/mnt/d/Projects/StarX/crates/darner-gpu/src/{heap_twin,shadow,titlewrite,watch,host,port,memory}.rs`,
`host/send.rs`, `crates/darner-game/src/lib.rs`, `apps/darner/src/run.rs`, `docs/perf-2026-12-06.md`,
`docs/findings.md`. Nothing built, nothing run, no source touched. Same title build on both sides
(blake3 `b99f876b…` — `larp-game/src/hooks.rs:1276`, `darner-game/src/lib.rs:119`), so tables transfer as data.

## 1. What `heapfeed` is, in our words

| | theirs (`larp-gpu`) |
|---|---|
| The buffer | one `DEFAULT`-heap buffer the size of the heap's title buffer, 64 KiB-rounded, **no CPU mapping** (`shadow.rs:1851-1872`, `host.rs:14094` `uav_buffer_in_heap(Pool::FedHeap)`); VRAM only, one `Shadow` for the whole 174 MB (`heapfeed.rs:198-204`) |
| Filled whole once | `fill` (`heapfeed.rs:366-419`) copies `[start,end)` from title memory through upload memory; registration order is deliberate — `FED.set` then `RANGE` (408-410) so a caller that finds the range finds the copy |
| Announcements | title-side detours in `apps/larp/src/heap_events.rs` (17 functions, 1494-1568) turn title calls into byte ranges and call `heapfeed::written(at,len,Event)` (187, 254, 443, 454, 481, 554, 743, 819, 836, 1197, 1222, 1477): cache write-back, frame-heap flip, transient release/kick/retired-at-enqueue, material constants, record pool, view instance lists, plus `layer_wrote` for our own writes (566) |
| The copy | `written` cuts to the heap and around `cards_own`, takes the bytes **at once on the caller's thread** into a staging piece (`Feed::queue` 328-348, `staging.rs:24-30`), and queues `Queued{...}` (189-195) |
| Ordering | ahead of submission *n*, `heapfeed::send` (1631-1667) hands the queue to `Host::copy_send` (`host.rs:6759`) on the copy queue; the submission's queue then waits: `Host::behind_copies` (`host.rs:6919`), called at 9564-9569; batched form at 6502-6516. Copy class `Heap` (`host.rs:211`) |
| Never copied back | nothing compares, nothing fetches: `Shadow::writes_stay` (`shadow.rs:1950-1957`), `gpu_writes` for a fed copy only holds it (`2014-2018`), `owned()` is false for it (`1848`) |
| Card-only ranges | `cards_own` (576-587): announcement bytes there are **refused and counted**, never a copy destination; fed from the flip hook (`heap_events.rs:246-272`), which in the table is heap 4 only (`hooks.rs:1002` `cards: [usize; 1]`) |
| Invariants relied on | (1) the heap is one reservation that stays reserved (`take` 303-307); (2) every CPU write is announced before a submission that reads it — the whole premise; (3) nothing on the CPU reads what shaders wrote there (`shadow.rs:1952`); (4) card-only ranges are exactly heap 4's buffers; (5) the transient pool's still-recording pages are excluded from the flip check (249-256, 638-643); (6) take-then-queue is one lock section, so a later copy holds later bytes (206-233); (7) upload memory is made with the lock released and the range recomputed under it (206-214, 500-557); (8) the runtime's views show the whole heap, else `feeding` refuses (129-150) |

Two discrepancies worth carrying: the module doc says frame heaps **4 and 5** are `cards_own` (`heapfeed.rs:16-17`)
while the table's `cards` is heap 4 alone and heap 5 is *announced* by `view_finish` (`hooks.rs:1000-1001`);
and the kernel-write path tells textures only, never the feed (`watch.rs:1151-1157` `write_told`), so a
title `ReadFile` into the heap would be unannounced.

## 2. What we already have

| | ours (`darner-gpu`) |
|---|---|
| `DARNER_HEAP_TWIN` | 174 MB `GPU_UPLOAD` heap, **CPU-mapped**, made when the title reserves the heap (`heap_twin.rs:167-229`, `lib.rs:251-254`, `apps/darner/src/run.rs:842`; layout `0xb90_0000`−`0xb0_0000`, `darner-game/src/lib.rs:184`). Title buffers are placed at their real offsets in it (`heap_twin.rs:632-643`, `port.rs:209-212`), one `Shadow::placed` each (`shadow.rs:8193-8210`) |
| The fill | *not* whole, *not* announced: the kernel write watch, 2 MiB chunks, 4 KiB parts, asked before each submission (`heap_twin.rs:290-312`, `434-463`, `496-515`; `host.rs:11575-11576`), with an ahead thread (`heap_twin.rs:336-362`) and “covered” short-circuiting (`274-285`) |
| What it costs | `writes_after`/`parts_written` (`watch.rs:2406-2417`, `90`), then `memcpy` into the mapped buffer (`heap_twin.rs:510`) — 6.2 MB / 0.31 ms at 720p; 9.2 MB / 0.57 ms in `docs/perf-2026-12-06.md:71-72,142` |
| Refresh | a placed copy in the twin returns at the first line (`shadow.rs:8230-8234`); `gpu_writes` writes title memory's truth where the card wrote (`8574`) |
| Title writes beside guards | `titlewrite` (`titlewrite.rs:85-101`, `200-227`, `325-389`) — guards only; the twin is kernel-watched, so this path never touches it (`guards_any`, `watch.rs:3392`) |
| Our writes | announced to ourselves: `heap_twin::ours` (`heap_twin.rs:266-270`, `host.rs:15640`), `wrote_through` (`519-523`, `host.rs:17124-17126`) |
| Copy queue | **no equivalent.** Our buffer sends are recorded inside the submission (`host/send.rs:1-20`, `Host::card_record` `host.rs:9781`); the only `COPY` queue is a synchronous helper for tile mappings (`host.rs:494-560`). No `copy_send`, no `behind_copies`, no `CopyClass` |
| Announcements | **no equivalent.** Our HLE implements `XMemGetWriteWatch`/`XMemResetWriteWatch` and `kernel_writing` (`watch.rs:5319`) for file reads, but no `frameheap_flip`, no `xmem_cache_writeback_range`, no transient-page hooks (`crates/darner-hle/src/modules/xmem.rs:5060+` export list). `heap_twin::Layout` carries only total/prefix/kind |

**Match:** both keep title memory as the CPU's truth, both place title buffers at their real offsets, both
refuse to copy back what shaders wrote in the heap, both let one buffer answer many title buffers.
**Different:** they build the buffer *after* the title has filled it and then only carry announced ranges;
we build it empty at reservation and diff the kernel journal every submission. They never ask the kernel;
we never learn what the title did.

**The deciding question.** Replacing the watch with announcements is **not** one swap inside `heap_twin`. It is
two different ports:
* inside `heap_twin` (mapped twin kept): announcements replace `sync`'s *discovery*; `shadow` is untouched,
  because a placed copy already skips refresh (`shadow.rs:8230-8234`) and already never returns bytes
  (`heap_twin.rs:38-39`, assumption 3). Cost: a staging snapshot + a memcpy at submission.
* into `shadow` (their design, card-only buffer): a new copy kind whose truth is not title memory, bound as a
  whole-heap raw view (`descriptor/host.rs:1101`, `draw.rs:591` `copy_holding`), with title copies into it
  carried on the card (`list.rs:1100-1112`), plus a copy queue. That changes `shadow` **for the heap class
  only** — mirrors, windows, buffer objects and textures keep today's contract — but it is a contract change,
  not a local edit, and it needs the host machinery we do not have.

The first port is testable in a boot; the second is a milestone, not a slice.

## 3. Slices

**Dependency, before any slice: `DARNER_HEAPFEED=1` requires `DARNER_HEAP_TWIN=1`.** The
port is a change *inside* the twin (slice C writes into `t.mapped`, which only exists with
it). Warn and downgrade the way `DARNER_CBV_ALIGN` does (`heap_twin.rs:538-541`), and say so
in the log, so a run with `HEAP_TWIN=0, HEAPFEED=1` cannot look like a silent no-op.

Each slice is behind `DARNER_HEAPFEED=1` (read once, like `DARNER_HEAP_TWIN`, `heap_twin.rs:57-60`), with
`DARNER_HEAPFEED=0` = today's twin.

**A — the table and a headless verifier (no runtime change).**
Changes: `darner-game/src/lib.rs` `KnownBuild` gains a `HeapEvents` field (the shape of
`larp-game/src/hooks.rs:802-1005`, values from 1799-…, the 17 `Function{rva,entry,rip_relative}` rows read off
`heap_events.rs:1494-1568`); a verifier in `apps/darner` beside `inspect`, checking each `entry` at its `rva`
in a read-only image, reusing the shape of `darner-loader/src/cbv_align.rs:65-83,170` (`there`, `install`).
Fallback: absent table → switch does nothing. **Green, without a run:** all 17 entries match byte for byte;
a unit test that every entry is ≥5 bytes and no two rows overlap.

**B — hear the announcements, change nothing.**
Changes: new `darner-gpu/src/heapfeed.rs` mirroring `hooked/on/written/cards_own/transient_pool/flipped`
(`heapfeed.rs:117-158`, `484-587`, `608-620`) with a `Feed{model, cards_own, queued}` and a `LARP_HEAP_CHECK`
analog (`634-707`, `1276-1377`); `heap_twin` exposes the 4 KiB parts `sync` copied so the feed can compare.
No writes. **Green:** over a boot and a save load, every 4 KiB part `sync` copied is covered by an announcement
that arrived *before* the copy; the check prints 0 unannounced parts outside `cards_own` and the transient pool.
This is the go/no-go for the whole idea and it cannot corrupt a picture.

**C — announcements write into the mapped twin.**
Changes: `written` snapshots the range into a staging arena at announcement time (their `Feed::queue`,
`328-348`); at submission, before `ExecuteCommandLists`, `heap_twin` memcpies the queue into `t.mapped` instead
of, or in addition to, `sync` (`heap_twin.rs:290-312`). `cards_own` ranges are skipped (`outside`, `455-468`).
Fallback: `sync` still runs and its copy is counted; anything the feed did not cover takes the old path.
**Green:** the check stays at 0 and the “sync copied” count falls to 0 for fed chunks; a unit test of
`outside()` and of “announcement after flip, before submission, wins over an older one” (their `stated`,
`1201-1226`).

**D — retire `sync` for the twin.**
Changes: `heap_twin::sync` becomes a check-mode comparison under `DARNER_HEAP_SYNC=check`, then the copy is
deleted; `STATS` (`126`, `589-607`) gains announced/queued/skipped counters like `COUNTS` (`282-291`).
**Green:** one lap, check at 0, `heap twin ms` down, picture unchanged.

**E — optional, only if D pays off: the card-only buffer** (their `Plan::Fed`/`fed_for`,
`shadow.rs:4285-4300`, `4407-4441`; `copy_send`/`behind_copies`, `host.rs:6759`, `6919`; the staging arena
`staging.rs`). Do not plan further than “a spike behind a second switch”.

## 4. Correctness risks and the check for each

| Risk | Why it bites here | The check |
|---|---|---|
| Stale reads (a list reads bytes the title wrote after the announcement) | announcements are the only source; a missed hook is silent | their `Reads::note/check` (`heapfeed.rs:941-986`) and `compare` (`1276-1377`) at every submission; `Follow` (`1125-1263`) names the announcement that later covered the range, before or after the flight landed. Ours: the same comparison in slice B, counted per part |
| The card's own writes | announcing title memory over heap 4 destroys frame data (bytes the card alone wrote) | their `cards_own` refusal and `REFUSED` counts (`282-291`, `534-542`); the check's `in_own` byte count (`650`, `676`). Ours: the same, plus a visual list around frame heap 4's consumers |
| Readbacks | a fed range must never enter the copy-back path | `writes_stay` (`shadow.rs:1952`); ours: assert no readback/fetch plan targets a twin range (`host/card_steps.rs` flight-back paths), counted |
| Aliasing | their typed-view workaround shows the copy's bytes through buffers from later lines of one heap with no aliasing barrier (`shadow.rs:1888-1943`) | not a risk for us — we place each title buffer at its real offset (`heap_twin.rs:632-643`) — but two placements over one twin range would be: the `inplace`/residency ledger already counts placements (`port.rs:154-186`) |
| Texture uploads that write the heap | an upload that bypasses the announcement leaves the card stale | their `texevents::ours` inside `watch::our_write` (`watch.rs:1169-1190`); ours: `watch::wrote` calls (`host.rs:17127`, `22608`, `22664`, `22745`) must each reach the feed; the check counts a `Layer`-style event |
| The title writing through an alias | our own writes into title memory are invisible to the watch's journal only if they go through our view | `layer_wrote` (`heapfeed.rs:566-571`, called from `watch.rs:1190`, `queue.rs:938`); ours already: `heap_twin::ours`, `wrote_through` — gaps to close: `titlewrite::put/store` (guards only, so no twin), `queue` fence writes, `port::copied` (`host.rs:17118-17127`) |
| Save/load, file reads into the heap | the kernel writes those bytes; their `write_told` does not tell the feed (`watch.rs:1151-1157`) | ours: `watch::kernel_writing` (`5319`, from `modules/files.rs:1331`) must announce too; test by loading a save on the fixed route and watching the check |
| Device removal on a bad command | a copy destination outside the buffer is a TDR, not an exception | clamp and validate every `(a,b)` before queueing (their `510`, `holds` `428-431`); `tdr.rs`, `host::dred_on` (`host.rs:3902`), `dred_faults` (`3926`) name the command if one slips |
| Torn reads from writing the mapped twin mid-flight | announcements come from title threads while earlier submissions still run | do **not** store into `t.mapped` on the announcer's thread: snapshot at announcement, store on the submitting thread (slice C). This keeps their freshness order without their copy queue |

## 5. Performance: what the ceiling is

Our measured lines (720p, the run that prompted this: copies 4.2 ms median / 98.8 peak; asking the write
watch 3.6; refreshes 4.6; heap twin 6.2 MB, 0.31 ms — not in the repo) against the 1080p+ run in
`docs/perf-2026-12-06.md:38-45,71-72,142`: copies in card memory **5.0 ms** median (max 90.9), asking the
write watch **4.0**, refreshes **5.7**, heap twin **9.2 MB / 0.57 ms**; `docs/findings.md:297-303` at 4K:
copies 6.5-7.0, asking 4.2-4.7, refresh 15.0-16.7.

* The whole of the heap twin line (0.31-0.57 ms, of which 0.18 ms is the kernel asking) is what announcement
  driving can delete, because with the twin already present the heap is *already* guard-free and
  refresh-free. That is the ceiling of the cheap port: **≲0.6 ms of a 54 ms frame**.
* It cannot touch: copies in the card's memory for non-heap copies (4.2-5.0 ms), the non-heap refreshes
  (4.6-5.7 at 1080p), copy-back, the queue and views' locks, or GPU time.
* The faithful port adds one more win the cheap one cannot: their buffer is `DEFAULT` VRAM, ours is 174 MB of
  `GPU_UPLOAD` (resizable-BAR address space, CPU-mapped, `heap_twin.rs:187-192`). Same VRAM, less BAR pressure,
  and the 6-9 MB of CPU stores per frame become a DMA the copy queue runs while the CPU prepares — but still
  over the same bus. Expect a fraction of a millisecond, not a frame.
* Their FAQ claim (`docs/faq.md:9`: “no page guards, no byte-by-byte CPU diffing, no readbacks”) is true but is
  a claim about the heap only, and the repo publishes no per-frame MB or ms for it — hence §7.

## 6. Milestones

| # | What | Stop / go |
|---|---|---|
| M0 | this plan reviewed; pick cheap (inside `heap_twin`) or faithful (`shadow` + copy queue) | go if the ≤0.6 ms ceiling is worth the hooks, or if the ordering argument (no WC stores, no kernel journal) is the real motive |
| M1 | slice A | go if all 17 entries verify on our image; stop if the table needs offsets the build does not have |
| M2 | slice B (hear only) | go if 0 unannounced parts over a 60 s boot + save load; stop after two debug sessions on unexplained parts |
| M3 | slices C+D, short boot and one fixed-route lap | go if the check stays 0 and the visual list (heap 4 consumers, HUD, instance lists) is clean |
| M4 | A/B `DARNER_HEAPFEED=0/1`, same save, same route, 3 runs each, `docs/perf-ab.tsv` columns | go if `heap twin ms` → ~0 and the median does not regress; abandon if the win is <0.2 ms **and** no ordering benefit is visible |
| M5 | soak 30-60 min incl. save/load, fast travel, alt-tab | go if no device removal, no check lines, flat memory; abandon on any unattributable differing byte |
| M6 | slice E only if M4/M5 justify the `shadow` contract change | — |

## 7. Open questions (theirs, not ours)

1. `cards_own` covers heap 4 in the table (`hooks.rs:1002`) but the module doc says 4 **and** 5
   (`heapfeed.rs:16-17`) — which is the design, and was 5 in `cards` once?
2. How many MB/frame do announcements carry, per `Event`? `line` (`1476-1530`) prints it; no run is published.
   Needed to know whether feeding copies less than our 6-9 MB of 4 KiB parts.
3. Does `LARP_HEAP_CHECK=1` report differences in practice, and which `Follow` outcome dominates
   (`outcome`, `1104-1112`)? That is the only public evidence the announcements are complete.
4. Is a kernel `ReadFile` into the heap possible for this title? `write_told` (`watch.rs:1151-1157`) tells
   textures only; if it happens, the feed is stale and nothing says so.
5. `fill` reads 174 MB on the first ask — what did it cost in the runs, and did it ever fall back to
   “its buffers have host copies of their own” (`refused`, `154-158`)?
6. `staging`'s 16 MB arena / 4 MB own-buffer cut (`staging.rs:24-30`) — tuned for this writer or the buffer
   objects'?

Only a run answers: our heap's share of the 3.6-4.3 ms “asking the write watch”; whether announced bytes per
frame are below 6.2-9.2 MB; whether our write-combined stores or the journal dominate the 0.31-0.57 ms; and
whether every writer in *our* build is among the 17 detours.
