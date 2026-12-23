"""1.1.8 Step 01: illustrations for the empty states of the Network and Internet tabs.

Writes one .sculta source per colour part plus manifest-118.json for shade_iso.py. Run it in a scratch folder:
  python models_118.py && for f in *.sculta: sculta eval --strict --scene --out <name>.obj < <name>.sculta
  python shade_iso.py manifest-118.json . <png folder>
Unit: 1.0 = half width of the render frame. Z is up; shade_iso.py tilts every model the same way."""
import json
import math

from_117 = {}
exec(open(__file__.replace("models_118.py", "models_117.py"), encoding="utf-8").read().split("# tints:")[0], from_117)
slab, box, rod, rrect, circle = (from_117[name] for name in ("slab", "box", "rod", "rrect", "circle"))


def stroke(points, width, z0, z1):
    """Thick polyline on the XY plane: one bar per segment and a round joint on every vertex."""
    shapes = [rod(x, y, width / 2, z0, z1, 0.0, 16) for x, y in points]
    for (x0, y0), (x1, y1) in zip(points, points[1:]):
        length = math.hypot(x1 - x0, y1 - y0)
        nx, ny = -(y1 - y0) / length * width / 2, (x1 - x0) / length * width / 2
        shapes.append(slab([(x0 - nx, y0 - ny), (x1 - nx, y1 - ny), (x1 + nx, y1 + ny), (x0 + nx, y0 + ny)], z0, z1, 0.0))
    return shapes


def beads(x0, y0, x1, y1, count=3, z=0.04):
    return [rod(x0 + (x1 - x0) * (i + 1) / (count + 1), y0 + (y1 - y0) * (i + 1) / (count + 1), 0.035, 0.0, z, 0.0, 12)
            for i in range(count)]


# tints: (dark theme, light theme), RGB in 0..1
DEEP = ((0.16, 0.27, 0.50), (0.18, 0.31, 0.54))
BLUE = ((0.14, 0.62, 1.00), (0.04, 0.46, 0.92))
CYAN = ((0.40, 0.90, 1.00), (0.00, 0.64, 0.92))
STEEL = ((0.80, 0.87, 0.98), (0.62, 0.71, 0.85))

MODELS = {}


def model(name, *parts):
    MODELS[name] = parts


# Network scan: a router with its antennas, three devices around it and the links between them.
model("net-scan",
      (DEEP, [slab(rrect(0.92, 0.46, 0.14, cy=-0.12), 0.0, 0.20, 0.05)]),
      (STEEL, [rod(x, 0.06, 0.035, 0.18, 0.74, 0.02, 16) for x in (-0.34, 0.34)]
              + [box(-0.66, 0.54, 0.46, 0.30, 0.0, 0.05), box(0.70, 0.40, 0.26, 0.42, 0.0, 0.08, 0.03),
                 slab(rrect(0.44, 0.32, 0.06, cx=0.58, cy=-0.64), 0.0, 0.18, 0.04)]),
      (BLUE, [box(-0.66, 0.55, 0.38, 0.22, 0.04, 0.09), box(0.70, 0.41, 0.19, 0.32, 0.07, 0.11),
              box(0.58, -0.60, 0.26, 0.12, 0.17, 0.24)]),
      (CYAN, [box(-0.28 + i * 0.16, -0.24, 0.07, 0.05, 0.19, 0.23, 0.0) for i in range(4)]
             + beads(-0.34, 0.12, -0.60, 0.40) + beads(0.36, 0.10, 0.62, 0.22) + beads(0.30, -0.32, 0.46, -0.52)))

# DNS: a globe with its meridians and a stopwatch.
globe_r, gx, gy = 0.56, -0.18, 0.10
ring = f"torus({globe_r + 0.012},0.022,segs=48,rings=10)"
model("net-dns",
      (BLUE, [f"sphere({globe_r},segs=48,rings=32) | move({gx},{gy},{globe_r})"]),
      (CYAN, [f"{ring} | move({gx},{gy},{globe_r})",
              f"{ring} | rot(90,0,0) | move({gx},{gy},{globe_r})",
              f"{ring} | rot(0,90,0) | move({gx},{gy},{globe_r})",
              f"{ring} | rot(90,0,60) | move({gx},{gy},{globe_r})"]),
      (STEEL, [rod(0.56, -0.46, 0.34, 0.0, 0.34, 0.06, 48), box(0.56, -0.08, 0.12, 0.12, 0.08, 0.26, 0.02)]),
      (DEEP, [rod(0.56, -0.46, 0.26, 0.30, 0.37, 0.01, 48)]),
      (CYAN, stroke([(0.56, -0.46), (0.68, -0.34)], 0.055, 0.35, 0.41) + [rod(0.56, -0.46, 0.055, 0.35, 0.43, 0.01)]))

# Diagnostics: a screen with a pulse line and a verified badge.
model("net-diag",
      (DEEP, [slab(rrect(1.46, 1.00, 0.12, cy=0.14), 0.0, 0.12, 0.04)]),
      (STEEL, [slab(rrect(1.60, 1.14, 0.17, cy=0.14), 0.0, 0.17, 0.04, holes=[rrect(1.40, 0.94, 0.09, cy=0.14)]),
               box(0.0, -0.52, 0.24, 0.20, 0.0, 0.10), box(0.0, -0.66, 0.70, 0.10, 0.0, 0.14, 0.03)]),
      (CYAN, stroke([(-0.60, 0.12), (-0.32, 0.12), (-0.18, 0.44), (0.02, -0.18), (0.18, 0.26), (0.28, 0.12), (0.58, 0.12)],
                    0.075, 0.10, 0.19)),
      (BLUE, [rod(0.62, -0.34, 0.31, 0.0, 0.30, 0.07, 48)]),
      (STEEL, stroke([(0.48, -0.34), (0.58, -0.45), (0.78, -0.23)], 0.075, 0.27, 0.36)))

manifest = {}
for name, parts in MODELS.items():
    entry = []
    for index, (tint, shapes) in enumerate(parts):
        part = f"{name.replace('-', '_')}_{index}"
        expression = shapes[0] + "".join(f" | add({shape})" for shape in shapes[1:])
        if len(shapes) > 1 and shapes[0].startswith(("torus", "sphere")):
            expression = "union([" + ",".join(shapes) + "])"
        open(part + ".sculta", "w").write(f"{part} = {expression}\n")
        entry.append({"part": part, "dark": tint[0], "light": tint[1]})
    manifest[name] = entry
json.dump(manifest, open("manifest-118.json", "w"), indent=1)
print(len(manifest), "models")
