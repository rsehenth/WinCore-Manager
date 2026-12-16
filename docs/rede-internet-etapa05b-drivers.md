# Etapa 05B — Informações de Drivers

## Estado e escopo

Trabalho no worktree `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, HEAD inicial e final `57ec0e1e3d155f9ddebabe942c936322966a83a7`. Nenhum commit foi criado. A tag `v1.0.2` continua apontando para `eeb2c440b378e5947fbf837e784885cbe1bdfc2f`.

As alterações preexistentes de rede foram preservadas: `BenchmarkViewModel.cs` adiciona o gate ao benchmark de rede isolado; `BenchmarkTests.cs` testa exclusão e liberação; `App.xaml.cs` injeta esse gate. O benchmark completo existente não inclui rede. Os três arquivos DNS já apareciam modificados no Git no início, mas `git diff` não mostrava diferença de conteúdo normalizado. Eles não foram editados nesta execução.

## Implementação

A quarta aba de Meu Computador carrega o inventário sob demanda em tarefa assíncrona. `DriverSetupApi` continua enumerando dispositivos conhecidos e presentes. O novo inventário associa as duas consultas WMI pelo identificador de instância, sem expô-lo no relatório. Registros WMI conflitantes para uma mesma instância são descartados e sinalizam resultado parcial. A falta de registro de driver não comprova ausência; somente o código 28 em dispositivo presente a identifica. O código 22 identifica dispositivo desativado. Data antiga não classifica uma versão como desatualizada. A assinatura é apresentada como informação do Windows, sem alegar verificação criptográfica independente.

A aba oferece pesquisa, filtros, ordenação, resumo por dispositivo, detalhes, atualização local, cancelamento, cópia, CSV e TXT. A exportação usa a gravação atômica de `HardwareReport` e protege campos CSV contra fórmulas. Os atalhos abrem o Gerenciador de Dispositivos e o Windows Update por navegação voluntária. Consultas WMI síncronas não podem ser interrompidas enquanto a chamada nativa estiver bloqueada; o cancelamento é observado antes e durante a enumeração, com timeout de consulta configurado.

Foram removidos os arquivos `DriverUpdateService.cs`, `DriverInstallExecutor.cs`, `DriverSearchCallback.cs`, `WindowsDriverInstallation.cs`, `DriverPresentation.cs`, `DriversView.xaml`, `DriversView.xaml.cs` e o ícone exclusivo. Foram removidos também o ViewModel antigo, o item lateral, o disparo de instalação no handoff e as integrações exclusivas de encerramento e elevação. O valor administrativo 2 permanece reservado; nomes e valores das demais ações foram preservados. Handoffs antigos de drivers são recusados. Não há rotina de exclusão ou migração dos backups, arquivos INF, históricos ou journals antigos.

Foram criados `Services/Hardware/DriverInformationInventory.cs`, `Services/Hardware/DriverInformationReport.cs`, `ViewModels/DriverInformationViewModel.cs`, `tests/WinCoreManager.Tests/DriverInformationInventoryTests.cs` e `tests/WinCoreManager.Tests/DriverLocalizationCollection.cs`. Os arquivos compartilhados alterados constam em `git status` e no diff do worktree. `DriverSetupApi`, sensores, Windows Update, Central de Apps, `AppCategory.Drivers`, componentes de hardware e infraestrutura de recuperação permanecem presentes. O aviso StellarHub foi atualizado para os arquivos derivados restantes; a conferência consolidada de licenças pertence à 05C.

## Testes e evidências

- `dotnet build WinCoreManager.sln -c Release --no-restore --verbosity quiet`: 9 projetos, zero erros e zero avisos.
- Bateria dirigida de navegação, hardware, localização, handoffs, Sobre e testes mistos: 425 aprovados, zero falhas, zero ignorados. Esta execução precedeu os últimos ajustes de textos e testes.
- Bateria posterior de inventário, hardware, localização, handoffs e Sobre: 118 aprovados, zero falhas e zero ignorados.
- Bateria posterior específica de Informações de Drivers: 14 aprovados, zero falhas e zero ignorados. Inclui associação, ausência comprovada, dispositivo ausente, dispositivo desativado, assinaturas desconhecidas, cancelamento, falha parcial simulada, filtros, CSV, navegação e recursos PT-BR/EN-US/ES-ES nos temas claro e escuro.
- Consultas WMI locais somente leitura retornaram 203 entidades PnP e 205 registros de drivers assinados. Não foi executada pesquisa de atualizações de drivers.

Os resultados acima são baterias sobrepostas, não uma suíte integral. A primeira execução dirigida teve 414 aprovações e nove falhas; uma era um literal XAML e oito eram expectativas do cartão Sobre. Após as correções, os nove casos passaram. O arquivo exclusivo `DriverFunctionalClosureTests.cs` (23 métodos Fact/Theory) foi removido; nos testes mistos foram removidos apenas cenários de busca, instalação e backup do atualizador, mantendo os demais módulos. O teste de handoff de drivers foi substituído por teste de rejeição e preservação dos valores. A coleção de localização compartilhada foi mantida em arquivo próprio.

## Pendências para 05C

Conferência consolidada de licenças, screenshots reais com dados simulados, alto contraste, reconciliação da contagem do Scanner, investigação das falhas de capitalização de TEMP e suíte integral. Testes automatizados e sondas locais não constituem homologação prática; ela pertence ao proprietário. Não foram modificados drivers, configurações de rede ou políticas do Windows. Não houve push, tag, release ou início da Etapa 06.
