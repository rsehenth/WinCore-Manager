# Modelos dos recursos visuais 3D (1.1.1)

Fontes dos PNGs em `src/WinCoreManager/Assets/Visual/`. Nada desta pasta entra na distribuição: o aplicativo
incorpora só os PNGs.

## Procedência

| Recurso | Origem |
|---|---|
| `bezel-dark.png`, `bezel-light.png` | `bezel.sculta` (aro do medidor), sombreado por `shade.py` |
| `needle-dark.png`, `needle-light.png` | `needle.sculta` (ponteiro), sombreado por `shade.py` |
| `gear.png` | `gear.sculta` (engrenagem da Splash), sombreado por `shade.py` |
| `updates-arrows.png` | `arrows.sculta` (setas de Atualizações), sombreado por `shade.py` |
| `logo-plate.png`, `logo-core.png` | derivados do `Assets/logo.png` do projeto por `logo.py`; o original não é alterado |
| `bar-rim-dark.png`, `bar-rim-light.png`, `bar-glass.png` | `bar.py` (moldura e vidro das barras de resultado do Benchmark, Etapa 03F), sombreados por `shade.py` |

Os modelos são originais deste projeto. Não há imagem de terceiros nem imagem gerada por IA.

## Ferramenta

- Sculta (ex-Forma): https://github.com/wrong-nebula/sculta, licença GPL-3.0-or-later.
- Versão fixada: pacote npm `sculta-3d@0.4.7`.
- Integridade: `sha512-oeWFnEh7Hopje/6h5GTnkAQCjExSiFHFs/9YKz3mlsMg93T00QEtr/w9lucLIJvlmY+zWeDGt5iK+vtElJ0lOg==`
- SHA-256 do `.tgz`: `744818BC9810506E7C927C5AD13334487F1E2126FEB632444087BD514CA38CE7`
- Uso restrito ao desenvolvimento, para gerar geometria. Nenhum código, binário ou WASM do Sculta está neste
  repositório ou no aplicativo.

## Como regenerar

Em uma cópia desta pasta, com Node 22+ e Python com `numpy` e `opencv-python`:

1. `npm pack sculta-3d@0.4.7 --ignore-scripts`, conferir o hash e extrair em `../dl/package`.
2. `python models.py` gera os `.sculta`.
3. `node --permission --allow-fs-read=<pasta> --allow-fs-write=<pasta> render.mjs gear.sculta gear` gera `gear.obj`
   (idem para `bezel`, `needle` e `arrows`).
4. `python shade.py <modelo>.obj <saida>.png <px> <raio> <fixed|axial> <R,G,B>` com:

   | Saída | px | raio | luz | tinta |
   |---|---|---|---|---|
   | `bezel-dark.png` | 320 | 1.0 | fixed | 0.50,0.60,0.75 |
   | `bezel-light.png` | 320 | 1.0 | fixed | 0.80,0.85,0.92 |
   | `needle-dark.png` | 320 | 1.0 | axial | 0.90,0.95,1.0 |
   | `needle-light.png` | 320 | 1.0 | axial | 0.20,0.30,0.45 |
   | `gear.png` | 192 | 1.02 | axial | 0.80,0.92,1.0 |
   | `updates-arrows.png` | 192 | 1.20 | axial | 0.10,0.66,0.98 |

5. `python logo.py`, a partir desta pasta no repositório, gera as duas camadas do logo.
6. Barras do Benchmark: `python bar.py models`, `render.mjs` para `bar-rim` e `bar-glass` (como no passo 3) e
   `python bar.py pngs <saida>` gera os três PNGs.
