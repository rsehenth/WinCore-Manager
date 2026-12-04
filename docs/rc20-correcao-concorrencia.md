# RC.20 — Correção pós-homologação: compatibilidade por operação

Na homologação manual da RC.20, com o aplicativo elevado, o proprietário iniciou `sfc.exe /verifyonly` na Manutenção. Em seguida, abriu o Desinstalador, pesquisou e selecionou o Unity 6000.6.2f1. O botão **Desinstalar selecionados** ficou desabilitado com a mensagem “Aguarde a conclusão da operação de manutenção.” A busca de resíduos também ficou indisponível. Esta correção substitui a ocupação genérica da Manutenção por uma política baseada nos recursos realmente usados por cada operação.

## Causa raiz

`MaintenanceToolDef.SharesPackageChangeResources` era `Key != "flushdns"`. Todas as ferramentas, exceto o Flush DNS, eram tratadas como alteração de pacote. A causa tinha duas camadas.

1. **Execução.** `MaintenanceViewModel.RunToolAsync` ocupava a reserva global de alterações de pacotes (`WinGetInterruptionStore.BeginExternal(Maintenance)`) também para diagnósticos. Enquanto ela durava, `UpdatesViewModel.TryReservePackageChange` recusava qualquer desinstalação, atualização ou instalação. Corrigir apenas `CanExecute` deixaria a recusa no serviço.
2. **Interface.** O mesmo valor definia `PackageConflictRunning`. O `MainViewModel` o propagava como `MaintenanceRunning` para o Desinstalador e as Atualizações, e como `AppChangesBlocked` para a Central de Apps. A reserva também ativava `ApplicationBusy` no Desinstalador. Esses sinais desabilitavam a desinstalação, a remoção de apps do Windows, a abertura de **Aplicativos instalados**, a janela de resíduos, a atualização de pacotes e a instalação pela Central de Apps.

Os testes da Etapa 3 não detectaram o problema porque o fixture `ConcurrentModules` usava o Flush DNS como “operação de manutenção”, justamente a única ferramenta isenta. A mensagem vinha de `Message.PackageAction.Maintenance`, exibida em `UninstallersViewModel.UninstallSelectedDisabledReason`, `UninstallersViewModel.OptionalApps` e `UpdatesViewModel.UpdateSelectedDisabledReason`.

## Política anterior e política corrigida

A Etapa 3 registrou que o acesso simultâneo ao servicing com instaladores arbitrários não havia sido autorizado. Por isso, qualquer verificação DISM ou SFC e o CHKDSK ocupavam a mesma reserva das alterações de pacotes. O proprietário autorizou a mudança dessa política. Agora a compatibilidade é decidida por recurso.

| Recurso | Implementação | Quem o detém |
| --- | --- | --- |
| **P — alterações de pacotes** | `WinGetInterruptionStore` com trava `FileShare.None`, recibo persistente e `BatchLease`, além da consulta ao mutex do Windows Installer | Desinstalação individual e em lote, remoção de apps do Windows, atualização WinGet individual e em lote, instalação da Central de Apps, SFC Scannow, DISM RestoreHealth e Reparo Completo |
| **S — servicing do Windows** | Novo `WindowsServicingGate`, com dono único por processo e aquisição atômica por `Interlocked` | SFC VerifyOnly e Scannow, DISM CheckHealth, ScanHealth e RestoreHealth, Reparo Completo, instalação do .NET Framework 3.5 (`Dism /Enable-Feature`) e remoção de apps oficiais do Windows (`Get-` e `Remove-AppxProvisionedPackage -Online`) |
| **M — semáforo da Manutenção** | `MaintenanceService._gate` | Uma ferramenta de Manutenção por vez |
| **U — recibo de resultado incerto** | `UpdatesViewModel.HasInterruptedUpdate` | Processo delegado ou resultado não certificado após interrupção |
| **L — estado local** | `IsBusy` de cada módulo | Operações do próprio módulo |

Regras:

- Somente reparos detêm **P**. Eles reescrevem componentes protegidos, e um instalador ou desinstalador de terceiros pode substituir componentes compartilhados ao mesmo tempo.
- Diagnósticos SFC/DISM detêm somente **S**. Eles não persistem recibo. Por isso, não bloqueiam desinstalações, atualizações nem instalações comuns.
- Operações de aplicativos que chamam o DISM, como .NET 3.5 e apps oficiais do Windows, detêm **P + S**. `WindowsServicingGate.Around` adquire **S** antes de **P**. Uma recusa de **S** não deixa recibo. **S** é liberado junto com a reserva por `PackageChangeReservation.Companion`.
- Enquanto existir **U**, diagnósticos SFC/DISM ficam indisponíveis. Um processo delegado sobrevivente pode estar usando o DISM. CHKDSK e Flush DNS continuam disponíveis.
- CHKDSK /scan não detém **P** nem **S**. Segundo a documentação da Microsoft, ele executa uma verificação *online*. Com `/forceofflinefix`, as correções vão para o reparo offline, o que indica correção online por padrão. Não é, portanto, uma operação somente de leitura. O volume continua montado, e as correções de metadados são coordenadas pelo próprio NTFS com a E/S concorrente. Uma desinstalação no mesmo volume usa E/S comum e não compartilha recursos de pacote ou de servicing. O volume selecionado não altera a classificação.
- Flush DNS altera somente o cache do resolvedor.

[CHKDSK](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk) · [SFC](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/sfc) · [Reparar uma imagem do Windows](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image)

## Matriz de compatibilidade

Linha: operação ativa. Coluna: operação solicitada. **Sim** = coexistem. **P**, **S**, **M**, **U** e **L** indicam o recurso protegido que impede a combinação.

| Ativa \ Solicitada | SFC VerifyOnly, DISM Check/ScanHealth | CHKDSK /scan | Flush DNS | SFC Scannow, DISM RestoreHealth, Reparo Completo | Inventário do Desinstalador | Busca de resíduos | Revisão pós-desinstalação | Janela de resíduos (remoção, restauração da quarentena) | Desinstalação individual ou em lote (EXE, MSI, Store) | Remoção de apps do Windows | Busca de atualizações | Atualização individual ou em lote | Instalação na Central de Apps | Instalação do .NET 3.5 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| SFC VerifyOnly, DISM Check/ScanHealth | M | M | M | M | Sim | Sim | Sim | Sim | Sim | S | Sim | Sim | Sim | S |
| CHKDSK /scan | M | M | M | M | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim |
| Flush DNS | M | M | M | M | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim |
| Reparos | M | M | M | M | Sim | Sim | Sim | P | P | P | Sim | P | P | P |
| Inventário do Desinstalador | Sim | Sim | Sim | Sim | L | L | L | L | L | L | Sim | Sim | Sim | Sim |
| Desinstalação EXE, MSI ou Store | Sim | Sim | Sim | P | L | L | L | L | L, P | L, P | Sim | P | P | P |
| Remoção de apps do Windows | S | Sim | Sim | P | L | L | L | L | L, P | L, P | Sim | P | P | P |
| Busca de atualizações | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | Sim | L | L | Sim | Sim |
| Atualização WinGet | Sim | Sim | Sim | P | Sim | Sim | Sim | P | P | P | L | L | P | P |
| Instalação na Central de Apps, exceto .NET 3.5 | Sim | Sim | Sim | P | Sim | Sim | Sim | P | P | P | Sim | P | L | L |
| Instalação do .NET 3.5 | S | Sim | Sim | P | Sim | Sim | Sim | P | P | P | Sim | P | L | L |
| Recibo incerto (U) | U | Sim | Sim | U | Sim | Sim | Sim | U | U | U | Sim | U | U | U |

Limpeza, Análise de Espaço, Meu Computador, Sensores, Benchmark e o monitor de eventos não consultam **P**, **S** ou **M**. Eles continuam independentes de todas as operações acima, como antes.

## Bloqueios eliminados

- SFC VerifyOnly, DISM CheckHealth, DISM ScanHealth e CHKDSK /scan não ocupam mais **P** nem ativam `MaintenanceRunning`. Durante esses diagnósticos, ficam disponíveis a desinstalação comum, como no cenário do Unity, a seleção, o inventário, a busca e a revisão de resíduos, a janela de resíduos, a abertura de **Aplicativos instalados**, a atualização WinGet e a instalação pela Central de Apps.
- Na ordem inversa, durante uma desinstalação, atualização ou instalação comum, ficam disponíveis SFC VerifyOnly, DISM CheckHealth, DISM ScanHealth, CHKDSK /scan e Flush DNS.

## Bloqueios mantidos e justificativas

| Bloqueio | Recurso | Justificativa |
| --- | --- | --- |
| Reparos × desinstalação, atualização, instalação, remoção de apps do Windows e janela de resíduos | P | Reparos reescrevem componentes protegidos. Desinstaladores de terceiros podem executar ações arbitrárias, inclusive em componentes compartilhados. |
| Diagnóstico SFC/DISM × .NET 3.5 e apps oficiais do Windows | S | As duas operações abrem sessões de servicing (CBS/DISM). |
| Diagnóstico SFC/DISM × recibo incerto | U | O processo delegado pode continuar usando o DISM. |
| Ferramentas de Manutenção entre si | M | SFC e DISM compartilham o servicing. A Manutenção tem um único cartão de progresso, cancelamento e resumo. |
| Operações de aplicativos entre si | P | Uma trava persistente, Windows Installer serializado e identidades MSI, AppX, ARP e WinGet sem correspondência confiável. As proteções de aliases da Etapa 3 foram mantidas sem alterações. |
| Desinstalação × busca de resíduos e inventário do próprio Desinstalador | L | Estado local inalterado do módulo. |
| Janela de resíduos durante reparo, atualização ou instalação | P | Política anterior da janela que altera arquivos, mantida sem ampliação. Ela não se aplica a diagnósticos. |

## Mensagens

`Message.PackageAction.Maintenance` aparece somente durante reparos. O texto agora informa a operação, o motivo e o que fica indisponível. `Message.Servicing.Busy` informa a operação que detém o servicing. A Manutenção mostra essa mensagem no tooltip e no texto de ajuda acessível do botão do diagnóstico, e o Desinstalador a registra no log. `Functional.AppError.ServicingBusy` explica a recusa do .NET 3.5. Todas as mensagens existem em PT-BR e EN-US. A troca de dono do gate notifica a Manutenção e a Central de Apps. A liberação da reserva continua notificando todos os módulos.

## Testes de simultaneidade efetiva

Os testes estão em `Rc20OperationCompatibilityTests.cs`. O fixture `ConcurrentModules` ganhou ferramenta configurável, busca de resíduos retida e um auxiliar que persiste a identidade raiz dos reparos. As operações ficam retidas em barreiras `TaskCompletionSource` até a liberação explícita.

- **45 combinações nas duas ordens.** SFC VerifyOnly, DISM CheckHealth, DISM ScanHealth, CHKDSK /scan e Flush DNS foram combinados com desinstalação, atualização, inventário, busca de atualizações e busca de resíduos. Primeiro, o teste confirma que nada informa a Manutenção como bloqueio. Depois, inicia a segunda operação e verifica as duas ativas, sem conclusão nem cancelamento. Em seguida, libera a segunda, confirma que a primeira continua ativa e confere o histórico de ambas.
- **Prova da regressão.** Com a classificação anterior restaurada temporariamente, 36 das 45 combinações falharam. Foram todas as de SFC, DISM e CHKDSK. As 9 de Flush DNS passaram. `prova-regressao-politica-antiga.trx`
- **Reparos.** SFC Scannow e DISM RestoreHealth recusam desinstalação e atualização na interface e no serviço, sem criar reserva. A mensagem é específica. O inventário e a busca de atualizações continuam simultâneos. Ao final, os comandos voltam a ficar disponíveis.
- **Ordem inversa com reparo.** Durante uma desinstalação, os reparos ficam bloqueados com o motivo da desinstalação. Os cinco diagnósticos compatíveis continuam disponíveis.
- **Servicing.** Durante um diagnóstico, a reserva do .NET 3.5 e a remoção AppX são recusadas sem recibo. A reserva de um desinstalador EXE é concedida. Na ordem inversa, enquanto o .NET 3.5 detém **P + S**, os diagnósticos ficam bloqueados com o nome do dono. O CHKDSK executa ao mesmo tempo, e `CanExecuteChanged` é emitido.
- **Atomicidade.** Em 32 aquisições simultâneas do gate, somente uma vence. Uma concessão antiga não libera a sucessora. Uma reserva recusada não mantém o gate.
- **Resultado incerto e recuperação.** Uma atualização interrompida após o lançamento e um reparo sem identidade persistida mantêm o recibo. Os diagnósticos SFC/DISM e as mudanças de pacotes ficam bloqueados, enquanto CHKDSK, Flush DNS e os inventários continuam disponíveis.
- **Cancelamento e falha independentes.** Durante SFC VerifyOnly, uma desinstalação e uma busca de atualizações, cada cancelamento afeta somente o próprio token. A falha do SFC e a da desinstalação não interrompem as outras operações.
- **Encerramento.** O fechamento aguarda SFC VerifyOnly e a desinstalação simultânea.
- **Contrato da classificação.** As sete ferramentas declaram **S** e **P** explicitamente.

O cenário `--rc20-concurrency` do VisualHarness seguia o contrato anterior. Ele passou a usar SFC VerifyOnly no lugar de DISM ScanHealth. Durante a verificação, exige **Desinstalar selecionados** habilitado. Durante a desinstalação, exige SFC Scannow desabilitado com o motivo localizado e SFC VerifyOnly habilitado. Foram geradas 104 capturas em PT-BR e EN-US, Dark e Light, nos tamanhos 1280 × 820 e 840 × 420. Todas as execuções terminaram com código 0.

A asserção da Etapa 12G que exigia DISM CheckHealth indisponível durante uma atualização WinGet codificava o bloqueio generalizado. Ela passou a exigir CheckHealth disponível, DISM RestoreHealth, SFC Scannow e Reparo Completo indisponíveis.

## Preservação da segurança e da recuperação

Os itens abaixo não foram alterados: `WinGetInterruptionStore`, `BatchLease`, `FileShare.None`, recibos, aliases MSI e AppX, Windows Installer, controle de processos delegados, cancelamento, histórico, quarentena, atualizador P-256, F2, S4, rollback e caminhos de encerramento da Etapa 9B. O fechamento continua consultando `Maintenance.IsRunning` para qualquer ferramenta. Os reparos continuam gravando a intenção antes do lançamento e retendo o recibo quando o resultado é incerto.

## Limitações conhecidas

- **Resultado de diagnóstico.** Um diagnóstico executado durante uma instalação ou desinstalação de terceiros que acione o servicing por conta própria pode retornar resultado transitório ou erro do próprio SFC ou DISM. O CBS serializa essas sessões. Diagnósticos não gravam no sistema. O resumo apresenta o código observado.
- **Comportamento do CHKDSK.** O comportamento online do CHKDSK com instaladores ativos foi classificado pela documentação e pelo projeto do NTFS. Ele não foi exercitado em disco real.
- **Diagnóstico órfão.** Um diagnóstico iniciado antes de um encerramento abrupto não deixa recibo. Se o processo órfão continuar ativo, um reparo iniciado depois depende da recusa do próprio servicing.
- **Gate sem armazenamento persistente.** Sem o armazenamento persistente de recibos, uma configuração apenas de teste, `WindowsServicingGate.Around` não mantém o gate. O caso está documentado no código.
- **Cobertura da recusa do .NET 3.5.** Os testes confirmam a recusa no gate e na reserva. A apresentação de `Functional.AppError.ServicingBusy` na Central de Apps real fica para a homologação.
- **Validação real.** Os testes não executaram reparos, desinstalações, atualizações nem instalações reais. A homologação manual cabe ao proprietário.

## Arquivos

`WindowsServicingGate.cs` (novo), `PackageChangeReservation.cs`, `MaintenanceModels.cs`, `MaintenanceViewModel.cs`, `MaintenancePage.xaml`, `UninstallersViewModel.cs`, `UninstallersViewModel.OptionalApps.cs`, `EssentialsViewModel.AppCenter.cs`, `MainViewModel.cs`, `Strings.resx`, `Strings.en-US.resx`, `Rc20OperationCompatibilityTests.cs` (novo), `Rc20ModuleConcurrencyTests.cs`, `StartupPresentationTests.cs` e `tools/VisualHarness/Rc20ConcurrencyCapture.cs`.

Evidências: `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-correcao-concorrencia`.
