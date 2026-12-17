#!/usr/bin/env python3
"""Generates the cliff face textures used by the CliffFaceRenderer world trait, in mods/ra2/bits:

    cliff-east.png, cliff-south.png, cliff-alt-east.png, cliff-alt-south.png    the placeholder tileset (layered earth / masonry)
    scorched-cliff-*.png                                                        a copy of the same four, for the scorched tileset
    ashen-cliff-*.png                                                           the ashen tileset (ash strata / basalt columns)

The "alt" pair is used for the faces below cells that hold the alternate rim tile (template 9), so one map can mix two looks of cliff.

Usage (from the repository root):   python tools/make_cliff_textures.py
Needs Pillow and numpy:             python -m pip install pillow numpy

The scorched and ashen pictures are meant to be painted over by hand, so run this once and then leave them alone; running it again
writes over them.

You do not need to run this to edit the cliffs. The two PNGs are ordinary pictures: open them in GIMP, paint over them
and save them with the same names. How they are used:

  * Each picture is a flat, unfolded view of a stretch of cliff, 4 cells wide and 5 height steps tall. At the default
    settings that is 120 x 75 pixels (one cell is 30 pixels across, one height step 15 pixels tall). Any size with the
    same shape works, so you can paint at 2x (240 x 150) for more detail.
  * The renderer cuts the picture into 4 slices, one per cell, and puts a slice on each cell's face, so a long wall
    shows the whole picture before it repeats. A cliff taller than 5 steps repeats the picture every 5 steps, so the top
    row should continue into the bottom row.
  * Left to right in the picture is left to right on screen. The east picture is the face below the down-right edge of
    a high cell, the south picture the face below the down-left edge. The east one is lit, the south one is in shade.
  * The picture is stretched onto the slanted edge by the renderer, so paint it as a plain rectangle.

CliffFaceRenderer settings in mods/ra2/rules/world.yaml (EastTexture, SouthTexture, TextureCells, TextureSteps) say which
files to use and how they are divided.
"""
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import art_lib  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BITS = os.path.join(ROOT, "mods", "ra2", "bits")

CELLS, STEPS = 4, 5
W, H = CELLS * 30, STEPS * 15


def make(base, seed):
    rng = np.random.default_rng(seed)

    # Rock layers: bands of 4 to 9 pixels that add up to exactly H, so the picture tiles vertically
    bands = []
    total = 0
    while total < H:
        t = int(rng.integers(4, 10))
        if H - total - t < 4:
            t = H - total
        bands.append(t)
        total += t
    starts = np.cumsum([0] + bands[:-1])
    tints = rng.uniform(0.90, 1.07, len(bands))
    warm = rng.uniform(-2.5, 2.5, (len(bands), 3))

    # Layer boundaries wobble along the picture; every period divides W so it tiles horizontally too
    xs = np.arange(W)
    wobble = (1.3 * np.sin(2 * np.pi * xs / 120 + rng.uniform(0, 6.28))
              + 0.8 * np.sin(2 * np.pi * xs / 40 + rng.uniform(0, 6.28))
              + 0.5 * np.sin(2 * np.pi * xs / 15 + rng.uniform(0, 6.28)))

    # A little grain: per-pixel, plus per-column streaks (both wrap)
    grain = rng.normal(0, 4.0, (H, W))
    streak = rng.normal(0, 3.0, W)

    img = np.zeros((H, W, 3))
    for y in range(H):
        for x in range(W):
            yy = (y + int(round(wobble[x]))) % H
            b = int(np.searchsorted(starts, yy, side="right") - 1)
            colour = np.array(base) * tints[b] + warm[b]
            local = yy - starts[b]
            if local == 0:
                colour = colour * 0.78      # a dark crack between layers
            elif local == 1:
                colour = colour * 1.08      # the lit edge of the layer below it
            img[y, x] = colour + grain[y, x] + streak[x]

    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").convert("RGBA")


def masonry(base, seed):
    """Placeholder alternate cliff: courses of cut stone blocks with mortar joints."""
    rng = np.random.default_rng(seed)
    img = np.zeros((H, W, 3))
    course_h = 15
    for row in range(H // course_h):
        y0 = row * course_h
        block_w = [20, 30, 24][row % 3]
        shift = int(rng.integers(0, block_w))
        x = -shift
        while x < W:
            w = block_w + int(rng.integers(-3, 4))
            tint = rng.uniform(0.86, 1.10)
            for xx in range(max(0, x), min(W, x + w)):
                for yy in range(y0, y0 + course_h):
                    local_x = xx - x
                    local_y = yy - y0
                    c = np.array(base) * tint
                    if local_y == 0 or local_x == 0:
                        c = c * 0.62                        # mortar joint
                    elif local_y == 1 or local_x == 1:
                        c = c * 1.12                        # lit edge
                    img[yy, xx] = c + rng.normal(0, 3.0)
            x += w
    # the blocks do not know the picture wraps, so close the seam at the right edge with the left edge's mortar
    img[:, W - 1] = img[:, 0]
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").convert("RGBA")


def to_image(arr):
    return Image.fromarray(arr.astype(np.uint8), "RGB").convert("RGBA")


def main():
    os.makedirs(BITS, exist_ok=True)
    pairs = {
        "cliff-east.png": make((146, 110, 76), 11),
        "cliff-south.png": make((104, 78, 56), 23),
        "cliff-alt-east.png": masonry((150, 148, 144), 5),
        "cliff-alt-south.png": masonry((104, 104, 106), 6),
    }
    for name, img in pairs.items():
        img.save(os.path.join(BITS, name))
        img.save(os.path.join(BITS, "scorched-" + name))
    ashen = {
        "ashen-cliff-east.png": to_image(art_lib.ashen_strata((102, 98, 100), 41)),
        "ashen-cliff-south.png": to_image(art_lib.ashen_strata((64, 60, 64), 42)),
        "ashen-cliff-alt-east.png": to_image(art_lib.ashen_columns((94, 90, 92), 43)),
        "ashen-cliff-alt-south.png": to_image(art_lib.ashen_columns((58, 54, 58), 44)),
    }
    for name, img in ashen.items():
        img.save(os.path.join(BITS, name))
    print("Wrote 12 cliff textures (%d x %d) in %s" % (W, H, BITS))


if __name__ == "__main__":
    sys.exit(main())
