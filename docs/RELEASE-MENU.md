# Automação oficial de releases

Abra `Release-WinCore.cmd` com duplo clique, em uma sessão do Windows sem elevação. Use um checkout dedicado, limpo e já sincronizado com o `main` oficial. O commit deve trazer a nova versão em `Directory.Build.props` e ter CI aprovado. Antes de assinar, inclua as notas oficiais em `docs/releases/v<versão>.md` no mesmo commit. Use o título `# WinCore Manager v<versão>` seguido pelo conteúdo em Markdown.

1. Escolha **Preparar release** e informe uma pasta nova. O padrão é `artifacts/release-<versão>` no checkout. Informe o arquivo SPKI público, o SHA-256 confirmado pelo registro de custódia e o executável P-256 provisionado. O menu verifica o SDK de `global.json`, o runtime do SensorHost, os componentes C++ e o Windows SDK. O empacotador restaura as dependências dos projetos.
2. Digite o caminho absoluto da chave PKCS#8 criptografada quando o menu pedir. A entrada fica oculta. Mantenha a chave fora do checkout e do staging. Digite a frase secreta diretamente no assinador a cada solicitação.
3. Confira a versão, o SHA do commit, os quatro hashes e a pasta exibida. O verificador confere a origem do ZIP de código-fonte, as assinaturas P-256 do ZIP e do manifesto, a integridade dos binários e a recuperação. O menu executa o smoke da cópia extraída.
4. Escolha **Publicar release** após a validação. O menu lê as notas diretamente do commit aprovado e as envia com o rascunho. A tag `v<versão>` já deve existir localmente e no GitHub e apontar para o commit aprovado. O publicador pede que você digite a tag e o SHA completos. Ele envia os quatro arquivos para um rascunho e repete os gates antes de torná-lo público. **Sair** fecha o menu.

Use caminhos absolutos em disco local. Se escolher staging dentro do checkout, use uma pasta ignorada pelo Git. Para retomar, escolha **Preparar release**, indique a pasta existente e digite `VALIDAR`. Os quatro artefatos passam pelos mesmos verificadores e pelo smoke, sem solicitar o caminho da chave privada. Se a pasta estiver incompleta, preserve-a e use outra para reconstruir. Em caso de falha no smoke, o menu exibe o caminho da cópia de inspeção.

Se as notas estiverem ausentes ou incompatíveis, a opção 2 interrompe a publicação e preserva os quatro artefatos. Corrigir notas cria outro SHA. Aguarde o CI desse commit e prepare os novos artefatos em outra pasta.

Se uma tentativa de publicação deixar um rascunho, mantenha-o privado e confira a causa, a tag e os arquivos no GitHub. O publicador cria um rascunho novo em cada tentativa. Depois de corrigir a causa e autorizar a remoção do rascunho incompleto, valide a pasta existente e tente publicar novamente pelo menu.

[Procedimento de custódia e publicação](UPDATER-P256.md)
