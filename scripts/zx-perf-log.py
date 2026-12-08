#!/usr/bin/env python3
"""Append one measurement to docs/perf-history.md and the site's perf-data.json.

Usage:
    scripts/zx-perf-log.py <log> --build NAME --label TEXT --config TEXT --note TEXT \
        [--scene 720p] [--change TEXT --effect TEXT] [--date YYYY-MM-DD] [--dry-run]

The log may be either tree's format:
    ... larp_gpu::host: 17.0 fps, 58.9 ms/frame (8.6 ms preparing: copies 0.1 ms 0.3 MB;
        1.3 ms on the GPU; 0.1 ms copying back 0.3 MB), 7011 draws/frame
    ...darner_gpu::host: 14.1 fps, 70.9 ms/frame (55.6 preparing: copies 17.6 ms 44.4 MB,
        textures 0.9 ms 4.9 MB; 0.0 on the GPU; 20.2 copying back 1.5 MB), 8683 draws/frame

Only gameplay ticks (draws >= 1000) count, and only the 5 s frame lines.

Two files, one run: the row goes into the markdown table and into
docs/perf-data.json in the launcher repo, which the ZeeX site fetches at
runtime (see the site's docs/perf-data-handoff.md). A row in one file and not
the other is a bug, so both are built in memory before either is written.

The JSON lives in the launcher repo: $ZEEX_LAUNCHER_REPO, or the sibling
directory of this repo, then docs/perf-data.json. Override with --data.
"""
import argparse
import json
import os
import re
import statistics as st
import sys
from datetime import date, datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DOC = ROOT / "docs" / "perf-history.md"
MARK = "<!-- rows added by scripts/zx-perf-log.py go above this line -->"
LAUNCHER = Path(os.environ.get("ZEEX_LAUNCHER_REPO") or ROOT.parent / "ZeeX-Launcher")
DATA = LAUNCHER / "docs" / "perf-data.json"

ANSI = re.compile(r"\x1b\[[0-9;]*m")
FRAME = re.compile(
    r"(\d+\.\d) fps, (\d+\.\d) ms/frame \((?:(\d+\.\d) ms preparing: copies (\d+\.\d) ms (\d+\.\d) MB"
    r"|(\d+\.\d) preparing: copies (\d+\.\d) ms (\d+\.\d) MB, textures [\d.]+ ms [\d.]+ MB)"
    r"; (\d+\.\d)(?: ms)? on the GPU; (\d+\.\d)(?: ms)? copying back (\d+\.\d) MB\), (\d+) draws"
)

SKELETON = {
    "schema": 1,
    "updated": "",
    "rig": "RTX 3060 12 GB · Ryzen 7 9700X · 32 GB @ 5200",
    "method": "Fixed route (Home → across the ocean and back), 2 laps, gameplay ticks only, "
    "medians from the 5 s frame lines.",
    "sceneNote": "Scene 360p → 720p on 2026-12-06; rows are not comparable across it.",
    "rows": [],
    "changes": [],
}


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
        mb = float(g[4] if g[2] is not None else g[7])
        rows.append(
            dict(
                fps=float(g[0]),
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
        maxfps=max(r["fps"] for r in play),
        draws=st.median([r["draws"] for r in play]),
        prep=st.median([r["prep"] for r in play]),
        copies=st.median([r["copies"] for r in play]),
        mb=st.median([r["mb"] for r in play]),
        cb=st.median([r["cb"] for r in play]),
        gpu=st.median([r["gpu"] for r in play]),
        n=len(play),
    )


def data_doc(path, row, change, effect, now):
    if path.exists():
        try:
            doc = json.loads(path.read_text())
        except json.JSONDecodeError as e:
            sys.exit(f"zx-perf-log: {path} is not valid JSON ({e})")
    else:
        doc = dict(SKELETON)
    if doc.get("schema") != 1:
        sys.exit(f"zx-perf-log: {path} has schema {doc.get('schema')!r}; this tool writes 1")
    doc.setdefault("rows", [])
    doc.setdefault("changes", [])
    doc["rows"].append(row)
    doc["rows"].sort(key=lambda r: r["date"])
    if change:
        doc["changes"] = [
            c for c in doc["changes"] if not (c["date"] == row["date"] and c["change"] == change)
        ]
        doc["changes"].append(dict(date=row["date"], change=change, effect=effect or ""))
        doc["changes"].sort(key=lambda c: c["date"])
    doc["updated"] = now
    return doc


def write_pair(pairs):
    """Prepare every file as a .tmp sibling, then rename them all into place.

    Nothing is replaced until every temporary file is on disk, and if a rename
    fails the files already replaced are put back: a row in one file and not the
    other is a bug, so the pair lands together or not at all.
    """
    staged, originals = [], []
    try:
        for path, text in pairs:
            tmp = path.with_name(path.name + ".tmp")
            tmp.write_text(text)
            staged.append((tmp, path))
            originals.append((path, path.read_bytes() if path.exists() else None))
    except OSError as e:
        for tmp, _ in staged:
            tmp.unlink(missing_ok=True)
        sys.exit(f"zx-perf-log: cannot write {e.filename or ''}: {e}")
    done = []
    try:
        for tmp, path in staged:
            tmp.replace(path)
            done.append(path)
    except OSError as e:
        for path, original in originals:
            if path not in done:
                continue
            if original is None:
                path.unlink(missing_ok=True)
            else:
                path.write_bytes(original)
        for tmp, _ in staged:
            tmp.unlink(missing_ok=True)
        sys.exit(f"zx-perf-log: cannot replace {e.filename or ''}: {e}; nothing was written")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("log", type=Path)
    ap.add_argument("--build", required=True)
    ap.add_argument("--label", required=True, help="1–3 words for the chart's x-axis")
    ap.add_argument("--config", required=True, help="e.g. 'S/1080p/quality/30/fg0 (720p scene)'")
    ap.add_argument("--note", required=True)
    ap.add_argument("--scene", default="720p", help="360p / 720p (or a fuller description)")
    ap.add_argument("--change", help="what changed before this row")
    ap.add_argument("--effect", help="what it bought, per the change table")
    ap.add_argument("--date", default=date.today().isoformat())
    ap.add_argument("--data", type=Path, default=DATA)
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
        config=re.sub(r"\s*\(.*\)$", "", a.config),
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
    # The site's fields, in the contract's order. max_fps is the best 5 s gameplay
    # window in the run; low1_fps is 1 % low from p99. No per-frame capture, so no
    # p999/low01.
    site_row = dict(
        date=a.date,
        build=a.build,
        label=a.label,
        config=row["config"],
        scene=a.scene,
        fps=row["fps"],
        max_fps=round(m["maxfps"], 1),
        low1_fps=round(1000.0 / m["p99"], 1),
        low01_fps=None,
        median_ms=row["median_ms"],
        p90_ms=row["p90_ms"],
        p99_ms=row["p99_ms"],
        draws=row["draws"],
        prep_ms=row["prep_ms"],
        copies_ms=row["copies_ms"],
        copies_mb=row["copies_mb"],
        copyback_ms=row["copyback_ms"],
        gpu_ms=row["gpu_ms"],
        note=a.note,
    )

    if a.dry_run:
        print(md)
        print(json.dumps(row))
        print(json.dumps(site_row))
        return

    text = DOC.read_text()
    if MARK not in text:
        sys.exit(f"zx-perf-log: marker missing in {DOC}")
    text = text.replace(MARK, md + "\n\n" + MARK, 1)

    # JSON mirror inside the markdown: insert before the closing bracket of the last block.
    at = text.rfind("```json")
    end = text.find("```", at + 7)
    if at < 0 or end < 0:
        sys.exit(f"zx-perf-log: JSON block missing in {DOC}")
    block = text[at:end].rstrip()
    if block.endswith("]"):
        block = block[:-1].rstrip()
    block += ",\n  " + json.dumps(row) + "\n]\n"
    text = text[:at] + block + text[end:]

    # Both files are complete before either is written, and both land by rename:
    # a row in one file and not the other is a bug, so nothing is replaced until
    # both temporary files are on disk.
    now = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    doc = data_doc(a.data, site_row, a.change, a.effect, now)
    a.data.parent.mkdir(parents=True, exist_ok=True)
    write_pair([
        (a.data, json.dumps(doc, indent=2, ensure_ascii=False) + "\n"),
        (DOC, text),
    ])
    print(md)
    print(f"zx-perf-log: {a.data} now {len(doc['rows'])} rows")


if __name__ == "__main__":
    main()
