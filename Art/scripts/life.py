"""Radian Tower Stacker: things that move by themselves. A jointed crew, their climbing platform, a helicopter, a
drone and gulls. Uses the mesh kernel, checks and exporter in site.py.

blender.exe -b --factory-startup -P Art/scripts/life.py -- [Name ...] [--no-render]

Jointed parts have their origin at the joint and hang straight down from it (rotors and wings: the hub).
Exports to Assets/Resources/Models/Life/<Name>.fbx. FRONT is Blender -Y, Z up, metres.
"""
import importlib.util, math, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("radian_site", os.path.join(HERE, "site.py"))
kit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kit)
V, PI, ring, bpy = kit.V, kit.PI, kit.ring, kit.bpy
kit.OUT = os.path.join(kit.ROOT, "Assets", "Resources", "Models", "Life")
kit.PREVIEW = os.path.join(kit.ROOT, "Art", "previews", "life")
HIP = .9


# ------------------------------------------------------------------------------------------------------ crew
def Crew_Torso(g):
    with g.at((0, 0, -HIP)):
        g.grid([kit.torso_ring(z) for z in (.8, .84, .9, .96)], "Fabric", sv=80)
        g.grid([kit.torso_ring(z, .012) for z in (.93, .96, 1.06, 1.2, 1.32, 1.4, 1.455, 1.48)], "Orange", sv=80)
        g.path([(0, .04, 1.44), (0, .043, 1.5), (0, .044, 1.525)], [.098, .078, .07], "Accent", 14)
        for z in (1.03, 1.15):
            g.grid([kit.torso_ring(a, e) for a, e in ((z, .006), (z, .018), (z + .03, .018), (z + .03, .006))], "Glow", sv=30, caps=(0, 0), cv=True)
        for x in (-.125, .095):
            for back in (False, True): kit.torso_strip(g, x, x + .03, (1.17, 1.24, 1.32, 1.4, 1.44), .018, back, "Glow")
        kit.torso_strip(g, -.009, .009, (.94, 1.06, 1.2, 1.32, 1.4, 1.45), .017, False, "DarkMetal")
        g.grid([kit.torso_ring(z, e) for z, e in ((.9, .0), (.9, .02), (.945, .02), (.945, .0))], "Rubber", sv=30, caps=(0, 0), cv=True)
        g.box((0, -.158, .922), (.06, .02, .05), "Steel", .006)
        g.box((.2, -.045, .86), (.07, .13, .15), "Rubber", .02)
        g.box((-.196, .06, .865), (.06, .12, .13), "Rubber", .018)
        for s in (-1, 1): g.ball((s * .2, .036, 1.375), .082, "Accent", 12, 7)      # shoulder caps, so a raised arm leaves no hole


def Crew_UpperArm(g):
    g.path([(0, 0, .03), (0, 0, -.06), (0, 0, -.16), (0, 0, -.27)], [.06, .078, .068, .06], "Accent", 12)
    g.ball((0, 0, -.27), .06, "Accent", 12, 6)


def Crew_Forearm(g):
    g.ball((0, 0, 0), .059, "Accent", 12, 6)
    g.path([(0, 0, 0), (0, 0, -.1), (0, 0, -.125)], [.058, .06, .054], "Accent", 12)
    g.path([(0, 0, -.1), (0, 0, -.18), (0, 0, -.24)], [.046, .043, .036], "Skin", 10)
    kit.glove(g, (0, 0, -.25), V((0, 0, -1)), 1)


def Crew_Thigh(g):
    g.ball((0, 0, 0), .105, "Fabric", 12, 7)
    g.path([(0, 0, 0), (0, -.005, -.14), (0, -.01, -.3), (0, -.01, -.43)], [.105, .104, .092, .083], "Fabric", 12)
    g.ball((0, -.01, -.43), .083, "Fabric", 12, 7)


def Crew_Shin(g):
    g.ball((0, 0, 0), .081, "Fabric", 12, 7)
    g.path([(0, 0, 0), (0, .012, -.14), (0, .02, -.29)], [.081, .084, .09], "Fabric", 12)
    g.ball((0, -.055, -.005), (.06, .05, .085), "Rubber", 14, 6)
    with g.at((0, .0, -.465)):
        g.path([(0, .01, .08), (0, .012, .2)], [.068, .064], "Rubber", 12)
        g.grid([ring((0, y, z), w, h, 12, 2.6, ((1, 0, 0), (0, 0, 1))) for y, z, w, h in
                ((.095, .075, .035, .045), (.075, .08, .062, .06), (0, .085, .068, .075), (-.08, .075, .07, .058), (-.15, .065, .068, .045), (-.185, .06, .042, .028))],
               "Rubber", sv=80)
        g.box((0, -.055, .017), (.135, .29, .034), "DarkMetal", .012)


# ------------------------------------------------------------------------------------------------------ climbing platform
W, D = 4.4, 1.5


def Climber_Platform(g):
    """Origin on the deck. The mast passes behind it, at y = +1.15."""
    for i in range(6): g.box((0, -D / 2 + .125 + i * .25, -.03), (W - .1, .235, .05), "Deck", .006)
    for y in (-D / 2 + .05, D / 2 - .05): g.box((0, y, -.12), (W, .1, .13), "Hazard", .015)
    for i in range(5): g.box((-W / 2 + .2 + i * (W - .4) / 4, 0, -.12), (.09, D - .2, .1), "DarkMetal", .01)
    for x in (-W / 2 + .05, W / 2 - .05):
        g.box((x, 0, -.12), (.1, D - .02, .13), "Hazard", .015)
        for z in (.55, 1.08): g.tube((x, -D / 2 + .06, z), (x, D / 2 - .06, z), .028, "Hazard", 8)
    n = 5
    for y in (-D / 2 + .05, D / 2 - .05):
        for i in range(n):
            x = -W / 2 + .05 + i * (W - .1) / (n - 1)
            g.tube((x, y, -.06), (x, y, 1.1), .032, "Hazard", 8, bev=.01)
        for z in (.55, 1.08): g.tube((-W / 2 + .05, y, z), (W / 2 - .05, y, z), .028, "Hazard", 8)
    g.box((0, -D / 2 - .035, .2), (W - .1, .05, .62), "Purple", .012)               # name board
    g.box((0, -D / 2 - .066, .2), (W - .3, .016, .46), "White", .004)
    g.box((0, 1.15, .3), (1.0, .34, .85), "Orange", .04)                             # drive unit round the mast
    g.box((0, .86, .15), (.7, .3, .5), "DarkMetal", .03)
    for x in (-.3, .3): g.tube((x, .8, .5), (x, 1.05, .5), .09, "Steel", 12)
    g.box((1.35, .45, .16), (.6, .34, .32), "Hazard", .03)                           # toolbox
    g.box((1.35, .45, .345), (.2, .05, .05), "DarkMetal", .008)
    for x in (-W / 2 + .05, W / 2 - .05):                                            # corner lamps
        g.tube((x, -D / 2 + .05, 1.1), (x, -D / 2 + .05, 1.18), .045, "DarkMetal", 10)
        g.ball((x, -D / 2 + .05, 1.22), .065, "Glow", 10, 6)


def Climber_Mast(g):
    """One 3 m length of lattice mast, origin at its bottom centre."""
    s, h = .26, 3.0
    for x in (-s, s):
        for y in (-s, s): g.tube((x, y, .004), (x, y, h - .004), .045, "Hazard", 8, caps=False)
    for k in range(4):
        z = k * .75
        for a, b in (((-s, -s), (s, -s)), ((s, -s), (s, s)), ((s, s), (-s, s)), ((-s, s), (-s, -s))):
            g.tube((*a, z + .02), (*b, z + .02), .022, "Steel", 6)
            g.tube((*a, z + .05), (*b, z + .73), .018, "Steel", 6)
    g.box((0, -s - .03, h / 2), (.05, .05, h - .01), "DarkMetal", .008)              # drive rack


def Crew_Sign(g):
    """Placard on two poles, carried by the pair on the platform. Origin midway between the hands that hold it."""
    w, h, z = 3.9, 2.75, 2.13
    g.box((0, 0, z), (w - .06, .05, h - .06), "Purple", .012)
    for s in (-1, 1):
        g.box((0, 0, z + s * (h / 2 - .04)), (w, .09, .08), "Hazard", .015)
        g.box((s * (w / 2 - .04), 0, z), (.08, .09, h - .16), "Hazard", .015)
        g.tube((s * 1.1, .055, -.42), (s * 1.1, .055, z + h / 2 - .1), .026, "Steel", 10, bev=.008)
        for k in (-1, 1): g.box((s * 1.1, .07, z + k), (.16, .05, .07), "DarkMetal", .01)      # clamps


# ------------------------------------------------------------------------------------------------------ helicopter
HULL = [(-3.35, .06, .05, .98), (-3.15, .42, .36, 1.0), (-2.6, .82, .72, 1.12), (-1.7, 1.06, 1.0, 1.32), (-.6, 1.14, 1.12, 1.42), (.6, 1.12, 1.1, 1.44),
        (1.6, .92, .94, 1.52), (2.4, .56, .62, 1.7), (3.1, .32, .36, 1.84)]


def Heli_Body(g):
    n = 28
    def paint(i, j):
        a = 360 * (j + .5) / n
        if i <= 3 and 14 < a < 166 and not 84 < a < 96: return "Glass"
        if 4 <= i <= 5 and (16 < a < 44 or 136 < a < 164): return "Glass"
        return "Purple" if a > 196 and a < 344 else "Hazard" if a > 180 else "White"
    g.grid([ring((0, y, z), w, h, n, 2.4, ((1, 0, 0), (0, 0, 1))) for y, w, h, z in HULL], "White", sv=60, rowmat=paint)
    g.path([(0, 2.9, 1.82), (0, 4.6, 1.98), (0, 6.6, 2.12)], [.33, .23, .15], "White", 16)
    g.path([(0, 4.9, 2.006), (0, 5.3, 2.035)], [.226, .213], "Purple", 16)
    with g.at((0, 6.2, 2.1), (0, 0, 90)): g.prism([(0, -.1), (.7, -.1), (1.15, 1.35), (.7, 1.35)], -.05, .05, "Purple", .02)
    with g.at((0, 6.2, 1.4), (0, 0, 90)): g.prism([(.25, 0), (.6, 0), (.7, .7), (.1, .7)], -.04, .04, "Purple", .02)
    g.box((0, 5.5, 2.06), (2.0, .42, .05), "White", .015)
    for s in (-1, 1): g.box((s * 1.0, 5.52, 2.1), (.05, .62, .5), "Purple", .015)
    g.box((0, .3, 2.62), (.95, 2.0, .42), "White", .12)                                # engine housing
    for s in (-1, 1): g.tube((s * .3, 1.25, 2.62), (s * .34, 1.65, 2.66), .14, "DarkMetal", 12)
    g.tube((0, 0, 2.75), (0, 0, 3.24), .09, "Steel", 10)
    for s in (-1, 1):                                                                  # skids
        g.path(kit.bend([(s * 1.05, -2.6, -.02), (s * 1.05, -2.2, -.3), (s * 1.05, 1.5, -.3)], .3), .055, "DarkMetal", 8)
        for y in (-1.5, .8): g.path([(s * .6, y, .5), (s * .95, y, .15), (s * 1.05, y, -.3)], .045, "DarkMetal", 8)
    g.ball((0, -2.5, .42), (.16, .16, .12), "Glow", 12, 7)                              # landing light
    for s in (-1, 1): g.ball((s * 1.03, 5.52, 2.38), .05, "Glow", 8, 5)


def Heli_Rotor(g):
    """Main rotor, origin at the hub, spins about Z."""
    g.lathe([(.0, -.1), (.2, -.1), (.24, 0), (.14, .1), (0, .12)], "DarkMetal", 14)
    for k in range(4):
        with g.at(rot=(0, 0, 90 * k)):
            g.box((.4, 0, 0), (.6, .1, .06), "Steel", .012)
            g.box((2.6, 0, 0), (3.9, .26, .035), "DarkMetal", .01, (3, 0, 0))
            g.box((4.8, 0, 0), (.5, .26, .036), "Hazard", .01, (3, 0, 0))


def Heli_TailRotor(g):
    """Origin at the hub, spins about X."""
    g.tube((-.08, 0, 0), (.08, 0, 0), .08, "Steel", 10)
    for k in range(3):
        with g.at(rot=(120 * k, 0, 0)):
            g.box((0, 0, .46), (.03, .14, .7), "DarkMetal", .008)
            g.box((0, 0, .87), (.031, .14, .12), "Hazard", .008)


# ------------------------------------------------------------------------------------------------------ drone and gull
def Drone_Body(g):
    g.box((0, 0, 0), (.34, .5, .14), "DarkMetal", .045)
    g.box((0, .02, .078), (.2, .3, .04), "Hazard", .015)
    for sx in (-1, 1):
        for sy in (-1, 1):
            g.tube((sx * .12, sy * .16, .02), (sx * .44, sy * .42, .05), .026, "DarkMetal", 8)
            g.tube((sx * .44, sy * .42, .0), (sx * .44, sy * .42, .12), .045, "Steel", 10, bev=.008)
        g.path(kit.bend([(sx * .13, -.12, -.05), (sx * .24, -.12, -.24), (sx * .24, .16, -.24), (sx * .13, .16, -.05)], .05), .013, "Steel", 6)
        g.ball((sx * .44, -.42, -.01), .03, "Glow", 8, 5)
    g.tube((0, -.17, -.07), (0, -.17, -.12), .03, "Steel", 8)
    g.ball((0, -.19, -.16), .075, "White", 12, 7)
    g.tube((0, -.24, -.16), (0, -.275, -.16), .042, "Glass", 12)


def Drone_Rotor(g):
    g.tube((0, 0, -.01), (0, 0, .03), .025, "DarkMetal", 8)
    for s in (-1, 1): g.box((s * .15, 0, .015), (.27, .04, .008), "White", .002, (6 * s, 0, 0))


def Gull_Body(g):
    g.grid([ring((0, y, z), w, h, 12, 2, ((1, 0, 0), (0, 0, 1))) for y, w, h, z in
            ((-.30, .012, .012, .035), (-.27, .045, .045, .04), (-.21, .06, .06, .045), (-.14, .06, .06, .03), (-.03, .085, .08, .0), (.1, .075, .065, .0), (.2, .04, .035, .01))], "White", sv=90)
    g.path([(0, -.29, .035), (0, -.33, .03), (0, -.36, .02)], [.018, .013, .004], "Orange", 8)
    with g.at((0, .19, .012), (-90, 0, 0)): g.prism([(-.035, 0), (.035, 0), (.085, -.18), (-.085, -.18)], -.007, .007, "White", .002)
    for s in (-1, 1): g.ball((s * .052, -.235, .058), .009, "Rubber", 6, 4)


def Gull_Wing(g):
    """The wing on +X, origin at the shoulder. The game mirrors it for the other side."""
    rows = [(0, -.09, .1, .022), (.14, -.12, .08, .02), (.3, -.13, .05, .016), (.46, -.09, .055, .012), (.6, -.03, .06, .009), (.72, .05, .075, .004)]
    g.grid([[V((x, a, 0)), V((x, (a + b) / 2, t)), V((x, b, 0)), V((x, (a + b) / 2, -t * .4))] for x, a, b, t in rows], "Steel", sv=60, su=60,
           rowmat=lambda i, j: "DarkMetal" if i >= 4 else "Steel")


kit.MODELS = {
    "Crew_Torso": (Crew_Torso, 2600, None), "Crew_UpperArm": (Crew_UpperArm, 400, None), "Crew_Forearm": (Crew_Forearm, 900, None),
    "Crew_Thigh": (Crew_Thigh, 700, None), "Crew_Shin": (Crew_Shin, 1200, None),
    "Crew_Sign": (Crew_Sign, 1500, None),
    "Climber_Platform": (Climber_Platform, 6000, None), "Climber_Mast": (Climber_Mast, 1500, (None, None, 3)),
    "Heli_Body": (Heli_Body, 6000, None), "Heli_Rotor": (Heli_Rotor, 900, None), "Heli_TailRotor": (Heli_TailRotor, 500, None),
    "Drone_Body": (Drone_Body, 2500, None), "Drone_Rotor": (Drone_Rotor, 200, None),
    "Gull_Body": (Gull_Body, 700, None), "Gull_Wing": (Gull_Wing, 200, None)}


def sheet():
    """Everything on one picture, the crew assembled in a cheer."""
    kit.clear()
    sc = kit.studio((1500, 900), 32)
    made = {}
    def put(name, m):
        if name not in made: made[name] = kit.build(name)[0]
        o = made[name].copy()
        sc.collection.objects.link(o)
        o.matrix_world = m
    from mathutils import Matrix, Euler
    T = lambda x=0, y=0, z=0, rx=0, ry=0, rz=0, s=(1, 1, 1): Matrix.LocRotScale(V((x, y, z)), Euler([math.radians(a) for a in (rx, ry, rz)]), V(s))
    def crew(x, y, z, arm, leg):
        root = T(x, y, z + HIP)
        put("Crew_Torso", root)
        for s in (-1, 1):
            a = root @ T(s * .235, .04, .47, -arm[0], -s * arm[1])
            put("Crew_UpperArm", a); put("Crew_Forearm", a @ T(0, 0, -.27, -arm[2]))
            t = root @ T(s * .1, 0, 0, -leg[0] * s)
            put("Crew_Thigh", t); put("Crew_Shin", t @ T(0, 0, -.43, leg[1]))
    crew(-1, 0, 0, (165, 14, 20), (0, 0)); crew(.6, 0, 0, (30, 8, 70), (30, 30))
    put("Climber_Platform", T(0, 0, 0))
    for k in (0, 1): put("Climber_Mast", T(0, 1.15, -3 + k * 3))
    put("Heli_Body", T(9, 3, 1.5, rz=50)); put("Heli_Rotor", T(9, 3, 4.75, rz=20)); put("Heli_TailRotor", T(9, 3, 1.5, rz=50) @ T(.22, 6.75, 2.15))
    put("Drone_Body", T(-3.6, -1, 2.2, s=(2, 2, 2)))
    for sx in (-1, 1):
        for sy in (-1, 1): put("Drone_Rotor", T(-3.6 + sx * .88, -1 + sy * .84, 2.45, rz=30, s=(2, 2, 2)))
    for i, f in enumerate((25, -20)):
        r = T(-4.6 + i * 1.9, -1, .4, rz=60, s=(2, 2, 2))
        put("Gull_Body", r)
        put("Gull_Wing", r @ T(.05, 0, .03, ry=-f)); put("Gull_Wing", r @ T(-.05, 0, .03, ry=f, s=(-1, 1, 1)))
    for o in made.values(): o.hide_render = True
    kit.light("SUN", (6, -10, 12), (0, 0, 0), 4, (1, .95, .85)); kit.light("AREA", (-10, -8, 6), (0, 0, 1), 900, (.6, .75, 1), 6)
    kit.camera((2, -17, 3.4), (2.2, 0, 1.5), 42)
    os.makedirs(kit.PREVIEW, exist_ok=True)
    sc.render.filepath = os.path.join(kit.PREVIEW, "life.png")
    bpy.ops.render.render(write_still=True)


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    names = [a for a in args if not a.startswith("--")] or list(kit.MODELS)
    kit.clear()
    ok = True
    for n in names:
        o, g = kit.build(n)
        ok &= kit.check(o, g, n)
        kit.export(o)
    if "--no-render" not in args: sheet()
    print("DONE", "ok" if ok else "WITH FAILURES", flush=True)
    if not ok: sys.exit(1)


main()
