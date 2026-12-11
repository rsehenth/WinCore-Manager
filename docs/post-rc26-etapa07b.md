# RC.27 — 07B — Execução e recuperação privilegiadas de máquina

**Estado: implementada tecnicamente, sem qualificação nativa.** A instância elevada já existente do WinCore Manager executa e recupera resíduos de máquina selecionados em Program Files, Program Files (x86), ProgramData e HKLM. A mutação exige um registro de evidência gravado por uma instância elevada no momento da captura pré-desinstalação, em armazenamento acessível somente a SYSTEM e Administradores. Não há serviço residente, auxiliar provisionado, instalador, driver ou exigência de assinatura. A aprovação e a recusa do UAC, o HKLM real, a raiz protegida criada por token elevado e o commit transacional do Registro aguardam a VM isolada. Neste host, o KTM retornou 6801 em HKLM e HKCU, e os testes de Registro, inclusive os da 07A, falharam da mesma forma no commit de partida. A 07A permanece preservada e a 07C permanece parcial. [Etapa 07](post-rc26-etapa07.md)

> Este é o registro da implementação inicial. A complementação implementou quarentena verificável de chaves folha sem KTM, análise elevada de aplicativos já desinstalados e verificação da origem do portátil. Veja os resultados atuais, os limites por classe de operação e o protocolo nativo. [Complementação 07B](post-rc26-etapa07b-complementacao.md)

## Revisão independente da decisão anterior

| Bloqueio apresentado | Avaliação | Classificação |
| --- | --- | --- |
| Origem confiável do código privilegiado | O risco é real: um processo do mesmo usuário que altere a DLL ou o runtime no diretório do portátil executa código como administrador no próximo UAC aceito. Esse risco já existe em todo o produto. `AdministratorRestart` reinicia a interface inteira elevada a partir do mesmo diretório para Configurações, Sensores, Drivers, Inicialização, Privacidade, Manutenção, Desinstalador, Painel, Ajustes e para a própria limpeza de resíduos. Um auxiliar protegido apenas para a 07B não retira essa capacidade do atacante, porque ele pode usar qualquer outra rota elevada. No modelo de token dividido, a Microsoft não trata a elevação como fronteira de segurança. A garantia sobre o código depende do local do portátil: em uma pasta gravável só por administradores, o código elevado é íntegro. | Consequência do modelo de distribuição portátil sem assinatura, anterior à 07B. Exigir uma raiz de confiança exclusiva para a 07B é desproporcional como bloqueio. A 07B não deve ampliar o risco, e por isso não cria canal, serviço ou sessão reutilizável. |
| Prova independente de propriedade | O diagnóstico está correto quanto ao snapshot DPAPI do perfil, que um processo do mesmo usuário pode reescrever. O processo elevado não pode tratá-lo como autoridade. A exigência de um auxiliar provisionado por canal externo não decorre desse problema: a instância elevada lê o ARP de HKLM, gravável só por administradores, e pode registrar a captura em armazenamento que o token padrão não altera. | Requisito legítimo. A solução está na reutilização da instância elevada e do armazenamento protegido existentes. |

A decisão anterior permanece útil como especificação de requisitos: fronteiras, revalidação por objeto, diário protegido, recuperação por ID e protocolo de VM. O auxiliar provisionado deixa de ser pré-requisito. Ele continua sendo a evolução correta se o produto passar a exigir integridade de código independente do local do portátil para todas as rotas elevadas.

### Alternativas avaliadas

| Alternativa | Resultado |
| --- | --- |
| Auxiliar provisionado por canal administrativo, com assinatura | Rejeitada para esta etapa. Exige preparação administrativa, gestão de versões e assinatura. Só traz ganho se todas as rotas elevadas migrarem para ele. |
| Serviço de máquina ou extensão do SensorHost | Rejeitada. Amplia a superfície residente e o canal exposto. O contrato do SensorHost não inclui limpeza. |
| App Control | Rejeitada como requisito. Pressupõe máquina gerenciada. |
| Worker elevado separado com IPC a partir da interface padrão | Rejeitada. Cria um canal novo pelo qual um processo padrão envia pedidos ao código elevado. Teria de autenticar o pedido e o consentimento, sem reduzir o risco do código. |
| Aceitar o snapshot do perfil na instância elevada | Rejeitada. Um processo padrão poderia forjar a associação entre um objeto de máquina e um produto ausente. |
| **Instância elevada existente com evidência registrada em armazenamento só de administradores** | **Adotada.** Reutiliza UAC, transferência de sessão, executor seletivo, diário, mutador transacional, ACLs e política de propriedade. |

## Solução implementada

- **Elevação.** A rota existente reinicia o WinCore Manager com `runas` e uma prova de SID. A prova recusa credenciais de outra conta, e o código 1223 retorna como cancelamento. A recusa mantém a instância padrão e não executa nenhum item. A instância elevada refaz inventário, investigação, política e revisão. O consentimento por item é dado na própria janela elevada, que o UIPI isola da entrada de processos padrão. Nenhum pedido de mutação atravessa a fronteira.
- **Separação por modo.** A instância padrão executa somente itens do perfil, com o diário do usuário. A instância elevada executa somente itens de máquina, com o diário de máquina. Cada modo recusa os itens do outro, na revisão e novamente no executor. A elevação nunca promove um item do perfil e o token padrão nunca altera a máquina. Itens legados continuam bloqueados na rota seletiva elevada.
- **Evidência protegida.** Ao salvar o snapshot pré-desinstalação, a instância elevada grava `Evidence\{id}.evidence` com o SHA-256 do snapshot serializado. O executor elevado só aceita um item de máquina quando o snapshot revisado corresponde exatamente a esse registro. Uma alteração no nome, nas observações ou no ID invalida o vínculo. Um snapshot capturado pela instância padrão serve à investigação, mas não autoriza mutação de máquina. A política de propriedade da Etapa 05 permanece inalterada e continua exigindo identidade NTFS do diretório registrado, metadados de executáveis, ausência verificada e as proteções estruturais.
- **Armazenamento.** A raiz `%ProgramFiles%\WinCoreManager.MachineQuarantine` contém `Evidence` e `Selective`. O WinCore a cria sob demanda com DACL protegida restrita a SYSTEM e Administradores e com proprietário Administradores. Cada uso verifica que a pasta é comum, que o proprietário e todas as ACEs são confiáveis e, por `IsAdministratorControlledChain`, que nenhum ancestral concede escrita, exclusão de filhos ou troca de segurança a outra conta. Program Files foi escolhido porque usuários podem criar pastas em ProgramData antes da sessão elevada. Uma raiz que não atende aos critérios bloqueia a operação.
- **Arquivos e diretórios vazios.** O caminho de execução é o mesmo da 07A e da parte implementada da 07C. A rota reinvestiga cada item, compara a identidade NTFS do objeto e do pai, mantém os ancestrais presos e abre por handle sem compartilhamento de escrita. Bloqueia hard links e reparse points. O backup é uma renomeação sem substituição para o diário de máquina no mesmo volume, com verificação de conteúdo, streams e descritor. A recuperação exige destino ausente, mesmo pai e integridade. Objetos em volume diferente do Program Files são bloqueados.
- **Registro.** O mutador seletivo aceita achados de HKLM com referência estreita, impressão do conteúdo e carimbo. O caminho físico deve ser idêntico ao lógico ou ser a redireção WOW64 de `SOFTWARE` para `SOFTWARE\WOW6432Node`. A mutação abre o caminho físico na visão de 64 bits, de modo que nenhuma das visões pode ser redirecionada para outro objeto. O fluxo mantém transação, handle de guarda, verificação de bytes e tipos nativos, preservação de irmãos, recusa de colisão e bloqueio de recuperação automática após uma interrupção entre o commit e o recibo. As proteções de serviços, MSI, classes e entradas de desinstalação continuam valendo. Entradas ARP órfãs em HKLM permanecem protegidas.
- **Histórico.** Os recibos de máquina ficam no diário protegido. A instância elevada os lista e restaura por ID. A instância padrão não os lê e não os restaura. O Histórico do usuário mantém apenas o registro da operação.

## Fundamentação de segurança

| Ameaça | Controle |
| --- | --- |
| Processo padrão do mesmo usuário forja a propriedade | A evidência fica em pasta só de administradores. O snapshot do perfil sem esse registro não libera itens de máquina. |
| Alteração de recibos ou backups para restaurar conteúdo arbitrário em Program Files | O diário fica em pasta só de administradores, com cadeia validada. O payload é verificado por integridade sob handle que nega escrita antes da renomeação. O destino vem do recibo protegido e passa pela regra de escopo. |
| Pasta criada antecipadamente ou junction no armazenamento | A rota exige proprietário e ACEs confiáveis em cada ancestral, pastas comuns e handles presos. Qualquer desvio bloqueia. |
| Troca do objeto após a revisão | Identidade NTFS, carimbo e impressão do Registro são verificados imediatamente antes da mutação. A operação abre por handle e usa renomeação sem substituição. |
| Ampliação de escopo | O acesso a máquina se limita às raízes de Program Files, Program Files (x86), ProgramData e HKLM, com as proteções estruturais existentes. As raízes, o Windows, os itens compartilhados, ambíguos ou ativos e as ramificações críticas continuam bloqueados. |
| Pedido alterado por processo padrão | Não existe canal de pedido. O argumento da transferência é apenas uma dica e a instância elevada refaz toda a análise. |
| Credenciais de outra conta | A prova de SID recusa a transferência. Com o Administrator Protection, o token elevado usa outro SID e a rota falha fechada. |
| DLL ou runtime substituídos no diretório do portátil | **Não coberto.** O risco é anterior à 07B e vale para todas as rotas elevadas. Recomenda-se manter o portátil em pasta gravável só por administradores quando usar recursos elevados. |

## Impacto sobre a distribuição portátil

O pacote não ganhou componentes novos e não houve mudança no modelo de distribuição. O primeiro uso elevado da rota cria `C:\Program Files\WinCoreManager.MachineQuarantine`, que guarda evidências por 7 dias e backups de máquina até a recuperação. A remoção dessa pasta cabe a um administrador. Para remover resíduos de máquina, o programa precisa ser desinstalado pela instância elevada. Assim, um único UAC cobre a desinstalação, a captura da evidência e a limpeza. O caso de referência do vMix é coberto em uma nova desinstalação por essa rota. A desinstalação anterior, feita pela instância padrão, não deixou evidência protegida, e esses resíduos permanecem bloqueados.

## Arquivos modificados

| Área | Arquivos |
| --- | --- |
| Evidência e armazenamento | `MachineResidueEvidence.cs` (novo), `SelectiveResidueJournal.cs`, `ResidueProgramData.cs`, `ResidueSafety.cs`, `ResidueIdentitySnapshot.cs`, `App.xaml.cs` |
| Execução e Registro | `SelectiveResidueExecution.cs`, `ResidueRegistryMutation.cs`, `ResidueRegistryMutation.Selective.cs`, `ResidueScanViewModel.cs` |
| Recursos | `Strings.resx`, `Strings.en-US.resx` |
| Testes | `Rc27SelectiveExecutionTests.Machine.cs` (novo), `Rc27SelectiveExecutionTests.cs` (classe parcial) |

## Resultados desta sessão

| Verificação | Resultado e evidência |
| --- | --- |
| Testes direcionados | **65/70.** `LocalizationTests` e `Rc27SelectiveExecutionTests`, incluindo 15 casos novos da 07B. Os casos cobrem execução e recuperação em Program Files e ProgramData com canário e colisão, ausência de evidência, recusa cruzada entre modos e diários, recusa de armazenamento controlado pelo usuário, vínculo exato da evidência e gravação pelo armazenamento de snapshots. Também cobrem mapeamento de visões em sete casos, valor e folha de HKLM redirecionados em hive de aplicação e interrupção após o commit. As 5 falhas são os 3 casos de Registro da 07A e os 2 de HKLM, todos interrompidos por 6801 ao iniciar a transação. `directed.trx` |
| Regressão qualificada | **649/654 na matriz principal** de 34 classes e **15/15 WPF**. TEMP em D: e segundo volume em C: (`topology.log`), coleções serializadas, zero ignorados. As 5 falhas são as mesmas transações de Registro. `qualified-main.trx`, `qualified-wpf.trx` |
| Controle de não regressão | O commit de partida `38dabdc`, recompilado à parte, falha nos mesmos 3 casos de Registro da 07A com a mesma mensagem. `ktm-baseline-38dabdc.trx` |
| Sonda do KTM | `RegOpenKeyTransactedW` somente leitura retornou **6801** em `HKLM\SOFTWARE` e `HKCU\Software`, com token padrão. Nenhuma configuração do host foi alterada. `ktm-probe.log` |
| Controles complementares | **36/36** em ACL de imagens, cancelamento e PID do canal, propriedade e investigação do Registro. `machine-safeguards.trx` |
| Nebula e builds | **54/54** em Nebula. As quatro builds independentes de `WinCoreManager.sln`, `VisualHarness`, `PortableReleaseVerifier` e `NebulaFeaturesHarness.Tests` usaram SDK 10.0.404, `-c Release -warnaserror --no-incremental -m:2` e artefatos separados, com 0 avisos e 0 erros. `solution.log`, `visual.log`, `verifier.log`, `nebula.log`, `nebula-tests.trx` |
| Portátil e smoke | Pacote gerado por `New-PortableRelease.ps1` a partir de `9e98024`. `Test-ReleaseChecksums.ps1` confirmou o candidato sem assinatura. Foram verificadas 311 entradas de manifesto. PT-BR e EN-US abriram em 1280 × 820, com navegação localizada, `WM_CLOSE` com código 0, SQLite `quick_check = ok` e zero processos residuais. `package.log`, `provenance.log`, `layout-qualified.log`, `smoke-qualified.log`, `sha256-qualified.txt` |
| Graphify | 20.057 nós, 64.274 arestas e 579 comunidades. A consulta localiza `MachineResidueEvidence`, o diário e o executor na mesma comunidade. O extrator mantém o aviso preexistente em `MemoryBenchmark.cs`. `graphify-update.log`, `graphify-query.log` |

### Classificação das limitações

| Tipo | Itens |
| --- | --- |
| Implementação | Nenhuma pendência conhecida no escopo da 07B. A política não foi ampliada. |
| Arquitetura | A integridade do código elevado depende do local do portátil, como em todas as rotas elevadas existentes. Resíduos de desinstalações feitas na instância padrão não têm evidência protegida. |
| Ambiente de testes | Host com token padrão e KTM inativo (6801). As provas positivas de máquina usam seams de teste para o proprietário da pasta e uma hive de aplicação no lugar do HKLM. |
| Homologação | UAC, HKLM real, Program Files real com ACL administrativa e raiz protegida criada por token elevado dependem da VM isolada e do proprietário. |

## Cenários nativos

**Validados com token padrão neste host.** A lógica elevada de arquivos foi executada de ponta a ponta sobre fixtures descartáveis. Foram validados a recusa da raiz controlada pelo usuário, o vínculo criptográfico da evidência, a separação dos modos, a geração e verificação do portátil e o smoke nos dois idiomas.

**Não validados.** Aceite e recusa do UAC com a nova rota. Criação da raiz em Program Files com proprietário Administradores. Mutação e recuperação no HKLM real e em Program Files real. Commit transacional do Registro, que retornou 6801 neste host. Administrator Protection. Desinstalação real seguida de limpeza.

## Qualificação nativa pendente

O ambiente exigido é Windows x64 isolado, com NTFS, sessão interativa, UAC em configuração padrão, administrador de token dividido e uma conta padrão com credenciais de laboratório. O KTM deve estar ativo, com `RegOpenKeyTransactedW` retornando 0 em HKLM. Use somente fixtures criadas para o teste, a partir de snapshot limpo, e restaure a VM ao final.

| Cenário | Critério e evidência |
| --- | --- |
| Instalação de fixture | Instalador MSI ou NSIS próprio, por máquina, que cria pasta em Program Files (x86), dados em ProgramData, chave em `HKLM\SOFTWARE\WOW6432Node\<Fixture>` e canários de outro produto. |
| UAC aceito e recusado | Na instância padrão, a recusa mantém a janela e todos os objetos. A prova de SID recusa credenciais de outra conta. |
| Desinstalação elevada e evidência | A partir da instância elevada, desinstalar e confirmar `Evidence\{id}.evidence`, o proprietário Administradores e a DACL protegida de `%ProgramFiles%\WinCoreManager.MachineQuarantine` e dos filhos. |
| Execução e recuperação | Remover arquivos, diretório vazio, valor e folha de HKLM pela revisão. Comparar hashes, streams, descritores, tipos, visões e canários. Restaurar por ID e confirmar a recusa com destino ocupado. |
| Adulteração | Com token padrão, tentar ler e gravar na raiz de máquina, criar previamente a raiz com outra ACL, alterar payload como administrador e reutilizar snapshot da instância padrão. Todos devem bloquear. |
| Interrupções | Encerrar o processo após o backup, após a renomeação e após o commit do Registro, reabrir e confirmar estados inconclusivos sem restauração automática. |

## Artefato de referência

Versão `1.0.0-rc.26`, branch `feature/post-rc26-improvements`, worktree `post-rc26`. Commit dos binários `9e98024dd0c882cba7e819afee8a31e4b7393999`. Commit de partida `38dabdcc0de39d8f4c4857a3aef2598de12e3ce8`. [Portátil](<D:/Testes/WinCoreManager-Evidence/post-rc26/07b-opus55-765245560195/portable-win-x64-final/WinCoreManager.exe>)

| Arquivo | SHA-256 |
| --- | --- |
| `WinCoreManager.exe` | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| `WinCoreManager.dll` | `8F65C42385E3F678BEDA5DD0EDAA2B05868F169AF510C5FCFBB9E87D5740A5BF` |
| `WinCoreManager-1.0.0-rc.26-win-x64-portable.zip` | `661CBDC3852564EC47DED47A785606DA8C3A5C91B61F88570591BCB8E9341CE8` |

As evidências estão em `D:\Testes\WinCoreManager-Evidence\post-rc26\07b-opus55-765245560195`. A análise arquitetural anterior está em `D:\Testes\WinCoreManager-Evidence\post-rc26\07b-arquitetura-01a26542`, e as áreas temporárias preservadas das sessões anteriores não foram tocadas. Modelo Claude Opus 5.5, raciocínio máximo disponível, complexidade 10/10. O ID da sessão não fica exposto ao agente. O diretório de trabalho da sessão usa o identificador `765245560195`.
