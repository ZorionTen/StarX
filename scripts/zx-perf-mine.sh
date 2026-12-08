#!/usr/bin/env bash
# zx-perf-mine.sh - read one or more "play" logs and print per-run
# performance medians, the way the frame-rate line and the frame-stats lines
# report them. Read-only: nothing is written, no game is started.
#
#   scripts/zx-perf-mine.sh <play log> [<play log> ...]
#   scripts/zx-perf-mine.sh --json <play log> [...]     (machine-readable)
#   scripts/zx-perf-mine.sh --tsv <play log> [...]      (one row a run, for
#                                                        docs/perf-ab.tsv)
#
# Reads BOTH trees. larp (this tree, `main`) logs its 5 s frame line as
# larp_gpu::host with the same shape but no `textures` group in the
# parenthetical, and it has no 1 s "present budget" line and no "preparing per
# frame" split - so the tables that need those (the 1 s frame times, the
# split/cost table, the lock waits, flushes, the card meter, evictions, uploads)
# print `-` for a larp log. Darner's tables stay for the rollback build.
#
# What is read, and from where (all lines are the engine's own):
#
#   frame ms, draws   larp_gpu::host / darner_gpu::host
#                     "N fps, M ms/frame (...), D draws/frame"
#                     (one line ~5 s: wall-clock average over that window)
#   frame ms p50/p90  darner_gpu::host "present budget: window=... intervals=...",
#                     one line a second; frame time = elapsed_ns / intervals.
#                     The title paces itself to 30 fps (DARNER_FRAME_INTERVAL_US),
#                     so these are the *met* intervals, not the missed ones: use
#                     the 5 s wall-clock line for "fps" and this for shape.
#                     larp prints no such line: its 1 s columns are `-`.
#   preparing split   "preparing per frame, the submitting thread: ..." - the
#                     named fields in the order they are printed. Darner only.
#   copies/GPU/       the same host frame line's parenthetical: copies (the
#   copy-back         CPU-side refreshes), the card, the copy-back. larp's
#                     parenthetical has no `textures` group, so that row is `-`.
#   flushes           "refreshes R in F flushes of TOTAL, K of them known to
#                     copy nothing, S on several threads": R and F are per
#                     frame, TOTAL/K/S are since the start (the cumulative
#                     partition of flushes: copied = TOTAL-K-S). Darner only.
#   lock waits        "the texture queue's lock in the last 5 seconds: ... waited
#                     for X ms ..." and the views' wait in "the pass over
#                     textures picked by index, its rest in the last 5 seconds".
#                     Both are per 5 s window; the table sums them and divides
#                     by the run's 5 s windows (per-5 s figure), as asked.
#   heap twin         "the twin of the title's graphics heap ... per frame"
#   texture uploads   "textures picked by index: N uploaded so far (M MB)" in
#                     the host frame line, differenced against the frames the
#                     "present budget" lines account for between two lines.
#   slot evictions    "textures let go with their slots under pressure", since
#                     the start.
#   card meter        "the card's time per frame by kind of list ..."
#
# Start the capture after the world is live. At the 30 fps cap the menu idles at
# 30 fps too, so a frame line cannot tell the menu from the drive: a log that
# begins at the menu mines menu frames, and its medians describe the menu. The
# table output says this above the first table; --tsv and --json stay silent so
# a harness can parse them.
#
# Medians are the median of the per-line values (one value a frame-rate line),
# so they are the median of ~5 s windows, not of single frames. Percentiles use
# linear interpolation between the two closest ranks (the numpy default
# definition), on the sorted values - deterministic for a given log.
#
# Exit: 0 ok, 64 bad usage, 65 a log with no frame lines.
set -euo pipefail

if ! command -v python3 >/dev/null 2>&1; then
    echo "zx-perf-mine: python3 is needed" >&2
    exit 64
fi

exec python3 - "${@}" <<'PY'
import re, sys, json, signal
signal.signal(signal.SIGPIPE, signal.SIG_DFL)

JSON = "--json" in sys.argv
TSV = "--tsv" in sys.argv
paths = [a for a in sys.argv[1:] if a not in ("--json", "--tsv")]
if not paths:
    print("usage: zx-perf-mine.sh [--json] <play log> [...]", file=sys.stderr)
    sys.exit(64)

TS = r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d+Z)"
# larp writes a coloured log when it has a console (ANSI SGR around the level
# and the target); the figures are the same once the escapes are gone.
RE_ANSI = re.compile(r"\x1b\[[0-9;]*m")

RE_FRAME = re.compile(
    TS + r"\s+INFO\s+(?:darner|larp)_gpu::host:\s*([\d.]+) fps, ([\d.]+) ms/frame \((.*?), ([\d.]+) draws/frame"
)
# Darner's parenthetical: copies, textures, the card, the copy-back.
RE_FRAME_BODY = re.compile(
    r"([\d.]+) preparing: copies ([\d.]+) ms ([\d.]+) MB, textures ([\d.]+) ms ([\d.]+) MB; "
    r"([\d.]+) on the GPU; ([\d.]+) copying back ([\d.]+) MB"
)
# larp's: the same figures without a `textures` group (and with the units
# spelled out after each number).
RE_FRAME_BODY_LARP = re.compile(
    r"([\d.]+) ms preparing: copies ([\d.]+) ms ([\d.]+) MB; "
    r"([\d.]+) ms on the GPU; ([\d.]+) ms copying back ([\d.]+) MB"
)
RE_UPLOADED = re.compile(r"(\d+) uploaded so far \((\d+) MB\), (\d+) waiting")

RE_BUDGET = re.compile(r"present budget: window=\d+ intervals=(\d+) elapsed_ns=(\d+)")

RE_SPLIT = re.compile(
    r"preparing per frame, the submitting thread: ([\d.]+) ms in its submissions: "
    r"([\d.]+) asking the write watch \(([\d.]+) of them finding what to ask\), "
    r"([\d.]+) putting the title's bytes under flights' writes, "
    r"([\d.]+) in the lists' steps \(refreshes ([\d.]+) in ([\d.]+) flushes of (\d+), "
    r"(\d+) of them known to copy nothing, (\d+) on several threads, "
    r"([\d.]+) one at a time in (\d+) before shader writes; copies and fills ([\d.]+), "
    r"the refreshes before copies among them\), ([\d.]+) snapshots, "
    r"([\d.]+) for copies in the card's memory, ([\d.]+) sending the lists.*?; "
    r"ahead of these ([\d.]+) waiting for the submission lock, "
    r"([\d.]+) planning steps done on the card, ([\d.]+) waiting for flights, "
    r"([\d.]+) the heaps' records.*?; at the end ([\d.]+) waiting for the heaps' records; "
    r"after the sending ([\d.]+)"
)

RE_QLOCK = re.compile(
    r"the texture queue's lock in the last 5 seconds: taken (\d+) times .*?; waited for ([\d.]+) ms"
)
RE_VLOCK = re.compile(
    r"waited for locks: the queue's ([\d.]+) ms by the pass \(([\d.]+) ms by other threads\), "
    r"the views' ([\d.]+) ms by the pass \(([\d.]+) ms by other threads\)"
)
RE_TWIN = re.compile(
    r"the twin of the title's graphics heap.*?per frame: ([\d.]+) syncs .*?, (\d+) parts of 4 KiB "
    r"copied \(([\d.]+) MB\), ([\d.]+) ms \(([\d.]+) asking the write watch\)"
)
RE_CARDMETER = re.compile(
    r"the card's time per frame by kind of list .*?: ([\d.]+) ms in the title's (\d+) lists and our "
    r"present copies, ([\d.]+) ms in (\d+) of our lists that bring the card's copies up to date, "
    r"([\d.]+) ms in (\d+) of our compare lists"
)
RE_QUEUE_TAKEN = re.compile(
    r"textures picked by index, the queue: (\d+) slots, (\d+) of them due .*?; since the start: .*?"
    r"(\d+) slots taken out as read through a table"
)
RE_EVICT = re.compile(
    r"textures let go with their slots under pressure.*?since the start: (\d+) textures \(([\d.]+) MB\)"
)

def f(x):
    try: return float(x)
    except (TypeError, ValueError): return None

def med(v):
    v = sorted(x for x in v if x is not None)
    if not v: return None
    n = len(v)
    return v[n // 2] if n % 2 else (v[n // 2 - 1] + v[n // 2]) / 2

def pct(v, p):
    v = sorted(x for x in v if x is not None)
    if not v: return None
    if len(v) == 1: return v[0]
    k = p / 100 * (len(v) - 1)
    lo = int(k); hi = min(lo + 1, len(v) - 1)
    return v[lo] + (v[hi] - v[lo]) * (k - lo)

def mine(path):
    r = {
        "log": path.split("/")[-1],
        "frames5s": [], "fps": [], "ms5s": [], "draws": [],
        "ms1s": [], "split": [], "copies_ms": [], "copies_mb": [],
        "tex_ms": [], "tex_mb": [], "gpu_ms": [], "back_ms": [], "back_mb": [],
        "qlock": [], "vlock": [], "vlock_other": [], "qlock_other": [],
        "twin_mb": [], "twin_ms": [], "card_title": [], "card_sync": [], "card_cmp": [],
        "uploaded": [], "uploaded_mb": [], "waiting": [],
        "flush": None, "evict": None, "queue_slots": None, "queue_due": None,
        "first_ts": None, "last_ts": None,
    }
    frames = 0            # frames from the present-budget lines
    last_up = None        # last "uploaded so far" count/MB and the frames then
    per_frame_uploads = []
    per_frame_upload_mb = []
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        for line in fh:
            if "darner_gpu::" not in line and "larp_gpu::" not in line:
                continue
            line = RE_ANSI.sub("", line)
            m = RE_FRAME.search(line)
            if m:
                r["first_ts"] = r["first_ts"] or m.group(1)
                r["last_ts"] = m.group(1)
                r["fps"].append(f(m.group(2))); r["ms5s"].append(f(m.group(3)))
                r["draws"].append(f(m.group(5)))
                b = RE_FRAME_BODY_LARP.search(m.group(4))
                if b:
                    r["copies_ms"].append(f(b.group(2))); r["copies_mb"].append(f(b.group(3)))
                    r["gpu_ms"].append(f(b.group(4)))
                    r["back_ms"].append(f(b.group(5))); r["back_mb"].append(f(b.group(6)))
                else:
                    b = RE_FRAME_BODY.search(m.group(4))
                    if b:
                        r["copies_ms"].append(f(b.group(2))); r["copies_mb"].append(f(b.group(3)))
                        r["tex_ms"].append(f(b.group(4))); r["tex_mb"].append(f(b.group(5)))
                        r["gpu_ms"].append(f(b.group(6)))
                        r["back_ms"].append(f(b.group(7))); r["back_mb"].append(f(b.group(8)))
                u = RE_UPLOADED.search(line)
                if u:
                    up, mb = int(u.group(1)), int(u.group(2))
                    r["waiting"].append(int(u.group(3)))
                    if last_up is not None and frames > last_up[2] and up >= last_up[0]:
                        df = frames - last_up[2]
                        per_frame_uploads.append((up - last_up[0]) / df)
                        per_frame_upload_mb.append((mb - last_up[1]) / df)
                    last_up = (up, mb, frames)
                continue
            m = RE_BUDGET.search(line)
            if m:
                n, ns = int(m.group(1)), int(m.group(2))
                frames += n
                if n:
                    r["ms1s"].append(ns / 1e6 / n)
                continue
            m = RE_SPLIT.search(line)
            if m:
                g = m.groups()
                r["split"].append({
                    "all": f(g[0]), "ask": f(g[1]), "ask_found": f(g[2]), "put": f(g[3]),
                    "steps": f(g[4]), "refreshes": f(g[5]), "flushes": f(g[6]),
                    "flushes_total": int(g[7]), "known_nothing": int(g[8]),
                    "several": int(g[9]), "one_ms": f(g[10]), "one_n": int(g[11]),
                    "copies_fills": f(g[12]), "snapshots": f(g[13]), "card": f(g[14]),
                    "send": f(g[15]), "sub_lock": f(g[16]), "plan": f(g[17]),
                    "flights": f(g[18]), "heaps": f(g[19]), "heaps_end": f(g[20]),
                    "after": f(g[21]),
                })
                continue
            m = RE_QLOCK.search(line)
            if m:
                r["qlock"].append(f(m.group(2)))
                continue
            m = RE_VLOCK.search(line)
            if m:
                r["vlock"].append(f(m.group(3))); r["vlock_other"].append(f(m.group(4)))
                r["qlock_other"].append(f(m.group(2)))
                continue
            m = RE_TWIN.search(line)
            if m:
                r["twin_mb"].append(f(m.group(3))); r["twin_ms"].append(f(m.group(4)))
                continue
            m = RE_CARDMETER.search(line)
            if m:
                r["card_title"].append(f(m.group(1))); r["card_sync"].append(f(m.group(3)))
                r["card_cmp"].append(f(m.group(5)))
                continue
            m = RE_QUEUE_TAKEN.search(line)
            if m:
                r["queue_slots"] = int(m.group(1)); r["queue_due"] = int(m.group(2))
                continue
            m = RE_EVICT.search(line)
            if m:
                r["evict"] = (int(m.group(1)), f(m.group(2)))
                continue
    # larp prints no 1 s "present budget" line, so there is no frame count to
    # difference the "uploaded so far" figures against (and no upload line).
    r["frames"] = frames or None
    r["upl_per_frame"] = med(per_frame_uploads)
    r["upl_mb_per_frame"] = med(per_frame_upload_mb)
    return r

def g(d, k, p=50):
    return pct(d[k], p)

def play(r, k, p=50):
    """The same percentile over gameplay windows only (draws >= 1000).

    A run log now covers the whole process: the load screen and the menu idle at
    the 30 fps cap, so a median over every 5 s line is a median over two
    populations. Loading windows are not the thing being compared."""
    v = r[k]
    if len(v) == len(r["draws"]):
        v = [v[i] for i, d in enumerate(r["draws"]) if d >= 1000]
    return pct(v, p)

runs = []
for p in paths:
    try:
        r = mine(p)
    except OSError as e:
        print(f"zx-perf-mine: {p}: {e}", file=sys.stderr)
        sys.exit(64)
    if not r["split"] and not r["ms5s"]:
        print(f"zx-perf-mine: {p}: no frame lines (not a play log?)", file=sys.stderr)
        sys.exit(65)
    runs.append(r)

if JSON:
    out = []
    for r in runs:
        o = {k: v for k, v in r.items() if k != "split"}
        o["split_med"] = {k: med([s[k] for s in r["split"]]) for k in r["split"][0]} if r["split"] else {}
        out.append(o)
    print(json.dumps(out, indent=2))
    sys.exit(0)

def q(v, p=50):
    return pct(v, p)

if TSV:
    # One line per run, for docs/perf-ab.tsv: name date median p90 draws
    # copies_ms copies_mb gpu_ms qlock_med vlock_med frames.
    for r in runs:
        name = r["log"].replace("darner-play-", "").replace("larp-play-", "").replace(".log", "")
        cols = [
            name, "", play(r, "ms5s"), play(r, "ms5s", 90), play(r, "draws"),
            play(r, "copies_ms"), play(r, "copies_mb"), play(r, "gpu_ms"),
            play(r, "qlock"), play(r, "vlock"),
            float(r["frames"]) if r["frames"] is not None else None,
        ]
        print("\t".join("-" if c is None else (f"{c:.2f}" if isinstance(c, float) else str(c)) for c in cols))
    sys.exit(0)

def fmt(v, w=6, d=1, dash="-"):
    return dash.rjust(w) if v is None else f"{v:>{w}.{d}f}"

names = [r["log"].replace("darner-play-", "").replace("larp-play-", "").replace(".log", "") for r in runs]
w0 = max([len(n) for n in names] + [len("texture queue ms (med/5 s)")]) + 2
W = max(14, max(len(n) for n in names) + 2)

print()
print("note: a run log covers the whole process. The load screen and the menu idle at")
print("      the 30 fps cap, so every figure is gameplay windows only (draws >= 1000).")
print()
print("PER-RUN SHAPE (5 s wall-clock lines unless said)")
print("run".ljust(w0) + "".join(n.rjust(W) for n in names))
def line(label, vals, d=1, w=W):
    print(label.ljust(w0) + "".join(fmt(v, w, d) for v in vals))
line("median ms/frame", [play(r, "ms5s") for r in runs])
line("p90 ms/frame", [play(r, "ms5s", 90) for r in runs])
line("p99 ms/frame", [play(r, "ms5s", 99) for r in runs])
line("median fps", [play(r, "fps") for r in runs])
line("median draws", [play(r, "draws", 50) for r in runs], d=0)
line("frames (budget)", [float(r["frames"]) if r["frames"] is not None else None for r in runs], d=0)
line("ms/frame 1 s p50", [g(r, "ms1s") for r in runs])
line("ms/frame 1 s p90", [g(r, "ms1s", 90) for r in runs])
line("ms/frame 1 s p99", [g(r, "ms1s", 99) for r in runs])

print()
print("PER-RUN COST (median per frame-rate line, ms unless said)")
print("metric".ljust(w0) + "".join(n.rjust(W) for n in names))
sp = lambda r, k: med([s[k] for s in r["split"]])
line("preparing total", [sp(r, "all") for r in runs])
line("  asking write watch", [sp(r, "ask") for r in runs])
line("  putting title bytes", [sp(r, "put") for r in runs])
line("  lists' steps", [sp(r, "steps") for r in runs])
line("    refreshes ms", [sp(r, "refreshes") for r in runs])
line("    flushes/frame", [sp(r, "flushes") for r in runs], d=1)
line("    copies+fills ms", [sp(r, "copies_fills") for r in runs])
line("  snapshots", [sp(r, "snapshots") for r in runs])
line("  copies in card memory", [sp(r, "card") for r in runs])
line("  sending lists", [sp(r, "send") for r in runs])
line("  wait submission lock", [sp(r, "sub_lock") for r in runs])
line("  plan card steps", [sp(r, "plan") for r in runs])
line("  wait flights", [sp(r, "flights") for r in runs])
line("  heaps' records", [sp(r, "heaps") for r in runs])
line("  heaps' at end", [sp(r, "heaps_end") for r in runs])
line("  after sending", [sp(r, "after") for r in runs])
line("preparing p90", [pct([s["all"] for s in r["split"]], 90) for r in runs])
line("  copies card p90", [pct([s["card"] for s in r["split"]], 90) for r in runs])
line("  copies card max", [max([s["card"] for s in r["split"]]) if r["split"] else None for r in runs])
line("  lists' steps p90", [pct([s["steps"] for s in r["split"]], 90) for r in runs])
line("  after send p90", [pct([s["after"] for s in r["split"]], 90) for r in runs])
line("  flights p90", [pct([s["flights"] for s in r["split"]], 90) for r in runs])
line("  heaps end max", [max([s["heaps_end"] for s in r["split"]]) if r["split"] else None for r in runs])
line("copies (CPU) ms", [play(r, "copies_ms") for r in runs])
line("copies (CPU) MB", [play(r, "copies_mb") for r in runs])
line("textures ms", [play(r, "tex_ms") for r in runs], d=2)
line("textures MB", [play(r, "tex_mb") for r in runs], d=2)
line("GPU ms", [play(r, "gpu_ms") for r in runs])
line("copy-back ms", [play(r, "back_ms") for r in runs])
line("copy-back MB", [play(r, "back_mb") for r in runs], d=2)
line("heap twin MB", [play(r, "twin_mb") for r in runs], d=2)
line("heap twin ms", [play(r, "twin_ms") for r in runs], d=2)
line("textures up/frame", [r["upl_per_frame"] for r in runs], d=2)
line("textures up MB/fr", [r["upl_mb_per_frame"] for r in runs], d=3)
line("texture queue slots", [float(r["queue_slots"]) if r["queue_slots"] is not None else None for r in runs], d=0)
line("txt slots due", [float(r["queue_due"]) if r["queue_due"] is not None else None for r in runs], d=0)

print()
print("LOCK WAITS (the engine prints these per 5 s window)")
print("metric".ljust(w0) + "".join(n.rjust(W) for n in names))
line("texture queue ms (med/5 s)", [med(r["qlock"]) for r in runs], d=2)
line("texture queue ms (run all)", [sum(x for x in r["qlock"] if x is not None) for r in runs], d=1)
line("  by other threads", [med(r["qlock_other"]) for r in runs] if any(r["qlock_other"] for r in runs) else [None] * len(runs), d=2)
line("views ms (med/5 s)", [med(r["vlock"]) for r in runs] if any(r["vlock"] for r in runs) else [None] * len(runs), d=2)
line("views ms (run all)", [sum(x for x in r["vlock"] if x is not None) for r in runs] if any(r["vlock"] for r in runs) else [None] * len(runs), d=1)
line("views by other ms", [med(r["vlock_other"]) for r in runs] if any(r["vlock_other"] for r in runs) else [None] * len(runs), d=2)

print()
print("FLUSHES, since the start (last preparing line of the run)")
print("metric".ljust(w0) + "".join(n.rjust(W) for n in names))
lastf = [r["split"][-1] if r["split"] else None for r in runs]
line("flushes", [float(s["flushes_total"]) if s else None for s in lastf], d=0)
line("known to copy nothing", [float(s["known_nothing"]) if s else None for s in lastf], d=0)
line("on several threads", [float(s["several"]) if s else None for s in lastf], d=0)
line("dropped %", [(100.0 * s["known_nothing"] / s["flushes_total"]) if s and s["flushes_total"] else None for s in lastf], d=1)

print()
print("CARD METER, ms/frame by kind of list (median)")
print("metric".ljust(w0) + "".join(n.rjust(W) for n in names))
line("title lists+present", [g(r, "card_title") for r in runs], d=2)
line("our send lists", [g(r, "card_sync") for r in runs], d=2)
line("our compare lists", [g(r, "card_cmp") for r in runs], d=2)
line("slot evictions (n)", [float(r["evict"][0]) if r["evict"] else None for r in runs], d=0)
line("slot evictions MB", [r["evict"][1] if r["evict"] else None for r in runs], d=1)
print()
PY
