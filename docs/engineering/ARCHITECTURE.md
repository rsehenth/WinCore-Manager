# Arquitetura e contratos técnicos

Este documento consolida a visão durável da arquitetura e os caminhos que funcionam como contratos operacionais. As referências canônicas de cada assunto continuam nos documentos especializados listados ao final.

## Aplicativo e distribuição

- Aplicativo WPF em .NET 10 fixado por `global.json`, para Windows 10 e 11 x64, com interface PT-BR, EN-US e ES-ES.
- A edição portátil é autocontida e não exige instalação do .NET. O `SensorHost` é um bundle framework-dependent; o `SensorSetup` é um binário Native AOT; `WinCoreManager.Update` e o recuperador portátil são bundles self-contained no ZIP.
- WebView2 Runtime, driver PawnIO, NVML do Windows e WinGet são fornecidos pelo Windows ou obtidos sob demanda; não integram o pacote como binários redistribuídos.
- A distribuição dupla usa a mesma carga principal: instalador `setup.exe` (Inno Setup 7.1.1 x64 fixado, instalação offline, padrão `%ProgramFiles%\WinCore Manager`, elevação UAC, validação de destino, recusa de redirecionamentos, dispositivos e pastas de terceiros, bloqueio de downgrade) e ZIP portátil extraído para pasta gravável pelo usuário.
- O instalador registra o produto em Aplicativos Instalados e usa marcadores de implantação (`WinCoreManager.installed` e `WinCoreManager.installing`) para reparo, atualização, desinstalação e recuperação de remoção interrompida. Dados vinculados ao perfil da edição instalada ficam em `%LOCALAPPDATA%\WinCoreManager\Installed`; a edição portátil mantém `settings.json` e `Data\` ao lado do executável.
- A atualização instalada eleva diretamente o EXE autenticado e fixado por ECDSA P-256, digest e manifesto, com `/WINCOREUPDATE /NORESTART /LANG=...`, sem reabertura automática após a entrega ao Setup. A recusa de UAC mantém aplicativo e dados. A edição portátil verifica tamanho, SHA-256, assinatura ECDSA P-256, manifesto, versão e canal antes de aplicar a atualização, com backup, rollback e recuperador em `Recovery\`.
- Cópias portáteis vindas da 1.0.1 ou anterior devem migrar por extração em pasta nova e seguir `MIGRACAO-PORTATIL.md` incluído no ZIP, para preservar `Data` e `settings.json` e substituir o recuperador antigo.
- Cada release oficial mantém o contrato de oito artefatos: instalador EXE, ZIP portátil, ZIP de código-fonte correspondente, manifesto de distribuição, `SHA256SUMS.txt` e três assinaturas ECDSA P-256. O SBOM não é um nono asset sem decisão do proprietário.

## Dados, segurança e recuperação

- Configurações, histórico SQLite, backups e quarentena ficam na pasta de dados da edição. O Histórico registra operações, recibos, estados e resultados de recuperação.
- Políticas de privacidade e serviços usam backup antes da escrita, releitura, restauração condicional e histórico, conforme [Privacidade e serviços](../security/PRIVACY-SERVICES.md).
- O Desinstalador Avançado usa quarentena e recibos recuperáveis; operações de máquina exigem instância elevada, atestado protegido e armazenamento de máquina. KTM, ACL de ProgramData, limites de registro, recuperação entre volumes e pendências nativas estão em [Resíduos, quarentena e recuperação](RESIDUE-RECOVERY.md).
- O atualizador P-256, a custódia da chave e o modelo de publicação estão em [Updater P-256](../UPDATER-P256.md), [Verify a Release](../../CODE_SIGNING.md), [Assinatura e SmartScreen](../SIGNING.md) e [Release Menu](../RELEASE-MENU.md).

## Subsistemas e contratos

- **Benchmark:** WCS-1 é a metodologia ativa; WCS-2 permanece experimental com 19 slots `Preliminary` e candidato em máquina única. O histórico é filtrado por metodologia e hardware. Ver [BENCHMARK.md](../BENCHMARK.md), [BENCHMARK-CALIBRACAO.md](../BENCHMARK-CALIBRACAO.md) e [índice de hardware](../BENCHMARK-ESTIMATIVA.md).
- **Rede e Internet:** Scanner, Benchmark DNS, Diagnóstico de Rede e Informações de Drivers compartilham exclusão mútua por `NetworkOperationGate`, sem operação automática, telemetria própria, captura de pacotes ou alteração de DNS/DHCP/adaptadores/rotas/firewall. Ver [Rede e Internet](NETWORK-DIAGNOSTICS.md).
- **Central de Apps e WinGet:** catálogo curado com fontes WinGet/Store/páginas oficiais, kits locais, fila e histórico; a publicação no catálogo WinGet mantém manifesto próprio e não altera o atualizador P-256 do aplicativo. Ver [WinGet e publicação](../security/WINGET-PUBLICATION.md).
- **Contratos de interface:** [Functional UI Contracts](../integration/FUNCTIONAL-UI-CONTRACTS.md), [Nebula Feature UI Spec](../integration/NEBULA-FEATURE-UI-SPEC.md) e [Nebula Design System](../design/NEBULA-DESIGN-SYSTEM.md).
- **Licenciamento e procedência:** licença GPL-3.0 do aplicativo combinado, avisos em `distribution/Licencas/`, [LICENSING.md](../LICENSING.md), [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md), [APPCENTER-ICONES-LOCAIS.md](../APPCENTER-ICONES-LOCAIS.md) e [NOTICE-IEEE-OUI.md](../../distribution/Licencas/NOTICE-IEEE-OUI.md).

## Caminhos que são contratos operacionais

Os caminhos abaixo são consumidos por scripts, empacotamento, aplicação, testes, notas históricas ou site e devem permanecer estáveis até existir uma migração validada em conjunto:

- `docs/releases/v<version>.md` — notas oficiais lidas pelo Release Menu, `Get-ReleaseNotes.ps1`, `Test-ReleaseNotes.ps1` e `Test-ReleaseMenu.ps1`.
- `docs/README.pt-BR.md`, `docs/LICENSING.md`, `docs/UPDATER-P256.md`, `docs/MIGRACAO-PORTATIL.md`, `tasks/RECUPERACAO-RECOVERY.md` e `docs/assets/` — incluídos no pacote portátil por `New-PortableRelease.ps1`; `docs/LICENSING.md` também é copiado pelo `.csproj` e usado por `New-PortableCandidate.ps1`.
- `docs/BENCHMARK.md`, `docs/BENCHMARK-CALIBRACAO.md` e `docs/BENCHMARK-ESTIMATIVA.md` — referenciados pelo aplicativo, testes, scripts, avisos e comentários de código.
- `docs/design/`, `docs/integration/` e `docs/RELEASE-MENU.md` — referenciados por XAML, harness, testes de contrato e scripts de release.
- `docs/SIGNING.md`, `docs/LICENSING.md`, `docs/UPDATER-P256.md`, `docs/README.pt-BR.md` e `docs/assets/screenshots/en/` — consumidos pelo site oficial e por notas de release históricas.