# Especificação de integração — telas Nebula novas

As cinco telas estão em `tools/NebulaFeaturesHarness` com dados sintéticos. Nada em `src/` foi alterado: o menu, os ViewModels e os serviços do aplicativo continuam iguais.

## Executar

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project tools/NebulaFeaturesHarness -c Release -- --page apps --theme Dark --lang pt-BR
```

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" test tests/NebulaFeaturesHarness.Tests -c Release
```

`--page`: `apps`, `startup`, `privacy`, `windows`, `drivers`. Capturas: `--out <pasta>`. Os dois projetos ficam fora da solução.

## Passos para levar uma tela ao aplicativo

1. Copiar a view para `src/WinCoreManager/Views`, `Components/*` e `Themes/FeatureStyles.xaml` (uma vez só).
2. Nos XAML: `xmlns:loc` passa a `clr-namespace:WinCoreManager.Localization`; ajustar `x:Class`, `xmlns:c`, `xmlns:h` (sem `;assembly=`) e o `Source` do dicionário (`/NebulaFeaturesHarness;component/…`). `{loc:Loc}` e `{loc:Localized}` têm os mesmos nomes de propósito.
3. Copiar as chaves usadas de `tools/NebulaFeaturesHarness/Strings*.resx` (ver "Textos").
4. Ligar ao ViewModel real, em geral por um adaptador de apresentação (ver "Bindings").
5. Só então adicionar a página ao menu.

O harness resolve o texto na carga da tela. No aplicativo `{loc:Loc}` troca de idioma ao vivo, mas textos montados em ViewModel (`SelectedText`, `InstallText`, `CountText` e semelhantes) precisam ser recalculados quando `LocalizationService.Culture` muda, como `EssentialsViewModel` já faz.

## Textos

| Item | Ação |
| --- | --- |
| Prefixos `AppHub.`, `Privacy.`, `Drivers.`, `Common.` | Novos. Se um serviço devolver texto formatado com argumentos, incluir o prefixo no `BuildCatalog` de `LocExtension.cs`. |
| `Startup.`, `Optional.` | Já reconhecidos. |
| `Text.Format` / `Text.Get` | Trocar por `LocalizationService.Current.Format` / `[chave]`. |
| `Optional.Description`, `Suggested`, `Others`, `SelectEligible`, `Clear`, `RemoveCount`, `Empty` | Já existem no aplicativo com outro texto. Manter o do aplicativo, salvo decisão de produto. |
| `Text.Of(pt, en)` em `SampleData.cs` | Só dado de exemplo. No aplicativo, nome, descrição e consequência vêm de recursos indexados pelo identificador do item. |

## Componentes reutilizáveis

| Componente | Entrada | Uso |
| --- | --- | --- |
| `Components/AppIcon` | `Source` (ImageSource), `FilePath`, `Title` | Ícone do serviço; senão ícone do arquivo local; senão iniciais. UNC, caminho relativo e unidade não fixa não são consultados. |
| `Components/SearchField` | `Query` (TwoWay), `Placeholder` | Busca com ícone e texto de apoio. |
| `StatusBadge` (DataTemplate) | `{ Text, Tone }` | `Neutral`, `Success`, `Warning`, `Danger`, `Info`, `Locked`. Glifo + texto + tom. |
| `SelectableCard` (Style de CheckBox) | `IsChecked`, `IsEnabled` | Cartão marcável por mouse e teclado. |
| `EmptyPanel` (Style de HeaderedContentControl) | `Tag` = geometria, `Header`, conteúdo | Estado vazio. |
| `IconButton`, `Cell` | — | Botão de ícone (sempre com nome acessível) e célula com reticências. |

## Regras que a integração precisa manter

- Sem leitura, mostrar `—`; nunca `0`, percentual ou tamanho estimado. Barra indeterminada quando `Percent` é nulo.
- Instalar, remover, alterar privacidade e restaurar driver passam por confirmação. Reusar `UninstallConfirmDialog`, `MaintenanceConfirmDialog` ou `LocalizedDialog`. O botão da `UninstallConfirmDialog` diz "Desinstalar": para instalar ou fazer backup é preciso outra das três.
- Interruptor de inicialização só onde há comando (`Entry.CanChange`). `OnSwitchClick` devolve o desenho ao valor lido; não remover.
- Defender, SmartScreen, integridade de memória, firewall e criptografia: só leitura e atalho oficial. Não criar alternância.
- Abrir somente URIs de uma lista fixa (`windowsdefender:`, `ms-settings:`, páginas oficiais do catálogo).
- Nada reinicia o computador sozinho.

## Bindings esperados

Os tipos completos estão em `tools/NebulaFeaturesHarness/Contracts.cs`. `(T)` = TwoWay.

### Central de Apps — `AppHubView`

| Nível | Propriedades | Comandos |
| --- | --- | --- |
| Página | `SelectedTab`(T: 0 catálogo, 1 kits, 2 fila, 3 histórico), `SearchText`(T), `FilterOptions`, `SelectedFilter`(T), `Categories{Name,Count}`, `SelectedCategory`(T), `Groups{Name,Apps}`, `Selected`, `HasSelection`, `SelectedText`, `InstallText`, `InstalledText`, `KitName`(T), `IsLoading`, `IsEmpty`, `Error` | `Refresh`, `Install`, `ClearSelection`, `Remove(app)`, `OpenPage(app)`, `SaveKit` |
| App | `Name`, `Publisher`, `Description`, `Icon`, `IconPath`, `IsSelected`(T), `CanSelect`, `Installed`, `ManualOnly`, `State{Text,Tone}` | — |
| Kits | `Kits{Name,Description,Apps,CountText,HasMissing,IsCustom}` | `SelectKit(kit)`, `DeleteKit(kit)` |
| Fila | `Queue{Name,Icon,IconPath,Stage,Detail,IsActive,IsIndeterminate,PercentValue,PercentText,CanCancel,CanRetry}`, `HasQueue`, `IsQueueEmpty`, `QueueDone`, `QueueTotal`, `QueueText`, `RestartRequired` | `CancelItem(item)`, `Retry(item)`, `CancelAll` |
| Histórico | `History{WhenText,Name,Version,Result,Detail}`, `IsHistoryEmpty` | — |

### Inicializar — `StartupView`

Usa os nomes de `StartupViewModel` e `StartupRow` já existentes. Um teste liga a tela ao ViewModel real da RC4.

| Campo | Situação |
| --- | --- |
| `Rows`, `SelectedRow`, `SearchText`, `StatusOptions`, `SelectedStatus`, `SourceOptions`, `SelectedSource`, `TotalCount`, `EnabledCount`, `DisabledCount`, `CountText`, `Message`, `Warning`, `HasSelection`, `IsBusy`; `Refresh`, `Cancel`, `Change`, `OpenNative`, `OpenLocation` | Existem |
| Filtros | No harness, `DisplayMemberPath="Label"`. No aplicativo, voltar a `ItemTemplate="{StaticResource LocalizedLabelTemplate}"` |
| `row.Impact` (texto) | **Novo e opcional.** Ausente ou nulo mostra "Não medido" |
| Ícone | `AppIcon FilePath="{Binding FilePath}"`; nenhum campo novo |
| `x:Name` | `StartupGrid`, `StartupSearch`, `StatusFilter`, `OriginFilter`, `SummaryCards`, `EntryDetails` preservados |

Integração: substituir o conteúdo de `StartupPage.xaml`, somar `OnSwitchClick` e a regra de colunas ao code-behind.

### Privacidade e Segurança — `PrivacyView` (página nova)

| Nível | Propriedades | Comandos |
| --- | --- | --- |
| Página | `SelectedTab`(T: 0 visão geral … 4 histórico), `IsLoading`, `Error`, `Message`, `ToReviewText`, `ProtectionsText`, `ChangesText` | `Refresh` |
| Achados | `Findings{Title,Description,Severity,ActionLabel,TargetTab}` | `OpenFinding(f)` |
| Ajustes | `Tracking`, `Permissions` = `{Name,Settings[]}`; `IsTrackingEmpty`, `IsPermissionsEmpty`; item `{Name,Description,Consequence,State,RequiresAdmin,CanChange,ChangeLabel,CanUndo,UnavailableReason}` | `Change(item)`, `Undo(item)` |
| Segurança | `Security{Name,Description,State,Guidance,LinkLabel,Link}` | `OpenOfficial(item)` |
| Histórico | `History{WhenText,Setting,From,To,Result,CanUndo}`, `IsHistoryEmpty` | `UndoChange(change)` |

### Aplicativos do Windows — `WindowsAppsView`

Substitui o conteúdo de `OptionalWindowsAppsWindow.xaml`. Mantém os `x:Name` e os handlers do code-behind atual: `Search`, `Category`, `ShowAbsent`, `Controls`, `AppList`, `Suggested(Title)`, `Others(Title)`, `Empty`, `Status`, `Progress`, `CancelBatch`, `Remove`, `CloseButton`; `OnFilter`, `OnSelectSuggested`, `OnSelectEligible`, `OnClear`, `OnRefresh`, `OnRemove`, `OnCancelBatch`, `OnStoreLink`.

Uma diferença: `Search` é um `SearchField`, não um `TextBox`. Trocar `Search.Text` por `Search.Query`, e `TextChanged` por observar `QueryProperty` (o harness mostra como). `Search.Focus()` deve focar a caixa interna (`MoveFocus`).

| Campo da linha | Situação em `OptionalAppRow` |
| --- | --- |
| `Name`, `Eligible`, `IsSelected`, `Summary`, `Impact`, `Identity`, `Method`, `StoreLinkVisibility` | Existem |
| `Icon` / `IconPath` | Novo (logotipo do pacote AppX) |
| `Classification{Text,Tone}`, `Protection{Text,Tone}` | Novo, derivado de `App.State` e `Definition` (são internos; o binding precisa de propriedade pública) |
| `ProtectionReason`, `Dependencies` | Novo. Motivo visível sem expandir; vazio quando elegível |

### Atualizador de Drivers — `DriversView` (módulo novo)

| Nível | Propriedades | Comandos |
| --- | --- | --- |
| Página | `SelectedTab`(T), `IsSearching`, `Error`, `Message`, `RestartRequired`, `InstalledCount`, `UpdateCount`, `ProblemCount`, `LastSearchText` (textos; `—` sem leitura) | `Search`, `Cancel` |
| Atualizações | `Updates`, `HasUpdates`, `IsUpToDate`, `AllSelected`(T), `SelectionText`, `BackupBeforeInstall`(T), `InstallationEnabled`, `IsInstallationLocked` | `Install` |
| Atualização | `Device`, `Manufacturer`, `Class`, `InstalledVersion`, `AvailableVersion`, `Source`, `Signature`, `SizeText`, `RequiresRestart` (`bool?`), `RestartText`, `IsSelected`(T), `CanSelect`, `HasStage`, `Stage`, `IsActive`, `IsIndeterminate`, `PercentValue`, `Error` | — |
| Dispositivos | `SearchText`(T), `Devices{Device,Manufacturer,Class,Version,Date,Signature,State}` | — |
| Backup | `Backups{WhenText,Contents,Size,Path}`, `IsBackupsEmpty` | `Backup`, `Restore(b)`, `OpenFolder(b)` |
| Histórico | `History{WhenText,Device,Change,Result,Detail}`, `IsHistoryEmpty` | — |

## Retrato do backend em andamento (27/11/2026)

Leitura da cópia `sol-functional-rc4`, feita só para apontar diferenças. As telas **não** dependem desses arquivos, e eles podem ter mudado.

| Tela | No backend | Adaptação necessária |
| --- | --- | --- |
| Central de Apps | `EssentialsViewModel.AppCenter.cs`: `SelectedAppIds`, `InstallationProgress{AppId,State,Stage,ExitCode,Percent}`, `AppKits{Name,AppIds}`, `AppInstallationHistory`, `AppCenterError`; `InstallSelectedApps`, `SaveAppKit(name)`, `DeleteAppKit(name)`, `ConfirmInstallation` | `IsSelected` ↔ `SelectedAppIds`; `AppInstallState` → `Stage{Text,Tone}` (inclui `AlreadyInstalled`, `Interrupted`, `RestartRequired`); `RestartRequired` da página = algum item nesse estado. Não vi "repetir item" nem "cancelar um item": ocultar com `CanRetry`/`CanCancel` falsos |
| Privacidade | `PrivacyViewModel`: `Options{Option.Id,State,CanApply,CanUndo}`, `Protections{Id,State,Evidence}`, `LastChange`; `Restrict(id)`, `Undo(id)` | 7 opções (`advertising-id`, `optional-diagnostics`, `tailored-experiences`, `activity-history`, `windows-tips`, `feedback-requests`, `writing-personalization`): textos por `Id`. Sem permissões (aba mostra o vazio), sem lista de histórico (ler do `HistoryService` ou ocultar `UndoChange`) e sem achados (derivar de `Options` e `Protections`). `ConfiguredExternally` → `Locked` + motivo; `PendingRecovery` → `Warning` |
| Drivers | `DriversViewModel`: `Installed`, `Search{Candidates,Partial,RestartPending}`, `History`, `Plan`, `LastBackup`, `InstallationEnabled` (hoje `false`), `Error`; `SearchUpdates`, `ReadInventory`, `Prepare(ids)`, `Backup(inf)` | `InstallationEnabled` mapeia direto. Candidato não tem tamanho (`—`) nem versão instalada (casar por `HardwareId`). `DriverRebootBehavior`: `Never`→false, `Always`→true, demais→null. `SignatureVerified` null → "Não verificada". Sem restauração: ocultar `Restore`. `Partial` precisa de um aviso em `Message` |
| Aplicativos do Windows | `WindowsAppsViewModel`: `Apps`, `RemoveSelected(packageFullNames)`, `ConfirmRemoval` | Há um `WindowsAppRow` próprio no backend; conferir nomes antes de ligar |
| Inicializar | `StartupViewModel` alterado (tarefas da Store) | Nomes usados pela tela seguem iguais no retrato; rodar o teste do ViewModel real depois da fusão |
| Textos | `Strings*.resx` alterados | Mesclar as chaves à mão |

## Assets

Nenhum arquivo novo. As telas usam geometrias de `Themes/Icons.xaml` (`Box`, `Power`, `Shield`, `Cpu`, `Windows`, `Download`, `History`, `Check`, `External`) e glifos Segoe Fluent já usados no aplicativo. O logotipo do bode (`app.ico`) não muda. Logotipos de terceiros não foram baixados nem incluídos: o ícone vem do sistema ou do serviço, com iniciais como reserva.
