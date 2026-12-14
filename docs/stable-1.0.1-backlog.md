# WinCore Manager 1.0.1 — Backlog

O catálogo WinGet (`microsoft/winget-pkgs`) avalia a submissão após a publicação. Authenticode permanece um objetivo futuro, sem previsão de implementação.

| Etapa | Entrega e aceite |
| --- | --- |
| 01 | Concluída: abrir o diagnóstico da tentativa selecionada. Interpretar códigos por procedência, copiar apenas os campos previstos e validar os três idiomas, lote e histórico. |
| 02 | Concluída: apresentar a condição SMART e a vida restante quando documentada. Compartilhar a apresentação entre Manutenção e Sensores e validar falhas de coleta e leituras parciais. |
| 03 | Concluída: exibir uso total de RAM em tempo real na aba Processos a partir do sensor existente, com formatação localizada e estado indisponível, e seta expansível à esquerda de Detalhes do processo. Validado nos três idiomas, temas e larguras reduzidas. |
| 04 | Concluída: exibir integralmente a mensagem do estado vazio do Histórico sem sobreposição do DataGrid, preservando registros, banco e demais funcionalidades. Validado nos três idiomas, temas, tamanho reduzido e escalas de renderização. |
| 05 | Concluída: redesenhar a janela Revisar seleção com hierarquia visual estruturada (numeração sequencial quando múltipla, nome em negrito, identificador entre parênteses sem `(winget)`, versão atual → nova versão destacada, separadores discretos sem linha após o último item, rolagem vertical, limites da área útil, acessibilidade e localização), preservando integralmente seleção, ordem de lote, WinGet, recibos, concorrência, histórico, diagnósticos e sons. |
| 05B | Concluída localmente (Gemini Hydrogen 4): modernizados `README.md` e `docs/README.pt-BR.md` (cabeçalho, badges dinâmicos, links prioritários, SEO natural e transparência); criados `.github/ISSUE_TEMPLATE/{bug_report.yml,feature_request.yml,config.yml}`, `.github/PULL_REQUEST_TEMPLATE.md`, `CODE_OF_CONDUCT.md`, `SUPPORT.md`, `ROADMAP.md` e `docs/README.md`; atualizados `CONTRIBUTING.md`, `SECURITY.md` e `docs/assets/screenshots/en/space-analysis.webp` com captura sintética via `VisualHarness`; inventariadas branches e validados links/YAML. Configurações remotas no GitHub (About, website, topics e Discussions) e exclusão de branches permanecem aguardando autorização do proprietário. |
| 05C | [Concluída localmente](stable-1.0.1-etapa05C-seguranca-winget-ci.md). Modelos WinGet `br.WinCoreManager`, validação de referência da v1.0.0, guia público de verificação SHA-256/ECDSA P-256, revisão de licenças, SBOM preliminar e gerador, investigação do CI e regressão WPF reproduzida e corrigida no teste. Ciclo real e SBOM da 1.0.1 na Etapa 06. Metadados finais e validação do catálogo em 08B. |
| 06 | [Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md) — Integração e entrega dos candidatos locais, com builds Release, suíte integral, paridade, integridade, smoke trilíngue e SBOM. Ciclo instalado e laboratório elevado pendentes em Windows descartável. |
| 07 | Concluída: o proprietário aprovou a homologação manual do portátil no commit `eb5a762e579ebf17d8b3bd0b0d34218ff3da9666`. Os [cenários NOT-RUN da Etapa 06](stable-1.0.1-etapa06-integracao-validacao.md#cenários-not-run) mantêm seu registro histórico. |
| 08 | Planejada (GPT 6.2 Sol): integração final, CI oficial, preparação para assinatura e publicação da v1.0.1, com assinatura de produção e publicação pelo proprietário. |
| 08A | Em validação: CI oficial no SHA do PR, com suíte integral, builds, Nebula, gates de segurança, paridade EXE/ZIP, testes elevados e ciclo do instalador. Confirmar a atualização instalada 1.0.0 → 1.0.1 e a preservação dos dados em ambiente isolado. Merge condicionado à aprovação dos checks e à autorização final do proprietário. |
| 08B | Planejada (pós-publicação): finalizar manifestos WinGet com URL e SHA-256 reais do instalador oficial; submeter `br.WinCoreManager` ao `microsoft/winget-pkgs` mediante autorização e acompanhar avaliação (sem garantia de aprovação); consultar hashes oficiais no VirusTotal e enviar arquivos públicos apenas mediante autorização, documentando resultados reais incluindo eventuais detecções; atualizar site e documentação com instruções WinGet após aprovação; incentivar feedback orgânico dos usuários. |

## Pendências públicas da Etapa 05B

- Aplicar About e URL do site, configurar topics e ativar GitHub Discussions mediante autorização.
- Publicar as melhorias dos READMEs após integração. Revisar a limpeza autorizada de branches antigas e preservar `claude/trusting-torvalds-01cc74`.

## Proposta para a Etapa 08B

No repositório separado do site, identificar a origem de `X-Robots-Tag: noindex` observado na resposta HTTP 200 de `https://wincoremanager.pages.dev/`. Permitir indexação no endereço oficial de produção e manter `noindex` em previews. Conferir `robots.txt`, sitemap, canonical e hreflang no deploy efetivo.
