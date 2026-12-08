#!/usr/bin/env python3
"""Append one measurement to docs/perf-history.md (table + JSON mirror).

Usage:
    scripts/zx-perf-log.py <log> --build NAME --config TEXT --note TEXT [--dry-run]

The log may be either tree's format:
    ... larp_gpu::host: 17.0 fps, 58.9 ms/frame (8.6 ms preparing: copies 0.1 ms 0.3 MB;
        1.3 ms on the GPU; 0.1 ms copying back 0.3 MB), 7011 draws/frame
    ...darner_gpu::host: 14.1 fps, 70.9 ms/frame (55.6 preparing: copies 17.6 ms 44.4 MB,
        textures 0.9 ms 4.9 MB; 0.0 on the GPU; 20.2 copying back 1.5 MB), 8683 draws/frame

Only gameplay ticks (draws >= 1000) count, and only the 5 s frame lines.
"""
import argparse
import json
import re

ANSI = re.compile(r"\x1b\[[0-9;]*m")
import statistics as st
import sys
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DOC = ROOT / "docs" / "perf-history.md"
MARK = "<!-- rows added by scripts/zx-perf-log.sh go above this line -->"

FRAME = re.compile(
    r"(\d+\.\d) fps, (\d+\.\d) ms/frame \((?:(\d+\.\d) ms preparing: copies (\d+\.\d) ms (\d+\.\d) MB"
    r"|(\d+\.\d) preparing: copies (\d+\.\d) ms (\d+\.\d) MB, textures [\d.]+ ms [\d.]+ MB)"
    r"; (\d+\.\d)(?: ms)? on the GPU; (\d+\.\d)(?: ms)? copying back (\d+\.\d) MB\), (\d+) draws"
)


def q(values, p):
    values = sorted(values)
    if not values:
        return float("nan")
    k = (len(values) - 1) * p
    f = int(k)
    c = min(f + 1, len(values) - 1)
    return values[f] + (values[c] - values[f]) * (k - f)


def mine(log):
    rows = []
    for line in log.open(encoding="utf-8", errors="replace"):
        m = FRAME.search(ANSI.sub("", line))
        if not m:
            continue
        g = m.groups()
        prep = float(g[2] if g[2] is not None else g[5])
        copies = float(g[3] if g[3] is not None else g[6])
        mb = float(g[4] if g[4] is not None else g[7])
        rows.append(
            dict(
                ms=float(g[1]),
                prep=prep,
                copies=copies,
                mb=mb,
                gpu=float(g[8]),
                cb=float(g[9]),
                draws=int(g[11]),
            )
        )
    play = [r for r in rows if r["draws"] >= 1000]
    if not play:
        sys.exit(f"zx-perf-log: no gameplay frame lines in {log} (still loading?)")
    ms = [r["ms"] for r in play]
    return dict(
        median=st.median(ms),
        p90=q(ms, 0.90),
        p99=q(ms, 0.99),
        draws=st.median([r["draws"] for r in play]),
        prep=st.median([r["prep"] for r in play]),
        copies=st.median([r["copies"] for r in play]),
        mb=st.median([r["mb"] for r in play]),
        cb=st.median([r["cb"] for r in play]),
        gpu=st.median([r["gpu"] for r in play]),
        n=len(play),
    )


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("log", type=Path)
    ap.add_argument("--build", required=True)
    ap.add_argument("--config", required=True, help="e.g. 'S/1080p/quality/30/fg0 (720p scene)'")
    ap.add_argument("--note", required=True)
    ap.add_argument("--date", default=date.today().isoformat())
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()

    m = mine(a.log)
    fps = 1000.0 / m["median"]
    md = (
        f"| {a.date} | {a.build} | {a.config} | {m['median']:.1f} | {fps:.1f} | "
        f"{m['p90']:.1f} | {m['p99']:.1f} | {m['draws']:.0f} | {m['prep']:.1f} | "
        f"{m['copies']:.1f} | {m['mb']:.1f} | {m['cb']:.1f} | {m['gpu']:.1f} | {a.note} |"
    )
    row = dict(
        date=a.date,
        build=a.build,
        config=a.config,
        median_ms=round(m["median"], 1),
        fps=round(fps, 1),
        p90_ms=round(m["p90"], 1),
        p99_ms=round(m["p99"], 1),
        draws=int(round(m["draws"])),
        prep_ms=round(m["prep"], 1),
        copies_ms=round(m["copies"], 1),
        copies_mb=round(m["mb"], 1),
        copyback_ms=round(m["cb"], 1),
        gpu_ms=round(m["gpu"], 1),
    )
    if a.dry_run:
        print(md)
        print(json.dumps(row))
        return

    text = DOC.read_text()
    if MARK not in text:
        sys.exit(f"zx-perf-log: marker missing in {DOC}")
    text = text.replace(MARK, md + "\n\n" + MARK, 1)

    # JSON mirror: insert before the closing bracket of the last fenced block.
    at = text.rfind("```json")
    end = text.find("```", at + 7)
    if at < 0 or end < 0:
        sys.exit(f"zx-perf-log: JSON block missing in {DOC}")
    block = text[at:end].rstrip()
    if block.endswith("]"):
        block = block[:-1].rstrip()
    block += ",\n  " + json.dumps(row) + "\n]\n"
    text = text[:at] + block + text[end:]
    DOC.write_text(text)
    print(md)


if __name__ == "__main__":
    main()
