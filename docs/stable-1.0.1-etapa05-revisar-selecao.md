# WinCore Manager 1.0.1 — Etapa 05 — Redesign da janela Revisar seleção

A baseline oficial continua sendo `90175d83440b0238fa0f953ba3f30f92482d9473` e o HEAD aprovado anterior das Etapas 03 e 04 era `0b68b0a5c4d27a72038507dffd5cdcaa34333cc0`. O trabalho foi executado exclusivamente na branch `feature/stable-1.0.1`, na worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.1`, com evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa05`.

## Problema anterior

Ao clicar em **Revisar seleção** na página Atualizações, `UpdatesViewModel.ShowBatchReview` formatava todos os pacotes selecionados em uma única string com `UpdateOperation.ReviewPackage` (`{0} ({1} · {2})\n{3} → {4}\n`) e delegava ao `LocalizedDialog.Confirm` genérico (500 × 420 DIP). Isso misturava `(winget)` ao identificador, não destacava o nome do aplicativo nem a nova versão, não tinha separadores estruturados e não oferecia a hierarquia visual nem o dimensionamento dedicado da revisão.

## Alterações realizadas

### ViewModel (`UpdateBatchReviewViewModel` e `UpdateBatchReviewItem`)

- Recebe diretamente a lista imutável `IReadOnlyList<WinGetPackage>` selecionada por `UpdatesViewModel.UpdateSelectedAsync` (ou `ResumeUpdatesAsync`), preservando 1:1 os pacotes e sua ordem exata de execução.
- Expõe `SelectedCount`, `Title` localizado via `UpdateOperation.ReviewTitle` (`Revisar atualizações ({0})`, `Review updates ({0})`, `Revisar actualizaciones ({0})`), `ShowNumbers` (`packages.Count > 1`) e `Items`.
- Para cada item (`UpdateBatchReviewItem`):
  - `NumberText`: `"{Number}."` quando há múltiplas atualizações e `string.Empty` quando há apenas uma.
  - `Name` e `Id`: dados reais do pacote, sem exibir `(winget)` nem concatenar procedência na UI.
  - `InstalledVersion` e `AvailableVersion`: reutilizam `UpdateItemRow.IsUnverifiedVersion` e exibem `UpdatesList.UnknownVersion` no idioma ativo (`Desconhecida`, `Unknown`, `Desconocido`) quando desconhecidas.
  - `ShowSeparator`: `true` apenas entre itens (`!IsLast`), garantindo ausência de linha após o último item.

### Interface (`UpdateBatchReviewWindow.xaml` e code-behind)

- **Cabeçalho:** exibe o título com a quantidade de aplicativos selecionados (`Revisar atualizações (N)`) em `FontDisplay`, 20 DIP SemiBold, com linha divisória discreta (`GridLineBrush`).
- **Lista estruturada:** `ItemsControl` com `DataTemplate` dedicado e `Grid.IsSharedSizeScope="True"` dentro de `ScrollViewer` (`VerticalScrollBarVisibility="Auto"`, `HorizontalScrollBarVisibility="Disabled"`):
  - **Primeira linha:** número sequencial à esquerda (recolhido quando há apenas 1 item) e `TextBlock` com `TextWrapping="Wrap"` exibindo **Nome amigável** (`FontWeight="Bold"`, `TextPrimaryBrush`) seguido de ` (Identificador)` (`FontWeight="Normal"`, `TextSecondaryBrush`), permitindo quebra limpa em nomes ou IDs extensos.
  - **Segunda linha:** versão instalada em peso normal (`TextSecondaryBrush`), seta `→` (`TextMutedBrush`) e nova versão em **negrito** com destaque `AccentTextBrush` (`#5CC4FF` no Dark, `#0857AE` no Light e `WindowTextColorKey` no Alto Contraste), consistente com a coluna Disponível de `UpdatesPage.xaml`.
  - **Separadores:** linha horizontal discreta de 1 px (`BorderBrush`) entre itens, recolhida no último item, sem caixas ou bordas excessivas ao redor de cada aplicativo.
- **Dimensionamento, rolagem e acessibilidade:**
  - `SizeToContent="Height"`, `Width` limitado à área útil do monitor (`SystemParameters.WorkArea`), `MinWidth="360"`, `MinHeight="220"`, `ResizeMode="CanResizeWithGrip"` e `MaxWidth`/`MaxHeight` presos a `SystemParameters.WorkArea`.
  - Rodapé fixo (`Grid.Row="2"`, `SidebarBgBrush`) mantendo **Cancelar** (`IsCancel="True"`, `IsDefault="True"`, foco inicial seguro) e **Iniciar atualizações** (`PrimaryButton`) sempre visíveis e acessíveis mesmo com rolagem vertical ativa.
  - `PackagesScroll` torna-se focalizável por teclado (`FocusRing`) quando a barra vertical está visível; `MainWindow.RevealForInteraction()` e restauração do foco ao controle de abertura preservados ao fechar o modal.

### Preservação funcional

- `UpdatesViewModel.ShowBatchReview` passou a abrir `UpdateBatchReviewWindow.Show(Application.Current?.MainWindow, packages)`.
- Seleção, ordem de execução do lote, filtros, validação, WinGet, procedência interna (`Package.Source`), recibos persistentes, concorrência, histórico, modal de falhas da Etapa 01, verificações de integridade, cancelamentos e efeitos sonoros permaneceram intocados.

## Design, localização e escalas de renderização

- Validado com o fluxo do Impeccable (`Craft floor` / `Polish`) nos temas escuro e claro, em PT-BR, EN-US e ES-ES, seleção única, seleção múltipla (incluindo versão desconhecida), lista extensa (25 itens com rolagem) e janela reduzida (380 × 360 DIP com nome, ID e versão extensos), sem cortes nem sobreposições.
- **Diferença entre DPI real e simulado:** as capturas de 100%, 125% e 150% no `VisualHarness` (`RenderTargetBitmap` a `96 * scale` DPI sobre `VisualBrush`) validam a escala de renderização dos elementos compilados em laboratório, mas não substituem monitores físicos com DPI real diferente ou mudanças dinâmicas de DPI entre telas (`WM_DPICHANGED`).

## Verificação

### Compilações Release

As quatro compilações independentes usaram .NET SDK `10.0.404`, configuração `Release`, `-warnaserror --no-incremental` e diretórios de artefatos isolados em `D:\Testes\Temp\WinCoreManager\stable-1.0.1-etapa05`:

| Build | Resultado | Evidência |
| --- | --- | --- |
| `WinCoreManager.sln` | 0 erros, 0 avisos | `build-solution-final.log` |
| `tools\VisualHarness\VisualHarness.csproj` | 0 erros, 0 avisos | `build-visual-final.log` |
| `tools\PortableReleaseVerifier\PortableReleaseVerifier.csproj` | 0 erros, 0 avisos | `build-verifier-final.log` |
| `tests\NebulaFeaturesHarness.Tests\NebulaFeaturesHarness.Tests.csproj` | 0 erros, 0 avisos | `build-nebula-final.log` |

### Testes, smoke e capturas

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Testes direcionados (`StableEtapa05UpdateReviewTests`) | 8 aprovados, 0 falhas, 0 ignorados | `etapa05.trx`, `test-etapa05.log` |
| Regressões pertinentes (Atualizações, WinGet, Localização, Temas, `RegistryRenameGuardTests` e fluxos correlatos) | 582 aprovados, 0 falhas, 0 ignorados | `etapas-regressoes.trx`, `test-etapas-regressoes.log` |
| Nebula (`NebulaFeaturesHarness.Tests`) | 54 aprovados, 0 falhas, 0 ignorados | `nebula.trx`, `test-nebula.log` |
| Smoke de idiomas (`Test-LanguageSmoke.ps1`) | PT-BR → EN-US → ES-ES → PT-BR; navegação/persistência OK; saída 0; 0 processos residuais; SQLite `integrity=[('ok',)] user_version=1` | `smoke.log`, `smoke/` |
| Capturas `VisualHarness` (`--stable-etapa05`) | 24 imagens PNG em 6 combinações (`selecao-unica`, `selecao-multipla`, `lista-extensa`, `janela-reduzida`) | `visual/`, `visual-fixtures.log` |

Nota técnica sobre a execução em Release: na primeira tentativa de rodar `etapas-regressoes` sobre os binários isolados em `D:\Testes\Temp`, 4 testes (`RegistryRenameGuardTests` e 3 casos de `LocalizationTests`) falharam por procurarem `WinCoreManager.sln` e pastas da árvore acima de `AppContext.BaseDirectory`. Ao prover uma cópia temporária de `WinCoreManager.sln` e junções temporárias de `src`, `docs`, `tests` e `tools` na raiz temporária dos artefatos de teste (removidas ao término), todos os 582 testes de regressão passaram sem falhas.

## Atualização do roadmap e backlog

Conforme autorização do proprietário após análise externa, `docs/stable-1.0.1-roadmap.md` e `docs/stable-1.0.1-backlog.md` foram atualizados documentalmente com as etapas **05B** (visibilidade, comunidade e organização — Gemini Hydrogen 4), **05C** (segurança, confiança, preparação WinGet `br.WinCoreManager`, `CODE_SIGNING.md`, SBOM, SignPath e estabilidade do CI — GPT 6.2 Sol — High) e **08B** (distribuição e confiança externa pós-publicação), mantendo a nota explícita de que aprovações externas (WinGet e SignPath) não são garantidas.

## Graphify

O grafo foi atualizado com `graphify update .`: **22.388 nós, 72.880 arestas e 634 comunidades**. A consulta localizou `UpdateBatchReviewViewModel`, `UpdateBatchReviewWindow` e `UpdatesViewModel.ShowBatchReview()` (`graphify.log`, `graphify-query.txt`).

## Arquivos modificados

- `src/WinCoreManager/ViewModels/UpdateBatchReviewViewModel.cs`
- `src/WinCoreManager/ViewModels/UpdateItemRow.cs`
- `src/WinCoreManager/ViewModels/UpdatesViewModel.Batch.cs`
- `src/WinCoreManager/Views/UpdateBatchReviewWindow.xaml`
- `src/WinCoreManager/Views/UpdateBatchReviewWindow.xaml.cs`
- `tests/WinCoreManager.Tests/StableEtapa05UpdateReviewTests.cs`
- `tools/VisualHarness/Program.cs`
- `tools/VisualHarness/StableEtapa05Capture.cs`
- `docs/stable-1.0.1-roadmap.md`
- `docs/stable-1.0.1-backlog.md`
- `docs/stable-1.0.1-etapa05-revisar-selecao.md`

## Limitações reais

- Homologação manual pelo proprietário não realizada (reservada à Etapa 07).
- Suíte integral, empacotamento definitivo (EXE/ZIP) e execução das Etapas 05B, 05C e 06 ficaram fora do escopo desta entrega.
- Escalas de 100%, 125% e 150% foram validadas por escala de renderização simulada em laboratório; monitores físicos com DPI distinto e alternância real entre displays não foram exercitados.
- O fluxo interativo na janela modal real foi validado com `IWinGetService` controlado em teste automatizado (`StableEtapa05UpdateReviewTests`), sem disparar atualizações reais de pacotes no sistema operacional.

## Commits locais

Os commits desta etapa na branch `feature/stable-1.0.1` ficam registrados em `commits-locais.txt` e o hash completo do HEAD em `head.txt` nas evidências (`D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa05`).

Próxima atividade: Etapa 05B — Visibilidade, comunidade, SEO e organização do repositório, com Gemini Hydrogen 4.
