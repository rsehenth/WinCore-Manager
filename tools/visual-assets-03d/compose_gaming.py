"""Shades the Gaming Boost menu layers (models_120.py) with shade.py and composes the static icon.
usage: python compose_gaming.py <folder with manifest-120-nav.json> <obj folder> <Assets/Visual> <Assets/Icons/gaming_boost.png>
Every layer keeps the whole frame, so they overlay exactly in WPF. Prints the layer union (cx, cy, span) for ArtBounds."""
import json, os, subprocess, sys, tempfile, numpy as np, cv2
src, objs, out, icon = sys.argv[1:5]
shade = os.path.join(os.path.dirname(os.path.abspath(__file__)), "shade.py")


def over(layers):  # premultiplied colour + alpha
    canvas = np.zeros_like(layers[0])
    for image in layers:
        a = image[..., 3:]
        canvas[..., :3] = canvas[..., :3] * (1 - a) + image[..., :3] * a
        canvas[..., 3:] = canvas[..., 3:] * (1 - a) + a
    return canvas


def save(path, canvas, px=None):
    if px: canvas = cv2.resize(canvas, (px, px), interpolation=cv2.INTER_AREA)
    al = canvas[..., 3:]
    colour = np.where(al > 1e-4, canvas[..., :3] / np.maximum(al, 1e-4), 0)
    cv2.imwrite(path, (np.dstack([colour, al]) * 255 + .5).astype(np.uint8))


def read(path):
    image = cv2.imread(path, cv2.IMREAD_UNCHANGED).astype(np.float32) / 255
    image[..., :3] *= image[..., 3:]
    return image


manifest = json.load(open(os.path.join(src, "manifest-120-nav.json")))
with tempfile.TemporaryDirectory() as temp:
    for theme in ("dark", "light"):
        layers = []
        for name, parts in manifest.items():
            shaded = []
            for part in parts:
                png = os.path.join(temp, part["part"] + ".png")
                tint = ",".join(str(c) for c in part[theme])
                subprocess.run([sys.executable, shade, os.path.join(objs, part["part"] + ".obj"), png, "192", "1.0", "fixed", tint], check=True)
                shaded.append(read(png))
            layers.append(over(shaded))
            save(os.path.join(out, f"{name}-{theme}.png"), layers[-1])
        if theme == "light":
            rest = over(layers)
ys, xs = np.where(rest[..., 3] > 0.02)
h, w = rest.shape[:2]
x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
print("bounds cx=%.3f cy=%.3f span=%.3f" % ((x0 + x1) / 2 / w, (y0 + y1) / 2 / h, max(x1 - x0, y1 - y0) / w))
side = int(round(max(x1 - x0, y1 - y0) * 1.04))
square = np.zeros((side, side, 4), np.float32)
square[(side - (y1 - y0)) // 2:][:y1 - y0, (side - (x1 - x0)) // 2:][:, :x1 - x0] = rest[y0:y1, x0:x1]
save(icon, square, 160)
