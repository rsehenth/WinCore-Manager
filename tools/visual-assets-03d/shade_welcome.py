"""Scenes of models_121.py (OBJ parts exported by Sculta) -> layered RGBA PNGs with cast shadows and glow.
usage: python shade_welcome.py <manifest-121.json> <obj dir> <output dir> [scene prefix]
Writes welcome-<scene>-<layer>.png (news and fixmypc scenes keep their own name); every layer of a scene shares one camera frame, so they stack exactly."""
import json
import sys

import cv2
import numpy as np

SS = 3  # supersampling
TILT, TURN = 56.0, -26.0


def triangulate(v, face):
    """Ear clipping in the face plane: caps of notched outlines are concave, so a fan would fill the notches."""
    if len(face) == 3:
        return [face]
    p = v[face]
    q = np.roll(p, -1, 0)
    normal = np.array([((p[:, 1]-q[:, 1])*(p[:, 2]+q[:, 2])).sum(), ((p[:, 2]-q[:, 2])*(p[:, 0]+q[:, 0])).sum(),
                       ((p[:, 0]-q[:, 0])*(p[:, 1]+q[:, 1])).sum()])
    drop = int(np.argmax(np.abs(normal)))
    flat = p[:, [(drop+1) % 3, (drop+2) % 3]] * [1 if normal[drop] > 0 else -1, 1]

    def cross(a, b, c):
        return (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0])

    left, out = list(range(len(face))), []
    while len(left) > 3:
        for i in range(len(left)):
            a, b, c = left[i-1], left[i], left[(i+1) % len(left)]
            if cross(flat[a], flat[b], flat[c]) <= 1e-12:
                continue
            if any(min(cross(flat[a], flat[b], flat[k]), cross(flat[b], flat[c], flat[k]), cross(flat[c], flat[a], flat[k])) > 1e-12
                   for k in left if k not in (a, b, c)):
                continue
            out.append([face[a], face[b], face[c]])
            del left[i]
            break
        else:
            break  # degenerate rest: nothing visible to add
    if len(left) == 3:
        out.append([face[k] for k in left])
    return out


def load(path):
    vertices, faces = [], []
    for line in open(path):
        if line.startswith("v "):
            vertices.append([float(x) for x in line.split()[1:4]])
        elif line.startswith("f "):
            faces.append([int(t.split("/")[0]) - 1 for t in line.split()[1:]])
    v = np.array(vertices)
    return v, np.array([triangle for face in faces for triangle in triangulate(v, face)])


def view(tilt, turn):
    a, b = np.radians(turn), np.radians(-tilt)
    z = np.array([[np.cos(a), -np.sin(a), 0], [np.sin(a), np.cos(a), 0], [0, 0, 1]])
    x = np.array([[1, 0, 0], [0, np.cos(b), -np.sin(b)], [0, np.sin(b), np.cos(b)]])
    return x @ z


def smooth_normals(v, f):
    """Per corner normals: neighbours are averaged unless they form a crease."""
    face = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
    length = np.linalg.norm(face, axis=1, keepdims=True)
    unit = face / (length + 1e-15)
    keys = [tuple(p) for p in np.round(v, 4)]
    shared = {}
    for i, tri in enumerate(f):
        for k in tri:
            shared.setdefault(keys[k], []).append(i)
    corners = np.zeros((len(f), 3, 3))
    for i, tri in enumerate(f):
        for c, k in enumerate(tri):
            near = shared[keys[k]]
            total = face[near][unit[near] @ unit[i] > 0.72].sum(0)
            corners[i, c] = total / (np.linalg.norm(total) + 1e-15)
    return unit, corners


def raster(screen, z, size):
    """Yields (triangle, rows, cols, barycentrics, depth) for the pixels each triangle covers."""
    for i in range(len(screen)):
        p = screen[i]
        x0, y0 = np.floor(p.min(0)).astype(int).clip(0, size - 1)
        x1, y1 = np.ceil(p.max(0)).astype(int).clip(0, size - 1)
        d = (p[1, 1] - p[2, 1]) * (p[0, 0] - p[2, 0]) + (p[2, 0] - p[1, 0]) * (p[0, 1] - p[2, 1])
        if abs(d) < 1e-9 or x1 < x0 or y1 < y0:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
        a = ((p[1, 1] - p[2, 1]) * (xs - p[2, 0]) + (p[2, 0] - p[1, 0]) * (ys - p[2, 1])) / d
        b = ((p[2, 1] - p[0, 1]) * (xs - p[2, 0]) + (p[0, 0] - p[2, 0]) * (ys - p[2, 1])) / d
        c = 1 - a - b
        inside = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6)
        if not inside.any():
            continue
        bary = np.stack([a[inside], b[inside], c[inside]], 1)
        rows, cols = (ys[inside] - .5).astype(int), (xs[inside] - .5).astype(int)
        yield i, rows, cols, bary, bary @ z[i]


def project(points, half, centre, size):
    return np.stack([((points[..., 0] - centre[0]) / half + 1) * size / 2,
                     (1 - (points[..., 1] - centre[1]) / half) * size / 2], -1)


KEY = np.array([-0.46, 0.60, 0.66]) / np.linalg.norm([-0.46, 0.60, 0.66])


def light_basis():
    w = KEY
    u = np.cross([0, 1, 0], w)
    u /= np.linalg.norm(u)
    return np.stack([u, np.cross(w, u), w])


def shadow_map(meshes, size):
    basis = light_basis()
    depth = np.full((size, size), -1e9)
    for tris, *_ in meshes:
        t = tris @ basis.T
        screen = project(t, 2.2, (0, 0), size)
        for _, rows, cols, _, z in raster(screen, t[..., 2], size):
            np.maximum.at(depth, (rows, cols), z)
    return depth, basis


def render(layer, shadow, half, centre, px):
    size = px * SS
    depth = np.full((size, size), -1e9)
    normal = np.zeros((size, size, 3))
    colour = np.zeros((size, size, 3))
    glow = np.zeros((size, size))
    metal = np.zeros((size, size))
    for tris, corners, unit, tint, shine, is_metal in layer:
        screen = project(tris, half, centre, size)
        facing = unit[:, 2] > 1e-3
        for i, rows, cols, bary, z in raster(screen[facing], tris[facing][..., 2], size):
            near = z > depth[rows, cols]
            rows, cols = rows[near], cols[near]
            depth[rows, cols] = z[near]
            normal[rows, cols] = bary[near] @ corners[facing][i]
            colour[rows, cols] = tint
            glow[rows, cols] = shine
            metal[rows, cols] = is_metal
    solid = depth > -1e8
    if not solid.any():
        raise SystemExit("empty layer")
    normal /= np.linalg.norm(normal, axis=2, keepdims=True) + 1e-9

    # Cast shadows: bring each visible point into the light's view and compare depths.
    occluders, basis = shadow
    ys, xs = np.nonzero(solid)
    points = np.stack([((xs + .5) / size * 2 - 1) * half + centre[0],
                       (1 - (ys + .5) / size * 2) * half + centre[1], depth[ys, xs]], 1) @ basis.T
    at = project(points, 2.2, (0, 0), occluders.shape[0]).astype(int).clip(0, occluders.shape[0] - 1)
    lit = np.ones((size, size), np.float32)
    lit[ys, xs] = np.where(occluders[at[:, 1], at[:, 0]] > points[:, 2] + 0.055, 0.0, 1.0)
    lit = cv2.GaussianBlur(lit, (0, 0), size * 0.010)

    key = np.clip(normal @ KEY, 0, 1) * (0.35 + 0.65 * lit)
    fill_dir = np.array([0.80, -0.15, 0.58]) / np.linalg.norm([0.80, -0.15, 0.58])
    fill = np.clip(normal @ fill_dir, 0, 1)
    rim = np.clip(1 - normal[..., 2], 0, 1) ** 2.2
    halfway = KEY + [0, 0, 1]
    halfway /= np.linalg.norm(halfway)
    spec = np.clip(normal @ halfway, 0, 1) ** 46 * (0.50 + 0.45 * metal) * lit
    filled = np.where(solid, depth, depth[solid].min()).astype(np.float32)
    occlusion = np.clip((cv2.GaussianBlur(filled, (0, 0), size * 0.016) - filled) * 2.4, 0, 0.45)
    height = np.linspace(1.08, 0.88, size)[:, None]

    rgb = colour * ((0.42 + 0.66 * key) * height)[..., None]
    rgb += colour * (fill[..., None] * np.array([0.16, 0.06, 0.34]))     # violet bounce from the right
    rgb += rim[..., None] * np.array([0.10, 0.42, 0.55])                 # cyan rim
    ramp = np.linspace(0, 1, size)
    sheen = 1 + 0.18 * np.sin((ramp[None, :] * 1.3 + ramp[:, None]) * np.pi * 3.2)
    rgb = np.where(metal[..., None] > 0, rgb * sheen[..., None], rgb)
    rgb *= (1 - occlusion)[..., None]
    rgb += spec[..., None]
    # Lit parts keep their own colour, a little whiter where they face the viewer.
    own = colour + (1 - colour) * (0.30 * np.clip(normal[..., 2], 0, 1) ** 3)[..., None]
    rgb = rgb * (1 - glow[..., None]) + own * glow[..., None]
    rgb = np.clip(rgb, 0, 1)

    alpha = solid.astype(np.float32)
    base = cv2.resize(np.dstack([rgb * alpha[..., None], alpha]).astype(np.float32), (px, px), interpolation=cv2.INTER_AREA)
    halo = (colour * (glow * alpha)[..., None]).astype(np.float32)
    halo = cv2.resize(np.dstack([halo, (glow * alpha).astype(np.float32)]), (px, px), interpolation=cv2.INTER_AREA)
    halo = 0.55 * cv2.GaussianBlur(halo, (0, 0), px * 0.012) + 0.35 * cv2.GaussianBlur(halo, (0, 0), px * 0.038)
    # Premultiplied "screen": the halo only shows where the object does not already cover the pixel.
    out = base + halo * (1 - base[..., 3:])
    a = np.clip(out[..., 3:], 0, 1)
    c = np.clip(np.where(a > 1e-3, out[..., :3] / np.maximum(a, 1e-3), 0), 0, 1)
    return (np.dstack([c[..., ::-1], a]) * 255 + .5).astype(np.uint8)


def main():
    manifest, objects, output = json.load(open(sys.argv[1])), sys.argv[2], sys.argv[3]
    rotation = view(TILT, TURN)
    for name, layers in manifest.items():
        if not name.startswith(sys.argv[4] if len(sys.argv) > 4 else ""):
            continue
        built = {}
        for layer, parts in layers.items():
            built[layer] = []
            for part in parts:
                v, f = load(f"{objects}/{part['part']}.obj")
                v = v @ rotation.T
                unit, corners = smooth_normals(v, f)
                built[layer].append((v[f], corners, unit, np.array(part["colour"]), part["glow"], float(part["metal"])))
        everything = [mesh for meshes in built.values() for mesh in meshes]
        if "back" not in layers:
            points = np.concatenate([mesh[0].reshape(-1, 3) for mesh in everything])
            low, high = points.min(0), points.max(0)
            centre = ((low[0] + high[0]) / 2, (low[1] + high[1]) / 2)
            half, px = max(high[0] - low[0], high[1] - low[1]) / 2 * 1.06, 48 if name == "bullet" else 320 if name.startswith("tools-") else 160
        else:
            half, centre, px = 1.26, (0.0, 0.40), 560
        shadow = shadow_map(everything, 1600)
        for layer, meshes in built.items():
            image = render(meshes, shadow, half, centre, px)
            suffix = "" if len(built) == 1 else f"-{layer}"
            cv2.imwrite(f"{output}/{"" if name.startswith(("news", "fixmypc", "tools")) else "welcome-"}{name}{suffix}.png", image, [cv2.IMWRITE_PNG_COMPRESSION, 9])
        print(name, px)


main()
