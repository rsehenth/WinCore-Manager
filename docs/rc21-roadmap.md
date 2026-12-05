# WinCore Manager — Roadmap 1.0.0-rc.21

A RC.21 parte da tag oficial `v1.0.0-rc.20`, commit `ef817d17ff228d847b1006c7a82527ad0307784e`. A RC.20 foi publicada com assinatura P-256. Sua última suíte local registrou 2.539 aprovações e a CI oficial registrou 2.520 aprovações e 19 exclusões ambientais, ambas com zero falhas.

| Etapa | Objetivo | Critério de aceite |
| --- | --- | --- |
| 1. Otimização de desempenho | Reduzir consumo de memória, CPU, disco, trabalho em segundo plano e retenção de recursos. | Comparar candidatos com a RC.20 em Release e manter mudanças com benefício medido e regressões direcionadas aprovadas. |
| 2. Atualizador em modo administrador | Implementado com preparação e aplicação em privilégio padrão, inclusive quando iniciado de uma sessão elevada da mesma conta. | Regressões e laboratório com tokens padrão reais. A homologação com UAC real está pendente. [Relatório](rc21-etapa2.md) |
| 3. Carregamento e responsividade da Limpeza | Apresentar o carregamento na seção e disponibilizar o volume antes do fim da análise. | Regressões, capturas e medições direcionadas; análise temporal por categoria ainda pendente. [Relatório](rc21-etapa3.md) |
| 4. Responsividade da página Tweaks | Retirar da Dispatcher as sondagens de aplicativos em segundo plano e disponibilizar cada categoria assim que a consulta terminar. | Regressões determinísticas, medições Release e capturas em duas línguas e temas. [Relatório](rc21-etapa4.md) |
| 4B. Otimização da Dispatcher, responsividade e memória | Verificar regressões de latência e memória. A continuação investigou a renderização WPF em Tweaks, Sensores e na Central de Apps existente. A revisão independente atribuiu as maiores esperas da Dispatcher a quadros não apresentados durante o fade das barras de rolagem e corrigiu esse fade. | Comparar binários Release finais em percursos equivalentes e registrar os resultados antes de decidir o avanço à Etapa 5. Etapa complementar obrigatória. [Relatório](rc21-etapa4b.md) |
| 5. Central de Apps: logos, layout e catálogo | Atualizados os logos e cartões; Visual C++ individual removido e Soulseek incluído. Ajustada a visibilidade do Soulseek e a faixa de filtros em janelas baixas. | Catálogo com 72 aplicativos, referências históricas preservadas e validação registrada no [relatório](rc21-etapa5.md). |
| 6. Ampliação da Manutenção | Acesso às interfaces nativas e indicação externa de recuperação. | Ferramentas, concorrência, limites e validação registrados no [relatório](rc21-etapa6.md); decisão sobre link público e homologação real permanecem com o proprietário. |
| 7. Validação integrada e regressões | Consolidar regressões integradas, suíte completa, builds e comparação de desempenho. | [Revisão técnica, evidências e roteiro de homologação](rc21-etapa7.md). A homologação real e a autorização de publicação continuam sob decisão do proprietário. |

A preparação e a Etapa 1 entregam a consulta única ao retornar ao Painel e a decodificação dos logos na resolução usada pela interface. A comparação em Release e o candidato de Limpeza arquivado constam no relatório. [Backlog](rc21-backlog.md) · [Relatório da Etapa 1](rc21-etapa1.md)

A minimização para a bandeja, o ícone próximo ao relógio, a hibernação lógica, o menu da bandeja e mudanças no comportamento de minimizar ou fechar ficam arquivados para uma versão futura sem previsão. As otimizações gerais já entregues permanecem. A homologação UAC da Etapa 2, com a mesma conta e com credenciais de outra conta, continua pendente.
