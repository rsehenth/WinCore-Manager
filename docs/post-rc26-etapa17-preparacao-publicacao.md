# RC.27 — Etapa 17 — Preparação da publicação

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
| Nebula e guardas do Registro | Nebula 54/54. Guardas do Registro 15/15 no snapshot com as fontes. O verificador também inspecionou 273 binários do pacote. |
| Pacote e procedência | Portátil e ZIP de fontes verificados em modo UnsignedCandidate, com versão, commit, SHA-256 e manifesto de 311 entradas. |
| Smoke PT-BR e EN-US | Navegação localizada, SQLite inicializado antes do fechamento, `integrity_check=ok` e saída 0, com zero processos residuais nos dois idiomas. |
| Automação | Fixtures de checkout, identidade de CI e tag, notas e menu aprovadas. |
| Documentação e Graphify | Notas validadas do blob Git, links locais conferidos, 54 screenshots preservadas e grafo atualizado. |

A primeira sonda de smoke leu o SQLite durante sua inicialização. Houve um journal de rollback em EN-US, recuperável em cópia de laboratório. O reteste nos dois idiomas aguardou a inicialização sem abrir a base e conferiu a integridade após o encerramento. Os logs preservam as tentativas. Os pacotes locais de verificação pertencem ao canal Candidate.

O [PR da branch](https://github.com/rsehenth/WinCore-Manager/pulls?q=is%3Apr+head%3Afeature%2Fpost-rc26-improvements) e as execuções de CI da branch, do PR e de `main` registram a integração. A [tag oficial v1.0.0-rc.27](https://github.com/rsehenth/WinCore-Manager/tree/v1.0.0-rc.27) identifica o commit definitivo validado em `main`. A árvore do PR, a árvore integrada, a tag anotada local e a referência remota precisam corresponder. A assinatura e a publicação da distribuição são verificadas no menu pelo proprietário.

## Preparação, assinatura e publicação pelo proprietário

Abra em uma sessão padrão do Windows, sem elevação:

```powershell
& 'D:\Testes\Projects\WinCore-Manager-release-automation\Release-WinCore.cmd'
```

1. Use **1 — Preparar release** no checkout oficial `main`. Se o menu mostrar o checkout atrasado, confirme o SHA oficial associado à tag e digite `ATUALIZAR`. Se o menu pedir reinício após atualizar scripts, reabra o comando.
2. Confira a versão `1.0.0-rc.27`, a tag `v1.0.0-rc.27` e o commit validado. Use a pasta nova `D:\Testes\Projects\WinCore-Manager-release-automation\artifacts\release-1.0.0-rc.27`, que é o padrão do menu.
3. Informe o caminho absoluto do SPKI público aprovado, o SHA-256 confirmado no registro de custódia e o caminho absoluto do assinador P-256 provisionado. Quando solicitado, informe o caminho da chave PKCS#8 criptografada, fora do checkout e do staging. Digite a frase secreta diretamente no assinador.
4. Confira a verificação do portátil, do ZIP de fontes, da assinatura destacada e do `SHA256SUMS.txt`. O menu verifica também a assinatura do manifesto, a recuperação e o smoke. Para retomar a validação de um conjunto completo, use a opção 1, informe a mesma pasta e digite `VALIDAR`.
5. Use **2 — Publicar release** após conferir os quatro artefatos e os respectivos hashes. O publicador pede a tag e o SHA completos. O sufixo `-rc.27` mantém a publicação como pre-release. O menu cria e verifica um rascunho antes da publicação.

O [procedimento da automação oficial](RELEASE-MENU.md) contém os detalhes dos parâmetros e da retomada. A RC.27 aguarda a preparação dos artefatos assinados e a publicação pelo proprietário.
