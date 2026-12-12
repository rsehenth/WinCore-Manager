# Etapa 04 do Stable · Menu lateral recolhível

A Etapa 04 adiciona um botão hambúrguer ao menu lateral principal que alterna entre o menu expandido (o
atual, sem alterações de identidade) e uma faixa de 72 px só com ícones. A versão declarada continua
`1.0.0-rc.27`; o Desinstalador Avançado (Etapa 01), a Central de Apps (Etapa 02) e o modal de Saúde dos
Discos (Etapa 03) não foram alterados. A preferência de modo administrador (Etapa 05) não foi tocada.

## Implementação

- **Botão.** `SidebarToggle`, no canto inferior direito do menu, junto de versão e modo de execução. Reutiliza
  o estilo `NavLinkButton` e a nova geometria `Icon.Menu` (`Themes/Icons.xaml`). É o mesmo elemento nos dois
  estados: o foco e a posição não se perdem ao alternar. Dicas e nome de automação: **Recolher menu.** /
  **Expandir menu.** (PT-BR) e **Collapse sidebar.** / **Expand sidebar.** (EN-US), chaves `Sidebar.Collapse` e
  `Sidebar.Expand` nos dois `.resx`.
- **Estado.** `MainViewModel.IsSidebarCollapsed` e `ToggleSidebarCommand`. É só preferência de layout: nenhuma
  página, ViewModel ou serviço é criado, reiniciado ou consultado.
- **Apresentação.** A propriedade anexada herdada `Helpers.Sidebar.IsCollapsed` (definida no painel lateral)
  muda o que cada item mostra por gatilhos de estilo: `NavButtonBase` esconde o nome e passa a mostrá-lo como
  dica; a marca esconde o texto; versão, modo e a mensagem de link do rodapé somem.
- **Largura.** `MainWindow.Sidebar.cs` anima uma propriedade `SidebarWidth` que alimenta a coluna (uma
  `GridLength` não é animável). Recolhida: 72 px. Expandida: 212/248/280 px, como antes, conforme a largura
  da janela. A coluna do conteúdo é `*`, então a largura liberada vai direto para a página, sem faixa vazia.
- **Transição.** 140 ms, `CubicEase` de saída, limitada a 30 quadros para reduzir o relayout da página aberta.
  Ao recolher, os nomes somem antes de estreitar; ao expandir, só reaparecem quando a largura chega (evita
  quebra de linha em largura intermediária). Sem animação quando `SystemParameters.ClientAreaAnimation` está
  desligado (preferência "mostrar animações" do Windows), com a janela oculta ou na abertura.
- **Alternâncias rápidas.** Um número de transição descarta a conclusão de animações substituídas; o estado
  final sempre corresponde à última escolha.
- **Redimensionamento.** Recolhido, a largura da janela não reabre a faixa; expandido, a regra 212/248/280 segue
  valendo, inclusive se a janela mudar de tamanho durante a transição.

## Menu recolhido

Mantém ícones de todos os módulos (os mesmos 13 a 16 destinos, conforme drivers, privacidade e benchmark
disponíveis, mais Sobre), indicador do item selecionado, navegação por mouse e teclado, botão de expandir e
dicas com o nome localizado. A marca mostra só o logo. Um selo de escudo substitui o texto do modo de execução,
com dica **Modo padrão** / **Modo Administrador**. A arte de montanhas do rodapé é escondida. A barra de
rolagem da navegação fica oculta enquanto recolhido (roda do mouse e foco continuam rolando): em janela baixa
ela tomava largura da faixa e cortava os ícones.

Geometria: os ícones usam o mesmo eixo (≈ 36 px) na lista, no selo e no botão do rodapé. Os itens recolhidos
têm recuo esquerdo de 9,5 px e nenhum recuo direito, de modo que a placa de 28 px cabe inteira.

## Persistência

`AppSettings.SidebarCollapsed` (`bool`), no `settings.json` existente, lido pelo carregador manual de
`SettingsService` (valores que não são booleanos são ignorados sem descartar as outras preferências). Ausente em
arquivos antigos, o padrão é expandido. Grava a cada alternância pelo `ISettingsService.Save()` existente,
sem nota na página de Configurações; uma falha de disco é registrada em `DiagnosticTrace` e não desfaz o gesto
(a próxima gravação leva a escolha). Atualizações do aplicativo regravam o arquivo preservando a propriedade.
Nenhum novo mecanismo de armazenamento.

## Testes

`SidebarCollapseTests.cs` (17 casos no total):

- Recolher e expandir em PT-BR/EN-US e tema claro/escuro: larguras, estado de apresentação, nomes ocultos,
  dicas dos itens e do botão, selo de modo, arte, largura do conteúdo e **mesma instância** da página, do
  botão e do ViewModel antes e depois.
- Início recolhido sem animação nem faixa vazia; navegação recolhida via `SelectionItemPattern`; nome de
  automação em todos os itens; foco lógico preservado após alternar.
- Sete alternâncias consecutivas, redimensionamento com a janela recolhida e expandida (1600, 900, mínimo).
- Ícones nunca cortados com a janela em 420 e 820 px de altura (navegação rolando): barra oculta, viewport de
  71 px, placa dentro do botão e eixo único.
- Rodapé: botão no canto inferior direito junto da versão; centralizado quando recolhido.
- Persistência real em `settings.json`: padrão para novos usuários e arquivos antigos, ida e volta, regravação
  preservando a escolha e valores inválidos (`"yes"`, `1`, `null`, `{}`).
- Falha de gravação: o gesto vale, nenhuma exceção sobe.

`Smoke_WPF_navegacao_...` (existente) continua cobrindo a estrutura do rodapé (`FooterNav` mantém
Sobre, versão e modo como filhos, na mesma ordem).

Regressão pertinente (janela principal, navegação, configurações, bandeja/segundo plano, temas, localização,
inicialização, Sensores, Painel e Processos): **467 aprovados, zero falhas, zero ignorados**, em Release.
A suíte integral e a validação completa das distribuições ficam para a Etapa 07.

## Builds

Quatro builds Release independentes (`WinCoreManager`, `WinCoreManager.Update`, `WinCore.SensorHost`,
`WinCore.SensorClient`) com `-warnaserror --no-incremental`, e o projeto de testes em Release: todos com
0 avisos e 0 erros.

## Portátil de laboratório

Publicação `win-x64` autocontida, sem assinatura, do commit `87385762f2e13f7d716f12bc55704fd0c1737eff`
(árvore limpa). ZIP `WinCoreManager-1.0.0-rc.27-etapa04-lab-portable.zip`, 77.837.781 bytes, 314 entradas,
manifesto interno com 311 entradas e **zero divergências** após extração, sem `.pdb`, com `Data/`.

- SHA-256 do ZIP: `8d4e810e6f34813163f026dc1308e024e9334dbcb74ba8adb8e700b80d491805`.
- Local: `staging\stable-etapa04\portable` na worktree; ZIP e `SHA256SUMS.txt` copiados para
  `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa04\etapa04-candidato\`.
- A versão do produto no executável é `1.0.0-rc.27` sem sufixo de commit (a revisão é omitida da versão
  informativa, como nos candidatos de laboratório); o commit está no relatório e em `delivery.txt`.

**Smoke automatizado** do EXE publicado, em cópia extraída com `settings.json` semeado (portátil, PT-BR, tema
escuro, sem verificação de atualização, `SidebarCollapsed=true`), por UI Automation, sem capturas de tela:
abre recolhido com 17 itens de navegação; navega para Configurações recolhido; expande (botão passa a
**Recolher menu.**, página mantida; `settings.json` com `SidebarCollapsed=false`); recolhe de novo
(`true`). `CloseMainWindow` não encerrou o processo em 15 s (o aplicativo oferece segundo plano/confirmação no
fechamento), então o roteiro o encerrou pelo PID. Isso não é um defeito desta etapa, mas o encerramento limpo
não foi comprovado pelo smoke.

## Graphify

`graphify update .` incremental: 21.597 nós, 70.064 arestas, 620 comunidades. Grafo ignorado pelo Git.

## Evidências

`D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa04`: `build-*.log`, `build-tests-release.log`,
`etapa04-regressao.trx/.log`, `publish-helper.log`, `publish-portable.log`, `portable-validation.log`,
`smoke-portable.log`, `graphify-etapa04.log`, `etapa04-candidato/`.

## Limitações

- Nenhum screenshot e nenhuma homologação visual: aparência real nos dois temas, em escalas de DPI e em
  monitores do proprietário depende de homologação manual. Os testes verificam geometria em unidades
  independentes de dispositivo; não houve teste em 125%/150%/200% reais.
- A fluidez da transição de 140 ms em páginas pesadas (Atualizações, Central de Apps) não foi medida em
  hardware; a janela principal faz relayout a cada quadro de 30 fps.
- Ao expandir, os nomes aparecem ao fim da transição (não crescem junto com a largura).
- Não foi adicionado atalho de teclado; o botão é uma parada de tabulação, logo após Sobre.
- Não foi exercitada a bandeja nem a instância única em execução real; a alternância é só layout e a regressão
  de segundo plano/encerramento passou. A elevação (modo administrador) não altera o menu.
- A mensagem do link da página Sobre (`About.LinkMessage`) fica oculta enquanto o menu está recolhido.

## Roteiro para homologação do proprietário

1. Clique no hambúrguer (canto inferior direito). Confira a transição, a ausência de faixa vazia e os ícones
   inteiros, com a janela alta e baixa.
2. Recolhido, passe o mouse nos ícones (nomes) e navegue por todos os módulos, pelo teclado também.
3. Feche e reabra o aplicativo: o estado deve persistir. Apague `SidebarCollapsed` do `settings.json`: expandido.
4. Repita em PT-BR/EN-US, tema claro/escuro, 100% a 200% de escala, maximizada e restaurada.
5. Com "Mostrar animações" desligado no Windows, a troca deve ser instantânea.

Próxima atividade, após autorização do proprietário: Etapa 05 — Preferência permanente de modo administrador,
com GPT 6.1 Terra · High.
