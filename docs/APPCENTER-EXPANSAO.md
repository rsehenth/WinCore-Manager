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
- VSCodium: [ícone de desktop oficial](https://github.com/VSCodium/vscodium/blob/822731d026fbdad499a488542b56c96c08e9e68d/src/stable/resources/win32/code.ico); [licença MIT](https://github.com/VSCodium/vscodium/blob/822731d026fbdad499a488542b56c96c08e9e68d/LICENSE). Copyright © 2018–presente contribuidores do VSCodium e Peter Squicciarini; © 2015–presente Microsoft Corporation. O ícone identifica o produto e não sugere endosso.

Para os outros 37 aplicativos novos, a interface tenta extrair o ícone da instalação existente e, se não houver resultado, usa o fallback genérico. Não foram adicionados serviços de favicon:

- Firefox: a [política de marcas da Mozilla](https://www.mozilla.org/en-US/foundation/trademarks/policy/) exige condições de apresentação e aviso visível que ainda não foram incorporados à interface.
- Zen Browser: o [repositório oficial de marcas](https://github.com/zen-browser/branding-archive) informa licença CC BY-NC-SA 4.0; a autorização para o contexto de distribuição do WinCore não foi estabelecida.
- Slack: os [termos oficiais](https://slack.com/terms-of-service/slack-brand) limitam o uso de marcas e indicam que a maioria dos usos exige licença específica; não foi confirmada uma exceção aplicável ao catálogo.
- 7-Zip: existe [ícone no repositório oficial](https://github.com/ip7z/7zip/blob/d3296e39e1f1f92c7b41c0c3848e65640428d42d/CPP/7zip/UI/FileManager/7zipLogo.ico), mas não foi identificada autorização específica de marca para esta utilização.
- Chrome, Brave, Edge, Vivaldi, Opera, Opera GX, LibreWolf, Tor Browser, Discord, WhatsApp, Teams, Zoom, Thunderbird, Viber, TeamSpeak, MediaHuman, Inkscape, Steam, Battle.net, Epic Games Launcher, GOG GALAXY, Ubisoft Connect, EA app, Xbox, uv, GitHub CLI, Notepad++, Postman, VirtualBox, AdwCleaner, XNA, WebView2 e ASP.NET Core Runtime 10: ainda não há fonte oficial de ícone de desktop e condições de uso ambas confirmadas para o catálogo. Disponibilidade de código-fonte não implica autorização de marca.

O runtime ASP.NET Core 10 usa a arquitetura escolhida pelo WinGet para o dispositivo; a identidade do pacote não fixa x64. XNA 4.0 é legado. A presença de Edge e WebView2 é verificada pelo registro quando disponível. VirtualBox pode exigir elevação e reinicialização.
