# Automação oficial de releases

## Padrão editorial obrigatório

A partir da primeira release posterior à 1.1.0 Stable, inclusive pré-lançamentos, escreva as novas entradas de `CHANGELOG.md` e as notas publicadas no GitHub exclusivamente em inglês EN-US. Não repita o conteúdo em português ou espanhol. O aplicativo, o site oficial e a documentação existente continuam com suporte trilíngue. Não reescreva o changelog histórico nem edite a release pública 1.1.0.

Copie [o template de release](releases/RELEASE-TEMPLATE.md) para `docs/releases/v<versão>.md`. Nas notas e no novo conteúdo do changelog, use apenas as seções aplicáveis, nesta ordem: `What's New`, `Improvements`, `Bug Fixes`, `Security` e `Downloads`. Omita as seções vazias. Não use uma seção `Limitations`, `Known Limitations` ou equivalente nas notas.

Antes de aprovar o commit, confirme que o texto é profissional, claro, acessível e objetivo, sem repetição, promoção exagerada ou detalhes técnicos excessivos. Confira cada afirmação e anuncie apenas recursos disponíveis. Mantenha informações permanentes sobre compatibilidade, requisitos, assinatura digital, permissões e funcionamento dos Sensores Avançados na documentação técnica e no FAQ. Preserve nas notas os avisos de segurança, incompatibilidades relevantes e instruções essenciais de migração necessários para uma instalação ou atualização segura.

O menu publica o arquivo de notas do commit aprovado. Se `tools/Publish-GitHubRelease.ps1` for executado diretamente, forneça obrigatoriamente `-NotesFile` com as notas revisadas que correspondam ao commit aprovado. Sem esse parâmetro, o script usa `--generate-notes`; esse fallback não atende ao padrão e não deve ser usado. A verificação editorial é manual: o script não valida idioma, seções nem veracidade.

**Pendência de compatibilidade:** o gate desta branch ainda exige seções bilíngues nas notas. Ajuste e valide o gate antes de preparar uma release sob este padrão; não contorne a verificação.

Abra `Release-WinCore.cmd` com duplo clique, em uma sessão do Windows sem elevação. Use um checkout dedicado, limpo e na branch `main`. O commit deve trazer a nova versão em `Directory.Build.props` e ter CI aprovado. Antes de assinar, inclua as notas oficiais em `docs/releases/v<versão>.md` no mesmo commit. O título deve ser exatamente `# WinCore Manager v<versão>`, seguido pelo conteúdo em Markdown, em UTF-8 válido e com a seção `## English` antes da seção em português.

1. Escolha **Preparar release** e informe uma pasta nova. O padrão é `artifacts/release-<versão>` no checkout. Antes de pedir a pasta, o menu valida o repositório, a origem oficial, a branch `main`, o working tree e o commit disponível. Se o checkout estiver atrasado em relação ao `main` oficial, ele mostra o commit atual e o commit oficial e pede que você digite `ATUALIZAR`. A atualização usa apenas `git fetch` e fast-forward, nunca reset, clean, rebase, force push ou troca de origem. Um checkout divergente, sujo, em outra branch ou com origem incompatível é interrompido com instruções. Se a atualização alterar os scripts do próprio Release Automation, feche a janela e abra `Release-WinCore.cmd` novamente antes de continuar. Depois da validação do checkout, o menu confere o CI do commit exato e as notas oficiais lidas do commit aprovado, não apenas da cópia do working tree. Notas ausentes, vazias, com título sem o prefixo `v`, fora de UTF-8 ou em ordem bilíngue incorreta interrompem a preparação antes da compilação e da assinatura. Em seguida, informe o arquivo SPKI público, o SHA-256 confirmado pelo registro de custódia e o executável P-256 provisionado. O menu verifica o SDK de `global.json`, o runtime do SensorHost, os componentes C++ e o Windows SDK; o empacotador restaura as dependências dos projetos.
2. Digite o caminho absoluto da chave PKCS#8 criptografada quando o menu pedir. A entrada fica oculta. Mantenha a chave fora do checkout e do staging. Digite a frase secreta diretamente no assinador a cada solicitação.
3. Confira a versão, a tag, o SHA do commit, os oito hashes e a pasta exibida. O conjunto inclui o instalador EXE, o ZIP portátil, o ZIP do código-fonte, o manifesto de distribuição, `SHA256SUMS.txt` e as três assinaturas ECDSA P-256. O empacotador recompila o EXE usando a extração do ZIP e exige SHA-256 idêntico. Use Inno Setup 7.1.1 x64 fixado em `WINCORE_INNO_COMPILER`. O menu verifica assinaturas, procedência, integridade e recuperação e executa o smoke da cópia extraída.
4. Escolha **Publicar release** após a validação. A opção 2 exige o mesmo commit aprovado e os mesmos artefatos. A tag `v<versão>` deve existir localmente e no GitHub e apontar para o commit aprovado. O publicador repete a verificação da paridade e pede a tag e o SHA completos. Os oito arquivos e as notas aprovadas são enviados para um rascunho privado. Antes de torná-lo público, o publicador verifica quantidade, nomes, tamanhos, SHA-256 remoto, CI e identidade da tag. **Sair** fecha o menu.

Use caminhos absolutos em disco local. Se escolher staging dentro do checkout, use uma pasta ignorada pelo Git. Para retomar, escolha **Preparar release**, indique a pasta existente e digite `VALIDAR`. Os oito artefatos passam pela verificação de assinaturas, hashes e procedência, além do smoke. O menu retoma sem solicitar o caminho da chave privada. Se a pasta estiver incompleta, preserve-a e use outra para reconstruir. Em caso de falha no smoke, o menu exibe o caminho da cópia de inspeção.

Se as notas estiverem ausentes ou incompatíveis, a preparação de uma pasta nova é interrompida antes da assinatura, e a opção 2 recusa a publicação preservando os artefatos. Corrigir as notas cria outro SHA. Inclua a correção em um novo commit oficial, aguarde o CI e prepare os artefatos em outra pasta.

O publicador oficial mantém o parâmetro `-NotesFile` para um arquivo externo explicitamente autorizado. Ele não substitui o Release Gate, a identidade da tag e dos artefatos, a verificação criptográfica nem a aprovação final do proprietário.

As consultas de estado ao GitHub têm até três tentativas em falhas transitórias selecionadas. Criação, upload e promoção são tentados uma vez. Uma release ou um rascunho preexistente para a mesma tag impede nova criação. Se a tentativa falhar, confira a tag, os arquivos e o estado remoto antes de tentar de novo. Mantenha privado qualquer rascunho incompleto.

[Procedimento de custódia e publicação](UPDATER-P256.md)

## Verificações da release de segurança 1.0.2

A preparação verifica o runtime e as dependências dos artefatos finais, incluindo a consulta aos avisos de segurança. A publicação oficial repete o gate no conjunto assinado, antes de criar um rascunho no GitHub.

Antes de publicar, confirme a verificação das assinaturas de produção e o resultado do gate. Analise no VirusTotal os hashes do instalador e dos binários oficiais assinados. Para a divulgação, use as instruções da [release 1.0.2](releases/v1.0.2.md) sobre a migração portátil obrigatória para uma pasta nova e o runtime compartilhado x64 do SensorHost.
