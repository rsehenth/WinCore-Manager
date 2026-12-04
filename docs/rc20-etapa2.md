# WinCore Manager 1.0.0-rc.20 — Etapa 2

A Análise Avançada de Espaço mostra o tempo restante estimado durante a execução. O mapa representa a ocupação relativa de cada item na pasta atual. Na Visão geral, apenas o valor de **Usado** recebe o destaque laranja. A apresentação reaproveita o `StorageSize` da Etapa 1, com GB e MB decimais e bytes nos contratos internos.

## Estimativa de tempo restante

`DiskSpaceScanner`, `DiskAnalysis` e `DuplicateSearch` informam trabalho concluído e trabalho total conhecido pelas notificações de progresso existentes.

- Na **análise acelerada**, a fila ordenada por profundidade fornece um total de tentativas de leitura quando chega ao último nível permitido, ou quando já contém pastas suficientes para consumir todo o limite restante de 1.800. A contagem permanece limitada ao alvo final e à execução sem uma fase posterior de duplicados. Pastas inacessíveis invalidam essa métrica. Uma árvore que nunca oferece uma fila conclusiva fica sem previsão numérica.
- Na **análise completa**, a enumeração em profundidade só descobre os descendentes à medida que avança. A travessia fica sem previsão numérica. Quando a busca de **duplicados** começa, os grupos de candidatos com o mesmo tamanho já estão definidos. Essa fase soma os bytes de leitura previstos dos candidatos e mede os bytes efetivamente enviados ao SHA-256. Um candidato ilegível ou alterado invalida a estimativa nessa fase. A contagem de arquivos verificados continua no rodapé.
- A cobertura continua descrevendo o alcance da análise. Quando aplicável, relaciona o espaço alocado observado com o espaço usado no volume. Esses valores, a capacidade do volume e o tamanho lógico descoberto ficam fora do cálculo de tempo da enumeração. A estimativa usa a própria travessia e as leituras já necessárias à busca de duplicados.

O `DiskSpaceEta` usa os tempos monotônicos de `Stopwatch` das notificações. Exige dois intervalos com avanço, cada um com pelo menos 500 ms, e taxas consecutivas dentro de um fator de quatro. A média móvel exponencial pondera a taxa anterior em 70% e a nova em 30%. O tempo vem do trabalho restante dividido pela taxa suavizada, arredondado para cima em segundos inteiros. Três segundos sem uma nova amostra útil suspendem a previsão. Para voltar a exibir um tempo, o estimador coleta novas amostras. Valores não finitos, regressões de contagem, orçamentos alterados e totais drenados descartam a previsão ou reiniciam a coleta.

O rodapé começa com **Calculando estimativa...** e, passados cinco segundos sem base suficiente na fase, mostra **Estimativa indisponível**. Durante a execução, o WPF verifica a validade do valor a cada 500 ms, inclusive quando o trabalhador está bloqueado em I/O. A indicação é reiniciada quando muda o alvo ou a fase e some no cancelamento, na falha e na conclusão. Em janelas baixas, a área da análise ganha espaço com margens compactas e o texto introdutório disponível na dica do título. O seletor compacto continua identificado para tecnologias assistivas.

## Mapa de espaço e visão geral

O treemap reaproveita o particionamento proporcional de `DiskSpaceLayout` e a seleção das pastas e dos arquivos do ranking. A aritmética das subdivisões soma os itens menores separadamente para preservar suas áreas diante de um item de tamanho extremo. O grupo **Outros** continua recebendo a diferença entre os bytes da pasta e os elementos representados. Itens de zero bytes ficam fora do mapa.

A escala normaliza os tamanhos entre o menor e o maior item positivo exibido, inclusive **Outros** quando presente. Usa distância logarítmica para distribuições amplas e distância linear quando a faixa inteira é menor que o menor tamanho, preservando distinções entre valores próximos. Divide a posição em seis faixas do laranja escuro ao azul, passando por laranja, âmbar, verde e verde-azulado. Tamanhos idênticos recebem a mesma cor. Uma distribuição de tamanho único usa laranja escuro. A legenda recebe as mesmas seis chaves de pincel na mesma ordem.

Pastas, arquivos e **Outros** mantêm o comportamento de seleção e navegação. O mapa também identifica o tipo por ícone, dica e nome acessível. Os pincéis exclusivos da janela permitem trocar de tema sem recriar os retângulos. Dark e Light usam paletas com texto legível. O modo de alto contraste usa as cores do sistema e mantém a área e os ícones como indicações. Capacidade, Livre e a barra de utilização continuam usando os recursos anteriores.

## Componentes

| Área | Arquivos |
| --- | --- |
| Coleta e cálculo | `DiskAnalysis.cs`, `DiskScanResult.cs`, `DiskSpaceScanner.cs`, `DuplicateSearch.cs` e `DiskSpaceEta.cs` |
| Janela e mapa | `DiskSpaceWindow.xaml`, `DiskSpaceWindow.xaml.cs` e `DiskSpaceLayout.cs` |
| Recursos | `Strings.resx`, `Strings.en-US.resx` e `Tokens.{Dark,Light,HighContrast}.xaml` |
| Testes | `DiskSpaceEtaTests.cs`, `DiskSpacePresentationTests.cs` e `AdvancedDiskAnalysisTests.cs` |
| Evidência visual | `tools/VisualHarness/Program.cs` e `tools/VisualHarness/DiskSpaceCapture.cs` |

## Verificação

A verificação direcionada em Release usou o filtro `FullyQualifiedName~DiskSpace|FullyQualifiedName~AdvancedDiskAnalysis|FullyQualifiedName~StorageSize`. A execução final teve **58 aprovados, 0 falhas e 0 ignorados**, sendo nove testes de estimativa, dez de apresentação, 14 de análise avançada, 15 do serviço de espaço e dez do formatador. Os testes de cálculo usam tempos sintéticos. Os testes WPF verificam os idiomas PT-BR e EN-US, temas Dark e Light, janelas de 480 × 400 e 1040 × 738 DIPs, escala cromática, contraste, dicas, navegação, alternância de unidade e estados de término. As regressões WPF também renderizam a janela a 125%, 150% e 200% com dados de teste.

O primeiro teste de desenvolvimento falhou na compilação antes de `DiskSpaceEta` existir, como previsto no ciclo teste–implementação. Uma execução intermediária aprovou 58 testes antes da nova asserção de altura. Com a asserção, a execução seguinte registrou 56 aprovados e duas falhas de layout no tamanho mínimo. A execução isolada reproduziu ambas as falhas e mediu um viewport de 36 DIPs ao exibir duas unidades. Após compactar a faixa de comandos, os 58 testes passaram. Nenhuma dessas falhas foi timeout. Os resultados TRX ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa2\validacao`.

A compilação Release do aplicativo e do VisualHarness com `-warnaserror` terminou com **0 erros e 0 avisos**. O executável de desenvolvimento permanece em `src/WinCoreManager/bin/Release/net10.0-windows/WinCoreManager.exe`. Uma cópia com modo portátil e hashes do EXE e da DLL conferidos abriu a janela principal e encerrou normalmente com código `0`. A primeira tentativa de smoke test enviou o fechamento enquanto a janela principal ainda estava ocultada pela inicialização e provocou um `InvalidOperationException` no encerramento. O log foi preservado. A reexecução aguardou a janela visível e confirmou o fechamento. Os arquivos `executavel-smoke.txt` e `encerramento-prematuro.log` ficam em `validacao`.

O VisualHarness gera os cenários sintéticos com `--disk-space --rc20-disk-space`, `--theme`, `--language` e, para a janela mínima, `--disk-width 480 --disk-height 400`. As 64 capturas sintéticas cobrem as oito combinações de idioma, tema e tamanho de janela. Incluem a estimativa em coleta, indisponível e numérica, a análise concluída, dois níveis do mapa, o resultado parcial e o cancelamento. Na altura mínima, a visão geral é rolável. As capturas de resumo e de mapa mostram as duas posições.

O modo `--disk-space --disk-real <pasta>` analisou uma pasta controlada no volume fixo NTFS `D:` com o serviço de produção. A execução registrada processou 12 arquivos, uma pasta e 6.442.450.944 bytes lógicos em 3.937 ms. A busca de duplicados publicou 21 amostras de trabalho com métrica válida, confirmou um grupo e exibiu `00:00:03` durante a leitura. A execução terminou com cobertura integral do escopo e preservou os nomes, tamanhos e datas de gravação dos arquivos da fixture. Duas capturas reais e `real-pt-br-dark-resultado.txt` registram a execução. As evidências estão em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa2\capturas`.

A suíte completa permanece reservada à Etapa 9 do [roadmap vigente](rc20-roadmap.md). A previsão é aproximada, sujeita a mudanças no custo da leitura, do processamento e do sistema de arquivos. A inspeção real abrangeu uma pasta em NTFS, em PT-BR e tema Dark. A matriz de outros temas, idiomas, tamanhos e estados usa fixtures WPF. O tema de alto contraste e a varredura real de discos inteiros com permissões heterogêneas ficaram fora da inspeção visual e física.
