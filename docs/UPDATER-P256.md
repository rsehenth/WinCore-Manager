# Updater portátil P-256

## Estado em `1.0.0-rc.27` e `1.0.0-rc.26`

O atualizador autenticado não mudou nesta versão. Permanecem as verificações de assinatura P-256 do pacote e do manifesto, SHA-256, identidade do publicador, canal, proteção contra downgrade, instância única, sessão interativa, recuperação e rollback descritas abaixo. A atualização automática ao iniciar continua controlada por `CheckUpdatesOnStartup`.

## Estado em `1.0.0-rc.23`

O atualizador autenticado não mudou nesta versão. Permanecem as verificações de assinatura P-256 do pacote e do manifesto, SHA-256, identidade do publicador, canal, proteção contra downgrade, instância única, sessão interativa, recuperação e rollback descritas abaixo. A atualização automática ao iniciar continua controlada por `CheckUpdatesOnStartup`.

## Estado em `1.0.0-rc.22`

Com **Atualizar automaticamente ao iniciar** ativada (padrão, preferência `CheckUpdatesOnStartup`), a abertura verifica, baixa, valida e aplica a atualização elegível **sem confirmação própria**, pelo mesmo coordenador autenticado descrito neste documento. A preferência pode ser desativada nas Configurações. A verificação e a instalação manuais mantêm a confirmação. Em uma cópia nova, a consulta automática só começa depois da confirmação do idioma; a verificação de instância única e de transação interrompida precede essa janela. Fechar a tela de abertura adia a atualização; quando a instalação não pode ocorrer com segurança, a versão instalada abre normalmente. As seções abaixo registram o histórico e continuam valendo para as verificações de pacote, a recuperação e o modelo de privilégios; onde falam em confirmação antes de instalar, referem-se ao fluxo manual. [Notas da RC.22](releases/v1.0.0-rc.22.md)

## Estado em `1.0.0-rc.14`

A rc.14 foi publicada sem chave pública incorporada, sem assinatura de manifesto e sem `.zip.sig`: a instalação automática fica bloqueada e a troca de versão é manual, por ZIP.

Na rc.14:

- O aplicativo detecta versões novas no canal escolhido.
- **Baixar ZIP**, nas Configurações, salva o pacote na pasta escolhida, com progresso real em bytes e cancelamento. Tamanho e SHA-256 são conferidos com os metadados do GitHub antes de o arquivo aparecer no destino. É uma verificação de integridade. Em uma sessão elevada da mesma conta do desktop, a gravação usa o token padrão dessa conta.
- A instalação continua manual.

Nas versões autenticadas, a chave pública P-256 é incorporada ao aplicativo e os ZIPs e manifestos são assinados. Após uma primeira migração manual, as versões seguintes podem usar a instalação integrada, mediante confirmação.

As seções de validação local abaixo registram ensaios de laboratório feitos com os pacotes `1.0.0-rc.7` e `1.0.0-rc.8`, que não foram publicados, e com chaves descartáveis.

O empacotador gera o ZIP Windows x64 e aceita um assinador externo. Ele incorpora a mesma chave pública no aplicativo e no helper, assina o manifesto antes de compactar e assina o ZIP final. A verificação local pelo executável extraído precisa passar antes de o script entregar os artefatos. A versão do checkout é definida em [Directory.Build.props](../Directory.Build.props). As versões usadas em laboratório não reservam a próxima versão de produção. [Empacotador](../tools/New-PortableRelease.ps1) · [Verificador](../src/WinCoreManager/Services/SelfUpdate/ReleaseTrust.cs)

| Item | Contrato |
| --- | --- |
| Chave pública | DER X.509 SubjectPublicKeyInfo (SPKI), Base64 padrão em uma linha, sem cabeçalhos PEM. Curva NIST P-256 / secp256r1 / prime256v1, OID `1.2.840.10045.3.1.7`. |
| Assinatura | ECDSA com SHA-256 sobre os bytes do arquivo. Saída binária IEEE P1363 de 64 bytes, com `r` e `s` de 32 bytes em ordem big-endian. |
| Manifesto | `WinCoreManager.package.sha256` em UTF-8 sem BOM, linhas `<SHA-256 em hex><dois espaços><caminho relativo>`, caminhos com `/` em ordem ordinal. `WinCoreManager.package.sha256.sig` fica ao lado dele dentro de `WinCoreManager/` no ZIP. |
| Assets externos | `WinCoreManager-<versão>-win-x64-portable.zip`, o mesmo nome acrescido de `.sig`, o ZIP de código-fonte correspondente e `SHA256SUMS.txt` com os três hashes. |

`GitHubReleases` exige o nome esperado, metadados e tamanho válidos e `digest` no formato `sha256:<hex>` para o ZIP. No download, compara o tamanho e o SHA-256 calculado com os metadados. O coordenador valida o manifesto e os hashes da cópia instalada, verifica a assinatura do ZIP antes de extrair, valida os hashes extraídos e autentica o manifesto recebido. O helper repete a verificação para aplicar a atualização. O checksum serve para conferir integridade. O vínculo com a identidade do publicador vem da chave pública incorporada. [GitHubReleases](../src/WinCoreManager/Services/SelfUpdate/GitHubReleases.cs) · [Coordenador](../src/WinCoreManager/Services/SelfUpdate/PortableUpdateCoordinator.cs) · [Manifesto](../src/WinCoreManager/Services/SelfUpdate/PortablePackage.cs) · [Helper](../src/WinCoreManager.Update/Program.cs)

## Provisionamento manual pelo proprietário

1. Use uma estação de assinatura confiável e offline, com conta dedicada do proprietário, SDK do .NET conforme `global.json` e insumos de compilação preparados. Crie uma pasta de custódia fora de qualquer clone, pasta sincronizada, saída de build ou pasta de diagnóstico. Restrinja a ACL à conta de custódia e use volume criptografado.
2. Gere a chave na estação de custódia, após autorização do proprietário. Use PKCS#8 criptografado em repouso e uma frase secreta forte e exclusiva digitada no prompt local. Mantenha o PEM privado, sua frase secreta e os meios de recuperação fora de Git, ZIPs, manifestos, CI, chats e logs. O empacotador recebe o caminho do SPKI público e o do executável. O assinador recebe os caminhos de entrada e saída e localiza a chave pelo caminho ou identificador configurado na estação.
3. Registre o identificador da chave, o responsável, a data e a impressão digital SHA-256 dos **bytes DER decodificados** do SPKI. Confirme essa impressão por um canal autenticado. Mantenha duas cópias criptografadas do PKCS#8 em mídias offline e locais físicos separados. Guarde os meios de desbloqueio em custódia separada e documente quem pode acessá-los. Antes do primeiro candidato, restaure uma cópia em ambiente controlado, assine um arquivo de prova e confira a assinatura com o SPKI registrado.
4. Se a cópia principal se perder e não houver indício de exposição, restaure um backup e valide a mesma impressão digital e a prova de assinatura. Se a chave se perder definitivamente ou houver suspeita de exposição, suspenda a publicação por esse canal e comunique pelo canal autenticado. Provisione outro par, incorpore o novo SPKI no app e no helper e faça um novo bootstrap manual. A troca de chave requer migração manual com o contrato atual. Builds antigas continuam confiando na chave que carregam, inclusive após um comunicado de revogação.

### Assinador externo de referência

O exemplo usa .NET 10 e gera PKCS#8 criptografado com AES-256-CBC e PBKDF2/HMAC-SHA-256 com um milhão de iterações. O prompt usa console interativo. Abra o PowerShell diretamente na estação de custódia e evite sessões com gravação ou redirecionamento de entrada. Use o mesmo executável para conferir assinaturas com a chave pública. [Exportação PKCS#8 no .NET](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.asymmetricalgorithm.exportencryptedpkcs8privatekeypem?view=net-10.0) · [ECDsa.SignData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.ecdsa.signdata?view=net-10.0)

Crie o projeto de assinatura em diretório separado da custódia e do repositório. Ajuste os caminhos aos volumes aprovados.

```powershell
$toolRoot = 'E:\WinCoreSigningTools'
$vault = 'F:\WinCoreSigningVault' # Pasta já provisionada com ACL restrita e criptografia
$keyFile = Join-Path $vault 'production-2026.p8.pem'
$public = Join-Path $toolRoot 'production-2026.spki.b64'
$project = Join-Path $toolRoot 'WinCoreP256Signer'
dotnet new console --framework net10.0 --output $project --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar projeto do assinador' }
```

Substitua `Program.cs` no projeto externo pelo exemplo.

```csharp
using System.Security.Cryptography;
using System.Text;

const DSASignatureFormat Format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation;
const string CurveOid = "1.2.840.10045.3.1.7";

try
{
    if (args is ["init", var privatePath, var publicPath])
    {
        if (File.Exists(privatePath) || File.Exists(publicPath) ||
            string.Equals(Path.GetFullPath(privatePath), Path.GetFullPath(publicPath),
                StringComparison.OrdinalIgnoreCase))
            return 2;

        var password = new char[256];
        var confirmation = new char[256];
        try
        {
            var length = ReadPassword("Frase secreta", password);
            var repeated = ReadPassword("Confirme a frase secreta", confirmation);
            if (!password.AsSpan(0, length).SequenceEqual(confirmation.AsSpan(0, repeated)))
                return 2;

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var encryption = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc,
                HashAlgorithmName.SHA256, 1_000_000);
            WriteNew(privatePath, Encoding.ASCII.GetBytes(
                key.ExportEncryptedPkcs8PrivateKeyPem(password.AsSpan(0, length), encryption)));
            WriteNew(publicPath, Encoding.ASCII.GetBytes(
                Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
        }
        finally
        {
            Array.Clear(password);
            Array.Clear(confirmation);
        }

        return 0;
    }

    if (args is ["verify", var pinPath, var dataPath, var proofPath])
    {
        using var key = ECDsa.Create();
        var pin = Convert.FromBase64String(File.ReadAllText(pinPath).Trim());
        key.ImportSubjectPublicKeyInfo(pin, out var consumed);
        if (consumed != pin.Length || key.KeySize != 256 ||
            key.ExportParameters(false).Curve.Oid.Value != CurveOid ||
            new FileInfo(proofPath).Length != 64)
            return 2;
        using var input = File.OpenRead(dataPath);
        return key.VerifyData(input, File.ReadAllBytes(proofPath), HashAlgorithmName.SHA256, Format)
            ? 0 : 2;
    }

    if (args is [var inputPath, var outputPath])
    {
        var keyPath = Environment.GetEnvironmentVariable("WINCORE_P256_PRIVATE_KEY_FILE");
        if (keyPath is null || !Path.IsPathFullyQualified(keyPath))
            return 2;

        var password = new char[256];
        try
        {
            using var key = ECDsa.Create();
            var length = ReadPassword("Frase secreta", password);
            key.ImportFromEncryptedPem(File.ReadAllText(keyPath), password.AsSpan(0, length));
            if (key.KeySize != 256 || key.ExportParameters(false).Curve.Oid.Value != CurveOid)
                return 2;
            using var input = File.OpenRead(inputPath);
            WriteNew(outputPath, key.SignData(input, HashAlgorithmName.SHA256, Format));
            return 0;
        }
        finally
        {
            Array.Clear(password);
        }
    }

    return 2;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
    CryptographicException or ArgumentException or FormatException or InvalidOperationException)
{
    Console.Error.WriteLine("Operação P-256 falhou.");
    return 1;
}

static int ReadPassword(string prompt, Span<char> buffer)
{
    if (Console.IsInputRedirected)
        throw new InvalidOperationException();
    Console.Error.WriteLine(prompt);
    int length = 0;
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter && length > 0)
            return length;
        if (key.Key == ConsoleKey.Backspace && length > 0)
            buffer[--length] = '\0';
        if (!char.IsControl(key.KeyChar))
        {
            if (length == buffer.Length)
                throw new ArgumentException();
            buffer[length++] = key.KeyChar;
        }
    }
}

static void WriteNew(string path, byte[] bytes)
{
    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    output.Write(bytes);
}
```

Compile o assinador e, com autorização, gere o par uma vez. Use caminhos novos. O comando solicita a frase secreta duas vezes.

```powershell
$bin = Join-Path $toolRoot 'bin'
dotnet publish (Join-Path $project 'WinCoreP256Signer.csproj') -c Release -r win-x64 --self-contained false -o $bin
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o assinador' }
$signer = Join-Path $bin 'WinCoreP256Signer.exe'

& $signer init $keyFile $public
if ($LASTEXITCODE -ne 0) { throw 'Falha ao provisionar a chave' }
$der = [Convert]::FromBase64String((Get-Content -LiteralPath $public -Raw).Trim())
$sha = [Security.Cryptography.SHA256]::Create()
try { ([BitConverter]::ToString($sha.ComputeHash($der))).Replace('-', '').ToLowerInvariant() }
finally { $sha.Dispose() }
```

Assine um arquivo fictício com a chave principal e repita a prova com uma cópia recuperada de uma mídia offline. Aponte `$restoredKeyFile` para a cópia de trabalho restaurada no volume de custódia. Verifique as duas assinaturas com o mesmo SPKI público. Use uma nova prova a cada execução; se algum arquivo já existir, pare e escolha novos caminhos, sem sobrescrever.

```powershell
$restoredKeyFile = Join-Path $vault 'production-2026-restored.p8.pem'
$prova = Join-Path $toolRoot ('proof-' + [guid]::NewGuid().ToString('N') + '.txt')
$proofStream = [IO.File]::Open($prova, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $bytes = [Text.Encoding]::UTF8.GetBytes('WinCore Manager P-256 custody proof')
    $proofStream.Write($bytes, 0, $bytes.Length)
}
finally { $proofStream.Dispose() }
try {
    $env:WINCORE_P256_PRIVATE_KEY_FILE = $keyFile
    & $signer $prova "$prova.primary.sig"
    if ($LASTEXITCODE -ne 0) { throw 'Falha na prova da chave principal' }
    $env:WINCORE_P256_PRIVATE_KEY_FILE = $restoredKeyFile
    & $signer $prova "$prova.restored.sig"
    if ($LASTEXITCODE -ne 0) { throw 'Falha na prova da chave restaurada' }
    foreach ($proof in @("$prova.primary.sig", "$prova.restored.sig")) {
        & $signer verify $public $prova $proof
        if ($LASTEXITCODE -ne 0) { throw 'Prova recusada pelo SPKI de produção' }
    }
}
finally {
    Remove-Item Env:WINCORE_P256_PRIVATE_KEY_FILE -ErrorAction SilentlyContinue
}
```

Confirme a impressão digital com o registro de custódia e descarte os arquivos temporários de prova e a cópia de trabalho restaurada conforme o procedimento da estação. Antes de autorizar o candidato, encaminhe somente o arquivo público `.spki.b64`, os 64 caracteres hexadecimais do SHA-256 do DER e a confirmação da restauração. A chave privada e a frase secreta ficam sob controle do proprietário, que digita a frase apenas no console da estação.

## Geração e validação do candidato assinado

Execute na raiz da cópia de trabalho aprovada, com o SDK .NET e as ferramentas C++ exigidos pelo empacotador. Defina em `Directory.Build.props` uma versão inédita superior à versão distribuída e use uma pasta de saída nova. Confira a impressão digital do SPKI antes de assinar. A variável abaixo carrega o caminho da chave. Cada chamada do assinador pede a frase secreta no console. `-PublishedBuild` identifica a build como destinada à distribuição oficial.

| Entrada | Caminho ou formato esperado |
| --- | --- |
| `-PortablePublicKeyFile` | Caminho do `production-2026.spki.b64`. O SPKI deve ser Base64 padrão em uma linha, sem BOM nem cabeçalho PEM. O verificador deve consumir todo o DER, aceitar somente NIST P-256 e validar as duas provas de custódia. |
| `-PortableSigner` | Caminho do `WinCoreP256Signer.exe` externo. O empacotador chama `<entrada> <entrada>.sig` para o manifesto e o ZIP. Cada saída é uma assinatura binária P1363 de 64 bytes. |
| `WINCORE_P256_PRIVATE_KEY_FILE` | Caminho absoluto do PKCS#8 criptografado, configurado apenas na sessão de assinatura e lido pelo executável externo. O empacotador não recebe esse caminho como parâmetro. |
| `-ReleaseDirectory` | Pasta nova fora da custódia para o ZIP portátil, o ZIP de fontes, o `.zip.sig` e o `SHA256SUMS.txt`. |

Compare a impressão digital em estação confiável com o valor confirmado pelo proprietário.

```powershell
$approvedFingerprint = '<SHA-256 do DER confirmado pelo proprietário>'
$der = [Convert]::FromBase64String((Get-Content -LiteralPath $public -Raw).Trim())
$sha = [Security.Cryptography.SHA256]::Create()
try { $actualFingerprint = ([BitConverter]::ToString($sha.ComputeHash($der))).Replace('-', '') }
finally { $sha.Dispose() }
if ($actualFingerprint -ine $approvedFingerprint) { throw 'SPKI divergente do registro de custódia' }

$staging = 'E:\WinCoreReleaseStaging\p256-candidate'
$env:WINCORE_P256_PRIVATE_KEY_FILE = $keyFile
try {
    .\tools\New-PortableRelease.ps1 -ReleaseDirectory $staging -PublishedBuild `
        -PortablePublicKeyFile $public -PortableSigner $signer -ApprovedSpkiSha256 $approvedFingerprint
}
finally {
    Remove-Item Env:WINCORE_P256_PRIVATE_KEY_FILE -ErrorAction SilentlyContinue
}
```

Confira os três hashes em `SHA256SUMS.txt` e use `verify` com o SPKI aprovado para conferir as duas assinaturas. Extraia em uma pasta de inspeção nova.

```powershell
$zip = (Get-Item -Path (Join-Path $staging 'WinCoreManager-*-win-x64-portable.zip')).FullName
$source = $zip -replace '-win-x64-portable\.zip$', '-source.zip'
$inspection = 'E:\WinCoreReleaseStaging\p256-inspection'
if (Test-Path -LiteralPath $inspection) { throw 'Escolha uma pasta de inspeção nova' }
$expected = @(foreach ($asset in @($zip, $source, "$zip.sig")) {
    '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $asset).Hash.ToLowerInvariant(),
        (Split-Path -Leaf $asset)
})
$declared = @(Get-Content -LiteralPath (Join-Path $staging 'SHA256SUMS.txt'))
if ($declared.Count -ne $expected.Count -or (Compare-Object $expected $declared -CaseSensitive)) {
    throw 'SHA256SUMS.txt divergente'
}
& $signer verify $public $zip "$zip.sig"
if ($LASTEXITCODE -ne 0) { throw 'Assinatura do ZIP inválida' }
Expand-Archive -LiteralPath $zip -DestinationPath $inspection
$unpacked = Join-Path $inspection 'WinCoreManager'
$manifest = Join-Path $unpacked 'WinCoreManager.package.sha256'
& $signer verify $public $manifest "$manifest.sig"
if ($LASTEXITCODE -ne 0) { throw 'Assinatura do manifesto inválida' }
$app = Join-Path $unpacked 'WinCoreManager.exe'
$arguments = '--verify-wincore-release "{0}" "{0}.sig"' -f $zip
$process = Start-Process -FilePath $app -WorkingDirectory $unpacked -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
if ($process.ExitCode -ne 0) { throw 'O aplicativo recusou a release' }
```

Confira que o app, o helper, o ZIP portátil e o ZIP de fontes correspondem à mesma SemVer. Confira as versões de produto de `WinCoreManager.dll` e `WinCoreManager.Update.exe` e o hash da cópia de recuperação em relação ao helper. Revise a lista de entradas do ZIP de fontes, incluindo o `Directory.Build.props` e os fontes usados na compilação. Mantenha o SPKI público aprovado como insumo de build e registre a SemVer, o SDK, o canal, os hashes e a revisão do código usada. Guarde os quatro artefatos em staging até a autorização de publicação.

### Gate de publicação

O modo assinado é o padrão do script de publicação. Use o checkout limpo do SHA aprovado e proteja as tags de release de atualização e exclusão no GitHub. O script resolve a tag local, consulta a tag real do GitHub e compara o commit, inclusive para tags anotadas, ao SHA verde no CI e ao ZIP de fontes. A confirmação interativa do proprietário exige a tag e o SHA por extenso. O upload é feito em rascunho e as verificações de CI e da tag são repetidas antes de torná-lo público. Se houver falha nessa etapa, o rascunho deve permanecer privado.

Desde a 1.1.1, as notas e o changelog seguem o [padrão bilíngue do menu oficial](RELEASE-MENU.md). No exemplo abaixo, `$version` é a versão aprovada em `Directory.Build.props`.

    $notes = Join-Path $PWD "docs/releases/v$version.md"
    .\tools\Publish-GitHubRelease.ps1 -ReleaseDirectory $staging -Commit $approvedSha -PortablePublicKeyFile $public -ApprovedSpkiSha256 $approvedFingerprint -NotesFile $notes

O modo -LegacyUnsigned é explícito e restrito às versões legadas até 1.0.0-rc.14. Ele aceita somente o ZIP portátil sem assinatura de manifesto, o ZIP de fontes e SHA256SUMS.txt. Use o procedimento histórico somente para uma publicação legada autorizada. Um candidato, mesmo assinado corretamente, tem canal Candidate e não passa pelo modo de distribuição assinado.


## Primeira distribuição e atualizações seguintes

1. Publique somente após autorização. Distribua a primeira build com o SPKI de produção incorporado e com o manifesto assinado. Em canal autenticado independente do download, divulgue o SHA-256 do ZIP e a impressão digital do SPKI. O usuário compara o hash do ZIP **antes de executar qualquer binário**. Um checksum baixado junto do ZIP, por si só, não estabelece essa confiança inicial.
2. Em uma cópia sem SPKI incorporado ou sem manifesto assinado, abra **Configurações**, localize **Atualizações do WinCore Manager** e selecione **Baixar ZIP**. Na rc.6 já distribuída, use **Preferências avançadas** → **Salvar pacote portátil** ou abra a release oficial. Escolha uma pasta. O aplicativo confere tamanho e SHA-256 informado pelo GitHub antes de salvar o ZIP. Para estabelecer a confiança inicial, aplique a conferência independente do passo 1. Feche a cópia anterior, extraia o ZIP em uma pasta nova e copie `Data/` e `settings.json` de uma instalação portátil compatível. Mantenha o backup anterior e os binários, a pasta `Recovery/` e o manifesto assinado fornecidos pelo novo ZIP.
3. Nas releases seguintes, use uma versão superior elegível para o canal e o mesmo par de produção. A release oficial deve trazer o ZIP, o `.zip.sig`, o ZIP de código-fonte correspondente e `SHA256SUMS.txt`. Após a publicação autorizada, confira nome, estado `uploaded`, tamanho, URL e `digest` do ZIP na API do GitHub e o asset de assinatura de 64 bytes. Para candidato de pré-lançamento, selecione o canal de pré-lançamento na cópia instalada. [Assets da API de releases](https://docs.github.com/en/rest/releases/assets)
4. Selecione **Baixar e atualizar**. O aplicativo mostra o progresso em bytes e confere tamanho, SHA-256, assinaturas, hashes do payload e a versão SemVer, incluindo o pré-lançamento. Quando a preparação termina, escolha **Instalar atualização** para autorizar o fechamento e a troca. O helper aguarda a saída, refaz a autenticação, mantém backup dos binários, preserva `Data/`, `settings.json` e os dados do perfil, e verifica a nova instalação antes de reabri-la. Uma falha na troca ou na verificação aciona a recuperação. [Consentimento na interface](../src/WinCoreManager/ViewModels/SelfUpdateViewModel.cs) · [Recuperação](../tasks/RECUPERACAO-RECOVERY.md)

O mesmo fluxo está disponível quando a aplicação foi elevada com a conta da área de trabalho. A preparação usa o token padrão dessa sessão. Após a confirmação do usuário, o helper padrão verifica que consegue aguardar o processo elevado e solicita autorização para seguir antes do fechamento. O helper aplica e reabre o WinCore em modo padrão. Se as contas forem diferentes, se o token padrão estiver indisponível ou se a raiz exigir privilégios adicionais, o atualizador informa o motivo. A consulta de versão e as notas continuam disponíveis. [Modelo de privilégios](../src/WinCoreManager/Services/SelfUpdate/PortableUpdateSession.cs)

### Ensaio da transição

1. Em uma conta padrão no Windows físico, use dois caminhos locais curtos, pastas descartáveis e dados fictícios em `settings.json` e `Data/`. Na cópia sem chave, confira **Baixar ZIP**, o salvamento na pasta escolhida e a ausência da ação de instalação integrada. Confira o hash por uma fonte independente, extraia para a segunda pasta, copie os dados de teste e execute a verificação isolada da nova cópia. Para abrir a interface completa, use um perfil de laboratório que isole também as dependências de `LocalApplicationData`.
2. Apresente uma oferta simulada de versão superior no mesmo canal, assinada com o mesmo par de teste. Observe progresso, cancele durante o download, ofereça uma assinatura incorreta e recuse a confirmação após uma preparação válida. Em cada caso confira a preservação da versão, preferências e dados. Em seguida confirme, execute a troca de forma supervisionada e confira a versão, a reabertura e os hashes dos arquivos de teste.
3. O laboratório abaixo usa um helper compilado com uma chave descartável e processos em diretórios temporários. Ele valida espera pelo processo pai, backup, reinício, rollback após falha da verificação e preservação dos dados. Use como entrada uma cópia extraída de um portátil recém-empacotado. Dê preferência a um `TEMP` de caminho curto para acomodar os subdiretórios da transação.

```powershell
.\tools\Test-PortableUpdateLaboratory.ps1 -Portable 'C:\Temp\WinCoreFixture\WinCoreManager' -Dotnet "$env:USERPROFILE\.dotnet\dotnet.exe"
```

## Validação consolidada local

O ensaio de pré-provisionamento usou Windows físico, conta padrão e dois pacotes `Candidate` novos, `1.0.0-rc.7` e `1.0.0-rc.8`, com o mesmo par descartável. Cada pacote teve os três checksums externos, 304 hashes do manifesto e 593 entradas do ZIP de fontes conferidos. O assinador de referência verificou as duas assinaturas P1363 de cada pacote. O aplicativo recusou ZIP e manifesto alterados, com assinatura ausente ou com assinatura incompatível. O material privado do ensaio ficou em memória.

O build Release terminou com zero erros e avisos. Na cópia isolada, a suíte executada em série registrou 1.458 aprovações, zero falhas e três casos ignorados que exigem outro volume. A seleção `SelfUpdateTests` passou nos 76 casos. Duas verificações adicionais validaram o fluxo com os ZIPs recém-gerados e o ciclo de exportação e restauração de um PKCS#8 criptografado em memória.

Na transição manual em pastas isoladas, a rc.7 passou pela verificação de inicialização com preferências e dados fictícios migrados. Uma oferta simulada da rc.8, usando os arquivos recém-empacotados, passou por progresso, cancelamento, recusa de assinatura, recusa de consentimento e aplicação autorizada com a transação supervisionada. A verificação isolada de inicialização aceitou a rc.8 e os hashes de preferências, dados e perfil conferiram. O teste de processos do helper confirmou reinício e rollback com executáveis fictícios. A reabertura normal do app com dependências reais de perfil e uma atualização via release pública ficam para a homologação autorizada.

### Ensaio anterior

Na cópia temporária do código da rc.7, o empacotador real gerou um ZIP Windows x64 de 81.508.332 bytes, com manifesto de 300 entradas. O assinador descartável manteve as duas chaves P-256 de teste em memória. Um segundo par foi usado só para os casos de chave incorreta. O canal do pacote foi `Candidate`, sem uso de GitHub Releases ou instalação no Windows. O SHA-256 da rc.7 local continuou igual ao checksum existente.

| Caso | Resultado |
| --- | --- |
| ZIP x64 e manifesto assinados com o mesmo par incorporado | Aceitos pelo verificador de release e pelo verificador local de pacote (código 0). |
| SHA-256 externo e interno | ZIP e `.zip.sig` conferiram com `SHA256SUMS.txt`. Todos os 300 hashes do manifesto foram recalculados a partir do mesmo ZIP e conferiram. |
| ZIP adulterado, sem assinatura ou assinado com outra chave P-256 | Três recusas pelo verificador de release (código 2). |
| Manifesto local adulterado, sem assinatura ou assinado com outra chave P-256 | Três recusas pelo verificador de pacote (código 2). |
| Arquivo coberto pelo manifesto alterado na extração | `PortablePackage.VerifyFiles`, chamado diretamente, retornou `VerificationFailed`. |

O modo isolado `--verify-wincore-package` aceitou a alteração no arquivo de licença. Ele verifica a assinatura do manifesto, layout e verificações específicas de binários. Para verificar todos os hashes do payload do ZIP, use `--verify-wincore-release`, que executa `PortablePackage.Extract` e `VerifyFiles`. A checagem direta de hashes usou o mesmo pacote e não exigiu outro empacotamento. A validação não demonstrou uma atualização pública, consentimento real pela interface ou migração de dados em instalações existentes. [Entrada do aplicativo](../src/WinCoreManager/App.xaml.cs) · [Verificação de arquivos](../src/WinCoreManager/Services/SelfUpdate/PortablePackage.cs)

No helper, `--verify-wincore-package` só roda após a autenticação do ZIP e do manifesto e a conferência dos hashes pela transação. A sondagem valida o modo isolado e a versão solicitada. A abertura da interface normal exige a confirmação de prontidão definida para F2. `VerifyLayout` exige a SemVer completa antes da troca, inclusive para dois pré-lançamentos com a mesma versão numérica do assembly. O empacotador assinado usa `--verify-wincore-release`. A extração recusa caminhos e entradas fora do layout esperado. O helper mantém o ZIP verificado aberto sem compartilhamento de escrita durante a extração.

## Confirmação da interface (F2)

O helper mantém a trava `.wincore-portable.lock` e o marcador `pending` enquanto a nova versão abre. Depois da sondagem isolada, ele cria um pipe nomeado aleatório restrito à conta atual (`FirstPipeInstance`, uma instância) e inicia `WinCoreManager.exe --wincore-update-session <pipe> <job> <versão anterior>`. Os argumentos não carregam segredo.

1. O app aceita a sessão somente se houver um único `pending`, igual ao job informado, e se o processo servidor do pipe (PID obtido pelo kernel) for `<raiz>\.wincore-update\<job>\WinCoreManager.Update.exe`. Sem isso ele encerra em silêncio e o helper faz o rollback.
2. O helper só conversa com o cliente cujo PID, obtido pelo kernel, é o do filho que ele iniciou e cujo handle mantém aberto. Ele envia `WCU1 <job> <versão> <nonce>` com 32 bytes aleatórios de uso único.
3. O app responde `READY <job> <pid> <versão> <nonce>` somente depois de revelar a janela principal, com o dispatcher ocioso e a inicialização síncrona concluída. Um erro fatal antes disso descarta a sessão.
4. Ao receber a prova exata, com o filho vivo, o helper grava `complete` de forma durável e responde `COMMITTED <job> <nonce>`. Só então libera a trava, que o app adota.
5. Timeout de 2 minutos, mensagem divergente, canal fechado ou saída do filho fazem o helper encerrar a árvore do filho, executar o rollback autenticado e reabrir a versão anterior verificada. Se o rollback falhar, o `pending` permanece e a mensagem indica a recuperação manual.
6. Queda após `READY` e antes de `complete`: o app não recebe `COMMITTED`, encontra `pending` e encerra; a próxima abertura exige o recuperador. Queda após `complete`: o app lê o marcador final e segue.

O helper passa à sondagem o contrato de dados (`PortableUpdateTransaction.DataContract`, que acompanha `HistoryService.SchemaVersion` e o formato de `settings.json`). Um pacote com outro contrato é recusado antes da abertura normal. Uma mudança incompatível de dados exige um procedimento de migração revisado.

## Identidade do recuperador (S4)

`Recovery/WinCoreManager.Recover.exe` fica fora do manifesto e é mantido entre atualizações. O empacotador assinado grava `Recovery/WinCoreManager.Recover.declaration`, com finalidade, caminho, SHA-256 do executável, contrato de recuperação e SHA-256 do SPKI, e sua assinatura P-256 de 64 bytes. O verificador reconstrói o único texto aceito a partir do hash real do arquivo, do próprio contrato e do próprio pin e confere a assinatura. O recuperador nunca atesta a si mesmo.

- O app, antes de preparar a atualização, e o helper, já com a trava, recusam a troca se a declaração faltar, divergir ou tiver outro contrato.
- A mensagem de atualização interrompida só indica o recuperador local quando a declaração confere. Caso contrário, orienta a cópia nova verificada de [RECUPERACAO-RECOVERY.md](../tasks/RECUPERACAO-RECOVERY.md).
- `PortableReleaseVerifier` e `--verify-wincore-release` exigem a declaração válida no ZIP.
- Limite: com o app e o helper também comprometidos na mesma pasta, não há âncora local. A âncora independente é o bootstrap manual: SHA-256 do ZIP e impressão digital do SPKI por canal autenticado, extração em pasta nova e cópia de `Data/` e `settings.json`. Sem Authenticode de produção, o Windows não confere o recuperador antes de executá-lo.

## Laboratório da edição instalada (Splash e UAC real)

O modo `--update-lab` do [VisualHarness](../tools/VisualHarness/UpdateLab.cs) executa a Splash e o `SelfUpdateViewModel` reais da edição instalada. A release vem da memória do processo, e o cliente do GitHub não acessa a rede. As assinaturas usam uma chave P-256 gerada a cada execução e descartada no fim, então a chave oficial e o aplicativo distribuído não mudam. O harness fica fora da solução e dos pacotes, e o app publicado não tem parâmetro equivalente.

- Por padrão, o modo `--uac dry-run` registra o pedido de elevação, responde como uma recusa do UAC e não executa nada.
- O modo `--uac real` abre o instalador verificado com `runas`. Ele só funciona no Windows Sandbox ou com `--confirm-disposable-machine <nome do computador>`. O harness recusa a execução a partir de um processo elevado, e no modo real a escolha na Splash é sempre feita por uma pessoa.
- `--decision-timeout`, `--simulate-logon`, `--tamper` e `--lang` reproduzem o prazo de 60 segundos, a abertura pelo logon do Windows, o instalador adulterado e o idioma.
- Cada execução grava um log em `--out`, com as fases, o pedido de elevação, o SHA-256 do arquivo em staging e o estado final.

Nunca use o modo real em um computador com uma instalação do WinCore que precise ser mantida. O roteiro de homologação acompanha cada candidata.

## Critérios para o primeiro candidato de produção

- Provisionamento executado pessoalmente pelo proprietário. O proprietário confirma a impressão digital do SPKI, a prova de restauração e a custódia, e autoriza expressamente a montagem do candidato.
- Versão inédita superior a `1.0.0-rc.14`, canal aprovado e diretório de saída novo. Preserve os artefatos antes distribuídos e gere os quatro novos arquivos a partir da árvore de fontes aprovada.
- SPKI de produção incorporado pelo empacotador no app e no helper, assinaturas verificadas com o SPKI aprovado, checksums válidos e verificação de release com código 0.
- Repetição do bootstrap manual com o artefato de produção e do ensaio de atualização entre cópias elegíveis com dados fictícios. Inclua consentimento, preservação dos dados, reabertura e rollback controlado. A atualização real no computador principal e a publicação exigem autorizações específicas.

## Riscos remanescentes

- O bootstrap inicial depende da conferência do hash por um canal autenticado independente. O pin atual exige novo bootstrap em caso de rotação. Cópias antigas com um pin continuam confiando nele.
- P-256 autentica o ZIP e o manifesto do WinCore. O mecanismo Authenticode de confiança do Windows segue independente.
- Um caminho de manifesto de 264 caracteres no staging do ensaio falhou na abertura pelo Win32. O mesmo laboratório passou com um `TEMP` mais curto. Use uma pasta local de caminho curto para o portátil e para homologação.
- DFC-01 (estouro de pilha): o mecanismo foi reproduzido e corrigido. Uma falha repetida durante o layout reabria o diálogo global de erro dentro do próprio loop modal, até esgotar a pilha. Agora o diálogo aparece uma vez e o aplicativo fecha se a falha persistir. A exceção que disparou o crash na rc.6 não foi capturada.
- DFC-02 (diálogo de arquivo ausente): segue sem causa comprovada. O texto corresponde a uma `FileNotFoundException` sem caminho, que o WPF lança quando o DirectWrite não abre um arquivo de fonte e que `Win32Marshal` também gera para operações de handle sem nome. Na homologação, rode a primeira execução com `tools/Start-WinCoreDiagnostics.ps1` para registrar a pilha.
