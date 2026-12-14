# Verify a WinCore Manager release

Download the files for one version from the [official GitHub Releases](https://github.com/rsehenth/WinCore-Manager/releases). ECDSA P-256 signs the setup EXE, the portable ZIP and the distribution manifest. The manifest links the release version and Git commit to the SHA-256 digests of the EXE and both ZIP archives.

| Check | What it verifies |
| --- | --- |
| SHA-256 | The downloaded file contains the same bytes as the file described by a trusted checksum. |
| ECDSA P-256 | The signatures match the publisher's public key. The updater uses its embedded public key to authenticate downloads before handing off either distribution to its update flow. The portable flow also verifies its signed file manifest. |
| Authenticode | Windows can verify a binary's signing certificate chain. The official v1.0.0 setup has no Authenticode signature. This remains a future goal for WinCore Manager, with no implementation date. |
| SmartScreen | Windows evaluates the reputation of downloads and publishers. The WinCore distribution signature does not supply SmartScreen reputation. [Microsoft's documentation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) |

## Compare the checksum

Run the following command in the download directory with the actual filename. This example uses the v1.0.0 installer. Compare the complete digest with the entry for that file in `SHA256SUMS.txt` from the same release.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\WinCoreManager-1.0.0-win-x64-setup.exe
```

## Verify signatures and provenance

Use the verifier from a trusted checkout of the [official source](https://github.com/rsehenth/WinCore-Manager). It reads the release files without launching the downloaded installer or app. Save this public SPKI (DER encoded as Base64) to `public-spki.txt`. Confirm its fingerprint using a project reference you already trust. A key supplied alongside a download alone cannot establish who signed it.

```text
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAETwMoa8si6v0m7qNLJJa5FNFwuuWt/H57Apohh2AkJ08d7a5tjjeY1ctno/uwtClgrX75VM4bRXr5iZJumBrthw==
```

The example assumes that the v1.0.0 release files and the public SPKI are in `C:\Downloads\WinCore-1.0.0`. For another release, use its version, independently confirmed public-key fingerprint and full commit from the official tag.

```powershell
$downloads = 'C:\Downloads\WinCore-1.0.0'
$stem = Join-Path $downloads 'WinCoreManager-1.0.0'
$fingerprint = 'a6e9e27f7baa59311e5cb1a322d378de99b2ca5e171bded262451ddbe70cfd9a'
$commit = '90175d83440b0238fa0f953ba3f30f92482d9473'
dotnet run --project .\tools\PortableReleaseVerifier -c Release -- `
  "$stem-win-x64-portable.zip" (Join-Path $downloads 'public-spki.txt') `
  $fingerprint '1.0.0' $commit Published "$stem-win-x64-setup.exe" `
  "$stem-win-x64-distribution.txt" "$stem-source.zip"
```

A successful run verifies the signatures, the version and commit in the distribution manifest, the portable layout, and the embedded build identity of the app and updater. Independently compare the commit against the official tag and its GitHub Actions result. Stop if a checksum or verification fails.

- [Release and provenance controls](docs/RELEASE-MENU.md)
- [Updater verification and formats](docs/UPDATER-P256.md)
- [SmartScreen background](docs/SIGNING.md)
- [Report a security issue privately](SECURITY.md)
