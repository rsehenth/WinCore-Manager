# Portable P-256 updater

## Status in `1.0.0-rc.27` and `1.0.0-rc.26`

The authenticated updater did not change in this version. The P-256 signature checks of the package and the manifest, SHA-256,
publisher identity, channel, downgrade protection, single instance, interactive session, recovery and rollback described below
remain in place. Automatic update at startup is still controlled by `CheckUpdatesOnStartup`.

## Status in `1.0.0-rc.23`

The authenticated updater did not change in this version. The P-256 signature checks of the package and the manifest, SHA-256,
publisher identity, channel, downgrade protection, single instance, interactive session, recovery and rollback described below
remain in place. Automatic update at startup is still controlled by `CheckUpdatesOnStartup`.

## Status in `1.0.0-rc.22`

With **Update automatically at startup** enabled (default, `CheckUpdatesOnStartup` preference), opening the app checks, downloads,
validates and applies the eligible update **without its own confirmation**, through the same authenticated coordinator described in
this document. The preference can be turned off in Settings. Manual checking and installation keep the confirmation. On a new copy,
the automatic check starts only after the language confirmation; the single-instance check and the check for an interrupted
transaction come before that window. Closing the startup screen postpones the update; when installation cannot happen safely, the
installed version opens normally. The sections below record the history and still apply to the package checks, recovery and the
privilege model; where they mention confirmation before installing, they refer to the manual flow.
[RC.22 release notes](releases/v1.0.0-rc.22.md)

## Status in `1.0.0-rc.14`

rc.14 was published without an embedded public key, without a manifest signature and without `.zip.sig`: automatic installation is
blocked, and the version change is manual, by ZIP.

In rc.14:

- The app detects newer versions in the chosen channel.
- **Download ZIP**, in Settings, saves the package to the chosen folder, with real byte progress and cancellation. Size and SHA-256 are
  checked against the GitHub metadata before the file appears at the destination. It is an integrity check. In an elevated session of
  the same desktop account, the write uses that account's default token.
- Installation remains manual.

In authenticated versions, the P-256 public key is embedded in the app, and the ZIPs and manifests are signed. After a first manual
migration, later versions can use the built-in installation, subject to confirmation.

The local validation sections below record laboratory tests done with the `1.0.0-rc.7` and `1.0.0-rc.8` packages, which were not
published, and with disposable keys.

The packager builds the Windows x64 ZIP and accepts an external signer. It embeds the same public key in the app and the helper, signs
the manifest before compressing it, and signs the final ZIP. Local verification with the extracted executable must pass before the script
delivers the artifacts. The checkout version is defined in [Directory.Build.props](../Directory.Build.props). The versions used in the
laboratory do not reserve the next production version.
[Packager](../tools/New-PortableRelease.ps1) · [Verifier](../src/WinCoreManager/Services/SelfUpdate/ReleaseTrust.cs)

| Item | Contract |
| --- | --- |
| Public key | DER X.509 SubjectPublicKeyInfo (SPKI), standard Base64 on one line, no PEM headers. NIST P-256 / secp256r1 / prime256v1 curve, OID `1.2.840.10045.3.1.7`. |
| Signature | ECDSA with SHA-256 over the file's bytes. Binary IEEE P1363 output of 64 bytes, with `r` and `s` of 32 bytes each in big-endian order. |
| Manifest | `WinCoreManager.package.sha256` in UTF-8 without BOM, lines `<SHA-256 in hex><two spaces><relative path>`, paths with `/` in ordinal order. `WinCoreManager.package.sha256.sig` sits next to it inside `WinCoreManager/` in the ZIP. |
| External assets | `WinCoreManager-<version>-win-x64-portable.zip`, the same name with `.sig` added, the matching source ZIP and `SHA256SUMS.txt` with the three hashes. |

`GitHubReleases` requires the expected name, valid metadata and size, and a `digest` in the `sha256:<hex>` format for the ZIP. On
download, it compares the size and the computed SHA-256 with the metadata. The coordinator validates the manifest and the hashes of the
installed copy, verifies the ZIP's signature before extracting, validates the extracted hashes and authenticates the received manifest.
The helper repeats the check to apply the update. The checksum is used to verify integrity. The link to the publisher's identity comes
from the embedded public key.
[GitHubReleases](../src/WinCoreManager/Services/SelfUpdate/GitHubReleases.cs) · [Coordinator](../src/WinCoreManager/Services/SelfUpdate/PortableUpdateCoordinator.cs) · [Manifest](../src/WinCoreManager/Services/SelfUpdate/PortablePackage.cs) · [Helper](../src/WinCoreManager.Update/Program.cs)

## Manual provisioning by the owner

1. Use a trusted, offline signing workstation, with a dedicated owner account, the .NET SDK as specified in `global.json`, and the build
   inputs prepared. Create a custody folder outside any clone, synchronized folder, build output or diagnostic folder. Restrict the ACL
   to the custody account and use an encrypted volume.
2. Generate the key on the custody workstation, after the owner's authorization. Use PKCS#8 encrypted at rest and a strong, unique
   passphrase typed at the local prompt. Keep the private PEM, its passphrase and the recovery means out of Git, ZIPs, manifests, CI,
   chats and logs. The packager receives the path of the public SPKI and of the executable. The signer receives the input and output
   paths and locates the key by the path or identifier configured on the workstation.
3. Record the key identifier, the person responsible, the date and the SHA-256 fingerprint of the **decoded DER bytes** of the SPKI.
   Confirm this fingerprint through an authenticated channel. Keep two encrypted copies of the PKCS#8 on offline media in separate
   physical locations. Keep the unlock means in separate custody and document who can access them. Before the first candidate, restore a
   copy in a controlled environment, sign a proof file and check the signature against the recorded SPKI.
4. If the primary copy is lost and there is no sign of exposure, restore a backup and validate the same fingerprint and the proof
   signature. If the key is permanently lost or there is suspicion of exposure, suspend publication through this channel and communicate
   through the authenticated channel. Provision another pair, embed the new SPKI in the app and the helper, and perform a new manual
   bootstrap. Changing the key requires a manual migration under the current contract. Old builds keep trusting the key they carry, even
   after a revocation notice.

### Reference external signer

The example uses .NET 10 and generates a PKCS#8 encrypted with AES-256-CBC and PBKDF2/HMAC-SHA-256 with one million iterations. The prompt
uses an interactive console. Open PowerShell directly on the custody workstation and avoid sessions with redirected input or output. Use
the same executable to check signatures against the public key.
[PKCS#8 export in .NET](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.asymmetricalgorithm.exportencryptedpkcs8privatekeypem?view=net-10.0) · [ECDsa.SignData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.ecdsa.signdata?view=net-10.0)

Create the signing project in a directory separate from the custody and the repository. Adjust the paths to the approved volumes.

```powershell
$toolRoot = 'E:\WinCoreSigningTools'
$vault = 'F:\WinCoreSigningVault' # Folder already provisioned with restricted ACL and encryption
$keyFile = Join-Path $vault 'production-2026.p8.pem'
$public = Join-Path $toolRoot 'production-2026.spki.b64'
$project = Join-Path $toolRoot 'WinCoreP256Signer'
dotnet new console --framework net10.0 --output $project --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar projeto do assinador' }
```

Replace `Program.cs` in the external project with the example.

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

Compile the signer and, with authorization, generate the pair once. Use new paths. The command asks for the passphrase twice.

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

Sign a dummy file with the primary key and repeat the proof with a copy recovered from offline media. Point `$restoredKeyFile` to the
restored working copy on the custody volume. Verify both signatures against the same public SPKI. Use a new proof on each run; if any
file already exists, stop and choose new paths, without overwriting.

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

Confirm the fingerprint against the custody record and discard the temporary proof files and the restored working copy according to the
workstation procedure. Before authorizing the candidate, send only the public `.spki.b64` file, the 64 hexadecimal characters of the SHA-256
of the DER and the confirmation of the restoration. The private key and the passphrase stay under the owner's control, and the owner types
the passphrase only at the workstation's console.

## Generating and validating the signed candidate

Run from the root of the approved working copy, with the .NET SDK and the C++ tools required by the packager. Set in `Directory.Build.props` a
new version higher than the distributed one, and use a new output folder. Check the SPKI fingerprint before signing. The variable below holds
the path of the key. Each signer call asks for the passphrase on the console. `-PublishedBuild` marks the build as intended for official
distribution.

| Input | Expected path or format |
| --- | --- |
| `-PortablePublicKeyFile` | Path of `production-2026.spki.b64`. The SPKI must be standard Base64 on one line, without BOM or PEM header. The verifier must consume the whole DER, accept only NIST P-256 and validate the two custody proofs. |
| `-PortableSigner` | Path of the external `WinCoreP256Signer.exe`. The packager calls `<input> <input>.sig` for the manifest and the ZIP. Each output is a 64-byte binary P1363 signature. |
| `WINCORE_P256_PRIVATE_KEY_FILE` | Absolute path of the encrypted PKCS#8, set only in the signing session and read by the external executable. The packager does not receive this path as a parameter. |
| `-ReleaseDirectory` | New folder outside the custody for the portable ZIP, the source ZIP, the `.zip.sig` and `SHA256SUMS.txt`. |

Compare the fingerprint on a trusted workstation with the value confirmed by the owner.

```powershell
$approvedFingerprint = '<SHA-256 of the DER confirmed by the owner>'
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

Check the three hashes in `SHA256SUMS.txt` and use `verify` with the approved SPKI to check the two signatures. Extract to a new inspection
folder.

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

Confirm that the app, the helper, the portable ZIP and the source ZIP match the same SemVer. Check the product versions of
`WinCoreManager.dll` and `WinCoreManager.Update.exe`, and the hash of the recovery copy against the helper. Review the list of entries in the
source ZIP, including `Directory.Build.props` and the sources used in the build. Keep the approved public SPKI as a build input, and record the
SemVer, the SDK, the channel, the hashes and the code revision used. Keep the four artifacts in staging until publication is authorized.

### Publication gate

Signed mode is the default of the publishing script. Use a clean checkout of the approved SHA, and protect the release tags against update and
deletion on GitHub. The script resolves the local tag, queries the real GitHub tag, and compares the commit — including for annotated tags — with
the green SHA in CI and with the source ZIP. Owner confirmation in interactive mode requires the tag and the SHA written out in full. The upload is
made to a draft, and the CI and tag checks are repeated before making it public. If this step fails, the draft must remain private.

Since 1.1.1, the notes and the changelog follow the [official menu's bilingual standard](RELEASE-MENU.md). In the example below, `$version` is the
version approved in `Directory.Build.props`.

    $notes = Join-Path $PWD "docs/releases/v$version.md"
    .\tools\Publish-GitHubRelease.ps1 -ReleaseDirectory $staging -Commit $approvedSha -PortablePublicKeyFile $public -ApprovedSpkiSha256 $approvedFingerprint -NotesFile $notes

The `-LegacyUnsigned` mode is explicit and restricted to the legacy versions up to `1.0.0-rc.14`. It accepts only the portable ZIP without manifest
signature, the source ZIP and `SHA256SUMS.txt`. Use the historical procedure only for an authorized legacy publication. A candidate, even if
correctly signed, has the Candidate channel and does not go through the signed distribution mode.

## First distribution and subsequent updates

1. Publish only after authorization. Distribute the first build with the production SPKI embedded and with the signed manifest. Through an
   authenticated channel independent of the download, publish the SHA-256 of the ZIP and the fingerprint of the SPKI. The user compares the ZIP's
   hash **before running any binary**. A checksum downloaded alongside the ZIP, by itself, does not establish this initial trust.
2. In a copy without an embedded SPKI or without a signed manifest, open **Settings**, find **WinCore Manager updates** and select **Download ZIP**.
   In the already distributed rc.6, use **Advanced preferences** → **Save portable package** or open the official release. Choose a folder. The app
   checks the size and the SHA-256 reported by GitHub before saving the ZIP. To establish initial trust, apply the independent check from step 1. Close
   the previous copy, extract the ZIP to a new folder and copy `Data/` and `settings.json` from a compatible portable installation. Keep the previous
   backup, and keep the binaries, the `Recovery/` folder and the signed manifest provided by the new ZIP.
3. In the subsequent releases, use a higher version eligible for the channel and the same production key pair. The official release must include the
   ZIP, the `.zip.sig`, the matching source ZIP and `SHA256SUMS.txt`. After the authorized publication, check the name, the `uploaded` state, size, URL
   and `digest` of the ZIP in the GitHub API, and the 64-byte signature asset. For a pre-release candidate, select the pre-release channel in the
   installed copy. [Release assets API](https://docs.github.com/en/rest/releases/assets)
4. Select **Download and update**. The app shows the progress in bytes and checks size, SHA-256, signatures, payload hashes and the SemVer version,
   including the pre-release. When preparation finishes, choose **Install update** to authorize the shutdown and the replacement. The helper waits for
   the exit, authenticates again, keeps a backup of the binaries, preserves `Data/`, `settings.json` and the profile data, and verifies the new
   installation before reopening it. A failure in the replacement or the verification triggers recovery.
   [Interface consent](../src/WinCoreManager/ViewModels/SelfUpdateViewModel.cs) · [Recovery](../tasks/RECUPERACAO-RECOVERY.md)

The same flow is available when the application was elevated with the desktop account. Preparation uses that session's default token. After the user's
confirmation, the default helper verifies that it can wait for the elevated process and asks for authorization to continue before shutdown. The helper
applies the update and reopens WinCore in standard mode. If the accounts differ, if the default token is unavailable, or if the root requires additional
privileges, the updater reports the reason. The version query and the notes remain available.
[Privilege model](../src/WinCoreManager/Services/SelfUpdate/PortableUpdateSession.cs)

### Transition rehearsal

1. In a standard account on physical Windows, use two short local paths, disposable folders and fictitious data in `settings.json` and `Data/`. On the copy
   without the key, check **Download ZIP**, the saving to the chosen folder and the absence of the built-in installation action. Check the hash through an
   independent source, extract to the second folder, copy the test data and run the isolated verification of the new copy. To open the full interface, use a
   laboratory profile that also isolates the `LocalApplicationData` dependencies.
2. Present a simulated offer of a higher version on the same channel, signed with the same test pair. Observe progress, cancel during the download, offer an
   incorrect signature and decline the confirmation after a valid preparation. In each case, check the preservation of the version, preferences and data. Then
   confirm, run the replacement in a supervised way and check the version, the reopening and the hashes of the test files.
3. The laboratory below uses a helper compiled with a disposable key and processes in temporary directories. It validates waiting for the parent process, backup,
   restart, rollback after a verification failure and preservation of the data. Use as input an extracted copy of a freshly packaged portable build. Prefer a
   short-path `TEMP` to accommodate the transaction subdirectories.

```powershell
.\tools\Test-PortableUpdateLaboratory.ps1 -Portable 'C:\Temp\WinCoreFixture\WinCoreManager' -Dotnet "$env:USERPROFILE\.dotnet\dotnet.exe"
```

## Consolidated local validation

The pre-provisioning rehearsal used physical Windows, a standard account and two new `Candidate` packages, `1.0.0-rc.7` and `1.0.0-rc.8`, with the same
disposable pair. For each package, the three external checksums, 304 manifest hashes and 593 entries of the source ZIP were checked. The reference signer
verified the two P1363 signatures of each package. The app refused modified ZIPs and manifests, with a missing signature or an incompatible signature. The
private material of the rehearsal stayed in memory.

The Release build finished with zero errors and warnings. In the isolated copy, the suite run serially recorded 1,458 passes, zero failures and three skipped cases
that require another volume. The `SelfUpdateTests` selection passed all 76 cases. Two additional checks validated the flow with the newly generated ZIPs and the
export and restore cycle of an encrypted PKCS#8 in memory.

In the manual transition in isolated folders, rc.7 passed the startup verification with migrated preferences and fictitious data. A simulated rc.8 offer, using the
newly packaged files, went through progress, cancellation, signature refusal, consent refusal and authorized application with the supervised transaction. The isolated
startup verification accepted rc.8, and the hashes of preferences, data and profile matched. The helper process test confirmed restart and rollback with dummy
executables. A normal reopening of the app with real profile dependencies and an update via a public release remain for the authorized homologation.

### Previous rehearsal

In the temporary copy of the rc.7 code, the real packager generated a 81,508,332-byte Windows x64 ZIP, with a manifest of 300 entries. The disposable signer kept two
P-256 test keys in memory. A second pair was used only for the wrong-key cases. The package channel was `Candidate`, without use of GitHub Releases or installation on
Windows. The SHA-256 of the local rc.7 remained the same as the existing checksum.

| Case | Result |
| --- | --- |
| x64 ZIP and manifest signed with the same embedded pair | Accepted by the release verifier and the local package verifier (exit code 0). |
| External and internal SHA-256 | ZIP and `.zip.sig` matched `SHA256SUMS.txt`. All 300 manifest hashes were recomputed from the same ZIP and matched. |
| ZIP tampered, unsigned or signed with another P-256 key | Three refusals by the release verifier (exit code 2). |
| Local manifest tampered, unsigned or signed with another P-256 key | Three refusals by the package verifier (exit code 2). |
| File covered by the manifest altered during extraction | `PortablePackage.VerifyFiles`, called directly, returned `VerificationFailed`. |

The isolated `--verify-wincore-package` mode accepted the alteration to the license file. It verifies the manifest signature, the layout and the binary-specific
checks. To verify all the payload hashes of the ZIP, use `--verify-wincore-release`, which runs `PortablePackage.Extract` and `VerifyFiles`. The direct hash check
used the same package and did not require another packaging. The validation did not demonstrate a public update, a real consent through the interface or data
migration on existing installations.
[App entry](../src/WinCoreManager/App.xaml.cs) · [File verification](../src/WinCoreManager/Services/SelfUpdate/PortablePackage.cs)

In the helper, `--verify-wincore-package` only runs after the ZIP and the manifest have been authenticated and the hashes checked by the transaction. The probe
validates the isolated mode and the requested version. Opening the normal interface requires the readiness confirmation defined for F2. `VerifyLayout` requires the
full SemVer before the replacement, including for two pre-releases with the same numeric assembly version. The signed packager uses `--verify-wincore-release`.
Extraction refuses paths and entries outside the expected layout. The helper keeps the verified ZIP open without write sharing during extraction.

## Interface confirmation (F2)

The helper holds the `.wincore-portable.lock` lock and the `pending` marker while the new version opens. After the isolated probe, it creates a random named pipe
restricted to the current account (`FirstPipeInstance`, one instance) and starts `WinCoreManager.exe --wincore-update-session <pipe> <job> <previous version>`. The
arguments carry no secret.

1. The app accepts the session only if there is a single `pending`, equal to the job provided, and if the pipe's server process (PID obtained from the kernel) is
   `<root>\.wincore-update\<job>\WinCoreManager.Update.exe`. Otherwise it exits silently and the helper performs the rollback.
2. The helper talks only to the client whose PID, obtained from the kernel, is that of the child it started and whose handle it keeps open. It sends
   `WCU1 <job> <version> <nonce>` with 32 random bytes for single use.
3. The app replies `READY <job> <pid> <version> <nonce>` only after revealing the main window, with the dispatcher idle and the synchronous initialization complete. A
   fatal error before that discards the session.
4. On receiving the exact proof, with the child alive, the helper durably writes `complete` and replies `COMMITTED <job> <nonce>`. Only then does it release the
   lock, which the app adopts.
5. A 2-minute timeout, a mismatched message, a closed channel or the child's exit make the helper terminate the child's tree, perform the authenticated rollback and
   reopen the previous verified version. If the rollback fails, the `pending` marker remains and the message indicates manual recovery.
6. A crash after `READY` and before `complete`: the app does not receive `COMMITTED`, finds `pending` and exits; the next opening requires the recoverer. A crash after
   `complete`: the app reads the final marker and continues.

The helper passes to the probe the data contract (`PortableUpdateTransaction.DataContract`, which tracks `HistoryService.SchemaVersion` and the `settings.json` format).
A package with another contract is refused before the normal opening. An incompatible data change requires a reviewed migration procedure.

## Recoverer identity (S4)

`Recovery/WinCoreManager.Recover.exe` is outside the manifest and is kept between updates. The signed packager writes
`Recovery/WinCoreManager.Recover.declaration`, with purpose, path, the SHA-256 of the executable, the recovery contract and the SHA-256 of the SPKI, and its 64-byte
P-256 signature. The verifier rebuilds the only accepted text from the file's real hash, from the contract itself and from the pin itself, and checks the signature.
The recoverer never attests to itself.

- The app, before preparing an update, and the helper, already holding the lock, refuse the replacement if the declaration is missing, differs or has another contract.
- The message for an interrupted update points to the local recoverer only when the declaration matches. Otherwise it directs the user to a new verified copy from
  [RECUPERACAO-RECOVERY.md](../tasks/RECUPERACAO-RECOVERY.md).
- `PortableReleaseVerifier` and `--verify-wincore-release` require a valid declaration in the ZIP.
- Limit: with the app and the helper also compromised in the same folder, there is no local anchor. The independent anchor is the manual bootstrap: SHA-256 of the ZIP and
  SPKI fingerprint through an authenticated channel, extraction to a new folder and copy of `Data/` and `settings.json`. Without production Authenticode, Windows does not
  verify the recoverer before running it.

## Installed-edition laboratory (real Splash and UAC)

The `--update-lab` mode of the [VisualHarness](../tools/VisualHarness/UpdateLab.cs) runs the real Splash and `SelfUpdateViewModel` of the installed edition. The release comes
from the process memory, and the GitHub client does not access the network. The signatures use a P-256 key generated on each run and discarded at the end, so the official
key and the distributed app do not change. The harness is outside the solution and the packages, and the published app has no equivalent parameter.

- By default, the `--uac dry-run` mode logs the elevation request, responds as a UAC refusal and runs nothing.
- The `--uac real` mode opens the verified installer with `runas`. It only works in Windows Sandbox or with `--confirm-disposable-machine <computer name>`. The harness refuses
  to run from an elevated process, and in real mode the choice on the Splash is always made by a person.
- `--decision-timeout`, `--simulate-logon`, `--tamper` and `--lang` reproduce the 60-second deadline, the opening through the Windows logon, the tampered installer and the language.
- Each run writes a log to `--out`, with the phases, the elevation request, the SHA-256 of the staged file and the final state.

Never use the real mode on a computer with a WinCore installation that must be kept. The homologation script accompanies each candidate.

## Criteria for the first production candidate

- Provisioning carried out personally by the owner. The owner confirms the SPKI fingerprint, the restoration proof and custody, and expressly authorizes the assembly of
  the candidate.
- A new version higher than `1.0.0-rc.14`, an approved channel and a new output directory. Preserve the artifacts distributed before and generate the four new files from the
  approved source tree.
- Production SPKI embedded by the packager in the app and the helper, signatures verified with the approved SPKI, valid checksums and release verification with exit code 0.
- Repetition of the manual bootstrap with the production artifact, and of the update rehearsal between eligible copies with fictitious data. Include consent, data
  preservation, reopening and controlled rollback. The real update on the main computer and the publication require specific authorizations.

## Remaining risks

- The initial bootstrap depends on checking the hash through an independent authenticated channel. The current pin requires a new bootstrap in case of rotation. Old copies
  with one pin keep trusting it.
- P-256 authenticates the WinCore ZIP and manifest. Windows' Authenticode trust mechanism remains independent.
- A 264-character manifest path in the rehearsal staging failed on opening through Win32. The same laboratory passed with a shorter `TEMP`. Use a short-path local folder for
  the portable build and for homologation.
- DFC-01 (stack overflow): the mechanism was reproduced and fixed. A repeated failure during layout reopened the global error dialog inside its own modal loop, until the
  stack was exhausted. Now the dialog appears once and the app closes if the failure persists. The exception that triggered the crash in rc.6 was not captured.
- DFC-02 (missing-file dialog): still without a proven cause. The text corresponds to a `FileNotFoundException` without a path, which WPF throws when DirectWrite does not open
  a font file and which `Win32Marshal` also raises for handle operations without a name. In homologation, run the first execution with
  `tools/Start-WinCoreDiagnostics.ps1` to record the stack.
