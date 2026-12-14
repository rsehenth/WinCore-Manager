# WinCore Manager 1.0.1 — Etapas 01 e 02

A tag oficial anotada `v1.0.0` foi conferida no GitHub. Ela resolve para `90175d83440b0238fa0f953ba3f30f92482d9473`, base da branch `feature/stable-1.0.1`. A worktree do ciclo é `D:\Testes\Worktrees\WinCoreManager\stable-1.0.1`. As evidências ficam em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa01-02`.

## Etapa 01 — Atualizações

A linha já guardava `LastAttempt` por aplicativo. O clique em **Falha** apenas selecionava uma aba no painel de registros. A aba reunia trechos de log, uma recomendação genérica e um botão de repetição. O novo modal recebe a mesma tentativa imutável pelo botão da linha ou pelos itens de Resultados e Tentativas anteriores. Mostra o aplicativo, as duas versões, o resultado, **O que aconteceu?**, **Recomendação** e os códigos disponíveis em texto secundário. O botão Fechar, Esc e o X encerram a janela modal e devolvem o foco ao controle de abertura.

As tentativas novas guardam, no Histórico existente, os códigos adicionais que têm procedência confirmada. O aplicativo continua lendo os registros anteriores, inclusive os que não guardam a versão pretendida. O modal usa o status da tentativa e os códigos de retorno para explicar o ocorrido. O fluxo de execução, verificação, recibos e efeitos sonoros continua regido pelos serviços existentes. A ação **Copiar detalhes** usa os campos da tentativa e as mensagens localizadas, sem copiar saída de processo, logs, argumentos ou caminhos.

| Diagnóstico | Código ou evidência |
| --- | --- |
| Nenhum instalador aplicável | `0x8A150010`. No Stirling PDF 3.6.0 → 3.6.1, orienta consultar o atualizador do aplicativo ou obter uma versão compatível no site oficial. |
| Nenhuma atualização aplicável | `0x8A15002B`. |
| Download incompleto ou com falha | `0x8A150008`, `0x8A15002E`. |
| Conectividade | `0x8A150107`, `0x80072EE7`, `0x80072EFD`. |
| Permissão | `0x8A150019`, `0x80070005`, ou Win32 `5`, `740`, `1314` quando a falha ocorre ao iniciar o processo. |
| Aplicativo em execução ou arquivo em uso | `0x8A150101` para aplicativo em execução. `0x8A150103` e `0x8A150111` para arquivo ou pacote em uso. |
| Pacote indisponível ou instalação incompatível | `0x8A150014` para o pacote ausente. `0x8A150113` e `0x8A150114` para falta de suporte. |
| Hash ou assinatura | `0x8A150011` para hash divergente. `0x8A15002D`, `0x800B0100`, `0x800B0109`, `0x80096010` para falha de verificação, incluindo integridade ou confiança. A recomendação mantém as verificações ativas. |
| Falha ao executar o instalador | `0x8A150006`, `0x8A15001E`, `0x8A150049`, `0x8A150115`. Um código explícito do instalador aparece em campo separado quando o WinGet o fornece em formato reconhecido. |
| Reinício antes de atualizar | `0x8A15010A`. Os demais estados de reinício continuam com o tratamento do fluxo existente. |
| Causa indeterminada | Outros códigos recebem a orientação de consultar os detalhes técnicos ou o atualizador oficial. |

A interpretação dos códigos WinGet usa a [tabela oficial](https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md). Os valores Win32 e de confiança foram conferidos no Windows SDK 10.0.26100.0. O exemplo Stirling PDF foi reproduzido com fixture. A tentativa real do proprietário e os instaladores de terceiros ficaram fora dos testes.

## Etapa 02 — Saúde dos Discos

A baseline obtém o inventário pelo provedor Windows, usando a identidade do disco para validar o handle. Para ATA, a leitura de previsão vem de `IOCTL_STORAGE_PREDICT_FAILURE` e os logs ATA complementam temperatura, horas e desgaste quando o dispositivo fornece os dados. Para NVMe, o aplicativo consulta a página SMART / Health `02h` por meio das propriedades de dispositivo e adaptador. O módulo de Sensores usa ainda contadores de confiabilidade WMI como alternativas para algumas leituras, preservando os estados de ausência e erro.

O Seagate **ST8000DM004-2U9188** local tem 8.001.560.609.280 bytes e 13.377 horas na página ATA geral. A consulta nativa retornou 516 bytes, com `PredictFailure=0`, checksum ATA válido e contadores realocado, pendente e não corrigível iguais a zero. O log ATA `04h` anunciou as páginas `00h, 01h, 03h, 04h, 05h, 06h`. A página de resistência de estado sólido `07h` estava ausente. As classes WMI legadas exigiram acesso adicional nesta sessão e a associação moderna de confiabilidade não retornou leitura para o modelo. A documentação pública do fabricante trata os valores individuais como proprietários e não fornece uma métrica de vida restante para esse HDD. As leituras estão em `smart-seagate-leitura.txt` e `smart-seagate-ata-estatisticas.txt`. [Manual do modelo](https://www.seagate.com/www-content/product-content/barracuda-fam/barracuda-new/en-us/docs/100805918n.pdf) · [Interpretação SMART da Seagate](https://www.seagate.com/support/kb/how-do-i-interpret-smart-diagnostic-utilities-results-203971en/).

O caminho ATA preserva separadamente o estado da consulta e o valor de previsão. Uma resposta positiva continua crítica, inclusive sem atributos decodificáveis. Uma resposta negativa informa o resultado da consulta, e a condição saudável ainda exige dados ATA válidos. Consulta sem suporte, indisponível ou com erro tem apresentação própria. Leituras parciais continuam visíveis. O identificador técnico fica nos modelos e a interface apresenta a condição, a disponibilidade da leitura e o resultado da previsão em linguagem localizada. [Contrato do IOCTL](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddstor/ni-ntddstor-ioctl_storage_predict_failure) · [Descritor de consulta](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddstor/ns-ntddstor-_storage_protocol_specific_data).

O cartão compartilhado por Manutenção e pelo modal de Sensores mostra **Vida útil percentual não informada** quando o dispositivo não fornece estimativa. Nos HDDs, um tooltip explica a limitação. SSDs mantêm a estimativa baseada em desgaste válido do dispositivo, com explicações diferentes para ATA e NVMe. Os atributos SMART normalizados, horas e contadores continuam como dados de condição e diagnóstico. As consultas permaneceram assíncronas, com os mesmos caches e frequência. A verificação do disco real usou consultas de leitura sem iniciar autotestes. [Estatística ATA de resistência para SSDs](https://www.intel.co.jp/content/dam/www/public/us/en/documents/product-specifications/ssd-530-sata-specification.pdf#page=21) · [Log NVMe](https://learn.microsoft.com/windows/win32/api/nvme/ns-nvme-nvme_health_info_log).

## Verificação

As quatro compilações independentes usaram .NET SDK 10.0.404, Release, `-warnaserror --no-incremental` e artefatos separados. Os logs `build-solution-final.log`, `build-visual-final.log`, `build-verifier-final.log` e `build-nebula-final.log` registram zero erros e zero avisos.

Os testes direcionados passaram 63 de 63. O conjunto cobre o código Stirling PDF, categorias conhecidas e desconhecidas, códigos por procedência, lote com duas falhas, histórico, cópia segura, idiomas, abertura pelo botão da linha, Esc, Fechar, fechamento do sistema, retorno do foco, resultado nativo, desgaste válido e ausente, e a apresentação compartilhada. O teste de cópia usa uma área de transferência simulada e verifica o conteúdo que o comando envia. A primeira execução, preservada em `test-etapas.log`, detectou um acento corrompido no prefixo do instalador em português e a falta da raiz de fontes no diretório isolado de testes. A execução final incluiu ambos os cenários com as correções.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Testes direcionados | 63 aprovados, zero falhas e zero ignorados | `etapas-final.trx` |
| Regressões de WinGet, recuperação, sensores e localização | 218 aprovadas, zero falhas e zero ignoradas | `regressoes.trx` |
| Nebula | 54 aprovados, zero falhas e zero ignorados | `nebula.trx` |
| Smoke WPF | PT-BR → EN-US → ES → PT-BR. Navegação e persistência OK, saídas código 0, zero processos residuais e `integrity_check=ok` com `user_version=1`. | `smoke.log` |
| Inspeção visual com fixtures | Modal de Atualizações nos três idiomas, temas claro e escuro, e Saúde dos Discos em Manutenção e Sensores. Capturas a 100% e 150% de escala de renderização. | `visual/`, `visual-fixtures-final.log` |
| Graphify | 22.189 nós, 72.209 arestas e 626 comunidades. A consulta localiza o modal e a interpretação de previsão SMART. O extrator mantém o aviso conhecido em `MemoryBenchmark.cs`. | `graphify.log`, `graphify-query.txt`, `graphify-out/GRAPH_REPORT.md` |

A automação do smoke desativou sons apenas nas configurações da cópia de teste. A reprodução audível, o Windows 10, outros controladores físicos e as políticas de elevação de outras máquinas não foram exercitados. A escala de 150% é de renderização da fixture. O roteiro visual legado de Saúde dos Discos foi encerrado quando ficou aguardando o modal introduzido na 1.0.0. A nova captura dos dois pontos de entrada usou as janelas e o cartão compilados com dados isolados.

## Arquivos alterados

- Atualizações: `UpdateFailureViewModel.cs`, `UpdateFailureWindow.xaml` e seu code-behind, `UpdatesPage.xaml` e seu code-behind, `UpdatesViewModel.cs`, `UpdatesViewModel.Batch.cs`, `UpdatesViewModel.Diagnostics.cs` e `WinGetFailureDiagnostics.cs`.
- Saúde dos Discos: `DiskHealth.cs`, `WindowsSmart.cs`, `DiskHealthViewModel.cs`, `DiskHealthCard.xaml`, `DiskHealthDetailsWindow.xaml` e seu code-behind.
- Localização: `Strings.resx`, `Strings.en-US.resx` e `Strings.es.resx`.
- Testes: `UpdateFailureModalTests.cs`, `UpdatesViewModelTests.cs`, `DiskPredictionTests.cs`, `DiskHealthCardTests.cs` e `DiskHealthModalTests.cs`.
- Planejamento e entrega: [roadmap](stable-1.0.1-roadmap.md), [backlog](stable-1.0.1-backlog.md) e este relatório. Os caminhos completos estão em `arquivos-modificados.txt` nas evidências.

A suíte integral e o empacotamento definitivo estão reservados à Etapa 06. A próxima atividade prevista é a execução das Etapas 03 e 04, Monitor de Processos e Histórico da Central de Apps, com DeepSeek 4.1 Flash.
