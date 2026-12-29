"""Radian Tower Stacker: the 17 stackable scaffold bays.

blender.exe -b --factory-startup -P Art/scripts/bays.py -- [names...] [--no-export] [--no-render] [--angle] [--detail] [--stack] [--lineup] [--reimport]

No names = all bays. Blender axes: X right, -Y front (game camera side), Z up. See Art/ART_SPEC.md.
"""
import contextlib
import math
import os
import random
import sys
from math import cos, pi, radians, sin

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Quaternion, Vector

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "Resources", "Models", "Bays")
PREVIEWS = os.path.join(ROOT, "Art", "previews", "bays")

SLOTS = ["Frame", "Accent", "Deck", "Steel", "DarkMetal", "Rubber", "Hazard", "Orange", "Purple", "White",
         "Glass", "Glow", "Brick", "Concrete", "Fabric", "Skin"]
DEPTH = 2.2
END = 0.35                   # the outer strip of each side that the game moves without stretching
R = 0.10                     # standard (upright) radius
INSET = 0.17                 # standard axis to the side of the bay
SY = 0.93                    # standard axis, front and rear
LOW = 0.24                   # bottom ledger height
FLOOR = 0.35                 # top of the lower lift boards; features stand here
FLAT, ROUND = 40, 62         # smoothing angles


def ceiling(h):
    return h - 0.36          # underside of the top ledgers


# ------------------------------------------------------------------------------------------------ mesh builder

class Mesh:
    """Collects closed solids. Each solid gets real-scale UVs, a slot, a kind (for the checks) and a smoothing angle."""

    def __init__(self, seed=1):
        self.v, self.f, self.uv, self.mat, self.kind, self.ang, self.part = [], [], [], [], [], [], []
        self.parts = 0
        self.group, self.pivots, self.current, self.framing = [], {}, None, False
        self.rng = random.Random(seed)

    @contextlib.contextmanager
    def loose(self, kind, pivot=None):
        """Everything added inside becomes one separate object. C = cargo that rattles and spills, H = hangs from
        `pivot`, S = cloth hung from `pivot`. The outermost group wins."""
        if self.current:
            yield
            return
        self.current = f"{kind}{len(self.pivots) + 1}"
        self.pivots[self.current] = pivot
        yield
        self.current = None

    def add(self, verts, faces, uvs, mat, kind="feature", ang=FLAT, X=None):
        base = len(self.v)
        off = (self.rng.random() * 3, self.rng.random() * 3)
        self.v += [tuple(X @ Vector(p)) if X else tuple(p) for p in verts]
        s = SLOTS.index(mat)
        for face, uv in zip(faces, uvs):
            self.f.append([base + i for i in face])
            self.uv.append([(u + off[0], w + off[1]) for u, w in uv])
            self.mat.append(s)
            self.kind.append(kind)
            self.ang.append(ang)
            self.part.append(self.parts)
        # Scaffold tubes and boards are the frame; anything else that isn't loose is the bay's fixed centrepiece.
        self.group.append(self.current or ("F" if self.framing or kind != "feature" else "U1"))
        self.parts += 1

    # ---- primitives
    def box(self, c, s, mat, b=0.01, rot=None, kind="feature", taper=1.0):
        """Chamfered box; `taper` scales the top in X and Y. rot = Euler tuple in degrees or a Matrix."""
        h = [x / 2 for x in s]
        b = min(b, min(h) * 0.8)
        verts, idx = [], {}
        signs = [(x, y, z) for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
        for sg in signs:
            for ax in range(3):
                if b <= 0 and ax:
                    idx[sg, ax] = idx[sg, 0]
                    continue
                p = [sg[k] * (h[k] - (0 if k == ax else b)) for k in range(3)]
                if taper != 1 and sg[2] > 0:
                    p[0] *= taper
                    p[1] *= taper
                idx[sg, ax] = len(verts)
                verts.append(Vector(p))
        faces = []
        for ax in range(3):
            o = [k for k in range(3) if k != ax]
            for s1 in (-1, 1):
                q = []
                for a, c2 in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                    sg = [0, 0, 0]
                    sg[ax], sg[o[0]], sg[o[1]] = s1, a, c2
                    q.append(idx[tuple(sg), ax])
                faces.append(q)
        if b > 0:
            for ax in range(3):          # chamfers running along ax
                o = [k for k in range(3) if k != ax]
                for a in (-1, 1):
                    for c2 in (-1, 1):
                        lo, hi = [0, 0, 0], [0, 0, 0]
                        lo[ax], hi[ax] = -1, 1
                        lo[o[0]] = hi[o[0]] = a
                        lo[o[1]] = hi[o[1]] = c2
                        lo, hi = tuple(lo), tuple(hi)
                        faces.append([idx[lo, o[0]], idx[hi, o[0]], idx[hi, o[1]], idx[lo, o[1]]])
            for sg in signs:
                faces.append([idx[sg, 0], idx[sg, 1], idx[sg, 2]])
        order = sorted(range(3), key=lambda k: -s[k])
        out, uvs = [], []
        for f in faces:
            pts = [verts[i] for i in f]
            n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
            if n.dot(sum(pts, Vector()) / len(pts)) < 0:
                f, pts, n = f[::-1], pts[::-1], -n
            k = max(range(3), key=lambda i: abs(n[i]))
            a, c2 = [i for i in order if i != k]      # U follows the longer side, so timber grain runs along boards
            n.normalize()
            stretch = 1 / max(abs(n[k]), 0.5)         # chamfers: undo the projection squash on the short axis
            uvs.append([(p[a], p[c2] * stretch) for p in pts])
            out.append(f)
        if rot is None:
            X = Matrix.Translation(c)
        elif isinstance(rot, Matrix):
            X = Matrix.Translation(c) @ rot.to_4x4()
        else:
            X = Matrix.Translation(c) @ Euler([radians(a) for a in rot]).to_matrix().to_4x4()
        self.add(verts, out, uvs, mat, kind, FLAT, X)

    def beam(self, p0, p1, w, t, mat, b=0.008, up=(0, 0, 1), kind="feature"):
        """Box running from p0 to p1: `w` across, `t` thick along `up`."""
        p0, p1 = Vector(p0), Vector(p1)
        x = (p1 - p0).normalized()
        y = Vector(up).cross(x).normalized()
        z = x.cross(y)
        self.box((p0 + p1) / 2, ((p1 - p0).length, w, t), mat, b, Matrix((x, y, z)).transposed(), kind)

    def lathe(self, prof, mat, n=12, X=None, kind="feature", ang=ROUND, phase=0.0):
        """Revolve (radius, height) pairs, listed bottom to top, into a closed solid."""
        verts, rings = [], []
        for r, z in prof:
            if r <= 1e-6:
                rings.append([len(verts)])
                verts.append((0, 0, z))
            else:
                rings.append(list(range(len(verts), len(verts) + n)))
                verts += [(r * cos(phase + 2 * pi * i / n), r * sin(phase + 2 * pi * i / n), z) for i in range(n)]
        faces, uvs, along = [], [], 0.0
        for j in range(len(prof) - 1):
            (r0, z0), (r1, z1) = prof[j], prof[j + 1]
            a, b2 = rings[j], rings[j + 1]
            step = math.hypot(r1 - r0, z1 - z0)
            arc = 2 * pi / n
            for i in range(n):
                k = (i + 1) % n
                m, c = arc * (i + 0.5), arc * i
                ua0, ua1, ub0, ub1 = (m + (c - m)) * r0, (c + arc) * r0, c * r1, (c + arc) * r1
                mid0, mid1 = (ua0 + ua1) / 2, (ub0 + ub1) / 2
                base = arc * (i + 0.5) * max(r0, r1)
                q0, q1 = (base + ua0 - mid0, along), (base + ua1 - mid0, along)
                q2, q3 = (base + ub1 - mid1, along + step), (base + ub0 - mid1, along + step)
                if len(a) == 1 and len(b2) == 1:
                    continue
                if len(a) == 1:
                    faces.append([a[0], b2[k], b2[i]])
                    uvs.append([(base, along), q2, q3])
                elif len(b2) == 1:
                    faces.append([a[i], a[k], b2[0]])
                    uvs.append([q0, q1, (base, along + step)])
                else:
                    faces.append([a[i], a[k], b2[k], b2[i]])
                    uvs.append([q0, q1, q2, q3])
            along += step
        if len(rings[0]) > 1:
            faces.append(rings[0][::-1])
            uvs.append([(-verts[i][0], verts[i][1]) for i in rings[0][::-1]])
        if len(rings[-1]) > 1:
            faces.append(rings[-1])
            uvs.append([verts[i][:2] for i in rings[-1]])
        self.add(verts, faces, uvs, mat, kind, ang, X)

    def tube(self, p0, p1, r, mat, n=10, r2=None, kind="feature", ang=ROUND, bevel=0.0):
        p0, p1 = Vector(p0), Vector(p1)
        d = p1 - p0
        r2 = r if r2 is None else r2
        prof = [(r, 0), (r2, d.length)]
        if bevel:
            prof = [(r - bevel, 0), (r, bevel), (r2, d.length - bevel), (r2 - bevel, d.length)]
        self.lathe(prof, mat, n, Matrix.Translation(p0) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4(), kind, ang)

    def ball(self, c, r, mat, n=10, rings=5, squash=1.0):
        prof = [(r * sin(pi * i / rings), -r * squash * cos(pi * i / rings)) for i in range(rings + 1)]
        prof[0], prof[-1] = (0, -r * squash), (0, r * squash)
        self.lathe(prof, mat, n, Matrix.Translation(c))

    def sweep(self, pts, r, mat, n=8, kind="feature"):
        """Round tube along a polyline, with a twist-free frame."""
        pts = [Vector(p) for p in pts]
        tang = [(pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized() for i in range(len(pts))]
        side = tang[0].orthogonal().normalized()
        verts, along, dist = [], [], 0.0
        for i, p in enumerate(pts):
            if i:
                side = (tang[i - 1].rotation_difference(tang[i]) @ side).normalized()
                dist += (p - pts[i - 1]).length
            along.append(dist)
            other = tang[i].cross(side)
            verts += [p + (side * cos(2 * pi * k / n) + other * sin(2 * pi * k / n)) * r for k in range(n)]
        faces, uvs = [], []
        w = 2 * pi * r / n
        for i in range(len(pts) - 1):
            for k in range(n):
                k2 = (k + 1) % n
                faces.append([i * n + k, i * n + k2, (i + 1) * n + k2, (i + 1) * n + k])
                uvs.append([(along[i], k * w), (along[i], (k + 1) * w), (along[i + 1], (k + 1) * w), (along[i + 1], k * w)])
        disc = [(r * cos(2 * pi * k / n), r * sin(2 * pi * k / n)) for k in range(n)]
        faces.append(list(range(n))[::-1])
        uvs.append(disc[::-1])
        last = (len(pts) - 1) * n
        faces.append([last + k for k in range(n)])
        uvs.append(disc)
        self.add(verts, faces, uvs, mat, kind, ROUND)

    def prism(self, outline, z0, z1, mat, X=None, b=0.0, kind="feature", ang=FLAT):
        """Extrude a counter-clockwise outline from z0 to z1, chamfering the z1 end (and z0 when b is a pair)."""
        b0, b1 = b if isinstance(b, tuple) else (0.0, b)
        n = len(outline)

        def inset(d):
            if d <= 0:
                return list(outline)
            res = []
            for i in range(n):
                p0, p, p1 = (Vector(outline[(i + k) % n]) for k in (-1, 0, 1))
                e0, e1 = (p - p0).normalized(), (p1 - p).normalized()
                n0, n1 = Vector((-e0.y, e0.x)), Vector((-e1.y, e1.x))
                m = n0 + n1
                res.append(tuple(p + m * (d / max(m.dot(n0), 0.35))))
            return res
        rings = []
        if b0:
            rings.append((inset(b0), z0))
        rings.append((outline, z0 + b0))
        rings.append((outline, z1 - b1))
        if b1:
            rings.append((inset(b1), z1))
        verts = [(p[0], p[1], z) for ring, z in rings for p in ring]
        faces, uvs = [], []
        per = [0.0]
        for i in range(n):
            per.append(per[-1] + math.dist(outline[i], outline[(i + 1) % n]))
        for j in range(len(rings) - 1):
            dz = math.hypot(rings[j + 1][1] - rings[j][1], (b0 if j == 0 and b0 else b1 if j == len(rings) - 2 and b1 else 0))
            v0 = rings[j][1]
            for i in range(n):
                k = (i + 1) % n
                faces.append([j * n + i, j * n + k, (j + 1) * n + k, (j + 1) * n + i])
                uvs.append([(per[i], v0), (per[i + 1], v0), (per[i + 1], v0 + dz), (per[i], v0 + dz)])
        top = (len(rings) - 1) * n
        faces.append(list(range(n))[::-1])
        uvs.append([(-p[0], p[1]) for p in rings[0][0]][::-1])
        faces.append([top + i for i in range(n)])
        uvs.append([tuple(p) for p in rings[-1][0]])
        self.add(verts, faces, uvs, mat, kind, ang, X)


def cargo(fn):
    """Marks a prop builder's output as one loose item."""
    def wrapped(m, *args, **kw):
        with m.loose("C"):
            return fn(m, *args, **kw)
    return wrapped


def facing_front(y):
    """Local (x, y) -> world (X, Z); extrusion runs towards the viewer from the plane Y = y."""
    return Matrix(((1, 0, 0, 0), (0, 0, -1, y), (0, 1, 0, 0), (0, 0, 0, 1)))


def facing_side(x):
    """Local (x, y) -> world (Y, Z); extrusion runs along +X from the plane X = x."""
    return Matrix(((0, 0, 1, x), (1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def lerp(a, b, t):
    return a + (b - a) * t


def curve(pts, steps=3):
    """Catmull-Rom through the points, for cables and hoses."""
    p = [Vector(q) for q in pts]
    p = [p[0] * 2 - p[1], *p, p[-1] * 2 - p[-2]]
    out = []
    for a, b, c, d in zip(p, p[1:], p[2:], p[3:]):
        for k in range(steps):
            t = k / steps
            out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return out + [p[-2]]


# ------------------------------------------------------------------------------------------------ scaffold parts

def rosette(m, x, y, z):
    pts = [((0.165 if i % 2 else 0.146) * cos(2 * pi * i / 16), (0.165 if i % 2 else 0.146) * sin(2 * pi * i / 16)) for i in range(16)]
    m.prism(pts, -0.021, 0.021, "Steel", Matrix.Translation((x, y, z)), b=0.008 if y < 0 else 0, kind="post")


def wedge_head(m, x, y, z, dx, dy):
    """Cast ledger end gripping the rosette, with its wedge pin hammered through."""
    along = Vector((dx, dy, 0))
    c = Vector((x, y, z)) + along * 0.133
    size = (0.078, 0.088, 0.135) if dx else (0.088, 0.078, 0.135)
    m.box(c, size, "Steel", 0.014 if y < 0 else 0, kind="post")
    p = Vector((x, y, z + 0.012)) + along * 0.143
    m.box(p, (0.034, 0.016, 0.215) if dx else (0.016, 0.034, 0.215), "DarkMetal", 0, kind="post")


def ledger(m, x0, x1, y, z, mat, r=0.052):
    m.tube((x0 + 0.12, y, z), (x1 - 0.12, y, z), r, mat, 12, kind="h")
    wedge_head(m, x0, y, z, 1, 0)
    wedge_head(m, x1, y, z, -1, 0)


def transom(m, x, z, mat, r=0.05):
    m.tube((x, -SY + 0.12, z), (x, SY - 0.12, z), r, mat, 10, kind="post")
    wedge_head(m, x, -SY, z, 0, 1)
    wedge_head(m, x, SY, z, 0, -1)


def brace(m, x0, z0, x1, z1, y=1.025):
    """Rear diagonal. Its ends stay in the end zones so it remains straight when the game widens the bay."""
    m.tube((x0, y, z0), (x1, y, z1), 0.042, "Steel", 10, kind="brace")
    for x, z in ((x0, z0), (x1, z1)):
        m.tube((x, y - 0.062, z), (x, y + 0.062, z), 0.072 if y < 1.03 else 0.080, "Steel", 10, kind="post")


def foot(m, x, y):
    m.lathe([(0.158, 0), (0.158, 0.018), (0.128, 0.03), (0.128, 0.118), (0.112, 0.134)], "Steel", 14 if y < 0 else 10,
            Matrix.Translation((x, y, 0)), "post")
    if y > 0:
        return
    m.tube((x - 0.05, y - 0.115, 0.078), (x - 0.05, y - 0.152, 0.078), 0.02, "DarkMetal", 6, kind="post", ang=FLAT)
    m.tube((x + 0.05, y - 0.115, 0.078), (x + 0.05, y - 0.152, 0.078), 0.02, "DarkMetal", 6, kind="post", ang=FLAT)


def planks(m, x0, x1, y0, y1, top, count, t=0.052, jitter=0.012, joints=(), hole=None):
    """Individual scaffold boards with banded ends. `top` is the exact height of the bands.

    joints = candidate X positions for staggered butt joints on long decks; hole = (xa, xb, ya, yb) hatch opening.
    """
    pitch = (y1 - y0) / count
    for i in range(count):
        y = y0 + pitch * (i + 0.5)
        a, b = x0 + m.rng.uniform(0.004, jitter + 0.004), x1 - m.rng.uniform(0.004, jitter + 0.004)
        cuts = [a]
        if hole and hole[2] < y < hole[3]:
            cuts += [hole[0], hole[1]]
        elif joints:
            j = joints[i % len(joints)]
            cuts += [j - 0.006, j + 0.006]
        cuts.append(b)
        w = pitch - m.rng.uniform(0.024, 0.042)
        for a, b in zip(cuts[::2], cuts[1::2]):
            drop = 0.004 + m.rng.uniform(0, 0.009)
            m.box(((a + b) / 2, y, top - drop - t / 2), (b - a, w, t), "Deck", 0.008, kind="h")
            for e, s in ((a, 1), (b, -1)):
                kind = "post" if e in (cuts[0], cuts[-1]) else "feature"
                m.box((e + s * 0.022, y, top - (drop + t + 0.003) / 2), (0.052, w + 0.006, drop + t + 0.003), "Steel", 0, kind=kind)


def frame(m, w, h, mids=(), xs=(), xs_front=None, low_boards=6, knee=0.57, joints=(), low_joints=()):
    """The shared ringlock frame.

    mids = [(z, front ledger?, rear ledger?)] extra lifts; xs = intermediate standards, rear (and front unless
    xs_front is given, for bays whose centrepiece needs an open front); knee = front corner brace size, 0 for none.
    """
    m.framing = True
    ex = w / 2 - INSET
    rear = [-ex, *xs, ex]
    front = [-ex, *(xs if xs_front is None else xs_front), ex]
    high = h - 0.30
    levels = [LOW, *[z for z, _, _ in mids], high]
    bare = []                                             # ringlock standards carry a rosette about every 1.3 m
    for a, b in zip(levels, levels[1:]):
        n = max(1, round((b - a) / 1.3))
        bare += [lerp(a, b, i / n) for i in range(1, n)]

    for y, lines in ((-SY, front), (SY, rear)):
        for x in lines:
            m.tube((x, y, 0.004), (x, y, h - 0.066), R, "Frame", 16 if y < 0 else 12, kind="post")
            foot(m, x, y)
            for z in sorted(levels + bare):
                rosette(m, x, y, z)
        for z, f, r in [(LOW, True, True), *mids, (high, True, True)]:
            if (f if y < 0 else r):
                for a, b in zip(lines, lines[1:]):
                    ledger(m, a, b, y, z, "Accent")
    for x in rear:
        if x in front:
            for z in levels:
                transom(m, x, z, "Accent")
    lifts = [LOW, *[z for z, _, r in mids if r], high]
    k = 0
    for z0, z1 in zip(lifts, lifts[1:]):                  # rear diagonals, zig-zag from lift to lift
        for a, b in zip(rear, rear[1:]):
            if z1 - z0 > 0.85:
                p, q = (z0 + 0.13, z1 - 0.13) if k % 2 == 0 else (z1 - 0.13, z0 + 0.13)
                brace(m, a, p, b, q, 1.018 + 0.014 * (k % 2))
            k += 1
        k += 1 if len(rear) % 2 else 0
    for j, (z0, z1) in enumerate(zip(levels, levels[1:])):
        if z1 - z0 > 0.85:
            for x, s in ((-ex, 1), (ex, -1)):
                s = -s if j % 2 else s
                m.tube((x, -s * 0.87, z0 + 0.16), (x, s * 0.87, z1 - 0.17), 0.036, "Steel", 8, kind="post")
    if knee:
        for s in (-1, 1):
            m.tube((s * (ex - 0.05), -SY, high - knee - 0.09), (s * (ex - 0.05 - knee), -SY, high), 0.034, "Steel", 8, kind="brace")
            m.tube((s * ex, -SY, high - knee - 0.17), (s * ex, -SY, high - knee - 0.05), 0.122, "Steel", 14, kind="post", bevel=0.012)
            m.tube((s * (ex - 0.09 - knee), -SY, high), (s * (ex - 0.01 - knee), -SY, high), 0.072, "Steel", 12)

    # Deck: bearers across the ledgers, boards along the bay, toe boards front and rear.
    gaps = max(2, round(w / 1.15))
    for i in range(gaps + 1):
        x = lerp(-w / 2 + 0.304, w / 2 - 0.304, i / gaps)
        kind = "post" if i in (0, gaps) else "feature"
        m.box((x, 0, h - 0.158), (0.07, 1.98, 0.19), "Steel", 0, kind=kind)
    planks(m, -w / 2, w / 2, -1.045, 1.045, h, 9, joints=joints)
    m.box((0, 1.0775, h - 0.1), (w - 0.012, 0.045, 0.19), "Accent", 0.008, kind="h")
    m.box((0, -1.0725, h - 0.105), (w, 0.045, 0.21), "Hazard", 0.010, kind="h")
    clips = [-w / 2 + 0.17, *[lerp(-w / 2 + 0.17, w / 2 - 0.17, i / gaps) for i in range(1, gaps)], w / 2 - 0.17]
    for i, x in enumerate(clips):
        m.box((x, -1.078, h - 0.121), (0.055, 0.044, 0.236), "Steel", 0.006, kind="post" if i in (0, len(clips) - 1) else "feature")
    if low_boards:
        half = 0.125 * low_boards
        planks(m, -w / 2 + 0.03, w / 2 - 0.03, -half, half, FLOOR, low_boards, joints=low_joints)
    m.framing = False


# ------------------------------------------------------------------------------------------------ props

def ladder(m, p0, p1, width=0.42, side=(1, 0, 0), mat="Steel", pitch=0.3):
    p0, p1, s = Vector(p0), Vector(p1), Vector(side) * (width / 2)
    for k in (-1, 1):
        m.tube(p0 + s * k, p1 + s * k, 0.032, mat, 8)
    n = max(2, round((p1 - p0).length / pitch))
    for i in range(1, n):
        p = p0.lerp(p1, i / n)
        m.tube(p - s, p + s, 0.02, mat, 6)


@cargo
def brick_stack(m, x, y, z, nx, ny, nz, top_missing=0):
    """Banded pallet of bricks, only the visible ones modelled, with a part-used top course."""
    bl, bw, bh = 0.25, 0.125, 0.09
    lx, ly = nx * bl, ny * bw
    for i in range(3):
        m.box((x, y + (i - 1) * (ly / 2 - 0.05), z + 0.04), (lx + 0.06, 0.09, 0.075), "Deck", 0.006)
    slats = max(3, round(lx / 0.28))
    for i in range(slats):
        m.box((x + lerp(-lx / 2 + 0.04, lx / 2 - 0.04, i / (slats - 1)), y, z + 0.092), (0.13, ly + 0.06, 0.026), "Deck", 0)
    z0 = z + 0.105
    m.box((x, y, z0 + (nz - 1) * bh / 2), (lx - 0.06, ly - 0.06, (nz - 1) * bh - 0.03), "Brick", 0)
    for k in range(nz):
        top = k == nz - 1
        for j in range(ny):
            for i in range(nx):
                front, side = j == 0, i in (0, nx - 1)
                if not (front or side or top or k == nz - 2):
                    continue
                if not top and not front and j == ny - 1 and not side:
                    continue
                if top and (i * 7 + j * 3) % 10 < top_missing:
                    continue
                if k == nz - 2 and not (front or side) and not top_missing:
                    continue
                jit = m.rng.uniform(-0.006, 0.006)
                m.box((x - lx / 2 + bl * (i + 0.5) + jit, y - ly / 2 + bw * (j + 0.5) + jit * 0.6, z0 + bh * (k + 0.5)),
                      (bl - 0.014, bw - 0.012, bh - 0.010), "Brick", 0.007 if front or (top and j < 2) else 0)


@cargo
def board_stack(m, x, y, z, length, width, layers, across=3):
    for s in (-1, 1):
        m.box((x + s * length * 0.32, y, z + 0.035), (0.08, width, 0.07), "Deck", 0.006)
    t = 0.052
    for k in range(layers):
        for j in range(across):
            w = width / across
            dx = m.rng.uniform(-0.05, 0.05)
            m.box((x + dx, y - width / 2 + w * (j + 0.5), z + 0.07 + t * (k + 0.5) + 0.002 * k), (length, w - 0.012, t - 0.004), "Deck", 0.006,
                  rot=(0, 0, m.rng.uniform(-1.0, 1.0)))
    for s in (-1, 1):
        m.box((x + s * length * 0.3, y, z + 0.07 + layers * (t + 0.002) / 2 + 0.004), (0.035, width + 0.03, layers * (t + 0.002) + 0.016), "Rubber", 0)


@cargo
def tube_bundle(m, x, y, z, length, rows=(5, 4, 3), r=0.05, mat="Steel"):
    for k, n in enumerate(rows):
        for i in range(n):
            dx = m.rng.uniform(-0.05, 0.05)
            c = (x + dx, y + (i - (n - 1) / 2) * r * 2.04, z + r + k * r * 1.76)
            m.tube((c[0] - length / 2, c[1], c[2]), (c[0] + length / 2, c[1], c[2]), r, mat, 8)


@cargo
def drum(m, x, y, z, mat, r=0.2, h=0.56):
    m.lathe([(r, 0), (r, h * .32), (r + .014, h * .35), (r, h * .38), (r, h * .64), (r + .014, h * .67), (r, h * .7),
             (r, h - .010), (r - .014, h), (r - .024, h - .015)], mat, 13, Matrix.Translation((x, y, z)))


@cargo
def crate(m, x, y, z, s, mat="Deck"):
    m.box((x, y, z + s / 2), (s - 0.04, s - 0.04, s - 0.02), mat, 0)
    for zz in (0.05, s - 0.05):
        m.box((x, y - s / 2 + 0.01, z + zz), (s, 0.035, 0.085), mat, 0.006)
    for sx in (-1, 1):
        m.box((x + sx * (s / 2 - 0.045), y - s / 2 + 0.012, z + s / 2), (0.085, 0.03, s - 0.18), mat, 0.006)
    m.beam((x - s * .36, y - s / 2 + .014, z + .12), (x + s * .36, y - s / 2 + .014, z + s - .12), 0.03, 0.075, mat, 0.005, up=(-.7, 0, .7))


def lamp(m, x, y, z):
    """Caged bulkhead work lamp hanging from the deck bearers."""
    with m.loose("H", (x, y, z + 0.11)):
        m.lathe([(0.03, 0.02), (0.085, 0.03), (0.095, 0.07), (0.05, 0.11)], "DarkMetal", 10, Matrix.Translation((x, y, z)))
        m.lathe([(0, -0.10), (0.05, -0.085), (0.075, -0.03), (0.07, 0.035)], "Glow", 10, Matrix.Translation((x, y, z)))


def window(m, x, z, w, h, y, trim="DarkMetal", bars=(1, 1), sill=True, t=0.05):
    """Lit window mounted on a wall whose face is at `y`."""
    m.box((x, y - 0.008, z), (w, 0.03, h), "Glow", 0)
    d = 0.075
    for s in (-1, 1):
        m.box((x + s * (w / 2 + t / 2 - .005), y - d / 2 + .01, z), (t, d, h + 2 * t - .01), trim, 0.008)
        m.box((x, y - d / 2 + .013, z + s * (h / 2 + t / 2 - .005)), (w, d, t), trim, 0.008)
    for i in range(bars[0]):
        m.box((x + lerp(-w / 2, w / 2, (i + 1) / (bars[0] + 1)), y - .03, z), (0.028, 0.03, h + 0.02), trim, 0)
    for i in range(bars[1]):
        m.box((x, y - .028, z + lerp(-h / 2, h / 2, (i + 1) / (bars[1] + 1))), (w + 0.02, 0.03, 0.028), trim, 0)
    if sill:
        m.box((x, y - .055, z - h / 2 - t - .015), (w + .2, 0.13, 0.045), trim, 0.008)


def lattice(m, p0, p1, half, panels, mat, up=(0, 1, 0), chord=0.032, web=0.017, tri=False, sides=6):
    """Trussed mast or jib between two points; `half` is half its width. tri = triangular section, apex along up."""
    p0, p1 = Vector(p0), Vector(p1)
    d = (p1 - p0).normalized()
    u = Vector(up).normalized()
    s = d.cross(u).normalized()
    corners = [s * -half + u * -half, s * half + u * -half, u * half * 1.1] if tri else \
        [s * -half + u * -half, s * half + u * -half, s * half + u * half, s * -half + u * half]
    for c in corners:
        m.tube(p0 + c, p1 + c, chord, mat, 8)
    n = len(corners)
    for i in range(panels):
        a, b = p0.lerp(p1, i / panels), p0.lerp(p1, (i + 1) / panels)
        for k in range(n):
            c0, c1 = corners[k], corners[(k + 1) % n]
            if (i + k) % 2:
                c0, c1 = c1, c0
            m.tube(a + c0, b + c1, web * (0.92 if i % 2 else 0.82), mat, sides)
    for i in range(0, panels + 1):
        a = p0.lerp(p1, i / panels)
        for k in range(n):
            m.tube(a + corners[k], a + corners[(k + 1) % n], web * (1 + 0.15 * (k % 2)), mat, sides)


def cloth(m, fn, nu, nv, mats, lu, lv, half=0.011):
    """Closed thin sheet from fn(u, v) -> point, u left to right, v top to bottom; mats(i, j) names each cell's slot."""
    grid, verts, faces, uvs, slots = {}, [], [], [], []
    for side in (-1, 1):
        for i in range(nu + 1):
            for j in range(nv + 1):
                grid[side, i, j] = len(verts)
                verts.append(Vector(fn(i / nu, j / nv)) + Vector((0, side * half, 0)))
    du, dv, t = lu / nu, lv / nv, half * 2

    def quad(ids, uv, i, j):
        faces.append(ids)
        uvs.append(uv)
        slots.append(SLOTS.index(mats(min(i, nu - 1), min(j, nv - 1))))
    for i in range(nu):
        for j in range(nv):
            q = [(i, j), (i, j + 1), (i + 1, j + 1), (i + 1, j)]
            uv = [(a * du, -b * dv) for a, b in q]
            quad([grid[-1, a, b] for a, b in q], uv, i, j)
            quad([grid[1, a, b] for a, b in q][::-1], uv[::-1], i, j)
    for i in range(nu):
        uv = [(i * du, t), (i * du, 0), (i * du + du, 0), (i * du + du, t)]
        quad([grid[1, i, 0], grid[-1, i, 0], grid[-1, i + 1, 0], grid[1, i + 1, 0]], uv, i, 0)
        quad([grid[-1, i, nv], grid[1, i, nv], grid[1, i + 1, nv], grid[-1, i + 1, nv]], uv, i, nv)
    for j in range(nv):
        uv = [(j * dv, 0), (j * dv + dv, 0), (j * dv + dv, t), (j * dv, t)]
        quad([grid[1, 0, j], grid[1, 0, j + 1], grid[-1, 0, j + 1], grid[-1, 0, j]], uv, 0, j)
        quad([grid[-1, nu, j], grid[-1, nu, j + 1], grid[1, nu, j + 1], grid[1, nu, j]], uv, nu, j)
    start = len(m.f)
    m.add(verts, faces, uvs, mats(0, 0), ang=70)
    m.mat[start:] = slots


def drape(m, x0, x1, z0, z1, y, mat="Fabric", folds=5, nu=24, nv=5):
    """Debris sheeting laced to the rear ledgers: gathered folds, scalloped hem."""
    def fn(u, v):
        swell = 0.035 + 0.045 * v
        sag = 0.05 * abs(sin(pi * folds * u / 2)) * (1 - v)
        return (lerp(x0, x1, u), y + swell * sin(2 * pi * folds * u + 1.2 * v), lerp(z1 - sag, z0 + 0.05 * sin(pi * folds * u) ** 2, v))
    cloth(m, fn, nu, nv, lambda i, j: mat, x1 - x0, z1 - z0)
    for i in range(folds // 2 + 1):
        x = lerp(x0 + 0.04, x1 - 0.04, i / (folds // 2))
        m.tube((x, y - 0.07, z1 - 0.02), (x, y - 0.07, z1 + 0.09), 0.014, "Rubber", 6)


def mesh_panel(m, x0, x1, z0, z1, y, mat="Accent", pitch=0.16, wire="Steel"):
    """Welded mesh guard in a tube frame."""
    for z in (z0, z1):
        m.tube((x0, y, z), (x1, y, z), 0.026, mat, 8)
    for x in (x0, x1):
        m.tube((x, y, z0), (x, y, z1), 0.0275, mat, 8)
    nx, nz = max(2, round((x1 - x0) / pitch)), max(2, round((z1 - z0) / pitch))
    for i in range(1, nx):
        m.box((lerp(x0, x1, i / nx), y - 0.006, (z0 + z1) / 2), (0.014, 0.012, z1 - z0), wire, 0)
    for i in range(1, nz):
        m.box(((x0 + x1) / 2, y + 0.005, lerp(z0, z1, i / nz)), (x1 - x0, 0.012, 0.014), wire, 0)


def pipe(m, p0, p1, outer, wall, mat, n=14):
    """Hollow pipe, open at both ends."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    ln, r = d.length, outer - wall
    verts = [(q * cos(2 * pi * i / n), q * sin(2 * pi * i / n), z) for q, z in ((outer, 0), (outer, ln), (r, ln), (r, 0)) for i in range(n)]
    faces, uvs = [], []
    for j, (size, long) in enumerate(((outer, True), (outer, False), (r, True), (r, False))):
        for i in range(n):
            k, a = (i + 1) % n, 2 * pi / n
            faces.append([j * n + i, j * n + k, (j + 1) % 4 * n + k, (j + 1) % 4 * n + i])
            s0, s1, span = i * a * size, (i + 1) * a * size, ln if long else wall
            uvs.append([(0, s0), (0, s1), (span, s1), (span, s0)])
    m.add(verts, faces, uvs, mat, "feature", ROUND if n > 8 else ROUND, Matrix.Translation(p0) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4())


@cargo
def cone(m, x, y, z, s=1.0):
    m.box((x, y, z + 0.018 * s), (0.34 * s, 0.34 * s, 0.036 * s), "Orange", 0.008)
    X = Matrix.Translation((x, y, z))
    r = [(0.13, 0.03), (0.095, 0.17), (0.072, 0.27), (0.03, 0.46)]
    for (a, za), (b, zb), mat in ((r[0], r[1], "Orange"), (r[1], r[2], "White"), (r[2], r[3], "Orange")):
        m.lathe([(a * s, za * s), (b * s, zb * s)], mat, 12, X)


@cargo
def bag_stack(m, x, y, z, layers=4, mat="Fabric"):
    """Cement bags on a pallet, courses turned alternately."""
    for i in range(3):
        m.box((x, y + (i - 1) * 0.30, z + 0.035), (0.92, 0.09, 0.065), "Deck", 0)
    for i in range(4):
        m.box((x + lerp(-0.40, 0.40, i / 3), y, z + 0.082), (0.16, 0.74, 0.028), "Deck", 0)
    for k in range(layers):
        for i in range(2):
            for j in range(2):
                if k == layers - 1 and (i, j) == (1, 0):
                    continue
                c = (x + (i - 0.5) * 0.45 + m.rng.uniform(-.015, .015), y + (j - 0.5) * 0.37, z + 0.165 + k * 0.128)
                m.box(c, (0.46, 0.38, 0.137), mat, 0.045, rot=(0, 0, m.rng.uniform(-3, 3)))


@cargo
def barrier(m, x, y, z, length=1.3):
    """Works barrier: striped plank on two trestles."""
    n = 6
    p = length / n
    m.box((x, y, z + 0.62), (length, 0.04, 0.22), "White", 0.008)
    for i in range(n):
        a = x - length / 2 + p * i
        m.prism([(a + .01, z + .52), (a + p * .5, z + .52), (a + p * .98, z + .72), (a + p * .49, z + .72)], 0, 0.010, "Orange", facing_front(y - 0.019))
    for s in (-1, 1):
        for d in (-1, 1):
            m.beam((x + s * length * .38, y + d * .03, z + 0.72), (x + s * length * .38, y + d * .22, z + 0.01), 0.05, 0.035, "DarkMetal", 0, up=(1, 0, 0))
        m.ball((x + s * length * .38, y, z + 0.80), 0.06, "Glow", 8, 4)


def chevrons(m, x0, x1, z0, z1, y, stripe=0.16, vertical=False):
    """Dark hazard stripes laid on a yellow board whose face is at `y`."""
    span, side = (z1 - z0, x1 - x0) if vertical else (x1 - x0, z1 - z0)
    n = max(2, round(span / stripe / 2))
    p, lean = span / n, side * 0.55
    for i in range(n):
        a = (z0 if vertical else x0) + p * i + 0.01
        b, c = a + p * .45, min(lean, p * .5)
        if vertical:
            pts = [(x0 + .012, a), (x1 - .012, a + c), (x1 - .012, b + c), (x0 + .012, b)]
        else:
            pts = [(a, z0 + .012), (b, z0 + .012), (b + c, z1 - .012), (a + c, z1 - .012)]
        m.prism(pts, 0, 0.012, "DarkMetal", facing_front(y + 0.003))


# ------------------------------------------------------------------------------------------------ bays

def flat(m, w, h):
    frame(m, w, h, xs=[0])
    brick_stack(m, -1.36, 0.05, FLOOR, 5, 5, 7, 4)
    board_stack(m, 1.12, 0.30, FLOOR, 1.75, 0.72, 5)
    tube_bundle(m, 1.12, 0.30, FLOOR + 0.345, 1.6, (5, 4), 0.055)
    drum(m, 0.36, -0.46, FLOOR, "Orange", 0.17, 0.42)
    drum(m, 0.76, -0.50, FLOOR, "Purple", 0.17, 0.42)
    crate(m, 1.86, -0.44, FLOOR, 0.42)
    with m.loose("S", (-1.21, 0.72, h - 0.34)):
        drape(m, -2.12, -0.30, FLOOR + .02, h - 0.42, 0.72, "Purple", 5, 20, 3)
    crate(m, -0.42, -0.10, FLOOR, 0.40)
    with m.loose("C"):
        m.box((-0.42, -0.10, FLOOR + 0.50), (0.32, 0.26, 0.17), "Orange", 0.03)
        m.box((-0.42, -0.10, FLOOR + 0.60), (0.13, 0.05, 0.05), "DarkMetal", 0.01)
    for x in (-1.2, 1.2):
        lamp(m, x, -0.25, h - 0.37)


def pitched_slab(m, a, b, y0, y1, courses, tiles, mat="Accent"):
    """Tiled roof plane from the high edge `a` to the low edge `b` (X, Z pairs)."""
    a, b = Vector((a[0], 0, a[1])), Vector((b[0], 0, b[1]))
    d = (b - a).normalized()
    n = Vector((-d.z, 0, d.x)) if d.x > 0 else Vector((d.z, 0, -d.x))
    length = (b - a).length
    tw = (y1 - y0) / tiles
    for i in range(courses):
        p = a + d * (length * i / courses) + n * 0.012
        q = a + d * (length * (i + 1) / courses + 0.05) + n * 0.042
        for k in range(tiles):
            shift = Vector((0, y0 + tw * (k + 0.5), 0))
            m.beam(p + shift, q + shift + d * (0.02 if (i + k) % 2 else 0), tw - 0.008 - 0.01 * (i % 2), 0.05, mat, 0.01, up=n)
    return d, n


def flower_box(m, x, y, z, w=0.62):
    m.box((x, y, z), (w, 0.16, 0.12), "Deck", 0.01)
    for i in range(5):
        m.ball((x - w * .36 + i * w * .18, y - (i % 2) * 0.03, z + 0.08), 0.06, "Orange" if i % 2 else "Purple", 6, 4)


def house(m, w, h):
    # The rear carries the middle standard; the front stays open so the house is not cut in half.
    frame(m, w, h, mids=[(2.5, False, True)], xs=[0], xs_front=[])
    f = FLOOR
    cx, hw, eave, apex = -0.56, 1.22, 3.02, 4.42
    yf, yb, z0 = -0.56, 0.62, f + 0.26
    X = Matrix.Translation((cx, 0, 0))
    m.box((cx, 0.02, f + 0.13), (2 * hw + 0.14, 1.28, 0.26), "Brick", 0.02)
    m.prism([(cx - hw, z0 - .003), (cx + hw, z0 - .003), (cx + hw, eave), (cx, apex), (cx - hw, eave)], 0, yb - yf, "White", facing_front(yb))
    row, z = 0.19, z0 + 0.004
    while z < apex - 0.3:
        top = z + row
        half = hw if top <= eave else hw * (apex - top) / (apex - eave)
        m.box((cx, yf - 0.012, z + row / 2), (2 * half - 0.01, 0.034, row - 0.004), "White", 0, rot=(-4, 0, 0))
        z = top
    for s in (-1, 1):
        m.box((cx + s * (hw - 0.01), yf - 0.03, (z0 + eave) / 2 + 0.01), (0.11, 0.07, eave - z0), "Accent", 0.01)
    y0, y1 = -0.78, 0.80
    slope = (apex - eave) / hw
    for s in (-1, 1):
        lo = (cx + s * (hw + 0.27), eave - 0.27 * slope)
        d, n = pitched_slab(m, (cx, apex + 0.06), (lo[0], lo[1] + 0.06), y0, y1, 6, 2)
        yo = Vector((0, y0 - 0.02 - 0.004 * (s > 0), 0))
        m.beam(Vector((cx, 0, apex)) + yo, Vector((lo[0], 0, lo[1])) + yo, 0.05, 0.15, "White", 0.01, up=n)
    m.beam((cx, y0 - 0.07, apex + 0.10), (cx, y1 + 0.02, apex + 0.10), 0.22, 0.075, "Accent", 0.02)
    # Side extension with a lean-to roof and a bay of tall windows.
    wx0, wx1, wt = cx + hw - 0.02, 1.98, 1.86
    wc, ww = (wx0 + wx1) / 2, wx1 - wx0
    m.box((wc, 0.06, f + 0.133), (ww, 1.18, 0.262), "Brick", 0.02)
    m.prism([(wx0, z0 - .006), (wx1 - .04, z0 - .006), (wx1 - .04, wt), (wx0, wt + 0.52)], 0, 1.06, "White", facing_front(0.60))
    m.box((wx1 - 0.075, -0.475, (z0 + wt) / 2 - .008), (0.10, 0.07, wt - z0), "Accent", 0.01)
    d, n = pitched_slab(m, (wx0 + .02, wt + 0.60), (wx1 + 0.05, wt - 0.02), -0.64, 0.74, 3, 2)
    m.beam((wx0 + .02, -0.655, wt + 0.545), (wx1 + 0.05, -0.655, wt - 0.075), 0.05, 0.12, "White", 0.01, up=n)
    window(m, wc - 0.02, 1.32, 0.76, 0.74, -0.462, bars=(2, 1))
    flower_box(m, wc - 0.02, -0.60, 0.80, 0.86)
    # Chimney.
    m.box((cx + 0.70, 0.22, 4.02), (0.38, 0.38, 1.00), "Brick", 0.012)
    m.box((cx + 0.70, 0.22, 4.54), (0.48, 0.48, 0.08), "Concrete", 0.015)
    m.lathe([(0.10, 0), (0.12, 0.02), (0.09, 0.15), (0.105, 0.165), (0.07, 0.165)], "Brick", 10, Matrix.Translation((cx + 0.70, 0.22, 4.57)))
    face = yf - 0.028
    for s in (-1, 1):
        window(m, cx + s * 0.74, 1.58, 0.44, 0.62, face)
        window(m, cx + s * 0.50, 2.66, 0.42, 0.56, face)
        for k in (-1, 1):
            m.box((cx + s * 0.50 + k * 0.315, face - 0.02, 2.66), (0.12, 0.05, 0.64), "Purple", 0.008)
        flower_box(m, cx + s * 0.74, face - 0.10, 1.10, 0.56)
    m.box((cx, face - 0.012, 1.14), (0.66, 0.05, 1.12), "DarkMetal", 0.01)
    m.box((cx, face - 0.032, 1.10), (0.54, 0.05, 1.00), "Orange", 0.01)
    for zc, hh in ((0.87, 0.38), (1.28, 0.28)):
        for s in (-1, 1):
            m.box((cx + s * 0.125, face - 0.058, zc), (0.17, 0.022, hh), "Orange", 0.008)
    m.box((cx, face - 0.05, 1.51), (0.42, 0.03, 0.10), "Glow", 0)
    m.ball((cx + 0.21, face - 0.09, 1.07), 0.03, "Steel", 8, 4)
    m.box((cx, face - 0.12, f + 0.17), (0.80, 0.24, 0.14), "Concrete", 0.015)
    m.box((cx, face - 0.14, f + 0.053), (0.98, 0.34, 0.10), "Concrete", 0.015)
    m.beam((cx, face - 0.01, 1.98), (cx, face - 0.32, 1.88), 0.86, 0.05, "Accent", 0.01)
    m.ball((cx, face - 0.17, 1.83), 0.055, "Glow", 8, 4)
    X = facing_front(face) @ Matrix.Translation((cx, 3.55, 0))
    m.lathe([(0.23, 0.0), (0.23, 0.05), (0.215, 0.065), (0.17, 0.065)], "DarkMetal", 18, X)
    m.lathe([(0.17, 0.03), (0.17, 0.075)], "Glow", 18, X)
    m.box((cx, face - 0.08, 3.55), (0.34, 0.025, 0.028), "DarkMetal", 0)
    m.box((cx, face - 0.078, 3.55), (0.028, 0.025, 0.34), "DarkMetal", 0)


def stair_flight(m, x0, z0, x1, z1, y, width=0.66, steps=6, roof=99.0):
    """Sawtooth strings with thick timber treads, so the zig-zag reads straight from the front."""
    d = 1 if x1 > x0 else -1
    run, rise = abs(x1 - x0) / steps, (z1 - z0) / steps
    pts = [(0.0, 0.0)]
    for i in range(steps):
        pts += [(run * i, rise * (i + 1)), (run * (i + 1), rise * (i + 1))]
    pts = pts[1:]
    top = pts[-1]
    outline = [(0.0, 0.0), (0.12, -0.0)] + [(top[0], top[1] - 0.20)] + pts[::-1]
    if d < 0:
        outline = [(-x, z) for x, z in outline][::-1]
    for s in (-1, 1):
        yy = y + s * (width / 2 - 0.06)
        m.prism([(x0 + x, z0 + z) for x, z in outline], 0, 0.05, "White", facing_front(yy + 0.025))
    for i in range(steps - 1):
        xc = x0 + d * (run * (i + 0.5) - 0.03)
        zz = z0 + rise * (i + 1) + 0.024
        m.box((xc, y, zz), (run + 0.07, width, 0.05), "Deck", 0.008)
        m.box((xc - d * (run / 2 + 0.032), y, zz + 0.002), (0.034, width + 0.014, 0.062), "Hazard", 0)
    up, yy = Vector((0, 0, 0.86)), y - width / 2 + 0.01
    a, b = Vector((x0 + d * run * .5, yy, z0 + rise)), Vector((x1 - d * run * .35, yy, z1))
    if b.z + 0.92 > roof:                                 # stop the rail short of the deck above
        b = a.lerp(b, (roof - 0.92 - a.z) / (b.z - a.z))
    m.tube(a + up, b + up, 0.034, "Orange", 10)
    m.tube(a + up * .52, b + up * .52, 0.024, "Orange", 8)
    for t in (0.0, 1.0):
        p = a.lerp(b, t)
        m.tube(p - Vector((0, 0, .12)), p + up, 0.03, "Orange", 8)
        m.ball(p + up, 0.048, "Steel", 8, 4)


def stairs(m, w, h):
    flights = 4
    top = h - 0.56
    rise = (top - FLOOR) / flights
    lands = [FLOOR + rise * (i + 1) for i in range(flights - 1)]
    frame(m, w, h, mids=[(z - 0.115, True, True) for z in lands], knee=0)
    inner = w / 2 - 0.37
    for i in range(flights):
        z0, d = FLOOR + rise * i, 1 if i % 2 == 0 else -1
        x0, x1 = -d * (inner - 0.42), d * (inner - 0.42)
        y = -0.40 if i % 2 == 0 else 0.40
        last = i == flights - 1                            # the last flight runs up to the deck bearers
        stair_flight(m, x0, z0, x1, h - 0.31 if last else z0 + rise, y, steps=7 if last else 6, roof=ceiling(h) if last else 99)
    for i, z in enumerate(lands):
        s = 1 if i % 2 == 0 else -1
        xa, xb = s * (inner - 0.45), s * inner
        for x in (xa + s * .04, xb - s * .04):
            m.box((x, 0, z - 0.088), (0.06, 1.98, 0.07), "Steel", 0)
        for k in range(7):
            m.box(((xa + xb) / 2, -0.78 + 0.26 * k, z - 0.002 - k % 3 * .002), (0.45, 0.243, 0.05), "Deck", 0.007)
        m.box(((xa + xb) / 2, -0.935, z + 0.075), (0.45, 0.036, 0.16), "Hazard", 0.006)
        for x in (xa + s * .03, xb - s * .03):
            m.tube((x, -0.90, z), (x, -0.90, z + 0.92), 0.026, "Orange", 8)
        for zz in (0.50, 0.90):
            m.tube((xa, -0.90, z + zz), (xb, -0.90, z + zz), 0.0265, "Orange", 8)
        lamp(m, (xa + xb) / 2, -0.45, z - 0.24)
    crate(m, 0.72, 0.42, FLOOR, 0.44)


def arch(m, w, h):
    frame(m, w, h, mids=[(2.35, False, True)], xs=[-1.2, 1.2], xs_front=[])
    c = ceiling(h)
    rx, ry, z0 = w / 2 - 0.50, c - 0.12 - FLOOR - 0.12, FLOOR + 0.12
    n, gap = 28, 0.36

    def pt(a, y, k=0.0):
        return Vector((-cos(a) * (rx - k), y, z0 + sin(a) * (ry - k)))
    for y in (-0.70, 0.70):
        front = y < 0
        m.sweep([pt(pi * i / n, y) for i in range(n + 1)], 0.095, "Accent", 12 if front else 8)
        m.sweep([pt(pi * i / n, y, gap) for i in range(n + 1)], 0.06, "Accent", 8 if front else 6)
        webs = 19
        for i in range(webs if front else 0):
            a = pi * (i + 0.5) / webs
            m.tube(pt(a, y), pt(a, y, gap), 0.028, "Steel", 6)
            if i < webs - 1:
                m.tube(pt(a, y, gap), pt(pi * (i + 1.5) / webs, y), 0.021, "Steel", 6)
        for s in (-1, 1):
            m.box((s * (rx - 0.20), y, FLOOR + 0.03), (0.60, 0.36, 0.06), "Steel", 0.01)
            for k, r in ((0, 0.122), (gap, 0.085)):
                m.tube((s * (rx - k), y, FLOOR + 0.05), (s * (rx - k), y, FLOOR + 0.24), r, "Steel", 12, bevel=0.012)
        for i in (n * 0.25, n * 0.5, n * 0.75) if front else ():
            m.tube(pt(pi * (i - .4) / n, y), pt(pi * (i + .4) / n, y), 0.114, "Steel", 12, bevel=0.012)
        # Spandrel columns carry the deck on the back of the arch, like a small bridge.
        for x in (-2.86, -2.3, -1.7, 1.7, 2.3, 2.86):
            z = z0 + ry * math.sqrt(1 - (x / rx) ** 2)
            m.tube((x, y, z - 0.02), (x, y, h - 0.25), 0.042, "Frame", 10)
            m.tube((x, y, z + 0.06), (x, y, z + 0.17), 0.062, "Steel", 10)
        m.box((0, y, h - 0.30), (5.95, 0.10, 0.085), "Steel", 0.01)
    for i in range(1, 10):
        a = pi * i / 10
        m.tube(pt(a, -0.70), pt(a, 0.70), 0.045, "Frame", 8)
    for i in range(15):
        a = pi * (i + 0.5) / 15
        p = pt(a, -0.70, gap / 2) + Vector((0, -0.10, 0))
        m.tube(p + Vector((0, 0.09, 0)), p, 0.035, "DarkMetal", 8)
        m.ball(p + Vector((0, -0.045, 0)), 0.072, "Glow", 8, 4)
    # Road works going on underneath.
    barrier(m, -0.75, -0.30, FLOOR, 1.5)
    barrier(m, 1.05, -0.36, FLOOR, 1.3)
    for x, y in ((-1.88, -0.40), (0.18, -0.48)):
        cone(m, x, y, FLOOR, 1.15)
    crate(m, -0.35, 0.42, FLOOR, 0.62)
    bag_stack(m, 0.75, 0.38, FLOOR, 2)


def flag(m, w, h):
    frame(m, w, h, mids=[(1.72, False, True), (3.55, False, True)], knee=0.34)
    c = ceiling(h)
    mx, top = -0.66, c - 0.06
    m.box((mx + 0.06, 0, FLOOR + 0.10), (0.48, 0.60, 0.20), "Concrete", 0.03)
    m.box((mx, 0, FLOOR + 0.215), (0.30, 0.34, 0.035), "Steel", 0.006)
    for a in (-1, 1):
        for b in (-1, 1):
            m.tube((mx + a * .11, b * .125, FLOOR + .22), (mx + a * .11, b * .125, FLOOR + .27), .022, "DarkMetal", 6, ang=FLAT)
    ln = top - FLOOR - 0.36
    m.lathe([(0.10, 0), (0.10, 0.05), (0.08, 0.09), (0.074, 0.30), (0.064, 0.33), (0.056, 1.9), (0.046, ln - 0.06), (0.03, ln)], "White", 14,
            Matrix.Translation((mx, 0, FLOOR + 0.23)))
    m.ball((mx, 0, top - 0.08), 0.092, "Hazard", 12, 7)
    m.lathe([(0.07, 0), (0.07, 0.05)], "Steel", 12, Matrix.Translation((mx, 0, top - 0.21)))
    # A tall swallow-tailed banner flown from a yard at the masthead.
    x0, x1, zt, tall = mx + 0.10, w / 2 - 0.40, top - 0.36, 3.25
    yard = zt + 0.045
    m.tube((mx - 0.10, -0.05, yard), (x1 + 0.03, -0.05, yard), 0.03, "Steel", 10)
    m.ball((x1, -0.05, yard), 0.046, "Hazard", 8, 5)
    m.tube((mx, -0.02, yard + 0.17), (x1 - 0.12, -0.05, yard + 0.02), 0.010, "Rubber", 6)
    nu, nv = 18, 26

    def banner(u, v):
        free = 0.25 + 0.75 * v
        ph = 2 * pi * (1.65 * v - 0.5 * u)
        y = 0.20 * free * v ** 0.45 * sin(ph) + 0.045 * free * sin(2 * pi * 1.7 * u + 3 * v)
        x = lerp(x0, x1, u) - 0.09 * v * u + 0.05 * v * sin(ph + 1.0) * u
        tail = tall * (1 - 0.17 * (1 - abs(2 * u - 1)))
        return (x, y - 0.05, zt - tail * v * (1 - 0.02 * abs(sin(ph))))
    with m.loose("S", ((x0 + x1) / 2, -0.05, zt)):
        cloth(m, banner, nu, nv, lambda i, j: "Purple" if nu // 3 <= i < nu - nu // 3 else "Orange", x1 - x0 + 0.1, tall * 0.98)
    for i in range(5):
        x = lerp(x0 + 0.05, x1 - 0.05, i / 4)
        m.tube((x - .018, -0.05, yard), (x + .018, -0.05, yard), 0.042, "DarkMetal", 8)
    m.tube((mx + 0.005, -0.085, FLOOR + 0.9), (mx + 0.005, -0.085, top - 0.2), 0.011, "Rubber", 6)
    m.box((mx, -0.104, FLOOR + 0.92), (0.05, 0.05, 0.20), "DarkMetal", 0.01)
    crate(m, 0.42, 0.30, FLOOR, 0.52)
    with m.loose("C"):
        for i, (dx, dz, ry) in enumerate(((0, 0, 4), (0.36, 0, -5), (0.18, 0.13, 2))):
            m.box((0.16 + dx, -0.42, FLOOR + 0.075 + dz), (0.38, 0.26, 0.14), "Fabric", 0.05, rot=(0, ry, 4 - 6 * i))


def corrugated(x0, x1, ribs, depth):
    """Outline (x, y) of a profiled steel sheet, flat behind."""
    p = (x1 - x0) / ribs
    pts = [(x0, 0)]
    for i in range(ribs):
        a = x0 + p * i
        pts += [(a + p * .12, depth), (a + p * .5, depth), (a + p * .62, 0.012), (a + p, 0.012)]
    pts[-1] = (x1, 0)
    return pts[::-1]


def sheet_front(m, x0, x1, z0, z1, y, ribs, mat, depth=0.055):
    """Upright profiled sheet facing the viewer, its flat back on the plane Y = y."""
    m.prism(corrugated(x0, x1, ribs, depth), 0.0, z1 - z0, mat, Matrix(((1, 0, 0, 0), (0, -1, 0, y), (0, 0, -1, z1), (0, 0, 0, 1))))


def sheet_side(m, s, x, y0, y1, z0, z1, ribs, mat, depth=0.05):
    m.prism(corrugated(y0, y1, ribs, depth), 0, z1 - z0, mat, Matrix(((0, s, 0, s * x), (1, 0, 0, 0), (0, 0, -s, z1 if s > 0 else z0), (0, 0, 0, 1))))


def door(m, x, z0, face, w=0.80, h=1.88, light=True):
    """Steel site door with a vision panel, kick plate and pull handle."""
    zc = z0 + h / 2
    m.box((x, face - 0.02, zc), (w + 0.14, 0.06, h + 0.10), "DarkMetal", 0.012)
    m.box((x, face - 0.045, zc - .01), (w, 0.06, h - .02), "Orange", 0.012)
    if light:
        window(m, x, z0 + h * 0.76, w * .44, 0.42, face - 0.072, bars=(0, 1), sill=False, t=0.035)
    m.box((x, face - 0.08, z0 + 0.36), (w * .74, 0.02, 0.42), "Orange", 0.012)
    hx = x - w * .37
    m.tube((hx, face - 0.13, z0 + .86), (hx, face - 0.13, z0 + 1.08), 0.018, "Steel", 8)
    for z in (.88, 1.06):
        m.tube((hx, face - 0.06, z0 + z), (hx, face - 0.13, z0 + z), 0.016, "Steel", 6)


def aircon(m, x, y, z):
    m.box((x, y - 0.13, z), (0.68, 0.26, 0.50), "White", 0.025)
    X = facing_front(y - 0.255) @ Matrix.Translation((x - .10, z, 0))
    m.lathe([(0.20, 0), (0.20, 0.018), (0.17, 0.024)], "DarkMetal", 16, X)
    m.lathe([(0.05, 0.02), (0.05, 0.036)], "Steel", 10, X)
    for i in range(4):
        m.box((x - .10, y - 0.282 - .0045 * i, z), (0.36, 0.008, 0.014), "Steel", 0, rot=(0, 45 * i, 0))


def cabin(m, w, h):
    frame(m, w, h, xs=[0], joints=(-0.9, 0.95, 0.1), low_boards=6)
    hw, yf, yb = 2.72, -0.62, 0.68
    z0, z1 = FLOOR + 0.22, 2.74
    for x in (-2.2, -0.8, 0.8, 2.2):
        m.box((x, -0.42, FLOOR + 0.065), (0.42, 0.26, 0.13), "Concrete", 0.015)
    m.box((0, 0.02, FLOOR + 0.175), (2 * hw - .02, yb - yf - .02, 0.12), "DarkMetal", 0.015)
    m.box((0, 0.02, (z0 + z1) / 2), (2 * hw - 0.16, yb - yf - 0.14, z1 - z0 - 0.02), "Accent", 0)
    sheet_front(m, -hw + .08, hw - .08, z0 + .05, z1 - .05, yf + .06, 26, "Accent")
    for s in (-1, 1):
        sheet_side(m, s, hw - .065, yf + .08, yb - .08, z0 + .05, z1 - .05, 6, "Accent")
        for y in (yf + .035, yb - .035):
            m.box((s * (hw - .035), y, (z0 + z1) / 2), (0.11, 0.11, z1 - z0), "White", 0.012)
            for z in (z0 + .05, z1 - .05):
                m.box((s * (hw - .04), y, z), (0.14, 0.135, 0.108), "DarkMetal", 0.01)
    for z in (z0 + .035, z1 - .035):
        m.box((0, yf + .035, z), (2 * hw - .14, 0.10, 0.10), "White", 0.012)
    m.box((0, 0.0, z1 + 0.05), (2 * hw + 0.10, 1.60, 0.10), "White", 0.02)
    for i in range(13):
        m.box((lerp(-hw + .1, hw - .1, i / 12), 0.02, z1 + 0.115), (0.08, 1.44, 0.04), "White", 0.01)
    # Roof plant: whirling vent, mast light.
    m.lathe([(0.10, 0), (0.10, 0.08), (0.16, 0.10), (0.19, 0.19), (0.13, 0.27), (0, 0.30)], "Steel", 14, Matrix.Translation((-1.9, -0.25, z1 + 0.10)))
    m.box((2.15, -0.25, z1 + 0.20), (0.62, 0.55, 0.20), "Steel", 0.02)
    for i in range(4):
        m.box((2.15, -0.53, z1 + 0.14 + i * .04), (0.50, 0.02, 0.016), "DarkMetal", 0)
    face = yf + 0.005
    for x, ww, bars in ((-1.62, 1.42, 2), (2.02, 0.82, 1)):
        m.box((x, face - .015, 1.84), (ww + .24, 0.05, 0.94), "White", 0.01)
        window(m, x, 1.84, ww, 0.70, face - 0.035, bars=(bars, 0))
        for i in range(4):
            m.box((x, face - 0.049, 2.165 - i * 0.056), (ww - .03, 0.012, 0.042), "White", 0, rot=(18, 0, 0))
    door(m, 0.80, 0.60, face, 0.80, 1.86)
    m.box((0.80, face - 0.18, FLOOR + 0.165), (0.92, 0.32, 0.05), "Steel", 0.008)
    for s in (-1, 1):
        m.box((0.80 + s * .42, face - 0.18, FLOOR + 0.07), (0.05, 0.28, 0.14), "Steel", 0.006)
    m.beam((0.80, face, 2.64), (0.80, face - 0.30, 2.57), 1.05, 0.045, "Purple", 0.01)
    m.box((0.80, face - 0.16, 2.545), (0.26, 0.14, 0.05), "Glow", 0.01)
    m.box((-0.52, face - 0.05, 1.98), (0.44, 0.03, 0.58), "Purple", 0.008)
    for i in range(3):
        m.box((-0.52, face - 0.072, 2.12 - i * .13), (0.30, 0.012, 0.045), "White", 0)
    aircon(m, -2.05, face - 0.01, 0.98)
    m.sweep(curve([(-1.75, face - .12, 1.08), (-1.55, face - .12, 1.08), (-1.44, face - .08, 0.96), (-1.42, face - .07, FLOOR + .16)]), 0.024, "Rubber", 8)
    drum(m, 2.35, -0.62, FLOOR + .003, "Orange", 0.17, 0.42)
    m.lathe([(0.12, 0), (0.17, 0.26), (0.15, 0.26), (0.14, 0.20)], "Brick", 12, Matrix.Translation((1.62, -0.72, FLOOR)))
    for i in range(6):
        a = 2 * pi * i / 6
        m.ball((1.62 + .08 * cos(a), -0.72 + .08 * sin(a), FLOOR + .30 + .05 * (i % 2)), 0.085, "Purple" if i % 2 else "Orange", 6, 4)


@cargo
def loo(m, x, y, z):
    """Portable toilet: every site has one."""
    w, d, h = 1.06, 1.02, 1.98
    m.box((x, y, z + 0.05), (w + .06, d + .06, 0.10), "DarkMetal", 0.015)
    m.box((x, y, z + 0.08 + h / 2), (w - .04, d - .04, h), "Purple", 0.02)
    for sx in (-1, 1):
        m.box((x + sx * (w / 2 - .04), y - d / 2 + .03, z + .08 + h / 2), (0.10, 0.10, h + .01), "Purple", 0.02)
    m.box((x, y, z + h + .13), (w + .08, d + .08, 0.12), "White", 0.035)
    m.box((x, y, z + h + .22), (w - .22, d - .22, 0.10), "White", 0.04)
    m.tube((x + .32, y + .3, z + h + .1), (x + .32, y + .3, z + h + .46), 0.045, "DarkMetal", 10)
    f = y - d / 2
    m.box((x, f - .005, z + 0.10 + .90), (0.76, 0.05, 1.78), "Orange", 0.02)
    for k in range(5):
        m.box((x, f - .034, z + 1.70 - .045 * k), (0.44, 0.012, 0.018), "DarkMetal", 0)
    m.box((x - .27, f - .04, z + 0.98), (0.07, 0.03, 0.14), "Steel", 0.01)
    m.box((x + .10, f - .034, z + 1.30), (0.20, 0.012, 0.20), "White", 0)
    # crescent of light over the door, for luck
    m.box((x, f - .02, z + 1.955), (0.30, 0.05, 0.07), "Glow", 0.01)


def double(m, w, h):
    mid = 3.0
    hatch = (-0.02, 0.76, -0.50, 0.0)
    frame(m, w, h, mids=[(1.62, False, True), (mid - 0.11, True, True), (4.35, False, True)], knee=0)
    planks(m, -w / 2 + 0.03, w / 2 - 0.03, -0.75, 0.75, mid, 6, hole=hatch)
    m.box((0, -0.80, mid + 0.055), (w - 0.62, 0.04, 0.15), "Hazard", 0.008, kind="h")
    for z in (0.50, 0.95):
        m.tube((-w / 2 + INSET + .09, -0.93, mid + z), (w / 2 - INSET - .09, -0.93, mid + z), 0.028, "Orange", 10, kind="h")
    # Hatch: steel lining, ladder through the opening, lid propped open behind it.
    xa, xb, ya, yb = hatch
    for x in (xa + .012, xb - .012):
        m.box((x, (ya + yb) / 2, mid - 0.030), (0.03, yb - ya + .02, 0.10), "Steel", 0)
    for y in (ya + .003, yb - .003):
        m.box(((xa + xb) / 2, y, mid - 0.032), (xb - xa, 0.03, 0.10), "Steel", 0)
    m.box(((xa + xb) / 2, yb + 0.12, mid + 0.27), (xb - xa - .04, 0.045, 0.50), "Deck", 0.008, rot=(-16, 0, 0))
    m.box(((xa + xb) / 2, yb + 0.092, mid + 0.42), (0.20, 0.03, 0.05), "Steel", 0.006, rot=(-16, 0, 0))
    ladder(m, (0.37, -0.66, FLOOR + .03), (0.37, -0.14, mid + 0.95), 0.44, (1, 0, 0), "Orange")
    # Lower lift.
    brick_stack(m, 1.24, 0.10, FLOOR, 4, 4, 7, 4)
    board_stack(m, -0.98, 0.40, FLOOR, 1.45, 0.60, 7, 2)
    drum(m, -1.52, -0.40, FLOOR, "Purple", 0.20, 0.58)
    drum(m, -1.06, -0.46, FLOOR, "Orange", 0.20, 0.58)
    lamp(m, -0.62, -0.35, mid - 0.30)
    # Upper lift: the portable loo and some crates.
    loo(m, -1.18, 0.12, mid)
    crate(m, 1.34, 0.22, mid, 0.62)
    crate(m, 1.40, 0.20, mid + .62, 0.42)


def crane(m, w, h):
    frame(m, w, h, mids=[(2.45, False, True), (4.65, False, True)], knee=0.45)
    mx, half, z0, z1 = -0.42, 0.25, FLOOR + 0.24, 5.02
    m.box((mx, 0, FLOOR + 0.12), (1.0, 1.05, 0.24), "Concrete", 0.03)
    for a in (-1, 1):
        for b in (-1, 1):
            m.box((mx + a * half, b * half, z0 + 0.03), (0.17, 0.17, 0.06), "Steel", 0.01)
    lattice(m, (mx, 0, z0 + .02), (mx, 0, z1), half, 8, "Hazard", (0, 1, 0), 0.042, 0.022, sides=4)
    ladder(m, (mx, 0.12, z0), (mx, 0.12, z1), 0.24, (1, 0, 0), "Steel", 0.48)
    m.lathe([(0.35, 0), (0.39, 0.03), (0.39, 0.09), (0.30, 0.11), (0.30, 0.17), (0.37, 0.19), (0.37, 0.25)], "DarkMetal", 16, Matrix.Translation((mx, 0, z1 - 0.02)))
    jz = z1 + 0.42
    m.box((mx, 0, jz - 0.10), (0.60, 0.60, 0.14), "Hazard", 0.02)
    cx, cy, cz = mx + 0.36, -0.56, z1 + 0.02
    m.prism([(-0.27, -0.33), (0.20, -0.33), (0.30, 0.02), (0.30, 0.33), (-0.27, 0.33)], 0, 0.50, "Hazard",
            facing_front(cy + 0.25) @ Matrix.Translation((cx, cz, 0)), b=(0.02, 0.02))
    m.prism([(-0.20, -0.12), (0.17, -0.12), (0.235, 0.05), (0.235, 0.27), (-0.20, 0.27)], 0, 0.02, "Glass", facing_front(cy - 0.245) @ Matrix.Translation((cx, cz, 0)))
    m.box((cx + 0.294, cy, cz + 0.17), (0.02, 0.38, 0.24), "Glass", 0)
    m.box((cx, cy, cz + 0.355), (0.64, 0.56, 0.05), "DarkMetal", 0.012)
    m.box((cx - 0.06, cy - 0.262, cz - 0.22), (0.34, 0.012, 0.08), "Purple", 0)
    m.box((cx - 0.1, cy + .32, cz - 0.05), (0.3, 0.2, 0.3), "DarkMetal", 0.01)
    apex = Vector((mx, 0, ceiling(h) - 0.12))
    for a in (-1, 1):
        for b in (-1, 1):
            m.tube((mx + a * 0.2, b * 0.2, jz - .04), apex + Vector((a * .03, b * .04, 0)), 0.032, "Hazard", 8)
    for z, k in ((jz + .36, .135), (jz + .68, .075)):
        m.tube((mx - k, -k, z), (mx + k, -k, z), 0.018, "Hazard", 6)
    m.tube(apex + Vector((0, -.09, 0)), apex + Vector((0, .09, 0)), 0.065, "DarkMetal", 12)
    tip, back = w / 2 - 0.39, -(w / 2 - 0.39)
    lattice(m, (mx + 0.24, 0, jz + 0.10), (tip - 0.03, 0, jz + 0.10), 0.14, 6, "Hazard", (0, 0, 1), 0.03, 0.017, tri=True, sides=5)
    lattice(m, (mx - 0.24, 0, jz + 0.03), (back + 0.04, 0, jz + 0.03), 0.14, 3, "Hazard", (0, 0, 1), 0.03, 0.017, sides=5)
    for y in (-0.10, 0.10):
        m.tube(apex + Vector((0, y * .6, 0)), (tip - 0.25, y * .2, jz + 0.26), 0.014, "DarkMetal", 6)
        m.tube(apex + Vector((0, y * .6, 0)), (back + 0.18, y, jz + 0.17), 0.014, "DarkMetal", 6)
    for i in range(3):
        m.box((back + 0.12 + i * 0.165, 0, jz - 0.26), (0.15, 0.56, 0.60), "Concrete", 0.02)
    m.box((back + 0.285, -0.285, jz - 0.22), (0.40, 0.02, 0.07), "Hazard", 0)
    tx = 0.88
    m.box((tx, 0, jz - 0.075), (0.26, 0.36, 0.07), "DarkMetal", 0.012)
    with m.loose("H", (tx, 0, jz - 0.10)):
        hz = 3.55                                             # hook height; everything below hangs from it
        for s in (-1, 1):
            for y in (-0.12, 0.12):
                m.tube((tx + s * .09, y - .03, jz - .045), (tx + s * .09, y + .03, jz - .045), 0.04, "Steel", 10)
            m.tube((tx + s * 0.05, 0, jz - 0.1), (tx + s * 0.05, 0, hz + .06), 0.012, "Rubber", 6)
        m.box((tx, 0, hz), (0.21, 0.13, 0.22), "Hazard", 0.03)
        m.tube((tx, -0.08, hz), (tx, 0.08, hz), 0.055, "DarkMetal", 12)
        m.sweep([(tx + 0.08 * sin(a), 0, hz - .22 - 0.08 * cos(a)) for a in [radians(x) for x in range(-110, 181, 36)]] + [(tx, 0, hz - .09)], 0.023, "Steel", 8)
        lz = 2.30
        for s in (-1, 1):
            for y in (-0.31, 0.31):
                m.tube((tx, 0, hz - .28), (tx + s * 0.36, y, lz + 0.36), 0.013, "Rubber", 6)
            m.box((tx + s * 0.36, 0, lz + 0.18), (0.045, 0.66, 0.385), "Rubber", 0.006)
            m.box((tx + s * 0.29, 0, lz - 0.045), (0.09, 0.64, 0.07), "Deck", 0.006)
        for k in range(3):
            for j in range(3):
                m.box((tx + m.rng.uniform(-.02, .02), (j - 1) * 0.205, lz + 0.058 + k * 0.117), (1.04, 0.195, 0.11), "Deck", 0.01)
    crate(m, 0.66, 0.36, FLOOR, 0.56)
    drum(m, 1.14, -0.10, FLOOR, "Purple", 0.20, 0.58)
    cone(m, 0.62, -0.46, FLOOR, 1.0)


SIGN_FACE = (0.0, -0.97, 2.18, 6.6, 2.1)                   # centre X, front Y, centre Z, width, height


def sign(m, w, h):
    # Intermediate standards at the rear only: nothing may stand in front of the face.
    frame(m, w, h, xs=[-1.25, 1.25], xs_front=[], knee=0, joints=(-1.2, 1.2, 0.02), low_joints=(0.9, -0.9))
    _, yf, cz, fw, fh = SIGN_FACE
    m.box((0, yf + 0.045, cz), (fw, 0.09, fh), "DarkMetal", 0)
    for s in (-1, 1):
        z = cz + s * (fh / 2 + 0.085)
        m.box((0, yf + 0.03, z), (fw + 0.16, 0.17, 0.17), "Hazard", 0.02)
        m.box((0, yf - 0.062, z), (fw - 0.10, 0.045, 0.085), "Glow", 0.015)
        # Arrow-shaped side panels ringed with bulbs give the billboard its outline.
        x = s * (fw / 2 + 0.05)
        m.box((x, yf + 0.03, cz), (0.10, 0.16, fh), "Hazard", 0.01)
        for i in range(9):
            zz = cz + lerp(-fh / 2 + .12, fh / 2 - .12, i / 8)
            m.ball((x, yf - 0.062, zz), 0.036, "Glow", 8, 4)
    for x in (-2.7, -0.9, 0.9, 2.7):
        m.box((x, -0.78, (FLOOR + 3.24) / 2 + .01), (0.12, 0.13, 3.24 - FLOOR), "Steel", 0.012)
        m.box((x, -0.76, FLOOR + 0.02), (0.30, 0.34, 0.04), "Steel", 0.008)
        m.tube((x, -0.70, 2.7), (x, 0.62, FLOOR + 0.06), 0.045, "Steel", 10)
        m.box((x, 0.62, FLOOR + 0.035), (0.24, 0.24, 0.07), "Steel", 0.008)
    for z in (0.66, 0.98):
        m.box((0, -0.80, z), (fw - 0.3, 0.06, 0.08), "Steel", 0.01)
    for a, b in ((-2.7, -0.9), (-0.9, 0.9), (0.9, 2.7)):
        for i in range(3):
            p, q = lerp(a, b, i / 3), lerp(a, b, (i + 1) / 3)
            m.tube((p, -0.85, 0.66 if i % 2 else 0.98), (q, -0.85, 0.98 if i % 2 else 0.66), 0.022, "Steel", 8)
    # Kit behind the legs.
    with m.loose("C"):
        m.box((1.72, -0.10, FLOOR + 0.30), (0.74, 0.46, 0.48), "Orange", 0.03)
        m.box((1.72, -0.335, FLOOR + 0.34), (0.50, 0.03, 0.22), "DarkMetal", 0.006)
        m.box((1.72, -0.10, FLOOR + 0.04), (0.82, 0.52, 0.075), "DarkMetal", 0.01)
    m.sweep(curve([(1.35, -0.30, FLOOR + .25), (1.12, -0.42, FLOOR + .10), (0.7, -0.48, FLOOR + .035), (0.1, -0.40, FLOOR + .035), (-0.5, -0.5, FLOOR + .05),
                   (-0.82, -0.62, FLOOR + .30), (-0.82, -0.66, 1.4)]), 0.022, "Rubber", 8)
    drum(m, -1.55, -0.20, FLOOR, "Purple", 0.19, 0.50)
    drum(m, -2.02, -0.10, FLOOR, "Orange", 0.19, 0.50)
    crate(m, 0.1, 0.20, FLOOR, 0.50)
    for x in (-3.15, 3.15):
        cone(m, x, -0.30, FLOOR, 1.0)


def tank(m, w, h):
    frame(m, w, h, mids=[(2.45, False, True)], knee=0.34)
    cx, cy, r, z0, z1 = 0.0, -0.05, 0.78, 1.20, 3.42
    for a in (-1, 1):
        for b in (-1, 1):
            m.box((a * 0.54, cy + b * 0.46, (FLOOR + 1.0) / 2 + .01), (0.14, 0.14, 1.0 - FLOOR), "DarkMetal", 0.015)
            m.box((a * 0.54, cy + b * 0.46, FLOOR + 0.025), (0.26, 0.26, 0.05), "Steel", 0.008)
        m.box((0, cy + a * 0.46, 1.05), (1.50, 0.15, 0.13), "DarkMetal", 0.015)
        m.tube((-0.52, cy + a * 0.545, FLOOR + .10), (0.52, cy + a * 0.545, 0.96), 0.025, "Steel", 8)
        m.tube((0.52, cy + a * 0.545, FLOOR + .10), (-0.52, cy + a * 0.545, 0.96), 0.024, "Steel", 8)
    for i in range(5):
        m.box((lerp(-0.60, 0.60, i / 4), cy, 1.14), (0.12, 1.44, 0.085), "Deck", 0.01)
    staves, pts = 24, []
    for i in range(staves):
        for f, rr in ((0.0, r - 0.022), (0.10, r), (0.90, r)):
            a = 2 * pi / staves * (i + f)
            pts.append((rr * cos(a), rr * sin(a)))
    hoop = Matrix.Translation((cx, cy, 0))
    m.prism(pts, z0 - 0.03, z1, "Accent", hoop, ang=16)
    for i, z in enumerate((1.33, 1.62, 1.98, 2.42, 2.86, 3.26)):
        m.lathe([(r - .03, z - .035), (r + 0.016, z - 0.030), (r + 0.016, z + 0.030), (r - .03, z + .035)], "Steel", 24, hoop, ang=30)
        a = radians(-90 + (26 if i % 2 else -22))
        m.box((cos(a) * (r + .03), cy + sin(a) * (r + .03), z), (0.12, 0.06, 0.095), "DarkMetal", 0.012, rot=(0, 0, math.degrees(a) + 90))
    m.lathe([(r - .06, z1 - .03), (r + 0.09, z1 - 0.03), (r + 0.10, z1 + 0.02), (0.14, 4.08), (0.0, 4.10)], "Frame", 24, hoop, ang=20)
    for i in range(12):
        a = 2 * pi * (i + 0.5) / 12
        d = Vector((cos(a), sin(a), 0))
        m.beam(Vector((0, cy, z1 + .035)) + d * (r + 0.075), Vector((0, cy, 4.085)) + d * 0.13, 0.03, 0.04, "Frame", 0.006)
    m.lathe([(0.17, 0), (0.17, 0.05), (0.12, 0.09), (0.045, 0.12), (0.045, 0.16), (0.065, 0.19), (0.045, 0.24), (0, 0.26)], "Steel", 14, Matrix.Translation((0, cy, 4.06)))
    px, py = 1.12, -0.45
    m.sweep([(0.62, -0.52, 3.10), (0.82, -0.53, 3.10), (0.97, -0.51, 3.08), (1.08, -0.47, 3.00), (px, py, 2.88), (px, py, 2.0), (px, py, 1.1), (px, py, 0.70),
             (px - .04, py + .02, 0.56), (px - .16, py + .06, 0.49), (0.62, py + .20, 0.48)], 0.06, "Steel", 12)
    for z in (2.70, 1.85, 0.92):
        m.tube((px, py, z - .03), (px, py, z + .03), 0.092, "Steel", 12, bevel=0.01)
    m.box((px, py, 1.38), (0.19, 0.19, 0.22), "DarkMetal", 0.03)
    m.tube((px, py - .08, 1.38), (px, py - .27, 1.38), 0.02, "Steel", 8)
    m.sweep([(px + .125 * cos(2 * pi * i / 14), py - .26, 1.38 + .125 * sin(2 * pi * i / 14)) for i in range(15)], 0.02, "Orange", 8)
    for i, a in enumerate((0, 60, 120)):
        m.box((px, py - .26, 1.38), (0.24, 0.018 + .005 * i, 0.022), "Orange", 0, rot=(0, a, 0))
    m.box((0.02, cy - r - .045, 2.36), (0.17, 0.05, 1.42), "White", 0.012)
    m.box((0.02, cy - r - .075, 2.15), (0.055, 0.02, 0.90), "Glow", 0)
    for i in range(8):
        m.box((0.075 - .03 * (i % 2), cy - r - .073, 1.75 + i * 0.17), (0.05 + .04 * (i % 2), 0.012, 0.016), "DarkMetal", 0)
    ladder(m, (-1.10, -0.42, FLOOR), (-1.10, -0.42, 3.56), 0.38, (0.80, -0.60, 0), "Steel", 0.32)
    for z in (1.5, 3.1):
        for s in (-1, 1):
            e = Vector((-1.10, -0.42, z)) + Vector((.8, -.6, 0)) * (.19 * s)
            m.tube(e, Vector((0, cy, z)) + (e - Vector((0, cy, z))).normalized() * (r - .02), 0.018, "Steel", 6)
    m.sweep([(-0.45, 0.0, FLOOR + .05)] + [(-0.05 + .22 * cos(a), -0.42 + .15 * sin(a), FLOOR + .04 + .012 * a) for a in [pi + 2 * pi * k / 12 for k in range(25)]], 0.034, "Rubber", 6)


def rocket(m, w, h):
    frame(m, w, h, mids=[(2.55, False, True), (4.75, False, True)], knee=0)
    cx, cy, k = -0.30, -0.02, 0.83
    T = Matrix.Translation((cx, cy, 0))

    def Z(z):
        return 1.32 + (z - 1.30) * 1.265                     # a slimmer, longer hull than a stock ogive
    body = [(r * k, Z(z)) for r, z in ((0.46, 1.30), (0.53, 1.42), (0.62, 1.75), (0.695, 2.15), (0.73, 2.60), (0.725, 3.05), (0.69, 3.50), (0.64, 3.88))]
    nose = [(r * k, Z(z)) for r, z in ((0.612, 4.08), (0.56, 4.33), (0.47, 4.65), (0.35, 4.94), (0.20, 5.18), (0.07, 5.32), (0.0, 5.35))]
    prof = body + nose

    def radius(z):
        for (r0, a), (r1, b) in zip(prof, prof[1:]):
            if a <= z <= b:
                return lerp(r0, r1, (z - a) / (b - a))
        return 0.35

    def on_skin(u, z, out):
        r = radius(z)
        a = -pi / 2 + u / r
        return Vector((cx + cos(a) * (r + out), cy + sin(a) * (r + out), z))

    def decal(outline, mat, out=0.018):
        """Raised badge that follows the hull: a triangle fan of skin points, given thickness."""
        n = len(outline)
        cu, cz = sum(p[0] for p in outline) / n, sum(p[1] for p in outline) / n
        verts = [on_skin(cu, cz, out), on_skin(cu, cz, -.03)] + [on_skin(u, z, out) for u, z in outline] + [on_skin(u, z, -.03) for u, z in outline]
        uv = [(cu, cz)] * 2 + list(outline) * 2
        faces, uvs = [], []
        for i in range(n):
            j = (i + 1) % n
            for f in ([0, 2 + i, 2 + j], [1, 2 + n + j, 2 + n + i]):
                faces.append(f)
                uvs.append([uv[q] for q in f])
            faces.append([2 + i, 2 + n + i, 2 + n + j, 2 + j])
            d = math.dist(outline[i], outline[j])
            uvs.append([(0, 0), (0, out + .03), (d, out + .03), (d, 0)])
        m.add(verts, faces, uvs, mat, ang=30)

    def band(z, tall, out, mat):
        m.lathe([(radius(z) - .02, z), (radius(z) + out, z + .01), (radius(z + tall) + out, z + tall - .01), (radius(z + tall) - .02, z + tall)], mat, 24, T, ang=35)
    m.lathe(body, "White", 24, T, ang=35)
    a, b = body[-1], nose[0]
    m.lathe([(a[0] - .01, a[1] - .02), (a[0] + .02, a[1] - .005), (b[0] + .022, b[1] + .01), (b[0] - .01, b[1] + .03)], "Purple", 24, T, ang=35)
    m.lathe(nose, "Orange", 24, T, ang=35)
    tip = nose[-1][1]
    m.lathe([(0.03, tip - .05), (0.02, tip + .16), (0.042, tip + .18), (0.042, tip + .23), (0, tip + .25)], "Steel", 10, T)
    band(Z(1.95), 0.13, 0.022, "Purple")
    pz = Z(3.28)
    X = facing_front(cy - radius(pz) + 0.02) @ Matrix.Translation((cx, pz, 0))
    m.lathe([(0.26, -0.06), (0.26, 0.035), (0.24, 0.06), (0.195, 0.06), (0.18, 0.03)], "Steel", 18, X)
    m.lathe([(0.185, 0.0), (0.185, 0.035), (0.12, 0.062), (0, 0.075)], "Glow", 18, X)
    for i in range(8):
        a = 2 * pi * i / 8
        m.tube((cx + .218 * cos(a), cy - radius(pz) - .035, pz + .218 * sin(a)), (cx + .218 * cos(a), cy - radius(pz) - .058, pz + .218 * sin(a)), 0.017, "DarkMetal", 6, ang=FLAT)
    half, zc = 0.42, Z(2.66)

    def lip(u, s):
        t = abs(u / half)
        return zc + 0.20 * t ** 2 + s * 0.16 * (1 - t ** 2.4)
    n, teeth = 14, 7
    for i in range(n):                                       # strips between the lips, so it bends with the hull
        a, b = lerp(-half, half, i / n), lerp(-half, half, (i + 1) / n)
        q = [(a, lip(a, -1)), (b, lip(b, -1)), (b, lip(b, 1)), (a, lip(a, 1))]
        decal([p for j, p in enumerate(q) if math.dist(p, q[j - 1]) > 1e-4], "DarkMetal", 0.012)
    for i in range(teeth):
        a, b = lerp(-half * .93, half * .93, (i + .04) / teeth), lerp(-half * .93, half * .93, (i + .96) / teeth)
        c = (a + b) / 2
        gap = lip(c, 1) - lip(c, -1)
        decal([(a, lip(a, 1) - .012), (c, lip(c, 1) - gap * .62), (b, lip(b, 1) - .012)], "White", 0.026)
        if 0 < i < teeth - 2:
            a2, b2 = c + (b - a) * .04, c + (b - a) * .96     # lower teeth sit in the gaps
            c2 = (a2 + b2) / 2
            decal([(a2, lip(a2, -1) + .012), (b2, lip(b2, -1) + .012), (c2, lip(c2, -1) + gap * .42)], "White", 0.026)
    fin = [(0.32, 1.55), (0.62, 0.98), (0.80, 0.92), (0.82, 1.36), (0.70, 1.98), (0.54, 2.55)]
    for i in range(4):
        X = T @ Matrix.Rotation(pi / 4 + pi / 2 * i, 4, "Z") @ Matrix(((1, 0, 0, 0), (0, 0, -1, 0.04), (0, 1, 0, 0), (0, 0, 0, 1)))
        m.prism(fin, 0, 0.08, "Orange", X, b=(0.02, 0.02))
        m.prism([(0.615, 0.955), (0.815, 0.895), (0.825, 1.09), (0.615, 1.15)], -0.010, 0.09, "Purple", X, b=(0.006, 0.006))
    m.lathe([(0.30, 0.96), (0.325, 0.965), (0.31, 1.02), (0.25, 1.14), (0.20, 1.24), (0.25, 1.34)], "DarkMetal", 18, T)
    m.lathe([(0, 0.70), (0.09, 0.80), (0.20, 0.92), (0.28, 0.965)], "Glow", 16, T)
    m.lathe([(0.50, 0.74), (0.72, 0.74), (0.74, 0.76), (0.74, 0.84), (0.72, 0.86), (0.50, 0.86)], "DarkMetal", 20, T, ang=FLAT)
    c = Vector((cx, cy, 0))
    for i in range(4):
        a = pi / 4 + pi / 2 * i
        d = Vector((cos(a), sin(a), 0))
        m.beam(c + d * 0.68 + Vector((0, 0, .78)), c + d * 0.80 + Vector((0, 0, FLOOR + .02)), 0.11, 0.11, "Hazard", 0.012, up=d)
        m.box(c + d * 0.80 + Vector((0, 0, FLOOR + .025)), (0.22, 0.22, 0.05), "Steel", 0.008)
        m.box(c + d * 0.68 + Vector((0, 0, .885)), (0.12, 0.15, 0.06), "Steel", 0.01, rot=(0, 0, math.degrees(a)))
    m.lathe([(0.44, 0), (0.44, 0.05), (0.23, 0.15), (0.0, 0.27)], "Concrete", 16, Matrix.Translation((cx, cy, FLOOR)), ang=20)
    gx, gy, gh = 0.95, 0.18, 0.15
    lattice(m, (gx, gy, FLOOR + .06), (gx, gy, 6.20), gh, 6, "Hazard", (0, 1, 0), 0.034, 0.018, sides=4)
    m.box((gx, gy, FLOOR + .04), (0.48, 0.48, 0.08), "Steel", 0.01)
    m.box((gx, gy, 6.24), (0.42, 0.42, 0.05), "Steel", 0.008)
    m.ball((gx, gy, 6.33), 0.075, "Glow", 10, 5)
    for z in (Z(2.20), Z(3.80)):
        r = radius(z) + 0.045
        for dy in (-0.11, 0.11):
            m.tube((gx - gh, gy + dy, z), (cx + sqrt_pos(r * r - (gy + dy - cy) ** 2), gy + dy, z), 0.035, "Hazard", 8)
        m.box((gx - gh + .02, gy, z), (0.10, 0.36, 0.16), "DarkMetal", 0.012)
        arc = [(cx + r * cos(a), cy + r * sin(a), z) for a in [radians(lerp(-72, 100, j / 10)) for j in range(11)]]
        for dz in (-0.045, 0.045):
            m.sweep([(x, y, z + dz) for x, y, _ in arc], 0.03, "DarkMetal", 6)
        for p in (arc[0], arc[-1]):
            m.box(p, (0.12, 0.11, 0.19), "Orange", 0.015)
    uz = Z(3.0)
    m.sweep(curve([(gx - .14, gy - .14, uz + .12), (0.68, 0.0, uz - .10), (0.50, -0.10, uz - .16), (0.36, -0.14, uz - .08), (cx + radius(uz) * .96, -0.16, uz + .05)]), 0.030, "Rubber", 8)
    bx, by = -1.03, -0.62
    m.lathe([(0.09, 0), (0.15, 0.05), (0.165, 0.13), (0.165, 0.78), (0.14, 0.88), (0.06, 0.94), (0.05, 1.00), (0.0, 1.01)], "Accent", 12, Matrix.Translation((bx, by, FLOOR + .06)))
    m.box((bx, by, FLOOR + .045), (0.36, 0.36, 0.07), "DarkMetal", 0.01)
    m.lathe([(0.155, 0), (0.177, 0.005), (0.177, 0.065), (0.155, 0.07)], "Hazard", 12, Matrix.Translation((bx, by, FLOOR + .52)), ang=35)


def walkway(m, w, h):
    third = (w / 2 - INSET) / 1.5
    xs = [-third / 2, third / 2]
    frame(m, w, h, xs=xs, knee=0, low_boards=4, joints=(-1.4, 1.35, -0.1), low_joints=(1.4, -1.35))
    lo, hi = LOW, h - 0.30
    ex = w / 2 - INSET
    lines = [-ex, *xs, ex]
    # Warren truss in the front and rear faces: this is what makes it a bridge.
    for y in (-SY, SY):
        front = y < 0
        for a, b in zip(lines, lines[1:]):
            a, b = a + 0.20, b - 0.20
            n = 5
            for i in range(n):
                p, q = lerp(a, b, i / n), lerp(a, b, (i + 1) / n)
                z0, z1 = (lo, hi) if i % 2 == 0 else (hi, lo)
                m.tube((p, y, z0), (q, y, z1), 0.034, "Hazard" if front else "Steel", 8, kind="brace")
                if front and i:
                    m.box((p, y - 0.045, z0), (0.17, 0.022, 0.15), "Steel", 0.006, kind="feature")
                    for s in (-1, 1):
                        m.tube((p + s * .045, y - .054, z0), (p + s * .045, y - .068, z0), 0.016, "DarkMetal", 6, ang=FLAT)
    # Services slung along the lower chord, bulkhead lamps under the deck.
    inner = w / 2 - 0.40
    for y, r, mat in ((-0.18, 0.075, "Orange"), (0.06, 0.06, "Purple"), (0.26, 0.05, "Steel")):
        m.tube((-inner, y, FLOOR + 0.10 + r), (inner, y, FLOOR + 0.10 + r), r, mat, 12)
        for x in (-2.7, 0.0, 2.7):
            m.tube((x - .05, y, FLOOR + 0.10 + r), (x + .05, y, FLOOR + 0.10 + r), r + .02, "DarkMetal", 12)
    for x in (-3.3, -2.0, -0.7, 0.7, 2.0, 3.3):
        m.box((x, 0.04, FLOOR + 0.045), (0.09, 0.72, 0.09), "Deck", 0.006)
        lamp(m, x, -0.40, h - 0.37)


def hoist(m, w, h):
    frame(m, w, h, knee=0, low_boards=6)
    c = ceiling(h)
    inner = w / 2 - 0.37
    # Guide rails and head beam.
    for s in (-1, 1):
        m.tube((s * 0.60, 0.42, FLOOR + .01), (s * 0.60, 0.42, c + .02), 0.040, "Hazard", 10)
        m.box((s * 0.60, 0.42, FLOOR + .03), (0.20, 0.20, 0.06), "Steel", 0.008)
        m.box((s * 0.16, -0.10, c - 0.20), (0.05, 0.16, 0.40), "DarkMetal", 0.01)
    m.box((0, -0.10, c - 0.03), (2 * inner, 0.20, 0.10), "Hazard", 0.012)
    m.box((0, 0.42, c - 0.03), (2 * inner - .02, 0.12, 0.09), "Hazard", 0.012)
    mesh_panel(m, -0.56, 0.56, FLOOR + .06, c - .12, 0.60, "Accent", 0.17)
    # Grooved pulley wheel with spokes.
    pz, py = c - 0.33, -0.10
    X = facing_front(py + 0.055) @ Matrix.Translation((0, pz, 0))
    m.lathe([(0.20, 0), (0.262, 0.0), (0.262, 0.02), (0.225, 0.045), (0.225, 0.065), (0.262, 0.09), (0.262, 0.11), (0.20, 0.11)], "Orange", 24, X, ang=35)
    m.lathe([(0.055, -0.13), (0.055, 0.21)], "Steel", 12, X)
    m.lathe([(0.10, 0.09), (0.10, 0.125), (0.08, 0.14)], "Purple", 14, X)
    for i in range(3):
        m.box((0, py - .058, pz), (0.42, 0.016 + .004 * i, 0.045), "White", 0.004, rot=(0, 60 * i + 30, 0))
    # Rope: up from the winch, over the wheel, down to the bucket.
    r = 0.236
    over = [(r * cos(a), py, pz + r * sin(a)) for a in [pi * i / 10 for i in range(11)]]
    m.sweep([(r, py, 1.62)] + over + [(-r, py, 1.0), (-0.30, 0.02, FLOOR + 0.30)], 0.017, "Rubber", 8)
    # Bucket with a bail, piled with sand.
    bx, bz = r, 1.02
    with m.loose("H", (bx, py, 1.72)):
        m.lathe([(0.17, bz), (0.185, bz + .015), (0.245, bz + 0.40), (0.262, bz + 0.405), (0.262, bz + 0.44), (0.235, bz + 0.44), (0.225, bz + .37)], "Purple", 16,
                Matrix.Translation((bx, py, 0)), ang=35)
        m.lathe([(0.228, bz + .36), (0.228, bz + .40), (0.13, bz + .49), (0, bz + .53)], "Fabric", 14, Matrix.Translation((bx, py, 0)))
        m.lathe([(0.205, bz + .13), (0.219, bz + .135), (0.2285, bz + .185), (0.21, bz + .19)], "Steel", 16, Matrix.Translation((bx, py, 0)), ang=35)
        m.sweep([(bx - .25 * cos(a), py, bz + .40 + .21 * sin(a)) for a in [pi * i / 10 for i in range(11)]], 0.016, "Steel", 8)
        m.box((bx, py, 1.655), (0.09, 0.06, 0.12), "Hazard", 0.015)
    # Winch, brick stack waiting on the boards.
    m.tube((-0.52, 0.02, FLOOR + .24), (-0.10, 0.02, FLOOR + .24), 0.13, "Steel", 14, bevel=0.01)
    for x in (-0.54, -0.08):
        m.lathe([(0.19, 0), (0.19, 0.03)], "DarkMetal", 16, Matrix.Translation((x - .015, 0.02, FLOOR + .24)) @ Matrix.Rotation(pi / 2, 4, "Y"))
    m.box((-0.31, 0.02, FLOOR + .04), (0.62, 0.42, 0.07), "Hazard", 0.01)
    brick_stack(m, 0.36, 0.10, FLOOR, 2, 3, 4, 2)
    with m.loose("C"):
        m.box((-0.42, -0.46, FLOOR + 0.13), (0.44, 0.24, 0.24), "Orange", 0.03)
        m.box((-0.42, -0.46, FLOOR + 0.265), (0.18, 0.05, 0.05), "DarkMetal", 0.01)


def container(m, w, h):
    frame(m, w, h, knee=0)
    hw, yf, yb = 1.40, -0.70, 0.74
    z0, z1 = FLOOR + 0.10, ceiling(h) - 0.05
    zc, tall = (z0 + z1) / 2, z1 - z0
    for x in (-1.05, 1.05):
        for y in (-0.45, 0.45):
            m.box((x, y, FLOOR + 0.05), (0.34, 0.24, 0.10), "Deck", 0.01)
    m.box((0, (yf + yb) / 2 + .03, zc), (2 * hw - .23, yb - yf - .10, tall - .06), "Purple", 0)
    for s in (-1, 1):
        sheet_side(m, s, hw - .10, yf + .12, yb - .10, z0 + .10, z1 - .10, 7, "Purple", 0.06)
        for y in (yf + .06, yb - .06):
            m.box((s * (hw - .068), y, zc), (0.127, 0.12, tall - .02), "Purple", 0.012)
            for z in (z0 + .065, z1 - .065):
                m.box((s * (hw - .075), y, z), (0.16, 0.155, 0.135), "Steel", 0.014)
                if y < 0:
                    m.box((s * (hw - .075), y - .078, z), (0.075, 0.012, 0.05), "DarkMetal", 0)
    for z in (z0 + .06, z1 - .06):
        for y in (yf + .055, yb - .055):
            m.box((0, y, z), (2 * hw - .22, 0.11, 0.115), "Purple", 0.012)
    m.box((0, 0.02, z1 - .035), (2 * hw - .2, yb - yf - .2, 0.05), "Purple", 0.01)
    # A pair of doors with lock rods, cams, handles and hinges.
    dw, dz0, dz1, dy = hw - .16, z0 + .125, z1 - .125, yf + .03
    for s in (-1, 1):
        cx = s * (dw / 2 + .005)
        m.box((cx, dy + .02, (dz0 + dz1) / 2), (dw - .02, 0.06, dz1 - dz0), "Purple", 0.008)
        for k, (za, zb) in enumerate(((dz0 + .07, dz0 + .40), (dz0 + .47, dz1 - .47), (dz1 - .40, dz1 - .07))):
            m.box((cx, dy - .018, (za + zb) / 2), (dw - .16, 0.035, zb - za), "Purple", 0.012)
        for x in (s * .20, s * (dw - .32)):
            m.tube((x, dy - .085, dz0 - .04), (x, dy - .085, dz1 + .04), 0.024, "Steel", 10)
            for z in (dz0 + .03, dz0 + .44, dz1 - .44, dz1 - .03):
                m.box((x, dy - .055, z), (0.10, 0.08, 0.055), "DarkMetal", 0.008)
            for z in (dz0 - .03, dz1 + .03):
                m.box((x, dy - .075, z), (0.075, 0.07, 0.05), "Steel", 0.008)
            hz = dz0 + .64
            m.box((x + s * .12, dy - .10, hz), (0.28, 0.022, 0.045), "Steel", 0.006, rot=(0, -s * 4, 0))
        for i in range(3):
            m.box((s * (dw + .005), dy - .03, lerp(dz0 + .15, dz1 - .15, i / 2)), (0.09, 0.05, 0.12), "DarkMetal", 0.008)
        m.tube((s * .012 - .004, dy - .012, dz0 + .02), (s * .012 - .004, dy - .012, dz1 - .02), 0.012, "Rubber", 6)
    # Placards, load plate, hazard diamond.
    m.box((-0.62, dy - .041, dz1 - .23), (0.34, 0.016, 0.20), "White", 0.004)
    for i in range(3):
        m.box((-0.62, dy - .053, dz1 - .175 - i * .055), (0.26 - .05 * i, 0.010, 0.022), "DarkMetal", 0)
    m.box((0.60, dy - .041, dz1 - .23), (0.21, 0.016, 0.21), "Orange", 0.004, rot=(0, 45, 0))
    m.box((0.60, dy - .053, dz1 - .23), (0.035, 0.010, 0.15), "White", 0)


def pipe_rack(m, w, h):
    frame(m, w, h, mids=[(1.55, False, True)], xs=[0], knee=0.40)
    inner, c = w / 2 - 0.37, ceiling(h)
    # Left: pipes laid front to back, stacked in a cradle so you look straight down the bores.
    y0, y1 = -0.72, 0.70
    left, right = -inner, -0.26
    for x in (left + .035, right - .035):
        for y in (-0.52, 0.52):
            m.box((x, y, (FLOOR + 1.72) / 2), (0.07, 0.10, 1.72 - FLOOR), "Hazard", 0.01)
    for y in (-0.52, 0.52):
        m.box(((left + right) / 2, y, FLOOR + .04), (right - left - .15, 0.10, 0.08), "Hazard", 0.01)
    lx = left + .08
    big = 0.245
    for i in range(4):
        m.rng.random()
        dy = m.rng.uniform(-.05, .05)
        with m.loose("C"):
            pipe(m, (lx + big + i * big * 2.03, y0 + dy, FLOOR + .085 + big), (lx + big + i * big * 2.03, y1 + dy, FLOOR + .085 + big), big, 0.045, "Concrete" if i % 2 == 0 else "Orange", 20)
    z2 = FLOOR + .085 + big + big * 1.75 + .02
    for i in range(3):
        dy = m.rng.uniform(-.05, .05)
        mat = ("Purple", "Concrete", "Purple")[i]
        with m.loose("C"):
            pipe(m, (lx + big * 2 + i * big * 2.03, y0 + dy, z2), (lx + big * 2 + i * big * 2.03, y1 + dy, z2), big, 0.045, mat, 20)
    z3 = z2 + big * 1.02 + .115
    with m.loose("C"):
        for i, (dx, rr) in enumerate(((.17, .13), (.44, .13), (.715, .14), (1.0, .13), (1.27, .12))):
            dy = m.rng.uniform(-.06, .06)
            z = z3 + (0.09 if i in (0, 4) else .02 if i % 2 else .055) + rr * .3
            x = lx + big * 1.2 + dx * 1.0
            pipe(m, (x, y0 + dy, z), (x, y1 + dy, z), rr, 0.022, "Steel" if i % 2 else "White", 14)
    with m.loose("C"):
        for i in range(4):
            pipe(m, (lx + .02 + .085 + (0 if i < 2 else 1.77), y0, z2 + .02 + .16 * (i % 2)), (lx + .02 + .085 + (0 if i < 2 else 1.77), y1, z2 + .02 + .16 * (i % 2)), 0.075, 0.018, "DarkMetal" if i % 2 else "Steel", 12)
    # Right: cantilever rack, long stock seen side-on, thinner towards the top.
    ra, rb = 0.32, inner
    for x in (ra + .22, rb - .22):
        m.box((x, 0.36, (FLOOR + c - .06) / 2), (0.12, 0.14, c - .06 - FLOOR), "Hazard", 0.012)
        m.box((x, 0.02, FLOOR + .033), (0.20, 1.10, 0.07), "Hazard", 0.01)
        for z in (0.98, 1.50, 2.00):
            m.beam((x, 0.34, z + .015), (x, -0.55, z - .0), 0.075, 0.075, "Hazard", 0.008)
            m.box((x, -0.53, z + .075), (0.06, 0.035, 0.12), "Hazard", 0.006)
    for z, rr, count, mats in ((FLOOR + .07, 0.17, 3, ("Orange", "Steel", "Concrete")), (1.035, 0.115, 4, ("Purple", "Steel", "Purple", "Steel")),
                               (1.555, 0.085, 5, ("White", "White", "Orange", "White", "Orange")), (2.055, 0.055, 7, ("Steel", "DarkMetal"))):
        with m.loose("C"):
            for i in range(count):
                y = -0.46 + rr + i * rr * 2.05
                if y > 0.26 - rr:
                    break
                a, b = ra + m.rng.uniform(0, .12), rb - m.rng.uniform(0, .12)
                pipe(m, (a, y, z + rr), (b, y, z + rr), rr, max(.012, rr * .16), mats[i % len(mats)], 14 if rr > .1 else 12)
    lamp(m, -1.45, -0.55, h - 0.37)


def scissor_lift(m, x, y, z, w=1.55, top=1.18):
    """Electric scissor lift, half raised."""
    m.box((x, y, z + .20), (w, 0.80, 0.20), "Orange", 0.03)
    m.box((x + w * .22, y - .41, z + .20), (0.42, 0.025, 0.12), "DarkMetal", 0.006)
    m.box((x - w * .22, y - .41, z + .20), (0.30, 0.025, 0.07), "White", 0.004)
    for sx in (-1, 1):
        for sy in (-1, 1):
            a = Vector((x + sx * w * .36, y + sy * .36, z + .125))
            m.tube(a - Vector((0, .055, 0)), a + Vector((0, .055, 0)), 0.125, "Rubber", 12)
            m.tube(a - Vector((0, .066, 0)), a + Vector((0, .066, 0)), 0.06, "Steel", 10)
    z0, z1, levels = z + .33, z + top, 2
    dz = (z1 - z0) / levels
    hw = w * .40
    for sy in (-1, 1):
        yy = y + sy * .30
        for i in range(levels):
            a, b = z0 + dz * i, z0 + dz * (i + 1)
            m.beam((x - hw, yy - .022, a), (x + hw, yy - .022, b), 0.035, 0.075, "Steel", 0)
            m.beam((x - hw, yy + .022, b), (x + hw, yy + .022, a), 0.035, 0.075, "Steel", 0)
            m.tube((x, yy - .068, (a + b) / 2), (x, yy + .068, (a + b) / 2), 0.036, "DarkMetal", 10)
    for i in range(levels + 1):
        for sx in (-1, 1):
            m.tube((x + sx * hw, y - .33, z0 + dz * i), (x + sx * hw, y + .33, z0 + dz * i), 0.026, "DarkMetal", 8)
    m.box((x, y, z1 + .05), (w + .06, 0.84, 0.09), "Orange", 0.015)
    m.box((x, y - .425, z1 + .05), (w - .1, 0.012, 0.045), "Hazard", 0)
    for sx in (-1, 0, 1):
        m.tube((x + sx * (w / 2 - .02), y - .39, z1 + .09), (x + sx * (w / 2 - .02), y - .39, z1 + .80), 0.022, "Orange", 8)
        m.tube((x + sx * (w / 2 - .02), y + .39, z1 + .09), (x + sx * (w / 2 - .02), y + .39, z1 + .80), 0.022, "Orange", 8)
    for zz in (.45, .80):
        for yy in (-.39, .39):
            m.tube((x - w / 2 + .01, y + yy, z1 + zz), (x + w / 2 - .01, y + yy, z1 + zz), 0.0225, "Orange", 8)
        for sx in (-1, 1):
            m.tube((x + sx * (w / 2 - .02), y - .39, z1 + zz + .003), (x + sx * (w / 2 - .02), y + .39, z1 + zz + .003), 0.021, "Orange", 8)
    m.box((x + w * .30, y - .36, z1 + .70), (0.22, 0.14, 0.26), "DarkMetal", 0.02)


def loading_bay(m, w, h):
    mid = 3.55
    frame(m, w, h, mids=[(mid - 0.11, True, True), (4.95, False, True)], xs=[0], knee=0)
    planks(m, -w / 2 + 0.03, w / 2 - 0.03, -0.75, 0.75, mid, 6)
    m.box((0, -0.80, mid + 0.055), (w - 0.62, 0.04, 0.15), "Hazard", 0.008, kind="h")
    # Lower left: roller door, part open on a lit bay.
    dx, dw, sill, head = -1.36, 1.86, FLOOR, 2.72
    yw = 0.10
    for s in (-1, 1):
        x = dx + s * (dw / 2 + .10)
        m.box((x, yw, (sill + head) / 2 + .02), (0.20, 0.26, head - sill), "Hazard", 0.012)
        chevrons(m, x - .10, x + .10, sill + .05, head - .05, yw - .13, 0.17, vertical=True)
    m.box((dx, yw + .02, head + .20), (dw + .44, 0.50, 0.40), "White", 0.03)
    m.box((dx, yw - .245, head + .20), (1.10, 0.02, 0.20), "Purple", 0.006)
    m.box((dx, yw - .258, head + .20), (0.80, 0.010, 0.05), "White", 0)
    opening = sill + 0.92
    slats = 10
    pitch = (head - opening) / slats
    for i in range(slats):
        m.box((dx, yw + .02, opening + pitch * (i + .5)), (dw + .04, 0.05, pitch - .006), "White", 0.022)
    m.box((dx, yw + .01, opening - .035), (dw + .04, 0.075, 0.085), "Orange", 0.012)
    m.box((dx, 0.56, sill + .50), (dw + .02, 0.03, 0.98), "Glow", 0)
    m.box((dx, 0.36, sill + .012), (dw, 0.40, 0.022), "Concrete", 0)
    crate(m, dx - .52, 0.36, sill + .024, 0.40)
    drum(m, dx + .10, 0.34, sill + .024, "Purple", 0.16, 0.52)
    for x in (dx - .72, dx + .72):                             # rubber dock buffers
        m.box((x, yw - .20, sill + .16), (0.17, 0.12, 0.30), "Rubber", 0.02)
    cone(m, dx - .62, -0.52, FLOOR, 1.0)
    # Lower right: scissor lift carrying cement.
    scissor_lift(m, 1.33, -0.08, FLOOR, 1.72, 1.30)
    with m.loose("C"):
        for i in range(2):
            for j in range(2 - i):
                m.box((1.12 + .44 * (i - .5), 0.0, FLOOR + 1.47 + .135 * j), (0.43, 0.36, 0.14), "Fabric", 0.045, rot=(0, 0, 3 * (i - j)))
    # Upper lift: pallets, a sheeted load, mesh guard and rail.
    brick_stack(m, -1.95, 0.05, mid, 4, 4, 6, 4)
    crate(m, -0.92, 0.10, mid, 0.78)
    with m.loose("C"):
        m.box((1.35, 0.06, mid + .06), (1.60, 1.00, 0.11), "Deck", 0.01)
        load = [(-0.74, 0), (0.74, 0), (0.70, 0.80), (0.40, 1.18), (-0.46, 1.22), (-0.70, 0.86)]
        m.prism([(1.35 + x, mid + .13 + z) for x, z in load], 0, 0.94, "Purple", facing_front(0.53), b=(0.07, 0.07), ang=35)
        for x in (0.98, 1.72):
            zt = mid + .13 + (1.21 if x < 1.4 else 1.20)
            m.box((x, -0.425, mid + .62), (0.055, 0.03, 1.0), "Hazard", 0)
        m.box((1.35, -0.43, mid + .50), (1.42, 0.026, 0.055), "Hazard", 0)
    mesh_panel(m, 0.30, 2.40, mid + .16, mid + 1.30, 0.82, "Accent", 0.28)
    for z in (0.52, 0.98):
        m.tube((-w / 2 + INSET + .09, -0.93, mid + z), (w / 2 - INSET - .09, -0.93, mid + z), 0.028, "Orange", 10, kind="h")
    lamp(m, 1.35, -0.45, mid - .30)
    lamp(m, 0.75, -0.40, h - 0.37)


def sqrt_pos(x):
    return math.sqrt(max(x, 0))


def checkpoint(m, w, h):
    ex = w / 2 - INSET
    xs = [-ex / 2, 0, ex / 2]
    frame(m, w, h, xs=xs, low_boards=6)
    # Second toe board below the first, wrapped in hazard chevrons.
    zc, tall, y = h - 0.345, 0.25, -1.055
    m.box((0, y, zc), (w, 0.05, tall), "Hazard", 0.008, kind="h")
    n = 34
    pitch = (w - 0.1) / n
    lean = 0.13
    for i in range(n):
        x = -w / 2 + 0.05 + pitch * (i + 0.5)
        s = 1 if x < 0 else -1
        half = pitch * 0.25
        a, b = zc - tall / 2 + .012, zc + tall / 2 - .012
        lo, hi = x - s * lean / 2, x + s * lean / 2
        m.prism([(lo - half, a), (lo + half, a), (hi + half, b), (hi - half, b)], 0, 0.012, "DarkMetal", facing_front(y - 0.022),
                kind="stripe")
    # Marker lamps on the front uprights and a kick rail for the lower lift.
    for x in [-ex, *xs, ex]:
        kind = "post" if abs(x) > ex - .01 else "feature"
        m.tube((x, -SY - .085, 1.32), (x, -SY - .125, 1.32), 0.062, "DarkMetal", 12, kind=kind)
        m.tube((x, -SY - .115, 1.32), (x, -SY - .158, 1.32), 0.046, "Glow", 12, r2=0.032, kind=kind)
        m.tube((x, -SY, 1.27), (x, -SY, 1.37), 0.118, "Steel", 14, kind=kind)
    m.box((0, -0.80, FLOOR + 0.055), (w - 0.62, 0.04, 0.15), "Hazard", 0.008, kind="h")
    # Front corner bracing marks the two end bays; the middle stays open for stores.
    brick_stack(m, -1.25, 0.05, FLOOR, 5, 5, 8, 5)
    board_stack(m, 1.28, 0.10, FLOOR, 1.75, 0.8, 8)
    tube_bundle(m, -3.85, 0.10, FLOOR + 0.07, 1.8, (6, 5, 4, 3), 0.055)
    for x in (-4.5, -3.2):
        m.box((x, 0.10, FLOOR + 0.035), (0.09, 0.8, 0.07), "Deck", 0.006)
    drum(m, 3.35, 0.10, FLOOR, "Orange", 0.21, 0.62)
    drum(m, 3.85, 0.02, FLOOR, "Purple", 0.21, 0.62)
    drum(m, 3.60, -0.36, FLOOR, "Orange", 0.21, 0.62)
    crate(m, 4.42, 0.0, FLOOR, 0.60)
    for x in (-3.85, -1.3, 1.3, 3.85):
        lamp(m, x, -0.35, h - 0.37)


BAYS = {
    "Flat": (5.2, 2.0, flat), "House": (5.0, 5.2, house), "Ladder": (2.8, 6.6, stairs), "Arch": (7.2, 4.6, arch),
    "Flag": (2.4, 5.6, flag), "Cabin": (6.4, 3.6, cabin), "Double": (4.4, 6.0, double), "CraneArm": (3.6, 7.0, crane),
    "Sign": (7.8, 4.0, sign), "WaterTank": (3.4, 4.8, tank), "RocketPad": (3.2, 7.2, rocket), "Walkway": (8.4, 1.5, walkway),
    "Hoist": (2.2, 3.2, hoist), "Container": (3.6, 2.7, container), "PipeRack": (6.0, 2.8, pipe_rack),
    "LoadingBay": (5.8, 6.4, loading_bay), "Checkpoint": (10.56, 2.5, checkpoint),
}
BUDGET = {"Arch": 15000, "Sign": 15000, "LoadingBay": 15000, "Walkway": 15000, "Checkpoint": 20000}


# ------------------------------------------------------------------------------------------------ to Blender

def material(name):
    """Preview stand-ins only; Unity swaps in its own materials by slot name."""
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    col, metal, rough = {
        "Frame": (0xff7a00, .1, .45), "Accent": (0x3a4454, .3, .45), "Deck": (0xb8834f, 0, .75), "Steel": (0x9aa7b8, .85, .38),
        "DarkMetal": (0x2e3744, .6, .5), "Rubber": (0x14161a, 0, .8), "Hazard": (0xffe94d, .1, .45), "Orange": (0xff7a00, .1, .5),
        "Purple": (0x7b3f98, .1, .5), "White": (0xf3efe4, 0, .55), "Glass": (0x0d1a24, .2, .08), "Glow": (0xffd98a, 0, .5),
        "Brick": (0xb5452f, 0, .85), "Concrete": (0x9c9c98, 0, .9), "Fabric": (0xb9a27a, 0, .95), "Skin": (0xd9a07a, 0, .6)}[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    p = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    lin = [((c / 255) / 12.92 if c / 255 <= .04045 else ((c / 255 + .055) / 1.055) ** 2.4) for c in (col >> 16, col >> 8 & 255, col & 255)]
    p.inputs["Base Color"].default_value = (*lin, 1)
    mat.diffuse_color = (*lin, 1)
    p.inputs["Metallic"].default_value = metal
    p.inputs["Roughness"].default_value = rough
    if name == "Glow":
        p.inputs["Emission Color"].default_value = (*lin, 1)
        p.inputs["Emission Strength"].default_value = 3.0
    if name == "Deck":                                    # grain along U proves the timber UV direction
        uv, sc, noise, mix = (nt.nodes.new(t) for t in ("ShaderNodeUVMap", "ShaderNodeMapping", "ShaderNodeTexNoise", "ShaderNodeMix"))
        sc.inputs["Scale"].default_value = (1.5, 28, 1)
        mix.data_type = "RGBA"
        a, b = [s for s in mix.inputs if s.type == "RGBA"][:2]
        a.default_value, b.default_value = (*[c * .55 for c in lin], 1), (*[min(1, c * 1.25) for c in lin], 1)
        nt.links.new(uv.outputs[0], sc.inputs[0])
        nt.links.new(sc.outputs[0], noise.inputs[0])
        nt.links.new(next(s for s in noise.outputs if s.type == "VALUE"), next(s for s in mix.inputs if s.type == "VALUE"))
        nt.links.new(next(s for s in mix.outputs if s.type == "RGBA"), p.inputs["Base Color"])
    return mat


def to_object(m, name):
    used = sorted(set(m.mat))
    me = bpy.data.meshes.new(name)
    me.from_pydata(m.v, [], m.f)
    for s in used:
        me.materials.append(material(SLOTS[s]))
    remap = {s: i for i, s in enumerate(used)}
    me.polygons.foreach_set("material_index", [remap[s] for s in m.mat])
    layer = me.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", [c for face in m.uv for uv in face for c in uv])
    me.polygons.foreach_set("use_smooth", [True] * len(m.f))
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    part = bm.faces.layers.int.new("part")
    for i, f in enumerate(bm.faces):
        f[part] = m.part[i]
    for e in bm.edges:
        if len(e.link_faces) == 2:
            e.smooth = math.degrees(e.calc_face_angle(0)) <= m.ang[e.link_faces[0].index] + 0.01
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method="BEAUTY", ngon_method="BEAUTY")
    parts = [f[part] for f in bm.faces]
    bm.faces.layers.int.remove(bm.faces.layers.int["part"])
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob, np.array(parts)


# ------------------------------------------------------------------------------------------------ checks

def check(m, ob, parts, w, h, budget):
    me = ob.data
    nv, nt = len(me.vertices), len(me.polygons)
    v = np.empty(nv * 3)
    me.vertices.foreach_get("co", v)
    v = v.reshape(-1, 3)
    tri = np.empty(nt * 3, int)
    me.polygons.foreach_get("vertices", tri)
    tri = tri.reshape(-1, 3)
    uv = np.empty(nt * 6)
    me.uv_layers[0].data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 3, 2)
    bad = []
    lo, hi = v.min(0), v.max(0)
    for got, want, label in ((lo, (-w / 2, -DEPTH / 2, 0), "min"), (hi, (w / 2, DEPTH / 2, h), "max")):
        if np.abs(got - np.array(want)).max() > 0.005:
            bad.append(f"bounds {label} {got.round(4)} want {want}")
    if nt > budget:
        bad.append(f"{nt} tris over {budget}")
    if set(s.material.name for s in ob.material_slots) - set(SLOTS):
        bad.append("unknown slot")
    if not (np.isfinite(v).all() and np.isfinite(uv).all()):
        bad.append("non-finite data")
    used = np.zeros(nv, bool)
    used[tri] = True
    if not used.all():
        bad.append(f"{(~used).sum()} loose verts")

    a, b, c = v[tri[:, 0]], v[tri[:, 1]], v[tri[:, 2]]
    cr = np.cross(b - a, c - a)
    area = np.linalg.norm(cr, axis=1) / 2
    if (area < 1e-8).any():
        bad.append(f"{(area < 1e-8).sum()} degenerate tris")
    # Closed solids with positive volume: no holes and no inside-out normals.
    e = np.sort(np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]), axis=1)
    _, counts = np.unique(e, axis=0, return_counts=True)
    if (counts != 2).any():
        bad.append(f"{(counts != 2).sum()} open or non-manifold edges")
    vol = np.bincount(parts, np.einsum("ij,ij->i", a, np.cross(b, c)) / 6)
    if (vol <= 0).any():
        bad.append(f"inside-out parts {np.where(vol <= 0)[0][:8]}")
    # UV density: 1 unit per metre.
    d1, d2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    ua = np.abs(d1[:, 0] * d2[:, 1] - d1[:, 1] * d2[:, 0]) / 2
    if (ua < 1e-10).any():
        bad.append(f"{(ua < 1e-10).sum()} tris without UV area")
    dens = math.sqrt(ua.sum() / area.sum())
    off = area[np.abs(np.sqrt(ua / np.maximum(area, 1e-12)) - 1) > 0.15].sum() / area.sum()
    if abs(dens - 1) > 0.03 or off > 0.03:
        bad.append(f"uv density {dens:.3f}, {off:.1%} of area off")
    # Only horizontals and braces may cross the stretch line.
    kinds = {}
    for p, k in zip(m.part, m.kind):
        kinds[p] = k
    order = np.argsort(parts, kind="stable")
    line = w / 2 - END
    crossed = {}
    for p in range(m.parts):
        pv = v[tri[order[np.searchsorted(parts[order], p):np.searchsorted(parts[order], p, "right")]]].reshape(-1, 3)
        x0, x1, z0, z1 = pv[:, 0].min(), pv[:, 0].max(), pv[:, 2].min(), pv[:, 2].max()
        hit = any(x0 < s * line - 1e-4 and x1 > s * line + 1e-4 for s in (-1, 1))
        k = kinds[p]
        if hit and (k in ("post", "feature") or (k == "h" and z1 - z0 > 0.3)):
            crossed[p] = (k, round(x0, 3), round(x1, 3), round(z0, 2), round(z1, 2))
        if k == "feature" and max(abs(x0), abs(x1)) > line + 1e-4 and not hit:
            crossed[p] = ("feature in end zone", round(x0, 3), round(x1, 3))
    if crossed:
        bad.append(f"stretch line {line:.2f}: {list(crossed.values())[:6]} ({len(crossed)})")
    z = coplanar(v, tri, parts, cr, area, m)
    if z:
        bad.append(f"{len(z)} coplanar overlaps, e.g. {z[::max(1, len(z) // 8)]}")
    size = (hi - lo).round(4)
    print(f"CHECK {ob.name:11s} size {size[0]:.3f} x {size[2]:.3f} x {size[1]:.3f}  z {lo[2]:.4f}..{hi[2]:.4f}  tris {nt:6d}/{budget}  parts {m.parts}"
          f"  uv {dens:.3f}  slots {[s.material.name for s in ob.material_slots]}  {'PASS' if not bad else 'FAIL'}")
    for line_ in bad:
        print("   -", line_)
    return not bad


def coplanar(v, tri, parts, cr, area, m):
    """Pairs of same-facing triangles from different solids that lie in one plane and overlap: z-fighting."""
    n = cr / np.maximum(np.linalg.norm(cr, axis=1), 1e-12)[:, None]
    d = np.einsum("ij,ij->i", n, v[tri[:, 0]])
    key = np.concatenate([(n * 50).round(), (d / 0.0015).round()[:, None]], axis=1).astype(int)
    groups = {}
    for i, k in enumerate(map(tuple, key)):
        if area[i] > 2e-4:
            groups.setdefault(k, []).append(i)
    found = {}
    slot = dict(zip(m.part, m.mat))
    for k, ids in groups.items():
        if len(ids) < 2 or len(set(parts[ids])) < 2:
            continue
        nn = Vector(n[ids[0]])
        ax = nn.orthogonal().normalized()
        ay = nn.cross(ax)
        P = [np.stack([v[tri[i]] @ np.array(ax), v[tri[i]] @ np.array(ay)], 1) for i in ids]
        for x in range(len(ids)):
            for y in range(x + 1, len(ids)):
                pair = (parts[ids[x]], parts[ids[y]])
                if pair[0] == pair[1] or pair in found:
                    continue
                if overlap(P[x], P[y]):
                    found[pair] = (SLOTS[slot[pair[0]]], SLOTS[slot[pair[1]]], tuple(float(q) for q in v[tri[ids[x]]].mean(0).round(2)),
                                   tuple(float(q) for q in n[ids[x]].round(1)))
    return list(found.values())


def overlap(p, q, eps=0.004):
    for t in (p, q):
        for i in range(3):
            e = t[(i + 1) % 3] - t[i]
            ax = np.array([-e[1], e[0]])
            ax = ax / max(np.linalg.norm(ax), 1e-9)
            a, b = p @ ax, q @ ax
            if a.max() < b.min() + eps or b.max() < a.min() + eps:
                return False
    return True


# ------------------------------------------------------------------------------------------------ output

def pieces(m, w, h):
    """Splits a finished bay into the objects the game moves separately: name -> (origin, part numbers).

    F_Left, F_Right, F_Top, F_Base are the sections the frame breaks into; U, C, H and S are described in Mesh.loose.
    """
    box = {}
    for f, p in zip(m.f, m.part):
        lo, hi = box.setdefault(p, ([1e9] * 3, [-1e9] * 3))
        for i in f:
            for k in range(3):
                lo[k], hi[k] = min(lo[k], m.v[i][k]), max(hi[k], m.v[i][k])
    kinds = dict(zip(m.part, m.kind))
    out = {}
    for p, g in enumerate(m.group):
        lo, hi = box[p]
        if g == "F":
            z = (lo[2] + hi[2]) / 2
            flat = kinds[p] in ("h", "stripe") or hi[0] - lo[0] > 0.45 * w or (kinds[p] != "post" and z > h - 0.42)
            g = ("F_Top" if z > h * 0.5 else "F_Base") if flat else "F_Left" if lo[0] + hi[0] < 0 else "F_Right"
        out.setdefault(g, []).append(p)
    named = {}
    for g, ids in out.items():
        lo = [min(box[p][0][k] for p in ids) for k in range(3)]
        hi = [max(box[p][1][k] for p in ids) for k in range(3)]
        named[g] = (m.pivots.get(g) or ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, lo[2]), set(ids))
    return named


def split(m, name, w, h):
    obs = []
    for g, (origin, ids) in pieces(m, w, h).items():
        sub, remap = Mesh(), {}
        for i, p in enumerate(m.part):
            if p not in ids:
                continue
            face = []
            for v in m.f[i]:
                if v not in remap:
                    remap[v] = len(sub.v)
                    sub.v.append(tuple(a - b for a, b in zip(m.v[v], origin)))
                face.append(remap[v])
            sub.f.append(face)
            for key in ("uv", "mat", "ang", "part"):
                getattr(sub, key).append(getattr(m, key)[i])
        ob, _ = to_object(sub, f"{g}__{name}")
        ob.location = origin
        obs.append(ob)
    print(f"PIECES {name:11s} " + " ".join(f"{g}:{len(ids)}" for g, (_, ids) in pieces(m, w, h).items()))
    return obs


def export(m, name, path):
    w, h, _ = BAYS[name]
    obs = split(m, name, w, h)
    bpy.context.view_layer.update()
    for o in bpy.context.scene.objects:
        o.select_set(o in obs)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"MESH"}, apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, use_mesh_modifiers=False, mesh_smooth_type="OFF",
                             use_tspace=False, bake_anim=False, add_leaf_bones=False, path_mode="STRIP")
    for o in obs:
        bpy.data.objects.remove(o)


def studio():
    sc = bpy.context.scene
    engines = [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    sc.render.engine = next((e for e in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT") if e in engines), "BLENDER_EEVEE")
    sc.eevee.taa_render_samples = 24
    for k in ("use_raytracing", "use_shadows"):
        if hasattr(sc.eevee, k):
            setattr(sc.eevee, k, True)
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = 960, 720, 100
    sc.render.image_settings.file_format = "PNG"
    world = bpy.data.worlds.new("Dusk")
    world.use_nodes = True
    sc.world = world
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.085, 0.11, 0.17, 1)
    bg.inputs[1].default_value = 1.6
    for name, energy, col, rot, ang in (("Key", 4.2, (1, .86, .68), (48, 0, -32), 3), ("Fill", 1.2, (.6, .75, 1), (62, 0, 48), 20), ("Rim", 2.4, (1, .72, .45), (-60, 0, 25), 5)):
        light = bpy.data.lights.new(name, "SUN")
        light.energy, light.color, light.angle = energy, col, radians(ang)
        ob = bpy.data.objects.new(name, light)
        ob.rotation_euler = [radians(a) for a in rot]
        sc.collection.objects.link(ob)
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    return cam


def shoot(cam, path, w, h, elev=10, azim=0, zoom=1.0, focus=None, res=(960, 720)):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = res
    cam.data.lens = 60
    half = math.atan(18 / 60)
    aspect = res[1] / res[0]
    if aspect > 1:
        half_v, half_h = half, math.atan(math.tan(half) / aspect)
    else:
        half_h, half_v = half, math.atan(math.tan(half) * aspect)
    dist = max((w / 2 + .25) / math.tan(half_h), (h / 2 + .35) / math.tan(half_v)) / zoom + 1.1
    target = Vector(focus or (0, 0, h / 2))
    e, a = radians(elev), radians(azim)
    cam.location = target + Vector((sin(a) * cos(e), -cos(a) * cos(e), sin(e))) * dist
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def lineup(cam, names):
    """All bays on one ground line at one scale, seen square-on without perspective."""
    gap, x = 0.55, 0.0
    for n in names:
        ob, _ = build(n)
        ob.location.x = x + BAYS[n][0] / 2
        x += BAYS[n][0] + gap
    total, tall = x - gap, max(BAYS[n][1] for n in names)
    sc = bpy.context.scene
    ground = bpy.data.meshes.new("Ground")
    ground.from_pydata([(-3, -3, 0), (total + 3, -3, 0), (total + 3, 4, 0), (-3, 4, 0)], [], [(0, 1, 2, 3)])
    ground.materials.append(material("Concrete"))
    sc.collection.objects.link(bpy.data.objects.new("Ground", ground))
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = total + 1.2
    cam.data.clip_end = 400
    e = radians(6)
    target = Vector((total / 2, 0, tall / 2 - 0.1))
    cam.location = target + Vector((0, -cos(e), sin(e))) * 60
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    sc.render.resolution_x = 3600
    sc.render.resolution_y = int(3600 * (tall + 1.6) / (total + 1.2))
    sc.eevee.taa_render_samples = 16
    sc.render.filepath = os.path.join(PREVIEWS, "_lineup.png")
    bpy.ops.render.render(write_still=True)


SOURCES = {}


def build(name):
    w, h, fn = BAYS[name]
    m = Mesh(seed=sum(map(ord, name)))
    fn(m, w, h)
    ob, parts = to_object(m, name)
    SOURCES[name] = m
    ok = check(m, ob, parts, w, h, BUDGET.get(name, 12000))
    return ob, ok


def reimport(name):
    w, h, _ = BAYS[name]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"))
    obs = [o for o in bpy.data.objects if o.type == "MESH"]
    pts = [o.matrix_world @ v.co for o in obs for v in o.data.vertices]
    lo = [min(p[i] for p in pts) for i in range(3)]
    hi = [max(p[i] for p in pts) for i in range(3)]
    good = len(obs) >= 4 and all(abs(a - b) < .005 for a, b in zip(lo + hi, [-w / 2, -1.1, 0, w / 2, 1.1, h]))
    good = good and all(max(abs(s - 1) for s in o.scale) < 1e-3 for o in obs)
    print(f"REIMPORT {name}: objects {len(obs)}, tris {sum(len(o.data.polygons) for o in obs)}, min {[round(x, 3) for x in lo]}, "
          f"max {[round(x, 3) for x in hi]} {'PASS' if good else 'FAIL'}")


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    flags = {a for a in args if a.startswith("--")}
    names = [a for a in args if not a.startswith("--")] or list(BAYS)
    for n in names:
        if n not in BAYS:
            raise SystemExit(f"Unknown bay {n}; choose from {', '.join(BAYS)}")
    if "--reimport" in flags:
        for n in names:
            reimport(n)
        return
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o)
    os.makedirs(OUT, exist_ok=True)
    os.makedirs(PREVIEWS, exist_ok=True)
    cam = studio()
    if "--stack" in flags:
        z = 0
        for n in names:
            ob, _ = build(n)
            ob.location.z = z
            z += BAYS[n][1]
        wide = max(BAYS[n][0] for n in names)
        shoot(cam, os.path.join(PREVIEWS, "_stack.png"), wide, z, res=(720, 1280))
        joint = BAYS[names[0]][1]
        shoot(cam, os.path.join(PREVIEWS, "_stack_joint.png"), max(BAYS[n][0] for n in names[:2]), 2.2, focus=(0, 0, joint), res=(960, 540))
        return
    if "--lineup" in flags:
        lineup(cam, names)
        return
    obs = {}
    for n in names:
        obs[n], ok = build(n)
        obs[n].hide_render = True
        if "--no-export" not in flags:
            export(SOURCES[n], n, os.path.join(OUT, n + ".fbx"))
    if "--no-render" in flags:
        return
    for n, ob in obs.items():
        ob.hide_render = False
        w, h, _ = BAYS[n]
        shoot(cam, os.path.join(PREVIEWS, n + ".png"), w, h)
        if "--angle" in flags:
            shoot(cam, os.path.join(PREVIEWS, n + "_angle.png"), w * 1.1, h, elev=16, azim=-32)
        if "--detail" in flags:
            shoot(cam, os.path.join(PREVIEWS, n + "_detail.png"), 1.3, 1.1, elev=14, azim=-28, focus=(-w / 2 + .45, -.9, h - .35))
        ob.hide_render = True


if __name__ == "__main__":
    main()
