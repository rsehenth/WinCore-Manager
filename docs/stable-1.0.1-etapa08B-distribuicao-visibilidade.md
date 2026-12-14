# WinCore Manager 1.0.1 — Etapa 08B — Distribuição e visibilidade pública

Etapa executada a partir do worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.1`, branch `feature/stable-1.0.1` alinhada ao `origin/main` oficial `12438c2c372f899ee7cf011e13cf9d6421b77c4e`. Evidências locais em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa08B`. Nenhuma funcionalidade do aplicativo foi alterada, nenhuma versão 1.0.2 foi criada e a tag `v1.0.1`, os binários publicados e as assinaturas não foram modificados.

## 1. Release oficial confirmada

| Item | Resultado |
| --- | --- |
| Release | `WinCore Manager 1.0.1` — `https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.1` |
| Estado | Pública, `isDraft=false`, `isPrerelease=false`, publicada em `2026-12-14T14:57:03Z` |
| Tag anotada | `v1.0.1` → objeto `ffaa8e67c307ea2aaa911deca0dbb28f7857ac53` → commit `12438c2c372f899ee7cf011e13cf9d6421b77c4e` |
| `main` remoto | `12438c2c372f899ee7cf011e13cf9d6421b77c4e` |
| CI oficial | Run `49305070129` — `CI` concluído com `success` no commit `12438c2c372f899ee7cf011e13cf9d6421b77c4e` (`https://github.com/rsehenth/WinCore-Manager/actions/runs/49305070129`) |
| Contrato de artefatos | Oito assets oficiais preservados |

Os oito artefatos foram baixados para as evidências e conferidos com `Get-FileHash -Algorithm SHA256`, com `SHA256SUMS.txt` (7/7 linhas conferem) e com os digests da API do GitHub (8/8 conferem):

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `WinCoreManager-1.0.1-win-x64-setup.exe` | 58.581.029 | `07d1bf5b9f27a9b5ef2520c5dba082b3a4bdbe3f9e18b2dc86ec356b7dfb2f1d` |
| `WinCoreManager-1.0.1-win-x64-portable.zip` | 88.346.356 | `707995f24b6b4398fdba800246e6b03038689403936f97a6b37d3b35d8827fcb` |
| `WinCoreManager-1.0.1-source.zip` | 11.345.721 | `0644c5cb6c67ee205a781844cd99f33f30f31423088bad44bf0ddd4bcd912428` |
| `WinCoreManager-1.0.1-win-x64-distribution.txt` | 396 | `cbd1df043b6fcf8a80b87dafd0b78c567b7dca4935467ab800bfb5494de14e6f` |
| `WinCoreManager-1.0.1-win-x64-distribution.txt.sig` | 64 | `ad6cad8ff74185879807431f2ca39dc4d5a50ba33ef92fcc0f388acd83abfc8d` |
| `WinCoreManager-1.0.1-win-x64-portable.zip.sig` | 64 | `b557b143cf5f1074dbe37fb2def04a5af6a9787eda670bc4e2ac21605d72fe6a` |
| `WinCoreManager-1.0.1-win-x64-setup.exe.sig` | 64 | `a2c9403cc34f50ebecbb6e6bfcf629ecc07f77bfef0a624ee84c9093ae1ef78b` |
| `SHA256SUMS.txt` | 767 | `c49026509c4727ba3df53494e5ca5804c9a6f92391d779e0edb8912646263c26` |

O verificador oficial `PortableReleaseVerifier` autenticou as assinaturas ECDSA P-256 do ZIP portátil, do instalador e do manifesto de distribuição com a SPKI documentada (impressão digital SHA-256 `a6e9e27f7baa59311e5cb1a322d378de99b2ca5e171bded262451ddbe70cfd9a`), validou o layout portátil, a identidade interna do app e do atualizador, versão `1.0.1`, canal `Published` e commit `12438c2c372f899ee7cf011e13cf9d6421b77c4e`. Saída: `Verified installed EXE and distribution manifest P-256 signatures.` e `Verified P-256 signatures, portable layout, app and updater identity.` (exit 0).

O manifesto de distribuição registra `version=1.0.1` e `commit=12438c2c372f899ee7cf011e13cf9d6421b77c4e`. Como documentado pelo projeto, o instalador não tem assinatura Authenticode (`Get-AuthenticodeSignature`: `NotSigned`); a assinatura ECDSA P-256 de distribuição não é Authenticode.

## 2. Configuração pública do GitHub

Aplicado no repositório `rsehenth/WinCore-Manager` (verificado pela API após a alteração):

- **Descrição:** `WinCore Manager — Free and open-source Windows maintenance, diagnostics, hardware monitoring, application updates and advanced uninstallation tool.`
- **Website/homepage:** `https://wincoremanager.pages.dev/`
- **Topics (17):** `windows`, `windows-11`, `windows-10`, `windows-utilities`, `system-maintenance`, `system-optimization`, `hardware-monitoring`, `system-diagnostics`, `winget`, `uninstaller`, `benchmark`, `smart-monitoring`, `open-source`, `csharp`, `dotnet`, `wpf`, `wincore-manager`.
- **GitHub Discussions:** ativado (`hasDiscussionsEnabled=true`).
- **Categorias de Discussions:** `Announcements`, `General`, `Ideas`, `Polls`, `Q&A` e `Show and tell`.
- **Categoria `Feedback`:** pendente de configuração manual na interface web. A API GraphQL pública não expõe mutação para criar ou renomear categorias de Discussions; nenhuma discussão artificial foi criada.

Arquivos públicos verificados em `origin/main` (`12438c2`): `README.md`, `docs/README.pt-BR.md`, `.github/ISSUE_TEMPLATE/bug_report.yml`, `feature_request.yml`, `config.yml`, `.github/PULL_REQUEST_TEMPLATE.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, `SUPPORT.md`, `SECURITY.md`, `ROADMAP.md`, `docs/README.md`, `CODE_SIGNING.md`, `docs/releases/v1.0.1.md`, `docs/LICENSING.md` e `THIRD-PARTY-NOTICES.md`. O `README.md` em `main` contém os badges dinâmicos de release e CI e os links para Roadmap, Suporte e aviso de que o WinGet ainda não está disponível. Nenhuma avaliação, estrela, feedback ou discussão artificial foi criada.

## 3. Submissão ao WinGet

### Manifestos definitivos

Os cinco manifestos em `manifests/b/br/WinCoreManager/1.0.1/` foram preenchidos apenas com dados oficiais da release (commit local `bb3b146cad3d11605c20248dce7220edcd4b8f68`):

- `PackageIdentifier`: `br.WinCoreManager`
- `PackageVersion`: `1.0.1`
- `InstallerType`: `inno`; `Architecture`: `x64`; `Scope`: `machine`; `ElevationRequirement`: `elevationRequired`
- `MinimumOSVersion`: `10.0.17763.0`; `UpgradeBehavior`: `install`
- Parâmetros silenciosos: `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` e `/SILENT /SUPPRESSMSGBOXES /NORESTART /SP-`; log `/LOG="<LOGPATH>"`
- Identidade ARP: `DisplayName: WinCore Manager`, `Publisher: Lucas Sehnem`, `DisplayVersion: 1.0.1`, `ProductCode: {7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1`
- `InstallerUrl`: `https://github.com/rsehenth/WinCore-Manager/releases/download/v1.0.1/WinCoreManager-1.0.1-win-x64-setup.exe`
- `InstallerSha256`: `07D1BF5B9F27A9B5EF2520C5DBA082B3A4BDBE3F9E18B2DC86EC356B7DFB2F1D`
- `ReleaseNotesUrl`: `https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.1`
- Schema vigente: `1.28.0`; locales `en-US` (padrão), `pt-BR` e `es-ES`. Avisos de modelo preparatório removidos.

### Validações e PR

- `winget validate --manifest <diretório>`: **êxito na validação do manifesto** (exit 0).
- `winget show --manifest <diretório>`: metadados, URL, SHA-256, Publisher, licença, notas e switches interpretados corretamente (exit 0).
- `winget hash --file <EXE oficial>`: `07d1bf5b9f27a9b5ef2520c5dba082b3a4bdbe3f9e18b2dc86ec356b7dfb2f1d` (confere).
- Validação de instalação local no host do proprietário: não executada, para não modificar a instalação real. O pipeline do catálogo pode executar suas próprias verificações isoladas.
- Evidências oficiais do CI reaproveitadas: execução `49305070129` aprovada, incluindo o ciclo do instalador em Windows descartável com os 13 cenários aprovados e a atualização instalada `1.0.0 → 1.0.1` (artefatos `wincore-installer-lifecycle` e `wincore-elevated-laboratory`).
- Identificador `br.WinCoreManager` preservado sem alteração.

Submissão criada:

- **PR:** `https://github.com/microsoft/winget-pkgs/pull/506295` — título `New package: br.WinCoreManager version 1.0.1`
- **Fork:** `rsehenth/winget-pkgs` (sincronizado com `microsoft/winget-pkgs` `master` em `d8c18a6509e8e70c918630d030ee1175e84c9d24`)
- **Branch do fork:** `br.WinCoreManager-1.0.1`
- **Commit da submissão:** `46d5e16dc26e44901b749fff0ac1d4b54fb2d9be`
- **Base:** `master` de `microsoft/winget-pkgs`; somente os cinco arquivos do pacote foram incluídos.

Estado das verificações no fechamento desta etapa: `01. Pull Request Validation`, `02. Manifest Validation`, `03. URLs Validation`, `04. URL Domain Validation`, `05. Manifest Policy Validation`, `06. Catalog Content Verification` e `07. Installers Scan` concluídas com sucesso; `08. Installation Validation` em andamento; `09. Installer Metadata Validation`, `10. Validation Completed` e `license/cla` na fila. Labels atuais: `New-Package`, `Needs-CLA`, `Needs-Author-Feedback`. O bot do Microsoft CLA exige que o proprietário assine/responda ao CLA. **O pacote não está aprovado nem disponível no catálogo WinGet.**

## 4. VirusTotal

Consulta realizada em `2026-12-14` por SHA-256 na interface pública do VirusTotal (sem chave de API; a API pública v3 sem chave respondeu 401). Nenhum arquivo foi enviado ou modificado. Todos os hashes consultados retornaram **“Item not found”**, ou seja, sem análise existente no VirusTotal:

| Arquivo | SHA-256 | Data da consulta | Detecções | URL pública |
| --- | --- | --- | --- | --- |
| `WinCoreManager-1.0.1-win-x64-setup.exe` | `07d1bf5b9f27a9b5ef2520c5dba082b3a4bdbe3f9e18b2dc86ec356b7dfb2f1d` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/07d1bf5b9f27a9b5ef2520c5dba082b3a4bdbe3f9e18b2dc86ec356b7dfb2f1d` |
| `WinCoreManager-1.0.1-win-x64-portable.zip` | `707995f24b6b4398fdba800246e6b03038689403936f97a6b37d3b35d8827fcb` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/707995f24b6b4398fdba800246e6b03038689403936f97a6b37d3b35d8827fcb` |
| `WinCoreManager.exe` | `48228687f40e2c87a6de71cf6c6a0aaccd5929e2e6f6b3d07cdeba990d677592` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/48228687f40e2c87a6de71cf6c6a0aaccd5929e2e6f6b3d07cdeba990d677592` |
| `WinCoreManager.dll` | `bc91aa879af3b1eacae8a5b2e11692f997ae8ff8af85db95d307e8355e067402` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/bc91aa879af3b1eacae8a5b2e11692f997ae8ff8af85db95d307e8355e067402` |
| `WinCoreManager.Update.exe` | `0e2a6ee2070e6a8510a0b79f5d7192b2954e77d1583aa8b8001772ebb72a9a71` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/0e2a6ee2070e6a8510a0b79f5d7192b2954e77d1583aa8b8001772ebb72a9a71` |
| `WinCore.SensorHost.exe` | `12faabee716fa2dd31484700484ec1737cc8e772d3723feb66fb5f2bd14c394b` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/12faabee716fa2dd31484700484ec1737cc8e772d3723feb66fb5f2bd14c394b` |
| `WinCore.SensorSetup.exe` | `bc621e80dbe0c01e7d2fd931a1a01f9650ae27d0b58dbedddc24336f0e1c85b0` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/bc621e80dbe0c01e7d2fd931a1a01f9650ae27d0b58dbedddc24336f0e1c85b0` |
| `WinCore.SensorClient.dll` | `a1d8fd570f4d9e2d95f67d2d06ad4733bfb497a6d006a53f15189c7117ea8725` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/a1d8fd570f4d9e2d95f67d2d06ad4733bfb497a6d006a53f15189c7117ea8725` |
| `WinCore.SensorContracts.dll` | `62bb9c5d3f5974507542a718e6f8421c8fc726a64dab2528c888d3cb1d7a791e` | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/62bb9c5d3f5974507542a718e6f8421c8fc726a64dab2528c888d3cb1d7a791e` |
| `Recovery/WinCoreManager.Recover.exe` | `0e2a6ee2070e6a8510a0b79f5d7192b2954e77d1583aa8b8001772ebb72a9a71` (idêntico ao atualizador) | 2026-12-14 | Sem análise (Item not found) | `https://www.virustotal.com/gui/file/0e2a6ee2070e6a8510a0b79f5d7192b2954e77d1583aa8b8001772ebb72a9a71` |

Arquivos que precisariam de upload para gerar análise (todos pendentes de autorização específica do proprietário): instalador EXE, ZIP portátil, `WinCoreManager.exe`, `WinCoreManager.dll`, `WinCoreManager.Update.exe`, `WinCore.SensorHost.exe`, `WinCore.SensorSetup.exe`, `WinCore.SensorClient.dll` e `WinCore.SensorContracts.dll` (`WinCoreManager.Recover.exe` tem o mesmo SHA-256 do atualizador). Nenhuma chave, configuração pessoal, log privado ou binário não publicado foi enviado. O VirusTotal não certifica segurança nem garante ausência de detecções.

## 5. Site institucional

Repositório `rsehenth/site-wincoremanager`, projeto local `D:\Testes\Projects\site-WinCoreManager`, branch `main`. As alterações estão no **commit local `2ffef0f1aa678d134e862818aa2500d1487162b0`** (`feat: update website for WinCore Manager 1.0.1 and fix production indexation`), **sem push e sem deploy**.

### Conteúdo 1.0.1

- Snapshot `src/data/releases.snapshot.json` sincronizado via `npm run releases:sync`: 24 releases válidas, estável recomendada `1.0.1`, com o manifesto verificado da 1.0.0 preservado.
- Versão atual, download oficial, changelog e novidades continuam vindo da integração existente com as releases do GitHub (no Cloudflare Pages, `RELEASES_BUILD_SOURCE=snapshot`).
- Recursos e Documentação atualizados nos três idiomas (PT-BR, EN-US, ES) para a 1.0.1: diagnósticos de tentativas com falha em Atualizações; janela Revisar seleção rolável; distinção entre condição SMART e vida útil restante; RAM total em tempo real e seta de detalhes no Monitor de Processos; mensagem completa do histórico vazio na Central de Apps. As capturas seguem sendo as oficiais da 1.0.0 e o site informa que a 1.0.1 mantém a mesma interface.
- Links de suporte e comunidade adicionados em Sobre, FAQ, Documentação e `llms.txt`: `SUPPORT.md`, `ROADMAP.md`, GitHub Discussions, `CODE_OF_CONDUCT.md`, `SECURITY.md` e `CODE_SIGNING.md`.
- Nenhuma menção a instalação pelo WinGet foi adicionada.
- Correção de regressão na sincronização: o manifesto já validado de releases históricas agora é preservado quando o asset do manifesto não mudou (teste de regressão incluído).

### Indexação e SEO

- `src/config/site.ts`: produção no Cloudflare Pages (`CF_PAGES=1`), branch de produção e `SITE_URL` HTTPS válido tornam o build indexável sem depender de `SITE_INDEXABLE`.
- Previews, builds locais e builds sem domínio continuam recebendo `X-Robots-Tag: noindex` global no `_headers` gerado pelo próprio build. A 404 mantém `meta robots noindex`.
- Removida a regra de host `https://:version.:project.pages.dev/*` de `public/_headers` (o `_headers` do Cloudflare Pages opera por caminho; a proteção de preview é feita pelo cabeçalho gerado no build).
- Preservados canonical autorreferente, hreflang (`pt-BR`, `en-US`, `es`, `x-default`), Open Graph, JSON-LD, `robots.txt` com sitemap em produção, `sitemap.xml` com 24 URLs, `llms.txt` com `Base URL` oficial e os cabeçalhos de segurança (CSP com 24 hashes, HSTS, X-Content-Type-Options, X-Frame-Options, Referrer-Policy, Permissions-Policy).

### Testes e validações

| Verificação | Resultado |
| --- | --- |
| `npm run build` | 25 páginas geradas, 0 erros |
| `npm run check` | 0 erros, 0 avisos, 1 hint pré-existente em `scripts/audit/header.mjs` |
| `npm test` | **176/176** aprovados |
| Build de produção real (`SITE_URL=https://wincoremanager.pages.dev`, `CF_PAGES=1`, `CF_PAGES_BRANCH=main`, `RELEASES_BUILD_SOURCE=snapshot`) | sem `X-Robots-Tag`; `robots.txt` com `Sitemap`; `sitemap.xml` com 24 URLs; `llms.txt` com `Base URL` oficial; canonical, hreflang, `og:url`, JSON-LD e `softwareVersion` presentes |
| `npm run audit:seo` nesse build de produção | 0 críticos, 0 altos, 0 médios, 0 baixos, 1 informativo (`seo-clean`) |
| `git diff --check` | Limpo |

Pendente de autorização: push do commit local, deploy no Cloudflare Pages (a correção da indexação só passa a valer no domínio após o deploy) e decisão sobre a variável legada `SITE_INDEXABLE=0` no painel (não consultada pelo código atual).

## 6. Limpeza de branches

Inventário atualizado contra `origin/main` `12438c2c372f899ee7cf011e13cf9d6421b77c4e`. **Nenhuma branch foi excluída.** A branch `main` é protegida por ruleset do repositório (`ruleset_id=28602118`: exclusão, non-fast-forward, pull request e check obrigatório `build-test`); não foi encontrada proteção clássica separada. Tags e releases históricas permanecem intactas.

### Candidatas locais à exclusão (integradas e sem worktree registrada)

| Branch | SHA | Justificativa |
| --- | --- | --- |
| `feature/rc19-ux-refinements` | `0b26e0afed45365a600dce687c7039625f1d618b` | Ancestral de `origin/main`; sem worktree; remota correspondente também integrada. |
| `feature/rc20-improvements` | `c79260d5483a560cf6423b225a1f51936c801a98` | Ancestral de `origin/main`; sem worktree. |
| `feature/rc21-performance-improvements` | `c1c3e9725adb7e5a337af7d6d4dc28a9697cac6a` | Ancestral de `origin/main`; sem worktree; remota correspondente integrada. |
| `feature/windows-event-monitor` | `5edad0f13ccc9ec87a933df5142d4bb4d46c3ccc` | Ancestral de `origin/main`; sem worktree; remota `1ff29905` também ancestral. |
| `fix/icones-aplicativos-instalados` | `8e501d8ef71a95bbd31dcc8ef6fe17218de3bfb6` | Ancestral de `origin/main`; sem worktree; remota `27da9242` também ancestral. |
| `fix/rc18-windows-apps-uninstaller` | `8305be0572877428621b44d67c56656ceaa0cfba` | Ancestral de `origin/main`; sem worktree; remota igual. |
| `release/prepare-1.0.0-rc.17` | `1ae79893fe0741ffb42880ed6db8a61da0bdb0ba` | Ancestral de `origin/main`; sem worktree; remota igual. |
| `release/prepare-1.0.0-rc.18` | `48e975953922e214f2d8c09489b03d57d540f959` | Ancestral de `origin/main`; sem worktree; remota igual. |
| `release/v1.0.0-rc.13` | `15d5309410922331cd43a2d1b8d72d7d628a7cd6` | Ancestral de `origin/main`; sem worktree; sem remota. |

### Candidatas remotas à exclusão (`origin`, ancestrais de `origin/main` e sem worktree ativa)

| Branch remota | SHA | Justificativa |
| --- | --- | --- |
| `origin/feature/rc19-ux-refinements` | `0b26e0afed45365a600dce687c7039625f1d618b` | Integrada, ancestral de `origin/main`. |
| `origin/feature/rc20-improvements` | `c79260d5483a560cf6423b225a1f51936c801a98` | Integrada, ancestral de `origin/main`. |
| `origin/feature/rc21-performance-improvements` | `c1c3e9725adb7e5a337af7d6d4dc28a9697cac6a` | Integrada, ancestral de `origin/main`. |
| `origin/feature/windows-event-monitor` | `1ff299059456291bf765c1d5903ad923b6518adf` | Integrada, ancestral de `origin/main`. |
| `origin/fix/icones-aplicativos-instalados` | `27da92428bc50a08e6bf67e9b3e5fb18e3080944` | Integrada, ancestral de `origin/main`. |
| `origin/fix/rc18-windows-apps-uninstaller` | `8305be0572877428621b44d67c56656ceaa0cfba` | Integrada, ancestral de `origin/main`. |
| `origin/release/prepare-1.0.0-rc.17` | `1ae79893fe0741ffb42880ed6db8a61da0bdb0ba` | Integrada, ancestral de `origin/main`. |
| `origin/release/prepare-1.0.0-rc.18` | `48e975953922e214f2d8c09489b03d57d540f959` | Integrada, ancestral de `origin/main`. |
| `origin/docs/fix-p256-provisioning-procedure` | `ec07dde55f2d925ece6dcba53a8f65fcacf2963c` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/feat/official-release-menu` | `3084b79d7c12bd3071577de734156e780ef0b0e6` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/fix/release-gate-ci-evidence` | `79e8855c99ea9823a5edbf6e180a1b10ba8b4b9d` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/fix/wincore-pre-release-p256` | `5d48138d803ec95fee67f56a346f03522a3051f4` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/integration/wincore-p256-visual-final` | `229861fd6c736fb3b5685e7ff4be5d542f55f1f2` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/release/prepare-1.0.0-rc.15` | `73ec99b56c299daf5b0a1d8b1a1fb498d718ec4c` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/ui/catalogo-discos` | `def021c9d75dec8ca687feb86ad3ae4d7026927c` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |
| `origin/ui/rc18-remover-discos-manutencao` | `e5865f67f42aeec38805974f85f89c2c18042725` | Integrada, ancestral de `origin/main`; sem branch local/worktree. |

### Preservadas (não candidatas nesta etapa)

- `main` (regra de proteção/ruleset), `origin/main`, tags e releases históricas.
- `claude/trusting-torvalds-01cc74` (`52cdea86`, 1 commit exclusivo `cherry+`, worktree ativa) — preservação explícita.
- Branches com worktree registrada/ativa: `feature/stable-1.0.1` (este worktree), `feature/stable-1.0.0`, `feature/rc22-improvements`, `feat/background-apps-tweaks`, `feature/post-rc22-improvements`, `feature/post-rc23-improvements`, `feature/post-rc24-improvements`, `feature/post-rc24-etapa2d`, `feature/post-rc25-improvements`, `feature/post-rc26-improvements`, `chore/license-organization`, `feature/app-center-expansion`, `feature/rc18-privacy-services`, `feature/wincore-benchmark`, `fix/dfc01-dfc02`, `fix/dfc02-investigation`, `fix/p1-priority-corrections`, `fix/rc17-functional`, `fix/splash-min-wait`, `fix/winget-flaky-tests`, `integration/rc17-consolidated`, `release/rc22`, `release/rc23`, `release/rc24`, `release/rc25`, `release/rc26`, `release/prepare-1.0.0-rc.16`, `ui/rc17-refinement` e `worktree/pre-release-p256` — inclui `fix/winget-flaky-tests` (patch equivalente integrado, mas com worktree ativa) e as worktrees registradas em caminhos de backup.
- Branches com commits não integrados, além de `claude/trusting-torvalds-01cc74`: `feature/post-rc22-improvements` (50 exclusivos), `feature/post-rc23-improvements` (30), `feature/post-rc24-etapa2d` (16), `feature/post-rc24-improvements` (23), `feature/post-rc25-improvements` (11), `feature/rc22-improvements` (97), `planning/post-rc24-etapa2d` (11), `feat/background-apps-tweaks` (local reescrito, `cherry-` 3 equivalentes, worktree ativa).

## 7. Atualização documental

- `ROADMAP.md`: versão atual `v1.0.1`, melhorias da 1.0.1, capacidades herdadas da 1.0.0, status de WinGet/VirusTotal/site/comunidade/assinatura e objetivos futuros (Authenticode/SignPath sem previsão).
- `docs/stable-1.0.1-roadmap.md` e `docs/stable-1.0.1-backlog.md`: estados das etapas atualizados, registro da publicação 1.0.1, configuração GitHub, PR WinGet, VirusTotal, site e pendências separadas.
- `docs/README.md`: release atual, notas da 1.0.1 e links para os relatórios das etapas.
- Contrato dos oito artefatos oficiais, tag `v1.0.1` e binários publicados inalterados. SignPath e Authenticode mantidos apenas como objetivos futuros, sem nova investigação de elegibilidade.

## 8. Commits locais e evidências

- **Worktree `stable-1.0.1`** (base `origin/main` `12438c2c372f899ee7cf011e13cf9d6421b77c4e`):
  - `bb3b146cad3d11605c20248dce7220edcd4b8f68` — `chore(winget): fill official 1.0.1 metadata in br.WinCoreManager manifests`.
  - Commit de documentação contendo este relatório, roadmap, backlog e índice (hash não autocitado no relatório).
- **Site `rsehenth/site-wincoremanager`** (branch `main`, local, não enviado):
  - `2ffef0f1aa678d134e862818aa2500d1487162b0` — `feat: update website for WinCore Manager 1.0.1 and fix production indexation` (17 arquivos; commit local).
- **Evidências** em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa08B`: `release/` (oito artefatos, `public-spki.txt`), `release-view.json`, `binary-hashes.json`, `site-releases-sync.json`, `site-audit-seo/`, `branch-inventory-local.json`, `branch-inventory-remote.json`, `submit-winget-pr.ps1`.

## 9. Pendências, bloqueios e limites

### Concluído nesta etapa
- Verificação da release pública, tag, SHA, CI e oito artefatos (hashes e assinaturas).
- Configuração GitHub de descrição, website, 17 topics e Discussions.
- Manifestos WinGet 1.0.1 preenchidos, validados e PR `#506295` submetido via fork.
- Consulta VirusTotal dos hashes oficiais (todos sem análise; nenhum upload).
- Site atualizado localmente para 1.0.1, política de indexação corrigida, testes/build/check/auditoria SEO aprovados e commit local criado.
- Inventário atualizado de branches e atualização documental.

### Pendências que dependem de autorização do proprietário
1. Autorizar push dos commits locais do worktree `stable-1.0.1` (manifestos WinGet `bb3b146c...` e documentação `febfa676...`/`5f67cbfd...`) ao repositório oficial; nada foi enviado ao `origin`.
2. Autorizar push do commit local do site (`2ffef0f1...`) e o deploy no Cloudflare Pages; a indexação do domínio oficial só passa a valer após esse deploy (o domínio ainda está no estado anterior até então).
3. Decidir sobre a variável legada `SITE_INDEXABLE=0` no painel do Cloudflare Pages (não é mais consultada pelo código; pode ser removida ou mantida sem efeito).
4. Autorizar a exclusão das branches candidatas listadas na seção 6 (nenhuma exclusão foi executada).
5. Autorizar upload específico dos arquivos oficiais ao VirusTotal, caso deseje gerar análises; nenhum arquivo foi enviado.

### Bloqueadas por terceiros ou ação pessoal
- **WinGet:** assinatura do CLA pelo proprietário (`@microsoft-github-policy-service agree`), conclusão das verificações `08`–`10` e revisão do PR `#506295` pelo catálogo. O pacote não está aprovado nem disponível; não anunciar instalação pelo WinGet.
- **GitHub Discussions:** criação manual da categoria `Feedback` na interface web (API pública sem mutação de categorias). As categorias padrão `Announcements`, `General`, `Ideas`, `Q&A` e `Polls`/`Show and tell` já estão ativas.
- **Authenticode/SignPath:** permanecem no backlog futuro; dependem de elegibilidade e aprovação externas e não foram retomados.

### Limitações e restrições preservadas
- Nenhuma funcionalidade do WinCore Manager foi modificada; nenhuma nova auditoria de aplicativo ou suíte integral foi executada (alterações restritas a manifestos, documentação e site).
- Nenhuma chave privada foi acessada; nenhum binário, tag ou assinatura foi substituído; a tag `v1.0.1` e os oito artefatos oficiais permanecem imutáveis.
- O VirusTotal não foi consultado por API autenticada (sem chave no ambiente); os resultados são da consulta pública por SHA-256 e não constituem certificação.
- O resultado do pipeline do WinGet pode avançar após o fechamento; o estado registrado é o observado durante a execução.
