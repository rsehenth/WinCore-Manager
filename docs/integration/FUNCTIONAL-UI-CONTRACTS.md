# Contratos funcionais da RC4

A composição da aplicação expõe `MainViewModel.Essentials`, `Startup`, `Privacy`, `WindowsApps` e `Drivers`. Os três últimos são registrados na aplicação e podem ser nulos em composições de teste legadas. A integração Nebula adiciona os vínculos, a navegação e os diálogos nas superfícies existentes. Cada comando de alteração exige os callbacks de confirmação descritos abaixo. Um callback ausente ou recusado impede a alteração.

Use [FUNCTIONAL-UI-FIXTURES.json](FUNCTIONAL-UI-FIXTURES.json) para simular os estados de interface. O JSON é ilustrativo, com enums por nome e dados fictícios. Os testes no projeto `WinCoreManager.Tests` exercitam os serviços com provedores simulados.

## Central de Apps

`EssentialsViewModel` mantém `Results`, `SearchText`, `Category`, `OpenPageCommand` e `RefreshCommand` existentes.

| Contrato | Comportamento |
| --- | --- |
| `CanUseAppCenter`, `EssentialAppCard.CanInstall` e `Detection` | Marcam as entradas com um ID exato do catálogo WinGet. A detecção é `Installed`, `NotInstalled` ou `NotVerified`. Os registros restantes podem abrir o site oficial pelo comando existente. |
| `SelectedAppIds`, `IsAppSelected(id)`, `SetAppSelected(id, bool)` | A seleção persiste entre os filtros. A confirmação e a fila usam a ordem selecionada. |
| `ConfirmInstallation(packages)` | Liste nome e ID WinGet. Peça consentimento para instaladores interativos, possíveis prompts de UAC e aceitação das condições dos pacotes/fontes. Retorne `true` somente após confirmação. |
| `InstallSelectedAppsCommand`, `InstallSelectedAppsCancelCommand` | Um instalador por vez com a reserva comum de pacotes. Cancelar para a fila. Se a execução ativa ficar incerta ou exigir reinicialização, a reserva fica registrada para a revisão de interrupção já existente em Atualizações. |
| `InstallationProgress`, `LastInstallReport` | `Stage` pode trazer uma chave `UpdateOperation.*` ou um identificador de erro. `Percent` só acompanha download com dados do WinGet. Trate `Waiting` com `QueueBlocked` como fila suspensa. `HistoryIncomplete` indica falha de registro independente do resultado da instalação. |
| `RefreshAppCenterCommand`, `RefreshAppCenterCancelCommand` | Consultam histórico, kits e identidade instalada no catálogo em segundo plano. A detecção RC4 anterior continua disponível em `RefreshCommand`. |
| `LoadAppIconAsync(id, token)` | Carrega um ícone do fornecedor quando houver fonte cadastrada e válida. Retorna um `BitmapSource` congelado ou `null`. Solicite apenas para cartões visíveis e use o fallback Nebula. |
| `AppKits`, `SaveAppKitCommand(name)`, `DeleteAppKitCommand(name)`, `SelectAppKit(kit)` | Kits locais reutilizáveis, com nome de até 64 caracteres e no máximo 32 kits. Selecionar um kit preenche a seleção para revisão. |
| `AppInstallationHistory`, `AppCenterError` | Histórico também aparece no filtro de tipo `AppInstall`. Identificadores de erro da superfície incluem `RefreshFailed`, `InstallationFailed`, `KitSaveFailed` e `KitDeleteFailed`. |

Estados da operação por app em `AppInstallState`: `Waiting`, `Installing`, `AlreadyInstalled`, `Installed`, `Failed`, `Cancelled`, `Interrupted`, `RestartRequired`. Mostre o código retornado pelo instalador quando disponível. Um resultado final `Installed` requer exit code zero e nova consulta do pacote instalado.

## Inicializar

Use `StartupViewModel.Rows`, `ChangeCommand(StartupRow)`, `CancelCommand` e `OpenNativeCommand(StartupRow)`. O mesmo botão alterna o estado de uma tarefa que passou pela política. Na direção inversa, ele restaura o estado anterior quando há backup correspondente. Use `StartupRow.Entry.CanChange`, `StartupRow.Entry.Stored`, `StartupRow.CanManageInWindows`, `Details` e `Warning` para determinar ações e mensagens.

| Fonte | Contrato de operação |
| --- | --- |
| HKCU Run e atalhos da pasta pessoal | Fluxo RC4 com estado StartupApproved, backup persistente e verificação. A visão HKCU Run é compartilhada pelo WOW64. |
| HKLM Run em 32 e 64 bits | Fluxo RC4, com elevação e política de proteção. |
| `ScheduledTask` | A ação exige sessão sem elevação, tarefa de logon exclusiva ao SID atual, token interativo, menor privilégio e executável local assinado. A tarefa deve ter uma ação direta, sem argumentos. Tarefas da Microsoft, de boot, privilegiadas ou protegidas seguem para o Agendador. |
| `StoreTask` | A declaração vem do manifesto do pacote atual. O estado é `Unknown`. `OpenNativeCommand` abre a página nativa de apps de inicialização. |
| Pasta comum | Inventário protegido. As alterações elegíveis de pasta ocorrem nos atalhos pessoais. |

## Privacidade e Segurança

Use `PrivacyViewModel.Options`, `Protections`, `LastChange`, `IsChanging` e `RefreshCommand`. Passe o ID ao `RestrictCommand` ou ao `UndoCommand` conforme `CanApply` e `CanUndo`. O callback `ConfirmChange(PrivacyOption, bool undo)` deve explicar o efeito e se a ação vale para o usuário ou para o dispositivo. Os comandos têm cancelamento antes da gravação. A confirmação de gravação representa a releitura do valor da política. O estado efetivo depende da edição, das políticas corporativas e do componente do Windows. Configurações prévias impedem substituição. A reversão com backup remove a política criada pelo WinCore.

| ID | Efeito da política disponível |
| --- | --- |
| `advertising-id` | Restringir o ID de publicidade. |
| `optional-diagnostics` | Limitar o diagnóstico ao nível obrigatório. |
| `tailored-experiences` | Restringir o uso de dados de diagnóstico em experiências personalizadas para o usuário atual. |
| `activity-history` | Impedir novas publicações de atividades pela API Windows. |
| `windows-tips` | Impedir dicas do Windows em edições compatíveis. |
| `feedback-requests` | Impedir solicitações de feedback da Microsoft. |
| `writing-personalization` | Restringir dados opcionais de escrita e digitação enviados para aprimorar reconhecimento na Microsoft. |
| `clipboard-sync` | Restringir a sincronização da área de transferência entre dispositivos. |

`Protections` é somente leitura. Os IDs são `defender` (tempo real), `firewall-domain`, `firewall-private`, `firewall-public`, `smartscreen` (shell Explorer), `uac` e `memory-integrity` (HVCI em execução). Trate `Unknown` como leitura inconclusiva. Preserve `Evidence` para explicar a origem. O estado `Unconfirmed` de uma alteração indica que o backup foi preservado e a interface deve oferecer atualização do inventário.

## Aplicativos do Windows

Use `WindowsAppsViewModel.RefreshCommand`, `InventoryAvailable` e `Apps`. Uma falha de leitura é diferente de inventário vazio. Exiba `Name`, `Family`, `FullName`, `Publisher`, `Version`, `CanRemove` e `ProtectionReason`.

| Razão | Texto sugerido |
| --- | --- |
| `Framework`, `Resource`, `Bundle`, `NonMain` | Pacote de suporte, recurso, bundle ou pacote complementar. |
| `NonRemovable` | O Windows protege o pacote ou não confirmou que é removível. |
| `Dependency` | Outro pacote depende deste. |
| `Metadata`, `Identity` | Assinatura, estado ou identidade insuficiente para aprovar a remoção. |
| `OutsideCatalog` | Pacote fora do catálogo de remoção supervisionada. |
| `Ambiguous` | Mais de uma correspondência para o pacote. |

Use `RemoveSelectedCommand(IReadOnlyList<string> fullNames)` só para linhas elegíveis e associe `ConfirmRemoval(UninstallConfirmationRequest)` ao diálogo supervisionado. `LatestResult`, `LastReport`, `IsRemoving` e `RemoveSelectedCancelCommand` expõem o progresso e o cancelamento. `Error` identifica `InventoryUnavailable`, `SelectionUnavailable`, `SelectionChanged` e `RemovalFailed`. A confirmação menciona possível perda de dados locais do app. O executor revalida identidade e elegibilidade imediatamente antes da remoção no perfil atual.

## Drivers

| Contrato | Comportamento |
| --- | --- |
| `ReadInventoryCommand`, `Installed` | Fabricante, fornecedor, versão, INF, presença de assinatura e assinante reportados pelo Windows. |
| `SearchUpdatesCommand`, `SearchUpdatesCancelCommand`, `Search` | WUA consulta explicitamente o Windows Update. Mostre `Partial`, `RestartPending` e `Candidates`. A versão pode ser inferida do título quando o WUA a inclui. A data é reportada pela API. `SignatureVerified=null` indica assinatura ainda desconhecida na pesquisa. |
| `ReadHistoryCommand`, `History`, `HistoryComplete` | Combina histórico WUA e diário de tentativas supervisionadas. A conciliação requer identidade, revisão, cliente, origem e horário compatíveis. Preserve operação, resultado, HRESULT e reinicialização quando conhecida. |
| `PrepareCommand(IReadOnlyList<DriverIdentity>)`, `Plan` | Prepare os pares GUID e revisão selecionados, com correspondências por hardware, INF elegíveis para exportação e efeito de reinicialização. `ImpactVerified` indica que as informações mínimas foram confirmadas. |
| `ConfirmBackup(infNames)`, `BackupCommand`, `BackupCancelCommand`, `LastBackup` | Confirme os nomes publicados oem*.inf. O backup exige execução elevada e fica em `%ProgramFiles%\WinCoreManager.DriverBackups\<guid>`, com resultado por INF em `backup.json`. Trate divergências e cancelamento. |
| `InstallationEnabled` e `Plan.ExecutorEnabled` | Ambos são falsos no candidato. A UI exibe o plano. O executor exige confirmação e revalida a revisão oficial em Windows, com as mutações bloqueadas até homologação. A recuperação direta fica indisponível. O atalho do painel abre o Gerenciador de Dispositivos. |

`DriversViewModel.Error` expõe `InventoryFailed`, `SearchFailed`, `HistoryFailed`, `BackupFailed` e `InvalidSelection`. `IsWorking` indica uma operação ativa.

## Desinstalador

O scanner mantém registros HKCU e HKLM distintos mesmo quando metadados coincidem. `UninstallerItemRow.ReadIconAsync(token)` permite solicitar o ícone registrado em um caminho local verificável e retorna `null` nos demais casos. A integração pode manter a apresentação atual e acionar esse método quando houver espaço para ícones.

## Referências técnicas

- [WinGet install](https://learn.microsoft.com/windows/package-manager/winget/install), [WinGet list](https://learn.microsoft.com/windows/package-manager/winget/list) e [catálogo WinGet](https://github.com/microsoft/winget-pkgs).
- [Task Scheduler RegisteredTask.Enabled](https://learn.microsoft.com/windows/win32/taskschd/registeredtask-enabled), [StartupTask](https://learn.microsoft.com/uwp/api/windows.applicationmodel.startuptask), [Get-AppxPackageManifest](https://learn.microsoft.com/powershell/module/appx/get-appxpackagemanifest) e [WOW64](https://learn.microsoft.com/windows/win32/winprog64/shared-registry-keys).
- [Privacy Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy), [System Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-system), [Experience Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-experience) e [TextInput Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-textinput).
- [Get-AppxPackage](https://learn.microsoft.com/powershell/module/appx/get-appxpackage), [Windows Update Agent](https://learn.microsoft.com/windows/win32/api/_wua/), [Win32_PnPSignedDriver](https://learn.microsoft.com/previous-versions/windows/desktop/whqlprov/win32-pnpsigneddriver) e [PnPUtil](https://learn.microsoft.com/windows-hardware/drivers/devtest/pnputil-command-syntax).
