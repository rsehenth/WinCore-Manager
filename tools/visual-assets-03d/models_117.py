"""1.1.7 Step 04: hardware models of the Sensors page.
Writes one .sculta source per colour part plus manifest-117.json (parts and dark/light tints) for shade_iso.py.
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


def box(x, y, w, h, z0, z1, bevel=0.012):
    return slab([(x-w/2, y-h/2), (x+w/2, y-h/2), (x+w/2, y+h/2), (x-w/2, y+h/2)], z0, z1, bevel)


def rod(x, y, r, z0, z1, bevel=0.012, n=20):
    return slab(circle(r, x, y, n), z0, z1, bevel)


def blades(count, inner, outer, sweep, z0, z1, cx=0.0, cy=0.0):
    """Curved fan blades: each one twists by sweep radians from hub to tip."""
    out = []
    for k in range(count):
        a = 2*math.pi*k/count
        lead = [(cx+r*math.cos(a+sweep*t), cy+r*math.sin(a+sweep*t)) for t, r in
                ((i/6, inner+(outer-inner)*i/6) for i in range(7))]
        width = 2*math.pi/count*0.62
        tail = [(cx+r*math.cos(a+width+sweep*t*0.8), cy+r*math.sin(a+width+sweep*t*0.8)) for t, r in
                ((i/6, inner+(outer-inner)*i/6) for i in range(6, -1, -1))]
        out.append(slab(lead+tail, z0, z1, 0.0))
    return out


# tints: (dark theme, light theme), RGB in 0..1
PCB = ((0.10, 0.30, 0.58), (0.10, 0.34, 0.66))
DEEP = ((0.14, 0.23, 0.42), (0.16, 0.27, 0.46))
BLUE = ((0.14, 0.62, 1.00), (0.04, 0.46, 0.92))
CYAN = ((0.40, 0.90, 1.00), (0.00, 0.64, 0.92))
STEEL = ((0.80, 0.87, 0.98), (0.66, 0.74, 0.86))
GOLD = ((1.00, 0.80, 0.38), (0.92, 0.66, 0.20))

MODELS = {}


def model(name, *parts):
    MODELS[name] = [(tint, shapes) for tint, shapes in parts]


# Processor: substrate, perimeter contact pads, heat spreader and die mark.
pads = []
for i in range(9):
    p = -0.56 + i*0.14
    pads += [box(p, 0.68, 0.07, 0.11, 0.10, 0.17), box(p, -0.68, 0.07, 0.11, 0.10, 0.17),
             box(0.68, p, 0.11, 0.07, 0.10, 0.17), box(-0.68, p, 0.11, 0.07, 0.10, 0.17)]
model("cpu",
      (PCB, [slab(rrect(1.58, 1.58, 0.12), 0.0, 0.13, 0.035)]),
      (GOLD, pads),
      (STEEL, [slab(rrect(1.06, 1.06, 0.16), 0.11, 0.33, 0.07)]),
      (BLUE, [slab(rrect(0.52, 0.52, 0.07), 0.31, 0.37, 0.02)]))

# Graphics card: board, shroud with two fan wells, rotors, edge connector and bracket.
wells = [circle(0.29, -0.36, 0.02, 40), circle(0.29, 0.40, 0.02, 40)]
model("gpu",
      (PCB, [box(0.0, 0.0, 1.74, 0.84, 0.0, 0.07)]),
      (DEEP, [slab(rrect(1.66, 0.78, 0.12, cx=0.02, cy=0.02), 0.05, 0.30, 0.05, holes=wells)]),
      (CYAN, blades(9, 0.09, 0.27, 0.75, 0.08, 0.17, -0.36, 0.02) + blades(9, 0.09, 0.27, 0.75, 0.08, 0.17, 0.40, 0.02)),
      (STEEL, [rod(-0.36, 0.02, 0.10, 0.06, 0.24), rod(0.40, 0.02, 0.10, 0.06, 0.24), box(-0.90, 0.02, 0.07, 1.02, 0.0, 0.34)]),
      (GOLD, [box(-0.44 + i*0.085, -0.47, 0.055, 0.14, 0.01, 0.05, 0.0) for i in range(12)]),
      (BLUE, [box(0.02, 0.37, 0.90, 0.05, 0.28, 0.33)]))

# Memory module: board, eight memory packages, heat strip and contacts with the key notch.
ram_board = [(-0.90, -0.36), (-0.08, -0.36), (-0.08, -0.26), (0.02, -0.26), (0.02, -0.36), (0.90, -0.36),
             (0.90, 0.36), (-0.90, 0.36)]
model("ram",
      (PCB, [slab(ram_board, 0.0, 0.08, 0.02)]),
      (DEEP, [box(-0.66 + i*0.44, -0.02, 0.32, 0.36, 0.06, 0.20, 0.03) for i in range(4)]),
      (BLUE, [slab(rrect(1.80, 0.20, 0.06, cy=0.29), 0.06, 0.24, 0.05)]),
      (STEEL, [box(-0.66 + i*0.44, -0.02, 0.20, 0.035, 0.18, 0.215, 0.0) for i in range(4)]),
      (GOLD, [box(x, -0.30, 0.042, 0.11, 0.05, 0.10, 0.0) for x in [-0.83 + i*0.072 for i in range(24)] if not -0.11 < x < 0.05]))

# Motherboard: board, socket frame, memory and expansion slots, chipset heatsink and capacitors.
model("board",
      (PCB, [slab(rrect(1.62, 1.62, 0.10), 0.0, 0.09, 0.025)]),
      (STEEL, [slab(rrect(0.56, 0.56, 0.06, cx=-0.22, cy=0.24), 0.08, 0.20, 0.02, holes=[rrect(0.38, 0.38, 0.04, cx=-0.22, cy=0.24)])]),
      (BLUE, [box(-0.22, 0.24, 0.32, 0.32, 0.08, 0.17)] + [box(0.34 + i*0.10, 0.24, 0.05, 0.90, 0.08, 0.19) for i in range(0, 4, 2)]),
      (CYAN, [box(0.44 + i*0.20, 0.24, 0.05, 0.90, 0.08, 0.19) for i in range(2)]),
      (DEEP, [box(-0.16, -0.36, 0.96, 0.09, 0.08, 0.18), box(-0.16, -0.60, 0.96, 0.09, 0.08, 0.18),
              box(0.52, -0.48, 0.34, 0.34, 0.08, 0.14)]),
      (STEEL, [box(0.40 + i*0.075, -0.48, 0.035, 0.30, 0.12, 0.27, 0.0) for i in range(4)]
              + [rod(-0.64, 0.56 - i*0.15, 0.05, 0.08, 0.24) for i in range(5)]))

# Storage: drive enclosure, platter, spindle, actuator arm and activity light.
model("disk",
      (DEEP, [slab(rrect(1.34, 1.66, 0.16), 0.0, 0.22, 0.05)]),
      (STEEL, [rod(0.0, 0.18, 0.55, 0.20, 0.27, 0.02, 64)]),
      (BLUE, [rod(0.0, 0.18, 0.17, 0.25, 0.34, 0.03, 32),
              slab([(0.36, -0.62), (0.50, -0.55), (0.14, -0.08), (0.06, -0.14)], 0.28, 0.34, 0.01), rod(0.43, -0.58, 0.11, 0.22, 0.37)]),
      (CYAN, [slab(rrect(0.52, 0.10, 0.04, cx=-0.24, cy=-0.66), 0.20, 0.26, 0.015)]),
      (STEEL, [rod(x, y, 0.055, 0.20, 0.26) for x in (-0.55, 0.55) for y in (0.70, -0.70)]))

# Cooling fan: square frame, curved rotor, hub and screws.
model("fan",
      (DEEP, [slab(rrect(1.54, 1.54, 0.20), 0.0, 0.26, 0.05, holes=[circle(0.68, n=64)])]),
      (CYAN, blades(7, 0.20, 0.63, 0.85, 0.06, 0.18)),
      (STEEL, [rod(0.0, 0.0, 0.23, 0.02, 0.26, 0.05, 32)] + [rod(x, y, 0.07, 0.24, 0.30) for x in (-0.62, 0.62) for y in (-0.62, 0.62)]),
      (BLUE, [rod(0.0, 0.0, 0.09, 0.24, 0.29, 0.02, 24)]))

# Temperature: glass tube and bulb, liquid column and scale marks.
model("thermo",
      (STEEL, [slab(rrect(0.36, 1.30, 0.17, cx=-0.12, cy=0.14), 0.0, 0.18, 0.07), rod(-0.12, -0.54, 0.33, 0.0, 0.20, 0.07, 40)]),
      (BLUE, [slab(rrect(0.14, 0.92, 0.06, cx=-0.12, cy=-0.02), 0.12, 0.24, 0.04), rod(-0.12, -0.54, 0.20, 0.12, 0.27, 0.05, 40)]),
      (CYAN, [box(0.28, -0.14 + i*0.24, 0.24 if i % 2 == 0 else 0.16, 0.075, 0.0, 0.14) for i in range(4)]))

# Energy: bolt over a ring.
bolt = [(0.16, 0.80), (-0.44, -0.06), (-0.08, -0.06), (-0.20, -0.80), (0.44, 0.14), (0.06, 0.14)]
model("power",
      (DEEP, [slab(circle(0.80, n=64), 0.0, 0.12, 0.03, holes=[circle(0.62, n=64)])]),
      (CYAN, [slab(bolt, 0.06, 0.36, 0.06)]))

# Meter segment (seen from above, no tilt): a raised cell; one tint per state.
segment = [slab(rrect(1.10, 1.70, 0.22), 0.0, 0.40, 0.20)]
SEGMENTS = {
    "seg-lit": ((0.16, 0.68, 1.00), (0.04, 0.47, 0.94)),
    "seg-off": ((0.17, 0.24, 0.36), (0.80, 0.85, 0.91)),
    "seg-warn": ((1.00, 0.74, 0.30), (0.80, 0.50, 0.04)),
    "seg-crit": ((1.00, 0.36, 0.44), (0.78, 0.22, 0.20)),
}

manifest = {}
for name, parts in MODELS.items():
    entry = []
    for index, (tint, shapes) in enumerate(parts):
        part = f"{name}_{index}"
        expression = shapes[0] + "".join(f" | add({shape})" for shape in shapes[1:])
        open(part + ".sculta", "w").write(f"{part} = {expression}\n")
        entry.append({"part": part, "dark": tint[0], "light": tint[1]})
    manifest[name] = entry
open("segment.sculta", "w").write(f"segment = {segment[0]}\n")
for name, tint in SEGMENTS.items():
    manifest[name] = [{"part": "segment", "dark": tint[0], "light": tint[1]}]
json.dump(manifest, open("manifest-117.json", "w"), indent=1)
print(len(manifest), "models")
