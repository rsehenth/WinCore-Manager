"""Etapa 02 (1.1.6) 3D models: storage disk (Advanced Space Analysis card).
Generates the .sculta sources. Unit: 1.0 = half width of the render frame (shade.py radius), as in models_115.py.
The platter is centred on the frame origin so the WPF layer rotates about its own centre.
The App Center tiles keep the 1.1.5 geometry (`store-tiles` in models_115.py); only their tint changes (see README)."""
import math

# Helpers identical to models_115.py (not imported: that module writes its files on import).
def fmt(pts):
    return ",".join(f"({x:.4f},{y:.4f})" for x, y in pts)

def rrect(w, h, r, cx=0.0, cy=0.0, segs=6):
    pts = []
    for ox, oy, a0 in [(w/2-r, h/2-r, 0), (-(w/2-r), h/2-r, 90), (-(w/2-r), -(h/2-r), 180), (w/2-r, -(h/2-r), 270)]:
        for i in range(segs+1):
            a = math.radians(a0 + 90*i/segs)
            pts.append((cx+ox+r*math.cos(a), cy+oy+r*math.sin(a)))
    return pts

def circle(r, cx=0.0, cy=0.0, n=40):
    return [(cx+r*math.cos(2*math.pi*i/n), cy+r*math.sin(2*math.pi*i/n)) for i in range(n)]

def plate(pts, t=0.2, bevel=0.06, holes=None, color=(0.7, 0.8, 0.95)):
    hole = ""
    if holes:
        hole = ",holes=[" + ",".join("[" + fmt(h) + "]" for h in holes) + "]"
    return (f'extrude2d([{fmt(pts)}],0,{t}{hole}) | bevel(top_rim,{bevel},segs=3) | smooth(50)'
            f' | mat("steel",color={color},metallic=1,roughness=0.3)')

def write(name, expr):
    ident = name.replace("-", "_")  # the Sculta identifier does not accept a hyphen
    open(f"{name}.sculta", "w").write(f"{ident} = {expr}\n")

# Body: drive slab with a raised front panel and four corner screws (top view, platter sits at the origin).
body = rrect(1.78, 1.60, 0.22, cx=0.0, cy=-0.16)
panel = rrect(1.78, 0.40, 0.14, cx=0.0, cy=-0.76)
screws = [circle(0.065, cx=x, cy=y, n=20) for x in (-0.72, 0.72) for y in (0.50, -0.38)]
write("disk-body", plate(body, t=0.14, bevel=0.05, color=(0.70, 0.84, 1.0))
      + " | add(" + plate(panel, t=0.24, bevel=0.06, color=(0.85, 0.94, 1.0)) + ")"
      + "".join(" | add(" + plate(s, t=0.22, bevel=0.03, color=(0.85, 0.94, 1.0)) + ")" for s in screws))

# Platter: three vented sectors make the rotation readable; a raised hub sits at the spindle.
def sector(r0, r1, a0, a1, n=10):
    outer = [(r1*math.cos(math.radians(a0+(a1-a0)*i/n)), r1*math.sin(math.radians(a0+(a1-a0)*i/n))) for i in range(n+1)]
    inner = [(r0*math.cos(math.radians(a1-(a1-a0)*i/n)), r0*math.sin(math.radians(a1-(a1-a0)*i/n))) for i in range(n+1)]
    return outer + inner

vents = [sector(0.24, 0.42, 20 + 120*k, 100 + 120*k) for k in range(3)]
write("disk-platter", plate(circle(0.54, n=64), t=0.30, bevel=0.06, holes=vents, color=(0.92, 0.97, 1.0))
      + " | add(" + plate(circle(0.13, n=32), t=0.40, bevel=0.05, color=(0.95, 0.98, 1.0)) + ")")

# Activity light: front LED bar and status dot (opacity pulse in WPF, a reading indicator).
led = rrect(0.88, 0.15, 0.06, cx=-0.30, cy=-0.76, segs=8)  # r < h/2: a full capsule duplicates the tangent vertex
dot = circle(0.075, cx=0.60, cy=-0.76, n=24)
write("disk-led", plate(led, t=0.30, bevel=0.025, color=(0.55, 0.95, 1.0))
      + " | add(" + plate(dot, t=0.30, bevel=0.025, color=(0.55, 0.95, 1.0)) + ")")
print("ok")
