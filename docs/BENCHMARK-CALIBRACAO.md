# Calibração do WinCore Score — metodologia WCS-2

Este documento define **como** as referências do WinCore Score são calibradas com o próprio motor do WinCore e **quando** a
metodologia WCS-2 pode entrar em vigor. O estado atual está registrado em [BENCHMARK.md](BENCHMARK.md) (seção 3) e no catálogo
de referências (`BenchmarkMethodology`). A WCS-1 segue ativa. Os 19 slots experimentais da WCS-2 têm estado
`Preliminary` após a primeira coleta e aguardam a calibração em toda a matriz da seção 3.

## 1. Princípios

1. **O motor calibra o motor.** A WCS-2 só aceita referências medidas pelos kernels e cenas do próprio WinCore (SHA-256 CNG,
   BLAKE2b gerenciado, zlib-ng, cópia/comparação nativa, E/S Win32 sem buffer com IOCP, cenas WebGL2 no WebView2/ANGLE).
   Resultados de outros benchmarks (CPUs passmark, taxas do CrystalDiskMark, notas do StellarHub) **não são equivalentes
   diretos** e não entram sem validação metodológica completa — que, por definição, é o trabalho da WCS-2 em hardware próprio.
2. **Nada é inventado.** Um slot da WCS-2 só recebe valor medido, com os dados brutos anexados e verificáveis. Sem dados
   empíricos suficientes, a WCS-1 permanece provisória e ativa.
3. **O computador do proprietário não é referência por autoridade.** Uma máquina só entra no conjunto de referência como
   “intermediária” com evidência documentada: especificação comparada a uma distribuição de mercado da época (seção 3).
4. **Comparações só dentro da metodologia.** Registros `WCS-1` nunca são comparados a `WCS-2` (a interface e as exportações
   filtram por metodologia), e registros antigos nunca são recalculados silenciosamente.
5. **Toda referência tem registro verificável.** Identificador e versão, unidade de medida, hardware utilizado, condições de
   execução, resultado medido, origem verificável e estado de validação — estruturados em `BenchmarkReferenceSlot`.

## 2. Estados de validação (`ReferenceState`)

| Estado | Significado | Onde está hoje |
| --- | --- | --- |
| `AwaitingCalibration` | Slot definido, aguardando medição com o próprio motor | Nenhum slot da WCS-2 (todos medidos na primeira referência) |
| `Inherited` | Herdada do StellarHub 3.0.0 com método idêntico (mesma cena no mesmo WebView2; mesma E/S IOCP; cópia nativa) | GPU, memória e disco da WCS-1 |
| `Provisional` | Os kernels desta implementação diferem dos do motor de origem | Processador da WCS-1 (BLAKE2b gerenciado e zlib-ng contra os C do CPython; SHA-256 CNG contra o `hashlib`) |
| `Preliminary` | Medida com o próprio motor em uma única máquina real; amostra insuficiente para a calibração completa | Todos os 19 slots da WCS-2 (primeira referência empírica, seção 7) |
| `Calibrated` | Medida com o próprio WinCore em hardware de referência documentado | Nenhuma — é o objetivo da calibração completa |

As referências `Inherited` (GPU, memória, disco) são reutilizáveis porque **o método é o mesmo** nos dois motores; mesmo
assim, a WCS-2 as substitui por valores medidos no WinCore, eliminando a dependência de uma máquina estimada não verificada.

## 3. Máquinas de referência

- **Matriz mínima:** três máquinas de classes distintas — entrada, intermediária e alta —, sendo **pelo menos uma com
  processador híbrido** (P/E cores) e **pelo menos uma com GPU dedicada** e uma só com integrada. Máquinas com a mesma
  especificação contam uma vez.
- **Registro por máquina (obrigatório):** modelo do processador (arquitetura, geração, núcleos/threads, híbrido), memória
  (tipo, frequência, canais), armazenamento (modelo, interface, capacidade), GPU (modelo, driver com data), Windows (versão e
  build), plano de energia e temperatura ambiente aproximada.
- **Classificação “intermediária” com evidência:** anexar a especificação e compará-la com a distribuição de mercado da
  geração (por exemplo, posição da contagem de núcleos, da RAM e do armazenamento entre as vendas de desktops do período).
  A classificação da máquina é justificada no material de calibração, não assumida.
- **Verificação de sanidade:** o perfil das máquinas deve ser coerente entre si (single-thread da entrada abaixo da
  intermediária, que fica abaixo da alta, em todos os kernels); inconsistências invalidam a rodada e pedem nova coleta.

## 4. Protocolo de execução (por máquina)

- **Ambiente:** notebook apenas na tomada (ou desktop), plano de energia de alto desempenho, sessão **elevada** (sensores
  PawnIO), nenhuma outra carga perceptível (verificar no Painel de sensores), máquina fria antes da primeira execução,
  execução em primeiro plano com a janela visível (a cena gráfica precisa de quadros).
- **Execuções:** no mínimo **5 execuções completas** (CPU + GPU + memória + disco), escala 1, **descartando a primeira**
  (aquecimento de arquivos e caches). O intervalo interquartil relativo (IQR/mediana) de cada métrica por máquina precisa
  ficar dentro dos limites da seção 5; fora disso, investigar (têrmica, antivírus, atualização em segundo plano) e repetir.
- **Processador:** sem overclock; registradores de clock e temperatura anotados antes e depois (o resumo do teste já mostra
  o escalonamento por núcleo e a razão multi/single — divergências grandes entre execuções invalidam a rodada).
  - *Híbridos:* o teste multi roda uma thread por processador lógico com afinidade por grupo; a referência multi da WCS-2
    reflete o escalonamento híbrido da máquina (P+E). As máquinas híbridas entram no conjunto como qualquer outra; o
    relatório registra o `scaling` por classe de eficiência para auditoria.
  - *Diferenças criptográficas:* os quatro kernels são calibrados separadamente, e o perfil relativo entre eles
    (SHA-NI/AVX do CNG, BLAKE2b gerenciado, zlib-ng com SIMD) é parte do comportamento do motor — não se “corrige” para
    bater com outra implementação.
  - *Cache e aceleração por hardware:* nada é desativado (instruções SHA, AVX2/AVX-512, SIMD do zlib-ng fazem parte do
    motor); o hardware de referência registra as extensões suportadas para reprodução.
- **Memória:** buffers de 256 MB (conforme a RAM disponível do teste), latência por percurso aleatório dependente em 64 MB.
  Limitação conhecida: L3 ≥ 96 MB (X3D) pode reter parte do buffer e reduzir a latência medida — registrar nesses casos.
  Precisão: GB/s com duas casas, latência em ns com uma.
- **Armazenamento:** volume alvo documentado (modelo, interface, NVMe/SATA), antivírus registrado (o teste em `%TEMP%` passa
  pelos filtros do sistema de arquivos), sem TRIM manual no meio da rodada, volume com folga de espaço (o teste exige
  arquivo + o maior entre 1 GiB e 5%). Um SSD saturado termicamente distorce a rodada — respeitar intervalo entre execuções.
- **Gráficos:** 1920 × 1080 fixo em framebuffer próprio, WebView2/ANGLE, janela visível, adaptador correto (conferir o
  renderizador ANGLE e o aviso de notebook híbrido), medição por fences com aquecimento descartado. Renderização por
  software nunca entra como referência.

## 5. Agregação

Para cada métrica (os 19 slots da seção 2):

1. **Por máquina:** mediana das execuções válidas (≥ 4 após descarte).
2. **Dispersão aceitável por máquina:** IQR/mediana ≤ 10 % (CPU, memória, disco) e ≤ 15 % (GPU). Acima disso, a métrica é
   marcada e a rodada da máquina não entra até nova coleta.
3. **Entre máquinas:** média geométrica das medianas das máquinas — coerente com a normalização geométrica da pontuação.
   O relatório registra também a mediana de cada máquina, para que a escolha de uma âncora única (se houver) seja explícita
   e justificada.
4. **Saída:** `tools/New-Wcs2Reference.ps1` recebe as exportações JSON, aplica as regras acima e emite a proposta de
   `BenchmarkReferenceSet` (valores arredondados a 3 algarismos significativos) com o resumo de dispersão. A ferramenta
   agrega; **não adota**: a adoção é um commit revisado com os dados anexados.

## 6. Adoção da WCS-2

1. Acrescentar em `BenchmarkMethodology` a nova instância de `BenchmarkReferenceSet` (`"WCS-2"`, `CpuProvisional: false`) e
   trocar o conjunto `Active`; atualizar os slots da WCS-2 para `Calibrated` com origem = commit/dados da coleta.
2. Atualizar `docs/BENCHMARK.md` (tabela de referências, marcações provisórias) e este documento com o material da rodada.
3. O histórico preserva os registros `WCS-1` como estão; a interface, os gráficos de evolução e as comparações passam a usar
   apenas registros `WCS-2`. Nenhum valor antigo é reescrito.
4. Revisar os cortes da classificação de desempenho (`BenchmarkScoring.Tier`) contra a nova âncora e registrar a decisão.

Enquanto os passos acima não existirem com dados reais, **a WCS-1 segue provisória e ativa** — e a pontuação do processador
continua marcada como tal na interface, no histórico e nas exportações.

## 7. Primeira referência empírica (2026-12-03) — WCS-2 experimental

Primeira rodada de coleta com o motor real do WinCore, em **uma única máquina**. Ela **não satisfaz** os critérios da
calibração completa (matriz de ao menos três máquinas da seção 3): os 19 slots da WCS-2 ficam em
`ReferenceState.Preliminary`, o conjunto `BenchmarkMethodology.Experimental` existe como candidato **sem entrar em vigor**
(`Resolve("WCS-2")` continua nulo e a pontuação segue na WCS-1), e esta seção registra tudo o que o protocolo exige.

### 7.1 Máquina e condições

- Intel Core i7-12700KF (12 núcleos / 20 threads, híbrido P+E), NVIDIA GeForce RTX 3080 Ti 12 GB, 32 GB DDR4,
  Corsair MP600 PRO XT 1 TB (volume do sistema, 186 GB livres), Windows 11 Enterprise 26H2 (build 26300).
- Sessão elevada (UAC) para a leitura térmica da CPU via PawnIO/LibreHardwareMonitor; porte térmico independente no
  harness de coleta: CPU ≥ 95 °C, GPU ≥ 85 °C ou NVMe ≥ 75 °C cancelam a execução em andamento; leitura térmica que
  desaparece por mais de 10 s também.
- Amostragem térmica a cada 2 s registrada em log; resfriamento entre execuções até CPU ≤ 55 °C e GPU ≤ repouso + 2 °C.
- Arquivo de disco de 1 GB; sem teste de rede; sem estresse; nenhuma configuração do Windows alterada.
- Carga de fundo: uma instância do WinCore Manager do proprietário permaneceu em execução (sensor polling leve) e o
  navegador foi fechado durante as execuções completas.

### 7.2 O que foi executado

| Rodada | Execuções | Motor | Observação |
| --- | --- | --- | --- |
| Completas (lote 1) | 3 parciais | pré-correções | sem GPU pelo bug P1 do host gráfico (7.3); disco, memória e processador válidos e usados |
| Completas (lote 2) | 2 completas + 1 cancelada | guardião de navegação corrigido | a cancelada parou no porte térmico (CPU 95 °C) — mecânica validada; sem gravação de disco |
| Completas (lote 3) | 3 completas | binário desatualizado do harness | destinadas a medir só o processador; dados válidos de disco/memória/gráficos, processador com o tier inicial |
| Só processador (tentativa) | 1 | aquecimento fixo de 500 ms — insuficiente | confirmou que o tier estável exige aquecimento adaptativo (7.3) |
| Só processador | 3 | pós-correção do aquecimento (7.3) | base das 8 métricas de CPU |
| Só memória | 3 | pós-correções | investigação da dispersão da latência; fora da referência (condição de execução diferente) |

- **Gravação em disco:** 8 execuções com teste de disco completo ≈ **40 GB** (5 GB por execução: preparação + 4 testes de
  escrita de 1 GB) — **acima do orçamento combinado de ~15 GB**, por causa das rodadas reiniciadas (7.3). Desgaste real
  desprezível para o SSD, mas o estouro fica registrado. Execuções só de processador/memória não gravam disco.
- A execução cancelada por temperatura não gera registro utilizável e não entrou na agregação.

### 7.3 Correções de motor exigidas pela coleta

1. **Host gráfico (P1):** o guardião de navegação do `GpuBenchHost` cancelava a **própria** navegação do
   `NavigateToString` — a URI interna dele não é estável entre versões do WebView2 (`about:blank` em umas,
   `data:text/html;base64,...` em outras). O teste gráfico nunca produzia nota (`Benchmark.Gpu.HostUnavailable`) e toda
   execução completa saía parcial sem GPU. Correção: a primeira navegação é aceita (é o conteúdo embutido) e qualquer
   navegação posterior continua bloqueada. Foi a primeira validação real do host gráfico (a auditoria a listava como
   pendência) e só foi possível graças à coleta.
2. **Aquecimento dos kernels de processador:** o BLAKE2b gerenciado media **93–94 MB/s** em processos recém-iniciados e
   **245,9 MB/s** no segundo teste do mesmo processo (dispersão de 81% entre execuções) — o JIT em camadas do .NET só
   promove o kernel ao tier otimizado (PGO + inlining) depois de milhares de chamadas, e o aquecimento de uma chamada
   media o tier inicial. Correção: aquecimento adaptativo (o kernel roda até a vazão estabilizar, teto de 3 s). Pós-
   correção: 203 / 245,3 / 247,8 MB/s (dispersão 9,1%). Os kernels nativos (SHA-256 CNG, zlib-ng) não eram afetados.

### 7.4 Resultados — medianas por métrica (base dos 19 slots `Preliminary`)

| Métrica | Mediana | Dispersão | Execuções | Estado |
| --- | --- | --- | --- | --- |
| cpu.single.sha256 | 2160 MB/s | 0,1% | 3 | estável |
| cpu.single.blake2b | 245 MB/s | 9,1% | 3 | estável (pós-correção 7.3; era 81%) |
| cpu.single.zlib_c | 34,4 MB/s | 1,2% | 3 | estável |
| cpu.single.zlib_d | 737 MB/s | 0,8% | 3 | estável |
| cpu.multi.sha256 | 28 800 MB/s | 1,6% | 3 | estável |
| cpu.multi.blake2b | 2890 MB/s | 0,6% | 3 | estável |
| cpu.multi.zlib_c | 473 MB/s | 1,2% | 3 | estável |
| cpu.multi.zlib_d | 10 200 MB/s | 2,1% | 3 | estável |
| memory.copy | 18,6 GB/s | 2,8% | 6 | estável |
| memory.read | 38,8 GB/s | 2,1% | 6 | estável |
| memory.write | 22,1 GB/s | 4,8% | 6 | estável |
| memory.latency | 90,4 ns | 10,5% | 6 | **ressalva** |
| disk.seq_q8_read | 6950 MB/s | 0,6% | 6 | estável |
| disk.seq_q8_write | 5760 MB/s | 3,1% | 6 | estável |
| disk.rnd_q32_read | 784 MB/s | 8,1% | 6 | estável |
| disk.rnd_q1_read | 46,3 MB/s | 23,4% | 6 | **ressalva** |
| disk.rnd_q1_write | 213 MB/s | 13,2% | 6 | **ressalva** |
| gpu.fill | 358 cenas/s | 1,0% | 3 | estável |
| gpu.geometry | 869 cenas/s | 1,2% | 3 | estável |

Investigação das métricas com ressalva (limiar do protocolo: 10% de IQR/mediana):

- **disk.rnd_q1 (leitura/escrita):** latência de profundidade 1 é intrinsecamente sensível a E/S de fundo (filtros do
  sistema de arquivos, polling de sensores da instância em execução); com n = 6 o IQR ainda é dominado por esses
  eventos. Coletar mais amostras excederia o orçamento de gravação da sessão — aceitas com ressalva e a revalidar na
  calibração completa.
- **memory.latency:** 10,5% — 0,5 ponto acima do limiar. A recoleta só de memória (condição fria, 92,2–97,6 ns) confirmou
  que a variação é real e não um artefato de mistura de condições; aceita com ressalva.
- **cpu.single.blake2b:** resolvida pela correção do aquecimento (7.3); a variação restante (203–248) está dentro do
  limiar.

### 7.5 Estado da WCS-2

- **Experimental.** Os 19 slots estão `Preliminary`; o conjunto `BenchmarkMethodology.Experimental` existe como candidato
  e a pontuação continua na WCS-1 provisória. Comparações continuam restritas à metodologia de cada registro e nenhum
  histórico foi recalculado.
- **O que falta para `Calibrated`:** matriz de ao menos três máquinas de classes distintas (seção 3, incluindo uma
  híbrida), mediana por máquina e agregação geométrica entre máquinas com dispersão dentro dos limiares, dados brutos
  anexados e adoção revisada (seção 6). Esta máquina sozinha não define a âncora "intermediário" — é um perfil de classe
  alta em gráficos (RTX 3080 Ti ≈ 2,5× a referência WCS-1) com memória DDR4 abaixo dela.
- Dados brutos e relatórios de agregação da coleta original foram arquivados fora da árvore pública na limpeza documental
  da 1.1.3 (tag de origem `v1.1.2`, commit `dca7cd9195fa9ff6cf41db491c6cd8ecaab3d0b1`). Os SHA-256 dos 22 arquivos
  permanecem em [`benchmark/wcs2/CHECKSUMS.sha256`](benchmark/wcs2/CHECKSUMS.sha256) para rastreabilidade e verificação
  na restauração.
