"""OBJ (exportado pelo Sculta) -> PNG RGBA, vista de topo ortográfica, sombreamento metálico fixo ou axial.
uso: python shade.py modelo.obj saida.png px raio_do_quadro fixed|axial R,G,B"""
import sys, numpy as np, cv2
src, out, px, half, mode, tint = sys.argv[1], sys.argv[2], int(sys.argv[3]), float(sys.argv[4]), sys.argv[5], np.array([float(c) for c in sys.argv[6].split(",")])
V, F = [], []
for l in open(src):
    if l.startswith("v "): V.append([float(x) for x in l.split()[1:4]])
    elif l.startswith("f "): F.append([int(t.split("/")[0]) - 1 for t in l.split()[1:]])
V = np.array(V)
def newell(f):
    p = V[f]; q = np.roll(p, -1, 0)
    n = np.array([((p[:,1]-q[:,1])*(p[:,2]+q[:,2])).sum(), ((p[:,2]-q[:,2])*(p[:,0]+q[:,0])).sum(), ((p[:,0]-q[:,0])*(p[:,1]+q[:,1])).sum()])
    return n / (np.linalg.norm(n) + 1e-15)
FN = [newell(f) for f in F]
key = {}
for i, f in enumerate(F):
    for v in f: key.setdefault(tuple(np.round(V[v], 5)), []).append(i)
def corner(i, v):
    n = sum(FN[j] for j in key[tuple(np.round(V[v], 5))] if FN[j] @ FN[i] > np.cos(np.radians(50)))
    return n / np.linalg.norm(n)
SS = 4; S = px * SS
N = np.zeros((S, S, 3), np.float32); A = np.zeros((S, S), np.uint8)
scr = lambda p: np.stack([(p[:,0]/half + 1) * S/2, (1 - p[:,1]/half) * S/2], 1)
for i in sorted((i for i in range(len(F)) if FN[i][2] > 1e-3), key=lambda i: V[F[i], 2].mean()):
    f = F[i]; P = scr(V[f])
    if len(f) > 4:
        m = np.zeros((S, S), np.uint8); cv2.fillPoly(m, [np.round(P*16).astype(np.int32)], 1, shift=4)
        N[m > 0] = FN[i]; A[m > 0] = 255; continue
    cn = [corner(i, v) for v in f]
    for t in ([0,1,2], [0,2,3])[:len(f)-2]:
        a, b, c = P[t]
        x0, y0 = np.floor(np.min([a,b,c], 0)).astype(int).clip(0, S-1); x1, y1 = np.ceil(np.max([a,b,c], 0)).astype(int).clip(0, S-1)
        d = (b[1]-c[1])*(a[0]-c[0]) + (c[0]-b[0])*(a[1]-c[1])
        if abs(d) < 1e-9: continue
        X, Y = np.meshgrid(np.arange(x0, x1+1)+.5, np.arange(y0, y1+1)+.5)
        u = ((b[1]-c[1])*(X-c[0]) + (c[0]-b[0])*(Y-c[1]))/d; w = ((c[1]-a[1])*(X-c[0]) + (a[0]-c[0])*(Y-c[1]))/d
        k = 1-u-w; ins = (u >= -1e-4) & (w >= -1e-4) & (k >= -1e-4)
        nn = u[...,None]*cn[t[0]] + w[...,None]*cn[t[1]] + k[...,None]*cn[t[2]]
        N[y0:y1+1, x0:x1+1][ins] = nn[ins]; A[y0:y1+1, x0:x1+1][ins] = 255
N /= np.linalg.norm(N, axis=2, keepdims=True) + 1e-9
nx, ny, nz = N[...,0], N[...,1], N[...,2].clip(0, 1)
if mode == "axial":   # invariante à rotação: pode girar no WPF sem a luz girar junto
    tilt = np.sqrt(nx*nx + ny*ny)
    lum = 0.42 + 0.62*nz**1.6
    spec = 0.20*np.clip((nz-0.86)/0.14, 0, 1)**2 * (0.35 + 0.65*(1 - (A>0)*(N[...,2]>0.9995)))
else:                 # luz-chave fixa no alto à esquerda + ambiente de estúdio
    L = np.array([-0.55, 0.70, 0.62]); L /= np.linalg.norm(L)
    H = L + [0,0,1]; H /= np.linalg.norm(H)
    dif = np.clip(N @ L, 0, 1)
    lum = 0.30 + 0.62*dif + 0.16*np.sin(np.arctan2(ny, nx)*2 + 0.6)*(1-nz) 
    spec = 0.55*np.clip(N @ H, 0, 1)**28
rgb = np.clip(tint[None,None,:]*lum[...,None] + spec[...,None], 0, 1)
a = A.astype(np.float32)/255
pm = cv2.resize(np.dstack([rgb*a[...,None], a]).astype(np.float32), (px, px), interpolation=cv2.INTER_AREA)
al = pm[...,3:]; col = np.where(al > 1e-4, pm[...,:3]/np.maximum(al, 1e-4), 0)
assert al.max() > 0.9, "render vazio"
cv2.imwrite(out, (np.dstack([col[...,::-1], al])*255 + .5).astype(np.uint8))
print(out, px)
