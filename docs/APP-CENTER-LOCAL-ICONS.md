# Local logos for the App Center

RC.22 added 47 PNG files from `src/WinCoreManager/Assets/AppLogos/` to identify applications in the App Center. Stable cycle
Step 02 raised the set to 48 files with `marktext.png`. Step 07C of the 1.1.0 cycle added nine files, for a total of 57; in
Step 08B, eight of them were removed for lack of documented redistribution permission and now use the category's generic icon.
Step 08A of the 1.1.3 cycle added nine more files supplied by the project owner, bringing the set to 58 PNG files,
including `windirstat.png`, kept under CC BY 3.0. The 1.1.7 cycle added two, bringing the set to 60. The 1.1.8 cycle
removed `marktext.png` and added six logos (`markdown-core.png`, `argus.png`, `arke.png`, `prism.png`, `rustyrar.png` and
`affine.png`), for a total of 65. The 1.1.9 cycle added `paperbat.png`, `madify.png` and `rscode.png`, for a total of 68. The
1.1.10 cycle added `folio.png`, for a total of 69. The 1.2.0 cycle added `shadetube.png`, `zapfast.png`, `rustdesk.png`,
`skills-manager.png` and `antigravity.png`, and then completed full 106/106 bundled logo coverage in `src/WinCoreManager/Assets/AppLogos/` (adding `markdown-rust.png` beside `markdown-core.png`, replacing the generic `stirling_pdf.png` binding with Stirling PDF's official `stirling.png`, and bundling the remaining 30 official product logos so no catalog card falls back to a generic category icon). `image-viewer.png` then brought the coverage to 107/107.

The table and notes below record Step 8B. The set includes seven IDs beyond the 40 recorded in that step: `framework35`,
`klite`, `opera-gx`, `rufus`, `soulseek`, `vc-aio` and `ventoy`. The provenance and licensing of the historical images added or
replaced after Step 8B remain as recorded previously.

WinCore Manager is free software. The App Center uses third-party logos only to visually identify the applications it offers
through their respective download sources. **Names, trademarks, icons and logos belong to their respective owners.** WinCore
Manager does not claim ownership of them and does not declare any affiliation, sponsorship or endorsement by the manufacturers.
The WinCore Manager license grants no rights to these trademarks.

## Known provenance

The 40 images of the historical inventory were provided by the project owner (record of 2026-12-04). The source page of each one
and a license text were not provided. No license or authorization was verified for them.

## Recorded restrictions, for the owner's decision before publication

The following restrictions were reviewed against publisher sources where available. The historical supplied PNGs still need to be traced to their exact originals.

| ID | Recorded restriction |
| --- | --- |
| `signal` | [Signal’s terms](https://signal.org/legal/) require written permission for logo use. The [brand guidelines](https://signal.org/brand/) define specific permitted uses. Permission for the embedded image is undocumented. |
| `zen` | The [official branding archive](https://github.com/zen-browser/branding-archive) declares CC BY-NC-SA 4.0 for its logos and icons. The supplied image has not been matched to that archive. |
| `telegram`, `inkscape`, `peazip` | The earlier review recorded restrictions on redistribution. [Telegram’s press page](https://telegram.org/press/) identifies permitted illustrative uses. [Inkscape’s trademark policy](https://inkscape.org/about/trademark-policy/) and [PeaZip’s official themes documentation](https://peazip.github.io/peazip-themes.html) do not independently establish permission for the supplied files as embedded here. |
| `tor-browser` | The [Tor trademark policy](https://www.torproject.org/about/trademark/) distinguishes references to the product from use of graphic marks. The basis for use of the embedded graphic remains unverified. |

## VSCodium

The embedded VSCodium icon is the unmodified `paulo22s` design by [psergiojr](https://github.com/psergiojr/vscodium-logo-ideas), under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The file is byte-identical to the [upstream ICO](https://github.com/VSCodium/icons/blob/b96d266673cd1d7a09d4ddd869c669fcb7a1e8ba/icons/win32/nobg/blue1/paulo22s.ico) and [VSCodium's Windows icon](https://github.com/VSCodium/vscodium/blob/822731d026fbdad499a488542b56c96c08e9e68d/src/stable/resources/win32/code.ico).

The ICO SHA-256 is `1ef526a458ddf66003b0d53b26660d10b81778cea647200abbcfebab48e86a28`. The [pinned upstream catalog](https://github.com/VSCodium/icons/blob/b96d266673cd1d7a09d4ddd869c669fcb7a1e8ba/README.md) identifies the variant's author and terms. The [software MIT text](../src/WinCoreManager/ThirdParty/VSCodium.LICENSE.txt) is shipped separately at `Licencas/VSCodium.LICENSE.txt`.

## Step 07C (1.1.0) — logos supplied by the owner and the Step 08B decision

On 2026-12-16 the owner supplied nine files from the `logo` folder on the desktop. Each was converted to PNG (or only reduced,
never enlarged), preserving aspect ratio and transparency. The project does not depend on OneDrive or the original directory.
In the Step 08B review, the official sources of the rights holders were consulted, and the eight files without a documented
redistribution basis were removed from `Assets/AppLogos/` and `Themes/Icons.xaml`; those cards now show the category's generic
icon, and no applications were removed from the catalog. `windirstat` was kept, with CC BY 3.0 attribution. The SHA-256 hashes
below are of the source files.

| ID | Source file | Status in 1.1.0 | Basis consulted |
| --- | --- | --- | --- |
| `desktop8` | `net8.png` | Removed; generic icon | Owner's artwork with no proven source/license; `.NET` is a trademark of the .NET authors and their brand guidelines apply. |
| `desktop10` | `net10.png` | Removed; generic icon | Same. |
| `desktop11` | `net11.png` | Removed; generic icon | Same. |
| `nvidia` | `nvidia.png` | Removed; generic icon | NVIDIA: logo use only in an expressly written authorization; use implies partnership/endorsement. |
| `python` | `Python.webp` | Removed; generic icon | The PSF allows an unaltered logo for non-commercial use but requires a PSF source and the TM symbol; the file's provenance is not proven. |
| `qoder` | `qoder.png` | Removed; generic icon | No license or official brand-use guideline found; Alibaba trademark. |
| `windirstat` | `windirstat.png` | Kept; CC BY 3.0 | The official WinDirStat repository declares the logo and derivatives under CC BY 3.0; attribution recorded in `THIRD-PARTY-NOTICES.md`. |
| `openbot` | `openbot.webp` | Removed; generic icon | The PolyForm Noncommercial license covers the code; it grants no rights to the trademark or logo. |
| `docker` | `docker.webp` | Removed; generic icon | Docker requires prior, express authorization for logo use; there is no exception for non-commercial use. |

Official sources consulted: [NVIDIA Logo and Brand Guidelines](https://www.nvidia.com/en-us/about-nvidia/legal-info/logo-brand-usage/),
[Docker Trademark Guidelines](https://www.docker.com/legal/trademark-guidelines/),
[PSF Trademark Usage Policy](https://www.python.org/psf/trademarks/),
[The Python Logo](https://www.python.org/community/logos/),
[.NET Brand Guidelines](https://github.com/dotnet/brand),
[WinDirStat](https://github.com/windirstat/windirstat) and the [OpenBot website](https://openbot.run/).

The IDs `desktop8`, `desktop10` and `desktop11` are the existing .NET Desktop runtimes; `aspnet10` keeps its previous artwork.
With the removal of the eight logos, the corresponding entries have no remote source and use the category's generic fallback.

New applications: `openbot` (WinGet `SynthetifyLabs.OpenBot`, publisher Synthetify Labs, website openbot.run, PolyForm
Noncommercial 1.0.0 license, Productivity category) and `docker` (WinGet `Docker.DockerDesktop`, publisher Docker Inc., Development
category, compatibility note). Docker Desktop requires WSL 2 or Hyper-V with virtualization enabled in the BIOS; WinCore does not
enable these features.

## Step 08A (1.1.3) — logos supplied by the owner

On 2026-12-18 the owner supplied nine files from the `logos` folder on the desktop for the new App Center entries. Each was
converted to a 256×256 RGBA PNG with no metadata, outer transparency cropped (alpha ≤ 8), proportional fit to 224×224 with
Lanczos resampling and centering. The opaque `youtubedl.png` background (`#F0F0F0`, solid) was made transparent, following
the `uv` precedent. No mark was recolored, distorted or redrawn. The project does not depend on OneDrive or the original
directory.

| ID | Source file | SHA-256 of the original | SHA-256 of the embedded PNG |
| --- | --- | --- | --- |
| `youtube-dl` | `youtubedl.png` | `3ad7e6463b99230ba36fbc6c23bd4ce22b47ae6256164c83d380ebbba705827d` | `fbd55cce5d2788ac80c092c6a85fbe5abd478dc18334d631a52e880218ea3d21` |
| `kodi` | `kodi.png` | `e6aabcd2dfca86c910669bd137a6dcef588e0cf82bba86d88786a5f48b87b59d` | `c7495e008806ce86452d3cd46ef7673dec34a9e65d9f469d0e2574112c8d55c5` |
| `libreoffice` | `libre.png` | `5a11b01a201e9600deaa2fe903fd8f400d8d9867b4e4af5b40e3312b257feced` | `61c4b1cb827fab0065c98d1981bf60dc1a8dceca7ecae7f99357af8fb6490171` |
| `mumuplayer` | `mumuplayer.png` | `1ce3145bdf6e7e497310dd391fd20d9b3f66e702bd8e9af81c44c928183e80d7` | `1576f9127fa46dc4afee915deae43df16c077cdb70fd9f9cd4790be0ceea62a9` |
| `cpuz` | `cpuz.png` | `9ac99de4c1fd39495dd466f921c1f8d4447cca763be9d14c7640034b37853da0` | `398e16e264465318f67ddf8a50ec733d43bb643689a2924b42fb3d3558983854` |
| `appflowy` | `appflow.webp` | `9db1ba262a386a2c5f5eed27253038dc867c1b6626cbe2e4daefb1caf70329bb` | `70c4cc0a6f53cffe542af23dfbcd3587dd26852401aa9b42ed3a17497f2c474e` |
| `concat` | `concat.webp` | `f3763c9cac8e9db766794c0fdb2c0b5c4279a179583b88f8545873bf84963ea2` | `9148b27962cf33bfa30e13ef04dd46c29b81640ef48c76d67f93a94d79d464f4` |
| `penpot` | `penpot.png` | `0735e46aaf4cab3dac287b92af84e607e3fe1428ba10b3383e7200874e4871a1` | `0727a233754b36a76723a42c98a772a16a95a591bf0c90be85374c527da61442` |
| `excalidraw` | `excalidra.png` | `d5532ac40c372528ffb15343d83e07f7a0b9b78156d6ad203c4f7d605c252c74` | `8c6f79de0772d1017ceebfb657caac40ceea641450907b6e88e6136c3382bb17` |

The new entries are `youtube-dl` (WinGet `youtube-dl.youtube-dl`), `kodi` (WinGet `XBMCFoundation.Kodi`), `libreoffice`
(WinGet `TheDocumentFoundation.LibreOffice`), `cpuz` (WinGet `CPUID.CPU-Z`, category Hardware and diagnostics), `appflowy`
(WinGet `AppFlowy.AppFlowy`), and the browser or publisher-page entries `mumuplayer`, `concat`, `penpot` and `excalidraw`.
No WinGet package is used for `mumuplayer`, `concat`, `penpot` and `excalidraw`; `penpot` and `excalidraw` are presented as
web apps that open in the browser.

## 1.1.7 cycle — RustyFiles and Frame Rust

On 2026-12-22 the owner supplied two files from the `logos` folder on the desktop. Both follow the Step 08A normalization: 256×256
RGBA PNG with no metadata, outer transparency cropped (alpha ≤ 8), proportional fit to 224×224 with Lanczos resampling and
centering, without recoloring, distorting or redrawing the mark.

| ID | Source file | SHA-256 of the original | SHA-256 of the embedded PNG |
| --- | --- | --- | --- |
| `rustyfiles` | `rustfiles.png` | `8b72705efb547ac1240cbffd833e2d6400621c365f9cd3791e4133e918cead33` | `3b05f4ebbdd743b68cdab907445a490b934c699f819514314cd1128ca8ac6547` |
| `framerust` | `framerust.png` | `2f7a943689cbe32a4790c2163dce8ce5749350cf7573e3a8370b1c880798ec04` | `20466f204bf2234e9b26b1371e29db7eb4bc7498b7f724deca38b558480f322b` |

`rustyfiles` (MIT, category Utilities) and `framerust` (published as `frame-rust`, GPL-3.0-only, category Utilities) have no
WinGet package, so their cards open the official GitHub repository. The licenses cover the applications; the marks belong to
their holders.

## 1.1.10 cycle — Folio Browser

Added on 2026-12-26 from the project's official GitHub repository, with the 1.1.8 normalization below. The source is the original
PNG file, without redrawing or recoloring.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `folio` | `folio-browser/desktop` — `source/browser/branding/folio/default256.png` (256×256), commit `ffa691d2a13ba113bca661733a8ed7602be7201f` | MPL-2.0 | The README states that "Folio" and the F mark identify the project and asks forks to use another name and logo; MPL-2.0 does not grant trademark rights. | `63ab0e3de7c7226641bc36a2a7d21f64018020ddab7b15805b71bee1c5e76242` | `46523a72121f5f932c0ce3f21cc86bc08a928d1c29625e2a69f2077abff5fc45` |

On 2026-12-26 the WinGet community source had no package for this browser (`WeiyiShi.Folio` is an unrelated terminal), every
release was a pre-release and the project states that its Windows installer is not signed. The card opens the official GitHub
repository. The mark is used only to identify the official product in the App Center.

## 1.1.9 cycle — Paperbat, Madify and RSCode

Added on 2026-12-25 from each project's official GitHub repository, with the 1.1.8 normalization below. The sources are the
original PNG files, without redrawing or recoloring.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `paperbat` | `TargetZero1/paperbat` — `docs/logo.png` (512×512), commit `cc2f41564867045e2e711c4aaef2e8df752d64a6` | MIT | The file is in the MIT repository; no separate trademark license was found. | `55a755462e1cd01394af0f392fb9756c62c54f8832bc54d630b25444e07d7863` | `3b30700677293a196c9d499c1a8ae1a41b2f7e7da07cc44871b6216d7dfb5249` |
| `madify` | `madriztra/Madify` — `images/icon.png` (512×512), commit `891c5f2fd601cbc963af2b4c27c18444fac19e19`; the same file is `assets/icon.png` in `madriztra/Madify-Source` | MIT in `Madify-Source`; the download repository states no license | No separate trademark license was found. | `a0f4f586a7cb12b61b7bffb90f34be11d69a8d80259a9c37e193d4622a54ab2e` | `ad43bda2b11ba23b88edef7d964630ff7506a6e979a5b6ed8ada3a3587c060ba` |
| `rscode` | `rokartur/rscode` — `port/AppIcon.png` (512×512), commit `c1f17b1d733f0adb3672c70758fd8a95d5660277` | Apache-2.0; code derived from Visual Studio Code keeps its MIT license | Apache-2.0 does not grant trademark rights; no separate trademark license was found. | `4c55d37ed5b1b040137b7df3e9ff85ea7613f0bae1d3c194f35bb8698bde7833` | `f718f7c1b5f2b879fbad623d9a69857597b05da42078422ac4473c7d0ab18afc` |

None of the three had a package in the WinGet community source on 2026-12-25, so each opens its official GitHub repository. The
marks are used only to identify the official products in the App Center.

## 1.1.8 cycle — Markdown Core, Argus, Arke and Prism Download Manager (MarkText removed)

On 2026-12-23 `marktext` and `marktext.png` were removed from the App Center catalog. Four logos were retrieved directly from
each project's official GitHub repository and normalized to 256×256 RGBA PNG without metadata, outer transparency cropped
(alpha ≤ 8), proportional fit to 224×224 with premultiplied-alpha Lanczos resampling and centering. Vector SVGs were rendered
at 1024×1024 with a transparent background before normalization.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `markdown-core` | `rsehenth/markdown-core` — `packages/desktop/build/icons/markdown-core.svg` | MIT | No separate trademark license file in the repository; mark belongs to the project owner. | `dd693dc7cae3608717679e8b792d128018494e1a79441503de908986a5bb779c` | `3c9264b94948b4b506bc28b3dc5ff4a133253ed4558976b52bc3cff890f7fbcf` |
| `argus` | `Ray-lea/Argus` — `resources/logo.svg` | AGPL-3.0-or-later | No separate trademark license file in the repository; mark belongs to Argus contributors. | `b1da5581a328933040b2b160bd121af77c1e3a0db9d211cfba8a4e7349c4b7b4` | `3a155f64232cc229e556858474d91316b4608ab2a98a6235d5981d5ff7f529c3` |
| `arke` | `Koimsurai/Arke` — `crates/app/assets/brand/arke.svg` | AGPL-3.0-only | No separate trademark license file in the repository; `NOTICE` covers code only. Mark belongs to Koimsurai. | `e722badbb8de280a87db41b7468824897374fefbdaa4d50ae24d7d951060f184` | `f6582f24913e1d56b196857b93fe37cd0a282d157796dbf6e4b9a9bef4e43d6c` |
| `prism` | `FortoGraphy/prism-download-manager` — `app/src-tauri/icons/icon.png` (512×512) | MIT | No separate trademark license file in the repository; README notes names are trademarks of their owners. | `9c0097642126d3cfc36ffdb5b40b54b47e28f10abd680fbeebdde0c909409430` | `7fdcfae2f5b90efc00ea65f3fa4a45f949a0f26e6630e56d17d51d379ea1ba27` |

`argus` uses the official WinGet package `Ray-lea.Argus`. `markdown-core`, `arke` and `prism` have no official WinGet package
and open their respective official GitHub repositories. The software licenses above do not grant separate trademark rights;
the embedded marks are used strictly to identify their official products in the App Center.

### RustyRAR and AFFiNE

Added on 2026-12-24 with the same normalization. Both sources are the original PNG files, without redrawing or recoloring.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `rustyrar` | `Sujalx77/Rustyrar` — `.github/assets/logo.png` (256×256), tag `v0.3.9`, commit `ccfdc929b4384c3daea6d41ca14e65a8b9b80fb3` | MIT | No separate trademark license; `docs/brand-guidelines.md` sets no terms for third parties. The artwork includes a gear with the letter R that resembles the Rust project's logo, whose trademark belongs to its own holder. Its folder with a feather also resembles the Arke logo. | `53d868cd3701efcc3d1dd4c927724972e2572e7787c42b7fa22b2688e6bb4903` | `a70281256c961c4ccdbc0bc9c78517a6469e3e1e4b20100ad6ed70fcd61dde6b` |
| `affine` | `toeverything/AFFiNE` — `packages/frontend/apps/electron/resources/icons/icon_stable_512x512.png` (512×512), tag `v0.27.4`, commit `b4c8548c09da21b2898443559a5b846f0ccf5dd8` | MIT for the client; `packages/backend` and `packages/common/native` use the AFFiNE Enterprise Edition license | The file is in the MIT part of the repository; no separate trademark license was found. The mark belongs to TOEVERYTHING PTE. LTD. | `7483a801a358760e79c1d9026dcb762f3c6503e3ba60a22d69576050ec810f9d` | `3244080cd6871ea0b362802b744cd053abcd526c27414bffc6fbdc7d7fa6edd5` |

`affine` uses the WinGet package `ToEverything.AFFiNE`, whose x64 installer is the one in the official release. `rustyrar` has no
WinGet package and opens its official GitHub repository.

## 1.2.0 cycle — ShadeTube, ZapFast, RustDesk and Skills Manager

Retrieved on 2026-12-26 directly from each project's official GitHub repository and normalized as in the 1.1.8 cycle, without
redrawing, recoloring or enlargement.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `shadetube` | `shadesofdeath/ShadeTube` — `assets/app.ico` (256×256), commit `7d83ced7cf28d5dcbce0e837e70bedd710733ba7` | BSD-4-Clause, reproduced in `THIRD-PARTY-NOTICES.md` | No separate trademark license was found; the mark belongs to shadesofdeath. | `788d555c981c49391a50473591361eb0365745b389d34874696aaa77882327a5` | `5dc97cb336707e12d042cb3286165bb361632da4e6a8b3efad99b844aaef6219` |
| `zapfast` | `crmne/zapfast` — `packaging/macos/icon-1024.png` (1024×1024), commit `3e8b8629f231a0fcf161ad3fec517b315b9c02c4` | MIT | No separate trademark license was found; the project is not affiliated with WhatsApp or Meta. | `ca37ecd842122b8eb67da88027b32c4a43023b51a4d3871e92b9d516f1c96762` | `dbdf96d505962c92e40b6668f2732ad3cad1f7d8a5d814a38d32d19b2a6a55c1` |
| `rustdesk` | `rustdesk/rustdesk` — `res/icon.png` (1024×1024), commit `ed3a5708764a053edf9906800aafa23fe88a3288` | AGPL-3.0 | No separate trademark license was found; the mark belongs to Purslane. | `9dc3ea42b25890c70a1b31d37e89c39a02a4f2bbc1a7d80cbbf6859a40bb4973` | `4313991f0eaac08226696b443574ce57284c757c5003f8be866f33d47bd88ca2` |
| `skills-manager` | `xingkongliang/skills-manager` — `src-tauri/icons/128x128@2x.png` (256×256), commit `28c9f62effb865aeb22849f6d199db50769eb0c8` | MIT | No separate trademark license was found; the mark belongs to xingkongliang. | `2d0f0eda8fe747f6bac1ac08326b700f1cf356c9dda3c1029452a0600c1d8bec` | `5ae878924ab8b44b112b8c59311d96793978c63b89d6536132cb43c58e7067fd` |

`skills-manager` uses the WinGet package `xingkongliang.SkillsManager`. The other three have no WinGet package and open their
official GitHub repositories.

Google Antigravity was added on 2026-12-27 with the same normalization.

| ID | Official source | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- |
| `antigravity` | `https://antigravity.google/assets/brand/press/antigravity-symbol-full-color.png` (1024×1024), offered for download on the [press page](https://antigravity.google/press/) | Official full-color press asset. The [Antigravity terms](https://antigravity.google/terms/) govern the service. The [Google product icon guidelines](https://partnermarketinghub.withgoogle.com/brands/google/branding-guidelines/how-to-show-googles-brand/#product-icons) direct third parties to request permission. The reviewed materials do not establish permission to bundle this icon in the WinCore Manager catalog. | `cecb98e88d6e320db8fc12bcf59ee297ad18e64b28c483e4a66d4a069c2325ea` | `ee8ba2ff2da35ac8866f2649fa2bd242ad2638fd33518d17bcf18be2701ac15c` |

Provenance rechecked on 2026-12-27. The official PNG still matches the recorded source hash. The catalog image is the normalized 256×256 PNG and retains the original design and colors. The local homologation candidate retains the asset. For public distribution, the project owner can request written permission covering the catalog and its packages, or use the existing generic category icon while retaining the product name and WinGet entry.

`antigravity` uses the WinGet package `Google.Antigravity`. `Google.AntigravityIDE` and `Google.AntigravityCLI` are separate
products and are not listed.

## 1.2.0 cycle — Complete 106/106 local logo coverage and Markdown Rust

On 2026-12-28 `markdown-rust` (preview) was added beside `markdown-core`: (`https://github.com/rsehenth/MarkdownRust`, MIT, official `assets/brand/logo.png` at commit `4011f8d7d75dc24dd7fe00092f014f04ef1d1a03`), `stirling` switched from the generic `stirling_pdf.png` icon to Stirling PDF's official logo, and the remaining 30 catalog entries without a bundled `Art.app.<id>` logo were bundled into `src/WinCoreManager/Assets/AppLogos/` (normalized to 256×256 RGBA PNG, outer transparency cropped, centered at 224×224; `qoder` placed at 192×192 on the `#F3F7FC` light neutral plate for Dark-theme contrast).

All 107 entries in `EssentialAppCatalog.Apps` ship with a local logo in `Assets/AppLogos/<id>.png`. Names, trademarks, icons and logos remain the property of their respective owners; identifying a product does not by itself grant permission to redistribute its logo.

**Pending owner decision.** 42 files have no source file, version and SHA-256 recorded in this document, so neither their origin nor their redistribution terms are established here: `arroxy`, `artcraft`, `battlenet`, `chrome`, `commandcode`, `desktop10`, `desktop11`, `desktop8`, `discord`, `docker`, `edge`, `framework35`, `git`, `kiro`, `klite`, `lightshot`, `markdown-rust`, `nextgenup`, `nodejs`, `nvidia`, `obs`, `openbot`, `opencode`, `opera`, `opera-gx`, `orca`, `python`, `qoder`, `recordly`, `rufus`, `soulseek`, `steam`, `stirling`, `uv`, `vc-aio`, `ventoy`, `vscodium`, `webview2`, `windirstat`, `windows10-mct`, `windows11-mct`, `winrar`. Some of them replace cards that Stage 08B had returned to generic icons for lack of a license (for example `desktop8` and `qoder`). `antigravity` has a recorded source, but the reviewed terms do not establish permission to bundle it.

- Restored owner-supplied logos from Step 07C: `desktop8`, `desktop10`, `desktop11`, `nvidia`, `openbot`, `python`, `qoder`.
- Bundled directly from official publisher/repository sources: `artcraft`, `arroxy`, `battlenet`, `chrome`, `commandcode`, `discord`, `docker` (official Docker Moby whale from `docker.com`), `edge`, `git`, `kiro`, `lightshot`, `markdown-rust`, `nextgenup`, `nodejs`, `obs`, `opencode`, `orca`, `recordly`, `steam`, `stirling`, `vscodium` (256×256 frame of existing `Assets/AppCenter/vscodium.ico`), `webview2`, `windows10-mct`, `windows11-mct`, `winrar`.

## 1.2.0 cycle — Image Viewer

Retrieved on 2026-12-29 from the project's official GitHub repository and normalized as in the 1.1.8 cycle, without redrawing,
recoloring or enlargement.

| ID | Official repository source | Code license | Brand / logo terms | SHA-256 of the source file | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `image-viewer` | `dragonofmercy/image-viewer` — `.github/icon.png` (256×256), tag `v2.8.0`, commit `8c64e34c15715a5acca91f4baf930da0aa4d1390` | BSD-3-Clause, reproduced in `THIRD-PARTY-NOTICES.md` | No separate trademark license was found; the mark belongs to DragonOfMercy. | `bc628967027493c576153edd890bc5bf7ddbcacd0b252ab4fa4bebe36f6d4a41` | `2a5dca50fa8be59407cfcf6492694de183c7469837c0ec7167e3deadb3fcef30` |

On 2026-12-29 the WinGet community source had no package for this app, and the 2.8.0 installer had no Authenticode signature, as
the project's README states. The card opens the official GitHub repository.

## MarkText — removed in 1.1.8 (previously added in Stable 1.0.0 Step 02)

On 2026-12-12 the owner supplied `mark-text.png` (1025×1025, RGBA). The original file was kept outside the repository; the embedded
resource is a reduction to 256×256 with Lanczos resampling in premultiplied alpha, without metadata, without recoloring,
distorting or redrawing the mark. The MarkText application is MIT-licensed; the mark belongs to its rights holders, like the others.

| ID | Application | Trademark owner | Original file | SHA-256 of the original | SHA-256 of the embedded PNG |
| --- | --- | --- | --- | --- | --- |
| `marktext` | MarkText | MarkText Contributors | `mark-text.png` | `53e9fb3cfe5efb2ca0e77ad7dcbf56835373ae797d36a87479f207ed8a8d90d4` | `cdd29e9d1d700df580abe9032a649139fe638de31c76a1e8e153de39e6a8071b` |

## Images discarded in Step 8B

The visual review of Step 8B discarded the three files received below. The RC.22 inventory contains current resources for `vc-aio`
and `klite`. The table records the files evaluated in that step.

| ID | File received | What the image shows |
| --- | --- | --- |
| `vc-redist` | `vc-redist.png` | Visual Studio Code symbol |
| `vc-aio` | `vc-aio.png` | Visual Studio symbol |
| `klite` | `klite.jpg` | Media Player Classic icon, a component of the package |

## Caveats for the owner's visual review

- `7zip` (embedded): the source file has an irregular transparent cut-out within the white of the document. The drawing was not
  changed; the light plate hides it.
- `xna` (embedded): wide, thin logotype, hard to read between 26 and 40 px.

## Transformations

All: PNG RGBA 256×256, sRGB, 96 DPI, no metadata, outer transparency cropped (alpha ≤ 8), proportional fit to 224×224 (192×192 on
a plate) with Lanczos resampling and centering. No mark was recolored, distorted or redrawn.

- **Light neutral plate** (`#F3F7FC`, 224×224, radius 56): `7zip`, `github-cli` and `inkscape`, which lost their outline or
  disappeared in the Dark theme.
- **`uv`**: the file received is opaque, with a dark background (`#181825`) and a pink mark, not a white background. The background
  connected to the four corners was removed (tolerance 12), and the anti-aliased edges became partial transparency in the mark's
  color. Legible in both themes, without a plate.
- **Enlargement**: only `virtualbox` (200×171, 1.12×).
- The 40 files of the historical inventory totaled **1,020,217 bytes**; none exceeds 200 KB.

## Files

| ID | Application | Trademark owner (presumed from the product) | Original file | SHA-256 of the normalized PNG |
| --- | --- | --- | --- | --- |
| `7zip` | 7-Zip | Igor Pavlov | `7zip.jpg` | `6567288e8d32607bb5d34d5b5205741bd12846c1abc229d881a68493b27af3e2` |
| `adwcleaner` | Malwarebytes AdwCleaner | Malwarebytes | `adwcleaner.png` | `06dcfcd76145a903a92ac7b24c2443830b4382b46d83f8d5c98c725ce0725287` |
| `amd` | AMD drivers | Advanced Micro Devices | `amd.png` | `db0658e1eabd4daf84b577e144c22202703c9ad5af231984a2c7cb5a15eec0de` |
| `aspnet10` | Microsoft ASP.NET Core Runtime 10 | Microsoft | `aspnet.png` | `f92d5cd1130e31ea4f8caa87792482c3f897e5a56b8563cea2e8e3fb7fee06ad` |
| `brave` | Brave Browser | Brave Software | `brave.png` | `726196a52347ed4c01040244b4723c5099659f44e9667a632058145506312197` |
| `directx` | DirectX End-User Runtime Web Installer | Microsoft | `directx.png` | `beb2c8db5f9096b8aec9cc63c5b2e5db2e9c13e4c2765e5754ec2d23d8206a0a` |
| `ea` | EA app | Electronic Arts | `ea-app.png` | `778f72a89c130328a8a3a6eff9863bb21d2bdaccf4f20dfd5e802b10b58cceb5` |
| `epic` | Epic Games Launcher | Epic Games | `epic.png` | `4cf1f7e0e2d6e8b5e86ef6857fc9994db02409bf08552ab094df69618a6cc3ef` |
| `firefox` | Mozilla Firefox | Mozilla | `firefox.png` | `b3f21175e1a0f47da058abecd5e756610f8c88f10aaefea06d2bb4763bd99ff1` |
| `freebuff` | Freebuff | not identified | `freebuff.png` | `f3001fcabf5d3ed26903e46028b96697d9130567ba60f9e14a446531ede54351` |
| `github-cli` | GitHub CLI | GitHub | `github-cli.png` | `d9a687451b996c9cde38a8f9f9002ec626a2293f413f401435a620ae0babf777` |
| `gog` | GOG GALAXY | GOG (CD PROJEKT) | `gog.png` | `ee45111d68f0d475e5efab107375a86d61bede3aa0aac65c8aecb08741d701fa` |
| `inkscape` | Inkscape | Inkscape Project | `Inkscape.png` | `d24ea6971f17eb01341a1839e1ea8d45171d5edb40d63e9f9627109886dbcfd5` |
| `java` | Java | Oracle | `java.png` | `44db022a81338462c7019c5c008f9da702445ca9c0b9e040eb24380755213cad` |
| `librewolf` | LibreWolf | LibreWolf | `librewolf.png` | `955d84c6bf811a96bba426ed3230b3cc5500e5b1521a5f739268c0e32fd04f3a` |
| `mediahuman` | MediaHuman YouTube to MP3 Converter | MediaHuman | `mediahumanyoutube.png` | `9dee7b2c45480ac8f8d7650d55adb7001907d1927b9b0733dae4d2f13be656a0` |
| `misterdownload` | Mister Download Manager | Ahmed Nefzaoui | `misterdownloadmanager.png` | `e26f3932aeafbe9c581985f9008a8259fa16518a3ab9534e69fd53954fe10e67` |
| `notepad-plus-plus` | Notepad++ | Notepad++ | `notepadplus.png` | `8972f6079f168557ff48319e866c9d760f68a1ffde63b41566397ddc22302df4` |
| `opera` | Opera | Opera | `opera.png` | `00991594527b7517f699d87372a18accdc363fa14dff9671da929ec3b4f4e8f3` |
| `peazip` | PeaZip | Giorgio Tani | `peazip.png` | `b5d2ee57ec51536596711e285c7022f54d79dea4f6d2a308c2e9f88d8fa4327b` |
| `postman` | Postman | Postman | `postman.png` | `38e32bece76f4dadb029ccab389df9a3d775c4c76368b1d0c2e5f2fe149c3c3c` |
| `signal` | Signal | Signal | `signal.png` | `fd67e41d96dfa1d6e4745fb09e4d5972fc0a5c94402136d19147ea2a4fd639d2` |
| `slack` | Slack | Slack (Salesforce) | `slack.png` | `9a49207da939814e628bc5d6793214a9772febf6b63ce9f9fdca4658ca16ade8` |
| `teams` | Microsoft Teams | Microsoft | `microsoft-teams.png` | `ce16c61848a602dc8bd59e563d9a8556bf520e042edf966c8c4e1d5c73c1dfe2` |
| `teamspeak` | TeamSpeak | TeamSpeak Systems | `teamspeak.png` | `e3d0027ea1e2f78fef406906a58cac1cb104c09a841b123d09c68f554bda396c` |
| `telegram` | Telegram Desktop | Telegram | `telegram.png` | `cb35944184dee2d2b42424e0a3a85b5c9c6bfa4c4a023993c1765c35c1aa9706` |
| `thunderbird` | Mozilla Thunderbird | Mozilla | `Thunderbird.png` | `4501069a7c1b8630d6d8bbd74d235788dd8a49fb1d874f533dbceff7f1ed37ea` |
| `tor-browser` | Tor Browser | The Tor Project | `tor-browser.png` | `af151692ed6b3975e8d10e03276787981033df730bf2e667a92c573c06b082c2` |
| `tracedraw` | TraceDraw | TraceDraw | `tracedraw.png` | `d0bede3c76b17ad39f82427989e6ab1ff981248c891f6db09030f9253c742158` |
| `ubisoft` | Ubisoft Connect | Ubisoft | `ubisoft.png` | `e2a74ab550b51e2632fdce556696563e5c649cd1e6b7b39480764aad06e128a7` |
| `uv` | uv | Astral | `uv.png` | `583809c870dfc99546961ff4bb12df53097b35ae4dbf6bb2ce06b2868b8bd3e8` |
| `viber` | Viber | Rakuten Viber | `viber.png` | `6663940ac063f9cb3cdd056c331ba6326677ac099a08943fcb41287a5cc16c01` |
| `virtualbox` | Oracle VM VirtualBox | Oracle | `virtualbox.png` | `841969aac16e858432d5bc7fe87f84487c3f86de004c27875d8841e4728984f5` |
| `vivaldi` | Vivaldi | Vivaldi Technologies | `vivaldi.png` | `0a052a6c145fabf884d05a0ee64eb23984f5bf85d22bf4c56ad221a0790392cf` |
| `vscode` | Visual Studio Code | Microsoft | `vscode.png` | `faad3cfaee9b62f952386764027429b30a94414d2b64b31c667fc1af4f370f39` |
| `whatsapp` | WhatsApp | WhatsApp (Meta) | `WhatsApp.png` | `001d39dacc7b38496ac5d25e6994d48d9e1fe573bf7ccd676a4535c3b52e39b2` |
| `xbox` | Xbox | Microsoft | `xbox.png` | `e8be521e71f7033cac18e5720a0095627d1bff70695ff4bf5ef9e49efe27cf98` |
| `xna` | Microsoft XNA Framework Redistributable 4.0 Refresh | Microsoft | `xna.png` | `0aca4a5f63b821675b51244ae72a6947ace5636f5108fdc77b7a9401aaa60399` |
| `zen` | Zen Browser | Zen Browser | `zenbrowser.png` | `ea6765bf7e4fe856fe52806c51858d9767174833fcaf0a3b86d47ace44a27392` |
| `zoom` | Zoom | Zoom Communications | `zoom.png` | `6e7bcd81875dc630b4667ea563d04ffb16ae9f1e8fec1fcf6c65a0abe48b7edb` |
