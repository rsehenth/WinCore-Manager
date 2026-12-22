[English](../README.md) | Português (Brasil)

<p align="center">
  <img src="../src/WinCoreManager/Assets/Nebula/banner.png" alt="Banner visual do WinCore Manager" width="100%">
</p>

<p align="center">
  <img src="../src/WinCoreManager/Assets/logo.png" alt="Logotipo do WinCore Manager" width="120">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">
  <strong>Utilitário gratuito e de código aberto para manutenção supervisionada, diagnóstico do sistema, monitoramento de hardware, atualização de aplicativos e desinstalação avançada no Windows 10 e Windows 11.</strong>
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><img src="https://img.shields.io/github/v/release/rsehenth/WinCore-Manager?label=release&color=0A72E0" alt="Última release oficial do WinCore Manager"></a>
  <a href="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml?query=branch%3Amain"><img src="https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml/badge.svg?branch=main" alt="Estado do CI do WinCore Manager na branch main"></a>
  <a href="../LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="Licença GNU GPL-3.0"></a>
  <a href="../global.json"><img src="https://img.shields.io/badge/.NET-10-512BD4" alt="Desenvolvido em .NET 10"></a>
  <img src="https://img.shields.io/badge/plataforma-Windows%2010%20%7C%2011%20(x64)-0078D6" alt="Windows 10 e Windows 11 x64">
  <img src="https://img.shields.io/badge/interface-PT--BR%20%7C%20EN%20%7C%20ES-2E8B57" alt="Idiomas do aplicativo: Português (Brasil), Inglês e Espanhol">
</p>

<p align="center">
  <a href="https://github.com/rsehenth/WinCore-Manager/releases/latest"><strong>Download oficial</strong></a> ·
  <a href="https://wincoremanager.pages.dev/">Site oficial</a> ·
  <a href="README.md">Documentação</a> ·
  <a href="../SECURITY.md">Segurança</a> ·
  <a href="../CHANGELOG.md">Changelog</a> ·
  <a href="../ROADMAP.md">Roadmap público</a> ·
  <a href="https://github.com/rsehenth/WinCore-Manager/issues/new/choose">Reportar problema</a> ·
  <a href="../CONTRIBUTING.md">Contribuir</a>
</p>

---

**Conteúdo:** [Apresentação](#apresentação) · [Download e instalação](#download-e-instalação) · [Funcionalidades](#funcionalidades) · [Capturas de tela](#capturas-de-tela) · [Segurança e transparência](#segurança-e-transparência) · [Requisitos](#requisitos-de-sistema-e-compatibilidade) · [Documentação e compilação](#documentação-e-compilação-a-partir-do-código-fonte) · [Comunidade](#comunidade-e-suporte) · [Contribuições](#contribuições) · [Licença](#licença)

## Apresentação

O **WinCore Manager** é um utilitário gratuito e de código aberto para Windows escrito em C# com WPF sobre o .NET 10. Ele reúne em uma só janela atualizações de aplicativos (via WinGet), reparo supervisionado do sistema (`SFC`, `DISM`, `CHKDSK`), desinstalação avançada com investigação de resíduos, controle de inicialização, limpeza e análise de espaço em disco, ajustes reversíveis do Windows, diagnóstico de hardware, monitoramento de processos em tempo real e benchmarks.

### Destaques

- **Nova identidade visual:** nova marca, tela de abertura animada, medidores 3D, barras de pontuação e progresso e botões primários 3D.
- **Temas:** Claro, Escuro, Full Black e Full White, além de uma paleta de Alto Contraste que segue a configuração de alto contraste do Windows.
- **Rede e Internet:** scanner de rede local, benchmark de DNS com recomendações informativas e diagnóstico de rede.
- **Atualizações:** controles revisados, diagnóstico de atualizações interrompidas e melhorias no atualizador instalado.
- **Monitoramento e manutenção:** gráficos ampliáveis em tempo real, acesso ao Monitor de Confiabilidade e verificação de integridade WMI.
- **Estabilidade e desempenho:** correção da métrica de memória e otimizações de RAM e desempenho.
- **Notificações e atividade:** Uma central de notificações no rodapé da barra lateral guarda os resultados de operações concluídas, com notificações opcionais do Windows. Nos temas Claro e Escuro, os ícones 3D podem animar durante operações de Limpeza, Desinstalador, Manutenção, Benchmark, Rede, Central de Apps e Análise Avançada de Espaço.
- **Cancelamento seguro:** Operações longas podem ser canceladas. Fechar o WinCore Manager durante uma operação pede confirmação, cancela o trabalho ativo e libera seus recursos, preservando o histórico e as configurações.

### Princípios do projeto

- **Lê primeiro e pergunta antes de alterar:** Mostra o que foi lido, o que não pôde ser lido e o que mudará antes de modificar o sistema.
- **Ferramentas nativas do Windows:** Orquestra os mecanismos do próprio Windows (`WinGet`, Windows Update, `SFC`, `DISM`, `CHKDSK`) em vez de substituí-los.
- **Recuperação e reversibilidade:** Mantém as alterações reversíveis quando o Windows permite, usa quarentena e backups verificáveis do Registro antes de remover resíduos e registra histórico local.
- **Sem conta e sem telemetria:** Funciona localmente sem cadastro nem rastreamento, em edição instalada (`setup.exe`) ou portátil (ZIP).
- **Escopo transparente:** O WinCore Manager não é um antivírus e não substitui o Microsoft Defender nem outras soluções de segurança.

As únicas ações automáticas são verificar atualizações do próprio aplicativo na abertura (configurável para [desativar](#atualização-do-wincore-manager)) e verificar, no máximo uma vez a cada 24 horas, se o App Installer do WinGet está abaixo da versão mínima suportada.

### Transparência de desenvolvimento e verificação

As publicações oficiais são precedidas por testes automatizados, verificações de regressão, revisões técnicas e execução de CI neste repositório (`.github/workflows/ci.yml`). O mantenedor também relata testes exploratórios por usuários externos e testes manuais em outros computadores pessoais ao longo do ciclo; esses relatos informais não possuem registros externos públicos, sendo a evidência pública verificável composta pela suíte de CI, pelos portões de release e pelos registros de auditoria do repositório.

## Download e instalação

A última release oficial publicada está disponível na [página oficial de Releases](https://github.com/rsehenth/WinCore-Manager/releases/latest) em duas distribuições x64 geradas a partir do mesmo commit:

- **Instalador (`WinCoreManager-<versão>-win-x64-setup.exe`):** Instala para todos os usuários mediante consentimento administrativo, cria atalho no menu Iniciar e integra reparo/desinstalação do Windows. Cada conta Windows mantém configurações e dados separados.
- **ZIP portátil (`WinCoreManager-<versão>-win-x64-portable.zip`):** Edição autocontida sem instalação, ideal para pasta controlada pelo usuário ou mídia removível.

> **Avisos importantes antes de instalar:**
> - **Binários sem assinatura Authenticode:** Os executáveis publicados ainda **não possuem assinatura Authenticode**, portanto o Microsoft Defender SmartScreen pode exibir aviso de editor desconhecido. As assinaturas ECDSA P-256 de distribuição são independentes do Authenticode. Consulte [SIGNING.md](SIGNING.md).
> - **Situação no catálogo WinGet:** A futura distribuição com o identificador pretendido `br.WinCoreManager` está planejada em [ROADMAP.md](../ROADMAP.md), mas **o WinCore Manager ainda não está disponível no catálogo oficial do WinGet**.
> - **Diagnóstico de Rede:** Os links externos de teste de velocidade abrem no navegador padrão apenas por ação explícita do usuário. As recomendações DNS são somente informativas e nenhuma configuração de rede do Windows é alterada automaticamente.
> - **Sensores Avançados:** A instalação e o reparo administrativos exigem uma build homologada com assinatura Authenticode e o Microsoft .NET Runtime x64 10.0.16 ou um patch posterior da família 10.0. Builds sem Authenticode mantêm esse caminho indisponível por segurança.
> - **Notas da versão:** Consulte o [changelog](../CHANGELOG.md) para ver as notas de cada versão.

### Verificar integridade do download (SHA-256)

1. Baixe o pacote desejado e o arquivo `SHA256SUMS.txt` na [última release](https://github.com/rsehenth/WinCore-Manager/releases/latest).
2. Compare o hash SHA-256 no PowerShell:

```powershell
Get-FileHash .\WinCoreManager-*-win-x64-setup.exe -Algorithm SHA256
# Ou para o ZIP portátil:
Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
```

### Uso portátil

1. Extraia o ZIP em uma **pasta nova na qual você possa gravar** (por exemplo, `D:\Apps\WinCoreManager`). Não extraia em `%ProgramFiles%` nem sobre uma cópia anterior.
2. Execute `WinCoreManager\WinCoreManager.exe`. Uma cópia nova abre o [seletor de idioma inicial](#primeira-abertura-e-idioma).

### Uso instalado

Execute `WinCoreManager-*-win-x64-setup.exe` e siga o assistente do Windows. Após instalado, o aplicativo inicia em modo padrão, salvo quando configurado para modo administrador.

<details>
<summary>Primeira abertura, modo administrador e migração de cópia anterior</summary>

#### Primeira abertura e idioma

Na primeira abertura de uma cópia nova, uma janela trilíngue solicita a escolha entre **English**, **Español** e **Português** (pré-selecionando o idioma de exibição do Windows quando suportado) e grava a preferência em `settings.json`. Fechar ou pressionar `Esc` encerra sem gravar. É possível trocar o idioma depois em **Configurações**.

#### Modo administrador

O WinCore Manager inicia com permissões padrão e pede elevação via UAC apenas quando necessário. Em **Configurações**, **Sempre executar como administrador** (desativada por padrão) solicita elevação nas aberturas manuais. Mesmo em sessão elevada, o WinGet roda na conta padrão da área de trabalho quando o Windows disponibiliza essa sessão.

#### Migração de uma cópia portátil antiga ou `0.2.0-rc.5`

- **Atualizador integrado:** **Configurações → Atualizações do WinCore Manager → Verificar atualizações** (ou verificação automática na abertura).
- **Migração portátil manual:** Feche a cópia antiga, extraia o novo ZIP em uma pasta nova e copie `settings.json` e a pasta `Data\` inteira para a nova pasta `WinCoreManager\`, preservando os binários novos e os arquivos `WinCoreManager.package.sha256*`.
- **A partir da `0.2.0-rc.5`:** Copie `%LOCALAPPDATA%\WinCoreManager\settings.json` para o lado de `WinCoreManager.exe` com `"PortableMode": true`, copie `history.db` (`-wal`/`-shm` se existirem), `Quarantine\`, `AppKits\` e `AppIconCache\` para `Data\` e desinstale a entrada antiga (responda **Não** se perguntar sobre apagar `%LOCALAPPDATA%\WinCoreManager`).

</details>

### Atualização do WinCore Manager

**Atualizar automaticamente ao iniciar** vem ativada por padrão e consulta as releases oficiais no GitHub ao abrir. A edição portátil valida tamanho, SHA-256, assinatura ECDSA P-256, versão e canal antes de aplicar a atualização e mantém reversão automática com o [Guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md). Quando há uma atualização disponível na inicialização, a edição instalada pede confirmação antes de baixá-la. O instalador verificado exige aprovação administrativa no Windows. Quem usa a edição portátil 1.0.1 ou anterior deve extrair o ZIP verificado em uma pasta nova e seguir `MIGRACAO-PORTATIL.md` no ZIP para preservar `Data` e `settings.json` e receber o recuperador atualizado. A verificação automática pode ser desativada em **Configurações**.

## Funcionalidades

| Módulo | Resumo dos recursos |
| --- | --- |
| **Painel** | Medidores 3D ao vivo de CPU, memória, GPU e disco do sistema, edição/ativação do Windows, resumo de hardware, saúde dos discos, alertas recentes e desempenho. |
| **Atualizações** | Atualização em lote via WinGet com revisão da fila, progresso detalhado de download e instalação, isolamento de falhas, recuperação de fila, diagnóstico de atualizações interrompidas e ocultação de pacotes. |
| **Informações de Drivers** | Inventário local de dispositivos e drivers, somente leitura, em Meu Computador, com filtros para dispositivos com problemas e drivers ausentes. |
| **Rede e Internet** | Scanner de rede local, benchmark DNS com recomendações informativas e diagnóstico de conexão com monitoramento de estabilidade e traceroute. |
| **Manutenção** | Execução supervisionada de `SFC`, `DISM`, `CHKDSK /scan`, Reparo Completo (`DISM` + `SFC`), limpeza de DNS, Saúde dos Discos (ATA/NVMe SMART), visualizador somente leitura de Eventos do Windows, acesso ao Monitor de Confiabilidade, verificação de integridade WMI (sem reparos) e inicialização avançada do Windows. |
| **Desinstalador Avançado** | Separa programas principais de componentes técnicos, oferece investigação opcional de resíduos com revisão em lotes, quarentena de arquivos e backups verificáveis do Registro. |
| **Inicializar** | Gerencia entradas Run do Registro, atalhos da pasta Inicializar, tarefas agendadas e tarefas da Store com aplicação em lote e resolução de ícones locais. |
| **Limpeza e Análise de Espaço** | Limpeza por categorias com prévia, tratamento da Lixeira e **Análise Avançada de Espaço** com mapa de pastas, confirmação de duplicados por SHA-256 e um ícone 3D de disco animado, que gira somente durante uma análise em andamento. |
| **Tweaks** | Ajustes reversíveis do Windows e Edge em página única (plano de energia, tempos de tela, Explorador, Notificações, hibernação, atraso de menus etc.) com leitura do estado atual e histórico. |
| **Privacidade e Segurança** | Controles de privacidade por categoria, leitura de status de Defender, SmartScreen, Firewall e UAC, e inspetor de 15 serviços do Windows com explicação de impacto. |
| **Meu Computador e Sensores** | Inventário completo do sistema e hardware (exportação TXT) e telemetria de CPU/memória/discos/NVIDIA (temperatura Intel exige admin + [PawnIO](https://pawnio.eu/) 2.2+). |
| **Monitor de Processos e Widget** | Visão geral, lista/grupos/árvore de processos, recomendações, encerramento verificado de apps, bandeja, instância única, gráficos ampliados em tempo real e widget flutuante **WinCore Monitor**. |
| **Benchmark** | Testes de CPU, GPU, memória e disco com medidores e barras de pontuação (pontuação `WCS-1` em [BENCHMARK.md](BENCHMARK.md)) e testes de estresse de CPU/GPU com proteção térmica. |
| **Central de Apps** | Catálogo com 88 aplicativos recomendados via `winget`, `msstore` ou fabricante, verificação de instalados, kits salvos e ativação de `.NET Framework 3.5`. |
| **Notificações e Atividade** | Central de notificações no rodapé da barra lateral, com contador de não lidas e resultados de operações concluídas, notificações opcionais do Windows (ativar ou desativar em Configurações), ícones de atividade animados para seis módulos na barra lateral e no cartão de Análise Avançada de Espaço e botões Cancelar em operações longas. |
| **Configurações e Idiomas** | Histórico local pesquisável em SQLite, interface em **Português (Brasil)**, **English (US)** e **Español**, temas Claro, Escuro, Full Black e Full White, uma paleta de Alto Contraste que segue a configuração do Windows, tela de abertura animada e efeitos sonoros configuráveis. |

<details>
<summary>Observações técnicas por módulo</summary>

- **Atualizações e App Installer:** Uma falha individual não interrompe o restante válido da fila quando não há conflito. No máximo uma vez a cada 24 horas na abertura, o aplicativo verifica o App Installer do WinGet e o atualiza pela Microsoft Store apenas se for inferior à versão mínima suportada (`1.12.470`), sem elevação.
- **Fallback sem KTM no Desinstalador:** Quando o Kernel Transaction Manager (KTM) do Windows está indisponível, o aplicativo preserva as chaves do Registro e gera backups verificáveis para os itens elegíveis.
- **Escopo do Monitor de Processos:** Não há medição de rede por processo (apenas totais dos adaptadores físicos). Memory Compression fica oculto das listas e recomendações sem alterar os totais globais de RAM.
- **Escopo de Rede e Internet:** A identificação de dispositivos locais depende dos dados e permissões disponíveis no Windows (ARP, mDNS/DNS, Registro e consulta OUI); alguns dispositivos podem aparecer sem nome, fabricante ou endereço MAC. Scanner, benchmark DNS e diagnóstico executam somente por ação explícita do usuário e não alteram configurações de rede do Windows automaticamente. As recomendações DNS são informativas.
- **Sensores Avançados:** A instalação/reparo administrativos exigem build homologada com Authenticode e o runtime compartilhado .NET x64 10.0.16+; builds sem Authenticode mantêm esse caminho indisponível. As telas somente leitura de sensores continuam sujeitas ao runtime e ao hardware disponíveis.
- **Escopo do Benchmark:** Os testes de estresse estão disponíveis para CPU e GPU.
- **Notificações do Windows:** Exibidas na área de notificação do Windows quando operações relevantes terminam. Desative em **Configurações → Notificações**; a central de notificações continua disponível. O Foco de Assistência e as configurações de notificação do Windows podem ocultá-las.

</details>

## Capturas de tela

As capturas a seguir foram feitas com a interface em **inglês (Estados Unidos)** a partir de builds de desenvolvimento da linha 1.1.x. Cada imagem mostra a versão da build de onde foi capturada, por isso o rótulo de versão pode variar entre as imagens. Elas usam **dados de demonstração sintéticos**: hardware, aplicativos, processos, endereços de rede e volumes de disco são fictícios, e as barras de título nativas do Windows não são incluídas. Selecione uma imagem para vê-la em tamanho original.

![WinCore Manager — Painel com medidores 3D de CPU, memória, GPU e disco, estado do Windows, saúde dos discos e atividade recente](assets/screenshots/en/dashboard.webp)

<details>
<summary><b>Temas e tela de abertura</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/dashboard-light.webp"><img src="assets/screenshots/en/dashboard-light.webp" alt="WinCore Manager — Painel no tema claro"></a><br><sub>Painel (tema claro)</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/splash.webp"><img src="assets/screenshots/en/splash.webp" alt="WinCore Manager — Tela de abertura animada" width="300"></a><br><sub>Tela de abertura animada</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/maintenance-full-black.webp"><img src="assets/screenshots/en/maintenance-full-black.webp" alt="WinCore Manager — Manutenção no tema Full Black"></a><br><sub>Manutenção (tema Full Black)</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/maintenance-full-white.webp"><img src="assets/screenshots/en/maintenance-full-white.webp" alt="WinCore Manager — Manutenção no tema Full White"></a><br><sub>Manutenção (tema Full White)</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Notificações e atividade</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/notification-center.webp"><img src="assets/screenshots/en/notification-center.webp" alt="Central de notificações do WinCore Manager com operações concluídas"></a><br><sub>Central de notificações</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/cleanup-activity.webp"><img src="assets/screenshots/en/cleanup-activity.webp" alt="Análise de Limpeza em execução do WinCore Manager, com o ícone animado da barra lateral e o botão Cancelar"></a><br><sub>Ícone de atividade e Cancelar durante a análise</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="assets/screenshots/en/settings-notifications.webp"><img src="assets/screenshots/en/settings-notifications.webp" alt="Configurações do WinCore Manager com a seção de Notificações"></a><br><sub>Configurações: notificações do Windows</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Menu lateral e configurações</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/sidebar-collapsed.webp"><img src="assets/screenshots/en/sidebar-collapsed.webp" alt="WinCore Manager — Menu lateral recolhido"></a><br><sub>Menu lateral recolhido</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/settings.webp"><img src="assets/screenshots/en/settings.webp" alt="WinCore Manager — Configurações"></a><br><sub>Configurações</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Atualizações</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/updates.webp"><img src="assets/screenshots/en/updates.webp" alt="WinCore Manager — Atualizações"></a><br><sub>Atualizações</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/updates-progress.webp"><img src="assets/screenshots/en/updates-progress.webp" alt="WinCore Manager — Progresso do download de atualização"></a><br><sub>Progresso do download de uma atualização</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="assets/screenshots/en/updates-interrupted.webp"><img src="assets/screenshots/en/updates-interrupted.webp" alt="WinCore Manager — Atualizações com uma atualização interrompida a verificar"></a><br><sub>Atualização interrompida: resultado a verificar</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Manutenção, desinstalação e inicialização</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/maintenance.webp"><img src="assets/screenshots/en/maintenance.webp" alt="WinCore Manager — Manutenção com Monitor de Confiabilidade e verificação de integridade WMI"></a><br><sub>Manutenção (Monitor de Confiabilidade e verificação WMI)</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/disk-health.webp"><img src="assets/screenshots/en/disk-health.webp" alt="WinCore Manager — Saúde dos discos"></a><br><sub>Saúde dos discos</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/uninstaller.webp"><img src="assets/screenshots/en/uninstaller.webp" alt="WinCore Manager — Desinstalador Avançado"></a><br><sub>Desinstalador Avançado</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/startup.webp"><img src="assets/screenshots/en/startup.webp" alt="WinCore Manager — Inicializar"></a><br><sub>Inicializar</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Limpeza e Análise Avançada de Espaço</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/cleanup.webp"><img src="assets/screenshots/en/cleanup.webp" alt="WinCore Manager — Limpeza"></a><br><sub>Limpeza</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/space-analysis.webp"><img src="assets/screenshots/en/space-analysis.webp" alt="WinCore Manager — Análise Avançada de Espaço (dados sintéticos)"></a><br><sub>Análise Avançada de Espaço (dados sintéticos)</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Tweaks, privacidade e serviços</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/tweaks.webp"><img src="assets/screenshots/en/tweaks.webp" alt="WinCore Manager — Tweaks"></a><br><sub>Tweaks</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/tweaks-settings.webp"><img src="assets/screenshots/en/tweaks-settings.webp" alt="WinCore Manager — Tweaks, outros ajustes do Windows"></a><br><sub>Tweaks (outros ajustes do Windows)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/menu-delay.webp"><img src="assets/screenshots/en/menu-delay.webp" alt="WinCore Manager — Acelerar abertura de menus"></a><br><sub>Acelerar abertura de menus</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/privacy.webp"><img src="assets/screenshots/en/privacy.webp" alt="WinCore Manager — Privacidade e Segurança"></a><br><sub>Privacidade e Segurança</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/services.webp"><img src="assets/screenshots/en/services.webp" alt="WinCore Manager — Explicação de um serviço do Windows"></a><br><sub>Explicação de um serviço</sub></td>
    <td width="50%"></td>
  </tr>
</table>
</details>

<details>
<summary><b>Hardware e monitoramento</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/my-computer.webp"><img src="assets/screenshots/en/my-computer.webp" alt="WinCore Manager — Meu Computador"></a><br><sub>Meu Computador</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/my-computer-drivers.webp"><img src="assets/screenshots/en/my-computer-drivers.webp" alt="WinCore Manager — Informações de drivers com filtros"></a><br><sub>Informações de Drivers (filtros)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/sensors.webp"><img src="assets/screenshots/en/sensors.webp" alt="WinCore Manager — Sensores"></a><br><sub>Sensores</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-overview.webp"><img src="assets/screenshots/en/process-overview.webp" alt="WinCore Manager — Monitor de Processos, visão geral"></a><br><sub>Monitor de Processos (visão geral)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-list.webp"><img src="assets/screenshots/en/process-list.webp" alt="WinCore Manager — Monitor de Processos, processos"></a><br><sub>Monitor de Processos (processos)</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/process-recommendations.webp"><img src="assets/screenshots/en/process-recommendations.webp" alt="WinCore Manager — Monitor de Processos, recomendações"></a><br><sub>Monitor de Processos (recomendações)</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/expanded-chart-cpu.webp"><img src="assets/screenshots/en/expanded-chart-cpu.webp" alt="WinCore Manager — Gráfico de CPU ampliado"></a><br><sub>Gráfico de CPU ampliado</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/expanded-chart-memory.webp"><img src="assets/screenshots/en/expanded-chart-memory.webp" alt="WinCore Manager — Gráfico de memória ampliado"></a><br><sub>Gráfico de memória ampliado</sub></td>
  </tr>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/widget.webp"><img src="assets/screenshots/en/widget.webp" alt="WinCore Manager — Widget flutuante WinCore Monitor" width="300"></a><br><sub>Widget WinCore Monitor</sub></td>
    <td width="50%"></td>
  </tr>
</table>
</details>

<details>
<summary><b>Rede e Internet</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/network-scanner.webp"><img src="assets/screenshots/en/network-scanner.webp" alt="WinCore Manager — Scanner de Rede"></a><br><sub>Scanner de Rede</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/network-dns.webp"><img src="assets/screenshots/en/network-dns.webp" alt="WinCore Manager — Recomendações do Benchmark de DNS"></a><br><sub>Benchmark de DNS</sub></td>
  </tr>
  <tr>
    <td colspan="2" align="center" valign="top"><a href="assets/screenshots/en/network-diagnostics.webp"><img src="assets/screenshots/en/network-diagnostics.webp" alt="WinCore Manager — Diagnóstico de Rede"></a><br><sub>Diagnóstico de Rede</sub></td>
  </tr>
</table>
</details>

<details>
<summary><b>Benchmark e Central de Apps</b></summary>
<br>
<table>
  <tr>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/benchmark.webp"><img src="assets/screenshots/en/benchmark.webp" alt="WinCore Manager — Benchmark com medidores e barras de pontuação"></a><br><sub>Benchmark</sub></td>
    <td width="50%" valign="top" align="center"><a href="assets/screenshots/en/app-center.webp"><img src="assets/screenshots/en/app-center.webp" alt="WinCore Manager — Central de Apps"></a><br><sub>Central de Apps</sub></td>
  </tr>
</table>
</details>

## Segurança e transparência

- **Recuperação de dados em primeiro lugar:** Alterações no sistema exigem confirmação. Arquivos removidos vão para quarentena antes da exclusão definitiva, backups do Registro são validados antes da remoção e a recuperação nunca sobrescreve dados existentes.
- **Verificação ECDSA P-256 nas atualizações (não é Authenticode):** Os pacotes e manifestos de atualização trazem hashes SHA-256 e assinaturas ECDSA P-256 conferidos pelo atualizador. **A assinatura ECDSA P-256 não é Authenticode** — os executáveis publicados ainda não possuem assinatura Authenticode do Windows.
- **SensorHost opcional indisponível nesta versão:** A instalação do serviço opcional `SensorHost` exige assinatura Authenticode de produção e permanece bloqueada em builds não assinadas.
- **Sem telemetria:** A rede é usada apenas para consultar/baixar atualizações, WinGet/Microsoft Store, busca de drivers no Windows Update, ícones de aplicativos, ferramentas de Rede e Internet executadas somente quando o usuário as inicia, e links abertos pelo usuário.
- **Divulgação privada de vulnerabilidades:** Relate falhas de segurança em privado seguindo [SECURITY.md](../SECURITY.md) — nunca abra issues públicas com detalhes de vulnerabilidades.

<details>
<summary>Locais de dados locais e limitações conhecidas</summary>

| Dados | Local |
| --- | --- |
| Preferências (`settings.json`) | Ao lado de `WinCoreManager.exe` no modo portátil (padrão do ZIP); caso contrário, em `%LOCALAPPDATA%\WinCoreManager` |
| Histórico, quarentena, kits e cache de ícones | `Data\` ao lado do executável ou `%LOCALAPPDATA%\WinCoreManager` |
| Pastas de resíduos enviadas à Lixeira | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevado) ou `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Preparação e recuperação de atualizações | `.wincore-update\` e `Recovery\` na pasta do aplicativo |
| Filas interrompidas e backups | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` e `%ProgramFiles%` (mudanças globais) |

#### Limitações conhecidas

- **Sem assinatura Authenticode:** O SmartScreen do Windows pode exibir aviso de editor desconhecido ([SIGNING.md](SIGNING.md)).
- **Variação por hardware e sistema:** Ajustes, sensores e ações disponíveis dependem da versão/edição do Windows, políticas, hardware e drivers. O WinGet `1.12.470` é a versão mínima para as instalações supervisionadas da Central de Apps e para as operações supervisionadas de Atualizações.
- **Limites de elevação:** Restaurar a janela entre níveis de integridade diferentes é limitado pelas regras do Windows.
- **Monitoramento e benchmarks:** Não há rede por processo; GPU por processo depende dos contadores do Windows; temperatura de CPU Intel exige administrador + PawnIO 2.2+; temperaturas da placa-mãe não são exibidas; não há teste de estresse de RAM ou disco.
- **Lixeira em pasta protegida:** Pastas de resíduos vão para a Lixeira a partir da pasta de staging, portanto o **Restaurar** do Explorador as devolve para lá, não para a origem.
- **Migração da `0.2.0-rc.5`:** A atualização a partir da `0.2.0-rc.5` é manual.
- **Notificações do Windows:** A visibilidade depende das configurações de notificação do Windows e do Foco de Assistência, e ainda não foram validadas em todas as builds compatíveis do Windows.

</details>

## Requisitos de sistema e compatibilidade

- **Sistema operacional:** Windows 10 ou Windows 11, 64 bits (`x64`).
- **Runtime:** Incluso (aplicativo autocontido em .NET 10 para desktop Windows).
- **Gerenciador de pacotes:** [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Instalador de Aplicativo) `1.12.470` ou posterior para as operações supervisionadas de Atualizações e para a Central de Apps.
- **Benchmark gráfico:** Microsoft Edge WebView2 Runtime.
- **Permissões:** Usuário padrão para consultas e alterações por usuário; Administrador (UAC) para reparos de manutenção, políticas, serviços e ajustes globais.

## Documentação e compilação a partir do código-fonte

Consulte o índice completo da documentação em [docs/README.md](README.md) (incluindo [CHANGELOG.md](../CHANGELOG.md), [Guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md), [SIGNING.md](SIGNING.md), [UPDATER-P256.md](UPDATER-P256.md), [LICENSING.md](LICENSING.md) e [BENCHMARK.md](BENCHMARK.md)).

### Compilar e testar localmente

Requisitos: Windows, o SDK do .NET fixado em [global.json](../global.json) e as ferramentas de build do Visual C++ (para o helper nativo AOT no empacotamento de release).

```powershell
dotnet restore WinCoreManager.sln
dotnet build WinCoreManager.sln -c Release --no-restore
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

- Execute as coleções em série (`xUnit.ParallelizeTestCollections=false`), pois os testes de WPF e localização compartilham estado no processo.
- Três testes de quarentena entre volumes exigem `WINCORE_QUARANTINE_SECOND_VOLUME` apontando para outro volume NTFS local.
- O empacotamento completo (`setup.exe`, ZIP portátil, ZIP de código-fonte, manifesto e `SHA256SUMS.txt`) usa Inno Setup 7.1.1 x64 (`WINCORE_INNO_COMPILER`) e `.\tools\New-PortableRelease.ps1`. Consulte [UPDATER-P256.md](UPDATER-P256.md) para assinatura P-256 externa.

| Caminho | Finalidade |
| --- | --- |
| `src/` | Aplicativo desktop WPF, projetos do SensorHost e helper de atualização/recuperação |
| `tests/`, `tools/` | Suítes automatizadas, scripts de empacotamento, verificadores e `VisualHarness` |
| `distribution/licenses/` | Textos integrais de licenças e avisos de terceiros incluídos nos pacotes |
| `docs/` | Índice de documentação, este README, notas de versão, especificações de design e capturas |

## Comunidade e suporte

- **Ajuda e dúvidas:** Consulte [SUPPORT.md](../SUPPORT.md) e pesquise nas [Issues existentes](https://github.com/rsehenth/WinCore-Manager/issues).
- **Relatar um bug:** Use o [formulário de relato de bug](https://github.com/rsehenth/WinCore-Manager/issues/new?template=bug_report.yml) (remova dados pessoais, tokens e caminhos sensíveis).
- **Sugerir melhorias:** Use o [formulário de sugestão de melhoria](https://github.com/rsehenth/WinCore-Manager/issues/new?template=feature_request.yml).
- **Acompanhar planos:** Veja o [ROADMAP.md](../ROADMAP.md) com o escopo atual, próximas melhorias de manutenção e objetivos futuros.
- **Código de conduta:** Consulte [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md).

## Contribuições

Contribuições em português ou inglês são bem-vindas. Leia o [guia de contribuição](../CONTRIBUTING.md) e utilize o [modelo de Pull Request](../.github/PULL_REQUEST_TEMPLATE.md). Os testes devem usar apenas fixtures e fakes, e alterações de interface precisam manter `Strings.resx`, `Strings.en-US.resx` e `Strings.es.resx` sincronizados.

## Licença

A aplicação combinada WinCore Manager é distribuída sob a [GNU General Public License v3.0](../LICENSE). Cada release disponibiliza o ZIP de código-fonte correspondente ao lado do instalador e do ZIP portátil. Componentes de terceiros mantêm suas licenças e avisos próprios em [`distribution/licenses/`](../distribution/licenses/), [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md), [LICENSING.md](LICENSING.md) e no [aviso MIT original](../distribution/licenses/LICENSE-WinCore-Original-MIT.txt).

### Marcas e softwares de terceiros

O WinCore Manager é um projeto gratuito, independente e sem finalidade comercial. Nomes, marcas, logotipos e softwares de terceiros pertencem aos seus respectivos titulares e são exibidos apenas para identificação e referência, sem reivindicação de propriedade, patrocínio ou afiliação oficial.

**Autor:** [Lucas Sehnem](https://github.com/rsehenth)
