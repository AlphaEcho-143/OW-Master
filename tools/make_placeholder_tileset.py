#!/usr/bin/env python3
"""Generates the PLACEHOLDER tileset: one RGBA PNG sheet plus mods/ra2/tilesets/placeholder.yaml.

Usage (from the repository root):   python tools/make_placeholder_tileset.py
Needs Pillow:                       python -m pip install pillow

It also writes mods/ra2/bits/placeholder-depth.png, a per-pixel depth sheet. The engine draws terrain with a depth buffer,
and a tile that is more than a flat diamond (a cliff wall, a ramp with side faces) only sorts correctly against its
neighbours and against units if every pixel says how far away it is. Every tile is declared with ZRamp 0 and ZOffset -15
(the way the stock RA2 tilesets do it), and each depth byte is (15 - z) * 255 / 256, where z is the pixel's world-Y
distance from the cell centre in pixels: the ground plane is z = screen y, a vertical wall face is z = the y of its base
edge, and a ramp surface is z = the y of the flat cell point it lifts.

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
DEPTH_SHEET = os.path.join(ROOT, "mods", "ra2", "bits", "placeholder-depth.png")

SHEET_NAME = "placeholder-tiles.png"
DEPTH_SHEET_NAME = "placeholder-depth.png"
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

# Ramps that also carry cliff faces for a drop to the east (dE) and/or south (dS) of the ramp cell, for ramps at the
# foot of one cliff that sit on the edge of another. Template id = RAMP_DROP_FIRST_ID + (dE * (MAX_RAMP_DROP + 1) + dS - 1) * 20 + type - 1.
RAMP_DROP_FIRST_ID = 300
MAX_RAMP_DROP = 2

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


def depth_byte(z):
    """Depth sheet value for a pixel whose world-Y distance from the cell centre is z pixels (tiles are drawn with
    their quad at z = +STEP, and the shader moves each pixel back by 256/255 pixels per byte)."""
    return max(0, min(255, int(round((STEP - z) * 255.0 / 256.0))))


def flat_z(x, y):
    # the ground plane: the screen y of a point on the flat diamond is its world-Y distance from the cell centre
    return y + 0.5


def wall_z(x, y):
    """Depth of the cliff face a pixel belongs to: a vertical face stands on the cell edge, so every pixel of it is as
    far away as the point of that edge it hangs from. x >= 0 is the down-right face, x < 0 the down-left one."""
    px = x + 0.5
    return STEP - px / 2.0 if px >= 0 else STEP + px / 2.0


def render(points, fill_fn, z_fn=flat_z):
    """points: polygon in cell-origin coordinates. Returns (image, offset, depth) with a hard-edged alpha."""
    return render_layers([(points, fill_fn, z_fn)])


def render_layers(layers):
    """layers: [(polygon, fill_fn, z_fn)], drawn in order so later ones cover earlier ones.
    Returns (image, offset, depth) where offset is the sprite centre relative to the cell origin and depth is the
    matching 8-bit depth image."""
    xs = [p[0] for layer in layers for p in layer[0]]
    ys = [p[1] for layer in layers for p in layer[0]]
    minx, maxx, miny, maxy = int(min(xs)), int(max(xs)), int(min(ys)), int(max(ys))
    w, h = maxx - minx, maxy - miny
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    depth = Image.new("L", (w, h), 0)
    px = img.load()
    dp = depth.load()
    for points, fill_fn, z_fn in layers:
        big = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(big)
        d.polygon([((x - minx) * SS, (y - miny) * SS) for x, y in points], fill=(255, 255, 255, 255))
        mp = big.resize((w, h), Image.BOX).split()[3].point(lambda a: 255 if a >= 128 else 0).load()
        for y in range(h):
            for x in range(w):
                if mp[x, y]:
                    px[x, y] = fill_fn(x + minx, y + miny) + (255,)
                    dp[x, y] = depth_byte(z_fn(x + minx, y + miny))
    return img, ((minx + maxx) / 2.0, (miny + maxy) / 2.0), depth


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
        # A side with no wall (its neighbour is not lower) gets the top colour on the few edge pixels the outline
        # catches, or they show as a dotted cliff-coloured line along the edge of the plateau
        if (px >= 0 and de == 0) or (px < 0 and ds == 0):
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

    def z_fn(x, y):
        if abs(x + 0.5) / (TILE_W / 2.0) + abs(y + 0.5) / float(STEP) <= 1.0:
            return flat_z(x, y)
        if (x + 0.5 >= 0 and de == 0) or (x + 0.5 < 0 and ds == 0):
            return flat_z(x, y)
        return wall_z(x, y)

    return render(pts, fill, z_fn)


def ramp_tile(heights, de=0, ds=0):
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

    right_c = shade(COLORS["cliff"], 1.0)
    left_c = shade(COLORS["cliff"], 0.72)
    # Where the ramp rises above the flat ground beside it, the gap is the side of the slope, not a cliff. Colour it as
    # darker ground so a run of ramps doesn't show a brown triangle between every pair of tiles.
    slope_r = shade(COLORS[RAMP_COLOR], 0.70)
    slope_l = shade(COLORS[RAMP_COLOR], 0.58)

    def face(base, edge_y):
        # a darker line at every height step below the top edge of the face, like the cliff wall tiles
        def fill(x, y):
            depth = y - edge_y(x)
            if depth >= 0 and int(depth) % STEP == STEP - 1:
                return shade(base, 0.8)
            return base
        return fill

    # Side of the slope, on the two sides the camera can see (down-right and down-left)
    if tr > 0 or br > 0:
        layers.append(([(TILE_W // 2, -STEP * tr), (0, STEP - STEP * br), (0, STEP), (TILE_W // 2, 0)],
                       lambda x, y: slope_r))
    if br > 0 or bl > 0:
        layers.append(([(0, STEP - STEP * br), (-TILE_W // 2, -STEP * bl), (-TILE_W // 2, 0), (0, STEP)],
                       lambda x, y: slope_l))

    # Real cliff faces: where the cell beside the ramp is dE / dS steps lower, the face runs down to it
    if de > 0:
        layers.append(([(TILE_W // 2, 0), (0, STEP), (0, STEP + STEP * de), (TILE_W // 2, STEP * de)],
                       face(right_c, lambda x: STEP - x / 2.0)))
    if ds > 0:
        layers.append(([(0, STEP), (-TILE_W // 2, 0), (-TILE_W // 2, STEP * ds), (0, STEP + STEP * ds)],
                       face(left_c, lambda x: STEP + x / 2.0)))

    # The ramp surface is the flat cell diamond lifted by the corner heights. Each point of it is as far away as the
    # flat point it came from, so sample the diamond finely, lift each sample, and record that distance on the pixel
    # the lifted point lands on.
    zmap = {}
    n = 160
    for i in range(n + 1):
        for j in range(n + 1):
            u, v = i / float(n), j / float(n)
            e = STEP * (tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v)
            sx = (TILE_W / 2.0) * (u - v)
            sy = -STEP + STEP * (u + v) - e
            key = (int(sx // 1), int(sy // 1))
            z = -STEP + STEP * (u + v)
            if key not in zmap or z > zmap[key]:
                zmap[key] = z

    def surface_z(x, y):
        if (x, y) in zmap:
            return zmap[(x, y)]
        # the collapsed (edge-on) slopes and pixels that the polygon edge claimed but no sample hit
        best = None
        for r in range(1, 5):
            for dx in range(-r, r + 1):
                for dy in range(-r, r + 1):
                    z = zmap.get((x + dx, y + dy))
                    if z is not None and (best is None or z > best):
                        best = z
            if best is not None:
                return best
        return flat_z(x, y)

    layers = [(pts_, fill_, wall_z) for pts_, fill_ in layers]
    layers.append((pts, checker(shade(COLORS[RAMP_COLOR], f)), surface_z))
    return render_layers(layers)


def main():
    frames = []  # (image, offset, depth image)
    templates = []

    def add(img_off, **tpl):
        img, off, depth = img_off
        tpl["frame"] = len(frames)
        frames.append((img, off, depth))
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

    for de in range(MAX_RAMP_DROP + 1):
        for ds in range(MAX_RAMP_DROP + 1):
            if de == 0 and ds == 0:
                continue
            for i, heights in enumerate(RAMPS):
                add(ramp_tile(heights, de, ds),
                    id=RAMP_DROP_FIRST_ID + (de * (MAX_RAMP_DROP + 1) + ds - 1) * 20 + i,
                    category="Placeholder Ramp Drops", terrain="Clear",
                    color=shade(COLORS[RAMP_COLOR], 0.9), name="Ramp %d, drop %d,%d" % (i + 1, de, ds), ramp=i + 1)

    # Lay frames out on a grid. The first block is 64 x 64 cells; the cliff walls are taller, so they get 64 x 160 cells
    cols = 16
    cell = 64
    tall = 30 + STEP * MAX_DIFF + 10
    rows = (small_count + cols - 1) // cols
    tall_rows = (len(frames) - small_count + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * cell, rows * cell + tall_rows * tall), (0, 0, 0, 0))
    depth_sheet = Image.new("P", sheet.size, 0)
    depth_sheet.putpalette([v for i in range(256) for v in (i, i, i)])
    info = PngInfo()
    for i, (img, off, depth) in enumerate(frames):
        if i < small_count:
            x, y = (i % cols) * cell, (i // cols) * cell
        else:
            j = i - small_count
            x, y = (j % cols) * cell, rows * cell + (j // cols) * tall
        sheet.paste(img, (x, y))
        depth_sheet.paste(depth, (x, y))
        info.add_text("Frame[%d]" % i, "%d,%d,%d,%d;%s,%s" % (x, y, img.width, img.height, off[0], off[1]))
    os.makedirs(os.path.dirname(SHEET), exist_ok=True)
    sheet.save(SHEET, pnginfo=info)
    # The depth sheet is a paletted 8-bit PNG so the engine reads it as raw single-channel frames, with the same
    # frame regions as the colour sheet
    depth_sheet.save(DEPTH_SHEET, pnginfo=info)

    # Reuse the terrain-type block from the temperate tileset so every type the rules refer to exists
    src = open(TEMPERATE, newline="").read().replace("\r\n", "\n")
    m = re.search(r"\nTerrain:\n(.*?)\nTemplates:", src, re.S)
    terrain_block = m.group(1)

    categories = ["Placeholder Base", "Placeholder Grass-Dirt", "Placeholder Grass-Sand",
                  "Placeholder Grass-Water", "Placeholder Dirt-Sand", "Placeholder Ramps", "Placeholder Cliffs", "Placeholder Ramp Drops"]
    out = ["General:",
           "\tName: Placeholder",
           "\tId: PLACEHOLDER",
           "\tExtensions: .png",
           "\tHeightDebugColors: 00000080, 00004480, 00008880, 0000CC80, 0000FF80, 4400CC80, 88008880, CC004480, FF110080, FF550080, FF990080, FFDD0080, DDFF0080, 99FF0080, 55FF0080, 11FF0080",
           "\tEditorTemplateOrder: " + ", ".join(categories),
           "\tSheetSize: 1024",
           "\tEnableDepth: true",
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
        out.append("\t\tDepthImages: %s" % DEPTH_SHEET_NAME)
        out.append("\t\tFrames: %d" % t["frame"])
        out.append("\t\tSize: 1, 1")
        out.append("\t\tTiles:")
        out.append("\t\t\t0: %s" % t["terrain"])
        if "ramp" in t:
            out.append("\t\t\t\tRampType: %d" % t["ramp"])
        # Every pixel carries its own depth, so the quad itself is flat and sits at the front edge of the cell, as in the
        # stock RA2 tilesets
        out.append("\t\t\t\tZOffset: -15")
        out.append("\t\t\t\tZRamp: 0")
        out.append("\t\t\t\tMinColor: %s" % hexcol(shade(t["color"], 0.95)))
        out.append("\t\t\t\tMaxColor: %s" % hexcol(shade(t["color"], 1.05)))
    open(TILESET, "w", newline="").write("\n".join(out) + "\n")
    print("Wrote %s (%d frames) and %s (%d templates)" % (SHEET, len(frames), TILESET, len(templates)))


if __name__ == "__main__":
    sys.exit(main())
