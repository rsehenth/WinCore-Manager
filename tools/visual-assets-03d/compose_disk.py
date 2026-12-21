"""Composes the static storage disk PNG (rest pose of the animated layers) and prints the layer bounds.
usage: python compose_disk.py <folder with disk-{body,platter,led}-light.png> <output.png> <px>
The static PNG serves every non-animated consumer (cards, hardware list, themes without 3D art), so the
disk has one rest pose, identical to the animated one. Bounds are (cx, cy, span) as a fraction of the frame."""
import sys, numpy as np, cv2
folder, out, px = sys.argv[1], sys.argv[2], int(sys.argv[3])
layers = [cv2.imread(f"{folder}/disk-{n}-light.png", cv2.IMREAD_UNCHANGED).astype(np.float32) / 255 for n in ("body", "platter", "led")]
canvas = np.zeros_like(layers[0])  # premultiplied colour + alpha, "over" composition
for im in layers:
    a = im[..., 3:]
    canvas[..., :3] = canvas[..., :3] * (1 - a) + im[..., :3] * a
    canvas[..., 3:] = canvas[..., 3:] * (1 - a) + a
ys, xs = np.where(canvas[..., 3] > 0.02)
h, w = canvas.shape[:2]
x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
print("bounds cx=%.3f cy=%.3f span=%.3f" % ((x0 + x1) / 2 / w, (y0 + y1) / 2 / h, max(x1 - x0, y1 - y0) / w))
side = int(round(max(x1 - x0, y1 - y0) * 1.04))
cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
sq = np.zeros((side, side, 4), np.float32)
sx, sy = cx - side // 2, cy - side // 2
sq[max(0, -sy):min(side, h - sy), max(0, -sx):min(side, w - sx)] = canvas[max(0, sy):min(h, sy + side), max(0, sx):min(w, sx + side)]
res = cv2.resize(sq, (px, px), interpolation=cv2.INTER_AREA)
al = res[..., 3:]
col = np.where(al > 1e-4, res[..., :3] / np.maximum(al, 1e-4), 0)
cv2.imwrite(out, (np.dstack([col, al]) * 255 + .5).astype(np.uint8))  # cv2 reads and writes BGR, so no swap
print(out, px)
