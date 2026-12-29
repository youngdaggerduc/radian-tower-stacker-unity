"""Procedural tileable PBR surfaces for Radian Tower Stacker.

blender.exe -b --factory-startup -P surfaces.py -- [Name ...] [--preview] [--check] [--no-build]

No names = every surface. Each surface writes three 1024x1024 PNGs to Assets/Resources/Surfaces:
  <Name>_Albedo.png  sRGB
  <Name>_Normal.png  tangent space, +Y (OpenGL / Unity)
  <Name>_Mask.png    R metallic, G ambient occlusion, B 0, A smoothness

Everything is built from periodic functions, so the tiles are seamless by construction; --check measures it.
Arrays are indexed [v, u] with v = 0 at the BOTTOM of the image; they are flipped when written.
"""
import os
import struct
import sys
import zlib

import numpy as np

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Resources", "Surfaces")
PREVIEWS = os.path.join(ROOT, "Art", "previews", "props")
N = 1024

_c = (np.arange(N, dtype=np.float32) + 0.5) / N
U, V = np.meshgrid(_c, _c)


# ------------------------------------------------------------------ periodic toolbox

def rng(seed):
    return np.random.default_rng(seed)


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(lo, hi, x):
    t = np.clip((x - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def top(field, fraction, soft):
    """Mask of the highest `fraction` of a field, with a soft edge."""
    q = np.quantile(field[::4, ::4], 1 - fraction)
    return smooth(q - soft, q + soft, field)


def perlin(nx, ny, seed, u=None, v=None):
    """Periodic gradient noise, roughly -1..1, nx by ny cells per tile."""
    u = U if u is None else u
    v = V if v is None else v
    ang = rng(seed).random((ny, nx), dtype=np.float32) * 2 * np.pi
    gx, gy = np.cos(ang), np.sin(ang)
    x, y = u * nx, v * ny
    x0, y0 = np.floor(x), np.floor(y)
    fx, fy = x - x0, y - y0
    xi, yi = x0.astype(np.int64) % nx, y0.astype(np.int64) % ny
    xj, yj = (xi + 1) % nx, (yi + 1) % ny
    sx = fx * fx * fx * (fx * (fx * 6 - 15) + 10)
    sy = fy * fy * fy * (fy * (fy * 6 - 15) + 10)
    a = gx[yi, xi] * fx + gy[yi, xi] * fy
    b = gx[yi, xj] * (fx - 1) + gy[yi, xj] * fy
    c = gx[yj, xi] * fx + gy[yj, xi] * (fy - 1)
    d = gx[yj, xj] * (fx - 1) + gy[yj, xj] * (fy - 1)
    return lerp(lerp(a, b, sx), lerp(c, d, sx), sy) * 1.5


def fbm(nx, ny, seed, octaves=4, gain=0.5, u=None, v=None):
    out, amp, tot = 0.0, 1.0, 0.0
    for o in range(octaves):
        if max(nx, ny) << o > N // 2:
            break
        out = out + perlin(nx << o, ny << o, seed + o * 101, u, v) * amp
        tot += amp
        amp *= gain
    return out / tot


def worley(nx, ny, seed, u=None, v=None, jitter=0.9):
    """Periodic cells: nearest distance, second nearest, cell id, offset from the cell point (cell units)."""
    u = U if u is None else u
    v = V if v is None else v
    r = rng(seed)
    px = 0.5 + (r.random((ny, nx), dtype=np.float32) - 0.5) * jitter
    py = 0.5 + (r.random((ny, nx), dtype=np.float32) - 0.5) * jitter
    x, y = u * nx, v * ny
    cx, cy = np.floor(x).astype(np.int64), np.floor(y).astype(np.int64)
    f1 = np.full(x.shape, 9.0, np.float32)
    f2 = f1.copy()
    ident = np.zeros(x.shape, np.int64)
    ox, oy = np.zeros_like(f1), np.zeros_like(f1)
    for j in (-1, 0, 1):
        for i in (-1, 0, 1):
            wi, wj = (cx + i) % nx, (cy + j) % ny
            dx = x - (cx + i + px[wj, wi])
            dy = y - (cy + j + py[wj, wi])
            d = np.sqrt(dx * dx + dy * dy)
            near = d < f1
            f2 = np.where(near, f1, np.minimum(f2, d))
            f1 = np.where(near, d, f1)
            ident = np.where(near, wj * nx + wi, ident)
            ox, oy = np.where(near, dx, ox), np.where(near, dy, oy)
    return f1, f2, ident, ox, oy


def blur(a, sx, sy=None):
    """Periodic gaussian, sigma in pixels."""
    sy = sx if sy is None else sy
    fx = np.fft.rfftfreq(N)[None, :]
    fy = np.fft.fftfreq(N)[:, None]
    k = np.exp(-2 * np.pi ** 2 * ((fx * sx) ** 2 + (fy * sy) ** 2))
    return np.fft.irfft2(np.fft.rfft2(a) * k, s=(N, N)).astype(np.float32)


def scratches(count, seed, length=(0.03, 0.2), angle=None, spread=0.3, curve=0.4, width=0.6):
    """Thin random strokes, wrapped over the tile edge. 0..1."""
    r = rng(seed)
    out = np.zeros((N, N), np.float32)
    for _ in range(count):
        ln = r.uniform(*length) * N
        a = r.uniform(0, 2 * np.pi) if angle is None else angle + r.normal(0, spread)
        steps = max(int(ln * 2), 4)
        t = np.linspace(0, 1, steps)
        aa = a + np.cumsum(np.full(steps, r.normal(0, curve) / steps))
        xs = r.random() * N + np.cumsum(np.cos(aa)) * 0.5
        ys = r.random() * N + np.cumsum(np.sin(aa)) * 0.5
        w = np.sin(np.pi * t) ** 0.6 * r.uniform(0.35, 1.0)
        np.maximum.at(out, (ys.astype(int) % N, xs.astype(int) % N), w.astype(np.float32))
    return np.clip(blur(out, width) * (1 + 1.6 * width), 0, 1)


def isoline(n, width):
    """Thin line where a noise field crosses zero, constant width in pixels."""
    gx = (np.roll(n, -1, 1) - np.roll(n, 1, 1)) * 0.5
    gy = (np.roll(n, -1, 0) - np.roll(n, 1, 0)) * 0.5
    d = np.abs(n) / (np.sqrt(gx * gx + gy * gy) + 1e-5)
    return np.exp(-(d / width) ** 2)


def normal_from(height, size, strength=1.0):
    """height and size in metres."""
    px = size / N
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * px) * strength
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) / (2 * px) * strength
    n = np.stack([-dx, -dy, np.ones_like(dx)], -1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def cavity(height, sigma, depth):
    """Ambient occlusion guess: how far a pixel sits below its surroundings."""
    return np.clip(1 - np.clip(blur(height, sigma) - height, 0, None) / depth, 0, 1)


def rgb(c):
    return np.array(c, np.float32)[None, None, :]


def mix(a, b, t):
    return a + (b - a) * t[..., None]


def grey(g, tint=(1, 1, 1)):
    return g[..., None] * rgb(tint)


# ------------------------------------------------------------------ surfaces
# each returns albedo (sRGB 0..1), normal, metallic, ao, smoothness

def paint(size):
    # chips: small ragged flakes gathered in loose groups
    wu, wv = U + fbm(30, 30, 11, 3) * 0.010, V + fbm(30, 30, 12, 3) * 0.010
    flake = fbm(22, 22, 13, 4, 0.55, wu, wv) + fbm(5, 5, 14, 2) * 0.42
    speck = fbm(70, 70, 15, 2, 0.5, wu, wv) + fbm(5, 5, 14, 2) * 0.55
    chip = np.maximum(top(flake, 0.0045, 0.02), top(speck, 0.0012, 0.04))
    primer = np.maximum(top(flake, 0.0105, 0.02), top(speck, 0.0035, 0.04))
    scr = scratches(46, 17, (0.02, 0.13), width=0.55)
    scr = scr * smooth(-0.3, 0.3, fbm(4, 4, 18, 2))

    grime = smooth(0.0, 0.75, fbm(4, 4, 19, 5, 0.6))
    film = fbm(9, 9, 20, 4, 0.6)
    edge = np.clip(blur(primer, 5) - primer, 0, 1)

    base = 0.905 + film * 0.022 - grime * 0.085 - edge * 0.20
    alb = grey(base, (1.0, 0.994, 0.982))
    alb = mix(alb, rgb((0.70, 0.685, 0.67)), primer * 0.75)
    alb = mix(alb, rgb((0.56, 0.55, 0.54)), scr * 0.45)
    steel = 0.47 + fbm(60, 60, 21, 2) * 0.09
    alb = mix(alb, grey(steel, (1.0, 0.965, 0.93)), chip)

    h = -primer * 0.00022 - chip * 0.00038 - scr * 0.00012
    h = blur(h, 0.7) + fbm(48, 48, 22, 3) * 0.00010 + fbm(7, 7, 23, 2) * 0.0006
    sm = 0.60 + film * 0.07 - grime * 0.20 - scr * 0.12
    sm = lerp(sm, 0.48 + fbm(80, 80, 24, 2) * 0.12, chip)
    metal = np.maximum(chip * 0.9, scr * 0.12)
    ao = np.clip(1 - edge * 0.35 - chip * 0.10, 0, 1)
    return alb, normal_from(h, size), metal, ao, sm


def galvanised(size):
    wu, wv = U + fbm(40, 40, 31, 2) * 0.006, V + fbm(40, 40, 32, 2) * 0.006
    big = worley(22, 22, 33, wu, wv)
    small = worley(47, 47, 34, wu, wv)
    r = rng(35)
    tone = r.random(22 * 22, dtype=np.float32)
    ang = r.random(22 * 22, dtype=np.float32) * np.pi
    use = r.random(22 * 22) < 0.35  # some crystals break up into smaller ones
    tone2 = r.random(47 * 47, dtype=np.float32)
    ang2 = r.random(47 * 47, dtype=np.float32) * np.pi
    pick = use[big[2]]
    t = np.where(pick, tone2[small[2]], tone[big[2]])
    a = np.where(pick, ang2[small[2]], ang[big[2]])
    # feathery growth lines inside each crystal
    lx = np.where(pick, small[3] * 10, big[3] * 22)
    ly = np.where(pick, small[4] * 10, big[4] * 22)
    along = (lx * np.cos(a) + ly * np.sin(a)) * 0.45 + fbm(24, 24, 36, 2) * 2.2
    fern = np.sin(along * 2 * np.pi / 2.6) * 0.5 + fbm(120, 120, 37, 2) * 0.7
    gap_big = big[1] - big[0]
    gap_small = small[1] - small[0]
    edge = 1 - smooth(0.0, 0.07, np.where(pick, np.minimum(gap_big, gap_small * 0.6), gap_big))

    dull = smooth(-0.1, 0.7, fbm(3, 3, 38, 4))          # white-rust bloom
    lum = 0.665 + (t - 0.5) * 0.17 + fern * 0.022 - edge * 0.012 + fbm(5, 5, 39, 3) * 0.03
    alb = grey(lum, (0.965, 0.99, 1.02))
    alb = mix(alb, rgb((0.75, 0.75, 0.74)), dull * 0.22)
    run = smooth(0.45, 0.75, fbm(14, 3, 40, 3))
    alb = alb * (1 - run * 0.10)[..., None]

    h = blur((t - 0.5) * 0.00003 + fern * 0.000012 - edge * 0.000006, 1.0) + fbm(6, 6, 41, 2) * 0.0005
    sm = 0.60 + (t - 0.5) * 0.20 + fern * 0.02 - dull * 0.11 - run * 0.06
    metal = 0.92 - dull * 0.10 - run * 0.05
    return alb, normal_from(h, size), metal, 1 - edge * 0.10 - run * 0.05, sm


PLANKS = 8  # 0.25 m boards
# Modelled boards sit at any offset on this tile, and their gaps are real geometry, so the painted joint stays faint.
# Raise to 1 for a flat surface that needs its planks drawn on.
JOINT = 0.22


def timber(size):
    r = rng(51)
    # half a board off, so one whole board is centred on V = 0 and the tile edge is not a joint
    t = V * PLANKS + 0.5
    p = np.floor(t).astype(int)
    t = t - p
    p = p % PLANKS
    width = size / PLANKS
    x, y = U * size, (t - 0.5) * width

    # every board samples the noise somewhere else, so neighbours never continue each other
    ou, ov = r.random(PLANKS).astype(np.float32)[p], r.random(PLANKS).astype(np.float32)[p]
    pu, pv = U + ou, V + ov

    knot = np.zeros_like(U)
    knot_ring = np.zeros_like(U)
    yw = y + fbm(3, 24, 52, 2, 0.5, pu, pv) * 0.012
    for b in range(PLANKS):
        inside = p == b
        for _ in range(int(r.choice([1, 1, 2]))):
            kx, ky = r.random() * size, r.uniform(-0.32, 0.32) * width
            rad = r.uniform(0.010, 0.019)
            dx = (x - kx + size / 2) % size - size / 2
            dy = y - ky
            wob = 1 + fbm(20, 80, 53 + b, 2) * 0.35
            d = np.sqrt((dx / 1.35) ** 2 + dy ** 2) * wob
            push = np.exp(-(dx / (rad * 5.5)) ** 2 - (dy / (rad * 2.6)) ** 2)
            yw = np.where(inside, yw - dy * push * 0.86, yw)
            k = (1 - smooth(rad * 0.85, rad * 1.1, d)) * inside
            knot = np.maximum(knot, k)
            knot_ring = np.where(k > 0, np.sin(d / 0.0042 * 2 * np.pi) * 0.5 + 0.5, knot_ring)

    centre = r.uniform(-0.09, 0.09, PLANKS).astype(np.float32)[p]
    depth = r.uniform(0.012, 0.06, PLANKS).astype(np.float32)[p]
    z = depth + fbm(2, 8, 60, 2, 0.5, pu, pv) * 0.040
    radius = np.sqrt((yw - centre) ** 2 + z * z)
    s = radius / 0.0135 + ou * 7
    s = s - np.floor(s)
    late = s ** 2.4 * (1 - smooth(0.86, 1.0, s))

    fibre = perlin(10, 300, 61, pu, pv) * 0.5 + perlin(26, 500, 62, pu, pv) * 0.6 + perlin(5, 120, 63, pu, pv) * 0.5
    pores = top(perlin(40, 420, 64, pu, pv), 0.08, 0.15)
    split = isoline(perlin(4, 40, 65, pu, pv), 0.9) * smooth(0.30, 0.6, fbm(5, 16, 66, 2, 0.5, pu, pv))

    tone = r.uniform(-1, 1, PLANKS).astype(np.float32)[p]
    warm = r.uniform(-1, 1, PLANKS).astype(np.float32)[p]
    early = rgb((0.690, 0.545, 0.385)) + warm[..., None] * rgb((0.007, -0.002, -0.014))
    dark = rgb((0.500, 0.355, 0.225))
    alb = mix(early, np.broadcast_to(dark, early.shape), late * 0.85)
    alb = alb * (1 + tone * 0.045 + fibre * 0.085)[..., None]
    alb = alb * (1 - pores * 0.16)[..., None]
    kcol = lerp(rgb((0.36, 0.22, 0.13)), rgb((0.24, 0.14, 0.085)), knot_ring[..., None])
    alb = mix(alb, kcol, knot * 0.9)
    halo = np.clip(blur(knot, 9, 4) - knot, 0, 1)
    alb = alb * (1 - halo * 0.45)[..., None]

    # site wear: grey weathering, boot dirt, pale scuffs
    weather = smooth(-0.35, 0.65, fbm(3, 5, 67, 4))
    lum = alb.mean(-1, keepdims=True)
    alb = mix(alb, lum * rgb((1.03, 1.0, 0.95)), weather * 0.32)
    dirt = smooth(0.12, 0.7, fbm(5, 6, 68, 5, 0.6))
    alb = alb * (1 - dirt * 0.26)[..., None]
    scuff = scratches(60, 69, (0.02, 0.12), 0.0, 0.5, width=0.7) * smooth(-0.1, 0.4, fbm(4, 4, 70, 2))
    alb = mix(alb, rgb((0.78, 0.67, 0.53)), scuff * 0.45)
    alb = mix(alb, rgb((0.13, 0.09, 0.065)), split * 0.75)

    edge_m = np.minimum(t, 1 - t) * width
    joint = (1 - smooth(0.0010, 0.0035, edge_m)) * JOINT
    round_ = (1 - smooth(0.0, 0.010, edge_m)) * JOINT
    alb = mix(alb, rgb((0.11, 0.08, 0.06)), joint * 0.85) * (1 - round_ * 0.14)[..., None]

    h = (-late * 0.00035 + fibre * 0.00022 - pores * 0.0003 - split * 0.0022 + knot * 0.0006
         - scuff * 0.0003 - round_ * 0.0012 - joint * 0.003 + tone * 0.0001)
    ao = np.clip(1 - joint * 0.6 - round_ * 0.15 - split * 0.4, 0, 1)
    sm = 0.27 + late * 0.07 + knot * 0.08 - fibre * 0.03 - dirt * 0.06 - scuff * 0.05 - joint * 0.15
    return alb, normal_from(blur(h, 0.5), size), np.zeros_like(U), ao, sm


def concrete(size):
    cloud = fbm(3, 3, 81, 6, 0.55)
    mott = fbm(12, 12, 82, 5, 0.6)
    grain = perlin(420, 420, 83) * 0.6 + perlin(230, 230, 84) * 0.6
    wu, wv = U + fbm(9, 9, 85, 4) * 0.03, V + fbm(9, 9, 86, 4) * 0.03
    # sparse air holes
    f1, _, ident, _, _ = worley(85, 85, 87)
    rad = rng(88).random(85 * 85).astype(np.float32)[ident]
    hole = (1 - smooth(0.6, 1.0, f1 / (0.04 + 0.20 * np.clip(rad - 0.93, 0, 1) / 0.07))) * (rad > 0.93)
    # hairline cracks, only in places
    crack = isoline(fbm(3, 3, 89, 5, 0.5, wu, wv), 0.75) * smooth(0.10, 0.45, fbm(4, 4, 90, 3)) * 0.6
    stain = smooth(0.12, 0.65, fbm(4, 4, 91, 5, 0.6))
    pale = smooth(0.2, 0.7, fbm(5, 5, 92, 5, 0.6))
    trowel = scratches(130, 93, (0.03, 0.18), None, curve=1.6, width=0.9)

    lum = 0.600 + cloud * 0.085 + mott * 0.060 + grain * 0.032
    alb = grey(lum, (1.0, 0.985, 0.955))
    alb = mix(alb, alb * rgb((0.82, 0.81, 0.79)), stain)
    alb = mix(alb, rgb((0.735, 0.73, 0.71)), pale * 0.35)
    alb = mix(alb, rgb((0.66, 0.65, 0.63)), trowel * 0.22)
    alb = mix(alb, rgb((0.27, 0.26, 0.245)), np.maximum(crack * 0.8, hole * 0.55))

    h = mott * 0.0032 + grain * 0.0010 - hole * 0.008 - crack * 0.007 + cloud * 0.004 - trowel * 0.0008
    sm = 0.24 + stain * 0.12 - pale * 0.06 + trowel * 0.05 - grain * 0.03 - hole * 0.1
    ao = np.clip(1 - hole * 0.45 - crack * 0.45, 0, 1) * lerp(0.92, 1, smooth(-0.6, 0.3, mott))
    return alb, normal_from(h, size), np.zeros_like(U), ao, sm


def asphalt(size):
    f1, f2, ident, _, _ = worley(300, 300, 101)
    r = rng(102)
    tone = r.random(300 * 300, dtype=np.float32)[ident]
    lift = r.random(300 * 300, dtype=np.float32)[ident]
    stone = 1 - smooth(0.28, 0.58, f1)
    macro = fbm(3, 3, 103, 5, 0.55)
    mid = fbm(16, 16, 104, 4, 0.6)
    wu, wv = U + fbm(12, 12, 105, 4) * 0.02, V + fbm(12, 12, 106, 4) * 0.02
    crack = isoline(fbm(3, 3, 107, 5, 0.5, wu, wv), 1.0) * smooth(0.15, 0.32, fbm(3, 3, 108, 2))

    # damp: puddle cores that are mirror flat, with a darker wet margin round them
    level = fbm(4, 4, 109, 5, 0.5) + fbm(2, 2, 110, 1) * 0.35 - mid * 0.05
    wet = smooth(0.10, 0.30, level)
    pool = smooth(0.24, 0.33, level)

    worn = 1 - smooth(0.75, 0.95, tone)
    lum = 0.265 + stone * (tone - 0.42) * 0.13 + macro * 0.045 + mid * 0.03
    lum = lum + (1 - worn) * stone * 0.025 - (1 - stone) * 0.035
    alb = grey(lum, (1.0, 0.995, 0.985))
    dust = smooth(0.15, 0.7, fbm(5, 5, 111, 5, 0.6)) * (1 - wet)
    alb = mix(alb, rgb((0.40, 0.375, 0.335)), dust * 0.28)
    alb = mix(alb, rgb((0.10, 0.10, 0.10)), crack * 0.75)
    alb = alb * (1 - wet * 0.34 - pool * 0.12)[..., None]

    h = stone * (0.0016 + lift * 0.0024) + mid * 0.002 - crack * 0.008
    h = h * (1 - pool * 0.96) * (1 - wet * 0.35)
    sm = 0.20 + stone * 0.07 + tone * 0.05
    sm = lerp(sm, 0.62 + stone * 0.05, wet)
    sm = lerp(sm, 0.93, pool)
    ao = np.clip(1 - (1 - stone) * 0.22 * (1 - pool) - crack * 0.4, 0, 1)
    return alb, normal_from(h, size), np.zeros_like(U), ao, sm


def brick(size):
    cols, rows = 4, 12
    wu, wv = U + fbm(24, 24, 121, 4) * 0.0032, V + fbm(24, 24, 122, 4) * 0.0032
    y = wv * rows + 0.5                       # half a course off, so the tile edge is not a mortar line
    row = np.floor(y).astype(int)
    x = wu * cols + (row % 2) * 0.5 + 0.25
    col = np.floor(x).astype(int)
    bid = (row % rows) * cols + (col % cols)
    r = rng(123)
    k = rows * cols
    slip = r.uniform(-0.0012, 0.0012, (2, k)).astype(np.float32)
    ex = (0.5 - np.abs(x - col - 0.5)) * size / cols + slip[0][bid]
    ey = (0.5 - np.abs(y - row - 0.5)) * size / rows + slip[1][bid]
    # rounded rectangle distance to the brick edge, 11 mm joints
    q, c = 0.0055, 0.007
    ix, iy = np.clip(q + c - ex, 0, None), np.clip(q + c - ey, 0, None)
    d = c - np.sqrt(ix * ix + iy * iy)
    d = np.where((ix > 0) & (iy > 0), d, np.minimum(ex, ey) - q)
    face = smooth(-0.0008, 0.0022, d)

    tone, hue, burnt = r.uniform(-1, 1, k).astype(np.float32), r.uniform(-1, 1, k).astype(np.float32), r.random(k)
    burnt = (burnt > 0.86).astype(np.float32)
    ou, ov = U + r.random(k).astype(np.float32)[bid], V + r.random(k).astype(np.float32)[bid]
    drag = fbm(8, 60, 124, 3, 0.55, ou, ov)
    sand = perlin(330, 330, 125) * 0.6 + perlin(160, 160, 126) * 0.6
    blot = fbm(12, 12, 127, 4, 0.6, ou, ov)
    pit = top(fbm(80, 80, 128, 2, 0.5, ou, ov), 0.014, 0.10)

    col_a = rgb((0.600, 0.315, 0.225)) + hue[bid][..., None] * rgb((0.030, 0.030, 0.012))
    alb = col_a * (1 + tone[bid] * 0.13 + blot * 0.20 + drag * 0.10 + sand * 0.07)[..., None]
    alb = mix(alb, rgb((0.345, 0.225, 0.205)), burnt[bid] * 0.62)
    alb = alb * (1 - pit * 0.26)[..., None]
    mortar = 0.585 + fbm(20, 20, 129, 4, 0.6) * 0.07 + sand * 0.06
    alb = mix(grey(mortar, (1.0, 0.965, 0.90)), alb, face)
    soot = smooth(0.0, 0.7, fbm(3, 3, 130, 5, 0.6))
    alb = alb * (1 - soot * 0.18)[..., None]
    bloom = smooth(0.35, 0.75, fbm(4, 4, 131, 5, 0.6))
    alb = mix(alb, rgb((0.70, 0.66, 0.60)), bloom * 0.16)

    relief = r.uniform(-1, 1, k).astype(np.float32)[bid]
    tilt = r.normal(0, 0.012, (2, k)).astype(np.float32)
    lean = (x - col - 0.5) * size / cols * tilt[0][bid] + (y - row - 0.5) * size / rows * tilt[1][bid]
    dome = smooth(-0.001, 0.010, d)
    h = face * (0.0030 + relief * 0.0005 + lean) + dome * 0.0016
    h = h + face * (blot * 0.0008 + drag * 0.0004 - pit * 0.0013) + sand * 0.00016
    sm = 0.20 + face * 0.06 + burnt[bid] * face * 0.14 - sand * 0.02
    ao = np.clip(lerp(0.58, 1.0, smooth(-0.004, 0.003, d)) - pit * face * 0.2, 0, 1)
    return alb, normal_from(blur(h, 0.6), size), np.zeros_like(U), ao, sm


def corrugated(size):
    ribs = 8
    f = np.abs((U * ribs) % 1.0 - 0.5) * 2            # 0 on the crown, 1 in the valley
    prof = 1 - smooth(0.30, 0.70, f)
    prof = blur(prof, 1.5, 0.01)
    dent = fbm(3, 4, 141, 3) * 0.0016
    grime = smooth(-0.1, 0.8, fbm(5, 4, 142, 5, 0.6))
    drip = smooth(0.12, 0.62, fbm(44, 2, 143, 3, 0.6)) * smooth(-0.4, 0.4, fbm(6, 4, 144, 3))
    film = fbm(8, 8, 145, 4, 0.6)
    flake = fbm(24, 24, 146, 4, 0.55) + fbm(4, 4, 147, 2) * 0.8
    chip = top(flake, 0.0025, 0.02)
    primer = top(flake, 0.0065, 0.02)
    scr = scratches(26, 148, (0.03, 0.16), np.pi / 2, 0.5, width=0.6)

    lum = 0.900 + film * 0.022 - grime * 0.055 - drip * 0.085 - (1 - prof) * 0.045
    alb = grey(lum, (1.0, 0.994, 0.98))
    alb = mix(alb, rgb((0.70, 0.68, 0.66)), primer * 0.7)
    alb = mix(alb, rgb((0.62, 0.61, 0.60)), scr * 0.4)
    alb = mix(alb, rgb((0.48, 0.45, 0.425)), chip)

    h = prof * 0.021 + dent - primer * 0.0002 - chip * 0.0003 + fbm(60, 60, 149, 2) * 0.00006
    sm = 0.56 + film * 0.06 - grime * 0.15 - drip * 0.16 - (1 - prof) * 0.05
    ao = lerp(0.70, 1.0, smooth(0.0, 0.75, prof))
    return alb, normal_from(h, size), chip * 0.8, ao, lerp(sm, 0.42, chip)


def rubber(size):
    f1, _, ident, _, _ = worley(120, 120, 151)
    bump = 1 - smooth(0.15, 0.6, f1)
    mott = fbm(6, 6, 152, 5, 0.6)
    dust = smooth(0.05, 0.75, fbm(4, 4, 153, 5, 0.65))
    scuff = scratches(70, 154, (0.02, 0.14), width=0.8)
    nick = top(fbm(26, 26, 155, 3), 0.003, 0.03)
    lum = 0.150 + mott * 0.022 + bump * 0.012 + perlin(300, 300, 156) * 0.010
    alb = grey(lum, (1.0, 0.995, 0.985))
    alb = mix(alb, rgb((0.34, 0.315, 0.28)), dust * 0.26)
    alb = mix(alb, rgb((0.31, 0.305, 0.30)), scuff * 0.40)
    alb = alb * (1 - nick * 0.35)[..., None]
    h = bump * 0.00020 + mott * 0.0007 - scuff * 0.00010 - nick * 0.0004
    sm = 0.40 + mott * 0.06 - dust * 0.16 - scuff * 0.06 - bump * 0.03
    ao = np.clip(0.90 + bump * 0.10 - nick * 0.3, 0, 1)
    return alb, normal_from(blur(h, 0.6), size), np.zeros_like(U), ao, sm


def fabric(size):
    n = 48                                      # 5 mm yarns, a coarse sheeting that still reads up close
    wu = U + fbm(6, 6, 161, 2) * 0.0035 + perlin(40, 6, 162) * 0.0010
    wv = V + fbm(6, 6, 163, 2) * 0.0035 + perlin(6, 40, 164) * 0.0010
    x, y = wu * n, wv * n
    cx, cy = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x - cx - 0.5, y - cy - 0.5
    over = ((cx + cy) % 2) == 0                 # warp (vertical yarn) on top
    bow = lambda q: np.sqrt(np.clip(np.cos(q * np.pi), 0, 1))
    warp_round = np.sqrt(np.clip(1 - (fx * 2.35) ** 2, 0, 1))
    weft_round = np.sqrt(np.clip(1 - (fy * 2.35) ** 2, 0, 1))
    warp_h = warp_round * (0.55 + 0.45 * bow(fy) * np.where(over, 1, -1))
    weft_h = weft_round * (0.55 - 0.45 * bow(fx) * np.where(over, 1, -1))
    top_is_warp = warp_h > weft_h
    hh = np.maximum(warp_h, weft_h)
    r = rng(165)
    tw, tf = r.normal(0, 1, n).astype(np.float32), r.normal(0, 1, n).astype(np.float32)
    yarn = np.where(top_is_warp, tw[cx % n], tf[cy % n])
    twist = np.where(top_is_warp, np.sin((fy * 3 + fx * 2.2) * 2 * np.pi), np.sin((fx * 3 + fy * 2.2) * 2 * np.pi))
    soil = smooth(-0.1, 0.8, fbm(3, 3, 166, 4, 0.6))
    lum = 0.76 + hh * 0.17 + yarn * 0.012 + twist * 0.012 - soil * 0.045
    alb = grey(lum, (1.0, 0.992, 0.975))
    h = hh * 0.0011 + twist * 0.00004 + fbm(3, 3, 167, 2) * 0.0012
    ao = np.clip(lerp(0.62, 1.0, smooth(0.0, 0.75, hh)), 0, 1)
    sm = 0.17 + hh * 0.06 - soil * 0.03
    return alb, normal_from(blur(h, 0.7), size), np.zeros_like(U), ao, sm


def darkmetal(size):
    cast = fbm(90, 90, 171, 3, 0.6)
    mott = fbm(5, 5, 172, 5, 0.6)
    brushed = perlin(12, 420, 173) * 0.6 + perlin(5, 200, 174) * 0.5
    oil = smooth(0.12, 0.6, fbm(4, 4, 175, 4, 0.55))
    wear = smooth(0.05, 0.75, fbm(7, 7, 176, 5, 0.62)) ** 1.5
    scr = scratches(80, 178, (0.02, 0.16), width=0.55)
    lum = 0.325 + mott * 0.045 + cast * 0.025 + brushed * 0.022 - oil * 0.065
    alb = grey(lum, (0.965, 0.99, 1.035))
    alb = mix(alb, rgb((0.50, 0.50, 0.505)), np.clip(wear * 0.42 + scr * 0.36, 0, 1))
    rust = top(fbm(6, 6, 179, 6, 0.62), 0.03, 0.22) * 0.34
    alb = mix(alb, rgb((0.30, 0.225, 0.18)), rust)
    h = cast * 0.00022 + mott * 0.0008 - scr * 0.00010 - wear * 0.00008 + brushed * 0.00003
    sm = 0.50 + mott * 0.06 + oil * 0.17 + wear * 0.08 - rust * 0.45 - cast * 0.05 - scr * 0.04
    metal = np.clip(0.88 + wear * 0.08 - rust * 1.1, 0, 1)
    ao = np.clip(0.97 + cast * 0.06 - rust * 0.12, 0, 1)
    return alb, normal_from(h, size), metal, ao, sm


#          function      tile (m)  preview tint
SURFACES = {
    "Paint": (paint, 1.0, (1.0, 0.36, 0.02)),
    "Galvanised": (galvanised, 0.5, None),
    "Timber": (timber, 2.0, None),
    "Concrete": (concrete, 4.0, None),
    "Asphalt": (asphalt, 6.0, None),
    "Brick": (brick, 1.0, None),
    "Corrugated": (corrugated, 1.0, (0.20, 0.05, 0.33)),
    "Rubber": (rubber, 0.5, None),
    "Fabric": (fabric, 0.25, (1.0, 0.80, 0.08)),
    "DarkMetal": (darkmetal, 1.0, None),
}


# ------------------------------------------------------------------ files

def write_png(path, arr):
    """arr float 0..1, [v up, u, 3|4]; written as raw 8-bit values with no colour management."""
    a = np.clip(np.flipud(arr) * 255 + 0.5, 0, 255).astype(np.uint8)
    h, w, c = a.shape
    up = a.copy()
    up[1:] = a[1:] - a[:-1]                     # PNG "Up" filter
    raw = np.empty((h, 1 + w * c), np.uint8)
    raw[:, 0] = 2
    raw[:, 1:] = up.reshape(h, -1)

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, {3: 2, 4: 6}[c], 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(raw.tobytes(), 6)) + chunk(b"IEND", b""))


def read_png(path):
    """Reads back what write_png wrote. 0..255 ints, top row first."""
    data = open(path, "rb").read()
    pos, idat = 8, b""
    while pos < len(data):
        n = struct.unpack(">I", data[pos:pos + 4])[0]
        tag = data[pos + 4:pos + 8]
        if tag == b"IHDR":
            w, h, _, ct = struct.unpack(">IIBB", data[pos + 8:pos + 18])
        elif tag == b"IDAT":
            idat += data[pos + 8:pos + 8 + n]
        pos += 12 + n
    c = {2: 3, 6: 4}[ct]
    raw = np.frombuffer(zlib.decompress(idat), np.uint8).reshape(h, 1 + w * c)
    return np.cumsum(raw[:, 1:].reshape(h, w, c), axis=0, dtype=np.uint8).astype(np.int32)


def paths(name):
    return [os.path.join(OUT, f"{name}_{k}.png") for k in ("Albedo", "Normal", "Mask")]


def build(name):
    fn, size, _ = SURFACES[name]
    alb, nrm, metal, ao, sm = fn(size)
    pa, pn, pm = paths(name)
    write_png(pa, alb)
    write_png(pn, nrm * 0.5 + 0.5)
    write_png(pm, np.stack([metal, ao, np.zeros_like(ao), sm], -1))


def check(name):
    for path in paths(name):
        a = read_png(path)
        kind = path.rsplit("_", 1)[1][:-4]
        line = f"{name:11s}{kind:7s}"
        for axis, label in ((0, "rows"), (1, "cols")):
            d = np.abs(a - np.roll(a, 1, axis=axis)).mean(axis=(1 - axis, 2))   # d[0] is the wrap
            inner = d[1:]
            rank = (inner < d[0]).mean() * 100
            line += f" {label}: seam {d[0]:5.2f} inner mean {inner.mean():5.2f} max {inner.max():5.2f} (pct {rank:3.0f})"
        if kind == "Albedo":
            line += " | mean sRGB %.3f (%.2f %.2f %.2f)" % ((a.mean() / 255,) + tuple(a.mean((0, 1)) / 255))
        if kind == "Mask":
            line += " | metal %.2f ao %.2f smooth %.2f [%.2f..%.2f]" % (
                a[..., 0].mean() / 255, a[..., 1].mean() / 255, a[..., 3].mean() / 255,
                np.percentile(a[..., 3], 1) / 255, np.percentile(a[..., 3], 99) / 255)
        print(line)


# ------------------------------------------------------------------ previews

def surface_material(bpy, name, tint=None, tile=None):
    """Principled material reading the three maps the way Unity will. UVs are in metres."""
    size = SURFACES[name][1] if tile is None else tile
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    uv = nt.nodes.new("ShaderNodeUVMap")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (1 / size, 1 / size, 1)
    nt.links.new(uv.outputs[0], mp.inputs[0])

    def tex(path, srgb):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(path, check_existing=True)
        t.image.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
        t.image.alpha_mode = "CHANNEL_PACKED"
        nt.links.new(mp.outputs[0], t.inputs[0])
        return t

    pa, pn, pm = paths(name)
    a, n, k = tex(pa, True), tex(pn, False), tex(pm, False)
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(k.outputs[0], sep.inputs[0])

    def product(x, y):
        q = nt.nodes.new("ShaderNodeVectorMath")
        q.operation = "MULTIPLY"
        nt.links.new(x, q.inputs[0])
        if isinstance(y, tuple):
            q.inputs[1].default_value = y
        else:
            nt.links.new(y, q.inputs[1])
        return q.outputs[0]

    col = product(a.outputs[0], sep.outputs[1])
    if tint:
        col = product(col, tuple(tint))
    nt.links.new(col, bsdf.inputs["Base Color"])
    nt.links.new(sep.outputs[0], bsdf.inputs["Metallic"])
    inv = nt.nodes.new("ShaderNodeMath")
    inv.operation = "SUBTRACT"
    inv.inputs[0].default_value = 1
    nt.links.new(k.outputs[1], inv.inputs[1])
    nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(n.outputs[0], nm.inputs["Color"])
    nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
    return m


def preview(name):
    """A 2x2-tile wall, plus a ball and a tube at true texel scale relative to the tile."""
    import bpy
    import math
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    _, size, tint = SURFACES[name]
    mat = surface_material(bpy, name, tint, tile=1.0)

    def add(obj_uv):
        o = bpy.context.object
        o.data.materials.append(mat)
        layer = o.data.uv_layers.active.data
        for loop in layer:
            loop.uv = obj_uv(loop.uv)
        return o

    floor = name in ("Asphalt", "Timber")
    if floor:
        bpy.ops.mesh.primitive_plane_add(size=5, location=(0, 0.6, 0))
        add(lambda q: (q[0] * 2, q[1] * 2))
    else:
        bpy.ops.mesh.primitive_plane_add(size=4, location=(0, 1.2, 1.5), rotation=(math.pi / 2, 0, 0))
        add(lambda q: (q[0] * 2, q[1] * 2))
        bpy.ops.mesh.primitive_plane_add(size=8, location=(0, -2.79, 0))
        g = bpy.data.materials.new("ground")
        g.use_nodes = True
        g.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.05, 0.05, 0.06, 1)
        bpy.context.object.data.materials.append(g)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=64, ring_count=32, radius=0.55, location=(-0.72, -0.4, 0.55))
    add(lambda q: (q[0] * 3, q[1] * 1.5))
    bpy.ops.object.shade_smooth()
    bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=0.28, depth=1.7, location=(0.75, -0.5, 0.29),
                                        rotation=(0, math.pi / 2, math.radians(28)))
    add(lambda q: (q[1] * 4 if floor else q[0] * 2, q[0] * 2 if floor else q[1] * 4))
    bpy.ops.object.shade_smooth_by_angle(angle=0.7)

    def area(loc, rot, size_, power, colour):
        d = bpy.data.lights.new("a", "AREA")
        d.size, d.energy, d.color = size_, power, colour
        o = bpy.data.objects.new("a", d)
        o.location, o.rotation_euler = loc, rot
        sc.collection.objects.link(o)

    area((-3.2, -2.6, 4.0), (math.radians(48), 0, math.radians(-50)), 0.9, 260, (1.0, 0.86, 0.68))
    area((3.5, -1.2, 2.4), (math.radians(65), 0, math.radians(75)), 1.6, 70, (0.55, 0.68, 1.0))
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.19, 0.27, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c"))
    cam.location = (0, -4.6, 2.0 if not floor else 2.4)
    cam.rotation_euler = (math.radians(80 if not floor else 66), 0, 0)
    cam.data.lens = 48
    sc.collection.objects.link(cam)
    sc.camera = cam
    render(bpy, sc, os.path.join(PREVIEWS, f"surface_{name}.png"))


def render(bpy, sc, path):
    sc.render.engine = "BLENDER_EEVEE"
    sc.eevee.taa_render_samples = 24
    if hasattr(sc.eevee, "use_raytracing"):
        sc.eevee.use_raytracing = True
    sc.render.resolution_x, sc.render.resolution_y = 960, 720
    sc.render.image_settings.file_format = "PNG"
    sc.view_settings.view_transform = "Khronos PBR Neutral"      # keeps brand colours honest
    sc.render.filepath = path
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.render.render(write_still=True)


def sheet(names):
    """Raw albedo tiled 2x2 with the seams through the middle, five across, for eyeballing repeats."""
    cells = []
    for n in names:
        a = read_png(paths(n)[0])[::2, ::2, :3] / 255.0
        cells.append(np.tile(a, (2, 2, 1))[::2, ::2])
    while len(cells) % 5:
        cells.append(np.zeros_like(cells[0]))
    rows = [np.concatenate(cells[i:i + 5], 1) for i in range(0, len(cells), 5)]
    os.makedirs(PREVIEWS, exist_ok=True)
    write_png(os.path.join(PREVIEWS, "surfaces_2x2_albedo.png"), np.flipud(np.concatenate(rows, 0)))


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    flags = {a for a in args if a.startswith("--")}
    names = [a for a in args if not a.startswith("--")] or list(SURFACES)
    os.makedirs(OUT, exist_ok=True)
    for n in names:
        if "--no-build" not in flags:
            build(n)
        if "--check" in flags:
            check(n)
        if "--preview" in flags:
            preview(n)
    if "--sheet" in flags:
        sheet(names)


if __name__ == "__main__":
    main()
