# RC.27 — Etapa 15B — Verificação técnica final direcionada

## Parecer

**Recomendado para a Etapa 16.** O candidato impede a exclusão de chaves de Registro sem KTM e preserva a escrita aceita por terceiros nas janelas verificadas. As verificações técnicas da 15B ficaram sem falhas pendentes após o reteste da fixture WOW64. A decisão de publicação depende da homologação nativa.

A revisão cobriu os sete achados da [revalidação independente](post-rc26-etapa15a-revalidacao-independente.md) e da [complementação 15A](post-rc26-etapa15a-complementacao.md). O candidato conserva a versão declarada `1.0.0-rc.26`. A homologação e a decisão de publicar pertencem ao proprietário.

- Branch `feature/post-rc26-improvements`. Worktree `D:\Testes\Worktrees\WinCoreManager\post-rc26`.
- Base documental `7901f3579562437a4afbaa396bd99791c901718b`. Binários da 15A complementar em `cfb6e6ec7989d926c59471a70af081c6c67f410a`.
- Commit dos binários da 15B `b890f35ebf29f8e1a42f097803bf3fdcb8e4029f`. O HEAD documental e o estado final do worktree estão em `entrega.txt`.
- Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\15b-verificacao-final`. O portátil é de laboratório, em canal Candidate.

## Situação dos sete achados

| Achado | Resultado técnico e limite |
| --- | --- |
| **B01 — Última escrita** | Corrigido. Sem KTM, uma folha elegível recebe backup verificado e fica intacta. Com KTM, o WinCore compara a visão confirmada depois de preparar a exclusão e deixa o KTM arbitrar conflitos posteriores. O mesmo princípio foi aplicado à remoção clássica de Registro. |
| **M01 — Recibos interrompidos** | Os quatro estados têm projeção segura. Recuperação concluída pode ser reconhecida sem mutação. Um destino ausente pode ser recriado com KTM e backup válido, com preservação de uma cópia legada existente. Um destino parcial ocupado permanece em conflito. Cópias antigas sem prova de identidade ficam retidas, inclusive no descarte explícito de Backups. |
| **B02 — Metadados** | Classe, volatilidade, proprietário, grupo e DACL comparados nas fixtures. O KTM usa estágio volátil nas duas opções de criação. A recuperação verifica a classe antes de confirmar e a volatilidade efetiva depois. SACL de auditoria tem aviso quando indisponível. Quando conhecida, a restauração solicita o acesso necessário e exige leitura e verificação do descritor. A recusa sem privilégio foi verificada na transação nativa. O caso positivo com privilégio de auditoria habilitado depende da VM. |
| **B03 — Identidade física** | A leitura segura rejeitou o link de origem em HKCU. A recuperação com KTM recusou o link de destino e conservou os dados do alvo. A restauração exige que a criação transacionada tenha criado a chave e que o handle retorne o caminho físico esperado antes de aplicar valores ou segurança. O fluxo de backup sem KTM só lê. |
| **B04 — Guarda preventivo** | Guardas existentes preservados em fontes, scripts, imports, binários de teste e pacote. A prova é estática. O incidente histórico não foi reproduzido nem reaberto. |
| **B05 — Atalhos elevados** | Confirmado por inspeção e testes com lançadores simulados. Executáveis nativos vêm de System32 e os consoles usam `mmc.exe` por caminho absoluto no contexto elevado. Páginas, URLs e Loja seguem para o contexto padrão da área de trabalho, com recusa quando esse token não pode ser provado. A abertura real fica com o proprietário. |
| **B06 — Explorer** | Confirmados o ambiente de perfil com `CreateEnvironmentBlock`, o token padrão e a prova de SID e sessão, a ausência de herança de handles e a espera pelo Explorer que o Windows já iniciou. Corrigido o descarte dos objetos de processo enumerados após o primeiro candidato válido. A detecção exige token padrão no candidato. O relançamento real e o breve intervalo entre a última sonda e a criação continuam sujeitos ao comportamento do Windows. |

## B01 — Garantia, janela e escolha técnica

1. Na 15A, o evento de `NtNotifyChangeKey` concluía uma solicitação de mudança. Ele não carregava bytes do valor nem bloqueava o escritor. Em `notify-probe.log` da 15A, uma escrita ganhou a corrida e sinalizou `0x10C` e uma exclusão ou fechamento podia sinalizar `0x10B`. Isso caracteriza a primeira notificação na fixture. O resultado não é uma confirmação atômica da última leitura com a exclusão. O handle de exclusão fixa a chave que recebe a chamada. O backup contém o estado da captura. Uma escrita aceita depois do backup e antes da exclusão não está disponível pelo handle após a exclusão. [Notificações do Registro](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regnotifychangekeyvalue) · [Semântica de exclusão](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/nf-wdm-zwdeletekey)
2. Repetir leituras, carimbos e notificações deixa a última janela aberta. Handles externos já abertos têm direitos de acesso concedidos. Alterar a DACL não os fecha nem estabelece uma barreira de escrita para todos os participantes. Um mutex coordena apenas quem o adota. Um hive privado pode ter exclusividade controlada pelo próprio aplicativo, condição que não vale para as chaves de terceiros. [Escrita e exclusão](https://learn.microsoft.com/en-us/windows/win32/sysinfo/writing-and-deleting-registry-data) · [Direitos de acesso](https://learn.microsoft.com/en-us/windows/win32/sysinfo/registry-key-security-and-access-rights)
3. `RegSaveKeyExW` captura o estado no momento da cópia, exige privilégio e omite chaves voláteis. `RegFlushKey` sincroniza o hive até o retorno. Nenhum deles coordena uma operação posterior de exclusão. `RegRestoreKey` pode sobrescrever dados concorrentes e `RegReplaceKeyW` atua no arquivo de hive com efeito no próximo boot. Snapshot de volume também separa a captura da mutação. Recuperar exatamente a última escrita exigiria que a captura e a mutação fossem serializadas pelo mesmo mecanismo. [RegSaveKeyExW](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regsavekeyexw) · [RegFlushKey](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regflushkey) · [RegRestoreKey](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regrestorekeya) · [RegReplaceKeyW](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regreplacekeyw)
4. A sonda 15B em HKCU descartável demonstrou escrita aceita por handle pré-aberto entre o open transacionado e a primeira mutação. Em uma execução, o número de valores mudou e o carimbo ficou igual. Depois da preparação da exclusão, a visão comum ainda expôs os dados confirmados. Uma escrita conflitante bem-sucedida depois da preparação invalidou o commit com 6704 e permaneceu na origem. Isso foi observado em folha e valor. O WinCore agora confere identidade, conteúdo e metadados pertinentes nessa visão depois de preparar a mutação. O controle de integração injeta a escrita antes da preparação e antes do commit. [RegOpenKeyTransactedW](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regopenkeytransactedw) · [RegDeleteKeyTransactedW](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regdeletekeytransactedw)
5. Com 6801, a folha anteriormente elegível em Software tem captura nativa tipada, hash SHA-256 e registro em Backups. O resultado diz que a chave ficou no lugar. O executor clássico preserva o alvo e entrega o backup obrigatório. Valores avulsos, ARP, protocolos e subárvores continuam sujeitos à exigência de KTM. A recuperação que precisaria gravar no Registro aguarda KTM, pois uma chave publicada antes do final da escrita também admitiria um concorrente. Reconciliar um estado já completo continua possível sem gravação no Registro. Arquivos, pastas, investigação e os fluxos transacionais continuam disponíveis de acordo com as guardas existentes.

### Persistência e interrupções

O fluxo seletivo grava o payload e o recibo em temporários, sincroniza os bytes e publica por movimento com `MOVEFILE_WRITE_THROUGH` no mesmo diretório. Reabre o payload verificado pelo SHA-256 e mantém o handle de leitura com bloqueio de escrita e substituição até o término da operação de Registro. O recibo de backup precede a mutação. Se o KTM cair depois do checkpoint, o código reutiliza o único payload e não tenta publicar uma segunda cópia. [Diário seletivo](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueJournal.cs) · [Executor](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs#L142) · [MoveFileExW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-movefileexw)

Interrupção antes do commit permite rollback do Registro. Interrupção após o commit e antes do recibo final pode exigir reconciliação conservadora. Sem confirmação de remoção e carimbo de guarda, uma origem ausente é inconclusiva e o único backup permanece protegido. Sem KTM, a interrupção pode deixar um recibo de backup, mas o WinCore já não cria nomes de preparação nem apaga chaves. A proteção abrange a ordem das operações e a interrupção do processo. A qualificação de perda de energia, volume e armazenamento reais permanece nativa.

## M01 — Compatibilidade com recibos antigos

Um nome `WinCoreQuarantine-<id>`, a identidade física de um handle atual e bytes iguais ou contidos demonstram localização e conteúdo. Nenhum deles vincula a instância encontrada hoje ao criador da cópia. O diário legado não persistiu essa prova. A 15B retira a exclusão automática dessas chaves, inclusive para um sósia criado por terceiro com os mesmos bytes. [Avaliação central](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Assessment.cs#L54)

| Interrupção da 15A | Resultado ao abrir em 15B |
| --- | --- |
| Remoção, cópia completa, original presente | `NotChanged`. Recibo, cópia e original retidos. |
| Remoção, cópia parcial, original presente | `NotChanged` quando a amostra é compatível. Dados divergentes ficam inconclusivos. |
| Recuperação, original completo e chave estacionada presente | `Recovered`. A confirmação atualiza só o recibo. A chave estacionada e o backup ficam disponíveis para revisão. |
| Recuperação, original parcial e chave estacionada íntegra | `Conflict`. A recuperação recusa substituir a chave parcial. |
| Reconstrução antiga parou no nome de quarentena, original ausente | `Pending` quando o diário contém a guarda transacional e a evidência é compatível. Com KTM, a tentativa cria exclusivamente o original a partir do payload verificado e preserva a chave antiga. |

O descarte de arquivo de backup em estados elegíveis continua passando pelo inventário, pela trava do diário e pela revalidação. Estados com cópia legada presente ou evidência insuficiente preservam a única cópia verificável. O proprietário pode reconciliar casos retidos em VM após confirmar a procedência dos dois objetos. Igualdade de conteúdo não autoriza apagar nenhum deles.

## Verificação e procedência

| Controle | Resultado | Evidência |
| --- | --- | --- |
| Dirigidos em Registro, integridade, atalhos e Explorer | 154 aprovados antes da última proteção do handle do backup, sem falhas | `targeted-15b.trx` |
| Dirigidos no checkout limpo dos binários | 18 aprovados, incluindo a reprovação de exclusão do payload enquanto a transação o mantém aberto | `final-registry-controls.trx` |
| Integração nativa suplementar | 3 aprovados em cópia descartável do mesmo código de produção. Recuperação legada com cópia completa e parcial, link no destino e recusa de SACL conhecida sem privilégio | `extra-native-controls.trx`, `scripts/Stage15BNativeEvidence.cs` |
| Suíte integral serial | 3.646 aprovados, uma falha e nove ignorados, 205 classes, sem exclusões | `full-suite/20261212-080442/verified.log` |
| Reteste serial de `Rc27SelectiveExecutionTests` | 119 aprovados, zero falhas e três ignorados | `retest-verified/20261212-081706/verified.log` |
| Cobertura consolidada | 3.647 aprovados, zero falhas pendentes e nove ignorados, por composição da integral e do reteste | `suite-summary.txt`, `test-snapshot-diff.txt` |
| NebulaFeaturesHarness.Tests | 54/54, zero falhas | `nebula.trx` |
| Builds Release | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests com `-warnaserror --no-incremental`, zero avisos e zero erros | `build-solution.log`, `build-visual.log`, `build-verifier.log`, `build-nebula.log` |
| Procedência e manifesto | `UnsignedCandidate` em `b890f35ebf29f8e1a42f097803bf3fdcb8e4029f`, ZIP com 316 entradas, manifesto com 311, comando de verificação exit 0 e 273 binários examinados pelo guarda | `provenance.log`, `smoke.log` |
| Smoke PT-BR e EN-US | Navegação Desinstalador e Uninstaller, SQLite pronto, `quick_check=ok`, fechamento exit 0, processos residuais 0 em ambos | `smoke.log` |
| Graphify | Grafo de código atualizado e consultado. 21.287 nós, 69.359 arestas e 585 comunidades | `graphify-update.log`, `graphify-query.log` |

A suíte integral registrou uma falha em `MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting`. O ramo 6801 da fixture 07B ainda esperava exclusão seguida de restauração. O commit `f26964424226d7d2238efcfaa8042c882d607972` atualiza esse ramo para exigir backup verificável do caminho físico WOW64, preservação da chave e da outra visão, e recusa de restaurar um backup de uma remoção que não aconteceu. As asserções de KTM ativo foram conservadas. Os logs originais estão preservados. A comparação das duas listas de 809 arquivos confirmou apenas essa mudança de teste após normalizar CRLF. Por isso foi reexecutada a classe afetada e mantida a evidência das outras 204 classes. O código dos binários, os quatro builds e o candidato empacotado são os mesmos. Os nove ignorados correspondem a três controles de E/S de disco e seis de topologia, link ou elevação. O log `full-suite-skipped.txt` enumera os testes. O opt-in de E/S real ficou desabilitado e o Explorer foi exercitado por host simulado. A comparação de fixtures HKCU monitoradas terminou sem novas chaves. O extrator do Graphify apontou uma leitura parcial em `MemoryBenchmark.cs`, fora das rotas da 15B. Os builds passaram com zero avisos.

O ZIP de laboratório está em `D:\Testes\WinCoreManager-Evidence\post-rc26\15b-verificacao-final\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`.

| Arquivo | SHA-256 |
| --- | --- |
| Portátil ZIP | `CE8646F2A61C1D2FD144B56A0A784CF2196480F701F0ACF4CF62F758D01AE598` |
| EXE | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| DLL | `E2FF4E878CBF446218D0EACC6196128C42C3640B9EA183F6D324DEB85601092B` |
| ZIP de fontes | `FF6FDABAE147471C20C21EA0BA73D807B46167AA14C3DD3E0E9952B6DCF07FBE` |

## Pendências nativas e critérios de publicação

| Pendência | Evidência disponível e limite |
| --- | --- |
| KTM ativo | Testes nativos com chaves provisórias em HKCU nesta sessão. Cobertura de máquina, visões e interrupção em outras instalações permanece aberta. |
| KTM indisponível | 6801 nativo no hive de aplicativo e injetado por fase nas fixtures HKCU. Falta o ciclo do candidato em um Windows com KTM indisponível naturalmente. |
| SACL | Classe, volatilidade, proprietário, grupo e DACL no ciclo HKCU. SACL real com `SeSecurityPrivilege` habilitado, leitura/gravação de auditoria e política de ACE sob administrador ainda pendentes. E11-M02 segue parcial. |
| HKLM, ProgramData e armazenamento administrativo | Pendentes ciclos elevados reais com chaves e arquivos descartáveis, visões 32/64, ACL e isolamento. |
| Administrator Protection | Resultados de fixture para token indisponível. Falta verificar no desktop real o comportamento das páginas e da reinicialização do Explorer. |
| Explorer e atalhos | Automações exercitam parâmetros, ambiente e estado por fixture. Falta homologação visual e abertura/reinicialização real pelo proprietário. |
| Volumes, links e políticas de máquina | Permanecem ciclo entre volumes NTFS, volume ausente, falta de espaço real, links de sistema de arquivos, âncoras históricas e descarte administrativo. O link do Registro em HKCU tem controle nativo descartável. |
| Benchmark de disco | E/S real opt-in pendente na VM. |

Limitações aceitáveis para o candidato de homologação são a suspensão de mutações de Registro sem KTM, a retenção de cópias legadas sem prova de propriedade e a comunicação explícita quando uma SACL está ausente do backup. Bloqueiam publicação perda de escrita aceita, recuperação sobre chave de terceiro, caminho redirecionado que receba dados, alteração imprevista de privilégios ou falha de procedência, integridade ou suíte. A qualificação manual do proprietário continua condição para a decisão de publicação.

## Roteiro final de homologação pelo proprietário

1. Extraia o ZIP de laboratório em uma pasta isolada e confira o SHA-256. Abra como usuário padrão em PT-BR e EN-US. Confira Desinstalador, Backups e Histórico. Feche e confirme SQLite e encerramento limpo.
2. Em VM com KTM ativo, use chaves exclusivas de fixture. Remova e recupere uma folha vazia e uma tipada, uma subárvore e um valor com poda onde elegível. Compare tipo, bytes, classe, volatilidade, proprietário, grupo e DACL. Inclua SACL de auditoria com privilégio já disponível. Teste HKCU e HKLM nas visões aplicáveis e valide a fronteira elevada em ProgramData.
3. Em VM que já apresente 6801, tente remover uma folha elegível. Confirme a mensagem de backup, a presença da chave original, a ausência de uma nova chave de quarentena e a entrada correspondente em Backups. Confirme que o escritor previamente aberto segue funcional. Tente recuperar um recibo realmente removido em outra fase e confira a recusa e a preservação. Ao voltar a um contexto com KTM, retome com o mesmo recibo válido e destino livre.
4. Em fixtures de interrupção legadas, confira os quatro estados da tabela. Recrie o original com dados de terceiro e tente recuperar. Confirme conflito e preservação. Tente descartar só em estado elegível e verifique a revalidação. Execute os ciclos de links, volumes, espaço, âncoras e armazenamento administrativo usando dados descartáveis.
5. Em contexto padrão e elevado, abra os consoles e os executáveis nativos e confira o caminho e o token de cada processo. Abra Notificações, Aplicativos, Loja e um link do Sobre. Verifique a sessão padrão. Repita com Administrator Protection e confirme recusa quando o token padrão não estiver disponível.
6. Homologue manualmente a reinicialização do Explorer. Confira recusa, retorno automático e caminho de relançamento manual, token padrão, ambiente de perfil, barra de tarefas e ausência de janela adicional. Em seguida percorra UI, teclado, escala e temas do [roteiro da Etapa 14](post-rc26-etapa14-refinamentos-finais.md#8-roteiro-de-homologação-manual).

O estado final da branch está em `entrega.txt` e a limpeza do laboratório em `cleanup.log`. A Etapa 16 segue pendente de execução pelo proprietário. A Etapa 17 não foi iniciada.
