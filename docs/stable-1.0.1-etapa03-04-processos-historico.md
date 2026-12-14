# WinCore Manager 1.0.1 — Etapas 03 e 04

A baseline oficial continua sendo `90175d83440b0238fa0f953ba3f30f92482d9473` e o HEAD aprovado anterior era `ea53fd10ffb2923364aee9b59e4625c2d16352ae`. O trabalho foi feito na branch `feature/stable-1.0.1`, na worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.1`, com evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa03-04`.

## Etapa 03 — Monitor de Processos

### Uso total de RAM em tempo real

A aba Processos mostra, à direita do botão **Colunas**, o texto localizado no formato `Uso total de RAM: 16 GB`. O valor vem do sensor de memória que já alimenta a Visão geral e o widget: `WindowsPerformanceSensors` expõe `MemorySample(Total, Available, Load)` em `SensorSnapshot.Memory`, preenchido por `WindowsMemoryFacts.Read()` com `GlobalMemoryStatusEx` do Windows. O `WidgetTelemetry` existente já valida esse valor (`Total > 0`, `Available <= Total`, `Load <= 100` e leitura com até 8 s) e o guarda em `_global.Memory`. O Monitor de Processos reutiliza esse mesmo `_global.Memory`; não foi criado serviço, timer ou fonte independente.

O consumo exibido é `Total - Available`, ou seja, a memória física usada segundo o Windows. Não há soma de Working Set dos processos, evitando contar duas vezes páginas compartilhadas. O valor é atualizado em `ApplyGlobal`, chamado a cada quadro já coletado pelo monitoramento existente, e a propriedade `TotalRamUsageText` notifica a interface. Filtros, busca e tipo de exibição alteram apenas a lista local e não o indicador global. Pausar congela a leitura exibida, como já ocorre com as métricas da Visão geral; retomar volta a atualizar na coleta seguinte. O botão Atualizar continua usando o mesmo fluxo de coleta. Quando não há leitura fresca, a interface mostra o estado localizado **Indisponível**, sem apresentar zero como consumo real. A formatação reutiliza `StorageSize.Format` pelo idioma ativo, exibindo MB ou GB com separador decimal regional (`31,14 GB` em pt-BR/es, `31.14 GB` em en-US).

O indicador fica no `WrapPanel` existente da barra de ferramentas. Em largura normal aparece após **Colunas**; em janelas reduzidas quebra de linha sem sobrepor nem ocultar pesquisa, filtros, exibição ou Colunas. A chave `ProcessMonitor.TotalRamUsage` foi adicionada em `Strings.resx`, `Strings.en-US.resx` e `Strings.es.resx`.

### Indicador de expansão de Detalhes do processo

A seção continua sendo o único `Expander` `DetailsPanel`, agora com o estilo local `ProcessDetailsExpander`. O cabeçalho inteiro — seta e título — é um `ToggleButton` com `IsChecked` ligado em duas vias a `IsExpanded`. A seta fica à esquerda do título: quando recolhido usa o glifo `E76C` (chevron para a direita) e, quando expandido, `E70D` (chevron para baixo). O indicador anterior à direita foi substituído nesse cabeçalho, sem indicador duplicado. O `ToggleButton` mantém foco por teclado, parada de tabulação, anel de foco e nome acessível localizado; o conteúdo dos detalhes, a seção técnica avançada e o comportamento de seleção de outro processo foram preservados.

## Etapa 04 — Histórico da Central de Apps

### Causa da mensagem cortada

Na aba Histórico, o painel vazio (`HeaderedContentControl`, estilo `EmptyPanel`) e o cartão do `DataGrid` (`Border` com `CardBorder`) ocupavam a mesma célula do `Grid`. O cartão do `DataGrid` não tinha `Visibility` ligada ao estado vazio: permanecia visível e opaco mesmo com `History` vazio, sendo desenhado sobre o painel vazio. A medição em 1080 px mostrou o painel vazio em `y=141..283` e o cartão do `DataGrid` em `y=141..183`, encobrindo o início do estado vazio. Além disso, o título do painel vazio não tinha `TextWrapping`, o que também expunha o texto a corte horizontal em larguras reduzidas ou textos mais longos. Não havia altura fixa nem necessidade de alterar alturas.

### Correção

O cartão do `DataGrid` passou a ficar recolhido quando `IsHistoryEmpty` é verdadeiro (`Hide`) e o painel vazio fica visível apenas nesse estado (`Show`). O texto da mensagem foi declarado como `TextBlock` com `TextWrapping="Wrap"` e `TextAlignment="Center"`, preservando alinhamento e legibilidade nos três idiomas. O histórico preenchido continua usando o mesmo `DataGrid`, colunas, ordem e vínculos. Nenhum campo do banco, serviço, recibo, instalação, histórico de operações, cancelamento, efeito sonoro ou catálogo recomendado foi alterado. A correção é exclusivamente de apresentação.

## Design e localização

A identidade visual existente foi preservada, usando os mesmos tokens, tipografia, estilos de cartão, foco e cores de tema. As capturas cobrem tema escuro e claro, português brasileiro, inglês EN-US e espanhol, janela normal e reduzida (`840x520`) e escalas de renderização de 100%, 125% e 150%. Não há textos cortados nem sobreposições nos pontos avaliados, e os controles existentes permanecem visíveis.

## Testes

Foram adicionados 20 casos de teste em `StableEtapa03ProcessMonitorTests.cs` e `StableEtapa04AppHubHistoryTests.cs`, com fontes controladas. Os testes de Processos cobrem leitura física versus soma de Working Set, atualização e notificação, MB/GB nos três idiomas, indisponibilidade, independência de filtros/busca/exibição, pausa e retomada, barra em largura reduzida, seta recolhida/expandida, seleção de outro processo, foco acessível e nomes localizados. Os testes da Central de Apps cobrem estado vazio sem sobreposição, mensagem integral, histórico com um e vários registros, layout reduzido, temas claro/escuro, três idiomas, escala de renderização e preservação dos registros existentes sem escrita no serviço.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Testes direcionados das Etapas 03 e 04 | 20 aprovados, zero falhas, zero ignorados | `etapas03-04.trx`, `test-etapas03-04.log` |
| Regressões pertinentes (Monitor de Processos, Central de Apps, Histórico, Localização, Temas, StorageSize, WidgetTelemetry e ProcessRunner) | 363 aprovados, zero falhas, zero ignorados | `etapas-regressoes.trx`, `test-etapas-regressoes.log` |
| Nebula | 54 aprovados, zero falhas, zero ignorados | `nebula.trx`, `test-nebula.log` |
| Smoke de idiomas | PT-BR → EN-US → ES → PT-BR; navegação/persistência OK; código 0; zero processos residuais; `integrity_check=ok` com `user_version=1` | `smoke.log` |
| Capturas visuais | 24 imagens em 6 combinações de idioma/tema/tamanho/escala | `visual/`, `visual-fixtures.log` |

As regressões usaram o artefato de Release das builds independentes; para os testes que localizam fontes pela raiz do repositório, foram criadas junções temporárias de `src` e `docs` no diretório de artefatos e removidas na limpeza.

## Builds

As quatro compilações independentes usaram .NET SDK 10.0.404, Release, `-warnaserror --no-incremental` e caminhos de artefatos separados em `D:\Testes\Temp\WinCoreManager\stable-1.0.1-etapa03-04`:

| Build | Resultado | Evidência |
| --- | --- | --- |
| `WinCoreManager.sln` | 0 erros, 0 avisos | `build-solution-final.log` |
| `VisualHarness.csproj` | 0 erros, 0 avisos | `build-visual-final.log` |
| `PortableReleaseVerifier.csproj` | 0 erros, 0 avisos | `build-verifier-final.log` |
| `NebulaFeaturesHarness.Tests.csproj` | 0 erros, 0 avisos | `build-nebula-final.log` |

## Graphify

O grafo foi atualizado com `graphify update .`: 22.259 nós, 72.591 arestas e 637 comunidades. A consulta localizou `TotalRamUsageText`/`TotalRamUsage` em `ProcessMonitorPage.xaml` e `IsHistoryEmpty`/`AppHubView` no Histórico. Permanece o aviso conhecido de extração parcial em `MemoryBenchmark.cs` e os arquivos sem símbolos do extrator.

## Capturas de validação

Foram geradas em `visual/` quatro imagens por combinação (`processos-ram-recolhido`, `processos-ram-expandido`, `historico-vazio`, `historico-preenchido`):

- PT-BR, tema escuro, 1160x760, 100%.
- PT-BR, tema claro, 840x520, 150%.
- EN-US, tema escuro, 1160x760, 125%.
- EN-US, tema claro, 840x520, 100%.
- ES, tema escuro, 1160x760, 100%.
- ES, tema claro, 840x520, 125%.

As capturas confirmam a barra de Processos com o indicador à direita de Colunas (e quebra limpa na janela reduzida), os dois estados da seta e o Histórico vazio sem o cartão do DataGrid sobreposto, além do histórico preenchido com registros de fixture.

## Arquivos modificados

- `src/WinCoreManager/Localization/Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`.
- `src/WinCoreManager/ViewModels/ProcessMonitorViewModel.cs`.
- `src/WinCoreManager/Views/ProcessMonitorPage.xaml`.
- `src/WinCoreManager/Views/AppHubView.xaml`.
- `tests/WinCoreManager.Tests/StableEtapa03ProcessMonitorTests.cs`.
- `tests/WinCoreManager.Tests/StableEtapa04AppHubHistoryTests.cs`.
- `tools/VisualHarness/Program.cs`.
- `tools/VisualHarness/StableEtapa03Etapa04Capture.cs`.
- `docs/stable-1.0.1-etapa03-04-processos-historico.md`, `docs/stable-1.0.1-roadmap.md`, `docs/stable-1.0.1-backlog.md`.

## Commits locais

- Etapa 03: `ed35a4e2d148afbad7669b3f1cf184a0d18903bc` — `feat(processes): show total RAM usage and details chevron`.
- Etapa 04: `ad8377009579b849d5c96ded0ce409b9fb550056` — `fix(app-center): reveal empty history message`.
- Capturas visuais: `3c6f73f565084f4050eb29f7e34e45698aa9a25a` — `test(visual): capture stages 03 and 04 fixtures`.
- Documentação e validação: HEAD desta entrega, registrado em `commits-locais.txt` nas evidências; working tree limpa.

## Limitações

A homologação manual pelo proprietário não foi realizada, conforme a restrição da etapa. As escalas de 100%, 125% e 150% são escalas de renderização das fixtures; não foram exercitados monitores físicos com DPI diferente, Windows 10 ou outras políticas de elevação. A leitura de RAM depende do `GlobalMemoryStatusEx` do Windows e da atualização do sensor compartilhado; sem leitura fresca o indicador permanece em **Indisponível**. A suíte integral, o empacotamento definitivo e a Etapa 05 ficaram fora do escopo, reservados às etapas seguintes.
