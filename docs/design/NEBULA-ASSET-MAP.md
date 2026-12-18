# Nebula — asset map

> Historical record. The goat identity was replaced: `banner-bode-e-montanhas.png` has left the project, and the current brand is in
> `src/WinCoreManager/Assets/` (`logo.png`, `app.ico`, `Nebula/banner.png`).

Source: the `WinCore-Nebula-Assets` package, supplied by the owner. The cut-outs are pixels from the approved mockups
(`04-guia/origem-recortes.json`); the illustrations and icons are reconstructions from the package. Total embedded art:
**353,226 bytes**.

## Embedded (WPF `Resource`, `src/WinCoreManager/Assets/Nebula/`)

| Original asset | Where it is used | WPF resource (`pack://…/Assets/Nebula/`) | Size | Notes |
| --- | --- | --- | --- | --- |
| `arte/prontos-para-compor/montanhas-painel.png` | Sidebar footer | `montanhas-painel.png` | 278×169, 57,110 B | `ArtOpacity`; only with height ≥ 940 DIP |
| `arte/prontos-para-compor/banner-bode-e-montanhas.png` | Panel header and the About identity panel (goat mascot) | `banner-bode-e-montanhas.png` | 760×103, 109,334 B | Opacity mask softens the edges |
| `arte/prontos-para-compor/ondas-windows-azuis.png` | "Windows and Activation" card | `ondas-windows-azuis.png` | 230×169, 58,740 B | Decorative |
| `arte/prontos-para-compor/reciclagem-3d.png` | Cleanup selection estimate | `reciclagem-3d.png` | 310×245, 99,510 B | Radial mask; always over `HeroBrush` |
| `ilustracoes/empty-history.png` | Empty history | `empty-history.png` | 264×188, 5,560 B | |
| `ilustracoes/hdd.png` | Disk Health | `hdd.png` | 264×188, 7,398 B | Only when the disk reports an HDD type |
| `ilustracoes/ssd.png` | Disk Health | `ssd.png` | 264×188, 6,856 B | SSD and SATA SSD types |
| `ilustracoes/nvme.png` | Disk Health | `nvme.png` | 264×188, 8,718 B | NVMe type |

No image is stretched (all `Stretch=Uniform`). No mockup or screenshot goes into the package.

## Vectors

`Themes/Icons.xaml` contains 27 geometries adapted from `03-wpf/WinCore.Icons.xaml` (`Chart` and `Sensor` redrawn). 26 are in use;
`Icon.Warning` is included and not yet used. The tokens of `04-guia/design-tokens.json` and `WinCore.Nebula.Dark.xaml` were converted to
the keys the application already used. `WinCore.Components.xaml` served only as a reference.

## Not used

| Asset | Reason |
| --- | --- |
| `icones/png` and `icones/svg` (7 colors) | Replaced by geometries that inherit the theme color |
| `logo-w-original`, `logo-w-glow`, `logo-concept` | The owner supplied a proprietary logo (`logo.png`, goat), converted to `Assets/app.ico` |
| `mascote-bode` | The banner already carries the mascot; the cut-out is not isolated |
| `montanhas-atualizacoes`, `montanhas-limpeza` | A single variant in the sidebar, for consistency |
| `tile-*`, `status-saude` | Drawn in XAML; the health badge depends on the actual state |
| `arte/header-wave`, `hero-diagonal`, `sidebar-base` | XAML gradients fulfill the role |
| `arte/recortes-originais/*` | The "ready to compose" version was sufficient |
| `05-previews`, `01-referencias` | Reference material |

Icons of installed programs and browser logos were not invented: the cleanup list uses generic icons per group.
