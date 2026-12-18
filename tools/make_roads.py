#!/usr/bin/env python3
"""Generates the road tiles for the map editor tilesets, and adds their templates to the tileset yaml.

Usage (from the repository root, after make_tileset.py has written the tileset yaml):   python tools/make_roads.py
Needs Pillow and numpy:                                                                 python -m pip install pillow numpy

A road cell shows one road tile, chosen by the RoadLayer world trait from which of the four cells beside it are road too, and from the
shape of the ground under it. The tiles are drawn over the ground, so they are transparent outside the road and sit exactly where the
ground tile of the same shape sits. That is why the road runs cleanly over ramps: there is a road tile for flat ground and for every
ramp type, in all 16 combinations of connections.

Template ids (the same in every tileset; the RoadLayer trait has them as FlatTemplate and RampTemplate)
    600-615    flat ground, 600 + mask
    616-935    ramp type r (1-20), 616 + (r - 1) * 16 + mask
The mask is the same one the edge tiles use: 1 = the cell at y-1, 2 = x+1, 4 = y+1, 8 = x-1.

The sheets are plain PNGs (every frame's place is in the PNG's Frame[n] text chunks, as in the ground sheets), so they can be repainted
in an image editor. Placeholder and Scorched share road-tiles.png; Ashen has ashen-road-tiles.png. Running this again writes over the
sheets, and replaces the block between the ROADS markers at the end of each tileset yaml.
"""
import os
import sys

import numpy as np
from PIL import Image
from PIL.PngImagePlugin import PngInfo

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import art_lib  # noqa: E402
import make_tileset as mt  # noqa: E402

FLAT_FIRST = 600
RAMP_FIRST = 616
HALF_WIDTH = 0.30
BEGIN = "\t# ROADS-BEGIN (written by tools/make_roads.py)"
END = "\t# ROADS-END"

# colours: asphalt, worn shoulder, centre line
STYLES = {
    "road-tiles": dict(asphalt=(74, 74, 78), shoulder=(122, 112, 92), line=(228, 200, 72), tilesets=["placeholder", "scorched"]),
    "ashen-road-tiles": dict(asphalt=(48, 44, 46), shoulder=(100, 90, 84), line=(190, 152, 98), tilesets=["ashen"]),
}

# Arms: bit, direction in (u, v) cell space, where u runs along cell x and v along cell y
ARMS = [(1, (0.0, -1.0)), (2, (1.0, 0.0)), (4, (0.0, 1.0)), (8, (-1.0, 0.0))]


def road_pixels(style, u, v, mask):
    """Colour (N, 3) and alpha (N,) of the road at cell positions (u, v), both 0..1 across the cell."""
    px = u - 0.5
    py = v - 0.5
    dist = np.sqrt(px * px + py * py)  # the round pad in the middle, which also joins the arms
    dash = np.zeros_like(u, dtype=bool)
    for bit, (dx, dy) in ARMS:
        if not mask & bit:
            continue
        t = px * dx + py * dy
        lat = px * -dy + py * dx
        tc = np.clip(t, 0.0, 0.5)
        dist = np.minimum(dist, np.sqrt((t - tc) ** 2 + lat ** 2))
        dash |= (np.abs(lat) < 0.014) & (t > 0.14) & (t < 0.34)

    n = art_lib.fbm(u, v, 7, base=4, octaves=3)
    speck = art_lib.vnoise(u, v, 24, 24, 11)
    base = np.array(style["asphalt"], dtype=float)
    color = base[None, :] * (0.90 + 0.18 * n + 0.08 * (speck - 0.5))[:, None]

    shoulder = np.array(style["shoulder"], dtype=float)
    w = art_lib.smoothstep(HALF_WIDTH - 0.055, HALF_WIDTH - 0.012, dist) * (0.45 + 0.4 * n)
    color = color + (shoulder[None, :] * (0.9 + 0.2 * speck)[:, None] - color) * w[:, None]

    line = np.array(style["line"], dtype=float)
    color = np.where(dash[:, None], color * 0.25 + line[None, :] * 0.75, color)

    alpha = np.clip((HALF_WIDTH - dist) / 0.035 + 0.5, 0.0, 1.0)
    return color, alpha


def render_road(style, mask, heights):
    """One road tile on flat ground (heights None) or on the ramp with the given corner heights. Same polygon, ground mapping and
    depth as the ground tile of that shape, so it lines up with it exactly."""
    if heights is None:
        points, surface, shade = mt.diamond_points(), None, 1.0
    else:
        points, surface = mt.ramp_surface(heights)
        tl, tr, br, bl = heights
        shade = 0.82 + 0.12 * (sum(heights) / 4.0) + (0.10 if (tl + tr) > (bl + br) else 0.0)

    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    minx, maxx, miny, maxy = int(min(xs)), int(max(xs)), int(min(ys)), int(max(ys))
    w, h = maxx - minx, maxy - miny
    from PIL import ImageDraw
    big = Image.new("L", (w * mt.SS, h * mt.SS), 0)
    ImageDraw.Draw(big).polygon([((x - minx) * mt.SS, (y - miny) * mt.SS) for x, y in points], fill=255)
    inside = np.array(big.resize((w, h), Image.BOX)) >= 128
    iy, ix = np.nonzero(inside)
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

    # ground position of the flat point each pixel shows, as fractions of the cell along x (u) and y (v)
    u = np.clip((gy + mt.STEP) / (2.0 * mt.STEP) + gx / mt.TILE_W, 0.0, 1.0)
    v = np.clip((gy + mt.STEP) / (2.0 * mt.STEP) - gx / mt.TILE_W, 0.0, 1.0)
    color, alpha = road_pixels(style, u, v, mask)

    img = np.zeros((h, w, 4), dtype=np.uint8)
    img[iy, ix, :3] = np.clip(color * shade, 0, 255).astype(np.uint8)
    img[iy, ix, 3] = np.round(alpha * 255).astype(np.uint8)
    depth = np.zeros((h, w), dtype=np.uint8)
    depth[iy, ix] = mt.depth_bytes(z)
    return Image.fromarray(img, "RGBA"), ((minx + maxx) / 2.0, (miny + maxy) / 2.0), Image.fromarray(depth, "L")


def build_frames(style):
    frames = []  # (template id, image, offset, depth)
    for mask in range(16):
        frames.append((FLAT_FIRST + mask,) + render_road(style, mask, None))
    for r, heights in enumerate(mt.RAMPS):
        for mask in range(16):
            frames.append((RAMP_FIRST + r * 16 + mask,) + render_road(style, mask, heights))
    return frames


def write_sheet(name, frames):
    cols_n, cell = 16, 64
    rows = (len(frames) + cols_n - 1) // cols_n
    sheet = Image.new("RGBA", (cols_n * cell, rows * cell), (0, 0, 0, 0))
    depth_sheet = Image.new("P", sheet.size, 0)
    depth_sheet.putpalette([c for i in range(256) for c in (i, i, i)])
    info = PngInfo()
    for i, (_, img, off, depth) in enumerate(frames):
        x, y = (i % cols_n) * cell, (i // cols_n) * cell
        sheet.paste(img, (x, y))
        depth_sheet.paste(depth, (x, y))
        info.add_text("Frame[%d]" % i, "%d,%d,%d,%d;%s,%s" % (x, y, img.width, img.height, off[0], off[1]))
    sheet.save(os.path.join(mt.BITS, name + ".png"), pnginfo=info)
    depth_sheet.save(os.path.join(mt.BITS, name.replace("tiles", "depth") + ".png"), pnginfo=info)
    return sheet.size


def yaml_block(name, frames, style):
    color = style["asphalt"]
    out = [BEGIN]
    for i, (tid, _, _, _) in enumerate(frames):
        out.append("\tTemplate@%d:" % tid)
        out.append("\t\tCategories:")
        out.append("\t\tId: %d" % tid)
        out.append("\t\tImages: %s.png" % name)
        out.append("\t\tDepthImages: %s.png" % name.replace("tiles", "depth"))
        out.append("\t\tFrames: %d" % i)
        out.append("\t\tSize: 1, 1")
        out.append("\t\tTiles:")
        out.append("\t\t\t0: Clear")
        out.append("\t\t\t\tZOffset: -15")
        out.append("\t\t\t\tZRamp: 0")
        out.append("\t\t\t\tMinColor: %s" % mt.hexcol(mt.shade_color(color, 0.95)))
        out.append("\t\t\t\tMaxColor: %s" % mt.hexcol(mt.shade_color(color, 1.05)))
    out.append(END)
    return "\n".join(out) + "\n"


def patch_yaml(fname, block):
    path = os.path.join(mt.TILESETS, fname + ".yaml")
    text = open(path, newline="").read().replace("\r\n", "\n")
    if BEGIN in text:
        head, rest = text.split(BEGIN, 1)
        tail = rest.split(END, 1)[1].lstrip("\n") if END in rest else ""
        text = head.rstrip("\n") + "\n" + tail
    if not text.endswith("\n"):
        text += "\n"
    open(path, "w", newline="").write(text + block)
    print("Added the road templates to", path)


def main():
    for name, style in STYLES.items():
        frames = build_frames(style)
        size = write_sheet(name, frames)
        print("Wrote %s.png (%d frames, %d x %d)" % (name, len(frames), size[0], size[1]))
        for ts in style["tilesets"]:
            patch_yaml(mt.THEMES[ts]["file"], yaml_block(name, frames, style))
    return 0


if __name__ == "__main__":
    sys.exit(main())
