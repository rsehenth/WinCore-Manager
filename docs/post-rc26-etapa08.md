# RC.27 — Etapa 08 — Fallbacks de instaladores e metadados incompletos

Implementação local em `feature/post-rc26-improvements`, worktree `D:\Testes\Worktrees\WinCoreManager\post-rc26`. A versão declarada do candidato permanece **1.0.0-rc.26**, sem alterar a RC.26 publicada. A homologação manual consolidada ocorrerá apenas ao final do desenvolvimento da RC.27; nenhuma homologação não realizada foi registrada. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

## 1. Soluções implementadas

- **Enriquecimento progressivo por tecnologia (`InstallerMetadataEnricher.cs`, `RegistryProgramInventory.cs`, `UninstallerModels.cs`).** Taxonomia multi-sinal `InstallerTechnology` (`Msi`, `Nsis`, `InnoSetup`, `Squirrel`, `Electron`, `InstallShield`, `Wix`, `Msix`, `PerUser`, `PerMachine`) preservando intacto o contrato público de `ProgramKind`. Captura adicional de `ModifyPath`, `BundleCachePath`, `Inno Setup: App Path`, `Inno Setup: Icon Group`, `NoRepair` e `NoModify`. Isolamento estrito de caches compartilhados de bootstrappers (`Package Cache`, `InstallShield Installation Information`, `SquirrelTemp`, `\Windows\Installer` e diretório imediato `Temp`), que nunca são promovidos a diretório de instalação. Conceitos de enriquecimento progressivo atribuídos ao BCUninstaller sob Apache-2.0 em `distribution/Licencas/NOTICE-BCUninstaller.md`.
- **Metadados incompletos e descoberta de aliases (`PostUninstallIdentityCapture.cs`, `ResidueInvestigationSources.cs`, `ResidueOwnershipPolicy.cs`, `ResidueRegistryIdentity.cs`).**
  - Captura pré-desinstalação ampliada para `AppData\Local\Programs`, `AppData\LocalLow`, pastas `<Raiz>\<Fabricante>\<Produto>`, `Inno Setup: App Path`, subdiretórios `app-<versão>` (Squirrel), valores de caminho em chaves `SOFTWARE\<Produto>` / `SOFTWARE\<Fabricante>\<Produto>`, sondagem de fallback em `App Paths` e atalhos correspondentes mesmo quando `InstallLocation`, `Publisher`, `DisplayIcon` e `UninstallString` estão ausentes.
  - Leitura somente leitura e limitada de `package.json` embutido em `resources\app.asar` (e em `app-<versão>\resources\app.asar`), com validação de identidade NTFS antes e depois da leitura e limites de 64 KiB para cabeçalho/manifesto, sem extração em disco e sem jamais atribuir propriedade pelo nome `app.asar`, `Cache`, `GPUCache` ou `Update.exe` isoladamente.
  - Instalações personalizadas por usuário fora das raízes padrão aceitas quando explicitamente registradas em ARP e protegidas contra raízes/compartilhados.
  - Verificação efetiva de ausência para MSIX (`ProgramKind.StoreApp`) na investigação pós-remoção, mantendo o repositório de Registro MSIX restrito.
  - Limpeza de limitação espúria `Uninstaller.Residue.Metadata` quando fallbacks corroborados recuperam o escopo, preservando transparência por fonte (`Uninstaller.Investigation.Partial`) e descartando limitações transitórias obsoletas na reanálise (`PostUninstallReview.Intersect`).
- **Entradas ARP órfãs (`OrphanArpVerifier.cs`, `ResidueRegistryInvestigationReader.cs`, `ResidueRegistryInvestigator.cs`, `ResidueRegistryInvestigationSources.cs`, `ResidueOwnershipPolicy.cs`, `ResidueRegistryMutation.Selective.cs`, `SelectiveResidueExecution.cs`).**
  - Verificação estritamente independente (nunca circular): exige ausência confirmada em volume NTFS fixo montado do(s) executável(is) de desinstalação (ou produto MSI ausente nos três contextos + `LocalPackage` ausente + registro MSI ausente), ausência ou esvaziamento de `InstallLocation`/`Inno Setup: App Path`/pasta dedicada do desinstalador, ausência de `DisplayIcon` local, ausência de mecanismos de reparo (`ModifyPath`, `BundleCachePath`, cache InstallShield), ausência de arquivos executáveis nas raízes padrão, ausência de referências ativas em `Services`/`Tasks`/`Startup`/`App Paths`/processos em execução e ausência de outra instalação ativa no inventário.
  - Preserva integralmente entradas com `SystemComponent`, `NoRemove`, `ParentKeyName`, `ReleaseType` de atualização, chaves com subchaves, chaves sem caminhos concretos verificáveis, volumes indisponíveis e, em HKLM (visões 64 e 32 bits / `WOW6432Node`), qualquer chave cuja cadeia não seja controlada por Administradores/SYSTEM.
  - Classificada em **Classe B (`Review`)** com motivo dedicado `ResiduePolicyReason.OrphanArp` (PT-BR e EN-US): nunca entra em seleção em massa, exige consentimento individual explícito, revalidação imediatamente anterior à mutação, backup nativo de todos os tipos (`REG_NONE`, `REG_SZ`, `REG_EXPAND_SZ`, `REG_BINARY`, `REG_DWORD`, `REG_MULTI_SZ`, `REG_QWORD` + descritor de segurança) com verificação SHA-256 e remoção/restauração transacional via KTM (recusando estacionar `WinCoreQuarantine-<ID>` dentro de `...\Uninstall` quando KTM retornar 6801, para não criar entrada fantasma em Aplicativos Instalados do Windows).
- **Evolução da investigação histórica (`PostUninstallResidues.Historical.cs`, `UninstallersViewModel.Leftovers.cs`, `MainViewModel.cs`).**
  - Modalidade administrativa (elevada, sem jamais confiar em snapshot gravável pelo usuário comum como autoridade) ampliada para três combinações independentes sob controle administrativo:
    1. **Âncora 1 (07B preservada):** executável assinado + `HKLM\...\App Paths` protegido (agora também em volumes fixos personalizados com cadeia controlada por administradores).
    2. **Âncora 2 (sem `App Paths`):** executável ou DLL assinados (Authenticode compatível com `CompanyName` e PE `ProductName` compatível com a pasta) + referência protegida em `HKLM\SOFTWARE\<Produto>`, `HKLM\SOFTWARE\<Fabricante>\<Produto>` ou `HKLM\SOFTWARE\Classes\Applications\<exe>\shell\open\command`.
    3. **Âncora 3 (ARP de máquina órfã):** chave ARP protegida em HKLM (64 ou 32 bits) independentemente comprovada como órfã pelo `OrphanArpVerifier`, permitindo remover/recuperar a entrada ARP e referências protegidas estritas mesmo quando nenhum executável restou.
  - Modalidade histórica por usuário (`ReviewHistoricalUserAsync`, sessão padrão, `Machine = false`): reconstrói snapshot vivo a partir de pastas de perfil corroboradas por PE ou manifesto Electron (`package.json` / `app.asar`), sem jamais tocar HKLM, Program Files ou ProgramData.

## 2. Compatibilidade por tecnologia de instalação

| Tecnologia | Sinais e fallbacks na Etapa 08 | Proteções preservadas |
| --- | --- | --- |
| **MSI** | `WindowsInstaller`, `msiexec` em `UninstallString`/`QuietUninstallString`/`ModifyPath`, `ProductCode`, `WindowsMsiInventory`, verificação de ausência nos 3 contextos para ARP órfã. | Repositório MSI e `LocalPackage` ativo preservados; produto MSI instalado ou indeterminado bloqueia remoção de ARP. |
| **NSIS** | Valor `NSIS:*`, `Uninstall <Produto>.exe`, `uninstall.exe`/`uninst.exe` com flags `/S`, `/currentuser`, `/allusers`, `_?=`; escopo por usuário e máquina; alias de pasta corroborado. | Nome de pasta ou instalador isolado sem PE/manifesto não autoriza remoção; vizinhos preservados. |
| **Inno Setup** | Valores `Inno Setup:*`, sufixo `_is1` + `unins###.exe`, fallback de `Inno Setup: App Path` e `Inno Setup: Icon Group`; suporte a volumes personalizados. | `unins000.exe` sem marcadores Inno mantém `ProgramKind.Executable`; corroborado antes de atribuir diretório. |
| **Squirrel** | `Update.exe --uninstall`, varredura segura de `app-<versão>\*.exe` (PE) e `app-<versão>\resources\app.asar`/`package.json`. | `Update.exe` isolado ou `SquirrelTemp` nunca comprovam propriedade; sem PE/manifesto permanece bloqueado. |
| **Electron** | Leitura limitada e identidade-verificada de `resources\app\package.json`, `resources\app.asar` e variantes `app-<versão>\`; suporte a `Preferences`/`Local State` em escopo AppData comprovado. | `app.asar` corrompido, acima do limite ou com `productName` divergente é ignorado; arquivos pessoais e vizinhos preservados. |
| **InstallShield** | Reconhecimento em `UninstallString` e `QuietUninstallString`; isolamento de `InstallShield Installation Information\{GUID}`. | Cache InstallShield nunca vira `InstallLocation`; `setup.exe` presente preserva entrada ARP (mecanismo de reparo/remoção). |
| **WiX (Burn)** | `BundleProviderKey`, `BundleCachePath` e `\Package Cache\{GUID}`. | `Package Cache` isolado e nunca escaneado como raiz do produto; `BundleCachePath` existente preserva ARP. |
| **MSIX** | `OptionalPackageFamily`/`OptionalPackageFullName`, verificação de ausência pós-remoção via inventário/`entryExists`. | Repositório AppModel no Registro continua `Restricted`; pacotes ativos preservados. |
| **Usuário, máquina e volumes personalizados** | `LocalAppData\Programs`, `LocalLow`, `<Raiz>\<Fabricante>\<Produto>`, volumes fixos NTFS personalizados com captura e execução seletiva/histórica. | Separação estrita usuário × máquina, atestado protegido e cadeia administrativa em HKLM/Program Files/volumes de máquina. |

## 3. Comparações antes e depois

| Cenário de referência | Antes (até Etapa 07C) | Depois (Etapa 08) |
| --- | --- | --- |
| **Streamlabs-equivalente (Electron + NSIS com `app.asar` empacotado, sem `InstallLocation`/`Publisher`/`DisplayIcon`)** | Legado: 0 itens, `Uninstaller.Residue.Metadata`. Investigação 07C só lia `resources\app\package.json` desempacotado; apps com `asar: true` perdiam alias `slobs-client`. | Recupera diretório pelo comando NSIS, lê `package.json` dentro de `resources\app.asar`, descobre `%AppData%\slobs-client` (`Preferences`, `Local State` em Classe C) e instalador NSIS (Classe B), substitui `Metadata` por cobertura parcial transparente por fonte e preserva canários (`family.pdf`, `slobs-client-extra`). |
| **Squirrel + Electron (`Update.exe --uninstall`, `app-2.4.0\`, `app.asar`, sem `InstallLocation`)** | Captura e política só olhavam filhos diretos da raiz; executável em `app-2.4.0\` e manifesto interno ficavam sem prova de escopo. | `app-2.4.0\<exe>` entra em Classe A (`Exclusive`) e `AppData\<alias>\settings.json` em Classe C (`AppData`); `Update.exe` isolado sem PE/manifesto continua bloqueado (0 itens elegíveis). |
| **Inno Setup sem `InstallLocation` em volume personalizado (`Inno Setup: App Path`)** | `CaptureInstallation` retornava `Metadata`; `unins000.exe` não passava em `IsProductUninstaller`. | Recupera pasta via `Inno Setup: App Path`, classifica binário PE em Classe A, `unins000.exe` em Classe B e `settings.json` em Classe C. |
| **ARP esparsa (somente `DisplayName` e `RegistryPath`, sem 6 campos tradicionais)** | Captura deixava `applications` vazia e pulava `App Paths`, `SOFTWARE\InstallPath` e atalhos. | Fallbacks de `SOFTWARE\<Produto>` e `App Paths` recuperam executável PE e pasta dedicada, classificando o executável em Classe A. |
| **vMix-equivalente histórico sem `App Paths` (executável assinado + `HKLM\SOFTWARE\<Fabricante>\<Produto>` 32 bits)** | Rota histórica 07B retornava `null` (`HistoricalEvidenceMissing`) pela ausência de `App Paths`. | Âncora histórica tipo 2 (`SignedImageWithMachineRegistry`) valida o executável assinado + chave HKLM protegida e habilita revisão/quarentena seletiva sem exceção específica para vMix. |
| **Entradas ARP órfãs (HKCU e HKLM 64/32 bits)** | Sempre bloqueadas como `Restricted`/`Structural`. | Verificadas independentemente pelo `OrphanArpVerifier` e elegíveis como Classe B (`OrphanArp`), com remoção transacional e restauração fiel de tipos nativos (`REG_SZ`, `REG_EXPAND_SZ`, `REG_DWORD`), mantendo bloqueados todos os 11 cenários negativos (instalado, parcial, reparo, MSI ativo, WiX cache, `SystemComponent`, `NoRemove`, volume offline, circular sem caminhos, chave HKLM não protegida, outra versão ativa). |
| **Aplicativo de usuário já desinstalado (sem snapshot de máquina)** | Sem rota histórica de limpeza seletiva para perfil. | `ReviewHistoricalUserAsync` reconstrói alvo vivo a partir de pasta corroborada no perfil (PE ou `app.asar`) e bloqueia estritamente qualquer caminho de máquina. |
| **MSIX removido do inventário** | `VerifyExistingAsync` devolvia `AbsenceVerified = false`, bloqueando política. | Verifica ausência efetiva contra o inventário e `entryExists`, preservando restrições do repositório MSIX. |

## 4. Validação automatizada e evidências

Evidências preservadas em `D:\Testes\WinCoreManager-Evidence\post-rc26\08-fallbacks-instaladores`.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Testes direcionados da Etapa 08 (`Rc27Stage08FallbacksTests`) | **25 / 25 aprovados** (0 falhas, 0 ignorados), incluindo remoção e restauração transacional real de ARP órfã em HKCU com `REG_SZ`, `REG_EXPAND_SZ` e `REG_DWORD` | `stage08-qualified.trx` |
| Regressão Etapas 02–08, inventário, resíduos, Registro, segurança, quarentena e volumes C:/E: | **939 aprovados, 2 falhas conhecidas de KTM 6801 em hive de aplicação, 1 ignorado de symlink sem privilégio** (total 942). Rodada anterior registrou 1 falha transitória em `BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes`, aprovada em controle isolado (`busy-control.trx`) e na regressão final. | `regression-qualified-final.trx`, `regression-qualified.trx`, `busy-control.trx` |
| Testes WPF (`ResidueProtectedPanelTests`, `PostRc22Etapa6bTests`, `UninstallerSelectionTests`) | **35 / 35 aprovados** (0 falhas, 0 ignorados) | `wpf-qualified.trx` |
| Localização (`LocalizationTests`) | **33 / 33 aprovados** (0 falhas, 0 ignorados) | `localization-qualified.trx` |
| `NebulaFeaturesHarness.Tests` | **54 / 54 aprovados** (0 falhas, 0 ignorados) | `nebula-qualified.trx` |
| Quatro builds Release independentes (`-warnaserror --no-incremental`) | Solução, `VisualHarness`, `PortableReleaseVerifier` e `NebulaFeaturesHarness.Tests` — **4/4 saída 0, 0 erros, 0 avisos** | `qualified-build-*.log`, `qualified-build-exits.txt` |
| Graphify incremental (`uv tool run --from graphifyy graphify update .`) | **20.283 nós, 65.622 arestas, 580 comunidades**; consulta localizou `OrphanArpVerifier`, `InstallerMetadataEnricher` e `TryReconstructHistoricalOrphanArpTargetAsync`. Aviso preexistente em `MemoryBenchmark.cs` mantido. | `graphify-update.log`, `graphify-query.log` |

## 5. Portátil de laboratório e smoke

- **Commit dos binários:** `773160e52097f01e2bc5f091030f08c4632d8a3d`.
- **ZIP:** `D:\Testes\WinCoreManager-Evidence\post-rc26\08-fallbacks-instaladores\package-qualified\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`.
- **Portátil extraído:** `D:\Testes\WinCoreManager-Evidence\post-rc26\08-fallbacks-instaladores\portable-win-x64-final\WinCoreManager\WinCoreManager.exe`.
- **Procedência e manifesto:** `Test-ReleaseChecksums.ps1` aprovado em modo `UnsignedCandidate` para `1.0.0-rc.26` no commit `773160e52097f01e2bc5f091030f08c4632d8a3d`; `--verify-wincore-package 1.0.0-rc.26` retornou código 0; **311 / 311** entradas de `WinCoreManager.package.sha256` verificadas (`provenance.log`, `layout-qualified.log`).
- **SHA-256 EXE:** `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`
- **SHA-256 DLL:** `7AE46635313581DA6C59C1C292C7C420B1F795A9192755573B8A697197AF4BAE`
- **SHA-256 ZIP:** `0C0E445ABE79933B0D777B3BBCB105B107AE1270C1500B914EB266B47BC18802`
- **Smoke PT-BR e EN-US (`smoke-qualified.log`):** janela `1280×820`, navegação localizada (`Desinstalador` / `Uninstaller`, 230 controles), encerramento limpo por `WM_CLOSE` com código 0, dados portáteis isolados, SQLite `PRAGMA quick_check = ok` e **0 processos residuais**.

## 6. Pendências preservadas e limitações

Mantêm-se expressamente registradas e **não declaradas resolvidas**:

- Qualificação nativa da Etapa 07 em VM descartável (UAC real, escrita e commit real em HKLM, Program Files e armazenamento protegido real, ACL de máquina real, indisponibilidade física de volume e falta real de espaço).
- Dois testes de valores avulsos dependentes de KTM na hive de aplicação (`6801`).
- Teste de symlink não executado por falta de privilégio nativo (`Win32 1314`).
- Administrator Protection (previsto na Etapa 10).
- Gerenciamento de capacidade e descarte explícito de backups de máquina (previsto na Etapa 09).
- **Limitações da Etapa 08:** remoção de chave ARP órfã requer KTM ativo (quando a hive retorna 6801, o mutador recusa estacionar `WinCoreQuarantine-<ID>` sob `...\Uninstall` para não exibir entrada fantasma no Windows); validação nativa de Authenticode + ACL administrativa em HKLM para as novas âncoras históricas de máquina (Tipo 2 e Tipo 3) depende da homologação em VM descartável; os testes unitários exercitam a lógica de encadeamento e bloqueios com fixtures descartáveis sem manipular resíduos reais de vMix ou Streamlabs.

## 7. Complementação ao procedimento consolidado de homologação manual (22 cenários preservados)

Preserva-se integralmente o procedimento consolidado de **22 cenários** já elaborado (`A1–A3`, `B1–B6`, `C1–C6`, `V1–V5`, `H1–H2`) em `D:\Testes\WinCoreManager-Evidence\post-rc26\07-homologacao\procedimento-etapa07.md`. Para a homologação manual consolidada ao final da RC.27, acrescentar os cenários complementares abaixo em VM descartável:

- **F1 — Electron/NSIS com `app.asar` empacotado e metadados ARP incompletos:** instalar app descartável sem `InstallLocation`, desinstalar e confirmar descoberta do alias de `AppData` via `app.asar` com preservação de vizinhos e arquivos pessoais.
- **F2 — Inno Setup (`Inno Setup: App Path`) e Squirrel (`app-<versão>`):** confirmar recuperação de instalação sem `InstallLocation`, distinção entre instalador e executável do produto e bloqueio de `Update.exe` isolado.
- **F3 — ARP órfã em HKCU e HKLM (64 e 32 bits):** criar entrada ARP descartável apontando para desinstalador e pasta ausentes, validar classificação Classe B com consentimento individual, remoção transacional, bloqueio de restauração em colisão e restauração fiel de valores `REG_DWORD`/`REG_EXPAND_SZ`; repetir controles negativos com arquivo presente, `ModifyPath` vivo, MSI ativo e `BundleCachePath` presente.
- **F4 — Histórico de máquina sem `App Paths` e histórico de perfil:** validar em VM elevada aplicativo descartável assinado sem `App Paths` (corroborado por chave `HKLM\SOFTWARE\<Fabricante>\<Produto>` protegida) e validar em sessão padrão aplicativo de perfil previamente desinstalado sem tocar caminhos de máquina.

## 8. Próxima etapa

**Etapa 09 — Desempenho, concorrência e observabilidade** (baseline reproduzível RC.26 × RC.27, gestão de capacidade e descarte explícito de backups de máquina). Modelo recomendado conforme o backlog: **GPT 6.2 Sol, High** (com **DeepSeek 4.1 Flash, Medium** opcional para coleta mecânica).
