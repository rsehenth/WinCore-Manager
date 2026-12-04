# RC.20 — Etapa 8 — Benchmark: tooltips acessíveis e apresentação da pontuação

## Escopo entregue

- Os quatro ícones de informação ao lado de “% da referência” funcionam com mouse e com teclado e explicam componente, referência, percentual e limites.
- A faixa amarela de pontuação provisória saiu da visão geral. A condição continua calculada e a explicação técnica continua na janela “Entenda sua pontuação”.
- Correção complementar da Etapa 7: as linhas dos cartões de sensores mantêm o foco do teclado entre amostras (commit separado).

Nada muda em medição: a metodologia WCS-1, as fórmulas, as referências, o histórico, as exportações, as proteções térmicas e os testes de estresse de CPU e GPU estão exatamente como estavam. Nenhum benchmark real foi executado nesta etapa.

## 1. Tooltips do Benchmark — causa raiz

O texto do tooltip estava correto no XAML e no ViewModel. A sonda de diagnóstico (janela com a página real, quatro componentes medidos, 1100×800) mostrou:

| Verificação | Resultado |
| --- | --- |
| Quatro ícones no XAML | presentes, `Visible`, `IsHitTestVisible`, `IsEnabled` |
| Hit test no centro do ícone | acerta o próprio `TextBlock`, sem elemento sobreposto |
| `ToolTip` associado | presente, com o texto localizado completo (669 a 742 caracteres) |
| Evento de mouse sintético (`Mouse.MouseMove`) | **não abre** o tooltip |
| Conteúdo do tooltip antes de abrir | **string vazia** |

Duas coisas explicam a falha relatada pelo proprietário:

1. O gatilho era apenas o hover do `ToolTipService` em um `TextBlock` de **17×17 pixels** (abaixo do mínimo de 24×24 da WCAG 2.5.8), sem papel de controle, sem ativação por teclado e sem alternativa quando o hover não dispara. O `ToolTipService` decide a abertura pela posição real do ponteiro; nenhum teste automatizado cobria esse caminho — os testes existentes abriam o tooltip por código (`PlacementTarget` + `IsOpen`), o que mascarava o problema.
2. O `<ToolTip>` declarado no template não herda o `DataContext` da linha enquanto está fechado: o conteúdo só é materializado na abertura. Qualquer verificação que leia `ToolTip.Content` sem abrir lê texto vazio, e um tooltip aberto por um caminho que não estabeleça o contexto aparece em branco.

## 2. Correção aplicada

- O ícone passou a ser um `Button` com estilo local `InfoIcon` em `BenchmarkPage.xaml`: alvo de **24×24**, `Padding` zero, fundo transparente, foco visível (`FocusRing`), realce no hover e no foco, cursor de mão, `MinHeight` garantido pelo próprio tamanho.
- `Click`/Enter/Espaço abrem (e fecham) o texto por `ToggleReferenceTip`, no code-behind da página; o tooltip do hover continua funcionando pelo `ToolTipService`. O recurso não depende de um único gatilho.
- O texto do tooltip é ligado pelo `PlacementTarget` do próprio tooltip, e não pelo `DataContext` herdado: `{Binding PlacementTarget.DataContext.ReferenceTip, RelativeSource={RelativeSource AncestorType=ToolTip}}`. Assim o tooltip nunca abre vazio.
- `Placement="Bottom"` (o tooltip não cobre o valor nem o cartão) e `MaxWidth` de 320 no texto.
- Nome acessível curto (`Benchmark.Tip.Name.cpu|gpu|memory|disk`, novo) em `AutomationProperties.Name`; explicação completa em `AutomationProperties.HelpText` e no tooltip. Antes o nome acessível era o texto inteiro de quatro parágrafos.
- Conteúdo reescrito em PT-BR e EN-US com valores reais do motor: qual componente é avaliado (`Benchmark.Tip.Title`), o que são os 1.000 pontos (`Benchmark.Tip.ReferenceMeaning`), o percentual e a leitura acima/abaixo da referência (`Benchmark.Tip.Above`, `Benchmark.Tip.Below`), a referência das medições (`Benchmark.Tip.Reference.*`), a pontuação (`Benchmark.Tip.Score`) e a limitação de comparação (`Benchmark.Tip.Limit.*`). O tooltip do processador acrescenta a nota de referência provisória. Nenhuma informação de calibração, equivalência ou desempenho foi inventada, e o percentual não é apresentado como porcentagem do máximo do hardware.
- Nenhum estilo compartilhado foi alterado: a mudança é local à página (o estilo global de `ToolTip` em `Controls.xaml` permanece intacto).

## 3. Componentes reaproveitados

| Peça | Papel |
| --- | --- |
| `BenchmarkViewModel.ReferenceTip` / `ReferenceName` | Texto e nome acessível já derivados dos valores medidos; só ganharam a abertura e a explicação da referência. |
| `BenchmarkComponentRow` | Ganhou `ReferenceName`; o restante do contrato é o mesmo. |
| `IconText`, `FocusRing`, `AccentSubtleBrush`, `ToolTip` global | Reaproveitados, sem duplicar tokens nem criar cores literais. |
| `BenchmarkGuideDialog` | Continua sendo a fonte da explicação técnica da calibração. |
| `VisualHarness` (`--rc20-benchux`) | Nova captura sobre o harness existente. |
| `SensorGroupRow` / `SensorRow` (Etapa 7 complementar) | Mesmo padrão de atualização no lugar já usado em `ThermalAlert`. |

## 4. Remoção da faixa amarela

- Saiu o `ContentControl` com `StatusBadge` que mostrava `Benchmark.Provisional.Note` como faixa de largura total na visão geral.
- `ProvisionalNote` continua sendo calculado (o carrossel do Painel usa o mesmo texto) e `ProvisionalTone` foi removido por não ter mais uso.
- A condição provisória permanece visível, de forma discreta e acessível, em três lugares que já existiam:
  1. detalhe do cartão do processador (“pontuação provisória · medido em …”);
  2. tooltip do ícone do processador (“A referência do processador é provisória.”);
  3. janela **Entenda sua pontuação → Por que há resultados provisórios**, com o texto completo.
- Nenhum aviso de segurança foi removido; os banners de erro, de informação, de GPU, de rede e de bloqueio do teste de estresse continuam iguais. A faixa não foi substituída por outro aviso grande.

## 5. Metodologia preservada

Conferido por teste (`Score_formulas_and_references_are_unchanged`): metodologia ativa `WCS-1`, referência de processador provisória, pesos do processador 0,35/0,65, referências de memória (24/52/31/78), de gráficos (143/383), de disco (6000/5000/300/42/75) e pesos do total (30/30/25/15). Nenhuma fórmula, referência, pontuação, calibração, estimativa, comparação, histórico ou exportação foi alterada.

## 6. Correção complementar dos Sensores (Etapa 7)

Detalhada em `docs/rc20-etapa7.md`. Em resumo: as linhas dos cartões passaram a ser atualizadas no lugar (`SensorRow`/`SensorGroupRow`), o ícone de alerta virou parada de Tab e, quando o sensor desaparece, o foco vai para o próximo ícone de alerta visível (ou para o botão de pausa) apenas com a janela em primeiro plano. A coleta não é pausada e nenhum foco do sistema operacional é forçado. Dois commits: a atualização no lugar e a cor do valor preservada no gatilho.

## 7. Testes executados

| Verificação | Resultado |
| --- | --- |
| `BenchmarkTooltipTests` + `BenchmarkUxTests` (Release) | 35 aprovados. `etapa8-tooltips-ux.trx`. |
| `SensorFocusTests` (Release) | 4 aprovados. |
| Sensores, térmicos, candidatos, telemetria e hardware (Release) | 162 aprovados. `etapa8-sensores.trx`. |
| Sensores, térmicos e carrossel do Painel (Release) | 95 aprovados. `etapa8-sensores-painel.trx`. |
| `BenchmarkPresentationTests`, `BenchmarkMethodologyTests`, `BenchmarkHistoryTests`, `DiskHealthCardTests` | 40 aprovados. `etapa8-benchmark-regressao.trx`. |
| `LocalizationTests` | 29 aprovados. `etapa8-localizacao.trx`. |
| `ThemeTests` | 34 aprovados. `etapa8-temas.trx`. |
| Builds Release com `-warnaserror` (aplicativo, VisualHarness, testes) | Zero avisos, zero erros. |
| `HomologacaoTests` | 6 aprovados, **2 falhas preexistentes**: o rótulo “User temporary files (Temp)” vem da Etapa 1 e o teste ainda espera “User temporary files”. Não relacionado a esta etapa; fica para a Etapa 9. |

Os testes de tooltip cobrem: os quatro ícones; conteúdo específico por componente; PT-BR e EN-US; hit test no centro do ícone; foco e parada de Tab; ordem de navegação (ordem visual = ordem do Tab); atualização dinâmica do texto (idioma e tema); tooltip aberto por clique/Enter/Espaço; posicionamento; Dark e Light; janela padrão (1280×820) e mínima (860×520 na página; 840×420 no harness). A faixa provisória é coberta por: ausência do texto na árvore visível, presença da explicação na janela de metodologia, `ProvisionalNote` ainda calculado, metodologia e referências intactas.

## 8. Validação visual e física

Harness (`--rc20-benchux`), oito combinações de idioma, tema e tamanho (1280×820 e 840×420), todas com código 0:

| Evidência | Onde |
| --- | --- |
| Visão geral sem a faixa amarela | `01-visao-geral` |
| Quatro tooltips abertos pelo clique | `02-tooltip-1-cpu` … `02-tooltip-4-disk` |
| Quatro tooltips abertos por foco de teclado | `03-teclado-cpu` … `03-teclado-disk` |
| Navegação por Tab | `04-tab-segundo-icone` |
| Seção Entenda sua pontuação | `05-guia-pontuacao` |
| Sensor com alerta mantendo o foco | `harness-sensores-foco/sensores-foco-visual.log` |

O log do harness registra, no idioma e no tema de cada execução, o nome acessível de cada ícone e quantos caracteres o tooltip abriu. Em PT-BR/Dark 1280×820: 741 (cpu), 690 (gpu), 669 (memória) e 742 (disco). O `Tab` parte do ícone do processador, passa pelo botão “Iniciar este teste” do cartão seguinte e chega ao ícone dos gráficos, o que confirma a ordem visual.

Interação física: o proprietário confirmou a abertura dos tooltips com mouse na máquina real. A navegação por teclado no harness foi feita com `Focus()` e uma tecla real; Shift+Tab e leitor de tela não foram exercitados.

## 9. Limitações conhecidas

- Shift+Tab não foi verificado; a ordem de Tab foi verificada no sentido direto.
- Tecnologia assistiva (leitor de tela) não foi testada; nome e ajuda acessíveis foram conferidos por propriedade.
- O harness do `--rc20-benchux` depende de o foco de teclado estar disponível; nas execuções em que não estava, a linha correspondente do log registra “NÃO VERIFICADO”. A matriz final desta etapa teve foco em todas as combinações em que o log confirma a abertura.
- Tooltip por hover não é automatizável sem mover o ponteiro real; a cobertura é a do proprietário em uso real mais a do clique/teclado.

## 10. Pendências para a Etapa 9

- Homologação física (mouse e teclado) dos tooltips do Benchmark em outras máquinas e com tecnologia assistiva; Shift+Tab.
- Correção ou atualização dos dois testes de `HomologacaoTests` cujo rótulo esperado ficou para trás na Etapa 1.
- As pendências já registradas seguem abertas: falha de `Queue_tail_survives_an_abrupt_exit_between_two_attempts_and_resumes_after_review` na fila do WinGet (reproduzida no commit da Etapa 6 e não reexecutada aqui), exceção WPF ao encerrar durante a tela de abertura, coleta elevada de CPU e TjMax, homologação física dos alertas térmicos, compatibilidade com outras plataformas e hardware, limitação de monitoramento com a janela inativa ou minimizada e as homologações anteriores da RC.19.
