#!/usr/bin/env python3
"""Generates the half tiles the CliffFaceRenderer draws along the top of a diagonal cliff, and adds their templates to the tileset yaml.

Usage (from the repository root, after make_tileset.py and make_roads.py have written the tileset yaml):   python tools/make_half_tiles.py
Needs Pillow and numpy:                                                                                  python -m pip install pillow numpy

Where a cliff runs diagonally, the plateau's rim is a staircase of diamonds, and the notches between them are filled with half a tile:
    east facing half   the left half of a diamond (flat edge on its right, facing east), 30 x 30, for the right-hand side of a plateau
    west facing half   the right half of a diamond (flat edge on its left, facing west), 30 x 30, for the left-hand side of a plateau
Each half is a frame of its own, centred 15 px to the left (east facing) or right (west facing) of the cell centre, so it lands exactly where
that half of a flat tile would.

There is one pair for each flat ground the plateau top can be made of: the template ids are 540 + 2 * n (east facing) and 541 + 2 * n
(west facing), n being the position in HALF_GROUNDS. The CliffFaceRenderer's HeadTemplates / HeadEastTemplates / HeadWestTemplates
(mods/ra2/rules/world.yaml) say which ground tile uses which pair. A ground with no pair gets its own tile cut in half instead.

The sheets are plain PNGs (every frame's place is in the PNG's Frame[n] text chunks, as in the ground sheets), so they can be repainted in
an image editor. Running this again writes over them, and replaces the block between the HALVES markers at the end of each tileset yaml.
"""
import os
import sys

from PIL import Image
from PIL.PngImagePlugin import PngInfo

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_tileset as mt  # noqa: E402

FIRST_ID = 540
BEGIN = "\t# HALVES-BEGIN (written by tools/make_half_tiles.py)"
END = "\t# HALVES-END"

# (colour key, terrain type, template id of the ground tile it goes with)
HALF_GROUNDS = [
    ("grass", "Clear", 0),
    ("dirt", "Clear", 1),
    ("sand", "Clear", 2),
    ("rough", "Rough", 3),
    ("pavement", "Road", 5),
    ("rim", "Cliff", 8),
    ("rimalt", "Cliff", 9),
]

S = mt.STEP
W = mt.TILE_W // 2
EAST_FACING = [(0, -S), (0, S), (-W, 0)]  # the left half of the diamond
WEST_FACING = [(0, -S), (W, 0), (0, S)]  # the right half


def build_frames(look):
    frames = []  # (template id, image, offset, depth)
    for n, (ckey, _, _) in enumerate(HALF_GROUNDS):
        for k, points in enumerate((EAST_FACING, WEST_FACING)):
            img, off, depth = mt.render(points, lambda gx, gy, c=ckey: look.colors(c, 0, gx, gy))
            frames.append((FIRST_ID + 2 * n + k, img, off, depth))
    return frames


def write_sheet(name, frames, cols_n=8):
    cell = 64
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
    sheet.save(os.path.join(mt.BITS, name + "-tiles.png"), pnginfo=info)
    depth_sheet.save(os.path.join(mt.BITS, name + "-depth.png"), pnginfo=info)


def yaml_block(name, category, frames):
    out = [BEGIN]
    for i, (tid, img, _, _) in enumerate(frames):
        terrain = HALF_GROUNDS[(tid - FIRST_ID) // 2][1]
        color = mt.average_color(img)
        out.append("\tTemplate@%d:" % tid)
        out.append("\t\tCategories: %s" % category)
        out.append("\t\tId: %d" % tid)
        out.append("\t\tImages: %s-tiles.png" % name)
        out.append("\t\tDepthImages: %s-depth.png" % name)
        out.append("\t\tFrames: %d" % i)
        out.append("\t\tSize: 1, 1")
        out.append("\t\tTiles:")
        out.append("\t\t\t0: %s" % terrain)
        out.append("\t\t\t\tMinColor: %s" % mt.hexcol(mt.shade_color(color, 0.95)))
        out.append("\t\t\t\tMaxColor: %s" % mt.hexcol(mt.shade_color(color, 1.05)))
    out.append(END)
    return "\n".join(out) + "\n"


def patch_yaml(fname, category, block):
    path = os.path.join(mt.TILESETS, fname + ".yaml")
    text = open(path, newline="").read().replace("\r\n", "\n")
    if BEGIN in text:
        head, rest = text.split(BEGIN, 1)
        tail = rest.split(END, 1)[1].lstrip("\n") if END in rest else ""
        text = head.rstrip("\n") + "\n" + tail

    # The picker lists the categories named here
    lines = text.split("\n")
    for i, line in enumerate(lines):
        if line.startswith("\tEditorTemplateOrder:") and category not in line:
            lines[i] = line + ", " + category
            break
    text = "\n".join(lines)

    if not text.endswith("\n"):
        text += "\n"
    open(path, "w", newline="").write(text + block)
    print("Added the half tile templates to", path)


def main():
    for key, theme in mt.THEMES.items():
        look = theme["look"](theme["names"])
        name = theme["file"] + "-half"
        category = theme["label"] + " Half tiles"
        frames = build_frames(look)
        write_sheet(name, frames)
        patch_yaml(theme["file"], category, yaml_block(name, category, frames))
        print("%s: %d half tiles" % (key, len(frames)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
