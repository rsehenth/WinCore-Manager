# RC.27 — Etapa 17 — Preparação da publicação

**Estado em 12/12/2026.** A validação local passou. A integração está bloqueada pelas falhas do CI oficial no Windows. O PR permanece aberto e a tag oficial está pendente.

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

## Bloqueio no CI oficial

- [PR #30](https://github.com/rsehenth/WinCore-Manager/pull/30) aberto para `main`. A branch remota aponta para `b10ef260a51eb82a61cef5df4ab0cc3d0bac0dbd`. A árvore de integração de teste do PR é idêntica à da branch, `8d771363daccee09e3f86d244ff41ec3b90dcf61`.
- [CI da branch](https://github.com/rsehenth/WinCore-Manager/actions/runs/48982489720) e [CI do PR](https://github.com/rsehenth/WinCore-Manager/actions/runs/48982491728) aprovaram builds, empacotamento, verificação do candidato e fixtures da automação. Ambas as suítes terminaram com 57 falhas, 3.572 aprovados e 27 ignorados.
- O runner oficial registrou `IsPrivilegedProcess=True`. As falhas incluem fixtures que esperam a operação padrão em HKCU, inventário de backups de usuário, a chamada de ferramenta nativa em contexto padrão e verificações de ACL sem token padrão acessível. O CI deve ser requalificado com as permissões esperadas pela suíte e as garantias de cobertura preservadas. A aprovação local em sessão padrão permanece registrada.
- `main` permanece em `f3f692d89d6aaae8b6ccb7db1ee8de22d169dbbd`, da RC.26. A integração e o CI de `main` para a RC.27 estão pendentes. A tag `v1.0.0-rc.27` está ausente local e remotamente. A GitHub Release da RC.27 está ausente.
- O checkout dedicado da automação permanece limpo na RC.26. O preflight público confirmou que a versão RC.27 é elegível como pré-lançamento e que a estação dispõe do SDK, do runtime e das ferramentas C++ necessárias. O checkout oficial só pode preparar a distribuição após a integração, o CI de `main` e a tag.

## Preparação, assinatura e publicação pelo proprietário

Use estas instruções após a resolução do bloqueio, com o commit definitivo de `main` e a tag oficial validados. Abra o menu em uma sessão padrão do Windows, sem elevação:

```powershell
& 'D:\Testes\Projects\WinCore-Manager-release-automation\Release-WinCore.cmd'
```

1. Use **1 — Preparar release** no checkout oficial `main`. Se o menu mostrar o checkout atrasado, confirme o SHA oficial associado à tag e digite `ATUALIZAR`. Se o menu pedir reinício após atualizar scripts, reabra o comando.
2. Confira a versão `1.0.0-rc.27`, a tag `v1.0.0-rc.27` e o commit validado. Use a pasta nova `D:\Testes\Projects\WinCore-Manager-release-automation\artifacts\release-1.0.0-rc.27`, que é o padrão do menu.
3. Informe o caminho absoluto do SPKI público aprovado, o SHA-256 confirmado no registro de custódia e o caminho absoluto do assinador P-256 provisionado. Quando solicitado, informe o caminho da chave PKCS#8 criptografada, fora do checkout e do staging. Digite a frase secreta diretamente no assinador.
4. Confira a verificação do portátil, do ZIP de fontes, da assinatura destacada e do `SHA256SUMS.txt`. O menu verifica também a assinatura do manifesto, a recuperação e o smoke. Para retomar a validação de um conjunto completo, use a opção 1, informe a mesma pasta e digite `VALIDAR`.
5. Use **2 — Publicar release** após conferir os quatro artefatos e os respectivos hashes. No campo de confirmação do publicador, informe `v1.0.0-rc.27 <SHA completo validado da main>`, na mesma linha. O sufixo `-rc.27` mantém a publicação como pre-release. O menu cria e verifica um rascunho antes da publicação.

O [procedimento da automação oficial](RELEASE-MENU.md) contém os detalhes dos parâmetros e da retomada. A preparação oficial dos artefatos, a assinatura e a publicação aguardam a liberação do CI e da tag.
