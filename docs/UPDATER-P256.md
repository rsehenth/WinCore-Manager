# Updater portátil P-256

## Estado em `1.0.0-rc.5`

A chave P-256 de produção não foi provisionada. A rc.5 é publicada sem chave pública incorporada, sem assinatura de manifesto e sem `.zip.sig`: a aplicação automática de atualizações fica fechada e a troca de versão é manual, por ZIP. O restante desta seção e a validação local abaixo registram o que foi verificado na rc.7.

A rc.7 local continua sem assinatura de produção. O empacotador já gera ZIP Windows x64 e aceita um assinador externo. Ele incorpora a mesma chave pública no aplicativo e no helper, assina o manifesto antes de compactar e assina o ZIP final. A verificação local pelo executável extraído precisa passar antes de o script entregar os artefatos. O fluxo portátil P-256 funciona com os parâmetros abaixo. [Empacotador](../tools/New-PortableRelease.ps1) · [Verificador](../src/WinCoreManager/Services/SelfUpdate/ReleaseTrust.cs)

| Item | Contrato |
| --- | --- |
| Chave pública | DER X.509 SubjectPublicKeyInfo (SPKI), Base64 padrão em uma linha, sem cabeçalhos PEM. Curva NIST P-256 / secp256r1 / prime256v1, OID `1.2.840.10045.3.1.7`. |
| Assinatura | ECDSA com SHA-256 sobre os bytes do arquivo. Saída binária IEEE P1363 de 64 bytes, com `r` e `s` de 32 bytes em ordem big-endian. |
| Manifesto | `WinCoreManager.package.sha256` em UTF-8 sem BOM, linhas `<SHA-256 em hex><dois espaços><caminho relativo>`, caminhos com `/` em ordem ordinal. `WinCoreManager.package.sha256.sig` fica ao lado dele dentro de `WinCoreManager/` no ZIP. |
| Assets externos | `WinCoreManager-<versão>-win-x64-portable.zip`, o mesmo nome acrescido de `.sig` e `SHA256SUMS.txt` com os hashes do ZIP e de sua assinatura. |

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

Teste a restauração na estação de custódia usando uma cópia restaurada da chave criptografada. Configure `WINCORE_P256_PRIVATE_KEY_FILE` com o caminho restaurado, assine um arquivo descartável com `& $signer $prova "$prova.sig"` e exija código 0 de `& $signer verify $public $prova "$prova.sig"`. Confirme o SHA-256 do SPKI com o registro de custódia. Limpe o caminho de sessão e descarte a cópia de trabalho no volume criptografado.

## Geração e validação do candidato assinado

Execute na raiz da cópia de trabalho aprovada, com SDK .NET e ferramentas C++ exigidos pelo empacotador. Use uma pasta de saída nova, distinta do artefato rc.7. Confira o fingerprint do SPKI antes de assinar. A variável abaixo carrega um caminho. Cada chamada do assinador pede a frase secreta no console. `-PublishedBuild` habilita a consulta ao repositório oficial nessa build e pode ser usado para gerar localmente os bytes destinados à publicação futura.

```powershell
$staging = 'E:\WinCoreReleaseStaging\p256-candidate'
$env:WINCORE_P256_PRIVATE_KEY_FILE = $keyFile
try {
    .\tools\New-PortableRelease.ps1 -ReleaseDirectory $staging -PublishedBuild `
        -PortablePublicKeyFile $public -PortableSigner $signer
}
finally {
    Remove-Item Env:WINCORE_P256_PRIVATE_KEY_FILE -ErrorAction SilentlyContinue
}
```

Em seguida, confira `SHA256SUMS.txt` com `Get-FileHash -Algorithm SHA256` para os dois arquivos e use `verify` com o SPKI aprovado para conferir as duas assinaturas. A extração abaixo deve ser feita em uma pasta de inspeção nova. A comparação ordinal dos checksums pressupõe que a saída é a do empacotador acima.

```powershell
$zip = (Get-Item -Path (Join-Path $staging 'WinCoreManager-*-win-x64-portable.zip')).FullName
$inspection = 'E:\WinCoreReleaseStaging\p256-inspection'
if (Test-Path -LiteralPath $inspection) { throw 'Escolha uma pasta de inspeção nova' }
$expected = @(foreach ($asset in @($zip, "$zip.sig")) {
    '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $asset).Hash.ToLowerInvariant(),
        (Split-Path -Leaf $asset)
})
$declared = @(Get-Content -LiteralPath (Join-Path $staging 'SHA256SUMS.txt'))
if ($declared.Count -ne 2 -or (Compare-Object $expected $declared -CaseSensitive)) {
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
$process = Start-Process -FilePath $app -WorkingDirectory $unpacked -ArgumentList $arguments -PassThru -Wait
if ($process.ExitCode -ne 0) { throw 'O aplicativo recusou a release' }
```

## Primeira distribuição e atualizações seguintes

1. Publique somente após autorização. Distribua a primeira build com o SPKI de produção incorporado e com o manifesto assinado. Em canal autenticado independente do download, divulgue o SHA-256 do ZIP e a impressão digital do SPKI. O usuário compara o hash do ZIP **antes de executar qualquer binário**. Um checksum baixado junto do ZIP, por si só, não estabelece essa confiança inicial.
2. O usuário instala manualmente o portátil extraindo o ZIP em uma pasta nova. Fecha a cópia antiga e copia os dados pessoais que deseja manter, incluindo `Data/` e `settings.json` de uma instalação portátil compatível. Mantém um backup da cópia anterior. Preserva os binários e o manifesto assinado da nova pasta fornecidos pelo pacote.
3. Nas releases seguintes, use uma versão superior elegível para o canal e o mesmo par de produção. A release oficial deve trazer o ZIP, o `.zip.sig` e `SHA256SUMS.txt`. Confira após publicação autorizada o nome, estado `uploaded`, tamanho, URL e `digest` do ZIP na API do GitHub e o asset de assinatura de 64 bytes. Para candidato de pré-lançamento, configure também o canal de pré-lançamento na cópia instalada. [Assets da API de releases](https://docs.github.com/en/rest/releases/assets)
4. O usuário escolhe **Atualizar** e confirma na interface. O updater verifica tamanho, SHA-256, assinaturas, layout e hashes do payload antes da troca. O helper mantém backup dos binários, preserva `Data/`, `settings.json` e dados do perfil e tenta reverter falhas. Cópias sem SPKI incorporado ou sem manifesto local assinado devem migrar manualmente. [Consentimento na interface](../src/WinCoreManager/ViewModels/SelfUpdateViewModel.cs) · [Recuperação](../tasks/RECUPERACAO-RECOVERY.md)

## Validação consolidada local

Na cópia temporária do código da rc.7, o empacotador real gerou um ZIP Windows x64 de 81.508.332 bytes, com manifesto de 300 entradas. O assinador descartável manteve as duas chaves P-256 de teste em memória. Um segundo par foi usado só para os casos de chave incorreta. O canal do pacote foi `Candidate`, sem uso de GitHub Releases ou instalação no Windows. O SHA-256 da rc.7 local continuou igual ao checksum existente.

| Caso | Resultado |
| --- | --- |
| ZIP x64 e manifesto assinados com o mesmo par incorporado | Aceitos pelo verificador de release e pelo verificador local de pacote (código 0). |
| SHA-256 externo e interno | ZIP e `.zip.sig` conferiram com `SHA256SUMS.txt`. Todos os 300 hashes do manifesto foram recalculados a partir do mesmo ZIP e conferiram. |
| ZIP adulterado, sem assinatura ou assinado com outra chave P-256 | Três recusas pelo verificador de release (código 2). |
| Manifesto local adulterado, sem assinatura ou assinado com outra chave P-256 | Três recusas pelo verificador de pacote (código 2). |
| Arquivo coberto pelo manifesto alterado na extração | `PortablePackage.VerifyFiles`, chamado diretamente, retornou `VerificationFailed`. |

O modo isolado `--verify-wincore-package` aceitou a alteração no arquivo de licença. Ele verifica a assinatura do manifesto, layout e verificações específicas de binários. Para verificar todos os hashes do payload do ZIP, use `--verify-wincore-release`, que executa `PortablePackage.Extract` e `VerifyFiles`. A checagem direta de hashes usou o mesmo pacote e não exigiu outro empacotamento. A validação não demonstrou uma atualização pública, consentimento real pela interface ou migração de dados em instalações existentes. [Entrada do aplicativo](../src/WinCoreManager/App.xaml.cs) · [Verificação de arquivos](../src/WinCoreManager/Services/SelfUpdate/PortablePackage.cs)

A auditoria de 29/11 confirmou que os dois modos têm propósitos distintos e seguros. Nenhum fluxo usa o modo parcial como prova de integridade. No helper, `--verify-wincore-package` só roda depois que `Apply` validou a assinatura do ZIP, autenticou o manifesto do staging, vinculou esse manifesto ao do ZIP e recalculou todos os hashes antes e depois da troca. Ele confere se a cópia instalada abre e se a versão SemVer exata é a pedida. Essa comparação recusa uma rc anterior assinada com o mesmo `0.2.0.0` e aciona o rollback autenticado. O empacotador assinado usa `--verify-wincore-release`. `Extract` normaliza `\` para `/` e recusa entradas duplicadas sem distinção de maiúsculas, nomes com `//` ou `/` inicial, prefixos mistos, links simbólicos e pontos de reparse, diretórios fora da lista, caminhos fora do layout e conjuntos diferentes do manifesto. O helper mantém o ZIP verificado aberto sem compartilhamento de escrita durante a extração, e os caminhos de destino são resolvidos sem seguir pontos de reparse. Melhoria opcional, sem falha demonstrada: comparar a versão SemVer completa já em `VerifyLayout`, antes da troca, para evitar o rollback.

## Critérios para o primeiro candidato de produção

- Autorização expressa para provisionar a chave e gerar o candidato. Confirmação do proprietário sobre o fingerprint do SPKI, o teste de restauração e a custódia operacional.
- Versão e canal escolhidos para uma futura distribuição, com saída distinta da rc.7. A documentação, sozinha, não exige uma versão nova.
- SPKI de produção incorporado pelo empacotador no app e no helper, assinaturas verificadas com o SPKI aprovado, checksums válidos e verificação de release com código 0.
- Validação do bootstrap manual e de uma atualização entre duas cópias descartáveis elegíveis, com consentimento e conferência da preservação de dados, antes de habilitar distribuição pública. A autorização de publicação é separada.
- DFC-01 e DFC-02 continuam em aberto. A decisão de aceitar esse risco para a primeira distribuição pública cabe ao responsável pela release.
