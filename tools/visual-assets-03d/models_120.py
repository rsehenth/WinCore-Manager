"""1.1.8 Step 04D: original Gaming Boost models (controller, session, performance, profiles, comparison, diagnosis,
UnhobbleX, overlay editor, before and after). Writes one .sculta source per colour part plus manifest-120.json
for shade_iso.py. Unit: 1.0 = half width of the render frame. Z is up; shade_iso.py tilts every model the same way."""
import json
import math

# The drawing helpers of models_119.py, without its models (that module writes its own files on import).
exec(open("models_119.py").read().split("# tints:")[0].split('import math', 1)[1])  # fmt, rrect, circle, slab, box, rod, ribbon

SHELL = ((0.20, 0.27, 0.46), (0.22, 0.30, 0.50))
SHELL_HI = ((0.30, 0.40, 0.66), (0.34, 0.45, 0.70))
SCREEN = ((0.07, 0.11, 0.22), (0.11, 0.16, 0.30))
BLUE = ((0.16, 0.58, 1.00), (0.05, 0.44, 0.92))
CYAN = ((0.24, 0.90, 1.00), (0.00, 0.66, 0.86))
VIOLET = ((0.58, 0.46, 1.00), (0.42, 0.30, 0.92))
WHITE = ((0.90, 0.95, 1.00), (0.88, 0.93, 0.99))
DIM = ((0.44, 0.52, 0.68), (0.58, 0.66, 0.80))
METAL_TINT = ((0.62, 0.72, 0.90), (0.50, 0.60, 0.78))


def smooth(points, steps=8):
    """Closed Catmull-Rom curve through the given points."""
    out = []
    n = len(points)
    for i in range(n):
        p0, p1, p2, p3 = (points[(i + k - 1) % n] for k in range(4))
        for s in range(steps):
            t = s / steps
            out.append(tuple(0.5 * (2*p1[d] + (p2[d]-p0[d])*t + (2*p0[d]-5*p1[d]+4*p2[d]-p3[d])*t*t + (3*p1[d]-p0[d]-3*p2[d]+p3[d])*t**3) for d in (0, 1)))
    return out


def shifted(points, cx, cy, k):
    return [(cx + x*k, cy + y*k) for x, y in points]


def pad_parts(cx=0.0, cy=0.0, k=1.0, z=0.0):
    """Original controller with the familiar asymmetric layout (left stick high, d-pad low); no logo or letters."""
    half = [(0.0, 0.44), (0.30, 0.46), (0.58, 0.53), (0.80, 0.43), (0.92, 0.16), (0.99, -0.26), (0.95, -0.56),
            (0.78, -0.66), (0.62, -0.55), (0.44, -0.34), (0.24, -0.27)]
    outline = smooth(half + [(0.0, -0.27)] + [(-x, y) for x, y in reversed(half[1:])], 5)
    s = lambda x, y: (cx + x*k, cy + y*k)
    z1 = lambda h: round(z + h*k, 4)
    top = z1(0.22)
    cap = lambda x, y, r, h: rod(*s(x, y), r*k, top, z1(h), 0.028*k, 28)
    sticks_at = ((-0.52, 0.14), (0.25, -0.09))
    buttons_at = ((0.53, 0.32), (0.53, -0.02), (0.36, 0.15), (0.70, 0.15))
    return {
        "body": [slab(shifted(outline, cx, cy, k), z, top, 0.07*k)],
        "bumpers": [slab(shifted(rrect(0.40, 0.085, 0.04), cx + side*0.53*k, cy + 0.505*k, k), z1(0.04), z1(0.17), 0.02*k) for side in (-1, 1)],
        "wells": [rod(*s(x, y), 0.18*k, top, z1(0.245), 0.008*k, 36) for x, y in sticks_at]
                 + [rod(*s(x, y), 0.098*k, top, z1(0.235), 0.006*k) for x, y in buttons_at],
        "sticks": [cap(x, y, 0.125, 0.36) for x, y in sticks_at],
        "dpad": [box(*s(-0.26, -0.09), 0.32*k, 0.105*k, top, z1(0.29), 0.015*k),
                 box(*s(-0.26, -0.09), 0.105*k, 0.32*k, top, z1(0.29), 0.015*k)],
        "buttons": [cap(x, y, 0.076, 0.31) for x, y in buttons_at],
        "menu": [slab(shifted(rrect(0.13, 0.06, 0.028), cx + side*0.11*k, cy + 0.15*k, k), top, z1(0.255), 0.008*k) for side in (-1, 1)],
    }


def pad(cx=0.0, cy=0.0, k=1.0, z=0.0):
    p = pad_parts(cx, cy, k, z)
    return [(SHELL_HI, False, p["body"]), (BLUE, False, p["bumpers"]), (SCREEN, False, p["wells"]), (DIM, False, p["sticks"]),
            (WHITE, False, p["dpad"] + p["menu"]), (CYAN, False, p["buttons"])]


def monitor(w=1.86, h=1.16, cx=0.0, cy=0.14):
    frame = [slab(rrect(w, h, 0.10, cx, cy), 0.0, 0.14, 0.04, [rrect(w - 0.14, h - 0.14, 0.05, cx, cy)])]
    stand = [box(cx, cy - h/2 - 0.11, 0.22, 0.24, 0.0, 0.10), slab(rrect(0.74, 0.10, 0.045, cx, cy - h/2 - 0.24), 0.0, 0.12, 0.025)]
    screen = [slab(rrect(w - 0.10, h - 0.10, 0.05, cx, cy), 0.0, 0.07, 0.0)]
    return [(SHELL_HI, False, frame + stand), (SCREEN, False, screen)]


def line(points, width=0.045, z0=0.07, z1=0.10):
    return slab(ribbon(points, width), z0, z1, 0.0)


def bars(x, base, heights, width, gap, z1=0.14):
    return [box(x + i*(width + gap), base + h/2, width, h, 0.0, z1, 0.022) for i, h in enumerate(heights)]


def session():
    graph = [line([(-0.76, -0.14), (-0.52, 0.00), (-0.32, -0.08), (-0.08, 0.20), (0.12, 0.12), (0.36, 0.40), (0.56, 0.34), (0.76, 0.54)])]
    chips = [slab(rrect(0.36, 0.09, 0.04, -0.58, 0.56), 0.07, 0.11, 0.0), slab(rrect(0.24, 0.09, 0.04, -0.22, 0.56), 0.07, 0.11, 0.0)]
    controller = pad(0.46, -0.52, 0.56, 0.16)
    return monitor() + [(CYAN, False, graph), (BLUE, False, chips)] + controller


def performance():
    def arc(a0, a1, r0, r1, z0, z1):
        outer = [(r1*math.cos(math.radians(a)), r1*math.sin(math.radians(a))) for a in (a0 + (a1-a0)*i/24 for i in range(25))]
        inner = [(r0*math.cos(math.radians(a)), r0*math.sin(math.radians(a))) for a in (a1 - (a1-a0)*i/24 for i in range(25))]
        return slab(outer + inner, z0, z1, 0.015)
    face = [slab(circle(0.98, n=64), 0.0, 0.10, 0.05)]
    dial = [slab(circle(0.82, n=64), 0.10, 0.12, 0.0)]
    ticks = [box(0.62*math.cos(math.radians(a)), 0.62*math.sin(math.radians(a)), 0.07, 0.07, 0.12, 0.17, 0.012) for a in range(-30, 211, 40)]
    needle = [slab([(-0.05, -0.04), (0.04, -0.06), (0.48, 0.52), (0.44, 0.55)], 0.18, 0.24, 0.0), rod(0.0, 0.0, 0.13, 0.12, 0.28, 0.035, 28)]
    return [(SHELL, False, face), (SCREEN, False, dial), (BLUE, False, [arc(60, 210, 0.70, 0.80, 0.12, 0.18)]),
            (VIOLET, False, [arc(-30, 52, 0.70, 0.80, 0.12, 0.18)]), (WHITE, False, ticks), (CYAN, False, needle)]


def profiles():
    board = [slab(rrect(1.86, 1.66, 0.16), 0.0, 0.14, 0.05)]
    rails = [slab(rrect(1.30, 0.09, 0.044, 0.0, y), 0.14, 0.17, 0.0) for y in (0.44, 0.0, -0.44)]
    lit = [slab(rrect(w, 0.09, 0.044, -0.65 + w/2, y), 0.14, 0.19, 0.0) for y, w in ((0.44, 0.92), (0.0, 0.42), (-0.44, 0.68))]
    knobs = [rod(x, y, 0.135, 0.19, 0.32, 0.045, 32) for x, y in ((0.27, 0.44), (-0.23, 0.0), (0.03, -0.44))]
    return [(SHELL_HI, False, board), (SCREEN, False, rails), (CYAN, False, lit), (WHITE, False, knobs)]


def compare():
    base = [slab(rrect(1.90, 1.72, 0.14), 0.0, 0.08, 0.035)]
    before = bars(-0.66, -0.66, [0.58, 0.44], 0.24, 0.52, 0.22)
    after = bars(-0.38, -0.66, [1.20, 1.02], 0.24, 0.52, 0.30)
    floor = [box(0.0, -0.73, 1.56, 0.07, 0.08, 0.16, 0.012)]
    return [(SHELL, False, base), (DIM, False, before), (CYAN, False, after), (WHITE, False, floor)]


def diagnosis():
    pins = []
    for k in range(5):
        t = -0.40 + k*0.20
        pins += [box(-0.18 + t, 0.92, 0.09, 0.16, 0.0, 0.08), box(-0.18 + t, -0.56, 0.09, 0.16, 0.0, 0.08),
                 box(-0.92, 0.18 + t, 0.16, 0.09, 0.0, 0.08), box(0.56, 0.18 + t, 0.16, 0.09, 0.0, 0.08)]
    board = [slab(rrect(1.30, 1.30, 0.13, -0.18, 0.18), 0.0, 0.14, 0.04)]
    die = [slab(rrect(0.66, 0.66, 0.07, -0.18, 0.18), 0.14, 0.22, 0.03)]
    ring = [slab(circle(0.48, 0.28, -0.24, 48), 0.30, 0.44, 0.04, [circle(0.34, 0.28, -0.24, 48)])]
    handle = [slab(ribbon([(0.60, -0.56), (0.96, -0.92)], 0.19), 0.28, 0.42, 0.04)]
    pulse = [line([(0.02, -0.24), (0.14, -0.24), (0.24, -0.11), (0.34, -0.36), (0.44, -0.24), (0.54, -0.24)], 0.038, 0.24, 0.34)]
    return [(SHELL_HI, False, board), (METAL_TINT, True, pins), (BLUE, False, die), (WHITE, True, ring), (SHELL, False, handle), (CYAN, False, pulse)]


def cpu(cx, k, lit):
    """Processor seen from above with eight cores; `lit` of them work."""
    s = lambda x, y: (cx + x*k, y*k)
    pins = []
    for i in range(6):
        t = -0.55 + i*0.22
        pins += [box(*s(t, 0.90), 0.09*k, 0.16*k, 0.0, 0.07*k), box(*s(t, -0.90), 0.09*k, 0.16*k, 0.0, 0.07*k)]
    board = [slab(rrect(1.50*k, 1.66*k, 0.13*k, cx, 0.0), 0.0, 0.14*k, 0.04*k)]
    on, off = [], []
    for index, (x, y) in enumerate((x, y) for x in (-0.30, 0.30) for y in (0.54, 0.18, -0.18, -0.54)):
        (on if index < lit else off).append(slab(rrect(0.48*k, 0.28*k, 0.06*k, *s(x, y)), 0.14*k, (0.30 if index < lit else 0.19)*k, 0.03*k))
    return pins, board, on, off


def unhobblex():
    pins_a, board_a, on_a, off_a = cpu(-1.04, 0.74, 1)
    pins_b, board_b, on_b, off_b = cpu(1.04, 0.92, 8)
    arrow = [slab([(-0.34, 0.11), (-0.02, 0.11), (-0.02, 0.28), (0.28, 0.0), (-0.02, -0.28), (-0.02, -0.11), (-0.34, -0.11)], 0.06, 0.20, 0.03)]
    return [(METAL_TINT, True, pins_a + pins_b), (SHELL, False, board_a), (SHELL_HI, False, board_b), (DIM, False, on_a),
            (SCREEN, False, off_a), (CYAN, False, on_b[:4]), (BLUE, False, on_b[4:]), (VIOLET, False, arrow)]


def overlay():
    scene = [slab([(-0.72, -0.30), (-0.26, 0.16), (0.02, -0.08), (0.34, 0.30), (0.78, -0.30)], 0.07, 0.11, 0.0)]
    sun = [rod(0.52, 0.48, 0.12, 0.07, 0.11, 0.0, 32)]
    hud = [slab(rrect(0.92, 0.62, 0.09, -0.44, 0.40), 0.22, 0.34, 0.035)]
    rows = [slab(rrect(w, 0.085, 0.04, -0.82 + w/2, y), 0.34, 0.39, 0.0) for y, w in ((0.56, 0.42), (0.38, 0.72), (0.22, 0.54))]
    return monitor() + [(BLUE, False, scene), (VIOLET, False, sun), (SHELL, False, hud), (CYAN, False, rows)]


def beforeafter():
    plates = [slab(rrect(0.98, 1.36, 0.12, -0.88, 0.0), 0.0, 0.10, 0.04)], [slab(rrect(0.98, 1.36, 0.12, 0.88, 0.0), 0.0, 0.10, 0.04)]
    low = bars(-1.20, -0.52, [0.30, 0.44, 0.36], 0.18, 0.14, 0.24)
    high = bars(0.56, -0.52, [0.66, 1.06, 0.86], 0.18, 0.14, 0.34)
    arrow = [slab([(-0.24, 0.09), (0.02, 0.09), (0.02, 0.24), (0.26, 0.0), (0.02, -0.24), (0.02, -0.09), (-0.24, -0.09)], 0.04, 0.18, 0.025)]
    return [(SHELL, False, plates[0]), (SHELL_HI, False, plates[1]), (DIM, False, low), (CYAN, False, high), (VIOLET, False, arrow)]


MODELS = {
    "gb-gamepad": pad(), "gb-performance": performance(), "gb-profiles": profiles(), "gb-compare": compare(),
    "gb-diagnosis": diagnosis(), "gbhero-session": session(), "gbhero-unhobblex": unhobblex(), "gbhero-overlay": overlay(),
    "gbhero-beforeafter": beforeafter(),
}



def write(models, path):
    manifest = {}
    for name, parts in models.items():
        entry = []
        for index, (tint, metal, shapes) in enumerate(parts):
            part = f"{name.replace('-', '_')}_{index}"  # Sculta names have no hyphen
            expression = shapes[0] + "".join(f" | add({shape})" for shape in shapes[1:])
            open(part + ".sculta", "w").write(f"{part} = {expression}\n")
            entry.append({"part": part, "dark": tint[0], "light": tint[1], "metal": metal})
        manifest[name] = entry
    json.dump(manifest, open(path, "w"), indent=1)


write(MODELS, "manifest-120.json")

# Animated menu icon: top view, one file per moving layer, all in the same frame (compose_gaming.py).
nav = pad_parts(0.0, 0.05, 0.94)
BODY = ((0.36, 0.64, 1.00), (0.20, 0.50, 0.94))
NAVY = ((0.09, 0.14, 0.30), (0.08, 0.13, 0.30))
PALE = ((1.42, 1.48, 1.60), (1.42, 1.48, 1.60))  # above 1.0 so flat tops stay white, as the App Center tiles
write({
    "gaming-pad": [(BLUE, False, nav["bumpers"]), (BODY, False, nav["body"]), (NAVY, False, nav["wells"]),
                   (PALE, False, nav["dpad"] + nav["menu"])],
    "gaming-sticks": [(PALE, False, nav["sticks"])],
    "gaming-buttons": [(((0.55, 1.45, 1.55), (1.00, 1.50, 1.60)), False, nav["buttons"])],
}, "manifest-120-nav.json")
