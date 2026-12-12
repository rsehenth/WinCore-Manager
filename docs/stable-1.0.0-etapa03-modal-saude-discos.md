# Etapa 03 do Stable · Modal de Saúde dos Discos

A Etapa 03 troca o redirecionamento do botão **Saúde dos Discos**, em Sensores, por um modal próprio.
O usuário permanece em Sensores. A versão declarada continua `1.0.0-rc.27`; o Desinstalador Avançado
(Etapa 01) e a Central de Apps (Etapa 02) não foram alterados.

## Implementação

- **Botão de Sensores.** `SensorPanel.OnShowDiskHealth` chama `DiskHealthWindow.Open`. Ele não chama mais
  `MainViewModel.OpenDiskHealth`, não navega e não toca em `Maintenance.DiskHealthRequested`. A seção
  selecionada, a página, a rolagem, a pausa e a telemetria continuam como estavam, porque nada é recriado.
- **Janela.** `DiskHealthWindow` é uma `Window` modal (`ShowDialog`) cujo `Owner` é a janela principal, no
  mesmo padrão de `WindowsEventsWindow` e `DiskHealthDetailsWindow`: `WindowEffects`, `CenterOwner`,
  `MaxHeight`/`MaxWidth` limitados à área de trabalho e `MinWidth` 360.
- **Janela única.** Uma segunda chamada com o modal aberto só o traz à frente (`IsOpen`).
- **Foco.** `Open` guarda o controle que o abriu (o botão clicado, ou o foco de teclado) e o devolve ao
  fechar.
- **Fechamento.** Botão **Fechar** (`IsCancel`, que também responde ao Esc) e o X da janela. Ao fechar, a
  espera da leitura inicial do cartão é cancelada (`DiskHealthCard.CancelLoading`, chamado em `Closed`).
- **Localização.** `DiskHealth.Window.Title` (Saúde dos Discos · Disk Health) e `DiskHealth.Window.Subtitle`
  (Diagnóstico e informações SMART · Diagnostics and SMART information) nos dois `.resx`. O rótulo em inglês
  do botão (`Sensors.DiskDetails`) passou de "Drive Health" para "Disk Health", igual ao título do modal.

## Estrutura do modal

1. **Cabeçalho.** Ícone de armazenamento, título (nível 1 de cabeçalho para leitores de tela), subtítulo, uma
   linha de estado (visível só quando já há discos, por exemplo durante uma atualização, com
   `LiveSetting=Polite`) e o instante da leitura. À direita, **Atualizar leitura** ligado ao
   `RefreshCommand` do modelo compartilhado, que se desabilita enquanto a leitura roda.
2. **Corpo.** `ScrollViewer` vertical (horizontal desativado) com o `DiskHealthCard` na versão detalhada e
   sem o cabeçalho próprio (`ShowHeader="False"`). Cada disco físico é um cartão com tipo, modelo,
   capacidade, volumes, selo de estado, vida útil (com medidor só quando há percentual), temperatura com
   alerta térmico, tempo de funcionamento, contadores SMART lidos, nota e origem da leitura.
3. **Área expansível.** **Mais detalhes**, em cada cartão, abre a janela existente com a lista completa de
   atributos SMART e as explicações. Ela abre sobre o modal.
4. **Rodapé.** Botão **Fechar**.

Estados: carregando, sem discos, falha e tempo esgotado aparecem no bloco central do corpo. Dado ausente
aparece como "Indisponível" com a razão; disco sem leitura recebe o selo "Sem dados", nunca "Saudável".

## Infraestrutura reaproveitada

| Peça | Origem | Uso |
| --- | --- | --- |
| `DiskHealthService` | Manutenção, Painel, Hardware | Cache, janela de 10 s, leitura compartilhada em voo e limite de espera. |
| `DiskHealthViewModel` | Singleton do contêiner | O modal usa o mesmo objeto de Manutenção, então estado e lista coincidem. |
| `DiskHealthRow`, `DiskFact` | Manutenção | Apresentação de tipo, selo, temperatura, contadores e notas. |
| `DiskHealthCard` | Manutenção | Mesmo cartão detalhado; ganhou `ShowHeader` e `CancelLoading`. |
| `DiskHealthDetailsWindow` | Cartão | Lista SMART completa. |
| `WindowsSmart`, `IDiskHealthProbe` | Serviço | Nenhum leitor novo; o modal não referencia o serviço nem o leitor. |

`DiskHealthCard.OnLoaded` agora prefere um `DiskHealthViewModel` herdado da janela hospedeira e recorre ao
singleton quando o `DataContext` é de outra página (Manutenção, Painel, Hardware), que continuam iguais. O
acesso por Manutenção e os atalhos "Ver em Manutenção" dos cartões compactos não mudaram.

## Testes

`DiskHealthModalTests` (13 casos) abre a janela de verdade com `ShowDialog` e inspeciona de dentro do laço:

- Mesmo modelo e uma única leitura; dois discos; disco sem leitura com "Sem dados" e sem barra de vida.
- Título e subtítulo exatos em PT-BR e EN-US; nome do botão de Sensores igual ao do modal.
- Segunda abertura ignorada; fechamento libera a janela (`IsOpen` falso, nenhuma janela remanescente).
- Fechar com leitura pendente descarta o resultado tardio e não deixa atualização fantasma; reabrir lê
  normalmente.
- Atualizar usa o comando e a janela de reaproveitamento do serviço (sem nova consulta ao hardware dentro de
  10 s).
- Sem discos, falha e tempo esgotado mostram o estado, sem selo de saúde.
- Teclado e acessibilidade: botões focáveis com `FocusVisualStyle`, nomes de automação, um **Mais detalhes**
  por disco com o modelo em `HelpText`, cabeçalho de nível 1, `LiveSetting` e fechamento pelo botão
  `IsCancel` acionado pelo padrão de automação.
- Retorno do foco ao controle de origem.
- Quatro combinações de idioma, tema e DPI (1,0 a 2,0) com janelas de 780×640 até 360×320: sem rolagem
  horizontal, cartão dentro da área visível, rolagem vertical quando excede, **Fechar** dentro da janela e
  cores vindas do tema ativo.
- Guarda de código-fonte: Sensores não referencia `OpenDiskHealth`, o atalho e Manutenção continuam, e o modal
  não cria leitor SMART.

`PostRc22Etapa1SensorsTests` foi atualizado: a antiga asserção de que o botão levava à Manutenção virou a
verificação do modal sobre a `MainWindow` real (proprietário, seção e pausa preservadas, `DiskHealthRequested`
falso, foco devolvido ao botão), seguida da confirmação de que `OpenDiskHealth` ainda leva à Manutenção.

Regressões pertinentes (37 classes de Sensores, Saúde dos Discos, Manutenção, Painel, Hardware, localização,
temas, WPF e inicialização): **724 aprovados, zero falhas, zero ignorados**, em Release. A suíte integral
consolidada fica para a Etapa 07. Nenhum teste lê, grava ou testa destrutivamente os discos do computador:
todos usam dados sintéticos.

## Builds

Quatro builds Release independentes com `-warnaserror --no-incremental`, todos com 0 avisos e 0 erros:
`WinCoreManager`, `WinCoreManager.Update`, `WinCore.SensorHost` e `WinCore.SensorClient`. O projeto de
testes também compilou em Release com `-warnaserror`.

## Portátil de laboratório

Publicação `win-x64` autocontida do aplicativo e do atualizador, sem assinatura, a partir do commit
`41643144465b1ced5b499344adcd7c5057527dbc` com a árvore de código limpa.

- Pacote: `WinCoreManager-1.0.0-rc.27-etapa03-lab-portable.zip` — 77.836.492 bytes, 314 entradas.
- Manifesto interno: 311 entradas verificadas após extrair o ZIP, **zero divergências**.
- `WinCoreManager.exe` e `WinCoreManager.Update.exe` presentes; pasta `Data/` presente; nenhum `.pdb`.
- Versão do produto `1.0.0-rc.27+41643144465b1ced5b499344adcd7c5057527dbc`.
- A janela e o cartão estão embutidos na DLL publicada (`views/diskhealthwindow.baml`,
  `views/diskhealthcard.baml`) e a chave `DiskHealth.Window.Title` está nos recursos, com o satélite en-US.
- SHA-256 do ZIP: `410ca764feb80e29b2b1c33f994a8e4593aaa7624e36cfe30ec9205879267337`.
- Local de laboratório: `staging\stable-etapa03\portable` na worktree; cópia do ZIP e `SHA256SUMS.txt` em
  `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa03\etapa03-candidato\`.

Limitações do portátil: sem `Recovery/`, `settings.json` nem `SensorHost/`, sem assinatura ECDSA P-256 e sem
manifesto externo. É candidato de laboratório, não pacote de distribuição. O aplicativo não foi iniciado:
a verificação foi estrutural; o comportamento do modal foi exercitado nos testes com janelas WPF reais.

## Graphify

`graphify update .` incremental na worktree: 21.503 nós, 69.793 arestas e 578 comunidades; `graph.json`,
`graph.html` e `GRAPH_REPORT.md` atualizados. O grafo é gerado sem API e está ignorado pelo Git.

## Roadmap

O roadmap e o backlog passaram à estrutura de dez etapas, preservando as concluídas: 01 Desinstalador
Avançado, 02 Aviso Corrigir Explorer e MarkText, 03 Modal de Saúde dos Discos, 04 Menu lateral recolhível,
05 Preferência de modo administrador, 06 Instalador próprio EXE e distribuição portátil ZIP (com adaptação do
atualizador e da automação de release), 07 Integração e validação consolidada, 08 Revisão técnica direcionada,
09 Homologação manual pelo proprietário, 10 Preparação e publicação Stable. A Etapa 06 está autorizada para
implementação futura e **não foi iniciada**.

## Evidências

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa03`:

- `build-WinCoreManager.log`, `build-WinCoreManager.Update.log`, `build-WinCore.SensorHost.log`,
  `build-WinCore.SensorClient.log` e `build-tests-release.log`.
- `etapa03-regressao.trx` e `etapa03-regressao.log`.
- `publish-portable.log`, `publish-helper.log`, `portable-candidate.log`, `portable-validation.log`.
- `graphify-etapa03.log`.
- `etapa03-candidato/` com o ZIP de laboratório e `SHA256SUMS.txt`.

## Limitações

- Nenhum screenshot e nenhuma homologação visual: o aspecto do modal em PT-BR e EN-US, nos dois temas, nas
  escalas reais do monitor do proprietário e com os discos reais depende da homologação manual.
- Os testes usam discos sintéticos. Nenhum leitor SMART real foi exercitado em modo padrão ou administrador;
  o modal herda do serviço existente o comportamento nos dois modos e não abre nenhum caminho privilegiado.
- Atualizar dentro de 10 s da leitura anterior devolve a leitura em cache (regra do serviço, igual em
  Manutenção).
- O modal bloqueia a entrada na janela principal enquanto está aberto (`ShowDialog`); a telemetria de Sensores
  continua rodando no dispatcher. **Mais detalhes** abre uma segunda janela modal sobre o modal.
- Os títulos de Manutenção continuam "Saúde dos discos" / "Drive health" (`DiskHealth.Title`); só o botão de
  Sensores e o modal usam "Saúde dos Discos" / "Disk Health".
- Os cartões compactos do Painel e de Hardware ainda levam à Manutenção por **Ver em Manutenção**. Isso é o
  acesso existente, que o escopo manda preservar.

## Roteiro para homologação do proprietário

1. Em Sensores, clique em **Saúde dos Discos**. Confira que a página não muda, que o modal abre sobre ela e
   que a telemetria segue atualizando ao fundo.
2. Confira os discos, a capacidade, o tipo, o selo, a temperatura, o tempo de funcionamento e os contadores.
   Um disco sem leitura deve mostrar "Sem dados", nunca "Saudável".
3. Feche com **Fechar**, com o X e com Esc; o foco deve voltar ao botão de Sensores.
4. Em PT-BR e EN-US, nos temas Claro e Escuro, redimensione a janela principal e o modal e confira a rolagem.
5. Em Manutenção, confira que a seção de Saúde dos Discos continua igual e com os mesmos números.
6. Nada de push, PR, merge, tag, assinatura ou publicação nesta etapa.

Próxima atividade, após autorização do proprietário. Etapa 04 — Menu lateral recolhível, com Sonnet 5.5.
