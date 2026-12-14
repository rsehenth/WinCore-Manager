# WinCore Manager 1.0.1 — Backlog

A versão **1.0.1** foi publicada oficialmente em `2026-12-14T14:57:03Z` (tag `v1.0.1`, commit `12438c2c372f899ee7cf011e13cf9d6421b77c4e`, CI `49305070129`). O catálogo WinGet (`microsoft/winget-pkgs`) avalia a submissão `br.WinCoreManager` pelo PR `#506295`. Authenticode e SignPath permanecem objetivos futuros, sem previsão de implementação e sem repetir investigação de elegibilidade.

| Etapa | Entrega e aceite |
| --- | --- |
| 01 | Concluída: abrir o diagnóstico da tentativa selecionada. Interpretar códigos por procedência, copiar apenas os campos previstos e validar os três idiomas, lote e histórico. |
| 02 | Concluída: apresentar a condição SMART e a vida restante quando documentada. Compartilhar a apresentação entre Manutenção e Sensores e validar falhas de coleta e leituras parciais. |
| 03 | Concluída: exibir uso total de RAM em tempo real na aba Processos a partir do sensor existente, com formatação localizada e estado indisponível, e seta expansível à esquerda de Detalhes do processo. Validado nos três idiomas, temas e larguras reduzidas. |
| 04 | Concluída: exibir integralmente a mensagem do estado vazio do Histórico sem sobreposição do DataGrid, preservando registros, banco e demais funcionalidades. Validado nos três idiomas, temas, tamanho reduzido e escalas de renderização. |
| 05 | Concluída: redesenhar a janela Revisar seleção com hierarquia visual estruturada, preservando integralmente seleção, ordem de lote, WinGet, recibos, concorrência, histórico, diagnósticos e sons. |
| 05B | Concluída localmente (Gemini Hydrogen 4) e remotamente na 08B: READMEs, badges dinâmicos, templates de issue/PR, Código de Conduta, Suporte, Roadmap público, índice documental e captura sintética atualizada. No GitHub: descrição aplicada, website `https://wincoremanager.pages.dev/`, 17 topics e GitHub Discussions ativas com Announcements, General, Ideas, Q&A, Polls e Show and tell. Categoria Feedback pendente de configuração manual na UI (API GraphQL não oferece mutação de categorias). |
| 05C | Concluída localmente e complementada na 08B: guia público de verificação, revisão de licenças, SBOM, correção de regressão WPF e manifestos WinGet preenchidos com URL, SHA-256 e notas oficiais da 1.0.1. |
| 06 | Concluída: integração e entrega dos candidatos locais, builds Release, suíte integral, paridade, integridade, smoke trilíngue e SBOM. Ciclo instalado e laboratório elevado registrados como NOT-RUN históricos na Etapa 06; o CI oficial da 1.0.1 executou o ciclo do instalador em Windows descartável e a atualização instalada 1.0.0 → 1.0.1. |
| 07 | Concluída: homologação manual do portátil aprovada no commit `eb5a762e579ebf17d8b3bd0b0d34218ff3da9666`. |
| 08 | Concluída: integração final na `main` (PR `#32`), tag anotada `v1.0.1`, release pública não-draft/não-prerelease com oito artefatos, SHA-256 e assinaturas ECDSA P-256 validados, CI `49305070129` aprovado. |
| 08A | Concluída: CI oficial no SHA `12438c2c372f899ee7cf011e13cf9d6421b77c4e`, incluindo builds, Nebula, gates de segurança, paridade EXE/ZIP, testes elevados, ciclo do instalador e atualização instalada 1.0.0 → 1.0.1. |
| 08B | [Concluída localmente e parcialmente aplicada](stable-1.0.1-etapa08B-distribuicao-visibilidade.md): release confirmada; GitHub configurado; manifestos WinGet finalizados e validados (`winget validate` saída 0); fork criado e PR `#506295` aberto; consultas VirusTotal por SHA-256 sem análise prévia (nenhum upload); site atualizado localmente para 1.0.1 com indexação de produção corrigida; branches inventariadas sem exclusão; documentação atualizada. |

## Situação da Etapa 08B

- **Concluído:** verificação da release e dos oito artefatos; aplicação de descrição, homepage, 17 topics e ativação do GitHub Discussions; verificação dos READMEs, badges, templates, documentos de comunidade e roadmap em `main`; manifestos `br.WinCoreManager` 1.0.1 preenchidos, validados e submetidos via PR `#506295`; consultas VirusTotal dos hashes oficiais; commit local do site `2ffef0f1aa678d134e862818aa2500d1487162b0`; inventário de branches; atualização de roadmap, backlog e relatório.
- **Pendente de autorização do proprietário:** push/deploy do site (incluindo efeito da indexação em produção); exclusão de branches candidatas; upload dos arquivos oficiais ao VirusTotal; confirmação de que `SITE_INDEXABLE=0` legado no Cloudflare pode ser removido/ignorado no painel.
- **Bloqueado por terceiros ou ação pessoal:** assinatura do CLA e revisão do PR `#506295` pelo `microsoft/winget-pkgs` (não apresentar como aprovado/disponível); criação manual da categoria Feedback nas configurações de Discussions do GitHub; Authenticode e SignPath permanecem futuros e dependem de elegibilidade/aprovação externa.
