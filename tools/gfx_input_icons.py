"""Build a keyboard/mouse replacement for the title's `input_icons` prompt movie.

The retail movie (GFX v42, 28148 bytes; in this build a zlib stream in `data.rpf` at
293433344) exports one sprite per pad glyph, `platform_xbsx.input_icons.Main_Button_<n>`,
n = 4..39, 58, 59, on a 64x64 px canvas, plus AS3 classes for them (DoABC) and a frame
label. This tool keeps every tag of that movie except the art (DefineShape3 and
DefineSprite), and replaces each exported sprite's layers with keyboard or mouse art
drawn to the geometry of Leonida's approved icon set (its gen_keys.mjs): rounded
keycaps with a 10 px black border, Barlow Condensed SemiBold lettering, 6 px round
strokes. Strokes are SWF line styles, whose caps and joins are round as in the SVGs.

Which key each prompt shows comes from the stand-in pad of victory-hle's gameinput.rs
(`BUTTONS`), which is what the title's gamepad emulation presses. `--bindings` reads the
player's own `bindings.ini` instead (lines `Name = key, key`, `#` comments, names
case-insensitive) and labels each prompt with the first key bound to that pad control:

    glyph -> pad control -> ini name
    4..7   D-pad up/down/left/right     DpadUp/DpadDown/DpadLeft/DpadRight
    12..15 left stick up/down/left/right MoveUp/MoveDown/MoveLeft/MoveRight
    16     left stick click             LS
    25     right stick click            RS
    30..33 A B X Y                      A B X Y
    34..37 LB LT RB RT                  LB LT RB RT
    38, 39 Menu, View                   Menu, View

Composites (8..11, 17..24, 26..29, 58, 59) are derived from those single directions
where that is unambiguous (17 = the MoveUp/Left/Down/Right letters, 10 = the DpadUp and
DpadDown marks) and otherwise keep the stand-in art. A name missing from the file, or a
key without art, falls back to the stand-in art for that glyph with a `note:` line.

`--both` puts both devices in one prompt. The retail art is replaced exactly as in the
default mode, and each sprite draws two characters in its 64x64 slot: a pad badge at
x 1..27 (a circle with A/B/X/Y, pills for the bumpers and triggers, bars for Menu, panes
for View, arrows for the D-pad, a ring with arrows and a centre dot for the sticks) and
the keyboard/mouse art fitted into x 29..63 x 56, both vertically centred. Shapes are
global in a SWF, so every distinct badge and every distinct key cap is written once and
placed by each sprite that needs it (`shared shapes:` in the summary). If the composed
movie passes `--size`, `--both` narrows the key box 34 -> 32 -> 30, then drops the
shoulder letters, then the stick centre dots, printing each attempt's size.

`--both-wide` is `--both` at the size the prompt row can actually take. The title's stage
is 1920x1080 and a row advances 64 units per prompt, but that slot is not a clip: art
wider than 64 units is drawn and simply overlaps the neighbouring prompt's text, and the
row leaves 33 units before a slot and 50 after it. So `--both-wide` keeps the badge at the
slot's left edge (canvas x 0..36, 1.38x the `--both` badge, so its letters, stroke widths,
ring radii and mark sizes all scale with the box) and fits the key art into x 40..94
(54 wide) x 56 tall, both vertically centred. That uses the 30 spare units after the slot
and none of the 33 before it, so nothing is drawn at negative x. The summary prints the
canvas span of one sprite and the minimum x over every emitted shape's bounds. If the
composed movie passes `--size`, the key box ladders 54 -> 50 -> 46 and then the badge
36 -> 32, printing each attempt's size.

`--both-diagonal` is `--both` as a slot-safe diagonal. A list prompt's label begins at
the slot's own right edge, x 64, not after the spare units, and one sprite serves both
list and action prompts, so x 64 is a hard ceiling for every sprite: nothing is drawn at
x >= 62. The badge's box is the slot's upper-left 22x22 (x 0..22, y 1..23, a circle of
r 11 at (11,12)) and the key art's box its lower-right 42x42 (x 20..62, y 21..63). The
boxes overlap in x 20..22 and y 21..23, but the badge's ink there lies outside its circle
(at y 22 the r 11 circle spans x 6.4..15.6), so the two shapes stay apart; the badge's
rightmost ink below y 21 is checked against the key's leftmost ink at that height. If the
composed movie passes `--size`, the key box ladders 42 -> 40 -> 38 and then the badge
22 -> 20, then the shoulder letters and centre dots drop, printing each attempt's size.

`--both-tile` is one tile per prompt instead of a badge beside a keycap: a single white
54x54 rounded square (radius 10, 2.5 px black outline) at x 0..54, y 5..59, wholly inside
the slot and 10 units clear of the x 64 label edge. The pad control is a short
abbreviation in the tile's top-left (`A B X Y`, `LB RB LT RT`, `LS RS`, `DP`, `MENU`,
`VIEW`; from `TILE_LABEL`, a table over the glyph number, not the artwork), 13 px Barlow
at baseline (5.5, 19.7); `MENU` and `VIEW` use 11 px so the four letters still fit. The
bound key's art is fitted without its own keycap into a 28x28 box in the tile's
bottom-right (right edge 48.5, bottom 53.5, both 3 units inside the outline's ink),
centred in that box: letters, words fitted to the width, the mouse and arrow strokes, and
stroke marks for Shift, Ctrl, Alt, Enter, Backspace and Space (the font has none of those
symbols; `symbol_art` uses a glyph when the font has it). Like the other composed modes
the shapes are shared, and if the movie passes `--size` the key box ladders 28 -> 26 -> 24
with the abbreviation 13 -> 12 -> 11. It draws no badge, so the shoulder-letter and
centre-dot steps of `--both` have nothing to drop.

`--sheet` is the player's design sheet: one white rounded tile per prompt, 60x60 at
x 1..61, y 1..61, so its own ink ends 3 units short of the x 64 a list prompt's label
starts at. The pad glyph is drawn large in its retail colours (grey sticks with L/R,
the D-pad plate and cross, green A, red B, blue X, yellow Y, grey bumper and trigger
pills, bars for Menu, panes for View, a grey mouse) and the bound key over it in
magenta #FF00CC, at the sheet's corner for that prompt: letters, words (TAB, ESC,
SPACE), the mouse and arrow strokes, the Shift mark and the space bar. The D-pad cells
(4-11) carry no key. `SHEET` is that sheet as data -- the pad, its box centre and size,
and the list of keys and their boxes, cell by cell. Shapes are shared as in the other
composed modes, and if the movie passes `--size` the key box ladders 28 -> 26 -> 24,
then the pad 34 -> 32 -> 30, then the tile's outline thins to 1.8, printing each
attempt's size. `--sheet-mono` re-authors the same layout in two colours (pad grey, key
white) so the price of the palette can be measured.

The result is written next to its input and is the user's own derived file; it never
belongs in the repository (it carries the retail movie's AS3 bytecode).

Usage:
    python -I tools/gfx_input_icons.py <data.rpf> <out.gfx> --font <BarlowCondensed-SemiBold.ttf>
                                       [--offset 293433344] [--size 28148]
                                       [--bindings <bindings.ini>]
                                       [--both | --both-wide | --both-diagonal | --both-tile]
                                       [--sheet [--sheet-mono]]

`--font` is a copy of your own: Barlow Condensed SemiBold (SIL Open Font License), not in
this repository. Any font that has the letters, digits and words used below works; the
keycap sizes are measured against this one.

`--size` pads the movie to the retail length so it fills the title's buffer exactly;
the GFX header declares that length and the padding follows the End tag. A movie larger
than that is an error, because the stream replacement refuses to serve it.
"""
import argparse
import math
import re
import struct
import sys
import zlib

RETAIL_OFFSET = 293433344
RETAIL_SIZE = 28148
CANVAS = 64.0          # px, the retail glyph canvas
SOURCE_H = 192.0       # px, the approved icons' height
K = CANVAS / SOURCE_H  # approved px -> canvas px
TW = 20.0              # twips per px

# Pad glyph number -> icon. Numbers are the retail exports; what each shows was read off
# the retail art (4-11 D-pad, 12-20 left stick, 21-29 right stick, 30-33 A B X Y,
# 34-37 LB LT RB RT, 38 Menu, 39 View, 58/59 stick rotation). Keys follow the stand-in
# pad of victory-hle's gameinput.rs: Y is Tab, View is V, the mouse is the right stick
# (looking around; I/J/K/L too) and drives menus (A, B, D-pad steps).
BUTTONS = {
    4: "up", 5: "down", 6: "left", 7: "right",
    8: "arrows", 9: "arrows", 10: "updown", 11: "leftright",
    12: "w", 13: "s", 14: "a", 15: "d", 16: "f",
    17: "wasd", 18: "ws", 19: "ad", 20: "wasd",
    21: "mouse_up", 22: "mouse_down", 23: "mouse_left", 24: "mouse_right",
    25: "h", 26: "mouse", 27: "mouse_updown", 28: "mouse_leftright", 29: "mouse",
    30: "enter", 31: "backspace", 32: "x", 33: "tab",
    34: "q", 35: "e", 36: "z", 37: "c",
    38: "esc", 39: "v",
    58: "wasd", 59: "mouse",
}

# What each prompt glyph is on the retail pad; the summary prints this as `pad=`.
PAD_NAME = {
    4: "D-pad up", 5: "D-pad down", 6: "D-pad left", 7: "D-pad right",
    8: "D-pad all", 9: "D-pad all", 10: "D-pad up/down", 11: "D-pad left/right",
    12: "left stick up", 13: "left stick down", 14: "left stick left", 15: "left stick right",
    16: "left stick click", 17: "left stick all", 18: "left stick up/down",
    19: "left stick left/right", 20: "left stick all",
    21: "right stick up", 22: "right stick down", 23: "right stick left", 24: "right stick right",
    25: "right stick click", 26: "right stick", 27: "right stick up/down",
    28: "right stick left/right", 29: "right stick",
    30: "A", 31: "B", 32: "X", 33: "Y", 34: "LB", 35: "LT", 36: "RB", 37: "RT",
    38: "Menu", 39: "View", 58: "left stick rotate", 59: "right stick",
}

# --both-tile: the pad control's abbreviation for the tile's top-left. It follows the
# glyph number, not the art, so every prompt gets one: the D-pad cross and its halves
# are all "DP" as the player asked, the sticks and their clicks "LS"/"RS", the composites
# included (they are pad gestures, not keys).
TILE_LABEL = {}
for _n in range(4, 12):
    TILE_LABEL[_n] = "DP"                  # D-pad: directions, cross, up/down, left/right
for _n in list(range(12, 21)) + [58]:
    TILE_LABEL[_n] = "LS"                  # left stick: directions, click, all, pairs
for _n in list(range(21, 30)) + [59]:
    TILE_LABEL[_n] = "RS"                  # right stick, same
TILE_LABEL.update({30: "A", 31: "B", 32: "X", 33: "Y",
                   34: "LB", 35: "LT", 36: "RB", 37: "RT", 38: "MENU", 39: "VIEW"})
del _n

# glyph -> ini name of the one control it shows
GLYPH_BIND = {
    4: "DpadUp", 5: "DpadDown", 6: "DpadLeft", 7: "DpadRight",
    12: "MoveUp", 13: "MoveDown", 14: "MoveLeft", 15: "MoveRight",
    16: "LS", 25: "RS",
    30: "A", 31: "B", 32: "X", 33: "Y", 34: "LB", 35: "LT", 36: "RB", 37: "RT",
    38: "Menu", 39: "View",
}

# composite glyphs -> the single directions whose keys they stand for, in reading order
COMBOS = {
    8: ("DpadUp", "DpadLeft", "DpadDown", "DpadRight"),
    9: ("DpadUp", "DpadLeft", "DpadDown", "DpadRight"),
    10: ("DpadUp", "DpadDown"),
    11: ("DpadLeft", "DpadRight"),
    17: ("MoveUp", "MoveLeft", "MoveDown", "MoveRight"),
    18: ("MoveUp", "MoveDown"),
    19: ("MoveLeft", "MoveRight"),
    20: ("MoveUp", "MoveLeft", "MoveDown", "MoveRight"),
    58: ("MoveUp", "MoveLeft", "MoveDown", "MoveRight"),
}
PAIR_COMBOS = {10, 11}  # two keys shown side by side, "A/D" rather than "AD"

BLACK = (0, 0, 0, 255)
WHITE = (255, 255, 255, 255)


# --- TrueType -----------------------------------------------------------------------

class Font:
    def __init__(self, path):
        d = self.d = open(path, "rb").read()
        n = struct.unpack_from(">H", d, 4)[0]
        self.t = {}
        for i in range(n):
            tag, _, off, ln = struct.unpack_from(">4sIII", d, 12 + i * 16)
            self.t[tag.decode("latin1")] = off
        head = self.t["head"]
        self.upm = struct.unpack_from(">H", d, head + 18)[0]
        self.long_loca = struct.unpack_from(">h", d, head + 50)[0] != 0
        hhea = self.t["hhea"]
        self.ascender, self.descender = struct.unpack_from(">hh", d, hhea + 4)
        self.n_hmetrics = struct.unpack_from(">H", d, hhea + 34)[0]
        self.cmap = self._cmap()

    def _cmap(self):
        d, base = self.d, self.t["cmap"]
        for i in range(struct.unpack_from(">H", d, base + 2)[0]):
            pid, eid, off = struct.unpack_from(">HHI", d, base + 4 + i * 8)
            if (pid, eid) in ((3, 1), (0, 3), (0, 4)) and struct.unpack_from(">H", d, base + off)[0] == 4:
                return base + off
        raise SystemExit("font has no Unicode format-4 cmap")

    def glyph(self, ch):
        d, sub = self.d, self.cmap
        seg2 = struct.unpack_from(">H", d, sub + 6)[0]
        n = seg2 // 2
        ends = struct.unpack_from(">%dH" % n, d, sub + 14)
        starts = struct.unpack_from(">%dH" % n, d, sub + 16 + seg2)
        deltas = struct.unpack_from(">%dh" % n, d, sub + 16 + 2 * seg2)
        ranges = struct.unpack_from(">%dH" % n, d, sub + 16 + 3 * seg2)
        c = ord(ch)
        for i in range(n):
            if c <= ends[i]:
                if c < starts[i]:
                    break
                if ranges[i] == 0:
                    return (c + deltas[i]) & 0xFFFF
                g = struct.unpack_from(">H", d, sub + 16 + 3 * seg2 + 2 * i + ranges[i] + 2 * (c - starts[i]))[0]
                return (g + deltas[i]) & 0xFFFF if g else 0
        raise SystemExit("font lacks %r" % ch)

    def advance(self, gid):
        hm = self.t["hmtx"]
        i = min(gid, self.n_hmetrics - 1)
        return struct.unpack_from(">H", self.d, hm + 4 * i)[0]

    def contours(self, gid):
        """[[(x, y, on_curve)]] in font units, y up."""
        d, loca, glyf = self.d, self.t["loca"], self.t["glyf"]
        if self.long_loca:
            a, b = struct.unpack_from(">II", d, loca + 4 * gid)
        else:
            a, b = (v * 2 for v in struct.unpack_from(">HH", d, loca + 2 * gid))
        if a == b:
            return []
        off = glyf + a
        n = struct.unpack_from(">h", d, off)[0]
        if n < 0:
            raise SystemExit("composite glyph %d is not supported" % gid)
        ends = struct.unpack_from(">%dH" % n, d, off + 10)
        p = off + 10 + 2 * n
        count = ends[-1] + 1
        p += 2 + struct.unpack_from(">H", d, p)[0]
        flags = []
        while len(flags) < count:
            f = d[p]
            p += 1
            flags.append(f)
            if f & 8:
                flags.extend([f] * d[p])
                p += 1
        coords = []
        for short, same in ((2, 16), (4, 32)):
            v, vals = 0, []
            for f in flags[:count]:
                if f & short:
                    v += d[p] if f & same else -d[p]
                    p += 1
                elif not f & same:
                    v += struct.unpack_from(">h", d, p)[0]
                    p += 2
                vals.append(v)
            coords.append(vals)
        out, s = [], 0
        for e in ends:
            out.append([(coords[0][i], coords[1][i], bool(flags[i] & 1)) for i in range(s, e + 1)])
            s = e + 1
        return out


# --- geometry: contours are (start, [("L", p) | ("Q", ctrl, p)]) in canvas px ------------

def arc(cx, cy, r, a0, a1):
    """Quadratic segments for a circular arc, angles in degrees, y down."""
    n = max(1, int(math.ceil(abs(a1 - a0) / 45.0)))
    step = (a1 - a0) / n
    edges = []
    for i in range(n):
        t0 = math.radians(a0 + step * i)
        t1 = math.radians(a0 + step * (i + 1))
        tm = (t0 + t1) / 2
        rc = r / math.cos((t1 - t0) / 2)
        edges.append(("Q", (cx + rc * math.cos(tm), cy + rc * math.sin(tm)),
                      (cx + r * math.cos(t1), cy + r * math.sin(t1))))
    return edges


def rounded_rect(x, y, w, h, r):
    """Clockwise on screen (y down): the retail fill convention for outer contours."""
    r = min(r, w / 2, h / 2)
    start = (x + r, y)
    e = [("L", (x + w - r, y))]
    e += arc(x + w - r, y + r, r, -90, 0)
    e += [("L", (x + w, y + h - r))]
    e += arc(x + w - r, y + h - r, r, 0, 90)
    e += [("L", (x + r, y + h))]
    e += arc(x + r, y + h - r, r, 90, 180)
    e += [("L", (x, y + r))]
    e += arc(x + r, y + r, r, 180, 270)
    return (start, e)


def polyline(points, closed=False):
    pts = list(points)
    if closed:
        pts.append(pts[0])
    return (pts[0], [("L", p) for p in pts[1:]])


def transform(contours, sx, sy, tx, ty):
    """Scale then translate a list of contours."""
    f = lambda p: (p[0] * sx + tx, p[1] * sy + ty)
    out = []
    for start, edges in contours:
        out.append((f(start), [(e[0],) + tuple(f(p) for p in e[1:]) for e in edges]))
    return out


def scaled(layer, f):
    """Scale one layer's contours *and* its stroke width by f."""
    fill, line, contours = layer
    return (fill, (line[0] * f, line[1]) if line else None, transform(contours, f, f, 0, 0))


def layer_bounds(layers):
    """(x0, y0, x1, y1) of a layer set in its own units, strokes included."""
    xs, ys = [], []
    for _fill, line, contours in layers:
        for start, edges in contours:
            for p in [start] + [q for e in edges for q in e[1:]]:
                xs.append(p[0])
                ys.append(p[1])
    if not xs:
        return 0.0, 0.0, 0.0, 0.0
    pad = max([line[0] / 2 for _f, line, _c in layers if line] or [0.0])
    return min(xs) - pad, min(ys) - pad, max(xs) + pad, max(ys) + pad


def fit_layers(layers, width, height):
    """Shrink a layer set into a `width` x `height` canvas-px box, centred on the
    canvas' own centre. Returns (layers, bounds) in source units."""
    x0, y0, x1, y1 = layer_bounds(layers)
    f = min(width / K / max(x1 - x0, 1e-6), height / K / max(y1 - y0, 1e-6))
    out = [scaled(layer, f) for layer in layers]
    x0, y0, x1, y1 = layer_bounds(out)
    dy = SOURCE_H / 2 - (y0 + y1) / 2
    out = [(fill, line, transform(c, 1, 1, 0, dy)) for fill, line, c in out]
    return out, (x0, y0 + dy, x1, y1 + dy)


def fit_art(layers, width, height, cx, cy):
    """Shrink a layer set into a `width` x `height` canvas-px box centred on canvas
    (cx, cy). Returns (layers, bounds), both in source units like `fit_layers`."""
    x0, y0, x1, y1 = layer_bounds(layers)
    f = min(width / K / max(x1 - x0, 1e-6), height / K / max(y1 - y0, 1e-6))
    out = [scaled(layer, f) for layer in layers]
    x0, y0, x1, y1 = layer_bounds(out)
    dx = cx / K - (x0 + x1) / 2
    dy = cy / K - (y0 + y1) / 2
    out = [(fill, line, transform(c, 1, 1, dx, dy)) for fill, line, c in out]
    return out, (x0 + dx, y0 + dy, x1 + dx, y1 + dy)


def svg_path(d):
    """The subset gen_keys.mjs uses: M, L, H, V (absolute)."""
    toks = re.findall(r"[MLHV]|-?\d+(?:\.\d+)?", d)
    out, cur, i, last = [], None, 0, "L"
    x = y = 0.0
    while i < len(toks):
        c = toks[i]
        if c in ("M", "L", "H", "V"):
            i += 1
        else:
            c = last
        if c == "M":
            x, y = float(toks[i]), float(toks[i + 1])
            i += 2
            cur = [(x, y)]
            out.append(cur)
            last = "L"
            continue
        if c == "L":
            x, y = float(toks[i]), float(toks[i + 1])
            i += 2
        elif c == "H":
            x = float(toks[i])
            i += 1
        else:
            y = float(toks[i])
            i += 1
        cur.append((x, y))
        last = c
    return [polyline(p) for p in out]


# --- layers: (fill rgba | None, line (width_px, rgba) | None, contours) ------------------

def text_layer(font, text, x, y, size, spacing, anchor="middle", baseline="central",
               fill=BLACK):
    """Glyph outlines placed as SVG would: text-anchor middle, letter-spacing after
    every glyph, dominant-baseline central = y + (ascender + descender) / 2 em."""
    s = size / font.upm
    gids = [font.glyph(c) for c in text]
    width = sum(font.advance(g) * s + spacing for g in gids)
    pen = x - width / 2 if anchor == "middle" else x
    base = y + (font.ascender + font.descender) / 2 * s if baseline == "central" else y
    contours = []
    for g in gids:
        for c in font.contours(g):
            contours.append(_glyph_contour(c, s, pen, base))
        pen += font.advance(g) * s + spacing
    return (fill, None, contours)


def _glyph_contour(pts, s, dx, dy):
    P = [(x * s + dx, -y * s + dy, on) for x, y, on in pts]
    # start on an on-curve point (or the midpoint of the first two off-curve points)
    k = next((i for i, p in enumerate(P) if p[2]), None)
    if k is None:
        a, b = P[0], P[1]
        P = [((a[0] + b[0]) / 2, (a[1] + b[1]) / 2, True)] + P[1:] + [P[0]]
    else:
        P = P[k:] + P[:k]
    start = P[0][:2]
    edges, n, i = [], len(P), 1
    while i <= n:
        p = P[i % n]
        if p[2]:
            edges.append(("L", p[:2]))
            i += 1
            continue
        q = P[(i + 1) % n]
        end = q[:2] if q[2] else ((p[0] + q[0]) / 2, (p[1] + q[1]) / 2)
        edges.append(("Q", p[:2], end))
        i += 2 if q[2] else 1
    if edges and edges[-1][-1] != start:
        edges.append(("L", start))
    return (start, edges)


def keycap(w):
    """gen_keys.mjs keycap(): rect 8,8,(w-16)x176 rx 36, white, 10 px black stroke."""
    return (WHITE, (10.0, BLACK), [rounded_rect(8, 8, w - 16, SOURCE_H - 16, 36)])


def strokes(d_list, width=6.0, tx=0.0, ty=0.0, scale=1.0, colour=BLACK):
    contours = []
    for d in d_list:
        contours += transform(svg_path(d), scale, scale, tx, ty)
    return (None, (width * scale, colour), contours)


ICON = {  # gen_keys.mjs I{} paths, 40x40 boxes
    "up": ["M20 4 V36", "M20 4 L8 16", "M20 4 L32 16"],
    "down": ["M20 36 V4", "M20 36 L8 24", "M20 36 L32 24"],
    "left": ["M4 20 H36", "M4 20 L16 8", "M4 20 L16 32"],
    "right": ["M36 20 H4", "M36 20 L24 8", "M36 20 L24 32"],
    "backspace": ["M36 6 V34", "M30 20 H6", "M6 20 L16 10", "M6 20 L16 30"],
    "tab": ["M4 6 V34", "M10 20 H36", "M36 20 L24 10", "M36 20 L24 30"],
    "caps": ["M20 2 V22", "M20 2 L9 13", "M20 2 L31 13", "M8 32 H32"],
    "del": ["M4 20 H26", "M26 20 L16 10", "M26 20 L16 30", "M32 6 V34"],
    "space": ["M0 6 V34 H40 V6"],
    "enter": ["M4 4 H34 V28 H2", "M2 28 L14 18", "M2 28 L14 38"],
    # --both-tile: symbols the font has no glyph for. "caps", "space", "enter" and
    # "backspace" above stand in for Shift, Space, Enter and Backspace already; these
    # are the caret and option marks plus a low wide bar for Space (a spacebar read at
    # prompt size), which the tile uses instead of the taller U bracket.
    "ctrl": ["M5 27 L20 11 L35 27"],
    "alt": ["M5 11 H13", "M13 11 L27 29", "M27 29 H35"],
    "spacebar": ["M5 27 H35", "M5 27 V21", "M35 27 V21"],
    # A shift mark whose stem reaches its bar, so it reads as ⇧ and not as eject; the
    # "caps" above keeps the approved set's proportions for the other modes.
    "shift": ["M20 2 V33", "M20 2 L9 13", "M20 2 L31 13", "M6 36 H34"],
}


def glyph_key(font, text, w=192.0, size=108.0, dy=0.0):
    spacing = 0.6 if len(text) > 1 else 0.0
    return w, [keycap(w), text_layer(font, text, w / 2, 96 + dy, size, spacing)]


# Word keys (ENTER, TAB, ESC): the approved set used 68-78 px text, which reads small
# next to the 108 px letters once the title draws a prompt at ~27 px. They use this
# size, and the key is as wide as its text and mark need.
WORD_SIZE = 88.0
WORD_SPACING = 1.0
WORD_MARGIN = 28.0   # inside the 10 px border, each side
WORD_GAP = 14.0      # text to mark
MARK_SCALE = 1.1     # the 40 px stroke marks, grown with the text


def text_width(font, text, size, spacing):
    s = size / font.upm
    return sum(font.advance(font.glyph(c)) * s for c in text) + spacing * (len(text) - 1)


def word_key(font, text, icon=None, square=False):
    """A key as wide as its text and mark; `square` keeps it to the 64 px slot and
    sets the text smaller instead (stick keys, which also sit in list prompts where
    the label follows the slot closely)."""
    size = WORD_SIZE
    tw = text_width(font, text, size, WORD_SPACING)
    mark = 40 * MARK_SCALE if icon else 0.0
    room = SOURCE_H - 2 * WORD_MARGIN - 20
    if square and tw > room:
        size *= room / tw
        tw = text_width(font, text, size, WORD_SPACING)
    inner = tw + (WORD_GAP + mark if icon else 0.0)
    w = SOURCE_H if square else max(SOURCE_H, inner + 2 * WORD_MARGIN + 20)
    left = (w - inner) / 2
    layers = [keycap(w), text_layer(font, text, left, 96, size, WORD_SPACING, anchor="start")]
    if icon:
        layers.append(strokes(ICON[icon], tx=left + tw + WORD_GAP, ty=(SOURCE_H - mark) / 2, scale=MARK_SCALE))
    return w, layers


def symbol_key(icon, w=192.0, scale=1.35):
    box = 40 * scale
    return w, [keycap(w), strokes(ICON[icon], tx=(w - box) / 2, ty=(SOURCE_H - box) / 2, scale=scale)]


# Named keys whose symbol is far more recognisable than the word. The font has none of
# these Unicode marks, so `symbol_art` draws the stroke path unless the font has the
# character (the player's own font may).
TILE_SYMBOLS = {
    "shift": ("\u21e7", "shift"),       # ⇧
    "ctrl": ("\u2303", "ctrl"),         # ⌃
    "alt": ("\u2325", "alt"),           # ⌥
    "enter": ("\u21b5", "enter"),       # ↵
    "backspace": ("\u232b", "backspace"),  # ⌫
    "space": ("\u2423", "spacebar"),    # ␣
}


def symbol_art(font, name):
    """(w, layers) for one named key symbol, in the keycap 192x192 space. Uses the
    font's own mark when it has one, otherwise the stroke path."""
    ch, icon = TILE_SYMBOLS[name]
    if _font_has(font, ch):
        return 192.0, [keycap(192.0), text_layer(font, ch, 96, 96, 120, 0.0)]
    return symbol_key(icon)


def pair_key(a, b, w=192.0, scale=1.0):
    """Two arrow strokes side by side (composites for the D-pad and stick pairs)."""
    box = 40 * scale
    gap = 12
    x0 = (w - 2 * box - gap) / 2
    y0 = (SOURCE_H - box) / 2
    return w, [keycap(w), strokes(ICON[a], tx=x0, ty=y0, scale=scale),
               strokes(ICON[b], tx=x0 + box + gap, ty=y0, scale=scale)]


def arrows_key(w=192.0):
    """Four arrows in a cross: the whole D-pad."""
    s = 0.8
    box = 40 * s
    cx, cy = w / 2, SOURCE_H / 2
    at = {"up": (cx - box / 2, cy - box - 2), "down": (cx - box / 2, cy + 2),
          "left": (cx - box - 6 - box / 2, cy - box / 2), "right": (cx + box / 2 + 6, cy - box / 2)}
    layers = [keycap(w)]
    for name, (x, y) in at.items():
        layers.append(strokes(ICON[name], tx=x, ty=y, scale=s))
    return w, layers


def mouse_key(mode):
    """gen_keys.mjs mouseKey(): body 60x108 rx 28 at the key centre (shifted for arrows)."""
    w = 192.0
    shift = {"up": (0, 16), "down": (0, -16), "left": (18, 0), "right": (-18, 0),
             "updown": (0, 0), "leftright": (0, 0)}.get(mode, (0, 0))
    cx, cy = 96 + shift[0], 98 + shift[1]
    layers = [keycap(w)]
    if mode in ("lclick", "rclick"):
        sgn = -1 if mode == "lclick" else 1
        # quadrant x in [0, sgn*30], y in [-54, -18] clipped by the body's corner (r 28)
        # clockwise on screen, as the retail fills are
        if sgn < 0:
            start = (0, -18)
            e = [("L", (-30, -18)), ("L", (-30, -26))] + arc(-2, -26, 28, 180, 270) + [("L", (0, -54)), ("L", (0, -18))]
        else:
            start = (0, -54)
            e = [("L", (2, -54))] + arc(2, -26, 28, 270, 360) + [("L", (30, -18)), ("L", (0, -18)), ("L", (0, -54))]
        layers.append((BLACK, None, transform([(start, e)], 1, 1, cx, cy)))
    layers.append((None, (5.0, BLACK), transform([rounded_rect(-30, -54, 60, 108, 28)], 1, 1, cx, cy)))
    layers.append((None, (4.0, BLACK), transform(svg_path("M0 -54 V-18") + svg_path("M-30 -18 H30"), 1, 1, cx, cy)))
    if mode == "middle":
        layers.append((BLACK, None, transform([rounded_rect(-8, -46, 16, 24, 5)], 1, 1, cx, cy)))
    elif mode == "scrollup":
        layers.append((None, (5.0, BLACK), transform(svg_path("M0 -50 V-28") + svg_path("M0 -50 L-8 -40") + svg_path("M0 -50 L8 -40"), 1, 1, cx, cy)))
    elif mode == "scrolldown":
        layers.append((None, (5.0, BLACK), transform(svg_path("M0 -24 V-46") + svg_path("M0 -24 L-8 -34") + svg_path("M0 -24 L8 -34"), 1, 1, cx, cy)))
    else:
        layers.append((WHITE, (4.0, BLACK), transform([rounded_rect(-7, -44, 14, 20, 5)], 1, 1, cx, cy)))
    arrow = {
        "up": (96, 30, ["M0 22 V0", "M0 0 L-10 12", "M0 0 L10 12"]),
        "down": (96, 162, ["M0 -22 V0", "M0 0 L-10 -12", "M0 0 L10 -12"]),
        "left": (30, 96, ["M22 0 H0", "M0 0 L12 -10", "M0 0 L12 10"]),
        "right": (162, 96, ["M-22 0 H0", "M0 0 L-12 -10", "M0 0 L-12 10"]),
    }
    for part in {"updown": ("up", "down"), "leftright": ("left", "right")}.get(mode, (mode,)):
        if part in arrow:
            x, y, ds = arrow[part]
            if mode in ("updown", "leftright"):
                # composites keep the body centred and use the outer margins
                x, y = {"up": (96, 20), "down": (96, 172), "left": (26, 96), "right": (166, 96)}[part]
                if part == "up":
                    ds = ["M0 14 V0", "M0 0 L-8 9", "M0 0 L8 9"]
                elif part == "down":
                    ds = ["M0 -14 V0", "M0 0 L-8 -9", "M0 0 L8 -9"]
            contours = []
            for d in ds:
                contours += transform(svg_path(d), 1, 1, x, y)
            layers.append((None, (6.0, BLACK), contours))
    return w, layers


def icon_layers(font, name):
    letters = {c: c.upper() for c in "abcdefghijklmnopqrstuvwxyz"}
    if name in letters:
        return glyph_key(font, letters[name])
    if name == "enter":
        return word_key(font, "ENTER", "enter")
    if name == "backspace":
        return word_key(font, "BACK", "backspace")
    if name == "tab":
        return word_key(font, "TAB", "tab")
    if name == "esc":
        return word_key(font, "ESC")
    if name in ("up", "down", "left", "right"):
        return symbol_key(name)
    if name == "arrows":
        return arrows_key()
    if name == "updown":
        return pair_key("up", "down")
    if name == "leftright":
        return pair_key("left", "right")
    if name == "wasd":
        return word_key(font, "WASD", square=True)
    if name == "ws":
        return word_key(font, "W/S", square=True)
    if name == "ad":
        return word_key(font, "A/D", square=True)
    if name == "ijkl":
        return word_key(font, "IJKL", square=True)
    if name == "ik":
        return word_key(font, "I/K", square=True)
    if name == "jl":
        return word_key(font, "J/L", square=True)
    if name.startswith("mouse"):
        mode = {"mouse": "plain", "mouse_up": "up", "mouse_down": "down", "mouse_left": "left",
                "mouse_right": "right", "mouse_updown": "updown", "mouse_leftright": "leftright",
                "mouse_left_click": "lclick", "mouse_right_click": "rclick", "mouse_middle": "middle",
                "mouse_scroll_up": "scrollup", "mouse_scroll_down": "scrolldown"}[name]
        return mouse_key(mode)
    raise SystemExit("no art for %r" % name)


# --- labels from the player's bindings.ini -------------------------------------------

def parse_bindings(path):
    """{lower-case name: first key} from a victory `bindings.ini`."""
    out = {}
    for line in open(path, encoding="utf-8", errors="replace"):
        line = line.split("#", 1)[0].strip()
        if "=" not in line:
            continue
        name, keys = line.split("=", 1)
        first = keys.split(",")[0].strip()
        if name.strip() and first:
            out[name.strip().lower()] = first
    return out


def _font_has(font, ch):
    try:
        font.glyph(ch)
        return True
    except SystemExit:
        return False


def token_art(font, token, symbols=False):
    """(w, layers) for one binding key token, or None when this tool has no art.
    `symbols` draws the stroke (or font) symbol for Shift, Ctrl, Alt, Enter, Space and
    Backspace instead of the word; only --both-tile asks for it."""
    t = token.strip()
    low = t.lower()
    if len(t) == 1 and t.isascii() and t.isalnum():
        return glyph_key(font, t.upper())
    if low == "shift":
        return symbol_art(font, "shift") if symbols else symbol_key("caps")
    if low == "space":
        return symbol_art(font, "space") if symbols else symbol_key("space")
    if low == "enter":
        return symbol_art(font, "enter") if symbols else symbol_key("enter")
    if low == "backspace":
        return symbol_art(font, "backspace") if symbols else symbol_key("backspace")
    if low == "tab":
        # the player asked for the word here: the tab arrow is not as plain as "TAB"
        return word_key(font, "TAB", square=True) if symbols else symbol_key("tab")
    if low == "esc":
        return word_key(font, "ESC", square=True)
    if low == "ctrl":
        return symbol_art(font, "ctrl") if symbols else word_key(font, "CTRL", square=True)
    if low == "alt" and symbols:
        return symbol_art(font, "alt")
    if low in ("mouse1", "mouse2", "mouse3"):
        return mouse_key({"mouse1": "lclick", "mouse2": "rclick", "mouse3": "middle"}[low])
    if low in ("up", "down", "left", "right"):
        return symbol_key(low)
    if low.startswith("0x"):
        try:
            code = int(low, 16)
        except ValueError:
            return None
        if 0x30 <= code <= 0x5A:            # printable ASCII a virtual key can carry
            ch = chr(code).upper()
            if _font_has(font, ch):
                return glyph_key(font, ch)
    return None


def combo_art(font, n, bindings):
    """(art, label, reason) for a composite glyph built from its single directions."""
    toks = [bindings.get(k.lower()) for k in COMBOS[n]]
    if not all(toks):
        missing = next(k for k, t in zip(COMBOS[n], toks) if not t)
        return None, None, "%s is not in the bindings file" % missing
    label = "/".join(toks)
    if all(len(t) == 1 and t.isascii() and t.isalnum() for t in toks):
        text = ("/".join(t.upper() for t in toks) if n in PAIR_COMBOS
                else "".join(t.upper() for t in toks))
        return word_key(font, text, square=True), label, None
    if n == 10 and [t.lower() for t in toks] == ["up", "down"]:
        return pair_key("up", "down"), label, None
    if n == 11 and [t.lower() for t in toks] == ["left", "right"]:
        return pair_key("left", "right"), label, None
    return None, label, "%s has no single-key art" % label


def keyboard_art(font, n, bindings, notes, symbols=False):
    """(w, layers, label) for prompt glyph n; `bindings` None keeps the stand-in pad.
    `symbols` is passed to `token_art` (only --both-tile sets it)."""
    if bindings is None:
        w, layers = icon_layers(font, BUTTONS[n])
        return w, layers, BUTTONS[n]
    if n in GLYPH_BIND:
        name = GLYPH_BIND[n]
        token = bindings.get(name.lower())
        if token is None:
            notes.append("note: n=%d (%s): %s is not in the bindings file; keeping the "
                         "stand-in art" % (n, PAD_NAME.get(n, "-"), name))
        else:
            art = token_art(font, token, symbols)
            if art is None:
                notes.append("note: n=%d (%s): no art for key %r; keeping the stand-in art"
                             % (n, name, token))
            else:
                return art[0], art[1], token
    elif n in COMBOS:
        art, label, why = combo_art(font, n, bindings)
        if art is not None:
            return art[0], art[1], label
        notes.append("note: n=%d (%s): %s; keeping the stand-in art"
                     % (n, PAD_NAME.get(n, "-"), why))
        if label is not None:
            w, layers = icon_layers(font, BUTTONS[n])
            return w, layers, BUTTONS[n]
    w, layers = icon_layers(font, BUTTONS[n])
    return w, layers, BUTTONS[n]


# --- SWF encoding ---------------------------------------------------------------------

class BitWriter:
    def __init__(self):
        self.bits = []

    def u(self, v, n):
        self.bits.append(format(v & ((1 << n) - 1), "0%db" % n) if n else "")

    def s(self, v, n):
        self.u(v, n)

    def bytes(self):
        s = "".join(self.bits)
        s += "0" * (-len(s) % 8)
        return bytes(int(s[i:i + 8], 2) for i in range(0, len(s), 8))


def sbits(*values):
    """Bits for a signed value set (at least 2)."""
    return max(2, max((abs(int(v)) if v >= 0 else abs(int(v)) - 1).bit_length() + 1 for v in values))


def rect_bytes(xmin, xmax, ymin, ymax):
    vals = [int(round(v)) for v in (xmin, xmax, ymin, ymax)]
    nb = sbits(*vals)
    w = BitWriter()
    w.u(nb, 5)
    for v in vals:
        w.s(v, nb)
    return w.bytes()


def ubits(v):
    return max(1, int(v).bit_length())


def shape_tag(shape_id, layer, sx, tx):
    """DefineShape3 for one layer, coordinates mapped canvas px = (approved px * sx + tx)."""
    fill, line, contours = layer
    to_tw = lambda p: (int(round((p[0] * sx + tx) * TW)), int(round(p[1] * K * TW)))
    pts = [to_tw(start) for start, _ in contours] + [to_tw(p) for _, e in contours for edge in e for p in edge[1:]]
    pad = int(math.ceil(line[0] * K * TW / 2)) + 1 if line else 1
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    out = struct.pack("<H", shape_id) + rect_bytes(min(xs) - pad, max(xs) + pad, min(ys) - pad, max(ys) + pad)
    fills = [fill] if fill else []
    lines = [(max(1, int(round(line[0] * K * TW))), line[1])] if line else []
    out += struct.pack("<B", len(fills)) + b"".join(b"\x00" + bytes(c) for c in fills)
    out += struct.pack("<B", len(lines)) + b"".join(struct.pack("<H", wd) + bytes(c) for wd, c in lines)
    nfb, nlb = ubits(len(fills)), ubits(len(lines))
    w = BitWriter()
    w.u(nfb, 4)
    w.u(nlb, 4)
    first = True
    for start, edges in contours:
        x, y = to_tw(start)
        # StyleChange: move (+ the styles on the first record)
        w.u(0, 1)
        w.u(0, 1)                         # new styles
        w.u(1 if first and lines else 0, 1)  # line style
        w.u(0, 1)                         # fill1
        w.u(1 if first and fills else 0, 1)  # fill0 (retail convention)
        w.u(1, 1)                         # move
        nb = sbits(x, y)
        w.u(nb, 5)
        w.s(x, nb)
        w.s(y, nb)
        if first and fills:
            w.u(1, nfb)
        if first and lines:
            w.u(1, nlb)
        first = False
        cx, cy = x, y
        for e in edges:
            if e[0] == "L":
                ax, ay = to_tw(e[1])
                dx, dy = ax - cx, ay - cy
                if dx == 0 and dy == 0:
                    continue
                nb = sbits(dx, dy)
                w.u(1, 1)
                w.u(1, 1)
                w.u(nb - 2, 4)
                if dx != 0 and dy != 0:
                    w.u(1, 1)
                    w.s(dx, nb)
                    w.s(dy, nb)
                else:
                    w.u(0, 1)
                    w.u(1 if dx == 0 else 0, 1)
                    w.s(dy if dx == 0 else dx, nb)
                cx, cy = ax, ay
            else:
                qx, qy = to_tw(e[1])
                ax, ay = to_tw(e[2])
                v = (qx - cx, qy - cy, ax - qx, ay - qy)
                if v[0] == v[1] == v[2] == v[3] == 0:
                    continue
                nb = sbits(*v)
                w.u(1, 1)
                w.u(0, 1)
                w.u(nb - 2, 4)
                for c in v:
                    w.s(c, nb)
                cx, cy = ax, ay
    w.u(0, 6)  # EndShapeRecord
    return tag(32, out + w.bytes())


def merged_shape_tag(shape_id, layers, sx, tx):
    """One DefineShape3 holding every layer of a layer set: one character, one placement.

    A shape draws its fills in style order, so the layers keep their order as fill and
    line styles and still cover each other as they do as separate characters.
    """
    fills, lines = [], []
    for fill, line, _ in layers:
        if fill and fill not in fills:
            fills.append(fill)
        if line and line not in lines:
            lines.append(line)
    to_tw = lambda p: (int(round((p[0] * sx + tx) * TW)), int(round(p[1] * K * TW)))
    pts = [to_tw(s) for _f, _l, cs in layers for s, _ in cs]
    pts += [to_tw(p) for _f, _l, cs in layers for _, e in cs for edge in e for p in edge[1:]]
    pad = int(math.ceil(max([l[0] for l in lines] or [0.0]) * K * TW / 2)) + 1
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    out = struct.pack("<H", shape_id) + rect_bytes(min(xs) - pad, max(xs) + pad, min(ys) - pad, max(ys) + pad)
    out += struct.pack("<B", len(fills)) + b"".join(b"\x00" + bytes(c) for c in fills)
    out += struct.pack("<B", len(lines)) + b"".join(
        struct.pack("<H", max(1, int(round(wd * K * TW)))) + bytes(c) for wd, c in lines)
    nfb, nlb = ubits(len(fills)), ubits(len(lines))
    w = BitWriter()
    w.u(nfb, 4)
    w.u(nlb, 4)
    prev = None
    for fill, line, contours in layers:
        fi = fills.index(fill) + 1 if fill else 0
        li = lines.index(line) + 1 if line else 0
        for start, edges in contours:
            x, y = to_tw(start)
            change = (fi, li) != prev
            prev = (fi, li)
            w.u(0, 1)
            w.u(0, 1)                       # new styles
            w.u(1 if change else 0, 1)      # line style (0 clears it)
            w.u(0, 1)                       # fill1
            w.u(1 if change else 0, 1)      # fill0
            w.u(1, 1)                       # move
            nb = sbits(x, y)
            w.u(nb, 5)
            w.s(x, nb)
            w.s(y, nb)
            if change:
                w.u(fi, nfb)                # same layer: keep the fill path, so holes work
                w.u(li, nlb)
            cx, cy = x, y
            for e in edges:
                if e[0] == "L":
                    ax, ay = to_tw(e[1])
                    dx, dy = ax - cx, ay - cy
                    if dx == 0 and dy == 0:
                        continue
                    nb = sbits(dx, dy)
                    w.u(1, 1)
                    w.u(1, 1)
                    w.u(nb - 2, 4)
                    if dx != 0 and dy != 0:
                        w.u(1, 1)
                        w.s(dx, nb)
                        w.s(dy, nb)
                    else:
                        w.u(0, 1)
                        w.u(1 if dx == 0 else 0, 1)
                        w.s(dy if dx == 0 else dx, nb)
                    cx, cy = ax, ay
                else:
                    qx, qy = to_tw(e[1])
                    ax, ay = to_tw(e[2])
                    v = (qx - cx, qy - cy, ax - qx, ay - qy)
                    if v[0] == v[1] == v[2] == v[3] == 0:
                        continue
                    nb = sbits(*v)
                    w.u(1, 1)
                    w.u(0, 1)
                    w.u(nb - 2, 4)
                    for c in v:
                        w.s(c, nb)
                    cx, cy = ax, ay
    w.u(0, 6)  # EndShapeRecord
    return tag(32, out + w.bytes())


def tag(code, payload):
    if len(payload) < 0x3F and code not in (39,):
        return struct.pack("<H", (code << 6) | len(payload)) + payload
    return struct.pack("<HI", (code << 6) | 0x3F, len(payload)) + payload


def tags(b, pos):
    while pos + 2 <= len(b):
        h = struct.unpack_from("<H", b, pos)[0]
        code, ln = h >> 6, h & 0x3F
        start = pos
        pos += 2
        if ln == 0x3F:
            ln = struct.unpack_from("<I", b, pos)[0]
            pos += 4
        yield code, b[pos:pos + ln], b[start:pos + ln]
        pos += ln
        if code == 0:
            return


def exports_of(payload):
    n = struct.unpack_from("<H", payload, 0)[0]
    p, out = 2, {}
    for _ in range(n):
        cid = struct.unpack_from("<H", payload, p)[0]
        p += 2
        e = payload.index(b"\0", p)
        out[cid] = payload[p:e].decode("latin1")
        p = e + 1
    return out


def shape_rect(payload):
    """(x0, x1, y0, y1) canvas px of a DefineShape3's own bounds rect."""
    bits = "".join(format(b, "08b") for b in payload[2:2 + 32])
    nb = int(bits[:5], 2)
    if not 2 <= nb <= 31:
        return 0.0, 0.0, 0.0, 0.0
    vals, p = [], 5
    for _ in range(4):
        s = bits[p:p + nb]
        p += nb
        v = int(s, 2)
        vals.append((v - (1 << nb) if s[0] == "1" else v) / TW)
    return vals[0], vals[1], vals[2], vals[3]


def emitted_bounds(movie):
    """(min x, max x, shape count) over every DefineShape3 the movie emits, canvas px."""
    head_len = 8 + ((5 + (movie[8] >> 3) * 4 + 7) // 8) + 4
    rects = [shape_rect(pl) for code, pl, _ in tags(movie, head_len) if code == 32]
    if not rects:
        return 0.0, 0.0, 0
    return min(r[0] for r in rects), max(r[1] for r in rects), len(rects)


# The title lays a prompt row out with a fixed 64x64 slot per glyph, whatever its art
# (measured: a 27 px pad glyph and a 64 px key put every label at the same x). Around a
# slot there are 33 canvas units to the label before it and 50 to the label after it
# (14 px and 21 px at the 0.42 scale the title draws prompts). A key wider than the
# slot is centred in that span, so its clearance is equal on both sides.
SLOT_BEFORE = 33.0
SLOT_AFTER = 50.0


def slot_offset(width):
    """Canvas x where a glyph `width` units wide starts; 0 for the slot's own width."""
    centre = (CANVAS + SLOT_AFTER - SLOT_BEFORE) / 2
    return min(0.0, centre - width / 2)


BOTH_TARGET = 27600    # the --both goal; the stream itself is 28148

BADGE_X = 1.0          # badge box, canvas px: x 1..27
BADGE_W = 26.0
BADGE_CY = 32.0        # badge art is centred on the canvas
BADGE_STROKE = 2.5     # badge outline width
BADGE_DOT = 3.0        # stick ring's centre dot radius
KEY_X = 29.0           # key art box, canvas px: x 29..63
KEY_W = 34.0
KEY_H = 56.0

# --both-wide: the badge sits on the slot's left edge and the key art takes the spare room
# after it. The row has 50 canvas units there and none to the left of 0, so nothing is
# drawn at negative x, and the 1.38x badge is exactly the slot's own 64 wide plus the
# overhang the row tolerates.
WIDE_BADGE_W = 36.0    # badge box, canvas px: x 0..36 (1.38x the 26 of --both)
WIDE_BADGE_DX = 0.1    # keeps every emitted bounds rect at x >= 0 (bounds carry a pad)
WIDE_KEY_X = 40.0      # key art box, canvas px: x 40..94
WIDE_KEY_W = 54.0
WIDE_TARGET = RETAIL_SIZE - 256   # 27892: under the stream, with room to spare

# --both-diagonal: the badge takes the slot's upper-left corner and the key art the
# lower-right one, so neither has to fit beside the other inside the 64 units. A list
# prompt's label starts at the slot's right edge (x 64) and the same sprite is used
# there and in action prompts, so x 64 is a hard ceiling: the key box ends at x 62.
DIAG_BADGE_W = 22.0    # badge box, canvas px: x 0..22
DIAG_BADGE_Y = 1.0     # badge box top edge; the box is square, so y 1..23
DIAG_KEY_W = 42.0      # key art box, canvas px: x 20..62
DIAG_KEY_H = 42.0      # y 21..63, one unit above the canvas' bottom edge
DIAG_KEY_R = CANVAS - 2.0   # 62: key box right edge, 2 units clear of the label at 64
DIAG_KEY_B = CANVAS - 1.0   # 63: key box bottom edge
DIAG_TARGET = RETAIL_SIZE - 256   # 27892, the same reserve as --both-wide
KEY_CY = SOURCE_H / 2 * K         # 32: the canvas y fit_layers centres art on

# --both-tile: one white keycap tile per prompt, wholly inside the 64-unit slot. The
# abbreviation sits in its top-left, the bound key's art in its bottom-right. The tile's
# outline ink spans the first 2.5 units of each edge, so a 3-unit inset from the ink is
# x 5.5..48.5 and y 10.5..53.5 in canvas px.
TILE_X = 0.0           # tile box, canvas px: x 0..54
TILE_Y = 5.0           # y 5..59
TILE_W = 54.0
TILE_H = 54.0
TILE_R = 10.0          # corner radius
TILE_STROKE = 2.5      # the keycap's own outline
TILE_ART_R = 48.5      # art box right edge: 3 units clear of the outline's ink
TILE_ART_B = 53.5      # art box bottom edge
TILE_LABEL_X = 5.5     # abbreviation pen: 3 units clear of the outline's ink
TILE_LABEL_BASE = 19.7 # 13 px abbreviation leaves 3 units over the outline's ink
TILE_LABEL_SIZE = 13.0 # ladder step 1; 12 then 11 if the movie passes --size
TILE_LABEL_SMALL = 11.0  # MENU and VIEW (4+ characters), which would not fit at 13
TILE_LABEL_TRACK = 0.35
TILE_ART_BOX = 28.0    # ladder step 1; 26 then 24 if the movie passes --size
TILE_TARGET = RETAIL_SIZE - 256   # 27892, the same reserve as the other slot-safe mode

# --sheet: the player's design sheet (sheet-custom-FULL.png) as one tile per prompt.
# Each tile is a white rounded square at x 1..61, y 1..61 -- wholly inside the 64-unit
# slot and 3 units clear of the x 64 label a list prompt starts at -- holding the pad
# glyph in its retail colours with the bound key drawn over it in magenta. The table
# below is that sheet, cell by cell: `pad`/`keys` name the art, `c` the box centre and
# `box` the box size, all in canvas px. Empty `keys` is a D-pad cell (the sheet draws no
# keyboard key there).
SHEET_X = 1.0
SHEET_Y = 1.0
SHEET_W = 60.0
SHEET_H = 60.0
SHEET_R = 11.0
SHEET_STROKE = 2.2     # ladder step 6 drops this to 1.8
SHEET_TARGET = RETAIL_SIZE - 256   # 27892, as in the other slot-safe modes

MAGENTA = (255, 0, 204, 255)      # #FF00CC, the sheet's key colour
PAD_GREY = (92, 92, 94, 255)      # stick/pill/button bodies
PAD_LIGHT = (208, 208, 208, 255)  # L/R letters, menu bars, view panes
PAD_TRI = (188, 188, 188, 255)    # the stick's direction chevrons
BTN_FILL = {"A": (62, 188, 63, 255), "B": (222, 52, 46, 255),
            "X": (65, 140, 255, 255), "Y": (250, 205, 40, 255)}


def _pad(kind, c, box, **kw):
    d = {"k": kind, "c": c, "box": box}
    d.update(kw)
    return d


def _key(kind, c, box, **kw):
    d = {"k": kind, "c": c, "box": box}
    d.update(kw)
    return d


def _letter(t, c=(19.0, 19.0), box=(28.0, 28.0)):
    return _key("letter", c, box, t=t)


def _word(t, c=(21.0, 19.0), box=(32.0, 18.0)):
    return _key("word", c, box, t=t)


def _mouse(mode, c=(18.0, 22.0), box=(24.0, 34.0)):
    return _key("mouse", c, box, mode=mode)


def _quad():
    """W/D/A/S at the four corners, the sheet's composite for the stick's four ways."""
    return [_letter("W", (17.5, 17.5), (25, 25)), _letter("D", (45, 17.5), (25, 25)),
            _letter("A", (17.5, 44), (25, 25)), _letter("S", (44, 44), (25, 25))]


SHEET = {
    # 4-11: the D-pad, no key. The plate is the sheet's single-arm D-pad, the plus its
    # whole cross, the half-crosses tint the arms that are not pressed.
    4: {"pad": _pad("plate", (35, 35), (42, 42), d="up"), "keys": []},
    5: {"pad": _pad("plate", (35, 35), (42, 42), d="down"), "keys": []},
    6: {"pad": _pad("plate", (35, 35), (42, 42), d="left"), "keys": []},
    7: {"pad": _pad("plate", (35, 35), (42, 42), d="right"), "keys": []},
    8: {"pad": _pad("cross", (31.5, 31.5), (50, 50), mode="all"), "keys": []},
    9: {"pad": _pad("cross", (31.5, 31.5), (50, 50), mode="all"), "keys": []},
    10: {"pad": _pad("cross", (31.5, 31.5), (50, 50), mode="ud"), "keys": []},
    11: {"pad": _pad("cross", (31.5, 31.5), (50, 50), mode="lr"), "keys": []},
    # 12-20: left stick with the movement keys at the sheet's corners.
    12: {"pad": _pad("stick", (37, 37), (40, 40), who="L", dirs=("up",)),
         "keys": [_letter("W", (18, 19), (26, 26))]},
    13: {"pad": _pad("stick", (38, 36), (38, 38), who="L", dirs=("down",)),
         "keys": [_letter("S", (19, 31), (28, 40))]},
    14: {"pad": _pad("stick", (37, 37), (40, 40), who="L", dirs=("left",)),
         "keys": [_letter("A", (17, 19), (24, 30))]},
    15: {"pad": _pad("stick", (37, 37), (40, 40), who="L", dirs=("right",)),
         "keys": [_letter("D", (45, 19), (24, 30))]},
    16: {"pad": _pad("stick", (39, 39), (34, 34), who="L"),
         "keys": [_key("shift", (19, 19), (28, 28))]},
    17: {"pad": _pad("stick", (33, 32), (30, 30), who="L", dirs=("up", "down", "left", "right")),
         "keys": _quad()},
    18: {"pad": _pad("stick", (38, 38), (36, 36), who="L", dirs=("up", "down")),
         "keys": [_letter("W", (18, 18), (26, 26)), _letter("S", (44, 44), (26, 26))]},
    19: {"pad": _pad("stick", (36, 36), (36, 36), who="L", dirs=("left", "right")),
         "keys": [_letter("A", (17.5, 44), (25, 25)), _letter("D", (45, 17.5), (25, 25))]},
    20: {"pad": _pad("stick", (33, 32), (30, 30), who="L", dirs=("up", "down", "left", "right")),
         "keys": _quad()},
    # 21-29: right stick, the mouse looking around.
    21: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("up",)),
         "keys": [_mouse("up")]},
    22: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("down",)),
         "keys": [_mouse("down", (18, 21))]},
    23: {"pad": _pad("stick", (37, 38), (38, 38), who="R", dirs=("left",)),
         "keys": [_mouse("left", (22, 20), (32, 28))]},
    24: {"pad": _pad("stick", (37, 38), (38, 38), who="R", dirs=("right",)),
         "keys": [_mouse("right", (22, 20), (32, 28))]},
    25: {"pad": _pad("stick", (37, 37), (40, 40), who="R"),
         "keys": [_mouse("plain", (18, 21))]},
    26: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("up", "down", "left", "right")),
         "keys": [_mouse("plain", (18, 20))]},
    27: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("up", "down")),
         "keys": [_mouse("updown", (19, 24), (24, 38))]},
    28: {"pad": _pad("stick", (37, 38), (38, 38), who="R", dirs=("left", "right")),
         "keys": [_mouse("leftright", (22, 21), (34, 28))]},
    29: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("up", "down", "left", "right")),
         "keys": [_mouse("plain", (18, 20))]},
    # 30-39: the face buttons, shoulders, Menu and View.
    30: {"pad": _pad("button", (40, 40.5), (33, 33), who="A"),
         "keys": [_key("spacemark", (24, 9), (28, 8)),
                  _word("SPACE", (23, 23), (34, 14))]},
    31: {"pad": _pad("button", (40, 40.5), (33, 33), who="B"),
         "keys": [_letter("R", (19, 20), (26, 30))]},
    32: {"pad": _pad("button", (40, 40.5), (33, 33), who="X"),
         "keys": [_letter("X", (18, 20), (26, 30))]},
    33: {"pad": _pad("button", (40, 40.5), (33, 33), who="Y"),
         "keys": [_letter("F", (19, 20), (22, 30))]},
    34: {"pad": _pad("pill", (39, 43), (36, 19), who="LB"),
         "keys": [_word("TAB", (22, 19), (34, 18))]},
    35: {"pad": _pad("pill", (43, 39), (26, 36), who="LT"),
         "keys": [_mouse("plain", (17, 20))]},
    36: {"pad": _pad("pill", (39, 43), (36, 19), who="RB"),
         "keys": [_letter("Q", (19, 21), (24, 30))]},
    37: {"pad": _pad("pill", (43, 39), (26, 36), who="RT"),
         "keys": [_mouse("plain", (17, 20))]},
    38: {"pad": _pad("menu", (40, 40.5), (33, 33)),
         "keys": [_word("ESC", (21, 19), (32, 18))]},
    39: {"pad": _pad("view", (40, 40.5), (33, 33)),
         "keys": [_letter("V", (18, 22), (26, 30))]},
    # 58, 59: the stick compositions again (rotate / all directions).
    58: {"pad": _pad("stick", (33, 32), (30, 30), who="L", dirs=("up", "down", "left", "right")),
         "keys": _quad()},
    59: {"pad": _pad("stick", (37, 37), (40, 40), who="R", dirs=("up", "down", "left", "right")),
         "keys": [_mouse("plain", (18, 20))]},
}


def plus_contour(cx, cy, L, a, r=2.0):
    """One clockwise contour of a plus, every corner filleted with `r` (y down)."""
    P = [(cx - a, cy - L), (cx + a, cy - L), (cx + a, cy - a), (cx + L, cy - a),
         (cx + L, cy + a), (cx + a, cy + a), (cx + a, cy + L), (cx - a, cy + L),
         (cx - a, cy + a), (cx - L, cy + a), (cx - L, cy - a), (cx - a, cy - a)]

    def unit(p, q):
        dx, dy = q[0] - p[0], q[1] - p[1]
        d = math.hypot(dx, dy) or 1.0
        return dx / d, dy / d
    start, edges = None, []
    n = len(P)
    for i in range(n):
        p = P[i]
        u1 = unit(p, P[i - 1])
        u2 = unit(p, P[(i + 1) % n])
        entry = (p[0] + u1[0] * r, p[1] + u1[1] * r)
        exit_ = (p[0] + u2[0] * r, p[1] + u2[1] * r)
        if start is None:
            start = entry
        edges.append(("Q", p, exit_))
        q = P[(i + 1) % n]
        uq = unit(q, p)
        edges.append(("L", (q[0] + uq[0] * r, q[1] + uq[1] * r)))
    return (start, edges)


def sheet_tile(stroke=SHEET_STROKE):
    """The sheet's white rounded tile: x 1..61, y 1..61, 3 units clear of the label."""
    return badge_box(SHEET_X, SHEET_Y, SHEET_W, SHEET_H, SHEET_R, stroke)


def sheet_tri(d, cx, cy, r, half=3.6, h=4.2):
    """A small filled chevron on the stick, `r` units from its centre, pointing `d`."""
    n = {"up": (0, -1), "down": (0, 1), "left": (-1, 0), "right": (1, 0)}[d]
    px, py = -n[1], n[0]
    apex = (cx + n[0] * (r + h), cy + n[1] * (r + h))
    b1 = (cx + n[0] * r + px * half, cy + n[1] * r + py * half)
    b2 = (cx + n[0] * r - px * half, cy + n[1] * r - py * half)
    return (PAD_TRI, None, [polyline([apex, b1, b2], closed=True)])


def sheet_stick(font, spec):
    """The sheet's thumbstick: a grey disc, a light rim, its L/R letter, and a chevron
    per direction the prompt stands for. Authored to fill its 40-unit box."""
    layers = [(PAD_GREY, None, [rounded_rect(5.0, 5.0, 30.0, 30.0, 15.0)]),
              (None, (1.9, PAD_LIGHT), [rounded_rect(6.6, 6.6, 26.8, 26.8, 13.4)]),
              text_layer(font, spec.get("who", "L"), 20, 20, 26, 0.0, fill=PAD_LIGHT)]
    for d in spec.get("dirs", ()):
        layers.append(sheet_tri(d, 20, 20, 15.0, 3.8, 4.4))
    return layers


def sheet_plate(d):
    """The sheet's one-arm D-pad: a keycap-like plate with the arm's arrow."""
    return [(BLACK, None, [rounded_rect(2.5, 30.0, 35, 5.6, 2.8)]),
            (None, (3.6, BLACK), [rounded_rect(1.5, 1.5, 37, 37, 9)]),
            strokes(ICON[d], width=5.2, tx=9.6, ty=5.4, scale=0.52)]


def sheet_cross(mode):
    """The sheet's D-pad cross: a black plus with white arrows and a centre dot. In the
    halves (`ud`, `lr`) the arms that are not pressed are grey and lie over the others."""
    L, a = 19.0, 8.2
    layers = []
    if mode == "all":
        layers.append((BLACK, None, [plus_contour(20, 20, L, a, 2.0)]))
        for d in ("up", "down", "left", "right"):
            layers.append(sheet_arm_tri(d, WHITE, 4.6, a, L))
        layers.append((WHITE, None, [rounded_rect(15.4, 15.4, 9.2, 9.2, 4.6)]))
        return layers
    if mode == "ud":
        layers.append((BLACK, None, [rounded_rect(20 - a, 20 - L, 2 * a, 2 * L, 2.0)]))
        layers.append(sheet_arm_tri("up", WHITE, 4.6, a, L))
        layers.append(sheet_arm_tri("down", WHITE, 4.6, a, L))
        layers.append((PAD_TRI, None, [rounded_rect(20 - L, 20 - a, 2 * L, 2 * a, 2.0)]))
        layers.append(sheet_arm_tri("left", WHITE, 4.6, a, L))
        layers.append(sheet_arm_tri("right", WHITE, 4.6, a, L))
        layers.append((WHITE, None, [rounded_rect(15.4, 15.4, 9.2, 9.2, 4.6)]))
        return layers
    layers.append((BLACK, None, [rounded_rect(20 - L, 20 - a, 2 * L, 2 * a, 2.0)]))
    layers.append(sheet_arm_tri("left", WHITE, 4.6, a, L))
    layers.append(sheet_arm_tri("right", WHITE, 4.6, a, L))
    layers.append((PAD_TRI, None, [rounded_rect(20 - a, 20 - L, 2 * a, 2 * L, 2.0)]))
    layers.append(sheet_arm_tri("up", WHITE, 4.6, a, L))
    layers.append(sheet_arm_tri("down", WHITE, 4.6, a, L))
    layers.append((WHITE, None, [rounded_rect(15.4, 15.4, 9.2, 9.2, 4.6)]))
    return layers


def sheet_arm_tri(d, fill, half, a, L):
    """A white arrow inside one arm of the cross."""
    n = {"up": (0, -1), "down": (0, 1), "left": (-1, 0), "right": (1, 0)}[d]
    px, py = -n[1], n[0]
    apex = (20 + n[0] * (L - 3.0), 20 + n[1] * (L - 3.0))
    b1 = (20 + n[0] * 7.0 + px * half, 20 + n[1] * 7.0 + py * half)
    b2 = (20 + n[0] * 7.0 - px * half, 20 + n[1] * 7.0 - py * half)
    return (fill, None, [polyline([apex, b1, b2], closed=True)])


def sheet_button(font, who):
    """A B X Y: a coloured disc with its letter (black on the yellow one)."""
    col = BTN_FILL[who]
    ink = BLACK if who == "Y" else WHITE
    return [(col, None, [rounded_rect(1.5, 1.5, 37, 37, 18.5)]),
            (None, (1.7, BLACK), [rounded_rect(3.2, 3.2, 33.6, 33.6, 16.8)]),
            text_layer(font, who, 20, 20, 27, 0.0, fill=ink)]


def sheet_pill(font, who):
    """LB/RB as a short pill, LT/RT as a tall one, the sheet's grey shoulders."""
    tall = who in ("LT", "RT")
    if tall:
        box = rounded_rect(6, 1.5, 28, 37, 14)
    else:
        box = rounded_rect(1.5, 6.5, 37, 27, 13.5)
    return [(PAD_GREY, None, [box]),
            text_layer(font, who, 20, 20, 16.0, 0.6, fill=PAD_LIGHT)]


def sheet_menu():
    """Menu: the sheet's round button with three bars."""
    return [(PAD_GREY, None, [rounded_rect(1.5, 1.5, 37, 37, 18.5)])] + [
        (PAD_LIGHT, None, [rounded_rect(10.0, 13.6 + 4.6 * i, 20, 3.0, 1.5)])
        for i in range(3)]


def sheet_view():
    """View: the sheet's round button with two overlapping panes."""
    return [(PAD_GREY, None, [rounded_rect(1.5, 1.5, 37, 37, 18.5)]),
            (None, (2.6, PAD_LIGHT), [rounded_rect(7.6, 10.4, 15.0, 15.0, 2.6),
                                      rounded_rect(14.4, 14.4, 15.0, 15.0, 2.6)])]


def sheet_pad_art(font, spec):
    """Layers for a SHEET `pad`, authored in the 40x40 box `fit_art` scales."""
    k = spec["k"]
    if k == "stick":
        return sheet_stick(font, spec)
    if k == "plate":
        return sheet_plate(spec["d"])
    if k == "cross":
        return sheet_cross(spec["mode"])
    if k == "button":
        return sheet_button(font, spec["who"])
    if k == "pill":
        return sheet_pill(font, spec["who"])
    if k == "menu":
        return sheet_menu()
    if k == "view":
        return sheet_view()
    raise SystemExit("no sheet pad for %r" % k)


def sheet_mouse(mode, colour=MAGENTA):
    """The sheet's mouse, drawn in the key colour: body, its divider, the scroll stem
    and the white wheel, plus the arrows for the directions it stands for. Authored on
    a 60-unit box."""
    cx, cy = 30.0, 30.0
    layers = [(None, (2.8, colour),
               [rounded_rect(cx - 11, cy - 15, 22, 30, 11),
                svg_path("M%d %d V%d" % (cx, cy - 15, cy - 5))[0],
                svg_path("M%d %d H%d" % (cx - 11, cy - 5, cx + 11))[0]]),
              (WHITE, (2.0, colour),
               [rounded_rect(cx - 2.4, cy - 13.0, 4.8, 5.6, 2.2)])]
    at = {"up": (cx, cy - 28), "down": (cx, cy + 28),
          "left": (cx - 28, cy), "right": (cx + 28, cy)}
    for d in {"up": ("up",), "down": ("down",), "left": ("left",), "right": ("right",),
              "updown": ("up", "down"), "leftright": ("left", "right")}.get(mode, ()):
        x, y = at[d]
        layers.append(strokes(ICON[d], width=3.2, colour=colour,
                              tx=x - 20 * 0.45, ty=y - 20 * 0.45, scale=0.45))
    return layers


def sheet_key_art(font, spec):
    """Layers for one SHEET `key`, authored in the 40x40 box `fit_art` scales."""
    k = spec["k"]
    if k == "letter":
        return [text_layer(font, spec["t"], 20, 20, 34, 0.0, fill=MAGENTA)]
    if k == "word":
        return [text_layer(font, spec["t"], 20, 20, 24, 0.6, fill=MAGENTA)]
    if k == "shift":
        return [strokes(ICON["shift"], width=4.4, colour=MAGENTA)]
    if k == "spacemark":
        return [strokes(["M6 26 H34", "M6 26 V32", "M34 26 V32"], 3.4, colour=MAGENTA)]
    if k == "mouse":
        return sheet_mouse(spec["mode"])
    raise SystemExit("no sheet key for %r" % k)


def sheet_key_name(spec):
    """The summary's name for one SHEET key."""
    if spec["k"] in ("letter", "word"):
        return spec["t"]
    if spec["k"] == "spacemark":
        return "space"
    if spec["k"] == "mouse":
        return "mouse" if spec["mode"] == "plain" else "mouse_" + spec["mode"]
    return spec["k"]


def flat_colour(layers, fill, line):
    """Every fill becomes `fill` and every stroke colour `line`: the two-colour fallback
    --sheet-mono measures against."""
    return [(fill if f else None, (l[0], line) if l else None, c)
            for f, l, c in layers]


def badge_wide(layers, width=WIDE_BADGE_W, dx=WIDE_BADGE_DX, cy=BADGE_CY):
    """Re-author a --both badge `width` wide: letters, stroke widths, ring radii and
    mark sizes all scale with the box, and the box's left edge lands on `dx`. `cy` is
    the canvas y the badge's centre (BADGE_CY in the --both box) is moved to."""
    f = width / BADGE_W
    return [(fill, (line[0] * f, line[1]) if line else None,
             transform(contours, f, f, -BADGE_X * f + dx,
                       BADGE_CY * (1 - f) + (cy - BADGE_CY)))
            for fill, line, contours in layers]


def shift_y(layers, dy):
    """Move a layer set by `dy` in its own units (canvas px / K, for fitted art)."""
    return [(fill, line, transform(contours, 1, 1, 0, dy)) for fill, line, contours in layers]


def canvas_layers(layers):
    """Layers authored in canvas px -> source units, for shape_tag's sx=K mapping."""
    return [(fill, (line[0] / K, line[1]) if line else None,
             transform(contours, 1 / K, 1 / K, 0, 0)) for fill, line, contours in layers]


def badge_box(x0, y0, w, h, r, stroke=BADGE_STROKE, fill=WHITE):
    """A rounded box whose outer edge is exactly (x0, y0, w, h); canvas px."""
    return (fill, (stroke, BLACK),
            [rounded_rect(x0 + stroke / 2, y0 + stroke / 2, w - stroke, h - stroke,
                          max(r - stroke / 2, 0.0))])


def badge_mark(name, scale, cx, cy):
    """One ICON stroke mark (a 40 px box) centred at (cx, cy)."""
    box = 40.0 * scale
    return strokes(ICON[name], tx=cx - box / 2, ty=cy - box / 2, scale=scale)


def badge_ring(stroke=3.5):
    """The 26 px stick ring, its outer edge at x 1..27."""
    h = stroke / 2
    return (None, (stroke, BLACK),
            [rounded_rect(BADGE_X + h, 19 + h, BADGE_W - stroke, 26 - stroke, 13 - h)])


def badge_layers(font, n, letters=True, dots=True):
    """(canvas-unit layers, kind) for the pad control of prompt glyph n."""
    cx = BADGE_X + BADGE_W / 2
    cy = BADGE_CY

    def dot():
        return (BLACK, None, [rounded_rect(cx - BADGE_DOT, cy - BADGE_DOT, 2 * BADGE_DOT,
                                           2 * BADGE_DOT, BADGE_DOT)])

    def cross(scale, r):
        return [badge_mark(name, scale, cx + dx * r, cy + dy * r) for name, dx, dy in
                (("up", 0, -1), ("down", 0, 1), ("left", -1, 0), ("right", 1, 0))]

    if 30 <= n <= 33:                       # A B X Y: a round button
        letter = "ABXY"[n - 30]
        return ([badge_box(1, 19, 26, 26, 13), text_layer(font, letter, cx, cy, 17, 0)],
                "circle:%s" % letter)
    if n in (34, 36):                       # LB RB: a short pill
        letter = "L" if n == 34 else "R"
        layers = [badge_box(1, 25, 26, 14, 7)]
        if letters:
            layers.append(text_layer(font, letter, cx, cy, 14, 0))
        return layers, "shoulder:%s" % letter
    if n in (35, 37):                       # LT RT: a taller pill than the bumpers
        letter = "L" if n == 35 else "R"
        layers = [badge_box(1, 21, 26, 22, 9)]
        if letters:
            layers.append(text_layer(font, letter, cx, cy, 15, 0))
        return layers, "trigger:%s" % letter
    if n == 38:                             # Menu: three bars
        return [badge_box(1, 22 + 8 * i, 26, 4, 2) for i in range(3)], "menu"
    if n == 39:                             # View: two overlapping panes
        # The union is one filled contour and the two pane outlines are strokes, so the
        # badge never asks the renderer to merge two fills of the same style.
        union = polyline([(6, 24), (16, 24), (16, 30), (22, 30), (22, 40),
                          (12, 40), (12, 34), (6, 34)], closed=True)
        panes = (None, (BADGE_STROKE, BLACK), [rounded_rect(6, 24, 10, 10, 2),
                                              rounded_rect(12, 30, 10, 10, 2)])
        return [(WHITE, None, [union]), panes], "view"
    if 4 <= n <= 7:                         # D-pad: one arrow
        name = {4: "up", 5: "down", 6: "left", 7: "right"}[n]
        return [badge_mark(name, 0.5, cx, cy)], "dp:%s" % name
    if n in (8, 9):                         # D-pad: the whole cross
        return cross(0.22, 8), "dp:cross"
    if n == 10:
        return [badge_mark("up", 0.3, cx, cy - 7), badge_mark("down", 0.3, cx, cy + 7)], "dp:up/down"
    if n == 11:
        return ([badge_mark("left", 0.3, cx - 7, cy), badge_mark("right", 0.3, cx + 7, cy)],
                "dp:left/right")
    ring = badge_ring()
    if 12 <= n <= 15:                       # left stick: ring and one arrow
        name = {12: "up", 13: "down", 14: "left", 15: "right"}[n]
        return [ring, badge_mark(name, 0.275, cx, cy)], "ls:%s" % name
    if n == 16:
        return [ring, dot()], "ls:click"
    if n in (17, 20, 58):                   # left stick: all directions
        return [ring] + cross(0.16, 7), "ls:all"
    if n == 18:
        return ([ring, badge_mark("up", 0.175, cx, cy - 7),
                 badge_mark("down", 0.175, cx, cy + 7)], "ls:up/down")
    if n == 19:
        return ([ring, badge_mark("left", 0.175, cx - 7, cy),
                 badge_mark("right", 0.175, cx + 7, cy)], "ls:left/right")
    if 21 <= n <= 24:                       # right stick: the dot tells the sticks apart
        name, dx, dy = {21: ("up", 0, -1), 22: ("down", 0, 1),
                        23: ("left", -1, 0), 24: ("right", 1, 0)}[n]
        layers = [ring] + ([dot()] if dots else [])
        return layers + [badge_mark(name, 0.225, cx + 4 * dx, cy + 4 * dy)], "rs:%s" % name
    if n == 25:
        return ([ring, dot()] if dots else [ring]), "rs:click"
    if n in (26, 29, 59):
        return ([ring, dot()] if dots else [ring]), "rs:dot"
    if n == 27:
        return (([ring, dot()] if dots else [ring])
                + [badge_mark("up", 0.225, cx, cy - 4),
                   badge_mark("down", 0.225, cx, cy + 4)], "rs:up/down")
    if n == 28:
        return (([ring, dot()] if dots else [ring])
                + [badge_mark("left", 0.225, cx - 4, cy),
                   badge_mark("right", 0.225, cx + 4, cy)], "rs:left/right")
    raise SystemExit("no pad badge for glyph %d" % n)


def art_body(layers):
    """A key art layer set without its own keycap: in --both-tile the tile is the keycap."""
    if layers and layers[0][0] == WHITE and layers[0][1] and \
            abs(layers[0][1][0] - 10.0) < 1e-9:
        return list(layers[1:])
    return list(layers)


def tile_box():
    """The --both-tile keycap: one white rounded square with the retail outline."""
    return badge_box(TILE_X, TILE_Y, TILE_W, TILE_H, TILE_R, TILE_STROKE)


def tile_label(font, text, size):
    """The pad abbreviation, upper-left of the tile: baseline left at
    (TILE_LABEL_X, TILE_LABEL_BASE). 4+ characters use TILE_LABEL_SMALL in every ladder
    step (as the player asked: MENU and VIEW in a smaller size than the 3-character
    labels), and any text that would pass the inset shrinks further."""
    if len(text) >= 4:
        size = min(size, TILE_LABEL_SMALL)
    while size > 7.0 and text_width(font, text, size, TILE_LABEL_TRACK) > \
            TILE_W - 2 * TILE_LABEL_X - 2 * TILE_STROKE:
        size -= 0.5
    return text_layer(font, text, TILE_LABEL_X, TILE_LABEL_BASE, size,
                      TILE_LABEL_TRACK, anchor="start", baseline="alphabetic")


def art_key(layers):
    """A structural key for a layer set, so identical art shares one DefineShape3."""
    return tuple((fill, line, tuple((start, tuple(edges)) for start, edges in contours))
                 for fill, line, contours in layers)


def build(retail, font, bindings=None, both=False, box=KEY_W, letters=True, dots=True,
          wide=False, badge_w=WIDE_BADGE_W, badge_dx=WIDE_BADGE_DX, diag=False,
          tile=False, label_size=TILE_LABEL_SIZE, sheet=False, key_scale=1.0,
          pad_scale=1.0, tile_stroke=SHEET_STROKE, mono=False):
    """Compose the movie; returns (unpadded movie, rows, notes, shared shape count,
    spans, bounds).

    `bindings` is {ini name: first key} from `parse_bindings`, or None for the stand-in
    pad. `both` draws the pad badge beside the key art and shares every identical shape
    between sprites; `box`, `letters` and `dots` are the --both fallbacks. `wide` is the
    --both-wide layout: badge x 0..`badge_w`, key art x WIDE_KEY_X.. at `box` wide.
    `diag` is the --both-diagonal layout: badge x 0..`badge_w` at the slot's top edge,
    key art `box` x DIAG_KEY_H in the slot's lower-right, right edge at DIAG_KEY_R.
    `tile` is the --both-tile layout: one TILE_W x TILE_H keycap with the pad
    abbreviation (`label_size`) upper-left and the key art in a `box` x `box` square in
    its bottom-right corner.
    `sheet` is the --sheet layout: the SHEET table's tile, pad glyph and key art per
    prompt, at `key_scale` / `pad_scale` and the tile's outline `tile_stroke`; `mono`
    flattens the pad to one grey and the key to white, to measure what the colours cost.
    `spans` maps glyph -> (badge x0, badge x1, key x0, key x1) in canvas px, and `bounds`
    is (min x, max x, shapes) over every emitted shape.
    """
    head_len = 8 + ((5 + (retail[8] >> 3) * 4 + 7) // 8) + 4
    all_tags = list(tags(retail, head_len))
    exports = {}
    for code, pl, _ in all_tags:
        if code == 56:
            exports = exports_of(pl)
    sprite_header = {}
    max_id = 0
    for code, pl, _ in all_tags:
        if code in (32, 39):
            cid = struct.unpack_from("<H", pl, 0)[0]
            max_id = max(max_id, cid)
            if code == 39:
                sprite_header[cid] = struct.unpack_from("<H", pl, 2)[0]
    missing = [cid for cid in exports if cid not in sprite_header]
    if missing:
        raise SystemExit("exports that are not sprites: %r" % missing)
    ids = [max_id + 1]
    shared, shared_tags = {}, []
    art, rows, notes, spans = {}, [], [], {}

    def shape_id(layers, sx, tx):
        """Id of this exact art at this exact place, written once."""
        key = (round(sx, 6), round(tx, 6), art_key(layers))
        if key not in shared:
            shared[key] = ids[0]
            shared_tags.append(merged_shape_tag(ids[0], layers, sx, tx))
            ids[0] += 1
        return shared[key]

    def place(depth, sid):
        return tag(26, struct.pack("<BHH", 0x02 | 0x04, depth, sid) + b"\x00")

    for cid, name in exports.items():
        n = int(name.rsplit("_", 1)[1])
        if n not in BUTTONS:
            raise SystemExit("no keyboard icon for %s" % name)
        pad = PAD_NAME.get(n, "-")
        if sheet:
            spec = SHEET[n]
            pad_art = sheet_pad_art(font, spec["pad"])
            if mono:
                pad_art = flat_colour(pad_art, PAD_GREY, PAD_GREY)
            pc, pb = spec["pad"]["c"], spec["pad"]["box"]
            pad_l, _pb = fit_art(pad_art, pb[0] * pad_scale, pb[1] * pad_scale, pc[0], pc[1])
            placed = [place(1, shape_id(canvas_layers([sheet_tile(tile_stroke)]), K, 0.0)),
                      place(2, shape_id(pad_l, K, 0.0))]
            kxs, kys = [], []
            for i, k in enumerate(spec["keys"]):
                k_art = sheet_key_art(font, k)
                if mono:
                    k_art = flat_colour(k_art, WHITE, WHITE)
                kc, kb = k["c"], k["box"]
                ka, (kx0, ky0, kx1, ky1) = fit_art(
                    k_art, kb[0] * key_scale, kb[1] * key_scale, kc[0], kc[1])
                placed.append(place(3 + i, shape_id(ka, K, 0.0)))
                kxs += [kx0 * K, kx1 * K]
                kys += [ky0 * K, ky1 * K]
            art[cid] = tag(39, struct.pack("<HH", cid, sprite_header[cid])
                           + b"".join(placed) + tag(0, b""))
            kl = "+".join(sheet_key_name(k) for k in spec["keys"]) or "-"
            if kxs:
                spans[n] = (SHEET_X, SHEET_X + SHEET_W, min(kxs), max(kxs))
                rows.append((n, pad, kl, int(round(max(kxs) - min(kxs))),
                             int(round(max(kys) - min(kys))), "sheet"))
            else:
                spans[n] = (SHEET_X, SHEET_X + SHEET_W, 0.0, 0.0)
                rows.append((n, pad, kl, 0, 0, "sheet"))
            continue
        w, layers, label = keyboard_art(font, n, bindings, notes, symbols=tile)
        if tile:
            abbr = TILE_LABEL.get(n)
            if abbr is None:
                raise SystemExit("no tile abbreviation for glyph %d" % n)
            art_l, (kx0, ky0, kx1, ky1) = fit_art(
                art_body(layers), box, box,
                TILE_ART_R - box / 2, TILE_ART_B - box / 2)
            bid = shape_id(canvas_layers([tile_box()]), K, 0.0)
            aid = shape_id(canvas_layers([tile_label(font, abbr, label_size)]), K, 0.0)
            kid = shape_id(art_l, K, 0.0)
            art[cid] = tag(39, struct.pack("<HH", cid, sprite_header[cid])
                           + place(1, bid) + place(2, aid) + place(3, kid)
                           + tag(0, b""))
            spans[n] = (TILE_X, TILE_X + TILE_W, kx0 * K, kx1 * K)
            rows.append((n, pad, label, int(round((kx1 - kx0) * K)),
                         int(round((ky1 - ky0) * K)), "tile:%s" % abbr))
            continue
        if both:
            badge, kind = badge_layers(font, n, letters, dots)
            if wide:
                badge = badge_wide(badge, badge_w, badge_dx)
            key, (x0, y0, x1, y1) = fit_layers(layers, box, DIAG_KEY_H if diag else KEY_H)
            if diag:
                kw = (x1 - x0) * K
                kh = (y1 - y0) * K
                key_x = DIAG_KEY_R - kw
                badge = badge_wide(badge, badge_w, badge_dx,
                                   cy=DIAG_BADGE_Y + badge_w / 2)
                key = shift_y(key, ((DIAG_KEY_B - kh / 2) - KEY_CY) / K)
            else:
                key_x = WIDE_KEY_X if wide else KEY_X
            bid = shape_id(canvas_layers(badge), K, 0.0)
            kid = shape_id(key, K, key_x - x0 * K)
            art[cid] = tag(39, struct.pack("<HH", cid, sprite_header[cid])
                           + place(1, bid) + place(2, kid) + tag(0, b""))
            if wide or diag:
                bx0, by0, bx1, by1 = layer_bounds(badge)
                spans[n] = (bx0, bx1, key_x, key_x + (x1 - x0) * K)
            rows.append((n, pad, label, int(round((x1 - x0) * K)),
                         int(round((y1 - y0) * K)), kind))
            continue
        bx0, by0, bx1, by1 = layer_bounds(layers)
        rows.append((n, pad, label, int(round((bx1 - bx0) * K)),
                     int(round((by1 - by0) * K)), "-"))
        sx, tx = K, slot_offset(w * K)
        shapes, places = [], []
        for depth, layer in enumerate(layers, 1):
            shapes.append(shape_tag(ids[0], layer, sx, tx))
            places.append(place(depth, ids[0]))
            ids[0] += 1
        art[cid] = b"".join(shapes) + tag(39, struct.pack("<HH", cid, sprite_header[cid])
                                          + b"".join(places) + tag(0, b""))
    body = []
    placed = False
    for code, pl, raw in all_tags:
        if code in (32, 39):
            if not placed:
                body.extend(shared_tags)
                body.extend(art[cid] for cid in exports)
                placed = True
            continue
        body.append(raw)
    stage = retail[8:head_len]
    movie = b"".join(body)
    total = 8 + len(stage) + len(movie)
    out = b"GFX" + retail[3:4] + struct.pack("<I", total) + stage + movie
    return out, rows, notes, len(shared_tags), spans, emitted_bounds(out)


def main(argv):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("rpf", help="data.rpf from the user's package (or a carved .gfx with --carved)")
    ap.add_argument("out")
    ap.add_argument("--font", required=True)
    ap.add_argument("--offset", type=int, default=RETAIL_OFFSET)
    ap.add_argument("--size", type=int, default=RETAIL_SIZE)
    ap.add_argument("--carved", action="store_true", help="the input is the inflated movie itself")
    ap.add_argument("--bindings", metavar="PATH",
                    help="label each prompt with the first key bound in this bindings.ini")
    ap.add_argument("--both", action="store_true",
                    help="pad badge and key art in the same 64x64 slot")
    ap.add_argument("--both-wide", action="store_true",
                    help="pad badge and key art side by side, at the size the prompt row "
                         "can take (badge x 0..36, key art x 40..94)")
    ap.add_argument("--both-diagonal", action="store_true",
                    help="slot-safe diagonal: pad badge in the slot's upper-left "
                         "(x 0..22), key art in the lower-right (42x42, right edge x 62)")
    ap.add_argument("--both-tile", action="store_true",
                    help="one white 54x54 tile per prompt: pad abbreviation upper-left, "
                         "key art bottom-right, all inside x 0..54, y 5..59")
    ap.add_argument("--sheet", action="store_true",
                    help="the player's design sheet: one white 60x60 tile inside the slot "
                         "(x 1..61), the pad glyph in its retail colours, the bound key "
                         "over it in magenta")
    ap.add_argument("--sheet-mono", action="store_true",
                    help="with --sheet: flatten to two colours (pad grey, key white) to "
                         "measure what the sheet's colours cost")
    a = ap.parse_args(argv)
    if a.carved:
        retail = open(a.rpf, "rb").read()
    else:
        with open(a.rpf, "rb") as f:
            f.seek(a.offset)
            retail = zlib.decompressobj().decompress(f.read(1 << 18), 1 << 20)
    if retail[:3] != b"GFX" or struct.unpack_from("<I", retail, 4)[0] != len(retail):
        raise SystemExit("no GFX movie at that offset")
    font = Font(a.font)
    bindings = parse_bindings(a.bindings) if a.bindings else None
    wide = a.both_wide
    diag = a.both_diagonal
    tile = a.both_tile
    sheet = a.sheet or a.sheet_mono
    if sheet:
        # The ladder the player asked for: the key shrinks 28 -> 26 -> 24, then the pad
        # 34 -> 32 -> 30, then the tile's outline thins, printing every attempt's size.
        steps = [(1.00, 1.00, SHEET_STROKE, "key 28 pad 34 outline %g" % SHEET_STROKE),
                 (0.93, 1.00, SHEET_STROKE, "key 26 pad 34"),
                 (0.86, 1.00, SHEET_STROKE, "key 24 pad 34"),
                 (0.86, 0.94, SHEET_STROKE, "key 24 pad 32"),
                 (0.86, 0.88, SHEET_STROKE, "key 24 pad 30"),
                 (0.86, 0.88, 1.8, "key 24 pad 30 outline 1.8")]
        for ks, ps, ts, label in steps:
            movie, rows, notes, nshapes, spans, bounds = build(
                retail, font, bindings, True, sheet=True, key_scale=ks, pad_scale=ps,
                tile_stroke=ts, mono=a.sheet_mono)
            print("mode=sheet%s %s: %d bytes"
                  % (" (two colours)" if a.sheet_mono else "", label, len(movie)))
            if len(movie) <= min(SHEET_TARGET, a.size):
                break
    elif tile:
        steps = [(TILE_ART_BOX, TILE_LABEL_SIZE), (TILE_ART_BOX - 2, TILE_LABEL_SIZE - 1),
                 (TILE_ART_BOX - 4, TILE_LABEL_SIZE - 2)]
        for kw, ls in steps:
            movie, rows, notes, nshapes, spans, bounds = build(
                retail, font, bindings, True, tile=True, box=kw, label_size=ls)
            print("mode=both-tile key art box %gx%g abbreviation %g: %d bytes"
                  % (kw, kw, ls, len(movie)))
            if len(movie) <= min(TILE_TARGET, a.size):
                break
    elif a.both:
        steps = [("key art box %gx%g" % (w, KEY_H), dict(box=w)) for w in
                 (KEY_W, KEY_W - 2, KEY_W - 4)]
        steps.append(("shoulder letters dropped", dict(box=KEY_W - 4, letters=False)))
        steps.append(("centre dots dropped", dict(box=KEY_W - 4, letters=False, dots=False)))
        for label, opts in steps:
            movie, rows, notes, nshapes, spans, bounds = build(retail, font, bindings, True, **opts)
            print("%s: %d bytes" % (label, len(movie)))
            if len(movie) <= BOTH_TARGET:
                break
    elif diag:
        steps = [(DIAG_KEY_W, DIAG_BADGE_W), (DIAG_KEY_W - 2, DIAG_BADGE_W),
                 (DIAG_KEY_W - 4, DIAG_BADGE_W), (DIAG_KEY_W - 4, DIAG_BADGE_W - 2)]
        steps.append((DIAG_KEY_W - 4, DIAG_BADGE_W - 2, False))
        steps.append((DIAG_KEY_W - 4, DIAG_BADGE_W - 2, False, False))
        for kw, bw, *flags in steps:
            letters = flags[0] if flags else True
            dots = flags[1] if len(flags) > 1 else True
            movie, rows, notes, nshapes, spans, bounds = build(
                retail, font, bindings, True, box=kw, letters=letters, dots=dots,
                diag=True, badge_w=bw)
            print("mode=both-diagonal slot-safe key art box %gx%g badge %g wide%s%s: %d bytes"
                  % (kw, DIAG_KEY_H, bw, "" if letters else " (no shoulder letters)",
                     "" if dots else " (no centre dots)", len(movie)))
            if len(movie) <= min(DIAG_TARGET, a.size):
                break
    elif wide:
        steps = [(WIDE_KEY_W, WIDE_BADGE_W), (WIDE_KEY_W - 4, WIDE_BADGE_W),
                 (WIDE_KEY_W - 8, WIDE_BADGE_W), (WIDE_KEY_W - 8, WIDE_BADGE_W - 4)]
        for kw, bw in steps:
            dx = WIDE_BADGE_DX
            while True:
                movie, rows, notes, nshapes, spans, bounds = build(
                    retail, font, bindings, True, box=kw, wide=True, badge_w=bw, badge_dx=dx)
                if bounds[0] >= 0.0 or dx >= WIDE_BADGE_DX + 0.4:
                    break
                dx += 0.05
            print("mode=both-wide key art box %gx%g badge %g wide%s: %d bytes"
                  % (kw, KEY_H, bw, "" if dx == WIDE_BADGE_DX else " inset %g" % dx,
                     len(movie)))
            if len(movie) <= WIDE_TARGET:
                break
    else:
        movie, rows, notes, nshapes, spans, bounds = build(retail, font, bindings, False)
    for note in notes:
        print(note)
    if bindings is not None or a.both or wide or diag or tile or sheet:
        for n, pad, key, w, h, badge in sorted(rows):
            print("n=%d pad=%s key=%s key_art=%dx%d badge=%s" % (n, pad, key, w, h, badge))
    if a.both or wide or diag or tile or sheet:
        print("shared shapes: %d" % nshapes)
    if sheet:
        print("emitted shape bounds: x %.2f..%.2f over %d shapes (max x %.2f, ceiling 62)"
              % (bounds[0], bounds[1], bounds[2], bounds[1]))
        print("tile: x %g..%g, y %g..%g" % (SHEET_X, SHEET_X + SHEET_W,
                                           SHEET_Y, SHEET_Y + SHEET_H))
    if wide or diag or tile:
        rep = min(sorted(spans), key=lambda k: (round(spans[k][0], 2), -(spans[k][3] - spans[k][2])))
        bx0, bx1, kx0, kx1 = spans[rep]
        print("span (n=%d): badge %.2f..%.2f key art %.2f..%.2f union %.2f..%.2f"
              % (rep, bx0, bx1, kx0, kx1, min(bx0, kx0), max(bx1, kx1)))
        print("emitted shape bounds: x %.2f..%.2f over %d shapes (min x %.2f)"
              % (bounds[0], bounds[1], bounds[2], bounds[0]))
    unpadded = len(movie)
    total = unpadded
    print("unpadded content: %d of %d%s"
          % (unpadded, a.size,
             " (mode=sheet)" if sheet else
             " (mode=both-tile)" if tile else
             " (mode=both-diagonal)" if diag else " (mode=both-wide)" if wide else ""))
    if a.size is not None:
        if total > a.size:
            raise SystemExit("movie is %d bytes, more than the %d the title reads"
                             % (total, a.size))
        movie += b"\0" * (a.size - total)
        total = a.size
        movie = movie[:4] + struct.pack("<I", total) + movie[8:]
    open(a.out, "wb").write(movie)
    print("wrote %s: %d bytes (zlib %d)" % (a.out, len(movie), len(zlib.compress(movie, 9))))


if __name__ == "__main__":
    main(sys.argv[1:])
