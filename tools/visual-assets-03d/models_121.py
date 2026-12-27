"""1.1.9 Step 02: original scenes of the welcome board, each on the same floating stage and split in layers
(back, hero, front) that the board moves at different speeds. Run it from a copy of this folder; it writes one
.sculta source per colour part plus manifest-121.json for shade_welcome.py.
World: Z is up, the viewer looks from -Y and above; the stage top is z=0 and has radius 1."""
import json
import math
import random


# ---------------------------------------------------------------- Sculta expressions
def fmt(points):
    return ",".join("(" + ",".join(f"{v:.4f}" for v in p) + ")" for p in points)


def at(x, y, z):
    return f"at=({x:.4f},{y:.4f},{z:.4f})"


def flat(points, z0, z1, bevel=0.03, holes=None):
    """Horizontal slab."""
    hole = ",holes=[" + ",".join("[" + fmt(h) + "]" for h in holes) + "]" if holes else ""
    edge = f" | bevel(top_rim,{bevel},segs=3)" if bevel else ""
    return f"extrude2d([{fmt(points)}],{z0:.4f},{z1:.4f}{hole}){edge}"


def upright(points, y, depth, bevel=0.03, holes=None):
    """Plate standing in the XZ plane (points are x, height); its rounded face looks at the viewer."""
    return flat(points, -depth/2, depth/2, bevel, holes) + f" | rot(90,0,0) | move(0,{y:.4f},0)"


def sphere(x, y, z, r, segs=28):
    return f"sphere({r:.4f},segs={segs},rings={segs//2},{at(x, y, z)})"


def box(x, y, z, sx, sy, sz, rot=(0, 0, 0), bevel=0.0):
    edge = f" | bevel(all,{bevel},segs=2)" if bevel else ""
    return f"box({sx:.4f},{sy:.4f},{sz:.4f}){edge} | rot({rot[0]},{rot[1]},{rot[2]}) | move({x:.4f},{y:.4f},{z:.4f})"


def cyl(x, y, z, r, h, rot=(0, 0, 0), segs=40):
    return f"cyl({r:.4f},{h:.4f},segs={segs}) | rot({rot[0]},{rot[1]},{rot[2]}) | move({x:.4f},{y:.4f},{z:.4f})"


def torus(x, y, z, big, small, rot=(0, 0, 0), segs=80):
    return f"torus({big:.4f},{small:.4f},segs={segs},rings=16) | rot({rot[0]},{rot[1]},{rot[2]}) | move({x:.4f},{y:.4f},{z:.4f})"


def revolve(profile, x=0.0, y=0.0, z=0.0, segs=72):
    return f"revolve([{fmt(profile)}],segs={segs}) | move({x:.4f},{y:.4f},{z:.4f})"


def rod(points, r):
    """Round stroke through the points, with ball ends and joints."""
    parts = [sphere(*p, r, 18) for p in points]
    for a, b in zip(points, points[1:]):
        d = [b[i] - a[i] for i in range(3)]
        length = math.sqrt(sum(v*v for v in d))
        tilt = math.degrees(math.acos(d[2]/length))
        turn = math.degrees(math.atan2(d[1], d[0]))
        mid = [(a[i] + b[i])/2 for i in range(3)]
        parts.append(f"cyl({r:.4f},{length:.4f},segs=18) | rot(0,{tilt:.3f},{turn:.3f}) | move({mid[0]:.4f},{mid[1]:.4f},{mid[2]:.4f})")
    return parts


# ---------------------------------------------------------------- 2D outlines
def circle(r, cx=0.0, cy=0.0, n=56):
    return [(cx+r*math.cos(2*math.pi*i/n), cy+r*math.sin(2*math.pi*i/n)) for i in range(n)]


def rrect(w, h, r, cx=0.0, cy=0.0, segs=6):
    points = []
    for ox, oy, a0 in [(w/2-r, h/2-r, 0), (-(w/2-r), h/2-r, 90), (-(w/2-r), -(h/2-r), 180), (w/2-r, -(h/2-r), 270)]:
        for i in range(segs+1):
            a = math.radians(a0 + 90*i/segs)
            points.append((cx+ox+r*math.cos(a), cy+oy+r*math.sin(a)))
    return points


def star(cx, cy, r, inner=0.30, n=4):
    return [(cx+(r if i % 2 == 0 else r*inner)*math.cos(math.pi/n*i + math.pi/2),
             cy+(r if i % 2 == 0 else r*inner)*math.sin(math.pi/n*i + math.pi/2)) for i in range(2*n)]


def shield(scale, cx=0.0, cy=0.0):
    half = [(0.0, 0.80), (0.24, 0.70), (0.46, 0.63), (0.66, 0.60), (0.65, 0.18), (0.57, -0.20), (0.40, -0.50),
            (0.20, -0.70), (0.0, -0.80)]
    points = half + [(-x, y) for x, y in reversed(half[1:-1])]
    return [(x*scale + cx, y*scale + cy) for x, y in points]


def cog(r, teeth, cx=0.0, cy=0.0, phase=0.0, depth=0.20):
    points = []
    step = 2*math.pi/teeth
    for k in range(teeth):
        base = step*k + phase
        for a, rr in [(-0.34, 1 - depth), (-0.20, 1.0), (0.20, 1.0), (0.34, 1 - depth), (0.50, 1 - depth)]:
            points.append((cx+r*rr*math.cos(base + a*step), cy+r*rr*math.sin(base + a*step)))
    return points


def band(r0, r1, a0, a1, cx=0.0, cy=0.0, n=24):
    outer = [(cx+r1*math.cos(math.radians(a0+(a1-a0)*i/n)), cy+r1*math.sin(math.radians(a0+(a1-a0)*i/n))) for i in range(n+1)]
    inner = [(cx+r0*math.cos(math.radians(a1-(a1-a0)*i/n)), cy+r0*math.sin(math.radians(a1-(a1-a0)*i/n))) for i in range(n+1)]
    return outer + inner


def smooth(points, steps=6):
    """Closed Catmull-Rom curve through the points."""
    out, n = [], len(points)
    for i in range(n):
        p0, p1, p2, p3 = (points[(i + k - 1) % n] for k in range(4))
        for s in range(steps):
            u = s/steps
            out.append(tuple(0.5*(2*p1[d] + (p2[d]-p0[d])*u + (2*p0[d]-5*p1[d]+4*p2[d]-p3[d])*u*u
                                  + (3*p1[d]-p0[d]-3*p2[d]+p3[d])*u**3) for d in range(2)))
    return out


def arrow_arc(cx, cz, y, start, end):
    """Arc drawn clockwise from end to start, finished by a pointed head."""
    def polar(r, a):
        return (cx + r*math.cos(math.radians(a)), cz + r*math.sin(math.radians(a)))
    return [upright(band(0.20, 0.265, start, end, cx, cz), y, 0.09, 0.018),
            upright([polar(0.335, start + 4), polar(0.13, start + 4), polar(0.232, start - 36)], y, 0.09, 0.0)]


# ---------------------------------------------------------------- palette (one set of art for every skin)
NAVY = (0.09, 0.17, 0.40)
DECK = (0.14, 0.26, 0.58)
INK = (0.05, 0.10, 0.24)
BLUE = (0.10, 0.50, 1.00)
SKY = (0.32, 0.74, 1.00)
CYAN = (0.30, 0.95, 1.00)
WHITE = (0.94, 0.97, 1.00)
STEEL = (0.62, 0.71, 0.90)
VIOLET = (0.56, 0.42, 1.00)
PINK = (0.96, 0.40, 0.78)
GOLD = (1.00, 0.74, 0.22)
ORANGE = (1.00, 0.52, 0.22)
GREEN = (0.20, 0.86, 0.56)
RED = (1.00, 0.34, 0.40)

SCENES = {}


def scene(name, stage=True):
    layers = {"back": [], "hero": [], "front": []}
    SCENES[name] = layers

    def add(layer, colour, shapes, glow=0.0, metal=False):
        layers[layer].append((colour, shapes if isinstance(shapes, list) else [shapes], glow, metal))

    if stage:
        add("back", NAVY, revolve([(0, -0.30), (0.78, -0.30), (0.98, -0.20), (1.02, -0.10), (0.98, -0.02), (0, -0.02)]))
        add("back", DECK, revolve([(0, -0.04), (0.84, -0.04), (0.88, 0.0), (0, 0.0)]))
        add("back", CYAN, torus(0, 0, -0.10, 1.04, 0.016, segs=120), glow=1.0)
        add("back", VIOLET, torus(0, 0, -0.38, 0.72, 0.012, segs=100), glow=1.0)
    return add


def sparkles(add, spots, colour=CYAN):
    add("front", colour, [upright(star(x, z, r), y, r*0.35, 0.0) for x, y, z, r in spots], glow=0.8)


def motes(add, seed, count, colour):
    """Small floating lights that give the air some depth."""
    rand = random.Random(seed)
    add("front", colour, [sphere(rand.uniform(-1.05, 1.05), rand.uniform(-0.6, 0.6), rand.uniform(0.3, 1.5),
                                 rand.uniform(0.014, 0.028), 10) for _ in range(count)], glow=1.0)


# ---------------------------------------------------------------- 1. welcome: things orbiting the logo
add = scene("intro")
add("back", INK, revolve([(0, 0), (0.46, 0), (0.42, 0.07), (0, 0.07)]))
add("back", CYAN, torus(0, 0, 0.07, 0.40, 0.012), glow=1.0)
add("back", BLUE, torus(0, 0, 0.66, 0.98, 0.009, rot=(0, -13, 0), segs=140), glow=0.9)
add("front", BLUE, upright(shield(0.27, -0.84, 0.95), -0.10, 0.10))
add("front", WHITE, rod([(-0.94, -0.19, 0.95), (-0.86, -0.19, 0.87), (-0.72, -0.19, 1.04)], 0.030))
add("front", GOLD, upright(cog(0.23, 8, 0.86, 1.18), 0.05, 0.10, 0.02, [circle(0.08, 0.86, 1.18, 24)]), metal=True)
add("front", SKY, box(0.66, -0.56, 0.17, 0.12, 0.12, 0.30, bevel=0.025))
add("front", BLUE, box(0.81, -0.50, 0.24, 0.12, 0.12, 0.44, bevel=0.025))
add("front", VIOLET, box(0.96, -0.42, 0.31, 0.12, 0.12, 0.58, bevel=0.025))
add("front", PINK, revolve([(0, -0.15), (0.12, 0.0), (0, 0.15)], -0.76, -0.52, 0.30, segs=6))
add("front", GREEN, box(0.56, 0.30, 1.50, 0.16, 0.16, 0.16, rot=(30, 20, 40), bevel=0.035))
sparkles(add, [(-0.55, -0.2, 1.52, 0.13), (1.02, -0.3, 0.78, 0.09), (-1.05, -0.2, 0.55, 0.07)])
motes(add, 1, 10, SKY)

# ---------------------------------------------------------------- 2. control: shield, padlock and confirmations
add = scene("safety")
add("hero", INK, upright(shield(0.82, 0.0, 0.86), 0.16, 0.16, 0.05))
add("hero", BLUE, upright(shield(0.70, 0.0, 0.87), 0.03, 0.14, 0.06))
add("hero", SKY, upright(shield(0.52, 0.0, 0.88), -0.07, 0.08, 0.04))
add("hero", WHITE, rod([(-0.23, -0.18, 0.90), (-0.06, -0.18, 0.72), (0.27, -0.18, 1.09)], 0.075))
add("front", GOLD, upright(rrect(0.40, 0.34, 0.08, -0.62, 0.28), -0.52, 0.18, 0.045), metal=True)
add("front", STEEL, [upright(band(0.095, 0.150, 0, 180, -0.62, 0.50), -0.52, 0.09, 0.02),
                     box(-0.7425, -0.52, 0.46, 0.055, 0.09, 0.10), box(-0.4975, -0.52, 0.46, 0.055, 0.09, 0.10)], metal=True)
add("front", INK, [upright(circle(0.055, -0.62, 0.30, 24), -0.63, 0.04, 0.0), box(-0.62, -0.63, 0.22, 0.042, 0.04, 0.12)])
for x, z, y in [(0.70, 0.40, -0.45), (0.82, 1.12, -0.20)]:
    add("front", WHITE, upright(rrect(0.34, 0.24, 0.05, x, z), y, 0.06, 0.02))
    add("front", GREEN, rod([(x-0.08, y-0.05, z), (x-0.02, y-0.05, z-0.055), (x+0.09, y-0.05, z+0.06)], 0.026), glow=0.25)
sparkles(add, [(-0.80, -0.2, 1.38, 0.15), (0.48, -0.4, 1.62, 0.09), (-1.02, 0.0, 0.90, 0.07)])
motes(add, 2, 9, SKY)

# ---------------------------------------------------------------- 3. updates and App Center: a crate releasing apps
add = scene("updates")
add("hero", BLUE, box(0, 0, 0.29, 0.92, 0.70, 0.54, bevel=0.05) + " | cut(box(0.80,0.58,0.60,at=(0,0,0.42)))")
add("hero", INK, box(0, 0, 0.12, 0.80, 0.58, 0.06))
add("hero", SKY, [box(-0.60, 0, 0.61, 0.34, 0.70, 0.04, rot=(0, -28, 0), bevel=0.012),
                  box(0.60, 0, 0.61, 0.34, 0.70, 0.04, rot=(0, 28, 0), bevel=0.012)])
add("hero", WHITE, box(0, -0.355, 0.28, 0.30, 0.012, 0.07))
for colour, x, y, z, size, tilt in [(CYAN, -0.30, -0.02, 0.92, 0.30, -14), (VIOLET, 0.16, 0.04, 1.20, 0.34, 10),
                                    (GREEN, 0.34, -0.06, 0.74, 0.24, 18), (ORANGE, -0.20, 0.06, 1.48, 0.22, 16)]:
    add("hero", colour, box(x, y, z, size, size*0.40, size, rot=(0, tilt, 6), bevel=size*0.20))
    add("hero", WHITE, box(x, y - size*0.23, z, size*0.36, 0.02, size*0.36, rot=(0, tilt, 6), bevel=0.008))
add("front", CYAN, arrow_arc(0.78, 0.50, -0.54, 45, 170) + arrow_arc(0.78, 0.50, -0.54, 225, 350), glow=0.4)
add("front", GREEN, cyl(-0.76, -0.52, 0.30, 0.22, 0.12, rot=(90, 0, 0)), glow=0.2)
add("front", WHITE, rod([(-0.76, -0.61, 0.41), (-0.76, -0.61, 0.21)], 0.030)
    + rod([(-0.85, -0.61, 0.29), (-0.76, -0.61, 0.20), (-0.67, -0.61, 0.29)], 0.030))
sparkles(add, [(-0.78, -0.1, 1.30, 0.13), (0.82, 0.0, 1.40, 0.10), (-0.95, -0.3, 0.62, 0.07)])
motes(add, 3, 10, CYAN)

# ---------------------------------------------------------------- 4. maintenance and cleanup: window, wrench, broom
add = scene("maintenance")
add("hero", STEEL, upright(rrect(1.28, 0.98, 0.10, -0.08, 0.86), 0.16, 0.12, 0.035), metal=True)
add("hero", INK, upright(rrect(1.14, 0.70, 0.04, -0.08, 0.79), 0.08, 0.03, 0.0))
add("hero", BLUE, upright(rrect(1.14, 0.14, 0.05, -0.08, 1.23), 0.08, 0.05, 0.012))
for i, colour in enumerate([RED, GOLD, GREEN]):
    add("hero", colour, sphere(-0.55 + 0.09*i, 0.05, 1.23, 0.030, 14), glow=0.3)
for z, w, colour in [(1.00, 0.62, CYAN), (0.82, 0.44, GREEN), (0.64, 0.54, CYAN)]:
    add("hero", colour, rod([(-0.52, 0.05, z), (-0.52 + w, 0.05, z)], 0.032), glow=0.55)
jaw = [(0.27*math.cos(math.radians(a)), 0.27*math.sin(math.radians(a))) for a in range(126, 415, 16)]
jaw += [(0.092, 0.254), (0.092, 0.03), (0.0, -0.03), (-0.092, 0.03), (-0.092, 0.254)]
turned = math.radians(-36)
head = [(0.52 + x*math.cos(turned) - y*math.sin(turned), 0.92 + x*math.sin(turned) + y*math.cos(turned)) for x, y in jaw]
add("hero", GOLD, upright(head, -0.26, 0.14, 0.035), metal=True)
add("hero", GOLD, rod([(0.44, -0.26, 0.79), (0.02, -0.26, 0.22)], 0.085), metal=True)
add("front", ORANGE, rod([(-0.62, -0.42, 1.02), (-0.80, -0.55, 0.36)], 0.036))
add("front", VIOLET, box(-0.815, -0.56, 0.30, 0.30, 0.14, 0.09, rot=(0, -16, 12), bevel=0.02))
add("front", GOLD, [box(-0.93 + 0.052*i, -0.565 + 0.012*i, 0.155 + 0.012*i, 0.036, 0.11, 0.21, rot=(0, -16 + 3*i, 12), bevel=0.008)
                    for i in range(5)])
add("front", SKY, [box(x, y, z, s, s, s, rot=(25, 35, 15), bevel=s*0.22)
                   for x, y, z, s in [(-0.52, -0.66, 0.09, 0.10), (-0.34, -0.70, 0.20, 0.07), (-0.24, -0.62, 0.07, 0.05)]])
sparkles(add, [(0.84, -0.2, 1.42, 0.16), (-0.92, 0.0, 1.45, 0.10), (0.80, -0.5, 0.36, 0.09), (-0.20, -0.3, 1.66, 0.07)])
motes(add, 4, 8, SKY)

# ---------------------------------------------------------------- 5. uninstaller: bin, magnifier and what stayed behind
add = scene("uninstall")
add("hero", BLUE, revolve([(0, 0.04), (0.33, 0.04), (0.37, 0.10), (0.45, 0.90), (0.46, 0.96), (0.40, 0.96), (0.38, 0.90),
                           (0.31, 0.14), (0, 0.14)], -0.18, 0.10, 0.0))
add("hero", SKY, [rod([(-0.18 + 0.355*math.sin(a), 0.10 - 0.355*math.cos(a), 0.18),
                       (-0.18 + 0.428*math.sin(a), 0.10 - 0.428*math.cos(a), 0.80)], 0.028)[i]
                  for a in (-0.62, 0.0, 0.62) for i in range(3)])
add("hero", SKY, box(-0.38, 0.12, 1.20, 0.96, 0.72, 0.09, rot=(0, -20, 0), bevel=0.035))
add("hero", STEEL, box(-0.41, 0.12, 1.29, 0.30, 0.20, 0.08, rot=(0, -20, 0), bevel=0.025), metal=True)
for colour, x, y, z, s in [(VIOLET, -0.06, -0.02, 1.02, 0.17), (PINK, 0.12, 0.10, 1.34, 0.12), (CYAN, 0.02, 0.0, 1.58, 0.08)]:
    add("hero", colour, box(x, y, z, s, s, s, rot=(22, 30, 38), bevel=s*0.2), glow=0.2)
add("front", STEEL, upright(circle(0.33, 0.46, 0.62, 72), -0.46, 0.10, 0.03, [circle(0.255, 0.46, 0.62, 72)]), metal=True)
add("front", CYAN, torus(0.46, -0.515, 0.62, 0.262, 0.012, rot=(90, 0, 0)), glow=0.7)
add("front", WHITE, rod([(0.345, -0.52, 0.705), (0.305, -0.52, 0.640), (0.300, -0.52, 0.585)], 0.017))
add("front", ORANGE, rod([(0.71, -0.46, 0.37), (0.93, -0.46, 0.13)], 0.068))
add("front", VIOLET, box(0.44, -0.30, 0.62, 0.14, 0.14, 0.14, rot=(30, 40, 10), bevel=0.03), glow=0.35)
for colour, x, y, z, s in [(VIOLET, -0.70, -0.46, 0.10, 0.18), (PINK, -0.42, -0.66, 0.07, 0.12), (SKY, 0.08, -0.72, 0.06, 0.10)]:
    add("front", colour, box(x, y, z, s, s, s, rot=(0, 0, 33), bevel=s*0.2))
sparkles(add, [(0.78, -0.3, 1.30, 0.13), (-0.98, -0.2, 0.66, 0.08), (0.56, 0.0, 1.66, 0.07)])
motes(add, 5, 9, VIOLET)

# ---------------------------------------------------------------- 6. monitoring: gauge, live bars and a processor
add = scene("monitor")
add("hero", STEEL, upright(circle(0.68, 0.0, 0.92, 90), 0.18, 0.16, 0.05), metal=True)
add("hero", INK, upright(circle(0.58, 0.0, 0.92, 90), 0.06, 0.06, 0.02))
for a0, a1, colour in [(150, 222, CYAN), (96, 146, GREEN), (42, 92, GOLD), (-40, 38, RED)]:
    add("hero", colour, upright(band(0.40, 0.50, a0, a1, 0.0, 0.92, 16), -0.005, 0.06, 0.0), glow=0.45)
add("hero", WHITE, [upright(circle(0.020, 0.33*math.cos(math.radians(a)), 0.92 + 0.33*math.sin(math.radians(a)), 14),
                            0.015, 0.03, 0.0) for a in range(-30, 211, 30)])
add("hero", WHITE, rod([(0.0, -0.06, 0.92), (0.23, -0.06, 1.21)], 0.030), glow=0.25)
add("hero", BLUE, sphere(0.0, -0.05, 0.92, 0.095))
add("hero", BLUE, rod([(-0.22, 0.20, 0.30), (-0.34, 0.24, 0.06)], 0.06) + rod([(0.22, 0.20, 0.30), (0.34, 0.24, 0.06)], 0.06))
for i, (h, colour) in enumerate([(0.22, SKY), (0.40, BLUE), (0.30, CYAN), (0.56, VIOLET)]):
    add("front", colour, box(-0.90 + 0.17*i, -0.48 - 0.02*i, h/2, 0.125, 0.125, h, bevel=0.028))
add("front", GREEN, box(0.60, -0.56, 0.08, 0.44, 0.44, 0.09, rot=(0, 0, 18), bevel=0.02))
add("front", INK, box(0.60, -0.56, 0.145, 0.27, 0.27, 0.06, rot=(0, 0, 18), bevel=0.02))
add("front", CYAN, box(0.60, -0.56, 0.182, 0.11, 0.11, 0.02, rot=(0, 0, 18)), glow=0.9)
c, s = math.cos(math.radians(18)), math.sin(math.radians(18))
add("front", GOLD, [box(0.60 + u*c - v*s, -0.56 + u*s + v*c, 0.055, 0.05, 0.05, 0.035, rot=(0, 0, 18))
                    for k in range(-2, 3) for u, v in [(k*0.075, 0.245), (k*0.075, -0.245), (0.245, k*0.075), (-0.245, k*0.075)]],
    metal=True)
add("front", PINK, rod([(-0.30, -0.74, 0.14), (-0.14, -0.74, 0.14), (-0.07, -0.74, 0.34), (0.03, -0.74, 0.04),
                        (0.10, -0.74, 0.20), (0.24, -0.74, 0.20)], 0.022), glow=0.85)
sparkles(add, [(-0.82, -0.2, 1.46, 0.12), (0.92, -0.3, 0.62, 0.08)])
motes(add, 6, 9, CYAN)

# ---------------------------------------------------------------- 7. Gaming Boost: an original controller, no brand shapes
add = scene("gaming")
pad_outline = [(-0.80, 0.72), (-0.72, 1.12), (-0.50, 1.28), (-0.22, 1.24), (0.0, 1.17), (0.24, 1.27), (0.54, 1.29),
               (0.76, 1.10), (0.84, 0.68), (0.82, 0.40), (0.68, 0.30), (0.54, 0.38), (0.36, 0.62), (0.10, 0.67),
               (-0.20, 0.64), (-0.34, 0.54), (-0.50, 0.30), (-0.68, 0.24), (-0.80, 0.38)]
add("hero", VIOLET, upright(smooth(pad_outline), 0.05, 0.26, 0.09))
add("hero", INK, upright(rrect(0.34, 0.30, 0.10, 0.02, 0.98), -0.10, 0.05, 0.015))
add("hero", CYAN, [upright(rrect(0.20, 0.028, 0.012, 0.02, z), -0.13, 0.02, 0.0) for z in (1.05, 0.98, 0.91)], glow=0.8)
add("hero", WHITE, upright([(-0.57, 1.11), (-0.45, 1.11), (-0.45, 1.02), (-0.36, 1.02), (-0.36, 0.90), (-0.45, 0.90),
                            (-0.45, 0.81), (-0.57, 0.81), (-0.57, 0.90), (-0.66, 0.90), (-0.66, 1.02), (-0.57, 1.02)],
                           -0.11, 0.08, 0.018))
for colour, dx, dz in [(CYAN, 0.0, 0.14), (PINK, 0.14, 0.0), (GOLD, 0.0, -0.14), (GREEN, -0.14, 0.0)]:
    add("hero", colour, sphere(0.52 + dx, -0.09, 0.96 + dz, 0.068), glow=0.2)
for x, z in [(-0.24, 0.79), (0.28, 0.79)]:
    add("hero", INK, cyl(x, -0.14, z, 0.115, 0.10, rot=(90, 0, 0)))
    add("hero", SKY, cyl(x, -0.21, z, 0.088, 0.06, rot=(90, 0, 0)))
add("front", GOLD, upright([(0.90, 1.90), (0.72, 1.54), (0.86, 1.55), (0.76, 1.28), (1.08, 1.68), (0.92, 1.67), (1.06, 1.90)],
                           -0.30, 0.10, 0.025), glow=0.55)
for i, (h, colour) in enumerate([(0.18, GREEN), (0.28, CYAN), (0.40, SKY)]):
    add("front", colour, box(0.56 + 0.17*i, -0.58, h/2, 0.12, 0.12, h, bevel=0.028), glow=0.2)
add("front", BLUE, revolve([(0, 0), (0.17, 0), (0.17, 0.05), (0.06, 0.09), (0.05, 0.20), (0.14, 0.27), (0.20, 0.44),
                            (0.15, 0.44), (0.11, 0.31), (0, 0.30)], -0.70, -0.52, 0.0, segs=40))
add("front", SKY, [torus(-0.70 + s*0.18, -0.52, 0.36, 0.062, 0.018, rot=(90, 0, 0), segs=32) for s in (-1, 1)])
add("front", GOLD, upright(star(-0.70, 0.62, 0.11, 0.46, 5), -0.52, 0.05, 0.012), glow=0.45)
sparkles(add, [(-0.90, -0.2, 1.42, 0.13), (0.10, -0.2, 1.66, 0.08), (1.04, -0.2, 0.74, 0.08)], PINK)
motes(add, 7, 10, PINK)

# ---------------------------------------------------------------- 8. settings: gears, a switch and colours
add = scene("settings")
add("hero", STEEL, upright(cog(0.60, 10, -0.20, 0.88), 0.14, 0.22, 0.05, [circle(0.22, -0.20, 0.88)]), metal=True)
add("hero", BLUE, upright(circle(0.30, -0.20, 0.88), 0.14, 0.14, 0.03, [circle(0.11, -0.20, 0.88, 32)]))
add("hero", SKY, torus(-0.20, 0.06, 0.88, 0.205, 0.022, rot=(90, 0, 0)), glow=0.5)
add("hero", VIOLET, upright(cog(0.36, 8, 0.58, 1.33, math.pi/16), 0.12, 0.18, 0.035, [circle(0.11, 0.58, 1.33, 28)]))
add("front", GREEN, upright(rrect(0.56, 0.28, 0.132, 0.52, 0.40), -0.50, 0.14, 0.035), glow=0.2)
add("front", WHITE, sphere(0.66, -0.60, 0.40, 0.115))
add("front", STEEL, upright(rrect(0.80, 0.52, 0.09, -0.56, 0.36), -0.50, 0.08, 0.025))
for z, knob, colour in [(0.47, -0.42, CYAN), (0.26, -0.68, VIOLET)]:
    add("front", INK, rod([(-0.86, -0.56, z), (-0.26, -0.56, z)], 0.030))
    add("front", colour, rod([(-0.86, -0.575, z), (knob, -0.575, z)], 0.036), glow=0.5)
    add("front", WHITE, sphere(knob, -0.60, z, 0.075))
for colour, x, z in [(PINK, 0.78, 0.86), (GOLD, 0.93, 0.74), (CYAN, 0.95, 0.96)]:
    add("front", colour, sphere(x, -0.30, z, 0.085), glow=0.2)
sparkles(add, [(-0.86, -0.2, 1.46, 0.13), (0.10, -0.1, 1.64, 0.08), (1.00, -0.2, 1.64, 0.06)])
motes(add, 8, 9, SKY)

# ---------------------------------------------------------------- Settings card badge: a compass
add = scene("badge", stage=False)
add("hero", BLUE, upright(circle(0.92, 0.0, 0.80, 90), 0.10, 0.20, 0.09))
add("hero", WHITE, upright(circle(0.70, 0.0, 0.80, 80), -0.03, 0.08, 0.02))
add("hero", INK, upright(circle(0.60, 0.0, 0.80, 80), -0.08, 0.04, 0.01))
add("hero", RED, upright([(0.36, 1.16), (0.13, 0.67), (-0.13, 0.93)], -0.16, 0.08, 0.02))
add("hero", SKY, upright([(-0.36, 0.44), (0.13, 0.67), (-0.13, 0.93)], -0.16, 0.08, 0.02))
add("hero", GOLD, sphere(0.0, -0.20, 0.80, 0.09), metal=True)

# ---------------------------------------------------------------- list bullet: a small gem
add = scene("bullet", stage=False)
add("hero", CYAN, revolve([(0, -0.9), (0.72, 0.0), (0, 0.9)], 0.0, 0.0, 0.0, segs=4) + " | rot(0,0,18)", glow=0.25)

# ---------------------------------------------------------------- 1.2.0 What's New: a launch, a gift and rising bars
def lean(shape, turn, x, y, z):
    """Tilts a shape built around the origin, then puts it in place."""
    return f"{shape} | rot(0,{turn},0) | move({x:.4f},{y:.4f},{z:.4f})"


def rocket(add, layer, turn, x, y, z, k=1.0):
    def part(profile, segs=56):
        return lean(revolve([(r*k, h*k) for r, h in profile], segs=segs), turn, x, y, z)

    def plate(points, depth, off=0.0):
        return lean(upright([(a*k, b*k) for a, b in points], off*k, depth*k, 0.02*k), turn, x, y, z)
    add(layer, WHITE, part([(0, -0.40), (0.17, -0.40), (0.24, -0.22), (0.265, 0.02), (0.245, 0.24), (0.20, 0.38), (0, 0.38)]))
    add(layer, BLUE, part([(0, 0.36), (0.206, 0.36), (0.15, 0.52), (0.07, 0.65), (0, 0.70)]))
    add(layer, VIOLET, part([(0, -0.30), (0.222, -0.30), (0.243, -0.215), (0.25, -0.19), (0, -0.19)]))
    add(layer, STEEL, part([(0, -0.49), (0.15, -0.49), (0.12, -0.39), (0, -0.39)]), metal=True)
    add(layer, BLUE, [plate([(s*0.20, -0.06), (s*0.46, -0.34), (s*0.47, -0.58), (s*0.17, -0.36)], 0.07) for s in (-1, 1)]
        + [plate([(0.035, -0.12), (0.035, -0.52), (-0.035, -0.52), (-0.035, -0.12)], 0.12, -0.25)])
    add(layer, SKY, lean(f"cyl({0.125*k:.4f},{0.06*k:.4f},segs=48) | rot(90,0,0) | move(0,{-0.245*k:.4f},{0.10*k:.4f})", turn, x, y, z))
    add(layer, INK, lean(f"cyl({0.088*k:.4f},{0.06*k:.4f},segs=48) | rot(90,0,0) | move(0,{-0.262*k:.4f},{0.10*k:.4f})", turn, x, y, z))
    add(layer, ORANGE, part([(0, -0.98), (0.06, -0.80), (0.125, -0.60), (0.11, -0.49), (0, -0.49)]), glow=0.85)
    add(layer, GOLD, part([(0, -0.84), (0.05, -0.68), (0.128, -0.55), (0.114, -0.488), (0, -0.488)]), glow=0.95)


def gift(add, layer, x, y, z, s):
    add(layer, PINK, [box(x, y, z + s*0.36, s, s, s*0.72, rot=(0, 0, 20), bevel=s*0.05),
                      box(x, y, z + s*0.80, s*1.12, s*1.12, s*0.22, rot=(0, 0, 20), bevel=s*0.05)])
    add(layer, GOLD, [box(x, y, z + s*0.455, s*0.22, s*1.15, s*0.94, rot=(0, 0, 20)),
                      box(x, y, z + s*0.455, s*1.15, s*0.22, s*0.94, rot=(0, 0, 20))], metal=True)
    add(layer, GOLD, [f"torus({s*0.20:.4f},{s*0.065:.4f},segs=40,rings=14) | rot(90,{side*38},20) | "
                      f"move({x + side*s*0.22:.4f},{y:.4f},{z + s*1.08:.4f})" for side in (-1, 1)], metal=True)


def bars(add, layer, x, y, z, k, tall=(0.20, 0.36, 0.54)):
    for i, (h, colour) in enumerate(zip(tall, (SKY, CYAN, GREEN))):
        add(layer, colour, box(x + 0.21*k*i, y, z + h*k/2, 0.155*k, 0.155*k, h*k, bevel=0.03*k), glow=0.15)


add = scene("news")
rocket(add, "hero", 17, 0.02, 0.0, 0.98, 1.05)
add("back", WHITE, [sphere(a, b, c, r) for a, b, c, r in [(-0.30, 0.06, 0.12, 0.17), (-0.52, 0.10, 0.08, 0.12), (-0.08, 0.02, 0.10, 0.15),
                                                      (-0.20, -0.16, 0.06, 0.13), (-0.42, -0.12, 0.05, 0.10), (0.12, 0.10, 0.06, 0.11)]])
add("back", BLUE, torus(0, 0, 0.74, 1.00, 0.009, rot=(0, -15, 0), segs=140), glow=0.9)
gift(add, "front", -0.72, -0.46, 0.0, 0.34)
bars(add, "front", 0.46, -0.56, 0.0, 1.0)
add("front", GOLD, upright(star(0.92, 1.28, 0.15, 0.46, 5), -0.10, 0.07, 0.015), glow=0.45)
add("front", GREEN, cyl(-0.86, -0.20, 1.06, 0.17, 0.09, rot=(90, 0, 0)), glow=0.2)
add("front", WHITE, rod([(-0.935, -0.265, 1.06), (-0.88, -0.265, 1.00), (-0.775, -0.265, 1.12)], 0.026))
sparkles(add, [(-0.52, -0.2, 1.52, 0.13), (0.72, -0.3, 0.92, 0.08), (-1.04, -0.2, 0.62, 0.07), (0.62, -0.1, 1.62, 0.07)])
motes(add, 9, 10, SKY)

# Small art of the What's New cards.
add = scene("news-rocket", stage=False)
rocket(add, "hero", 32, 0, 0, 0.8)
add = scene("news-gift", stage=False)
gift(add, "hero", 0, 0, 0, 1.0)
add = scene("news-moon", stage=False)
crescent = [(0.72*math.cos(math.radians(a)), 0.8 + 0.72*math.sin(math.radians(a))) for a in range(62, 299, 6)]
crescent += [(0.31 + 0.62*math.cos(math.radians(a)), 0.8 + 0.62*math.sin(math.radians(a))) for a in range(268, 91, -6)]
add("hero", GOLD, upright(crescent, 0, 0.26, 0.05), glow=0.25)
add("hero", CYAN, [upright(star(x, z, r), -0.02, 0.09, 0.0) for x, z, r in [(0.40, 1.06, 0.24), (0.66, 0.58, 0.15)]], glow=0.6)
add = scene("news-chip", stage=False)
add("hero", GREEN, upright(rrect(1.10, 1.10, 0.12, 0, 0.8), 0.04, 0.16, 0.035))
add("hero", GOLD, [upright(rrect(w, h, 0.02, x, 0.8 + z), 0.05, 0.08, 0.012) for t in (-0.36, -0.12, 0.12, 0.36)
                   for x, z, w, h in [(t, 0.62, 0.11, 0.18), (t, -0.62, 0.11, 0.18), (0.62, t, 0.18, 0.11), (-0.62, t, 0.18, 0.11)]], metal=True)
add("hero", INK, upright(rrect(0.70, 0.70, 0.08, 0, 0.8), -0.07, 0.10, 0.025))
add("hero", CYAN, upright([(0.10, 1.06), (-0.17, 0.77), (-0.02, 0.77), (-0.10, 0.54), (0.17, 0.84), (0.02, 0.84)], -0.14, 0.05, 0.0), glow=0.9)
add = scene("news-apps", stage=False)
for colour, x, z in [(BLUE, -0.36, 1.16), (VIOLET, 0.36, 1.16), (GREEN, -0.36, 0.44)]:
    add("hero", colour, upright(rrect(0.62, 0.62, 0.15, x, z), 0, 0.22, 0.06))
add("hero", ORANGE, upright(rrect(0.62, 0.62, 0.15, 0.36, 0.44), 0, 0.22, 0.06))
add("hero", WHITE, [upright(rrect(0.34, 0.09, 0.04, 0.36, 0.44), -0.13, 0.06, 0.015), upright(rrect(0.09, 0.34, 0.04, 0.36, 0.44), -0.13, 0.06, 0.015)])
add = scene("news-fix", stage=False)
add("hero", STEEL, upright(cog(0.80, 9, 0, 0.8), 0.06, 0.24, 0.05), metal=True)
add("hero", GREEN, upright(circle(0.50, 0, 0.8), -0.09, 0.12, 0.035))
add("hero", WHITE, rod([(-0.23, -0.18, 0.80), (-0.06, -0.18, 0.63), (0.25, -0.18, 0.98)], 0.070))
add = scene("news-cursor", stage=False)
add("hero", SKY, upright([(-0.46, 1.56), (-0.46, 0.34), (-0.17, 0.60), (0.03, 0.14), (0.25, 0.24), (0.05, 0.69), (0.44, 0.69)], 0, 0.24, 0.05))
add("hero", GOLD, rod([(0.20, 0.0, 1.30), (0.38, 0.0, 1.48)], 0.05) + rod([(0.02, 0.0, 1.46), (0.07, 0.0, 1.70)], 0.05)
    + rod([(0.36, 0.0, 1.10), (0.60, 0.0, 1.15)], 0.05), glow=0.4)
add = scene("news-shield", stage=False)
add("hero", INK, upright(shield(1.0, 0, 0.8), 0.10, 0.18, 0.05))
add("hero", BLUE, upright(shield(0.86, 0, 0.8), -0.02, 0.14, 0.06))
add("hero", WHITE, rod([(-0.25, -0.13, 0.82), (-0.06, -0.13, 0.63), (0.29, -0.13, 1.03)], 0.075))
add = scene("news-widget", stage=False)
add("hero", INK, upright(rrect(1.50, 1.14, 0.16, 0, 0.8), 0.06, 0.18, 0.05))
for z, w, colour in [(1.12, 0.92, CYAN), (0.80, 0.58, VIOLET), (0.48, 0.76, GREEN)]:
    add("hero", STEEL, rod([(-0.52, -0.06, z), (0.52, -0.06, z)], 0.055))
    add("hero", colour, rod([(-0.52, -0.085, z), (-0.52 + w, -0.085, z)], 0.075), glow=0.45)
add = scene("news-gamepad", stage=False)
add("hero", VIOLET, upright(smooth(pad_outline), 0.05, 0.26, 0.09))
add("hero", WHITE, [upright(rrect(0.32, 0.11, 0.03, -0.46, 0.94), -0.11, 0.08, 0.015), upright(rrect(0.11, 0.32, 0.03, -0.46, 0.94), -0.11, 0.08, 0.015)])
for colour, dx, dz in [(CYAN, 0.0, 0.15), (PINK, 0.15, 0.0), (GOLD, 0.0, -0.15), (GREEN, -0.15, 0.0)]:
    add("hero", colour, sphere(0.48 + dx, -0.09, 0.94 + dz, 0.078), glow=0.2)

# ---------------------------------------------------------------- 1.2.0 FixMyPC: a computer under examination
def pulse(x0, x1, y, z, k):
    """Heartbeat line between two points of a screen."""
    w = x1 - x0
    return [(x0 + w*a, y, z + k*b) for a, b in [(0, 0), (0.26, 0), (0.36, 0.55), (0.48, -0.60), (0.60, 0.90), (0.70, 0), (1, 0)]]


def lens(add, layer, x, y, z, r, tick=GREEN):
    """Magnifier with a confirmation inside the glass."""
    add(layer, STEEL, upright(circle(r, x, z, 80), y, r*0.32, r*0.09, [circle(r*0.78, x, z, 80)]), metal=True)
    add(layer, INK, upright(circle(r*0.79, x, z, 72), y + r*0.05, r*0.08, 0.0))
    add(layer, CYAN, torus(x, y - r*0.17, z, r*0.80, r*0.035, rot=(90, 0, 0)), glow=0.8)
    add(layer, tick, rod([(x - r*0.36, y - r*0.10, z + r*0.02), (x - r*0.08, y - r*0.10, z - r*0.28), (x + r*0.42, y - r*0.10, z + r*0.32)], r*0.105), glow=0.55)
    c = math.sqrt(0.5)
    add(layer, STEEL, rod([(x + r*c, y, z - r*c), (x + r*c*1.30, y, z - r*c*1.30)], r*0.13), metal=True)
    add(layer, ORANGE, rod([(x + r*c*1.38, y, z - r*c*1.38), (x + r*c*2.05, y, z - r*c*2.05)], r*0.19))


add = scene("fixmypc")
# Tower with a lit fan, behind the monitor.
add("back", NAVY, box(0.56, 0.34, 0.66, 0.52, 0.62, 1.30, bevel=0.05))
add("back", INK, upright(rrect(0.40, 1.14, 0.05, 0.56, 0.67), 0.02, 0.03, 0.0))
add("back", CYAN, [torus(0.56, 0.0, z, 0.145, 0.016, rot=(90, 0, 0)) for z in (0.98, 0.58)], glow=1.0)
add("back", SKY, [upright(band(0.045, 0.125, a, a + 34, 0.56, z, 6), 0.0, 0.02, 0.0) for z in (0.98, 0.58) for a in range(0, 360, 60)], glow=0.25)
add("back", GREEN, upright(rrect(0.16, 0.03, 0.014, 0.56, 0.24), 0.0, 0.02, 0.0), glow=0.9)
# Monitor with the heartbeat of the computer.
add("back", STEEL, [box(-0.22, 0.02, 0.05, 0.56, 0.36, 0.06, bevel=0.025), box(-0.22, 0.06, 0.26, 0.15, 0.10, 0.42, bevel=0.02)], metal=True)
add("back", STEEL, upright(rrect(1.34, 0.94, 0.10, -0.22, 0.94), -0.04, 0.13, 0.035), metal=True)
add("back", INK, upright(rrect(1.20, 0.78, 0.05, -0.22, 0.95), -0.115, 0.03, 0.0))
add("back", BLUE, upright(rrect(1.18, 0.11, 0.045, -0.22, 1.27), -0.135, 0.03, 0.0))
for i, colour in enumerate([RED, GOLD, GREEN]):
    add("back", colour, sphere(-0.74 + 0.085*i, -0.16, 1.27, 0.026, 14), glow=0.4)
add("back", CYAN, rod(pulse(-0.76, 0.32, -0.15, 0.95, 0.26), 0.028), glow=0.9)
for i, (w, colour) in enumerate([(0.26, VIOLET), (0.18, SKY), (0.30, GREEN)]):
    add("back", colour, rod([(-0.74 + 0.36*i, -0.15, 0.67), (-0.74 + 0.36*i + w*0.8, -0.15, 0.67)], 0.024), glow=0.55)
lens(add, "hero", 0.42, -0.52, 0.62, 0.34)
# What is examined: a processor, a memory module and a drive.
add("front", GREEN, box(-0.74, -0.54, 0.09, 0.36, 0.36, 0.08, rot=(0, 0, 16), bevel=0.02))
add("front", INK, box(-0.74, -0.54, 0.150, 0.23, 0.23, 0.05, rot=(0, 0, 16), bevel=0.015))
add("front", CYAN, box(-0.74, -0.54, 0.182, 0.10, 0.10, 0.02, rot=(0, 0, 16)), glow=0.9)
add("front", VIOLET, box(-0.22, -0.74, 0.12, 0.42, 0.05, 0.18, rot=(0, 0, 10), bevel=0.012))
add("front", INK, [box(-0.22 + d, -0.772 + d*0.18, 0.14, 0.075, 0.02, 0.08, rot=(0, 0, 10)) for d in (-0.14, -0.045, 0.05, 0.145)])
sparkles(add, [(-0.88, -0.2, 1.54, 0.13), (0.20, -0.3, 1.60, 0.08), (1.00, -0.3, 1.26, 0.09), (-1.06, -0.2, 0.62, 0.06)])
motes(add, 12, 10, SKY)

# Module icon: the monitor stays and the lens moves while there is work.
add = scene("fixmypc-icon", stage=False)
add("hero", STEEL, [box(-0.10, 0.02, 0.07, 0.74, 0.34, 0.09, bevel=0.03), box(-0.10, 0.06, 0.24, 0.20, 0.12, 0.34, bevel=0.02)], metal=True)
add("hero", BLUE, upright(rrect(1.62, 1.16, 0.15, -0.10, 0.96), 0.0, 0.20, 0.06))
add("hero", INK, upright(rrect(1.36, 0.88, 0.07, -0.10, 0.98), -0.10, 0.04, 0.0))
add("hero", CYAN, rod(pulse(-0.66, 0.46, -0.15, 1.04, 0.32), 0.055), glow=0.85)
lens(add, "front", 0.48, -0.42, 0.52, 0.42)

# Stability card: a steady heartbeat over a plate.
add = scene("fixmypc-stability", stage=False)
add("hero", NAVY, upright(shield(1.02, 0, 0.8), 0.10, 0.18, 0.05))
add("hero", BLUE, upright(shield(0.88, 0, 0.8), -0.02, 0.14, 0.06))
add("hero", INK, upright(shield(0.70, 0, 0.8), -0.09, 0.06, 0.0))
add("hero", GREEN, rod(pulse(-0.36, 0.36, -0.16, 0.86, 0.30), 0.052), glow=0.85)

# ---------------------------------------------------------------- 1.2.0 Tools
def spin(points, degrees, cx, cy):
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    return [(cx + x*c - y*s, cy + x*s + y*c) for x, y in points]


# Menu icon: a wrench crossing a screwdriver.
add = scene("tools", stage=False)
add("hero", STEEL, upright(spin(rrect(0.13, 0.86, 0.05, 0, 0.42), 45, 0.02, 0.78), 0.10, 0.12, 0.02), metal=True)
add("hero", ORANGE, upright(spin(rrect(0.30, 0.74, 0.12, 0, -0.42), 45, 0.02, 0.78), 0.10, 0.28, 0.07))
add("hero", GOLD, upright(spin(rrect(0.34, 0.09, 0.03, 0, -0.10), 45, 0.02, 0.78), 0.10, 0.31, 0.02))
add("hero", BLUE, [upright(spin(rrect(0.24, 1.16, 0.10, 0, -0.10), -45, 0, 0.80), -0.16, 0.18, 0.05),
                   upright(spin(band(0.155, 0.37, 128, 412, 0, 0.66, 40), -45, 0, 0.80), -0.16, 0.20, 0.045),
                   upright(spin(circle(0.21, 0, -0.68), -45, 0, 0.80), -0.16, 0.18, 0.05)])
add("hero", CYAN, upright(spin(rrect(0.07, 0.74, 0.034, 0, -0.14), -45, 0, 0.80), -0.27, 0.03, 0.0), glow=0.7)

# File unlocker: a page leaving a folder, with the padlock already open.
add = scene("tools-files", stage=False)
add("hero", NAVY, [upright(rrect(1.50, 1.06, 0.12, 0, 0.62), 0.22, 0.12, 0.04), upright(rrect(0.62, 0.30, 0.10, -0.42, 1.14), 0.22, 0.12, 0.04)])
add("hero", WHITE, upright(spin(rrect(0.92, 1.20, 0.07, 0, 0), 5, -0.10, 1.02), 0.06, 0.07, 0.02))
add("hero", SKY, [upright(spin(rrect(w, 0.07, 0.03, (w - 0.62)/2, z), 5, -0.10, 1.02), 0.01, 0.03, 0.0) for z, w in [(0.42, 0.62), (0.26, 0.48), (0.10, 0.58)]])
add("hero", BLUE, upright(rrect(1.56, 0.80, 0.13, 0, 0.46), -0.12, 0.16, 0.06))
add("hero", STEEL, rod([(0.30, -0.36, 0.56), (0.30, -0.36, 0.92)] + [(0.52 - 0.22*math.cos(math.radians(a)), -0.36, 0.92 + 0.22*math.sin(math.radians(a))) for a in range(20, 181, 20)], 0.052), metal=True)
add("hero", GOLD, upright(rrect(0.78, 0.60, 0.13, 0.52, 0.30), -0.36, 0.26, 0.07))
add("hero", INK, [upright(circle(0.085, 0.52, 0.34, 32), -0.50, 0.04, 0.0), upright(rrect(0.07, 0.20, 0.03, 0.52, 0.22), -0.50, 0.04, 0.0)])

# Power scheduler: a clock and the switch it presses.
add = scene("tools-power", stage=False)
add("hero", BLUE, upright(circle(0.84, 0, 0.90, 96), 0.10, 0.26, 0.09))
add("hero", INK, upright(circle(0.68, 0, 0.90, 90), -0.04, 0.05, 0.0))
add("hero", CYAN, torus(0, -0.05, 0.90, 0.69, 0.022, rot=(90, 0, 0)), glow=0.9)
add("hero", SKY, [upright(spin(rrect(0.05, 0.13, 0.02, 0, 0.55), a, 0, 0.90), -0.08, 0.04, 0.0) for a in range(0, 360, 30)], glow=0.2)
add("hero", WHITE, [*rod([(0, -0.13, 0.90), (0, -0.13, 1.32)], 0.040), *rod([(0, -0.13, 0.90), (-0.26, -0.13, 1.04)], 0.048)])
add("hero", ORANGE, upright(circle(0.38, 0.56, 0.34, 72), -0.32, 0.22, 0.07))
add("hero", WHITE, [*rod([(0.56 + 0.17*math.cos(math.radians(a)), -0.46, 0.32 + 0.17*math.sin(math.radians(a))) for a in range(128, 413, 24)], 0.034), *rod([(0.56, -0.46, 0.36), (0.56, -0.46, 0.55)], 0.034)], glow=0.4)

manifest = {}
for name, layers in SCENES.items():
    manifest[name] = {}
    for layer, parts in layers.items():
        entry = []
        for index, (colour, shapes, glow, metal) in enumerate(parts):
            part = f"{name}_{layer}_{index}".replace("-", "_")
            body = "; ".join(f"_{part}_{i} = {shape}" for i, shape in enumerate(shapes))
            with open(part + ".sculta", "w") as source:
                # Shapes stay separate meshes in one file: no boolean between pieces that only touch.
                source.write("\n".join(f"{part}_{i} = {shape}" for i, shape in enumerate(shapes)) + "\n")
            entry.append({"part": part, "colour": colour, "glow": glow, "metal": metal})
        if entry:
            manifest[name][layer] = entry
with open("manifest-121.json", "w") as out:
    json.dump(manifest, out, indent=1)
print(len(manifest), "scenes,", sum(len(p) for s in manifest.values() for p in s.values()), "parts")
