# Inventário de componentes da distribuição

O CycloneDX 1.6 preliminar da v1.0.0 foi gerado do ZIP portátil e do instalador da [release pública v1.0.0](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0), com commit `90175d83440b0238fa0f953ba3f30f92482d9473`. Ambos conferem com `SHA256SUMS.txt` e com o manifesto de distribuição autenticado. A versão das referências diretas e do runtime fixado coincide com o código de entrada da época. A composição permanece marcada como incompleta. O inventário preliminar e o relatório de lacunas dos candidatos v1.0.1 foram preservados como evidência histórica no arquivo externo da limpeza documental da 1.1.3.

| Escopo | Componentes e evidências |
| --- | --- |
| Aplicativo, ZIP e EXE | Dependências NuGet e grafo resolvido no `WinCoreManager.deps.json`, incluindo as transitivas. Runtimes .NET e Windows Desktop/WPF 10.0.15, incluindo binários nativos. `e_sqlite3.dll` vem do pacote SQLite 3.53.4. O WebView2 SDK inclui assemblies 1.0.4370.26 e `WebView2Loader.dll` x64. O runtime de navegador é externo. |
| Auxiliares | SensorHost é um bundle framework-dependent. SensorSetup é um binário Native AOT. WinCoreManager.Update e o recuperador portátil são bundles self-contained e ficam no ZIP. O inventário registra os SHA-256 dos quatro arquivos. As dependências e as versões incorporadas nesses bundles exigem reconciliação com as saídas dos projetos. |
| Conteúdo incorporado | WinCore inclui localizações, ícone próprio, arte local do App Center, ícone VSCodium, efeitos `bootstart.mp3` e `success.mp3`, benchmark WebGL2 derivado do StellarHub e dados Blender Open Data de 4.5.0 (CC0). O LibreHardwareMonitor 0.9.6 incorpora módulos PawnIO 0.1.6 (LGPL-2.1-or-later). A origem e a licença por arquivo ainda precisam ser fechadas onde os avisos são insuficientes. [Avisos de terceiros](../../THIRD-PARTY-NOTICES.md) |
| Instalador | O EXE inclui o motor Inno Setup 7.1.1 x64 e a arte do assistente em `installer/assets/`. A identificação detalhada dos arquivos próprios do engine e a origem da arte precisam ser conferidas contra o setup final. A extração e o gate de paridade conferem a relação entre o payload EXE e ZIP. |
| Opcionais ou fornecidos pelo Windows | WebView2 Runtime, driver PawnIO 2.2.0, NVIDIA NVML, ferramentas do Windows (inclusive WinGet), fontes do sistema e instaladores obtidos sob demanda. Esses binários não integram o inventário distribuído. |
| Build, testes e CI | SDK .NET 10.0.404, compilador Inno Setup 7.1.1 x64, Windows SDK/MSVC para Native AOT, xUnit, Test SDK e seus transitivos, VisualHarness, verificadores e GitHub Actions. Inventariar separadamente a partir de `global.json`, do ambiente registrado, dos `project.assets.json` de testes e do workflow. O compilador Inno pertence a este escopo, enquanto seu motor pertence ao EXE distribuído. |

## Gerar na Etapa 06

1. Use EXE e ZIP correspondentes de uma build identificada. Registre o SHA Git aprovado e o compilador efetivamente usado. Antes do inventário, execute os gates existentes de paridade, procedência e integridade aplicáveis ao candidato ou à release. O gerador recebe a identidade desses artefatos como entrada. A verificação de procedência acontece nesses gates.
2. Execute com Python 3.11 ou superior. Substitua as variáveis pelos caminhos absolutos e pela identificação da build. O resultado é determinístico para as mesmas entradas. `--file-hashes` inclui um registro SHA-256 para cada arquivo do ZIP.

```powershell
python tools/New-DistributionSbom.py --portable $zip --setup $exe --commit $sha `
  --inno-version $innoVersion --file-hashes --output $sbom
```

3. Compare o `.deps.json` com as bibliotecas e assets de runtime efetivamente presentes. Preserve `project.assets.json`, `.deps.json` e logs de publish do app e dos auxiliares antes do bundling. Confronte as entradas internas dos bundles com essas saídas. Confira o inventário do EXE com o relatório de extração e de paridade do pipeline e inclua o motor e a arte que só existem no instalador. Revise recursos incorporados e arquivos de licença contra o commit correspondente. Confira a origem de cada pacote com o repositório upstream e seus metadados NuGet.
4. Valide com o [schema JSON CycloneDX 1.6](https://cyclonedx.org/schema/bom-1.6.schema.json) e suas referências. Confira referências únicas, integridade das relações, versões, licenças e a repetibilidade do resultado. Mantenha `incomplete` enquanto restarem lacunas e registre-as junto ao SBOM. Conserve o resultado inicial e o inventário reconciliado como evidência da mesma build.
5. Guarde o SBOM nas evidências da build e da release. Se for proposta sua publicação junto dos binários, obtenha decisão do proprietário. Publicá-lo como nono asset exige revisar a lista de nomes, checksums, verificadores e a checagem remota de quantidade e digests no menu e no publicador. Os oito assets oficiais continuam sendo o contrato vigente. [Manual de publicação](../RELEASE-MENU.md)
