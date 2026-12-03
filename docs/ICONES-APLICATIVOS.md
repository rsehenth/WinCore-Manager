# Verificação de ícones de aplicativos instalados

O WinCore Manager resolve ícones reais dos aplicativos nas abas **Inicializar** e **Desinstalador**
com um resolvedor genérico, movido por dados do próprio Windows — nenhuma lista de aplicativos
específicos está embutida. A cadeia, na ordem:

1. `DisplayIcon` do Registro (chaves de desinstalação).
2. `ProductIcon` do produto MSI (Windows Installer).
3. Executável do próprio programa na pasta de instalação (nível superior, depois um nível de
   subpastas — layout Squirrel/Electron, em que o `Update.exe` fica na raiz e o aplicativo em
   `app-versão\`).
4. Executável do comando de desinstalação (por último: é o ícone do desinstalador, não do app).
5. Manifesto AppX/MSIX do pacote (`Square44x44Logo` → `Square150x150Logo` → logo do pacote),
   selecionando a aplicação pelo `Application Id` quando o manifesto tem várias, e escolhendo a
   melhor variante física entre `scale-*`, `targetsize-*` e `altform-*`.
6. Correlação da entrada de inicialização: executável citado nos argumentos (`--processStart
   Discord.exe`), nome do próprio launcher e título da entrada, buscados perto do launcher, e por
   último casamento único com o inventário de programas instalados.
7. Iniciais (monograma) quando nada acima resolve — nunca um ícone genérico fabricado para
   entradas de inicialização, e nunca o ícone de PowerShell/CMD/instaladores/atualizadores.

Toda a cadeia é somente leitura: nenhum programa é executado, nenhum comando do Registro é
interpretado, nenhuma DLL de terceiros é carregada como código, e nenhuma ACL é alterada (a pasta
`WindowsApps` é lida com as permissões normais de usuário).

## Auditoria na máquina atual

```powershell
tools\VisualHarness\bin\Debug\net10.0-windows\VisualHarness.exe --icon-audit 1 --out <pasta>
```

Gera, somente leitura:

| Arquivo | Conteúdo |
| --- | --- |
| `audit-summary.tsv` | uma linha por lista: `encontrados · com ícone · monograma` |
| `audit-programs.tsv` | programas instalados com fonte usada e motivo do monograma |
| `audit-startup.tsv` | entradas Run/pastas com fonte (`AlvoDireto`/`Correlacao`) |
| `audit-packages.tsv` | pacotes Appx com motivo detalhado por estágio |

## Verificação automatizada em qualquer máquina

```powershell
$env:WINCORE_PROBE_FUNCTIONAL_READS = "1"
dotnet test tests\WinCoreManager.Tests --filter "FullyQualifiedName~RealIconCoverageTests"
```

Executa a mesma medição contra o inventário local e reprova quando a cadeia genérica deixa de
resolver casos que o Windows resolve: ≥85% dos programas não-MSI com ícone, ≥80% dos pacotes Appx
com logo do manifesto, ≥95% das entradas Run cujo comando aponta para um executável real. Os TSVs
ficam em `%TEMP%\wincore-icon-coverage-*.tsv` para diagnóstico.

Testes unitários (`IconResolutionTests`) cobrem o resolvedor com fixtures sintéticos — manifesto
com várias aplicações, variantes de recursos, layouts Squirrel, comandos sem aspas — sem depender
dos aplicativos instalados na máquina de teste.
