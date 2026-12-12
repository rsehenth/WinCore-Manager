# RC.27 — 07 — Execução e recuperação seletivas

## Continuação da Etapa 07

A Etapa 07 permanece **aberta** na worktree `post-rc26`, branch `feature/post-rc26-improvements`. O proprietário aceitou tecnicamente a 07A como base e reservou a homologação manual para a conclusão integral da etapa. O candidato desta continuação é **1.0.0-rc.26** e fica disponível como evidência técnica local.

### 07A — Execução e recuperação individual

A rota de arquivos individuais e HKCU segue com token padrão. Um teste nativo interrompeu o fluxo após a confirmação da mutação do Registro e antes de gravar o carimbo do contexto no diário. O valor ficou ausente, o irmão permaneceu intacto, o backup persistiu e o recibo ficou em `BackedUp` sem `RegistryGuardStamp`. Reabrir o diário preservou o estado inconclusivo e a recuperação automática foi recusada. Esse intervalo continua incapaz de distinguir com segurança uma interrupção após o commit de outras alterações concorrentes apenas pelo estado do destino. [Teste](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.cs)

### 07B — Execução e recuperação privilegiadas de máquina

**Implementada tecnicamente, sem qualificação nativa.** A revisão independente concluiu que a origem gravável do código elevado vale para todas as rotas que o produto já eleva com `AdministratorRestart`, e por isso não constitui bloqueio específico da 07B. A prova de propriedade, por sua vez, exigia uma fonte que o token padrão não altere. A instância elevada existente executa e recupera somente itens de máquina, com diário e evidência em `%ProgramFiles%\WinCoreManager.MachineQuarantine`, acessível só a SYSTEM e Administradores e com a cadeia de ancestrais validada. O snapshot pré-desinstalação capturado nessa instância recebe um registro protegido. Sem esse registro, um item de máquina fica bloqueado. A instância padrão continua restrita ao perfil. O HKLM é alterado pelo caminho físico na visão de 64 bits, e a redireção WOW64 só é aceita para `SOFTWARE`. A rota não usa serviço, auxiliar, instalador nem assinatura obrigatória. [Entrega da 07B](post-rc26-etapa07b.md) · [Evidência](../src/WinCoreManager/Services/Uninstaller/MachineResidueEvidence.cs) · [Executor](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs)

A complementação cobre chaves folha exclusivas de configuração sem KTM via renomeação sob o mesmo pai, com backup e possibilidade de recuperação. Valores avulsos exigem KTM. A nova investigação elevada pode reconstruir a prova a partir de um executável remanescente assinado e de uma referência de App Paths de máquina protegida. Continuam pendentes UAC, escrita em HKLM, Program Files, commit de HKLM e criação do armazenamento por token elevado em ambiente isolado. [Complementação 07B](post-rc26-etapa07b-complementacao.md)

### 07C — Diretórios e operações entre volumes

A seleção de uma árvore exclusiva usa a classificação de cada descendente da Etapa 05. O executor registra a árvore e os membros, transfere arquivos individualmente e pede ao NTFS a exclusão de cada diretório por handle somente quando estiver vazio. Um filho novo, bloqueado ou ocupado permanece no local. Pastas mistas preservam os itens protegidos e aceitam a seleção dos itens elegíveis. O recibo da árvore recupera os membros já retirados e preserva qualquer destino ocupado.

Em outros volumes fixos NTFS, arquivos de máquina usam quarentena protegida no volume de origem quando a cadeia permitir. A rota alternativa usa o diário protegido central, copia e sincroniza cada stream, verifica SHA-256 e identidade e publica o checkpoint antes de remover a origem. A recuperação recompõe o descritor original sob um nome temporário verificado e publica sem substituição. A sessão elevada continua condicionada a SID, atestado e procedência. As pendências de UAC, HKLM, Program Files e Administrator Protection continuam abertas. [Entrega da 07C e protocolo consolidado](post-rc26-etapa07c.md)

### Registro anterior da 07C — Diretórios vazios

A continuação cobre **diretórios vazios elegíveis** em NTFS, no escopo não privilegiado. A revisão vincula a identidade do diretório e do pai aos metadados observados. O executor prepara uma cópia vazia verificada, no mesmo volume, com atributos suportados, timestamps de criação e última modificação, proprietário, grupo e DACL. A cópia é criada sob o pai original para reproduzir a herança e vai para a quarentena sob um nome derivado do recibo. Uma divergência em metadados ou um stream de diretório bloqueia a operação.

Após o checkpoint e a revalidação, o Windows marca exclusivamente o diretório vazio para exclusão pelo handle. A fixture adicionou um arquivo depois da última checagem e o kernel recusou a exclusão com Win32 145, preservando o arquivo. A recuperação exige o mesmo pai, destino ausente e backup íntegro. O destino recebe a pasta por renomeação sem substituição. A cópia restaurada tem uma nova identidade NTFS. Uma interrupção anterior à publicação do recibo final deixa o backup registrado como inconclusivo. Uma interrupção durante a preparação da cópia pode deixar o diretório temporário identificável pelo ID do recibo. [Execução](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.EmptyDirectory.cs) · [Metadados](../src/WinCoreManager/Services/Uninstaller/EmptyResidueDirectory.cs)

A remoção de diretórios **não vazios** como unidade ainda está pendente. Uma renomeação englobaria qualquer filho criado depois da inspeção. O oplock de diretório sinaliza a alteração da enumeração, e a operação externa pode prosseguir sem confirmação do observador. O TxF também permite que alterações externas de diretório apareçam durante a enumeração. Pastas mistas continuam navegáveis, com seleção individual dos filhos elegíveis. [Oplocks no Windows](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ni-winioctl-fsctl_request_oplock) · [Enumeração e TxF](https://learn.microsoft.com/en-us/windows/win32/fileio/programming-considerations-for-transacted-fileio-)

### Procedência do apphost

O script publicou um diretório autocontido `win-x64` com o runtime 10.0.15 e DLL gerenciada separada. Os dois EXEs anteriores contêm o nome `WinCoreManager.dll` e têm o mesmo SHA-256. A configuração do runtime também é idêntica. As duas DLLs têm SHA-256 distintos e cada par EXE e DLL corresponde ao manifesto do próprio pacote. O verificador do repositório aprovou os ZIPs para os commits `5f99769a17523c4f0375d24252f291688b42823b` e `b4a8db90beda5d0b8e9f3011dbb0375e8fb2d259`. O EXE compartilhado é o apphost nativo que inicia a DLL do seu diretório. Evidência `apphost-provenance.log`. [Publicação .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/) · [Empacotamento](../tools/New-PortableRelease.ps1) · [Verificador](../tools/Test-ReleaseChecksums.ps1)

### Artefato e verificações desta continuação

- Commit dos binários `f798f5ccf758880885ef347fed6b5cde4c083757`.
- Candidato local [WinCoreManager.exe](<D:/Testes/WinCoreManager-Evidence/post-rc26/07-continuacao/portable-win-x64-final/WinCoreManager.exe>).
- SHA-256 EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`.
- SHA-256 DLL `502C717FC1DC38D77BFF48375F12B3E6B2BD59CB99C48D7D55A2A179FBC89D8A`.
- SHA-256 ZIP `1F7BE34ABD751D952BA2D93C670A25C13C3CA8E1A24B8EAE9B2C65A7BB9ACE5A`.
- As quatro builds Release independentes usaram SDK 10.0.404 e `-c Release -warnaserror --no-incremental`. Zero avisos e erros. Nebula passou 54/54. Os testes direcionados passaram 55/55, incluindo localização e 22 cenários de execução seletiva. A regressão passou 654/654, em 639 casos da matriz principal e 15 da classe WPF, sem falhas ou ignorados. Logs `qualified-final.trx` e `qualified-wpf-final.trx`.
- A primeira rodada focada identificou diferenças de herança na cópia inicial da DACL. O controle isolou a divergência na segurança. O controle com cópia sob o pai original passou sem relaxar a comparação do descritor. Logs `directory-initial.log`, `directory-diagnosis.log`, `directory-control.trx` e `directed-final.trx`.
- Smoke PT-BR e EN-US com 311 entradas de manifesto validadas, fechamento limpo, `SQLite quick_check = ok` e zero processos residuais. Logs `package.log`, `layout-qualified.log`, `smoke-qualified.log` e `sha256-qualified.txt`.
- Graphify atualizado com 20.010 nós, 64.078 arestas e 545 comunidades. O extrator registrou a limitação preexistente em `MemoryBenchmark.cs`. Logs `graphify.log` e `graphify-query.log`.
- Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\07-continuacao`. Os diretórios temporários já preservados na 07A permanecem intactos. A política automática também rejeitou a limpeza recursiva dos dois novos diretórios de teste identificados em `cleanup-check.log`. A origem do Registro permanece consultável e copiável. A abertura direta da chave e a homologação sob mudança real de DPI continuam pendentes.
- Sessão `01a26517-de51-7fd0-a70c-48ecdd34b845`. Codex baseado em GPT-6, complexidade 10/10. A variante do modelo e o nível de raciocínio efetivo não foram expostos. Sem subagentes.

### Arquivos modificados na continuação

- Investigação e política de arquivos em `ResidueFileInvestigator.cs`, `ResidueInvestigationEvidence.cs` e `ResidueOwnershipPolicy.cs`.
- Mutação e recuperação em `EmptyResidueDirectory.cs`, `ResidueFileGuard.cs`, `ResidueRecoveryIntegrity.cs`, `SelectiveResidueExecution.cs` e `SelectiveResidueExecution.EmptyDirectory.cs`.
- Recursos em `Strings.resx` e `Strings.en-US.resx`. Fixtures em `Rc27SelectiveExecutionTests.cs`.
- Documentação em `post-rc26-etapa07.md`, `post-rc26-roadmap.md` e `post-rc26-backlog.md`.

## Registro da entrega original da 07A

## Estado da entrega original

Entrega técnica parcial em `feature/post-rc26-improvements`. O executável permanece em **1.0.0-rc.26**. A implementação cobre arquivos individuais em escopo permitido e itens transacionáveis do HKCU. A Etapa 07 continua aberta para a rota privilegiada de máquina e a recuperação de diretórios selecionados como unidade. A homologação manual cabe ao proprietário. A versão permanece local.

- Base documental `fa03cc9160bd14a45ab079a63f347dd33727a11f`
- Commit dos binários verificado no pacote `b4a8db90beda5d0b8e9f3011dbb0375e8fb2d259`
- Sessão `01a26517-de51-7fd0-a70c-48ecdd34b845`
- Codex baseado em GPT-6. Variante comercial e nível de raciocínio efetivo indisponíveis na sessão. Referência do pedido GPT 6.2 Sol, Extra High, complexidade 10/10.

## Contratos de execução

- **Revisão e consentimento.** A confirmação lista os objetos exatos, incluindo nomes e valores padrão do Registro. O executor seletivo reexecuta a investigação por item, compara a revisão consentida, exige ausência verificada e rejeita duplicidade ou seleção sobreposta. Seleção em massa, navegação de pastas mistas, explicações de proteção, abertura de localização e cobertura parcial continuam na revisão. Configuração, backup e licença preservam o consentimento específico. Após interrupção, os itens pendentes exigem nova revisão e autorização.
- **Arquivos.** O vínculo inclui identidade NTFS e identidade do diretório pai. O executor fixa ancestrais, verifica acesso de recuperação no pai e abre o arquivo por handle sem compartilhamento de gravação ou exclusão. O backup usa renomeação sem substituição no volume original. A verificação inclui o arquivo guardado, streams, ACL, proprietário e grupo. Caminhos indiretos, arquivos com hard links, destino ocupado, volume incompatível e escopo protegido bloqueiam a operação.
- **Registro.** O mutador transaciona o valor específico ou a chave folha exclusiva no HKCU. Verifica a origem física, visão, timestamp e bytes nativos. O backup conserva tipo e dados binários da representação nativa, inclusive valor padrão e texto expandível. A folha conserva proprietário, grupo e DACL. O mutador reabre ou mantém handles verificáveis e confirma a ausência após efetivar a transação. A recuperação exige o contexto do destino e recusa colisões. Chaves ancestrais e valores irmãos ficam preservados.
- **Diário e recuperação.** Um recibo por item vincula operação, snapshot, identidade revisada, SID, caminho, consentimento e resultado. A gravação publica checkpoints completos e os dados do Registro passam por leitura e verificação antes do commit. Em execução interrompida, o Histórico abre os recibos e permite validar um backup de arquivo recuperável por ID. Um resultado inconclusivo fica registrado como tal. A recuperação de um arquivo exige o mesmo pai, ausência do destino e integridade do conteúdo. Operações seletivas usam a reserva de alterações e o lock exclusivo do diário.
- **Execução legada.** Planejador, executor de limpeza e rota supervisionada preservam o bloqueio para os novos itens. Os itens legados mantêm o caminho de execução e recuperação existente.

## Limites

- A rota seletiva usa o token padrão e preserva os bloqueios de Program Files, ProgramData, HKLM e ramificações críticas ou redirecionadas do Registro. O executor autorizado por UAC com escopo independente e armazenamento de máquina é pendência. A validação de recusa UAC nova depende dessa rota.
- O executor seletivo opera sobre arquivos individuais. A recuperação de diretórios inteiros é pendência, inclusive diretórios vazios. Ao navegar numa pasta mista, cada filho comprovado precisa ser escolhido.
- O Registro exige transação disponível, ancestral acessível e contexto verificável. Uma interrupção entre o commit nativo e a confirmação no diário conserva o backup com estado inconclusivo. A restauração automática desse objeto fica bloqueada. Uma alteração no carimbo da chave ou do pai pode bloquear a recuperação para preservar a instalação atual.
- A recuperação tem verificação própria e depende do estado atual e das permissões do destino. Se o original reaparecer entre a movimentação e a verificação, o recibo registra resultado não confirmado. Não há confirmação de durabilidade contra perda de energia no hardware.
- Da Etapa 06 permanecem a origem do Registro consultável e copiável, sem abertura direta na chave, e a homologação sob mudança real de DPI. Os diretórios descartáveis anteriores cuja remoção foi bloqueada por política permanecem registrados na [Etapa 06](post-rc26-etapa06.md).

## Validação e evidências

Os **647 casos da regressão final** passaram, sem falhas ou ignorados. A execução isolou as 15 verificações da classe WPF das outras 632. As duas partes usaram a árvore da solução e as execuções qualificadas mantiveram volumes NTFS distintos na fixture. Os 15 casos novos exercitam remoção individual, canários, consentimentos, alterações após revisão, junction, arquivo aberto, acesso negado, cancelamento, contenção entre operações, interrupção após o movimento, integridade do backup, colisões e recuperação. Os testes do Registro manipularam exclusivamente chaves descartáveis, incluindo valor padrão e chave folha, com verificação de irmãos. A regressão passou pela rota legada, por três cenários nativos entre volumes e pelo teste de Lixeira com staging explícito no mesmo volume. [Execução seletiva](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.cs) · [Lixeira](../tests/WinCoreManager.Tests/ResidueSupervisedRemovalTests.cs)

A primeira rodada ampliada aprovou 644 casos e pulou três por falta de configuração do segundo volume. Uma rodada posterior foi interrompida depois de timeouts encadeados do dispatcher WPF. O controle isolado aprovou os 15 casos daquela classe. A execução das demais classes revelou uma corrida ao desmarcar itens enquanto o lote legado atualizava as linhas. A correção preservou o fluxo legado e concentrou as atualizações de resultado seletivo na thread da interface. A regressão qualificada passou após a correção. Logs `regression.log`, `regression-final.log`, `wpf-control.log`, `regression-split.log`, `qualified.trx` e `qualified-wpf.trx`.

Na fixture nativa, o Registro materializou o timestamp no commit. O controle corrigido confirmou ausência e recuperação utilizando o handle retido para descartar uma substituição da chave. A interrupção injetada no arquivo conservou o recibo da intenção e deixou o item seguinte intacto. A recuperação posterior validou o conteúdo guardado. Logs `registry-control.log`, `selective-control.log` e `selective-and-volumes.trx`.

As quatro builds independentes da solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests passaram com SDK 10.0.404, `-c Release -warnaserror --no-incremental` e zero avisos ou erros. A suíte Nebula passou em 54 de 54 casos. Logs `qualified-build-*.log` e `qualified-nebula.trx`.

O Graphify foi atualizado para o código final com `uv tool run --from graphifyy graphify update .`. O grafo registra 19.980 nós, 63.891 arestas e 573 comunidades. A consulta encontrou o executor, o diário e os mutadores. O extrator manteve o aviso de análise parcial em `MemoryBenchmark.cs`. Logs `graphify-qualified.log`, `graphify-query.log` e `graphify-sha256.txt`.

As evidências estão em `D:\Testes\WinCoreManager-Evidence\post-rc26\07-execucao-recuperacao`. A política automática rejeitou a remoção recursiva dos artefatos descartáveis da sessão. Permanecem `D:\Testes\temp\WinCoreManager\rc27-etapa07-01a26517` e `C:\Users\sehen\AppData\Local\Temp\WinCoreManager-Etapa07-01a26517`. O registro `cleanup-qualified.log` conserva os caminhos e a verificação de propriedade.

## Portátil para homologação pelo proprietário

O pacote local sem assinatura foi gerado por `tools/New-PortableRelease.ps1` com runtime 10.0.15. O verificador confirmou a procedência do commit dos binários. O layout portátil validou 311 entradas de manifesto. O smoke automatizado abriu a janela de 1280 × 820 e reconheceu **Desinstalador** em PT-BR e **Uninstaller** em EN-US. O fechamento normal retornou código 0, SQLite `quick_check = ok` e zero processos residuais nos dois idiomas. O smoke se limitou à inicialização, navegação e encerramento.

- Executável `D:\Testes\WinCoreManager-Evidence\post-rc26\07-execucao-recuperacao\portable-win-x64-final\WinCoreManager.exe`
- SHA-256 EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`
- SHA-256 DLL `D886E2D2622BECE1EEFD5E7D71898038DD585E9B514DBA4FA35A12E2D27917FB`
- SHA-256 ZIP portátil `DA86CA81DF18863F6E1EF9A8CAD9F85714A90B637463D2E0AC7ACCC7A7C226A9`
- Evidências `qualified-package.log`, `layout-qualified.log`, `smoke-qualified.log` e `sha256-qualified.txt`

## Arquivos modificados

| Área | Arquivos |
| --- | --- |
| Composição, modelo e recursos | `App.xaml.cs`, `Models/ResidueModels.cs`, `Localization/Strings.resx`, `Localization/Strings.en-US.resx` |
| Serviços de resíduos | `ResidueFileGuard.cs`, `ResidueFileInvestigator.cs`, `ResidueInvestigationEvidence.cs`, `ResidueOwnershipPolicy.cs`, `ResidueProgramData.cs`, `ResidueRegistryInvestigationReader.cs`, `ResidueRegistryMutation.cs`, `ResidueRegistryMutation.Selective.cs`, `SelectiveResidueExecution.cs`, `SelectiveResidueJournal.cs` |
| Histórico, revisão e confirmação | `HistoryService.cs`, `HistoryViewModel.cs`, `MainViewModel.cs`, `ResidueScanViewModel.cs`, `ResidueCleanupConfirmDialog.xaml`, `ResidueScanWindow.xaml`, `ResidueScanWindow.xaml.cs` |
| Testes | `Rc27SelectiveExecutionTests.cs`, `ResidueSupervisedRemovalTests.cs` |
| Documentação | `post-rc26-etapa07.md`, `post-rc26-roadmap.md`, `post-rc26-backlog.md` |
