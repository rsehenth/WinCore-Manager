# Calibração do WinCore Score — metodologia WCS-2

Este documento define **como** as referências do WinCore Score são calibradas com o próprio motor do WinCore e **quando** a
metodologia WCS-2 pode entrar em vigor. O estado atual está registrado em [BENCHMARK.md](BENCHMARK.md) (seção 3) e no catálogo
de referências (`BenchmarkMethodology`: slots `WCS-1` medidos com origem e estado, slots `WCS-2` aguardando calibração).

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
| `AwaitingCalibration` | Slot definido, aguardando medição com o próprio motor | Todos os 19 slots da WCS-2 |
| `Inherited` | Herdada do StellarHub 3.0.0 com método idêntico (mesma cena no mesmo WebView2; mesma E/S IOCP; cópia nativa) | GPU, memória e disco da WCS-1 |
| `Provisional` | Os kernels desta implementação diferem dos do motor de origem | Processador da WCS-1 (BLAKE2b gerenciado e zlib-ng contra os C do CPython; SHA-256 CNG contra o `hashlib`) |
| `Calibrated` | Medida com o próprio WinCore em hardware de referência documentado | Nenhuma — é o objetivo da WCS-2 |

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
