# Logos locais da Central de Apps

A RC.22 incorporou 47 arquivos PNG de `src/WinCoreManager/Assets/AppLogos/` para identificar aplicativos na Central de Apps. A Etapa 02 do ciclo Stable levou o conjunto a 48 arquivos com `marktext.png`. A Etapa 07C do ciclo 1.1.0 adicionou nove arquivos, totalizando 57; na Etapa 08B, oito deles foram removidos por falta de autorização de redistribuição documentada e passaram a usar o ícone genérico da categoria. O conjunto atual tem 49 arquivos PNG, incluindo `windirstat.png`, mantido sob CC BY 3.0. A arte de Stirling PDF permanece em um recurso separado, `src/WinCoreManager/Assets/Icons/stirling_pdf.png`.

A tabela e as observações abaixo registram a Etapa 8B. O conjunto inclui sete IDs além dos 40 registrados naquela etapa: `framework35`, `klite`, `opera-gx`, `rufus`, `soulseek`, `vc-aio` e `ventoy`. A procedência e o licenciamento das imagens históricas acrescentadas ou substituídas após a Etapa 8B permanecem como registrados anteriormente.

O WinCore Manager é um software gratuito. A Central de Apps usa logos de terceiros apenas para
identificar visualmente os aplicativos que ela oferece por meio das respectivas fontes de download.
**Os nomes, marcas, ícones e logos pertencem aos respectivos titulares.** O WinCore Manager não
reivindica propriedade sobre eles nem declara associação, patrocínio ou aprovação dos fabricantes.
A licença do WinCore Manager não concede direitos sobre essas marcas.

## Procedência conhecida

As 40 imagens do inventário histórico foram fornecidas pelo proprietário do projeto
(registro de 2026-12-04). A página de origem de cada uma e um texto de licença não foram informados.
Nenhuma licença ou autorização foi verificada para elas.

## Restrições registradas, para decisão do proprietário antes da publicação

Vêm da revisão de ícones anterior do projeto e não foram reavaliadas agora.

| ID | Restrição registrada |
|---|---|
| `signal` | [signal.org/legal](https://signal.org/legal/) exige permissão escrita para uso do logotipo. |
| `zen` | O arquivo oficial do ícone foi registrado como CC BY-NC-SA; não se sabe se a imagem fornecida é esse arquivo. |
| `telegram`, `inkscape`, `peazip` | Registrados como carregáveis pelo próprio editor, sem redistribuição. |
| `tor-browser` | A [política de marca](https://www.torproject.org/about/trademark/) pede verificação da permissão para uso por terceiros. |

## Etapa 07C (1.1.0) — logos fornecidos pelo proprietário e decisão da Etapa 08B

Em 2026-12-16 o proprietário forneceu nove arquivos na pasta `logo` da área de trabalho. Cada um foi
convertido para PNG (ou só reduzido, nunca ampliado), com proporção e transparência preservadas. O
projeto não depende do OneDrive nem do diretório de origem. Na revisão da Etapa 08B, as fontes
oficiais dos titulares foram consultadas e os oito arquivos sem base de redistribuição documentada
foram removidos de `Assets/AppLogos/` e de `Themes/Icons.xaml`; esses cartões passaram a exibir o
ícone genérico da categoria, sem remoção dos aplicativos do catálogo. O `windirstat` foi mantido, com
atribuição CC BY 3.0. Os SHA-256 abaixo são dos arquivos de origem.

| ID | Arquivo de origem | Situação em 1.1.0 | Base consultada |
|---|---|---|---|
| `desktop8` | `net8.png` | Removido; ícone genérico | Arte do proprietário sem origem/licença comprovada; `.NET` é marca dos autores .NET e as diretrizes de marca se aplicam. |
| `desktop10` | `net10.png` | Removido; ícone genérico | Idem. |
| `desktop11` | `net11.png` | Removido; ícone genérico | Idem. |
| `nvidia` | `nvidia.png` | Removido; ícone genérico | NVIDIA: uso do logo somente de forma expressamente autorizada por escrito; uso infere parceria/endosso. |
| `python` | `Python.webp` | Removido; ícone genérico | PSF permite logo não alterado em uso não comercial, mas exige origem PSF e símbolo TM; procedência do arquivo não comprovada. |
| `qoder` | `qoder.png` | Removido; ícone genérico | Sem licença ou diretriz oficial de uso de marca encontrada; marca da Alibaba. |
| `windirstat` | `windirstat.png` | Mantido; CC BY 3.0 | O repositório oficial de WinDirStat declara o logo e derivados sob CC BY 3.0; atribuição registrada em `THIRD-PARTY-NOTICES.md`. |
| `openbot` | `openbot.webp` | Removido; ícone genérico | A licença PolyForm Noncommercial cobre o código; não concede direitos sobre marca/logo. |
| `docker` | `docker.webp` | Removido; ícone genérico | Docker exige autorização prévia e expressa para uso do logo; não há exceção para uso não comercial. |

Fontes oficiais consultadas: [NVIDIA Logo and Brand Guidelines](https://www.nvidia.com/en-us/about-nvidia/legal-info/logo-brand-usage/),
[Docker Trademark Guidelines](https://www.docker.com/legal/trademark-guidelines/),
[PSF Trademark Usage Policy](https://www.python.org/psf/trademarks/),
[The Python Logo](https://www.python.org/community/logos/),
[.NET Brand Guidelines](https://github.com/dotnet/brand),
[WinDirStat](https://github.com/windirstat/windirstat) e o [site do OpenBot](https://openbot.run/).

O IDs `desktop8`, `desktop10` e `desktop11` são os runtimes .NET Desktop existentes; `aspnet10`
mantém a arte anterior. Com a remoção dos oito logos, as entradas correspondentes permanecem sem
fonte remota e usam o fallback genérico de categoria.

Aplicativos novos: `openbot` (WinGet `SynthetifyLabs.OpenBot`, editora Synthetify Labs, página
openbot.run, licença PolyForm Noncommercial 1.0.0, categoria Produtividade) e `docker` (WinGet
`Docker.DockerDesktop`, editora Docker Inc., categoria Desenvolvimento, nota de compatibilidade). O
Docker Desktop exige WSL 2 ou Hyper-V com virtualização ativada na BIOS; o WinCore não habilita esses
recursos.

## MarkText — Etapa 02 do Stable 1.0.0

O proprietário forneceu `mark-text.png` (1025×1025, RGBA) em 2026-12-12. O arquivo original
foi preservado fora do repositório; o recurso incorporado é uma redução para 256×256 com
reamostragem Lanczos em alfa pré-multiplicado, sem metadados, sem recolorir, distorcer ou
redesenhar a marca. O aplicativo MarkText é MIT; a marca pertence aos seus titulares, como
as demais.

| ID | Aplicativo | Titular da marca | Arquivo original | SHA-256 do original | SHA-256 do PNG incorporado |
|---|---|---|---|---|---|
| `marktext` | MarkText | MarkText Contributors | `mark-text.png` | `53e9fb3cfe5efb2ca0e77ad7dcbf56835373ae797d36a87479f207ed8a8d90d4` | `cdd29e9d1d700df580abe9032a649139fe638de31c76a1e8e153de39e6a8071b` |

## Imagens descartadas na Etapa 8B

A revisão visual da Etapa 8B descartou os três arquivos recebidos abaixo. O inventário da RC.22 contém recursos atuais para `vc-aio` e `klite`. A tabela registra os arquivos avaliados naquela etapa.

| ID | Arquivo recebido | O que a imagem mostra |
|---|---|---|
| `vc-redist` | `vc-redist.png` | Símbolo do Visual Studio Code |
| `vc-aio` | `vc-aio.png` | Símbolo do Visual Studio |
| `klite` | `klite.jpg` | Ícone do Media Player Classic, componente do pacote |

## Ressalvas para revisão visual do proprietário

- `7zip` (incorporado): o arquivo de origem tem um recorte transparente irregular dentro do branco do
  documento. O desenho não foi alterado; a placa clara o disfarça.
- `xna` (incorporado): logotipo largo e fino, pouco legível entre 26 e 40 px.

## Transformações

Todas: PNG RGBA 256×256, sRGB, 96 DPI, sem metadados, recorte da transparência externa (alpha ≤ 8),
ajuste proporcional em 224×224 (192×192 sobre placa) com reamostragem Lanczos e centralização.
Nenhuma marca foi recolorida, distorcida ou redesenhada.

- **Placa neutra clara** (`#F3F7FC`, 224×224, raio 56): `7zip`, `github-cli` e `inkscape`, que perdiam
  o contorno ou sumiam no tema Escuro.
- **`uv`**: o arquivo recebido é opaco, com fundo escuro (`#181825`) e marca rosa, e não com fundo
  branco. O fundo ligado aos quatro cantos foi removido (tolerância 12) e as bordas antialiasadas
  viraram transparência parcial na cor da marca. Legível nos dois temas, sem placa.
- **Ampliação**: apenas `virtualbox` (200×171, 1,12×).
- Os 40 arquivos do inventário histórico somavam **1.020.217 bytes**; nenhum passa de 200 KB.

## Arquivos

| ID | Aplicativo | Titular da marca (presumido pelo produto) | Arquivo original | SHA-256 do PNG normalizado |
|---|---|---|---|---|
| `7zip` | 7-Zip | Igor Pavlov | `7zip.jpg` | `6567288e8d32607bb5d34d5b5205741bd12846c1abc229d881a68493b27af3e2` |
| `adwcleaner` | Malwarebytes AdwCleaner | Malwarebytes | `adwcleaner.png` | `06dcfcd76145a903a92ac7b24c2443830b4382b46d83f8d5c98c725ce0725287` |
| `amd` | Drivers AMD | Advanced Micro Devices | `amd.png` | `db0658e1eabd4daf84b577e144c22202703c9ad5af231984a2c7cb5a15eec0de` |
| `aspnet10` | Microsoft ASP.NET Core Runtime 10 | Microsoft | `aspnet.png` | `f92d5cd1130e31ea4f8caa87792482c3f897e5a56b8563cea2e8e3fb7fee06ad` |
| `brave` | Brave Browser | Brave Software | `brave.png` | `726196a52347ed4c01040244b4723c5099659f44e9667a632058145506312197` |
| `directx` | DirectX End-User Runtime Web Installer | Microsoft | `directx.png` | `beb2c8db5f9096b8aec9cc63c5b2e5db2e9c13e4c2765e5754ec2d23d8206a0a` |
| `ea` | EA app | Electronic Arts | `ea-app.png` | `778f72a89c130328a8a3a6eff9863bb21d2bdaccf4f20dfd5e802b10b58cceb5` |
| `epic` | Epic Games Launcher | Epic Games | `epic.png` | `4cf1f7e0e2d6e8b5e86ef6857fc9994db02409bf08552ab094df69618a6cc3ef` |
| `firefox` | Mozilla Firefox | Mozilla | `firefox.png` | `b3f21175e1a0f47da058abecd5e756610f8c88f10aaefea06d2bb4763bd99ff1` |
| `freebuff` | Freebuff | não identificado | `freebuff.png` | `f3001fcabf5d3ed26903e46028b96697d9130567ba60f9e14a446531ede54351` |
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
