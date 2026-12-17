"""Barra de resultado do Benchmark (1.1.1, Etapa 03F): cápsula com moldura tubular e preenchimento de vidro.
uso: python bar.py models        -> bar-rim.sculta e bar-glass.sculta
     python bar.py pngs <saida>  -> depois de gerar bar-rim.obj e bar-glass.obj com o render.mjs
Os PNGs saem em 192x48 (cápsula 4:1): o app os desenha em três fatias, pontas fixas e miolo esticado."""
import math, subprocess, sys, tempfile, os

CAP, R, TUBE = 1.5, 0.5, 0.062   # centro das pontas, raio externo, raio da seção da moldura


def stadium(radius, steps=40):
    right = [(CAP + radius*math.cos(a), radius*math.sin(a)) for a in [-math.pi/2 + math.pi*i/steps for i in range(steps+1)]]
    return right + [(-x, -y) for x, y in right]


def models():
    # duas metades em U: um tubo fechado num traço só é recusado por se sobrepor no fechamento
    r = R - TUBE
    right = [(0, -r)] + stadium(r)[:41] + [(0, r)]
    halves = [",".join(f"({x*s:.4f},{y*s:.4f},0)" for x, y in right) for s in (1, -1)]
    open("bar-rim.sculta", "w").write(
        f'rim = tube([{halves[0]}],r={TUBE}) | add(tube([{halves[1]}],r={TUBE})) | smooth(60) | mat("steel",color=(0.62,0.78,0.9),metallic=1,roughness=0.3)\n')
    body = ",".join(f"({x:.4f},{y:.4f})" for x, y in stadium(R - 2*TUBE + 0.01))
    open("bar-glass.sculta", "w").write(
        f'glass = extrude2d([{body}],0,0.30) | bevel(top_rim,0.25,segs=8) | smooth(60) | mat("steel",color=(1,1,1),metallic=1,roughness=0.2)\n')


def pngs(out):
    import cv2, numpy as np
    px, h = 192, 48

    def shaded(model, mode, tint):
        with tempfile.TemporaryDirectory() as tmp:
            png = os.path.join(tmp, "s.png")
            subprocess.run([sys.executable, "shade.py", model, png, str(px), "2.0", mode, tint], check=True)
            img = cv2.imread(png, cv2.IMREAD_UNCHANGED).astype(np.float32)/255
        return img[(px-h)//2:(px+h)//2]

    for name, tint in (("dark", "0.20,0.68,0.84"), ("light", "0.55,0.70,0.90")):
        img = shaded("bar-rim.obj", "fixed", tint)
        cv2.imwrite(f"{out}/bar-rim-{name}.png", (img*255 + .5).astype(np.uint8))

    # vidro: só luz e sombra com alfa, para sobrepor a qualquer cor de preenchimento
    img = shaded("bar-glass.obj", "fixed", "1,1,1")
    cover = img[..., 3]
    y = (np.arange(h)[:, None] + .5)/h
    ny = np.clip((0.5 - y)/(R - 2*TUBE)*2, -1, 1) * np.ones_like(cover)
    lum = img[..., :3].mean(2)
    light = (0.30*np.exp(-((ny - 0.55)/0.30)**2) + 0.10*np.clip(lum - 0.85, 0, 1)) * cover
    dark = 0.34*np.clip(-ny, 0, 1)**1.6 * cover
    alpha = light + dark
    value = np.where(alpha > 1e-4, light/np.maximum(alpha, 1e-4), 0)
    glass = np.dstack([value, value, value, alpha])
    cv2.imwrite(f"{out}/bar-glass.png", (glass*255 + .5).astype(np.uint8))


if sys.argv[1] == "models": models()
else: pngs(sys.argv[2])
