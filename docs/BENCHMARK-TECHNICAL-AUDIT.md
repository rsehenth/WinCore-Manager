# Auditoria Técnica Independente — WinCore Benchmark

- **Data:** 2026-12-03
- **Repositório / PR:** `rsehenth/WinCore-Manager` — PR #16 (`feature/wincore-benchmark`)
- **Commit auditado:** `d2f8b5d` (`fix(benchmark): marca a pontuação provisória e exige sensores na intensidade completa`)
- **Referência original:** StellarHub 3.0.0 "Orion" (`v3.0.0`, commit `b06b84b5a55f82d1e78fdf18640dd835d957fe30`)
- **Parecer final:** **APTO COM RESSALVAS PARA HOMOLOGAÇÃO REAL**

---

## 1. Escopo auditado

Foram revisados integralmente todos os arquivos do módulo Benchmark em `.worktrees/wincore-benchmark` (37 arquivos do PR #16), cobrindo:

1. **Armazenamento (prioridade máxima):** `Services/Benchmark/DiskBenchmark.cs` (Win32 `CreateFileW`, `ReOpenFile`, `FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH | FILE_FLAG_DELETE_ON_CLOSE`, IOCP, alinhamento, proteção contra reparse points e TOCTOU).
2. **Motor de estresse e proteção térmica (prioridade máxima):** `Services/Benchmark/StressTest.cs`, `ViewModels/BenchmarkViewModel.Stress.cs`, `Services/Benchmark/BenchmarkTelemetry.cs`, `Assets/Benchmark/gpu-bench.html`.
3. **Integração de sensores:** `ViewModels/SensorPanelTelemetry.cs`, `ViewModels/SensorPanelViewModel.cs` (`HoldMonitoring`), `MainWindow.xaml.cs`, `ViewModels/MainViewModel.cs`.
4. **Gráficos e segurança do WebView2:** `Views/GpuBenchHost.cs`, `Assets/Benchmark/gpu-bench.html`, `Services/Benchmark/GpuBenchmark.cs`, `Views/BenchmarkPage.xaml.cs`.
5. **Processador e topologia:** `Services/Benchmark/CpuBenchmark.cs`, `Services/Benchmark/Blake2b.cs`, `Services/Benchmark/CpuTopology.cs`.
6. **Memória:** `Services/Benchmark/MemoryBenchmark.cs`.
7. **Rede:** `Services/Benchmark/NetworkBenchmark.cs`.
8. **Pontuação WCS-1:** `Services/Benchmark/BenchmarkScoring.cs`, `Services/Benchmark/BenchmarkModels.cs`.
9. **Histórico, persistência e exportação:** `Services/Benchmark/BenchmarkHistory.cs`, `ViewModels/BenchmarkViewModel.cs`.
10. **Concorrência, ciclo de vida e licenciamento:** `NOTICE-StellarHub.md`, `THIRD-PARTY-NOTICES.md`, `distribution/Licencas/*`, `WinCoreManager.csproj`.

---

## 2. Vulnerabilidades e falhas confirmadas

Nenhuma falha **P0** (corrupção de dados confirmada em operação normal ou execução arbitrária de código) foi identificada. Foram confirmadas **5 falhas P1**, **9 falhas P2** e **2 melhorias P3**, todas corrigidas nesta auditoria.

| ID | Sev. | Área | Arquivo / Método | Descrição e impacto | Status |
| --- | --- | --- | --- | --- | --- |
| **AUD-01** | **P1** | Armazenamento | `DiskBenchmark.QueueRun` | **Dessincronização de `inflight` na IOCP em erro/exceção no meio do lote:** quando `GetQueuedCompletionStatusEx` retornava `removed > 1` e uma entrada `j < removed - 1` falhava (`Internal != 0`) ou `Submit(i)` lançava `IOException`, o laço era interrompido sem decrementar `inflight` para as conclusões já desenfileiradas (`removed - 1 - j`). No `finally`, `Drain()` aguardava 10 s por conclusões inexistentes e vazava intencionalmente buffers nativos (`VirtualAlloc` de até 8 MiB), `NativeOverlapped` e `OverlappedEntry`. | **Corrigido** |
| **AUD-02** | **P1** | Armazenamento | `DiskBenchmark.RunIn` / `QueueRun` / `RemoveOwnFile` | **Janela TOCTOU por caminho ao reabrir o arquivo temporário:** `keeper` usava `ShareAll` (`FILE_SHARE_DELETE`) e `QueueRun` reabria o arquivo pelo caminho (`CreateFileW(..., OpenExisting)`), permitindo substituição de caminho/hardlink entre aberturas. Adicionalmente, `RemoveOwnFile` no `finally` não revalidava reparse points na pasta nem restringia a remoção a handles com caminho já verificado. | **Corrigido** |
| **AUD-03** | **P1** | Estresse | `StressGuard.Requires` / `StressRunner` / `gpu-bench.html` | **Modo "Moderado" de 1 min sem sensores não impõe limite verificável de carga:** na GPU (`n = 1` por `requestAnimationFrame` em 1920×1080 raymarching), GPUs integradas/de entrada (justamente Intel/AMD sem sensor térmico) ou monitores 240/360 Hz atingem ~95–100% de carga contínua; na CPU (`i % 2 == 0`), sistemas com SMT executam 1 thread em **100% dos núcleos físicos** (potência e temperatura próximas à carga máxima). | **Corrigido** (estresse bloqueado sem sensor térmico em todos os modos) |
| **AUD-04** | **P1** | Estresse / Sensores | `BenchmarkTelemetry.FromGroups` / `StressGuard` | **Leituras térmicas inválidas (`NaN`, `Infinity`, `0 °C`, negativas ou `> 125 °C`) aceitas:** `FromGroups` não validava faixa nem finitude na temperatura da GPU e permitia `-30 °C` (incluindo `0 °C`) na CPU. Um sensor preso em `0 °C` ou `double.NaN` passava em `CanStart` e `Check` (`NaN >= 85` é `false`), desativando silenciosamente o desligamento térmico. Além disso, `FirstOrDefault` podia escolher sensor mais frio em vez do pico (`Max`). | **Corrigido** |
| **AUD-05** | **P1** | Estresse | `StressRunner.RunAsync` / `StressGuard.CanStart` | **Janela de carga de CPU sem proteção térmica em `StressTarget.Both` e risco de queda de processo:** workers de CPU iniciavam antes de `await gpu.StartAsync(...)` (até 10 s de 100% CPU antes do laço `StressGuard` iniciar); exceção não tratada em thread de worker derrubava o processo; `Minutes <= 0` não era recusado; `gpu.StopAsync()` no `finally` podia propagar `TaskCanceledException` no fechamento. | **Corrigido** |
| **AUD-06** | **P2** | WebView2 | `GpuBenchHost.OnMessage` / `MeasureAsync` | **Exceções JSON não tratadas na thread da interface:** `JsonDocument.Parse`, `GetProperty`, `GetDouble` e `GetInt32` não tinham validação (`TryGetProperty`, `double.IsFinite`) nem `try/catch`; uma mensagem malformada ou valor não finito derrubava a thread do Dispatcher WPF. | **Corrigido** |
| **AUD-07** | **P2** | WebView2 | `GpuBenchHost.InitializeAsync` | **Hardening incompleto e corrida no descarregamento:** `AreHostObjectsAllowed = false`, `FrameNavigationStarting`, `PermissionRequested`, `DownloadStarting` e `WebResourceRequested` (bloqueio de qualquer URL/arquivo no nível do host além da CSP) não estavam explicitamente configurados; se o controle saísse da árvore visual durante `EnsureCoreWebView2Async`, o `WebView2` podia ser anexado após `Release()`. | **Corrigido** |
| **AUD-08** | **P2** | Memória | `MemoryBenchmark.Parallel` | **Overhead de criação/encerramento de threads medido dentro da largura de banda:** `Stopwatch` englobava `new Thread` + `Start()` + `FullSpeed()` + `Join()` em cada repetição (~1–3 ms contra ~5 ms de transferência real em DDR5), subestimando a banda em ~20–40%. Exceção em worker também não era capturada. | **Corrigido** |
| **AUD-09** | **P2** | Rede | `NetworkBenchmark.RunAsync` / `TransferAsync` / `LatencyAsync` | **Redirecionamento HTTP ativo, estouro do teto de 200 MB em rajadas concorrentes e upload sem validação de status:** `AllowAutoRedirect` usava padrão `true`; o teto de 200 MB só era checado a cada 200 ms (podendo exceder dezenas de MB em links rápidos com 4 conexões); `PostAsync` não chamava `EnsureSuccessStatusCode()`; `Dns.GetHostAddressesAsync` não aplicava `_connectTimeout`. | **Corrigido** |
| **AUD-10** | **P2** | Armazenamento | `DiskBenchmark.QueueRun` / `RunIn` / `Sweep` | **Estouro do orçamento de escrita em lote e validações de I/O:** `stopping` era avaliado uma vez por lote IOCP (permitindo até `(depth - 1) * block` acima do teto); transferências curtas (`Bytes != block`) não eram rejeitadas; `GetQueuedCompletionStatusEx` aguardava até 5 s sem responder ao cancelamento; `Sweep` não validava o formato GUID de 32 hex. | **Corrigido** |
| **AUD-11** | **P2** | Pontuação | `BenchmarkScoring.Geo` / `Points` / `Cpu` | **Overflow para `int.MinValue` em valores extremos/infinitos:** `Points(double.PositiveInfinity)` ou razões muito altas convertiam `(int)Math.Round(...)` em `int.MinValue`; `Geo` aceitava peso negativo (`weight == 0`); `Cpu(0, 1000)` ou valores negativos produziam `0`/`NaN`/`int.MinValue`. | **Corrigido** |
| **AUD-12** | **P2** | Persistência | `BenchmarkHistory.Cell` / `Read` / `Write` | **Bypass de proteção contra injeção de fórmulas CSV e risco de arquivo gigante:** `Cell` não tratava `\t`, `\r` nem prefixos com espaço antes de `=+-@` (ex.: `" =1+1"`, `"\t=CMD..."`); `Read` não limitava o tamanho do arquivo JSON; `Write` usava nome fixo `.tmp`. | **Corrigido** |
| **AUD-13** | **P2** | Concorrência | `BenchmarkViewModel.Run` | **Deadlock permanente do módulo em exceção inesperada:** `_gate.Release()` e `IsBusy = false` estavam fora do bloco `finally`; qualquer exceção fora do filtro `when` travava o semáforo permanentemente e impedia novos testes ou `ShutdownAsync`. | **Corrigido** |
| **AUD-14** | **P2** | Estresse (UI) | `BenchmarkViewModel.Stress.cs` (`OnStressTick`) | **Corrida de estado na interface durante estresse:** `OnStressTick` lia `Plan()` dos seletores mutáveis da tela em vez do `plan` em execução, distorcendo barra de progresso e linhas ao vivo se o usuário alterasse os seletores. | **Corrigido** |
| **AUD-15** | **P3** | Sensores | `SensorPanelTelemetry` | **Semente inicial ausente:** `_latest` iniciava `null` mesmo se `SensorPanelViewModel` já tivesse publicado um snapshot antes da assinatura de `PropertyChanged`. | **Corrigido** |
| **AUD-16** | **P3** | CPU | `CpuBenchmark.cs` | **Alocações por iteração em `zlib_c`/`zlib_d`:** cada chamada aloca `MemoryStream` e buffer de saída. Mantido deliberadamente sem alteração para preservar comportamento consistente até a calibração real das referências provisórias de CPU (`WCS-2`). | **Documentado** |

---

## 3. Verificação por subsistema

### 3.1 CPU (`CpuBenchmark.cs`, `Blake2b.cs`, `CpuTopology.cs`)
- **SHA-256 / BLAKE2b / Zlib:** `SHA256.HashData` (CNG) e `Blake2b` (RFC 7693 verificado com vetores oficiais `""`, `"abc"` e multibloco) corretos; Zlib validado com round-trip byte a byte.
- **Topologia e >64 processadores lógicos:** `GetLogicalProcessorInformationEx(RelationProcessorCore)` com `SetThreadGroupAffinity` cobre grupos múltiplos (>64 LPs), P-Cores/E-Cores (`EfficiencyClass`) e SMT.
- **Planos de energia:** `CpuTopology.FullSpeed()` usa `SetThreadInformation(ThreadPowerThrottling)` apenas na thread atual; nenhuma configuração global do Windows é alterada.
- **Threads:** todas em segundo plano (`IsBackground = true`), encerradas com `Volatile.Write(ref stop, 1)` e `Join()` em `finally`.

### 3.2 Gráficos e WebView2 (`GpuBenchHost.cs`, `gpu-bench.html`, `GpuBenchmark.cs`)
- **Isolamento WebView2 reforçado:** `AreHostObjectsAllowed = false`, `AreDevToolsEnabled = false`, `AreDefaultContextMenusEnabled = false`, `AreDefaultScriptDialogsEnabled = false`, `IsBuiltInErrorPageEnabled = false`, `IsPinchZoomEnabled = false`, `IsSwipeNavigationEnabled = false`, `AllowSingleSignOnUsingOSPrimaryAccount = false`, `NavigationStarting` restrito ao `about:blank` inicial, `FrameNavigationStarting` cancelado, `NewWindowRequested` bloqueado, `PermissionRequested` negado, `DownloadStarting` cancelado e `WebResourceRequested` (`*`) respondido com `403 Forbidden`, somados à CSP `default-src 'none'`.
- **Medição WebGL2:** framebuffer interno fixo em `1920 × 1080`, contagem real de cenas concluídas via `gl.fenceSync` (não limitado por VSync), aquecimento de 3 s / 1,5 s descartado, detecção de renderização por software (SwiftShader, WARP, Basic Render Driver), sinalização de adaptador integrado vs. dedicado, detecção de perda de contexto e janela oculta (watchdog de 8 s), liberação explícita de recursos WebGL (`WEBGL_lose_context`) e `Dispose()` do WebView2 ao sair da página.

### 3.3 Memória (`MemoryBenchmark.cs`)
- **Buffers nativos:** `NativeMemory.AlignedAlloc(..., 4096)` sempre liberados em `finally`. Adaptação a memória disponível (`256 MB` > 3 GiB, `128 MB` > 1 GiB, recusa ≤ 1 GiB).
- **Largura de banda:** `Parallel()` reescrito com threads reutilizadas e `Barrier`, eliminando o ruído de criação/join de threads da cronometragem; `SequenceEqual` ancorado em `Volatile.Write(ref _sink, ...)`.
- **Latência:** ciclo hamiltoniano aleatório sobre 64 MB menos o mesmo percurso em 16 KB (L1). *Limitação conhecida:* CPUs com cache L3 ≥ 96 MB (ex.: AMD Ryzen X3D) podem reter parte do buffer de 64 MB em L3.

### 3.4 Armazenamento (`DiskBenchmark.cs`)
- **Segurança máxima aplicada:** criação exclusiva com `CREATE_NEW` e `FILE_FLAG_DELETE_ON_CLOSE`; reabertura assíncrona via `ReOpenFile(keeper, ...)` (zero TOCTOU por caminho); validação de volume fixo, setor divisor de 4096, espaço livre (`arquivo + max(1 GiB, 5%)`), reparse points em toda a cadeia ancestral e `GetFinalPathNameByHandleW`; contabilização exata de `inflight` na IOCP antes de erros/reenvios; verificação de transferências curtas; orçamento de escrita estrito (`<= 5 × tamanho`); `Sweep` restrito a `WinCoreBench-<pid>-<32hex>.tmp` de processos encerrados; nunca utiliza exclusão recursiva nem acesso a dispositivo físico (`\\.\PhysicalDrive*`).

### 3.5 Rede (`NetworkBenchmark.cs`)
- Execução exclusivamente sob demanda (com confirmação na interface), fora do WinCore Score.
- TLS padrão do .NET sem bypass de certificado; `AllowAutoRedirect = false`; timeout de DNS/conexão; teto de 200 MB por direção imposto atomicamente por reserva de orçamento + verificação em cada leitura/escrita; validação HTTP 2xx também no upload; nenhum dado de hardware ou pessoal enviado (payload de zeros e `User-Agent` genérico).

### 3.6 Estresse e Sensores (`StressTest.cs`, `BenchmarkTelemetry.cs`, `SensorPanelTelemetry.cs`)
- **Política endurecida:** todos os modos de estresse (inclusive 1 minuto moderado) exigem leitura térmica válida (`> 0 °C` e `≤ 125 °C`, finita e recente ≤ 8 s) dos componentes selecionados.
- **Limites térmicos:** CPU 95 °C / GPU 85 °C (com margem de início de 10 °C), avaliados no motor a cada 500 ms fora da thread da interface, com `HoldMonitoring` ativo enquanto o teste roda. *Nota de hardware:* CPUs Ryzen 7000 operam até 95 °C por projeto e podem interromper no limite conservador; GPUs AMD e Intel sem leitura térmica integrada ficam bloqueadas para estresse até integração futura de ADLX/IGCL.

### 3.7 Pontuação WCS-1, Histórico e Licenciamento
- Média geométrica ponderada (`30% CPU / 30% GPU / 25% Disco / 15% RAM`), pesos renormalizados sem estimativa para componentes ausentes, e marcação `provisional` consistente na interface, histórico e exportações JSON/CSV.
- Exportação CSV protegida contra injeção de fórmulas inclusive com espaços, `\t` e `\r` à esquerda; gravação atômica com arquivo temporário único; recuperação de JSON corrompido ou > 16 MiB para `.bad`.
- Licenciamento conferido: `Microsoft.Web.WebView2` (`1.0.4370.26`) com `LICENSE` e `NOTICE` em `distribution/Licencas/` (copiados para `Licencas\` na publicação pelo `WinCoreManager.csproj`), `NOTICE-StellarHub.md` (GPL-3.0) e `THIRD-PARTY-NOTICES.md` atualizados; `Blake2b.cs` é implementação gerenciada própria sem dependência externa.

---

## 4. Validação e testes de regressão

Distinção rigorosa do que foi validado:

1. **Testes unitários e adversariais (executados e aprovados):**
   - `BenchmarkScoringTests`: pesos WCS-1, valores extremos (`+Infinity`, `NaN`, `1e30`), pesos negativos e entradas `<= 0`.
   - `BenchmarkCpuTests`: vetores RFC 7693 do BLAKE2b, parser de topologia híbrida/multi-grupo, round-trip zlib e cancelamento.
   - `BenchmarkMemoryTests`: adaptação de buffer à RAM disponível e ciclo completo do pointer chase.
   - `BenchmarkHistoryTests`: gravação atômica, recuperação `.bad`, teto de 300 registros e proteção CSV contra fórmulas com espaços, `\t` e `\r`.
   - `BenchmarkGpuAndTelemetryTests`: limpeza ANGLE, detecção de software, aviso de notebook híbrido, rejeição de temperaturas inválidas (`0 °C`, `NaN`, `250 °C`) e seleção do pico térmico (`Max`).
2. **Testes simulados (executados e aprovados):**
   - `BenchmarkStressTests`: bloqueio de todos os modos sem sensores (inclusive 1 min moderado), rejeição de `NaN`/`<= 0`/`Minutes <= 0`, parada por temperatura, perda de sensor, erro de cálculo, falha de GPU e cancelamento usando `FakeTelemetry` e `FakeGpu`.
   - `BenchmarkViewModelTests`: exclusão mútua, timeout, pontuação parcial/provisória, tradução `pt-BR`/`en-US` e liberação garantida do semáforo em exceção inesperada.
3. **Testes de integração local leves (executados e aprovados):**
   - `BenchmarkDiskTests`: I/O real sem buffer + `ReOpenFile` + IOCP com arquivo de 1 MiB, orçamento estrito (`<= 5 MiB`), recusa de junction (`mklink /J`), preservação de arquivos do usuário e `Sweep` estrito por PID + GUID.
   - `BenchmarkNetworkTests`: servidor `HttpListener` em loopback verificando rejeição de redirecionamento HTTP 302 e respeito estrito ao `CapBytes` sob 4 conexões concorrentes.
4. **Resultados consolidados (2026-12-03, ambiente `TEMP` padrão, compilação com 0 avisos e 0 erros):**
   - **Suíte Benchmark direcionada (pós-correções finais):** **43 aprovados, 0 falhas, 0 ignorados** (7 s).
   - **Rodada consolidada serial da suíte completa do PR (`xUnit.ParallelizeTestCollections=false`):** **1717 aprovados, 3 ignorados** (testes de quarentena multi-volume) e 1 falha inicial no novo teste de rede (que detectou cancelamento prematuro em `NetworkBenchmark.Reserve`, imediatamente corrigido e revalidado na rodada de 43/43 do Benchmark; nenhuma regressão nos demais 1675 testes do projeto).
5. **Funcionalidades NÃO homologadas em hardware real nesta auditoria:**
   - Benchmarks intensivos completos (CPU, GPU WebView2 real, RAM 256 MB, Disco 1–4 GB, Rede em `speed.cloudflare.com`) e testes reais de estresse — conforme restrição explícita da auditoria.
   - Calibração das referências provisórias de CPU (`WCS-1` → `WCS-2`).
   - Validação em notebooks híbridos (Intel/AMD + NVIDIA), GPUs AMD/Intel e sistemas com > 64 processadores lógicos.

---

## 5. Limitações remanescentes e riscos residuais

- **Referências de CPU provisórias:** `WCS-1` segue devidamente sinalizado como provisório até calibração em hardware de referência.
- **GPUs AMD e Intel no estresse:** sem leitura térmica integrada (ADLX/IGCL), o estresse gráfico permanece corretamente bloqueado nessas GPUs por segurança.
- **Cache L3 grande (X3D):** o buffer de latência de 64 MB pode caber parcialmente em L3 de 96 MB+, reduzindo a latência medida nesses processadores.
- **Fechamento da janela (`MainWindow.Closed`):** o manipulador `Closed += async` inicia `ShutdownAsync()`, mas o encerramento do processo WPF pode concluir antes do término de `await`; os arquivos de disco permanecem protegidos por `FILE_FLAG_DELETE_ON_CLOSE` e as threads são `IsBackground = true`.
- **Resíduos descartáveis:** nenhum artefato temporário da auditoria permaneceu em disco.

---

## 6. Recomendações para homologação real

1. Executar o Benchmark Completo em máquina de referência (desktop Windows 11 com SSD NVMe, GPU dedicada e sensores elevados/SensorHost) para calibrar as referências de CPU e promover a metodologia para `WCS-2`.
2. Validar o host WebView2 em hardware real (GPU NVIDIA dedicada, AMD, Intel integrada e notebook híbrido), conferindo renderizador ANGLE, aviso de adaptador e encerramento limpo dos processos `msedgewebview2.exe` ao trocar de aba e fechar o aplicativo.
3. Validar em bancada controlada a proteção térmica do estresse (CPU e GPU NVIDIA com NVML), confirmando parada antes de throttling severo e comportamento em CPUs Ryzen 7000.
4. Planejar integração futura de leitura térmica para GPUs AMD/Intel (ADLX/IGCL) antes de liberar estresse gráfico nessas placas.

---

## 7. Parecer final

**APTO COM RESSALVAS PARA HOMOLOGAÇÃO REAL**

Todas as falhas críticas/altas (P1) e médias (P2) comprovadas durante a auditoria — em especial segurança do armazenamento (`ReOpenFile`, contabilização IOCP, orçamento exato), bloqueio do estresse sem sensores térmicos e validação de leituras térmicas, hardening do WebView2, precisão do benchmark de memória, teto/redirecionamentos de rede, overflow de pontuação, CSV injection e deadlock do ViewModel — foram corrigidas e cobertas por testes de regressão. O PR #16 permanece em rascunho pronto para a etapa de homologação em hardware real, respeitando as ressalvas documentadas na seção 5.
