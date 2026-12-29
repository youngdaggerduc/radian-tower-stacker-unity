"""Bakes the dust and smoke sheet: python Art/scripts/effects.py

Assets/Resources/Effects/Smoke.png, a 4 x 4 sheet of different puffs, 256 px each.
R, G = surface direction (0.5 is facing the viewer), B = how much light reaches it, A = density.
Storing direction instead of a painted-on shade lets the game light the dust with the real sun, floodlights and sky.
"""
import os

import numpy as np
from PIL import Image

N = 256
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def noise(cells, rng):
    g = rng.random((cells + 1, cells + 1))
    t = np.linspace(0, cells, N, endpoint=False)
    i, f = t.astype(int), t % 1
    f = f * f * f * (f * (f * 6 - 15) + 10)
    a, b = g[i][:, i], g[i][:, i + 1]
    c, d = g[i + 1][:, i], g[i + 1][:, i + 1]
    fx, fy = f[None, :], f[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(cells, octaves, rng):
    out, amp, total = 0, 1.0, 0
    for k in range(octaves):
        out, total, amp = out + noise(cells * 2 ** k, rng) * amp, total + amp, amp * 0.55
    return out / total


def blur(a, r):
    x = np.arange(-3 * r, 3 * r + 1)
    k = np.exp(-x * x / (2 * r * r))
    k /= k.sum()
    a = np.apply_along_axis(lambda v: np.convolve(np.pad(v, 3 * r, "edge"), k, "valid"), 0, a)
    return np.apply_along_axis(lambda v: np.convolve(np.pad(v, 3 * r, "edge"), k, "valid"), 1, a)


def puff(seed):
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:N, 0:N] / N * 2 - 1
    # A handful of overlapping billows, then roughened.
    height = np.zeros((N, N))
    for _ in range(11):
        a, d, r = rng.random() * 6.283, rng.random() ** 0.6 * 0.46, rng.uniform(0.30, 0.52)
        cx, cy = d * np.cos(a), d * np.sin(a)
        wx, wy = x + (fbm(4, 3, rng) - .5) * .35, y + (fbm(4, 3, rng) - .5) * .35
        height = np.maximum(height, np.sqrt(np.clip(r * r - (wx - cx) ** 2 - (wy - cy) ** 2, 0, None)) + 0.15 * (r > 0) * np.clip(1 - np.hypot(wx, wy), 0, 1))
    detail = fbm(7, 5, rng)
    height = height * (0.45 + 1.1 * detail)
    edge = np.clip((0.98 - np.hypot(x, y)) / 0.5, 0, 1)
    density = blur(np.clip((height - 0.06) / 0.62, 0, 1), 2) ** 1.35 * edge * edge * (3 - 2 * edge)
    soft = blur(height, 6)
    gy, gx = np.gradient(soft * N / 2)
    n = np.stack([-gx, gy, np.full_like(gx, 1.5)], -1)      # image rows run down, world up is up
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    light = np.clip(0.78 + (blur(height, 2) - blur(height, 16)) * 1.1, 0.35, 1)
    return np.stack([n[..., 0] * .5 + .5, n[..., 1] * .5 + .5, light, density], -1)


sheet = np.concatenate([np.concatenate([puff(r * 4 + c + 5) for c in range(4)], 1) for r in range(4)], 0)
out = os.path.join(ROOT, "Assets", "Resources", "Effects")
os.makedirs(out, exist_ok=True)
Image.fromarray((np.clip(sheet, 0, 1) * 255 + .5).astype(np.uint8), "RGBA").save(os.path.join(out, "Smoke.png"))
lit = np.clip((sheet[..., 0] * 2 - 1) * -.5 + (sheet[..., 1] * 2 - 1) * .6 + .45, 0, 1) * sheet[..., 2]
over = lit * sheet[..., 3] + 0.12 * (1 - sheet[..., 3])
os.makedirs(os.path.join(ROOT, "Art", "previews", "effects"), exist_ok=True)
Image.fromarray((over * 255).astype(np.uint8)).save(os.path.join(ROOT, "Art", "previews", "effects", "Smoke.png"))
print("smoke sheet", sheet.shape, "coverage", round(float((sheet[..., 3] > .05).mean()), 2))
