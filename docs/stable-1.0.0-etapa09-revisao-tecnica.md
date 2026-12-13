# WinCore Manager 1.0.0 Stable · Etapa 09 · Revisão técnica independente

Revisão direcionada das alterações do ciclo Stable em relação à baseline oficial RC.27. Nenhum código de produção foi alterado nesta etapa.

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- HEAD revisado `698735698cd188180254f89374001fbc11999572`. Commit dos binários `fec23e2f0ad12a0ba71d48194e832d71f0809f2b`.
- Baseline `v1.0.0-rc.27` = `4b11e66b9d18bda65cefa584d4d3dc4993fb6884`, que também é a base de merge. O diff fora de `docs/` tem 105 arquivos, com +19.994 e −377 linhas, sendo 15.653 delas do catálogo espanhol.
- Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09`.

## Parecer

**Não há achado Crítico nem defeito Alto no código.** Foram encontrados dois defeitos Médios no código, uma lacuna Média de teste e itens Baixos e Informativos. A distribuição instalada **não está validada**, porque o ciclo real em Windows descartável ainda não foi executado.

**Bloqueadores de publicação**

1. **P-01.** O ciclo instalado em Windows descartável ainda não foi executado. Isso já era conhecido e continua obrigatório.
2. **P-02.** O roteiro descartável precisa incluir os cenários listados na seção [Roteiro descartável](#roteiro-descartável) antes de ser executado. O roteiro atual não cobre a abertura real do aplicativo instalado, a atualização feita pelo próprio aplicativo nem a desinstalação interrompida.

**Recomendado corrigir antes dos candidatos do ciclo descartável:** M-01. As correções de M-01 e M-02 são pequenas e localizadas. Se forem autorizadas, os candidatos precisarão ser regenerados, e o ciclo descartável deve ser executado sobre eles.

**Avanço para a homologação manual (Etapa 10):** não há impedimento técnico para homologar a **distribuição portátil** e as funcionalidades de interface, desinstalador, administrador e idiomas. A homologação da **distribuição instalada** depende de P-01. Se o proprietário quiser homologar o EXE antes do ciclo descartável, deve fazer isso numa VM descartável, nunca na máquina principal. A decisão sobre corrigir M-01 e M-02 antes da homologação cabe ao proprietário.

## Achados

Legenda de tipo: **Defeito** é um comportamento incorreto demonstrável. **Lacuna** é uma cobertura de verificação ausente. **Sugestão** é opcional.

### Crítico

Nenhum.

### Alto

Nenhum defeito de código. P-01 e P-02 são bloqueadores de processo e estão descritos acima e no [Roteiro descartável](#roteiro-descartável).

### Médio

#### M-01 · Desinstalação e reinstalação ficam bloqueadas quando o registro de implantação some antes do registro do Inno · Defeito

- **Arquivo.** [installer/WinCoreManager.iss](../installer/WinCoreManager.iss), linhas 167–206 (`DestinationError`) e 292–307 (`InitializeUninstall`).
- **Evidência.** `DestinationError` retorna `UnsafeDestination` sempre que `Inno Setup: App Path` existe e difere de `HKLM\SOFTWARE\WinCoreManager\Deployment\Path`, inclusive quando `Path` está vazio (linhas 196–197). A desinstalação chama a mesma função com `RequireOwned=True` (linha 298), e a reinstalação usa a função com `RequireOwned=False`. As duas recusam a operação. Quando falta apenas o marcador `WinCoreManager.installed`, a desinstalação recusa com `NoInstallation` (linha 202), cujo texto fala de "atualização". A reinstalação continua funcionando nesse caso.
- **Reprodução, confirmada pela leitura do código.** Com uma instalação válida, apague o valor `Deployment\Path` como administrador. Depois execute `unins000.exe`, que mostra "This folder already exists or contains a redirected path", e reexecute o instalador, que mostra a mesma recusa.
- **Reprodução, plausível e pendente na VM.** O desinstalador do Inno processa o log em ordem inversa. As entradas `[Registry]` com `uninsdeletevalue` tendem a ser removidas antes dos arquivos, e a chave `_is1` só é removida no fim. Uma interrupção nesse intervalo, por queda de energia ou encerramento do processo, deixa exatamente esse estado.
- **Impacto.** O usuário não consegue desinstalar nem reparar sem editar o Registro manualmente. Os dados do usuário não são afetados. O fluxo também atinge a prioridade "reparo após interrupção".
- **Correção recomendada.** Na desinstalação, aceitar como dona a pasta registrada em `Inno Setup: App Path` quando `Deployment\Path` estiver ausente, mantendo as validações de Program Files e `SafeTree`. Na reinstalação, aceitar `Owned=''` com `Registered` igual ao destino escolhido e regravar `Path`. Usar uma mensagem própria de reparo na desinstalação. Acrescentar ao roteiro os cenários "valor `Path` ausente", "marcador ausente" e "desinstalação interrompida".

#### M-02 · Com Administrator Protection, a preferência permanente pede elevação a cada abertura e nunca a conclui · Defeito funcional

- **Arquivos.** [App.xaml.cs](../src/WinCoreManager/App.xaml.cs), linhas 191–203. [SingleInstanceChannel.cs](../src/WinCoreManager/Services/SingleInstanceChannel.cs), linhas 148–161. `AdministratorRestart.ReadyProof`, ligado ao SID.
- **Evidência.** No Administrator Protection, o token elevado pertence a uma conta administrativa separada, com SID diferente do usuário. `IsCurrentUserInSession` exige `peer.User == current.User`, e a prova do pipe usa o hash do SID. Por isso o processo elevado encerra e o padrão continua normalmente. O [relatório da Etapa 05](stable-1.0.0-etapa05-preferencia-administrador.md) registra esse comportamento como esperado ("levam à abertura padrão quando o SID muda"). Mesmo assim, a preferência continua ativa e não há aviso.
- **Impacto.** Usuários com Administrator Protection que ativarem a opção recebem um pedido de credencial do Windows Hello ou do UAC em toda abertura manual, sem efeito algum. Não há risco de segurança nem loop, porque uma abertura gera no máximo um pedido. A consequência é atrito e uma falsa impressão de que o recurso funciona.
- **Reprodução.** Use um Windows 11 com Administrator Protection habilitado em VM. Ative "sempre abrir como administrador", feche o aplicativo e abra-o pelo atalho. Ele pedirá credenciais e abrirá em modo padrão, e isso se repete a cada abertura.
- **Correção recomendada.** Quando o resultado da inicialização elevada for recusado por SID divergente, avisar uma vez e desativar a preferência desta conta, ou desabilitar a opção em Configurações quando o Administrator Protection for detectado, com uma explicação. Incluir esse cenário no roteiro descartável.

#### M-03 · O caminho de execução do Registro inconclusivo não tem teste de ponta a ponta · Lacuna

- **Arquivos.** [ResidueOwnershipPolicy.cs](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs), linhas 417–432 (`PlausibleRegistry`). [StableResidueReviewTests.cs](../tests/WinCoreManager.Tests/StableResidueReviewTests.cs), linha 152.
- **Evidência.** `PlausibleRegistry` não aparece em nenhum teste. O único teste cobre a classificação. Nenhum teste executa a seleção de uma entrada inconclusiva do Registro pelo `SelectiveResidueExecution`, passando por consentimento adicional, revalidação, backup, KTM disponível e indisponível, histórico e restauração. Para arquivos, o caso AudioRouter cobre o fluxo completo. O executor do Registro é o da RC.27, mas antes deste ciclo só recebia decisões de propriedade `Exclusive`, e agora recebe também `Unknown`.
- **Impacto.** Não há defeito demonstrado. Porém, a combinação "Registro + inconclusivo + sem KTM" está entre as proteções exigidas na prioridade 1 e não tem evidência executada.
- **Correção recomendada.** Adicionar um teste ao estilo `Rc27SelectiveExecutionTests.RegistryCompletion` com uma decisão `PlausibleRegistry`. Ele deve cobrir aceite com KTM, KTM indisponível com preservação da origem, recusa sem consentimento adicional, mudança entre a seleção e a execução e restauração.

### Baixo

#### B-01 · `RestrictDllSearch` só vale para o caminho da interface

- **Arquivo.** [App.xaml.cs](../src/WinCoreManager/App.xaml.cs), linhas 61–82 e 95.
- **Evidência.** Os modos de trabalhador elevado (`ElevatedMaintenanceRunner`, `ElevatedStartupRunner`) e as verificações `--verify-*` retornam antes de `SetDefaultDllDirectories`. Na distribuição instalada, a pasta do aplicativo é protegida, e o risco residual se limita a DLLs ausentes procuradas no diretório atual e no PATH em processos elevados.
- **Correção sugerida.** Endurecimento opcional: chamar `RestrictDllSearch` no início de `OnStartup`, em todos os modos, quando `IsInstalled` for verdadeiro.

#### B-02 · Atualização pelo aplicativo abre o assistente completo e não reabre o aplicativo

- **Arquivos.** [InstalledUpdate.cs](../src/WinCoreManager/Services/SelfUpdate/InstalledUpdate.cs), linha 70. [WinCoreManager.iss](../installer/WinCoreManager.iss), linhas 41–43 e 220–223.
- **Evidência.** O Setup recebe `/WINCOREUPDATE /NORESTART /LANG=…` sem `/SILENT`. Por isso o usuário passa outra vez pelas boas-vindas e pela licença. `CanLaunchAfterSetup` desliga a reabertura quando a atualização parte do aplicativo, que já foi encerrado. Se o usuário cancelar o assistente, nada é reaberto. A espera pela trava é de 30 s (`PrepareToInstall`). Se o encerramento atrasar, por exemplo ao drenar o histórico, o Setup recusa com `CloseWinCore`.
- **Correção sugerida.** Esta é uma decisão de UX. Uma opção é usar `/SILENT` com progresso visível e reabrir o aplicativo com `runasoriginaluser` ao final da atualização. Outra é manter o comportamento atual e documentá-lo. Em qualquer caso, os dois fluxos devem ser validados na VM.

#### B-03 · Instalação Inno antiga com o mesmo AppId recebe uma mensagem enganosa

- **Arquivo.** [WinCoreManager.iss](../installer/WinCoreManager.iss), linhas 196–197.
- **Evidência.** Os scripts `.iss` até a RC.27 usam o mesmo AppId `{7E5B1C3A-…}`. As releases públicas amostradas (rc.5, rc.12, rc.17, rc.21 e rc.27) têm apenas o ZIP, então isso atinge principalmente cópias de desenvolvimento. Com uma instalação antiga, o Setup Stable recusa qualquer pasta com "This folder already exists or contains a redirected path". O comportamento de recusa está documentado na Etapa 06, mas a mensagem não indica a causa.
- **Correção sugerida.** Usar uma mensagem própria que peça para desinstalar a versão antiga, e mencionar isso nas notas da release.

#### B-04 · A proteção de layout dos satélites espanhóis só vale para `1.0.0`

- **Arquivo.** [tools/Test-ReleaseChecksums.ps1](../tools/Test-ReleaseChecksums.ps1), linha 171.
- **Evidência.** A recusa de diretórios `es/` e `es-ES/` no ZIP só existe quando `$Version -ceq '1.0.0'`. Um usuário da RC.27 que pule direto para a 1.0.1 dependeria do mesmo layout, mas sem essa proteção.
- **Correção sugerida.** Aplicar a verificação a todas as versões enquanto a RC.27 for uma origem de atualização suportada.

#### B-05 · O teste de progresso fragmentado perdeu o limite de latência

- **Arquivo.** [PostRc23Etapa3Tests.cs](../tests/WinCoreManager.Tests/PostRc23Etapa3Tests.cs), linhas 81–110.
- **Evidência.** A nova fixture prova a ordem causal: 12% chega antes de 35% ser emitido. Isso continua detectando a regressão original, que é esperar o próximo bloco. Porém, um descarregamento por temporizador com atraso de até 8 s passaria no teste.
- **Correção sugerida.** Opcional: limite amplo, por exemplo 2 s, medido a partir da escrita do bloco de 12%.

#### B-06 · Tempo limite do CI

- **Arquivo.** [.github/workflows/ci.yml](../.github/workflows/ci.yml), linha 13 (`timeout-minutes: 30`).
- **Evidência.** O CI oficial da RC.27 levou cerca de 15 min. O ciclo Stable acrescenta o download do Inno, a compilação LZMA2 sólida de cerca de 87 MB e cinco execuções do instalador. O job pode se aproximar do limite.
- **Correção sugerida.** Medir na primeira execução e ajustar o limite se necessário.

### Informativo

- **I-01 · Falhas iniciais de instância única.** São os testes `Single_instance_server_rejects_untrusted_image_invalid_commands_and_slow_clients` e `Single_instance_server_handles_concurrent_activation_requests`. **Arquivados como não reproduzidos, sem declaração de correção.**
  - **Sintoma.** Na suíte, a sonda devolveu código 5, uma exceção no próprio cliente depois do prazo de conexão de 3 s, e código 1 (`TimeoutOrUnavailable`) nos seis clientes concorrentes. No primeiro reteste da Etapa 08, a espera de 5 s pela saída da sonda expirou (`TimeoutException`).
  - **Código.** O servidor (`SingleInstanceServer`) e a sonda (`single-instance-probe`) não mudaram desde a RC.27. O diff de `SingleInstanceChannel.cs` só acrescenta `IsCurrentUserInSession`, que é usado no handoff de inicialização.
  - **Execução nesta etapa.** Cinco execuções da classe no worktree, uma cópia nova da saída em `D:` e uma execução sob carga saturante de CPU passaram, 21 de 21 em todas. Sob carga, a duração subiu de 3 s para 15 s.
  - **Hipóteses.** Latência de abertura ou agendamento da sonda quando o binário é recém-gravado, ou contenção do host.
  - **Risco residual.** No produto, o mesmo prazo de 3 s rege a ativação da segunda instância. Sob carga extrema, a segunda abertura mostraria o aviso de indisponibilidade em vez de restaurar a janela. O impacto é baixo.
  - **Melhoria opcional.** Incluir stdout e stderr da sonda na mensagem da asserção para preservar o diagnóstico numa próxima ocorrência.
  - **Gatilho de reabertura.** Nova falha com o stderr da sonda capturado.
- **I-02 · As outras duas falhas iniciais** foram ajustes legítimos de teste: a expectativa do canal Stable em Configurações e a fixture de progresso, discutida em B-05. Não indicam defeito de produto.
- **I-03 · Seis ignorados.** Quatro foram executados nesta etapa e passaram: `Stage07C_MachineAcrossVolumes` com nove cenários e os três `ResidueQuarantineTests` de outro volume. Foram 12 casos, com TEMP em `C:` e o segundo volume em `D:`. Os outros dois exigem elevação ou o Modo de Desenvolvedor e ficam pendentes para o CI ou VM elevados: `Stage07C_DoesNotTraverseSymbolicLink` e `Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride`.
- **I-04 · Escopo de dados plausíveis por nome.** `KnownDirectory` é `<raiz>\<produto>` ou `<raiz>\<editor>\<produto>` ([PostUninstallIdentityCapture.cs](../src/WinCoreManager/Services/Uninstaller/PostUninstallIdentityCapture.cs), linhas 51–53). Um produto com nome genérico pode associar como plausível a pasta de outro produto homônimo, mas a seleção continua voluntária. Os fatores que mitigam isso: a identidade física capturada antes da desinstalação, a recusa por `ContainsOtherProduct`, as proteções de dados pessoais, o consentimento individual e o aviso no resumo, e a quarentena recuperável. É um risco aceito pelo desenho da Etapa 01.
- **I-05 · Dados separados por distribuição.** A cópia instalada usa `%LOCALAPPDATA%\WinCoreManager\Installed`. Histórico, backups e quarentena da cópia portátil não aparecem na instalada. Convém comunicar isso nas notas da release.
- **I-06 · Limpeza da inicialização na desinstalação.** Só abrange perfis carregados e exige que o comando seja literal, comparado sem diferenciar maiúsculas. Isso está documentado. Perfis offline mantêm uma entrada inofensiva que aponta para um executável removido.
- **I-07 · Encerramento do histórico.** `CompletePendingOperations` espera sem prazo, mas usa `ConfigureAwait(false)`, o que elimina o risco de deadlock com o dispatcher. Uma operação SQLite lenta atrasaria a saída e, no fluxo instalado, poderia exceder os 30 s de B-02.

## Roteiro descartável

O script [Test-WinCoreInstaller.ps1](../tools/Test-WinCoreInstaller.ps1) e o roteiro `etapa08\roteiro-windows-descartavel.md` cobrem bem a camada de arquivos em modo silencioso. Os cenários cobertos são:

- instalação nova;
- paridade com o ZIP;
- destino inseguro;
- trava simulada;
- retomada com marcador;
- reinstalação em três idiomas;
- desinstalação com preservação dos dados e da entrada portátil;
- atualização a partir do EXE de laboratório RC.27.

**A branch nunca foi publicada no remoto, então o passo do CI e o script ainda não foram executados em lugar nenhum.**

Lacunas a incluir antes da execução:

1. **Abertura real do aplicativo instalado** por conta padrão. Conferir trava, restrição de DLL, pasta `Installed`, idioma inicial, `--setup-finish` com o token original, encerramento sem processos residuais e SQLite íntegro. O roteiro atual nunca abre o executável instalado.
2. **Atualização pelo próprio aplicativo.** Conferir o fluxo do assistente não silencioso, o UAC aceito e recusado, o cancelamento do assistente, a espera de 30 s com encerramento lento e a limpeza da cópia preparada (B-02).
3. **Interrupção real.** Encerrar o Setup durante a cópia, encerrar o desinstalador durante a remoção e, se possível, desligar a VM. Hoje o roteiro só grava o marcador. Incluir os estados de M-01: valor `Path` ausente, marcador ausente e desinstalação interrompida.
4. **Desinstalação e reinstalação com o aplicativo em execução**, inclusive na bandeja e em outra sessão.
5. **Downgrade recusado**, com um EXE de ordem inferior, e uma instalação Inno antiga com o mesmo AppId (B-03).
6. **Administrator Protection** habilitado, com a preferência de administrador ligada (M-02) e a atualização instalada.
7. **Limpeza da inicialização com um segundo perfil carregado**, além do HKCU da conta de teste.
8. **Os dois testes elevados pendentes** (I-03), num CI ou VM elevados.

Para cada cenário, registrar logs do Inno, código de saída, estado do Registro, hashes dos arquivos e `PRAGMA integrity_check`, conforme o roteiro da Etapa 08.

## Áreas revisadas sem achados concretos

- **Desinstalador Avançado.**
  - `CanSelect` só aceita inconclusivos com as razões `Plausible*` e propriedade `Unknown`. Seleção em lote apenas para `Exclusive`.
  - `ResidueConsentSession` exige confirmação adicional vinculada à revisão.
  - `SameCandidate` compara a decisão inteira, e a revisão, carimbada com `PolicyVersion = 2`, invalida o consentimento se a classe mudar.
  - Na árvore, um membro que exige consentimento só entra se a raiz também exigir, e a revisão da raiz inclui as dos filhos.
  - `Unavailable` separa motivos transitórios de `Protected`.
  - O Registro inconclusivo exige HKCU do SID do snapshot, sem prova de árvore nem poda, com impressão de conteúdo e caminho de referência.
- **Atualizador.**
  - O EXE é selecionado só na distribuição instalada e o ZIP só na portátil.
  - O manifesto tem até 2.048 bytes e assinatura ECDSA. Liga versão, commit sem `-dirty` e digests.
  - O EXE é verificado por assinatura, pelo digest do GitHub, pelo manifesto e pelo cabeçalho `MZ`. Fica fixado com `FileShare.Read`, com os diretórios pais sem `FILE_SHARE_DELETE`, até o `ShellExecute`.
  - A cópia preparada é apagada quando há cancelamento ou falha, e o `Win32Exception` do UAC recusado é tratado.
  - O instalador recusa downgrade pela ordem `D5`, em que a Stable usa `65535`.
- **Instalador.**
  - O destino precisa ser uma pasta nova diretamente sob Program Files, com nomes de dispositivo bloqueados e sem pontos de nova análise.
  - A trava fica exclusiva contra as cópias abertas, e o marcador de pendência impede abrir uma instalação incompleta.
  - Os dados do perfil e os arquivos alheios são preservados na desinstalação.
- **Preferência de administrador.**
  - Só é avaliada sem argumentos e sem privilégio, o que impede loops.
  - O logon e os protocolos auxiliares ficam fora dela.
  - O handoff de inicialização aceita apenas PID e token e confere SID, sessão e imagem.
  - A instância única e a ativação permanecem ativas enquanto o UAC está aberto.
- **Internacionalização.**
  - Verificação independente: 5.190 chaves por catálogo, sem faltantes ou extras, sem valor vazio em ES e sem divergência de placeholders.
  - Nenhum resíduo de português (`ã`, `õ`, `ç`, "você", "não") no catálogo ES.
  - A amostra lida soa natural.
  - O atualizador e a recuperação resolvem `es-*`.
  - O carregamento dos satélites pela raiz valida o nome e a cultura.
- **Interface.**
  - O modal de Saúde dos Discos é instância única, cancela só a própria leitura e devolve o foco.
  - O menu recolhível, o aviso do Explorer e o MarkText tiveram só uma leitura superficial do diff. Contam com as validações das Etapas 02 a 04 e com a homologação visual da Etapa 10.
- **Automação de release.**
  - O compilador Inno é fixado por SHA-256, inclusive o instalador do download.
  - O verificador autentica o EXE e o manifesto e confere os digests dos três artefatos.
  - A publicação exige o conjunto duplo e todos os hashes.
  - O PE é conferido como x64 e com a identidade do produto.

## Limitações desta revisão

- Não houve execução em VM, Sandbox ou Hyper-V. O comportamento do Inno em interrupções reais e sob Administrator Protection foi deduzido do código e da documentação.
- A suíte integral não foi repetida. Rodaram apenas as classes e os casos relacionados aos achados.
- O ciclo do AudioRouter publicado, a homologação visual e os screenshots não fizeram parte desta etapa.

## Evidências

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09`:

- `build-testes.log`: build Release do projeto de testes, sem avisos nem erros.
- `instancia-unica-classe-1..5.(log|trx)`, `instancia-unica-copia-nova-1.(log|trx)` e `instancia-unica-carga-cpu.(log|trx)`: investigação de I-01.
- `ignorados-viaveis.(log|trx)`: 12 aprovados e 2 ignorados (I-03).
- `resumo.md`: comandos, resultados, hipóteses e limpeza.

Próxima atividade, após autorização do proprietário: correção de M-01 e M-02 e da lacuna M-03, se aprovada, e depois a Etapa 10.
