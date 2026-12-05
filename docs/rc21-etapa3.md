# RC.21 — Etapa 3: carregamento da Limpeza

## Diagnóstico e implementação

Ao navegar para Limpeza, o shell inicia a análise pelo ViewModel. `CleanupService.ReadAsync` já delegava o trabalho a uma thread do pool, mas entregava um único snapshot somente depois da consulta do volume, resolução de caminhos, varredura direta e catálogo nativo. O volume, embora lido primeiro, esperava a varredura completa para aparecer. A mensagem de análise ficava no cartão de ações ao fim da página. A análise da Etapa 1 já indicava mais de três segundos de espera pelos dados; ela não identificou uma causa temporal dominante.

O serviço informa o resultado do volume ao ViewModel assim que a leitura termina. A publicação usa a Dispatcher e uma geração que ignora notificações atrasadas. As categorias continuam sendo publicadas como snapshot completo, com seus controles de seleção desabilitados durante a análise. A atualização limpa a seleção e o snapshot anteriores; cancelamento ou falha não reabilita resultados anteriores. A falha inesperada é registrada pelo diagnóstico existente e comunicada sem expor detalhes ao usuário. O cancelamento é verificado também após a consulta do catálogo. Nenhum arquivo é excluído pela análise.

A seção direta mostra os três pontos existentes e as duas mensagens localizadas. O cartão de análise de espaço foi deslocado para depois das categorias, permitindo que o aviso completo fique visível em 840 × 420 DIPs. O volume mantém indicação própria. O progresso de categorias não é apresentado como progresso da análise inteira: o catálogo nativo ainda pode estar pendente. A apresentação progressiva de categorias individuais não foi adotada; a resolução de caminhos compartilhados e as proteções de sobreposição exigem uma prova específica antes de permitir seleção parcial.

As regras de Temp, identidade do usuário, Known Folder, pontos de reanálise, proteção de raízes, idade mínima, confirmação e revalidação de exclusão não foram alteradas. A análise não adquire a trava de operações de outros módulos. O candidato de prefixos arquivado na Etapa 1 não foi recuperado.

## Medições e limites

O coletor da Etapa 1 foi copiado para as evidências. Em processos novos e cópias portáteis isoladas, com configurações equivalentes, percorreu Limpeza → Sensores → Painel duas vezes, amostrando processo a cada 500 ms e fila da Dispatcher a cada 200 ms. Uma variante aguardou a conclusão da primeira análise por até 25 s e mediu o primeiro quadro separadamente. O tempo inclui a publicação do snapshot; não mede a saída física do monitor. A base foi a cópia do executável `b789009`; o candidato medido precedeu apenas o ajuste visual que oculta a barra de progresso durante a análise. Uma rodada por versão, cache do sistema aquecida, não estabelece tendência estatística.

| Medida | Base | Candidato |
| --- | ---: | ---: |
| Primeiro quadro da Limpeza | 61,8 ms | 61,9 ms |
| Análise inicial concluída | 13.735 ms | 13.425 ms |
| Quadro no retorno | 45,2 ms | 27,3 ms |
| Dispatcher p95, percurso completo | 28,7 ms | 43,3 ms |
| CPU média / pico amostrado, normalizada pelos 20 processadores lógicos | 5,37% / 10,52% | 5,46% / 10,53% |
| Pico Working Set / Private Bytes | 255,5 / 163,0 MiB | 253,0 / 166,6 MiB |
| Alocações acumuladas na rodada | 1.123,4 MiB | 1.127,2 MiB |

A diferença da Dispatcher merece acompanhamento; uma rodada não permite atribuir causa nem provar regressão ou melhora. A série anterior de navegação geral, 185 ms na RC.20 e 209 ms na RC.21, continua em acompanhamento. A varredura varia com os arquivos e condições do sistema. Não se demonstrou redução significativa do tempo total. A instrumentação ainda não separa tempo de resolução de caminhos, permissões, enumeração e cada categoria; o principal gargalo temporal permanece desconhecido. O teste com plataforma deliberadamente bloqueada comprova que o volume é publicado antes do catálogo terminar, mas não quantifica o tempo de cada fase em máquina real.

## Validação

O teste WPF com consulta bloqueada verifica aviso imediato, três pontos e animação quando habilitada pelo Windows, posição na janela mínima, volume independente, comandos desabilitados e ausência de nova consulta simultânea. Outro teste verifica cancelamento, falha, invalidação de seleção anterior e nova consulta. A rodada direcionada de Limpeza e localização registrou 57 aprovações, sem falhas. As verificações existentes usam fixtures descartáveis para Temp, caminhos e exclusão simulada; nenhuma limpeza real foi executada.

O VisualHarness usa catálogo fictício atrasado, sem limpeza, para capturar os estados carregando e concluído em PT-BR/EN-US, Dark/Light, 840 × 420 e 1280 × 820. Evidências, fontes do coletor, resultados e capturas ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa3`. Builds Release da solução e do VisualHarness usam `-warnaserror`. A suíte completa e a homologação manual permanecem para a Etapa 7 e para o proprietário; a homologação UAC da Etapa 2 continua pendente.
