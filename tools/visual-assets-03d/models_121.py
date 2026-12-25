"""1.1.9 Step 02: original hero art of the welcome board (shield, app updates, maintenance, leftovers, monitoring, settings).
Run it from a copy of this folder; it writes one .sculta source per colour part plus manifest-121.json for shade_iso.py.
Unit: 1.0 = half width of the render frame. Z is up; shade_iso.py tilts every model the same way."""
import json
import math


def fmt(points):
    return ",".join(f"({x:.4f},{y:.4f})" for x, y in points)


def rrect(w, h, r, cx=0.0, cy=0.0, segs=6):
    points = []
    for ox, oy, a0 in [(w/2-r, h/2-r, 0), (-(w/2-r), h/2-r, 90), (-(w/2-r), -(h/2-r), 180), (w/2-r, -(h/2-r), 270)]:
        for i in range(segs+1):
            a = math.radians(a0 + 90*i/segs)
            points.append((cx+ox+r*math.cos(a), cy+oy+r*math.sin(a)))
    return points


def circle(r, cx=0.0, cy=0.0, n=40):
    return [(cx+r*math.cos(2*math.pi*i/n), cy+r*math.sin(2*math.pi*i/n)) for i in range(n)]


def slab(points, z0, z1, bevel=0.03, holes=None):
    hole = ",holes=[" + ",".join("[" + fmt(h) + "]" for h in holes) + "]" if holes else ""
    edge = f" | bevel(top_rim,{bevel},segs=2)" if bevel else ""
    return f"extrude2d([{fmt(points)}],{z0},{z1}{hole}){edge}"


def stroke(ax, ay, bx, by, width, z0, z1, bevel=0.02):
    """Bar from a to b with rounded ends."""
    a = math.atan2(by-ay, bx-ax)
    points = [(bx+width/2*math.cos(a - math.pi/2 + math.pi*i/8), by+width/2*math.sin(a - math.pi/2 + math.pi*i/8)) for i in range(9)]
    points += [(ax+width/2*math.cos(a + math.pi/2 + math.pi*i/8), ay+width/2*math.sin(a + math.pi/2 + math.pi*i/8)) for i in range(9)]
    return slab(points, z0, z1, bevel)


def sparkle(cx, cy, r, z0, z1):
    points = []
    for i in range(8):
        a = math.pi/4*i
        d = r if i % 2 == 0 else r*0.34
        points.append((cx+d*math.cos(a), cy+d*math.sin(a)))
    return slab(points, z0, z1, 0.0)


def shield(scale, cy=0.0):
    half = [(0.0, 0.86), (0.30, 0.74), (0.72, 0.64), (0.70, 0.12), (0.60, -0.26), (0.38, -0.58), (0.0, -0.86)]
    points = half + [(-x, y) for x, y in reversed(half[1:-1])]
    return [(x*scale, y*scale + cy) for x, y in points]


# tints: (dark theme, light theme), RGB in 0..1
DEEP = ((0.14, 0.23, 0.42), (0.16, 0.27, 0.46))
NAVY = ((0.10, 0.32, 0.66), (0.08, 0.34, 0.72))
BLUE = ((0.14, 0.62, 1.00), (0.04, 0.46, 0.92))
CYAN = ((0.40, 0.90, 1.00), (0.00, 0.64, 0.92))
STEEL = ((0.82, 0.89, 0.99), (0.68, 0.76, 0.88))
VIOLET = ((0.66, 0.52, 1.00), (0.46, 0.32, 0.86))

MODELS = {}


def model(name, *parts):
    MODELS[name] = [(tint, shapes) for tint, shapes in parts]


# Safety and control: layered shield with a check mark.
model("welcome-safety",
      (NAVY, [slab(shield(1.0), 0.0, 0.18, 0.06)]),
      (BLUE, [slab(shield(0.78), 0.14, 0.30, 0.06)]),
      (STEEL, [stroke(-0.30, 0.02, -0.08, -0.22, 0.17, 0.26, 0.46), stroke(-0.08, -0.22, 0.34, 0.24, 0.17, 0.26, 0.46)]),
      (CYAN, [sparkle(0.70, 0.62, 0.20, 0.20, 0.30)]))

# Updates and App Center: a store window with tiles and an update badge.
tiles = [slab(rrect(0.36, 0.36, 0.09, x, y), 0.14, 0.28, 0.04) for x, y in [(-0.36, 0.14), (0.10, 0.14), (-0.36, -0.32)]]
model("welcome-updates",
      (DEEP, [slab(rrect(1.62, 1.46, 0.18, -0.08, 0.02), 0.0, 0.16, 0.05)]),
      (NAVY, [slab(rrect(1.46, 0.22, 0.09, -0.08, 0.58), 0.12, 0.22, 0.03)]),
      (STEEL, [slab(circle(0.045, x, 0.58, 16), 0.20, 0.27, 0.0) for x in (-0.66, -0.52, -0.38)] + tiles[1:]),
      (CYAN, tiles[:1]),
      (BLUE, [slab(circle(0.44, 0.52, -0.40, 56), 0.20, 0.40, 0.09)]),
      (STEEL, [stroke(0.52, -0.20, 0.52, -0.56, 0.12, 0.36, 0.52),
               stroke(0.36, -0.44, 0.52, -0.60, 0.12, 0.36, 0.52), stroke(0.68, -0.44, 0.52, -0.60, 0.12, 0.36, 0.52)]))

# Maintenance and cleanup: a checked file sheet, a wrench and clean sparkles.
jaw = [(0.34*math.cos(math.radians(a)), 0.34*math.sin(math.radians(a))) for a in range(80, 401, 16)] + [(0.05, 0.03)]
wrench_head = [(x*0.96 + 0.40, y*0.96 + 0.30) for x, y in jaw]
model("welcome-maintenance",
      (DEEP, [slab(rrect(1.24, 1.56, 0.16, -0.22, 0.02), 0.0, 0.10, 0.03)]),
      (STEEL, [slab(rrect(1.04, 1.34, 0.10, -0.22, 0.02), 0.07, 0.18, 0.03)]),
      (BLUE, [stroke(-0.62, y, -0.04 - cut, y, 0.11, 0.15, 0.26) for y, cut in [(0.40, 0.0), (0.12, 0.18), (-0.16, 0.06)]]),
      (NAVY, [stroke(-0.16, -0.58, 0.34, 0.16, 0.24, 0.26, 0.44, 0.05), slab(wrench_head, 0.26, 0.44, 0.05)]),
      (CYAN, [sparkle(0.66, -0.34, 0.28, 0.20, 0.30), sparkle(-0.82, 0.74, 0.16, 0.20, 0.30), sparkle(0.80, 0.78, 0.12, 0.20, 0.30)]))

# Leftovers after an uninstall: a magnifier over the pieces left behind.
model("welcome-uninstall",
      (DEEP, [slab(rrect(1.56, 1.56, 0.26), 0.0, 0.10, 0.04)]),
      (NAVY, [slab(rrect(0.34, 0.34, 0.07, -0.44, 0.44), 0.07, 0.34, 0.05), slab(rrect(0.26, 0.26, 0.06, 0.46, 0.50), 0.07, 0.26, 0.04)]),
      (VIOLET, [slab(rrect(0.24, 0.24, 0.06, -0.50, -0.36), 0.07, 0.28, 0.04), slab(rrect(0.20, 0.20, 0.05, -0.06, 0.10), 0.07, 0.24, 0.03)]),
      (STEEL, [slab(circle(0.48, 0.10, 0.00, 64), 0.30, 0.48, 0.05, holes=[circle(0.34, 0.10, 0.00, 64)])]),
      (BLUE, [stroke(0.44, -0.34, 0.74, -0.66, 0.20, 0.30, 0.48, 0.05)]))

# Monitoring: a screen with a live line and performance bars.
line = [(-0.66, 0.06), (-0.40, 0.06), (-0.22, 0.42), (0.02, -0.04), (0.20, 0.22), (0.34, 0.22)]
model("welcome-monitor",
      (NAVY, [slab(rrect(1.76, 1.22, 0.14, 0.0, 0.24), 0.0, 0.14, 0.05), stroke(0.0, -0.40, 0.0, -0.66, 0.22, 0.0, 0.10),
              stroke(-0.34, -0.72, 0.34, -0.72, 0.16, 0.0, 0.14)]),
      (DEEP, [slab(rrect(1.58, 1.04, 0.08, 0.0, 0.24), 0.11, 0.18, 0.02)]),
      (CYAN, [stroke(*line[i], *line[i+1], 0.085, 0.16, 0.30) for i in range(len(line)-1)]),
      (BLUE, [slab(rrect(0.12, height, 0.04, x, -0.20 + height/2), 0.16, 0.28, 0.02) for x, height in [(0.46, 0.34), (0.62, 0.52)]]),
      (STEEL, [slab(circle(0.085, -0.58, 0.58, 24), 0.16, 0.26, 0.02)]))

# Settings: preference sliders and a small gear.
gear = []
for k in range(8):
    base = 2*math.pi*k/8
    gear += [(r*math.cos(base + a), r*math.sin(base + a)) for a, r in
             [(-0.26, 0.28), (-0.16, 0.40), (0.16, 0.40), (0.26, 0.28)]]
knobs = [(-0.20, 0.42), (0.28, 0.02), (-0.36, -0.38)]
model("welcome-settings",
      (DEEP, [slab(rrect(1.60, 1.42, 0.20, -0.08, 0.02), 0.0, 0.14, 0.05)]),
      (NAVY, [stroke(-0.64, y, 0.42, y, 0.11, 0.11, 0.20) for _, y in knobs]),
      (CYAN, [stroke(-0.64, y, x, y, 0.11, 0.13, 0.23) for x, y in knobs]),
      (STEEL, [slab(circle(0.15, x, y, 32), 0.14, 0.38, 0.07) for x, y in knobs]),
      (BLUE, [slab([(x + 0.60, y - 0.52) for x, y in gear], 0.18, 0.40, 0.04, holes=[circle(0.13, 0.60, -0.52, 32)])]))

manifest = {}
for name, parts in MODELS.items():
    entry = []
    for index, (tint, shapes) in enumerate(parts):
        part = f"{name.replace('-', '_')}_{index}"  # Sculta identifiers take no hyphen
        expression = shapes[0] + "".join(f" | add({shape})" for shape in shapes[1:])
        with open(part + ".sculta", "w") as source:
            source.write(f"{part} = {expression}\n")
        entry.append({"part": part, "dark": tint[0], "light": tint[1]})
    manifest[name] = entry
with open("manifest-121.json", "w") as out:
    json.dump(manifest, out, indent=1)
print(len(manifest), "models")
