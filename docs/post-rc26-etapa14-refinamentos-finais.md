# RC.27 — Etapa 14: atalhos nativos e refinamento da experiência

Baseline: HEAD `9094f9d2827fe7939f0500c1aaeeb9c6bbe66830` (13C complementar aprovada), binários do baseline em `ed81752a0ba8736fbf4e1266e0d07af91be76d06`. Versão declarada: `1.0.0-rc.26`. A etapa não altera o Desinstalador Avançado, seus contratos de remoção, quarentena, recuperação, backups ou Registro. E11-M02 segue parcial, com as pendências da 13C preservadas para as Etapas 15A e 15B.

As seis melhorias entram no mesmo ciclo, em módulos que a 13C não toca.

## 1. O que mudou

| Área | Mudança |
| --- | --- |
| Manutenção | Três cartões depois de Diagnóstico de Memória, nesta ordem: Gerenciador de Dispositivos, Gerenciamento de Disco e Problemas com a barra de tarefas? |
| Tweaks | Cartão Notificações do Windows logo depois de Opções de Pasta |
| Inicializar | Barra horizontal com percentual e texto no lugar dos três pontos durante a leitura |
| Meu Computador | Aba Resumo do Meu Computador, primeira e selecionada ao abrir |

Cada texto novo existe em PT-BR e EN-US nos mesmos arquivos `Strings.resx` e `Strings.en-US.resx`. O teste de paridade de chaves da suíte continua verde.

### Esclarecimento sobre as "abas" de Meu Computador

A página não tinha abas. Tinha dois modos exclusivos, Por categoria e Lista completa, escolhidos por botões de opção. A nova aba entrou como o primeiro desses botões, que passam a ser três. Os dois modos antigos, o relatório exportável, o cartão de saúde dos discos e a preferência salva continuam como estavam. A preferência salva só escolhe entre os dois modos detalhados. O Resumo é sempre o ponto de partida.

## 2. Imagens do proprietário

Os quatro arquivos foram copiados, sem alterar os originais, para `src/WinCoreManager/Assets/Icons/`. O SHA-256 de cada cópia confere com o original.

| Original | Recurso | Uso |
| --- | --- | --- |
| `dispositivos.png` | `device_manager.png` | Cartão Gerenciador de Dispositivos |
| `harddisk.png` | `disk_management.png` | Cartão Gerenciamento de Disco |
| `fileexplorer.png` | `explorer_restart.png` | Cartão Problemas com a barra de tarefas? |
| `notifications.png` | `notifications_settings.png` | Cartão Notificações do Windows, chave `Art.notifications_settings` em `Themes/Icons.xaml` |

Todas têm 512 × 512 px, 32 bits com canal alfa e 96 dpi, o mesmo formato do ícone de memória já usado. Entram no executável pelo padrão `Assets\Icons\*.png` do projeto, como `pack://application:,,,/WinCoreManager;component/...`. Nenhum XAML aponta para OneDrive ou caminho absoluto. O teste `Owner_images_are_embedded_in_the_assembly_as_512px_transparent_pngs` lê os quatro recursos de dentro do assembly e confere assinatura PNG, dimensões e tipo RGBA.

## 3. Manutenção

### Gerenciador de Dispositivos e Gerenciamento de Disco

`WindowsTool` ganhou `DeviceManager` (`devmgmt.msc`), `DiskManagement` (`diskmgmt.msc`) e `Notifications` (`ms-settings:notifications`). O mecanismo é o `WindowsTools` que já abre o Agendador de Tarefas e o Desempenho: caminho absoluto em System32 com verificação de arquivo seguro, `ShellExecute` e as mesmas mensagens de falha, cancelamento e permissão. O WinCore não executa nenhuma ação dentro dessas ferramentas. Formatar, excluir partições ou mexer em drivers depende só do que a pessoa fizer na janela do Windows, sob o UAC do próprio Windows.

O comando `OpenShellToolCommand` aceita só `devices` e `disks`. Qualquer outro valor é ignorado. Cada abertura vira um registro no Histórico, com sucesso ou falha.

### Reiniciar o Explorer

Fluxo do botão Corrigir:

1. Confirmação com o texto aprovado. Recusar não toca em nada e não grava histórico.
2. `ExplorerRestartService.RestartAsync`, fora do thread de interface. O botão fica desabilitado enquanto roda e o resultado aparece no próprio cartão, com leitura automática para tecnologias assistivas.
3. O resultado vem da evidência observada, nunca de uma suposição.

Identificação do shell (`WindowsExplorerShellHost.Probe`). O shell é o dono da janela de área de trabalho (`GetShellWindow`). Só é aceito se:

- está na mesma sessão do WinCore;
- a imagem é exatamente `%WINDIR%\explorer.exe`;
- o token pertence ao mesmo usuário do WinCore.

Qualquer divergência levanta `ExplorerContextUnavailableException` e **nada é encerrado**. Isso cobre outra conta, outra sessão, shell personalizado e acesso negado. A instância exata é encerrada pelo identificador e pela hora de início, o que evita encerrar um processo que tenha reaproveitado o PID. O WinCore não usa `taskkill /im explorer.exe` nem varre processos por nome.

Contexto administrativo. Se o WinCore está elevado, o token padrão da área de trabalho é capturado **antes** do encerramento, com `WindowsSessionCapabilities.OpenStandardDesktopToken`, o mesmo caminho que o produto já usa para abrir o navegador e executar o trabalhador padrão. Essa função recusa token de outro usuário, de administrador e elevado. Se o token não pode ser provado, o Explorer não é encerrado. A mensagem pede para abrir o WinCore sem privilégios de administrador. É o caso do Administrator Protection, em que o token elevado pertence a outra identidade. Com o token capturado, um Explorer reiniciado manualmente nasce com `CreateProcessWithTokenW` e herda o contexto normal do usuário, não o do WinCore.

Sequência e tempos (`ExplorerRestartTimings.Default`):

| Fase | Limite | Fundamento |
| --- | --- | --- |
| Encerramento | 10 s | `TerminateProcess` é quase imediato. 10 s cobre um shell preso em I/O |
| Retorno automático | 8 s | O Windows relança o shell sozinho em 1 a 3 s (`AutoRestartShell`). 8 s evita um segundo Explorer |
| Verificação | 15 s | Um shell frio em disco lento pode levar vários segundos para criar a barra |

Se o Windows não relançar o shell, a sonda é repetida imediatamente antes do lançamento manual, porque um segundo `explorer.exe` abriria uma janela do Explorador de Arquivos em vez de assumir o shell. Se `explorer.exe` já não existia, nada é encerrado e o ciclo segue direto para o relançamento.

Resultados possíveis, com a frase mostrada:

| Status | Quando | Histórico |
| --- | --- | --- |
| Restored | Shell novo e janela `Shell_TrayWnd` do mesmo processo observados | Sucesso |
| Unverified | Shell novo sem barra observada, ou lançamento sem shell detectado. A mensagem ensina Ctrl+Shift+Esc → Executar nova tarefa → `explorer.exe` | Interrompido |
| NotAvailable | Usuário, sessão ou token não comprovados. Nada foi encerrado | Falha |
| TerminateFailed | O processo não saiu no tempo. Nada foi lançado | Falha |
| StartFailed | Encerrado, mas o lançamento falhou | Falha |
| Busy | Já há uma reinicialização em curso | Nenhum |

O texto de sucesso diz que a barra foi **detectada**. Não diz que está visível ou funcional. A confirmação visual cabe ao proprietário.

Concorrência. Um semáforo estático garante uma reinicialização por vez no processo, mesmo com mais de um modelo de interface. O comando também se desabilita durante a execução. Depois que o shell é encerrado, o cancelamento deixa de ser honrado, para nunca abandonar a área de trabalho sem shell.

Não há alteração de Registro, tarefa agendada, serviço, UAC ou Administrator Protection.

## 4. Tweaks: Notificações do Windows

O cartão fica logo depois de Opções de Pasta e abre `ms-settings:notifications` pelo mesmo `WindowsTools`. Não lê nem altera nenhuma configuração. A página de Tweaks não separa os modos Básico e Avançado. Essa preferência existe só para o assistente de sensores. O cartão é, portanto, incondicional e aparece em qualquer configuração. `TweakService.OpenTool` aceita `Notifications` além de Desempenho e Proteção do Sistema e continua recusando as demais.

## 5. Inicializar: progresso real

Fontes consultadas pelo inventário (`StartupInventory`): pastas de inicialização (usuário e comum), chaves Run do Registro (HKCU, HKLM 64 e 32 bits), tarefas agendadas, tarefas de aplicativos da Microsoft Store e, por último, a leitura de impacto do WDI. Cada fonte e a fase de impacto são **fases reais**. O total é conhecido de antemão e é a soma das fontes registradas mais a leitura de impacto, quando há leitor.

- `IStartupInventory.LoadAsync(IProgress<StartupScanProgress>, CancellationToken)` é um método com implementação padrão. Inventários que não reportam, como as fixtures antigas, seguem funcionando e mostram a barra indeterminada.
- `StartupInventory` reporta `(0, total)` ao começar e `(n, total)` quando cada fase termina, inclusive quando uma fonte falha e vira aviso de leitura parcial.
- O percentual é `concluídas × 100 / total`, limitado a 99. A barra some quando a leitura termina, sem passar por 100 %. Não há temporizador e não há valor inventado.
- `StartupViewModel` numera cada leitura. Relatórios de uma leitura cancelada, anterior ou já terminada são descartados, e o valor nunca recua dentro da mesma leitura.
- Antes do primeiro relatório a barra é indeterminada com o texto sem porcentagem.
- Texto: `Lendo entradas de inicialização do Windows... 45%` / `Reading Windows startup entries... 45%`.
- Visual: o mesmo `MarqueeProgressBar` de Manutenção, com o texto acima.

Preservados sem alteração: Atualizar, Cancelar, pesquisa, filtros, contadores, linhas já exibidas, seleção, pendências, Aplicar, Descartar e impacto. Cancelar mostra "Consulta cancelada." e esconde a barra. Leitura parcial mostra os avisos existentes de varredura incompleta. A fase de aplicar alterações mantém o indicador de três pontos de antes, porque o escopo é só a leitura.

Limite conhecido: o progresso é por fase, não por entrada. Dentro de uma fase longa, como as tarefas agendadas, a barra espera. As fontes não expõem contagem interna, e instrumentá-las exigiria mudar as cinco implementações de `IStartupSource` e seus testes sem ganho de segurança.

## 6. Meu Computador: Resumo

`HardwareOverview.Build` projeta as seções que `HardwareViewModel.RefreshAsync` já leu. **Não faz consulta própria**: sem WMI, sem SMBIOS, sem cache novo e sem atualização periódica. Resumo e abas detalhadas leem os mesmos campos e não podem divergir. A projeção é recalculada junto com o inventário e, ao trocar de aba, nenhuma leitura nova ocorre (`Overview_is_the_default_first_tab_and_reuses_the_single_inventory_read`).

Ordem e conteúdo:

| Categoria | Linha principal | Linha secundária |
| --- | --- | --- |
| Sistema operacional | Nome com edição | Arquitetura · Versão · Build |
| Placa-mãe | Fabricante e modelo | Chipset, só quando o inventário o identificou |
| Processador | Fabricante e modelo | Núcleos · Threads |
| Memória RAM | Capacidade instalada | DDR · velocidade configurada · Módulos (por exemplo 2 × 8 GB) |
| Placa de vídeo | Um item por GPU | Memória de vídeo dedicada, quando informada |
| Armazenamento | Um item por unidade física | Tipo (HDD, SSD SATA, SSD NVMe ou SSD) · Capacidade |

Regras:

- Partições e volumes são filhos das unidades e nunca aparecem. A firmware BIOS/UEFI não entra em Placa-mãe.
- Dado ausente vira "Informação indisponível", em tom neutro, com o estado do provedor como linha secundária. Nada é estimado.
- O tipo de armazenamento só aparece quando o provedor o identificou. "Desconhecido" não vira tipo.
- RAM é mostrada em múltiplos binários (16 GiB como 16 GB), como na embalagem. O detalhe da aba Por categoria usa a formatação decimal existente.
- **Integrada versus dedicada não é indicada.** O inventário não traz um sinal confiável. A memória de vídeo dedicada é mostrada quando existe, e a distinção fica a cargo do nome do modelo.
- Cartões compactos em grade adaptável, ícones e estilos de texto já existentes, sem gráficos, medidores ou animações. O cartão de saúde dos discos e as listas detalhadas aparecem só nas duas abas detalhadas.
- Os textos compostos passam pelo catálogo de tradução existente. As chaves `Hardware.Overview.*` entraram na lista de prefixos do catálogo (`LocExtension.BuildCatalog`). Sem isso, a tradução para EN-US de "Núcleos: 6 · Threads: 12" não ocorria. O teste de tradução cobre isso.

## 7. Arquivos principais

| Arquivo | Papel |
| --- | --- |
| `Services/ExplorerRestartService.cs`, `Services/WindowsExplorerShellHost.cs` | Serviço testável e host real do Explorer |
| `ViewModels/MaintenanceViewModel.Shell.cs` | Comandos de Manutenção |
| `Services/WindowsFeatures/WindowsTools.cs`, `TweakService.cs` | Novas ferramentas e lista de abertura de Tweaks |
| `Services/Startup/StartupInventory.cs`, `ViewModels/StartupViewModel.cs`, `Views/StartupPage.xaml` | Progresso real |
| `Services/Hardware/HardwareOverview.cs`, `ViewModels/HardwareViewModel.cs`, `Views/HardwarePage.xaml` | Resumo |
| `Localization/LocExtension.cs` | Prefixo `Hardware.Overview.` no catálogo |
| `tools/VisualHarness/PostRc26Etapa14Capture.cs` | Capturas sintéticas das seções alteradas |
| `tests/WinCoreManager.Tests/PostRc26Etapa14*.cs` | 45 testes da etapa |
| `Services/Uninstaller/ResidueRegistryMutation.Quarantine.cs` | Correção do incidente da seção 11 (commit separado) |

## 8. Roteiro de homologação manual

A homologação pertence ao proprietário. Nada abaixo foi executado em nome dele. Em especial, **nenhum teste automatizado encerra o Explorer real**. O serviço é exercitado só com um host roteirizado.

Use o portátil de laboratório e comece sem privilégios de administrador.

1. Manutenção. Confira a ordem: Diagnóstico de Memória, Gerenciador de Dispositivos, Gerenciamento de Disco e Problemas com a barra de tarefas?. As imagens e os textos estão nos dois idiomas e nos dois temas.
2. Gerenciador de Dispositivos e Gerenciamento de Disco. Clique em Abrir. As janelas do Windows abrem. Feche-as sem alterar nada. Em Gerenciamento de Disco, confirme que o Windows pede a autorização dele quando necessária.
3. Explorer, recusa. Clique em Corrigir e em Não. Nada acontece e o Histórico não ganha registro.
4. Explorer, aceite. Feche o trabalho aberto no Explorador de Arquivos. Clique em Corrigir e em Sim. A barra de tarefas e a área de trabalho somem e voltam em poucos segundos. O cartão mostra que a barra foi detectada. Confirme visualmente a barra, o menu Iniciar e a área de trabalho. O Histórico mostra um registro de sucesso.
5. Explorer, privilégio. Inicie o WinCore como administrador e repita. O Explorer volta no contexto normal. Em Gerenciador de Tarefas > Detalhes, a coluna Elevado do `explorer.exe` mostra Não. Se o computador usa Administrator Protection, a mensagem de contexto indisponível aparece e o Explorer **não** é encerrado.
6. Explorer ausente. Encerre o Explorer pelo Gerenciador de Tarefas e clique em Corrigir antes de o Windows relançá-lo, se conseguir. O shell volta sem abrir uma janela extra do Explorador de Arquivos.
7. Tweaks. O cartão Notificações do Windows fica logo abaixo de Opções de Pasta. Abrir leva à página Notificações do aplicativo Configurações e não muda nada.
8. Inicializar. Clique em Atualizar. A barra avança por etapas, com o texto e a porcentagem, nunca volta e some no fim. Cancele no meio. A mensagem de cancelamento aparece e a lista anterior continua. Alterne PT-BR e EN-US.
9. Meu Computador. O Resumo abre primeiro e mostra os seis grupos com os dados do seu computador. Compare com as abas Por categoria e Lista completa. Confira GPUs, unidades físicas e RAM. Troque de aba. O inventário não é lido de novo.
10. Tema claro e escuro, teclado (Tab, Enter, Espaço) e escala de 125 % e 150 % nas telas acima.

Qualquer divergência com o hardware real, por exemplo um tipo de armazenamento incorreto, deve ser registrada como achado da etapa 15A.

## 9. Limitações

- A ação real de encerrar e relançar o Explorer só foi exercitada por host roteirizado. O código Win32 que o implementa foi compilado e revisado, mas aguarda o aceite manual.
- Elevado e sem shell em execução: não há token padrão para capturar. A reinicialização é recusada com a mensagem de contexto indisponível, e o Windows costuma relançar o shell sozinho. Um relançamento a partir de um processo irmão não foi implementado.
- O progresso de Inicializar é por fase, não por entrada.
- Integrada e dedicada não são distinguidas nas placas de vídeo.
- O tipo de armazenamento depende do que o Windows informa. Sem a informação, nada é mostrado.
- A abertura real de `devmgmt.msc`, `diskmgmt.msc` e `ms-settings:notifications` depende do Windows do proprietário. O teste automatizado confere só a resolução do alvo.

## 10. Validação

Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\14-refinamentos-finais`. Commit dos binários: `feb3996ac3da0eb2bafba7df0420f7f7072ddac5`. Candidato construído em checkout limpo desse commit.

| Verificação | Resultado |
| --- | --- |
| Testes da etapa (`PostRc26Etapa14*`) | 45 aprovados, 0 falhas, 0 ignorados |
| Controles dirigidos no candidato Release (etapa 14, Nebula funcional, ícones, Hardware, relatório, localização) | 170 aprovados, 0 falhas, 0 ignorados. `after/etapa14-directed.trx` |
| Suíte integral WinCoreManager.Tests, executor com log à prova de queda | 3.576 aprovados, 6 falhas e 26 ignorados. As 6 falhas eram regressões desta etapa e foram corrigidas e reverificadas por classe: `FunctionalRc4OperationsTests` 37/0, `NebulaPresentationTests` 4/0, `Hardware*` 105/0, `PostRc26Etapa14*` 45/0. A suíte inteira **não foi repetida** depois dessas correções, por decisão do proprietário |
| Classes `Rc27*` (Desinstalador e Registro) | 186 aprovados, 0 falhas, 20 ignorados. A classe `Rc27SelectiveExecutionTests` isolada por teste: 90 aprovados, 0 falhas, 19 ignorados |
| NebulaFeaturesHarness.Tests | 54 aprovados, 0 falhas. `nebula-final.trx` |
| Builds Release independentes | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests, cada um com `-warnaserror --no-incremental`: 0 avisos e 0 erros. `build-final-*.log` |
| Portátil de laboratório | Procedência UnsignedCandidate conferida no commit dos binários. ZIP com 316 entradas, manifesto com 311 e verificação interna exit 0. `provenance.log`, `smoke-final.log` |
| Smoke PT-BR e EN-US | Navegação localizada (Desinstalador / Uninstaller), SQLite `quick_check` íntegro, exit 0 e zero processos residuais |
| Imagens no pacote | Os quatro PNGs aparecem na tabela de recursos de `WinCoreManager.dll` do candidato. O teste de recurso lê cada um de dentro do assembly |
| Graphify | Atualização incremental: 21.255 nós, 68.874 arestas e 597 comunidades. `graphify-update.log` |

Os ignorados passaram de 6 para 26 na suíte do host atual: 20 são controles com KTM ativo (`[HkcuKtmFact]` e correlatos), que o KTM 6801 deste PC pula, e 3 são os testes de E/S real de disco, agora opt-in. Os 6 ignorados do baseline continuam entre eles.

### SHA-256

Portátil em `D:\Testes\WinCoreManager-Evidence\post-rc26\14-refinamentos-finais\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`. Pacote extraído em `portable-win-x64\WinCoreManager`.

| Arquivo | SHA-256 |
| --- | --- |
| WinCoreManager.exe | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| WinCoreManager.dll | `07026FB1D986921BE6248395E3766C55F46F91F90749B38709906B0E00DE256C` |
| WinCoreManager-1.0.0-rc.26-win-x64-portable.zip | `4C00A6E4AA015BC8E0F91489E4A5F53FDC34C88D05BE14FA3DDEF462B2A48AB8` |

O executável tem o mesmo hash do candidato da 13C porque é o lançador. A diferença está na DLL. O checkout descartável foi removido e a conferência não achou chaves de fixture nem processos residuais (`cleanup-final.log`).

### Capturas de tela

**Não foram feitas.** O proprietário dispensou as capturas depois de a suíte derrubar o PC. O modo `--post-rc26-etapa14` do VisualHarness existe e compila, com dados sintéticos, mas **não foi executado**. A conferência visual dos temas claro e escuro, PT-BR e EN-US, DPI e teclado fica para a homologação do roteiro da seção 8. Os testes de WPF cobrem a ordem dos cartões, nomes acessíveis, textos nos dois idiomas, os dois temas em Manutenção e a ausência de texto sem quebra, mas não substituem a leitura visual.

## 11. Incidente: telas azuis durante a validação

Em 2026-12-11 o PC do proprietário teve três telas azuis durante a suíte (`0x3B`, `nt!CmpKeySecurityIncrementReferenceCount`, chamada por `NtRenameKey`). O gatilho foi o teste `Stage13C_DedicatedConfigurationRoundTripsEmptyAndNativeLeavesWithoutKtm`, porque o KTM responde 6801 neste host e a quarentena de chaves do aplicativo usava `RegRenameKey`. A hipótese inicial, E/S de disco no `storport.sys`, estava errada. O relatório com os dumps está em `D:\Testes\WinCoreManager-Evidence\bsod-2026-12-11\relatorio.md`.

- O commit `f913761` troca o rename por cópia, verificação e `NtDeleteKey` pelo handle verificado, com teste estático que proíbe importar `RegRenameKey`, `NtRenameKey` e `ZwRenameKey`. A regra está no `AGENTS.md`.
- Dois testes de "edição depois do rename" passaram a editar a cópia estacionada, porque o handle da origem não sobrevive mais ao move.
- A E/S real de disco dos testes de benchmark ficou opt-in (`WINCORE_REAL_DISK_IO=1`) por precaução.
- Depois da correção, nenhuma execução reiniciou o PC.

Isso muda o comportamento do Desinstalador Avançado apenas na rota sem KTM de folhas de Registro. Os contratos de remoção, quarentena, recuperação e backups não mudaram, e as classes `Rc27*` passaram. As etapas 15A e 15B devem revalidar essa rota.
