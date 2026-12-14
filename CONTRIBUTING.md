# Contributing to WinCore Manager

Contributions in English or Portuguese are welcome.

## Workflow

1. Open an issue describing the problem or proposal before starting large changes.
2. Fork the repository and create a dedicated branch.
3. Build and test on Windows with the .NET 10 SDK (see [Build from source](README.md#build-and-test-locally)).
4. Keep all three UI localization catalogs synchronized when changing interface text:
   - `src/WinCoreManager/Localization/Strings.resx` (pt-BR)
   - `src/WinCoreManager/Localization/Strings.en-US.resx` (en-US)
   - `src/WinCoreManager/Localization/Strings.es.resx` (es-ES)
5. Complete the checklist in [the pull request template](.github/PULL_REQUEST_TEMPLATE.md) when opening a PR.

## Testing and safety rules

- Tests must use fixtures and fakes. They must never install, update, or uninstall software or modify real system settings.
- Do not include personal data, unredacted logs, databases, serial numbers, or credentials in issues, commits, or screenshots.
- Report security issues privately according to [SECURITY.md](SECURITY.md), never in public issues or PRs.

## Community and governance

- [Code of Conduct](CODE_OF_CONDUCT.md)
- [Support](SUPPORT.md)
- [Public Roadmap](ROADMAP.md)
- [Security Policy](SECURITY.md)

## Licensing

Contributions to the combined project are licensed under the [GNU General Public License v3.0](LICENSE). Changes to upstream-derived files preserve the applicable notices and license headers documented in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [`distribution/Licencas/`](distribution/Licencas/).
