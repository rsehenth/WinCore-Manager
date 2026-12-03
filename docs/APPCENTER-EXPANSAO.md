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

## Ícones

Os arquivos a seguir são carregados diretamente dos repositórios oficiais dos respectivos projetos, em revisões fixadas, e armazenados no cache local existente (sete dias). São identificadores visuais dos respectivos produtos; marcas pertencem aos titulares. Os projetos publicam seus termos e licenças nos repositórios vinculados. Não há redistribuição dos arquivos neste repositório; não se concede licença de marca por meio deste documento.

- OBS Studio: [arquivo oficial](https://github.com/obsproject/obs-studio/blob/b14c153c57f0eb40619ab6a71306bfa3307e5564/frontend/cmake/linux/icons/obs-logo-128.png); [licença do projeto](https://github.com/obsproject/obs-studio/blob/master/COPYING).
- Signal: [arquivo oficial](https://github.com/signalapp/Signal-Desktop/blob/c1bd1e308ca5339577d55b7380f183ab3040bdcc/build/icons/png/128x128.png); [licença do projeto](https://github.com/signalapp/Signal-Desktop/blob/main/LICENSE).
- Telegram Desktop: [arquivo oficial](https://github.com/telegramdesktop/tdesktop/blob/41e6b6d632b206daf50cb6708b45b8728df8dc49/Telegram/Resources/art/icon128.png); [licença do projeto](https://github.com/telegramdesktop/tdesktop/blob/dev/LICENSE).
- PeaZip: [arquivo oficial](https://github.com/peazip/PeaZip/blob/1643d16e8f3c9cefd4c6f1ddf5efc4ecc37ac625/peazip-sources/res/share/icons/peazip.ico); [licença do projeto](https://github.com/peazip/PeaZip/blob/master/LICENSE).

Para os outros 38 aplicativos novos, a pendência é identificar um recurso oficial com condições de uso adequadas. A interface tenta extrair o ícone da instalação existente e, se não houver resultado, usa o fallback genérico. Não foram adicionados serviços de favicon.

O runtime ASP.NET Core 10 usa a arquitetura escolhida pelo WinGet para o dispositivo; a identidade do pacote não fixa x64. XNA 4.0 é legado. A presença de Edge e WebView2 é verificada pelo registro quando disponível. VirtualBox pode exigir elevação e reinicialização.
