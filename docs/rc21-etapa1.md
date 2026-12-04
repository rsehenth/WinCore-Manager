# WinCore Manager — RC.21, Etapa 1

## Base e protocolo

A referência é o commit `ef817d17ff228d847b1006c7a82527ad0307784e`, confirmado como alvo da tag remota `v1.0.0-rc.20` e de `origin/main` no início. A observação do proprietário foi de aproximadamente 192,8 MB no Gerenciador de Tarefas, com CPU, disco e rede em zero no instante da captura. A coluna de memória e as condições dessa captura não foram registradas. Ela motivou a investigação de retenção, mas não permite diagnosticar vazamento ou compará-la diretamente aos resultados abaixo.

Os dois binários foram compilados em Release x64, como candidatos dependentes do runtime instalado, com os mesmos parâmetros de execução. A RC.20 foi compilada em worktree temporário a partir do commit oficial. O perfil foi executado em Windows build 26300, .NET 10.0.15, 12 núcleos e 20 processadores lógicos, 31,8 GiB de RAM, sessão padrão, escala de 100%, janela de 1280 × 820 DIPs e tema Dark. Cada execução iniciou um processo novo, em uma cópia descartável com configurações e banco SQLite portáteis. A verificação de atualização no arranque e a expiração do histórico foram desativadas apenas nas cópias de medição. A cache de arquivos do sistema permaneceu aquecida entre reinícios. Houve um piloto e uma série alternada das duas versões.

O coletor foi carregado por `DOTNET_STARTUP_HOOKS` apenas para a medição. Ele acompanha os contadores do processo a cada 500 ms e mede a fila da Dispatcher a cada 200 ms, na prioridade `Input`. Cada execução prevê 4 s de aquecimento após o primeiro quadro do Painel, 6 s em repouso, três ciclos de navegação e 8 s no Painel após o último ciclo. Cada página tem permanência mínima de 450 ms, com 1.400 ms para Sensores e Central de Apps. O percurso passa por Atualizações, Manutenção, Desinstalador, Inicialização, Limpeza, Tweaks, Privacidade, Meu Computador, Sensores, Central de Apps, Histórico e Painel. A navegação usou os mesmos `NavItem` da interface sem executar comandos de alteração do sistema.

O tempo de abertura vai do início do processo até a janela utilizável após o splash. A métrica de navegação vai da seleção ao primeiro callback de renderização com o conteúdo da página disposto. Uma rodada complementar usa marcadores de disponibilidade ou término da consulta, amostrados com resolução de 50 ms e limite de 3 s por página. Esses dois indicadores medem a apresentação da página e a prontidão da consulta separadamente. A fila da Dispatcher mede o tempo para processar um item de prioridade `Input`. O pico de CPU é o maior intervalo amostrado, normalizado pelos 20 processadores lógicos.

Os indicadores de memória incluem Working Set, Private Working Set (`PROCESS_MEMORY_COUNTERS_EX2`), Private Bytes, tamanho do heap após o último GC e `GC.GetTotalMemory(false)` como estimativa atual dos objetos gerenciados. As alocações e as coletas por geração são deltas da rodada. Os bytes de leitura e gravação são contadores de I/O do processo e podem incluir operações satisfeitas pela cache. O coletor identifica descendentes pelos PIDs de origem. Auxiliares próprios são contabilizados separadamente dos descendentes do Windows e de ferramentas externas. Processos que iniciaram e terminaram entre amostras podem escapar à contagem.

Após as medições da navegação, uma prova isolada resolve e copia os pixels das 40 imagens em `Assets/AppLogos` pela cadeia WPF. Ela mede o total decodificado segundo o formato, largura e altura reais de cada imagem. Esse total não representa o consumo global do processo. Os resultados da prova isolada ficam fora dos agregados do percurso normal.

## Hipóteses e mudanças

1. **Trabalho duplicado ao voltar ao Painel.** A seleção do item e o evento `DashboardPage.Loaded` chamavam `Dashboard.Refresh()` na mesma transição. O teste com a janela WPF e histórico fictício registrou duas chamadas a `RecentAsync(5)` na RC.20 e espera uma. A chamada de navegação fica com `DashboardPage.Loaded`, que também atualiza os eventos e garante o inventário. O caminho do arranque após a política de retenção e as atualizações por término de operações continuam separados. [MainViewModel](../src/WinCoreManager/ViewModels/MainViewModel.cs) · [DashboardPage](../src/WinCoreManager/Views/DashboardPage.xaml.cs)
2. **Superfícies maiores que os cartões.** Os 40 PNGs de 256 × 256 eram decodificados em resolução integral pelos recursos usados nos cartões. O WPF passa a decodificá-los em 128 × 128 com o mesmo arquivo, URI, proporção e transparência. A área interna do cartão padrão é de 26 DIPs. 128 pixels cobrem essa área até escala de 400%, e o tamanho do cartão permanece o mesmo. O teste confere os bytes originais do pacote, as dimensões decodificadas, o compartilhamento do recurso, o estado congelado e os fallbacks existentes. [Icons.xaml](../src/WinCoreManager/Themes/Icons.xaml) · [Testes dos logos](../tests/WinCoreManager.Tests/AppCenterLocalLogoAssetsTests.cs)

## Investigação e oportunidades arquivadas

| Área | Evidência e limite |
| --- | --- |
| Arranque, serviços e páginas | A composição instancia os ViewModels do shell, enquanto os templates das páginas são aplicados pela seleção. O Painel usa o inventário de hardware e o histórico. Medir custos individuais de cada dependência antes de alterar o escopo de DI ou adiar dados usados no primeiro quadro. |
| Inscrições, cancelamento e timers | Revisados os pontos `Loaded` e `Unloaded` das páginas de Atualizações, Sensores, Manutenção e Desinstalador. A assinatura dos sensores é cancelada ao sair quando não tem consumidor no Benchmark. O ticker de Manutenção e a poll de recibos do WinGet dependem do estado da operação. A cadeia de observação térmica e a recuperação permanecem intactas. |
| Registro, WMI/CIM, inventários e arquivos | O fluxo dispara leituras de inventário e de Registro e pode consultar WMI ou iniciar auxiliares externos do Windows. Uma rota curta confunde a abertura de página com dados já aquecidos. O inventário e suas informações seguem íntegros. A precedência dos ícones locais e a enumeração de diretórios de instalação foram mantidas. |
| Coleções, Dispatcher e virtualização | Há virtualização nas tabelas do Desinstalador, Inicialização e Drivers e na lista de resultados da Central de Apps. Os cartões agrupados usam outro layout. Qualquer mudança de virtualização nessa área exige medir navegação, rolagem, teclado e layout antes de manter a mudança. |
| SQLite e retenção | A consulta redundante do histórico do Painel foi isolada com o contador de chamadas. Retenção, auditoria, recibos e estrutura de SQLite permanecem intactos. A abertura inicial pode consultar antes e depois da expiração do histórico, um fluxo distinto do retorno ao Painel. |
| Limpeza, Tweaks e consumo em segundo plano | A rota exerceu a navegação read-only. A abertura progressiva de Limpeza, a separação das consultas em Tweaks e as mudanças de ciclo de vida da bandeja pertencem às Etapas 3, 4 e 6. |

### Candidato da Limpeza arquivado

O rastreio de alocações do runtime observou strings e objetos de enumeração de arquivos durante a atividade posterior à navegação. A rodada de prontidão localizou o início desse trabalho entre as visitas a Limpeza e Tweaks. Na Limpeza, a comparação com raízes protegidas reconstruía prefixos por entrada. Um protótipo calculou os prefixos uma vez e reduziu de 1.523.712 bytes a zero as alocações de 3.072 verificações controladas. Em duas rodadas por candidato com duas passagens por Limpeza, Sensores e Painel, as alocações do processo caíram de cerca de 454 para 338 MiB e o p95 da fila da Dispatcher passou de 42 para 103 ms. O percurso completo com o protótipo também mostrou p95 acima da RC.20. O candidato foi retirado da entrega diante desse sinal de responsividade. O código de proteção e o fluxo da Limpeza voltaram à mesma revisão usada na RC.20.

## Comparação em Release

Três processos novos por versão, na ordem RC.20, RC.21, RC.21, RC.20, RC.20 e RC.21. Cada execução teve 89–92 amostras em 46–47 s. Os valores abaixo são medianas por rodada. Para memória em repouso e após os ciclos, cada rodada contribui com a mediana das amostras da fase. O comparativo usa o candidato com as duas otimizações entregues. As rodadas do candidato da Limpeza e a verificação adicional da RC.20 estão no comparativo arquivado.

| Métrica do processo principal | RC.20 | RC.21 |
| --- | ---: | ---: |
| Working Set em repouso / após os ciclos, MiB | 213,81 / 316,27 | 209,19 / 310,56 |
| Working Set privado em repouso / após os ciclos, MiB | 88,92 / 146,99 | 86,90 / 140,43 |
| Private Bytes em repouso / após os ciclos, MiB | 150,30 / 202,90 | 148,39 / 194,09 |
| Heap após último GC em repouso / após os ciclos, MiB | 14,13 / 44,63 | 11,30 / 43,58 |
| Estimativa gerenciada atual em repouso / após os ciclos, MiB | 20,18 / 33,76 | 20,15 / 31,82 |
| Alocações acumuladas durante a rodada, MiB | 2.038,38 | 2.030,34 |
| Coletas G0 / G1 / G2 por rodada | 172 / 37 / 8 | 172 / 36 / 9 |
| CPU média normalizada / pico amostrado | 5,36% / 11,46% | 5,37% / 14,21% |
| Tempo de CPU acumulado por rodada, s | 49,73 | 50,48 |
| Pico de handles / threads | 1.435 / 34 | 1.101 / 34 |
| I/O após a abertura, leitura / gravação, MiB | 2,37 / 0,15 | 2,37 / 0,15 |
| Abertura do Painel após splash, ms | 3.420 | 3.353 |
| Quadro de navegação, p95 por rodada, ms | 185 | 209 |
| Fila da Dispatcher, p95 por rodada, ms | 127 | 128 |
| Superfícies dos 40 logos, MiB | 10,00 | 2,50 |

No retorno ao Painel ao fim de cada ciclo, Private Bytes apresentou medianas de 180,27 → 199,97 → 203,20 MiB na RC.20 e 176,52 → 193,72 → 198,52 MiB na RC.21. Houve crescimento nas duas versões durante os ciclos e alocações ao longo dos 8 s finais. A série não estabelece estabilização de longo prazo. Após os ciclos, as medianas da RC.21 ficaram 5,7 MiB abaixo em Working Set, 6,6 MiB em Working Set privado e 8,8 MiB em Private Bytes. Os ganhos atribuídos diretamente ao código são a consulta única ao retornar ao Painel e a redução de 7,5 MiB nas superfícies decodificadas dos 40 logos. A série não demonstrou ganho de CPU, I/O ou abertura.

Nas amostras houve zero descendentes próprios do WinCore nas duas versões. O agregado do aplicativo e de seus auxiliares próprios coincide com o principal nesse cenário. Os maiores Working Sets simultâneos dos descendentes externos somaram medianas de 141,36 e 151,79 MiB, respectivamente. Essa soma pode contar páginas compartilhadas mais de uma vez. A série observou WinGet, PowerShell e outros processos do Windows. Ela não exercita o serviço avançado de sensores, WebView2 de Benchmark ou operações delegadas.

| Primeira apresentação do conteúdo, mediana em ms | RC.20 | RC.21 |
| --- | ---: | ---: |
| Atualizações / Manutenção / Desinstalador | 141 / 157 / 48 | 125 / 172 / 57 |
| Inicialização / Limpeza / Tweaks | 44 / 32 / 35 | 50 / 38 / 41 |
| Privacidade / Meu Computador / Sensores | 39 / 45 / 145 | 62 / 60 / 200 |
| Central de Apps / Histórico / retorno ao Painel | 147 / 32 / 92 | 264 / 50 / 86 |

A RC.21 apresentou p95 de quadro maior no percurso completo. A Central de Apps foi mais lenta quando visitada após as demais páginas. No teste focado de duas rodadas por versão com o percurso Central de Apps → Painel, a mediana da primeira abertura foi 456 ms na RC.20 e 442 ms na RC.21. O teste focado não reproduziu a piora do percurso completo. A diferença do percurso geral permanece em acompanhamento. Os tempos de abertura do aplicativo se sobrepõem entre rodadas, de 3.316 a 3.440 ms na RC.20 e de 3.344 a 3.404 ms na RC.21.

Na rodada complementar de prontidão, a primeira leitura de Inicialização terminou em cerca de 1,51 s e 1,55 s. Limpeza e Tweaks excederam o limite de 3 s nas duas versões. Os marcadores de Meu Computador, Sensores e Histórico já estavam presentes no primeiro quadro. A disponibilidade da Central de Apps foi observada em 138 e 224 ms. Cada versão teve uma rodada complementar. Esses valores localizam trabalho assíncrono e não sustentam uma tendência estatística.

## Regressões e limites

Foram verificados os fluxos alterados, incluindo ida e retorno ao Painel, apresentação nos temas Dark e Light, resolução dos logos offline, histórico SQLite e os limites das raízes protegidas. As regressões também cobriram splash, encerramento, independência entre Manutenção e Desinstalador, recuperação de operações do WinGet, sensores simulados e pontuação WCS-1. A primeira rodada registrou 468 aprovações e duas falhas de expectativa sobre a resolução decodificada em Dark/Light. Após alinhar a verificação à nova resolução e preservar o teste do tamanho original do PNG, 15 testes passaram na rodada direcionada. O caso experimental de alocações da Limpeza saiu junto com o protótipo. A suíte completa fica reservada para a Etapa 7.

O reteste após a retirada do candidato da Limpeza registrou 30 aprovações, sem falhas nem ignorados. A solução e o VisualHarness compilaram em Release com `-warnaserror`, sem avisos nem erros. O smoke portátil isolado do executável reconstruído com o SHA final é registrado em `smoke-portatil.log`, acompanhado pelo manifesto de entrega e pelo hash do executável.

O ambiente do perfil usa uma conta padrão, uma combinação de hardware e uma escala. Os quadros foram detectados pela WPF, com a participação do coletor e sem cronometrar a saída física do monitor. As comparações de CPU, memória e latência descrevem o cenário executado. A prova dos logos mede memória decodificada. A homologação manual fica com o proprietário.

## Reprodução

Evidências e fontes do coletor em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa1`. O `README.md` desse diretório traz os comandos de build e execução. `samples.ndjson` registra os contadores, `ui.json` contém as latências e o resultado dos pixels e `comparativo.json` agrega as rodadas.
