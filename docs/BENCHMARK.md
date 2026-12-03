# WinCore Benchmark — metodologia WCS-1

Módulo **Benchmark** do WinCore Manager: oito abas (Visão geral, Processador, Gráficos, Memória, Discos, Rede, Teste de estresse
e Histórico). Os testes e a normalização foram portados do módulo *Benchmark Testing* do
[StellarHub 3.0.0 "Orion"](https://github.com/estebanarosemena/StellarHub/tree/v3.0.0) (tag `v3.0.0`, commit
`b06b84b5a55f82d1e78fdf18640dd835d957fe30`), © Esteban Arosemena, GPL-3.0. Veja o inventário na seção 6 e em
[NOTICE-StellarHub.md](../NOTICE-StellarHub.md).

- **Versão do motor:** `1.0.0` (`BenchmarkScoring.EngineVersion`)
- **Metodologia:** `WCS-1` (`BenchmarkScoring.Methodology`). Cada registro do histórico guarda as duas. Comparações (delta,
  evolução, "em relação a") só usam registros da mesma metodologia.
- **Comparações na interface:** além da metodologia, exigem o mesmo hardware; disco, a mesma unidade e o mesmo tamanho de
  arquivo; gráficos, o mesmo renderizador e resolução; benchmark completo, os mesmos componentes. A marca nas barras e no anel
  é a referência (1000 pontos). Curvas de uso, clock e temperatura de processador e gráficos valem só para a sessão aberta e
  não são gravadas.

## 1. Mapa de equivalência

| StellarHub 3.0.0 | WinCore Manager |
| --- | --- |
| `stellarhub/engine/benchmark.py` — Python + ctypes, jobs com `job.progress`/`job.cancelled` | `src/WinCoreManager/Services/Benchmark/*` — C#/.NET 10, `IProgress<BenchmarkProgress>` + `CancellationToken` |
| `stellarhub/engine/jobs.py` (um job por vez, cancelamento cooperativo) | `BenchmarkViewModel.Run` — `SemaphoreSlim` (um teste por vez), cancelamento do usuário e tempo máximo por tipo |
| Ponte JS ↔ Python do pywebview (`SH.engine`, `SH.job`) | Chamadas diretas do ViewModel ao motor; mensagens `postMessage` JSON só entre o WebView2 do teste gráfico e o host WPF |
| `stellarhub/ui/js/modules/benchmark.js` (interface HTML) | `Views/BenchmarkPage.xaml` + `ViewModels/BenchmarkViewModel*.cs` (interface WPF original, design system do WinCore) |
| `glBench()` e cenas WebGL2 em `benchmark.js` | `Assets/Benchmark/gpu-bench.html` (cenas e laço de medição portados) em `Views/GpuBenchHost.cs` (WebView2 isolado) |
| `telemetry.py` / `sensors.py` (PDH, ACPI, monitor externo) | `SensorPanelViewModel` + `SensorScheduler` existentes (LibreHardwareMonitor/PawnIO elevado ou SensorHost, NVML, contadores de GPU do Windows) via `SensorPanelTelemetry` |
| `benchmarks.json` em `%APPDATA%\StellarHub` | `benchmarks.json` na pasta de dados do WinCore (`ISettingsService.DataDirectory`, portátil quando o WinCore é portátil) |
| `stellarhub/ui/css/modules/benchmark.css` | Não portado: componentes `ScoreRing`, `MeterBar`, `LineChart` (`Components/BenchmarkVisuals.cs`) e tokens existentes |
| `stellarhub/ui/i18n/pt/benchmark.json` | Chaves `Benchmark.*` em `Localization/Strings.resx` (pt-BR) e `Strings.en-US.resx` |
| `tests/test_benchmark.py` | `tests/WinCoreManager.Tests/BenchmarkTests.cs` |

### Decisão do teste gráfico: WebView2 + WebGL2

O StellarHub roda a interface no WebView2 (pywebview no Windows) e mede a GPU com WebGL2 via ANGLE/Direct3D 11. O WinCore usa o
**mesmo motor** (WebView2 Runtime, que acompanha o Windows 11) com as **mesmas cenas, shaders, geometria e laço de medição**.
Isso mantém a metodologia gráfica idêntica sem escrever uma engine Direct3D. Uma alternativa nativa (Direct3D 11 via interop) não
trouxe vantagem comprovada para este escopo e exigiria reimplementar e recalibrar as duas cenas.

Isolamento do WebView2: pasta de dados própria (`<dados>\BenchmarkWebView`), DevTools, menus, atalhos, zoom, autofill e diálogos
desativados; navegação e novas janelas bloqueadas; página carregada de recurso embutido com CSP `default-src 'none'` (sem rede).
O contexto WebGL é destruído (`WEBGL_lose_context`) ao fim de cada teste e o WebView2 é descartado quando a página sai da tela.

## 2. Testes

| Teste | Mecanismo | Duração (escala 1) |
| --- | --- | --- |
| **Processador** | SHA-256 (CNG) e BLAKE2b-512 (RFC 7693, gerenciado) sobre 1 MiB; compressão e descompressão zlib (nível ótimo) de 256 KiB de texto determinístico. Primeiro 1 thread (1,25 s por algoritmo), depois uma thread por processador lógico (2 s), cada uma fixada com `SetThreadGroupAffinity` no seu processador e grupo. Aquecimento adaptativo por thread: o kernel roda até a vazão estabilizar (teto de 3 s) — os kernels gerenciados só chegam ao tier otimizado do JIT depois de milhares de chamadas, e um aquecimento fixo pequeno torna a nota dependente do histórico do processo. EcoQoS desligado **só na thread** (`SetThreadInformation(ThreadPowerThrottling)`); nada global muda. | ~15–20 s |
| **Topologia** | `GetLogicalProcessorInformationEx(RelationProcessorCore)`: classe de eficiência (P-cores/E-cores), SMT e todos os grupos de processadores (mais de 64 processadores lógicos). | — |
| **Memória** | Dois buffers nativos alinhados de 256 MB (128 MB com 1–3 GB livres; recusa abaixo de 1 GB). Cópia (`Buffer.MemoryCopy`), leitura (comparação de buffers iguais, 2 bytes lidos por byte) e escrita (`Span.Fill`) divididas entre até 8 threads; melhor de 8 passadas. Latência: percurso aleatório dependente sobre 64 MB menos o mesmo percurso em 16 KB (L1), mediana de 12 rodadas. Memória liberada em `finally`. | ~3 s |
| **Disco** | Arquivo temporário exclusivo; E/S `FILE_FLAG_NO_BUFFERING` + `FILE_FLAG_WRITE_THROUGH`, buffers `VirtualAlloc`, fila real por I/O completion port (`GetQueuedCompletionStatusEx`). SEQ1M Q8, SEQ1M Q1, RND4K Q32, RND4K Q1, leitura e escrita, 3 s cada. MB/s, IOPS (aleatórios) e latência média (Q1). | ~25 s + preparação |
| **Gráficos** | Nebulosa por raymarching (preenchimento e shaders) e campo de 9000 asteroides instanciados (geometria), 1920 × 1080 num framebuffer próprio. Vazão = cenas concluídas por segundo, contadas por fences da GPU numa janela de 6 s após aquecimento (3 s na primeira cena, 1,5 s na segunda). | ~20 s |
| **Rede** (só sob pedido) | Latência e variação pelo tempo de abertura de 12 conexões TCP (descarta a primeira); download e upload com 4 conexões em `speed.cloudflare.com` por 7 s, descartando o primeiro segundo. | ~20 s |

### Salvaguardas do teste de disco

- Nunca abre volume ou disco físico; só um arquivo `WinCoreBench-<pid>-<guid>.tmp` criado com `CREATE_NEW` (não abre nem trunca arquivo existente).
- Pasta própria `WinCoreBenchmark` em `%TEMP%` (quando no volume escolhido) ou na raiz do volume. A pasta e todos os ancestrais não podem ser junction/link simbólico, e o caminho final do handle (`GetFinalPathNameByHandle`) precisa ser exatamente o esperado.
- Espaço livre exigido: tamanho do arquivo + o maior entre 1 GiB e 5% do volume. Tamanhos: 64 MB, 256 MB, 1 GB, 4 GB.
- Alinhamento: o setor lógico (`GetDiskFreeSpace`) precisa dividir 4096; senão o teste é recusado.
- Volume gravado limitado: preparação (1 × arquivo) + no máximo 1 × arquivo por teste de escrita (≈ 5 × o tamanho escolhido).
- O handle de manutenção usa `FILE_FLAG_DELETE_ON_CLOSE`: o Windows apaga o arquivo mesmo se o processo for encerrado. Ao concluir, falhar ou cancelar, o arquivo também é removido e a pasta criada pelo teste é apagada se vazia.
- Cancelamento e erro: `CancelIoEx` e coleta das conclusões pendentes; se não voltarem em 10 s, os buffers ficam alocados de propósito (o kernel ainda poderia escrever neles).
- Arquivos `WinCoreBench-*` deixados por um processo que já não existe são varridos; nenhum outro arquivo da pasta é tocado.

## 3. Pontuação (WinCore Score)

1000 pontos = valor de referência; o dobro de desempenho = o dobro de pontos. Cada componente é a média geométrica das suas medições
divididas pela referência. O **WinCore Score** é a média geométrica ponderada dos componentes: **processador 30%, gráficos 30%,
disco 25%, memória 15%**. A internet não entra na pontuação.

| Componente | Medição | Referência (1000 pontos) | Peso no componente |
| --- | --- | --- | --- |
| Processador, 1 thread | SHA-256 / BLAKE2b / zlib comp. / zlib descomp. | 1330 / 495 / 11.2 / 246 MB/s | média geométrica; 35% do processador |
| Processador, todas as threads | SHA-256 / BLAKE2b / zlib comp. / zlib descomp. | 8300 / 1830 / 59.5 / 890 MB/s | média geométrica; 65% do processador |
| Memória | cópia / leitura / escrita; latência | 24 / 52 / 31 GB/s; 78 ns | largura de banda^0,8 × (78/latência)^0,2 |
| Disco | SEQ1M Q8 leitura / escrita, RND4K Q32 leitura, RND4K Q1 leitura / escrita | 6000 / 5000 / 300 / 42 / 75 MB/s | 20% / 15% / 15% / 30% / 20% |
| Gráficos | nebulosa / asteroides | 143 / 383 cenas/s | média geométrica |

**Origem das referências.** Os valores são os do StellarHub 3.0.0 (máquina estimada: desktop intermediário de 2023 — CPU de
6 núcleos, gráficos classe RTX 4060, DDR5 em dois canais, SSD NVMe PCIe 4.0). Cada referência tem um registro verificável com
identificador, unidade, hardware, condições, resultado, origem e estado de validação no catálogo `BenchmarkMethodology`
(`Services/Benchmark/BenchmarkMethodology.cs`) e no [BENCHMARK-CALIBRACAO.md](BENCHMARK-CALIBRACAO.md).

- **Gráficos, disco e memória:** o método é o mesmo (mesmas cenas no mesmo motor WebView2; mesma E/S Win32 com IOCP; cópias e
  comparações nativas vetorizadas nos dois casos). As referências são reutilizadas (`ReferenceState.Inherited`).
- **Processador: provisório.** Os kernels .NET não são idênticos aos do CPython: BLAKE2b é gerenciado (o StellarHub usa o C do
  `hashlib`) e o zlib do .NET 10 é o zlib-ng. A nota de processador do WinCore **não é comparável** à do StellarHub, e as referências
  de CPU precisam ser recalibradas numa homologação em hardware de referência. Uma recalibração gera a metodologia `WCS-2`;
  registros `WCS-1` continuam no histórico, mas não são comparados com os novos.

**Estrutura para a WCS-2.** A próxima metodologia tem um **candidato experimental** medido pelo próprio motor em uma única
máquina real (primeira referência empírica, 2026-12-03): 19 slots em `BenchmarkMethodology.Wcs2Slots`
(`ReferenceState.Preliminary`) e o conjunto `BenchmarkMethodology.Experimental`. Ele **não entra em vigor**: a pontuação
segue na WCS-1 provisória e `Resolve("WCS-2")` só passa a devolver o conjunto quando a calibração completa for adotada —
o protocolo exige matriz de ao menos três máquinas de classes distintas, e esta máquina (classe alta em gráficos, DDR4
abaixo da referência) sozinha não define a âncora "intermediário". O conjunto de referências é imutável
(`BenchmarkReferenceSet`) e a pontuação aceita qualquer conjunto — adotar a WCS-2 é trocar a ativa, sem mudar o motor. O
protocolo e o relatório completo da rodada (medianas, dispersão por métrica, porte térmico, correções de motor exigidas
pela coleta e limitações) estão em [BENCHMARK-CALIBRACAO.md](BENCHMARK-CALIBRACAO.md), com os dados brutos em
`docs/benchmark/wcs2/`.

**Identificação da pontuação provisória.** Toda pontuação `WCS-1` que inclui o processador é marcada como provisória
(`BenchmarkScoring.IsProvisional`):

- na Visão geral, um selo de aviso abaixo do WinCore Score ("Pontuação provisória: as referências do processador ainda não
  foram calibradas…") e o prefixo "pontuação provisória" no cartão do processador;
- na aba Processador, na linha da pontuação do processador;
- no histórico, o campo `provisional: true` em cada registro gravado e o texto "WCS-1 · pontuação provisória" na lista;
- nas exportações, o campo `provisional` no JSON e a coluna `provisional` no CSV.

**Pontuação parcial.** Um componente não medido (indisponível, falha, renderização por software) fica fora da média e os pesos dos
demais são renormalizados. O registro guarda `partial: true` e a lista `missing`; a interface mostra "Pontuação parcial: … não foi
medido". Nenhuma medição ausente é substituída por estimativa.

**Classificação de desempenho.** A Visão geral mostra uma classificação derivada apenas da pontuação frente à referência
(1000 pontos = desktop intermediário, a mesma âncora da normalização), em quatro faixas provisionadas como a WCS-1:

| WinCore Score (WCS-1) | Classificação |
| --- | --- |
| < 600 | Básico |
| 600 – 1499 | Intermediário |
| 1500 – 2999 | Alto desempenho |
| ≥ 3000 | Entusiasta |

Com a média geométrica, alcançar 1500 (ou 3000) pontos exige ~1,5× (ou ~3×) a referência em todos os componentes — os cortes
acompanham a escala e serão revisados quando as referências forem calibradas (WCS-2). A classificação **não** indica
desempenho em jogos específicos **nem** identifica gargalos, e é distinta da pontuação parcial e do resultado provisório,
que continuam marcados à parte (`BenchmarkScoring.Tier`).

**Renderização por software** (SwiftShader, WARP, Microsoft Basic Render Driver) nunca recebe nota de GPU. Um renderizador diferente
do adaptador com mais memória dedicada (notebook híbrido) é sinalizado.

As explicações da interface são derivadas das medições (porcentagem da referência, escalonamento multithread, latência,
leitura aleatória Q1); nada de jogos ou gargalos.

## 4. Teste de estresse

Modos: processador, gráficos, processador + gráficos. Intensidade moderada (metade dos processadores lógicos; uma cena por quadro)
ou completa (todos os processadores; GPU saturada). Durações: 1, 5 e 15 minutos. Confirmação explícita antes de iniciar.

**Regra de monitoramento térmico.** Todo teste de estresse (qualquer intensidade e qualquer duração) exige leitura
térmica confiável e válida (`> 0 °C` e `≤ 125 °C`) dos componentes escolhidos, tanto para iniciar (`StressGuard.CanStart`)
quanto para continuar (`StressGuard.Check`). Sem sensores térmicos confiáveis, o estresse é bloqueado (a intensidade moderada
não garante redução verificável de carga/temperatura em GPUs integradas, telas de alta taxa ou CPUs com SMT).

- **Carga de CPU:** SHA-256 de 1 MiB conferido contra o valor conhecido e, a cada 8 voltas, compressão/descompressão conferida byte
  a byte. Qualquer divergência é erro de cálculo e interrompe o teste.
- **Carga de GPU:** a cena da nebulosa em laço contínuo no WebView2; perda de contexto, processo gráfico encerrado ou janela sem
  quadros por 8 s são falha gráfica.
- **Proteção no motor** (`StressGuard`, avaliada a cada 500 ms numa thread do pool, fora do despachante da interface):

| Condição | Ação |
| --- | --- |
| CPU ≥ 95 °C / GPU ≥ 85 °C | interrompe (temperatura) |
| leitura de um sensor que respondia some ou fica mais velha que 8 s | interrompe (perda de sensores) |
| sem leitura térmica válida dos componentes escolhidos em 12 s | interrompe (sem leitura térmica) |
| erro de cálculo | interrompe |
| falha gráfica | interrompe |
| cancelamento | interrompe |
| duração planejada + 5 s, ou 20 min absolutos | interrompe (tempo máximo) |

- **Antes de iniciar:** todo modo exige leitura térmica válida dos componentes escolhidos. Com a temperatura a 10 °C ou menos do limite, o teste não começa.
- **Limites:** não copiam os 100 °C fixos do StellarHub. 95 °C fica abaixo do TjMax de 100–105 °C das CPUs de desktop atuais; 85 °C
  fica abaixo do ponto de throttling térmico das GPUs atuais. Limitação conhecida: Ryzen 7000 opera até 95 °C por projeto e pode
  parar no limite em carga completa.
- **Sensores:** a mesma sessão do Painel/Sensores (LibreHardwareMonitor com PawnIO quando elevado, SensorHost quando disponível,
  NVML, contadores de GPU do Windows). Enquanto um teste roda, o benchmark mantém essa sessão ligada mesmo com a janela inativa,
  minimizada ou o monitoramento pausado (`SensorPanelViewModel.HoldMonitoring`).
- **Throttling:** clock que cai ≥ 10% abaixo do nível do início com carga > 60%; classificado como térmico (temperatura perto do
  limite), de energia (GPU no consumo máximo) ou só queda de clock. Port de `throttleCheck()`.
- **Processo:** todas as threads de carga são de segundo plano e o WebView2 é filho do processo; nada sobrevive ao fechamento do
  WinCore. Ao fechar a janela, o teste é cancelado e o motor é aguardado.

## 5. Histórico

`<dados>\benchmarks.json`, mais recente primeiro, até 300 registros, gravação atômica (`.tmp` + troca), arquivo danificado
preservado como `.bad`. Cada registro guarda data e hora, hardware identificado (CPU, núcleos, threads, híbrido, RAM, adaptadores,
Windows), versão do motor, metodologia, métricas, pontuações, duração, resultado do estresse e estado (concluído, parcial, cancelado,
falhou, tempo esgotado). Pré-condições recusadas antes de qualquer medição (por exemplo, sem espaço livre) não geram registro.
Exclusão individual e limpeza com confirmação, e exportação JSON e CSV (CSV com proteção contra fórmulas). Nada é enviado para fora.

## 6. Inventário do código reaproveitado do StellarHub

| WinCore | Origem (StellarHub 3.0.0) | Natureza |
| --- | --- | --- |
| `Services/Benchmark/BenchmarkScoring.cs` | `benchmark.py`: `REF`, `CPU_W`, `DISK_W`, `OVERALL_W`, `_geo`, `_pts`, `score_*`, `overall` | Port direto; referências de CPU marcadas como provisórias; pontuação parametrizada por conjunto de referências |
| `Services/Benchmark/BenchmarkMethodology.cs` | — (novo) | Catálogo de metodologias e referências (id, unidade, hardware, condições, resultado, origem, estado de validação); slots da WCS-2; classificação de faixas em `BenchmarkScoring.Tier` |
| `tools/New-Wcs2Reference.ps1` | — (novo) | Agregação determinística das exportações JSON para a proposta de referências da WCS-2 (protocolo em BENCHMARK-CALIBRACAO.md) |
| `Services/Benchmark/CpuTopology.cs` | `benchmark.py`: `topology`, `_pin`, `_full_speed` | Port; afinidade por grupo (>64 LPs) e flag SMT acrescentadas |
| `Services/Benchmark/CpuBenchmark.cs` | `benchmark.py`: `_WORDS`, `KERNELS`, `_cpu_data`, `_run_kernel`, `cpu` | Port; kernels .NET |
| `Services/Benchmark/MemoryBenchmark.cs` | `benchmark.py`: `_par`, `_chase_build`, `_chase`, `memory` | Port com memória nativa |
| `Services/Benchmark/DiskBenchmark.cs` | `benchmark.py`: `DISK_TESTS`, `_tmp_dir`, `_sweep`, `drives`, `_qd_run`, `_drain`, `_remove`, `disk` | Port; salvaguardas adicionais (CREATE_NEW, caminho final, reparse points, orçamento de escrita, varredura por PID) |
| `Services/Benchmark/NetworkBenchmark.cs` | `benchmark.py`: `NET_HOST`, `_transfer`, `network` | Port com HttpClient; teto reduzido para 200 MB por direção |
| `Services/Benchmark/StressTest.cs` | `benchmark.py`: `stress_cpu`; `benchmark.js`: `throttleCheck`, resumo de `runStress` | Port da carga verificada e da detecção de throttling; proteção térmica reescrita |
| `Services/Benchmark/BenchmarkHistory.cs` | `benchmark.py`: `_read_history`, `_write_history`, `save_run`, `delete_run`, `clear_history` | Port; exportação JSON/CSV nova |
| `Services/Benchmark/GpuBenchmark.cs` | `benchmark.js`: limpeza do nome ANGLE, detecção de software, `scoreGpu` | Port |
| `Assets/Benchmark/gpu-bench.html` | `benchmark.js`: `GLSL_NOISE`, `SCENES`, `icosphere`, `persp`, `lookAt`, `mul4`, `glBench`, `gpuTest` | Port quase literal; ponte de mensagens e modo moderado novos |
| `tests/WinCoreManager.Tests/BenchmarkTests.cs` | `tests/test_benchmark.py` | Casos equivalentes (pontuação, histórico) e novos (disco, estresse, cancelamento) |

Interface, ViewModel, telemetria, `Blake2b.cs`, componentes visuais e o host WebView2 são código do WinCore.

## 7. Compatibilidade de GPU (AMD e Intel)

As leituras de GPU vêm dos sensores já existentes no WinCore:

| Fabricante | Uso | Temperatura | Clock | Consumo | VRAM | Teste gráfico (pontuação) | Estresse gráfico |
| --- | --- | --- | --- | --- | --- | --- | --- |
| NVIDIA (driver com NVML) | sim | sim | sim | sim | sim | sim | todas as combinações, com proteção térmica |
| AMD | sim (contadores do Windows) | **não** | **não** | **não** | **não** | sim | **bloqueado (sem sensor térmico)** |
| Intel (integrada ou Arc) | sim (contadores do Windows) | **não** | **não** | **não** | **não** | sim | **bloqueado (sem sensor térmico)** |

- O teste gráfico (WebGL2 via WebView2/ANGLE/Direct3D 11) funciona em qualquer adaptador com Direct3D 11 e WebGL2, e a
  pontuação vale para AMD e Intel. Só a telemetria durante o teste fica limitada ao uso da GPU.
- O WinCore ainda não lê temperatura, clock, consumo nem VRAM de GPUs AMD e Intel (ADLX/IGCL não estão integrados). Por isso, o
  estresse gráfico nessas placas fica bloqueado até existir leitura térmica confiável. O resumo mostra
  "não informado" nesses campos. A detecção de throttling da GPU depende do clock e também não funciona nelas.
- Notebooks híbridos (Intel + NVIDIA/AMD): o WebView2 pede `high-performance`, mas quem escolhe o adaptador é o Windows. Quando o
  renderizador não é o adaptador com mais memória dedicada, a interface avisa.
- Nenhuma GPU AMD ou Intel foi testada em hardware real neste PR.

## 8. Validação desta entrega

- `tests/WinCoreManager.Tests/BenchmarkTests.cs` usa durações reduzidas, arquivos de 1 MB e telemetria simulada. Nenhum
  benchmark intensivo nem estresse real foi executado.
- O teste de navegação (`Navigation_reaches_all_pages_in_each_language_and_theme`) inclui a página Benchmark nos quatro idiomas e
  temas.
- Suíte completa em série (2026-12-03): 1714 aprovados, 3 ignorados e 2 falhas. As duas falhas não envolvem o Benchmark e vêm do
  ambiente da execução, que redirecionou `TEMP`/`TMP` para uma pasta de testes em outro volume:
  - `ResidueHardeningTests.RaizPortatilCanonicaAceitaJuncaoLegitimaSemLiberarTrocaPelaJuncao`: o caminho esperado difere
    do canônico só na caixa de uma pasta (`Temp` × `temp`), porque a pasta já existe no disco com outra grafia.
  - `ResidueSupervisedRemovalTests.PastaDescartavelCriadaPeloTesteVaiParaALixeira`: a quarentena fica em outro volume que o
    `TEMP` redirecionado, e o serviço bloqueia a movimentação.

  As duas passaram ao rodar de novo com o `TEMP` padrão. Ficam registradas como dependência de ambiente dos testes de resíduos,
  e não como regressão.
- A homologação de desempenho real fica para a integração consolidada do WinCore Manager.

## 9. Limitações reais

- Referências de processador provisórias (seção 3): a WCS-2 tem candidato experimental medido em **uma única máquina**
  (seção 7 de [BENCHMARK-CALIBRACAO.md](BENCHMARK-CALIBRACAO.md)); a calibração completa em matriz de máquinas de
  referência ainda não foi feita.
- A primeira rodada de coleta empírica validou o host gráfico e o motor em hardware real apenas nesta máquina: GPUs
  AMD/Intel, notebooks híbridos e sistemas com mais de 64 processadores lógicos seguem sem validação real.
- Nenhuma homologação de desempenho real foi feita no computador principal; os testes automatizados usam durações reduzidas,
  arquivos de 1 MB e telemetria simulada. A homologação fica para uma etapa consolidada.
- Temperatura de CPU só existe com sessão elevada (PawnIO) ou SensorHost. Numa sessão padrão sem SensorHost, o estresse de CPU
  é bloqueado por ausência de proteção térmica. Para GPUs AMD e Intel, veja a seção 7.
- O teste gráfico precisa da página visível (sem quadros, ele para). Mede vazão WebGL2 sob ANGLE/Direct3D 11, não desempenho em jogos.
- O adaptador usado pelo WebView2 é o escolhido pelo Windows/Chromium (`powerPreference: high-performance`); o WinCore não força
  um adaptador, apenas sinaliza quando não é o principal.
- O teste de disco em `%TEMP%` mede o volume do sistema através do sistema de arquivos (com filtros de antivírus ativos).
- Fornecimento de energia (consumo da CPU) não é lido pelos sensores atuais do WinCore; só o consumo de GPU via NVML.
