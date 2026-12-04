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
2. **Recurso incorporado** — `Art.app.<id>` em `Themes/Icons.xaml` (os logos fornecidos ficam em
   `Assets/AppLogos`) e o `.ico` embutido do VSCodium, carregados do próprio executável.
3. **Cache local validado** — `%Dados%\AppIconCache`, uma entrada por aplicativo, validade de
   7 dias, pixels normalizados para até 64 × 64 com transparência e proporção preservadas.
4. **Fonte remota permitida** — apenas no comando **Atualizar**, iniciado pelo usuário: baixa os
   ícones que faltam em até 4 requisições paralelas com orçamento de 2 minutos, somente de
   domínios oficiais de cada editor, sem seguir redirecionamentos, validando cabeçalho PNG/ICO
   e tamanho (até 192 KiB na transferência e 1.024 × 1.024 px na origem). Cada requisição
   tem prazo de 12 segundos. O cache negativo de 15 minutos se aplica a falhas remotas.
5. **Fallback vetorial** — símbolo da categoria ou iniciais; nunca um ícone genérico fabricado.

Abrir e navegar na Central não baixa ícones. Uma leitura offline sem cache deixa o item elegível
para download na primeira atualização manual. Depois da atualização, o cache persistido atende
a navegação offline, inclusive após reiniciar o WinCore. O formato é escolhido pela assinatura
dos bytes (a URL pode usar outra extensão). Imagens inválidas seguem para o fallback.

### Inventário dos 72 aplicativos

| Aplicativo | Identificador | Origem do ícone | Condição de uso | Offline | Fallback |
|---|---|---|---|---|---|
| Microsoft Visual C++ Redistributable | `vc-redist` | — | Sem logo de produto confirmado | Não | Marca corporativa retirada da fonte remota |
| Visual C++ Redistributable All-in-One | `vc-aio` | — | Sem logo de produto confirmado | Não | Favicon do editor retirado da fonte remota |
| DirectX End-User Runtime Web Installer | `directx` | Incorporada — AppLogos/directx.png | Marca do titular, uso para identificação | Sim | — |
| .NET Framework 3.5 | `framework35` | Incorporada — dotnet_framework_35.png | Marca .NET da Microsoft | Sim | — |
| .NET Desktop Runtime 8 | `desktop8` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| .NET Desktop Runtime 10 | `desktop10` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| .NET Desktop Runtime 11 | `desktop11` | Remota — dotnet.microsoft.com | Marca .NET da Microsoft | Após o Atualizar | — |
| Drivers NVIDIA | `nvidia` | Remota — nvidia.com | Marca NVIDIA | Após o Atualizar | — |
| Drivers AMD | `amd` | Incorporada — AppLogos/amd.png | Marca do titular, uso para identificação | Sim | — |
| K-Lite Codec Pack Mega | `klite` | — | Sem logo do pacote confirmado | Não | O ícone anterior pertence ao player incluído no pacote |
| Java | `java` | Incorporada — AppLogos/java.png | Marca do titular, uso para identificação | Sim | — |
| WinRAR | `winrar` | Remota — win-rar.com | Marca win.rar GmbH | Após o Atualizar | — |
| Stirling PDF | `stirling` | Incorporada — stirling_pdf.png | Projeto oficial | Sim | — |
| ArtCraft | `artcraft` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| WinDirStat | `windirstat` | Remota — windirstat.net | Marca WinDirStat | Após o Atualizar | — |
| Recordly | `recordly` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| NextGenUp | `nextgenup` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| TraceDraw | `tracedraw` | Incorporada — AppLogos/tracedraw.png | Marca do titular, uso para identificação | Sim | — |
| Arroxy | `arroxy` | Remota — repositório oficial do projeto | Marca do projeto | Após o Atualizar | — |
| Mister Download Manager | `misterdownload` | Incorporada — AppLogos/misterdownload.png | Marca do titular, uso para identificação | Sim | — |
| Python | `python` | Remota — python.org | Marca Python (PSF) | Após o Atualizar | — |
| Node.js | `nodejs` | Remota — nodejs.org | Marca Node.js (OpenJS) | Após o Atualizar | — |
| Git | `git` | Remota — git-scm.com | Marca Git | Após o Atualizar | — |
| Kiro | `kiro` | Remota — kiro.dev | Marca Kiro (AWS) | Após o Atualizar | — |
| Orca | `orca` | Remota — orca.dev | Marca Orca | Após o Atualizar | — |
| OpenCode | `opencode` | Remota — opencode.ai | Marca OpenCode | Após o Atualizar | — |
| Freebuff | `freebuff` | Incorporada — AppLogos/freebuff.png | Marca do titular, uso para identificação | Sim | — |
| Command Code | `commandcode` | Remota — commandcode.ai | Marca Command Code | Após o Atualizar | — |
| Qoder | `qoder` | Remota — CDN oficial (img.alicdn.com) | Marca Qoder (Alibaba) | Após o Atualizar | — |
| Visual Studio Code | `vscode` | Incorporada — AppLogos/vscode.png | Marca do titular, uso para identificação. Restrição ou política: Diretrizes em code.visualstudio.com/brand; autorização não confirmada | Sim | — |
| Google Chrome | `chrome` | Remota — google.com/chrome | Marca Chrome (Google) | Após o Atualizar | — |
| Mozilla Firefox | `firefox` | Incorporada — AppLogos/firefox.png | Marca do titular, uso para identificação. Restrição ou política: Política de marca da Mozilla aplicável | Sim | — |
| Brave Browser | `brave` | Incorporada — AppLogos/brave.png | Marca do titular, uso para identificação | Sim | — |
| Microsoft Edge | `edge` | Remota — CDN oficial (edgecdn…azurefd.net) | Marca Edge (Microsoft) | Após o Atualizar | — |
| Vivaldi | `vivaldi` | Incorporada — AppLogos/vivaldi.png | Marca do titular, uso para identificação | Sim | — |
| Opera | `opera` | Incorporada — AppLogos/opera.png | Marca do titular, uso para identificação | Sim | — |
| Opera GX | `opera-gx` | Remota — CDN oficial (operacdn.com) | Marca Opera GX | Após o Atualizar | — |
| LibreWolf | `librewolf` | Incorporada — AppLogos/librewolf.png | Marca do titular, uso para identificação | Sim | — |
| Zen Browser | `zen` | Incorporada — AppLogos/zen.png | Marca do titular, uso para identificação. Restrição ou política: O arquivo oficial do ícone foi registrado como CC BY-NC-SA; não confirmado se a imagem fornecida é esse arquivo | Sim | — |
| Tor Browser | `tor-browser` | Incorporada — AppLogos/tor-browser.png | Marca do titular, uso para identificação. Restrição ou política: Política de marca em torproject.org/about/trademark; autorização não confirmada | Sim | — |
| Discord | `discord` | Remota — discord.com | Marca Discord | Após o Atualizar | — |
| Telegram Desktop | `telegram` | Incorporada — AppLogos/telegram.png | Marca do titular, uso para identificação. Restrição ou política: Revisão anterior só admitia carregamento pelo próprio editor, sem redistribuição | Sim | — |
| WhatsApp | `whatsapp` | Incorporada — AppLogos/whatsapp.png | Marca do titular, uso para identificação | Sim | — |
| Signal | `signal` | Incorporada — AppLogos/signal.png | Marca do titular, uso para identificação. Restrição ou política: signal.org/legal exige permissão escrita para uso do logotipo | Sim | — |
| Slack | `slack` | Incorporada — AppLogos/slack.png | Marca do titular, uso para identificação | Sim | — |
| Microsoft Teams | `teams` | Incorporada — AppLogos/teams.png | Marca do titular, uso para identificação | Sim | — |
| Zoom | `zoom` | Incorporada — AppLogos/zoom.png | Marca do titular, uso para identificação | Sim | — |
| Mozilla Thunderbird | `thunderbird` | Incorporada — AppLogos/thunderbird.png | Marca do titular, uso para identificação | Sim | — |
| Viber | `viber` | Incorporada — AppLogos/viber.png | Marca do titular, uso para identificação | Sim | — |
| TeamSpeak | `teamspeak` | Incorporada — AppLogos/teamspeak.png | Marca do titular, uso para identificação | Sim | — |
| OBS Studio | `obs` | Remota — obsproject.com | Marca OBS Project; carregamento por fonte autorizada (o próprio editor), sem redistribuição | Após o Atualizar | — |
| MediaHuman YouTube to MP3 Converter | `mediahuman` | Incorporada — AppLogos/mediahuman.png | Marca do titular, uso para identificação | Sim | — |
| Inkscape | `inkscape` | Incorporada — AppLogos/inkscape.png | Marca do titular, uso para identificação. Restrição ou política: Revisão anterior só admitia carregamento pelo próprio editor, sem redistribuição | Sim | — |
| Steam | `steam` | Remota — store.steampowered.com | Marca Steam (Valve) | Após o Atualizar | — |
| Battle.net | `battlenet` | Remota — CDN oficial da página do produto (d2zsxgsqjmrnrw.cloudfront.net) | Marca Blizzard/Battle.net | Após o Atualizar | — |
| Epic Games Launcher | `epic` | Incorporada — AppLogos/epic.png | Marca do titular, uso para identificação. Restrição ou política: Diretrizes da Epic Games Store não confirmam o logo do Launcher para este uso | Sim | — |
| GOG GALAXY | `gog` | Incorporada — AppLogos/gog.png | Marca do titular, uso para identificação | Sim | — |
| Ubisoft Connect | `ubisoft` | Incorporada — AppLogos/ubisoft.png | Marca do titular, uso para identificação | Sim | — |
| EA app | `ea` | Incorporada — AppLogos/ea.png | Marca do titular, uso para identificação | Sim | — |
| Xbox | `xbox` | Incorporada — AppLogos/xbox.png | Marca do titular, uso para identificação | Sim | — |
| uv | `uv` | Incorporada — AppLogos/uv.png | Marca do titular, uso para identificação | Sim | — |
| GitHub CLI | `github-cli` | Incorporada — AppLogos/github-cli.png | Marca do titular, uso para identificação. Restrição ou política: Diretrizes em brand.github.com/foundations/logo; autorização não confirmada | Sim | — |
| Notepad++ | `notepad-plus-plus` | Incorporada — AppLogos/notepad-plus-plus.png | Marca do titular, uso para identificação | Sim | — |
| VSCodium | `vscodium` | Incorporada — VSCodium.ico | MIT documentado em `Licencas/VSCodium.LICENSE.txt` | Sim | — |
| Postman | `postman` | Incorporada — AppLogos/postman.png | Marca do titular, uso para identificação | Sim | — |
| Oracle VM VirtualBox | `virtualbox` | Incorporada — AppLogos/virtualbox.png | Marca do titular, uso para identificação | Sim | — |
| 7-Zip | `7zip` | Incorporada — AppLogos/7zip.png | Marca do titular, uso para identificação | Sim | — |
| PeaZip | `peazip` | Incorporada — AppLogos/peazip.png | Marca do titular, uso para identificação. Restrição ou política: Revisão anterior só admitia carregamento pelo próprio editor, sem redistribuição | Sim | — |
| Malwarebytes AdwCleaner | `adwcleaner` | Incorporada — AppLogos/adwcleaner.png | Marca do titular, uso para identificação | Sim | — |
| Microsoft XNA Framework Redistributable 4.0 Refresh | `xna` | Incorporada — AppLogos/xna.png | Marca do titular, uso para identificação | Sim | — |
| Microsoft Edge WebView2 Runtime | `webview2` | Remota — CDN oficial da página do produto (edgecdn…azurefd.net) | A página oficial do produto usa a marca Edge (o runtime é o WebView2 do Edge) | Após o Atualizar | — |
| Microsoft ASP.NET Core Runtime 10 | `aspnet10` | Incorporada — AppLogos/aspnet10.png | Marca do titular, uso para identificação | Sim | — |

### Cobertura de arte na interface (Etapa 8B)

- **69 de 72** aplicativos têm alguma fonte de arte definida.
- **43 de 72** têm arte incorporada, disponível sem rede: os 40 logos de `Assets/AppLogos`,
  `framework35`, `stirling` e `vscodium`.
- **26 de 72** dependem exclusivamente de fonte remota oficial.
- **3 de 72** ficam sem fonte de arte e usam o fallback vetorial: `vc-redist`, `vc-aio` e `klite`.
  As imagens recebidas para eles eram de outro produto e não foram incorporadas.

Os 26 remotos continuam no fallback vetorial numa instalação limpa sem internet e sem cache:
não há arte offline para os 72. São eles: `desktop8`, `desktop10`, `desktop11`, `nvidia`, `winrar`,
`artcraft`, `windirstat`, `recordly`, `nextgenup`, `arroxy`, `python`, `nodejs`, `git`, `kiro`,
`orca`, `opencode`, `commandcode`, `qoder`, `chrome`, `edge`, `opera-gx`, `discord`, `obs`, `steam`,
`battlenet` e `webview2`. O ícone de uma instalação identificada continua tendo prioridade sobre
qualquer arte incorporada.

Procedência, transformações e restrições registradas dos 40 logos:
[APPCENTER-ICONES-LOCAIS.md](APPCENTER-ICONES-LOCAIS.md).

### Cobertura medida pela sonda de serviço

`AppCenterIconCoverageProbeTests` mede apenas `ReadOfflineAsync` (fontes remotas e VSCodium), não a
camada `Art.app` da interface: o número dela segue **61 de 72**, enquanto a interface tem fonte de
arte para **69 de 72**. Dos 61, 60 são fontes remotas e 1 é o VSCodium incorporado; 32 dos 40 logos
locais se sobrepõem a fontes remotas, que permanecem cadastradas sem uso enquanto houver logo local.
A persistência do cache remoto foi verificada com um diretório isolado em um segundo processo sem
cliente HTTP.

### Histórico da decisão sobre os onze sem fonte remota

Até a Etapa 8, `adwcleaner`, `directx`, `epic`, `github-cli`, `klite`, `signal`, `tor-browser`,
`vc-aio`, `vc-redist`, `vscode` e `xna` não tinham arte: favicons de editor, a marca corporativa e
o ícone de um componente foram retirados por não identificarem o produto, e nenhuma autorização de
uso de logo foi confirmada. Na Etapa 8B o proprietário do projeto forneceu imagens para os onze; oito foram incorporadas. As de
`vc-redist` (símbolo do VS Code), `vc-aio` (símbolo do Visual Studio) e `klite` (ícone do Media
Player Classic) aguardam substituição.
Nenhuma licença foi verificada; as restrições registradas aguardam decisão do proprietário antes da publicação.

Avaliação registrada antes da Etapa 8B (fontes consultadas):

1. **`vc-redist`, `directx` e `xna`** usam fallback para instalação limpa. As páginas dos
   runtimes atuais oferecem a marca corporativa, e não foi localizada uma fonte licenciada para
   o logo específico de cada runtime, inclusive o XNA legado. [Diretrizes da Microsoft](https://www.microsoft.com/en-us/legal/intellectualproperty/trademarks)
2. **`epic`** tem materiais oficiais para divulgação de jogos na loja. A revisão não
   confirmou uma versão do logo do Launcher permitida para uso neste catálogo. [Diretrizes da Epic Games Store](https://dev.epicgames.com/docs/epic-games-store/get-started/brand-guidelines-overview)
3. **`tor-browser`** tem um pacote oficial do ícone. A política de marca exige conferir a
   permissão aplicável ao uso em um catálogo de terceiros. Nenhuma autorização para este uso
   foi confirmada. [Ícones oficiais](https://styleguide.torproject.org/brand-assets/), [política de marca](https://www.torproject.org/about/trademark/)
4. **`signal`** tem ativos oficiais. As diretrizes não cobrem claramente a adoção da marca
   no catálogo do WinCore. [Diretrizes do Signal](https://signal.org/brand/)
5. **`github-cli`** usa a marca GitHub na página oficial. A revisão não confirmou um logo
   específico de produto para usar nos dois temas. [GitHub CLI](https://cli.github.com/), [diretrizes do GitHub](https://brand.github.com/foundations/logo)


## Revisão do catálogo

Em 2026-12-03 foram encontrados 72 IDs e nomes distintos e descrições PT-BR/EN-US para todos os itens. A consulta exata da fonte respondeu para as 64 identidades cadastradas no WinGet ou Microsoft Store. As outras oito entradas são seis páginas manuais (`vc-aio`, `nvidia`, `amd`, `nextgenup`, `orca`, `freebuff`), o recurso opcional Windows `framework35` e a instalação oficial específica de Stirling PDF. A disponibilidade de um manifesto não garante detecção ou instalação em todas as máquinas.

As categorias são: Sistema e Runtimes 11, Drivers 2, Mídia 9, Produtividade 3, Desenvolvimento 9, IDEs e IA 7, Navegadores 10, Comunicação 10, Criação e Design 1, Jogos e Launchers 7, Utilitários 2 e Segurança 1.

O runtime ASP.NET Core 10 usa a arquitetura escolhida pelo WinGet para o dispositivo; a identidade do pacote não fixa x64. XNA 4.0 é legado. A presença de Edge e WebView2 é verificada pelo registro quando disponível. VirtualBox pode exigir elevação e reinicialização.
