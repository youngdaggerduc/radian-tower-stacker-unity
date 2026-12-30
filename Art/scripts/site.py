"""Radian Tower Stacker: construction-site props and the overhead crane.

blender.exe -b --factory-startup -P Art/scripts/site.py -- [Name ...] [--no-render] [--scene] [--roundtrip NAME ...]

No names = every model. Each model is built from code, checked, exported to Assets/Resources/Models/Site/<Name>.fbx and
previewed in Art/previews/site/. FRONT is Blender -Y, Z up, metres. Exits with code 1 if a check fails.
"""
import bpy, math, os, random, sys
from contextlib import contextmanager
from mathutils import Matrix, Vector, Euler
from mathutils.geometry import tessellate_polygon

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "Resources", "Models", "Site")
PREVIEW = os.path.join(ROOT, "Art", "previews", "site")
SLOTS = {  # preview colour, metallic, roughness
    "Frame": (0xFFE94D, 0.2, 0.45), "Accent": (0x2E6DF6, 0.0, 0.6), "Deck": (0xB8834F, 0.0, 0.8),
    "Steel": (0x9AA7B8, 0.8, 0.42), "DarkMetal": (0x2E3744, 0.6, 0.5), "Rubber": (0x15181D, 0.0, 0.8),
    "Hazard": (0xFFE94D, 0.1, 0.42), "Orange": (0xFF7A00, 0.1, 0.45), "Purple": (0x7B3F98, 0.1, 0.45),
    "White": (0xF3EFE4, 0.0, 0.5), "Glass": (0x0E1722, 0.3, 0.08), "Glow": (0xFFD98A, 0.0, 0.5),
    "Brick": (0xB5452F, 0.0, 0.85), "Concrete": (0x7D858E, 0.0, 0.9), "Fabric": (0xC2A56B, 0.0, 0.95),
    "Skin": (0xD9A27A, 0.0, 0.6), "Ice": (0xBFE4F5, 0.0, 0.12)}
V = Vector
PI = math.pi


# ------------------------------------------------------------------------------------------------------ mesh kernel
class Mesh:
    """Collects closed primitives as triangles with explicit loop normals (soft bevels, crisp edges) and metre UVs."""

    def __init__(self):
        self.v, self.f, self.n, self.uv, self.m, self.prim = [], [], [], [], [], []
        self.stack, self.count = [Matrix()], 0

    @contextmanager
    def at(self, loc=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1), mat=None):
        m = Matrix.LocRotScale(V(loc), Euler([math.radians(a) for a in rot]), V(scale)) if mat is None else mat
        self.stack.append(self.stack[-1] @ m)
        try:
            yield self
        finally:
            self.stack.pop()

    def emit(self, verts, tris, mat, orient="volume"):
        """tris: [(i,j,k), [n,n,n], [uv,uv,uv], mat or None]. orient: 'volume' (closed solid) or a facing vector."""
        if orient == "volume":
            c = sum(verts, V()) / len(verts)
            s = sum((verts[t[0][0]] - c).dot((verts[t[0][1]] - c).cross(verts[t[0][2]] - c)) for t in tris)
        else:
            s = sum((verts[t[0][1]] - verts[t[0][0]]).cross(verts[t[0][2]] - verts[t[0][0]]).dot(V(orient)) for t in tris)
        inv = s < 0
        M = self.stack[-1]
        mirror = M.to_3x3().determinant() < 0
        N = M.to_3x3().inverted().transposed()
        base = len(self.v)
        self.v += [M @ p for p in verts]
        for idx, ns, uvs, fm in tris:
            ns = [(N @ (-n if inv else n)).normalized() for n in ns]
            order = (0, 2, 1) if inv != mirror else (0, 1, 2)
            self.f.append(tuple(base + idx[k] for k in order))
            self.n += [ns[k] for k in order]
            self.uv += [uvs[k] for k in order]
            self.m.append(fm or mat)
            self.prim.append(self.count)
        self.count += 1

    # -- solids
    def box(self, c, s, mat, b=0.015, rot=(0, 0, 0)):
        """Chamfered box; every vertex keeps its main face normal, so the chamfers shade as rounded edges."""
        h = V(s) / 2
        b = min(b, min(h) * 0.6)
        verts, idx, tris = [], {}, []
        for sx in (-1, 1):
            for sy in (-1, 1):
                for sz in (-1, 1):
                    for a in range(3):
                        g = (sx, sy, sz)
                        idx[g, a] = len(verts)
                        verts.append(V([g[k] * (h[k] - (0 if k == a else b)) for k in range(3)]))

        def nrm(g, a):
            n = V((0, 0, 0)); n[a] = g[a]; return n

        def face(keys):
            nn = sum((nrm(*k) for k in keys), V())
            a0 = max(range(3), key=lambda k: abs(nn[k]) + 0.01 * (3 - k))
            u, w = [(1, 2), (0, 2), (0, 1)][a0]
            geo = lambda t: (verts[idx[t[1]]] - verts[idx[t[0]]]).cross(verts[idx[t[2]]] - verts[idx[t[0]]])
            for t in [(keys[0], keys[i], keys[i + 1]) for i in range(1, len(keys) - 1)]:
                if geo(t).length < 1e-10: continue
                if geo(t).dot(nn) < 0: t = (t[0], t[2], t[1])
                tris.append((tuple(idx[k] for k in t), [nrm(*k) for k in t],
                             [(verts[idx[k]][u], verts[idx[k]][w]) for k in t], None))

        for a in range(3):
            p, q = [k for k in range(3) if k != a]
            for s0 in (-1, 1):
                ks = []
                for sp, sq in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                    g = [0, 0, 0]; g[a], g[p], g[q] = s0, sp, sq
                    ks.append((tuple(g), a))
                face(ks)
            if b > 0:
                for sp in (-1, 1):          # edge running along axis a, between faces p and q
                    for sq in (-1, 1):
                        g0 = [0, 0, 0]; g0[a], g0[p], g0[q] = -1, sp, sq
                        g1 = list(g0); g1[a] = 1
                        face([(tuple(g0), p), (tuple(g1), p), (tuple(g1), q), (tuple(g0), q)])
        if b > 0:
            for sx in (-1, 1):
                for sy in (-1, 1):
                    for sz in (-1, 1):
                        face([((sx, sy, sz), 0), ((sx, sy, sz), 1), ((sx, sy, sz), 2)])
        with self.at(c, rot):
            self.emit(verts, tris, mat)

    def grid(self, P, mat, cu=True, cv=False, su=180, sv=40, caps=(True, True), capn=None, orient="volume", rowmat=None):
        """Skin over rows of points. su/sv: smoothing angle around/along. capn: chamfer rows take the cap normal."""
        R, C = len(P), len(P[0])
        P = [[V(p) for p in r] for r in P]
        qi, qj = (R if cv else R - 1), (C if cu else C - 1)
        verts = [p for r in P for p in r]
        at = lambda i, j: (i % R) * C + j % C
        fn = {}
        for i in range(qi):
            for j in range(qj):
                a, b, c, d = (verts[at(i, j)], verts[at(i, j + 1)], verts[at(i + 1, j + 1)], verts[at(i + 1, j)])
                fn[i, j] = (c - a).cross(d - b)
        cosu, cosv = math.cos(math.radians(su)), math.cos(math.radians(sv))
        pole = [max((p - r[0]).length for p in r) < 1e-6 for r in P]

        def near(a, b, lim):
            if a.length < 1e-12 or b.length < 1e-12: return True
            return a.normalized().dot(b.normalized()) >= lim - 1e-6

        def vn(i, j, vi, vj):
            if pole[vi % R] and su >= 60:
                return sum((fn[i, k] for k in range(qj)), V()).normalized()
            base, tot = fn[i, j], V()
            for ii in {vi - 1, vi}:
                for jj in {vj - 1, vj}:
                    ki, kj = (ii % R if cv else ii), (jj % C if cu else jj)
                    if (ki, kj) not in fn: continue
                    if ii != i and not near(base, fn[ki, j], cosv): continue
                    if jj != j and not near(base, fn[i, kj], cosu): continue
                    tot = tot + fn[ki, kj]
            return (tot if tot.length > 1e-12 else base).normalized()

        ulen = []
        for r in P:
            acc = [0.0]
            for j in range(C): acc.append(acc[-1] + (r[(j + 1) % C] - r[j]).length)
            ulen.append(acc)
        vlen = [0.0]
        for i in range(R): vlen.append(vlen[-1] + sum((P[(i + 1) % R][j] - P[i][j]).length for j in range(C)) / C)
        tris = []
        ends = {}
        if capn:
            for vi, ref in ((0, 1), (R - 1, R - 2)):
                n = self._ring_normal(P[vi])
                ends[vi] = n if n.dot(sum(P[vi], V()) / C - sum(P[ref], V()) / C) > 0 else -n
        out = 1
        if capn:                       # cap normals are outward; the skin may be wound inward until emit() orients it
            c = sum(verts, V()) / len(verts)
            out = 1 if sum(fn[i, j].dot(verts[at(i, j)] - c) for i, j in fn) > 0 else -1
        for i in range(qi):
            for j in range(qj):
                q = [(i, j), (i, j + 1), (i + 1, j + 1), (i + 1, j)]
                n = [ends[a] * out if a in ends else vn(i, j, a, b) for a, b in q]
                uv = [(ulen[a % R][b], vlen[a]) for a, b in q]
                for t in ((0, 1, 2), (0, 2, 3)):
                    ids = tuple(at(*q[k]) for k in t)
                    if (verts[ids[1]] - verts[ids[0]]).cross(verts[ids[2]] - verts[ids[0]]).length < 1e-9: continue
                    tris.append((ids, [n[k] for k in t], [uv[k] for k in t], rowmat(i, j) if rowmat else None))
        if not cv and cu:
            for on, vi, ref in ((caps[0], 0, 1), (caps[1], R - 1, R - 2)):
                if not on or pole[vi]: continue
                n = self._ring_normal(P[vi])
                if n.dot(sum(P[vi], V()) / C - sum(P[ref], V()) / C) < 0: n = -n
                n = n * out if capn else n * (1 if self._outward(fn, verts, at) else -1)
                ax = max(range(3), key=lambda k: abs(n[k]))
                u, w = [(1, 2), (0, 2), (0, 1)][ax]
                for t in tessellate_polygon([P[vi]]):
                    t = [int(x) for x in t]
                    g = (P[vi][t[1]] - P[vi][t[0]]).cross(P[vi][t[2]] - P[vi][t[0]])
                    if g.length < 1e-9: continue
                    if g.dot(n) < 0: t = [t[0], t[2], t[1]]
                    tris.append((tuple(at(vi, k) for k in t), [n] * 3, [(P[vi][k][u], P[vi][k][w]) for k in t],
                                 rowmat(min(vi, qi - 1), 0) if rowmat else None))
        self.emit(verts, tris, mat, orient)

    @staticmethod
    def _outward(fn, verts, at):
        c = sum(verts, V()) / len(verts)
        return sum(fn[i, j].dot(verts[at(i, j)] - c) for i, j in fn) > 0

    @staticmethod
    def _ring_normal(r):
        n = V()
        for i in range(len(r)): n += r[i].cross(r[(i + 1) % len(r)])
        return n.normalized()

    def path(self, pts, r, mat, n=8, closed=False, caps=True, sv=75, flat=1.0, rowmat=None, sq=False):
        """Round bar swept along points; r may be a list. flat squashes the section; sq makes it a square bar."""
        pts = [V(p) for p in pts]
        r = list(r) if hasattr(r, "__len__") else [r] * len(pts)
        k = len(pts)
        tan = []
        for i in range(k):
            a = pts[(i - 1) % k] if closed or i else pts[0]
            b = pts[(i + 1) % k] if closed or i < k - 1 else pts[-1]
            t = (pts[i] - a).normalized() + (b - pts[i]).normalized()
            tan.append(t.normalized() if t.length > 1e-6 else (b - a).normalized())
        ref = V((0, 0, 1)) if abs(tan[0].z) < 0.9 else V((1, 0, 0))
        x = tan[0].cross(ref).normalized()
        rows = []
        for i in range(k):
            x = (x - tan[i] * x.dot(tan[i])).normalized()
            y = tan[i].cross(x)
            off = PI / n if sq or n == 4 else 0
            rows.append([pts[i] + (x * math.cos(2 * PI * j / n + off) + y * math.sin(2 * PI * j / n + off) * flat) * r[i]
                         for j in range(n)])
        self.grid(rows, mat, cv=closed, sv=sv, su=30 if sq else 180, caps=(caps, caps), rowmat=rowmat)

    def tube(self, a, b, r, mat, n=8, r2=None, bev=0.0, caps=True, sq=False):
        a, b, r2 = V(a), V(b), r if r2 is None else r2
        if bev:
            d = (b - a).normalized() * bev
            self.path([a, a + d, b - d, b], [r - bev, r, r2, r2 - bev], mat, n, sv=50, caps=caps, sq=sq)
        else:
            self.path([a, b], [r, r2], mat, n, caps=caps, sq=sq)

    def lathe(self, prof, mat, n=16, sv=35, closed=False, mats=None, su=180, caps=(True, True), orient="volume"):
        """Spin (radius, z) points about local Z. mats: one slot per profile segment."""
        rows = [[V((r * math.cos(2 * PI * j / n), r * math.sin(2 * PI * j / n), z)) for j in range(n)] for r, z in prof]
        self.grid(rows, mat, cv=closed, sv=sv, su=su, caps=caps, orient=orient, rowmat=(lambda i, j: mats[i]) if mats else None)

    def ball(self, c, r, mat, n=12, m=7, rot=(0, 0, 0), e=1.0):
        s = lambda x: math.copysign(abs(x) ** e, x)
        with self.at(c, rot, r if hasattr(r, "__len__") else (r, r, r)):
            self.lathe([(s(math.sin(PI * i / m)), -s(math.cos(PI * i / m))) for i in range(m + 1)], mat, n, sv=90)

    def prism(self, poly, y0, y1, mat, b=0.012, corner=None):
        """Extrude an (x, z) polygon along Y with chamfered rims and corners."""
        pts = [V((p[0], p[1])) for p in poly]
        if sum(p.x * q.y - q.x * p.y for p, q in zip(pts, pts[1:] + pts[:1])) < 0: pts.reverse()
        b = min(b, abs(y1 - y0) * 0.35)
        c = b if corner is None else corner
        if c > 0:
            res = []
            for i, p in enumerate(pts):
                a, q = pts[i - 1], pts[(i + 1) % len(pts)]
                d0, d1 = (p - a).normalized(), (q - p).normalized()
                cut = min(c, (p - a).length * 0.35, (q - p).length * 0.35)
                res += [p - d0 * cut, p + d1 * cut] if d0.dot(d1) < math.cos(math.radians(40)) else [p]
            pts = res
        y0, y1 = min(y0, y1), max(y0, y1)
        ring = lambda ps, y: [V((p.x, y, p.y)) for p in ps]
        if b <= 0:
            self.grid([ring(pts, y0), ring(pts, y1)], mat, su=40)
            return
        ins, k = [], b * 0.75
        for i, p in enumerate(pts):
            d0, d1 = (p - pts[i - 1]).normalized(), (pts[(i + 1) % len(pts)] - p).normalized()
            n0, n1 = V((-d0.y, d0.x)), V((-d1.y, d1.x))
            ins.append(p + (n0 + n1) * (k / max(0.35, 1 + n0.dot(n1))))
        self.grid([ring(ins, y0), ring(pts, y0 + b), ring(pts, y1 - b), ring(ins, y1)], mat, su=50, sv=60, capn=True)

    def stripes(self, w, h, mat, pitch=0.3, t=0.008, lean=1.0, y=0.0):
        """Diagonal hazard stripes over a w x h plate in the local XZ plane, facing -Y, standing t proud of y."""
        k = -int((w + h) / pitch) - 2
        while k * pitch < w + h:
            x0 = -w / 2 + k * pitch
            poly = [(x0, -h / 2), (x0 + pitch / 2, -h / 2), (x0 + pitch / 2 + h * lean, h / 2), (x0 + h * lean, h / 2)]
            poly = clip(clip(poly, -w / 2, 1), w / 2, -1)
            if len(poly) > 2 and abs(area(poly)) > 1e-4: self.prism(poly, y - t, y + 0.004, mat, b=0, corner=0)
            k += 1

    def corrugated(self, w, h, mat, pitch=0.25, d=0.04):
        """Trapezoid cladding sheet, w along X, h up from z=0, ribs standing d towards -Y."""
        n = max(1, round(w / pitch)); p = w / n
        xs = [(-w / 2, 0)]
        for i in range(n):
            x = -w / 2 + i * p
            xs += [(x + p * .22, 0), (x + p * .36, -d), (x + p * .72, -d), (x + p * .86, 0)]
        xs.append((w / 2, 0))
        self.grid([[V((x, y, z)) for x, y in xs] for z in (0, h)], mat, cu=False, su=20, orient=(0, -1, 0))


def area(p): return sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(p, p[1:] + p[:1])) / 2


def clip(poly, x, side):
    out = []
    for a, b in zip(poly, poly[1:] + poly[:1]):
        ia, ib = (a[0] - x) * side >= 0, (b[0] - x) * side >= 0
        if ia: out.append(a)
        if ia != ib:
            t = (x - a[0]) / (b[0] - a[0])
            out.append((x, a[1] + (b[1] - a[1]) * t))
    return out


def bend(pts, r=0.1, seg=4):
    """Fillet the corners of a polyline so swept tubes have real bends."""
    pts = [V(p) for p in pts]
    out = [pts[0]]
    for a, p, b in zip(pts, pts[1:], pts[2:]):
        d0, d1 = (a - p), (b - p)
        k = min(r, d0.length * 0.49, d1.length * 0.49)
        s, e = p + d0.normalized() * k, p + d1.normalized() * k
        out += [s * (1 - t) ** 2 + p * 2 * t * (1 - t) + e * t * t for t in [i / seg for i in range(seg + 1)]]
    return out + [pts[-1]]


def arc(cx, cz, r, a0, a1, n):
    return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)), cz + r * math.sin(math.radians(a0 + (a1 - a0) * i / n)))
            for i in range(n + 1)]


def ring(c, rx, ry, n=14, e=2.0, axes=((1, 0, 0), (0, 1, 0))):
    """Superellipse ring of points; e > 2 squares it off."""
    s = lambda x: math.copysign(abs(x) ** (2 / e), x)
    a, b = V(axes[0]), V(axes[1])
    return [V(c) + a * rx * s(math.cos(2 * PI * j / n)) + b * ry * s(math.sin(2 * PI * j / n)) for j in range(n)]


def align(p, d):
    return Matrix.Translation(V(p)) @ V((0, 0, 1)).rotation_difference(V(d)).to_matrix().to_4x4()


# ------------------------------------------------------------------------------------------------------ shared parts
def wheel(g, c, r, w, side, lugs=12, hub="Steel", nuts=6, cut=.06):
    """Tyre with cut tread blocks, dished rim and nuts. Axle along Y; side = -1 puts the dished face to the front."""
    with g.at(mat=align(c, (0, side, 0))):
        h, d = w / 2, r * cut
        prof = [(.56 * r, -.6 * h, 0), (.62 * r, -.95 * h, 0), (.84 * r, -h, 0), (.96 * r, -.88 * h, 1), (r, -.7 * h, 1), (r, -.06 * h, 1),
                (r, .06 * h, 2), (r, .7 * h, 2), (.96 * r, .88 * h, 2), (.84 * r, h, 0), (.62 * r, .95 * h, 0), (.56 * r, .6 * h, 0)]
        n = lugs * 4 if lugs else 20
        rows = []
        for rad, z, kind in prof:
            row = []
            for j in range(n):
                groove = d if lugs and kind and (j + 2 * (kind - 1)) % 4 >= 2 else 0
                a = 2 * PI * (j + (0.25 if j % 2 else 0)) / n
                row.append(V(((rad - groove) * math.cos(a), (rad - groove) * math.sin(a), z)))
            rows.append(row)
        g.grid(rows, "Rubber", su=32 if lugs else 180, sv=34, caps=(True, False))
        k = 16 if r > 0.3 else 14
        g.lathe([(.6 * r, .72 * h), (.57 * r, .78 * h), (.52 * r, .62 * h), (.46 * r, .3 * h), (.26 * r, .34 * h), (.22 * r, .78 * h),
                 (.13 * r, .9 * h), (0, .9 * h)], hub, k, caps=(False, False), orient=(0, 0, 1))
        for i in range(nuts):
            a = 2 * PI * i / nuts
            x, y = .36 * r * math.cos(a), .36 * r * math.sin(a)
            g.tube((x, y, .28 * h), (x, y, .5 * h), .04 * r + .004, "DarkMetal", 5)


def lamp(g, w, h, d=0.14, fins=4):
    """Floodlight head facing -Y, centred on the origin, Glow face at y = -d/2 - 0.004."""
    g.box((0, 0, 0), (w, d, h), "DarkMetal", 0.02)
    g.box((0, -d / 2 + 0.004, 0), (w - .07, 0.016, h - .07), "Glow", 0.004)
    for z in (-1, 1): g.box((0, -d / 2 - .012, z * (h / 2 - .018)), (w, .05, .034), "Steel", 0)
    for x in (-1, 1): g.box((x * (w / 2 - .018), -d / 2 - .012, 0), (.034, .05, h - .07), "Steel", 0)
    for i in range(fins): g.box(((i - (fins - 1) / 2) * w * .8 / fins, d / 2 + .03, 0), (.02, .09, h * .8), "DarkMetal", 0)


def louvres(g, c, w, h, n, mat="DarkMetal", y=-1):
    """Vent slats on a face looking to -Y (y=-1) or +Y."""
    g.box(c, (w, .02, h), mat, .004)
    for i in range(n):
        g.box((c[0], c[1] + y * .018, c[2] + (i - (n - 1) / 2) * h * .86 / n), (w * .92, .035, h * .4 / n), "Steel", 0, (-28 * -y, 0, 0))


# ------------------------------------------------------------------------------------------------------ vehicles
def Truck(g):
    # chassis and running gear
    for y in (-.42, .42): g.box((-.7, y, .9), (7.8, .09, .24), "DarkMetal")
    for x in (-4.3, -1.2, 0.2, 1.6): g.box((x, 0, .9), (.1, .8, .16), "DarkMetal", 0)
    axles = (-3.45, -2.3)
    for x in axles:
        g.tube((x, -.9, .5), (x, .9, .5), .09, "DarkMetal", 8)
        for s in (-1, 1):
            wheel(g, (x, s * 1.03, .5), .5, .3, s, 10, nuts=8, cut=.03)
            g.tube((x, s * .52, .5), (x, s * .82, .5), .485, "Rubber", 14)
            g.prism(arc(x, .5, .61, 25, 155, 9) + arc(x, .5, .58, 155, 25, 9), s * .7, s * 1.2, "DarkMetal", 0, 0)
    g.box((-2.875, 0, 1.07), (2.1, 1.9, .08), "DarkMetal", 0)
    for s in (-1, 1):
        wheel(g, (3.72, s * 1.03, .5), .5, .3, s, 10, nuts=8, cut=.03)
        g.box((-4.12, s * .95, .5), (.03, .5, .62), "Rubber", .005)
    g.tube((3.72, -.9, .5), (3.72, .9, .5), .08, "DarkMetal", 8)
    # box body
    g.box((-1.2, 0, 2.5), (7, 2.44, 2.68), "White", .03)
    for s in (-1, 1):
        g.box((-1.2, s * 1.22, 1.2), (7.04, .09, .16), "DarkMetal", .015)
        g.box((-1.2, s * 1.215, 3.8), (7.04, .08, .11), "Steel", .02)
        for x in (-4.65, 2.25): g.box((x, s * 1.205, 2.5), (.12, .09, 2.6), "Steel", .02)
        g.box((-1.2, s * 1.22, 1.375), (6.82, .03, .13), "Purple", .005)
        g.box((-1.2, s * 1.22, 1.475), (6.82, .024, .05), "Hazard", .005)
        for x in (-4.3, -2.9, -1.2, .5, 1.9): g.box((x, s * 1.265, 1.2), (.12, .02, .05), "Glow", .004)
    for i in range(9): g.box((-4.1 + i * .73, 0, 3.85), (.05, 2.3, .03), "White", .008)
    # rear doors
    for s in (-1, 1):
        g.box((-4.72, s * .59, 2.5), (.05, 1.14, 2.5), "White", .012)
        for y in (.2, .85): g.tube((-4.77, s * y, 1.3), (-4.77, s * y, 3.7), .02, "Steel", 6)
        for z in (1.6, 2.5, 3.4): g.box((-4.75, s * 1.12, z), (.05, .14, .09), "Steel", .01)
        g.box((-4.76, s * .33, 2.1), (.05, .3, .05), "DarkMetal", .008)
        g.box((-4.72, s * .98, .98), (.07, .42, .15), "DarkMetal", .012)
        g.box((-4.757, s * 1.06, .98), (.02, .2, .1), "Orange", .004)
        g.box((-4.757, s * .87, .98), (.02, .13, .1), "Glow", .004)
    g.box((-4.68, 0, .58), (.1, 2.3, .14), "White", .015)                # rear underrun bar
    with g.at((-4.73, 0, .58), (0, 0, -90)): g.stripes(2.24, .13, "Orange", .28, .008)
    for y in (-.6, .6): g.box((-4.62, y, .76), (.07, .08, .32), "DarkMetal", .01)
    # side underrun rails, tanks, boxes
    for s in (-1, 1):
        for z in (.55, .82): g.box((.72, s * 1.17, z), (4.1, .04, .1), "Steel", .012)
        for x in (-1.2, -.1, 1.3, 2.6): g.box((x, s * 1.13, .8), (.06, .05, .66), "DarkMetal", .008)
    g.tube((.1, -.82, .72), (1.5, -.82, .72), .27, "Steel", 16, bev=.03)
    for x in (.4, 1.2): g.tube((x - .03, -.82, .72), (x + .03, -.82, .72), .28, "DarkMetal", 16)
    g.box((1.95, -.82, .74), (.6, .5, .46), "DarkMetal", .02)
    g.tube((.1, .8, .74), (1.3, .8, .74), .2, "Steel", 12, bev=.03)
    # cab shell
    hull = [(2.5, .62)] + arc(3.72, .5, .62, 168.8, 11.2, 9) + [(4.62, .62), (4.72, .8), (4.72, 1.78), (4.6, 2.05), (4.28, 2.92), (4.1, 3.02),
                                                                (2.6, 3.02), (2.5, 2.92)]
    g.prism(hull, -1.2, 1.2, "Hazard", .05)
    g.box((2.42, 0, 1.6), (.2, 1.6, 1.5), "DarkMetal", 0)
    side = [(2.98, 1.94), (4.46, 1.94), (4.17, 2.76), (2.98, 2.76)]
    glass = [(3.03, 1.99), (4.38, 1.99), (4.13, 2.71), (3.03, 2.71)]
    for s in (-1, 1):
        g.prism(side, s * 1.1, s * 1.21, "Rubber", .008)
        g.prism(glass, s * 1.1, s * 1.222, "Glass", .008)
        g.box((2.9, s * 1.2, 2.0), (.018, .02, 1.7), "DarkMetal", 0)
        g.box((4.33, s * 1.2, 1.55), (.018, .02, .75), "DarkMetal", 0)
        g.box((3.615, s * 1.2, 1.19), (1.44, .02, .018), "DarkMetal", 0)
        g.box((3.12, s * 1.215, 1.78), (.24, .04, .05), "DarkMetal", .01)
        g.box((3.6, s * 1.205, 1.375), (2.16, .03, .13), "Purple", .005)
        g.box((2.68, s * 1.1, .42), (.4, .22, .05), "Steel", .01)
        g.box((2.68, s * 1.02, .54), (.36, .1, .26), "DarkMetal", .01)
        lip = arc(3.72, .5, .68, 170, 10, 9) + arc(3.72, .5, .615, 10, 170, 9)
        g.prism(lip, s * 1.12, s * 1.235, "DarkMetal", .01, 0)
        g.path(bend([(4.3, s * 1.15, 2.86), (4.5, s * 1.45, 2.84), (4.5, s * 1.45, 1.98), (4.45, s * 1.15, 1.9)], .08, 3), .018, "DarkMetal", 6)
        g.box((4.5, s * 1.45, 2.42), (.12, .2, .5), "DarkMetal", .03)
        g.box((4.43, s * 1.45, 2.42), (.012, .16, .44), "Glass", .004)
        g.box((4.73, s * .88, .98), (.05, .42, .26), "DarkMetal", .02)
        g.box((4.752, s * .92, .98), (.03, .24, .18), "Glow", .01)
        g.box((4.752, s * .73, .98), (.028, .09, .18), "Orange", .01)
    with g.at((4.44, 0, 2.485), (0, -20.2, 0)):                            # windscreen
        g.box((0, 0, 0), (.05, 2.2, .86), "Rubber", .015)
        g.box((.012, 0, 0), (.05, 2.1, .77), "Glass", .015)
        for y in (-.5, .3): g.tube((.045, y, -.4), (.045, y + .42, -.12), .012, "Rubber", 5)
    g.box((4.72, 0, 1.375), (.03, 2.3, .13), "Purple", .005)
    g.box((4.715, 0, 1.62), (.03, 1.3, .22), "DarkMetal", .008)
    for i in range(3): g.box((4.735, 0, 1.55 + i * .07), (.03, 1.24, .025), "Steel", .005)
    g.box((4.715, 0, .98), (.03, 1.1, .3), "DarkMetal", .008)
    g.box((4.64, 0, .55), (.24, 2.4, .32), "DarkMetal", .05)
    g.box((4.765, 0, .56), (.012, .5, .11), "White", .003)
    g.box((4.36, 0, 2.97), (.26, 2.2, .04), "DarkMetal", .012, (0, 14, 0))   # sun visor
    g.prism([(2.62, 3.0), (3.93, 3.0), (3.9, 3.1), (3.0, 3.68), (2.62, 3.74)], -.98, .98, "Hazard", .05)
    for y in (-.6, 0, .6): g.box((3.92, y, 3.06), (.06, .16, .05), "Glow", .012)
    for y in (-.85, .85):                                                   # beacons
        g.tube((4.02, y, 3.0), (4.02, y, 3.07), .1, "DarkMetal", 12)
        with g.at((4.02, y, 3.07)): g.lathe([(.08, 0), (.08, .1), (.05, .15), (0, .16)], "Orange", 12)


def Forklift(g):
    with g.at(rot=(0, 0, -90)):            # modelled with forks to +X, then turned so they face -Y
        _forklift(g)


def _forklift(g):
    g.box((-.1, 0, .46), (2.0, .56, .4), "DarkMetal", .02)
    for s in (-1, 1):
        wheel(g, (.55, s * .46, .35), .35, .26, s, 10, "White")
        wheel(g, (-.76, s * .45, .28), .28, .2, s, 10, "White")
        g.prism(arc(.55, .35, .47, 5, 178, 10) + arc(.55, .35, .4, 178, 5, 10), s * .3, s * .61, "Hazard", .015, 0)
        g.box((-.13, s * .43, .5), (.5, .32, .3), "Hazard", .03)
        g.box((-.13, s * .56, .4), (.4, .1, .04), "Steel", .008)
    # counterweight and hood
    g.prism([(-1.3, .66), (-.42, .66), (-.42, 1.02), (-.52, 1.1), (-1.08, 1.1), (-1.27, 1.0)], -.56, .56, "Hazard", .05)
    g.prism([(-1.3, .3), (-1.06, .3), (-1.02, .68), (-1.28, .68)], -.54, .54, "DarkMetal", .03)
    with g.at((-1.305, 0, .8), (0, 0, -90)): g.stripes(1.0, .2, "DarkMetal", .22, .008)
    g.box((-.85, 0, 1.105), (.5, .8, .03), "DarkMetal", .008)
    for i in range(5): g.box((-1.02 + i * .085, 0, 1.125), (.03, .7, .02), "Steel", .004)
    g.box((-.86, -.562, .86), (.62, .02, .13), "Purple", .005)
    g.box((-.86, .562, .86), (.62, .02, .13), "Purple", .005)
    g.box((-.05, 0, .66), (.8, .84, .05), "DarkMetal", .01)
    g.prism([(.34, .66), (.7, .66), (.7, 1.0), (.62, 1.13), (.46, 1.16), (.42, .9)], -.46, .46, "Hazard", .035)
    # seat and controls
    g.box((-.38, 0, 1.03), (.5, .5, .2), "Rubber", .05)
    g.box((-.4, 0, .84), (.46, .46, .16), "DarkMetal", .01)
    g.box((-.66, 0, 1.33), (.13, .46, .6), "Rubber", .05, (0, -10, 0))
    g.tube((.5, 0, 1.1), (.27, 0, 1.3), .028, "DarkMetal", 8)
    with g.at((.26, 0, 1.31), (0, -49, 0)):
        g.path([(.17 * math.cos(a * PI / 8), .17 * math.sin(a * PI / 8), 0) for a in range(16)], .018, "Rubber", 6, closed=True)
        g.box((0, 0, -.005), (.3, .035, .015), "DarkMetal", .004)
    for y in (-.24, -.31, -.38):
        g.tube((.44, y, 1.1), (.39, y, 1.27), .009, "Steel", 5)
        g.ball((.39, y, 1.28), .022, "Rubber", 6, 4)
    # roll cage
    cage = "Purple"
    for s in (-1, 1):
        g.path(bend([(-1.02, s * .47, 1.06), (-.92, s * .47, 2.13), (.24, s * .47, 2.13), (.62, s * .47, 1.06)], .14, 4), .036, cage, 8)
    for x in (-.8, .16): g.tube((x, -.47, 2.13), (x, .47, 2.13), .032, cage, 8)
    for i in range(6): g.box((-.32, -.35 + i * .14, 2.135), (.96, .035, .035), cage, .006)
    g.box((-.955, 0, 1.6), (.03, .9, .04), cage, .006)
    for s in (-1, 1):
        with g.at((.3, s * .5, 2.02), (0, 0, 90)): lamp(g, .2, .15, .09, 0)
    g.tube((-.72, 0, 2.15), (-.72, 0, 2.2), .07, "DarkMetal", 10)
    with g.at((-.72, 0, 2.2)): g.lathe([(.055, 0), (.055, .08), (.03, .115), (0, .12)], "Orange", 10)
    # mast
    for s in (-1, 1):
        g.box((.88, s * .32, 1.12), (.14, .06, 2.06), "DarkMetal", .012)
        g.box((.9, s * .25, 1.2), (.1, .055, 2.1), "Steel", .01)
        g.tube((.84, s * .16, .2), (.84, s * .16, 1.3), .038, "DarkMetal", 8)
        g.tube((.84, s * .16, 1.3), (.84, s * .16, 2.12), .024, "Steel", 8)
        g.box((.93, s * .1, 1.35), (.02, .035, 1.7), "Rubber", 0)
        g.tube((.45, s * .32, .62), (.84, s * .32, 1.0), .035, "Steel", 8)
        g.prism([(1.03, .05), (2.12, .05), (2.12, .068), (1.2, .11), (1.09, .17), (1.09, .74), (1.03, .74)], s * .28 - .065, s * .28 + .065, "Steel", .008)
        g.box((1.0, s * .43, 1.08), (.04, .04, .92), "DarkMetal", .008)
    for z in (.3, 1.28, 2.1): g.box((.87, 0, z), (.12, .66, .09), "DarkMetal", .012)
    g.box((.9, 0, 2.23), (.09, .54, .06), "Steel", .01)
    for z in (.26, .64): g.box((1.0, 0, z), (.06, .98, .11), "DarkMetal", .012)
    for z in (.95, 1.52): g.box((1.0, 0, z), (.04, .9, .04), "DarkMetal", .008)
    for i in range(5): g.box((1.0, -.28 + i * .14, 1.23), (.025, .025, .56), "DarkMetal", 0)


# ------------------------------------------------------------------------------------------------------ site buildings
def SiteOffice(g):
    wall, trim = "Purple", "White"
    g.box((0, 0, 1.55), (6.8, 2.84, 2.5), "DarkMetal", 0)
    for rot, w, d in ((0, 6.7, 1.43), (180, 6.7, 1.43), (90, 2.7, 3.42), (-90, 2.7, 3.42)):
        with g.at(rot=(0, 0, rot)):
            with g.at((0, -d, .36)): g.corrugated(w, 2.4, wall, .24, .045)
    for x in (-1, 1):
        for y in (-1, 1):
            g.box((x * 3.41, y * 1.41, 1.55), (.18, .18, 2.62), trim, .02)
            for z in (.3, 2.78): g.box((x * 3.41, y * 1.41, z), (.2, .2, .18), "DarkMetal", .02)
            g.box((x * 3.0, y * 1.1, .1), (.4, .4, .2), "Concrete", .02)
    for y in (-1, 1):
        g.box((0, y * 1.43, .3), (6.66, .13, .19), "DarkMetal", .015)
        g.box((0, y * 1.43, 2.77), (6.66, .13, .16), trim, .015)
        for x in (-1.1, 1.1): g.box((x, y * 1.49, .3), (.36, .025, .1), "Rubber", .004)
    for x in (-1, 1):
        g.box((x * 3.43, 0, .3), (.13, 2.66, .19), "DarkMetal", .015)
        g.box((x * 3.43, 0, 2.77), (.13, 2.66, .16), trim, .015)
    g.box((0, 0, 2.9), (7.1, 3.1, .1), "Hazard", .025)                       # roof trim and deck
    g.box((0, 0, 2.95), (6.9, 2.9, .08), "DarkMetal", .01)
    for i in range(10): g.box((-3.15 + i * .7, 0, 2.995), (.06, 2.86, .03), "Steel", .008)
    g.tube((3.3, -1.55, .3), (3.3, -1.55, 2.84), .035, "Steel", 8)           # downpipe

    def window(x, z, w, h, mull):
        g.box((x, -1.46, z), (w + .16, .12, h + .16), trim, .02)
        g.box((x, -1.525, z), (w, .02, h), "Glow", .003)
        for i in range(1, mull): g.box((x - w / 2 + w * i / mull, -1.533, z), (.05, .035, h + .03), trim, .006)
        g.box((x, -1.535, z + h * .16), (w + .03, .03, .035), trim, .006)
        for i in range(4): g.box((x, -1.538, z + h / 2 - .05 - i * .06), (w - .02, .016, .036), "DarkMetal", 0)   # half-drawn blind
        g.box((x, -1.56, z - h / 2 - .09), (w + .26, .2, .05), "Steel", .012)
        g.box((x, -1.56, z + h / 2 + .11), (w + .26, .22, .04), "Hazard", .01, (12, 0, 0))

    window(-1.95, 1.72, 1.5, 1.0, 2)
    window(.3, 1.72, 1.5, 1.0, 2)
    with g.at(rot=(0, 0, -90)):
        with g.at((0, -1.965, 0)): window(0, 1.78, 1.0, .8, 2)
    # door, canopy and lamp
    g.box((2.4, -1.46, 1.45), (1.16, .12, 2.16), "DarkMetal", .02)
    g.box((2.4, -1.525, 1.44), (.98, .04, 2.04), "White", .012)
    g.box((2.4, -1.55, 1.92), (.52, .02, .62), "DarkMetal", .006)
    g.box((2.4, -1.562, 1.92), (.44, .016, .54), "Glow", .004)
    g.box((2.4, -1.55, .62), (.84, .02, .28), "Steel", .005)
    g.box((2.76, -1.59, 1.38), (.05, .07, .2), "DarkMetal", .012)
    g.box((2.4, -1.72, 2.63), (1.3, .56, .05), "Hazard", .015, (8, 0, 0))
    g.box((2.4, -1.6, 2.56), (.34, .1, .07), "Glow", .015)
    g.box((1.55, -1.5, 1.75), (.34, .03, .42), "Hazard", .006)               # safety notice
    g.prism([(1.44, 1.66), (1.66, 1.66), (1.55, 1.86)], -1.522, -1.5, "DarkMetal", .003)
    # steps with rails
    for i, z in enumerate((.12, .25, .38)):
        g.box((2.4, -2.42 + i * .29, z), (1.2, .32, .05), "Steel", .012)
        g.box((2.4, -2.575 + i * .29, z), (1.2, .03, .06), "Hazard", .006)
    for x in (-1, 1):
        with g.at((2.4 + x * .62, 0, 0), (0, 0, 90)):
            g.prism([(-2.62, 0), (-2.4, 0), (-1.52, .3), (-1.52, .46), (-1.7, .46), (-2.62, .14)], -.02, .02, "DarkMetal", .005)
        g.path(bend([(2.4 + x * .62, -2.5, .05), (2.4 + x * .62, -2.5, 1.05), (2.4 + x * .62, -1.62, 1.42), (2.4 + x * .62, -1.5, 1.42)], .12, 3), .026, "Hazard", 8)
        g.tube((2.4 + x * .62, -2.5, .58), (2.4 + x * .62, -1.55, .95), .02, "Hazard", 6)
    # roof plant
    g.box((-2.3, -.6, 3.32), (1.05, .8, .6), "White", .035)
    for x in (-1, 1): g.box((-2.3 + x * .38, -.6, 3.0), (.1, .7, .08), "DarkMetal", .01)
    with g.at((-2.45, -1.0, 3.32), (90, 0, 0)):
        g.lathe([(.23, -.01), (.25, .012), (.23, .025), (.2, .012)], "DarkMetal", 18, closed=True)
        g.lathe([(0, .004), (.22, .004), (.22, -.01), (0, -.01)], "Rubber", 18)
        for a in range(4): g.box((0, 0, .012), (.42, .03, .01), "Steel", 0, (0, 0, 45 * a))
    louvres(g, (-1.99, -1.0, 3.32), .28, .42, 5)
    g.path(bend([(-1.78, -.6, 3.25), (-1.45, -.6, 3.25), (-1.45, -.6, 2.95)], .1, 3), .035, "Steel", 8)
    g.tube((1.2, .3, 2.95), (1.2, .3, 3.25), .09, "Steel", 12)
    with g.at((1.2, .3, 3.22)): g.lathe([(.17, 0), (.17, .04), (.05, .12), (0, .13)], "Steel", 12)
    g.tube((3.1, 1.0, 2.9), (3.1, 1.0, 4.1), .018, "Steel", 6)
    for i in range(4): g.tube((3.1 - .28 + i * .05, 1.0, 3.6 + i * .13), (3.1 + .28 - i * .05, 1.0, 3.6 + i * .13), .01, "Steel", 5)


def SiteSign(g):
    F = -.3                                                                # sheet front plane is y = -0.36
    g.box((0, F, 6), (11.6, .12, 3.4), "DarkMetal", .02)
    for z in (4.21, 7.79): g.box((0, F, z), (12, .2, .16), "Hazard", .025)
    for x in (-5.91, 5.91): g.box((x, F, 6), (.18, .2, 3.46), "Hazard", .025)
    for z in (4.08, 7.92):
        g.box((0, F - .02, z), (11.9, .13, .1), "Steel", .012)
        g.box((0, F - .08, z), (11.7, .06, .085), "Glow", .012)
    for x in range(-5, 6): g.box((x + (.0), F + .1, 6), (.08, .1, 3.3), "Steel", 0)
    for z in (4.9, 7.1): g.box((0, -.12, z), (11.4, .1, .12), "Steel", .012)
    for x in (-5, 5):
        g.tube((x, 0, .05), (x, 0, 8.2), .15, "Steel", 14, bev=.02)
        for z in (2.6, 4.9, 7.1):
            g.tube((x, 0, z - .1), (x, 0, z + .1), .19, "DarkMetal", 14, bev=.015)
            for a in (-1, 1): g.tube((x + a * .17, -.13, z), (x + a * .17, -.24, z), .022, "Steel", 6)
        g.tube((x, 1.9, .3), (x, .06, 5.6), .085, "Steel", 10)              # raking props with ballast
        g.tube((x, .1, 2.6), (x, 1.1, 2.6), .06, "Steel", 8)
        g.tube((x, 0, .55), (x, 1.8, .45), .06, "Steel", 8)
        g.box((x, 0, .2), (1.1, 1.1, .4), "Concrete", .04)
        g.box((x, 1.95, .25), (1.2, .9, .5), "Concrete", .04)
        with g.at((x, -.55, .2)): g.stripes(1.0, .28, "Hazard", .3, .008)
        g.tube((x, 0, .4), (x, 0, .46), .3, "Steel", 14, bev=.01)
        for a in (45, 135): g.box((x, 0, .56), (.5, .03, .24), "Steel", 0, (0, 0, a))
    g.tube((-5, 0, 2.6), (5, 0, 2.6), .075, "Steel", 10)                    # bracing between the posts
    g.tube((-5, .1, .75), (0, .1, 2.6), .055, "Orange", 8)
    g.tube((5, .1, .75), (0, .1, 2.6), .055, "Orange", 8)
    g.tube((-5, -.05, 3.98), (0, -.05, 2.6), .055, "Orange", 8)
    g.tube((5, -.05, 3.98), (0, -.05, 2.6), .055, "Orange", 8)
    g.tube((-.14, .02, 2.6), (.14, .02, 2.6), .14, "DarkMetal", 12, bev=.02)
    for x in (-4.3, -1.45, 1.45, 4.3):                                      # gantry lamps above the face
        g.path(bend([(x, F, 7.85), (x, F, 8.12), (x, F - .75, 8.12), (x, F - .85, 8.02)], .12, 3), .028, "DarkMetal", 6)
        with g.at((x, F - .86, 7.99), (52, 0, 0)):
            g.box((0, .02, .0), (.62, .1, .16), "DarkMetal", .03)
            g.box((0, -.032, 0), (.54, .014, .1), "Glow", .004)


def LightTower(g):
    # trailer
    for y in (-.42, .42): g.box((0, y, .52), (2.1, .08, .12), "DarkMetal", .012)
    for x in (-.95, 0, .95): g.box((x, 0, .52), (.08, .9, .1), "DarkMetal", .01)
    g.tube((-.1, -.72, .36), (-.1, .72, .36), .04, "Steel", 8)
    for s in (-1, 1):
        wheel(g, (-.1, s * .76, .36), .36, .2, s, 8, "White", 5)
        g.prism(arc(-.1, .36, .49, 8, 172, 9) + arc(-.1, .36, .45, 172, 8, 9), s * .62, s * .9, "DarkMetal", .008, 0)
    g.tube((1.0, -.35, .52), (1.85, 0, .5), .04, "DarkMetal", 8)
    g.tube((1.0, .35, .52), (1.85, 0, .5), .04, "DarkMetal", 8)
    g.tube((1.8, 0, .5), (2.1, 0, .5), .05, "Steel", 10, bev=.01)
    g.tube((1.7, 0, .06), (1.7, 0, .85), .032, "Steel", 8)
    with g.at((1.7, 0, .09), (90, 0, 0)): g.lathe([(0, -.04), (.09, -.04), (.09, .04), (0, .04)], "Rubber", 12)
    # generator housing
    g.prism([(-.98, .58), (.5, .58), (.5, 1.38), (.36, 1.5), (-.84, 1.5), (-.98, 1.38)], -.5, .5, "Hazard", .035)
    louvres(g, (-.62, -.505, 1.05), .5, .5, 6)
    g.box((.08, -.503, 1.08), (.7, .02, .6), "Hazard", .008)
    g.box((.36, -.525, 1.08), (.04, .03, .14), "DarkMetal", .008)
    with g.at((-.24, -.5, .67)): g.stripes(1.4, .12, "DarkMetal", .2, .012)
    g.box((-.05, -.515, 1.25), (.3, .012, .16), "Purple", .003)
    g.tube((-.7, .25, 1.45), (-.7, .25, 1.75), .035, "Steel", 8)
    g.tube((-.7, .25, 1.72), (-.62, .25, 1.82), .035, "Steel", 8)
    # outriggers
    for sx in (-1, 1):
        for sy in (-1, 1):
            p = V((sx * .95, sy * 1.12, 0))
            g.box((sx * .95, sy * .76, .52), (.07, .74, .07), "Steel", 0)
            g.tube(p + V((0, 0, .06)), p + V((0, 0, .85)), .035, "Steel", 6)
            g.tube(p + V((0, 0, .35)), p + V((0, 0, .7)), .05, "Orange", 7)
            g.tube(p, p + V((0, 0, .05)), .15, "DarkMetal", 12, bev=.01)
            g.box(p + V((.06 * sx, 0, .87)), (.18, .025, .025), "DarkMetal", .004)
    # mast
    mx = .72
    g.box((mx, 0, .85), (.3, .34, .7), "DarkMetal", .02)
    for z0, z1, w, m in ((.6, 2.6, .2, "Steel"), (2.5, 4.3, .16, "Steel"), (4.2, 5.8, .12, "Steel"), (5.7, 7.25, .085, "Steel")):
        g.box((mx, 0, (z0 + z1) / 2), (w, w, z1 - z0), m, .015)
        if z0 > 1: g.box((mx, 0, z0 + .08), (w + .09, w + .09, .14), "Orange", .015)
    g.tube((.5, 0, 1.45), (mx, 0, 2.35), .035, "DarkMetal", 8)
    g.tube((mx + .2, -.1, 1.3), (mx + .2, .1, 1.3), .09, "Steel", 12)       # winch
    g.box((mx + .16, 0, 1.3), (.14, .26, .14), "DarkMetal", .015)
    g.path(bend([(mx + .23, .12, 1.3), (mx + .23, .22, 1.3), (mx + .23, .22, 1.52)], .03, 2), .014, "Rubber", 6)
    g.tube((mx + .11, 0, 1.35), (mx + .055, 0, 5.75), .008, "DarkMetal", 4)
    pts = [(mx - .13 + .035 * math.cos(i * 1.6), .09 + .035 * math.sin(i * 1.6), 1.4 + i * .17) for i in range(32)]
    g.path(pts, .012, "Rubber", 4)                                          # coiled supply cable
    # heads: centred on the mast, four faces aimed 32 degrees down to the front
    g.box((mx, 0, 6.78), (1.5, .07, .07), "Steel", .012)
    g.box((mx, 0, 7.28), (1.5, .07, .07), "Steel", .012)
    for z in (6.78, 7.28):
        for sx in (-1, 1):
            x = mx + sx * .42
            for e in (-1, 1): g.box((x + e * .37, -.12, z + .01), (.02, .3, .07), "Steel", 0)
            with g.at((x, -.22, z + .02), (32, 0, 0)): lamp(g, .7, .44, .16, 4)


def Fence(g):
    r, x1, h = .024, 3.92, 2.4
    for x in (0, x1): g.tube((x, 0, .03), (x, 0, h), r, "Steel", 8, bev=.006)
    for z in (.24, 2.36): g.tube((0, 0, z), (x1, 0, z), r, "Steel", 8)
    g.tube((0, 0, 1.3), (x1, 0, 1.3), .016, "Steel", 6)
    for i in range(1, 20): g.tube((i * x1 / 20, -.012, .24), (i * x1 / 20, -.012, 2.36), .0065, "Steel", 4, caps=False)
    for z in (.5, .77, 1.04, 1.56, 1.83, 2.1): g.tube((0, .0, z), (x1, 0, z), .0065, "Steel", 4, caps=False)
    g.box((-.04, 0, .07), (.24, .72, .14), "Orange", .025)                   # one foot and clamp pair per joint (left side)
    g.box((-.04, 0, .155), (.2, .24, .05), "DarkMetal", .012)
    for z in (.8, 1.9):
        g.box((-.04, 0, z), (.17, .075, .07), "Hazard", .015)
        g.tube((-.04, -.065, z), (-.04, .065, z), .016, "DarkMetal", 6)


def SlabPad(g):
    for ix in range(3):                                                     # pours meet in chamfered joints
        for iy in range(2):
            g.box(((ix - 1) * 4.95, (iy - .5) * 4.425, -.2), (4.95, 4.425, .4), "Concrete", .025)
    for s in (-1, 1):
        g.box((0, s * 4.4475, -.21), (14.98, .045, .3), "Deck", .008)
        for x in range(-7, 8): g.box((x, s * 4.485, -.22), (.07, .03, .36), "Steel", .006)
        g.box((s * 7.4475, 0, -.21), (.045, 8.85, .3), "Deck", .008)
        for y in range(-4, 5): g.box((s * 7.485, y, -.22), (.03, .07, .36), "Steel", .006)
    t = .008
    for s in (-1, 1):                                                       # painted working-area outline
        g.box((0, s * 3.0, 0), (12.2, .1, t), "Hazard", 0)
        g.box((s * 6.05, 0, 0), (.1, 5.9, t), "Hazard", 0)
    with g.at((0, -3.68, 0), (-90, 0, 0)): g.stripes(12.2, .55, "Hazard", .9, t / 2)
    for x in (-6.75, 6.75):
        for y in (-3.9, 0, 3.9):
            g.box((x, y, .008), (.5, .5, .026), "Steel", .006)
            for a in (-1, 1):
                for c in (-1, 1): g.tube((x + a * .17, y + c * .17, .02), (x + a * .17, y + c * .17, .05), .03, "DarkMetal", 6)


# ------------------------------------------------------------------------------------------------------ mixer
MIX = dict(loc=(0, 0, 1.28), tilt=38)


def Mixer_Body(g):
    P = V(MIX["loc"])
    for s in (-1, 1):                                                       # A-frames
        g.path(bend([(-.62, s * .5, .3), (-.1, s * .74, 1.27), (.1, s * .74, 1.27), (.68, s * .56, .03)], .1, 3), .04, "DarkMetal", 8)
        g.tube((-.42, s * .6, .68), (.42, s * .63, .6), .026, "DarkMetal", 8)
        g.tube((0, s * .62, 1.28), (0, s * .84, 1.28), .085, "Steel", 14, bev=.012)
        g.box((.69, s * .56, .025), (.22, .16, .05), "Steel", .01)
        wheel(g, (-.62, s * .62, .27), .27, .13, s, 9, "Hazard", 5)
    g.tube((-.62, -.62, .27), (-.62, .62, .27), .035, "Steel", 8)
    g.tube((-.62, -.5, .32), (-.62, .5, .32), .045, "DarkMetal", 8)
    g.tube((.64, -.55, .12), (.64, .55, .12), .035, "DarkMetal", 8)
    with g.at(P, (0, MIX["tilt"], 0)):                                      # yoke that carries the drum, tilted with it
        g.path(bend([(0, -.74, 0), (0, -.68, -.3), (0, -.42, -.8), (0, .42, -.8), (0, .68, -.3), (0, .74, 0)], .18, 4), .05, "Hazard", 8)
        g.tube((0, 0, -.88), (0, 0, -.62), .12, "DarkMetal", 14, bev=.02)
        g.box((0, 0, -.95), (.34, .4, .22), "Orange", .03)                  # motor behind the drum
        for i in range(4): g.box((-.05 + i * .06, 0, -1.07), (.025, .3, .03), "DarkMetal", 0)
    g.box((-.5, -.3, .62), (.36, .3, .34), "Orange", .03)                    # control box
    louvres(g, (-.5, -.452, .6), .22, .18, 3)
    g.path(bend([(-.6, -.2, .75), (-.85, -.05, .9), (-.72, 0, .62), (-.62, 0, .55)], .08, 3), .014, "Rubber", 5)
    with g.at((0, -.88, 1.28), (90, 0, 0)):                                 # tilt handwheel, facing front
        g.path([(.27 * math.cos(a * PI / 10), .27 * math.sin(a * PI / 10), 0) for a in range(20)], .022, "Hazard", 6, closed=True)
        for a in range(3): g.tube((-.26 * math.cos(a * PI / 3), -.26 * math.sin(a * PI / 3), 0), (.26 * math.cos(a * PI / 3), .26 * math.sin(a * PI / 3), 0), .013, "Steel", 5)
        g.tube((0, 0, -.05), (0, 0, .04), .05, "DarkMetal", 10, bev=.008)


def Mixer_Drum(g):
    o, h = "Orange", "Hazard"
    prof = [(0, -.6), (.28, -.6), (.36, -.56), (.55, -.2), (.57, -.14), (.57, .06), (.55, .12), (.36, .58), (.36, .64), (.33, .64), (.33, .58),
            (.52, .1), (.52, -.16), (.3, -.5), (0, -.5)]
    g.lathe(prof, o, 24, mats=[o, o, o, o, "White", o, h, h, "DarkMetal", "Steel", "Steel", "Steel", "Steel", "Steel"])
    rows = []                                                               # ring gear with steep-flanked teeth
    for z in (-.075, -.005):
        rows.append([V((q * math.cos(a), q * math.sin(a), z)) for k in range(26) for q, f in ((.572, .0), (.572, .42), (.605, .52), (.605, .9))
                     for a in [2 * PI * (k + f) / 26]])
    g.grid(rows, "DarkMetal", su=30)
    with g.at((0, 0, .61)): g.lathe([(.335, -.03), (.385, -.03), (.395, 0), (.385, .035), (.335, .035)], "DarkMetal", 24, closed=True)
    for k in range(3):                                                      # paddles, and strakes outside so the spin reads
        with g.at(rot=(0, 0, 120 * k)):
            g.box((.34, 0, .08), (.17, .03, .5), "Steel", .006, (0, -14, 24))
            g.box((.468, 0, .34), (.03, .06, .46), "DarkMetal", .008, (0, -22.5, 0))
            g.box((.47, 0, -.38), (.03, .06, .36), "DarkMetal", .008, (0, 27.8, 0))
    g.ball((0, 0, -.3), (.42, .42, .17), "Concrete", 16, 6)


# ------------------------------------------------------------------------------------------------------ worker
NECK = (0, .045, 1.5)
TORSO = [(.8, .165, .125, 0), (.88, .182, .135, 0), (.96, .182, .135, .002), (1.06, .176, .13, .008), (1.2, .2, .145, .018), (1.32, .218, .152, .03),
         (1.4, .212, .142, .036), (1.455, .165, .115, .04), (1.49, .1, .09, .044)]


def torso(z, grow=0.0):
    for a, b in zip(TORSO, TORSO[1:]):
        if a[0] <= z <= b[0]:
            t = (z - a[0]) / (b[0] - a[0])
            return [a[k] + (b[k] - a[k]) * t + (grow if k in (1, 2) else 0) for k in range(4)]
    raise ValueError(z)


def torso_ring(z, grow=0.0, n=20):
    _, rx, ry, cy = torso(z, grow)
    return ring((0, cy, z), rx, ry, n, 2.6)


def torso_strip(g, x0, x1, zs, grow, back, mat):
    """Vertical tape that hugs the torso front (or back) between x0 and x1."""
    def pt(x, z, e):
        _, rx, ry, cy = torso(z, e)
        y = ry * max(0.0, 1 - (abs(x) / rx) ** 2.6) ** (1 / 2.6)
        return V((x, cy + (y if back else -y), z))
    g.grid([[pt(x0, z, grow), pt(x1, z, grow), pt(x1, z, grow - .02), pt(x0, z, grow - .02)] for z in zs], mat, su=30, sv=60)


def glove(g, p, d, side):
    with g.at(mat=align(p, d)):
        g.lathe([(.038, -.05), (.05, -.045), (.052, 0), (.045, .012)], "Orange", 10)
        g.ball((0, 0, .055), (.036, .05, .062), "Rubber", 10, 6)
        g.ball((side * .012, 0, .115), (.03, .046, .05), "Rubber", 8, 5)
        g.ball((side * .015, -.05, .055), (.018, .02, .045), "Rubber", 6, 4, (25, 0, 0))


def Worker_Body(g):
    # boots and trousers; weight on the figure's right leg, the other foot a little forward
    legs = [(-1, [(-.095, 0, .9), (-.12, -.005, .7), (-.125, -.015, .5), (-.13, .02, .28), (-.135, .035, .16)], (-.14, .02)),
            (1, [(.095, 0, .9), (.13, -.04, .7), (.155, -.075, .5), (.175, -.06, .28), (.185, -.05, .16)], (.19, -.065))]
    for s, pts, (fx, fy) in legs:
        g.path(pts, [.105, .1, .083, .082, .09], "Fabric", 12)
        g.ball(V(pts[2]) + V((0, -.05, 0)), (.06, .05, .08), "Rubber", 14, 6)     # knee pads
        with g.at((fx, fy, 0), (0, 0, s * 9)):
            g.path([(0, .01, .08), (0, .012, .2)], [.068, .064], "Rubber", 12)
            g.grid([ring((0, y, z), w, h, 12, 2.6, ((1, 0, 0), (0, 0, 1))) for y, z, w, h in
                    ((.095, .075, .035, .045), (.075, .08, .062, .06), (0, .085, .068, .075), (-.08, .075, .07, .058), (-.15, .065, .068, .045), (-.185, .06, .042, .028))],
                   "Rubber", sv=80)
            sole = [(.05, .09), (.066, .04), (.06, -.04), (.074, -.12), (.055, -.19), (0, -.205)]
            with g.at(rot=(-90, 0, 0)):
                g.prism([(x, y) for x, y in sole] + [(-x, y) for x, y in sole[-2::-1]], -.035, 0, "DarkMetal", .008, 0)
    g.grid([torso_ring(z) for z in (.8, .84, .9, .96)], "Fabric", sv=80)
    # shirt collar, vest and tape
    g.grid([torso_ring(z, .012) for z in (.93, .96, 1.06, 1.2, 1.32, 1.4, 1.455, 1.48)], "Orange", sv=80)
    g.path([(0, .04, 1.44), (0, .043, 1.5), (0, .044, 1.525)], [.098, .078, .07], "Accent", 14)
    for z in (1.03, 1.15): g.grid([torso_ring(zz, e) for zz, e in ((z, .006), (z, .018), (z + .03, .018), (z + .03, .006))], "Glow", sv=30, caps=(0, 0), cv=True)
    for x in (-.125, .095):
        for back in (False, True): torso_strip(g, x, x + .03, (1.17, 1.24, 1.32, 1.4, 1.44), .018, back, "Glow")
    torso_strip(g, -.009, .009, (.94, 1.06, 1.2, 1.32, 1.4, 1.45), .017, False, "DarkMetal")
    # tool belt
    g.grid([torso_ring(z, e) for z, e in ((.9, .0), (.9, .02), (.945, .02), (.945, .0))], "Rubber", sv=30, caps=(0, 0), cv=True)
    g.box((0, -.158, .922), (.06, .02, .05), "Steel", .006)
    g.box((.2, -.045, .86), (.07, .13, .15), "Rubber", .02)
    g.box((-.196, .06, .865), (.06, .12, .13), "Rubber", .018)
    g.tube((.215, -.06, .82), (.215, -.06, 1.0), .012, "Deck", 6)
    g.box((.215, -.06, 1.01), (.03, .11, .035), "Steel", .006)
    # figure's right arm: hand on hip.  left arm: holding a clipboard
    arms = [(-1, [(-.11, .035, 1.385), (-.18, .036, 1.39), (-.24, .042, 1.355), (-.34, .075, 1.27), (-.43, .1, 1.165)], [(-.43, .1, 1.165), (-.36, .03, 1.09), (-.265, -.045, 1.02)]),
            (1, [(.11, .035, 1.385), (.18, .036, 1.39), (.24, .042, 1.355), (.285, .055, 1.26), (.315, .06, 1.13)], [(.315, .06, 1.13), (.315, -.03, 1.05), (.31, -.13, .985)])]
    for s, up, low in arms:
        g.path(up, [.05, .07, .078, .066, .06], "Accent", 12)
        g.ball(up[-1], .06, "Accent", 12, 6)
        a, b = V(low[0]), V(low[1])
        g.path([a, a.lerp(b, .5), a.lerp(b, .62)], [.058, .06, .056], "Accent", 12)
        g.path([a.lerp(b, .4)] + low[1:], [.046, .045, .036], "Skin", 10)
        glove(g, low[2], V((.35, -.5, -.55)) if s < 0 else V((0, -.85, -.3)), s)
    with g.at((.27, -.29, 1.015), (-122, 0, 0)):                            # clipboard resting on the hand, paper up
        g.box((0, 0, -.03), (.23, .012, .31), "Deck", .004)
        g.box((0, -.009, -.02), (.2, .008, .27), "White", .002)
        g.box((0, -.016, -.175), (.09, .02, .035), "Steel", .005)


def Worker_Head(g):
    g.path([(0, 0, -.05), (0, -.002, .04), (0, -.005, .1)], [.056, .052, .055], "Skin", 12)
    rows = [(.028, .03, .035, -.045), (.04, .05, .055, -.035), (.07, .072, .083, -.024), (.11, .086, .1, -.016), (.16, .094, .108, -.01), (.21, .096, .11, -.006),
            (.26, .088, .102, -.004)]
    g.grid([ring((0, cy, z), rx, ry, 16, 2.3) for z, rx, ry, cy in rows], "Skin", sv=80)
    g.ball((0, -.128, .145), (.018, .022, .024), "Skin", 8, 5)
    for s in (-1, 1):
        g.ball((s * .096, .0, .15), (.014, .024, .032), "Skin", 8, 5)
        g.ball((s * .037, -.108, .172), (.0115, .008, .016), "Rubber", 8, 5)
        g.path([(s * .017, -.118, .203), (s * .037, -.117, .209), (s * .057, -.106, .202)], .006, "Rubber", 5)
    g.path([(-.032, -.112, .102), (-.016, -.119, .093), (0, -.121, .09), (.016, -.119, .093), (.032, -.112, .102)], .0045, "Rubber", 5)
    g.grid([ring((0, cy, z), rx, ry, 14, 2.4) for z, rx, ry, cy in ((.09, .07, .05, .055), (.12, .088, .075, .045), (.2, .1, .092, .022), (.25, .097, .09, .02))], "Rubber", sv=80)
    with g.at((0, 0, .215), (4, 0, 0)):                                      # hard hat
        with g.at(scale=(.94, 1.12, 1)):
            g.lathe([(.128, -.006), (.142, -.004), (.142, .008), (.124, .016), (.12, .06), (.103, .105), (.066, .137), (0, .15)], "Hazard", 20, sv=50)
        g.grid([[V((x, y, z + dz)) for x, y in ((-.095, -.08), (-.085, -.165), (-.045, -.195), (0, -.203), (.045, -.195), (.085, -.165), (.095, -.08))]
                for dz, z in ((0, -.008), (.013, -.008))], "Hazard", su=60)
        for x, h in ((0, .012), (-.045, .008), (.045, .008)):
            pts = [(x, -.132 * math.cos(a) * (1 - abs(x) * 2), .04 + (.112 - abs(x) * .35) * math.sin(a)) for a in [PI * i / 8 for i in range(9)]]
            g.path(pts, .012 + h * .3, "Hazard", 6)
        g.box((0, -.147, .045), (.062, .022, .045), "Purple", .006, (-12, 0, 0))


# ------------------------------------------------------------------------------------------------------ clutter
def Cone(g):
    g.box((0, 0, .035), (.62, .62, .07), "Rubber", .025)
    g.lathe([(.25, .05), (.25, .09), (.225, .1), (.187, .3), (.193, .302), (.148, .5), (.141, .5), (.12, .6), (.125, .602), (.098, .71), (.092, .71),
             (.055, .88), (.045, .91), (.03, .91), (.025, .86), (0, .86)], "Orange", 20, sv=30,
            mats=["Orange"] * 3 + ["White"] * 3 + ["Orange"] + ["White"] * 3 + ["Orange"] * 3 + ["Rubber"] * 2)


def BrickPallet(g):
    rnd = random.Random(4)
    for y in (-.42, 0, .42):
        g.box((0, y, .015), (1.24, .1, .03), "Deck", .004)
        for x in (-.56, 0, .56): g.box((x, y, .075), (.12, .1, .09), "Deck", .004)
    for x in (-.56, 0, .56): g.box((x, 0, .13), (.12, .96, .022), "Deck", 0)
    for i in range(7): g.box((0, -.435 + i * .145, .152), (1.24, .115, .024), "Deck", .004)
    L, W, H = .29, .143, .098
    z0 = .164
    g.box((0, 0, z0 + 3 * H), (.88, .6, 6 * H - .02), "Brick", 0)
    for layer in range(7):
        z = z0 + (layer + .5) * H
        cells = [((i - 1.5) * L, (k - 2.5) * W, 0) for i in range(4) for k in range(6)] if layer % 2 == 0 else \
                [((i - 3.5) * L / 2 * 1.0, (k - 1) * L * .985, 90) for i in range(8) for k in range(3)]
        for x, y, r in cells:
            edge = abs(x) > .42 or abs(y) > .27
            if layer == 6 and (x > .1 or (x > -.2 and y > .1)): continue      # part-used top course
            if layer == 5 and x > .4 and y < -.2: continue
            if layer < 5 and not edge: continue
            b = .009 if (y < -.27 or abs(x) > .42 or layer > 4) else 0
            g.box((x + rnd.uniform(-.004, .004), y + rnd.uniform(-.004, .004), z), (L - .008, W - .008, H - .006), "Brick", b, (0, 0, r + rnd.uniform(-1.2, 1.2)))
    for x in (-.32, .32):
        top = z0 + (7 if x < 0 else 6) * H + .004
        g.box((x, -.448, (top + .14) / 2), (.03, .008, top - .14), "Steel", 0)
        g.box((x, .448, (top + .14) / 2), (.03, .008, top - .14), "Steel", 0)
        g.box((x, 0, top), (.03, .9, .008), "Steel", 0)
    g.box((.86, -.3, H / 2), (L, W, H), "Brick", .008, (0, 0, 25))


def TubeRack(g):
    rnd = random.Random(2)
    for x in (-1.55, 1.55):
        g.box((x, 0, .14), (.12, 1.5, .1), "Hazard", .012)
        for y in (-.68, .68):
            g.box((x, y, .56), (.1, .09, .92), "Hazard", .012)
            g.box((x, y, .045), (.24, .2, .09), "DarkMetal", .012)
            g.box((x, y, 1.03), (.13, .12, .04), "Orange", .01)
            s = -1 if y < 0 else 1
            with g.at((x, 0, 0), (0, 0, 90)): g.prism([(s * .635, .19), (s * .45, .19), (s * .635, .4)], -.02, .02, "Hazard", 0, 0)
    for y in (-.68, .68): g.box((0, y, .14), (3.0, .07, .08), "Hazard", .01)
    r = .06
    z = .19 + r
    for layer in range(6):
        n = 10 - layer % 2
        if layer == 5: n = 6
        for i in range(n):
            y = (i - (n - 1) / 2) * r * 2.06
            L = rnd.uniform(4.25, 4.75) / 2
            o = rnd.uniform(-.12, .12)
            m = "Steel" if rnd.random() < .82 else rnd.choice(["Hazard", "Orange"])
            tube_open(g, o - L, o + L, y, z, r, m)
        z += r * 1.76


def tube_open(g, x0, x1, y, z, r, mat, n=8):
    """Hollow-ended scaffold tube along X: an outside skin with short dark bores."""
    with g.at((x0, y, z), (0, 90, 0)):
        L = x1 - x0
        prof = [(0, .05), (r * .72, .05), (r * .72, 0), (r, 0), (r, L), (r * .72, L), (r * .72, L - .05), (0, L - .05)]
        g.lathe(prof, mat, n, mats=["Rubber", "Rubber", mat, mat, mat, "Rubber", "Rubber"])


def Sandbags(g):
    rnd = random.Random(9)

    def bag(x, y, z, a, s=1.0):
        L, W, H = .36 * s, .215 * s, .115
        with g.at((x, y, z + .022), (rnd.uniform(-3, 3), rnd.uniform(-4, 4), a)):
            rows = []
            for u, w, h in ((-1.08, .5, .1), (-1.0, .56, .16), (-.86, .84, .72), (-.5, 1.0, 1.0), (0, .96, .93), (.5, 1.0, 1.02), (.86, .84, .74), (1.0, .56, .16), (1.08, .5, .1)):
                k = rnd.uniform(.95, 1.05)
                row = ring((u * L, 0, 0), W * w * k, H * h * k, 12, 2.7, ((0, 1, 0), (0, 0, 1)))
                for p in row:
                    p.z = max(p.z, -.098) + .012 * math.sin(p.y * 23 + u * 5 + x * 7)
                rows.append(row)
            g.grid(rows, "Fabric", sv=80)

    for i in range(4): bag(-1.08 + i * .72, rnd.uniform(-.03, .03), .1, rnd.uniform(-6, 6))
    for i in range(3): bag(-.72 + i * .72, rnd.uniform(-.03, .03), .3, rnd.uniform(-7, 7))
    for i in range(2): bag(-.4 + i * .72, rnd.uniform(-.02, .02), .5, rnd.uniform(-9, 9))
    bag(.95, -.46, .1, 28)


def Barrier(g):
    w = 2.1
    for x in (-.82, .82):
        for s in (-1, 1): g.box((x, s * .15, .53), (.07, .045, 1.05), "DarkMetal", .008, (s * 15.5, 0, 0))
        g.box((x, 0, .16), (.05, .5, .05), "DarkMetal", .008)
        for s in (-1, 1): g.box((x, s * .29, .025), (.16, .14, .05), "Rubber", .012)
        g.tube((x, 0, 1.02), (x, 0, 1.12), .035, "DarkMetal", 8)
        with g.at((x, 0, 1.24), (90, 0, 0)):                                # flasher lamps
            g.lathe([(0, -.045), (.095, -.045), (.11, -.03), (.11, .03), (.095, .045), (0, .045)], "Orange", 16)
            g.lathe([(0, .068), (.055, .064), (.08, .044), (0, .044)], "Glow", 14, sv=60)
            g.lathe([(0, -.068), (.055, -.064), (.08, -.044), (0, -.044)], "Glow", 14, sv=60)
        g.box((x, 0, 1.13), (.16, .1, .06), "DarkMetal", .012)
    for z, h in ((.86, .26), (.45, .2)):
        y = .5 * .6 * (1.1 - z) + .02
        for s in (-1, 1):
            with g.at((0, s * (y + .045), z), (0, 0, 0 if s < 0 else 180)):
                g.box((0, 0, 0), (w, .036, h), "White", .01)
                g.stripes(w - .03, h - .02, "Orange", .42, .007, y=-.018)
    g.box((0, 0, 1.0), (1.7, .06, .06), "DarkMetal", .01)


def Skip(g):
    c = "Hazard"
    U = [(-1.2, .12), (-1.78, 1.02), (-1.78, 1.3), (-1.72, 1.3), (-1.72, 1.04), (-1.16, .18), (1.16, .18), (1.72, 1.04), (1.72, 1.3), (1.78, 1.3), (1.78, 1.02), (1.2, .12)]
    g.prism(U, -.86, .86, c, .008, 0)
    side = [(-1.2, .12), (1.2, .12), (1.78, 1.02), (1.78, 1.3), (-1.78, 1.3), (-1.78, 1.02)]
    for s in (-1, 1):
        g.prism(side, s * .84, s * .9, c, .01, 0)
        g.box((0, s * .9, 1.27), (3.62, .1, .1), c, .02)
        g.box((0, s * .92, .2), (2.36, .06, .12), "DarkMetal", .012)
        for x in (-1.05, -.35, .35, 1.05): g.box((x, s * .915, .73), (.09, .07, 1.0), c, .015)
        for x in (-1.42, 1.42):
            g.tube((x, s * .88, 1.02), (x, s * 1.06, 1.02), .05, "Steel", 10, bev=.01)
            g.tube((x, s * .9, 1.02), (x, s * .93, 1.02), .1, "DarkMetal", 12)
        with g.at((0, s * .905, .73), (0, 0, 0 if s < 0 else 180)):
            g.box((0, -.0, .1), (.54, .02, .34), "Purple", .004)
        for x in (-.8, .8): g.box((x, s * .7, .06), (.7, .12, .12), "DarkMetal", .012)
    for s in (-1, 1): g.box((s * 1.75, 0, 1.27), (.12, 1.72, .1), c, .02)
    with g.at((-1.495, 0, .57), (0, 0, -90)):                                # reflective chevrons on the sloped end
        with g.at(rot=(32.8, 0, 0)): g.stripes(1.5, .3, "DarkMetal", .3, .012, y=0)
    # load
    rnd = random.Random(11)
    g.ball((0, 0, .85), (1.62, .82, .42), "Concrete", 16, 6)
    for i in range(30):
        a, r = rnd.uniform(0, 2 * PI), math.sqrt(rnd.random())
        x, y = 1.4 * r * math.cos(a), .66 * r * math.sin(a)
        z = .85 + .42 * math.sqrt(max(0, 1 - (x / 1.62) ** 2 - (y / .82) ** 2)) + rnd.uniform(-.04, .05)
        s = rnd.uniform(.08, .19)
        m = rnd.choice(["Concrete", "Concrete", "Brick", "Brick", "White"])
        g.box((x, y, z), (s * 2, s * rnd.uniform(.9, 1.5), s * rnd.uniform(.7, 1.1)), m, s * .18, [rnd.uniform(-40, 40), rnd.uniform(-40, 40), rnd.uniform(0, 180)])
    for p, q in (((-1.5, -.3, .95), (-.1, .35, 1.75)), ((-.9, .5, 1.0), (.55, .1, 1.62)), ((.1, -.55, 1.1), (1.5, .3, 1.68))):
        p, q = V(p), V(q)
        with g.at(mat=align((p + q) / 2, q - p)): g.box((0, 0, 0), (.2, .045, (q - p).length), "Deck", .006)
    g.tube((.3, .45, .95), (1.35, -.2, 1.85), .05, "Steel", 10)
    g.path(bend([(-1.2, .1, 1.1), (-1.0, .1, 1.6), (-.55, -.3, 1.62), (-.4, -.4, 1.1)], .15, 4), .022, "Rubber", 6)


def CableDrum(g):
    R, zc = .75, .75
    def slices(r, n, y0, y1, mat, turn):
        with g.at((0, 0, zc), (0, turn, 0)):
            for i in range(n):
                a, b = -r + 2 * r * i / n + .004, -r + 2 * r * (i + 1) / n - .004
                ts = [a + (b - a) * k / 4 for k in range(5)]
                hw = lambda z: math.sqrt(max(1e-4, r * r - z * z))
                g.prism([(hw(z), z) for z in ts] + [(-hw(z), z) for z in reversed(ts)], y0, y1, mat, .006, 0)
    for s in (-1, 1):
        slices(R, 8, s * .36, s * .41, "Deck", 0 if s < 0 else 90)
        slices(R - .015, 6, s * .3, s * .358, "Deck", 90 if s < 0 else 0)
        with g.at((0, s * .41, zc), (90 if s < 0 else -90, 0, 0)):
            g.lathe([(0, .02), (.05, .02), (.05, .03), (.13, .03), (.15, .015), (.15, -.01), (0, -.01)], "Steel", 16)
            for i in range(6):
                a = i * PI / 3
                g.tube((.46 * math.cos(a), .46 * math.sin(a), -.01), (.46 * math.cos(a), .46 * math.sin(a), .03), .028, "DarkMetal", 6)
            g.lathe([(R - .045, -.004), (R - .045, .006), (R - .02, .006), (R - .02, -.004)], "Steel", 28, closed=True)
    prof = [(.2, -.29)]
    for i in range(8):
        y = -.255 + i * .073
        prof += [(.5, y - .034), (.532, y - .017), (.532, y + .017), (.5, y + .034)]
    prof += [(.2, .29)]
    with g.at((0, 0, zc), (90, 0, 0)): g.lathe(prof, "Orange", 28, sv=70)
    g.path(bend([(.3, -.1, .33), (.62, -.12, .24), (.78, -.2, .06), (1.0, -.42, .036), (1.25, -.3, .036), (1.42, -.36, .036)], .16, 4), .034, "Orange", 8)
    for s in (-1, 1):
        g.prism([(s * .31, .03), (s * .31, 0), (s * .7, 0), (s * .7, .22), (s * .57, .22)], -.42, .42, "Deck", .008)


def Toolbox(g):
    g.box((0, 0, .17), (.8, .4, .3), "Orange", .025)
    g.box((0, 0, .02), (.76, .36, .04), "Rubber", .01)
    g.box((0, 0, .325), (.83, .43, .035), "DarkMetal", .01)
    with g.at(rot=(0, 0, 90)):
        g.prism([(-.21, .34), (.21, .34), (.21, .39), (.13, .46), (-.13, .46), (-.21, .39)], -.41, .41, "Orange", .02)
    g.path(bend([(-.2, 0, .45), (-.2, 0, .56), (.2, 0, .56), (.2, 0, .45)], .06, 4), .02, "DarkMetal", 8)
    g.tube((-.1, 0, .56), (.1, 0, .56), .028, "Rubber", 8)
    for x in (-.24, .24):
        g.box((x, -.215, .32), (.09, .03, .13), "Steel", .008)
        g.box((x, -.232, .29), (.05, .016, .05), "DarkMetal", .005)
    g.box((0, -.203, .16), (.36, .014, .14), "Purple", .004)
    for x in (-1, 1):
        for y in (-1, 1): g.box((x * .375, y * .175, .16), (.07, .07, .27), "DarkMetal", .015)
    g.box((.62, -.12, .03), (.5, .05, .06), "Hazard", .008, (0, 0, -32))       # spirit level and hammer beside it
    g.box((.62, -.12, .062), (.09, .03, .008), "Glass", 0, (0, 0, -32))
    with g.at((-.62, -.18, .03), (0, 0, 20)):
        g.tube((-.17, 0, 0), (.17, 0, 0), .019, "Deck", 8, bev=.004)
        g.box((.17, 0, .005), (.055, .18, .055), "Steel", .012)


# ------------------------------------------------------------------------------------------------------ crane
RUN = .94   # trolley Z at which the beam's Z=0 (underside of the bottom chords) sits


def CraneTrolley(g):
    # side frames outside the beam's running ledges, wheels on top of the ledges
    for s in (-1, 1):
        plate = [(-.66, .5), (.66, .5), (.8, .74), (.8, 1.08), (.7, 1.17), (.4, 1.17), (.26, .86), (-.26, .86), (-.4, 1.17), (-.7, 1.17), (-.8, 1.08), (-.8, .74)]
        g.prism(plate, s * .355, s * .39, "Hazard", .01)
        with g.at((0, s * .39, .645), (0, 0, 0 if s < 0 else 180)): g.stripes(1.24, .18, "DarkMetal", .24, .006, y=0)
        for x in (-.55, .55):
            with g.at((x, s * .31, RUN + .11), (90, 0, 0)):
                g.lathe([(0, -.03), (.09, -.03), (.09, .03), (0, .03)], "Steel", 16)
            g.tube((x, s * .3, RUN + .11), (x, s * .425, RUN + .11), .045, "DarkMetal", 12, bev=.01)
            g.tube((x, s * .375, RUN + .11), (x, s * .402, RUN + .11), .085, "Steel", 14)
            g.box((x * 1.36, s * .31, 1.0), (.09, .09, .1), "Rubber", .02)
    for x in (-.66, .66): g.tube((x, -.37, .62), (x, .37, .62), .05, "DarkMetal", 10)
    g.box((0, 0, .8), (1.3, .7, .06), "DarkMetal", .012)
    # hoist: motor, gearbox, cable drum
    g.tube((-.72, 0, .6), (-.36, 0, .6), .17, "Orange", 16, bev=.025)
    for i in range(5): g.tube((-.67 + i * .062, 0, .6), (-.65 + i * .062, 0, .6), .182, "DarkMetal", 16)
    g.box((-.28, 0, .57), (.18, .4, .42), "Purple", .03)
    with g.at((-.2, 0, .57), (0, 90, 0)):
        prof = [(.1, 0), (.19, 0), (.19, .03)]
        for i in range(9): prof += [(.145, .04 + i * .048), (.16, .064 + i * .048)]
        prof += [(.145, .475), (.19, .485), (.19, .515), (.1, .515)]
        g.lathe(prof, "Steel", 18, sv=50)
    g.box((.42, 0, .57), (.18, .4, .4), "DarkMetal", .025)
    g.box((.56, -.02, .5), (.14, .34, .2), "Orange", .02)
    # sheave pair and tapered fairlead: cable leaves at the origin
    for y in (-.05, .05):
        with g.at((0, y, .3), (90, 0, 0)): g.lathe([(0, -.03), (.14, -.03), (.14, -.022), (.11, 0), (.14, .022), (.14, .03), (0, .03)], "Steel", 18)
    for y in (-.13, .13): g.prism([(-.13, .5), (.13, .5), (.1, .2), (.05, .1), (-.05, .1), (-.1, .2)], y - .018, y + .018, "Hazard", .008)
    g.tube((0, -.17, .3), (0, .17, .3), .04, "DarkMetal", 10, bev=.008)
    g.lathe([(.045, 0), (.075, 0), (.085, .02), (.085, .06), (.12, .14), (.045, .14)], "DarkMetal", 16, closed=True)
    g.tube((0, 0, 0), (0, 0, .3), .022, "Rubber", 8)
    # working lamps, front and back
    for s in (-1, 1):
        with g.at((.0, s * .42, .98), (0, 0, 0 if s < 0 else 180)):
            with g.at(rot=(35, 0, 0)): lamp(g, .24, .13, .08, 0)
        g.box((0, s * .39, .9), (.05, .06, .12), "DarkMetal", .01)


def CraneHook(g):
    g.tube((0, 0, -.13), (0, 0, 0), .03, "Rubber", 8)                        # rope socket
    g.lathe([(0, -.17), (.05, -.17), (.062, -.15), (.045, -.05), (.036, -.03), (0, -.03)], "Steel", 12)
    cheek = [(-.09, -.1), (.09, -.1), (.2, -.2), (.2, -.36), (.12, -.47), (-.12, -.47), (-.2, -.36), (-.2, -.2)]
    for s in (-1, 1):
        g.prism(cheek, s * .055, s * .095, "Hazard", .012)
        with g.at((0, s * .095, -.4), (0, 0, 0 if s < 0 else 180)): g.stripes(.24, .09, "DarkMetal", .11, .005)
        with g.at((0, s * .095, -.25), (90 if s < 0 else -90, 0, 0)):
            g.lathe([(0, .03), (.03, .03), (.035, .012), (.07, .012), (.075, -.01), (0, -.01)], "DarkMetal", 14)
    with g.at((0, 0, -.25), (90, 0, 0)):
        g.lathe([(0, -.045), (.17, -.045), (.175, -.035), (.14, 0), (.175, .035), (.17, .045), (0, .045)], "Steel", 22)
    g.box((0, 0, -.42), (.22, .12, .09), "DarkMetal", .015)
    with g.at((0, 0, -.5)): g.lathe([(0, -.05), (.05, -.05), (.065, -.035), (.065, .03), (0, .03)], "Steel", 14)
    # hook: shank, then a bowl that opens to +X
    c, R = V((0, 0, -.675)), .088
    pts = [V((0, 0, -.53)), V((-.02, 0, -.57)), V((-.062, 0, -.61))]
    rad = [.03, .032, .036]
    for i in range(12):
        a = math.radians(160 + i * 19)
        pts.append(c + V((R * math.cos(a), 0, R * math.sin(a))))
        rad.append(.038 + .009 * math.sin(PI * i / 11))
    pts.append(pts[-1] + V((-.004, 0, .035))); rad[-1] = .031; rad.append(.012)
    g.path(pts, rad, "Orange", 10, sv=80)
    g.tube((-.03, 0, -.592), (.07, 0, -.655), .011, "Steel", 6)               # safety latch


def CraneBeam(g):
    L, top, yb = 4.0, 1.15, .24
    g.box((L / 2, 0, top), (L - .006, .11, .1), "Hazard", .015)
    for s in (-1, 1):
        g.box((L / 2, s * yb, .05), (L - .006, .08, .1), "Hazard", .012)
        g.box((L / 2, s * .31, .01), (L - .006, .07, .02), "Steel", .004)            # trolley running ledge
        for i in range(4):
            a, b, c = V((i, s * yb, .09)), V((i + .5, s * .02, top - .03)), V((i + 1, s * yb, .09))
            if i == 0: a.x += .03
            if i == 3: c.x -= .03
            g.tube(a, b, .028, "Orange", 6, caps=False)
            g.tube(b, c, .028, "Orange", 6, caps=False)
        for i in range(5):
            x = min(max(i, .07), 3.93)
            g.box((x, s * yb, .11), (.12, .05, .07), "Steel", .008)
    for i in range(4):
        g.box((i + .5, 0, top - .055), (.2, .07, .06), "Steel", .008)
        g.tube((i + .04, -yb, .05), (i + .54, yb, .05), .022, "Orange", 6, caps=False)
        g.tube((i + .54, yb, .05), (i + .96, -yb, .05), .022, "Orange", 6, caps=False)
    for x in (.025, L - .025):                                               # bolted joints
        g.box((x, 0, top), (.05, .17, .15), "DarkMetal", .008)
        for s in (-1, 1): g.box((x, s * .22, .055), (.05, .13, .13), "DarkMetal", .008)


# ------------------------------------------------------------------------------------------------------ registry
MODELS = {  # builder, triangle cap, expected size (x, y, z), None = free
    "Truck": (Truck, 15000, (9.5, None, None)), "SiteOffice": (SiteOffice, 15000, (7.1, None, None)), "Fence": (Fence, 2000, (4, None, 2.4)),
    "SiteSign": (SiteSign, 6000, (12, None, 8.2)), "LightTower": (LightTower, 6000, (None, None, 7.6)), "Mixer_Body": (Mixer_Body, 6000, None),
    "Mixer_Drum": (Mixer_Drum, 6000, None), "Forklift": (Forklift, 15000, None), "Worker_Body": (Worker_Body, 4300, None),
    "Worker_Head": (Worker_Head, 1700, None), "SlabPad": (SlabPad, 6000, (15, 9, .45)), "Cone": (Cone, 6000, None),
    "BrickPallet": (BrickPallet, 6000, None), "TubeRack": (TubeRack, 6000, None), "Sandbags": (Sandbags, 6000, None), "Barrier": (Barrier, 6000, None),
    "Skip": (Skip, 6000, None), "CableDrum": (CableDrum, 6000, None), "Toolbox": (Toolbox, 6000, None),
    "CraneTrolley": (CraneTrolley, 6000, (1.6, None, 1.2)), "CraneHook": (CraneHook, 6000, (None, None, .8)), "CraneBeam": (CraneBeam, 2500, (4, None, 1.2))}


def material(name):
    m = bpy.data.materials.get(name)
    if m: return m
    hexa, metal, rough = SLOTS[name]
    lin = lambda c: ((c / 255 + .055) / 1.055) ** 2.4 if c > 10 else c / 255 / 12.92
    col = (lin(hexa >> 16), lin(hexa >> 8 & 255), lin(hexa & 255), 1)
    m = bpy.data.materials.new(name)
    m.diffuse_color = col
    if not m.node_tree: m.use_nodes = True
    t = m.node_tree
    p = next(n for n in t.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Metallic"].default_value, p.inputs["Roughness"].default_value = metal, rough
    p.inputs["Base Color"].default_value = col
    if name == "Glow":
        p.inputs["Emission Color"].default_value, p.inputs["Emission Strength"].default_value = col, 3.5
    elif name != "Glass":                                                    # light wear, preview only
        n, r = t.nodes.new("ShaderNodeTexNoise"), t.nodes.new("ShaderNodeMapRange")
        n.inputs["Scale"].default_value, n.inputs["Detail"].default_value = 5, 6
        r.inputs["To Min"].default_value, r.inputs["To Max"].default_value = rough - .15, rough + .2
        t.links.new(n.outputs[0], r.inputs["Value"])
        t.links.new(r.outputs[0], p.inputs["Roughness"])
    return m


def build(name):
    g = Mesh()
    MODELS[name][0](g)
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in g.v], [], g.f)
    names = sorted(set(g.m))
    for s in names: me.materials.append(material(s))
    me.polygons.foreach_set("material_index", [names.index(s) for s in g.m])
    me.polygons.foreach_set("use_smooth", [True] * len(g.f))
    uv = me.uv_layers.new(name="UVMap")
    uv.data.foreach_set("uv", [c for p in g.uv for c in p])
    me.normals_split_custom_set([tuple(n) for n in g.n])
    me.update()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o, g


def zfight(g):
    """Same-facing coplanar overlap between different slots: the visible kind of z-fighting."""
    buckets, hits = {}, []
    for t, (a, b, c) in enumerate(g.f):
        n = (g.v[b] - g.v[a]).cross(g.v[c] - g.v[a])
        if n.length < 1e-5: continue
        n.normalize()
        d = n.dot(g.v[a])
        buckets.setdefault((round(n.x, 2) + 0, round(n.y, 2) + 0, round(n.z, 2) + 0, round(d / .002)), []).append(t)
    for (nx, ny, nz, _), ts in buckets.items():
        if len({g.prim[t] for t in ts}) < 2 or len({g.m[t] for t in ts}) < 2: continue
        n = V((nx, ny, nz)).normalized()
        u = n.orthogonal().normalized(); w = n.cross(u)
        P = {t: [V((g.v[i].dot(u), g.v[i].dot(w))) for i in g.f[t]] for t in ts}
        for i, s in enumerate(ts):
            for t in ts[i + 1:]:
                if g.prim[s] == g.prim[t] or g.m[s] == g.m[t]: continue
                poly = P[s]
                q = P[t] if area([tuple(p) for p in P[t]]) > 0 else P[t][::-1]
                for a, b in zip(q, q[1:] + q[:1]):
                    e, out = b - a, []
                    side = lambda p: e.x * (p.y - a.y) - e.y * (p.x - a.x)
                    for p, r in zip(poly, poly[1:] + poly[:1]):
                        sp, sr = side(p), side(r)
                        if sp >= 0: out.append(p)
                        if (sp >= 0) != (sr >= 0): out.append(p + (r - p) * (sp / (sp - sr)))
                    poly = out
                    if len(poly) < 3: break
                if len(poly) >= 3 and abs(area([tuple(p) for p in poly])) > 2e-4:
                    hits.append((g.m[s], g.m[t], tuple(round(x, 2) for x in g.v[g.f[s][0]])))
    return hits


def check(o, g, name):
    me, bad = o.data, []
    _, cap, size = MODELS[name]
    lo = V([min(v.co[k] for v in me.vertices) for k in range(3)])
    hi = V([max(v.co[k] for v in me.vertices) for k in range(3)])
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    slots = [m.name for m in me.materials]
    if tris > cap: bad.append(f"tris over {cap}")
    if set(slots) - set(SLOTS): bad.append("unknown slots")
    uv = me.uv_layers.active
    if not uv or not all(math.isfinite(c) for d in uv.data for c in d.uv): bad.append("uv")
    if uv and max(d.uv.x for d in uv.data) - min(d.uv.x for d in uv.data) < 1e-3: bad.append("flat uv")
    if not all(math.isfinite(c) for v in me.vertices for c in v.co): bad.append("non-finite")
    flat = sum(1 for p in me.polygons if p.area < 1e-9)
    if flat: bad.append(f"{flat} degenerate")
    flip = [p for p in me.polygons if sum((V(me.corner_normals[i].vector) for i in p.loop_indices), V()).dot(p.normal) <= 0]
    if flip: bad.append(f"{len(flip)} normals against winding at {[tuple(round(c, 2) for c in p.center) for p in flip[:4]]}")
    for k in range(3):
        if size and size[k] and abs((hi - lo)[k] - size[k]) > max(.12, size[k] * .03): bad.append(f"size {'xyz'[k]} {(hi - lo)[k]:.2f} != {size[k]}")
    z = zfight(g)
    f = lambda v: "(" + ", ".join(f"{c:.3f}" for c in v) + ")"
    print(f"CHECK {name:13s} {'FAIL ' + '; '.join(bad) if bad else 'ok'} | tris {tris} | size {f(hi - lo)} | min {f(lo)} max {f(hi)} | {','.join(slots)}"
          f" | coplanar overlaps {len(z)} {list({h[:2]: h for h in z}.values()) if z else ''}", flush=True)
    return not bad


def export(o):
    os.makedirs(OUT, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, o.name + ".fbx"), use_selection=True, object_types={"MESH"}, apply_unit_scale=True,
                             apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True, use_mesh_modifiers=True,
                             mesh_smooth_type="OFF", use_tspace=False, bake_anim=False, use_custom_props=False, path_mode="STRIP")


# ------------------------------------------------------------------------------------------------------ previews
def studio(res=(960, 720), samples=24):
    sc = bpy.context.scene
    engines = [e.identifier for e in sc.render.bl_rna.properties["engine"].enum_items]
    sc.render.engine = "BLENDER_EEVEE" if "BLENDER_EEVEE" in engines else engines[0]
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.eevee.taa_render_samples = samples
    if hasattr(sc.eevee, "use_raytracing"): sc.eevee.use_raytracing = False
    sc.render.image_settings.file_format = "PNG"
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.look = "AgX - Punchy"
    w = sc.world or bpy.data.worlds.new("w")
    sc.world = w
    if not w.node_tree: w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value, bg.inputs[1].default_value = (.09, .13, .26, 1), 1.0
    return sc


def light(kind, loc, target, energy, col, size=1.0):
    d = bpy.data.lights.new("l", kind)
    d.energy, d.color = energy, col
    if kind == "AREA": d.size = size
    if kind == "SUN": d.angle = .05
    o = bpy.data.objects.new("l", d)
    o.location = loc
    o.rotation_euler = (V(target) - V(loc)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.collection.objects.link(o)
    return o


def camera(loc, target, lens=50):
    d = bpy.data.cameras.new("c")
    d.lens, d.clip_end = lens, 500
    o = bpy.data.objects.new("c", d)
    o.location = loc
    o.rotation_euler = (V(target) - V(loc)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.collection.objects.link(o)
    bpy.context.scene.camera = o
    return o


def ground(z):
    me = bpy.data.meshes.new("gnd")
    me.from_pydata([(-300, -300, z), (300, -300, z), (300, 300, z), (-300, 300, z)], [], [(0, 1, 2, 3)])
    m = bpy.data.materials.new("gnd")
    if not m.node_tree: m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value, p.inputs["Roughness"].default_value = (.045, .05, .06, 1), .85
    me.materials.append(m)
    o = bpy.data.objects.new("gnd", me)
    bpy.context.scene.collection.objects.link(o)
    return o


def preview(objs, name, views):
    """views: list of (azimuth from front, elevation) in degrees."""
    sc = studio()
    lo = V([min((o.matrix_world @ V(c))[k] for o in objs for c in o.bound_box) for k in range(3)])
    hi = V([max((o.matrix_world @ V(c))[k] for o in objs for c in o.bound_box) for k in range(3)])
    c, r = (lo + hi) / 2, (hi - lo).length / 2
    extra = [ground(lo.z - .001)]
    extra.append(light("AREA", c + V((-1.6, -2.2, 2.2)) * r, c, 260 * r * r, (1, .87, .68), r))
    extra.append(light("AREA", c + V((2.4, -1.2, .8)) * r, c, 70 * r * r, (.55, .7, 1), r * 1.5))
    extra.append(light("AREA", c + V((1.0, 2.4, 2.0)) * r, c, 220 * r * r, (1, .75, .5), r))
    for i, (az, el) in enumerate(views):
        a, e = math.radians(az), math.radians(el)
        d = V((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
        cam = camera(c + d * r * 2.75, c, 45)
        bpy.context.view_layer.update()
        pts = [x for o in objs for q in o.bound_box for x in o.matrix_world @ V(q)]
        loc, _ = cam.camera_fit_coords(bpy.context.evaluated_depsgraph_get(), pts)
        cam.location = V(loc) + d * r * .15
        sc.render.filepath = os.path.join(PREVIEW, f"{name}_{'ab'[i]}.png")
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(cam)
    for o in extra: bpy.data.objects.remove(o)


VIEWS = {"Truck": [(28, 14), (-55, 18)], "SiteOffice": [(-24, 14), (30, 28)], "Fence": [(-20, 8), (0, 3)], "SiteSign": [(-22, 4), (150, 12)],
         "LightTower": [(-30, 8), (150, 15)], "Mixer": [(-20, 12), (40, 30)], "Forklift": [(-52, 16), (130, 22)], "Worker": [(-18, 6), (150, 10)],
         "SlabPad": [(-15, 22), (-35, 8)], "CraneTrolley": [(-25, -10), (30, 20)], "CraneHook": [(-20, 5), (30, 0)], "CraneBeam": [(-22, 8), (40, 30)]}


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def mixer_place(body, drum):
    drum.matrix_world = Matrix.Translation(MIX["loc"]) @ Matrix.Rotation(math.radians(MIX["tilt"]), 4, "Y")


def scene_render():
    """All props arranged round an empty pad, roughly as the game lays them out."""
    sc = studio((1280, 800), 32)
    cache = {}

    def put(n, loc, rz=0, tilt=None):
        if n not in cache: cache[n] = build(n)[0]; o = cache[n]
        else:
            o = cache[n].copy(); bpy.context.scene.collection.objects.link(o)
        o.location, o.rotation_euler = loc, (0, math.radians(tilt or 0), math.radians(rz))
        return o

    put("SlabPad", (0, 0, 0))
    ground(-.03)
    for i in range(12): put("Fence", (-24 + 4 * i, 13, 0))
    put("SiteSign", (0, 11.5, 0))
    put("Truck", (-15.5, 8.2, 0), -8)
    put("SiteOffice", (14, 8.5, 0), 8)
    for s in (-1, 1): put("LightTower", (s * 9.4 - .7, 6.4, 0), 0)
    put("Mixer_Body", (-9.6, 1.6, 0), 15); d = put("Mixer_Drum", (0, 0, 0))
    d.matrix_world = Matrix.Translation((-9.6, 1.6, 0)) @ Matrix.Rotation(math.radians(15), 4, "Z") @ Matrix.Translation(MIX["loc"]) @ Matrix.Rotation(math.radians(MIX["tilt"]), 4, "Y")
    put("Forklift", (10.4, 2.4, 0), -55)
    for x, y, rz in ((-5.4, -.6, 50), (5.6, -.4, -45), (6.6, -2.0, -60)):
        put("Worker_Body", (x, y, 0), rz)
        q = put("Worker_Head", (0, 0, 0))
        q.matrix_world = Matrix.Translation((x, y, 0)) @ Matrix.Rotation(math.radians(rz), 4, "Z") @ Matrix.Translation(NECK) @ Matrix.Rotation(math.radians(-22), 4, "X")
    for p in ((-7.2, -3.6), (7.2, -3.6), (-4.6, 4), (4.8, 4)): put("Cone", (*p, 0))
    put("BrickPallet", (-9.8, -1.8, 0), 12); put("TubeRack", (11.2, -1.2, 0), -8); put("Sandbags", (-5.2, -5.3, 0), 8); put("Barrier", (8.6, -4.4, 0), -12)
    put("Barrier", (-9.6, -4.6, 0), 12); put("Skip", (-7.0, 5.0, 0), 10); put("CableDrum", (7.2, 3.4, 0), -20); put("Toolbox", (4.6, -2.9, 0), 20)
    for i in range(5): put("CraneBeam", (-10 + 4 * i, 0, 10.6))
    put("CraneTrolley", (1.2, 0, 10.6 - RUN)); put("CraneHook", (1.2, 0, 7.9))
    me = bpy.data.meshes.new("rope"); me.from_pydata([(1.18, 0, 7.9), (1.22, 0, 7.9), (1.22, 0, 9.7), (1.18, 0, 9.7)], [], [(0, 1, 2, 3)])
    me.materials.append(material("Steel")); bpy.context.scene.collection.objects.link(bpy.data.objects.new("rope", me))
    light("SUN", (-10, -20, 25), (0, 0, 0), .5, (.6, .72, 1))
    for s in (-1, 1): light("AREA", (s * 9.4, 5.9, 7.2), (0, -1, 1), 1500, (1, .86, .62), 1.2)
    light("AREA", (-4, -22, 14), (0, 4, 2), 5200, (1, .86, .68), 7)
    light("AREA", (0, 7, 9), (0, 11.5, 5.5), 500, (1, .85, .6), 5)
    camera((0, -27, 6.2), (0, 2, 4.6), 32)
    sc.render.filepath = os.path.join(PREVIEW, "scene.png")
    bpy.ops.render.render(write_still=True)
    camera((-3.2, -5.2, 9.6), (.6, 0, 10.0), 32)
    sc.render.filepath = os.path.join(PREVIEW, "scene_crane.png")
    bpy.ops.render.render(write_still=True)
    camera((-9.5, -13.5, 3.2), (0, 5, 2.2), 30)
    sc.render.filepath = os.path.join(PREVIEW, "scene_low.png")
    bpy.ops.render.render(write_still=True)


def roundtrip(name):
    """Import the exported FBX into an empty file and compare it with a fresh build."""
    clear()
    o, g = build(name)
    want = [f(v.co[k] for v in o.data.vertices) for f in (min, max) for k in range(3)]
    slots, tris = sorted(m.name for m in o.data.materials), len(o.data.polygons)
    clear()
    p = os.path.join(OUT, name + ".fbx")
    if hasattr(bpy.ops.wm, "fbx_import"): bpy.ops.wm.fbx_import(filepath=p)
    else: bpy.ops.import_scene.fbx(filepath=p)
    obs = list(bpy.context.scene.objects)
    q = obs[0]
    pts = [q.matrix_world @ v.co for v in q.data.vertices]
    got = [f(v[k] for v in pts) for f in (min, max) for k in range(3)]
    ok = len(obs) == 1 and max(abs(a - b) for a, b in zip(want, got)) < 1e-3 and sorted(m.name for m in q.data.materials) == slots and \
        sum(len(p.vertices) - 2 for p in q.data.polygons) == tris and len(q.data.uv_layers) == 1
    N = q.matrix_world.to_3x3()
    flip = sum(1 for p in q.data.polygons if (N @ p.normal).dot(N @ sum((V(q.data.corner_normals[i].vector) for i in p.loop_indices), V())) <= 0)
    print(f"ROUNDTRIP {name} {'ok' if ok and not flip else 'FAIL'} objects {len(obs)} scale {tuple(round(s, 4) for s in q.matrix_world.to_scale())} "
          f"rot {tuple(round(math.degrees(a), 2) for a in q.rotation_euler)} bounds {[round(x, 3) for x in got]} flipped {flip}", flush=True)
    return ok and not flip


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    flags = {a for a in args if a.startswith("--")}
    names = [a for a in args if not a.startswith("--")]
    unknown = [n for n in names if n not in MODELS]
    if unknown: sys.exit(f"unknown models: {unknown}")
    ok = True
    os.makedirs(PREVIEW, exist_ok=True)
    if "--roundtrip" in flags:
        for n in names or MODELS: ok &= roundtrip(n)
    elif "--scene" in flags:
        clear(); scene_render()
    else:
        todo = names or list(MODELS)
        for n in todo:
            clear()
            o, g = build(n)
            ok &= check(o, g, n)
            export(o)
            if "--no-render" in flags: continue
            group, tag = [o], n
            pair = {"Mixer_Body": "Mixer_Drum", "Worker_Body": "Worker_Head"}.get(n)
            if n in ("Mixer_Drum", "Worker_Head") and {"Mixer_Drum": "Mixer_Body", "Worker_Head": "Worker_Body"}[n] in todo: continue
            if pair:                                                        # preview assembled
                p, _ = build(pair)
                if pair == "Mixer_Drum": mixer_place(o, p)
                else: p.matrix_world = Matrix.Translation(NECK) @ Matrix.Rotation(math.radians(-15), 4, "X")
                bpy.context.view_layer.update()
                group, tag = [o, p], n.split("_")[0]
            preview(group, tag, VIEWS.get(tag, [(-25, 18), (35, 30)]))
    print("RESULT", "ok" if ok else "FAILED", flush=True)
    if not ok: sys.exit(1)


if __name__ == "__main__": main()
