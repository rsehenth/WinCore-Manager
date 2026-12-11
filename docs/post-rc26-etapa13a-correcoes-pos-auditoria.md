# RC.27 — Etapa 13A — ProgramData e segurança administrativa

A Etapa 13A implementa E11-A01 na execução seletiva elevada e corrige a fixture BusyAndDenied. O candidato segue bloqueado para homologação definitiva até as correções das etapas seguintes e a qualificação nativa pelo proprietário. O fluxo de revisão continua exigindo evidência de máquina, consentimento, ausência confirmada da instalação e revalidação. [Plano aprovado](post-rc26-etapa12-revisao-independente.md) · [Auditoria](post-rc26-etapa11-auditoria.md)

## Identificação

| Campo | Valor |
| --- | --- |
| Worktree | D:\Testes\Worktrees\WinCoreManager\post-rc26 |
| Branch | feature/post-rc26-improvements |
| HEAD documental aprovado | 8a6272a9e0c87742fb4b888b466997f6ccfc6238 |
| Commit local do relatório aprovado | f86ff0e2bd27a6f2035c6abec1380da8d4bda72f |
| Commit local do produto e dos binários | 0aa7cdda72df39f86fdd2e3314e457cd8c2bf406 |
| Versão declarada | 1.0.0-rc.26 |
| Evidências | D:\Testes\WinCoreManager-Evidence\post-rc26\13a-correcoes-pos-auditoria |
| HEAD de documentação e estado final | Identificação completa em entrega.txt nas evidências, para evitar autorreferência |
| Sessão | Implementação 13A, com revisão independente dos resultados na Etapa 14 |

## Alterações e garantias

- **Raiz compartilhada.** A exceção de ACL se aplica à raiz configurada de ProgramData no fluxo seletivo de máquina. A raiz precisa de proprietário confiável e DACL válida. A guarda recusa DELETE, FILE_DELETE_CHILD, WRITE_DAC e WRITE_OWNER efetivos para principais não administrativos. A permissão de criar nomes novos na raiz compartilhada é compatível com a operação. Os ancestrais acima dela mantêm a política estrita. As pastas do produto, pais abaixo da raiz e objetos selecionados exigem a máscara estrita, incluindo gravação de dados, atributos e EAs. Um diretório de fornecedor gravável por usuário comum permanece fora da operação. [Guarda](../src/WinCoreManager/Services/Uninstaller/ProgramDataResiduePath.cs) · [Avaliação Authz](../src/WinCoreManager/Services/Uninstaller/MachineUninstallAcl.cs)
- **Vínculos.** Os handles de diretório existentes fixam os ancestrais. A guarda abre ProgramData sem seguir reparse points, confere identidade e lê proprietário/DACL por handle. Uma âncora vazia e exclusiva é criada relativamente ao handle da raiz com DACL de SYSTEM/Administradores e exclusão no fechamento. Ela mantém o diretório NTFS não vazio enquanto acessos de arquivo, ACL e ADS usam caminhos absolutos. Um NTFS comum exige que o diretório esteja vazio para receber um reparse point. O endereço final, a identidade e o tipo dos objetos são conferidos, com recusa de junctions, symlinks e hard links indevidos. [Abertura relativa](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile) · [Restrições a reparse points](https://learn.microsoft.com/en-us/windows/win32/fileio/reparse-points)
- **Mutação e recuperação.** Remoção e transferência verificam a DACL do próprio handle de mutação antes de liberar a ação. Na recuperação a guarda revalida o pai, a identidade esperada, o descritor do backup e o contexto de instalação. Staging feito diretamente sob a raiz compartilhada recebe DACL protegida na criação exclusiva. A recuperação usa renomeação sem substituição, sob os handles que fixam os ancestrais e a raiz, ou a sequência verificada de transferência entre volumes. A primeira tentativa de usar destino relativo com SetFileInformationByHandle retornou parâmetro incorreto no controle nativo. A implementação final preserva o endereço estabilizado e o caminho de mutação por handle existente. [Arquivo](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs) · [Árvore](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Tree.cs) · [Transferência](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Transfer.cs)
- **Autoridade.** A exceção não é usada por armazenamento administrativo, execução do desinstalador, Program Files, quarentena supervisionada ou âncoras de executáveis. Evidência capturada no perfil segue sujeita à prova de máquina. Nenhuma ACL global é alterada. A âncora não contém conteúdo de backup e não requer instalação, serviço ou mudança de configuração. [Procedência de máquina](../src/WinCoreManager/Services/Uninstaller/MachineResidueProcessTrust.cs) · [Atestado](../src/WinCoreManager/Services/Uninstaller/MachineResidueEvidence.cs)
- **Fixture BusyAndDenied.** O arquivo negado usa pai isolado com negação de DELETE_CHILD ao SID de teste e negação de DELETE no arquivo. A fixture verifica Win32 5 antes de executar e restaura a seção de acesso das ACLs. Busy permanece ocupado por handle. O item independente continua removível. [Teste](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.cs#L234)

## Controles antes e depois

| Cenário | Evidência |
| --- | --- |
| ProgramData padrão e filho administrativamente protegido | A3 original e baseline-e12-acl.log. A guarda geral recusa a cadeia. O controle Stage13A lê o descritor real por handle sem TrustCurrentUserForTest e verifica que a política de travessia exige apenas a guarda de vínculo |
| Criação, atributos, DELETE_CHILD, DELETE, WRITE_DAC, WRITE_OWNER e proprietário | Sete variações determinísticas com descritores Windows reais em memória. Direitos de criação e atributos só passam na decisão de raiz. Propriedade não confiável e direitos de controle do vínculo são recusados |
| Concorrência e redirecionamento | A âncora nativa é visível dentro da raiz, o rename concorrente do diretório é recusado, a colisão preserva o destino e o fechamento elimina a âncora. Junction é aberta sem seguir o redirecionamento e recusada. O controle de symlink exige privilégio nativo |
| Recuperação e conflitos | As regressões verificam backup, destino ocupado, reinstalação, árvore mista, integridade e transferências entre volumes. O teste Stage13A elevado cria somente fixtures descartáveis e faz o ciclo no ProgramData real sem a dispensa de confiança do diário |
| Acesso negado por volume | deny-delete-control.log compara os três pares de ACL em um único volume. BusyAndDenied usa o caso que produz acesso negado independente da herança |

O ciclo elevado de ProgramData com a ACL real, a matriz UAC/Administrator Protection e os cenários vMix e Streamlabs reais permanecem pendentes. O laboratório nesta sessão usou token filtrado. A verificação de symlink não altera o modo de desenvolvedor. Resultados de testes com autorização simulada documentam a lógica de execução e recuperação, e não qualificam a autoridade administrativa nativa.

## Resultados do commit de binários

| Validação | Resultado e evidência |
| --- | --- |
| Builds Release independentes | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests. Todos com -warnaserror --no-incremental, zero erros e zero avisos. build-final-*.log |
| A3 original | 1/1. ProgramData false, Program Files true, filho administrativo da raiz false pela guarda geral. a3-auditoria.trx e a3-auditoria-output.log |
| Controles 13A e BusyAndDenied | 11 passaram e 1 ignorado, com token filtrado. O teste ignorado exige opt-in explícito e elevação. controles-final.trx |
| Regressão de segurança, propriedade, execução e localização | 524 passaram de 526, com dois ignorados pelo ambiente (ciclo elevado 13A e symlink). Inclui 33 de localização, nove de transferência de máquina entre volumes e os dois fluxos de integração. A primeira rodada teve 435 aprovados e uma divergência de grafia em TEMP já registrada na Etapa 10. A rodada final usa a grafia canônica do diretório no processo. regressao-13a.trx e regressao-final.trx |
| NebulaFeaturesHarness.Tests | 54/54. nebula-final.trx |
| Grafo | Atualização incremental concluída. 20.600 nós, 66.614 arestas e 544 comunidades. Consulta final encontrou ProgramDataResiduePath e PinProgramData. Aviso preexistente do extrator em MemoryBenchmark.cs e indexação semântica de Markdown fora desta extração. graphify-update.log e graphify-query-final.log |
| Portátil de laboratório | D:\Testes\WinCoreManager-Evidence\post-rc26\13a-correcoes-pos-auditoria\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip. 316 entradas no ZIP, 311 no manifesto. Verificação interna exit 0 e procedência UnsignedCandidate associada a 0aa7cdda72df39f86fdd2e3314e457cd8c2bf406. portable-build.log, provenance.log e smoke-final.log |
| Smoke PT-BR e EN-US | Janela principal de WinCore Manager e navegação Desinstalador/Uninstaller, encerramento por WM_CLOSE exit 0, SQLite quick_check ok e zero processos residuais nas duas cópias descartáveis. O primeiro ensaio encerrou enquanto o SQLite ainda exigia recuperação do journal em modo leitura. O ensaio final aguardou a prontidão em modo leitura antes de fechar e repetiu a leitura após o encerramento. Nenhum binário mudou entre os ensaios. smoke.log e smoke-final.log |

| SHA-256 | Valor |
| --- | --- |
| WinCoreManager.exe | 52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E |
| WinCoreManager.dll | 0C22A8149D287A8D1540DD346A87A6E18B9A037BBFB090827DE4DFC7C806D9E7 |
| ZIP portátil | 64C8A99C095F589C14D5BA0C3D4721DB1CA5AE1C107BB6282A763F59D6195FC0 |

Os worktrees descartáveis, builds no checkout e cópias de smoke foram removidos. O cache temporário VBCSCompiler permaneceu após acesso negado ao remover uma DLL. A evidência cleanup.log registra localização e limpeza.

## Situação dos 17 achados

A severidade e os critérios continuam na matriz aprovada da Etapa 12. A coluna de situação registra o avanço após a aprovação. [Matriz aprovada](post-rc26-etapa12-revisao-independente.md#matriz-dos-17-achados)

| Achado | Grupo | Situação |
| --- | --- | --- |
| E11-A01 | 13A | Implementado. Qualificação elevada e caso vMix pendentes |
| E11-A02 | 13B | Aberto. Verificação após rename, KTM por operação e reconciliação dos dois sentidos. Valores avulsos e ARP preservam requisito de KTM |
| E11-M01 | 13B | Aberto. Estados e contagens parciais em execução, Histórico e Backups |
| E11-M02 | 13C | Aberto. Após 13B, ampliar prova para configurações exclusivas, inclusive folhas vazias e tipadas, e preservar compartilhados e ativos |
| E11-M03 | 13C | Aberto. Investigação e revalidação progressivas e delimitadas |
| E11-B01 | 13B | Aberto. Reconciliar recibos presos sem descartar a última cópia |
| E11-B02 | 13B | Aberto. Controles 0/6801, nome antigo/novo e mudança concorrente distinguidos por fase |
| E11-B03 | 13C | Aberto. Nomes acessíveis por linha e virtualização baseada em medição |
| E11-B04 | 13C | Aberto. Proteger backups pessoais e credenciais, com recuperação preservada |
| E11-B05 | 13B | Aberto. Informar quais remoções perderão sua recuperação |
| E11-I01 | 13B | Controle de leitura preservado. Rota deve lidar com a oscilação de KTM |
| E11-I02 | 13C | Hipótese histórica sob carga mantida. Medir orçamento e revalidação |
| E11-I03 | 14 | Intermitências de WinGet e dispatcher WPF mantidas. Neste grupo não se atribuiu causa nova nem se alterou timeout |
| E11-I04 | 13C/14 | Preservar retenção, estados de prova e guarda de reinstalação |
| E11-I05 | 13A/13B/13C | Invariante aplicado em 13A. Reaplicar nas ampliações do Registro e da investigação |
| E11-I06 | 14 | Preservar série serial e concorrência dirigida |
| E11-I07 | 14 | Build da solução com artefatos dentro do checkout |

**Próxima sessão 13B.** Tratar Registro/KTM e o contrato comum de estados com E11-A02, M01, B01, B02, B05 e I01. Usar GPT 6.2 Sol em Extra High, complexidade alta. Definir fases e invariantes persistentes antes de alterar a mutação, cobrir recibos antigos e novas tentativas e fazer revisão cruzada com Opus 5.5 Extra High. M02 depende desse contrato. A Etapa 14 qualifica o candidato completo em sessão independente.
