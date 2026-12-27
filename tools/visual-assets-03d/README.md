# 3D visual asset models (1.1.1)

Sources of the PNGs in `src/WinCoreManager/Assets/Visual/`. Nothing in this folder ships with the distribution: the application
embeds only the PNGs.

## Provenance

| Asset | Source |
|---|---|
| `bezel-dark.png`, `bezel-light.png` | `bezel.sculta` (gauge bezel), shaded by `shade.py` |
| `needle-dark.png`, `needle-light.png` | `needle.sculta` (gauge needle), shaded by `shade.py` |
| `gear.png` | `gear.sculta` (Splash gear), shaded by `shade.py` |
| `updates-arrows.png` | `arrows.sculta` (Updates arrows), shaded by `shade.py` |
| `logo-plate.png`, `logo-core.png` | derived from the project's `Assets/logo.png` by `logo.py`; the original is not modified |
| `bar-rim-dark.png`, `bar-rim-light.png`, `bar-glass.png` | `bar.py` (frame and glass for the Benchmark result bars, Step 03F), shaded by `shade.py` |

The models are original to this project. There is no third-party image and no AI-generated image.

## Tool

- Sculta (formerly Forma): https://github.com/wrong-nebula/sculta, license GPL-3.0-or-later.
- Pinned version: npm package `sculta-3d@0.4.7`.
- Integrity: `sha512-oeWFnEh7Hopje/6h5GTnkAQCjExSiFHFs/9YKz3mlsMg93T00QEtr/w9lucLIJvlmY+zWeDGt5iK+vtElJ0lOg==`
- SHA-256 of the `.tgz`: `744818BC9810506E7C927C5AD13334487F1E2126FEB632444087BD514CA38CE7`
- Use is restricted to development, to generate geometry. No Sculta code, binary or WASM is in this
  repository or in the application.

## How to regenerate

In a copy of this folder, with Node 22+ and Python with `numpy` and `opencv-python`:

1. `npm pack sculta-3d@0.4.7 --ignore-scripts`, check the hash and extract into `../dl/package`.
2. `python models.py` generates the `.sculta` files.
3. `node --permission --allow-fs-read=<folder> --allow-fs-write=<folder> render.mjs gear.sculta gear` generates `gear.obj`
   (same for `bezel`, `needle` and `arrows`).
4. `python shade.py <model>.obj <output>.png <px> <radius> <fixed|axial> <R,G,B>` with:

   | Output | px | radius | light | tint |
   |---|---|---|---|---|
   | `bezel-dark.png` | 320 | 1.0 | fixed | 0.50,0.60,0.75 |
   | `bezel-light.png` | 320 | 1.0 | fixed | 0.80,0.85,0.92 |
   | `needle-dark.png` | 320 | 1.0 | axial | 0.90,0.95,1.0 |
   | `needle-light.png` | 320 | 1.0 | axial | 0.20,0.30,0.45 |
   | `gear.png` | 192 | 1.02 | axial | 0.80,0.92,1.0 |
   | `updates-arrows.png` | 192 | 1.20 | axial | 0.10,0.66,0.98 |

5. `python logo.py`, run from this folder in the repository, generates the two logo layers.
6. Benchmark bars: `python bar.py models`, `render.mjs` for `bar-rim` and `bar-glass` (as in step 3), and
   `python bar.py pngs <output>` generates the three PNGs.

## Etapa 02 (1.1.5) modules

`models_115.py` generates the `.sculta` sources for the 1.1.5 module icons (eraser, trash bin, wrench,
router, app store). Run it in the copy of this folder, then render each piece with `render.mjs`, and shade
the `.obj` with `shade.py` using the tints below (dark uses the first color, light the second). The `.sculta`
and `.obj` intermediates are not versioned. Only the generator and this table are kept here.

| Output (`-dark`, `-light`) | half | light | dark tint | light tint |
|---|---|---|---|---|
| `cleanup-eraser-sleeve` | 1.0 | axial | 0.20,0.66,1.00 | 0.10,0.44,0.92 |
| `cleanup-eraser-body` | 1.0 | fixed | 0.82,0.92,1.00 | 0.55,0.72,0.95 |
| `cleanup-sparkles` | 1.0 | axial | 1.00,1.00,1.00 | 0.45,0.75,1.00 |
| `uninstaller-bin` | 1.0 | fixed | 0.62,0.82,1.00 | 0.30,0.55,0.95 |
| `uninstaller-lid` | 1.0 | fixed | 0.42,0.74,1.00 | 0.18,0.46,0.92 |
| `maintenance-wrench` | 1.1 | axial | 0.28,0.44,0.74 | 0.22,0.38,0.76 |
| `network-router` | 1.0 | fixed | 0.40,0.78,1.00 | 0.14,0.50,0.95 |
| `network-waves` | 1.0 | axial | 0.55,0.95,1.00 | 0.10,0.70,0.95 |
| `apps-window` | 1.0 | fixed | 0.36,0.62,1.00 | 0.22,0.52,0.94 |
| `apps-tiles` | 1.0 | fixed | 1.42,1.48,1.60 | 1.42,1.48,1.60 |
| `benchmark-gauge` | 1.0 | fixed | 0.42,0.78,1.00 | 0.18,0.48,0.92 |
| `benchmark-needle` | 1.0 | axial | 0.95,0.98,1.00 | 0.14,0.34,0.72 |

The Benchmark module icon uses `benchmark-gauge` and `benchmark-needle` over `TechGaugeFaceBrush`, leaving the Dashboard `TechGauge` renders untouched.

## Etapa 02 (1.1.6) storage disk and App Center tiles
`models_116.py` generates the disk sources (`disk-body`, `disk-platter`, `disk-led`); it carries its own copy of the
`models_115.py` helpers because that module writes its files on import. Render each piece with `render.mjs` and shade it
with `shade.py` as above, frame 1.0, 192 px. The platter is centred on the frame origin so WPF rotates it about its own centre.

| Output (`-dark`, `-light`) | light | dark tint | light tint |
|---|---|---|---|
| `disk-body` | fixed | 0.34,0.62,1.00 | 0.26,0.54,0.95 |
| `disk-platter` | axial | 0.92,0.97,1.00 | 0.90,0.96,1.00 |
| `disk-led` | axial | 0.50,0.95,1.00 | 0.10,0.80,0.98 |

`python compose_disk.py <folder with the -light PNGs> ../../src/WinCoreManager/Assets/Icons/disk_drive.png 128` composes the
rest pose of the three layers into the static PNG used by every non-animated consumer (`Art.storage`: the Cleanup card in
themes without 3D art, Disk Health, Hardware, Sensors). It also prints the layer bounds used by `ModuleActivityIcon.ArtBounds`.

App Center: the `store-tiles` geometry is unchanged. Only the tint changed: the tiles are now near white (tint above 1.0 is
clipped, which lifts the flat faces to white while the bevels keep their shading) over a more saturated blue `apps-window` in the
dark skin. The tiles now move as a continuous back-and-forth instead of a one-way drop that restarted each cycle.

## Step 04 (1.1.7) Sensors page

`models_117.py` writes one `.sculta` source per colour part and `manifest-117.json` (parts and dark/light tints).
Render every `.sculta` with `render.mjs` into an `obj` folder, then run
`python shade_iso.py manifest-117.json <obj> <png>`: a z-buffered three-quarter view (the meter segments are seen from
above). Copy the outputs to `src/WinCoreManager/Assets/Visual/` with the `sensor-` prefix. The `.sculta` and `.obj`
intermediates are not versioned.

| Output (`sensor-*-dark`, `-light`) | Used by |
|---|---|
| `cpu`, `gpu`, `ram`, `board`, `disk` | component cards |
| `thermo`, `fan`, `power` | temperature, rotation and power readings |
| `seg-lit`, `seg-off`, `seg-warn`, `seg-crit` | cells of the segmented meter |

Full White, Full Black and High Contrast keep the static flat icons and brush-drawn meters.

## Step 01 (1.1.8) Network and Internet empty states

`models_118.py` writes the `.sculta` parts and `manifest-118.json` of three illustrations (`net-scan`, `net-dns`, `net-diag`).
Evaluate every part with `sculta eval --strict --scene --out <part>.obj < <part>.sculta`, then run `shade_iso.py` as above (240 px)
and copy the PNGs to `src/WinCoreManager/Assets/Visual/`. Theme keys: `NetworkArt.scan`, `.dns` and `.diagnostics`
(empty in Full White, Full Black and High Contrast).

## Step 03 (1.1.8) Process Monitor and Benchmark hardware

`models_119.py` redraws `cpu`, `gpu`, `ram` and `disk` with fewer, bigger features (they are shown at 28-52 px) and adds
`network` (RJ45 plug) and `io` (two-way transfer). It writes the `.sculta` parts and `manifest-119.json`. Render every
part with `node render.mjs <part>.sculta <obj>/<part> 256`, then run `python shade_iso.py manifest-119.json <obj> <png>`
(a part with `"metal": true` gets the brushed sheen). Copy the outputs to `src/WinCoreManager/Assets/Visual/` with the
`sensor-` prefix; they replace the Step 04 files of the same name, so the Sensors cards use them too. `board` and the
reading icons still come from `models_117.py`: do not copy its `cpu`, `gpu`, `ram` and `disk` over these.

Theme keys: `HardwareArt.cpu`, `.memory`, `.gpu`, `.drive`, `.traffic` and `.io`, drawn by `HardwareGlyph`. Full White,
Full Black and High Contrast leave them empty, and the vector symbol is drawn instead.

## Step 04D (1.1.8) Gaming Boost

`models_120.py` draws the original Gaming Boost art: an asymmetric game controller without logo, letters or brand
colors, and the hero illustrations. Copy it and `models_119.py` to a work folder, run it, render each `.sculta`
piece with `render.mjs`, then:

- `python shade_iso.py manifest-120.json <obj folder> <png folder>` for the tilted page art
  (`gb-*` and `gbhero-*`, copied to `Assets/Visual/gaming-*`);
- `python compose_gaming.py <work folder> <obj folder> ../../src/WinCoreManager/Assets/Visual ../../src/WinCoreManager/Assets/Icons/gaming_boost.png`
  for the animated menu icon: top view shaded by `shade.py`, three layers (`gaming-pad`, `gaming-sticks`,
  `gaming-buttons`) in one frame, plus the static rest pose.

## Step 02 (1.1.9) welcome board

Original scenes on one floating stage, each split in `back`, `hero` and `front` layers that share a camera frame, so the
board can float them at different speeds. Also the Settings card badge and the list bullet. The intro scene has no hero:
the application logo, unchanged, floats over its pedestal. One art set serves every skin, on the dark `WelcomeStageBrush`;
high contrast hides it. From a copy of this folder in a scratch directory with empty `obj` and `png` folders:

1. `python models_121.py` writes the `.sculta` parts and `manifest-121.json`.
2. `sculta eval --strict --scene --out obj/<part>.obj <part>.sculta` for each part.
3. `python shade_welcome.py manifest-121.json obj png` renders the PNGs for `src/WinCoreManager/Assets/Visual`.

## 1.2.0 news window

`models_121.py` also writes the `news` scene (rocket, `back`, `hero` and `front` layers) and the `news-*` icons of the cards.
Run the same three steps, with `news` as the fourth argument of `shade_welcome.py` to render only them.

## Etapa 03C (1.2.0) FixMyPC

`models_121.py` also generates the FixMyPC scenes and `shade_welcome.py manifest-121.json . <output> fixmypc` shades them. Every skin uses
the same render.

| Output | Use |
|---|---|
| `fixmypc-back.png`, `fixmypc-front.png`, `fixmypc-hero.png` | Scene of the Overview tab (computer, parts and lens), in three layers with one camera frame |
| `fixmypc-icon-hero.png`, `fixmypc-icon-front.png` | Module icon in the header and in the sidebar |
| `Assets/Icons/fixmypc.png`, `news-fixmypc.png` | The two layers of the module icon in one image, for the skins without effects and the news window |
| `fixmypc-stability.png` | Stability card of the Hardware tab |
