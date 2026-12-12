# RC.27 — Etapa 17 — Preparação da publicação

**Estado da distribuição.** RC.27 é um pré-lançamento. O [PR #30](https://github.com/rsehenth/WinCore-Manager/pull/30) registra a integração e os controles oficiais. A assinatura e a publicação pertencem ao proprietário.

## Decisão e escopo

O proprietário aprovou a homologação manual da Etapa 16 e autorizou a preparação de `1.0.0-rc.27` como pré-lançamento. A assinatura ECDSA P-256 e a publicação da GitHub Release pertencem ao proprietário.

- Branch `feature/post-rc26-improvements`. Worktree `D:\Testes\Worktrees\WinCoreManager\post-rc26`.
- HEAD aprovado na Etapa 16: `c7c036944a6f1270c5d47565a7db3b8aa8ec77a4`. Commit dos binários homologados: `b890f35ebf29f8e1a42f097803bf3fdcb8e4029f`.
- A [Etapa 15B](post-rc26-etapa15b-verificacao-final.md) registrou 3.647 testes aprovados, nove ignorados e zero falhas pendentes, Nebula 54/54, quatro builds Release, procedência e manifesto verificados, smoke PT-BR e EN-US, SQLite íntegro e zero processos residuais.
- O aceite do proprietário cobre a homologação da Etapa 16. A matriz técnica da 15B continua sendo a referência para os cenários de qualificação nativa que carecem de evidência individual registrada, incluindo variantes de KTM, SACL com privilégio de auditoria, operações administrativas em HKLM e ProgramData, Administrator Protection, volumes, links, armazenamento e descarte.

## Conteúdo da RC.27

- A [versão central](../Directory.Build.props) alimenta os metadados do produto, as informações exibidas, o atualizador e o empacotador. SensorHost e SensorSetup mantêm o versionamento próprio de protocolo.
- Os READMEs [EN-US](../README.md) e [PT-BR](README.pt-BR.md) documentam o estágio da versão, a evolução do Desinstalador Avançado, as funções da Etapa 14, a validação em outras máquinas e o processo de desenvolvimento. A galeria continua a mostrar as imagens da RC.26.
- As [notas bilíngues](releases/v1.0.0-rc.27.md) seguem o formato do menu oficial. O [changelog](../CHANGELOG.md), o [licenciamento](LICENSING.md) e a [documentação P-256](UPDATER-P256.md) acompanham a versão.
- Os controles do Registro mantêm a preservação das chaves quando KTM está indisponível e o backup verificável de chaves elegíveis. Os guardas de fonte, importações e binários continuam proibindo as APIs de renomeação de chaves. A proteção da assinatura portátil, a âncora de confiança e o fluxo de Authenticode foram preservados.

## Evidências de preparação

Os logs da Etapa 17 ficam em `D:\Testes\WinCoreManager-Evidence\post-rc26\17-preparacao-publicacao`. A validação local do candidato usou o commit `3370587f179e3d338a7333b9714b14488b5c4ed3`. Os ajustes finais de texto preservam os insumos de compilação.

| Controle | Resultado local |
| --- | --- |
| Builds Release | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests com `-warnaserror --no-incremental`, em saídas independentes. Zero avisos e erros. |
| Suíte protegida | 3.647 aprovados, 9 ignorados, zero falhas. Sessão padrão, com E/S de disco real desabilitada. |
| Nebula e guardas do Registro | Nebula 54/54. Guardas do Registro 15/15 no snapshot com as fontes. O verificador também inspecionou 273 binários do pacote. |
| Pacote e procedência | Portátil e ZIP de fontes verificados em modo UnsignedCandidate, com versão, commit, SHA-256 e manifesto de 311 entradas. |
| Smoke PT-BR e EN-US | Navegação localizada, SQLite inicializado antes do fechamento, `integrity_check=ok` e saída 0, com zero processos residuais nos dois idiomas. |
| Automação | Fixtures de checkout, identidade de CI e tag, notas e menu aprovadas. |
| Documentação e Graphify | Notas validadas do blob Git, links locais conferidos, 54 screenshots preservadas e grafo atualizado. |

A primeira sonda de smoke leu o SQLite durante sua inicialização. Houve um journal de rollback em EN-US, recuperável em cópia de laboratório. O reteste nos dois idiomas aguardou a inicialização sem abrir a base e conferiu a integridade após o encerramento. Os logs preservam as tentativas. Os pacotes locais de verificação pertencem ao canal Candidate.

## Causa das falhas iniciais e correção do CI

Os [runs originais da branch](https://github.com/rsehenth/WinCore-Manager/actions/runs/48982489720) e [do PR](https://github.com/rsehenth/WinCore-Manager/actions/runs/48982491728) reportaram os mesmos 57 casos, com 3.572 aprovados e 27 ignorados em cada execução. Os logs integrais e a relação nominal por caso e parâmetros estão em `ci-branch-full.log`, `ci-pr-full.log` e `ci-original-failures.tsv`, no diretório de evidências.

| Casos | Causa |
| --- | --- |
| 1 | A fixture do lançador nativo esperava uso de Shell mesmo elevada. Agora verifica os dois contextos com o ponto de injeção existente e mantém a imagem absoluta, a lista de permissões e os argumentos vazios. |
| 9 | A verificação de ACL exige um token padrão. O processo elevado do runner falhava ao obtê-lo. O Windows reportou acesso negado em `OpenStandardToken`. |
| 14 | As proteções do inventário, dos recibos e do descarte de backups do usuário se aplicavam ao contexto elevado. As fixtures preparavam armazenamento de usuário. |
| 4 | As fixtures de diário, quarentena e recuperação de arquivos exercitavam o escopo do usuário, mas a identidade efetiva selecionava o escopo de máquina. |
| 29 | As fixtures de investigação e execução seletiva esperavam operações em HKCU. O contexto elevado recusava a rota de usuário, inclusive antes dos pontos de simulação de falha do KTM. |

A estação aprovada usa Windows 11 build 26300 em sessão padrão, com perfil e HKCU carregados para seu SID e temporários na unidade do perfil. Os logs originais registram Windows Server 2025, conta `runneradmin` e token privilegiado. A leitura dirigida na estação retornou KTM 0 para Software em HKCU e HKLM. A suíte cobre também visões isoladas de 32 e 64 bits e indisponibilidade simulada de KTM. Os logs originais não continham o SID, o estado do hive do usuário nem a saída do teste de KTM bem-sucedido.

A suíte integral do workflow usa uma conta local padrão descartável, valida seu SID, perfil e hive, e grava dados e resultados no perfil dessa conta. O processo herda o perfil da conta de teste. A permissão adicional no checkout é de leitura e execução. O VSTest recebe diretamente o assembly compilado da suíte. Essa execução evita depender do cache NuGet do perfil privilegiado e exige um TRX com testes executados. A primeira tentativa pela solução encerrou sem executar casos e foi descartada. O job também verifica o lançador, a fronteira de elevação do Explorer, os guardas do Registro e a sondagem somente leitura de KTM no contexto elevado. E/S real de disco e fixtures nativas administrativas opt-in ficam desabilitadas. A execução preserva os códigos de saída e as asserções existentes do produto. O teste dirigido local, com as duas variantes do lançador, passou 74/74.

O [PR #30](https://github.com/rsehenth/WinCore-Manager/pull/30) contém os checks da branch e do PR e identifica o commit integrado. O CI oficial da `main` precisa estar aprovado antes da tag. A [referência oficial](https://github.com/rsehenth/WinCore-Manager/tree/v1.0.0-rc.27) identifica o commit a usar na automação quando a tag estiver disponível. A verificação da identidade do commit, da árvore, da tag e dos pacotes fica no diretório de evidências.

## Preparação, assinatura e publicação pelo proprietário

Use estas instruções com o commit definitivo de `main` e a tag oficial validados. Abra o menu em uma sessão padrão do Windows, sem elevação:

```powershell
& 'D:\Testes\Projects\WinCore-Manager-release-automation\Release-WinCore.cmd'
```

1. Use **1 — Preparar release** no checkout oficial `main`. Se o menu mostrar o checkout atrasado, confirme o SHA oficial associado à tag e digite `ATUALIZAR`. Se o menu pedir reinício após atualizar scripts, reabra o comando.
2. Confira a versão `1.0.0-rc.27`, a tag `v1.0.0-rc.27` e o commit validado. Use a pasta nova `D:\Testes\Projects\WinCore-Manager-release-automation\artifacts\release-1.0.0-rc.27`, que é o padrão do menu.
3. Informe o caminho absoluto do SPKI público aprovado, o SHA-256 confirmado no registro de custódia e o caminho absoluto do assinador P-256 provisionado. Quando solicitado, informe o caminho da chave PKCS#8 criptografada, fora do checkout e do staging. Digite a frase secreta diretamente no assinador.
4. Confira a verificação do portátil, do ZIP de fontes, da assinatura destacada e do `SHA256SUMS.txt`. O menu verifica também a assinatura do manifesto, a recuperação e o smoke. Para retomar a validação de um conjunto completo, use a opção 1, informe a mesma pasta e digite `VALIDAR`.
5. Use **2 — Publicar release** após conferir os quatro artefatos e os respectivos hashes. No campo de confirmação do publicador, informe `v1.0.0-rc.27 <SHA completo validado da main>`, na mesma linha. O sufixo `-rc.27` mantém a publicação como pre-release. O menu cria e verifica um rascunho antes da publicação.

O [procedimento da automação oficial](RELEASE-MENU.md) contém os detalhes dos parâmetros e da retomada. A preparação oficial dos artefatos, a assinatura e a publicação ficam com o proprietário.
