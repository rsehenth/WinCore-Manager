# WinCore Manager 1.0.0-rc.20 — Etapa 3

## Independência dos módulos

O shell propagava o estado geral da Manutenção e a busca de Atualizações para a disponibilidade do Desinstalador. O inventário do Desinstalador também bloqueava a Manutenção. A trava persistente já protegia instalações e desinstalações, mas era liberada entre itens de um lote WinGet. Outra instância podia entrar nesse intervalo.

O `MainViewModel` mantém as instâncias dos ViewModels durante a navegação. A indisponibilidade compartilhada vem da operação que afeta pacotes ou de uma pendência de recuperação. As buscas, filtros, seleção e análise de resíduos somente leitura usam o estado local. A janela de limpeza de resíduos, que permite alterar arquivos, continua sujeita às restrições existentes. A execução de um comando confirma novamente a disponibilidade após o consentimento. Uma tentativa recusada precisa de novo comando explícito.

Manutenção, Desinstalador e Atualizações mantêm seus próprios tokens, progresso e resultados. A consulta de atualizações executa a listagem WinGet sem selecionar um pacote para execução. O inventário é uma fotografia e pode refletir alterações concorrentes. Antes de executar, o Desinstalador e o WinGet continuam usando suas revalidações e políticas de lançamento. O cancelamento de observação ou da fila não certifica a saída de um processo. A recuperação de recibos compartilhados continua acessível em Atualizações, inclusive quando o recibo nasceu em outra página. Os detalhes operacionais e os registros de histórico continuam associados ao módulo de origem. [Documentação do WinGet](https://learn.microsoft.com/en-us/windows/package-manager/winget/upgrade)

> **Revisão pós-homologação.** A matriz abaixo foi substituída. A homologação mostrou que SFC VerifyOnly bloqueava a desinstalação do Unity. DISM, SFC e CHKDSK ocupavam a reserva de pacotes, e o fixture desta etapa usava apenas o Flush DNS. Agora somente os reparos ocupam essa reserva. Diagnósticos SFC/DISM usam o gate de servicing, e CHKDSK /scan não usa reservas. [Correção de concorrência](rc20-correcao-concorrencia.md)

## Matriz efetiva

| Operação ativa | Inventário do Desinstalador | Busca de Atualizações | Flush DNS | DISM/SFC, CHKDSK e Reparo Completo | Instalação, atualização ou remoção de pacote |
| --- | --- | --- | --- | --- | --- |
| Inventário do Desinstalador | Estado local | Sim | Sim | Sim | Atualizar ou instalar em outro módulo |
| Busca de Atualizações | Sim | Estado local | Sim | Sim | Desinstalar ou instalar em outro módulo |
| Flush DNS | Sim | Sim | Estado local | Estado local | Sim |
| DISM/SFC ou CHKDSK, incluindo o Reparo Completo | Sim | Sim | Estado local | Exclusivo | Bloqueado |
| Atualização/instalação WinGet, APPX/MSIX ou instalador clássico | Sim | Estado local durante a atualização | Sim | Bloqueado | Bloqueado |
| Desinstalação MSI, EXE ou APPX | Estado local durante a desinstalação | Sim | Sim | Bloqueado | Bloqueado |
| Recibo sem conclusão certificada ou em revisão | Sim | Sim, fora da revisão local ativa | Sim | Bloqueado | Bloqueado |

- **Consulta e planejamento.** A navegação permanece disponível. Seleções de outra página persistem em conflitos de execução. Exemplo de simultaneidade nos três módulos é Flush DNS, atualização de um aplicativo e inventário de desinstalação. Outro é Flush DNS, desinstalação e busca de atualizações.
- **Aplicativos e tecnologias de instalação.** WinGet usa ID e fonte. O Desinstalador pode usar ProductCode MSI, registro ARP, identidade APPX ou a linha de comando de um fabricante. Não existe correspondência confiável para todos os instaladores. A operação permanece exclusiva mesmo para IDs diferentes. O bloqueio cobre tanto um produto acessado pelos dois mecanismos quanto pacotes distintos que possam usar MSI, AppX Deployment ou delegar a outros instaladores. O diagnóstico informa a operação em curso, a pendência ou a atividade observada do Windows Installer.
- **Servicing e disco.** DISM CheckHealth, DISM ScanHealth e SFC VerifyOnly consultam o estado do Windows. O acesso simultâneo ao servicing com instaladores arbitrários não foi autorizado. DISM RestoreHealth e SFC Scannow podem reparar componentes. DISM pode recorrer ao Windows Update. CHKDSK /scan pode reparar metadados na unidade selecionada, e o volume de destino de um instalador genérico pode ser desconhecido. A interface deste módulo Atualizações executa atualizações de aplicativos via WinGet. O Windows Update executado externamente continua sob a arbitragem do Windows. Flush DNS limpa o cache do resolvedor e usa apenas o estado operacional local da Manutenção. [DISM](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image?view=windows-11) · [CHKDSK](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk) · [ipconfig](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/ipconfig)

## Aquisição, cancelamento e falhas

O `WinGetInterruptionStore` continua como autoridade para mudanças de pacote. As reservas externas usam `BeginExternal`. O lote WinGet abre o mesmo arquivo de trava em modo exclusivo, verifica o recibo com o arquivo aberto e mantém o handle até terminar. Preparação, recibos individuais, checkpoints e verificação de versões operam sob a mesma reserva. Descartar um recibo de item não descarta a reserva do lote. Nenhum caminho espera por uma segunda trava desse domínio. Uma tentativa concorrente recebe uma recusa imediata, inclusive entre fases e itens. O bloqueio em arquivo abrange instâncias com o mesmo diretório de recibos, incluindo cópias portáteis do mesmo perfil. O controle de processo e a arbitragem de Windows Installer, AppX e servicing continuam necessários para operações externas. O WinCore consulta a atividade do Windows Installer e preserva as verificações e os erros nativos quando a situação muda depois da consulta. [Windows Installer](https://learn.microsoft.com/en-us/windows/win32/msi/-msiexecute-mutex)

A Manutenção conserva seu semáforo local. O Reparo Completo conserva a reserva persistente antes do DISM, entre as etapas e até terminar o SFC. Cada fase grava a intenção antes de lançar e recebe evidência de processo própria. Cancelamento antes do lançamento permite encerrar sem iniciar a etapa. Cancelamento após o início pede ação ao controle da própria operação e aguarda o resultado observado. Quando faltam evidências ou um instalador pode continuar ativo, a trava de arquivo é fechada ao terminar a supervisão e o recibo persistente mantém o bloqueio até a reconciliação. Um recibo ilegível de Manutenção não autoriza uma liberação automática. Falhas conclusivas de inicialização ou de execução liberam a reserva. A liberação verifica a propriedade do recibo, e o descarte é idempotente.

O histórico reaproveita o SQLite e o formato anterior. O serviço compartilhado serializa assincronamente as escritas, incluindo inserções, expurgo e limpeza. Consultas continuam usando conexões de leitura com a sincronização de inicialização de esquema existente. A trava do histórico protege o banco, sem manter as operações externas esperando umas pelas outras.

## Atualizador do WinCore

`MainWindow` consulta os estados locais e as reservas de pacotes antes de fechar para atualização ou transferir para uma sessão elevada. O fechamento normal preserva o fluxo de espera ou desligamento supervisionado. A confirmação para interromper um reparo usa a janela principal mesmo após navegar para outra página. Se o diálogo não estiver disponível, o comando preserva a operação ativa. O atualizador ainda repete o controle antes de iniciar o helper, após preparar o pacote e após a confirmação. A integridade, as assinaturas P-256, a identidade do helper, o progresso, cancelamento, transação de substituição, recuperação e rollback usam a implementação existente.

## Verificação

Os dois testes iniciais reproduziram o bloqueio durante manutenção compatível e a abertura da trava entre itens WinGet. Ambos passaram após as correções. A primeira invocação usou um filtro sem testes correspondentes e foi repetida com os nomes qualificados. Uma compilação intermediária detectou um `using` ausente e outra tratou uma regra do analisador xUnit como erro. As duas foram corrigidas. A primeira rodada ampla executou 780 testes, com 767 aprovados e 13 falhas. Doze eram verificações de WPF que ainda esperavam disponibilidade de DISM ou SFC durante mudanças de pacote. A outra reproduziu a perda potencial de gravações com `SQLITE_BUSY` e motivou a serialização das escritas. A reexecução direcionada ampliada aprovou **814 testes**, com zero falhas e zero ignorados. O conjunto inclui 162 casos do atualizador e 32 de estresse existente, pontuação e metodologia do Benchmark.

O teste de cancelamento descobriu que a ausência do diálogo após navegação podia cancelar um reparo sem a confirmação própria. O primeiro build do teste encontrou a DLL ocupada por uma rodada em execução. A cópia de teste isolada reproduziu a falha. A correção manteve o diálogo na janela principal e tornou obrigatória sua resposta para sinalizar a interrupção de reparo. A rodada final em saída isolada aprovou **184 testes**, com zero falhas e zero ignorados. Ela inclui novamente os 162 casos de atualização portátil, prontidão, verificação de identidade, assinatura, cancelamento e recuperação.

Os cenários direcionados usam executores falsos, barreiras `TaskCompletionSource`, processos de teste e um banco SQLite descartável. Exercitam as seis direções, os três módulos simultâneos, cancelamento independente e tardio, falha, histórico, reservas concorrentes, duplicação de início e recuperação. O VisualHarness gerou **104 capturas** com `--rc20-concurrency` em Dark e Light, PT-BR e EN-US, com 840 × 420 e 1280 × 820 DIPs. O cenário dirige os ViewModels por comandos com executores simulados e verifica no WPF os estados, as dicas localizadas e o texto acessível de conflito. O log legado do cenário sintético de desinstalação mantém o rótulo textual `Falha` em uma linha composta, inclusive na captura EN-US. As mensagens de conflito verificadas usam o idioma selecionado.

Aplicativo e VisualHarness compilaram em Release com `-warnaserror`, zero erros e zero avisos. O executável de desenvolvimento está em `src/WinCoreManager/bin/Release/net10.0-windows/WinCoreManager.exe`. A cópia portátil de teste conferiu os hashes do EXE e da DLL, abriu a janela principal de 1280 × 820 e encerrou com código `0`. Os arquivos PNG ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa3\capturas`. TRX, logs de compilação, verificações de bindings e smoke test ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa3\validacao`.

## Arquivos

| Área | Arquivos |
| --- | --- |
| Reserva, processo e persistência | `WinGetInterruptionStore.cs`, `WinGetInterruptionStore.Queue.cs`, `PackageChangeReservation.cs`, `MaintenanceService.cs`, `HistoryService.cs` |
| Estado e comandos | `MainViewModel.cs`, `MaintenanceViewModel.cs`, `MaintenanceModels.cs`, `UninstallersViewModel.cs`, `UninstallersViewModel.OptionalApps.cs`, `FunctionalWindowsViewModels.cs`, `UpdatesViewModel.cs` e parciais `Batch`, `Operation` e `Recovery` |
| Interface e recursos | `MainWindow.xaml.cs`, `MaintenancePage.xaml`, `MaintenancePage.xaml.cs`, `LocExtension.cs`, `Strings.resx` e `Strings.en-US.resx` |
| Testes | `Rc20ModuleConcurrencyTests.cs`, `MaintenanceCancellationTests.cs`, `PackageCoordination12KTests.cs`, `PackageRecovery14ATests.cs`, `PackageRecovery14CTests.cs`, `StartupPresentationTests.cs` e `WinGetOperationTests.cs` |
| Inspeção visual | `tools/VisualHarness/Program.cs` e `tools/VisualHarness/Rc20ConcurrencyCapture.cs` |
| Documentação | `rc20-etapa3.md`, `rc20-roadmap.md`, `rc20-backlog.md` e a referência atualizada em `rc20-etapa2.md` |

## Limites da homologação

Os testes não executam reparo real, desinstalação, alteração de serviços protegidos nem instalação ou atualização real de aplicativos. Continua pendente confirmar a coexistência em sistemas com Windows Update, MSI e instaladores de terceiros ativos em sessões reais. A coordenação entre perfis Windows depende das proteções do sistema, e instaladores genéricos podem delegar a processos invisíveis ao observador. Os registros de pendências da RC.19 e das Etapas 1 e 2 seguem para a auditoria consolidada da [Etapa 9](rc20-roadmap.md). Os novos testes de estresse de RAM e discos estão no [backlog futuro](rc20-backlog.md).
