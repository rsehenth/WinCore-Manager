# WinCore Manager 1.0.1 — Roadmap

O ciclo parte da versão 1.0.0 Stable, tag oficial `v1.0.0`, commit `90175d83440b0238fa0f953ba3f30f92482d9473`.

Por decisão do proprietário, as etapas **05B**, **05C** e **08B** cobrem visibilidade, confiança pública, comunidade e estabilidade do CI. O catálogo oficial do WinGet (`microsoft/winget-pkgs`) avalia a submissão após a publicação. Authenticode permanece um objetivo futuro, sem previsão de implementação.

| Etapa | Escopo | Responsável previsto | Estado |
| --- | --- | --- | --- |
| 01 + 02 | Modal de falhas em atualizações e Saúde dos Discos (informações SMART) | GPT 6.2 Sol | Concluída e registrada em laboratório. |
| 03 + 04 | Consumo total de RAM e indicador expansível no Monitor de Processos; correção do estado vazio do Histórico da Central de Apps | DeepSeek 4.1 Flash | Concluída e registrada em laboratório. |
| 05 | Redesign da janela Revisar seleção | Gemini Hydrogen 4 | Concluída e registrada em laboratório. |
| 05B | Visibilidade, comunidade, SEO e organização do repositório | Gemini Hydrogen 4 | Concluída localmente (configurações remotas aguardam autorização). |
| 05C | [Segurança e licenças, preparação WinGet (`br.WinCoreManager`), SBOM e estabilidade do CI](stable-1.0.1-etapa05C-seguranca-winget-ci.md) | GPT 6.2 Sol — High | Concluída localmente. SBOM da v1.0.1 na Etapa 06. Finalização e validação de catálogo em 08B. |
| 06 | [Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md) — Integração, validação, candidatos locais EXE/ZIP e SBOM | GPT 6.2 Sol — High | Candidatos locais validados. Ciclo instalado pendente em Windows descartável. |
| 07 | Homologação manual do portátil | Proprietário | Concluída e aprovada no commit `eb5a762e579ebf17d8b3bd0b0d34218ff3da9666`. Os [cenários NOT-RUN da Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md#cenários-not-run) mantêm seu registro histórico. |
| 08 | Preparação e publicação v1.0.1 (integração final, CI oficial, preparação para assinatura e publicação) | GPT 6.2 Sol | Planejada (assinatura de produção e publicação pelo proprietário). |
| 08A | Integração da v1.0.1 em `main`, CI oficial e validação da atualização instalada 1.0.0 → 1.0.1 | GPT 6.2 Sol | Em validação. Merge condicionado à aprovação dos checks e à autorização final do proprietário. |
| 08B | Distribuição e confiança externa pós-publicação (submissão WinGet, consulta VirusTotal, atualização documental após aprovação e feedback orgânico). Proposta de correção da indexação de produção do site. | Proprietário / pós-publicação | Planejada. |

Veja o [backlog](stable-1.0.1-backlog.md), o [registro das Etapas 01 e 02](stable-1.0.1-etapa01-02-atualizacoes-smart.md), o [registro das Etapas 03 e 04](stable-1.0.1-etapa03-04-processos-historico.md), o [registro da Etapa 05](stable-1.0.1-etapa05-revisar-selecao.md) e o [registro da Etapa 05B](stable-1.0.1-etapa05B-visibilidade-comunidade.md).
