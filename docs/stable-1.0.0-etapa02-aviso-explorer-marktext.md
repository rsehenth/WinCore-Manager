# Etapa 02 do Stable · Aviso do Corrigir Explorer e MarkText

A Etapa 02 adiciona o aviso localizado ao lado do botão que reinicia o Explorer, na Manutenção, e
cadastra o MarkText na Central de Apps. A versão declarada permanece `1.0.0-rc.27` e o Desinstalador
Avançado da Etapa 01 não foi alterado.

## Alterações

- **Cartão "Problemas com a barra de tarefas?".** O aviso fica imediatamente à direita do botão, na
  mesma linha, com a geometria `Icon.Warning` desenhada em `WarningBrush` (âmbar do tema) e a legenda
  em `CaptionText`. O texto quebra dentro do espaço restante do cartão e cabe em até duas linhas da
  legenda, sem aumentar a altura de forma perceptível. O cartão continua com um único botão e uma
  única imagem.
- **Nada muda no comportamento.** O botão mantém o comando `RestartExplorerCommand`, a confirmação
  `Maintenance.Explorer.ConfirmTitle`/`ConfirmMessage`, a verificação de segurança da reinicialização,
  o `AutomationProperties.Name` e o foco por teclado. Nenhuma linha da lógica do Explorer foi tocada.
- **Localização.** `Maintenance.Explorer.Warning` existe em PT-BR e EN-US, com as frases aprovadas.
- **MarkText no catálogo.** Entrada em `EssentialAppCatalog` com categoria Produtividade, origem
  GitHub, nota opcional e fabricante `Jocs`. `AppCenterCatalog` mapeia `marktext` para
  `MarkText.MarkText` na fonte `winget`, sem identidade curada, sem versão fixa e sem downloader
  próprio. Instalação, seleção individual, lote, kits, fila, histórico, progresso, cancelamento,
  falhas e detecção usam o pipeline que já existia.
- **Logo fornecido pelo proprietário.** `mark-text.png` (1025×1025, RGBA) foi reduzido a PNG RGBA
  256×256 com reamostragem Lanczos em alfa pré-multiplicado, sem metadados, sem recolorir nem
  distorcer. O recurso entra por `Assets/AppLogos/marktext.png`, pela chave `Art.app.marktext` em
  `Themes/Icons.xaml` e pelo glob de recursos do projeto. O arquivo original permaneceu preservado
  fora do repositório. Nenhum caminho absoluto é usado em tempo de execução.
- **Contadores.** O catálogo recomendado passa de 74 para 75 aplicativos; Produtividade passa de 3
  para 4. Categoria, subtítulo, filtro de pesquisa e About derivam do catálogo em tempo de execução.

## Metadados WinGet confirmados

`winget show --id MarkText.MarkText --exact --source winget` em 2026-12-12:

| Campo | Valor |
| --- | --- |
| Nome | MarkText |
| Package ID | `MarkText.MarkText` |
| Versão publicada | 0.24.0 |
| Fornecedor | Jocs |
| Licença | MIT |
| Moniker | marktext |
| Instalador | `nullsoft`, `marktext-win-x64-0.24.0-setup.exe` |
| Página inicial | https://github.com/marktext |
| Repositório | https://github.com/marktext/marktext |

O catálogo não fixa a versão: a instalação usa a versão publicada na fonte `winget` no momento da
execução.

## Logo incorporado

- Recurso: `src/WinCoreManager/Assets/AppLogos/marktext.png` — 256×256, RGBA, 18.983 bytes.
- SHA-256 do original fornecido (`mark-text.png`): `53e9fb3cfe5efb2ca0e77ad7dcbf56835373ae797d36a87479f207ed8a8d90d4`.
- SHA-256 do recurso incorporado: `cdd29e9d1d700df580abe9032a649139fe638de31c76a1e8e153de39e6a8071b`.
- Transparência preservada: alfa com valores 0 e 255 e bordas parciais; nenhum fundo opaco criado.
- Os bytes exatos do PNG aparecem dentro de `WinCoreManager.dll` publicado, junto da referência
  `Assets/AppLogos/marktext.png`.

## Testes

- `StableEtapa02Tests` (11 casos) cobre: texto PT-BR/EN-US, posição à direita do botão, ausência de
  botão ou imagem extras, vínculo do comando e nome de automação preservados, quebra de texto sem
  estouro nos temas Claro e Escuro em 1100 e 700 px, ícone âmbar do tema, altura limitada a duas
  linhas, descrições exatas nos dois idiomas, cadastro e identidade WinGet, ausência de downloader
  próprio, logo incorporado e declarado uma única vez, pesquisa sem duplicidade em três grafias,
  contadores de catálogo e de categoria, e detecção de instalação pelos inventários compartilhados.
- Regressões pertinentes de Central de Apps, localização, temas, ícones, App Hub, About, auditorias e
  Nebula: **785 aprovados, zero falhas, zero ignorados** em `dotnet test -c Release` (log e TRX nas
  evidências). Em Debug, as mesmas áreas foram executadas em duas passagens (626 e 168 aprovados) e a
  nova suíte, isolada, aprovou os 11 casos.
- Nenhum teste instala o MarkText: o stub de `IAppWinGet` lança exceção se a instalação for tentada.
- Nenhum teste reinicia o Explorer: a reinicialização real não é exercitada; o vínculo do comando e a
  confirmação existentes são verificados sem executar o comando.

## Builds

Quatro builds Release independentes com `-warnaserror --no-incremental`, todos com zero avisos e zero
erros:

| Build | Resultado |
| --- | --- |
| `WinCoreManager` | 0 avisos, 0 erros |
| `WinCoreManager.Update` | 0 avisos, 0 erros |
| `WinCore.SensorHost` | 0 avisos, 0 erros |
| `WinCore.SensorClient` | 0 avisos, 0 erros |

O projeto de testes também compilou em Release com `-warnaserror` (8 projetos, zero avisos).

## Portátil de laboratório

Publicação `win-x64` autocontida do app e do atualizador em `staging/stable-etapa02/`, sem assinatura,
empacotada com o diretório `WinCoreManager/` e o manifesto interno `WinCoreManager.package.sha256`.

- Pacote: `WinCoreManager-1.0.0-rc.27-etapa02-lab-portable.zip` — 77.834.489 bytes, 276 arquivos.
- Manifesto interno: 312 entradas verificadas após extrair o ZIP, **zero divergências**.
- `WinCoreManager.exe` e `WinCoreManager.Update.exe` presentes; nenhum `.pdb` no pacote.
- SHA-256 do ZIP: `856c329fbc5ccd741992b1aa49571eba740bce950fd11aca0870ca17cd22a7de`.
- Cópia em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa02\etapa02-candidato\` com `SHA256SUMS.txt`.

Limitações do portátil: sem `Recovery/`, sem `settings.json`, sem assinatura ECDSA P-256 e sem o
manifesto externo de publicação. O candidato serve para inspeção e smoke de laboratório, não para
distribuição; o pacote completo é da Etapa 06/08.

## Graphify

`graphify update .` incremental na worktree: 21.431 nós, 69.590 arestas e 603 comunidades, com
`graph.json`, `graph.html` e `GRAPH_REPORT.md` atualizados. O grafo é gerado sem API e está ignorado
pelo Git. Os rótulos das comunidades foram renomeados pelo hub, porque `graphify label` exige LLM e
não havia chave configurada; o log registra o aviso.

## Evidências

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa02`:

- `build-WinCoreManager.log`, `build-WinCoreManager.Update.log`, `build-WinCore.SensorHost.log`,
  `build-WinCore.SensorClient.log` e `build-tests-release.log`.
- `etapa02-release.trx`, `etapa02-release.log` — regressões direcionadas em Release.
- `publish-portable.log`, `publish-helper.log`, `portable-candidate.log`, `portable-validation.log`,
  `portable-logo-embedded.log`.
- `graphify-etapa02.log`.
- `etapa02-candidato/` com o ZIP de laboratório e `SHA256SUMS.txt`.

## Roteiro para homologação do proprietário

1. Abra a Manutenção em PT-BR e em EN-US, nos temas Claro e Escuro. Confira o aviso à direita de
   **Corrigir**, sem quebra estranha e sem aumentar o cartão; reduza a janela para conferir a quebra
   do texto.
2. Acione **Corrigir**, confira a confirmação existente e cancele. Só prossiga na reinicialização real
   se estiver com problemas reais na barra de tarefas.
3. Na Central de Apps, confirme 75 aplicativos, o MarkText em Produtividade, o logo fornecido e a
   pesquisa por "MarkText".
4. Selecione o MarkText, revise a fila e cancele antes de instalar. Em uma máquina descartável,
   instale pelo WinGet, confirme o estado "instalado" e teste o histórico.
5. Nada de push, PR, merge, tag, assinatura ou publicação nesta etapa.

Próxima atividade, após autorização do proprietário. Etapa 03 — Modal de Saúde dos Discos, com Sonnet 5.5.
