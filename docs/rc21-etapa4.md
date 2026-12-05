# RC.21 — Etapa 4 de responsividade de Tweaks

## Reprodução e causa

A base desta etapa é `19f62f4781bfbf2579cd9878a140c45e1dc3121c`. A referência oficial RC.20 permanece em `ef817d17ff228d847b1006c7a82527ad0307784e`.

1. O teste STA segura a leitura de política de apps num provedor. Uma thread de observação posta trabalho na Dispatcher com prioridade `Input` enquanto o provedor ainda está bloqueado. Na base, o callback só pode rodar depois que o provedor solta a Dispatcher. O teste expira em 1 s e libera a fixture.
2. Um segundo teste segura apenas AppX de forma assíncrona. A Dispatcher processa o callback e as linhas de energia e pasta existem, mas `CanExecute` recusa usar seus ajustes até AppX terminar. Na base, esse teste falha na disponibilidade de Aplicar. Os dois resultados negativos estão em `tweaks-baseline-red.trx`.

O shell selecionava Tweaks e disparava um único comando. `TweaksViewModel` aguardava ajustes, apps e restauração antes de liberar `IsBusy`. O snapshot de `TweakService` era produzido fora da UI, porém agrupava energia, opções de pasta, opções visuais sem apresentação na tela, recuperação do diário e disponibilidade das ferramentas. A consulta WMI já corria em segundo plano. Seu resultado aguardava a conclusão dos apps para aparecer.

Em `BackgroundAppsService`, o `WaitAsync` do semáforo completava em linha quando não havia concorrência. `ReadPolicy` então rodava na Dispatcher, incluindo Registro, autoridade de gestão e a espera síncrona por `dsregcmd /status` (limite de 15 s). Após a espera assíncrona por AppX, as continuações voltavam à UI para inspecionar processos e produzir o snapshot, incluindo as leituras de permissões e diário. O inventário Win32/MSI abria uma varredura adicional para tentar obter metadados de ícones. O provedor de produção enumera programas Win32/MSI e o catálogo de Tweaks já usa apenas famílias AppX aprovadas. A identidade do pacote e o local de instalação para o ícone já chegam com AppX. [Shell](../src/WinCoreManager/ViewModels/MainViewModel.cs) · [Tweaks](../src/WinCoreManager/ViewModels/TweaksViewModel.cs) · [Serviço de apps](../src/WinCoreManager/Services/WindowsFeatures/BackgroundAppsService.cs) · [Provedor Windows](../src/WinCoreManager/Services/WindowsFeatures/WindowsBackgroundAppsPlatform.cs)

O bloqueio real coincide com a janela da política síncrona. A espera de AppX apresenta outro efeito. O processo continua assíncrono enquanto os controles aguardam o estado global antigo. Os primeiros quadros da página já eram desenhados antes dessa espera. A latência residual de renderização e agendamento aparece em ambas as versões.

## Comportamento entregue

- Energia, pastas, abertura de desempenho visual, disponibilidade de Proteção do Sistema, restauração WMI e apps publicam resultados independentemente. O mesmo comando global de atualização funciona durante a consulta automática e reaproveita tarefas que já estão lendo a respectiva categoria. O botão de proteção fica disponível mesmo com WMI pendente. Leituras esperadas que falham mantêm o diagnóstico local e as operações dependentes bloqueadas.
- As sondagens síncronas de política, processos, permissões e diário passam pela thread de trabalho do serviço de apps, sob o semáforo existente. AppX continua assíncrono. O inventário Win32/MSI saiu desse caminho, e as famílias duplicadas são identificadas em uma passagem de agrupamento. Os ícones usam a identidade AppX já produzida pela plataforma. O catálogo tem até nove famílias aprovadas, mantendo a lista limitada e a rolagem existente.
- O mesmo ViewModel reaproveita por 30 s um inventário completo, inclusive suas linhas. Energia, pasta e demais leituras correntes são reconsultadas depois que a atualização anterior termina. A navegação rápida reaproveita a atualização em curso. A atualização manual dispensa o cache e compartilha a leitura se ela ainda estiver ativa. Aplicar e reverter reconsultam as dependências da alteração. O serviço verifica estado, política, identidade do pacote e diário novamente antes de efetuar a escrita.
- O cancelamento de apps é local e propaga o token a AppX e `dsregcmd`. O resultado atrasado de um provedor que não coopera é descartado. O fechamento sinaliza as consultas de Tweaks e segue pelo encerramento já coordenado. WMI e outras chamadas nativas síncronas ainda podem precisar retornar antes de observar o token. Uma resposta posterior ao cancelamento fica fora da interface.
- Os três pontos e o texto ficam no cartão que está carregando. O cartão dos apps distingue cancelamento, falha de inventário ou de política, inventário vazio, filtro sem resultados e dados disponíveis. O componente existente respeita a preferência de animação do Windows. As capturas incluem PT-BR e EN-US, Dark e Light, em 840 × 420 e 1280 × 820 DIPs.

As confirmações existentes, o diário de reversão, o SQLite, os direitos e o escopo de usuário são usados no mesmo fluxo de escrita. Os ajustes de energia e pasta compartilham o diário e serializam as escritas entre si. Apps têm sua própria proteção. Consultas de Tweaks deixam Manutenção, Desinstalador e os demais módulos disponíveis. O código de `WindowsServicingGate`, `BatchLease`, recibos, resultados incertos, operações delegadas, reservas, atualizador autenticado e proteções da Limpeza permanece o da base.

## Perfil Release

O VisualHarness hospedou a janela, a navegação e as páginas reais em Release. Os provedores simulam uma espera síncrona de política de 350 ms, AppX assíncrono de 1.200 ms, processos de 90 ms, inventário Win32 de 180 ms, energia de 180 ms, leitura da pasta de 35 ms, teste da ferramenta visual de 20 ms e WMI de 260 ms. A fixture devolve três pacotes aprovados. Nenhum comando alterou o Windows na medição. Houve três processos novos por versão com o mesmo aquecimento, tema Dark, tamanho 1280 × 820, durações e percurso. O percurso cobre a primeira visita, Histórico e retorno durante AppX, Painel e retorno após a conclusão, atualização manual e seis ciclos rápidos de navegação. As amostras brutas e as três rodadas do executável reconstruído estão nas evidências.

O primeiro quadro é o primeiro callback de renderização WPF depois da seleção. A apresentação útil é a primeira amostra com linhas de energia ou pasta habilitadas ou com a ferramenta de desempenho disponível. A amostra de conclusão espera o inventário e o fim das consultas. Um callback `Input` pendente por vez mede a fila da Dispatcher aproximadamente a cada 20 ms. O maior intervalo entre callbacks inclui a cadência do amostrador. CPU e memória são amostradas a cada 100 ms no processo do VisualHarness, que hospeda WPF e o app. CPU está normalizada pelos processadores lógicos. Os picos de memória são amostrais. O heap foi lido do último GC e a memória gerenciada estimada foi lida sem forçar coleta.

| Mediana por rodada na série de validação | Base | Candidato |
| --- | ---: | ---: |
| Primeiro quadro / controles úteis, ms | 62 / 2.201 | 67 / 92 |
| Energia / pastas prontas, ms | 2.201 / 2.201 | 316 / 94 |
| Desempenho visual / restauração prontos, ms | 2.201 / 2.201 | 92 / 321 |
| Apps de política até publicação / AppX sozinho, ms | 1.858 / 1.200 | 1.690 / 1.201 |
| Total / atualização manual, ms | 2.201 / 2.137 | 1.701 / 1.748 |
| Retorno com cache, quadro / controles úteis, ms | 33 / 2.101 | 35 / 47 |
| Dispatcher p50 / p95, ms | 0,11 / 15,72 | 0,11 / 34,83 |
| Maior espera na Dispatcher / intervalo sem callback, ms | 365 / 382 | 170 / 171 |
| CPU média / pico, % do sistema | 2,53 / 8,66 | 2,54 / 7,81 |
| Working Set / Private Bytes, pico em MiB | 245,3 / 168,0 | 253,9 / 174,9 |
| Memória gerenciada estimada / heap no último GC, pico em MiB | 30,0 / 23,4 | 32,4 / 27,8 |
| Seis retornos rápidos, mediana / máximo do quadro, ms | 23 / 34 | 29 / 47 |
| Inventários de apps no percurso / varreduras Win32/MSI em Tweaks | 4 / 4 | 2 / 0 |

As maiores pausas da base coincidem com o trabalho síncrono da política. A série confirma a remoção dessas pausas da Dispatcher, a apresentação independente e a redução de consultas no percurso. As diferenças de quadro, p95 e memória exigem repetição no percurso integrado e carga representativa. O relógio de AppX permanece praticamente igual com o mesmo provedor. O arquivo `comparativo-depois.json` contém a série do binário recompilado após o commit, com mínimo, mediana e máximo por métrica. `comparativo-validacao.json` contém a série da tabela.

A sondagem dos provedores reais, somente leitura e em três rodadas sequenciais, mediu as medianas de 1,50 ms em energia, 0,08 ms nas opções de pasta, 0,24 ms na checagem da ferramenta visual, 54,61 ms em política, 2.332 ms em AppX, 831 ms na observação de processos e 57,34 ms no inventário Win32/MSI retirado de Tweaks. WMI respondeu `AccessDenied` em 5,88 ms de mediana. Isso mede a recusa da sessão padrão. A duração de uma consulta autorizada de restauração ainda depende do host. O perfil medido é do processo em foreground, incluindo o custo da UI e do amostrador. Os processos auxiliares e o DWM ficam fora dos contadores de CPU e memória do processo.

## Verificação e evidências

As regressões STA cobrem Dispatcher com política bloqueada, AppX lento, energia lenta, publicação independente, comandos compatíveis, deduplicação, cache e expiração, atualização manual, falha e inventário vazio, cancelamento e resposta obsoleta, mesma identidade entre UI e provedor, aplicação e reversão com histórico SQLite em fixture, navegação e fechamento da janela real durante consulta. Os testes de apresentação cobrem dois idiomas e temas. A rodada direcionada de desenvolvimento registrou 203 aprovações. As regressões finais incluem as proteções de concorrência, encerramento, configurações, histórico e otimizações prévias atingidas.

Evidências em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa4`. `README.md` descreve os comandos e os arquivos. `entrega.txt` registra SHA, versão informacional, hashes, build, testes e smoke portátil após o commit. A homologação UAC real da Etapa 2 continua pendente com a mesma conta e com credenciais de outra conta. Os gargalos restantes da Limpeza continuam no backlog. A Etapa 7 inclui a suíte completa e a repetição das medições da Dispatcher. A homologação manual fica com o proprietário.
