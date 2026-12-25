"""Multi-part OBJ (exported by Sculta) -> RGBA PNG in a fixed three-quarter view, with a z-buffer.
usage: python shade_iso.py <manifest>.json <obj dir> <output dir>
Writes <name>-dark.png and <name>-light.png for every model of the manifest (see models_117.py)."""
import json
import sys

import cv2
import numpy as np

SS = 4  # supersampling


def load(path):
    vertices, faces = [], []
    for line in open(path):
        if line.startswith("v "):
            vertices.append([float(x) for x in line.split()[1:4]])
        elif line.startswith("f "):
            faces.append([int(t.split("/")[0]) - 1 for t in line.split()[1:]])
    return np.array(vertices), faces


def newell(points):
    q = np.roll(points, -1, 0)
    n = np.array([((points[:, 1]-q[:, 1])*(points[:, 2]+q[:, 2])).sum(),
                  ((points[:, 2]-q[:, 2])*(points[:, 0]+q[:, 0])).sum(),
                  ((points[:, 0]-q[:, 0])*(points[:, 1]+q[:, 1])).sum()])
    return n / (np.linalg.norm(n) + 1e-15)


def view(tilt, turn):
    a, b = np.radians(turn), np.radians(-tilt)
    z = np.array([[np.cos(a), -np.sin(a), 0], [np.sin(a), np.cos(a), 0], [0, 0, 1]])
    x = np.array([[1, 0, 0], [0, np.cos(b), -np.sin(b)], [0, np.sin(b), np.cos(b)]])
    return x @ z


def render(parts, px, rotation, half, offset):
    size = px * SS
    depth = np.full((size, size), -1e9, np.float32)
    normal = np.zeros((size, size, 3), np.float32)
    colour = np.zeros((size, size, 3), np.float32)
    metal = np.zeros((size, size), bool)
    for vertices, faces, tint, is_metal in parts:
        v = vertices @ rotation.T - offset
        normals = [newell(v[f]) for f in faces]
        shared = {}
        for i, f in enumerate(faces):
            for k in f:
                shared.setdefault(tuple(np.round(v[k], 5)), []).append(i)

        def corner(i, k):
            n = sum(normals[j] for j in shared[tuple(np.round(v[k], 5))] if normals[j] @ normals[i] > 0.64)
            return n / (np.linalg.norm(n) + 1e-15)

        screen = np.stack([(v[:, 0]/half + 1)*size/2, (1 - v[:, 1]/half)*size/2], 1)
        for i, f in enumerate(faces):
            n = normals[i]
            if n[2] <= 1e-3:
                continue
            points = screen[f]
            x0, y0 = np.floor(points.min(0)).astype(int).clip(0, size-1)
            x1, y1 = np.ceil(points.max(0)).astype(int).clip(0, size-1)
            mask = np.zeros((y1-y0+1, x1-x0+1), np.uint8)
            cv2.fillPoly(mask, [np.round((points - [x0 + .5, y0 + .5])*16).astype(np.int32)], 1, shift=4)
            ys, xs = np.nonzero(mask)
            if not len(ys):
                continue
            ys, xs = ys + y0, xs + x0
            # Planar face: depth from its plane equation in view space.
            wx = ((xs + .5)/size*2 - 1)*half
            wy = (1 - (ys + .5)/size*2)*half
            p = v[f[0]]
            z = p[2] - (n[0]*(wx - p[0]) + n[1]*(wy - p[1]))/n[2]
            near = z > depth[ys, xs]
            ys, xs, z = ys[near], xs[near], z[near]
            if len(f) == 4:  # smooth shading across bevels
                nn = np.zeros((len(ys), 3))
                points3 = np.array([(wx[near]), (wy[near])]).T
                corners = np.array([corner(i, k) for k in f])
                d = np.linalg.norm(points3[:, None, :] - v[f][None, :, :2], axis=2)
                w = 1/(d**2 + 1e-6)
                nn = (w[:, :, None]*corners[None]).sum(1)/w.sum(1)[:, None]
            else:
                nn = np.broadcast_to(n, (len(ys), 3))
            depth[ys, xs] = z
            normal[ys, xs] = nn
            colour[ys, xs] = tint
            metal[ys, xs] = is_metal
    solid = depth > -1e8
    normal /= np.linalg.norm(normal, axis=2, keepdims=True) + 1e-9
    light = np.array([-0.45, 0.62, 0.64])
    light /= np.linalg.norm(light)
    halfway = light + [0, 0, 1]
    halfway /= np.linalg.norm(halfway)
    diffuse = np.clip(normal @ light, 0, 1)
    spec = 0.42*np.clip(normal @ halfway, 0, 1)**30
    # Contact shadow: pixels lower than their neighbourhood sit in a crevice.
    filled = np.where(solid, depth, depth[solid].min()).astype(np.float32)
    occlusion = np.clip((cv2.GaussianBlur(filled, (0, 0), size*0.018) - filled)*2.6, 0, 0.42)
    height = np.linspace(1.06, 0.90, size, dtype=np.float32)[:, None]  # studio ambient falls off downwards
    lum = (0.34 + 0.72*diffuse)*(1 - occlusion)*height
    rgb = colour*lum[..., None] + (spec*(1 - occlusion))[..., None]
    # Metal parts ("metal" in the manifest) get a diagonal brushed sheen on top of the studio light.
    ramp = np.linspace(0, 1, size, dtype=np.float32)
    sheen = 1 + 0.16*np.sin((ramp[None, :] + ramp[:, None])*np.pi*2.6)
    rgb = np.clip(np.where(metal[..., None], rgb*sheen[..., None], rgb), 0, 1)
    alpha = solid.astype(np.float32)
    small = cv2.resize(np.dstack([rgb*alpha[..., None], alpha]).astype(np.float32), (px, px), interpolation=cv2.INTER_AREA)
    a = small[..., 3:]
    c = np.where(a > 1e-4, small[..., :3]/np.maximum(a, 1e-4), 0)
    assert a.max() > 0.9, "empty render"
    return (np.dstack([c[..., ::-1], a])*255 + .5).astype(np.uint8)


manifest, objects, output = json.load(open(sys.argv[1])), sys.argv[2], sys.argv[3]
cache = {}
for name, parts in manifest.items():
    segment = name.startswith("seg-")
    rotation = view(0, 0) if segment else view(34, 0 if name in ("thermo", "power") else -24)
    meshes = []
    for part in parts:
        if part["part"] not in cache:
            cache[part["part"]] = load(f"{objects}/{part['part']}.obj")
        meshes.append(cache[part["part"]])
    # Frame every model on its own projected bounds so none is clipped or undersized.
    everything = np.concatenate([v @ rotation.T for v, _ in meshes])
    low, high = everything.min(0), everything.max(0)
    offset = np.array([(low[0]+high[0])/2, (low[1]+high[1])/2, 0])
    half = max(high[0]-low[0], high[1]-low[1])/2*(1.0 if segment else 1.04)
    px = 64 if segment else 96 if name in ("thermo", "power", "fan") else 360 if name.startswith(("gbhero-", "welcome-")) else 240 if name.startswith("net-") else 160
    for theme in ("dark", "light"):
        image = render([(v, f, np.array(part[theme]), part.get("metal", False)) for (v, f), part in zip(meshes, parts)], px, rotation, half, offset)
        if segment:  # crop to the cell so WPF can stretch it edge to edge
            ys, xs = np.nonzero(image[..., 3] > 8)
            image = cv2.resize(image[ys.min():ys.max()+1, xs.min():xs.max()+1], (20, 32), interpolation=cv2.INTER_AREA)
        cv2.imwrite(f"{output}/{name}-{theme}.png", image, [cv2.IMWRITE_PNG_COMPRESSION, 9])
    print(name, px)
