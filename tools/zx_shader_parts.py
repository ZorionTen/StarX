#!/usr/bin/env python3
"""Compare two translators' output for the same console shaders, part by part.

The whole-file diff said 3681 of 3909 shaders differ, which is useless: the
merge touched nearly every program. A DXIL container is a set of named parts
(signatures, PSV0, the bitcode), so the useful question per shader is *which
part* changed. A signature or PSV change is a binding/stride/interpolation
difference (what a renderer sees), while a bitcode-only change is instruction
selection.

Usage: zx_shader_parts.py <pre-dir> <main-dir> [name ...]
where each dir holds `<hash>.<stage>.offline.dxil` files.
"""
import sys
import os
import struct
import hashlib

PARTS = {b"DXIL", b"ISG1", b"OSG1", b"PSG1", b"PSV0", b"STAT", b"RDEF", b"SFI0", b"HASH", b"ILDN", b"ILDB", b"ISGN", b"OSGN", b"PSGN", b"DXBC"}


def parts(data):
    """{fourcc: bytes} for a DXBC/DXIL container, {} if it is not one."""
    if len(data) < 32 or data[:4] != b"DXBC":
        return {}
    total, count = struct.unpack_from("<II", data, 24)
    if count > 64 or 32 + 4 * count > len(data):
        return {}
    out = {}
    for i in range(count):
        off = struct.unpack_from("<I", data, 32 + 4 * i)[0]
        if off + 8 > len(data):
            continue
        fourcc = data[off:off + 4]
        size = struct.unpack_from("<I", data, off + 4)[0]
        body = data[off + 8:off + 8 + size]
        out[fourcc.decode("latin1")] = body
    return out


def name_of(fourcc):
    return fourcc if fourcc in ("DXIL", "PSV0", "ISG1", "OSG1", "PSG1", "STAT") else fourcc


def digest(b):
    return hashlib.blake2b(b, digest_size=6).hexdigest()


def summary(files, tag):
    rows = {}
    for f in files:
        data = open(f, "rb").read()
        p = parts(data)
        rows[f] = (p, digest(data))
    return rows


def main():
    pre_dir, main_dir = sys.argv[1], sys.argv[2]
    wanted = sys.argv[3:]
    pre = {f[:-len(".offline.dxil")]: os.path.join(pre_dir, f)
           for f in os.listdir(pre_dir) if f.endswith(".offline.dxil")}
    man = {f[:-len(".offline.dxil")]: os.path.join(main_dir, f)
           for f in os.listdir(main_dir) if f.endswith(".offline.dxil")}
    stems = sorted(set(pre) & set(man))
    if wanted:
        stems = [s for s in stems if s in wanted or s.split(".")[0] in wanted]
    tally = {}
    for stem in stems:
        a, b = open(pre[stem], "rb").read(), open(man[stem], "rb").read()
        pa, pb = parts(a), parts(b)
        if not pa or not pb:
            continue
        changed = sorted(k for k in set(pa) | set(pb) if digest(pa.get(k, b"")) != digest(pb.get(k, b"")))
        absent = sorted(set(pa) ^ set(pb))
        key = ",".join(changed) or "none"
        tally[key] = tally.get(key, 0) + 1
        if wanted and changed:
            print(f"{stem:44} parts changed: {key}" + (f"  (only in one: {','.join(absent)})" if absent else ""))
    print(f"\n{len(stems)} shaders compared")
    for key, n in sorted(tally.items(), key=lambda kv: -kv[1]):
        print(f"  {n:5}  {key}")


if __name__ == "__main__":
    main()
