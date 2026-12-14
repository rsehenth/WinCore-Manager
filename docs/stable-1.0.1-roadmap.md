# WinCore Manager 1.0.1 — Roadmap

O ciclo partiu da versão 1.0.0 Stable, tag oficial `v1.0.0`, commit `90175d83440b0238fa0f953ba3f30f92482d9473`. A versão **1.0.1** foi publicada oficialmente em `2026-12-14T14:57:03Z` (tag `v1.0.1`, commit `12438c2c372f899ee7cf011e13cf9d6421b77c4e`).

As etapas **05B**, **05C** e **08B** cobriram visibilidade, confiança pública, comunidade e estabilidade do CI. O catálogo oficial do WinGet (`microsoft/winget-pkgs`) avalia a submissão via PR `#506295`. Authenticode e SignPath permanecem objetivos futuros, sem previsão de implementação e sem nova investigação de elegibilidade. O contrato dos oito artefatos oficiais não foi alterado.

| Etapa | Escopo | Responsável previsto | Estado |
| --- | --- | --- | --- |
| 01 + 02 | Modal de falhas em atualizações e Saúde dos Discos (informações SMART) | GPT 6.2 Sol | Concluída e incluída na 1.0.1. |
| 03 + 04 | Consumo total de RAM e indicador expansível no Monitor de Processos; correção do estado vazio do Histórico da Central de Apps | DeepSeek 4.1 Flash | Concluída e incluída na 1.0.1. |
| 05 | Redesign da janela Revisar seleção | Gemini Hydrogen 4 | Concluída e incluída na 1.0.1. |
| 05B | Visibilidade, comunidade, SEO e organização do repositório | Gemini Hydrogen 4 | Concluída localmente; configurações remotas do GitHub aplicadas na 08B (descrição, website, 17 topics, Discussions). Categoria Feedback pendente na UI do GitHub. |
| 05C | [Segurança e licenças, preparação WinGet (`br.WinCoreManager`), SBOM e estabilidade do CI](stable-1.0.1-etapa05C-seguranca-winget-ci.md) | GPT 6.2 Sol — High | Concluída localmente; manifestos finais assinados na 08B. SBOM da v1.0.1 na Etapa 06. |
| 06 | [Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md) — Integração, validação, candidatos locais EXE/ZIP e SBOM | GPT 6.2 Sol — High | Candidatos locais validados. Ciclo instalado pendente em Windows descartável mantido como registro histórico. |
| 07 | Homologação manual do portátil | Proprietário | Concluída e aprovada no commit `eb5a762e579ebf17d8b3bd0b0d34218ff3da9666`. |
| 08 | Preparação e publicação v1.0.1 | GPT 6.2 Sol / proprietário | Concluída: PR `#32` integrado em `main`, tag anotada `v1.0.1`, release pública com oito artefatos e CI `49305070129` aprovado. |
| 08A | Integração da v1.0.1 em `main`, CI oficial e validação da atualização instalada 1.0.0 → 1.0.1 | GPT 6.2 Sol | Concluída; CI oficial aprovado, incluindo o ciclo do instalador e a atualização instalada 1.0.0 → 1.0.1. |
| 08B | [Distribuição e visibilidade pública](stable-1.0.1-etapa08B-distribuicao-visibilidade.md): configuração GitHub, WinGet PR `#506295`, VirusTotal, atualização do site, inventário de branches e atualização documental | GPT 6.2 Sol / proprietário | Concluída nas atividades independentes: site enviado e implantado em produção (1.0.1 indexável; previews `noindex`), PR `#33` aberto para integrar manifestos/documentação, CLA assinado no PR WinGet `#506295` (validações `08`–`10` e revisão pendentes), VirusTotal com dois arquivos registrados sem análise concluída por reCAPTCHA. Pendências: revisão WinGet, upload manual/API no VirusTotal, exclusão de branches e remoção manual de `SITE_INDEXABLE=0` no painel Cloudflare. |

Veja o [backlog](stable-1.0.1-backlog.md), o [registro das Etapas 01 e 02](stable-1.0.1-etapa01-02-atualizacoes-smart.md), o [registro das Etapas 03 e 04](stable-1.0.1-etapa03-04-processos-historico.md), o [registro da Etapa 05](stable-1.0.1-etapa05-revisar-selecao.md), o [registro da Etapa 05B](stable-1.0.1-etapa05B-visibilidade-comunidade.md), a [Etapa 05C](stable-1.0.1-etapa05C-seguranca-winget-ci.md) e a [Etapa 08B](stable-1.0.1-etapa08B-distribuicao-visibilidade.md).
