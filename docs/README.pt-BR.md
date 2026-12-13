[English](../README.md) | Português (Brasil)

<p align="center">
  <img src="../src/WinCoreManager/Assets/Nebula/banner.png" alt="" width="100%">
</p>

<p align="center">
  <img src="../src/WinCoreManager/Assets/logo.png" alt="Logotipo do WinCore Manager" width="120">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">Manutenção, diagnóstico e monitoramento supervisionados para Windows 10 e 11.</p>

<p align="center"><b>Site oficial:</b> <a href="https://wincoremanager.pages.dev">wincoremanager.pages.dev</a></p>

O WinCore Manager reúne em uma só janela atualizações de aplicativos e drivers, reparo do sistema, desinstalação, inicialização, limpeza, configurações do Windows, informações de hardware, monitoramento de processos e benchmarks. Ele primeiro lê, mostra o que encontrou e pergunta antes de mudar o sistema. As mudanças que faz por conta própria são atualizar a si mesmo, o que você pode [desativar](#atualização-do-wincore-manager), e manter o App Installer do WinGet atualizado na inicialização, no máximo uma vez por dia. É escrito em C# com WPF sobre o .NET 10.

**O WinCore Manager 1.0.0 é a primeira versão estável.** Consulte a página oficial de releases para verificar a disponibilidade e confira as limitações conhecidas antes de usar. [Releases](https://github.com/rsehenth/WinCore-Manager/releases) · [Limitações conhecidas](#limitações-conhecidas)

**Conteúdo:** [Objetivos](#objetivos), [Novidades](#novidades-da-100), [Capturas de tela](#capturas-de-tela), [Funcionalidades](#funcionalidades), [Requisitos](#requisitos-de-sistema-e-compatibilidade), [Download e instalação](#download-e-instalação), [Atualização](#atualização-do-wincore-manager), [Segurança e privacidade](#segurança-e-privacidade), [Limitações](#limitações-conhecidas), [Tecnologias](#tecnologias), [Compilação](#compilação-a-partir-do-código-fonte), [Links](#links-oficiais), [Licença](#licença)

## Objetivos

- Reunir a manutenção comum do Windows em um só lugar, usando as ferramentas do próprio Windows (WinGet, Windows Update, SFC, DISM, CHKDSK) em vez de substituí-las.
- Mostrar o que foi lido, o que não pôde ser lido e o que mudaria, antes de mudar.
- Manter as alterações reversíveis quando o Windows permite, com histórico local do que foi feito.
- Funcionar sem conta e sem telemetria, como aplicativo instalado ou como cópia portátil.

O WinCore Manager não é um antivírus e não substitui o Microsoft Defender nem outras ferramentas de segurança.

O WinCore Manager está em desenvolvimento ativo, com trabalho e melhorias realizados diariamente. O mantenedor se dedica à segurança, à estabilidade, ao desempenho e à experiência do usuário, além de proteger os dados, melhorar a arquitetura e a qualidade do código, prevenir regressões e aprimorar os recursos existentes. As publicações são precedidas por testes automatizados, análises de regressão, auditorias técnicas independentes, revisões de código e validações manuais.

Mais de 10 usuários externos já testaram o WinCore Manager. O mantenedor também testou o aplicativo em outros três computadores, incluindo um notebook de hardware mais antigo. Os resultados foram satisfatórios nos cenários avaliados. Esses testes ocorreram ao longo do desenvolvimento do projeto, com cobertura que varia conforme a versão, o hardware e a configuração do Windows.

## Novidades da 1.0.0

- **Primeira versão estável.** A 1.0.0 encerra o ciclo de versões candidatas que terminou na 1.0.0-rc.27.
- **Duas formas de obter:** um instalador (`setup.exe`) e um ZIP portátil, ambos gerados a partir do mesmo commit de código. Veja [Download e instalação](#download-e-instalação).
- **Três idiomas:** Português (Brasil), English (United States) e Español. Uma janela na primeira abertura permite escolher, e você pode trocar a qualquer momento nas Configurações.
- **Central de Apps com 75 aplicativos recomendados** e um aviso localizado ao lado dos itens Corrigir Explorer e MarkText.
- **Sensores:** uma janela de Saúde dos Discos com a condição de cada disco.
- **Menu lateral recolhível** em todos os módulos, para dar mais espaço ao conteúdo.
- **Preferência permanente de administrador:** em Configurações, **Sempre executar como administrador** pede elevação sempre que você abrir o WinCore Manager. Vem desativada por padrão.
- **Efeitos sonoros configuráveis:** um som de abertura e um som de conclusão de tarefa, ativados por padrão, e cada um pode ser desligado nas Configurações.
- **Capturas de tela oficiais atualizadas** para a 1.0.0, em inglês (Estados Unidos), nos temas claro e escuro.
- **Pacotes de atualização assinados:** os pacotes são verificados com assinatura ECDSA P-256, além de SHA-256 e manifesto.

Também incluídas do ciclo anterior (1.0.0-rc.27):

- **Desinstalador Avançado:** identificação aprimorada de resíduos, limpeza seletiva, backups verificáveis, quarentena, recuperação e histórico de operações.
- **Manutenção:** atalhos para o Gerenciador de Dispositivos e o Gerenciamento de Disco e reinicialização do Explorer do Windows mediante confirmação.
- **Inicializar e Tweaks:** progresso baseado nas etapas concluídas da investigação de inicialização e atalho para as Notificações do Windows.
- **Meu Computador:** a aba Resumo do Meu Computador reúne informações de hardware e do Windows.

Veja o [changelog](../CHANGELOG.md) para detalhes e limitações.

## Capturas de tela

As imagens mostram o WinCore Manager 1.0.0 em **inglês (Estados Unidos)**, no tema escuro, salvo indicação. Elas são renderizadas pelo harness visual do repositório a partir das páginas reais do aplicativo, com **dados de demonstração**: hardware, aplicativos, processos e leituras são inventados. A barra de título nativa não aparece. Selecione uma imagem para vê-la em tamanho original.

A janela de primeira abertura lista os três idiomas de propósito. A imagem da Análise Avançada de Espaço ainda mostra uma versão anterior e será substituída.

![Painel com medidores de CPU, memória, GPU e disco, estado do Windows, saúde dos discos e atividade recente](assets/screenshots/en/dashboard.webp)

<details>
<summary><b>Temas, primeira abertura e tela de abertura</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/dashboard-light.webp"><img src="assets/screenshots/en/dashboard-light.webp" alt="Painel no tema claro"></a><br><sub>Painel no tema claro</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/app-center-light.webp"><img src="assets/screenshots/en/app-center-light.webp" alt="Central de Apps no tema claro"></a><br><sub>Central de Apps no tema claro</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/first-run-language.webp"><img src="assets/screenshots/en/first-run-language.webp" alt="Escolha de idioma na primeira abertura" width="300"></a><br><sub>Escolha de idioma na primeira abertura</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/splash.webp"><img src="assets/screenshots/en/splash.webp" alt="Tela de abertura"></a><br><sub>Tela de abertura</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Menu lateral, preferências e sons</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/sidebar-collapsed.webp"><img src="assets/screenshots/en/sidebar-collapsed.webp" alt="Menu lateral recolhido"></a><br><sub>Menu lateral recolhido</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/settings-preferences.webp"><img src="assets/screenshots/en/settings-preferences.webp" alt="Configurações, preferência de administrador"></a><br><sub>Configurações, preferência de administrador</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/settings-sounds.webp"><img src="assets/screenshots/en/settings-sounds.webp" alt="Configurações, sons e idioma"></a><br><sub>Configurações, sons e idioma</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/settings.webp"><img src="assets/screenshots/en/settings.webp" alt="Configurações"></a><br><sub>Configurações</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Atualizações e drivers</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/updates.webp"><img src="assets/screenshots/en/updates.webp" alt="Atualizações"></a><br><sub>Atualizações</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/drivers.webp"><img src="assets/screenshots/en/drivers.webp" alt="Atualizador de Drivers"></a><br><sub>Atualizador de Drivers</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="assets/screenshots/en/updates-progress.webp"><img src="assets/screenshots/en/updates-progress.webp" alt="Progresso do download de uma atualização"></a><br><sub>Progresso do download de uma atualização</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Manutenção, desinstalação e inicialização</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/maintenance.webp"><img src="assets/screenshots/en/maintenance.webp" alt="Manutenção"></a><br><sub>Manutenção</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/disk-health.webp"><img src="assets/screenshots/en/disk-health.webp" alt="Saúde dos discos"></a><br><sub>Saúde dos discos</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/uninstaller.webp"><img src="assets/screenshots/en/uninstaller.webp" alt="Desinstalador Avançado"></a><br><sub>Desinstalador Avançado</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/startup.webp"><img src="assets/screenshots/en/startup.webp" alt="Inicializar"></a><br><sub>Inicializar</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Limpeza e análise de espaço</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/cleanup.webp"><img src="assets/screenshots/en/cleanup.webp" alt="Limpeza"></a><br><sub>Limpeza</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/space-analysis.webp"><img src="assets/screenshots/en/space-analysis.webp" alt="Análise Avançada de Espaço"></a><br><sub>Análise Avançada de Espaço (versão anterior)</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Tweaks, privacidade e serviços</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/tweaks.webp"><img src="assets/screenshots/en/tweaks.webp" alt="Tweaks"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/tweaks-settings.webp"><img src="assets/screenshots/en/tweaks-settings.webp" alt="Tweaks, outros ajustes do Windows"></a><br><sub>Tweaks, outros ajustes do Windows</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/menu-delay.webp"><img src="assets/screenshots/en/menu-delay.webp" alt="Acelerar abertura de menus"></a><br><sub>Acelerar abertura de menus</sub></td>
    <td width="50%"></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/privacy.webp"><img src="assets/screenshots/en/privacy.webp" alt="Privacidade e Segurança"></a><br><sub>Privacidade e Segurança</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/services.webp"><img src="assets/screenshots/en/services.webp" alt="Explicação de um serviço"></a><br><sub>Explicação de um serviço</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Hardware e monitoramento</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/my-computer.webp"><img src="assets/screenshots/en/my-computer.webp" alt="Meu Computador"></a><br><sub>Meu Computador</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/sensors.webp"><img src="assets/screenshots/en/sensors.webp" alt="Sensores"></a><br><sub>Sensores</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-overview.webp"><img src="assets/screenshots/en/process-overview.webp" alt="Monitor de Processos, visão geral"></a><br><sub>Monitor de Processos, visão geral</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-list.webp"><img src="assets/screenshots/en/process-list.webp" alt="Monitor de Processos, processos"></a><br><sub>Monitor de Processos, processos</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-recommendations.webp"><img src="assets/screenshots/en/process-recommendations.webp" alt="Monitor de Processos, recomendações"></a><br><sub>Monitor de Processos, recomendações</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/widget.webp"><img src="assets/screenshots/en/widget.webp" alt="Widget WinCore Monitor" width="300"></a><br><sub>Widget WinCore Monitor</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Benchmark, Central de Apps e Sobre</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/benchmark.webp"><img src="assets/screenshots/en/benchmark.webp" alt="Benchmark"></a><br><sub>Benchmark</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/app-center.webp"><img src="assets/screenshots/en/app-center.webp" alt="Central de Apps"></a><br><sub>Central de Apps</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/about.webp"><img src="assets/screenshots/en/about.webp" alt="Sobre"></a><br><sub>Sobre</sub></td>
  </tr>
</table>
</details>

## Funcionalidades

### Painel

Medidores ao vivo de CPU, memória, GPU e disco do sistema, edição e ativação do Windows, resumo do hardware, saúde dos discos, alertas recentes do Windows, atividade recente e atalhos. O cartão de desempenho também pode mostrar a estimativa offline do hardware ou o último benchmark compatível; vê-lo nunca inicia um teste.

### Atualizações

- Encontra atualizações de aplicativos pelo WinGet, com cartões de resumo, filtro e registro.
- Você revisa a fila antes de começar. O progresso aparece na consulta, na fila e em cada fase do pacote.
- Uma falha individual não interrompe o restante válido da fila quando não existe conflito real. Aplicativos com mais de uma versão instalada podem ser confirmados, o inventário é comparado antes e depois, as reconsultas são limitadas e um relatório consolidado mostra o resultado. Instaladores delegados permanecem supervisionados.
- Durante o download de um aplicativo, a linha mostra tamanho baixado, porcentagem, velocidade e tempo restante estimado quando o WinGet informa esses dados; caso contrário, a barra continua indeterminada. A instalação mostra porcentagem real quando o instalador a informa, e o progresso geral da fila tem seu próprio lugar.
- Na inicialização, no máximo uma vez a cada 24 horas, o WinCore verifica o App Installer do WinGet e o atualiza pela Microsoft Store quando o WinGet instalado é anterior à versão mínima suportada. Ele usa um produto fixo da Microsoft e o usuário atual, não roda elevado e não é um atualizador geral de aplicativos.
- Atualizações podem ser ocultadas, e operações interrompidas têm recuperação supervisionada.
- A desinstalação não roda junto com uma fila de atualizações. É possível agendá-la para depois da fila.

### Atualizador de Drivers

- Lista os drivers instalados e os dispositivos conectados.
- Consulta o Windows Update somente quando você pede. O Windows Update é a única fonte; o WinCore não mantém catálogo de drivers.
- Separa ofertas de atualizações instaláveis e explica por que uma oferta não pode ser selecionada.
- Exporta os pacotes de driver de terceiros (OEM) como cópia de segurança.
- Instala as atualizações selecionadas após confirmação, como administrador: exporta os pacotes OEM aplicáveis, pede um ponto de restauração quando o Windows permite e confere a versão instalada.

### Manutenção

- SFC VerifyOnly e Scannow, DISM CheckHealth, ScanHealth e RestoreHealth, CHKDSK `/scan` e limpeza do cache de DNS, cada um após confirmação e com privilégios de administrador. O **Reparo Completo** executa o DISM RestoreHealth e depois o SFC Scannow.
- O estado e a barra de progresso aparecem imediatamente. SFC e DISM informam progresso real por ConPTY, os percentuais e o progresso do CHKDSK são interpretados a partir da saída das ferramentas, e o Reparo Completo mostra progresso por etapas. O registro é atualizado de maneira tempestiva e operações sensíveis permanecem supervisionadas.
- O cancelamento é informado na hora. Uma etapa que não pode ser interrompida com segurança termina, e nenhuma outra começa. SFC e DISM são protegidos contra encerramento involuntário, e o cancelamento autorizado é preservado.
- Abre a Ferramenta de Remoção de Software Mal-Intencionado, o Diagnóstico de Memória do Windows, o Gerenciador de Dispositivos e o Gerenciamento de Disco. A reinicialização do Explorer do Windows afeta a sessão atual e exige confirmação.

**Saúde dos discos.** Condição, temperatura, vida útil restante, desgaste, horas ligado e setores realocados ou pendentes, quando o disco e o Windows os informam. Somente leitura; nenhum teste destrutivo. As mesmas informações estão em uma janela de Saúde dos Discos a partir de **Sensores**.

**Eventos do Windows.** Lista somente leitura dos eventos relevantes, com filtros, ocorrências agrupadas, mensagens originais, explicação em linguagem simples e exportação para TXT.

### Desinstalador

A página se chama **Desinstalador Avançado**; o menu lateral mantém o nome curto.

- Lista os programas instalados, com os componentes técnicos separados, e executa os desinstaladores deles um de cada vez.
- Usa primeiro os ícones originais disponíveis localmente, incluindo recursos MSI sem extensão, pacotes AppX/MSIX, ícones de atalhos e recursos do Shell. A associação de identidade foi melhorada, o cache é limitado e as consultas duplicadas são deduplicadas.
- Confere o contexto do Registro e do Windows Installer. Entradas que não passam nas verificações continuam bloqueadas.
- Coleta os metadados disponíveis do programa antes da desinstalação. A investigação opcional usa essas evidências para identificar arquivos, pastas e entradas do Registro relacionados. Listas extensas são carregadas em lotes para manter a revisão responsiva.
- Permite revisar o resultado e selecionar individualmente os itens elegíveis antes de confirmar a limpeza. Dados pessoais, dados compartilhados e itens com evidência insuficiente são protegidos. Operações administrativas exigem as permissões apropriadas e revalidam os alvos antes de alterá-los.
- Move arquivos e pastas elegíveis para quarentena e verifica os backups antes de remover entradas elegíveis do Registro. O Histórico e a tela Backups mostram os resultados e permitem recuperar itens quando possível, inclusive após interrupções. A recuperação protege dados existentes contra sobrescrita. A opção supervisionada de envio à Lixeira mantém a limitação descrita abaixo.
- Quando o Gerenciador de Transações do Kernel do Windows (KTM) está indisponível, o WinCore preserva as chaves do Registro e cria backups verificáveis das chaves elegíveis. A detecção e a limpeza dependem das evidências e permissões disponíveis.
- Tem uma visão separada para remover aplicativos opcionais do Windows elegíveis.

### Inicializar

Entradas Run do Registro, atalhos da pasta Inicializar, tarefas agendadas e tarefas de inicialização de apps da Store. Entradas elegíveis podem ser desativadas e reativadas; as demais são somente leitura ou abrem no Windows. Entradas de todos os usuários exigem administrador. Os ícones originais locais são resolvidos a partir do destino da entrada, do atalho e dos recursos do Shell disponíveis, com cache limitado e consultas deduplicadas.

Durante a investigação, uma barra de progresso indica quais etapas já terminaram.

### Limpeza

Mede arquivos temporários e caches por categoria, mostra uma prévia e remove somente o que você seleciona e confirma. A barra da análise aparece assim que você analisa: horizontal e indeterminada até a primeira categoria terminar, depois acompanha as categorias concluídas. Também trata a Lixeira e abre a Limpeza de Disco do Windows; a lista de categorias da Limpeza de Disco deixou de ser exibida.

A **Análise Avançada de Espaço** examina um disco ou pasta, mapeia e classifica o uso do espaço e pode confirmar duplicados por SHA-256 para sua revisão. Ela nunca apaga nada por conta própria.

### Tweaks

Uma página, com cada ajuste em um cartão individual: plano de energia, tempos de tela e suspensão, opções do Explorador de Arquivos, Notificações do Windows, informações da Restauração do Sistema, opções de desempenho do Windows, captura de jogos em segundo plano, indexação da pesquisa, Widgets, execução em segundo plano e inicialização otimizada do Edge, Otimização de Entrega, sugestões, sincronização, aparência e hibernação, com o estado atual quando ele pode ser lido. A maioria abre a tela correspondente do Windows ou do Edge; a hibernação pode ser alterada e restaurada pelo WinCore. Aplicar, desfazer e o histórico continuam como antes. A escolha Básico/Avançado e a seção Aplicativos em segundo plano deixaram de fazer parte da página. **Acelerar abertura de menus** muda o atraso de menus de 400 ms para 50 ms, guarda com exatidão o valor original da sua conta e pode ser revertido pelo WinCore.

### Privacidade e Segurança

- Um catálogo único por categorias: diagnóstico, publicidade e personalização, pesquisa, permissões de aplicativos, área de transferência, recursos do Windows e outras. Cada item informa se a alteração é feita pelo WinCore ou pelo Windows.
- Alterações diretas de política exigem administrador e podem ser desfeitas.
- Lê o estado do Microsoft Defender, SmartScreen, firewall e UAC sem alterá-los.
- **Serviços:** lista 15 serviços do Windows, cada um com o que faz, o que se perde ao desativá-lo e o que considerar. Quando elegível, é possível mudar o tipo de inicialização ou iniciar, parar e reiniciar, como administrador. O Serviço de Biometria do Windows é protegido e não pode ser alterado.

### Meu Computador e Sensores

- **Meu Computador:** inventário de Windows, processador, vídeo, memória, armazenamento, placa-mãe, firmware, rede e monitores, por categoria ou em lista completa, com exportação para TXT. A primeira aba, **Resumo do Meu Computador**, reúne informações do Windows e do hardware com base no inventário.
- **Sensores:** uso e frequência do processador, memória, temperatura e saúde dos discos e, na NVIDIA, temperatura, frequências, potência, memória de vídeo e ventoinhas quando o driver informa. A temperatura da CPU em processadores Intel compatíveis exige o WinCore como administrador e o driver [PawnIO](https://pawnio.eu/) 2.2 ou posterior já instalado. Leituras ausentes aparecem como indisponíveis. A página mantém os cartões de resumo e a janela de Saúde dos Discos; a seção recolhível de diagnóstico avançado foi removida, e as fontes dos sensores e a proteção térmica não mudaram.

### Monitor de Processos

- **Visão geral:** CPU, memória, GPU, disco mais ativo e tráfego global de rede, além dos processos em destaque.
- **Processos:** lista, grupos por aplicativo ou árvore, com pesquisa, filtros e detalhes: CPU, Working Set, memória privada, E/S, e uso e memória de GPU quando o Windows informa.
- **Recomendações:** com base no que foi observado, com as possíveis consequências.
- **Ações:** fechar um aplicativo normalmente, finalizar um processo ou uma árvore, somente para aplicativos elegíveis com identidade verificável. Ações forçadas pedem confirmação. Processos do sistema, protegidos, desconhecidos e de outros usuários continuam bloqueados. A elegibilidade abrange mais aplicativos comuns, inclusive empacotados, portáteis e instalados por usuário, com as mesmas verificações de identidade, direitos, arquivo e proteção. Memory Compression fica oculto da lista, dos destaques e das recomendações; as métricas globais de RAM não mudam. As ações solicitadas ficam no histórico.

O uso de rede **por processo não está disponível**; apenas o total dos adaptadores físicos.

### Segundo plano, bandeja e widget

- Ao fechar a janela, o WinCore pergunta se deve encerrar ou continuar na bandeja do sistema. **Sempre fechar o WinCore Manager** dispensa a pergunta; as Configurações a trazem de volta. A minimização continua comum.
- Executar `WinCoreManager.exe` novamente restaura a janela que já está aberta, inclusive quando está na bandeja, com a página, o widget e as operações atuais. O WinCore não abre uma segunda cópia. Isso vale para a mesma conta do Windows, sessão e pasta de instalação.
- **Iniciar o WinCore Manager com o Windows** fica nas Configurações, desativado por padrão. Usa a entrada de inicialização do Windows do seu usuário, nunca se ativa sozinho e informa uma entrada desativada pelo Windows, um caminho obsoleto ou outra cópia em vez de assumi-la.
- O menu da bandeja abre o aplicativo, mostra ou oculta o widget e encerra.
- **Widget WinCore Monitor:** CPU, GPU, memória e volume do Windows com gráficos recentes e temperaturas quando disponíveis. Pode ser arrastado, ter a opacidade ajustada, ficar sempre visível e alternar o tema.
- Se houver algo em andamento ao encerrar, uma única confirmação lista as operações e oferece apenas opções seguras.

### Benchmark

Testes de processador, gráficos, memória, disco e rede, com histórico local e o WinCore Score ([método WCS-1](BENCHMARK.md), em português). Benchmarks medem velocidade. O **teste de estresse**, separado, carrega o processador, a GPU ou ambos, com proteção térmica; **não há** teste de estresse de memória RAM nem de discos. O teste de internet só roda quando você pede e transfere até 200 MB em cada sentido.

### Central de Apps

75 aplicativos recomendados com menu lateral de categorias. Muitos são instalados pelo WinGet ou pela Microsoft Store; outros apontam para o fabricante ou exigem download manual. Um aviso localizado fica ao lado dos itens Corrigir Explorer e MarkText. É possível pesquisar nas fontes `winget` e `msstore`, verificar o que está instalado, salvar kits e revisar a fila antes de começar. O ícone do Viber usa a fonte oficial do domínio de conta, e correções de tradução foram aplicadas. O .NET Framework 3.5 pode ser ativado em versões compatíveis do Windows.

### Configurações, sons e idiomas

- Histórico local pesquisável de operações e resultados, com retenção configurável.
- **Configurações:** modo administrador (incluindo **Sempre executar como administrador**, desativada por padrão), tema, widget, comportamento ao fechar, iniciar com o Windows, idioma, sons, atualizações e armazenamento.
- **Efeitos sonoros:** um som ao abrir o WinCore Manager e um som quando uma operação termina com sucesso. Ambos vêm ativados por padrão e podem ser desligados separadamente.
- Português (Brasil), English (United States) e Español, escolhidos na [primeira abertura](#primeira-abertura-e-idioma) e trocados imediatamente nas Configurações. Temas claro (padrão) e escuro, e alto contraste do Windows.

## Requisitos de sistema e compatibilidade

- Windows 10 ou 11, 64 bits (x64).
- Não é preciso instalar o .NET: o runtime vai incluído.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Instalador de Aplicativo) 1.12.470 ou posterior para Atualizações e instalações da Central de Apps.
- Microsoft Edge WebView2 Runtime para o benchmark gráfico.
- Privilégios de administrador para manutenção, políticas do dispositivo, serviços, backup e instalação de drivers e entradas que afetam todos os usuários.
- Os ajustes, leituras e ações disponíveis dependem da versão e edição do Windows, de políticas, do hardware e dos drivers. Por exemplo, os ajustes de Widgets são exclusivos do Windows 11 e o Recall depende de hardware compatível.

## Download e instalação

O WinCore Manager 1.0.0 é distribuído em duas formas, geradas juntas a partir do mesmo commit:

- **Instalador (`WinCoreManager-<versão>-win-x64-setup.exe`):** instala o aplicativo para todos os usuários com consentimento de administrador e oferece atalho no menu Iniciar, reparo e desinstalação pelo próprio Windows. Cada conta mantém suas próprias configurações e dados.
- **ZIP portátil (`WinCoreManager-<versão>-win-x64-portable.zip`):** autocontido, sem instalação. Útil em um pendrive ou em uma pasta que você controla.

A release inclui `SHA256SUMS.txt`, o ZIP de código-fonte e um manifesto de distribuição que vincula os dois pacotes ao mesmo commit. O atualizador verifica as assinaturas ECDSA P-256 do pacote escolhido e do manifesto. [Notas da versão](releases/v1.0.0.md)

### Verifique o download

1. Na [página de releases](https://github.com/rsehenth/WinCore-Manager/releases), baixe o arquivo desejado e o `SHA256SUMS.txt`.
2. Compare o hash com a linha desse arquivo no `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
   ```

   Para o ZIP portátil, use o mesmo comando com `.\WinCoreManager-*-win-x64-portable.zip`.

### Uso portátil

3. Extraia em uma **pasta nova na qual você possa gravar**, por exemplo `D:\Apps\WinCoreManager`. Não use `%ProgramFiles%` nem extraia sobre uma cópia antiga.
4. Abra `WinCoreManager\WinCoreManager.exe`. Uma cópia nova pede primeiro o [idioma](#primeira-abertura-e-idioma).

### Instalador

Execute o `setup.exe` e siga as telas do Windows. O aplicativo inicia no modo padrão, a menos que você peça o modo administrador.

Os binários **não têm assinatura Authenticode**, então o SmartScreen pode avisar sobre editor desconhecido. Veja [SIGNING.md](SIGNING.md).

### Primeira abertura e idioma

Na primeira abertura de uma cópia nova, uma janela trilíngue aparece antes da tela de abertura e pede **English**, **Español** ou **Português**. O idioma de exibição do Windows pré-seleciona a opção correspondente quando ela é suportada.

- A escolha é salva no `settings.json`. A tela de abertura e a janela principal a utilizam, e a pergunta não se repete. É possível mudar depois nas Configurações.
- Fechar a janela ou pressionar Esc encerra a inicialização sem gravar a escolha.
- A atualização automática só começa depois da confirmação. A verificação de instância única e a recuperação de atualização interrompida continuam antes da janela.
- Quem já usa o WinCore mantém as preferências e não vê a pergunta. Configurações antigas sem idioma mantêm o padrão anterior, português (Brasil).

### Modo administrador

O WinCore inicia com as suas permissões normais. Quando algo exige mais, ele informa e o Windows pede autorização pelo UAC. O Painel e as Configurações podem reiniciá-lo como administrador; o menu lateral mostra o modo atual. Em Configurações, **Sempre executar como administrador** (desativada por padrão) faz o WinCore pedir elevação sempre que você o abrir manualmente. Em sessão de administrador, o WinGet roda na conta padrão da sua área de trabalho quando o Windows consegue fornecê-la.

### Vindo de uma cópia anterior

- **Verificação de atualizações:** **Configurações → Atualizações do WinCore Manager → Verificar atualizações**. Com **Atualizar automaticamente ao iniciar** ativada (o padrão), as atualizações elegíveis são instaladas ao abrir o aplicativo.
- **De uma cópia portátil antiga:** feche-a, extraia o ZIP novo em uma pasta nova e copie `settings.json` e a pasta `Data\` inteira para a nova pasta `WinCoreManager\`. Não mexa nos binários novos nem nos arquivos `WinCoreManager.package.sha256*`.

<details>
<summary>De uma cópia que não se atualiza sozinha, ou da 0.2.0-rc.5</summary>

**Do antigo instalador 0.2.0-rc.5:**

1. Feche o aplicativo e extraia o ZIP novo fora das pastas de instalação.
2. Copie `%LOCALAPPDATA%\WinCoreManager\settings.json` para o lado de `WinCoreManager.exe` e defina `"PortableMode": true` nele.
3. Copie `history.db` (com `history.db-wal` e `history.db-shm`, se existirem), `Quarantine\`, `AppKits\` e `AppIconCache\` para `WinCoreManager\Data\`.
4. Depois de conferir a cópia nova, desinstale a entrada antiga e escolha **Não** se perguntarem se deve apagar `%LOCALAPPDATA%\WinCoreManager`.

</details>

## Atualização do WinCore Manager

**Atualizar automaticamente ao iniciar** vem ativada por padrão. O WinCore consulta as releases oficiais no GitHub ao abrir. A edição portátil baixa e aplica a atualização elegível após verificá-la e então reinicia. A edição instalada exibe um aviso de atualização. Quando você escolhe instalar, o WinCore verifica o instalador e solicita o consentimento de administrador do Windows. Abra o aplicativo pelo menu Iniciar após a conclusão do instalador. Desative a opção para interromper as verificações na abertura. A consulta manual continua disponível.

- A atualização automática da edição portátil exige uma cópia autenticada, uma release com assinatura `.zip.sig` e uma pasta portátil gravável. O atualizador da edição instalada usa o EXE do instalador e o manifesto de distribuição assinados.
- O atualizador confere tamanho, SHA-256, assinatura ECDSA P-256, versão e canal do pacote. Downgrade é recusado.
- O atualizador portátil faz backup dos arquivos atuais e reverte se a nova versão falhar ao abrir. A ferramenta de recuperação inclusa trata atualizações portáteis interrompidas. Configurações e `Data\` são mantidas. [Guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md)
- Se a atualização não puder ser aplicada com segurança (sem internet, falha de validação, operação que não pode ser interrompida, sessão inadequada), a versão instalada abre normalmente.
- Em sessão de administrador, a atualização portátil exige a mesma conta da área de trabalho e o WinCore reabre em modo padrão.
- Fechar a tela de abertura adia a atualização.

**ECDSA P-256 não é Authenticode.** A assinatura P-256 permite ao WinCore autenticar os próprios pacotes de atualização. Ela não assina o executável para o Windows, e os binários publicados não têm assinatura Authenticode.

## Segurança e privacidade

- **Recuperação de dados em primeiro lugar.** Operações que mudam o sistema pedem confirmação. Arquivos removidos vão para quarentena antes de qualquer exclusão definitiva, os backups são verificados antes de entradas do Registro serem removidas, e operações interrompidas podem ser recuperadas pelo histórico. A recuperação nunca sobrescreve dados existentes.
- **Atualizações assinadas.** Os pacotes são conferidos com assinatura ECDSA P-256, hash SHA-256 e manifesto assinado antes da instalação, e uma atualização que falha é revertida.
- Políticas do Windows ainda podem bloquear operações. A autoatualização segue a preferência própria, e a manutenção diária do WinGet descrita acima altera apenas o App Installer, e somente quando a versão instalada é anterior à mínima suportada.
- Não há conta nem telemetria. A rede é usada para consultar e baixar atualizações, WinGet e Microsoft Store, busca de drivers no Windows Update, ícones de aplicativos, o teste de internet quando você o executa e os links que você abre.
- Histórico, preferências e backups ficam no seu computador. O histórico do Monitor de Processos guarda nome do executável, PID, ação, data e resultado, sem caminhos, argumentos nem amostras.
- O serviço opcional **SensorHost** não pode ser instalado nesta versão: a instalação exige assinatura Authenticode de produção.

| Dados | Local |
| --- | --- |
| Preferências (`settings.json`) | Ao lado de `WinCoreManager.exe` no modo portátil (padrão do ZIP); fora dele, em `%LOCALAPPDATA%\WinCoreManager` |
| Histórico, quarentena, kits e cache de ícones | `Data\` ao lado do executável, ou `%LOCALAPPDATA%\WinCoreManager` fora do modo portátil |
| Pastas de resíduos a caminho da Lixeira | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevado) ou `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Preparação e recuperação de atualizações | `.wincore-update\` e `Recovery\` na pasta do aplicativo |
| Operações do WinGet interrompidas e registro da manutenção diária; backups de inicialização, privacidade, ajustes e sensores | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` e, em mudanças do computador inteiro, `%ProgramFiles%` |

Relate vulnerabilidades conforme a [política de segurança](../SECURITY.md) (em inglês).

## Limitações conhecidas

- Os binários publicados para Windows não têm assinatura Authenticode. O SmartScreen pode avisar sobre editor desconhecido. A assinatura ECDSA P-256 autentica os pacotes de atualização; ela não substitui a Authenticode.
- A continuidade da fila não substitui a detecção de conflitos reais, como outra instalação ativa ou um gerenciador de pacotes ocupado. A confirmação de um aplicativo com múltiplas versões instaladas depende do que o inventário local expõe.
- Porcentagem, velocidade e tempo restante estimado do download dependem do que o WinGet e o instalador informam. Alguns pacotes expõem apenas porcentagem ou um estado indeterminado. O progresso de SFC, DISM e CHKDSK depende do que essas ferramentas informam.
- A resolução de ícones depende dos recursos disponíveis no computador; alguns aplicativos ainda podem mostrar um ícone genérico.
- A verificação diária do App Installer roda na inicialização e não pode ser desativada nem reagendada nesta versão. Ela não atualiza outros aplicativos.
- **Iniciar o WinCore Manager com o Windows** é uma opção manual por usuário. Outra conta do Windows, sessão ou cópia mantém o próprio estado de inicialização.
- Restaurar a janela em execução entre níveis de elevação é limitado pelas regras de integridade do Windows. Quando a cópia não pode ser restaurada, o aplicativo informa a condição e não abre uma duplicata.
- Não há monitoramento de rede por processo, nem teste de estresse de memória ou de disco.
- Os valores de GPU por processo dependem dos contadores de desempenho do Windows e podem ficar indisponíveis.
- A temperatura da CPU exige as condições de [Meu Computador e Sensores](#meu-computador-e-sensores). Temperaturas da placa-mãe não são exibidas.
- A validação abrange cenários específicos. Instalação de drivers, reparos, desinstalações, mudanças de inicialização, políticas e serviços podem se comportar de maneira diferente conforme o hardware e a configuração do Windows. Mantenha um backup ou ponto de restauração.
- A compatibilidade com a versão mínima do WinGet (1.12.470) foi conferida no código-fonte, não pela execução dessa versão.
- Pastas de resíduos vão para a Lixeira a partir de uma pasta protegida de preparação; o **Restaurar** do Explorador as devolve para lá, não para o local original.
- O ponto de restauração de drivers depende de o Windows aceitar o pedido.
- No Painel, **Continuar no modo padrão** não oculta o cartão de administrador.
- A versão 0.2.0-rc.5 consulta apenas releases estáveis e não tem manifesto assinado, então a mudança a partir dela é manual.

## Tecnologias

C# e WPF sobre o .NET 10, autocontido para Windows x64. Componentes principais: CommunityToolkit.Mvvm, SQLite (Microsoft.Data.Sqlite), LibreHardwareMonitorLib, Microsoft Edge WebView2, WinGet, o agente do Windows Update e WMI. As licenças estão nos [avisos de terceiros](../THIRD-PARTY-NOTICES.md).

## Compilação a partir do código-fonte

São necessários Windows, o SDK do .NET fixado em [global.json](../global.json) e, para o script de release, as ferramentas de build do Visual C++ (helper nativo AOT).

```powershell
dotnet restore WinCoreManager.sln
```

```powershell
dotnet build WinCoreManager.sln -c Release --no-restore
```

```powershell
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

Execute as coleções de testes em série: os testes de WPF e de localização compartilham estado do processo. Três testes de quarentena entre volumes exigem `WINCORE_QUARANTINE_SECOND_VOLUME` apontando para um volume NTFS local diferente do volume do `TEMP`.

Para gerar o instalador, o ZIP portátil, o ZIP de código-fonte, o manifesto de distribuição e o `SHA256SUMS.txt`, aponte `WINCORE_INNO_COMPILER` para o `ISCC.exe` fixado do Inno Setup 7.1.1 x64 e execute:

```powershell
.\tools\New-PortableRelease.ps1
```

Para uma release autenticada com assinador P-256 externo (a chave privada fica fora do repositório):

```powershell
.\tools\New-PortableRelease.ps1 -PublishedBuild `
  -PortablePublicKeyFile $PublicKeySpkiBase64Path `
  -PortableSigner $ExternalP256SignerPath -ApprovedSpkiSha256 $ApprovedSpkiSha256
```

A publicação assinada passa pelo `tools/Assert-ReleaseGate.ps1` e pelas verificações de release; veja o [guia de releases P-256](UPDATER-P256.md).

| Caminho | Conteúdo |
| --- | --- |
| `src/` | Aplicativo WPF, projetos do SensorHost e helper de atualização e recuperação |
| `tests/`, `tools/` | Testes automatizados, scripts de empacotamento e harnesses de verificação |
| `distribution/Licencas/` | Textos de licença e avisos de terceiros, incluídos no ZIP portátil |
| `docs/` | Este README, notas de versão, licenciamento, notas de design e capturas |

Sugestões, relatos de problemas e contribuições da comunidade são bem-vindos: veja o [guia de contribuição](../CONTRIBUTING.md) e remova dados pessoais de logs e capturas antes de anexá-los.

## Links oficiais

- [Site oficial](https://wincoremanager.pages.dev)
- [Repositório](https://github.com/rsehenth/WinCore-Manager)
- [Releases e downloads](https://github.com/rsehenth/WinCore-Manager/releases)
- [Issues](https://github.com/rsehenth/WinCore-Manager/issues)
- [Política de segurança](../SECURITY.md)
- [Changelog](../CHANGELOG.md)

## Licença

A aplicação combinada WinCore Manager é distribuída sob a [GNU General Public License versão 3](../LICENSE). Cada release oferece o ZIP de código-fonte correspondente ao lado do instalador e do ZIP portátil. Os componentes de terceiros mantêm seus próprios avisos e condições de licenciamento; os textos completos estão em [`distribution/Licencas/`](../distribution/Licencas/). Veja as [instruções de distribuição e código-fonte](LICENSING.md), os [avisos de terceiros](../THIRD-PARTY-NOTICES.md) e o [aviso MIT original](../distribution/Licencas/LICENSE-WinCore-Original-MIT.txt) do código anterior do WinCore.

### Marcas e softwares de terceiros

O WinCore Manager é um projeto gratuito, independente e sem finalidade comercial. Os nomes, marcas, logotipos e softwares de terceiros pertencem aos seus respectivos titulares e são apresentados exclusivamente para fins de identificação e referência.

O WinCore Manager não reivindica propriedade, representação oficial, patrocínio ou afiliação com os desenvolvedores dos produtos apresentados.

Os softwares de terceiros permanecem sujeitos às suas respectivas licenças e condições de utilização.

## Autor

Criado por [Lucas Sehnem](https://github.com/rsehenth).
