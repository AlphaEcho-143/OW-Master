#!/usr/bin/env python3
"""Generates the PLACEHOLDER tileset: one RGBA PNG sheet plus mods/ra2/tilesets/placeholder.yaml.

Usage (from the repository root):   python tools/make_placeholder_tileset.py
Needs Pillow:                       python -m pip install pillow

Edit COLORS / EDGE_SETS below to restyle it, then run it again. All frames are flat-coloured 60x30 iso
diamonds (or the matching sloped shapes for ramps) so the editor tools can be tested without real art.

Edge sets are indexed by a 4-bit mask of which neighbours are the "other" terrain:
    bit 0 (1) = cell y-1, the up-right edge     bit 1 (2) = cell x+1, the down-right edge
    bit 2 (4) = cell y+1, the down-left edge    bit 3 (8) = cell x-1, the up-left edge
Template id = set base id + mask, so an autotiler only has to compute the mask.

Cliff walls (ids 200+) are drawn on the HIGH cell: a flat top plus the two walls the camera can see, the down-right
one (neighbour x+1 is lower by dE steps) and the down-left one (neighbour y+1 is lower by dS steps).
Template id = WALL_FIRST_ID + dE * (MAX_DIFF + 1) + dS. The editor's elevation tool places them automatically.
"""
import os
import re
import sys

from PIL import Image, ImageDraw
from PIL.PngImagePlugin import PngInfo

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, "mods", "ra2", "bits", "placeholder-tiles.png")
TILESET = os.path.join(ROOT, "mods", "ra2", "tilesets", "placeholder.yaml")
TEMPERATE = os.path.join(ROOT, "mods", "ra2", "tilesets", "temperat.yaml")

SHEET_NAME = "placeholder-tiles.png"
TILE_W, TILE_H, STEP = 60, 30, 15  # one height step is 15 px on screen
SS = 4  # supersampling for clean diamond edges

COLORS = {
    "grass": (92, 154, 58),
    "dirt": (139, 107, 62),
    "sand": (216, 194, 122),
    "rough": (74, 110, 48),
    "water": (47, 111, 181),
    "pavement": (138, 138, 138),
    "rock": (106, 106, 106),
    "cliff": (90, 72, 56),
    "rim": (87, 146, 55),
}

# (name, terrain type, colour key, template id)
BASE = [
    ("Grass", "Clear", "grass", 0),
    ("Dirt", "Clear", "dirt", 1),
    ("Sand", "Clear", "sand", 2),
    ("Rough", "Rough", "rough", 3),
    ("Water", "Water", "water", 4),
    ("Pavement", "Road", "pavement", 5),
    ("Rock (impassable)", "Impassable", "rock", 6),
    ("Cliff face", "Cliff", "cliff", 7),
    ("Cliff rim (impassable grass)", "Cliff", "rim", 8),
]

# (category, base colour, edge colour, first template id)
EDGE_SETS = [
    ("Placeholder Grass-Dirt", "grass", "dirt", 16),
    ("Placeholder Grass-Sand", "grass", "sand", 32),
    ("Placeholder Grass-Water", "grass", "water", 48),
    ("Placeholder Dirt-Sand", "dirt", "sand", 64),
]

WALL_FIRST_ID = 200
MAX_DIFF = 8
WALL_TOP_COLOR = "grass"

RAMP_FIRST_ID = 100
RAMP_COLOR = "grass"

# Corner heights (tl, tr, br, bl) in height steps for ramp types 1-20, from OpenRA's MapGrid ramp table
RAMPS = [
    (0, 1, 1, 0), (0, 0, 1, 1), (1, 0, 0, 1), (1, 1, 0, 0),
    (0, 0, 1, 0), (0, 0, 0, 1), (1, 0, 0, 0), (0, 1, 0, 0),
    (0, 1, 1, 1), (1, 0, 1, 1), (1, 1, 0, 1), (1, 1, 1, 0),
    (0, 1, 2, 1), (1, 0, 1, 2), (2, 1, 0, 1), (1, 2, 1, 0),
    (0, 1, 0, 1), (1, 0, 1, 0), (0, 1, 0, 1), (1, 0, 1, 0),
]
# Types 17-20 are the two-opposite-corner ramps; the engine table lists them as 17..20 in this order
RAMPS[16] = (0, 1, 0, 1)
RAMPS[17] = (1, 0, 1, 0)
RAMPS[18] = (0, 1, 0, 1)
RAMPS[19] = (1, 0, 1, 0)


def shade(c, f):
    return tuple(max(0, min(255, int(v * f))) for v in c)


def hexcol(c):
    return "%02X%02X%02X" % c


def diamond_points():
    # relative to the cell origin (centre of the flat diamond), y down
    return [(0, -STEP), (TILE_W // 2, 0), (0, STEP), (-TILE_W // 2, 0)]


def render(points, fill_fn):
    """points: polygon in cell-origin coordinates. Returns (image, offset) with a hard-edged alpha."""
    return render_layers([(points, fill_fn)])


def render_layers(layers):
    """layers: [(polygon, fill_fn)], drawn in order so later ones cover earlier ones.
    Returns (image, offset) where offset is the sprite centre relative to the cell origin."""
    xs = [p[0] for pts, _ in layers for p in pts]
    ys = [p[1] for pts, _ in layers for p in pts]
    minx, maxx, miny, maxy = int(min(xs)), int(max(xs)), int(min(ys)), int(max(ys))
    w, h = maxx - minx, maxy - miny
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    px = img.load()
    for points, fill_fn in layers:
        big = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(big)
        d.polygon([((x - minx) * SS, (y - miny) * SS) for x, y in points], fill=(255, 255, 255, 255))
        mp = big.resize((w, h), Image.BOX).split()[3].point(lambda a: 255 if a >= 128 else 0).load()
        for y in range(h):
            for x in range(w):
                if mp[x, y]:
                    px[x, y] = fill_fn(x + minx, y + miny) + (255,)
    return img, ((minx + maxx) / 2.0, (miny + maxy) / 2.0)


def checker(base):
    # a faint checker so individual tiles and their edges are easy to see in the editor
    return lambda x, y: shade(base, 1.04 if (x // 2 + y // 2) % 2 == 0 else 0.96)


def edge_tile(base, other, mask):
    pts = diamond_points()
    top, right, bottom, left = pts
    center = (0, 0)
    # edge index -> (vertex a, vertex b): N = up-right, E = down-right, S = down-left, W = up-left
    edges = [(top, right), (right, bottom), (bottom, left), (left, top)]
    inset = 0.38
    wedges = []
    for bit in range(4):
        if mask & (1 << bit):
            a, b = edges[bit]
            a2 = (a[0] + (center[0] - a[0]) * inset, a[1] + (center[1] - a[1]) * inset)
            b2 = (b[0] + (center[0] - b[0]) * inset, b[1] + (center[1] - b[1]) * inset)
            wedges.append([a, b, b2, a2])
    base_fn = checker(COLORS[base])
    other_fn = checker(COLORS[other])

    def inside(poly, x, y):
        n, c, j = len(poly), False, len(poly) - 1
        for i in range(n):
            xi, yi = poly[i]
            xj, yj = poly[j]
            if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi + 1e-9) + xi:
                c = not c
            j = i
        return c

    def fill(x, y):
        for w in wedges:
            if inside(w, x + 0.5, y + 0.5):
                return other_fn(x, y)
        return base_fn(x, y)

    return render(pts, fill)


def wall_tile(de, ds):
    """Flat top plus a right wall of de steps and a left wall of ds steps, as one sprite."""
    pts = [(0, -STEP), (TILE_W // 2, 0), (TILE_W // 2, STEP * de), (0, STEP + STEP * de),
           (0, STEP + STEP * ds), (-TILE_W // 2, STEP * ds), (-TILE_W // 2, 0)]
    top = checker(COLORS[WALL_TOP_COLOR])
    right_c = shade(COLORS["cliff"], 1.0)
    left_c = shade(COLORS["cliff"], 0.72)

    def fill(x, y):
        px, py = x + 0.5, y + 0.5
        if abs(px) / (TILE_W / 2.0) + abs(py) / float(STEP) <= 1.0:
            return top(x, y)
        if px >= 0:
            depth = py - (STEP - px / 2.0)  # below the down-right edge of the top
            base = right_c
        else:
            depth = py - (STEP + px / 2.0)  # below the down-left edge of the top
            base = left_c
        # a darker line at every height step so the wall reads as stacked levels
        if depth >= 0 and int(depth) % STEP == STEP - 1:
            return shade(base, 0.8)
        return base

    return render(pts, fill)


def ramp_tile(heights):
    tl, tr, br, bl = heights
    pts = [(0, -STEP - STEP * tl), (TILE_W // 2, -STEP * tr), (0, STEP - STEP * br), (-TILE_W // 2, -STEP * bl)]
    ys = [q[1] for q in pts]
    if max(ys) == min(ys):
        # The steepest slopes are seen exactly edge-on in a 2:1 isometric view, so the surface collapses to a
        # line on screen. Draw a thin sliver so the tile is still visible and selectable in the editor.
        y0 = ys[0]
        pts = [(0, y0 - 2), (TILE_W // 2, y0), (0, y0 + 2), (-TILE_W // 2, y0)]
    f = 0.82 + 0.12 * (sum(heights) / 4.0) + (0.10 if (tl + tr) > (bl + br) else 0.0)
    layers = []

    # Side skirts: where the ramp rises above the flat neighbour on a side the camera can see (down-right and
    # down-left), that side is a triangular cliff face. Without it there is a hole beside the ramp.
    if tr > 0 or br > 0:
        layers.append(([(TILE_W // 2, -STEP * tr), (0, STEP - STEP * br), (0, STEP), (TILE_W // 2, 0)],
                       lambda x, y: shade(COLORS["cliff"], 1.0)))
    if br > 0 or bl > 0:
        layers.append(([(0, STEP - STEP * br), (-TILE_W // 2, -STEP * bl), (-TILE_W // 2, 0), (0, STEP)],
                       lambda x, y: shade(COLORS["cliff"], 0.72)))

    layers.append((pts, checker(shade(COLORS[RAMP_COLOR], f))))
    return render_layers(layers)


def main():
    frames = []  # (image, offset, template dict)
    templates = []

    def add(img_off, **tpl):
        img, off = img_off
        tpl["frame"] = len(frames)
        frames.append((img, off))
        templates.append(tpl)

    for name, terrain, ckey, tid in BASE:
        add(render(diamond_points(), checker(COLORS[ckey])), id=tid, category="Placeholder Base", terrain=terrain,
            color=COLORS[ckey], name=name)

    for category, base, other, first in EDGE_SETS:
        for mask in range(16):
            add(edge_tile(base, other, mask), id=first + mask, category=category, terrain="Clear",
                color=COLORS[base], name="%s edge %d" % (base, mask))

    for i, heights in enumerate(RAMPS):
        add(ramp_tile(heights), id=RAMP_FIRST_ID + i, category="Placeholder Ramps", terrain="Clear",
            color=shade(COLORS[RAMP_COLOR], 0.9), name="Ramp %d" % (i + 1), ramp=i + 1)

    small_count = len(frames)
    for de in range(MAX_DIFF + 1):
        for ds in range(MAX_DIFF + 1):
            if de == 0 and ds == 0:
                continue
            add(wall_tile(de, ds), id=WALL_FIRST_ID + de * (MAX_DIFF + 1) + ds, category="Placeholder Cliffs",
                terrain="Cliff", color=COLORS["cliff"], name="Cliff wall %d,%d" % (de, ds))

    # Lay frames out on a grid. The first block is 64 x 64 cells; the cliff walls are taller, so they get 64 x 160 cells
    cols = 16
    cell = 64
    tall = 30 + STEP * MAX_DIFF + 10
    rows = (small_count + cols - 1) // cols
    tall_rows = (len(frames) - small_count + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * cell, rows * cell + tall_rows * tall), (0, 0, 0, 0))
    info = PngInfo()
    for i, (img, off) in enumerate(frames):
        if i < small_count:
            x, y = (i % cols) * cell, (i // cols) * cell
        else:
            j = i - small_count
            x, y = (j % cols) * cell, rows * cell + (j // cols) * tall
        sheet.paste(img, (x, y))
        info.add_text("Frame[%d]" % i, "%d,%d,%d,%d;%s,%s" % (x, y, img.width, img.height, off[0], off[1]))
    os.makedirs(os.path.dirname(SHEET), exist_ok=True)
    sheet.save(SHEET, pnginfo=info)

    # Reuse the terrain-type block from the temperate tileset so every type the rules refer to exists
    src = open(TEMPERATE, newline="").read().replace("\r\n", "\n")
    m = re.search(r"\nTerrain:\n(.*?)\nTemplates:", src, re.S)
    terrain_block = m.group(1)

    categories = ["Placeholder Base", "Placeholder Grass-Dirt", "Placeholder Grass-Sand",
                  "Placeholder Grass-Water", "Placeholder Dirt-Sand", "Placeholder Ramps", "Placeholder Cliffs"]
    out = ["General:",
           "\tName: Placeholder",
           "\tId: PLACEHOLDER",
           "\tExtensions: .png",
           "\tHeightDebugColors: 00000080, 00004480, 00008880, 0000CC80, 0000FF80, 4400CC80, 88008880, CC004480, FF110080, FF550080, FF990080, FFDD0080, DDFF0080, 99FF0080, 55FF0080, 11FF0080",
           "\tEditorTemplateOrder: " + ", ".join(categories),
           "\tSheetSize: 1024",
           "\tEnableDepth: false",
           "",
           "Terrain:",
           terrain_block,
           "",
           "Templates:"]
    for t in templates:
        out.append("\tTemplate@%d:" % t["id"])
        out.append("\t\tCategories: %s" % t["category"])
        out.append("\t\tId: %d" % t["id"])
        out.append("\t\tImages: %s" % SHEET_NAME)
        out.append("\t\tFrames: %d" % t["frame"])
        out.append("\t\tSize: 1, 1")
        out.append("\t\tTiles:")
        out.append("\t\t\t0: %s" % t["terrain"])
        if "ramp" in t:
            out.append("\t\t\t\tRampType: %d" % t["ramp"])
        out.append("\t\t\t\tMinColor: %s" % hexcol(shade(t["color"], 0.95)))
        out.append("\t\t\t\tMaxColor: %s" % hexcol(shade(t["color"], 1.05)))
    open(TILESET, "w", newline="").write("\n".join(out) + "\n")
    print("Wrote %s (%d frames) and %s (%d templates)" % (SHEET, len(frames), TILESET, len(templates)))


if __name__ == "__main__":
    sys.exit(main())
