# WinCore Manager — Roadmap 1.0.0-rc.21

A RC.21 parte da tag oficial `v1.0.0-rc.20`, commit `ef817d17ff228d847b1006c7a82527ad0307784e`. A RC.20 foi publicada com assinatura P-256. Sua última suíte local registrou 2.539 aprovações e a CI oficial registrou 2.520 aprovações e 19 exclusões ambientais, ambas com zero falhas.

| Etapa | Objetivo | Critério de aceite |
| --- | --- | --- |
| 1. Otimização de desempenho | Reduzir consumo de memória, CPU, disco, trabalho em segundo plano e retenção de recursos. | Comparar candidatos com a RC.20 em Release e manter mudanças com benefício medido e regressões direcionadas aprovadas. |
| 2. Atualizador em modo administrador | Implementado com preparação e aplicação em privilégio padrão, inclusive quando iniciado de uma sessão elevada da mesma conta. | Regressões e laboratório com tokens padrão reais. A homologação com UAC real está pendente. [Relatório](rc21-etapa2.md) |
| 3. Limpeza | Melhorar a abertura da página e indicar o progresso da análise. | Carregar de forma assíncrona, exibir resultados progressivamente quando viável e preservar todas as proteções de limpeza e Temp. |
| 4. Tweaks | Corrigir travamentos e lentidão durante consultas. | Separar o carregamento dos aplicativos em segundo plano das demais consultas e manter a interface responsiva. |
| 5. Central de Apps | Atualizar os logos, revisar o tamanho e ajustar a entrada de Visual C++ Redistributable. | Preservar proporção, transparência, acessibilidade, Dark/Light, compatibilidade e referências persistidas. |
| 6. Bandeja e hibernação lógica | Recolher a janela ao minimizar e reduzir o trabalho enquanto estiver na bandeja. | Restaurar a janela existente e encerrar efetivamente pelo X ou por Sair, preservando operações ativas e colaborações entre processos. |
| 7. Validação final | Consolidar regressões integradas, suíte completa, builds e comparação de desempenho. | Concluir validação técnica antes da homologação manual pelo proprietário. |

A preparação e a Etapa 1 entregam a consulta única ao retornar ao Painel e a decodificação dos logos na resolução usada pela interface. A comparação em Release e o candidato de Limpeza arquivado constam no relatório. As Etapas 3 a 7 ficam planejadas. [Backlog](rc21-backlog.md) · [Relatório da Etapa 1](rc21-etapa1.md)
