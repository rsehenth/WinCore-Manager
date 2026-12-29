# Changelog

## 1.2.0 - Stable

### English (EN-US)

#### What's New

- Advanced Diagnostics analyzes the hardware and Windows, explains what it found and suggests what to do. Nothing comes selected and nothing runs without your confirmation. It keeps a history and saves reports as HTML or TXT. A result covers only the checks that were made and does not guarantee that every problem is found.
- Tools shows which programs Windows reports as using a file or folder, and schedules a shutdown, restart, sleep, hibernation, sign-out or screen lock. No program is closed by force. A schedule only works while WinCore is running, and sleep is not available on computers with Modern Standby.
- Maintenance can analyze and clean the Windows component store, run DISM RestoreHealth from a local WIM, ESD or WinSxS source and reset Winsock. Cleanup, local repair and Winsock reset have no automatic undo. These actions were tested with simulated commands and synthetic images, not on a real Windows repair.
- App Center now lists 107 apps. New: Google Antigravity, Image Viewer, Lightshot, Markdown Rust (Preview), Media Creation Tool for Windows 10 and Windows 11, RustDesk, ShadeTube, Skills Manager and ZapFast.
- Windows Adjustments has an option to choose whether the Print Screen key opens the Snipping Tool.
- A What's New window shows the changes once after each update and can be reopened from Settings.

#### Improvements

- Tweaks and Privacy & Security are now a single module, Windows Adjustments.
- Pages start beside the menu and use wide windows in columns.
- On the test computer, the app was ready to use in about 1.3 s instead of 1.9 s in 1.1.10, and measured usage when minimized without the widget fell from over 2% to under 0.1% of one processor core. On a computer with an NVIDIA card, each graphics card reading went from 464 ms to 2 ms. These are lab measurements taken during development, before the new modules were added.
- If the update check is slow, the app opens normally and the offer appears inside it.
- The Uninstaller shows why an item is protected and lets you review AppData folders manually, item by item.
- Cleanup shows partial results as a minimum and says why.
- The App Center installation queue can be resumed, and you can remove waiting items.
- The Welcome Board appears once in new installations and no longer returns after each update.
- RAM and video memory are shown in GiB.
- The Full Black theme was removed; if you used it, WinCore switches to Dark. The external WinPE link was removed from Maintenance.

#### Bug Fixes

- Dashboard animations and the loading indicator kept using the processor while the window was minimized.
- Removing a leftover folder could stop halfway, reporting that the folder had changed, when only its Windows archive attribute was different.

#### Security

- App Center warns about installers without a digital signature, in search results and before installing.

### Português Brasil (PT-BR)

#### Novidades

- O Diagnóstico Avançado analisa o hardware e o Windows, explica o que encontrou e sugere o que fazer. Nada vem selecionado e nada é executado sem a sua confirmação. Ele guarda histórico e gera relatórios em HTML ou TXT. O resultado vale somente para as verificações feitas e não garante que todos os problemas sejam encontrados.
- Ferramentas mostra quais programas o Windows informa estar usando um arquivo ou pasta e programa desligamento, reinicialização, suspensão, hibernação, saída da conta ou bloqueio da tela. Nenhum programa é fechado à força. O agendamento só funciona com o WinCore aberto, e a suspensão não está disponível em computadores com Modern Standby.
- A Manutenção pode analisar e limpar o repositório de componentes do Windows, executar o DISM RestoreHealth com uma fonte local WIM, ESD ou WinSxS e redefinir o Winsock. A limpeza, o reparo local e a redefinição do Winsock não têm reversão automática. Essas ações foram testadas com comandos simulados e imagens sintéticas, não em um reparo real do Windows.
- A Central de Apps agora tem 107 aplicativos. Novos: Google Antigravity, Image Viewer, Lightshot, Markdown Rust (Preview), Media Creation Tool do Windows 10 e do Windows 11, RustDesk, ShadeTube, Skills Manager e ZapFast.
- Ajustes do Windows tem uma opção para escolher se a tecla Print Screen abre a Ferramenta de Captura.
- A janela Novidades mostra uma vez as mudanças depois de cada atualização e pode ser reaberta em Configurações.

#### Melhorias

- Tweaks e Privacidade e Segurança agora são um só módulo, Ajustes do Windows.
- As páginas começam junto ao menu e usam colunas em janelas largas.
- No computador de teste, o aplicativo ficou pronto para uso em cerca de 1,3 s, contra 1,9 s na 1.1.10, e o uso medido quando minimizado e sem o widget caiu de mais de 2% para menos de 0,1% de um núcleo do processador. Em um computador com placa NVIDIA, cada leitura da placa de vídeo passou de 464 ms para 2 ms. São medições de laboratório feitas durante o desenvolvimento, antes da inclusão dos novos módulos.
- Se a busca por atualização demorar, o aplicativo abre normalmente e a oferta aparece dentro dele.
- O Desinstalador mostra por que um item está protegido e permite revisar pastas do AppData manualmente, item por item.
- A Limpeza mostra resultados parciais como mínimos e explica o motivo.
- A fila de instalação da Central de Apps pode ser retomada, e é possível remover itens que estão aguardando.
- O quadro de Boas-vindas aparece uma vez em instalações novas e não volta a cada atualização.
- RAM e memória de vídeo aparecem em GiB.
- O tema Full Black foi removido; quem o usava passa para o Escuro. O link externo do WinPE saiu da Manutenção.

#### Correções

- As animações do Painel e o indicador de carregamento continuavam usando o processador com a janela minimizada.
- A remoção de uma pasta residual podia parar pela metade, informando que a pasta havia mudado, quando só o atributo de arquivo morto do Windows era diferente.

#### Segurança

- A Central de Apps avisa sobre instaladores sem assinatura digital, nos resultados da busca e antes de instalar.

## 1.1.10 - Stable

### English (EN-US)

#### What's New

- App Center now lists 97 apps. New: Folio Browser, which opens its official page for manual installation. It is a beta version and its installer has no digital signature.
- The last page of Setup has a new option to always start WinCore Manager as administrator. It comes unselected, applies to your Windows account when you open the app yourself, and can be changed at any time in Settings. Windows may ask for confirmation.

#### Improvements

- The Welcome Board now appears once after a new installation and once after each update. You can still reopen it from Settings.

#### Bug Fixes

- In Gaming Boost, the hand cursor appeared over the whole screen. It now appears only over what you can click. The other screens with tabs received the same correction.

### Português Brasil (PT-BR)

#### Novidades

- A Central de Apps agora tem 97 aplicativos. Novo: Folio Browser, que abre a página oficial para instalação manual. Ele está em versão beta, e o instalador não tem assinatura digital.
- A última página do instalador tem uma nova opção para iniciar o WinCore Manager sempre como administrador. Ela vem desmarcada, vale para a sua conta do Windows quando você mesmo abre o aplicativo e pode ser alterada quando quiser em Configurações. O Windows pode pedir confirmação.

#### Melhorias

- O quadro de Boas-vindas agora aparece uma vez após uma instalação nova e uma vez após cada atualização. Você ainda pode reabri-lo em Configurações.

#### Correções

- No Gaming Boost, o cursor de mão aparecia sobre a tela inteira. Agora aparece somente sobre o que pode ser clicado. As outras telas com abas receberam a mesma correção.

## 1.1.9 - Stable

### English (EN-US)

#### What's New

- Welcome Board: a tour of eight screens that presents the main areas to new users. It only explains, changes nothing on the PC and can be reopened from Settings.
- Monitoring widget: two new layouts, Discreet and Orbit, next to the existing Cards layout.
- A customization panel for the widget: choose the layout, the information shown, colors, size and opacity, and see a preview before applying.
- Gaming Boost global profile: one profile for every game without a choice of its own. A profile chosen for one game replaces it entirely. It is off by default.
- A new text-only overlay template, for a total of eleven, with optional letter outline and a discreet appearance.
- You can now choose the shortcut that shows and hides the overlay. Invalid combinations and ones already in use are refused.
- In Updates, you can ignore one specific version of an app. Newer versions are still offered.
- App Center now lists 96 apps. New: Paperbat, Madify and RSCode, which open their official pages for manual installation.

#### Improvements

- Updates and App Center now prepare WinGet, the Windows app installer, on their own: they install, repair or update it, show the progress and let you cancel. A WinGet that works is checked at most once a day.
- Gaming Boost tabs explain what they are for and show the next step. Performance results are labeled as a measurement, a comparison or a possible sign.
- Setup offers to open WinCore Manager when it finishes, including after an update started from the app.
- The first window now opens large enough to show the whole menu when the screen allows it, and the scroll bars were redesigned.
- In App Center, recommended apps whose name matches your search are listed first.

#### Bug Fixes

- The options to show the overlay in games and to measure frames are now kept after restarting the app.
- Fixed Portuguese texts in the Uninstaller and History that showed question marks instead of accented letters.
- A pending WinGet operation warning left behind by a stalled component check now clears once that check has ended and WinGet responds.

#### Security

- If Windows has no App Installer, opening Updates or App Center downloads the package Microsoft publishes on GitHub (about 300 MB), checks its SHA-256 and Microsoft signature, and installs it for the current user only.

### Português Brasil (PT-BR)

#### Novidades

- Boas-vindas: um passeio de oito telas que apresenta as principais áreas a quem é novo no app. Ele só explica, não altera nada no PC e pode ser reaberto em Configurações.
- Widget de monitoramento: dois layouts novos, Discreto e Órbita, além do layout Cartões que já existia.
- Painel de personalização do widget: escolha o layout, as informações exibidas, as cores, o tamanho e a opacidade, e veja uma prévia antes de aplicar.
- Perfil global no Gaming Boost: um perfil para todos os jogos sem escolha própria. Um perfil escolhido para um jogo substitui o global por inteiro. Vem desligado.
- Novo modelo de overlay somente com texto, totalizando onze, com contorno das letras e aparência discreta opcionais.
- Agora você pode escolher o atalho que mostra e oculta o overlay. Combinações inválidas ou já em uso são recusadas.
- Em Atualizações, é possível ignorar uma versão específica de um aplicativo. Versões mais novas continuam sendo oferecidas.
- A Central de Apps agora tem 96 aplicativos. Novos: Paperbat, Madify e RSCode, que abrem a página oficial para instalação manual.

#### Melhorias

- Atualizações e Central de Apps agora preparam sozinhas o WinGet, o instalador de aplicativos do Windows: instalam, reparam ou atualizam, mostram o andamento e permitem cancelar. Um WinGet que funciona é verificado no máximo uma vez por dia.
- As abas do Gaming Boost explicam para que servem e mostram o próximo passo. Os resultados de desempenho são identificados como medição, comparação ou possível indício.
- O instalador oferece abrir o WinCore Manager ao terminar, inclusive após uma atualização iniciada pelo aplicativo.
- A primeira janela agora abre em tamanho suficiente para mostrar o menu inteiro quando a tela permite, e as barras de rolagem foram redesenhadas.
- Na Central de Apps, os aplicativos recomendados cujo nome corresponde à busca aparecem primeiro.

#### Correções

- As opções de mostrar o overlay nos jogos e de medir os quadros agora são mantidas depois de reiniciar o aplicativo.
- Corrigidos textos em português no Desinstalador e no Histórico que mostravam pontos de interrogação no lugar de letras acentuadas.
- Um aviso de operação pendente do WinGet, deixado por uma verificação de componente travada, agora sai quando essa verificação termina e o WinGet responde.

#### Segurança

- Se o Windows não tiver o Instalador de Aplicativo, abrir Atualizações ou Central de Apps baixa o pacote que a Microsoft publica no GitHub (cerca de 300 MB), confere o SHA-256 e a assinatura da Microsoft e instala apenas para o usuário atual.

## 1.1.8 - Stable

### English (EN-US)

#### What's New

- Gaming Boost: a game library with automatic detection of games from Steam, GOG, Epic Games and common game folders. Other games can be added by hand.
- Per-game profiles and sessions. A session applies the profile's power plan, process priority and programs to close, then restores the power plan and priority afterwards. Closed programs are not reopened.
- Profiles can be exported and imported as files that carry no paths, accounts or history.
- FPS and frametime monitoring with PresentMon, along with the CPU, GPU, memory, video memory, temperature and disk readings your PC makes available. Unavailable readings are shown as such.
- Customizable in-game overlay with ten templates and your own saved layouts. It is off by default, appears over windowed and borderless games, and does not cover exclusive full screen. Nothing is injected into the game.
- Capture history, before-and-after comparisons and a diagnosis that points out possible bottlenecks. Gaming Boost does not promise higher frame rates.
- App Center now lists 93 apps. New: AFFiNE, Argus, Arke, Markdown Core, Prism Download Manager and RustyRAR. AFFiNE installs through WinGet; the others open their official page for manual installation.

#### Improvements

- Network and Internet was redesigned: command cards, large indicators, a latency comparison for DNS and a diagnostics summary with what was observed.
- Maintenance is grouped by purpose, shows progress while a tool runs and ends with a result card that states what happened and what to do next.
- Process Monitor cards were redesigned, with integrated charts, network receive and send history and disk read and write figures.
- Benchmark result cards were renewed, and new 3D hardware artwork appears in Process Monitor, Benchmark and Sensors.
- The maintenance log is virtualized. In a simulated SFC and CBS log load, the longest interface stall fell from 112 ms to 27 ms. No real repair was timed.
- Network tables are no longer rebuilt when nothing changed. In a simulated test with 254 devices, 50 such refreshes went from about 2 seconds to 15 ms.
- MarkText was replaced by Markdown Core in App Center.

#### Bug Fixes

- The Process Monitor disk card now follows the current language before its first reading.
- The maintenance log now keeps up to 20,000 lines instead of 600, and says when older lines are cut.

#### Security

- Gaming Boost includes PresentMon 2.6.1 (Intel, MIT), verified against its known SHA-256 before every run. Measuring frames may ask for administrator approval unless your account belongs to Performance Log Users.

### Português Brasil (PT-BR)

#### Novidades

- Gaming Boost: biblioteca de jogos com detecção automática dos jogos da Steam, GOG, Epic Games e de pastas comuns. Outros jogos podem ser adicionados manualmente.
- Perfis individuais e sessões por jogo. A sessão aplica o plano de energia, a prioridade do processo e os programas a fechar definidos no perfil, e depois restaura o plano de energia e a prioridade. Os programas fechados não são reabertos.
- Os perfis podem ser exportados e importados em arquivos sem caminhos, contas ou histórico.
- Monitoramento de FPS e frametime com o PresentMon, junto com as leituras de CPU, GPU, memória, memória de vídeo, temperatura e disco que o seu computador disponibiliza. Leituras indisponíveis aparecem como tal.
- Overlay personalizável para jogos, com dez templates e modelos próprios. Vem desligado por padrão, aparece sobre jogos em janela ou sem bordas e não cobre a tela cheia exclusiva. Nada é injetado no jogo.
- Histórico de capturas, comparativos de antes e depois e diagnóstico que aponta possíveis gargalos. O Gaming Boost não promete aumento de FPS.
- A Central de Apps agora tem 93 aplicativos. Novos: AFFiNE, Argus, Arke, Markdown Core, Prism Download Manager e RustyRAR. O AFFiNE é instalado pelo WinGet; os demais abrem a página oficial para instalação manual.

#### Melhorias

- Rede e Internet foi redesenhada: cartões de comando, indicadores em destaque, comparação de latência no DNS e resumo do diagnóstico com o que foi observado.
- A Manutenção está organizada por finalidade, mostra o andamento enquanto a ferramenta roda e termina com um cartão que informa o resultado e o próximo passo.
- Os cartões do Monitor de Processos foram redesenhados, com gráficos integrados, histórico de recebimento e envio da rede e leitura e escrita do disco.
- Os cartões de resultado do Benchmark foram renovados, e novas ilustrações 3D de hardware aparecem no Monitor de Processos, no Benchmark e nos Sensores.
- O registro de manutenção é virtualizado. Em uma carga simulada de SFC e do registro CBS, o maior bloqueio da interface caiu de 112 ms para 27 ms. Nenhum reparo real foi cronometrado.
- As tabelas de rede não são mais reconstruídas quando nada muda. Em um teste simulado com 254 dispositivos, 50 dessas atualizações caíram de cerca de 2 segundos para 15 ms.
- O MarkText foi substituído pelo Markdown Core na Central de Apps.

#### Correções

- O cartão de disco do Monitor de Processos agora segue o idioma atual antes da primeira leitura.
- O registro de manutenção agora guarda até 20.000 linhas em vez de 600 e avisa quando linhas antigas são cortadas.

#### Segurança

- O Gaming Boost inclui o PresentMon 2.6.1 (Intel, MIT), conferido pelo SHA-256 conhecido antes de cada execução. A medição de quadros pode pedir aprovação de administrador quando a conta não pertence ao grupo Usuários de Logs de Desempenho.

## 1.1.7 - Stable

### English (EN-US)

#### What's New

- The Sensors page was redesigned: one card per component, with 3D models in the Light and Dark themes, large readings, and segmented meters for percentages and classified temperature levels.
- New hardware symbols identify processor, memory, graphics, disk and traffic readings in Process Monitor and Benchmark.
- New vector symbols show status on cards and lists, and identify each confirmation and review window.
- Updates opens the failure review automatically after a batch with failures. You can turn this off in the review window or in Settings.
- RustyFiles and Frame Rust were added to the App Center. Each one opens its official page for manual installation.

#### Improvements

- Dashboard is simpler: it keeps the real-time performance card and no longer has the carousel. Estimates and measured results remain in Benchmark.
- Startup shows each source as soon as it is read and keeps unchanged rows when you return to the page.
- The WMI integrity check shows its progress, result and last run time inside its own card.
- Advanced Uninstaller finds more leftovers for name variants and publisher names, and tells apart files in use from access denied.
- Advanced Uninstaller can select the eligible items of a partially protected folder with a single confirmation.
- The updates table no longer has an ID column. The ID is still shown in the name tooltip and can be searched.

#### Bug Fixes

- When WinCore Manager runs as administrator, leftovers in your user profile can be selected, removed and recovered.
- Advanced Uninstaller: the option to investigate a folder further now works, and selection counts match the listed items.
- Ending a process tree no longer fails when helper processes start or close during the confirmation.
- Portable update recovery works in installation folders with long paths, for updates started from version 1.1.7 or later.
- Closing the app is no longer refused while the optional advanced sensor check is running.
- "Continue in standard mode" now hides the card on Dashboard.
- The Pause button in Process Monitor follows the app theme.

#### Security

- YamlDotNet was updated to 18.1.2 to address the GitHub advisory GHSA-r5w3-c3gf-w53h.
- In administrator sessions, user and machine backups stay in separate stores, and a user backup record cannot restore into machine folders or `HKLM`.

### Português Brasil (PT-BR)

#### Novidades

- A página Sensores foi redesenhada: um cartão por componente, com modelos 3D nos temas Claro e Escuro, leituras em destaque e medidores segmentados para porcentagens e níveis de temperatura classificados.
- Novos símbolos de hardware identificam as leituras de processador, memória, vídeo, disco e tráfego no Monitor de Processos e no Benchmark.
- Novos símbolos vetoriais indicam o estado em cartões e listas e identificam cada janela de confirmação e revisão.
- Atualizações abre automaticamente a revisão de falhas ao fim de um lote com erros. É possível desativar essa abertura na própria janela ou em Configurações.
- RustyFiles e Frame Rust entraram na Central de Apps. Cada um abre a página oficial para instalação manual.

#### Melhorias

- O Painel ficou mais simples: mantém o cartão de desempenho em tempo real e não tem mais o carrossel. Estimativas e resultados medidos continuam no Benchmark.
- Inicializar mostra cada fonte assim que ela é lida e mantém as linhas inalteradas quando você volta à página.
- A verificação de integridade WMI mostra andamento, resultado e horário da última execução no próprio cartão.
- O Desinstalador Avançado encontra mais resíduos com variações de nome e de fabricante e diferencia arquivo em uso de acesso negado.
- O Desinstalador Avançado permite selecionar, com uma única confirmação, os itens elegíveis de uma pasta parcialmente protegida.
- A tabela de atualizações não tem mais a coluna ID. O ID continua na dica do nome e na pesquisa.

#### Correções

- Com o WinCore Manager como administrador, os resíduos do seu perfil de usuário podem ser selecionados, removidos e recuperados.
- No Desinstalador Avançado, a opção de aprofundar a investigação de uma pasta volta a funcionar, e as contagens de seleção correspondem aos itens listados.
- Finalizar uma árvore de processos não falha mais quando processos auxiliares abrem ou fecham durante a confirmação.
- A recuperação de atualização da versão portátil funciona em pastas de instalação com caminhos longos, em atualizações iniciadas a partir da versão 1.1.7.
- O fechamento do aplicativo não é mais recusado enquanto a verificação opcional dos sensores avançados está em andamento.
- "Continuar no modo padrão" agora oculta o cartão no Painel.
- O botão Pausar do Monitor de Processos segue o tema do aplicativo.

#### Segurança

- O YamlDotNet foi atualizado para a versão 18.1.2, em resposta ao alerta GHSA-r5w3-c3gf-w53h do GitHub.
- Em sessões de administrador, os backups do usuário e da máquina ficam em armazenamentos separados, e um registro de backup do usuário não restaura itens em pastas da máquina nem em `HKLM`.

## 1.1.6 - Stable

### English (EN-US)

#### What's New

- Advanced Space Analysis shows a 3D disk that animates to show the scan status.
- Advanced Uninstaller can review and clean up eligible leftovers in `AppData\LocalLow`, with quarantine and restore support.

#### Improvements

- The notification center has a dedicated close button and closes more reliably.
- My Computer is directly below Dashboard. Switching between inventory views is faster, and expanded hardware categories stay open when you return to them.
- Improved contrast for the App Center’s 3D tiles. Benchmark shows a loading indicator while it reads hardware and results history. Dashboard shows when the first CPU readings are pending in administrator mode.
- Process Monitor shows app icons in the overview, explains access denials, and lists protected descendants kept when ending a process tree. An elevated WinCore Manager can end eligible elevated apps from the same Windows account.
- Advanced Uninstaller finds more leftovers for versioned app names and name variants. Large folders group their contents for review, with consistent filters and selection counts. Items linked only by name can be selected individually after reviewing the risk.
- The shutdown dialog is more compact and groups the available actions in one row when space allows.

#### Bug Fixes

- Sidebar focus outlines now appear for keyboard navigation. Canceling a click or touch on a navigation item no longer leaves a focus outline.
- Advanced Space Analysis releases closed windows and their resources.

### Português Brasil (PT-BR)

#### Novidades

- A Análise Avançada de Espaço exibe um disco 3D que usa animação para indicar o estado da análise.
- O Desinstalador Avançado permite revisar e limpar resíduos elegíveis em `AppData\LocalLow`, com suporte a quarentena e restauração.

#### Melhorias

- A Central de Notificações tem um botão próprio para fechar e fecha com mais consistência.
- Meu Computador fica logo abaixo do Painel. A troca entre visualizações do inventário está mais rápida, e as categorias de hardware expandidas continuam abertas ao voltar.
- O contraste dos elementos 3D da Central de Apps foi aprimorado. O Benchmark exibe um indicador enquanto carrega o hardware e o histórico de resultados. No modo administrador, o Painel indica quando as primeiras leituras da CPU ainda estão pendentes.
- O Monitor de Processos exibe ícones dos aplicativos na visão geral, explica recusas de acesso e lista os descendentes protegidos que permanecem ao finalizar uma árvore. Com o WinCore Manager elevado, é possível finalizar aplicativos elevados elegíveis da mesma conta do Windows.
- O Desinstalador Avançado encontra mais resíduos de aplicativos com versões no nome ou variações de nome. Pastas grandes agrupam o conteúdo para revisão, com filtros e contagens de seleção consistentes. Itens associados apenas pelo nome podem ser selecionados individualmente após a revisão do risco.
- A janela de encerramento ocupa menos espaço e agrupa as ações disponíveis em uma linha quando há espaço.

#### Correções

- O contorno de foco na barra lateral aparece na navegação por teclado. Cancelar um clique ou toque em um item deixa de manter o contorno de foco.
- A Análise Avançada de Espaço libera as janelas fechadas e seus recursos.

## 1.1.5 - Stable

### English (EN-US)

#### What's New

- New animated 3D icons and sidebar activity indicators show when a module is working.
- Open the notification center from the sidebar to review operation results and see what is unread.
- Enable or disable native Windows notifications in Settings. The in-app notification center remains available either way.

#### Improvements

- Closing the app requests cancellation for supported tasks and waits for them to reach a safe stopping point. When available, you can return to the app or let the work continue in the background.
- Refined keyboard focus, contrast, and activity indicators across themes and in the collapsed sidebar.

#### Bug Fixes

- Fixed theme colors in the notification panel, sidebar, and safe shutdown overlay.
- Declining a stress test no longer delays later Windows notifications.
- Returning to the app during shutdown now resumes checks for interrupted updates.

### Português Brasil (PT-BR)

#### Novidades

- Novos ícones 3D animados e indicadores na barra lateral mostram quando um módulo está em atividade.
- Abra a Central de Notificações pela barra lateral para consultar resultados de operações e ver quais avisos ainda não foram lidos.
- Ative ou desative as notificações nativas do Windows em Configurações. A Central de Notificações do aplicativo permanece disponível nos dois casos.

#### Melhorias

- Ao fechar, o aplicativo solicita o cancelamento das tarefas compatíveis e aguarda um ponto seguro de parada. Quando disponível, você pode voltar ao aplicativo ou deixar o trabalho continuar em segundo plano.
- Aprimorados o foco por teclado, o contraste e os indicadores de atividade nos temas e na barra lateral recolhida.

#### Correções

- Corrigidas as cores dos temas no painel de notificações, na barra lateral e na tela de encerramento seguro.
- Recusar um teste de estresse deixou de atrasar as notificações seguintes do Windows.
- Voltar ao aplicativo durante o encerramento retoma a verificação de atualizações interrompidas.

## 1.1.4 - Stable

### English (EN-US)

#### What's New

- The Updates indicator in the sidebar animates during checks and supervised app updates, even while you browse other sections.

#### Improvements

- Removed obsolete internal code and simplified older interface components and resources.
- Retired unused prototypes and development tools. The cleanup makes WinCore Manager easier to maintain and slightly reduces the download size.
- Updates from 1.1.3 preserve existing history, data, and settings.

### Português Brasil (PT-BR)

#### Novidades

- O indicador de Atualizações na barra lateral é animado durante buscas e atualizações supervisionadas de aplicativos, mesmo ao navegar por outras seções.

#### Melhorias

- Removido código interno obsoleto e simplificados componentes e recursos antigos da interface.
- Protótipos e ferramentas de desenvolvimento sem uso foram aposentados. A limpeza facilita a manutenção do WinCore Manager e reduz ligeiramente o tamanho do download.
- A atualização a partir da 1.1.3 preserva históricos, dados e configurações existentes.

## 1.1.3 - Stable

### English (EN-US)

#### What's New

- Open Windows advanced startup from Maintenance. WinCore Manager asks for confirmation before restarting.
- App Center adds nine curated apps, bringing the catalog to 86.

#### Improvements

- Reorganized About to make version details, official links, and acknowledgments easier to find. Removed the FixMyPC link.
- Simplified the repository layout and standardized the technical documentation.
- Consolidated overlapping tests and streamlined test execution while retaining safety checks.

#### Bug Fixes

- The update banner now exposes its current status to assistive technology.
- Fixed an error when refreshing Process Monitor after a language change.

### Português Brasil (PT-BR)

#### Novidades

- Abra a inicialização avançada do Windows pela Manutenção. O WinCore Manager pede confirmação antes de reiniciar.
- A Central de Apps ganhou nove aplicativos selecionados, totalizando 86 no catálogo.

#### Melhorias

- A página Sobre foi reorganizada para facilitar a localização da versão, dos links oficiais e dos créditos. O link do FixMyPC foi removido.
- A estrutura do repositório foi simplificada e a documentação técnica foi padronizada.
- Testes sobrepostos foram consolidados e a execução foi simplificada, preservando as verificações de segurança.

#### Correções

- O aviso de atualização agora disponibiliza seu status atual a tecnologias assistivas.
- Corrigido um erro na atualização do Monitor de Processos após uma troca de idioma.

## 1.1.2 - Stable

### English (EN-US)

#### What's New

- Open larger CPU, RAM, GPU, and busiest disk charts from Process Monitor.
- Open Windows Reliability Monitor from Maintenance. Maintenance also offers an administrator-approved check for WMI repository consistency.
- Open the official WinCore Manager website from About.

#### Improvements

- Select an interrupted update to open its diagnostic details. Inconclusive results include next steps based on the available evidence.
- Primary buttons have a subtle 3D finish in the Light and Dark themes. The startup update prompt uses the same primary button style.
- Expanded chart buttons have distinct names for screen readers.
- Network & Internet now appears directly above App Center in the sidebar.
- The network scanner loads its manufacturer lookup data on demand, and Process Monitor uses fewer temporary allocations during sampling.
- Updated the README guides and screenshots to reflect the current interface.

#### Bug Fixes

- Process Monitor now shows Private Working Set in the Memory column. Total working set and private committed memory are available in the process details.
- Fixed references that kept the Network & Internet page and the Windows apps list in memory after leaving those views.

### Português Brasil (PT-BR)

#### Novidades

- Abra gráficos ampliados de CPU, RAM, GPU e disco mais ativo no Monitor de Processos.
- Abra o Monitor de Confiabilidade do Windows pela Manutenção. A Manutenção também oferece uma verificação de consistência do repositório WMI que exige autorização de administrador.
- Abra o site oficial do WinCore Manager pela página Sobre.

#### Melhorias

- Selecione uma atualização interrompida para abrir os detalhes do diagnóstico. Resultados inconclusivos incluem próximos passos com base nas evidências disponíveis.
- Os botões primários ganharam um acabamento 3D discreto nos temas Claro e Escuro. O aviso de atualização na inicialização usa o mesmo estilo de botão primário.
- Os botões de ampliação dos gráficos têm nomes distintos para leitores de tela.
- Rede e Internet agora aparece logo acima da Central de Apps na barra lateral.
- O scanner de rede carrega os dados de fabricantes sob demanda, e o Monitor de Processos faz menos alocações temporárias durante a coleta de amostras.
- Os guias README e as capturas de tela foram atualizados para refletir a interface atual.

#### Correções

- A coluna Memória do Monitor de Processos agora mostra a memória privada residente (Private Working Set). O conjunto de trabalho total e a memória privada comprometida estão disponíveis nos detalhes do processo.
- Corrigidas referências que mantinham a página Rede e Internet e a lista de aplicativos do Windows na memória após sair dessas telas.

## 1.1.1 - Stable

### English (EN-US)

#### What's New

- Added Full Black and Full White themes.
- Added quick filters for all devices, devices with problems, and devices without a driver in My Computer.
- The installed edition now offers available updates at startup. Choose **Download and update** to begin or **Not now** to continue opening the app. Windows requests administrator approval before installation.

#### Improvements

- Modernized the 3D gauges and benchmark score indicators and redesigned progress bars throughout the app.
- Animated the startup logo and added dashboard effects.
- Expanded DNS benchmark results with search, IPv4 and IPv6 filters, recommendation reasons, and individual address copying. Added guidance to the network scanner and DNS benchmark.
- Improved high-contrast support and reduced rendering work for gauges and animations.

#### Bug Fixes

- Fixed the hand cursor appearing over non-interactive content in Network & Internet.

#### Downloads

- See the [v1.1.1 release notes](docs/releases/v1.1.1.md) for the installer and portable ZIP.

### Português Brasil (PT-BR)

#### Novidades

- Adicionados os temas Full Black e Full White.
- Adicionados filtros rápidos para todos os dispositivos, dispositivos com problemas e dispositivos sem driver em Meu Computador.
- A edição instalada oferece atualizações disponíveis na inicialização. Escolha **Baixar e atualizar** para iniciar ou **Agora não** para continuar abrindo o aplicativo. O Windows solicita aprovação administrativa antes da instalação.

#### Melhorias

- Modernizados os medidores 3D, os indicadores de pontuação do Benchmark e as barras de progresso do aplicativo.
- Adicionadas animações ao logotipo de inicialização e efeitos ao Painel.
- Os resultados do benchmark DNS passaram a oferecer pesquisa, filtros IPv4 e IPv6, motivos das recomendações e cópia individual de endereços. O scanner de rede e o benchmark DNS receberam orientações de uso.
- Melhorado o suporte a Alto Contraste e reduzido o trabalho de renderização de medidores e animações.

#### Correções

- Corrigido o cursor de mão sobre conteúdo não interativo em Rede e Internet.

#### Downloads

- Consulte as [notas da versão 1.1.1](docs/releases/v1.1.1.md) para acessar o instalador e o ZIP portátil.

## 1.1.0 - Stable

### English (US)

- Added the **Network & Internet** module: local network scanner with device, manufacturer and MAC identification; DNS benchmark with preferred/alternate informational recommendations; connectivity diagnostics with latency, packet-loss and stability monitoring; traceroute; and links to external speed-test services.
- Added read-only device and driver information in My Computer and removed the old driver updater.
- Added OpenBot and Docker Desktop to App Center, added the WinDirStat local logo under CC BY 3.0, and replaced third-party logos without documented redistribution permission with generic category icons after the official brand-policy review.
- Improved accessibility and usability with resizable tables, complete tooltips and High Contrast fixes in App Center gauges, Process Monitor and the floating widget.
- Improved history and diagnostics export.
- Preserved update and recovery protections. Network diagnostics never change Windows network settings automatically; DNS recommendations are informational; the integrated speed test in Network Diagnostics remains disabled pending authorization.

### Português (Brasil)

- Adicionado o módulo **Rede e Internet**: scanner de rede local com identificação de dispositivos, fabricantes e endereços MAC; benchmark DNS com recomendações informativas de servidores preferenciais e alternativos; diagnóstico de conectividade com monitoramento de latência, perda de pacotes e estabilidade; traceroute; e links para serviços externos de teste de velocidade.
- Adicionadas informações de dispositivos e drivers, somente leitura, em Meu Computador, e removido o antigo Atualizador de Drivers.
- Adicionados OpenBot e Docker Desktop à Central de Apps, incluído o logo local do WinDirStat sob CC BY 3.0 e substituídos por ícones genéricos de categoria os logos de terceiros com restrição de marca após a revisão das políticas oficiais.
- Melhorados acessibilidade e usabilidade com tabelas redimensionáveis, tooltips completos e correções de Alto Contraste nos medidores da Central de Apps, no Monitor de Processos e no widget.
- Melhorados o histórico e a exportação de diagnósticos.
- Preservadas as proteções de atualização e recuperação. O diagnóstico de rede não altera configurações do Windows automaticamente; as recomendações DNS são informativas; o teste integrado de velocidade do Diagnóstico de Rede permanece desabilitado enquanto a autorização estiver pendente.

[Release notes / Notas de release](docs/releases/v1.1.0.md)

## 1.0.2 - Stable security update

### English (US)

- Updated the shipped .NET runtime to 10.0.16 and required a patched shared runtime for Advanced Sensors.
- Added a clean-folder portable migration that preserves data and settings while replacing the recovery helper.

### Português (Brasil)

- Atualizado o runtime .NET distribuído para 10.0.16 e exigida a versão compartilhada corrigida para Sensores Avançados.
- Adicionada a migração portátil para uma pasta nova, com preservação de dados e configurações e substituição do recuperador.

[Release notes / Notas de release](docs/releases/v1.0.2.md)

## 1.0.1 - Stable

### English (US)

- Added diagnostics for individual update failures in the current batch and history.
- Distinguished SMART health from documented remaining drive life.
- Added live total RAM usage and improved the process details control.
- Fixed the empty-history message in App Center.
- Improved the update selection review and expanded project documentation and download verification guidance.

### Português (Brasil)

- Adicionado o diagnóstico de falhas individuais de atualização no lote atual e no histórico.
- Separadas a condição SMART e a vida útil restante documentada da unidade.
- Adicionados o uso total de RAM em tempo real e um controle mais visível para os detalhes do processo.
- Corrigida a mensagem de histórico vazio na Central de Apps.
- Melhorada a revisão da seleção de atualizações e ampliados os guias do projeto e de verificação de downloads.

[Release notes / Notas de release](docs/releases/v1.0.1.md)

## 1.0.0-rc.27 - Release candidate (pre-release)

- Expanded Advanced Uninstaller investigation and selective cleanup with pre-uninstall metadata, data protection, quarantine, verifiable backups, history and guarded recovery.
- Registry keys stay in place when KTM is unavailable. Eligible keys can still be backed up and verified.
- Improved responsiveness during investigation and review of large result lists.
- Added Device Manager and Disk Management shortcuts and a confirmed Explorer restart in Maintenance.
- Added startup investigation progress, a Windows Notifications shortcut in Tweaks and a new My Computer summary tab.

See the [bilingual release notes](docs/releases/v1.0.0-rc.27.md) for details and limitations.

## 1.0.0-rc.26 - Pre-release

- Improved eligible startup controls, measured startup impact and recovery of startup changes.
- Refreshed App Center inventory and improved identification and partial-result handling.
- Compacted the Process Monitor header and improved WinGet process supervision.

See the [bilingual release notes](docs/releases/v1.0.0-rc.26.md) for details and limitations.

## 1.0.0-rc.25 - Pre-release

Changes since 1.0.0-rc.24:

- Maintenance reuses the Windows Events viewer; Cleanup analyzes user Temp on demand and shows valid ETA only.
- Process Monitor keeps friendly names stable and opens executable locations. App Center shows real installed-check progress, combines inventory sources and prevents selecting confirmed installed apps.
- Advanced Uninstaller offers optional authorized residue analysis after uninstall, followed by review and explicit confirmation. Evidence-based identification, protection, backup, quarantine and recovery are improved.
- Startup supports more eligible sources and staged batch changes, with elevation when required and protections for critical components.
- Decimal units and culture-aware numeric parsing are consistent across displays; Windows tweaks have clearer grouping.
- Reliability, localization, concurrency and automated coverage were improved following technical and independent review.

See the [bilingual release notes](docs/releases/v1.0.0-rc.25.md) for details and limitations.

## 1.0.0-rc.24 - Pre-release

Changes since the published 1.0.0-rc.23.

### Added

- **The update queue continues after an individual failure** when there is no real conflict. A consolidated report shows what was installed, failed or remained pending.
- **An app with more than one installed version can be confirmed** instead of blocking the queue.
- **Inventory comparison before and after an update**, with bounded revalidation and no infinite rechecks.
- **Organized progress for delegated work:** percentage, downloaded amount, speed, estimated time remaining and overall progress have their own places in Updates and on the startup screen.

### Changed

- **The startup screen separates download and verification information** and shows the downloaded amount against the total size, speed, estimated time remaining and the transition between phases.
- **Maintenance shows its state and progress bar immediately.** SFC, DISM and CHKDSK progress is read more accurately, the log is updated promptly and Full Repair shows progress by stage.
- **The Advanced Uninstaller and Startup resolve more original local icons**, including MSI resources without an extension, AppX/MSIX packages, shortcut icons and Shell resources, with bounded cache and deduplicated queries.
- **App Center uses the official Viber account-domain icon source** and carries translation corrections. Authorized local and remote sources are preserved.

### Improved

- **Delegated installers started by WinGet and App Center remain supervised**, including when they hand work to another process.
- **Sensitive maintenance operations stay supervised**, SFC and DISM are protected from involuntary termination, and an authorized cancellation is preserved.
- **Icon identity association and theme presentation** in the Advanced Uninstaller and Startup.
- **Release Automation** detects a stale official checkout, accepts only an authorized fast-forward and validates the official notes before any signature. The P-256 authentication path is unchanged.

### Fixed

- An individual update failure no longer interrupts the valid remaining queue.
- Repeated or infinite package rechecks no longer occur.
- Download and verification transitions no longer present mixed or stale information.
- Maintenance percentage parsing and CHKDSK progress interpretation were corrected.
- Output truncation in the affected checks was corrected, and the WPF test suites were stabilized.

See the [bilingual release notes](docs/releases/v1.0.0-rc.24.md) for validation and pending physical checks.

## 1.0.0-rc.23 - 2026-12-09 (pre-release)

Changes since the published 1.0.0-rc.22.

### Added

- **Opening `WinCoreManager.exe` again restores the window that is already running**, including from the system tray, with the current page, widget and operations. The activation channel is isolated by Windows account, session and installation folder and respects integrity levels.
- **Start WinCore Manager with Windows** in Settings, off by default, using the per-user Windows startup entry. It is never enabled automatically and reports a stale path, another copy or an entry disabled by Windows instead of taking it over.
- **Daily WinGet maintenance at startup.** At most once every 24 hours, WinCore checks the App Installer and updates it from the Microsoft Store when the installed WinGet is older than the supported version. It uses one fixed Microsoft product and the current user, does not run elevated, and is not a general app updater.
- Real download progress in Updates: percentage, downloaded size, speed and an estimated time remaining when WinGet reports them, with a horizontal indeterminate bar otherwise.

### Changed

- **Tweaks is one page.** The Basic/Advanced selector, the expandable groups and the Background apps section were removed; every adjustment is an individual card in catalog order. Apply, undo, history and the Delivery Optimization check remain.
- **Sensors is shorter.** The collapsible advanced diagnostics section was removed. The sensor sources, readings, thermal protection, Pause and Drive Health remain.
- **The Uninstaller page is titled Advanced Uninstaller**; the sidebar keeps the short name.
- **Updates no longer shows the Source column.** The source remains in the data WinGet uses.
- **Cleanup shows one horizontal progress bar from the first click.** It stays indeterminate until the first category finishes and then tracks completed categories. The Disk Cleanup categories list was removed; the Windows Disk Cleanup button remains.
- Process Monitor hides Memory Compression from the list, highlights and recommendations while keeping the global RAM figures.
- The updater and the P-256 package authentication path are unchanged.

### Improved

- Closing eligible apps covers more common applications, including packaged, portable and per-user ones, with the same identity, rights, integrity, file and protection checks before any action.
- Stability, security and supervision of the startup maintenance, download progress and single-instance channel. A detachable WinGet operation is started once and keeps its receipt for recovery.

### Fixed

- Startup maintenance and other detachable WinGet operations no longer run on the pseudoconsole, so they keep running after the startup screen stops waiting.
- The daily maintenance window counts the time between boots.
- A close request without confirmation in Updates keeps the current download supervised and offers the tray while it continues.
- A repeated or stalled progress frame no longer resets the download measurement or hides a real percentage.

### Security

- The single-instance channel accepts one fixed activation message, is isolated by user, session and installation, rejects remote clients and only restores the existing window. It does not transfer paths, options or privileges, and process identity is checked through the kernel before any message is read.
- Process action eligibility requires a verified Windows image and creation time, the same user and interactive session, a non-elevated target, a compatible integrity level, a local fixed drive, retained file handles and checks against protected Windows, security and WinCore processes.

See the [bilingual release notes](docs/releases/v1.0.0-rc.23.md) for validation and pending physical checks.

## 1.0.0-rc.22 - 2026-12-07 (pre-release)

Changes since the published 1.0.0-rc.21.

### Added

- **Process Monitor:** overview with CPU, memory, GPU, busiest disk and global network traffic; process list, app groups and tree with icons and details; CPU, working set, private memory, I/O, GPU use and GPU memory per process where Windows reports them; local recommendations; and a history of requested actions. Close, end process and end tree are limited to eligible apps with a verified identity. There is no per-process network monitoring.
- **Background execution and system tray:** choose between exiting and keeping the app in the tray, with a tray menu and notification.
- **WinCore Monitor widget:** CPU, GPU, memory and Windows volume with recent graphs and available temperatures; draggable, with opacity, always on top, theme toggle and reset.
- **Always close WinCore Manager** option in the close dialog, and **Ask before closing** in Settings to bring the question back.
- **Tweaks Basic and Advanced modes.** Advanced adds game capture, search indexing, Widgets, Edge background and startup boost, Delivery Optimization, suggestions, sync, appearance and hibernation, mostly as shortcuts to Windows or Edge settings.
- Larger **Privacy & Security** catalog, including permissions, search, clipboard and Windows features, with shortcuts to native settings pages.
- An explanation for each listed service: use, benefits, effects of disabling it and what to consider.
- More apps in App Center, now 74.
- Contextual close confirmation that lists the running operations and offers only safe choices.
- Scheduling an uninstall to run after the update queue.
- Progress for the update check, the queue and each package phase.
- **First-start language selection:** a new copy shows a bilingual English and Português window before the startup screen. The choice is saved in `settings.json`; closing the window ends the startup without saving, and automatic updating starts only after confirming. Existing users keep their preferences, and older settings without a language keep Portuguese (Brazil).

### Changed

- **`CheckUpdatesOnStartup` has a new meaning.** With it enabled (the default, and kept for people who already had it on), startup checks, downloads, verifies and **installs** an eligible update without a WinCore confirmation, then restarts. Previously it only checked. It can be turned off in Settings as **Automatically update on startup**; manual installation still asks for confirmation. Closing the startup screen postpones the update.
- **Privacy & Security uses one catalog** by category instead of two modes. The old `PrivacyMode` preference is ignored.
- Windows notifications are a shortcut to the Windows settings page; the earlier Windows tips policy and its restore stay in a collapsed section of the same card.
- **Process action eligibility** now matches verified product and publisher against the app catalog, outside the System, Drivers and Security categories, instead of four fixed profiles.
- Detailed drive health moved to Maintenance, before Windows events; Sensors keeps summary cards and a shortcut.
- Advanced Space Analysis sits below the Windows volume card, full width.
- App Center keeps a category sidebar beside one continuous list.
- Settings shows the execution mode first, followed by appearance and widget. About describes the current modules.
- External links in Maintenance ask for confirmation before opening.

### Improved

- Real loading progress in Tweaks, Privacy and Process Monitor, with readings reused during the session.
- Cleanup shows real counts while the first category is scanned, then progress by finished category.
- Clearer states for unavailable, stale and missing readings in Process Monitor.
- Keyboard navigation, localization and layout in the new pages.

### Fixed

- The reason an update queue blocks package changes is now explained.
- A scheduled uninstall is revalidated after waiting for a reservation.
- Stability fixes found during review in the new features: process action lifecycle and tree results, concurrent icon loading, startup screen cancellation, Services after loading, invalidation of Tweaks readings and reading of state files.

### Security

- Automatic startup updates use the same authenticated path as manual ones: P-256 signature and publisher key, SHA-256, package identity and eligibility, channel and downgrade checks, single instance, interactive session, recovery and rollback. Windows and UAC protections are unchanged.
- Process actions revalidate PID and creation time, file, owner, session, integrity and protection, refuse a tree when any member cannot be verified, and require confirmation for forced actions.

### Performance

- Lower startup time, startup CPU and working set in controlled comparisons with 1.0.0-rc.21, fewer allocations in Tweaks and Privacy, and no memory growth in realistic navigation tests. Scope and figures, including one increase in Dashboard CPU, are in the [release notes](docs/releases/v1.0.0-rc.22.md).

## 1.0.0-rc.21 - 2026-12-05 (pre-release)

### Added and changed

- Improve navigation responsiveness, reduce redundant visual work, allocations and duplicate queries, optimize logo decoding and clean up animation clocks and scrollbar fade waits.
- Improve elevated updater handling and preserve user identity and authenticated recovery safeguards. The owner reports manual validation including administrator mode.
- Show Cleanup loading progress and volume information independently, with fewer allocations during analysis. Load Tweaks categories independently with background queries, a bounded cache and safe cancellation.
- Enlarge App Center logos, remove decorative backgrounds and update graphics. Add manual downloads for Soulseek and Visual C++ All-in-One, remove the individual recommended Visual C++ entry, preserve legacy kits and improve the minimum window layout.
- Add access to Windows Malicious Software Removal Tool and Windows Memory Diagnostic, with safeguards for native tool launch and a third-party recovery indication linking to the project's website.

### Fixed

- Correct Kits concurrency, improve control lifetimes and create Sensors details on demand while preserving existing protections.

See the [bilingual release notes](docs/releases/v1.0.0-rc.21.md) for controlled performance measurements and outstanding validation.

## 1.0.0-rc.20 - 2026-12-04 (pre-release)

### Added and changed

- Clean user Temp files, present decimal GB and MB, and improve Advanced Space Analysis with a storage map and conditional remaining-time estimates.
- Apply concurrency rules per operation and resource, allowing compatible Maintenance diagnostics and app operations while protecting repairs and servicing conflicts. Manual confirmation remains pending.
- Add interpreted Maintenance summaries; improve Uninstaller confirmation, leftover review, quarantine, restoration and recovery; refine Services presentation.
- Improve hardware, motherboard, chipset and firmware inventory; export My Computer to TXT; add thermal classification and session alerts.
- Improve accessibility, focus and Benchmark tooltips; simplify calibration presentation; integrate 40 local App Center logos. WCS-1 and the authenticated updater remain unchanged.

### Fixed

- Address stability, startup, localization, recovery and resource-management issues, including the four P1 audit findings.

See the [bilingual release notes](docs/releases/v1.0.0-rc.20.md) for validation and known limitations.

## 1.0.0-rc.19 - 2026-12-04 (pre-release)

### Added

- Export the filtered Windows events to a local UTF-8 TXT report with individual occurrences, original messages and collection limitations.
- Cycle through live performance, the offline hardware estimate and the last compatible benchmark on the Dashboard. Viewing the panel never starts a benchmark.
- Open a WCS-1 methodology guide from Benchmark and review the test details before confirming a measurement.

### Changed

- Clarify the app-update offer and success actions, animate the working status and show tailored guidance to review or dismiss an interrupted update warning.
- Clarify labels, cursors and contextual tooltips in Benchmark. The overview distinguishes the hardware estimate, compatible measurement composition and measured results.
- Emphasize the installed-app scan and its progress in App Center. About shows the catalog count dynamically and explains P-256 package authentication, Authenticode, authorship and licenses.

See the [bilingual release notes](docs/releases/v1.0.0-rc.19.md) for the remaining limitations.

## 1.0.0-rc.18 - 2026-12-04 (pre-release)

### Added

- App Center lists 72 applications in collapsible categories with per-category counts. After a manual refresh, 61 entries have product or product-family icons available offline. Availability and installation use the existing review and confirmation flow. [#14](https://github.com/rsehenth/WinCore-Manager/pull/14)
- The Dashboard shows recent Windows alerts. Maintenance lists Windows events in read-only mode, with filters, grouped occurrences and access to the original messages. [#13](https://github.com/rsehenth/WinCore-Manager/pull/13)
- The Windows Apps uninstaller inventories built-in Windows apps and applies scope-specific eligibility, protection and confirmation checks before removal. [#18](https://github.com/rsehenth/WinCore-Manager/pull/18)
- Privacy & Security groups the privacy options and their history. The compact Services tab inventories 16 services. Up to 15 support reversible startup-type changes and start, stop or restart, subject to individual restrictions, dependencies, permissions and external policy. Windows Biometric Service is protected. [#15](https://github.com/rsehenth/WinCore-Manager/pull/15)
- The **Background apps** section in Tweaks lists packaged apps from the Windows catalog. It shows their background permissions and running state and supports confirmed per-app changes, revalidation, previous-batch restore and history. Startup remains the place to review classic Win32 startup entries.
- Benchmark module (Overview, Processor, Graphics, Memory, Disks, Network, Stress test, History) ported from StellarHub 3.0.0 under GPL-3.0. It computes a WinCore Score with the WCS-1 methodology: a weighted geometric mean of processor 30%, graphics 30%, disk 25% and memory 15%. A score is marked partial when any component was not measured. See `docs/BENCHMARK.md`.
- The overview shows a performance rating derived from the score against the reference (Basic, Intermediate, High performance, Enthusiast). It is a score band only: it does not indicate game performance or identify bottlenecks, and stays separate from the partial and provisional markings.
- The Benchmark overview can display the original score from a compatible complete run, a WCS-1 composition of compatible component measurements, or the offline hardware index v1. Estimates and compositions stay in the overview and do not create history records. [Hardware index](docs/BENCHMARK-ESTIMATIVA.md)
- Reference methodology structure: every reference is registered with identifier, unit, hardware, conditions, measured value, verifiable origin and validation state (`BenchmarkMethodology`). The first empirical WCS-2 candidate was measured with the WinCore engine itself on a single real machine (19 slots, `Preliminary`) and stays experimental: WCS-1 remains active until the full multi-machine calibration (`docs/BENCHMARK-CALIBRACAO.md`, raw data in `docs/benchmark/wcs2/`).
- The disk test uses an exclusive temporary file (`CREATE_NEW` + `FILE_FLAG_DELETE_ON_CLOSE`). It checks the final handle path, refuses junction folders and limits the total written. The test never opens a physical disk.
- The stress test (processor, graphics or both) enforces thermal protection inside the engine. It stops on temperature, sensor loss, calculation errors, graphics failure or maximum time. All stress modes require reliable temperature readings for the selected components.
- The internet test runs only on request. It caps transfers at 200 MB in each direction, shows a data-use warning, and is excluded from the score.

### Changed

- Sensors is the main view for physical-drive health. Dashboard and My Computer show compact summaries. Maintenance links to the full view, and Cleanup gives Advanced Space Analysis a dedicated entry point. [#11](https://github.com/rsehenth/WinCore-Manager/pull/11), [#12](https://github.com/rsehenth/WinCore-Manager/pull/12)

### Fixed

- The first manual App Center refresh downloads missing icons even after the user has browsed with an empty cache. The catalog has more room for results in short windows.
- Startup and Uninstaller resolve real executable, package and registry icons, with a fallback for entries without a usable image. [#17](https://github.com/rsehenth/WinCore-Manager/pull/17)
- The Windows x64 portable package keeps the root WebView2 loader and omits the identical SDK copy and SDK reference XML files, so the existing package verifier accepts the layout.
- The graphics test could never produce a score: the navigation guard of the isolated WebView2 host cancelled its own `NavigateToString` load (its internal URI is not stable across WebView2 versions), so every complete run came out partial without graphics. The first navigation is now accepted and later ones stay blocked. Found during the first real-hardware collection.
- Processor measurements of the managed BLAKE2b kernel depended on process history: freshly started processes measured the initial JIT tier (93 MB/s) while warm processes measured the optimized tier (246 MB/s). The kernel now warms up adaptively until its throughput stabilizes. Found during the first empirical calibration.

### Known limitations

- Real Windows validation of privacy changes, service startup changes and service run controls is required before publication. [Validation matrix](docs/rc18-privacy-services.md#homologação-obrigatória-antes-da-publicação)
- Eleven App Center entries lack a verified product or product-family logo on clean installations. [Coverage and sources](docs/APPCENTER-EXPANSAO.md#cobertura-medida-pela-sonda-de-serviço)
- Scores that include the processor are labeled provisional in the interface, history and exports.
- GPU temperature, clock, power and VRAM are read only on NVIDIA (NVML). Without a reliable temperature reading, graphics stress is blocked. WebGL2 scoring remains available on compatible AMD and Intel adapters, pending real-hardware validation.
- Processor reference values are provisional. The .NET kernels differ from StellarHub's CPython kernels, so processor points are not comparable to the StellarHub Score. The first empirical collection covered one machine. Full validation on the required hardware matrix remains pending.

## 1.0.0-rc.17 - 2026-12-03 (pre-release)

### Changed

- Sensors is now the main place for drive health, with one card per physical drive; missing power-on hours are shown as unavailable. My Computer and the Dashboard show a compact summary with a link to it, and Maintenance replaces the full panel with a shortcut.
- Cleanup highlights Advanced Space Analysis in a card at the top of the page. The analysis dialog is unchanged and remains read-only.
- Keep the startup splash visible for at least 2.4 seconds while the interface and initial dashboard work run, and longer when that initialization takes more time.
- Recheck elapsed time after each splash delay to ensure the 2.4-second minimum is met even when a delay completes early.
- Add opt-in, filtered and bounded first-chance diagnostics for missing-file and loader errors; unhandled errors also produce a bounded, sanitized local crash log independently of opt-in tracing.
- App Center allows package review after availability is checked, without requiring a full installed-app scan first. Existing validation, confirmation and supervised execution remain in place.
- App Center hides exit code zero for verified successful installations while keeping exit codes for failures in the queue and history.
- Update failure rows open a diagnostic with the recorded result, exit code, time, observed phase and redacted excerpts. Retrying goes through the existing update review and safety checks.
- Maintenance displays a waiting message immediately and records when tool output was last received; progress remains indeterminate until a percentage is reported.
- Uninstaller inventory retains an unambiguous date from duplicate registry views and consults Windows Installer for a uniquely identified MSI product. MSI dates are labeled as installation or servicing dates.

### Known limitations

- On Windows 11 Enterprise, a supervised standard-user installation of 7-Zip 26.06 succeeded through App Center and was confirmed in Windows inventory. Administrator mode and the remaining rc.17 changes still require real validation. The exact cause and remedy for an update failure may remain unknown; available diagnostic excerpts do not prove a cause.
- Install dates are unavailable when trustworthy metadata is absent. MSIX and package-manager date coverage still requires investigation.
- Three cross-volume quarantine integration tests were skipped locally because they require TEMP and WINCORE_QUARANTINE_SECOND_VOLUME on distinct local NTFS volumes; that topology remains unverified in this run.
- DFC-02: ARQUIVADO — NÃO REPRODUZIDO RECENTEMENTE. The historical missing-file error on first run was not reproduced in recent checks. Its original cause remains unknown. Diagnostic instrumentation was improved to support analysis if it recurs; reopen only on new evidence. Unhandled errors are written to a bounded, sanitized `Diagnostics\unhandled-errors.log` under the data folder, with stage, site and origin, independently of opt-in tracing.

## 1.0.0-rc.16 - 2026-12-02 (pre-release)

Changes accumulated since the public rc.14; rc.15 was prepared locally and was not published.

### Added and changed

- Refreshed visual identity, logo, icon, banner, Light and Dark themes, loader, splash, scrollbars and documentation screenshots. The splash no longer enforces a three-second minimum.
- Synchronize Windows activation status between Dashboard and hardware inventory when a known result becomes available.
- Authenticated portable updates verify the signed recovery helper declaration, reserve space for all changed files, and retain rollback until the new interface confirms readiness. Compatible pinned installations prefer a signed update offer; incomplete jobs with backup evidence remain available for inspection.
- Supervised ProgramData cleanup binds the approved folder to its volume and file identity and checks it during the Recycle Bin operation. Permanent deletion is not used as a fallback.
- Elevated maintenance cancellation uses an authenticated control connection, queues cancellation until the elevated process connects, and reports cancellation only after its exit is confirmed.
- An internal release menu, exact-commit CI and clean-tree gates, package and source verification, checksums and official notes from the approved commit support preparation of the four release artifacts.

### Fixed

- DFC-01: prevent recursively nested global error dialogs when layout repeatedly fails inside the modal error dialog, which could exhaust the stack. Repeated errors are logged and the app exits after the single dialog is dismissed. The original exception behind the historical crash was not captured, so its elimination is not claimed.
- Harden update recovery and rollback, including authenticated readiness and recovery identity, disk-space accounting and safe cleanup of abandoned staging. Correct release-gate CI evidence retrieval.

### Known limitations

- DFC-02, the missing-file dialog, remains unresolved; its cause has not been established.
- The public rc.14 has no embedded P-256 trust anchor and cannot install the first authenticated version automatically. Migrate manually. P-256 package authentication is separate from Windows Authenticode signing.
- The first bootstrap requires independent verification; changing the trusted key requires a new manual bootstrap. Use short local paths if Windows path-length limits interfere.
- SensorHost setup remains blocked without production Authenticode; hardware-dependent operations have not been validated across all physical systems.

*Resumo em português:* identidade visual renovada, sincronização da ativação do Windows, atualizador e recuperação autenticados mais robustos, cancelamento elevado e remoção supervisionada mais seguros, proteção contra diálogos de erro aninhados e automação interna de releases. A migração da rc.14 é manual; DFC-02 continua sem causa comprovada.

## 1.0.0-rc.15 (local candidate, not published)

- New visual identity (logo, icon, banner, installer images), refined Light and Dark themes, WinCore loader and slimmer scrollbars.
- Splash screen: the three-second minimum added in rc.14 was removed.
- Updater hardening: authenticated UI readiness with rollback, publisher-signed recoverer identity, stricter packaging and publication gates. The signed release gate is now enabled and requires a tag-coherent version (`X.Y.Z` or `X.Y.Z-rc.N`); at that preparation stage, no signed release existed and publishing awaited the production P-256 key.
- Safer supervised removal of ProgramData leftovers and fixes to the elevated cancellation channel.
- README screenshots and bilingual documentation refreshed.

## 1.0.0-rc.14 - 2026-12-01 (pre-release)

### Fixed

- Maintenance: the interface no longer stays locked after a maintenance operation ends. Persistent receipts are released automatically once the tool's exit is conclusively observed — including failures and cancellations — and a stale lock clears itself through periodic reconciliation, without intervention.
- Maintenance: supervised cancellation. SFC and DISM checks stop promptly; repairs are interrupted only after an explicit confirmation warning, and the process terminated is always exactly the one this app started (identity captured at spawn, never matched by name). Existing protection against conflicting operations is preserved.
- App updater: manifest validation failures no longer block updates for known installed versions. When the manifest cannot be read (network, CDN or repository revision), the update proceeds as the standard WinGet upgrade, which validates the manifest at the source — including the scenario observed with Node.js. Transient network failures get one short retry; installer failures now carry the log's final excerpt.
- Driver updater: download offers now require the device to be present and eligible, so there are no more downloads without a purpose for disconnected devices; the progress indicator stays indeterminate until a real percentage arrives and failed downloads show the Windows error code (HRESULT) on the row.

### Added

- Maintenance: live progress — a determinate bar when the tool reports a real percentage, SFC activity tracked from this run's CBS.log, and a CBS.log summary at the end.
- Maintenance: the maintenance page stays usable after failures or cancellations.
- Code signing preparation: `docs/SIGNING.md` documents what the SmartScreen warning is, the Authenticode signing pipeline with verification, and how anyone can verify a download.

### Changed

- Splash screen: the boot splash lasts at least three seconds, with the wait on a dispatcher timer so the interface thread is never blocked; error and exit paths reveal the main window immediately. Asynchronous preloading is preserved.

### Known limitations

- The portable ZIP is unsigned. Automatic update installation remains unavailable until the production P-256 key is provisioned; no disposable key was used to simulate production signing.

*Resumo em português:* corrige o bloqueio persistente da interface após operações de manutenção, com liberação automática de recibos quando a saída da ferramenta é comprovada e reconciliação periódica de bloqueios antigos; melhora o cancelamento supervisionado de SFC e DISM, com confirmação explícita para interromper reparos e encerramento apenas do processo exato iniciado pelo aplicativo; adiciona progresso real e acompanhamento do CBS.log; torna o atualizador de aplicativos mais confiável — falhas de validação de manifestos não impedem mais atualizações (incluindo o Node.js), com retentativa para falhas de rede e trecho final do log do instalador; melhora a seleção, o download e as mensagens de erro do Atualizador de Drivers; splash screen com duração mínima de três segundos e carregamento assíncrono; documentação de assinatura de código e do aviso do SmartScreen. A instalação automática de atualizações continua bloqueada até a chave P-256 de produção ser provisionada.

## 1.0.0-rc.13 - 2026-12-01 (pre-release)

### Added

- Advanced leftover cleanup: eligible leftovers under ProgramData can now be removed under supervision. Each candidate is checked against ownership-evidence criteria, removal asks for explicit confirmation, and elevated permission is requested through an authenticated handoff when needed. Eligible folders go to the Windows Recycle Bin; there is no permanent-delete fallback.

### Changed

- Leftover detection classifies ProgramData folders with more ownership evidence, so folders without sufficient evidence stay protected.

### Known limitations

- Protected leftover removal depends on eligibility criteria and your confirmation. Leftovers without enough ownership evidence remain protected. There is no guarantee of removing every leftover of an uninstalled program.
- The portable ZIP is unsigned. Automatic update installation remains unavailable until the production P-256 key is provisioned.

*Resumo em português:* a limpeza avançada passa a permitir a remoção supervisionada de resíduos elegíveis em ProgramData, com critérios de evidência de propriedade, confirmação explícita, elevação autenticada quando necessária e envio à Lixeira, sem exclusão permanente. Resíduos sem evidências suficientes permanecem protegidos. A instalação automática de atualizações continua bloqueada.

## 1.0.0-rc.12 - 2026-11-30 (pre-release)

### Changed

- Dashboard: reduced repeated work while updating the overview.
- Drivers: Windows Update can download an offered driver package without installing it. The installation flow keeps its existing eligibility and confirmation checks.
- Advanced leftover cleanup: the protected leftovers panel explains why these items require manual review. Machine cleanup remains blocked.

### Known limitations

- The portable ZIP is unsigned. Automatic update installation remains unavailable until the production P-256 key is provisioned.

*Resumo em português:* melhora o desempenho do Painel, permite baixar drivers sem instalá-los e torna informativo o painel de resíduos protegidos. A limpeza privilegiada e a instalação automática de atualizações continuam bloqueadas.

## 1.0.0-rc.9 - 2026-11-30 (pre-release)

`1.0.0-rc.7` and `1.0.0-rc.8` were local laboratory builds and were not published.

### Changed

- Updater: when the update cannot be authenticated, **Download ZIP** is now a main button in Settings instead of sitting under the advanced preferences. The download shows real progress, can be canceled and checks size and SHA-256 against GitHub metadata. That is an integrity check, not a publisher signature.
- Updater, for authenticated builds: **Download and update** replaces **Update now**, and the update banner shows download progress and a cancel button.

### Fixed

- Updater: package verification and the update helper compare the full SemVer of the app binary, pre-release label included, so a package of another release candidate is refused.
- Updater: clearer messages for a failed download, a failed verification and a full disk.

### Known limitations

- **Automatic update installation is not available in this version.** The production P-256 key has not been provisioned; update by downloading the ZIP and extracting it.
- Unsigned binaries. Driver installation, app installation, real uninstalls, startup changes and repairs are not signed off across physical hardware.
- SensorHost setup stays blocked.

*Resumo em português:* o botão Baixar ZIP passa a ficar em destaque nas Configurações, com progresso, cancelamento e conferência de integridade; a comparação de versão do updater passa a considerar o SemVer completo. A instalação automática continua bloqueada até existir a chave P-256 de produção.

## 1.0.0-rc.6 - 2026-11-30 (pre-release)

### Fixed

- App Center: searching no longer draws the results over the recommended catalog. The search view shows one **Search results** heading and a single list, with matching recommended apps first.

*Resumo em português:* corrige a sobreposição de textos na busca da Central de Apps. As limitações conhecidas da rc.5 continuam valendo.

## 1.0.0-rc.5 - 2026-11-30 (pre-release)

First public release since `0.2.0-rc.5`. It also contains everything in the local candidates `0.2.0-rc.6` to `1.0.0-rc.4` listed below; where a later entry differs from an earlier one, the later one applies.

### Added

- Start-up splash screen with the WinCore logo, mountain art and an animated progress bar, in Dark, Light and high contrast, with no added delay.
- Driver installation through Windows Update, after confirmation and with administrator rights, with OEM package backup and a restore point request.
- Startup can turn Store app startup tasks off and on.
- TraceDraw, Stirling PDF and .NET Framework 3.5 in App Center; 30 recommended apps.
- Persistent **Full list** view of the hardware inventory in My Computer.
- Update check across Stable and Prerelease channels with an update banner.

### Changed

- Distribution is now a portable ZIP only. The Inno Setup installer is discontinued; see the README for the manual migration.
- The combined application is licensed under GPL version 3 (it was MIT), and each release ships the corresponding source ZIP.
- New illustrated icons, refined Dark and Light themes, redrawn Dashboard gauges and uniform progress bars.
- Drivers and App Center no longer query on page open.
- Maintenance cancellation is reported at once, with a wait counter.
- Privacy & Security offers seven policies; "Activity publishing" was removed.
- CPU temperature is read again on supported Intel processors when WinCore runs as administrator and PawnIO is installed.
- READMEs rewritten, with 11 real screenshots.

### Fixed

- Uninstaller: legitimate entries that were blocked are selectable again, with Registry and Windows Installer verification and a digest-bound confirmation for executables.
- WinGet works in administrator sessions.
- Updates no longer stay locked when an installer leaves its app running.
- Slow first start in English.

### Known limitations

- Unsigned binaries. The production P-256 key is not provisioned: this candidate does not install updates by itself, and moving to a newer one is done by extracting its ZIP.
- Driver installation, app installation, real uninstalls, startup changes and repairs are not signed off across physical hardware.
- SensorHost setup stays blocked.

*Resumo em português:* tela de abertura, instalação de drivers pelo Windows Update, correções no Desinstalador e no WinGet, ícones e temas revisados. Distribuição apenas em ZIP portátil, sob GPLv3, com atualização manual enquanto não houver chave P-256 de produção.

## 1.0.0-rc.4 (local candidate) — visual refinement

- Updates, Uninstaller and Startup summary cards use the new illustrated icons.
- Drivers no longer queries Windows Update when the page opens; only the local inventory is read. App Center no longer checks installed apps on open; use Check installed.
- Update progress shows the plain phase instead of a "detailed progress unavailable" message.
- Maintenance cancellation reports immediately and keeps a live wait counter. In an elevated session the read-only checks (SFC verify, DISM CheckHealth/ScanHealth) are now stopped; repairs are never killed.
- Dashboard gauges redrawn; operation progress bars share one height.

## 1.0.0-rc.2 (local candidate)

- Uninstaller verifies registry and MSI context, protects machine-wide EXE launches with Windows ACL checks, and binds confirmation to the executable digest. User-scope uninstallers run under the standard desktop token.
- Drivers loads SetupAPI inventory alongside Windows Update and displays compatibility and optional-offer status before selection.
- Privacy actions wrap in narrow windows. My Computer adds a persistent Full list view over the shared hardware inventory.
- App Center adds TraceDraw and Stirling PDF installation through verified catalog entries, plus the official Stirling PDF MSI fallback and Windows servicing for .NET Framework 3.5 where supported.
- The combined release uses GPLv3 and packages the corresponding source alongside the portable ZIP.

## 1.0.0-rc.1 (local candidate)

- Uninstaller: legitimate machine-scoped entries are selectable again. The registry-snapshot
  comparison and the explicit-command rule stay, but the launch gate for executable uninstallers is now
  the pinned image digest (fixed at consent, re-verified at launch with the directory pins) instead of
  the Program Files ACL heuristic that rejected Steam, Battle.net (`C:\ProgramData`), games installed on
  other drives and publisher-owned ACLs. A per-user app is no longer refused just because the session is
  elevated (it runs in the same session, the way BCU does). MSI products whose ARP entry is under HKLM
  while the Windows Installer database registered them per user (ArtCraft Launcher, Blender, Python
  Launcher, Teams Meeting Add-in) are verified with the context-agnostic `MsiQueryProductState` ported
  from StellarHub's `msi_installed`, and products listed by `MsiEnumProductsEx` no longer duplicate a row
  that already has an ARP entry. A real probe of this machine's inventory went from 25 blocked entries
  to 0 (evidence: VisualHarness `--uninstall-readonly`).
- Driver Updater: the page now shows the results of a valid search immediately (the search stays in the
  session's ViewModel) and starts one automatically only when there is no valid result — StellarHub's
  `last_search` behavior, without duplicate Windows Update queries. Offer eligibility is evaluated
  against PRESENT devices (including devices that still have no driver), not only against
  `Win32_PnPSignedDriver` rows, the way StellarHub's `_devices_for`/`_classify` does. A non-selectable
  offer now shows its exact reason: the official offer restriction (not applicable / requires user
  interaction) first, then the device state (disconnected ghost / no hardware match).
- App Center: every curated package ID was verified with `winget search --id <ID> --exact --source
  winget` — 21 of the 30 recommendations now have a trusted WinGet package and full install flow
  (vc-redist, DirectX, .NET Desktop Runtime 11, Python, Java, Kiro, OpenCode, Qoder, Command Code,
  ArtCraft, Recordly, Arroxy, Mister Download Manager join the previous eight). Cards that stay
  link-only keep an official-icon loader too, and icon URLs were added from each vendor's official
  domain with the persistent 7-day cache and negative caching (no arbitrary downloads per open).
- Privacy: the "Activity publishing" (Publicação de atividades) control was removed from the Tracking
  and diagnostics tab and from the fixed catalog. Existing backups on disk are preserved and the real
  Windows policy is never changed by this removal.
- About: third-party credit entries were removed from the interface; the app now points to the official
  repository, where `THIRD-PARTY-NOTICES.md`, `NOTICE-*.md` and the license texts keep the attribution
  and distribution obligations (they also ship inside the portable ZIP's `Licencas` folder).
- Licensing: the new StellarHub ports (present-device eligibility, exact offer reasons, last-search
  behavior) are registered in `NOTICE-StellarHub.md`.

## 0.2.0-rc.10 (local candidate)

- WinGet in administrator mode: the desktop-user worker token is duplicated with the access rights
  `CreateProcessWithTokenW` requires (the missing `TOKEN_ADJUST_DEFAULT`/`TOKEN_ADJUST_SESSIONID` made the
  launch fail with native code 5), and when Windows cannot supply a verified standard context of the same
  account, winget runs directly in the elevated desktop context with the alias verified and pinned — the way
  StellarHub runs it. Updates and App Center no longer become entirely unusable.
- Driver Updater: Windows Update hardware IDs are matched the way StellarHub matches them (multi-string
  offers, revision suffixes, separator boundaries), a failed `InstallationBehavior` read no longer makes a
  real offer unselectable, bundled offers are eligible, the driver EULA is accepted through the official API
  right before download, and the signature column says "Cataloged by Windows Update" — precisely what was
  verified — instead of "Not verified" for every cataloged offer.
- Uninstaller: machine-scoped MSI products are verified through the Windows Installer service (product state
  and installation context) instead of the registry-ACL whitelist that rejected legitimate installs; the
  field-by-field snapshot and ACL gates remain for executable uninstallers, where a tampered binary would
  actually run. MSI products listed only by `MsiEnumProductsEx` are no longer blanket-blocked.
- Icons: the icon extractor (ported from StellarHub) runs in every session, extracts at 48 px with
  `SHDefExtractIconW`, adds the MSI ProductIcon and the program's own installation-folder executable as
  sources, persists PNGs on disk with mtime/size invalidation and negative entries, and falls back to the
  Explorer application icon instead of initials when an executable has no icon of its own. Startup Store
  entries get their package icon again (binding fixed).
- Dashboard: the standard-mode notice is now a card that explains what needs elevation and offers
  "Restart as administrator" (consent is the UAC prompt itself) and "Continue in standard mode"; an elevated
  session shows a discreet "Administrator mode active" indicator.
- Licensing: StellarHub (GPL-3.0, commit `b06b84b`) portions are documented in
  `NOTICE-StellarHub.md` and `THIRD-PARTY-NOTICES.md` with the derived-work distribution obligations.

## 0.2.0-rc.9 (local candidate)

- Driver Updater installs confirmed, eligible offers through Windows Update with UAC when needed, OEM INF backup, native progress and installed-version verification.
- Hardware inventory regression tests render Portuguese explicitly. The WinGet regression verifies that a changed source is refused before launch.

## 0.2.0-rc.8 (local candidate)

- Updates no longer stay locked when an installer leaves its app running after WinGet returned 0 (Ollama). "Verify completion" concludes once a fresh inventory shows the requested version, and "Dismiss warning" always releases after confirmation unless WinGet itself is still running.
- Startup can enable and disable Store app startup tasks with the same per-user switch as Task Manager. Tasks set by policy stay read-only.
- Driver Updater prepares a plan for selected Windows Update drivers.
- CPU temperature is read directly through an installed PawnIO driver when WinCore runs as administrator. A standard session still waits for the signed SensorHost.
- Optional diagnostics: `tools/Start-WinCoreDiagnostics.ps1` captures the runtime stack of a crash and, with `WINCORE_DIAGNOSTICS=1`, sanitized details of unhandled errors.

## 0.2.0-rc.7 (local candidate)

- Publish an update offer and its matching status together so the banner can show the current check result.
- Let the Uninstaller retry its initial inventory after a failed scan and localize inventory and missing-file messages in Portuguese and English.
- Cover the first navigation to Settings and reopening a portable profile in automated WPF tests.
- Remove the release-candidate label from About.

## 0.2.0-rc.6 (local candidate)

- Distribution is now exclusively a Windows x64 portable ZIP (`WinCoreManager-<version>-win-x64-portable.zip`), optional `.zip.sig` signature and `SHA256SUMS.txt`, built without Inno Setup. Historical `installer/` files are preserved in the repository, and legacy Setup installations are excluded from automatic ZIP updates with manual migration guidance.
- WinCore checks official GitHub Releases on startup (configurable) across Stable and Prerelease channels, picks the highest compatible Windows x64 portable SemVer above the installed version while ignoring drafts and releases without the expected ZIP, surfaces an update banner on open, applies authenticated updates after confirmation, and reports the result on restart.
- Portable ZIP and package manifest authentication use ECDSA P-256 (`WinCoreUpdatePublisherPublicKey`) without requiring commercial Authenticode or SignPath for the portable archive; SHA-256 integrity checks and manual ZIP downloads remain available while the production P-256 key is pending.
- Privileged gates remain enforced: SensorHost administrative setup explains its production Authenticode requirement, and driver installation explains that it remains disabled pending validation.

## 0.2.0-rc.5 - 2026-11-29 (pre-release)

### Added

- Windows installer (Inno Setup) with per-user or all-users installation, choice of folder, optional
  shortcuts and an advanced-features page. It installs no service or driver. The portable ZIP remains.
- App Center 2.0: dynamic WinGet search (`winget` and `msstore`) by name or exact ID, multiple
  selection, application kits, queue and history.
- Privacy & Security page: eight Windows privacy policies with undo (administrator required) and
  read-only Defender, SmartScreen, firewall and UAC status.
- Driver Updater: installed driver inventory, Windows Update search and third-party package export.
  Driver installation is disabled.
- Windows Apps view for eligible optional apps; scheduled tasks and Store app tasks in Startup.
- SensorHost service, protected setup helper and Advanced Setup, with a first-run choice and a
  Settings card. Installation is blocked until the binaries have a production signature.

### Changed

- Dark is now the default theme.
- Refined Nebula interface and better accessibility: names read by assistive technology and switches
  that work through UI Automation.
- **CPU Package temperature now comes only from SensorHost, which cannot be installed in this release,
  so it is not shown.** rc.4 could show it from an elevated session with PawnIO.

### Fixed

- Security, stability and localization defects found in the internal audit, the virtual machine
  validation of the application and the final review, including SensorHost start-up race conditions,
  the .NET runtime prerequisite check, privacy permissions and History sorting.

### Known limitations

- Unsigned build. App Center installation, SensorHost temperatures on physical hardware and driver
  installation are not validated. The installer's install, upgrade and uninstall paths have not been
  tested on a clean system.

*Resumo em português:* primeira versão com instalador do Windows, Central de Apps 2.0, Privacidade e
Segurança, Atualizador de Drivers (sem instalação) e a configuração avançada preparada, porém
bloqueada por falta de assinatura. A temperatura da CPU deixa de aparecer até o SensorHost ser liberado.

## 0.2.0-rc.4 - 2026-11-27 (pre-release)

- Redesigned interface across every page and window, with dark, light and high contrast themes,
  vector icons and decorative art. The light theme remains the default.
- New goat logo as the application icon.
- Dashboard with live CPU, memory, GPU and system drive gauges, compact drive health, recent activity
  and quick links. The gauges reuse the Sensors monitoring session and pause when the window is inactive.
- Intel CPU Package temperature with optional per-core readings through a separately installed PawnIO
  driver, SATA SSD temperature and endurance estimates, and clearer unavailable states.
- The default window is larger (1280 x 820).
- Advanced Space Analysis with a configuration dialog, live file and folder previews, quick discovery,
  SHA-256 duplicate review, sortable rankings and a navigable space map.
- Sensors in the side navigation with drive activity, shared NVMe SMART readings and WDDM utilization
  where available. My Computer retains the hardware inventory and links to Sensors.
- App Center navigation label in both supported languages.
- Smaller self-contained portable ZIP with trimmed standalone update and recovery helpers.

## 0.1.0 - 2026-11-26 (pre-release)

First public version.

- Dashboard, Updates, Maintenance, Uninstaller, Startup, Cleanup, Tweaks, My Computer, Essentials, History, Settings and About.
- Application updates through WinGet with supervision, hidden updates and supervised recovery of interrupted operations.
- Leftover scan with backup before removal.
- Light and Dark themes; English (US) and Portuguese (Brazil).
- Portable, self-contained Windows x64 package with an independent Recovery assistant.
- Local operation history stored in SQLite.

In-app self-update is not enabled in this version.
