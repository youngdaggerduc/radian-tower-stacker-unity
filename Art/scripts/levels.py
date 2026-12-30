"""Radian Tower Stacker: scenery for the levels. Rigs, ships and the quay for the yard, icicles for the ice line and
a satellite for space. Uses the mesh kernel, checks and exporter in site.py.

blender.exe -b --factory-startup -P Art/scripts/levels.py -- [Name ...] [--no-render]

Rigs and ships are built at the size they have in the game, about 2/5 of life, because they stand nearer than they look.
Their origin is on the waterline. Exports to Assets/Resources/Models/Levels/<Name>.fbx. FRONT is Blender -Y, Z up, metres.
"""
import importlib.util, math, os, random, sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("radian_site", os.path.join(HERE, "site.py"))
kit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kit)
V, PI, ring, bpy = kit.V, kit.PI, kit.ring, kit.bpy
kit.OUT = os.path.join(kit.ROOT, "Assets", "Resources", "Models", "Levels")
kit.PREVIEW = os.path.join(kit.ROOT, "Art", "previews", "levels")


# ------------------------------------------------------------------------------------------------------ parts
def truss(g, a, b, half, bays, mat, r=.09, taper=1.0, n=5):
    """A square lattice column from a to b, tapering, with one diagonal per face and bay."""
    a, b = V(a), V(b)
    d = (b - a).normalized()
    u = d.orthogonal().normalized() if abs(d.z) < .9 else V((1, 0, 0))
    w = d.cross(u).normalized()
    P = [[a + (b - a) * (i / bays) + (u * sx + w * sy) * half * (1 + (taper - 1) * i / bays) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
         for i in range(bays + 1)]
    for k in range(4): g.tube(P[0][k], P[-1][k], r, mat, n)
    for i in range(bays):
        for k in range(4):
            q = (k + 1) % 4
            g.tube(P[i][k], P[i + 1][q] if i % 2 else P[i + 1][k], r * .55, mat, 4) if i % 2 else g.tube(P[i][q], P[i + 1][k], r * .55, mat, 4)
            g.tube(P[i + 1][k], P[i + 1][q], r * .55, mat, 4)


def rail(g, x0, x1, y, z, mat="Hazard", h=.5):
    n = max(1, round((x1 - x0) / 1.4))
    for i in range(n + 1): g.tube((x0 + (x1 - x0) * i / n, y, z), (x0 + (x1 - x0) * i / n, y, z + h), .03, mat, 4)
    g.tube((x0, y, z + h), (x1, y, z + h), .035, mat, 4)


def windows(g, x0, x1, y, z, n, w=.32, h=.26):
    """A lit row on a wall facing the camera."""
    for i in range(n): g.box((x0 + (x1 - x0) * (i + .5) / n, y, z), (w, .05, h), "Glow", .01)


def hull(g, L, half, depth, draught, mat, bow=.22, sheer=.9, boot="Logo_Red"):
    """Bow at +X. The lower strake is painted in the boot colour; the waterline is z = 0."""
    rows = []
    for t in (0, .02, .08, .5, 1 - bow, 1 - bow * .55, 1 - bow * .22, 1):
        k = 1.0 if t <= 1 - bow else max(.02, 1 - ((t - 1 + bow) / bow) ** 2.1)
        k *= .84 if t == 0 else .94 if t == .02 else 1
        x, top = -L / 2 + L * t, depth + sheer * max(0, (t - .72) / .28) ** 2
        low = max(.02, k * (.92 if t < 1 - bow else .92 - .55 * (t - 1 + bow) / bow))       # flared bow
        rake = 0 if t < .9 else (t - .9) * L * .32
        rows.append([(x, -half * k, top), (x - rake * .5, -half * low, .28), (x - rake, -half * low * .96, -draught),
                     (x - rake, half * low * .96, -draught), (x - rake * .5, half * low, .28), (x, half * k, top)])
    g.grid(rows, mat, su=35, sv=40, rowmat=lambda i, j: boot if j in (1, 2, 3) else "DarkMetal" if j == 5 else mat)


# ------------------------------------------------------------------------------------------------------ rigs and ships
def OilRig(g):
    """Fixed platform: braced jacket, two decks, derrick, flare boom, helideck and cranes with short booms."""
    X, Y, Z0 = 8.5, 5.5, 8.2
    legs = [(sx * X, sy * Y) for sx in (-1, 1) for sy in (-1, 1)]
    for x, y in legs:
        g.tube((x * 1.12, y * 1.12, -2), (x, y, Z0), .62, "Hazard", 12)
        g.tube((x * 1.115, y * 1.115, -1.2), (x * 1.085, y * 1.085, 1.1), .70, "DarkMetal", 12)            # splash zone
    leg = lambda x, y, z: V((x * (1.12 - .12 * (z + 2) / (Z0 + 2)), y * (1.12 - .12 * (z + 2) / (Z0 + 2)), z))
    for z in (1.8, 5.0):
        for a, b in ((0, 1), (2, 3), (0, 2), (1, 3)): g.tube(leg(*legs[a], z), leg(*legs[b], z), .22, "Hazard", 8)
    for a, b in ((0, 2), (1, 3), (0, 1), (2, 3)):
        g.tube(leg(*legs[a], 1.8), leg(*legs[b], 5.0), .19, "Hazard", 8); g.tube(leg(*legs[a], 5.0), leg(*legs[b], 7.8), .19, "Hazard", 8)
    for i in range(5): g.tube((-2 + i, 0, -2), (-2 + i, 0, Z0), .17, "Steel", 6)                         # conductors
    # decks
    for z, w, d in ((Z0 + .35, 21, 14), (Z0 + 4.0, 19.5, 13)):
        g.box((0, 0, z), (w, d, .7), "Orange", .06)
        g.box((0, -d / 2 - .05, z), (w - .6, .1, .22), "DarkMetal", .02)
        rail(g, -w / 2 + .1, w / 2 - .1, -d / 2 + .1, z + .35)
        for i in range(6): g.box((-w / 2 + 1.5 + i * (w - 3) / 5, -d / 2 - .1, z - .25), (.4, .16, .16), "Glow", .02)
    for i in range(6):
        for y in (-5.8, 5.8): g.tube((-8.6 + i * 3.44, y, Z0 + .6), (-8.6 + i * 3.44, y, Z0 + 3.8), .16, "Steel", 6)
    # process gear between the decks
    for x, r, l in ((-6.5, .85, 3.4), (-1.6, .7, 3.0), (3.2, .9, 3.6)):
        g.tube((x - l / 2, -4.2, Z0 + 1.9), (x + l / 2, -4.2, Z0 + 1.9), r, "White", 14, bev=.25)
        for s in (-1, 1): g.box((x + s * l * .3, -4.2, Z0 + 1.0), (.3, 1.1, .7), "DarkMetal", .02)
    for z in (1.0, 1.35, 3.1): g.tube((-9, -5.1, Z0 + z), (9, -5.1, Z0 + z), .1, "Hazard" if z > 3 else "Steel", 6)
    g.box((7.6, -3.6, Z0 + 1.9), (2.6, 3.4, 2.4), "Purple", .05)
    T = Z0 + 4.35
    # quarters with a helideck on the left
    for k in range(3):
        g.box((-6.6, -1.4, T + .95 + k * 1.75), (5.6 - k * .5, 7.0, 1.65), "White", .06)
        windows(g, -9.0 + k * .25, -4.2 - k * .25, -4.93, T + 1.0 + k * 1.75, 7)
    g.box((-6.6, -4.96, T + 1.88), (5.7, .08, .22), "Purple", .02)
    H = T + 6.6
    for x, y in ((-9, -3.6), (-4.6, -3.6), (-9, .8), (-4.6, .8)): g.tube((x, y, T + 5.2), (x * 1.0, y, H), .14, "Steel", 6)
    with g.at((-7.2, -1.8, H)):
        g.lathe([(3.4, 0), (3.6, .1), (3.6, .3), (3.5, .38)], "DarkMetal", 8, sv=30)
        g.lathe([(2.3, .37), (2.3, .42), (2.0, .42), (2.0, .37)], "Hazard", 24, closed=True)
        for s in (-1, 1): g.box((s * .5, 0, .41), (.22, 1.7, .05), "White", .005)
        g.box((0, 0, .41), (.8, .22, .05), "White", .005)
    # derrick
    g.box((1.6, 0, T + .9), (6.2, 6.2, 1.8), "DarkMetal", .06)
    g.box((1.6, 0, T + 2.0), (6.8, 6.8, .35), "Orange", .04)
    truss(g, (1.6, 0, T + 2.1), (1.6, 0, T + 17), 2.5, 7, "Hazard", .15, .34, 6)
    g.box((1.6, 0, T + 17.2), (2.4, 2.4, .5), "Orange", .05)
    g.tube((1.6, 0, T + 3), (1.6, 0, T + 16.6), .1, "Steel", 6)
    g.box((1.6, 0, T + 11.5), (.8, .8, 1.5), "Hazard", .06)
    g.box((1.6, -1.95, T + 6.2), (3.2, .5, 1.3), "White", .04)                                               # wind wall
    # stubby deck crane, boom at rest over the deck
    g.tube((8.0, -4.6, T), (8.0, -4.6, T + 3.2), .55, "White", 12)
    g.box((8.0, -4.6, T + 3.9), (1.7, 1.6, 1.4), "Orange", .06)
    truss(g, (7.4, -4.6, T + 4.2), (3.2, -5.2, T + 5.6), .3, 5, "Hazard", .06, .6, 4)
    # flare boom out to the right
    truss(g, (9.4, 2.4, T - .4), (18.0, 2.4, T + 5.6), .62, 8, "Steel", .09, .5, 5)
    g.tube((9.4, 2.4, T), (18.4, 2.4, T + 6.4), .13, "DarkMetal", 6)
    g.tube((18.4, 2.4, T + 6.4), (18.6, 2.4, T + 7.3), .2, "DarkMetal", 8, r2=.28)
    for x, y, h, r in ((5.6, 3.6, 2.6, 1.1), (8.2, 3.2, 3.4, .8)):
        with g.at((x, y, T)): g.lathe([(r, 0), (r, h), (r * .6, h + .4), (.02, h + .5)], "White", 14, sv=40)
    for x in (4.9, 5.7): g.tube((x, -3.2, T), (x, -3.2, T + 4.4), .3, "Steel", 10)                           # exhausts


def ContainerShip(g):
    random.seed(11)
    hull(g, 40, 3.3, 3.3, 1.6, "Purple", sheer=1.6)
    D, colours = 3.35, ["Orange", "Hazard", "White", "Purple", "Accent", "Logo_Red", "Orange", "Corrugated"]
    g.box((1.5, 0, D - .05), (31, 5.9, .5), "DarkMetal", .04)
    w, h = 2.55, 1.02
    for bay in range(10):
        x = -9.6 + bay * 2.72
        tiers = (3, 4, 4, 5, 5, 4, 5, 4, 3, 2)[bay]
        for t in range(tiers):
            for k in range(2 if t < tiers - 1 else random.choice((1, 2))):
                g.box((x, -1.45 + k * 2.9, D + .2 + h * (t + .5) + .02 * t), (w, 2.8, h), random.choice(colours), .03)
        g.tube((x + 1.36, -2.85, D), (x + 1.36, -2.85, D + 3.3), .06, "Steel", 4)
    # accommodation aft
    for k in range(5):
        g.box((-14.6, 0, D + .75 + k * 1.3), (4.0 - k * .16, 5.6 - .1 * k, 1.25), "White", .05)
        windows(g, -16.2 + k * .06, -13.0 - k * .06, -2.83 + .05 * k, D + .85 + k * 1.3, 5, .3, .24)
    B = D + 6.7
    g.box((-14.4, 0, B + .55), (3.4, 6.9, 1.1), "White", .05)
    g.box((-14.4, -3.47, B + .7), (3.0, .06, .42), "Glass", .01); g.box((-12.68, 0, B + .7), (.06, 6.2, .42), "Glow", .01)
    g.box((-17.6, 0, D + 3.2), (1.9, 2.4, 6.0), "Orange", .08); g.box((-17.6, 0, D + 6.35), (1.7, 2.2, .5), "DarkMetal", .05)
    g.tube((-14.4, 0, B + 1), (-14.4, 0, B + 3.6), .13, "White", 6); g.box((-14.4, 0, B + 2.7), (.14, 1.8, .18), "Steel", .02)
    g.tube((17.4, 0, D), (17.4, 0, D + 4.6), .14, "White", 6)
    rail(g, -19.2, -16.2, -2.6, D)


def Tanker(g):
    hull(g, 34, 3.0, 2.4, 1.8, "DarkMetal", sheer=1.3)
    D = 2.45
    g.box((1.5, 0, D), (26, 5.3, .3), "Logo_Red", .04)
    for y in (-.5, 0, .5): g.tube((-9, y, D + .8), (13, y, D + .8), .14, "Steel", 6)
    for i in range(9): g.box((-8.6 + i * 2.6, 0, D + .45), (.2, 1.7, .6), "DarkMetal", .02)
    for x in (-4.5, .5, 5.5, 10): g.tube((x, -1.7, D), (x, -1.7, D + .7), .42, "White", 10, bev=.08)
    for y in (-1.9, 1.9): g.tube((2, y, D), (2, y, D + 2.6), .13, "Hazard", 6)
    g.tube((2, -1.9, D + 2.5), (4.4, -1.9, D + 3.1), .09, "Hazard", 6)
    for k in range(4):
        g.box((-12.4, 0, D + .7 + k * 1.25), (4.4 - .5 * k, 5.2 - .15 * k, 1.2), "White", .05)
        windows(g, -14.2 + k * .2, -10.6 - k * .2, -2.63 + .075 * k, D + .8 + k * 1.25, 5, .3, .24)
    g.box((-12.0, 0, D + 5.9), (2.6, 6.2, .9), "White", .05); g.box((-12.0, -3.12, D + 6), (2.2, .06, .38), "Glass", .01)
    g.box((-15.1, 0, D + 2.6), (1.4, 2.0, 5.0), "Purple", .08); g.box((-15.1, 0, D + 5.2), (1.2, 1.8, .4), "DarkMetal", .04)
    g.tube((-12, 0, D + 6.3), (-12, 0, D + 8.4), .11, "White", 6)
    g.tube((14.6, 0, D), (14.6, 0, D + 3.6), .12, "White", 6)
    rail(g, -9, 13, -2.55, D + .1, "Steel", .45)


def SupplyBoat(g):
    """Offshore supply vessel: everything forward, a long open deck aft with scaffold tube and boxes on it."""
    hull(g, 17, 2.0, 1.7, 1.0, "Orange", bow=.3, sheer=1.5)
    D = 1.7
    g.box((-3.2, 0, D), (9.6, 3.5, .16), "Deck", .02)
    for k, (w, d) in enumerate(((4.4, 3.5), (3.6, 3.2), (2.8, 3.4))):
        g.box((4.0 - k * .1, 0, D + .75 + k * 1.15), (w, d, 1.12), "White", .05)
        windows(g, 2.4 + k * .3, 5.4 - k * .4, -d / 2 - .02, D + .85 + k * 1.15, 4, .34, .34)
    g.box((3.8, 0, D + 3.95), (2.9, 3.6, .18), "Purple", .03)
    g.tube((3.4, 0, D + 4), (3.4, 0, D + 6.2), .1, "White", 6); g.box((3.4, 0, D + 5.4), (.12, 1.5, .14), "Steel", .02)
    for y in (-1.1, 1.1): g.tube((1.3, y, D), (1.3, y, D + 3.5), .26, "DarkMetal", 8)
    g.box((-1.6, -.6, D + .75), (2.6, 1.3, 1.3), "Hazard", .04); g.box((-5.0, .5, D + .65), (2.2, 1.3, 1.1), "Purple", .04)
    for i in range(6): g.tube((-7.4, -1.35 + i % 3 * .22, D + .22 + i // 3 * .2), (-3.4, -1.35 + i % 3 * .22, D + .22 + i // 3 * .2), .09, "Steel", 6)
    for s in (-1, 1): g.box((-3.2, s * 1.82, D + .3), (9.6, .1, .6), "Orange", .02)


# ------------------------------------------------------------------------------------------------------ the edge of the yard
def Quay(g):
    """Eight metres of quayside. Origin on the ground at the edge: the yard is towards -Y, the water beyond +Y, 2.2 m down."""
    g.box((0, .1, -1.35), (7.98, 1.3, 2.7), "Concrete", .03)
    g.box((0, .55, .11), (7.98, .5, .3), "Hazard", .04)
    for i in range(9): g.box((-3.55 + i * .89, .29, .11), (.42, .04, .27), "DarkMetal", .005)
    with g.at((2.2, -.05, 0)):                                                                              # bollard
        g.lathe([(.36, -.02), (.36, .06), (.2, .12), (.19, .5), (.33, .6), (.33, .72), (.2, .8)], "DarkMetal", 16, sv=35)
    for x in (-2.6, .4):                                                                                    # tyre fenders
        with g.at((x, .92, -.75), (90, 0, 0)): g.lathe([(.3, -.13), (.56, -.15), (.62, 0), (.56, .15), (.3, .13)], "Rubber", 16, closed=True)
        g.tube((x, .84, -.2), (x, .84, .1), .03, "Steel", 5)


# ------------------------------------------------------------------------------------------------------ ice and space
def IceFringe(g):
    """One metre of frozen deck: a sheet of ice over it, a lip of snow along the edge and icicles below. Origin on the deck's front top edge."""
    g.box((0, .78, .012), (1, 1.54, .024), "Ice", 0)
    random.seed(4)
    n = 9
    rows = []
    for i in range(n):
        x, k = -.5 + i / (n - 1), .75 + .35 * math.sin(i * PI / 4 + .6) ** 2          # joins up with the next one
        if i == n - 1: k = .75 + .35 * math.sin(.6) ** 2
        rows.append([(x, .22, 0), (x, .16, .05 * k), (x, .0, .085 * k), (x, -.07, .04 * k), (x, -.075, -.06 * k), (x, -.02, -.10 * k), (x, .03, -.02)])
    g.grid(rows, "White", sv=70, su=70)
    for i in range(9):
        x = -.45 + i * .112 + random.uniform(-.02, .02)
        l, r = random.choice((.18, .3, .42, .58, .24)) * random.uniform(.85, 1.15), random.uniform(.024, .04)
        g.path([(x, -.045, -.03), (x, -.047, -.05 - l * .3), (x + .006, -.045, -.05 - l * .7), (x + .004, -.045, -.05 - l)], [r, r * .8, r * .42, .003], "Ice", 6)


def Satellite(g):
    g.box((0, 0, 0), (1.7, 1.5, 2.2), "Hazard", .06)
    for z in (-.75, 0, .75): g.box((0, -.77, z), (1.3, .05, .5), "DarkMetal", .02)
    g.box((0, 0, 1.2), (1.3, 1.1, .3), "White", .04)
    for s in (-1, 1):
        g.tube((s * .85, 0, 0), (s * 1.7, 0, 0), .07, "Steel", 8)
        for k in range(3):
            x = s * (2.55 + k * 1.72)
            g.box((x, 0, 0), (1.62, .07, 2.1), "Steel", .02)
            for a in range(3):
                for b in range(4): g.box((x + (a - 1) * .51, -.045, -.76 + b * .505), (.46, .03, .46), "Panel", .008)
            g.box((x, .05, 0), (1.5, .04, 1.9), "White", .01)
    g.tube((0, -.2, 1.3), (0, -.35, 1.9), .08, "Steel", 8)
    with g.at((0, -.5, 2.1), (62, 0, 0)):
        g.lathe([(.05, 0), (.45, .08), (.8, .26), (1.0, .48), (.98, .5), (.76, .3), (.42, .13), (.05, .05)], "White", 24, closed=True)
        g.tube((0, 0, .05), (0, 0, .7), .03, "Steel", 6); g.ball((0, 0, .72), .08, "Orange", 8, 5)
    for x, y in ((-.6, .5), (.6, .5)): g.tube((x, y, -1.1), (x * 1.7, y * 1.5, -2.4), .025, "Steel", 5)
    g.box((0, 0, -1.2), (.9, .9, .25), "DarkMetal", .04)


kit.SLOTS["Accent"] = (0x2E6DF6, 0, .6)
for name, colour in (("Logo_Red", 0xEB3F31), ("Corrugated", 0x4D6F92), ("Panel", 0x1C2F6E)): kit.SLOTS[name] = (colour, 0.0, .5)
kit.MODELS = {
    "OilRig": (OilRig, 16000, None), "ContainerShip": (ContainerShip, 9000, None), "Tanker": (Tanker, 6000, None), "SupplyBoat": (SupplyBoat, 5000, None),
    "Quay": (Quay, 2500, (7.98, None, None)), "IceFringe": (IceFringe, 700, (1, None, None)), "Satellite": (Satellite, 6500, None)}


def sheet():
    kit.clear()
    sc = kit.studio((1700, 1000), 24)
    from mathutils import Matrix, Euler
    def put(name, x, y, z, rz=0, s=1):
        o = kit.build(name)[0]
        o.matrix_world = Matrix.LocRotScale(V((x, y, z)), Euler((0, 0, math.radians(rz))), V((s, s, s)))
    put("OilRig", -14, 10, 0); put("ContainerShip", 20, 6, 0, -14); put("Tanker", 24, -14, 0, 8); put("SupplyBoat", -8, -14, 0, 20)
    put("Quay", -20, -16, 0, 0); put("Satellite", 24, -4, 20, 12, 1.6); put("IceFringe", -30, -18, 4, 0, 6)
    kit.light("SUN", (6, -10, 12), (0, 0, 0), 4, (1, .95, .85)); kit.light("AREA", (-30, -40, 30), (0, 0, 5), 9000, (.6, .75, 1), 20)
    kit.camera((0, -72, 20), (2, 0, 9), 40)
    os.makedirs(kit.PREVIEW, exist_ok=True)
    sc.render.filepath = os.path.join(kit.PREVIEW, "levels.png")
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
