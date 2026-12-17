"""Gera os .sculta (fonte dos modelos). Unidade: 1.0 = raio de referência de cada peça."""
import math
def ring_profile(pts): return ",".join(f"({r:.4f},{z:.4f})" for r, z in pts + pts[:1])
def poly(pts): return ",".join(f"({x:.4f},{y:.4f})" for x, y in pts)

# 1. aro do gauge: perfil torneado, coroa arredondada + degrau interno
crown = [(0.952 + 0.048*math.cos(a), 0.05 + 0.075*math.sin(a)) for a in [i*math.pi/10 for i in range(11)]]
prof = [(0.885, 0.0), (1.0, 0.0)] + crown + [(0.898, 0.038), (0.885, 0.022)]
open("bezel.sculta", "w").write(
  f'bezel = revolve([{ring_profile(prof)}],segs=128) | smooth(50) | mat("steel",color=(0.62,0.68,0.76),metallic=1,roughness=0.32)\n')

# 2. ponteiro orbital: lâmina com vinco central, aponta para +X, vive entre r=0.60 e r=0.875
sec = lambda x, w, h: (x, w, h)
pts = [(0.600, 0.030), (0.640, 0.046), (0.875, 0.007), (0.875, -0.007), (0.640, -0.046), (0.600, -0.030)]
open("needle.sculta", "w").write(
  f'needle = extrude2d([{poly(pts)}],0,0.03) | bevel(top_rim,0.011,segs=3) | smooth(50) | mat("steel",color=(0.9,0.93,0.97),metallic=1,roughness=0.25)\n')

# 3. engrenagem do logo: 8 dentes, medidas tiradas do logo.png (ponta 65 px, raiz 51 px, furo 35 px)
tip, root, hole = 1.0, 51/65, 35.2/65
outer, N, S = [], 8, 12
for k in range(N*S):
    t = (k % S)/S                       # 0 = centro do dente
    u = min(t, 1-t)*2                   # 0 no dente, 1 no vale
    e0, e1 = 0.34, 0.60
    s = min(max((u-e0)/(e1-e0), 0), 1); s = s*s*(3-2*s)
    r = tip + (root-tip)*s
    a = math.pi/2 + 2*math.pi*k/(N*S)
    outer.append((r*math.cos(a), r*math.sin(a)))
inner = [(hole*math.cos(2*math.pi*i/96), hole*math.sin(2*math.pi*i/96)) for i in range(96)]
open("gear.sculta", "w").write(
  f'gear = extrude2d([{poly(outer)}],0,0.16,holes=[[{poly(inner)}]]) | bevel(top_rim,0.079,segs=4) | add(torus(0.625,0.075,segs=96,rings=24) | move(0,0,0.15)) | smooth(50) | mat("steel",color=(0.78,0.88,0.99),metallic=1,roughness=0.3)\n')

# 4. setas de atualização: tubo ao longo do arco + ponta cônica, segunda seta = mesma a 180 graus
R, rt, a0, a1 = 0.64, 0.125, 8, 150
out = ""
for i, rot in enumerate((0, 180)):
    pts = [(R*math.cos(math.radians(d+rot)), R*math.sin(math.radians(d+rot)), 0) for d in [a1 + (a0-a1)*k/28 for k in range(29)]]
    path = ",".join(f"({x:.4f},{y:.4f},{z})" for x, y, z in pts)
    h, ang = 0.44, a0 + rot
    tx, ty = math.sin(math.radians(ang)), -math.cos(math.radians(ang))   # tangente horária
    cx, cy = R*math.cos(math.radians(ang)) + tx*h*0.42, R*math.sin(math.radians(ang)) + ty*h*0.42
    out += f'arrow{i} = tube([{path}],r={rt}) | add(cone(0.31,0.012,{h},segs=64) | align(z,center,0) | rot(0,90,0) | rot(0,0,{ang-90:.3f}) | move({cx:.4f},{cy:.4f},0)) | smooth(60) | mat("steel",color=(0.2,0.7,1.0),metallic=1,roughness=0.3)\n'
open("arrows.sculta", "w").write(out)
