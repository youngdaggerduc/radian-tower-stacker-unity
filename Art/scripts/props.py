"""Logo, pickups, debris and clouds for Radian Tower Stacker.

blender.exe -b --factory-startup -P props.py -- [Name ...] [--preview] [--verify] [--no-build]

No names = every model. One FBX per name in Assets/Resources/Models/Props. Front faces -Y, Z up, metres.
UVs are projected at real scale (1 unit = 1 m). --verify re-imports the FBX and reports what is really in it.
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Resources", "Models", "Props")
PREVIEWS = os.path.join(ROOT, "Art", "previews", "props")


# ------------------------------------------------------------------ mesh helpers

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(slot):
    return bpy.data.materials.get(slot) or bpy.data.materials.new(slot)


def obj_from(bm, slot, name="part"):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    me.materials.append(material(slot))
    return o


def bevel(bm, edges, offset, segments=2):
    if offset > 0:
        bmesh.ops.bevel(bm, geom=list(edges), offset=offset, segments=segments, profile=0.5,
                        affect="EDGES", clamp_overlap=True)


def uv_box(o, offset=(0.0, 0.0), swap=False):
    """Box projection by dominant axis, 1 unit = 1 m. X always runs along U where the face contains it."""
    me = o.data
    layer = me.uv_layers.active or me.uv_layers.new(name="UVMap")
    for p in me.polygons:
        n = p.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for li in p.loop_indices:
            c = me.vertices[me.loops[li].vertex_index].co
            uv = ((c.y, c.z), (c.x, c.z), (c.x, c.y))[ax]
            if swap:
                uv = uv[::-1]
            layer.data[li].uv = (uv[0] + offset[0], uv[1] + offset[1])
    return o


def uv_cylinder(o, axis, radius, centre=(0, 0, 0)):
    """Around = U, along = V. Faces square to the axis fall back to a planar projection."""
    me = o.data
    layer = me.uv_layers.active or me.uv_layers.new(name="UVMap")
    a, b = [(1, 2), (2, 0), (0, 1)][axis]
    cen = Vector(centre)
    for p in me.polygons:
        flat = abs(p.normal[axis]) > 0.8
        pc = p.center - cen
        ref = math.atan2(pc[b], pc[a])
        for li in p.loop_indices:
            c = me.vertices[me.loops[li].vertex_index].co - cen
            if flat:
                layer.data[li].uv = (c[a], c[b])
            else:
                ang = math.atan2(c[b], c[a])
                ang = ref + (ang - ref + math.pi) % (2 * math.pi) - math.pi
                layer.data[li].uv = (ang * radius, c[axis])
    return o


def prism(outline, depth, slot, bev=0.0, segments=2):
    """Outline in X/Z extruded along Y, centred on Y = 0."""
    bm = bmesh.new()
    front = [bm.verts.new((x, -depth / 2, z)) for x, z in outline]
    back = [bm.verts.new((x, depth / 2, z)) for x, z in outline]
    n = len(outline)
    bm.faces.new(front)
    bm.faces.new(back[::-1])
    for i in range(n):
        bm.faces.new((front[i], back[i], back[(i + 1) % n], front[(i + 1) % n]))
    bevel(bm, bm.edges, bev, segments)
    return uv_box(obj_from(bm, slot))


def offset_outline(pts, d):
    """Grow a closed polygon outwards by d with mitred corners."""
    area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(pts, pts[1:] + pts[:1]))
    s = 1 if area > 0 else -1
    out = []
    for i, p in enumerate(pts):
        a, b = Vector(pts[i - 1]), Vector(pts[(i + 1) % len(pts)])
        p = Vector(p)
        e1, e2 = (p - a).normalized(), (b - p).normalized()
        n1, n2 = Vector((e1.y, -e1.x)) * s, Vector((e2.y, -e2.x)) * s
        m = (n1 + n2).normalized()
        out.append(tuple(p + m * d / max(m.dot(n1), 0.2)))
    return out


def lathe(profile, segs, slot, axis=2, centre=(0, 0, 0), closed=False):
    """Spin (radius, height) points round an axis. closed joins the profile into a ring."""
    a, b = [(1, 2), (2, 0), (0, 1)][axis]
    bm = bmesh.new()
    rings = []
    for r, h in profile:
        ring = []
        for i in range(1 if r < 1e-5 else segs):
            t = 2 * math.pi * i / segs
            c = [0.0, 0.0, 0.0]
            c[a], c[b], c[axis] = r * math.cos(t), r * math.sin(t), h
            ring.append(bm.verts.new(Vector(c) + Vector(centre)))
        rings.append(ring)
    pairs = list(zip(rings, rings[1:] + (rings[:1] if closed else [])))[:len(rings) - (0 if closed else 1)]
    for p, q in pairs:
        for i in range(segs):
            j = (i + 1) % segs
            vs = [p[i % len(p)], p[j % len(p)], q[j % len(q)], q[i % len(q)]]
            vs = list(dict.fromkeys(vs))
            if len(vs) > 2:
                bm.faces.new(vs)
    if not closed:
        for ring in (rings[0], rings[-1]):
            if len(ring) > 2:
                bm.faces.new(ring)
    o = obj_from(bm, slot)
    return uv_cylinder(o, axis, max(r for r, _ in profile), centre)


def ring_profile(r0, r1, half, b):
    """Bevelled rectangular cross-section for a ring."""
    return [(r0 + b, -half), (r1 - b, -half), (r1, -half + b), (r1, half - b),
            (r1 - b, half), (r0 + b, half), (r0, half - b), (r0, -half + b)]


def rod_profile(r, half, b):
    return [(0, -half), (r - b, -half), (r, -half + b), (r, half - b), (r - b, half), (0, half)]


def box(size, centre, slot, bev=0.0, segments=1, rot=None):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    bmesh.ops.scale(bm, vec=size, verts=bm.verts)
    bevel(bm, bm.edges, bev, segments)
    o = uv_box(obj_from(bm, slot))
    m = Matrix.Translation(centre) @ (Euler(rot).to_matrix().to_4x4() if rot else Matrix())
    o.data.transform(m)
    return o


def loft(sections, slot, axis_radius):
    """Closed tube through a list of vertex loops along X, capped at the ends."""
    bm = bmesh.new()
    rows = [[bm.verts.new(p) for p in s] for s in sections]
    n = len(rows[0])
    for p, q in zip(rows, rows[1:]):
        for i in range(n):
            bm.faces.new((p[i], p[(i + 1) % n], q[(i + 1) % n], q[i]))
    bm.faces.new(rows[0])
    bm.faces.new(rows[-1])
    return uv_cylinder(obj_from(bm, slot), 0, axis_radius)


def finish(name, parts, angle=35, weighted=True, recentre=None):
    """Join, triangulate, set normals, move the origin, and name everything."""
    for o in bpy.context.scene.objects:
        o.select_set(o in parts)
    bpy.context.view_layer.objects.active = parts[0]
    if len(parts) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = o.data.name = name
    me = o.data
    if recentre:
        c = centre_of_mass(me) if recentre == "mass" else recentre
        me.transform(Matrix.Translation(-c))
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.triangulate(bm, faces=bm.faces, quad_method="BEAUTY", ngon_method="BEAUTY")
    bm.to_mesh(me)
    bm.free()
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    me.set_sharp_from_angle(angle=math.radians(angle))
    if weighted:
        w = o.modifiers.new("w", "WEIGHTED_NORMAL")
        w.keep_sharp, w.weight, w.mode = True, 100, "FACE_AREA"
        bpy.ops.object.modifier_apply(modifier="w")
    return o


def centre_of_mass(me):
    me.calc_loop_triangles()
    vol, acc = 0.0, Vector()
    for t in me.loop_triangles:
        a, b, c = (me.vertices[i].co for i in t.vertices)
        v = a.dot(b.cross(c)) / 6
        vol += v
        acc += (a + b + c) / 4 * v
    return acc / vol


def export(o):
    os.makedirs(OUT, exist_ok=True)
    for x in bpy.context.scene.objects:
        x.select_set(x == o)
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, o.name + ".fbx"), use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        bake_space_transform=True, use_mesh_modifiers=True, mesh_smooth_type="OFF", use_tspace=False,
        add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False)


# ------------------------------------------------------------------ logo

# Read off logo.png: every tier is a slice of ONE pyramid, given here as (slot, top, bottom) down its height
LOGO = [("Logo_Yellow", 0.000, 0.285), ("Logo_Orange", 0.344, 0.474), ("Logo_Purple", 0.534, 0.668),
        ("Logo_Red", 0.719, 0.838), ("Logo_Violet", 0.881, 1.000)]
LOGO_HALF_DIAGONAL = 0.611      # for 1 m height, undoing the logo's 30 degree downward view


def logo_pyramid():
    parts = []
    for slot, top, bottom in LOGO:
        bm = bmesh.new()
        # corners on the X and Y axes, so an edge faces the camera exactly as in the logo
        def loop(t):
            d = LOGO_HALF_DIAGONAL * t
            return [bm.verts.new((d * x, d * y, 0.5 - t)) for x, y in ((0, -1), (1, 0), (0, 1), (-1, 0))]
        low = loop(bottom)
        if top == 0:
            apex = bm.verts.new((0, 0, 0.5))
            for i in range(4):
                bm.faces.new((low[i], low[(i + 1) % 4], apex))
        else:
            up = loop(top)
            bm.faces.new(up)
            for i in range(4):
                bm.faces.new((low[i], low[(i + 1) % 4], up[(i + 1) % 4], up[i]))
        bm.faces.new(low[::-1])
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bevel(bm, bm.edges, 0.009, 2)
        parts.append(uv_box(obj_from(bm, slot)))
    o = finish("LogoPyramid", parts, 30)
    # the bevel shaves the apex a little: put back the exact 1 m and centre it
    zs = [v.co.z for v in o.data.vertices]
    s = 1.0 / (max(zs) - min(zs))
    o.data.transform(Matrix.Scale(s, 4) @ Matrix.Translation((0, 0, -(max(zs) + min(zs)) / 2)))
    return o


# ------------------------------------------------------------------ pickups: Accent body in a Glow rim

def pickup_wide():
    tip, neck, head, shaft = 0.578, 0.225, 0.345, 0.125
    pts = [(-tip, 0), (-neck, -head), (-neck, -shaft), (neck, -shaft), (neck, -head),
           (tip, 0), (neck, head), (neck, shaft), (-neck, shaft), (-neck, head)]
    return finish("Pickup_Wide", [
        prism(pts, 0.34, "Accent", 0.045, 3),
        prism(offset_outline(pts, 0.052), 0.15, "Glow", 0.022, 2)])


def pickup_slowmo():
    parts = []
    for s in (-1, 1):
        parts.append(lathe([(r, s * z) for r, z in (
            (0, 0.475), (0.33, 0.475), (0.36, 0.500), (0.36, 0.515), (0.415, 0.515), (0.445, 0.540),
            (0.445, 0.615), (0.410, 0.650), (0, 0.650))], 28, "Accent"))
    for x in (-0.375, 0.375):
        parts.append(lathe([(0.042, -0.53), (0.042, 0.53)], 10, "Accent", centre=(x, 0, 0)))
    bulb = []
    for i in range(17):
        t = -1 + i / 8
        a = abs(t)
        r = 0.048 + 0.252 * (0.5 - 0.5 * math.cos(math.pi * min(a / 0.70, 1))) ** 0.85
        r -= 0.035 * max(0, (a - 0.8) / 0.2) ** 2
        bulb.append((r, t * 0.50))
    parts.append(lathe(bulb, 24, "Glow"))
    parts.append(lathe(ring_profile(0.045, 0.105, 0.036, 0.014), 18, "Accent", closed=True))
    return finish("Pickup_SlowMo", parts, 40)


def pickup_auto():
    parts = [lathe(ring_profile(0.355, 0.490, 0.140, 0.030), 44, "Accent", axis=1, closed=True),
             lathe(ring_profile(0.480, 0.530, 0.070, 0.015), 44, "Glow", axis=1, closed=True),
             lathe([(0, -0.15), (0.06, -0.143), (0.105, -0.115), (0.135, -0.065), (0.145, 0), (0.135, 0.065),
                    (0.105, 0.115), (0.06, 0.143), (0, 0.15)], 20, "Glow", axis=1)]
    for k in range(4):
        o = box((0.135, 0.20, 0.42), (0, 0, 0.44), "Accent", 0.028, 2)
        o.data.transform(Matrix.Rotation(math.pi / 2 * k, 4, "Y"))
        parts.append(uv_box(o))
    return finish("Pickup_Auto", parts, 40)


def pickup_bonus():
    outer, inner = 0.575, 0.300
    pts = []
    for i in range(10):
        a = math.pi / 2 + math.pi * i / 5
        r = inner if i % 2 else outer
        pts.append((r * math.cos(a), r * math.sin(a)))
    bm = bmesh.new()
    f = [bm.verts.new((x, -0.085, z)) for x, z in pts]
    b = [bm.verts.new((x, 0.085, z)) for x, z in pts]
    cf, cb = bm.verts.new((0, -0.25, 0)), bm.verts.new((0, 0.25, 0))
    for i in range(10):
        j = (i + 1) % 10
        bm.faces.new((f[i], b[i], b[j], f[j]))
        bm.faces.new((f[j], cf, f[i]))
        bm.faces.new((b[i], cb, b[j]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bevel(bm, bm.edges, 0.016, 2)
    body = uv_box(obj_from(bm, "Accent"))
    rim = prism(offset_outline(pts, 0.048), 0.12, "Glow", 0.018, 2)
    o = finish("Pickup_Bonus", [body, rim], 25)
    zs = [v.co.z for v in o.data.vertices]
    o.data.transform(Matrix.Translation((0, 0, -(max(zs) + min(zs)) / 2)))
    return o


# ------------------------------------------------------------------ debris

def debris_tube():
    """2 m of frame tube, kinked near one end, open ends, with its rosette still welded on."""
    r, n, rnd = 0.10, 16, random.Random(4)
    half = 1.0

    def bend(x):
        return 0.055 * max(0, (x - 0.25)) ** 1.0 + 0.10 * max(0, x - 0.25) ** 2

    def loop(x, rad, squash=0.0):
        z0, out = bend(x), []
        for i in range(n):
            a = 2 * math.pi * i / n
            out.append((x, rad * math.cos(a) * (1 + squash * 0.5), z0 + rad * math.sin(a) * (1 - squash)))
        return out
    bm = bmesh.new()
    b = 0.010
    path = [loop(-half, r - b), loop(-half + b, r), loop(-0.35, r), loop(0.10, r, 0.03), loop(0.27, r, 0.20),
            loop(0.44, r, 0.03), loop(half - b, r), loop(half, r - b),
            loop(half, r - 0.024), loop(half - 0.02, r - 0.026), loop(0.30, r - 0.034, 0.2),
            loop(-half + 0.02, r - 0.026), loop(-half, r - 0.024)]
    rows = [[bm.verts.new(p) for p in s] for s in path]
    for p, q in zip(rows, rows[1:] + rows[:1]):
        for i in range(n):
            bm.faces.new((p[i], p[(i + 1) % n], q[(i + 1) % n], q[i]))
    tube = uv_cylinder(obj_from(bm, "Frame"), 0, r)
    rosette = lathe([(0.092, -0.022), (0.165, -0.014), (0.165, 0.014), (0.092, 0.022)], 12, "Frame", axis=0,
                    centre=(-0.62, 0, 0))
    return finish("Debris_Tube", [tube, rosette], 35, recentre="mass")


def debris_plank():
    """A snapped scaffold board: one sawn end, one splintered end torn differently at each depth."""
    rnd = random.Random(11)
    w, th, x0, x1 = 0.236, 0.060, -1.15, 0.95
    c = 0.007
    strips = 11
    ys = [-w / 2 + w * i / strips for i in range(strips + 1)]
    tear = [rnd.uniform(-0.05, 0.16) for _ in range(strips)]
    tear[2] += 0.16
    tear[6] -= 0.10
    levels = [-th / 2, -th * 0.17, th * 0.17, th / 2]
    bm = bmesh.new()

    def fibre(i, j):
        """end of the wood at strip boundary i on level j: alternating spikes and notches"""
        base = tear[min(i, strips - 1)]
        spike = 0.09 if i % 2 else -0.06
        return x1 + base + spike * rnd.uniform(0.5, 1.2) + rnd.uniform(-0.05, 0.05) + 0.03 * (j - 1.5)
    ends = [[fibre(i, j) for i in range(strips + 1)] for j in range(4)]

    def yy(i, j):       # chamfer the long edges on the outer levels
        s = c if j in (0, 3) else 0
        return ys[i] + (s if i == 0 else -s if i == strips else 0)

    def vert(x, i, j):
        return bm.verts.new((x, yy(i, j), levels[j]))
    sawn = [[vert(x0 + (c if j in (0, 3) else 0), i, j) for i in (0, strips)] for j in range(4)]
    warp = [[vert(-0.35, i, j) for i in (0, strips)] for j in range(4)]
    mid = [[vert(0.45 + 0.06 * (i % 3), i, j) for i in range(strips + 1)] for j in range(4)]
    torn = [[vert(ends[j][i], i, j) for i in range(strips + 1)] for j in range(4)]
    for j in (0, 3):
        bm.faces.new((sawn[j][0], warp[j][0], warp[j][1], sawn[j][1]))
        bm.faces.new([warp[j][0]] + mid[j] + [warp[j][1]])
        for i in range(strips):
            bm.faces.new((mid[j][i], torn[j][i], torn[j][i + 1], mid[j][i + 1]))
    for j in range(3):
        bm.faces.new((sawn[j][0], sawn[j][1], sawn[j + 1][1], sawn[j + 1][0]))
        for i, k in ((0, 0), (strips, 1)):
            bm.faces.new((sawn[j][k], warp[j][k], warp[j + 1][k], sawn[j + 1][k]))
            bm.faces.new((warp[j][k], mid[j][i], mid[j + 1][i], warp[j + 1][k]))
            bm.faces.new((mid[j][i], torn[j][i], torn[j + 1][i], mid[j + 1][i]))
        for i in range(strips):
            bm.faces.new((torn[j][i], torn[j][i + 1], torn[j + 1][i + 1], torn[j + 1][i]))
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    for v in bm.verts:              # a little cupping and bow, no board on site is straight
        v.co.z += 0.022 * (v.co.x + 0.1) ** 2 - 0.35 * v.co.y ** 2
    # centred on V = 0, where the Timber tile has one whole board and no joint
    o = uv_box(obj_from(bm, "Deck"))
    return finish("Debris_Plank", [o], 30, recentre="mass")


def debris_clamp():
    """Right-angle coupler: two hinged jaws at 90 degrees on a common plate, each with an eye bolt."""
    def jaw(open_deg):
        seg, ri, ro, hw, b = 14, 0.088, 0.120, 0.062, 0.010
        bm = bmesh.new()
        rows = []
        for i in range(seg + 1):
            a = math.radians(open_deg / 2 + (360 - open_deg) * i / seg)   # gap at +Y, between the ears
            prof = [(ri, -hw), (ro - b, -hw), (ro, -hw + b), (ro, hw - b), (ro - b, hw), (ri, hw)]
            rows.append([bm.verts.new((h, r * math.cos(a), r * math.sin(a))) for r, h in prof])
        for p, q in zip(rows, rows[1:]):
            for k in range(6):
                bm.faces.new((p[k], p[(k + 1) % 6], q[(k + 1) % 6], q[k]))
        bm.faces.new(rows[0])
        bm.faces.new(rows[-1])
        ring = uv_cylinder(obj_from(bm, "Steel"), 0, ro)
        ear = box((0.090, 0.085, 0.026), (0, 0.140, 0.034), "Steel")
        ear2 = box((0.090, 0.085, 0.026), (0, 0.140, -0.034), "Steel")
        bolt = lathe([(0.017, -0.105), (0.017, 0.080)], 6, "Steel", centre=(0, 0.150, 0))
        nut = lathe([(0.034, 0.047), (0.034, 0.072)], 6, "Steel", centre=(0, 0.150, 0))
        hinge = lathe([(0.026, -0.072), (0.026, 0.072)], 8, "Steel", axis=0, centre=(0, -0.122, 0))
        return [ring, ear, ear2, bolt, nut, hinge]
    top, low = jaw(22), jaw(22)
    for o in top:
        o.data.transform(Matrix.Translation((0, 0, 0.142)))
    for o in low:
        o.data.transform(Matrix.Translation((0, 0, -0.142)) @ Matrix.Rotation(math.pi / 2, 4, "Z")
                         @ Matrix.Rotation(math.pi, 4, "X"))
    plate = box((0.150, 0.150, 0.060), (0, 0, 0), "Steel", 0.012)
    return finish("Debris_Clamp", top + low + [plate], 35, recentre="mass")


def debris_brace():
    """Diagonal brace: tube flattened at both ends round a pin, bent out of line by the fall."""
    n = 12
    stations = [(-0.92, 0.030, 0.011), (-0.905, 0.056, 0.013), (-0.80, 0.064, 0.013), (-0.72, 0.050, 0.040),
                (-0.66, 0.046, 0.046), (-0.2, 0.046, 0.046), (0.1, 0.047, 0.044), (0.4, 0.046, 0.046),
                (0.66, 0.046, 0.046), (0.72, 0.050, 0.040), (0.80, 0.064, 0.013), (0.905, 0.056, 0.013),
                (0.92, 0.030, 0.011)]

    def sag(x):
        return 0.11 * math.exp(-((x - 0.1) / 0.42) ** 2)
    rows = []
    for x, ry, rz in stations:
        rows.append([(x, ry * math.cos(2 * math.pi * i / n) + sag(x), rz * math.sin(2 * math.pi * i / n))
                     for i in range(n)])
    parts = [loft(rows, "Steel", 0.046)]
    for x in (-0.85, 0.85):
        parts.append(lathe([(0.024, -0.05), (0.024, 0.034)], 8, "Steel", centre=(x, sag(x), 0)))
        parts.append(lathe([(0.036, 0.012), (0.040, 0.018), (0.040, 0.036), (0.034, 0.042)], 6, "Steel",
                           centre=(x, sag(x), 0)))
    return finish("Debris_Brace", parts, 40, recentre="mass")


# ------------------------------------------------------------------ clouds

def cloud(name, puffs):
    """Overlapping puffs voxel-merged, relaxed until the creases are gone, then refined normals on a light mesh."""
    def merged(voxel, smooth_iter):
        bm = bmesh.new()
        for x, y, z, r, sx, sy, sz in puffs:
            m = Matrix.Translation((x, y, z)) @ Matrix.Diagonal((r * sx, r * sy, r * sz, 1))
            bmesh.ops.create_icosphere(bm, subdivisions=4, radius=1, matrix=m)
        for v in bm.verts:                      # soft flattened underside
            if v.co.z < 0:
                v.co.z *= 0.45
        o = obj_from(bm, "White", "cloud")
        bpy.context.view_layer.objects.active = o
        o.select_set(True)
        r = o.modifiers.new("r", "REMESH")
        r.mode, r.voxel_size, r.adaptivity = "VOXEL", voxel, 0.0
        s = o.modifiers.new("s", "SMOOTH")
        s.factor, s.iterations = 0.5, smooth_iter
        for m in ("r", "s"):
            bpy.ops.object.modifier_apply(modifier=m)
        return o

    fine = merged(0.10, 80)                     # enough passes to melt every crease between puffs
    light = fine.copy()
    light.data = fine.data.copy()
    bpy.context.scene.collection.objects.link(light)
    bpy.context.view_layer.objects.active = light
    size = 0.30
    while True:                                 # evenly sized quads just under the budget
        trial = light.copy()
        trial.data = light.data.copy()
        bpy.context.scene.collection.objects.link(trial)
        bpy.context.view_layer.objects.active = trial
        r = trial.modifiers.new("r", "REMESH")
        r.mode, r.voxel_size = "VOXEL", size
        s = trial.modifiers.new("s", "SMOOTH")
        s.factor, s.iterations = 0.5, 3
        w = trial.modifiers.new("w", "SHRINKWRAP")
        w.target, w.wrap_method = fine, "NEAREST_SURFACEPOINT"
        for m in ("r", "s", "w"):
            bpy.ops.object.modifier_apply(modifier=m)
        if len(trial.data.polygons) * 2 <= 3900:
            break
        bpy.data.objects.remove(trial)
        size *= 1.06
    bpy.data.objects.remove(light)
    fine.data.polygons.foreach_set("use_smooth", [True] * len(fine.data.polygons))
    lo = [min(v.co[i] for v in trial.data.vertices) for i in range(3)]
    hi = [max(v.co[i] for v in trial.data.vertices) for i in range(3)]
    target = (12.0, 4.0, 5.0)
    move = Matrix.Translation([-(a + b) / 2 for a, b in zip(lo, hi)])
    k = Matrix.Diagonal([t / (b - a) for t, a, b in zip(target, lo, hi)] + [1])
    for o in (trial, fine):
        o.data.transform(k @ move)
    uv_box(trial)
    o = finish(name, [trial], 180, weighted=False)
    d = o.modifiers.new("n", "DATA_TRANSFER")
    d.object, d.use_loop_data, d.data_types_loops, d.loop_mapping = fine, True, {"CUSTOM_NORMAL"}, "POLYINTERP_NEAREST"
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier="n")
    bpy.data.objects.remove(fine)
    return o


def cloud_a():      # long bank with a tall crown left of centre
    return cloud("Cloud_A", [
        (0.0, 0, 0.6, 1, 4.4, 1.55, 1.15), (-0.4, 0, 1.2, 1, 3.6, 1.7, 1.55),
        (-1.4, 0.0, 2.5, 1.75, 1.05, 0.95, 0.95), (0.7, 0.1, 2.2, 1.45, 1.1, 1, 0.95),
        (-2.9, -0.5, 1.3, 1.20, 1.05, 1, 1), (2.4, -0.4, 1.3, 1.25, 1.1, 1, 0.95), (0.2, -0.9, 1.0, 1.10, 1.2, 0.9, 1),
        (-4.0, 0.1, 0.75, 1.10, 1.1, 1, 0.9), (3.9, 0.1, 0.65, 1.05, 1.2, 1, 0.9)])


def cloud_b():      # two crowns, the higher one on the right
    return cloud("Cloud_B", [
        (0.0, 0, 0.6, 1, 4.4, 1.55, 1.10), (0.4, 0, 1.1, 1, 3.7, 1.7, 1.35),
        (1.7, 0.0, 2.4, 1.70, 1.0, 0.95, 1.0), (-1.9, 0.1, 1.8, 1.45, 1.1, 1, 0.95), (2.9, 0.2, 1.7, 1.25, 1, 1, 0.95),
        (0.1, -0.7, 1.3, 1.15, 1.1, 0.95, 0.95), (-3.2, -0.4, 1.0, 1.15, 1.1, 1, 0.9),
        (3.9, -0.2, 0.75, 1.15, 1.1, 1, 0.9), (-4.1, 0.1, 0.55, 0.95, 1.2, 1, 0.9)])


def cloud_c():      # leaning wedge, high on the left and trailing off to the right
    return cloud("Cloud_C", [
        (0.0, 0, 0.55, 1, 4.3, 1.45, 1.00), (-1.2, 0, 1.2, 1, 3.0, 1.7, 1.55), (1.2, 0, 0.8, 1, 3.0, 1.55, 1.15),
        (-2.3, 0.0, 2.4, 1.65, 1.0, 0.95, 1.0), (-0.7, 0.2, 2.1, 1.45, 1.05, 1, 0.95),
        (-3.6, -0.2, 1.0, 1.30, 1, 1, 0.95), (-1.7, -0.9, 1.1, 1.10, 1.15, 0.9, 1),
        (1.0, -0.4, 1.5, 1.20, 1.15, 1, 0.9), (2.7, 0.2, 1.15, 1.10, 1.1, 1, 0.9), (4.0, -0.1, 0.6, 1.0, 1.15, 1, 0.9)])


MODELS = {
    "LogoPyramid": logo_pyramid, "Pickup_Wide": pickup_wide, "Pickup_SlowMo": pickup_slowmo,
    "Pickup_Auto": pickup_auto, "Pickup_Bonus": pickup_bonus, "Debris_Tube": debris_tube,
    "Debris_Plank": debris_plank, "Debris_Clamp": debris_clamp, "Debris_Brace": debris_brace,
    "Cloud_A": cloud_a, "Cloud_B": cloud_b, "Cloud_C": cloud_c,
}


# ------------------------------------------------------------------ checks and previews

def load(name):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(OUT, name + ".fbx"), use_custom_normals=True)
    return [o for o in bpy.data.objects if o not in before]


def verify(name):
    reset()
    objs = load(name)
    o = objs[0]
    me = o.data
    pts = [o.matrix_world @ v.co for v in me.vertices]
    lo, hi = [min(p[i] for p in pts) for i in range(3)], [max(p[i] for p in pts) for i in range(3)]
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    open_edges = sum(1 for e in bm.edges if len(e.link_faces) != 2)
    volume = bm.calc_volume(signed=True)
    bm.free()
    slivers = sum(1 for p in me.polygons if p.area < 1e-9)
    print(f"{name:14s} objects {len(objs)} tris {sum(len(p.vertices) - 2 for p in me.polygons):5d} "
          f"size {hi[0]-lo[0]:.3f} x {hi[1]-lo[1]:.3f} x {hi[2]-lo[2]:.3f} "
          f"min ({lo[0]:.3f} {lo[1]:.3f} {lo[2]:.3f}) max ({hi[0]:.3f} {hi[1]:.3f} {hi[2]:.3f}) "
          f"slots {[m.name for m in me.materials]} uv {[u.name for u in me.uv_layers]} "
          f"open edges {open_edges} volume {volume:.4f} slivers {slivers}")


FLAT = {"Logo_Yellow": "FFCB29", "Logo_Orange": "F87B11", "Logo_Purple": "884394", "Logo_Red": "EB3F31",
        "Logo_Violet": "A456A6"}


def dress(o):
    """Swap the named slots for preview materials that use the real surfaces."""
    import surfaces
    lin = lambda h: tuple(((int(h[i:i + 2], 16) / 255 + 0.055) / 1.055) ** 2.4 for i in (0, 2, 4))
    for i, m in enumerate(o.data.materials):
        slot = m.name.split(".")[0]
        key = "pv_" + slot
        pm = bpy.data.materials.get(key)
        if not pm:
            if slot in FLAT:
                pm = bpy.data.materials.new(key)        # clean enamel: the logo should not look battered
                pm.use_nodes = True
                b = pm.node_tree.nodes["Principled BSDF"]
                b.inputs["Base Color"].default_value = (*lin(FLAT[slot]), 1)
                b.inputs["Roughness"].default_value = 0.35
            elif slot == "Accent":
                pm = surfaces.surface_material(bpy, "Paint", lin("7B3F98"))
            elif slot == "Frame":
                pm = surfaces.surface_material(bpy, "Paint", lin("FF7A00"))
            elif slot in ("Deck", "Steel"):
                pm = surfaces.surface_material(bpy, {"Deck": "Timber", "Steel": "Galvanised"}[slot])
            else:
                pm = bpy.data.materials.new(key)
                pm.use_nodes = True
                b = pm.node_tree.nodes["Principled BSDF"]
                b.inputs["Roughness"].default_value = 0.9
                b.inputs["Base Color"].default_value = (0.85, 0.87, 0.9, 1)
                if slot == "Glow":
                    b.inputs["Base Color"].default_value = (0, 0, 0, 1)
                    b.inputs["Emission Color"].default_value = (1.0, 0.50, 0.08, 1)
                    b.inputs["Emission Strength"].default_value = 1.3
            pm.name = key
        o.data.materials[i] = pm


def preview(label, names):
    """Each model twice: straight on (what the game camera sees) and turned three-quarters from above."""
    import surfaces
    reset()
    sc = bpy.context.scene
    x = 0.0
    items = []
    for n in names:
        for turn in TURNS.get(label, ((0, 0), (0.42, -0.65))):
            o = load(n)[0]
            dress(o)
            pts = [Euler((turn[0], 0, 0)).to_matrix() @ (Euler((0, 0, turn[1])).to_matrix() @ (o.matrix_world @ v.co))
                   for v in o.data.vertices]
            w = max(abs(p.x) for p in pts)
            h = max(abs(p.z) for p in pts)
            items.append((o, turn, w, h))
    cols = 2
    cw, ch = max(i[2] for i in items) * 2.15, max(i[3] for i in items) * 2.25
    rows = math.ceil(len(items) / cols)
    for k, (o, turn, w, h) in enumerate(items):
        base = o.matrix_world.copy()
        o.matrix_world = (Matrix.Translation((((k % cols) - (cols - 1) / 2) * cw, 0, ((rows - 1) / 2 - k // cols) * ch))
                          @ Matrix.Rotation(turn[0], 4, "X") @ Matrix.Rotation(turn[1], 4, "Z") @ base)
    span = max(cw * cols, ch * rows * 4 / 3) * 1.04
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c"))
    cam.data.lens = 70
    cam.location, cam.rotation_euler = (0, -span * 70 / 36, 0), (math.pi / 2, 0, 0)
    cam.data.clip_end = 1000
    sc.collection.objects.link(cam)
    sc.camera = cam

    def area(loc, size, power, colour):
        d = bpy.data.lights.new("a", "AREA")
        d.size, d.energy, d.color = size * span, power * span * span, colour
        l = bpy.data.objects.new("a", d)
        l.location = Vector(loc) * span
        l.rotation_euler = (-l.location).to_track_quat("-Z", "Y").to_euler()
        sc.collection.objects.link(l)
    area((-0.8, -0.9, 1.0), 0.35, 34, (1.0, 0.88, 0.72))
    area((1.1, -0.5, 0.2), 0.6, 9, (0.60, 0.72, 1.0))
    area((0.3, 0.9, 0.9), 0.5, 7, (0.75, 0.82, 1.0))
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.10, 0.12, 0.18, 1)
    surfaces.render(bpy, sc, os.path.join(PREVIEWS, label + ".png"))


# (tilt towards the viewer, spin) for the two views; default is straight on plus three-quarter
TURNS = {"LogoPyramid": ((0.52, 0), (0.25, -0.5)), "Debris_1": ((0.95, 0), (0.42, -0.65))}
GROUPS = {"LogoPyramid": ["LogoPyramid"], "Pickups_1": ["Pickup_Wide", "Pickup_SlowMo"],
          "Pickups_2": ["Pickup_Auto", "Pickup_Bonus"], "Debris_1": ["Debris_Tube", "Debris_Plank", "Debris_Brace"],
          "Debris_2": ["Debris_Clamp"], "Clouds": ["Cloud_A", "Cloud_B", "Cloud_C"]}


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    flags = {a for a in args if a.startswith("--")}
    names = [a for a in args if not a.startswith("--")] or list(MODELS)
    for n in names:
        if "--no-build" not in flags:
            reset()
            export(MODELS[n]())
        if "--verify" in flags:
            verify(n)
    if "--preview" in flags:
        for label, members in GROUPS.items():
            if any(m in names for m in members):
                preview(label, members)


if __name__ == "__main__":
    main()
