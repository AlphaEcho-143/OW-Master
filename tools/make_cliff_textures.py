#!/usr/bin/env python3
"""Generates the default cliff face textures used by the CliffFaceRenderer world trait:
mods/ra2/bits/cliff-east.png and mods/ra2/bits/cliff-south.png.

Usage (from the repository root):   python tools/make_cliff_textures.py
Needs Pillow and numpy:             python -m pip install pillow numpy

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


def main():
    os.makedirs(BITS, exist_ok=True)
    make((146, 110, 76), 11).save(os.path.join(BITS, "cliff-east.png"))
    make((104, 78, 56), 23).save(os.path.join(BITS, "cliff-south.png"))
    print("Wrote cliff-east.png and cliff-south.png (%d x %d) in %s" % (W, H, BITS))


if __name__ == "__main__":
    sys.exit(main())
