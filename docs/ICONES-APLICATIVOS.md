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

Executa sobre as linhas reais das ViewModels — o mesmo inventário e a mesma cadeia que a
interface apresenta: Desinstalador (inventário técnico completo, com marcação de componente
técnico), Inicializar (Run 32/64, pastas, tarefas agendadas e Store tasks — as mesmas entradas
contadas pela aba) e todos os pacotes AppX registrados do usuário (todas as classes de pacote,
base fixa de comparação independente do catálogo de apps opcionais). Gera, somente leitura:

| Arquivo | Conteúdo |
| --- | --- |
| `audit-summary.tsv` | totais por lista, incluindo o subconjunto visível (não técnico) do Desinstalador |
| `audit-programs.tsv` | programas com fonte usada, motivo do monograma e sinalização de componente técnico |
| `audit-startup.tsv` | entradas de inicialização com fonte (`AlvoDireto`/`Pacote`/`Correlacao`) |
| `audit-packages.tsv` | pacotes AppX com motivo detalhado por estágio |

## Fallbacks legítimos (por que alguns monogramas permanecem)

A auditoria classifica cada monograma; as categorias observadas são todas casos em que o
próprio Windows não apresenta ícone real:

1. **Componentes técnicos ocultos** (`SystemComponent`/dependências, marcados `tecnico=sim` no
   TSV): a interface só os expõe no filtro avançado, para diagnóstico.
2. **MSI sem `ProductIcon` no banco do Windows Installer** (VC++, .NET, SDKs, Node.js,
   VirtualBox, GitHub CLI...): verificado via `MsiGetProductProperty` — a propriedade está
   vazia no banco; o Painel do Windows também exibe ícone genérico para essas entradas.
3. **Bundles AppX staged** (`_neutral_~_`, sem manifesto de aplicação): não são aplicativos
   instalados; a interface não os lista como apps.
4. **Inbox/system apps e alguns hosts cujo manifesto declara logos que não existem
   fisivamente no pacote** (ex.: `Microsoft.Windows.BioEnrollment`, `MicrosoftOfficeHub` —
   hospedeiro da Store task do Copilot): verificado por acesso direto aos arquivos declarados;
   o Windows renderiza esses ícones de recursos internos do sistema.
5. **Pacotes de jogos da Store com pasta de instalação marcada como reparse point**:
   recusados pela proteção deliberada contra reparse points (seção Segurança abaixo).
6. **Executáveis sem recurso de ícone algum** (serviços de driver, ferramentas de console —
   `SHDefExtractIcon` também não extrai nada para eles).

## Segurança

Somente leitura: nenhum programa é executado, nenhum comando do Registro é interpretado, nenhuma
DLL de terceiros é carregada como código, e nenhuma ACL é alterada. Proteções mantidas:

- Caminhos locais em unidade fixa (`TryLocalPath` recusa UNC/remote e caracteres de caminho).
- Reparse points: rejeitados na validação de pasta/arquivo (caminhada de pais) **e** na abertura
  (`OpenVerifiedFileForRead` abre com `FILE_FLAG_OPEN_REPARSE_POINT` e confere o tipo final).
- Contenção de caminho: o logo do manifesto só resolve dentro da pasta do pacote.
- Conteúdo não confiável: PNG validado por cabeçalho/dimensões/tamanho antes do decode.
- Pin anti-TOCTOU: nas leituras de ícone o pin é best-effort **apenas** quando falha por
  negação de acesso (raiz `WindowsApps`, ACL do TrustedInstaller — caso em que nenhum processo
  do usuário consegue trocar a pasta). Qualquer outra falha do pin — reparse point detectado,
  caminho inválido — continua reprovando a leitura, preservando a proteção original. As rotinas
  de movimentação/backup da Inicializar continuam usando o pin estrito.

## Verificação automatizada em qualquer máquina

```powershell
$env:WINCORE_PROBE_FUNCTIONAL_READS = "1"
dotnet test tests\WinCoreManager.Tests --filter "FullyQualifiedName~RealIconCoverageTests"
```

Executa a mesma medição contra o inventário local e reprova quando a cadeia genérica deixa de
resolver casos que o Windows resolve: ≥85% dos programas não-MSI com ícone, ≥80% dos pacotes Appx
do catálogo opcional com logo do manifesto, ≥70% das entradas Run cujo comando aponta para um
executável real (serviços de driver e ferramentas de console podem não ter ícone algum — o mesmo
limite do shell). Os TSVs ficam em `%TEMP%\wincore-icon-coverage-*.tsv` para diagnóstico.

Testes unitários (`IconResolutionTests`) cobrem o resolvedor com fixtures sintéticos — manifesto
com várias aplicações, variantes de recursos, layouts Squirrel, comandos sem aspas — sem depender
dos aplicativos instalados na máquina de teste.
