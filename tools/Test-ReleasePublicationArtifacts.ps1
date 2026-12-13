<#
.SYNOPSIS
Tests the artifact gate against a local fixture signed with a disposable key.
.DESCRIPTION
Use the throwaway signer that built the fixture. Only temporary fixture copies are changed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [string] $PublicKey,
    [Parameter(Mandatory)] [string] $DisposableSigner,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-f]{40}(?:-dirty)?$')] [string] $Commit,
    [ValidateSet('SignedCandidate', 'SignedPublished')] [string] $Mode = 'SignedCandidate',
    [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $ApprovedSpkiSha256,
    [string] $MatchingSignedCandidateDirectory,
    [string] $Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$gate = Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1'
$portableName = "WinCoreManager-$Version-win-x64-portable.zip"
$sourceName = "WinCoreManager-$Version-source.zip"
$names = @($portableName, "$portableName.sig", $sourceName)
$setupName = "WinCoreManager-$Version-win-x64-setup.exe"
$distributionName = "WinCoreManager-$Version-win-x64-distribution.txt"
if (Test-Path -LiteralPath (Join-Path $ReleaseDirectory $setupName)) {
    $names += $setupName, "$setupName.sig", $distributionName, "$distributionName.sig"
}
$root = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "wincore-s1-$([guid]::NewGuid().ToString('N'))")).FullName

function Invoke-Gate([string] $Directory, [string] $Key = $PublicKey) {
    $proof = @{}
    if ($ApprovedSpkiSha256) { $proof.ApprovedSpkiSha256 = $ApprovedSpkiSha256 }
    & $gate -ReleaseDirectory $Directory -Mode $Mode -Version $Version -ExpectedCommit $Commit -PortablePublicKeyFile $Key -Dotnet $Dotnet @proof
}

function New-Fixture([string] $Name, [scriptblock] $Mutate, [string] $ExpectedFailure, [string] $Key = $PublicKey) {
    $dir = (New-Item -ItemType Directory -Path (Join-Path $root $Name)).FullName
    foreach ($asset in $names) { Copy-Item -LiteralPath (Join-Path $ReleaseDirectory $asset) -Destination $dir }
    $zip = Join-Path $dir $portableName
    $proof = "$zip.sig"
    & $Mutate $zip $proof (Join-Path $dir $sourceName)
    $lines = foreach ($asset in $names) {
        $path = Join-Path $dir $asset
        if (Test-Path -LiteralPath $path) {
            "$((Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant())  $asset"
        }
    }
    [IO.File]::WriteAllLines((Join-Path $dir 'SHA256SUMS.txt'), [string[]] $lines)
    try { $null = Invoke-Gate $dir $Key }
    catch {
        if ($_.Exception.Message -notmatch $ExpectedFailure) { throw }
        Write-Host "PASS $Name"
        return
    }
    throw "Expected refusal: $Name"
}

function Set-ZipEntry($Archive, [string] $Name, [byte[]] $Bytes) {
    $Archive.GetEntry($Name).Delete()
    $stream = $Archive.CreateEntry($Name, [IO.Compression.CompressionLevel]::Optimal).Open()
    try { $stream.Write($Bytes, 0, $Bytes.Length) }
    finally { $stream.Dispose() }
}

function Sign-TestArchive([string] $Zip, [string] $Proof) {
    & $DisposableSigner $Zip $Proof
    if ($LASTEXITCODE -ne 0) { throw 'Fixture signing failed.' }
}

try {
    $null = Invoke-Gate $ReleaseDirectory
    Write-Host 'PASS correctly signed portable release'
    New-Fixture 'divergent-source-commit' {
        param($zip, $proof, $source)
        $archive = [IO.Compression.ZipFile]::Open($source, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $marker = "WinCoreManager-$Version-source/SOURCE-COMMIT.txt"
            Set-ZipEntry $archive $marker ([Text.Encoding]::ASCII.GetBytes(('0' * 40) + [char]10))
        } finally { $archive.Dispose() }
    } 'SOURCE-COMMIT.txt differs'
    if ($Mode -eq 'SignedPublished') {
        New-Fixture 'modified-source-content-at-same-commit' {
            param($zip, $proof, $source)
            $archive = [IO.Compression.ZipFile]::Open($source, [IO.Compression.ZipArchiveMode]::Update)
            try { Set-ZipEntry $archive "WinCoreManager-$Version-source/README.md" ([byte[]]@(1, 2, 3)) }
            finally { $archive.Dispose() }
        } 'Source ZIP entry differs'
        if ($MatchingSignedCandidateDirectory) {
            # Use the same SHA, version and disposable key. Keep the verified source ZIP unchanged.
            New-Fixture 'candidate-as-published' {
                param($zip, $proof)
                Copy-Item -LiteralPath (Join-Path $MatchingSignedCandidateDirectory $portableName) -Destination $zip -Force
                Copy-Item -LiteralPath (Join-Path $MatchingSignedCandidateDirectory "$portableName.sig") -Destination $proof -Force
            } 'Unexpected name, version, commit or build channel in WinCoreManager'
        }
    }
    New-Fixture 'missing-portable' { param($zip) [IO.File]::Delete($zip) } 'Expected exactly'
    New-Fixture 'missing-signature' { param($zip, $proof) [IO.File]::Delete($proof) } 'Expected exactly'
    New-Fixture 'invalid-p1363' { param($zip, $proof) [IO.File]::WriteAllBytes($proof, [byte[]]::new(64)) } 'Invalid P-256 signature for portable ZIP'
    New-Fixture 'incorrect-p1363-length' { param($zip, $proof) [IO.File]::WriteAllBytes($proof, [byte[]]::new(63)) } 'Invalid P-256 signature for portable ZIP'
    New-Fixture 'tampered-zip' {
        param($zip, $proof)
        $out = [IO.File]::Open($zip, [IO.FileMode]::Append)
        try { $out.WriteByte(1) } finally { $out.Dispose() }
    } 'Invalid P-256 signature for portable ZIP'

    # A fixed public-only secp256r1 key. Its private scalar is neither needed nor used.
    $otherKey = Join-Path $root 'other.spki.b64'
    [IO.File]::WriteAllText($otherKey, 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEaxfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpZP40Li/hp/m47n60p8D54WK84zV2sxXs7LtkBoN79R9Q==')
    $wrongKeyFailure = if ($ApprovedSpkiSha256) { 'SPKI differs from the approved fingerprint' } else { 'Invalid P-256 signature for portable ZIP' }
    New-Fixture 'wrong-approved-public-key' {} $wrongKeyFailure -Key $otherKey
    New-Fixture 'invalid-internal-signature-with-valid-outer-signature' {
        param($zip, $proof)
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Update)
        try { Set-ZipEntry $archive 'WinCoreManager/WinCoreManager.package.sha256.sig' ([byte[]]::new(64)) }
        finally { $archive.Dispose() }
        Sign-TestArchive $zip $proof
    } 'Invalid signed internal manifest.'
    New-Fixture 'different-embedded-helper-public-key' {
        param($zip, $proof)
        $prefix = 'WinCoreManager/'
        $helper = 'WinCoreManager.Update.exe'
        $manifest = $prefix + 'WinCoreManager.package.sha256'
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $memory = [IO.MemoryStream]::new()
            $stream = $archive.GetEntry($prefix + $helper).Open()
            try { $stream.CopyTo($memory); $original = $memory.ToArray() }
            finally { $stream.Dispose(); $memory.Dispose() }
            $bytes = [Text.Encoding]::GetEncoding(28591)
            $data = $bytes.GetString($original)
            $pin = [IO.File]::ReadAllText($PublicKey).Trim()
            if (!$data.Contains($pin)) { throw 'Could not locate the helper SPKI in the fixture.' }
            $changed = $bytes.GetBytes($data.Replace($pin, [IO.File]::ReadAllText($otherKey)))
            Set-ZipEntry $archive ($prefix + $helper) $changed
            Set-ZipEntry $archive ($prefix + 'Recovery/WinCoreManager.Recover.exe') $changed

            $sha = [Security.Cryptography.SHA256]::Create()
            try {
                $hash = ([BitConverter]::ToString($sha.ComputeHash($changed))).Replace('-', '').ToLowerInvariant()
                $keyDigest = ([BitConverter]::ToString($sha.ComputeHash([Convert]::FromBase64String($pin)))).Replace('-', '')
            }
            finally { $sha.Dispose() }
            # Re-issue a valid S4 recovery declaration so this case still reaches the embedded-SPKI check.
            $declaration = Join-Path $root 'declaration'
            [IO.File]::WriteAllText($declaration, "wincore-recovery-declaration/1`nexecutable=Recovery/WinCoreManager.Recover.exe`n" +
                "sha256=$($hash.ToUpperInvariant())`nrecovery-contract=1`npublisher-key-sha256=$keyDigest`n", [Text.UTF8Encoding]::new($false))
            Sign-TestArchive $declaration "$declaration.sig"
            Set-ZipEntry $archive ($prefix + 'Recovery/WinCoreManager.Recover.declaration') ([IO.File]::ReadAllBytes($declaration))
            Set-ZipEntry $archive ($prefix + 'Recovery/WinCoreManager.Recover.declaration.sig') ([IO.File]::ReadAllBytes("$declaration.sig"))
            $reader = [IO.StreamReader]::new($archive.GetEntry($manifest).Open())
            try { $rows = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $rows = [regex]::Replace($rows, '(?m)^[0-9a-f]{64}  WinCoreManager[.]Update[.]exe(?=\r?$)', "$hash  $helper")
            $updatedManifest = Join-Path $root 'manifest'
            $updatedProof = Join-Path $root 'manifest.sig'
            [IO.File]::WriteAllText($updatedManifest, $rows, [Text.UTF8Encoding]::new($false))
            Sign-TestArchive $updatedManifest $updatedProof
            Set-ZipEntry $archive $manifest ([IO.File]::ReadAllBytes($updatedManifest))
            Set-ZipEntry $archive "$manifest.sig" ([IO.File]::ReadAllBytes($updatedProof))
        }
        finally { $archive.Dispose() }
        Sign-TestArchive $zip $proof
    } 'Embedded SPKI mismatch in WinCoreManager.Update'
    New-Fixture 'recovery-image-without-matching-declaration' {
        param($zip, $proof)
        $name = 'WinCoreManager/Recovery/WinCoreManager.Recover.exe'
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $memory = [IO.MemoryStream]::new()
            $stream = $archive.GetEntry($name).Open()
            try { $stream.CopyTo($memory); $data = $memory.ToArray() } finally { $stream.Dispose(); $memory.Dispose() }
            $data[$data.Length - 16] = $data[$data.Length - 16] -bxor 1
            Set-ZipEntry $archive $name $data
        }
        finally { $archive.Dispose() }
        Sign-TestArchive $zip $proof
    } 'Invalid P-256 recovery declaration'
}
finally {
    $item = Get-Item -LiteralPath $root
    if ($item.Parent.FullName -ieq (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\') -and
        $item.Name -cmatch '^wincore-s1-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $item.FullName -Recurse -Force
    }
}
