"""Procedural art for the Ashen tileset: seamless ground textures and cliff face textures. Needs numpy.

Imported by make_tileset.py and make_cliff_textures.py; it is not run on its own.

How the ground textures work
----------------------------
Every texture is a function of (a, b), the position on the ground measured in cells: a runs down-right on screen along
the x axis of the map, b runs down-left along the y axis, and one cell is 1.0 wide in both. (a, b) is the true ground plane, so a
round pebble is round on the ground and the isometric view squashes it, exactly as it should.

All the noise is periodic with a period of one cell, so a tile matches the next one over. Matching tiles is not enough on its
own, because then every tile would be the same picture. So each terrain is drawn twice for a tile: once with seed 0 (the
"common" picture, identical for every tile of that terrain) and once with the seed of its variant. The tile shows the variant
in the middle and fades to the common picture at its borders, so any variant sits next to any other without a seam, and a
wide field still shows several different pictures.
"""
import numpy as np

# ---------------------------------------------------------------------------------------------------------------- noise

_lattices = {}


def _lattice(seed, kx, ky):
    key = (seed, kx, ky)
    if key not in _lattices:
        _lattices[key] = np.random.default_rng([abs(int(seed)), kx, ky]).random((ky, kx))
    return _lattices[key]


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def vnoise(a, b, kx, ky, seed):
    """Value noise in 0..1 with kx x ky random values per period, wrapping every 1.0 of a and of b."""
    x = np.asarray(a, dtype=float) * kx
    y = np.asarray(b, dtype=float) * ky
    x0 = np.floor(x)
    y0 = np.floor(y)
    fx = x - x0
    fy = y - y0
    fx = fx * fx * (3.0 - 2.0 * fx)
    fy = fy * fy * (3.0 - 2.0 * fy)
    xi = x0.astype(int) % kx
    yi = y0.astype(int) % ky
    xj = (xi + 1) % kx
    yj = (yi + 1) % ky
    lat = _lattice(seed, kx, ky)
    return (lat[yi, xi] * (1 - fx) + lat[yi, xj] * fx) * (1 - fy) + (lat[yj, xi] * (1 - fx) + lat[yj, xj] * fx) * fy


def fbm(a, b, seed, base=3, octaves=4, gain=0.5):
    """Several octaves of value noise, 0..1."""
    total = 0.0
    amp = 1.0
    norm = 0.0
    k = base
    for o in range(octaves):
        total = total + amp * vnoise(a, b, k, k, seed * 31 + o)
        norm += amp
        amp *= gain
        k *= 2
    return total / norm


def worley(a, b, k, seed, jitter=0.9):
    """Cell noise with k x k points per period. Returns (f1, f2, rid, dx, dy): the distance to the nearest and second nearest
    point and the nearest point's random id (0..1), all in units of one cell of the k x k grid, plus the vector from the
    nearest point to the pixel."""
    rng = np.random.default_rng([abs(int(seed)), k, 77])
    pts = rng.random((k, k, 2))
    ids = rng.random((k, k))
    x = np.asarray(a, dtype=float) * k
    y = np.asarray(b, dtype=float) * k
    gi = np.floor(x).astype(int)
    gj = np.floor(y).astype(int)
    f1 = np.full(x.shape, 9.0)
    f2 = np.full(x.shape, 9.0)
    rid = np.zeros(x.shape)
    ndx = np.zeros(x.shape)
    ndy = np.zeros(x.shape)
    for dj in (-1, 0, 1):
        for di in (-1, 0, 1):
            ci = gi + di
            cj = gj + dj
            px = ci + 0.5 + (pts[cj % k, ci % k, 0] - 0.5) * jitter
            py = cj + 0.5 + (pts[cj % k, ci % k, 1] - 0.5) * jitter
            ddx = x - px
            ddy = y - py
            d = np.hypot(ddx, ddy)
            near = d < f1
            f2 = np.where(near, f1, np.minimum(f2, d))
            rid = np.where(near, ids[cj % k, ci % k], rid)
            ndx = np.where(near, ddx, ndx)
            ndy = np.where(near, ddy, ndy)
            f1 = np.where(near, d, f1)
    return f1, f2, rid, ndx, ndy


def mix(c0, c1, t):
    t = np.asarray(t)[..., None] if np.ndim(t) else t
    return c0 + (np.asarray(c1, dtype=float) - c0) * t


def col(r, g, b):
    return np.array([r, g, b], dtype=float)


def dome_light(dx, dy, radius, strength=0.45):
    """Fake lighting for a round bump: the light comes from the top left of the screen, which is the -a direction."""
    nx = np.clip(dx / radius, -1, 1)
    ny = np.clip(dy / radius, -1, 1)
    return 1.0 + strength * (-0.95 * nx - 0.3 * ny)


# ---------------------------------------------------------------------------------------------------- ground textures
# Each function takes arrays a, b and a seed and returns an (N, 3) float array of RGB. Seed 0 is the common picture.


def ash(a, b, seed):
    """Grey ashen ground: drifts of lighter ash, patches of soot, a faint warm cast and a few small stones, like the burnt
    ground in the reference."""
    mott = fbm(a, b, 1, base=3, octaves=4)                          # shared large mottling
    fine = vnoise(a, b, 26, 26, 2) * 0.6 + vnoise(a, b, 41, 41, 3) * 0.4
    c = col(94, 92, 95) * (0.78 + 0.42 * mott)[:, None]
    c = c * (0.88 + 0.24 * fine)[:, None]
    warm = fbm(a, b, 5 + seed, base=2, octaves=3)
    c = mix(c, col(118, 94, 88), smoothstep(0.52, 0.82, warm) * 0.55)
    drift = fbm(a + 0.23 * seed, b + 0.41 * seed, 7 + seed, base=2, octaves=4)
    c = mix(c, col(134, 132, 136), smoothstep(0.56, 0.80, drift) * 0.55)
    soot = fbm(a - 0.31 * seed, b + 0.17 * seed, 9 + seed, base=2, octaves=4)
    c = mix(c, col(50, 48, 57), smoothstep(0.50, 0.72, soot) * 0.62)
    flecks = vnoise(a, b, 44, 44, 20 + seed)
    c = c + (smoothstep(0.90, 0.97, flecks) * 24)[:, None]
    if seed:
        # a few small stones lying in the ash, and hairline cracks in the crust
        f1, f2, rid, dx, dy = worley(a, b, 7, 30 + seed, jitter=1.0)
        keep = rid > 0.86
        body = (1.0 - smoothstep(0.20, 0.30, f1)) * keep
        stone = col(92, 86, 84) * dome_light(dx, dy, 0.30, 0.55)[:, None] * (0.8 + 0.4 * rid)[:, None]
        c = c * (1.0 - (1.0 - smoothstep(0.26, 0.50, f1)) * keep * 0.30)[:, None]
        c = mix(c, stone, body)
        g1, g2, grid, _, _ = worley(a, b, 3, 40 + seed, jitter=1.0)
        crack = (1.0 - smoothstep(0.0, 0.032, g2 - g1)) * (grid > 0.35)
        c = c * (1.0 - 0.34 * crack)[:, None]
    return c


GRAVEL_STONES = [col(104, 98, 92), col(90, 85, 82), col(116, 99, 88), col(78, 73, 72), col(100, 84, 76),
                 col(122, 112, 104), col(84, 78, 84)]


def gravel(a, b, seed):
    """Gravel: a layer of fine grit that every tile shares, and bigger pebbles in the variants."""
    # fine grit: Worley cells with dome lighting over a dark bed
    f1, f2, rid, dx, dy = worley(a, b, 17, 11, jitter=0.95)
    stone = np.array(GRAVEL_STONES)[np.minimum((rid * len(GRAVEL_STONES)).astype(int), len(GRAVEL_STONES) - 1)]
    c = stone * dome_light(dx, dy, 0.55, 0.26)[:, None]
    gap = smoothstep(0.38, 0.70, f1)
    c = mix(c, col(46, 41, 42), gap * 0.75)
    tone = fbm(a, b, 3, base=2, octaves=3)
    c = c * (0.80 + 0.36 * tone)[:, None]
    if seed:
        # larger pebbles on top, scattered at random so they are not on a grid
        g1, g2, rid2, dx2, dy2 = worley(a, b, 5, 60 + seed, jitter=1.0)
        big = np.array(GRAVEL_STONES)[np.minimum((rid2 * len(GRAVEL_STONES)).astype(int), len(GRAVEL_STONES) - 1)]
        keep = rid2 > 0.58                                           # only some cells hold a big pebble
        body = (1.0 - smoothstep(0.36, 0.46, g1)) * keep
        bc = big * dome_light(dx2, dy2, 0.45, 0.50)[:, None] * 1.08
        shadow = (1.0 - smoothstep(0.40, 0.62, g1)) * keep * 0.45
        c = c * (1.0 - shadow)[:, None]
        c = mix(c, bc, body)
        patch = fbm(a, b, 90 + seed, base=2, octaves=3)
        c = c * (0.88 + 0.24 * patch)[:, None]
    return c


def volcanic_sand(a, b, seed):
    """Volcanic sand: dark grains with a red-brown cast, wind ripples and a few bright glints."""
    waves = [(2, 1), (1, 2), (2, -1), (1, -1), (3, 1), (1, 3), (3, -2), (2, 3)]
    kx, ky = waves[seed % len(waves)]
    warp = fbm(a, b, 70 + seed, base=2, octaves=3)
    ripple = np.sin(2 * np.pi * (kx * a + ky * b + 2.2 * warp + 0.13 * seed))
    c = col(76, 59, 55) * np.ones((len(a), 1))
    tone = fbm(a, b, 4, base=3, octaves=4)
    c = c * (0.74 + 0.48 * tone)[:, None]
    c = c * (1.0 + 0.17 * ripple)[:, None]
    red = fbm(a, b, 6 + seed, base=2, octaves=3)
    c = mix(c, col(104, 60, 50), smoothstep(0.52, 0.85, red) * 0.55)
    ash = fbm(a, b, 14 + seed, base=2, octaves=3)
    c = mix(c, col(56, 52, 56), smoothstep(0.55, 0.80, ash) * 0.50)
    grain = vnoise(a, b, 38, 38, 8) * 0.55 + vnoise(a, b, 61, 61, 9) * 0.45
    c = c * (0.80 + 0.40 * grain)[:, None]
    dark = vnoise(a, b, 47, 47, 12)
    c = c * (1.0 - 0.45 * smoothstep(0.80, 0.93, dark))[:, None]
    glint = vnoise(a, b, 53, 53, 13 + seed)
    c = c + (smoothstep(0.95, 0.99, glint) * 80)[:, None] * np.array([1.0, 0.78, 0.62])
    return c


def rough(a, b, seed):
    """Rough ground: ash with clumps of dark rock and dust."""
    c = ash(a, b, seed) * 0.86
    f1, f2, rid, dx, dy = worley(a, b, 5, 22 + (seed or 0), jitter=1.0)
    keep = (rid > 0.52) if seed else (rid > 0.80)
    body = (1.0 - smoothstep(0.30, 0.42, f1)) * keep
    rock = col(96, 90, 92) * dome_light(dx, dy, 0.42, 0.62)[:, None] * (0.78 + 0.45 * rid)[:, None]
    shadow = (1.0 - smoothstep(0.34, 0.62, f1)) * keep * 0.45
    c = c * (1.0 - shadow)[:, None]
    return mix(c, rock, body)


def water(a, b, seed):
    """Dark, oily water with slow ripples."""
    swell = fbm(a + 0.5 * seed, b, 30 + seed, base=2, octaves=3)
    streak = vnoise(a, b, 3, 11, 31) * 0.6 + vnoise(a, b, 5, 19, 32) * 0.4
    c = col(38, 47, 56) * (0.74 + 0.5 * swell)[:, None]
    c = c * (0.90 + 0.22 * streak)[:, None]
    glint = vnoise(a, b, 9, 33, 33 + seed)
    c = c + (smoothstep(0.84, 0.97, glint) * 44)[:, None] * np.array([0.7, 0.9, 1.0])
    return c


def concrete(a, b, seed):
    """Weathered concrete slab: grain, stains, hairline cracks and a bevelled joint around the tile."""
    stain = fbm(a, b, 14, base=2, octaves=4)
    fine = vnoise(a, b, 30, 30, 15) * 0.6 + vnoise(a, b, 50, 50, 16) * 0.4
    c = col(108, 106, 108) * (0.82 + 0.32 * stain)[:, None]
    c = c * (0.90 + 0.20 * fine)[:, None]
    c = mix(c, col(92, 80, 76), smoothstep(0.62, 0.85, fbm(a, b, 17, base=2, octaves=3)) * 0.35)
    if seed:
        f1, f2, rid, _, _ = worley(a, b, 3, 80 + seed, jitter=1.0)
        crack = 1.0 - smoothstep(0.0, 0.035, f2 - f1)
        c = c * (1.0 - 0.45 * crack)[:, None]
        chips = vnoise(a, b, 40, 40, 90 + seed)
        c = c * (1.0 - 0.16 * smoothstep(0.92, 0.98, chips))[:, None]
    # the joint: a dark line on the tile border, a light line just inside it
    edge = np.minimum(0.5 - np.abs(a - np.floor(a + 0.5)), 0.5 - np.abs(b - np.floor(b + 0.5)))
    c = c * (1.0 - 0.20 * (1.0 - smoothstep(0.0, 0.035, edge)))[:, None]
    c = c * (1.0 + 0.07 * smoothstep(0.03, 0.05, edge) * (1.0 - smoothstep(0.05, 0.08, edge)))[:, None]
    return c


def rock(a, b, seed):
    """Dark basalt in faceted slabs, with a dull ember glow in a few of the cracks."""
    f1, f2, rid, dx, dy = worley(a, b, 4, 50 + (seed or 0), jitter=1.0)
    c = col(60, 55, 57) * (0.70 + 0.55 * rid)[:, None]
    c = c * dome_light(dx, dy, 0.6, 0.28)[:, None]
    c = c * (0.85 + 0.30 * fbm(a, b, 19, base=4, octaves=3))[:, None]
    edge = 1.0 - smoothstep(0.0, 0.05, f2 - f1)
    c = c * (1.0 - 0.55 * edge)[:, None]
    glow = edge * (rid > 0.62)
    c = mix(c, col(196, 92, 40), glow * 0.42)
    return c


def rim(a, b, seed):
    """The impassable top edge of a cliff: darker ash with scattered stones."""
    c = ash(a, b, seed + 3) * 0.80
    f1, f2, rid, dx, dy = worley(a, b, 6, 26 + seed, jitter=1.0)
    keep = rid > 0.6
    body = (1.0 - smoothstep(0.26, 0.38, f1)) * keep
    stone = col(78, 72, 72) * dome_light(dx, dy, 0.4, 0.5)[:, None]
    return mix(c, stone, body)


def rimalt(a, b, seed):
    """The alternate rim: the same, but warmer, so it can be told apart in the editor."""
    c = rim(a, b, seed)
    return mix(c, col(120, 78, 62), 0.40)


TERRAINS = {
    "grass": ash, "dirt": gravel, "sand": volcanic_sand, "rough": rough, "water": water,
    "pavement": concrete, "rock": rock, "cliff": rock, "rim": rim, "rimalt": rimalt,
}

# How many interchangeable pictures each terrain has as a flat tile
VARIANTS = {"grass": 4, "dirt": 4, "sand": 4, "rough": 4, "water": 2, "pavement": 4, "rock": 3}


def ground_colors(ckey, variant, gx, gy):
    """RGB (N, 3, 0..255 float) of terrain ckey, picture number variant, at ground-plane screen positions gx, gy
    (pixels from the centre of the cell, y down). Fades to the common picture at the borders of the cell."""
    gx = np.asarray(gx, dtype=float)
    gy = np.asarray(gy, dtype=float)
    a = (gx / 30.0 + gy / 15.0) / 2.0
    b = (gy / 15.0 - gx / 30.0) / 2.0
    fn = TERRAINS[ckey]
    common = fn(a, b, 0)
    full = fn(a, b, variant + 1)
    edge = np.clip(np.minimum(0.5 - np.abs(a), 0.5 - np.abs(b)), 0, 1)
    w = smoothstep(0.0, 0.10, edge)[:, None]
    return np.clip(common + (full - common) * w, 0, 255)


# -------------------------------------------------------------------------------------------------------- tile edges


def edge_blend(gx, gy, mask, soft, seed):
    """For an edge tile: how much of the other terrain shows at each pixel (0..1), and how wet the base is next to it.
    mask has one bit per neighbour that is the other terrain: 1 = up-right, 2 = down-right, 4 = down-left, 8 = up-left."""
    gx = np.asarray(gx, dtype=float)
    gy = np.asarray(gy, dtype=float)
    a = (gx / 30.0 + gy / 15.0) / 2.0
    b = (gy / 15.0 - gx / 30.0) / 2.0
    dists = [b + 0.5, 0.5 - a, 0.5 - b, a + 0.5]       # distance from each border, in cells
    alongs = [a, b, a, b]
    m = np.zeros(a.shape)
    wet = np.zeros(a.shape)
    for bit in range(4):
        if not mask & (1 << bit):
            continue
        d = dists[bit]
        t = alongs[bit] + 0.5
        if soft:
            wob = ((vnoise(t, 0 * t, 4, 1, seed + bit) - 0.5) * 0.12
                   + (vnoise(t, 0 * t, 11, 1, seed + bit + 9) - 0.5) * 0.06)
            grit = (vnoise(a, b, 17, 17, seed + 5) - 0.5) * 0.09
            depth = 0.19 + wob + grit
            inside = smoothstep(depth + 0.025, depth - 0.025, d)
            halo = smoothstep(depth + 0.11, depth + 0.02, d) * (1.0 - inside)
        else:
            inside = (d < 0.19).astype(float)
            halo = np.zeros(a.shape)
        m = np.maximum(m, inside)
        wet = np.maximum(wet, halo)
    return m, wet


def screen_to_ab(gx, gy):
    return (gx / 30.0 + gy / 15.0) / 2.0, (gy / 15.0 - gx / 30.0) / 2.0


# ------------------------------------------------------------------------------------------------------ cliff textures
# The cliff pictures are 4 cells wide and 5 height steps tall (120 x 75 pixels); they tile on both axes.

CLIFF_W, CLIFF_H = 120, 75


def _torus(w, h):
    x = np.arange(w)
    y = np.arange(h)
    xx, yy = np.meshgrid(x, y)
    return xx / float(w), yy / float(h)


def ashen_strata(base, seed):
    """Layered volcanic rock: bands of ash and basalt with dark joints, ash running down the face, ember cracks."""
    u, v = _torus(CLIFF_W, CLIFF_H)
    rng = np.random.default_rng(seed)
    wob = (vnoise(u, v * 0 + 0.5, 6, 1, seed) - 0.5) * 0.05
    vv = (v + wob) % 1.0
    # layers of 4 to 9 pixels adding up to exactly the height
    bands = []
    total = 0
    while total < CLIFF_H:
        t = int(rng.integers(4, 10))
        if CLIFF_H - total - t < 4:
            t = CLIFF_H - total
        bands.append(t)
        total += t
    starts = np.cumsum([0] + bands[:-1])
    tint = rng.uniform(0.82, 1.12, len(bands))
    warm = rng.uniform(-4, 4, len(bands))
    row = np.minimum((vv * CLIFF_H).astype(int), CLIFF_H - 1)
    layer = np.searchsorted(starts, row, side="right") - 1
    local = row - starts[layer]
    c = np.array(base, dtype=float)[None, None, :] * tint[layer][..., None]
    c[..., 0] += warm[layer]
    grain = vnoise(u, v, 30, 20, seed + 1) * 0.5 + vnoise(u, v, 60, 40, seed + 2) * 0.5
    c = c * (0.86 + 0.28 * grain)[..., None]
    # ash running down the face: vertical streaks, lighter and cooler
    streak = vnoise(u, v * 0 + 0.3, 40, 1, seed + 3)
    run = smoothstep(0.7, 0.95, streak) * (0.4 + 0.6 * vnoise(u, v, 8, 3, seed + 4))
    c = mix_img(c, (150, 146, 148), run * 0.35)
    c = np.where((local == 0)[..., None], c * 0.66, c)
    c = np.where((local == 1)[..., None], c * 1.12, c)
    # ember cracks: a few thin jagged lines
    glow = np.zeros((CLIFF_H, CLIFF_W))
    for i in range(3):
        x0 = rng.uniform(0.05, 0.95)
        y0 = rng.uniform(0.0, 0.7)
        length = rng.integers(10, 22)
        x = x0 * CLIFF_W
        y = y0 * CLIFF_H
        for s in range(length):
            xi, yi = int(x) % CLIFF_W, int(y) % CLIFF_H
            glow[yi, xi] = 1.0
            y += 1
            x += rng.choice([-1, 0, 0, 1])
    c = mix_img(c, (206, 98, 42), glow * 0.65)
    return np.clip(c, 0, 255)


def ashen_columns(base, seed):
    """Columnar basalt: tall dark columns cut by joints, each lit on its left edge."""
    u, v = _torus(CLIFF_W, CLIFF_H)
    rng = np.random.default_rng(seed)
    widths = []
    total = 0
    while total < CLIFF_W:
        t = int(rng.integers(8, 15))
        if CLIFF_W - total - t < 8:
            t = CLIFF_W - total
        widths.append(t)
        total += t
    starts = np.cumsum([0] + widths[:-1])
    xs = np.arange(CLIFF_W)
    colidx = np.searchsorted(starts, xs, side="right") - 1
    tint = rng.uniform(0.80, 1.14, len(widths))
    cx = np.broadcast_to(colidx[None, :], (CLIFF_H, CLIFF_W))
    c = np.array(base, dtype=float)[None, None, :] * tint[cx][..., None]
    local = (xs - starts[colidx])[None, :] * np.ones((CLIFF_H, 1))
    wdt = np.array(widths)[cx]
    c = np.where((local == 0)[..., None], c * 0.55, c)                  # the joint
    c = np.where((local == 1)[..., None], c * 1.22, c)                  # the lit edge
    c = np.where(((local >= wdt - 2) & (local < wdt))[..., None], c * 0.82, c)   # shaded right side
    # each column is broken into segments by hairline cracks at its own heights
    for i in range(len(widths)):
        for _ in range(3):
            y = int(rng.integers(0, CLIFF_H))
            sel = (colidx == i)
            c[y, sel] *= 0.70
    grain = vnoise(u, v, 28, 24, seed + 1) * 0.5 + vnoise(u, v, 60, 50, seed + 2) * 0.5
    c = c * (0.86 + 0.28 * grain)[..., None]
    c = mix_img(c, (96, 56, 50), smoothstep(0.6, 0.9, vnoise(u, v, 4, 3, seed + 5)) * 0.18)
    # embers in a few joints
    for _ in range(3):
        j = int(rng.integers(0, len(widths)))
        y0 = int(rng.integers(0, CLIFF_H - 14))
        c[y0:y0 + int(rng.integers(6, 14)), starts[j]] = (190, 92, 44)
    return np.clip(c, 0, 255)


def mix_img(c, color, t):
    t = np.asarray(t)[..., None]
    return c + (np.array(color, dtype=float)[None, None, :] - c) * t
