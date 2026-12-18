# Sources for the App Center expansion

Read-only queries `winget show --id <ID> --exact --source <source> --disable-interactivity` on 2026-12-03. The confirmation
checks the manifest and the publisher reported by the source; it does not run or test installers. Availability may vary by
region, architecture, Windows version and Microsoft Store policies.

| Application | Source | Exact identifier | Publisher reported by the source |
|---|---|---|---|
| Google Chrome | winget | `Google.Chrome` | Google LLC |
| Mozilla Firefox | winget | `Mozilla.Firefox` | Mozilla |
| Brave Browser | winget | `Brave.Brave` | Brave Software Inc |
| Microsoft Edge | winget | `Microsoft.Edge` | Microsoft Corporation |
| Vivaldi | winget | `Vivaldi.Vivaldi` | Vivaldi Technologies AS. |
| Opera | winget | `Opera.Opera` | Opera Software |
| Opera GX | winget | `Opera.OperaGX` | Opera Software |
| LibreWolf | winget | `LibreWolf.LibreWolf` | LibreWolf |
| Zen Browser | winget | `Zen-Team.Zen-Browser` | Zen OSS Team |
| Tor Browser | winget | `TorProject.TorBrowser` | Tor Project |
| Discord | winget | `Discord.Discord` | Discord Inc. |
| Telegram Desktop | winget | `Telegram.TelegramDesktop` | Telegram FZ-LLC |
| WhatsApp | msstore | `9NKSQGP7F2NH` | WhatsApp Inc. |
| Signal | winget | `OpenWhisperSystems.Signal` | Signal Messenger, LLC |
| Slack | winget | `SlackTechnologies.Slack` | Slack Technologies Inc. |
| Microsoft Teams | winget | `Microsoft.Teams` | Microsoft Corporation |
| Zoom | winget | `Zoom.Zoom` | Zoom |
| Mozilla Thunderbird | winget | `Mozilla.Thunderbird` | Mozilla |
| Viber | winget | `Rakuten.Viber` | Rakuten |
| TeamSpeak | winget | `TeamSpeakSystems.TeamSpeakClient` | TeamSpeak Systems GmbH |
| OBS Studio | winget | `OBSProject.OBSStudio` | OBS Project |
| MediaHuman YouTube to MP3 Converter | winget | `MediaHuman.YouTubeToMP3Converter` | MediaHuman |
| Inkscape | winget | `Inkscape.Inkscape` | Inkscape |
| Steam | winget | `Valve.Steam` | Valve Corporation |
| Battle.net | winget | `Blizzard.BattleNet` | Blizzard Entertainment |
| Epic Games Launcher | winget | `EpicGames.EpicGamesLauncher` | Epic Games, Inc. |
| GOG GALAXY | winget | `GOG.Galaxy` | GOG.com |
| Ubisoft Connect | winget | `Ubisoft.Connect` | Ubisoft |
| EA app | winget | `ElectronicArts.EADesktop` | Electronic Arts |
| Xbox | msstore | `9MV0B5HZVK9Z` | Microsoft Corporation |
| uv | winget | `astral-sh.uv` | Astral Software Inc. |
| GitHub CLI | winget | `GitHub.cli` | GitHub, Inc. |
| Notepad++ | winget | `Notepad++.Notepad++` | Notepad++ Team |
| VSCodium | winget | `VSCodium.VSCodium` | VSCodium |
| Postman | winget | `Postman.Postman` | Postman |
| Oracle VM VirtualBox | winget | `Oracle.VirtualBox` | Oracle and/or its affiliates |
| 7-Zip | winget | `7zip.7zip` | Igor Pavlov |
| PeaZip | winget | `Giorgiotani.Peazip` | Giorgio Tani |
| Malwarebytes AdwCleaner | winget | `Malwarebytes.AdwCleaner` | Malwarebytes |
| Microsoft XNA Framework Redistributable 4.0 Refresh | winget | `Microsoft.XNARedist` | Microsoft Corporation |
| Microsoft Edge WebView2 Runtime | winget | `Microsoft.EdgeWebView2Runtime` | Microsoft Corporation |
| Microsoft ASP.NET Core Runtime 10 | winget | `Microsoft.DotNet.AspNetCore.10` | Microsoft Corporation |

## App Center icons

### Resolution mechanism

The resolution chain, in priority order:

1. **Real icon of the identified installation** — exact, unique name in the installed programs inventory (Registry, executables,
   Appx manifests; read-only).
2. **Embedded resource** — `Art.app.<id>` in `Themes/Icons.xaml` (supplied logos are in `Assets/AppLogos`) and the embedded
   VSCodium `.ico`, loaded from the executable itself.
3. **Validated local cache** — `%Data%\AppIconCache`, one entry per application, valid for 7 days, pixels normalized to up to
   64 × 64 with transparency and proportions preserved.
4. **Permitted remote source** — only in the **Update** command, started by the user: downloads missing icons with up to 4
   parallel requests within a 2-minute budget, only from each publisher's official domains, without following redirects,
   validating the PNG/ICO header and size (up to 192 KiB in transfer and 1,024 × 1,024 px at the source). Each request has a
   12-second deadline. A 15-minute negative cache applies to remote failures.
5. **Vector fallback** — category symbol or initials; never a made-up generic icon.

Opening and browsing the Central does not download icons. An offline read without cache leaves the item eligible for download
on the first manual update. After the update, the persisted cache serves offline browsing, including after restarting WinCore.
The format is chosen by the bytes' signature (the URL may use another extension). Invalid images fall back.

### Inventory of the 72 applications

| Application | Identifier | Icon source | Usage condition | Offline | Fallback |
| --- | --- | --- | --- | --- | --- |
| Microsoft Visual C++ Redistributable | `vc-redist` | — | No confirmed product logo | No | Corporate brand removed from the remote source |
| Visual C++ Redistributable All-in-One | `vc-aio` | — | No confirmed product logo | No | Publisher favicon removed from the remote source |
| DirectX End-User Runtime Web Installer | `directx` | Embedded — AppLogos/directx.png | Rights holder's mark, used for identification | Yes | — |
| .NET Framework 3.5 | `framework35` | Embedded — AppLogos/framework35.png | Microsoft's .NET mark | Yes | — |
| .NET Desktop Runtime 8 | `desktop8` | Remote — dotnet.microsoft.com | Microsoft's .NET mark | After Update | — |
| .NET Desktop Runtime 10 | `desktop10` | Remote — dotnet.microsoft.com | Microsoft's .NET mark | After Update | — |
| .NET Desktop Runtime 11 | `desktop11` | Remote — dotnet.microsoft.com | Microsoft's .NET mark | After Update | — |
| NVIDIA drivers | `nvidia` | Remote — nvidia.com | NVIDIA mark | After Update | — |
| AMD drivers | `amd` | Embedded — AppLogos/amd.png | Rights holder's mark, used for identification | Yes | — |
| K-Lite Codec Pack Mega | `klite` | — | No confirmed package logo | No | The previous icon belongs to the player included in the package |
| Java | `java` | Embedded — AppLogos/java.png | Rights holder's mark, used for identification | Yes | — |
| WinRAR | `winrar` | Remote — win-rar.com | win.rar GmbH mark | After Update | — |
| Stirling PDF | `stirling` | Embedded — stirling_pdf.png | Official project | Yes | — |
| ArtCraft | `artcraft` | Remote — official project repository | Project mark | After Update | — |
| WinDirStat | `windirstat` | Remote — windirstat.net | WinDirStat mark | After Update | — |
| Recordly | `recordly` | Remote — official project repository | Project mark | After Update | — |
| NextGenUp | `nextgenup` | Remote — official project repository | Project mark | After Update | — |
| TraceDraw | `tracedraw` | Embedded — AppLogos/tracedraw.png | Rights holder's mark, used for identification | Yes | — |
| Arroxy | `arroxy` | Remote — official project repository | Project mark | After Update | — |
| Mister Download Manager | `misterdownload` | Embedded — AppLogos/misterdownload.png | Rights holder's mark, used for identification | Yes | — |
| Python | `python` | Remote — python.org | Python mark (PSF) | After Update | — |
| Node.js | `nodejs` | Remote — nodejs.org | Node.js mark (OpenJS) | After Update | — |
| Git | `git` | Remote — git-scm.com | Git mark | After Update | — |
| Kiro | `kiro` | Remote — kiro.dev | Kiro mark (AWS) | After Update | — |
| Orca | `orca` | Remote — orca.dev | Orca mark | After Update | — |
| OpenCode | `opencode` | Remote — opencode.ai | OpenCode mark | After Update | — |
| Freebuff | `freebuff` | Embedded — AppLogos/freebuff.png | Rights holder's mark, used for identification | Yes | — |
| Command Code | `commandcode` | Remote — commandcode.ai | Command Code mark | After Update | — |
| Qoder | `qoder` | Remote — official CDN (img.alicdn.com) | Qoder mark (Alibaba) | After Update | — |
| Visual Studio Code | `vscode` | Embedded — AppLogos/vscode.png | Rights holder's mark, used for identification. Restriction or policy: guidelines at code.visualstudio.com/brand; authorization not confirmed | Yes | — |
| Google Chrome | `chrome` | Remote — google.com/chrome | Chrome mark (Google) | After Update | — |
| Mozilla Firefox | `firefox` | Embedded — AppLogos/firefox.png | Rights holder's mark, used for identification. Restriction or policy: applicable Mozilla trademark policy | Yes | — |
| Brave Browser | `brave` | Embedded — AppLogos/brave.png | Rights holder's mark, used for identification | Yes | — |
| Microsoft Edge | `edge` | Remote — official CDN (edgecdn…azurefd.net) | Edge mark (Microsoft) | After Update | — |
| Vivaldi | `vivaldi` | Embedded — AppLogos/vivaldi.png | Rights holder's mark, used for identification | Yes | — |
| Opera | `opera` | Embedded — AppLogos/opera.png | Rights holder's mark, used for identification | Yes | — |
| Opera GX | `opera-gx` | Remote — official CDN (operacdn.com) | Opera GX mark | After Update | — |
| LibreWolf | `librewolf` | Embedded — AppLogos/librewolf.png | Rights holder's mark, used for identification | Yes | — |
| Zen Browser | `zen` | Embedded — AppLogos/zen.png | Rights holder's mark, used for identification. Restriction or policy: the official icon file was recorded as CC BY-NC-SA; it is not confirmed whether the supplied image is that file | Yes | — |
| Tor Browser | `tor-browser` | Embedded — AppLogos/tor-browser.png | Rights holder's mark, used for identification. Restriction or policy: trademark policy at torproject.org/about/trademark; authorization not confirmed | Yes | — |
| Discord | `discord` | Remote — discord.com | Discord mark | After Update | — |
| Telegram Desktop | `telegram` | Embedded — AppLogos/telegram.png | Rights holder's mark, used for identification. Restriction or policy: the earlier review allowed loading only by the editor itself, without redistribution | Yes | — |
| WhatsApp | `whatsapp` | Embedded — AppLogos/whatsapp.png | Rights holder's mark, used for identification | Yes | — |
| Signal | `signal` | Embedded — AppLogos/signal.png | Rights holder's mark, used for identification. Restriction or policy: signal.org/legal requires written permission to use the logotype | Yes | — |
| Slack | `slack` | Embedded — AppLogos/slack.png | Rights holder's mark, used for identification | Yes | — |
| Microsoft Teams | `teams` | Embedded — AppLogos/teams.png | Rights holder's mark, used for identification | Yes | — |
| Zoom | `zoom` | Embedded — AppLogos/zoom.png | Rights holder's mark, used for identification | Yes | — |
| Mozilla Thunderbird | `thunderbird` | Embedded — AppLogos/thunderbird.png | Rights holder's mark, used for identification | Yes | — |
| Viber | `viber` | Embedded — AppLogos/viber.png | Rights holder's mark, used for identification | Yes | — |
| TeamSpeak | `teamspeak` | Embedded — AppLogos/teamspeak.png | Rights holder's mark, used for identification | Yes | — |
| OBS Studio | `obs` | Remote — obsproject.com | OBS Project mark; loading only from an authorized source (the editor itself), without redistribution | After Update | — |
| MediaHuman YouTube to MP3 Converter | `mediahuman` | Embedded — AppLogos/mediahuman.png | Rights holder's mark, used for identification | Yes | — |
| Inkscape | `inkscape` | Embedded — AppLogos/inkscape.png | Rights holder's mark, used for identification. Restriction or policy: the earlier review allowed loading only by the editor itself, without redistribution | Yes | — |
| Steam | `steam` | Remote — store.steampowered.com | Steam mark (Valve) | After Update | — |
| Battle.net | `battlenet` | Remote — official CDN of the product page (d2zsxgsqjmrnrw.cloudfront.net) | Blizzard/Battle.net mark | After Update | — |
| Epic Games Launcher | `epic` | Embedded — AppLogos/epic.png | Rights holder's mark, used for identification. Restriction or policy: Epic Games Store guidelines do not confirm the Launcher logo for this use | Yes | — |
| GOG GALAXY | `gog` | Embedded — AppLogos/gog.png | Rights holder's mark, used for identification | Yes | — |
| Ubisoft Connect | `ubisoft` | Embedded — AppLogos/ubisoft.png | Rights holder's mark, used for identification | Yes | — |
| EA app | `ea` | Embedded — AppLogos/ea.png | Rights holder's mark, used for identification | Yes | — |
| Xbox | `xbox` | Embedded — AppLogos/xbox.png | Rights holder's mark, used for identification | Yes | — |
| uv | `uv` | Embedded — AppLogos/uv.png | Rights holder's mark, used for identification | Yes | — |
| GitHub CLI | `github-cli` | Embedded — AppLogos/github-cli.png | Rights holder's mark, used for identification. Restriction or policy: brand guidelines at brand.github.com/foundations/logo; authorization not confirmed | Yes | — |
| Notepad++ | `notepad-plus-plus` | Embedded — AppLogos/notepad-plus-plus.png | Rights holder's mark, used for identification | Yes | — |
| VSCodium | `vscodium` | Embedded — VSCodium.ico | [`paulo22s` artwork (CC BY-SA 4.0)](APP-CENTER-LOCAL-ICONS.md#vscodium); [VSCodium software MIT text](../src/WinCoreManager/ThirdParty/VSCodium.LICENSE.txt), shipped as `Licencas/VSCodium.LICENSE.txt` | Yes | — |
| Postman | `postman` | Embedded — AppLogos/postman.png | Rights holder's mark, used for identification | Yes | — |
| Oracle VM VirtualBox | `virtualbox` | Embedded — AppLogos/virtualbox.png | Rights holder's mark, used for identification | Yes | — |
| 7-Zip | `7zip` | Embedded — AppLogos/7zip.png | Rights holder's mark, used for identification | Yes | — |
| PeaZip | `peazip` | Embedded — AppLogos/peazip.png | Rights holder's mark, used for identification. Restriction or policy: the earlier review allowed loading only by the editor itself, without redistribution | Yes | — |
| Malwarebytes AdwCleaner | `adwcleaner` | Embedded — AppLogos/adwcleaner.png | Rights holder's mark, used for identification | Yes | — |
| Microsoft XNA Framework Redistributable 4.0 Refresh | `xna` | Embedded — AppLogos/xna.png | Rights holder's mark, used for identification | Yes | — |
| Microsoft Edge WebView2 Runtime | `webview2` | Remote — official CDN of the product page (edgecdn…azurefd.net) | The official product page uses the Edge mark (the runtime is Edge's WebView2) | After Update | — |
| Microsoft ASP.NET Core Runtime 10 | `aspnet10` | Embedded — AppLogos/aspnet10.png | Rights holder's mark, used for identification | Yes | — |

### Art coverage in the interface (Step 8B)

- **69 of 72** applications have some defined art source.
- **43 of 72** have embedded art, available without network: the 40 logos in `Assets/AppLogos`, `framework35`, `stirling` and
  `vscodium`.
- **26 of 72** depend exclusively on a remote official source.
- **3 of 72** have no art source and use the vector fallback: `vc-redist`, `vc-aio` and `klite`. The images received for them
  belonged to another product and were not embedded.

The 26 remote ones remain on the vector fallback in a clean installation without internet and without cache: there is no
offline art for all 72. They are: `desktop8`, `desktop10`, `desktop11`, `nvidia`, `winrar`, `artcraft`, `windirstat`, `recordly`,
`nextgenup`, `arroxy`, `python`, `nodejs`, `git`, `kiro`, `orca`, `opencode`, `commandcode`, `qoder`, `chrome`, `edge`, `opera-gx`,
`discord`, `obs`, `steam`, `battlenet` and `webview2`. The icon of an identified installation still takes priority over any
embedded art.

Provenance, transformations and recorded restrictions of the 40 logos: [APP-CENTER-LOCAL-ICONS.md](APP-CENTER-LOCAL-ICONS.md).
The restriction column above summarizes the same items; the canonical record is APP-CENTER-LOCAL-ICONS.md. Icon resolution for
installed applications on the Startup and Uninstaller tabs is in [APPLICATION-ICONS.md](APPLICATION-ICONS.md).

<a id="cobertura-medida-pela-sonda-de-serviço"></a>

### Coverage measured by the service probe

`AppCenterIconCoverageProbeTests` measures only `ReadOfflineAsync` (remote sources and VSCodium), not the `Art.app` layer of the
interface: its figure remains **61 of 72**, while the interface has an art source for **69 of 72**. Of the 61, 60 are remote
sources and 1 is the embedded VSCodium; 32 of the 40 local logos overlap remote sources, which remain registered but unused
while a local logo exists. Persistence of the remote cache was verified with an isolated directory in a second process without
an HTTP client.

### History of the decision on the eleven without a remote source

Up to Step 8, `adwcleaner`, `directx`, `epic`, `github-cli`, `klite`, `signal`, `tor-browser`, `vc-aio`, `vc-redist`, `vscode` and
`xna` had no art: editor favicons, the corporate brand and a component's icon were removed because they did not identify the
product, and no logo-use authorization was confirmed. In Step 8B the project owner supplied images for the eleven; eight were
embedded. The images for `vc-redist` (VS Code symbol), `vc-aio` (Visual Studio symbol) and `klite` (Media Player Classic icon)
await replacement.

No license was verified; the recorded restrictions await the owner's decision before publication.

Evaluation recorded before Step 8B (sources consulted):

1. **`vc-redist`, `directx` and `xna`** use the fallback for clean installation. The pages of the current runtimes offer the
   corporate brand, and no licensed source was found for each runtime's specific logo, including the legacy XNA.
   [Microsoft guidelines](https://www.microsoft.com/en-us/legal/intellectualproperty/trademarks)
2. **`epic`** has official materials for promoting games in the store. The review did not confirm a version of the Launcher logo
   permitted for use in this catalog. [Epic Games Store guidelines](https://dev.epicgames.com/docs/epic-games-store/get-started/brand-guidelines-overview)
3. **`tor-browser`** has an official icon package. The trademark policy requires checking the permission applicable to use in a
   third-party catalog. No authorization for this use was confirmed. [Official icons](https://styleguide.torproject.org/brand-assets/),
   [trademark policy](https://www.torproject.org/about/trademark/)
4. **`signal`** has official assets. The guidelines do not clearly cover adopting the brand in the WinCore catalog.
   [Signal guidelines](https://signal.org/brand/)
5. **`github-cli`** uses the GitHub brand on the official page. The review did not confirm a product-specific logo to use in both
   themes. [GitHub CLI](https://cli.github.com/), [GitHub guidelines](https://brand.github.com/foundations/logo)

## Catalog review

On 2026-12-03, 72 distinct IDs and names were found, with pt-BR/en-US descriptions for all items. The exact query of the source
answered for the 64 identities registered in WinGet or the Microsoft Store. The other eight entries are six manual pages
(`vc-aio`, `nvidia`, `amd`, `nextgenup`, `orca`, `freebuff`), the optional Windows feature `framework35`, and the specific official
installation of Stirling PDF. The availability of a manifest does not guarantee detection or installation on every machine.

The categories are: System and Runtimes 11, Drivers 2, Media 9, Productivity 3, Development 9, IDEs and AI 7, Browsers 10,
Communication 10, Creation and Design 1, Games and Launchers 7, Utilities 2 and Security 1.

The ASP.NET Core 10 runtime uses the architecture chosen by WinGet for the device; the package identity does not pin x64. XNA 4.0
is legacy. The presence of Edge and WebView2 is verified through the Registry when available. VirtualBox may require elevation and
a restart.
