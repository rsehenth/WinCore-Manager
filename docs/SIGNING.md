# Code signing and the SmartScreen warning

## What the warning is

When the WinCore Manager executable is opened for the first time after being downloaded, Windows may show **"Windows protected
your PC"** — **Microsoft Defender SmartScreen** blocks the start of an "unrecognized" application. This is the SmartScreen
**reputation** warning:

- It appears for binaries **without an Authenticode signature** that arrive with the Mark of the Web and that do not yet have an
  installation history known to Microsoft's reputation service.
- **It is not malware detection** and does not indicate that anything was found in the file.
- While the binaries are unsigned, this warning is the expected Windows behavior.
- **No change to the application hides or bypasses this warning — and none will be made.** The only legitimate solution is to sign
  the code and build download reputation.

## Legitimate path to remove the warning

1. **Code-signing certificate (Authenticode)**:
   - **SignPath Foundation** — free for open-source projects (the same path used by similar projects). Requires an application and
     approval; signing happens in SignPath's infrastructure from CI builds.
   - **OV certificate** (Organization Validation) from a commercial CA — SmartScreen reputation **accumulates over time and with the
     number of downloads**.
   - **EV certificate** (Extended Validation) — **does not guarantee immediate reputation**: Microsoft changed SmartScreen's behavior,
     and today even EV-signed binaries go through a period of building reputation. EV signing reduces friction and improves publisher
     identification, but **does not automatically remove the warning** on the first version.
2. **Signing of all published binaries**: the release script already signs and verifies `WinCoreManager.exe`,
   `WinCoreManager.dll`, `WinCoreManager.Update.exe`, `WinCore.SensorSetup.exe` and `WinCore.SensorHost.exe` (`signtool sign /fd
   SHA256` + HTTPS timestamp + `signtool verify /pa /all /tw`), provided the signing parameters are supplied. Without a certificate,
   the release remains unsigned — and says so.
3. **Reputation**: consistent signing plus growing downloads build reputation; the warning decreases and eventually disappears over
   time. **There is no promise that the warning will be removed immediately.**

## How to run a signed release

On the publisher's environment (certificate in `Cert:\CurrentUser\My`, with a private key and the Code Signing EKU), confirmed by the
certificate's SHA-256 fingerprint:

```powershell
tools\New-PortableRelease.ps1 `
  -SignTool "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe" `
  -CodeSigningThumbprint <thumbprint-sha1> `
  -PublisherCertificateSha256 <sha256-of-the-certificate> `
  -TimestampUrl https://timestamp.digicert.com `
  -PublishedBuild
```

The script **fails the release** if signing is configured and any binary comes out without a valid signature or with an unexpected
signer or timestamp (`Confirm-ProductionSignature`).

## Verifying a download

Verification steps for users — checksums, the ECDSA P-256 release signatures and the verifier command — are documented in
[CODE_SIGNING.md](../CODE_SIGNING.md). This page covers only the SmartScreen background and the publisher's signing path. For an
Authenticode-signed release, the **Digital Signatures** tab in the file's Properties shows the signature.

The P-256 release signature is a `.zip.sig` file published next to the ZIP. It is verified with the public key embedded in the application; see [Updater P-256](UPDATER-P256.md).

## References

- Microsoft documentation on SmartScreen and application reputation.
- `tools/New-PortableRelease.ps1` — signing and verification pipeline.
- [Updater P-256](UPDATER-P256.md) — update signing (WinCore's own channel).
- The project's signing policy: see `SECURITY.md`.
