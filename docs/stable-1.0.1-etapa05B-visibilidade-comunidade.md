# WinCore Manager 1.0.1 — Etapa 05B — Visibilidade, comunidade, SEO e organização pública

Trabalho executado exclusivamente na branch `feature/stable-1.0.1`, na worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.1`, a partir do HEAD aprovado da Etapa 05 (`f1478b14eec022d7a80a02308a8806dd7f6566c1`), com evidências locais em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa05B`. Nenhuma funcionalidade de produção, configuração remota no GitHub, branch ou site institucional foi alterada nesta etapa.

## 1. Estado inicial da apresentação pública

Consulta realizada via `gh repo view rsehenth/WinCore-Manager`, `gh release view` e `gh run list --branch main`:

- **Descrição atual no GitHub:** `"Supervised Windows maintenance utility: WinGet app updates, uninstaller, startup, cleanup, tweaks and hardware info. C#, WPF, .NET 10."`
- **Website (About):** ausente (`homepage: null`).
- **Topics:** nenhum cadastrado (`[]`).
- **GitHub Discussions:** desativado (`has_discussions: false`, nenhuma categoria criada).
- **Licença detectada pelo GitHub:** `GPL-3.0` (`LICENSE` é GNU GPL v3.0).
- **Última release oficial:** `v1.0.0` (`WinCore Manager 1.0.0`, publicada em `2026-12-13T23:09:49Z`).
- **CI em `main`:** último workflow `CI` no commit `90175d83440b0238fa0f953ba3f30f92482d9473` concluído com `success`.
- **Site oficial (`https://wincoremanager.pages.dev/`):** acessível (`HTTP/1.1 200 OK`), título `"WinCore Manager — Manutenção, diagnóstico e controle do Windows"`, apontando para `https://github.com/rsehenth/WinCore-Manager`, `softwareVersion: 1.0.0` e licença GPL-3.0. Observação relevante para sincronização futura: a resposta atual inclui o cabeçalho `x-robots-tag: noindex`.
- **Screenshot desatualizada:** `docs/assets/screenshots/en/space-analysis.webp` mostrava uma compilação anterior (`549.76 GB`, `73.4%`, `Partial scan coverage`) e estava sinalizada nos READMEs como `earlier build` / `versão anterior`.

## 2. Modernização dos READMEs, badges e SEO

Atualizados [README.md](../README.md) (EN-US) e [docs/README.pt-BR.md](README.pt-BR.md) (PT-BR) mantendo todas as informações técnicas verificáveis, a galeria completa de 32 capturas e transparência de limitações:

- **Cabeçalho:** banner oficial, logotipo com texto alternativo completo (`WinCore Manager`), nome completo do produto, descrição objetiva, seletor de idioma preservado e barra de links prioritários (Download oficial em `releases/latest`, Website, Documentação, Segurança, Changelog, Roadmap público, Reportar problema e Contribuir).
- **Badges preparados (sem promessas indevidas):**
  - Última release dinâmica: `img.shields.io/github/v/release/rsehenth/WinCore-Manager` → `releases/latest` (exibe `v1.0.0`, sem mencionar `1.0.1` como publicada).
  - Estado dinâmico do CI na branch `main`: `github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml/badge.svg?branch=main`.
  - Licença `GPL-3.0` (conferida em `LICENSE`), `.NET 10` (`global.json`), plataforma `Windows 10 | 11 (x64)` e idiomas **da interface do aplicativo** (`EN | PT-BR | ES`), distinguidos claramente dos idiomas dos READMEs (`EN` e `PT-BR`).
  - Omitidos badges de stars, forks, downloads, Authenticode, WinGet ou selos de verificação externa.
- **Reorganização e SEO natural:** priorização na ordem Apresentação → Download/Instalação → Funcionalidades → Capturas → Segurança/Transparência → Requisitos → Documentação/Compilação → Comunidade → Contribuições → Licença; uso consistente de **WinCore Manager** nos títulos e `alt` das 32 capturas; distinção transparente entre evidências públicas do repositório (CI, testes e auditorias) e relatos informais do mantenedor sobre testes externos.

## 3. Templates de comunidade, governança e roadmap público

- [`.github/ISSUE_TEMPLATE/bug_report.yml`](../.github/ISSUE_TEMPLATE/bug_report.yml): formulário estruturado solicitando versão do WinCore Manager, versão/build do Windows, tipo de distribuição, módulo afetado, descrição, passos, esperado vs. observado, logs opcionais revisados e checkbox obrigatório confirmando remoção de credenciais, tokens, chaves privadas, números de série, dados pessoais e caminhos pessoais sensíveis.
- [`.github/ISSUE_TEMPLATE/feature_request.yml`](../.github/ISSUE_TEMPLATE/feature_request.yml): problema, proposta, benefício esperado e alternativas consideradas, deixando claro que a sugestão não garante implementação.
- [`.github/ISSUE_TEMPLATE/config.yml`](../.github/ISSUE_TEMPLATE/config.yml): desabilita issues em branco e direciona vulnerabilidades para [GitHub Private Vulnerability Reporting](https://github.com/rsehenth/WinCore-Manager/security/advisories/new), dúvidas para [SUPPORT.md](../SUPPORT.md) e planejamento para [ROADMAP.md](../ROADMAP.md).
- [`.github/PULL_REQUEST_TEMPLATE.md`](../.github/PULL_REQUEST_TEMPLATE.md): checklist compacto de descrição, issue relacionada, testes com fixtures, sincronização dos três catálogos de localização (`Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`), segurança, compatibilidade e capturas sintéticas.
- [`CONTRIBUTING.md`](../CONTRIBUTING.md): atualizado para incluir os três catálogos de localização, link ao template de PR e links para [`CODE_OF_CONDUCT.md`](../CODE_OF_CONDUCT.md), [`SUPPORT.md`](../SUPPORT.md), [`ROADMAP.md`](../ROADMAP.md) e [`SECURITY.md`](../SECURITY.md).
- [`CODE_OF_CONDUCT.md`](../CODE_OF_CONDUCT.md): baseado no Contributor Covenant v2.1, utilizando os canais existentes no GitHub sem inventar endereços de e-mail.
- [`SUPPORT.md`](../SUPPORT.md): guia de suporte, links de documentação, busca prévia em issues e alerta de segurança.
- [`SECURITY.md`](../SECURITY.md): preservado o canal privado oficial do GitHub (`Security → Report a vulnerability`), com link direto para `security/advisories/new`.
- [`ROADMAP.md`](../ROADMAP.md): roadmap público voltado aos usuários separando `v1.0.0` (atual), `1.0.1` (em desenvolvimento, com as melhorias das Etapas 01–05 e 05B) e objetivos futuros (`br.WinCoreManager` explicitamente marcado como ainda indisponível no WinGet, e assinatura Authenticode condicionada à elegibilidade e aprovação de terceiros, sem promessas de prazo).

## 4. Organização da documentação e recomendações

Criado o índice [`docs/README.md`](README.md) classificando documentação de usuários, segurança/licenciamento, comunidade, especificações técnicas/design, notas de release (`docs/releases/`) e registros históricos de etapas (`post-rc26-*.md`, `stable-1.0.0-*.md`, `stable-1.0.1-*.md`), mantendo intactos os caminhos referenciados por scripts PowerShell, `Release-WinCore.cmd`, testes (`LocalizationTests`, `ThemeTests`, `BenchmarkUxTests`, `AppCenterLocalLogoAssetsTests`) e `tasks/RECUPERACAO-RECOVERY.md`.

### Achados de documentação e site

- **Sem exposição de segredos:** a varredura em `docs/`, `tasks/`, `README.md`, `CONTRIBUTING.md` e `SECURITY.md` não encontrou tokens, chaves privadas ou e-mails pessoais.
- **Caminhos locais em registros históricos:** relatórios históricos das etapas (`docs/post-rc26-*.md`, `docs/stable-1.0.0-*.md`, `docs/stable-1.0.1-*.md`) mencionam caminhos locais de laboratório em `D:\Testes\...`; além disso, `docs/post-rc26-etapa03.md` e `docs/post-rc26-etapa07.md` registram o caminho de perfil Windows local (`C:\Users\<usuário>\AppData\Local\Temp\...`) em notas de limpeza de diretórios temporários. Fica registrado para decisão do proprietário se deseja sanitizar esse nome de usuário local em uma rodada futura dedicada, preservando a integridade histórica.
- **Sincronização futura do site (`https://wincoremanager.pages.dev/`):** após a publicação da `1.0.1`, atualizar a versão exibida (`softwareVersion` e notas de download), sincronizar o link/menção ao `ROADMAP.md` e `SUPPORT.md` e avaliar a remoção do cabeçalho HTTP `x-robots-tag: noindex` caso o site oficial já deva ser indexado por mecanismos de busca.

## 5. Screenshot atualizada de Análise Avançada de Espaço

Gerada nova captura real da janela compilada `DiskSpaceWindow` via `VisualHarness --disk-space 1 --rc20-disk-space 1 --language en-US --theme Dark --disk-width 1280 --disk-height 820`, utilizando exclusivamente dados sintéticos (`C: — Fixture`, `512 GB / 316 GB / 196 GB`, pastas fictícias `Users`, `Games`, `Windows`, `Program Files`, `Archive`, `ProgramData`). A imagem foi convertida para WebP (`quality 88`, `1264×781`, igual ao padrão da galeria) em [`docs/assets/screenshots/en/space-analysis.webp`](assets/screenshots/en/space-analysis.webp), inspecionada visualmente e a observação de versão anterior foi removida de ambos os READMEs. Nenhuma funcionalidade do aplicativo foi modificada.

## 6. Inventário de branches locais e remotas

Verificação executada com `git merge-base --is-ancestor`, `git rev-list` e `git cherry` em relação a `origin/main` (`90175d8`). **Nenhuma branch foi excluída nesta etapa.**

| Branch (escopo) | SHA curto | Situação vs. `origin/main` | Classificação | Ação sugerida (somente após autorização) |
| --- | --- | --- | --- | --- |
| `main` (local) / `origin/main` | `61d64ce` / `90175d8` | `main` local 213 atrás de `origin/main` | **Preservar (Ativa)** | Fast-forward do `main` local (`git merge --ff-only origin/main`). |
| `feature/stable-1.0.1` (local) | `f1478b1`+ | 11+ à frente, 0 atrás | **Preservar (Ativa)** | Branch ativa da versão 1.0.1. |
| `claude/trusting-torvalds-01cc74` (local) | `52cdea8` | 1 à frente, 142 atrás, `cherry=1` | **Commits ainda não integrados** | Contém `test: stop one stuck WPF test from failing every test after it` (`WpfTestThreadTests.cs`). **Não excluir** antes de avaliar integração na Etapa 05C. |
| `feat/background-apps-tweaks` (local) / `origin/feat/background-apps-tweaks` | `5d5c5c8` / `c39083b` | Remota ancestral (`anc=True`); local reescrita (`cherry=0`) | **Integrada / Histórica** | Acompanha remoção de background apps feita depois; excluir somente após confirmar que não há referência necessária. |
| `fix/winget-flaky-tests` (local) | `b083141` | `anc=False`, 1 à frente, `cherry=0` | **Equivalente integrada (patch já em `main`)** | Candidata à remoção após desacoplar worktree `D:\Testes\Worktrees\WinCoreManager\winget-flaky`. |
| `feature/rc22-improvements`, `feature/post-rc22-improvements`, `feature/post-rc23-improvements`, `feature/post-rc24-etapa2d`, `planning/post-rc24-etapa2d`, `feature/post-rc24-improvements`, `feature/post-rc25-improvements` (locais) | vários | `anc=False` por squash/consolidação em `release/rc22`..`rc26` | **Referência histórica (pré-squash)** | Manter ou arquivar apenas se os logs históricos pré-squash não precisarem de branch local; comparar antes de remover worktrees associadas. |
| `feature/stable-1.0.0` (local + `origin`) | `b376331` | Ancestral de `origin/main` (1 atrás) | **Integrada e potencialmente removível** | Pode ser removida após encerramento da v1.0.0, se desejado. |
| `release/prepare-1.0.0-rc.15..18`, `release/rc22..26`, `release/v1.0.0-rc.13` (locais + `origin`) | vários | Ancestrais de `origin/main` | **Referência histórica de releases / integradas** | Manter tags `v1.0.0*`; branches `release/*` podem ser limpas apenas se o proprietário optar por enxugar referências. |
| `chore/license-organization`, `feature/app-center-expansion`, `feature/post-rc26-improvements`, `feature/rc18-privacy-services`, `feature/rc19-ux-refinements`, `feature/rc20-improvements`, `feature/rc21-performance-improvements`, `feature/wincore-benchmark`, `feature/windows-event-monitor`, `fix/dfc01-dfc02`, `fix/dfc02-investigation`, `fix/icones-aplicativos-instalados`, `fix/p1-priority-corrections`, `fix/rc17-functional`, `fix/rc18-windows-apps-uninstaller`, `fix/release-gate-ci-evidence`, `fix/splash-min-wait`, `fix/wincore-pre-release-p256`, `integration/rc17-consolidated`, `integration/wincore-p256-visual-final`, `docs/fix-p256-provisioning-procedure`, `feat/official-release-menu`, `ui/catalogo-discos`, `ui/rc18-remover-discos-manutencao`, `worktree/pre-release-p256` | vários | Ancestrais diretas de `origin/main` (`anc=True`, `cherry=0`) | **Integradas e potencialmente removíveis** | Podem ser removidas localmente/remotamente após remoção das worktrees antigas associadas, mediante autorização do proprietário. |

Comandos de exemplo para limpeza futura (executar **somente** após autorização explícita do proprietário e após verificar/remover as worktrees antigas associadas):

```powershell
# Exemplo para branches remotas totalmente ancestrais de origin/main já integradas:
git push origin --delete chore/license-organization feature/app-center-expansion feature/post-rc26-improvements feature/rc18-privacy-services feature/rc19-ux-refinements feature/rc20-improvements feature/rc21-performance-improvements feature/wincore-benchmark feature/windows-event-monitor fix/dfc01-dfc02 fix/icones-aplicativos-instalados fix/rc18-windows-apps-uninstaller fix/release-gate-ci-evidence fix/wincore-pre-release-p256 integration/rc17-consolidated integration/wincore-p256-visual-final docs/fix-p256-provisioning-procedure feat/official-release-menu ui/catalogo-discos ui/rc18-remover-discos-manutencao
```

## 7. Configurações remotas pendentes de autorização

Nenhuma alteração remota foi executada nesta etapa. Abaixo estão os comandos exatos para aplicar após autorização do proprietário:

### About, Website e Topics

```powershell
# 1. Atualizar descrição e website oficial (verificado acessível em HTTP 200)
gh repo edit rsehenth/WinCore-Manager `
  --description "WinCore Manager — Free and open-source Windows maintenance, diagnostics, hardware monitoring, application updates and advanced uninstallation tool." `
  --homepage "https://wincoremanager.pages.dev/"

# 2. Cadastrar topics validados (17 topics, todos compatíveis com as regras do GitHub e funcionalidades reais)
gh repo edit rsehenth/WinCore-Manager `
  --add-topic windows `
  --add-topic windows-11 `
  --add-topic windows-10 `
  --add-topic windows-utilities `
  --add-topic system-maintenance `
  --add-topic system-optimization `
  --add-topic hardware-monitoring `
  --add-topic system-diagnostics `
  --add-topic winget `
  --add-topic uninstaller `
  --add-topic benchmark `
  --add-topic smart-monitoring `
  --add-topic open-source `
  --add-topic csharp `
  --add-topic dotnet `
  --add-topic wpf `
  --add-topic wincore-manager
```

### GitHub Discussions

```powershell
# Habilitar GitHub Discussions no repositório
gh repo edit rsehenth/WinCore-Manager --enable-discussions
```

Ao habilitar o Discussions pela primeira vez, o GitHub cria as categorias padrão (`Announcements`, `General`, `Ideas`, `Q&A`, `Show and tell` / `Polls`). Como a API pública do GitHub ainda não expõe mutação para criar ou renomear categorias customizadas de Discussions, após executar `--enable-discussions` acesse **Settings → Discussions** (ou a aba **Discussions → Categories** na UI web do GitHub) para conferir `Announcements`, `Ideas`, `Q&A`, `General` e adicionar/renomear a categoria `Feedback` (sem criar discussões artificiais).

## 8. Validações executadas e Graphify

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Validação YAML dos templates (`.github/ISSUE_TEMPLATE/*.yml`) | 3/3 válidos com `PyYAML` (`bug_report.yml`, `feature_request.yml`, `config.yml`) | `validacao-links-yaml.log` |
| Links relativos e âncoras Markdown (`README.md`, `docs/README.pt-BR.md`, `docs/README.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, `SUPPORT.md`, `SECURITY.md`, `ROADMAP.md`, `.github/PULL_REQUEST_TEMPLATE.md`) | 278/278 links e âncoras resolvidos sem quebras | `validacao-links-yaml.log` |
| Capturas nos READMEs EN/PT | 32/32 `.webp` presentes e referenciados em ambos os READMEs; nota de versão antiga removida | `validacao-links-yaml.log` |
| Links públicos prioritários e badges dinâmicos | 8/8 responderam `HTTP 200` (site, `releases/latest`, badge CI `main`, badge release, issues, advisories, PawnIO, WinGet docs) | `validacao-links-yaml.log` |
| `git diff --check` | Limpo (0 erros de espaços/conflitos) | saída de comando |
| `VisualHarness.csproj` (Release `-warnaserror` para captura de `space-analysis.webp`) | 0 erros, 0 avisos; imagem `1264×781` WebP inspecionada visualmente | `visual/space-analysis-1280x820.png`, `visual/space-analysis.webp` |
| Graphify (`graphify update .`) | Atualizado com 22.464 nós, 73.031 arestas e 668 comunidades | `graphify.log` |

## 9. Limitações

- Configurações remotas do GitHub (`About`, `homepage`, `topics`, `Discussions`) e limpeza de branches não foram aplicadas remotamente por restrição de escopo (aguardam autorização).
- Categorias do GitHub Discussions dependem de ativação e ajuste final na interface web do GitHub após habilitar o recurso.
- Nenhuma suíte de testes de código de produção foi reexecutada porque nenhum arquivo de `src/` ou `tests/` foi alterado (apenas documentação, templates e captura `VisualHarness` com `--disk-space 1 --rc20-disk-space 1` sobre a build Release sem alterações em `VisualHarness`).

## 10. Arquivos modificados e commits locais

- `README.md`, `docs/README.pt-BR.md`, `docs/README.md`
- `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, `SUPPORT.md`, `SECURITY.md`, `ROADMAP.md`
- `.github/ISSUE_TEMPLATE/bug_report.yml`, `.github/ISSUE_TEMPLATE/feature_request.yml`, `.github/ISSUE_TEMPLATE/config.yml`, `.github/PULL_REQUEST_TEMPLATE.md`
- `docs/assets/screenshots/en/space-analysis.webp`
- `docs/stable-1.0.1-roadmap.md`, `docs/stable-1.0.1-backlog.md`, `docs/stable-1.0.1-etapa05B-visibilidade-comunidade.md`

Os commits locais organizados por finalidade, o hash completo do HEAD e o registro de limpeza constam em `commits-locais.txt`, `head.txt`, `arquivos-modificados.txt` e `limpeza.txt` em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa05B`.

Próxima atividade: **Etapa 05C — Segurança, confiança, SignPath, WinGet e estabilidade do CI**, com GPT 6.2 Sol — High.
