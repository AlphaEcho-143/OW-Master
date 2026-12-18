#!/usr/bin/env python3
"""Generates one of the map editor tilesets: an RGBA PNG sheet, a depth sheet, and the tileset yaml.

Usage (from the repository root):   python tools/make_tileset.py placeholder
                                    python tools/make_tileset.py scorched
                                    python tools/make_tileset.py ashen
Needs Pillow and numpy:             python -m pip install pillow numpy

  placeholder  flat-coloured tiles, for testing the editor tools      -> placeholder.yaml, placeholder-tiles.png, placeholder-depth.png
  scorched     the same tiles under another name, as a starting point  -> scorched.yaml, scorched-tiles.png, scorched-depth.png
               for a hand-made tileset. Once you start editing its pictures or yaml, do not run this for it again: it would
               write over your work.
  ashen        painted ground (art_lib.py): ash, gravel, volcanic sand, with several pictures of each ground tile

The yaml goes in mods/ra2/tilesets and the sheets in mods/ra2/bits. Each sheet has a matching depth sheet. The engine draws terrain
with a depth buffer, and a tile that is more than a flat diamond (a ramp) only sorts correctly against its neighbours and against
units if every pixel says how far away it is. The tiles do not declare ZOffset or ZRamp: the tile cache looks a frame's settings up by its
frame number, so declaring them would give them to the frames numbered like a tile (frame 0, and the picture variants) and to no other
frame, and the ground would sort differently from the roads and edges laid over it. Each depth byte is (15 - z) * 255 / 256, where z is the pixel's world-Y distance from the cell centre in pixels: the ground
plane is z = screen y, and a ramp surface is z = the y of the flat cell point it lifts.

Template ids
------------
    0-8    the plain ground: grass, dirt, sand, rough, water, pavement (concrete), rock, cliff, and the rim (8)
    9      the alternate rim. It is the rim, but the CliffFaceRenderer draws the cliff under it with the alternate textures
    16-79  edge sets for grass-dirt, grass-sand, grass-water and dirt-sand, 16 tiles each
    80-95  dirt-water
    100-199  ramps: 100-119 grass ramps, then dirt 120, sand 140, rough 160 and pavement 180
    200-459  hidden aliases of the rim and the ramps, so maps made with older tiles still load
    460-475 sand-water, 480-495 concrete-grass, 500-515 concrete-dirt, 520-535 concrete-sand

Edge sets are indexed by a 4-bit mask of which neighbours are the "other" terrain:
    bit 0 (1) = cell y-1, the up-right edge     bit 1 (2) = cell x+1, the down-right edge
    bit 2 (4) = cell y+1, the down-left edge    bit 3 (8) = cell x-1, the up-left edge
Template id = set base id + mask, so the autotiler only has to compute the mask. The tile of the BASE terrain is the one that has
the edge: a dirt-water tile is a dirt tile with water showing along the sides that touch water.

There are no cliff wall tiles. A cliff is a flat impassable "rim" tile (id 8 or 9) on the high cells, and the CliffFaceRenderer
world trait draws the faces between cells of different heights from the heights alone, so any drop of any height works with the
same tiles.
"""
import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw
from PIL.PngImagePlugin import PngInfo

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import art_lib  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BITS = os.path.join(ROOT, "mods", "ra2", "bits")
TILESETS = os.path.join(ROOT, "mods", "ra2", "tilesets")
TEMPERATE = os.path.join(TILESETS, "temperat.yaml")

TILE_W, TILE_H, STEP = 60, 30, 15  # one height step is 15 px on screen
SS = 4  # supersampling for clean diamond edges

FLAT_COLORS = {
    "grass": (92, 154, 58),
    "dirt": (139, 107, 62),
    "sand": (216, 194, 122),
    "rough": (74, 110, 48),
    "water": (47, 111, 181),
    "pavement": (138, 138, 138),
    "rock": (106, 106, 106),
    "cliff": (90, 72, 56),
    "rim": (87, 146, 55),
    "rimalt": (150, 120, 60),
}

# (display key, terrain type, colour key, template id)
BASE = [
    ("grass", "Clear", "grass", 0),
    ("dirt", "Clear", "dirt", 1),
    ("sand", "Clear", "sand", 2),
    ("rough", "Rough", "rough", 3),
    ("water", "Water", "water", 4),
    ("pavement", "Road", "pavement", 5),
    ("rock", "Impassable", "rock", 6),
    ("cliff", "Cliff", "cliff", 7),
    ("rim", "Cliff", "rim", 8),
    ("rimalt", "Cliff", "rimalt", 9),
]

# (base colour key, other colour key, first template id). The base terrain's tile is the one that shows the edge.
EDGE_SETS = [
    ("grass", "dirt", 16),
    ("grass", "sand", 32),
    ("grass", "water", 48),
    ("dirt", "sand", 64),
    ("dirt", "water", 80),
    ("sand", "water", 460),
    ("pavement", "grass", 480),
    ("pavement", "dirt", 500),
    ("pavement", "sand", 520),
]

# Hidden aliases of the rim / ramp frames, so maps made with the old wall and ramp-drop tiles still load
LEGACY_WALL_FIRST_ID = 200
LEGACY_WALL_COUNT = 81
LEGACY_RAMP_DROP_FIRST_ID = 300
LEGACY_RAMP_DROP_COUNT = 160

RAMP_FIRST_ID = 100
RAMP_COLOR = "grass"
# Ramps in the other walkable terrains: (colour key, terrain type, first template id)
RAMP_VARIANTS = [
    ("dirt", "Clear", 120),
    ("sand", "Clear", 140),
    ("rough", "Rough", 160),
    ("pavement", "Road", 180),
]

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


# ---------------------------------------------------------------------------------------------------------------- looks


class FlatLook:
    """Flat colours with a faint checker, so single tiles and their edges are easy to see in the editor."""
    soft_edges = False
    variants = {}

    def __init__(self, names):
        self.names = names

    def colors(self, ckey, variant, gx, gy):
        base = np.array(FLAT_COLORS[ckey], dtype=float)
        light = ((np.floor(gx / 2).astype(int) + np.floor(gy / 2).astype(int)) % 2 == 0)
        return base[None, :] * np.where(light, 1.04, 0.96)[:, None]


class AshenLook:
    """Painted ground from art_lib."""
    soft_edges = True
    variants = art_lib.VARIANTS

    def __init__(self, names):
        self.names = names

    def colors(self, ckey, variant, gx, gy):
        return art_lib.ground_colors(ckey, variant, gx, gy)


THEMES = {
    "placeholder": dict(name="Placeholder", id="PLACEHOLDER", file="placeholder", look=FlatLook, label="Placeholder",
                        names=dict(grass="Grass", dirt="Dirt", sand="Sand", rough="Rough", water="Water", pavement="Concrete",
                                   rock="Rock (impassable)", cliff="Cliff face", rim="Cliff rim (impassable grass)",
                                   rimalt="Cliff rim (alternate)")),
    "scorched": dict(name="Scorched", id="SCORCHED", file="scorched", look=FlatLook, label="Scorched",
                     names=dict(grass="Grass", dirt="Dirt", sand="Sand", rough="Rough", water="Water", pavement="Concrete",
                                rock="Rock (impassable)", cliff="Cliff face", rim="Cliff rim (impassable grass)",
                                rimalt="Cliff rim (alternate)")),
    "ashen": dict(name="Ashen", id="ASHEN", file="ashen", look=AshenLook, label="Ashen",
                  names=dict(grass="Ash", dirt="Gravel", sand="Volcanic sand", rough="Rough ash", water="Water", pavement="Concrete",
                             rock="Basalt (impassable)", cliff="Cliff face", rim="Cliff rim (impassable ash)",
                             rimalt="Cliff rim (alternate)")),
}


# -------------------------------------------------------------------------------------------------------------- drawing


def shade_color(c, f):
    return tuple(max(0, min(255, int(v * f))) for v in c)


def hexcol(c):
    return "%02X%02X%02X" % tuple(int(v) for v in c)


def diamond_points():
    # relative to the cell origin (centre of the flat diamond), y down
    return [(0, -STEP), (TILE_W // 2, 0), (0, STEP), (-TILE_W // 2, 0)]


def depth_bytes(z):
    """Depth sheet values for pixels whose world-Y distance from the cell centre is z pixels (tiles are drawn with
    their quad at z = +STEP, and the shader moves each pixel back by 256/255 pixels per byte)."""
    return np.clip(np.round((STEP - z) * 255.0 / 256.0), 0, 255).astype(np.uint8)


def render(points, colors_fn, surface=None):
    """points: polygon in cell-origin coordinates. colors_fn(gx, gy) gives an (N, 3) array of colours for N pixels, given the
    ground-plane position each pixel shows. surface(x, y) gives (z, gx, gy) for a pixel of a slope; with none, the pixel is flat
    ground. Returns (image, offset, depth) with a hard-edged alpha."""
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    minx, maxx, miny, maxy = int(min(xs)), int(max(xs)), int(min(ys)), int(max(ys))
    w, h = maxx - minx, maxy - miny
    big = Image.new("L", (w * SS, h * SS), 0)
    ImageDraw.Draw(big).polygon([((x - minx) * SS, (y - miny) * SS) for x, y in points], fill=255)
    mask = np.array(big.resize((w, h), Image.BOX)) >= 128
    iy, ix = np.nonzero(mask)
    sx = ix + minx
    sy = iy + miny
    if surface is None:
        z = sy + 0.5
        gx = sx + 0.5
        gy = sy + 0.5
    else:
        got = [surface(int(x), int(y)) for x, y in zip(sx, sy)]
        z = np.array([g[0] for g in got])
        gx = np.array([g[1] for g in got])
        gy = np.array([g[2] for g in got])
    rgb = np.clip(colors_fn(gx, gy), 0, 255).astype(np.uint8)
    img = np.zeros((h, w, 4), dtype=np.uint8)
    img[iy, ix, :3] = rgb
    img[iy, ix, 3] = 255
    depth = np.zeros((h, w), dtype=np.uint8)
    depth[iy, ix] = depth_bytes(z)
    return Image.fromarray(img, "RGBA"), ((minx + maxx) / 2.0, (miny + maxy) / 2.0), Image.fromarray(depth, "L")


def edge_tile(look, base, other, mask):
    def colors(gx, gy):
        cb = look.colors(base, 0, gx, gy)
        co = look.colors(other, 0, gx, gy)
        m, wet = art_lib.edge_blend(gx, gy, mask, look.soft_edges, seed=hash_seed(base, other))
        if other == "water":
            cb = cb * (1.0 - 0.30 * wet)[:, None]
        return cb + (co - cb) * m[:, None]

    return render(diamond_points(), colors)


def hash_seed(a, b):
    return sum(ord(c) * (i + 3) for i, c in enumerate(a + "-" + b)) % 997


_ramp_surfaces = {}


def ramp_surface(heights):
    """The polygon of a ramp tile and a function giving (z, ground x, ground y) for each of its pixels. The ramp surface is the
    flat cell diamond lifted by the corner heights: each point of it is as far away as the flat point it came from, and
    shows the ground texture of that flat point."""
    if heights in _ramp_surfaces:
        return _ramp_surfaces[heights]
    tl, tr, br, bl = heights
    pts = [(0, -STEP - STEP * tl), (TILE_W // 2, -STEP * tr), (0, STEP - STEP * br), (-TILE_W // 2, -STEP * bl)]
    ys = [q[1] for q in pts]
    if max(ys) == min(ys):
        # The steepest slopes are seen exactly edge-on in a 2:1 isometric view, so the surface collapses to a
        # line on screen. Draw a thin sliver so the tile is still visible and selectable in the editor.
        y0 = ys[0]
        pts = [(0, y0 - 2), (TILE_W // 2, y0), (0, y0 + 2), (-TILE_W // 2, y0)]
    zmap = {}
    n = 160
    for i in range(n + 1):
        for j in range(n + 1):
            u, v = i / float(n), j / float(n)
            e = STEP * (tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v)
            gx = (TILE_W / 2.0) * (u - v)
            gy = -STEP + STEP * (u + v)
            key = (int(np.floor(gx)), int(np.floor(gy - e)))
            z = gy
            if key not in zmap or z > zmap[key][0]:
                zmap[key] = (z, gx, gy)

    def surface(x, y):
        if (x, y) in zmap:
            return zmap[(x, y)]
        # the collapsed (edge-on) slopes and pixels that the polygon edge claimed but no sample hit
        best = None
        for r in range(1, 5):
            for dx in range(-r, r + 1):
                for dy in range(-r, r + 1):
                    hit = zmap.get((x + dx, y + dy))
                    if hit is not None and (best is None or hit[0] > best[0]):
                        best = hit
            if best is not None:
                return best
        return (y + 0.5, x + 0.5, y + 0.5)

    _ramp_surfaces[heights] = (pts, surface)
    return _ramp_surfaces[heights]


def ramp_tile(look, heights, ckey):
    tl, tr, br, bl = heights
    pts, surface = ramp_surface(heights)
    f = 0.82 + 0.12 * (sum(heights) / 4.0) + (0.10 if (tl + tr) > (bl + br) else 0.0)
    return render(pts, lambda gx, gy: look.colors(ckey, 0, gx, gy) * f, surface)


# ------------------------------------------------------------------------------------------------------------- the build


def average_color(img):
    a = np.array(img)
    sel = a[..., 3] > 0
    return tuple(int(v) for v in a[..., :3][sel].mean(axis=0))


def build(theme_key):
    theme = THEMES[theme_key]
    look = theme["look"](theme["names"])
    label = theme["label"]
    names = theme["names"]
    fname = theme["file"]
    sheet_name = fname + "-tiles.png"
    depth_name = fname + "-depth.png"
    frames = []  # (image, offset, depth image)
    templates = []

    def add_frame(img_off):
        img, off, depth = img_off
        frames.append((img, off, depth))
        return len(frames) - 1

    cat_base = label + " Base"
    for key, terrain, ckey, tid in BASE:
        n = look.variants.get(ckey, 1)
        idx = []
        cols = []
        for v in range(n):
            frame = render(diamond_points(), lambda gx, gy, v=v: look.colors(ckey, v, gx, gy))
            idx.append(add_frame(frame))
            cols.append(average_color(frame[0]))
        templates.append(dict(id=tid, category=cat_base, terrain=terrain, colors=cols, name=names[key], frames=idx,
                              pickany=n > 1))

    categories = [cat_base]
    for base, other, first in EDGE_SETS:
        cat = "%s %s-%s" % (label, short_name(theme, base), short_name(theme, other))
        categories.append(cat)
        for mask in range(16):
            frame = edge_tile(look, base, other, mask)
            templates.append(dict(id=first + mask, category=cat, terrain="Clear", colors=[average_color(frame[0])],
                                  name="%s edge %d" % (names[base], mask), frames=[add_frame(frame)]))

    ramp_cat = label + " Ramps"
    categories.append(ramp_cat)
    for i, heights in enumerate(RAMPS):
        frame = ramp_tile(look, heights, RAMP_COLOR)
        templates.append(dict(id=RAMP_FIRST_ID + i, category=ramp_cat, terrain="Clear", colors=[average_color(frame[0])],
                              name="Ramp %d" % (i + 1), frames=[add_frame(frame)], ramp=i + 1))

    # Ramps in the other terrains, hidden from the picker (empty category): the tools and the paint brush place them
    for ckey, terrain, first in RAMP_VARIANTS:
        for i, heights in enumerate(RAMPS):
            frame = ramp_tile(look, heights, ckey)
            templates.append(dict(id=first + i, category="", terrain=terrain, colors=[average_color(frame[0])],
                                  name="%s ramp %d" % (names[ckey], i + 1), frames=[add_frame(frame)], ramp=i + 1))

    # Hidden aliases for maps made with the old tiles: same frame as the rim (a flat impassable tile), or as the plain ramp of that type
    rim = next(t for t in templates if t["id"] == 8)
    for i in range(LEGACY_WALL_COUNT):
        templates.append(dict(id=LEGACY_WALL_FIRST_ID + i, category="", terrain="Cliff", colors=rim["colors"],
                              name="Legacy cliff wall", frames=rim["frames"]))
    for i in range(LEGACY_RAMP_DROP_COUNT):
        src = next(x for x in templates if x["id"] == RAMP_FIRST_ID + i % 20)
        templates.append(dict(id=LEGACY_RAMP_DROP_FIRST_ID + i, category="", terrain="Clear", colors=src["colors"],
                              name="Legacy ramp", ramp=i % 20 + 1, frames=src["frames"]))

    # Lay frames out on a grid of 64 x 64 cells
    cols_n = 16
    cell = 64
    rows = (len(frames) + cols_n - 1) // cols_n
    sheet = Image.new("RGBA", (cols_n * cell, rows * cell), (0, 0, 0, 0))
    depth_sheet = Image.new("P", sheet.size, 0)
    depth_sheet.putpalette([v for i in range(256) for v in (i, i, i)])
    info = PngInfo()
    for i, (img, off, depth) in enumerate(frames):
        x, y = (i % cols_n) * cell, (i // cols_n) * cell
        sheet.paste(img, (x, y))
        depth_sheet.paste(depth, (x, y))
        info.add_text("Frame[%d]" % i, "%d,%d,%d,%d;%s,%s" % (x, y, img.width, img.height, off[0], off[1]))
    os.makedirs(BITS, exist_ok=True)
    sheet.save(os.path.join(BITS, sheet_name), pnginfo=info)
    # The depth sheet is a paletted 8-bit PNG so the engine reads it as raw single-channel frames, with the same
    # frame regions as the colour sheet
    depth_sheet.save(os.path.join(BITS, depth_name), pnginfo=info)

    # Reuse the terrain-type block from the temperate tileset so every type the rules refer to exists
    src = open(TEMPERATE, newline="").read().replace("\r\n", "\n")
    terrain_block = re.search(r"\nTerrain:\n(.*?)\nTemplates:", src, re.S).group(1)

    out = ["General:",
           "\tName: " + theme["name"],
           "\tId: " + theme["id"],
           "\tExtensions: .png",
           "\tHeightDebugColors: 00000080, 00004480, 00008880, 0000CC80, 0000FF80, 4400CC80, 88008880, CC004480, FF110080, FF550080, FF990080, FFDD0080, DDFF0080, 99FF0080, 55FF0080, 11FF0080",
           "\tEditorTemplateOrder: " + ", ".join(categories),
           "\tSheetSize: 2048",
           "\tEnableDepth: true",
           "",
           "Terrain:",
           terrain_block,
           "",
           "Templates:"]
    for t in templates:
        out.append("\tTemplate@%d:" % t["id"])
        out.append(("\t\tCategories: %s" % t["category"]).rstrip())
        out.append("\t\tId: %d" % t["id"])
        out.append("\t\tImages: %s" % sheet_name)
        out.append("\t\tDepthImages: %s" % depth_name)
        out.append("\t\tFrames: %s" % ", ".join(str(f) for f in t["frames"]))
        out.append("\t\tSize: 1, 1")
        if t.get("pickany"):
            out.append("\t\tPickAny: True")
        out.append("\t\tTiles:")
        for k, color in enumerate(t["colors"]):
            out.append("\t\t\t%d: %s" % (k, t["terrain"]))
            if "ramp" in t:
                out.append("\t\t\t\tRampType: %d" % t["ramp"])
            # Every pixel carries its own depth, so the quad itself is flat and sits at the front edge of the cell, as in the
            # stock RA2 tilesets
            out.append("\t\t\t\tMinColor: %s" % hexcol(shade_color(color, 0.95)))
            out.append("\t\t\t\tMaxColor: %s" % hexcol(shade_color(color, 1.05)))
    path = os.path.join(TILESETS, fname + ".yaml")
    open(path, "w", newline="").write("\n".join(out) + "\n")
    print("Wrote %s (%d frames, %d x %d) and %s (%d templates)" % (os.path.join(BITS, sheet_name), len(frames), sheet.width,
                                                                    sheet.height, path, len(templates)))


def short_name(theme, key):
    return {"grass": "Grass", "dirt": "Dirt", "sand": "Sand", "water": "Water", "pavement": "Concrete"}[key] \
        if theme["look"] is FlatLook else \
        {"grass": "Ash", "dirt": "Gravel", "sand": "Volcanic", "water": "Water", "pavement": "Concrete"}[key]


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    if len(argv) != 1 or argv[0] not in THEMES:
        print("Usage: make_tileset.py [%s]" % "|".join(THEMES))
        return 1
    build(argv[0])
    return 0


if __name__ == "__main__":
    sys.exit(main())
