# Fontes da ampliação da Central de Apps

Consultas de leitura `winget show --id <ID> --exact --source <fonte> --disable-interactivity` em 2026-12-03. A confirmação verifica o manifesto e a editora apresentada pela fonte; não executa nem testa instaladores. A disponibilidade pode variar por região, arquitetura, versão do Windows e políticas da Microsoft Store.

| Aplicativo | Fonte | Identificador exato | Editora informada pela fonte |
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

## Ícones da Central de Apps

### Mecanismo de resolução

A cadeia de resolução, na ordem de prioridade:

1. **Ícone real da instalação identificada** — nome exato e único no inventário de programas
   instalados (Registro, executáveis, manifestos Appx; somente leitura).
2. **Recurso oficial incorporado e autorizado** — `Art.app.<id>` em `Themes/Icons.xaml` e o
   `.ico` embutido do VSCodium, carregados do próprio executável.
3. **Cache local validado** — `%Dados%\AppIconCache`, uma entrada por aplicativo, validade de
   7 dias, pixels normalizados para até 64 × 64 com transparência e proporção preservadas.
4. **Fonte remota permitida** — apenas no comando **Atualizar**, iniciado pelo usuário: baixa os
   ícones que faltam em até 4 requisições paralelas com orçamento de 2 minutos, somente de
   domínios oficiais de cada editor, sem seguir redirecionamentos, validando cabeçalho PNG/ICO
   e tamanho (≤ 192 KiB). Cache negativo de 15 minutos para fontes que falharem.
5. **Fallback vetorial** — símbolo da categoria ou iniciais; nunca um ícone genérico fabricado.

Abrir e navegar na Central continuam sem baixar nada: os downloads de ícones acontecem apenas
no Atualizar e depois vivem no cache. O formato é escolhido pela assinatura validada dos bytes,
não pela extensão da URL (o WhatsApp publica WebP no favicon — a fonte oficial usada é outra).

### Inventário dos 72 aplicativos

| Aplicativo | Identificador | Origem do ícone | Condição de uso | Offline | Fallback |
|---|---|---|---|---|---|
| Microsoft Visual C++ Redistributable | `vc-redist` | Remota — learn.microsoft.com (marca do editor) | Marca corporativa da Microsoft; não há logo de produto publicado | Após o Atualizar | Marca do editor não conta como logo real |
| Visual C++ Redistributable All-in-One | `vc-aio` | Remota — techpowerup.com | Marca do editor (TechPowerUp), ferramenta própria | Após o Atualizar | — |
| DirectX End-User Runtime Web Installer | `directx` | Remota — microsoft.com (marca do editor) | Marca corporativa da Microsoft; sem logo de produto publicado | Após o Atualizar | Marca do editor não conta como logo real |
| .NET Framework 3.5 | `framework35` | Incorporada — dotnet_framework_35.png | Marca .NET da Microsoft | Sim | — |
| .NET Desktop Runtime 8 | `desktop8` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| .NET Desktop Runtime 10 | `desktop10` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| .NET Desktop Runtime 11 | `desktop11` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| Drivers NVIDIA | `nvidia` | Remota — nvidia.com | Marca NVIDIA | Após o Atualizar | — |
| Drivers AMD | `amd` | Incorporada — amd_drivers.png | Marca AMD | Sim | — |
| K-Lite Codec Pack Mega | `klite` | Remota — codecguide.com | Marca KLCP | Após o Atualizar | — |
| Java | `java` | Remota — java.com (16 px) | Marca Java/Oracle | Após o Atualizar | — |
| WinRAR | `winrar` | Remota — win-rar.com | Marca win.rar GmbH | Após o Atualizar | — |
| Stirling PDF | `stirling` | Incorporada — stirling_pdf.png | Projeto oficial | Sim | — |
| ArtCraft | `artcraft` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| WinDirStat | `windirstat` | Remota — windirstat.net | Marca WinDirStat | Após o Atualizar | — |
| Recordly | `recordly` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| NextGenUp | `nextgenup` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| TraceDraw | `tracedraw` | Incorporada — tracedraw.png | Marca do projeto | Sim | — |
| Arroxy | `arroxy` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| Mister Download Manager | `misterdownload` | Incorporada — mister_download_manager.png | Marca do projeto | Sim | — |
| Python | `python` | Remota — python.org | Marca Python (PSF) | Após o Atualizar | — |
| Node.js | `nodejs` | Remota — nodejs.org | Marca Node.js (OpenJS) | Após o Atualizar | — |
| Git | `git` | Remota — git-scm.com | Marca Git | Após o Atualizar | — |
| Kiro | `kiro` | Remota — kiro.dev | Marca Kiro (AWS) | Após o Atualizar | — |
| Orca | `orca` | Remota — orca.dev | Marca Orca | Após o Atualizar | — |
| OpenCode | `opencode` | Remota — opencode.ai | Marca OpenCode | Após o Atualizar | — |
| Freebuff | `freebuff` | Incorporada — freebuff.png | Marca Freebuff | Sim | — |
| Command Code | `commandcode` | Remota — commandcode.ai | Marca Command Code | Após o Atualizar | — |
| Qoder | `qoder` | Remota — CDN oficial (img.alicdn.com) | Marca Qoder (Alibaba) | Após o Atualizar | — |
| Visual Studio Code | `vscode` | Remota — repositório oficial microsoft/vscode | Licença MIT do projeto cobre o repositório; marca Microsoft | Após o Atualizar | — |
| Google Chrome | `chrome` | Remota — google.com/chrome | Marca Chrome (Google) | Após o Atualizar | — |
| Mozilla Firefox | `firefox` | Remota — mozilla.org | Marca Firefox (Mozilla); política de marca aplicável à identificação | Após o Atualizar | — |
| Brave Browser | `brave` | Remota — brave.com | Marca Brave | Após o Atualizar | — |
| Microsoft Edge | `edge` | Remota — CDN oficial (edgecdn…azurefd.net) | Marca Edge (Microsoft) | Após o Atualizar | — |
| Vivaldi | `vivaldi` | Remota — vivaldi.com | Marca Vivaldi | Após o Atualizar | — |
| Opera | `opera` | Remota — CDN oficial (operacdn.com) | Marca Opera | Após o Atualizar | — |
| Opera GX | `opera-gx` | Remota — CDN oficial (operacdn.com) | Marca Opera GX | Após o Atualizar | — |
| LibreWolf | `librewolf` | Remota — librewolf.net | Marca LibreWolf | Após o Atualizar | — |
| Zen Browser | `zen` | Remota — zen-browser.app | Marca Zen (CC BY-NC-SA do arquivo; uso por identificação, sem redistribuição) | Após o Atualizar | — |
| Tor Browser | `tor-browser` | — | O site oficial só serve o ícone via redirecionamento 302 (incompatível com o cliente) | Ícone da instalação | Vetorial quando não instalado |
| Discord | `discord` | Remota — discord.com | Marca Discord | Após o Atualizar | — |
| Telegram Desktop | `telegram` | Remota — telegram.org | Marca Telegram; carregamento por fonte autorizada (o próprio editor), sem redistribuição | Após o Atualizar | — |
| WhatsApp | `whatsapp` | Remota — metadados da Microsoft Store (store-images.s-microsoft.com, produto 9NKSQGP7F2NH) | Logo oficial do produto nos metadados da Store | Após o Atualizar | — |
| Signal | `signal` | — | Logotipo exige permissão escrita do titular (signal.org/legal); favicon oficial é branco translúcido, ilegível no tema Claro | Ícone da instalação | Vetorial quando não instalado |
| Slack | `slack` | Remota — CDN oficial (slack-edge.com) | Marca Slack (Salesforce) | Após o Atualizar | — |
| Microsoft Teams | `teams` | Remota — CDN oficial (teams.public.onecdn.static.microsoft) | Marca Teams (Microsoft) | Após o Atualizar | — |
| Zoom | `zoom` | Remota — zoom.us | Marca Zoom | Após o Atualizar | — |
| Mozilla Thunderbird | `thunderbird` | Remota — thunderbird.net | Marca Thunderbird (Mozilla) | Após o Atualizar | — |
| Viber | `viber` | Remota — viber.com | Marca Viber (Rakuten) | Após o Atualizar | — |
| TeamSpeak | `teamspeak` | Remota — teamspeak.com | Marca TeamSpeak | Após o Atualizar | — |
| OBS Studio | `obs` | Remota — obsproject.com | Marca OBS Project; carregamento por fonte autorizada (o próprio editor), sem redistribuição | Após o Atualizar | — |
| MediaHuman YouTube to MP3 Converter | `mediahuman` | Remota — mediahuman.com | Marca MediaHuman | Após o Atualizar | — |
| Inkscape | `inkscape` | Remota — media.inkscape.org | Marca Inkscape; carregamento por fonte autorizada (o próprio editor), sem redistribuição | Após o Atualizar | — |
| Steam | `steam` | Remota — store.steampowered.com | Marca Steam (Valve) | Após o Atualizar | — |
| Battle.net | `battlenet` | Remota — CDN oficial da página do produto (d2zsxgsqjmrnrw.cloudfront.net) | Marca Blizzard/Battle.net | Após o Atualizar | — |
| Epic Games Launcher | `epic` | — | O site oficial serve 204/403 ao cliente e o asset oficial tem 1200 px (acima do limite de 1024) | Ícone da instalação | Vetorial quando não instalado |
| GOG GALAXY | `gog` | Remota — gog.com | Marca GOG (CD Projekt) | Após o Atualizar | — |
| Ubisoft Connect | `ubisoft` | Remota — ubisoft.com | Marca Ubisoft | Após o Atualizar | — |
| EA app | `ea` | Remota — ea.com | Marca EA (Electronic Arts) | Após o Atualizar | — |
| Xbox | `xbox` | Remota — xbox.com | Marca Xbox (Microsoft) | Após o Atualizar | — |
| uv | `uv` | Remota — docs.astral.sh/uv | Marca uv (Astral) | Após o Atualizar | — |
| GitHub CLI | `github-cli` | — | As marcas oficiais do GitHub têm uma única cor: invisíveis em um dos temas (Claro ou Escuro) | Ícone da instalação | Vetorial quando não instalado |
| Notepad++ | `notepad-plus-plus` | Remota — notepad-plus-plus.org | Marca Notepad++ | Após o Atualizar | — |
| VSCodium | `vscodium` | Incorporada — VSCodium.ico | MIT documentado em `Licencas/VSCodium.LICENSE.txt` | Sim | — |
| Postman | `postman` | Remota — postman.com | Marca Postman | Após o Atualizar | — |
| Oracle VM VirtualBox | `virtualbox` | Remota — virtualbox.org | Marca VirtualBox (Oracle) | Após o Atualizar | — |
| 7-Zip | `7zip` | Remota — 7-zip.org (16 px) | Marca 7-Zip (Igor Pavlov); único recurso no domínio oficial | Após o Atualizar | — |
| PeaZip | `peazip` | Remota — peazip.github.io (16 px) | Marca PeaZip (Giorgio Tani); carregamento por fonte autorizada (o próprio editor), sem redistribuição | Após o Atualizar | — |
| Malwarebytes AdwCleaner | `adwcleaner` | Remota — malwarebytes.com | Marca Malwarebytes | Após o Atualizar | — |
| Microsoft XNA Framework Redistributable 4.0 Refresh | `xna` | — | Marca desativada; página oficial sem ícone ou og:image | Ícone da instalação | Vetorial quando não instalado |
| Microsoft Edge WebView2 Runtime | `webview2` | Remota — CDN oficial da página do produto (edgecdn…azurefd.net) | A página oficial do produto usa a marca Edge (o runtime é o WebView2 do Edge) | Após o Atualizar | — |
| Microsoft ASP.NET Core Runtime 10 | `aspnet10` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft (plataforma do produto) | Após o Atualizar | — |

### Cobertura medida

`WINCORE_PROBE_FUNCTIONAL_READS=1 dotnet test tests\WinCoreManager.Tests --filter FullyQualifiedName~AppCenterIconCoverageProbe`
mede a cobertura real contra a rede e o inventário local e grava TSVs em `%TEMP%`:

- **Instalação limpa com rede (após um Atualizar): 65 de 72 (90,28%)** com logo real de produto.
- **Ambiente com aplicativos instalados: 65 de 72 (90,28%)** — os ícones das instalações
  identificadas (96 px nesta máquina) substituem os remotos para os apps presentes, e os
  remotos cobrem o restante.
- **Instalação limpa offline e sem cache: 1 de 72** (apenas o VSCodium incorporado) — o resto
  permanece no fallback vetorial, sem nenhuma conexão, como exigido pela navegação offline.

### Casos sem logo real, documentados individualmente

Os 7 aplicativos restantes têm restrições verificáveis, não suposições:

1. **`vc-redist`** — a Microsoft não publica logo do produto; as páginas oficiais só oferecem a
   marca corporativa (verificada: favicon de learn.microsoft.com e visualstudio.microsoft.com é
   o quadrado genérico da Microsoft). A Central mantém a marca do editor, que não é contabilizada.
2. **`directx`** — mesmo caso: favicon do devblogs DirectX é a marca corporativa; o og:image da
   página é JPG de 1200 px, formato fora da validação PNG/ICO.
3. **`xna`** — marca desativada desde 2013; a página oficial de download não tem ícone nem og:image.
4. **`epic`** — store.epicgames.com responde 204/403 ao cliente do WinCore; dev.epicgames.com e
   unrealengine.com redirecionam (308); o único asset oficial de marca no CDN (cdn2.unrealengine.com)
   tem 1200 × 1200, acima do limite de 1024 px da validação.
5. **`tor-browser`** — todos os favicons do site oficial respondem 302 → download.torproject.org,
   incompatível com o cliente sem redirecionamentos.
6. **`signal`** — o logo exige permissão escrita do titular (signal.org/legal); o favicon oficial é
   branco translúcido (ilegível no tema Claro) e o apple-touch-icon é um quadrado branco vazio.
7. **`github-cli`** — as marcas oficiais (github.com e githubassets) são o octocat em cor única:
   preto (invisível no tema Escuro) ou branco (invisível no tema Claro).

Nos casos 4 a 7 o ícone real da instalação identificada cobre o aplicativo quando ele está
presente na máquina; sem instalação, o fallback vetorial é aplicado.

Os ícones buscados em rede não são redistribuídos: ficam apenas no cache local de dados do
usuário, com validade de 7 dias, e cada entrada aponta para o domínio oficial do próprio editor.
A licença genérica de um repositório não comprova autorização de uso de marca — por isso nada
de marca de terceiros é incorporado ao executável além do VSCodium (MIT documentado) e das
artes próprias já auditadas (`Art.app.*`).

## Revisão do catálogo

Em 2026-12-03 foram encontrados 72 IDs e nomes distintos e descrições PT-BR/EN-US para todos os itens. A consulta exata da fonte respondeu para as 64 identidades cadastradas no WinGet ou Microsoft Store. As outras oito entradas são seis páginas manuais (`vc-aio`, `nvidia`, `amd`, `nextgenup`, `orca`, `freebuff`), o recurso opcional Windows `framework35` e a instalação oficial específica de Stirling PDF. A disponibilidade de um manifesto não garante detecção ou instalação em todas as máquinas.

As categorias são: Sistema e Runtimes 11, Drivers 2, Mídia 9, Produtividade 3, Desenvolvimento 9, IDEs e IA 7, Navegadores 10, Comunicação 10, Criação e Design 1, Jogos e Launchers 7, Utilitários 2 e Segurança 1.

O runtime ASP.NET Core 10 usa a arquitetura escolhida pelo WinGet para o dispositivo; a identidade do pacote não fixa x64. XNA 4.0 é legado. A presença de Edge e WebView2 é verificada pelo registro quando disponível. VirtualBox pode exigir elevação e reinicialização.
