# RC.21 — Etapa 4B de Dispatcher, responsividade e memória

A Etapa 4B é obrigatória antes da Central de Apps. A linha inicial é `b7e5df366ec7cff5f10729c721965efedab9848b`. A RC.20 oficial é `ef817d17ff228d847b1006c7a82527ad0307784e`. A referência anterior à Etapa 3 é `b78900978c3a1063a49ab284cb4ee2299c978c37`. A referência anterior à Etapa 4 é `19f62f4781bfbf2579cd9878a140c45e1dc3121c`.

## Protocolo

O coletor usado nas Etapas 1 e 3 navega pelo executável real do WinCore em uma cópia portátil com configuração e banco SQLite isolados. Os percursos integrado e de Limpeza usam processos novos, tema Dark, PT-BR, janela de 1280 × 820 DIPs e fila da Dispatcher na prioridade `Input` com intervalo nominal de 200 ms. Os contadores de processo são colhidos a cada 500 ms. O perfil caracteriza a primeira apresentação do conteúdo a partir de callbacks WPF. A disponibilidade da análise de Limpeza tem um marcador independente.

O VisualHarness da Etapa 4 mantém as mesmas fixtures, incluindo política síncrona de 350 ms e AppX assíncrono de 1.200 ms. A sonda posta um callback `Input` por vez, com intervalo nominal de 20 ms, e amostra o processo hospedeiro a cada 100 ms. As sessões de rastreio detalhado usam sondas adicionais e ficam fora das séries de aceitação. O pico de memória é amostral. A atribuição por região usa a classificação de páginas residentes e o tipo de região retornado pelo Windows.

A retenção usa uma sessão distinta com ciclos pelo Painel, Limpeza, Tweaks, Central de Apps, Meu Computador, Sensores e Benchmark, com o teste de estresse inativo. A coleta acompanha os contadores naturais do runtime e a permanência das raízes visuais por referências fracas. O percurso termina com repouso prolongado e fechamento normal da janela.

As medições e os testes usam leitura ou fixtures descartáveis. As coletas de Limpeza não acionam exclusão. As saídas de rastreio registram tempos, categorias e contadores, sem registrar nomes de arquivos analisados. A sessão de laboratório usa token padrão. A homologação manual e a homologação UAC real da Etapa 2 seguem com o proprietário.

## Reprodução das linhas históricas

As três rodadas por versão em cada comparação alternam as versões e iniciam processos novos. A série de Tweaks reproduziu o aumento do p95 de fila de 17,57 ms (15,22–19,89) para 45,21 ms (35,70–62,07). A mediana da maior espera caiu de 461 para 147 ms. Os primeiros controles úteis passaram de 2.321 para 89 ms e o retorno com cache passou de 2.102 para 40 ms.

O p95 da fila da Limpeza passou de 3,85 ms (1,46–3,98) para 0,53 ms (0,52–2,42), com 13,49 s e 13,08 s na mediana da análise. A maior espera subiu de 44 para 64 ms, com dispersão de 45 a 95 ms no HEAD. No percurso integrado, o p95 de quadro passou de 189,61 ms (187,24–195,10) na RC.20 para 173,18 ms (156,85–182,64) no HEAD. O p95 de fila passou de 43,46 ms para 35,54 ms, com dispersão sobreposta. As pioras históricas de p95 focado em Limpeza e de quadro da navegação geral não se repetiram.

O VisualHarness alcançou 517,67 MiB de Working Set em uma das três rodadas anteriores à Etapa 4 e 522,45 MiB em uma das três rodadas do HEAD. As medianas foram 250,64 e 254,43 MiB. O rastreio detalhado registrou picos perto de 517 MiB em ambas as versões. A residência alta é reproduzível no laboratório e ocorre em ambos os lados da comparação. Sua investigação usa também o executável real, que teve picos próximos de 320 MiB na navegação integrada histórica.

## Custos identificados

Na análise instrumentada da Limpeza, 13,22 s dos 13,24 s do serviço ficaram na varredura direta. Temp do usuário levou 11,55 s. Foram 4,07 s em 129.621 aberturas e verificações de diretórios, 2,88 s em 386.282 operações de avanço da enumeração, e 183 ms em 257.111 verificações de caminhos protegidos. As verificações de atributos de reanálise somaram 3,9 ms. As verificações iniciais de atributos e idade de arquivos somaram 30,7 ms. As categorias npm e Chrome levaram 1,21 s e 1,07 s e se sobrepuseram parcialmente. Volume, catálogo nativo, Lixeira, resolução de caminhos e publicação gerenciada do snapshot custaram poucos milissegundos cada.

As comparações de raízes agora usam spans e limites de separador. A validação dos caracteres de controle percorre a própria string. As mesmas verificações de caminhos, volume, reanálise, idade, identidade e permissões permanecem no fluxo. No piloto intercalado, as alocações acumuladas ficaram entre 1.068 e 1.105 MiB no HEAD e entre 647 e 650 MiB no candidato, com p95 de fila entre 0,47 e 0,67 ms nas quatro rodadas. Os maiores atrasos aconteceram em Sensores ou após o percurso. O resultado de tempo da análise precisa ser interpretado com a dispersão da série final.

Em Tweaks, o rastreio separou o bloqueio histórico de política das esperas atuais. No HEAD, os callbacks de renderização mais longos coincidiram com navegação e chegaram a 60–77 ms no primeiro rastreio. A publicação independente de Energia e Pastas levou poucos milissegundos por callback. A fila continuou a receber trabalho de animação quando os carregadores já estavam ocultos. No piloto com descarte explícito dos relógios, uma mesma janela sem carregamento passou de 160 callbacks de animação a zero e de 67,04 a 0,56 ms no p95. Os intervalos longos nesse trecho incluíam mensagens nativas e timers do WPF enquanto a sonda `Input` aguardava. A duração dos callbacks gerenciados isolados não explica o tempo acumulado. [Agendamento de renderização do WPF](https://source.dot.net/presentationcore/System/Windows/Media/MediaContext.cs.html)

Cada carregador passa a possuir uma árvore de relógios para os três pontos. As duas dimensões do pulso usam o mesmo relógio por ponto. Ao ocultar ou descarregar o componente, a árvore é removida e os pontos estáticos continuam respeitando a preferência de animação do Windows. O ritmo, a forma e os textos de carregamento foram preservados.

Tweaks agora usa os estilos já carregados pelo aplicativo. As linhas de Energia e Pastas são reaproveitadas quando os dados e a seleção conferem com uma nova leitura. Mudanças do sistema, falhas e edições pendentes seguem pelo fluxo de substituição. A publicação por categoria e o cache de inventário permanecem independentes. Dois testes de regressão reproduziram a duplicação no HEAD por identidade de instância.

## Evidências da entrega

`D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa4b` contém as fontes e comandos de reprodução, medições individuais, dispersão por série, rastreios, capturas, TRX, logs dos builds, smoke portátil e manifesto de entrega. `comparativo-final.md` reúne as tabelas e classificações usando os binários reconstruídos após o commit. `statistics.json` contém os agregados e os valores individuais que formam essas tabelas.

O requisito do Soulseek está no planejamento documental da Etapa 5. [Roadmap](rc21-roadmap.md) · [Backlog](rc21-backlog.md)

## Continuação — renderização WPF

A referência imediata é `7b13c658a5301474148a7b3c20d9e6fe1b3ae9e2`. O ensaio integrado manteve o percurso original. A sonda focada percorre Tweaks, Sensores, Central de Apps e Painel. Ela registra duração e tempo de CPU da thread de interface dos callbacks, notificações observadas e composição da árvore visual. As amostras com essa instrumentação são comparadas entre si. O token padrão do laboratório recusou a sessão ETW, por isso o perfil não atribui tempo exclusivo a cada fase interna do WPF.

Na Central de Apps, a publicação do histórico invalidava todos os bindings, inclusive o catálogo. Um teste observou a notificação global no binário de referência. Outro rastreio encontrou 11 cartões montados em 12 grupos e uma segunda passagem de renderização após a publicação. A projeção passou a notificar somente histórico, kits e erros conforme cada propriedade. A verificação de catálogo vazio usa os mesmos filtros e evita materializar os grupos.

A revisão visual em tamanho mínimo encontrou concorrência entre a abertura automática e a atualização do catálogo ao ler o mesmo armazenamento de kits. A violação de compartilhamento apareceu em quatro de quatro capturas instrumentadas do primeiro candidato e em zero da referência. O teste de leituras sincronizadas reproduziu a disputa antes da correção. As operações de uma mesma instância do armazenamento agora se serializam em segundo plano e continuam a adquirir o bloqueio exclusivo em disco. As medições e capturas após essa correção ficam na subpasta `continuacao/final-validado`.

Em Sensores, os detalhes recolhidos de origem e motivo ainda mantinham controles e bindings da amostra. A linha instancia o template de detalhes quando ele é exibido. O teste cobre abrir, atualizar e recolher a seção. O fluxo de aquisição, alertas, segurança térmica e comandos mantém as mesmas entradas e frequência.

As séries, testes negativos, capturas e resultados posteriores ao commit ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa4b\continuacao`. As evidências da primeira entrega permanecem na pasta original. A decisão de avançar depende das medições finais e consta no relatório dessa continuação.
