"""1.1.8 Step 03: hardware models shared by Process Monitor, Benchmark and Sensors.
Writes one .sculta source per colour part plus manifest-119.json (parts, dark/light tints, metal flag) for shade_iso.py.
Redraws cpu, gpu, ram and disk of models_117.py with fewer, bigger features (they are shown at 44 px) and adds
network and io. Unit: 1.0 = half width of the render frame. Z is up; shade_iso.py tilts every model the same way."""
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


def box(x, y, w, h, z0, z1, bevel=0.012):
    return slab([(x-w/2, y-h/2), (x+w/2, y-h/2), (x+w/2, y+h/2), (x-w/2, y+h/2)], z0, z1, bevel)


def rod(x, y, r, z0, z1, bevel=0.012, n=20):
    return slab(circle(r, x, y, n), z0, z1, bevel)


def blades(count, inner, outer, sweep, z0, z1, cx=0.0, cy=0.0):
    out = []
    for k in range(count):
        a = 2*math.pi*k/count
        lead = [(cx+r*math.cos(a+sweep*t), cy+r*math.sin(a+sweep*t)) for t, r in
                ((i/6, inner+(outer-inner)*i/6) for i in range(7))]
        width = 2*math.pi/count*0.66
        tail = [(cx+r*math.cos(a+width+sweep*t*0.8), cy+r*math.sin(a+width+sweep*t*0.8)) for t, r in
                ((i/6, inner+(outer-inner)*i/6) for i in range(6, -1, -1))]
        out.append(slab(lead+tail, z0, z1, 0.0))
    return out


def ribbon(centre, width):
    """Flat band of the given width following a polyline (the network cable)."""
    left, right = [], []
    for i, (x, y) in enumerate(centre):
        ax, ay = centre[max(i-1, 0)]
        bx, by = centre[min(i+1, len(centre)-1)]
        dx, dy = bx-ax, by-ay
        n = math.hypot(dx, dy)
        px, py = -dy/n*width/2, dx/n*width/2
        left.append((x+px, y+py))
        right.append((x-px, y-py))
    return left + right[::-1]


# tints: (dark theme, light theme), RGB in 0..1
PCB = ((0.10, 0.34, 0.66), (0.10, 0.36, 0.70))
DEEP = ((0.15, 0.24, 0.45), (0.16, 0.27, 0.47))
BLUE = ((0.14, 0.62, 1.00), (0.04, 0.46, 0.92))
CYAN = ((0.40, 0.90, 1.00), (0.00, 0.64, 0.92))
STEEL = ((0.82, 0.88, 0.98), (0.68, 0.76, 0.87))
BRIGHT = ((0.92, 0.95, 1.00), (0.82, 0.87, 0.95))
GOLD = ((1.00, 0.80, 0.38), (0.93, 0.66, 0.18))

MODELS = {}


def model(name, *parts):
    MODELS[name] = list(parts)


# Processor: substrate, contact pads, pin-1 mark, two-step metal heat spreader with side ears and die mark.
pads = []
for i in range(6):
    p = -0.45 + i*0.18
    pads += [box(p, 0.67, 0.10, 0.14, 0.10, 0.18), box(p, -0.67, 0.10, 0.14, 0.10, 0.18),
             box(0.67, p, 0.14, 0.10, 0.10, 0.18), box(-0.67, p, 0.14, 0.10, 0.10, 0.18)]
pads.append(slab([(-0.75, -0.75), (-0.52, -0.75), (-0.75, -0.52)], 0.12, 0.18, 0.0))
model("cpu",
      (PCB, False, [slab(rrect(1.62, 1.62, 0.12), 0.0, 0.14, 0.04)]),
      (GOLD, True, pads),
      (STEEL, True, [slab(rrect(1.08, 0.86, 0.10), 0.12, 0.28, 0.05), slab(rrect(0.86, 1.08, 0.10), 0.12, 0.281, 0.05)]),
      (BRIGHT, True, [slab(rrect(0.76, 0.76, 0.12), 0.26, 0.38, 0.06)]),
      (BLUE, False, [slab(rrect(0.34, 0.34, 0.05), 0.36, 0.41, 0.015)]))

# Graphics card: board, shroud with two ringed fan wells, rotors, edge connector and bracket.
FANS = (-0.37, 0.43)
model("gpu",
      (PCB, False, [box(0.0, 0.0, 1.76, 0.94, 0.0, 0.08)]),
      (DEEP, False, [slab(rrect(1.68, 0.90, 0.14, cx=0.02, cy=0.02), 0.06, 0.34, 0.06,
                          holes=[circle(0.34, x, 0.02) for x in FANS])]),
      (CYAN, False, [b for x in FANS for b in blades(7, 0.08, 0.31, 0.80, 0.09, 0.20, x, 0.02)]),
      (STEEL, True, [rod(x, 0.02, 0.11, 0.07, 0.28) for x in FANS]
                    + [slab(circle(0.385, x, 0.02), 0.32, 0.37, 0.015, holes=[circle(0.335, x, 0.02)]) for x in FANS]
                    + [box(-0.92, 0.02, 0.09, 1.14, 0.0, 0.42)]),
      (GOLD, True, [box(-0.46 + i*0.12, -0.53, 0.08, 0.17, 0.01, 0.06, 0.0) for i in range(8)]),
      (BLUE, False, [box(0.04, 0.43, 1.10, 0.07, 0.32, 0.38)]))

# Memory module: notched board, four memory packages, top heat strip and contacts with the key notch.
ram_board = [(-0.92, -0.46), (-0.10, -0.46), (-0.10, -0.33), (0.03, -0.33), (0.03, -0.46), (0.92, -0.46),
             (0.92, -0.14), (0.83, -0.10), (0.83, 0.04), (0.92, 0.08), (0.92, 0.44), (-0.92, 0.44),
             (-0.92, 0.08), (-0.83, 0.04), (-0.83, -0.10), (-0.92, -0.14)]
chips = [-0.58, -0.20, 0.20, 0.58]
model("ram",
      (PCB, False, [slab(ram_board, 0.0, 0.10, 0.02)]),
      (DEEP, False, [box(x, -0.02, 0.31, 0.46, 0.08, 0.25, 0.035) for x in chips]),
      (BRIGHT, True, [box(x, 0.02, 0.19, 0.06, 0.23, 0.265, 0.0) for x in chips]),
      (BLUE, False, [slab(rrect(1.86, 0.22, 0.07, cy=0.37), 0.08, 0.30, 0.06)]),
      (GOLD, True, [box(x, -0.38, 0.072, 0.15, 0.07, 0.13, 0.0)
                    for x in [-0.83 + i*0.119 for i in range(15)] if not -0.14 < x < 0.08]))

# Storage: drive enclosure, grooved metal platter, spindle, actuator arm, activity light and screws.
model("disk",
      (DEEP, False, [slab(rrect(1.38, 1.68, 0.18), 0.0, 0.25, 0.06)]),
      (STEEL, True, [rod(0.0, 0.18, 0.60, 0.22, 0.30, 0.025, 64)]),
      (BRIGHT, True, [slab(circle(0.44, 0.0, 0.18, 64), 0.29, 0.315, 0.008, holes=[circle(0.34, 0.0, 0.18, 64)])]),
      (BLUE, False, [rod(0.0, 0.18, 0.18, 0.28, 0.40, 0.035, 32),
                     slab([(0.37, -0.62), (0.56, -0.53), (0.19, -0.02), (0.07, -0.11)], 0.32, 0.40, 0.012),
                     rod(0.46, -0.59, 0.14, 0.24, 0.42, 0.03, 32)]),
      (CYAN, False, [slab(rrect(0.52, 0.12, 0.05, cx=-0.27, cy=-0.66), 0.22, 0.30, 0.02)]),
      (STEEL, True, [rod(x, y, 0.065, 0.22, 0.30) for x in (-0.56, 0.56) for y in (0.70, -0.70)]))

# Network: modular plug with eight contacts and latch, moulded boot and curved cable.
cable = [(0.0, 0.40), (0.0, 0.52), (0.04, 0.66), (0.14, 0.78), (0.28, 0.86), (0.46, 0.90), (0.72, 0.90)]
model("network",
      (STEEL, True, [slab(rrect(0.96, 0.92, 0.07, cy=-0.40), 0.0, 0.40, 0.05)]),
      (GOLD, True, [box(-0.35 + i*0.10, -0.66, 0.062, 0.34, 0.37, 0.445, 0.0) for i in range(8)]),
      (DEEP, False, [slab(rrect(0.40, 0.44, 0.06, cy=-0.19), 0.38, 0.48, 0.03)]),
      (BLUE, False, [slab([(-0.42, 0.04), (0.42, 0.04), (0.24, 0.46), (-0.24, 0.46)], 0.02, 0.39, 0.06)]),
      (CYAN, False, [slab(ribbon(cable, 0.26), 0.06, 0.31, 0.09)]))

# Input/output: two thick arrows in opposite directions on a plate.
up = [(-0.14, -0.60), (0.14, -0.60), (0.14, 0.10), (0.32, 0.10), (0.0, 0.66), (-0.32, 0.10), (-0.14, 0.10)]
down = [(-x, -y) for x, y in up]
model("io",
      (DEEP, False, [slab(rrect(1.58, 1.62, 0.32), 0.0, 0.16, 0.05)]),
      (CYAN, False, [slab([(x-0.36, y) for x, y in up], 0.14, 0.42, 0.07)]),
      (BRIGHT, True, [slab([(x+0.36, y) for x, y in down], 0.14, 0.42, 0.07)]))

manifest = {}
for name, parts in MODELS.items():
    entry = []
    for index, (tint, metal, shapes) in enumerate(parts):
        part = f"{name}_{index}"
        expression = shapes[0] + "".join(f" | add({shape})" for shape in shapes[1:])
        open(part + ".sculta", "w").write(f"{part} = {expression}\n")
        entry.append({"part": part, "dark": tint[0], "light": tint[1], "metal": metal})
    manifest[name] = entry
json.dump(manifest, open("manifest-119.json", "w"), indent=1)
