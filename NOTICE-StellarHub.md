# NOTICE — StellarHub (GPL-3.0)

Este projeto incorpora trechos portados ou adaptados de
[StellarHub](https://github.com/estebanarosemena/StellarHub),
© Esteban Arosemena (com Claude), licenciado sob **GNU General Public License v3.0**.

- **Commit de origem:** `b06b84b5a55f82d1e78fdf18640dd835d957fe30` (branch `main`, 29/11/2026)
- **Licença completa:** `distribution/Licencas/StellarHub.LICENSE.txt` (também `LICENSE-StellarHub.txt` na raiz do repositório)

## Arquivos derivados

| Arquivo WinCore | Origem StellarHub | Natureza |
| --- | --- | --- |
| `src/WinCoreManager/Services/Uninstaller/RegisteredProgramIcon.cs` | `stellarhub/engine/removal/icons.py` (`get_icon`, `_hicon_png`, `parse_icon_spec`) | Port do extrator de ícones: SHDefExtractIconW, cache persistente com invalidação por mtime/tamanho e entrada negativa |
| Classe `ProgramIconCache` em `src/WinCoreManager/Services/Uninstaller/RegisteredProgramIcon.cs` | `stellarhub/engine/removal/icons.py` (cache de disco) | Port do cache PNG em disco |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconFallback.cs` | `stellarhub/engine/removal/icons.py` (`_shell_png`, `type_icon`, `_index_png`) | Port do ícone genérico de aplicativo via lista de imagens do sistema |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconSource.cs` | `stellarhub/engine/removal/icons.py` (`_exes_in`, `_guess_dirs`) | Port da escolha do executável do próprio programa na pasta de instalação |
| `src/WinCoreManager/Services/Uninstaller/ProgramIconService.cs` | `stellarhub/engine/removal/icons.py` (`_candidates`) + `stellarhub/engine/updater.py` (`_norm`, `_match`) | Port da cadeia de candidatos e do casamento de programas por nome normalizado |
| `src/WinCoreManager/Services/Functional/AppCenterIcons.cs` (cadeia de exibição) | `stellarhub/engine/removal/icons.py` + `stellarhub/engine/updater.py` (`icon_for`) | Ordem de candidatos de exibição e fallback |
| `src/WinCoreManager/Services/Functional/DriverUpdateService.cs` (`Matches`, `OfferedHardwareIds`, `SameDevice`) | `stellarhub/engine/drivers.py` (`_id_prefix`, `_match`, `_devices_for`) | Port do casamento de IDs de hardware (multi-ID, fronteira de separador, bidirecional) |
| `src/WinCoreManager/Services/Functional/DriverUpdateService.cs` (`Inventory` — base de elegibilidade por dispositivos presentes) | `stellarhub/engine/drivers.py` (`present_devices`, `_devices_for`, `_classify`) | Port: ofertas são avaliadas contra dispositivos PRESENTES (incluindo dispositivos ainda sem driver), e não apenas contra dispositivos que já têm driver |
| `src/WinCoreManager/Services/Functional/DriverUpdateService.cs` (`DriverCandidate.Restriction`) + `src/WinCoreManager/ViewModels/DriverPresentation.cs` (`SelectionReason`) | `stellarhub/engine/drivers.py` (`_classify` — motivo explícito por oferta) e `stellarhub/ui/js/modules/drivers.js` (chips explicativos) | Adaptação: o motivo de uma oferta não selecionável é a restrição oficial da oferta (não aplicável / exige interação) antes do estado do dispositivo |
| `src/WinCoreManager/ViewModels/MainViewModel.cs` (abertura da página de drivers) | `stellarhub/ui/js/modules/drivers.js` (última busca exibida na abertura; nova consulta só quando não existe resultado válido) | Adaptação: resultados válidos da sessão são exibidos imediatamente; a consulta ao Windows Update só é iniciada automaticamente quando não há resultado válido |
| `src/WinCoreManager/Services/Functional/WindowsDriverInstallation.cs` (`ReadOfferRestriction`, aceitação de EULA) | `stellarhub/engine/drivers.py` (`install` — WUA aceita EULA e instala bundles) | Adaptação das regras de elegibilidade de ofertas do WU |
| `src/WinCoreManager/Services/Uninstaller/MachineUninstallPolicy.cs` (`MatchesRegistration`) | `stellarhub/engine/removal/programs.py` (`msi_installed`, `msi_info`) + modelo do BCU | Verificação do ProductCode e do contexto exato no Windows Installer, com releitura da entrada ARP quando presente |
| `src/WinCoreManager/Services/Uninstaller/WindowsMsiInventory.cs` (`ReadProductProperty`) | `stellarhub/engine/removal/programs.py` (`msi_info`) | Port da leitura de propriedades de produto MSI |
| `src/WinCoreManager/Services/WinGetService.cs` (`RunInUserContextAsync` — fallback de contexto elevado) | Comportamento do `stellarhub/engine/updater.py` (`_exe`/`_winget_ex` executam winget no contexto atual, elevado ou não) | Adaptação: quando o contexto padrão da mesma conta não é disponibilizado pelo Windows, o winget roda diretamente no contexto elevado da mesma conta de desktop |
| `src/WinCoreManager/Services/Functional/DriverSetupApi.cs` | `stellarhub/engine/drivers.py` (`present_devices`, `_devices_for`) | Enumera instâncias PnP conhecidas e presentes pela SetupAPI. Lê a lista completa de Hardware IDs e Compatible IDs. |
| `src/WinCoreManager/Services/Functional/AppCenter.cs` e `ViewModels/AppHubPresentation.cs` | `stellarhub/engine/hangar.py` (`install`, `install_command`), `stellarhub/ui/js/modules/hangar.js` (`toggleSel`, `toInstall`, `renderCatalog`) | Adapta fila serial, seleção e marcação de instalados ao catálogo existente. Usa as verificações WinGet do WinCore e o mesmo histórico para MSI oficial e recurso do Windows. |
| `tests/WinCoreManager.Tests/FunctionalPortTests.cs` | Comportamentos de `drivers.py`/`icons.py`/`programs.py` | Testes dos comportamentos portados |
| `src/WinCoreManager/Services/Uninstaller/OfficialAppx.cs` e `OptionalWindowsApps.cs` | `stellarhub/engine/debloat.py` (`_installed`, `_provisioned`, `apps_scan`, `remove_script`) | Adaptação do fluxo de catálogo sobre o inventário real, uma linha por aplicativo instalado, remoção pelo nome completo e provisionamento como opção separada. A validação de identidade, a política de proteção e a verificação pós-operação são do WinCore Manager. |

## Obrigações de distribuição

As partes derivadas acima são obra derivada de software GPL-3.0:

1. Qualquer **distribuição** de uma build que as contenha (ZIP portátil, instalador, release) deve ser
   licenciada sob GPL-3.0 e acompanhar o **código-fonte completo correspondente** do produto combinado e os scripts de build e empacotamento (GPL-3.0, seção 4/6).
2. **Uso local e pessoal** não distribuído não exige essas obrigações.
3. A licença MIT do código original do WinCore Manager continua aplicável às partes não derivadas;
   ela **não substitui** a GPL-3.0 das partes derivadas.
4. Sem garantia, conforme a GPL-3.0 (seções 15 e 16).

Agradecimentos a Esteban Arosemena e à comunidade do
[Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller) (Apache-2.0),
cujas implementações maduras serviram de referência de comportamento para o desinstalador.
