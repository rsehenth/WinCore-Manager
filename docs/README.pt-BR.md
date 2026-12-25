[English](../README.md) | Português (Brasil)

<h1 align="center">
  <img src="assets/readme-banner.webp" alt="WinCore Manager" width="100%">
</h1>

<p align="center">
  <strong>Manutenção, diagnóstico e desempenho em jogos de código aberto para Windows 10 e Windows 11.</strong><br>
  Monitoramento de hardware, inspeção de processos, reparo supervisionado, atualização de aplicativos, desinstalação avançada e um módulo completo para jogos, em um só lugar.
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><img src="https://img.shields.io/github/v/release/rsehenth/WinCore-Manager?label=release&color=0A72E0" alt="Última release do WinCore Manager"></a>
  <a href="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml?query=branch%3Amain"><img src="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml/badge.svg?branch=main" alt="Status da CI do WinCore Manager na main"></a>
  <a href="../LICENSE"><img src="https://img.shields.io/badge/licen%C3%A7a-GPL--3.0-blue" alt="Licença GNU GPL-3.0"></a>
  <img src="https://img.shields.io/badge/plataforma-Windows%2010%20%7C%2011%20(x64)-0078D6" alt="Windows 10 e Windows 11 x64">
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><strong>Download</strong></a> ·
  <a href="https://wincoremanager.pages.dev/">Site oficial</a> ·
  <a href="README.md">Documentação</a> ·
  <a href="../SECURITY.md">Segurança</a> ·
  <a href="../CHANGELOG.md">Changelog</a> ·
  <a href="../ROADMAP.md">Roadmap público</a> ·
  <a href="https://github.com/rsehenth/WinCore-Manager/issues/new/choose">Relatar um problema</a> ·
  <a href="../CONTRIBUTING.md">Contribuir</a>
</p>

<p align="center">
  <a href="assets/screenshots/pt-BR/dashboard.webp"><img src="assets/screenshots/pt-BR/dashboard.webp" alt="Painel do WinCore Manager no tema Escuro: ações rápidas, quatro medidores de CPU, RAM, GPU e disco do sistema, ativação do Windows, saúde dos discos e atividade recente" width="100%"></a>
</p>

**Conteúdo:** [Apresentação](#apresentação) · [Gaming Boost](#gaming-boost) · [Capturas de tela](#capturas-de-tela) · [Funcionalidades](#funcionalidades) · [Download e instalação](#download-e-instalação) · [Segurança e transparência](#segurança-e-transparência) · [Requisitos](#requisitos-de-sistema-e-compatibilidade) · [Documentação e compilação](#documentação-e-compilação-a-partir-do-código-fonte) · [Comunidade](#comunidade-e-suporte) · [Contribuições](#contribuições) · [Licença](#licença)

## Apresentação

O **WinCore Manager** é um utilitário gratuito escrito em C# com WPF sobre o .NET 10. Ele coordena as ferramentas que o Windows já tem (`WinGet`, Windows Update, `SFC`, `DISM`, `CHKDSK`) e acrescenta monitoramento de hardware, inspeção de processos, desinstalação com revisão de resíduos, limpeza, ajustes reversíveis, benchmarks e um módulo para jogos.

- **Lê primeiro e só altera com confirmação.** Mostra o que foi detectado, o que não pôde ser lido e o que vai mudar.
- **Recuperação quando o Windows permite.** Quarentena, backups verificados do Registro e histórico local das operações.
- **Sem conta e sem telemetria.** Instalador ou ZIP portátil autocontido.
- **Escopo transparente.** O WinCore Manager não é um antivírus e não substitui o Microsoft Defender nem outras soluções de segurança. Não promete ganho de taxa de quadros.

As únicas verificações que ele faz sozinho são a busca por atualizações do próprio aplicativo na abertura (que você pode [desativar](#atualização-do-wincore-manager)) e, no máximo uma vez a cada 24 horas, se o App Installer do WinGet está abaixo da versão mínima suportada. Abrir Atualizações ou a Central de Apps também prepara o WinGet, no máximo uma vez por dia enquanto ele funciona, como descrito em [Configurar e proteger](#configurar-e-proteger).

## Gaming Boost

O Gaming Boost reúne os jogos do seu PC em um só lugar. Ele tem uma biblioteca, um perfil para cada jogo e sessões: uma sessão aplica o perfil enquanto você joga e restaura suas configurações quando o jogo fecha. Ele também mede os quadros que o jogo apresenta, compara duas capturas e aponta o que pode ter limitado o desempenho.

| Área | O que faz |
| --- | --- |
| **Biblioteca de jogos** | Lista jogos a partir dos registros locais da Steam, da GOG e da Epic Games, além dos jogos que você adiciona manualmente. Remover um item nunca desinstala o jogo nem apaga seus arquivos. |
| **Perfis** | Cada jogo tem seus próprios perfis, com plano de energia, prioridade do processo e programas a fechar. Exporte um perfil para um arquivo JSON e importe-o em outro PC; o conteúdo é exibido antes de qualquer gravação. |
| **Sessões** | Aplica o perfil quando o jogo inicia e desfaz cada alteração quando a sessão termina. Após uma falha ou reinício, a próxima abertura oferece restaurar as configurações. Encerrar uma sessão nunca fecha o jogo. |
| **Desempenho** | FPS e tempo de quadro ao vivo, com mínimos de 1% e 0,1%, percentis, engasgos e lacunas entre quadros, a partir dos eventos de quadro que o Windows publica. |
| **Comparativos** | Compara capturas marcadas como *antes* e *depois* de uma mudança, com intervalo de confiança. Informa se uma diferença está confirmada, apenas observada ou inconclusiva, e lista as condições registradas que mudaram. |
| **Diagnóstico de gargalos** | Combina sinais da placa de vídeo, do processador, da memória, da temperatura, do disco e do limite de quadros. Apresenta *evidência consistente* ou *indícios*, sem percentual de certeza. |
| **Overlay** | Mostra FPS e sensores sobre o jogo, com dez modelos, modelos próprios salvos, seis posições de ancoragem e um atalho global (`Ctrl+Shift+O` por padrão). |

<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/overview.webp"><img src="assets/screenshots/pt-BR/gaming-boost/overview.webp" alt="Visão geral do Gaming Boost com uma sessão em andamento, o perfil aplicado e as observações de restauração"></a><br><b>Visão geral</b><br><sub>A sessão em andamento, o perfil aplicado e o que ele alterou</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/library.webp"><img src="assets/screenshots/pt-BR/gaming-boost/library.webp" alt="Biblioteca de jogos com jogos da Steam, busca e painel lateral para jogar com um perfil"></a><br><b>Biblioteca de jogos</b><br><sub>Jogos encontrados nos registros locais, com o perfil de cada um</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/profiles.webp"><img src="assets/screenshots/pt-BR/gaming-boost/profiles.webp" alt="Página de perfis com os perfis Padrão, Desempenho e um perfil próprio de um jogo, e o que muda em uma sessão"></a><br><b>Perfis</b><br><sub>Padrão, Desempenho e um perfil próprio para cada jogo</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/overlay.webp"><img src="assets/screenshots/pt-BR/gaming-boost/overlay.webp" alt="Editor de overlay com prévia ao vivo sobre um fundo neutro, controles de aparência e modelos"></a><br><b>Editor de overlay</b><br><sub>Prévia ao vivo com dados ilustrativos, cores, disposição e posição</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/performance.webp"><img src="assets/screenshots/pt-BR/gaming-boost/performance.webp" alt="Aba Desempenho com monitoramento ao vivo, controles de captura e cartões de FPS e tempo de quadro"></a><br><b>Desempenho</b><br><sub>FPS, tempo de quadro e sensores ao vivo, e controles de captura</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/comparison.webp"><img src="assets/screenshots/pt-BR/gaming-boost/comparison.webp" alt="Comparativo de duas capturas mostrando ganhos confirmados e as condições que mudaram"></a><br><b>Comparativos</b><br><sub>Capturas de antes e depois, com intervalos de confiança</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/diagnosis.webp"><img src="assets/screenshots/pt-BR/gaming-boost/diagnosis.webp" alt="Diagnóstico de gargalos com a evidência de um limite pela placa de vídeo e o motivo da conclusão"></a><br><b>Diagnóstico de gargalos</b><br><sub>Possível limite, as evidências e o que você pode testar</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/history.webp"><img src="assets/screenshots/pt-BR/gaming-boost/history.webp" alt="Histórico do Gaming Boost com sessões, capturas e configurações restauradas"></a><br><b>Histórico</b><br><sub>Sessões, capturas e configurações restauradas</sub></td>
  </tr>
</table>

<details>
<summary><b>Modelos de overlay e importação de perfil</b></summary>
<br>
<p align="center">
  O WinCore Manager traz dez modelos. Cada um é desenhado pelo renderizador do overlay com dados ilustrativos.
</p>
<table>
  <tr>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/performance.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/performance.webp" alt="Modelo WinCore Performance do overlay" width="200"></a><br><sub>WinCore Performance</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/minimal.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/minimal.webp" alt="Modelo Minimalista do overlay" width="200"></a><br><sub>Minimalista</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/neon.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/neon.webp" alt="Modelo Neon do overlay" width="200"></a><br><sub>Neon</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/competitive.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/competitive.webp" alt="Modelo Competitivo do overlay" width="200"></a><br><sub>Competitivo</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/hardware.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/hardware.webp" alt="Modelo Hardware do overlay" width="200"></a><br><sub>Hardware</sub></td>
  </tr>
  <tr>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/strip.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/strip.webp" alt="Modelo Performance Strip do overlay" width="200"></a><br><sub>Performance Strip</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/glass.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/glass.webp" alt="Modelo Glass HUD do overlay" width="200"></a><br><sub>Glass HUD</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/precision.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/precision.webp" alt="Modelo Precision do overlay" width="200"></a><br><sub>Precision</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/modular.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/modular.webp" alt="Modelo Modular Grid do overlay" width="200"></a><br><sub>Modular Grid</sub></td>
    <td width="20%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/presets/compact.webp"><img src="assets/screenshots/pt-BR/gaming-boost/presets/compact.webp" alt="Modelo Compact Corner do overlay" width="200"></a><br><sub>Compact Corner</sub></td>
  </tr>
</table>
<br>
<table>
  <tr>
    <td width="100%" valign="top" align="center"><a href="assets/screenshots/pt-BR/gaming-boost/import.webp"><img src="assets/screenshots/pt-BR/gaming-boost/import.webp" alt="Importação de perfil mostrando o conteúdo de um arquivo de perfil compartilhado antes de salvá-lo em um jogo"></a><br><sub>Importando um perfil: o conteúdo do arquivo é exibido antes de ser salvo</sub></td>
  </tr>
</table>
</details>

<sub>**Dados demonstrativos.** Os jogos destas capturas são fictícios, e os valores de FPS, comparativos e diagnósticos são exemplos ilustrativos, não resultados medidos. As prévias do overlay estão identificadas como dados ilustrativos.</sub>

### Antes de confiar nos números

- **A disponibilidade depende do hardware e do Windows.** As métricas de quadros existem apenas quando o Windows publica os eventos de quadro de um jogo. Um jogo que apresenta quadros de um modo que o Windows não informa mostra *Indisponível*, com o motivo; nenhum valor é estimado a partir da carga da placa de vídeo ou do processador.
- **Nem todos os modos de exibição são cobertos.** O overlay não aparece em jogos em **tela cheia exclusiva**; use o modo janela sem bordas no próprio jogo. Jogos protegidos e softwares anti-trapaça não foram testados, e não há compatibilidade declarada com eles.
- **Geração de quadros.** Algumas tecnologias de geração de quadros informam os quadros gerados como exibidos; por isso, resultados com e sem elas não são diretamente comparáveis.
- **Nenhum ganho de FPS é garantido.** Um perfil pode alterar o plano de energia e a prioridade do processo do jogo. O efeito depende do jogo e do PC e pode ser nulo.
- **O Windows pode pedir aprovação.** Apenas administradores e membros de *Usuários do Log de Desempenho* podem ler os eventos de quadro; por isso, uma captura ou o monitoramento ao vivo pode pedir aprovação ao iniciar.

A medição de quadros usa o [PresentMon](https://github.com/GameTechDev/PresentMon) 2.6.1 da Intel (licença MIT), distribuído sem modificações além do nome, conforme [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). A descrição completa do módulo está em [docs/GAMING-BOOST.md](GAMING-BOOST.md).

## Capturas de tela

<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/sensors.webp"><img src="assets/screenshots/pt-BR/sensors.webp" alt="Página Sensores com modelos 3D de processador, memória, placa de vídeo e discos e medidores segmentados"></a><br><b>Sensores</b><br><sub>Painéis de instrumentos para processador, memória, GPU e discos</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/process-overview.webp"><img src="assets/screenshots/pt-BR/process-overview.webp" alt="Visão geral do Monitor de Processos com cartões de CPU, RAM, GPU, disco e rede e processos em destaque"></a><br><b>Monitor de Processos</b><br><sub>Gráficos ao vivo e os processos que se destacam</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/uninstaller.webp"><img src="assets/screenshots/pt-BR/uninstaller.webp" alt="Desinstalador Avançado listando aplicativos instalados com fabricante, versão e data de instalação"></a><br><b>Desinstalador Avançado</b><br><sub>Aplicativos separados dos componentes técnicos</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/residue-review.webp"><img src="assets/screenshots/pt-BR/residue-review.webp" alt="Revisão de resíduos com pastas e atalhos, elegibilidade, confiança, localização e justificativa"></a><br><b>Revisão de resíduos</b><br><sub>Cada item mostra onde está e por quê; nada vem marcado</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/benchmark.webp"><img src="assets/screenshots/pt-BR/benchmark.webp" alt="Visão geral do Benchmark com o medidor WinCore Score e os resultados de processador, gráficos, memória e disco"></a><br><b>Benchmark</b><br><sub>Pontuação WCS-1 e resultados por componente</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/app-center.webp"><img src="assets/screenshots/pt-BR/app-center.webp" alt="Categoria Utilitários da Central de Apps mostrando RustyFiles e Frame Rust"></a><br><b>Central de Apps</b><br><sub>93 aplicativos selecionados por categoria, incluindo RustyFiles e Frame Rust</sub></td>
  </tr>
</table>

<details>
<summary><b>Mais telas</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/updates.webp"><img src="assets/screenshots/pt-BR/updates.webp" alt="Página Atualizações com seis atualizações selecionadas e o registro da operação"></a><br><sub>Atualizações</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/my-computer.webp"><img src="assets/screenshots/pt-BR/my-computer.webp" alt="Resumo do Meu Computador com sistema, placa-mãe, processador, memória, vídeo e armazenamento"></a><br><sub>Meu Computador</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/network-scanner.webp"><img src="assets/screenshots/pt-BR/network-scanner.webp" alt="Resultado do Scanner de Rede com dispositivos de uma rede local de demonstração"></a><br><sub>Rede e Internet: scanner</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/network-dns.webp"><img src="assets/screenshots/pt-BR/network-dns.webp" alt="Benchmark de DNS com os servidores DNS atuais, os servidores recomendados e a latência de cada um"></a><br><sub>Rede e Internet: benchmark de DNS</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/network-diagnostics.webp"><img src="assets/screenshots/pt-BR/network-diagnostics.webp" alt="Diagnóstico de Rede com as verificações de adaptador, configuração IP, gateway, IPv4, DNS e HTTPS"></a><br><sub>Rede e Internet: diagnóstico</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/maintenance.webp"><img src="assets/screenshots/pt-BR/maintenance.webp" alt="Página Manutenção com o cartão do Reparo Completo e as verificações de integridade"></a><br><sub>Manutenção</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/maintenance-result.webp"><img src="assets/screenshots/pt-BR/maintenance-result.webp" alt="Cartão de resultado do Reparo Completo com cada etapa, seu resultado e o próximo passo sugerido"></a><br><sub>Manutenção: resultado do reparo</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/cleanup.webp"><img src="assets/screenshots/pt-BR/cleanup.webp" alt="Página Limpeza com categorias analisadas e o tamanho estimado da seleção"></a><br><sub>Limpeza</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/startup.webp"><img src="assets/screenshots/pt-BR/startup.webp" alt="Página Inicializar com as entradas de inicialização, seu impacto e uma chave para cada uma"></a><br><sub>Inicializar</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/privacy.webp"><img src="assets/screenshots/pt-BR/privacy.webp" alt="Página Privacidade e Segurança com controles de política de privacidade e o estado de segurança do Windows"></a><br><sub>Privacidade e Segurança</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/tweaks.webp"><img src="assets/screenshots/pt-BR/tweaks.webp" alt="Página Tweaks com ajustes de energia e desempenho visual do Windows"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/process-list.webp"><img src="assets/screenshots/pt-BR/process-list.webp" alt="Lista de processos com colunas de CPU, memória, GPU, E/S, estado e proteção"></a><br><sub>Monitor de Processos: processos</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/pt-BR/dashboard-light.webp"><img src="assets/screenshots/pt-BR/dashboard-light.webp" alt="Painel do WinCore Manager no tema Claro"></a><br><sub>Painel no tema Claro</sub></td>
    <td width="50%"></td>
  </tr>
</table>
</details>

<sub>Capturas em português (Brasil) da versão 1.1.8, em modo de usuário padrão. Hardware, aplicativos, processos, endereços de rede (faixas de documentação) e dados de disco são dados demonstrativos sintéticos, e as barras de título do Windows foram omitidas. Selecione uma imagem para vê-la em tamanho real.</sub>

## Funcionalidades

### Monitorar e diagnosticar

| Módulo | O que faz |
| --- | --- |
| **Painel** | Ações rápidas, medidores em tempo real de CPU, memória, GPU e disco do sistema, edição e ativação do Windows, resumo de hardware, saúde dos discos, atividade recente e eventos do Windows. |
| **Sensores** | Painéis com modelos 3D de hardware e medidores segmentados para processador, memória, GPU e discos. A temperatura de CPU Intel exige modo administrador e [PawnIO](https://pawnio.eu/) 2.2+. |
| **Monitor de Processos e widget** | Visão geral com gráficos ao vivo ampliáveis, lista por aplicativo ou em árvore, recomendações e histórico. Fechar um aplicativo ou encerrar um processo ou árvore passa antes por verificação. Modo bandeja e widget flutuante **WinCore Monitor**. |
| **Meu Computador** | Inventário de hardware e do Windows com exportação em TXT, além das informações de drivers somente leitura, com filtros para dispositivos com problema e drivers ausentes. |
| **Rede e Internet** | Três ferramentas na mesma página: um scanner de rede local, um benchmark de DNS com recomendações informativas e diagnóstico de conexão com monitoramento de estabilidade e traceroute. |
| **Benchmark** | Testes de CPU, GPU, memória e disco com a pontuação `WCS-1` ([metodologia](BENCHMARK.md)) e testes de estresse de CPU e GPU com proteção térmica. |

### Manter, instalar e remover

| Módulo | O que faz |
| --- | --- |
| **Atualizações** | Atualização de aplicativos via WinGet com revisão da fila, progresso e atualizações ocultas. Depois de um lote com falhas, abre uma revisão com o motivo e uma recomendação (pode ser desativada). Atualizações interrompidas ficam marcadas para conferência. |
| **Manutenção** | `SFC`, `DISM`, `CHKDSK /scan`, Reparo Completo, limpeza do cache DNS, Verificação de Integridade WMI (somente verifica), saúde dos discos, eventos do Windows, Monitor de Confiabilidade, inicialização avançada e outras ferramentas nativas do Windows. O resultado do Reparo Completo mostra cada etapa, o seu resultado e o próximo passo sugerido. |
| **Desinstalador Avançado** | Desinstala aplicativos e investiga arquivos e chaves do Registro remanescentes para sua revisão, com elegibilidade, confiança e justificativa por item. Quarentena e backups verificados do Registro permitem recuperar; itens com acesso negado ou em uso são informados como tais. |
| **Inicializar** | Chaves Run do Registro, pastas de Inicialização, tarefas agendadas e tarefas da Store, com o impacto de cada uma e aplicação ou descarte em etapas. |
| **Limpeza e Análise de Espaço** | Limpeza por categorias com prévia e tratamento da Lixeira; Análise Avançada de Espaço com mapa de pastas e confirmação de duplicados por SHA-256. |
| **Central de Apps** | 93 aplicativos recomendados, instalados via `winget`, `msstore` ou pela página do fabricante (entre eles RustyFiles e Frame Rust), verificação de instalados, kits salvos e o recurso `.NET Framework 3.5`. |

### Configurar e proteger

| Módulo | O que faz |
| --- | --- |
| **Tweaks** | Ajustes reversíveis do Windows e do Edge (plano de energia, tempos limite, Explorador, notificações, hibernação, atraso dos menus e outros) mostrando o valor atual. |
| **Privacidade e Segurança** | Controles de políticas de privacidade, estado somente leitura de Defender, SmartScreen, Firewall e UAC, e um inspetor de 15 serviços que explica o impacto de cada um. |
| **Configurações e Histórico** | Histórico local pesquisável; português (Brasil), inglês e espanhol; temas Claro, Escuro, Full Black, Full White e Alto Contraste; central de notificações, notificações opcionais do Windows e efeitos sonoros. |

<details>
<summary>Notas de escopo</summary>

- **Atualizações e App Installer:** A falha de uma atualização não interrompe os demais itens válidos quando não há conflito. No máximo uma vez a cada 24 horas, na abertura, o WinCore verifica o App Installer do WinGet e o atualiza pela Microsoft Store somente quando é anterior à `1.12.470`, como o usuário atual sem elevação. Abrir Atualizações ou a Central de Apps instala, repara ou atualiza o WinGet automaticamente, com o andamento na página e o botão Cancelar; um WinGet que funciona é verificado no máximo uma vez a cada 24 horas, e uma falha na atualização dele não impede o uso. Se o WinGet estiver ausente ou não funcionar, abrir uma das páginas tenta de novo depois de 5 minutos, e **Tentar novamente** faz isso na hora. As atualizações de aplicativos continuam dependendo da sua seleção e confirmação. Se o Windows não tiver um App Installer para registrar, ele baixa o pacote que a Microsoft publica no GitHub (cerca de 300 MB), confere o SHA-256 e a assinatura da Microsoft e o instala somente para o usuário atual. Isso exige Windows de 64 bits e permissão para instalar aplicativos; caso contrário, o WinCore explica o motivo e oferece a página oficial.
- **Desinstalador sem KTM:** Quando o Kernel Transaction Manager do Windows não está disponível, as chaves do Registro são mantidas e as entradas elegíveis ganham backups verificáveis.
- **Monitor de Processos:** **Não** há uso de rede por processo (apenas os totais dos adaptadores físicos). A Compressão de Memória fica fora das listas e recomendações, e os totais de RAM continuam corretos.
- **Rede e Internet:** A identificação dos dispositivos depende do que o Windows consegue ver (ARP, mDNS/DNS, registro e consulta OUI), então alguns ficam sem nome, fabricante ou endereço MAC. As ferramentas só rodam quando você as inicia e não alteram configurações de rede.
- **Sensores Avançados:** A instalação e o reparo administrativos exigem uma build homologada com assinatura Authenticode e o .NET Runtime x64 10.0.16+; builds não assinadas mantêm esse caminho indisponível.
- **Benchmark:** Os testes de estresse existem apenas para CPU e GPU.
- **Notificações do Windows:** Desative em **Configurações → Notificações**; a central de notificações continua disponível. O Foco de Assistência e as configurações do Windows podem ocultá-las.

</details>

## Download e instalação

A última release oficial está na [página de Releases do GitHub](https://github.com/rsehenth/WinCore-Manager/releases/latest), em duas distribuições x64 geradas a partir do mesmo commit:

| Distribuição | Arquivo | Quando usar |
| --- | --- | --- |
| **Instalador** | `WinCoreManager-<versão>-win-x64-setup.exe` | Você quer instalar para todos os usuários, com atalho no menu Iniciar e reparo/desinstalação pelo Windows. Cada conta mantém configurações e dados próprios. |
| **ZIP portátil** | `WinCoreManager-<versão>-win-x64-portable.zip` | Você quer uma pasta autocontida, sem instalação. |

> **Antes de instalar**
> - **Binários sem assinatura Authenticode:** Os executáveis publicados ainda **não possuem assinatura Authenticode**, portanto o Microsoft Defender SmartScreen pode avisar sobre editor desconhecido. As assinaturas ECDSA P-256 da distribuição são independentes do Authenticode. Consulte [SIGNING.md](SIGNING.md).
> - **Catálogo WinGet:** A submissão como `br.WinCoreManager` está planejada no [ROADMAP.md](../ROADMAP.md), mas **o WinCore Manager ainda não está disponível no catálogo oficial do WinGet**.

**Portátil:** extraia o ZIP em uma **pasta nova na qual você possa gravar** (por exemplo, `D:\Apps\WinCoreManager`; não em `%ProgramFiles%` nem sobre uma cópia anterior) e execute `WinCoreManager\WinCoreManager.exe`. Uma cópia nova abre o [seletor de idioma](#primeira-abertura-e-idioma).

**Instalado:** execute `WinCoreManager-*-win-x64-setup.exe` e siga o assistente do Windows. O aplicativo abre em modo de usuário padrão, salvo se você escolher o modo administrador.

### Verificar integridade do download (SHA-256)

Baixe o pacote desejado e o `SHA256SUMS.txt` na [última release](https://github.com/rsehenth/WinCore-Manager/releases/latest) e compare o hash no PowerShell:

```powershell
Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
# Ou para o ZIP portátil:
Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
```

<details>
<summary>Primeira abertura, modo administrador e migração de cópia anterior</summary>

#### Primeira abertura e idioma

Na primeira abertura de uma cópia nova, uma janela trilíngue pede a escolha entre **English**, **Español** e **Português** (pré-selecionando o idioma de exibição do Windows quando suportado) e grava a preferência em `settings.json`. Fechar ou pressionar `Esc` encerra sem gravar. É possível trocar o idioma depois em **Configurações**.

#### Modo administrador

O WinCore Manager abre com permissões padrão e pede elevação via UAC apenas quando necessário. Em **Configurações**, **Sempre executar como administrador** (desativada por padrão) solicita elevação nas aberturas manuais. Mesmo em sessão elevada, o WinGet roda na conta padrão da área de trabalho quando o Windows disponibiliza essa sessão.

#### Migração de uma cópia portátil antiga ou da `0.2.0-rc.5`

- **Atualizador integrado:** **Configurações → Atualizações do WinCore Manager → Verificar atualizações** (ou a verificação automática na abertura).
- **Migração portátil manual:** Feche a cópia antiga, extraia o novo ZIP em uma pasta nova e copie `settings.json` e a pasta `Data\` inteira para a nova pasta `WinCoreManager\`, preservando os binários novos e os arquivos `WinCoreManager.package.sha256*`.
- **A partir da `0.2.0-rc.5`:** Copie `%LOCALAPPDATA%\WinCoreManager\settings.json` para o lado de `WinCoreManager.exe` com `"PortableMode": true`, copie `history.db` (`-wal`/`-shm` se existirem), `Quarantine\`, `AppKits\` e `AppIconCache\` para `Data\` e desinstale a entrada antiga (responda **Não** se perguntar sobre apagar `%LOCALAPPDATA%\WinCoreManager`).

</details>

### Atualização do WinCore Manager

**Atualizar automaticamente ao iniciar** vem ativada por padrão e consulta as releases oficiais no GitHub ao abrir. A edição portátil valida tamanho, SHA-256, assinatura ECDSA P-256, versão e canal antes de aplicar a atualização e mantém reversão automática, com um [guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md) caso a abertura falhe. Quando há atualização na inicialização, a edição instalada pede confirmação antes de baixá-la, e o instalador verificado exige aprovação de administrador no Windows. Quem usa a edição portátil 1.0.1 ou anterior deve extrair o ZIP verificado em uma pasta nova e seguir `MIGRACAO-PORTATIL.md` no ZIP para preservar `Data` e `settings.json` e receber o recuperador atualizado. A verificação automática pode ser desativada em **Configurações**.

## Segurança e transparência

- **Recuperação de dados em primeiro lugar:** Alterações no sistema exigem confirmação. Arquivos removidos vão para quarentena antes da exclusão definitiva, backups do Registro são validados antes da remoção e a recuperação nunca sobrescreve dados existentes.
- **Perfis de jogo alteram apenas o que listam:** O Gaming Boost aplica o plano de energia e a prioridade de um perfil durante a sessão e os restaura depois. Não instala driver nem serviço e nunca altera arquivos do jogo.
- **Verificação ECDSA P-256 nas atualizações (não é Authenticode):** Pacotes e manifestos de atualização trazem hashes SHA-256 e assinaturas ECDSA P-256 conferidos pelo atualizador. **A assinatura ECDSA P-256 não é Authenticode**; os executáveis publicados ainda não possuem assinatura Authenticode do Windows.
- **SensorHost opcional indisponível em builds não assinadas:** A instalação do serviço opcional `SensorHost` exige assinatura Authenticode de produção.
- **Sem telemetria:** A rede é usada apenas para consultar e baixar atualizações, WinGet e Microsoft Store, busca de drivers no Windows Update, ícones de aplicativos, ferramentas de Rede e Internet que só rodam quando você as inicia e links que você abre.
- **Verificação:** As publicações são precedidas por testes automatizados, verificações de regressão, revisões técnicas e CI neste repositório (`.github/workflows/ci.yml`). O mantenedor também relata testes informais por usuários externos e em outros computadores pessoais; esses relatos não têm registros publicados, então a evidência pública é a suíte de CI, os portões de release e os registros de auditoria do repositório.
- **Divulgação privada de vulnerabilidades:** Relate falhas de segurança em privado conforme o [SECURITY.md](../SECURITY.md); nunca abra issues públicas sobre vulnerabilidades.

<details>
<summary>Locais dos dados e limitações conhecidas</summary>

| Dados | Local |
| --- | --- |
| Preferências (`settings.json`) | Ao lado de `WinCoreManager.exe` no modo portátil (padrão do ZIP); caso contrário, em `%LOCALAPPDATA%\WinCoreManager` |
| Histórico, quarentena, kits e cache de ícones | `Data\` ao lado do executável ou `%LOCALAPPDATA%\WinCoreManager` |
| Biblioteca, perfis e capturas do Gaming Boost | `gaming-boost.json` e `gaming-captures\` na mesma pasta de dados; uma sessão em andamento mantém `gaming-session.json` até ser restaurada |
| Pastas de resíduos enviadas à Lixeira | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevado) ou `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Preparação e recuperação de atualizações | `.wincore-update\` e `Recovery\` na pasta do aplicativo |
| Filas interrompidas e backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` e `%ProgramFiles%` (mudanças globais) |

#### Limitações conhecidas

- **Sem assinatura Authenticode:** O SmartScreen do Windows pode exibir aviso de editor desconhecido ([SIGNING.md](SIGNING.md)).
- **Variação por hardware e sistema:** Ajustes, sensores e ações disponíveis dependem da versão e edição do Windows, políticas, hardware e drivers. O WinGet `1.12.470` é o mínimo para as instalações supervisionadas da Central de Apps e para as operações de Atualizações.
- **Limites de elevação:** Restaurar a janela entre níveis de integridade diferentes é limitado pelas regras do Windows.
- **Monitoramento e benchmarks:** Não há rede por processo; GPU por processo depende dos contadores do Windows; a temperatura de CPU Intel exige modo administrador e PawnIO 2.2+; temperaturas da placa-mãe não são exibidas; não há teste de estresse de RAM ou disco.
- **Gaming Boost:** As métricas de quadros dependem do que o Windows publica para cada jogo; o overlay não aparece em jogos de tela cheia exclusiva; jogos protegidos e softwares anti-trapaça não foram testados. Veja [Gaming Boost](#gaming-boost).
- **Lixeira em pasta protegida:** Pastas de resíduos vão para a Lixeira a partir de uma pasta protegida de preparação, portanto o **Restaurar** do Explorador as devolve para lá, não para a origem.
- **Migração da `0.2.0-rc.5`:** A atualização a partir da `0.2.0-rc.5` é manual.
- **Notificações do Windows:** A visibilidade depende das configurações de notificação do Windows e do Foco de Assistência, e ainda não foram validadas em todas as builds compatíveis.

</details>

## Requisitos de sistema e compatibilidade

- **Sistema operacional:** Windows 10 ou Windows 11, 64 bits (`x64`).
- **Runtime:** Incluso (aplicativo autocontido em .NET 10 para desktop Windows).
- **Gerenciador de pacotes:** [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Instalador de Aplicativo) `1.12.470` ou posterior para Atualizações e Central de Apps.
- **Benchmark gráfico:** Microsoft Edge WebView2 Runtime.
- **Medição de quadros do Gaming Boost:** Eventos de quadro do Windows, que podem exigir direitos de administrador ou participação em *Usuários do Log de Desempenho*, ou a aprovação do Windows quando a medição começa.
- **Permissões:** Usuário padrão para consultas e ações por usuário; administrador (UAC) para reparos de manutenção, políticas, serviços e mudanças globais.

## Documentação e compilação a partir do código-fonte

O índice completo está em [docs/README.md](README.md), com o [changelog](../CHANGELOG.md), o [guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md), o [Gaming Boost](GAMING-BOOST.md), [assinatura](SIGNING.md), [atualizador](UPDATER-P256.md), [licenciamento](LICENSING.md) e a [metodologia do benchmark](BENCHMARK.md).

### Compilar e testar localmente

Requisitos: Windows, o SDK do .NET fixado em [global.json](../global.json) e as ferramentas de build do Visual C++ (para o helper nativo AOT usado no empacotamento de release).

```powershell
dotnet restore WinCoreManager.sln
dotnet build WinCoreManager.sln -c Release --no-restore
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

- Execute as coleções em série (`xUnit.ParallelizeTestCollections=false`), pois os testes de WPF e localização compartilham estado no processo.
- Os testes de quarentena entre volumes exigem `WINCORE_QUARANTINE_SECOND_VOLUME` apontando para outro volume NTFS local.
- O empacotamento (`setup.exe`, ZIP portátil, ZIP de código-fonte, manifesto e `SHA256SUMS.txt`) usa Inno Setup 7.1.1 x64 (`WINCORE_INNO_COMPILER`) e `.\tools\New-PortableRelease.ps1`. Consulte [UPDATER-P256.md](UPDATER-P256.md) para a assinatura P-256 externa.

| Caminho | Finalidade |
| --- | --- |
| `src/` | Aplicativo desktop WPF, contratos e serviço do SensorHost e helper de atualização/recuperação |
| `tests/`, `tools/` | Suítes automatizadas, scripts de empacotamento, verificadores e `VisualHarness` (capturas da documentação com dados sintéticos) |
| `distribution/licenses/` | Licenças e avisos de terceiros incluídos nos pacotes |
| `docs/` | Índice de documentação, este README, notas de versão, notas de design e capturas |

## Comunidade e suporte

- **Ajuda:** Consulte o [SUPPORT.md](../SUPPORT.md) e pesquise nas [issues existentes](https://github.com/rsehenth/WinCore-Manager/issues).
- **Relatar um bug:** Use o [formulário de relato de bug](https://github.com/rsehenth/WinCore-Manager/issues/new?template=bug_report.yml) (remova dados pessoais, tokens e caminhos sensíveis).
- **Sugerir melhorias:** Use o [formulário de sugestão](https://github.com/rsehenth/WinCore-Manager/issues/new?template=feature_request.yml).
- **Acompanhar planos:** Veja o [ROADMAP.md](../ROADMAP.md).
- **Código de conduta:** Consulte o [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md).

## Contribuições

Contribuições em português ou inglês são bem-vindas. Leia o [guia de contribuição](../CONTRIBUTING.md) e use o [modelo de Pull Request](../.github/PULL_REQUEST_TEMPLATE.md). Os testes devem usar apenas fixtures e fakes, e alterações de interface precisam manter `Strings.resx`, `Strings.en-US.resx` e `Strings.es.resx` sincronizados.

## Licença

A aplicação combinada WinCore Manager é distribuída sob a [GNU General Public License v3.0](../LICENSE). Cada release inclui o ZIP de código-fonte correspondente, ao lado do instalador e do ZIP portátil. Componentes de terceiros mantêm licenças e avisos próprios em [`distribution/licenses/`](../distribution/licenses/), [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md), [LICENSING.md](LICENSING.md) e no [aviso MIT original](../distribution/licenses/LICENSE-WinCore-Original-MIT.txt).

### Marcas e softwares de terceiros

O WinCore Manager é um projeto gratuito, independente e sem finalidade comercial. Nomes, marcas, logotipos e softwares de terceiros pertencem aos respectivos titulares e são exibidos apenas para identificação e referência, sem reivindicação de propriedade, patrocínio ou afiliação oficial.

**Autor:** [Lucas Sehnem](https://github.com/rsehenth)
