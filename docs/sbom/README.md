# Distribution component inventory

The preliminary CycloneDX 1.6 SBOM for v1.0.0 was generated from the portable ZIP and the installer of the
[public release v1.0.0](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0), with commit
`90175d83440b0238fa0f953ba3f30f92482d9473`. Both match `SHA256SUMS.txt` and the authenticated distribution manifest. The version of the
direct references and of the pinned runtime matches the input code of the time. The composition remains marked as incomplete. The
preliminary inventory and the gap report of the v1.0.1 candidates were preserved as historical evidence in the external archive of the
1.1.3 documentation cleanup.

| Scope | Components and evidence |
| --- | --- |
| Application, ZIP and EXE | NuGet dependencies and resolved graph in `WinCoreManager.deps.json`, including transitive ones. .NET and Windows Desktop/WPF 10.0.15 runtimes, including native binaries. `e_sqlite3.dll` comes from the SQLite 3.53.4 package. The WebView2 SDK includes assemblies 1.0.4370.26 and `WebView2Loader.dll` x64. The browser runtime is external. |
| Helpers | SensorHost is a framework-dependent bundle. SensorSetup is a Native AOT binary. WinCoreManager.Update and the portable recoverer are self-contained bundles and are in the ZIP. The inventory records the SHA-256 of the four files. The dependencies and versions embedded in these bundles must be reconciled with the project outputs. |
| Embedded content | WinCore includes localizations, its own icon, the App Center local art, the VSCodium icon, the `bootstart.mp3` and `success.mp3` effects, the WebGL2 benchmark derived from StellarHub, and Blender Open Data 4.5.0 (CC0). LibreHardwareMonitor 0.9.6 embeds PawnIO 0.1.6 modules (LGPL-2.1-or-later). The origin and license per file still need to be closed where the notices are insufficient. [Third-party notices](../../THIRD-PARTY-NOTICES.md) |
| Installer | The EXE includes the Inno Setup 7.1.1 x64 engine and the wizard art in `installer/assets/`. The detailed identification of the engine's own files and the origin of the art must be checked against the final setup. Extraction and the parity gate check the relationship between the EXE and ZIP payloads. |
| Optional or provided by Windows | WebView2 Runtime, PawnIO 2.2.0 driver, NVIDIA NVML, Windows tools (including WinGet), system fonts and installers obtained on demand. These binaries are not part of the distributed inventory. |
| Build, tests and CI | .NET SDK 10.0.404, Inno Setup 7.1.1 x64 compiler, Windows SDK/MSVC for Native AOT, xUnit, Test SDK and their transitive dependencies, VisualHarness, verifiers and GitHub Actions. Inventory separately from `global.json`, the registered environment, the test `project.assets.json` files and the workflow. The Inno compiler belongs to this scope, while its engine belongs to the distributed EXE. |

## Generate in Step 06

1. Use the matching EXE and ZIP of an identified build. Record the approved Git SHA and the compiler actually used. Before the inventory, run the
   existing parity, provenance and integrity gates that apply to the candidate or release. The generator receives the identity of these artifacts as input.
   Provenance verification happens in those gates.
2. Run with Python 3.11 or higher. Replace the variables with absolute paths and the build identification. The result is deterministic for the same inputs.
   `--file-hashes` includes a SHA-256 record for each file in the ZIP.

```powershell
python tools/New-DistributionSbom.py --portable $zip --setup $exe --commit $sha `
  --inno-version $innoVersion --file-hashes --output $sbom
```

3. Compare the `.deps.json` with the libraries and runtime assets actually present. Preserve `project.assets.json`, `.deps.json` and publish logs of the app and the
   helpers before bundling. Reconcile the internal entries of the bundles with these outputs. Check the EXE inventory against the pipeline's extraction and parity report,
   and include the engine and the art that exist only in the installer. Review embedded resources and license files against the corresponding commit. Check the origin
   of each package against the upstream repository and its NuGet metadata.
4. Validate against the [CycloneDX 1.6 JSON schema](https://cyclonedx.org/schema/bom-1.6.schema.json) and its references. Check unique references, the integrity of the
   relationships, versions, licenses and the repeatability of the result. Keep `incomplete` while gaps remain, and record them together with the SBOM. Keep the initial
   result and the reconciled inventory as evidence of the same build.
5. Store the SBOM in the build and release evidence. If publishing it alongside the binaries is proposed, obtain the owner's decision. Publishing it as a ninth asset requires
   reviewing the list of names, checksums, verifiers and the remote count and digest check in the menu and the publisher. The eight official assets remain the current
   contract. [Publication manual](../RELEASE-MENU.md)
