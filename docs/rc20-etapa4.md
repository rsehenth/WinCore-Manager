# WinCore Manager 1.0.0-rc.20 — Etapa 4

## Aba Resumo da Manutenção

Registro e Resumo ficam no mesmo cartão, na ordem original de leitura da página. O Registro recebe as linhas da sessão e mantém o limite visual existente de 600 linhas. A saída do Windows é exibida no idioma em que foi recebida, inclusive quando coincide com um texto traduzível do WinCore. Os executores de Manutenção preservam os espaços das linhas e as linhas vazias capturadas. As mensagens do próprio aplicativo continuam usando a localização existente.

O `MaintenanceViewModel` mantém a seleção da aba, o registro e o resumo da última operação nesta sessão. A operação em andamento substitui o resumo anterior assim que o usuário confirma o comando e obtém acesso aos recursos necessários. O identificador do CHKDSK inclui o volume selecionado. Alternar as abas ou navegar pelo aplicativo não executa comandos. O cartão de progresso, o token de cancelamento e o histórico continuam associados à operação original.

O cartão Eventos do Windows continua como consulta e visualização de eventos. O Resumo abrange os sete comandos do catálogo e o Reparo Completo.

## Arquitetura e evidências

O `MaintenanceService` fornece ao interpretador o `MaintenanceOutcome` existente com identidade de catálogo, argumentos efetivos, estado, código, resultado do processo e suas saídas. Esses dados são usados em memória. O histórico SQLite conserva o esquema, os registros por comando e o estado operacional anterior. Os registros de sessões antigas não são reinterpretados.

O `MaintenanceInterpreter` usa regras determinísticas por família de ferramentas. A prioridade é o estado de execução, incluindo cancelamento e captura incompleta, seguido dos códigos de significado documentado e das mensagens terminais compatíveis. No executor direto stdout e stderr chegam separadamente. O auxiliar elevado já encaminhava as duas saídas do comando por um fluxo comum. Avisos locais de coleta não servem de evidência semântica.

A cópia usada pelo interpretador normaliza maiúsculas, acentos decompostos, quebras, espaços, BOM e nulos. Os executores mantêm a configuração anterior de UTF‑16 para SFC e página OEM para as outras ferramentas. O classificador reconhece mensagens em PT-BR e EN-US independentemente do idioma escolhido na janela. `MaintenanceSummaryDisplay` resolve os textos pelos recursos do aplicativo, inclusive ao mudar o idioma depois da execução.

### Matriz de interpretação

| Operação | Evidência e resumo | Orientação |
| --- | --- | --- |
| **SFC VerifyOnly** | Mensagem terminal sem violações ou com violações detectadas. O modo faz apenas verificação. Saída de reparo nesse modo é incompatível. | Sem ação quando limpo. SFC Scannow quando há violações. |
| **SFC Scannow** | Mensagens terminais distinguem ausência de violações, reparo confirmado, reparo explicitamente parcial e arquivos não reparados. A frase “não conseguiu corrigir alguns” confirma pendências, com reparos anteriores indeterminados. O SFC também pode indicar falha de análise ou reparo pendente de reinicialização. | Nenhum reparo adicional indicado quando limpo. Verificar o sintoma após reparo. Consultar Registro e CBS.log para arquivos pendentes. Reiniciar quando o Windows confirmar a necessidade. |
| **DISM CheckHealth** | Consulta rápida de registros existentes. Distingue ausência de corrupção registrada, imagem reparável e imagem não reparável. | Sem reparo indicado pela consulta quando limpa. ScanHealth quando reparável. Suporte do Windows quando não reparável. |
| **DISM ScanHealth** | Análise do repositório com confirmação de ausência de corrupção, imagem reparável ou imagem não reparável. | Sem reparo indicado quando limpo. RestoreHealth quando reparável. Suporte do Windows quando não reparável. |
| **DISM RestoreHealth** | Mensagem de restauração concluída confirma a conclusão do comando. Corrupção ainda reparável sem conclusão, falha de restauração e origem indisponível têm resultados próprios. Contagem explícita de reparos maior que zero e menor que o total encontrado confirma reparação parcial. | Verificar arquivos protegidos com SFC se necessário após a restauração. Consultar Registro e logs do DISM em falhas. Conferir Windows Update ou obter orientação para uma origem compatível quando os arquivos de origem não estiverem acessíveis. |
| **CHKDSK `<unidade>: /scan`** | Confere argumentos e mensagens do sistema de arquivos NTFS. O código `0` acompanhado de mensagem limpa confirma ausência de erros detectados. O código `1` acompanhado de correções confirma reparo. Os códigos `2` e `3` têm múltiplos significados e exigem texto que indique problemas ou necessidade de uma etapa adicional. Mensagens próprias identificam falha de acesso. | Sem reparo indicado quando limpo. Se houver pendência, preservar os dados e consultar a ação indicada no Registro. A verificação on-line avalia o sistema de arquivos. |
| **Flush DNS** | Confirmação do ipconfig e código zero confirmam limpeza do cache de resolução local. Mensagem de falha informa que o cache não foi limpo. | Testar o endereço afetado e, se a falha persistir, investigar conexão e DNS. |
| **Reparo Completo** | Analisa DISM RestoreHealth e SFC Scannow separadamente. Mostra fases iniciadas ou ausentes, achados e pendências. Exige resultado conclusivo nas duas fases para consolidar conclusão. Distingue parte concluída, falha, inconclusivo, cancelamento e reinicialização. | Verificar o sintoma após conclusão. Em pendências, seguir a orientação da fase correspondente. |

O DISM reconhece `0x800F081F` e `0x800F0906` para arquivos de origem indisponíveis, `0x800F0830` para imagem que o servicing não pode reparar e `0x80070005` para acesso negado. `5`, `740` e `87` identificam acesso negado, elevação necessária e parâmetro inválido quando aplicáveis ao executor ou DISM. `3010` para RestoreHealth indica reinicialização necessária. O código pode informar a necessidade de reiniciar mesmo quando a saída de diagnóstico está incompleta, desde que o término aplicável tenha sido observado. Recomendações são texto. A janela nunca inicia o próximo comando nem reinicia o Windows com base no resumo.

Um código zero, uma barra em 100%, uma mensagem genérica de término ou um aviso de progresso isolado não estabelecem diagnóstico. Mensagens desconhecidas, saídas insuficientes, códigos não reconhecidos sem evidência conclusiva e resultados incompatíveis ficam inconclusivos. Cancelamento e supervisão interrompida não permitem atestar a saúde do sistema. Versões e idiomas de saída diferentes podem exigir novas evidências antes que uma regra seja acrescentada.

### Reserva da Etapa 3

O semáforo local, o recibo persistente, a observação de processos e a confirmação para interromper reparos seguem o fluxo existente. A reserva permanece durante todas as fases executadas do Reparo Completo. O Resumo é uma interpretação do resultado, sem autoridade sobre a reserva. Quando o DISM retorna `3010` com término conclusivamente observado, o Resumo pode confirmar a necessidade de reiniciar mesmo com recuperação pendente no fluxo de execução. O fluxo existente mantém o recibo e não inicia o SFC nesse caso.

A linha composta com `Falha` da Etapa 3 vem de `UninstallBatchRunner` em `UninstallExecution.cs`. A interpolação acrescenta `UninstallExecutionResult.OutcomeLabel`, que usa o texto-fonte em PT-BR. A linha pertence ao Desinstalador. Sua localização fica registrada para a Etapa 9.

### Fontes técnicas

- Modos do SFC e mensagens terminais. [Microsoft Learn — SFC](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/sfc) · [Microsoft Support — EN-US](https://support.microsoft.com/en-us/windows/experience/backup-recovery/use-the-system-file-checker-tool-to-repair-missing-or-corrupted-system-files) · [Microsoft Support — PT-BR](https://support.microsoft.com/pt-br/windows/experience/backup-recovery/use-the-system-file-checker-tool-to-repair-missing-or-corrupted-system-files)
- Modos do DISM, fontes e diagnóstico do repositório. [Microsoft Learn — opções de servicing](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/dism-operating-system-package-servicing-command-line-options?view=windows-11) · [Reparar uma imagem do Windows](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image?view=windows-11) · [Erros e contagens de reparação](https://learn.microsoft.com/en-us/troubleshoot/windows-server/installing-updates-features-roles/fix-windows-update-errors) · [Imagem não reparável](https://learn.microsoft.com/en-us/troubleshoot/azure/virtual-machines/windows/troubleshoot-cbs-component-store-corruption-azure-vm)
- Códigos nativos e escopo da verificação on-line e do cache. [Microsoft Learn — Win32 até 499](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--0-499-) · [Win32 500–999](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--500-999-) · [Win32 1700–3999](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--1700-3999-) · [CHKDSK e códigos de saída](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk) · [ipconfig /flushdns](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/ipconfig)
- Amostras de texto exibido, usadas como fixtures representativas. [SFC VerifyOnly em PT-BR](https://learn.microsoft.com/pt-br/answers/questions/3731952/comandos-para-reparo) · [DISM reparável e origem indisponível](https://learn.microsoft.com/en-us/answers/questions/1013337/sfc-dism-error-0x800f081f-%28the-source-files-could) · [Flush DNS em PT-BR](https://ajuda.app.ufgd.edu.br/imprimirArtigo/199)

## Verificação e limites

Os testes do interpretador usam fixtures derivadas da documentação e de exemplos de console. A integração WPF dirige comandos com executores simulados, alterna a aba pelo padrão de seleção WPF, muda o idioma e navega sem interromper a operação. O teste de processo usa um comando de teste que apenas emite stdout e stderr. As regressões da Etapa 3 verificam reservas de pacotes, cancelamento entre fases, observação de processo e histórico. O cenário visual usa `--rc20-maintenance-summary` do VisualHarness e verifica a ordem das abas, foco, contraste de texto, quebra de linhas e acesso ao fim do resumo por rolagem.

| Verificação final | Resultado e evidência |
| --- | --- |
| Testes direcionados em Release | 170 aprovados, zero falhas e zero ignorados. Inclui 58 casos do interpretador. `etapa4-direcionados-entrega.trx`. |
| Aplicativo e VisualHarness | Release com `-warnaserror`, zero avisos e zero erros nos dois builds. `build-app-release.log` e `build-harness-release.log`. |
| Inspeção visual em WPF | 104 capturas, 13 por combinação de Dark/Light, PT-BR/EN-US e 840 × 420/1280 × 820 DIPs. Abrange estado inicial, andamento, cancelamento, limpo, corrupção, reparação, parcial, falha, reinicialização, inconclusivo, Reparo Completo e alternância para o Registro. A rolagem alcançou a recomendação final na janela mínima. Os logs `*-visual.log` registram as verificações de contraste e layout. |
| Abertura portátil isolada | Hashes do EXE, DLL principal e recursos EN-US iguais aos da saída Release. Janela identificada em 1280 × 820 pixels, dados no diretório portátil e encerramento normal com código 0. `smoke-portatil.log`. |

O primeiro teste do interpretador falhou na compilação pela ausência dos tipos novos, como esperado no ciclo TDD. A primeira implementação aprovou 41 casos. Uma compilação intermediária ajustou o uso de `TabItemAutomationPeer`. A primeira rodada ampliada encontrou uma expectativa antiga de remoção de espaços finais do executor elevado. A regressão agora exige os espaços originais. Uma rodada executada junto com o VisualHarness apresentou quatro timeouts na fila de testes WPF. A reexecução sem concorrência com o VisualHarness e com caminho temporário absoluto nativo aprovou todos os testes. A causa exata dos timeouts não foi isolada.

Os pilotos visuais corrigiram a medição de contraste em gradientes e a exibição e quebra das seções do resumo. A inspeção também identificou o botão de cancelamento inicial em português sob EN-US. O vínculo WPF passou a usar os recursos de idioma diretamente. A primeira tentativa de encerramento da cópia portátil expirou após identificar o handle da janela. A reexecução aguardou a janela ficar visível, deu tempo para a inicialização e encerrou pela automação da janela principal.

Os estados visuais usam saídas sintéticas. Nenhuma reparação real, reinicialização ou corrupção induzida faz parte desta validação. A homologação com máquinas reais, diferentes versões do Windows, saídas nativas com UAC e cenários reais de reparação permanece na Etapa 9.

O executável de desenvolvimento fica em `src/WinCoreManager/bin/Release/net10.0-windows/WinCoreManager.exe`. Capturas em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa4\capturas`. Logs de teste, build, VisualHarness, Graphify e abertura portátil em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa4\validacao`.

O Graphify atualizou o grafo de código com a ferramenta instalada e confirmou os nós do interpretador e da apresentação. O ambiente bloqueou a remoção recursiva da área temporária verificada em `D:\Testes\Temp\WinCoreManager\rc20-etapa4-712f4a`. Essa área conserva as cópias descartáveis dos testes e das capturas. As evidências finais estão nos caminhos acima.

## Arquivos da Etapa 4

| Área | Arquivos |
| --- | --- |
| Modelo e interpretação | `MaintenanceDiagnostic.cs`, `MaintenanceInterpreter.cs` |
| Execução e captura | `MaintenanceService.cs`, `ProcessRunner.cs`, `ElevatedMaintenanceRunner.cs` |
| Apresentação e idiomas | `MaintenanceViewModel.cs`, `MaintenanceViewModel.Summary.cs`, `MaintenancePage.xaml`, `MaintenancePage.xaml.cs`, `Strings.resx`, `Strings.en-US.resx` |
| Testes e inspeção | `MaintenanceSummaryTests.cs`, `MaintenanceSummaryPresentationTests.cs`, `ProcessRunnerTests.cs`, `Rc20ModuleConcurrencyTests.cs`, `tools/VisualHarness/Program.cs`, `Rc20MaintenanceSummaryCapture.cs` |
| Documentação | `rc20-etapa4.md`, `rc20-roadmap.md` |
