"""Etapa 02 (1.1.5) 3D models: eraser, trash bin, wrench, router and app store.
Generates the .sculta sources. Unit: 1.0 = half width of the render frame (shade.py radius).
Each piece is an extruded silhouette seen from above, as in the 1.1.1 pieces, rendered by shade.py."""
import math

def fmt(pts):
    return ",".join(f"({x:.4f},{y:.4f})" for x, y in pts)

def rrect(w, h, r, cx=0.0, cy=0.0, segs=6):
    pts = []
    for ox, oy, a0 in [(w/2-r, h/2-r, 0), (-(w/2-r), h/2-r, 90), (-(w/2-r), -(h/2-r), 180), (w/2-r, -(h/2-r), 270)]:
        for i in range(segs+1):
            a = math.radians(a0 + 90*i/segs)
            pts.append((cx+ox+r*math.cos(a), cy+oy+r*math.sin(a)))
    return pts

def rot(pts, deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return [(x*c-y*s, x*s+y*c) for x, y in pts]

def circle(r, cx=0.0, cy=0.0, n=40):
    return [(cx+r*math.cos(2*math.pi*i/n), cy+r*math.sin(2*math.pi*i/n)) for i in range(n)]

def star(R, r, cx, cy, n=4):
    pts = []
    for i in range(2*n):
        rad = R if i % 2 == 0 else r
        a = math.pi/2 + math.pi*i/n
        pts.append((cx+rad*math.cos(a), cy+rad*math.sin(a)))
    return pts

def plate(pts, t=0.2, bevel=0.06, holes=None, color=(0.7, 0.8, 0.95)):
    hole = ""
    if holes:
        hole = ",holes=[" + ",".join("[" + fmt(h) + "]" for h in holes) + "]"
    return (f'extrude2d([{fmt(pts)}],0,{t}{hole}) | bevel(top_rim,{bevel},segs=3) | smooth(50)'
            f' | mat("steel",color={color},metallic=1,roughness=0.3)')

def write(name, expr):
    ident = name.replace("-", "_")  # the Sculta identifier does not accept a hyphen
    open(f"{name}.sculta", "w").write(f"{ident} = {expr}\n")

# Cleanup: tilted eraser in two pieces (blue sleeve, light body) and a separate sparkle layer
ERASER = 35
write("eraser-sleeve", plate(rot(rrect(0.86, 0.80, 0.16, cx=-0.30), ERASER), t=0.24, bevel=0.07))
write("eraser-body", plate(rot(rrect(0.66, 0.80, 0.16, cx=0.44), ERASER), t=0.20, bevel=0.07,
                           color=(0.85, 0.92, 1.0)))
write("eraser-sparkles",
      plate(star(0.25, 0.07, 0.52, -0.52), t=0.10, bevel=0.03, color=(0.95, 0.98, 1.0))
      + " | add(" + plate(star(0.15, 0.04, 0.74, -0.26), t=0.10, bevel=0.03, color=(0.95, 0.98, 1.0)) + ")"
      + " | add(" + plate(star(0.12, 0.035, 0.30, -0.78), t=0.10, bevel=0.03, color=(0.95, 0.98, 1.0)) + ")")

# Uninstaller: front-view bin silhouette with slots, and a separate lid with handle
bin_body = [(-0.50, 0.18), (0.50, 0.18), (0.40, -0.80), (-0.40, -0.80)]
slots = [rrect(0.07, 0.46, 0.03, cx=x, cy=-0.32) for x in (-0.19, 0.0, 0.19)]
write("trash-body", plate(bin_body, t=0.20, bevel=0.05, holes=slots, color=(0.78, 0.88, 1.0)))
handle = "tube([" + ",".join(f"({x:.4f},{y:.4f},0.14)" for x, y in
                              [(-0.22, 0.30), (-0.20, 0.52), (0.0, 0.62), (0.20, 0.52), (0.22, 0.30)]) + "],r=0.05)"
write("trash-lid", plate(rrect(1.16, 0.22, 0.07, cx=0.0, cy=0.30), t=0.22, bevel=0.07)
      + " | add(" + handle + ")")

# Maintenance: open-jaw wrench with a diagonal handle
handle_pts = rot(rrect(1.40, 0.26, 0.12, cx=0.70, cy=0.0), -135)
jaw_cut = rot(rrect(0.34, 0.30, 0.04, cx=0.34, cy=0.0), 45)
write("wrench", f'extrude2d([{fmt(handle_pts)}],0,0.20)'
      f' | add(extrude2d([{fmt(circle(0.40, 0.0, 0.0, 40))}],0,0.20))'
      f' | cut(extrude2d([{fmt(circle(0.20, 0.0, 0.0, 32))}],-0.1,0.4))'
      f' | cut(extrude2d([{fmt(jaw_cut)}],-0.1,0.4))'
      f' | bevel(top_rim,0.06,segs=3) | smooth(50) | mat("steel",color=(0.80,0.90,1.0),metallic=1,roughness=0.3)')

# Network: front-view router (body, antennas, LEDs) and separate signal waves
router_body = rrect(1.44, 0.56, 0.12, cx=0.0, cy=-0.18)
leds = [circle(0.045, cx=x, cy=-0.20, n=20) for x in (-0.36, -0.22, -0.08)]
antenna_l = "tube([(-0.42,0.14,0.12),(-0.56,0.66,0.12)],r=0.045)"
antenna_r = "tube([(0.42,0.14,0.12),(0.56,0.66,0.12)],r=0.045)"
write("router-body", plate(router_body, t=0.20, bevel=0.06, holes=leds, color=(0.70, 0.86, 1.0))
      + " | add(" + antenna_l + ") | add(" + antenna_r + ")")

def arc(radius, a0, a1, cx=0.0, cy=0.42, n=14):
    return [(cx + radius*math.cos(math.radians(a0 + (a1-a0)*i/n)),
             cy + radius*math.sin(math.radians(a0 + (a1-a0)*i/n))) for i in range(n+1)]

waves = ["tube([" + ",".join(f"({x:.4f},{y:.4f},0.1)" for x, y in arc(r, 40, 140, cy=0.22)) + "],r=0.05)"
         for r in (0.26, 0.44, 0.62)]
write("router-waves", waves[0] + " | add(" + waves[1] + ") | add(" + waves[2] + ")")

# Central de Apps: window with a top bar (frame) and separate tiles
frame = rrect(1.72, 1.52, 0.14, cx=0.0, cy=-0.04)
bar = rrect(1.72, 0.30, 0.10, cx=0.0, cy=0.56)
write("store-frame", plate(frame, t=0.14, bevel=0.05, color=(0.70, 0.84, 1.0))
      + " | add(" + plate(bar, t=0.22, bevel=0.06, color=(0.85, 0.94, 1.0)) + ")")
tiles = [plate(rrect(0.42, 0.42, 0.08, cx=x, cy=y), t=0.12, bevel=0.04, color=(0.30, 0.60, 1.0))
         for x in (-0.25, 0.25) for y in (0.10, -0.36)]
write("store-tiles", tiles[0] + "".join(" | add(" + p + ")" for p in tiles[1:]))

# Benchmark: circular metallic gauge bezel with dial ticks and a separate center-pivoted needle
outer_ring = circle(0.96, n=64)
inner_ring = circle(0.74, n=56)
bezel_plate = plate(outer_ring, t=0.22, bevel=0.07, holes=[inner_ring], color=(0.72, 0.88, 1.0))
ticks = []
for deg in (195, 142.5, 90, 37.5, -15):
    rad = math.radians(deg)
    cx, cy = 0.59 * math.cos(rad), 0.59 * math.sin(rad)
    tpts = rot(rrect(0.18, 0.095, 0.035), deg)
    tpts = [(x + cx, y + cy) for x, y in tpts]
    ticks.append(plate(tpts, t=0.15, bevel=0.028, color=(0.80, 0.92, 1.0)))
write("benchmark-gauge", bezel_plate + "".join(" | add(" + tk + ")" for tk in ticks))

# Needle points to ~1 o'clock (+25 deg clockwise from +Y -> 65 deg math) so it sits cleanly between ticks at rest.
needle_raw = [(-0.085, -0.06), (0.085, -0.06), (0.035, 0.65), (-0.035, 0.65)]
needle_pts = rot(needle_raw, -25)
hub_pts = circle(0.21, n=36)
write("benchmark-needle",
      plate(needle_pts, t=0.18, bevel=0.030, color=(0.95, 0.98, 1.0))
      + " | add(" + plate(hub_pts, t=0.24, bevel=0.06, color=(0.95, 0.98, 1.0)) + ")")
print("ok")
